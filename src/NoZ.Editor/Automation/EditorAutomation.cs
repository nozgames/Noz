//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Driving the editor without a person, for agents and tests: --open <asset> opens a document in
//  its editor, --screenshot <png> --screenshot-after <s> captures the window, and --script <file>
//  runs steps one after another, a step a line (# starts a comment):
//
//    wait <s> | frames <n>                  let time pass
//    open <asset>                           open a document in its editor (name or path),
//                                           shown in its collection; from another editor it
//                                           leaves that one first, so Tab lands on this one
//    shot <file.png> [nogrid]               capture the window, optionally hiding the 3D grid just for this picture
//    move x y | click [x y] | rclick [x y] | dclick [x y] | drag x0 y0 x1 y1 [frames] [options]
//                                           the mouse, in window pixels (a click without a
//                                           point is where the mouse is); drag options: middle
//                                           or right (the button, default left), alt, shift,
//                                           ctrl (held during the drag)
//    wheel <dy> [x y]                       the mouse wheel (positive away from you), at x y
//    select <asset>                         show its collection, select a document in the
//                                           workspace and frame it (logs where it is on screen;
//                                           then e.g. key tab)
//    collection <name>                      show a collection (id or name) and frame all of it
//    arrange <name>                         lay a collection out in a tidy grid (DocumentLayout;
//                                           grouped by folder, sorted by name), show and frame it;
//                                           a `save` step writes the positions to the .meta files
//    down [right|middle] | up [right|middle] | moveby dx dy [frames]
//                                           press, release, move from where the mouse is
//    clicktext <text> [n] | rclicktext | dclicktext | hovertext
//                                           the n-th widget (0 first) whose text is <text>;
//                                           -1 the last drawn (a menu's item over a row with its words)
//    key <name>[+<name>...]                 e.g. key f2, key ctrl+z, key delete, key enter
//    keydown <name>[+...] | keyup <name>[+...]
//                                           hold keys over the steps between (e.g. ctrl
//                                           during a transform's moves for snapping)
//    text <characters>                      typed into the focused text box
//    widgets                                log every widget with its rect and text
//    save                                   save every changed document (an automated run saves
//                                           nothing otherwise, not even when it quits)
//    saves on|off                           on: from here it saves as a person's editor does (its
//                                           window closed, a document left)
//    log <message> | quit
//    window <w> <h>                         resize the window (to check a layout at another size)
//    gpuremove                              Debug builds: remove the D3D12 device and wait until
//                                           it is replaced (device-lost recovery; render textures
//                                           come back empty, Graphics.DeviceGeneration moves on)
//    pickerhex | pickerintensity            the mouse onto the open color picker's hex field, or
//                                           its HDR intensity number
//    state                                  where the editor is (JSON: the document open,
//                                           selection, collection, window, mouse)
//    annotate open | stroke x,y x,y ... | circle x,y r [ry] | text <words> | undo |
//             done [click] | cancel | expect ... | state
//                                           annotation mode as a person drives it (F11, the
//                                           marker, typing, Enter; NoZ.Diagnostics'
//                                           AnnotateScript, docs/Annotate.md); points are
//                                           the picture's pixels; answers with what is open and
//                                           the last note's folder
//    <verb> ...                             a verb an editor registered (RegisterVerb); a verb
//                                           may queue steps after itself (Insert); a JSON verb
//                                           (RegisterJsonVerb) returns its result as JSON; an
//                                           async verb (RegisterAsyncVerb) holds the script until
//                                           its task ends (graphics3d's `picture`)
//
//  The window can stay behind the others (--background): input is fed to NoZ's Input as the
//  platform would. Tooling: it allocates freely.
//
//  A step that fails ends the script: the rest is skipped (a `save` too), so a missed widget
//  can't send the next click or typing into whatever the mouse was left over. The error and its
//  line go to the log and to stderr; with --quit-after or a `quit` still to come the editor quits
//  at once, and an automated run that failed exits with code 1.
//
//  Live (--live <pipe>, EditorLive): the editor is started once and an agent sends it calls of
//  steps over the pipe, each run here from the next frame on with the same steps and verbs. A
//  failed step ends only its call: nothing is latched, the editor never quits on it, and the next
//  call runs as usual. A --script still runs first; calls wait until it is done.
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ.Diagnostics;
using NoZ.Platform;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Editor;

public static class EditorAutomation
{
    private static readonly Dictionary<string, Func<string[], string?>> _verbs = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Func<string[], JsonNode?>> _jsonVerbs = new(StringComparer.OrdinalIgnoreCase);
    private static JsonNode? _stepResult;
    // A live call (EditorLive) being run, beside any script run.
    private static IEnumerator<bool>? _liveRun;
    private static EditorLive.Call? _liveCall;
    private static long _liveStepStarted;
    private static int _liveStepFrames;
    private static int _settledFrames;
    private static IEnumerator<bool>? _run;
    private static bool _done;
    private static bool _quitOnFailure;
    private static bool _live;          // a run in the editor (not RunSteps): a failure may quit it
    private static string? _stepError;
    private static int _line;
    private static List<string> _steps = [];

    // The first failed step: its line in the script (counting the steps --open and --screenshot
    // add before it) and the error.
    public static bool Failed { get; private set; }
    public static int FailedLine { get; private set; }
    public static string? Failure { get; private set; }

    public static bool IsAutomated { get; private set; }
    public static bool OmitGridInShot { get; private set; }

    // An automated run (a script, --open, --screenshot) saves nothing by itself: not when it
    // quits, not when it leaves a document, so driving a committed asset never changes it by
    // surprise. The script's `save` step (or its `key ctrl+s`) saves, as a person would.
    // `saves on`: from there it saves whenever a person's editor would.
    public static bool BlocksSave => IsAutomated && !_saving && !_savesByItself;
    static EditorAutomation() => Project.BlocksSave = () => BlocksSave;
    private static bool _saving, _savesByItself;

    // For hosts and tests that drive the editor without the command line.
    public static void SetAutomated(bool automated) => IsAutomated = automated;

    // A script verb: `args[0]` is the verb; the result is an error (the step fails) or null.
    public static void RegisterVerb(string verb, Func<string[], string?> run) => _verbs[verb] = run;

    // A key `state` adds to what it answers (an extension's own state, e.g. live capture's).
    public static void RegisterState(string key, Func<JsonNode?> state) => _states[key] = state;
    private static readonly Dictionary<string, Func<JsonNode?>> _states = new(StringComparer.Ordinal);

    // A step verb that answers with JSON: its result goes back to a live call as the step's
    // `result` (a script logs it); an exception fails the step with its message.
    public static void RegisterJsonVerb(string verb, Func<string[], JsonNode?> run) => _jsonVerbs[verb] = run;

    // A step verb that takes frames: the step waits, a frame at a time, until its task completes
    // with an error (the step fails) or null. The task completes on the main thread (e.g. from
    // the verb's own per-frame work: a render and its readback).
    public static void RegisterAsyncVerb(string verb, Func<string[], Task<string?>> run) => _asyncVerbs[verb] = run;
    private static readonly Dictionary<string, Func<string[], Task<string?>>> _asyncVerbs = new(StringComparer.OrdinalIgnoreCase);

    // From a verb: more steps to run right after it (e.g. mouse steps at a place only the verb
    // knows).
    public static void Insert(params string[] lines) => _steps.InsertRange(Math.Min(_line + 1, _steps.Count), lines);

    internal static void Init(EditorApplicationConfig config)
    {
        IsAutomated = config.Background || config.ScriptPath != null || config.ScreenshotPath != null || config.LivePipe != null;
        if (config.LivePipe != null) EditorLive.Start(config.LivePipe, config.LiveIdleSeconds);
        var steps = new List<string>();
        if (config.OpenAsset != null) steps.Add("open " + config.OpenAsset);
        if (config.ScreenshotPath != null)
        {
            steps.Add("wait " + config.ScreenshotAfterSeconds.ToString(CultureInfo.InvariantCulture));
            steps.Add("shot " + config.ScreenshotPath);
        }
        if (config.ScriptPath != null)
        {
            try { steps.AddRange(File.ReadAllLines(config.ScriptPath)); }
            catch (IOException e) { Log.Error($"script: {e.Message}"); }
        }
        _quitOnFailure = config.QuitAfterSeconds > 0;
        _live = true;
        if (steps.Count > 0) _run = Run(steps, settle: true);
    }

    // For tests: runs the steps at once (no frames between them) to the end or the first failure.
    // Steps that wait for time or frames never end here: verbs, `log`.
    public static void RunSteps(IEnumerable<string> lines)
    {
        _live = false;
        var run = Run([.. lines], settle: false);
        try
        {
            while (run.MoveNext()) { }
        }
        catch (Exception e)
        {
            Fail(e.Message);
        }
    }

    // A step runs at the start of the next frame, after the platform's events and before the UI
    // reads input (the last frame's layout is still there to find widgets in).
    internal static void LateUpdate()
    {
        if (_run != null && !_done && Project.IsInitialized) Application.PreFrame += Update;
        if (!EditorLive.Enabled) return;
        // Ready for calls: the project loaded, ten frames for the workspace to settle, no script running.
        _settledFrames = Project.IsInitialized && !EditorApplication.IsLoading ? _settledFrames + 1 : 0;
        var settled = _settledFrames >= 10 && (_run == null || _done);
        if (EditorLive.Frame(settled) is { } call)
        {
            _liveCall = call;
            _liveRun = RunLive(call);
        }
        if (_liveRun != null) Application.PreFrame += LiveUpdate;
    }

    private static void LiveUpdate()
    {
        if (_liveRun == null || _liveCall == null) return;
        try
        {
            if (_liveRun.MoveNext()) return;
        }
        catch (Exception e)
        {
            // A step that threw fails its call, as a step error would.
            EditorLive.EndStep(_liveCall, e.Message, null, Stopwatch.GetElapsedTime(_liveStepStarted).TotalMilliseconds, _liveCall.Frames - _liveStepFrames);
        }
        _saving = false;
        var call = _liveCall;
        _liveRun = null;
        _liveCall = null;
        EditorLive.Finish(call);
    }

    // For tests: a live call's steps at once (no frames between them), answered as the pipe would
    // answer it. Steps that wait for time never end here.
    public static JsonObject RunLiveSteps(IEnumerable<string> lines)
    {
        var call = new EditorLive.Call { Steps = [.. lines] };
        EditorLive.BeginNow(call);
        _liveCall = call;
        _liveRun = RunLive(call);
        while (_liveRun != null) LiveUpdate();
        return call.Done.Task.GetAwaiter().GetResult();
    }

    private static IEnumerator<bool> RunLive(EditorLive.Call call)
    {
        _steps = call.Steps;
        for (var n = 0; n < _steps.Count; n++)
        {
            var line = _steps[n].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            _line = n;
            Log.Info($"live: {line}");
            EditorLive.BeginStep(call, line, n);
            _liveStepStarted = Stopwatch.GetTimestamp();
            _liveStepFrames = call.Frames;
            _stepError = null;
            _stepResult = null;
            var step = Step(Split(line));
            while (step.MoveNext()) yield return true;
            EditorLive.EndStep(call, _stepError, _stepResult, Stopwatch.GetElapsedTime(_liveStepStarted).TotalMilliseconds, call.Frames - _liveStepFrames);
            if (_stepError != null) yield break;
        }
    }

    private static void Update()
    {
        if (_run == null || _done) return;
        try
        {
            if (!_run.MoveNext()) _done = true;
        }
        catch (Exception e)
        {
            Fail(e.Message);
        }
    }

    private static IEnumerator<bool> Run(List<string> steps, bool settle)
    {
        _steps = steps;
        Failed = false;
        FailedLine = 0;
        Failure = null;
        // A few frames for the project and the workspace to settle.
        if (settle)
            for (var i = 0; i < 10; i++) yield return true;
        for (var n = 0; n < steps.Count; n++)
        {
            var line = steps[n].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            _line = n;
            var args = Split(line);
            Log.Info($"script: {line}");
            _stepError = null;
            var step = Step(args);
            while (step.MoveNext()) yield return true;
            if (_stepError != null)
            {
                Fail(_stepError);
                yield break;
            }
        }
        Log.Info("script: done");
    }

    private static void Fail(string error)
    {
        _done = true;
        if (Failed) return;
        Failed = true;
        FailedLine = _line + 1;
        Failure = error;
        var line = _line < _steps.Count ? _steps[_line].Trim() : "";
        var message = $"script: line {FailedLine}: {line}: {error}; the rest of the script is skipped";
        Log.Error(message);
        // The run's caller (an agent, a test) sees it without --log-console.
        try { Console.Error.WriteLine("[ERROR] " + message); }
        catch (IOException) { }
        if (!_live) return;
        if (_quitOnFailure || _steps.Skip(_line + 1).Any(s => Split(s.Trim()) is [var verb, ..] && verb.Equals("quit", StringComparison.OrdinalIgnoreCase)))
            Application.Quit();
    }

    private static IEnumerator<bool> Step(string[] a)
    {
        string? error = null;
        switch (a[0].ToLowerInvariant())
        {
            case "wait":
            {
                var until = Time.TotalTime + Float(a, 1);
                while (Time.TotalTime < until) yield return true;
                break;
            }
            case "frames":
                for (var i = (int)Float(a, 1); i > 0; i--) yield return true;
                break;
            case "open":
            {
                var doc = FindDocument(a[1]);
                if (doc == null) { error = $"no document '{a[1]}'"; break; }
                if (!Workspace.BeginEdit(doc))
                    Log.Info($"script: {doc.Name} has no editor: selected in the workspace");
                for (var i = 0; i < 3; i++) yield return true;
                break;
            }
            case "shot":
            {
                var path = Path.IsPathRooted(a[1]) ? a[1] : Path.Combine(Project.Path, a[1]);
                Task<CapturedFrame> capture;
                try
                {
                    OmitGridInShot = a.Length > 2 && a[2].Equals("nogrid", StringComparison.OrdinalIgnoreCase);
                    yield return true;             // the frame drawn after the last step's input
                    capture = Graphics.CaptureFrameAsync();
                    while (!capture.IsCompleted) yield return true;
                }
                finally { OmitGridInShot = false; }
                if (capture.IsFaulted) { error = capture.Exception!.InnerException?.Message; break; }
                var frame = capture.Result;
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                using (var image = Image.LoadPixelData<Rgba32>(frame.Pixels, frame.Width, frame.Height))
                    image.SaveAsPng(path);
                Log.Info($"script: saved {path} ({frame.Width}x{frame.Height})");
                EditorLive.Shot(Path.GetFullPath(path));
                break;
            }
            case "move":
                Move(Float(a, 1), Float(a, 2));
                yield return true;
                break;
            case "down": case "up":
                Button(a.Length < 2 ? InputCode.MouseLeft : a[1].ToLowerInvariant() switch
                    {
                        "right" => InputCode.MouseRight,
                        "middle" => InputCode.MouseMiddle,
                        _ => InputCode.MouseLeft,
                    },
                    a[0].Equals("down", StringComparison.OrdinalIgnoreCase), 1);
                yield return true;
                break;
            case "moveby":
            {
                var from = Input.MousePosition;
                var to = from + new Vector2(Float(a, 1), Float(a, 2));
                var frames = a.Length > 3 ? Math.Max(1, (int)Float(a, 3)) : 10;
                for (var i = 1; i <= frames; i++)
                {
                    var p = Vector2.Lerp(from, to, i / (float)frames);
                    Move(p.X, p.Y);
                    yield return true;
                }
                break;
            }
            case "click": case "rclick": case "dclick":
            {
                var click = Click(a[0], a.Length > 2 ? new Vector2(Float(a, 1), Float(a, 2)) : Input.MousePosition);
                while (click.MoveNext()) yield return true;
                break;
            }
            case "clicktext": case "rclicktext": case "dclicktext": case "hovertext":
            {
                var index = a.Length > 2 ? (int)Float(a, 2) : 0;
                var widget = FindWidget(a[1], index);
                if (widget == null) { error = $"no widget '{a[1]}'"; break; }
                var center = widget.Value.ScreenRect.Center;
                if (a[0].Equals("hovertext", StringComparison.OrdinalIgnoreCase)) { Move(center.X, center.Y); yield return true; break; }
                var click = Click(a[0][..^4], center);
                while (click.MoveNext()) yield return true;
                break;
            }
            case "drag":
            {
                var from = new Vector2(Float(a, 1), Float(a, 2));
                var to = new Vector2(Float(a, 3), Float(a, 4));
                var frames = a.Length > 5 && float.TryParse(a[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var count) ? Math.Max(1, (int)count) : 10;
                var button = InputCode.MouseLeft;
                var held = new List<InputCode>();
                foreach (var option in a.Skip(5))
                {
                    switch (option.ToLowerInvariant())
                    {
                        case "middle": button = InputCode.MouseMiddle; break;
                        case "right": button = InputCode.MouseRight; break;
                        case "left": button = InputCode.MouseLeft; break;
                        case "alt": case "shift": case "ctrl": held.Add(KeyCode(option)); break;
                        default:
                            if (!float.TryParse(option, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) error = $"drag: unknown option '{option}'";
                            break;
                    }
                }
                if (error != null) break;
                Move(from.X, from.Y);
                yield return true;
                foreach (var key in held) Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.KeyDown, KeyCode = key });
                Button(button, true, 1);
                yield return true;
                for (var i = 1; i <= frames; i++)
                {
                    var p = Vector2.Lerp(from, to, i / (float)frames);
                    Move(p.X, p.Y);
                    yield return true;
                }
                Button(button, false, 1);
                foreach (var key in held) Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.KeyUp, KeyCode = key });
                yield return true;
                break;
            }
            case "wheel":
            {
                if (a.Length > 3) { Move(Float(a, 2), Float(a, 3)); yield return true; }
                Input.ProcessEvent(PlatformEvent.MouseScroll(0, Float(a, 1)));
                yield return true;
                yield return true;
                break;
            }
            case "select":
            {
                var doc = FindDocument(a[1]);
                if (doc == null) { error = $"no document '{a[1]}'"; break; }
                if (Workspace.ActiveEditor != null)
                {
                    // Leaving applies on the next frame (its saved camera back), before the framing.
                    Workspace.EndEdit();
                    for (var i = 0; i < 2; i++) yield return true;
                }
                Workspace.SelectAndFrame(doc);
                for (var i = 0; i < 3; i++) yield return true;
                var rect = doc.Bounds.Translate(doc.Position);
                var center = Workspace.Camera.WorldToScreen(rect.Center);
                Log.Info($"script: selected {doc.Name} at {center.X:0} {center.Y:0}");
                break;
            }
            case "collection":
            case "arrange":
            {
                if (a.Length < 2) { error = $"'{a[0]}' needs a collection"; break; }
                if (Workspace.ActiveEditor != null) Workspace.EndEdit();
                for (var i = 0; i < 2; i++) yield return true;
                if (!Workspace.ShowCollection(a[1])) { error = $"no collection '{a[1]}'"; break; }
                if (a[0].Equals("arrange", StringComparison.OrdinalIgnoreCase))
                    Workspace.ArrangeVisibleCollection();
                yield return true;                 // the viewport's layout for framing
                Workspace.FrameCollection();
                for (var i = 0; i < 3; i++) yield return true;
                break;
            }
            case "pickerhex":
            case "pickerintensity":
            {
                var rect = UI.GetElementWorldRect(a[0].Equals("pickerhex", StringComparison.OrdinalIgnoreCase) ? ColorPicker.HexFieldId : ColorPicker.IntensityFieldId);
                if (rect.Width <= 0) { error = "no color picker is open"; break; }
                MoveToUI(rect.Center);
                break;
            }
            case "key":
            {
                var codes = a[1].Split('+').Select(KeyCode).ToArray();
                if (codes.Any(c => c == InputCode.None)) { error = $"unknown key '{a[1]}'"; break; }
                // Ctrl+S in a script is the script saying save.
                _saving = codes.Contains(InputCode.KeyS) && codes.Any(c => c is InputCode.KeyLeftCtrl or InputCode.KeyRightCtrl);
                foreach (var code in codes) Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.KeyDown, KeyCode = code });
                yield return true;
                foreach (var code in codes.Reverse()) Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.KeyUp, KeyCode = code });
                yield return true;
                // Pressed in a text field it saves a few frames later (Workspace.Update).
                for (var i = 0; _saving && i < 4; i++) yield return true;
                _saving = false;
                break;
            }
            case "keydown": case "keyup":
            {
                if (a.Length < 2) { error = $"'{a[0]}' needs a key"; break; }
                var codes = a[1].Split('+').Select(KeyCode).ToArray();
                if (codes.Any(c => c == InputCode.None)) { error = $"unknown key '{a[1]}'"; break; }
                var type = a[0].Equals("keydown", StringComparison.OrdinalIgnoreCase) ? PlatformEventType.KeyDown : PlatformEventType.KeyUp;
                foreach (var code in codes) Input.ProcessEvent(new PlatformEvent { Type = type, KeyCode = code });
                yield return true;
                break;
            }
            case "save":
                Save();
                yield return true;
                break;
            case "saves":
                _savesByItself = a[1] == "on";
                break;
            case "text":
                Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.TextInput, Text = string.Join(' ', a.Skip(1)) });
                yield return true;
                break;
            case "widgets":
            {
                var widgets = new List<WidgetInfo>();
                ElementTree.GetWidgets(widgets);
                foreach (var w in widgets)
                    if (w.Text.Length > 0)
                        Log.Info($"widget {w.ScreenRect.X:0},{w.ScreenRect.Y:0} {w.ScreenRect.Width:0}x{w.ScreenRect.Height:0} '{w.Text}'");
                break;
            }
            case "log":
                Log.Info("script: " + string.Join(' ', a.Skip(1)));
                break;
            case "state":
                _stepResult = State();
                if (_liveCall == null) Log.Info("script: " + _stepResult.ToJsonString());
                break;
            case "annotate":
            {
                var finished = false;
                AnnotateScript.Enqueue(a[1..], e =>
                {
                    error = e;
                    finished = true;
                });
                while (!finished) yield return true;
                _stepResult = AnnotateScript.Info();
                if (_liveCall == null) Log.Info("script: annotate: " + _stepResult.ToJsonString());
                break;
            }
#if DEBUG
            case "gpuremove":
            {
                // The D3D12 device removed at the next frame (as a GPU fault would), then a wait
                // (10 s at most) until device-lost recovery has replaced it.
                if (Graphics.Driver is not NoZ.Platform.D3D12.D3D12GraphicsDriver d3d12) { error = "gpuremove: the driver is not D3D12"; break; }
                var generation = Graphics.DeviceGeneration;
                d3d12.RequestDeviceRemovedTest();
                var until = Time.TotalTime + 10f;
                while (Graphics.DeviceGeneration == generation && Time.TotalTime < until) yield return true;
                if (Graphics.DeviceGeneration == generation) error = "gpuremove: the device was not replaced";
                break;
            }
#endif
            case "quit":
                Application.Quit();
                yield return true;
                break;
            case "window":
                Application.SetWindowSize((int)Float(a, 1), (int)Float(a, 2));
                for (var i = 0; i < 3; i++) yield return true;
                break;
            default:
                if (_verbs.TryGetValue(a[0], out var verb)) error = verb(a);
                else if (_asyncVerbs.TryGetValue(a[0], out var asyncVerb))
                {
                    Task<string?> task;
                    try { task = asyncVerb(a); }
                    catch (Exception e) { task = Task.FromResult<string?>(e.Message); }
                    while (!task.IsCompleted) yield return true;
                    error = task.IsCompletedSuccessfully ? task.Result : task.Exception?.InnerException?.Message ?? "cancelled";
                }
                else if (_jsonVerbs.TryGetValue(a[0], out var jsonVerb))
                {
                    try
                    {
                        _stepResult = jsonVerb(a);
                        if (_liveCall == null && _stepResult != null) Log.Info($"script: {a[0]}: {_stepResult.ToJsonString()}");
                    }
                    catch (Exception e) { error = e.Message; }
                }
                else error = $"unknown step '{a[0]}'";
                yield return true;
                break;
        }
        _stepError = error;
    }

    // What `state` answers, and a note's state (EditorRecorder).
    internal static JsonObject State()
    {
        var o = new JsonObject
        {
            ["document"] = Workspace.ActiveEditor?.Document.Name,
            ["editor"] = Workspace.ActiveEditor?.GetType().Name,
            ["selected"] = Workspace.SelectedCount,
            ["firstSelected"] = Workspace.GetFirstSelected()?.Name,
            ["collection"] = CollectionManager.VisibleCollection?.Name,
            ["window"] = new JsonArray(Application.WindowSize.X, Application.WindowSize.Y),
            ["mouse"] = new JsonArray(MathF.Round(Input.MousePosition.X), MathF.Round(Input.MousePosition.Y)),
            ["documents"] = Project.Documents.Count(),
            ["modified"] = new JsonArray(Project.Documents.Where(d => d.IsModified).Select(d => (JsonNode)d.Name).ToArray()),
            ["nested"] = Workspace.NestedState(),
        };
        foreach (var (key, state) in _states) o[key] = state();
        return o;
    }

    // Throws (the step fails) when a document couldn't be saved.
    public static void Save()
    {
        _saving = true;
        try
        {
            Project.SaveAll();
            if (Project.NotSaved.Count > 0) throw new IOException("not saved: " + string.Join("; ", Project.NotSaved));
        }
        finally { _saving = false; }
    }

    private static IEnumerator<bool> Click(string kind, Vector2 at)
    {
        var button = kind.Equals("rclick", StringComparison.OrdinalIgnoreCase) ? InputCode.MouseRight : InputCode.MouseLeft;
        var twice = kind.Equals("dclick", StringComparison.OrdinalIgnoreCase);
        Move(at.X, at.Y);
        yield return true;
        Button(button, true, 1);
        yield return true;
        Button(button, false, 1);
        yield return true;
        if (!twice) yield break;
        Button(button, true, 2);
        yield return true;
        Button(button, false, 2);
        yield return true;
    }

    // Moves the mouse to a point of the UI (its world units), for verbs that know where things are.
    public static void MoveToUI(Vector2 world)
    {
        var p = UI.Camera?.WorldToScreen(world) ?? world;
        Move(p.X, p.Y);
    }

    private static void Move(float x, float y) =>
        Input.ProcessEvent(new PlatformEvent { Type = PlatformEventType.MouseMove, MousePosition = new Vector2(x, y) });

    private static void Button(InputCode button, bool down, int clicks) =>
        Input.ProcessEvent(new PlatformEvent
        {
            Type = down ? PlatformEventType.MouseButtonDown : PlatformEventType.MouseButtonUp,
            MouseButton = button, MousePosition = Input.MousePosition, ClickCount = clicks,
        });

    private static WidgetInfo? FindWidget(string text, int index)
    {
        var widgets = new List<WidgetInfo>();
        ElementTree.GetWidgets(widgets);
        var exact = widgets.Where(w => w.Text.Equals(text, StringComparison.OrdinalIgnoreCase) && w.ScreenRect.Width > 0).ToList();
        if (exact.Count == 0) exact = widgets.Where(w => w.Text.Contains(text, StringComparison.OrdinalIgnoreCase) && w.ScreenRect.Width > 0).ToList();
        // A negative n counts back from the last drawn (-1: the topmost, e.g. a menu's item over a row).
        if (index < 0) return -index <= exact.Count ? exact[exact.Count + index] : null;
        // In reading order: top to bottom, left to right.
        exact = exact.OrderBy(w => w.ScreenRect.Y).ThenBy(w => w.ScreenRect.X).ToList();
        return index < exact.Count ? exact[index] : null;
    }

    private static InputCode KeyCode(string name)
    {
        name = name.Trim().ToLowerInvariant() switch
        {
            "ctrl" => "LeftCtrl", "shift" => "LeftShift", "alt" => "LeftAlt", "esc" => "Escape", "del" => "Delete",
            "return" => "Enter", "grave" or "backquote" or "`" or "~" => "Tilde", var other => other,
        };
        return Enum.TryParse<InputCode>("Key" + name, ignoreCase: true, out var code) ? code : InputCode.None;
    }

    public static Document? FindDocument(string asset)
    {
        var name = asset.Replace('\\', '/');
        foreach (var doc in Project.Documents)
            if (string.Equals(doc.Name, name, StringComparison.OrdinalIgnoreCase)) return doc;
        var full = Path.GetFullPath(Path.IsPathRooted(name) ? name : Path.Combine(Project.Path, name));
        foreach (var doc in Project.Documents)
            if (string.Equals(Path.GetFullPath(doc.Path), full, StringComparison.OrdinalIgnoreCase)) return doc;
        var stem = Path.GetFileNameWithoutExtension(name);
        foreach (var doc in Project.Documents)
            if (string.Equals(Path.GetFileNameWithoutExtension(doc.Path), stem, StringComparison.OrdinalIgnoreCase)) return doc;
        return null;
    }

    // A number the step needs: missing or not a number fails the step (it would act at 0).
    private static float Float(string[] a, int i)
    {
        if (i >= a.Length) throw new FormatException($"'{a[0]}' needs a number after {(i == 1 ? "it" : $"'{a[i - 1]}'")}");
        if (!float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) throw new FormatException($"'{a[i]}' is not a number");
        return v;
    }

    // Words, with "double quotes" around one that has spaces.
    private static string[] Split(string line)
    {
        var result = new List<string>();
        var i = 0;
        while (i < line.Length)
        {
            if (char.IsWhiteSpace(line[i])) { i++; continue; }
            if (line[i] == '"')
            {
                var end = line.IndexOf('"', i + 1);
                if (end < 0) end = line.Length;
                result.Add(line[(i + 1)..end]);
                i = end + 1;
                continue;
            }
            var start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
            result.Add(line[start..i]);
        }
        return [.. result];
    }
}
