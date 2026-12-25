//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a mesh's faults were there before: `mesh holes --since` and the art tool's `check since=`. One
//  is the same when it is of the same kind, on the same piece, about as large, and has a face of the other's or
//  is at about the same place: a place is the middle of what is seen of a hole, which goes a few centimetres
//  when a vertex beside it does, and further when another plate stands before it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// Piece: which prop or other mesh it is on, "" for the mesh itself. Posed: it shows in a clip only. Unseen: a
// fault to nobody, for it is not to be seen. Faces: the middle of each; At: of the nearest; Seen: of what one sees.
public readonly record struct MeshFault(string Kind, string Piece, Vector3 At, Vector3? Seen, float Area, Vector3[] Faces, bool Posed = false, bool Fault = true, bool Unseen = false)
{
    // For each of now, whether it was there. size: the mesh's, from corner to corner.
    public static bool[] Known(IReadOnlyList<MeshFault> old, IReadOnlyList<MeshFault> now, float size)
    {
        // Each earlier one can answer for half as much again as it was, in one piece or in several.
        var faces = old.Select(o => o.Faces.ToHashSet()).ToArray();
        var left = old.Select(o => o.Area * 1.5f + 3e-5f).ToArray();
        var known = new bool[now.Count];
        var pairs = new List<(float Far, int Old, int Now)>();
        for (var n = 0; n < now.Count; n++)
            for (var o = 0; o < old.Count; o++)
            {
                var (was, its) = (old[o], now[n]);
                if (was.Piece != its.Piece || was.Kind != its.Kind || was.Posed != its.Posed) continue;
                // One that nobody saw is new when it comes to light.
                if (its.Fault && !was.Fault && was.Unseen) continue;
                if (was.Area == 0f && its.Area == 0f) { if (its.Faces.Length <= was.Faces.Length) pairs.Add((0f, o, n)); continue; }
                if (its.Faces.Any(faces[o].Contains)) { pairs.Add((0f, o, n)); continue; }
                var far = MathF.Min(Vector3.Distance(was.At, its.At), was.Seen is { } before && its.Seen is { } after ? Vector3.Distance(before, after) : float.MaxValue);
                if (far <= MathF.Max(MathF.Max(0.03f, size * 0.03f), MathF.Sqrt(was.Area))) pairs.Add((far, o, n));
            }
        foreach (var (_, o, n) in pairs.OrderBy(p => p.Far))
        {
            if (known[n] || now[n].Area > left[o]) continue;
            known[n] = true;
            left[o] -= now[n].Area;
        }
        return known;
    }
}
