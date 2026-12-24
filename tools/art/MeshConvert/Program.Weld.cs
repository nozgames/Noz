// `weld`: twin vertices joined in place (Weld.cs).
using System.Globalization;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert;

public static partial class Program
{
    private const string WeldUsage =
        "MeshConvert weld <mesh|folder> [...] [--check] [--distance <mm>] [--part <name>] [--json <file>]   the vertices on one spot joined in place, along seams\n" +
        "          only: where two open edges lie on each other. Not joined, each listed with its place: weights that differ, other parts, an edge with a third\n" +
        "          face, faces doubled or turned over, surfaces that only touch. --distance: near ones too (0, the default: exactly on each other).\n" +
        "          --check: write nothing, exit 2 when a file has vertices that could be joined";
    private const int WeldListed = 12;

    private static int WeldCommand(string[] args)
    {
        var check = args.Contains("--check");
        var (positional, opts) = Parse([.. args.Where(a => a != "--check")]);
        var distance = Num(opts, "distance", 0);
        var part = Take(opts, "part");
        var json = Take(opts, "json");
        NoMore(opts);
        if (positional.Count == 0 || !(distance >= 0) || !double.IsFinite(distance)) throw new ArgumentException(WeldUsage);
        var files = MeshesOf(positional);
        var single = files.Count == 1;

        // Every file planned before one is written, so a bad or refused one leaves them all as they were.
        var plans = new List<(WeldFile File, MeshWeldPlan Plan)>();
        foreach (var path in files)
        {
            var file = WeldFile.Read(path);
            if (file.Faces.Count == 0)
            {
                if (single) throw new ArgumentException($"{Path.GetFileName(path)} has no faces of its own (a kit, or a variant of another mesh): weld its body and items");
                continue;
            }
            if (part != null && !file.Parts.Contains(part))
            {
                if (single) throw new ArgumentException($"{Path.GetFileName(path)} has no part {part} (it has: {string.Join(", ", file.Parts.Distinct().Select(p => p.Length > 0 ? p : "(no part)"))})");
                continue;
            }
            plans.Add((file, file.Plan((float)(distance / 1000), part)));
        }
        if (!check)
            foreach (var (file, plan) in plans)
                if (plan.Joined > 0 && GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(file.Path)))
                    throw new RefusedException($"weld refused, nothing written: {Path.GetFileName(file.Path)} is built from its recipe, and the next build would take the join for a hand edit. Weld its source and build it again, or accept it first");

        var reports = new JsonArray();
        int joinable = 0, joined = 0;
        foreach (var (file, plan) in plans)
        {
            var name = Path.GetFileName(file.Path);
            if (plan.Joined > 0) joinable++;
            joined += plan.Joined;
            if (plan.Joined > 0 || single)
                Log.Info($"{name}: {file.Positions.Count} vertices, {plan.Joined} " + (check ? "could be joined" : "joined") + $" with their twin; open edges {plan.OpenBefore} -> {plan.OpenAfter}, edges with more than two faces {plan.CrowdedBefore} -> {plan.CrowdedAfter}" +
                         (plan.Creases.Count > 0 ? $"; {plan.Creases.Count} joined edges sharper than {MeshWeld.CreaseAngle:0} degrees marked sharp (they were hard while they were open)" : "") +
                         (plan.Moved > 0 ? string.Create(CultureInfo.InvariantCulture, $"; the furthest moved {plan.Moved * 1000:0.###} mm") : "") +
                         (plan.Vanished.Count > 0 ? $"; {plan.Vanished.Count} sliver faces gone" : ""));
            if (plan.Refused.Count > 0)
            {
                Log.Info($"{name}: {plan.Refused.Count} places left as they are: " + string.Join(", ", plan.Refused.GroupBy(r => r.Reason).OrderBy(g => g.Key).Select(g => $"{g.Count()} {MeshWeld.Describe(g.Key)}")));
                foreach (var refusal in plan.Refused.Take(single ? WeldListed : 1)) Log.Info("  " + file.Describe(refusal));
                if (single && plan.Refused.Count > WeldListed) Log.Info($"  ... and {plan.Refused.Count - WeldListed} more (--json lists them all)");
            }
            var write = !check && plan.Joined > 0;
            reports.Add(file.Json(plan, write));
            if (!write) continue;
            if (InPlace.GitNote(file.Path) is { } note) Log.Info(note);
            File.WriteAllText(file.Path, file.Write(plan));
            if (File.Exists(AutoRigger.RecipePathFor(file.Path)))
                Log.Info($"note: {name} has its rig recipe: a re-rig makes it again from its static mesh and does not keep this weld (weld that one too)");
        }
        var report = new JsonObject { ["check"] = check, ["distanceMm"] = distance, ["files"] = plans.Count, ["withTwins"] = joinable, ["joined"] = joined, ["meshes"] = reports };
        if (json != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(json))!);
            File.WriteAllText(json, report.ToJsonString(new() { WriteIndented = true }));
        }
        report.Remove("meshes");
        Log.Info("RESULT " + report.ToJsonString());
        return check && joinable > 0 ? 2 : 0;
    }
}
