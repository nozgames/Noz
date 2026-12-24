//
//  The score tools (README "Scoring a posed character"): rig twist, rig faces,
//  rig limbs, rig flicker and rig score, each on the mesh and its clips as the game plays them
//  (Score/ScoreClips.cs). Exit 2 when a row fails, as rig doctor.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static int RigTwistCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig twist <rigged.mesh> [--clips a,b] [--json file]   (roll about each bone's length, per chain, every clip frame; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        var report = TwistScan.Run(rig, ScoreClips.Load(rig, only));
        Log.Info(TwistScan.Table(rig, report).TrimEnd());
        var result = TwistScan.Json(report);
        result["mesh"] = rig.Path;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigFacesCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig faces <rigged.mesh> [--clips a,b] [--top 12] [--json file] [--sheet png [--marked 1]] [--bare 1 | --kit <kit.mesh>] [--scale s] [--probe x,y,z@clip:frame[:reach]]   (inverted, folded, caved, collapsed, stretched, sliver faces in every clip frame, as patches ranked by what a player sees of them; a body is judged in the kit that wears it; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var top = (int)Num(opts, "top", 12);
        var json = Take(opts, "json");
        var sheet = Take(opts, "sheet");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        var marked = Num(opts, "marked", 0) != 0;
        var probe = Take(opts, "probe");
        NoMore(opts);
        var target = ScoreTarget.Of(positional[0], bare, kit);
        if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var rig = Rigged.Load(target.Path);
        if (probe != null)
        {
            // --probe x,y,z@clip:frame[:reach]
            var (point, rest) = (probe[..probe.IndexOf('@')], probe[(probe.IndexOf('@') + 1)..].Split(':'));
            var xyz = point.Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var reach = rest.Length > 2 ? float.Parse(rest[2], System.Globalization.CultureInfo.InvariantCulture) : 0.04f * rig.Mesh.H;
            Log.Info(FaceScan.Probe(rig, ScoreClips.Load(rig, rest[0])[0], int.Parse(rest[1]), new System.Numerics.Vector3(xyz[0], xyz[1], xyz[2]), reach).TrimEnd());
            return 0;
        }
        var report = FaceScan.Run(rig, ScoreClips.Load(rig, only), target.Scale);
        Log.Info(FaceScan.Table(rig, report, top).TrimEnd());
        if (sheet != null)
        {
            ScoreSheet.Of(rig, report.Patches.Where(p => p.Score > 0 && p.Spot != null).Take(top).Select(p => p.Spot!).ToList(),
                $"{Path.GetFileNameWithoutExtension(rig.Path)}: posed faces, the first {top} by what is seen", size: 400, plain: !marked).Save(sheet);
            Log.Info($"wrote {sheet}");
        }
        var result = FaceScan.Json(report);
        result["mesh"] = rig.Path;
        result["named"] = target.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }
    private static int RigFeetCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig feet <rigged.mesh> [--clips a,b] [--top 12] [--json file] [--bare 1 | --kit <kit.mesh>] [--scale s] [--trace <clip>]   (each foot's contacts in every clip: how far it slides, its fastest step, how far it sinks; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var top = (int)Num(opts, "top", 12);
        var json = Take(opts, "json");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        var trace = Take(opts, "trace");
        NoMore(opts);
        var target = ScoreTarget.Of(positional[0], bare, kit);
        if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var rig = Rigged.Load(target.Path);
        if (trace != null)
        {
            // --trace <clip>: each frame's soles, how many of their vertices are down, their step.
            var sb = new System.Text.StringBuilder();
            var clip = ScoreClips.Load(rig, trace).Single();
            FootScan.Contacts(rig, clip.Name, clip.Play, target.Scale, null, sb);
            Log.Info(sb.ToString().TrimEnd());
        }
        var report = FootScan.Run(rig, ScoreClips.Load(rig, only), target.Scale);
        Log.Info(FootScan.Table(report, top).TrimEnd());
        var result = FootScan.Json(report);
        result["mesh"] = target.Path;
        result["named"] = target.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigScoreCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig score <rigged.mesh> [--against <mesh | git rev>] [--sheet png] [--each 3] [--json file] [--bare 1 | --kit <kit.mesh>] [--scale s]   (every score tool, on this version and another: before, after, better or worse a row, no total; one picture of each side's worst places drawn on both; exit 2 when a row is worse)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var against = Take(opts, "against");
        var sheet = Take(opts, "sheet");
        var each = (int)Num(opts, "each", 3);
        var json = Take(opts, "json");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale") is { } sc ? float.Parse(sc, System.Globalization.CultureInfo.InvariantCulture) : (float?)null;
        NoMore(opts);
        ScoreSide? before = null;
        if (against != null)
        {
            var path = File.Exists(against) ? against : ScoreCompare.AtRevision(positional[0], against);
            before = ScoreCompare.Run(path, File.Exists(against) ? "before" : against, bare, kit, scale);
        }
        var after = ScoreCompare.Run(positional[0], against == null ? Path.GetFileNameWithoutExtension(positional[0]) : File.Exists(against) ? "after" : "now", bare, kit, scale);
        var rows = ScoreCompare.Rows(before, after);
        Log.Info(ScoreCompare.Table(before, after, rows).TrimEnd());
        if (sheet != null)
        {
            ScoreCompare.Sheet(before, after, each).Save(sheet);
            Log.Info($"wrote {sheet}");
        }
        var result = ScoreCompare.Json(before, after, rows);
        if (sheet != null) result["sheet"] = Path.GetFullPath(sheet);
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return rows.Any(r => r.Verdict == "worse") ? 2 : 0;
    }

    private static int RigFlickerCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig flicker <rigged.mesh> [--clips a,b] [--top 12] [--json file] [--bare 1 | --kit <kit.mesh>] [--scale s]   (faces whose normal swings out and back far faster than their bone, every clip frame, as patches ranked by area and frames; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var top = (int)Num(opts, "top", 12);
        var json = Take(opts, "json");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        NoMore(opts);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var target = ScoreTarget.Of(positional[0], bare, kit);
        if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var rig = Rigged.Load(target.Path);
        var report = FlickerScan.Run(rig, ScoreClips.Load(rig, only), target.Scale);
        Log.Info(FlickerScan.Table(report, top).TrimEnd());
        Log.Info($"({watch.Elapsed.TotalSeconds:0.0} s)");
        var result = FlickerScan.Json(report);
        result["mesh"] = target.Path;
        result["named"] = target.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigRingsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig rings <rigged.mesh> [--limbs \"upper arm,shin\"] [--trace <limb>] [--json file]   (the shape along each limb at rest: a tube, a stack of rings or a muscle; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var limbs = Take(opts, "limbs");
        var trace = Take(opts, "trace");
        var json = Take(opts, "json");
        NoMore(opts);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var rig = Rigged.Load(positional[0]);
        var report = RingScan.Run(rig, limbs);
        Log.Info(RingScan.Table(report).TrimEnd());
        if (trace != null)
            foreach (var l in report.Limbs.Where(l => l.Limb.Contains(trace, StringComparison.OrdinalIgnoreCase)))
                Log.Info(RingScan.Trace(l).TrimEnd());
        Log.Info($"({watch.Elapsed.TotalSeconds:0.0} s)");
        var result = RingScan.Json(report);
        result["mesh"] = rig.Path;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigArmsCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig arms <rigged.mesh> [--clips a,b] [--json file]   (does an arm read as bone and muscle or as a hose: its outline at the elbow, how sharply it bends, the elbow's hinge, how long it is straight, the hand's turn, in every clip; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var json = Take(opts, "json");
        NoMore(opts);
        var rig = Rigged.Load(positional[0]);
        var rows = ArmShapeScan.Run(rig, ScoreClips.Load(rig, only));
        Log.Info(ArmShapeScan.Table(rows).TrimEnd());
        var result = ArmShapeScan.Json(rows);
        result["mesh"] = rig.Path;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return rows.Any(r => r.Level == "fail") ? 2 : 0;
    }

    private static int RigHeftCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig heft <rigged.mesh> [--clips a,b] [--top 16] [--json file] [--sheet png [--against <mesh>] [--sheet-clips a,b]] [--bare 1 | --kit <kit.mesh>] [--scale s] [--speed m/s]   (how heavy it moves: its mass from its volume, the centre of mass every frame, and per clip balance, the push from the ground, the footfall, pace for its size in the game (--speed: the run speed, else its character's in art.cfg), a dead stop or top, a dead hold; who leads a swing shown; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var top = (int)Num(opts, "top", 16);
        var json = Take(opts, "json");
        var sheet = Take(opts, "sheet");
        var against = Take(opts, "against");
        var sheetClips = Take(opts, "sheet-clips");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        var speed = Take(opts, "speed");
        NoMore(opts);
        (ThroughScan.Scene Scene, HeftReport Report, ScoreTarget Target) Judge(string path)
        {
            var target = ScoreTarget.Of(path, bare, kit);
            if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
            if (speed != null) target.Speed = float.Parse(speed, System.Globalization.CultureInfo.InvariantCulture);
            if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
            var scene = ThroughScan.Scene.Load(target.Path);
            return (scene, HeftScan.Run(scene, ScoreClips.Load(scene.Rig, only), target.Scale, runSpeed: target.Speed), target);
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var (scene, report, mine) = Judge(positional[0]);
        Log.Info(HeftScan.Table(report, top).TrimEnd());
        Log.Info($"({watch.Elapsed.TotalSeconds:0.0} s)");
        if (sheet != null)
        {
            var sides = new List<(string Label, ThroughScan.Scene Scene, HeftReport Report, float Scale)> { (Path.GetFileNameWithoutExtension(positional[0]), scene, report, mine.Scale) };
            if (against != null)
            {
                var (s2, r2, t2) = Judge(against);
                sides.Insert(0, (Path.GetFileNameWithoutExtension(against) + " (against)", s2, r2, t2.Scale));
            }
            HeftSheet.Of(sides, sheetClips?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).Save(sheet);
            Log.Info($"wrote {sheet}");
        }
        var result = HeftScan.Json(report);
        result["mesh"] = mine.Path;
        result["named"] = mine.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }

    private static int RigThroughCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        const string usage = "rig through <rigged.mesh> [--clips a,b] [--top 12] [--json file] [--sheet png [--marked 1]] [--bare 1 | --kit <kit.mesh>] [--cloth <palette row,...>] [--scale s]   (skin through cloth, cloth sunk or through cloth, the body through itself, what he holds through him, the floor or out of his hand, pieces hanging off him: every clip frame, as places ranked by what a player sees; a body is judged in the kit that wears it; exit 2 on a fail)";
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var top = (int)Num(opts, "top", 12);
        var json = Take(opts, "json");
        var sheet = Take(opts, "sheet");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        var marked = Num(opts, "marked", 0) != 0;
        var cloth = Take(opts, "cloth");
        NoMore(opts);
        var target = ScoreTarget.Of(positional[0], bare, kit);
        if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var scene = ThroughScan.Scene.Load(target.Path);
        if (cloth != null) scene.Cloth = cloth.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var report = ThroughScan.Run(scene, only, target.Scale);
        Log.Info(ThroughScan.Table(scene.Rig, report, top).TrimEnd());
        if (sheet != null)
        {
            ScoreSheet.Of(scene.Rig, report.Patches.Where(p => p.Score > 0 && p.Spot != null).Take(top).Select(p => p.Spot!).ToList(),
                $"{Path.GetFileNameWithoutExtension(target.Path)}: what goes through what, the first {top} by what is seen", size: 400, plain: !marked).Save(sheet);
            Log.Info($"wrote {sheet}");
        }
        var result = ThroughScan.Json(report);
        result["mesh"] = target.Path;
        result["named"] = target.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return report.Fails > 0 ? 2 : 0;
    }
}
