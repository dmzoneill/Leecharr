// Copyright (c) FeedItOut. All rights reserved.

using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;

namespace Leecharr.Core.Test.EnvironmentInfo;

[TestFixture]
[NonParallelizable]
public class RuntimeInfoTest
{
    [TestCase(true)]
    [TestCase(false)]
    public void RestartPending_SetOnOneInstance_IsVisibleToOtherInstances(bool pending)
    {
        var writer = new RuntimeInfo();
        var reader = new RuntimeInfo();
        var original = writer.RestartPending;

        try
        {
            writer.RestartPending = !pending;
            reader.RestartPending.Should().Be(!pending);

            writer.RestartPending = pending;

            reader.RestartPending.Should().Be(pending);
            new RuntimeInfo().RestartPending.Should().Be(pending);
            writer.IsWindowsService.Should().BeFalse();
        }
        finally
        {
            writer.RestartPending = original;
        }
    }
}
