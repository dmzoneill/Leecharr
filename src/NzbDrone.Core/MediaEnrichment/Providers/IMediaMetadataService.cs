// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Threading.Tasks;

namespace NzbDrone.Core.MediaEnrichment.Providers;

public interface IMediaMetadataService
{
    IMediaMetadataProvider ActiveProvider { get; }

    string ActiveProviderId { get; }

    Task<MediaMetadata> FetchMetadataAsync(string title, string category = null, int? year = null, string infoHash = null, string mediaFilePath = null, Action<MediaMetadata> onPartial = null);

    Task<MediaMetadata> GetMetadataAsync(string title, string category = null, int? year = null, string infoHash = null, string mediaFilePath = null, Action<MediaMetadata> onPartial = null) => FetchMetadataAsync(title, category, year, infoHash, mediaFilePath, onPartial);
}
