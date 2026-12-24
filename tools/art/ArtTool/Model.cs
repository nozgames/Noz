//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .mesh as the game draws it, made in memory from its text (saved or not) by the importers: the
//  vertices the import writes, a rigged one posed at rest or at a clip's frame, its props on their
//  bones. Each triangle knows the face of the source it is made from, so a picture can be of a part
//  or a place, and a fault found in the picture has a face.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// What is drawn in one go: a surface with one texture. Faces: a triangle's face in the source
// (MeshFile.Faces order), null for a prop's.
public sealed record Surface(string Name, MeshVertex3D[] Vertices, uint[] Indices, string Texture, int[]? Faces);

public readonly record struct Box(Vector3 Min, Vector3 Max)
{
    public static readonly Box Empty = new(new Vector3(float.MaxValue), new Vector3(float.MinValue));
    public bool IsEmpty => Min.X > Max.X;
    public Vector3 Middle => (Min + Max) * 0.5f;
    public Vector3 Size => IsEmpty ? Vector3.Zero : Max - Min;
    public Box With(Vector3 p) => new(Vector3.Min(Min, p), Vector3.Max(Max, p));
    public Box With(Box b) => b.IsEmpty ? this : new(Vector3.Min(Min, b.Min), Vector3.Max(Max, b.Max));
    public Box Grown(float by) => new(Min - new Vector3(by), Max + new Vector3(by));
}

public sealed class Model
{
    public readonly string Name;
    public readonly string File;
    public readonly MeshFile Source;                    // resolved: a variant on its parent, a kit composed
    public readonly float Yaw;                          // the import's turn: the views are named from the source's front
    public readonly List<MeshDiagnostic> Diagnostics = [];

    private readonly ImportedMesh? _still;
    private readonly SkinnedMesh? _rigged;
    private readonly int[] _faces;
    private readonly Dictionary<string, Model> _props = new(StringComparer.OrdinalIgnoreCase);

    public bool Rigged => _rigged != null;
    public IReadOnlyList<AnimationClip3D> Clips => _rigged?.Clips ?? [];

    // text: the mesh as it is meant to be, null: as the file is.
    public Model(string file, string? text = null)
    {
        File = file;
        Name = Path.GetFileNameWithoutExtension(file);
        Source = text == null ? MeshFile.LoadResolved(file) : MeshFile.ParseResolved(text, file);
        Diagnostics.AddRange(Source.Diagnostics);
        var meta = MetaOf(file);
        var options = MeshImportOptions.FromMeta(meta);
        Yaw = options.Yaw;
        var palette = MeshDocument.ResolvePalette(Source.Palette, Source.File, Diagnostics);
        var faces = new List<int>();
        if (Source.IsRigged)
        {
            var imported = options.Apply(RigImporter.Import(Source, palette, Name, options.AnimationRate, Diagnostics, null, faces));
            using var stream = new MemoryStream();
            SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents,
                imported.InverseBindMatrices, imported.RestPose, imported.RootTransform, imported.Clips,
                imported.BoundsMin, imported.BoundsMax, options.Texture ? imported.SharedTexture : null, imported.Ragdoll, imported.Sockets, imported.Props, imported.Cameras, imported.Effects, options.Shine);
            stream.Position = 0;
            _rigged = SkinnedMesh.Read(stream, Name);
            foreach (var prop in _rigged.Props)
                if (!_props.ContainsKey(prop.Asset) && Source.PropFiles.FirstOrDefault(p => Path.GetFileNameWithoutExtension(p).Equals(prop.Asset, StringComparison.OrdinalIgnoreCase)) is { } path)
                    _props[prop.Asset] = new Model(path);
        }
        else
        {
            _still = options.Apply(MeshImporter.Import(Source, palette, Name, Diagnostics, null, null, faces));
            if (!options.Texture) _still.Texture = "";
        }
        _faces = [.. faces];
    }

    // The .meta beside it, else (a variant without one) its parent's.
    private static PropertySet MetaOf(string file)
    {
        for (var depth = 0; depth < 8; depth++)
        {
            if (System.IO.File.Exists(file + ".meta")) return Host.Meta(file);
            if (!System.IO.File.Exists(file) || MeshFile.LoadShared(file).ParentPath is not { } parent) break;
            file = parent;
        }
        return new PropertySet();
    }

    // Its surfaces at rest, or `frame` frames into a clip (a share of it when below 1 with a dot: "0.5").
    public List<Surface> Pose(string? clip = null, float frame = 0, bool props = true)
    {
        if (_rigged == null)
        {
            if (!string.IsNullOrEmpty(clip)) throw new ArtException($"`{Name}` has no bones, so no clip `{clip}`");
            return [new Surface(Name, _still!.Vertices, _still.Indices, _still.Texture, _faces)];
        }

        var pose = new JointPose[_rigged.JointCount];
        Array.Copy(_rigged.RestPose, pose, pose.Length);
        var index = -1;
        var time = 0f;
        if (!string.IsNullOrEmpty(clip))
        {
            index = _rigged.FindClipIndex(clip);
            if (index < 0) throw new ArtException($"`{Name}` has no clip `{clip}`; it has {string.Join(", ", _rigged.Clips.Select(c => $"{c.Name} ({c.FrameCount})"))}");
            var c = _rigged.Clips[index];
            time = Math.Clamp(frame / c.SampleRate, 0f, c.Duration);
            c.Sample(time, loop: false, pose);
        }
        for (var i = 0; i < _rigged.Props.Length; i++) _rigged.SamplePropClip(i, index, time, pose);
        var world = new Matrix4x4[pose.Length];
        var skin = new Matrix4x4[pose.Length];
        _rigged.ComputeSkin(pose, world, skin);

        var surfaces = new List<Surface> { new(Name, Skin(_rigged.Vertices, skin), _rigged.Indices, _rigged.Texture ?? "", _faces) };
        if (!props) return surfaces;
        for (var i = 0; i < _rigged.Props.Length; i++)
        {
            var prop = _rigged.Props[i];
            if (!_props.TryGetValue(prop.Asset, out var held)) continue;
            if (held._rigged != null)
            {
                var propSkin = new Matrix4x4[prop.JointCount];
                _rigged.ComputePropSkin(i, world, held._rigged, propSkin);
                surfaces.Add(new Surface(prop.Name, Skin(held._rigged.Vertices, propSkin), held._rigged.Indices, held._rigged.Texture ?? "", null));
            }
            else surfaces.Add(new Surface(prop.Name, Moved(held._still!.Vertices, _rigged.PropMatrix(i, world)), held._still.Indices, held._still.Texture, null));
        }
        return surfaces;
    }

    public static MeshVertex3D[] Moved(MeshVertex3D[] source, in Matrix4x4 m)
    {
        if (!Matrix4x4.Invert(m, out var inverse)) return source;
        var normals = Matrix4x4.Transpose(inverse);
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            vertices[i] = new MeshVertex3D(Vector3.Transform(v.Position, m), Vector3.Normalize(Vector3.TransformNormal(v.Normal, normals)), v.Tangent, v.TexCoord0, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
        }
        return vertices;
    }

    // As lit3d_skinned does it.
    private static MeshVertex3D[] Skin(SkinnedVertex3D[] source, Matrix4x4[] skin)
    {
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            var position = Vector3.Zero;
            var normal = Vector3.Zero;
            var total = 0f;
            for (var k = 0; k < 4; k++)
            {
                var w = v.Weights[k];
                if (w <= 0) continue;
                ref readonly var m = ref skin[v.GetJoint(k)];
                position += Vector3.Transform(v.Position, m) * w;
                normal += Vector3.TransformNormal(v.Normal, m) * w;
                total += w;
            }
            if (total <= 0) (position, normal) = (v.Position, v.Normal);
            else if (MathF.Abs(total - 1f) > 1e-3f) position /= total;
            normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
            vertices[i] = new MeshVertex3D(position, normal, Vector4.Zero, v.TexCoord0, v.Color0);
        }
        return vertices;
    }
}
