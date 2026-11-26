// Copyright (c) FeedItOut. All rights reserved.

using System.Threading;
using System.Threading.Tasks;
using NLog;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Commands;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Torrents;

namespace NzbDrone.Core.MediaEnrichment;

public class ArtworkBackfillCommand : Command
{
}

public class ArtworkBackfillTask : IExecute<ArtworkBackfillCommand>, IExecuteAsync<ArtworkBackfillCommand>, IHandle<ApplicationStartedEvent>
{
    private readonly ITorrentService torrentService;
    private readonly IMediaEnrichmentService mediaEnrichmentService;
    private readonly Logger logger;

    public ArtworkBackfillTask(ITorrentService torrentService = null, IMediaEnrichmentService mediaEnrichmentService = null)
    {
        this.torrentService = torrentService;
        this.mediaEnrichmentService = mediaEnrichmentService;
        this.logger = LogManager.GetCurrentClassLogger();
    }

    public void Handle(ApplicationStartedEvent message)
    {
        this.logger.Info("Starting artwork backfill");
        _ = Task.Run(() => this.ExecuteAsync(CancellationToken.None));
    }

    public void Execute(ArtworkBackfillCommand message)
    {
        this.ExecuteAsync(message, CancellationToken.None).GetAwaiter().GetResult();
    }

    public Task ExecuteAsync(ArtworkBackfillCommand message, CancellationToken cancellationToken = default)
    {
        return this.ExecuteAsync(cancellationToken);
    }

    public Task ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (this.torrentService == null || this.mediaEnrichmentService == null)
        {
            return Task.CompletedTask;
        }

        return this.mediaEnrichmentService.BackfillArtworkAsync(this.torrentService.GetAll(), cancellationToken);
    }
}
