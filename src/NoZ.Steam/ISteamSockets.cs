//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Steam;

// ESteamNetworkingConnectionState (steamnetworkingtypes.h).
public enum SteamConnState
{
    None = 0,
    Connecting = 1,
    FindingRoute = 2,
    Connected = 3,
    ClosedByPeer = 4,
    ProblemDetectedLocally = 5,
}

// A connection's change, as Steam's SteamNetConnectionStatusChangedCallback_t has it, read out of
// Valve's struct (SteamApi) or written by a test's fake.
public unsafe struct SteamConnStatus
{
    public uint Conn;
    public uint ListenSocket;           // nonzero: a peer asking to connect to our listen socket
    public ulong RemoteSteamId;
    public SteamConnState State;
    public SteamConnState OldState;
    public int EndReason;               // ESteamNetConnectionEnd: 1000..1999 the app's, 4000.. remote, 5000.. misc
    public int Flags;                   // k_nSteamNetworkConnectionInfoFlags_*: 16 relayed
    public fixed byte EndDebug[128];    // Steam's words on why it ended, UTF-8, zero-terminated
}

// A connection's numbers now (SteamNetConnectionRealTimeStatus_t, and the info's flags).
public struct SteamConnQuality
{
    public SteamConnState State;
    public int PingMs;
    public float QualityLocal;          // 0..1, the fraction of packets that arrived in order (Valve: -1 unknown)
    public float QualityRemote;
    public float OutPacketsPerSec;
    public float OutBytesPerSec;
    public float InPacketsPerSec;
    public float InBytesPerSec;
    public int SendRateBytesPerSec;
    public int PendingUnreliable;
    public long QueueTimeUs;
    public bool Relayed;                // k_nSteamNetworkConnectionInfoFlags_Relayed
}

// The Steam networking calls SteamTransport makes: SteamApi.Sockets is Valve's library, a test's
// fake is anything else. Handles are Steam's (HSteamNetConnection, HSteamListenSocket,
// HSteamNetPollGroup; 0 invalid). Nothing here allocates.
public interface ISteamSockets
{
    uint CreateListenSocketP2P(int virtualPort);
    uint ConnectP2P(ulong steamId, int virtualPort);
    int AcceptConnection(uint conn);                                    // EResult: 1 OK
    bool CloseConnection(uint conn, int reason, bool linger);
    bool CloseListenSocket(uint socket);
    uint CreatePollGroup();
    bool DestroyPollGroup(uint group);
    bool SetConnectionPollGroup(uint conn, uint group);
    int SendUnreliable(uint conn, ReadOnlySpan<byte> data);             // EResult: unreliable, no Nagle, no delay
    // The next message on the poll group, copied into buffer and released: 1. None waiting: 0.
    // One larger than buffer is released unread: -1 (length = its size).
    int Receive(uint group, out uint conn, Span<byte> buffer, out int length);
    bool GetQuality(uint conn, out SteamConnQuality quality);
    int GetMtuDataSize(uint conn);                                      // the largest message Steam sends whole on it; 0 unknown
}

// ESteamNetConnectionEnd and EResult values the transport uses.
public static class SteamCodes
{
    public const int ResultOk = 1;
    public const int EndAppMin = 1000;              // k_ESteamNetConnectionEnd_App_Min: ours, 1000 + NetDisconnectReason
    public const int EndAppMax = 1999;
    public const int EndRemoteTimeout = 4001;
    public const int EndMiscTimeout = 5003;
    public const int FlagRelayed = 16;              // k_nSteamNetworkConnectionInfoFlags_Relayed
    public const int EnterOk = 1;                   // k_EChatRoomEnterResponseSuccess
    public const int LobbyFriendsOnly = 1;          // k_ELobbyTypeFriendsOnly
    public const int FriendFlagImmediate = 4;       // k_EFriendFlagImmediate: real friends, no requests, no blocked
    public const int RelationshipFriend = 3;        // k_EFriendRelationshipFriend
    public const int MaxPresenceValue = 256;        // k_cchMaxRichPresenceValueLength, its zero counted

    // The app of a CGameID (its low 24 bits).
    public static uint AppOfGame(ulong gameId) => (uint)(gameId & 0xFFFFFF);
}
