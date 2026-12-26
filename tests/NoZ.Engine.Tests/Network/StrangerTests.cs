//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using NoZ.Platform;
using Xunit;

namespace NoZ.Network.Tests;

// What anybody can send to a server or a client: packets by hand, from any address, as many as one likes. The players
// who are there notice nothing.
public class StrangerTests
{
    // A line whose packets the test writes, and whose peers (Steam's connections) it says.
    private sealed class Line : INetTransport
    {
        public readonly Queue<(NetAddress From, byte[] Data)> In = new();
        public readonly List<(NetAddress To, byte[] Data)> Out = new();
        public NetAddress LocalAddress => Address(1, 1);

        public bool Send(in NetAddress to, ReadOnlySpan<byte> data)
        {
            Out.Add((to, data.ToArray()));
            return true;
        }

        public bool TryReceive(out NetAddress from, Span<byte> buffer, out int length)
        {
            from = default;
            length = 0;
            if (!In.TryDequeue(out var next)) return false;
            next.Data.CopyTo(buffer);
            (from, length) = (next.From, next.Data.Length);
            return true;
        }
    }

    private static NetAddress Address(int host, int port) => NetAddress.IPv4(10, 0, (byte)(host >> 8), (byte)host, (ushort)port);

    private static byte[] Loose(byte type, params byte[] body) => [255, 255, 255, 255, type, .. body];

    private static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    // A message in one packet, with reliable commands numbered from `command` on.
    private static byte[] Packet(uint sequence, ushort qport, byte[] payload, uint command = 0, int commands = 0, uint ack = 0)
    {
        List<byte> p = [.. U32(sequence), (byte)qport, (byte)(qport >> 8), .. U32(ack), .. U32(0), (byte)commands];
        for (var i = 0; i < commands; i++) p.AddRange([.. U32(command + (uint)i), 1, 0, (byte)i]);
        return [.. p, .. payload];
    }

    private const byte Game = 2, Begin = 3;

    // A server on one or two lines, and players on it by hand.
    private sealed class Host
    {
        public readonly Line[] Lines = [new(), new()];
        public readonly NetServer Server;
        public readonly List<NetEvent> Events = new();
        public int Now = 1000;

        public Host(int clients = 4)
        {
            Server = new NetServer(NetServerConfig.Default with { MaxClients = clients }, 42);
            foreach (var line in Lines) Server.AddTransport(line);
            Server.SetGamestate("g"u8, 0);
        }

        public void Poll(int ms = 16)
        {
            Now += ms;
            Server.Poll(Now);
            while (Server.TryGetEvent(out var e)) Events.Add(e);
        }

        public void PollAll()
        {
            for (var i = 0; i < 10_000 && Lines.Any(l => l.In.Count > 0); i++) Poll();
        }

        public byte[] Challenge(int line, NetAddress from)
        {
            Lines[line].Out.Clear();
            Lines[line].In.Enqueue((from, Loose(1, U32(1))));
            Poll();
            return Lines[line].Out.Single(o => o.To == from && o.Data[4] == 2).Data[5..9];
        }

        public static byte[] Connect(byte[] challenge, ushort qport) =>
            Loose(3, [.. U32(1), .. challenge, (byte)qport, (byte)(qport >> 8), 0, 0]);

        // Its slot; its next sequence is 2.
        public int Join(int line, NetAddress from, ushort qport)
        {
            Lines[line].In.Enqueue((from, Connect(Challenge(line, from), qport)));
            Poll();
            Lines[line].In.Enqueue((from, Packet(1, qport, [Begin, .. U32((uint)Server.GamestateId)])));
            Poll();
            var slot = Events.Last(e => e.Type == NetEventType.ClientActive).Slot;
            Events.Clear();
            return slot;
        }

        public int Count(NetEventType type) => Events.Count(e => e.Type == type);
    }

    // ------------------------------------------------------------------ a flood

    [Fact]
    public void WhatHasNoRoom_Waits_AndIsNotLost()
    {
        var h = new Host();
        var (a, b) = (Address(1, 100), Address(2, 200));
        h.Join(0, a, 7);
        var challenge = h.Challenge(0, b);
        for (var i = 0u; i < 3000; i++) h.Lines[0].In.Enqueue((a, Packet(2 + i, 7, [Game, 1])));
        h.Lines[0].In.Enqueue((a, Packet(3002, 7, [Game, 2], command: 1, commands: 64)));
        h.Lines[0].In.Enqueue((b, Host.Connect(challenge, 8)));
        h.Lines[0].In.Enqueue((a, Loose(6, 7, 0)));
        h.PollAll();
        Assert.Equal(3001, h.Count(NetEventType.Message));
        Assert.Equal(64, h.Count(NetEventType.Reliable));
        Assert.Equal(1, h.Count(NetEventType.ClientConnected));
        Assert.Equal(1, h.Count(NetEventType.ClientDisconnected));
        Assert.Equal(0, h.Server.EventsDropped);
    }

    [Fact]
    public void AFloodOnOneLine_IsReadInParts_AndTheOtherLineIsHeardAtOnce()
    {
        var h = new Host(clients: 16);
        h.Join(1, Address(1, 100), 7);
        for (var i = 0; i < 20_000; i++) h.Lines[0].In.Enqueue((Address(i, 1), [1, 2, 3]));
        for (var i = 0u; i < 5; i++)
        {
            h.Lines[1].In.Enqueue((Address(1, 100), Packet(2 + i, 7, [Game, 1])));
            var before = h.Lines[0].In.Count;
            h.Poll();
            Assert.InRange(before - h.Lines[0].In.Count, 16 * 1000 / 60, 2000);      // a full server's usual frame, and no more than a few
            Assert.Equal((int)i + 1, h.Count(NetEventType.Message));
        }
    }

    // The server stood still for longer than the timeout: everybody's packets lie there, and are not all read at once.
    [Fact]
    public void AfterALongFrame_NobodyIsSilentWhoseWordsWait()
    {
        var h = new Host();
        var (a, b) = (Address(1, 100), Address(2, 200));
        h.Join(0, a, 7);
        var slot = h.Join(0, b, 8);
        for (var i = 0u; i < 5000; i++) h.Lines[0].In.Enqueue((a, Packet(2 + i, 7, [Game, 1])));
        h.Lines[0].In.Enqueue((b, Packet(2, 8, [Game, 1])));
        h.Poll(15_000);
        h.PollAll();
        Assert.Equal(0, h.Count(NetEventType.ClientDisconnected));
        Assert.Equal(NetSlotState.Active, h.Server.GetState(slot));
        h.Poll(11_000);
        Assert.Equal(2, h.Count(NetEventType.ClientDisconnected));
    }

    // Never read to the end, those who left still go.
    [Fact]
    public void AFloodKeepsNoSlotForever()
    {
        var h = new Host();
        h.Join(0, Address(1, 100), 7);
        for (var i = 0; i < 30; i++)
        {
            for (var n = 0; n < 2000; n++) h.Lines[0].In.Enqueue((Address(n, 1), [1, 2, 3]));
            h.Poll(1000);
        }
        Assert.Equal(1, h.Count(NetEventType.ClientDisconnected));
    }

    [Fact]
    public void AClientReadsAFloodInParts()
    {
        var line = new Line();
        var client = new NetClient(NetClientConfig.Default, 1);
        client.Connect(line, Address(9, 9), default, 0);
        for (var i = 0; i < 20_000; i++) line.In.Enqueue((Address(i, 1), [1, 2, 3]));
        client.Poll(16);
        Assert.InRange(line.In.Count, 18_000, 19_900);
    }

    // The client stood still, and the server's word lies behind others' packets. Without one it is silent all the same.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AfterALongFrame_TheServerIsNotSilentWhoseWordsWait(bool word)
    {
        var (line, server) = (new Line(), Address(9, 9));
        var client = new NetClient(NetClientConfig.Default, 1);
        client.Connect(line, server, default, 0);
        line.In.Enqueue((server, Loose(2, 1, 2, 3, 4)));
        line.In.Enqueue((server, Loose(4, 0, 1, 2, 3, 4)));
        client.Poll(16);
        Assert.Equal(NetClientState.Connected, client.State);
        for (var i = 0; i < 2000; i++) line.In.Enqueue((Address(i, 1), [1, 2, 3]));
        if (word) line.In.Enqueue((server, Packet(1, 0, [4])));
        for (var i = 0; i < 10; i++) client.Poll(15_000 + i * 16);
        Assert.Empty(line.In);
        Assert.Equal(word ? NetClientState.Connected : NetClientState.Disconnected, client.State);
    }

    // The commands of many full polls: each once, and in order.
    [Fact]
    public void CommandsInAFlood_ComeInOrder()
    {
        var h = new Host();
        h.Join(0, Address(1, 100), 7);
        for (var i = 0u; i < 100; i++)
            h.Lines[0].In.Enqueue((Address(1, 100), Packet(2 + i, 7, [Game, 1], command: 1 + i * 40, commands: 40)));
        var next = 0;
        while (h.Lines[0].In.Count > 0)
        {
            h.Server.Poll(h.Now += 16);
            while (h.Server.TryGetEvent(out var e))
                if (e.Type == NetEventType.Reliable) Assert.Equal(next++ % 40, h.Server.GetPayload(e)[0]);
        }
        Assert.Equal(4000, next);
    }

    // ------------------------------------------------------------------ challenges

    // However many ask meanwhile, on any line: who has a challenge comes in with it.
    [Fact]
    public void AChallenge_IsPushedOutByNobody()
    {
        var h = new Host();
        var a = Address(1, 100);
        var challenge = h.Challenge(1, a);
        for (var i = 0; i < 1000; i++) h.Lines[i & 1].In.Enqueue((Address(i + 2, 1), Loose(1, U32(1))));
        h.PollAll();
        h.Lines[1].In.Enqueue((a, Host.Connect(challenge, 7)));
        h.Poll();
        Assert.Equal(1, h.Count(NetEventType.ClientConnected));
    }

    [Theory]
    [InlineData(1, 100, 60_000, true)]          // a slow PC asks, stands still, and comes
    [InlineData(1, 100, 140_000, false)]
    [InlineData(1, 101, 0, false)]
    [InlineData(2, 100, 0, false)]
    public void AChallenge_IsGoodForItsAddress_AndForAWhile(int host, int port, int laterMs, bool taken)
    {
        // From any time of the server's, also where its clock comes round.
        foreach (var now in new[] { 1000, 65_530, int.MaxValue - 100, -70_000, -100 })
        {
            var h = new Host { Now = now };
            var challenge = h.Challenge(0, Address(1, 100));
            h.Poll(laterMs);
            h.Lines[0].In.Enqueue((Address(host, port), Host.Connect(challenge, 7)));
            h.Poll();
            Assert.Equal(taken ? 1 : 0, h.Count(NetEventType.ClientConnected));
        }
    }

    [Fact]
    public void Challenges_AreEachServersOwn()
    {
        var servers = Enumerable.Range(0, 2).Select(_ => new NetServer(NetServerConfig.Default)).ToArray();
        var challenges = servers.Select(s =>
        {
            var line = new Line();
            s.AddTransport(line);
            line.In.Enqueue((Address(1, 1), Loose(1, U32(1))));
            s.Poll(0);
            return BitConverter.ToUInt32(line.Out.Single().Data, 5);
        }).ToArray();
        Assert.NotEqual(challenges[0], challenges[1]);
    }

    // ------------------------------------------------------------------ damaged packets

    [Fact]
    public void ADamagedMessage_IsNotTakenAtAll()
    {
        var h = new Host();
        var a = Address(1, 100);
        var slot = h.Join(0, a, 7);
        var damaged = Packet(1_000_000, 7, [], command: 1, commands: 3)[..^1];       // the last command is cut
        h.Lines[0].In.Enqueue((a, damaged));
        h.Poll();
        Assert.Equal(1u, h.Server.GetChannel(slot).IncomingSequence);
        h.Lines[0].In.Enqueue((a, Packet(2, 7, [Game, 1], command: 1, commands: 3)));
        h.Poll();
        Assert.Equal(3, h.Count(NetEventType.Reliable));
        Assert.Equal(1, h.Count(NetEventType.Message));
    }

    // A packet that isn't taken (an old sequence, a damaged one) doesn't say where the player is.
    [Fact]
    public void ThePlayersPort_IsThatOfTheLastMessageTaken()
    {
        var h = new Host();
        var slot = h.Join(0, Address(1, 100), 7);
        h.Lines[0].In.Enqueue((Address(1, 666), Packet(1, 7, [Game, 1])));
        h.Lines[0].In.Enqueue((Address(1, 666), Packet(2, 7, [], commands: 1)[..^1]));
        h.Poll();
        Assert.Equal(Address(1, 100), h.Server.GetAddress(slot));
        h.Lines[0].In.Enqueue((Address(1, 101), Packet(2, 7, [Game, 1])));       // behind a NAT it may change
        h.Poll();
        Assert.Equal(Address(1, 101), h.Server.GetAddress(slot));

        // Sent before the change and here after it: a good message once, too late now.
        h.Lines[0].In.Enqueue((Address(1, 101), Packet(4, 7, [Game, 1])));
        h.Lines[0].In.Enqueue((Address(1, 100), Packet(3, 7, [Game, 1])));
        h.Poll();
        Assert.Equal(Address(1, 101), h.Server.GetAddress(slot));
    }

    [Fact]
    public void AnAcknowledgementOfWhatWasNeverSent_IsNone()
    {
        var h = new Host();
        var slot = h.Join(0, Address(1, 100), 7);
        var channel = h.Server.GetChannel(slot);
        h.Lines[0].In.Enqueue((Address(1, 100), Packet(2, 7, [Game, 1], ack: 1_000_000)));
        h.Poll();
        Assert.Equal(0u, channel.OutgoingAcknowledged);
        var sent = channel.OutgoingSequence - 1;
        h.Lines[0].In.Enqueue((Address(1, 100), Packet(3, 7, [Game, 1], ack: sent)));
        h.Poll();
        Assert.Equal(sent, channel.OutgoingAcknowledged);
    }

    [Theory]
    [InlineData(0, NetDisconnectReason.ServerDisconnect)]
    [InlineData((byte)NetDisconnectReason.NotInvited, NetDisconnectReason.NotInvited)]
    [InlineData((byte)NetConstants.LastReason + 1, NetDisconnectReason.ServerDisconnect)]
    [InlineData(255, NetDisconnectReason.ServerDisconnect)]
    public void AReasonNobodyKnows(int told, NetDisconnectReason expected)
    {
        var line = new Line();
        var client = new NetClient(NetClientConfig.Default, 1);
        client.Connect(line, Address(9, 9), default, 0);
        line.In.Enqueue((Address(9, 9), Loose(5, (byte)told)));
        client.Poll(16);
        Assert.Equal(NetClientState.Disconnected, client.State);
        Assert.Equal(expected, client.DisconnectReason);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(-1, true)]
    [InlineData(int.MaxValue / 8 + 1, true)]
    [InlineData(int.MaxValue, true)]
    public void SkippingMoreThanThereIs(int count, bool overflowed)
    {
        var r = new MessageReader([1, 2, 3]);
        r.ReadBits(3);
        r.SkipBytes(count);
        Assert.Equal(overflowed, r.Overflowed);
        Assert.InRange(r.BitPosition, 3, 24);
    }

    [Theory]
    [InlineData(0, 255, true)]
    [InlineData(4, 3, true)]
    [InlineData(4, 4, false)]
    [InlineData(4, 255, false)]
    public void ASlotTheGameDoesntHave_IsNoConnection(int maxClients, int slot, bool taken)
    {
        var (line, server) = (new Line(), Address(9, 9));
        var client = new NetClient(NetClientConfig.Default with { MaxClients = maxClients }, 1);
        client.Connect(line, server, default, 0);
        line.In.Enqueue((server, Loose(2, 1, 2, 3, 4)));
        line.In.Enqueue((server, Loose(4, (byte)slot, 1, 2, 3, 4)));
        line.Out.Clear();
        client.Poll(16);
        Assert.Equal(taken ? NetClientState.Connected : NetClientState.Disconnected, client.State);
        Assert.Equal(taken ? slot : -1, client.Slot);
        Assert.Equal(taken ? NetDisconnectReason.None : NetDisconnectReason.ConnectFailed, client.DisconnectReason);
        Assert.Equal(taken ? 0 : 3, line.Out.Count(o => o.Data[4] == 6));       // the server hears that it is off again
        Assert.True(client.TryGetEvent(out var e));
        Assert.Equal(taken ? NetEventType.Connected : NetEventType.Disconnected, e.Type);
    }

    // Nothing may be behind an empty or a too large datagram that is not read.
    [Fact, Trait("Binds", "loopback")]
    public void DatagramsOfNoUse_AreCountedAndPassed()
    {
        using var receiver = new UdpTransport(0, loopbackOnly: true);
        using var sender = new System.Net.Sockets.UdpClient("127.0.0.1", receiver.Port);
        sender.Send([]);
        sender.Send(new byte[4000]);
        sender.Send([5]);
        var buffer = new byte[NetConstants.MaxReceiveSize];
        var lengths = new List<int>();
        for (var i = 0; i < 2000 && !lengths.Contains(1); i++)
        {
            if (receiver.TryReceive(out _, buffer, out var length)) lengths.Add(length);
            else Thread.Sleep(1);
        }
        Assert.Equal([0, 0, 1], lengths);
        Assert.Equal(1, receiver.ReceiveErrors);
    }
}
