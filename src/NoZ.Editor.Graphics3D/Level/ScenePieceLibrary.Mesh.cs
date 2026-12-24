//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A static .mesh as a level piece (docs/MeshFormat.md, "Parts: collision, shots, emission"):
//  one piece named after the file, each face group a scene node named after its part, with its
//  part's role:
//
//      render      a render node (drawn, stops shots)
//      both        a render node, and a collision node with the same triangles
//      collision   a collision node, noz_collision = its kind
//      shot        a shot-only node (noz_shot)
//      noshot      on a drawn part: the node's `noshot` (drawn, stops no shot; a mesh whose shot
//                  parts stand in for its drawn ones says so on each)
//      noshadow    on a drawn part: the node's `noshadow`
//
//  Drawn nodes are the Mesh asset's own vertices (MeshImporter: the same normals), coloured
//  as a level colours a palette piece (the palette's texel at the UV) and glowing with the part's
//  emission. The mesh's lights are the piece's lamps, its effects (`effects`, model space) the
//  piece's effects. Parsed pieces are kept per file and the
//  write times of what it reads (the file, its variant parent, its palette).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class ScenePieceLibrary
{
    public const string MeshExtension = ".mesh";

    public static bool IsMesh(string source) => source.EndsWith(MeshExtension, StringComparison.OrdinalIgnoreCase);

    // What a .mesh piece reads: the file, its variant parent, its palette's source.
    public static IReadOnlyList<string> MeshDependencies(string source)
    {
        var result = new List<string> { Path.GetFullPath(source) };
        try
        {
            var mesh = MeshFile.LoadShared(source);
            if (mesh.ParentPath is { } parent) result.Add(parent);
            if (MeshDocument.PaletteSourcePath(mesh.Palette) is { } palette) result.Add(palette);
        }
        catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException or InvalidDataException) { }
        return result;
    }

    public static ScenePieceLibrary LoadMesh(string source)
    {
        var full = Path.GetFullPath(source);
        var stamp = string.Join('|', MeshDependencies(full).Select(p => $"{p}@{(File.Exists(p) ? File.GetLastWriteTimeUtc(p).Ticks : 0)}"));
        return Parsed.GetOrAdd("mesh:" + stamp, _ =>
        {
            var mesh = MeshFile.LoadResolved(full);
            var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
            var palette = MeshDocument.ResolvePalette(mesh.Palette, full, diagnostics);
            var library = FromMesh(full, mesh, palette, diagnostics);
            foreach (var d in diagnostics)
                Log.Warning($"{d}");
            MeshFileFormat.WarnIfNotCanonical(full);
            return library;
        });
    }

    // A .mesh piece as an editor has it (an open document's unsaved Source, resolved), not its
    // file: never cached (the level editor keeps it while that Source is the one shown).
    public static ScenePieceLibrary FromEdited(string source, MeshFile mesh)
    {
        var diagnostics = new List<MeshDiagnostic>();
        var palette = MeshDocument.ResolvePalette(mesh.Palette, Path.GetFullPath(source), diagnostics);
        return FromMesh(Path.GetFullPath(source), mesh, palette, diagnostics);
    }

    public static ScenePieceLibrary FromMesh(string source, MeshFile mesh, MeshPalette? palette, List<MeshDiagnostic> diagnostics)
    {
        if (mesh.IsRigged)
            throw new InvalidDataException($"{source}: a rigged mesh is not a level piece (a character is an entity)");
        var name = Path.GetFileNameWithoutExtension(source);
        var nodes = new List<ImportedSceneNode>();

        // The drawn parts: the Mesh asset's vertices, one node a part.
        var primitiveGroups = new List<int>();
        var drawnMesh = mesh.Copy();
        drawnMesh.Sockets = [];
        var drawn = MeshImporter.Import(drawnMesh, palette, name, diagnostics, primitiveGroups: primitiveGroups);
        for (var p = 0; p < drawn.Primitives.Length; p++)
        {
            var group = mesh.Groups[primitiveGroups[p]];
            var primitive = drawn.Primitives[p];
            var vertices = new MeshVertex3D[primitive.VertexCount];
            // Palette UVs are spent once sampled. On hanging cloth, lit3d uses the freed
            // channel for the drop below the rod and a reserved row outside the palette.
            var cloth = group.Part == "wind_cloth" && group.NoShot && group.Role == MeshRole.Render;
            // It moves, so it casts live; `noshadow` still means no shadow at all.
            var top = float.NegativeInfinity;
            var drop = 0f;
            if (cloth)
                for (var i = 0; i < vertices.Length; i++)
                    top = MathF.Max(top, drawn.Vertices[primitive.VertexOffset + i].Position.Y);
            for (var i = 0; i < vertices.Length; i++)
            {
                var v = drawn.Vertices[primitive.VertexOffset + i];
                var color = palette != null ? ToVector(palette.SampleTexel(v.TexCoord0)) : Vector4.One;
                drop = MathF.Max(drop, top - v.Position.Y);
                var uv = cloth ? new Vector2(top - v.Position.Y, -65536f) : v.TexCoord0;
                vertices[i] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, uv, color, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
            }
            var indices = new uint[primitive.IndexCount];
            for (var i = 0; i < indices.Length; i++)
                indices[i] = drawn.Indices[primitive.IndexOffset + i] - (uint)primitive.VertexOffset;
            var extras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (group.NoShot) extras["noshot"] = "true";
            if (group.NoShadow) extras["noshadow"] = "true";
            else if (cloth) extras[LevelBuilder.LiveShadowExtra] = (drop * ClothSwing).ToString(System.Globalization.CultureInfo.InvariantCulture);
            nodes.Add(Node(PartName(group, name, primitiveGroups[p]), extras, vertices, indices, palette != null ? vertices.Length : 0));
        }

        // Collision and shot-only parts: positions and triangles (no normals or colour to keep).
        for (var g = 0; g < mesh.Groups.Count; g++)
        {
            var group = mesh.Groups[g];
            if (group.Role == MeshRole.Render) continue;
            var (vertices, indices) = Triangles(mesh, group, diagnostics);
            if (indices.Length == 0) continue;
            var extras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (group.Role == MeshRole.Shot) extras["noz_shot"] = "1";
            else extras["noz_collision"] = MeshFile.KindName(group.Kind);
            // A `both` part's collision node is named apart from its render node.
            var partName = PartName(group, name, g);
            nodes.Add(Node(group.Role == MeshRole.Both ? "collision_" + partName : partName, extras, vertices, indices, 0));
        }

        var lights = new List<LevelLight>();
        foreach (var light in mesh.Lights)
            lights.Add(new LevelLight
            {
                Type = LevelLightType.Point,
                Position = light.Position,
                Color = light.Color,
                Radius = MathF.Max(light.Radius, 0.1f),
                Intensity = MathF.Max(light.Intensity, 0f),
                Flicker = Math.Clamp(light.Flicker, 0f, 1f),
                SpotCosInner = -1f,
                SpotCosOuter = -2f,
            });

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var node in nodes)
            foreach (var v in node.Vertices ?? [])
            {
                min = Vector3.Min(min, v.Position);
                max = Vector3.Max(max, v.Position);
            }
        if (min.X > max.X) min = max = Vector3.Zero;
        var piece = new ScenePiece
        {
            Name = name,
            Library = source,
            Nodes = nodes,
            Lights = lights,
            Entities = [],
            Effects = MeshFile.BuildEffects(mesh, null),
            BoundsMin = min,
            BoundsMax = max,
        };
        return new ScenePieceLibrary { Source = source, Piece = piece, Dependencies = MeshDependencies(source) };
    }

    // cloth3d.hlsli moves a vertex by at most 0.036 of its drop along the normal and 0.013 across.
    private const float ClothSwing = 0.04f;

    private static string PartName(MeshFaceGroup group, string mesh, int index) =>
        group.Part ?? (index == 0 ? mesh : $"{mesh}_{index}");

    private static ImportedSceneNode Node(string name, Dictionary<string, string> extras, MeshVertex3D[] vertices, uint[] indices, int sampled) => new()
    {
        Name = name,
        World = Matrix4x4.Identity,
        Extras = extras,
        Vertices = vertices,
        Indices = indices,
        SharedTextureVertices = sampled,
    };

    private static Vector4 ToVector(Color32 c) => new(c.R / 255f, c.G / 255f, c.B / 255f, 1f);

    // A part's faces as triangles over its own vertices (positions only), triangulated as the
    // importer does.
    private static (MeshVertex3D[] Vertices, uint[] Indices) Triangles(MeshFile mesh, MeshFaceGroup group, List<MeshDiagnostic> diagnostics)
    {
        var single = mesh.Copy();
        var copy = group.CloneShallow();
        copy.Role = MeshRole.Render;
        copy.Emission = 0f;
        single.Groups = [copy];
        single.Sockets = [];
        single.SharpEdges = [];
        var imported = MeshImporter.Import(single, null, group.Part ?? "", diagnostics);
        return (imported.Vertices, imported.Indices);
    }
}
