//  `MeshConvert clip fix`: a clip's fault fixed in its .anim in place (Score/ClipFix.cs), scored
//  on that clip before and after (`rig score`'s rows), put back when a row got worse.

using System.Globalization;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string ClipFixUsage =
        "MeshConvert clip fix <character.mesh> <clip> <fix> [options] [--force 1] [--dry 1] [--bare 1 | --kit <kit.mesh>] [--scale s] [--json file]\n" +
        "  smooth  [--bones A,B] [--frames a-b] [--passes 4]   the bones' keys low-passed over the frames (the ends held); default: the clip's worst flicker, its bone, the bone above and the bones below, 0.15 s round it\n" +
        "  untwist [--chain arm_r|leg_l|spine|neck|\"left arm\"|A,B,C] [--frames a-b]   the chain's roll shared evenly over its joints, no bone moved; default: the clip's worst twist chain\n" +
        "  plant   [--foot left|right|both] [--all 1]   each standing contact over the warning pinned (the leg bent, the foot facing as it was), eased back 0.1 s after it lifts\n" +
        "  where   the clip's file and the mesh it belongs to\n" +
        "  The clip is scored before and after (rig score's rows on this clip); a row worse, or none of its own tool's (flicker, twist, feet) better, puts the file back (exit 3) unless --force 1; --dry 1 always puts it back.";

    private static int ClipFixCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        if (positional.Count != 3) throw new ArgumentException(ClipFixUsage);
        var (mesh, clip, op) = (positional[0], positional[1], positional[2]);
        var force = Flag(opts, "force") ?? false;
        var dry = Flag(opts, "dry") ?? false;
        var json = Take(opts, "json");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale") is { } sc ? float.Parse(sc, CultureInfo.InvariantCulture) : (float?)null;
        string? bonesOpt = Take(opts, "bones"), framesOpt = Take(opts, "frames"), chainOpt = Take(opts, "chain"), footOpt = Take(opts, "foot");
        var passes = (int)Num(opts, "passes", 4);
        var all = Flag(opts, "all") ?? false;
        NoMore(opts);
        if (op == "where")
        {
            // The clip's file and the mesh it belongs to (the one whose `<name>/` folder holds it).
            var file = ClipPlayback.Resolve(mesh, clip).Path;
            var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
            var owner = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(folder) + ".mesh");
            var where = new JsonObject { ["anim"] = Path.GetFullPath(file), ["owner"] = File.Exists(owner) ? owner : Path.GetFullPath(mesh) };
            Log.Info($"{clip}: {where["anim"]} (its mesh {where["owner"]})");
            Log.Info($"RESULT {where.ToJsonString()}");
            return 0;
        }
        if (op is not ("smooth" or "untwist" or "plant")) throw new ArgumentException(ClipFixUsage);

        var rig = Rigged.Load(mesh);
        var (anim, play) = ClipFix.Open(rig, clip);
        var original = File.ReadAllBytes(anim);
        var before = ScoreCompare.Run(mesh, "before", bare, kit, scale, clip);
        var run = new ClipFixRun { Op = op, Clip = clip, Anim = anim, FirstFrame = 0, LastFrame = play.Frames - 1 };
        (int, int) Frames(string? text, int first, int last)
        {
            if (text == null) return (first, last);
            var parts = text.Split('-');
            int a = int.Parse(parts[0], CultureInfo.InvariantCulture), b = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : a;
            return (Math.Clamp(a, 0, play.Frames - 1), Math.Clamp(b, 0, play.Frames - 1));
        }
        var fps = play.Anim.Fps > 0 ? play.Anim.Fps : 24;
        var ramp = Math.Max(1, (int)Math.Round(ClipFix.RampSeconds * fps));
        var locals = ClipFix.Locals(rig, play);
        HashSet<int> changed;
        switch (op)
        {
            case "smooth":
            {
                List<int> bones;
                int first = 0, last = play.Frames - 1;
                if (bonesOpt != null) bones = bonesOpt.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(rig.Need).ToList();
                else
                {
                    var worst = before.Flicker.Patches.FirstOrDefault() ?? throw new ArgumentException($"{clip}: no flicker to smooth; name --bones");
                    var b = rig.Need(worst.Bone);
                    // The bone, the one above and the ones below it: a flicker on a part's skin
                    // comes from the joints at either end of it.
                    bones = [.. new[] { rig.Bones[b].ParentIndex, b }.Where(x => x >= 0), .. Enumerable.Range(0, rig.Bones.Count).Where(x => rig.Bones[x].ParentIndex == b)];
                    var at = int.Parse(worst.Where[(worst.Where.LastIndexOf(':') + 1)..], CultureInfo.InvariantCulture);
                    var half = (int)Math.Round(0.15 * fps);
                    (first, last) = (Math.Max(0, at - half), Math.Min(play.Frames - 1, at + half));
                    run.Notes.Add($"the worst flicker: {worst.Where} {worst.Part} ({worst.Bone}), score {worst.Score:0}");
                }
                (first, last) = Frames(framesOpt, first, last);
                ClipFix.Smooth(rig, locals, bones, first, last, passes);
                changed = [.. bones];
                (run.FirstFrame, run.LastFrame) = (first, last);
                break;
            }
            case "untwist":
            {
                var name = chainOpt ?? before.Twist.Chains.FirstOrDefault(c => c.Level != "pass")?.Name
                    ?? throw new ArgumentException($"{clip}: no twist chain warns; name --chain");
                var chain = ClipFix.Chain(rig, name);
                var (first, last) = Frames(framesOpt, 0, play.Frames - 1);
                changed = ClipFix.Untwist(rig, locals, chain, first, last, ramp);
                (run.FirstFrame, run.LastFrame) = (first, last);
                run.Notes.Add($"the chain {name}: {string.Join(", ", chain.Select(j => rig.Short[j]))}");
                break;
            }
            default:
                changed = ClipFix.Plant(rig, clip, play, locals, before.Target.Scale, footOpt ?? "both", all, run.Notes);
                break;
        }
        run.Bones = [.. changed.OrderBy(j => j)];
        if (changed.Count == 0)
        {
            Log.Info($"clip fix {op} {clip}: nothing to change{(run.Notes.Count > 0 ? ": " + string.Join("; ", run.Notes) : "")}");
            return 0;
        }

        var text = File.ReadAllText(anim);
        var written = ClipFix.Write(text, rig, play, locals, changed);
        ScoreSide after;
        try
        {
            File.WriteAllText(anim, written);
            run.MovedMm = ClipFix.Off(rig, ClipPlayback.Load(rig, anim), locals, changed);
            after = ScoreCompare.Run(mesh, "after", bare, kit, scale, clip);
        }
        catch
        {
            File.WriteAllBytes(anim, original);
            throw;
        }
        var rows = ScoreCompare.Rows(before, after);
        var worse = rows.Where(r => r.Verdict == "worse").ToList();
        var better = rows.Where(r => r.Verdict == "better").ToList();
        // What it aims at must come out better: smooth the flicker, untwist the twist, plant the feet.
        var aim = op switch { "smooth" => "flicker", "untwist" => "twist", _ => "feet" };
        var kept = !dry && (force || (worse.Count == 0 && better.Any(r => r.Tool == aim)));
        if (!kept) File.WriteAllBytes(anim, original);
        var outcome = dry ? "dry run: put back" : kept ? (worse.Count > 0 ? "written (forced: rows worse)" : "written") : worse.Count > 0 ? "refused: rows worse, put back" : $"refused: no {aim} row better, put back";
        Log.Info($"clip fix {op} {clip} ({anim}): {string.Join(", ", run.Bones.Select(j => rig.Short[j]))}, frames {run.FirstFrame}-{run.LastFrame}; keys within {run.MovedMm:0.00} mm of the pose asked");
        foreach (var note in run.Notes.Take(12)) Log.Info($"  {note}");
        if (run.Notes.Count > 12) Log.Info($"  ... {run.Notes.Count - 12} more notes");
        Log.Info(ScoreCompare.Table(before, after, rows).TrimEnd());
        Log.Info($"{outcome}");
        var result = new JsonObject
        {
            ["op"] = op, ["clip"] = clip, ["anim"] = Path.GetFullPath(anim), ["outcome"] = outcome, ["written"] = kept,
            ["bones"] = new JsonArray(run.Bones.Select(j => (JsonNode)rig.Short[j]).ToArray()), ["frames"] = new JsonArray(run.FirstFrame, run.LastFrame),
            ["offMm"] = Math.Round(run.MovedMm, 3), ["notes"] = new JsonArray(run.Notes.Select(n => (JsonNode)n).ToArray()),
            ["worse"] = new JsonArray(worse.Select(r => (JsonNode)$"{r.Tool} {r.Measure}").ToArray()),
            ["better"] = new JsonArray(better.Select(r => (JsonNode)$"{r.Tool} {r.Measure}").ToArray()),
            ["score"] = ScoreCompare.Json(before, after, rows),
        };
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return kept || dry ? 0 : 3;
    }
}
