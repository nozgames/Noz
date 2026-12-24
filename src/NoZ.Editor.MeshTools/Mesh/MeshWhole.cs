//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh with everything it holds, as it stands at rest: one MeshFile whose faces are the mesh's own
//  and then each prop's (nested ones too), every prop where its bone or socket puts it, turned and
//  scaled. A thing of parts (a vehicle of a body, wheels and a gun, with no face of its own) is looked
//  at, measured and named as the whole it is; whoever reads only the mesh's own faces sees nothing of
//  it and must not call it sound.
//
//  Places are the holder's model space. A prop's vertices go with the holder's bones that drive them, by
//  the names they have there (`gun/barrel`); a prop without bones goes with the bone it is on. A prop's
//  face says in File which file it is written in. Only for looking: it is never written.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshWhole
{
    // First: its first face in Mesh's Faces order.
    public readonly record struct Piece(string Name, string File, int First, int Count);

    public readonly MeshFile Mesh;
    public readonly MeshFile Holder;                    // the mesh without what it holds
    public readonly Piece[] Props;                      // in the order of the holder's PropBindings
    public int Own => Holder.FaceCount;

    // The mesh has to be resolved.
    public MeshWhole(MeshFile holder)
    {
        (Holder, Mesh) = (holder, holder);
        Props = new Piece[holder.PropBindings.Count];
        if (Props.Length == 0) return;

        var vertices = new List<Vector3>(holder.Vertices);
        var weights = new List<MeshWeight[]?>(holder.Weights.Take(vertices.Count));
        while (weights.Count < vertices.Count) weights.Add(null);
        var groups = new List<MeshFaceGroup>(holder.Groups);
        var face = holder.FaceCount;
        for (var i = 0; i < Props.Length; i++)
        {
            var binding = holder.PropBindings[i];
            var prop = binding.Mesh;
            var placed = PlaceOf(i);
            var first = vertices.Count;
            Props[i] = new Piece(binding.Name, binding.File, face, prop.FaceCount);
            face += prop.FaceCount;
            for (var v = 0; v < prop.Vertices.Count; v++)
            {
                vertices.Add(Vector3.Transform(prop.Vertices[v], placed));
                weights.Add(binding.IsSkinned ? [.. (prop.WeightsOf(v) ?? []).Select(w => w with { Bone = $"{binding.Name}/{w.Bone}" })]
                    : binding.Bone != null ? [new MeshWeight(binding.Bone, 1f)] : null);
            }
            foreach (var group in prop.Groups)
            {
                var copy = group.CloneShallow();
                copy.SmoothAngle = prop.GroupSmoothAngle(group);
                copy.MarkedSmoothAngle = prop.GroupMarkedSmoothAngle(group);
                copy.OwnShading |= prop.OwnShading;
                copy.IslandNormals ??= prop.IslandNormals;
                copy.Faces = [.. group.Faces.Select(f => new MeshFace
                {
                    Vertices = [.. f.Vertices.Select(v => v + first)], Gradient = f.Gradient, Tone = f.Tone, CornerTones = f.CornerTones,
                    Smooth = f.Smooth, Line = f.Line, Column = f.Column, File = f.File ?? prop.File,
                })];
                groups.Add(copy);
            }
        }
        Mesh = holder.Copy();
        (Mesh.Vertices, Mesh.Weights, Mesh.Groups) = (vertices, weights, groups);
    }

    // The prop a face is of; null: the mesh's own.
    public Piece? PropOf(int face)
    {
        foreach (var piece in Props)
            if (face >= piece.First && face < piece.First + piece.Count) return piece;
        return null;
    }

    // How many faces are drawn: with none there is nothing one could have looked at.
    public int Drawn => Mesh.Groups.Where(g => g.Role is not (MeshRole.Collision or MeshRole.Shot)).Sum(g => g.Faces.Count(f => MeshFile.IsFaceUsable(f, Mesh.Vertices.Count)));

    // Where a prop's model space is in the holder's, at rest.
    public Matrix4x4 PlaceOf(int prop) => Holder.PropBindings[prop].Local * Frame(Holder, Holder.PropBindings[prop].Bone);

    private static Matrix4x4 Frame(MeshFile mesh, string? name)
    {
        if (name == null || mesh.FindBone(name) is not (>= 0 and var at)) return Matrix4x4.Identity;
        var bone = mesh.Bones[at];
        return Matrix4x4.CreateFromQuaternion(MeshFile.BoneRestRotation(bone)) * Matrix4x4.CreateTranslation(bone.Head);
    }
}
