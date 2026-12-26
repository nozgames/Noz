//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the part of a close picture goes with, for whoever keeps what it showed: the triangles that MeshBacks.Reached names, and how
//  much nearer than a front a back has to be. That goes with the size of the whole mesh, and with any between Least and Most the
//  picture is the same.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class MeshBacksPartTests
{
    private const int Size = 300, Margin = 8;
    private const float Reach = 0.15f;
    private static readonly Vector3 Middle = new(0f, 1f, 0f);
    private static readonly Vector3[] Eyes = [.. Enumerable.Range(0, 24).Select(i => Vector3.Normalize(new Vector3(MathF.Sin(i * 0.9f), 0.4f * MathF.Sin(i * 2.1f), MathF.Cos(i * 0.9f))))];

    // A pipe with eight sides that looks out, and one round it that looks in and stands off by half a millimetre. far: how high a triangle stands that no picture shows.
    private static List<(Vector3 A, Vector3 B, Vector3 C)> Body(float far)
    {
        var all = new List<(Vector3, Vector3, Vector3)>();
        foreach (var (radius, turned) in new[] { (0.1f, false), (0.1005f, true) })
            for (var row = 0; row < 40; row++)
                for (var side = 0; side < 8; side++)
                {
                    Vector3 At(int r, int s) => new(radius * MathF.Cos(-s * MathF.Tau / 8f), r * 0.05f, radius * MathF.Sin(-s * MathF.Tau / 8f));
                    var (a, b, c, d) = (At(row, side), At(row, side + 1), At(row + 1, side + 1), At(row + 1, side));
                    all.Add(turned ? (a, c, b) : (a, b, c));
                    all.Add(turned ? (a, d, c) : (a, c, d));
                }
        all.Add((new(-0.2f, far, -0.2f), new(0f, far, 0.2f), new(0.2f, far, -0.2f)));
        return all;
    }

    private static MeshBacks Of(List<(Vector3 A, Vector3 B, Vector3 C)> body) => new([.. body.SelectMany(t => new[] { t.A, t.B, t.C })], [.. Enumerable.Range(0, body.Count * 3)], [.. Enumerable.Range(0, body.Count)]);

    // Some faces of the inner pipe, at the middle.
    private static bool[] Asked(int count) => [.. Enumerable.Range(0, count).Select(t => t is >= 19 * 16 and < 19 * 16 + 6)];

    private static List<int> Reached(MeshBacks mesh, Vector3 eye, int count)
    {
        var into = new List<int>();
        mesh.Reached(eye, Size, Middle, Reach, Asked(count), Margin, new MeshBacks.Scratch(), into);
        return into;
    }

    private static MeshBacks.Picture Draw(MeshBacks mesh, Vector3 eye, int count) => mesh.Draw(eye, Size, Middle, Reach, Asked(count), Margin, new MeshBacks.Scratch())!;

    private static List<(int Face, bool Back, float Depth)> Pixels(MeshBacks.Picture p)
    {
        var all = new List<(int, bool, float)>();
        for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
            for (var i = y * p.Width + p.Part.FromX; i <= y * p.Width + p.Part.ToX; i++) all.Add(p.Face[i] < 0 ? (-1, false, 0f) : (p.Face[i], p.Back[i], p.Depth[i]));
        return all;
    }

    // Eight pixels are drawn at a time: each has to be, to the last bit, what it is by itself.
    [Fact]
    public void EveryPixelIsWhatItIsByItself()
    {
        var body = Body(2.2f);
        var mesh = Of(body);
        var backs = 0;
        foreach (var eye in Eyes)
        {
            var p = Draw(mesh, eye, body.Count);
            Vector3 Flat(Vector3 at) => new((Vector3.Dot(at, p.Right) - p.Left) / p.Pixel - 0.5f, (Vector3.Dot(at, p.Up) - p.Bottom) / p.Pixel - 0.5f, Vector3.Dot(at, eye));
            var flat = body.Select(t => (A: Flat(t.A), B: Flat(t.B), C: Flat(t.C))).ToArray();
            var alone = new List<(int Face, bool Back, float Depth)>();
            for (var y = p.Part.FromY; y <= p.Part.ToY; y++)
                for (var x = p.Part.FromX; x <= p.Part.ToX; x++)
                {
                    var (front, back, ahead, behind) = (float.MinValue, float.MinValue, -1, -1);
                    for (var t = 0; t < flat.Length; t++)
                    {
                        var (a, b, c) = flat[t];
                        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                        if (MathF.Abs(area) < 1e-6f || x < MathF.Min(a.X, MathF.Min(b.X, c.X)) || x > MathF.Max(a.X, MathF.Max(b.X, c.X)) || y < MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) || y > MathF.Max(a.Y, MathF.Max(b.Y, c.Y))) continue;
                        var scale = 1f / area;
                        var wa = ((b.X - x) * (c.Y - y) - (c.X - x) * (b.Y - y)) * scale;
                        var wb = ((c.X - x) * (a.Y - y) - (a.X - x) * (c.Y - y)) * scale;
                        var wc = 1f - wa - wb;
                        if (wa < -1e-5f || wb < -1e-5f || wc < -1e-5f) continue;
                        var z = wa * a.Z + wb * b.Z + wc * c.Z;
                        if (area > 0f && z > front) (front, ahead) = (z, t);
                        if (area < 0f && z > back) (back, behind) = (z, t);
                    }
                    var turned = behind >= 0 && back > front + p.Near;
                    if (turned) backs++;
                    alone.Add(turned ? (behind, true, back) : ahead < 0 ? (-1, false, 0f) : (ahead, false, front));
                }
            Assert.Equal(alone, Pixels(p));
        }
        Assert.True(backs > 100, $"only {backs} pixels show a back");
    }

    [Fact]
    public void ThePictureIsOfTheTrianglesReachedAlone()
    {
        var body = Body(2.5f);
        var mesh = Of(body);
        foreach (var eye in Eyes)
        {
            var reached = Reached(mesh, eye, body.Count).ToHashSet();
            Assert.InRange(reached.Count, 1, body.Count - 100);
            // Every other one is somewhere else, but the last, which makes the mesh as large as it is, and those asked for, which say which part it is.
            var asked = Asked(body.Count);
            var other = Of([.. body.Select((t, i) => reached.Contains(i) || asked[i] || i == body.Count - 1 ? t : (new Vector3(0f, 0f, 0f), new Vector3(0.01f, 0f, 0f), new Vector3(0f, 0f, 0.01f)))]);
            Assert.Equal(Pixels(Draw(mesh, eye, body.Count)), Pixels(Draw(other, eye, body.Count)));
        }
    }

    [Fact]
    public void BetweenLeastAndMostThePictureIsTheSame()
    {
        var (held, broke) = (0, 0);
        var body = Body(2.2f);
        var mesh = Of(body);
        foreach (var far in new[] { 2.21f, 2.4f, 2.8f, 3.5f, 5f, 9f })
        {
            var larger = Of(Body(far));
            foreach (var eye in Eyes)
            {
                Assert.Equal(Reached(mesh, eye, body.Count), Reached(larger, eye, body.Count));
                var (was, now) = (Draw(mesh, eye, body.Count), Draw(larger, eye, body.Count));
                Assert.Equal(larger.Closely, now.Near);
                var same = Pixels(was).SequenceEqual(Pixels(now));
                if (now.Near > was.Least && now.Near < was.Most)
                {
                    held++;
                    Assert.True(same, $"a mesh {far} m high, from {eye}: {now.Near} is between {was.Least} and {was.Most}, and the picture is another");
                }
                else if (!same) broke++;
            }
        }
        // Else it proves nothing.
        Assert.True(held > 20, $"only {held} hold");
        Assert.True(broke > 5, $"only {broke} are another picture");
    }
}
