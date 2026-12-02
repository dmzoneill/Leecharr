// Copyright (c) FeedItOut. All rights reserved.

using System.Threading.Tasks;

namespace NzbDrone.Core.Torrents;

public interface IQueueManagerService
{
    // QueueOrderMode is the persistent exclusive GUI choice. The bool is a test-only override.
    Task ProcessQueueAsync(bool preserveManualQueueOrder = false);
}
