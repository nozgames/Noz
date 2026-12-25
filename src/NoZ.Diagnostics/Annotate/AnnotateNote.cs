//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A note on disk (docs/Annotate.md "A note"): a folder
//  <project>/artifacts/notes/<yyyyMMdd-HHmmss>-<app>/ with
//
//    note.md       the person's words first, then where they were, what is under each mark and how
//                  to get back there
//    marked.png    the picture with the marks drawn in
//    shot.png      the picture as it was
//    state.json    everything: the application's state, the marks, the build
//
//  It is written under a name that starts with a dot and renamed when it is whole, so a reader
//  never finds half a note.
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Diagnostics;

public sealed class AnnotateMark
{
    public required AnnotateStroke Stroke;
    // What was found at its pick points, per point.
    public List<(Vector2 Point, List<AnnotateHit> Hits)> Picks = [];

    public readonly record struct Found(string Name, int Points, bool First, bool Thing, List<JsonObject> Samples, string Detail);

    // The nearest hit of every point, hits of the same name together: what the first (likeliest)
    // point found on top, then things before what is behind them, then by how many of the points found it.
    public List<Found> Under()
    {
        var found = new List<Found>();
        for (var i = 0; i < Picks.Count; i++)
        {
            var (point, hits) = Picks[i];
            if (hits.Count == 0) continue;
            var hit = hits[0];
            var data = (JsonObject)hit.Data.DeepClone();
            data["at"] = AnnotateNote.Pixels(point);
            if (hits.Count > 1)
                data["behind"] = new JsonArray([.. hits.Skip(1).Select(h => (JsonNode)h.Name)]);
            var known = found.FindIndex(f => f.Name == hit.Name);
            if (known < 0)
                found.Add(new Found(hit.Name, 1, i == 0, hit.Thing, [data], hit.Detail));
            else
            {
                found[known].Samples.Add(data);
                found[known] = found[known] with { Points = found[known].Points + 1 };
            }
        }
        return [.. found.OrderByDescending(f => f.First).ThenByDescending(f => f.Thing).ThenByDescending(f => f.Points)];
    }
}

public sealed partial class AnnotateNote
{
    public const string Folder = "artifacts/notes";
    public const string DoneFolder = "done";
    public static readonly Color32 MarkColor = new(255, 32, 32, 255);

    public required string App;
    public required DateTime Time;
    public required string Text;
    public required AnnotateState State;
    public required List<AnnotateMark> Marks;
    public required int Width, Height;
    public required byte[] Rgba;

    internal static JsonArray Pixels(Vector2 p) => [(JsonNode)(int)MathF.Round(p.X), (JsonNode)(int)MathF.Round(p.Y)];

    // Where the notes of the project at `root` go: its artifacts/notes, or the folder NOZ_NOTES_DIR names. A test
    // gives one of its own, where nobody takes its notes for the user's.
    public static string NotesOf(string root) =>
        Environment.GetEnvironmentVariable("NOZ_NOTES_DIR") is { Length: > 0 } own ? Path.GetFullPath(own) : Path.Combine(root, Folder.Replace('/', Path.DirectorySeparatorChar));

    // Writes the note into `notes` (NotesOf(root) without one) and returns its folder.
    public string Write(string root, string? notes = null)
    {
        notes ??= NotesOf(root);
        Directory.CreateDirectory(notes);
        var name = $"{Time:yyyyMMdd-HHmmss}-{App}";
        var folder = Path.Combine(notes, name);
        for (var n = 2; Directory.Exists(folder) || Directory.Exists(Path.Combine(notes, DoneFolder, Path.GetFileName(folder))); n++)
            folder = Path.Combine(notes, $"{name}-{n}");

        var draft = Path.Combine(notes, "." + Path.GetFileName(folder));
        Directory.CreateDirectory(draft);
        try
        {
            File.WriteAllText(Path.Combine(draft, "note.md"), Markdown());
            File.WriteAllText(Path.Combine(draft, "state.json"), Format(Json(root)));
            File.WriteAllBytes(Path.Combine(draft, "shot.png"), DiagPng.Encode(Rgba, Width, Height));
            var marked = (byte[])Rgba.Clone();
            foreach (var mark in Marks)
                AnnotateStroke.Draw(marked, Width, Height, mark.Stroke.Points, AnnotateStroke.WidthFor(Height), MarkColor);
            File.WriteAllBytes(Path.Combine(draft, "marked.png"), DiagPng.Encode(marked, Width, Height));
            Rename(draft, folder);
        }
        catch
        {
            try { Directory.Delete(draft, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
        return folder;
    }

    // A scanner that has just opened a new file holds its folder for a moment.
    private static void Rename(string from, string to)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                Directory.Move(from, to);
                return;
            }
            catch (Exception e) when (attempt < 20 && e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    // Indented, with lists of numbers (points, positions) on one line.
    internal static string Format(JsonNode node)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            node.WriteTo(writer);
        var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length).Replace("\r\n", "\n");
        text = NumberList().Replace(text, OneLine);
        return PointList().Replace(text, OneLine);

        static string OneLine(Match m) => Spaces().Replace(m.Value, " ").Replace("[ ", "[").Replace(" ]", "]");
    }

    [GeneratedRegex(@"\[\n\s*-?\d[^\[\]{}""]*\]")] private static partial Regex NumberList();
    [GeneratedRegex(@"\[\n\s*(\[-?\d[^\[\]{}""\n]*\],?\s*)+\]")] private static partial Regex PointList();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    public string Markdown()
    {
        var md = new StringBuilder();
        md.Append(Text.Trim().Length > 0 ? Text.Trim() : "(no text: see the marks)").Append("\n\n");
        md.Append("## Where\n\n").Append(State.Place).Append('\n');
        if (State.Lines.Count > 0) md.Append('\n');
        foreach (var line in State.Lines)
            md.Append("- ").Append(line).Append('\n');
        if (Marks.Count > 0)
        {
            md.Append("\n## Marks\n\nBoxes are x,y width x height in the pictures' pixels.\n\n");
            for (var i = 0; i < Marks.Count; i++)
            {
                var (min, max) = Marks[i].Stroke.Box;
                md.Append(CultureInfo.InvariantCulture, $"{i + 1}. {min.X:0},{min.Y:0} {max.X - min.X:0}x{max.Y - min.Y:0}: ");
                var under = Marks[i].Under();
                if (under.Count == 0)
                    md.Append("nothing known under it\n");
                else if (under.Count == 1)
                    md.Append(Line(under[0], Marks[i].Picks.Count)).Append('\n');
                else
                {
                    md.Append('\n');
                    foreach (var found in under.Take(6))
                        md.Append("   - ").Append(Line(found, Marks[i].Picks.Count)).Append('\n');
                    if (under.Count > 6) md.Append(CultureInfo.InvariantCulture, $"   - and {under.Count - 6} more (state.json)\n");
                }
            }
        }
        if (State.GoBack.Count > 0)
        {
            md.Append("\n## Back there\n\n");
            foreach (var (command, what) in State.GoBack)
                md.Append("- ").Append(what).Append(": `").Append(command).Append("`\n");
        }
        md.Append("\n## Files\n\n- marked.png: the picture with the marks\n- shot.png: the picture without them\n- state.json: everything recorded\n");
        return md.ToString();

        static string Line(in AnnotateMark.Found found, int points) =>
            found.Name + (found.Detail.Length > 0 ? ", " + found.Detail : "") +
            (points > 1 ? string.Create(CultureInfo.InvariantCulture, $" ({found.Points} of {points} points{(found.First ? ", the middle one too" : "")})") : "");
    }

    public JsonObject Json(string root)
    {
        var marks = new JsonArray();
        foreach (var mark in Marks)
        {
            var (min, max) = mark.Stroke.Box;
            var points = new JsonArray();
            foreach (var p in mark.Stroke.Points) points.Add((JsonNode)Pixels(p));
            var under = new JsonArray();
            foreach (var found in mark.Under())
                under.Add((JsonNode)new JsonObject
                {
                    ["what"] = found.Name,
                    ["points"] = found.Points,
                    ["middle"] = found.First,
                    ["samples"] = new JsonArray([.. found.Samples]),
                });
            marks.Add((JsonNode)new JsonObject
            {
                ["box"] = new JsonArray((int)MathF.Round(min.X), (int)MathF.Round(min.Y), (int)MathF.Round(max.X - min.X), (int)MathF.Round(max.Y - min.Y)),
                ["closed"] = mark.Stroke.IsClosed,
                ["picked"] = mark.Picks.Count,
                ["under"] = under,
                ["points"] = points,
            });
        }
        var goBack = new JsonArray();
        foreach (var (command, what) in State.GoBack)
            goBack.Add((JsonNode)new JsonObject { ["command"] = command, ["for"] = what });
        return new JsonObject
        {
            ["app"] = App,
            ["time"] = Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            ["text"] = Text.Trim(),
            ["place"] = State.Place,
            ["build"] = Build(),
            ["commit"] = Commit(root),
            ["picture"] = new JsonObject { ["width"] = Width, ["height"] = Height },
            ["marks"] = marks,
            ["goBack"] = goBack,
            ["state"] = State.State.DeepClone(),
        };
    }

    private static string? Build()
    {
        var entry = Assembly.GetEntryAssembly();
        var version = entry?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var configuration = entry?.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration;
        return string.Join(' ', new[] { entry?.GetName().Name, version, configuration }.Where(s => !string.IsNullOrEmpty(s)));
    }

    // The checkout's commit, with -dirty when it has changes; null without git.
    private static string? Commit(string root)
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", "describe --always --dirty --abbrev=12 --exclude=*")
            {
                WorkingDirectory = root,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (git == null) return null;
            // Both streams drained, neither waited for longer than git may take.
            var output = git.StandardOutput.ReadToEndAsync();
            var error = git.StandardError.ReadToEndAsync();
            if (!git.WaitForExit(5000))
            {
                git.Kill();
                return null;
            }
            return git.ExitCode == 0 && output.Wait(1000) ? output.Result.Trim() : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
