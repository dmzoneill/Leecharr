// Copyright (c) FeedItOut. All rights reserved.

using System.Net;
using System.Net.Sockets;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Network.Binding;
using NzbDrone.Core.Network.Vpn;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class TorrentEngineNetworkHelperTest
{
    [Test]
    public void ResolveBoundIpv4Address_WhenDirectIpv4Configured_ReturnsDirectIp()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns("192.168.1.150");

        var ip = TorrentEngineNetworkHelper.ResolveBoundIpv4Address(
            false,
            Substitute.For<IVpnKillSwitchService>(),
            configService,
            Substitute.For<INetworkBindingService>());

        ip.Should().Be("192.168.1.150");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenDirectIpv6Configured_ReturnsDirectIp()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns("2001:db8::10");

        var ip = TorrentEngineNetworkHelper.ResolveBoundIpv4Address(
            false,
            Substitute.For<IVpnKillSwitchService>(),
            configService,
            Substitute.For<INetworkBindingService>());

        ip.Should().Be("2001:db8::10");
        ip.Should().NotBe("127.0.0.1");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenNoInterfaceConfigured_AndVpnIpAvailable_ReturnsVpnIp()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns(string.Empty);
        configService.BindInterface.Returns("Any");
        var vpnKillSwitchService = Substitute.For<IVpnKillSwitchService>();
        vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns(IPAddress.Parse("10.169.0.202"));

        var ip = TorrentEngineNetworkHelper.ResolveBoundIpv4Address(
            false,
            vpnKillSwitchService,
            configService,
            Substitute.For<INetworkBindingService>());

        ip.Should().Be("10.169.0.202");
        ip.Should().NotBe("0.0.0.0");
    }

    [Test]
    public void ResolveBoundIpv4Address_WhenNoInterfaceConfigured_AndNoVpn_ReturnsAnyIpv4()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns(string.Empty);
        configService.BindInterface.Returns(string.Empty);
        var vpnKillSwitchService = Substitute.For<IVpnKillSwitchService>();
        vpnKillSwitchService.GetVpnInterfaceIpAddress(AddressFamily.InterNetwork)
            .Returns((IPAddress)null);

        var ip = TorrentEngineNetworkHelper.ResolveBoundIpv4Address(
            false,
            vpnKillSwitchService,
            configService,
            Substitute.For<INetworkBindingService>());

        ip.Should().Be("0.0.0.0");
    }

    [Test]
    public void ResolveOutgoingInterfaces_WhenNamedVpnInterface_IncludesDeviceAndAddress()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns("wg0");

        var outgoing = TorrentEngineNetworkHelper.ResolveOutgoingInterfaces("10.169.0.202", configService);

        outgoing.Should().Be("wg0,10.169.0.202");
    }

    [Test]
    public void ResolveOutgoingInterfaces_WhenWildcardBound_ReturnsEmpty()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns("wg0");

        TorrentEngineNetworkHelper.ResolveOutgoingInterfaces("0.0.0.0", configService).Should().BeEmpty();
        TorrentEngineNetworkHelper.ResolveOutgoingInterfaces("::", configService).Should().BeEmpty();
    }

    [Test]
    public void ResolveOutgoingInterfaces_WhenInterfaceIsTheIp_ReturnsIpOnly()
    {
        var configService = Substitute.For<IConfigService>();
        configService.NetworkInterfaceBinding.Returns("10.169.0.202");

        var outgoing = TorrentEngineNetworkHelper.ResolveOutgoingInterfaces("10.169.0.202", configService);

        outgoing.Should().Be("10.169.0.202");
    }

}
