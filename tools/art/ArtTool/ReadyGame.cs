//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game asks of its meshes and clips besides, and the check of a game's own tests. art.cfg:
//
//      [ready]
//      meshes = zebra, lion*               what the test holds for: without a line, for nothing
//      clips = zebra:*
//
//      [ready mesh zebra*]                 rows of the game's own, for what has such a name; every section that fits holds
//      bat = look: he holds the bat by its grip | look {mesh} clip=hold
//      hands = run: tools/hands.cmd {mesh}
//
//      [ready clip *:throw*]
//      aim = look: the ball leaves where he aims | look {mesh}:{clip} film=true
//
//  look: somebody has to see it, after `|` the call for its picture. run: a command, from the game's folder; it has passed when it ends with
//  0, and its last line is what is told. It is asked again when the mesh's or the clip's files or the line change: that the game's
//  code has, nobody knows here (again=true).
//

using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Ready
{
    private const string Section = "ready", OfGame = "game.";
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(10);

    private static IEnumerable<ReadyPart> Game(Game game, string kind, string subject, string? owner)
    {
        var first = owner == null ? null : $"{NameOf(owner)}:{subject.Split(':')[^1]}";
        foreach (var section in game.Art.GetGroups().Where(g => g.StartsWith(Section + " ", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            var words = section.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (words.Length < 3 || words[1] is not (Mesh or Clip)) throw new ArtException($"art.cfg [{section}]: as [ready mesh zebra*] or [ready clip *:throw*]");
            if (words[1] != kind || !words[2].Split(',', StringSplitOptions.TrimEntries).Any(p => FileSystemName.MatchesSimpleExpression(p, subject))) continue;
            var asked = first != null && words[2].Split(',', StringSplitOptions.TrimEntries).Any(p => FileSystemName.MatchesSimpleExpression(p, first));
            foreach (var key in game.Art.GetKeys(section).ToArray())
            {
                var line = game.Art.GetString(section, key, "");
                var id = OfGame + key.Trim().Replace(' ', '_');
                var (look, run) = (line.StartsWith("look:", StringComparison.OrdinalIgnoreCase), line.StartsWith("run:", StringComparison.OrdinalIgnoreCase));
                if (!look && !run) throw new ArtException($"art.cfg [{section}] {key}: `look: what to look at | the call for its picture`, or `run: a command`");
                // On the mesh whose clip it is; a command that is given the mesh measures each.
                if (asked && !(run && line.Contains("{mesh}", StringComparison.Ordinal))) continue;
                var what = line[(line.IndexOf(':') + 1)..].Trim();
                yield return new ReadyPart(id, kind, look ? Named(what.Split('|')[0].Trim(), subject) : $"the game's own `{key}`", w => [.. FilesOf(w), $"art.cfg#{section}#{key}"], w => look ? [Looked(id, Named(what, subject))] : [Ran(w.Studio.Game, id, Named(what, subject))]);
            }
        }
    }

    private static string Named(string text, string subject) => text.Replace("{mesh}", subject.Split(':')[0]).Replace("{clip}", subject.Split(':')[^1]);

    private static ReadyRow Looked(string id, string what) =>
        new() { Id = id, State = ReadyState.Look, Says = what.Split('|')[0].Trim(), Picture = what.Contains('|') ? what[(what.IndexOf('|') + 1)..].Trim() : "" };

    private static ReadyRow Ran(Game game, string id, string command)
    {
        var start = new ProcessStartInfo("cmd.exe") { WorkingDirectory = game.Root, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
        start.Arguments = OperatingSystem.IsWindows() ? $"/d /s /c \"{command}\"" : "";
        if (!OperatingSystem.IsWindows()) { start.FileName = "/bin/sh"; start.ArgumentList.Add("-c"); start.ArgumentList.Add(command); }
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        using var waits = Doing.For($"`{command}`, the game's own", outside: true);
        var (last, all) = ("", new object());
        void Heard(object _, DataReceivedEventArgs e) { if (!string.IsNullOrWhiteSpace(e.Data)) lock (all) last = e.Data.Trim(); }
        process.OutputDataReceived += Heard;
        process.ErrorDataReceived += Heard;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(Longest)) { process.Kill(entireProcessTree: true); return new ReadyRow { Id = id, Says = $"NOT KNOWN: `{command}` took longer than {Longest.TotalMinutes:0} minutes", Past = 1f }; }
        process.WaitForExit();
        return process.ExitCode == 0 ? new ReadyRow { Id = id, State = ReadyState.Passed, Says = last } : new ReadyRow { Id = id, Says = last.Length > 0 ? last : $"`{command}` ended with {process.ExitCode}", Past = 1f, Picture = "" };
    }

    // Of a mesh all it is made from but its clips, of a clip its .anim, what lies under it, the mesh, and the one whose clip it is.
    public static IEnumerable<string> FilesOf(ReadyWork work)
    {
        var (model, clip) = (work.Subject.Model, work.Subject.Clip);
        IEnumerable<string> files = work.Subject.Owner is { } owner ? model.Files.Concat(work.Studio.Model(owner, work.Studio.Game.Root).Files) : model.Files;
        foreach (var file in files.Where(f => !f.EndsWith(AnimFile.Extension, StringComparison.OrdinalIgnoreCase))) yield return file;
        if (clip != null) foreach (var file in ClipFiles(work.Studio, model, clip)) yield return file;
    }

    public static IEnumerable<string> ClipFiles(Studio studio, Model model, string clip)
    {
        for (var its = model.Listed(clip) ?? Clips.Drafted(studio, model, clip); its != null; its = its.Base) yield return Path.GetFullPath(model.Source.ClipPath(its));
    }

    // ---- by the kept files alone ----

    // Where the tool keeps what it worked out, in the game's .noz.
    private static string Worked(Game game, string record) => Path.Combine(game.Work, "ready", $"{Path.GetFileNameWithoutExtension(record)}.{ReadyMarks.Hash(game.Short(record).ToLowerInvariant())[..8]}{ReadyRecord.Extension}");

    // How it stood last: as the tool worked it out or as the file beside has it, whichever is of what the mesh is now. What somebody said is in the file alone.
    private static ReadyRecord Last(Game game, string path, ReadyMarks marks, IReadOnlyList<ReadyPart> parts)
    {
        var (beside, worked) = (ReadyRecord.Load(path), ReadyRecord.Load(Worked(game, path)));
        if (worked.Parts.Count == 0 || beside.Parts.Count > 0 && Behind(worked, marks, parts).Length > 0 && Behind(beside, marks, parts).Length == 0) return beside;
        worked.Said.Clear();
        worked.Said.AddRange(beside.Said);
        worked.Wrong = beside.Wrong;
        return worked;
    }

    // Why a record can't be gone by, "": it can. parts: what is asked today. step: also when only the tool asks more or otherwise than it did, which says nothing
    // against what was found of the same files.
    private static string Behind(ReadyRecord record, ReadyMarks marks, IReadOnlyList<ReadyPart>? parts, bool step = false)
    {
        if (record.Wrong.Length > 0) return $"a line of its file is none: `{record.Wrong}`";
        var changed = record.Files.Where(f => marks.Of(f.Key) != f.Value.Mark).Select(f => Path.GetFileName(f.Key)).ToArray();
        if (changed.Length > 0) return $"changed since: {Look.Few(changed, 4)}";
        if (parts != null && parts.Any(p => p.Turned && record.AskedOf(p.Id) is var its && !its.Any(f => f.Path == ReadyMarks.Turned) && marks.Turns(its.Select(f => f.Path)))) return "changed since: editor.cfg [mesh] island_weights";
        bool Games(string id) => id.StartsWith(OfGame, StringComparison.Ordinal);
        if (parts?.FirstOrDefault(p => !record.Parts.ContainsKey(p.Id) && (step || Games(p.Id))) is { } none) return $"never asked: {none.Id}";
        // A line that a merge lost: files are still named as asked by it.
        if (record.Files.SelectMany(f => f.Value.Parts).FirstOrDefault(p => !record.Parts.ContainsKey(p)) is { } lost) return $"never asked: {lost}";
        foreach (var (id, mark) in record.Parts)
        {
            var files = record.AskedOf(id);
            if (parts?.FirstOrDefault(p => p.Id == id) is not { } part) { if (parts == null || !step && !Games(id)) continue; return $"asked what nobody asks any more: {id}"; }
            if (ReadyMarks.Together(files, part.Rule) == mark) continue;
            // Two branches' halves put together: neither asked it of what it is now.
            if (!ReadyMarks.IsOfAnyRule(files, mark)) return $"{id} was asked of other files";
            if (step) return $"{id} was asked by an older rule";
        }
        return "";
    }

    public static Answer Kept(Game game, string[] names, Drafts? drafts = null)
    {
        var clock = Stopwatch.StartNew();
        if (names.Length == 0) names = [.. new[] { "meshes", "clips" }.SelectMany(k => game.Art.GetString(Section, k, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];
        if (names.Length == 0) return new Answer { Text = "nothing has to be ready: art.cfg has no [ready] with `meshes =` or `clips =`" };
        var (marks, text, count, bad) = (new ReadyMarks(game, drafts), new StringBuilder(), 0, 0);
        var meshes = game.ByName(MeshFile.Extension);
        var (seen, owners) = (new HashSet<string>(StringComparer.OrdinalIgnoreCase), new List<(string Subject, string Record)>());
        foreach (var name in names)
        {
            var clip = ClipFaults.Parse(name);
            var pattern = clip?.Mesh ?? name;
            string[] its = [.. meshes.Keys.Where(m => FileSystemName.MatchesSimpleExpression(pattern, m)).Order(StringComparer.Ordinal)];
            if (its.Length == 0 && File.Exists(Path.Combine(game.Root, pattern))) { its = [Path.GetFileNameWithoutExtension(pattern)]; meshes[its[0]] = Path.GetFullPath(Path.Combine(game.Root, pattern)); }
            if (its.Length == 0) { text.Append($"{name}: there is no such mesh\n"); bad++; }
            foreach (var mesh in its)
                if (clip == null)
                {
                    One(mesh, Mesh, RecordOf(meshes[mesh]), null);
                    owners.AddRange(Anims(game, mesh, meshes[mesh], "*").Where(a => a.Owner != null).Select(a => ($"{NameOf(a.Owner!)}:{a.Clip}", RecordOf(a.Owner!, a.Anim))));
                }
                else
                    foreach (var (called, anim, owner) in Anims(game, mesh, meshes[mesh], clip.Value.Clip))
                    {
                        One($"{mesh}:{called}", Clip, RecordOf(meshes[mesh], anim), owner);
                        if (owner != null) owners.Add(($"{NameOf(owner)}:{called}", RecordOf(owner, anim)));
                    }
        }
        // Whose clips they are has the looks: asked with them, each once.
        foreach (var (subject, path) in owners) One(subject, Clip, path, null);
        var all = FormattableString.Invariant($"{count - bad} of {count} ready, by their kept files ({clock.Elapsed.TotalSeconds:0.0} s)");
        return new Answer { Text = bad == 0 ? all : $"{all}\n{text}".TrimEnd(), Code = bad > 0 ? 1 : 0 };

        void One(string subject, string kind, string path, string? owner)
        {
            if (!seen.Add(Path.GetFullPath(path))) return;
            count++;
            var why = "";
            if (!File.Exists(path)) why = $"no file of it: art ready {subject} keep=on";
            else
            {
                var record = ReadyRecord.Load(path);
                if (Behind(record, marks, PartsOf(game, kind, subject, owner)) is { Length: > 0 } behind) why = $"out of date, {behind}: art ready {subject}";
                else
                {
                    var report = new Report(subject, record);
                    report.Take(record);
                    if (!report.IsReady) { text.Append(report.Line()).Append('\n'); bad++; return; }
                }
            }
            if (why.Length == 0) return;
            text.Append($"{subject}: {why}\n");
            bad++;
        }
    }

    private static IEnumerable<(string Clip, string Anim, string? Owner)> Anims(Game game, string name, string file, string pattern)
    {
        var mesh = MeshFile.Resolve(MeshFile.Load(file));
        foreach (var clip in mesh.Clips)
            if (FileSystemName.MatchesSimpleExpression(pattern, clip.Name) && Plays.Has(game, name, mesh, clip)) yield return (clip.Name, Path.GetFullPath(mesh.ClipPath(clip)), OwnerOf(mesh, clip));
    }

    // How it stands, for the last line of `save` and `check`: files alone, no run.
    private static string Stands(Studio studio, string name, string path, bool clip, string? owner = null)
    {
        var (marks, parts) = (new ReadyMarks(studio.Game, studio.Drafts), PartsOf(studio.Game, clip ? Clip : Mesh, name, owner));
        var record = Last(studio.Game, path, marks, parts);
        if (record.Parts.Count == 0) return $"ready: never run: ready {name}";
        var report = new Report(name, record);
        report.Take(record);
        var behind = Behind(record, marks, parts, step: true);
        var counts = report.Open.Count + report.Look.Count == 0 ? "nothing open" : $"{report.Open.Count} open{(report.Look.Count > 0 ? $", {report.Look.Count} to look at" : "")}";
        return behind.Length > 0 ? $"ready: {counts} at its last run, not run since ({behind}): ready {name}" : $"ready: {counts}{(report.IsReady ? "" : $": ready {name} list=true")}";
    }

    public static string StandsClip(Studio studio, string mesh, string clip, string path) => Stands(studio, $"{Path.GetFileNameWithoutExtension(mesh)}:{clip}", RecordOf(mesh, path), clip: true, OwnerOf(studio.Model(mesh, studio.Game.Root), clip));
    public static string Stands(Studio studio, string name, string mesh) => Stands(studio, name, RecordOf(mesh), clip: false);
    public static string Stands(Studio studio, Model model) => Stands(studio, model.Name, RecordOf(model.File), clip: false);
}
