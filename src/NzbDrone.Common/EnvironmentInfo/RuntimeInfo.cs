// Copyright (c) FeedItOut. All rights reserved.

namespace NzbDrone.Common.EnvironmentInfo;

public interface IRuntimeInfo
{
    bool IsWindowsService { get; }

    bool RestartPending { get; set; }
}

public class RuntimeInfo : IRuntimeInfo
{
    private static bool restartPending;

    public bool IsWindowsService => false;

    public bool RestartPending
    {
        get => restartPending;
        set => SetRestartPending(value);
    }

    private static void SetRestartPending(bool value)
    {
        restartPending = value;
    }
}
