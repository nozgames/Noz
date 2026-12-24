//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Read-only surface check against the same triangles the editor picks.
//  This includes uncollidable scenery and hidden placements. A box can be
//  world-aligned or fit to a prop in its own axes, with a margin in world units.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private (Vector3[] Positions, uint[] Indices, Vector3 Min, Vector3 Max)? RenderGeometry(LevelObject obj)
    {
        if (obj.Kind == LevelObjectKind.Mesh && _scene.Piece(obj) is { Ready: true } piece)
            return (piece.Positions, piece.Indices, piece.Min, piece.Max);
        if (obj.Kind == LevelObjectKind.Entity && _scene.Entity(obj.Asset) is { Indices.Length: > 0 } entity)
            return (entity.Positions, entity.Indices, entity.Min, entity.Max);
        return null;
    }

    // Nothing to draw by its nature: a group, light, marker or clip, a piece of collision alone, an
    // entity without a mesh. A piece or entity that should draw and failed to load is not one.
    private bool DrawsNothing(LevelObject obj)
    {
        if (RenderGeometry(obj) != null) return false;
        if (obj.Kind == LevelObjectKind.Mesh)
            return _scene.Piece(obj) is { Loaded: true, Problem: null, Indices.Length: 0 };
        if (obj.Kind != LevelObjectKind.Entity) return true;
        return _scene.Entity(obj.Asset) is { Source: { } source } entity && (entity.Mesh != null || !ScenePieceLibrary.IsMesh(source));
    }

    private string? CheckClearance(string[] args)
    {
        const string usage = "level clearance around <object> | box <min xyz> <max xyz> [margin] [all|name,name] [expect-clear]";
        if (_scene.IsLoading) return "level clearance: wait for level expect pieces first";
        var pose = Matrix4x4.Identity;
        LevelObject? anchor = null;
        Vector3 min, max;
        int i;
        if (args.Length >= 9 && args[2] == "box")
        {
            min = new Vector3(Float(args[3]), Float(args[4]), Float(args[5]));
            max = new Vector3(Float(args[6]), Float(args[7]), Float(args[8]));
            if (!float.IsFinite(min.LengthSquared() + max.LengthSquared()) || min.X >= max.X || min.Y >= max.Y || min.Z >= max.Z)
                return "level clearance: expected finite min below max on all axes";
            i = 9;
        }
        else if (args.Length >= 4 && args[2] == "around")
        {
            anchor = Find(args[3]);
            if (anchor == null || RenderGeometry(anchor) is not { Positions.Length: > 0 } mesh)
                return $"level clearance: no render geometry for {args[3]}";
            pose = Matrix4x4.CreateFromQuaternion(anchor.Orientation) * Matrix4x4.CreateTranslation(anchor.Position);
            min = new Vector3(float.MaxValue);
            max = new Vector3(float.MinValue);
            foreach (var vertex in mesh.Positions)
            {
                var p = vertex * anchor.Scale;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            i = 4;
        }
        else return usage;

        var margin = i < args.Length ? Float(args[i++]) : 0f;
        if (!(margin >= 0f) || !float.IsFinite(margin)) return "level clearance: expected a finite nonnegative margin";
        min -= new Vector3(margin);
        max += new Vector3(margin);
        var filter = i < args.Length ? args[i++] : "all";
        var requireClear = i < args.Length && args[i] == "expect-clear";
        if (args.Length > i + (requireClear ? 1 : 0)) return usage;
        var names = filter == "all" ? null : Names(filter).ToHashSet(StringComparer.Ordinal);
        if (names is { Count: 0 }) return usage;
        if (!Matrix4x4.Invert(pose, out var inverse)) return "level clearance: invalid placement";
        var checkedCount = 0;
        var hits = new List<string>();
        foreach (var obj in _objects)
        {
            if (obj == anchor || names != null && !names.Contains(obj.Name)) continue;
            if (RenderGeometry(obj) is not { } geometry) continue;
            names?.Remove(obj.Name);
            checkedCount++;
            var toBox = obj.Matrix * inverse;
            var (lo, hi) = LevelEdit.Bounds(geometry.Min, geometry.Max, toBox);
            if (lo.X > max.X || lo.Y > max.Y || lo.Z > max.Z || hi.X < min.X || hi.Y < min.Y || hi.Z < min.Z)
                continue;
            var (positions, indices, _, _) = geometry;
            for (var t = 0; t + 2 < indices.Length; t += 3)
            {
                var a = Vector3.Transform(positions[indices[t]], toBox);
                var b = Vector3.Transform(positions[indices[t + 1]], toBox);
                var c = Vector3.Transform(positions[indices[t + 2]], toBox);
                if (!LevelEdit.TriangleInBox(a, b, c, min, max, out var p)) continue;
                hits.Add($"{obj.Name} ({obj.Asset}) at {Vec(Vector3.Transform(p, pose))}");
                break;
            }
        }
        if (names is { Count: > 0 }) return "level clearance: missing render geometry or self reference: " + string.Join(", ", names);
        if (checkedCount == 0) return "level clearance: no surfaces to test";
        var message = $"level clearance: {hits.Count} of {checkedCount} placements intersect {anchor?.Name ?? "box"} {Vec(min)} to {Vec(max)}";
        Log.Info(message);
        foreach (var hit in hits) Log.Info(hit);
        return hits.Count > 0 && requireClear ? message + ". First hit: " + hits[0] : null;
    }
}
