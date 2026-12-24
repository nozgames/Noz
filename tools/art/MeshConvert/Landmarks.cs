//
//  `MeshConvert measure <body> landmarks`: named points of a biped body, as a box of its own or a
//  point for `render --close`. A body is a biped when it has Mixamo's arm, leg and head bones
//  (LeftArm, LeftForeArm, LeftHand, LeftLeg, Head and the right ones); anything else (a wolf)
//  is refused with that said.
//
//  From the bones (the rig defines them): shoulders (the upper arm's head), elbows (the forearm's),
//  wrists (the hand's), knees (the lower leg's), ear roots and tips (the first ear bone's head and
//  the last one's tail, where the body has ear bones).
//  From the surface: head top (the highest vertex the Head weighs most) and eye centres (the mean
//  of each side's glow_eye* faces, where the body paints its eyes with one).
//  The face's profile (chin, nose tip, nose root, brow, upper lip) is not given: as the extremes of
//  the head's centre line in stretches between the chin, the eyes and the top, the rules put a
//  nose root on the back of a skull and a brow on a nose.
//  A box round a face part is still `measure bands --select "bone Head; box"`.
//  Each with how it was found; one that a rule cannot place is listed as missing, with why.
//

using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert;

public static class Landmarks
{
    public sealed record Mark(string Name, Vector3 At, string How);

    public static (List<Mark> Marks, List<string> Missing) Find(MeasureMesh m)
    {
        var rig = m.Rig ?? throw new ArgumentException("landmarks: the mesh has no bones (a rigged body)");
        var need = new[] { "LeftArm", "LeftForeArm", "LeftHand", "LeftLeg", "RightArm", "RightForeArm", "RightHand", "RightLeg", "Head" };
        int Bone(string name)
        {
            for (var b = 0; b < rig.Bones.Count; b++)
                if (MeasureMesh.NameMatches(rig.Short[b], name)) return b;
            return -1;
        }
        var lacking = need.Where(n => Bone(n) < 0).ToList();
        if (lacking.Count > 0)
            throw new ArgumentException($"landmarks: not a biped (no {string.Join(", ", lacking)} bone{(lacking.Count == 1 ? "" : "s")}; the rules read Mixamo's biped bones)");
        var marks = new List<Mark>();
        var missing = new List<string>();
        var heads = m.Heads!;
        var tails = m.Tails!;
        foreach (var (name, bone) in new[] { ("shoulder", "Arm"), ("elbow", "ForeArm"), ("wrist", "Hand"), ("knee", "Leg") })
            foreach (var side in new[] { "Left", "Right" })
                marks.Add(new Mark($"{name}_{side[0..1].ToLowerInvariant()}", heads[Bone(side + bone)], $"the {side}{bone} bone's head"));
        foreach (var side in new[] { "Left", "Right" })
        {
            var ears = Enumerable.Range(0, rig.Bones.Count).Where(b => MeasureMesh.NameMatches(rig.Short[b], side + "Ear*")).OrderBy(b => rig.Short[b], StringComparer.Ordinal).ToList();
            var s = side[0..1].ToLowerInvariant();
            if (ears.Count == 0) { missing.Add($"ear_root_{s}, ear_tip_{s}: no {side}Ear bones"); continue; }
            marks.Add(new Mark($"ear_root_{s}", heads[ears[0]], $"the {rig.Short[ears[0]]} bone's head"));
            marks.Add(new Mark($"ear_tip_{s}", tails[ears[^1]], $"the {rig.Short[ears[^1]]} bone's tail"));
        }

        var p = m.P;
        var head = Bone("Head");
        var headTop = Bone("HeadTop_End");
        var onHead = Enumerable.Range(0, p.Length).Where(v => rig.Dominant(v) is var b && (b == head || b == headTop)).ToList();
        if (onHead.Count == 0) { missing.Add("head_top and the face: no vertex weighted most to Head"); return (marks, missing); }
        var top = onHead.MaxBy(v => p[v].Y);
        marks.Add(new Mark("head_top", p[top], "the highest vertex the Head weighs most"));

        // Eyes: glow_eye* faces, a side each.
        var eyeFaces = Enumerable.Range(0, m.File.Faces.Count).Where(f => f < m.File.FaceGradients.Count && m.File.FaceGradients[f].StartsWith("glow_eye", StringComparison.Ordinal)).ToList();
        var cx = rig.Cx;
        float? eyeY = null;
        if (eyeFaces.Count == 0) missing.Add("eye_l, eye_r: no glow_eye* gradient on the body");
        else
        {
            var eyeVerts = eyeFaces.SelectMany(f => m.File.Faces[f]).Select(v => m.Mesh.Weld[v]).Distinct().ToList();
            foreach (var (s, left) in new[] { ("l", true), ("r", false) })
            {
                var mine = eyeVerts.Where(v => left ? p[v].X > cx : p[v].X < cx).ToList();
                if (mine.Count == 0) { missing.Add($"eye_{s}: no glow_eye* face on that side"); continue; }
                var c = mine.Aggregate(Vector3.Zero, (a, v) => a + p[v]) / mine.Count;
                marks.Add(new Mark($"eye_{s}", c, $"the mean of {mine.Count} glow_eye* vertices"));
            }
            var eyes = marks.Where(x => x.Name.StartsWith("eye_")).ToList();
            if (eyes.Count > 0) eyeY = eyes.Average(x => x.At.Y);
        }

        // The face's profile points (chin, nose tip, nose root, brow, upper lip) are left out: no rule
        // on the head's centre line held on a long-nosed head and a human one together.
        missing.Add("chin, nose_tip, nose_root, brow, upper_lip: not given (no rule on the head's centre line held on every body tried)");
        return (marks, missing);
    }

    public static (JsonObject Result, string Text) Run(MeasureMesh m)
    {
        var (marks, missing) = Find(m);
        var list = new JsonObject();
        foreach (var x in marks) list[x.Name] = new JsonObject { ["at"] = Measures.J(x.At), ["how"] = x.How };
        var result = new JsonObject
        {
            ["landmarks"] = list, ["missing"] = new JsonArray(missing.Select(x => (JsonNode?)x).ToArray()),
            ["use"] = "as a point: render --close \"<name>[,span] views\" with this body first, or measure's --select \"sphere x y z r\"",
        };
        var text = string.Join("\n", marks.Select(x => $"  {x.Name,-11} {Measures.J(x.At).ToJsonString()}  {x.How}"));
        if (missing.Count > 0) text += "\nmissing:\n" + string.Join("\n", missing.Select(x => "  " + x));
        return (result, $"{marks.Count} landmarks:\n" + text);
    }
}
