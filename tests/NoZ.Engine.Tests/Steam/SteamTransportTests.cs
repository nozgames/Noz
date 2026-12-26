//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform.Steam;
using Xunit;

namespace NoZ.Network.Tests;

// SteamTransport against FakeSteam (Steam's sockets without Steam), and our NetServer and
// NetClient over it: the table, the requests, the reasons, the closing order, and that the other
// side learns at once when a peer leaves or vanishes.
public class SteamTransportTests
{
    private static (FakeSteamNetwork net, FakeSteam host, SteamTransport listen) Host(int capacity = 3)
    {
        var net = new FakeSteamNetwork();
        var host = net.Add(FakeSteam.IdA);
        var listen = SteamTransport.Listen(host, host.SteamId, capacity)!;
        host.Transport = listen;
        return (net, host, listen);
    }

    private static (FakeSteam player, SteamTransport transport) Join(FakeSteamNetwork net, ulong id, ulong hostId = FakeSteam.IdA)
    {
        var player = net.Add(id);
        var t = SteamTransport.Connect(player, player.SteamId, hostId)!;
        player.Transport = t;
        return (player, t);
    }

    [Fact]
    public void Listen_Accepts_Connects_AndCarriesMessagesBothWays()
    {
        var (net, host, listen) = Host();
        var (player, client) = Join(net, FakeSteam.IdB);
        net.Dispatch();     // the request reaches the host: accepted
        net.Dispatch();     // both connected
        Assert.Equal(1, listen.Requests);
        Assert.Equal(1, listen.Accepted);
        Assert.Equal(SteamTransport.PeerState.Connected, listen.Peers[0].State);
        Assert.True(listen.Peers[0].Relayed);
        Assert.True(listen.Peers[0].Inbound);
        Assert.Equal(1200, listen.Peers[0].MtuDataSize);
        Assert.Equal(SteamTransport.PeerState.Connected, client.Peers[0].State);
        Assert.Equal(NetAddress.Steam(FakeSteam.IdB), client.LocalAddress);

        Assert.True(client.Send(NetAddress.Steam(FakeSteam.IdA), [1, 2, 3]));
        var buffer = new byte[NetConstants.MaxReceiveSize];
        Assert.True(listen.TryReceive(out var from, buffer, out var length));
        Assert.Equal(NetAddress.Steam(FakeSteam.IdB), from);
        Assert.Equal([1, 2, 3], buffer[..length]);

        Assert.True(listen.Send(from, [9]));
        Assert.True(client.TryReceive(out from, buffer, out length));
        Assert.Equal(NetAddress.Steam(FakeSteam.IdA), from);
        Assert.Equal(1, length);
        Assert.False(client.TryReceive(out _, buffer, out _));
    }

    [Fact]
    public void Send_RefusesWhatIsNotAPeer_AndCountsSplitMessages()
    {
        var (net, host, listen) = Host();
        Join(net, FakeSteam.IdB);
        net.Dispatch();
        net.Dispatch();
        Assert.False(listen.Send(NetAddress.Steam(FakeSteam.IdC), [1]));            // nobody of that number
        Assert.False(listen.Send(NetAddress.LoopbackIPv4(27960), [1]));             // not a Steam address
        Assert.False(listen.Send(NetAddress.Steam(FakeSteam.IdB), new byte[NetConstants.MaxPacketSize + 1]));

        host.MtuDataSize = 1100;    // what a smaller relayed packet would allow: our 1200 is split
        var (_, other) = Join(net, FakeSteam.IdC);
        net.Dispatch();
        net.Dispatch();
        var peer = NetAddress.Steam(FakeSteam.IdC);
        Assert.True(listen.Send(peer, new byte[NetConstants.MaxPacketSize]));
        Assert.True(listen.Send(peer, new byte[500]));
        var p = listen.Peers[1];
        Assert.Equal(FakeSteam.IdC, p.SteamId);
        Assert.Equal(2, p.MessagesSent);
        Assert.Equal(1, p.MessagesOverMtu);
        Assert.Equal(NetConstants.MaxPacketSize, p.LargestMessage);
    }

    [Fact]
    public void Receive_DropsWhatIsLargerThanTheBuffer()
    {
        var (net, host, listen) = Host();
        Join(net, FakeSteam.IdB);
        net.Dispatch();
        net.Dispatch();
        host.DeliverOversize(host.ConnOf(FakeSteam.IdB), 4000);
        Assert.True(listen.TryReceive(out _, new byte[NetConstants.MaxReceiveSize], out var length));
        Assert.Equal(0, length);
        Assert.Equal(1, listen.ReceivedTooLarge);
        Assert.False(listen.TryReceive(out _, new byte[NetConstants.MaxReceiveSize], out _));
    }

    [Fact]
    public void Full_RefusesWithServerFull()
    {
        var (net, host, listen) = Host(capacity: 1);
        Join(net, FakeSteam.IdB);
        net.Dispatch();
        net.Dispatch();
        var (late, lateTransport) = Join(net, FakeSteam.IdC);
        net.Dispatch();     // the host refuses: closed with 1000 + ServerFull
        Assert.Equal(1, listen.Refused);
        Assert.Contains(host.Calls, c => c.EndsWith($" {SteamCodes.EndAppMin + (int)NetDisconnectReason.ServerFull}", StringComparison.Ordinal));
        net.Dispatch();     // the late player hears it
        Assert.True(lateTransport.TryGetLost(out var lost, out var reason));
        Assert.Equal(NetAddress.Steam(FakeSteam.IdA), lost);
        Assert.Equal(NetDisconnectReason.ServerFull, reason);
    }

    [Fact]
    public void ASecondConnection_FromTheSameAccount_ReplacesTheFirst()
    {
        var (net, host, listen) = Host();
        var (first, _) = Join(net, FakeSteam.IdB);
        net.Dispatch();
        net.Dispatch();
        var firstConn = listen.Peers[0].Conn;
        // The same account again (a restarted game): a new endpoint with the same number.
        var again = net.Add(FakeSteam.IdB);
        again.Transport = SteamTransport.Connect(again, FakeSteam.IdB, FakeSteam.IdA);
        net.Dispatch();
        Assert.True(listen.TryGetLost(out var lost, out var reason));
        Assert.Equal(NetAddress.Steam(FakeSteam.IdB), lost);
        Assert.Equal(NetDisconnectReason.ClientDisconnect, reason);
        Assert.Equal(1, listen.ConnectedCount);
        foreach (var p in listen.Peers)
            Assert.NotEqual(firstConn, p.Conn);
        Assert.Contains(host.Calls, c => c == $"close {firstConn} {SteamCodes.EndAppMin + (int)NetDisconnectReason.ClientDisconnect} linger");
    }

    [Theory]
    [InlineData(SteamConnState.ClosedByPeer, 1000 + (int)NetDisconnectReason.ServerDisconnect, true, NetDisconnectReason.ServerDisconnect)]
    [InlineData(SteamConnState.ClosedByPeer, 1000 + (int)NetDisconnectReason.ClientDisconnect, true, NetDisconnectReason.ClientDisconnect)]
    [InlineData(SteamConnState.ClosedByPeer, 1000 + (int)NetDisconnectReason.ServerFull, false, NetDisconnectReason.ServerFull)]
    [InlineData(SteamConnState.ClosedByPeer, 1000 + (int)NetDisconnectReason.Timeout, true, NetDisconnectReason.Timeout)]
    [InlineData(SteamConnState.ClosedByPeer, 1000, true, NetDisconnectReason.PeerClosed)]          // App_Generic: not one of ours
    [InlineData(SteamConnState.ClosedByPeer, 1999, true, NetDisconnectReason.PeerClosed)]
    [InlineData(SteamConnState.ClosedByPeer, 0, true, NetDisconnectReason.PeerClosed)]             // its listen socket closed under it
    [InlineData(SteamConnState.ClosedByPeer, 5008, true, NetDisconnectReason.PeerClosed)]
    [InlineData(SteamConnState.ProblemDetectedLocally, 4001, true, NetDisconnectReason.Timeout)]
    [InlineData(SteamConnState.ProblemDetectedLocally, 5003, true, NetDisconnectReason.Timeout)]
    [InlineData(SteamConnState.ProblemDetectedLocally, 5005, true, NetDisconnectReason.ConnectionProblem)]   // Misc_SteamConnectivity
    [InlineData(SteamConnState.ProblemDetectedLocally, 3001, true, NetDisconnectReason.ConnectionProblem)]   // Local_OfflineMode
    [InlineData(SteamConnState.ProblemDetectedLocally, 5003, false, NetDisconnectReason.ConnectFailed)]     // never connected: no route, no host
    public void ReasonFor_MapsSteamsEndToOurs(SteamConnState state, int endReason, bool everConnected, NetDisconnectReason expected)
    {
        var s = new SteamConnStatus { State = state, EndReason = endReason };
        Assert.Equal(expected, SteamTransport.ReasonFor(s, everConnected));
    }

    // The order Valve asks for: each connection with our reason and lingering, then the
    // listen socket (which, closed first, would cut everyone off without a word), then the group.
    [Fact]
    public void Dispose_ClosesConnectionsFirst_ThenTheListenSocket_ThenThePollGroup()
    {
        var (net, host, listen) = Host();
        var (_, b) = Join(net, FakeSteam.IdB);
        var (_, c) = Join(net, FakeSteam.IdC);
        net.Dispatch();
        net.Dispatch();
        host.Calls.Clear();
        listen.Dispose();
        var bye = SteamCodes.EndAppMin + (int)NetDisconnectReason.ServerDisconnect;
        Assert.Equal(4, host.Calls.Count);
        Assert.Matches($"^close \\d+ {bye} linger$", host.Calls[0]);
        Assert.Matches($"^close \\d+ {bye} linger$", host.Calls[1]);
        Assert.StartsWith("closelisten ", host.Calls[2]);
        Assert.StartsWith("destroypollgroup ", host.Calls[3]);

        net.Dispatch();
        foreach (var t in new[] { b, c })
        {
            Assert.True(t.TryGetLost(out _, out var reason));
            Assert.Equal(NetDisconnectReason.ServerDisconnect, reason);      // not PeerClosed: the reason arrived
        }
        Assert.False(listen.Send(NetAddress.Steam(FakeSteam.IdB), [1]));
    }

    [Fact]
    public void ClosePeer_ClosesWithOurReason_AndForgetsThePeer()
    {
        var (net, host, listen) = Host();
        var (_, client) = Join(net, FakeSteam.IdB);
        net.Dispatch();
        net.Dispatch();
        listen.ClosePeer(NetAddress.Steam(FakeSteam.IdB), NetDisconnectReason.Kicked);
        Assert.Equal(0, listen.ConnectedCount);
        Assert.False(listen.TryGetLost(out _, out _));       // we closed it: nothing to report to ourselves
        net.Dispatch();
        Assert.True(client.TryGetLost(out _, out var reason));
        Assert.Equal(NetDisconnectReason.Kicked, reason);
    }

    // ------------------------------------------------------------------ NetServer and NetClient over it

    private sealed class Session
    {
        public readonly FakeSteamNetwork Net;
        public readonly FakeSteam HostEndpoint;
        public readonly SteamTransport Listen;
        public readonly NetServer Server;
        public readonly List<(FakeSteam endpoint, SteamTransport transport, NetClient client)> Players = new();
        public readonly List<NetEvent> ServerEvents = new();
        public readonly List<List<NetEvent>> ClientEvents = new();
        public int Now;

        public Session()
        {
            (Net, HostEndpoint, Listen) = Host();
            Server = new NetServer(NetServerConfig.Default, 42);
            Server.AddTransport(Listen);
            Server.SetGamestate("level"u8, 0);
        }

        public NetClient Add(ulong id)
        {
            var (endpoint, transport) = Join(Net, id);
            var client = new NetClient(NetClientConfig.Default, (uint)id);
            client.Connect(transport, NetAddress.Steam(FakeSteam.IdA), "p"u8, Now);
            Players.Add((endpoint, transport, client));
            ClientEvents.Add(new List<NetEvent>());
            return client;
        }

        public void Step(int ms = 16)
        {
            Now += ms;
            Net.Dispatch();     // Steam's callbacks, before the server (Game.Update)
            Server.Poll(Now);
            while (Server.TryGetEvent(out var e)) ServerEvents.Add(e);
            for (var i = 0; i < Players.Count; i++)
            {
                Players[i].client.Poll(Now);
                while (Players[i].client.TryGetEvent(out var e)) ClientEvents[i].Add(e);
            }
        }

        public bool RunUntil(Func<bool> done, int steps = 1000)
        {
            for (var i = 0; i < steps && !done(); i++) Step();
            return done();
        }
    }

    [Fact]
    public void NetClient_ReachesActive_OverSteam()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        Assert.Equal(NetSlotState.Active, s.Server.GetState(client.Slot));
        Assert.Equal(NetAddress.Steam(FakeSteam.IdB), s.Server.GetAddress(client.Slot));
    }

    // The host quits and every goodbye packet is lost: the player still learns at once, and why,
    // from Steam's close (our reason as its end reason), not after 10 s of silence.
    [Fact]
    public void HostQuits_PlayerLearnsAtOnce_EvenWhenTheGoodbyesAreLost()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        s.Net.LoseAll = true;
        s.Server.Shutdown(s.Now);
        s.Listen.Dispose();
        s.Step();
        Assert.Equal(NetClientState.Disconnected, client.State);
        Assert.Equal(NetDisconnectReason.ServerDisconnect, client.DisconnectReason);
        Assert.Contains(s.ClientEvents[0], e => e.Type == NetEventType.Disconnected && e.Reason == NetDisconnectReason.ServerDisconnect);
    }

    // The player's game vanishes (a crash): Steam reports a timeout on the host's side and the
    // slot frees in that frame, not after the server's own 10 s.
    [Fact]
    public void PlayerVanishes_HostFreesTheSlotAtOnce()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        var slot = client.Slot;
        s.Players[0].endpoint.Vanish();
        s.Step();
        Assert.Equal(NetSlotState.Free, s.Server.GetState(slot));
        Assert.Contains(s.ServerEvents, e => e.Type == NetEventType.ClientDisconnected && e.Slot == slot && e.Reason == NetDisconnectReason.Timeout);
        Assert.Equal(0, s.HostEndpoint.OpenConnections);    // the host closed its side, Steam's resources freed
    }

    // The server drops a player (kick, full, its own timeout): the player's Steam connection
    // closes with that reason, so it knows even if the three goodbye packets are lost.
    [Fact]
    public void ServerDrop_ClosesThePlayersConnection_WithTheReason()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        s.Net.LoseAll = true;
        s.Server.Drop(client.Slot, NetDisconnectReason.Kicked, s.Now);
        Assert.Equal(0, s.Listen.ConnectedCount);
        s.Step();
        Assert.Equal(NetDisconnectReason.Kicked, client.DisconnectReason);
    }

    // The player leaves: the host frees the slot from the goodbye or from Steam's close, whichever
    // comes first, and closes nothing twice.
    [Fact]
    public void PlayerLeaves_HostFreesTheSlot_WithClientDisconnect()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        var slot = client.Slot;
        s.Net.LoseAll = true;
        client.Disconnect(s.Now);
        s.Players[0].transport.Dispose();
        s.Step();
        Assert.Equal(NetSlotState.Free, s.Server.GetState(slot));
        Assert.Contains(s.ServerEvents, e => e.Type == NetEventType.ClientDisconnected && e.Reason == NetDisconnectReason.ClientDisconnect);
        Assert.Equal(0, s.Listen.ConnectedCount);
    }

    // Connected over Steam and no more: it never asks for a slot, and doesn't hold a place forever.
    [Fact]
    public void APeerThatNeverJoins_MakesRoom()
    {
        var s = new Session();
        Join(s.Net, FakeSteam.IdC);
        s.Step();
        s.Step(29_000);
        Assert.Equal(1, s.Listen.ConnectedCount);
        s.Step(2000);
        Assert.Equal(0, s.Listen.ConnectedCount);
    }

    // It is refused, hears why and which version the host is, and stays connected all the same: the host ends that.
    [Fact]
    public void ARefusedPeer_HearsWhy_AndIsClosed()
    {
        var s = new Session();
        var (_, transport) = Join(s.Net, FakeSteam.IdB);
        var client = new NetClient(NetClientConfig.Default with { Protocol = 99 }, 1);
        client.Connect(transport, NetAddress.Steam(FakeSteam.IdA), default, 0);
        for (var i = 0; i < 100 && client.State != NetClientState.Disconnected; i++)
        {
            s.Step();
            client.Poll(s.Now);
        }
        Assert.Equal(NetDisconnectReason.BadProtocol, client.DisconnectReason);
        Assert.Equal(NetServerConfig.Default.Protocol, client.ServerProtocol);
        Assert.Equal(1, s.Listen.ConnectedCount);
        s.HostEndpoint.Calls.Clear();
        s.Step(1100);
        Assert.Equal(0, s.Listen.ConnectedCount);
        Assert.Contains(s.HostEndpoint.Calls, c => c.EndsWith($" {SteamCodes.EndAppMin + (int)NetDisconnectReason.BadProtocol} linger", StringComparison.Ordinal));
    }

    [Fact]
    public void APlayer_StaysAsLongAsTheyPlay()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        for (var i = 0; i < 100; i++) s.Step(1000);
        Assert.Equal(NetClientState.Active, client.State);
        Assert.Equal(1, s.Listen.ConnectedCount);
    }

    // Nobody answers a Steam address: the client waits SteamConnectTimeoutMs (20 s), not 10.
    [Fact]
    public void ConnectToNobody_GivesUpAfterTheSteamConnectTime()
    {
        var net = new FakeSteamNetwork();
        var (_, transport) = Join(net, FakeSteam.IdB, hostId: FakeSteam.IdC);   // no such host
        var config = NetClientConfig.Default;
        var client = new NetClient(config, 1);
        client.Connect(transport, NetAddress.Steam(FakeSteam.IdC), "p"u8, 0);
        Assert.Equal(20000, client.ConnectTimeoutMs);
        for (var t = 0; t <= config.ConnectTimeoutMs + 1000; t += 100) client.Poll(t);
        Assert.Equal(NetClientState.Challenging, client.State);
        for (var t = config.ConnectTimeoutMs + 1100; t <= config.SteamConnectTimeoutMs + 100; t += 100) client.Poll(t);
        Assert.Equal(NetClientState.Disconnected, client.State);
        Assert.Equal(NetDisconnectReason.ConnectFailed, client.DisconnectReason);

        // A UDP or loopback address keeps its 10 s.
        Assert.Equal(10000, config.ConnectTimeoutFor(NetAddress.LoopbackIPv4(27960)));
        Assert.Equal(10000, config.ConnectTimeoutFor(NetAddress.Loopback(0)));
    }

    [Fact]
    public void SteadyState_OverSteam_DoesNotAllocate()
    {
        var s = new Session();
        var client = s.Add(FakeSteam.IdB);
        Assert.True(s.RunUntil(() => client.State == NetClientState.Active, 300));
        s.HostEndpoint.Record = false;
        s.Players[0].endpoint.Record = false;
        var payload = new byte[600];
        Run(s, client, payload, 200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(s, client, payload, 1000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Run(Session s, NetClient client, byte[] payload, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                s.Now += 16;
                s.Net.Dispatch();
                client.Send(payload, s.Now);
                s.Server.Send(client.Slot, payload, s.Now);
                s.Server.Poll(s.Now);
                while (s.Server.TryGetEvent(out _)) { }
                client.Poll(s.Now);
                while (client.TryGetEvent(out _)) { }
            }
        }
    }
}
