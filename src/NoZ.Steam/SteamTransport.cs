//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Steam;

public delegate NetDisconnectReason SteamAdmission(ulong steamId, bool alreadyIn);

// INetTransport over Steam's peer-to-peer connections (ISteamNetworkingSockets), through Valve's
// relay. A host's transport listens (Listen) and accepts whoever asks while it has room; a
// joining player's connects to one SteamID (Connect). Addresses are NetAddress.Steam(SteamID):
// a small table maps each to its connection handle. Every message is unreliable, no Nagle, no
// delay: our NetChannel on top keeps its own order, acks and resends, as on UDP.
//
// Steam tells us of each connection's changes through a callback (SteamApi.RunCallbacks calls
// OnStatusChanged); a peer that closed or broke is reported once through TryGetLost, so the
// server frees its slot and the client knows the host left at once, not after 10 s of silence.
// We close a peer with 1000 + our NetDisconnectReason as Steam's end reason, so the other side
// learns why even when our three goodbye packets are lost.
//
// Who may join is the game's to say (Admit): asked for each request with the SteamID Valve has
// proved, before anything is accepted. Without one everybody may, while there is room.
//
// Nothing here allocates but the log lines of a connection's changes (rare, not per frame).
public sealed class SteamTransport : INetTransport, IDisposable
{
    public const int MaxPeers = 16;
    private const int MaxLost = 16;

    public enum PeerState : byte
    {
        Free,
        Connecting,     // asked (ours) or accepted (theirs), not through yet
        Connected,
    }

    public struct Peer
    {
        public PeerState State;
        public uint Conn;
        public ulong SteamId;
        public bool Inbound;            // they asked us (a host's player)
        public bool Relayed;            // Steam's flag when it connected
        public bool EverConnected;
        public int MtuDataSize;         // the largest message Steam sends whole on it (0 unknown)
        public int MessagesSent;
        public int MessagesOverMtu;     // sent larger than MtuDataSize: Steam split them
        public int LargestMessage;
        public long ConnectedAtTicks;   // Environment.TickCount64 when it connected
    }

    private readonly ISteamSockets _api;
    private readonly ulong _localId;
    private readonly uint _listen;
    private readonly uint _poll;
    private readonly int _capacity;
    private readonly Peer[] _peers = new Peer[MaxPeers];
    private readonly NetAddress[] _lostPeer = new NetAddress[MaxLost];
    private readonly NetDisconnectReason[] _lostReason = new NetDisconnectReason[MaxLost];
    private int _lostHead;
    private int _lostCount;
    private bool _disposed;
    private SteamConnStatus _lastEnd;

    // None lets the player in, any other reason refuses them and is what they are told. alreadyIn:
    // their old connection still holds a place (a rejoin after a crash).
    public SteamAdmission? Admit { get; set; }

    public bool IsListening => _listen != 0;
    public ulong LocalSteamId => _localId;
    public int Requests { get; private set; }           // peers that asked to join (listening)
    public int Accepted { get; private set; }
    public int Refused { get; private set; }            // Admit said no, full, or Steam refused to accept
    public int Ended { get; private set; }              // connections Steam said closed or broke
    public int SendFailures { get; private set; }       // SendUnreliable not OK (connecting, closed, too much queued)
    public int LastSendResult { get; private set; } = SteamCodes.ResultOk;
    public int ReceivedTooLarge { get; private set; }   // messages over our receive buffer, dropped
    public int LostDropped { get; private set; }        // lost peers past MaxLost unread (never in play)
    public ref readonly SteamConnStatus LastEnd => ref _lastEnd;   // the last connection that ended (Ended > 0)
    public ReadOnlySpan<Peer> Peers => _peers;
    public ISteamSockets Api => _api;

    private SteamTransport(ISteamSockets api, ulong localId, uint listen, uint poll, int capacity)
    {
        _api = api;
        _localId = localId;
        _listen = listen;
        _poll = poll;
        _capacity = Math.Clamp(capacity, 1, MaxPeers);
    }

    // A host's: open to whoever asks, up to capacity players at once. Null when Steam refused
    // the listen socket or the poll group.
    public static SteamTransport? Listen(ISteamSockets api, ulong localId, int capacity, int virtualPort = 0)
    {
        var poll = api.CreatePollGroup();
        if (poll == 0)
        {
            Log.Error("Steam: no poll group, can't listen");
            return null;
        }
        var listen = api.CreateListenSocketP2P(virtualPort);
        if (listen == 0)
        {
            api.DestroyPollGroup(poll);
            Log.Error("Steam: CreateListenSocketP2P failed, can't listen");
            return null;
        }
        Log.Info($"Steam: listening for players (P2P, virtual port {virtualPort}, room for {capacity})");
        return new SteamTransport(api, localId, listen, poll, capacity);
    }

    // A joining player's: one connection, to the host's SteamID. Null when Steam refused it.
    public static SteamTransport? Connect(ISteamSockets api, ulong localId, ulong hostSteamId, int virtualPort = 0)
    {
        var poll = api.CreatePollGroup();
        if (poll == 0)
        {
            Log.Error("Steam: no poll group, can't connect");
            return null;
        }
        var conn = api.ConnectP2P(hostSteamId, virtualPort);
        if (conn == 0)
        {
            api.DestroyPollGroup(poll);
            Log.Error($"Steam: ConnectP2P to {hostSteamId} failed");
            return null;
        }
        api.SetConnectionPollGroup(conn, poll);
        var t = new SteamTransport(api, localId, 0, poll, 1);
        t._peers[0] = new Peer { State = PeerState.Connecting, Conn = conn, SteamId = hostSteamId };
        Log.Info($"Steam: connecting to {hostSteamId} through the relay (Steam finds the route first: up to 20 s)");
        return t;
    }

    public NetAddress LocalAddress => NetAddress.Steam(_localId);

    public bool Send(in NetAddress to, ReadOnlySpan<byte> data)
    {
        if (_disposed || to.Kind != NetAddressKind.Steam || data.Length > NetConstants.MaxPacketSize) return false;
        var i = FindSteamId(to.SteamId);
        if (i < 0) return false;
        ref var p = ref _peers[i];
        p.MessagesSent++;
        if (data.Length > p.LargestMessage) p.LargestMessage = data.Length;
        if (p.MtuDataSize > 0 && data.Length > p.MtuDataSize) p.MessagesOverMtu++;
        var result = _api.SendUnreliable(p.Conn, data);
        if (result == SteamCodes.ResultOk) return true;
        SendFailures++;
        LastSendResult = result;
        return false;
    }

    public bool TryReceive(out NetAddress from, Span<byte> buffer, out int length)
    {
        from = default;
        length = 0;
        if (_disposed) return false;
        var got = _api.Receive(_poll, out var conn, buffer, out var received);
        if (got == 0) return false;
        if (got < 0)
        {
            ReceivedTooLarge++;
            return true;
        }
        var i = FindConn(conn);
        if (i < 0) return true;         // closed since it arrived
        from = NetAddress.Steam(_peers[i].SteamId);
        length = received;
        return true;
    }

    public bool TryGetLost(out NetAddress peer, out NetDisconnectReason reason)
    {
        if (_lostCount == 0)
        {
            peer = default;
            reason = NetDisconnectReason.None;
            return false;
        }
        peer = _lostPeer[_lostHead];
        reason = _lostReason[_lostHead];
        _lostHead = (_lostHead + 1) % MaxLost;
        _lostCount--;
        return true;
    }

    // Those who asked us. Our own connection to a host is the client's to end.
    public bool TryGetPeer(int index, out NetAddress peer)
    {
        peer = default;
        if (_disposed || (uint)index >= (uint)_peers.Length) return false;
        ref readonly var p = ref _peers[index];
        if (p.State != PeerState.Free && p.Inbound) peer = NetAddress.Steam(p.SteamId);
        return true;
    }

    public void ClosePeer(in NetAddress peer, NetDisconnectReason reason)
    {
        if (_disposed || peer.Kind != NetAddressKind.Steam) return;
        var i = FindSteamId(peer.SteamId);
        if (i < 0) return;
        Log.Info($"Steam: closing {_peers[i].SteamId} ({reason})");
        Close(i, reason);
    }

    // Steam's callback for a connection: true when it was ours (a request to our listen socket,
    // or a connection in the table).
    public bool OnStatusChanged(in SteamConnStatus s)
    {
        if (_disposed) return false;
        var i = FindConn(s.Conn);
        switch (s.State)
        {
            case SteamConnState.Connecting:
                if (i >= 0) return true;
                if (_listen == 0 || s.ListenSocket != _listen) return false;
                OnRequest(s);
                return true;

            case SteamConnState.FindingRoute:
                return i >= 0;

            case SteamConnState.Connected:
            {
                if (i < 0) return false;
                ref var p = ref _peers[i];
                p.State = PeerState.Connected;
                p.EverConnected = true;
                p.Relayed = (s.Flags & SteamCodes.FlagRelayed) != 0;
                p.MtuDataSize = _api.GetMtuDataSize(p.Conn);
                p.ConnectedAtTicks = Environment.TickCount64;
                Log.Info($"Steam: connected to {p.SteamId}, {(p.Relayed ? "through Valve's relay" : "NOT relayed (direct)")}, " +
                    $"largest whole message {(p.MtuDataSize > 0 ? p.MtuDataSize + " bytes" : "unknown")} (ours: up to {NetConstants.MaxPacketSize})");
                return true;
            }

            case SteamConnState.ClosedByPeer:
            case SteamConnState.ProblemDetectedLocally:
            {
                if (i < 0) return false;
                ref var p = ref _peers[i];
                var reason = ReasonFor(s, p.EverConnected);
                _lastEnd = s;
                Ended++;
                Log.Info($"Steam: {p.SteamId} ended: {(s.State == SteamConnState.ClosedByPeer ? "closed by the other side" : "problem detected here")}, " +
                    $"Steam's reason {s.EndReason} ({EndDebugText(s)}), ours {reason}" +
                    (p.EverConnected ? $", after {(Environment.TickCount64 - p.ConnectedAtTicks) / 1000} s, {p.MessagesSent} messages sent, {p.MessagesOverMtu} split" : ", never connected"));
                PushLost(NetAddress.Steam(p.SteamId), reason);
                _api.CloseConnection(p.Conn, 0, false);     // Steam's resources; the reason is already theirs
                p = default;
                return true;
            }
        }
        return i >= 0;
    }

    // What the peer's end means to our connection layer.
    public static NetDisconnectReason ReasonFor(in SteamConnStatus s, bool everConnected)
    {
        if (s.State == SteamConnState.ClosedByPeer)
        {
            var ours = s.EndReason - SteamCodes.EndAppMin;
            if (s.EndReason >= SteamCodes.EndAppMin && s.EndReason <= SteamCodes.EndAppMax
                && ours > (int)NetDisconnectReason.None && ours <= (int)NetConstants.LastReason)
                return (NetDisconnectReason)ours;
            return NetDisconnectReason.PeerClosed;
        }
        if (!everConnected) return NetDisconnectReason.ConnectFailed;
        if (s.EndReason is SteamCodes.EndRemoteTimeout or SteamCodes.EndMiscTimeout) return NetDisconnectReason.Timeout;
        return NetDisconnectReason.ConnectionProblem;
    }

    public static unsafe string EndDebugText(in SteamConnStatus s)
    {
        fixed (byte* p = s.EndDebug)
        {
            var n = 0;
            while (n < 128 && p[n] != 0) n++;
            return n == 0 ? "no details" : System.Text.Encoding.UTF8.GetString(p, n);
        }
    }

    public int ConnectedCount
    {
        get
        {
            var n = 0;
            foreach (ref readonly var p in _peers.AsSpan())
                if (p.State != PeerState.Free) n++;
            return n;
        }
    }

    // Closing order: every connection first, each with our reason and lingering so what is queued
    // still leaves; then the listen socket (closing it first would cut every player off without
    // a word); then the poll group.
    public void Dispose()
    {
        if (_disposed) return;
        var reason = IsListening ? NetDisconnectReason.ServerDisconnect : NetDisconnectReason.ClientDisconnect;
        for (var i = 0; i < _peers.Length; i++)
            if (_peers[i].State != PeerState.Free)
                Close(i, reason);
        if (_listen != 0)
        {
            _api.CloseListenSocket(_listen);
            Log.Info("Steam: stopped listening");
        }
        _api.DestroyPollGroup(_poll);
        _disposed = true;
        SteamApi.Unregister(this);
    }

    private void OnRequest(in SteamConnStatus s)
    {
        Requests++;
        Log.Info($"Steam: {s.RemoteSteamId} asks to join");

        // One account holds one place: a second connection from it replaces the first (a rejoin
        // after a crash), whose slot frees now.
        var old = FindSteamId(s.RemoteSteamId);
        var refusal = Admit?.Invoke(s.RemoteSteamId, old >= 0) ?? NetDisconnectReason.None;
        if (refusal != NetDisconnectReason.None)
        {
            Refused++;
            Log.Info($"Steam: refused {s.RemoteSteamId}: {refusal}");
            _api.CloseConnection(s.Conn, SteamCodes.EndAppMin + (int)refusal, false);
            return;
        }
        if (old >= 0)
        {
            Log.Info($"Steam: {s.RemoteSteamId} was connected already: the old connection closes");
            PushLost(NetAddress.Steam(s.RemoteSteamId), NetDisconnectReason.ClientDisconnect);
            Close(old, NetDisconnectReason.ClientDisconnect);
        }

        var slot = FindFree();
        if (slot < 0 || ConnectedCount >= _capacity)
        {
            Refused++;
            Log.Info($"Steam: refused {s.RemoteSteamId}: full ({_capacity})");
            _api.CloseConnection(s.Conn, SteamCodes.EndAppMin + (int)NetDisconnectReason.ServerFull, false);
            return;
        }

        var result = _api.AcceptConnection(s.Conn);
        if (result != SteamCodes.ResultOk)
        {
            Refused++;
            Log.Warning($"Steam: AcceptConnection for {s.RemoteSteamId} failed (EResult {result})");
            _api.CloseConnection(s.Conn, 0, false);
            return;
        }
        _api.SetConnectionPollGroup(s.Conn, _poll);
        _peers[slot] = new Peer { State = PeerState.Connecting, Conn = s.Conn, SteamId = s.RemoteSteamId, Inbound = true };
        Accepted++;
        Log.Info($"Steam: accepted {s.RemoteSteamId}");
    }

    private void Close(int i, NetDisconnectReason reason)
    {
        _api.CloseConnection(_peers[i].Conn, SteamCodes.EndAppMin + (int)reason, true);
        _peers[i] = default;
    }

    private void PushLost(in NetAddress peer, NetDisconnectReason reason)
    {
        if (_lostCount == MaxLost)
        {
            LostDropped++;
            return;
        }
        var at = (_lostHead + _lostCount) % MaxLost;
        _lostPeer[at] = peer;
        _lostReason[at] = reason;
        _lostCount++;
    }

    private int FindConn(uint conn)
    {
        if (conn == 0) return -1;
        for (var i = 0; i < _peers.Length; i++)
            if (_peers[i].State != PeerState.Free && _peers[i].Conn == conn) return i;
        return -1;
    }

    private int FindSteamId(ulong id)
    {
        for (var i = 0; i < _peers.Length; i++)
            if (_peers[i].State != PeerState.Free && _peers[i].SteamId == id) return i;
        return -1;
    }

    private int FindFree()
    {
        for (var i = 0; i < _peers.Length; i++)
            if (_peers[i].State == PeerState.Free) return i;
        return -1;
    }
}
