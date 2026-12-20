// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.Disk;
using NzbDrone.Common.Serializer;
using NzbDrone.Core.Categories;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Network;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Vpn;
using NzbDrone.Core.Torrents;

namespace NzbDrone.Core.BitTorrent;

public class LibTorrentDownloadEngine : ITorrentEngine, IConfiguredSessionLimits, IDisposable, IHandle<VpnKillSwitchTriggeredEvent>, IHandle<VpnInterfaceRestoredEvent>, IHandle<NetworkBindingProviderSwitchedEvent>, IHandle<ConfigSavedEvent>
{
    // libtorrent 2.x move_flags_t (move_storage flags parameter)
    private const int MoveStorageAlwaysReplaceFiles = 0;
    private const int MoveStorageResetSavePath = 3;

    private readonly IConfigService configService;
    private readonly IStoragePathService storagePathService;
    private readonly ICategoryService categoryService;
    private readonly IDiskProvider diskProvider;
    private readonly IEventAggregator eventAggregator;
    private readonly INetworkBindingService networkBindingService;
    private readonly IVpnKillSwitchService vpnKillSwitchService;
    private readonly Logger logger;
    private static readonly Logger StaticLogger = LogManager.GetCurrentClassLogger();
    private static readonly string[] FallbackPythonCandidates = ["python3", "python", "/usr/bin/python3", "/usr/local/bin/python3"];

    private readonly ConcurrentDictionary<int, LibTorrentDownloadTask> tasks = new();
    private readonly ConcurrentDictionary<string, int> infoHashToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, bool> metadataPersistedTorrentIds = new();
    private readonly HashSet<int> torrentsHaltedByKillSwitch = new();

    private readonly HttpClient httpClient;
    private readonly bool ownsHttpClient;
    private CancellationTokenSource syncCts;
    private Task syncLoopTask;
    private Process daemonProcess;

    private bool isRunning;
    private bool disposed;
    private bool isHaltedByKillSwitch;
    private string activeVersion;

    public string ProtocolName => "BitTorrent";

    public string EngineId => "LibTorrent";

    public string DisplayName => $"libtorrent {this.ActiveVersion} (Rasterbar C++)";

    public string Version => $"{this.ActiveVersion} (libtorrent-rasterbar)";

    public string ActiveVersion => this.activeVersion;

    public IReadOnlyList<string> SupportedVersions { get; } = new[] { "1.2.20", "2.1.1" };

    public string Description => this.ActiveVersion.StartsWith("1.2")
        ? "Stable, low-overhead C++ BitTorrent engine with traditional POSIX multithreaded I/O and clamped memory cache. Ideal for low-RAM devices, spinning HDDs, and network storage."
        : "High-performance C++20 BitTorrent engine with modern asynchronous disk I/O, BitTorrent v2 Merkle trees, and LEDBAT uTP.";

    public bool IsAvailable => CheckNativeAvailability() || IsRpcEndpointConfigured();

    public bool IsHaltedByKillSwitch => this.isHaltedByKillSwitch;

    public TorrentEngineCapabilities Capabilities => this.GetCapabilitiesForVersion(this.ActiveVersion);

    public TorrentEngineCapabilities GetCapabilitiesForVersion(string version)
    {
        var isV2 = !string.IsNullOrWhiteSpace(version) && (version.StartsWith("2.") || version.StartsWith('2'));
        return new TorrentEngineCapabilities
        {
            SupportsUtp = true,
            SupportsDht = true,
            SupportsPex = true,
            SupportsLpd = true,
            SupportsV2Torrents = isV2,
            SupportsSequentialDownload = true,
            SupportsFastResume = true,
            SupportsCustomPiecePickers = false,
            SupportsDynamicRateLimits = true,
            SupportsSparseAllocation = true,
            SupportsMemoryMappedIo = isV2,
            SupportsEncryptionToggle = true,
        };
    }

    public async Task<bool> SwitchVersionAsync(string targetVersion, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(targetVersion))
        {
            return false;
        }

        var normalized = NormalizeVersion(targetVersion);
        if (!this.SupportedVersions.Contains(normalized))
        {
            return false;
        }

        if (string.Equals(this.activeVersion, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        this.logger.Info("Switching LibTorrent engine version from {0} to {1}", this.activeVersion, normalized);

        var wasRunning = this.isRunning;
        if (wasRunning)
        {
            await this.StopAsync();
        }

        this.activeVersion = normalized;

        if (wasRunning)
        {
            await this.StartAsync();
        }

        return true;
    }

    public Task RecheckNetworkInterfacesAsync(bool forceRebind, CancellationToken cancellationToken = default)
        => this.ApplyConfiguredSessionAsync();

    public Task ClearDhtCacheAsync(bool bootstrapNodes, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public LibTorrentDownloadEngine(
        IConfigService configService,
        IStoragePathService storagePathService,
        ICategoryService categoryService,
        IDiskProvider diskProvider,
        IEventAggregator eventAggregator,
        HttpClient httpClient = null)
        : this(configService, storagePathService, categoryService, diskProvider, eventAggregator, null, null, httpClient)
    {
    }

    public LibTorrentDownloadEngine(
        IConfigService configService,
        IStoragePathService storagePathService,
        ICategoryService categoryService,
        IDiskProvider diskProvider,
        IEventAggregator eventAggregator,
        INetworkBindingService networkBindingService,
        IVpnKillSwitchService vpnKillSwitchService,
        HttpClient httpClient = null)
    {
        this.configService = configService;
        this.storagePathService = storagePathService;
        this.categoryService = categoryService;
        this.diskProvider = diskProvider;
        this.eventAggregator = eventAggregator;
        this.networkBindingService = networkBindingService;
        this.vpnKillSwitchService = vpnKillSwitchService;
        this.logger = LogManager.GetCurrentClassLogger();

        var cfgVer = this.configService.ActiveTorrentEngineVersion;
        this.activeVersion = !string.IsNullOrWhiteSpace(cfgVer) ? NormalizeVersion(cfgVer) : "2.1.1";

        if (httpClient != null)
        {
            this.httpClient = httpClient;
            this.ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(5),
            };

            this.httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10),
            };
            this.ownsHttpClient = true;
        }
    }

    public async Task<EngineHealthCheckResult> ProbeHealthAsync()
    {
        var sw = Stopwatch.StartNew();
        var rpcUrl = this.GetRpcUrl();
        var checks = new List<string>();
        var warnings = new List<string>();

        try
        {
            var session = await this.SendRpcRequestAsync("session_status", new Dictionary<string, object>());
            sw.Stop();

            checks.Add($"libtorrent RPC service reachable at {rpcUrl} (Latency: {sw.ElapsedMilliseconds} ms)");
            checks.Add($"Engine Version: {this.Version}");

            return new EngineHealthCheckResult
            {
                IsHealthy = true,
                StatusMessage = $"libtorrent daemon is healthy and responding ({sw.ElapsedMilliseconds}ms).",
                DependencyChecks = checks,
                Warnings = warnings,
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            var nativeLib = GetNativeLibraryPath();
            var pythonBin = FindPythonBinary();
            if (!string.IsNullOrWhiteSpace(nativeLib))
            {
                checks.Add($"libtorrent shared library found: {nativeLib}");
            }

            if (!string.IsNullOrWhiteSpace(pythonBin))
            {
                checks.Add($"Python interpreter found: {pythonBin}");
            }

            var scriptPath = ResolveDaemonScriptPath();
            checks.Add($"libtorrent RPC connection to {rpcUrl} failed: {ex.Message}");
            if (!string.IsNullOrWhiteSpace(pythonBin) && !string.IsNullOrWhiteSpace(scriptPath))
            {
                checks.Add($"Daemon sidecar script: {scriptPath}");
                warnings.Add("libtorrent RPC is not responding. The embedded sidecar will auto-spawn when the engine is started.");

                return new EngineHealthCheckResult
                {
                    IsHealthy = true,
                    StatusMessage = "libtorrent is ready (embedded sidecar can spawn on switch).",
                    DependencyChecks = checks,
                    Warnings = warnings,
                };
            }

            if (string.IsNullOrWhiteSpace(nativeLib) && string.IsNullOrWhiteSpace(pythonBin))
            {
                warnings.Add("Neither a running libtorrent daemon nor native libtorrent-rasterbar shared library was detected.");
            }
            else
            {
                warnings.Add("libtorrent RPC is not responding, and the embedded sidecar cannot be spawned.");
            }

            return new EngineHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = $"libtorrent engine is unavailable at {rpcUrl}.",
                DependencyChecks = checks,
                Warnings = warnings,
            };
        }
    }

    public Task<EngineHealthCheckResult> ProbeVersionHealthAsync(string version)
    {
        if (!TryResolveSupportedVersion(version, out var normalized))
        {
            return Task.FromResult(new EngineHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = $"libtorrent version '{version}' is not supported.",
                Warnings = new List<string> { $"Supported versions: {string.Join(", ", this.SupportedVersions)}" },
            });
        }

        if (string.Equals(this.activeVersion, normalized, StringComparison.OrdinalIgnoreCase))
        {
            return this.ProbeHealthAsync();
        }

        return this.ProbeInactiveVersionHealthAsync(normalized);
    }

    private async Task<EngineHealthCheckResult> ProbeInactiveVersionHealthAsync(string normalizedVersion)
    {
        var sw = Stopwatch.StartNew();
        var rpcUrl = GetRpcUrlForVersion(normalizedVersion);
        var checks = new List<string>();
        var warnings = new List<string>
        {
            $"Probing libtorrent {normalizedVersion} while {this.activeVersion} is the active build.",
        };

        try
        {
            await this.SendRpcRequestAsync(rpcUrl, "session_status", new Dictionary<string, object>());
            sw.Stop();

            checks.Add($"libtorrent {normalizedVersion} RPC service reachable at {rpcUrl} (Latency: {sw.ElapsedMilliseconds} ms)");

            return new EngineHealthCheckResult
            {
                IsHealthy = true,
                StatusMessage = $"libtorrent {normalizedVersion} daemon is healthy and responding ({sw.ElapsedMilliseconds}ms).",
                DependencyChecks = checks,
                Warnings = warnings,
            };
        }
        catch (Exception ex)
        {
            sw.Stop();
            var pythonBin = FindPythonBinary(normalizedVersion);
            var scriptPath = ResolveDaemonScriptPath();
            if (!string.IsNullOrWhiteSpace(pythonBin) && !string.IsNullOrWhiteSpace(scriptPath))
            {
                checks.Add($"Python interpreter for libtorrent {normalizedVersion}: {pythonBin}");
                checks.Add($"Daemon sidecar script: {scriptPath}");

                return new EngineHealthCheckResult
                {
                    IsHealthy = true,
                    StatusMessage = $"libtorrent {normalizedVersion} is ready (embedded sidecar can spawn on switch).",
                    DependencyChecks = checks,
                    Warnings = warnings,
                };
            }

            checks.Add($"libtorrent {normalizedVersion} RPC connection to {rpcUrl} failed: {ex.Message}");
            warnings.Add($"No running daemon or sidecar dependencies were detected for libtorrent {normalizedVersion}.");

            return new EngineHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = $"libtorrent {normalizedVersion} is unavailable.",
                DependencyChecks = checks,
                Warnings = warnings,
            };
        }
    }

    public async Task StartAsync()
    {
        if (this.isRunning)
        {
            return;
        }

        this.logger.Info("Starting libtorrent engine session...");

        await this.EnsureDaemonRunningAsync();

        await this.ConfigureSessionSettingsAsync();

        this.isRunning = true;
        this.syncCts = new CancellationTokenSource();
        this.syncLoopTask = Task.Run(() => this.PollSessionLoopAsync(this.syncCts.Token));

        this.logger.Info("libtorrent engine started successfully.");
    }

    public async Task StopAsync()
    {
        if (!this.isRunning)
        {
            return;
        }

        this.logger.Info("Stopping libtorrent engine session...");
        this.isRunning = false;

        if (this.syncCts != null)
        {
            this.syncCts.Cancel();
            try
            {
                if (this.syncLoopTask != null)
                {
                    await Task.WhenAny(this.syncLoopTask, Task.Delay(2000, CancellationToken.None));
                }
            }
            catch (Exception ex)
            {
                this.logger.Trace(ex, "Exception while awaiting libtorrent sync loop task on shutdown");
            }

            Dispose(true);
        }

        if (this.daemonProcess != null && !this.daemonProcess.HasExited)
        {
            try
            {
                try
                {
                    this.daemonProcess.CancelOutputRead();
                    this.daemonProcess.CancelErrorRead();
                }
                catch (InvalidOperationException ex)
                {
                    this.logger.Trace(ex, "Daemon read was not active or already cancelled");
                }

                this.daemonProcess.Kill(entireProcessTree: true);
                this.daemonProcess.Dispose();
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error terminating libtorrent daemon child process.");
            }
            finally
            {
                this.daemonProcess = null;
            }
        }

        this.tasks.Clear();
        this.infoHashToId.Clear();
        this.metadataPersistedTorrentIds.Clear();
    }

    public async Task<IDownloadTask> AddTorrentAsync(Torrent torrent, byte[] torrentFileBytes = null, string magnetUri = null)
    {
        if (!this.isRunning)
        {
            await this.StartAsync();
        }

        var savePath = this.ResolveSavePath(torrent);
        var task = new LibTorrentDownloadTask(this, torrent.Id, torrent.InfoHash, torrent.Name, torrent.TotalSize, torrent.Category);

        try
        {
            var addArgs = new Dictionary<string, object>
            {
                ["save_path"] = savePath,
                ["name"] = torrent.Name,
                ["info_hash"] = torrent.InfoHash,
            };

            var hasTorrentFile = torrentFileBytes is { Length: > 0 };

            // A .torrent file already carries its announce URL(s). Adding the
            // model's primary tracker again can create a duplicate tracker
            // entry in libtorrent. In private swarms this can leave the
            // handle with peer candidates that never complete handshakes.
            // Magnets and info-hash-only adds still need the model tracker.
            if (!hasTorrentFile && !string.IsNullOrWhiteSpace(torrent.TrackerUrl))
            {
                addArgs["trackers"] = new List<string> { torrent.TrackerUrl };
            }

            if (torrentFileBytes != null && torrentFileBytes.Length > 0)
            {
                addArgs["ti"] = Convert.ToBase64String(torrentFileBytes);
            }
            else if (!string.IsNullOrWhiteSpace(magnetUri))
            {
                addArgs["url"] = magnetUri;
            }
            else
            {
                var trackers = !string.IsNullOrWhiteSpace(torrent.TrackerUrl) ? new[] { torrent.TrackerUrl } : null;
                addArgs["url"] = MagnetLinkParser.BuildMagnetUri(torrent.InfoHash, trackers: trackers);
            }

            if (torrent.SequentialDownload)
            {
                addArgs["sequential_download"] = true;
            }

            if (torrent.FirstLastPiecePriority)
            {
                addArgs["first_last_piece_priority"] = true;
            }

            if (torrent.InitialSeeding)
            {
                addArgs["super_seeding"] = true;
            }

            task.IsSuperSeeding = torrent.InitialSeeding;

            await this.SendRpcRequestAsync("add_torrent", addArgs);
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to dispatch add_torrent to libtorrent for {0}.", torrent.Name);
            throw;
        }

        this.tasks[torrent.Id] = task;
        if (!string.IsNullOrWhiteSpace(torrent.InfoHash))
        {
            this.infoHashToId[torrent.InfoHash] = torrent.Id;
        }

        if (!string.IsNullOrWhiteSpace(torrent.V2InfoHash))
        {
            this.infoHashToId[torrent.V2InfoHash] = torrent.Id;
        }

        this.logger.Info("libtorrent: Ingested torrent {0} ({1}) to {2}", torrent.Name, torrent.InfoHash, savePath);
        return task;
    }

    public async Task RemoveTorrentAsync(int torrentId, bool deleteFiles)
    {
        if (this.tasks.TryRemove(torrentId, out var task))
        {
            this.metadataPersistedTorrentIds.TryRemove(torrentId, out _);
            this.infoHashToId.TryRemove(task.InfoHash, out _);
            foreach (var kvp in this.infoHashToId)
            {
                if (kvp.Value == torrentId)
                {
                    this.infoHashToId.TryRemove(kvp.Key, out _);
                }
            }

            try
            {
                await this.SendRpcRequestAsync("remove_torrent", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["delete_files"] = deleteFiles,
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error dispatching remove_torrent to libtorrent for {0}", task.InfoHash);
            }

            this.logger.Info("libtorrent: Removed torrent {0} (deleteFiles: {1})", task.InfoHash, deleteFiles);
        }
    }

    public async Task PauseTorrentAsync(int torrentId)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            task.Status = TorrentStatus.Paused;
            try
            {
                await this.SendRpcRequestAsync("pause_torrent", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error dispatching pause_torrent to libtorrent for id {0}", torrentId);
            }

            this.logger.Info("libtorrent: Paused torrent id {0}", torrentId);
        }
    }

    public async Task ResumeTorrentAsync(int torrentId)
    {
        if (this.isHaltedByKillSwitch)
        {
            this.logger.Warn("Cannot resume torrent id {0}: VPN Kill Switch is active (fail-closed).", torrentId);
            return;
        }

        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            task.Status = task.Progress >= 1.0 ? TorrentStatus.Seeding : TorrentStatus.Downloading;
            try
            {
                await this.SendRpcRequestAsync("resume_torrent", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error dispatching resume_torrent to libtorrent for id {0}", torrentId);
            }

            this.logger.Info("libtorrent: Resumed torrent id {0}", torrentId);
        }
    }

    public async Task PauseAllTorrentsAsync()
    {
        foreach (var task in this.tasks.Values)
        {
            if (task.Status is TorrentStatus.Paused or TorrentStatus.Stopped or TorrentStatus.Queued or TorrentStatus.Completed or TorrentStatus.QueuedForChecking)
            {
                continue;
            }

            await this.PauseTorrentAsync(task.TorrentId);
        }
    }

    public Task PauseAllAsync() => this.PauseAllTorrentsAsync();

    public Task PauseForSchedulerAsync() => this.PauseAllTorrentsAsync();

    public async Task ResumeAllTorrentsAsync()
    {
        if (this.isHaltedByKillSwitch)
        {
            this.logger.Warn("Cannot resume all torrents: VPN Kill Switch is active (fail-closed).");
            return;
        }

        foreach (var task in this.tasks.Values)
        {
            if (task.Status == TorrentStatus.Paused)
            {
                await this.ResumeTorrentAsync(task.TorrentId);
            }
        }
    }

    public Task ResumeAllAsync() => this.ResumeAllTorrentsAsync();

    public Task ResumeFromSchedulerAsync() => this.ResumeAllTorrentsAsync();

    public void Handle(ConfigSavedEvent message)
    {
        if (!this.isRunning)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await this.ApplyConfiguredSessionAsync();
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error updating libtorrent session settings on config change.");
            }
        });
    }

    public Task ApplyConfiguredSessionAsync()
    {
        if (!this.isRunning)
        {
            return Task.CompletedTask;
        }

        return this.ConfigureSessionSettingsAsync();
    }

    public void Handle(VpnKillSwitchTriggeredEvent message)
    {
        this.logger.Error("VPN Kill Switch drop detected for interface '{0}'. Halting LibTorrent engine transfers.", message.InterfaceName);
        this.isHaltedByKillSwitch = true;

        TorrentEngineNetworkHelper.HaltActiveTorrents(
            this.tasks.Values,
            this.torrentsHaltedByKillSwitch,
            t => t.TorrentId,
            t => t.Status,
            (t, s) => t.Status = s);

        _ = Task.Run(async () =>
        {
            try
            {
                await this.SendRpcRequestAsync("pause_session", new Dictionary<string, object>());
                await this.ConfigureSessionSettingsAsync();
            }
            catch (Exception ex)
            {
                this.logger.Trace(ex, "Failed to pause libtorrent session during killswitch halt");
            }
        }, this.syncCts?.Token ?? CancellationToken.None);
    }

    public void Handle(VpnInterfaceRestoredEvent message)
    {
        this.logger.Info("VPN interface '{0}' restored. Resuming LibTorrent engine transfers.", message.InterfaceName);
        this.isHaltedByKillSwitch = false;

        _ = Task.Run(async () =>
        {
            try
            {
                await this.ConfigureSessionSettingsAsync();
            }
            catch (Exception ex)
            {
                this.logger.Trace(ex, "Failed to update session settings during killswitch deactivation");
            }
        }, this.syncCts?.Token ?? CancellationToken.None);

        TorrentEngineNetworkHelper.ResumeHaltedTorrents(
            this.tasks,
            this.torrentsHaltedByKillSwitch,
            t => t.Status,
            (t, s) => t.Status = s,
            t => t.Progress,
            id => _ = this.ResumeTorrentAsync(id));
    }

    public void Handle(NetworkBindingProviderSwitchedEvent message)
    {
        this.logger.Info("libtorrent: Network binding provider switched ({0} -> {1}). Recycling peer sessions.", message.PreviousProvider, message.NewProvider);
        _ = Task.Run(async () =>
        {
            try
            {
                await this.ConfigureSessionSettingsAsync();
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error updating libtorrent session settings on network binding switch.");
            }
        }, this.syncCts?.Token ?? CancellationToken.None);
    }

    public async Task ForceRecheckAsync(int torrentId)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            task.Status = TorrentStatus.Checking;
            try
            {
                await this.SendRpcRequestAsync("force_recheck", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error dispatching force_recheck for id {0}", torrentId);
            }

            this.logger.Info("libtorrent: Initiated recheck for torrent id {0}", torrentId);
        }
    }

    public async Task ForceAnnounceAsync(int torrentId)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                var args = new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                };
                AddLibTorrentAnnounceSettings(this.configService, args);
                await this.SendRpcRequestAsync("force_reannounce", args);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error dispatching force_reannounce for id {0}", torrentId);
            }
        }
    }

    public async Task<IReadOnlyList<string>> AddTrackersAsync(int torrentId, IEnumerable<string> trackers)
    {
        var trackerList = trackers?.Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            ?? new List<string>();
        if (trackerList.Count == 0)
        {
            return Array.Empty<string>();
        }

        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("add_trackers", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["trackers"] = trackerList.ToArray(),
                });
                return trackerList;
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error adding trackers in libtorrent for {0}", torrentId);
            }
        }

        return Array.Empty<string>();
    }

    public async Task RemoveTrackersAsync(int torrentId, IEnumerable<string> trackers)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("remove_trackers", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["trackers"] = trackers.ToArray(),
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error removing trackers in libtorrent for {0}", torrentId);
            }
        }
    }

    public async Task SetFilePriorityAsync(int torrentId, string filePath, int priority)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("set_file_priorities", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["file_path"] = filePath,
                    ["priority"] = priority,
                });
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting file priority in libtorrent for {0} (file: {1}, priority: {2})", torrentId, filePath, priority);
            }
        }
    }

    public async Task SetSequentialDownloadAsync(int torrentId, bool enabled)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("set_sequential_download", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["enabled"] = enabled,
                });
                this.logger.Info("libtorrent: Set sequential download for torrent id {0}: {1}", torrentId, enabled);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting sequential download in libtorrent for {0}", torrentId);
            }
        }
    }

    public async Task SetFirstLastPiecePriorityAsync(int torrentId, bool enabled)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("set_first_last_piece_priority", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["enabled"] = enabled,
                });
                this.logger.Info("libtorrent: Set first/last piece priority for torrent id {0}: {1}", torrentId, enabled);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting first/last piece priority in libtorrent for {0}", torrentId);
            }
        }
    }

    public async Task SetSuperSeedingAsync(int torrentId, bool enabled)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("set_super_seeding", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["enabled"] = enabled,
                });
                task.IsSuperSeeding = enabled;
                this.logger.Info("libtorrent: Set super seeding for torrent id {0}: {1}", torrentId, enabled);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting super seeding in libtorrent for {0}", torrentId);
            }
        }
    }

    private static void AddLibTorrentAnnounceSettings(IConfigService config, IDictionary<string, object> args)
    {
        var (announceToAllTiers, announceToAllTrackers) = MultiTrackerAnnouncePolicy.ResolveLibTorrentAnnounceSettings(config);
        args["announce_to_all_tiers"] = announceToAllTiers;
        args["announce_to_all_trackers"] = announceToAllTrackers;
    }

    public async Task<Dictionary<string, object>> ConfigureSessionSettingsAsync()
    {
        var boundIp = this.ResolveBoundIpv4Address();
        var port = this.configService?.ListeningPort > 0 ? this.configService.ListeningPort : 6882;
        var listenHost = boundIp;
        if (IPAddress.TryParse(boundIp, out var boundAddress) &&
            boundAddress.AddressFamily == AddressFamily.InterNetworkV6)
        {
            listenHost = $"[{boundIp}]";
        }

        var listenInterfaces = $"{listenHost}:{port}";

        var limits = TorrentSessionLimits.FromConfig(this.configService);
        var maxDownloadSpeedKbps = limits.DownloadSpeedKbps;
        var maxUploadSpeedKbps = limits.UploadSpeedKbps;

        var proxyType = this.configService?.ProxyType?.ToLowerInvariant();
        var proxyConfigured = !string.IsNullOrWhiteSpace(proxyType) &&
            !string.Equals(proxyType, "none", StringComparison.OrdinalIgnoreCase);

        var isAnonymous = this.configService?.AnonymousMode ?? false;

        // DHT UDP is sent on the listen socket. libtorrent 1.2 and 2.1 do not
        // carry those packets through proxy_peer_connections or force_proxy.
        var enableDht = (this.configService?.EnableDht ?? true) && !isAnonymous && !proxyConfigured;

        // Wildcard listen still lets libtorrent open eth0 sockets. Pin outbound
        // to the configured VPN device and current address so tracker announces
        // and peer connections cannot miss the tunnel and die on the killswitch.
        var outgoingInterfaces = TorrentEngineNetworkHelper.ResolveOutgoingInterfaces(boundIp, this.configService);

        var sessionArgs = new Dictionary<string, object>
        {
            ["download_rate_limit"] = maxDownloadSpeedKbps > 0 ? maxDownloadSpeedKbps * 1024 : 0,
            ["upload_rate_limit"] = maxUploadSpeedKbps > 0 ? maxUploadSpeedKbps * 1024 : 0,
            ["listen_interfaces"] = listenInterfaces,
            ["outgoing_interfaces"] = outgoingInterfaces,
            ["listening_port"] = port,
            ["enable_dht"] = enableDht,
            ["anonymous_mode"] = isAnonymous,
            ["enable_upnp"] = (this.configService?.UpnpEnabled ?? false) && !isAnonymous,
        };

        AddLibTorrentAnnounceSettings(this.configService, sessionArgs);

        if (proxyConfigured)
        {
            sessionArgs["proxy_type"] = proxyType;
            sessionArgs["proxy_hostname"] = this.configService?.ProxyHost ?? string.Empty;
            sessionArgs["proxy_port"] = this.configService?.ProxyPort ?? 0;
            sessionArgs["proxy_auth_enabled"] = this.configService?.ProxyAuthEnabled ?? false;
            sessionArgs["proxy_username"] = this.configService?.ProxyUsername ?? string.Empty;
            sessionArgs["proxy_password"] = this.configService?.ProxyPassword ?? string.Empty;
            sessionArgs["force_proxy"] = this.configService?.ForceProxy ?? false;
            sessionArgs["proxy_peer_connections"] = true;
            sessionArgs["proxy_tracker_connections"] = true;
            sessionArgs["proxy_hostnames"] = true;
        }
        else
        {
            sessionArgs["proxy_type"] = "none";
            sessionArgs["proxy_hostname"] = string.Empty;
            sessionArgs["proxy_port"] = 0;
            sessionArgs["proxy_auth_enabled"] = false;
            sessionArgs["proxy_username"] = string.Empty;
            sessionArgs["proxy_password"] = string.Empty;
            sessionArgs["force_proxy"] = false;
        }

        if (enableDht
            && DhtPolicy.ShouldAutoBootstrap(this.configService)
            && !string.IsNullOrWhiteSpace(this.configService?.DhtBootstrapNodes))
        {
            sessionArgs["dht_bootstrap_nodes"] = this.configService.DhtBootstrapNodes;
        }

        if (proxyConfigured && !isAnonymous && (this.configService?.EnableDht ?? true))
        {
            this.logger.Info("Proxy leak prevention active: DHT disabled so announces stay off the clearnet.");
        }

        LibTorrentDhtSettingsMapper.ApplyToSessionArgs(this.configService, sessionArgs);

        this.AddLibTorrentConnectionLimits(sessionArgs);

        try
        {
            var response = await this.SendRpcRequestAsync("set_settings", sessionArgs);
            this.logger.Info(
                "libtorrent: Updated session settings (listen={0}, proxy={1}, dht={2}, anonymous={3}, dlLimit={4}, ulLimit={5}, activeDl={6}, activeSeed={7}, activeTotal={8}, activeChecking={9}, connections={10}, uploadSlots={11})",
                listenInterfaces,
                sessionArgs["proxy_type"],
                sessionArgs["enable_dht"],
                sessionArgs["anonymous_mode"],
                sessionArgs["download_rate_limit"],
                sessionArgs["upload_rate_limit"],
                sessionArgs["active_downloads"],
                sessionArgs["active_seeds"],
                sessionArgs["active_limit"],
                sessionArgs["active_checking"],
                limits.GlobalConnections,
                sessionArgs["unchoke_slots_limit"]);
            return response;
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Error configuring libtorrent session settings.");
            return null;
        }
    }

    internal string ResolveBoundIpv4Address()
    {
        return TorrentEngineNetworkHelper.ResolveBoundIpv4Address(
            this.isHaltedByKillSwitch,
            this.vpnKillSwitchService,
            this.configService,
            this.networkBindingService);
    }

    public async Task SetRateLimitsAsync(int maxDownloadKbps, int maxUploadKbps)
    {
        try
        {
            var args = new Dictionary<string, object>
            {
                ["download_rate_limit"] = maxDownloadKbps * 1024,
                ["upload_rate_limit"] = maxUploadKbps * 1024,
            };
            this.AddLibTorrentConnectionLimits(args);

            await this.SendRpcRequestAsync("set_settings", args);
            this.logger.Info(
                "libtorrent: Set rate limits: DL {0} KB/s, UL {1} KB/s, connections={2}, perTorrent={3}, uploadSlots={4}, halfOpen={5}",
                maxDownloadKbps,
                maxUploadKbps,
                args.TryGetValue("connections_limit", out var connections) ? connections : 0,
                args.TryGetValue("max_connections_per_torrent", out var perTorrent) ? perTorrent : 0,
                args.TryGetValue("unchoke_slots_limit", out var uploadSlots) ? uploadSlots : -1,
                args.TryGetValue("half_open_limit", out var halfOpen) ? halfOpen : 0);
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Error setting rate limits in libtorrent");
        }
    }

    public async Task SetTorrentRateLimitsAsync(int torrentId, int maxDownloadKbps, int maxUploadKbps)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                var args = new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["download_limit"] = maxDownloadKbps * 1024,
                    ["upload_limit"] = maxUploadKbps * 1024,
                };

                await this.SendRpcRequestAsync("set_torrent_limits", args);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting torrent rate limits in libtorrent for {0}", torrentId);
            }
        }
    }

    public async Task SetTorrentPrivateStatusAsync(int torrentId, bool isPrivate)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                await this.SendRpcRequestAsync("set_torrent_private", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["is_private"] = isPrivate,
                });
                this.logger.Info("libtorrent: Updated BEP 27 settings for {0} (IsPrivate: {1})", task.InfoHash, isPrivate);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Error setting private status in libtorrent for {0}", torrentId);
            }
        }
    }

    public async Task MoveTorrentFilesAsync(int torrentId, string newSavePath, bool moveFiles = true)
    {
        if (this.tasks.TryGetValue(torrentId, out var task))
        {
            try
            {
                var response = await this.SendRpcRequestAsync("move_storage", new Dictionary<string, object>
                {
                    ["info_hash"] = task.InfoHash,
                    ["save_path"] = newSavePath,
                    ["flags"] = moveFiles ? MoveStorageAlwaysReplaceFiles : MoveStorageResetSavePath,
                });
                EnsureLibTorrentMoveStorageSuccess(response, torrentId);
            }
            catch (Exception ex)
            {
                this.logger.Error(ex, "Error moving storage in libtorrent for {0}", torrentId);
                throw;
            }
        }
    }

    public async Task<bool> RenameFileAsync(int torrentId, string oldRelativePath, string newRelativePath)
    {
        if (string.IsNullOrWhiteSpace(oldRelativePath) || string.IsNullOrWhiteSpace(newRelativePath))
        {
            return false;
        }

        if (!this.tasks.TryGetValue(torrentId, out var task))
        {
            this.logger.Warn("Cannot rename file: torrent {0} not found in libtorrent engine", torrentId);
            return false;
        }

        try
        {
            var response = await this.SendRpcRequestAsync("rename_file", new Dictionary<string, object>
            {
                ["info_hash"] = task.InfoHash,
                ["old_path"] = oldRelativePath,
                ["new_path"] = newRelativePath,
            });

            return IsLibTorrentRenameSuccess(response);
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "Failed to rename file in torrent {0} from '{1}' to '{2}'", torrentId, oldRelativePath, newRelativePath);
            return false;
        }
    }

    public async Task<bool> RenameFolderAsync(int torrentId, string oldRelativeFolder, string newRelativeFolder)
    {
        if (string.IsNullOrWhiteSpace(oldRelativeFolder) || string.IsNullOrWhiteSpace(newRelativeFolder))
        {
            return false;
        }

        if (!this.tasks.TryGetValue(torrentId, out var task))
        {
            this.logger.Warn("Cannot rename folder: torrent {0} not found in libtorrent engine", torrentId);
            return false;
        }

        try
        {
            var response = await this.SendRpcRequestAsync("rename_folder", new Dictionary<string, object>
            {
                ["info_hash"] = task.InfoHash,
                ["old_folder"] = oldRelativeFolder,
                ["new_folder"] = newRelativeFolder,
            });

            return IsLibTorrentRenameSuccess(response);
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "Failed to rename folder in torrent {0} from '{1}' to '{2}'", torrentId, oldRelativeFolder, newRelativeFolder);
            return false;
        }
    }

    private static bool IsLibTorrentRenameSuccess(Dictionary<string, object> response)
    {
        if (response == null)
        {
            return false;
        }

        if (response.TryGetValue("error", out var errorObj) && errorObj != null && !string.IsNullOrWhiteSpace(errorObj.ToString()))
        {
            return false;
        }

        return response.TryGetValue("status", out var statusObj) &&
                string.Equals(statusObj?.ToString(), "renamed", StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureLibTorrentMoveStorageSuccess(Dictionary<string, object> response, int torrentId)
    {
        if (response == null)
        {
            throw new InvalidOperationException($"libtorrent move_storage returned no response for torrent {torrentId}");
        }

        if (response.TryGetValue("error", out var errorObj) && errorObj != null && !string.IsNullOrWhiteSpace(errorObj.ToString()))
        {
            throw new InvalidOperationException($"libtorrent move_storage failed for torrent {torrentId}: {errorObj}");
        }

        if (!response.TryGetValue("status", out var statusObj) ||
            !string.Equals(statusObj?.ToString(), "storage_moved", StringComparison.OrdinalIgnoreCase))
        {
            var status = statusObj?.ToString() ?? "unknown";
            throw new InvalidOperationException($"libtorrent move_storage did not complete for torrent {torrentId} (status: {status})");
        }
    }

    public IDownloadTask GetTask(int torrentId)
    {
        this.tasks.TryGetValue(torrentId, out var task);
        return task;
    }

    public async Task<bool> DisconnectPeerAsync(int torrentId, string ip)
    {
        if (!this.tasks.TryGetValue(torrentId, out var task))
        {
            return false;
        }

        var cleanIp = TorrentEngineNetworkHelper.NormalizePeerIp(ip);
        if (string.IsNullOrWhiteSpace(cleanIp))
        {
            return false;
        }

        try
        {
            var response = await this.SendRpcRequestAsync("disconnect_peer", new Dictionary<string, object>
            {
                ["info_hash"] = task.InfoHash,
                ["ip"] = cleanIp,
            });

            if (response.TryGetValue("error", out var errorObj) && errorObj != null && !string.IsNullOrWhiteSpace(errorObj.ToString()))
            {
                return false;
            }

            var disconnected = 0;
            if (response.TryGetValue("disconnected", out var disconnectedObj) && disconnectedObj != null)
            {
                _ = int.TryParse(disconnectedObj.ToString(), out disconnected);
            }

            if (disconnected <= 0)
            {
                return false;
            }

            var remainingPeers = task.GetPeers()
                .Where(p => !TorrentEngineNetworkHelper.PeerAddressesMatch(cleanIp, p.Ip))
                .ToList();
            task.SetPeers(remainingPeers);
            return true;
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "libtorrent: failed to disconnect peer {0} on torrent {1}", ip, torrentId);
            return false;
        }
    }

    public IEnumerable<IDownloadTask> GetAllTasks()
    {
        return this.tasks.Values;
    }

    public TorrentEngineMetrics GetEngineMetrics() => new()
    {
        EngineId = this.EngineId,
        DisplayName = this.DisplayName,
        Version = this.Version,
        IsRunning = this.isRunning,
        ActiveTorrents = this.tasks.Count,
    };

    public TorrentResourceMetrics GetTorrentResourceMetrics(int torrentId) =>
        this.tasks.TryGetValue(torrentId, out var task) ? task.GetResourceMetrics() : null;

    public IReadOnlyList<TorrentResourceMetrics> GetAllTorrentResourceMetrics() =>
        this.tasks.Values.Select(t => t.GetResourceMetrics()).ToList();

    internal static IReadOnlyDictionary<string, long> MapFileProgress(JsonElement filePaths, JsonElement fileProgress)
    {
        var progressByPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var pathIndex = 0;
        foreach (var path in filePaths.EnumerateArray())
        {
            if (pathIndex >= fileProgress.GetArrayLength())
            {
                break;
            }

            var normalizedPath = path.GetString()?.Replace('\\', '/').TrimStart('/');
            if (!string.IsNullOrWhiteSpace(normalizedPath))
            {
                progressByPath[normalizedPath] = fileProgress[pathIndex].GetInt64();
            }

            pathIndex++;
        }

        return progressByPath;
    }

    public void Dispose()
    {
        if (!this.disposed)
        {
            this.disposed = true;
            this.StopAsync().GetAwaiter().GetResult();
            Dispose(true);
            if (this.daemonProcess != null && !this.daemonProcess.HasExited)
            {
                try
                {
                    this.daemonProcess.Kill(entireProcessTree: true);
                    this.daemonProcess.Dispose();
                }
                catch (Exception ex)
                {
                    this.logger.Trace(ex, "Failed to kill daemon process during libtorrent disposal");
                }
                finally
                {
                    this.daemonProcess = null;
                }
            }

            if (this.ownsHttpClient)
            {
                this.httpClient.Dispose();
            }
        }
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!disposing)
        {
            return;
        }

        this.syncCts?.Dispose();
        this.syncCts = null;
    }

    private async Task PollSessionLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var response = await this.SendRpcRequestAsync("get_torrents_status", new Dictionary<string, object>());
                if (response.TryGetValue("torrents", out var torrentsObj) && torrentsObj is JsonElement torrentsArray)
                {
                    foreach (var item in torrentsArray.EnumerateArray())
                    {
                        var hash = item.TryGetProperty("info_hash", out var h) ? h.GetString() : null;
                        if (string.IsNullOrWhiteSpace(hash) || !this.infoHashToId.TryGetValue(hash, out var torrentId))
                        {
                            continue;
                        }

                        if (this.tasks.TryGetValue(torrentId, out var task))
                        {
                            task.Progress = item.TryGetProperty("progress", out var p) ? p.GetDouble() : task.Progress;
                            task.DownloadSpeed = item.TryGetProperty("download_rate", out var dr) ? dr.GetInt64() : 0;
                            task.UploadSpeed = item.TryGetProperty("upload_rate", out var ur) ? ur.GetInt64() : 0;
                            task.DownloadedBytes = item.TryGetProperty("total_done", out var td) ? td.GetInt64() : task.DownloadedBytes;
                            task.UploadedBytes = item.TryGetProperty("total_uploaded", out var tu) ? tu.GetInt64() : task.UploadedBytes;

                            if (task.Progress <= 0.0 && task.DownloadedBytes > 0 && task.TotalSize > 0)
                            {
                                task.Progress = Math.Min(1.0, (double)task.DownloadedBytes / task.TotalSize);
                            }

                            var state = item.TryGetProperty("state", out var s) ? s.GetString() : string.Empty;
                            var daemonPaused = IsDaemonTorrentPaused(item);
                            var keepKillSwitchHalt = this.isHaltedByKillSwitch && task.Status == TorrentStatus.Paused;
                            var autoManaged = !keepKillSwitchHalt && IsDaemonTorrentAutoManaged(item);
                            task.Status = MapDaemonTorrentState(state, task.Progress, daemonPaused || keepKillSwitchHalt, task.Status, autoManaged);

                            if (item.TryGetProperty("super_seeding", out var superSeeding) &&
                                (superSeeding.ValueKind == JsonValueKind.True || superSeeding.ValueKind == JsonValueKind.False))
                            {
                                task.SyncSuperSeedingFromEngine(superSeeding.GetBoolean());
                            }

                            if (item.TryGetProperty("num_seeds", out var seeds))
                            {
                                task.ConnectedSeeders = seeds.GetInt32();
                            }

                            if (item.TryGetProperty("num_peers", out var peers))
                            {
                                task.ConnectedLeechers = ResolveConnectedLeechersFromLibtorrentStatus(task.ConnectedSeeders, peers.GetInt32());
                            }

                            if (item.TryGetProperty("piece_availability", out var pieceAvailability) && pieceAvailability.ValueKind == JsonValueKind.Array)
                            {
                                var availability = new int[pieceAvailability.GetArrayLength()];
                                var index = 0;
                                foreach (var piece in pieceAvailability.EnumerateArray())
                                {
                                    availability[index++] = piece.GetInt32();
                                }

                                task.PieceAvailability = availability;
                            }

                            if (item.TryGetProperty("file_paths", out var filePaths) && filePaths.ValueKind == JsonValueKind.Array)
                            {
                                if (item.TryGetProperty("file_progress", out var fileProgress) && fileProgress.ValueKind == JsonValueKind.Array)
                                {
                                    task.FileProgressBytes = MapFileProgress(filePaths, fileProgress);
                                }

                                if (filePaths.GetArrayLength() > 0 && this.metadataPersistedTorrentIds.TryAdd(torrentId, true))
                                {
                                    try
                                    {
                                        var fileSizes = item.TryGetProperty("file_sizes", out var sizes) && sizes.ValueKind == JsonValueKind.Array
                                            ? sizes.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0L).ToList()
                                            : new List<long>();
                                        var pieceLength = item.TryGetProperty("piece_length", out var pieceLengthElement) && pieceLengthElement.ValueKind == JsonValueKind.Number
                                            ? pieceLengthElement.GetInt32()
                                            : 0;
                                        var pieceCount = item.TryGetProperty("piece_count", out var pieceCountElement) && pieceCountElement.ValueKind == JsonValueKind.Number
                                            ? pieceCountElement.GetInt32()
                                            : 0;
                                        var totalSize = item.TryGetProperty("total_size", out var totalSizeElement) && totalSizeElement.ValueKind == JsonValueKind.Number
                                            ? totalSizeElement.GetInt64()
                                            : fileSizes.Sum();
                                        var resolvedName = item.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                                            ? nameElement.GetString()
                                            : null;
                                        var files = new List<TorrentFile>();
                                        long byteOffset = 0;
                                        var effectivePieceLength = Math.Max(1, pieceLength);
                                        var fileIndex = 0;
                                        foreach (var pathElement in filePaths.EnumerateArray())
                                        {
                                            if (pathElement.ValueKind != JsonValueKind.String)
                                            {
                                                continue;
                                            }

                                            var path = pathElement.GetString();
                                            var size = fileIndex < fileSizes.Count ? Math.Max(0, fileSizes[fileIndex]) : 0;
                                            var startPiece = (int)(byteOffset / effectivePieceLength);
                                            var endPiece = size > 0 ? (int)((byteOffset + size - 1) / effectivePieceLength) : startPiece;
                                            files.Add(new TorrentFile
                                            {
                                                TorrentId = torrentId,
                                                Path = path,
                                                Size = size,
                                                PieceOffset = startPiece,
                                                PieceCount = size > 0 ? endPiece - startPiece + 1 : 0,
                                                Priority = 1,
                                                Progress = 0.0,
                                            });
                                            byteOffset += size;
                                            fileIndex++;
                                        }

                                        this.eventAggregator.PublishEvent(new TorrentMetadataReceivedEvent
                                        {
                                            TorrentId = torrentId,
                                            InfoHash = hash.ToLowerInvariant(),
                                            Name = resolvedName,
                                            TotalSize = totalSize,
                                            PieceCount = pieceCount,
                                            PieceLength = pieceLength,
                                            Files = files,
                                        });
                                        this.logger.Info("Resolved and persisted libtorrent magnet metadata for torrent {0} ({1}): {2} files, {3} bytes", torrentId, hash, files.Count, totalSize);
                                    }
                                    catch (Exception ex)
                                    {
                                        this.metadataPersistedTorrentIds.TryRemove(torrentId, out _);
                                        this.logger.Warn(ex, "Failed to persist libtorrent metadata for torrent {0}", torrentId);
                                    }
                                }
                            }

                            if (item.TryGetProperty("peers", out var peersArray) && peersArray.ValueKind == JsonValueKind.Array)
                            {
                                var peerList = new List<PeerInfo>();
                                foreach (var peerElem in peersArray.EnumerateArray())
                                {
                                    var ip = peerElem.TryGetProperty("ip", out var addr) ? addr.GetString() : (peerElem.TryGetProperty("address", out addr) ? addr.GetString() : "unknown");
                                    var port = peerElem.TryGetProperty("port", out var prt) ? prt.GetInt32() : 0;
                                    var client = peerElem.TryGetProperty("client", out var cn) ? cn.GetString() : (peerElem.TryGetProperty("client_name", out cn) ? cn.GetString() : string.Empty);
                                    var flags = peerElem.TryGetProperty("flags", out var fs) ? (fs.ValueKind == JsonValueKind.String ? fs.GetString() : fs.ToString()) : string.Empty;
                                    var progress = peerElem.TryGetProperty("progress", out var prg) ? prg.GetDouble() : 0.0;
                                    var downSpeed = peerElem.TryGetProperty("download_rate", out var pdr) ? pdr.GetInt64() : (peerElem.TryGetProperty("down_speed", out pdr) ? pdr.GetInt64() : 0);
                                    var upSpeed = peerElem.TryGetProperty("upload_rate", out var pur) ? pur.GetInt64() : (peerElem.TryGetProperty("up_speed", out pur) ? pur.GetInt64() : 0);
                                    var totalDown = peerElem.TryGetProperty("total_download", out var ptd) ? ptd.GetInt64() : (peerElem.TryGetProperty("total_done", out ptd) ? ptd.GetInt64() : 0);
                                    var totalUp = peerElem.TryGetProperty("total_upload", out var ptu) ? ptu.GetInt64() : (peerElem.TryGetProperty("total_uploaded", out ptu) ? ptu.GetInt64() : 0);
                                    var isEncrypted = (peerElem.TryGetProperty("is_encrypted", out var enc) && enc.GetBoolean()) || (peerElem.TryGetProperty("encrypted", out enc) && enc.GetBoolean());
                                    var isUtp = (peerElem.TryGetProperty("is_utp", out var utp) && utp.GetBoolean()) || (peerElem.TryGetProperty("utp", out utp) && utp.GetBoolean());
                                    var isIncoming = (peerElem.TryGetProperty("is_incoming", out var inc) && inc.GetBoolean()) || (peerElem.TryGetProperty("incoming", out inc) && inc.GetBoolean());
                                    var isChoked = (peerElem.TryGetProperty("is_choked", out var chk) && chk.GetBoolean()) || (peerElem.TryGetProperty("peer_choking", out chk) && chk.GetBoolean());
                                    var isInterested = (peerElem.TryGetProperty("is_interested", out var inst) && inst.GetBoolean()) || (peerElem.TryGetProperty("peer_interested", out inst) && inst.GetBoolean());
                                    var clientIsChoked = (peerElem.TryGetProperty("client_is_choked", out var cchk) && cchk.GetBoolean()) || (peerElem.TryGetProperty("client_choking", out cchk) && cchk.GetBoolean());
                                    var clientIsInterested = (peerElem.TryGetProperty("client_is_interested", out var cinst) && cinst.GetBoolean()) || (peerElem.TryGetProperty("client_interested", out cinst) && cinst.GetBoolean());

                                    peerList.Add(new PeerInfo
                                    {
                                        Ip = ip ?? "unknown",
                                        Port = port,
                                        Client = client ?? string.Empty,
                                        Flags = flags ?? string.Empty,
                                        Progress = progress,
                                        DownloadSpeed = downSpeed,
                                        UploadSpeed = upSpeed,
                                        Downloaded = totalDown,
                                        Uploaded = totalUp,
                                        IsEncrypted = isEncrypted,
                                        IsChoked = isChoked,
                                        IsInterested = isInterested,
                                        ClientIsChoked = clientIsChoked,
                                        ClientIsInterested = clientIsInterested,
                                        IsIncoming = isIncoming,
                                        IsUtp = isUtp,
                                    });
                                }

                                if (peerList.Count > 0)
                                {
                                    task.ConnectedSeeders = Math.Max(task.ConnectedSeeders, peerList.Count(p => p.Progress >= 1.0));
                                    task.ConnectedLeechers = Math.Max(task.ConnectedLeechers, peerList.Count(p => p.Progress < 1.0));
                                }

                                task.SetPeers(peerList);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                this.logger.Trace(ex, "Libtorrent poll error, will retry on next tick");
            }

            try
            {
                await Task.Delay(1000, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private Task<Dictionary<string, object>> SendRpcRequestAsync(string method, Dictionary<string, object> arguments)
    {
        return this.SendRpcRequestAsync(this.GetRpcUrl(), method, arguments);
    }

    private async Task<Dictionary<string, object>> SendRpcRequestAsync(string rpcUrl, string method, Dictionary<string, object> arguments)
    {
        var payload = new Dictionary<string, object>
        {
            ["method"] = method,
            ["params"] = arguments,
            ["id"] = Random.Shared.Next(1, 1000000),
        };

        var json = payload.ToJson();
        using var request = new HttpRequestMessage(HttpMethod.Post, rpcUrl)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

        var response = await this.httpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsStringAsync();
        return content.FromJson<Dictionary<string, object>>() ?? new Dictionary<string, object>();
    }

    public static bool TryResolveSupportedVersion(string version, out string normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var trimmed = version.Trim().TrimStart('v', 'V');
        if (trimmed.StartsWith("1.2", StringComparison.Ordinal) || trimmed.StartsWith("1.", StringComparison.Ordinal))
        {
            normalized = "1.2.20";
            return true;
        }

        if (trimmed.StartsWith("2.1", StringComparison.Ordinal) || trimmed.StartsWith("2.0", StringComparison.Ordinal) || trimmed.StartsWith("2.", StringComparison.Ordinal))
        {
            normalized = "2.1.1";
            return true;
        }

        return false;
    }

    public static string NormalizeVersion(string version)
    {
        return TryResolveSupportedVersion(version, out var normalized) ? normalized : "2.1.1";
    }

    private string GetRpcUrl() => GetRpcUrlForVersion(this.ActiveVersion);

    private static string GetRpcUrlForVersion(string version)
    {
        var envUrl = Environment.GetEnvironmentVariable("LIBTORRENT_RPC_URL");
        if (!string.IsNullOrWhiteSpace(envUrl))
        {
            return envUrl;
        }

        var normalized = string.IsNullOrWhiteSpace(version) ? "2.1.1" : NormalizeVersion(version);
        if (normalized.StartsWith("1.2", StringComparison.Ordinal))
        {
            var v1Url = Environment.GetEnvironmentVariable("LIBTORRENT_1_2_RPC_URL");
            if (!string.IsNullOrWhiteSpace(v1Url))
            {
                return v1Url;
            }

            return "http://127.0.0.1:58846";
        }

        var v2Url = Environment.GetEnvironmentVariable("LIBTORRENT_2_1_RPC_URL");
        if (!string.IsNullOrWhiteSpace(v2Url))
        {
            return v2Url;
        }

        return "http://127.0.0.1:58847";
    }

    private static bool IsRpcEndpointConfigured()
    {
        return !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("LIBTORRENT_RPC_URL"));
    }

    private static bool CheckNativeAvailability()
    {
        try
        {
            var binary = GetNativeLibraryPath();
            return !string.IsNullOrWhiteSpace(binary);
        }
        catch
        {
            return false;
        }
    }

    private static string GetNativeLibraryPath()
    {
        var customPath = Environment.GetEnvironmentVariable("LIBTORRENT_PATH");
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
        {
            return customPath;
        }

        var candidatePaths = new[]
        {
            "/usr/lib/x86_64-linux-gnu",
            "/usr/lib/aarch64-linux-gnu",
            "/usr/lib",
            "/usr/lib64",
            "/usr/local/lib",
        };

        foreach (var dir in candidatePaths)
        {
            if (Directory.Exists(dir))
            {
                var matches = Directory.GetFiles(dir, "*libtorrent-rasterbar*.so*");
                if (matches.Length > 0)
                {
                    return matches[0];
                }
            }
        }

        return null;
    }

    private async Task EnsureDaemonRunningAsync()
    {
        try
        {
            // Test if already answering
            await this.SendRpcRequestAsync("session_status", new Dictionary<string, object>());
            return;
        }
        catch (Exception ex)
        {
            this.logger.Trace(ex, "Daemon not running yet, attempting to spawn embedded sidecar");
        }

        try
        {
            var pythonBinary = FindPythonBinary(this.activeVersion);
            if (string.IsNullOrWhiteSpace(pythonBinary))
            {
                this.logger.Warn("python3 not found; unable to automatically spawn libtorrent daemon sidecar.");
                return;
            }

            var scriptPath = ResolveDaemonScriptPath();
            if (string.IsNullOrWhiteSpace(scriptPath) || !File.Exists(scriptPath))
            {
                this.logger.Warn("libtorrent_daemon.py not found; unable to automatically spawn libtorrent daemon sidecar.");
                return;
            }

            var rpcUrl = this.GetRpcUrl();
            var port = (!string.IsNullOrWhiteSpace(this.ActiveVersion) && this.ActiveVersion.StartsWith("1.2")) ? 58846 : 58847;
            if (Uri.TryCreate(rpcUrl, UriKind.Absolute, out var uri) && uri.Port > 0)
            {
                port = uri.Port;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = pythonBinary, /* cmd-safe: fixed/admin-configured binary, args via ProcessStartInfo, no shell */ // nosemgrep
                Arguments = $"\"{scriptPath}\" --port {port} --bind 127.0.0.1 --listen-ip 0.0.0.0 --version-target {this.ActiveVersion}", /* cmd-safe: fixed/admin-configured binary, args via ProcessStartInfo, no shell */ // nosemgrep
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };

            this.logger.Info("Starting embedded libtorrent daemon sidecar: {0} {1}", pythonBinary, startInfo.Arguments);
            var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    this.logger.Trace("libtorrent daemon: {0}", e.Data);
                }
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    this.logger.Debug("libtorrent daemon err: {0}", e.Data);
                }
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            this.daemonProcess = process;

            for (var i = 0; i < 15; i++)
            {
                await Task.Delay(200, this.syncCts?.Token ?? CancellationToken.None);
                if (this.daemonProcess == null || this.daemonProcess.HasExited)
                {
                    this.logger.Warn("Embedded libtorrent daemon exited prematurely (ExitCode: {0}).", this.daemonProcess?.ExitCode);
                    break;
                }

                try
                {
                    await this.SendRpcRequestAsync("session_status", new Dictionary<string, object>());
                    this.logger.Info("Embedded libtorrent daemon sidecar is now responding on {0}.", rpcUrl);
                    return;
                }
                catch (Exception ex)
                {
                    this.logger.Trace(ex, "Daemon poll failed while waiting for sidecar startup");
                }
            }
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to start libtorrent daemon child process automatically.");
        }
    }

    private static string FindPythonBinary(string version = null)
    {
        var venvCandidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(version))
        {
            if (version.StartsWith("1.2"))
            {
                venvCandidates.Add("/opt/venvs/libtorrent-1.2/bin/python3");
                venvCandidates.Add("/opt/venvs/libtorrent-1.2/bin/python");
            }
            else if (version.StartsWith("2."))
            {
                venvCandidates.Add("/opt/venvs/libtorrent-2.1/bin/python3");
                venvCandidates.Add("/opt/venvs/libtorrent-2.1/bin/python");
            }
        }

        var candidates = venvCandidates.Concat(FallbackPythonCandidates);
        foreach (var c in candidates)
        {
            try
            {
                if (File.Exists(c))
                {
                    return c;
                }

                using var proc = Process.Start(new ProcessStartInfo /* cmd-safe: fixed/admin-configured binary, args via ProcessStartInfo, no shell */ // nosemgrep
                {
                    FileName = c, /* cmd-safe: fixed/admin-configured binary, args via ProcessStartInfo, no shell */ // nosemgrep
                    Arguments = "--version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                });
                if (proc != null)
                {
                    proc.WaitForExit(500);
                    if (proc.ExitCode == 0)
                    {
                        return c;
                    }
                }
            }
            catch (Exception ex)
            {
                StaticLogger.Trace(ex, "Candidate python executable failed to start or probe");
            }
        }

        return null;
    }

    private static string ResolveDaemonScriptPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "libtorrent_daemon.py"),
            Path.Combine(AppContext.BaseDirectory, "BitTorrent", "libtorrent_daemon.py"),
            "/app/libtorrent_daemon.py",
            Path.Combine(Path.GetTempPath(), "leecharr-libtorrent", "libtorrent_daemon.py"),
        };

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private string ResolveSavePath(Torrent torrent)
    {
        var defaultCompletedDir = this.storagePathService.GetCompletedDirectory(torrent.Category);
        return this.categoryService.GetSavePathForCategory(torrent.Category, defaultCompletedDir);
    }

    internal static int ResolveConnectedLeechersFromLibtorrentStatus(int numSeeds, int numPeers)
    {
        return Math.Max(0, numPeers - numSeeds);
    }

    internal static bool IsDaemonTorrentPaused(JsonElement item)
    {
        if (!item.TryGetProperty("paused", out var paused))
        {
            return false;
        }

        return paused.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => paused.TryGetInt64(out var number) && number != 0,
            JsonValueKind.String => bool.TryParse(paused.GetString(), out var parsed) && parsed,
            _ => false,
        };
    }

    private void AddLibTorrentConnectionLimits(IDictionary<string, object> sessionArgs)
    {
        var limits = TorrentSessionLimits.FromConfig(this.configService);
        if (limits.GlobalConnections > 0)
        {
            sessionArgs["connections_limit"] = limits.GlobalConnections;
        }

        if (limits.PerTorrentConnections > 0)
        {
            sessionArgs["max_connections_per_torrent"] = limits.PerTorrentConnections;
        }

        // libtorrent uses -1 for unlimited upload slots. 0 would unchoke nobody.
        // The UI value is per torrent. The session unchoke cap uses the same number
        // so eight slots cannot keep the whole session choked.
        sessionArgs["unchoke_slots_limit"] = limits.UploadSlots > 0 ? limits.UploadSlots : -1;
        if (limits.UploadSlots > 0)
        {
            sessionArgs["max_uploads_per_torrent"] = limits.UploadSlots;
        }

        var halfOpen = this.configService?.MaximumHalfOpenConnections ?? 0;
        if (halfOpen > 0)
        {
            sessionArgs["half_open_limit"] = halfOpen;
        }

        var activeDownloads = LibtorrentActiveSlotCount(limits.MaxDownloads);
        var activeSeeds = LibtorrentActiveSlotCount(limits.MaxSeeds);
        sessionArgs["active_downloads"] = activeDownloads;
        sessionArgs["active_seeds"] = activeSeeds;
        sessionArgs["active_limit"] = LibtorrentActiveTotal(limits.MaxTotal, limits.MaxDownloads, limits.MaxSeeds);

        // A check has to be able to finish for every torrent the queue allowed to start.
        // Capping this at 1 left the rest in checking, and each resume started the cycle again.
        sessionArgs["active_checking"] = activeDownloads;
    }

    internal static int LibtorrentActiveSlotCount(int configured)
    {
        return configured > 0 ? configured : 1_000_000;
    }

    internal static int LibtorrentActiveTotal(int maxTotal, int maxDownloads, int maxSeeds)
    {
        var downloads = LibtorrentActiveSlotCount(maxDownloads);
        var seeds = LibtorrentActiveSlotCount(maxSeeds);
        if (maxTotal > 0)
        {
            return Math.Max(maxTotal, Math.Max(downloads, seeds));
        }

        var sum = (long)downloads + seeds;
        return sum > 1_000_000 ? 1_000_000 : (int)sum;
    }

    internal static bool IsDaemonTorrentAutoManaged(JsonElement item)
    {
        if (!item.TryGetProperty("auto_managed", out var autoManaged))
        {
            return false;
        }

        return autoManaged.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => autoManaged.TryGetInt64(out var number) && number != 0,
            JsonValueKind.String => bool.TryParse(autoManaged.GetString(), out var parsed) && parsed,
            _ => false,
        };
    }

    internal static TorrentStatus MapDaemonTorrentState(string state, double progress, bool paused = false, TorrentStatus? currentStatus = null, bool autoManaged = false)
    {
        // Queue and stop holds are local. A status poll must not promote them back to downloading.
        if (currentStatus is TorrentStatus.Queued or TorrentStatus.Stopped or TorrentStatus.QueuedForChecking)
        {
            return currentStatus.Value;
        }

        // libtorrent 1.2+ keeps downloading or seeding in torrent_status.state while paused.
        // An auto-managed pause is the session queue, not a user pause.
        if (paused)
        {
            return autoManaged ? TorrentStatus.Queued : TorrentStatus.Paused;
        }

        var normalized = state?.ToLowerInvariant() ?? string.Empty;
        return normalized switch
        {
            "paused" => TorrentStatus.Paused,
            "checking_files" => TorrentStatus.Checking,
            "downloading_metadata" => TorrentStatus.Downloading,
            "downloading" => TorrentStatus.Downloading,
            "finished" => TorrentStatus.Completed,
            "seeding" => TorrentStatus.Seeding,
            "allocating" => TorrentStatus.Downloading,
            "checking_resume_data" => TorrentStatus.Checking,
            "" => progress >= 1.0 ? TorrentStatus.Seeding : TorrentStatus.Downloading,
            _ => TorrentStatus.Error,
        };
    }
}

public class LibTorrentDownloadTask : BaseDaemonDownloadTask
{
    private readonly LibTorrentDownloadEngine engine;

    public LibTorrentDownloadTask(
        LibTorrentDownloadEngine engine,
        int torrentId,
        string infoHash,
        string name,
        long totalSize,
        string category = null)
        : base(torrentId, infoHash, name, totalSize, category)
    {
        this.engine = engine;
    }

    public Task<bool> DisconnectPeerAsync(string ip) => this.engine.DisconnectPeerAsync(this.TorrentId, ip);
}
