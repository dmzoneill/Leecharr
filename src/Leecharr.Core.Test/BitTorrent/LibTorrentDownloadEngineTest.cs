// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Categories;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Vpn;
using NzbDrone.Core.Torrents;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class LibTorrentDownloadEngineTest
{
    private IConfigService configService = null!;
    private IStoragePathService storagePathService = null!;
    private ICategoryService categoryService = null!;
    private IDiskProvider diskProvider = null!;
    private IEventAggregator eventAggregator = null!;
    private INetworkBindingService networkBindingService = null!;
    private IVpnKillSwitchService vpnKillSwitchService = null!;

    [SetUp]
    public void SetUp()
    {
        this.configService = Substitute.For<IConfigService>();
        this.storagePathService = Substitute.For<IStoragePathService>();
        this.categoryService = Substitute.For<ICategoryService>();
        this.diskProvider = Substitute.For<IDiskProvider>();
        this.eventAggregator = Substitute.For<IEventAggregator>();
        this.networkBindingService = Substitute.For<INetworkBindingService>();
        this.vpnKillSwitchService = Substitute.For<IVpnKillSwitchService>();
        this.configService.DhtAutoBootstrap.Returns(true);
        this.configService.DhtRateLimitEnabled.Returns(true);
    }

    [Test]
    public async Task ProbeHealthAsync_WhenRpcUnreachableButSidecarAvailable_ReturnsReady()
    {
        var handler = new MockHttpMessageHandler(_ => throw new HttpRequestException("Connection refused"));
        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var health = await engine.ProbeHealthAsync();

        health.IsHealthy.Should().BeTrue();
        health.StatusMessage.Should().Contain("ready");
        health.DependencyChecks.Should().Contain(check => check.Contains("RPC connection", StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    public void LibTorrentDownloadEngine_ImplementsIHandleConfigSavedEvent()
    {
        typeof(IHandle<ConfigSavedEvent>).IsAssignableFrom(typeof(LibTorrentDownloadEngine)).Should().BeTrue();
    }

    [Test]
    public void MapFileProgress_NormalizesPathsAndStopsAtShortProgressArray()
    {
        using var paths = JsonDocument.Parse("[\"/folder\\\\one.mkv\", \"\", \"third.mkv\"]");
        using var progress = JsonDocument.Parse("[12, 34]");

        var mapped = LibTorrentDownloadEngine.MapFileProgress(paths.RootElement, progress.RootElement);

        mapped.Should().ContainKey("folder/one.mkv").WhoseValue.Should().Be(12);
        mapped.Should().NotContainKey(string.Empty);
        mapped.Should().NotContainKey("third.mkv");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenNoInterfaceConfigured_ReturnsAnyIpv4()
    {
        this.configService.NetworkInterfaceBinding.Returns(string.Empty);
        this.configService.BindInterface.Returns(string.Empty);

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenVpnKillSwitchActive_FailsClosedToLoopback()
    {
        this.vpnKillSwitchService.IsFailClosedActive.Returns(true);

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("127.0.0.1");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_DispatchesBoundIpAndPort()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.configService.ListeningPort.Returns(6885);
        this.vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns(IPAddress.Parse("10.200.1.5"));

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("listen_interfaces").GetString().Should().Be("10.200.1.5:6885");
        paramsObj.GetProperty("outgoing_interfaces").GetString().Should().Be("tun0,10.200.1.5");
        paramsObj.GetProperty("listening_port").GetInt32().Should().Be(6885);
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenDirectIpv6Configured_BracketsListenInterfaces()
    {
        this.configService.NetworkInterfaceBinding.Returns("2001:db8::10");
        this.configService.ListeningPort.Returns(6885);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("listen_interfaces").GetString().Should().Be("[2001:db8::10]:6885");
        paramsObj.GetProperty("outgoing_interfaces").GetString().Should().Be("2001:db8::10");
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenProxyConfigured_DispatchesProxySettingsToRpc()
    {
        this.configService.ProxyType.Returns("socks5");
        this.configService.ProxyHost.Returns("127.0.0.1");
        this.configService.ProxyPort.Returns(1080);
        this.configService.ProxyAuthEnabled.Returns(true);
        this.configService.ProxyUsername.Returns("testuser");
        this.configService.ProxyPassword.Returns("secretpass");
        this.configService.ForceProxy.Returns(true);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("proxy_type").GetString().Should().Be("socks5");
        paramsObj.GetProperty("proxy_hostname").GetString().Should().Be("127.0.0.1");
        paramsObj.GetProperty("proxy_port").GetInt32().Should().Be(1080);
        paramsObj.GetProperty("proxy_auth_enabled").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("proxy_username").GetString().Should().Be("testuser");
        paramsObj.GetProperty("proxy_password").GetString().Should().Be("secretpass");
        paramsObj.GetProperty("force_proxy").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("proxy_peer_connections").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("proxy_tracker_connections").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenProxyDisabled_DispatchesProxyDisabled()
    {
        this.configService.ProxyType.Returns("none");

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("proxy_type").GetString().Should().Be("none");
        paramsObj.GetProperty("proxy_port").GetInt32().Should().Be(0);
        paramsObj.GetProperty("force_proxy").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_DispatchesRateLimitsAndDhtSettings()
    {
        this.configService.MaxDownloadSpeedKbps.Returns(5000);
        this.configService.MaxUploadSpeedKbps.Returns(1000);
        this.configService.EnableDht.Returns(true);
        this.configService.AnonymousMode.Returns(false);
        this.configService.DhtBootstrapNodes.Returns("router.bittorrent.com:6881,dht.transmissionbt.com:6881");
        this.configService.MaxGlobalConnections.Returns(250);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("download_rate_limit").GetInt64().Should().Be(5000L * 1024L);
        paramsObj.GetProperty("upload_rate_limit").GetInt64().Should().Be(1000L * 1024L);
        paramsObj.GetProperty("enable_dht").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("anonymous_mode").GetBoolean().Should().BeFalse();
        paramsObj.GetProperty("dht_bootstrap_nodes").GetString().Should().Be("router.bittorrent.com:6881,dht.transmissionbt.com:6881");
        paramsObj.GetProperty("dht_bucket_size").GetInt32().Should().BeGreaterThan(0);
        paramsObj.GetProperty("dht_max_queries_per_second").GetInt32().Should().BeGreaterThan(0);
        paramsObj.GetProperty("connections_limit").GetInt32().Should().Be(250);
    }

    [Test]
    public async Task SetRateLimitsAsync_AlsoPushesConnectionSlotAndHalfOpenLimits()
    {
        this.configService.GetValueBoolean("QueueingEnabled", true).Returns(true);
        this.configService.DownloadQueueSize.Returns(50);
        this.configService.SeedQueueSize.Returns(10);
        this.configService.MaxActiveTorrents.Returns(0);
        this.configService.MaxGlobalConnections.Returns(2000);
        this.configService.MaxPerTorrentConnections.Returns(80);
        this.configService.MaxUploadSlots.Returns(100);
        this.configService.MaximumHalfOpenConnections.Returns(200);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.SetRateLimitsAsync(50000, 2000);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("download_rate_limit").GetInt32().Should().Be(50000 * 1024);
        paramsObj.GetProperty("upload_rate_limit").GetInt32().Should().Be(2000 * 1024);
        paramsObj.GetProperty("connections_limit").GetInt32().Should().Be(2000);
        paramsObj.GetProperty("max_connections_per_torrent").GetInt32().Should().Be(80);
        paramsObj.GetProperty("unchoke_slots_limit").GetInt32().Should().Be(100);
        paramsObj.GetProperty("max_uploads_per_torrent").GetInt32().Should().Be(100);
        paramsObj.GetProperty("half_open_limit").GetInt32().Should().Be(200);
        paramsObj.GetProperty("active_downloads").GetInt32().Should().Be(50);
        paramsObj.GetProperty("active_seeds").GetInt32().Should().Be(10);
        paramsObj.GetProperty("active_checking").GetInt32().Should().Be(50);
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenAnonymousModeEnabled_DisablesDhtAndEnablesAnonymous()
    {
        this.configService.EnableDht.Returns(true);
        this.configService.AnonymousMode.Returns(true);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("enable_dht").GetBoolean().Should().BeFalse();
        paramsObj.GetProperty("anonymous_mode").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenProxyConfigured_DisablesClearnetDht()
    {
        this.configService.ProxyType.Returns("socks5");
        this.configService.ProxyHost.Returns("127.0.0.1");
        this.configService.ProxyPort.Returns(1080);
        this.configService.EnableDht.Returns(true);
        this.configService.AnonymousMode.Returns(false);
        this.configService.ForceProxy.Returns(false);
        this.configService.DhtBootstrapNodes.Returns("router.bittorrent.com:6881");

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("enable_dht").GetBoolean().Should().BeFalse();
        paramsObj.GetProperty("proxy_peer_connections").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("force_proxy").GetBoolean().Should().BeFalse();
        paramsObj.TryGetProperty("dht_bootstrap_nodes", out _).Should().BeFalse();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenForceProxyEnabled_StillDisablesDht()
    {
        this.configService.ProxyType.Returns("http");
        this.configService.ProxyHost.Returns("127.0.0.1");
        this.configService.ProxyPort.Returns(8080);
        this.configService.EnableDht.Returns(true);
        this.configService.AnonymousMode.Returns(false);
        this.configService.ForceProxy.Returns(true);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");

        paramsObj.GetProperty("enable_dht").GetBoolean().Should().BeFalse();
        paramsObj.GetProperty("force_proxy").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("proxy_type").GetString().Should().Be("http");
    }

    [Test]
    public async Task RenameFileAsync_WhenDaemonRenamesFile_ReturnsTrue()
    {
        var rpcMethods = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            rpcMethods.Add(doc.RootElement.GetProperty("method").GetString()!);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"renamed\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 7,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "rename-test",
        };
        await engine.AddTorrentAsync(torrent);

        var result = await engine.RenameFileAsync(7, "folder/old.mkv", "folder/new.mkv");

        result.Should().BeTrue();
        rpcMethods.Should().Contain("rename_file");
    }

    [Test]
    public async Task AddTorrentAsync_WithTorrentFileBytes_DoesNotDuplicateEmbeddedTracker()
    {
        string addBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.GetProperty("method").GetString() == "add_torrent")
            {
                addBody = body;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"ok\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 8,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "embedded-tracker-test",
            TrackerUrl = "https://private.example/announce",
        };

        await engine.AddTorrentAsync(torrent, new byte[] { 1, 2, 3 });

        addBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(addBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.TryGetProperty("trackers", out _).Should().BeFalse();
        paramsObj.GetProperty("ti").GetString().Should().NotBeNullOrEmpty();
    }

    [Test]
    public async Task SetTorrentPrivateStatusAsync_DispatchesSetTorrentPrivateRpc()
    {
        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"private_set\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 12,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "private-toggle",
        };
        await engine.AddTorrentAsync(torrent);

        await engine.SetTorrentPrivateStatusAsync(12, true);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        doc.RootElement.GetProperty("method").GetString().Should().Be("set_torrent_private");
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("info_hash").GetString().Should().Be(torrent.InfoHash);
        paramsObj.GetProperty("is_private").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task SetSequentialDownloadAsync_DispatchesSetSequentialDownloadRpc()
    {
        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"sequential_set\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 15,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "sequential-test",
        };
        await engine.AddTorrentAsync(torrent);

        await engine.SetSequentialDownloadAsync(15, true);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        doc.RootElement.GetProperty("method").GetString().Should().Be("set_sequential_download");
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("info_hash").GetString().Should().Be(torrent.InfoHash);
        paramsObj.GetProperty("enabled").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task SetSuperSeedingAsync_DispatchesSetSuperSeedingRpc()
    {
        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"super_seeding_set\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 16,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef02",
            Name = "super-seed-test",
        };
        await engine.AddTorrentAsync(torrent);

        await engine.SetSuperSeedingAsync(16, true);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        doc.RootElement.GetProperty("method").GetString().Should().Be("set_super_seeding");
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("info_hash").GetString().Should().Be(torrent.InfoHash);
        paramsObj.GetProperty("enabled").GetBoolean().Should().BeTrue();

        var task = (LibTorrentDownloadTask)engine.GetTask(16)!;
        task.IsSuperSeeding.Should().BeTrue();
    }

    [Test]
    public async Task SetFirstLastPiecePriorityAsync_DispatchesSetFirstLastPiecePriorityRpc()
    {
        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"priorities_set\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 16,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "first-last-test",
        };
        await engine.AddTorrentAsync(torrent);

        await engine.SetFirstLastPiecePriorityAsync(16, true);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        doc.RootElement.GetProperty("method").GetString().Should().Be("set_first_last_piece_priority");
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("info_hash").GetString().Should().Be(torrent.InfoHash);
        paramsObj.GetProperty("enabled").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task DisconnectPeerAsync_WhenDaemonDisconnectsPeer_ReturnsTrueAndUpdatesCache()
    {
        var rpcMethods = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            rpcMethods.Add(doc.RootElement.GetProperty("method").GetString()!);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"disconnected\":1,\"status\":\"ok\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 7,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "disconnect-test",
        };
        await engine.AddTorrentAsync(torrent);

        var task = (LibTorrentDownloadTask)engine.GetTask(7)!;
        task.SetPeers(new List<PeerInfo> { new() { Ip = "10.0.0.5", Port = 6881 } });

        var result = await task.DisconnectPeerAsync("10.0.0.5");

        result.Should().BeTrue();
        rpcMethods.Should().Contain("disconnect_peer");
        task.GetPeers().Should().BeEmpty();
    }

    [Test]
    public async Task ForceAnnounceAsync_WhenAnnounceToAllInTier_SendsBothLibtorrentFlags()
    {
        this.configService.MultiTrackerEnabled.Returns(true);
        this.configService.AnnounceToAllInTier.Returns(true);
        this.configService.AnnounceToAllTiers.Returns(false);

        var capturedBody = await this.DispatchForceAnnounceAsync(21);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("announce_to_all_tiers").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("announce_to_all_trackers").GetBoolean().Should().BeTrue();
    }

    [Test]
    public async Task ForceAnnounceAsync_WhenAnnounceToAllTiers_SendsTierFlagOnly()
    {
        this.configService.MultiTrackerEnabled.Returns(true);
        this.configService.AnnounceToAllInTier.Returns(false);
        this.configService.AnnounceToAllTiers.Returns(true);

        var capturedBody = await this.DispatchForceAnnounceAsync(22);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("announce_to_all_tiers").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("announce_to_all_trackers").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ForceAnnounceAsync_WhenMultiTrackerDisabled_SendsAnnounceFlagsFalse()
    {
        this.configService.MultiTrackerEnabled.Returns(false);
        this.configService.AnnounceToAllInTier.Returns(true);
        this.configService.AnnounceToAllTiers.Returns(true);

        var capturedBody = await this.DispatchForceAnnounceAsync(23);

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("announce_to_all_tiers").GetBoolean().Should().BeFalse();
        paramsObj.GetProperty("announce_to_all_trackers").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_DispatchesLibtorrentAnnounceFlags()
    {
        this.configService.MultiTrackerEnabled.Returns(true);
        this.configService.AnnounceToAllInTier.Returns(false);
        this.configService.AnnounceToAllTiers.Returns(true);

        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult()!;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"settings_applied\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        using var doc = JsonDocument.Parse(capturedBody);
        var paramsObj = doc.RootElement.GetProperty("params");
        paramsObj.GetProperty("announce_to_all_tiers").GetBoolean().Should().BeTrue();
        paramsObj.GetProperty("announce_to_all_trackers").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task AddTorrentAsync_WhenAddTorrentRpcFails_ThrowsAndDoesNotKeepTask()
    {
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "add_torrent")
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                {
                    Content = new StringContent("{\"error\":\"ValueError\"}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"ok\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = 9,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            V2InfoHash = "bbbbbb0123456789abcdef0123456789abcdef01",
            Name = "failed-add",
        };

        var act = async () => await engine.AddTorrentAsync(torrent, new byte[] { 1, 2, 3 });

        await act.Should().ThrowAsync<HttpRequestException>();
        engine.GetTask(9).Should().BeNull();
    }

    private async Task<string> DispatchForceAnnounceAsync(int torrentId)
    {
        string capturedBody = null!;
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var peek = JsonDocument.Parse(body);
            if (peek.RootElement.TryGetProperty("method", out var method) && method.GetString() == "force_reannounce")
            {
                capturedBody = body;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"status\":\"ok\"}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns("/downloads");
        this.categoryService.GetSavePathForCategory(Arg.Any<string>(), Arg.Any<string>()).Returns("/downloads");

        var torrent = new Torrent
        {
            Id = torrentId,
            InfoHash = "abcdef0123456789abcdef0123456789abcdef01",
            Name = "force-announce",
        };
        await engine.AddTorrentAsync(torrent);
        await engine.ForceAnnounceAsync(torrentId);
        return capturedBody;
    }

    [Test]
    public void Dispose_releases_injected_sync_cts()
    {
        using var engine = this.CreateEngine();
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var ctsField = typeof(LibTorrentDownloadEngine).GetField("syncCts", flags);
        var cts = new CancellationTokenSource();
        ctsField.SetValue(engine, cts);

        var disposeBool = typeof(LibTorrentDownloadEngine).GetMethod(
            "Dispose",
            flags,
            null,
            new[] { typeof(bool) },
            null);
        disposeBool.Invoke(engine, new object[] { false });
        ctsField.GetValue(engine).Should().BeSameAs(cts);

        engine.Dispose();
        ctsField.GetValue(engine).Should().BeNull();
    }

    private LibTorrentDownloadEngine CreateEngine(HttpClient client = null)
    {
        return new LibTorrentDownloadEngine(
            this.configService,
            this.storagePathService,
            this.categoryService,
            this.diskProvider,
            this.eventAggregator,
            this.networkBindingService,
            this.vpnKillSwitchService,
            client);
    }

    private class MockHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> handler;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            this.handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(this.handler(request));
        }
    }
}
