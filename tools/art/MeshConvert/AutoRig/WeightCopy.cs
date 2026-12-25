//
//  Weights copied from a rigged reference character (`rig weight <mesh> copy`, the recipe's
//  `copy` lines): the body takes its weights from a character that already deforms on the same
//  skeleton, in place of the solver's, wherever the reference has a counterpart.
//
//  The two bodies differ in build (long arms and a narrow chest against a broad one), so
//  nothing is matched in world space. The reference is first put onto the target's skeleton:
//
//    bones     meet by canonical name (ClipNames: mixamorig:LeftArm, upperarm_l). A hand whose
//              fingers differ from the reference's (four against five) keeps all its finger bones
//              for the solver; a reference bone the target lacks (a ring finger, a prop bone) has
//              no counterpart; a leaf's weight goes to the bone above it.
//    a bone's  a point is read relative to its bone: how far along it (its joint 0, the next
//    map       joint 1), and across it on the bone's own two axes (one in the frontal plane, one
//              toward the front, by the same rule on both skeletons, so an arm that hangs lower
//              is posed alike), from the centre of the limb's section and as a share of its
//              half-width. Sections are cut from each mesh along the limbs and the spine; the
//              upper chest's width is the shoulder joints'; a bone without a section of its own
//              (collar, head, hand, foot) scales with its length.
//    warp      each reference vertex goes where the maps of the bones it is weighted to send
//              it, mixed by those weights: the reference skinned onto the target's skeleton,
//              each bone scaled to the target's limb.
//    lookup    a target vertex takes the weights at the nearest point of the warped reference
//              whose surface faces as its own does (the inside of an arm never answers for the
//              flank). `side`: both = the mean of the lookup and of the mirrored point's lookup
//              with left and right swapped (the reference's two sides averaged), left / right =
//              that side of the reference for both.
//    whose     of two points as near, the one weighted to the bones the solver gives the vertex
//    point     answers (a shoulder under a low chin is not the head: a point on other bones counts as
//              3 % of the height farther), and a point that shares no bone with the vertex is not
//              copied. The solver says which part of the body a vertex is, the reference how it bends.
//    no        how much of a vertex the copy may take (its share): less the farther the nearest
//    counter-  point is (none beyond 6 % of the height: an ear, a tail), and less by the weight
//    part      the reference has there on bones without a counterpart. The rest stays the solver's,
//              and so do the target's own bones the reference lacks.
//
//  In the solve the copy comes after the bone heat and the per-bone settings and before the extra
//  chains, regions, mirror and edits, which apply as they do to the solver's weights.
//  `only` narrows it to the listed bones: where they weigh (by their share of the vertex in either
//  set) the copy says how much of the vertex they get, and the other bones share the rest as the
//  solver had them. A selection narrows it to its vertices (feathered), `blend` scales it.
//

using System.Numerics;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class CopyRule
{
    public string From = "";
    public List<string> Only = [];          // bones (Name* for a prefix); none: every bone
    public float Blend = 1;
    public string Side = "both";            // both | left | right: which side of the reference
    public int Smooth = 1;                  // passes over the copied weights before they are mixed in
    public int Feather = 2;                 // passes that soften a selection's edge
    public List<Select> Where = [];

    // copy from="assets/character/guard.mesh" only="LeftShoulder LeftArm" blend=1 side=both smooth=1 feather=2 { sphere ... }
    public static CopyRule Read(NoZ.KdlNode node, List<Select> where)
    {
        var rule = new CopyRule
        {
            From = node.PropString("from", ""), Only = Recipe.Words(node.PropString("only", "")), Blend = node.PropFloat("blend", 1), Side = node.PropString("side", "both"),
            Smooth = node.PropInt("smooth", 1), Feather = node.PropInt("feather", 2), Where = where,
        };
        if (rule.From.Length == 0) throw node.Error("copy: from=<a rigged reference .mesh>");
        if (rule.Side is not ("both" or "left" or "right")) throw node.Error($"copy side={rule.Side}: both | left | right");
        return rule;
    }

    public string Write(string shapes) =>
        $"    copy from={MeshConvert.Rig.RigMath.KdlString(From.Replace('\\', '/'))}{(Only.Count > 0 ? $" only=\"{string.Join(' ', Only)}\"" : "")} blend={MeshConvert.Rig.RigMath.Num(Blend, 3)} side={Side} smooth={Smooth} feather={Feather}{shapes}\n";

    public string Describe() =>
        $"from {From}{(Only.Count > 0 ? " only " + string.Join(' ', Only) : "")} blend {Blend} side {Side} smooth {Smooth}" +
        (Where.Count > 0 ? $" where {string.Join("; ", Where.Select(s => s.Kind + (s.Name.Length > 0 ? " " + s.Name : "") + string.Concat(s.N.Select(n => " " + n))))} (feather {Feather})" : "");
}

public sealed class CopyBones
{
    public string[] Short = [];
    public Vector3[] Head = [], Tail = [];
    public int[] Parent = [];
    public bool[] Deform = [];
    public int Count => Short.Length;

    public static CopyBones Of(Rigged rig) => new()
    {
        Short = rig.Short, Head = rig.Head, Tail = rig.Tail,
        Parent = rig.Bones.Select(b => b.ParentIndex).ToArray(), Deform = rig.Bones.Select(b => b.Deform).ToArray(),
    };

    public static CopyBones Of(List<SkeletonBone> bones) => new()
    {
        Short = bones.Select(b => b.Short).ToArray(), Head = bones.Select(b => b.Head).ToArray(), Tail = bones.Select(b => b.Tail).ToArray(),
        Parent = bones.Select(b => b.Parent).ToArray(), Deform = bones.Select(b => b.Deform).ToArray(),
    };
}

// One bone of the reference laid onto its counterpart.
public sealed class BoneFit
{
    public int Ref, Target;
    public string Name = "";
    public Vector3 HeadR, AlongR, AcrossR, FrontR;
    public Vector3 HeadT, AlongT, AcrossT, FrontT;
    public float LengthR = 1, LengthT = 1;
    public Vector2 CentreR, CentreT;        // the limb's section centre off the bone (across, front)
    public Vector2 HalfR, HalfT;            // the section's half-widths (0: not measured)
    public Vector2 Scale = Vector2.One;     // target over reference, across the bone
    public float Before, After;             // metres per reference metre before the joint and past the next one
    public string By = "length";

    public Vector3 Map(Vector3 p)
    {
        var q = p - HeadR;
        var along = Vector3.Dot(q, AlongR);
        var t = along < 0 ? along * Before : along > LengthR ? LengthT + (along - LengthR) * After : along / LengthR * LengthT;
        var a = CentreT.X + (Vector3.Dot(q, AcrossR) - CentreR.X) * Scale.X;
        var f = CentreT.Y + (Vector3.Dot(q, FrontR) - CentreR.Y) * Scale.Y;
        return HeadT + AlongT * t + AcrossT * a + FrontT * f;
    }
}

public sealed class CopyField
{
    public float[][] W = [];                // [vertex][target bone]: the copied weights, 1 in sum (all 0: nothing found)
    public float[] Share = [];              // how much of the vertex the copy may take, 0..1
    public float[] Residual = [];           // metres to the point the weights were read at (NaN: none)
    public bool[] Mapped = [];              // target bones the reference has a counterpart for
    public int[] RefToTarget = [];          // reference bone -> the target bone its weight goes to (-1: none)
    public List<BoneFit> Fits = [];
    public Vector3[] Warped = [];           // the reference's vertices on the target's skeleton
    public List<string> Unmet = [];         // target bones that move vertices and have no counterpart
    public List<string> Lost = [];          // reference bones with weights and no counterpart
    public string Fingers = "";
    public float Reach;
}

public static class WeightCopy
{
    public const float FullWithin = 0.025f;     // of the height: the copy takes the whole vertex
    public const float NoneBeyond = 0.06f;      // of the height: the reference has no counterpart
    public const float Foreign = 0.03f;         // of the height: how much farther a point on other bones than the vertex's own counts
    public const float Shared = 0.15f;          // a copied point sharing this much of the vertex's own bones is trusted whole
    private const float Facing = 0.25f;

    private static readonly string[] Sides = ["left", "right"];

    // The joint a bone points at, by canonical name (null: its own tail).
    public static string? Aim(string canonical)
    {
        switch (canonical)
        {
            case "hips": return "spine";
            case "spine": return "spine1";
            case "spine1": return "spine2";
            case "spine2": return "neck";
            case "neck": return "head";
            case "head": return "headtopend";
        }
        foreach (var side in Sides)
        {
            if (!canonical.StartsWith(side, StringComparison.Ordinal)) continue;
            var rest = canonical[side.Length..];
            var next = rest switch
            {
                "shoulder" => "arm", "arm" => "forearm", "forearm" => "hand", "hand" => "handmiddle1",
                "upleg" => "leg", "leg" => "foot", "foot" => "toebase", "toebase" => "toeend", _ => null,
            };
            if (next != null) return side + next;
            if (IsFinger(canonical) && char.IsDigit(rest[^1])) return side + rest[..^1] + (char)(rest[^1] + 1);
        }
        return null;
    }

    public static bool IsFinger(string canonical) =>
        Sides.Any(s => canonical.StartsWith(s + "hand", StringComparison.Ordinal) && canonical.Length > s.Length + 4);

    public static bool IsHand(string canonical) => IsFinger(canonical) || Sides.Any(s => canonical == s + "hand");

    private static string Limb(string canonical)
    {
        foreach (var side in Sides)
            if (canonical.StartsWith(side, StringComparison.Ordinal)) return canonical[side.Length..];
        return canonical;
    }

    private static float Median(List<float> values)
    {
        values.Sort();
        return values[(values.Count - 1) / 2];
    }

    // A limb's sections across a bone: their centre off the bone and half-widths on the bone's
    // two axes (medians over the cuts). widest: a cut wider than this is the limb joined to
    // something else, and is left out; clip: the across axis is cut off at this (the arms beside
    // a chest).
    private static bool Measure(RigMesh mesh, Vector3 head, Vector3 along, float length, Vector3 across, Vector3 front, float[] at, float widest, float clip, bool narrowest, bool round,
        out Vector2 centre, out Vector2 half)
    {
        List<float> cu = [], cv = [], hu = [], hv = [];
        foreach (var t in at)
        {
            var point = head + along * (t * length);
            var section = RigProbe.Section(mesh, point, along);
            if (section.Contour == null || !section.Contains) continue;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var (a, b) in section.Contour.Segments)
                foreach (var p in new[] { a, b })
                {
                    var u = Math.Clamp(Vector3.Dot(p - point, across), -clip, clip);
                    var v = Vector3.Dot(p - point, front);
                    u0 = MathF.Min(u0, u); u1 = MathF.Max(u1, u);
                    v0 = MathF.Min(v0, v); v1 = MathF.Max(v1, v);
                }
            float eu = (u1 - u0) * 0.5f, ev = (v1 - v0) * 0.5f;
            if (eu < 1e-5f || ev < 1e-5f || eu > widest || ev > widest) continue;
            // A limb is near round: a cut half again as wide as deep has run into its neighbour.
            if (round) { eu = MathF.Min(eu, 1.5f * ev); ev = MathF.Min(ev, 1.5f * eu); }
            cu.Add((u0 + u1) * 0.5f); cv.Add((v0 + v1) * 0.5f); hu.Add(eu); hv.Add(ev);
        }
        centre = default;
        half = default;
        if (cu.Count == 0) return false;
        if (narrowest)
        {
            // A neck is the thinnest cut between the chest and the skull, whatever the bone runs into.
            var k = 0;
            for (var i = 1; i < hu.Count; i++)
                if (hu[i] * hv[i] < hu[k] * hv[k]) k = i;
            centre = new Vector2(cu[k], cv[k]);
            half = new Vector2(hu[k], hv[k]);
            return true;
        }
        centre = new Vector2(Median(cu), Median(cv));
        half = new Vector2(Median(hu), Median(hv));
        return true;
    }

    // Which bones meet, and each met bone's map. sections: a limb is as thick here as this mesh is; without them
    // (a mesh that is half made says nothing of that) the reference keeps its own thickness, in the measure of the trunks.
    public static CopyField Fit(Rigged reference, RigMesh mesh, CopyBones bones, bool sections = true)
    {
        var field = new CopyField { Reach = NoneBeyond * mesh.H };
        var refNames = reference.Short.Select(ClipNames.Canonical).ToArray();
        var names = bones.Short.Select(ClipNames.Canonical).ToArray();
        int Ref(string canonical) => Array.IndexOf(refNames, canonical);
        int Target(string canonical) => Array.IndexOf(names, canonical);

        // A hand with other fingers than the reference's keeps its finger bones for the solver.
        var apart = new HashSet<string>(StringComparer.Ordinal);
        var notes = new List<string>();
        foreach (var side in Sides)
        {
            static string Chain(string canonical) => canonical.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
            var has = names.Where(n => n.StartsWith(side, StringComparison.Ordinal) && IsFinger(n)).Select(Chain).Distinct().Order().ToList();
            var refHas = refNames.Where(n => n.StartsWith(side, StringComparison.Ordinal) && IsFinger(n)).Select(Chain).Distinct().Order().ToList();
            if (has.SequenceEqual(refHas)) continue;
            foreach (var n in names.Concat(refNames))
                if (n.StartsWith(side, StringComparison.Ordinal) && IsFinger(n)) apart.Add(n);
            notes.Add($"{side} hand: {has.Count} fingers against the reference's {refHas.Count}, its finger bones stay the solver's");
        }
        field.Fingers = string.Join("; ", notes);

        var count = bones.Count;
        field.Mapped = new bool[count];
        field.RefToTarget = new int[refNames.Length];
        var met = new int[refNames.Length];
        for (var r = 0; r < refNames.Length; r++)
        {
            met[r] = apart.Contains(refNames[r]) ? -1 : Target(refNames[r]);
            var to = met[r];
            // A leaf moves no vertex: what the reference weighs to it is its parent's.
            while (to >= 0 && !bones.Deform[to]) to = bones.Parent[to];
            field.RefToTarget[r] = to;
            if (to >= 0) field.Mapped[to] = true;
        }
        var weighs = new bool[refNames.Length];
        foreach (var list in reference.W)
            foreach (var (bone, w) in list)
                if (w > 0.05f) weighs[bone] = true;
        for (var r = 0; r < refNames.Length; r++)
            if (weighs[r] && field.RefToTarget[r] < 0) field.Lost.Add(reference.Short[r]);
        for (var b = 0; b < count; b++)
            if (bones.Deform[b] && !field.Mapped[b]) field.Unmet.Add(bones.Short[b]);

        // ---- the maps ----
        float RefShoulders() => Ref("leftarm") is var l and >= 0 && Ref("rightarm") is var r and >= 0 ? MathF.Abs(reference.Head[l].X - reference.Head[r].X) * 0.5f : 0;
        float Shoulders() => Target("leftarm") is var l and >= 0 && Target("rightarm") is var r and >= 0 ? MathF.Abs(bones.Head[l].X - bones.Head[r].X) * 0.5f : 0;
        float RefTorso() => Ref("hips") is var h and >= 0 && Ref("neck") is var n and >= 0 ? (reference.Head[n] - reference.Head[h]).Length() : 0;
        float Torso() => Target("hips") is var h and >= 0 && Target("neck") is var n and >= 0 ? (bones.Head[n] - bones.Head[h]).Length() : 0;
        var torso = RefTorso() > 1e-5f && Torso() > 1e-5f ? Torso() / RefTorso() : mesh.H / reference.Mesh.H;
        var fits = new BoneFit?[refNames.Length];
        for (var r = 0; r < refNames.Length; r++)
        {
            var t = met[r];
            if (t < 0) continue;
            var name = refNames[r];
            Vector3 endR = reference.Tail[r], endT = bones.Tail[t];
            if (Aim(name) is { } aim && Ref(aim) is var ar and >= 0 && Target(aim) is var at and >= 0 && !apart.Contains(aim))
            {
                endR = reference.Head[ar];
                endT = bones.Head[at];
            }
            var fit = new BoneFit { Ref = r, Target = t, Name = bones.Short[t], HeadR = reference.Head[r], HeadT = bones.Head[t], LengthR = (endR - reference.Head[r]).Length(), LengthT = (endT - bones.Head[t]).Length() };
            if (fit.LengthR < 1e-5f || fit.LengthT < 1e-5f) continue;
            fit.AlongR = (endR - fit.HeadR) / fit.LengthR;
            fit.AlongT = (endT - fit.HeadT) / fit.LengthT;
            // The same world axis gives both bones their frontal-plane axis: posed alike.
            var axis = MathF.Abs(fit.AlongT.Z) < 0.75f && MathF.Abs(fit.AlongR.Z) < 0.95f ? Vector3.UnitZ : Vector3.UnitY;
            if (Vector3.Cross(axis, fit.AlongR).Length() < 1e-3f || Vector3.Cross(axis, fit.AlongT).Length() < 1e-3f) continue;
            fit.AcrossR = Vector3.Normalize(Vector3.Cross(axis, fit.AlongR));
            fit.AcrossT = Vector3.Normalize(Vector3.Cross(axis, fit.AlongT));
            fit.FrontR = Vector3.Cross(fit.AlongR, fit.AcrossR);
            fit.FrontT = Vector3.Cross(fit.AlongT, fit.AcrossT);
            var ratio = fit.LengthT / fit.LengthR;
            fit.Scale = new Vector2(ratio);
            fit.Before = fit.After = ratio;
            if (!sections) (fit.Scale, fit.Before, fit.After, fit.By) = (new Vector2(torso), torso, torso, "trunk");
            fits[r] = fit;
        }
        BoneFit? Of(string canonical) => Ref(canonical) is var r and >= 0 ? fits[r] : null;
        foreach (var fit in fits)
        {
            if (fit == null || !sections) continue;
            var limb = Limb(refNames[fit.Ref]);
            float[]? cuts = limb switch
            {
                "arm" or "forearm" or "upleg" or "leg" => [0.35f, 0.5f, 0.65f, 0.8f],
                "spine" or "spine1" => [0.2f, 0.5f, 0.8f],
                "spine2" => [0.1f, 0.3f, 0.5f],
                "hips" => [0f, 0.5f, 1f],
                "neck" => [0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f, 0.7f],
                _ => null,
            };
            if (cuts == null) continue;
            var trunk = limb is "hips" or "spine" or "spine1" or "spine2";
            float clipR = trunk && RefShoulders() > 0 ? 1.3f * RefShoulders() : float.MaxValue, clipT = trunk && Shoulders() > 0 ? 1.3f * Shoulders() : float.MaxValue;
            float wideR = trunk ? float.MaxValue : (limb == "neck" ? 1.5f : 0.75f) * fit.LengthR, wideT = trunk ? float.MaxValue : (limb == "neck" ? 1.5f : 0.75f) * fit.LengthT;
            if (!Measure(reference.Mesh, fit.HeadR, fit.AlongR, fit.LengthR, fit.AcrossR, fit.FrontR, cuts, wideR, clipR, limb == "neck", !trunk, out var centreR, out var halfR) ||
                !Measure(mesh, fit.HeadT, fit.AlongT, fit.LengthT, fit.AcrossT, fit.FrontT, cuts, wideT, clipT, limb == "neck", !trunk, out var centreT, out var halfT)) continue;
            fit.CentreR = centreR; fit.CentreT = centreT;
            fit.HalfR = halfR; fit.HalfT = halfT;
            fit.Scale = halfT / halfR;
            // Before the joint and past the next one lies what the neighbours hold: there the bone's
            // length says nothing (a collar bone three times as long), the limb's thickness does.
            fit.Before = fit.After = MathF.Sqrt(fit.Scale.X * fit.Scale.Y);
            fit.By = "sections";
            if (limb == "spine2" && RefShoulders() > 1e-5f && Shoulders() > 1e-5f)
            {
                // The chest carries the collar bones: its width is the shoulder joints'.
                fit.Scale.X = Shoulders() / RefShoulders();
                fit.CentreR.X = fit.CentreT.X = 0;
                fit.By = "sections, shoulders";
            }
            if (limb == "hips") fit.Before = torso;
        }
        foreach (var fit in fits)
        {
            if (fit == null || !sections || Limb(refNames[fit.Ref]) != "shoulder") continue;
            // A collar bone lies in the chest: up it scales as the torso does, forward as the chest's depth.
            fit.Scale = new Vector2(torso, Of("spine2") is { By: not "length" } chest ? chest.Scale.Y : torso);
            fit.Before = fit.After = torso;
            fit.By = "torso";
        }
        var above = new BoneFit?[refNames.Length];
        for (var r = 0; r < refNames.Length; r++)
        {
            var up = r;
            while (up >= 0 && fits[up] == null) up = reference.Bones[up].ParentIndex;
            above[r] = up >= 0 ? fits[up] : fits.FirstOrDefault(f => f != null);
            if (fits[r] != null) field.Fits.Add(fits[r]!);
        }
        if (field.Fits.Count == 0) throw new InvalidDataException($"{Path.GetFileName(reference.Path)} and the mesh share no bone by name");

        // ---- the reference on the target's skeleton ----
        field.Warped = new Vector3[reference.Mesh.P.Length];
        for (var v = 0; v < field.Warped.Length; v++)
        {
            var p = reference.Mesh.P[v];
            var moved = Vector3.Zero;
            var total = 0f;
            foreach (var (bone, w) in reference.W[v])
            {
                if (above[bone] is not { } fit) continue;
                moved += fit.Map(p) * w;
                total += w;
            }
            field.Warped[v] = total > 1e-6f ? moved / total : field.Fits[0].Map(p);
        }
        return field;
    }

    internal static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out Vector3 bary)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0 && d2 <= 0) { bary = new Vector3(1, 0, 0); return a; }
        var bp = p - b;
        float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0 && d4 <= d3) { bary = new Vector3(0, 1, 0); return b; }
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0 && d1 >= 0 && d3 <= 0)
        {
            var t = d1 / (d1 - d3);
            bary = new Vector3(1 - t, t, 0);
            return a + ab * t;
        }
        var cp = p - c;
        float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0 && d5 <= d6) { bary = new Vector3(0, 0, 1); return c; }
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0 && d2 >= 0 && d6 <= 0)
        {
            var t = d2 / (d2 - d6);
            bary = new Vector3(1 - t, 0, t);
            return a + ac * t;
        }
        var va = d3 * d6 - d5 * d4;
        if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
        {
            var t = (d4 - d3) / (d4 - d3 + (d5 - d6));
            bary = new Vector3(0, 1 - t, t);
            return b + (c - b) * t;
        }
        var sum = va + vb + vc;
        if (MathF.Abs(sum) < 1e-20f) { bary = new Vector3(1, 0, 0); return a; }
        float v = vb / sum, w = vc / sum;
        bary = new Vector3(1 - v - w, v, w);
        return a + ab * v + ac * w;
    }

    // The copied weights of every vertex of `mesh`, on `bones`.
    // about: what the mesh's own weights (the solver's) say of each vertex, over `bones`. It says nothing
    // of how a joint should bend, and is used only to tell which part of the reference a vertex belongs to:
    // of two points as near, the one on the vertex's own bones answers (a shoulder under a low chin is not
    // the head), and a point that shares no bone with the vertex is not copied.
    public static CopyField Transfer(Rigged reference, RigMesh mesh, CopyBones bones, float cx, string side, float[][]? about = null)
    {
        if (side is not ("both" or "left" or "right")) throw new InvalidDataException($"copy side={side}: both | left | right");
        var field = Fit(reference, mesh, bones);
        var count = bones.Count;
        var n = mesh.P.Length;
        var tris = reference.Mesh.Tris;
        var warped = field.Warped;
        var centre = new Vector3[tris.Length];
        var radius = new float[tris.Length];
        var normal = new Vector3[tris.Length];
        for (var t = 0; t < tris.Length; t++)
        {
            var (a, b, c) = tris[t];
            centre[t] = (warped[a] + warped[b] + warped[c]) / 3f;
            radius[t] = MathF.Sqrt(MathF.Max((warped[a] - centre[t]).LengthSquared(), MathF.Max((warped[b] - centre[t]).LengthSquared(), (warped[c] - centre[t]).LengthSquared())));
            var cross = Vector3.Cross(warped[b] - warped[a], warped[c] - warped[a]);
            normal[t] = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
        }
        var reach = field.Reach;
        var full = FullWithin * mesh.H;
        var foreign = Foreign * mesh.H;
        var sides = new BoneSides(bones.Short, bones.Head, bones.Parent);
        // Each reference triangle's weights on the target's bones (the mean of its corners').
        var triW = new (int Bone, float W)[tris.Length][];
        for (var t = 0; t < tris.Length; t++)
        {
            var sum = new Dictionary<int, float>();
            var (a, b, c) = tris[t];
            foreach (var corner in new[] { a, b, c })
            {
                var total = 0f;
                foreach (var (_, w) in reference.W[corner]) total += w;
                if (total <= 0) continue;
                foreach (var (bone, w) in reference.W[corner])
                    if (field.RefToTarget[bone] is var to and >= 0) sum[to] = sum.GetValueOrDefault(to) + w / total / 3f;
            }
            triW[t] = sum.Select(kv => (kv.Key, kv.Value)).ToArray();
        }

        // The weights at the nearest point of the warped reference that faces as `facing` does.
        (float Distance, float Lost, float Shares, bool Lone) Look(Vector3 p, Vector3 facing, float[] into, bool swap, float[]? own)
        {
            var best = reach + (own != null ? foreign : 0);
            var hit = -1;
            var bary = Vector3.Zero;
            float found = 0, shares = 1;
            for (var t = 0; t < tris.Length; t++)
            {
                if (Vector3.Dot(normal[t], facing) < Facing) continue;
                var away = (p - centre[t]).Length() - radius[t];
                if (away >= best) continue;
                var (a, b, c) = tris[t];
                var d = (Closest(p, warped[a], warped[b], warped[c], out var at) - p).Length();
                if (d >= best || d >= reach) continue;
                var share = 1f;
                if (own != null)
                {
                    share = 0;
                    foreach (var (bone, w) in triW[t]) share += !swap ? MathF.Min(w, own[bone]) : sides[bone] is >= 0 and var o ? MathF.Min(w, own[o]) : 0f;
                    if (d + (1 - share) * foreign >= best) continue;
                }
                best = d + (1 - share) * foreign;
                found = d;
                shares = share;
                hit = t;
                bary = at;
            }
            if (hit < 0) return (float.NaN, 1, 0, false);
            best = found;
            var (lost, lone) = (0f, 0f);
            var (ia, ib, ic) = tris[hit];
            for (var k = 0; k < 3; k++)
            {
                var share = k == 0 ? bary.X : k == 1 ? bary.Y : bary.Z;
                if (share <= 0) continue;
                var total = 0f;
                foreach (var (_, w) in reference.W[k == 0 ? ia : k == 1 ? ib : ic]) total += w;
                if (total <= 0) { lost += share; continue; }
                foreach (var (bone, w) in reference.W[k == 0 ? ia : k == 1 ? ib : ic])
                {
                    var to = field.RefToTarget[bone];
                    if (to >= 0 && sides[to] < 0) lone += share * w / total;
                    if (to >= 0 && swap) to = sides[to];
                    if (to < 0) lost += share * w / total;
                    else into[to] += share * w / total;
                }
            }
            return (best, lost, shares, lone > 0.02f);
        }

        field.W = new float[n][];
        field.Share = new float[n];
        field.Residual = new float[n];
        Parallel.For(0, n, v =>
        {
            var w = new float[count];
            var p = mesh.P[v];
            var facing = mesh.Normal[v];
            var left = p.X >= cx;
            var share = 0f;
            var residual = float.NaN;
            var found = 0;
            // False: it found a bone whose pair on the other side cannot be told, so there is no mean of the two sides.
            bool One(bool mirrored)
            {
                var into = new float[count];
                var (distance, lost, shares, lone) = mirrored
                    ? Look(new Vector3(2 * cx - p.X, p.Y, p.Z), new Vector3(-facing.X, facing.Y, facing.Z), into, true, about?[v])
                    : Look(p, facing, into, false, about?[v]);
                if (float.IsNaN(distance)) return true;
                if (lone && mirrored && found > 0) return false;
                var sum = into.Sum();
                var sure = 1 - Math.Clamp((distance - full) / MathF.Max(1e-6f, reach - full), 0f, 1f);
                var kin = Math.Clamp(shares / Shared, 0f, 1f);
                sure = sure * sure * (3 - 2 * sure) * (1 - lost) * kin * kin * (3 - 2 * kin);
                if (sum > 1e-6f)
                    for (var b = 0; b < count; b++) w[b] += into[b] / sum * sure;
                else sure = 0;
                share += sure;
                residual = float.IsNaN(residual) ? distance : MathF.Min(residual, distance);
                found++;
                return !lone;
            }
            if (side == "both") { if (One(false)) One(true); }
            else One(side == "left" != left);
            var all = w.Sum();
            if (all > 1e-6f)
                for (var b = 0; b < count; b++) w[b] /= all;
            else Array.Clear(w);
            field.W[v] = w;
            field.Share[v] = all > 1e-6f ? share / found : 0;
            field.Residual[v] = residual;
        });
        return field;
    }

    // Each copied vertex toward the mean of its copied neighbours.
    public static void Relax(RigMesh mesh, CopyField field, int passes)
    {
        var n = field.W.Length;
        for (var pass = 0; pass < passes; pass++)
        {
            var next = new float[n][];
            for (var v = 0; v < n; v++)
            {
                next[v] = field.W[v];
                if (field.Share[v] <= 0) continue;
                var around = 0;
                var sum = new float[field.W[v].Length];
                foreach (var j in mesh.Adj[v])
                {
                    if (field.Share[j] <= 0) continue;
                    for (var b = 0; b < sum.Length; b++) sum[b] += field.W[j][b];
                    around++;
                }
                if (around == 0) continue;
                for (var b = 0; b < sum.Length; b++) sum[b] = 0.5f * field.W[v][b] + 0.5f * sum[b] / around;
                next[v] = sum;
            }
            field.W = next;
        }
    }

    private static bool Matches(string pattern, string name) =>
        pattern.EndsWith('*') ? name.StartsWith(pattern[..^1], StringComparison.Ordinal) : pattern == name;

    // How much of each vertex a rule's copy takes: the field's share, the rule's blend, its
    // selection (feathered) and, with `only`, the listed bones' share of the vertex in either set.
    public static float[] Take(RigMesh mesh, WeightSet set, CopyField field, CopyRule rule, float cx)
    {
        var n = mesh.P.Length;
        var take = new float[n];
        var mask = new float[n];
        Array.Fill(mask, 1f);
        if (rule.Where.Count > 0 && rule.Where.Any(s => s.Kind != "all"))
        {
            var selected = RigWeights.Selected(mesh, set, rule.Where, cx);
            for (var v = 0; v < n; v++) mask[v] = selected[v] ? 1 : 0;
            for (var pass = 0; pass < rule.Feather; pass++)
            {
                var next = new float[n];
                for (var v = 0; v < n; v++)
                {
                    next[v] = mask[v];
                    if (mesh.Adj[v].Count == 0) continue;
                    var sum = 0f;
                    foreach (var j in mesh.Adj[v]) sum += mask[j];
                    next[v] = 0.5f * mask[v] + 0.5f * sum / mesh.Adj[v].Count;
                }
                mask = next;
            }
        }
        var only = Listed(set, rule);
        for (var v = 0; v < n; v++)
        {
            var c = Math.Clamp(rule.Blend, 0f, 1f) * field.Share[v] * mask[v];
            if (only != null && c > 0)
            {
                float own = 0, mapped = 0, copied = 0;
                for (var b = 0; b < only.Length; b++)
                {
                    if (field.Mapped[b]) mapped += set.W[v][b];
                    if (!only[b]) continue;
                    if (field.Mapped[b]) own += set.W[v][b];
                    copied += field.W[v][b];
                }
                c *= Math.Clamp(MathF.Max(copied, mapped > 1e-6f ? own / mapped : 0), 0f, 1f);
            }
            take[v] = c;
        }
        return take;
    }

    // The copied weights mixed into the set: the bones the reference has no counterpart for keep
    // what they had, the rest of each vertex goes from the set's own toward the copy by `take`.
    // only: the copy says how much of a vertex the listed bones get; the other bones share what
    // is left in the proportions they had (a reference's low chin puts no head weight on a shoulder
    // that was asked for its collar and arm alone).
    public static void Mix(WeightSet set, CopyField field, float[] take, bool[]? only = null)
    {
        for (var v = 0; v < set.W.Length; v++)
        {
            if (take[v] <= 0) continue;
            var w = set.W[v];
            var copied = field.W[v];
            float mapped = 0, listed = 0, others = 0;
            for (var b = 0; b < w.Length; b++)
            {
                if (!field.Mapped[b]) continue;
                mapped += w[b];
                if (only == null) continue;
                if (only[b]) listed += copied[b];
                else others += w[b];
            }
            // Nothing of the vertex is on a bone the reference knows: the copy has nothing to replace.
            if (mapped <= 1e-6f) continue;
            for (var b = 0; b < w.Length; b++)
            {
                if (!field.Mapped[b]) continue;
                var to = only == null || only[b] || others <= 1e-6f ? copied[b] : (1 - listed) * w[b] / others;
                w[b] = mapped * (take[v] * to + (1 - take[v]) * w[b] / mapped);
            }
        }
    }

    public static bool[]? Listed(WeightSet set, CopyRule rule)
    {
        if (rule.Only.Count == 0) return null;
        var only = set.Bones.Select(b => rule.Only.Any(p => Matches(p, b.Short))).ToArray();
        return only.Any(x => x) ? only : throw new InvalidDataException($"copy only=\"{string.Join(' ', rule.Only)}\": none of the mesh's bones");
    }

    public static string Resolve(string from, string recipeDir)
    {
        if (File.Exists(from)) return Path.GetFullPath(from);
        if (recipeDir.Length > 0 && File.Exists(Path.Combine(recipeDir, from))) return Path.GetFullPath(Path.Combine(recipeDir, from));
        if (File.Exists(Project.Current.At(from))) return Project.Current.At(from);
        throw new InvalidDataException($"copy from={from}: no such mesh (a path, or one relative to the recipe or to the project)");
    }

    public static string Summary(CopyField field, RigMesh mesh, float[] take)
    {
        var found = field.Residual.Where(r => !float.IsNaN(r)).OrderBy(r => r).ToList();
        var n = mesh.P.Length;
        string Mm(float metres) => (metres * 1000).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        static string Few(List<string> names) => names.Count <= 6 ? string.Join(" ", names) : $"{names.Count} bones ({string.Join(" ", names.Take(3))} ... {names[^1]})";
        return $"{field.Fits.Count} bones meet ({field.Fits.Count(f => f.By != "length")} by sections)" +
               $", {found.Count} of {n} vertices have a counterpart (off it: median {(found.Count > 0 ? Mm(found[found.Count / 2]) : "-")} mm, 95 % within {(found.Count > 0 ? Mm(found[(int)(found.Count * 0.95f)]) : "-")} mm)" +
               $", the copy takes {take.Sum() / Math.Max(1, n):0.00} of the mesh ({take.Count(t => t >= 0.5f)} vertices by half or more)" +
               (field.Unmet.Count > 0 ? $"; no counterpart for {Few(field.Unmet)}" : "") +
               (field.Lost.Count > 0 ? $"; the reference's {Few(field.Lost)} have none here" : "") +
               (field.Fingers.Length > 0 ? $"; {field.Fingers}" : "");
    }

    // The recipe's copy lines, in order, on the solver's weights.
    public static void Apply(RigMesh mesh, WeightSet set, Recipe recipe, float cx, Action<string> log)
    {
        foreach (var rule in recipe.Copies)
        {
            var reference = Rigged.Load(Resolve(rule.From, recipe.Dir));
            var field = Transfer(reference, mesh, CopyBones.Of(set.Bones), cx, rule.Side, set.W);
            Relax(mesh, field, rule.Smooth);
            var take = Take(mesh, set, field, rule, cx);
            Mix(set, field, take, Listed(set, rule));
            log($"copy from {Path.GetFileName(reference.Path)}: {Summary(field, mesh, take)}");
        }
    }
}
