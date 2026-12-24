//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A native level (LevelFile) as the world-space input of LevelBuilder.BuildCollectionRules:
//  each `mesh` places its piece's nodes, lamps, effects and entities with its matrix (scale, rotation,
//  translation; quarter turns exact), named `<object>@<instance>`; `collide=#false` leaves the piece's collision out; the instance's props go to
//  every node that doesn't set them. A `clip` is a closed 12-triangle box of its kind, an
//  `entity` an entity record (its asset's .meta holds the kind and boxes), a `marker` a
//  LevelMarker (half extents = size), a `light` a point light and `environment` the level's
//  LevelEnvironment through LevelEnvironmentKeys. Pure: the pieces and the entity
//  assets' sources come from the caller.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelAssemblyResult
{
    public List<ImportedSceneNode> Nodes { get; } = [];
    public List<LevelMarker> Markers { get; } = [];
    public List<LevelEntityRecord> Entities { get; } = [];
    public List<LevelLight> Lights { get; } = [];
    public List<LevelEffect> Effects { get; } = [];
    public LevelEnvironment Environment;
    public List<string> Warnings { get; } = [];
}

public static class LevelAssembly
{
    // piece: the placed piece of a mesh object (null: not found, reported and left out);
    // entitySource: an entity asset's source file (its .meta beside it), null when unknown.
    public static LevelAssemblyResult Assemble(LevelFile level, Func<LevelObject, ScenePiece?> piece,
        Func<string, string?> entitySource)
    {
        var result = new LevelAssemblyResult { Environment = Environment(level) };

        foreach (var obj in level.All)
        {
            switch (obj.Kind)
            {
                case LevelObjectKind.Mesh:
                    var placed = piece(obj);
                    if (placed == null)
                    {
                        result.Warnings.Add($"{level.File}({obj.Line},{obj.Column}): mesh `{obj.Name}`: no piece asset `{obj.Asset}`; left out");
                        continue;
                    }
                    Place(result, obj, placed);
                    break;
                case LevelObjectKind.Clip:
                    result.Nodes.Add(ClipNode(obj));
                    break;
                case LevelObjectKind.Entity:
                    var source = entitySource(obj.Asset);
                    if (source == null)
                    {
                        result.Warnings.Add($"{level.File}({obj.Line},{obj.Column}): entity `{obj.Name}`: no entity asset `{obj.Asset}`; left out");
                        continue;
                    }
                    var record = new LevelEntityRecord { Name = obj.Name, Asset = obj.Asset, Library = source, Matrix = obj.Matrix };
                    record.Properties.AddRange(obj.PropertyText().OrderBy(p => p.Key, StringComparer.Ordinal));
                    result.Entities.Add(record);
                    break;
                case LevelObjectKind.Marker:
                    var rotation = Quaternion.Normalize(obj.Orientation);
                    result.Markers.Add(new LevelMarker
                    {
                        Name = obj.Name,
                        EmptyType = obj.MarkerType.ToUpperInvariant(),
                        Position = obj.Position,
                        Rotation = rotation,
                        HalfExtents = obj.Size,
                        Yaw = LevelMarker.YawFromRotation(rotation),
                        Properties = LevelBuilder.MarkerProperties(obj.PropertyText()),
                    });
                    break;
                case LevelObjectKind.Light:
                    result.Lights.Add(new LevelLight
                    {
                        Type = LevelLightType.Point,
                        Position = obj.Position,
                        Color = obj.Color,
                        Radius = MathF.Max(obj.Radius, 0.1f),
                        Intensity = MathF.Max(obj.Intensity, 0f),
                        Flicker = Math.Clamp(obj.Flicker, 0f, 1f),
                        SpotCosInner = -1f,
                        SpotCosOuter = -2f,
                    });
                    break;
            }
        }
        return result;
    }

    // The level's environment (disabled without one): what the build lights with, and the
    // editor's scene world.
    public static LevelEnvironment Environment(LevelFile level)
    {
        if (level.Environment == null) return default;
        var values = new KdlEnvironment(level.Environment);
        return LevelEnvironmentKeys.ReadEnvironment(values);
    }

    private static void Place(LevelAssemblyResult result, LevelObject obj, ScenePiece piece)
    {
        var matrix = obj.Matrix;
        var props = obj.PropertyText().ToList();
        foreach (var node in piece.Nodes)
        {
            if (!obj.Collide && node.Extras.ContainsKey("noz_collision"))
                continue;
            var extras = new Dictionary<string, string>(node.Extras, StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in props)
                if (!extras.ContainsKey(key) && !key.StartsWith("noz_", StringComparison.OrdinalIgnoreCase) && !key.StartsWith('_'))
                    extras[key] = value;
            result.Nodes.Add(new ImportedSceneNode
            {
                Name = InstanceName(node.Name, obj.Name),
                World = node.World * matrix,
                Extras = extras,
                Vertices = node.Vertices == null ? null : Transform(node.Vertices, matrix),
                Indices = node.Indices == null ? null : Winding(node.Indices, matrix),
                SharedTextureVertices = node.SharedTextureVertices,
            });
        }
        // Its effects, each placement its own (`<effect>@<instance>`); a manual one is its user's
        // to start, and nothing starts a level's: left out.
        foreach (var effect in piece.Effects)
            if (effect.Auto) result.Effects.Add(new LevelEffect { Name = InstanceName(effect.Name, obj.Name), Asset = effect.Asset, Transform = effect.Local * matrix });
        foreach (var light in piece.Lights)
        {
            var l = light;
            l.Position = Vector3.Transform(light.Position, matrix);
            if (l.Direction != Vector3.Zero)
                l.Direction = Vector3.Normalize(Vector3.TransformNormal(light.Direction, matrix));
            result.Lights.Add(l);
        }
        foreach (var entity in piece.Entities)
        {
            var record = new LevelEntityRecord
            {
                Name = InstanceName(entity.Name, obj.Name),
                Asset = entity.Asset,
                Library = entity.Library,
                Matrix = entity.Matrix * matrix,
            };
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in props) merged[key] = value;
            foreach (var (key, value) in entity.Properties) merged[key] = value;
            record.Properties.AddRange(merged.OrderBy(p => p.Key, StringComparer.Ordinal));
            result.Entities.Add(record);
        }
    }

    // `<object>@<piece>` (or `<object>@<nested>@<piece>`) placed as `instance`.
    public static string InstanceName(string pieceNode, string instance)
    {
        var at = pieceNode.LastIndexOf('@');
        return (at < 0 ? pieceNode : pieceNode[..at]) + "@" + instance;
    }

    // Vertices moved by matrix: positions, normals by its inverse transpose, tangents by its
    // linear part. The inverse is Windows' to the bit on every system (DeterministicMath), or a
    // Mac's normals would differ and the level's baked light read as stale there.
    public static MeshVertex3D[] Transform(MeshVertex3D[] vertices, Matrix4x4 matrix)
    {
        var linear = matrix;
        linear.M41 = linear.M42 = linear.M43 = 0f;
        if (!DeterministicMath.Invert(linear, out var inverse))
            throw new InvalidDataException("A placed piece's transform is singular (zero scale).");
        var normalMatrix = Matrix4x4.Transpose(inverse);
        var result = new MeshVertex3D[vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            var tangent = NormalizeOr(Vector3.TransformNormal(new Vector3(v.Tangent.X, v.Tangent.Y, v.Tangent.Z), linear), Vector3.UnitX);
            result[i] = new MeshVertex3D(
                Vector3.Transform(v.Position, matrix),
                NormalizeOr(Vector3.TransformNormal(v.Normal, normalMatrix), Vector3.UnitY),
                new Vector4(tangent, v.Tangent.W),
                v.TexCoord0,
                v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
        }
        return result;
    }

    private static uint[] Winding(uint[] indices, Matrix4x4 matrix)
    {
        var linear = matrix;
        linear.M41 = linear.M42 = linear.M43 = 0f;
        if (linear.GetDeterminant() >= 0)
            return indices;
        var flipped = (uint[])indices.Clone();
        for (var i = 0; i + 2 < flipped.Length; i += 3)
            (flipped[i + 1], flipped[i + 2]) = (flipped[i + 2], flipped[i + 1]);
        return flipped;
    }

    private static Vector3 NormalizeOr(Vector3 v, Vector3 fallback)
    {
        var length = v.Length();
        return length > 1e-12f ? v / length : fallback;
    }

    // The clip's box: 8 corners, 12 triangles wound outward, collision of its kind.
    public static ImportedSceneNode ClipNode(LevelObject clip)
    {
        var matrix = LevelFile.Compose(clip.Position, clip.Yaw, clip.Rotation, Vector3.One);
        var h = clip.Size * 0.5f;
        var corners = new Vector3[8];
        for (var i = 0; i < 8; i++)
            corners[i] = Vector3.Transform(new Vector3((i & 1) != 0 ? h.X : -h.X, (i & 2) != 0 ? h.Y : -h.Y, (i & 4) != 0 ? h.Z : -h.Z), matrix);
        // Corner i: bit 0 = +x, bit 1 = +y, bit 2 = +z. Each face counter-clockwise seen from outside.
        uint[] indices =
        [
            1, 3, 7, 1, 7, 5,       // +x
            0, 4, 6, 0, 6, 2,       // -x
            2, 6, 7, 2, 7, 3,       // +y
            0, 1, 5, 0, 5, 4,       // -y
            4, 5, 7, 4, 7, 6,       // +z
            0, 2, 3, 0, 3, 1,       // -z
        ];
        var vertices = corners.Select(c => new MeshVertex3D(c, Vector3.UnitY, new Vector4(1, 0, 0, 1), Vector2.Zero, Vector4.One)).ToArray();
        return new ImportedSceneNode
        {
            Name = clip.Name,
            World = matrix,
            Extras = new Dictionary<string, string> { ["noz_collision"] = LevelFile.ClipKindName(clip.ClipKind) },
            Vertices = vertices,
            Indices = indices,
        };
    }

    // The environment node's children as LevelEnvironmentKeys reads keys.
    private sealed class KdlEnvironment(IReadOnlyList<KdlNode> keys) : LevelEnvironmentKeys.IEnvironmentValues
    {
        private KdlNode? Key(string key) => keys.FirstOrDefault(k => k.Name == key);

        public bool TryNumber(string key, out float value)
        {
            value = 0f;
            if (Key(key) is not { ArgCount: 1 } node) return false;
            var arg = node.Arg(0);
            if (arg.Kind == KdlValueKind.Bool) { value = arg.Bool ? 1f : 0f; return true; }
            return arg.TryGetFloat(out value);
        }

        public bool TryVector(string key, out Vector3 value)
        {
            value = default;
            if (Key(key) is not { ArgCount: >= 3 } node) return false;
            if (!node.Arg(0).TryGetFloat(out var x) || !node.Arg(1).TryGetFloat(out var y) || !node.Arg(2).TryGetFloat(out var z)) return false;
            value = new Vector3(x, y, z);
            return true;
        }

        public bool TryText(string key, out string value)
        {
            value = "";
            if (Key(key) is not { ArgCount: 1 } node || !node.Arg(0).IsString) return false;
            value = node.Arg(0).Text;
            return true;
        }

        public bool TryGray(string key, out float value)
        {
            value = 0f;
            return Key(key) is { ArgCount: 1 } node && node.Arg(0).IsNumber && node.Arg(0).TryGetFloat(out value);
        }
    }
}
