//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a body's middle is, the point its weight hangs on: in the air it goes along one arc whatever the limbs
//  do, and on the ground it is over what he stands on. Each part has a weight, in hundredths of the whole as people have
//  them, and a middle of its own, found from the surface it carries. art.cfg changes both numbers there are:
//
//      [weight]
//      head = 14                       a part (Parts), an arm or a leg for each side ...
//      sleeve_l = 5                    ... or a bone by its name, that weighs something of its own
//
//      [mass]
//      ogre* = 2.2                     how heavy a mesh moves: 1 as people do, 2 twice as heavy, 0.5 light
//

using System.Numerics;
using MeshConvert.Body;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class BodyMiddle
{
    public static readonly (string Part, float Weight)[] Parts =
        [("head", 8f), ("chest", 22f), ("belly", 12f), ("hips", 14f), ("arm", 2.7f), ("forearm", 1.6f), ("hand", 0.7f), ("thigh", 11f), ("shin", 4.5f), ("foot", 1.5f)];

    // Of each joint: the part it leads (of a joint that only goes along with one, that one's), what it weighs, all of them 1 together,
    // and where that sits, in the joint's own frame.
    public readonly string[] Part;
    public readonly float[] Weight;
    public readonly Vector3[] Own;

    public BodyMiddle(Game game, Model model, PoseBody body)
    {
        var (rig, art) = (body.Rig, game.Art);
        var count = rig.JointCount;
        (Part, Weight, Own) = (new string[count], new float[count], new Vector3[count]);
        var lead = new int[count];
        for (var j = 0; j < count; j++) lead[j] = -1;
        void Leads(string part, params int[] joints)
        {
            foreach (var j in joints)
            {
                if (j < 0) continue;
                (Part[j], lead[j]) = (part, j);
                Weight[j] = MathF.Max(art.GetFloat("weight", part, Parts.First(p => p.Part == part).Weight), 0f) / joints.Length;
            }
        }
        int[] back = body.Joints("spine"), neck = body.Joints("neck");
        Leads("hips", Math.Max(body.Hips, 0));
        if (back.Length > 1) Leads("belly", back[..^1]);
        if (back.Length > 0) Leads("chest", back[^1]);
        if (neck.Length > 0) Leads("head", neck[^1]);
        foreach (var limb in body.Limbs)
        {
            Leads(limb.Leg ? "thigh" : "arm", limb.Root);
            Leads(limb.Leg ? "shin" : "forearm", limb.Mid);
            Leads(limb.Leg ? "foot" : "hand", limb.End);
        }
        // Another skeleton than a person's: its flesh is as heavy everywhere, so each bone weighs what room its skin takes.
        var other = body.Limbs.Length == 0;
        if (other) for (var j = 0; j < count; j++) (Part[j], lead[j], Weight[j]) = (rig.BoneNames[j], j, 0f);
        // A bone with a line of its own; one no line and no part names goes along with what it hangs on.
        for (var j = 0; j < count; j++)
        {
            var name = rig.BoneNames[j];
            var own = art.GetFloat("weight", name, art.GetFloat("weight", name[(name.LastIndexOf(':') + 1)..], float.NaN));
            if (!float.IsNaN(own) && !Array.Exists(Parts, p => p.Part.Equals(name, StringComparison.OrdinalIgnoreCase))) (Part[j], lead[j], Weight[j]) = (name, j, MathF.Max(own, 0f));
            if (lead[j] >= 0) continue;
            // The neck goes with the head.
            var with = neck.Contains(j) ? neck[^1] : rig.Parents[j] >= 0 ? lead[rig.Parents[j]] : Math.Max(body.Hips, 0);
            (lead[j], Part[j]) = (with, Part[with] ?? "hips");
        }
        // A part's middle is that of the surface on it.
        var (sums, areas) = (new Vector3[count], new float[count]);
        var mesh = model.Body;
        var joints = rig.BoneNames.Select((n, j) => (n, j)).GroupBy(b => b.n).ToDictionary(g => g.Key, g => g.First().j);
        var its = Enumerable.Range(0, mesh.Vertices.Count).Select(v => (mesh.WeightsOf(v) ?? []).Where(w => joints.ContainsKey(w.Bone)).OrderByDescending(w => w.Weight).Select(w => lead[joints[w.Bone]]).DefaultIfEmpty(-1).First()).ToArray();
        foreach (var face in mesh.Groups.Where(g => g.Drawn).SelectMany(g => g.Faces))
            for (var i = 1; i + 1 < face.Vertices.Length; i++)
            {
                var (p, q, r) = (face.Vertices[0], face.Vertices[i], face.Vertices[i + 1]);
                if (its[p] < 0 || its[p] != its[q] && its[p] != its[r]) continue;
                var (a, b, c) = (mesh.Vertices[p], mesh.Vertices[q], mesh.Vertices[r]);
                var area = Vector3.Cross(b - a, c - a).Length();
                sums[its[p]] += (a + b + c) / 3f * area;
                areas[its[p]] += area;
            }
        if (other)
        {
            var room = new float[count];
            foreach (var face in mesh.Groups.Where(g => g.Drawn).SelectMany(g => g.Faces))
                for (var i = 1; i + 1 < face.Vertices.Length; i++)
                    if (its[face.Vertices[0]] is >= 0 and var j && areas[j] > 0f && sums[j] / areas[j] is var c)
                        room[j] += Vector3.Dot(mesh.Vertices[face.Vertices[0]] - c, Vector3.Cross(mesh.Vertices[face.Vertices[i]] - c, mesh.Vertices[face.Vertices[i + 1]] - c));
            // What the game has said of some is hundredths, the others share the rest.
            var (rest, whole) = (MathF.Max(100f - Weight.Sum(), 0f), MathF.Max(room.Where((_, j) => Weight[j] <= 0f).Sum(MathF.Abs), 1e-9f));
            for (var j = 0; j < count; j++) if (Weight[j] <= 0f) Weight[j] = rest * MathF.Abs(room[j]) / whole;
        }
        var all = MathF.Max(Weight.Sum(), 1e-6f);
        for (var j = 0; j < count; j++) Weight[j] /= all;
        for (var j = 0; j < count; j++)
        {
            if (Weight[j] <= 0f) continue;
            var next = Array.FindIndex(rig.Parents, p => p == j);
            var middle = areas[j] > 0f ? sums[j] / areas[j] : next < 0 ? rig.RestModel[j].Translation : Vector3.Lerp(rig.RestModel[j].Translation, rig.RestModel[next].Translation, 0.45f);
            Matrix4x4.Invert(rig.RestModel[j], out var inverse);
            Own[j] = Vector3.Transform(middle, inverse);
        }
    }

    // Where a joint's weight is and where the whole body's, in a frame's joints in the file's space (PoseBody.Models).
    public Vector3 Of(JointPose[] models, int joint) => models[joint].Translation + Vector3.Transform(Own[joint] * models[joint].Scale, models[joint].Rotation);

    public Vector3 At(JointPose[] models)
    {
        var sum = Vector3.Zero;
        for (var j = 0; j < Weight.Length; j++) if (Weight[j] > 0f) sum += Of(models, j) * Weight[j];
        return sum;
    }

    // How hard the body is to turn about that way through its middle.
    public float Spread(JointPose[] models, Vector3 axis)
    {
        var (middle, sum) = (At(models), 0f);
        for (var j = 0; j < Weight.Length; j++)
            if (Weight[j] > 0f) sum += BodyMath.Across(Of(models, j) - middle, axis).LengthSquared() * Weight[j];
        return sum;
    }

    // How heavy a mesh moves; a line without `*` goes before one with it.
    public static float MassOf(Game game, string mesh)
    {
        const string group = "mass";
        var line = game.Art.GetKeys(group).OrderBy(k => k.Contains('*')).FirstOrDefault(k => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(k, mesh));
        if (line == null) return 1f;
        var mass = game.Art.GetFloat(group, line, float.NaN);
        return mass is >= Least and <= Most ? mass : throw new ArtException(FormattableString.Invariant($"art.cfg [{group}] {line}: a number from {Least} to {Most}, 1 is as heavy as people move"));
    }

    public const float Least = 0.2f, Most = 5f;
}
