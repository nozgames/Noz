//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform.Steam;
using Xunit;

namespace NoZ.Network.Tests;

// What every game on Steam does alike: when Steam is started and from which folder, why it is off, names
// its fonts can draw, and the stand-in for its friends. Nothing here loads Steam.
[Collection("Alone")]
public class SteamGameTests
{
    [Theory]
    [InlineData(new string[0], 7u, null)]
    [InlineData(new[] { "--connect", "steam:76561197960287930" }, 7u, null)]
    [InlineData(new[] { "--steam", "off" }, 7u, SteamOffKind.Switch)]
    [InlineData(new[] { "--diag", "pipe" }, 7u, SteamOffKind.Switch)]
    [InlineData(new[] { "--background", "--mute" }, 7u, SteamOffKind.Switch)]
    [InlineData(new[] { "--diag", "x", "--background", "--steam", "on" }, 7u, null)]
    [InlineData(new[] { "--steam", "maybe" }, 7u, null)]                 // an error line, then as without it
    [InlineData(new[] { "--background", "--steam", "maybe" }, 7u, SteamOffKind.Switch)]
    [InlineData(new string[0], 0u, SteamOffKind.NoAppId)]
    [InlineData(new[] { "--steam", "on" }, 0u, SteamOffKind.NoAppId)]
    public void WhenSteamIsStarted(string[] args, uint appId, SteamOffKind? off)
    {
        Assert.Equal(off == null, SteamGame.Wanted(args, appId, out var kind, out var reason));
        if (off == null) return;
        Assert.Equal(off, kind);
        Assert.NotEmpty(reason);
    }

    [Fact]
    public void AGameWithoutSteamSaysWhy()
    {
        SteamGame.Start([], new SteamStartOptions());
        Assert.False(SteamApi.IsOn);
        Assert.Equal(SteamState.NoAppId, SteamGame.State);
        foreach (var kind in Enum.GetValues<SteamOffKind>())
        {
            SteamApi.StayOff(kind, "a test");
            Assert.NotEqual(SteamState.On, SteamGame.State);
        }
        SteamApi.StayOff(SteamOffKind.VersionMismatch, "a test");
        Assert.Equal(SteamState.TooOld, SteamGame.State);
        SteamGame.LogPeers();
    }

    // A zip's steam_appid.txt lies beside the program; the folder the game was started from may be another.
    [Fact]
    public void TheAppIdBesideTheProgramIsUsedWhenTheWorkingFolderHasNone()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SteamAppId"))) return;
        var beside = Path.Combine(AppContext.BaseDirectory, SteamGame.AppIdFile);
        var elsewhere = Directory.CreateTempSubdirectory("noz-appid-").FullName;
        Assert.False(File.Exists(beside));
        try
        {
            Assert.False(SteamGame.AppIdBeside(elsewhere));
            File.WriteAllText(beside, "1");
            Assert.True(SteamGame.AppIdBeside(elsewhere));
            File.WriteAllText(Path.Combine(elsewhere, SteamGame.AppIdFile), "1");
            Assert.False(SteamGame.AppIdBeside(elsewhere));
        }
        finally
        {
            File.Delete(beside);
            Directory.Delete(elsewhere, true);
        }
    }

    [Theory]
    [InlineData("Anna", "Anna")]
    [InlineData("  a\"b\n  c  ", "ab c")]
    [InlineData("J\u00fcrgen \u00c5ngstr\u00f6m the Second", "Jurgen Angstrom ")]
    [InlineData("Bo\U0001F600", "Bo?")]
    [InlineData("e\u0301\u200d", "e")]
    [InlineData("\u041d\u0438\u043a", "Player 0042")]        // nothing of it can be drawn
    public void ANameIsWhatTheFontsHave(string steams, string ours)
    {
        Span<char> into = stackalloc char[16];
        Assert.Equal(ours.TrimEnd(), into[..SteamNames.FromSteam(steams, 76561197960300042, into)].ToString());
    }

    // As Steam does it: an invite only from a lobby we are in, the answers as events, one friend's lobby gone
    // when they open the next.
    [Fact]
    public void TheStandInAnswersAsSteamDoes()
    {
        var steam = new FakeSteamSocial("match");
        steam.StandIn();
        try
        {
            Assert.Equal(SteamState.On, SteamGame.State);
            var anna = steam.Friend("Anna");
            Assert.Same(anna, steam.Friend("Anna"));
            anna.App = FakeSteamSocial.AppId;
            anna.Presence = "open";
            steam.SetLobby(anna, new() { ["host"] = "Anna" });
            var first = anna.Lobby;
            Assert.True(steam.Game(anna.Id, out var app, out var lobby));
            Assert.Equal((SteamApi.Options.AppId, first), (app, lobby));
            Span<char> text = stackalloc char[8];
            Assert.Equal("open", text[..steam.Presence(anna.Id, "match", text)].ToString());
            Assert.Equal(0, steam.Presence(anna.Id, "other", text));
            Assert.Equal("Anna", text[..steam.LobbyData(first, "host", text)].ToString());

            Assert.False(steam.Invite(first, anna.Id));
            Assert.True(steam.EnterLobby(first));
            Assert.True(steam.TryGetEvent(out var e));
            Assert.Equal((SteamSocialEventType.LobbyEntered, first, SteamCodes.EnterOk), (e.Type, e.Lobby, e.Result));
            Assert.True(steam.Invite(first, anna.Id));
            Assert.Equal((first, anna.Id), Assert.Single(steam.Sent));

            steam.SetLobby(anna, null);
            Assert.False(steam.LobbyExists(first));
            Assert.Equal(0ul, anna.Lobby);
        }
        finally
        {
            SteamApi.EndStandIn();
        }
    }
}
