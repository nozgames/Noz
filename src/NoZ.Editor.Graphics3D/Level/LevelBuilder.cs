//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Builds a Level3D asset from world-space scene nodes: the native .level's (LevelDocument,
//  nodes from kit pieces placed by instance, LevelAssembly). Any thread; it touches no editor
//  state (the caller reads the .meta and editor.cfg it needs: NavConfig, EntityKinds, LevelMarkerKinds).
//
//  The collection rules (BuildCollectionRules): nodes carry their role in extras (noz_collision =
//  kind, noz_shot), collision merges into one part per kind (MergeCollision), entities resolve
//  from their asset's .meta (ResolveEntities), the navigation mesh is baked (LevelNavBake) and the
//  shot mesh written (LevelShotMesh); a drawn node marked `noshot` stops no shot and one marked
//  `noshadow` casts no sun shadow (StopsNoShots, CastsNoShadow). The shadow casters are sorted
//  into chunks (SortIntoShadowChunks), the ones that move (LiveShadowExtra) into their own live
//  chunks after the static ones. Output is deterministic: the same nodes in the same order
//  give the same bytes.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// What an import reports (the log line, the inspector).
public sealed record LevelBuildStats(int RenderTriangles, int RenderObjects, int NoShadowTriangles, int ShadowChunks,
    int CollisionTriangles, int CollisionObjects, int Markers, int Lights, bool Environment,
    bool CollectionRules = false, int Entities = 0, int NavPolys = -1, string? Shot = null)
{
    public int PaletteVertices { get; init; }     // colored from a shared texture (noz_texture)
    public int LiveShadowTriangles { get; init; }       // casters that move (wind cloth), cast every frame
    public string? Baked { get; init; }                 // the level's baked light, null: none
    public int Effects { get; init; }                   // the placed meshes' effects

    public override string ToString() =>
        $"{RenderTriangles:N0} render triangles ({(RenderObjects >= 0 ? $"{RenderObjects} objects, " : "")}{NoShadowTriangles:N0} triangles cast no shadow, " +
        $"{ShadowChunks} shadow chunks{(LiveShadowTriangles > 0 ? $", {LiveShadowTriangles:N0} triangles cast live" : "")}), {CollisionTriangles:N0} collision triangles ({CollisionObjects} objects), {Markers} markers, " +
        $"{Lights} lights{(Effects > 0 ? $", {Effects} effects" : "")}{(Environment ? ", environment" : "")}" +
        (CollectionRules ? $", collection rules: {Entities} entities, navmesh {NavPolys} polygons" : "") +
        (Shot != null ? $", {Shot}" : "") +
        (PaletteVertices > 0 ? $", {PaletteVertices:N0} vertices colored from a shared texture" : "") +
        (Baked != null ? $", {Baked}" : "");
}

public sealed record LevelBuildResult(byte[] Bytes, LevelBuildStats Stats);

public static class LevelBuilder
{
    // `noshadow` (a part role, or a name prefix / property): drawn, but casts no sun shadow.
    public static bool CastsNoShadow(string name, IReadOnlyDictionary<string, string> extras) => Marked(name, extras, "noshadow");

    // A node whose surface moves in the vertex shader: how far its vertices swing at most (m). It
    // casts live (LevelShadowChunk.Live), from bounds grown by that.
    public const string LiveShadowExtra = "noz_live_shadow";

    // A drawn node that doesn't stop shots: `noshot`. `noshadow` alone doesn't mean it: a floor needs no
    // shadow and stops every shot.
    public static bool StopsNoShots(string name, IReadOnlyDictionary<string, string> extras) => Marked(name, extras, "noshot");

    // The tag as a property (anything but empty, 0 or false), or as the name's prefix (the whole
    // name, or followed by a non-letter: `noshot`, `noshot.001`, not `noshotgun`).
    private static bool Marked(string name, IReadOnlyDictionary<string, string> extras, string tag)
    {
        if (extras.TryGetValue(tag, out var value) && value is not ("" or "0" or "false" or "False"))
            return true;
        return name.Equals(tag, StringComparison.OrdinalIgnoreCase) ||
               (name.Length > tag.Length && name.StartsWith(tag, StringComparison.OrdinalIgnoreCase) && !char.IsLetter(name[tag.Length]));
    }

    // ------------------------------------------------------------------ collection rules

    // nodes: world space, in a stable order (render, collision `noz_collision`, shot-only `noz_shot`,
    // empties with `noz_empty_type`); markers: more markers after the empties' (the native level's);
    // entities: placed entity assets (Library + ".meta" holds the [entity] section); markerKinds: the
    // project's described markers, checked against what was built (LevelMarkerKinds.Check).
    public static LevelBuildResult BuildCollectionRules(string name, IReadOnlyList<ImportedSceneNode> nodes,
        IReadOnlyList<LevelMarker>? extraMarkers, IReadOnlyList<LevelEntityRecord> entityRecords,
        LevelEnvironment environment, List<LevelLight> lights, LevelNavConfig navConfig, IReadOnlySet<string>? entityKinds,
        IReadOnlyList<LevelEffect>? effects = null,
        LevelMarkerKinds? markerKinds = null, LevelBakePack? light = null)
    {
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        var noShadowIndices = new List<uint>();
        var liveIndices = new List<uint>();
        var liveReach = 0f;
        var markers = new List<LevelMarker>();
        var pieces = new List<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)>();
        var shot = new LevelShotMesh();
        var boundsMin = new Vector3(float.MaxValue);
        var boundsMax = new Vector3(float.MinValue);
        int renderObjects = 0;

        foreach (var node in nodes)
        {
            if (node.Vertices == null || node.Indices == null)
            {
                if (node.Extras.TryGetValue("noz_empty_type", out var emptyType))
                    markers.Add(MakeMarker(node, emptyType));
                continue;
            }
            if (node.Indices.Length == 0)
                continue;
            if (node.Extras.TryGetValue("noz_collision", out var kindName))
            {
                pieces.Add((ParseCollisionKind(kindName, node.Name), node.Vertices.Select(v => v.Position).ToArray(), node.Indices));
            }
            else if (node.Extras.ContainsKey("noz_shot"))
            {
                shot.Add(node.Vertices.Select(v => v.Position).ToArray(), node.Indices);
                continue;       // not drawn; not in the bounds
            }
            else
            {
                if (!StopsNoShots(node.Name, node.Extras))
                    shot.Add(node.Vertices.Select(v => v.Position).ToArray(), node.Indices);
                var start = (uint)vertices.Count;
                vertices.AddRange(node.Vertices);
                var target = indices;
                if (CastsNoShadow(node.Name, node.Extras)) target = noShadowIndices;
                else if (node.Extras.TryGetValue(LiveShadowExtra, out var reach))
                {
                    target = liveIndices;
                    liveReach = MathF.Max(liveReach, float.Parse(reach, System.Globalization.CultureInfo.InvariantCulture));
                }
                foreach (var index in node.Indices)
                    target.Add(start + index);
                renderObjects++;
            }
            foreach (var v in node.Vertices)
            {
                boundsMin = Vector3.Min(boundsMin, v.Position);
                boundsMax = Vector3.Max(boundsMax, v.Position);
            }
        }
        if (extraMarkers != null)
            markers.AddRange(extraMarkers);
        if (vertices.Count == 0 && pieces.Count == 0)
            throw new InvalidDataException($"{name}: the level has no geometry.");
        if (pieces.Count == 0)
            Log.Warning($"{name}: the `collision` collection has no mesh: the level has no collision.");

        var collision = MergeCollision(pieces);
        var entities = ResolveEntities(name, entityRecords, entityKinds);
        NavMesh? nav = null;
        var navPolys = 0;
        var level = collision.Count > 0 ? LevelNavBake.Geometry(collision, entities, markers, navConfig) : null;
        if (level != null && NavBake.Build(level, navConfig.Settings, out var baked))
        {
            nav = baked;
            navPolys = baked.PolyCount;
        }
        else
            Log.Warning($"{name}: no navigation mesh (nothing to walk on).");
        if (markerKinds is { Kinds.Count: > 0 })
        {
            // What is solid to them: what stops a shot (the drawn surfaces), and the collision.
            var solids = new List<(IReadOnlyList<Vector3> Positions, IReadOnlyList<uint> Indices)> { (shot.Positions, shot.Indices) };
            solids.AddRange(collision.Where(p => p.Kind == LevelCollisionKind.Solid).Select(p => ((IReadOnlyList<Vector3>)p.Positions, (IReadOnlyList<uint>)p.Indices)));
            foreach (var problem in markerKinds.Check(markers, nav, solids, entities))
                Log.Warning($"{name}: {problem}");
        }

        var chunks = SortIntoShadowChunks(vertices, indices);
        AddLiveShadowChunks(vertices, indices, chunks, liveIndices, liveReach);
        indices.AddRange(noShadowIndices);
        var bytes = new MemoryStream();
        try
        {
            Level3D.Write(bytes, vertices, indices, collision, markers, boundsMin, boundsMax, environment, lights, chunks,
                LevelFlags.CollisionCollection, entities, nav, shot.Positions, shot.Indices, effects, light?.Light, light?.Source ?? 0, LevelImportCode.Hash);
        }
        finally
        {
            nav?.Free();
        }

        var stats = new LevelBuildStats(indices.Count / 3, renderObjects, noShadowIndices.Count / 3, chunks.Count, collision.Sum(p => p.TriangleCount),
            pieces.Count, markers.Count, lights.Count, environment.Enabled, true, entities.Count, navPolys, shot.ToString()) { PaletteVertices = nodes.Sum(n => n.SharedTextureVertices), Effects = effects?.Count ?? 0, LiveShadowTriangles = liveIndices.Count / 3, Baked = light?.ToString() };
        return new LevelBuildResult(bytes.ToArray(), stats);
    }

    public static LevelCollisionKind ParseCollisionKind(string text, string node) => text.ToLowerInvariant() switch
    {
        "solid" => LevelCollisionKind.Solid,
        "clip" => LevelCollisionKind.Clip,
        "playerclip" => LevelCollisionKind.PlayerClip,
        "monsterclip" => LevelCollisionKind.MonsterClip,
        "slideclip" => LevelCollisionKind.SlideClip,
        _ => throw new InvalidDataException($"{node}: unknown collision kind '{text}'."),
    };

    // One part per kind, in kind order: the closed, outward pieces together (the part stays
    // closed: pieces weld apart), the open and inverted ones in a second part.
    public static List<LevelCollisionPart> MergeCollision(IReadOnlyList<(LevelCollisionKind Kind, Vector3[] Positions, uint[] Indices)> pieces)
    {
        var parts = new List<LevelCollisionPart>();
        foreach (var kind in Enum.GetValues<LevelCollisionKind>())
        {
            var closed = new List<(Vector3[] Positions, uint[] Indices)>();
            var rest = new List<(Vector3[] Positions, uint[] Indices)>();
            foreach (var piece in pieces)
            {
                if (piece.Kind != kind) continue;
                var mesh = CollisionMesh.Build(piece.Positions, piece.Indices, Matrix4x4.Identity);
                var solid = mesh.IsClosed && !mesh.IsInverted;
                mesh.Free();
                (solid ? closed : rest).Add((piece.Positions, piece.Indices));
            }
            foreach (var group in new[] { closed, rest })
            {
                if (group.Count == 0) continue;
                var positions = new List<Vector3>();
                var merged = new List<uint>();
                var starts = new List<int>();
                foreach (var (p, i) in group)
                {
                    starts.Add(merged.Count / 3);
                    var offset = (uint)positions.Count;
                    positions.AddRange(p);
                    foreach (var index in i) merged.Add(offset + index);
                }
                parts.Add(new LevelCollisionPart
                {
                    Kind = kind,
                    Positions = positions.ToArray(),
                    Indices = merged.ToArray(),
                    PieceFirstTriangle = starts.Count > 1 ? starts.ToArray() : null,
                });
            }
        }
        return parts;
    }

    // The navigation settings: the level .meta's [navigation] over the project's (editor.cfg).
    public static LevelNavConfig NavConfig(string metaPath, EditorConfig? project)
    {
        var meta = PropertySet.LoadFile(metaPath);
        return LevelNavConfig.Read(key =>
        {
            var own = meta?.GetString("navigation", key, "");
            if (!string.IsNullOrWhiteSpace(own)) return own;
            var shared = project?.GetString("navigation", key, "");
            return string.IsNullOrWhiteSpace(shared) ? null : shared;
        });
    }

    // editor.cfg [entities] kinds (empty: any kind goes without a warning).
    public static HashSet<string> EntityKinds(EditorConfig? project)
    {
        var known = project?.GetString("entities", "kinds", "") ?? "";
        return known.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    // Each placed entity asset: its meta's kind, boxes and properties, the instance's transform.
    public static List<LevelEntity> ResolveEntities(string name, IReadOnlyList<LevelEntityRecord> records, IReadOnlySet<string>? kinds)
    {
        var entities = new List<LevelEntity>();
        foreach (var record in records)
        {
            var meta = EntityMeta.LoadFile(record.Library + ".meta");
            if (meta == null)
            {
                Log.Warning($"{name}: {record.Name}: {record.Library}.meta has no [entity] section; skipped.");
                continue;
            }
            if (meta.Kind.Length == 0)
            {
                Log.Warning($"{name}: {record.Name}: entity asset {record.Asset} has no kind; skipped.");
                continue;
            }
            if (kinds is { Count: > 0 } && !kinds.Contains(meta.Kind))
                Log.Warning($"{name}: {record.Name}: entity kind '{meta.Kind}' ({record.Asset}) isn't in editor.cfg [entities] kinds; the game may skip it.");
            if (!Matrix4x4.Decompose(record.Matrix, out var scale, out var rotation, out var translation))
            {
                Log.Warning($"{name}: {record.Name}: its transform can't be decomposed (sheared?); skipped.");
                continue;
            }
            var largest = MathF.Max(scale.X, MathF.Max(scale.Y, scale.Z));
            var smallest = MathF.Min(scale.X, MathF.Min(scale.Y, scale.Z));
            if (smallest <= 0f)
            {
                Log.Warning($"{name}: {record.Name}: zero or mirrored scale {scale}; skipped.");
                continue;
            }
            if (largest - smallest > largest * 1e-3f)
                Log.Warning($"{name}: {record.Name}: non-uniform scale {scale.X:0.###} {scale.Y:0.###} {scale.Z:0.###}; the game scales {record.Asset} and its boxes uniformly (by the mean).");
            entities.Add(new LevelEntity
            {
                Kind = meta.Kind,
                Asset = record.Asset,
                Position = translation,
                Rotation = Quaternion.Normalize(rotation),
                Scale = scale,
                Properties = meta.MergeProperties(record.Properties),
                Boxes = meta.LevelBoxes(),
            });
        }
        return entities;
    }

    // Reorders the shadow-casting triangles by area (a grid on the ground, by triangle center,
    // cells at least ShadowChunkMeters and at most ShadowChunkGrid per side) so a shadow
    // cascade can skip the cells it doesn't reach. Returns the chunks in index order; within a
    // row of cells they are consecutive, so neighbours merge into one draw.
    public const float ShadowChunkMeters = 16f;
    public const int ShadowChunkGrid = 16;

    public static List<LevelShadowChunk> SortIntoShadowChunks(IReadOnlyList<MeshVertex3D> vertices, List<uint> indices)
    {
        var chunks = new List<LevelShadowChunk>();
        var triangles = indices.Count / 3;
        if (triangles == 0)
            return chunks;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        var centers = new Vector2[triangles];
        for (var t = 0; t < triangles; t++)
        {
            var c = (vertices[(int)indices[t * 3]].Position + vertices[(int)indices[t * 3 + 1]].Position + vertices[(int)indices[t * 3 + 2]].Position) / 3f;
            centers[t] = new Vector2(c.X, c.Z);
            min = Vector2.Min(min, centers[t]);
            max = Vector2.Max(max, centers[t]);
        }
        var extent = max - min;
        var cell = MathF.Max(ShadowChunkMeters, MathF.Max(extent.X, extent.Y) / ShadowChunkGrid);
        var columns = Math.Max(1, (int)MathF.Ceiling(extent.X / cell + 1e-4f));
        int CellOf(int t)
        {
            var x = Math.Clamp((int)((centers[t].X - min.X) / cell), 0, columns - 1);
            var z = Math.Max(0, (int)((centers[t].Y - min.Y) / cell));
            return z * columns + x;
        }
        var order = Enumerable.Range(0, triangles).OrderBy(CellOf).ToArray();
        var sorted = new List<uint>(indices.Count);
        var current = -1;
        foreach (var t in order)
        {
            var id = CellOf(t);
            if (id != current)
            {
                current = id;
                chunks.Add(new LevelShadowChunk { FirstIndex = sorted.Count, BoundsMin = new Vector3(float.MaxValue), BoundsMax = new Vector3(float.MinValue) });
            }
            var chunk = chunks[^1];
            for (var k = 0; k < 3; k++)
            {
                var index = indices[t * 3 + k];
                sorted.Add(index);
                chunk.BoundsMin = Vector3.Min(chunk.BoundsMin, vertices[(int)index].Position);
                chunk.BoundsMax = Vector3.Max(chunk.BoundsMax, vertices[(int)index].Position);
            }
            chunk.IndexCount += 3;
            chunks[^1] = chunk;
        }
        indices.Clear();
        indices.AddRange(sorted);
        return chunks;
    }

    // The live casters after the static ones: chunks of their own, by area too, their bounds grown
    // by how far the surface swings.
    public static void AddLiveShadowChunks(IReadOnlyList<MeshVertex3D> vertices, List<uint> indices, List<LevelShadowChunk> chunks,
        List<uint> liveIndices, float reach)
    {
        foreach (var chunk in SortIntoShadowChunks(vertices, liveIndices))
            chunks.Add(chunk with
            {
                FirstIndex = indices.Count + chunk.FirstIndex,
                BoundsMin = chunk.BoundsMin - new Vector3(reach),
                BoundsMax = chunk.BoundsMax + new Vector3(reach),
                Live = true,
            });
        indices.AddRange(liveIndices);
    }

    // An empty (a node with noz_empty_type) as a marker: its box is its display size times its
    // scale; its custom properties (but noz_*) as sorted "key=value" lines.
    public static LevelMarker MakeMarker(ImportedSceneNode node, string emptyType)
    {
        Matrix4x4.Decompose(node.World, out var scale, out var rotation, out var translation);
        var size = node.Extras.TryGetValue("noz_empty_size", out var text) &&
                   float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 1f;
        rotation = Quaternion.Normalize(rotation);
        return new LevelMarker
        {
            Name = node.Name,
            EmptyType = emptyType,
            Position = translation,
            Rotation = rotation,
            HalfExtents = scale * size,
            Yaw = LevelMarker.YawFromRotation(rotation),
            Properties = MarkerProperties(node.Extras),
        };
    }

    public static string MarkerProperties(IEnumerable<KeyValuePair<string, string>> properties) => string.Join('\n', properties
        .Where(e => !e.Key.StartsWith("noz_", StringComparison.OrdinalIgnoreCase))
        .OrderBy(e => e.Key, StringComparer.Ordinal)
        .Select(e => $"{e.Key}={e.Value}"));
}
