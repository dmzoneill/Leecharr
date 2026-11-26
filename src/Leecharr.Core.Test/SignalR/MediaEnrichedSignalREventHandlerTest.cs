// Copyright (c) FeedItOut. All rights reserved.

using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.MediaEnrichment;
using NzbDrone.SignalR;

namespace Leecharr.Core.Test.SignalR;

[TestFixture]
public class MediaEnrichedSignalREventHandlerTest
{
    private IBroadcastSignalRMessage broadcaster = null!;
    private MediaEnrichedSignalREventHandler handler = null!;

    [SetUp]
    public void SetUp()
    {
        this.broadcaster = Substitute.For<IBroadcastSignalRMessage>();
        this.broadcaster.IsConnected.Returns(true);
        this.handler = new MediaEnrichedSignalREventHandler(this.broadcaster);
    }

    [Test]
    public void Handle_WhenPosterExists_BroadcastsMediaEnriched()
    {
        this.handler.Handle(new MediaEnrichedEvent
        {
            TorrentId = 4,
            Metadata = new TorrentMediaMetadata
            {
                TorrentId = 4,
                PosterLocalPath = "/config/MediaCache/4/poster.jpg",
            },
        });

        this.broadcaster.Received(1).BroadcastMessage(Arg.Is<SignalRMessage>(message =>
            message.Name == "MediaEnriched" &&
            message.Body != null));
    }

    [Test]
    public void Handle_WhenPosterMissing_DoesNotBroadcast()
    {
        this.handler.Handle(new MediaEnrichedEvent
        {
            TorrentId = 4,
            Metadata = new TorrentMediaMetadata { TorrentId = 4 },
        });

        this.broadcaster.DidNotReceive().BroadcastMessage(Arg.Any<SignalRMessage>());
    }
}
