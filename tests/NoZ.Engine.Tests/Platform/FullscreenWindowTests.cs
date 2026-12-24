//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The Windows platform's full screen (src/NoZ.Windows) with a real window, on a
//  desktop of the test's own (CreateDesktop): its windows are shown, sized and maximized as any,
//  and nobody sees them, so nothing covers the screen of whoever works on this PC and no focus
//  is taken. Windows only.
//

using System.Runtime.InteropServices;
using NoZ.Platform;
using NoZ.Platform.Windows;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Engine.Tests;

public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "the Windows platform's window";
    }
}

[Collection("Alone")]
public class FullscreenWindowTests(ITestOutputHelper output)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public override readonly string ToString() => $"{Left},{Top} {Right - Left}x{Bottom - Top}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktopW(string name, nint device, nint mode, uint flags, uint access, nint security);
    [DllImport("user32.dll")] private static extern int CloseDesktop(nint desktop);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern int GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern int GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern int ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern int IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern int IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern int SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int PostMessageW(nint window, uint message, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    // Runs on a thread of the hidden desktop: a platform's window belongs to the thread and the
    // desktop that made it.
    private static void OnOwnDesktop(Action test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            const uint all = 0x10000000;    // GENERIC_ALL
            var desktop = CreateDesktopW($"noz-test-{Environment.ProcessId}", 0, 0, 0, all, 0);
            try
            {
                Assert.True(desktop != 0, $"CreateDesktop: error {Marshal.GetLastWin32Error()}");
                Assert.True(SetThreadDesktop(desktop) != 0, $"SetThreadDesktop: error {Marshal.GetLastWin32Error()}");
                test();
            }
            catch (Exception e) { failed = e; }
            finally { if (desktop != 0) CloseDesktop(desktop); }
        });
        thread.Start();
        thread.Join();
        if (failed != null) throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    private sealed class Window : IDisposable
    {
        public readonly WindowsPlatform Platform = new();
        public readonly List<PlatformEvent> Events = [];

        public Window(PlatformConfig config)
        {
            Platform.OnEvent += Events.Add;
            Platform.Init(config);
            Poll();
            Events.Clear();
        }

        public nint Handle => Platform.WindowHandle;
        public Rect At { get { GetWindowRect(Handle, out var r); return r; } }
        public void Poll() { for (var i = 0; i < 3; i++) Platform.PollEvents(); }

        public MonitorInfo Display
        {
            get
            {
                var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
                GetMonitorInfoW(MonitorFromWindow(Handle, 2), ref info);
                return info;
            }
        }

        public void Dispose() => Platform.Shutdown();
    }

    private static PlatformConfig Config(int x = 100, int y = 120, bool fullscreen = false, bool hidden = false) =>
        new() { Title = "NoZ test", X = x, Y = y, Width = 640, Height = 360, MinWidth = 320, MinHeight = 240, Fullscreen = fullscreen, Hidden = hidden, Gamepads = false };

    private static void Covers(Window w)
    {
        Assert.True(w.Platform.IsFullscreen);
        Assert.Equal(w.Display.Monitor, w.At);
        Assert.Equal(new Vector2Int(w.At.Right - w.At.Left, w.At.Bottom - w.At.Top), w.Platform.WindowSize);
    }

    [WindowsFact]
    public void ItCoversItsDisplayAndGivesTheWindowBack() => OnOwnDesktop(() =>
    {
        using var w = new Window(Config());
        output.WriteLine($"display {w.Display.Monitor}, window {w.At}, foreground {(GetForegroundWindow() == w.Handle ? "ours" : "not ours")}");
        var (at, place, size) = (w.At, w.Platform.WindowPosition, w.Platform.WindowSize);
        Assert.Equal(new Vector2Int(640, 360), size);

        for (var i = 0; i < 3; i++)
        {
            w.Events.Clear();
            w.Platform.SetFullscreen(true);
            Covers(w);
            // Saved meanwhile: the window's.
            Assert.Equal(place, w.Platform.WindowedPosition);
            Assert.Equal(size, w.Platform.WindowedSize);
            w.Poll();
            Covers(w);
            Assert.Single(w.Events, e => e.Type == PlatformEventType.WindowResize);     // sized once
            Assert.DoesNotContain(w.Events, e => e.Type == PlatformEventType.WindowUnfocus);

            w.Events.Clear();
            w.Platform.SetFullscreen(false);
            w.Poll();
            Assert.False(w.Platform.IsFullscreen);
            Assert.Equal(at, w.At);
            Assert.Equal(size, w.Platform.WindowSize);
            Assert.Equal(place, w.Platform.WindowedPosition);
            Assert.Single(w.Events, e => e.Type == PlatformEventType.WindowResize);
            Assert.DoesNotContain(w.Events, e => e.Type == PlatformEventType.WindowUnfocus);
            Assert.True(IsWindowVisible(w.Handle) != 0);
        }
    });

    [WindowsFact]
    public void AMaximizedWindowComesBackMaximized() => OnOwnDesktop(() =>
    {
        const int maximize = 3, restore = 9;
        using var w = new Window(Config());
        var normal = w.At;
        ShowWindow(w.Handle, maximize);
        w.Poll();
        Assert.True(IsZoomed(w.Handle) != 0);
        var maximized = w.At;

        w.Platform.SetFullscreen(true);
        w.Poll();
        Covers(w);
        w.Platform.SetFullscreen(false);
        w.Poll();
        Assert.True(IsZoomed(w.Handle) != 0);
        Assert.Equal(maximized, w.At);
        ShowWindow(w.Handle, restore);
        w.Poll();
        Assert.Equal(normal, w.At);
    });

    [WindowsFact]
    public void ItStartsFullScreenAndGoesBackToTheRememberedWindow() => OnOwnDesktop(() =>
    {
        using var w = new Window(Config(fullscreen: true));
        Covers(w);
        Assert.True(IsWindowVisible(w.Handle) != 0);
        Assert.Equal(new Vector2Int(100, 120), w.Platform.WindowedPosition);
        Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowedSize);
        w.Platform.SetFullscreen(false);
        w.Poll();
        Assert.True(IsWindowVisible(w.Handle) != 0);
        Assert.Equal(new Vector2Int(100, 120), w.Platform.WindowPosition);
        Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowSize);
    });

    [WindowsFact]
    public void AHiddenWindowStaysHidden() => OnOwnDesktop(() =>
    {
        using var w = new Window(Config(hidden: true));
        w.Platform.SetFullscreen(true);
        w.Poll();
        Covers(w);
        w.Platform.SetFullscreen(false);
        w.Poll();
        Assert.True(IsWindowVisible(w.Handle) == 0);
        Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowSize);
    });

    // Something moved or sized it (Win+Shift+an arrow, a display's new resolution): it covers
    // the display it is on again.
    [WindowsFact]
    public void MovedFromOutsideItCoversItsDisplayAgain() => OnOwnDesktop(() =>
    {
        const uint noZOrder = 0x4, noActivate = 0x10, displayChange = 0x7E;
        using var w = new Window(Config());
        w.Platform.SetFullscreen(true);
        w.Poll();
        SetWindowPos(w.Handle, 0, w.At.Left + 200, w.At.Top + 100, 900, 700, noZOrder | noActivate);
        w.Poll();
        Covers(w);
        PostMessageW(w.Handle, displayChange, 32, 0);
        w.Poll();
        Covers(w);
        Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowedSize);
    });

    // A place on a display that is gone since: the middle of one that is there.
    [WindowsFact]
    public void ARememberedPlaceOnNoDisplayIsBroughtBack() => OnOwnDesktop(() =>
    {
        foreach (var (x, y) in new[] { (60000, 200), (-60000, 200), (200, 60000), (-32000, -32000) })
        {
            using var w = new Window(Config(x, y, hidden: true));      // (showing one on an unseen desktop takes the system 2 s)
            var work = w.Display.Work;
            output.WriteLine($"{x},{y} -> {w.At}");
            Assert.InRange(w.At.Left, work.Left, work.Right - 640);
            Assert.InRange(w.At.Top, work.Top, work.Bottom - 360);
            Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowSize);
        }
    });

    // Alt+Enter as the window hears it (WM_SYSKEYDOWN and WM_SYSCHAR, a repeat with bit 30):
    // the keys, the repeats marked, and nothing typed.
    [WindowsFact]
    public void AltEnterComesAsKeysWithItsRepeatsMarked() => OnOwnDesktop(() =>
    {
        const uint sysKeyDown = 0x104, sysKeyUp = 0x105, keyUp = 0x101;
        const nint alt = 0x38 << 16, enter = 0x1C << 16, context = 1 << 29, held = 1 << 30;
        using var w = new Window(Config());
        w.Events.Clear();
        PostMessageW(w.Handle, sysKeyDown, 0x12, alt | context | 1);
        PostMessageW(w.Handle, sysKeyDown, 0x0D, enter | context | 1);
        PostMessageW(w.Handle, sysKeyDown, 0x0D, enter | context | held | 1);
        PostMessageW(w.Handle, sysKeyUp, 0x0D, enter | context | held | 1);
        PostMessageW(w.Handle, keyUp, 0x12, alt | held | 1);
        w.Poll();
        var keys = w.Events.Where(e => e.Type is PlatformEventType.KeyDown or PlatformEventType.KeyUp or PlatformEventType.TextInput)
            .Select(e => (e.Type, e.KeyCode, e.KeyRepeat)).ToList();
        Assert.Equal(
        [
            (PlatformEventType.KeyDown, InputCode.KeyLeftAlt, false),
            (PlatformEventType.KeyDown, InputCode.KeyEnter, false),
            (PlatformEventType.KeyDown, InputCode.KeyEnter, true),
            (PlatformEventType.KeyUp, InputCode.KeyEnter, false),
            (PlatformEventType.KeyUp, InputCode.KeyLeftAlt, false),
        ], keys);
    });

    // Switching allocates nothing once the window is up.
    [WindowsFact]
    public void SwitchingAllocatesNothing() => OnOwnDesktop(() =>
    {
        using var w = new Window(Config());
        w.Platform.SetFullscreen(true);
        w.Poll();
        w.Platform.SetFullscreen(false);
        w.Poll();
        w.Events.Clear();
        w.Events.EnsureCapacity(64);
        var before = GC.GetAllocatedBytesForCurrentThread();
        w.Platform.SetFullscreen(true);
        w.Platform.PollEvents();
        w.Platform.SetFullscreen(false);
        w.Platform.PollEvents();
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    });

    // What is saved while it is minimized is where it was.
    [WindowsFact]
    public void AMinimizedWindowKeepsItsPlace() => OnOwnDesktop(() =>
    {
        const int minimize = 6;
        using var w = new Window(Config());
        var place = w.Platform.WindowedPosition;
        ShowWindow(w.Handle, minimize);
        w.Poll();
        Assert.Equal(place, w.Platform.WindowedPosition);
        Assert.Equal(new Vector2Int(640, 360), w.Platform.WindowedSize);
    });
}
