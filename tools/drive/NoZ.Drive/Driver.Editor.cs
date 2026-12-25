//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// The NoZ editor kept running for a working copy (`--live <pipe>`, src/noz/src/NoZ.Editor/Automation/EditorLive.cs),
// as game_start keeps a game: editor_start once (built when its code changed, started in the
// background, ready when its project has loaded), then editor_exec / editor_screenshot as often
// as needed, each a call of EditorAutomation steps answered with each step's log and result and
// the screenshots it took, then editor_stop. One editor a working copy, on the pipe
// <game>-<hash>-editor; it quits by itself after idleSeconds without a call.
public static partial class Driver
{
    public static string EditorName { get; set; } = "editor";

    public static List<ToolDef> EditorDefs() =>
    [
        new("level_clearance",
            "Check rendered surfaces in the open NoZ level. Give box=[minX,minY,minZ,maxX,maxY,maxZ] in world coordinates or around=<placement> for the oriented bounds of a prop. Includes hidden placements and scenery without collision. Reports one world point per intersecting placement. A surface test, not solid containment. No edits or camera changes.",
            Schema(RootProp + """
                ,"box":{"type":"array","minItems":6,"maxItems":6,"items":{"type":"number"},"description":"World min then max, in metres."}
                ,"around":{"type":"string","description":"A placed mesh or entity. Excluded from the test."}
                ,"margin":{"type":"number","minimum":0,"description":"Expand each side by this many metres."}
                ,"against":{"type":"string","description":"Comma-separated placement names. Omit for all."}
                ,"requireClear":{"type":"boolean","description":"Fail on any intersection. Default false."}
                """),
            [], LevelClearance),
        new("level_seams",
            "Check the open level for same-facing, overlapping render triangles between a placement and its neighbours. Flags possible depth fighting. Reports the largest patch per neighbour and its world position. Use MeshConvert measure overlaps for faces within a single mesh.",
            Schema(RootProp + """
                ,"around":{"type":"string","description":"One or more placement names or prefixes with a trailing *, e.g. door_1,window_*. Each must match. Or all alone, every placement that draws, so new art joins a saved check."}
                ,"box":{"type":"array","minItems":6,"maxItems":6,"items":{"type":"number"},"description":"Only report overlap centres in this world box [minX,minY,minZ,maxX,maxY,maxZ]."}
                ,"against":{"type":"string","description":"Comma-separated other placement names. Default all."}
                ,"margin":{"type":"number","minimum":0,"description":"Maximum gap between almost coplanar faces in metres. Default 0.0001."}
                ,"requireClear":{"type":"boolean","description":"Fail when any triangle pair shares at least 1 square millimetre."}
                """, "around"),
            ["around"], LevelSeams),
        new("level_support",
            "Check contact with rendered surfaces in the open level. Defaults to upward support. Give the wall or ceiling's outward normal for mounted props. Does not edit or move objects.",
            Schema(RootProp + """
                ,"points":{"type":"array","minItems":1,"maxItems":64,"items":{"type":"array","minItems":3,"maxItems":3,"items":{"type":"number"}},"description":"Contacts as [[x,y,z],...]. Points are in world metres unless relativeTo is given."}
                ,"relativeTo":{"type":"string","description":"Optional placement whose local coordinates the points use."}
                ,"against":{"type":"string","description":"Comma-separated support placements. Default all. Can include the placement whose feet are checked."}
                ,"normal":{"type":"array","minItems":3,"maxItems":3,"items":{"type":"number"},"description":"Outward support normal [x,y,z] in world space even with relativeTo. Any finite nonzero direction. Default [0,1,0]."}
                ,"radius":{"type":"number","minimum":0,"description":"Also sample the corners of a square perpendicular to normal with this half-width in world metres. Default 0 tests just each centre."}
                ,"tolerance":{"type":"number","minimum":0,"description":"Distance along the normal in metres either side of each contact. Default 0.003."}
                ,"requireSupported":{"type":"boolean","description":"Fail when any sample lacks support."}
                """, "points"),
            [], LevelSupport),
        new("level_shots",
            "Find where a shot stops in the open level and nothing is drawn: the shot-only collision (role=shot) against the rendered surfaces, as the import builds them, unsaved edits included. Each solid's largest gap from each side (width x height in metres, an example world point), and where it stops shots well in front of what is drawn. From an eye or a review marker, also drawn surfaces a shot flies through, and each finding ends with the camera that puts its point in the middle, ready for camera_sheet. Advice: it never fails on what it finds, since a recess or an arched top can be meant. Entities' boxes are not in it. Does not edit or move objects.",
            Schema(RootProp + """
                ,"from":{"type":"string","enum":["all","x","-x","z","-z","y","-y","view","walk","holes"],"description":"The way the shots fly (x = toward +X). all, the default: the four sides and straight down. view: what the editor's perspective camera sees. walk: from a player's eye all over the walkable floor, down and around: the drawn floors and walls that hold a player and don't stop a shot (no impact is seen there), by part, largest first. holes: from the same places, standing and in a jump: where the look leaves the room through a wall or floor that holds a player and isn't drawn, with its size and a camera on it."}
                ,"eye":{"type":"array","minItems":5,"maxItems":6,"items":{"type":"number"},"description":"Instead of from: a given eye, [x,y,z,yaw,pitch] and optionally the vertical field of view (70), in degrees. Yaw 0 looks along -Z, 90 along -X; positive pitch looks up."}
                ,"marker":{"type":"string","description":"Instead of from: look through the level's own qa_* markers exactly as map_qa photographs them (eye height, pitch, yaw, field of view). One by name, or all. A large level has hundreds of lines for all: narrow it with names, box or min."}
                ,"names":{"type":"string","description":"Only these parts or placements, comma-separated. Each must exist."}
                ,"box":{"type":"array","minItems":6,"maxItems":6,"items":{"type":"number"},"description":"Only where the shot stops in this world box, [minX,minY,minZ,maxX,maxY,maxZ]."}
                ,"min":{"type":"number","minimum":0,"description":"The shortest side of a gap worth a line, in metres. Default 0.15; narrower strips (a bevel) are left out."}
                ,"inset":{"type":"number","minimum":0,"description":"How far the art may lie behind the solid, in metres. Default 0.25."}
                ,"step":{"type":"number","minimum":0.005,"maximum":1,"description":"Between samples along an axis, in metres. Default 0.05."}
                ,"recheck":{"type":"boolean","description":"With marker, eye or from=view: measure each gap once more from the same eye with its point in the middle of a close view, where a strip that only read as wide enough from afar drops out. The finding stays; a line under it says still there (the same solid, the same place, its new size) or gone, names other gaps in the close view apart, and gives the eye to repeat it. A count ends the log. About a second a gap. Default false."}
                ,"timeoutSeconds":{"type":"number","description":"How long the call may take (default 120)."}
                """),
            [], LevelShots),
        new("level_check",
            "Check the level already open in NoZ. Confirms it is saved, reads back exactly, resolves its pieces and has a current bake. Switches to Material Preview, restarts visible automatic effects from the exported files, checks for missing assets or drops and returns the current view. Pass effects to assert the playing count, or skipBake while drafting. No document reload, save, camera move or selection change. From a shell: drive level_check --effects 9.",
            Schema(RootProp + """
                ,"effects":{"type":"integer","minimum":0,"description":"Exact number of visible effects that should be playing."}
                ,"skipBake":{"type":"boolean","description":"Allow a stale or missing bake. Still report the bake state."}
                ,
                """ + MaxPxProp),
            [], LevelCheck),
        new("editor_start",
            "Start the NoZ editor on this working copy and keep it running, in the background (it never takes focus): built first when its code changed, then started with the live channel, and answered when its project has loaded and the workspace settled (a fresh worktree imports everything first: about 20 s; else about 5-12 s). Then drive it with editor_exec (steps) and editor_screenshot, and editor_stop when done; it quits by itself after idleSeconds without a call. Already running: answers its state at once (and opens `open` if given). Nothing is saved unless a step says `save` (or `key ctrl+s`). The worktree's git status is noted here so editor_stop can say what the editor changed.",
            Schema(RootProp + """
                ,"open":{"type":"string","description":"A document to open when ready (an asset name or path, e.g. crate or assets/prop/crate.mesh)."}
                ,"config":{"type":"string","enum":["Debug","Release"],"description":"Default Debug."}
                ,"window":{"type":"string","description":"Window size WxH (default 1600x1000)."}
                ,"idleSeconds":{"type":"number","description":"Quit after this long without a call (default 600; 0 never)."}
                ,"timeoutSeconds":{"type":"number","description":"How long to wait for the project to load (default 240)."}
                """),
            ["open"], EditorStart),

        new("editor_exec",
            "Run steps in the running editor (editor_start first) and get, per step, ok or its error, the log lines it wrote, a JSON verb's result, its time and frames, plus every screenshot a `shot` step took as an image. The steps are EditorAutomation's (src/noz/src/NoZ.Editor/Automation/EditorAutomation.cs and src/noz/docs/Vfx3D.md \"The editor\"): open <asset>, select <asset>, collection <name>, wait <s>, frames <n>, shot <png>, move/click/rclick/dclick/drag/wheel, clicktext <text>, key <name>[+...], text <chars>, widgets, state (where the editor is, as JSON), window <w> <h>, save, and every registered verb: meshweight, meshrig, meshpose, meshanim, meshselect, meshview, view3d, level, vfx, thumbnail, workspace, ... (src/noz/src/NoZ.Editor.Graphics3D/README.md). A call stops at its first failed step; the editor goes on, nothing latched. Write {out} in a step for a fresh folder (`shot {out}/a.png`). From a shell each argument is one step: drive editor_exec \"open crate\" \"meshweight stretch info\" \"shot {out}/s.png\".",
            Schema(RootProp + """
                ,"steps":{"type":"array","items":{"type":"string"},"description":"The steps, one a line, in order."}
                ,"file":{"type":"string","description":"Or a script file of steps (a step a line, # comments)."}
                ,"out":{"type":"string","description":"The folder {out} stands for (default: a new folder under %TEMP%\\<game>-mcp\\out)."}
                ,"pictures":{"type":"integer","description":"Most screenshots returned as images (default 4; the rest by path)."}
                ,"fullLog":{"type":"boolean","description":"Each step's log whole (default: the `Not saved: ...` list an `open` writes as a count, lines over 600 characters cut)."}
                ,"timeoutSeconds":{"type":"number","description":"How long the call may take (default 120)."}
                ,
                """ + MaxPxProp),
            ["steps**"], EditorExec),

        new("editor_screenshot",
            "The running editor's window as it is now, as an image (two frames are drawn first, so whatever the last call changed is shown).",
            Schema(RootProp + """
                ,"saveTo":{"type":"string","description":"Also keep the PNG at this path."}
                ,"frames":{"type":"integer","description":"Frames to draw before the capture (default 2)."}
                ,
                """ + MaxPxProp),
            [], EditorScreenshot),

        new("editor_stop",
            "Stop the running editor (it saves nothing that a `save` step did not), and say what changed in the worktree while it ran (files git sees changed that were not, or were otherwise, when editor_start noted the status). src/game/GameAssets.cs, which every editor run rewrites, is put back when it was unchanged at the start; keep=true leaves it. Other changes are listed, not touched.",
            Schema(RootProp + """
                ,"keep":{"type":"boolean","description":"Leave src/game/GameAssets.cs as the editor left it."}
                """),
            [], EditorStop),
    ];

    public static string EditorStatusFile(GameRoot root) => Path.Combine(Apps.Dir, $"{root.Hash}-{EditorName}.status.json");

    public static InstanceRecord? RunningEditor(GameRoot root)
    {
        var rec = Apps.Find(root, EditorName);
        if (rec == null) return null;
        if (rec.Pid != 0 && rec.IsAlive()) return rec;
        Apps.Remove(rec);
        return null;
    }

    public static InstanceRecord RequireEditor(GameRoot root) =>
        RunningEditor(root) ?? throw new ToolException($"No editor is running for {root.Path}: editor_start first.");

    public static async Task<DiagResponse> AskEditor(InstanceRecord rec, string cmd, JsonNode? args, TimeSpan timeout, CancellationToken ct)
    {
        await using var client = await DiagClient.ConnectAsync(rec.Pipe, TimeSpan.FromSeconds(10), rec.IsAlive, ct);
        return await client.RequestAsync(cmd, args, timeout, ct);
    }

    // ---- editor_start ----

    // The engine's (tools/eng), or the game's own while it has one. Both write the stamp <Short>.build.<configuration>.
    public static string BuildScript(GameRoot root) =>
        Path.Combine(root.Path, "eng", "build-if-needed.ps1") is var own && File.Exists(own) ? own
            : Path.Combine(root.Path, "src", "noz", "tools", "eng", "build-if-needed.ps1");

    public static async Task<ToolResult> EditorStart(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var sw = Stopwatch.StartNew();
        await using (var locked = await Apps.LockAsync(root, EditorName, ct))
        {
            if (RunningEditor(root) is { } running)
            {
                var o = new JsonObject { ["running"] = true, ["already"] = true, ["pid"] = running.Pid, ["pipe"] = running.Pipe, ["log"] = running.Log };
                var about = await AskEditor(running, "about", null, TimeSpan.FromSeconds(10), ct);
                o["about"] = about.Result?.DeepClone();
                if (File.Exists(running.Config) && File.GetLastWriteTimeUtc(running.Config) > running.StartedUtc)
                    o["note"] = "The editor was built again since this one started: editor_stop and editor_start to run the new build.";
                if (Str(a, "open") is { Length: > 0 } openNow)
                {
                    var opened = await AskEditor(running, "run", new JsonObject { ["steps"] = new JsonArray($"open {openNow}") }, TimeSpan.FromSeconds(60), ct);
                    o["open"] = opened.Ok ? opened.Result?.DeepClone() : opened.Error;
                }
                o["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2);
                return ToolResult.Text(Lines(o));
            }

            var config = Config(a);
            var project = Path.Combine(root.Path, "src", "noz", "src", "Hosts", "NoZ.Editor.Desktop", "NoZ.Editor.Desktop.csproj");
            var buildLog = Path.Combine(Instances.LogsDir, $"{root.Hash}-{EditorName}-build.log");
            var built = Stopwatch.StartNew();
            var code = await Launcher.RunAsync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", BuildScript(root), project, config],
                root.Path, buildLog, TimeSpan.FromMinutes(10), ct);
            if (code != 0) throw new ToolException($"The editor's build failed (exit {code?.ToString() ?? "timeout"}). {buildLog}:\n{Instances.LogTail(buildLog, 30)}");
            var stamp = Path.Combine(GameRoot.BuildDirOf(project, "obj"), $"{Game.Short}.build.{config}");
            var exe = File.Exists(stamp) ? File.ReadAllText(stamp).Trim() : "";
            if (!File.Exists(exe)) throw new ToolException($"The editor's build recorded no executable in {stamp}.");
            await EnsureImported(root, ct);
            var buildSeconds = built.Elapsed.TotalSeconds;

            // What git sees before the editor runs: editor_stop says what changed since.
            // A status that fails or times out leaves editor_stop without a list; the editor still starts.
            string? statusProblem = null;
            try { await File.WriteAllTextAsync(EditorStatusFile(root), (await GitStatusAsync(root, ct)).ToJsonString(), ct); }
            catch (ToolException e)
            {
                File.Delete(EditorStatusFile(root));
                statusProblem = e.Message;
            }

            var window = Str(a, "window") ?? "1600x1000";
            var idle = Num(a, "idleSeconds") ?? IdleSeconds;
            var log = Path.Combine(Instances.LogsDir, $"{root.Hash}-{EditorName}.log");
            var pipe = root.PipeFor(EditorName);
            // Always in the background: the person at this machine keeps the keyboard.
            var (pid, ticks) = Launcher.Start(exe, ["--background", "--window", window, "--log-console", "--live", pipe, "--live-idle", Inv(idle), "--project", root.Path], root.Path, log);
            var rec = new InstanceRecord
            {
                Name = EditorName, Root = root.Path, Hash = root.Hash, Pid = pid, StartTicks = ticks, Pipe = pipe, Config = exe, Log = log, StartedUtc = DateTime.UtcNow,
            };
            Apps.Save(rec);

            var started = Stopwatch.StartNew();
            var timeout = Seconds(a, "timeoutSeconds") ?? TimeSpan.FromSeconds(240);
            JsonNode? last = null;
            try
            {
                await using var client = await DiagClient.ConnectAsync(pipe, TimeSpan.FromSeconds(60), rec.IsAlive, ct);
                var connected = started.Elapsed.TotalSeconds;
                while (true)
                {
                    var about = await client.RequestAsync("about", null, TimeSpan.FromSeconds(10), ct);
                    last = about.Result;
                    if (about.Ok && about.Result?["ready"]?.GetValue<bool>() == true) break;
                    if (started.Elapsed > timeout) throw new ToolException($"The editor did not get ready within {timeout.TotalSeconds:0} s (it is still running: editor_stop, or editor_start again to wait more). Log tail ({log}):\n{Instances.LogTail(log, 20)}");
                    await Task.Delay(200, ct);
                }
                var o = new JsonObject
                {
                    ["running"] = true, ["pid"] = pid, ["pipe"] = pipe, ["log"] = log, ["config"] = config,
                    ["buildSeconds"] = Math.Round(buildSeconds, 1), ["pipeSeconds"] = Math.Round(connected, 1), ["readySeconds"] = Math.Round(started.Elapsed.TotalSeconds, 1),
                };
                if (Str(a, "open") is { Length: > 0 } open)
                {
                    var opened = await client.RequestAsync("run", new JsonObject { ["steps"] = new JsonArray($"open {open}") }, TimeSpan.FromSeconds(60), ct);
                    o["open"] = opened.Ok ? opened.Result?["ok"]?.DeepClone() ?? false : opened.Error;
                    if (opened.Ok && opened.Result?["ok"]?.GetValue<bool>() != true) o["openError"] = opened.Result?["error"]?.DeepClone();
                }
                if (statusProblem != null) o["gitStatus"] = $"not noted ({statusProblem}): editor_stop can't say what changed";
                o["about"] = last?.DeepClone();
                o["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
                return ToolResult.Text(Lines(o));
            }
            catch (ProcessGoneException)
            {
                Apps.Remove(rec);
                throw new ToolException($"The editor exited after {started.Elapsed.TotalSeconds:0.0} s, before it answered. Log tail ({log}):\n{Instances.LogTail(log, 40)}");
            }
            catch (ToolException) when (!rec.IsAlive())
            {
                Apps.Remove(rec);
                throw new ToolException($"The editor exited after {started.Elapsed.TotalSeconds:0.0} s. Log tail ({log}):\n{Instances.LogTail(log, 40)}");
            }
        }
    }

    // ---- editor_exec ----

    public static string Placement(string name) => name.Length > 0 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')
        ? name : throw new ToolException("Expected a placement name, e.g. truck_1.");

    public static string Against(JsonObject a) =>
        string.Join(",", (Str(a, "against") ?? "all").Split(',', StringSplitOptions.TrimEntries).Select(Placement));

    public static string SurfaceDistance(JsonObject a, string key, double fallback)
    {
        var value = (float)(Num(a, key) ?? fallback);
        if (!float.IsFinite(value) || value < 0) throw new ToolException($"Expected a finite nonnegative {key}.");
        return value.ToString(CultureInfo.InvariantCulture);
    }

    public static Task<ToolResult> CheckSurfaces(JsonObject a, string step, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        return RunEditorSteps(root, RequireEditor(root), ["level expect pieces", step], a, ct);
    }

    public static Task<ToolResult> LevelSeams(JsonObject a, CancellationToken ct)
    {
        var check = Bool(a, "requireClear") ? " expect-clear" : "";
        var box = a["box"] == null ? "" : " box " + SurfaceBox(a);
        var anchors = ReqStr(a, "around").Split(',', StringSplitOptions.TrimEntries)
            .Select(name => name.EndsWith('*') ? Placement(name[..^1]) + "*" : Placement(name));
        var step = $"level seams {string.Join(',', anchors)} {SurfaceDistance(a, "margin", 0.0001)} {Against(a)}{box}{check}";
        return CheckSurfaces(a, step, ct);
    }

    public static Task<ToolResult> LevelSupport(JsonObject a, CancellationToken ct)
    {
        if (a["points"] is not JsonArray { Count: >= 1 and <= 64 } points)
            throw new ToolException("Give 1 to 64 contact points.");
        var frame = Placement(Str(a, "relativeTo") ?? "world");
        var step = $"level support {frame} {Against(a)} {SurfaceDistance(a, "radius", 0)} {SurfaceDistance(a, "tolerance", 0.003)}";
        if (a.ContainsKey("normal")) step += " normal " + Vector(a["normal"], true);
        foreach (var point in points) step += " " + Vector(point, false);
        if (Bool(a, "requireSupported")) step += " expect-supported";
        return CheckSurfaces(a, step, ct);

        static string Vector(JsonNode? node, bool normal)
        {
            var label = normal ? "normal" : "contact";
            if (node is not JsonArray { Count: 3 } xyz) throw new ToolException($"Expected [x,y,z] for each {label}.");
            var values = xyz.Select(v => v?.GetValueKind() == JsonValueKind.Number &&
                float.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n)
                ? n : throw new ToolException($"Expected finite numbers for the {label}.")).ToArray();
            if (normal && values.All(n => n == 0)) throw new ToolException("Expected a nonzero world normal.");
            return string.Join(" ", values.Select(n => n.ToString(CultureInfo.InvariantCulture)));
        }
    }

    public static Task<ToolResult> LevelShots(JsonObject a, CancellationToken ct)
    {
        var from = Str(a, "from") ?? "all";
        if (from is not ("all" or "x" or "-x" or "z" or "-z" or "y" or "-y" or "view" or "walk" or "holes")) throw new ToolException("Expected from as all, walk, holes, view or an axis: x, -x, z, -z, y, -y.");
        if (a["eye"] != null)
        {
            if (a["from"] != null) throw new ToolException("Give from or eye, not both.");
            if (a["eye"] is not JsonArray { Count: 5 or 6 } eye) throw new ToolException("Give eye=[x,y,z,yaw,pitch] and optionally the field of view.");
            from = "eye " + string.Join(" ", eye.Select(v => v?.GetValueKind() == JsonValueKind.Number &&
                float.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n)
                ? n.ToString(CultureInfo.InvariantCulture) : throw new ToolException("The eye's values must be finite numbers.")));
        }
        if (Str(a, "marker") is { } marker)
        {
            if (a["from"] != null || a["eye"] != null) throw new ToolException("Give marker, from or eye, not two of them.");
            from = "marker " + Placement(marker);
        }
        var step = "level shots " + from;
        if (Str(a, "names") is { } names) step += " names " + string.Join(',', names.Split(',', StringSplitOptions.TrimEntries).Select(Placement));
        foreach (var key in new[] { "step", "min", "inset" })
            if (a[key] != null) step += $" {key} {SurfaceDistance(a, key, 0)}";
        if (a["box"] != null) step += " box " + SurfaceBox(a);
        if (Bool(a, "recheck"))
        {
            if (!from.StartsWith("eye ") && !from.StartsWith("marker ") && from != "view") throw new ToolException("recheck looks through an eye: give marker, eye or from=view.");
            step += " recheck";
        }
        return CheckSurfaces(a, step, ct);
    }

    public static string SurfaceBox(JsonObject a)
    {
        if (a["box"] is not JsonArray { Count: 6 } corners) throw new ToolException("Give box=[minX,minY,minZ,maxX,maxY,maxZ].");
        var values = corners.Select(v => v?.GetValueKind() == JsonValueKind.Number &&
            float.TryParse(v.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n)
            ? n : throw new ToolException("Box coordinates must be finite numbers.")).ToArray();
        for (var i = 0; i < 3; i++)
            if (values[i] >= values[i + 3]) throw new ToolException("Each box minimum must be below the corresponding maximum.");
        return string.Join(" ", values.Select(v => v.ToString(CultureInfo.InvariantCulture)));
    }

    public static Task<ToolResult> LevelClearance(JsonObject a, CancellationToken ct)
    {
        var around = Str(a, "around");
        if ((around != null) == (a["box"] != null)) throw new ToolException("Give either around or box.");
        var query = around == null ? "box " + SurfaceBox(a) : "around " + Placement(around);
        var check = Bool(a, "requireClear") ? " expect-clear" : "";
        var step = $"level clearance {query} {SurfaceDistance(a, "margin", 0)} {Against(a)}{check}";
        return CheckSurfaces(a, step, ct);
    }

    public static Task<ToolResult> LevelCheck(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var count = Num(a, "effects");
        if (count is { } n && (n < 0 || n > int.MaxValue || !double.IsInteger(n)))
            throw new ToolException("effects must be a non-negative integer.");
        var expected = count?.ToString(CultureInfo.InvariantCulture) ?? "ok";
        List<string> steps =
        [
            "level expect unmodified", "level expect canonical", "level expect pieces",
            "view3d shading material", "level effects reload", "frames 18", "level info", "level bake state",
            $"level effects expect {expected}", "level expect unmodified", "shot {out}/level.png"
        ];
        if (!Bool(a, "skipBake")) steps.Add("level expect bake current");
        return RunEditorSteps(root, RequireEditor(root), steps, a, ct);
    }

    public static async Task<ToolResult> EditorExec(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var rec = RequireEditor(root);
        var steps = a["steps"] switch
        {
            JsonArray list => list.Select(x => x is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : x?.ToJsonString() ?? "").ToList(),
            JsonValue one when one.GetValueKind() == JsonValueKind.String => one.GetValue<string>().Split('\n').Select(l => l.TrimEnd('\r')).ToList(),
            _ => [],
        };
        if (Str(a, "file") is { Length: > 0 } file)
        {
            var full = Path.GetFullPath(file, root.Path);
            if (!File.Exists(full)) throw new ToolException($"No script at {full}.");
            steps.AddRange(await File.ReadAllLinesAsync(full, ct));
        }
        if (steps.Count == 0) throw new ToolException("Give steps=[\"open crate\", \"shot {out}/a.png\"] (from a shell: each argument a step), or file=<script>. `state` says where the editor is.");
        return await RunEditorSteps(root, rec, steps, a, ct);
    }

    public static async Task<ToolResult> RunEditorSteps(GameRoot root, InstanceRecord rec, List<string> steps, JsonObject a, CancellationToken ct,
        string? replay = null, JsonObject? setup = null, Func<JsonObject, string, Task<string>>? sheet = null)
    {
        string? outDir = null;
        if (steps.Any(s => s.Contains("{out}", StringComparison.Ordinal)) || Str(a, "out") != null)
        {
            outDir = Str(a, "out") is { Length: > 0 } given ? Path.GetFullPath(given, root.Path) : NewOutDir("editor");
            Directory.CreateDirectory(outDir);
            steps = steps.Select(s => s.Replace("{out}", outDir, StringComparison.Ordinal)).ToList();
        }
        var sw = Stopwatch.StartNew();
        var timeout = Seconds(a, "timeoutSeconds") ?? TimeSpan.FromSeconds(120);
        DiagResponse answer;
        try
        {
            answer = await AskEditor(rec, "run", new JsonObject { ["steps"] = new JsonArray(steps.Select(s => (JsonNode)s).ToArray()) }, timeout, ct);
        }
        catch (ProcessGoneException)
        {
            Apps.Remove(rec);
            throw new ToolException($"The editor has exited. Log tail ({rec.Log}):\n{Instances.LogTail(rec.Log, 30)}");
        }
        if (!answer.Ok || answer.Result is not JsonObject result)
            throw new ToolException($"The editor refused the call: {answer.Error}");
        // A framing pass may need to measure the posed scene before choosing the shot.
        // Return both batches as one sequence that can be repeated in the editor.
        if (setup != null)
        {
            result["steps"] = new JsonArray(setup["steps"]!.AsArray().Concat(result["steps"]!.AsArray()).Select(s => s?.DeepClone()).ToArray());
            result["ms"] = Math.Round(setup["ms"]!.GetValue<double>() + result["ms"]!.GetValue<double>(), 1);
            result["frames"] = setup["frames"]!.GetValue<int>() + result["frames"]!.GetValue<int>();
        }
        var r = new ToolResult { IsError = result["ok"]?.GetValue<bool>() != true };
        var o = EditorDigest(result, Bool(a, "fullLog"));
        if (replay != null) o["replay"] = replay;
        if (outDir != null) o["out"] = outDir;
        var pictures = new JsonArray();
        var maxPx = Pictures.Limit(Num(a, "max_px"));
        var most = (int)(Num(a, "pictures") ?? 4);
        if (sheet != null && !r.IsError && outDir != null)
        {
            var path = await sheet(result, outDir);
            pictures.Add(Pictures.Attach(r, path, maxPx));
            o["shots"] = result["shots"]?.DeepClone();
        }
        else
        {
            foreach (var shot in result["shots"] as JsonArray ?? [])
            {
                var path = shot?.GetValue<string>() ?? "";
                if (!File.Exists(path)) continue;
                if (r.Images.Count < most) pictures.Add(Pictures.Attach(r, path, maxPx));
                else pictures.Add(new JsonObject { ["path"] = path, ["note"] = "not sent (pictures=<n> raises the limit)" });
            }
        }
        if (pictures.Count > 0) o["pictures"] = pictures;
        o["seconds"] = Math.Round(sw.Elapsed.TotalSeconds + (setup?["ms"]?.GetValue<double>() ?? 0) / 1000, 2);
        r.Texts.Add(Lines(o));
        return r;
    }

    // The editor's answer to a call, a step a line: its line, ok or error, its log, a verb's result.
    // A step's log is what the step did: the "Not saved: <every document>" list an automated `open`
    // writes becomes a count, and a very long line is cut (fullLog keeps both whole).
    public static string LogLine(string line, bool full)
    {
        if (full) return line;
        var m = System.Text.RegularExpressions.Regex.Match(line, @"^(Not saved[^:]*): (.+)$");
        if (m.Success)
        {
            var names = m.Groups[2].Value.Split(", ");
            return $"{m.Groups[1].Value}: {names.Length} document(s)" + (names.Length > 3 ? $", {string.Join(", ", names.Take(3))}, ... (fullLog=true lists them)" : ": " + m.Groups[2].Value);
        }
        return line.Length > 600 ? line[..560] + $" ... (+{line.Length - 560} characters: fullLog=true)" : line;
    }

    public static JsonObject EditorDigest(JsonObject result, bool fullLog = false)
    {
        var o = new JsonObject { ["ok"] = result["ok"]?.DeepClone() };
        if (result["error"] != null) o["error"] = result["error"]!.DeepClone();
        if (result["skipped"] != null) o["skipped"] = result["skipped"]!.DeepClone();
        var steps = new JsonArray();
        foreach (var s in result["steps"] as JsonArray ?? [])
        {
            var row = new JsonObject { ["step"] = s?["step"]?.DeepClone() };
            if (s?["error"] is { } error) row["error"] = error.DeepClone();
            if (s?["log"] is JsonArray log && log.Count > 0)
            {
                // The editor's own echo of a step is dropped; the rest is what the step said.
                var said = log.Select(x => x?.GetValue<string>() ?? "").Where(l => !l.StartsWith("script: saved ", StringComparison.Ordinal)).ToList();
                if (said.Count > 0) row["log"] = new JsonArray(said.Select(l => (JsonNode)LogLine(l.StartsWith("script: ", StringComparison.Ordinal) ? l[8..] : l, fullLog)).ToArray());
            }
            if (s?["result"] is { } value) row["result"] = value.DeepClone();
            row["ms"] = s?["ms"]?.DeepClone();
            if (s?["frames"] is JsonValue f && f.TryGetValue<int>(out var frames) && frames > 1) row["frames"] = frames;
            steps.Add(row);
        }
        o["steps"] = steps;
        o["ms"] = result["ms"]?.DeepClone();
        o["frames"] = result["frames"]?.DeepClone();
        if (result["otherThreads"] is JsonArray other) o["otherThreads"] = other.DeepClone();
        return o;
    }

    // ---- editor_screenshot ----

    public static async Task<ToolResult> EditorScreenshot(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var rec = RequireEditor(root);
        Directory.CreateDirectory(Instances.ShotsDir);
        PruneShots();
        var path = Str(a, "saveTo") is { Length: > 0 } save ? Path.GetFullPath(save, root.Path) : Path.Combine(Instances.ShotsDir, $"{root.Hash}-{EditorName}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        var frames = (int)(Num(a, "frames") ?? 2);
        var steps = new List<string>();
        if (frames > 0) steps.Add($"frames {frames}");
        steps.Add($"shot \"{path}\"");
        return await RunEditorSteps(root, rec, steps, a, ct);
    }

    // ---- editor_stop ----

    public static async Task<ToolResult> EditorStop(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var o = await StopEditorAsync(root, Bool(a, "keep"), ct);
        return ToolResult.Text(Lines(o));
    }

    public static async Task<JsonObject> StopEditorAsync(GameRoot root, bool keep, CancellationToken ct)
    {
        await using var locked = await Apps.LockAsync(root, EditorName, ct);
        var o = new JsonObject();
        var rec = RunningEditor(root);
        if (rec == null) o["running"] = false;
        else
        {
            var sw = Stopwatch.StartNew();
            try { await AskEditor(rec, "quit", null, TimeSpan.FromSeconds(5), ct); }
            catch (Exception e) when (e is ToolException or ProcessGoneException or IOException) { }
            if (!await Apps.WaitExitAsync(rec, TimeSpan.FromSeconds(15), ct))
            {
                Apps.Kill(rec.Pid);
                o["killed"] = true;
            }
            Apps.Remove(rec);
            o["stopped"] = rec.Pid;
            o["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 1);
        }
        // What changed since editor_start noted the worktree.
        var file = EditorStatusFile(root);
        if (!File.Exists(file))
        {
            o["changes"] = "unknown: no status noted by editor_start";
            return o;
        }
        var before = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject ?? [];
        JsonObject after;
        try { after = await GitStatusAsync(root, ct); }
        catch (ToolException e)
        {
            o["changes"] = "unknown: " + e.Message;
            return o;
        }
        var changed = ChangedSince(before, after);
        var restored = new JsonArray();
        const string assets = "src/game/GameAssets.cs";
        if (!keep && changed.Contains(assets) && !before.ContainsKey(assets))
        {
            var code = await Launcher.RunAsync("git", ["-C", root.Path, "checkout", "--", assets], root.Path, Path.Combine(Instances.LogsDir, $"{root.Hash}-git.log"), TimeSpan.FromSeconds(30), ct);
            if (code == 0)
            {
                restored.Add(assets);
                changed.Remove(assets);
            }
        }
        if (restored.Count > 0) o["restored"] = restored;
        o["changed"] = new JsonArray(changed.Select(p => (JsonNode)p).ToArray());
        if (changed.Count > 0)
            o["note"] = "Changed in the worktree while the editor ran (by it, or by anything else at the time): review before committing; .meta workspace positions and src/game/GameAssets.cs are never to be committed by accident. What is under src/noz is the engine's, a repository of its own: AGENTS.md \"Changing the engine\".";
        File.Delete(file);
        return o;
    }

    // `git status` as path -> a print of the file's state now ("XY" and a hash of its bytes), so a
    // file that changed again while already modified is seen too.
    //
    // Run as a short helper (Processes.RunAsync): its stdin a pipe of its own, closed, never the
    // server's (the MCP channel). On Windows the server's stdin is a synchronous pipe with the
    // server's own read always pending on it; a child that inherits it and so much as asks what it
    // is (git's runtime does at start) waits behind that read, i.e. until the next MCP message,
    // which never comes while the call waits on git: 2026-12-20, every editor_start under the server
    // stuck in git status while the same command returned at once from a shell. Also no optional
    // locks (a status never takes the index lock), no prompts, and a time limit that kills it.
    public static readonly TimeSpan GitStatusTimeout = TimeSpan.FromSeconds(60);
    public static readonly Dictionary<string, string> GitQuiet = new() { ["GIT_OPTIONAL_LOCKS"] = "0", ["GIT_TERMINAL_PROMPT"] = "0" };

    public static async Task<JsonObject> GitStatusAsync(GameRoot root, CancellationToken ct)
    {
        var o = new JsonObject();
        // The engine is a repository of its own (a submodule): its changed files are told one by one, as ours are,
        // and "src/noz" itself only when it stands on another commit.
        await GitStatusAsync(root.Path, "", o, ct);
        if (Path.Exists(Path.Combine(root.Path, EngineFolder, ".git"))) await GitStatusAsync(root.Path, EngineFolder, o, ct);
        return o;
    }

    public const string EngineFolder = "src/noz/";

    public static async Task GitStatusAsync(string root, string folder, JsonObject o, CancellationToken ct)
    {
        var r = await Processes.RunAsync("git", ["-C", Path.Combine(root, folder), "status", "--porcelain=v1", "-z", "--ignore-submodules=dirty"], root, GitStatusTimeout, ct, GitQuiet);
        if (r.Code != 0) throw new ToolException($"git status failed ({r.Code}): {r.Stderr}");
        var text = r.Stdout;
        var entries = text.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < entries.Length; i++)
        {
            var e = entries[i];
            if (e.Length < 4) continue;
            var xy = e[..2];
            var path = folder + e[3..];
            // A rename's second entry is its old path.
            if (xy[0] is 'R' or 'C') i++;
            var full = Path.Combine(root, path);
            string print = xy;
            try
            {
                if (File.Exists(full)) print += " " + Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(full, ct)), 0, 8);
            }
            catch (IOException) { }
            o[path] = print;
        }
    }

    public static List<string> ChangedSince(JsonObject before, JsonObject after)
    {
        var changed = new List<string>();
        foreach (var (path, now) in after)
            if (before[path]?.GetValue<string>() != now?.GetValue<string>()) changed.Add(path);
        // Modified at the start and clean now: changed back (by a checkout, or the editor's own save).
        foreach (var (path, _) in before)
            if (!after.ContainsKey(path)) changed.Add(path);
        changed.Sort(StringComparer.Ordinal);
        return changed;
    }
}
