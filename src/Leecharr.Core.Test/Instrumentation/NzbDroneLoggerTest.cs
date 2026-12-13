// Copyright (c) FeedItOut. All rights reserved.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentAssertions;
using NLog;
using NLog.Targets;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Instrumentation;

namespace Leecharr.Core.Test.Instrumentation;

[TestFixture]
public class NzbDroneLoggerTest
{
    private string tempAppDataFolder = null!;

    [SetUp]
    public void SetUp()
    {
        this.tempAppDataFolder = Path.Combine(Path.GetTempPath(), "Leecharr_LoggerTest_" + Path.GetRandomFileName());
        Directory.CreateDirectory(this.tempAppDataFolder);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this.tempAppDataFolder))
        {
            try
            {
                Directory.Delete(this.tempAppDataFolder, true);
            }
            catch
            {
            }
        }
    }

    [Test]
    public void Register_WithAppFolderInfo_ConfiguresFileTargetInLogsFolder()
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);

        NzbDroneLogger.Register(startupContext: null, appFolderInfo: appFolderInfo);

        var config = LogManager.Configuration;
        config.Should().NotBeNull();

        var fileTarget = config.FindTargetByName<FileTarget>("file");
        fileTarget.Should().NotBeNull();

        var fileRules = config.LoggingRules.Where(r => r.Targets.Contains(fileTarget)).ToList();
        fileRules.Should().NotBeEmpty();
        fileRules.All(r => !r.IsLoggingEnabledForLevel(LogLevel.Info)).Should().BeTrue();

        var expectedLogDir = Path.Combine(this.tempAppDataFolder, "logs");
        Directory.Exists(expectedLogDir).Should().BeTrue();
    }

    [Test]
    public void Register_WithDebugStartupFlag_ConfiguresDebugConsoleLevel()
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);
        var startupContext = new StartupContext(new[] { "-d" });

        NzbDroneLogger.Register(startupContext, appFolderInfo);

        var config = LogManager.Configuration;
        config.Should().NotBeNull();

        var consoleTarget = config.FindTargetByName<ColoredConsoleTarget>("console");
        consoleTarget.Should().NotBeNull();

        var consoleRules = config.LoggingRules.Where(r => r.Targets.Contains(consoleTarget)).ToList();
        consoleRules.Should().NotBeEmpty();
        consoleRules.Any(r => r.Levels.Contains(LogLevel.Debug)).Should().BeTrue();
    }

    private static IEnumerable<TestCaseData> RegisterLogLevelCases()
    {
        yield return new TestCaseData("error", LogLevel.Error);
        yield return new TestCaseData("warn", LogLevel.Warn);
        yield return new TestCaseData("off", LogLevel.Off);
    }

    [TestCaseSource(nameof(RegisterLogLevelCases))]
    public void Register_WithLogLevelArg_ConfiguresConsoleLevel(string levelArg, LogLevel expectedLevel)
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);
        var startupContext = new StartupContext(new[] { "--log-level=" + levelArg });

        NzbDroneLogger.Register(startupContext, appFolderInfo);

        var config = LogManager.Configuration;
        config.Should().NotBeNull();

        var consoleTarget = config.FindTargetByName<ColoredConsoleTarget>("console");
        consoleTarget.Should().NotBeNull();

        var consoleRules = config.LoggingRules.Where(r => r.Targets.Contains(consoleTarget)).ToList();
        consoleRules.Should().NotBeEmpty();
        if (expectedLevel == LogLevel.Off)
        {
            consoleRules.Any(r => r.IsLoggingEnabledForLevel(LogLevel.Info)).Should().BeFalse();
        }
        else
        {
            consoleRules.Any(r => r.Levels.Contains(expectedLevel)).Should().BeTrue();
        }
    }

    [Test]
    public void ResolveConsoleLevel_KeepsMoreVerboseStartupLevel()
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);
        var startupContext = new StartupContext(new[] { "--log-level=trace" });

        NzbDroneLogger.Register(startupContext, appFolderInfo);

        NzbDroneLogger.ResolveConsoleLevel("info").Should().Be(LogLevel.Trace);
    }

    [Test]
    public void Reconfigure_UpdatesLoggingRulesForAllTargets()
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);

        NzbDroneLogger.Register(startupContext: null, appFolderInfo: appFolderInfo);
        NzbDroneLogger.Reconfigure("Warn", "Warn");

        var config = LogManager.Configuration;
        config.Should().NotBeNull();

        AssertTargetHasLevel<ColoredConsoleTarget>("console", LogLevel.Warn, enabled: true);
        AssertTargetHasLevel<FileTarget>("file", LogLevel.Warn, enabled: true);
        AssertTargetHasLevel<RingBufferTarget>("ringBuffer", LogLevel.Warn, enabled: true);
        AssertTargetHasLevel<ColoredConsoleTarget>("console", LogLevel.Info, enabled: false);
        AssertTargetHasLevel<FileTarget>("file", LogLevel.Info, enabled: false);
        AssertTargetHasLevel<RingBufferTarget>("ringBuffer", LogLevel.Info, enabled: false);
    }

    [Test]
    public void Reconfigure_CanDisableFileTargetIndependently()
    {
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);

        NzbDroneLogger.Register(startupContext: null, appFolderInfo: appFolderInfo);
        NzbDroneLogger.Reconfigure("Error", "Off");

        AssertTargetHasLevel<ColoredConsoleTarget>("console", LogLevel.Error, enabled: true);
        AssertTargetHasLevel<RingBufferTarget>("ringBuffer", LogLevel.Error, enabled: true);
        AssertTargetHasLevel<FileTarget>("file", LogLevel.Error, enabled: false);
        AssertTargetHasLevel<FileTarget>("file", LogLevel.Fatal, enabled: false);
    }

    private static void AssertTargetHasLevel<TTarget>(string name, LogLevel level, bool enabled)
        where TTarget : Target
    {
        var config = LogManager.Configuration;
        var target = config!.FindTargetByName<TTarget>(name);
        target.Should().NotBeNull();

        var rules = config.LoggingRules.Where(r => r.Targets.Contains(target)).ToList();
        rules.Should().NotBeEmpty();
        rules.Any(r => r.IsLoggingEnabledForLevel(level)).Should().Be(enabled);
    }
}
