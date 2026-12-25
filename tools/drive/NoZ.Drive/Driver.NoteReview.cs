//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

public static partial class Driver
{
    // Preflight the entire list before the first camera move. A live game can change levels
    // between views, so CaptureNote also checks the level immediately before each move.
    public static List<NoteCamera> ReviewCameras(List<string> checkouts, List<string> requested, string level, bool exact, NoteReplay? replay)
    {
        var cameras = new List<NoteCamera>();
        IEnumerable<Note> notes;
        if (exact)
        {
            var byName = NotesIn(checkouts, false).Concat(NotesIn(checkouts, true)).ToLookup(n => n.Name, StringComparer.Ordinal);
            notes = requested.Select(id => byName[id].Count() == 1 ? byName[id].Single()
                : throw new ToolException($"Need exactly one open or completed note named {id}. Camera unchanged."));
        }
        else
            notes = requested.Count == 0
                ? NotesIn(checkouts, done: false).AsEnumerable().Reverse()
                : requested.Select(n => FindNote(checkouts, n.Trim(), includeDone: true));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes)
        {
            var data = NoteState(note);
            if (requested.Count == 0 && (data?["app"]?.ToString() != "game" || data["state"] is not JsonObject state
                || state["level"] is not JsonObject place || place["name"]?.ToString() != level)) continue;
            if (!seen.Add(note.Name)) throw new ToolException($"Multiple notes named {note.Name}. Give each note once.");
            if (note.Name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
                throw new ToolException($"Invalid F11 note name {note.Name}.");
            var camera = ReadCamera(note, data);
            if (replay != null) camera = camera with { Replayed = replay.Lines(note.Name, data!["state"]!) };
            if (camera.Level != level) throw new ToolException($"{note.Name} needs {camera.Level}. The loaded level is {level}. Camera unchanged.");
            cameras.Add(camera);
        }
        if (cameras.Count == 0) throw new ToolException($"No open game notes for {level}.");
        return cameras;
    }

    // A second review after the notes have been closed. Only reuse labels and numeric
    // close-ups. Read the saved eye from F11, never run a manifest's camera string.
    public static async Task<bool> ReadReview(string folder, string level, List<string> names, JsonObject captions, CancellationToken ct)
    {
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "review.json"), ct));
        if (manifest?["level"]?.ToString() != level || manifest["views"] is not JsonArray { Count: > 0 } views)
            throw new ToolException($"Expected a review of {level} with at least one view in {folder}.");
        foreach (var view in views)
        {
            if (view?["id"]?.GetValue<string>() is not { Length: > 0 } id)
                throw new ToolException("Every view in a review needs a note ID.");
            names.Add(id);
            if (captions.ContainsKey(id)) continue;
            captions[id] = new JsonObject
            {
                ["title"] = view["title"]?.DeepClone(),
                ["detailCamera"] = view["detailCamera"]?.DeepClone(),
                ["hud"] = view["hud"]?.DeepClone()
            };
        }
        return manifest["clean"]?.GetValue<bool>() == true;
    }

    // A countdown or a hit may be over by the time the batch gets to it. Take
    // that note in isolation, then bring just its matching after-view along.
    // Never execute a camera or follow an image path from the saved manifest.
    public static async Task<string> MatchingCapture(string captions, string folder, NoteCamera camera, bool clean, bool hud, CancellationToken ct)
    {
        if (folder.Length == 0 || folder is "." or ".." || folder != folder.Trim() ||
            folder.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')))
            throw new ToolException("captureFrom must name a review subfolder beside the captions file.");
        var dir = Path.Combine(Path.GetDirectoryName(captions)!, folder);
        var name = camera.Note.Name;
        var report = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(dir, "review.json"), ct));
        if (report?["level"]?.ToString() != camera.Level || report["clean"]?.GetValue<bool>() != clean ||
            report["views"] is not JsonArray views)
            throw new ToolException($"Expected a matching {camera.Level} review with clean={clean} in {folder}.");
        var matches = views.Where(v => v?["id"]?.ToString() == name).ToArray();
        var file = name + ".png";
        if (matches.Length != 1 || matches[0]?["camera"]?.ToString() != camera.Line ||
            matches[0]?["hud"]?.GetValue<bool>() != hud || matches[0]?["after"]?.ToString() != file)
            throw new ToolException($"Expected one {name} view with the same camera and HUD in {folder}.");
        var path = Path.Combine(dir, file);
        if (!File.Exists(path)) throw new ToolException($"Missing capture {path}.");
        return path;
    }

    public static async Task<ToolResult> NoteReview(JsonObject a, CancellationToken ct)
    {
        var root = GameRoot.Resolve(Str(a, "root"));
        var width = Num(a, "width") ?? 1200;
        if (!double.IsInteger(width) || width is < 1 or > 4096) throw new ToolException("width must be an integer from 1 to 4096.");
        string? FolderOrFile(string key) => Str(a, key) is { Length: > 0 } path ? Path.GetFullPath(path, root.Path) : null;
        var directory = FolderOrFile("out") ?? Path.Combine(root.Path, "artifacts", "shots",
            $"notes-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        if (File.Exists(directory) || (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any()))
            throw new ToolException($"Choose a new or empty review folder. {directory} already has content.");
        var baseline = FolderOrFile("baseline");
        var file = FolderOrFile("captions");
        var captions = file == null ? new JsonObject() : JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject
            ?? throw new ToolException("captions must be an object keyed by note name.");
        var names = StringsOf(a["notes"]);
        var clean = Bool(a, "clean");
        var replay = FolderOrFile("replay");
        if (replay != null && (names.Count > 0 || baseline != null))
            throw new ToolException("Use replay on its own. It supplies the notes and baseline.");
        var level = await CurrentLevel(a, ct);
        if (replay != null)
        {
            var originalClean = await ReadReview(replay, level, names, captions, ct);
            if (!a.ContainsKey("clean")) clean = originalClean;
            baseline = replay;
        }
        var events = Game.NoteReplay is { } can && Bool(a, can.Name) ? can : null;
        if (events != null && !clean) throw new ToolException($"{events.Name} needs clean=true so the capture is temporary.");
        var cameras = ReviewCameras(NoteCheckouts(root.Path), names, level, replay != null, events);
        if (events != null && !cameras.Any(c => c.Replayed.Length > 0))
            throw new ToolException($"No {events.What} in the selected notes.");
        var views = new JsonArray();
        var savedCount = 0;
        var copies = new List<(string Source, string Name)>();
        var captures = new List<(NoteCamera Camera, string Path, bool Hud)>();
        foreach (var camera in cameras)
        {
            var note = camera.Note;
            var name = note.Name;
            var caption = captions[name]?.AsObject();
            var hud = caption?["hud"]?.GetValue<bool>() == true;
            var before = baseline != null ? Path.Combine(baseline, name + ".png") : Path.Combine(note.Folder, "shot.png");
            if (baseline != null && !File.Exists(before)) throw new ToolException($"Missing baseline {before}.");
            string DetailInput(JsonNode? node)
            {
                if (node is not JsonValue value || !value.TryGetValue<string>(out var detail) ||
                    Path.GetFileName(detail) != detail || detail.Contains('\\') || detail.Contains(':')
                    || !detail.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException($"Detail for {name} must be a PNG filename beside the captions file.");
                return ReviewInput(Path.GetDirectoryName(file!)!, detail);
            }

            string? Copy(string? source, string kind)
            {
                if (source == null || !File.Exists(source)) return null;
                var dest = $"{kind}/{name}.png";
                copies.Add((source, dest));
                return dest;
            }

            var closeup = caption?["detail"] is { } detail ? Copy(DetailInput(detail), "detail") : null;
            JsonArray? gallery = null;
            if (caption?["gallery"] is { } variants)
            {
                if (variants is not JsonObject { Count: >= 2 and <= 24 } images || closeup != null || caption["detailCamera"] != null)
                    throw new ToolException($"Gallery for {name} takes 2–24 label/PNG pairs in place of detail or detailCamera.");
                gallery = [];
                foreach (var (label, image) in images)
                {
                    if (string.IsNullOrWhiteSpace(label)) throw new ToolException($"Empty gallery label for {name}.");
                    var dest = DetailPath(name, gallery.Count);
                    copies.Add((DetailInput(image), dest));
                    closeup ??= dest;
                    gallery.Add(new JsonObject { ["label"] = label, ["image"] = dest });
                }
            }
            string? audio = null;
            if (caption?["audio"]?.GetValue<string>() is { } clip)
            {
                if (Path.GetFileName(clip) != clip || clip.Contains('\\') || clip.Contains(':') ||
                    !clip.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                    throw new ToolException($"Audio for {name} must be a sound_take WAV filename beside the captions file.");
                var input = ReviewInput(Path.GetDirectoryName(file!)!, clip);
                CheckWave(input, false);
                audio = $"audio/{name}.wav";
                copies.Add((input, audio));
            }
            if (caption?["detailCamera"] is { } pose)
            {
                if (closeup != null || pose is not JsonArray { Count: 6 } p)
                    throw new ToolException($"Give {name} either a detail image or a detailCamera [x,y,z,pitch,yaw,fovY].");
                var line = CameraCommand(note.Name, p[0], p[1], p[2], p[3], p[4], p[5]);
                closeup = $"detail/{name}.png";
                captures.Add((camera with { Line = line }, closeup, hud));
            }
            var saved = caption?["captureFrom"]?.GetValue<string>();
            if (saved == null)
                captures.Add((camera, name + ".png", hud));
            else
            {
                copies.Add((await MatchingCapture(file!, saved, camera, clean, hud, ct), name + ".png"));
                savedCount++;
            }
            views.Add(new JsonObject
            {
                ["id"] = name, ["camera"] = camera.Line, ["text"] = camera.Text,
                ["title"] = caption?["title"]?.GetValue<string>() ?? camera.Text,
                ["summary"] = caption?["summary"]?.GetValue<string>() ?? "",
                ["before"] = Copy(before, "before"), ["after"] = name + ".png",
                ["marked"] = Copy(Path.Combine(note.Folder, "marked.png"), "marked"),
                ["hud"] = hud, ["detail"] = closeup, ["detailCamera"] = caption?["detailCamera"]?.DeepClone(),
                ["savedCapture"] = saved != null, ["audio"] = audio, ["replayed"] = camera.Replayed.Length,
                ["gallery"] = gallery
            });
        }

        Directory.CreateDirectory(directory);
        foreach (var (source, dest) in copies)
        {
            var output = Path.Combine(directory, dest);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            File.Copy(source, output);
        }
        var args = a.DeepClone().AsObject();
        args["width"] = (int)width;
        var taken = 0;
        await using (var view = clean && captures.Count > 0 ? await CaptureView.Begin(a, level, ct) : null)
        {
            foreach (var group in captures.GroupBy(c => c.Camera.Note.Name))
            {
                var lines = group.First().Camera.Replayed;
                var scope = lines.Length == 0 ? null : $"note-{Guid.NewGuid():N}";
                try
                {
                    if (scope != null)
                    {
                        await view!.CheckLevel(level, ct);
                        foreach (var line in lines) await view.Send($"{line} {scope}", ct);
                        await Task.Delay(450, ct); // its lights and first particles settle
                    }
                    foreach (var (camera, relative, hud) in group)
                    {
                        if (view != null) await view.Prepare(hud, ct);
                        args["saveTo"] = Path.Combine(directory, relative);
                        var shot = await CaptureNote(args, camera, ct);
                        if (shot.IsError)
                            throw new ToolException($"{relative} failed after {taken} views in {directory}. {string.Join(" ", shot.Texts)}");
                        taken++;
                    }
                }
                finally
                {
                    if (scope != null) await view!.Send($"{events!.Clear} {scope}", CancellationToken.None);
                }
                // A stopped effect lets its last particles go out. Keep them out of the next view.
                if (scope != null && taken < captures.Count) await Task.Delay(1200, ct);
            }
            if (view != null) await view.CheckLevel(level, ct);
        }

        // System.Text.Json's default HTML escaping keeps note text out of the script and markup.
        var report = new JsonObject { ["level"] = level, ["clean"] = clean, ["views"] = views };
        var json = report.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(directory, "review.json"), json, ct);
        var page = await WriteReviewPage(directory, level, json, ct);

        var status = taken == 0 ? "Camera and overlays unchanged." :
            clean ? "Camera and overlays restored." : $"Release with exec {ReqStr(a, "name")} freecam off.";
        static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
        var extra = savedCount > 0 ? " and " + Count(savedCount, "saved capture") : "";
        if (events != null) extra += $" with {cameras.Sum(c => c.Replayed.Length)} {events.What}";
        var result = ToolResult.Text($"{Count(cameras.Count, "note")}, {Count(taken, "live view")}{extra} in {level}. Open {page}. {status}");
        var size = Pictures.Limit(Num(a, "max_px"));
        var pageNumber = 0;
        foreach (var group in cameras.Select(c => Path.Combine(directory, c.Note.Name + ".png")).Chunk(12))
        {
            var sheet = Pictures.Sheet(group, Path.Combine(directory, $"sheet-{++pageNumber}.png"), size, columns: Math.Min(3, group.Length));
            Pictures.Attach(result, sheet, size);
            result.Texts.Add($"{sheet} in reading order: {string.Join(", ", group.Select(Path.GetFileNameWithoutExtension))}");
        }
        result.LookApart = true;
        return result;
    }

    public static string DetailPath(string id, int index) => index == 0 ? $"detail/{id}.png" : $"detail/{id}-{index + 1:00}.png";

    public static async Task<string> WriteReviewPage(string directory, string level, string json, CancellationToken ct)
    {
        using var template = new StreamReader(typeof(Driver).Assembly.GetManifestResourceStream("NoteReview.html")!, Encoding.UTF8);
        // Give link previews a useful title even when the reader does not run JavaScript.
        var label = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(level.Replace('_', ' '));
        if (label.StartsWith("Ch", StringComparison.Ordinal) && label.IndexOf(' ') is var end && end > 2 &&
            int.TryParse(label.AsSpan(2, end - 2), out var chapter))
            label = $"Chapter {chapter} · {label[(end + 1)..]}";
        var title = System.Net.WebUtility.HtmlEncode(label).Replace("{", "&#123;", StringComparison.Ordinal);
        var html = (await template.ReadToEndAsync(ct)).Replace("{{GAME}}", System.Net.WebUtility.HtmlEncode(Game.Name), StringComparison.Ordinal)
            .Replace("{{LEVEL}}", title, StringComparison.Ordinal)
            .Replace("{{REPORT}}", json, StringComparison.Ordinal);
        var page = Path.Combine(directory, "index.html");
        await File.WriteAllTextAsync(page, html, ct);
        return page;
    }
}
