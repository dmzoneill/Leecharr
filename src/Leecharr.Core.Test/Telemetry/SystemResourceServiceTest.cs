// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.Ai;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Extraction;
using NzbDrone.Core.Http.Transport;
using NzbDrone.Core.MediaEnrichment.Providers;
using NzbDrone.Core.MediaInspection;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Blocklist;
using NzbDrone.Core.Network.GeoIp;
using NzbDrone.Core.Telemetry;

namespace Leecharr.Core.Test.Telemetry;

[TestFixture]
public class SystemResourceServiceTest
{
    private ITorrentEngineManager torrentEngineManager = null!;
    private ITorrentEngine activeEngine = null!;
    private IArchiveExtractorManager extractorManager = null!;
    private IMediaInspectorManager mediaInspectorManager = null!;
    private IGeoIpManager geoIpManager = null!;
    private IBlocklistManager blocklistManager = null!;
    private INetworkBindingManager networkBindingManager = null!;
    private IMediaMetadataManager mediaMetadataManager = null!;
    private IHttpTransportManager httpTransportManager = null!;
    private IAiManager aiManager = null!;
    private IConfigService configService = null!;
    private NzbDrone.Common.EnvironmentInfo.IAppFolderInfo appFolderInfo = null!;
    private SystemResourceService service = null!;

    [SetUp]
    public void SetUp()
    {
        SystemResourceService.ResetDriveMetricsCache();
        SystemResourceService.ResetSubsystemMetricsCache();
        SystemResourceService.DriveMetricsProvider = SystemResourceService.QuerySystemDrives;
        this.activeEngine = Substitute.For<ITorrentEngine>();
        this.activeEngine.EngineId.Returns("MonoTorrent");
        this.activeEngine.DisplayName.Returns("MonoTorrent (Pure .NET)");
        this.activeEngine.Version.Returns("3.0.2");
        this.activeEngine.GetEngineMetrics().Returns(new TorrentEngineMetrics
        {
            EngineId = "MonoTorrent",
            DisplayName = "MonoTorrent (Pure .NET)",
            Version = "3.0.2",
            IsRunning = true,
            ActiveTorrents = 2,
            TotalDownloadSpeed = 1024000,
            TotalUploadSpeed = 512000,
            DhtNodeCount = 120,
        });

        this.activeEngine.GetAllTorrentResourceMetrics().Returns(new List<TorrentResourceMetrics>
        {
            new()
            {
                TorrentId = 1,
                InfoHash = "0123456789abcdef0123456789abcdef01234567",
                Name = "Big Buck Bunny",
                Status = "Downloading",
                Progress = 0.5,
                PayloadDownloadSpeed = 1024000,
                ConnectedPeers = 15,
            },
        });

        this.activeEngine.GetTorrentResourceMetrics(1).Returns(new TorrentResourceMetrics
        {
            TorrentId = 1,
            InfoHash = "0123456789abcdef0123456789abcdef01234567",
            Name = "Big Buck Bunny",
            Status = "Downloading",
            Progress = 0.5,
            PayloadDownloadSpeed = 1024000,
            ConnectedPeers = 15,
        });

        this.torrentEngineManager = Substitute.For<ITorrentEngineManager>();
        this.torrentEngineManager.ActiveEngine.Returns(this.activeEngine);
        this.torrentEngineManager.ActiveEngineId.Returns("MonoTorrent");

        this.extractorManager = Substitute.For<IArchiveExtractorManager>();
        this.extractorManager.ActiveProviderId.Returns("SharpCompress");

        this.mediaInspectorManager = Substitute.For<IMediaInspectorManager>();
        this.mediaInspectorManager.ActiveProviderId.Returns("EbmlPure");

        this.geoIpManager = Substitute.For<IGeoIpManager>();
        this.geoIpManager.ActiveProviderId.Returns("MaxMind");

        this.blocklistManager = Substitute.For<IBlocklistManager>();
        this.blocklistManager.ActiveProviderId.Returns("BuiltIn");

        this.networkBindingManager = Substitute.For<INetworkBindingManager>();
        this.networkBindingManager.ActiveProviderId.Returns("Loopback");

        this.mediaMetadataManager = Substitute.For<IMediaMetadataManager>();
        this.mediaMetadataManager.ActiveProviderId.Returns("ServarrEcosystem");

        this.httpTransportManager = Substitute.For<IHttpTransportManager>();
        this.httpTransportManager.ActiveProviderId.Returns("SocketsHttp");

        this.aiManager = Substitute.For<IAiManager>();
        this.aiManager.ActiveProviderId.Returns("LocalHeuristic");

        this.configService = Substitute.For<IConfigService>();
        this.configService.NetworkInterfaceBinding.Returns("tun0");

        this.appFolderInfo = Substitute.For<NzbDrone.Common.EnvironmentInfo.IAppFolderInfo>();
        this.appFolderInfo.AppDataFolder.Returns("/custom/appdata");

        this.service = new SystemResourceService(
            this.torrentEngineManager,
            this.extractorManager,
            this.mediaInspectorManager,
            this.geoIpManager,
            this.blocklistManager,
            this.networkBindingManager,
            this.mediaMetadataManager,
            this.httpTransportManager,
            this.aiManager,
            this.configService,
            this.appFolderInfo);
    }

    [Test]
    [NonParallelizable]
    public void GetHostMetrics_SamplesCpuAfterIntervalAndReusesRecentSample()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var fields = typeof(SystemResourceService).GetFields(flags).ToDictionary(field => field.Name);
        var timestampField = fields["lastSampleTimestamp"];
        var processorField = fields["lastTotalProcessorTime"];
        var cpuField = fields["cachedCpuPercent"];
        var previousTimestamp = timestampField.GetValue(null);
        var previousProcessor = processorField.GetValue(null);
        var previousCpu = cpuField.GetValue(null);

        long ReadTimestamp()
        {
            return timestampField.GetValue(null) is long value ? value : throw new InvalidOperationException("CPU timestamp is missing.");
        }

        try
        {
            var oldTimestamp = Stopwatch.GetTimestamp() - (Stopwatch.Frequency * 2);
            timestampField.SetValue(null, oldTimestamp);
            cpuField.SetValue(null, 99.0);
            var sampled = this.service.GetHostMetrics();
            sampled.CpuProcessPercent.Should().BeInRange(0.0, 100.0);
            ReadTimestamp().Should().BeGreaterThan(oldTimestamp);

            var recent = Stopwatch.GetTimestamp();
            timestampField.SetValue(null, recent);
            cpuField.SetValue(null, 12.3);
            var cached = this.service.GetHostMetrics();
            cached.CpuProcessPercent.Should().Be(12.3);
            ReadTimestamp().Should().Be(recent);

            var future = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 60);
            timestampField.SetValue(null, future);
            cpuField.SetValue(null, 24.5);
            var reset = this.service.GetHostMetrics();
            reset.CpuProcessPercent.Should().Be(24.5);
            ReadTimestamp().Should().BeLessThan(future);
        }
        finally
        {
            timestampField.SetValue(null, previousTimestamp);
            processorField.SetValue(null, previousProcessor);
            cpuField.SetValue(null, previousCpu);
        }
    }

    [Test]
    public void GetHostMetrics_ReturnsPopulatedHostMetrics()
    {
        var host = this.service.GetHostMetrics();

        host.Should().NotBeNull();
        host.CpuCores.Should().BeGreaterThan(0);
        host.WorkingSetBytes.Should().BeGreaterThan(0);
        host.ManagedHeapBytes.Should().BeGreaterThan(0);
        host.ThreadCount.Should().BeGreaterThan(0);
        host.Timestamp.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Test]
    public void GetHostMetrics_ConsecutiveCallsFasterThan350ms_ReturnsUpdatedProcessMetrics()
    {
        var first = this.service.GetHostMetrics();
        var second = this.service.GetHostMetrics();

        first.Should().NotBeNull();
        second.Should().NotBeNull();
        first.WorkingSetBytes.Should().BeGreaterThan(0);
        second.WorkingSetBytes.Should().BeGreaterThan(0);
        first.ThreadCount.Should().BeGreaterThan(0);
        second.ThreadCount.Should().BeGreaterThan(0);
        first.VirtualMemoryBytes.Should().BeGreaterThan(0);
        second.VirtualMemoryBytes.Should().BeGreaterThan(0);
        first.PrivateMemoryBytes.Should().BeGreaterThan(0);
        second.PrivateMemoryBytes.Should().BeGreaterThan(0);
    }

    [Test]
    public void GetTorrentEngineMetrics_ReturnsMetricsFromActiveEngine()
    {
        var metrics = this.service.GetTorrentEngineMetrics();

        metrics.Should().NotBeNull();
        metrics.EngineId.Should().Be("MonoTorrent");
        metrics.IsRunning.Should().BeTrue();
        metrics.TotalDownloadSpeed.Should().Be(1024000);
        metrics.DhtNodeCount.Should().Be(120);
    }

    [Test]
    public void GetPerTorrentMetrics_ReturnsListOfTorrentMetrics()
    {
        var list = this.service.GetPerTorrentMetrics();

        list.Should().NotBeNull();
        list.Should().HaveCount(1);
        list[0].TorrentId.Should().Be(1);
        list[0].Name.Should().Be("Big Buck Bunny");
        list[0].ConnectedPeers.Should().Be(15);
    }

    [Test]
    public void GetTorrentMetrics_WhenTorrentExists_ReturnsTorrentMetrics()
    {
        var metrics = this.service.GetTorrentMetrics(1);

        metrics.Should().NotBeNull();
        metrics!.TorrentId.Should().Be(1);
        metrics.Name.Should().Be("Big Buck Bunny");
    }

    [Test]
    public void GetTorrentMetrics_WhenTorrentNotFound_ReturnsNull()
    {
        this.activeEngine.GetTorrentResourceMetrics(999).Returns((TorrentResourceMetrics)null!);

        var metrics = this.service.GetTorrentMetrics(999);

        metrics.Should().BeNull();
    }

    [Test]
    public void GetSubsystemTelemetry_ReturnsAllNineSubsystems()
    {
        var reports = this.service.GetSubsystemTelemetry();

        reports.Should().NotBeNull();
        reports.Should().HaveCount(9);

        reports.Should().Contain(r => r.SubsystemId == "bittorrent" && r.Status == "Healthy");
        reports.Should().Contain(r => r.SubsystemId == "extractor");
        reports.Should().Contain(r => r.SubsystemId == "mediainspector");
        reports.Should().Contain(r => r.SubsystemId == "geoip");
        reports.Should().Contain(r => r.SubsystemId == "blocklist");
        reports.Should().Contain(r => r.SubsystemId == "networkbinding");
        reports.Should().Contain(r => r.SubsystemId == "mediametadata");
        reports.Should().Contain(r => r.SubsystemId == "httptransport");
        reports.Should().Contain(r => r.SubsystemId == "ai");
    }

    [Test]
    public void GetFullTelemetrySnapshot_ReturnsUnifiedSnapshot()
    {
        var snapshot = this.service.GetFullTelemetrySnapshot();

        snapshot.Should().NotBeNull();
        snapshot.Host.Should().NotBeNull();
        snapshot.TorrentEngine.Should().NotBeNull();
        snapshot.PerTorrent.Should().NotBeNull();
        snapshot.Subsystems.Should().HaveCount(9);
        snapshot.Timestamp.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Test]
    public void GetSubsystemTelemetry_IncludesConfiguredMediaCachePath()
    {
        var reports = this.service.GetSubsystemTelemetry();

        var mediaReport = reports.Find(r => r.SubsystemId == "mediametadata");
        mediaReport.Should().NotBeNull();
        mediaReport!.Metrics.Should().ContainKey("cacheDirectory");
        mediaReport.Metrics["cacheDirectory"].Should().Be("/custom/appdata/MediaCache");
    }

    [Test]
    public void GetSubsystemTelemetry_KillSwitchArmed_ReflectsEnableVpnKillSwitch()
    {
        this.configService.NetworkInterfaceBinding.Returns("eth0");
        this.configService.EnableVpnKillSwitch.Returns(false);
        SystemResourceService.ResetSubsystemMetricsCache();

        var reports = this.service.GetSubsystemTelemetry();
        var networkReport = reports.Find(r => r.SubsystemId == "networkbinding");
        networkReport.Should().NotBeNull();
        networkReport!.Metrics["killSwitchArmed"].Should().Be(false);

        this.configService.EnableVpnKillSwitch.Returns(true);
        SystemResourceService.ResetSubsystemMetricsCache();

        reports = this.service.GetSubsystemTelemetry();
        networkReport = reports.Find(r => r.SubsystemId == "networkbinding");
        networkReport!.Metrics["killSwitchArmed"].Should().Be(true);
    }

    [TearDown]
    public void TearDown()
    {
        SystemResourceService.ResetDriveMetricsCache();
        SystemResourceService.ResetSubsystemMetricsCache();
    }

    [Test]
    public void GetHostMetrics_CachesDiskMountPointMetrics_OnConsecutiveCallsWithoutRequerying()
    {
        var providerCalls = 0;
        SystemResourceService.DriveMetricsProvider = () =>
        {
            providerCalls++;
            return new List<DiskMountPointMetrics>
            {
                new()
                {
                    MountPoint = "/mock/drive",
                    DriveType = "Fixed",
                    TotalSpaceBytes = 1000000000,
                    FreeSpaceBytes = 500000000,
                    UsedSpaceBytes = 500000000,
                    UsedPercent = 50.0,
                },
            };
        };

        var first = this.service.GetHostMetrics();
        var second = this.service.GetHostMetrics();
        var third = this.service.GetHostMetrics();

        providerCalls.Should().Be(1);
        first.DiskDrives.Should().HaveCount(1);
        first.DiskDrives[0].MountPoint.Should().Be("/mock/drive");
        second.DiskDrives.Should().HaveCount(1);
        second.DiskDrives[0].MountPoint.Should().Be("/mock/drive");
        third.DiskDrives.Should().HaveCount(1);
        third.DiskDrives[0].MountPoint.Should().Be("/mock/drive");
    }

    [Test]
    public void GetHostMetrics_RefreshesDriveMetrics_WhenCacheIsReset()
    {
        var providerCalls = 0;
        SystemResourceService.DriveMetricsProvider = () =>
        {
            providerCalls++;
            return new List<DiskMountPointMetrics>
            {
                new()
                {
                    MountPoint = $"/mock/drive_{providerCalls}",
                    DriveType = "Fixed",
                    TotalSpaceBytes = 1000000000,
                    FreeSpaceBytes = 500000000,
                    UsedSpaceBytes = 500000000,
                    UsedPercent = 50.0,
                },
            };
        };

        var first = this.service.GetHostMetrics();
        providerCalls.Should().Be(1);
        first.DiskDrives[0].MountPoint.Should().Be("/mock/drive_1");

        SystemResourceService.ResetDriveMetricsCache();

        var second = this.service.GetHostMetrics();
        providerCalls.Should().Be(2);
        second.DiskDrives[0].MountPoint.Should().Be("/mock/drive_2");
    }

    [Test]
    public void GetHostMetrics_WhenDriveMetricsProviderThrows_HandlesGracefullyAndReturnsEmptyMetrics()
    {
        SystemResourceService.DriveMetricsProvider = () => throw new System.IO.IOException("Drive not ready");

        var host = this.service.GetHostMetrics();

        host.Should().NotBeNull();
        host.DiskDrives.Should().NotBeNull();
        host.DiskDrives.Should().BeEmpty();
    }

    [Test]
    public void GetHostMetrics_CpuSampling_UsesMonotonicClockAndComputesValidCpuPercent()
    {
        SystemResourceService.ResetCpuMetricsCache();

        var host = this.service.GetHostMetrics();

        host.Should().NotBeNull();
        host.CpuProcessPercent.Should().BeInRange(0.0, 100.0);
    }

    [Test]
    public void GetHostMetrics_ResetCpuMetricsCache_ResetsCpuStateGracefully()
    {
        SystemResourceService.ResetCpuMetricsCache();

        var first = this.service.GetHostMetrics();
        SystemResourceService.ResetCpuMetricsCache();
        var second = this.service.GetHostMetrics();

        first.CpuProcessPercent.Should().BeInRange(0.0, 100.0);
        second.CpuProcessPercent.Should().BeInRange(0.0, 100.0);
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_ReturnsAllNineSubsystems()
    {
        var reports = await this.service.GetSubsystemTelemetryAsync();

        reports.Should().NotBeNull();
        reports.Should().HaveCount(9);
        reports.ConvertAll(r => r.SubsystemId).Should().Contain(new[]
        {
            "bittorrent", "extractor", "mediainspector", "geoip",
            "blocklist", "networkbinding", "mediametadata", "httptransport", "ai",
        });
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_WithSingleSubsystemId_ProbesOnlyRequestedSubsystem()
    {
        var extractorProvider = Substitute.For<IArchiveExtractorProvider>();
        extractorProvider.IsAvailable.Returns(true);
        extractorProvider.ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(Task.FromResult(new ExtractorHealthCheckResult { IsHealthy = true }));
        this.extractorManager.ActiveProvider.Returns(extractorProvider);

        var mediaInspectorProvider = Substitute.For<IMediaInspectorProvider>();
        this.mediaInspectorManager.ActiveProvider.Returns(mediaInspectorProvider);

        var reports = await this.service.GetSubsystemTelemetryAsync("extractor");

        reports.Should().NotBeNull();
        reports.Should().HaveCount(1);
        reports[0].SubsystemId.Should().Be("extractor");
        reports[0].Status.Should().Be("Healthy");

        await extractorProvider.Received(1).ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>());
        await mediaInspectorProvider.DidNotReceive().ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>());
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_CachesSubsystemReports_WithinTtl()
    {
        var extractorProvider = Substitute.For<IArchiveExtractorProvider>();
        extractorProvider.IsAvailable.Returns(true);
        extractorProvider.ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(Task.FromResult(new ExtractorHealthCheckResult { IsHealthy = true }));
        this.extractorManager.ActiveProvider.Returns(extractorProvider);

        var first = await this.service.GetSubsystemTelemetryAsync("extractor");
        var second = await this.service.GetSubsystemTelemetryAsync("extractor");

        first.Should().HaveCount(1);
        second.Should().HaveCount(1);
        await extractorProvider.Received(1).ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>());
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_WhenProbeTimesOut_FallsBackGracefullyWithoutCrashing()
    {
        var extractorProvider = Substitute.For<IArchiveExtractorProvider>();
        extractorProvider.IsAvailable.Returns(true);
        extractorProvider.ProbeHealthAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(async _ =>
            {
                await Task.Delay(10000);
                return new ExtractorHealthCheckResult { IsHealthy = true };
            });
        this.extractorManager.ActiveProvider.Returns(extractorProvider);

        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var reports = await this.service.GetSubsystemTelemetryAsync("extractor", cts.Token);

        reports.Should().NotBeNull();
        reports.Should().HaveCount(1);
        reports[0].SubsystemId.Should().Be("extractor");
        reports[0].Status.Should().Be("Healthy");
    }

    [Test]
    public async Task GetFullTelemetrySnapshotAsync_ReturnsUnifiedSnapshot()
    {
        var snapshot = await this.service.GetFullTelemetrySnapshotAsync();

        snapshot.Should().NotBeNull();
        snapshot.Host.Should().NotBeNull();
        snapshot.TorrentEngine.Should().NotBeNull();
        snapshot.PerTorrent.Should().NotBeNull();
        snapshot.Subsystems.Should().HaveCount(9);
        snapshot.Timestamp.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_Extractor_ReportsActiveExtractionCountFromManager()
    {
        SystemResourceService.ResetSubsystemMetricsCache();
        this.extractorManager.ActiveExtractionCount.Returns(3);

        var reports = await this.service.GetSubsystemTelemetryAsync("extractor");

        reports.Should().HaveCount(1);
        reports[0].Metrics["activeExtractions"].Should().Be(3);
        reports[0].ResourceLoad.Should().Be("High");
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_Blocklist_ReportsLookupModeForActiveProvider()
    {
        SystemResourceService.ResetSubsystemMetricsCache();
        var blocklistProvider = Substitute.For<IBlocklistProvider>();
        blocklistProvider.Capabilities.Returns(BlocklistCapabilities.IPv4 | BlocklistCapabilities.LinuxIpSet);
        this.blocklistManager.ActiveProviderId.Returns("LinuxIpSet");
        this.blocklistManager.ActiveProvider.Returns(blocklistProvider);

        var reports = await this.service.GetSubsystemTelemetryAsync("blocklist");

        reports.Should().HaveCount(1);
        reports[0].Metrics["lookupMode"].Should().Be("LinuxNetfilterIpSet");
    }

    [Test]
    public async Task GetSubsystemTelemetryAsync_GeoIp_DoesNotReportFastResolutionCacheWhenDatabaseUnavailable()
    {
        SystemResourceService.ResetSubsystemMetricsCache();
        var geoProvider = Substitute.For<IGeoIpProvider>();
        geoProvider.IsAvailable.Returns(false);
        geoProvider.Capabilities.Returns(GeoIpCapabilities.Country | GeoIpCapabilities.OfflineDatabase);
        geoProvider.ProbeHealthAsync().Returns(Task.FromResult(new GeoIpHealthResult { IsHealthy = false }));
        this.geoIpManager.ActiveProvider.Returns(geoProvider);

        var reports = await this.service.GetSubsystemTelemetryAsync("geoip");

        reports.Should().HaveCount(1);
        reports[0].Metrics["databaseLoaded"].Should().Be(false);
        reports[0].Metrics["fastResolutionCache"].Should().Be(false);
    }
}
