// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using NLog;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.Configuration;

public interface IConfigService
{
    void SaveConfigDictionary(Dictionary<string, object> configValues);

    bool GetValueBoolean(string key, bool defaultValue = false);

    string GetValue(string key, string defaultValue = "");

    int GetValueInt(string key, int defaultValue = 0);

    long GetValueLong(string key, long defaultValue = 0);

    double GetValueDouble(string key, double defaultValue = 0.0);

    // Instance Identity
    string InstanceUuid { get; }

    // General
    string ActiveTorrentEngine { get; }

    string ActiveTorrentEngineVersion { get; }

    string ActiveArchiveExtractor { get; }

    bool AutoExtractArchives { get; }

    int MaxConcurrentExtractions { get; }

    string ActiveMediaInspector { get; }

    string ActiveNetworkBindingProvider { get; }

    string ActiveMediaMetadataProvider { get; }

    string ActiveHttpTransportProvider { get; }

    string ActiveGeoIpProvider { get; }

    string ActiveBlocklistProvider { get; }

    bool BlocklistEnabled { get; }

    bool BlocklistAutoUpdateEnabled { get; set; }

    string BlocklistUrl { get; }

    string BlocklistPath { get; }

    int BlocklistUpdateIntervalHours { get; }

    DateTime? BlocklistLastSuccessfulSyncUtc { get; }

    string ActiveAiProvider { get; }

    string OllamaHost { get; }

    string OllamaModel { get; }

    string GeminiApiKey { get; }

    string GeminiModel { get; }

    string OnnxModelPath { get; }

    bool EnableCopilotButton { get; }

    bool EnableNaturalSearch { get; }

    bool EnableSwarmDiagnostics { get; }

    double MalwareRiskThreshold { get; }

    bool AutoQuarantineHighRisk { get; }

    bool AutoStart { get; }

    bool ProwlarrSyncEnabled { get; }

    string Branch { get; }

    string ThemeStyle { get; }

    string ColorScheme { get; }

    string DefaultCategory { get; }

    string TimeZone { get; }

    int HistoryRetentionDays { get; }

    // Storage & Disk
    string DownloadDir { get; }

    string IncompleteDownloadDir { get; }

    int DiskWriteCacheSizeMb { get; }

    int DiskFlushIntervalSeconds { get; }

    int FastResumeIntervalMinutes { get; }

    int LowDiskSpaceThresholdMb { get; }

    long MaxTorrentFileSizeBytes { get; }

    // Watch Folder
    bool WatchFolderEnabled { get; }

    string WatchFolderPath { get; }

    int WatchFolderScanIntervalSeconds { get; }

    int WatchFolderDebounceMilliseconds { get; }

    bool WatchFolderAutoStartTorrents { get; }

    bool WatchFolderDeleteAddedTorrents { get; }

    // Connection & Swarm
    string BindInterface { get; }

    bool EnableVpnKillSwitch { get; }

    int ListeningPort { get; }

    int ListenPort => this.ListeningPort;

    bool UpnpEnabled { get; }

    int MaxGlobalConnections { get; }

    int MaxPerTorrentConnections { get; }

    int MaxUploadSlots { get; }

    int MaxActiveDownloads { get; }

    int MaxActiveUploads { get; }

    int MaxActiveTorrents { get; }

    bool IgnoreSlowTorrents { get; }

    long SlowTorrentDownloadRateThreshold { get; }

    long SlowTorrentUploadRateThreshold { get; }

    string GlobalShareLimitAction { get; }

    bool AppendIncompleteExtension { get; }

    string IncompleteExtension { get; }

    bool EnableIPv6 { get; }

    bool CsrfProtectionEnabled { get; }

    bool HostHeaderValidationEnabled { get; }

    string AllowedHosts { get; }

    string AllowedCorsOrigins { get; }

    string AutoShutdownAction { get; }

    string AutoShutdownCondition { get; }

    // Proxy
    string ProxyType { get; }

    string ProxyHost { get; }

    int ProxyPort { get; }

    bool ProxyAuthEnabled { get; }

    string ProxyUsername { get; }

    string ProxyPassword { get; }

    bool ProxyBypassLocalNetworks { get; }

    // BitTorrent Core
    bool EnableDht { get; }

    bool EnablePex { get; }

    bool EnableLpd { get; }

    bool EnableBep27PrivateTorrents { get; }

    string EncryptionMode { get; }

    string BitTorrentUserAgent { get; }

    string PeerIdPrefix { get; }

    int AnnounceIntervalSeconds { get; }

    int MinAnnounceIntervalSeconds { get; }

    int ScrapeIntervalSeconds { get; }

    // Storage & Incomplete Staging & Preallocation
    bool EnableIncompleteDir { get; }

    bool AutoRecheckOnCompletion { get; }

    string PreallocationMode { get; }

    string DiskPreAllocationMode { get; }

    bool RenamePartialFiles { get; }

    string Umask { get; }

    // Queue & Concurrency Management
    int DownloadQueueSize { get; }

    int SeedQueueSize { get; }

    bool QueueStalledEnabled { get; }

    int QueueStalledMinutes { get; }

    int MagnetMetadataTimeoutSeconds { get; }

    int MaxActiveMetadataDownloads { get; }

    string QueueOrderMode { get; }

    int IdleSeedingLimitMinutes { get; }

    int IdleSeedingLimitSeconds { get; }

    // Network & Sockets Extended
    string NetworkInterfaceBinding { get; }

    int MaxConnectionsPerIp { get; }

    int MaximumHalfOpenConnections { get; }

    bool AnonymousMode { get; }

    bool ForceProxy { get; }

    int PeerDscp { get; }

    bool PeerPortRandomOnStart { get; }

    int PeerPortRandomLow { get; }

    int PeerPortRandomHigh { get; }

    // MonoTorrent Specific
    long DiskCacheBytes { get; }

    string DiskCachePolicy { get; }

    string FastResumeMode { get; }

    int AutoSaveFastResumeIntervalSeconds { get; }

    bool AutoSaveLoadMagnetMetadata { get; }

    bool AutoSaveLoadDhtCache { get; }

    string PiecePickerStrategy { get; }

    bool EndGamePickerEnabled { get; }

    int StaleRequestTimeoutSeconds { get; }

    int WebSeedDelaySeconds { get; }

    int MaximumDiskReadRateKbps { get; }

    int MaximumDiskWriteRateKbps { get; }

    // libtorrent Specific
    int HashingThreads { get; }

    int AioThreads { get; }

    string DiskIoWriteMode { get; }

    string DiskIoReadMode { get; }

    int FilePoolSize { get; }

    string ChokingAlgorithm { get; }

    string SeedChokingAlgorithm { get; }

    string MixedModeAlgorithm { get; }

    string AlertMask { get; }

    // Transmission Specific
    string ScriptTorrentDoneFilename { get; }

    bool ScriptTorrentDoneEnabled { get; }

    string ScriptTorrentAddedFilename { get; }

    bool ScriptTorrentAddedEnabled { get; }

    string ScriptTorrentDoneSeedingFilename { get; }

    bool ScriptTorrentDoneSeedingEnabled { get; }

    bool PrefetchEnabled { get; }

    bool ScrapePausedTorrentsEnabled { get; }

    bool RpcWhitelistEnabled { get; }

    string RpcWhitelist { get; }

    // Swarm & Scripts
    string OnDownloadCompleteScript { get; }

    string OnSeedGoalReachedScript { get; }

    string DefaultTrackers { get; }

    string DhtBootstrapNodes { get; }

    // Speed
    int MaxUploadSpeedKbps { get; }

    int MaxDownloadSpeedKbps { get; }

    bool AlternativeSpeedEnabled { get; }

    int AltUploadSpeedKbps { get; }

    int AltDownloadSpeedKbps { get; }

    double GlobalSeedRatioLimit { get; }

    // Speed Distribution
    string UploadDistributionAlgorithm { get; }

    int UploadDistributionSpreadPercentage { get; }

    string UploadRedistributionMode { get; }

    int UploadCustomIntervalMinutes { get; }

    int UploadStoppedMinPercentage { get; }

    int UploadStoppedMaxPercentage { get; }

    string DownloadDistributionAlgorithm { get; }

    int DownloadDistributionSpreadPercentage { get; }

    string DownloadRedistributionMode { get; }

    int DownloadCustomIntervalMinutes { get; }

    int DownloadStoppedMinPercentage { get; }

    int DownloadStoppedMaxPercentage { get; }

    double SpeedVariationMin { get; }

    double SpeedVariationMax { get; }

    int DownloadThresholdPercent { get; }

    long MonthlyBandwidthQuotaBytes { get; }

    int MonthlyBandwidthQuotaGb { get; }

    int BandwidthQuotaThresholdPercent { get; }

    // Scheduler
    bool SchedulerEnabled { get; }

    int SchedulerStartHour { get; }

    int SchedulerStartMinute { get; }

    int SchedulerEndHour { get; }

    int SchedulerEndMinute { get; }

    bool SchedulerMonday { get; }

    bool SchedulerTuesday { get; }

    bool SchedulerWednesday { get; }

    bool SchedulerThursday { get; }

    bool SchedulerFriday { get; }

    bool SchedulerSaturday { get; }

    bool SchedulerSunday { get; }

    // Peer Protocol
    int HandshakeTimeoutSeconds { get; }

    int MessageReadTimeoutSeconds { get; }

    int KeepAliveIntervalSeconds { get; }

    int PeerContactIntervalSeconds { get; }

    int UdpTrackerTimeoutSeconds { get; }

    int HttpTrackerTimeoutSeconds { get; }

    int PeerRequestCount { get; }

    // Peer Behavior
    double SeederUploadActivityProbability { get; }

    double PeerIdleChance { get; }

    double PeerDropoutProbability { get; }

    double ConnectionRotationPercentage { get; }

    // Protocol Extensions
    bool ExtensionUtMetadata { get; }

    bool ExtensionUtPex { get; }

    bool ExtensionLtDontHave { get; }

    bool ExtensionFastExtension { get; }

    bool UtpEnabled { get; }

    bool TcpFallback { get; }

    int TransportConnectionTimeoutSeconds { get; }

    int PexInterval { get; }

    int PexMaxPeersPerMessage { get; }

    // Multi-Tracker
    bool MultiTrackerEnabled { get; }

    bool MultiTrackerFailoverEnabled { get; }

    bool AnnounceToAllTiers { get; }

    bool AnnounceToAllInTier { get; }

    int FailoverMaxConsecutiveFailures { get; }

    int FailoverBackoffBaseSeconds { get; }

    int FailoverMaxBackoffSeconds { get; }

    // DHT
    int DhtRoutingTableSize { get; }

    int DhtAnnouncementInterval { get; }

    int DhtBootstrapTimeout { get; }

    int DhtQueryTimeout { get; }

    int DhtMaxNodes { get; }

    int DhtBucketSize { get; }

    int DhtConcurrentQueries { get; }

    bool DhtAutoBootstrap { get; }

    bool DhtRateLimitEnabled { get; }

    int DhtMaxQueriesPerSecond { get; }

    // Simulation
    bool ClientBehaviorEngineEnabled { get; }

    string PrimaryClient { get; }

    string ClientEmulationPreset { get; }

    double BehaviorVariation { get; }

    bool ClientProfileSwitching { get; }

    double SwitchClientProbability { get; }

    string TrafficPatternProfile { get; }

    bool RealisticVariations { get; }

    bool TimeBasedPatterns { get; }

    bool SwarmIntelligenceEnabled { get; }

    double SwarmAdaptationRate { get; }

    int SwarmPeerAnalysisDepth { get; }

    // Tracker Server
    bool TrackerServerEnabled { get; }

    bool TrackerHttpEnabled { get; }

    int TrackerHttpPort { get; }

    bool TrackerUdpEnabled { get; }

    int TrackerUdpPort { get; }

    string TrackerBindAddress { get; }

    int TrackerAnnounceInterval { get; }

    int TrackerMaxPeersPerAnnounce { get; }

    bool TrackerEnableScrape { get; }

    bool TrackerPrivateMode { get; }

    bool TrackerLogAnnounces { get; }

    int TrackerRateLimitPerMinute { get; }

    int TrackerMaxSwarms { get; }

    // Media Enrichment
    bool AutoEnrichEnabled { get; }

    string MediaCachePath { get; }

    bool CacheArtworkThumbnails { get; }

    bool AutoPruneRemovedArtwork { get; }

    string TmdbApiKey { get; }

    string TvdbApiKey { get; }

    string TvdbPin { get; }

    // Backup & Restore
    int DatabaseBackupTimeoutSeconds { get; }

    int DatabaseRestoreTimeoutSeconds { get; }

    int BackupRetentionDays { get; }

    int BackupRetentionMaxCount { get; }

    // Advanced & Logging
    bool LogToFile { get; }

    string FileLogLevel { get; }

    bool DebugMode { get; }

    int UiRefreshRateSec { get; }

    // SSRF & Security
    bool AllowPrivateNetworkRequests { get; }

    string AllowedSsrfHostnames { get; }

    string AllowedSsrfSubnets { get; }

    // Process & Extraction Timeouts & Storage
    int CustomScriptTimeoutSeconds { get; }

    int ArchiveExtractionTimeoutMinutes { get; }

    string ExtractorTempDir { get; }

    // Torznab & Search Limits
    int TorznabDefaultPageSize { get; }

    int TorznabMaxPageSize { get; }
}

public class ConfigService : IConfigService
{
    private readonly IBasicRepository<ConfigModel> repository;
    private readonly IEventAggregator eventAggregator;
    private readonly Logger logger;
    private readonly object cacheLock = new();
    private readonly object instanceUuidLock = new();
    private Dictionary<string, string> cache;

    public ConfigService(
        IBasicRepository<ConfigModel> repository,
        IEventAggregator eventAggregator,
        Logger logger)
    {
        this.repository = repository;
        this.eventAggregator = eventAggregator;
        this.logger = logger;
    }

    public void SaveConfigDictionary(Dictionary<string, object> configValues)
    {
        if (configValues == null || configValues.Count == 0)
        {
            return;
        }

        var allConfig = this.repository.All().ToDictionary(c => c.Key, c => c, StringComparer.OrdinalIgnoreCase);

        if (configValues.TryGetValue("DownloadQueueSize", out var downloadQueueSize) && !configValues.ContainsKey("MaxActiveDownloads"))
        {
            configValues["MaxActiveDownloads"] = downloadQueueSize;
        }
        else if (configValues.TryGetValue("MaxActiveDownloads", out var maxActiveDownloads) && !configValues.ContainsKey("DownloadQueueSize"))
        {
            configValues["DownloadQueueSize"] = maxActiveDownloads;
        }

        if (configValues.TryGetValue("SeedQueueSize", out var seedQueueSize) && !configValues.ContainsKey("MaxActiveUploads"))
        {
            configValues["MaxActiveUploads"] = seedQueueSize;
        }
        else if (configValues.TryGetValue("MaxActiveUploads", out var maxActiveUploads) && !configValues.ContainsKey("SeedQueueSize"))
        {
            configValues["SeedQueueSize"] = maxActiveUploads;
        }

        if (configValues.TryGetValue("BindInterface", out var bindInterface) && !configValues.ContainsKey("NetworkInterfaceBinding"))
        {
            configValues["NetworkInterfaceBinding"] = bindInterface;
        }
        else if (configValues.TryGetValue("NetworkInterfaceBinding", out var networkInterfaceBinding) && !configValues.ContainsKey("BindInterface"))
        {
            configValues["BindInterface"] = networkInterfaceBinding;
        }

        if (configValues.TryGetValue("IdleSeedingLimitMinutes", out var idleMinutesObj) && !configValues.ContainsKey("IdleSeedingLimitSeconds"))
        {
            var idleMinutes = Convert.ToInt32(idleMinutesObj);
            configValues["IdleSeedingLimitSeconds"] = idleMinutes > 0 ? idleMinutes * 60 : 0;
        }
        else if (configValues.TryGetValue("IdleSeedingLimitSeconds", out var idleSecondsObj) && !configValues.ContainsKey("IdleSeedingLimitMinutes"))
        {
            var idleSeconds = Convert.ToInt32(idleSecondsObj);
            configValues["IdleSeedingLimitMinutes"] = idleSeconds > 0 ? (idleSeconds + 59) / 60 : 0;
        }

        var urlBaseKey = configValues.Keys.FirstOrDefault(k => string.Equals(k, "UrlBase", StringComparison.OrdinalIgnoreCase));
        if (urlBaseKey != null && configValues[urlBaseKey] != null)
        {
            var urlBaseStr = configValues[urlBaseKey].ToString()?.Trim().TrimEnd('/') ?? string.Empty;
            if (!string.IsNullOrEmpty(urlBaseStr) && !urlBaseStr.StartsWith('/'))
            {
                urlBaseStr = "/" + urlBaseStr;
            }

            configValues[urlBaseKey] = urlBaseStr;
        }

        var toInsert = new List<ConfigModel>();
        var toUpdate = new List<ConfigModel>();

        foreach (var (key, value) in configValues)
        {
            var strValue = FormatConfigDictionaryValue(value);

            if (allConfig.TryGetValue(key, out var existing))
            {
                existing.Value = strValue;
                toUpdate.Add(existing);
            }
            else
            {
                toInsert.Add(new ConfigModel { Key = key, Value = strValue });
            }
        }

        this.repository.UpsertMany(toInsert, toUpdate);

        lock (this.cacheLock)
        {
            this.cache = this.repository.All()
                .ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
        }

        this.eventAggregator.PublishEvent(new ConfigSavedEvent());
    }

    public bool GetValueBoolean(string key, bool defaultValue = false)
    {
        var value = this.GetValue(key, string.Empty);

        if (bool.TryParse(value, out var result))
        {
            return result;
        }

        return defaultValue;
    }

    public string GetValue(string key, string defaultValue = "")
    {
        var snapshot = this.cache;

        if (snapshot == null)
        {
            lock (this.cacheLock)
            {
                snapshot = this.cache;

                if (snapshot == null)
                {
                    snapshot = this.repository.All()
                        .ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
                    this.cache = snapshot;
                }
            }
        }

        return snapshot.TryGetValue(key, out var value) ? value : defaultValue;
    }

    public int GetValueInt(string key, int defaultValue = 0)
    {
        var value = this.GetValue(key, string.Empty);

        if (int.TryParse(value, out var result))
        {
            return result;
        }

        return defaultValue;
    }

    public long GetValueLong(string key, long defaultValue = 0)
    {
        var value = this.GetValue(key, string.Empty);

        if (long.TryParse(value, out var result))
        {
            return result;
        }

        return defaultValue;
    }

    public double GetValueDouble(string key, double defaultValue = 0.0)
    {
        var value = this.GetValue(key, string.Empty);

        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        var styles = NumberStyles.Float | NumberStyles.AllowThousands;

        if (value.Contains(',') && !value.Contains('.'))
        {
            if (double.TryParse(value, styles, CultureInfo.CurrentCulture, out var commaCultureResult))
            {
                return commaCultureResult;
            }
        }

        if (double.TryParse(value, styles, CultureInfo.InvariantCulture, out var result)
            || double.TryParse(value, styles, CultureInfo.CurrentCulture, out result))
        {
            return result;
        }

        return defaultValue;
    }

    private static string FormatConfigDictionaryValue(object value)
    {
        return value switch
        {
            null => string.Empty,
            double d => d.ToString(CultureInfo.InvariantCulture),
            float f => f.ToString(CultureInfo.InvariantCulture),
            decimal m => m.ToString(CultureInfo.InvariantCulture),
            _ => value.ToString() ?? string.Empty,
        };
    }

    private bool ConfigKeyExists(string key)
    {
        var snapshot = this.cache;
        if (snapshot == null)
        {
            lock (this.cacheLock)
            {
                snapshot = this.cache;
                if (snapshot == null)
                {
                    snapshot = this.repository.All()
                        .ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
                    this.cache = snapshot;
                }
            }
        }

        return snapshot.ContainsKey(key);
    }

    private int GetAliasedConfigInt(string primaryKey, string aliasKey, int defaultValue)
    {
        if (this.ConfigKeyExists(primaryKey))
        {
            return this.GetValueInt(primaryKey, defaultValue);
        }

        if (this.ConfigKeyExists(aliasKey))
        {
            return this.GetValueInt(aliasKey, defaultValue);
        }

        return defaultValue;
    }

    private bool GetTransmissionScriptEnabled(string enabledKey, string filenameKey)
    {
        if (this.ConfigKeyExists(enabledKey))
        {
            return this.GetValueBoolean(enabledKey, false);
        }

        return !string.IsNullOrWhiteSpace(this.GetValue(filenameKey, string.Empty));
    }

    // Instance Identity
    public string InstanceUuid
    {
        get
        {
            var uuid = this.GetValue("InstanceUuid", string.Empty);
            if (!string.IsNullOrWhiteSpace(uuid))
            {
                return uuid;
            }

            lock (this.instanceUuidLock)
            {
                uuid = this.GetValue("InstanceUuid", string.Empty);
                if (!string.IsNullOrWhiteSpace(uuid))
                {
                    return uuid;
                }

                uuid = Guid.NewGuid().ToString().ToLowerInvariant();
                this.SaveConfigDictionary(new Dictionary<string, object> { { "InstanceUuid", uuid } });
                this.logger.Info("Generated and saved new instance UUID: {0}", uuid);
                return uuid;
            }
        }
    }

    // General
    public string ActiveTorrentEngine => this.GetValue("ActiveTorrentEngine", "MonoTorrent");

    public string ActiveTorrentEngineVersion => this.GetValue("ActiveTorrentEngineVersion", string.Empty);

    public string ActiveArchiveExtractor => this.GetValue("ActiveArchiveExtractor", "SharpCompress");

    public bool AutoExtractArchives => this.GetValueBoolean("AutoExtractArchives", false);

    public int MaxConcurrentExtractions => this.GetValueInt("MaxConcurrentExtractions", 2);

    public string ActiveMediaInspector => this.GetValue("ActiveMediaInspector", "TagLib");

    public string ActiveNetworkBindingProvider => this.GetValue("ActiveNetworkBindingProvider", "ManagedSocket");

    public string ActiveMediaMetadataProvider => this.GetValue("ActiveMediaMetadataProvider", "ServarrSync");

    public string ActiveHttpTransportProvider => this.GetValue("ActiveHttpTransportProvider", "SocketsHttpHandler");

    public string ActiveGeoIpProvider => this.GetValue("ActiveGeoIpProvider", "MaxMind");

    public string ActiveBlocklistProvider => this.GetValue("ActiveBlocklistProvider", "RadixTree");

    public bool BlocklistEnabled => this.GetValueBoolean("BlocklistEnabled", false);

    public bool BlocklistAutoUpdateEnabled
    {
        get => this.GetValueBoolean("BlocklistAutoUpdateEnabled", true);
        set => this.SaveConfigDictionary(new Dictionary<string, object> { { "BlocklistAutoUpdateEnabled", value } });
    }

    public string BlocklistUrl => this.GetValue("BlocklistUrl", string.Empty);

    public string BlocklistPath => this.GetValue("BlocklistPath", string.Empty);

    public int BlocklistUpdateIntervalHours => this.GetValueInt("BlocklistUpdateIntervalHours", 24);

    public DateTime? BlocklistLastSuccessfulSyncUtc
    {
        get
        {
            var raw = this.GetValue("BlocklistLastSuccessfulSyncUtc", string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            if (DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
            {
                return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
            }

            return null;
        }
    }

    public string ActiveAiProvider => this.GetValue("ActiveAiProvider", "RuleHeuristic");

    public string OllamaHost => this.GetValue("OllamaHost", "http://127.0.0.1:11434");

    public string OllamaModel => this.GetValue("OllamaModel", "llama3.2");

    public string GeminiApiKey => this.GetValue("GeminiApiKey", string.Empty);

    public string GeminiModel => this.GetValue("GeminiModel", "gemini-2.0-flash");

    public string OnnxModelPath => this.GetValue("OnnxModelPath", "/config/models/leecharr-ai.onnx");

    public bool EnableCopilotButton => this.GetValueBoolean("EnableCopilotButton", true);

    public bool EnableNaturalSearch => this.GetValueBoolean("EnableNaturalSearch", true);

    public bool EnableSwarmDiagnostics => this.GetValueBoolean("EnableSwarmDiagnostics", true);

    public double MalwareRiskThreshold => this.GetValueDouble("MalwareRiskThreshold", 0.7);

    public bool AutoQuarantineHighRisk => this.GetValueBoolean("AutoQuarantineHighRisk", false);

    public bool AutoStart => this.GetValueBoolean("AutoStart", true);

    public bool ProwlarrSyncEnabled => this.GetValueBoolean("ProwlarrSyncEnabled", true);

    public string Branch => this.GetValue("Branch", "main");

    public string ThemeStyle => this.GetValue("ThemeStyle", "dark");

    public string ColorScheme => this.GetValue("ColorScheme", "auto");

    public string DefaultCategory => this.GetValue("DefaultCategory", string.Empty);

    public string TimeZone => this.GetValue("TimeZone", string.Empty);

    public int HistoryRetentionDays => this.GetValueInt("HistoryRetentionDays", 0);

    // Storage & Disk
    public string DownloadDir => this.GetValue("DownloadDir", string.Empty);

    public string IncompleteDownloadDir
    {
        get
        {
            var val = this.GetValue("IncompleteDownloadDir", string.Empty);
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }

            var downloadDir = this.DownloadDir;
            if (!string.IsNullOrWhiteSpace(downloadDir))
            {
                return Path.Combine(
                    downloadDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    "incomplete");
            }

            return val;
        }
    }

    public int DiskWriteCacheSizeMb => this.GetValueInt("DiskWriteCacheSizeMb", 128);

    public int DiskFlushIntervalSeconds => this.GetValueInt("DiskFlushIntervalSeconds", 30);

    public int FastResumeIntervalMinutes => this.GetValueInt("FastResumeIntervalMinutes", 5);

    public int LowDiskSpaceThresholdMb => this.GetValueInt("LowDiskSpaceThresholdMb", 500);

    public long MaxTorrentFileSizeBytes => this.GetValueLong("MaxTorrentFileSizeBytes", 250L * 1024 * 1024);

    // Watch Folder
    public bool WatchFolderEnabled => this.GetValueBoolean("WatchFolderEnabled", false);

    public string WatchFolderPath => this.GetValue("WatchFolderPath", string.Empty);

    public int WatchFolderScanIntervalSeconds => this.GetValueInt("WatchFolderScanIntervalSeconds", 10);

    public int WatchFolderDebounceMilliseconds => this.GetValueInt("WatchFolderDebounceMilliseconds", 500);

    public bool WatchFolderAutoStartTorrents => this.GetValueBoolean("WatchFolderAutoStartTorrents", true);

    public bool WatchFolderDeleteAddedTorrents => this.GetValueBoolean("WatchFolderDeleteAddedTorrents", false);

    // Connection & Swarm
    public string BindInterface => this.GetValue("BindInterface", string.Empty);

    public bool EnableVpnKillSwitch => this.GetValueBoolean("EnableVpnKillSwitch", false);

    public int ListeningPort => this.GetValueInt("ListeningPort", 51413);

    public int ListenPort => this.ListeningPort;

    public bool UpnpEnabled => this.GetValueBoolean("UpnpEnabled", true);

    public int MaxGlobalConnections => this.GetValueInt("MaxGlobalConnections", 300);

    public int MaxPerTorrentConnections => this.GetValueInt("MaxPerTorrentConnections", 50);

    public int MaxUploadSlots => this.GetValueInt("MaxUploadSlots", 8);

    public int MaxActiveDownloads => this.GetAliasedConfigInt("MaxActiveDownloads", "DownloadQueueSize", 3);

    public int MaxActiveUploads => this.GetAliasedConfigInt("MaxActiveUploads", "SeedQueueSize", 3);

    // 0 means no extra total cap. The queue settings UI only exposes download and seed limits,
    // so an implicit total of 10 was leaving download slots empty.
    public int MaxActiveTorrents => this.GetValueInt("MaxActiveTorrents", 0);

    public bool IgnoreSlowTorrents => this.GetValueBoolean("IgnoreSlowTorrents", false);

    public long SlowTorrentDownloadRateThreshold => this.GetValueLong("SlowTorrentDownloadRateThreshold", 2048);

    public long SlowTorrentUploadRateThreshold => this.GetValueLong("SlowTorrentUploadRateThreshold", 2048);

    public string GlobalShareLimitAction => this.GetValue("GlobalShareLimitAction", "Pause");

    public bool AppendIncompleteExtension => this.GetValueBoolean("AppendIncompleteExtension", false);

    public string IncompleteExtension => this.GetValue("IncompleteExtension", ".!leech");

    public bool EnableIPv6 => this.GetValueBoolean("EnableIPv6", true);

    public bool CsrfProtectionEnabled => this.GetValueBoolean("CsrfProtectionEnabled", true);

    public bool HostHeaderValidationEnabled =>
        this.GetValueBoolean("HostHeaderValidationEnabled", false) ||
        string.Equals(Environment.GetEnvironmentVariable("LEECHARR__HOST_HEADER_VALIDATION_ENABLED"), "true", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(Environment.GetEnvironmentVariable("LEECHARR_HOST_HEADER_VALIDATION_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);

    public string AllowedHosts =>
        Environment.GetEnvironmentVariable("LEECHARR__ALLOWED_HOSTS") ??
        Environment.GetEnvironmentVariable("LEECHARR_ALLOWED_HOSTS") ??
        this.GetValue("AllowedHosts", string.Empty);

    public string AllowedCorsOrigins => this.GetValue("AllowedCorsOrigins", string.Empty);

    public string AutoShutdownAction => this.GetValue("AutoShutdownAction", "None");

    public string AutoShutdownCondition => this.GetValue("AutoShutdownCondition", "None");

    // Proxy
    public string ProxyType => this.GetValue("ProxyType", "none");

    public string ProxyHost => this.GetValue("ProxyHost", string.Empty);

    public int ProxyPort => this.GetValueInt("ProxyPort", 8080);

    public bool ProxyAuthEnabled => this.GetValueBoolean("ProxyAuthEnabled", false);

    public string ProxyUsername => this.GetValue("ProxyUsername", string.Empty);

    public string ProxyPassword => this.GetValue("ProxyPassword", string.Empty);

    public bool ProxyBypassLocalNetworks => this.GetValueBoolean("ProxyBypassLocalNetworks", false);

    // BitTorrent Core
    public bool EnableDht => this.GetValueBoolean("EnableDht", true);

    public bool EnablePex => this.GetValueBoolean("EnablePex", true);

    public bool EnableLpd => this.GetValueBoolean("EnableLpd", true);

    public bool EnableBep27PrivateTorrents => this.GetValueBoolean("EnableBep27PrivateTorrents", true);

    public string EncryptionMode => this.GetValue("EncryptionMode", "preferEncrypted");

    public string BitTorrentUserAgent
    {
        get
        {
            var val = this.GetValue("BitTorrentUserAgent", string.Empty);
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }

            return ClientEmulationPresets.GetPreset(this.PrimaryClient).UserAgent;
        }
    }

    public string PeerIdPrefix
    {
        get
        {
            var val = this.GetValue("PeerIdPrefix", string.Empty);
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val;
            }

            return ClientEmulationPresets.GetPreset(this.PrimaryClient).PeerIdPrefix;
        }
    }

    public int AnnounceIntervalSeconds => this.GetValueInt("AnnounceIntervalSeconds", 1800);

    public int MinAnnounceIntervalSeconds => this.GetValueInt("MinAnnounceIntervalSeconds", 300);

    public int ScrapeIntervalSeconds => this.GetValueInt("ScrapeIntervalSeconds", 900);

    // Storage & Incomplete Staging & Preallocation
    public bool EnableIncompleteDir => this.GetValueBoolean("EnableIncompleteDir", true);

    public bool AutoRecheckOnCompletion => this.GetValueBoolean("AutoRecheckOnCompletion", true);

    public string PreallocationMode => this.GetValue("PreallocationMode", this.GetValue("DiskPreAllocationMode", "Sparse"));

    public string DiskPreAllocationMode => this.PreallocationMode;

    public bool RenamePartialFiles => this.GetValueBoolean("RenamePartialFiles", true);

    public string Umask => this.GetValue("Umask", "022");

    // Queue & Concurrency Management
    public int DownloadQueueSize => this.GetAliasedConfigInt("DownloadQueueSize", "MaxActiveDownloads", 3);

    public int SeedQueueSize => this.GetAliasedConfigInt("SeedQueueSize", "MaxActiveUploads", 3);

    public bool QueueStalledEnabled => this.GetValueBoolean("QueueStalledEnabled", true);

    public int QueueStalledMinutes => this.GetValueInt("QueueStalledMinutes", 30);

    public int MagnetMetadataTimeoutSeconds => this.GetValueInt("MagnetMetadataTimeoutSeconds", 180);

    public int MaxActiveMetadataDownloads => this.GetValueInt("MaxActiveMetadataDownloads", 5);

    public string QueueOrderMode
    {
        get
        {
            var value = this.GetValue("QueueOrderMode", "Automatic");
            if (string.Equals(value, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                return "Manual";
            }

            return "Automatic";
        }
    }

    public int IdleSeedingLimitMinutes => this.GetValueInt("IdleSeedingLimitMinutes", 0);

    public int IdleSeedingLimitSeconds => this.GetValueInt("IdleSeedingLimitSeconds", 0);

    // Network & Sockets Extended
    public string NetworkInterfaceBinding => this.GetValue("NetworkInterfaceBinding", string.Empty);

    public int MaxConnectionsPerIp => this.GetValueInt("MaxConnectionsPerIp", 5);

    public int MaximumHalfOpenConnections => this.GetValueInt("MaximumHalfOpenConnections", 50);

    public bool AnonymousMode => this.GetValueBoolean("AnonymousMode", false);

    public bool ForceProxy => this.GetValueBoolean("ForceProxy", false);

    public int PeerDscp => this.GetValueInt("PeerDscp", 4);

    public bool PeerPortRandomOnStart => this.GetValueBoolean("PeerPortRandomOnStart", false);

    public int PeerPortRandomLow => this.GetValueInt("PeerPortRandomLow", 49152);

    public int PeerPortRandomHigh => this.GetValueInt("PeerPortRandomHigh", 65535);

    // MonoTorrent Specific
    public long DiskCacheBytes => Math.Max(0L, this.GetValueLong("DiskCacheBytes", (long)this.DiskWriteCacheSizeMb * 1024L * 1024L));

    public string DiskCachePolicy => this.GetValue("DiskCachePolicy", "ReadsAndWrites");

    public string FastResumeMode => this.GetValue("FastResumeMode", "BestEffort");

    public int AutoSaveFastResumeIntervalSeconds => this.GetValueInt("AutoSaveFastResumeIntervalSeconds", 300);

    public bool AutoSaveLoadMagnetMetadata => this.GetValueBoolean("AutoSaveLoadMagnetMetadata", true);

    public bool AutoSaveLoadDhtCache => this.GetValueBoolean("AutoSaveLoadDhtCache", true);

    public string PiecePickerStrategy => this.GetValue("PiecePickerStrategy", "RarestFirst");

    public bool EndGamePickerEnabled => this.GetValueBoolean("EndGamePickerEnabled", true);

    public int StaleRequestTimeoutSeconds => this.GetValueInt("StaleRequestTimeoutSeconds", 20);

    public int WebSeedDelaySeconds => this.GetValueInt("WebSeedDelaySeconds", 30);

    public int MaximumDiskReadRateKbps => this.GetValueInt("MaximumDiskReadRateKbps", 0);

    public int MaximumDiskWriteRateKbps => this.GetValueInt("MaximumDiskWriteRateKbps", 0);

    // libtorrent Specific
    public int HashingThreads => this.GetValueInt("HashingThreads", 2);

    public int AioThreads => this.GetValueInt("AioThreads", 4);

    public string DiskIoWriteMode => this.GetValue("DiskIoWriteMode", "OsCacheEnabled");

    public string DiskIoReadMode => this.GetValue("DiskIoReadMode", "OsCacheEnabled");

    public int FilePoolSize => this.GetValueInt("FilePoolSize", 256);

    public string ChokingAlgorithm => this.GetValue("ChokingAlgorithm", "FixedSlots");

    public string SeedChokingAlgorithm => this.GetValue("SeedChokingAlgorithm", "RoundRobin");

    public string MixedModeAlgorithm => this.GetValue("MixedModeAlgorithm", "PeerProportional");

    public string AlertMask => this.GetValue("AlertMask", "Error,Status,Storage,Tracker");

    // Transmission Specific
    public string ScriptTorrentDoneFilename => this.GetValue("ScriptTorrentDoneFilename", string.Empty);

    public bool ScriptTorrentDoneEnabled => this.GetTransmissionScriptEnabled("ScriptTorrentDoneEnabled", "ScriptTorrentDoneFilename");

    public string ScriptTorrentAddedFilename => this.GetValue("ScriptTorrentAddedFilename", string.Empty);

    public bool ScriptTorrentAddedEnabled => this.GetTransmissionScriptEnabled("ScriptTorrentAddedEnabled", "ScriptTorrentAddedFilename");

    public string ScriptTorrentDoneSeedingFilename => this.GetValue("ScriptTorrentDoneSeedingFilename", string.Empty);

    public bool ScriptTorrentDoneSeedingEnabled => this.GetTransmissionScriptEnabled("ScriptTorrentDoneSeedingEnabled", "ScriptTorrentDoneSeedingFilename");

    public bool PrefetchEnabled => this.GetValueBoolean("PrefetchEnabled", true);

    public bool ScrapePausedTorrentsEnabled => this.GetValueBoolean("ScrapePausedTorrentsEnabled", true);

    public bool RpcWhitelistEnabled => this.GetValueBoolean("RpcWhitelistEnabled", false);

    public string RpcWhitelist => this.GetValue("RpcWhitelist", "127.0.0.1,::1");

    // Swarm & Scripts
    public string OnDownloadCompleteScript => this.GetValue("OnDownloadCompleteScript", string.Empty);

    public string OnSeedGoalReachedScript => this.GetValue("OnSeedGoalReachedScript", string.Empty);

    public string DefaultTrackers => this.GetValue("DefaultTrackers", string.Empty);

    public string DhtBootstrapNodes => this.GetValue("DhtBootstrapNodes", "router.bittorrent.com:6881,dht.transmissionbt.com:6881,router.utorrent.com:6881,dht.aelitis.com:6881");

    // Speed & Bandwidth
    public int MaxUploadSpeedKbps => this.GetValueInt("MaxUploadSpeedKbps", 0);

    public int MaxDownloadSpeedKbps => this.GetValueInt("MaxDownloadSpeedKbps", 0);

    public bool AlternativeSpeedEnabled => this.GetValueBoolean("AlternativeSpeedEnabled", false);

    public int AltUploadSpeedKbps => this.GetValueInt("AltUploadSpeedKbps", 500);

    public int AltDownloadSpeedKbps => this.GetValueInt("AltDownloadSpeedKbps", 2000);

    public double GlobalSeedRatioLimit => this.GetValueDouble("GlobalSeedRatioLimit", 0.0);

    // Speed Distribution
    public string UploadDistributionAlgorithm => this.GetValue("UploadDistributionAlgorithm", "Equal");

    public int UploadDistributionSpreadPercentage => this.GetValueInt("UploadDistributionSpreadPercentage", 50);

    public string UploadRedistributionMode => this.GetValue("UploadRedistributionMode", "tick");

    public int UploadCustomIntervalMinutes => this.GetValueInt("UploadCustomIntervalMinutes", 5);

    public int UploadStoppedMinPercentage => this.GetValueInt("UploadStoppedMinPercentage", 20);

    public int UploadStoppedMaxPercentage => this.GetValueInt("UploadStoppedMaxPercentage", 40);

    public string DownloadDistributionAlgorithm => this.GetValue("DownloadDistributionAlgorithm", "Equal");

    public int DownloadDistributionSpreadPercentage => this.GetValueInt("DownloadDistributionSpreadPercentage", 50);

    public string DownloadRedistributionMode => this.GetValue("DownloadRedistributionMode", "tick");

    public int DownloadCustomIntervalMinutes => this.GetValueInt("DownloadCustomIntervalMinutes", 5);

    public int DownloadStoppedMinPercentage => this.GetValueInt("DownloadStoppedMinPercentage", 20);

    public int DownloadStoppedMaxPercentage => this.GetValueInt("DownloadStoppedMaxPercentage", 40);

    public double SpeedVariationMin => this.GetValueDouble("SpeedVariationMin", 0.2);

    public double SpeedVariationMax => this.GetValueDouble("SpeedVariationMax", 0.8);

    public int DownloadThresholdPercent => this.GetValueInt("DownloadThresholdPercent", 80);

    public long MonthlyBandwidthQuotaBytes => this.GetValueLong("MonthlyBandwidthQuotaBytes", 0L);

    public int MonthlyBandwidthQuotaGb => this.GetValueInt("MonthlyBandwidthQuotaGb", 0);

    public int BandwidthQuotaThresholdPercent => this.GetValueInt("BandwidthQuotaThresholdPercent", this.DownloadThresholdPercent);

    // Scheduler
    public bool SchedulerEnabled => this.GetValueBoolean("SchedulerEnabled", false);

    public int SchedulerStartHour => this.GetValueInt("SchedulerStartHour", 8);

    public int SchedulerStartMinute => this.GetValueInt("SchedulerStartMinute", 0);

    public int SchedulerEndHour => this.GetValueInt("SchedulerEndHour", 23);

    public int SchedulerEndMinute => this.GetValueInt("SchedulerEndMinute", 0);

    public bool SchedulerMonday => this.GetValueBoolean("SchedulerMonday", true);

    public bool SchedulerTuesday => this.GetValueBoolean("SchedulerTuesday", true);

    public bool SchedulerWednesday => this.GetValueBoolean("SchedulerWednesday", true);

    public bool SchedulerThursday => this.GetValueBoolean("SchedulerThursday", true);

    public bool SchedulerFriday => this.GetValueBoolean("SchedulerFriday", true);

    public bool SchedulerSaturday => this.GetValueBoolean("SchedulerSaturday", true);

    public bool SchedulerSunday => this.GetValueBoolean("SchedulerSunday", true);

    // Peer Protocol
    public int HandshakeTimeoutSeconds => this.GetValueInt("HandshakeTimeoutSeconds", 30);

    public int MessageReadTimeoutSeconds => this.GetValueInt("MessageReadTimeoutSeconds", 60);

    public int KeepAliveIntervalSeconds => this.GetValueInt("KeepAliveIntervalSeconds", 120);

    public int PeerContactIntervalSeconds => this.GetValueInt("PeerContactIntervalSeconds", 30);

    public int UdpTrackerTimeoutSeconds => this.GetValueInt("UdpTrackerTimeoutSeconds", 15);

    public int HttpTrackerTimeoutSeconds => this.GetValueInt("HttpTrackerTimeoutSeconds", 30);

    public int PeerRequestCount => this.GetValueInt("PeerRequestCount", 16);

    // Peer Behavior
    public double SeederUploadActivityProbability => this.GetValueDouble("SeederUploadActivityProbability", 0.7);

    public double PeerIdleChance => this.GetValueDouble("PeerIdleChance", 0.1);

    public double PeerDropoutProbability => this.GetValueDouble("PeerDropoutProbability", 0.05);

    public double ConnectionRotationPercentage => this.GetValueDouble("ConnectionRotationPercentage", 0.2);

    // Protocol Extensions
    public bool ExtensionUtMetadata => this.GetValueBoolean("ExtensionUtMetadata", true);

    public bool ExtensionUtPex => this.GetValueBoolean("ExtensionUtPex", true);

    public bool ExtensionLtDontHave => this.GetValueBoolean("ExtensionLtDontHave", true);

    public bool ExtensionFastExtension => this.GetValueBoolean("ExtensionFastExtension", true);

    public bool UtpEnabled => this.GetValueBoolean("UtpEnabled", true);

    public bool TcpFallback => this.GetValueBoolean("TcpFallback", true);

    public int TransportConnectionTimeoutSeconds => this.GetValueInt("TransportConnectionTimeoutSeconds", 30);

    public int PexInterval => this.GetValueInt("PexInterval", 60);

    public int PexMaxPeersPerMessage => this.GetValueInt("PexMaxPeersPerMessage", 50);

    // Multi-Tracker
    public bool MultiTrackerEnabled => this.GetValueBoolean("MultiTrackerEnabled", true);

    public bool MultiTrackerFailoverEnabled => this.GetValueBoolean("MultiTrackerFailoverEnabled", true);

    public bool AnnounceToAllTiers => this.GetValueBoolean("AnnounceToAllTiers", true);

    public bool AnnounceToAllInTier => this.GetValueBoolean("AnnounceToAllInTier", false);

    public int FailoverMaxConsecutiveFailures => this.GetValueInt("FailoverMaxConsecutiveFailures", 3);

    public int FailoverBackoffBaseSeconds => this.GetValueInt("FailoverBackoffBaseSeconds", 30);

    public int FailoverMaxBackoffSeconds => this.GetValueInt("FailoverMaxBackoffSeconds", 1800);

    // DHT
    public int DhtRoutingTableSize => this.GetValueInt("DhtRoutingTableSize", 200);

    public int DhtAnnouncementInterval => this.GetValueInt("DhtAnnouncementInterval", 1800);

    public int DhtBootstrapTimeout => this.GetValueInt("DhtBootstrapTimeout", 30);

    public int DhtQueryTimeout => this.GetValueInt("DhtQueryTimeout", 15);

    public int DhtMaxNodes => this.GetValueInt("DhtMaxNodes", 1000);

    public int DhtBucketSize => this.GetValueInt("DhtBucketSize", 8);

    public int DhtConcurrentQueries => this.GetValueInt("DhtConcurrentQueries", 4);

    public bool DhtAutoBootstrap => this.GetValueBoolean("DhtAutoBootstrap", true);

    public bool DhtRateLimitEnabled => this.GetValueBoolean("DhtRateLimitEnabled", true);

    public int DhtMaxQueriesPerSecond => this.GetValueInt("DhtMaxQueriesPerSecond", 30);

    // Simulation
    public bool ClientBehaviorEngineEnabled => this.GetValueBoolean("ClientBehaviorEngineEnabled", true);

    public string PrimaryClient => this.GetValue("PrimaryClient", this.GetValue("ClientEmulationPreset", ClientEmulationPresets.DefaultClient));

    public string ClientEmulationPreset => this.PrimaryClient;

    public double BehaviorVariation => this.GetValueDouble("BehaviorVariation", 0.15);

    public bool ClientProfileSwitching => this.GetValueBoolean("ClientProfileSwitching", false);

    public double SwitchClientProbability => this.GetValueDouble("SwitchClientProbability", 0.05);

    public string TrafficPatternProfile => this.GetValue("TrafficPatternProfile", "HomeUser");

    public bool RealisticVariations => this.GetValueBoolean("RealisticVariations", true);

    public bool TimeBasedPatterns => this.GetValueBoolean("TimeBasedPatterns", true);

    public bool SwarmIntelligenceEnabled => this.GetValueBoolean("SwarmIntelligenceEnabled", true);

    public double SwarmAdaptationRate => this.GetValueDouble("SwarmAdaptationRate", 0.1);

    public int SwarmPeerAnalysisDepth => this.GetValueInt("SwarmPeerAnalysisDepth", 10);

    // Tracker Server
    public bool TrackerServerEnabled => this.GetValueBoolean("TrackerServerEnabled", false);

    public bool TrackerHttpEnabled => this.GetValueBoolean("TrackerHttpEnabled", true);

    public int TrackerHttpPort => this.GetValueInt("TrackerHttpPort", 6969);

    public bool TrackerUdpEnabled => this.GetValueBoolean("TrackerUdpEnabled", true);

    public int TrackerUdpPort => this.GetValueInt("TrackerUdpPort", 6969);

    public string TrackerBindAddress => this.GetValue("TrackerBindAddress", "0.0.0.0");

    public int TrackerAnnounceInterval => this.GetValueInt("TrackerAnnounceInterval", 1800);

    public int TrackerMaxPeersPerAnnounce => this.GetValueInt("TrackerMaxPeersPerAnnounce", 50);

    public bool TrackerEnableScrape => this.GetValueBoolean("TrackerEnableScrape", true);

    public bool TrackerPrivateMode => this.GetValueBoolean("TrackerPrivateMode", false);

    public bool TrackerLogAnnounces => this.GetValueBoolean("TrackerLogAnnounces", false);

    public int TrackerRateLimitPerMinute => this.GetValueInt("TrackerRateLimitPerMinute", 60);

    public int TrackerMaxSwarms => this.GetValueInt("TrackerMaxSwarms", 20000);

    // Media Enrichment
    public bool AutoEnrichEnabled => this.GetValueBoolean("AutoEnrichEnabled", true);

    public string MediaCachePath => this.GetValue("MediaCachePath", string.Empty);

    public bool CacheArtworkThumbnails => this.GetValueBoolean("CacheArtworkThumbnails", true);

    public bool AutoPruneRemovedArtwork => this.GetValueBoolean("AutoPruneRemovedArtwork", true);

    public string TmdbApiKey => this.GetValue("TmdbApiKey", Environment.GetEnvironmentVariable("TMDB_API_KEY") ?? string.Empty);

    public string TvdbApiKey => this.GetValue("TvdbApiKey", Environment.GetEnvironmentVariable("TVDB_API_KEY") ?? string.Empty);

    public string TvdbPin => this.GetValue("TvdbPin", Environment.GetEnvironmentVariable("TVDB_PIN") ?? string.Empty);

    // Backup & Restore
    public int DatabaseBackupTimeoutSeconds => this.GetValueInt("DatabaseBackupTimeoutSeconds", 600);

    public int DatabaseRestoreTimeoutSeconds => this.GetValueInt("DatabaseRestoreTimeoutSeconds", 600);

    public int BackupRetentionDays => this.GetValueInt("BackupRetentionDays", 28);

    public int BackupRetentionMaxCount => this.GetValueInt("BackupRetentionMaxCount", 14);

    // Advanced & Logging
    public bool LogToFile => this.GetValueBoolean("LogToFile", true);

    public string FileLogLevel => this.GetValue("FileLogLevel", "Info");

    public bool DebugMode => this.GetValueBoolean("DebugMode", false);

    public int UiRefreshRateSec => this.GetValueInt("UiRefreshRateSec", 2);

    // SSRF & Security
    public bool AllowPrivateNetworkRequests => this.GetValueBoolean("AllowPrivateNetworkRequests", true);

    public string AllowedSsrfHostnames => this.GetValue("AllowedSsrfHostnames", string.Empty);

    public string AllowedSsrfSubnets => this.GetValue("AllowedSsrfSubnets", string.Empty);

    // Process & Extraction Timeouts & Storage
    public int CustomScriptTimeoutSeconds => this.GetValueInt("CustomScriptTimeoutSeconds", 60);

    public int ArchiveExtractionTimeoutMinutes => this.GetValueInt("ArchiveExtractionTimeoutMinutes", 30);

    public string ExtractorTempDir => this.GetValue("ExtractorTempDir", string.Empty);

    // Torznab & Search Limits
    public int TorznabDefaultPageSize => this.GetValueInt("TorznabDefaultPageSize", 50);

    public int TorznabMaxPageSize => this.GetValueInt("TorznabMaxPageSize", 100);
}

public class ConfigSavedEvent : IEvent
{
}

public class ConfigFileSavedEvent : IEvent
{
}
