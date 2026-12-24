//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    // Inspect the render surfaces, including non-colliding trim and placed entities.
    // An explicit name filter must resolve in full so a typo cannot make a check pass.
    private string? VisitSurfaces(string filter, LevelObject? skip, Vector3 min, Vector3 max,
        Action<LevelObject, SurfaceTriangle> visit)
    {
        var names = filter == "all" ? null : Names(filter).ToHashSet(StringComparer.Ordinal);
        var found = false;
        foreach (var obj in _objects)
        {
            if (obj == skip || names != null && !names.Contains(obj.Name)) continue;
            if (RenderGeometry(obj) is not { } geometry) continue;
            names?.Remove(obj.Name);
            found = true;
            var pose = obj.Matrix;
            var (lo, hi) = LevelEdit.Bounds(geometry.Min, geometry.Max, pose);
            if (lo.X > max.X || lo.Y > max.Y || lo.Z > max.Z || hi.X < min.X || hi.Y < min.Y || hi.Z < min.Z)
                continue;
            var (v, indices, _, _) = geometry;
            for (var i = 0; i + 2 < indices.Length; i += 3)
            {
                var tri = new SurfaceTriangle(Vector3.Transform(v[indices[i]], pose),
                    Vector3.Transform(v[indices[i + 1]], pose), Vector3.Transform(v[indices[i + 2]], pose));
                if (tri.Min.X <= max.X && tri.Min.Y <= max.Y && tri.Min.Z <= max.Z &&
                    tri.Max.X >= min.X && tri.Max.Y >= min.Y && tri.Max.Z >= min.Z)
                    visit(obj, tri);
            }
        }
        if (names is { Count: > 0 }) return "missing render geometry or self reference: " + string.Join(", ", names);
        return found ? null : "no placements to test";
    }

    private const string BoxMisses = "level seams: box misses the anchor";

    private string? CheckSeams(string[] args)
    {
        var strict = args[^1] == "expect-clear";
        var end = args.Length - (strict ? 1 : 0);
        if (end != 5 && (end != 12 || args[5] != "box"))
            return "level seams <all|name[,name,prefix*]> <margin> <all|name,name> [box <min xyz> <max xyz>] [expect-clear]";
        if (_scene.IsLoading) return "level seams: wait for level expect pieces first";
        // A shared kit edit can affect a whole row of placements. Resolve every
        // selector before testing any geometry, including typos in the last one.
        if (LevelEdit.SelectPlacements(_objects, args[2], DrawsNothing, out var anchors) is { } unresolved)
            return "level seams: " + unresolved;
        // Every pair of `all` against all is looked at once, from its first placement.
        var all = args[2] == "all";
        var everyPair = all && args[4] == "all" ? new HashSet<LevelObject>() : null;
        var missed = 0;
        foreach (var anchor in anchors)
        {
            if (everyPair != null && anchors.Count == 1) break;     // one placement: no pair
            // Against named placements, each of those is checked against the others.
            var against = all && args[4] != "all" ? string.Join(',', Names(args[4]).Where(n => n != anchor.Name)) : args[4];
            if (against.Length == 0) continue;
            var error = CheckSeams(args, anchor, against, strict, end, everyPair);
            if (all && error == BoxMisses) missed++;
            else if (error != null) return error;
            everyPair?.Add(anchor);
        }
        if (missed == anchors.Count) return "level seams: box misses every placement";
        if (all) Log.Info($"level seams: all {anchors.Count - missed} drawn placements checked{(missed > 0 ? $", {missed} outside the box" : "")}");
        return null;
    }

    private string? CheckSeams(string[] args, LevelObject anchor, string against, bool strict, int end, HashSet<LevelObject>? done)
    {
        if (RenderGeometry(anchor) is not { } mesh) return $"level seams: no render geometry for {anchor.Name}";
        var margin = Float(args[3]);
        if (!float.IsFinite(margin) || margin < 0) return "level seams: expected a finite nonnegative margin";
        var (lo, hi) = LevelEdit.Bounds(mesh.Min, mesh.Max, anchor.Matrix);
        lo -= new Vector3(margin);
        hi += new Vector3(margin);
        if (end == 12)
        {
            var min = new Vector3(Float(args[6]), Float(args[7]), Float(args[8]));
            var max = new Vector3(Float(args[9]), Float(args[10]), Float(args[11]));
            if (!float.IsFinite(min.LengthSquared() + max.LengthSquared()) || min.X >= max.X || min.Y >= max.Y || min.Z >= max.Z)
                return "level seams: expected finite min below max on all axes";
            lo = Vector3.Max(min, lo);
            hi = Vector3.Min(max, hi);
            if (lo.X > hi.X || lo.Y > hi.Y || lo.Z > hi.Z) return BoxMisses;
        }

        // Index just the anchor along its longest axis. For a pair spanning
        // several bins, test once in the first bin shared by both triangles.
        var span = hi - lo;
        var axis = span.X > span.Y ? 0 : 1;
        if (span.Z > span[axis]) axis = 2;
        const int bins = 64;
        var scale = bins / Math.Max(span[axis], 1e-6f);
        int Bin(float p) => Math.Clamp((int)((p - lo[axis]) * scale), 0, bins - 1);
        var index = new List<SurfaceTriangle>?[bins];
        var error = VisitSurfaces(anchor.Name, null, lo, hi, (_, tri) =>
        {
            var last = Bin(tri.Max[axis] + margin);
            for (var j = Bin(tri.Min[axis] - margin); j <= last; j++) (index[j] ??= []).Add(tri);
        });
        if (error != null) return "level seams: " + error;
        var hits = new Dictionary<string, (int Count, float Area, Vector3 At, float Gap)>();
        error = VisitSurfaces(against, anchor, lo, hi, (obj, other) =>
        {
            if (done != null && done.Contains(obj)) return;
            var first = Bin(other.Min[axis]);
            var last = Bin(other.Max[axis]);
            for (var j = first; j <= last; j++)
            {
                if (index[j] is not { } candidates) continue;
                foreach (var tri in candidates)
                {
                    if (j != first && Bin(tri.Min[axis] - margin) < j) continue;
                    var area = tri.CoplanarArea(other, margin, out var at, out var gap);
                    if (area < 1e-6f) continue; // Ignore sub-mm² edge noise.
                    if (at.X < lo.X || at.Y < lo.Y || at.Z < lo.Z || at.X > hi.X || at.Y > hi.Y || at.Z > hi.Z) continue;
                    var hit = hits.GetValueOrDefault(obj.Name);
                    if (area > hit.Area) hit = (hit.Count, area, at, gap);
                    hit.Count++;
                    hits[obj.Name] = hit;
                }
            }
        });
        if (error != null) return "level seams: " + error;
        var report = $"level seams: {anchor.Name}, placements with same-facing overlaps: {hits.Count}";
        if (hits.Count > 0 || args[2] != "all") Log.Info(report);       // of all, those with one
        foreach (var (name, hit) in hits.OrderByDescending(h => h.Value.Area).Take(32))
            Log.Info($"{name}: {hit.Count} pairs, largest {hit.Area * 1e6:0.#} mm² at {Vec(hit.At)}, gap {hit.Gap * 1000:0.###} mm");
        return strict && hits.Count != 0 ? report + ". First: " + hits.Keys.First() : null;
    }

    private string? CheckSupport(string[] args)
    {
        var strict = args[^1] == "expect-supported";
        var end = args.Length - (strict ? 1 : 0);
        var hasNormal = end > 6 && args[6] == "normal";
        var start = hasNormal ? 10 : 6;
        if (end - start is < 3 or > 64 * 3 || (end - start) % 3 != 0)
            return "level support <world|localPlacement> <all|name,name> <radius> <tolerance> [normal <nx ny nz>] <x y z> ... [expect-supported]";
        if (_scene.IsLoading) return "level support: wait for level expect pieces first";
        var pose = Matrix4x4.Identity;
        if (args[2] != "world")
        {
            if (Find(args[2]) is not { } frame) return $"level support: missing placement {args[2]}";
            pose = frame.Matrix;
        }
        var radius = Float(args[4]);
        var tolerance = Float(args[5]);
        if (!float.IsFinite(radius + tolerance) || radius < 0 || tolerance < 0)
            return "level support: expected finite nonnegative radius and tolerance";
        var direction = hasNormal ? new Vector3(Float(args[7]), Float(args[8]), Float(args[9])) : Vector3.UnitY;
        if (!LevelEdit.TrySupportFrame(direction, out var normal, out var right, out var forward))
            return "level support: expected a finite nonzero world normal";
        var points = new List<Vector3>();
        for (var i = start; i < end; i += 3)
        {
            var center = Vector3.Transform(new Vector3(Float(args[i]), Float(args[i + 1]), Float(args[i + 2])), pose);
            if (!float.IsFinite(center.LengthSquared())) return "level support: invalid contact point";
            points.Add(center);
            if (radius == 0) continue;
            for (var x = -1; x <= 1; x += 2)
                for (var z = -1; z <= 1; z += 2) points.Add(center + (x * right + z * forward) * radius);
        }
        var supported = new bool[points.Count];
        var pad = Vector3.Abs(normal) * tolerance;
        var error = VisitSurfaces(args[3], null, points.Aggregate(Vector3.Min) - pad, points.Aggregate(Vector3.Max) + pad,
            (_, tri) =>
            {
                for (var i = 0; i < points.Count; i++)
                    if (!supported[i] && LevelEdit.Supports(tri, points[i], tolerance, normal)) supported[i] = true;
            });
        if (error != null) return "level support: " + error;
        var missing = points.Where((_, i) => !supported[i]).ToArray();
        var report = $"level support: {points.Count - missing.Length}/{points.Count} samples supported";
        Log.Info(report);
        foreach (var p in missing.Take(32)) Log.Info("no bearing surface at " + Vec(p));
        return strict && missing.Length > 0 ? report + ". First miss: " + Vec(missing[0]) : null;
    }
}
