//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using NoZ.Platform;

namespace NoZ;

public class NullPlatform : IPlatform
{
    private Vector2Int _windowSize;
    private bool _running = true;
    private string? _clipboard;

    public NullPlatform(int width = 1280, int height = 720)
    {
        _windowSize = new Vector2Int(width, height);
    }

    public Vector2Int WindowSize => _windowSize;
    public Vector2Int WindowPosition => Vector2Int.Zero;
    public float DisplayScale => 1.0f;
    public bool IsMouseInWindow => false;
    public bool IsMouseCaptured => false;
    public bool IsTextboxVisible => false;
    public bool IsFullscreen { get; private set; }
    public nint WindowHandle => 0;

    public event Action<PlatformEvent>? OnEvent { add { } remove { } }

    public void Init(PlatformConfig config) { }
    public void Shutdown() { }

    public bool PollEvents() => _running;
    public void RequestQuit() => _running = false;

    public void SwapBuffers() { }

    public void SetWindowSize(int width, int height) => _windowSize = new(width, height);
    public void SetWindowPosition(int x, int y) { }
    public void SetResizeCallback(Action? callback) { }

    public void ShowTextbox(Rect rect, string text, NativeTextboxStyle style) { }
    public void HideTextbox() { }
    public void UpdateTextboxRect(Rect rect, int fontSize) { }
    public bool UpdateTextboxText(ref string text) => false;

    public void SetClipboardText(string text) => _clipboard = text;
    public string? GetClipboardText() => _clipboard;

    public void SetMouseCapture(bool enabled) { }
    public void SetCursor(SystemCursor cursor) { }
    public void SetFullscreen(bool fullscreen) => IsFullscreen = fullscreen;
    public void SetVSync(bool vsync) { }

    public nint GetGraphicsProcAddress(string name) => 0;

    // Reads from the library folder when it is there, as the desktop does, so a build that
    // does not embed its assets still finds them.
    public Stream? OpenAssetStream(AssetType type, string name, string extension, string? libraryPath = null)
    {
        var typeName = Asset.GetDef(type)?.Name.ToLowerInvariant() ?? type.ToString().ToLowerInvariant();
        var fileName = string.IsNullOrEmpty(extension) ? name : name + extension;
        var fullPath = Path.Combine(libraryPath ?? Application.AssetPath, typeName, fileName);
        return File.Exists(fullPath) ? File.OpenRead(fullPath) : null;
    }

    public Stream? LoadPersistentData(string name, string? appName = null) => null;
    public void SavePersistentData(string name, Stream data, string? appName = null) { }

    public void Log(string message) => Console.Error.WriteLine(message);
    public void OpenURL(string url) { }
}
