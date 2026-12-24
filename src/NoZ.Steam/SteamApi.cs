//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Text;

namespace NoZ.Platform.Steam;

public struct SteamStartOptions
{
    public uint AppId;                  // the game's: an invite to another game is none of ours
    public string? LibraryPath;         // null: Valve's library beside the program, then the system's search
    public bool AlwaysRelay;            // ICE off: never a direct route, no IP address shared with a peer
    public int SendRateBytesPerSec;     // SendRateMin = SendRateMax (0: Steam's default, 256 KB/s)
    public int ConnectTimeoutMs;        // TimeoutInitial: how long a connection may take to connect (0: Steam's 10 s)
}

// Why Steam is off. Every one is one log line at start and nothing else: the game runs as without it.
public enum SteamOffKind
{
    NotStarted,
    NoAppId,            // the game has none: there is nothing to start
    Switch,             // --steam off, or an agent's run (the game decides: SteamSwitch)
    NoLibrary,          // Valve's library isn't there
    Incompatible,       // the library lacks a function or interface this binding calls
    NoSteamClient,      // Steam isn't running (InitFlat: k_ESteamAPIInitResult_NoSteamClient)
    VersionMismatch,    // the Steam client is older than the library
    InitFailed,         // anything else InitFlat refuses: no app id, not owned, another user's Steam
    NotSignedIn,        // Steam runs offline: no relay, no peer
    ShutDown,
}

public enum SteamRelayAvail
{
    CannotTry = -102,
    Failed = -101,
    Previously = -100,
    Retrying = -10,
    Unknown = 0,
    NeverTried = 1,
    Waiting = 2,
    Attempting = 3,
    Current = 100,
}

// Valve's steam_api: started once before the window (the overlay hooks the graphics device it
// makes), its callbacks fetched once a frame by manual dispatch (no callback from another thread,
// no delegate), stopped once at quit. Steam is optional: whatever fails leaves IsOn false with
// one log line and its reason, and the game runs as it does without Steam.
public static unsafe class SteamApi
{
    public const int CallbackConnectionStatusChanged = 1221;   // SteamNetConnectionStatusChangedCallback_t (k_iSteamNetworkingSocketsCallbacks + 1)
    public const int CallbackRelayNetworkStatus = 1281;        // SteamRelayNetworkStatus_t (k_iSteamNetworkingUtilsCallbacks + 1)

    // ESteamNetworkingConfigValue and its scope/type (steamnetworkingtypes.h)
    private const int ConfigSendRateMin = 10;
    private const int ConfigSendRateMax = 11;
    private const int ConfigTimeoutInitial = 24;
    private const int ConfigMtuDataSize = 33;
    private const int ConfigIceEnable = 104;                    // k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable
    private const int IceDisable = 0;                           // k_nSteamNetworkingConfig_P2P_Transport_ICE_Enable_Disable
    private const int ScopeConnection = 4;

    private static int _pipe;
    private static nint _sockets;
    private static nint _utils;
    private static SteamSocial? _social;
    private static readonly SteamTransport?[] _transports = new SteamTransport?[2];
    private static SteamLayout _layout = SteamLayout.Current;

    public static bool IsOn { get; private set; }
    public static SteamOffKind OffKind { get; private set; } = SteamOffKind.NotStarted;
    public static string OffReason { get; private set; } = "not started";
    public static ulong SteamId { get; private set; }
    public static string PersonaName { get; private set; } = "";
    public static string LibraryPath { get; private set; } = "";
    public static SteamStartOptions Options { get; private set; }
    public static ISteamSockets? Sockets { get; private set; }
    public static ISteamSocial? Social { get; private set; }    // friends, lobbies, invites; null while Steam is off
    public static bool IsStandIn { get; private set; }          // a test's or an agent's, not Valve's (StandIn)

    // The relay network (SteamRelayNetworkStatus_t), as Steam last reported it.
    public static SteamRelayAvail RelayAvail { get; private set; } = SteamRelayAvail.Unknown;
    public static SteamRelayAvail RelayAvailAnyRelay { get; private set; }
    public static SteamRelayAvail RelayAvailNetworkConfig { get; private set; }
    public static bool RelayPingInProgress { get; private set; }
    public static string RelayDebug { get; private set; } = "";
    public static bool RelayReady => RelayAvail == SteamRelayAvail.Current;
    public static long RelayReadyMs { get; private set; } = -1;    // ms from start to ready (-1: not yet)

    // Rises each time a callback logged a line (a connection's change, the relay's): the frame
    // that did it allocated its text.
    public static int Notable { get; private set; }

    private static long _startTicks;

    public static IEnumerable<SteamTransport> Transports
    {
        get
        {
            foreach (var t in _transports)
                if (t != null) yield return t;
        }
    }

    // Steam stays off, for this reason (the game's switch: --steam off, an agent's run).
    public static void StayOff(SteamOffKind kind, string reason)
    {
        IsOn = false;
        OffKind = kind;
        OffReason = reason;
        Log.Info($"Steam: off ({reason})");
    }

    public static bool Start(in SteamStartOptions options)
    {
        if (IsOn) return true;
        Options = options;
        _layout = SteamLayout.Current;
        LibraryPath = options.LibraryPath ?? DefaultLibraryPath();

        if (!File.Exists(LibraryPath))
            return Fail(SteamOffKind.NoLibrary, $"no Steam library: {LibraryPath} is missing");
        if (IsGitLfsPointer(LibraryPath))
            return Fail(SteamOffKind.NoLibrary, $"no Steam library: {LibraryPath} is a Git LFS pointer, not the library (git lfs install && git lfs pull, then build again)");
        if (!SteamNative.Load(LibraryPath, out var loadError))
            return Fail(SteamOffKind.Incompatible, loadError);

        var error = stackalloc byte[1024];
        error[0] = 0;
        var result = SteamNative.InitFlat(error);
        if (result != 0)
            return Fail(InitResultKind(result), InitResultText(result, Utf8(error, 1024)));

        // Callbacks by manual dispatch, from this thread, each frame (RunCallbacks).
        SteamNative.ManualDispatchInit();
        _pipe = SteamNative.GetHSteamPipe();
        _sockets = SteamNative.SteamNetworkingSockets();
        _utils = SteamNative.SteamNetworkingUtils();
        var user = SteamNative.SteamUser();
        var friends = SteamNative.SteamFriends();
        var matchmaking = SteamNative.SteamMatchmaking();
        var utils = SteamNative.SteamUtils();
        var apps = SteamNative.SteamApps();
        if (_sockets == 0 || _utils == 0 || user == 0 || friends == 0 || matchmaking == 0 || utils == 0 || apps == 0)
        {
            SteamNative.Shutdown();
            return Fail(SteamOffKind.Incompatible, "Steam gave no networking, user, friends or lobby interface (a Steam client too old or too new for SDK 1.65)");
        }
        if (SteamNative.UserLoggedOn(user) == 0)
        {
            SteamNative.Shutdown();
            return Fail(SteamOffKind.NotSignedIn, "Steam runs offline (not signed in to Steam's servers): no relay");
        }

        SteamId = SteamNative.UserGetSteamId(user);
        PersonaName = Utf8(SteamNative.FriendsGetPersonaName(friends), 256);
        Sockets = new NativeSteamSockets(_sockets, _utils, _layout);
        _social = new SteamSocial(_pipe, options.AppId, matchmaking, friends, utils, apps, _layout);
        Social = _social;

        // Before any connection: always through the relay, both send rates, the connect time.
        if (options.AlwaysRelay)
            SteamNative.SetGlobalConfigValueInt32(_utils, ConfigIceEnable, IceDisable);
        if (options.SendRateBytesPerSec > 0)
        {
            SteamNative.SetGlobalConfigValueInt32(_utils, ConfigSendRateMin, options.SendRateBytesPerSec);
            SteamNative.SetGlobalConfigValueInt32(_utils, ConfigSendRateMax, options.SendRateBytesPerSec);
        }
        if (options.ConnectTimeoutMs > 0)
            SteamNative.SetGlobalConfigValueInt32(_utils, ConfigTimeoutInitial, options.ConnectTimeoutMs);
        SteamNative.InitRelayNetworkAccess(_utils);

        IsOn = true;
        OffKind = SteamOffKind.NotStarted;
        OffReason = "";
        _startTicks = Environment.TickCount64;
        Log.Info($"Steam: on, signed in as \"{PersonaName}\", Steam number {SteamId} ({LibraryPath}; " +
            $"{(options.AlwaysRelay ? "always through the relay" : "direct when Steam finds a route")}, " +
            $"send rate {(options.SendRateBytesPerSec > 0 ? options.SendRateBytesPerSec / 1024 + " KB/s" : "Steam's")}, connect within {options.ConnectTimeoutMs / 1000} s)");

        var status = stackalloc byte[_layout.RelayStatusSize];
        SteamNative.GetRelayNetworkStatus(_utils, status);
        ReadRelayStatus(status);
        Log.Info($"Steam: relay network: {RelayText()} (ready takes a few seconds; its ping measurement about ten)");
        return true;
    }

    // Steam played by something else: a test's fake, or an agent's made-up friends. Valve's library
    // is never loaded, nothing leaves the machine. With no sockets nobody can connect through it.
    // Not while Steam is on.
    // appId: what the stand-in's friends say they play when they play this game.
    public static void StandIn(ISteamSocial social, ISteamSockets? sockets, ulong steamId, string name, uint appId = 0)
    {
        if (IsOn && !IsStandIn) throw new InvalidOperationException("Steam is on: no stand-in for it");
        IsStandIn = true;
        Options = new SteamStartOptions { AppId = appId };
        IsOn = true;
        OffKind = SteamOffKind.NotStarted;
        OffReason = "";
        SteamId = steamId;
        PersonaName = name;
        Social = social;
        Sockets = sockets;
        Log.Info($"Steam: a stand-in, not Steam itself: \"{name}\", Steam number {steamId}");
    }

    public static void EndStandIn(string reason = "the stand-in ended")
    {
        if (!IsStandIn) return;
        foreach (var t in _transports)
            t?.Dispose();
        IsStandIn = false;
        IsOn = false;
        Social = null;
        Sockets = null;
        SteamId = 0;
        PersonaName = "";
        OffKind = SteamOffKind.Switch;
        OffReason = reason;
    }

    // Once a frame, before the server runs: Steam's periodic work, then its callbacks.
    public static void RunCallbacks()
    {
        if (!IsOn || IsStandIn) return;
        SteamNative.ManualDispatchRunFrame(_pipe);
        var msg = stackalloc byte[32];      // CallbackMsg_t: 24 bytes packed to 8, 20 to 4
        while (SteamNative.ManualDispatchGetNextCallback(_pipe, msg) != 0)
        {
            var id = *(int*)(msg + _layout.CallbackMsgCallback);
            var param = *(byte**)(msg + _layout.CallbackMsgParam);
            var size = *(int*)(msg + _layout.CallbackMsgParamSize);
            if (id == CallbackConnectionStatusChanged && size >= _layout.StatusChangedSize)
                Dispatch(ReadStatus(param, _layout));
            else if (id == CallbackRelayNetworkStatus && size >= _layout.RelayStatusSize)
                OnRelayStatus(param);
            else
                _social!.OnCallback(id, param, size);
            SteamNative.ManualDispatchFreeLastCallback(_pipe);
        }
    }

    // Steam's connection change to the transport it belongs to; one nobody owns is closed.
    public static void Dispatch(in SteamConnStatus s)
    {
        var handled = false;
        foreach (var t in _transports)
            if (t != null && t.OnStatusChanged(s)) { handled = true; break; }
        if (handled)
        {
            if (s.State != SteamConnState.FindingRoute) Notable++;
            return;
        }
        if (s.State is SteamConnState.ClosedByPeer or SteamConnState.ProblemDetectedLocally && Sockets != null)
            Sockets.CloseConnection(s.Conn, 0, false);
        else if (s.State == SteamConnState.Connecting && s.ListenSocket != 0 && Sockets != null)
            Sockets.CloseConnection(s.Conn, SteamCodes.EndAppMin + (int)NetDisconnectReason.ServerFull, false);   // a listen socket already gone
    }

    // A host's transport, listening; null when Steam is off or refused.
    public static SteamTransport? Listen(int capacity, int virtualPort = 0)
    {
        if (!IsOn || Sockets == null) return null;
        var t = SteamTransport.Listen(Sockets, SteamId, capacity, virtualPort);
        if (t != null) Register(t);
        return t;
    }

    // A joining player's transport, connecting to the host; null when Steam is off or refused.
    public static SteamTransport? Connect(ulong hostSteamId, int virtualPort = 0)
    {
        if (!IsOn || Sockets == null) return null;
        var t = SteamTransport.Connect(Sockets, SteamId, hostSteamId, virtualPort);
        if (t != null) Register(t);
        return t;
    }

    internal static void Register(SteamTransport t)
    {
        for (var i = 0; i < _transports.Length; i++)
            if (_transports[i] == null) { _transports[i] = t; return; }
        Log.Error("Steam: more transports than SteamApi keeps (2); its callbacks won't reach this one");
    }

    internal static void Unregister(SteamTransport t)
    {
        for (var i = 0; i < _transports.Length; i++)
            if (_transports[i] == t) _transports[i] = null;
    }

    // At quit, after the session closed its transports. A connection closed a moment ago gets
    // up to graceMs of Steam's frames so its close (with our reason) leaves before the process.
    public static void Shutdown(int graceMs = 300)
    {
        foreach (var t in _transports)
            t?.Dispose();
        if (!IsOn) return;
        if (IsStandIn)
        {
            EndStandIn();
            return;
        }
        var closed = LastClosedTicks();
        if (closed > 0 && Environment.TickCount64 - closed < 1000)
        {
            var until = Environment.TickCount64 + graceMs;
            while (Environment.TickCount64 < until)
            {
                RunCallbacks();
                Thread.Sleep(10);
            }
        }
        SteamNative.Shutdown();
        IsOn = false;
        Sockets = null;
        Social = null;
        _social = null;
        OffKind = SteamOffKind.ShutDown;
        OffReason = "shut down";
        Log.Info("Steam: shut down");
    }

    private static long _lastClosedTicks;
    internal static void NoteClosed(long ticks) => _lastClosedTicks = ticks;
    private static long LastClosedTicks() => _lastClosedTicks;

    // ------------------------------------------------------------------ reading Valve's structs

    // SteamNetConnectionStatusChangedCallback_t at p, laid out as layout says.
    public static SteamConnStatus ReadStatus(byte* p, SteamLayout layout)
    {
        var info = p + layout.StatusChangedInfo;
        var s = new SteamConnStatus
        {
            Conn = *(uint*)(p + layout.StatusChangedConn),
            ListenSocket = *(uint*)(info + layout.InfoListenSocket),
            State = (SteamConnState)(*(int*)(info + layout.InfoState)),
            OldState = (SteamConnState)(*(int*)(p + layout.StatusChangedOldState)),
            EndReason = *(int*)(info + layout.InfoEndReason),
            Flags = *(int*)(info + layout.InfoFlags),
        };
        var identity = info + layout.InfoIdentityRemote;
        if (*(int*)(identity + layout.IdentityType) == 16)      // k_ESteamNetworkingIdentityType_SteamID
            s.RemoteSteamId = *(ulong*)(identity + layout.IdentitySteamId);
        var debug = info + layout.InfoEndDebug;
        for (var i = 0; i < 127 && debug[i] != 0; i++)
            s.EndDebug[i] = debug[i];
        return s;
    }

    private static void OnRelayStatus(byte* p)
    {
        var was = RelayAvail;
        var wasDebug = RelayDebug;
        ReadRelayStatus(p);
        if (RelayAvail == was && RelayDebug == wasDebug) return;
        Notable++;
        if (RelayReady && was != SteamRelayAvail.Current)
        {
            RelayReadyMs = Environment.TickCount64 - _startTicks;
            Log.Info($"Steam: relay network ready, {RelayReadyMs} ms after start{(RelayPingInProgress ? " (still measuring pings)" : "")}");
        }
        else
            Log.Info($"Steam: relay network: {RelayText()}");
    }

    private static void ReadRelayStatus(byte* p)
    {
        RelayAvail = (SteamRelayAvail)(*(int*)(p + _layout.RelayAvail));
        RelayPingInProgress = *(int*)(p + _layout.RelayPingInProgress) != 0;
        RelayAvailNetworkConfig = (SteamRelayAvail)(*(int*)(p + _layout.RelayAvailNetworkConfig));
        RelayAvailAnyRelay = (SteamRelayAvail)(*(int*)(p + _layout.RelayAvailAnyRelay));
        var debug = p + _layout.RelayDebugMsg;
        var n = 0;
        while (n < 256 && debug[n] != 0) n++;
        // Only a new text allocates (a callback, a few a session).
        if (n != RelayDebug.Length || !Encoding.UTF8.GetString(debug, n).Equals(RelayDebug, StringComparison.Ordinal))
            RelayDebug = Encoding.UTF8.GetString(debug, n);
    }

    public static string RelayText() =>
        $"{RelayAvail} (network config {RelayAvailNetworkConfig}, any relay {RelayAvailAnyRelay}" +
        $"{(RelayPingInProgress ? ", measuring pings" : "")}{(RelayDebug.Length > 0 ? ": " + RelayDebug : "")})";

    // ------------------------------------------------------------------ why off

    public static SteamOffKind InitResultKind(int result) => result switch
    {
        2 => SteamOffKind.NoSteamClient,
        3 => SteamOffKind.VersionMismatch,
        _ => SteamOffKind.InitFailed,
    };

    // ESteamAPIInitResult and Valve's own message, in a sentence.
    public static string InitResultText(int result, string message) => result switch
    {
        2 => $"Steam isn't running, or this game can't reach it ({Detail(message)})",
        3 => $"the Steam client is older than this game's Steam library: update Steam ({Detail(message)})",
        _ => $"Steam couldn't start for this game ({Detail(message)}). The usual causes: Steam isn't " +
             "installed or not running, this account doesn't own the game, no app id (steam_appid.txt), " +
             "or Steam runs as another user",
    };

    private static string Detail(string message) => message.Length > 0 ? "Steam says: " + message : "Steam gave no reason";

    // Whether the library at path has every function and interface this binding calls: loaded,
    // looked up, let go. Steam itself is never started (no SteamAPI_Init). Not while Steam is on.
    public static bool CheckLibrary(string path, out string error)
    {
        if (IsOn) { error = "Steam is on"; return false; }
        if (!SteamNative.Load(path, out error)) return false;
        System.Runtime.InteropServices.NativeLibrary.Free(SteamNative.Library);
        SteamNative.Library = 0;
        return true;
    }

    // A clone without Git LFS has a small text file where the library should be.
    public static bool IsGitLfsPointer(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 1024) return false;
            return File.ReadAllText(path).StartsWith("version https://git-lfs", StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static string DefaultLibraryPath()
    {
        var name = OperatingSystem.IsMacOS() ? SteamNative.MacLibrary : SteamNative.WindowsLibrary;
        return Path.Combine(AppContext.BaseDirectory, name);
    }

    private static bool Fail(SteamOffKind kind, string reason)
    {
        IsOn = false;
        OffKind = kind;
        OffReason = reason;
        Log.Info($"Steam: off ({reason})");
        return false;
    }

    private static string Utf8(byte* p, int max)
    {
        if (p == null) return "";
        var n = 0;
        while (n < max && p[n] != 0) n++;
        return Encoding.UTF8.GetString(p, n);
    }

    // ------------------------------------------------------------------ Valve's library

    private sealed class NativeSteamSockets(nint sockets, nint utils, SteamLayout layout) : ISteamSockets
    {
        public uint CreateListenSocketP2P(int virtualPort) => SteamNative.CreateListenSocketP2P(sockets, virtualPort, 0, null);

        public uint ConnectP2P(ulong steamId, int virtualPort)
        {
            var identity = stackalloc byte[layout.IdentitySize];
            new Span<byte>(identity, layout.IdentitySize).Clear();
            *(int*)(identity + layout.IdentityType) = 16;       // k_ESteamNetworkingIdentityType_SteamID
            *(int*)(identity + 4) = 8;                          // m_cbSize
            *(ulong*)(identity + layout.IdentitySteamId) = steamId;
            return SteamNative.ConnectP2P(sockets, identity, virtualPort, 0, null);
        }

        public int AcceptConnection(uint conn) => SteamNative.AcceptConnection(sockets, conn);

        public bool CloseConnection(uint conn, int reason, bool linger)
        {
            NoteClosed(Environment.TickCount64);
            return SteamNative.CloseConnection(sockets, conn, reason, null, linger ? (byte)1 : (byte)0) != 0;
        }

        public bool CloseListenSocket(uint socket) => SteamNative.CloseListenSocket(sockets, socket) != 0;
        public uint CreatePollGroup() => SteamNative.CreatePollGroup(sockets);
        public bool DestroyPollGroup(uint group) => SteamNative.DestroyPollGroup(sockets, group) != 0;
        public bool SetConnectionPollGroup(uint conn, uint group) => SteamNative.SetConnectionPollGroup(sockets, conn, group) != 0;

        public int SendUnreliable(uint conn, ReadOnlySpan<byte> data)
        {
            const int UnreliableNoDelay = 0 | 4 | 1;    // k_nSteamNetworkingSend_UnreliableNoDelay
            fixed (byte* p = data)
                return SteamNative.SendMessageToConnection(sockets, conn, p, (uint)data.Length, UnreliableNoDelay, null);
        }

        public int Receive(uint group, out uint conn, Span<byte> buffer, out int length)
        {
            nint message;
            if (SteamNative.ReceiveMessagesOnPollGroup(sockets, group, &message, 1) <= 0)
            {
                conn = 0;
                length = 0;
                return 0;
            }
            var m = (byte*)message;
            var data = *(byte**)(m + layout.MessageData);
            length = *(int*)(m + layout.MessageDataSize);
            conn = *(uint*)(m + layout.MessageConn);
            var fits = length <= buffer.Length;
            if (fits)
                new ReadOnlySpan<byte>(data, length).CopyTo(buffer);
            SteamNative.MessageRelease(message);
            return fits ? 1 : -1;
        }

        public bool GetQuality(uint conn, out SteamConnQuality q)
        {
            q = default;
            var status = stackalloc byte[layout.RealTimeStatusSize];
            if (SteamNative.GetConnectionRealTimeStatus(sockets, conn, status, 0, null) != SteamCodes.ResultOk)
                return false;
            q.State = (SteamConnState)(*(int*)(status + layout.RealTimeState));
            q.PingMs = *(int*)(status + layout.RealTimePing);
            q.QualityLocal = *(float*)(status + layout.RealTimeQualityLocal);
            q.QualityRemote = *(float*)(status + layout.RealTimeQualityRemote);
            q.OutPacketsPerSec = *(float*)(status + layout.RealTimeOutPacketsPerSec);
            q.OutBytesPerSec = *(float*)(status + layout.RealTimeOutBytesPerSec);
            q.InPacketsPerSec = *(float*)(status + layout.RealTimeInPacketsPerSec);
            q.InBytesPerSec = *(float*)(status + layout.RealTimeInBytesPerSec);
            q.SendRateBytesPerSec = *(int*)(status + layout.RealTimeSendRate);
            q.PendingUnreliable = *(int*)(status + layout.RealTimePendingUnreliable);
            q.QueueTimeUs = *(long*)(status + layout.RealTimeQueueTime);
            var info = stackalloc byte[layout.InfoSize];
            if (SteamNative.GetConnectionInfo(sockets, conn, info) != 0)
                q.Relayed = (*(int*)(info + layout.InfoFlags) & SteamCodes.FlagRelayed) != 0;
            return true;
        }

        public int GetMtuDataSize(uint conn)
        {
            int type;
            int value = 0;
            nuint size = sizeof(int);
            var result = SteamNative.GetConfigValue(utils, ConfigMtuDataSize, ScopeConnection, (nint)conn, &type, &value, &size);
            return result >= 1 ? value : 0;     // k_ESteamNetworkingGetConfigValue_OK, _OKInherited
        }
    }
}
