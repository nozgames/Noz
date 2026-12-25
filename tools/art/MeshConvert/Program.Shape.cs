//
//  What a character looks like by a rule of its own: rig arms (Score/ArmShapeScan.cs), does an arm
//  read as bone and muscle or as a hose; rig outline (Score/OutlineScan.cs), is he known, and his
//  wind-up seen, by his outline at a distance.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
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

    private static int RigOutlineCommand(string[] args)
    {
        const string usage = "rig outline <kit.mesh> [--against a.mesh,b.mesh] [--clips a,b] [--json file]   (his shape in black at 10 and 20 m: against the other kits on his body, each in its own idle, and every wind-up's extreme pose against his idle from the front; a thing he carries to be known by, clear above his shoulders, and his back upright; exit 2 on a fail)";
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(usage);
        var against = Take(opts, "against");
        var only = Take(opts, "clips");
        var json = Take(opts, "json");
        NoMore(opts);
        var target = ScoreTarget.Of(positional[0]);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var report = OutlineScan.Run(target.Path, against?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(), only);
        Log.Info(OutlineScan.Table(report).TrimEnd());
        return Report(OutlineScan.Json(report), target, json, report.Fails);
    }

    private static int Report(JsonObject result, ScoreTarget target, string? json, int fails)
    {
        result["mesh"] = target.Path;
        result["named"] = target.Named;
        if (json != null) File.WriteAllText(json, result.ToJsonString(Indented));
        Log.Info($"RESULT {result.ToJsonString()}");
        return fails > 0 ? 2 : 0;
    }
}
