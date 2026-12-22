// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.Core.MediaEnrichment.Providers;

public class DynamicMediaMetadataProxy : IMediaMetadataService, IMediaMetadataManager, IHandle<ConfigSavedEvent>, IDisposable
{
    private readonly IEnumerable<IMediaMetadataProvider> availableProviders;
    private readonly IConfigService configService;
    private readonly IEventAggregator eventAggregator;
    private readonly Logger logger;
    private readonly SemaphoreSlim switchLock = new(1, 1);
    private IMediaMetadataProvider activeProvider;
    private bool disposed;

    public IMediaMetadataProvider ActiveProvider => Volatile.Read(ref this.activeProvider);

    public string ActiveProviderId => Volatile.Read(ref this.activeProvider)?.ProviderId ?? "ServarrSync";

    public DynamicMediaMetadataProxy(
        IEnumerable<IMediaMetadataProvider> availableProviders,
        IConfigService configService,
        IEventAggregator eventAggregator)
    {
        this.availableProviders = availableProviders ?? Enumerable.Empty<IMediaMetadataProvider>();
        this.configService = configService;
        this.eventAggregator = eventAggregator;
        this.logger = LogManager.GetCurrentClassLogger();

        var desiredProviderId = this.configService?.ActiveMediaMetadataProvider;
        this.activeProvider = this.availableProviders.FirstOrDefault(p => p.ProviderId.Equals(desiredProviderId, StringComparison.OrdinalIgnoreCase))
                            ?? this.availableProviders.FirstOrDefault(p => p.ProviderId.Equals("ServarrSync", StringComparison.OrdinalIgnoreCase))
                            ?? this.availableProviders.FirstOrDefault();

        if (this.activeProvider == null)
        {
            throw new InvalidOperationException("No media metadata providers are registered in the system container.");
        }

        this.logger.Info("DynamicMediaMetadataProxy initialized with active provider: {0} ({1})", this.activeProvider.DisplayName, this.activeProvider.ProviderId);
    }

    public IEnumerable<IMediaMetadataProvider> GetProviders()
    {
        return this.availableProviders;
    }

    public IMediaMetadataProvider GetProvider(string providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        return this.availableProviders.FirstOrDefault(p => p.ProviderId.Equals(providerId, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<MediaMetadataHealthCheckResult> ProbeProviderAsync(string providerId)
    {
        var provider = this.GetProvider(providerId);
        if (provider == null)
        {
            return new MediaMetadataHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = $"Media metadata provider '{providerId}' is not recognized or registered.",
                Warnings = { "Provider identifier not found in active provider registry." },
            };
        }

        return await provider.ProbeHealthAsync();
    }

    public async Task<MediaMetadataSwitchResult> SwitchProviderAsync(string targetProviderId)
    {
        if (string.IsNullOrWhiteSpace(targetProviderId))
        {
            return new MediaMetadataSwitchResult
            {
                Success = false,
                Error = "Target provider ID must not be empty.",
            };
        }

        var targetProvider = this.GetProvider(targetProviderId);
        if (targetProvider == null)
        {
            return new MediaMetadataSwitchResult
            {
                Success = false,
                Error = $"Target provider '{targetProviderId}' is not registered.",
            };
        }

        if (string.Equals(Volatile.Read(ref this.activeProvider).ProviderId, targetProvider.ProviderId, StringComparison.OrdinalIgnoreCase))
        {
            return new MediaMetadataSwitchResult
            {
                Success = true,
                PreviousProvider = Volatile.Read(ref this.activeProvider).ProviderId,
                ActiveProvider = targetProvider.ProviderId,
                Message = $"Media metadata provider '{targetProvider.DisplayName}' is already active.",
            };
        }

        MediaMetadataProviderSwitchedEvent switchedEvent = null;
        MediaMetadataSwitchResult result;

        await this.switchLock.WaitAsync();
        try
        {
            var health = await targetProvider.ProbeHealthAsync();
            if (!health.IsHealthy)
            {
                return new MediaMetadataSwitchResult
                {
                    Success = false,
                    PreviousProvider = Volatile.Read(ref this.activeProvider).ProviderId,
                    ActiveProvider = Volatile.Read(ref this.activeProvider).ProviderId,
                    Error = $"Cannot switch to provider '{targetProvider.DisplayName}': health check failed ({health.StatusMessage}).",
                };
            }

            var previousProvider = Volatile.Read(ref this.activeProvider);
            Volatile.Write(ref this.activeProvider, targetProvider);

            this.configService?.SaveConfigDictionary(new Dictionary<string, object>
            {
                { "ActiveMediaMetadataProvider", targetProvider.ProviderId },
            });

            this.logger.Info("Media metadata provider switched: {0} -> {1}", previousProvider.ProviderId, targetProvider.ProviderId);
            switchedEvent = new MediaMetadataProviderSwitchedEvent(previousProvider.ProviderId, targetProvider.ProviderId);

            result = new MediaMetadataSwitchResult
            {
                Success = true,
                PreviousProvider = previousProvider.ProviderId,
                ActiveProvider = targetProvider.ProviderId,
                Message = $"Successfully switched media metadata provider to {targetProvider.DisplayName}.",
            };
        }
        catch (Exception ex)
        {
            this.logger.Error(ex, "Error switching media metadata provider to {0}", targetProviderId);
            return new MediaMetadataSwitchResult
            {
                Success = false,
                PreviousProvider = Volatile.Read(ref this.activeProvider)?.ProviderId,
                ActiveProvider = Volatile.Read(ref this.activeProvider)?.ProviderId,
                Error = $"Hot-swap failed: {ex.Message}",
            };
        }
        finally
        {
            this.switchLock.Release();
        }

        if (switchedEvent != null)
        {
            this.eventAggregator?.PublishEvent(switchedEvent);
        }

        return result;
    }

    public async Task<MediaMetadata> FetchMetadataAsync(string title, string category = null, int? year = null, string infoHash = null, string mediaFilePath = null, Action<MediaMetadata> onPartial = null)
    {
        var provider = Volatile.Read(ref this.activeProvider);
        var requestedMediaType = MediaTypeClassifier.GetMediaType(MediaTypeClassifier.GuessArrType(category, title));
        var hasArrCategory = MediaTypeClassifier.HasArrCategory(category);
        if (provider != null)
        {
            MediaMetadata result = null;
            var providersToTry = hasArrCategory
                ? new[] { provider }.Concat(this.availableProviders.Where(p => p != provider))
                : this.availableProviders.Where(p => string.Equals(p.ProviderId, "LocalNFO", StringComparison.OrdinalIgnoreCase));

            foreach (var candidateProvider in providersToTry)
            {
                try
                {
                    var candidateResult = await candidateProvider.FetchMetadataAsync(title, category, year, infoHash, mediaFilePath);
                    if (!IsCompatibleMediaType(candidateResult, requestedMediaType))
                    {
                        this.logger.Debug("Ignoring incompatible metadata from provider {0} for {1}: requested {2}, received {3}", candidateProvider.ProviderId, title, requestedMediaType, candidateResult?.MediaType);
                        continue;
                    }

                    this.NotifyArtwork(candidateResult, onPartial);
                    if (candidateResult != null &&
                        !string.IsNullOrEmpty(candidateResult.PosterUrl) &&
                        !string.IsNullOrEmpty(candidateResult.Overview))
                    {
                        return candidateResult;
                    }

                    if (result == null || IsEmptyPlaceholder(result))
                    {
                        result = candidateResult;
                    }
                    else if (candidateResult != null && HasEnrichedMetadata(candidateResult))
                    {
                        MergeMetadata(result, candidateResult);
                    }
                }
                catch (Exception ex)
                {
                    this.logger.Debug(ex, "Metadata provider {0} failed for {1}", candidateProvider.ProviderId, title);
                }
            }

            if (result != null)
            {
                return result;
            }
        }

        return null;
    }

    private void NotifyArtwork(MediaMetadata metadata, Action<MediaMetadata> onPartial)
    {
        if (onPartial == null || string.IsNullOrEmpty(metadata?.PosterUrl))
        {
            return;
        }

        try
        {
            onPartial(metadata);
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Artwork callback failed");
        }
    }

    internal static bool HasEnrichedMetadata(MediaMetadata m)
    {
        if (m == null)
        {
            return false;
        }

        return !string.IsNullOrEmpty(m.PosterUrl) ||
                !string.IsNullOrEmpty(m.BackdropUrl) ||
                !string.IsNullOrEmpty(m.BannerUrl) ||
                !string.IsNullOrEmpty(m.Overview) ||
                m.Rating > 0 ||
                !string.IsNullOrEmpty(m.Genres) ||
                !string.IsNullOrEmpty(m.ImdbId) ||
                !string.IsNullOrEmpty(m.TmdbId) ||
                !string.IsNullOrEmpty(m.TvdbId) ||
                !string.IsNullOrEmpty(m.MusicBrainzId) ||
                m.ArrMediaId > 0 ||
                (m.Cast != null && m.Cast.Count > 0);
    }

    internal static bool IsEmptyPlaceholder(MediaMetadata m)
    {
        return m == null || !HasEnrichedMetadata(m);
    }

    private static bool IsCompatibleMediaType(MediaMetadata metadata, string requestedMediaType)
    {
        return metadata == null ||
            string.Equals(requestedMediaType, MediaTypeClassifier.Unknown, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(metadata.MediaType) ||
            string.Equals(metadata.MediaType, requestedMediaType, StringComparison.OrdinalIgnoreCase);
    }

    private static void MergeMetadata(MediaMetadata result, MediaMetadata source)
    {
        result.PosterUrl ??= source.PosterUrl;
        result.BackdropUrl ??= source.BackdropUrl;
        result.BannerUrl ??= source.BannerUrl;
        result.Overview = string.IsNullOrEmpty(result.Overview) ? source.Overview : result.Overview;
        result.Rating = result.Rating > 0 ? result.Rating : source.Rating;
        result.Genres = string.IsNullOrEmpty(result.Genres) ? source.Genres : result.Genres;
        result.ImdbId ??= source.ImdbId;
        result.TmdbId ??= source.TmdbId;
        result.TvdbId ??= source.TvdbId;
        result.MusicBrainzId ??= source.MusicBrainzId;
        result.ArtistName ??= source.ArtistName;
        result.AlbumTitle ??= source.AlbumTitle;
        if (result.ArrMediaId <= 0 && source.ArrMediaId > 0)
        {
            result.ArrMediaId = source.ArrMediaId;
        }

        if ((result.Cast == null || result.Cast.Count == 0) && source.Cast != null && source.Cast.Count > 0)
        {
            result.Cast = source.Cast;
        }
    }

    public void Handle(ConfigSavedEvent message)
    {
        var desiredProviderId = this.configService?.ActiveMediaMetadataProvider;
        if (!string.IsNullOrWhiteSpace(desiredProviderId) &&
            !string.Equals(this.ActiveProviderId, desiredProviderId, StringComparison.OrdinalIgnoreCase))
        {
            Task.Run(async () =>
            {
                try
                {
                    await this.SwitchProviderAsync(desiredProviderId);
                }
                catch (Exception ex)
                {
                    this.logger.Error(ex, "Failed to switch active media metadata provider on ConfigSavedEvent to {0}", desiredProviderId);
                }
            });
        }
    }

    public void Dispose()
    {
        if (!this.disposed)
        {
            this.disposed = true;
            this.switchLock.Dispose();
        }
    }
}
