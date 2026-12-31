// Copyright (c) FeedItOut. All rights reserved.

using System.Threading.Tasks;
using NzbDrone.Core.Configuration;

namespace NzbDrone.Core.BitTorrent;

// One reading of the torrent caps. Every engine and the queue manager use this
// so a download slot, a seed slot, and a speed limit cannot mean three different numbers.
public readonly record struct TorrentSessionLimits
{
    public const int UnlimitedSentinel = 1_000_000;

    public bool QueueingEnabled { get; init; }

    public int MaxDownloads { get; init; }

    public int MaxSeeds { get; init; }

    public int MaxTotal { get; init; }

    public int DownloadSpeedKbps { get; init; }

    public int UploadSpeedKbps { get; init; }

    public int GlobalConnections { get; init; }

    public int PerTorrentConnections { get; init; }

    public int UploadSlots { get; init; }

    public static TorrentSessionLimits FromConfig(IConfigService config)
    {
        if (config == null)
        {
            return new TorrentSessionLimits { QueueingEnabled = true };
        }

        var queueingEnabled = config.GetValueBoolean("QueueingEnabled", true);
        var maxDownloads = config.DownloadQueueSize > 0
            ? config.DownloadQueueSize
            : config.MaxActiveDownloads;
        var maxSeeds = config.SeedQueueSize > 0
            ? config.SeedQueueSize
            : config.MaxActiveUploads;
        var maxTotal = config.MaxActiveTorrents;
        if (!queueingEnabled)
        {
            maxDownloads = 0;
            maxSeeds = 0;
            maxTotal = 0;
        }

        var alternativeSpeed = config.AlternativeSpeedEnabled;
        var downloadSpeedKbps = alternativeSpeed
            ? (config.AltDownloadSpeedKbps < 0 ? 1 : config.AltDownloadSpeedKbps)
            : config.MaxDownloadSpeedKbps;
        var uploadSpeedKbps = alternativeSpeed
            ? (config.AltUploadSpeedKbps < 0 ? 1 : config.AltUploadSpeedKbps)
            : config.MaxUploadSpeedKbps;

        return new TorrentSessionLimits
        {
            QueueingEnabled = queueingEnabled,
            MaxDownloads = maxDownloads,
            MaxSeeds = maxSeeds,
            MaxTotal = maxTotal,
            DownloadSpeedKbps = downloadSpeedKbps,
            UploadSpeedKbps = uploadSpeedKbps,
            GlobalConnections = config.MaxGlobalConnections,
            PerTorrentConnections = config.MaxPerTorrentConnections,
            UploadSlots = config.MaxUploadSlots,
        };
    }

    // Engines that have no unlimited value take a large sentinel instead of 0.
    public static int EngineSlot(int configured)
    {
        return configured > 0 ? configured : UnlimitedSentinel;
    }

    public bool HasDownloadSlot(int activeDownloads, int activeTotal)
    {
        return (this.MaxDownloads <= 0 || activeDownloads < this.MaxDownloads)
            && (this.MaxTotal <= 0 || activeTotal < this.MaxTotal);
    }

    public bool HasSeedSlot(int activeSeeds, int activeTotal)
    {
        return (this.MaxSeeds <= 0 || activeSeeds < this.MaxSeeds)
            && (this.MaxTotal <= 0 || activeTotal < this.MaxTotal);
    }
}

// One settings save asks every engine adapter. A stopped engine leaves the
// call alone. The one that is running writes the caps into its session.
public interface IConfiguredSessionLimits
{
    Task ApplyConfiguredSessionAsync();
}
