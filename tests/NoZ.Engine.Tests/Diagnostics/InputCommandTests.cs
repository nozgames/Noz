//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Diagnostics;
using NoZ.Platform.Steam;
using Xunit;

namespace NoZ.Tests;

// The lines that press a key, move the mouse and resize the window, and what a net query says of Steam.
[Collection("Alone")]
public class InputCommandTests
{
    [Theory]
    [InlineData("key f5", InputCode.KeyF5)]
    [InlineData("key f12", InputCode.KeyF12)]
    [InlineData("KEY Esc", InputCode.KeyEscape)]
    [InlineData("key q", InputCode.KeyQ)]
    [InlineData("key 7", InputCode.Key7)]
    [InlineData("key left", InputCode.KeyLeft)]
    public void AKeyGoesDownOnceAndUpAgain(string line, InputCode key)
    {
        var before = VirtualKeys.Pressed;
        Assert.True(DiagInput.TryCommand(line, out var reply));
        Assert.Equal($"key {key} pressed next frame", reply);
        var frames = 0;
        for (var i = 0; i < 6; i++)
        {
            Input.BeginFrame();
            VirtualKeys.Pump();
            Input.Update();
            if (Input.IsButtonDownRaw(key)) frames++;
        }
        Assert.InRange(frames, 1, 5);
        Assert.False(Input.IsButtonDownRaw(key));
        Assert.Equal(before + 1, VirtualKeys.Pressed);
    }

    [Theory]
    [InlineData("key", "usage: key ")]
    [InlineData("key f13", "key: unknown key 'f13'")]
    [InlineData("mouse 10", "usage: mouse ")]
    [InlineData("mouse 10 20 twice", "usage: mouse ")]
    [InlineData("window 800x", "usage: window ")]
    [InlineData("window 1 2 3", "usage: window ")]
    public void ALineAskedForWrongIsToldHow(string line, string answer)
    {
        Assert.True(DiagInput.TryCommand(line, out var reply));
        Assert.StartsWith(answer, reply);
    }

    [Theory]
    [InlineData("")]
    [InlineData("keys")]
    [InlineData("mouselock 1")]
    [InlineData("windowed")]
    public void AnotherLineIsNotForIt(string line) => Assert.False(DiagInput.TryCommand(line, out _));

    [Fact]
    public void ANetQuerySaysWhySteamIsOffAndWhoWeAreWhenItIsOn()
    {
        var options = new SteamStartOptions { AppId = 7, AlwaysRelay = true };
        SteamApi.StayOff(SteamOffKind.Switch, "a test");
        Assert.Equal("""{"on":false,"appId":7,"alwaysRelay":true,"off":"Switch","why":"a test"}""", SteamDiag.Json(options, "join me").ToJsonString());
        new FakeSteamSocial("match").StandIn(name: "Anna");
        try
        {
            var on = SteamDiag.Json(options, "join me");
            Assert.Equal(("Anna", "join me"), ((string?)on["name"], (string?)on["joinCommand"]));
            Assert.Empty(on["transports"]!.AsArray());
        }
        finally
        {
            SteamApi.EndStandIn();
        }
    }
}
