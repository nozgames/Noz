//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;
using System.Text;

[assembly: InternalsVisibleTo("NoZ.Engine.Tests")]

namespace NoZ.Platform.Steam;

// ISteamSocial over Valve's library (ISteamMatchmaking, ISteamFriends, ISteamUtils, ISteamApps).
// SteamApi.RunCallbacks hands it the callbacks that are its own.
internal sealed unsafe class SteamSocial(int pipe, uint appId, nint matchmaking, nint friends, nint utils, nint apps, SteamLayout layout) : ISteamSocial
{
    private const int MaxText = 512;            // UTF-8 bytes of a key or a value, its zero counted

    private readonly SteamSocialEvents _events = new();
    private ulong _createCall;                  // CreateLobby's, waiting for its result
    private ulong _enterCall;                   // EnterLobby's
    private ulong _entering;

    public int FriendsRevision { get; private set; }
    public bool TryGetEvent(out SteamSocialEvent e) => _events.TryGet(out e);

    // ------------------------------------------------------------------ friends

    public int FriendCount => Math.Max(0, SteamNative.GetFriendCount(friends, SteamCodes.FriendFlagImmediate));    // -1: not signed in
    public ulong FriendAt(int index) => SteamNative.GetFriendByIndex(friends, index, SteamCodes.FriendFlagImmediate);
    public bool IsFriend(ulong steamId) => SteamNative.GetFriendRelationship(friends, steamId) == SteamCodes.RelationshipFriend;
    public SteamPersona Persona(ulong steamId) => (SteamPersona)SteamNative.GetFriendPersonaState(friends, steamId);
    public int Name(ulong steamId, Span<char> into) => Read(SteamNative.GetFriendPersonaName(friends, steamId), into);

    public bool Game(ulong steamId, out uint gameApp, out ulong lobby)
    {
        var info = stackalloc byte[layout.FriendGameSize];
        new Span<byte>(info, layout.FriendGameSize).Clear();
        if (SteamNative.GetFriendGamePlayed(friends, steamId, info) == 0)
        {
            gameApp = 0;
            lobby = 0;
            return false;
        }
        gameApp = SteamCodes.AppOfGame(*(ulong*)(info + layout.FriendGameId));
        lobby = *(ulong*)(info + layout.FriendGameLobby);
        return true;
    }

    // ------------------------------------------------------------------ rich presence

    public bool SetPresence(ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        var k = stackalloc byte[MaxText];
        var v = stackalloc byte[MaxText];
        return Write(key, k) && Write(value, v) && SteamNative.SetRichPresence(friends, k, v) != 0;
    }

    public void ClearPresence() => SteamNative.ClearRichPresence(friends);

    public int Presence(ulong steamId, ReadOnlySpan<char> key, Span<char> into)
    {
        var k = stackalloc byte[MaxText];
        return Write(key, k) ? Read(SteamNative.GetFriendRichPresence(friends, steamId, k), into) : 0;
    }

    public void RequestPresence(ulong steamId) => SteamNative.RequestFriendRichPresence(friends, steamId);

    // ------------------------------------------------------------------ lobbies

    public bool CreateLobby(int maxMembers)
    {
        _createCall = SteamNative.CreateLobby(matchmaking, SteamCodes.LobbyFriendsOnly, maxMembers);
        return _createCall != 0;
    }

    public bool EnterLobby(ulong lobby)
    {
        _entering = lobby;
        _enterCall = SteamNative.JoinLobby(matchmaking, lobby);
        return _enterCall != 0;
    }

    public void LeaveLobby(ulong lobby) => SteamNative.LeaveLobby(matchmaking, lobby);

    public bool SetLobbyData(ulong lobby, ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        var k = stackalloc byte[MaxText];
        var v = stackalloc byte[MaxText];
        return Write(key, k) && Write(value, v) && SteamNative.SetLobbyData(matchmaking, lobby, k, v) != 0;
    }

    public bool RequestLobbyData(ulong lobby) => SteamNative.RequestLobbyData(matchmaking, lobby) != 0;
    public bool SetLobbyJoinable(ulong lobby, bool joinable) => SteamNative.SetLobbyJoinable(matchmaking, lobby, joinable ? (byte)1 : (byte)0) != 0;

    public int LobbyData(ulong lobby, ReadOnlySpan<char> key, Span<char> into)
    {
        var k = stackalloc byte[MaxText];
        return Write(key, k) ? Read(SteamNative.GetLobbyData(matchmaking, lobby, k), into) : 0;
    }

    public bool Invite(ulong lobby, ulong friend) => SteamNative.InviteUserToLobby(matchmaking, lobby, friend) != 0;

    // ------------------------------------------------------------------ overlay, launch

    public bool OverlayEnabled => SteamNative.IsOverlayEnabled(utils) != 0;
    public void OpenInviteWindow(ulong lobby) => SteamNative.ActivateGameOverlayInviteDialog(friends, lobby);

    public string LaunchCommandLine()
    {
        var buffer = stackalloc byte[1024];
        buffer[0] = 0;
        SteamNative.GetLaunchCommandLine(apps, buffer, 1024);
        var n = 0;
        while (n < 1024 && buffer[n] != 0) n++;
        return Encoding.UTF8.GetString(buffer, n);
    }

    // ------------------------------------------------------------------ callbacks

    // One of Steam's callbacks: true when it was one of these. An invite to another game is dropped.
    public bool OnCallback(int id, byte* p, int size)
    {
        switch (id)
        {
            case SteamCallbacks.PersonaChange when size >= layout.PersonaChangeSize:
            case SteamCallbacks.PresenceUpdate when size >= layout.PresenceUpdateSize:
                FriendsRevision++;
                return true;

            case SteamCallbacks.CallCompleted when size >= layout.CallCompletedSize:
                OnCallCompleted(*(ulong*)(p + layout.CallCompletedCall));
                return true;

            default:
                if (!ReadEvent(id, p, size, layout, appId, out var e)) return false;
                if (e.Type != SteamSocialEventType.None) _events.Push(e);
                return true;
        }
    }

    private void OnCallCompleted(ulong call)
    {
        if (call == 0) return;
        byte failed = 0;
        if (call == _enterCall)
        {
            _enterCall = 0;
            var entered = stackalloc byte[layout.LobbyEnterSize];
            var answer = new SteamSocialEvent { Type = SteamSocialEventType.LobbyEntered, Lobby = _entering, Result = -1 };
            if (SteamNative.ManualDispatchGetApiCallResult(pipe, call, entered, layout.LobbyEnterSize, SteamCallbacks.LobbyEnter, &failed) != 0 && failed == 0)
                answer = ReadLobbyEntered(entered, layout);
            _events.Push(answer);
            return;
        }
        if (call != _createCall) return;
        _createCall = 0;
        var result = stackalloc byte[layout.LobbyCreatedSize];
        var e = new SteamSocialEvent { Type = SteamSocialEventType.LobbyCreated, Result = -1 };
        if (SteamNative.ManualDispatchGetApiCallResult(pipe, call, result, layout.LobbyCreatedSize, SteamCallbacks.LobbyCreated, &failed) != 0 && failed == 0)
            e = ReadLobbyCreated(result, layout);
        _events.Push(e);
    }

    public static SteamSocialEvent ReadLobbyCreated(byte* p, SteamLayout layout) => new()
    {
        Type = SteamSocialEventType.LobbyCreated,
        Result = *(int*)(p + layout.LobbyCreatedResult),
        Lobby = *(ulong*)(p + layout.LobbyCreatedLobby),
    };

    public static SteamSocialEvent ReadLobbyEntered(byte* p, SteamLayout layout) => new()
    {
        Type = SteamSocialEventType.LobbyEntered,
        Result = *(int*)(p + layout.LobbyEnterResponse),
        Lobby = *(ulong*)(p + layout.LobbyEnterLobby),
    };

    // The callbacks that become an event as they are, read as layout says. False: not one of them.
    // One that is none of the game's business (an invite to another game) is Type None.
    public static bool ReadEvent(int id, byte* p, int size, SteamLayout layout, uint appId, out SteamSocialEvent e)
    {
        e = default;
        switch (id)
        {
            case SteamCallbacks.LobbyInvite when size >= layout.LobbyInviteSize:
                if (SteamCodes.AppOfGame(*(ulong*)(p + layout.LobbyInviteGame)) != appId) return true;
                e.Type = SteamSocialEventType.Invited;
                e.Friend = *(ulong*)(p + layout.LobbyInviteUser);
                e.Lobby = *(ulong*)(p + layout.LobbyInviteLobby);
                return true;

            case SteamCallbacks.JoinRequested when size >= layout.JoinRequestedSize:
                e.Type = SteamSocialEventType.JoinRequested;
                e.Lobby = *(ulong*)(p + layout.JoinRequestedLobby);
                e.Friend = *(ulong*)(p + layout.JoinRequestedFriend);
                return true;

            case SteamCallbacks.LobbyDataUpdate when size >= layout.LobbyDataUpdateSize:
                e.Lobby = *(ulong*)(p + layout.LobbyDataUpdateLobby);
                e.Ok = p[layout.LobbyDataUpdateSuccess] != 0;
                if (!e.Ok || *(ulong*)(p + layout.LobbyDataUpdateMember) == e.Lobby)       // a member's own data: nobody uses any
                    e.Type = SteamSocialEventType.LobbyData;
                return true;

            case SteamCallbacks.LobbyKicked when size >= layout.LobbyKickedSize:
                e.Type = SteamSocialEventType.LobbyLost;
                e.Lobby = *(ulong*)(p + layout.LobbyKickedLobby);
                return true;

            case SteamCallbacks.Overlay when size >= layout.OverlaySize:
                e.Type = SteamSocialEventType.Overlay;
                e.Ok = p[layout.OverlayActive] != 0;
                return true;
        }
        return false;
    }

    // ------------------------------------------------------------------ text

    private static bool Write(ReadOnlySpan<char> text, byte* into)
    {
        if (!Encoding.UTF8.TryGetBytes(text, new Span<byte>(into, MaxText - 1), out var n)) return false;
        into[n] = 0;
        return true;
    }

    // Zero-terminated UTF-8 into chars, cut to fit between characters.
    public static int Read(byte* p, Span<char> into)
    {
        if (p == null) return 0;
        var n = 0;
        while (n < 4096 && p[n] != 0) n++;
        return SteamText.Decode(new ReadOnlySpan<byte>(p, n), into);
    }
}

public static class SteamText
{
    // UTF-8 into chars, as many whole characters as fit (a bad byte is U+FFFD). Allocates nothing.
    public static int Decode(ReadOnlySpan<byte> bytes, Span<char> into)
    {
        var written = 0;
        while (bytes.Length > 0)
        {
            Rune.DecodeFromUtf8(bytes, out var rune, out var used);
            if (!rune.TryEncodeToUtf16(into[written..], out var chars)) break;
            written += chars;
            bytes = bytes[used..];
        }
        return written;
    }
}
