//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Full screen or a window: what a game's settings row, Alt+Enter (Option+Return on a Mac)
//  anywhere, the launch arguments and what the game remembers come to. Application does the
//  window (SetFullscreen: a borderless window over the display on Windows, the system's own full
//  screen on a Mac) and Input eats the key (FullscreenKey); this decides. Where it is saved is
//  the game's: Configure is told what was remembered, Init what to call when that changes.
//
//  At the start: --windowed, else --fullscreen (neither is remembered), else a window for an
//  agent's or a test's run (--diag, --screenshot, --window <w>x<h>), else what is remembered.
//  A --background run is a window from start to end, whatever it is asked (Locked): the row and
//  the key then only change what it remembers, so an agent's game never covers the screen.
//
//  The player's change (the row, the key, the Mac's green button or Ctrl+Cmd+F, which the
//  platform reports through Application.IsFullscreen) is told at once. That the window has another
//  place or size, or was maximized, is told once it has been left alone for a moment, so that a game
//  that is killed keeps it: the game saves Application.GetWindowPlace() then (WindowPlace, for
//  ApplicationConfig.Place at the next start), or where the platform has none (null: a Mac)
//  WindowedPosition and WindowedSize. A --background run's window is never told: it isn't the player's.
//

namespace NoZ;

public static class DisplayMode
{
    // Full screen as the player has it now (the row shows it).
    public static bool On { get; private set; }

    // A --background run: its window stays a window.
    public static bool Locked { get; private set; }

    private static Action<bool>? _remember;
    private static Action? _windowRests;

    private static int _keyPresses;
    private static bool _platformFullscreen;

    // The window has another size: the engine's targets are made again, over a few frames that
    // --alloc-check leaves out.
    private const int SkipFramesAfterResize = 8;
    private static Vector2Int _size;
    private static int _skipFrames;

    // The window as told last, as seen last, and since when it is there.
    private const float RestSeconds = 0.5f;
    private static (Vector2Int At, Vector2Int Size) _told, _seen;
    private static float _rested;

    // Full screen at the start (the header's order).
    public static bool StartsFullscreen(ReadOnlySpan<string> args, bool remembered)
    {
        if (args.Contains("--background") || args.Contains("--windowed")) return false;
        if (args.Contains("--fullscreen")) return true;
        return remembered && !args.Contains("--diag") && !args.Contains("--screenshot") && !args.Contains("--window");
    }

    // Before the window is made (the game's IApplication.LoadConfig, after it read its settings).
    public static void Configure(ApplicationConfig config, ReadOnlySpan<string> args, bool remembered)
    {
        On = StartsFullscreen(args, remembered);
        Locked = args.Contains("--background");
        config.Fullscreen = On;
    }

    // Once the engine is up: Alt+Enter is this code's from now. `remember` is told every choice of
    // the player's, also one that changes nothing (after --windowed the remembered one may differ
    // from On); `windowRests` that the window came to rest somewhere new, once for each place
    // (never in a --background run).
    public static void Init(Action<bool> remember, Action? windowRests = null)
    {
        (_remember, _windowRests) = (remember, windowRests);
        Input.FullscreenKey = true;
        _keyPresses = Input.FullscreenKeyPresses;
        _platformFullscreen = Application.IsFullscreen;
        _size = Application.WindowSize;
        _told = _seen = (Application.WindowedPosition, Application.WindowedSize);
        if (!Locked) On = _platformFullscreen;
    }

    // Every frame, wherever the game is: the title, a menu, loading, playing.
    public static void Update()
    {
        if (Input.FullscreenKeyPresses != _keyPresses)
        {
            // Two presses in one frame are two switches.
            var presses = Input.FullscreenKeyPresses - _keyPresses;
            _keyPresses = Input.FullscreenKeyPresses;
            if ((presses & 1) != 0) Set(!On);
        }

        // The system's own doing (a Mac's green button or its menu): the setting follows.
        var platform = Application.IsFullscreen;
        if (platform != _platformFullscreen)
        {
            _platformFullscreen = platform;
            if (!Locked && platform != On) Remember(platform);
        }

        var size = Application.WindowSize;
        if (size != _size)
        {
            _size = size;
            _skipFrames = SkipFramesAfterResize;
        }
        if (_skipFrames > 0)
        {
            _skipFrames--;
            AllocCheck.SkipFrame();
        }

        if (!Locked && Rests((Application.WindowedPosition, Application.WindowedSize), Time.UnscaledDeltaTime))
            _windowRests?.Invoke();
    }

    // Whether the window came to rest somewhere else than it was told at (once for each place).
    public static bool Rests((Vector2Int At, Vector2Int Size) place, float seconds)
    {
        if (place != _seen)
        {
            (_seen, _rested) = (place, 0f);
            return false;
        }
        if (place == _told) return false;
        _rested += seconds;
        if (_rested < RestSeconds) return false;
        _told = place;
        return true;
    }

    // The row's and the key's action: at once, and remembered.
    public static void Set(bool on)
    {
        Remember(on);
        if (Locked) return;
        Application.SetFullscreen(on);
        _platformFullscreen = on;
    }

    private static void Remember(bool on)
    {
        On = on;
        _remember?.Invoke(on);
    }
}
