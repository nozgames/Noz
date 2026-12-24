//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform.Steam;
using Xunit;

namespace NoZ.Network.Tests;

// Friends, lobbies and invites: Steam's callbacks read as each system lays them out, its text cut
// to our buffers, and who SteamTransport lets in (Admit). Nothing here loads Steam.
public unsafe class SteamSocialTests
{
    private const uint OurApp = 480;
    private const ulong Lobby = 109775240912345678;

    private static SteamLayout Layout(string system) => system == "windows" ? SteamLayout.Windows : SteamLayout.MacOS;

    private static SteamSocialEvent Read(int id, SteamLayout l, int size, Action<nint> fill, bool known = true)
    {
        var buffer = stackalloc byte[64];
        new Span<byte>(buffer, 64).Clear();
        fill((nint)buffer);
        Assert.Equal(known, SteamSocial.ReadEvent(id, buffer, size, l, OurApp, out var e));
        return e;
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    public void Callbacks_BecomeEvents_InEachSystemsLayout(string system)
    {
        var l = Layout(system);

        var e = Read(SteamCallbacks.LobbyInvite, l, l.LobbyInviteSize, p =>
        {
            *(ulong*)(p + l.LobbyInviteUser) = FakeSteam.IdB;
            *(ulong*)(p + l.LobbyInviteLobby) = Lobby;
            *(ulong*)(p + l.LobbyInviteGame) = OurApp;
        });
        Assert.Equal((SteamSocialEventType.Invited, FakeSteam.IdB, Lobby), (e.Type, e.Friend, e.Lobby));

        e = Read(SteamCallbacks.LobbyInvite, l, l.LobbyInviteSize, p => *(ulong*)(p + l.LobbyInviteGame) = OurApp + 1);
        Assert.Equal(SteamSocialEventType.None, e.Type);        // to another game: dropped

        e = Read(SteamCallbacks.JoinRequested, l, l.JoinRequestedSize, p =>
        {
            *(ulong*)(p + l.JoinRequestedLobby) = Lobby;
            *(ulong*)(p + l.JoinRequestedFriend) = FakeSteam.IdC;
        });
        Assert.Equal((SteamSocialEventType.JoinRequested, FakeSteam.IdC, Lobby), (e.Type, e.Friend, e.Lobby));

        e = Read(SteamCallbacks.LobbyDataUpdate, l, l.LobbyDataUpdateSize, p =>
        {
            *(ulong*)(p + l.LobbyDataUpdateLobby) = Lobby;
            *(ulong*)(p + l.LobbyDataUpdateMember) = Lobby;
            *(byte*)(p + l.LobbyDataUpdateSuccess) = 1;
        });
        Assert.Equal((SteamSocialEventType.LobbyData, Lobby, true), (e.Type, e.Lobby, e.Ok));

        e = Read(SteamCallbacks.LobbyDataUpdate, l, l.LobbyDataUpdateSize, p => *(ulong*)(p + l.LobbyDataUpdateLobby) = Lobby);
        Assert.Equal((SteamSocialEventType.LobbyData, false), (e.Type, e.Ok));      // no such lobby any more

        e = Read(SteamCallbacks.LobbyDataUpdate, l, l.LobbyDataUpdateSize, p =>
        {
            *(ulong*)(p + l.LobbyDataUpdateLobby) = Lobby;
            *(ulong*)(p + l.LobbyDataUpdateMember) = FakeSteam.IdB;
            *(byte*)(p + l.LobbyDataUpdateSuccess) = 1;
        });
        Assert.Equal(SteamSocialEventType.None, e.Type);        // a member's data, not the lobby's

        e = Read(SteamCallbacks.LobbyKicked, l, l.LobbyKickedSize, p => *(ulong*)(p + l.LobbyKickedLobby) = Lobby);
        Assert.Equal((SteamSocialEventType.LobbyLost, Lobby), (e.Type, e.Lobby));

        e = Read(SteamCallbacks.Overlay, l, l.OverlaySize, p => *(byte*)(p + l.OverlayActive) = 1);
        Assert.Equal((SteamSocialEventType.Overlay, true), (e.Type, e.Ok));

        Read(SteamCallbacks.JoinRequested, l, l.JoinRequestedSize - 1, _ => { }, known: false);    // smaller than ours: not read
        Read(1221, l, 64, _ => { }, known: false);
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    public void LobbyCreated_IsReadInEachSystemsLayout(string system)
    {
        var l = Layout(system);
        var buffer = stackalloc byte[l.LobbyCreatedSize];
        *(int*)(buffer + l.LobbyCreatedResult) = SteamCodes.ResultOk;
        *(ulong*)(buffer + l.LobbyCreatedLobby) = Lobby;
        var e = SteamSocial.ReadLobbyCreated(buffer, l);
        Assert.Equal((SteamSocialEventType.LobbyCreated, SteamCodes.ResultOk, Lobby), (e.Type, e.Result, e.Lobby));
    }

    [Theory]
    [InlineData("windows")]
    [InlineData("macos")]
    public void LobbyEntered_IsReadInEachSystemsLayout(string system)
    {
        var l = Layout(system);
        var buffer = stackalloc byte[l.LobbyEnterSize];
        *(int*)(buffer + l.LobbyEnterResponse) = SteamCodes.EnterOk;
        *(ulong*)(buffer + l.LobbyEnterLobby) = Lobby;
        var e = SteamSocial.ReadLobbyEntered(buffer, l);
        Assert.Equal((SteamSocialEventType.LobbyEntered, SteamCodes.EnterOk, Lobby), (e.Type, e.Result, e.Lobby));
    }

    [Theory]
    [InlineData("Anna", 16, "Anna")]
    [InlineData("Jürgen", 3, "Jür")]
    [InlineData("ab\U0001F600c", 3, "ab")]          // half a character is none
    [InlineData("ab\U0001F600c", 4, "ab\U0001F600")]
    [InlineData("", 8, "")]
    public void Text_IsCutBetweenCharacters(string text, int room, string expected)
    {
        Span<char> into = stackalloc char[room];
        Assert.Equal(expected, new string(into[..SteamText.Decode(System.Text.Encoding.UTF8.GetBytes(text), into)]));
    }

    [Fact]
    public void Text_WithABadByte_GoesOn()
    {
        Span<char> into = stackalloc char[8];
        Assert.Equal("a\uFFFDb", new string(into[..SteamText.Decode([(byte)'a', 0xFF, (byte)'b'], into)]));
    }

    [Fact]
    public void Events_AreFirstInFirstOut_AndDropWhenFull()
    {
        var events = new SteamSocialEvents();
        for (var i = 0; i < 40; i++)
            events.Push(new SteamSocialEvent { Type = SteamSocialEventType.Invited, Lobby = (ulong)i });
        Assert.Equal(8, events.Dropped);
        for (var i = 0; i < 32; i++)
        {
            Assert.True(events.TryGet(out var e));
            Assert.Equal((ulong)i, e.Lobby);
        }
        Assert.False(events.TryGet(out _));
    }

    // Admit's answer reaches the player as the reason, before anything of theirs is accepted.
    [Theory]
    [InlineData(NetDisconnectReason.NotOpen)]
    [InlineData(NetDisconnectReason.NotInvited)]
    [InlineData(NetDisconnectReason.ClosedByHost)]
    [InlineData(NetDisconnectReason.ServerFull)]
    public void Admit_Refuses_AndThePlayerHearsWhy(NetDisconnectReason reason)
    {
        var net = new FakeSteamNetwork();
        var host = net.Add(FakeSteam.IdA);
        var listen = SteamTransport.Listen(host, host.SteamId, 3)!;
        host.Transport = listen;
        ulong asked = 0;
        listen.Admit = (id, alreadyIn) =>
        {
            asked = id;
            Assert.False(alreadyIn);
            return reason;
        };
        var player = net.Add(FakeSteam.IdB);
        var client = SteamTransport.Connect(player, player.SteamId, FakeSteam.IdA)!;
        player.Transport = client;
        net.Dispatch();
        net.Dispatch();
        Assert.Equal(FakeSteam.IdB, asked);
        Assert.Equal((1, 0, 0), (listen.Refused, listen.Accepted, listen.ConnectedCount));
        Assert.DoesNotContain(host.Calls, c => c.StartsWith("accept", StringComparison.Ordinal));
        Assert.True(client.TryGetLost(out _, out var heard));
        Assert.Equal(reason, heard);
    }

    [Fact]
    public void Admit_IsToldThatAnAccountIsInAlready()
    {
        var net = new FakeSteamNetwork();
        var host = net.Add(FakeSteam.IdA);
        var listen = SteamTransport.Listen(host, host.SteamId, 3)!;
        host.Transport = listen;
        var asked = new List<bool>();
        listen.Admit = (_, alreadyIn) =>
        {
            asked.Add(alreadyIn);
            return NetDisconnectReason.None;
        };
        for (var i = 0; i < 2; i++)
        {
            var player = net.Add(FakeSteam.IdB);
            player.Transport = SteamTransport.Connect(player, player.SteamId, FakeSteam.IdA)!;
            net.Dispatch();
            net.Dispatch();
        }
        Assert.Equal([false, true], asked);
        Assert.Equal(1, listen.ConnectedCount);
    }
}
