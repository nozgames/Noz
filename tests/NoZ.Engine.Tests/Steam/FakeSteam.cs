//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform.Steam;

namespace NoZ.Network.Tests;

// Steam's peer-to-peer sockets without Steam: endpoints (one a SteamID) whose connections behave
// as Valve's do for what SteamTransport relies on. A connection asked for shows up as Connecting
// on the listener's side, accepting connects both, a message sent while not yet connected is lost
// (unreliable, no delay), closing tells the other side ClosedByPeer with the reason given, closing
// a listen socket drops every connection still on it without a reason, and a vanished endpoint is
// a ProblemDetectedLocally (timeout) on the other side. Status changes queue until Dispatch, like
// Steam's callbacks until SteamApi.RunCallbacks. Nothing allocates after setup but Calls.
public sealed class FakeSteamNetwork
{
    public readonly List<FakeSteam> Endpoints = new();
    public bool LoseAll;                    // every message sent is lost (our goodbyes too)
    private uint _nextHandle = 100;

    public FakeSteam Add(ulong steamId)
    {
        var e = new FakeSteam(this, steamId);
        Endpoints.Add(e);
        return e;
    }

    internal uint NextHandle() => _nextHandle++;

    internal FakeSteam? Find(ulong steamId)
    {
        foreach (var e in Endpoints)
            if (e.SteamId == steamId && !e.Gone) return e;
        return null;
    }

    // Each endpoint's queued status changes to its transport, in order.
    public void Dispatch()
    {
        foreach (var e in Endpoints)
            e.Dispatch();
    }
}

public sealed class FakeSteam : ISteamSockets
{
    public const ulong IdA = 76561197960265729;
    public const ulong IdB = 76561197960265730;
    public const ulong IdC = 76561197960265731;

    private sealed class Conn
    {
        public uint Handle;
        public FakeSteam Owner = null!;
        public Conn? Peer;
        public SteamConnState State;
        public uint ListenSocket;
        public uint PollGroup;
        public bool Closed;
    }

    private const int InboxSize = 256;

    private readonly FakeSteamNetwork _network;
    private readonly Dictionary<uint, Conn> _conns = new();
    private readonly Queue<SteamConnStatus> _pending = new();
    private readonly byte[][] _inboxData = new byte[InboxSize][];
    private readonly int[] _inboxLength = new int[InboxSize];
    private readonly uint[] _inboxConn = new uint[InboxSize];
    private readonly uint[] _inboxGroup = new uint[InboxSize];
    private int _inboxHead = 0;
    private int _inboxCount;
    private uint _listen;
    private uint _pollGroup;

    public readonly ulong SteamId;
    public SteamTransport? Transport;
    public readonly List<string> Calls = new();
    public bool Record = true;
    public bool Gone { get; private set; }
    public int MtuDataSize = 1200;
    public int Dropped;                     // messages lost: not connected yet, or LoseAll

    internal FakeSteam(FakeSteamNetwork network, ulong steamId)
    {
        _network = network;
        SteamId = steamId;
        for (var i = 0; i < InboxSize; i++)
            _inboxData[i] = new byte[NetConstants.MaxReceiveSize + 64];
    }

    public int OpenConnections
    {
        get
        {
            var n = 0;
            foreach (var c in _conns.Values)
                if (!c.Closed) n++;
            return n;
        }
    }

    public uint CreateListenSocketP2P(int virtualPort)
    {
        _listen = _network.NextHandle();
        Note("listen");
        return _listen;
    }

    public uint ConnectP2P(ulong steamId, int virtualPort)
    {
        var ours = new Conn { Handle = _network.NextHandle(), Owner = this, State = SteamConnState.Connecting };
        _conns[ours.Handle] = ours;
        Note($"connect {steamId}");
        var host = _network.Find(steamId);
        if (host != null && host._listen != 0)
        {
            var theirs = new Conn { Handle = _network.NextHandle(), Owner = host, State = SteamConnState.Connecting, ListenSocket = host._listen, Peer = ours };
            ours.Peer = theirs;
            host._conns[theirs.Handle] = theirs;
            host.Post(theirs, SteamConnState.Connecting, SteamConnState.None, 0);
        }
        // No host, or not listening: Steam keeps trying (the client's own timeout ends it).
        return ours.Handle;
    }

    public int AcceptConnection(uint conn)
    {
        Note($"accept {conn}");
        if (!_conns.TryGetValue(conn, out var c) || c.Closed || c.Peer == null) return 8;     // k_EResultInvalidParam
        c.State = SteamConnState.Connected;
        c.Peer.State = SteamConnState.Connected;
        Post(c, SteamConnState.Connected, SteamConnState.Connecting, 0);
        c.Peer.Owner.Post(c.Peer, SteamConnState.Connected, SteamConnState.Connecting, 0);
        return SteamCodes.ResultOk;
    }

    public bool CloseConnection(uint conn, int reason, bool linger)
    {
        Note($"close {conn} {reason}{(linger ? " linger" : "")}");
        if (!_conns.TryGetValue(conn, out var c) || c.Closed) return false;
        c.Closed = true;
        var peer = c.Peer;
        if (peer != null && !peer.Closed && peer.State is SteamConnState.Connecting or SteamConnState.Connected)
        {
            var old = peer.State;
            peer.State = SteamConnState.ClosedByPeer;
            peer.Owner.Post(peer, SteamConnState.ClosedByPeer, old, reason);
        }
        return true;
    }

    public bool CloseListenSocket(uint socket)
    {
        Note($"closelisten {socket}");
        if (socket != _listen) return false;
        // Every connection still on it ends without our reason.
        foreach (var c in _conns.Values)
        {
            if (c.Closed || c.ListenSocket != socket) continue;
            c.Closed = true;
            if (c.Peer is { Closed: false } peer && peer.State is SteamConnState.Connecting or SteamConnState.Connected)
            {
                var old = peer.State;
                peer.State = SteamConnState.ClosedByPeer;
                peer.Owner.Post(peer, SteamConnState.ClosedByPeer, old, 0);
            }
        }
        _listen = 0;
        return true;
    }

    public uint CreatePollGroup()
    {
        _pollGroup = _network.NextHandle();
        Note("pollgroup");
        return _pollGroup;
    }

    public bool DestroyPollGroup(uint group)
    {
        Note($"destroypollgroup {group}");
        return group == _pollGroup;
    }

    public bool SetConnectionPollGroup(uint conn, uint group)
    {
        if (!_conns.TryGetValue(conn, out var c)) return false;
        c.PollGroup = group;
        return true;
    }

    public int SendUnreliable(uint conn, ReadOnlySpan<byte> data)
    {
        if (!_conns.TryGetValue(conn, out var c) || c.Closed) return 3;            // k_EResultNoConnection
        if (c.State != SteamConnState.Connected || c.Peer == null || c.Peer.Closed || _network.LoseAll)
        {
            Dropped++;
            return SteamCodes.ResultOk;     // unreliable, no delay: Steam takes it and drops it
        }
        c.Peer.Owner.Deliver(c.Peer, data);
        return SteamCodes.ResultOk;
    }

    public int Receive(uint group, out uint conn, Span<byte> buffer, out int length)
    {
        for (var n = 0; n < _inboxCount; n++)
        {
            var at = (_inboxHead + n) % InboxSize;
            if (_inboxGroup[at] != group) continue;
            // In order: this one is the oldest of its group; take it out (moving the head when first).
            conn = _inboxConn[at];
            length = _inboxLength[at];
            var fits = length <= buffer.Length;
            if (fits) _inboxData[at].AsSpan(0, length).CopyTo(buffer);
            RemoveInbox(n);
            return fits ? 1 : -1;
        }
        conn = 0;
        length = 0;
        return 0;
    }

    public bool GetQuality(uint conn, out SteamConnQuality quality)
    {
        quality = default;
        if (!_conns.TryGetValue(conn, out var c) || c.Closed) return false;
        quality.State = c.State;
        quality.PingMs = 42;
        quality.QualityLocal = quality.QualityRemote = 1f;
        quality.Relayed = true;
        return true;
    }

    public int GetMtuDataSize(uint conn) => MtuDataSize;

    // This endpoint's process is gone: the other side of each connection sees a timeout.
    public void Vanish()
    {
        Gone = true;
        foreach (var c in _conns.Values)
        {
            if (c.Closed) continue;
            c.Closed = true;
            if (c.Peer is { Closed: false } peer && peer.State is SteamConnState.Connecting or SteamConnState.Connected)
            {
                var old = peer.State;
                peer.State = SteamConnState.ProblemDetectedLocally;
                peer.Owner.Post(peer, SteamConnState.ProblemDetectedLocally, old, SteamCodes.EndRemoteTimeout);
            }
        }
    }

    // A message bigger than any receive buffer, for the drop path.
    public void DeliverOversize(uint conn, int size)
    {
        var at = (_inboxHead + _inboxCount++) % InboxSize;
        _inboxConn[at] = conn;
        _inboxGroup[at] = _conns[conn].PollGroup;
        _inboxLength[at] = size;
    }

    public uint ConnOf(ulong peerSteamId)
    {
        foreach (var c in _conns.Values)
            if (!c.Closed && c.Peer?.Owner.SteamId == peerSteamId) return c.Handle;
        return 0;
    }

    internal void Dispatch()
    {
        while (_pending.TryDequeue(out var s))
        {
            var handled = Transport != null && Transport.OnStatusChanged(s);
            // As SteamApi.Dispatch: a connection nobody owns that ended is closed.
            if (!handled && s.State is SteamConnState.ClosedByPeer or SteamConnState.ProblemDetectedLocally)
                CloseConnection(s.Conn, 0, false);
        }
    }

    private void Deliver(Conn to, ReadOnlySpan<byte> data)
    {
        if (_inboxCount == InboxSize) { Dropped++; return; }
        var at = (_inboxHead + _inboxCount++) % InboxSize;
        data.CopyTo(_inboxData[at]);
        _inboxLength[at] = data.Length;
        _inboxConn[at] = to.Handle;
        _inboxGroup[at] = to.PollGroup;
    }

    private void RemoveInbox(int n)
    {
        // Shift the later entries down by one (rare: only when groups interleave).
        for (var k = n; k < _inboxCount - 1; k++)
        {
            var a = (_inboxHead + k) % InboxSize;
            var b = (_inboxHead + k + 1) % InboxSize;
            (_inboxData[a], _inboxData[b]) = (_inboxData[b], _inboxData[a]);
            _inboxLength[a] = _inboxLength[b];
            _inboxConn[a] = _inboxConn[b];
            _inboxGroup[a] = _inboxGroup[b];
        }
        _inboxCount--;
    }

    private unsafe void Post(Conn c, SteamConnState state, SteamConnState old, int reason)
    {
        var s = new SteamConnStatus
        {
            Conn = c.Handle,
            ListenSocket = c.ListenSocket,
            RemoteSteamId = c.Peer?.Owner.SteamId ?? 0,
            State = state,
            OldState = old,
            EndReason = reason,
            Flags = SteamCodes.FlagRelayed,
        };
        if (state == SteamConnState.ProblemDetectedLocally)
        {
            var words = "Timed out"u8;
            for (var i = 0; i < words.Length; i++) s.EndDebug[i] = words[i];
        }
        _pending.Enqueue(s);
    }

    private void Note(string call)
    {
        if (Record) Calls.Add(call);
    }
}
