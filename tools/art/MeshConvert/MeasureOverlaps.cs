// Overlapping render faces that can compete in the depth buffer. Report
// the actual patch of shared area, not just contact between bounding boxes.
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert;

public static class MeasureOverlaps
{
    private readonly record struct Face(int Index, SurfaceTriangle Triangle);
    private readonly record struct Pair(int A, int B, float Area, Vector3 Center, float Gap);

    public static JsonObject Find(MeasureMesh m, bool[] selected, float margin, int limit, bool opposing = false)
    {
        if (!float.IsFinite(margin) || margin < 0) throw new ArgumentException("overlaps needs a finite, non-negative margin");
        if (limit is < 0 or > 1000) throw new ArgumentException("overlaps --list must be between 0 and 1000");
        var faces = new List<Face>();
        var tris = m.Tris;
        for (var i = 0; i < tris.Length; i++)
        {
            var (ia, ib, ic) = tris[i];
            if (!selected[ia] || !selected[ib] || !selected[ic]) continue;
            var a = m.P[ia];
            var b = m.P[ib];
            var c = m.P[ic];
            var triangle = new SurfaceTriangle(a, b, c);
            if (triangle.Normal != Vector3.Zero) faces.Add(new(i, triangle));
        }
        if (faces.Count == 0) throw new ArgumentException("overlaps needs at least one selected render triangle");
        var span = m.Mesh.Max - m.Mesh.Min;
        var axis = span.X > span.Y ? 0 : 1;
        if (span.Z > span[axis]) axis = 2;
        var sorted = faces.OrderBy(f => f.Triangle.Min[axis]).ToArray();
        var tolerance = Math.Max(1e-6f, margin);
        var largest = new PriorityQueue<Pair, (float, int)>();
        var count = 0;
        for (var i = 0; i < sorted.Length; i++)
        {
            ref readonly var a = ref sorted[i];
            // CoplanarArea checks same-facing triangles. Reverse one side once per sweep for hidden caps.
            var face = opposing ? new SurfaceTriangle(a.Triangle.A, a.Triangle.C, a.Triangle.B) : a.Triangle;
            for (var j = i + 1; j < sorted.Length; j++)
            {
                ref readonly var b = ref sorted[j];
                if (b.Triangle.Min[axis] > face.Max[axis] + tolerance) break;
                var area = face.CoplanarArea(b.Triangle, tolerance, out var center, out var distance);
                if (area < 1e-7f) continue; // sub-0.1 mm² slivers and roundoff at shared edges
                if (Abut(tris[a.Index], tris[b.Index], opposing)) continue; // the same on an edge metres long
                count++;
                largest.Enqueue(new(a.Index, b.Index, area, center, distance), (area, -count));
                if (largest.Count > limit) largest.Dequeue();
            }
        }
        var rows = new JsonArray();
        var part = m.Parts.Part;
        while (largest.TryDequeue(out var hit, out _))
            rows.Insert(0, new JsonObject
            {
                ["triangles"] = new JsonArray(hit.A, hit.B),
                ["parts"] = new JsonArray(part[tris[hit.A].A], part[tris[hit.B].A]),
                ["faces"] = new JsonArray(m.Source(hit.A).Json(), m.Source(hit.B).Json()),
                ["at"] = new JsonArray(Math.Round(hit.Center.X, 5), Math.Round(hit.Center.Y, 5), Math.Round(hit.Center.Z, 5)),
                ["areaMm2"] = Math.Round(hit.Area * 1e6, 2),
                ["gapMm"] = Math.Round(hit.Gap * 1000, 4)
            });
        return new JsonObject { ["count"] = count, ["marginMm"] = Math.Round(margin * 1000, 4), ["pairs"] = rows };
    }

    // Triangles that face the same way and run along a shared edge in opposite directions lie on either
    // side of it, so any area found is rounding. `flipped`: the first one was compared reversed.
    private static bool Abut((int A, int B, int C) t, (int A, int B, int C) u, bool flipped)
    {
        if (flipped) t = (t.A, t.C, t.B);
        bool Runs(int from, int to) => (u.A, u.B) == (from, to) || (u.B, u.C) == (from, to) || (u.C, u.A) == (from, to);
        return Runs(t.B, t.A) || Runs(t.C, t.B) || Runs(t.A, t.C);
    }
}
