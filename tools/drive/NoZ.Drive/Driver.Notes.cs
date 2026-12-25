//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Drive;

// The notes a person left with F11 in the game or the editor (src/noz/docs/Annotate.md): folders
// under artifacts/notes, each with note.md, marked.png, shot.png and state.json. `notes` lists the
// open ones, `notes <note>` shows one, `notes done <note>` puts it away in artifacts/notes/done.
public static partial class Driver
{
    public const int NoteStateChars = 400;     // of one entry of the state in the answer; state.json has the rest
    public const int NoteCrops = 9;

    public static List<ToolDef> NotesDefs() =>
    [
        new("notes",
            "The notes the user left with F11 in the game or the editor: a picture with red marks, their words, and where they were (screen, level, position; editor, document, mode, clip and frame, bone, view), what is under each mark, and the steps back there. No argument: the open notes, newest first, each with its text and place. note=<name> (or `latest`, or part of a name): its note.md, the recorded state in short, the marked picture and each mark enlarged, as images. done=true (or `done <name>`): fixed, so the note moves to artifacts/notes/done. When the user says they have notes: list them, show each, start from what it recorded (its \"Back there\" steps), and mark it done once it is fixed. In a worktree the main checkout's notes are listed too: that is where the user plays. From a shell: drive notes, drive notes latest, drive notes done 20261215-213631-editor.",
            Schema(RootProp + """
                ,"note":{"type":"string","description":"A note's name as listed, the part of it that is enough (213631), or latest. `done <name>` marks it done."}
                ,"done":{"type":"boolean","description":"Move the specified note or notes to artifacts/notes/done."}
                ,"names":{"type":"array","minItems":1,"items":{"type":"string"},"description":"Only with done=true. Exact full names of reviewed notes. Validates the entire list first. From a shell use drive notes done <full-name> <full-name> ..."}
                ,
                """ + MaxPxProp),
            ["note*"], NotesTool),
        new("note_shot",
            "Recheck a game F11 note on an instance already running the recorded level. Sets freecam to the saved eye, pitch, yaw and field of view, then returns a fresh screenshot. Leaves freecam held for inspection (exec <name> freecam off to release). Does not move the player, change the HUD, replay gameplay, run note text or mark it done. From a shell: drive note_shot host 132943 --width 1200.",
            Schema(RootProp + "," + NameProp + """
                ,"note":{"type":"string","description":"Game note name, unique fragment or latest, as for notes."}
                ,"width":{"type":"integer","description":"Image width in px. Default 640."}
                ,"saveTo":{"type":"string","description":"Also copy the PNG to this path."}
                """, "name", "note"),
            ["name", "note"], NoteShot),
        new("note_review",
            "Capture the open F11 game notes for the loaded level in time order, or give specific notes. Saves live views, an offline before/after page, original marks when present, a JSON manifest and contact sheets. Uses only numeric cameras. By default freecam stays held on the last view. With clean=true hide overlays and restore the original camera and display settings afterwards. No change to game phase, player or note status. Use a prior review folder as baseline for matched comparisons. From a shell: drive note_review host --width 1200, or drive note_review host 132943 133040 --baseline artifacts/shots/before.",
            Schema(RootProp + "," + NameProp + """
                ,"notes":{"type":"array","items":{"type":"string"},"description":"Optional ordered note names or unique fragments. May include completed notes."}
                ,"width":{"type":"integer","minimum":1,"maximum":4096,"description":"Width of saved views. Default 1200."}
                ,"clean":{"type":"boolean","description":"Hide the HUD and what else the game draws over the picture, then restore both and the original camera. A caption with hud=true keeps the HUD for that view."}
                """ + (Game.NoteReplay is { } replay ? $$"""
                ,"{{replay.Name}}":{"type":"boolean","description":{{JsonSerializer.Serialize("With clean, " + replay.Says)}}}
                """ : "") + """

                ,"out":{"type":"string","description":"New or empty output folder. Default under artifacts/shots."}
                ,"baseline":{"type":"string","description":"Folder with <note>.png for each view. Default uses each original F11 shot."}
                ,"replay":{"type":"string","description":"Prior review folder. Reuse its exact note IDs, order, titles and numeric close-ups, comparing with its captured views. Reads the original notes, even in Done. Replaces notes and baseline."}
                ,"captions":{"type":"string","description":"Optional JSON keyed by note name. Each entry can supply title, summary, hud, audio (a sound_take WAV beside the JSON) and a detail PNG filename beside the JSON, detailCamera [x,y,z,pitch,yaw,fovY] or gallery (object mapping 2–24 labels to PNG filenames beside the JSON). Set captureFrom to a review subfolder beside the JSON to reuse a matching after-view of a transient state."}
                ,
                """ + MaxPxProp, "name"),
            ["name", "notes*"], NoteReview),
        new("note_export",
            "Turn a saved note_review into a folder for static hosting or a ZIP for offline sharing. Writes a local page, lossless WebP views and thumbnails. Omits camera data and note IDs. Set marks to include raw feedback and marked screenshots. No upload, game connection or note changes. From a shell: drive note_export artifacts/shots/review --out artifacts/shots/review.zip.",
            Schema(RootProp + """
                ,"review":{"type":"string","description":"Saved note_review folder containing review.json and its PNGs."}
                ,"also":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":15,"description":"Append these saved review folders in order. They may show different levels."}
                ,"out":{"type":"string","description":"New folder or a filename ending in .zip. Defaults to a unique folder under artifacts/shots."}
                ,"marks":{"type":"boolean","description":"Include original note text and marked images. Default false."}
                ,"audio":{"type":"boolean","description":"Include explicitly attached game mix WAVs. Default false."}
                """, "review"),
            ["review"], NoteExport),
        new("sound_take",
            "Record 1–30 seconds of this game's stereo mixer, including in muted diagnostics. Saves mix.wav and a timed event report. Optionally trigger one exec command, play timed inputs, filter by reason prefix and check the exact cue order. Replaces any previous spatial capture on this instance. No desktop or microphone audio.",
            Schema(RootProp + "," + NameProp + """
                ,"seconds":{"type":"integer","minimum":1,"maximum":30,"description":"Duration of this recording in seconds."}
                ,"trigger":{"type":"string","description":"Optional single game exec line to run as the recording starts. Its effects on the game will persist."}
                ,"inputs":{"type":"array","maxItems":32,"description":"Timed player inputs on the recorded instance, in ascending milliseconds from recording start. Same buttons and axes as cmd. Each action waits for its scheduled start and the previous action to finish. Example [{\"atMs\":200,\"frames\":8,\"attack\":true,\"aimAt\":42}].",
                "items":{"type":"object","additionalProperties":false,"required":["atMs","frames"],"properties":{"atMs":{"type":"integer","minimum":0}
                """ + InputProps + """
                }}}
                ,"prefix":{"type":"string","description":"Keep log events with this reason prefix, e.g. ui. The WAV always contains the full mix."}
                ,"expect":{"type":"string","description":"Ordered comma-separated reasons, including repeated cues. A mismatch fails after writing the files."}
                ,"out":{"type":"string","description":"New or empty directory for mix.wav and events.json."}
                """, "name", "seconds"),
            ["name", "seconds"], SoundTake),
        new("camera_sheet",
            "Scout camera positions or sample motion at a fixed camera while the level keeps simulating. Saves up to 12 stills, cameras.json, a contact sheet and, for repeated samples, timing.json. Hides what the game draws over the picture, the HUD too unless asked for, then restores the original camera and display.",
            Schema(RootProp + "," + NameProp + """
                ,"level":{"type":"string","description":"Expected level name."}
                ,"cameras":{"type":"array","minItems":1,"maxItems":12,"items":{"type":"array","minItems":6,"maxItems":6,"items":{"type":"number"}},"description":"One [x,y,z,pitch,yaw,verticalFov] per view. Angles in degrees."}
                ,"samples":{"type":"integer","minimum":1,"maximum":12,"description":"Stills per position, in sequence. Default 1. Up to 12 stills total."}
                ,"intervalMs":{"type":"integer","minimum":1,"maximum":2000,"description":"Requested time between repeated samples of a pose in ms, including capture time. Default 300. Requires samples > 1."}
                ,"width":{"type":"integer","minimum":64,"maximum":2048,"description":"Width per PNG. Default 960."}
                ,"hud":{"type":"boolean","description":"Show the HUD in these views. Default false."}
                ,"out":{"type":"string","description":"New or empty directory. Defaults to a fresh temporary folder."}
                ,
                """ + MaxPxProp, "name", "level", "cameras"),
            ["name", "level", "cameras"], CameraSheet),
    ];

    public sealed record Note(string Folder, string Checkout, bool Done)
    {
        public string Name => Path.GetFileName(Folder);
    }

    public static Task<ToolResult> NotesTool(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var checkouts = NoteCheckouts(root.Path);
        var asked = (Str(a, "note") ?? "").Trim();
        var done = Bool(a, "done");
        if (asked == "done" || asked.StartsWith("done ", StringComparison.Ordinal))
        {
            done = true;
            asked = asked[4..].Trim();
        }
        if (a["names"] != null)
        {
            if (!done || asked.Length > 0 || a["names"] is not JsonArray { Count: > 0 } names)
                throw new ToolException("Use names with done=true and no single note. Supply at least one full name.");
            return Task.FromResult(FinishNotes(checkouts, names.Select(n => n?.ToString() ?? "")));
        }
        if (done && asked.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } batch)
            return Task.FromResult(FinishNotes(checkouts, batch));
        if (asked.Length == 0)
            return Task.FromResult(done ? throw new ToolException("Which note is done? notes lists them; done takes one name.") : ListNotes(checkouts));
        var note = FindNote(checkouts, asked, includeDone: !done);
        return Task.FromResult(done ? NoteDone(note) : ShowNote(note, Pictures.Limit(Num(a, "max_px"))));
    }

    // The working copy, then the main one when this is a worktree of it: people play and edit
    // there, whatever worktree the agent that fixes it works in.
    public static List<string> NoteCheckouts(string root)
    {
        var found = new List<string> { root };
        var link = Path.Combine(root, ".git");
        if (!File.Exists(link)) return found;
        var text = File.ReadAllText(link).Trim();
        if (!text.StartsWith("gitdir:", StringComparison.Ordinal)) return found;
        // <main>/.git/worktrees/<name>
        var main = new DirectoryInfo(Path.GetFullPath(text[7..].Trim(), root)).Parent?.Parent?.Parent;
        if (main != null && main.Exists && !string.Equals(Path.TrimEndingDirectorySeparator(main.FullName), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
            found.Add(main.FullName);
        return found;
    }

    // Newest first: the names begin with the time. A name that starts with a dot is a note still being written.
    public static List<Note> NotesIn(List<string> checkouts, bool done)
    {
        var notes = new List<Note>();
        foreach (var checkout in checkouts)
        {
            var dir = Path.Combine(checkout, "artifacts", "notes");
            if (done) dir = Path.Combine(dir, "done");
            if (!Directory.Exists(dir)) continue;
            notes.AddRange(Directory.GetDirectories(dir).Where(d => File.Exists(Path.Combine(d, "note.md")) && Path.GetFileName(d)[0] != '.').Select(d => new Note(d, checkout, done)));
        }
        return [.. notes.OrderByDescending(n => n.Name, StringComparer.Ordinal)];
    }

    public static Note FindNote(List<string> checkouts, string name, bool includeDone)
    {
        var open = NotesIn(checkouts, done: false);
        if (name == "latest") return open.FirstOrDefault() ?? throw new ToolException("No open notes.");
        name = Path.GetFileName(Path.TrimEndingDirectorySeparator(name.Replace('/', Path.DirectorySeparatorChar)));
        var all = includeDone ? [.. open, .. NotesIn(checkouts, done: true)] : open;
        if (all.FirstOrDefault(n => n.Name == name) is { } exact) return exact;
        var like = all.Where(n => n.Name.Contains(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return like.Count switch
        {
            1 => like[0],
            0 => throw new ToolException($"No {(includeDone ? "" : "open ")}note '{name}' ({open.Count} open: notes lists them)."),
            _ => throw new ToolException($"'{name}' is {like.Count} notes: {string.Join(", ", like.Take(8).Select(n => n.Name))}."),
        };
    }

    public static JsonObject? NoteState(Note note)
    {
        try { return JsonNode.Parse(File.ReadAllText(Path.Combine(note.Folder, "state.json"))) as JsonObject; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    public sealed record NoteCamera(Note Note, string Level, string Line, string Text)
    {
        public string[] Replayed { get; init; } = [];    // Game.NoteReplay's lines
    }

    // Treat note text and goBack as data. Only the six numeric camera fields enter a command.
    public static NoteCamera ReadCamera(Note note, JsonObject? data)
    {
        if (data?["app"]?.ToString() != "game" || data["state"] is not JsonObject state ||
            state["level"] is not JsonObject level || level["name"]?.ToString() is not { Length: > 0 } expected ||
            state["camera"] is not JsonObject camera || camera["origin"] is not JsonArray { Count: 3 } eye ||
            camera["angles"] is not JsonArray { Count: >= 2 } angles)
            throw new ToolException($"{note.Name} needs a game note with a level and camera.");

        var line = CameraCommand(note.Name, eye[0], eye[1], eye[2], angles[0], angles[1], camera["fovY"]);
        return new NoteCamera(note, expected, line, data["text"]?.ToString() ?? "");
    }

    public static string CameraCommand(string label, JsonNode? x, JsonNode? y, JsonNode? z, JsonNode? pitch, JsonNode? yaw, JsonNode? fovY, bool allowDefaultFov = false)
    {
        float Read(JsonNode? value)
        {
            if (value?.GetValueKind() == JsonValueKind.Number &&
                float.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && float.IsFinite(n)) return n;
            throw new ToolException($"{label} has an invalid camera value.");
        }

        var fov = Read(fovY);
        var line = FormattableString.Invariant($"freecam {Read(x)} {Read(y)} {Read(z)} {Read(pitch)} {Read(yaw)}");
        if (allowDefaultFov && fov == 0) return line;
        if (fov is <= 0 or >= 180) throw new ToolException($"{label} has an invalid field of view.");
        return FormattableString.Invariant($"{line} {fov}");
    }

    public static async Task<ToolResult> NoteShot(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var note = FindNote(NoteCheckouts(root.Path), ReqStr(a, "note").Trim(), includeDone: true);
        return await CaptureNote(a, ReadCamera(note, NoteState(note)), ct);
    }

    public static async Task<string> CurrentLevel(JsonObject a, CancellationToken ct)
    {
        var current = await Ask(a, "level", null, null, ct);
        if (!current.Ok) throw new ToolException(FormatResponse(current));
        return current.Result?["name"]?.ToString() is { Length: > 0 } name ? name
            : throw new ToolException("No level is loaded. Camera unchanged.");
    }

    public static async Task<ToolResult> CaptureNote(JsonObject a, NoteCamera camera, CancellationToken ct)
    {
        var (note, expected, line, _) = camera;
        var actual = await CurrentLevel(a, ct);
        if (actual != expected)
            throw new ToolException($"{note.Name} needs {expected}, the current level is {actual}. Camera unchanged.");

        var pose = await Ask(a, "exec", new JsonObject { ["line"] = line }, null, ct);
        if (!pose.Ok || pose.Result?["reply"]?.ToString().StartsWith("freecam ", StringComparison.Ordinal) != true)
            return ToolResult.Text(FormatResponse(pose), true);
        var shot = await Screenshot(a, ct);
        shot.Texts.Insert(0, $"{note.Name} in {expected}, {line}. Release with exec {ReqStr(a, "name")} freecam off.");
        return shot;
    }

    public static ToolResult ListNotes(List<string> checkouts)
    {
        var notes = NotesIn(checkouts, done: false);
        if (notes.Count == 0) return ToolResult.Text($"No open notes in {string.Join(" or ", checkouts.Select(c => Path.Combine(c, "artifacts", "notes")))}. The user leaves one with F11 in the game or the editor.");
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{notes.Count} open note{(notes.Count == 1 ? "" : "s")}, newest first. notes <name> shows one with its pictures; notes done <name> once it is fixed.\n");
        foreach (var note in notes)
        {
            var state = NoteState(note);
            var text = state?["text"]?.ToString() ?? "";
            var marks = (state?["marks"] as JsonArray)?.Count ?? 0;
            sb.Append('\n').Append(note.Name);
            if (note.Checkout != checkouts[0]) sb.Append(" (in ").Append(note.Checkout).Append(')');
            sb.Append(CultureInfo.InvariantCulture, $", {marks} mark{(marks == 1 ? "" : "s")}\n  ").Append(text.Length > 0 ? text.Replace("\n", "\n  ") : "(no text)");
            sb.Append("\n  at: ").Append(state?["place"]?.ToString() ?? "(state.json cannot be read)").Append('\n');
        }
        return ToolResult.Text(sb.ToString().TrimEnd());
    }

    // A review can span two checkouts. Resolve the complete list against one snapshot,
    // never 'latest', partial names or a freshly re-enumerated set of open notes.
    public static ToolResult FinishNotes(List<string> checkouts, IEnumerable<string> names)
    {
        var open = NotesIn(checkouts, done: false).ToLookup(n => n.Name, StringComparer.Ordinal);
        var reviewed = new List<Note>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (!seen.Add(name) || open[name].Count() != 1)
                throw new ToolException($"Use each open note's full name exactly once. Cannot resolve '{name}' uniquely. Nothing moved.");
            reviewed.Add(open[name].Single());
        }

        var moved = new List<string>();
        foreach (var note in reviewed)
        {
            try { moved.Add(MoveNote(note)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ToolException)
            {
                return ToolResult.Text($"Stopped at {note.Name}: {e.Message}\nAlready moved {moved.Count}:\n{string.Join("\n", moved)}", true);
            }
        }
        var left = NotesIn(checkouts, done: false).Count;
        return ToolResult.Text($"Moved {moved.Count} reviewed notes. {left} open.\n{string.Join("\n", moved)}");
    }

    public static string MoveNote(Note note)
    {
        var to = Path.Combine(note.Checkout, "artifacts", "notes", "done");
        Directory.CreateDirectory(to);
        var folder = Path.Combine(to, note.Name);
        for (var n = 2; Directory.Exists(folder); n++) folder = Path.Combine(to, $"{note.Name}-{n}");
        try { Directory.Move(note.Folder, folder); }
        catch (IOException e) { throw new ToolException($"{note.Name} could not be moved ({e.Message}); is one of its files open?"); }
        return folder;
    }

    public static ToolResult NoteDone(Note note)
    {
        var folder = MoveNote(note);
        var left = NotesIn([note.Checkout], done: false).Count;
        return ToolResult.Text($"{note.Name} is done: {folder}. {left} open note{(left == 1 ? "" : "s")} left there.");
    }

    public static ToolResult ShowNote(Note note, int maxPx)
    {
        var result = new ToolResult();
        var sb = new StringBuilder();
        sb.Append(note.Folder).Append(note.Done ? " (done)" : "").Append("\n\n").Append(File.ReadAllText(Path.Combine(note.Folder, "note.md")).TrimEnd()).Append("\n\n");
        var state = NoteState(note);
        if (state != null)
        {
            sb.Append("## State, in short (").Append(Path.Combine(note.Folder, "state.json")).Append(")\n\n");
            foreach (var key in (string[])["time", "build", "commit"])
                if (state[key] is { } value) sb.Append(key).Append(": ").Append(value).Append('\n');
            foreach (var (key, value) in state["state"] as JsonObject ?? [])
                if (value is not null and not JsonArray { Count: 0 } and not JsonObject { Count: 0 })
                {
                    var text = value.ToJsonString(Relaxed);
                    sb.Append(key).Append(": ").Append(text.Length > NoteStateChars ? $"{text[..NoteStateChars]} ... ({text.Length} characters in all)" : text).Append('\n');
                }
            sb.Append('\n');
        }

        var pictures = new JsonArray();
        var marked = Path.Combine(note.Folder, "marked.png");
        if (File.Exists(marked))
        {
            pictures.Add(Pictures.Attach(result, marked, maxPx, "the picture with the marks"));
            var boxes = (state?["marks"] as JsonArray ?? []).Select(m => m?["box"]).OfType<JsonArray>().Where(b => b.Count == 4)
                .Select(b => new Rectangle((int)b[0]!, (int)b[1]!, (int)b[2]!, (int)b[3]!)).ToList();
            if (boxes.Count > 0)
            {
                var shown = Math.Min(boxes.Count, NoteCrops);
                var sheet = MarkCrops(marked, boxes.Take(shown).ToList(), Path.Combine(NewOutDir("notes"), $"{note.Name}-marks.png"), maxPx);
                pictures.Add(Pictures.Attach(result, sheet, maxPx,
                    shown == 1 ? "mark 1, enlarged" : $"marks 1 to {shown}{(shown < boxes.Count ? $" of {boxes.Count}" : "")}, enlarged, left to right, row by row"));
            }
        }
        sb.Append(Lines(new JsonObject { ["pictures"] = pictures }));
        result.Texts.Add(sb.ToString());
        return result;
    }

    // What a mark's close-up shows: its box with room around it, at least a ninth of the picture's
    // width, kept inside the picture.
    public static Rectangle MarkArea(Rectangle box, int width, int height)
    {
        var least = Math.Max(96, width / 9);
        var margin = Math.Max(box.Width, box.Height) * 3 / 10;
        var w = Math.Min(width, Math.Max(least, box.Width + 2 * margin));
        var h = Math.Min(height, Math.Max(least * 3 / 4, box.Height + 2 * margin));
        var x = Math.Clamp(box.X + box.Width / 2 - w / 2, 0, width - w);
        var y = Math.Clamp(box.Y + box.Height / 2 - h / 2, 0, height - h);
        return new Rectangle(x, y, w, h);
    }

    public static string MarkCrops(string marked, List<Rectangle> boxes, string outPath, int maxPx)
    {
        using var picture = Image.Load<Rgba32>(marked);
        var crops = new List<Image<Rgba32>>();
        try
        {
            var cell = maxPx / Pictures.Columns(boxes.Count);
            foreach (var box in boxes)
            {
                var area = MarkArea(box, picture.Width, picture.Height);
                // Enlarged to its cell, at most four times: past that it is only blur.
                var scale = Math.Min(4.0, cell / (double)Math.Max(area.Width, area.Height));
                crops.Add(picture.Clone(x => x.Crop(area).Resize(Math.Max(1, (int)(area.Width * scale)), Math.Max(1, (int)(area.Height * scale)), KnownResamplers.Lanczos3)));
            }
            return Pictures.Sheet(crops, outPath, maxPx);
        }
        finally { foreach (var crop in crops) crop.Dispose(); }
    }
}
