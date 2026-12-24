//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Steam;

// The callback numbers (k_iCallback) SteamApi hands on.
public static class SteamCallbacks
{
    public const int PersonaChange = 304;       // PersonaStateChange_t
    public const int Overlay = 331;             // GameOverlayActivated_t
    public const int JoinRequested = 333;       // GameLobbyJoinRequested_t
    public const int PresenceUpdate = 336;      // FriendRichPresenceUpdate_t
    public const int LobbyInvite = 503;         // LobbyInvite_t
    public const int LobbyEnter = 504;          // LobbyEnter_t, JoinLobby's result
    public const int LobbyDataUpdate = 505;     // LobbyDataUpdate_t
    public const int LobbyKicked = 512;         // LobbyKicked_t
    public const int LobbyCreated = 513;        // LobbyCreated_t, CreateLobby's result
    public const int CallCompleted = 703;       // SteamAPICallCompleted_t
}

// EPersonaState (isteamfriends.h).
public enum SteamPersona
{
    Offline = 0,
    Online = 1,
    Busy = 2,
    Away = 3,
    Snooze = 4,
    LookingToTrade = 5,
    LookingToPlay = 6,
    Invisible = 7,
}

public enum SteamSocialEventType : byte
{
    None,
    LobbyCreated,       // Lobby, Result (EResult 1 OK; -1 the call itself failed)
    LobbyEntered,       // Lobby, Result (EChatRoomEnterResponse 1 OK; -1 the call itself failed)
    LobbyData,          // Lobby, Ok: what RequestLobbyData asked for (false: no such lobby)
    LobbyLost,          // Lobby: Steam took us out of it (its servers were lost)
    Invited,            // Friend invites us to Lobby
    JoinRequested,      // Lobby: accepted in Steam's own chat, friends list or window
    Overlay,            // Ok: Steam's overlay opened, or closed
}

public struct SteamSocialEvent
{
    public SteamSocialEventType Type;
    public ulong Friend;
    public ulong Lobby;
    public int Result;
    public bool Ok;
}

// Lobbies, friends, invites and rich presence: what a game needs to let friends in. SteamApi.Social
// is Valve's library, a test's or an agent's stand-in anything else (nothing it does leaves the
// machine). Text goes in as chars and comes back into the caller's buffer (the length written, cut
// to fit): nothing here allocates.
public interface ISteamSocial
{
    // Friends: real ones only, no requests, nobody blocked.
    int FriendCount { get; }
    ulong FriendAt(int index);
    bool IsFriend(ulong steamId);
    SteamPersona Persona(ulong steamId);
    int Name(ulong steamId, Span<char> into);
    bool Game(ulong steamId, out uint appId, out ulong lobby);     // false: not in a game (lobby 0: none, or not ours to see)

    // Rises whenever a friend's name, state or presence changed: time to read them again.
    int FriendsRevision { get; }

    // Rich presence: what friends in the same game read of each other, by key.
    bool SetPresence(ReadOnlySpan<char> key, ReadOnlySpan<char> value);        // an empty value removes the key
    void ClearPresence();
    int Presence(ulong steamId, ReadOnlySpan<char> key, Span<char> into);
    void RequestPresence(ulong steamId);

    // Lobbies. CreateLobby answers with LobbyCreated, EnterLobby with LobbyEntered, RequestLobbyData with
    // LobbyData. When its owner leaves, a lobby with others in it lives on under one of them.
    bool CreateLobby(int maxMembers);                                          // friends only
    bool EnterLobby(ulong lobby);                                              // one at a time
    void LeaveLobby(ulong lobby);
    bool SetLobbyData(ulong lobby, ReadOnlySpan<char> key, ReadOnlySpan<char> value);
    bool SetLobbyJoinable(ulong lobby, bool joinable);
    bool RequestLobbyData(ulong lobby);                                        // of a lobby we aren't in
    int LobbyData(ulong lobby, ReadOnlySpan<char> key, Span<char> into);
    bool Invite(ulong lobby, ulong friend);                                    // false: we aren't in that lobby, or Steam's servers aren't reached

    // Steam's overlay: only in a game Steam itself started.
    bool OverlayEnabled { get; }
    void OpenInviteWindow(ulong lobby);

    // What Steam started the game with ("+connect_lobby <id>"), "" when nothing.
    string LaunchCommandLine();

    bool TryGetEvent(out SteamSocialEvent e);
}

// The events waiting for the game, filled by SteamApi.RunCallbacks or a stand-in. One that comes
// when it is full is dropped and counted.
public sealed class SteamSocialEvents
{
    private readonly SteamSocialEvent[] _events = new SteamSocialEvent[32];
    private int _head;
    private int _count;

    public int Dropped { get; private set; }

    public void Push(in SteamSocialEvent e)
    {
        if (_count == _events.Length)
        {
            Dropped++;
            return;
        }
        _events[(_head + _count++) % _events.Length] = e;
    }

    public bool TryGet(out SteamSocialEvent e)
    {
        if (_count == 0)
        {
            e = default;
            return false;
        }
        e = _events[_head];
        _head = (_head + 1) % _events.Length;
        _count--;
        return true;
    }
}
