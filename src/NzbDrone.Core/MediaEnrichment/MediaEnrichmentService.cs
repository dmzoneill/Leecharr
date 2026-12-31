// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.ArrIntegration;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Extraction;
using NzbDrone.Core.Http;
using NzbDrone.Core.Http.Transport;
using NzbDrone.Core.MediaEnrichment.Providers;
using NzbDrone.Core.MediaInspection;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Torrents;

namespace NzbDrone.Core.MediaEnrichment;

public class MediaEnrichedEvent : IEvent
{
    public int TorrentId { get; set; }

    public TorrentMediaMetadata Metadata { get; set; }
}

public interface IMediaEnrichmentService
{
    Task<TorrentMediaMetadata> EnrichTorrentAsync(Torrent torrent, string filePath = null);

    TorrentMediaMetadata GetMetadata(int torrentId);

    Dictionary<int, TorrentMediaMetadata> GetAllMetadata()
    {
        return new Dictionary<int, TorrentMediaMetadata>();
    }

    void DeleteMetadata(int torrentId);

    void CleanupTorrentCache(int torrentId);

    void DeleteMediaCache(int torrentId);

    void AdoptSharedArtwork(TorrentMediaMetadata metadata);

    void PublishSharedArtwork(TorrentMediaMetadata metadata);

    Task<string> CacheArtworkAsync(string url, int torrentId, string type);

    Task CacheMissingArtworkAsync(TorrentMediaMetadata metadata);

    Task BackfillArtworkAsync(IEnumerable<Torrent> torrents, CancellationToken cancellationToken = default);
}

public class MediaEnrichmentService : IMediaEnrichmentService, IHandle<TorrentDownloadCompletedEvent>, IHandle<ArchiveExtractionCompletedEvent>
{
    private readonly ITorrentMediaMetadataRepository repository;
    private readonly IMediaContainerInspector inspector;
    private readonly IConfigService configService;
    private readonly IAppFolderInfo appFolderInfo;
    private readonly IEventAggregator eventAggregator;
    private readonly IMediaMetadataService mediaMetadataService;
    private readonly IArrConnectionRepository arrRepository;
    private readonly ISafeHttpClientService safeHttpClientService;
    private readonly HttpClient httpClient;
    private readonly ITorrentFileRepository torrentFileRepository;
    private readonly ITorrentFileService torrentFileService;
    private readonly Logger logger;
    private readonly ConcurrentDictionary<int, DateTime> artworkEnrichAttempts = new();
    private int backfillRunning;
    private static readonly Logger StaticLogger = LogManager.GetCurrentClassLogger();

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".mov", ".wmv", ".flv", ".webm", ".m4v", ".ts", ".m2ts", ".iso",
        ".mp3", ".flac", ".aac", ".ogg", ".wav", ".m4a", ".opus", ".wma",
    };

    public MediaEnrichmentService(
        ITorrentMediaMetadataRepository repository,
        IMediaContainerInspector inspector,
        IConfigService configService,
        IAppFolderInfo appFolderInfo,
        IEventAggregator eventAggregator,
        IMediaMetadataService mediaMetadataService = null,
        IArrConnectionRepository arrRepository = null,
        ISafeHttpClientService safeHttpClientService = null,
        HttpClient httpClient = null,
        IHttpTransportEngine transportEngine = null,
        ITorrentFileRepository torrentFileRepository = null,
        ITorrentFileService torrentFileService = null)
    {
        this.repository = repository;
        this.inspector = inspector;
        this.configService = configService;
        this.appFolderInfo = appFolderInfo;
        this.eventAggregator = eventAggregator;
        this.mediaMetadataService = mediaMetadataService;
        this.arrRepository = arrRepository;
        this.safeHttpClientService = safeHttpClientService ?? (httpClient != null ? new SafeHttpClientService(httpClient) : (transportEngine != null ? new SafeHttpClientService(transportEngine) : new SafeHttpClientService()));
        this.httpClient = httpClient ?? (transportEngine != null ? new HttpClient(new DynamicHttpTransportHandler(transportEngine), disposeHandler: true) { Timeout = TimeSpan.FromSeconds(15) } : new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        this.torrentFileRepository = torrentFileRepository;
        this.torrentFileService = torrentFileService;
        this.logger = LogManager.GetCurrentClassLogger();
    }

    public async Task<TorrentMediaMetadata> EnrichTorrentAsync(Torrent torrent, string filePath = null)
    {
        if (torrent == null)
        {
            return null;
        }

        this.logger.Debug("Enriching metadata for torrent: {0}", torrent.Name);

        var existing = torrent.Id > 0 ? this.repository.GetByTorrentId(torrent.Id) : null;
        var metadata = existing ?? new TorrentMediaMetadata { TorrentId = torrent.Id };
        var requestedArrType = GuessArrType(torrent.Category, torrent.Name);
        if (metadata != null && !string.Equals(requestedArrType, MediaTypeClassifier.Unknown, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(metadata.ArrType, requestedArrType, StringComparison.OrdinalIgnoreCase))
        {
            ClearCrossMediaMetadata(metadata, requestedArrType);
        }

        // 1. Inspect container metadata if local file is available
        if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
        {
            try
            {
                var containerInfo = this.inspector.InspectFile(filePath);
                if (containerInfo != null)
                {
                    metadata.MediaInfoJson = JsonSerializer.Serialize(containerInfo);
                }
                else
                {
                    this.PublishMediaInspectionFailed(torrent, filePath, "Media inspection returned no metadata.");
                }
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Failed to inspect media file: {0}", filePath);
                this.PublishMediaInspectionFailed(torrent, filePath, ex.Message);
            }
        }

        // A series poster already on disk should land before any metadata provider runs.
        var artworkTask = Task.CompletedTask;
        this.AdoptSharedArtwork(metadata);
        if (HasLocalFile(metadata.PosterLocalPath))
        {
            this.SaveMetadata(metadata);
            this.PublishSharedArtwork(metadata);
        }
        else if (!string.IsNullOrWhiteSpace(metadata.PosterUrl))
        {
            artworkTask = this.DownloadAndPublishArtworkAsync(metadata);
        }

        void NotePartialArtwork(MediaMetadata partial)
        {
            if (partial == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(metadata.PosterUrl) && !string.IsNullOrWhiteSpace(partial.PosterUrl))
            {
                metadata.PosterUrl = RewriteContainerCoverUrl(partial.PosterUrl);
            }

            if (string.IsNullOrWhiteSpace(metadata.BackdropUrl) && !string.IsNullOrWhiteSpace(partial.BackdropUrl))
            {
                metadata.BackdropUrl = RewriteContainerCoverUrl(partial.BackdropUrl);
            }

            if (string.IsNullOrWhiteSpace(metadata.BannerUrl) && !string.IsNullOrWhiteSpace(partial.BannerUrl))
            {
                metadata.BannerUrl = RewriteContainerCoverUrl(partial.BannerUrl);
            }

            if (string.IsNullOrWhiteSpace(metadata.TvdbId) && !string.IsNullOrWhiteSpace(partial.TvdbId))
            {
                metadata.TvdbId = partial.TvdbId;
            }

            if (string.IsNullOrWhiteSpace(metadata.TmdbId) && !string.IsNullOrWhiteSpace(partial.TmdbId))
            {
                metadata.TmdbId = partial.TmdbId;
            }

            if (string.IsNullOrWhiteSpace(metadata.ImdbId) && !string.IsNullOrWhiteSpace(partial.ImdbId))
            {
                metadata.ImdbId = partial.ImdbId;
            }

            if (metadata.ArrMediaId <= 0 && partial.ArrMediaId > 0)
            {
                metadata.ArrMediaId = partial.ArrMediaId;
            }

            if (string.IsNullOrWhiteSpace(metadata.ArrType) && !string.IsNullOrWhiteSpace(partial.MediaType))
            {
                metadata.ArrType = partial.MediaType;
            }

            if (artworkTask.IsCompleted
                && !HasLocalFile(metadata.PosterLocalPath)
                && !string.IsNullOrWhiteSpace(metadata.PosterUrl))
            {
                artworkTask = this.DownloadAndPublishArtworkAsync(metadata);
            }
        }

        // 2. Query dynamic metadata providers if available
        if (this.mediaMetadataService != null && !string.IsNullOrWhiteSpace(torrent.Name))
        {
            try
            {
                var dynamicMeta = await this.mediaMetadataService.GetMetadataAsync(torrent.Name, torrent.Category, null, torrent.InfoHash, filePath, NotePartialArtwork);
                if (dynamicMeta != null)
                {
                    if (!string.IsNullOrEmpty(dynamicMeta.Title))
                    {
                        metadata.Title = dynamicMeta.Title;
                    }

                    if (dynamicMeta.Year > 0)
                    {
                        metadata.Year = dynamicMeta.Year;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.Overview))
                    {
                        metadata.Overview = dynamicMeta.Overview;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.PosterUrl))
                    {
                        metadata.PosterUrl = dynamicMeta.PosterUrl;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.BackdropUrl))
                    {
                        metadata.BackdropUrl = dynamicMeta.BackdropUrl;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.BannerUrl))
                    {
                        metadata.BannerUrl = dynamicMeta.BannerUrl;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.Genres))
                    {
                        metadata.Genres = dynamicMeta.Genres;
                    }

                    if (dynamicMeta.Rating > 0)
                    {
                        metadata.Rating = dynamicMeta.Rating;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.ImdbId))
                    {
                        metadata.ImdbId = dynamicMeta.ImdbId;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.TmdbId))
                    {
                        metadata.TmdbId = dynamicMeta.TmdbId;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.TvdbId))
                    {
                        metadata.TvdbId = dynamicMeta.TvdbId;
                    }

                    var expectedArrType = MediaTypeClassifier.GuessArrType(torrent.Category, torrent.Name);
                    if (!string.Equals(expectedArrType, MediaTypeClassifier.Unknown, StringComparison.OrdinalIgnoreCase))
                    {
                        metadata.ArrType = expectedArrType;
                    }
                    else if (string.IsNullOrWhiteSpace(metadata.ArrType) && !string.IsNullOrEmpty(dynamicMeta.MediaType))
                    {
                        metadata.ArrType = MediaTypeClassifier.GetArrTypeFromMediaType(dynamicMeta.MediaType);
                    }

                    if (dynamicMeta.ArrMediaId > 0)
                    {
                        metadata.ArrMediaId = dynamicMeta.ArrMediaId;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.MusicBrainzId))
                    {
                        metadata.MusicBrainzId = dynamicMeta.MusicBrainzId;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.ArtistName))
                    {
                        metadata.ArtistName = dynamicMeta.ArtistName;
                    }

                    if (!string.IsNullOrEmpty(dynamicMeta.AlbumTitle))
                    {
                        metadata.AlbumTitle = dynamicMeta.AlbumTitle;
                    }

                    if (dynamicMeta.Cast != null && dynamicMeta.Cast.Count > 0)
                    {
                        metadata.Cast = TorrentMediaCastCodec.Serialize(dynamicMeta.Cast);
                    }
                }
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Failed to query dynamic metadata for {0}", torrent.Name);
            }
        }

        // 3. Fallback title and heuristics from Torrent Name if empty
        if (string.IsNullOrEmpty(metadata.Title) || string.IsNullOrEmpty(metadata.MediaInfoJson))
        {
            var guessed = this.inspector.Inspect(new MemoryStream(new byte[8]), torrent.Name);
            if (string.IsNullOrEmpty(metadata.Title))
            {
                metadata.Title = torrent.Name;
            }

            if (string.IsNullOrEmpty(metadata.MediaInfoJson) && guessed != null)
            {
                metadata.MediaInfoJson = JsonSerializer.Serialize(guessed);
            }
        }

        if (string.IsNullOrEmpty(metadata.MediaInfoJson))
        {
            try
            {
                var guessed = this.inspector.Inspect(new MemoryStream(new byte[8]), torrent.Name);
                if (guessed != null)
                {
                    metadata.MediaInfoJson = JsonSerializer.Serialize(guessed);
                }
            }
            catch (Exception ex)
            {
                this.logger.Debug(ex, "Failed to inspect name heuristics for {0}", torrent.Name);
            }
        }

        if (string.IsNullOrEmpty(metadata.ArrType))
        {
            metadata.ArrType = GuessArrType(torrent.Category, torrent.Name);
        }

        this.AdoptSharedArtwork(metadata);

        await artworkTask.ConfigureAwait(false);
        await this.CacheMissingArtworkAsync(metadata).ConfigureAwait(false);

        if (torrent.Id > 0)
        {
            this.SaveMetadata(metadata);
            this.PublishSharedArtwork(metadata);
        }

        return metadata;
    }

    public TorrentMediaMetadata GetMetadata(int torrentId)
    {
        var metadata = this.repository.GetByTorrentId(torrentId);
        this.RestoreCachedArtworkPaths(metadata);
        this.RepairMissingPoster(metadata);
        return metadata;
    }

    public Dictionary<int, TorrentMediaMetadata> GetAllMetadata()
    {
        try
        {
            return this.repository.All()
                .GroupBy(m => m.TorrentId)
                .ToDictionary(g => g.Key, g =>
                {
                    var metadata = g.First();
                    this.RestoreCachedArtworkPaths(metadata);
                    this.RepairMissingPoster(metadata);
                    return metadata;
                });
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to load all media metadata");
            return new Dictionary<int, TorrentMediaMetadata>();
        }
    }

    public void DeleteMetadata(int torrentId)
    {
        this.CleanupTorrentCache(torrentId);

        var metadata = this.repository.GetByTorrentId(torrentId);
        if (metadata != null)
        {
            // Prune artwork if configured
            if (this.configService.AutoPruneRemovedArtwork)
            {
                DeleteLocalFile(metadata.PosterLocalPath);
                DeleteLocalFile(metadata.BackdropLocalPath);
                DeleteLocalFile(metadata.BannerLocalPath);
            }

            this.repository.DeleteByTorrentId(torrentId);
        }
    }

    public void DeleteMediaCache(int torrentId)
    {
        this.CleanupTorrentCache(torrentId);
    }

    public void CleanupTorrentCache(int torrentId)
    {
        try
        {
            var mediaCacheBase = Path.Combine(this.appFolderInfo.AppDataFolder, "MediaCache");
            if (Directory.Exists(mediaCacheBase))
            {
                var cacheDir = Path.Combine(mediaCacheBase, torrentId.ToString());
                if (Directory.Exists(cacheDir))
                {
                    Directory.Delete(cacheDir, recursive: true);
                    this.logger.Debug("Cleaned up media cache directory for torrent {0}", torrentId);
                }

                // Prune hash-named cache directories associated with that torrent or pre-enrichment lookups
                var metadata = this.repository?.GetByTorrentId(torrentId);
                if (metadata != null)
                {
                    if (!string.IsNullOrWhiteSpace(metadata.PosterUrl))
                    {
                        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata.PosterUrl)))[..16].ToLowerInvariant();
                        var hashDir = Path.Combine(mediaCacheBase, hash);
                        if (Directory.Exists(hashDir))
                        {
                            Directory.Delete(hashDir, recursive: true);
                            this.logger.Debug("Pruned pre-enrichment poster cache directory {0} for torrent {1}", hash, torrentId);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(metadata.BackdropUrl))
                    {
                        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata.BackdropUrl)))[..16].ToLowerInvariant();
                        var hashDir = Path.Combine(mediaCacheBase, hash);
                        if (Directory.Exists(hashDir))
                        {
                            Directory.Delete(hashDir, recursive: true);
                            this.logger.Debug("Pruned pre-enrichment backdrop cache directory {0} for torrent {1}", hash, torrentId);
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(metadata.BannerUrl))
                    {
                        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata.BannerUrl)))[..16].ToLowerInvariant();
                        var hashDir = Path.Combine(mediaCacheBase, hash);
                        if (Directory.Exists(hashDir))
                        {
                            Directory.Delete(hashDir, recursive: true);
                            this.logger.Debug("Pruned pre-enrichment banner cache directory {0} for torrent {1}", hash, torrentId);
                        }
                    }

                    PruneCacheDirForFilePath(mediaCacheBase, metadata.PosterLocalPath);
                    PruneCacheDirForFilePath(mediaCacheBase, metadata.BackdropLocalPath);
                    PruneCacheDirForFilePath(mediaCacheBase, metadata.BannerLocalPath);
                }
            }
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to clean up media cache directory for torrent: {0}", torrentId);
        }
    }

    public void AdoptSharedArtwork(TorrentMediaMetadata metadata)
    {
        if (metadata == null || metadata.TorrentId <= 0 || this.repository == null)
        {
            return;
        }

        if (HasLocalFile(metadata.PosterLocalPath)
            && HasLocalFile(metadata.BackdropLocalPath)
            && HasLocalFile(metadata.BannerLocalPath))
        {
            return;
        }

        List<TorrentMediaMetadata> related;
        try
        {
            related = this.repository.GetRelated(metadata);
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Failed to look up shared artwork for torrent {0}", metadata.TorrentId);
            return;
        }

        if (related == null)
        {
            return;
        }

        foreach (var donor in related)
        {
            if (donor == null || donor.TorrentId == metadata.TorrentId)
            {
                continue;
            }

            this.CopyArtworkField(donor, metadata, "poster", static item => item.PosterLocalPath, static (item, path) => item.PosterLocalPath = path, static item => item.PosterUrl, static (item, url) => item.PosterUrl = url);
            this.CopyArtworkField(donor, metadata, "backdrop", static item => item.BackdropLocalPath, static (item, path) => item.BackdropLocalPath = path, static item => item.BackdropUrl, static (item, url) => item.BackdropUrl = url);
            this.CopyArtworkField(donor, metadata, "banner", static item => item.BannerLocalPath, static (item, path) => item.BannerLocalPath = path, static item => item.BannerUrl, static (item, url) => item.BannerUrl = url);
        }
    }

    public void PublishSharedArtwork(TorrentMediaMetadata metadata)
    {
        if (metadata == null || metadata.TorrentId <= 0 || this.repository == null)
        {
            return;
        }

        if (!HasLocalFile(metadata.PosterLocalPath)
            && !HasLocalFile(metadata.BackdropLocalPath)
            && !HasLocalFile(metadata.BannerLocalPath))
        {
            return;
        }

        List<TorrentMediaMetadata> related;
        try
        {
            related = this.repository.GetRelated(metadata);
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Failed to share artwork from torrent {0}", metadata.TorrentId);
            return;
        }

        if (related == null)
        {
            return;
        }

        foreach (var sibling in related)
        {
            if (sibling == null || sibling.Id <= 0 || sibling.TorrentId == metadata.TorrentId)
            {
                continue;
            }

            var changed = false;
            changed |= this.CopyArtworkField(metadata, sibling, "poster", static item => item.PosterLocalPath, static (item, path) => item.PosterLocalPath = path, static item => item.PosterUrl, static (item, url) => item.PosterUrl = url);
            changed |= this.CopyArtworkField(metadata, sibling, "backdrop", static item => item.BackdropLocalPath, static (item, path) => item.BackdropLocalPath = path, static item => item.BackdropUrl, static (item, url) => item.BackdropUrl = url);
            changed |= this.CopyArtworkField(metadata, sibling, "banner", static item => item.BannerLocalPath, static (item, path) => item.BannerLocalPath = path, static item => item.BannerUrl, static (item, url) => item.BannerUrl = url);
            if (!changed)
            {
                continue;
            }

            this.repository.Update(sibling);
            if (this.eventAggregator != null)
            {
                this.eventAggregator.PublishEvent(new MediaEnrichedEvent
                {
                    TorrentId = sibling.TorrentId,
                    Metadata = sibling,
                });
            }
        }
    }

    public async Task CacheMissingArtworkAsync(TorrentMediaMetadata metadata)
    {
        if (metadata == null || metadata.TorrentId <= 0)
        {
            return;
        }

        if (!HasLocalFile(metadata.PosterLocalPath) && !string.IsNullOrWhiteSpace(metadata.PosterUrl))
        {
            var path = await this.CacheArtworkAsync(metadata.PosterUrl, metadata.TorrentId, "poster").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(path))
            {
                metadata.PosterLocalPath = path;
            }
        }

        if (!HasLocalFile(metadata.BackdropLocalPath) && !string.IsNullOrWhiteSpace(metadata.BackdropUrl))
        {
            var path = await this.CacheArtworkAsync(metadata.BackdropUrl, metadata.TorrentId, "backdrop").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(path))
            {
                metadata.BackdropLocalPath = path;
            }
        }

        if (!HasLocalFile(metadata.BannerLocalPath) && !string.IsNullOrWhiteSpace(metadata.BannerUrl))
        {
            var path = await this.CacheArtworkAsync(metadata.BannerUrl, metadata.TorrentId, "banner").ConfigureAwait(false);
            if (!string.IsNullOrEmpty(path))
            {
                metadata.BannerLocalPath = path;
            }
        }
    }

    public async Task BackfillArtworkAsync(IEnumerable<Torrent> torrents, CancellationToken cancellationToken = default)
    {
        if (torrents == null || Interlocked.Exchange(ref this.backfillRunning, 1) == 1)
        {
            return;
        }

        var shared = 0;
        var downloaded = 0;
        var enriched = 0;
        try
        {
            var list = torrents.Where(torrent => torrent != null && torrent.Id > 0).ToList();
            var needsDownload = new List<(Torrent Torrent, TorrentMediaMetadata Metadata)>();
            var needsEnrich = new List<Torrent>();

            foreach (var torrent in list)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var metadata = this.repository?.GetByTorrentId(torrent.Id);
                if (metadata == null)
                {
                    needsEnrich.Add(torrent);
                    continue;
                }

                var requestedArrType = GuessArrType(torrent.Category, torrent.Name);
                if (!string.Equals(requestedArrType, MediaTypeClassifier.Unknown, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(metadata.ArrType, requestedArrType, StringComparison.OrdinalIgnoreCase))
                {
                    needsEnrich.Add(torrent);
                    continue;
                }

                this.RestoreCachedArtworkPaths(metadata);
                if (HasLocalFile(metadata.PosterLocalPath))
                {
                    continue;
                }

                this.AdoptSharedArtwork(metadata);
                if (HasLocalFile(metadata.PosterLocalPath))
                {
                    this.SaveMetadata(metadata);
                    shared++;
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(metadata.PosterUrl))
                {
                    needsDownload.Add((torrent, metadata));
                }
                else
                {
                    needsEnrich.Add(torrent);
                }
            }

            await Parallel.ForEachAsync(needsDownload, new ParallelOptions
            {
                MaxDegreeOfParallelism = 8,
                CancellationToken = cancellationToken,
            }, async (item, token) =>
            {
                token.ThrowIfCancellationRequested();
                await this.CacheMissingArtworkAsync(item.Metadata).ConfigureAwait(false);
                if (!HasLocalFile(item.Metadata.PosterLocalPath))
                {
                    return;
                }

                this.SaveMetadata(item.Metadata);
                this.PublishSharedArtwork(item.Metadata);
                Interlocked.Increment(ref downloaded);
            }).ConfigureAwait(false);

            var representatives = this.PickArtworkRepresentatives(needsEnrich);
            await Parallel.ForEachAsync(representatives, new ParallelOptions
            {
                MaxDegreeOfParallelism = 4,
                CancellationToken = cancellationToken,
            }, async (torrent, token) =>
            {
                token.ThrowIfCancellationRequested();
                if (!this.ShouldQueryMetadata(torrent.Id))
                {
                    return;
                }

                var current = this.repository?.GetByTorrentId(torrent.Id);
                if (current != null)
                {
                    this.RestoreCachedArtworkPaths(current);
                    if (HasLocalFile(current.PosterLocalPath))
                    {
                        return;
                    }
                }

                await this.EnrichTorrentAsync(torrent).ConfigureAwait(false);
                Interlocked.Increment(ref enriched);
            }).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref this.backfillRunning, 0);
        }

        if (shared == 0 && downloaded == 0 && enriched == 0)
        {
            this.logger.Debug("Artwork backfill found no missing posters");
            return;
        }

        this.logger.Info("Artwork backfill shared {0}, downloaded {1}, looked up {2}", shared, downloaded, enriched);
    }

    private async Task DownloadAndPublishArtworkAsync(TorrentMediaMetadata metadata)
    {
        if (metadata == null)
        {
            return;
        }

        await this.CacheMissingArtworkAsync(metadata).ConfigureAwait(false);
        if (!HasLocalFile(metadata.PosterLocalPath))
        {
            return;
        }

        this.SaveMetadata(metadata);
        this.PublishSharedArtwork(metadata);
    }

    private void SaveMetadata(TorrentMediaMetadata metadata)
    {
        if (metadata == null || metadata.TorrentId <= 0 || this.repository == null)
        {
            return;
        }

        if (metadata.Id > 0)
        {
            this.repository.Update(metadata);
        }
        else
        {
            this.repository.Insert(metadata);
        }

        this.eventAggregator?.PublishEvent(new MediaEnrichedEvent
        {
            TorrentId = metadata.TorrentId,
            Metadata = metadata,
        });
    }

    private List<Torrent> PickArtworkRepresentatives(List<Torrent> torrents)
    {
        if (torrents == null || torrents.Count == 0)
        {
            return new List<Torrent>();
        }

        return torrents
            .GroupBy(this.ArtworkGroupKey)
            .Select(group => group.First())
            .ToList();
    }

    private string ArtworkGroupKey(Torrent torrent)
    {
        var metadata = torrent == null ? null : this.repository?.GetByTorrentId(torrent.Id);
        if (metadata == null)
        {
            return "torrent:" + torrent?.Id;
        }

        if (!string.IsNullOrWhiteSpace(metadata.TvdbId))
        {
            return "tvdb:" + (metadata.ArrType?.Trim() ?? MediaTypeClassifier.Unknown) + ":" + metadata.TvdbId.Trim();
        }

        if (metadata.ArrMediaId > 0 && !string.IsNullOrWhiteSpace(metadata.ArrType))
        {
            return "arr:" + metadata.ArrType.Trim() + ":" + metadata.ArrMediaId;
        }

        if (!string.IsNullOrWhiteSpace(metadata.TmdbId) && !string.IsNullOrWhiteSpace(metadata.ArrType))
        {
            return "tmdb:" + metadata.ArrType.Trim() + ":" + metadata.TmdbId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(metadata.ImdbId))
        {
            return "imdb:" + metadata.ImdbId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(metadata.Title) && !string.IsNullOrWhiteSpace(metadata.ArrType))
        {
            return "title:" + metadata.ArrType.Trim() + ":" + metadata.Title.Trim();
        }

        return "torrent:" + torrent.Id;
    }

    private bool ShouldQueryMetadata(int torrentId)
    {
        var now = DateTime.UtcNow;
        if (this.artworkEnrichAttempts.TryGetValue(torrentId, out var last)
            && now - last < TimeSpan.FromMinutes(2))
        {
            return false;
        }

        this.artworkEnrichAttempts[torrentId] = now;
        return true;
    }

    public static string RewriteContainerCoverUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return url;
        }

        const string containerPrefix = "/config/MediaCover/";
        var index = url.IndexOf(containerPrefix, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return url;
        }

        return url.Remove(index, "/config".Length);
    }

    private void RepairMissingPoster(TorrentMediaMetadata metadata)
    {
        if (metadata == null || HasLocalFile(metadata.PosterLocalPath))
        {
            return;
        }

        var poster = metadata.PosterLocalPath;
        var backdrop = metadata.BackdropLocalPath;
        var banner = metadata.BannerLocalPath;
        this.AdoptSharedArtwork(metadata);
        if (metadata.Id <= 0)
        {
            return;
        }

        if (metadata.PosterLocalPath != poster
            || metadata.BackdropLocalPath != backdrop
            || metadata.BannerLocalPath != banner)
        {
            this.repository.Update(metadata);
        }
    }

    private bool CopyArtworkField(
        TorrentMediaMetadata source,
        TorrentMediaMetadata target,
        string artworkType,
        Func<TorrentMediaMetadata, string> getPath,
        Action<TorrentMediaMetadata, string> setPath,
        Func<TorrentMediaMetadata, string> getUrl,
        Action<TorrentMediaMetadata, string> setUrl)
    {
        if (source == null || target == null || HasLocalFile(getPath(target)))
        {
            return false;
        }

        var copied = this.CopyArtworkFile(getPath(source), target.TorrentId, artworkType);
        if (copied == null && source.TorrentId > 0)
        {
            var cached = MediaArtworkUrls.FindCachedFile(this.appFolderInfo?.AppDataFolder, source.TorrentId, artworkType);
            copied = this.CopyArtworkFile(cached, target.TorrentId, artworkType);
        }

        if (!string.IsNullOrEmpty(copied))
        {
            setPath(target, copied);
            if (string.IsNullOrWhiteSpace(getUrl(target)) && !string.IsNullOrWhiteSpace(getUrl(source)))
            {
                setUrl(target, RewriteContainerCoverUrl(getUrl(source)));
            }

            return true;
        }

        var sourceUrl = RewriteContainerCoverUrl(getUrl(source));
        if (string.IsNullOrWhiteSpace(getUrl(target)) && !string.IsNullOrWhiteSpace(sourceUrl))
        {
            setUrl(target, sourceUrl);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(getUrl(target)))
        {
            var rewritten = RewriteContainerCoverUrl(getUrl(target));
            if (!string.Equals(rewritten, getUrl(target), StringComparison.Ordinal))
            {
                setUrl(target, rewritten);
                return true;
            }
        }

        return false;
    }

    private string CopyArtworkFile(string sourcePath, int torrentId, string artworkType)
    {
        if (torrentId <= 0 || string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(artworkType))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(this.appFolderInfo?.AppDataFolder) || !File.Exists(sourcePath))
        {
            return null;
        }

        try
        {
            var extension = Path.GetExtension(sourcePath);
            if (string.IsNullOrEmpty(extension) || extension.Length > 5)
            {
                extension = ".jpg";
            }

            var destinationDir = Path.Combine(this.appFolderInfo.AppDataFolder, "MediaCache", torrentId.ToString());
            Directory.CreateDirectory(destinationDir);
            var destination = Path.Combine(destinationDir, artworkType + extension);
            var fullSource = Path.GetFullPath(sourcePath);
            var fullDestination = Path.GetFullPath(destination);
            if (string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase))
            {
                return destination;
            }

            if (!File.Exists(destination) || new FileInfo(destination).Length == 0)
            {
                File.Copy(fullSource, fullDestination, overwrite: true);
            }

            return destination;
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Failed to copy {0} artwork onto torrent {1}", artworkType, torrentId);
            return null;
        }
    }

    private static bool HasLocalFile(string path)
    {
        return !string.IsNullOrWhiteSpace(path) && File.Exists(path);
    }

    private void RestoreCachedArtworkPaths(TorrentMediaMetadata metadata)
    {
        if (metadata == null || metadata.TorrentId <= 0 || string.IsNullOrWhiteSpace(this.appFolderInfo?.AppDataFolder))
        {
            return;
        }

        var appData = this.appFolderInfo.AppDataFolder;

        // Numeric cache directories predate media-kind matching and can contain stale
        // movie or series artwork for a torrent that is now classified as a book.
        // Preserve an explicitly persisted path, but do not discover legacy files for
        // Readarr metadata when the database has no artwork path recorded.
        var allowLegacyLookup = !string.Equals(metadata.ArrType, "Readarr", StringComparison.OrdinalIgnoreCase);
        metadata.PosterLocalPath = PreferExistingArtwork(metadata.PosterLocalPath, appData, metadata.TorrentId, "poster", allowLegacyLookup);
        metadata.BackdropLocalPath = PreferExistingArtwork(metadata.BackdropLocalPath, appData, metadata.TorrentId, "backdrop", allowLegacyLookup);
        metadata.BannerLocalPath = PreferExistingArtwork(metadata.BannerLocalPath, appData, metadata.TorrentId, "banner", allowLegacyLookup);
    }

    private static string PreferExistingArtwork(string currentPath, string appDataFolder, int torrentId, string artworkType, bool allowLegacyLookup = true)
    {
        if (!string.IsNullOrEmpty(currentPath) && File.Exists(currentPath))
        {
            return currentPath;
        }

        return allowLegacyLookup
            ? MediaArtworkUrls.FindCachedFile(appDataFolder, torrentId, artworkType) ?? currentPath
            : currentPath;
    }

    public async Task<string> CacheArtworkAsync(string url, int torrentId, string type)
    {
        url = RewriteContainerCoverUrl(url);
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        try
        {
            var folderKey = torrentId > 0
                ? torrentId.ToString()
                : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16].ToLowerInvariant();
            var cacheDir = Path.Combine(this.appFolderInfo.AppDataFolder, "MediaCache", folderKey);
            Directory.CreateDirectory(cacheDir);

            if (File.Exists(url) || Path.IsPathRooted(url))
            {
                if (File.Exists(url))
                {
                    var localBytes = await File.ReadAllBytesAsync(url);
                    if (localBytes == null || localBytes.Length > 10 * 1024 * 1024 || !IsValidImage(localBytes))
                    {
                        this.logger.Warn("Local artwork file is invalid, not an image, or exceeds size limit: {0}", url);
                        return null;
                    }

                    var ext = Path.GetExtension(url);
                    if (string.IsNullOrEmpty(ext) || ext.Length > 5)
                    {
                        ext = ".jpg";
                    }

                    var localFile = Path.Combine(cacheDir, $"{type}{ext}");
                    await File.WriteAllBytesAsync(localFile, localBytes);
                    this.logger.Debug("Copied validated local {0} artwork from {1} to {2}", type, url, localFile);
                    return localFile;
                }

                this.logger.Warn("Local artwork file does not exist: {0}", url);
                return null;
            }

            // Remote URL
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                this.logger.Warn("Refusing to cache artwork from non-HTTP/HTTPS URL: {0}", url);
                return null;
            }

            var extRemote = ".jpg";
            var uriExt = Path.GetExtension(uri.AbsolutePath);
            if (!string.IsNullOrEmpty(uriExt) && uriExt.Length <= 5)
            {
                extRemote = uriExt;
            }

            var destFile = Path.Combine(cacheDir, $"{type}{extRemote}");

            Dictionary<string, string> customHeaders = null;
            var apiKey = this.GetServarrApiKey(url);
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                customHeaders = new Dictionary<string, string> { { "X-Api-Key", apiKey } };
            }

            byte[] bytes = null;
            try
            {
                bytes = await this.safeHttpClientService.DownloadBytesAsync(uri, maxSizeBytes: 10 * 1024 * 1024, customHeaders: customHeaders);
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Failed downloading artwork from {0}", url);
                return null;
            }

            if (bytes == null || !IsValidImage(bytes))
            {
                this.logger.Warn("Downloaded artwork from {0} has invalid image magic bytes or is empty. Discarding.", url);
                return null;
            }

            await File.WriteAllBytesAsync(destFile, bytes);

            this.logger.Debug("Cached {0} artwork to {1}", type, destFile);
            return destFile;
        }
        catch (Exception ex)
        {
            this.logger.Warn(ex, "Failed to cache artwork from URL/path: {0}", url);
            return null;
        }
    }

    internal static bool IsValidImage(byte[] bytes)
    {
        if (bytes == null || bytes.Length < 4)
        {
            return false;
        }

        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return true;
        }

        // PNG: 89 50 4E 47
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return true;
        }

        // WebP: RIFF ???? WEBP
        if (bytes.Length >= 12 &&
            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
        {
            return true;
        }

        // GIF: GIF87a or GIF89a
        if (bytes.Length >= 6 &&
            bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x38 &&
            (bytes[4] == 0x37 || bytes[4] == 0x39) && bytes[5] == 0x61)
        {
            return true;
        }

        return false;
    }

    internal string GetServarrApiKey(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (url.Contains("/api/v3/mediacover/", StringComparison.OrdinalIgnoreCase) ||
            url.Contains("/mediacover/", StringComparison.OrdinalIgnoreCase))
        {
            if (this.arrRepository != null)
            {
                var connections = this.arrRepository.All()?.ToList();
                if (connections != null)
                {
                    var matched = connections.FirstOrDefault(c =>
                        !string.IsNullOrWhiteSpace(c.Url) &&
                        url.StartsWith(c.Url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrWhiteSpace(c.ApiKey));

                    return matched?.ApiKey;
                }
            }
        }

        return null;
    }

    internal void ApplyServarrAuthHeaders(HttpRequestMessage request, string url)
    {
        if (request == null || string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        var apiKey = this.GetServarrApiKey(url);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
        }
    }

    private static string GuessArrType(string category, string name)
    {
        return MediaTypeClassifier.GuessArrType(category, name);
    }

    private static void ClearCrossMediaMetadata(TorrentMediaMetadata metadata, string requestedArrType)
    {
        metadata.ArrType = requestedArrType;
        metadata.ArrMediaId = 0;
        metadata.Title = string.Empty;
        metadata.Year = 0;
        metadata.Overview = null;
        metadata.PosterUrl = null;
        metadata.PosterLocalPath = null;
        metadata.BackdropUrl = null;
        metadata.BackdropLocalPath = null;
        metadata.BannerUrl = null;
        metadata.BannerLocalPath = null;
        metadata.Genres = null;
        metadata.Rating = 0;
        metadata.ImdbId = null;
        metadata.TmdbId = null;
        metadata.TvdbId = null;
        metadata.MusicBrainzId = null;
        metadata.ArtistName = null;
        metadata.AlbumTitle = null;
        metadata.Cast = null;
    }

    private static void DeleteLocalFile(string path)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            StaticLogger.Trace(ex, "Failed to delete local file '{0}'", path);
        }
    }

    public void Handle(TorrentDownloadCompletedEvent message)
    {
        if (message?.Torrent == null)
        {
            return;
        }

        Task.Run(async () =>
        {
            try
            {
                var files = this.torrentFileRepository?.GetByTorrentId(message.Torrent.Id)?.ToList()
                    ?? this.torrentFileService?.GetFiles(message.Torrent.Id)?.ToList();

                if (files != null && files.Count > 0)
                {
                    var primaryMediaFile = files
                        .Where(f => IsMediaFile(f.Path))
                        .OrderByDescending(f => f.Size)
                        .FirstOrDefault();

                    if (primaryMediaFile != null)
                    {
                        var fullPath = !string.IsNullOrWhiteSpace(message.Torrent.SavePath) && !Path.IsPathRooted(primaryMediaFile.Path)
                            ? Path.Combine(message.Torrent.SavePath, primaryMediaFile.Path)
                            : primaryMediaFile.Path;

                        if (File.Exists(fullPath))
                        {
                            await this.EnrichTorrentAsync(message.Torrent, fullPath);
                        }
                    }
                }
                else if (!string.IsNullOrWhiteSpace(message.Torrent.SavePath) && File.Exists(message.Torrent.SavePath) && IsMediaFile(message.Torrent.SavePath))
                {
                    await this.EnrichTorrentAsync(message.Torrent, message.Torrent.SavePath);
                }
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Failed to inspect completed media for torrent {0}", message.Torrent.Name);
            }
        });
    }

    public void Handle(ArchiveExtractionCompletedEvent message)
    {
        if (message?.Torrent == null || string.IsNullOrWhiteSpace(message.DestinationDirectory))
        {
            return;
        }

        Task.Run(async () =>
        {
            try
            {
                if (Directory.Exists(message.DestinationDirectory))
                {
                    var extractedFiles = Directory.GetFiles(message.DestinationDirectory, "*.*", SearchOption.AllDirectories);
                    var primaryMedia = extractedFiles
                        .Where(IsMediaFile)
                        .Select(f => new FileInfo(f))
                        .OrderByDescending(f => f.Length)
                        .FirstOrDefault();

                    if (primaryMedia != null && primaryMedia.Exists)
                    {
                        await this.EnrichTorrentAsync(message.Torrent, primaryMedia.FullName);
                    }
                }
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Failed to inspect extracted media for torrent {0}", message.Torrent.Name);
            }
        });
    }

    private void PublishMediaInspectionFailed(Torrent torrent, string filePath, string reason)
    {
        if (torrent == null || torrent.Id <= 0)
        {
            return;
        }

        var failureReason = string.IsNullOrWhiteSpace(reason) ? "Media inspection failed." : reason;
        this.eventAggregator.PublishEvent(new MediaInspectionFailedEvent(torrent, filePath, failureReason));
    }

    private static bool IsMediaFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var ext = Path.GetExtension(path);
        return !string.IsNullOrEmpty(ext) && MediaExtensions.Contains(ext);
    }

    private static void PruneCacheDirForFilePath(string mediaCacheBase, string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || string.IsNullOrWhiteSpace(mediaCacheBase))
        {
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            var fullCacheBase = Path.GetFullPath(mediaCacheBase);
            if (dir != null &&
                dir.StartsWith(fullCacheBase, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(dir, fullCacheBase, StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (Exception ex)
        {
            StaticLogger.Trace(ex, "Failed to delete parent directory for '{0}'", filePath);
        }
    }
}
