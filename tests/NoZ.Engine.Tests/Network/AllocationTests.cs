//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using NoZ.Platform;
using Xunit;

namespace NoZ.Network.Tests;

// Steady state must allocate nothing. Each loop body avoids test-side allocations too.
public class AllocationTests
{
    private static readonly NetFieldTable Table = NetFieldTable.Create<TestState>(
        NetField.UInt<TestState>(nameof(TestState.Number), 10),
        NetField.Float<TestState>(nameof(TestState.X)),
        NetField.Angle<TestState>(nameof(TestState.Yaw)),
        NetField.Int<TestState>(nameof(TestState.Health), 16));

    [Fact]
    public void MessageAndDelta_DoNotAllocate()
    {
        var buffer = new byte[256];
        var a = new TestState { Number = 1, X = 2, Yaw = 30, Health = 100 };
        Loop(buffer, ref a, 100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Loop(buffer, ref a, 10000);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        static void Loop(byte[] buffer, ref TestState a, int count)
        {
            for (var i = 0; i < count; i++)
            {
                var b = a;
                b.X += 1;
                b.Health = (short)(i & 0xFF);
                var w = new MessageWriter(buffer);
                w.WriteBits((uint)i, 17);
                w.WriteCompressedFloat(i * 0.5f);
                NetDelta.Write(ref w, Table, a, b);
                var r = new MessageReader(buffer.AsSpan(0, w.Length));
                r.ReadBits(17);
                r.ReadCompressedFloat();
                NetDelta.Read(ref r, Table, a, out a);
            }
        }
    }

    [Fact]
    public void ServerClient_SteadyState_DoesNotAllocate_Loopback_WithNetSim()
    {
        var sim = new NetSimSettings { LatencyMs = 40, JitterMs = 10, Loss = 0.05f, Duplicate = 0.02f, Outgoing = true };
        var h = new Harness(sim);
        h.Server.SetGamestate(new byte[3000], 0);
        var client = h.AddClient(sim);
        Assert.True(h.RunUntil(() => client.State == NetClientState.Active, 3000));

        var payload = new byte[300];
        Run(h.Server, h.ServerSim, client, h.ClientSims[0], payload, ref h.Now, 300);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Run(h.Server, h.ServerSim, client, h.ClientSims[0], payload, ref h.Now, 3000);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(NetClientState.Active, client.State);
        Assert.Equal(0, allocated);
    }

    [Fact, Trait("Binds", "loopback")]
    public void ServerClient_SteadyState_DoesNotAllocate_Udp()
    {
        using var serverSocket = new UdpTransport(0, loopbackOnly: true);
        using var clientSocket = new UdpTransport(0, loopbackOnly: true);
        var server = new NetServer(NetServerConfig.Default, 3);
        server.AddTransport(serverSocket);
        server.SetGamestate("udp"u8, 0);
        var client = new NetClient(NetClientConfig.Default, 4);
        client.Connect(clientSocket, NetAddress.IPv4(127, 0, 0, 1, serverSocket.Port), default, 0);

        var now = 0;
        for (var i = 0; i < 2000 && client.State != NetClientState.Active; i++)
        {
            now += 1;
            server.Poll(now);
            Drain(server);
            client.Poll(now);
            Drain(client);
            Thread.Sleep(1);
        }
        Assert.Equal(NetClientState.Active, client.State);

        var payload = new byte[200];
        RunUdp(server, client, payload, ref now, 200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var received = RunUdp(server, client, payload, ref now, 2000);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(received > 1000);
        Assert.Equal(0, allocated);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(NetServer server, NetSim serverSim, NetClient client, NetSim clientSim, byte[] payload, ref int now, int frames)
    {
        for (var i = 0; i < frames; i++)
        {
            now += 16;
            serverSim.NowMs = now;
            clientSim.NowMs = now;

            BinaryPrimitives.WriteInt32LittleEndian(payload, i);
            client.Send(payload, now);
            if ((i & 15) == 0) client.QueueReliable(payload.AsSpan(0, 8));
            server.Send(client.Slot, payload, now);
            if ((i & 31) == 0) server.QueueReliable(client.Slot, payload.AsSpan(0, 16));

            server.Poll(now);
            Drain(server);
            client.Poll(now);
            Drain(client);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunUdp(NetServer server, NetClient client, byte[] payload, ref int now, int frames)
    {
        var received = 0;
        for (var i = 0; i < frames; i++)
        {
            now += 1;
            client.Send(payload, now);
            server.Send(client.Slot, payload, now);
            server.Poll(now);
            received += Drain(server);
            client.Poll(now);
            received += Drain(client);
            Thread.SpinWait(2000);
        }
        return received;
    }

    private static int Drain(NetServer server)
    {
        var n = 0;
        while (server.TryGetEvent(out var e))
        {
            if (e.Type == NetEventType.Message) n += server.GetPayload(e).Length > 0 ? 1 : 0;
        }
        return n;
    }

    private static int Drain(NetClient client)
    {
        var n = 0;
        while (client.TryGetEvent(out var e))
        {
            if (e.Type == NetEventType.Message) n += client.GetPayload(e).Length > 0 ? 1 : 0;
        }
        return n;
    }
}
