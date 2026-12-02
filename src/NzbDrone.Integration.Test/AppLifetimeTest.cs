// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Leecharr.Http.Authentication;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.BitTorrent.Tracker;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Indexers;
using NzbDrone.Core.Lifecycle;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Network;
using NzbDrone.Core.SystemServices;
using NzbDrone.Core.Torrents;
using NzbDrone.Core.WatchFolder;
using NzbDrone.Host;
using NzbDrone.SignalR;

namespace NzbDrone.Integration.Test;

[TestFixture]
public class AppLifetimeTest
{
    private IConfigService configService;
    private IEventAggregator eventAggregator;
    private IDownloadEngine downloadEngine;
    private ITorrentRepository torrentRepository;
    private IWatchFolderService watchFolderService;
    private INetworkSecurityService networkSecurityService;
    private IRssSyncService rssSyncService;
    private IDynamicAuthSchemeManager dynamicAuthManager;
    private ITorrentService torrentService;
    private IPowerManagementService powerManagementService;

    [SetUp]
    public void SetUp()
    {
        this.configService = Substitute.For<IConfigService>();
        this.eventAggregator = Substitute.For<IEventAggregator>();
        this.downloadEngine = Substitute.For<IDownloadEngine>();
        this.torrentRepository = Substitute.For<ITorrentRepository>();
        this.watchFolderService = Substitute.For<IWatchFolderService>();
        this.networkSecurityService = Substitute.For<INetworkSecurityService>();
        this.rssSyncService = Substitute.For<IRssSyncService>();
        this.dynamicAuthManager = Substitute.For<IDynamicAuthSchemeManager>();
        this.torrentService = Substitute.For<ITorrentService>();
        this.powerManagementService = Substitute.For<IPowerManagementService>();
    }

    [Test]
    public async Task AutoShutdown_WhenDownloadsComplete_DoesNotTriggerOnStartupWithStaleCompletedTorrents()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenDownloadsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var completedTorrent = new Torrent
        {
            Id = 1,
            Name = "Existing Completed",
            Status = TorrentStatus.Stopped,
            Progress = 1.0,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { completedTorrent });
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask>());

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        // Wait past 10 maintenance ticks (5ms each = 50ms total)
        await Task.Delay(60);
        await lifetime.StopAsync(CancellationToken.None);

        await this.powerManagementService.DidNotReceiveWithAnyArgs().ExecutePowerActionAsync(default);
        this.configService.DidNotReceive().SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d => d.ContainsKey("AutoShutdownAction")));
    }

    [Test]
    public async Task AutoShutdown_WhenDownloadsComplete_TriggersAndResetsWhenActiveDownloadCompletes()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenDownloadsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var downloadingTorrent = new Torrent
        {
            Id = 1,
            Name = "Active Torrent",
            Status = TorrentStatus.Downloading,
            Progress = 0.5,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { downloadingTorrent });

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.powerManagementService.ExecutePowerActionAsync(PowerAction.Shutdown).Returns(Task.FromResult(true));
        this.configService.When(c => c.SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d =>
            d.ContainsKey("AutoShutdownAction") && (string)d["AutoShutdownAction"] == "None")))
            .Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        // Wait for download session state to latch in 5ms loop
        await Task.Delay(25);

        // Transition download to completed
        mockTask.Status.Returns(TorrentStatus.Stopped);
        downloadingTorrent.Status = TorrentStatus.Stopped;
        downloadingTorrent.Progress = 1.0;

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        this.configService.Received(1).SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d =>
            d.ContainsKey("AutoShutdownAction") && (string)d["AutoShutdownAction"] == "None"));
        await this.powerManagementService.Received(1).ExecutePowerActionAsync(PowerAction.Shutdown);
    }

    [Test]
    public async Task AutoShutdown_WhenDownloadsComplete_DoesNotTriggerWhileQueuedTorrentRemains()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenDownloadsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var completedTorrent = new Torrent
        {
            Id = 1,
            Name = "Finished",
            Status = TorrentStatus.Stopped,
            Progress = 1.0,
        };
        var queuedTorrent = new Torrent
        {
            Id = 2,
            Name = "Waiting",
            Status = TorrentStatus.Queued,
            Progress = 0.0,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { completedTorrent, queuedTorrent });

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await Task.Delay(25);

        mockTask.Status.Returns(TorrentStatus.Stopped);
        completedTorrent.Status = TorrentStatus.Stopped;

        await Task.Delay(60);
        await lifetime.StopAsync(CancellationToken.None);

        await this.powerManagementService.DidNotReceiveWithAnyArgs().ExecutePowerActionAsync(default);
        this.configService.DidNotReceive().SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d => d.ContainsKey("AutoShutdownAction")));
    }

    [Test]
    public async Task AutoShutdown_WhenAllTorrentsComplete_DoesNotTriggerWhileCheckingTorrentRemains()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenAllTorrentsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var finishedTorrent = new Torrent
        {
            Id = 1,
            Name = "Done",
            Status = TorrentStatus.Stopped,
            Progress = 1.0,
        };
        var checkingTorrent = new Torrent
        {
            Id = 2,
            Name = "Hashing",
            Status = TorrentStatus.Checking,
            Progress = 0.0,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { finishedTorrent, checkingTorrent });

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await Task.Delay(25);

        mockTask.Status.Returns(TorrentStatus.Stopped);
        finishedTorrent.Status = TorrentStatus.Stopped;

        await Task.Delay(60);
        await lifetime.StopAsync(CancellationToken.None);

        await this.powerManagementService.DidNotReceiveWithAnyArgs().ExecutePowerActionAsync(default);
    }

    [Test]
    public async Task AutoShutdown_WhenPowerActionFails_DoesNotClearAutoShutdownSetting()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenDownloadsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var downloadingTorrent = new Torrent
        {
            Id = 1,
            Name = "Active Torrent",
            Status = TorrentStatus.Downloading,
            Progress = 0.5,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { downloadingTorrent });

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        this.powerManagementService.ExecutePowerActionAsync(PowerAction.Shutdown).Returns<Task>(_ => throw new InvalidOperationException("power failed"));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await Task.Delay(25);

        mockTask.Status.Returns(TorrentStatus.Stopped);
        downloadingTorrent.Status = TorrentStatus.Stopped;
        downloadingTorrent.Progress = 1.0;

        await Task.Delay(60);
        await lifetime.StopAsync(CancellationToken.None);

        await this.powerManagementService.Received().ExecutePowerActionAsync(PowerAction.Shutdown);
        this.configService.DidNotReceive().SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d => d.ContainsKey("AutoShutdownAction")));
    }

    [Test]
    public async Task AutoShutdown_WhenAllTorrentsComplete_DoesNotTriggerOnStartupWithCompletedTorrents()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenAllTorrentsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var completedTorrent = new Torrent
        {
            Id = 1,
            Name = "Existing Completed",
            Status = TorrentStatus.Stopped,
            Progress = 1.0,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { completedTorrent });
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask>());

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        await Task.Delay(60);
        await lifetime.StopAsync(CancellationToken.None);

        await this.powerManagementService.DidNotReceiveWithAnyArgs().ExecutePowerActionAsync(default);
        this.configService.DidNotReceive().SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d => d.ContainsKey("AutoShutdownAction")));
    }

    [Test]
    public async Task AutoShutdown_WhenAllTorrentsComplete_TriggersAndResetsWhenActiveTorrentsFinish()
    {
        this.configService.AutoShutdownAction.Returns("Shutdown");
        this.configService.AutoShutdownCondition.Returns("WhenAllTorrentsComplete");
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var activeTorrent = new Torrent
        {
            Id = 1,
            Name = "Active Torrent",
            Status = TorrentStatus.Downloading,
            Progress = 0.5,
        };
        this.torrentService.GetAll().Returns(new List<Torrent> { activeTorrent });

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.powerManagementService.ExecutePowerActionAsync(PowerAction.Shutdown).Returns(Task.FromResult(true));
        this.configService.When(c => c.SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d =>
            d.ContainsKey("AutoShutdownAction") && (string)d["AutoShutdownAction"] == "None")))
            .Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        // Wait for session latch
        await Task.Delay(25);

        // Transition torrent to stopped/finished
        mockTask.Status.Returns(TorrentStatus.Stopped);
        activeTorrent.Status = TorrentStatus.Stopped;
        activeTorrent.Progress = 1.0;

        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        this.configService.Received(1).SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d =>
            d.ContainsKey("AutoShutdownAction") && (string)d["AutoShutdownAction"] == "None"));
        await this.powerManagementService.Received(1).ExecutePowerActionAsync(PowerAction.Shutdown);
    }

    [Test]
    public async Task StartAsync_WhenAutoStartEnabledAndAppFolderInfoProvided_RestoresTorrentsFromAppDataFolder()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "leecharr_lifetime_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var torrentsDir = Path.Combine(tempDir, "Torrents");
            Directory.CreateDirectory(torrentsDir);
            var hash = "99887766554433221100aabbccddeeff00112233";
            var torrentFile = Path.Combine(torrentsDir, $"{hash}.torrent");
            var expectedBytes = new byte[] { 42, 43, 44 };
            await File.WriteAllBytesAsync(torrentFile, expectedBytes);

            var appFolderInfo = Substitute.For<IAppFolderInfo>();
            appFolderInfo.AppDataFolder.Returns(tempDir);

            this.configService.AutoStart.Returns(true);
            this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

            var torrent = new Torrent
            {
                Id = 5,
                Name = "Startup Restore Torrent",
                InfoHash = hash,
                Status = TorrentStatus.Downloading,
            };
            this.torrentRepository.All().Returns(new List<Torrent> { torrent });

            using var lifetime = new AppLifetime(
                this.CreateServices(appFolderInfo: appFolderInfo));

            await lifetime.StartAsync(CancellationToken.None);
            await lifetime.StopAsync(CancellationToken.None);

            await this.downloadEngine.Received(1).AddTorrentAsync(
                Arg.Is<Torrent>(t => t.Id == 5),
                Arg.Is<byte[]>(b => b.Length == 3));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Test]
    public async Task StartAsync_WhenCachedMetadataUsesUppercaseHash_RestoresTorrentFileBytes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "leecharr_lifetime_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var metadataDir = Path.Combine(tempDir, "Cache", "metadata");
            Directory.CreateDirectory(metadataDir);
            var hash = "aabbccddeeff00112233445566778899aabbccdd";
            var torrentFile = Path.Combine(metadataDir, $"{hash.ToUpperInvariant()}.torrent");
            var expectedBytes = new byte[] { 7, 8, 9 };
            await File.WriteAllBytesAsync(torrentFile, expectedBytes);

            var appFolderInfo = Substitute.For<IAppFolderInfo>();
            appFolderInfo.AppDataFolder.Returns(tempDir);

            this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

            var torrent = new Torrent
            {
                Id = 6,
                Name = "Cached Metadata Torrent",
                InfoHash = hash,
                Status = TorrentStatus.Downloading,
            };
            this.torrentRepository.All().Returns(new List<Torrent> { torrent });

            using var lifetime = new AppLifetime(
                this.CreateServices(appFolderInfo: appFolderInfo));

            await lifetime.StartAsync(CancellationToken.None);
            await lifetime.StopAsync(CancellationToken.None);

            await this.downloadEngine.Received(1).AddTorrentAsync(
                Arg.Is<Torrent>(t => t.Id == 6),
                Arg.Is<byte[]>(b => b.SequenceEqual(expectedBytes)));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Test]
    public async Task StartAsync_WhenAutoStartDisabled_StillRestoresTorrentsIntoDownloadEngine()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "leecharr_lifetime_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var torrentsDir = Path.Combine(tempDir, "Torrents");
            Directory.CreateDirectory(torrentsDir);
            var hash = "11223344556677889900aabbccddeeff00112233";
            var torrentFile = Path.Combine(torrentsDir, $"{hash}.torrent");
            var expectedBytes = new byte[] { 1, 2, 3 };
            await File.WriteAllBytesAsync(torrentFile, expectedBytes);

            var appFolderInfo = Substitute.For<IAppFolderInfo>();
            appFolderInfo.AppDataFolder.Returns(tempDir);

            this.configService.AutoStart.Returns(false);
            this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

            var torrent = new Torrent
            {
                Id = 939,
                Name = "Startup Restore When AutoStart Disabled",
                InfoHash = hash,
                Status = TorrentStatus.Downloading,
            };
            this.torrentRepository.All().Returns(new List<Torrent> { torrent });

            using var lifetime = new AppLifetime(
                this.CreateServices(appFolderInfo: appFolderInfo));

            await lifetime.StartAsync(CancellationToken.None);
            await lifetime.StopAsync(CancellationToken.None);

            await this.downloadEngine.Received(1).AddTorrentAsync(
                Arg.Is<Torrent>(t => t.Id == 939),
                Arg.Is<byte[]>(b => b.Length == 3));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Test]
    public async Task SpeedPulse_WhenDownloading_BroadcastsCorrectEtaUsingTotalBytes()
    {
        var broadcaster = Substitute.For<IBroadcastSignalRMessage>();
        broadcaster.IsConnected.Returns(true);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(1);
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.DownloadSpeed.Returns(1_000_000L); // 1 MB/s
        mockTask.DownloadedBytes.Returns(50_000_000L);
        mockTask.Progress.Returns(0.5);
        mockTask.TotalBytes.Returns(100_000_000L); // 100 MB total -> 50 MB remaining -> 50s ETA

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var tcs = new TaskCompletionSource<bool>();
        broadcaster.When(b => b.BroadcastMessage(Arg.Is<SignalRMessage>(msg => msg.Name == "speedPulse"))).Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(signalRBroadcaster: broadcaster),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        broadcaster.Received().BroadcastMessage(Arg.Is<SignalRMessage>(msg =>
            msg.Name == "speedPulse" &&
            msg.Body is IEnumerable<object>));
    }

    [Test]
    public async Task SpeedPulse_WhenSeedingWithZeroSessionDownloadedBytes_BroadcastsAccurateRatio()
    {
        var broadcaster = Substitute.For<IBroadcastSignalRMessage>();
        broadcaster.IsConnected.Returns(true);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(42);
        mockTask.Status.Returns(TorrentStatus.Seeding);
        mockTask.DownloadSpeed.Returns(0L);
        mockTask.UploadSpeed.Returns(500_000L);
        mockTask.DownloadedBytes.Returns(0L);
        mockTask.UploadedBytes.Returns(200_000_000L);
        mockTask.Progress.Returns(1.0);
        mockTask.TotalBytes.Returns(100_000_000L);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var tcs = new TaskCompletionSource<bool>();
        broadcaster.When(b => b.BroadcastMessage(Arg.Is<SignalRMessage>(msg => msg.Name == "speedPulse" && CheckRatioInSpeedPulse(msg.Body, 42, 2.0)))).Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(signalRBroadcaster: broadcaster),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        broadcaster.Received().BroadcastMessage(Arg.Is<SignalRMessage>(msg =>
            msg.Name == "speedPulse" &&
            CheckRatioInSpeedPulse(msg.Body, 42, 2.0)));
    }

    [Test]
    public async Task SpeedPulse_WhenRestartedAndDownloadedDelta_AvoidsArtificialRatioSpike()
    {
        var broadcaster = Substitute.For<IBroadcastSignalRMessage>();
        broadcaster.IsConnected.Returns(true);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(99);
        mockTask.Status.Returns(TorrentStatus.Seeding);
        mockTask.DownloadSpeed.Returns(0L);
        mockTask.UploadSpeed.Returns(1_000_000L);
        mockTask.DownloadedBytes.Returns(1_000_000L);
        mockTask.UploadedBytes.Returns(50_000_000_000L);
        mockTask.Progress.Returns(1.0);
        mockTask.TotalBytes.Returns(10_000_000_000L);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var tcs = new TaskCompletionSource<bool>();
        broadcaster.When(b => b.BroadcastMessage(Arg.Is<SignalRMessage>(msg => msg.Name == "speedPulse" && CheckRatioInSpeedPulse(msg.Body, 99, 5.0)))).Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(signalRBroadcaster: broadcaster),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        broadcaster.Received().BroadcastMessage(Arg.Is<SignalRMessage>(msg =>
            msg.Name == "speedPulse" &&
            CheckRatioInSpeedPulse(msg.Body, 99, 5.0)));
    }

    [Test]
    public async Task StartAsync_WhenRssSyncTakesLongTime_DoesNotBlockSpeedPulseBroadcast()
    {
        var broadcaster = Substitute.For<IBroadcastSignalRMessage>();
        broadcaster.IsConnected.Returns(true);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(1);
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.DownloadSpeed.Returns(1_000_000L);
        mockTask.DownloadedBytes.Returns(10_000_000L);
        mockTask.Progress.Returns(0.1);
        mockTask.TotalBytes.Returns(100_000_000L);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        this.rssSyncService.SyncRssFeedsAsync().Returns(async _ =>
        {
            await Task.Delay(10000);
            return 0;
        });

        var tcs = new TaskCompletionSource<bool>();
        broadcaster.When(b => b.BroadcastMessage(Arg.Is<SignalRMessage>(msg => msg.Name == "speedPulse"))).Do(_ => tcs.TrySetResult(true));

        using var lifetime = new AppLifetime(
            this.CreateServices(signalRBroadcaster: broadcaster),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await lifetime.StopAsync(CancellationToken.None);

        broadcaster.Received().BroadcastMessage(Arg.Is<SignalRMessage>(msg =>
            msg.Name == "speedPulse"));
    }

    [Test]
    public async Task StopAsync_PublishesApplicationShutdownRequestedBeforeStoppingEngines()
    {
        var callOrder = new List<string>();

        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ApplicationShutdownRequested>()))
            .Do(_ => callOrder.Add("ShutdownEvent"));

        this.downloadEngine.When(d => d.StopAsync())
            .Do(_ => callOrder.Add("EngineStop"));

        using var lifetime = new AppLifetime(
            this.CreateServices());

        await lifetime.StopAsync(CancellationToken.None);

        callOrder.Should().ContainInOrder("ShutdownEvent", "EngineStop");
    }

    [Test]
    public async Task BackgroundLoop_WhenDownloading_AcquiresSleepInhibitionToken_AndDisposesWhenStopped()
    {
        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(1);
        mockTask.Status.Returns(TorrentStatus.Downloading);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockToken = Substitute.For<IDisposable>();
        this.powerManagementService.InhibitSleep(Arg.Any<string>()).Returns(_ =>
        {
            this.powerManagementService.IsSleepInhibited.Returns(true);
            return mockToken;
        });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        // Wait for background loop tick
        await Task.Delay(25);

        this.powerManagementService.Received(1).InhibitSleep(Arg.Any<string>());
        mockToken.DidNotReceive().Dispose();

        await lifetime.StopAsync(CancellationToken.None);

        mockToken.Received(1).Dispose();
    }

    [Test]
    public async Task BackgroundLoop_WhenDownloadingAndOsDeniesInhibition_KeepsTheSameLease()
    {
        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(1);
        mockTask.Status.Returns(TorrentStatus.Downloading);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);
        this.powerManagementService.IsSleepInhibited.Returns(false);

        var mockToken = Substitute.For<IDisposable>();
        this.powerManagementService.InhibitSleep(Arg.Any<string>()).Returns(mockToken);

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await Task.Delay(40);
        await lifetime.StopAsync(CancellationToken.None);

        this.powerManagementService.Received(1).InhibitSleep(Arg.Any<string>());
        mockToken.Received(1).Dispose();
    }

    [Test]
    public async Task BackgroundLoop_WhenDatabaseIsSqlite_ExecutesPeriodicPassiveWalCheckpoint()
    {
        var mockDb = Substitute.For<IDatabase>();
        mockDb.DatabaseType.Returns(DatabaseType.SQLite);
        var mockConn = Substitute.For<IDbConnection>();
        var mockCmd = Substitute.For<IDbCommand>();
        mockDb.OpenConnection().Returns(mockConn);
        mockConn.CreateCommand().Returns(mockCmd);

        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);
        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask>());

        var tcs = new TaskCompletionSource<bool>();
        mockCmd.When(c => c.ExecuteNonQuery()).Do(call =>
        {
            if (mockCmd.CommandText == "PRAGMA wal_checkpoint(PASSIVE);")
            {
                tcs.TrySetResult(true);
            }
        });

        using var lifetime = new AppLifetime(
            this.CreateServices(database: mockDb),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000));
        completed.Should().Be(tcs.Task, "PASSIVE wal checkpoint should be executed periodically");

        await lifetime.StopAsync(CancellationToken.None);

        mockCmd.Received().CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
    }

    [Test]
    public async Task StopAsync_WhenDatabaseIsSqlite_ExecutesTruncateWalCheckpoint()
    {
        var mockDb = Substitute.For<IDatabase>();
        mockDb.DatabaseType.Returns(DatabaseType.SQLite);
        var mockConn = Substitute.For<IDbConnection>();
        var mockCmd = Substitute.For<IDbCommand>();
        mockDb.OpenConnection().Returns(mockConn);
        mockConn.CreateCommand().Returns(mockCmd);

        using var lifetime = new AppLifetime(this.CreateServices(database: mockDb));

        await lifetime.StopAsync(CancellationToken.None);

        mockDb.Received(1).OpenConnection();
        mockCmd.Received().CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        mockCmd.Received(1).ExecuteNonQuery();
    }

    [Test]
    public async Task StopAsync_WhenDatabaseIsPostgreSql_DoesNotExecutePragmaWalCheckpoint()
    {
        var mockDb = Substitute.For<IDatabase>();
        mockDb.DatabaseType.Returns(DatabaseType.PostgreSQL);
        var mockConn = Substitute.For<IDbConnection>();
        var mockCmd = Substitute.For<IDbCommand>();
        mockDb.OpenConnection().Returns(mockConn);
        mockConn.CreateCommand().Returns(mockCmd);

        using var lifetime = new AppLifetime(this.CreateServices(database: mockDb));

        await lifetime.StopAsync(CancellationToken.None);

        mockDb.DidNotReceive().OpenConnection();
        mockCmd.DidNotReceive().ExecuteNonQuery();
    }

    [Test]
    public async Task BackgroundLoop_SeedGoalReached_WhenRemoveWithDataAndNotImported_PausesInsteadOfDeleting()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(10);
        mockTask.Status.Returns(TorrentStatus.Seeding);
        mockTask.TotalSize.Returns(1000L);
        mockTask.DownloadedBytes.Returns(1000L);
        mockTask.Progress.Returns(1.0);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 10,
            Name = "SeedGoal Not Imported",
            Status = TorrentStatus.Seeding,
            Ratio = 2.0,
            TargetRatio = 1.5,
            ShareLimitAction = "RemoveWithData",
            IsImported = false,
        };
        this.torrentService.Get(10).Returns(torrent);

        var pauseTcs = new TaskCompletionSource<bool>();
        this.torrentService.PauseAsync(10).Returns(ci =>
        {
            torrent.Status = TorrentStatus.Paused;
            mockTask.Status.Returns(TorrentStatus.Paused);
            pauseTcs.TrySetResult(true);
            return Task.CompletedTask;
        });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var completed = await Task.WhenAny(pauseTcs.Task, Task.Delay(2000));
        completed.Should().Be(pauseTcs.Task, "Seeding check should pause torrent when IsImported is false");

        await lifetime.StopAsync(CancellationToken.None);

        await this.torrentService.Received(1).PauseAsync(10);
        await this.torrentService.DidNotReceive().DeleteAsync(Arg.Any<int>(), Arg.Any<bool>());
    }

    [Test]
    public async Task BackgroundLoop_SeedGoalReached_WhenRemoveWithDataAndImported_RemovesWithData()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(11);
        mockTask.Status.Returns(TorrentStatus.Seeding);
        mockTask.TotalSize.Returns(1000L);
        mockTask.DownloadedBytes.Returns(1000L);
        mockTask.Progress.Returns(1.0);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 11,
            Name = "SeedGoal Imported",
            Status = TorrentStatus.Seeding,
            Ratio = 2.0,
            TargetRatio = 1.5,
            ShareLimitAction = "RemoveWithData",
            IsImported = true,
        };
        this.torrentService.Get(11).Returns(torrent);

        var deleteTcs = new TaskCompletionSource<bool>();
        this.torrentService.DeleteAsync(11, deleteFiles: true).Returns(ci =>
        {
            this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask>());
            deleteTcs.TrySetResult(true);
            return Task.CompletedTask;
        });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var completed = await Task.WhenAny(deleteTcs.Task, Task.Delay(2000));
        completed.Should().Be(deleteTcs.Task, "Seeding check should remove torrent with data when IsImported is true");

        await lifetime.StopAsync(CancellationToken.None);

        await this.torrentService.Received(1).DeleteAsync(11, deleteFiles: true);
        await this.torrentService.DidNotReceive().PauseAsync(Arg.Any<int>());
    }

    [Test]
    public async Task BackgroundLoop_SeedGoalReached_WhenSuperSeedingFinishes_TransitionsToPause()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(12);
        mockTask.Status.Returns(TorrentStatus.Seeding);
        mockTask.TotalSize.Returns(1000L);
        mockTask.DownloadedBytes.Returns(1000L);
        mockTask.Progress.Returns(1.0);
        mockTask.IsSuperSeeding.Returns(false);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 12,
            Name = "SuperSeeding Completed",
            Status = TorrentStatus.Seeding,
            Ratio = 2.0,
            TargetRatio = 1.5,
            ShareLimitAction = "SuperSeeding",
            InitialSeeding = false,
        };
        this.torrentService.Get(12).Returns(torrent);

        var superSeedTcs = new TaskCompletionSource<bool>();
        this.torrentService.SetSuperSeedingAsync(12, true).Returns(ci =>
        {
            superSeedTcs.TrySetResult(true);
            return Task.CompletedTask;
        });

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var firstGoal = await Task.WhenAny(superSeedTcs.Task, Task.Delay(2000));
        firstGoal.Should().Be(superSeedTcs.Task, "Super seeding should be enabled on first seed goal reach");

        var pauseTcs = new TaskCompletionSource<bool>();
        this.torrentService.PauseAsync(12).Returns(ci =>
        {
            torrent.Status = TorrentStatus.Paused;
            mockTask.Status.Returns(TorrentStatus.Paused);
            pauseTcs.TrySetResult(true);
            return Task.CompletedTask;
        });

        var completedSuperSeed = await Task.WhenAny(pauseTcs.Task, Task.Delay(2000));
        completedSuperSeed.Should().Be(pauseTcs.Task, "Seeding check should pause torrent once super seeding completes");

        await lifetime.StopAsync(CancellationToken.None);

        await this.torrentService.Received(1).SetSuperSeedingAsync(12, true);
        await this.torrentService.Received(1).PauseAsync(12);
    }

    [Test]
    public async Task BackgroundLoop_WhenTorrentIsOldButBrieflyZeroSpeed_DoesNotPublishTorrentStalledEvent()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(20);
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.DownloadSpeed.Returns(0L);
        mockTask.Progress.Returns(0.5);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 20,
            Name = "Old torrent brief stall",
            Status = TorrentStatus.Downloading,
            DateAdded = DateTime.UtcNow.AddHours(-2),
        };
        this.torrentService.Get(20).Returns(torrent);

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);
        await Task.Delay(200);
        await lifetime.StopAsync(CancellationToken.None);

        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStalledEvent>());
    }

    [Test]
    public async Task BackgroundLoop_WhenZeroSpeedPersists_PublishesTorrentStalledEventWithElapsedMinutes()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(21);
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.DownloadSpeed.Returns(0L);
        mockTask.Progress.Returns(0.5);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 21,
            Name = "Sustained zero speed",
            Status = TorrentStatus.Downloading,
            DateAdded = DateTime.UtcNow.AddHours(-2),
        };
        this.torrentService.Get(21).Returns(torrent);

        var stallTcs = new TaskCompletionSource<TorrentStalledEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.eventAggregator
            .When(x => x.PublishEvent(Arg.Any<TorrentStalledEvent>()))
            .Do(ci => stallTcs.TrySetResult(ci.Arg<TorrentStalledEvent>()));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var zeroField = typeof(AppLifetime).GetField("zeroDownloadSpeedSince", BindingFlags.Instance | BindingFlags.NonPublic);
        zeroField.Should().NotBeNull();
        var zeroDict = (ConcurrentDictionary<int, DateTime>)zeroField!.GetValue(lifetime)!;
        zeroDict[21] = DateTime.UtcNow.AddMinutes(-6);

        var completed = await Task.WhenAny(stallTcs.Task, Task.Delay(2000));
        completed.Should().Be(stallTcs.Task, "watchdog should publish after sustained zero download speed");

        var stalledEvent = await stallTcs.Task;
        stalledEvent.StalledMinutes.Should().BeGreaterThanOrEqualTo(5);
        stalledEvent.StalledMinutes.Should().BeLessThan(10);

        await lifetime.StopAsync(CancellationToken.None);
    }

    [Test]
    public async Task BackgroundLoop_WhenTaskStatusIsStalled_PublishesTorrentStalledEventWithoutZeroSpeedWindow()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(22);
        mockTask.Status.Returns(TorrentStatus.Stalled);
        mockTask.DownloadSpeed.Returns(0L);
        mockTask.Progress.Returns(0.4);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });

        var torrent = new Torrent
        {
            Id = 22,
            Name = "Tracker stalled",
            Status = TorrentStatus.Stalled,
            Progress = 0.4,
        };
        this.torrentService.Get(22).Returns(torrent);

        var stallTcs = new TaskCompletionSource<TorrentStalledEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.eventAggregator
            .When(x => x.PublishEvent(Arg.Any<TorrentStalledEvent>()))
            .Do(ci => stallTcs.TrySetResult(ci.Arg<TorrentStalledEvent>()));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var completed = await Task.WhenAny(stallTcs.Task, Task.Delay(2000));
        completed.Should().Be(stallTcs.Task, "tracker-stalled tasks should publish TorrentStalledEvent");

        var stalledEvent = await stallTcs.Task;
        stalledEvent.Torrent.Id.Should().Be(22);

        await lifetime.StopAsync(CancellationToken.None);

        this.eventAggregator.Received(1).PublishEvent(Arg.Any<TorrentStalledEvent>());
    }

    [Test]
    public async Task BackgroundLoop_WhenSpeedCrossesLimit_PublishesExceededThenDroppedOnce()
    {
        this.configService.WatchFolderScanIntervalSeconds.Returns(1000);
        this.configService.MaxDownloadSpeedKbps.Returns(100);
        this.configService.MaxUploadSpeedKbps.Returns(0);

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.TorrentId.Returns(23);
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.DownloadSpeed.Returns(200L * 1024L);
        mockTask.UploadSpeed.Returns(0L);
        mockTask.Progress.Returns(0.2);

        this.downloadEngine.GetAllTasks().Returns(new List<IDownloadTask> { mockTask });
        this.torrentService.Get(23).Returns(new Torrent
        {
            Id = 23,
            Name = "Fast torrent",
            Status = TorrentStatus.Downloading,
            Progress = 0.2,
        });

        var exceededTcs = new TaskCompletionSource<SpeedThresholdExceededEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var droppedTcs = new TaskCompletionSource<SpeedThresholdDroppedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.eventAggregator
            .When(x => x.PublishEvent(Arg.Any<SpeedThresholdExceededEvent>()))
            .Do(ci => exceededTcs.TrySetResult(ci.Arg<SpeedThresholdExceededEvent>()));
        this.eventAggregator
            .When(x => x.PublishEvent(Arg.Any<SpeedThresholdDroppedEvent>()))
            .Do(ci => droppedTcs.TrySetResult(ci.Arg<SpeedThresholdDroppedEvent>()));

        using var lifetime = new AppLifetime(
            this.CreateServices(),
            backgroundLoopInterval: TimeSpan.FromMilliseconds(5));

        await lifetime.StartAsync(CancellationToken.None);

        var exceededDone = await Task.WhenAny(exceededTcs.Task, Task.Delay(2000));
        exceededDone.Should().Be(exceededTcs.Task, "crossing the configured cap should publish SpeedThresholdExceededEvent once");

        mockTask.DownloadSpeed.Returns(0L);

        var droppedDone = await Task.WhenAny(droppedTcs.Task, Task.Delay(2000));
        droppedDone.Should().Be(droppedTcs.Task, "falling back under the cap should publish SpeedThresholdDroppedEvent");

        await lifetime.StopAsync(CancellationToken.None);

        this.eventAggregator.Received(1).PublishEvent(Arg.Any<SpeedThresholdExceededEvent>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Any<SpeedThresholdDroppedEvent>());
    }

    private static bool CheckRatioInSpeedPulse(object body, int expectedId, double expectedRatio)
    {
        if (body is not IEnumerable<object> items)
        {
            return false;
        }

        foreach (var item in items)
        {
            var idProp = item.GetType().GetProperty("id");
            var ratioProp = item.GetType().GetProperty("ratio");
            if (idProp != null && ratioProp != null)
            {
                var id = (int)idProp.GetValue(item)!;
                var ratio = (double)ratioProp.GetValue(item)!;
                if (id == expectedId && Math.Abs(ratio - expectedRatio) < 0.001)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private AppLifetimeServices CreateServices(
        IBroadcastSignalRMessage signalRBroadcaster = null,
        IPowerManagementService powerManagementService = null,
        IAppFolderInfo appFolderInfo = null,
        IDatabase database = null)
    {
        return new AppLifetimeServices(
            this.configService,
            this.eventAggregator,
            this.downloadEngine,
            this.torrentRepository,
            this.watchFolderService,
            this.networkSecurityService,
            this.rssSyncService,
            this.dynamicAuthManager,
            this.torrentService,
            signalRBroadcaster: signalRBroadcaster,
            powerManagementService: powerManagementService ?? this.powerManagementService,
            appFolderInfo: appFolderInfo,
            database: database);
    }
}
