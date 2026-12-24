//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using Xunit;

namespace NoZ.Network.Tests;

public class ChannelTests
{
    private sealed class Pair
    {
        public readonly LoopbackNetwork Network = new(4, 1024);
        public readonly NetSim SimA;
        public readonly NetSim SimB;
        public readonly NetChannel A = new();
        public readonly NetChannel B = new();
        public readonly byte[] Buffer = new byte[NetConstants.MaxReceiveSize];
        public int Now;

        public Pair(NetSimSettings settings, uint seed = 1)
        {
            SimA = new NetSim(Network.Open(0), seed) { Settings = settings };
            SimB = new NetSim(Network.Open(1), seed + 100) { Settings = settings };
            A.Setup(SimA, NetAddress.Loopback(1), 7, 0);
            B.Setup(SimB, NetAddress.Loopback(0), 7, 0);
        }

        public void Tick(int ms)
        {
            Now += ms;
            SimA.NowMs = Now;
            SimB.NowMs = Now;
        }
    }

    private static NetSimSettings Bad => new()
    {
        LatencyMs = 50,
        JitterMs = 40,
        Loss = 0.2f,
        Duplicate = 0.1f,
        Outgoing = true,
        Incoming = false,
    };

    [Fact]
    public void Unreliable_UnderLossDupReorder_IsMonotonicAndUnique()
    {
        var p = new Pair(Bad);
        var payload = new byte[64];
        var received = new List<uint>();
        uint lastSeq = 0;

        for (var frame = 0; frame < 2000; frame++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(payload, frame);
            Assert.True(p.A.Transmit(payload, p.Now));
            p.Tick(16);

            while (p.SimB.TryReceive(out _, p.Buffer, out var len))
            {
                if (!p.B.Process(p.Buffer.AsSpan(0, len), p.Now, out var data)) continue;
                Assert.True(NetMath.SequenceGreater(p.B.IncomingSequence, lastSeq));
                lastSeq = p.B.IncomingSequence;
                received.Add((uint)BinaryPrimitives.ReadInt32LittleEndian(data));
            }
        }

        Assert.Equal(received.Count, received.Distinct().Count());
        for (var i = 1; i < received.Count; i++)
            Assert.True(received[i] > received[i - 1]);
        // ~20% lost plus some dropped as reordered.
        Assert.InRange(received.Count, 1000, 1700);
        Assert.True(p.B.DroppedPackets > 0);
        Assert.True(p.SimA.Duplicated > 0);
    }

    [Fact]
    public void Reliable_DeliversAllInOrderExactlyOnce()
    {
        var settings = Bad;
        settings.Outgoing = true;
        var p = new Pair(settings, 9);

        const int total = 500;
        var nextToQueue = 0;
        var delivered = new List<int>();
        var cmd = new byte[32];
        var read = new byte[NetChannel.MaxReliableSize];

        for (var frame = 0; frame < 20000 && delivered.Count < total; frame++)
        {
            while (nextToQueue < total && p.A.PendingReliableCount < 32)
            {
                BinaryPrimitives.WriteInt32LittleEndian(cmd, nextToQueue);
                Assert.True(p.A.QueueReliable(cmd.AsSpan(0, 4 + nextToQueue % 28)));
                nextToQueue++;
            }

            p.A.Transmit(default, p.Now);
            p.B.Transmit(default, p.Now);
            p.Tick(16);

            while (p.SimB.TryReceive(out _, p.Buffer, out var len))
                p.B.Process(p.Buffer.AsSpan(0, len), p.Now, out _);
            while (p.SimA.TryReceive(out _, p.Buffer, out var len))
                p.A.Process(p.Buffer.AsSpan(0, len), p.Now, out _);

            while (p.B.TryReadReliable(read, out var n))
            {
                Assert.Equal(4 + delivered.Count % 28, n);
                delivered.Add(BinaryPrimitives.ReadInt32LittleEndian(read));
            }
        }

        Assert.Equal(Enumerable.Range(0, total), delivered);
    }

    [Fact]
    public void Reliable_QueueFull_Refuses()
    {
        var p = new Pair(default);
        for (var i = 0; i < NetChannel.MaxReliableCommands; i++)
            Assert.True(p.A.QueueReliable([1, 2, 3]));
        Assert.False(p.A.QueueReliable([1]));
        Assert.False(p.A.QueueReliable(new byte[NetChannel.MaxReliableSize + 1]));
    }

    [Theory]
    [InlineData(NetChannel.FragmentSize - 20)]
    [InlineData(NetChannel.FragmentSize * 3)]
    [InlineData(10000)]
    public void Fragmentation_ReassemblesLargeMessages(int size)
    {
        var p = new Pair(default);
        var big = new byte[size];
        new Random(size).NextBytes(big);

        Assert.True(p.A.Transmit(big, 0));
        var got = false;
        while (p.SimB.TryReceive(out _, p.Buffer, out var len))
        {
            Assert.True(len <= NetConstants.MaxPacketSize);
            if (p.B.Process(p.Buffer.AsSpan(0, len), 0, out var data))
            {
                Assert.True(data.SequenceEqual(big));
                got = true;
            }
        }
        Assert.True(got);
    }

    [Fact]
    public void Fragmentation_UnderLoss_NeverCorrupts()
    {
        // Heavy jitter interleaves consecutive big messages so older ones are abandoned (only the
        // newest is assembled); moderate jitter still reorders fragments within a message.
        var settings = Bad;
        settings.Loss = 0.05f;
        settings.JitterMs = 8;
        var p = new Pair(settings, 5);
        var big = new byte[5000];
        var complete = 0;

        for (var i = 0; i < 300; i++)
        {
            big.AsSpan().Fill((byte)i);
            BinaryPrimitives.WriteInt32LittleEndian(big, i);
            p.A.Transmit(big, p.Now);
            p.Tick(16);
            while (p.SimB.TryReceive(out _, p.Buffer, out var len))
            {
                if (!p.B.Process(p.Buffer.AsSpan(0, len), p.Now, out var data)) continue;
                Assert.Equal(big.Length, data.Length);
                var id = BinaryPrimitives.ReadInt32LittleEndian(data);
                for (var k = 4; k < data.Length; k++)
                    Assert.Equal((byte)id, data[k]);
                complete++;
            }
        }
        Assert.True(complete > 120, $"complete={complete}");
    }

    [Fact]
    public void Acks_TrackRemoteSequence()
    {
        var p = new Pair(default);
        p.A.Transmit([1], 0);
        p.A.Transmit([2], 0);
        while (p.SimB.TryReceive(out _, p.Buffer, out var len))
            p.B.Process(p.Buffer.AsSpan(0, len), 0, out _);
        Assert.Equal(2u, p.B.IncomingSequence);

        p.B.Transmit([3], 0);
        while (p.SimA.TryReceive(out _, p.Buffer, out var len))
            p.A.Process(p.Buffer.AsSpan(0, len), 0, out _);
        Assert.Equal(2u, p.A.OutgoingAcknowledged);
    }
}
