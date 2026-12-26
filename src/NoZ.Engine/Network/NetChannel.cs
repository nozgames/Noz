//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;

namespace NoZ;

// Sequenced, unreliable message channel with a reliable command stream (Quake 3's
// design, our own code).
//
// Packet:  u32 sequence (bit 31 = fragment)  u16 qport  u32 ack
//          [u16 fragmentStart  u16 fragmentLength]  data
// Message: u32 reliableAck  u8 commandCount  { u32 seq  u16 length  bytes }*  payload
//
// Messages larger than one packet are split into fragments sent back to back and reassembled
// in any arrival order; losing any fragment loses the message (it is unreliable). Reliable commands are resent in every message
// until the remote acknowledges them, and are delivered once, in order.
public sealed class NetChannel
{
    public const uint ConnectionlessSequence = 0xFFFFFFFF;
    public const uint FragmentBit = 0x80000000;
    public const int HeaderSize = 10;
    public const int FragmentHeaderSize = 4;
    public const int FragmentSize = NetConstants.MaxPacketSize - HeaderSize - FragmentHeaderSize;
    public const int MaxMessageSize = 16384;
    public const int MaxReliableCommands = 64;
    public const int MaxReliableSize = 1024;
    public const int MaxReliableBytesPerMessage = 4096;
    private const int MessageHeaderSize = 5;
    private const int CommandHeaderSize = 6;

    private readonly byte[] _packet = new byte[NetConstants.MaxPacketSize];
    private readonly byte[] _message = new byte[MaxMessageSize];
    private readonly byte[] _fragments = new byte[MaxMessageSize];

    private readonly byte[] _outReliable = new byte[MaxReliableCommands * MaxReliableSize];
    private readonly int[] _outReliableLength = new int[MaxReliableCommands];
    private readonly byte[] _inReliable = new byte[MaxReliableCommands * MaxReliableSize];
    private readonly int[] _inReliableLength = new int[MaxReliableCommands];

    private uint _outReliableSequence;   // last queued
    private uint _outReliableAcked;      // last acknowledged by remote
    private uint _inReliableSequence;    // last received and stored
    private uint _inReliableRead;        // last handed to the caller

    private uint _fragmentSequence;
    private uint _fragmentMask;
    private int _fragmentCount = -1;
    private int _fragmentLength;

    public INetTransport? Transport { get; private set; }
    public NetAddress Remote;
    public ushort QPort { get; private set; }

    public bool IsActive => Transport != null;
    public uint OutgoingSequence { get; private set; }      // sequence the next Transmit will use
    public uint IncomingSequence { get; private set; }      // newest sequence received
    public uint OutgoingAcknowledged { get; private set; }  // newest of our sequences the remote has seen
    public int DroppedPackets { get; private set; }
    public int LastDropped { get; private set; }
    public int LastReceivedMs { get; private set; }
    public int LastSentMs { get; private set; }

    // Totals since Setup, for stats: datagrams and bytes as handed to / taken from the transport.
    public long PacketsSent { get; private set; }
    public long PacketsReceived { get; private set; }
    public long BytesSent { get; private set; }
    public long BytesReceived { get; private set; }

    public int PendingReliableCount => (int)(_outReliableSequence - _outReliableAcked);
    public int UnreadReliableCount => (int)(_inReliableSequence - _inReliableRead);

    public void Setup(INetTransport transport, in NetAddress remote, ushort qport, int nowMs)
    {
        Transport = transport;
        Remote = remote;
        QPort = qport;
        OutgoingSequence = 1;
        IncomingSequence = 0;
        OutgoingAcknowledged = 0;
        DroppedPackets = 0;
        LastDropped = 0;
        LastReceivedMs = nowMs;
        LastSentMs = nowMs;
        PacketsSent = 0;
        PacketsReceived = 0;
        BytesSent = 0;
        BytesReceived = 0;
        _outReliableSequence = 0;
        _outReliableAcked = 0;
        _inReliableSequence = 0;
        _inReliableRead = 0;
        _fragmentSequence = 0;
        _fragmentMask = 0;
        _fragmentCount = -1;
        _fragmentLength = 0;
    }

    public void Reset()
    {
        Transport = null;
        Remote = default;
    }

    public bool QueueReliable(ReadOnlySpan<byte> command)
    {
        if (command.Length > MaxReliableSize || PendingReliableCount >= MaxReliableCommands)
            return false;
        _outReliableSequence++;
        var slot = (int)(_outReliableSequence % MaxReliableCommands);
        command.CopyTo(_outReliable.AsSpan(slot * MaxReliableSize));
        _outReliableLength[slot] = command.Length;
        return true;
    }

    public bool TryReadReliable(Span<byte> destination, out int length)
    {
        if (_inReliableRead == _inReliableSequence)
        {
            length = 0;
            return false;
        }
        var slot = (int)((_inReliableRead + 1) % MaxReliableCommands);
        length = _inReliableLength[slot];
        if (length > destination.Length)
            return false;
        _inReliable.AsSpan(slot * MaxReliableSize, length).CopyTo(destination);
        _inReliableRead++;
        return true;
    }

    public bool Transmit(ReadOnlySpan<byte> payload, int nowMs)
    {
        if (Transport == null) return false;

        // Build the message: reliable header, unacknowledged commands (oldest first), payload.
        var msg = _message.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(msg, _inReliableSequence);
        var pos = MessageHeaderSize;
        var count = 0;
        var reliableBytes = 0;
        for (var seq = _outReliableAcked + 1; seq != _outReliableSequence + 1 && count < 255; seq++)
        {
            var slot = (int)(seq % MaxReliableCommands);
            var len = _outReliableLength[slot];
            if (reliableBytes + len + CommandHeaderSize > MaxReliableBytesPerMessage && count > 0)
                break;
            BinaryPrimitives.WriteUInt32LittleEndian(msg[pos..], seq);
            BinaryPrimitives.WriteUInt16LittleEndian(msg[(pos + 4)..], (ushort)len);
            _outReliable.AsSpan(slot * MaxReliableSize, len).CopyTo(msg[(pos + CommandHeaderSize)..]);
            pos += CommandHeaderSize + len;
            reliableBytes += CommandHeaderSize + len;
            count++;
        }
        msg[4] = (byte)count;

        if (pos + payload.Length > MaxMessageSize)
            return false;
        payload.CopyTo(msg[pos..]);
        var length = pos + payload.Length;

        var sequence = OutgoingSequence++;
        LastSentMs = nowMs;

        if (length + HeaderSize <= NetConstants.MaxPacketSize)
        {
            WriteHeader(_packet, sequence, false);
            msg[..length].CopyTo(_packet.AsSpan(HeaderSize));
            PacketsSent++;
            BytesSent += HeaderSize + length;
            return Transport.Send(Remote, _packet.AsSpan(0, HeaderSize + length));
        }

        // Fragments: a fragment shorter than FragmentSize ends the message (zero-length if needed).
        var ok = true;
        var start = 0;
        while (true)
        {
            var fragLen = Math.Min(FragmentSize, length - start);
            WriteHeader(_packet, sequence, true);
            BinaryPrimitives.WriteUInt16LittleEndian(_packet.AsSpan(HeaderSize), (ushort)start);
            BinaryPrimitives.WriteUInt16LittleEndian(_packet.AsSpan(HeaderSize + 2), (ushort)fragLen);
            msg.Slice(start, fragLen).CopyTo(_packet.AsSpan(HeaderSize + FragmentHeaderSize));
            PacketsSent++;
            BytesSent += HeaderSize + FragmentHeaderSize + fragLen;
            ok &=Transport.Send(Remote, _packet.AsSpan(0, HeaderSize + FragmentHeaderSize + fragLen));
            start += fragLen;
            if (fragLen < FragmentSize) break;
        }
        return ok;
    }

    // Returns true with the unreliable payload when a complete, new message arrived.
    // The payload is only valid until the next call or until the caller reuses `packet`.
    public bool Process(ReadOnlySpan<byte> packet, int nowMs, out ReadOnlySpan<byte> payload)
    {
        payload = default;
        if (packet.Length < HeaderSize) return false;

        var raw = BinaryPrimitives.ReadUInt32LittleEndian(packet);
        if (raw == ConnectionlessSequence) return false;
        PacketsReceived++;
        BytesReceived += packet.Length;

        var fragmented = (raw & FragmentBit) != 0;
        var sequence = raw & ~FragmentBit;
        var ack = BinaryPrimitives.ReadUInt32LittleEndian(packet[6..]);

        // Old and duplicate packets are dropped.
        if (!NetMath.SequenceGreater(sequence, IncomingSequence))
            return false;

        ReadOnlySpan<byte> message;
        if (fragmented)
        {
            if (packet.Length < HeaderSize + FragmentHeaderSize) return false;

            var start = BinaryPrimitives.ReadUInt16LittleEndian(packet[HeaderSize..]);
            var fragLen = BinaryPrimitives.ReadUInt16LittleEndian(packet[(HeaderSize + 2)..]);
            if (packet.Length < HeaderSize + FragmentHeaderSize + fragLen || fragLen > FragmentSize) return false;

            if (sequence != _fragmentSequence)
            {
                // Only the newest fragmented message is assembled; stragglers of older ones are dropped.
                if (_fragmentSequence != 0 && !NetMath.SequenceGreater(sequence, _fragmentSequence)) return false;
                _fragmentSequence = sequence;
                _fragmentMask = 0;
                _fragmentCount = -1;
                _fragmentLength = 0;
            }

            // Fragments may arrive in any order; losing one loses the message.
            if (start % FragmentSize != 0 || start + fragLen > MaxMessageSize) return false;
            var index = start / FragmentSize;
            if (index >= 32) return false;

            packet.Slice(HeaderSize + FragmentHeaderSize, fragLen).CopyTo(_fragments.AsSpan(start));
            _fragmentMask |= 1u << index;
            if (fragLen < FragmentSize)
            {
                _fragmentCount = index + 1;
                _fragmentLength = start + fragLen;
            }

            if (_fragmentCount < 0) return false;
            var all = _fragmentCount == 32 ? uint.MaxValue : (1u << _fragmentCount) - 1;
            if ((_fragmentMask & all) != all) return false;

            message = _fragments.AsSpan(0, _fragmentLength);
            _fragmentMask = 0;
            _fragmentCount = -1;
        }
        else
        {
            message = packet[HeaderSize..];
        }

        if (message.Length < MessageHeaderSize) return false;

        // All of its commands lie inside it, or nothing of it is taken: not its sequence, not the commands before the bad one.
        var count = message[4];
        var pos = MessageHeaderSize;
        for (var i = 0; i < count; i++)
        {
            if (pos + CommandHeaderSize > message.Length) return false;
            var len = BinaryPrimitives.ReadUInt16LittleEndian(message[(pos + 4)..]);
            pos += CommandHeaderSize + len;
            if (len > MaxReliableSize || pos > message.Length) return false;
        }
        payload = message[pos..];

        LastDropped = (int)(sequence - IncomingSequence - 1);
        if (LastDropped > 0) DroppedPackets += LastDropped;
        IncomingSequence = sequence;
        LastReceivedMs = nowMs;
        if (NetMath.SequenceGreater(ack, OutgoingAcknowledged) && NetMath.SequenceGreater(OutgoingSequence, ack))      // none that was never sent
            OutgoingAcknowledged = ack;

        // Reliable acknowledgement for our commands.
        var reliableAck = BinaryPrimitives.ReadUInt32LittleEndian(message);
        if (NetMath.SequenceGreater(reliableAck, _outReliableAcked) && !NetMath.SequenceGreater(reliableAck, _outReliableSequence))
            _outReliableAcked = reliableAck;

        // Incoming reliable commands, delivered once and in order.
        pos = MessageHeaderSize;
        for (var i = 0; i < count; i++)
        {
            var seq = BinaryPrimitives.ReadUInt32LittleEndian(message[pos..]);
            var len = BinaryPrimitives.ReadUInt16LittleEndian(message[(pos + 4)..]);
            if (seq == _inReliableSequence + 1 && UnreadReliableCount < MaxReliableCommands)
            {
                var slot = (int)(seq % MaxReliableCommands);
                message.Slice(pos + CommandHeaderSize, len).CopyTo(_inReliable.AsSpan(slot * MaxReliableSize));
                _inReliableLength[slot] = len;
                _inReliableSequence = seq;
            }
            pos += CommandHeaderSize + len;
        }
        return true;
    }

    public static bool IsConnectionless(ReadOnlySpan<byte> packet) =>
        packet.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(packet) == ConnectionlessSequence;

    public static bool TryReadQPort(ReadOnlySpan<byte> packet, out ushort qport)
    {
        if (packet.Length < HeaderSize || IsConnectionless(packet))
        {
            qport = 0;
            return false;
        }
        qport = BinaryPrimitives.ReadUInt16LittleEndian(packet[4..]);
        return true;
    }

    private void WriteHeader(Span<byte> dst, uint sequence, bool fragment)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(dst, fragment ? sequence | FragmentBit : sequence);
        BinaryPrimitives.WriteUInt16LittleEndian(dst[4..], QPort);
        BinaryPrimitives.WriteUInt32LittleEndian(dst[6..], IncomingSequence);
    }
}
