// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NUnit.Framework;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Torrents;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class DynamicDownloadEngineProxyTest
{
    private ITorrentEngine monoTorrentEngine = null!;
    private ITorrentEngine libTorrentEngine = null!;
    private ITorrentEngine transmissionEngine = null!;
    private IConfigService configService = null!;
    private ITorrentRepository torrentRepository = null!;
    private IEventAggregator eventAggregator = null!;
    private DynamicDownloadEngineProxy proxy = null!;

    [SetUp]
    public void SetUp()
    {
        this.monoTorrentEngine = Substitute.For<ITorrentEngine>();
        this.monoTorrentEngine.EngineId.Returns("MonoTorrent");
        this.monoTorrentEngine.DisplayName.Returns("MonoTorrent (Pure .NET)");
        this.monoTorrentEngine.ProtocolName.Returns("BitTorrent");
        this.monoTorrentEngine.IsAvailable.Returns(true);
        this.monoTorrentEngine.ActiveVersion.Returns("3.0.2");
        this.monoTorrentEngine.SupportedVersions.Returns(new[] { "3.0.2" });
        this.monoTorrentEngine.ProbeHealthAsync().Returns(Task.FromResult(new EngineHealthCheckResult { IsHealthy = true, StatusMessage = "OK" }));

        this.libTorrentEngine = Substitute.For<ITorrentEngine>();
        this.libTorrentEngine.EngineId.Returns("LibTorrent");
        this.libTorrentEngine.DisplayName.Returns("libtorrent (Rasterbar C++)");
        this.libTorrentEngine.ProtocolName.Returns("BitTorrent");
        this.libTorrentEngine.IsAvailable.Returns(true);
        this.libTorrentEngine.ActiveVersion.Returns("2.1.1");
        this.libTorrentEngine.SupportedVersions.Returns(new[] { "1.2.20", "2.1.1" });
        this.libTorrentEngine.ProbeHealthAsync().Returns(Task.FromResult(new EngineHealthCheckResult { IsHealthy = true, StatusMessage = "OK" }));

        this.transmissionEngine = Substitute.For<ITorrentEngine>();
        this.transmissionEngine.EngineId.Returns("Transmission");
        this.transmissionEngine.DisplayName.Returns("Transmission Daemon (Sidecar)");
        this.transmissionEngine.ProtocolName.Returns("BitTorrent");
        this.transmissionEngine.IsAvailable.Returns(true);
        this.transmissionEngine.ActiveVersion.Returns("4.0.5");
        this.transmissionEngine.SupportedVersions.Returns(new[] { "4.0.5" });
        this.transmissionEngine.ProbeHealthAsync().Returns(Task.FromResult(new EngineHealthCheckResult { IsHealthy = true, StatusMessage = "OK" }));

        this.configService = Substitute.For<IConfigService>();
        this.configService.ActiveTorrentEngine.Returns("MonoTorrent");

        this.torrentRepository = Substitute.For<ITorrentRepository>();
        this.torrentRepository.All().Returns(new List<Torrent>
        {
            new() { Id = 1, Name = "Ubuntu ISO", InfoHash = "0123456789ABCDEF0123456789ABCDEF01234567", Status = TorrentStatus.Downloading },
            new() { Id = 2, Name = "Debian ISO", InfoHash = "FEDCBA9876543210FEDCBA9876543210FEDCBA98", Status = TorrentStatus.Paused },
        });

        this.eventAggregator = Substitute.For<IEventAggregator>();

        var engines = new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine, this.transmissionEngine };

        this.proxy = new DynamicDownloadEngineProxy(
            engines,
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
    }

    [TearDown]
    public void TearDown()
    {
        this.proxy?.Dispose();
    }

    [Test]
    public void Constructor_InitializesWithConfiguredEngine()
    {
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
        this.proxy.ActiveEngine.Should().BeSameAs(this.monoTorrentEngine);
        this.proxy.ProtocolName.Should().Be("BitTorrent");
    }

    [Test]
    public async Task ProbeHealthAsync_WhenNoActiveEngine_ReturnsUnhealthy()
    {
        var field = typeof(DynamicDownloadEngineProxy).GetField("activeEngine", BindingFlags.Instance | BindingFlags.NonPublic);
        field.Should().NotBeNull();
        field!.SetValue(this.proxy, null);

        var result = await this.proxy.ProbeHealthAsync();

        result.IsHealthy.Should().BeFalse();
        result.StatusMessage.Should().Contain("not active");
    }

    [Test]
    public void Constructor_WhenConfiguredEngineUnavailable_FallsBackToAvailableEngine()
    {
        var configSvc = Substitute.For<IConfigService>();
        configSvc.ActiveTorrentEngine.Returns("Transmission");

        this.transmissionEngine.IsAvailable.Returns(false);

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.transmissionEngine, this.monoTorrentEngine },
            configSvc,
            this.torrentRepository,
            this.eventAggregator);

        testProxy.ActiveEngineId.Should().Be("MonoTorrent");
        testProxy.ActiveEngine.Should().BeSameAs(this.monoTorrentEngine);
    }

    [Test]
    public void GetEngines_ReturnsAllRegisteredEngines()
    {
        var engines = this.proxy.GetEngines().ToList();
        engines.Should().HaveCount(3);
        engines.Select(e => e.EngineId).Should().Contain(new[] { "MonoTorrent", "LibTorrent", "Transmission" });
    }

    [Test]
    public void GetEngine_WithValidId_ReturnsMatchingEngine()
    {
        var engine = this.proxy.GetEngine("libtorrent");
        engine.Should().NotBeNull();
        engine!.EngineId.Should().Be("LibTorrent");
    }

    [Test]
    public void GetEngine_WithInvalidId_ReturnsNull()
    {
        var engine = this.proxy.GetEngine("NonExistentEngine");
        engine.Should().BeNull();
    }

    [Test]
    public async Task ProbeEngineAsync_WithValidEngine_ReturnsHealthResult()
    {
        var probe = await this.proxy.ProbeEngineAsync("LibTorrent");
        probe.Should().NotBeNull();
        probe.IsHealthy.Should().BeTrue();
        probe.StatusMessage.Should().Be("OK");
    }

    [Test]
    public async Task ProbeEngineAsync_WithInvalidEngine_ReturnsUnhealthy()
    {
        var probe = await this.proxy.ProbeEngineAsync("InvalidEngine");
        probe.Should().NotBeNull();
        probe.IsHealthy.Should().BeFalse();
        probe.StatusMessage.Should().Contain("not recognized");
    }

    [Test]
    public async Task ProbeEngineAsync_WithVersion_CallsProbeVersionHealthAsync()
    {
        this.libTorrentEngine.ProbeVersionHealthAsync("1.2.19")
            .Returns(Task.FromResult(new EngineHealthCheckResult { IsHealthy = true, StatusMessage = "v1 ok" }));

        var probe = await this.proxy.ProbeEngineAsync("LibTorrent", "1.2.19");

        probe.StatusMessage.Should().Be("v1 ok");
        await this.libTorrentEngine.Received(1).ProbeVersionHealthAsync("1.2.19");
        await this.libTorrentEngine.DidNotReceive().ProbeHealthAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_SwitchesActiveEngineAndMigratesTorrents()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        var result = await this.proxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        result.PreviousEngine.Should().Be("MonoTorrent");
        result.ActiveEngine.Should().Be("LibTorrent");
        result.TorrentsMigrated.Should().Be(2);

        this.proxy.ActiveEngineId.Should().Be("LibTorrent");
        this.proxy.ActiveEngine.Should().BeSameAs(this.libTorrentEngine);

        await this.monoTorrentEngine.Received(1).StopAsync();
        await this.libTorrentEngine.Received(1).StartAsync();
        await this.libTorrentEngine.Received(2).AddTorrentAsync(Arg.Any<Torrent>(), null, Arg.Any<string>());
        await this.libTorrentEngine.Received(1).PauseTorrentAsync(2);

        this.configService.Received(1).SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d => (string)d["ActiveTorrentEngine"] == "LibTorrent"));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentEngineSwitchedEvent>(e => e.PreviousEngine == "MonoTorrent" && e.NewEngine == "LibTorrent" && e.TorrentsMigrated == 2));
    }

    [Test]
    public async Task SwitchEngineAsync_DoesNotPauseQueuedOrStalledTorrentsDuringRehydration()
    {
        this.torrentRepository.All().Returns(new List<Torrent>
        {
            new() { Id = 10, Name = "Queued", InfoHash = "0123456789ABCDEF0123456789ABCDEF01234567", Status = TorrentStatus.Queued },
            new() { Id = 11, Name = "Stalled", InfoHash = "FEDCBA9876543210FEDCBA9876543210FEDCBA98", Status = TorrentStatus.Stalled },
            new() { Id = 12, Name = "Paused", InfoHash = "ABCDEF0123456789ABCDEF0123456789ABCDEF01", Status = TorrentStatus.Paused },
        });

        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        var result = await this.proxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        result.TorrentsMigrated.Should().Be(3);
        await this.libTorrentEngine.Received(3).AddTorrentAsync(Arg.Any<Torrent>(), null, Arg.Any<string>());
        await this.libTorrentEngine.Received(1).PauseTorrentAsync(12);
        await this.libTorrentEngine.DidNotReceive().PauseTorrentAsync(10);
        await this.libTorrentEngine.DidNotReceive().PauseTorrentAsync(11);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenTargetAlreadyActive_ReturnsSuccessWithoutWork()
    {
        var result = await this.proxy.SwitchEngineAsync("MonoTorrent");

        result.Success.Should().BeTrue();
        result.ActiveEngine.Should().Be("MonoTorrent");
        result.TorrentsMigrated.Should().Be(0);

        await this.monoTorrentEngine.DidNotReceive().StopAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_WithUnknownEngine_ReturnsFailure()
    {
        var result = await this.proxy.SwitchEngineAsync("UnknownEngine");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not registered");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
    }

    [Test]
    public async Task SwitchEngineAsync_WhenTargetUnavailable_AbortsSwitch()
    {
        this.libTorrentEngine.IsAvailable.Returns(false);

        var result = await this.proxy.SwitchEngineAsync("LibTorrent");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not available");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
        await this.monoTorrentEngine.DidNotReceive().StopAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_WhenTargetUnhealthy_AbortsSwitch()
    {
        this.libTorrentEngine.ProbeHealthAsync().Returns(Task.FromResult(new EngineHealthCheckResult
        {
            IsHealthy = false,
            StatusMessage = "Missing native shared library",
        }));

        var result = await this.proxy.SwitchEngineAsync("LibTorrent");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("health check failed");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
        await this.monoTorrentEngine.DidNotReceive().StopAsync();
    }

    [Test]
    public async Task Delegation_ForwardsCallsToActiveEngine()
    {
        await this.proxy.StartAsync();
        await this.monoTorrentEngine.Received(1).StartAsync();

        await this.proxy.StopAsync();
        await this.monoTorrentEngine.Received(1).StopAsync();

        var torrent = new Torrent { Id = 10, InfoHash = "HASH" };
        await this.proxy.AddTorrentAsync(torrent, null, "magnet:?");
        await this.monoTorrentEngine.Received(1).AddTorrentAsync(torrent, null, "magnet:?");

        await this.proxy.PauseTorrentAsync(10);
        await this.monoTorrentEngine.Received(1).PauseTorrentAsync(10);

        await this.proxy.ResumeTorrentAsync(10);
        await this.monoTorrentEngine.Received(1).ResumeTorrentAsync(10);

        await this.proxy.ForceRecheckAsync(10);
        await this.monoTorrentEngine.Received(1).ForceRecheckAsync(10);

        await this.proxy.ForceAnnounceAsync(10);
        await this.monoTorrentEngine.Received(1).ForceAnnounceAsync(10);

        await this.proxy.RemoveTorrentAsync(10, true);
        await this.monoTorrentEngine.Received(1).RemoveTorrentAsync(10, true);

        await this.proxy.RenameFileAsync(10, "old.mkv", "new.mkv");
        await this.monoTorrentEngine.Received(1).RenameFileAsync(10, "old.mkv", "new.mkv");

        await this.proxy.RenameFolderAsync(10, "old_folder", "new_folder");
        await this.monoTorrentEngine.Received(1).RenameFolderAsync(10, "old_folder", "new_folder");

        await this.proxy.SetTorrentPrivateStatusAsync(10, true);
        await this.monoTorrentEngine.Received(1).SetTorrentPrivateStatusAsync(10, true);

        await this.proxy.SetSuperSeedingAsync(10, true);
        await this.monoTorrentEngine.Received(1).SetSuperSeedingAsync(10, true);

        await this.proxy.SetSequentialDownloadAsync(10, true);
        await this.monoTorrentEngine.Received(1).SetSequentialDownloadAsync(10, true);

        await ((IDownloadEngine)this.proxy).SetTorrentCategoryAsync(10, "movies");
        await this.monoTorrentEngine.Received(1).SetTorrentCategoryAsync(10, "movies");

        await ((IDownloadEngine)this.proxy).SetTorrentCategoryAsync(10, string.Empty);
        await this.monoTorrentEngine.Received(1).SetTorrentCategoryAsync(10, string.Empty);

        await this.proxy.MoveTorrentFilesAsync(10, "/new/save/path", false);
        await this.monoTorrentEngine.Received(1).MoveTorrentFilesAsync(10, "/new/save/path", false);

        await this.proxy.ProbeHealthAsync();
        await this.monoTorrentEngine.Received(1).ProbeHealthAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_WhenTargetStartFails_RollsBackAndRestartsPreviousEngine()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        this.libTorrentEngine.StartAsync().ThrowsAsync(new InvalidOperationException("Failed to bind port"));

        var result = await this.proxy.SwitchEngineAsync("LibTorrent");

        result.Success.Should().BeFalse();
        result.PreviousEngine.Should().Be("MonoTorrent");
        result.ActiveEngine.Should().Be("MonoTorrent");
        result.Error.Should().Contain("Hot-swap failed");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");

        await this.monoTorrentEngine.Received(1).StopAsync();
        await this.libTorrentEngine.Received(1).StartAsync();
        await this.libTorrentEngine.Received(1).StopAsync();
        await this.monoTorrentEngine.Received(1).StartAsync();
        await this.monoTorrentEngine.Received(2).AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>());
        await this.monoTorrentEngine.Received(1).PauseTorrentAsync(2);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenRollbackOccurs_RehydratesTorrentsIntoRestartedPreviousEngineWithSettings()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        this.libTorrentEngine.StartAsync().ThrowsAsync(new InvalidOperationException("Target initialization failed"));

        var torrent = new Torrent
        {
            Id = 42,
            Name = "Rollback Torrent",
            InfoHash = "1234567890123456789012345678901234567890",
            Status = TorrentStatus.Seeding,
            Progress = 1.0,
            DownloadLimit = 3000,
            UploadLimit = 1500,
            InitialSeeding = true,
            IsPrivate = true,
            SequentialDownload = true,
            FirstLastPiecePriority = true,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });
        this.monoTorrentEngine.Capabilities.Returns(new TorrentEngineCapabilities
        {
            SupportsSequentialDownload = true,
        });

        var result = await this.proxy.SwitchEngineAsync("LibTorrent");

        result.Success.Should().BeFalse();
        result.ActiveEngine.Should().Be("MonoTorrent");

        await this.monoTorrentEngine.Received(1).StartAsync();
        await this.monoTorrentEngine.Received(1).AddTorrentAsync(Arg.Is<Torrent>(t => t.Id == 42), null, Arg.Any<string>());
        await this.monoTorrentEngine.Received(1).SetTorrentRateLimitsAsync(42, 3000, 1500);
        await this.monoTorrentEngine.Received(1).SetSuperSeedingAsync(42, true);
        await this.monoTorrentEngine.Received(1).SetTorrentPrivateStatusAsync(42, true);
        await this.monoTorrentEngine.Received(1).SetSequentialDownloadAsync(42, true);
        await this.monoTorrentEngine.Received(1).SetFirstLastPiecePriorityAsync(42, true);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_LoadsCachedTorrentBytesFromDisk()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "leecharr-test-" + Guid.NewGuid().ToString("N"));
        var torrentsDir = Path.Combine(tempDir, "Torrents");
        Directory.CreateDirectory(torrentsDir);

        try
        {
            var expectedBytes = new byte[] { 0x64, 0x31, 0x30, 0x65 };
            var hash = "0123456789abcdef0123456789abcdef01234567";
            var filePath = Path.Combine(torrentsDir, $"{hash}.torrent");
            await File.WriteAllBytesAsync(filePath, expectedBytes);

            var appFolderInfo = Substitute.For<IAppFolderInfo>();
            appFolderInfo.AppDataFolder.Returns(tempDir);

            using var testProxy = new DynamicDownloadEngineProxy(
                new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
                this.configService,
                this.torrentRepository,
                this.eventAggregator,
                appFolderInfo: appFolderInfo);
            await testProxy.StartAsync();

            var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

            result.Success.Should().BeTrue();
            result.TorrentsMigrated.Should().Be(2);

            await this.libTorrentEngine.Received(1).AddTorrentAsync(
                Arg.Is<Torrent>(t => t.Id == 1),
                Arg.Is<byte[]>(b => b != null && b.SequenceEqual(expectedBytes)),
                Arg.Any<string>());

            await this.libTorrentEngine.Received(1).AddTorrentAsync(
                Arg.Is<Torrent>(t => t.Id == 2),
                null,
                Arg.Any<string>());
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
    public async Task SwitchEngineAsync_WhenPreservingTransfers_ReappliesLimitsSuperSeedingPrivateStatusAndTrackers()
    {
        var torrent = new Torrent
        {
            Id = 42,
            Name = "Special ISO",
            InfoHash = "1111222233334444555566667777888899990000",
            Status = TorrentStatus.Seeding,
            Progress = 1.0,
            DownloadLimit = 5000,
            UploadLimit = 2000,
            InitialSeeding = true,
            IsPrivate = true,
            TrackerUrl = "http://tracker1.com/announce",
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        var trackerRepo = Substitute.For<NzbDrone.Core.Trackers.ITrackerEntryRepository>();
        trackerRepo.GetByTorrentId(42).Returns(new List<NzbDrone.Core.Trackers.TrackerEntry>
        {
            new() { TorrentId = 42, Url = "http://tracker1.com/announce" },
            new() { TorrentId = 42, Url = "http://tracker2.com/announce" },
        });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator,
            trackerEntryRepository: trackerRepo);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.Received(1).SetTorrentRateLimitsAsync(42, 5000, 2000);
        await this.libTorrentEngine.Received(1).SetSuperSeedingAsync(42, true);
        await this.libTorrentEngine.Received(1).SetTorrentPrivateStatusAsync(42, true);
        await this.libTorrentEngine.Received(1).AddTrackersAsync(42, Arg.Is<List<string>>(list => list.Contains("http://tracker2.com/announce")));
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_DoesNotReapplySuperSeedingOnIncompleteTorrents()
    {
        var incompleteTorrent = new Torrent
        {
            Id = 99,
            Name = "Incomplete ISO",
            InfoHash = "9999222233334444555566667777888899990000",
            Status = TorrentStatus.Downloading,
            Progress = 0.5,
            InitialSeeding = true,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { incompleteTorrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.DidNotReceive().SetSuperSeedingAsync(99, true);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_PausesNonActiveStates()
    {
        var torrents = new List<Torrent>
        {
            new() { Id = 101, Name = "Queued Torrent", InfoHash = "A1", Status = TorrentStatus.Queued },
            new() { Id = 102, Name = "Error Torrent", InfoHash = "A2", Status = TorrentStatus.Error },
            new() { Id = 103, Name = "Stalled Torrent", InfoHash = "A3", Status = TorrentStatus.Stalled },
            new() { Id = 104, Name = "Active Torrent", InfoHash = "A4", Status = TorrentStatus.Downloading },
        };

        this.torrentRepository.All().Returns(torrents);

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.Received(1).PauseTorrentAsync(102);
        await this.libTorrentEngine.DidNotReceive().PauseTorrentAsync(101);
        await this.libTorrentEngine.DidNotReceive().PauseTorrentAsync(103);
        await this.libTorrentEngine.DidNotReceive().PauseTorrentAsync(104);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_ReappliesNonNormalFilePriorities()
    {
        var torrent = new Torrent
        {
            Id = 55,
            Name = "Multi-file Torrent",
            InfoHash = "5555555555555555555555555555555555555555",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        var fileRepo = Substitute.For<ITorrentFileRepository>();
        fileRepo.GetByTorrentId(55).Returns(new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 55, Path = "file_skipped.txt", Priority = 0 },
            new() { Id = 2, TorrentId = 55, Path = "file_low.txt", Priority = 1 },
            new() { Id = 3, TorrentId = 55, Path = "file_normal.txt", Priority = 3 },
            new() { Id = 4, TorrentId = 55, Path = "file_high.txt", Priority = 4 },
        });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator,
            torrentFileRepository: fileRepo);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.Received(1).SetFilePriorityAsync(55, "file_skipped.txt", 0);
        await this.libTorrentEngine.Received(1).SetFilePriorityAsync(55, "file_low.txt", 1);
        await this.libTorrentEngine.DidNotReceive().SetFilePriorityAsync(55, "file_normal.txt", 3);
        await this.libTorrentEngine.Received(1).SetFilePriorityAsync(55, "file_high.txt", 4);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenProbeHealthTimesOut_AbortsSwitchWithTimeoutError()
    {
        var hangingTcs = new TaskCompletionSource<EngineHealthCheckResult>();
        this.libTorrentEngine.ProbeHealthAsync().Returns(hangingTcs.Task);

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent");

        // Wait a bit to ensure timeout happens
        var result = await switchTask;

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("timed out");
        result.ActiveEngine.Should().Be("MonoTorrent");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
    }

    [Test]
    public async Task SwitchEngineAsync_IncomingOperationsDuringMigration_DirectToTargetEngine()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        var targetEngineStartTcs = new TaskCompletionSource();
        this.libTorrentEngine.StartAsync().Returns(async _ =>
        {
            await targetEngineStartTcs.Task;
        });

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent");

        // While target engine is starting, call AddTorrentAsync and PauseTorrentAsync
        var torrent = new Torrent { Id = 99, InfoHash = "NEW_TORRENT" };
        var addTorrentTask = this.proxy.AddTorrentAsync(torrent, null, "magnet:?");
        var pauseTorrentTask = this.proxy.PauseTorrentAsync(99);

        // Before targetEngine finishes starting, addTorrentTask and pauseTorrentTask should be pending
        addTorrentTask.IsCompleted.Should().BeFalse();
        pauseTorrentTask.IsCompleted.Should().BeFalse();

        // Complete target engine start
        targetEngineStartTcs.SetResult();

        await switchTask;
        await addTorrentTask;
        await pauseTorrentTask;

        // Target engine (newly started) should receive the queued operations, not the stopped MonoTorrent engine
        await this.libTorrentEngine.Received(1).AddTorrentAsync(torrent, null, "magnet:?");
        await this.libTorrentEngine.Received(1).PauseTorrentAsync(99);
    }

    [Test]
    public async Task Handle_ConfigSavedEvent_WhenEngineChangedInConfig_TriggersSwitch()
    {
        this.configService.ActiveTorrentEngine.Returns("LibTorrent");

        this.proxy.Handle(new ConfigSavedEvent());

        await Task.Delay(100);

        this.proxy.ActiveEngineId.Should().Be("LibTorrent");
    }

    [Test]
    public async Task Handle_ConfigSavedEvent_WhenEngineUnchanged_AppliesSessionLimits()
    {
        var engine = Substitute.For<ITorrentEngine, IConfiguredSessionLimits>();
        engine.EngineId.Returns("MonoTorrent");
        engine.DisplayName.Returns("MonoTorrent");
        engine.IsAvailable.Returns(true);
        engine.ActiveVersion.Returns("3.0.2");
        ((IConfiguredSessionLimits)engine).ApplyConfiguredSessionAsync().Returns(Task.CompletedTask);

        this.configService.ActiveTorrentEngine.Returns("MonoTorrent");

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { engine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);

        testProxy.Handle(new ConfigSavedEvent());

        await Task.Delay(300);

        await ((IConfiguredSessionLimits)engine).Received(1).ApplyConfiguredSessionAsync();
    }

    [Test]
    public async Task Handle_ConfigSavedEvent_AppliesSessionOnEveryEngine()
    {
        ITorrentEngine Mono(string id)
        {
            var engine = Substitute.For<ITorrentEngine, IConfiguredSessionLimits>();
            engine.EngineId.Returns(id);
            engine.DisplayName.Returns(id);
            engine.IsAvailable.Returns(true);
            engine.ActiveVersion.Returns("1");
            ((IConfiguredSessionLimits)engine).ApplyConfiguredSessionAsync().Returns(Task.CompletedTask);
            return engine;
        }

        var mono = Mono("MonoTorrent");
        var lib = Mono("LibTorrent");
        var transmission = Mono("Transmission");
        this.configService.ActiveTorrentEngine.Returns("LibTorrent");

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { mono, lib, transmission },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);

        testProxy.Handle(new ConfigSavedEvent());

        await Task.Delay(300);

        await ((IConfiguredSessionLimits)mono).Received(1).ApplyConfiguredSessionAsync();
        await ((IConfiguredSessionLimits)lib).Received(1).ApplyConfiguredSessionAsync();
        await ((IConfiguredSessionLimits)transmission).Received(1).ApplyConfiguredSessionAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_AppliesSequentialDownload_WhenTorrentHasSequentialDownloadAndEngineSupportsIt()
    {
        this.libTorrentEngine.Capabilities.Returns(new TorrentEngineCapabilities
        {
            SupportsSequentialDownload = true,
        });

        var torrent = new Torrent
        {
            Id = 55,
            Name = "Sequential ISO",
            InfoHash = "5555555555555555555555555555555555555555",
            Status = TorrentStatus.Downloading,
            SequentialDownload = true,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.Received(1).SetSequentialDownloadAsync(55, true);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_DoesNotApplySequentialDownload_WhenTorrentSequentialDownloadIsFalse()
    {
        this.libTorrentEngine.Capabilities.Returns(new TorrentEngineCapabilities
        {
            SupportsSequentialDownload = true,
        });

        var torrent = new Torrent
        {
            Id = 56,
            Name = "Standard ISO",
            InfoHash = "6666666666666666666666666666666666666666",
            Status = TorrentStatus.Downloading,
            SequentialDownload = false,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.DidNotReceive().SetSequentialDownloadAsync(Arg.Any<int>(), Arg.Any<bool>());
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_DoesNotApplySequentialDownload_WhenTargetEngineDoesNotSupportSequential()
    {
        this.libTorrentEngine.Capabilities.Returns(new TorrentEngineCapabilities
        {
            SupportsSequentialDownload = false,
        });

        var torrent = new Torrent
        {
            Id = 57,
            Name = "Sequential Unsupported ISO",
            InfoHash = "7777777777777777777777777777777777777777",
            Status = TorrentStatus.Downloading,
            SequentialDownload = true,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.DidNotReceive().SetSequentialDownloadAsync(Arg.Any<int>(), Arg.Any<bool>());
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_AppliesFirstLastPiecePriority_WhenTorrentHasFirstLastPiecePriority()
    {
        var torrent = new Torrent
        {
            Id = 58,
            Name = "First Last ISO",
            InfoHash = "8888888888888888888888888888888888888888",
            Status = TorrentStatus.Downloading,
            FirstLastPiecePriority = true,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.Received(1).SetFirstLastPiecePriorityAsync(58, true);
    }

    [Test]
    public async Task SwitchEngineAsync_WhenPreservingTransfers_DoesNotApplyFirstLastPiecePriority_WhenTorrentFirstLastPiecePriorityIsFalse()
    {
        var torrent = new Torrent
        {
            Id = 59,
            Name = "Standard ISO",
            InfoHash = "9999999999999999999999999999999999999999",
            Status = TorrentStatus.Downloading,
            FirstLastPiecePriority = false,
        };

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });

        using var testProxy = new DynamicDownloadEngineProxy(
            new List<ITorrentEngine> { this.monoTorrentEngine, this.libTorrentEngine },
            this.configService,
            this.torrentRepository,
            this.eventAggregator);
        await testProxy.StartAsync();

        var result = await testProxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        await this.libTorrentEngine.DidNotReceive().SetFirstLastPiecePriorityAsync(Arg.Any<int>(), Arg.Any<bool>());
    }

    [Test]
    public async Task SwitchEngineAsync_WhenProxyNotRunning_DoesNotStartTargetEngineOrRehydrateTorrents()
    {
        this.proxy.IsRunning.Should().BeFalse();

        var result = await this.proxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        result.Success.Should().BeTrue();
        result.PreviousEngine.Should().Be("MonoTorrent");
        result.ActiveEngine.Should().Be("LibTorrent");
        result.TorrentsMigrated.Should().Be(0);

        this.proxy.ActiveEngineId.Should().Be("LibTorrent");
        this.proxy.ActiveEngine.Should().BeSameAs(this.libTorrentEngine);

        await this.monoTorrentEngine.DidNotReceive().StopAsync();
        await this.libTorrentEngine.DidNotReceive().StartAsync();
        await this.libTorrentEngine.DidNotReceive().AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>());
    }

    [Test]
    public async Task SwitchEngineAsync_WhenRollbackOccursWhileProxyStopped_DoesNotResurrectPreviousEngine()
    {
        this.proxy.IsRunning.Should().BeFalse();
        this.configService.When(x => x.SaveConfigDictionary(Arg.Any<Dictionary<string, object>>())).Do(_ => throw new InvalidOperationException("Config write failure"));

        var result = await this.proxy.SwitchEngineAsync("LibTorrent");

        result.Success.Should().BeFalse();
        result.ActiveEngine.Should().Be("MonoTorrent");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");

        await this.monoTorrentEngine.DidNotReceive().StopAsync();
        await this.monoTorrentEngine.DidNotReceive().StartAsync();
    }

    [Test]
    public async Task StartAsync_And_StopAsync_AcquiresSwitchLock_AndTracksRunningState()
    {
        this.proxy.IsRunning.Should().BeFalse();

        await this.proxy.StartAsync();
        this.proxy.IsRunning.Should().BeTrue();
        await this.monoTorrentEngine.Received(1).StartAsync();

        await this.proxy.StopAsync();
        this.proxy.IsRunning.Should().BeFalse();
        await this.monoTorrentEngine.Received(1).StopAsync();
    }

    [Test]
    public async Task StopAsync_WhenSwitchInProgress_WaitsForSwitchToComplete()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        var startDelayTcs = new TaskCompletionSource();
        this.libTorrentEngine.StartAsync().Returns(async _ =>
        {
            await startDelayTcs.Task;
        });

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent");
        var stopTask = this.proxy.StopAsync();

        startDelayTcs.SetResult();

        var result = await switchTask;
        await stopTask;

        result.Success.Should().BeTrue();
        this.proxy.IsRunning.Should().BeFalse();
        this.proxy.ActiveEngineId.Should().Be("LibTorrent");

        await this.libTorrentEngine.Received(1).StartAsync();
        await this.libTorrentEngine.Received(1).StopAsync();
        await this.monoTorrentEngine.DidNotReceive().StartAsync();
    }

    [Test]
    public async Task SwitchEngineAsync_DuringMigration_SynchronousQueriesRouteToPreviousEngineUntilRehydrationFinishes()
    {
        await this.proxy.StartAsync();

        var monoTask = Substitute.For<IDownloadTask>();
        monoTask.TorrentId.Returns(1);
        this.monoTorrentEngine.GetTask(1).Returns(monoTask);
        this.monoTorrentEngine.GetAllTasks().Returns(new[] { monoTask });

        var libTask = Substitute.For<IDownloadTask>();
        libTask.TorrentId.Returns(1);
        this.libTorrentEngine.GetTask(1).Returns(libTask);
        this.libTorrentEngine.GetAllTasks().Returns(new[] { libTask });

        var rehydrationBlocker = new TaskCompletionSource();
        this.libTorrentEngine.AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>()).Returns(async _ =>
        {
            await rehydrationBlocker.Task;
            return libTask;
        });

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        // During migration (while target engine is starting/rehydrating), synchronous queries should route to previous engine
        this.proxy.GetTask(1).Should().BeSameAs(monoTask);
        this.proxy.GetAllTasks().Should().ContainSingle().Which.Should().BeSameAs(monoTask);
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");

        // Allow rehydration to complete
        rehydrationBlocker.SetResult();
        var result = await switchTask;

        result.Success.Should().BeTrue();
        this.proxy.ActiveEngineId.Should().Be("LibTorrent");
        this.proxy.GetTask(1).Should().BeSameAs(libTask);
        this.proxy.GetAllTasks().Should().ContainSingle().Which.Should().BeSameAs(libTask);
    }

    [Test]
    public async Task SwitchEngineAsync_DuringRollback_SynchronousQueriesRouteToPreviousEngineNotFaultedEngine()
    {
        await this.proxy.StartAsync();

        var monoTask = Substitute.For<IDownloadTask>();
        monoTask.TorrentId.Returns(1);
        this.monoTorrentEngine.GetTask(1).Returns(monoTask);
        this.monoTorrentEngine.GetAllTasks().Returns(new[] { monoTask });

        this.libTorrentEngine.GetTask(1).Returns((IDownloadTask)null!);
        this.libTorrentEngine.GetAllTasks().Returns(Enumerable.Empty<IDownloadTask>());

        // Target engine fails during startup
        this.libTorrentEngine.StartAsync().ThrowsAsync(new InvalidOperationException("Port binding failure"));

        var rollbackBlocker = new TaskCompletionSource();
        this.monoTorrentEngine.StartAsync().Returns(async _ =>
        {
            await rollbackBlocker.Task;
        });

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent");

        // While rollback is in progress, synchronous queries should route to previous engine, never to faulted engine
        this.proxy.GetTask(1).Should().BeSameAs(monoTask);
        this.proxy.GetAllTasks().Should().ContainSingle().Which.Should().BeSameAs(monoTask);

        rollbackBlocker.SetResult();
        var result = await switchTask;

        result.Success.Should().BeFalse();
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");
        this.proxy.GetTask(1).Should().BeSameAs(monoTask);
    }

    [Test]
    public async Task SwitchEngineAsync_IncomingOperationsDuringMigration_WaitUntilRehydrationFinishes()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.ClearReceivedCalls();

        var rehydrationBlocker = new TaskCompletionSource();
        this.libTorrentEngine.AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>()).Returns(async _ =>
        {
            await rehydrationBlocker.Task;
            return Substitute.For<IDownloadTask>();
        });

        var switchTask = this.proxy.SwitchEngineAsync("LibTorrent", preserveTransfers: true);

        // Queue an operation during migration
        var pauseTask = this.proxy.PauseTorrentAsync(1);

        // While rehydration is in progress, the operation should NOT be completed
        pauseTask.IsCompleted.Should().BeFalse();

        rehydrationBlocker.SetResult();

        await switchTask;
        await pauseTask;

        await this.libTorrentEngine.Received(1).PauseTorrentAsync(1);
    }

    [Test]
    public void ActiveEngineVersion_ReflectsCurrentlyActiveEngineVersion()
    {
        this.proxy.ActiveEngineVersion.Should().Be("3.0.2");
    }

    [Test]
    public async Task SwitchVersionAsync_SameEngine_DelegatesToActiveEngineAndPersistsConfig()
    {
        this.monoTorrentEngine.SwitchVersionAsync("3.0.2").Returns(Task.FromResult(true));

        var result = await this.proxy.SwitchVersionAsync("3.0.2");

        result.Success.Should().BeTrue();
        result.ActiveEngine.Should().Be("MonoTorrent");
        result.ActiveVersion.Should().Be("3.0.2");
    }

    [Test]
    public async Task SwitchEngineAsync_WithTargetVersion_SwitchesEngineAndSetsVersion()
    {
        this.libTorrentEngine.SwitchVersionAsync("1.2.20").Returns(Task.FromResult(true));
        this.libTorrentEngine.ActiveVersion.Returns("1.2.20");

        var result = await this.proxy.SwitchEngineAsync("LibTorrent", "1.2.20", preserveTransfers: false);

        result.Success.Should().BeTrue();
        result.ActiveEngine.Should().Be("LibTorrent");
        result.ActiveVersion.Should().Be("1.2.20");
        result.PreviousEngine.Should().Be("MonoTorrent");
        result.PreviousVersion.Should().Be("3.0.2");

        await this.libTorrentEngine.Received(1).SwitchVersionAsync("1.2.20");
        this.configService.Received(1).SaveConfigDictionary(Arg.Is<Dictionary<string, object>>(d =>
            d.ContainsKey("ActiveTorrentEngine") && (string)d["ActiveTorrentEngine"] == "LibTorrent" &&
            d.ContainsKey("ActiveTorrentEngineVersion") && (string)d["ActiveTorrentEngineVersion"] == "1.2.20"));
    }

    [Test]
    public async Task SwitchEngineAsync_WhenVersionSwitchFails_KeepsCurrentEngineRunning()
    {
        await this.proxy.StartAsync();
        this.monoTorrentEngine.SwitchVersionAsync("9.9.9").Returns(Task.FromResult(false));
        this.monoTorrentEngine.ClearReceivedCalls();

        var result = await this.proxy.SwitchVersionAsync("9.9.9");

        result.Success.Should().BeFalse();
        result.Error.Should().Contain("not supported");
        result.ActiveEngine.Should().Be("MonoTorrent");
        result.ActiveVersion.Should().Be("3.0.2");
        this.proxy.ActiveEngineId.Should().Be("MonoTorrent");

        await this.monoTorrentEngine.Received(1).SwitchVersionAsync("9.9.9");
        await this.monoTorrentEngine.DidNotReceive().StopAsync();
        await this.monoTorrentEngine.DidNotReceive().StartAsync();
        this.configService.DidNotReceive().SaveConfigDictionary(Arg.Any<Dictionary<string, object>>());
    }
}
