//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level piece: a static .mesh (ScenePieceLibrary.Mesh.cs) as scene nodes in its own space (Y
//  up, metres): render parts, collision (`noz_collision`), shot-only parts (`noz_shot`), its
//  lamps (engine lights), its effects and the entity assets it places. A native level (LevelDocument)
//  places pieces by instance: LevelAssembly moves each node into the level with the instance's
//  matrix. The nodes keep their CPU triangles (the editor's preview, ray hits and picking).
//
//  Parsed pieces are kept per file and the write times of what it reads, so a level that places
//  a piece a hundred times reads the file once; a changed file (or its palette, its variant
//  parent) is read again.
//

using System.Collections.Concurrent;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class ScenePiece
{
    public required string Name { get; init; }
    public required string Library { get; init; }
    public required IReadOnlyList<ImportedSceneNode> Nodes { get; init; }
    public required IReadOnlyList<LevelLight> Lights { get; init; }
    public required IReadOnlyList<LevelEntityRecord> Entities { get; init; }
    // The effects it carries (a .mesh's `effects`, its model space): a level plays them at each placement.
    public IReadOnlyList<MeshEffect> Effects { get; init; } = [];
    public Vector3 BoundsMin { get; init; }
    public Vector3 BoundsMax { get; init; }

    public int RenderTriangles => Nodes.Where(n => n.Indices != null && !n.Extras.ContainsKey("noz_collision") && !n.Extras.ContainsKey("noz_shot"))
        .Sum(n => n.Indices!.Length / 3);
}

public sealed partial class ScenePieceLibrary
{
    private static readonly ConcurrentDictionary<string, ScenePieceLibrary> Parsed = new(StringComparer.OrdinalIgnoreCase);

    public required string Source { get; init; }
    // The file's one piece (a .mesh is one piece, named after the file).
    public required ScenePiece Piece { get; init; }
    public required IReadOnlyList<string> Dependencies { get; init; }

    // A piece file (any thread): a static .mesh; anything else throws.
    public static ScenePieceLibrary Load(string source)
    {
        if (!IsMesh(source))
            throw new InvalidDataException($"{source}: a level piece is a static .mesh");
        return LoadMesh(source);
    }

    public static IReadOnlyList<ScenePieceLibrary> LoadMany(IReadOnlyList<string> sources, CancellationToken cancellationToken = default)
    {
        var result = new ScenePieceLibrary[sources.Count];
        for (var i = 0; i < sources.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result[i] = Load(sources[i]);
        }
        return result;
    }

    // A piece read now (a .mesh is always current: read here when it isn't parsed yet; a file
    // that doesn't read throws); null for a file that is no piece (the background load reports it).
    public static ScenePieceLibrary? TryLoadCached(string source) => IsMesh(source) ? LoadMesh(source) : null;
}
