//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Reflection;
using NoZ.Platform;

namespace NoZ;

public interface IApplication
{
    void Init() { }
    void Shutdown() { }
    void Update();
    void UpdateUI() { }
    void FixedUpdate() { }
    void LateUpdate() { }
    void LoadConfig(ApplicationConfig config) { }
    void SaveConfig() { }
    void LoadAssets() { }
    void UnloadAssets() { }
    void ReloadAssets() { }

    // The window is asked to close; false: it stays. Not asked when the program must end, nor on a Mac.
    bool WantsToQuit() => true;
    // The program is about to end: its window closed, it was told to, or (Windows) the system shuts
    // down, where nothing may run after this.
    void BeforeQuit() { }
}

public class ApplicationConfig
{
    public string Title { get; init; } = "NoZ";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int MinWidth { get; init; } = 800;
    public int MinHeight { get; init; } = 600;
    public int X { get; set; } = PlatformConfig.WindowPositionCentered;
    public int Y { get; set; } = PlatformConfig.WindowPositionCentered;
    public bool VSync { get; init; } = true;
    public bool Resizable { get; init; } = true;

    // Creates the window without ever showing it (headless runs such as automated play-tests).
    public bool Hidden { get; set; }

    // Shows the window without activating it, behind other windows, so it never takes keyboard
    // focus (games started by tools and tests). It still renders; the user can click it.
    public bool Background { get; set; }

    // The window starts full screen (IPlatform.SetFullscreen: a borderless window over its
    // display on Windows, the system's own full screen on a Mac); X, Y, Width and Height are then
    // where it goes back to.
    public bool Fullscreen { get; set; }

    // Where the window was when it last closed (Platform.WindowPlace, kept by the application,
    // read back in LoadConfig): it opens there, maximized if it was, unless that display is gone.
    // Takes the place of Width, Height, X and Y. The Windows platform only.
    public WindowPlace? Place { get; set; }

    // Whether the platform listens for gamepads. Finding them is the slowest part of the
    // platform's start on Windows (about 0.4 s), so an application that has no use for
    // one says so.
    public bool Gamepads { get; init; } = true;
    public string? IconPath { get; init; }

    // The window's title bar dark, as the system draws it in dark mode, with its own buttons.
    // CaptionColor, where the system can (Windows 11), paints the bar and the window's border in
    // that colour instead, so that a strip of the same colour along the top of the client area
    // reads as one with it. Set as the window is made, before it is shown; a system that cannot
    // leaves the bar as it is. The Windows platform only (a Mac window follows the system's
    // appearance, made dark by DarkCaption).
    public bool DarkCaption { get; init; }
    public Color? CaptionColor { get; init; }
    // What the window shows before its first frame is presented (the system fills it with this;
    // black when unset). The Windows platform only.
    public Color? BackgroundColor { get; init; }
    public GraphicsConfig? Graphics { get; init; }
    public UIConfig? UI { get; init; }
    public IApplication? Vtable { get; init; }
    public IPlatform? Platform { get; init; }
    public IAudioDriver? AudioBackend { get; init; }
    public string? AssetPath { get; init; } = null;
    public string TextShader { get; init; } = "text";
    public bool HotReload { get; init; } = true;
    public Assembly? ResourceAssembly { get; init; }
    public bool IsTablet { get; init; }
}
