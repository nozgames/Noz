//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Steam's friends, lobbies and invites made up, for a game's tests and an agent's pictures: the friends are
//  whoever Friend names, an invite is a line in Sent, a lobby a dictionary. Nothing here loads or calls Steam,
//  and nothing leaves the process. Answers come as events on the next frame, as Steam's callbacks do. No
//  shipping build has a use for it.
//

namespace NoZ.Platform.Steam;

// presenceKey: the one rich presence key whose text a friend has (Person.Presence).
public sealed class FakeSteamSocial(string presenceKey) : ISteamSocial
{
    public const ulong Me = 76561197960300001;
    public const uint AppId = 1;            // no game's: what "plays this game" is to the stand-in
    public const uint OtherApp = 2;
    private const ulong FirstFriend = 76561197960400001;
    private const ulong FirstLobby = 109775240900000001;

    public sealed class Person
    {
        public ulong Id;
        public string Name = "";
        public SteamPersona Persona = SteamPersona.Online;
        public uint App;                    // 0: in no game
        public string Presence = "";        // what they tell their friends
        public ulong Lobby;                 // theirs, when their game is open: SetLobby
        public string? Address;             // where joining really goes (another game on this PC), null: their Steam number
        public bool IsFriend = true;
    }

    private readonly SteamSocialEvents _events = new();
    private readonly Dictionary<ulong, Dictionary<string, string>> _lobbies = new();
    private ulong _nextLobby = FirstLobby;

    public readonly List<Person> People = new();
    public readonly List<(ulong Lobby, ulong Friend)> Sent = new();
    public readonly Dictionary<string, string> MyPresence = new();
    public readonly Dictionary<ulong, bool> Joinable = new();       // what SetLobbyJoinable was told
    public readonly HashSet<ulong> In = new();          // the lobbies we are in: ours, and those entered
    public int CreateResult = SteamCodes.ResultOk;     // CreateLobby's answer
    public int EnterResult = SteamCodes.EnterOk;        // EnterLobby's
    public bool ServersReached = true;
    public bool AnswersLobbyData = true;
    public bool HasOverlay;
    public int OverlayOpened;
    public string CommandLine = "";

    public void StandIn(ISteamSockets? sockets = null, ulong steamId = Me, string name = "Host") => SteamApi.StandIn(this, sockets, steamId, name, AppId);

    // The friend of that name, made the first time: online, in no game. What they do after that is the game's
    // to say (Persona, App, Presence, SetLobby), as their own game would have told Steam.
    public Person Friend(string name)
    {
        var f = People.Find(p => p.Name == name);
        if (f == null)
        {
            f = new Person { Id = FirstFriend + (ulong)People.Count, Name = name };
            People.Add(f);
        }
        FriendsRevision++;
        return f;
    }

    // Their lobby, with this in it; null: none.
    public void SetLobby(Person f, Dictionary<string, string>? data)
    {
        if (f.Lobby != 0) _lobbies.Remove(f.Lobby);
        f.Lobby = 0;
        if (data != null)
        {
            f.Lobby = _nextLobby++;
            _lobbies[f.Lobby] = data;
        }
        FriendsRevision++;
    }

    public Person? Find(string name) => People.Find(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    public Person? Find(ulong id) => People.Find(p => p.Id == id);
    public string? Data(ulong lobby, string key) => _lobbies.TryGetValue(lobby, out var d) && d.TryGetValue(key, out var v) ? v : null;
    public bool LobbyExists(ulong lobby) => _lobbies.ContainsKey(lobby);

    // Another stand-in's lobby as Steam's servers would show it here: the tests' two ends.
    public void Share(ulong lobby, FakeSteamSocial with)
    {
        if (_lobbies.TryGetValue(lobby, out var d)) with._lobbies[lobby] = d;
        else with._lobbies.Remove(lobby);
    }

    // What Steam would tell us: a friend's invite, one accepted in Steam's own windows, the overlay.
    public void InviteFrom(Person f) => InviteFrom(f, f.Lobby);
    public void InviteFrom(Person f, ulong lobby) => _events.Push(new() { Type = SteamSocialEventType.Invited, Friend = f.Id, Lobby = lobby });
    public void AcceptedInSteam(Person f) => _events.Push(new() { Type = SteamSocialEventType.JoinRequested, Friend = f.Id, Lobby = f.Lobby });
    public void Overlay(bool open) => _events.Push(new() { Type = SteamSocialEventType.Overlay, Ok = open });
    public void LoseLobby(ulong lobby)
    {
        In.Remove(lobby);
        _lobbies.Remove(lobby);
        _events.Push(new() { Type = SteamSocialEventType.LobbyLost, Lobby = lobby });
    }

    // ------------------------------------------------------------------ ISteamSocial

    public int FriendsRevision { get; set; }
    public int FriendCount
    {
        get
        {
            var n = 0;
            foreach (var p in People)
                if (p.IsFriend) n++;
            return n;
        }
    }

    public ulong FriendAt(int index)
    {
        foreach (var p in People)
            if (p.IsFriend && index-- == 0) return p.Id;
        return 0;
    }

    public bool IsFriend(ulong steamId) => ById(steamId) is { IsFriend: true };
    public SteamPersona Persona(ulong steamId) => ById(steamId)?.Persona ?? SteamPersona.Offline;
    public int Name(ulong steamId, Span<char> into) => Copy(ById(steamId)?.Name ?? "", into);

    public bool Game(ulong steamId, out uint appId, out ulong lobby)
    {
        var f = ById(steamId);
        appId = f?.App ?? 0;
        lobby = f?.Lobby ?? 0;
        return appId != 0;
    }

    public bool SetPresence(ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        AllocCheck.SkipFrame();     // our own strings: Steam copies the bytes
        MyPresence[key.ToString()] = value.ToString();
        return true;
    }

    public void ClearPresence() => MyPresence.Clear();
    public int Presence(ulong steamId, ReadOnlySpan<char> key, Span<char> into) =>
        key.SequenceEqual(presenceKey) ? Copy(ById(steamId)?.Presence ?? "", into) : 0;
    public void RequestPresence(ulong steamId) { }

    public bool CreateLobby(int maxMembers)
    {
        if (!ServersReached) return false;
        var lobby = CreateResult == SteamCodes.ResultOk ? _nextLobby++ : 0;
        if (lobby != 0)
        {
            _lobbies[lobby] = new();
            In.Add(lobby);
        }
        _events.Push(new() { Type = SteamSocialEventType.LobbyCreated, Lobby = lobby, Result = CreateResult });
        return true;
    }

    public bool SetLobbyJoinable(ulong lobby, bool joinable)
    {
        Joinable[lobby] = joinable;
        return true;
    }

    // Another game's on this PC isn't in _lobbies: in all the same.
    public bool EnterLobby(ulong lobby)
    {
        if (!ServersReached) return false;
        if (EnterResult == SteamCodes.EnterOk) In.Add(lobby);
        _events.Push(new() { Type = SteamSocialEventType.LobbyEntered, Lobby = lobby, Result = EnterResult });
        return true;
    }

    public void LeaveLobby(ulong lobby)
    {
        In.Remove(lobby);
        _lobbies.Remove(lobby);
    }

    public bool SetLobbyData(ulong lobby, ReadOnlySpan<char> key, ReadOnlySpan<char> value)
    {
        if (!_lobbies.TryGetValue(lobby, out var d)) return false;
        d[key.ToString()] = value.ToString();
        return true;
    }

    public bool RequestLobbyData(ulong lobby)
    {
        if (!ServersReached) return false;
        if (AnswersLobbyData)
            _events.Push(new() { Type = SteamSocialEventType.LobbyData, Lobby = lobby, Ok = _lobbies.ContainsKey(lobby) });
        return true;
    }

    public int LobbyData(ulong lobby, ReadOnlySpan<char> key, Span<char> into) => Copy(Data(lobby, key.ToString()) ?? "", into);

    public bool Invite(ulong lobby, ulong friend)
    {
        if (!ServersReached || !In.Contains(lobby)) return false;       // as Steam: only from somebody in it
        Sent.Add((lobby, friend));
        return true;
    }

    public bool OverlayEnabled => HasOverlay;
    public void OpenInviteWindow(ulong lobby) => OverlayOpened++;
    public string LaunchCommandLine() => CommandLine;
    public bool TryGetEvent(out SteamSocialEvent e) => _events.TryGet(out e);

    private Person? ById(ulong id)
    {
        foreach (var p in People)
            if (p.Id == id) return p;
        return null;
    }

    private static int Copy(string text, Span<char> into)
    {
        var n = Math.Min(text.Length, into.Length);
        text.AsSpan(0, n).CopyTo(into);
        return n;
    }
}
