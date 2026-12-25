//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `split`: what mends a bent face, which `check` and `ready` name and the test of a project's meshes refuses.
//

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
            if (!MeshFileCheck.IsBent(Mesh.Vertices, edit.FaceVertices(f))) { left.Add(f); continue; }
            // Folded so far that a triangle would lie on its back, whichever line is taken.
            if (MeshBent.Cut([.. edit.FaceVertices(f).Select(edit.Position)], out var by) is not { } cut) { left.Add(f); stuck.Add(f); continue; }
            left.AddRange(MeshBent.Split(edit, f, cut));
            furthest = MathF.Max(furthest, by);
            split++;
        }
        var folded = stuck.Count == 0 ? "" : $"{Check.Listed(stuck, 12)} {(stuck.Count > 1 ? "are" : "is")} folded so far that every split turns a part of it over: `delete` it and `add` the faces that are meant, or move its corners first";
        if (split == 0 && stuck.Count > 0) throw new ArtException($"`{words.Text}`: {folded}");
        if (split == 0) throw new ArtException($"`{words.Text}`: none of these is bent, {Of(chosen.Length, "faces")}: nothing to split");
        Commit(edit, left, $"{split} of {Of(chosen.Length, "faces")} split" + MeshBent.Say(split, furthest) + (folded.Length > 0 ? "; " + folded : ""));
    }
}
