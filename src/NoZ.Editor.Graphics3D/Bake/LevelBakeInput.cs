//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A .level as the light bake reads it (BakeScene): the drawn nodes the import would write, in its
//  order, the lamps that are part of the level (its `light`s and the ones its pieces carry), the
//  sun's direction and the sky's shape from its environment, and where players can walk (its
//  navigation mesh), which decides how fine the light is and where probes stand.
//
//  Left out, so that changing it never makes a bake stale: markers, entities (doors, kegs,
//  braziers: they move or go away, and are lit by the probes) and their lights, effects, and every
//  environment key that only scales or grades (BakeLook). What players walk on counts by the
//  collision it is made from (WalkableKey).
//
//  Cloth in the wind (`wind_cloth`) neither blocks light nor has texels: probes light it. Anything
//  else marked noshadow (grass, small decor) has texels and blocks nothing.
//

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelBakeInput
{
    public required string Path;
    public required BakeScene Scene;
    public required LevelEnvironment Environment;
    public List<LevelLight> Lights = [];
    public BakeLook Look;       // the environment's part and its bake_* keys
    public List<string> Warnings = [];

    // pieces: a piece's node vertices as the import has them, in world space.
    public static LevelBakeInput Load(string path, EditorConfig? project, CancellationToken token = default)
    {
        var level = LevelDocument.Read(path);
        var sources = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var obj in level.All)
            if (obj.Kind == LevelObjectKind.Mesh && !sources.ContainsKey(obj.Asset))
                sources[obj.Asset] = LevelDocument.FindPieceSource(obj.Asset);
        var files = sources.Values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var loaded = ScenePieceLibrary.LoadMany(files, token);
        var libraries = new Dictionary<string, ScenePieceLibrary>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < files.Count; i++) libraries[files[i]] = loaded[i];
        var assembly = LevelAssembly.Assemble(level,
            obj => sources.GetValueOrDefault(obj.Asset) is { } file ? libraries[file].Piece : null, LevelDocument.FindEntitySource);
        var input = FromAssembly(path, assembly, LevelBuilder.NavConfig(path + ".meta", project));
        LevelBakeKeys.Read(ref input.Look, level);
        return input;
    }

    public static LevelBakeInput FromAssembly(string path, LevelAssemblyResult assembly, LevelNavConfig nav)
    {
        var builder = new BakeSceneBuilder();
        var collision = new List<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)>();
        foreach (var node in assembly.Nodes)
        {
            if (node.Vertices == null || node.Indices == null || node.Indices.Length == 0) continue;
            if (node.Extras.TryGetValue("noz_collision", out var kind))
            {
                collision.Add((LevelBuilder.ParseCollisionKind(kind, node.Name), node.Vertices.Select(v => v.Position).ToArray(), node.Indices));
                continue;
            }
            if (node.Extras.ContainsKey("noz_shot")) continue;
            var count = node.Vertices.Length;
            var positions = new Vector3[count];
            var normals = new Vector3[count];
            var colors = new Vector3[count];
            var emission = new float[count];
            for (var i = 0; i < count; i++)
            {
                var v = node.Vertices[i];
                positions[i] = v.Position;
                normals[i] = v.Normal;
                colors[i] = new Vector3(v.Color0.X, v.Color0.Y, v.Color0.Z);
                emission[i] = v.EmissionStrength;
            }
            var cloth = node.Vertices[0].TexCoord0.Y == -65536f;
            var instance = builder.Add(node.Name, positions, normals, colors, emission, node.Indices,
                !cloth && !LevelBuilder.CastsNoShadow(node.Name, node.Extras), cloth ? BakeReceive.Probes : BakeReceive.Texels);
            instance.Key = InstanceKey(positions, normals, node.Indices, instance);
        }
        foreach (var light in assembly.Lights)
            builder.Lamp(light.Position, light.Radius, light.Color * light.Intensity);
        var scene = builder.Build();
        var e = assembly.Environment;
        if (e.Enabled)
        {
            if (e.SunIntensity > 0f) scene.SunDirection = e.SunDirection;
            scene.SunAngularRadius = Math.Clamp(e.SunSize, 0.5f, 5f) * MathF.PI / 180f;
            scene.SkyHorizon = e.SkyHorizon;
            scene.SkyZenith = e.SkyZenith;
            scene.SkyCurve = e.SkyCurve;
            scene.Ground = Vector3.Min(BakeScene.Linear(e.AmbientDown) / Vector3.Max(BakeScene.Linear(e.AmbientUp), new Vector3(1e-3f)), Vector3.One);
        }
        scene.Walkable = Walkable(collision, nav);
        scene.Key = SceneKey(scene, WalkableKey(collision, nav));
        return new LevelBakeInput { Path = path, Scene = scene, Environment = e, Lights = assembly.Lights, Look = LevelBake.Look(e), Warnings = assembly.Warnings };
    }

    private static ulong InstanceKey(Vector3[] positions, Vector3[] normals, uint[] indices, BakeInstance instance)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes<Vector3>(positions));
        hash.AppendData(MemoryMarshal.AsBytes<Vector3>(normals));
        hash.AppendData(MemoryMarshal.AsBytes<uint>(indices));
        hash.AppendData([instance.Casts ? (byte)1 : (byte)0, (byte)instance.Receive]);
        return BinaryPrimitives.ReadUInt64LittleEndian(hash.GetHashAndReset());
    }

    // What the walkable area is made from, not the area: the collision the navigation mesh is baked
    // from and its settings, bit for bit as the pieces above. The area itself goes through a great
    // deal of arithmetic, and any rounding of it has an edge a last bit can fall off; this has none.
    // So a wall only players never feel (an invisible box made taller) can make a bake stale too.
    private static byte[] WalkableKey(List<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)> collision, in LevelNavConfig nav)
    {
        var pieces = new List<(ulong, ulong)>();
        foreach (var (kind, positions, indices) in collision)
        {
            var bit = LevelNavConfig.KindBit(kind);
            if ((nav.BakeKinds & bit) == 0) continue;
            using var own = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            own.AppendData([(nav.WalkableKinds & bit) != 0 ? (byte)1 : (byte)0]);
            own.AppendData(MemoryMarshal.AsBytes<Vector3>(positions));
            own.AppendData(MemoryMarshal.AsBytes<uint>(indices));
            var key = own.GetHashAndReset();
            pieces.Add((BinaryPrimitives.ReadUInt64LittleEndian(key), BinaryPrimitives.ReadUInt64LittleEndian(key.AsSpan(8))));
        }
        pieces.Sort();
        var s = nav.Settings;       // not AgentMaxDrop: Walkable takes no drops
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes<(ulong, ulong)>(pieces.ToArray()));
        hash.AppendData(MemoryMarshal.AsBytes<float>([s.AgentRadius, s.AgentHeight, s.AgentClimb, s.AgentMaxSlope, s.CellSize, s.CellHeight, s.MinRegionArea]));
        return hash.GetHashAndReset();
    }

    // Everything that changes the result, and nothing else. The pieces count in any order.
    private static byte[] SceneKey(BakeScene scene, byte[] walkable)
    {
        var pieces = new List<(ulong, ulong)>();
        foreach (var i in scene.Instances)
        {
            using var own = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            own.AppendData(MemoryMarshal.AsBytes(scene.Color.AsSpan(i.FirstVertex, i.VertexCount)));
            own.AppendData(MemoryMarshal.AsBytes(scene.Emission.AsSpan(i.FirstVertex, i.VertexCount)));
            pieces.Add((i.Key, BinaryPrimitives.ReadUInt64LittleEndian(own.GetHashAndReset())));
        }
        pieces.Sort();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(MemoryMarshal.AsBytes<(ulong, ulong)>(pieces.ToArray()));
        hash.AppendData(MemoryMarshal.AsBytes<float>(scene.Lamps
            .Select(l => new[] { l.Position.X, l.Position.Y, l.Position.Z, l.Radius, l.Color.X, l.Color.Y, l.Color.Z })
            .OrderBy(l => l[0]).ThenBy(l => l[1]).ThenBy(l => l[2]).ThenBy(l => l[3]).SelectMany(l => l).ToArray()));
        Vector3[] sky = [scene.SunDirection, new(scene.SunAngularRadius, scene.SkyCurve, 0), scene.SkyHorizon, scene.SkyZenith, scene.Ground];
        hash.AppendData(MemoryMarshal.AsBytes<Vector3>(sky));
        hash.AppendData(walkable);
        hash.AppendData(BitConverter.GetBytes(LightBaker.Version));
        return hash.GetHashAndReset();
    }

    // Points about a metre apart on the floors that join up to the largest one.
    // Points a metre or less apart on the floors that can be walked, by themselves of some size.
    internal static Vector3[] Walkable(IReadOnlyList<ImportedSceneNode> nodes, in LevelNavConfig nav)
    {
        var collision = new List<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)>();
        foreach (var node in nodes)
            if (node.Vertices != null && node.Indices is { Length: > 0 } && node.Extras.TryGetValue("noz_collision", out var kind))
                collision.Add((LevelBuilder.ParseCollisionKind(kind, node.Name), node.Vertices.Select(v => v.Position).ToArray(), node.Indices));
        return Walkable(collision, nav);
    }

    private static unsafe Vector3[] Walkable(List<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)> collision, LevelNavConfig config)
    {
        if (collision.Count == 0) return [];
        config.Settings.AgentMaxDrop = 0f;
        if (!NavBake.Build(LevelNavBake.Geometry(LevelBuilder.MergeCollision(collision), [], config), config.Settings, out var nav)) return [];
        try
        {
            var area = new Dictionary<int, float>();
            foreach (var poly in nav.PolySpan) area[poly.Island] = area.GetValueOrDefault(poly.Island) + poly.Area;
            var largest = area.Values.DefaultIfEmpty().Max();
            var seen = new HashSet<(int, int, int)>();
            var points = new List<Vector3>();
            for (var i = 0; i < nav.PolyCount; i++)
            {
                // Tops of walls and crates are islands of their own: only floors of some size count.
                if (area[nav.Polys[i].Island] < MathF.Min(largest * 0.1f, 25f)) continue;
                var corners = nav.PolyVertices(i);
                for (var k = 1; k + 1 < corners.Length; k++)
                {
                    Vector3 a = corners[0], b = corners[k], c = corners[k + 1];
                    var steps = Math.Max(1, (int)MathF.Ceiling(MathF.Max((b - a).Length(), MathF.Max((c - a).Length(), (c - b).Length()))));
                    for (var u = 0; u <= steps; u++)
                        for (var v = 0; v <= steps - u; v++)
                        {
                            var p = a + (b - a) * (u / (float)steps) + (c - a) * (v / (float)steps);
                            if (seen.Add(((int)MathF.Round(p.X), (int)MathF.Round(p.Y), (int)MathF.Round(p.Z)))) points.Add(p);
                        }
                }
            }
            return points.ToArray();
        }
        finally
        {
            nav.Free();
        }
    }
}
