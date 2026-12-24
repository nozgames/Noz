//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where each triangle's light is kept: the second UVs of the light bake.
//
//  A chart is a connected run of one piece's triangles that face the same of the six axis
//  directions with no hard edge between them, projected along that axis onto a lattice of texel
//  centres fixed in the world (every Texel metres from the world's origin). So:
//
//  - No seams between pieces laid side by side: both charts have their texels at the same world
//    points, and a texel's light depends on nothing but its point and normal, so both sides of the
//    joint interpolate the same numbers. No stitching, whatever order the pieces come in.
//  - No leaking between charts and no padding: a chart's rectangle runs from the lattice line
//    before its first corner to the one after its last, so a bilinear read never leaves it.
//  - No distortion to speak of: a face at 45 degrees has texels 1.4 times as long one way.
//  - The UVs need no storing: a corner's are its world position, its chart's axis and origin.
//
//  A hard edge is a break in the shading anyway, so a chart per flat face loses nothing; a small
//  face costs four texels, one at each corner of its box.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public struct BakeChart
{
    public int Instance;
    public byte Axis;               // 0 X, 1 Y, 2 Z: the axis it is projected along
    public bool Negative;           // it faces down the axis
    public byte Level;              // texels Texel * 2^Level wide
    public int I0, J0;              // its first texel's place on the lattice
    public int Width, Height;
    public int FirstTexel;          // Width * Height texels from here, a row at a time
    public int X, Y;                // its place in the light texture
}

public sealed class BakeCharts
{
    public float Texel;
    public BakeChart[] Charts = [];
    public int[] TriangleChart = [];    // -1: none (lit by probes)
    public int TexelCount;
    // Per texel the triangle it is nearest to, -1 where no triangle reads it.
    public int[] TexelTriangle = [];
    public int AtlasWidth, AtlasHeight;

    public const int MaxChartTexels = 1 << 20;
    public const int MaxChartSide = 2046;
    public const int MaxSide = 8192;        // the light texture's, as the game loads it (LevelBakedLight.MaxSide)
    public const byte BuriedLevel = 8;      // a chart nothing of which shows: four texels

    public static void Axes(int axis, out int u, out int v)
    {
        u = axis == 0 ? 2 : 0;
        v = axis == 1 ? 2 : 1;
    }

    public float TexelSize(in BakeChart chart) => Texel * (1 << chart.Level);

    // Where a world point falls in its chart, in texels from its first one.
    public Vector2 Coordinate(in BakeChart chart, Vector3 world)
    {
        Axes(chart.Axis, out var u, out var v);
        var size = TexelSize(chart);
        return new Vector2(world[u] / size - chart.I0, world[v] / size - chart.J0);
    }

    // The same as a place in the light texture, in texels (a texel's centre is at + 0.5).
    public Vector2 AtlasCoordinate(in BakeChart chart, Vector3 world)
    {
        var c = Coordinate(chart, world);
        return new Vector2(chart.X + 0.5f + Math.Clamp(c.X, 0f, chart.Width - 1), chart.Y + 0.5f + Math.Clamp(c.Y, 0f, chart.Height - 1));
    }

    // How coarse a chart is this far from where players can be (texels Texel * 2^level wide).
    public static int LevelAt(float distance) => distance <= 10f ? 0 : distance <= 22f ? 1 : distance <= 45f ? 2 : 3;

    // levels: an instance's charts' levels as an earlier build had them (the charts of a piece are
    // the same whenever the piece is), null to choose by distance.
    // all: what the probes light too (cloth), so a whole level reads its light in one place.
    public static BakeCharts Build(BakeScene scene, float texel, CancellationToken token = default, Func<int, byte[]?>? levels = null, bool all = false)
    {
        var result = new BakeCharts { Texel = texel, TriangleChart = new int[scene.TriangleCount] };
        Array.Fill(result.TriangleChart, -1);
        var perInstance = new List<BakeChart>[scene.Instances.Length];
        Parallel.For(0, scene.Instances.Length, new ParallelOptions { CancellationToken = token }, i =>
        {
            perInstance[i] = all || scene.Instances[i].Receive == BakeReceive.Texels ? result.ChartInstance(scene, i, levels?.Invoke(i)) : [];
        });

        var charts = new List<BakeChart>();
        for (var i = 0; i < perInstance.Length; i++)
        {
            var instance = scene.Instances[i];
            for (var t = 0; t < instance.TriangleCount; t++)
                if (result.TriangleChart[instance.FirstTriangle + t] >= 0)
                    result.TriangleChart[instance.FirstTriangle + t] += charts.Count;
            charts.AddRange(perInstance[i]);
        }
        var total = charts.Sum(c => (long)c.Width * c.Height);
        if (total > (long)MaxSide * MaxSide) throw TooLarge(total);
        var texels = 0;
        for (var c = 0; c < charts.Count; c++)
        {
            var chart = charts[c];
            chart.FirstTexel = texels;
            texels += chart.Width * chart.Height;
            charts[c] = chart;
        }
        result.TexelCount = texels;
        result.Charts = charts.ToArray();
        result.Cover(scene, token);
        result.Pack();
        if (Math.Max(result.AtlasWidth, result.AtlasHeight) > MaxSide) throw TooLarge(total);
        return result;
    }

    private static InvalidDataException TooLarge(long texels) => new($"its surfaces need {texels:n0} texels, more than one light texture holds ({MaxSide} a side)");

    // ---- charts of one piece ----

    private List<BakeChart> ChartInstance(BakeScene scene, int number, byte[]? levels)
    {
        var instance = scene.Instances[number];
        var count = instance.TriangleCount;
        var parent = new int[count];
        var face = new int[count];
        var normals = new Vector3[count];
        for (var t = 0; t < count; t++)
        {
            parent[t] = t;
            var i = (instance.FirstTriangle + t) * 3;
            var a = scene.Position[scene.Index[i]];
            var n = Vector3.Cross(scene.Position[scene.Index[i + 1]] - a, scene.Position[scene.Index[i + 2]] - a);
            var length = n.Length();
            normals[t] = length > 1e-12f ? n / length : scene.Normal[scene.Index[i]];
            face[t] = Face(normals[t]);
        }

        // Triangles sharing an edge join when nothing breaks between them.
        var edges = new Dictionary<(int, int), (int Triangle, int A, int B)>(count * 2);
        var weld = new Dictionary<(int, int, int), int>(instance.VertexCount);
        var welded = new int[instance.VertexCount];
        for (var i = 0; i < welded.Length; i++)
        {
            var p = scene.Position[instance.FirstVertex + i];
            var key = ((int)MathF.Round(p.X * 2000f), (int)MathF.Round(p.Y * 2000f), (int)MathF.Round(p.Z * 2000f));
            if (!weld.TryGetValue(key, out var w)) weld.Add(key, w = weld.Count);
            welded[i] = w;
        }
        for (var t = 0; t < count; t++)
            for (var k = 0; k < 3; k++)
            {
                var a = scene.Index[(instance.FirstTriangle + t) * 3 + k];
                var b = scene.Index[(instance.FirstTriangle + t) * 3 + (k + 1) % 3];
                int wa = welded[a - instance.FirstVertex], wb = welded[b - instance.FirstVertex];
                if (wa == wb) continue;
                if (wa > wb) (wa, wb, a, b) = (wb, wa, b, a);
                if (!edges.TryGetValue((wa, wb), out var other))
                {
                    edges.Add((wa, wb), (t, a, b));
                    continue;
                }
                if (face[t] != face[other.Triangle]) continue;
                var flat = Vector3.Dot(normals[t], normals[other.Triangle]) > 0.9998f;
                var smooth = Vector3.Dot(scene.Normal[a], scene.Normal[other.A]) > 0.999f &&
                             Vector3.Dot(scene.Normal[b], scene.Normal[other.B]) > 0.999f;
                if (flat || smooth) parent[Find(parent, t)] = Find(parent, other.Triangle);
            }

        var charts = new List<BakeChart>();
        var ofRoot = new Dictionary<int, int>();
        var low = new List<Vector2>();
        var high = new List<Vector2>();
        var min = new List<Vector3>();
        var max = new List<Vector3>();
        for (var t = 0; t < count; t++)
        {
            var root = Find(parent, t);
            if (!ofRoot.TryGetValue(root, out var c))
            {
                ofRoot.Add(root, c = charts.Count);
                charts.Add(new BakeChart { Instance = number, Axis = (byte)(face[t] >> 1), Negative = (face[t] & 1) != 0, Level = (byte)instance.Level });
                low.Add(new Vector2(float.MaxValue));
                high.Add(new Vector2(float.MinValue));
                min.Add(new Vector3(float.MaxValue));
                max.Add(new Vector3(float.MinValue));
            }
            TriangleChart[instance.FirstTriangle + t] = c;
            Axes(charts[c].Axis, out var u, out var v);
            for (var k = 0; k < 3; k++)
            {
                var p = scene.Position[scene.Index[(instance.FirstTriangle + t) * 3 + k]];
                low[c] = Vector2.Min(low[c], new Vector2(p[u], p[v]));
                high[c] = Vector2.Max(high[c], new Vector2(p[u], p[v]));
                min[c] = Vector3.Min(min[c], p);
                max[c] = Vector3.Max(max[c], p);
            }
        }
        for (var c = 0; c < charts.Count; c++)
        {
            var chart = charts[c];
            if (levels != null && c < levels.Length) chart.Level = levels[c];
            else if (scene.Walkable.Length > 0)
            {
                var nearest = float.MaxValue;
                foreach (var p in scene.Walkable) nearest = MathF.Min(nearest, Vector3.DistanceSquared(Vector3.Clamp(p, min[c], max[c]), p));
                chart.Level = (byte)Math.Max(chart.Level, LevelAt(MathF.Sqrt(nearest)));
            }
            while (true)
            {
                var size = TexelSize(chart);
                // A hair inside the corners, so an edge on a lattice line takes one column, not two.
                chart.I0 = (int)MathF.Floor(low[c].X / size + 1e-3f);
                chart.J0 = (int)MathF.Floor(low[c].Y / size + 1e-3f);
                chart.Width = Math.Max((int)MathF.Ceiling(high[c].X / size - 1e-3f) - chart.I0 + 1, 2);
                chart.Height = Math.Max((int)MathF.Ceiling(high[c].Y / size - 1e-3f) - chart.J0 + 1, 2);
                if ((long)chart.Width * chart.Height <= MaxChartTexels && Math.Max(chart.Width, chart.Height) <= MaxChartSide) break;
                chart.Level++;
            }
            charts[c] = chart;
        }
        return charts;
    }

    // Axis * 2 + (facing down it). Near 45 degrees the choice leans Y, X, Z, so rounding never
    // splits a flat face.
    private static int Face(Vector3 n)
    {
        float x = MathF.Abs(n.X) * 1.001f, y = MathF.Abs(n.Y) * 1.002f, z = MathF.Abs(n.Z);
        var axis = y >= x && y >= z ? 1 : x >= z ? 0 : 2;
        return axis * 2 + (n[axis] < 0f ? 1 : 0);
    }

    private static int Find(int[] parent, int i)
    {
        while (parent[i] != i) i = parent[i] = parent[parent[i]];
        return i;
    }

    // ---- which texels are read ----

    private void Cover(BakeScene scene, CancellationToken token)
    {
        TexelTriangle = new int[TexelCount];
        Array.Fill(TexelTriangle, -1);
        var nearest = new float[TexelCount];
        Parallel.For(0, scene.Instances.Length, new ParallelOptions { CancellationToken = token }, number =>
        {
            var instance = scene.Instances[number];
            for (var t = instance.FirstTriangle; t < instance.FirstTriangle + instance.TriangleCount; t++)
            {
                if (TriangleChart[t] < 0) continue;
                ref readonly var chart = ref Charts[TriangleChart[t]];
                var a = Coordinate(chart, scene.Position[scene.Index[t * 3]]);
                var b = Coordinate(chart, scene.Position[scene.Index[t * 3 + 1]]);
                var c = Coordinate(chart, scene.Position[scene.Index[t * 3 + 2]]);
                var min = Vector2.Min(a, Vector2.Min(b, c));
                var max = Vector2.Max(a, Vector2.Max(b, c));
                int x0 = Math.Clamp((int)MathF.Floor(min.X + 1e-3f), 0, chart.Width - 1), x1 = Math.Clamp((int)MathF.Ceiling(max.X - 1e-3f), 0, chart.Width - 1);
                int y0 = Math.Clamp((int)MathF.Floor(min.Y + 1e-3f), 0, chart.Height - 1), y1 = Math.Clamp((int)MathF.Ceiling(max.Y - 1e-3f), 0, chart.Height - 1);
                if (x0 == x1) x1 = Math.Min(x0 + 1, chart.Width - 1);
                if (y0 == y1) y1 = Math.Min(y0 + 1, chart.Height - 1);
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        // Read when the triangle touches the two texels' square about its centre.
                        var p = new Vector2(x, y);
                        if (!Touches(a, b, c, p)) continue;
                        var d = DistanceSquared(a, b, c, p);
                        var texel = chart.FirstTexel + y * chart.Width + x;
                        if (TexelTriangle[texel] >= 0 && nearest[texel] <= d) continue;
                        TexelTriangle[texel] = t;
                        nearest[texel] = d;
                    }
            }
        });
    }

    private static bool Touches(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
    {
        // The axes of the square are covered by the box loop; the triangle's edges are left.
        return !(Apart(a, b, c, p) || Apart(b, c, a, p) || Apart(c, a, b, p));
        static bool Apart(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
        {
            var n = new Vector2(b.Y - a.Y, a.X - b.X);
            var side = Vector2.Dot(n, c - a);
            if (side > 0f) n = -n;      // now pointing away from the triangle
            return Vector2.Dot(n, p - a) - (MathF.Abs(n.X) + MathF.Abs(n.Y)) > 1e-5f;
        }
    }

    private static float DistanceSquared(Vector2 a, Vector2 b, Vector2 c, Vector2 p) => Vector2.DistanceSquared(p, Nearest(a, b, c, p));

    public static Vector2 Nearest(Vector2 a, Vector2 b, Vector2 c, Vector2 p)
    {
        static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
        if ((d1 >= 0 && d2 >= 0 && d3 >= 0) || (d1 <= 0 && d2 <= 0 && d3 <= 0))
            if (MathF.Abs(Cross(b - a, c - a)) > 1e-9f)
                return p;
        var best = a;
        var distance = float.MaxValue;
        Try(a, b);
        Try(b, c);
        Try(c, a);
        return best;
        void Try(Vector2 u, Vector2 v)
        {
            var e = v - u;
            var t = Math.Clamp(Vector2.Dot(p - u, e) / MathF.Max(e.LengthSquared(), 1e-12f), 0f, 1f);
            var q = u + e * t;
            var d = Vector2.DistanceSquared(p, q);
            if (d < distance) { distance = d; best = q; }
        }
    }

    // ---- the light texture ----

    // Shelves, the tallest charts first. The width is the power of two that makes it about square.
    private void Pack()
    {
        var widest = 1;
        foreach (var c in Charts) widest = Math.Max(widest, c.Width);
        AtlasWidth = 256;
        while (AtlasWidth < widest || (long)AtlasWidth * AtlasWidth < TexelCount) AtlasWidth *= 2;
        var order = new int[Charts.Length];
        for (var i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            var d = Charts[b].Height.CompareTo(Charts[a].Height);
            if (d == 0) d = Charts[b].Width.CompareTo(Charts[a].Width);
            return d != 0 ? d : a.CompareTo(b);
        });
        int x = 0, y = 0, shelf = 0;
        foreach (var i in order)
        {
            ref var chart = ref Charts[i];
            if (x + chart.Width > AtlasWidth)
            {
                y += shelf;
                x = 0;
                shelf = 0;
            }
            chart.X = x;
            chart.Y = y;
            x += chart.Width;
            shelf = Math.Max(shelf, chart.Height);
        }
        AtlasHeight = Math.Max((y + shelf + 3) & ~3, 4);       // with nothing in it too: a texture has a size
    }
}
