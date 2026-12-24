//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The desktop platform on Windows, written against the system itself: one window, its
//  messages, and what the engine asks of the system besides. This file is the window and the
//  loop; keys, text and the mouse (relative mode included) are in WindowsPlatform.Input.cs,
//  background windows in WindowsPlatform.Background.cs, a window opened where it was in
//  WindowsPlatform.Place.cs, controllers in
//  WindowsPlatform.Gamepad.cs, the clipboard, the cursor and files in WindowsPlatform.System.cs.
//
//  The window's procedure only notes what happened: each message becomes an event in a
//  preallocated list, and PollEvents hands the list to the engine once the messages are read,
//  so the engine hears of them in order and nothing it throws goes through the system's code.
//  The one time the engine is called from inside the procedure is while the system holds the
//  thread in a loop of its own (a window being moved or sized, its menu open): frames are then
//  drawn from a timer (SetResizeCallback).
//
//  Sizes and positions are pixels of the client area (the process is per-monitor DPI aware):
//  the size is what is drawn into, the position is where its first pixel is on the desktop.
//  DisplayScale is the display's scale (1.5 at 150%).
//

using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform : IPlatform
{
    private const string ClassName = "NoZWindow";
    private const nuint HeldTimer = 1;

    private static WindowsPlatform? _instance;

    private nint _window;
    private nint _module;
    private uint _style, _exStyle;
    private int _minWidth, _minHeight;
    private bool _erased;
    // The window class's fill (PlatformConfig.BackgroundColor), or the stock black.
    private nint _backgroundBrush;

    private Action? _resizeCallback;
    private Action? _beforeQuit;
    private Func<bool>? _wantsToQuit;
    private bool _quitAsked;
    // A quit no application keeps from happening: a signal's (Ctrl+C, the console closing), or WM_QUIT.
    private volatile bool _quitForced;
    private PosixSignalRegistration[]? _signals;

    // What the procedure noted since the engine was last told.
    private readonly List<PlatformEvent> _events = new(256);

    // The system's own loop (a move, a resize, a menu) and the frames drawn inside it.
    private int _held;
    private bool _drawing;

    // The size a placement is after, while it is being made: the system may ask for the frame
    // of another scale before the window has that size.
    private Vector2Int _wanted;
    private bool _placing;

    // The window before it went full screen: the system's placement (put back as it was,
    // maximized or not) and its client area's place and size (what is saved meanwhile).
    private WindowPlacement _windowed;
    private Vector2Int _windowedAt, _windowedSize;
    // Going to or from full screen: the sizes on the way are not said, only the one it ends at.
    private bool _switching;
    // The full screen window may have been moved off its display's edges: seen to in PollEvents.
    private bool _coverAgain;

    public Vector2Int WindowSize { get; private set; }
    public bool IsFullscreen { get; private set; }
    public nint WindowHandle => _window;
    public float DisplayScale => _window != 0 ? GetDpiForWindow(_window) / 96f : 1f;
    // A minimized window is nowhere (at -32000): where it was before, as far as anybody asked.
    public Vector2Int WindowedPosition
    {
        get
        {
            if (IsFullscreen) return _windowedAt;
            if (_window == 0 || IsIconic(_window) == 0) _placeSeen = WindowPosition;
            return _placeSeen;
        }
    }
    private Vector2Int _placeSeen;
    public Vector2Int WindowedSize => IsFullscreen ? _windowedSize : WindowSize;

    public event Action<PlatformEvent>? OnEvent;

    public Vector2Int WindowPosition
    {
        get
        {
            if (_window == 0) return Vector2Int.Zero;
            var origin = default(WinPoint);
            ClientToScreen(_window, &origin);
            return new Vector2Int(origin.X, origin.Y);
        }
    }

    public INetTransport? CreateUdpTransport(in NetAddress bind) => new UdpTransport(bind);

    public void Init(PlatformConfig config)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The Windows platform runs on Windows only.");

        // Every display at its own scale, and told when the window goes from one to another.
        // Refused when the program's manifest has already said (it then stands).
        try { SetProcessDpiAwarenessContext(DpiPerMonitorV2); }
        catch (EntryPointNotFoundException) { }

        // Thread.Sleep to the millisecond, which the frame limiter counts on.
        timeBeginPeriod(1);

        _beforeQuit = config.BeforeQuit;
        _wantsToQuit = config.WantsToQuit;
        _minWidth = config.MinWidth;
        _minHeight = config.MinHeight;
        _module = GetModuleHandleW(null);
        _instance = this;
        _background = config.Background;
        _realInput = config.Background && Environment.GetEnvironmentVariable("NOZ_REAL_INPUT") == "1";
        InitText();
        _cursorShown = LoadCursorW(0, IDC_ARROW);
        PrelinkImports();

        _style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN | WS_CLIPSIBLINGS;
        if (config.Resizable) _style |= WS_THICKFRAME | WS_MAXIMIZEBOX;
        // A background window can never be activated (WindowsPlatform.Background.cs).
        _exStyle = config.Background ? WS_EX_NOACTIVATE : 0;

        fixed (char* className = ClassName)
        fixed (char* title = config.Title)
        {
            // The program's own icon (the one a .NET program with an ApplicationIcon is given
            // is number 32512), large for the task bar and small for the title bar.
            var windowClass = new WndClassEx
            {
                Size = (uint)sizeof(WndClassEx),
                Style = CS_OWNDC,
                Procedure = &Procedure,
                Instance = _module,
                Icon = LoadImageW(_module, 32512, IMAGE_ICON, 0, 0, LR_DEFAULTSIZE | LR_SHARED),
                SmallIcon = LoadImageW(_module, 32512, IMAGE_ICON, GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_SHARED),
                Background = _backgroundBrush = config.BackgroundColor is { } fill ? CreateSolidBrush(ColorRef(fill)) : GetStockObject(BlackBrush),
                ClassName = className,
            };
            if (RegisterClassExW(&windowClass) == 0)
                throw new Exception($"The window's class could not be registered (error {Marshal.GetLastSystemError()}).");

            // Made hidden, wherever the system would put it, and shown once it is where and as
            // large as it was asked to be.
            _window = CreateWindowExW(_exStyle, className, title, _style, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT, 0, 0, _module, 0);
            if (_window == 0)
                throw new Exception($"The window could not be made (error {Marshal.GetLastSystemError()}).");
        }

        if (config.DarkCaption)
            SetCaption(_window, config.CaptionColor);

        // No input method composes for the window until a text field is typed into
        // (ShowTextbox): its keys are the game's.
        SetTextEntry(false);
        // Where it was last time if it can be (WindowsPlatform.Place.cs), else as asked.
        var restored = config.Place is { } place && Restore(place);
        if (!restored)
        {
            Place(config.X, config.Y, config.Width, config.Height);
            // A place kept from a display that is gone since: the middle of one that is there.
            if (!IsTitleBarInReach())
                Place(PlatformConfig.WindowPositionCentered, PlatformConfig.WindowPositionCentered, config.Width, config.Height);
        }

        // Full screen from the start: over the display the placed window is on, before it is
        // first shown (it never shows framed first); leaving it gives back the placed window.
        if (config.Fullscreen) SetFullscreen(true);

        // The sizes it went through on the way are no news to anyone.
        _events.Clear();
        if (config.Background)
            ShowInBackground(show: !config.Hidden);
        else if (!config.Hidden)
            ShowInFront(maximized: restored && config.Place!.Value.Maximized && !config.Fullscreen);

        if (config.Gamepads)
            InitGamepads();

        // The cursor's test of where the mouse is, once now: its calls' first run sets them up
        // (a little memory under the JIT), so the first cursor change in play (the pad hiding
        // it) allocates nothing.
        _ = IsMouseOverClient();

        // Asked to end from a console (Ctrl+C, Ctrl+Break, the console closed, the session
        // ending), the application ends as it does when its window is closed.
        _signals =
        [
            PosixSignalRegistration.Create(PosixSignal.SIGINT, AskToQuit),
            PosixSignalRegistration.Create(PosixSignal.SIGQUIT, AskToQuit),
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, AskToQuit),
            PosixSignalRegistration.Create(PosixSignal.SIGHUP, AskToQuit),
        ];

        // NOZ_REAL_INPUT=1: a background window that hears the keyboard and mouse messages
        // posted to it as if it had focus (WindowsPlatform.Background.cs).
        if (_realInput)
            Note(PlatformEvent.Focus());

        NoZ.Log.Info($"Platform: Windows (Win32), window {WindowSize.X}x{WindowSize.Y} at {DisplayScale:0.##}x scale"
            + (IsFullscreen ? ", full screen" : "")
            + (config.Background ? _realInput ? ", background, real input" : ", background" : ""));
    }

    // The title bar dark, with the system's own buttons, from Windows 10 1809 (older, it stays as
    // it is); from Windows 11, the bar and the window's border in that colour, so that a strip of
    // the same colour at the top of the client area is one with the bar. Set before the window is
    // first shown, so it never shows light. What the system does not take is left out quietly.
    private static void SetCaption(nint window, Color? color)
    {
        int dark = 1;
        if (DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, &dark, sizeof(int));

        if (color is not { } c || Environment.OSVersion.Version.Build < 22000) return;

        var colorRef = ColorRef(c);
        DwmSetWindowAttribute(window, DWMWA_CAPTION_COLOR, &colorRef, sizeof(uint));
        DwmSetWindowAttribute(window, DWMWA_BORDER_COLOR, &colorRef, sizeof(uint));
    }

    // A COLORREF: 0x00BBGGRR.
    private static uint ColorRef(Color c)
    {
        static uint Byte(float v) => (uint)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
        return Byte(c.R) | (Byte(c.G) << 8) | (Byte(c.B) << 16);
    }

    // Every import bound now: a JIT-compiled run's first call of one allocates (its stub), which
    // would otherwise land in a frame the first time a key, button or relative mode uses it.
    // (Native AOT binds them as it compiles; there this is nothing.)
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Win32 is kept whole: its imports are called directly.")]
    private static void PrelinkImports()
    {
        if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported) return;
        foreach (var method in typeof(Win32).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
            try { Marshal.Prelink(method); }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
        }
    }

    // Shown, and in front with the focus: whoever starts a program wants it now. The system refuses that to
    // one whose starter isn't the foreground's (a terminal's shell that belongs to another process), unless
    // the last input was its own: an empty one, a mouse that moves by nothing, makes it so.
    private void ShowInFront(bool maximized)
    {
        ShowWindow(_window, maximized ? SW_SHOWMAXIMIZED : SW_SHOW);
        if (maximized) ReadClientSize();
        if (GetForegroundWindow() == _window) return;

        const int inputSize = 40;       // INPUT, 64 bit; all zero: INPUT_MOUSE, no flags
        var nothing = stackalloc byte[inputSize];
        new Span<byte>(nothing, inputSize).Clear();
        SendInput(1, nothing, inputSize);
        SetForegroundWindow(_window);
        if (GetForegroundWindow() != _window)
            NoZ.Log.Info("The system kept another window in front of this one");
    }

    // On the runtime's own thread for signals: a message may be posted from any thread.
    private static void AskToQuit(PosixSignalContext context)
    {
        context.Cancel = true;
        if (_instance is not { _window: not 0 } platform) return;
        platform._quitForced = true;
        PostMessageW(platform._window, WM_CLOSE, 0, 0);
    }

    public void Shutdown()
    {
        if (_signals != null)
        {
            foreach (var signal in _signals) signal.Dispose();
            _signals = null;
        }

        _resizeCallback = null;
        ShutdownGamepads();
        if (_window != 0)
        {
            ReleaseRelativeMouse();
            KillTimer(_window, HeldTimer);
            DestroyWindow(_window);
            _window = 0;
        }

        fixed (char* className = ClassName) UnregisterClassW(className, _module);
        // (Deleting the stock black brush is harmless: the system ignores it.)
        if (_backgroundBrush != 0) DeleteObject(_backgroundBrush);
        _backgroundBrush = 0;
        _instance = null;
        timeEndPeriod(1);
    }

    // ------------------------------------------------------------ the loop

    public bool PollEvents()
    {
        Msg message;
        while (PeekMessageW(&message, 0, 0, 0, PM_REMOVE) != 0)
        {
            if (message.Message == WM_QUIT)
            {
                _quitAsked = _quitForced = true;
                continue;
            }

            // The keys as text (WM_CHAR, with dead keys and AltGr worked out by the layout),
            // then the message to the window's procedure.
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }

        if (_coverAgain) CoverDisplayAgain();
        UpdateRelativeMouse();
        PollGamepads();
        Deliver();
        TrackForeground();

        if (_quitAsked)
        {
            _quitAsked = false;
            // (The window closed or Alt+F4: the application may keep running, its WantsToQuit
            // answering no.)
            if (!_quitForced && _wantsToQuit?.Invoke() == false) return true;
            BeforeQuit();
            return false;
        }

        return true;
    }

    // Once: a shutdown of the system says it before the loop does.
    private void BeforeQuit()
    {
        var before = _beforeQuit;
        _beforeQuit = null;
        before?.Invoke();
    }

    // The messages read and answered (the window moves, sizes, closes as asked) while the start
    // still initializes; what they mean stays noted for the next PollEvents.
    public void PumpMessages()
    {
        Msg message;
        while (PeekMessageW(&message, 0, 0, 0, PM_REMOVE) != 0)
        {
            if (message.Message == WM_QUIT)
            {
                _quitAsked = _quitForced = true;
                continue;
            }
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
    }

    private void Note(in PlatformEvent noted) => _events.Add(noted);

    // Hands the engine what was noted, in order. A handler may bring more (a window it sizes,
    // the mouse it lets go of): those go out in the same pass.
    private void Deliver()
    {
        FlushMouseMotion();
        for (var i = 0; i < _events.Count; i++)
            OnEvent?.Invoke(_events[i]);
        _events.Clear();
    }

    public void SwapBuffers()
    {
    }

    public void SetResizeCallback(Action? callback) => _resizeCallback = callback;

    public void RunLoop(Func<bool> frameCallback)
    {
        while (frameCallback())
            LimitFrameRate();
    }

    // VSync is the graphics driver's present mode.
    public void SetVSync(bool vsync)
    {
    }

    public void SetPowerMode(PowerMode mode)
    {
        var fps = mode switch
        {
            PowerMode.Conserve => 30,
            PowerMode.Balanced => 60,
            _ => 0
        };
        FrameLimiter.PowerModeFps = fps;
    }

    // PowerMode's cap and the player's frame cap (FrameLimiter): a precise wait between frames.
    private static void LimitFrameRate() => FrameLimiter.Wait();

    // A frame from inside the system's own loop, which does not return to PollEvents until the
    // window is let go of. What goes wrong in it is logged: nothing may be thrown through the
    // system's code.
    private void DrawWhileHeld()
    {
        if (_drawing || _resizeCallback == null) return;

        _drawing = true;
        try
        {
            Deliver();
            _resizeCallback();
        }
        catch (Exception e)
        {
            NoZ.Log.Error($"A frame drawn while the window was held failed: {e}");
        }
        finally
        {
            _drawing = false;
        }
    }

    // ------------------------------------------------------------ size and place

    // The window's rectangle around a client area of that size, at a display's scale, with the
    // client area's first pixel at 0,0: its left and top are how far the frame reaches before it.
    private WinRect FrameAround(int width, int height, uint dpi)
    {
        var frame = new WinRect { Right = width, Bottom = height };
        if (!IsFullscreen) AdjustWindowRectExForDpi(&frame, _style, 0, _exStyle, dpi);
        return frame;
    }

    private static WinRect WorkArea(nint monitor)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        GetMonitorInfoW(monitor, &info);
        return info.Work;
    }

    // Puts the client area there, at that size. A position that is
    // PlatformConfig.WindowPositionCentered is the middle of the display the window is on.
    // Twice at most: a move may take the window to a display of another scale, where the frame
    // around the same client area is another size.
    private void Place(int x, int y, int width, int height)
    {
        _wanted = new Vector2Int(width, height);
        _placing = true;
        try
        {
            for (var pass = 0; pass < 2; pass++)
            {
                var dpi = GetDpiForWindow(_window);
                var frame = FrameAround(width, height, dpi);
                var work = WorkArea(MonitorFromWindow(_window, MONITOR_DEFAULTTONEAREST));
                var left = x == PlatformConfig.WindowPositionCentered ? work.Left + (work.Width - frame.Width) / 2 : x + frame.Left;
                var top = y == PlatformConfig.WindowPositionCentered ? work.Top + (work.Height - frame.Height) / 2 : y + frame.Top;

                SetWindowPos(_window, 0, left, top, frame.Width, frame.Height, SWP_NOZORDER | SWP_NOACTIVATE);
                if (GetDpiForWindow(_window) == dpi) break;
            }
        }
        finally
        {
            _placing = false;
        }

        ReadClientSize();
    }

    // Whether some of the window's title bar, enough to take hold of, is on a display.
    private bool IsTitleBarInReach()
    {
        const int hold = 48;
        WinRect bar;
        if (GetWindowRect(_window, &bar) == 0) return true;
        bar.Bottom = WindowPosition.Y;
        if (bar.Width > 3 * hold)
        {
            bar.Left += hold;
            bar.Right -= hold;
        }
        return MonitorFromRect(&bar, MONITOR_DEFAULTTONULL) != 0;
    }

    private void ReadClientSize()
    {
        WinRect client;
        if (GetClientRect(_window, &client) != 0 && client.Right > 0 && client.Bottom > 0)
            WindowSize = new Vector2Int(client.Right, client.Bottom);
    }

    public void SetWindowSize(int width, int height)
    {
        if (_window == 0 || IsFullscreen) return;

        var frame = FrameAround(width, height, GetDpiForWindow(_window));
        SetWindowPos(_window, 0, 0, 0, frame.Width, frame.Height, SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
        ReadClientSize();
    }

    public void SetWindowPosition(int x, int y)
    {
        if (_window == 0 || IsFullscreen) return;
        Place(x, y, WindowSize.X, WindowSize.Y);
    }

    // Full screen is the window without its frame, as large as the display it is mostly on, at
    // that display's own resolution: the display's mode is left alone (no exclusive mode), the
    // desktop is still there behind it, so Alt+Tab is quick and overlays draw over it; the shell
    // puts the task bar below a window that covers its display while it is the foreground one.
    // Leaving it puts the window back where and as it was, maximized or not. The engine hears of
    // one change of size each way, and its swap chain is resized once, at the next frame.
    public void SetFullscreen(bool fullscreen)
    {
        if (_window == 0 || IsFullscreen == fullscreen) return;

        // No frame drawn from inside the size change: the engine is in the middle of a frame.
        var callback = _resizeCallback;
        _resizeCallback = null;
        _switching = true;
        var size = WindowSize;

        // A hidden window (one that starts full screen, before it is shown) stays hidden.
        const uint showNormal = 1;
        var visible = (GetWindowLongPtrW(_window, GWL_STYLE) & WS_VISIBLE) != 0 ? WS_VISIBLE : 0;

        const uint keep = SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED;
        if (fullscreen)
        {
            fixed (WindowPlacement* placement = &_windowed)
            {
                placement->Length = (uint)sizeof(WindowPlacement);
                GetWindowPlacement(_window, placement);
            }
            _windowedAt = WindowPosition;
            _windowedSize = WindowSize;

            IsFullscreen = true;
            SetWindowLongPtrW(_window, GWL_STYLE, unchecked((nint)(WS_POPUP | visible | WS_CLIPCHILDREN | WS_CLIPSIBLINGS)));
            CoverDisplay(keep);
        }
        else
        {
            IsFullscreen = false;
            SetWindowLongPtrW(_window, GWL_STYLE, (nint)(long)(_style | visible));

            // Back where it was and as it was, maximized if it was; a background window is put
            // back without being activated. A placement on a display since unplugged is moved
            // onto one that is there by the system. (_wanted: on its way it may cross to a
            // display of another scale, whose frame is then made around the size it is to have.)
            fixed (WindowPlacement* placement = &_windowed)
            {
                const uint hide = 0;
                if (visible == 0) placement->ShowCommand = hide;
                else if (placement->ShowCommand is hide or showNormal) placement->ShowCommand = _background ? SW_SHOWNOACTIVATE : showNormal;
                _wanted = _windowedSize;
                _placing = true;
                SetWindowPlacement(_window, placement);
                _placing = false;
            }

            SetWindowPos(_window, 0, 0, 0, 0, 0, keep | SWP_NOMOVE | SWP_NOSIZE);
        }

        _switching = false;
        _coverAgain = false;    // its own move and size
        ReadClientSize();
        if (WindowSize != size) Note(PlatformEvent.Resize(WindowSize.X, WindowSize.Y));
        ClipRelativeMouse();
        _resizeCallback = callback;
    }

    // The full screen window over the whole of the display it is mostly on (MonitorFromWindow:
    // the largest overlap; the nearest when it is on none), negative coordinates and all.
    private void CoverDisplay(uint flags)
    {
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (GetMonitorInfoW(MonitorFromWindow(_window, MONITOR_DEFAULTTONEAREST), &info) == 0) return;

        SetWindowPos(_window, 0, info.Monitor.Left, info.Monitor.Top, info.Monitor.Width, info.Monitor.Height, flags);
    }

    // Again once the messages that said so are read, when the displays changed under the window
    // (a resolution, a scale, one unplugged) or something moved it (Win+Shift+an arrow takes it to
    // another display at the size it had). Minimized it waits for the window to come back.
    private void CoverDisplayAgain()
    {
        if (IsFullscreen && IsIconic(_window) != 0) return;

        _coverAgain = false;
        if (IsFullscreen) CoverDisplay(SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE);
        _coverAgain = false;    // its own move and size
    }

    // ------------------------------------------------------------ the window's procedure

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Procedure(nint window, uint message, nuint wParam, nint lParam)
    {
        var platform = _instance;
        if (platform != null && platform.Handle(window, message, wParam, lParam, out var result)) return result;
        return DefWindowProcW(window, message, wParam, lParam);
    }

    // True when the message is answered with `result`; false leaves it to the system.
    private bool Handle(nint window, uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            case WM_CLOSE:
                _quitAsked = true;
                return true;

            // The system shuts down or the user signs out: the process may end as soon as this
            // returns, so what BeforeQuit does is done here, not in the loop.
            case WM_ENDSESSION:
                if (wParam == 0) return true;       // another program kept it from happening
                _quitAsked = _quitForced = true;
                BeforeQuit();
                return true;

            // The class fill (black, or PlatformConfig.BackgroundColor) once, before the first frame is shown; never again, or a window that is
            // being sized would flash between the system's fill and the frame.
            case WM_ERASEBKGND:
                if (!_erased)
                {
                    _erased = true;
                    return false;
                }
                result = 1;
                return true;

            case WM_PAINT:
                ValidateRect(window, null);
                return true;

            case WM_SIZE:
            {
                if (IsFullscreen) _coverAgain = true;

                // Minimized, the window has no client area; the size it comes back to is the
                // one it had, so nothing is said.
                if (wParam == SIZE_MINIMIZED) return true;

                int width = (int)(lParam & 0xFFFF), height = (int)((lParam >> 16) & 0xFFFF);
                if (width <= 0 || height <= 0 || (width == WindowSize.X && height == WindowSize.Y)) return true;

                WindowSize = new Vector2Int(width, height);
                if (_switching) return true;
                Note(PlatformEvent.Resize(width, height));
                ClipRelativeMouse();
                if (_held > 0) DrawWhileHeld();
                return true;
            }

            case WM_MOVE:
                if (IsFullscreen) _coverAgain = true;
                ClipRelativeMouse();
                return false;

            case WM_DEVICECHANGE:
                GamepadsChanged();
                return false;

            // A display's resolution or arrangement changed, or one was plugged in or out.
            case WM_DISPLAYCHANGE:
                if (IsFullscreen) _coverAgain = true;
                return false;

            case WM_GETMINMAXINFO:
            {
                if (IsFullscreen || _minWidth <= 0 || _minHeight <= 0) return false;

                var info = (MinMaxInfo*)lParam;
                var least = FrameAround(_minWidth, _minHeight, GetDpiForWindow(window));
                info->MinTrackSize = new WinPoint { X = least.Width, Y = least.Height };
                return true;
            }

            // The window is on a display of another scale now (it was dragged there, or the
            // display's setting changed). It keeps its pixels: the frame is the one the new scale
            // gives that client area, where the system suggests it be.
            case WM_DPICHANGED:
            {
                var suggested = (WinRect*)lParam;
                if (IsFullscreen)
                {
                    _coverAgain = true;
                    return true;
                }
                if (IsZoomed(window) != 0)
                {
                    SetWindowPos(window, 0, suggested->Left, suggested->Top, suggested->Width, suggested->Height, SWP_NOZORDER | SWP_NOACTIVATE);
                    return true;
                }

                var client = _placing ? _wanted : WindowSize;
                var frame = FrameAround(client.X, client.Y, (uint)(wParam & 0xFFFF));
                SetWindowPos(window, 0, suggested->Left, suggested->Top, frame.Width, frame.Height, SWP_NOZORDER | SWP_NOACTIVATE);
                return true;
            }

            // Asked, while the window is dragged towards such a display, what size it will be
            // there: the same answer, so that the outline dragged is the right one.
            case WM_GETDPISCALEDSIZE:
            {
                if (IsFullscreen || IsZoomed(window) != 0) return false;

                var frame = FrameAround(WindowSize.X, WindowSize.Y, (uint)wParam);
                *(WinSize*)lParam = new WinSize { Width = frame.Width, Height = frame.Height };
                result = 1;
                return true;
            }

            // The system keeps the thread until the window is let go of, or its menu is closed:
            // frames are drawn from a timer meanwhile.
            case WM_ENTERSIZEMOVE:
            case WM_ENTERMENULOOP:
                if (_held++ == 0) SetTimer(window, HeldTimer, USER_TIMER_MINIMUM, 0);
                return true;

            case WM_EXITSIZEMOVE:
            case WM_EXITMENULOOP:
                if (--_held <= 0)
                {
                    _held = 0;
                    KillTimer(window, HeldTimer);
                }
                return true;

            case WM_TIMER:
                if (wParam != HeldTimer) return false;
                DrawWhileHeld();
                return true;

            // The Alt key alone, F10 and Alt with a letter would open the window's menu and hold
            // the thread there, with a beep for a letter no menu has: those keys are the game's.
            case WM_SYSCOMMAND:
                return (wParam & 0xFFF0) == SC_KEYMENU;

            case WM_SETFOCUS:
                // A background window that got focus anyway gives it back (TrackForeground), so
                // the application is not told it has it.
                if (!_background)
                    Note(PlatformEvent.Focus());
                return true;

            case WM_KILLFOCUS:
                SetRelativeMouseMode(false);
                SetMouseCapture(false);
                LetGoOfMouse();
                Note(PlatformEvent.Unfocus());
                return true;

            case WM_ACTIVATE:
                // Windows lets go of a clipped cursor when another window is activated; it is
                // clipped again when ours is (UpdateRelativeMouse).
                if ((wParam & 0xFFFF) == WA_INACTIVE) UnclipRelativeMouse();
                return false;

            case WM_SETCURSOR:
                if (LowSigned(lParam) != HTCLIENT) return false;
                Win32.SetCursor(_relativeGrabbed ? 0 : _cursorShown);
                result = 1;
                return true;
        }

        return HandleInput(window, message, wParam, lParam, out result);
    }
}
