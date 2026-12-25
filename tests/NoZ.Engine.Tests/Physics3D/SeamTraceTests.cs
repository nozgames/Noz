//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mover along a wall, a floor or a ceiling made of several solids: the seams, where their flush
//  faces meet, don't stop it. And a mover never gets into a solid, checked against every triangle in
//  double.
//

using System.Numerics;
using Xunit;

namespace NoZ.Engine.Tests;

// CollisionWorld is one for the process.
[Collection("Alone")]
public class SeamTraceTests : IDisposable
{
    public enum Solids { Boxes, Meshes, Merged }

    private static readonly uint[] BoxIndices =
    [
        0, 2, 3, 0, 3, 1, 4, 5, 7, 4, 7, 6, 0, 1, 5, 0, 5, 4,
        2, 6, 7, 2, 7, 3, 0, 4, 6, 0, 6, 2, 1, 3, 7, 1, 7, 5,
    ];

    private readonly List<Vector3> _corners = [];       // of every triangle in the world

    public SeamTraceTests()
    {
        if (!CollisionWorld.IsInitialized)
            CollisionWorld.Init(256);
        CollisionWorld.Clear();
    }

    public void Dispose() => CollisionWorld.Clear();

    private static float Next(Random random, float from, float to) => from + (to - from) * (float)random.NextDouble();

    // The boxes [Min, Max] placed by `place`; as box shapes only when that turns by right angles.
    private void Build(Solids kind, Matrix4x4 place, params (Vector3 Min, Vector3 Max)[] boxes)
    {
        CollisionWorld.Clear();
        _corners.Clear();
        var positions = new List<Vector3>();
        var indices = new List<uint>();
        var pieces = new List<int>();
        foreach (var (min, max) in boxes)
        {
            var p = new Vector3[8];
            for (var i = 0; i < 8; i++)
                p[i] = Vector3.Transform(new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z), place);
            foreach (var i in BoxIndices)
                _corners.Add(p[i]);
            if (kind == Solids.Boxes)
                CollisionWorld.AddBox(p[0], p[7], 0, 1);
            else if (kind == Solids.Meshes)
                CollisionWorld.AddMesh(p, BoxIndices, Matrix4x4.Identity, 0, 1);
            pieces.Add(indices.Count / 3);
            indices.AddRange(BoxIndices.Select(i => i + (uint)positions.Count));
            positions.AddRange(p);
        }
        if (kind == Solids.Merged)
            CollisionWorld.AddMesh(positions.ToArray(), indices.ToArray(), Matrix4x4.Identity, pieces.ToArray(), 0, 1);
    }

    private static TraceResult Trace(Vector3 start, Vector3 end, Vector3 half)
    {
        CollisionWorld.Trace(out var tr, start, end, -half, half, 1);
        return tr;
    }

    // Local Z is the front's normal: a wall, a floor, a ceiling, lying or turned in its plane.
    private static Matrix4x4 Place(Random random, int n, bool turned)
    {
        Matrix4x4[] fronts =
        [
            Matrix4x4.Identity,
            new(0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1),
            new(1, 0, 0, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1),
            new(0, 1, 0, 0, -1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1),
            new(0, 0, 1, 0, -1, 0, 0, 0, 0, -1, 0, 0, 0, 0, 0, 1),
        ];
        var place = fronts[n % fronts.Length];
        if (turned)
            place *= n % 2 == 0
                ? Matrix4x4.CreateRotationY(Next(random, 0f, 6.28f))
                : Matrix4x4.CreateFromYawPitchRoll(Next(random, 0f, 6.28f), Next(random, -1.5f, 1.5f), Next(random, -1.5f, 1.5f));
        var far = n % 3 == 0 ? 1f : n % 3 == 1 ? 40f : 400f;
        return place * Matrix4x4.CreateTranslation(Next(random, -far, far), Next(random, -far, far) * 0.1f, Next(random, -far, far));
    }

    private static Vector3 Way(Vector3 axis, Matrix4x4 place) => Vector3.Normalize(Vector3.TransformNormal(axis, place));

    private static float Reach(Vector3 way, Vector3 half) => Vector3.Dot(Vector3.Abs(way), half);

    // Every step of a slide along the front from just before the seam to past it: what stops the mover
    // is the front, never the hidden side of the next solid.
    [Theory]
    [InlineData(Solids.Boxes, false)]
    [InlineData(Solids.Meshes, false)]
    [InlineData(Solids.Merged, false)]
    [InlineData(Solids.Meshes, true)]
    [InlineData(Solids.Merged, true)]
    public void AFlushSeamDoesNotStopAMover(Solids kind, bool turned)
    {
        var random = new Random(17 + (int)kind * 2 + (turned ? 1 : 0));
        var (moves, stopped, first) = (0, 0, "");
        for (var n = 0; n < 300; n++)
        {
            var place = Place(random, n, turned);
            var (low, high, deep) = (-Next(random, 1f, 3f), Next(random, 1f, 3f), -Next(random, 0.05f, 2f));
            var before = (new Vector3(-Next(random, 2f, 6f), low, deep), new Vector3(0f, high, 0f));
            var after = (new Vector3(0f, low, deep), new Vector3(Next(random, 0.05f, 4f), high, 0f));
            Build(kind, place, n % 2 == 0 ? [before, after] : [after, before]);
            Vector3 front = Way(Vector3.UnitZ, place), along = Way(Vector3.UnitX, place);
            var half = new Vector3(Next(random, 0.02f, 0.6f), Next(random, 0.02f, 0.9f), Next(random, 0.02f, 0.6f));
            for (var i = 0; i < 120; i++)
            {
                // At rest before the first solid, as a trace leaves the mover, its leading side at the seam.
                var gap = i % 2 == 0 ? Next(random, 0f, 0.004f) : Next(random, -0.02f, 0.05f);
                var at = Vector3.Transform(new Vector3(-gap, Next(random, -0.5f, 0.5f), 0f), place) -
                    along * Reach(along, half) + front * (Reach(front, half) + Next(random, 0.01f, 0.3f));
                var rest = Trace(at, at - front, half);
                if (!rest.Hit || rest.StartSolid || Vector3.Dot(rest.Normal, front) < 0.999f)
                    continue;       // a turned one can come to the front's own rim

                var into = i % 3 == 0 ? Next(random, 0f, 0.01f) : Next(random, 0f, 1.3f);
                var move = (along * MathF.Cos(into) - front * MathF.Sin(into)) * MathF.Pow(10f, Next(random, -4f, -0.5f));
                var tr = Trace(rest.EndPos, rest.EndPos + move, half);
                moves++;
                if (!tr.StartSolid && (!tr.Hit || Vector3.Dot(tr.Normal, front) > 0.99f))
                    continue;
                stopped++;
                if (first == "")
                    first = $"half {half} at {rest.EndPos} by {move}: {tr.Normal} at {tr.Fraction}, the front is {front}";
            }
        }
        Assert.True(moves > 30000);
        Assert.True(stopped == 0, $"{stopped} of {moves} stopped by the seam: {first}");
    }

    // A slide from beside the seam, of boxes and points, gets as far along the wall as it is long.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlideGoesPastTheSeam(bool point)
    {
        var random = new Random(5);
        for (var n = 0; n < 400; n++)
        {
            var place = Place(random, n, turned: false);
            var before = (new Vector3(-4f, -2f, -1f), new Vector3(0f, 2f, 0f));
            var after = (new Vector3(0f, -2f, -1f), new Vector3(4f, 2f, 0f));
            Build(n % 2 == 0 ? Solids.Boxes : Solids.Merged, place, n % 4 < 2 ? [before, after] : [after, before]);
            Vector3 front = Way(Vector3.UnitZ, place), along = Way(Vector3.UnitX, place);
            var half = point ? Vector3.Zero : new Vector3(0.4f, 0.8f, 0.4f);
            var at = Vector3.Transform(new Vector3(-Next(random, 0f, 0.004f), 0f, 0.02f), place) - along * Reach(along, half) + front * Reach(front, half);
            at = Trace(at, at - front, half).EndPos;
            var into = Next(random, 0.05f, 1.2f);
            var step = (along * MathF.Cos(into) - front * MathF.Sin(into)) * Next(random, 0.001f, 0.04f);
            var from = Vector3.Dot(at, along);
            for (var i = 0; i < 40; i++)
            {
                var tr = Trace(at, at + step, half);
                at = tr.EndPos;
                if (tr.Hit)
                    at = Trace(at, at + (step - tr.Normal * Vector3.Dot(step, tr.Normal) * 1.0001f) * (1f - tr.Fraction), half).EndPos;
            }
            var went = Vector3.Dot(at, along) - from;
            Assert.True(went > 0.95f * 40f * Vector3.Dot(step, along), $"{n}: went {went} of {40f * Vector3.Dot(step, along)}");
        }
    }

    // A corner of three solids: two floor slabs under a wall, the mover in the corner between them.
    [Theory]
    [InlineData(Solids.Boxes)]
    [InlineData(Solids.Meshes)]
    [InlineData(Solids.Merged)]
    public void ASeamInACornerDoesNotStopAMover(Solids kind)
    {
        var random = new Random(23);
        for (var n = 0; n < 300; n++)
        {
            var place = Place(random, n, turned: kind != Solids.Boxes && n % 2 == 0);
            (Vector3, Vector3)[] solids =
            [
                (new Vector3(-4f, -1f, 0f), new Vector3(0f, 0f, 4f)),
                (new Vector3(0f, -1f, 0f), new Vector3(4f, 0f, 4f)),
                (new Vector3(-4f, -1f, -1f), new Vector3(4f, 3f, 0f)),
            ];
            random.Shuffle(solids);
            Build(kind, place, solids);
            Vector3 along = Way(Vector3.UnitX, place), floor = Way(Vector3.UnitY, place), wall = Way(Vector3.UnitZ, place);
            var half = new Vector3(Next(random, 0.05f, 0.6f), Next(random, 0.05f, 0.9f), Next(random, 0.05f, 0.6f));
            for (var i = 0; i < 60; i++)
            {
                var at = Vector3.Transform(new Vector3(-Next(random, 0f, i % 2 == 0 ? 0.004f : 0.05f), 0f, 0f), place) -
                    along * Reach(along, half) + floor * (Reach(floor, half) + 0.1f) + wall * (Reach(wall, half) + 0.1f);
                at = Trace(at, at - wall, half).EndPos;
                at = Trace(at, at - floor, half).EndPos;
                var move = (along - floor * Next(random, 0f, 1.5f) - wall * Next(random, 0f, 1.5f)) * MathF.Pow(10f, Next(random, -3.5f, -0.8f));
                var tr = Trace(at, at + move, half);
                Assert.False(tr.StartSolid);
                Assert.True(!tr.Hit || MathF.Max(Vector3.Dot(tr.Normal, floor), Vector3.Dot(tr.Normal, wall)) > 0.99f,
                    $"{n}: {tr.Normal} at {tr.Fraction}, along {along}");
            }
        }
    }

    // Not flush: the second solid stands out by a centimetre and more, and stops the mover head on.
    [Theory]
    [InlineData(Solids.Boxes)]
    [InlineData(Solids.Merged)]
    public void AStepInTheWallStopsAMover(Solids kind)
    {
        var random = new Random(31);
        for (var n = 0; n < 2000; n++)
        {
            var place = Place(random, n, turned: false);
            Build(kind, place, (new Vector3(-4f, -2f, -1f), new Vector3(0f, 2f, 0f)), (new Vector3(0f, -2f, -1f), new Vector3(4f, 2f, Next(random, 0.01f, 0.5f))));
            Vector3 front = Way(Vector3.UnitZ, place), along = Way(Vector3.UnitX, place);
            var half = new Vector3(0.4f, 0.8f, 0.3f);
            var at = Vector3.Transform(new Vector3(-Next(random, 0.01f, 0.5f), 0f, 0.004f), place) - along * Reach(along, half) + front * Reach(front, half);
            var tr = Trace(at, at + along, half);
            Assert.True(tr.Hit && Vector3.Dot(tr.Normal, along) < -0.999f, $"{n}: {tr.Normal} at {tr.Fraction}");
        }
    }

    // ------------------------------------------------------------------ against every triangle, in double

    private readonly record struct Exact(double X, double Y, double Z)
    {
        public static Exact Of(Vector3 v) => new(v.X, v.Y, v.Z);
        public static Exact operator -(Exact a, Exact b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public double Dot(Exact b) => X * b.X + Y * b.Y + Z * b.Z;
        public Exact Cross(Exact b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    }

    // Whether the box is deeper than `within` in a triangle anywhere on its way.
    private bool GoesInto(Vector3 start, Vector3 end, Vector3 half, double within)
    {
        var (from, to, size) = (Exact.Of(start), Exact.Of(end), Exact.Of(half));
        var (sweepMin, sweepMax) = (Vector3.Min(start, end) - half, Vector3.Max(start, end) + half);
        Span<Exact> axes = stackalloc Exact[13];
        for (var i = 0; i < _corners.Count; i += 3)
        {
            if (!BoxTrace.Overlaps(sweepMin, sweepMax,
                    Vector3.Min(_corners[i], Vector3.Min(_corners[i + 1], _corners[i + 2])),
                    Vector3.Max(_corners[i], Vector3.Max(_corners[i + 1], _corners[i + 2]))))
                continue;
            var (a, b, c) = (Exact.Of(_corners[i]), Exact.Of(_corners[i + 1]), Exact.Of(_corners[i + 2]));
            Span<Exact> sides = [b - a, c - b, a - c];
            axes[0] = sides[0].Cross(c - a);
            for (var k = 0; k < 3; k++)
            {
                var unit = new Exact(k == 0 ? 1 : 0, k == 1 ? 1 : 0, k == 2 ? 1 : 0);
                axes[1 + k] = unit;
                for (var s = 0; s < 3; s++)
                    axes[4 + k * 3 + s] = sides[s].Cross(unit);
            }
            var (enter, leave) = (0.0, 1.0);
            foreach (var axis in axes)
            {
                var length = Math.Sqrt(axis.Dot(axis));
                if (length < 1e-9)
                    continue;
                var (pa, pb, pc) = (axis.Dot(a) / length, axis.Dot(b) / length, axis.Dot(c) / length);
                var reach = (Math.Abs(axis.X) * size.X + Math.Abs(axis.Y) * size.Y + Math.Abs(axis.Z) * size.Z) / length;
                var low = Math.Min(pa, Math.Min(pb, pc)) - reach + within;
                var high = Math.Max(pa, Math.Max(pb, pc)) + reach - within;
                var (s0, s1) = (axis.Dot(from) / length, axis.Dot(to) / length);
                if (low >= high || (s0 <= low && s1 <= low) || (s0 >= high && s1 >= high))
                {
                    leave = -1.0;
                    break;
                }
                if (s0 == s1)
                    continue;
                var (t0, t1) = ((low - s0) / (s1 - s0), (high - s0) / (s1 - s0));
                enter = Math.Max(enter, Math.Min(t0, t1));
                leave = Math.Min(leave, Math.Max(t0, t1));
            }
            if (enter < leave)
                return true;
        }
        return false;
    }

    // Turned solids, thin walls and flush pairs among them: from afar at their edges and corners, then
    // on in small steps along what was hit.
    [Fact]
    public void AMoverNeverGetsIntoASolid()
    {
        var random = new Random(41);
        var (moves, into, first) = (0, 0, "");
        for (var n = 0; n < 60; n++)
        {
            var place = Place(random, 0, turned: n % 3 != 0);
            var boxes = new (Vector3, Vector3)[10];
            for (var i = 0; i < boxes.Length; i += 2)
            {
                var min = new Vector3(Next(random, -3f, 2f), Next(random, -2f, 1f), Next(random, -3f, 2f));
                var max = min + new Vector3(Next(random, 0.2f, 2f), Next(random, 0.2f, 2f), i % 4 == 0 ? Next(random, 0.002f, 0.03f) : Next(random, 0.1f, 1f));
                boxes[i] = (min, max);
                boxes[i + 1] = (min with { X = max.X }, max with { X = max.X + Next(random, 0.05f, 1f) });
            }
            Build(n % 3 == 0 ? Solids.Boxes : Solids.Merged, place, boxes);
            for (var i = 0; i < 600; i++)
            {
                var half = new Vector3(Next(random, 0.002f, 0.6f), Next(random, 0.002f, 0.9f), Next(random, 0.002f, 0.6f));
                var way = Vector3.Normalize(new Vector3(Next(random, -1f, 1f), Next(random, -1f, 1f), Next(random, -1f, 1f)));
                var t = random.Next(_corners.Count / 3) * 3;
                var at = Vector3.Lerp(_corners[t + random.Next(3)], _corners[t + random.Next(3)], (float)random.NextDouble()) +
                    half * new Vector3(random.Next(3) - 1, random.Next(3) - 1, random.Next(3) - 1);
                var (start, end) = (at - way * Next(random, 0.02f, 6f), at + way * Next(random, 0f, 6f));
                for (var k = 0; k < 4; k++)
                {
                    var tr = Trace(start, end, half);
                    if (tr.StartSolid)
                        break;
                    moves++;
                    if (GoesInto(start, tr.EndPos, half, 4e-5))
                    {
                        into++;
                        if (first == "")
                            first = $"half {half} from {start} to {end}: ends at {tr.EndPos}, {tr.Normal}";
                    }
                    var step = new Vector3(Next(random, -1f, 1f), Next(random, -1f, 1f), Next(random, -1f, 1f)) * MathF.Pow(10f, Next(random, -3.5f, -0.3f));
                    start = tr.EndPos;
                    end = start + step - tr.Normal * Vector3.Dot(step, tr.Normal);
                }
            }
        }
        Assert.True(into == 0, $"{into} of {moves} got into a solid: {first}");
    }
}
