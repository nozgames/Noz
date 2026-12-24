//
//  rig carriage (Score/CarriageScan.cs): does the whole body do it; rig outline
//  (Score/OutlineScan.cs): is he known, and his wind-up seen, by his outline at a distance.
//

using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static int RigCarriageCommand(string[] args)
    {
        const string usage = "rig carriage <rigged.mesh> [--clips a,b] [--json file] [--bare 1 | --kit <kit.mesh>] [--scale s]   (does the whole body do it: a gait's chest and arms frozen over its legs, an arm held out for a whole loop, a walk stooped over short steps, an empty hand held open on a swinging arm, a blow or throw without weight, hip-to-hand order or follow-through, an arm raised on a run with its shoulder behind the head or its elbow straight, a standing foot off the floor; exit 2 on a fail)";
        var (positional, opts) = Parse(args);
        if (positional.Count != 1) throw new ArgumentException(usage);
        var only = Take(opts, "clips");
        var json = Take(opts, "json");
        var bare = Num(opts, "bare", 0) != 0;
        var kit = Take(opts, "kit");
        var scale = Take(opts, "scale");
        NoMore(opts);
        var target = ScoreTarget.Of(positional[0], bare, kit);
        if (scale != null) target.Scale = float.Parse(scale, System.Globalization.CultureInfo.InvariantCulture);
        if (target.Note.Length > 0) Log.Info($"judged {target.Note}");
        var rig = Rigged.Load(target.Path);
        var report = CarriageScan.Run(rig, ScoreClips.Load(rig, only), target.Scale, only != null ? ScoreClips.Load(rig) : null);
        Log.Info(CarriageScan.Table(report).TrimEnd());
        return Report(CarriageScan.Json(report), target, json, report.Fails);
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
        var target = ScoreTarget.Of(positional[0], false, null);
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
