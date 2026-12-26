//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `split`: what mends a bent face, which `check` and `ready` name and the test of a project's meshes refuses.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    // Each of these that is bent, over the line across where it lies furthest out. The flat ones among them stay whole.
    private void Split(Words words)
    {
        int[] chosen = Numbers(Faces(words));
        var edit = new MeshEdit(Mesh, new MeshSelection(MeshTopology.Build(Mesh)));
        var (left, stuck, split, furthest) = (new List<int>(), new List<int>(), 0, 0f);
        foreach (var f in chosen)
        {
            // Whether it is, is the importer's to say, as `check`, `ready` and a project's test ask it: what one of them names is split here.
            if (!MeshFileCheck.IsBent(Mesh.Vertices, edit.FaceVertices(f), out var by, out _)) { left.Add(f); continue; }
            Vector3[] at = [.. edit.FaceVertices(f).Select(edit.Position)];
            var cut = MeshBent.Cut(at, out var between);
            if (cut != null) by = between; else cut = Folded(at);
            if (cut == null) { left.Add(f); stuck.Add(f); continue; }
            left.AddRange(MeshBent.Split(edit, f, cut));
            furthest = MathF.Max(furthest, by);
            split++;
        }
        var folded = stuck.Count == 0 ? "" : $"{Check.Listed(stuck, 12)} {(stuck.Count > 1 ? "are" : "is")} folded so far that every split turns a part of it over: `delete` it and `add` the faces that are meant, or move its corners first";
        if (split == 0 && stuck.Count > 0) throw new ArtException($"`{words.Text}`: {folded}");
        if (split == 0) throw new IdleException($"`{words.Text}`: none of these is bent, {Of(chosen.Length, "faces")}: nothing to split");
        Commit(edit, left, $"{split} of {Of(chosen.Length, "faces")} split" + MeshBent.Say(split, furthest) + (folded.Length > 0 ? "; " + folded : ""));
    }

    private const float Crossed = -0.9f;                  // the cosine between two halves: a fold a split mends has -0.15, one crossed over itself -0.98

    // One folded so far that it turns over itself where it is looked at as flat: into the triangles that have the least area together.
    // null: two of them would lie on each other, back to back (a face crossed over itself).
    private static int[][]? Folded(Vector3[] at)
    {
        var n = at.Length;
        var (least, tip) = (new float[n, n], new int[n, n]);
        for (var span = 2; span < n; span++)
            for (var i = 0; i + span < n; i++)
            {
                var j = i + span;
                least[i, j] = float.PositiveInfinity;
                for (var k = i + 1; k < j; k++)
                {
                    var area = Vector3.Cross(at[k] - at[i], at[j] - at[i]).Length() + least[i, k] + least[k, j];
                    if (area < least[i, j]) (least[i, j], tip[i, j]) = (area, k);
                }
            }
        var made = new List<int[]>();
        Take(0, n - 1);
        var facing = made.Select(m => Vector3.Cross(at[m[1]] - at[m[0]], at[m[2]] - at[m[0]])).Select(c => c.LengthSquared() > 0f ? Vector3.Normalize(c) : Vector3.Zero).ToArray();
        for (var a = 0; a < facing.Length; a++)
            for (var b = 0; b < a; b++)
                if (made[a].Intersect(made[b]).Count() == 2 && Vector3.Dot(facing[a], facing[b]) < Crossed) return null;
        return [.. made];

        void Take(int i, int j)
        {
            if (j - i < 2) return;
            made.Add([i, tip[i, j], j]);
            Take(i, tip[i, j]);
            Take(tip[i, j], j);
        }
    }
}
