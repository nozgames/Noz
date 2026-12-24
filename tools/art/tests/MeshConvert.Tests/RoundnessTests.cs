//
//  Roundness.cs on revolved shapes: round, squashed, an ellipse.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert;
using Xunit;

namespace MeshConvert.Tests;

public class RoundnessTests
{
    // A closed revolved mesh (z up); radius(t, theta) the radius at height share t and azimuth.
    static (List<(double, double, double)> Co, List<int> Tris) Revolved(Func<double, double, double> radius, double height = 0.8, int rings = 24, int segments = 40, double ox = 0, double oy = 0)
    {
        var co = new List<(double, double, double)>();
        var tris = new List<int>();
        for (var i = 0; i <= rings; i++)
        {
            var t = (double)i / rings;
            for (var j = 0; j < segments; j++)
            {
                var th = -Math.PI + 2 * Math.PI * j / segments;
                var r = radius(t, th);
                co.Add((ox + r * Math.Cos(th), oy + r * Math.Sin(th), t * height));
            }
        }
        for (var i = 0; i < rings; i++)
            for (var j = 0; j < segments; j++)
            {
                int a = i * segments + j, b = i * segments + (j + 1) % segments, c = a + segments, d = b + segments;
                tris.AddRange([a, b, d, a, d, c]);
            }
        int bottom = co.Count, top = co.Count + 1;
        co.Add((ox, oy, 0));
        co.Add((ox, oy, height));
        for (var j = 0; j < segments; j++)
        {
            tris.AddRange([bottom, (j + 1) % segments, j]);
            tris.AddRange([top, rings * segments + j, rings * segments + (j + 1) % segments]);
        }
        return (co, tris);
    }

    static void AddBox(List<(double, double, double)> co, List<int> tris, (double, double, double) lo, (double, double, double) hi)
    {
        var b = co.Count;
        var (x0, y0, z0) = lo;
        var (x1, y1, z1) = hi;
        co.AddRange([(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0), (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]);
        int[][] quads = [[0, 1, 2, 3], [4, 7, 6, 5], [0, 4, 5, 1], [1, 5, 6, 2], [2, 6, 7, 3], [3, 7, 4, 0]];
        foreach (var q in quads) tris.AddRange([b + q[0], b + q[1], b + q[2], b + q[0], b + q[2], b + q[3]]);
    }

    static double Bulge(double t, double th) => 0.30 + 0.05 * Math.Sin(Math.PI * t);
    static double Spread(JsonObject r) => r["spread"]!.GetValue<double>();
    static bool Ok(JsonObject r) => r["ok"]!.GetValue<bool>();

    [Fact]
    public void RoundBarrelWithATapPassesAndFindsItsCentre()
    {
        var (co, tris) = Revolved(Bulge, ox: 0.1, oy: -0.2);
        AddBox(co, tris, (0.06, -0.2 - 0.36 - 0.12, 0.2), (0.14, -0.2 - 0.33, 0.33));
        var r = Roundness.Measure(co, tris);
        Assert.True(Ok(r), r.ToJsonString());
        Assert.Equal(0.0006, Spread(r), 4);   // round 0.0006, squashed 0.1618, ellipse 0.0339
        foreach (var b in r["bands"]!.AsArray())
        {
            Assert.InRange(b!["centre"]![0]!.GetValue<double>(), 0.095, 0.105);
            Assert.InRange(b["centre"]![1]!.GetValue<double>(), -0.205, -0.195);
        }

        // Squashed in depth (x0.88) about the bounding box's middle, which the tap pulls forward: a D.
        var ys = co.Select(p => p.Item2).ToList();
        var yc = 0.5 * (ys.Min() + ys.Max());
        var squashed = co.Select(p => (p.Item1, yc + (p.Item2 - yc) * 0.88, p.Item3)).ToList();
        var r2 = Roundness.Measure(squashed, tris);
        Assert.False(Ok(r2));
        Assert.Equal(0.1618, Spread(r2), 4);
    }

    [Fact]
    public void AnEllipseFailsALumpFailsAWobblePasses()
    {
        var (ec, et) = Revolved((t, th) => Bulge(t, th) / Math.Sqrt(Math.Pow(Math.Cos(th) / 1.05, 2) + Math.Pow(Math.Sin(th), 2)));
        var r3 = Roundness.Measure(ec, et);
        Assert.False(Ok(r3));
        Assert.Equal(0.0339, Spread(r3), 4);

        var (lc, lt) = Revolved((t, th) => Bulge(t, th) * (1 + 0.01 * Math.Sin(5 * th)), segments: 64);
        Assert.True(Ok(Roundness.Measure(lc, lt)));
        var (dc, dt) = Revolved((t, th) => Bulge(t, th) * (th is > -0.4 and < 0.4 ? 0.95 : 1.0), segments: 64);
        Assert.False(Ok(Roundness.Measure(dc, dt)));
    }

    [Fact]
    public void GameFrameKeepsTheOldSectors()
    {
        // The front (game +Z) is plan -y: azimuth -90 deg, sector 2 of the front half 0-3.
        var p = Roundness.FromGame([new Vector3(0, 0.5f, 1)])[0];
        Assert.Equal(0.5, p.Z, 6);
        Assert.Equal(2, Roundness.SectorOf(Math.Atan2(p.Y, p.X)));
    }
}
