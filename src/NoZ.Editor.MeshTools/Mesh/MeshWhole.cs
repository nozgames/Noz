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
//  A state of it, as a game shows it: some joints hidden, others taken from another mesh that stands at the
//  same place (a plate gone, a torn one in its stead). What is hidden keeps its faces' numbers.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshWhole
{
    // First: its first face in Mesh's Faces order.
    public readonly record struct Piece(string Name, string File, int First, int Count);

    // Another mesh at the same place: all of it, or only what goes with these joints.
    public readonly record struct Other(string Name, MeshWhole Whole, IReadOnlyList<string>? Joints = null);

    public readonly MeshFile Mesh;
    public readonly MeshFile Holder;                    // the mesh without what it holds
    public readonly Piece[] Props;                      // in the order of the holder's PropBindings
    public readonly Piece[] Others = [];                // what is taken from other meshes, after them
    public readonly bool[]? Hidden;                     // faces that are not there in this state; null: all are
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
        var sharp = new List<MeshEdge>(holder.SharpEdges);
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
            foreach (var group in prop.Groups) groups.Add(Moved(prop, group, first));
            foreach (var edge in prop.SharpEdges) sharp.Add(edge with { A = edge.A + first, B = edge.B + first });
        }
        Mesh = holder.Copy();
        (Mesh.Vertices, Mesh.Weights, Mesh.Groups, Mesh.SharpEdges) = (vertices, weights, groups, sharp);
    }

    // In a state. without: joints or props that are hidden, with what hangs on them. Throws ArgumentException
    // when a name fits nothing. gone: faces that are hidden besides.
    public MeshWhole(MeshWhole whole, IReadOnlyList<string> without, IReadOnlyList<Other> others, IReadOnlyList<bool>? gone = null)
    {
        (Holder, Props) = (whole.Holder, whole.Props);
        var vertices = new List<Vector3>(whole.Mesh.Vertices);
        var weights = new List<MeshWeight[]?>(whole.Mesh.Weights.Take(vertices.Count));
        while (weights.Count < vertices.Count) weights.Add(null);
        var groups = new List<MeshFaceGroup>(whole.Mesh.Groups);
        var hidden = new List<bool>(whole.Hidden ?? new bool[whole.Mesh.FaceCount]);
        foreach (var name in without)
        {
            var its = whole.Named(name) ?? throw new ArgumentException($"nothing here is called `{name}`: {whole.Names()}");
            for (var f = 0; f < its.Length; f++) hidden[f] |= its[f];
        }
        for (var f = 0; f < (gone?.Count ?? 0); f++) hidden[f] |= gone![f];
        var pieces = new List<Piece>();
        foreach (var other in others)
        {
            var (mesh, first) = (other.Whole.Mesh, vertices.Count);
            var there = new bool[mesh.FaceCount];
            if (other.Joints == null) Array.Fill(there, true);
            else foreach (var name in other.Joints)
            {
                var its = other.Whole.Named(name) ?? throw new ArgumentException($"nothing in {other.Name} is called `{name}`: {other.Whole.Names()}");
                for (var f = 0; f < its.Length; f++) there[f] |= its[f];
            }
            pieces.Add(new Piece(other.Name, mesh.File, hidden.Count, mesh.FaceCount));
            hidden.AddRange(there.Select((t, f) => !t || other.Whole.Hidden is { } its && its[f]));
            vertices.AddRange(mesh.Vertices);
            for (var v = 0; v < mesh.Vertices.Count; v++) weights.Add(mesh.WeightsOf(v));
            foreach (var group in mesh.Groups) groups.Add(Moved(mesh, group, first));
        }
        (Others, Hidden) = ([.. whole.Others, .. pieces], [.. hidden]);
        Mesh = whole.Mesh.Copy();
        (Mesh.Vertices, Mesh.Weights, Mesh.Groups) = (vertices, weights, groups);
        Mesh.Bones = [.. whole.Mesh.Bones, .. others.SelectMany(o => o.Whole.Mesh.Bones).Where(b => whole.Mesh.FindBone(b.Name) < 0).DistinctBy(b => b.Name)];
    }

    // The prop, or the other mesh, a face is of; null: the mesh's own.
    public Piece? PropOf(int face)
    {
        foreach (var piece in Props)
            if (face >= piece.First && face < piece.First + piece.Count) return piece;
        foreach (var piece in Others)
            if (face >= piece.First && face < piece.First + piece.Count) return piece;
        return null;
    }

    public bool IsHidden(int face) => Hidden != null && Hidden[face];

    // How many faces are drawn: with none there is nothing one could have looked at.
    public int Drawn
    {
        get
        {
            var (count, at) = (0, 0);
            foreach (var group in Mesh.Groups)
                foreach (var face in group.Faces)
                    if (!IsHidden(at++) && group.Role is not (MeshRole.Collision or MeshRole.Shot) && MeshFile.IsFaceUsable(face, Mesh.Vertices.Count)) count++;
            return count;
        }
    }

    // ---- by a joint ----

    // The bone most of these faces go with, by the last word of its name; "" without bones.
    public string JointOf(IReadOnlyCollection<int> faces)
    {
        if (!Mesh.IsRigged) return "";
        var its = faces.ToHashSet();
        var sums = new Dictionary<string, float>(StringComparer.Ordinal);
        var at = 0;
        foreach (var face in Mesh.Faces)
            if (its.Contains(at++))
                foreach (var v in face.Vertices)
                    foreach (var w in Mesh.WeightsOf(v) ?? []) sums[w.Bone] = sums.GetValueOrDefault(w.Bone) + w.Weight;
        return sums.Count == 0 ? "" : LastOf(sums.MaxBy(s => s.Value).Key);
    }

    // The faces that go mostly with a bone or what hangs from it. Null: no such bone.
    public static bool[]? OfBone(MeshFile mesh, string name)
    {
        var bones = mesh.Bones.Where(b => Fits(b.Name, name) || Fits(LastOf(b.Name), name)).Select(b => b.Name).ToHashSet(StringComparer.Ordinal);
        if (bones.Count == 0) return null;
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var bone in mesh.Bones)
                if (bone.Parent != null && bones.Contains(bone.Parent)) grew |= bones.Add(bone.Name);
        }
        return [.. mesh.Faces.Select(face =>
        {
            float with = 0, all = 0;
            foreach (var v in face.Vertices)
                foreach (var w in mesh.WeightsOf(v) ?? [])
                {
                    all += w.Weight;
                    if (bones.Contains(w.Bone)) with += w.Weight;
                }
            return with > all * 0.5f;
        })];
    }

    // * at the end: whatever starts so.
    public static bool Fits(string name, string value) =>
        value.EndsWith('*') ? name.StartsWith(value[..^1], StringComparison.OrdinalIgnoreCase) : name.Equals(value, StringComparison.OrdinalIgnoreCase);

    public static string LastOf(string bone) => bone[(bone.LastIndexOfAny([':', '/']) + 1)..];

    // A bone's faces, else a prop's.
    // A joint's or a prop's of that name.
    public bool Has(string name) => Named(name) != null;

    private bool[]? Named(string name)
    {
        if (OfBone(Mesh, name) is { } its) return its;
        var props = Props.Where(p => Fits(p.Name, name)).ToArray();
        return props.Length == 0 ? null : [.. Enumerable.Range(0, Mesh.FaceCount).Select(f => props.Any(p => f >= p.First && f < p.First + p.Count))];
    }

    private string Names()
    {
        var names = Mesh.Bones.Select(b => LastOf(b.Name)).Concat(Props.Select(p => p.Name)).Distinct().ToArray();
        return names.Length == 0 ? "it has neither joints nor props" : string.Join(", ", names.Take(40)) + (names.Length > 40 ? $" and {names.Length - 40} more" : "");
    }

    // A mesh's group as one of the whole's: how it is shaded said by itself, its corners from `first` on.
    private static MeshFaceGroup Moved(MeshFile mesh, MeshFaceGroup group, int first)
    {
        var copy = group.CloneShallow();
        copy.SmoothAngle = mesh.GroupSmoothAngle(group);
        copy.MarkedSmoothAngle = mesh.GroupMarkedSmoothAngle(group);
        copy.OwnShading |= mesh.OwnShading;
        copy.IslandNormals = mesh.IslandNormals ?? group.IslandNormals ?? 0f;     // its own, never the holder's
        copy.Faces = [.. group.Faces.Select(f => new MeshFace
        {
            Vertices = [.. f.Vertices.Select(v => v + first)], Gradient = f.Gradient, Tone = f.Tone, CornerTones = f.CornerTones,
            Smooth = f.Smooth, Plane = f.Plane, Line = f.Line, Column = f.Column, File = f.File ?? mesh.File,
        })];
        return copy;
    }

    // Where a prop's model space is in the holder's, at rest.
    public Matrix4x4 PlaceOf(int prop) => Holder.PropBindings[prop].Local * Frame(Holder, Holder.PropBindings[prop].Bone);

    private static Matrix4x4 Frame(MeshFile mesh, string? name)
    {
        if (name == null || mesh.FindBone(name) is not (>= 0 and var at)) return Matrix4x4.Identity;
        var bone = mesh.Bones[at];
        return Matrix4x4.CreateFromQuaternion(MeshFile.BoneRestRotation(bone)) * Matrix4x4.CreateTranslation(bone.Head);
    }
}
