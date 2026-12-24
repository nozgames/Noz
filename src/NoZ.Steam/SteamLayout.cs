//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Steam;

// Where the fields we read are in Valve's structs, by system. Valve packs its callback structs to
// 8 bytes on Windows and to 4 on a Mac (VALVE_CALLBACK_PACK_LARGE / _SMALL, steamclientpublic.h),
// so a struct whose 64-bit field follows a 32-bit one is laid out differently: of ours
// SteamNetConnectionStatusChangedCallback_t and LobbyCreated_t, and the size alone of CallbackMsg_t,
// LobbyEnter_t, LobbyDataUpdate_t, LobbyKicked_t and PersonaStateChange_t. Every number here is the
// compiler's, from tests/NoZ.Engine.Tests/Steam/steam_layout.cpp; SteamLayoutTests holds each
// against that program's output on both systems. A wrong offset reads garbage, not an error.
public sealed class SteamLayout
{
    public required string System { get; init; }
    public required int PackingSentinelSize { get; init; }  // ValvePackingSentinel_t: 32 packed to 8, 24 to 4

    // CallbackMsg_t (steam_api_internal.h)
    public required int CallbackMsgSize { get; init; }
    public int CallbackMsgCallback => 4;                    // int m_iCallback
    public int CallbackMsgParam => 8;                       // uint8* m_pubParam
    public int CallbackMsgParamSize => 16;                  // int m_cubParam

    // SteamNetworkingIdentity (packed to 1 on both)
    public int IdentitySize => 136;
    public int IdentityType => 0;                           // ESteamNetworkingIdentityType m_eType (16: a SteamID)
    public int IdentitySteamId => 8;                        // uint64 m_steamID64

    // SteamNetConnectionInfo_t
    public int InfoSize => 696;
    public int InfoIdentityRemote => 0;
    public int InfoListenSocket => 144;
    public int InfoState => 176;
    public int InfoEndReason => 180;
    public int InfoEndDebug => 184;                         // char[128]
    public int InfoFlags => 440;

    // SteamNetConnectionStatusChangedCallback_t (callback 1221)
    public required int StatusChangedSize { get; init; }
    public int StatusChangedConn => 0;
    public required int StatusChangedInfo { get; init; }
    public required int StatusChangedOldState { get; init; }

    // SteamNetConnectionRealTimeStatus_t
    public int RealTimeStatusSize => 120;
    public int RealTimeState => 0;
    public int RealTimePing => 4;
    public int RealTimeQualityLocal => 8;
    public int RealTimeQualityRemote => 12;
    public int RealTimeOutPacketsPerSec => 16;
    public int RealTimeOutBytesPerSec => 20;
    public int RealTimeInPacketsPerSec => 24;
    public int RealTimeInBytesPerSec => 28;
    public int RealTimeSendRate => 32;
    public int RealTimePendingUnreliable => 36;
    public int RealTimeQueueTime => 48;                     // int64 microseconds

    // SteamNetworkingMessage_t
    public int MessageSize => 216;
    public int MessageData => 0;                            // void* m_pData
    public int MessageDataSize => 8;                        // int m_cbSize
    public int MessageConn => 12;                           // HSteamNetConnection m_conn

    // SteamRelayNetworkStatus_t (callback 1281)
    public int RelayStatusSize => 272;
    public int RelayAvail => 0;
    public int RelayPingInProgress => 4;
    public int RelayAvailNetworkConfig => 8;
    public int RelayAvailAnyRelay => 12;
    public int RelayDebugMsg => 16;                         // char[256]

    // SteamAPICallCompleted_t (callback 703): an asynchronous call's result is ready
    public int CallCompletedSize => 16;
    public int CallCompletedCall => 0;                      // SteamAPICall_t (uint64)
    public int CallCompletedCallback => 8;                  // int: which struct the result is
    public int CallCompletedParamSize => 12;

    // LobbyCreated_t (513, CreateLobby's result)
    public required int LobbyCreatedSize { get; init; }
    public int LobbyCreatedResult => 0;                     // EResult
    public required int LobbyCreatedLobby { get; init; }

    // LobbyEnter_t (504, JoinLobby's result)
    public required int LobbyEnterSize { get; init; }
    public int LobbyEnterLobby => 0;
    public int LobbyEnterResponse => 16;                    // EChatRoomEnterResponse

    // LobbyInvite_t (503)
    public int LobbyInviteSize => 24;
    public int LobbyInviteUser => 0;
    public int LobbyInviteLobby => 8;
    public int LobbyInviteGame => 16;                       // CGameID: the low 24 bits are the app id

    // LobbyDataUpdate_t (505), LobbyKicked_t (512)
    public required int LobbyDataUpdateSize { get; init; }
    public int LobbyDataUpdateLobby => 0;
    public int LobbyDataUpdateMember => 8;                  // the lobby itself: its own data, not a member's
    public int LobbyDataUpdateSuccess => 16;                // uint8
    public required int LobbyKickedSize { get; init; }
    public int LobbyKickedLobby => 0;

    // GameLobbyJoinRequested_t (333), GameOverlayActivated_t (331)
    public int JoinRequestedSize => 16;
    public int JoinRequestedLobby => 0;
    public int JoinRequestedFriend => 8;
    public int OverlaySize => 12;
    public int OverlayActive => 0;                          // uint8

    // PersonaStateChange_t (304), FriendRichPresenceUpdate_t (336)
    public required int PersonaChangeSize { get; init; }
    public int PersonaChangeId => 0;
    public int PresenceUpdateSize => 12;
    public int PresenceUpdateFriend => 0;

    // FriendGameInfo_t (GetFriendGamePlayed)
    public int FriendGameSize => 24;
    public int FriendGameId => 0;                           // CGameID
    public int FriendGameLobby => 16;

    public static readonly SteamLayout Windows = new()
    {
        System = "windows",
        PackingSentinelSize = 32,
        CallbackMsgSize = 24,
        StatusChangedSize = 712,
        StatusChangedInfo = 8,
        StatusChangedOldState = 704,
        LobbyCreatedSize = 16,
        LobbyCreatedLobby = 8,
        LobbyEnterSize = 24,
        LobbyDataUpdateSize = 24,
        LobbyKickedSize = 24,
        PersonaChangeSize = 16,
    };

    public static readonly SteamLayout MacOS = new()
    {
        System = "macos",
        PackingSentinelSize = 24,
        CallbackMsgSize = 20,
        StatusChangedSize = 704,
        StatusChangedInfo = 4,
        StatusChangedOldState = 700,
        LobbyCreatedSize = 12,
        LobbyCreatedLobby = 4,
        LobbyEnterSize = 20,
        LobbyDataUpdateSize = 20,
        LobbyKickedSize = 20,
        PersonaChangeSize = 12,
    };

    // This system's, chosen once at start.
    public static SteamLayout Current => OperatingSystem.IsMacOS() ? MacOS : Windows;

    // The lines steam_layout.cpp prints, from this table: name and value, in its order.
    public IEnumerable<(string Name, int Value)> Lines()
    {
        yield return ("ValvePackingSentinel_t.size", PackingSentinelSize);
        yield return ("CallbackMsg_t.size", CallbackMsgSize);
        yield return ("CallbackMsg_t.m_hSteamUser", 0);
        yield return ("CallbackMsg_t.m_iCallback", CallbackMsgCallback);
        yield return ("CallbackMsg_t.m_pubParam", CallbackMsgParam);
        yield return ("CallbackMsg_t.m_cubParam", CallbackMsgParamSize);
        yield return ("SteamNetworkingIdentity.size", IdentitySize);
        yield return ("SteamNetworkingIdentity.m_eType", IdentityType);
        yield return ("SteamNetworkingIdentity.m_cbSize", 4);
        yield return ("SteamNetworkingIdentity.m_steamID64", IdentitySteamId);
        yield return ("SteamNetConnectionInfo_t.size", InfoSize);
        yield return ("SteamNetConnectionInfo_t.m_identityRemote", InfoIdentityRemote);
        yield return ("SteamNetConnectionInfo_t.m_nUserData", 136);
        yield return ("SteamNetConnectionInfo_t.m_hListenSocket", InfoListenSocket);
        yield return ("SteamNetConnectionInfo_t.m_eState", InfoState);
        yield return ("SteamNetConnectionInfo_t.m_eEndReason", InfoEndReason);
        yield return ("SteamNetConnectionInfo_t.m_szEndDebug", InfoEndDebug);
        yield return ("SteamNetConnectionInfo_t.m_nFlags", InfoFlags);
        yield return ("SteamNetConnectionStatusChangedCallback_t.size", StatusChangedSize);
        yield return ("SteamNetConnectionStatusChangedCallback_t.m_hConn", StatusChangedConn);
        yield return ("SteamNetConnectionStatusChangedCallback_t.m_info", StatusChangedInfo);
        yield return ("SteamNetConnectionStatusChangedCallback_t.m_eOldState", StatusChangedOldState);
        yield return ("SteamNetConnectionStatusChangedCallback_t.k_iCallback", SteamApi.CallbackConnectionStatusChanged);
        yield return ("SteamNetConnectionRealTimeStatus_t.size", RealTimeStatusSize);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_eState", RealTimeState);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_nPing", RealTimePing);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flConnectionQualityLocal", RealTimeQualityLocal);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flConnectionQualityRemote", RealTimeQualityRemote);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flOutPacketsPerSec", RealTimeOutPacketsPerSec);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flOutBytesPerSec", RealTimeOutBytesPerSec);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flInPacketsPerSec", RealTimeInPacketsPerSec);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_flInBytesPerSec", RealTimeInBytesPerSec);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_nSendRateBytesPerSecond", RealTimeSendRate);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_cbPendingUnreliable", RealTimePendingUnreliable);
        yield return ("SteamNetConnectionRealTimeStatus_t.m_usecQueueTime", RealTimeQueueTime);
        yield return ("SteamNetworkingMessage_t.size", MessageSize);
        yield return ("SteamNetworkingMessage_t.m_pData", MessageData);
        yield return ("SteamNetworkingMessage_t.m_cbSize", MessageDataSize);
        yield return ("SteamNetworkingMessage_t.m_conn", MessageConn);
        yield return ("SteamRelayNetworkStatus_t.size", RelayStatusSize);
        yield return ("SteamRelayNetworkStatus_t.m_eAvail", RelayAvail);
        yield return ("SteamRelayNetworkStatus_t.m_bPingMeasurementInProgress", RelayPingInProgress);
        yield return ("SteamRelayNetworkStatus_t.m_eAvailNetworkConfig", RelayAvailNetworkConfig);
        yield return ("SteamRelayNetworkStatus_t.m_eAvailAnyRelay", RelayAvailAnyRelay);
        yield return ("SteamRelayNetworkStatus_t.m_debugMsg", RelayDebugMsg);
        yield return ("SteamRelayNetworkStatus_t.k_iCallback", SteamApi.CallbackRelayNetworkStatus);
        yield return ("SteamAPICallCompleted_t.size", CallCompletedSize);
        yield return ("SteamAPICallCompleted_t.m_hAsyncCall", CallCompletedCall);
        yield return ("SteamAPICallCompleted_t.m_iCallback", CallCompletedCallback);
        yield return ("SteamAPICallCompleted_t.m_cubParam", CallCompletedParamSize);
        yield return ("SteamAPICallCompleted_t.k_iCallback", SteamCallbacks.CallCompleted);
        yield return ("LobbyCreated_t.size", LobbyCreatedSize);
        yield return ("LobbyCreated_t.m_eResult", LobbyCreatedResult);
        yield return ("LobbyCreated_t.m_ulSteamIDLobby", LobbyCreatedLobby);
        yield return ("LobbyCreated_t.k_iCallback", SteamCallbacks.LobbyCreated);
        yield return ("LobbyEnter_t.size", LobbyEnterSize);
        yield return ("LobbyEnter_t.m_ulSteamIDLobby", LobbyEnterLobby);
        yield return ("LobbyEnter_t.m_EChatRoomEnterResponse", LobbyEnterResponse);
        yield return ("LobbyEnter_t.k_iCallback", SteamCallbacks.LobbyEnter);
        yield return ("LobbyInvite_t.size", LobbyInviteSize);
        yield return ("LobbyInvite_t.m_ulSteamIDUser", LobbyInviteUser);
        yield return ("LobbyInvite_t.m_ulSteamIDLobby", LobbyInviteLobby);
        yield return ("LobbyInvite_t.m_ulGameID", LobbyInviteGame);
        yield return ("LobbyInvite_t.k_iCallback", SteamCallbacks.LobbyInvite);
        yield return ("LobbyDataUpdate_t.size", LobbyDataUpdateSize);
        yield return ("LobbyDataUpdate_t.m_ulSteamIDLobby", LobbyDataUpdateLobby);
        yield return ("LobbyDataUpdate_t.m_ulSteamIDMember", LobbyDataUpdateMember);
        yield return ("LobbyDataUpdate_t.m_bSuccess", LobbyDataUpdateSuccess);
        yield return ("LobbyDataUpdate_t.k_iCallback", SteamCallbacks.LobbyDataUpdate);
        yield return ("LobbyKicked_t.size", LobbyKickedSize);
        yield return ("LobbyKicked_t.m_ulSteamIDLobby", LobbyKickedLobby);
        yield return ("LobbyKicked_t.k_iCallback", SteamCallbacks.LobbyKicked);
        yield return ("GameLobbyJoinRequested_t.size", JoinRequestedSize);
        yield return ("GameLobbyJoinRequested_t.m_steamIDLobby", JoinRequestedLobby);
        yield return ("GameLobbyJoinRequested_t.m_steamIDFriend", JoinRequestedFriend);
        yield return ("GameLobbyJoinRequested_t.k_iCallback", SteamCallbacks.JoinRequested);
        yield return ("GameOverlayActivated_t.size", OverlaySize);
        yield return ("GameOverlayActivated_t.m_bActive", OverlayActive);
        yield return ("GameOverlayActivated_t.k_iCallback", SteamCallbacks.Overlay);
        yield return ("PersonaStateChange_t.size", PersonaChangeSize);
        yield return ("PersonaStateChange_t.m_ulSteamID", PersonaChangeId);
        yield return ("PersonaStateChange_t.k_iCallback", SteamCallbacks.PersonaChange);
        yield return ("FriendRichPresenceUpdate_t.size", PresenceUpdateSize);
        yield return ("FriendRichPresenceUpdate_t.m_steamIDFriend", PresenceUpdateFriend);
        yield return ("FriendRichPresenceUpdate_t.k_iCallback", SteamCallbacks.PresenceUpdate);
        yield return ("FriendGameInfo_t.size", FriendGameSize);
        yield return ("FriendGameInfo_t.m_gameID", FriendGameId);
        yield return ("FriendGameInfo_t.m_steamIDLobby", FriendGameLobby);
        yield return ("CGameID.AppID", (int)SteamCodes.AppOfGame(480));
        yield return ("CGameID.low24", (int)SteamCodes.AppOfGame(480));
        yield return ("k_ELobbyTypeFriendsOnly", SteamCodes.LobbyFriendsOnly);
        yield return ("k_EChatRoomEnterResponseSuccess", SteamCodes.EnterOk);
        yield return ("k_EFriendFlagImmediate", SteamCodes.FriendFlagImmediate);
        yield return ("k_EFriendRelationshipFriend", SteamCodes.RelationshipFriend);
        yield return ("k_EPersonaStateOffline", (int)SteamPersona.Offline);
        yield return ("k_EPersonaStateInvisible", (int)SteamPersona.Invisible);
        yield return ("k_cchMaxRichPresenceValueLength", SteamCodes.MaxPresenceValue);
    }
}
