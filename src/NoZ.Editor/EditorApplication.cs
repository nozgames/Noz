//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Reflection;
using NoZ.Platform;
using NoZ.Platform.D3D12;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ.Editor;

public class EditorApplicationConfig
{
    public string Title { get; init; } = "NoZ Editor";
    public string? IconPath { get; init; }
    public string? EditorPath { get; init; }
    // The editor's own imported assets (its project's output_path); null: <EditorPath>/library.
    public string? EditorAssetPath { get; init; }
    public string? ProjectPath { get; init; }
    public Action? RegisterAssetTypes { get; init; }
    public Action? RegisterDocumentTypes { get; init; }
    public Action? Update { get; init; }
    public Action? UpdateUI { get; init; }
    public Action<PropertySet>? LoadUserSettings { get; init; }
    public Action<PropertySet>? SaveUserSettings { get; init; }
    public Action<List<Command>>? RegisterCommands { get; init; }
    public Assembly? ResourceAssembly { get; init; }
    public bool IsTablet { get; init; }
    // Exit on its own after this many seconds (automated runs); zero runs until closed.
    public float QuitAfterSeconds { get; init; }
    // Automated runs (EditorAutomation): the window opens behind the others without focus and
    // still draws; its size; a document to open; a capture; a script of steps.
    public bool Background { get; init; }
    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
    public string? OpenAsset { get; init; }
    public string? ScreenshotPath { get; init; }
    public float ScreenshotAfterSeconds { get; init; } = 2f;
    public string? ScriptPath { get; init; }
    // Kept running for an agent (EditorLive): calls of steps over this named pipe; it quits after
    // LiveIdleSeconds without a request (0: never).
    public string? LivePipe { get; init; }
    public float LiveIdleSeconds { get; init; } = 600;
}

public static partial class EditorApplication
{
    private const float UIScaleMin = 0.5f;
    private const float UIScaleMax = 3f;
    private const float UIScaleStep = 0.1f;

    private class EditorApplicationInstance : IApplication
    {
        public void Update() => EditorApplication.Update();
        public void LateUpdate() => EditorApplication.LateUpdate();
        public void LoadAssets() => EditorAssets.LoadAssets();
        public void UnloadAssets() => EditorAssets.UnloadAssets();
        public void ReloadAssets() => EditorAssets.ReloadAssets();
        public void Shutdown() => EditorApplication.Shutdown();
        public bool WantsToQuit() => EditorApplication.WantsToQuit();
        public void BeforeQuit() => EditorApplication.SaveBeforeQuit();
        
        public void LoadConfig(ApplicationConfig config)
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "NoZEditor",
                "app.cfg");

            var props = PropertySet.LoadFile(path);
            if (props == null)
            {
                UI.UserScale = EditorApplication.DefaultUIScale;
                return;
            }

            UI.UserScale = props.GetFloat("ui", "scale", EditorApplication.DefaultUIScale);
            if (EditorAutomation.IsAutomated) return;      // the window as the run asks, not as last left

            var w = props.GetInt("window", "width", 0);
            var h = props.GetInt("window", "height", 0);
            if (w > 100 && h > 100)
            {
                config.Width = w;
                config.Height = h;
            }

            var x = props.GetInt("window", "x", int.MinValue);
            var y = props.GetInt("window", "y", int.MinValue);
            if (x != int.MinValue && y != int.MinValue)
            {
                config.X = x;
                config.Y = y;
            }
        }
    }

    // What the platform asks (a test's too).
    public static IApplication CreateInstance() => new EditorApplicationInstance();

    internal static EditorApplicationConfig AppConfig { get; private set; } = null!;

    public static EditorConfig Config { get => Project.Config; private set => Project.Config = value; }
    public static string EditorPath { get; private set; } = null!;
    public static IProjectSync? Sync { get; private set; }

    public static float DefaultUIScale => Application.IsTablet ? 1.6f : 1.2f;

    public static void LoadUserSettings(PropertySet props)
    {                
        if (Project.IsInitialized)
        {
            CollectionManager.LoadUserSettings(props);
            Workspace.LoadUserSettings(props);
            VectorSpriteEditor.LoadUserSettings(props);
        }

        AppConfig.LoadUserSettings?.Invoke(props);
    }

    public static void SaveUserSettings(PropertySet props)
    {       
        AppConfig.SaveUserSettings?.Invoke(props);
    }

    public static void Run(EditorApplicationConfig config, string[] args)
    {
        // The editor's window runs on Windows only (Win32, Direct3D 12). Its headless commands
        // (import, bake) run anywhere .NET does: a Mac imports with them.
        if (!OperatingSystem.IsWindows())
        {
            Log.ConsoleOutput = true;
            Log.Error("The editor's window runs on Windows only (Win32 and Direct3D 12). " +
                "Its headless import runs here: noz import --project <project folder> (the project's import script, if it has one).");
            Environment.Exit(1);
        }

        StartupTimeline.Begin();
        Init(config);
        // Before the automation: its live calls listen to the log on top of the notes' record of it.
        if (!config.IsTablet) EditorRecorder.Init(config.ProjectPath!);
        EditorAutomation.Init(config);

        // The project's parsing starts on workers while the window and device are created.
        if (!config.IsTablet)
            Project.BeginPrefetch(config.ProjectPath!, config.RegisterDocumentTypes);

        Application.Init(new ApplicationConfig
        {
            Title = config.Title,
            Width = config.WindowWidth > 0 ? config.WindowWidth : 1920,
            Height = config.WindowHeight > 0 ? config.WindowHeight : 1080,
            Background = config.Background,
            HotReload = false,
            IconPath = config.IconPath ?? "res/windows/nozed.png",
            // The title bar in the colour of the top strip (the toolbar with the menu) under it.
            DarkCaption = true,
            CaptionColor = EditorStyle.Palette.Panel,
            // The workspace grey from the moment the window shows, before the first frame.
            BackgroundColor = EditorStyle.Workspace.FillColor,
            Platform = new NoZ.Platform.Windows.WindowsPlatform(),
            AudioBackend = new NoZ.Platform.Windows.WasapiAudioDriver(),
            Vtable = CreateInstance(),
            AssetPath = config.EditorAssetPath ?? Path.Combine(EditorPath, "library"),
            IsTablet = config.IsTablet,
            ResourceAssembly = config.ResourceAssembly,
            UI = new UIConfig()
            {
                DefaultFont = EditorStyle.FontName,
                ScaleMode = UIScaleMode.ConstantPixelSize,
            },
            Graphics = new GraphicsConfig
            {
                Driver = new D3D12GraphicsDriver(),
                PixelsPerUnit = Config?.PixelsPerUnit ?? 256,
                Vsync = true,
                HDR = true,
                // The vfx3d text pane draws its whole file (6000+ characters) beside the panels.
                MaxTextGlyphs = 16000,
            }
        });
        
        if (!config.IsTablet)
            BeginLoadProject(config.ProjectPath!);
        else
            ProjectLoader.Init(config.ProjectPath!);

        Touch.SimulateMouse = Application.IsTablet;

        Application.Run();
    }


    private static void Init(EditorApplicationConfig config)
    {
        AppConfig = config;
        EditorPath = config.EditorPath!;

        Application.RegisterAssetTypes();
        config.RegisterAssetTypes?.Invoke();        
    }

    public static bool LoadProject(IProjectSync sync)
    {        
        if (!LoadProject(sync.ProjectPath))
            return false;

        Sync = sync;

        return true;
    }

    public static bool LoadProject(string projectPath)
    {
        if (!BeginLoadProject(projectPath))
            return false;
        while (!UpdateLoad(double.PositiveInfinity)) Thread.Sleep(1);
        return true;
    }

    // The project's load, a stage at a time, so the window keeps reading its messages and
    // drawing (a grey workspace, UpdateLoading) from the first frame: BeginLoadProject starts
    // it, then every frame's Update runs UpdateLoad until the project is initialized. Work
    // that only reads files (finding the documents, their types, the prefetch) runs on
    // workers; what the editor thread must do itself (documents' loads and post-loads, GPU
    // uploads) goes a slice a frame within LoadBudgetMs; the rest is one stage a frame.
    // LoadProject runs the same stages at once (a project from a sync).
    private enum LoadStage { None, Discover, Documents, Palettes, Atlas, Exports, Manifest, PostLoad, Workspace, Done }

    private const double LoadBudgetMs = 12;
    private static LoadStage _loadStage;
    private static long _loadStarted;

    public static bool IsLoading => _loadStage is not (LoadStage.None or LoadStage.Done);

    public static bool BeginLoadProject(string projectPath)
    {
        _loadStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        Config = EditorConfig.Load(Path.Combine(projectPath, "editor.cfg"))!;
        if (Config == null)
        {
            Log.Warning("editor.cfg not found");
            _loadStage = LoadStage.None;
            return false;
        }

        CollectionManager.Init(Config);
        using (StartupTimeline.Step("project: begin"))
            Project.BeginInit(projectPath, Config, AppConfig.RegisterDocumentTypes);
        _loadStage = LoadStage.Discover;
        return true;
    }

    // One step of the load; true once the project is loaded (or there is none to load).
    private static bool UpdateLoad(double budgetMs)
    {
        switch (_loadStage)
        {
            case LoadStage.Discover:
                if (Project.IsDiscovering) return false;
                using (StartupTimeline.Step("project: documents made"))
                {
                    Project.FinishInit();
                    PaletteManager.Init();
                    Project.BeginLoadAll(backgroundImports: true);
                }
                _loadStage = LoadStage.Documents;
                return false;

            case LoadStage.Documents:
                using (StartupTimeline.Step("project: documents loaded"))
                    if (!Project.LoadSome(budgetMs)) return false;
                _loadStage = LoadStage.Palettes;
                return false;

            case LoadStage.Palettes:
                using (StartupTimeline.Step("project: palettes"))
                    PaletteManager.DiscoverPalettes();
                _loadStage = LoadStage.Atlas;
                return false;

            case LoadStage.Atlas:
                using (StartupTimeline.Step("project: atlas"))
                    AtlasManager.Init();
                _loadStage = LoadStage.Exports;
                return false;

            case LoadStage.Exports:
                // What is stale is asked when no import is at work any more, so what it made isn't made again.
                if (!Project.HoldOutput() && !Project.OutputRefused) return false;
                using (StartupTimeline.Step("project: exports"))
                    Project.InitExports();
                _loadStage = LoadStage.Manifest;
                return false;

            case LoadStage.Manifest:
                using (StartupTimeline.Step("project: manifest"))
                {
                    Project.GenerateManifest();
                    EditorStyle.Init();
                    ConfirmDialog.Init();
                    EditorCursor.Init();
                }
                _loadStage = LoadStage.PostLoad;
                return false;

            case LoadStage.PostLoad:
                using (StartupTimeline.Step("project: post load"))
                    if (!Project.PostLoadSome(budgetMs)) return false;
                _loadStage = LoadStage.Workspace;
                goto case LoadStage.Workspace;

            case LoadStage.Workspace:
                // The project is initialized from here: the workspace is made in the same frame,
                // before anything draws it.
                using (StartupTimeline.Step("project: workspace"))
                {
                    AtlasManager.Update();
                    VfxSystem.Shader = EditorAssets.Shaders.Sprite;
                    Workspace.Init();
                    UserSettings.Load();
                    Project.SaveAll();
                    Project.NoteUnsaved();
                }
                _loadStage = LoadStage.Done;
                Log.Info($"Editor: project loaded in {System.Diagnostics.Stopwatch.GetElapsedTime(_loadStarted).TotalMilliseconds:0} ms ({Project.Count} documents)");
                return true;

            default:
                return true;
        }
    }

    // While the project loads: the workspace's grey and what is being done, small and quiet.
    private static void UpdateLoading()
    {
        Graphics.ClearColor = EditorStyle.Workspace.FillColor;
        var what = _loadStage switch
        {
            LoadStage.Discover => "Finding assets",
            LoadStage.Documents => "Loading assets",
            LoadStage.Palettes or LoadStage.Atlas => "Packing sprites",
            LoadStage.Exports => "Checking imports, once no other import runs",
            LoadStage.Manifest => "Checking imports",
            _ => "Opening the workspace",
        };
        UI.Text(what, EditorStyle.Text.Primary with { Color = EditorStyle.Palette.SecondaryText, Align = Align.Center });
    }

    // ---- quitting ----
    //
    // Closing the window saves. A document that can't be saved keeps the editor open, which says
    // which and why; Quit in that dialog, or an end nothing can hold up (the system shuts down, the
    // program is told to end), keeps its state beside its file (Project.KeepUnsaved).

    internal static bool WantsToQuit()
    {
        // (A place in the layout that couldn't be saved holds nothing up.)
        if (IsLoading) return true;     // the documents were never all there to save
        SaveDocuments();
        if (EditorAutomation.BlocksSave || !Project.Documents.Any(d => d.IsModified)) return true;
        const int Named = 6;
        var files = string.Join("\n", Project.NotSaved.Take(Named));
        if (Project.NotSaved.Count > Named) files += $"\nand {Project.NotSaved.Count - Named} more";
        ConfirmDialog.Show($"Not saved, so the editor stays open:\n{files}\nQuit keeps what isn't saved beside each file, as *{OutsideFile.UnsavedExtension}.",
            Application.Quit, "Quit", "Keep Working");
        return false;
    }

    // Nothing stops this one: the platform's word before the end, and Shutdown (what is saved or
    // kept already isn't again).
    internal static void SaveBeforeQuit()
    {
        if (IsLoading) return;
        SaveDocuments();
        Project.KeepUnsaved();
    }

    private static void SaveDocuments()
    {
        try { Project.SaveAll(); }
        catch (Exception e) { Log.Error($"Saving: {e.Message}"); }       // the manifest: made again at the next start
    }

    public static void Shutdown()
    {
        SaveBeforeQuit();

        // Closed while the project was still loading: only the window's placement is kept; the
        // workspace and the documents were never all there to save.
        var loaded = Project.IsInitialized && !IsLoading;

        // An automated run leaves the person's window placement and workspace as they were.
        if (!EditorAutomation.IsAutomated)
        {
            SaveConfig();
            if (loaded) UserSettings.Save();
        }
        if (loaded)
        {
            Workspace.Shutdown();
        }
        _loadStage = LoadStage.None;

        ConfirmDialog.Shutdown();
        EditorStyle.Shutdown();
        CollectionManager.Shutdown();
        PaletteManager.Shutdown();
        Project.Shutdown();

        Sync?.Dispose();
        Sync = null;
        Config = null!;
    }

    public static void RunOnMainThread(Action action) => MainThread.Post(action);

    // What workers handed back (MainThread) runs within this a frame.
    private const double MainThreadQueueBudgetMs = 8;

    // When the project finished loading (Time.TotalTime): --quit-after counts from there.
    private static float _loadedAt = -1;

    internal static void Update()
    {
        if (IsLoading)
            UpdateLoad(LoadBudgetMs);
        var loaded = Project.IsInitialized && !IsLoading;
        if (loaded && _loadedAt < 0) _loadedAt = Time.TotalTime;
        UpdateStartup(loaded);

        // Work finished on workers waits for the project (it may need any document).
        if (loaded)
            using (StartupTimeline.Step("frame: main-thread queue"))
                MainThread.Run(MainThreadQueueBudgetMs);

        if (AppConfig.QuitAfterSeconds > 0 && loaded)
        {
            UpdateFrameStats();
            UpdateQuitAfter();
        }

        // (Not while loading: the load's slices go a frame at a time, so a capped frame rate would
        // only make it slower.)
        if (!Application.HasFocus && !IsLoading && !EditorAutomation.IsAutomated && !(Workspace.ActiveEditor is { RunInBackground: true}))
            Application.PowerMode = PowerMode.Conserve;

        if (Application.IsTablet && !Project.IsInitialized)
            ProjectLoader.UpdateUI();
        else if (loaded)
            UpdateProject();
        else if (IsLoading)
            UpdateLoading();
        else
            UpdateProjectError();
    }

    internal static void UpdateQuitAfter()
    {
        if (AppConfig.QuitAfterSeconds > 0 && _loadedAt >= 0 && Time.TotalTime - _loadedAt >= AppConfig.QuitAfterSeconds)
            Application.Quit();
    }

    private static int _startupFrames;
    private static long _interactiveAt;

    private static void UpdateStartup(bool loaded)
    {
        if (!StartupTimeline.Enabled) return;
        if (_startupFrames++ == 0)
            StartupTimeline.Milestone("first frame");
        if (_interactiveAt == 0 && loaded)
        {
            _interactiveAt = System.Diagnostics.Stopwatch.GetTimestamp();
            StartupTimeline.Milestone("first interactive frame");
        }
        // Startup ends once what the load left for later (stale exports, background imports,
        // thumbnails) has had a few seconds to start: the pump is watched until then.
        if (_interactiveAt != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_interactiveAt).TotalSeconds > StartupWatchSeconds)
            StartupTimeline.End();
    }

    private const double StartupWatchSeconds = 10;

    // Automated runs (--quit-after) log the frame rate and the longest frame once a second, so a
    // test can tell the editor kept drawing (e.g. while imports run in the background).
    private static long _frameStatsStart;
    private static long _frameStatsLast;
    private static long _frameStatsLongest;
    private static int _frameStatsCount;
    private static int _editFrame;

    private static void UpdateFrameStats()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_frameStatsStart == 0)
        {
            _frameStatsStart = _frameStatsLast = now;
            var sinceStart = DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime;
            Log.Info($"Editor: first interactive frame {sinceStart.TotalSeconds:0.0} s after the process started");
            return;
        }
        _frameStatsLongest = Math.Max(_frameStatsLongest, now - _frameStatsLast);
        // Slow frames in the 3 s after an editor opened (Workspace.EditEnteredAt; frame 1 is the
        // one that drew it first).
        if (Workspace.EditEnteredAt != 0)
        {
            var sinceOpen = System.Diagnostics.Stopwatch.GetElapsedTime(Workspace.EditEnteredAt, now).TotalMilliseconds;
            var frameMs = (now - _frameStatsLast) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (_editFrame > 0 && frameMs > 25)
                Log.Info(FormattableString.Invariant($"Editor: slow frame {_editFrame} after the open, {frameMs:0} ms, at +{sinceOpen:0} ms"));
            _editFrame++;
            if (sinceOpen > 3000) { Workspace.EditEnteredAt = 0; _editFrame = 0; }
        }
        _frameStatsLast = now;
        _frameStatsCount++;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(_frameStatsStart, now);
        if (elapsed.TotalSeconds < 1)
            return;
        var longest = _frameStatsLongest * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        var updateMs = Workspace.EditorUpdateCount > 0 ? Workspace.EditorUpdateTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Workspace.EditorUpdateCount : 0;
        var updateLongestMs = Workspace.EditorUpdateLongest * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Log.Info($"Editor: t={Time.TotalTime:0.0} s, {_frameStatsCount} frames in {elapsed.TotalMilliseconds:0} ms, longest {longest:0} ms, editor update {updateMs:0.00} ms mean, {updateLongestMs:0.00} ms longest");
        Workspace.EditorUpdateTicks = Workspace.EditorUpdateLongest = 0;
        Workspace.EditorUpdateCount = 0;
        _frameStatsStart = now;
        _frameStatsLongest = 0;
        _frameStatsCount = 0;
    }

    private static void UpdateProjectError()
    {
        UI.Text("Failed to editor.cfg", EditorStyle.Text.Primary with {Align = Align.Center});
    }

    private static void UpdateProject()
    {
        // Named for the startup timeline: a long frame is blamed on its part.
        using (StartupTimeline.Step("frame: exports"))
            Project.UpdateExports();
        ConfirmDialog.Update();
        CommandPalette.Update();
        AssetPalette.Update();
        using (StartupTimeline.Step("frame: workspace"))
            Workspace.Update();
        using (StartupTimeline.Step("frame: extensions"))
            AppConfig.Update?.Invoke();

        using (StartupTimeline.Step("frame: workspace UI"))
            Workspace.UpdateUI();
        CommandPalette.UpdateUI();
        AssetPalette.UpdateUI();
        ConfirmDialog.UpdateUI();
        AppConfig.UpdateUI?.Invoke();        
    }

    internal static void LateUpdate()
    {
        if (Project.IsInitialized && !IsLoading)
            using (StartupTimeline.Step("frame: workspace late"))
                Workspace.LateUpdate();
        EditorAutomation.LateUpdate();
    }

    public static void IncreaseUIScale() =>
        UI.UserScale = Math.Clamp(UI.UserScale + UIScaleStep, UIScaleMin, UIScaleMax);

    public static void DecreaseUIScale() =>
        UI.UserScale = Math.Clamp(UI.UserScale - UIScaleStep, UIScaleMin, UIScaleMax);

    public static void ResetUIScale() =>
        UI.UserScale = DefaultUIScale;

    private static void SaveConfig()
    {
        var winSize = Application.WindowSize;
        var winPos = Application.WindowPosition;
        var props = new PropertySet();
        props.SetInt("window", "width", winSize.X);
        props.SetInt("window", "height", winSize.Y);
        props.SetInt("window", "x", winPos.X);
        props.SetInt("window", "y", winPos.Y);        
        props.SetFloat("ui", "scale", UI.UserScale);

        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NoZEditor",
            "app.cfg");

        props.Save(path);        
    }
}
