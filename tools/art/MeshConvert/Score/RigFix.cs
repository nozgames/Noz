//
//  `rig fix`: a ranked patch of `rig faces` or `rig through` turned into the in-place command that
//  fixes it, run through `gate` (scored before and after, put back when a row got worse). What
//  can't be fixed safely by a command gets a plan with no command: what to do by hand, and where.
//
//    faces, a body patch (caved, stretched, collapsed, folded, inverted, sliver): the weights round
//        it smoothed (`weights <body> smooth 2 --where "sphere ..."`): a face pulled out of shape
//        by a weight that jumps between neighbours.
//    faces, an item's patch: the item takes the skin's weights there (`weights <item> skin`).
//    through, the cloth's weights (the cloth parts from the skin it sits on): the item takes the
//        skin's weights round the place (`weights <item> skin --where "sphere ..."`).
//    through, the cloth's shape (layers too close, a piece off the body at rest): the item's faces
//        round the place pushed out from the bone under them by the depth and a margin
//        (`move <item> --where "sphere ..." --move "x y z"`).
//    through, the cover (body faces the kit leaves out show where the cloth lifts), the clip (the
//        pose brings a part into another), a grip, a prop: by hand.
//

using System.Globalization;
using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class FixPlan
{
    public string Patch = "";               // the row it fixes, as its table says it
    public string? Target;                  // the file the command changes
    public List<string> Command = [];       // the in-place command line (empty: by hand)
    public string Why = "";                 // what it does, or what to do by hand
    public string Kind = "", Part = "";     // the patch, to find it again after the change
    public Vector3 Rest;
    public float Radius;

    // The patch found again in a score: the highest of its part and kind near where it was at rest
    // (0: gone).
    public float Again(IEnumerable<(string Kind, string Part, Fault? Spot, float Score)> patches) =>
        patches.Where(p => p.Kind == Kind && p.Part == Part && p.Spot != null && (p.Spot.Rest - Rest).Length() <= Radius).Select(p => p.Score).DefaultIfEmpty(0).Max();
}

public static class RigFix
{
    public const float Margin = 0.004f;     // of the height: how far past the skin a pushed patch goes

    private static string N(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Sphere(Vector3 at, float r) => $"sphere {N(at.X)} {N(at.Y)} {N(at.Z)} {N(r)}";

    // The surface a kit's file vertex belongs to: the body's file or an item's.
    private static string? FileOf(ThroughScan.Scene scene, int vertex)
    {
        if (vertex < scene.BodyVertices) return scene.Body.Path;
        for (var k = 0; k < scene.Items.Count; k++)
            if (vertex >= scene.Items[k].Start && vertex < scene.Items[k].Start + scene.Items[k].Count) return k < scene.ItemPaths.Count ? scene.ItemPaths[k] : null;
        return null;
    }

    private static string? ItemPath(ThroughScan.Scene scene, string name)
    {
        var k = scene.Items.FindIndex(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        return k >= 0 && k < scene.ItemPaths.Count ? scene.ItemPaths[k] : null;
    }

    public static FixPlan Faces(ThroughScan.Scene scene, FaceReport report, int rank)
    {
        var shown = report.Patches.Where(p => p.Level != "pass").ToList();
        if (rank < 1 || rank > shown.Count) throw new ArgumentException($"faces {rank}: there are {shown.Count} patches that warn or fail");
        var p = shown[rank - 1];
        var plan = new FixPlan { Patch = $"{p.Level.ToUpperInvariant()} {p.Kind} {p.Part} {p.Where}, score {p.Score:0}" };
        if (p.Spot is not { } spot || p.Vertices.Length == 0) { plan.Why = "no place to fix"; return plan; }
        var file = FileOf(scene, p.Vertices[0]);
        // Its own vertices at rest: the sphere round them, a little wider.
        var rest = p.Vertices.Where(v => v < scene.Rig.File.Vertices.Count).Select(v => scene.Rig.File.Vertices[v]).ToList();
        var centre = rest.Count > 0 ? rest.Aggregate(Vector3.Zero, (a, b) => a + b) / rest.Count : spot.Rest;
        var r = MathF.Max(rest.Count > 0 ? rest.Max(v => (v - centre).Length()) * 1.25f : spot.Radius, 0.02f * scene.Body.Mesh.H);
        spot = new Fault { Rest = centre, Radius = r };
        (plan.Kind, plan.Part, plan.Rest, plan.Radius) = (p.Kind, p.Part, centre, r);
        if (file == null) { plan.Why = "its faces are in no file this kit names"; return plan; }
        plan.Target = file;
        if (string.Equals(file, scene.Body.Path, StringComparison.OrdinalIgnoreCase))
        {
            plan.Command = ["weights", file, "smooth", "2", "--where", Sphere(spot.Rest, r)];
            plan.Why = $"the body's weights within {r * 100:0} cm of it smoothed (2 passes): a face pulled out of shape by a weight that jumps between neighbours";
        }
        else
        {
            plan.Command = ["weights", file, "skin", "--where", Sphere(spot.Rest, r)];
            plan.Why = $"{Path.GetFileNameWithoutExtension(file)} takes the skin's weights within {r * 100:0} cm of it";
        }
        return plan;
    }

    public static FixPlan Through(ThroughScan.Scene scene, ThroughReport report, int rank)
    {
        var shown = report.Patches.Where(p => p.Level != "pass").ToList();
        if (rank < 1 || rank > shown.Count) throw new ArgumentException($"through {rank}: there are {shown.Count} patches that warn or fail");
        var p = shown[rank - 1];
        var plan = new FixPlan { Patch = $"{p.Level.ToUpperInvariant()} {p.Kind} {p.Part}{(p.Other.Length > 0 ? " / " + p.Other : "")} {p.Where}, score {p.Score:0}, the {p.Whose}" };
        if (p.Spot is not { } spot) { plan.Why = "no place to fix"; return plan; }
        var h = scene.Body.Mesh.H;
        var r = MathF.Max(spot.Radius, 0.03f * h);
        (plan.Kind, plan.Part, plan.Rest, plan.Radius) = (p.Kind, p.Part, spot.Rest, r);
        // The item in it: the one a body face went through, or the one whose face went in.
        var item = p.Kind == "skin_through" || p.Kind == "hole" ? ItemPath(scene, p.Other) : ItemPath(scene, p.Part) ?? ItemPath(scene, p.Other);
        switch (p.Whose)
        {
            case "cloth's weights" when item != null:
                plan.Target = item;
                plan.Command = ["weights", item, "skin", "--where", Sphere(spot.Rest, r)];
                plan.Why = $"{Path.GetFileNameWithoutExtension(item)} takes the skin's weights within {r * 100:0} cm of it, so it moves with the skin it sits on";
                break;
            case "cloth's shape" when item != null:
            {
                var outward = Outward(scene.Body, spot.Rest);
                var by = outward * (p.Depth + Margin * h);
                plan.Target = item;
                plan.Command = ["move", item, "--where", Sphere(spot.Rest, r), "--move", $"{N(by.X)} {N(by.Y)} {N(by.Z)}"];
                plan.Why = $"{Path.GetFileNameWithoutExtension(item)}'s faces within {r * 100:0} cm pushed out {(p.Depth + Margin * h) * 1000:0} mm from the bone under them";
                break;
            }
            case "cover":
                plan.Why = $"the kit leaves out body faces under {p.Other} that show when it lifts: give {p.Other} the skin's weights there (rig fix through {rank} cannot tell which faces), or narrow the kit's cover; by hand";
                break;
            case "clip" when p.Kind == "prop_floor":
                plan.Why = $"the clip puts {p.Part} under the floor at {p.Where}: lift it there by hand (the pose, or where the prop lies)";
                break;
            case "clip":
                plan.Why = $"the clip brings {p.Part} into {p.Other} at {p.Where}: turn the limb out of it there (by hand in the mesh editor), or try art.exe clip <mesh>:{p.Where.Split(':')[0]} do=\"untwist ...\" if a roll carries it";
                break;
            default:
                plan.Why = $"a {p.Kind} ({p.Whose}): by hand; look at it with `{RigDoctor.ShotCommand(scene.Rig, spot)}`";
                break;
        }
        return plan;
    }

    // Away from the nearest bone's line at rest.
    private static Vector3 Outward(Rigged body, Vector3 at)
    {
        var best = float.MaxValue;
        var from = at;
        for (var b = 0; b < body.Bones.Count; b++)
        {
            var a = body.Head[b];
            var d = body.Tail[b] - a;
            var t = d.LengthSquared() > 1e-10f ? Math.Clamp(Vector3.Dot(at - a, d) / d.LengthSquared(), 0, 1) : 0;
            var c = a + d * t;
            var dist = (at - c).LengthSquared();
            if (dist < best) { best = dist; from = c; }
        }
        var o = at - from;
        return o.LengthSquared() > 1e-10f ? Vector3.Normalize(o) : Vector3.UnitZ;
    }
}
