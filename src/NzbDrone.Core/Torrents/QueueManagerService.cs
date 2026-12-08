// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Torrents;

public class QueueManagerService : IQueueManagerService, IHandle<TorrentStatusChangedEvent>, IHandle<TorrentAddedEvent>, IHandle<TorrentDeletedEvent>, IHandle<ConfigSavedEvent>
{
    public const int DefaultRequiredSlowTicks = 3;
    public const double StickyProgressThreshold = 0.05;
    public const long MinPayloadSpeedBytes = 2 * 1024;
    public const string AutomaticQueueOrderMode = "Automatic";
    public const string ManualQueueOrderMode = "Manual";
    public static readonly TimeSpan DefaultMinimumActiveCooldown = TimeSpan.FromSeconds(30);

    private readonly ITorrentRepository torrentRepository;
    private readonly IConfigService configService;
    private readonly IDownloadEngine downloadEngine;
    private readonly IEventAggregator eventAggregator;
    private readonly Logger logger;
    private readonly SemaphoreSlim queueLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TorrentQueueState> torrentStates = new();
    private readonly int requiredSlowTicks;
    private readonly TimeSpan minimumActiveCooldown;
    private readonly Func<DateTime> utcNow;
    private int pendingRuns;
    private int preserveManualQueueOrderRuns;

    public QueueManagerService(
        ITorrentRepository torrentRepository,
        IConfigService configService,
        IDownloadEngine downloadEngine,
        IEventAggregator eventAggregator)
        : this(torrentRepository, configService, downloadEngine, eventAggregator, DefaultRequiredSlowTicks, DefaultMinimumActiveCooldown)
    {
    }

    internal QueueManagerService(
        ITorrentRepository torrentRepository,
        IConfigService configService,
        IDownloadEngine downloadEngine,
        IEventAggregator eventAggregator,
        int requiredSlowTicks,
        TimeSpan? minimumActiveCooldown = null,
        Func<DateTime> utcNow = null)
    {
        this.torrentRepository = torrentRepository;
        this.configService = configService;
        this.downloadEngine = downloadEngine;
        this.eventAggregator = eventAggregator;
        this.requiredSlowTicks = requiredSlowTicks > 0 ? requiredSlowTicks : DefaultRequiredSlowTicks;
        this.minimumActiveCooldown = minimumActiveCooldown ?? DefaultMinimumActiveCooldown;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.logger = LogManager.GetCurrentClassLogger();
    }

    public async Task ProcessQueueAsync(bool preserveManualQueueOrder = false)
    {
        if (preserveManualQueueOrder)
        {
            Interlocked.Increment(ref this.preserveManualQueueOrderRuns);
        }

        Interlocked.Increment(ref this.pendingRuns);
        while (true)
        {
            if (!await this.queueLock.WaitAsync(0))
            {
                return;
            }

            try
            {
                while (Interlocked.Exchange(ref this.pendingRuns, 0) > 0)
                {
                    var preserveManualOrderForRun =
                        Interlocked.Exchange(ref this.preserveManualQueueOrderRuns, 0) > 0;
                    await this.ProcessQueueInternalAsync(preserveManualOrderForRun);
                }
            }
            finally
            {
                this.queueLock.Release();
            }

            if (Volatile.Read(ref this.pendingRuns) == 0)
            {
                break;
            }
        }
    }

    private async Task ProcessQueueInternalAsync(bool preserveManualQueueOrder = false)
    {
        var eventsToPublish = new List<TorrentStatusChangedEvent>();

        try
        {
            var limits = TorrentSessionLimits.FromConfig(this.configService);
            var maxDownloads = limits.MaxDownloads;
            var maxUploads = limits.MaxSeeds;
            var maxTotal = limits.MaxTotal;
            var ignoreSlow = this.configService.IgnoreSlowTorrents;
            var slowDownThreshold = this.configService.SlowTorrentDownloadRateThreshold;
            var slowUpThreshold = this.configService.SlowTorrentUploadRateThreshold;
            var slowDownThresholdBytes = slowDownThreshold * 1024L;
            var slowUpThresholdBytes = slowUpThreshold * 1024L;
            var queueStalledEnabled = this.configService.QueueStalledEnabled;
            var queueStalledMinutes = this.configService.QueueStalledMinutes;
            var magnetMetadataTimeoutSeconds = this.configService.MagnetMetadataTimeoutSeconds > 0
                ? this.configService.MagnetMetadataTimeoutSeconds
                : 180;
            var maxMetadata = limits.QueueingEnabled
                ? this.configService.MaxActiveMetadataDownloads
                : 0;
            var idleSeedingLimitSeconds = this.configService.IdleSeedingLimitSeconds;
            if (idleSeedingLimitSeconds <= 0 && this.configService.IdleSeedingLimitMinutes > 0)
            {
                idleSeedingLimitSeconds = this.configService.IdleSeedingLimitMinutes * 60;
            }

            var allTorrents = this.torrentRepository.All().ToList();
            if (allTorrents.Count == 0)
            {
                this.torrentStates.Clear();
                return;
            }

            preserveManualQueueOrder = this.IsManualQueueOrderMode() || preserveManualQueueOrder;

            foreach (var moved in preserveManualQueueOrder
                ? Enumerable.Empty<Torrent>()
                : this.MoveUnresolvedToBottom(allTorrents))
            {
                this.torrentRepository.Update(moved);
            }

            allTorrents = this.RankTorrents(allTorrents, preserveManualQueueOrder);

            var torrentIds = new HashSet<int>(allTorrents.Select(t => t.Id));
            foreach (var id in this.torrentStates.Keys)
            {
                if (!torrentIds.Contains(id))
                {
                    this.torrentStates.TryRemove(id, out _);
                }
            }

            var activeDownloads = 0;
            var activeUploads = 0;
            var activeTotal = 0;
            var activeMetadata = 0;
            var downloadCooldownGraceUsed = false;
            var uploadCooldownGraceUsed = false;
            var nextBottomPosition = 0;

            foreach (var torrent in allTorrents)
            {
                // Never auto-manage explicitly paused, stopped, completed, or errored torrents
                if (torrent.Status == TorrentStatus.Paused ||
                    torrent.Status == TorrentStatus.Stopped ||
                    torrent.Status == TorrentStatus.Completed ||
                    torrent.Status == TorrentStatus.Error ||
                    torrent.Status == TorrentStatus.Stalled)
                {
                    continue;
                }

                // A hash check is using a slot. Ignoring it made the queue start another
                // torrent, which started another check, which never settled.
                if (torrent.Status is TorrentStatus.Checking or TorrentStatus.QueuedForChecking)
                {
                    if (!torrent.ForceStart)
                    {
                        var checkComplete = torrent.Progress >= 1.0;
                        var slotFree = checkComplete
                            ? limits.HasSeedSlot(activeUploads, activeTotal)
                            : limits.HasDownloadSlot(activeDownloads, activeTotal);
                        if (slotFree)
                        {
                            if (checkComplete)
                            {
                                activeUploads++;
                            }
                            else
                            {
                                activeDownloads++;
                            }

                            activeTotal++;
                        }
                        else
                        {
                            var checkState = this.torrentStates.GetOrAdd(torrent.Id, _ => new TorrentQueueState());
                            await this.PauseAsQueuedAsync(
                                torrent,
                                checkState,
                                eventsToPublish,
                                "Queue manager paused a hash check that was past the active cap");
                        }
                    }

                    continue;
                }

                // Exclude torrents with Priority < 0 (e.g. DoNotDownload) from being promoted
                if (torrent.Priority < 0 && torrent.Status == TorrentStatus.Queued)
                {
                    continue;
                }

                var oldStatus = torrent.Status;
                var previousLastActive = torrent.LastActive;
                var shouldPersistLastActive = false;

                var state = this.torrentStates.GetOrAdd(torrent.Id, _ => new TorrentQueueState());
                var task = this.downloadEngine?.GetTask(torrent.Id);
                var isComplete = torrent.Status == TorrentStatus.Seeding ||
                    torrent.Progress >= 1.0;

                if (!isComplete)
                {
                    // Downloading candidate
                    var downloadSpeed = task != null ? task.DownloadSpeed : torrent.DownloadSpeed;
                    var isResolvingMetadata = this.IsUnresolvedZeroFile(torrent);
                    if (torrent.Status == TorrentStatus.Downloading)
                    {
                        state.ProbeStartedAt ??= this.utcNow();
                    }

                    // Handshake and magnet metadata bytes are not payload. They must not
                    // keep a dead torrent marked active or cancel the metadata timeout.
                    if (downloadSpeed > 0 && !isResolvingMetadata)
                    {
                        var now = DateTime.UtcNow;
                        torrent.LastActive = now;
                        if (!previousLastActive.HasValue || (now - previousLastActive.Value).TotalSeconds >= 30)
                        {
                            shouldPersistLastActive = true;
                        }
                    }

                    var isCurrentlySlow = ignoreSlow &&
                        torrent.Status == TorrentStatus.Downloading &&
                        task != null &&
                        task.DownloadSpeed < slowDownThresholdBytes;

                    if (isCurrentlySlow)
                    {
                        state.SlowDownloadTicks++;
                    }
                    else
                    {
                        state.SlowDownloadTicks = 0;
                    }

                    var isSlow = isCurrentlySlow && state.SlowDownloadTicks >= this.requiredSlowTicks;

                    var stallAnchor = ActiveAttemptAnchor(state, torrent.LastActive);
                    var isStalled = torrent.Status == TorrentStatus.Downloading &&
                        ((task != null && task.IsStalled) ||
                            (queueStalledEnabled &&
                                queueStalledMinutes > 0 &&
                                downloadSpeed == 0 &&
                                stallAnchor.HasValue &&
                                (this.utcNow() - stallAnchor.Value).TotalMinutes >= queueStalledMinutes));

                    // The metadata clock starts when this torrent is actually downloading.
                    // DateAdded is when it entered the queue, so using it locks out magnets
                    // that spent their wait there and never got a slot. Handshake chatter
                    // must not pause the clock or magnets never yield.
                    var isMagnetTimeout = false;
                    if (isResolvingMetadata && torrent.Status == TorrentStatus.Downloading)
                    {
                        state.MetadataStartedAt ??= this.utcNow();
                        var elapsedResolution = this.utcNow() - state.MetadataStartedAt.Value;

                        if ((magnetMetadataTimeoutSeconds > 0 && elapsedResolution.TotalSeconds >= magnetMetadataTimeoutSeconds) ||
                            (queueStalledEnabled && queueStalledMinutes > 0 && elapsedResolution.TotalMinutes >= queueStalledMinutes))
                        {
                            isMagnetTimeout = true;
                        }
                    }
                    else if (!isResolvingMetadata)
                    {
                        state.MetadataStartedAt = null;
                        state.MetadataRetryAfter = null;
                    }

                    var seeders = this.GetConnectedSeeders(torrent, task);
                    var isDeadProbe = !isResolvingMetadata &&
                        !torrent.ForceStart &&
                        torrent.Status == TorrentStatus.Downloading &&
                        torrent.Progress < StickyProgressThreshold &&
                        seeders == 0 &&
                        downloadSpeed < MinPayloadSpeedBytes &&
                        state.ProbeStartedAt.HasValue &&
                        magnetMetadataTimeoutSeconds > 0 &&
                        (this.utcNow() - state.ProbeStartedAt.Value).TotalSeconds >= magnetMetadataTimeoutSeconds;

                    var isIgnoredDownload = isSlow || isStalled || torrent.ForceStart;
                    var metadataCapHit = isResolvingMetadata &&
                        maxMetadata > 0 &&
                        activeMetadata >= maxMetadata &&
                        !torrent.ForceStart;
                    var canRunDownload = torrent.ForceStart ||
                        (!isMagnetTimeout &&
                            !isDeadProbe &&
                            !metadataCapHit &&
                            ((maxDownloads <= 0 || activeDownloads < maxDownloads || isIgnoredDownload) &&
                                (maxTotal <= 0 || activeTotal < maxTotal || isIgnoredDownload)));

                    if (canRunDownload)
                    {
                        if (torrent.Status == TorrentStatus.Queued)
                        {
                            oldStatus = torrent.Status;
                            try
                            {
                                if (this.downloadEngine != null)
                                {
                                    await this.downloadEngine.ResumeTorrentAsync(torrent.Id);
                                }

                                torrent.Status = TorrentStatus.Downloading;
                                var activatedAt = this.utcNow();
                                state.ActivatedAt = activatedAt;
                                state.ProbeStartedAt = activatedAt;
                                state.MetadataStartedAt = activatedAt;
                                state.MetadataRetryAfter = null;
                                state.SlowDownloadTicks = 0;
                                this.torrentRepository.Update(torrent);
                                this.logger.Info("[State Machine] Queue manager promoted torrent #{0} ('{1}') from Queued to Downloading", torrent.Id, torrent.Name);

                                eventsToPublish.Add(new TorrentStatusChangedEvent
                                {
                                    Torrent = torrent,
                                    OldStatus = oldStatus,
                                    NewStatus = TorrentStatus.Downloading,
                                    IsQueueManagerInternal = true,
                                    Reason = "Queue manager promoted to Downloading",
                                });
                            }
                            catch (Exception ex)
                            {
                                this.logger.Warn(ex, "Failed to resume torrent {0} in download engine", torrent.Id);
                            }
                        }

                        if (!isIgnoredDownload && torrent.Status == TorrentStatus.Downloading)
                        {
                            activeDownloads++;
                            activeTotal++;
                            if (isResolvingMetadata)
                            {
                                activeMetadata++;
                            }
                        }
                    }
                    else
                    {
                        // Exceeded download concurrency limit
                        if (torrent.Status == TorrentStatus.Downloading && !torrent.ForceStart)
                        {
                            var inCooldown = !isMagnetTimeout &&
                                !isResolvingMetadata &&
                                !isDeadProbe &&
                                state.ActivatedAt.HasValue &&
                                (this.utcNow() - state.ActivatedAt.Value) < this.minimumActiveCooldown;

                            // A single recently started torrent may stay past the cap so a slow-torrent
                            // swap does not flap. Any further extras are queued in this same pass.
                            var holdForCooldown = inCooldown && !downloadCooldownGraceUsed;
                            if (holdForCooldown)
                            {
                                downloadCooldownGraceUsed = true;
                                this.logger.Debug("[State Machine] Torrent #{0} ('{1}') is in active run cooldown window; deferring demotion", torrent.Id, torrent.Name);
                                if (!isIgnoredDownload)
                                {
                                    activeDownloads++;
                                    activeTotal++;
                                }
                            }
                            else
                            {
                                oldStatus = torrent.Status;
                                try
                                {
                                    if (this.downloadEngine != null)
                                    {
                                        await this.downloadEngine.PauseTorrentAsync(torrent.Id);
                                        if (this.downloadEngine.GetTask(torrent.Id) is BaseDaemonDownloadTask heldTask)
                                        {
                                            heldTask.Status = TorrentStatus.Queued;
                                        }
                                    }

                                    torrent.Status = TorrentStatus.Queued;
                                    torrent.DownloadSpeed = 0;
                                    torrent.UploadSpeed = 0;
                                    torrent.Eta = 0;
                                    state.ActivatedAt = null;
                                    state.ProbeStartedAt = null;
                                    state.SlowDownloadTicks = 0;
                                    state.MetadataStartedAt = null;
                                    if (!preserveManualQueueOrder && isMagnetTimeout)
                                    {
                                        var retrySeconds = magnetMetadataTimeoutSeconds > 0 ? magnetMetadataTimeoutSeconds : 180;
                                        state.MetadataRetryAfter = this.utcNow().AddSeconds(retrySeconds);
                                        MoveTorrentToBottom(torrent, allTorrents, ref nextBottomPosition);
                                    }
                                    else if (!preserveManualQueueOrder &&
                                        (isResolvingMetadata || isDeadProbe) &&
                                        !torrent.ForceStart)
                                    {
                                        MoveTorrentToBottom(torrent, allTorrents, ref nextBottomPosition);
                                    }

                                    var hitTotalCap = maxTotal > 0 && activeTotal >= maxTotal;
                                    var demoteReason = isMagnetTimeout
                                        ? $"Magnet metadata resolution timed out after {magnetMetadataTimeoutSeconds}s; demoted to Queued and paused"
                                        : metadataCapHit
                                            ? $"Queue manager demoted to Queued (magnet metadata concurrency limit reached: {activeMetadata}/{maxMetadata})"
                                            : isDeadProbe
                                                ? $"Queue manager demoted to Queued (no seeders or payload after {magnetMetadataTimeoutSeconds}s probe)"
                                            : hitTotalCap
                                                ? $"Queue manager demoted to Queued (total active limit reached: {activeTotal}/{maxTotal})"
                                                : $"Queue manager demoted to Queued (download concurrency limit reached: {activeDownloads}/{maxDownloads} active downloads)";
                                    this.torrentRepository.Update(torrent);
                                    this.logger.Info("[State Machine] Queue manager demoted torrent #{0} ('{1}') from Downloading to Queued: {2}", torrent.Id, torrent.Name, demoteReason);

                                    eventsToPublish.Add(new TorrentStatusChangedEvent
                                    {
                                        Torrent = torrent,
                                        OldStatus = oldStatus,
                                        NewStatus = TorrentStatus.Queued,
                                        IsQueueManagerInternal = true,
                                        Reason = demoteReason,
                                    });
                                }
                                catch (Exception ex)
                                {
                                    this.logger.Warn(ex, "Failed to pause torrent {0} in download engine", torrent.Id);
                                }
                            }
                        }
                    }
                }
                else
                {
                    // Seeding candidate
                    var uploadSpeed = task != null ? task.UploadSpeed : torrent.UploadSpeed;
                    if (uploadSpeed > 0)
                    {
                        var now = DateTime.UtcNow;
                        torrent.LastActive = now;
                        if (!previousLastActive.HasValue || (now - previousLastActive.Value).TotalSeconds >= 30)
                        {
                            shouldPersistLastActive = true;
                        }
                    }

                    var isCurrentlySlow = ignoreSlow &&
                        torrent.Status == TorrentStatus.Seeding &&
                        task != null &&
                        task.UploadSpeed < slowUpThresholdBytes;

                    if (isCurrentlySlow)
                    {
                        state.SlowUploadTicks++;
                    }
                    else
                    {
                        state.SlowUploadTicks = 0;
                    }

                    var isSlow = isCurrentlySlow && state.SlowUploadTicks >= this.requiredSlowTicks;

                    var isIdleSeeder = idleSeedingLimitSeconds > 0 &&
                        torrent.Status == TorrentStatus.Seeding &&
                        uploadSpeed == 0 &&
                        (DateTime.UtcNow - (torrent.LastActive ?? torrent.DateCompleted ?? torrent.DateAdded)).TotalSeconds >= idleSeedingLimitSeconds;

                    var isIgnoredUpload = isSlow || isIdleSeeder || torrent.ForceStart;
                    var canRunUpload = torrent.ForceStart ||
                        ((maxUploads <= 0 || activeUploads < maxUploads || isIgnoredUpload) &&
                            (maxTotal <= 0 || activeTotal < maxTotal || isIgnoredUpload));

                    if (canRunUpload)
                    {
                        if (torrent.Status == TorrentStatus.Queued)
                        {
                            oldStatus = torrent.Status;
                            try
                            {
                                if (this.downloadEngine != null)
                                {
                                    await this.downloadEngine.ResumeTorrentAsync(torrent.Id);
                                }

                                torrent.Status = TorrentStatus.Seeding;
                                state.ActivatedAt = DateTime.UtcNow;
                                state.SlowUploadTicks = 0;
                                this.torrentRepository.Update(torrent);
                                this.logger.Info("[State Machine] Queue manager promoted torrent #{0} ('{1}') from Queued to Seeding", torrent.Id, torrent.Name);

                                eventsToPublish.Add(new TorrentStatusChangedEvent
                                {
                                    Torrent = torrent,
                                    OldStatus = oldStatus,
                                    NewStatus = TorrentStatus.Seeding,
                                    IsQueueManagerInternal = true,
                                    Reason = "Queue manager promoted to Seeding",
                                });
                            }
                            catch (Exception ex)
                            {
                                this.logger.Warn(ex, "Failed to resume seeding torrent {0} in download engine", torrent.Id);
                            }
                        }

                        if (!isIgnoredUpload && torrent.Status == TorrentStatus.Seeding)
                        {
                            activeUploads++;
                            activeTotal++;
                        }
                    }
                    else
                    {
                        // Exceeded upload concurrency limit
                        if (torrent.Status == TorrentStatus.Seeding && !torrent.ForceStart)
                        {
                            var inCooldown = state.ActivatedAt.HasValue &&
                                (this.utcNow() - state.ActivatedAt.Value) < this.minimumActiveCooldown;

                            var holdForCooldown = inCooldown && !uploadCooldownGraceUsed;
                            if (holdForCooldown)
                            {
                                uploadCooldownGraceUsed = true;
                                this.logger.Debug("[State Machine] Seeding torrent #{0} ('{1}') is in active run cooldown window; deferring demotion", torrent.Id, torrent.Name);
                                if (!isIgnoredUpload)
                                {
                                    activeUploads++;
                                    activeTotal++;
                                }
                            }
                            else
                            {
                                oldStatus = torrent.Status;
                                try
                                {
                                    if (this.downloadEngine != null)
                                    {
                                        await this.downloadEngine.PauseTorrentAsync(torrent.Id);
                                        if (this.downloadEngine.GetTask(torrent.Id) is BaseDaemonDownloadTask heldTask)
                                        {
                                            heldTask.Status = TorrentStatus.Queued;
                                        }
                                    }

                                    torrent.Status = TorrentStatus.Queued;
                                    torrent.DownloadSpeed = 0;
                                    torrent.UploadSpeed = 0;
                                    torrent.Eta = 0;
                                    torrent.Seeders = 0;
                                    torrent.Leechers = 0;
                                    state.ActivatedAt = null;
                                    state.SlowUploadTicks = 0;
                                    var demoteReason = $"Queue manager demoted to Queued (upload concurrency limit reached: {activeUploads}/{maxUploads} active uploads)";
                                    this.torrentRepository.Update(torrent);
                                    this.logger.Info("[State Machine] Queue manager demoted torrent #{0} ('{1}') from Seeding to Queued: {2}", torrent.Id, torrent.Name, demoteReason);

                                    eventsToPublish.Add(new TorrentStatusChangedEvent
                                    {
                                        Torrent = torrent,
                                        OldStatus = oldStatus,
                                        NewStatus = TorrentStatus.Queued,
                                        IsQueueManagerInternal = true,
                                        Reason = demoteReason,
                                    });
                                }
                                catch (Exception ex)
                                {
                                    this.logger.Warn(ex, "Failed to pause seeding torrent {0} in download engine", torrent.Id);
                                }
                            }
                        }
                    }
                }

                if (shouldPersistLastActive && torrent.Status == oldStatus)
                {
                    this.torrentRepository.Update(torrent);
                }
            }
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "Failed to process queue");
        }

        foreach (var evt in eventsToPublish)
        {
            this.eventAggregator.PublishEvent(evt);
        }
    }

    public void Handle(TorrentStatusChangedEvent message)
    {
        if (message == null || message.IsQueueManagerInternal || message.OldStatus == message.NewStatus)
        {
            return;
        }

        if (message.Torrent != null)
        {
            if (message.NewStatus == TorrentStatus.Paused ||
                message.NewStatus == TorrentStatus.Stopped ||
                message.NewStatus == TorrentStatus.Completed ||
                message.NewStatus == TorrentStatus.Error ||
                message.NewStatus == TorrentStatus.Queued)
            {
                if (this.torrentStates.TryGetValue(message.Torrent.Id, out var state))
                {
                    state.ActivatedAt = null;
                    state.ProbeStartedAt = null;
                    state.SlowDownloadTicks = 0;
                    state.SlowUploadTicks = 0;
                }
            }
        }

        _ = Task.Run(() => this.ProcessQueueAsync(), CancellationToken.None);
    }

    public void Handle(TorrentAddedEvent message)
    {
        _ = Task.Run(() => this.ProcessQueueAsync(), CancellationToken.None);
    }

    public void Handle(TorrentDeletedEvent message)
    {
        if (message?.Torrent != null)
        {
            this.torrentStates.TryRemove(message.Torrent.Id, out _);
        }

        _ = Task.Run(() => this.ProcessQueueAsync(), CancellationToken.None);
    }

    public void Handle(ConfigSavedEvent message)
    {
        _ = Task.Run(() => this.ProcessQueueAsync(), CancellationToken.None);
    }

    private sealed class TorrentQueueState
    {
        public int SlowDownloadTicks { get; set; }

        public int SlowUploadTicks { get; set; }

        public DateTime? ActivatedAt { get; set; }

        public DateTime? ProbeStartedAt { get; set; }

        public DateTime? MetadataStartedAt { get; set; }

        public DateTime? MetadataRetryAfter { get; set; }
    }

    private async Task PauseAsQueuedAsync(
        Torrent torrent,
        TorrentQueueState state,
        List<TorrentStatusChangedEvent> eventsToPublish,
        string reason)
    {
        var oldStatus = torrent.Status;
        try
        {
            if (this.downloadEngine != null)
            {
                await this.downloadEngine.PauseTorrentAsync(torrent.Id);
                if (this.downloadEngine.GetTask(torrent.Id) is BaseDaemonDownloadTask heldTask)
                {
                    heldTask.Status = TorrentStatus.Queued;
                }
            }

            torrent.Status = TorrentStatus.Queued;
            torrent.DownloadSpeed = 0;
            torrent.UploadSpeed = 0;
            torrent.Eta = 0;
            torrent.Seeders = 0;
            torrent.Leechers = 0;
            state.ActivatedAt = null;
            state.ProbeStartedAt = null;
            state.SlowDownloadTicks = 0;
            state.SlowUploadTicks = 0;
            state.MetadataStartedAt = null;
            this.torrentRepository.Update(torrent);
            this.logger.Info("[State Machine] Queue manager demoted torrent #{0} ('{1}') from {2} to Queued: {3}", torrent.Id, torrent.Name, oldStatus, reason);
            eventsToPublish.Add(new TorrentStatusChangedEvent
            {
                Torrent = torrent,
                OldStatus = oldStatus,
                NewStatus = TorrentStatus.Queued,
                IsQueueManagerInternal = true,
                Reason = reason,
            });
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to pause torrent {0} in download engine", torrent.Id);
        }
    }

    private bool IsManualQueueOrderMode()
    {
        var mode = this.configService.QueueOrderMode;
        return !string.IsNullOrWhiteSpace(mode) &&
            string.Equals(mode, ManualQueueOrderMode, StringComparison.OrdinalIgnoreCase);
    }

    private List<Torrent> RankTorrents(List<Torrent> torrents, bool preserveManualQueueOrder)
    {
        var ranked = torrents
            .OrderByDescending(t => t.ForceStart)
            .ThenByDescending(t => t.Priority);

        if (preserveManualQueueOrder)
        {
            return ranked
                .ThenBy(t => t.QueuePosition > 0 ? t.QueuePosition : int.MaxValue)
                .ThenBy(t => t.Id)
                .ToList();
        }

        return ranked
            .ThenBy(t => this.IsMetadataCoolingDown(t.Id) ? 1 : 0)
            .ThenBy(t => this.IsUnresolvedZeroFile(t) ? 1 : 0)
            .ThenBy(t => t.Status == TorrentStatus.Downloading ? 0 : t.Status == TorrentStatus.Seeding ? 1 : 2)
            .ThenByDescending(t => this.GetConnectedSeeders(t))
            .ThenByDescending(t => this.GetEffectiveDownloadSpeed(t))
            .ThenByDescending(t => this.GetConnectedLeechers(t))
            .ThenBy(t => t.Status == TorrentStatus.Queued ? 1 : 0)
            .ThenByDescending(t => t.Progress)
            .ThenBy(t => t.QueuePosition > 0 ? t.QueuePosition : int.MaxValue)
            .ThenBy(t => t.Id)
            .ToList();
    }

    private bool IsMetadataCoolingDown(int torrentId)
    {
        return this.torrentStates.TryGetValue(torrentId, out var state)
            && state.MetadataRetryAfter.HasValue
            && this.utcNow() < state.MetadataRetryAfter.Value;
    }

    private List<Torrent> MoveUnresolvedToBottom(List<Torrent> torrents)
    {
        var changed = new List<Torrent>();
        if (torrents == null || torrents.Count == 0)
        {
            return changed;
        }

        var unresolved = new List<Torrent>();
        var resolved = new List<Torrent>();
        foreach (var torrent in torrents)
        {
            if (!torrent.ForceStart && this.IsUnresolvedZeroFile(torrent))
            {
                unresolved.Add(torrent);
            }
            else
            {
                resolved.Add(torrent);
            }
        }

        if (unresolved.Count == 0 || resolved.Count == 0)
        {
            return changed;
        }

        var needsMove = false;
        var maxResolvedPosition = 0;
        foreach (var torrent in resolved)
        {
            if (torrent.QueuePosition <= 0)
            {
                needsMove = true;
            }
            else if (torrent.QueuePosition > maxResolvedPosition)
            {
                maxResolvedPosition = torrent.QueuePosition;
            }
        }

        if (!needsMove)
        {
            foreach (var torrent in unresolved)
            {
                if (torrent.QueuePosition <= 0 || torrent.QueuePosition <= maxResolvedPosition)
                {
                    needsMove = true;
                    break;
                }
            }
        }

        if (!needsMove)
        {
            return changed;
        }

        resolved.Sort(CompareQueueOrder);
        unresolved.Sort(CompareQueueOrder);

        var next = 0;
        foreach (var torrent in resolved)
        {
            next++;
            if (torrent.QueuePosition != next)
            {
                torrent.QueuePosition = next;
                changed.Add(torrent);
            }
        }

        foreach (var torrent in unresolved)
        {
            next++;
            if (torrent.QueuePosition != next)
            {
                torrent.QueuePosition = next;
                changed.Add(torrent);
            }
        }

        if (changed.Count > 0)
        {
            this.logger.Info(
                "[State Machine] Moved {0} unresolved 0-file torrent(s) to the bottom of the queue",
                unresolved.Count);
        }

        return changed;
    }

    private static void MoveTorrentToBottom(Torrent torrent, IReadOnlyCollection<Torrent> allTorrents, ref int nextBottomPosition)
    {
        if (torrent == null)
        {
            return;
        }

        if (nextBottomPosition <= 0)
        {
            var maxPos = 0;
            if (allTorrents != null)
            {
                foreach (var candidate in allTorrents)
                {
                    if (candidate.QueuePosition > maxPos)
                    {
                        maxPos = candidate.QueuePosition;
                    }
                }
            }

            nextBottomPosition = maxPos;
        }

        nextBottomPosition++;
        torrent.QueuePosition = nextBottomPosition;
    }

    private static int CompareQueueOrder(Torrent left, Torrent right)
    {
        var leftPos = left.QueuePosition > 0 ? left.QueuePosition : int.MaxValue;
        var rightPos = right.QueuePosition > 0 ? right.QueuePosition : int.MaxValue;
        var cmp = leftPos.CompareTo(rightPos);
        return cmp != 0 ? cmp : left.Id.CompareTo(right.Id);
    }

    private bool IsUnresolvedZeroFile(Torrent torrent)
    {
        if (torrent == null || torrent.ForceStart)
        {
            return false;
        }

        var task = this.downloadEngine?.GetTask(torrent.Id);
        if (task != null && task.TorrentId == torrent.Id)
        {
            if (task.TotalSize > 0)
            {
                return false;
            }

            var engineFileCount = task.FileProgressBytes?.Count ?? 0;
            if (engineFileCount == 0)
            {
                return true;
            }

            // Libtorrent can list file names before size is persisted. Handshake
            // chatter is not progress. Only keep the slot if pieces actually moved.
            if (torrent.Progress > 0 || task.Progress > 0)
            {
                return false;
            }

            return torrent.TotalSize == 0 || torrent.PieceCount == 0;
        }

        if (torrent.Progress > 0)
        {
            return false;
        }

        return torrent.TotalSize == 0 || torrent.PieceCount == 0;
    }

    private static bool IsMetadataOnly(Torrent torrent)
    {
        return torrent != null
            && torrent.Progress <= 0
            && (torrent.TotalSize == 0 || torrent.PieceCount == 0);
    }

    private int GetConnectedSeeders(Torrent torrent, IDownloadTask task = null)
    {
        if (torrent == null)
        {
            return 0;
        }

        task ??= this.downloadEngine?.GetTask(torrent.Id);
        if (task != null && task.TorrentId == torrent.Id)
        {
            return Math.Max(Math.Max(task.ConnectedSeeders, 0), Math.Max(torrent.Seeders, 0));
        }

        return Math.Max(torrent.Seeders, 0);
    }

    private int GetConnectedLeechers(Torrent torrent, IDownloadTask task = null)
    {
        if (torrent == null)
        {
            return 0;
        }

        task ??= this.downloadEngine?.GetTask(torrent.Id);
        if (task != null && task.TorrentId == torrent.Id)
        {
            return Math.Max(Math.Max(task.ConnectedLeechers, 0), Math.Max(torrent.Leechers, 0));
        }

        return Math.Max(torrent.Leechers, 0);
    }

    private long GetEffectiveDownloadSpeed(Torrent torrent)
    {
        if (torrent == null || this.IsUnresolvedZeroFile(torrent))
        {
            return 0;
        }

        var task = this.downloadEngine?.GetTask(torrent.Id);
        if (task != null && task.TorrentId == torrent.Id)
        {
            return Math.Max(task.DownloadSpeed, 0);
        }

        return Math.Max(torrent.DownloadSpeed, 0);
    }

    private static DateTime? ActiveAttemptAnchor(TorrentQueueState state, DateTime? lastActive)
    {
        var attemptStarted = state.ActivatedAt ?? state.MetadataStartedAt;
        if (!attemptStarted.HasValue)
        {
            return null;
        }

        if (lastActive.HasValue && lastActive.Value >= attemptStarted.Value)
        {
            return lastActive;
        }

        return attemptStarted;
    }
}
