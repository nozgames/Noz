//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The part a sheet of a head means of a mesh that has a body as well: the head, and the neck as far as it is of the
//  head's skin. The shoulders, collar and chest under it are another drawing's: the head sheet cuts them off
//  where it likes, or shows a shirt that is not this one's.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class SheetPart
{
    public static readonly Param Param = new("part", ParamKind.Text, "with `sheet`: what is compared: `head` (with the neck of its skin; what a sheet of a head means by itself), `all`, or faces as in `close`");

    // The faces of the head; null: the mesh has none, or is nothing else.
    public static bool[]? Head(Model model)
    {
        if (!model.Rigged) return null;
        var mesh = model.Whole.Mesh;
        var parents = mesh.Bones.DistinctBy(b => b.Name).ToDictionary(b => b.Name, b => b.Parent, StringComparer.Ordinal);
        // On the head, on the neck, or on neither.
        string Of(string bone)
        {
            for (string? up = bone; !string.IsNullOrEmpty(up); up = parents.GetValueOrDefault(up)) if (Where.Said(up) is var said && said is "head" or "neck") return said;
            return "";
        }
        var known = parents.Keys.ToDictionary(b => b, Of, StringComparer.Ordinal);
        var on = Array.ConvertAll(Spot.Bones(model.Whole), b => known.GetValueOrDefault(b, ""));
        MeshFace[] faces = [.. mesh.Faces];
        var skin = faces.Where((_, f) => on[f] == "head").Select(f => f.Gradient).ToHashSet();
        var its = faces.Select((face, f) => on[f] == "head" || on[f] == "neck" && skin.Contains(face.Gradient)).ToArray();
        return its.Contains(true) && its.Contains(false) ? its : null;
    }
}
