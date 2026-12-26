//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NoZ;

public enum NetDisconnectReason : byte
{
    None,
    ClientDisconnect,
    ServerDisconnect,
    Timeout,
    ServerFull,
    BadProtocol,
    BadChallenge,
    Kicked,
    ConnectFailed,
    // A transport with connections (Steam) said the peer is gone (INetTransport.TryGetLost):
    PeerClosed,             // the peer closed it without one of the reasons above
    ConnectionProblem,      // it broke on the way (no route, the relay, Steam itself)
    // A host that chooses who may join (SteamTransport.Admit):
    NotOpen,                // it takes no new players now
    NotInvited,             // it does, but not this one
    ClosedByHost,           // the host ended it for everyone else; its own game goes on
    // A new reason goes at the end (the numbers are on the wire) and into NetConstants.LastReason.
}

public enum NetEventType : byte
{
    None,

    // Server side
    ClientConnected,        // Slot; payload = user info
    ClientActive,           // Slot sent Begin for the current gamestate
    ClientDisconnected,     // Slot, Reason

    // Client side
    Connected,              // Slot assigned, waiting for gamestate
    Gamestate,              // payload = gamestate, Sequence = gamestate id
    Active,                 // server started sending game messages
    Disconnected,           // Reason

    // Both
    Message,                // unreliable game payload, Sequence = channel sequence it arrived with
    Reliable,               // reliable command payload, in order
}

public struct NetEvent
{
    public NetEventType Type;
    public NetDisconnectReason Reason;
    public byte Slot;
    public uint Sequence;
    internal int Offset;
    internal int Length;
}

// Fixed-size event queue with a byte arena for payloads. Cleared at the start of each Poll;
// payload spans stay valid until then.
internal sealed class NetEventQueue
{
    private readonly NetEvent[] _events;
    private readonly byte[] _arena;
    private int _count;
    private int _read;
    private int _arenaUsed;

    public int Dropped { get; private set; }        // stays 0: nothing is read that has no room (HasRoomForPacket)

    // The most that one packet leads to: its reliable commands and what comes with them, all of it out of one message.
    private const int EventsPerPacket = NetChannel.MaxReliableCommands + 3;

    // Asked before each packet is read: with it nothing that was read is ever dropped, and what isn't read waits in the
    // transport for the next Poll. others: events that may still come without a packet.
    public bool HasRoomForPacket(int others) =>
        _count + EventsPerPacket + others <= _events.Length && _arenaUsed + NetChannel.MaxMessageSize <= _arena.Length;

    public NetEventQueue(int maxEvents, int arenaSize)
    {
        _events = new NetEvent[maxEvents];
        _arena = new byte[arenaSize];
    }

    public void Clear()
    {
        _count = 0;
        _read = 0;
        _arenaUsed = 0;
    }

    public bool Push(NetEventType type, int slot, NetDisconnectReason reason, uint sequence, ReadOnlySpan<byte> payload)
    {
        if (_count >= _events.Length || _arenaUsed + payload.Length > _arena.Length)
        {
            Dropped++;
            return false;
        }
        payload.CopyTo(_arena.AsSpan(_arenaUsed));
        _events[_count++] = new NetEvent
        {
            Type = type,
            Slot = (byte)slot,
            Reason = reason,
            Sequence = sequence,
            Offset = _arenaUsed,
            Length = payload.Length,
        };
        _arenaUsed += payload.Length;
        return true;
    }

    public bool TryGet(out NetEvent e)
    {
        if (_read >= _count)
        {
            e = default;
            return false;
        }
        e = _events[_read++];
        return true;
    }

    public ReadOnlySpan<byte> GetPayload(in NetEvent e) => _arena.AsSpan(e.Offset, e.Length);
}

internal enum NetOob : byte
{
    GetChallenge = 1,
    Challenge = 2,
    Connect = 3,
    ConnectResponse = 4,
    Reject = 5,
    Disconnect = 6,
}

internal enum NetKind : byte
{
    Gamestate = 1,   // server -> client: i32 id, bytes
    Game = 2,        // both: bytes
    Begin = 3,       // client -> server: i32 gamestate id
    Keepalive = 4,   // both: nothing
}

internal static class NetOobWriter
{
    public const int HeaderSize = 5;

    public static Span<byte> Begin(Span<byte> buffer, NetOob type)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer, NetChannel.ConnectionlessSequence);
        buffer[4] = (byte)type;
        return buffer[HeaderSize..];
    }
}

public struct NetServerConfig
{
    public int MaxClients;
    public uint Protocol;
    public int TimeoutMs;
    public int GamestateResendMs;
    public int KeepaliveMs;
    public int MaxUserInfo;
    public int MaxGamestate;
    public int MaxPacketsPerPoll;       // read from each transport; the rest waits for the next Poll. 0: 256 and 64 a client

    public static NetServerConfig Default => new()
    {
        MaxClients = 8,
        Protocol = 1,
        TimeoutMs = 10000,
        GamestateResendMs = 1000,
        KeepaliveMs = 1000,
        MaxUserInfo = 256,
        MaxGamestate = NetChannel.MaxMessageSize - 1024,
    };
}

public enum NetSlotState : byte
{
    Free,
    Connected,      // waiting for Begin on the current gamestate
    Active,
}

public sealed class NetServer
{
    private const int MaxTransports = 4;
    private const int ChallengeShift = 16;          // a challenge is good for 65 to 131 s
    private const int DisconnectRepeat = 3;
    private const int MaxPeers = 64;                // of one transport that are looked after
    private const int NoSlotMs = 30000;             // a peer without a slot is closed after this: Steam alone may take 20 s to connect
    private const int RefusedMs = 1000;             // and a refused one after this: it has read the refusal by then

    // A transport's peer that has no slot.
    private struct Waiting
    {
        public NetAddress Address;
        public int CloseMs;
        public NetDisconnectReason Reason;
    }

    private struct Slot
    {
        public NetSlotState State;
        public int Transport;
        public uint Challenge;
        public int LastGamestateMs;
        public int UserInfoLength;
    }

    private readonly NetServerConfig _config;
    private readonly INetTransport?[] _transports = new INetTransport?[MaxTransports];
    private readonly Slot[] _slots;
    private readonly NetChannel[] _channels;
    private readonly byte[] _userInfo;
    private readonly Waiting[] _waiting = new Waiting[MaxTransports * MaxPeers];
    private readonly NetEventQueue _events;
    private readonly byte[] _receive = new byte[NetConstants.MaxReceiveSize];
    private readonly byte[] _send = new byte[NetChannel.MaxMessageSize];
    private readonly byte[] _oob = new byte[NetConstants.MaxPacketSize];
    private readonly byte[] _reliable = new byte[NetChannel.MaxReliableSize];
    private readonly byte[] _gamestate;
    private int _gamestateLength;
    private readonly ulong _challengeKey0, _challengeKey1;
    private readonly int _maxPackets;
    private int _polls;
    private readonly bool[] _behind = new bool[MaxTransports];          // the last Poll left packets unread
    private readonly int[] _behindSinceMs = new int[MaxTransports];

    // The game's word on a new connection, whatever transport it came over: None lets it in, anything
    // else is told to it. replaces: a slot it takes over (the same player's old connection, not timed out
    // yet), -1 for none; that slot's ClientDisconnected comes before the new one's ClientConnected.
    // Null: everybody while there is a slot. Set once; asked while Poll reads the packets.
    public delegate NetDisconnectReason AdmitClient(in NetAddress from, ReadOnlySpan<byte> userInfo, out int replaces);
    public AdmitClient? Admit;

    public int TransportCount { get; private set; }
    public int MaxClients => _config.MaxClients;
    public int GamestateId { get; private set; }
    public int EventsDropped => _events.Dropped;

    // seed: for tests, whose runs are then the same. 0: the challenges' key is a real secret.
    public NetServer(in NetServerConfig config, uint seed = 0)
    {
        _config = config;
        _maxPackets = config.MaxPacketsPerPoll > 0 ? config.MaxPacketsPerPoll : 256 + 64 * config.MaxClients;
        _slots = new Slot[config.MaxClients];
        _channels = new NetChannel[config.MaxClients];
        for (var i = 0; i < _channels.Length; i++)
            _channels[i] = new NetChannel();
        _userInfo = new byte[config.MaxClients * config.MaxUserInfo];
        _gamestate = new byte[config.MaxGamestate];
        _events = new NetEventQueue(1024, 256 * 1024);
        Span<ulong> key = [seed, ~(ulong)seed];
        if (seed == 0) RandomNumberGenerator.Fill(MemoryMarshal.AsBytes(key));
        (_challengeKey0, _challengeKey1) = (key[0], key[1]);
    }

    public int AddTransport(INetTransport transport)
    {
        if (TransportCount >= MaxTransports) throw new InvalidOperationException("Too many transports");
        _transports[TransportCount] = transport;
        return TransportCount++;
    }

    public NetSlotState GetState(int slot) => _slots[slot].State;
    public NetChannel GetChannel(int slot) => _channels[slot];
    public NetAddress GetAddress(int slot) => _channels[slot].Remote;
    public ReadOnlySpan<byte> GetUserInfo(int slot) => _userInfo.AsSpan(slot * _config.MaxUserInfo, _slots[slot].UserInfoLength);

    public bool TryGetEvent(out NetEvent e) => _events.TryGet(out e);
    public ReadOnlySpan<byte> GetPayload(in NetEvent e) => _events.GetPayload(e);

    // New level / restart: every client gets the new gamestate and must Begin again.
    public void SetGamestate(ReadOnlySpan<byte> data, int nowMs)
    {
        if (data.Length > _gamestate.Length) throw new ArgumentException("Gamestate too large");
        data.CopyTo(_gamestate);
        _gamestateLength = data.Length;
        GamestateId++;
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].State == NetSlotState.Free) continue;
            _slots[i].State = NetSlotState.Connected;
            SendGamestate(i, nowMs);
        }
    }

    // Same level, newer contents (Quake 3 builds the gamestate when it sends it, so it holds
    // the configstrings of that moment): clients still connecting get these bytes on the next
    // resend; clients that already have the gamestate keep it and must learn the change some
    // other way (reliable commands queued at the same time). Keeps the id, so nobody re-Begins.
    public void UpdateGamestate(ReadOnlySpan<byte> data)
    {
        if (data.Length > _gamestate.Length) throw new ArgumentException("Gamestate too large");
        data.CopyTo(_gamestate);
        _gamestateLength = data.Length;
    }

    public bool Send(int slot, ReadOnlySpan<byte> payload, int nowMs)
    {
        if (_slots[slot].State != NetSlotState.Active) return false;
        if (payload.Length + 1 > _send.Length) return false;
        _send[0] = (byte)NetKind.Game;
        payload.CopyTo(_send.AsSpan(1));
        return _channels[slot].Transmit(_send.AsSpan(0, payload.Length + 1), nowMs);
    }

    public bool QueueReliable(int slot, ReadOnlySpan<byte> command) =>
        _slots[slot].State != NetSlotState.Free && _channels[slot].QueueReliable(command);

    public void Drop(int slot, NetDisconnectReason reason, int nowMs)
    {
        ref var s = ref _slots[slot];
        if (s.State == NetSlotState.Free) return;

        var channel = _channels[slot];
        var body = NetOobWriter.Begin(_oob, NetOob.Disconnect);
        body[0] = (byte)reason;
        for (var i = 0; i < DisconnectRepeat; i++)
            channel.Transport?.Send(channel.Remote, _oob.AsSpan(0, NetOobWriter.HeaderSize + 1));

        Free(slot, reason, closePeer: true);
    }

    public void Shutdown(int nowMs)
    {
        for (var i = 0; i < _slots.Length; i++)
            Drop(i, NetDisconnectReason.ServerDisconnect, nowMs);
    }

    public void Poll(int nowMs)
    {
        _events.Clear();

        // Another transport first each time: one with too much to read leaves the others their share.
        _polls++;
        for (var n = 0; n < TransportCount; n++)
        {
            var t = (int)((uint)(_polls + n) % (uint)TransportCount);
            var transport = _transports[t]!;
            // Peers the transport lost first (Steam: closed, or broken on the way): their slots
            // free now, not after TimeoutMs of silence, and before a new connection from the same
            // peer is read.
            while (transport.TryGetLost(out var lost, out var reason))
                FreeLost(t, lost, reason);
            ReadPackets(t, transport, nowMs);
            ClosePeersWithoutSlot(t, transport, nowMs);
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            ref var s = ref _slots[i];
            if (s.State == NetSlotState.Free) continue;
            var channel = _channels[i];

            // Silent only if there was the time to read what came: after a long frame of ours it may still lie there.
            if (nowMs - channel.LastReceivedMs > _config.TimeoutMs &&
                (!_behind[s.Transport] || nowMs - _behindSinceMs[s.Transport] > _config.TimeoutMs))
            {
                Free(i, NetDisconnectReason.Timeout, closePeer: true);
                continue;
            }

            if (s.State == NetSlotState.Connected && nowMs - s.LastGamestateMs >= _config.GamestateResendMs)
                SendGamestate(i, nowMs);
            else if (s.State == NetSlotState.Active && nowMs - channel.LastSentMs >= _config.KeepaliveMs)
                SendKeepalive(channel, nowMs);
        }
    }

    // Whoever holds one of a transport's few connections has a slot, or is on the way to one, or makes room.
    private void ClosePeersWithoutSlot(int t, INetTransport transport, int nowMs)
    {
        for (var i = 0; i < MaxPeers && transport.TryGetPeer(i, out var peer); i++)
        {
            ref var w = ref _waiting[t * MaxPeers + i];
            if (!peer.IsValid || HasSlot(t, peer))
                w = default;
            else if (w.Address != peer)
                w = new Waiting { Address = peer, CloseMs = nowMs + NoSlotMs, Reason = NetDisconnectReason.Timeout };
            else if (nowMs - w.CloseMs >= 0)
            {
                transport.ClosePeer(peer, w.Reason);
                w = default;
            }
        }
    }

    private bool HasSlot(int transport, in NetAddress peer)
    {
        for (var i = 0; i < _slots.Length; i++)
            if (_slots[i].State != NetSlotState.Free && _slots[i].Transport == transport && _channels[i].Remote.EqualsIgnorePort(peer))
                return true;
        return false;
    }

    private void ReadPackets(int t, INetTransport transport, int nowMs)
    {
        // Without a packet every slot can still end once, by its silence or by Drop before the next Poll.
        for (var left = _maxPackets; left > 0 && _events.HasRoomForPacket(_slots.Length); left--)
        {
            if (!transport.TryReceive(out var from, _receive, out var length))
            {
                _behind[t] = false;
                return;
            }
            HandlePacket(t, from, _receive.AsSpan(0, length), nowMs);
        }
        if (_behind[t]) return;
        _behind[t] = true;
        _behindSinceMs[t] = nowMs;
    }

    private void HandlePacket(int transport, in NetAddress from, ReadOnlySpan<byte> packet, int nowMs)
    {
        if (NetChannel.IsConnectionless(packet))
        {
            HandleConnectionless(transport, from, packet, nowMs);
            return;
        }

        if (!NetChannel.TryReadQPort(packet, out var qport))
            return;

        var slot = FindSlot(transport, from, qport);
        if (slot < 0) return;

        var channel = _channels[slot];
        if (!channel.Process(packet, nowMs, out var message))
            return;
        // The client's port may change behind a NAT; the qport keeps the slot. Only a message that was taken moves it.
        channel.Remote = from;

        while (channel.TryReadReliable(_reliable, out var len))
            _events.Push(NetEventType.Reliable, slot, NetDisconnectReason.None, 0, _reliable.AsSpan(0, len));

        if (message.Length == 0) return;

        ref var s = ref _slots[slot];
        switch ((NetKind)message[0])
        {
            case NetKind.Begin:
                if (message.Length >= 5 && s.State == NetSlotState.Connected &&
                    BinaryPrimitives.ReadInt32LittleEndian(message[1..]) == GamestateId)
                {
                    s.State = NetSlotState.Active;
                    _events.Push(NetEventType.ClientActive, slot, NetDisconnectReason.None, 0, default);
                    SendKeepalive(channel, nowMs);
                }
                break;

            case NetKind.Game:
                if (s.State == NetSlotState.Active)
                    _events.Push(NetEventType.Message, slot, NetDisconnectReason.None, channel.IncomingSequence, message[1..]);
                break;
        }
    }

    private void HandleConnectionless(int transport, in NetAddress from, ReadOnlySpan<byte> packet, int nowMs)
    {
        if (packet.Length < NetOobWriter.HeaderSize) return;
        var body = packet[NetOobWriter.HeaderSize..];

        switch ((NetOob)packet[4])
        {
            case NetOob.GetChallenge:
            {
                if (body.Length < 4) return;
                if (BinaryPrimitives.ReadUInt32LittleEndian(body) != _config.Protocol)
                {
                    SendReject(transport, from, NetDisconnectReason.BadProtocol, nowMs);
                    return;
                }
                var challenge = Challenge(from, (uint)nowMs >> ChallengeShift);
                var reply = NetOobWriter.Begin(_oob, NetOob.Challenge);
                BinaryPrimitives.WriteUInt32LittleEndian(reply, challenge);
                _transports[transport]!.Send(from, _oob.AsSpan(0, NetOobWriter.HeaderSize + 4));
                break;
            }

            case NetOob.Connect:
                HandleConnect(transport, from, body, nowMs);
                break;

            case NetOob.Disconnect:
            {
                if (body.Length < 2) return;
                var qport = BinaryPrimitives.ReadUInt16LittleEndian(body);
                var slot = FindSlot(transport, from, qport);
                if (slot >= 0) Free(slot, NetDisconnectReason.ClientDisconnect, closePeer: true);
                break;
            }
        }
    }

    private void HandleConnect(int transport, in NetAddress from, ReadOnlySpan<byte> body, int nowMs)
    {
        // u32 protocol, u32 challenge, u16 qport, u16 userInfoLength, userInfo
        if (body.Length < 12) return;
        var protocol = BinaryPrimitives.ReadUInt32LittleEndian(body);
        var challenge = BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
        var qport = BinaryPrimitives.ReadUInt16LittleEndian(body[8..]);
        var infoLength = BinaryPrimitives.ReadUInt16LittleEndian(body[10..]);
        if (body.Length < 12 + infoLength) return;
        var info = body.Slice(12, Math.Min((int)infoLength, _config.MaxUserInfo));

        if (protocol != _config.Protocol)
        {
            SendReject(transport, from, NetDisconnectReason.BadProtocol, nowMs);
            return;
        }

        if (!CheckChallenge(from, challenge, nowMs))
        {
            SendReject(transport, from, NetDisconnectReason.BadChallenge, nowMs);
            return;
        }

        var existing = FindSlot(transport, from, qport);
        if (existing >= 0)
        {
            // A duplicate of the Connect we already accepted: the response was probably lost.
            if (_slots[existing].Challenge == challenge)
            {
                SendConnectResponse(existing, challenge);
                return;
            }
            // Same client, new attempt: it restarted. Its connection (Steam) is the new one too.
            Free(existing, NetDisconnectReason.ClientDisconnect, closePeer: false);
        }

        if (Admit != null)
        {
            var refused = Admit(from, info, out var replaces);
            if (refused != NetDisconnectReason.None)
            {
                SendReject(transport, from, refused, nowMs);
                return;
            }
            // Nothing is sent to the old one: over Steam it is the same peer.
            if (replaces >= 0 && _slots[replaces].State != NetSlotState.Free)
                Free(replaces, NetDisconnectReason.ClientDisconnect, closePeer: false);
        }

        var slot = -1;
        for (var i = 0; i < _slots.Length; i++)
            if (_slots[i].State == NetSlotState.Free) { slot = i; break; }

        if (slot < 0)
        {
            SendReject(transport, from, NetDisconnectReason.ServerFull, nowMs);
            return;
        }

        ref var s = ref _slots[slot];
        s.State = NetSlotState.Connected;
        s.Transport = transport;
        s.Challenge = challenge;
        s.LastGamestateMs = nowMs - _config.GamestateResendMs;
        s.UserInfoLength = info.Length;
        info.CopyTo(_userInfo.AsSpan(slot * _config.MaxUserInfo));
        _channels[slot].Setup(_transports[transport]!, from, qport, nowMs);

        SendConnectResponse(slot, challenge);
        _events.Push(NetEventType.ClientConnected, slot, NetDisconnectReason.None, 0, info);
        SendGamestate(slot, nowMs);
    }

    private void SendConnectResponse(int slot, uint challenge)
    {
        var channel = _channels[slot];
        var body = NetOobWriter.Begin(_oob, NetOob.ConnectResponse);
        body[0] = (byte)slot;
        BinaryPrimitives.WriteUInt32LittleEndian(body[1..], challenge);
        channel.Transport!.Send(channel.Remote, _oob.AsSpan(0, NetOobWriter.HeaderSize + 5));
    }

    // The reason, then our protocol: a client of another version can say which side is older.
    private void SendReject(int transport, in NetAddress to, NetDisconnectReason reason, int nowMs)
    {
        var body = NetOobWriter.Begin(_oob, NetOob.Reject);
        body[0] = (byte)reason;
        BinaryPrimitives.WriteUInt32LittleEndian(body[1..], _config.Protocol);
        _transports[transport]!.Send(to, _oob.AsSpan(0, NetOobWriter.HeaderSize + 5));

        // Its connection goes too, a little later: closed at once, the refusal would be lost with it. Asking again wins no time.
        foreach (ref var w in _waiting.AsSpan(transport * MaxPeers, MaxPeers))
        {
            if (!w.Address.IsValid || !w.Address.EqualsIgnorePort(to) || nowMs + RefusedMs - w.CloseMs >= 0) continue;
            w.CloseMs = nowMs + RefusedMs;
            w.Reason = reason;
        }
    }

    private void SendGamestate(int slot, int nowMs)
    {
        _slots[slot].LastGamestateMs = nowMs;
        _send[0] = (byte)NetKind.Gamestate;
        BinaryPrimitives.WriteInt32LittleEndian(_send.AsSpan(1), GamestateId);
        _gamestate.AsSpan(0, _gamestateLength).CopyTo(_send.AsSpan(5));
        _channels[slot].Transmit(_send.AsSpan(0, 5 + _gamestateLength), nowMs);
    }

    private void SendKeepalive(NetChannel channel, int nowMs)
    {
        _send[0] = (byte)NetKind.Keepalive;
        channel.Transmit(_send.AsSpan(0, 1), nowMs);
    }

    private int FindSlot(int transport, in NetAddress from, ushort qport)
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].State == NetSlotState.Free || _slots[i].Transport != transport) continue;
            var channel = _channels[i];
            if (channel.QPort == qport && channel.Remote.EqualsIgnorePort(from))
                return i;
        }
        return -1;
    }

    // Every slot of this transport the lost peer held (one per qport).
    private void FreeLost(int transport, in NetAddress peer, NetDisconnectReason reason)
    {
        foreach (ref var w in _waiting.AsSpan(transport * MaxPeers, MaxPeers))
            if (w.Address.EqualsIgnorePort(peer)) w = default;          // its next connection begins anew
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].State == NetSlotState.Free || _slots[i].Transport != transport) continue;
            if (_channels[i].Remote.EqualsIgnorePort(peer))
                Free(i, reason, closePeer: false);
        }
    }

    // closePeer: the transport closes its connection to the peer as well (nothing on a socket),
    // unless the peer's next attempt arrives on that same connection.
    private void Free(int slot, NetDisconnectReason reason, bool closePeer)
    {
        if (closePeer && _channels[slot].Transport is { } transport)
            transport.ClosePeer(_channels[slot].Remote, reason);
        _slots[slot] = default;
        _channels[slot].Reset();
        _events.Push(NetEventType.ClientDisconnected, slot, reason, 0, default);
    }

    private bool CheckChallenge(in NetAddress from, uint challenge, int nowMs)
    {
        var time = (uint)nowMs >> ChallengeShift;
        return challenge == Challenge(from, time) || challenge == Challenge(from, (time - 1) & (uint.MaxValue >> ChallengeShift));
    }

    // Shows that somebody hears us at the address they send from. Nothing is kept for it, so no number of others who ask
    // pushes it out: it is the address and the time under our key (SipHash-2-4), and made again to compare.
    private uint Challenge(in NetAddress from, uint time)
    {
        ReadOnlySpan<byte> bytes = from.Bytes;
        var v0 = _challengeKey0 ^ 0x736f6d6570736575;
        var v1 = _challengeKey1 ^ 0x646f72616e646f6d;
        var v2 = _challengeKey0 ^ 0x6c7967656e657261;
        var v3 = _challengeKey1 ^ 0x7465646279746573;
        Take(BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        Take(BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]));
        Take((ulong)time << 32 | (uint)from.Port << 8 | (byte)from.Kind);
        Take(24ul << 56);
        v2 ^= 0xff;
        for (var i = 0; i < 4; i++) Round();
        var hash = v0 ^ v1 ^ v2 ^ v3;
        return (uint)(hash ^ hash >> 32) | 1;

        void Take(ulong m)
        {
            v3 ^= m;
            Round();
            Round();
            v0 ^= m;
        }

        void Round()
        {
            v0 += v1; v1 = BitOperations.RotateLeft(v1, 13) ^ v0; v0 = BitOperations.RotateLeft(v0, 32);
            v2 += v3; v3 = BitOperations.RotateLeft(v3, 16) ^ v2;
            v0 += v3; v3 = BitOperations.RotateLeft(v3, 21) ^ v0;
            v2 += v1; v1 = BitOperations.RotateLeft(v1, 17) ^ v2; v2 = BitOperations.RotateLeft(v2, 32);
        }
    }
}

public struct NetClientConfig
{
    public uint Protocol;
    public int TimeoutMs;
    public int ConnectTimeoutMs;
    public int SteamConnectTimeoutMs;   // to a Steam address: Steam's first connection finds its relay route first
    public int RetryMs;
    public int KeepaliveMs;
    public int MaxPacketsPerPoll;       // the rest waits for the next Poll. 0: 512
    public int MaxClients;              // the server's: a slot past them is no connection. 0: any, up to 255; a game sets what its arrays hold

    public static NetClientConfig Default => new()
    {
        Protocol = 1,
        TimeoutMs = 10000,
        ConnectTimeoutMs = 10000,
        SteamConnectTimeoutMs = 20000,
        RetryMs = 500,
        KeepaliveMs = 1000,
    };

    // How long Connect waits for the server, by the kind of its address.
    public readonly int ConnectTimeoutFor(in NetAddress server) =>
        server.Kind == NetAddressKind.Steam ? SteamConnectTimeoutMs : ConnectTimeoutMs;
}

public enum NetClientState : byte
{
    Disconnected,
    Challenging,
    Connecting,
    Connected,      // slot assigned, waiting for gamestate
    Primed,         // gamestate received, Begin sent
    Active,
}

public sealed class NetClient
{
    private const int DisconnectRepeat = 3;
    private const int BeginRetryMs = 100;

    private readonly NetClientConfig _config;
    private readonly NetChannel _channel = new();
    private readonly NetEventQueue _events = new(512, 256 * 1024);
    private readonly byte[] _receive = new byte[NetConstants.MaxReceiveSize];
    private readonly byte[] _send = new byte[NetChannel.MaxMessageSize];
    private readonly byte[] _oob = new byte[NetConstants.MaxPacketSize];
    private readonly byte[] _reliable = new byte[NetChannel.MaxReliableSize];
    private readonly byte[] _userInfo = new byte[1024];
    private int _userInfoLength;
    private INetTransport? _transport;
    private NetAddress _server;
    private ushort _qport;
    private uint _challenge;
    private int _waitedMs, _polledMs;       // for the server to take us, and when we last looked
    private int _connectTimeoutMs;
    private int _lastRequestMs;
    private bool _behind;                   // the last Poll left packets unread, and since when
    private int _behindSinceMs;
    private NetRandom _random;

    public NetClientState State { get; private set; }
    public NetDisconnectReason DisconnectReason { get; private set; }
    public uint ServerProtocol { get; private set; }        // as a refusal told it; 0: no refusal, or a server too old to say
    public int Slot { get; private set; } = -1;
    public int GamestateId { get; private set; }
    public NetAddress ServerAddress => _server;
    public int ConnectTimeoutMs => _connectTimeoutMs;       // this connection's (NetClientConfig.ConnectTimeoutFor)
    public NetChannel Channel => _channel;
    public int EventsDropped => _events.Dropped;

    public NetClient(in NetClientConfig config, uint seed = 0)
    {
        _config = config;
        _random = new NetRandom(seed != 0 ? seed : (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue));      // the qport is not to be guessed
    }

    public bool TryGetEvent(out NetEvent e) => _events.TryGet(out e);
    public ReadOnlySpan<byte> GetPayload(in NetEvent e) => _events.GetPayload(e);

    public void Connect(INetTransport transport, in NetAddress server, ReadOnlySpan<byte> userInfo, int nowMs)
    {
        if (State != NetClientState.Disconnected)
            Disconnect(nowMs);

        if (userInfo.Length > _userInfo.Length) throw new ArgumentException("User info too large");
        userInfo.CopyTo(_userInfo);
        _userInfoLength = userInfo.Length;
        _transport = transport;
        _server = server;
        _qport = (ushort)(_random.NextUInt() & 0xFFFF);
        _challenge = 0;
        (_waitedMs, _polledMs) = (0, nowMs);
        _connectTimeoutMs = _config.ConnectTimeoutFor(server);
        Slot = -1;
        GamestateId = -1;
        DisconnectReason = NetDisconnectReason.None;
        ServerProtocol = 0;
        _behind = false;
        State = NetClientState.Challenging;
        SendGetChallenge(nowMs);
    }

    public void Disconnect(int nowMs)
    {
        if (State == NetClientState.Disconnected) return;
        if (_transport != null && State >= NetClientState.Connecting) SayGoodbye();
        _transport?.ClosePeer(_server, NetDisconnectReason.ClientDisconnect);
        Close(NetDisconnectReason.ClientDisconnect, pushEvent: false);
    }

    private void SayGoodbye()
    {
        var body = NetOobWriter.Begin(_oob, NetOob.Disconnect);
        BinaryPrimitives.WriteUInt16LittleEndian(body, _qport);
        for (var i = 0; i < DisconnectRepeat; i++)
            _transport!.Send(_server, _oob.AsSpan(0, NetOobWriter.HeaderSize + 2));
    }

    public bool Send(ReadOnlySpan<byte> payload, int nowMs)
    {
        if (State != NetClientState.Active) return false;
        if (payload.Length + 1 > _send.Length) return false;
        _send[0] = (byte)NetKind.Game;
        payload.CopyTo(_send.AsSpan(1));
        return _channel.Transmit(_send.AsSpan(0, payload.Length + 1), nowMs);
    }

    public bool QueueReliable(ReadOnlySpan<byte> command) =>
        State >= NetClientState.Connected && _channel.QueueReliable(command);

    public void Poll(int nowMs)
    {
        _events.Clear();
        if (State == NetClientState.Disconnected || _transport == null) return;

        var left = _config.MaxPacketsPerPoll > 0 ? _config.MaxPacketsPerPoll : 512;
        var allRead = false;
        for (; left > 0 && _events.HasRoomForPacket(1); left--)
        {
            if (!_transport.TryReceive(out var from, _receive, out var length))
            {
                allRead = true;
                break;
            }
            if (from != _server) continue;
            HandlePacket(_receive.AsSpan(0, length), nowMs);
            if (State == NetClientState.Disconnected) return;
        }
        if (!allRead && !_behind) _behindSinceMs = nowMs;
        _behind = !allRead;

        // The transport lost the server (Steam: it closed, or the route broke): now, not after
        // TimeoutMs of silence. A refused connection ends as ConnectFailed, not as the wait.
        while (_transport.TryGetLost(out var lost, out var lostReason))
        {
            if (!lost.EqualsIgnorePort(_server)) continue;
            Close(State < NetClientState.Connected && lostReason == NetDisconnectReason.ConnectionProblem
                ? NetDisconnectReason.ConnectFailed : lostReason, pushEvent: true);
            return;
        }

        switch (State)
        {
            case NetClientState.Challenging:
            case NetClientState.Connecting:
                // Only time in which we could have heard it counts: a program that stands still while it starts (a slow or
                // busy PC, for longer than the whole wait) looks once and waits on, and asks again.
                _waitedMs += Math.Min(nowMs - _polledMs, _config.RetryMs);
                _polledMs = nowMs;
                if (_waitedMs > _connectTimeoutMs)
                {
                    Close(NetDisconnectReason.ConnectFailed, pushEvent: true);
                    return;
                }
                if (nowMs - _lastRequestMs >= _config.RetryMs)
                {
                    if (State == NetClientState.Challenging) SendGetChallenge(nowMs);
                    else SendConnect(nowMs);
                }
                break;

            case NetClientState.Connected:
            case NetClientState.Primed:
            case NetClientState.Active:
                // As on the server: not silent while what it sent may still lie unread.
                if (nowMs - _channel.LastReceivedMs > _config.TimeoutMs && (!_behind || nowMs - _behindSinceMs > _config.TimeoutMs))
                {
                    Close(NetDisconnectReason.Timeout, pushEvent: true);
                    return;
                }
                if (State == NetClientState.Primed && nowMs - _lastRequestMs >= BeginRetryMs)
                    SendBegin(nowMs);
                else if (nowMs - _channel.LastSentMs >= _config.KeepaliveMs)
                {
                    _send[0] = (byte)NetKind.Keepalive;
                    _channel.Transmit(_send.AsSpan(0, 1), nowMs);
                }
                break;
        }
    }

    private void HandlePacket(ReadOnlySpan<byte> packet, int nowMs)
    {
        if (NetChannel.IsConnectionless(packet))
        {
            HandleConnectionless(packet, nowMs);
            return;
        }

        if (State < NetClientState.Connected) return;
        if (!_channel.Process(packet, nowMs, out var message)) return;

        while (_channel.TryReadReliable(_reliable, out var len))
            _events.Push(NetEventType.Reliable, Slot, NetDisconnectReason.None, 0, _reliable.AsSpan(0, len));

        if (message.Length == 0) return;

        switch ((NetKind)message[0])
        {
            case NetKind.Gamestate:
            {
                if (message.Length < 5) return;
                var id = BinaryPrimitives.ReadInt32LittleEndian(message[1..]);
                if (id == GamestateId && State >= NetClientState.Primed) return;
                GamestateId = id;
                State = NetClientState.Primed;
                _events.Push(NetEventType.Gamestate, Slot, NetDisconnectReason.None, (uint)id, message[5..]);
                SendBegin(nowMs);
                break;
            }

            case NetKind.Game:
                BecomeActive();
                if (State == NetClientState.Active)
                    _events.Push(NetEventType.Message, Slot, NetDisconnectReason.None, _channel.IncomingSequence, message[1..]);
                break;

            case NetKind.Keepalive:
                BecomeActive();
                break;
        }
    }

    private void BecomeActive()
    {
        // The server only sends game/keepalive messages to active slots.
        if (State != NetClientState.Primed) return;
        State = NetClientState.Active;
        _events.Push(NetEventType.Active, Slot, NetDisconnectReason.None, (uint)GamestateId, default);
    }

    private void HandleConnectionless(ReadOnlySpan<byte> packet, int nowMs)
    {
        if (packet.Length < NetOobWriter.HeaderSize) return;
        var body = packet[NetOobWriter.HeaderSize..];

        switch ((NetOob)packet[4])
        {
            case NetOob.Challenge:
                if (State != NetClientState.Challenging || body.Length < 4) return;
                _challenge = BinaryPrimitives.ReadUInt32LittleEndian(body);
                State = NetClientState.Connecting;
                SendConnect(nowMs);
                break;

            case NetOob.ConnectResponse:
            {
                if (State != NetClientState.Connecting || body.Length < 5) return;
                if (BinaryPrimitives.ReadUInt32LittleEndian(body[1..]) != _challenge) return;
                if (_config.MaxClients > 0 && body[0] >= _config.MaxClients)
                {
                    SayGoodbye();
                    _transport!.ClosePeer(_server, NetDisconnectReason.ClientDisconnect);
                    Close(NetDisconnectReason.ConnectFailed, pushEvent: true);
                    return;
                }
                Slot = body[0];
                _channel.Setup(_transport!, _server, _qport, nowMs);
                State = NetClientState.Connected;
                _events.Push(NetEventType.Connected, Slot, NetDisconnectReason.None, 0, default);
                break;
            }

            case NetOob.Reject:
                if (State is not (NetClientState.Challenging or NetClientState.Connecting) || body.Length < 1) return;
                if (body.Length >= 5) ServerProtocol = BinaryPrimitives.ReadUInt32LittleEndian(body[1..]);
                Close(ReasonFor(body[0]), pushEvent: true);
                break;

            case NetOob.Disconnect:
                if (State < NetClientState.Connected) return;
                Close(body.Length > 0 ? ReasonFor(body[0]) : NetDisconnectReason.ServerDisconnect, pushEvent: true);
                break;
        }
    }

    // One this version doesn't know, a newer server's: only that it was the server.
    private static NetDisconnectReason ReasonFor(byte told) =>
        told is > 0 and <= (byte)NetConstants.LastReason ? (NetDisconnectReason)told : NetDisconnectReason.ServerDisconnect;

    private void SendGetChallenge(int nowMs)
    {
        _lastRequestMs = nowMs;
        var body = NetOobWriter.Begin(_oob, NetOob.GetChallenge);
        BinaryPrimitives.WriteUInt32LittleEndian(body, _config.Protocol);
        _transport!.Send(_server, _oob.AsSpan(0, NetOobWriter.HeaderSize + 4));
    }

    private void SendConnect(int nowMs)
    {
        _lastRequestMs = nowMs;
        var body = NetOobWriter.Begin(_oob, NetOob.Connect);
        BinaryPrimitives.WriteUInt32LittleEndian(body, _config.Protocol);
        BinaryPrimitives.WriteUInt32LittleEndian(body[4..], _challenge);
        BinaryPrimitives.WriteUInt16LittleEndian(body[8..], _qport);
        var info = Math.Min(_userInfoLength, body.Length - 12);
        BinaryPrimitives.WriteUInt16LittleEndian(body[10..], (ushort)info);
        _userInfo.AsSpan(0, info).CopyTo(body[12..]);
        _transport!.Send(_server, _oob.AsSpan(0, NetOobWriter.HeaderSize + 12 + info));
    }

    private void SendBegin(int nowMs)
    {
        _lastRequestMs = nowMs;
        _send[0] = (byte)NetKind.Begin;
        BinaryPrimitives.WriteInt32LittleEndian(_send.AsSpan(1), GamestateId);
        _channel.Transmit(_send.AsSpan(0, 5), nowMs);
    }

    private void Close(NetDisconnectReason reason, bool pushEvent)
    {
        State = NetClientState.Disconnected;
        DisconnectReason = reason;
        _channel.Reset();
        if (pushEvent)
            _events.Push(NetEventType.Disconnected, Slot, reason, 0, default);
    }
}
