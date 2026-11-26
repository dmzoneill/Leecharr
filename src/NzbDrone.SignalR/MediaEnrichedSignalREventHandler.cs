// Copyright (c) FeedItOut. All rights reserved.

using NzbDrone.Core.Datastore;
using NzbDrone.Core.MediaEnrichment;
using NzbDrone.Core.Messaging.Events;

namespace NzbDrone.SignalR;

public class MediaEnrichedSignalREventHandler : IHandle<MediaEnrichedEvent>
{
    private readonly IBroadcastSignalRMessage signalRBroadcaster;

    public MediaEnrichedSignalREventHandler(IBroadcastSignalRMessage signalRBroadcaster)
    {
        this.signalRBroadcaster = signalRBroadcaster;
    }

    public void Handle(MediaEnrichedEvent message)
    {
        if (message == null || message.TorrentId <= 0 || this.signalRBroadcaster == null || !this.signalRBroadcaster.IsConnected)
        {
            return;
        }

        var metadata = message.Metadata;
        var posterUrl = MediaArtworkUrls.ToPublicUrl(
            message.TorrentId,
            metadata?.PosterLocalPath,
            metadata?.PosterUrl,
            "poster");
        if (string.IsNullOrWhiteSpace(posterUrl))
        {
            return;
        }

        this.signalRBroadcaster.BroadcastMessage(new SignalRMessage
        {
            Name = "MediaEnriched",
            Action = ModelAction.Updated,
            Body = new
            {
                torrentId = message.TorrentId,
                posterUrl,
            },
        });
    }
}
