//
//  The outline tracer (MeshConvert.Icon.OutlineTracer) held to the masks it traces, drawn here: every
//  outline closed, as many of them and as many holes as the mask has, the area they enclose the ink's,
//  and no outline further than about a pixel from the edge between ink and white, nor that edge from an
//  outline.
//

using MeshConvert.Icon;
using Xunit;

namespace MeshConvert.Tests;

public class OutlineTracerTests
{
    private const int Size = 160;

    // Pixel centres measured from the middle of the mask.
    private static bool[] Mask(Func<double, double, bool> ink)
    {
        var mask = new bool[Size * Size];
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++) mask[y * Size + x] = ink(x + 0.5 - Size / 2, y + 0.5 - Size / 2);
        return mask;
    }

    private static readonly Dictionary<string, Func<double, double, bool>> Shapes = new()
    {
        ["disc"] = (x, y) => x * x + y * y <= 70 * 70,
        ["disc off the grid"] = (x, y) => (x - 0.3) * (x - 0.3) + (y + 0.4) * (y + 0.4) <= 55.3 * 55.3,
        ["ring"] = (x, y) => x * x + y * y is <= 70 * 70 and >= 45 * 45,
        ["ellipse"] = (x, y) => x * x / 4900 + y * y / 600 <= 1,
        ["rectangle"] = (x, y) => Math.Abs(x) < 60 && Math.Abs(y) < 25,
        ["frame"] = (x, y) => Math.Abs(x) < 60 && Math.Abs(y) < 50 && !(Math.Abs(x) < 40 && Math.Abs(y) < 30),
        ["turned square"] = (x, y) => Math.Abs(x * 0.8 + y * 0.6) < 48 && Math.Abs(y * 0.8 - x * 0.6) < 48,
        ["triangle"] = (x, y) => y < 50 && y > -50 + Math.Abs(x) * 1.7,
        ["plus"] = (x, y) => Math.Abs(x) < 12 && Math.Abs(y) < 60 || Math.Abs(y) < 12 && Math.Abs(x) < 60,
        ["star"] = (x, y) => Math.Sqrt(x * x + y * y) < 45 + 22 * Math.Cos(5 * Math.Atan2(y, x)),
        ["crescent"] = (x, y) => x * x + y * y < 4900 && (x - 32) * (x - 32) + y * y > 3000,
        ["to the mask's edge"] = (_, y) => y < 10,
        ["disc in a ring"] = (x, y) => x * x + y * y is <= 70 * 70 and (>= 45 * 45 or <= 20 * 20),
        ["blobs"] = (x, y) => Math.Sin(x * 0.09) + Math.Sin(y * 0.1 + 1) + Math.Sin((x + y) * 0.07) > 0.6 && Math.Abs(x) < 75 && Math.Abs(y) < 75,
    };

    [Theory]
    [InlineData("disc", 1, 0, 0.01)]
    [InlineData("disc off the grid", 1, 0, 0.015)]
    [InlineData("ring", 2, 1, 0.01)]
    [InlineData("ellipse", 1, 0, 0.025)]
    [InlineData("rectangle", 1, 0, 1e-6)]
    [InlineData("frame", 2, 1, 1e-6)]
    [InlineData("turned square", 1, 0, 0.01)]
    [InlineData("triangle", 1, 0, 0.01)]
    [InlineData("plus", 1, 0, 1e-6)]
    [InlineData("star", 1, 0, 0.015)]
    [InlineData("crescent", 1, 0, 0.015)]
    [InlineData("to the mask's edge", 1, 0, 1e-6)]
    [InlineData("disc in a ring", 3, 1, 0.01)]
    [InlineData("blobs", 0, 0, 0.02)]
    public void AnOutlineIsItsMasksEdge(string name, int outlines, int holes, double areaOff)
    {
        var mask = Mask(Shapes[name]);
        var curves = OutlineTracer.Trace(mask, Size, Size, 1);
        if (outlines > 0) Assert.Equal((outlines, holes), (curves.Count, curves.Count(c => c.Hole)));
        double ink = mask.Count(p => p), area = curves.Sum(c => c.Hole ? -Area(c) : Area(c));
        Assert.True(Math.Abs(area / ink - 1) <= areaOff, $"{name}: the outlines enclose {area:0.0} of {ink} pixels");
        var far = Distance(mask, Size, curves);
        Assert.True(far <= 1.4, $"{name}: {far:0.000} px between the outline and the mask's edge");
    }

    // Every mask of 3 x 3 pixels: whatever touches whatever, a closed outline near it comes out.
    [Fact]
    public void EverySmallMaskIsTraced()
    {
        for (var bits = 1; bits < 512; bits++)
        {
            var mask = Enumerable.Range(0, 9).Select(i => (bits >> i & 1) != 0).ToArray();
            var far = Distance(mask, 3, OutlineTracer.Trace(mask, 3, 3, 1));
            Assert.True(far <= 1.4, $"mask {bits}: {far:0.000} px");
        }
    }

    [Fact]
    public void StraightSidesMeetInCornersOnThePixelsEdges()
    {
        var square = Assert.Single(OutlineTracer.Trace(Mask((x, y) => Math.Abs(x) < 10 && Math.Abs(y) < 20), Size, Size, 1));
        Assert.All(square.Segments, s => Assert.True(s.Corner));
        Assert.Equal([(70, 60), (70, 100), (90, 60), (90, 100)], square.Segments.Select(s => (Math.Round(s.C2.X, 6), Math.Round(s.C2.Y, 6))).Order());
        Assert.All(Assert.Single(OutlineTracer.Trace(Mask((x, y) => Math.Abs(x) < 10 && Math.Abs(y) < 20), Size, Size, 1, alphaMax: 1.4)).Segments, s => Assert.False(s.Corner));
    }

    // Where an outline begins (its first pixel in reading order) leaves no mark on it: the mask turned over gives the
    // same outline turned over.
    [Theory]
    [InlineData("disc off the grid")]
    [InlineData("star")]
    [InlineData("crescent")]
    [InlineData("blobs")]
    public void AMaskTurnedOverGivesTheSameOutline(string name)
    {
        var shape = Shapes[name];
        var asIs = OutlineTracer.Trace(Mask(shape), Size, Size, 1);
        foreach (var over in new[] { OutlineTracer.Trace(Mask((x, y) => shape(-x, y)), Size, Size, 1), OutlineTracer.Trace(Mask((x, y) => shape(x, -y)), Size, Size, 1) })
        {
            Assert.Equal(asIs.Sum(c => c.Segments.Count), over.Sum(c => c.Segments.Count));
            Assert.Equal(asIs.Sum(Area), over.Sum(Area), 0.01);
        }
    }

    // The ends of a stroke one pixel wide stay where they are, along the grid and across it.
    [Fact]
    public void AThinStrokeKeepsItsEnds()
    {
        foreach (var stroke in new[] { Mask((x, y) => Math.Abs(x) < 30 && y is > 0 and < 1), Mask((x, y) => Math.Abs(x) < 30 && Math.Abs(x - y) < 0.5) })
        {
            var points = Flat(Assert.Single(OutlineTracer.Trace(stroke, Size, Size, 1)));
            Assert.InRange(points.Min(p => p.X), 49.4, 50.6);
            Assert.InRange(points.Max(p => p.X), 109.4, 110.6);
        }
    }

    // Pixels that touch by a corner hold together in the colour there is less of: a thin line of ink on white is one
    // outline, and a thin white line through ink is one hole (at its two ends ink is the rarer and closes over it).
    [Fact]
    public void AThinLineHoldsTogether()
    {
        Assert.Single(OutlineTracer.Trace(Mask((x, y) => Math.Abs(x) < 30 && Math.Abs(x + y) < 0.5), Size, Size, 1));
        var cut = OutlineTracer.Trace(Mask((x, y) => Math.Abs(x) < 30 && Math.Abs(y) < 30 && Math.Abs(x + y) >= 0.5), Size, Size, 1);
        Assert.Equal((2, 1), (cut.Count, cut.Count(c => c.Hole)));
    }

    [Fact]
    public void WhatIsSmallerThanTheLeastAreaIsLeftOut()
    {
        var mask = Mask((x, y) => Math.Abs(x) < 20 && Math.Abs(y) < 20);
        mask[5 * Size + 5] = mask[5 * Size + 6] = true;
        mask[Size / 2 * Size + Size / 2] = false;
        Assert.Equal(3, OutlineTracer.Trace(mask, Size, Size, 1).Count);
        Assert.Equal(2, OutlineTracer.Trace(mask, Size, Size, 2).Count);
        Assert.Single(OutlineTracer.Trace(mask, Size, Size, 3));
        Assert.Empty(OutlineTracer.Trace(new bool[Size * Size], Size, Size, 1));
    }

    // ---- measuring ----

    // The curve as points, the first again at the end.
    private static List<Pt> Flat(TraceCurve curve)
    {
        List<Pt> points = [curve.Start];
        foreach (var s in curve.Segments)
        {
            var from = points[^1];
            if (s.Corner) points.AddRange([s.C2, s.End]);
            else for (var i = 1; i <= 16; i++) points.Add(IconTrace.Cubic(from, s.C1, s.C2, s.End, i / 16.0));
        }
        return points;
    }

    private static double Area(TraceCurve curve)
    {
        var points = Flat(curve);
        return Math.Abs(points.Zip(points.Skip(1), (a, b) => a.X * b.Y - a.Y * b.X).Sum()) / 2;
    }

    // The greatest distance from the outlines to the edges between ink and white, or from those to the outlines.
    private static double Distance(bool[] mask, int size, List<TraceCurve> curves)
    {
        bool Ink(int x, int y) => (uint)x < (uint)size && (uint)y < (uint)size && mask[y * size + x];
        var edges = new List<(Pt A, Pt B)>();
        for (var y = 0; y <= size; y++)
            for (var x = 0; x <= size; x++)
            {
                if (Ink(x, y) != Ink(x - 1, y)) edges.Add((new Pt(x, y), new Pt(x, y + 1)));
                if (Ink(x, y) != Ink(x, y - 1)) edges.Add((new Pt(x, y), new Pt(x + 1, y)));
            }
        var lines = new List<(Pt A, Pt B)>();
        foreach (var points in curves.Select(Flat))
        {
            Assert.All(points, p => Assert.True(double.IsFinite(p.X) && double.IsFinite(p.Y)));
            Assert.InRange(IconTrace.PolylineDistance([points[^1]], [points[0], points[0]]), 0, 1e-9);     // closed
            lines.AddRange(points.Zip(points.Skip(1)));
        }
        static double Far(List<(Pt A, Pt B)> from, List<(Pt A, Pt B)> to) =>
            from.SelectMany(s => new[] { s.A, (s.A + s.B) * 0.5, s.B }).Max(p => to.Min(t => Near(p, t.A, t.B)));
        static double Near(Pt p, Pt a, Pt b)
        {
            Pt side = b - a, off = p - a;
            var t = Math.Clamp((off.X * side.X + off.Y * side.Y) / Math.Max(side.X * side.X + side.Y * side.Y, 1e-18), 0, 1);
            var d = off - side * t;
            return Math.Sqrt(d.X * d.X + d.Y * d.Y);
        }
        return Math.Max(Far(edges, lines), Far(lines, edges));
    }
}
