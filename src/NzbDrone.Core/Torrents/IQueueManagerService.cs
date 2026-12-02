// Copyright (c) FeedItOut. All rights reserved.

using System.Threading.Tasks;

namespace NzbDrone.Core.Torrents;

public interface IQueueManagerService
{
    // Manual queue actions must not be immediately undone by automatic metadata demotion.
    Task ProcessQueueAsync(bool preserveManualQueueOrder = false);
}
