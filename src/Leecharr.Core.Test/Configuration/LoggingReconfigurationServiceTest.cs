// Copyright (c) FeedItOut. All rights reserved.

using System.IO;
using System.Linq;
using FluentAssertions;
using NLog;
using NLog.Targets;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Common.Instrumentation;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Lifecycle;

namespace Leecharr.Core.Test.Configuration;

[TestFixture]
public class LoggingReconfigurationServiceTest
{
    private string tempAppDataFolder = null!;
    private IConfigService configService = null!;
    private LoggingReconfigurationService service = null!;

    [SetUp]
    public void SetUp()
    {
        this.tempAppDataFolder = Path.Combine(Path.GetTempPath(), "Leecharr_LogReconfigTest_" + Path.GetRandomFileName());
        Directory.CreateDirectory(this.tempAppDataFolder);

        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);
        NzbDroneLogger.Register(startupContext: null, appFolderInfo: appFolderInfo);

        this.configService = Substitute.For<IConfigService>();
        this.configService.LogToFile.Returns(true);
        this.configService.FileLogLevel.Returns("Warn");
        this.configService.DebugMode.Returns(true);

        this.service = new LoggingReconfigurationService(this.configService);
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
    public void Handle_ConfigSavedEvent_AppliesFileLogLevelToAllTargets_NotDebugMode()
    {
        this.service.Handle(new ConfigSavedEvent());

        AssertTargetMinLevel<ColoredConsoleTarget>("console", LogLevel.Warn);
        AssertTargetMinLevel<FileTarget>("file", LogLevel.Warn);
        AssertTargetMinLevel<RingBufferTarget>("ringBuffer", LogLevel.Warn);
        AssertLevelDisabled<ColoredConsoleTarget>("console", LogLevel.Info);
    }

    [Test]
    public void Handle_ConfigSavedEvent_OverridesStartupConsoleLevel()
    {
        var startupContext = new StartupContext(new[] { "--log-level=trace" });
        var appFolderInfo = Substitute.For<IAppFolderInfo>();
        appFolderInfo.AppDataFolder.Returns(this.tempAppDataFolder);
        NzbDroneLogger.Register(startupContext, appFolderInfo);

        this.service.Handle(new ConfigSavedEvent());

        AssertTargetMinLevel<ColoredConsoleTarget>("console", LogLevel.Warn);
        AssertLevelDisabled<ColoredConsoleTarget>("console", LogLevel.Info);
    }

    [Test]
    public void Handle_ApplicationStartedEvent_AppliesFileLogLevelToAllTargets()
    {
        this.configService.LogToFile.Returns(true);
        this.configService.FileLogLevel.Returns("error");

        this.service.Handle(new ApplicationStartedEvent());

        AssertTargetMinLevel<ColoredConsoleTarget>("console", LogLevel.Error);
        AssertTargetMinLevel<FileTarget>("file", LogLevel.Error);
        AssertTargetMinLevel<RingBufferTarget>("ringBuffer", LogLevel.Error);
        AssertLevelDisabled<ColoredConsoleTarget>("console", LogLevel.Warn);
        AssertLevelDisabled<FileTarget>("file", LogLevel.Warn);
    }

    [Test]
    public void Handle_ConfigSavedEvent_TurnsFileTargetOffWhenFileLoggingDisabled()
    {
        this.configService.LogToFile.Returns(false);
        this.configService.FileLogLevel.Returns("Warn");

        this.service.Handle(new ConfigSavedEvent());

        AssertTargetMinLevel<ColoredConsoleTarget>("console", LogLevel.Warn);
        AssertTargetMinLevel<RingBufferTarget>("ringBuffer", LogLevel.Warn);
        AssertLevelDisabled<FileTarget>("file", LogLevel.Error);
        AssertLevelDisabled<FileTarget>("file", LogLevel.Fatal);
    }

    [Test]
    public void Handle_ConfigSavedEvent_BlankFileLogLevelDefaultsToInfo()
    {
        this.configService.FileLogLevel.Returns(" ");

        this.service.Handle(new ConfigSavedEvent());

        AssertTargetMinLevel<ColoredConsoleTarget>("console", LogLevel.Info);
        AssertTargetMinLevel<FileTarget>("file", LogLevel.Info);
        AssertTargetMinLevel<RingBufferTarget>("ringBuffer", LogLevel.Info);
    }

    private static void AssertTargetMinLevel<TTarget>(string name, LogLevel minLevel)
        where TTarget : Target
    {
        var config = LogManager.Configuration;
        config.Should().NotBeNull();

        var target = config!.FindTargetByName<TTarget>(name);
        target.Should().NotBeNull();

        var rules = config.LoggingRules.Where(r => r.Targets.Contains(target)).ToList();
        rules.Should().NotBeEmpty();
        rules.Any(r => r.Levels.Contains(minLevel)).Should().BeTrue();
    }

    private static void AssertLevelDisabled<TTarget>(string name, LogLevel level)
        where TTarget : Target
    {
        var config = LogManager.Configuration;
        var target = config!.FindTargetByName<TTarget>(name);
        var rules = config.LoggingRules.Where(r => r.Targets.Contains(target)).ToList();
        rules.Any(r => r.IsLoggingEnabledForLevel(level)).Should().BeFalse();
    }
}
