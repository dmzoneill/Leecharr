// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.ArrIntegration;

namespace NzbDrone.Core.MediaEnrichment.Providers;

public class ServarrSyncMetadataProvider : IMediaMetadataProvider
{
    private readonly IArrConnectionRepository arrRepository;
    private readonly HttpClient httpClient;
    private readonly Logger logger = LogManager.GetCurrentClassLogger();

    public string ProviderId => "ServarrSync";

    public string DisplayName => "Servarr Library Sync (Sonarr / Radarr / Lidarr)";

    public string Version => "1.0.0";

    public string Description => "Correlates downloads and metadata directly from linked Sonarr, Radarr, and Lidarr instances via REST APIs.";

    public bool IsAvailable => true;

    public MediaMetadataCapabilities Capabilities => new()
    {
        SupportsMovies = true,
        SupportsTvSeries = true,
        SupportsMusic = true,
        SupportsBooks = true,
        SupportsPosters = true,
        SupportsFanart = true,
        SupportsCast = true,
        SupportsSeasonBanners = true,
        SupportsNfoParsing = false,
    };

    public ServarrSyncMetadataProvider(IArrConnectionRepository arrRepository = null, HttpClient httpClient = null)
    {
        this.arrRepository = arrRepository;
        this.httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task<MediaMetadataHealthCheckResult> ProbeHealthAsync()
    {
        var enabled = this.arrRepository?.GetEnabled()?.ToList() ?? new List<ArrConnectionDefinition>();
        if (enabled.Count == 0)
        {
            return new MediaMetadataHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = "No enabled Sonarr, Radarr, or Lidarr connections are configured for Servarr metadata sync.",
            };
        }

        var reachable = 0;
        var warnings = new List<string>();

        foreach (var conn in enabled)
        {
            if (await this.ProbeArrConnectionAsync(conn))
            {
                reachable++;
            }
            else
            {
                warnings.Add($"{conn.Name ?? conn.ArrType} ({conn.Url}) is not reachable.");
            }
        }

        if (reachable == 0)
        {
            return new MediaMetadataHealthCheckResult
            {
                IsHealthy = false,
                StatusMessage = "No enabled Arr instances responded to a system status probe.",
                Warnings = warnings,
            };
        }

        var result = new MediaMetadataHealthCheckResult
        {
            IsHealthy = true,
            StatusMessage = $"Servarr metadata provider ready ({reachable}/{enabled.Count} enabled Arr instances reachable).",
        };

        if (warnings.Count > 0)
        {
            result.Warnings = warnings;
        }

        return result;
    }

    private async Task<bool> ProbeArrConnectionAsync(ArrConnectionDefinition conn)
    {
        if (string.IsNullOrWhiteSpace(conn?.Url))
        {
            return false;
        }

        var baseUrl = conn.Url.TrimEnd('/');
        var endpoints = string.Equals(conn.ArrType, "Lidarr", StringComparison.OrdinalIgnoreCase)
            ? new[] { "api/v1/system/status", "api/v3/system/status" }
            : new[] { "api/v3/system/status", "api/v1/system/status" };

        foreach (var endpoint in endpoints)
        {
            try
            {
                var uri = new Uri(new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/"), endpoint);
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                if (!string.IsNullOrWhiteSpace(conn.ApiKey))
                {
                    req.Headers.Add("X-Api-Key", conn.ApiKey);
                }

                using var response = await this.httpClient.SendAsync(req);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                this.logger.Debug(ex, "Servarr metadata health probe failed for {0}", conn.Name);
            }
        }

        return false;
    }

    public async Task<MediaMetadata> FetchMetadataAsync(string title, string category = null, int? year = null, string infoHash = null, string mediaFilePath = null)
    {
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(infoHash))
        {
            return null;
        }

        var cleanTitle = CleanTitle(title);
        var preferredType = MediaTypeClassifier.GuessArrType(category, title);

        if (!MediaTypeClassifier.HasArrCategory(category))
        {
            return new MediaMetadata
            {
                Title = !string.IsNullOrWhiteSpace(cleanTitle) ? cleanTitle : title,
                Year = year ?? 0,
                MediaType = MediaTypeClassifier.GetMediaType(preferredType),
                Overview = string.Empty,
                Rating = 0.0,
            };
        }

        var connections = this.arrRepository?.GetEnabled().ToList() ?? new List<ArrConnectionDefinition>();

        // Sort to check preferred Arr type first
        var sortedConns = connections
            .Where(c => MediaTypeClassifier.IsCompatible(preferredType, c.ArrType))
            .OrderByDescending(c => string.Equals(c.ArrType, preferredType, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var conn in sortedConns)
        {
            try
            {
                // 1. Try exact 1:1 queue or history correlation first
                var correlated = await this.CorrelateFromQueueOrHistoryAsync(conn, infoHash, title, cleanTitle);
                if (correlated != null)
                {
                    return correlated;
                }

                // 2. Fallback to /lookup or /search term query
                if (!string.IsNullOrWhiteSpace(cleanTitle))
                {
                    var releaseYear = ExtractYear(title);
                    var result = await this.LookupFromArrAsync(conn, cleanTitle, releaseYear);
                    if (result != null)
                    {
                        return result;
                    }
                }
            }
            catch (Exception ex)
            {
                this.logger.Debug(ex, "Failed lookup on Arr instance {0}", conn.Name);
            }
        }

        // Fallback placeholder if no linked Arr has the item yet
        return new MediaMetadata
        {
            Title = !string.IsNullOrWhiteSpace(cleanTitle) ? cleanTitle : title,
            Year = year ?? 0,
            MediaType = MediaTypeClassifier.GetMediaType(preferredType),
            Overview = string.Empty,
            Rating = 0.0,
        };
    }

    private async Task<MediaMetadata> CorrelateFromQueueOrHistoryAsync(
        ArrConnectionDefinition conn,
        string infoHash,
        string rawTitle,
        string cleanTitle)
    {
        if (string.IsNullOrWhiteSpace(conn.Url))
        {
            return null;
        }

        var baseUrl = conn.Url.TrimEnd('/');
        var isMusic = string.Equals(conn.ArrType, "Lidarr", StringComparison.OrdinalIgnoreCase);
        var isReadarr = string.Equals(conn.ArrType, "Readarr", StringComparison.OrdinalIgnoreCase);

        // 1. Query /queue (match history page size; include unlinked grabs so downloadId/hash rows are visible)
        var queueEndpoint = BuildQueueEndpoint(baseUrl, conn);
        var queueMatch = await this.QueryAndMatchEndpointAsync(conn, queueEndpoint, infoHash, rawTitle, cleanTitle);
        if (queueMatch != null)
        {
            return queueMatch;
        }

        // 2. Query /history
        var historyEndpoint = isMusic || isReadarr ? $"{baseUrl}/api/v1/history?page=1&pageSize=100" : $"{baseUrl}/api/v3/history?page=1&pageSize=100";
        var historyMatch = await this.QueryAndMatchEndpointAsync(conn, historyEndpoint, infoHash, rawTitle, cleanTitle);
        if (historyMatch != null)
        {
            return historyMatch;
        }

        return null;
    }

    private static string BuildQueueEndpoint(string baseUrl, ArrConnectionDefinition conn)
    {
        var isMusic = string.Equals(conn.ArrType, "Lidarr", StringComparison.OrdinalIgnoreCase);
        var isReadarr = string.Equals(conn.ArrType, "Readarr", StringComparison.OrdinalIgnoreCase);
        var isMovie = string.Equals(conn.ArrType, "Radarr", StringComparison.OrdinalIgnoreCase);
        var path = isMusic || isReadarr ? "api/v1/queue" : "api/v3/queue";
        var query = "page=1&pageSize=100";
        if (isMovie)
        {
            query += "&includeUnknownMovieItems=true";
        }
        else if (isReadarr)
        {
            query += "&includeUnknownBookItems=true";
        }
        else if (!isMusic)
        {
            query += "&includeUnknownSeriesItems=true";
        }

        return $"{baseUrl}/{path}?{query}";
    }

    private async Task<MediaMetadata> QueryAndMatchEndpointAsync(
        ArrConnectionDefinition conn,
        string endpoint,
        string infoHash,
        string rawTitle,
        string cleanTitle)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (!string.IsNullOrWhiteSpace(conn.ApiKey))
            {
                req.Headers.Add("X-Api-Key", conn.ApiKey);
            }

            using var resp = await this.httpClient.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);

            IEnumerable<JsonElement> records = null;
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                records = doc.RootElement.EnumerateArray();
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("records", out var recProp) &&
                recProp.ValueKind == JsonValueKind.Array)
            {
                records = recProp.EnumerateArray();
            }

            if (records == null)
            {
                return null;
            }

            // Hash identity wins over an earlier cleaned-title row. A remake or same-name
            // series can share a cleaned title and must not hide the record that carries infoHash.
            var titleMatches = new List<JsonElement>();
            foreach (var record in records)
            {
                var match = ClassifyRecordMatch(record, infoHash, rawTitle, cleanTitle);
                if (match.IsHash)
                {
                    var meta = await this.ExtractMetadataFromRecordAsync(conn, record);
                    if (meta != null)
                    {
                        return meta;
                    }
                }
                else if (match.IsTitle)
                {
                    titleMatches.Add(record);
                }
            }

            foreach (var record in titleMatches)
            {
                var meta = await this.ExtractMetadataFromRecordAsync(conn, record);
                if (meta != null)
                {
                    return meta;
                }
            }
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Failed querying Servarr endpoint {0}", endpoint);
        }

        return null;
    }

    private readonly record struct RecordMatch
    {
        public RecordMatch(bool isHash, bool isTitle)
        {
            this.IsHash = isHash;
            this.IsTitle = isTitle;
        }

        public bool IsHash { get; }

        public bool IsTitle { get; }
    }

    private static RecordMatch ClassifyRecordMatch(JsonElement record, string infoHash, string rawTitle, string cleanTitle)
    {
        if (record.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        var hashMatched = false;
        if (!string.IsNullOrWhiteSpace(infoHash))
        {
            if (record.TryGetProperty("downloadId", out var hashDownloadId) &&
                hashDownloadId.ValueKind == JsonValueKind.String &&
                string.Equals(hashDownloadId.GetString(), infoHash, StringComparison.OrdinalIgnoreCase))
            {
                hashMatched = true;
            }

            if (!hashMatched &&
                record.TryGetProperty("data", out var dataElem) &&
                dataElem.ValueKind == JsonValueKind.Object)
            {
                if (dataElem.TryGetProperty("downloadId", out var dataDownloadId) &&
                    dataDownloadId.ValueKind == JsonValueKind.String &&
                    string.Equals(dataDownloadId.GetString(), infoHash, StringComparison.OrdinalIgnoreCase))
                {
                    hashMatched = true;
                }

                if (!hashMatched &&
                    dataElem.TryGetProperty("guid", out var guid) &&
                    guid.ValueKind == JsonValueKind.String &&
                    guid.GetString() != null &&
                    guid.GetString().Contains(infoHash, StringComparison.OrdinalIgnoreCase))
                {
                    hashMatched = true;
                }
            }
        }

        var titleMatched = false;
        if (!string.IsNullOrWhiteSpace(rawTitle) &&
            record.TryGetProperty("downloadId", out var rawDownloadId) &&
            rawDownloadId.ValueKind == JsonValueKind.String &&
            string.Equals(rawDownloadId.GetString(), rawTitle, StringComparison.OrdinalIgnoreCase))
        {
            titleMatched = true;
        }

        var recordTitle = record.TryGetProperty("title", out var titleElem) && titleElem.ValueKind == JsonValueKind.String ? titleElem.GetString() : null;
        var recordSourceTitle = record.TryGetProperty("sourceTitle", out var sourceTitleElem) && sourceTitleElem.ValueKind == JsonValueKind.String ? sourceTitleElem.GetString() : null;
        var rejectCleanTitle = HasConflictingDownloadId(record, infoHash);

        foreach (var candidate in new[] { recordTitle, recordSourceTitle })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(rawTitle) && string.Equals(candidate, rawTitle, StringComparison.OrdinalIgnoreCase))
            {
                titleMatched = true;
            }

            if (!rejectCleanTitle &&
                !string.IsNullOrWhiteSpace(cleanTitle) &&
                string.Equals(CleanTitle(candidate), cleanTitle, StringComparison.OrdinalIgnoreCase))
            {
                titleMatched = true;
            }

            if (!string.IsNullOrWhiteSpace(infoHash) && candidate.Contains(infoHash, StringComparison.OrdinalIgnoreCase))
            {
                hashMatched = true;
            }
        }

        return new RecordMatch(hashMatched, titleMatched);
    }

    private static bool HasConflictingDownloadId(JsonElement record, string infoHash)
    {
        if (string.IsNullOrWhiteSpace(infoHash))
        {
            return false;
        }

        if (record.TryGetProperty("downloadId", out var downloadId) &&
            downloadId.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(downloadId.GetString()) &&
            !string.Equals(downloadId.GetString(), infoHash, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (record.TryGetProperty("data", out var dataElem) &&
            dataElem.ValueKind == JsonValueKind.Object &&
            dataElem.TryGetProperty("downloadId", out var nestedDownloadId) &&
            nestedDownloadId.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(nestedDownloadId.GetString()) &&
            !string.Equals(nestedDownloadId.GetString(), infoHash, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private async Task<MediaMetadata> ExtractMetadataFromRecordAsync(ArrConnectionDefinition conn, JsonElement record)
    {
        var baseUrl = conn.Url.TrimEnd('/');
        var isMovie = string.Equals(conn.ArrType, "Radarr", StringComparison.OrdinalIgnoreCase);
        var isMusic = string.Equals(conn.ArrType, "Lidarr", StringComparison.OrdinalIgnoreCase);
        var isReadarr = string.Equals(conn.ArrType, "Readarr", StringComparison.OrdinalIgnoreCase);

        if (isMovie)
        {
            if (record.TryGetProperty("movie", out var movie) && movie.ValueKind == JsonValueKind.Object)
            {
                return ParseMovieMetadata(conn, movie);
            }

            if (record.TryGetProperty("movieId", out var mId) && mId.ValueKind == JsonValueKind.Number && mId.TryGetInt32(out var movieId) && movieId > 0)
            {
                return await this.FetchEntityByIdAsync(conn, $"{baseUrl}/api/v3/movie/{movieId}", el => ParseMovieMetadata(conn, el));
            }
        }
        else if (isMusic)
        {
            record.TryGetProperty("artist", out var artist);
            record.TryGetProperty("album", out var album);

            if (artist.ValueKind == JsonValueKind.Object || album.ValueKind == JsonValueKind.Object)
            {
                return ParseLidarrMetadata(conn, artist, album);
            }

            if (record.TryGetProperty("artistId", out var aId) && aId.ValueKind == JsonValueKind.Number && aId.TryGetInt32(out var artistId) && artistId > 0)
            {
                return await this.FetchEntityByIdAsync(conn, $"{baseUrl}/api/v1/artist/{artistId}", el => ParseLidarrMetadata(conn, el, default));
            }

            if (record.TryGetProperty("albumId", out var albId) && albId.ValueKind == JsonValueKind.Number && albId.TryGetInt32(out var albumId) && albumId > 0)
            {
                return await this.FetchEntityByIdAsync(conn, $"{baseUrl}/api/v1/album/{albumId}", el => ParseLidarrMetadata(conn, default, el));
            }
        }
        else if (isReadarr)
        {
            if (record.TryGetProperty("book", out var book) && book.ValueKind == JsonValueKind.Object)
            {
                return ParseBookMetadata(conn, book);
            }

            if (record.TryGetProperty("bookId", out var bId) && bId.ValueKind == JsonValueKind.Number && bId.TryGetInt32(out var bookId) && bookId > 0)
            {
                return await this.FetchEntityByIdAsync(conn, $"{baseUrl}/api/v1/book/{bookId}", el => ParseBookMetadata(conn, el));
            }
        }
        else
        {
            if (record.TryGetProperty("series", out var series) && series.ValueKind == JsonValueKind.Object)
            {
                return ParseSeriesMetadata(conn, series);
            }

            if (record.TryGetProperty("seriesId", out var sId) && sId.ValueKind == JsonValueKind.Number && sId.TryGetInt32(out var seriesId) && seriesId > 0)
            {
                return await this.FetchEntityByIdAsync(conn, $"{baseUrl}/api/v3/series/{seriesId}", el => ParseSeriesMetadata(conn, el));
            }
        }

        return null;
    }

    private async Task<MediaMetadata> FetchEntityByIdAsync(ArrConnectionDefinition conn, string endpoint, Func<JsonElement, MediaMetadata> parser)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (!string.IsNullOrWhiteSpace(conn.ApiKey))
            {
                req.Headers.Add("X-Api-Key", conn.ApiKey);
            }

            using var resp = await this.httpClient.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return parser(doc.RootElement);
                }
            }
        }
        catch (Exception ex)
        {
            this.logger.Debug(ex, "Failed fetching entity by id from {0}", endpoint);
        }

        return null;
    }

    private static MediaMetadata ParseSeriesMetadata(ArrConnectionDefinition conn, JsonElement series)
    {
        var baseUrl = conn.Url.TrimEnd('/');
        var meta = new MediaMetadata
        {
            Title = series.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : string.Empty,
            Year = series.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var itemYr) ? itemYr : 0,
            Overview = series.TryGetProperty("overview", out var ov) && ov.ValueKind == JsonValueKind.String ? ov.GetString() : string.Empty,
            MediaType = "TV",
        };

        if (series.TryGetProperty("id", out var idElem) && idElem.ValueKind == JsonValueKind.Number && idElem.TryGetInt32(out var idVal) && idVal > 0)
        {
            meta.ArrMediaId = idVal;
        }

        if (series.TryGetProperty("ratings", out var ratings) &&
            ServarrRatingsJsonParser.TryGetRating(ratings, out var seriesRating))
        {
            meta.Rating = seriesRating;
        }

        if (series.TryGetProperty("imdbId", out var imdb) && imdb.ValueKind == JsonValueKind.String)
        {
            meta.ImdbId = imdb.GetString();
        }

        if (series.TryGetProperty("tvdbId", out var tvdb) && tvdb.ValueKind == JsonValueKind.Number && tvdb.TryGetInt32(out var tvdbInt))
        {
            meta.TvdbId = tvdbInt.ToString();
        }

        if (series.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array)
        {
            meta.Genres = string.Join(", ", g.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        }

        if (series.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
        {
            PopulateImages(conn, baseUrl, images, meta);
        }

        meta.Cast = ExtractCast(series);

        return meta;
    }

    private static MediaMetadata ParseMovieMetadata(ArrConnectionDefinition conn, JsonElement movie)
    {
        var baseUrl = conn.Url.TrimEnd('/');
        var meta = new MediaMetadata
        {
            Title = movie.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : string.Empty,
            Year = movie.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var itemYr) ? itemYr : 0,
            Overview = movie.TryGetProperty("overview", out var ov) && ov.ValueKind == JsonValueKind.String ? ov.GetString() : string.Empty,
            MediaType = "Movie",
        };

        if (movie.TryGetProperty("id", out var idElem) && idElem.ValueKind == JsonValueKind.Number && idElem.TryGetInt32(out var idVal) && idVal > 0)
        {
            meta.ArrMediaId = idVal;
        }

        if (movie.TryGetProperty("ratings", out var ratings) &&
            ServarrRatingsJsonParser.TryGetRating(ratings, out var movieRating))
        {
            meta.Rating = movieRating;
        }

        if (movie.TryGetProperty("imdbId", out var imdb) && imdb.ValueKind == JsonValueKind.String)
        {
            meta.ImdbId = imdb.GetString();
        }

        if (movie.TryGetProperty("tmdbId", out var tmdb) && tmdb.ValueKind == JsonValueKind.Number && tmdb.TryGetInt32(out var tmdbInt))
        {
            meta.TmdbId = tmdbInt.ToString();
        }

        if (movie.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array)
        {
            meta.Genres = string.Join(", ", g.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        }

        if (movie.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
        {
            PopulateImages(conn, baseUrl, images, meta);
        }

        meta.Cast = ExtractCast(movie);

        return meta;
    }

    private static MediaMetadata ParseLidarrMetadata(ArrConnectionDefinition conn, JsonElement artist, JsonElement album)
    {
        var baseUrl = conn.Url.TrimEnd('/');
        var meta = new MediaMetadata
        {
            MediaType = "Music",
        };

        var artistName = string.Empty;
        if (artist.ValueKind == JsonValueKind.Object)
        {
            if (artist.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String)
            {
                artistName = an.GetString();
            }
            else if (artist.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
            {
                artistName = n.GetString();
            }

            if (artist.TryGetProperty("foreignArtistId", out var faid) && faid.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(faid.GetString()))
            {
                meta.MusicBrainzId = faid.GetString();
            }
            else if (artist.TryGetProperty("musicBrainzId", out var mbid) && mbid.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(mbid.GetString()))
            {
                meta.MusicBrainzId = mbid.GetString();
            }
            else if (artist.TryGetProperty("mbId", out var mb) && mb.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(mb.GetString()))
            {
                meta.MusicBrainzId = mb.GetString();
            }

            if (artist.TryGetProperty("id", out var aidElem) && aidElem.ValueKind == JsonValueKind.Number && aidElem.TryGetInt32(out var aidVal) && aidVal > 0)
            {
                meta.ArrMediaId = aidVal;
            }

            if (artist.TryGetProperty("overview", out var aov) && aov.ValueKind == JsonValueKind.String)
            {
                meta.Overview = aov.GetString();
            }

            if (artist.TryGetProperty("genres", out var ag) && ag.ValueKind == JsonValueKind.Array)
            {
                meta.Genres = string.Join(", ", ag.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
            }

            if (artist.TryGetProperty("ratings", out var aratings) &&
                ServarrRatingsJsonParser.TryGetRating(aratings, out var artistRating))
            {
                meta.Rating = artistRating;
            }

            if (artist.TryGetProperty("images", out var aImages) && aImages.ValueKind == JsonValueKind.Array)
            {
                PopulateImages(conn, baseUrl, aImages, meta);
            }
        }

        var albumTitle = string.Empty;
        if (album.ValueKind == JsonValueKind.Object)
        {
            if (album.TryGetProperty("title", out var at) && at.ValueKind == JsonValueKind.String)
            {
                albumTitle = at.GetString();
            }

            if (string.IsNullOrEmpty(meta.MusicBrainzId))
            {
                if (album.TryGetProperty("foreignAlbumId", out var faId) && faId.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(faId.GetString()))
                {
                    meta.MusicBrainzId = faId.GetString();
                }
                else if (album.TryGetProperty("musicBrainzId", out var ambid) && ambid.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ambid.GetString()))
                {
                    meta.MusicBrainzId = ambid.GetString();
                }
            }

            if (meta.ArrMediaId <= 0 && album.TryGetProperty("id", out var albidElem) && albidElem.ValueKind == JsonValueKind.Number && albidElem.TryGetInt32(out var albidVal) && albidVal > 0)
            {
                meta.ArrMediaId = albidVal;
            }

            if (album.TryGetProperty("releaseDate", out var rd) && rd.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(rd.GetString()))
            {
                var match = Regex.Match(rd.GetString(), @"^(19\d\d|20\d\d)", RegexOptions.None, TimeSpan.FromSeconds(2));
                if (match.Success && int.TryParse(match.Value, out var y))
                {
                    meta.Year = y;
                }
            }

            if (album.TryGetProperty("overview", out var aov) && aov.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(aov.GetString()))
            {
                meta.Overview = aov.GetString();
            }

            if (album.TryGetProperty("ratings", out var albratings) &&
                ServarrRatingsJsonParser.TryGetRating(albratings, out var albumRating))
            {
                meta.Rating = albumRating;
            }

            if (album.TryGetProperty("images", out var albImages) && albImages.ValueKind == JsonValueKind.Array)
            {
                PopulateImages(conn, baseUrl, albImages, meta);
            }

            if (string.IsNullOrEmpty(artistName) && album.TryGetProperty("artist", out var albArtist) && albArtist.ValueKind == JsonValueKind.Object)
            {
                if (albArtist.TryGetProperty("artistName", out var an) && an.ValueKind == JsonValueKind.String)
                {
                    artistName = an.GetString();
                }
            }
        }

        meta.ArtistName = artistName;
        meta.AlbumTitle = albumTitle;
        meta.Title = !string.IsNullOrWhiteSpace(albumTitle)
            ? (!string.IsNullOrWhiteSpace(artistName) ? $"{artistName} - {albumTitle}" : albumTitle)
            : artistName;

        return meta;
    }

    private static MediaMetadata ParseBookMetadata(ArrConnectionDefinition conn, JsonElement book)
    {
        var baseUrl = conn.Url.TrimEnd('/');
        var meta = new MediaMetadata
        {
            Title = GetString(book, "title"),
            Overview = GetString(book, "overview"),
            MediaType = MediaTypeClassifier.Book,
        };

        if (book.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var idValue))
        {
            meta.ArrMediaId = idValue;
        }

        if (book.TryGetProperty("year", out var year) && year.ValueKind == JsonValueKind.Number && year.TryGetInt32(out var yearValue))
        {
            meta.Year = yearValue;
        }
        else if (book.TryGetProperty("releaseDate", out var releaseDate) && releaseDate.ValueKind == JsonValueKind.String)
        {
            meta.Year = ExtractYear(releaseDate.GetString());
        }

        meta.ImdbId = GetString(book, "imdbId");
        meta.TvdbId = GetString(book, "tvdbId");
        meta.TmdbId = GetString(book, "tmdbId");

        var author = book.TryGetProperty("author", out var authorElement) && authorElement.ValueKind == JsonValueKind.Object
            ? authorElement
            : default;
        var authorName = GetString(author, "authorName");
        if (string.IsNullOrWhiteSpace(authorName))
        {
            authorName = GetString(author, "name");
        }

        if (!string.IsNullOrWhiteSpace(authorName))
        {
            meta.ArtistName = authorName;
            meta.ExtraData["author"] = authorName;
        }

        foreach (var property in new[] { "isbn", "isbn13", "isbn10", "foreignBookId" })
        {
            var value = GetString(book, property);
            if (!string.IsNullOrWhiteSpace(value))
            {
                meta.ExtraData[property] = value;
            }
        }

        if (book.TryGetProperty("genres", out var genres) && genres.ValueKind == JsonValueKind.Array)
        {
            meta.Genres = string.Join(", ", genres.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        }

        if (book.TryGetProperty("ratings", out var ratings) && ServarrRatingsJsonParser.TryGetRating(ratings, out var rating))
        {
            meta.Rating = rating;
        }

        if (book.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
        {
            PopulateImages(conn, baseUrl, images, meta);
        }

        return meta;
    }

    private static string GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(property, out var value) &&
            value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private async Task<MediaMetadata> LookupFromArrAsync(ArrConnectionDefinition conn, string title, int year = 0)
    {
        if (string.IsNullOrWhiteSpace(conn.Url))
        {
            return null;
        }

        var baseUrl = conn.Url.TrimEnd('/');
        var isMovie = string.Equals(conn.ArrType, "Radarr", StringComparison.OrdinalIgnoreCase);
        var isMusic = string.Equals(conn.ArrType, "Lidarr", StringComparison.OrdinalIgnoreCase);
        var isReadarr = string.Equals(conn.ArrType, "Readarr", StringComparison.OrdinalIgnoreCase);

        var endpoint = isMovie ? $"{baseUrl}/api/v3/movie/lookup?term={Uri.EscapeDataString(title)}" :
            isMusic ? $"{baseUrl}/api/v1/search?term={Uri.EscapeDataString(title)}" :
            isReadarr ? $"{baseUrl}/api/v1/book/lookup?term={Uri.EscapeDataString(title)}" :
            $"{baseUrl}/api/v3/series/lookup?term={Uri.EscapeDataString(title)}";

        using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
        if (!string.IsNullOrWhiteSpace(conn.ApiKey))
        {
            req.Headers.Add("X-Api-Key", conn.ApiKey);
        }

        using var resp = await this.httpClient.SendAsync(req);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        JsonElement chosen = default;
        var bestScore = 0;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var itemTitle = item.TryGetProperty("title", out var tProp) && tProp.ValueKind == JsonValueKind.String
                ? tProp.GetString()
                : string.Empty;
            var candidateTitles = new List<string> { itemTitle };
            if (isMusic)
            {
                AddNestedString(candidateTitles, item, "album", "title");
                AddNestedString(candidateTitles, item, "album", "albumName");
                AddNestedString(candidateTitles, item, "artist", "artistName");
                AddNestedString(candidateTitles, item, "artist", "name");
            }

            if (isReadarr)
            {
                var authorTitles = new List<string>();
                AddNestedString(authorTitles, item, "author", "authorName");
                AddNestedString(authorTitles, item, "author", "name");
                candidateTitles.AddRange(authorTitles);
                foreach (var authorTitle in authorTitles)
                {
                    if (!string.IsNullOrWhiteSpace(itemTitle))
                    {
                        candidateTitles.Add($"{authorTitle} {itemTitle}");
                    }
                }
            }

            var itemYear = item.TryGetProperty("year", out var yProp) && yProp.ValueKind == JsonValueKind.Number
                ? yProp.GetInt32()
                : 0;

            var score = 0;

            if (!string.IsNullOrWhiteSpace(title))
            {
                foreach (var candidateTitle in candidateTitles.Where(t => !string.IsNullOrWhiteSpace(t)))
                {
                    if (string.Equals(candidateTitle, title, StringComparison.OrdinalIgnoreCase))
                    {
                        score = Math.Max(score, 100);
                    }
                    else if (string.Equals(CleanTitle(candidateTitle), CleanTitle(title), StringComparison.OrdinalIgnoreCase))
                    {
                        score = Math.Max(score, 80);
                    }
                    else if ((isMusic || isReadarr) &&
                        (CleanTitle(title).Contains(CleanTitle(candidateTitle), StringComparison.OrdinalIgnoreCase) ||
                         CleanTitle(candidateTitle).Contains(CleanTitle(title), StringComparison.OrdinalIgnoreCase)))
                    {
                        score = Math.Max(score, 80);
                    }
                }
            }

            if (year > 0 && itemYear > 0)
            {
                if (itemYear == year)
                {
                    score += 50;
                }
                else if (Math.Abs(itemYear - year) <= 1)
                {
                    score += 25;
                }
                else
                {
                    score -= 20;
                }
            }

            if (score > bestScore)
            {
                bestScore = score;
                chosen = item;
            }
        }

        // Lookup endpoints commonly return broad or partial matches. Only accept an
        // exact or normalized-title match, never a result selected solely by year.
        if (bestScore < 80)
        {
            return null;
        }

        if (isMusic)
        {
            chosen.TryGetProperty("artist", out var artist);
            chosen.TryGetProperty("album", out var album);

            if (artist.ValueKind == JsonValueKind.Object || album.ValueKind == JsonValueKind.Object)
            {
                return ParseLidarrMetadata(conn, artist, album);
            }

            var lidarrMeta = ParseLidarrMetadata(conn, chosen, default);
            if (string.IsNullOrWhiteSpace(lidarrMeta.Title))
            {
                lidarrMeta.Title = title;
            }

            return lidarrMeta;
        }

        if (isReadarr)
        {
            return ParseBookMetadata(conn, chosen);
        }

        var meta = new MediaMetadata
        {
            Title = chosen.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : title,
            Year = chosen.TryGetProperty("year", out var y) && y.ValueKind == JsonValueKind.Number ? y.GetInt32() : 0,
            Overview = chosen.TryGetProperty("overview", out var ov) && ov.ValueKind == JsonValueKind.String ? ov.GetString() : string.Empty,
            MediaType = isMovie ? "Movie" : "TV",
        };

        if (chosen.TryGetProperty("id", out var idElem) && idElem.ValueKind == JsonValueKind.Number && idElem.TryGetInt32(out var idVal) && idVal > 0)
        {
            meta.ArrMediaId = idVal;
        }

        if (chosen.TryGetProperty("ratings", out var ratings) &&
            ServarrRatingsJsonParser.TryGetRating(ratings, out var lookupRating))
        {
            meta.Rating = lookupRating;
        }

        if (chosen.TryGetProperty("imdbId", out var imdb) && imdb.ValueKind == JsonValueKind.String)
        {
            meta.ImdbId = imdb.GetString();
        }

        if (chosen.TryGetProperty("tmdbId", out var tmdb) && tmdb.ValueKind == JsonValueKind.Number && tmdb.TryGetInt32(out var tmdbInt))
        {
            meta.TmdbId = tmdbInt.ToString();
        }

        if (chosen.TryGetProperty("tvdbId", out var tvdb) && tvdb.ValueKind == JsonValueKind.Number && tvdb.TryGetInt32(out var tvdbInt))
        {
            meta.TvdbId = tvdbInt.ToString();
        }

        if (chosen.TryGetProperty("genres", out var g) && g.ValueKind == JsonValueKind.Array)
        {
            meta.Genres = string.Join(", ", g.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()));
        }

        if (chosen.TryGetProperty("images", out var images) && images.ValueKind == JsonValueKind.Array)
        {
            PopulateImages(conn, baseUrl, images, meta);
        }

        meta.Cast = ExtractCast(chosen);

        return meta;
    }

    private static void AddNestedString(List<string> values, JsonElement item, string parentProperty, string property)
    {
        if (item.TryGetProperty(parentProperty, out var parent) && parent.ValueKind == JsonValueKind.Object &&
            parent.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String)
        {
            values.Add(value.GetString());
        }
    }

    private static List<string> ExtractCast(JsonElement element)
    {
        var cast = new List<string>();
        if (element.ValueKind != JsonValueKind.Object)
        {
            return cast;
        }

        string[] candidateProps = { "actors", "credits", "cast" };
        foreach (var prop in candidateProps)
        {
            if (element.TryGetProperty(prop, out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.Object)
                    {
                        var name = item.TryGetProperty("personName", out var pn) && pn.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(pn.GetString())
                            ? pn.GetString()
                            : (item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString())
                                ? n.GetString()
                                : null);

                        if (!string.IsNullOrWhiteSpace(name) && !cast.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            cast.Add(name.Trim());
                            if (cast.Count >= 10)
                            {
                                break;
                            }
                        }
                    }
                    else if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    {
                        var name = item.GetString().Trim();
                        if (!cast.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            cast.Add(name);
                            if (cast.Count >= 10)
                            {
                                break;
                            }
                        }
                    }
                }

                if (cast.Count > 0)
                {
                    break;
                }
            }
        }

        return cast;
    }

    private static void PopulateImages(ArrConnectionDefinition conn, string baseUrl, JsonElement images, MediaMetadata meta)
    {
        foreach (var img in images.EnumerateArray())
        {
            var coverType = img.TryGetProperty("coverType", out var ct) && ct.ValueKind == JsonValueKind.String ? ct.GetString() : string.Empty;
            string url = null;
            if (img.TryGetProperty("remoteUrl", out var ru) && ru.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(ru.GetString()))
            {
                url = ru.GetString();
            }
            else if (img.TryGetProperty("url", out var lu) && lu.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(lu.GetString()))
            {
                url = lu.GetString();
            }

            if (!string.IsNullOrWhiteSpace(url))
            {
                if (url.StartsWith('/'))
                {
                    url = $"{baseUrl}{url}";
                }

                url = MediaEnrichmentService.RewriteContainerCoverUrl(url);

                if ((string.Equals(coverType, "poster", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(coverType, "cover", StringComparison.OrdinalIgnoreCase)) &&
                    string.IsNullOrEmpty(meta.PosterUrl))
                {
                    meta.PosterUrl = url;
                }
                else if ((string.Equals(coverType, "fanart", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(coverType, "backdrop", StringComparison.OrdinalIgnoreCase)) &&
                    string.IsNullOrEmpty(meta.BackdropUrl))
                {
                    meta.BackdropUrl = url;
                }
                else if (string.Equals(coverType, "banner", StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(meta.BannerUrl))
                {
                    meta.BannerUrl = url;
                }
            }
        }
    }

    private static readonly HashSet<string> KnownYearTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Blade Runner 2049",
        "Wonder Woman 1984",
        "Death Race 2000",
        "Blues Brothers 2000",
        "Dracula 2000",
        "Godzilla 2000",
        "Class of 1999",
        "Airport 1975",
        "Airport 1977",
        "Cyberpunk 2077",
        "Metropolis 2000",
        "Space 1999",
    };

    internal static string CleanTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        // Handle abbreviations with dots (e.g. S.W.A.T., Agents of S.H.I.E.L.D., A.I.)
        // First insert space if abbreviation ending with dot is immediately followed by a 4-digit year: S.W.A.T.2003 -> S.W.A.T. 2003
        var text = Regex.Replace(raw, @"(\b(?:[A-Za-z]\.){2,})(?=\d{4}\b)", "$1 ", RegexOptions.None, TimeSpan.FromSeconds(2));

        // Protect internal abbreviation dots by replacing with placeholder
        text = Regex.Replace(text, @"\b(?:[A-Za-z]\.){2,}|\b(?:[A-Za-z]\.)+[A-Za-z](?![A-Za-z0-9])", m => m.Value.Replace('.', '\uE000'), RegexOptions.None, TimeSpan.FromSeconds(2));

        var clean = Regex.Replace(text, @"[._]", " ", RegexOptions.None, TimeSpan.FromSeconds(2));
        clean = clean.Replace('\uE000', '.');

        // Strip TV season/episode markers (e.g. S01E01, S01E01-E04, S01E01E02, 1x05, Season 1, Episode 01, E05)
        clean = Regex.Replace(clean, @"(?i)(?<!^)\s*\b(S\d{1,2}[-._]?(?:E|EP)\d{1,3}(?:(?:[-_~]|e|E|\.E)\d{1,3})*|\d{1,2}x\d{1,3}|Season\s*\d+|Episode\s*\d+|E\d{2,3})\b.*$", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(2));

        // Strip edition tags if not at start of title and followed by quality tags, years, or end of string
        clean = Regex.Replace(clean, @"(?i)(?<!^)\s*\b(repack|proper|internal|extended|unrated|multi|complete|limited|theatrical|remastered|director'?s\s*cut)\b(?=\s+(?:1080p|720p|2160p|4k|8k|uhd|hdr|remux|bluray|blu-ray|web|webrip|web-dl|hdtv|dvdrip|bdrip|x264|x265|hevc|h264|h265|dts|aac|edition|cut|version|series|season|\d{4}|$)|$).*$", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(2));

        // Strip unambiguous quality/source/codec tags
        clean = Regex.Replace(clean, @"(?i)(?<!^)\s*\b(2160p|1080p|1080i|720p|576p|480p|4k|8k|uhd|hdr|remux|bluray|blu-ray|web-dl|webrip|web-?dl|web-?rip|hdtv|dvdrip|bdrip|x264|x265|hevc|h264|h265|avc|xvid|divx|10bit)\b.*$", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(2));

        var year = ExtractYear(raw);
        if (year > 0)
        {
            clean = Regex.Replace(clean, $@"(?<!^)\s*\b{year}\b.*$", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(2));
        }
        else
        {
            if (!KnownYearTitles.Any(k => string.Equals(k, clean.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                clean = Regex.Replace(clean, @"(?<!^)\s*\b(19\d\d|20\d\d)\b.*$", string.Empty, RegexOptions.None, TimeSpan.FromSeconds(2));
            }
        }

        clean = Regex.Replace(clean, @"\s+", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
        if (clean.EndsWith('.') && !Regex.IsMatch(clean, @"\b[A-Za-z]\.$", RegexOptions.None, TimeSpan.FromSeconds(2)))
        {
            clean = clean.TrimEnd('.').Trim('-', ' ');
        }
        else
        {
            clean = clean.Trim('-', ' ');
        }

        return string.IsNullOrWhiteSpace(clean) ? raw.Trim() : clean.Trim();
    }

    private static int ExtractYear(string rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return 0;
        }

        var parenMatch = Regex.Match(rawTitle, @"\((19\d\d|20\d\d)\)", RegexOptions.None, TimeSpan.FromSeconds(2));
        if (parenMatch.Success && int.TryParse(parenMatch.Groups[1].Value, out var py))
        {
            return py;
        }

        var yearMatches = Regex.Matches(rawTitle, @"\b(19\d\d|20\d\d)\b", RegexOptions.None, TimeSpan.FromSeconds(2));
        if (yearMatches.Count > 1)
        {
            for (var i = yearMatches.Count - 1; i >= 0; i--)
            {
                if (int.TryParse(yearMatches[i].Value, out var y) && y >= 1900 && y <= DateTime.UtcNow.Year + 2)
                {
                    var prefix = rawTitle.Substring(0, yearMatches[i].Index + yearMatches[i].Length);
                    var cleanedPrefix = Regex.Replace(prefix, @"[._]", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
                    if (KnownYearTitles.Any(k => cleanedPrefix.EndsWith(k, StringComparison.OrdinalIgnoreCase)) && i > 0)
                    {
                        continue;
                    }

                    return y;
                }
            }
        }
        else if (yearMatches.Count == 1)
        {
            var single = yearMatches[0];
            var prefix = rawTitle.Substring(0, single.Index + single.Length);
            var cleanedPrefix = Regex.Replace(prefix, @"[._]", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
            if (KnownYearTitles.Any(k => cleanedPrefix.EndsWith(k, StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            if (int.TryParse(single.Value, out var sy) && sy >= 1900 && sy <= DateTime.UtcNow.Year + 2)
            {
                return sy;
            }
        }

        var taggedMatch = Regex.Match(
            rawTitle,
            @"\b(19\d\d|20\d\d)\b(?=[.\s_]*(?:1080p|720p|2160p|4k|uhd|hdr|remux|bluray|web|dvd|x264|x265|hevc|h264|h265|\(|$))",
            RegexOptions.IgnoreCase | RegexOptions.RightToLeft,
            TimeSpan.FromSeconds(2));
        if (taggedMatch.Success && int.TryParse(taggedMatch.Value, out var ty) && ty >= 1900 && ty <= DateTime.UtcNow.Year + 2)
        {
            var prefix = rawTitle.Substring(0, taggedMatch.Index + taggedMatch.Length);
            var cleanedPrefix = Regex.Replace(prefix, @"[._]", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
            if (KnownYearTitles.Any(k => cleanedPrefix.EndsWith(k, StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            return ty;
        }

        var rightmostMatch = Regex.Match(rawTitle, @"\b(19\d\d|20\d\d)\b", RegexOptions.RightToLeft, TimeSpan.FromSeconds(2));
        if (rightmostMatch.Success && int.TryParse(rightmostMatch.Value, out var rmy))
        {
            var prefix = rawTitle.Substring(0, rightmostMatch.Index + rightmostMatch.Length);
            var cleanedPrefix = Regex.Replace(prefix, @"[._]", " ", RegexOptions.None, TimeSpan.FromSeconds(2)).Trim();
            if (KnownYearTitles.Any(k => cleanedPrefix.EndsWith(k, StringComparison.OrdinalIgnoreCase)))
            {
                return 0;
            }

            return rmy;
        }

        return 0;
    }
}
