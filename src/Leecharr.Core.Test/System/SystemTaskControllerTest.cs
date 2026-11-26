// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using FluentAssertions;
using Leecharr.Api.V1.System;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.Backup;
using NzbDrone.Core.Jobs;
using NzbDrone.Core.Messaging.Commands;

namespace Leecharr.Core.Test.SystemTasks;

[TestFixture]
public class SystemTaskControllerTest
{
    private IManageCommandQueue commandQueueManager;
    private IScheduledTaskRepository scheduledTaskRepository;
    private ITaskManager taskManager;

    [SetUp]
    public void SetUp()
    {
        this.commandQueueManager = Substitute.For<IManageCommandQueue>();
        this.scheduledTaskRepository = Substitute.For<IScheduledTaskRepository>();
        this.taskManager = Substitute.For<ITaskManager>();
    }

    [Test]
    public void GetTasks_ReturnsGenuineTasksFromTaskManager()
    {
        var now = DateTime.UtcNow;
        this.taskManager.GetAll().Returns(new List<ScheduledTask>
        {
            new ScheduledTask
            {
                Id = 1,
                TypeName = "WatchFolderScanTask",
                Interval = 10,
                LastExecution = now.AddMinutes(-5),
                LastStartTime = now.AddMinutes(-5).AddSeconds(-2),
            },
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.GetTasks();

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        var okResult = actionResult.Result as OkObjectResult;
        var list = okResult.Value as List<ScheduledTaskResource>;

        list.Should().NotBeNull();
        list.Should().HaveCount(1);
        list[0].Id.Should().Be(1);
        list[0].TypeName.Should().Be("WatchFolderScanTask");
        list[0].Name.Should().Be("WatchFolderScan");
        list[0].Interval.Should().Be(10);
        list[0].LastExecution.Should().Be(now.AddMinutes(-5));
        list[0].LastDuration.Should().Be("00:00:02");
    }

    [Test]
    public void GetTasks_WhenTaskInProgress_ReportsNextExecutionFromLastStartTime()
    {
        var lastExecution = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var lastStartTime = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        const int intervalMinutes = 1440;

        this.taskManager.GetAll().Returns(new List<ScheduledTask>
        {
            new ScheduledTask
            {
                Id = 2,
                TypeName = "BackupTask",
                Interval = intervalMinutes,
                LastExecution = lastExecution,
                LastStartTime = lastStartTime,
            },
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.GetTasks();

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        var list = (actionResult.Result as OkObjectResult).Value as List<ScheduledTaskResource>;

        list.Should().NotBeNull();
        list.Should().ContainSingle();
        list[0].NextExecution.Should().Be(lastStartTime.AddMinutes(intervalMinutes));
    }

    [Test]
    public void GetTasks_WhenRunExceeds24Hours_ReportsTotalElapsedHours()
    {
        var lastStartTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var lastExecution = lastStartTime.AddHours(25);

        this.taskManager.GetAll().Returns(new List<ScheduledTask>
        {
            new ScheduledTask
            {
                Id = 4,
                TypeName = "BackupTask",
                Interval = 60,
                LastExecution = lastExecution,
                LastStartTime = lastStartTime,
            },
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var list = (controller.GetTasks().Result as OkObjectResult).Value as List<ScheduledTaskResource>;

        list.Should().ContainSingle();
        list[0].LastDuration.Should().Be("25:00:00");
    }

    [Test]
    public void GetCommands_WhenEndBeforeStart_ReportsNegativeDuration()
    {
        var started = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var ended = started.AddHours(-1);
        this.commandQueueManager.GetAll().Returns(new List<CommandModel>
        {
            new CommandModel
            {
                Id = 1,
                Name = "TestCommand",
                Status = CommandStatus.Completed,
                QueuedAt = started.AddMinutes(-1),
                StartedAt = started,
                EndedAt = ended,
            },
        });

        var controller = new SystemCommandController(this.commandQueueManager);
        var list = (controller.GetCommands().Result as OkObjectResult).Value as List<CommandResource>;

        list.Should().ContainSingle();
        list[0].Duration.Should().Be("-01:00:00");
    }

    [Test]
    public void GetTasks_WhenTaskInProgress_ReportsLastCompletedDurationNotZero()
    {
        var lastExecution = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var lastStartTime = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        this.taskManager.GetAll().Returns(new List<ScheduledTask>
        {
            new ScheduledTask
            {
                Id = 3,
                TypeName = "BackupTask",
                Interval = 60,
                LastExecution = lastExecution,
                LastStartTime = lastStartTime,
                LastCompletedDurationSeconds = 125,
            },
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var list = (controller.GetTasks().Result as OkObjectResult).Value as List<ScheduledTaskResource>;

        list.Should().ContainSingle();
        list[0].LastDuration.Should().Be("00:02:05");
        list[0].LastDuration.Should().NotBe("00:00:00");
    }

    [Test]
    public void GetTasks_ReturnsEmptyList_WhenNoTasksInDatabase()
    {
        this.taskManager.GetAll().Returns(new List<ScheduledTask>());

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.GetTasks();

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        var okResult = actionResult.Result as OkObjectResult;
        var list = okResult.Value as List<ScheduledTaskResource>;

        list.Should().NotBeNull();
        list.Should().BeEmpty();
    }

    [Test]
    [TestCase("WatchFolderScanTask", typeof(NzbDrone.Core.WatchFolder.WatchFolderScanCommand))]
    [TestCase("WatchFolderScan", typeof(NzbDrone.Core.WatchFolder.WatchFolderScanCommand))]
    [TestCase("RssSyncTask", typeof(NzbDrone.Core.Indexers.RssSyncCommand))]
    [TestCase("RssSync", typeof(NzbDrone.Core.Indexers.RssSyncCommand))]
    [TestCase("VpnKillSwitchCheckTask", typeof(NzbDrone.Core.Network.VpnKillSwitchCheckCommand))]
    [TestCase("VpnKillSwitchCheck", typeof(NzbDrone.Core.Network.VpnKillSwitchCheckCommand))]
    [TestCase("ProwlarrSyncTask", typeof(NzbDrone.Core.Indexers.ProwlarrSyncCommand))]
    [TestCase("ProwlarrSync", typeof(NzbDrone.Core.Indexers.ProwlarrSyncCommand))]
    [TestCase("BackupTask", typeof(NzbDrone.Core.Backup.BackupCommand))]
    [TestCase("Backup", typeof(NzbDrone.Core.Backup.BackupCommand))]
    [TestCase("BlocklistUpdateTask", typeof(NzbDrone.Core.Network.Blocklist.BlocklistUpdateCommand))]
    [TestCase("BlocklistUpdate", typeof(NzbDrone.Core.Network.Blocklist.BlocklistUpdateCommand))]
    [TestCase("SessionCleanupTask", typeof(NzbDrone.Core.Authentication.SessionCleanupCommand))]
    [TestCase("SessionCleanup", typeof(NzbDrone.Core.Authentication.SessionCleanupCommand))]
    [TestCase("GeoIpUpdateTask", typeof(NzbDrone.Core.Network.GeoIp.GeoIpUpdateCommand))]
    [TestCase("GeoIpUpdate", typeof(NzbDrone.Core.Network.GeoIp.GeoIpUpdateCommand))]
    [TestCase("AutomationScheduledTask", typeof(NzbDrone.Core.Automation.AutomationScheduledCommand))]
    [TestCase("AutomationScheduled", typeof(NzbDrone.Core.Automation.AutomationScheduledCommand))]
    [TestCase("ArtworkBackfillTask", typeof(NzbDrone.Core.MediaEnrichment.ArtworkBackfillCommand))]
    [TestCase("ArtworkBackfill", typeof(NzbDrone.Core.MediaEnrichment.ArtworkBackfillCommand))]
    [TestCase("SyncArrTask", typeof(NzbDrone.Core.ArrIntegration.SyncArrCommand))]
    [TestCase("SyncArr", typeof(NzbDrone.Core.ArrIntegration.SyncArrCommand))]
    public void ExecuteTask_KnownTasks_PushesStronglyTypedCommand(string typeName, Type expectedCommandType)
    {
        this.taskManager.Get(1).Returns(new ScheduledTask
        {
            Id = 1,
            TypeName = typeName,
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTask(1);

        actionResult.Should().BeOfType<OkObjectResult>();
        this.commandQueueManager.Received(1).Push(
            Arg.Is<Command>(c => c.GetType() == expectedCommandType),
            CommandTrigger.Manual);
    }

    [Test]
    public void ExecuteTask_UnknownTask_PushesRawCommand()
    {
        this.taskManager.Get(99).Returns(new ScheduledTask
        {
            Id = 99,
            TypeName = "CustomUnknownTask",
        });

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTask(99);

        actionResult.Should().BeOfType<OkObjectResult>();
        this.commandQueueManager.Received(1).PushRaw("CustomUnknown", "{}", CommandTrigger.Manual);
    }

    [Test]
    public void ExecuteTask_InvalidTaskId_ReturnsNotFound()
    {
        this.taskManager.Get(999).Returns((ScheduledTask)null!);
        this.scheduledTaskRepository.Get(999).Returns((ScheduledTask)null!);

        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTask(999);

        actionResult.Should().BeOfType<NotFoundObjectResult>();
        this.commandQueueManager.DidNotReceiveWithAnyArgs().PushRaw(default!, default!, default);
    }

    [Test]
    public void ExecuteTaskByName_KnownTask_PushesCommand()
    {
        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTaskByName("WatchFolderScanTask");

        actionResult.Should().BeOfType<OkObjectResult>();
        this.commandQueueManager.Received(1).Push(
            Arg.Any<NzbDrone.Core.WatchFolder.WatchFolderScanCommand>(),
            CommandTrigger.Manual);
    }

    [Test]
    public void ExecuteTaskByName_BackupTask_PushesManualBackupCommand()
    {
        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTaskByName("BackupTask");

        actionResult.Should().BeOfType<OkObjectResult>();
        this.commandQueueManager.Received(1).Push(
            Arg.Is<BackupCommand>(c => c.Type == "Manual"),
            CommandTrigger.Manual);
    }

    [Test]
    public void ExecuteTaskByName_InvalidTypeName_ReturnsNotFound()
    {
        var controller = new SystemTaskController(this.commandQueueManager, this.scheduledTaskRepository, this.taskManager);
        var actionResult = controller.ExecuteTaskByName("TotallyNonExistentTask");

        actionResult.Should().BeOfType<NotFoundObjectResult>();
        this.commandQueueManager.DidNotReceiveWithAnyArgs().PushRaw(default!, default!, default);
    }

    [Test]
    public void Cancel_QueuedOrRunningCommand_ReturnsOk()
    {
        this.commandQueueManager.Cancel(1).Returns(true);

        var controller = new SystemCommandController(this.commandQueueManager);
        var actionResult = controller.Cancel(1);

        actionResult.Should().BeOfType<OkObjectResult>();
    }

    [Test]
    public void Cancel_UnknownOrCompletedCommand_ReturnsNotFound()
    {
        this.commandQueueManager.Cancel(999).Returns(false);

        var controller = new SystemCommandController(this.commandQueueManager);
        var actionResult = controller.Cancel(999);

        actionResult.Should().BeOfType<NotFoundObjectResult>();
    }
}
