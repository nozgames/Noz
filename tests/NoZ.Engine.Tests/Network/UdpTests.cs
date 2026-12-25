//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform;
using Xunit;

namespace NoZ.Network.Tests;

public class UdpTests
{
    private static NetAddress Local(ushort port) => NetAddress.IPv4(127, 0, 0, 1, port);

    private static bool ReceiveWithin(UdpTransport t, byte[] buffer, out NetAddress from, out int length, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (t.TryReceive(out from, buffer, out length)) return true;
            Thread.Sleep(1);
        }
        from = default;
        length = 0;
        return false;
    }

    [Fact, Trait("Binds", "loopback")]
    public void Datagrams_RoundTrip_On127001()
    {
        using var a = new UdpTransport(0, loopbackOnly: true);
        using var b = new UdpTransport(0, loopbackOnly: true);
        var buffer = new byte[NetConstants.MaxReceiveSize];

        Assert.True(a.Send(Local(b.Port), [1, 2, 3, 4]));
        Assert.True(ReceiveWithin(b, buffer, out var from, out var len));
        Assert.Equal(4, len);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer[..4]);
        Assert.Equal(NetAddressKind.IPv4, from.Kind);
        Assert.Equal(a.Port, from.Port);

        // Reply to the address we got.
        Assert.True(b.Send(from, [9]));
        Assert.True(ReceiveWithin(a, buffer, out _, out len));
        Assert.Equal(1, len);
    }

    [Fact, Trait("Only", "PC"), Trait("Why", "binds a socket on every interface"), Trait("Binds", "loopback")]
    public void DualStack_Socket_TalksIPv4()
    {
        using var a = new UdpTransport(0);
        using var b = new UdpTransport(0, loopbackOnly: true);
        var buffer = new byte[NetConstants.MaxReceiveSize];

        Assert.True(a.Send(Local(b.Port), [5, 6]));
        Assert.True(ReceiveWithin(b, buffer, out var from, out var len));
        Assert.Equal(2, len);
        Assert.Equal(a.Port, from.Port);

        Assert.True(b.Send(Local(a.Port), [7]));
        Assert.True(ReceiveWithin(a, buffer, out from, out len));
        Assert.Equal(NetAddressKind.IPv4, from.Kind);
        Assert.Equal(Local(b.Port), from);
    }

    [Fact, Trait("Binds", "loopback")]
    public void NoData_ReturnsFalse_WithoutBlocking()
    {
        using var a = new UdpTransport(0, loopbackOnly: true);
        Assert.False(a.TryReceive(out _, new byte[1500], out _));
    }

    [Fact, Trait("Binds", "loopback")]
    public void SendToClosedPort_DoesNotBreakReceive()
    {
        using var a = new UdpTransport(0, loopbackOnly: true);
        ushort closedPort;
        using (var tmp = new UdpTransport(0, loopbackOnly: true)) closedPort = tmp.Port;
        a.Send(Local(closedPort), [1]);
        Thread.Sleep(20);
        Assert.False(a.TryReceive(out _, new byte[1500], out _));
    }

    [Fact, Trait("Binds", "loopback")]
    public void ServerAndClient_ConnectOverUdp()
    {
        using var serverSocket = new UdpTransport(NetAddress.LoopbackIPv4(0));
        using var clientSocket = new UdpTransport(NetAddress.LoopbackIPv4(0));
        var server = new NetServer(NetServerConfig.Default, 3);
        server.AddTransport(serverSocket);
        server.SetGamestate("udp"u8, 0);
        var client = new NetClient(NetClientConfig.Default, 4);
        client.Connect(clientSocket, Local(serverSocket.Port), "udp-player"u8, 0);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var messages = 0;
        while (sw.ElapsedMilliseconds < 5000 && messages < 20)
        {
            var now = (int)sw.ElapsedMilliseconds;
            server.Poll(now);
            while (server.TryGetEvent(out var e))
                if (e.Type == NetEventType.ClientActive)
                    Assert.Equal("udp-player"u8.ToArray(), server.GetUserInfo(e.Slot).ToArray());

            client.Poll(now);
            while (client.TryGetEvent(out var e))
                if (e.Type == NetEventType.Message) messages++;

            if (client.State == NetClientState.Active)
                server.Send(client.Slot, [42], now);
            Thread.Sleep(2);
        }

        Assert.Equal(NetClientState.Active, client.State);
        Assert.True(messages >= 20);
        client.Disconnect((int)sw.ElapsedMilliseconds);
    }

    [Fact, Trait("Binds", "loopback")]
    public void BindLoopback_ReportsLoopbackAddress()
    {
        using var a = new UdpTransport(NetAddress.LoopbackIPv4(0));
        Assert.False(a.IsDualMode);
        Assert.NotEqual(0, a.Port);
        Assert.Equal(NetAddress.LoopbackIPv4(a.Port), a.LocalAddress);
        Assert.True(a.LocalAddress.IsLocalHost);
    }

    [Fact, Trait("Binds", "loopback")]
    public void BindIPv6Loopback_RoundTrips_AndRefusesIPv4()
    {
        if (!System.Net.Sockets.Socket.OSSupportsIPv6) return;
        using var a = new UdpTransport(NetAddress.LoopbackIPv6(0));
        using var b = new UdpTransport(NetAddress.LoopbackIPv6(0));
        Assert.Equal(NetAddress.LoopbackIPv6(a.Port), a.LocalAddress);
        var buffer = new byte[NetConstants.MaxReceiveSize];

        Assert.True(a.Send(NetAddress.LoopbackIPv6(b.Port), [3]));
        Assert.True(ReceiveWithin(b, buffer, out var from, out var len));
        Assert.Equal(1, len);
        Assert.Equal(NetAddress.LoopbackIPv6(a.Port), from);

        // An IPv6-only socket can't address IPv4 peers.
        Assert.False(a.Send(Local(b.Port), [1]));
    }

    [Fact]
    public void Bind_RejectsNonIPAddresses()
    {
        Assert.Throws<ArgumentException>(() => new UdpTransport(NetAddress.Loopback(1)));
        Assert.Throws<ArgumentException>(() => new UdpTransport(NetAddress.Steam(1234)));
    }

    [Fact]
    public void AddressClassification()
    {
        Assert.True(NetAddress.AnyIP(5).IsAnyIP);
        Assert.False(NetAddress.AnyIP(5).IsLocalHost);
        Assert.True(NetAddress.IPv6(new byte[16], 5).IsAnyIP);
        Assert.False(NetAddress.LoopbackIPv4(5).IsAnyIP);
        Assert.False(NetAddress.Loopback(0).IsAnyIP);

        Assert.True(NetAddress.LoopbackIPv4(5).IsLocalHost);
        Assert.True(NetAddress.IPv4(127, 1, 2, 3, 5).IsLocalHost);
        Assert.True(NetAddress.LoopbackIPv6(5).IsLocalHost);
        Assert.True(NetAddress.Loopback(2).IsLocalHost);
        Assert.False(NetAddress.IPv4(10, 0, 0, 2, 5).IsLocalHost);
        Assert.False(NetAddress.Steam(1234).IsLocalHost);
        Assert.True(NetAddress.TryParse("[::1]:80", 1, out var v6));
        Assert.Equal(NetAddress.LoopbackIPv6(80), v6);
    }

    [Fact]
    public void ParseAddress()
    {
        Assert.True(NetAddress.TryParse("127.0.0.1:27960", 1, out var a));
        Assert.Equal(Local(27960), a);
        Assert.True(NetAddress.TryParse("10.0.0.2", 5000, out a));
        Assert.Equal(NetAddress.IPv4(10, 0, 0, 2, 5000), a);
        Assert.True(NetAddress.TryParse("[::1]:80", 1, out a));
        Assert.Equal(NetAddressKind.IPv6, a.Kind);
        Assert.Equal(80, a.Port);
        Assert.True(NetAddress.TryParse("loopback:2", 1, out a));
        Assert.Equal(NetAddress.Loopback(2), a);
        Assert.False(NetAddress.TryParse("", 1, out _));
    }
}
