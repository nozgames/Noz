//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;

namespace NoZ.Platform.Steam;

// Valve's flat C functions (external/steamworks/public/steam/steam_api_flat.h, steam_api.h,
// steam_api_internal.h of SDK 1.65), each an unmanaged function pointer taken from the library
// by name. A C++ bool is one byte: returned and passed as byte. Interfaces are the versioned
// accessors' (SteamAPI_SteamNetworkingSockets_SteamAPI_v013 ...): a library without one of them
// is too old or too new for this binding, and Steam stays off.
internal static unsafe class SteamNative
{
    public const string WindowsLibrary = "steam_api64.dll";
    public const string MacLibrary = "libsteam_api.dylib";

    // The interface versions this binding was written against (steam_api_flat.h, SDK 1.65).
    public const string SocketsAccessor = "SteamAPI_SteamNetworkingSockets_SteamAPI_v013";
    public const string UtilsAccessor = "SteamAPI_SteamNetworkingUtils_SteamAPI_v004";
    public const string UserAccessor = "SteamAPI_SteamUser_v023";
    public const string FriendsAccessor = "SteamAPI_SteamFriends_v018";
    public const string MatchmakingAccessor = "SteamAPI_SteamMatchmaking_v009";
    public const string SteamUtilsAccessor = "SteamAPI_SteamUtils_v011";
    public const string AppsAccessor = "SteamAPI_SteamApps_v009";

    public static nint Library;

    // steam_api.h
    public static delegate* unmanaged[Cdecl]<byte*, int> InitFlat;                         // ESteamAPIInitResult (SteamErrMsg* out)
    public static delegate* unmanaged[Cdecl]<void> Shutdown;
    public static delegate* unmanaged[Cdecl]<void> ManualDispatchInit;
    public static delegate* unmanaged[Cdecl]<int, void> ManualDispatchRunFrame;              // HSteamPipe
    public static delegate* unmanaged[Cdecl]<int, byte*, byte> ManualDispatchGetNextCallback; // HSteamPipe, CallbackMsg_t*
    public static delegate* unmanaged[Cdecl]<int, void> ManualDispatchFreeLastCallback;
    public static delegate* unmanaged[Cdecl]<int> GetHSteamPipe;                            // steam_api_internal.h

    // Interface accessors
    public static delegate* unmanaged[Cdecl]<nint> SteamNetworkingSockets;
    public static delegate* unmanaged[Cdecl]<nint> SteamNetworkingUtils;
    public static delegate* unmanaged[Cdecl]<nint> SteamUser;
    public static delegate* unmanaged[Cdecl]<nint> SteamFriends;

    // ISteamUser, ISteamFriends
    public static delegate* unmanaged[Cdecl]<nint, byte> UserLoggedOn;                       // BLoggedOn
    public static delegate* unmanaged[Cdecl]<nint, ulong> UserGetSteamId;
    public static delegate* unmanaged[Cdecl]<nint, byte*> FriendsGetPersonaName;             // UTF-8, Steam's own memory

    // ISteamNetworkingSockets
    public static delegate* unmanaged[Cdecl]<nint, int, int, void*, uint> CreateListenSocketP2P;     // virtual port, nOptions, pOptions
    public static delegate* unmanaged[Cdecl]<nint, byte*, int, int, void*, uint> ConnectP2P;         // const SteamNetworkingIdentity&, virtual port, nOptions, pOptions
    public static delegate* unmanaged[Cdecl]<nint, uint, int> AcceptConnection;                      // EResult
    public static delegate* unmanaged[Cdecl]<nint, uint, int, byte*, byte, byte> CloseConnection;    // conn, reason, debug, linger
    public static delegate* unmanaged[Cdecl]<nint, uint, byte> CloseListenSocket;
    public static delegate* unmanaged[Cdecl]<nint, uint, void*, uint, int, long*, int> SendMessageToConnection;   // EResult
    public static delegate* unmanaged[Cdecl]<nint, uint, byte*, byte> GetConnectionInfo;              // SteamNetConnectionInfo_t*
    public static delegate* unmanaged[Cdecl]<nint, uint, byte*, int, void*, int> GetConnectionRealTimeStatus;    // EResult
    public static delegate* unmanaged[Cdecl]<nint, uint> CreatePollGroup;
    public static delegate* unmanaged[Cdecl]<nint, uint, byte> DestroyPollGroup;
    public static delegate* unmanaged[Cdecl]<nint, uint, uint, byte> SetConnectionPollGroup;
    public static delegate* unmanaged[Cdecl]<nint, uint, nint*, int, int> ReceiveMessagesOnPollGroup;

    // ISteamNetworkingUtils, SteamNetworkingMessage_t
    public static delegate* unmanaged[Cdecl]<nint, void> InitRelayNetworkAccess;
    public static delegate* unmanaged[Cdecl]<nint, byte*, int> GetRelayNetworkStatus;          // ESteamNetworkingAvailability (SteamRelayNetworkStatus_t*)
    public static delegate* unmanaged[Cdecl]<nint, int, int, byte> SetGlobalConfigValueInt32;
    public static delegate* unmanaged[Cdecl]<nint, int, int, nint, int*, void*, nuint*, int> GetConfigValue;  // value, scope, object, out type, out result, in/out size
    public static delegate* unmanaged[Cdecl]<nint, void> MessageRelease;                       // SteamAPI_SteamNetworkingMessage_t_Release

    // Lobbies, friends and invites (SteamSocial.cs)
    public static delegate* unmanaged[Cdecl]<int, ulong, void*, int, int, byte*, byte> ManualDispatchGetApiCallResult;   // HSteamPipe, call, out struct, its size, its callback id, bool* failed
    public static delegate* unmanaged[Cdecl]<nint> SteamMatchmaking;
    public static delegate* unmanaged[Cdecl]<nint> SteamUtils;
    public static delegate* unmanaged[Cdecl]<nint> SteamApps;
    public static delegate* unmanaged[Cdecl]<nint, int, int, ulong> CreateLobby;   // SteamAPICall_t (ELobbyType, max members)
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong> JoinLobby;   // SteamAPICall_t (lobby)
    public static delegate* unmanaged[Cdecl]<nint, ulong, void> LeaveLobby;
    public static delegate* unmanaged[Cdecl]<nint, ulong, ulong, byte> InviteUserToLobby;   // lobby, friend
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*> GetLobbyData;   // lobby, key: UTF-8, Steam's own memory
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*, byte> SetLobbyData;   // lobby, key, value
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte> RequestLobbyData;   // answered by LobbyDataUpdate_t
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte, byte> SetLobbyJoinable;
    public static delegate* unmanaged[Cdecl]<nint, int, int> GetFriendCount;   // EFriendFlags
    public static delegate* unmanaged[Cdecl]<nint, int, int, ulong> GetFriendByIndex;
    public static delegate* unmanaged[Cdecl]<nint, ulong, int> GetFriendRelationship;
    public static delegate* unmanaged[Cdecl]<nint, ulong, int> GetFriendPersonaState;
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte*> GetFriendPersonaName;   // UTF-8, Steam's own memory
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte> GetFriendGamePlayed;   // FriendGameInfo_t*
    public static delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte> SetRichPresence;   // key, value
    public static delegate* unmanaged[Cdecl]<nint, void> ClearRichPresence;
    public static delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*> GetFriendRichPresence;   // friend, key: UTF-8, "" when unset
    public static delegate* unmanaged[Cdecl]<nint, ulong, void> RequestFriendRichPresence;
    public static delegate* unmanaged[Cdecl]<nint, ulong, void> ActivateGameOverlayInviteDialog;   // lobby
    public static delegate* unmanaged[Cdecl]<nint, byte> IsOverlayEnabled;
    public static delegate* unmanaged[Cdecl]<nint, byte*, int, int> GetLaunchCommandLine;   // buffer, its size: length

    // Loads the library and every function. False, with what was missing, when any is.
    public static bool Load(string path, out string error)
    {
        error = "";
        if (!NativeLibrary.TryLoad(path, out Library))
        {
            error = $"the Steam library {path} could not be loaded (not Valve's, or not for this processor)";
            return false;
        }

        var missing = "";
        nint Get(string name)
        {
            if (NativeLibrary.TryGetExport(Library, name, out var p)) return p;
            missing = missing.Length == 0 ? name : missing + ", " + name;
            return 0;
        }

        InitFlat = (delegate* unmanaged[Cdecl]<byte*, int>)Get("SteamAPI_InitFlat");
        Shutdown = (delegate* unmanaged[Cdecl]<void>)Get("SteamAPI_Shutdown");
        ManualDispatchInit = (delegate* unmanaged[Cdecl]<void>)Get("SteamAPI_ManualDispatch_Init");
        ManualDispatchRunFrame = (delegate* unmanaged[Cdecl]<int, void>)Get("SteamAPI_ManualDispatch_RunFrame");
        ManualDispatchGetNextCallback = (delegate* unmanaged[Cdecl]<int, byte*, byte>)Get("SteamAPI_ManualDispatch_GetNextCallback");
        ManualDispatchFreeLastCallback = (delegate* unmanaged[Cdecl]<int, void>)Get("SteamAPI_ManualDispatch_FreeLastCallback");
        GetHSteamPipe = (delegate* unmanaged[Cdecl]<int>)Get("SteamAPI_GetHSteamPipe");

        SteamNetworkingSockets = (delegate* unmanaged[Cdecl]<nint>)Get(SocketsAccessor);
        SteamNetworkingUtils = (delegate* unmanaged[Cdecl]<nint>)Get(UtilsAccessor);
        SteamUser = (delegate* unmanaged[Cdecl]<nint>)Get(UserAccessor);
        SteamFriends = (delegate* unmanaged[Cdecl]<nint>)Get(FriendsAccessor);

        UserLoggedOn = (delegate* unmanaged[Cdecl]<nint, byte>)Get("SteamAPI_ISteamUser_BLoggedOn");
        UserGetSteamId = (delegate* unmanaged[Cdecl]<nint, ulong>)Get("SteamAPI_ISteamUser_GetSteamID");
        FriendsGetPersonaName = (delegate* unmanaged[Cdecl]<nint, byte*>)Get("SteamAPI_ISteamFriends_GetPersonaName");

        CreateListenSocketP2P = (delegate* unmanaged[Cdecl]<nint, int, int, void*, uint>)Get("SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P");
        ConnectP2P = (delegate* unmanaged[Cdecl]<nint, byte*, int, int, void*, uint>)Get("SteamAPI_ISteamNetworkingSockets_ConnectP2P");
        AcceptConnection = (delegate* unmanaged[Cdecl]<nint, uint, int>)Get("SteamAPI_ISteamNetworkingSockets_AcceptConnection");
        CloseConnection = (delegate* unmanaged[Cdecl]<nint, uint, int, byte*, byte, byte>)Get("SteamAPI_ISteamNetworkingSockets_CloseConnection");
        CloseListenSocket = (delegate* unmanaged[Cdecl]<nint, uint, byte>)Get("SteamAPI_ISteamNetworkingSockets_CloseListenSocket");
        SendMessageToConnection = (delegate* unmanaged[Cdecl]<nint, uint, void*, uint, int, long*, int>)Get("SteamAPI_ISteamNetworkingSockets_SendMessageToConnection");
        GetConnectionInfo = (delegate* unmanaged[Cdecl]<nint, uint, byte*, byte>)Get("SteamAPI_ISteamNetworkingSockets_GetConnectionInfo");
        GetConnectionRealTimeStatus = (delegate* unmanaged[Cdecl]<nint, uint, byte*, int, void*, int>)Get("SteamAPI_ISteamNetworkingSockets_GetConnectionRealTimeStatus");
        CreatePollGroup = (delegate* unmanaged[Cdecl]<nint, uint>)Get("SteamAPI_ISteamNetworkingSockets_CreatePollGroup");
        DestroyPollGroup = (delegate* unmanaged[Cdecl]<nint, uint, byte>)Get("SteamAPI_ISteamNetworkingSockets_DestroyPollGroup");
        SetConnectionPollGroup = (delegate* unmanaged[Cdecl]<nint, uint, uint, byte>)Get("SteamAPI_ISteamNetworkingSockets_SetConnectionPollGroup");
        ReceiveMessagesOnPollGroup = (delegate* unmanaged[Cdecl]<nint, uint, nint*, int, int>)Get("SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnPollGroup");

        InitRelayNetworkAccess = (delegate* unmanaged[Cdecl]<nint, void>)Get("SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess");
        GetRelayNetworkStatus = (delegate* unmanaged[Cdecl]<nint, byte*, int>)Get("SteamAPI_ISteamNetworkingUtils_GetRelayNetworkStatus");
        SetGlobalConfigValueInt32 = (delegate* unmanaged[Cdecl]<nint, int, int, byte>)Get("SteamAPI_ISteamNetworkingUtils_SetGlobalConfigValueInt32");
        GetConfigValue = (delegate* unmanaged[Cdecl]<nint, int, int, nint, int*, void*, nuint*, int>)Get("SteamAPI_ISteamNetworkingUtils_GetConfigValue");
        MessageRelease = (delegate* unmanaged[Cdecl]<nint, void>)Get("SteamAPI_SteamNetworkingMessage_t_Release");

        ManualDispatchGetApiCallResult = (delegate* unmanaged[Cdecl]<int, ulong, void*, int, int, byte*, byte>)Get("SteamAPI_ManualDispatch_GetAPICallResult");
        SteamMatchmaking = (delegate* unmanaged[Cdecl]<nint>)Get(MatchmakingAccessor);
        SteamUtils = (delegate* unmanaged[Cdecl]<nint>)Get(SteamUtilsAccessor);
        SteamApps = (delegate* unmanaged[Cdecl]<nint>)Get(AppsAccessor);
        CreateLobby = (delegate* unmanaged[Cdecl]<nint, int, int, ulong>)Get("SteamAPI_ISteamMatchmaking_CreateLobby");
        JoinLobby = (delegate* unmanaged[Cdecl]<nint, ulong, ulong>)Get("SteamAPI_ISteamMatchmaking_JoinLobby");
        LeaveLobby = (delegate* unmanaged[Cdecl]<nint, ulong, void>)Get("SteamAPI_ISteamMatchmaking_LeaveLobby");
        InviteUserToLobby = (delegate* unmanaged[Cdecl]<nint, ulong, ulong, byte>)Get("SteamAPI_ISteamMatchmaking_InviteUserToLobby");
        GetLobbyData = (delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*>)Get("SteamAPI_ISteamMatchmaking_GetLobbyData");
        SetLobbyData = (delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*, byte>)Get("SteamAPI_ISteamMatchmaking_SetLobbyData");
        RequestLobbyData = (delegate* unmanaged[Cdecl]<nint, ulong, byte>)Get("SteamAPI_ISteamMatchmaking_RequestLobbyData");
        SetLobbyJoinable = (delegate* unmanaged[Cdecl]<nint, ulong, byte, byte>)Get("SteamAPI_ISteamMatchmaking_SetLobbyJoinable");
        GetFriendCount = (delegate* unmanaged[Cdecl]<nint, int, int>)Get("SteamAPI_ISteamFriends_GetFriendCount");
        GetFriendByIndex = (delegate* unmanaged[Cdecl]<nint, int, int, ulong>)Get("SteamAPI_ISteamFriends_GetFriendByIndex");
        GetFriendRelationship = (delegate* unmanaged[Cdecl]<nint, ulong, int>)Get("SteamAPI_ISteamFriends_GetFriendRelationship");
        GetFriendPersonaState = (delegate* unmanaged[Cdecl]<nint, ulong, int>)Get("SteamAPI_ISteamFriends_GetFriendPersonaState");
        GetFriendPersonaName = (delegate* unmanaged[Cdecl]<nint, ulong, byte*>)Get("SteamAPI_ISteamFriends_GetFriendPersonaName");
        GetFriendGamePlayed = (delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte>)Get("SteamAPI_ISteamFriends_GetFriendGamePlayed");
        SetRichPresence = (delegate* unmanaged[Cdecl]<nint, byte*, byte*, byte>)Get("SteamAPI_ISteamFriends_SetRichPresence");
        ClearRichPresence = (delegate* unmanaged[Cdecl]<nint, void>)Get("SteamAPI_ISteamFriends_ClearRichPresence");
        GetFriendRichPresence = (delegate* unmanaged[Cdecl]<nint, ulong, byte*, byte*>)Get("SteamAPI_ISteamFriends_GetFriendRichPresence");
        RequestFriendRichPresence = (delegate* unmanaged[Cdecl]<nint, ulong, void>)Get("SteamAPI_ISteamFriends_RequestFriendRichPresence");
        ActivateGameOverlayInviteDialog = (delegate* unmanaged[Cdecl]<nint, ulong, void>)Get("SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog");
        IsOverlayEnabled = (delegate* unmanaged[Cdecl]<nint, byte>)Get("SteamAPI_ISteamUtils_IsOverlayEnabled");
        GetLaunchCommandLine = (delegate* unmanaged[Cdecl]<nint, byte*, int, int>)Get("SteamAPI_ISteamApps_GetLaunchCommandLine");

        if (missing.Length == 0) return true;
        error = $"the Steam library {path} lacks {missing} (this binding is for SDK 1.65)";
        NativeLibrary.Free(Library);
        Library = 0;
        return false;
    }
}
