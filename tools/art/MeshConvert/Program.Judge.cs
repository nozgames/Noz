//
//  `judge`: the folder a fresh judge gets, and its key kept outside it (Judge/, README "The character
//  judge").
//
//    judge <folder> --versions "<name>=<mesh>,..." [--concept <png>] [--scale s] [--clips ...] [--words <file|text>]
//          [--key <file>] [--seed n] [--ranges 5,10,20] [--frames 6] [--view threequarter] [--json file]
//

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MeshConvert.Judge;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string JudgeUsage =
        "MeshConvert judge <folder> --versions \"<name>=<mesh>,...\" [--concept <png>] [--scale 1] [--clips \"walk; slam/left: <name>=<mesh>@<clip> | <name>=<mesh>@<file.anim>\"]\n" +
        "                  [--words <file|text>] [--key <file>] [--seed n] [--ranges 5,10,20] [--frames 6] [--view threequarter] [--json file]   (pictures, shuffled and lettered, and the prompt for a fresh judge; the key outside)\n";

    // The project's words for bad, kept in one place: the `- ` lines of the file art.cfg's [judge] words
    // names; with `#<heading>` after it those under that heading alone.
    public static string DefaultWords()
    {
        var named = Project.Current.Need("judge", "words", "judge without --words");
        var hash = named.IndexOf('#');
        var (doc, heading) = hash > 0 ? (named[..hash].Trim(), named[(hash + 1)..].Trim()) : (named, "");
        var path = Project.Current.At(doc);
        if (!File.Exists(path)) throw new ArgumentException($"--words: no {doc} to read the words for bad from; give them with --words");
        IEnumerable<string> lines = File.ReadAllLines(path);
        if (heading.Length > 0)
        {
            lines = lines.SkipWhile(l => !(l.StartsWith('#') && l.TrimStart('#').Trim() == heading));
            if (!lines.Any()) throw new ArgumentException($"--words: {doc} has no heading \"{heading}\"; give them with --words");
            lines = lines.Skip(1).TakeWhile(l => !l.StartsWith('#'));
        }
        return string.Join('\n', lines.Where(l => l.TrimStart().StartsWith("- ")).Select(l => l.Trim()));
    }

    private static List<JudgeClip> JudgeClips(string? spec, List<JudgeVersion> versions, string view)
    {
        var o = new List<JudgeClip>();
        foreach (var group in (spec ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = group.IndexOf(':');
            var head = colon > 0 && Regex.IsMatch(group[..colon].Trim(), @"^[\w-]+(/\w+)?$") ? group[..colon].Trim() : group;
            var (name, clipView) = head.Contains('/') ? (head[..head.IndexOf('/')], head[(head.IndexOf('/') + 1)..]) : (head, view);
            var rows = new List<JudgeClipRow>();
            if (ReferenceEquals(head, group))
            {
                if (versions.Count == 0) throw new ArgumentException($"--clips {group}: a clip by name plays on each of --versions, and there are none");
                rows.AddRange(versions.Select(v => new JudgeClipRow(v.Name, v.Mesh, name)));
            }
            else
                foreach (var entry in group[(colon + 1)..].Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var eq = entry.IndexOf('=');
                    var atSign = entry.LastIndexOf('@');
                    if (eq <= 0 || atSign < eq) throw new ArgumentException($"--clips {entry}: <name>=<mesh>@<clip or file.anim>");
                    var mesh = entry[(eq + 1)..atSign].Trim();
                    if (!File.Exists(mesh)) throw new ArgumentException($"--clips {entry}: no {mesh}");
                    rows.Add(new JudgeClipRow(entry[..eq].Trim(), mesh, entry[(atSign + 1)..].Trim()));
                }
            if (rows.Count > CharacterJudge.RowLetters.Length) throw new ArgumentException($"--clips {name}: at most {CharacterJudge.RowLetters.Length} rows");
            o.Add(new JudgeClip(name, clipView, rows));
        }
        return o;
    }

    private static int JudgeCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(JudgeUsage);
        var folder = Path.GetFullPath(positional[0]).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Master.InAssets(folder)) throw new ArgumentException("judge: the judge's folder is pictures for a judge, not assets: put it under artifacts/");
        var o = new JudgeOptions();
        foreach (var entry in List(Take(opts, "versions")))
        {
            var eq = entry.IndexOf('=');
            var (name, mesh) = eq > 0 ? (entry[..eq].Trim(), entry[(eq + 1)..].Trim()) : (Path.GetFileNameWithoutExtension(entry), entry);
            if (!File.Exists(mesh)) throw new ArgumentException($"--versions {entry}: no {mesh}");
            o.Versions.Add(new JudgeVersion(name, mesh));
        }
        if (o.Versions.Count > CharacterJudge.MeshLetters.Length) throw new ArgumentException($"--versions: at most {CharacterJudge.MeshLetters.Length}");
        var view = Take(opts, "view") ?? "threequarter";
        o.Clips = JudgeClips(Take(opts, "clips"), o.Versions, view);
        if (o.Versions.Count == 0 && o.Clips.Count == 0) throw new ArgumentException("judge: nothing to judge: --versions and/or --clips\n" + JudgeUsage);
        o.Concept = Take(opts, "concept");
        if (o.Concept != null && !File.Exists(o.Concept)) throw new ArgumentException($"--concept: no {o.Concept}");
        o.Scale = (float)Num(opts, "scale", 1);
        o.Frames = (int)Num(opts, "frames", 6);
        o.Seed = (int)Num(opts, "seed", Environment.TickCount & 0xffff);
        if (Take(opts, "ranges") is { } ranges) o.Distances = List(ranges).Select(d => float.Parse(d, CultureInfo.InvariantCulture)).ToArray();
        var words = Take(opts, "words");
        o.Words = words == null ? DefaultWords() : File.Exists(words) ? File.ReadAllText(words) : words;
        if (o.Words.Trim().Length == 0) throw new ArgumentException("--words: the words for bad are empty");
        var key = Path.GetFullPath(Take(opts, "key") ?? folder + ".key.json");
        var json = Take(opts, "json");
        NoMore(opts);
        if (key.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"--key {key}: inside the judge's folder, where the judge would read it: put it beside the folder");
        var verdict = Path.ChangeExtension(key, null).Replace(".key", "") + ".verdict.md";

        var before = Directory.Exists(folder) ? Directory.GetFiles(folder) : [];
        var made = CharacterJudge.Make(folder, o);
        var rows = new List<(string Level, string Text)>();
        foreach (var f in made.Files) rows.Add(("PASS", $"wrote {f}"));

        // Nothing in the folder may name a version, a row or a mesh: the judge would know which is which.
        var names = o.Versions.SelectMany(v => new[] { v.Name, Path.GetFileNameWithoutExtension(v.Mesh) })
            .Concat(o.Clips.SelectMany(c => c.Rows.SelectMany(r => new[] { r.Name, Path.GetFileNameWithoutExtension(r.Mesh), Path.GetFileNameWithoutExtension(r.Clip) })))
            .Where(n => n.Length >= 3).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var leaks = new List<string>();
        foreach (var file in Directory.GetFiles(folder))
        {
            var text = Path.GetFileName(file) + (file.EndsWith(".md") || file.EndsWith(".txt") || file.EndsWith(".json") ? "\n" + File.ReadAllText(file) : "");
            foreach (var n in names)
                if (Regex.IsMatch(text, $@"(?<![\w]){Regex.Escape(n)}(?![\w])", RegexOptions.IgnoreCase)) leaks.Add($"{Path.GetFileName(file)} names \"{n}\"");
        }
        // A clip name is the movement, not a version: it may show.
        leaks.RemoveAll(l => o.Clips.Any(c => l.EndsWith($"\"{c.Name}\"", StringComparison.OrdinalIgnoreCase)));
        rows.Add(leaks.Count > 0 ? ("FAIL", $"the judge's folder names what it should not know: {string.Join("; ", leaks.Distinct())}") : ("PASS", "nothing in the judge's folder names a version, a row's maker or a mesh"));
        var others = before.Where(f => !made.Files.Contains(f, StringComparer.OrdinalIgnoreCase)).Select(Path.GetFileName).ToList();
        if (others.Count > 0) rows.Add(("LOOK", $"the folder holds other files the judge will see too: {string.Join(", ", others)}"));

        var keyJson = new JsonObject
        {
            ["folder"] = folder, ["seed"] = o.Seed, ["concept"] = o.Concept == null ? null : Path.GetFullPath(o.Concept), ["scale"] = o.Scale,
            ["versions"] = new JsonObject(made.Versions.Select(v => new KeyValuePair<string, JsonNode?>(v.Letter, new JsonObject { ["name"] = v.Version.Name, ["mesh"] = Path.GetFullPath(v.Version.Mesh) }))),
            ["clips"] = new JsonObject(made.Clips.Select(c => new KeyValuePair<string, JsonNode?>(c.Clip.Name,
                new JsonObject(c.Rows.Select(r => new KeyValuePair<string, JsonNode?>(r.Letter, new JsonObject { ["name"] = r.Row.Name, ["mesh"] = Path.GetFullPath(r.Row.Mesh), ["clip"] = r.Row.Clip })))))),
            ["words"] = words == null ? Project.Current.Text("judge", "words") : File.Exists(words) ? Path.GetFullPath(words) : "given",
            ["verdict"] = verdict,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(key)!);
        File.WriteAllText(key, keyJson.ToJsonString(Indented));
        rows.Add(("PASS", $"the key (which letter is which) at {key}, outside the folder"));
        Rows(rows);
        foreach (var v in made.Versions) Log.Info($"  {v.Letter} = {v.Version.Name}");
        foreach (var (clip, clipRows) in made.Clips) Log.Info($"  {clip.Name}: {string.Join(", ", clipRows.Select(r => $"{r.Letter} = {r.Row.Name}"))}");
        Log.Info($"NEXT start a fresh judge (a sub agent with no history of the work) on {Path.Combine(folder, "prompt.md")} and the folder's pictures alone; save its answer, as given, to {verdict}");
        var result = new JsonObject { ["folder"] = folder, ["prompt"] = Path.Combine(folder, "prompt.md"), ["key"] = key, ["verdict"] = verdict, ["files"] = new JsonArray(made.Files.Select(f => (JsonNode)f).ToArray()) };
        return Verdict(rows, result, json);
    }
}
