//
//  `MeshConvert clip`: a clip onto a character's bones.
//
//    clip <source> <character.mesh>          one clip (a GLB or FBX with an animation, or one of
//                                            our own .anim files with the .mesh it belongs to)
//    clip set <source.mesh> <character.mesh> every clip the source mesh lists, frame for frame
//    clip check <character.mesh> <clip>      numbers for a clip on disk (AutoRig/ClipCheck.cs)
//    clip strip <character.mesh> <clip>      the source's skeleton over the character, frame by frame
//    clip cycles <mesh|folder>... [--write 1] every clip of the meshes: a closed cycle or a one-shot
//                                            (Rig/Cycles.cs), its numbers and the flag its file has;
//                                            --write 1 sets loop=#true (the header line only) on the
//                                            cyclic clips whose header says nothing
//
//  A clip written (clip, clip set, glb) keeps the loop flag of the file it replaces; with none
//  there and no --loop it gets loop=#true when it is a closed cycle, by the same measurement.
//
//  --retarget pose is the general rule (AutoRig/ClipRule.cs) and the default for a mesh rigged by
//  `rig` (its .meta says so) and for an .anim source; local and world are the two older modes for
//  a clip made on the character's own skeleton (Rig/Clips.cs).
//

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string ClipUsage =
        "MeshConvert clip <clip.fbx|clip.glb|clip.anim> <character.mesh> [--name n] [--retarget pose|local|world] [--align build|all|none] [--feet ik|fk] [--feet-pin ball|ankle|none] [--keep \"Bone,...\"] [--aim \"Bone,...\"]\n" +
        "                 [--mirror 1] [--marker \"name=frame,...\"] [--in-place 1] [--close 1] [--loop 1|0] [--fps n] [--source-mesh file] [--clip name|index] [--check 0] [--report json]\n" +
        "MeshConvert clip set <source.mesh> <character.mesh> [--only \"clip,...\"] [--align ...] [--feet ...] [--keep ...] [--aim ...] [--mirror 1] [--check 0] [--report json]\n" +
        "MeshConvert clip check <character.mesh> <clip name|file.anim> [--source <clip file> [--source-mesh file] [--clip n] [--align ...] [--feet ...] [--keep ...] [--aim ...] [--mirror 1]] [--json file]\n" +
        "MeshConvert clip cycles <character.mesh|folder>... [--write 1] [--json file]\n" +
        "MeshConvert clip fix <character.mesh> <clip> smooth|untwist|plant [...] [--force 1] [--dry 1]   (a fault fixed in the .anim in place, scored before and after: clip fix alone prints its usage)\n" +
        "MeshConvert clip strip <character.mesh> <clip name|file.anim> --out <png> [--source ... as check] [--frames 8] [--range first-last] [--view front|left|right|back|threequarter (several, by commas: a row each)] [--tile 300] [--colours palette|tint] [--props 0] [--bones 1]\n" +
        BodyKeysUsage + BodyGuideUsage;

    private static bool? Flag(Dictionary<string, string> opts, string key)
    {
        var text = Take(opts, key);
        return text == null ? null : text is "1" or "true" ? true : text is "0" or "false" ? false : throw new ArgumentException($"--{key} 1|0");
    }

    private static List<(string Name, double Frame)> Markers(string? text)
    {
        var markers = new List<(string, double)>();
        foreach (var item in List(text))
        {
            var at = item.IndexOf('=');
            if (at <= 0 || !double.TryParse(item[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var frame)) throw new ArgumentException($"--marker {item}: name=frame");
            markers.Add((item[..at].Trim(), frame));
        }
        return markers;
    }

    private static ClipImportOptions RuleOptions(Dictionary<string, string> opts) => new()
    {
        Align = Take(opts, "align") ?? "build", Feet = Take(opts, "feet") ?? "ik", FeetPin = Take(opts, "feet-pin") ?? "ball", Keep = List(Take(opts, "keep")), Aim = List(Take(opts, "aim")), Mirror = Flag(opts, "mirror") ?? false,
        SourceMesh = Take(opts, "source-mesh"), ClipName = Take(opts, "clip"),
    };

    private static int ClipCommand(string[] args)
    {
        if (args.Length > 0)
            switch (args[0])
            {
                case "set": return ClipSetCommand(args[1..]);
                case "check": return ClipCheckCommand(args[1..]);
                case "strip": return ClipStripCommand(args[1..]);
                case "cycles": return ClipCyclesCommand(args[1..]);
                case "fix": return ClipFixCommand(args[1..]);
                case "keys": return ClipKeysCommand(args[1..]);
                case "build": return ClipBuildCommand(args[1..]);
                case "guide": return ClipGuideCommand(args[1..]);
            }
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ClipUsage);
        var (source, mesh) = (positional[0], positional[1]);
        if (!File.Exists(source)) throw new ArgumentException($"no {source}");
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var report = Take(opts, "report");
        var replace = Flag(opts, "replace") ?? false;
        var own = source.EndsWith(".anim", StringComparison.OrdinalIgnoreCase);
        var mode = Take(opts, "retarget") ?? (own || AutoRigger.MarkedTemplate(mesh).Length > 0 ? "pose" : "local");
        JsonObject result;
        if (mode == "pose")
        {
            var o = RuleOptions(opts);
            o.Source = source;
            o.Mesh = mesh;
            o.Name = Take(opts, "name");
            o.Fps = Num(opts, "fps", 0);
            o.InPlace = Flag(opts, "in-place") ?? false;
            o.Close = Flag(opts, "close") ?? false;
            o.Loop = Flag(opts, "loop");
            o.Markers = Markers(Take(opts, "marker"));
            o.Replace = replace;
            var check = Flag(opts, "check") ?? true;
            NoMore(opts);
            var rig = o.Rig = ClipPose.Skinned(mesh);
            var imported = ClipPose.Import(o);
            result = imported.Report;
            if (check && rig != null)
            {
                var (rules, numbers) = ClipCheck.Run(ClipPlayback.Load(rig, imported.AnimPath), imported.Run, imported.Markers);
                Log.Info(ClipCheck.Table(imported.Name, rules).TrimEnd());
                result["check"] = numbers;
            }
        }
        else
        {
            if (own) throw new ArgumentException("an .anim source goes through --retarget pose");
            var name = Take(opts, "name");
            var fps = Num(opts, "fps", Rig.Clips.DefaultFps);
            var inPlace = Flag(opts, "in-place") ?? false;
            var close = Flag(opts, "close") ?? false;
            var loop = Flag(opts, "loop");
            NoMore(opts);
            result = Rig.ClipImport.Run(source, mesh, name, fps, inPlace, close, loop, mode, replace);
        }
        if (report != null) File.WriteAllText(report, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Log.Info($"RESULT {result.ToJsonString()}");
        return 0;
    }

    private static List<(string Name, string Path)> ClipsOf(string meshPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(meshPath))!;
        var clips = new List<(string, string)>();
        foreach (var node in KdlDocument.Parse(File.ReadAllText(meshPath), meshPath).NodesNamed("clips"))
            foreach (var clip in node.ChildrenNamed("clip"))
                clips.Add((clip.GetString(0), Path.Combine(folder, clip.GetString(1).Replace('/', Path.DirectorySeparatorChar))));
        return clips;
    }

    private static int ClipSetCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ClipUsage);
        var (sourceMesh, mesh) = (positional[0], positional[1]);
        if (!File.Exists(sourceMesh)) throw new ArgumentException($"no {sourceMesh}");
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var only = List(Take(opts, "only"));
        var report = Take(opts, "report");
        var check = Flag(opts, "check") ?? true;
        var replace = Flag(opts, "replace") ?? false;
        var rule = RuleOptions(opts);
        NoMore(opts);
        var clips = ClipsOf(sourceMesh);
        if (clips.Count == 0) throw new ArgumentException($"{sourceMesh} lists no clips");
        foreach (var name in only)
            if (clips.All(c => c.Name != name)) throw new ArgumentException($"--only {name}: {sourceMesh} has {string.Join(", ", clips.Select(c => c.Name))}");
        // Every clip it would make again onto an .anim that exists: refused before the first is written.
        if (!replace)
            foreach (var (name, _) in clips.Where(c => only.Count == 0 || only.Contains(c.Name)))
                Master.Exists(ClipPose.AnimPathFor(mesh, Rig.RigMath.SanitizeClipName(name)), "clip set", false, "--replace 1 (every clip made again from the source mesh's; their `edits` blocks kept)");
        var rig = ClipPose.Skinned(mesh);
        var all = new JsonArray();
        var lines = new List<string>();
        foreach (var (name, path) in clips)
        {
            if (only.Count > 0 && !only.Contains(name)) continue;
            var imported = ClipPose.Import(new ClipImportOptions { Source = path, Mesh = mesh, SourceMesh = sourceMesh, Name = name, Align = rule.Align, Feet = rule.Feet, FeetPin = rule.FeetPin, Rig = rig, Keep = rule.Keep, Aim = rule.Aim, Mirror = rule.Mirror });
            var line = $"{name,-18} frames {imported.Run.Frames.Length,3}  matched {imported.Run.Matched}/{imported.Run.Bones.Count}  markers {(imported.Markers.Count == 0 ? "-" : string.Join(" ", imported.Markers.Select(m => $"{m.Name}={m.Frame}")))}";
            if (check && rig != null)
            {
                var (rules, numbers) = ClipCheck.Run(ClipPlayback.Load(rig, imported.AnimPath), imported.Run, imported.Markers);
                imported.Report["check"] = numbers;
                var bad = rules.Where(r => r.Status != "pass").Select(r => $"{r.Status} {r.Name}").ToList();
                line += $"  check {RigCheck.Score(rules)}{(bad.Count > 0 ? " (" + string.Join(", ", bad) + ")" : "")}";
            }
            lines.Add(line);
            all.Add(imported.Report);
        }
        foreach (var line in lines) Log.Info(line);
        var result = new JsonObject { ["source_mesh"] = Path.GetFullPath(sourceMesh), ["mesh"] = Path.GetFullPath(mesh), ["align"] = rule.Align, ["clips"] = all };
        if (report != null) File.WriteAllText(report, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Log.Info($"RESULT {{\"clips\":{all.Count},\"mesh\":{JsonSerializer.Serialize(Path.GetFullPath(mesh))}}}");
        return 0;
    }

    // The clip on disk, and (with --source) the rule run again on its source, for the comparisons.
    private static (ClipPlayback Play, ClipRun? Run, List<(string Name, double Frame)>? Markers) LoadForCheck(string mesh, string clip, Dictionary<string, string> opts)
    {
        if (!File.Exists(mesh)) throw new ArgumentException($"no {mesh}");
        var rig = Rigged.Load(mesh);
        var play = ClipPlayback.Load(rig, ClipPlayback.Resolve(mesh, clip));
        var source = Take(opts, "source");
        var rule = RuleOptions(opts);
        if (source == null) return (play, null, null);
        rule.Source = source;
        rule.Mesh = mesh;
        rule.Fps = play.Anim.Fps;
        rule.Write = false;
        rule.Rig = rig;
        var imported = ClipPose.Import(rule);
        if (imported.Run.Frames.Length != play.Frames)
            Log.Warning($"{source} gives {imported.Run.Frames.Length} frames at {play.Anim.Fps} fps and the clip has {play.Frames}: checked without its source");
        return (play, imported.Run, imported.Source.Markers.Count > 0 ? imported.Source.Markers : null);
    }

    private static int ClipCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ClipUsage);
        var json = Take(opts, "json");
        var (play, run, markers) = LoadForCheck(positional[0], positional[1], opts);
        NoMore(opts);
        var (rules, numbers) = ClipCheck.Run(play, run, markers);
        if (json != null) File.WriteAllText(json, numbers.ToJsonString(Indented));
        Log.Info(ClipCheck.Table(Path.GetFileNameWithoutExtension(play.Path), rules).TrimEnd());
        Log.Info($"RESULT {numbers.ToJsonString()}");
        return rules.Any(r => r.Status == "fail") ? 2 : 0;
    }

    private static int ClipCyclesCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count == 0) throw new ArgumentException(ClipUsage);
        var write = Flag(opts, "write") ?? false;
        var json = Take(opts, "json");
        NoMore(opts);
        var result = Rig.ClipCycles.Run(positional, write, Log.Info);
        var flagged = (result["flagged"] as JsonArray)?.Count ?? 0;
        var clips = (result["clips"] as JsonArray) ?? [];
        Log.Info($"{clips.Count} clip(s), {clips.Count(c => c?["cyclic"]?.GetValue<bool>() == true)} cyclic; " + (write ? $"{flagged} flagged loop=#true" : "a dry listing (--write 1 sets the flags)"));
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        return 0;
    }

    private static int ClipStripCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(ClipUsage);
        var output = Take(opts, "out") ?? throw new ArgumentException("--out <png>");
        var frames = (int)Num(opts, "frames", 8);
        var view = Take(opts, "view") ?? "threequarter";
        var title = Take(opts, "title");
        var bones = Flag(opts, "bones") ?? false;
        int first = 0, last = -1;
        if (Take(opts, "range") is { } range)
        {
            var ends = range.Split('-');
            if (ends.Length != 2 || !int.TryParse(ends[0], out first) || !int.TryParse(ends[1], out last) || last < first) throw new ArgumentException($"--range {range}: first-last, frames");
        }
        var colours = Take(opts, "colours") ?? "palette";
        if (colours is not ("palette" or "tint")) throw new ArgumentException("--colours palette | tint (skin, cloth and props apart)");
        var props = Take(opts, "props") != "0";
        var tile = (int)Num(opts, "tile", 300);
        if (tile < 80) throw new ArgumentException("--tile: at least 80");
        var palette = Project.Current.Palette;
        var (play, run, _) = LoadForCheck(positional[0], positional[1], opts);
        NoMore(opts);
        var name = Path.GetFileNameWithoutExtension(play.Path);
        // As the game draws it: with what he holds and carries (a thrown prop gone from the hand
        // where the clip throws it) and in the palette's colours.
        var clip = positional[1].EndsWith(".anim", StringComparison.OrdinalIgnoreCase) ? name : positional[1];
        var figures = new Dictionary<int, (ClipPlayback, System.Numerics.Vector3[]?)>();
        (ClipPlayback, System.Numerics.Vector3[]?) Drawn(int frame)
        {
            var held = props ? Held.Drawn(positional[0], play.Rig, clip, play.Markers, frame, play.Frames - 1) : [];
            if (figures.TryGetValue(held.Count, out var done)) return done;
            var figure = held.Count == 0 ? play : ClipPlayback.Load(Held.With(play.Rig, held), ClipPlayback.Resolve(positional[0], positional[1]));
            return figures[held.Count] = (figure, colours == "palette" && File.Exists(palette) ? Render.TriangleColours(figure.Rig, palette) : null);
        }
        var sheet = ClipCheck.Strip(play, run, frames, view, title ?? $"{name}: {(run != null ? "source skeleton above, " : "")}{Path.GetFileNameWithoutExtension(positional[0])}{(run != null ? " below" : "")}, {view}", bones, first, last, tile, tile * 6 / 5, Drawn);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        sheet.Save(output);
        Log.Info($"wrote {output}");
        return 0;
    }
}
