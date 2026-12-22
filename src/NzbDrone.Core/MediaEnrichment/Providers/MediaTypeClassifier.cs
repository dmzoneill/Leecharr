// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.IO;

namespace NzbDrone.Core.MediaEnrichment.Providers;

public static class MediaTypeClassifier
{
    public const string Unknown = "Unknown";
    public const string Movie = "Movie";
    public const string Tv = "TV";
    public const string Music = "Music";
    public const string Book = "Book";

    public static string GuessArrType(string category, string name)
    {
        var cat = (category ?? string.Empty).Trim().ToLowerInvariant();
        var value = (name ?? string.Empty).Trim().ToLowerInvariant();

        if (IsBookCategory(cat) || IsBookName(value) || HasBookExtension(value))
        {
            return "Readarr";
        }

        if (cat.Contains("movie", StringComparison.Ordinal) ||
            cat.Contains("radarr", StringComparison.Ordinal) ||
            cat.Contains("film", StringComparison.Ordinal) ||
            cat.Contains("cinema", StringComparison.Ordinal))
        {
            return "Radarr";
        }

        if (cat.Contains("tv", StringComparison.Ordinal) ||
            cat.Contains("sonarr", StringComparison.Ordinal) ||
            cat.Contains("show", StringComparison.Ordinal) ||
            cat.Contains("season", StringComparison.Ordinal) ||
            cat.Contains("series", StringComparison.Ordinal) ||
            cat.Contains("episode", StringComparison.Ordinal) ||
            cat.Contains("anime", StringComparison.Ordinal))
        {
            return "Sonarr";
        }

        if (cat.Contains("music", StringComparison.Ordinal) ||
            cat.Contains("lidarr", StringComparison.Ordinal) ||
            cat.Contains("album", StringComparison.Ordinal) ||
            cat.Contains("flac", StringComparison.Ordinal) ||
            cat.Contains("audio", StringComparison.Ordinal))
        {
            return "Lidarr";
        }

        return Unknown;
    }

    public static string GetMediaType(string arrType)
    {
        if (string.Equals(arrType, "Readarr", StringComparison.OrdinalIgnoreCase))
        {
            return Book;
        }

        if (string.Equals(arrType, "Radarr", StringComparison.OrdinalIgnoreCase))
        {
            return Movie;
        }

        if (string.Equals(arrType, "Lidarr", StringComparison.OrdinalIgnoreCase))
        {
            return Music;
        }

        if (string.Equals(arrType, "Sonarr", StringComparison.OrdinalIgnoreCase))
        {
            return Tv;
        }

        return Unknown;
    }

    public static string GetArrTypeFromMediaType(string mediaType)
    {
        if (string.Equals(mediaType, Book, StringComparison.OrdinalIgnoreCase))
        {
            return "Readarr";
        }

        if (string.Equals(mediaType, Movie, StringComparison.OrdinalIgnoreCase))
        {
            return "Radarr";
        }

        if (string.Equals(mediaType, Music, StringComparison.OrdinalIgnoreCase))
        {
            return "Lidarr";
        }

        if (string.Equals(mediaType, Tv, StringComparison.OrdinalIgnoreCase))
        {
            return "Sonarr";
        }

        return Unknown;
    }

    public static bool IsBookCategory(string category)
    {
        var value = (category ?? string.Empty).Trim().ToLowerInvariant();
        return value.Contains("book", StringComparison.Ordinal) ||
            value.Contains("readarr", StringComparison.Ordinal) ||
            value.Contains("ebook", StringComparison.Ordinal) ||
            value.Contains("audiobook", StringComparison.Ordinal) ||
            value is "7000" or "7010" or "7020" or "7030" or "7040" or "7050" or "7060";
    }

    public static bool HasArrCategory(string category)
    {
        var value = (category ?? string.Empty).Trim().ToLowerInvariant();
        return IsBookCategory(value) ||
            value.Contains("movie", StringComparison.Ordinal) ||
            value.Contains("radarr", StringComparison.Ordinal) ||
            value.Contains("film", StringComparison.Ordinal) ||
            value.Contains("cinema", StringComparison.Ordinal) ||
            value.Contains("tv", StringComparison.Ordinal) ||
            value.Contains("sonarr", StringComparison.Ordinal) ||
            value.Contains("show", StringComparison.Ordinal) ||
            value.Contains("season", StringComparison.Ordinal) ||
            value.Contains("series", StringComparison.Ordinal) ||
            value.Contains("episode", StringComparison.Ordinal) ||
            value.Contains("anime", StringComparison.Ordinal) ||
            value.Contains("music", StringComparison.Ordinal) ||
            value.Contains("lidarr", StringComparison.Ordinal) ||
            value.Contains("album", StringComparison.Ordinal) ||
            value.Contains("flac", StringComparison.Ordinal) ||
            value.Contains("audio", StringComparison.Ordinal);
    }

    public static bool IsCompatible(string requestedArrType, string candidateArrType)
    {
        if (string.IsNullOrWhiteSpace(requestedArrType) || string.Equals(requestedArrType, Unknown, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(requestedArrType, candidateArrType, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsCompatibleMediaType(string category, string mediaType, string name = null)
    {
        var requested = GetMediaType(GuessArrType(category, name));
        return string.Equals(requested, Unknown, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(requested, mediaType, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasBookExtension(string value)
    {
        var extension = Path.GetExtension(value);
        return extension.Equals(".epub", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".mobi", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".azw", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".azw3", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".cbz", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".cbr", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".m4b", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBookName(string value)
    {
        return value.Contains("ebook", StringComparison.Ordinal) ||
            value.Contains("e-book", StringComparison.Ordinal) ||
            value.Contains("audiobook", StringComparison.Ordinal) ||
            value.Contains("kindle", StringComparison.Ordinal) ||
            value.Contains("epub", StringComparison.Ordinal) ||
            value.Contains("mobi", StringComparison.Ordinal);
    }
}
