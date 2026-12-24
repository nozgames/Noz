//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's navigation mesh from its Level3D data alone (no collision world): what the editor
//  bakes at import for a level built with collection rules (LevelFlags.CollisionCollection) and
//  saves in the asset, and what a test bakes again at run time to check the saved one.
//
//  The geometry is what NavBakeGeometry.FromCollisionWorld makes of the same collision, object
//  by object: each piece of a collision part whose kind is baked is laid as a solid when it is
//  closed and faces outward (filled from its lowest face to its highest in each column), as
//  loose triangles otherwise, walkable when its kind is. A part of one piece (an old level's
//  object) gives the very triangles the collision world holds for it, in the same order.
//
//  Entities aren't in the geometry (a keg blows, a brazier topples): each entity's footprint
//  (its boxes' world bounds grown by the agent radius) is an area, id = its index + 1, so it has
//  polygons of its own (NavPoly.AreaId) that the game blocks while the entity stands there. One
//  with the property nav=none (a pot: nobody walks round it) has none.
//  So has the box of each marker that closes the floor some of the time (area_markers: a gate),
//  in the markers' order after the entities (MarkerArea): without one, the game could only
//  block the whole polygons the gate touches, which reach far into the room.
//
//  Settings are data (LevelNavConfig): the project's editor.cfg [navigation] section, a level's
//  .meta [navigation] over it. Keys: agent_radius, agent_height, agent_climb, agent_max_slope,
//  cell_size, cell_height, min_region_area, agent_max_drop (NavBakeSettings, meters and
//  degrees), bake_kinds and walkable_kinds (collision kinds: solid clip playerclip monsterclip slideclip),
//  area_markers (what the names of the markers with an area begin with; none by default).
//

using System.Globalization;

namespace NoZ;

public struct LevelNavConfig
{
    public NavBakeSettings Settings;
    public uint BakeKinds;          // bit (1 << LevelCollisionKind) per kind laid in the bake
    public uint WalkableKinds;      // ... per kind whose tops are floor
    public string? AreaMarkers;     // markers whose names begin with this get an area of their own (null: none)

    public static uint KindBit(LevelCollisionKind kind) => 1u << (int)kind;

    public static LevelNavConfig Default => new()
    {
        Settings = NavBakeSettings.Default,
        BakeKinds = KindBit(LevelCollisionKind.Solid) | KindBit(LevelCollisionKind.Clip) | KindBit(LevelCollisionKind.MonsterClip),
        WalkableKinds = KindBit(LevelCollisionKind.Solid),
    };

    // value(key) returns the text of a key or null; later sources first (a level's .meta, then
    // the project's). Unknown words throw.
    public static LevelNavConfig Read(Func<string, string?> value)
    {
        var config = Default;
        ref var s = ref config.Settings;
        s.AgentRadius = Float(value, "agent_radius", s.AgentRadius);
        s.AgentHeight = Float(value, "agent_height", s.AgentHeight);
        s.AgentClimb = Float(value, "agent_climb", s.AgentClimb);
        s.AgentMaxSlope = Float(value, "agent_max_slope", s.AgentMaxSlope);
        s.CellSize = Float(value, "cell_size", s.CellSize);
        s.CellHeight = Float(value, "cell_height", s.CellHeight);
        s.MinRegionArea = Float(value, "min_region_area", s.MinRegionArea);
        s.AgentMaxDrop = Float(value, "agent_max_drop", s.AgentMaxDrop);
        config.BakeKinds = Kinds(value("bake_kinds"), config.BakeKinds);
        config.WalkableKinds = Kinds(value("walkable_kinds"), config.WalkableKinds);
        config.AreaMarkers = value("area_markers")?.Trim() is { Length: > 0 } prefix ? prefix : null;
        return config;
    }

    private static float Float(Func<string, string?> value, string key, float fallback)
    {
        var text = value(key);
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        if (!float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || !float.IsFinite(result))
            throw new FormatException($"[navigation] {key} = {text}: not a number.");
        return result;
    }

    public static uint Kinds(string? text, uint fallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        uint bits = 0;
        foreach (var word in text.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries))
            bits |= word.ToLowerInvariant() switch
            {
                "solid" => KindBit(LevelCollisionKind.Solid),
                "clip" => KindBit(LevelCollisionKind.Clip),
                "playerclip" => KindBit(LevelCollisionKind.PlayerClip),
                "monsterclip" => KindBit(LevelCollisionKind.MonsterClip),
                "slideclip" => KindBit(LevelCollisionKind.SlideClip),
                _ => throw new FormatException($"[navigation] unknown collision kind '{word}' (solid, clip, playerclip, monsterclip, slideclip)."),
            };
        return bits;
    }
}

public static class LevelNavBake
{
    public static NavBakeGeometry Geometry(Level3D level, in LevelNavConfig config) =>
        Geometry(level.Collision, level.Entities, level.Markers, config);

    public static NavBakeGeometry Geometry(IReadOnlyList<LevelCollisionPart> collision, IReadOnlyList<LevelEntity> entities,
        IReadOnlyList<LevelMarker> markers, in LevelNavConfig config)
    {
        var geometry = Geometry(collision, entities, config);
        AddMarkerAreas(geometry, markers, entities.Count, config);
        return geometry;
    }

    public static unsafe NavBakeGeometry Geometry(IReadOnlyList<LevelCollisionPart> collision, IReadOnlyList<LevelEntity> entities, in LevelNavConfig config)
    {
        var geometry = new NavBakeGeometry();
        foreach (var part in collision)
        {
            var bit = LevelNavConfig.KindBit(part.Kind);
            if ((config.BakeKinds & bit) == 0) continue;
            var walkable = (config.WalkableKinds & bit) != 0;
            for (var piece = 0; piece < part.PieceCount; piece++)
            {
                part.GetPiece(piece, out var first, out var count);
                if (count == 0) continue;
                var mesh = CollisionMesh.Build(part.Positions, part.Indices.AsSpan(first * 3, count * 3), System.Numerics.Matrix4x4.Identity);
                try
                {
                    if (mesh.IsEmpty) continue;
                    geometry.AddTriangles(mesh.TriangleSpan, mesh.IsClosed && !mesh.IsInverted, walkable);
                }
                finally
                {
                    mesh.Free();
                }
            }
        }
        AddEntityAreas(geometry, entities, config.Settings.AgentRadius);
        return geometry;
    }

    public static void AddEntityAreas(NavBakeGeometry geometry, IReadOnlyList<LevelEntity> entities, float agentRadius)
    {
        for (var i = 0; i < entities.Count; i++)
        {
            var e = entities[i];
            if (e.Boxes == null || e.Boxes.Length == 0 || e.GetProperty("nav") == "none") continue;
            e.GetWorldBounds(out var min, out var max);
            var grow = new System.Numerics.Vector3(agentRadius, 0f, agentRadius);
            geometry.AddArea(min - grow, max + grow, i + 1);
        }
    }

    // The area of the n-th marker (from 0) that has one.
    public static int MarkerArea(int entityCount, int n) => entityCount + n + 1;

    private static void AddMarkerAreas(NavBakeGeometry geometry, IReadOnlyList<LevelMarker> markers, int entityCount, in LevelNavConfig config)
    {
        if (config.AreaMarkers == null) return;
        var n = 0;
        var grow = new System.Numerics.Vector3(config.Settings.AgentRadius, 0f, config.Settings.AgentRadius);
        for (var i = 0; i < markers.Count; i++)
        {
            var name = markers[i].Name;         // "door", "door_exit", "door2": not "doorway"
            if (!name.StartsWith(config.AreaMarkers, StringComparison.OrdinalIgnoreCase) ||
                (name.Length > config.AreaMarkers.Length && char.IsLetter(name[config.AreaMarkers.Length]))) continue;
            markers[i].GetBounds(out var min, out var max);
            geometry.AddArea(min - grow, max + grow, MarkerArea(entityCount, n++));
        }
    }

    public static bool Bake(Level3D level, in LevelNavConfig config, out NavMesh mesh) =>
        NavBake.Build(Geometry(level, config), config.Settings, out mesh);
}
