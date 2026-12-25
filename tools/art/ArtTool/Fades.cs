//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a body bends between two bones of a limb: every corner that hangs on both sides of one of its joints, and those
//  next to it. `thin .. keep=joints` leaves their rows alone, whatever a measure says: they are laid for the bend, and a
//  motion nobody has made yet may need them.
//

using MeshConvert;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Fades
{
    private const float Trace = 0.02f;                  // of a corner's weight: less on the one side is no fade
    // A person's; of any other rig every bone's joint.
    private static readonly string[] Limbs = ["arm", "forearm", "hand", "upleg", "leg", "foot"];

    public static bool[] Of(MeshFile mesh, List<MeshBone> bones)
    {
        var fades = new bool[mesh.Vertices.Count];
        int[] joints = [.. Enumerable.Range(0, bones.Count).Where(b => bones[b].Parent != null)];
        int[] limbs = [.. joints.Where(b => ClipNames.Canonical(bones[b].Name) is var name && Limbs.Any(l => name == "left" + l || name == "right" + l))];
        if (limbs.Length >= Limbs.Length) joints = limbs;
        var number = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < bones.Count; b++) number.TryAdd(bones[b].Name, b);
        // Of each joint what hangs under it: a corner partly on that and partly not is in its fade.
        var under = joints.Select(joint =>
        {
            var its = new bool[bones.Count];
            for (var b = 0; b < its.Length; b++)
                for (var (up, n) = (b, 0); up >= 0 && n < bones.Count && !its[b]; up = bones[up].Parent is { } parent ? number.GetValueOrDefault(parent, -1) : -1, n++) its[b] = up == joint;
            return its;
        }).ToArray();
        for (var v = 0; v < fades.Length; v++)
        {
            if (mesh.WeightsOf(v) is not { Length: > 1 } weights) continue;
            var total = weights.Sum(w => w.Weight);
            fades[v] = Array.Exists(under, its => weights.Sum(w => number.TryGetValue(w.Bone, out var b) && its[b] ? w.Weight : 0f) / total is > Trace and < 1f - Trace);
        }
        var round = (bool[])fades.Clone();
        foreach (var face in mesh.Faces)
            for (var k = 0; k < face.Vertices.Length; k++)
                if (face.Vertices[k] is var a && face.Vertices[(k + 1) % face.Vertices.Length] is var b && (uint)a < (uint)fades.Length && (uint)b < (uint)fades.Length && fades[a] != fades[b]) round[a] = round[b] = true;
        return round;
    }
}
