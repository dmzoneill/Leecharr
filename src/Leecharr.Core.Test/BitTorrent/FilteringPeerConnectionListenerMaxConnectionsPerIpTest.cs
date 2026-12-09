// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Net;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Configuration;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class FilteringPeerConnectionListenerMaxConnectionsPerIpTest
{
    [Test]
    public void MaxConnectionsPerIp_WhenConfiguredValueIsPositive_ReturnsConfiguredValue()
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(8);

        var listener = CreateListener(maxConnectionsPerIp: 3, configService: configService);

        listener.MaxConnectionsPerIp.Should().Be(8);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void MaxConnectionsPerIp_WhenConfiguredValueIsNotPositive_FallsBackToConstructorValue(int configured)
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(configured);

        var listener = CreateListener(maxConnectionsPerIp: 3, configService: configService);

        listener.MaxConnectionsPerIp.Should().Be(3);
    }

    [Test]
    public void MaxConnectionsPerIp_WhenNoConfigService_FallsBackToConstructorValue()
    {
        var listener = CreateListener(maxConnectionsPerIp: 3);

        listener.MaxConnectionsPerIp.Should().Be(3);
    }

    [TestCase(0)]
    [TestCase(-4)]
    public void MaxConnectionsPerIp_WhenConstructorValueIsNotPositive_DefaultsToFive(int constructorValue)
    {
        var listener = CreateListener(maxConnectionsPerIp: constructorValue);

        listener.MaxConnectionsPerIp.Should().Be(5);
    }

    [Test]
    public void MaxConnectionsPerIp_WhenConfigChanges_NextReadReturnsNewValue()
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(2);

        var listener = CreateListener(maxConnectionsPerIp: 5, configService: configService);
        listener.MaxConnectionsPerIp.Should().Be(2);

        configService.MaxConnectionsPerIp.Returns(7);
        listener.MaxConnectionsPerIp.Should().Be(7);

        configService.MaxConnectionsPerIp.Returns(0);
        listener.MaxConnectionsPerIp.Should().Be(5);
    }

    [Test]
    public void IncomingConnection_WhenConfiguredLimitIsOne_RejectsSecondConnectionFromSameIp()
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(1);

        var innerListener = Substitute.For<MonoTorrent.Connections.Peer.IPeerConnectionListener>();
        var listener = CreateListener(innerListener, maxConnectionsPerIp: 5, configService: configService);

        var receivedCount = 0;
        listener.ConnectionReceived += (_, _) => receivedCount++;

        var first = new FakePeerConnection("192.168.1.80", 4001);
        var second = new FakePeerConnection("192.168.1.80", 4002);
        RaiseIncoming(innerListener, first);
        RaiseIncoming(innerListener, second);

        receivedCount.Should().Be(1);
        first.Disposed.Should().BeFalse();
        second.Disposed.Should().BeTrue();
        listener.GetActiveConnections("192.168.1.80").Should().Be(1);
    }

    [Test]
    public void IncomingConnection_WhenConfigLimitIsLowered_EnforcesNewLimitOnNextConnection()
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(3);

        var innerListener = Substitute.For<MonoTorrent.Connections.Peer.IPeerConnectionListener>();
        var listener = CreateListener(innerListener, maxConnectionsPerIp: 5, configService: configService);

        var receivedCount = 0;
        listener.ConnectionReceived += (_, _) => receivedCount++;

        RaiseIncoming(innerListener, new FakePeerConnection("192.168.1.90", 5001));
        RaiseIncoming(innerListener, new FakePeerConnection("192.168.1.90", 5002));
        receivedCount.Should().Be(2);

        configService.MaxConnectionsPerIp.Returns(2);

        var third = new FakePeerConnection("192.168.1.90", 5003);
        RaiseIncoming(innerListener, third);

        receivedCount.Should().Be(2);
        third.Disposed.Should().BeTrue();
        listener.GetActiveConnections("192.168.1.90").Should().Be(2);
    }

    [Test]
    public void IncomingConnection_WhenConfiguredValueIsZero_EnforcesConstructorLimit()
    {
        var configService = Substitute.For<IConfigService>();
        configService.MaxConnectionsPerIp.Returns(0);

        var innerListener = Substitute.For<MonoTorrent.Connections.Peer.IPeerConnectionListener>();
        var listener = CreateListener(innerListener, maxConnectionsPerIp: 1, configService: configService);

        var receivedCount = 0;
        listener.ConnectionReceived += (_, _) => receivedCount++;

        var first = new FakePeerConnection("192.168.1.95", 6001);
        var second = new FakePeerConnection("192.168.1.95", 6002);
        RaiseIncoming(innerListener, first);
        RaiseIncoming(innerListener, second);

        receivedCount.Should().Be(1);
        second.Disposed.Should().BeTrue();
    }

    private static FilteringPeerConnectionListener CreateListener(
        MonoTorrent.Connections.Peer.IPeerConnectionListener innerListener = null,
        int maxConnectionsPerIp = 5,
        IConfigService configService = null)
    {
        return new FilteringPeerConnectionListener(
            innerListener ?? Substitute.For<MonoTorrent.Connections.Peer.IPeerConnectionListener>(),
            maxConnectionsPerIp: maxConnectionsPerIp,
            maxHalfOpenConnections: 50,
            configService: configService);
    }

    private static void RaiseIncoming(
        MonoTorrent.Connections.Peer.IPeerConnectionListener innerListener,
        FakePeerConnection connection)
    {
        innerListener.ConnectionReceived += Raise.Event<EventHandler<MonoTorrent.Connections.Peer.PeerConnectionEventArgs>>(
            innerListener,
            new MonoTorrent.Connections.Peer.PeerConnectionEventArgs(connection, null));
    }

    private sealed class FakePeerConnection : MonoTorrent.Connections.Peer.IPeerConnection, IDisposable
    {
        public FakePeerConnection(string ip, int port)
        {
            this.EndPoint = new IPEndPoint(IPAddress.Parse(ip), port);
            this.Uri = new Uri($"ipv4://{ip}:{port}");
        }

        public bool Disposed { get; private set; }

        public bool CanReconnect => false;

        public bool IsIncoming => true;

        public IPEndPoint EndPoint { get; set; }

        public Uri Uri { get; set; }

        public ReadOnlyMemory<byte> AddressBytes => new byte[4];

        public ReusableTasks.ReusableTask ConnectAsync() => default;

        public ReusableTasks.ReusableTask<int> ReceiveAsync(Memory<byte> buffer) => default;

        public ReusableTasks.ReusableTask<int> SendAsync(Memory<byte> buffer) => default;

        public void Dispose()
        {
            this.Disposed = true;
        }
    }
}
