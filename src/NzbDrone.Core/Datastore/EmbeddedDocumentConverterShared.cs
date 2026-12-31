// Copyright (c) FeedItOut. All rights reserved.

using System.Text.Json;
using NLog;

namespace NzbDrone.Core.Datastore;

internal static class EmbeddedDocumentConverterShared
{
    internal static readonly Logger Logger = LogManager.GetLogger(typeof(EmbeddedDocumentConverter<>).FullName);

    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };
}
