//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using Xunit;

namespace NoZ.Network.Tests;

public sealed class Harness
{
    public readonly LoopbackNetwork Network = new(8, 1024);
    public readonly NetServer Server;
    public readonly List<NetClient> Clients = new();
    public readonly List<NetSim> ClientSims = new();
    public readonly NetSim ServerSim;
    public readonly List<NetEvent> ServerEvents = new();
    public readonly List<byte[]> ServerPayloads = new();
    public readonly List<List<NetEvent>> ClientEvents = new();
    public readonly List<List<byte[]>> ClientPayloads = new();
    public int Now;
    public bool PollServer = true;

    public Harness(NetSimSettings sim = default, int maxClients = 4, int timeoutMs = 10000)
    {
        var config = NetServerConfig.Default;
        config.MaxClients = maxClients;
        config.TimeoutMs = timeoutMs;
        Server = new NetServer(config, 42);
        ServerSim = new NetSim(Network.Open(0), 7) { Settings = sim };
        Server.AddTransport(ServerSim);
    }

    public NetClient AddClient(NetSimSettings sim = default, int timeoutMs = 10000, uint protocol = 1)
    {
        var index = Clients.Count;
        var config = NetClientConfig.Default;
        config.TimeoutMs = timeoutMs;
        config.Protocol = protocol;
        var client = new NetClient(config, (uint)(index + 1) * 31);
        var simTransport = new NetSim(Network.Open((ushort)(index + 1)), (uint)(index + 50)) { Settings = sim };
        Clients.Add(client);
        ClientSims.Add(simTransport);
        ClientEvents.Add(new List<NetEvent>());
        ClientPayloads.Add(new List<byte[]>());
        client.Connect(simTransport, NetAddress.Loopback(0), "player"u8, Now);
        return client;
    }

    public void Step(int ms = 16)
    {
        Now += ms;
        ServerSim.NowMs = Now;
        foreach (var s in ClientSims) s.NowMs = Now;

        if (PollServer)
        {
            Server.Poll(Now);
            while (Server.TryGetEvent(out var e))
            {
                ServerEvents.Add(e);
                ServerPayloads.Add(Server.GetPayload(e).ToArray());
            }
        }

        for (var i = 0; i < Clients.Count; i++)
        {
            Clients[i].Poll(Now);
            while (Clients[i].TryGetEvent(out var e))
            {
                ClientEvents[i].Add(e);
                ClientPayloads[i].Add(Clients[i].GetPayload(e).ToArray());
            }
        }
    }

    public bool RunUntil(Func<bool> condition, int maxSteps = 2000)
    {
        for (var i = 0; i < maxSteps; i++)
        {
            if (condition()) return true;
            Step();
        }
        return condition();
    }
}

public class ConnectionTests
{
    [Fact]
    public void Handshake_ReachesActive_OverLoopback()
    {
        var h = new Harness();
        h.Server.SetGamestate("level=greybox"u8, 0);
        var client = h.AddClient();

        Assert.True(h.RunUntil(() => client.State == NetClientState.Active));
        Assert.Equal(NetSlotState.Active, h.Server.GetState(client.Slot));

        var serverTypes = h.ServerEvents.Select(e => e.Type).ToList();
        Assert.Equal([NetEventType.ClientConnected, NetEventType.ClientActive], serverTypes);
        Assert.Equal("player"u8.ToArray(), h.ServerPayloads[0]);

        var clientTypes = h.ClientEvents[0].Select(e => e.Type).ToList();
        Assert.Equal([NetEventType.Connected, NetEventType.Gamestate, NetEventType.Active], clientTypes);
        Assert.Equal("level=greybox"u8.ToArray(), h.ClientPayloads[0][1]);
    }

    [Fact]
    public void Handshake_And_Messages_UnderBadNetwork()
    {
        var sim = new NetSimSettings { LatencyMs = 60, JitterMs = 30, Loss = 0.15f, Duplicate = 0.05f, Outgoing = true };
        var h = new Harness(sim);
        var big = new byte[6000];
        new Random(1).NextBytes(big);
        h.Server.SetGamestate(big, 0);
        var client = h.AddClient(sim);

        Assert.True(h.RunUntil(() => client.State == NetClientState.Active, 5000));
        Assert.Equal(big, h.ClientPayloads[0][h.ClientEvents[0].FindIndex(e => e.Type == NetEventType.Gamestate)]);

        // Both directions, plus reliable commands.
        h.ServerEvents.Clear();
        h.ClientEvents[0].Clear();
        h.ClientPayloads[0].Clear();
        for (var i = 0; i < 300; i++)
        {
            var payload = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(payload, i);
            client.Send(payload, h.Now);
            h.Server.Send(client.Slot, payload, h.Now);
            if (i % 10 == 0)
            {
                Assert.True(client.QueueReliable(payload));
                Assert.True(h.Server.QueueReliable(client.Slot, payload));
            }
            h.Step();
        }
        h.RunUntil(() => h.ServerEvents.Count(e => e.Type == NetEventType.Reliable) == 30 &&
                         h.ClientEvents[0].Count(e => e.Type == NetEventType.Reliable) == 30, 2000);

        // Loss plus reordered packets (dropped as stale) remove a share; nothing is duplicated.
        Assert.InRange(h.ServerEvents.Count(e => e.Type == NetEventType.Message), 100, 300);
        Assert.InRange(h.ClientEvents[0].Count(e => e.Type == NetEventType.Message), 100, 300);
        Assert.Equal(30, h.ServerEvents.Count(e => e.Type == NetEventType.Reliable));
        Assert.Equal(30, h.ClientEvents[0].Count(e => e.Type == NetEventType.Reliable));
        Assert.Equal(NetClientState.Active, client.State);
    }

    [Fact]
    public void FourClients_AllActive_SeeEachOthersSlots()
    {
        var h = new Harness();
        h.Server.SetGamestate("g"u8, 0);
        for (var i = 0; i < 4; i++) h.AddClient();
        Assert.True(h.RunUntil(() => h.Clients.All(c => c.State == NetClientState.Active)));
        Assert.Equal([0, 1, 2, 3], h.Clients.Select(c => c.Slot).Order());
    }

    [Fact]
    public void ServerFull_Rejects()
    {
        var h = new Harness(maxClients: 1);
        h.Server.SetGamestate("g"u8, 0);
        var a = h.AddClient();
        Assert.True(h.RunUntil(() => a.State == NetClientState.Active));
        var b = h.AddClient();
        Assert.True(h.RunUntil(() => b.State == NetClientState.Disconnected));
        Assert.Equal(NetDisconnectReason.ServerFull, b.DisconnectReason);
    }

    [Fact]
    public void BadProtocol_Rejects()
    {
        var h = new Harness();
        var c = h.AddClient(protocol: 99);
        Assert.True(h.RunUntil(() => c.State == NetClientState.Disconnected));
        Assert.Equal(NetDisconnectReason.BadProtocol, c.DisconnectReason);
        Assert.Equal(NetServerConfig.Default.Protocol, c.ServerProtocol);       // so it can say who has to update
    }

    [Fact]
    public void ClientDisconnect_FreesSlot_AndReconnects()
    {
        var h = new Harness();
        h.Server.SetGamestate("g"u8, 0);
        var c = h.AddClient();
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
        var slot = c.Slot;

        c.Disconnect(h.Now);
        h.Step();
        Assert.Equal(NetSlotState.Free, h.Server.GetState(slot));
        Assert.Contains(h.ServerEvents, e => e.Type == NetEventType.ClientDisconnected && e.Reason == NetDisconnectReason.ClientDisconnect);

        c.Connect(h.ClientSims[0], NetAddress.Loopback(0), "again"u8, h.Now);
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
    }

    [Fact]
    public void ServerStopsResponding_ClientTimesOut()
    {
        var h = new Harness();
        h.Server.SetGamestate("g"u8, 0);
        var c = h.AddClient(timeoutMs: 2000);
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));

        h.PollServer = false;
        Assert.True(h.RunUntil(() => c.State == NetClientState.Disconnected, 300));
        Assert.Equal(NetDisconnectReason.Timeout, c.DisconnectReason);
        Assert.Contains(h.ClientEvents[0], e => e.Type == NetEventType.Disconnected && e.Reason == NetDisconnectReason.Timeout);
    }

    [Fact]
    public void ClientStopsResponding_ServerTimesOut()
    {
        var h = new Harness(timeoutMs: 2000);
        h.Server.SetGamestate("g"u8, 0);
        var c = h.AddClient();
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
        var slot = c.Slot;

        h.Clients.Clear(); // stop polling the client
        Assert.True(h.RunUntil(() => h.Server.GetState(slot) == NetSlotState.Free, 300));
        Assert.Contains(h.ServerEvents, e => e.Type == NetEventType.ClientDisconnected && e.Reason == NetDisconnectReason.Timeout);
    }

    [Fact]
    public void ServerDrop_DisconnectsClient()
    {
        var h = new Harness();
        h.Server.SetGamestate("g"u8, 0);
        var c = h.AddClient();
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
        h.Server.Drop(c.Slot, NetDisconnectReason.Kicked, h.Now);
        h.Step();
        Assert.Equal(NetClientState.Disconnected, c.State);
        Assert.Equal(NetDisconnectReason.Kicked, c.DisconnectReason);
    }

    [Fact]
    public void NewGamestate_RePrimesClients()
    {
        var h = new Harness();
        h.Server.SetGamestate("one"u8, 0);
        var c = h.AddClient();
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
        var firstId = c.GamestateId;

        h.Server.SetGamestate("two"u8, h.Now);
        Assert.True(h.RunUntil(() => c.GamestateId != firstId && c.State == NetClientState.Active));
        Assert.Equal("two"u8.ToArray(), h.ClientPayloads[0][h.ClientEvents[0].FindLastIndex(e => e.Type == NetEventType.Gamestate)]);
        Assert.Equal(NetSlotState.Active, h.Server.GetState(c.Slot));
    }

    [Fact]
    public void NoServer_ConnectFails()
    {
        var network = new LoopbackNetwork(4, 64);
        var transport = network.Open(1);
        var config = NetClientConfig.Default;
        config.ConnectTimeoutMs = 1000;
        var c = new NetClient(config, 1);
        c.Connect(transport, NetAddress.Loopback(0), default, 0);
        for (var t = 0; t <= 1100 && c.State != NetClientState.Disconnected; t += 16)
            c.Poll(t);
        Assert.Equal(NetDisconnectReason.ConnectFailed, c.DisconnectReason);
    }

    // A game that stands still while it starts, for longer than the wait: right after it asked, and again with the
    // server's first answer in hand. The time in which it could not have heard an answer is no wait for one.
    [Fact]
    public void ASlowStart_StillGetsIn()
    {
        var h = new Harness();
        h.Server.SetGamestate("level=greybox"u8, 0);
        var c = h.AddClient();
        h.Step(15000);
        Assert.Equal(NetClientState.Connecting, c.State);
        h.Step(15000);
        Assert.True(h.RunUntil(() => c.State == NetClientState.Active));
    }

    [Fact]
    public void ASlowStart_WithNobodyThere_StillEnds()
    {
        var h = new Harness { PollServer = false };
        var c = h.AddClient();
        h.Step(15000);
        Assert.Equal(NetClientState.Challenging, c.State);
        var from = h.Now;
        Assert.True(h.RunUntil(() => c.State == NetClientState.Disconnected));
        Assert.Equal(NetDisconnectReason.ConnectFailed, c.DisconnectReason);
        Assert.InRange(h.Now - from, c.ConnectTimeoutMs - 1000, c.ConnectTimeoutMs + 100);
    }
}
