//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using static NoZ.Platform.Apple.ObjC;

namespace NoZ.Platform.MacOS;

// The desktop platform on a Mac, on AppKit itself: the application, one window, a view of ours
// on a Metal layer (IMetalPlatform), and what a game asks of the system besides. This file is
// the application, the window and the loop; the keyboard, the mouse and text are in
// MacPlatform.Input.cs, the pasteboard, the cursor, files and links in MacPlatform.System.cs,
// the AppKit names in MacPlatform.Selectors.cs.
//
// Everything of AppKit is done on the thread the program started on, which is the one the
// engine's loop runs on. The application is not handed the thread (no [NSApp run]): each frame
// PollEvents takes the events that are waiting and sends each on its way, and the methods of our
// view and delegates only note what happened, as events in a list, which PollEvents then hands
// the engine in order. While the system holds the thread in a loop of its own (a window being
// sized, a menu open), frames are drawn from a timer that runs in that loop too.
//
// A Mac counts in points, of which a Retina display has two pixels each. The window is made,
// sized and placed in points (PlatformConfig's size and position, the smallest
// size, SetWindowSize); WindowSize is what is drawn into, in pixels, which is what the Metal
// driver sizes its drawable to. Positions are the content's top left corner, counted from the
// top left of the first display, downwards.
//
// A background window (PlatformConfig.Background, --background) is an accessory app's (no Dock
// icon, no menu bar), is put behind the other windows without the app being activated, can't
// become the key window (NoZWindow), refuses relative mouse mode and never tells the engine it
// has focus. It still draws.
public unsafe partial class MacPlatform : IPlatform, IMetalPlatform
{
    private const nuint StyleTitled = 1, StyleClosable = 2, StyleMiniaturizable = 4, StyleResizable = 8;
    private const nuint BackingBuffered = 2;
    private const nuint FullScreenPrimary = 1 << 7;
    private const nuint TrackEnteredAndExited = 0x01, TrackMoved = 0x02, TrackActiveAlways = 0x80, TrackInVisibleRect = 0x200;
    private const nint ActivationRegular = 0, ActivationAccessory = 1;
    private const nint TerminateCancel = 0;
    private const nint TabbingDisallowed = 2;

    private static MacPlatform? s_instance;

    private nint _app, _window, _view, _layer, _appDelegate, _windowDelegate, _timer;
    private double _scale = 1.0;
    private bool _background;

    private Action? _resizeCallback;
    private Action? _beforeQuit;
    private volatile bool _quitAsked;
    private PosixSignalRegistration[]? _signals;

    // What our methods noted since the engine was last told.
    private readonly List<PlatformEvent> _events = new(256);

    // An event is on its way through AppKit, which may keep the thread (a window held, a menu
    // open); and a frame is being drawn from inside that.
    private bool _sending;
    private bool _drawing;

    // Full screen as it is (_fullscreen), as it is wanted (what IsFullscreen says: asked, or the
    // system's own doing), a change on its way, and whether the wanted one is ours (asked while a
    // change was on its way: made once that one is over). The window's place and size (points)
    // before it went full screen, which is what is saved meanwhile.
    private bool _fullscreen, _fullscreenWanted, _fullscreenChanging, _fullscreenAsked;
    private Vector2Int _windowedAt, _windowedSize;

    public Vector2Int WindowSize { get; private set; }
    public float DisplayScale => (float)_scale;

    // The refresh rate of the window's screen (NSScreen.maximumFramesPerSecond: 60, or 120 on a
    // ProMotion display); 0 before there is a window.
    public float DisplayRefreshRate
    {
        get
        {
            if (_window == 0) return 0f;
            var screen = Get(_window, Names.screen);
            if (screen == 0) return 0f;
            var fps = (long)Number(screen, Names.maximumFramesPerSecond);
            return fps > 1 ? fps : 0f;
        }
    }
    public bool IsFullscreen => _fullscreenWanted;
    public Vector2Int WindowedPosition => _fullscreen || _fullscreenChanging ? _windowedAt : WindowPosition;
    public Vector2Int WindowedSize => _fullscreen || _fullscreenChanging ? _windowedSize : ContentSize;

    // What a graphics driver that asks a platform for "its window" draws into on a Mac: the
    // view's Metal layer.
    public nint WindowHandle => _layer;

    public event Action<PlatformEvent>? OnEvent;

    public void Init(PlatformConfig config)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException("The macOS platform runs on a Mac only.");

        _beforeQuit = config.BeforeQuit;
        _background = config.Background;
        s_instance = this;

        var pool = PoolPush();
        try
        {
            Names.Load();

            // Nothing here is restored by macOS, and asking would hold the program: a crash soon
            // after a start would put the next start behind a modal "reopen windows?". Registered
            // for this process only, quietly.
            var ignored = Get(Names.NSNumber, Names.numberWithBool, (nint)1);
            Set(Get(Names.NSUserDefaults, Names.standardUserDefaults), Names.registerDefaults,
                Get(Names.NSDictionary, Names.dictionaryWithObjectForKey, ignored, Text("ApplePersistenceIgnoreStateQuietly")));

            // The application: one with a window, a place in the Dock and a menu; a background
            // one is an accessory, with neither the Dock nor the menu bar.
            _app = Get(Names.NSApplication, Names.sharedApplication);
            Set(_app, Names.setActivationPolicy, _background ? ActivationAccessory : ActivationRegular);
            _appDelegate = New(Classes.AppDelegate);
            Set(_app, Names.setDelegate, _appDelegate);
            MakeMenu(config.Title);

            // The window, its content in points, and our view as all of its content, drawn
            // through a Metal layer of its own.
            var style = StyleTitled | StyleClosable | StyleMiniaturizable | (config.Resizable ? StyleResizable : 0);
            var content = new NSRect(0, 0, Math.Max(1, config.Width), Math.Max(1, config.Height));
            _window = InitWindow(Alloc(Classes.Window), Names.initWithContentRect, content, style, BackingBuffered, false);
            if (_window == 0) throw new Exception("The window could not be made.");

            Set(_window, Names.setReleasedWhenClosed, false);
            Set(_window, Names.setTitle, Text(config.Title));
            Set(_window, Names.setCollectionBehavior, FullScreenPrimary);
            Set(_window, Names.setTabbingMode, TabbingDisallowed);
            Set(_window, Names.setAcceptsMouseMovedEvents, true);

            // A dark title bar whatever the system's appearance (NSAppearanceNameDarkAqua, whose
            // value is its name). The bar's colour is the system's: CaptionColor is Windows' only.
            if (config.DarkCaption)
                Set(_window, Names.setAppearance, Get(Names.NSAppearance, Names.appearanceNamed, Text("NSAppearanceNameDarkAqua")));
            if (config.MinWidth > 0 && config.MinHeight > 0)
                Set(_window, Names.setContentMinSize, new NSSize { Width = config.MinWidth, Height = config.MinHeight });

            _windowDelegate = New(Classes.WindowDelegate);
            Set(_window, Names.setDelegate, _windowDelegate);

            _view = Get(Alloc(Classes.View), Names.initWithFrame, content);
            _layer = Retain(Get(Names.CAMetalLayer, Names.layer));
            Set(_layer, Names.setOpaque, true);
            Set(_view, Names.setLayer, _layer);
            Set(_view, Names.setWantsLayer, true);

            // The mouse is followed over the whole view, whether or not the window is the one
            // being typed into.
            var tracking = InitTrackingArea(Alloc(Names.NSTrackingArea), Names.initWithRect, default,
                TrackEnteredAndExited | TrackMoved | TrackActiveAlways | TrackInVisibleRect, _view, 0);
            Set(_view, Names.addTrackingArea, tracking);
            Release(tracking);

            Set(_window, Names.setContentView, _view);
            Get(_window, Names.makeFirstResponder, _view);

            var placed = config.X != PlatformConfig.WindowPositionCentered || config.Y != PlatformConfig.WindowPositionCentered;
            Set(_window, Names.center);
            if (placed)
            {
                // A place kept from a display that is gone since: the middle of one that is there.
                SetWindowPosition(config.X, config.Y);
                if (!IsTitleBarInReach()) Set(_window, Names.center);
            }

            ReadSize();
            _events.Clear();

            // The application counts as started (its menu is up, it is in the Dock) without being
            // given the thread.
            Set(_app, Names.finishLaunching);

            if (config.Hidden)
            {
            }
            else if (_background)
            {
                // Behind every other window, the application not activated.
                Set(_window, Names.orderBack, (nint)0);
            }
            else
            {
                Set(_window, Names.makeKeyAndOrderFront, (nint)0);
                Set(_app, Names.activateIgnoringOtherApps, true);
            }

            // Full screen from the start: the system's, once the window is on screen (it takes
            // the better part of a second; the window is there meanwhile).
            if (config.Fullscreen && !config.Hidden) SetFullscreen(true);

            // Frames while the system holds the thread: a timer that runs in every mode of the
            // thread's run loop, the ones a window being sized and an open menu run in too.
            _timer = Retain(Timer(Names.NSTimer, Names.timerWithTimeInterval, 1.0 / 60.0, _windowDelegate, Names.nozTick, 0, true));
            Set(Get(Names.NSRunLoop, Names.currentRunLoop), Names.addTimerForMode, _timer, Text("kCFRunLoopCommonModes"));
        }
        finally
        {
            PoolPop(pool);
        }

        // Asked to end by a signal (`kill`, mac.sh stop, a session logging out), the application
        // ends as it does when its window is closed or its menu says Quit, so what a game saves
        // as it quits is saved.
        _signals =
        [
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, AskToQuit),
            PosixSignalRegistration.Create(PosixSignal.SIGINT, AskToQuit),
            PosixSignalRegistration.Create(PosixSignal.SIGHUP, AskToQuit),
        ];

        // Bound now, so the first grab of the mouse in play doesn't load the import.
        CGAssociateMouseAndMouseCursorPosition(1);

        NoZ.Log.Info($"Platform: macOS (AppKit), window {WindowSize.X}x{WindowSize.Y} px at scale {_scale:0.##}{(_fullscreenWanted ? ", going full screen" : "")}{(_background ? ", background" : "")}");
    }

    // On the runtime's own thread for signals: the loop sees the word at its next frame.
    private static void AskToQuit(PosixSignalContext context)
    {
        context.Cancel = true;
        if (s_instance is { } platform) platform._quitAsked = true;
    }

    // The least menu an application on a Mac has: its own, with Hide and Quit, and a Window menu
    // with Minimize and full screen. Quit asks the application to end, which it answers by ending
    // the engine's loop (ApplicationShouldTerminate).
    private void MakeMenu(string name)
    {
        var bar = New(Names.NSMenu);

        var appItem = New(Names.NSMenuItem);
        var appMenu = New(Names.NSMenu);
        Get(appMenu, Names.addItemWithTitle, Text("Hide " + name), Selector("hide:"), Text("h"));
        Get(appMenu, Names.addItemWithTitle, Text("Quit " + name), Selector("terminate:"), Text("q"));
        Set(appItem, Names.setSubmenu, appMenu);
        Set(bar, Names.addItem, appItem);

        var windowItem = New(Names.NSMenuItem);
        var windowMenu = Get(Alloc(Names.NSMenu), Names.initWithTitle, Text("Window"));
        Get(windowMenu, Names.addItemWithTitle, Text("Minimize"), Selector("performMiniaturize:"), Text("m"));
        var full = Get(windowMenu, Names.addItemWithTitle, Text("Enter Full Screen"), Selector("toggleFullScreen:"), Text("f"));
        Set(full, Names.setKeyEquivalentModifierMask, ModifierControl | ModifierCommand);
        Set(windowItem, Names.setSubmenu, windowMenu);
        Set(bar, Names.addItem, windowItem);

        Set(_app, Names.setMainMenu, bar);
        Set(_app, Names.setWindowsMenu, windowMenu);

        Release(appItem);
        Release(appMenu);
        Release(windowItem);
        Release(windowMenu);
        Release(bar);
    }

    public void Shutdown()
    {
        if (_signals != null)
        {
            foreach (var signal in _signals) signal.Dispose();
            _signals = null;
        }

        _resizeCallback = null;

        var pool = PoolPush();
        if (_mouseHeld) CGAssociateMouseAndMouseCursorPosition(1);
        _relative = _mouseHeld = false;
        ShowCursor(true);

        if (_timer != 0)
        {
            Set(_timer, Names.invalidate);
            Release(_timer);
            _timer = 0;
        }

        if (_window != 0)
        {
            Set(_window, Names.setDelegate, (nint)0);
            Set(_window, Names.close);
            Release(_window);
            _window = 0;
        }

        for (var i = 0; i < _cursors.Length; i++)
        {
            if (_cursors[i] != 0) Release(_cursors[i]);
            _cursors[i] = 0;
        }

        if (_view != 0) Release(_view);
        if (_layer != 0) Release(_layer);
        if (_windowDelegate != 0) Release(_windowDelegate);
        if (_app != 0) Set(_app, Names.setDelegate, (nint)0);
        if (_appDelegate != 0) Release(_appDelegate);
        _view = _layer = _windowDelegate = _appDelegate = 0;
        PoolPop(pool);

        s_instance = null;
    }

    // ------------------------------------------------------------ the loop

    public bool PollEvents()
    {
        var pool = PoolPush();
        try
        {
            while (true)
            {
                var next = NextEvent(_app, Names.nextEvent, nuint.MaxValue, 0, Names.DefaultMode, true);
                if (next == 0) break;

                // A key let go of while Command is held is not passed on to the window by the
                // application: it is handed to the window here, or the key stays down.
                var keyUpWithCommand = Number(next, Names.type) == EventKeyUp && (Number(next, Names.modifierFlags) & ModifierCommand) != 0;

                _sending = true;
                Set(_app, Names.sendEvent, next);
                if (keyUpWithCommand && _window != 0) Set(_window, Names.sendEvent, next);
                _sending = false;
            }
        }
        finally
        {
            _sending = false;
            PoolPop(pool);
        }

        Deliver();

        if (_quitAsked)
        {
            _quitAsked = false;
            _beforeQuit?.Invoke();
            return false;
        }

        return true;
    }

    private void Note(PlatformEvent noted) => _events.Add(noted);

    // Hands the engine what was noted, in order. A handler may bring more: those go out in the
    // same pass.
    private void Deliver()
    {
        FlushWheel();
        for (var i = 0; i < _events.Count; i++) OnEvent?.Invoke(_events[i]);
        _events.Clear();
    }

    public void SwapBuffers()
    {
    }

    public void SetResizeCallback(Action? callback) => _resizeCallback = callback;

    // Each frame in an autorelease pool of its own, popped as it ends, as the system's run loop
    // pops one every pass: what a frame autoreleases outside a pool would otherwise be kept for
    // good, on a thread nothing else pops a pool for.
    public void RunLoop(Func<bool> frameCallback)
    {
        while (Frame(frameCallback))
            LimitFrameRate();
    }

    private static bool Frame(Func<bool> frameCallback)
    {
        var pool = PoolPush();
        try
        {
            return frameCallback();
        }
        finally
        {
            PoolPop(pool);
        }
    }

    // PowerMode's cap and the player's frame cap (FrameLimiter): a precise wait between frames.
    private static void LimitFrameRate() => FrameLimiter.Wait();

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

    // The Metal driver holds frames to the display (CAMetalLayer.displaySyncEnabled).
    public void SetVSync(bool vsync)
    {
    }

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

    // The view's size in pixels and how many of them make a point, as they are now. True when the
    // size is another than it was.
    private bool ReadSize()
    {
        if (_window == 0 || _view == 0) return false;

        var scale = Real(_window, Names.backingScaleFactor);
        if (scale > 0) _scale = scale;
        Set(_layer, Names.setContentsScale, _scale);

        var pixels = GetRect(_view, Names.convertRectToBacking, GetRect(_view, Names.bounds));
        var size = new Vector2Int((int)Math.Round(pixels.Width), (int)Math.Round(pixels.Height));
        if (size.X <= 0 || size.Y <= 0 || size == WindowSize) return false;

        WindowSize = size;
        return true;
    }

    private void SizeChanged()
    {
        if (!ReadSize()) return;

        Note(PlatformEvent.Resize(WindowSize.X, WindowSize.Y));
        if (_sending) DrawWhileHeld();
    }

    // The height of the first display, which is where the system's own coordinates start,
    // upwards: positions here are counted from its top, downwards.
    private static double FirstDisplayHeight()
    {
        var screens = Get(Names.NSScreen, Names.screens);
        if (screens == 0 || Number(screens, Names.count) == 0) return 0;
        return GetRect(Get(screens, Names.objectAtIndex, (nuint)0), Names.frame).Height;
    }

    private NSRect ContentRect() => GetRect(_window, Names.contentRectForFrameRect, GetRect(_window, Names.frame));

    // The window's content in points, as Init and SetWindowSize take it.
    private Vector2Int ContentSize
    {
        get
        {
            if (_window == 0) return Vector2Int.Zero;
            var content = ContentRect();
            return new Vector2Int((int)Math.Round(content.Width), (int)Math.Round(content.Height));
        }
    }

    // Whether some of the window's title bar, enough to take hold of, is on a display.
    private bool IsTitleBarInReach()
    {
        const double hold = 48;
        var bar = GetRect(_window, Names.frame);
        var content = ContentRect();
        var bottom = content.Y + content.Height;
        var top = Math.Max(bar.Y + bar.Height, bottom + 1);

        var screens = Get(Names.NSScreen, Names.screens);
        var count = screens != 0 ? Number(screens, Names.count) : 0;
        for (nuint i = 0; i < count; i++)
        {
            var at = GetRect(Get(screens, Names.objectAtIndex, i), Names.frame);
            if (bar.X + bar.Width > at.X + hold && bar.X < at.X + at.Width - hold && top > at.Y && bottom < at.Y + at.Height) return true;
        }
        return count == 0;
    }

    public Vector2Int WindowPosition
    {
        get
        {
            if (_window == 0) return Vector2Int.Zero;
            var content = ContentRect();
            return new Vector2Int((int)Math.Round(content.X), (int)Math.Round(FirstDisplayHeight() - (content.Y + content.Height)));
        }
    }

    public void SetWindowPosition(int x, int y)
    {
        if (_window == 0 || _fullscreen || _fullscreenChanging) return;

        if (x == PlatformConfig.WindowPositionCentered && y == PlatformConfig.WindowPositionCentered)
        {
            Set(_window, Names.center);
            return;
        }

        var content = ContentRect();
        var at = WindowPosition;
        if (x == PlatformConfig.WindowPositionCentered) x = at.X;
        if (y == PlatformConfig.WindowPositionCentered) y = at.Y;

        content.X = x;
        content.Y = FirstDisplayHeight() - y - content.Height;
        var frame = GetRect(_window, Names.frameRectForContentRect, content);
        Set(_window, Names.setFrameOrigin, new NSPoint { X = frame.X, Y = frame.Y });
    }

    // In points (the window's content, its top left corner kept where it is);
    // WindowSize follows in pixels at once. The system keeps a window within its display's
    // visible frame whatever it is asked.
    public void SetWindowSize(int width, int height)
    {
        if (_window == 0 || _fullscreen || _fullscreenChanging) return;

        var pool = PoolPush();
        var content = ContentRect();
        var top = content.Y + content.Height;
        content.Width = Math.Max(1, width);
        content.Height = Math.Max(1, height);
        content.Y = top - content.Height;
        var frame = GetRect(_window, Names.frameRectForContentRect, content);
        var screen = Get(_window, Names.screen);
        if (screen != 0) frame = GetRect(_window, Names.constrainFrameRectToScreen, frame, screen);
        Set(_window, Names.setFrameDisplay, frame, true);
        SizeChanged();
        PoolPop(pool);
    }

    // Full screen is the system's own: the window in a space of its own, as its green button
    // puts it. It takes the better part of a second; the window going there or back by the
    // system's own doing (the button, the menu) is followed.
    public void SetFullscreen(bool fullscreen)
    {
        if (_window == 0 || _fullscreenWanted == fullscreen) return;

        _fullscreenWanted = fullscreen;
        _fullscreenAsked = true;
        if (!_fullscreenChanging && _fullscreen != fullscreen) Set(_window, Names.toggleFullScreen, (nint)0);
    }

    // A change is over (or failed: then as it was). What was asked meanwhile and is not what it
    // is now is asked of the system again; else the window is as the system has it, which is
    // then what is wanted (the green button, the menu's Ctrl+Cmd+F).
    private void FullscreenIs(bool fullscreen)
    {
        _fullscreenChanging = false;
        _fullscreen = fullscreen;
        if (_fullscreenAsked && _fullscreenWanted != fullscreen)
            Set(_window, Names.toggleFullScreen, (nint)0);
        else
        {
            _fullscreenAsked = false;
            _fullscreenWanted = fullscreen;
        }
        SizeChanged();
        HoldMouseThere();
    }

    private void FullscreenFailed()
    {
        _fullscreenAsked = false;
        FullscreenIs(_fullscreen);
    }

    // A change begins, ours or the system's own (then it is what is wanted from now). Going full
    // screen: the window's place and size as they are, for what is saved meanwhile.
    private void FullscreenStarts(bool entering)
    {
        if (entering && !_fullscreen && !_fullscreenChanging)
        {
            _windowedAt = WindowPosition;
            _windowedSize = ContentSize;
        }
        _fullscreenChanging = true;
        if (!_fullscreenAsked) _fullscreenWanted = entering;
    }

    // ------------------------------------------------------------ focus

    // The window is the key window of the active application: what is typed comes here.
    public bool HasInputFocus => _window != 0 && Flag(_window, Names.isKeyWindow) && Flag(_app, Names.isActive);

    public bool IsForegroundWindow => HasInputFocus;

    // ------------------------------------------------------------ the Metal layer

    // The view's layer, made with the view; the driver gives it its device, its format and its
    // size in pixels, which it reads from WindowSize as each frame starts.
    public nint CreateMetalLayer() => _layer;

    public void DestroyMetalLayer()
    {
    }

    // ------------------------------------------------------------ the delegates' methods

    [UnmanagedCallersOnly]
    private static nint ApplicationShouldTerminate(nint self, nint selector, nint sender)
    {
        if (s_instance is { } platform) platform._quitAsked = true;
        return TerminateCancel;
    }

    // The window may have become the key one before its application was the active one: the
    // mouse asked for is held now (HoldMouse).
    [UnmanagedCallersOnly]
    private static void ApplicationDidBecomeActive(nint self, nint selector, nint notification) => s_instance?.HoldMouse();

    [UnmanagedCallersOnly]
    private static byte WindowShouldClose(nint self, nint selector, nint sender)
    {
        if (s_instance is { } platform) platform._quitAsked = true;
        return 0;
    }

    [UnmanagedCallersOnly]
    private static void WindowDidResize(nint self, nint selector, nint notification) => s_instance?.SizeChanged();

    // A background window that got the keyboard anyway (it can't become key: NoZWindow) is not
    // said to have it.
    [UnmanagedCallersOnly]
    private static void WindowDidBecomeKey(nint self, nint selector, nint notification)
    {
        if (s_instance is not { } platform) return;
        platform.HoldMouse();
        if (!platform._background) platform.Note(PlatformEvent.Focus());
    }

    [UnmanagedCallersOnly]
    private static void WindowDidResignKey(nint self, nint selector, nint notification)
    {
        if (s_instance is not { } platform) return;
        platform.LetGoOfInput();
        platform.Note(PlatformEvent.Unfocus());
    }

    [UnmanagedCallersOnly]
    private static void WindowWillEnterFullScreen(nint self, nint selector, nint notification) => s_instance?.FullscreenStarts(entering: true);

    [UnmanagedCallersOnly]
    private static void WindowWillExitFullScreen(nint self, nint selector, nint notification) => s_instance?.FullscreenStarts(entering: false);

    [UnmanagedCallersOnly]
    private static void WindowDidFailFullScreen(nint self, nint selector, nint window) => s_instance?.FullscreenFailed();

    [UnmanagedCallersOnly]
    private static void WindowDidEnterFullScreen(nint self, nint selector, nint notification) => s_instance?.FullscreenIs(true);

    [UnmanagedCallersOnly]
    private static void WindowDidExitFullScreen(nint self, nint selector, nint notification) => s_instance?.FullscreenIs(false);

    // The timer's tick. Only while an event is on its way through AppKit, which is when the
    // system may be holding the thread: at any other time the engine's loop is drawing.
    [UnmanagedCallersOnly]
    private static void Tick(nint self, nint selector, nint timer)
    {
        if (s_instance is { _sending: true } platform) platform.DrawWhileHeld();
    }
}
