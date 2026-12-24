//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Platform;

public struct NativeTextboxStyle
{
    public Color32 BackgroundColor;
    public Color32 TextColor;
    public Color32 PlaceholderColor;
    public int FontSize;
    public bool Password;
    public string? Placeholder;
    public string? FontFamily;
}

public interface IPlatform
{
    void Init(PlatformConfig config);
    void Shutdown();

    /// <summary>
    /// Poll platform events and dispatch to handlers.
    /// Returns false if quit was requested.
    /// </summary>
    bool PollEvents();

    // The window's messages read and answered, as PollEvents does, but nothing told to the
    // engine yet (the next PollEvents delivers it): for a start that is still initializing, so
    // the window keeps answering (moved, closed) between long steps. A platform whose window
    // never goes unanswered leaves it empty.
    void PumpMessages() { }

    void SwapBuffers();

    void RunLoop(Func<bool> frameCallback)
    {
        while (frameCallback()) { }
    }

    Vector2Int WindowSize { get; }
    Vector2Int WindowPosition { get; }

    void SetWindowSize(int width, int height);
    void SetWindowPosition(int x, int y);

    // Where the window is (as it would come back from maximized or full screen, and whether it
    // is maximized), to open it there next time (PlatformConfig.Place); null where the platform
    // cannot say.
    WindowPlace? GetWindowPlace() => null;

    /// <summary>
    /// Gets the display scale factor (DPI scale) for the window.
    /// Returns 1.0 for standard displays, 1.5 for 150% scaling, 2.0 for 200% scaling, etc.
    /// </summary>
    float DisplayScale { get; }

    // The refresh rate of the display the window is on (Hz); 0 when unknown.
    float DisplayRefreshRate => 0f;

    /// <summary>
    /// Called when an input event occurs.
    /// </summary>
    event Action<PlatformEvent>? OnEvent;

    /// <summary>
    /// Set a callback to render a frame during window resize.
    /// </summary>
    void SetResizeCallback(Action? callback);

    // Native Text Input
    void ShowTextbox(Rect rect, string text, NativeTextboxStyle style);
    void HideTextbox();
    void UpdateTextboxRect(Rect rect, int fontSize);
    bool UpdateTextboxText(ref string text);
    bool IsTextboxVisible { get; }

    void SetClipboardText(string text);
    string? GetClipboardText();

    bool IsMouseInWindow { get; }

    // Our window has keyboard focus / is the OS foreground window, as the OS sees it right now.
    bool HasInputFocus => false;
    bool IsForegroundWindow => false;

    bool IsMouseCaptured { get; }
    void SetMouseCapture(bool enabled);

    // Persistent relative motion, independent of drag/button capture. The
    // actual state may change asynchronously (browser permission / focus loss).
    bool IsRelativeMouseMode => false;
    void SetRelativeMouseMode(bool enabled) { }

    // Platforms with UDP sockets return a polled transport bound to bind (an IPv4/IPv6 address
    // + port, port 0 = any free port). NetAddress.AnyIP(port) binds every interface,
    // NetAddress.LoopbackIPv4(port) only this machine. Null when the platform has no UDP.
    INetTransport? CreateUdpTransport(in NetAddress bind) => null;

    // Position uses the same pixel coordinates as MouseMove events. Browsers
    // restore the cursor when pointer lock ends and do not support warping.
    void SetMousePosition(Vector2 position) { }

    void SetCursor(SystemCursor cursor);

    // Full screen (Application.SetFullscreen): the window is given back as it was when it is
    // left. WindowedPosition and WindowedSize are the window's when it is not full screen, never
    // the full screen's, in the units PlatformConfig takes them in: what an application saves.
    bool IsFullscreen { get; }
    void SetFullscreen(bool fullscreen);
    Vector2Int WindowedPosition => WindowPosition;
    Vector2Int WindowedSize => WindowSize;
    void SetVSync(bool vsync);
    void SetHighRefreshRate(bool enabled) { }
    void SetPowerMode(PowerMode mode) { }

    // The gamepad in use as it is this moment, for what must not wait for the next PollEvents
    // (whose events say the same change later). False when there is none.
    bool ReadGamepad(out GamepadReport report)
    {
        report = default;
        return false;
    }
    GamepadKind GamepadKind => GamepadKind.Xbox;
    // Its two motors, 0..1: the slow heavy one and the quick light one. Said again every frame
    // while they run: a platform stops them by itself when it hears nothing for a while.
    void SetGamepadRumble(float low, float high) { }

    nint WindowHandle { get; }

    // Linux: wl_display* (Wayland) or X11 Display*. Zero elsewhere.
    nint DisplayHandle => nint.Zero;

    // Linux: true under Wayland, false under X11. Meaningless on other platforms.
    bool IsWayland => false;

    nint GetGraphicsProcAddress(string name);

    Stream? OpenAssetStream(AssetType type, string name, string extension, string? libraryPath = null) => null;

    Stream? LoadPersistentData(string name, string? appName = null);
    void SavePersistentData(string name, Stream data, string? appName = null);

    void Log(string message);

    void OpenURL(string url);

    bool IsMobile => false;
}

