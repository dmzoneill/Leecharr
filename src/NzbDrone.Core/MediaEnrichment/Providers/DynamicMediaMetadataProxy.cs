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
        if (provider != null)
        {
            MediaMetadata result = null;
            try
            {
                result = await provider.FetchMetadataAsync(title, category, year, infoHash, mediaFilePath);
                this.NotifyArtwork(result, onPartial);
                if (result != null &&
                    !string.IsNullOrEmpty(result.PosterUrl) &&
                    !string.IsNullOrEmpty(result.Overview))
                {
                    return result;
                }
            }
            catch (Exception ex)
            {
                this.logger.Warn(ex, "Active metadata provider {0} failed for {1}", provider.ProviderId, title);
            }

            foreach (var fallback in this.availableProviders.Where(p => p != provider))
            {
                try
                {
                    var fallbackResult = await fallback.FetchMetadataAsync(title, category, year, infoHash, mediaFilePath);
                    if (HasEnrichedMetadata(fallbackResult))
                    {
                        if (result == null || IsEmptyPlaceholder(result))
                        {
                            if (result != null)
                            {
                                if (string.IsNullOrEmpty(fallbackResult.Title) && !string.IsNullOrEmpty(result.Title))
                                {
                                    fallbackResult.Title = result.Title;
                                }

                                if (fallbackResult.Year <= 0 && result.Year > 0)
                                {
                                    fallbackResult.Year = result.Year;
                                }

                                if (string.IsNullOrEmpty(fallbackResult.MediaType) && !string.IsNullOrEmpty(result.MediaType))
                                {
                                    fallbackResult.MediaType = result.MediaType;
                                }
                            }

                            result = fallbackResult;
                        }
                        else
                        {
                            result.PosterUrl ??= fallbackResult.PosterUrl;
                            result.BackdropUrl ??= fallbackResult.BackdropUrl;
                            result.BannerUrl ??= fallbackResult.BannerUrl;
                            if (string.IsNullOrEmpty(result.Overview))
                            {
                                result.Overview = fallbackResult.Overview;
                            }

                            if (result.Rating <= 0)
                            {
                                result.Rating = fallbackResult.Rating;
                            }

                            if (string.IsNullOrEmpty(result.Genres))
                            {
                                result.Genres = fallbackResult.Genres;
                            }

                            result.ImdbId ??= fallbackResult.ImdbId;
                            result.TmdbId ??= fallbackResult.TmdbId;
                            result.TvdbId ??= fallbackResult.TvdbId;
                            result.MusicBrainzId ??= fallbackResult.MusicBrainzId;
                            result.ArtistName ??= fallbackResult.ArtistName;
                            result.AlbumTitle ??= fallbackResult.AlbumTitle;
                            if (result.ArrMediaId <= 0 && fallbackResult.ArrMediaId > 0)
                            {
                                result.ArrMediaId = fallbackResult.ArrMediaId;
                            }

                            if ((result.Cast == null || result.Cast.Count == 0) && fallbackResult.Cast != null && fallbackResult.Cast.Count > 0)
                            {
                                result.Cast = fallbackResult.Cast;
                            }
                        }

                        this.NotifyArtwork(result, onPartial);
                        if (!string.IsNullOrEmpty(result.PosterUrl) && !string.IsNullOrEmpty(result.Overview))
                        {
                            return result;
                        }
                    }
                }
                catch (Exception ex)
                {
                    this.logger.Debug(ex, "Fallback provider {0} failed for {1}", fallback.ProviderId, title);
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
