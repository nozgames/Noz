//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Full screen without a window (DisplayMode.cs, Input's full screen key): which of the
//  arguments and the remembered setting wins at the start, that an agent's run stays a window,
//  what is remembered, and that Alt+Enter is eaten.
//

using System.Reflection;
using NoZ.Platform;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public sealed class DisplayModeTests : IDisposable
{
    private readonly NullPlatform _platform = new();
    private readonly IPlatform? _oldPlatform = Application.Platform;
    private bool _remembered;       // what a game's settings file holds
    private int _rests;

    public DisplayModeTests()
    {
        SetPlatform(_platform);
        ReleaseKeys();
    }

    public void Dispose()
    {
        ReleaseKeys();
        BetweenFrames();
        DisplayMode.Init(_ => { });
        Input.FullscreenKey = false;
        SetPlatform(_oldPlatform);
    }

    private static void SetPlatform(IPlatform? platform) =>
        typeof(Application).GetProperty(nameof(Application.Platform))!.SetValue(null, platform);

    // What Application.RunFrame does before it begins a frame.
    private static void BetweenFrames() =>
        typeof(Application).GetMethod("ApplyFullscreen", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);

    private static void Down(InputCode code, bool repeat = false) => Input.ProcessEvent(PlatformEvent.KeyDown(code, repeat));
    private static void Up(InputCode code) => Input.ProcessEvent(PlatformEvent.KeyUp(code));

    private static void ReleaseKeys()
    {
        Up(InputCode.KeyEnter);
        Up(InputCode.KeyLeftAlt);
        Up(InputCode.KeyRightAlt);
        Input.BeginFrame();
    }

    // A game started with these arguments, its settings remembering that.
    private void Start(bool remembered, params string[] args)
    {
        _remembered = remembered;
        var config = new ApplicationConfig();
        DisplayMode.Configure(config, args, remembered);
        _platform.SetFullscreen(config.Fullscreen);
        DisplayMode.Init(on => _remembered = on, () => _rests++);
    }

    private static void Frame()
    {
        DisplayMode.Update();
        BetweenFrames();
        DisplayMode.Update();
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(true, true, "")]
    [InlineData(true, true, "--title --mute")]
    [InlineData(false, true, "--fullscreen")]
    [InlineData(true, false, "--windowed")]
    [InlineData(true, false, "--windowed --fullscreen")]
    // Agents' and tests' runs: a window whatever is remembered.
    [InlineData(true, false, "--background")]
    [InlineData(true, false, "--diag game-host")]
    [InlineData(true, false, "--window 1280x720")]
    [InlineData(true, false, "--screenshot a.png")]
    [InlineData(false, true, "--diag game-host --fullscreen")]
    [InlineData(false, false, "--background --fullscreen")]
    public void WhichStateWinsAtTheStart(bool remembered, bool expected, string args)
    {
        Start(remembered, args.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(expected, DisplayMode.On);
        Assert.Equal(expected, Application.IsFullscreen);
        Assert.Equal(remembered, _remembered);    // an argument changes nothing remembered
    }

    [Fact]
    public void TheRowAndTheKeyDoTheSameAndAreRemembered()
    {
        Start(false);
        DisplayMode.Set(true);
        Assert.True(Application.IsFullscreen);
        Assert.False(_platform.IsFullscreen);       // not in the middle of a frame
        Frame();
        Assert.True(_platform.IsFullscreen);
        Assert.True(DisplayMode.On);
        Assert.True(_remembered);

        Down(InputCode.KeyLeftAlt);
        Down(InputCode.KeyEnter);
        Frame();
        Assert.False(_platform.IsFullscreen);
        Assert.False(DisplayMode.On);
        Assert.False(_remembered);
    }

    [Fact]
    public void AnArgumentsStateIsRememberedOnlyOncePlayerChangesIt()
    {
        Start(true, "--windowed");
        Frame();
        Assert.True(_remembered);
        DisplayMode.Set(true);
        Frame();
        DisplayMode.Set(false);
        Frame();
        Assert.False(_remembered);
    }

    [Fact]
    public void ABackgroundRunsWindowIsNeverFullScreen()
    {
        Start(true, "--background", "--fullscreen");
        Down(InputCode.KeyLeftAlt);
        Down(InputCode.KeyEnter);
        Frame();
        Assert.True(DisplayMode.On);                // what it would remember: the row shows it
        Assert.False(_platform.IsFullscreen);
        DisplayMode.Set(false);
        DisplayMode.Set(true);
        Frame();
        Assert.False(_platform.IsFullscreen);
    }

    // The Mac's green button, or its menu: the platform is full screen without being asked.
    [Fact]
    public void TheSettingFollowsTheSystemsOwnDoing()
    {
        Start(false);
        Frame();
        _platform.SetFullscreen(true);
        Frame();
        Assert.True(DisplayMode.On);
        Assert.True(_remembered);
        _platform.SetFullscreen(false);
        Frame();
        Assert.False(DisplayMode.On);
        Assert.False(_remembered);
    }

    [Theory]
    [InlineData(InputCode.KeyLeftAlt)]
    [InlineData(InputCode.KeyRightAlt)]
    public void AltEnterIsEatenAndCountsOnceWhileHeld(InputCode alt)
    {
        Input.FullscreenKey = true;
        var before = Input.FullscreenKeyPresses;
        Down(alt);
        Down(InputCode.KeyEnter);
        for (var i = 0; i < 5; i++) Down(InputCode.KeyEnter, repeat: true);
        Assert.Equal(before + 1, Input.FullscreenKeyPresses);
        Assert.False(Input.IsButtonDownRaw(InputCode.KeyEnter));
        Assert.False(Input.WasButtonPressedRaw(InputCode.KeyEnter));
        Assert.True(Input.IsButtonDownRaw(alt));

        // Alt let go of first: Enter's repeats and its release are still the key's.
        Up(alt);
        Assert.False(Input.IsButtonDownRaw(alt));
        Down(InputCode.KeyEnter, repeat: true);
        Up(InputCode.KeyEnter);
        Assert.Equal(before + 1, Input.FullscreenKeyPresses);
        Assert.False(Input.WasButtonPressedRaw(InputCode.KeyEnter));
        Assert.False(Input.WasButtonReleasedRaw(InputCode.KeyEnter));

        // And Enter alone is Enter again.
        Down(InputCode.KeyEnter);
        Assert.True(Input.WasButtonPressedRaw(InputCode.KeyEnter));
        Assert.Equal(before + 1, Input.FullscreenKeyPresses);
    }

    // The window may lose the keyboard for a moment as it changes: what is still held then
    // presses nothing, and a release that went elsewhere does not cost the next press.
    [Fact]
    public void ALostFocusNeitherPressesEnterNorEatsTheNextOne()
    {
        Input.FullscreenKey = true;
        var before = Input.FullscreenKeyPresses;
        Down(InputCode.KeyLeftAlt);
        Down(InputCode.KeyEnter);
        Input.ProcessEvent(PlatformEvent.Unfocus());
        Assert.False(Input.IsButtonDownRaw(InputCode.KeyLeftAlt));
        Input.ProcessEvent(PlatformEvent.Focus());
        Input.BeginFrame();
        Down(InputCode.KeyEnter, repeat: true);
        Assert.False(Input.WasButtonPressedRaw(InputCode.KeyEnter));

        Down(InputCode.KeyEnter);
        Assert.True(Input.WasButtonPressedRaw(InputCode.KeyEnter));
        Assert.Equal(before + 1, Input.FullscreenKeyPresses);
    }

    [Fact]
    public void AltEnterIsLeftAloneWhereNobodyTakesItOrEnterCameFirst()
    {
        var before = Input.FullscreenKeyPresses;
        Input.FullscreenKey = false;
        Down(InputCode.KeyLeftAlt);
        Down(InputCode.KeyEnter);
        Assert.True(Input.WasButtonPressedRaw(InputCode.KeyEnter));
        ReleaseKeys();

        Input.FullscreenKey = true;
        Down(InputCode.KeyEnter);
        Down(InputCode.KeyLeftAlt);
        Down(InputCode.KeyEnter, repeat: true);
        Assert.Equal(before, Input.FullscreenKeyPresses);
    }

    // A window moved or sized is told once, when it has come to rest, not while it is dragged.
    [Fact]
    public void AMovedWindowIsToldOnceItRests()
    {
        var size = new Vector2Int(1280, 720);
        for (var x = 1; x <= 60; x++)
            Assert.False(DisplayMode.Rests((new Vector2Int(-5000 + x, 40), size), 1f));
        var told = 0;
        for (var i = 0; i < 120; i++)
            if (DisplayMode.Rests((new Vector2Int(-4940, 40), size), 1f / 60f)) told++;
        Assert.Equal(1, told);
    }

    // Through Update, as a game has it: the start's own place is nothing new.
    [Fact]
    public void AWindowLeftAloneTellsNothing()
    {
        Start(false);
        for (var i = 0; i < 100; i++) Frame();
        Assert.Equal(0, _rests);
    }

    // Another size, as from the mouse or maximized: told once. An agent's window isn't the player's.
    [Theory]
    [InlineData("", 1)]
    [InlineData("--background", 0)]
    public void AnotherSizeIsToldOnceButNotAnAgents(string args, int told)
    {
        Start(false, args.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        var delta = typeof(Time).GetProperty(nameof(Time.UnscaledDeltaTime))!;
        var before = Time.UnscaledDeltaTime;
        delta.SetValue(null, 0.05f);
        try
        {
            _platform.SetWindowSize(1920, 1040);
            for (var i = 0; i < 60; i++) Frame();
        }
        finally
        {
            delta.SetValue(null, before);
        }
        Assert.Equal(told, _rests);
    }
}
