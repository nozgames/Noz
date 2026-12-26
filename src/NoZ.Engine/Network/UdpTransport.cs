//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace NoZ.Platform;

// Non-blocking UDP, polled. Uses the SocketAddress overloads of SendTo/ReceiveFrom, which do
// not allocate. Bound to every interface: dual-stack (IPv6 socket accepting IPv4) when available,
// IPv4 otherwise. Bound to one address (e.g. 127.0.0.1): a plain socket of that family.
public sealed class UdpTransport : INetTransport, IDisposable
{
    private const int SioUdpConnReset = unchecked((int)0x9800000C);

    private readonly Socket _socket;
    private readonly bool _ipv6;
    private readonly bool _dualMode;
    private readonly SocketAddress _sendAddress;
    private readonly SocketAddress _receiveAddress;
    private readonly byte[] _receive = new byte[ushort.MaxValue];        // the largest there is: an oversize one is no exception, which costs
    private NetAddress _local;

    public int SendErrors { get; private set; }
    public int ReceiveErrors { get; private set; }

    // port 0 picks a free port. loopbackOnly binds IPv4 127.0.0.1, otherwise every interface.
    public UdpTransport(ushort port = 0, bool loopbackOnly = false)
        : this(loopbackOnly ? NetAddress.LoopbackIPv4(port) : NetAddress.AnyIP(port))
    {
    }

    // bind is the local interface + port (port 0 picks a free one). An any-address (0.0.0.0 / ::)
    // binds every interface, dual-stack when the OS allows. A specific address binds only that
    // interface; an IPv4-only socket can't reach IPv6 peers and vice versa.
    public UdpTransport(in NetAddress bind)
    {
        if (bind.Kind != NetAddressKind.IPv4 && bind.Kind != NetAddressKind.IPv6)
            throw new ArgumentException($"UDP can't bind a {bind.Kind} address", nameof(bind));

        var port = bind.Port;
        Socket? socket = null;
        if (bind.IsAnyIP && Socket.OSSupportsIPv6)
        {
            try
            {
                socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp);
                socket.DualMode = true;
                socket.Bind(new IPEndPoint(IPAddress.IPv6Any, port));
                _dualMode = true;
            }
            catch (SocketException)
            {
                socket?.Dispose();
                socket = null;
            }
        }

        if (socket == null)
        {
            var ip = bind.IsAnyIP ? IPAddress.Any : new IPAddress(((ReadOnlySpan<byte>)bind.Bytes)[..bind.AddressLength]);
            socket = new Socket(ip.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Bind(new IPEndPoint(ip, port));
            }
            catch
            {
                socket.Dispose();
                throw;
            }
            _dualMode = false;
        }

        _socket = socket;
        _ipv6 = socket.AddressFamily == AddressFamily.InterNetworkV6;
        _socket.Blocking = false;
        _socket.ReceiveBufferSize = 1 << 20;
        _socket.SendBufferSize = 1 << 20;

        // Windows reports ICMP port-unreachable as a reset on the next receive; ignore it.
        if (OperatingSystem.IsWindows())
        {
            try { _socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null); }
            catch (SocketException) { }
        }

        var family = _ipv6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        var size = SocketAddress.GetMaximumAddressSize(family);
        _sendAddress = new SocketAddress(family, size);
        _receiveAddress = new SocketAddress(family, size);

        var bound = (IPEndPoint)_socket.LocalEndPoint!;
        var localIp = bound.Address;
        if (localIp.Equals(IPAddress.IPv6Any)) localIp = IPAddress.Any;
        _local = ToNetAddress(localIp, (ushort)bound.Port);

        WarmUp();
    }

    // The first datagram a process receives and sends allocates (4.8 KB in the game: the
    // runtime's lazy socket state): a host whose own client is on loopback paid it on the frame
    // the first remote player's challenge request arrived. Send one datagram to ourselves and
    // read it back now, at startup, so the transport allocates nothing in play.
    private void WarmUp()
    {
        var self = _local;
        if (self.IsAnyIP)
            self = self.Kind == NetAddressKind.IPv6 ? NetAddress.LoopbackIPv6(self.Port) : NetAddress.LoopbackIPv4(self.Port);
        Span<byte> probe = stackalloc byte[1];
        if (!Send(self, probe))
            return;
        Span<byte> buffer = stackalloc byte[NetConstants.MaxReceiveSize];
        var deadline = Environment.TickCount64 + 250;
        while (Environment.TickCount64 < deadline)
        {
            if (!_socket.Poll(10_000, SelectMode.SelectRead)) continue;
            // Our own datagram, or anything else that is already here: nobody has been told this
            // port yet, and a client still knocking from an earlier session retries.
            if (TryReceive(out var from, buffer, out _) && from == self)
                break;
        }
    }

    public NetAddress LocalAddress => _local;
    public ushort Port => _local.Port;
    public bool IsDualMode => _dualMode;

    public bool Send(in NetAddress to, ReadOnlySpan<byte> data)
    {
        if (data.Length > NetConstants.MaxPacketSize) return false;
        if (!Fill(_sendAddress, to)) return false;
        try
        {
            return _socket.SendTo(data, SocketFlags.None, _sendAddress) == data.Length;
        }
        catch (SocketException)
        {
            SendErrors++;
            return false;
        }
    }

    public bool TryReceive(out NetAddress from, Span<byte> buffer, out int length)
    {
        from = default;
        length = 0;
        // Not Available: it is 0 on some systems while an empty datagram is the next one, and nothing behind it is read.
        if (!_socket.Poll(0, SelectMode.SelectRead)) return false;
        try
        {
            var received = _socket.ReceiveFrom(_receive, SocketFlags.None, _receiveAddress);
            if (received > buffer.Length)
            {
                ReceiveErrors++;
                return true;
            }
            if (!Read(_receiveAddress, out from)) return true;
            _receive.AsSpan(0, received).CopyTo(buffer);
            length = received;
            return true;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.WouldBlock)
        {
            return false;
        }
        catch (SocketException)
        {
            ReceiveErrors++;        // a stray reset
            return true;
        }
    }

    public void Dispose() => _socket.Dispose();

    // sockaddr_in:  family(2) port(2, big endian) addr(4)
    // sockaddr_in6: family(2) port(2, big endian) flowinfo(4) addr(16) scope(4)
    private bool Fill(SocketAddress target, in NetAddress to)
    {
        var buffer = target.Buffer.Span;
        if (to.Kind == NetAddressKind.IPv4)
        {
            ReadOnlySpan<byte> ip = to.Bytes;
            if (_dualMode)
            {
                buffer[4..].Clear();
                buffer[18] = 0xFF;
                buffer[19] = 0xFF;
                ip[..4].CopyTo(buffer[20..]);
            }
            else if (!_ipv6)
            {
                buffer[4..].Clear();
                ip[..4].CopyTo(buffer[4..]);
            }
            else
            {
                return false;
            }
            BinaryPrimitives.WriteUInt16BigEndian(buffer[2..], to.Port);
            return true;
        }

        if (to.Kind == NetAddressKind.IPv6 && _ipv6)
        {
            ReadOnlySpan<byte> ip = to.Bytes;
            buffer[4..].Clear();
            ip[..16].CopyTo(buffer[8..]);
            BinaryPrimitives.WriteUInt16BigEndian(buffer[2..], to.Port);
            return true;
        }

        return false;
    }

    private bool Read(SocketAddress source, out NetAddress from)
    {
        var buffer = source.Buffer.Span;
        var port = BinaryPrimitives.ReadUInt16BigEndian(buffer[2..]);

        if (source.Family == AddressFamily.InterNetwork)
        {
            from = NetAddress.IPv4(buffer[4], buffer[5], buffer[6], buffer[7], port);
            return true;
        }

        if (source.Family == AddressFamily.InterNetworkV6)
        {
            var ip = buffer.Slice(8, 16);
            var mapped = ip[..10].IndexOfAnyExcept((byte)0) < 0 && ip[10] == 0xFF && ip[11] == 0xFF;
            from = mapped
                ? NetAddress.IPv4(ip[12], ip[13], ip[14], ip[15], port)
                : NetAddress.IPv6(ip, port);
            return true;
        }

        from = default;
        return false;
    }

    private static NetAddress ToNetAddress(IPAddress ip, ushort port)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        Span<byte> raw = stackalloc byte[16];
        ip.TryWriteBytes(raw, out var written);
        return written == 4 ? NetAddress.IPv4(raw[0], raw[1], raw[2], raw[3], port) : NetAddress.IPv6(raw, port);
    }
}
