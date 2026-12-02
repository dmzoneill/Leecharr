// Copyright (c) FeedItOut. All rights reserved.

using System;

namespace NzbDrone.Core.BitTorrent;

public static class TorrentEngineVersions
{
    public static bool TokenMatches(string supported, string requested)
    {
        if (string.IsNullOrWhiteSpace(supported) || string.IsNullOrWhiteSpace(requested))
        {
            return false;
        }

        if (string.Equals(supported, requested, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return requested.StartsWith(supported + " ", StringComparison.OrdinalIgnoreCase)
            || requested.StartsWith(supported + "(", StringComparison.OrdinalIgnoreCase)
            || requested.StartsWith(supported + ".", StringComparison.OrdinalIgnoreCase);
    }
}
