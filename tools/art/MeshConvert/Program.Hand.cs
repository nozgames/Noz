//
//  `MeshConvert hand`: do the fingers obey how fingers work (Hands/, README "Fingers").
//
//    hand check <mesh> [--clips a,b] [--pose rest|fist|<clip>@<f>] [--trace <clip>] [--guns a,b] [--from <folder>]
//               [--holds 1] [--top 40] [--all 1] [--rules skin,thumb] [--sheet png] [--json f]
//    hand fix   <mesh> <clip> [--frames a-b] [--force 1] [--dry 1] [--json f]
//

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Hands;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string HandUsage =
        "hand check <mesh> [--clips a,b] [--pose rest|fist|<clip>@<frame>] [--trace <clip>] [--guns a,b] [--from <folder>] [--holds 1] [--top 40] [--all 1] [--rules skin,thumb] [--sheet out.png] [--json file]\n" +
        "  every hand's fingers in every clip against what fingers can do (exit 2 on a FAIL); the first-person arms with each gun's clips, any rigged character or kit with its clips\n" +
        "hand fix <mesh> <clip> [--frames a-b] [--force 1] [--dry 1] [--keys ignore] [--json file]\n" +
        "  the finger joints (not the thumb's) brought back inside their limits with the least turn, only those bones' keys; scored before and after, put back when worse (exit 3);\n" +
        "  a first-person clip is refused (its fingers are its .keys recipe's holds: the key and the hold's line named) unless --keys ignore, for a copy";

    private static int HandCommand(string[] args) => args.Length == 0
        ? throw new ArgumentException(HandUsage)
        : args[0] switch
        {
            "check" => HandCheckCommand(args[1..]),
            "fix" => HandFixCommand(args[1..]),
            _ => throw new ArgumentException(HandUsage),
        };

    // The first-person arms: a mesh with an `arms/` folder of recipes beside it.
    private static bool IsArms(string mesh)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mesh))!, "arms");
        return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.keys").Any();
    }

    private static int HandCheckCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(HandUsage);
        var mesh = positional[0];
        var only = Take(opts, "clips");
        var pose = Take(opts, "pose");
        var trace = Take(opts, "trace");
        var guns = Take(opts, "guns")?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var from = Take(opts, "from");
        var holds = Num(opts, "holds", 0) != 0;
        if (guns.Length == 0 && (holds || IsArms(mesh))) guns = ArmsGuns(IsArms(mesh) ? mesh : Project.Current.Arms("hand check --holds"));
        var top = (int)Num(opts, "top", 40);
        var all = Num(opts, "all", 0) != 0;
        var sheet = Take(opts, "sheet");
        var json = Take(opts, "json");
        var rules = Take(opts, "rules")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        NoMore(opts);
        var wholeMesh = only == null && pose == null;      // the skin at rest and bent alone: once a mesh, with every clip
        if (trace != null) only = trace;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rows = new List<HandRow>();
        var places = new List<HandPlace>();
        var wanted = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        HandRig rig;
        if (IsArms(mesh) && pose == null)
        {
            if (wanted != null) guns = [.. guns.Where(g => wanted.Any(c => ArmsScene.GunOf(c) == g))];
            rig = null!;
            foreach (var gun in guns)
            {
                var scene = ArmsScene.Load(mesh, gun);
                rig = HandCheck.RigOf(scene);
                if (rig.Hands.Count == 0) break;
                foreach (var name in scene.Clips())
                {
                    if (wanted != null && !wanted.Contains(name)) continue;
                    var clip = HandCheck.WithSkin(scene, HandCheck.ArmsClip(scene, name, scene.Clip(ArmsFile(scene, name, from))));
                    var found = HandScan.Clip(rig, clip, r => HandCheck.ShowArms(mesh, r));
                    rows.AddRange(found);
                    if (trace == name) Log.Info(HandTrace.Text(rig, clip));
                    if (sheet != null) places.AddRange(found.Where(r => r.Status != "PASS").Select(r => new HandPlace { Row = r, Clip = clip, Rig = rig, Scene = scene }));
                }
            }
            if (rig.Hands.Count > 0)
            {
                rows.InsertRange(0, HandScan.Rest(rig, mesh));
                var scene = ArmsScene.Load(mesh, guns.FirstOrDefault() ?? ArmsGuns(mesh)[0]);
                var skin = wholeMesh ? HandCheck.ArmsRest(scene) : [];
                rows.InsertRange(0, skin);
                if (sheet != null) places.AddRange(skin.Where(r => r.Status != "PASS" && r.Pose != null).Select(r => new HandPlace { Row = r, Clip = r.Pose!, Rig = HandCheck.RigOf(scene), Scene = scene }));
            }
        }
        else
        {
            var body = Rigged.Load(mesh);
            rig = HandRig.Find(body.Bones);
            if (rig.Hands.Count > 0)
            {
                var skin = HandSkin.Of(body);
                skin.Build(rig);
                var clips = pose != null ? [HandCheck.Pose(body, pose)] : HandCheck.Clips(body, only);
                if (pose == null && only == null) clips.Add(HandCheck.Pose(body, "gamefist"));
                if (holds) clips.AddRange(HandCheck.HeldAsArms(body, Project.Current.Arms("hand check --holds"), guns));
                foreach (var clip in clips)
                {
                    clip.Skin = skin;
                    var found = HandScan.Clip(rig, clip, r => HandCheck.ShowMesh(mesh, r));
                    rows.AddRange(found);
                    if (trace != null && clip.Name == trace) Log.Info(HandTrace.Text(rig, clip));
                    if (sheet != null) places.AddRange(found.Where(r => r.Status != "PASS").Select(r => new HandPlace { Row = r, Clip = clip, Rig = rig, Body = body }));
                }
                rows.InsertRange(0, HandScan.Rest(rig, mesh));
                var restSkin = wholeMesh ? skin.RestRows(rig, mesh) : [];
                rows.InsertRange(0, restSkin);
                if (sheet != null) places.AddRange(restSkin.Where(r => r.Status != "PASS" && r.Pose != null).Select(r => new HandPlace { Row = r, Clip = r.Pose!, Rig = rig, Body = body }));
            }
        }
        if (rig.Hands.Count == 0)
        {
            Log.Info($"{Path.GetFileName(mesh)}: {rig.Why}: nothing to judge (PASS)");
            Log.Info($"RESULT {new JsonObject { ["mesh"] = mesh, ["fail"] = 0, ["look"] = 0, ["hands"] = 0, ["why"] = rig.Why }.ToJsonString()}");
            return 0;
        }
        if (rules != null)
        {
            bool Wanted(HandRow r) => rules.Any(x => r.Rule.StartsWith(x, StringComparison.Ordinal));
            rows.RemoveAll(r => !Wanted(r));
            places.RemoveAll(p => !Wanted(p.Row));
        }
        rows = HandScan.Rank(rows);
        Log.Info(HandScan.Table(rows, top, all).TrimEnd());
        Log.Info($"{rig.Hands.Count} hands, {rows.Select(r => r.Clip).Distinct().Count()} clips or poses, {watch.Elapsed.TotalSeconds:0.0} s");
        var fails = rows.Count(r => r.Status == "FAIL");
        var looks = rows.Count(r => r.Status == "LOOK");
        if (sheet != null && places.Count > 0)
        {
            var picked = HandSheet.Pick(places, top);
            foreach (var file in HandSheet.Write(picked, sheet)) Log.Info($"sheet {file}");
        }
        var result = new JsonObject { ["mesh"] = mesh, ["fail"] = fails, ["look"] = looks, ["seconds"] = Math.Round(watch.Elapsed.TotalSeconds, 1), ["faults"] = HandScan.FaultsJson(rows), ["rows"] = HandScan.Json(rows) };
        if (json != null) File.WriteAllText(json, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return fails > 0 ? 2 : 0;
    }

    // `hand fix`: a character's clip with its finger joints brought inside their comfortable limits
    // (HandFix: each joint clamped with the least turn, the end joint kept within its lead of the
    // middle one; the thumb left alone, its hinge being estimated; what the rig's own rest already
    // breaks kept), only those bones' keys rewritten (ClipFix.Write). Scored before and after: the
    // hands' rows and `rig score`'s; put back (exit 3) when a hand row FAILs that did not, a score row
    // got worse, or no FAIL went, unless --force 1. A first-person clip made from a `.keys` recipe is
    // refused: its fingers are the recipe's holds, which it names with the key's time.
    private static int HandFixCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 2) throw new ArgumentException(HandUsage);
        var (mesh, clip) = (positional[0], positional[1]);
        var framesOpt = Take(opts, "frames");
        var force = Flag(opts, "force") ?? false;
        var dry = Flag(opts, "dry") ?? false;
        var json = Take(opts, "json");
        var ignoreKeys = Take(opts, "keys") == "ignore";
        NoMore(opts);
        if (IsArms(mesh) && !ignoreKeys && HandKeys.Find(mesh, clip) is { } keys)
        {
            var scene = ArmsScene.Load(mesh, ArmsScene.GunOf(clip));
            var rows = HandScan.Rank(HandCheck.Arms(scene, clip, scene.Clip(ArmsFile(scene, clip, null)))).Where(r => r.Status == "FAIL").ToList();
            var idle = Path.GetRelativePath(Project.Current.Root, scene.ClipFile($"{ArmsScene.GunOf(clip)}_idle")).Replace('\\', '/');
            Log.Info(keys.InRecipe
                ? $"hand fix {clip}: refused, the clip is made from {keys.File} (its `clip {clip}` block): its fingers are the holds its keys name; change the hold there, then make the clip again (`arms key`)"
                : $"hand fix {clip}: refused, a first-person clip; it has no block in {keys.File}, so its finger keys are its own (.anim) and `hold` there is {idle}'s; --keys ignore writes the fix into the .anim, a master: only when meant");
            var said = new HashSet<string>();
            foreach (var r in rows)
            {
                var ms = r.Frame * 1000.0 / 30;
                var key = keys.InRecipe ? keys.At(r.Hand, ms) : null;
                var line = !keys.InRecipe ? "its own keys"
                    : key == null || key.Hold == "hold" ? $"the {r.Hand} hand takes `hold`{(key != null ? $" (key at {key.Ms:0} ms)" : "")}: the idle's own fingers, {idle}"
                    : $"the {r.Hand} key at {key.Ms:0} ms holds `{key.Hold}` ({keys.File}:{key.HoldLine}: {key.HoldText})";
                if (!said.Add(line + r.Finger + r.Rule)) continue;
                Log.Info($"  {r.Place}, frame {r.Frame} ({ms:0} ms): {r.Text}; {line}");
                if (said.Count >= 12) break;
            }
            Log.Info("(--keys ignore fixes the .anim itself: for a copy, since the recipe makes it again)");
            Log.Info($"RESULT {new JsonObject { ["clip"] = clip, ["outcome"] = "refused: the fingers come from a .keys recipe", ["keys"] = keys.File, ["inRecipe"] = keys.InRecipe, ["fails"] = rows.Count }.ToJsonString()}");
            return 3;
        }

        var body = Rigged.Load(mesh);
        var rig = HandRig.Find(body.Bones);
        if (rig.Hands.Count == 0) { Log.Info($"{Path.GetFileName(mesh)}: {rig.Why}: nothing to fix"); return 0; }
        var (anim, play) = ClipFix.Open(body, clip);
        var original = File.ReadAllBytes(anim);
        List<HandRow> Hands() => HandScan.Rank(HandCheck.Clips(body, clip).SelectMany(c => HandScan.Clip(rig, c, r => HandCheck.ShowMesh(mesh, r))).ToList());
        var handsBefore = Hands();
        var before = ScoreCompare.Run(mesh, "before", false, null, null, clip);
        var locals = ClipFix.Locals(body, play);
        var world = locals.Select(l => ClipFix.World(body, l)).ToArray();
        int first = 0, last = play.Frames - 1;
        if (framesOpt != null)
        {
            var parts = framesOpt.Split('-');
            first = Math.Clamp(int.Parse(parts[0], CultureInfo.InvariantCulture), 0, last);
            last = Math.Clamp(int.Parse(parts.Length > 1 ? parts[1] : parts[0], CultureInfo.InvariantCulture), first, last);
        }
        var notes = new List<string>();
        var changed = HandFix.Apply(rig, world, first, last, notes);
        if (changed.Count == 0) { Log.Info($"hand fix {clip}: every finger joint within its limits, nothing to change"); return 0; }
        for (var f = 0; f < world.Length; f++)
            foreach (var j in changed)
            {
                var p = body.Bones[j].ParentIndex;
                locals[f][j] = p >= 0 && Matrix4x4Invert(world[f][p], out var inverse) ? world[f][j] * inverse : world[f][j];
            }
        ScoreSide after;
        List<HandRow> handsAfter;
        try
        {
            File.WriteAllText(anim, ClipFix.Write(File.ReadAllText(anim), body, play, locals, changed));
            handsAfter = Hands();
            after = ScoreCompare.Run(mesh, "after", false, null, null, clip);
        }
        catch
        {
            File.WriteAllBytes(anim, original);
            throw;
        }
        var rows2 = ScoreCompare.Rows(before, after);
        var worse = rows2.Where(r => r.Verdict == "worse").Select(r => $"{r.Tool} {r.Measure}").ToList();
        string Key(HandRow r) => $"{r.Rule} {r.Place}";
        var failedBefore = handsBefore.Where(r => r.Status == "FAIL").Select(Key).ToHashSet();
        var newFails = handsAfter.Where(r => r.Status == "FAIL" && !failedBefore.Contains(Key(r))).Select(r => $"hands {Key(r)}").ToList();
        worse.AddRange(newFails);
        int fb = handsBefore.Count(r => r.Status == "FAIL"), fa = handsAfter.Count(r => r.Status == "FAIL");
        int lb = handsBefore.Count(r => r.Status == "LOOK"), la = handsAfter.Count(r => r.Status == "LOOK");
        var kept = !dry && (force || (worse.Count == 0 && (fa < fb || (fa == fb && la < lb))));
        if (!kept) File.WriteAllBytes(anim, original);
        var outcome = dry ? "dry run: put back" : kept ? (worse.Count > 0 ? "written (forced: rows worse)" : "written") : worse.Count > 0 ? "refused: rows worse, put back" : "refused: no finger row better, put back";
        Log.Info($"hand fix {clip} ({anim}): {changed.Count} finger bones, frames {first}-{last}");
        foreach (var note in notes.Take(16)) Log.Info($"  {note}");
        if (notes.Count > 16) Log.Info($"  ... {notes.Count - 16} more");
        Log.Info($"fingers: {fb} FAIL, {lb} LOOK before; {fa} FAIL, {la} LOOK after");
        Log.Info(ScoreCompare.Table(before, after, rows2).TrimEnd());
        foreach (var w in worse) Log.Info($"  worse: {w}");
        Log.Info(outcome);
        var result = new JsonObject
        {
            ["clip"] = clip, ["anim"] = Path.GetFullPath(anim), ["outcome"] = outcome, ["written"] = kept,
            ["bones"] = new JsonArray(changed.OrderBy(j => j).Select(j => (JsonNode)body.Short[j]).ToArray()), ["frames"] = new JsonArray(first, last),
            ["fingers"] = new JsonObject { ["failBefore"] = fb, ["failAfter"] = fa, ["lookBefore"] = lb, ["lookAfter"] = la },
            ["worse"] = new JsonArray(worse.Select(w => (JsonNode)w).ToArray()),
            ["score"] = ScoreCompare.Json(before, after, rows2),
        };
        if (json != null) File.WriteAllText(json, result.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        Log.Info($"RESULT {result.ToJsonString()}");
        return kept || dry ? 0 : 3;
    }

    private static bool Matrix4x4Invert(System.Numerics.Matrix4x4 m, out System.Numerics.Matrix4x4 inverse) => System.Numerics.Matrix4x4.Invert(m, out inverse);
}
