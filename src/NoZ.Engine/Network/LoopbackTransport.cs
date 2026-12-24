//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// In-process packet exchange between endpoints of one LoopbackNetwork.
// Each endpoint owns a fixed ring of packets; all memory is allocated up front.
public sealed class LoopbackNetwork
{
    public const int DefaultMaxEndpoints = 8;
    public const int DefaultQueueLength = 256;

    private readonly byte[] _data;
    private readonly int[] _lengths;
    private readonly ushort[] _senders;
    private readonly int[] _head;
    private readonly int[] _count;
    private readonly bool[] _open;
    private readonly int _queueLength;

    public int MaxEndpoints { get; }

    public LoopbackNetwork(int maxEndpoints = DefaultMaxEndpoints, int queueLength = DefaultQueueLength)
    {
        MaxEndpoints = maxEndpoints;
        _queueLength = queueLength;
        _data = new byte[maxEndpoints * queueLength * NetConstants.MaxPacketSize];
        _lengths = new int[maxEndpoints * queueLength];
        _senders = new ushort[maxEndpoints * queueLength];
        _head = new int[maxEndpoints];
        _count = new int[maxEndpoints];
        _open = new bool[maxEndpoints];
    }

    public LoopbackTransport Open(ushort endpoint)
    {
        if (endpoint >= MaxEndpoints)
            throw new ArgumentOutOfRangeException(nameof(endpoint));
        if (_open[endpoint])
            throw new InvalidOperationException($"Loopback endpoint {endpoint} is already open");
        _open[endpoint] = true;
        _head[endpoint] = 0;
        _count[endpoint] = 0;
        return new LoopbackTransport(this, endpoint);
    }

    internal void Close(ushort endpoint)
    {
        _open[endpoint] = false;
        _count[endpoint] = 0;
    }

    internal bool Send(ushort from, ushort to, ReadOnlySpan<byte> data)
    {
        if (to >= MaxEndpoints || !_open[to]) return false;
        if (data.Length > NetConstants.MaxPacketSize) return false;
        if (_count[to] >= _queueLength) return false;

        var slot = (_head[to] + _count[to]) % _queueLength;
        var index = to * _queueLength + slot;
        data.CopyTo(_data.AsSpan(index * NetConstants.MaxPacketSize, NetConstants.MaxPacketSize));
        _lengths[index] = data.Length;
        _senders[index] = from;
        _count[to]++;
        return true;
    }

    internal bool Receive(ushort endpoint, out ushort from, Span<byte> buffer, out int length)
    {
        while (_count[endpoint] > 0)
        {
            var index = endpoint * _queueLength + _head[endpoint];
            _head[endpoint] = (_head[endpoint] + 1) % _queueLength;
            _count[endpoint]--;

            var len = _lengths[index];
            if (len > buffer.Length) continue;

            _data.AsSpan(index * NetConstants.MaxPacketSize, len).CopyTo(buffer);
            from = _senders[index];
            length = len;
            return true;
        }

        from = 0;
        length = 0;
        return false;
    }
}

public sealed class LoopbackTransport : INetTransport
{
    private readonly LoopbackNetwork _network;
    private readonly ushort _endpoint;
    private bool _closed;

    internal LoopbackTransport(LoopbackNetwork network, ushort endpoint)
    {
        _network = network;
        _endpoint = endpoint;
    }

    public NetAddress LocalAddress => NetAddress.Loopback(_endpoint);

    public bool Send(in NetAddress to, ReadOnlySpan<byte> data)
    {
        if (_closed || to.Kind != NetAddressKind.Loopback) return false;
        return _network.Send(_endpoint, to.Port, data);
    }

    public bool TryReceive(out NetAddress from, Span<byte> buffer, out int length)
    {
        if (!_closed && _network.Receive(_endpoint, out var sender, buffer, out length))
        {
            from = NetAddress.Loopback(sender);
            return true;
        }
        from = default;
        length = 0;
        return false;
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _network.Close(_endpoint);
    }
}
