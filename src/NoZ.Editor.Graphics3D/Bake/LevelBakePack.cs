//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The import's part of a level's baked light: `<level>.lighting` put into the level asset
//  (LevelBakedLight, docs/BakedLight.md "What the import does"). The bake's layers are put
//  together under the level's environment and its bake_* keys, the pieces that moved or are new
//  since get their light from the probes, and every drawn vertex gets its place in the light
//  texture. Never bakes: no file, no baked light.
//

using System.Buffers.Binary;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelBakePack
{
    public LevelBakedLight? Light;      // null: left out
    public required LevelBakeState State;
    public required ulong Source;       // SourceId: the asset says which file it was made with, its light in it or not
    public int Plain;       // pieces lit from the probes

    public override string ToString() => Light == null ? "its lighting file left out" : FormattableString.Invariant($"baked light {Light.Width} x {Light.Height}{(State == LevelBakeState.Stale ? $" (stale: {Plain} piece(s) lit from its probes)" : "")}");

    // The lighting file beside a level, and the assembly's drawn nodes split where two charts meet, with
    // their places in the light texture. null: there is none. One that can't be read: no Light (warned).
    public static LevelBakePack? Load(string path, LevelFile level, LevelAssemblyResult assembly, LevelNavConfig nav, CancellationToken token = default)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var source = SourceId(path);
        LevelBakeFile? file;
        try
        {
            file = LevelBakeFile.Load(path);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Log.Warning($"{name}: its lighting file is left out: {e.Message}");
            return new LevelBakePack { State = LevelBakeState.Unreadable, Source = source };
        }
        if (file == null) return null;

        var input = LevelBakeInput.FromAssembly(path, assembly, nav);
        LevelBakeKeys.Read(ref input.Look, level);
        LevelBakeFile.Fitted fitted;
        try
        {
            fitted = file.Fit(input.Scene, token);
        }
        catch (InvalidDataException e)      // more surface than one light texture holds (BakeCharts)
        {
            Log.Warning($"{name}: its lighting file is left out: {e.Message}");
            return new LevelBakePack { State = LevelBakeState.Stale, Source = source };
        }
        if (fitted.State == LevelBakeState.Stale)
            Log.Warning(LevelBake.StaleText(name, file, input.Scene));
        var light = fitted.Light(file.Probes, input.Look);
        Place(assembly, input.Scene, light.Charts);
        var probes = light.Probes;
        return new LevelBakePack
        {
            State = fitted.State, Plain = fitted.Plain.Count, Source = source,
            Light = new LevelBakedLight
            {
                Width = light.Width, Height = light.Height, Scale = light.Scale, Light = light.Light, Mask = light.Mask,
                LampChannel = Array.ConvertAll(light.LampChannel, c => (sbyte)c),
                Origin = probes.Origin, Spacing = probes.Spacing, X = probes.X, Y = probes.Y, Z = probes.Z,
                Valid = probes.Valid, Offset = probes.Offset, Cube = light.ProbeLight, ProbeMask = probes.Mask, Depth = probes.Depth,
                Source = source,
            },
        };
    }

    // The scene's instances are the assembly's drawn nodes in their order, its triangles theirs.
    private static void Place(LevelAssemblyResult assembly, BakeScene scene, BakeCharts charts)
    {
        var instance = 0;
        var place = new Dictionary<(uint, int), uint>();
        for (var n = 0; n < assembly.Nodes.Count; n++)
        {
            var node = assembly.Nodes[n];
            if (node.Vertices == null || node.Indices == null || node.Indices.Length == 0 ||
                node.Extras.ContainsKey("noz_collision") || node.Extras.ContainsKey("noz_shot"))
                continue;
            var of = scene.Instances[instance++];
            if (of.TriangleCount * 3 != node.Indices.Length)
                throw new InvalidDataException($"{node.Name}: the lighting file's pieces are not the level's");
            place.Clear();
            var vertices = new List<MeshVertex3D>(node.Vertices.Length * 2);
            var indices = new uint[node.Indices.Length];
            for (var i = 0; i < indices.Length; i++)
            {
                var chart = charts.TriangleChart[of.FirstTriangle + i / 3];
                var from = node.Indices[i];
                if (!place.TryGetValue((from, chart), out var to))
                {
                    place.Add((from, chart), to = (uint)vertices.Count);
                    var v = node.Vertices[from];
                    var at = chart < 0 ? Vector2.Zero : charts.AtlasCoordinate(charts.Charts[chart], v.Position) / new Vector2(charts.AtlasWidth, charts.AtlasHeight);
                    vertices.Add(new MeshVertex3D(v.Position, v.Normal, v.Tangent, v.TexCoord0, v.Color0, at, v.TexCoord2, v.EmissionStrength));
                }
                indices[i] = to;
            }
            assembly.Nodes[n] = new ImportedSceneNode
            {
                Name = node.Name, World = node.World, Extras = node.Extras, Vertices = vertices.ToArray(), Indices = indices, SharedTextureVertices = node.SharedTextureVertices,
            };
        }
    }

    // ---- is the asset made with the bake that is there now ----
    // A lighting file put beside a level (or taken away) counts whatever its write time: the asset ends
    // with which one it was made with, one whose light was left out too: the same file again
    // changes nothing.

    public static ulong SourceId(string level)
    {
        var info = new FileInfo(LevelBakeFile.PathFor(level));
        return info.Exists ? (ulong)info.LastWriteTimeUtc.Ticks * 31 + (ulong)info.Length | 1 : 0;
    }

    public static bool HeldBy(string asset, ulong source)
    {
        try
        {
            using var stream = File.OpenRead(asset);
            Span<byte> head = stackalloc byte[12];     // signature, type, version, flags
            if (stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length) return false;
            if (BinaryPrimitives.ReadUInt16LittleEndian(head[8..]) < Level3D.BakedVersion) return source == 0;
            Span<byte> tail = stackalloc byte[8];
            stream.Seek(-8, SeekOrigin.End);
            stream.ReadExactly(tail);
            return BinaryPrimitives.ReadUInt64LittleEndian(tail) == source;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
