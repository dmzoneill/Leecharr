// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using NzbDrone.Core.Network;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Blocklist;
using NzbDrone.Core.Network.Vpn;
using NzbDrone.Core.Torrents;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class EmbeddedTransmissionEngineTest
{
    private IConfigService configService;
    private IStoragePathService storagePathService;
    private ICategoryService categoryService;
    private IDiskProvider diskProvider;
    private IEventAggregator eventAggregator;
    private INetworkBindingService networkBindingService;
    private IVpnKillSwitchService vpnKillSwitchService;
    private IBlocklistService blocklistService;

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
        this.blocklistService = Substitute.For<IBlocklistService>();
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
    public void ResolveBoundIpv4Address_WhenDirectIpConfigured_ReturnsDirectIp()
    {
        this.configService.NetworkInterfaceBinding.Returns("192.168.1.150");

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("192.168.1.150");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenDirectIpv6Configured_ReturnsDirectIp()
    {
        this.configService.NetworkInterfaceBinding.Returns("2001:db8::10");

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("2001:db8::10");
        ip.Should().NotBe("127.0.0.1");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenVpnKillSwitchActive_FailsClosedToLoopback()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.vpnKillSwitchService.IsFailClosedActive.Returns(true);

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("127.0.0.1");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenVpnInterfaceIpResolved_ReturnsVpnIpRatherThanAny()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.vpnKillSwitchService.IsFailClosedActive.Returns(false);
        this.vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns(IPAddress.Parse("10.8.0.42"));

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("10.8.0.42");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenNetworkBindingReportsInterfaceDown_FailsClosedToLoopback()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.networkBindingService.IsInterfaceUp("tun0").Returns(false);

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("127.0.0.1");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenNetworkBindingReportsKillSwitch_FailsClosedToLoopback()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.networkBindingService.CheckVpnKillSwitch("tun0").Returns(true);

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("127.0.0.1");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenInterfaceConfiguredButNotResolvable_FailsClosedToLoopback()
    {
        this.configService.NetworkInterfaceBinding.Returns("nonexistent_interface_xyz");

        using var engine = this.CreateEngine();

        var ip = engine.ResolveBoundIpv4Address();

        ip.Should().Be("127.0.0.1");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_DispatchesBoundIpRatherThanZeroZeroZeroZero()
    {
        this.configService.NetworkInterfaceBinding.Returns("tun0");
        this.vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns(IPAddress.Parse("10.200.1.5"));

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        var body = capturedBody;
        using var doc = JsonDocument.Parse(body);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("bind-address-ipv4").GetString().Should().Be("10.200.1.5");
        args.GetProperty("bind-address-ipv4").GetString().Should().NotBe("0.0.0.0");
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

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        var body = capturedBody;
        using var doc = JsonDocument.Parse(body);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("proxy-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("proxy-type").GetString().Should().Be("socks5");
        args.GetProperty("proxy-host").GetString().Should().Be("127.0.0.1");
        args.GetProperty("proxy-port").GetInt32().Should().Be(1080);
        args.GetProperty("proxy-auth-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("proxy-auth-username").GetString().Should().Be("testuser");
        args.GetProperty("proxy-auth-password").GetString().Should().Be("secretpass");
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenProxyDisabled_DispatchesProxyDisabled()
    {
        this.configService.ProxyType.Returns("none");

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        var body = capturedBody;
        using var doc = JsonDocument.Parse(body);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("proxy-enabled").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenBlocklistEnabled_DispatchesBlocklistSettings()
    {
        this.configService.BlocklistEnabled.Returns(true);
        this.configService.BlocklistUrl.Returns("https://list.iblocklist.com/lists/level1.gz");

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        var body = capturedBody;
        using var doc = JsonDocument.Parse(body);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("blocklist-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("blocklist-url").GetString().Should().Be("https://list.iblocklist.com/lists/level1.gz");
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenBlocklistDisabled_DispatchesBlocklistDisabled()
    {
        this.configService.BlocklistEnabled.Returns(false);

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        capturedBody.Should().NotBeNull();
        var body = capturedBody;
        using var doc = JsonDocument.Parse(body);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("blocklist-enabled").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_DispatchesPortSpeedLimitsAndDiscoverySettings()
    {
        this.configService.ListeningPort.Returns(12345);
        this.configService.MaxDownloadSpeedKbps.Returns(8000);
        this.configService.MaxUploadSpeedKbps.Returns(4000);
        this.configService.AlternativeSpeedEnabled.Returns(true);
        this.configService.AltDownloadSpeedKbps.Returns(512);
        this.configService.AltUploadSpeedKbps.Returns(256);
        this.configService.EnableDht.Returns(true);
        this.configService.EnablePex.Returns(false);
        this.configService.EnableLpd.Returns(true);
        this.configService.EncryptionMode.Returns("preferEncrypted");
        this.configService.DownloadQueueSize.Returns(50);
        this.configService.SeedQueueSize.Returns(10);
        this.configService.MaxGlobalConnections.Returns(400);
        this.configService.MaxPerTorrentConnections.Returns(40);
        this.configService.MaxUploadSlots.Returns(100);
        this.configService.MaxActiveTorrents.Returns(0);
        this.configService
            .GetValueBoolean(Arg.Any<string>(), Arg.Any<bool>())
            .Returns(call => call.ArgAt<bool>(1));

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        using var doc = JsonDocument.Parse(capturedBody);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("peer-port").GetInt32().Should().Be(12345);
        args.GetProperty("speed-limit-down").GetInt32().Should().Be(8000);
        args.GetProperty("speed-limit-down-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("speed-limit-up").GetInt32().Should().Be(4000);
        args.GetProperty("speed-limit-up-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("alt-speed-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("alt-speed-down").GetInt32().Should().Be(512);
        args.GetProperty("alt-speed-up").GetInt32().Should().Be(256);
        args.GetProperty("dht-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("pex-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("lpd-enabled").GetBoolean().Should().BeTrue();
        args.GetProperty("encryption").GetString().Should().Be("preferred");
        args.GetProperty("peer-limit-global").GetInt32().Should().Be(400);
        args.GetProperty("peer-limit-per-torrent").GetInt32().Should().Be(40);
        args.GetProperty("download-queue-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("seed-queue-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("queue-stalled-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("download-queue-size").GetInt32().Should().Be(50);
        args.GetProperty("seed-queue-size").GetInt32().Should().Be(10);
        args.GetProperty("upload-slots-per-torrent").GetInt32().Should().Be(100);
    }

    [Test]
    public async Task SetRateLimitsAsync_PushesPeerCapsAndUploadSlots()
    {
        this.configService.GetValueBoolean(Arg.Any<string>(), Arg.Any<bool>()).Returns(call => call.ArgAt<bool>(1));
        this.configService.DownloadQueueSize.Returns(50);
        this.configService.SeedQueueSize.Returns(10);
        this.configService.MaxGlobalConnections.Returns(2000);
        this.configService.MaxPerTorrentConnections.Returns(80);
        this.configService.MaxUploadSlots.Returns(100);

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.SetRateLimitsAsync(50000, 2000);

        using var doc = JsonDocument.Parse(capturedBody);
        var args = doc.RootElement.GetProperty("arguments");
        args.GetProperty("speed-limit-down").GetInt32().Should().Be(50000);
        args.GetProperty("speed-limit-up").GetInt32().Should().Be(2000);
        args.GetProperty("peer-limit-global").GetInt32().Should().Be(2000);
        args.GetProperty("peer-limit-per-torrent").GetInt32().Should().Be(80);
        args.GetProperty("upload-slots-per-torrent").GetInt32().Should().Be(100);
        args.GetProperty("download-queue-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("download-queue-size").GetInt32().Should().Be(50);
    }

    [Test]
    public async Task ConfigureSessionSettingsAsync_WhenAnonymousMode_DisablesDhtPexAndLpd()
    {
        this.configService.AnonymousMode.Returns(true);
        this.configService.EnableDht.Returns(true);
        this.configService.EnablePex.Returns(true);
        this.configService.EnableLpd.Returns(true);

        string capturedBody = null;
        var handler = new MockHttpMessageHandler(req =>
        {
            capturedBody = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        await engine.ConfigureSessionSettingsAsync();

        using var doc = JsonDocument.Parse(capturedBody);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("dht-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("pex-enabled").GetBoolean().Should().BeFalse();
        args.GetProperty("lpd-enabled").GetBoolean().Should().BeFalse();
    }

    [Test]
    public void MapTransmissionEncryptionPreference_MapsLeecharrModesToTransmissionRpc()
    {
        EmbeddedTransmissionEngine.MapTransmissionEncryptionPreference("requireEncrypted").Should().Be("required");
        EmbeddedTransmissionEngine.MapTransmissionEncryptionPreference("preferEncrypted").Should().Be("preferred");
        EmbeddedTransmissionEngine.MapTransmissionEncryptionPreference("Disabled").Should().Be("allowed");
    }

    [Test]
    public void ResolveConnectedPeerCountsFromTransmissionPoll_CountsPeersByProgress_NotActiveTransfers()
    {
        using var torrentDoc = JsonDocument.Parse("{\"peersConnected\":2,\"peersSendingToUs\":1,\"peersGettingFromUs\":0}");
        var peers = new List<PeerInfo>
        {
            new() { Progress = 1.0 },
            new() { Progress = 0.5 },
        };

        var counts = EmbeddedTransmissionEngine.ResolveConnectedPeerCountsFromTransmissionPoll(torrentDoc.RootElement, peers);

        counts.Seeders.Should().Be(1);
        counts.Leechers.Should().Be(1);
    }

    [Test]
    public void ResolveConnectedPeerCountsFromTransmissionPoll_WhenPeerListEmpty_UsesPeersConnectedTotal()
    {
        using var torrentDoc = JsonDocument.Parse("{\"peersConnected\":4,\"peersSendingToUs\":0,\"peersGettingFromUs\":0}");

        var counts = EmbeddedTransmissionEngine.ResolveConnectedPeerCountsFromTransmissionPoll(torrentDoc.RootElement, null);

        counts.Seeders.Should().Be(0);
        counts.Leechers.Should().Be(4);
    }

    [Test]
    public void TransmissionTorrentFilePathsMatch_RequiresExactPath_NotSuffix()
    {
        EmbeddedTransmissionEngine.TransmissionTorrentFilePathsMatch("movie.mkv", "extras/movie.mkv").Should().BeFalse();
        EmbeddedTransmissionEngine.TransmissionTorrentFilePathsMatch("Season 1/episode.mkv", "episode.mkv").Should().BeFalse();
        EmbeddedTransmissionEngine.TransmissionTorrentFilePathsMatch("movie.mkv", "movie.mkv").Should().BeTrue();
        EmbeddedTransmissionEngine.TransmissionTorrentFilePathsMatch("\\Season 1\\episode.mkv", "Season 1/episode.mkv").Should().BeTrue();
    }

    [Test]
    public async Task SetFilePriorityAsync_MatchesExactTorrentFilePath_NotSuffix()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            if (method == "torrent-get")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrents\":[{\"files\":[{\"name\":\"extras/movie.mkv\"},{\"name\":\"movie.mkv\"}]}]}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);
        await engine.SetFilePriorityAsync(42, "movie.mkv", 0);

        torrentSetBodies.Should().HaveCount(1);
        using var setDoc = JsonDocument.Parse(torrentSetBodies[0]);
        var filesUnwanted = setDoc.RootElement.GetProperty("arguments").GetProperty("files-unwanted");
        filesUnwanted.GetArrayLength().Should().Be(1);
        filesUnwanted[0].GetInt32().Should().Be(1);
    }

    [Test]
    public async Task NetworkBindingProviderSwitchedEvent_DispatchesBoundIpRatherThanZeroZeroZeroZero()
    {
        this.configService.NetworkInterfaceBinding.Returns("wg0");
        this.vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns(IPAddress.Parse("10.10.0.8"));

        var tcs = new TaskCompletionSource<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            tcs.TrySetResult(body);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        engine.Handle(new NetworkBindingProviderSwitchedEvent("oldProvider", "newProvider"));

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000));
        completed.Should().Be(tcs.Task, "Handle should send session-set RPC asynchronously");

        var payload = await tcs.Task;
        using var doc = JsonDocument.Parse(payload);
        var args = doc.RootElement.GetProperty("arguments");

        args.GetProperty("bind-address-ipv4").GetString().Should().Be("10.10.0.8");
        args.GetProperty("bind-address-ipv4").GetString().Should().NotBe("0.0.0.0");
    }

    [Test]
    public async Task MoveTorrentFilesAsync_SendsTorrentSetLocationRpc_WithMoveFilesParameter()
    {
        var tcs = new TaskCompletionSource<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (body.Contains("torrent-set-location"))
            {
                tcs.TrySetResult(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":7}}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);

        await engine.MoveTorrentFilesAsync(42, "/new/save/path", moveFiles: false);

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(2000));
        completed.Should().Be(tcs.Task);

        var payload = await tcs.Task;
        using var doc = JsonDocument.Parse(payload);
        doc.RootElement.GetProperty("method").GetString().Should().Be("torrent-set-location");
        var args = doc.RootElement.GetProperty("arguments");
        args.GetProperty("location").GetString().Should().Be("/new/save/path");
        args.GetProperty("move").GetBoolean().Should().BeFalse();
    }

    [Test]
    public async Task MoveTorrentFilesAsync_WhenRpcFails_RethrowsException()
    {
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (body.Contains("torrent-set-location"))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":7}}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);

        var act = async () => await engine.MoveTorrentFilesAsync(42, "/new/save/path", moveFiles: true);
        await act.Should().ThrowAsync<HttpRequestException>();
    }

    [Test]
    public async Task RemoveTrackersAsync_WhenAnnounceMatches_SendsIntegerTrackerIds()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99,\"name\":\"Test\"}}}"),
                };
            }

            if (method == "torrent-get")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrents\":[{\"trackers\":[{\"id\":3,\"announce\":\"http://tracker.example.com/announce\"}]}]}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);
        await engine.RemoveTrackersAsync(42, new[] { "http://tracker.example.com/announce" });

        torrentSetBodies.Should().HaveCount(1);
        using var setDoc = JsonDocument.Parse(torrentSetBodies[0]);
        var trackerRemove = setDoc.RootElement.GetProperty("arguments").GetProperty("trackerRemove");
        trackerRemove.GetArrayLength().Should().Be(1);
        trackerRemove[0].GetInt32().Should().Be(3);
    }

    [Test]
    public async Task RemoveTrackersAsync_WhenAnnounceDoesNotMatch_DoesNotSendTrackerRemoveRpc()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            if (method == "torrent-get")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrents\":[{\"trackers\":[{\"id\":3,\"announce\":\"http://other.example.com/announce\"}]}]}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);
        await engine.RemoveTrackersAsync(42, new[] { "http://tracker.example.com/announce" });

        torrentSetBodies.Should().BeEmpty();
    }

    [Test]
    public async Task RemoveTrackersAsync_WhenTrailingSlashDiffers_StillResolvesTrackerId()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            if (method == "torrent-get")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrents\":[{\"trackers\":[{\"id\":5,\"announce\":\"http://tracker.example.com/announce\"}]}]}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);
        await engine.RemoveTrackersAsync(42, new[] { "http://tracker.example.com/announce/" });

        torrentSetBodies.Should().HaveCount(1);
        using var setDoc = JsonDocument.Parse(torrentSetBodies[0]);
        setDoc.RootElement.GetProperty("arguments").GetProperty("trackerRemove")[0].GetInt32().Should().Be(5);
    }

    [Test]
    public async Task RenameFileAsync_CallsTorrentRenamePathAndReturnsTrue()
    {
        var rpcMethods = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            rpcMethods.Add(method!);

            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);

        var result = await engine.RenameFileAsync(42, "folder/old.mkv", "folder/new.mkv");

        result.Should().BeTrue();
        rpcMethods.Should().Contain("torrent-rename-path");
    }

    [Test]
    public async Task DisconnectPeerAsync_WhenPeerConnected_StopStartsTorrentAndReturnsTrue()
    {
        var rpcMethods = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            rpcMethods.Add(method!);

            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);

        var task = (TransmissionDownloadTask)engine.GetTask(42)!;
        task.SetPeers(new List<PeerInfo> { new() { Ip = "10.0.0.5", Port = 6881 } });

        var result = await task.DisconnectPeerAsync("10.0.0.5");

        result.Should().BeTrue();
        rpcMethods.Should().Contain("torrent-stop");
        rpcMethods.Should().Contain("torrent-start");
        task.GetPeers().Should().BeEmpty();
    }

    [Test]
    public async Task SetTorrentPrivateStatusAsync_SendsTorrentSetWithIsPrivate()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        await engine.AddTorrentAsync(torrent);
        await engine.SetTorrentPrivateStatusAsync(42, true);

        torrentSetBodies.Should().HaveCount(1);
        using var setDoc = JsonDocument.Parse(torrentSetBodies[0]);
        setDoc.RootElement.GetProperty("method").GetString().Should().Be("torrent-set");
        var args = setDoc.RootElement.GetProperty("arguments");
        args.GetProperty("isPrivate").GetBoolean().Should().BeTrue();
        args.GetProperty("ids").GetArrayLength().Should().Be(1);
        args.GetProperty("ids")[0].GetInt64().Should().Be(99);
    }

    [Test]
    public async Task SetSuperSeedingAsync_SendsTorrentSetWithSeedMode()
    {
        var torrentSetBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            if (method == "torrent-set")
            {
                torrentSetBodies.Add(body);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 43, InfoHash = "0123456789abcdef0123456789abcdef01234568", Name = "SuperSeed" };
        await engine.AddTorrentAsync(torrent);
        await engine.SetSuperSeedingAsync(43, true);

        torrentSetBodies.Should().HaveCount(1);
        using var setDoc = JsonDocument.Parse(torrentSetBodies[0]);
        var args = setDoc.RootElement.GetProperty("arguments");
        args.GetProperty("seedMode").GetBoolean().Should().BeTrue();

        var task = (TransmissionDownloadTask)engine.GetTask(43)!;
        task.IsSuperSeeding.Should().BeTrue();
    }

    [Test]
    public async Task VpnKillSwitch_StopRpc_TargetsManagedTorrentIdsOnly()
    {
        var stopBodies = new List<string>();
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-stop")
            {
                stopBodies.Add(body);
            }

            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);
        await engine.StartAsync();

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        var task = (TransmissionDownloadTask)await engine.AddTorrentAsync(torrent);
        task.Status = TorrentStatus.Downloading;

        engine.Handle(new VpnKillSwitchTriggeredEvent("tun0"));
        for (var i = 0; i < 50 && stopBodies.Count == 0; i++)
        {
            await Task.Delay(20);
        }

        stopBodies.Should().HaveCount(1);
        using var stopDoc = JsonDocument.Parse(stopBodies[0]);
        var args = stopDoc.RootElement.GetProperty("arguments");
        args.TryGetProperty("ids", out var ids).Should().BeTrue();
        ids.GetArrayLength().Should().Be(1);
        ids[0].GetInt64().Should().Be(99);
    }

    [Test]
    public async Task VpnKillSwitch_RestoreStartsTorrentsAfterStopRpcCompletes()
    {
        var rpcOrder = new List<string>();
        var releaseStop = new ManualResetEventSlim(false);
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-stop")
            {
                releaseStop.Wait(TimeSpan.FromSeconds(5));
                rpcOrder.Add(method!);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
                };
            }

            if (method == "torrent-start")
            {
                rpcOrder.Add(method!);
            }

            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{\"torrent-added\":{\"id\":99}}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);
        await engine.StartAsync();

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        var task = (TransmissionDownloadTask)await engine.AddTorrentAsync(torrent);
        task.Status = TorrentStatus.Downloading;

        engine.Handle(new VpnKillSwitchTriggeredEvent("tun0"));
        await Task.Delay(50);
        engine.Handle(new VpnInterfaceRestoredEvent("tun0"));

        for (var i = 0; i < 50 && rpcOrder.Count < 2; i++)
        {
            await Task.Delay(20);
        }

        releaseStop.Set();

        for (var i = 0; i < 50 && rpcOrder.Count < 2; i++)
        {
            await Task.Delay(20);
        }

        rpcOrder.Should().Equal("torrent-stop", "torrent-start");
    }

    [Test]
    public async Task SwitchVersionAsync_SupportedVersion_ReturnsTrue()
    {
        using var engine = this.CreateEngine();

        (await engine.SwitchVersionAsync("4.0.5")).Should().BeTrue();
        (await engine.SwitchVersionAsync("4.0.5 (transmission-daemon)")).Should().BeTrue();
        engine.ActiveVersion.Should().Be("4.0.5");
    }

    [Test]
    public async Task SwitchVersionAsync_UnsupportedVersionPrefix_ReturnsFalse()
    {
        using var engine = this.CreateEngine();

        (await engine.SwitchVersionAsync("4.9.9")).Should().BeFalse();
    }

    [Test]
    public async Task StartAsync_WhenRpcUnreachable_DoesNotMarkEngineRunning()
    {
        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var act = async () => await engine.StartAsync();
        await act.Should().ThrowAsync<HttpRequestException>();

        engine.GetEngineMetrics().IsRunning.Should().BeFalse();
    }

    [Test]
    public async Task AddTorrentAsync_WhenTorrentAddRpcFails_DoesNotKeepLocalTask()
    {
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"duplicate torrent\",\"arguments\":{}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 42, InfoHash = "0123456789abcdef0123456789abcdef01234567", Name = "Test" };
        var act = async () => await engine.AddTorrentAsync(torrent);
        await act.Should().ThrowAsync<InvalidOperationException>();

        engine.GetTask(42).Should().BeNull();
        engine.GetEngineMetrics().ActiveTorrents.Should().Be(0);
    }

    [Test]
    public async Task AddTorrentAsync_WhenTorrentAddSucceedsWithoutId_DoesNotKeepLocalTask()
    {
        var handler = new MockHttpMessageHandler(req =>
        {
            var body = req.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;
            using var doc = JsonDocument.Parse(body);
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "torrent-add")
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"result\":\"success\",\"arguments\":{}}"),
            };
        });

        using var httpClient = new HttpClient(handler);
        using var engine = this.CreateEngine(httpClient);

        var torrent = new Torrent { Id = 43, InfoHash = "0123456789abcdef0123456789abcdef01234568", Name = "Test" };
        var act = async () => await engine.AddTorrentAsync(torrent);
        await act.Should().ThrowAsync<InvalidOperationException>();

        engine.GetTask(43).Should().BeNull();
    }

    [Test]
    public void Dispose_releases_injected_sync_cts_and_daemon_process()
    {
        using var engine = this.CreateEngine();
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var ctsField = typeof(EmbeddedTransmissionEngine).GetField("syncCts", flags);
        var processField = typeof(EmbeddedTransmissionEngine).GetField("daemonProcess", flags);

        var cts = new CancellationTokenSource();
        var psi = new ProcessStartInfo
        {
            FileName = OperatingSystem.IsWindows() ? "cmd.exe" : "true",
            Arguments = OperatingSystem.IsWindows() ? "/c exit" : string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        var process = Process.Start(psi);
        process.Should().NotBeNull();
        process.WaitForExit(2000);
        ctsField.SetValue(engine, cts);
        processField.SetValue(engine, process);

        var disposeBool = typeof(EmbeddedTransmissionEngine).GetMethod(
            "Dispose",
            flags,
            null,
            new[] { typeof(bool) },
            null);
        disposeBool.Invoke(engine, new object[] { false });
        ctsField.GetValue(engine).Should().BeSameAs(cts);
        processField.GetValue(engine).Should().BeSameAs(process);

        engine.Dispose();
        ctsField.GetValue(engine).Should().BeNull();
        processField.GetValue(engine).Should().BeNull();
    }

    private EmbeddedTransmissionEngine CreateEngine(HttpClient client = null)
    {
        return new EmbeddedTransmissionEngine(
            this.configService,
            this.storagePathService,
            this.categoryService,
            this.diskProvider,
            this.eventAggregator,
            this.networkBindingService,
            this.vpnKillSwitchService,
            this.blocklistService,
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
