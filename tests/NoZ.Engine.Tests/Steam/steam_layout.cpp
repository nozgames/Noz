// The sizes and offsets of every Steamworks struct the game reads or writes (src/NoZ.Steam/
// SteamLayout.cs), as this system's C++ compiler lays them out from the SDK's own headers
// (external/steamworks/public). SteamLayoutTests compiles and runs it, and compares its lines
// with steam_layout.<os>.txt and with SteamLayout's table for that system. Nothing is linked: only
// the headers are read.
//
//   Windows (MSVC, from a developer prompt): cl /nologo /EHsc /I external/steamworks/public steam_layout.cpp
//   Mac:                                     clang++ -std=c++17 -I external/steamworks/public steam_layout.cpp

#include <cstddef>
#include <cstdio>
#include "steam/steam_api.h"
#include "steam/isteamnetworkingsockets.h"
#include "steam/isteamnetworkingutils.h"

#define SIZE(t) std::printf("%s.size %d\n", #t, (int)sizeof(t))
#define CALLBACK(t) std::printf("%s.k_iCallback %d\n", #t, (int)t::k_iCallback)
#define OFFSET(t, f) std::printf("%s.%s %d\n", #t, #f, (int)offsetof(t, f))

int main()
{
    SIZE(ValvePackingSentinel_t);

    SIZE(CallbackMsg_t);
    OFFSET(CallbackMsg_t, m_hSteamUser);
    OFFSET(CallbackMsg_t, m_iCallback);
    OFFSET(CallbackMsg_t, m_pubParam);
    OFFSET(CallbackMsg_t, m_cubParam);

    SIZE(SteamNetworkingIdentity);
    OFFSET(SteamNetworkingIdentity, m_eType);
    OFFSET(SteamNetworkingIdentity, m_cbSize);
    OFFSET(SteamNetworkingIdentity, m_steamID64);

    SIZE(SteamNetConnectionInfo_t);
    OFFSET(SteamNetConnectionInfo_t, m_identityRemote);
    OFFSET(SteamNetConnectionInfo_t, m_nUserData);
    OFFSET(SteamNetConnectionInfo_t, m_hListenSocket);
    OFFSET(SteamNetConnectionInfo_t, m_eState);
    OFFSET(SteamNetConnectionInfo_t, m_eEndReason);
    OFFSET(SteamNetConnectionInfo_t, m_szEndDebug);
    OFFSET(SteamNetConnectionInfo_t, m_nFlags);

    SIZE(SteamNetConnectionStatusChangedCallback_t);
    OFFSET(SteamNetConnectionStatusChangedCallback_t, m_hConn);
    OFFSET(SteamNetConnectionStatusChangedCallback_t, m_info);
    OFFSET(SteamNetConnectionStatusChangedCallback_t, m_eOldState);
    std::printf("SteamNetConnectionStatusChangedCallback_t.k_iCallback %d\n", (int)SteamNetConnectionStatusChangedCallback_t::k_iCallback);

    SIZE(SteamNetConnectionRealTimeStatus_t);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_eState);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_nPing);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flConnectionQualityLocal);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flConnectionQualityRemote);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flOutPacketsPerSec);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flOutBytesPerSec);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flInPacketsPerSec);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_flInBytesPerSec);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_nSendRateBytesPerSecond);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_cbPendingUnreliable);
    OFFSET(SteamNetConnectionRealTimeStatus_t, m_usecQueueTime);

    SIZE(SteamNetworkingMessage_t);
    OFFSET(SteamNetworkingMessage_t, m_pData);
    OFFSET(SteamNetworkingMessage_t, m_cbSize);
    OFFSET(SteamNetworkingMessage_t, m_conn);

    SIZE(SteamRelayNetworkStatus_t);
    OFFSET(SteamRelayNetworkStatus_t, m_eAvail);
    OFFSET(SteamRelayNetworkStatus_t, m_bPingMeasurementInProgress);
    OFFSET(SteamRelayNetworkStatus_t, m_eAvailNetworkConfig);
    OFFSET(SteamRelayNetworkStatus_t, m_eAvailAnyRelay);
    OFFSET(SteamRelayNetworkStatus_t, m_debugMsg);
    std::printf("SteamRelayNetworkStatus_t.k_iCallback %d\n", (int)SteamRelayNetworkStatus_t::k_iCallback);

    // Lobbies, friends, invites (SteamSocial.cs).
    SIZE(SteamAPICallCompleted_t);
    OFFSET(SteamAPICallCompleted_t, m_hAsyncCall);
    OFFSET(SteamAPICallCompleted_t, m_iCallback);
    OFFSET(SteamAPICallCompleted_t, m_cubParam);
    CALLBACK(SteamAPICallCompleted_t);

    SIZE(LobbyCreated_t);
    OFFSET(LobbyCreated_t, m_eResult);
    OFFSET(LobbyCreated_t, m_ulSteamIDLobby);
    CALLBACK(LobbyCreated_t);
    SIZE(LobbyEnter_t);
    OFFSET(LobbyEnter_t, m_ulSteamIDLobby);
    OFFSET(LobbyEnter_t, m_EChatRoomEnterResponse);
    CALLBACK(LobbyEnter_t);

    SIZE(LobbyInvite_t);
    OFFSET(LobbyInvite_t, m_ulSteamIDUser);
    OFFSET(LobbyInvite_t, m_ulSteamIDLobby);
    OFFSET(LobbyInvite_t, m_ulGameID);
    CALLBACK(LobbyInvite_t);

    SIZE(LobbyDataUpdate_t);
    OFFSET(LobbyDataUpdate_t, m_ulSteamIDLobby);
    OFFSET(LobbyDataUpdate_t, m_ulSteamIDMember);
    OFFSET(LobbyDataUpdate_t, m_bSuccess);
    CALLBACK(LobbyDataUpdate_t);

    SIZE(LobbyKicked_t);
    OFFSET(LobbyKicked_t, m_ulSteamIDLobby);
    CALLBACK(LobbyKicked_t);

    SIZE(GameLobbyJoinRequested_t);
    OFFSET(GameLobbyJoinRequested_t, m_steamIDLobby);
    OFFSET(GameLobbyJoinRequested_t, m_steamIDFriend);
    CALLBACK(GameLobbyJoinRequested_t);

    SIZE(GameOverlayActivated_t);
    OFFSET(GameOverlayActivated_t, m_bActive);
    CALLBACK(GameOverlayActivated_t);

    SIZE(PersonaStateChange_t);
    OFFSET(PersonaStateChange_t, m_ulSteamID);
    CALLBACK(PersonaStateChange_t);

    SIZE(FriendRichPresenceUpdate_t);
    OFFSET(FriendRichPresenceUpdate_t, m_steamIDFriend);
    CALLBACK(FriendRichPresenceUpdate_t);

    // GetFriendGamePlayed's: CGameID is a 64-bit value whose low 24 bits are the app id.
    SIZE(FriendGameInfo_t);
    OFFSET(FriendGameInfo_t, m_gameID);
    OFFSET(FriendGameInfo_t, m_steamIDLobby);
    std::printf("CGameID.AppID %d\n", (int)(CGameID(CGameID((AppId_t)480).ToUint64()).AppID()));
    std::printf("CGameID.low24 %d\n", (int)(CGameID((AppId_t)480).ToUint64() & 0xFFFFFF));

    // The numbers of the enums the binding passes and compares.
    std::printf("k_ELobbyTypeFriendsOnly %d\n", (int)k_ELobbyTypeFriendsOnly);
    std::printf("k_EChatRoomEnterResponseSuccess %d\n", (int)k_EChatRoomEnterResponseSuccess);
    std::printf("k_EFriendFlagImmediate %d\n", (int)k_EFriendFlagImmediate);
    std::printf("k_EFriendRelationshipFriend %d\n", (int)k_EFriendRelationshipFriend);
    std::printf("k_EPersonaStateOffline %d\n", (int)k_EPersonaStateOffline);
    std::printf("k_EPersonaStateInvisible %d\n", (int)k_EPersonaStateInvisible);
    std::printf("k_cchMaxRichPresenceValueLength %d\n", (int)k_cchMaxRichPresenceValueLength);
    return 0;
}
