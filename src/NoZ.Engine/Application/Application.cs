//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Reflection;
using NoZ.Platform;

namespace NoZ;

public static class Application
{
    private static bool _running;
    private static bool _focused = true;
    private static bool _assetTypesRegistered = false;
    private static PowerMode _powerMode = PowerMode.Performance;

    private static IApplication _instance = null!;

    public static ApplicationConfig Config { get; private set; } = null!;
    public static IPlatform Platform { get; private set; } = null!;
    public static IAudioDriver AudioDriverBackend { get; private set; } = null!;
    public static Assembly? ResourceAssembly { get; private set; }
    public static Vector2Int WindowSize => Platform.WindowSize;
    public static Vector2Int WindowPosition => Platform.WindowPosition;
    public static string AssetPath { get; private set; } = null!;
    public static bool IsTablet { get; private set; }

    public static bool HasFocus => _focused;
    
    public static PowerMode PowerMode
    {
        get => _powerMode;
        set
        {
            if (_powerMode == value) return;
            _powerMode = value;
            Platform?.SetPowerMode(value);
        }
    }

    public static event Action? BeginFrame;
    public static event Action? PreFrame;
    public static event Action<bool>? FocusChanged;

    public static void SetWindowSize(int width, int height) => Platform.SetWindowSize(width, height);
    public static void SetWindowPosition(int x, int y) => Platform.SetWindowPosition(x, y);

    // Full screen: on Windows a borderless window over the whole display it is mostly on, at the
    // display's own resolution (no mode change, no exclusive mode); on a Mac the system's own full
    // screen, in its own space. Asked in the middle of a frame, it is done between two (RunFrame):
    // a frame is drawn at one size, and the first one in the new window is already the new size.
    // IsFullscreen is what was last asked or what the system did (the Mac's green button, its
    // menu's Ctrl+Cmd+F): a reader that keeps a setting compares it.
    public static bool IsFullscreen => _fullscreenAsked ?? Platform.IsFullscreen;
    public static void SetFullscreen(bool fullscreen) => _fullscreenAsked = fullscreen;
    private static bool? _fullscreenAsked;

    private static void ApplyFullscreen()
    {
        if (_fullscreenAsked is not { } fullscreen) return;
        _fullscreenAsked = null;
        Platform.SetFullscreen(fullscreen);
    }

    // Where the window is and how large when it is not full screen (what an application saves
    // and gives ApplicationConfig again).
    public static Vector2Int WindowedPosition => Platform.WindowedPosition;
    public static Vector2Int WindowedSize => Platform.WindowedSize;
    // The same with the display's name and whether it was maximized (ApplicationConfig.Place); null
    // where the platform does not say.
    public static WindowPlace? GetWindowPlace() => Platform.GetWindowPlace();
    public static bool IsMobile => Platform.IsMobile;

    // Whether presents wait for the display's vertical blank: the graphics config's Vsync at
    // start, then the last SetVSync.
    public static bool VSync { get; private set; } = true;

    public static void SetVSync(bool vsync)
    {
        VSync = vsync;
        Graphics.Driver.SetVSync(vsync);
    }

    public static void SetHighRefreshRate(bool enabled) => Platform.SetHighRefreshRate(enabled);

    // The refresh rate of the display the window is on (Hz); 0 when unknown.
    public static float DisplayRefreshRate => Platform?.DisplayRefreshRate ?? 0f;

    public static Stream? LoadPersistentData(string name, string? appName = null) => Platform.LoadPersistentData(name, appName);
    public static void SavePersistentData(string name, Stream data, string? appName = null) => Platform.SavePersistentData(name, data, appName);

    public static void Init(ApplicationConfig config)
    {
        Config = config;

        Platform = config.Platform ?? throw new ArgumentNullException(nameof(config.Platform),
            "Platform must be provided: WindowsPlatform on Windows, MacPlatform on macOS.");

        if (config.Graphics == null)
            throw new ArgumentNullException(nameof(config.Graphics),
                "RenderConfig must be provided");
        
        AudioDriverBackend = config.AudioBackend ?? throw new ArgumentNullException(nameof(config.AudioBackend),
            "AudioBackend must be provided: WasapiAudioDriver on Windows, AppleAudioDriver on macOS.");

        _instance = config.Vtable ?? throw new ArgumentNullException(nameof(config.Vtable),
            "App must be provided. Implement IApplication in your game.");

        AssetPath = config.AssetPath ?? Path.Combine(Directory.GetCurrentDirectory(), "library");
        ResourceAssembly = config.ResourceAssembly;
        IsTablet = config.IsTablet;

        // The graphics device starts on a worker now, made while the window is (Graphics.Init
        // waits for it).
        config.Graphics.Driver?.BeginInit();

        // Allow game to load config (window size/position) before platform init
        _instance.LoadConfig(config);

        // Initialize platform
        using (StartupTimeline.Step("platform (window)"))
        Platform.Init(new PlatformConfig
        {
            Title = config.Title,
            Width = config.Width,
            Height = config.Height,
            MinWidth = config.MinWidth,
            MinHeight = config.MinHeight,
            X = config.X,
            Y = config.Y,
            VSync = config.VSync,
            Resizable = config.Resizable,
            Hidden = config.Hidden,
            Background = config.Background,
            Fullscreen = config.Fullscreen,
            Place = config.Place,
            Gamepads = config.Gamepads,
            IconPath = config.IconPath,
            DarkCaption = config.DarkCaption,
            CaptionColor = config.CaptionColor,
            BackgroundColor = config.BackgroundColor,
            WantsToQuit = _instance.WantsToQuit,
            BeforeQuit = _instance.BeforeQuit,
        });
        StartupTimeline.WindowShown();

        // A background window starts without focus and, as far as the application is told, never
        // gets it (the platform hands it back), so no focus event would say so.
        if (config.Background)
            _focused = false;

        // Subscribe to platform events
        Platform.OnEvent += Input.ProcessEvent;
        Platform.OnEvent += Touch.ProcessEvent;
        Platform.OnEvent += OnPlatformEvent;

        // Initialize subsystems
        Time.Init();
        Input.Init();
        using (StartupTimeline.Step("audio"))
            Audio.Init(AudioDriverBackend);
        PumpWhileStarting();
        FrameProfiler.Init();
        using (StartupTimeline.Step("graphics device"))
            Graphics.Init(Config);
        PumpWhileStarting();
        VSync = config.Graphics.Vsync;

        // Register asset types and load assets
        RegisterAssetTypes();
        using (StartupTimeline.Step("application assets"))
        {
            _instance.LoadAssets();
            Graphics.ResolveAssets();
        }
        PumpWhileStarting();
        VfxSystem.Init();

        using (StartupTimeline.Step("text and UI"))
        {
            TextRender.Init(config);
            UI.Init(config.UI);
        }
        PumpWhileStarting();

        // Set resize callback after all subsystems are initialized to avoid early resize events
        Platform.SetResizeCallback(RenderFrame);

        if (config.HotReload)
            AssetWatcher.Init();

        _instance.Init();

        _running = true;
    }

    // Between the start's long steps: the window answers (moved, closed: noted for the first
    // frame) instead of going unanswered until the loop starts (IPlatform.PumpMessages).
    private static void PumpWhileStarting()
    {
        Platform.PumpMessages();
        StartupTimeline.Pumped();
    }

    internal static void RegisterAssetTypes()
    {
        if (_assetTypesRegistered) return;
        _assetTypesRegistered = true;

        Animation.RegisterDef();
        Skeleton.RegisterDef();
        Texture.RegisterDef();
        Atlas.RegisterDef();
        Sprite.RegisterDef();
        Sound.RegisterDef();
        Shader.RegisterDef();
        Font.RegisterDef();
        Vfx.RegisterDef();
        Bin.RegisterDef();
        AssetBundle.RegisterDef();
        Scene.RegisterDef();
    }

    public static void Run()
    {
        Platform.RunLoop(static () =>
        {
            if (!RunFrame())
                return false;
            Platform.SwapBuffers();
            return true;
        });
    }

    public static bool RunFrame()
    {
        if (!_running)
            return false;

        // FrameProfiler: each phase's wall time, marked as it ends.
        FrameProfiler.BeginFrame();
        FrameProfiler.SetForeground(Platform.IsForegroundWindow);
        Time.Update();
        Input.BeginFrame();
        Touch.BeginFrame();

        var polled = Platform.PollEvents();
        StartupTimeline.Pumped();
        if (!polled)
        {
            _running = false;
            FrameProfiler.EndFrame();
            return false;
        }

        DiagHooks.FrameBegin();
        VirtualGamepad.Pump();      // a pad fed by hand (an agent, a test): its events after the platform's
        VirtualMouse.Pump();
        VirtualKeys.Pump();
        Input.Update();
        if (Config.HotReload)
            AssetWatcher.Update();

        var preFrame = PreFrame;
        PreFrame = null;
        preFrame?.Invoke();
#if NOZ_DIAGNOSTICS
        ToolFrame.Begin();
#endif
        ApplyFullscreen();
        FrameProfiler.Mark(CpuPhase.Poll);

        bool begun;
        using (StartupTimeline.Step("frame: graphics begin"))
            begun = Graphics.BeginFrame();
        if (!begun)
        {
            FrameProfiler.Mark(CpuPhase.Begin);
            FrameProfiler.EndFrame();
            return _running;
        }

        var beginFrame = BeginFrame;
        BeginFrame = null;
        beginFrame?.Invoke();
        FrameProfiler.Mark(CpuPhase.Begin);

#if NOZ_DIAGNOSTICS
        // A tool has the frames (annotation mode): its UI, and what it lets the application do.
        if (ToolFrame.Active)
            ToolFrame.Draw();
        else
#endif
        {
            // Fixed timestep physics loop
            var savedDt = Time.DeltaTime;
            Time.DeltaTime = Time.FixedDeltaTime;
            while (Time.ConsumeFixedStep())
                _instance.FixedUpdate();
            Time.DeltaTime = savedDt;
            FrameProfiler.Mark(CpuPhase.Fixed);

            UI.ProcessInput();
            UI.Begin();
            _instance.Update();
            FrameProfiler.Mark(CpuPhase.Update);
            _instance.UpdateUI();
            UI.End();
#if NOZ_DIAGNOSTICS
            ToolFrame.DrawOver();
#endif
            FrameProfiler.Mark(CpuPhase.Ui);
            _instance.LateUpdate();
            VfxSystem.Update();
            Cursor.Update();
        }
        FrameProfiler.Mark(CpuPhase.Late);
        using (StartupTimeline.Step("frame: graphics end"))
            Graphics.EndFrame();
        FrameProfiler.Mark(CpuPhase.Submit);
#if NOZ_DIAGNOSTICS
        ToolFrame.End();
#endif
        DiagHooks.FrameEnd();
        FrameProfiler.Mark(CpuPhase.Diag);
        FrameProfiler.EndFrame();

        return _running;
    }

    public static void Shutdown()
    {
#if NOZ_DIAGNOSTICS
        ToolFrame.GiveBack();
#endif
        _instance.Shutdown();
        _instance.SaveConfig();
        _instance.UnloadAssets();
        if (Config.HotReload)
            AssetWatcher.Shutdown();

        VfxSystem.Shutdown();
        UI.Shutdown();
        TextRender.Shutdown();
        Graphics.Shutdown();
        Audio.Shutdown();
        Asset.ForgetAll();
        Input.Shutdown();
        Time.Shutdown();

        Platform.OnEvent -= Input.ProcessEvent;
        Platform.OnEvent -= Touch.ProcessEvent;
        Platform.OnEvent -= OnPlatformEvent;
        Platform.SetResizeCallback(null);
        Platform.Shutdown();

        _running = false;
    }

    public static void Quit()
    {
        _running = false;
    }

    public static void InvokeFocusChanged(bool focused) => FocusChanged?.Invoke(focused);

    private static void OnPlatformEvent(PlatformEvent evt)
    {
        if (evt.Type == PlatformEventType.WindowFocus)
        {
            _focused = true;
            FocusChanged?.Invoke(true);
        }
        else if (evt.Type == PlatformEventType.WindowUnfocus)
        {
            _focused = false;
            FocusChanged?.Invoke(false);
        }
    }

    public static void OpenURL(string url) => Platform.OpenURL(url);

    public static bool IsResizing { get; private set; }

    private static void RenderFrame()
    {
        StartupTimeline.Pumped();
        // A resize can render this frame inside a diagnostics request (the window command).
        DiagHooks.PauseWork();
        IsResizing = true;
        // Don't call Time.Update() during resize - this is an "extra" render frame
        // that shouldn't increment the frame count or affect frame-gap detection
        // in UI canvas state management.
        Input.BeginFrame();
        Touch.BeginFrame();
        Input.Update();

        if (Graphics.BeginFrame())
        {
#if NOZ_DIAGNOSTICS
            if (ToolFrame.Active)
                ToolFrame.Draw();
            else
#endif
            {
                UI.ProcessInput();
                UI.Begin();
                _instance.Update();
                _instance.UpdateUI();
                UI.End();
                VfxSystem.Update();
                Cursor.Update();
            }
            Graphics.EndFrame();
        }
        IsResizing = false;
        DiagHooks.ResumeWork();
    }
}
