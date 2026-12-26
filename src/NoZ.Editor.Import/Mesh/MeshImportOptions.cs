//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Per-asset import settings of a .mesh, read from the [mesh] section of its .meta file.
//  Geometry settings are baked into the exported vertices, so the runtime draws the mesh with
//  only its world transform.
//
//      [mesh]
//      crop_min = (x, y, z)    keep only triangles whose centroid lies inside this box, in the
//      crop_max = (x, y, z)    source's coordinates (applied first; e.g. one figure of a
//                              multi-view turnaround sheet); both must be set
//      height = 1.75           uniform scale so the bounds are this tall (meters); 0 keeps the size
//      yaw = 180               rotate about +Y, degrees, counter-clockwise seen from above
//      origin = base           base: bounds centered on X/Z with the bottom at y = 0; none: as authored
//      texture = true          name the mesh's palette in the asset's Texture field (false: none)
//      shine = true            the palette's shine shows on it (engine Mesh.Shines; the palette's
//                              `shine` lines): the players' guns and their parts
//      animation_rate = 30     rigged meshes: rate (Hz) every .anim clip is baked at
//      clips = true            rigged meshes: false leaves the clips out of the asset: a variant whose
//                              game plays its parent's, which has the same skeleton
//
//  Rigged meshes (SkinnedMeshDocument) take yaw, height and origin (measured on the rest
//  pose) through the skeleton's root transform (height also scales the clips' root speed);
//  crop does not apply to them.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum MeshOrigin
{
    None,
    Base,
}

public sealed class MeshImportOptions
{
    public const string Section = "mesh";
    public const float DefaultAnimationRate = 30f;

    public bool Crop { get; init; }
    public Vector3 CropMin { get; init; }
    public Vector3 CropMax { get; init; }
    public float Height { get; init; }
    public float Yaw { get; init; }
    public MeshOrigin Origin { get; init; } = MeshOrigin.None;
    public bool Texture { get; init; } = true;
    public bool Shine { get; init; }
    public float AnimationRate { get; init; } = DefaultAnimationRate;
    public bool Clips { get; init; } = true;

    public bool ChangesGeometry => Crop || Height > 0 || Yaw != 0 || Origin != MeshOrigin.None;

    public static MeshImportOptions FromMeta(PropertySet? meta)
    {
        if (meta == null)
            return new MeshImportOptions();

        var origin = meta.GetString(Section, "origin", "none");
        var crop = meta.GetString(Section, "crop_min", "").Length > 0 && meta.GetString(Section, "crop_max", "").Length > 0;
        return new MeshImportOptions
        {
            Crop = crop,
            CropMin = crop ? meta.GetVector3(Section, "crop_min", Vector3.Zero) : Vector3.Zero,
            CropMax = crop ? meta.GetVector3(Section, "crop_max", Vector3.Zero) : Vector3.Zero,
            Height = MathF.Max(meta.GetFloat(Section, "height", 0), 0),
            Yaw = meta.GetFloat(Section, "yaw", 0),
            Origin = origin.Equals("base", StringComparison.OrdinalIgnoreCase) ? MeshOrigin.Base : MeshOrigin.None,
            Texture = meta.GetBool(Section, "texture", true),
            Shine = meta.GetBool(Section, "shine", false),
            AnimationRate = Math.Clamp(meta.GetFloat(Section, "animation_rate", DefaultAnimationRate), 1f, 240f),
            Clips = meta.GetBool(Section, "clips", true),
        };
    }

    // Yaw, uniform scale to Height, then the origin placement, as one transform appended to the
    // skeleton's root transform (positions, inverse binds and clips are unchanged).
    public ImportedSkinnedMesh Apply(ImportedSkinnedMesh mesh)
    {
        if (Crop)
            Log.Warning("Mesh import: crop does not apply to skinned meshes; ignored.");
        if (Height <= 0 && Yaw == 0 && Origin == MeshOrigin.None)
            return mesh;

        var rest = mesh.SkinRestPositions();
        var rotation = Matrix4x4.CreateRotationY(Yaw * (MathF.PI / 180f));
        for (var i = 0; i < rest.Length; i++)
            rest[i] = Vector3.Transform(rest[i], rotation);
        var (min, max) = MeshBounds.Of(rest);

        var height = max.Y - min.Y;
        var scale = Height > 0 && height > 1e-6f ? Height / height : 1f;
        var offset = Origin == MeshOrigin.Base
            ? new Vector3(-(min.X + max.X) * 0.5f, -min.Y, -(min.Z + max.Z) * 0.5f) * scale
            : Vector3.Zero;

        if (scale != 1f && mesh.Swing != null)
            Log.Warning("Mesh import: a mesh with a `swing` is modelled at its size; `height` leaves its bodies and what they hold where they were.");
        var transform = rotation * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(offset);
        var scaled = mesh.With(mesh.RootTransform * transform, min * scale + offset, max * scale + offset);
        if (scale == 1f || mesh.Clips.All(c => c.RootSpeed == 0))
            return scaled;
        // The removed root motion scales with the character.
        return scaled.WithClips([.. mesh.Clips.Select(c => new AnimationClip3D(c.Name, c.SampleRate, c.FrameCount, c.JointCount, c.RootSpeed * scale, c.Samples, c.Markers) { Loop = c.Loop, Additive = c.Additive })]);
    }

    // Crop, yaw, then uniform scale to Height, then the origin placement, all baked into the vertices.
    public ImportedMesh Apply(ImportedMesh mesh)
    {
        if (Crop)
            mesh = ApplyCrop(mesh);
        if (!ChangesGeometry || mesh.Vertices.Length == 0)
            return mesh;

        var rotation = Matrix4x4.CreateRotationY(Yaw * (MathF.PI / 180f));
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (var i = 0; i < mesh.Vertices.Length; i++)
        {
            var p = Vector3.Transform(mesh.Vertices[i].Position, rotation);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }

        var height = max.Y - min.Y;
        var scale = Height > 0 && height > 1e-6f ? Height / height : 1f;
        var offset = Origin == MeshOrigin.Base
            ? new Vector3(-(min.X + max.X) * 0.5f, -min.Y, -(min.Z + max.Z) * 0.5f) * scale
            : Vector3.Zero;

        var vertices = new MeshVertex3D[mesh.Vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            ref readonly var v = ref mesh.Vertices[i];
            var tangent = Vector3.TransformNormal(new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z), rotation);
            vertices[i] = new MeshVertex3D(
                Vector3.Transform(v.Position, rotation) * scale + offset,
                Vector3.TransformNormal(v.Normal, rotation),
                new Vector4(tangent, v.Tangent.W),
                v.TexCoord0,
                v.Color0,
                v.TexCoord1,
                v.TexCoord2,
                v.EmissionStrength);
        }

        return new ImportedMesh
        {
            Channels = mesh.Channels,
            Texture = mesh.Texture,
            Vertices = vertices,
            Indices = mesh.Indices,
            Primitives = mesh.Primitives,
            BoundsMin = min * scale + offset,
            BoundsMax = max * scale + offset,
            // Model space, moved as the vertices are.
            Effects = [.. mesh.Effects.Select(e => new MeshEffect(e.Name, e.Asset, e.Socket, e.Joint,
                e.Local * rotation * Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(offset), e.Prop, e.Auto))],
        };
    }

    // Keeps the triangles whose centroid is inside [CropMin, CropMax] and the vertices they use,
    // primitive by primitive (empty primitives are dropped).
    private ImportedMesh ApplyCrop(ImportedMesh mesh)
    {
        var vertices = new List<MeshVertex3D>(mesh.Vertices.Length);
        var indices = new List<uint>(mesh.Indices.Length);
        var primitives = new List<MeshPrimitive>(mesh.Primitives.Length);
        var remap = new Dictionary<uint, uint>();

        foreach (var primitive in mesh.Primitives)
        {
            remap.Clear();
            var vertexOffset = vertices.Count;
            var indexOffset = indices.Count;
            var end = primitive.IndexOffset + primitive.IndexCount;
            for (var i = primitive.IndexOffset; i + 2 < end; i += 3)
            {
                var a = mesh.Indices[i];
                var b = mesh.Indices[i + 1];
                var c = mesh.Indices[i + 2];
                var centroid = (mesh.Vertices[a].Position + mesh.Vertices[b].Position + mesh.Vertices[c].Position) / 3f;
                if (centroid != Vector3.Clamp(centroid, CropMin, CropMax))
                    continue;
                indices.Add(Remap(a));
                indices.Add(Remap(b));
                indices.Add(Remap(c));
            }

            if (indices.Count > indexOffset)
                primitives.Add(primitive with
                {
                    VertexOffset = vertexOffset,
                    VertexCount = vertices.Count - vertexOffset,
                    IndexOffset = indexOffset,
                    IndexCount = indices.Count - indexOffset,
                });
        }

        if (primitives.Count == 0)
            throw new InvalidDataException($"Mesh crop {CropMin} .. {CropMax} keeps no triangles.");

        var boundsMin = vertices[0].Position;
        var boundsMax = boundsMin;
        foreach (var v in vertices)
        {
            boundsMin = Vector3.Min(boundsMin, v.Position);
            boundsMax = Vector3.Max(boundsMax, v.Position);
        }

        return new ImportedMesh
        {
            Channels = mesh.Channels,
            Texture = mesh.Texture,
            Vertices = [.. vertices],
            Indices = [.. indices],
            Primitives = [.. primitives],
            BoundsMin = boundsMin,
            BoundsMax = boundsMax,
            Effects = mesh.Effects,         // model space: a crop keeps them where they were
        };

        uint Remap(uint index)
        {
            if (!remap.TryGetValue(index, out var mapped))
            {
                mapped = (uint)vertices.Count;
                vertices.Add(mesh.Vertices[index]);
                remap.Add(index, mapped);
            }
            return mapped;
        }
    }
}
