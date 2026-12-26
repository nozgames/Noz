//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public struct NetSimSettings
{
    public int LatencyMs;           // one-way delay added per direction
    public int JitterMs;            // +/- random extra delay; reorders packets
    public float Loss;              // 0..1 chance a packet is dropped
    public float Duplicate;         // 0..1 chance a packet is delivered twice
    public bool Outgoing;           // simulate packets we send
    public bool Incoming;           // simulate packets we receive

    public readonly bool Enabled => (Outgoing || Incoming) && (LatencyMs > 0 || JitterMs > 0 || Loss > 0 || Duplicate > 0);
}

public struct NetRandom(uint seed)
{
    private uint _state = seed == 0 ? 0x9E3779B9u : seed;

    public uint NextUInt()
    {
        var x = _state;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _state = x;
        return x;
    }

    public float NextFloat() => (NextUInt() >> 8) * (1.0f / 16777216.0f);

    public int Range(int minInclusive, int maxInclusive) =>
        maxInclusive <= minInclusive ? minInclusive : minInclusive + (int)(NextUInt() % (uint)(maxInclusive - minInclusive + 1));
}

// Wraps any transport and adds latency, jitter, loss and duplication. Set NowMs every frame
// (or before Send/TryReceive in tests). With Settings.Enabled false it is a pass-through.
public sealed class NetSim : INetTransport
{
    private struct Entry
    {
        public bool Used;
        public int DeliverAt;
        public int Order;
        public int Length;
        public NetAddress Address;
    }

    private readonly INetTransport _inner;
    private readonly Entry[] _out;
    private readonly Entry[] _in;
    private readonly byte[] _outData;
    private readonly byte[] _inData;
    private readonly byte[] _scratch = new byte[NetConstants.MaxReceiveSize];
    private NetRandom _random;
    private int _order;

    public NetSimSettings Settings;
    public int NowMs;
    public int Dropped { get; private set; }
    public int Duplicated { get; private set; }
    public int Overflowed { get; private set; }

    public INetTransport Inner => _inner;

    public NetSim(INetTransport inner, uint seed = 1, int capacity = 512)
    {
        _inner = inner;
        _random = new NetRandom(seed);
        _out = new Entry[capacity];
        _in = new Entry[capacity];
        _outData = new byte[capacity * NetConstants.MaxPacketSize];
        _inData = new byte[capacity * NetConstants.MaxPacketSize];
    }

    public NetAddress LocalAddress => _inner.LocalAddress;

    public bool Send(in NetAddress to, ReadOnlySpan<byte> data)
    {
        FlushOutgoing();

        if (!Settings.Enabled || !Settings.Outgoing)
            return _inner.Send(to, data);

        if (data.Length > NetConstants.MaxPacketSize) return false;
        Simulate(_out, _outData, to, data);
        FlushOutgoing();
        return true;
    }

    public bool TryReceive(out NetAddress from, Span<byte> buffer, out int length)
    {
        FlushOutgoing();

        if (!Settings.Enabled || !Settings.Incoming)
        {
            // Drain anything still queued from when simulation was on.
            if (TakeDue(_in, _inData, true, NowMs, out from, buffer, out length))
                return true;
            return _inner.TryReceive(out from, buffer, out length);
        }

        while (_inner.TryReceive(out var src, _scratch, out var len))
        {
            if (len is 0 or > NetConstants.MaxPacketSize) continue;
            Simulate(_in, _inData, src, _scratch.AsSpan(0, len));
        }

        return TakeDue(_in, _inData, false, NowMs, out from, buffer, out length);
    }

    // What the wrapped transport knows of its peers passes straight through, undelayed.
    public bool TryGetLost(out NetAddress peer, out NetDisconnectReason reason) => _inner.TryGetLost(out peer, out reason);
    public bool TryGetPeer(int index, out NetAddress peer) => _inner.TryGetPeer(index, out peer);
    public void ClosePeer(in NetAddress peer, NetDisconnectReason reason) => _inner.ClosePeer(peer, reason);

    public int PendingOutgoing => Count(_out);
    public int PendingIncoming => Count(_in);

    private static int Count(Entry[] entries)
    {
        var n = 0;
        for (var i = 0; i < entries.Length; i++)
            if (entries[i].Used) n++;
        return n;
    }

    private void Simulate(Entry[] queue, byte[] data, in NetAddress address, ReadOnlySpan<byte> packet)
    {
        if (Settings.Loss > 0 && _random.NextFloat() < Settings.Loss)
        {
            Dropped++;
            return;
        }

        var copies = 1;
        if (Settings.Duplicate > 0 && _random.NextFloat() < Settings.Duplicate)
        {
            copies = 2;
            Duplicated++;
        }

        for (var c = 0; c < copies; c++)
        {
            var delay = Settings.LatencyMs;
            if (Settings.JitterMs > 0)
                delay += _random.Range(-Settings.JitterMs, Settings.JitterMs);
            if (delay < 0) delay = 0;
            Enqueue(queue, data, address, packet, NowMs + delay);
        }
    }

    private void Enqueue(Entry[] queue, byte[] data, in NetAddress address, ReadOnlySpan<byte> packet, int deliverAt)
    {
        for (var i = 0; i < queue.Length; i++)
        {
            if (queue[i].Used) continue;
            ref var e = ref queue[i];
            e.Used = true;
            e.DeliverAt = deliverAt;
            e.Order = _order++;
            e.Length = packet.Length;
            e.Address = address;
            packet.CopyTo(data.AsSpan(i * NetConstants.MaxPacketSize, NetConstants.MaxPacketSize));
            return;
        }
        Overflowed++;
    }

    private static bool TakeDue(Entry[] queue, byte[] data, bool all, int now, out NetAddress from, Span<byte> buffer, out int length)
    {
        while (true)
        {
            var best = -1;
            for (var i = 0; i < queue.Length; i++)
            {
                ref var e = ref queue[i];
                if (!e.Used || (!all && e.DeliverAt - now > 0)) continue;
                if (best < 0 || e.DeliverAt - queue[best].DeliverAt < 0 ||
                    (e.DeliverAt == queue[best].DeliverAt && e.Order - queue[best].Order < 0))
                    best = i;
            }

            if (best < 0)
            {
                from = default;
                length = 0;
                return false;
            }

            ref var entry = ref queue[best];
            entry.Used = false;
            if (entry.Length > buffer.Length)
                continue;

            data.AsSpan(best * NetConstants.MaxPacketSize, entry.Length).CopyTo(buffer);
            from = entry.Address;
            length = entry.Length;
            return true;
        }
    }

    private void FlushOutgoing()
    {
        var all = !(Settings.Enabled && Settings.Outgoing);
        while (TakeDue(_out, _outData, all, NowMs, out var to, _scratch, out var len))
            _inner.Send(to, _scratch.AsSpan(0, len));
    }
}
