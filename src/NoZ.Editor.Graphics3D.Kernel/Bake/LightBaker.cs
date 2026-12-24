//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The light bake (docs/BakedLight.md): for every texel of a level's charts (BakeCharts)
//  and every probe, the light that does not come straight from the sun or a lamp.
//
//  Three layers, each linear light for sources of strength 1, so a level's sky, sun and lamp
//  settings can change without baking again (BakeLook puts them together):
//
//      Sky     what reaches it from the sky, straight and off other surfaces; an open floor: 1
//      Sun     sunlight off other surfaces, for a white sun of strength 1
//      Lamp    lamplight off other surfaces, and what glowing surfaces give off
//
//  and, for each lamp, how much of it a texel sees (Mask: four channels; lamps that reach a
//  common texel have different ones), so the game keeps its live lamps (their colour, falloff and
//  flicker, a brazier that goes out) and only loses the light that went through walls.
//
//  How: the layers are gathered. Each pass casts one fixed set of rays a texel (cosine weighted
//  about its normal) and reads the light the pass before left on what they hit; the last pass
//  casts the most. The set is the same for every texel of a direction, so there is no noise to
//  remove: what is left is far below a display step and smooth, and two pieces side by side in a
//  plane get the same numbers to the bit (BakeCharts' lattice does the rest).
//
//  A texel's point can be inside another piece (walls stand in the ground, stones in walls). One
//  whose rays first meet back faces is not used: it tries other points on its face within the
//  texel, and with none free takes its value from the valid texels around it.
//
//  Nothing is random and every texel is computed on its own from the pass before: the same bytes
//  for any number of threads. Change Version with the maths.
//

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

public sealed record BakeSettings
{
    public float Texel { get; init; } = 0.1f;       // metres
    public int Bounces { get; init; } = 4;          // passes; the last is the final one
    public int BounceRays { get; init; } = 256;     // a texel, in the passes before the last
    public int FinalRays { get; init; } = 1024;
    public int SunRays { get; init; } = 16;
    public int LampRays { get; init; } = 48;
    public float LampSize { get; init; } = 0.15f;   // metres: a lamp's radius, what makes its shadows soft
    public float LampFixture { get; init; } = 0.7f; // pieces wholly this near a lamp hold it: they cast no shadow from it
    public float ProbeSpacing { get; init; } = 1.5f;
    public int ProbeRays { get; init; } = 1024;
    public float SkyShape { get; init; } = 0.5f;    // how much the sky's own colours show in its light (0: one colour)
    public float Bias { get; init; } = 0.004f;      // metres off the surface a ray starts
    public int MaxThreads { get; init; } = -1;

    // Coarser than a level is kept with, in any way.
    public bool IsDraft => Texel > Full.Texel + 1e-4f || Bounces < Full.Bounces || BounceRays < Full.BounceRays || FinalRays < Full.FinalRays ||
                           SunRays < Full.SunRays || LampRays < Full.LampRays || ProbeRays < Full.ProbeRays || ProbeSpacing > Full.ProbeSpacing + 1e-4f;
    private static readonly BakeSettings Full = new();

    // For looking at a change quickly (tests, trials): coarse and a little uneven.
    public static readonly BakeSettings Draft = new() { Texel = 0.2f, Bounces = 2, BounceRays = 64, FinalRays = 128, LampRays = 12, ProbeRays = 128 };
}

public readonly record struct BakeProgress(string Stage, float Fraction);

public sealed class BakeStats
{
    public int Triangles, Charts, Texels, TexelsRead, TexelsInside, Probes, ProbesValid, LampChannelsShared;
    public long Rays;
    public List<(string Stage, double Milliseconds)> Stages = [];
    public double Milliseconds => Stages.Sum(s => s.Milliseconds);
}

public sealed class BakeResult
{
    public required BakeSettings Settings;
    public required BakeCharts Charts;
    // Per texel, linear.
    public Vector3[] Sky = [], Sun = [], Lamp = [];
    public uint[] Mask = [];                // four 8-bit channels, 255: sees its lamp whole
    public bool[] Valid = [];               // computed, not filled in
    public int[] LampChannel = [];          // a lamp's channel in Mask, -1: none (never hidden)
    public required BakeProbes Probes;
    public BakeStats Stats = new();
}

public static class LightBaker
{
    public const int Version = 2;

    private const float BackLimit = 0.12f;      // more back faces than this: inside something
    private const int ValidityRays = 64;
    private const float MaxAlbedo = 0.85f;      // linear: keeps the bounces from building up

    // Runs on the caller's thread and its own workers until done; throws OperationCanceledException
    // soon after the token is cancelled.
    public static BakeResult Bake(BakeScene scene, BakeSettings settings, IProgress<BakeProgress>? progress = null, CancellationToken token = default) =>
        new Run(scene, settings, progress, token).Bake();

    // Cosine-weighted Fibonacci directions about +Z.
    public static Vector3[] Hemisphere(int count)
    {
        var d = new Vector3[count];
        var golden = MathF.PI * (3f - MathF.Sqrt(5f));
        for (var i = 0; i < count; i++)
        {
            var r = MathF.Sqrt((i + 0.5f) / count);
            var (sin, cos) = MathF.SinCos(i * golden);
            d[i] = new Vector3(r * cos, r * sin, MathF.Sqrt(MathF.Max(1f - r * r, 0f)));
        }
        return d;
    }

    // Even directions over the whole sphere.
    public static Vector3[] Sphere(int count)
    {
        var d = new Vector3[count];
        var golden = MathF.PI * (3f - MathF.Sqrt(5f));
        for (var i = 0; i < count; i++)
        {
            var y = 1f - 2f * (i + 0.5f) / count;
            var r = MathF.Sqrt(MathF.Max(1f - y * y, 0f));
            var (sin, cos) = MathF.SinCos(i * golden);
            d[i] = new Vector3(r * cos, y, r * sin);
        }
        return d;
    }

    // Two axes about n, the same for every face in a plane (rounding never turns them round).
    public static void Frame(Vector3 n, out Vector3 s, out Vector3 t)
    {
        var up = MathF.Abs(n.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        s = Vector3.Normalize(Vector3.Cross(up, n));
        t = Vector3.Cross(n, s);
    }

    // The sky's light by direction, scaled so an open floor receives 1 in every channel.
    public readonly struct SkyLight
    {
        private readonly Vector3 _horizon, _zenith, _ground;
        private readonly float _curve, _shape;

        public SkyLight(BakeScene scene, float shape)
        {
            _curve = MathF.Max(scene.SkyCurve, 0.05f);
            _shape = Math.Clamp(shape, 0f, 1f);
            _horizon = BakeScene.Linear(scene.SkyHorizon);
            _zenith = BakeScene.Linear(scene.SkyZenith);
            _ground = scene.Ground;
            var sum = Vector3.Zero;
            const int n = 256;
            for (var i = 0; i < n; i++)
                sum += Vector3.Lerp(_horizon, _zenith, MathF.Pow(MathF.Sqrt((i + 0.5f) / n), _curve));     // cosine weighted elevations
            var scale = Vector3.One / Vector3.Max(sum / n, new Vector3(1e-4f));
            _horizon *= scale;
            _zenith *= scale;
        }

        public Vector3 Radiance(Vector3 direction)
        {
            if (direction.Y <= 0f) return _ground;
            var c = Vector3.Lerp(_horizon, _zenith, MathF.Pow(direction.Y, _curve));
            return Vector3.Lerp(Vector3.One, c, _shape);
        }
    }

    // A glowing piece: its light is asked of it (few rays would find it), its triangles as points.
    private struct Glow
    {
        public Vector3 Min, Max;
        public Vector3[] Points, Normals, Powers;       // radiance times area
        public int Instance;
    }

    private sealed class Run(BakeScene scene, BakeSettings settings, IProgress<BakeProgress>? progress, CancellationToken token)
    {
        private readonly BakeStats _stats = new();
        private readonly SkyLight _sky = new(scene, settings.SkyShape);
        private BakeRayTree _tree = null!;
        private int[] _casterTriangle = [];     // a tree triangle's number in the scene
        private int[] _casterInstance = [];
        private Vector3[] _albedo = [];         // linear, per vertex
        private BakeCharts _charts = null!;
        private int[] _texels = [];             // the ones some triangle reads, chart by chart
        private Vector3[] _point = [], _normal = [];
        private bool[] _valid = [];
        private Vector3[] _skyOut = [], _sunOut = [], _lampOut = [];    // the pass before
        private Vector3[] _sunDirect = [], _lampDirect = [];
        private Glow[] _glows = [];
        private bool[][] _fixture = [];         // per lamp, the pieces that hold it
        private Vector3[] _ball = [];
        private long _rays;

        private ParallelOptions Options => new() { CancellationToken = token, MaxDegreeOfParallelism = settings.MaxThreads };

        private void Stage(string name, float from, float to, Action<Action<float>> work)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new BakeProgress(name, from));
            var watch = Stopwatch.StartNew();
            work(f => progress?.Report(new BakeProgress(name, from + (to - from) * Math.Clamp(f, 0f, 1f))));
            _stats.Stages.Add((name, watch.Elapsed.TotalMilliseconds));
        }

        private void Each(int count, int batch, Action<float> report, Action<int, int> work)
        {
            var batches = (count + batch - 1) / batch;
            var done = 0;
            var last = 0;
            Parallel.For(0, batches, Options, b =>
            {
                work(b * batch, Math.Min(count, (b + 1) * batch));
                var n = Interlocked.Increment(ref done);
                var step = (int)(n * 50L / batches);
                if (step <= Volatile.Read(ref last)) return;
                Volatile.Write(ref last, step);
                report(n / (float)batches);
            });
        }

        public BakeResult Bake()
        {
            Stage("charts", 0f, 0.02f, _ => _charts = BakeCharts.Build(scene, settings.Texel, token));
            Stage("ray tree", 0.02f, 0.04f, _ => BuildTree());
            try
            {
                Stage("texels", 0.04f, 0.1f, r =>
                {
                    PlaceTexels(r);
                    ShrinkBuried();
                });
                Stage("direct light", 0.1f, 0.15f, DirectLight);
                var passes = Math.Max(settings.Bounces, 1);
                var cost = settings.BounceRays * (passes - 1) + settings.FinalRays;
                var at = 0.15f;
                for (var pass = 0; pass < passes; pass++)
                {
                    var final = pass == passes - 1;
                    var rays = final ? settings.FinalRays : settings.BounceRays;
                    var next = at + 0.7f * rays / cost;
                    Stage(final ? "final gather" : $"bounce {pass + 1}", at, next, r => Gather(rays, final, r));
                    at = next;
                }
                uint[] mask = [];
                int[] channels = [];
                Stage("lamps", 0.85f, 0.93f, r => mask = LampMask(out channels, r));
                BakeProbes probes = null!;
                Stage("probes", 0.93f, 1f, r => probes = FillProbes(channels, r));
                FillBuried(probes, mask);
                _stats.Triangles = scene.TriangleCount;
                _stats.Charts = _charts.Charts.Length;
                _stats.Texels = _charts.TexelCount;
                _stats.TexelsRead = _texels.Length;
                _stats.Rays = _rays;
                return new BakeResult
                {
                    Settings = settings, Charts = _charts, Sky = _skyOut, Sun = _sunOut, Lamp = _lampOut, Mask = mask, Valid = _valid,
                    LampChannel = channels, Probes = probes, Stats = _stats,
                };
            }
            finally
            {
                _tree.Dispose();
            }
        }

        private void BuildTree()
        {
            var corners = new List<Vector3>(scene.Index.Length);
            var triangles = new List<int>();
            for (var t = 0; t < scene.TriangleCount; t++)
            {
                if (!scene.Instances[scene.TriangleInstance[t]].Casts) continue;
                triangles.Add(t);
                for (var k = 0; k < 3; k++) corners.Add(scene.Position[scene.Index[t * 3 + k]]);
            }
            _tree = new BakeRayTree(CollectionsMarshal.AsSpan(corners));
            _casterTriangle = triangles.ToArray();
            _casterInstance = triangles.Select(t => scene.TriangleInstance[t]).ToArray();
            _albedo = new Vector3[scene.Color.Length];
            for (var i = 0; i < _albedo.Length; i++) _albedo[i] = Vector3.Min(BakeScene.Linear(scene.Color[i]), new Vector3(MaxAlbedo));
            _ball = Sphere(settings.LampRays);

            _fixture = new bool[scene.Lamps.Length][];
            for (var l = 0; l < scene.Lamps.Length; l++)
            {
                var lamp = scene.Lamps[l];
                _fixture[l] = scene.Instances.Select(i =>
                {
                    var far = Vector3.Max(Vector3.Abs(i.Min - lamp.Position), Vector3.Abs(i.Max - lamp.Position));
                    return far.X <= settings.LampFixture && far.Y <= settings.LampFixture * 1.5f && far.Z <= settings.LampFixture;
                }).ToArray();
            }
            _glows = Glows();
        }

        private Glow[] Glows()
        {
            var result = new List<Glow>();
            for (var n = 0; n < scene.Instances.Length; n++)
            {
                var instance = scene.Instances[n];
                var triangles = new List<(Vector3 Center, Vector3 Normal, Vector3 Power)>();
                for (var t = instance.FirstTriangle; t < instance.FirstTriangle + instance.TriangleCount; t++)
                {
                    int i0 = scene.Index[t * 3], i1 = scene.Index[t * 3 + 1], i2 = scene.Index[t * 3 + 2];
                    var emission = (scene.Emission[i0] + scene.Emission[i1] + scene.Emission[i2]) / 3f;
                    if (emission <= 0f) continue;
                    Vector3 a = scene.Position[i0], b = scene.Position[i1], c = scene.Position[i2];
                    var cross = Vector3.Cross(b - a, c - a);
                    var area = cross.Length() * 0.5f;
                    if (area < 1e-8f) continue;
                    // A lamp beside it already is its light.
                    var center = (a + b + c) / 3f;
                    if (scene.Lamps.Any(l => Vector3.Distance(l.Position, center) < settings.LampFixture)) continue;
                    var radiance = BakeScene.Linear((scene.Color[i0] + scene.Color[i1] + scene.Color[i2]) / 3f * MathF.Max(emission, 1f)) * Math.Min(emission, 1f);
                    triangles.Add((center, cross / (area * 2f), radiance * area));
                }
                if (triangles.Count == 0) continue;
                result.Add(new Glow
                {
                    Instance = n,
                    Points = triangles.Select(t => t.Center).ToArray(),
                    Normals = triangles.Select(t => t.Normal).ToArray(),
                    Powers = triangles.Select(t => t.Power).ToArray(),
                    Min = instance.Min,
                    Max = instance.Max,
                });
            }
            return result.ToArray();
        }

        // ---- where each texel is ----

        // Other places within the texel, nearest first.
        private static readonly Vector2[] s_tries = Tries();

        private static Vector2[] Tries()
        {
            ReadOnlySpan<float> reach = [0.3f, 0.6f, 0.9f];
            ReadOnlySpan<int> xs = [1, 0, -1, 0, 1, -1, -1, 1], ys = [0, 1, 0, -1, 1, 1, -1, -1];
            var t = new List<Vector2>();
            foreach (var r in reach)
                for (var k = 0; k < 8; k++) t.Add(new Vector2(xs[k] * r, ys[k] * r));
            return t.ToArray();
        }

        private void PlaceTexels(Action<float> report)
        {
            var read = new List<int>();
            var chartOf = new List<int>();
            for (var c = 0; c < _charts.Charts.Length; c++)
            {
                ref readonly var chart = ref _charts.Charts[c];
                for (var i = chart.FirstTexel; i < chart.FirstTexel + chart.Width * chart.Height; i++)
                    if (_charts.TexelTriangle[i] >= 0)
                    {
                        read.Add(i);
                        chartOf.Add(c);
                    }
            }
            _texels = read.ToArray();
            var count = _charts.TexelCount;
            _point = new Vector3[count];
            _normal = new Vector3[count];
            _valid = new bool[count];
            var rays = Hemisphere(ValidityRays);
            var inside = 0;
            Each(_texels.Length, 256, report, (start, end) =>
            {
                var cast = 0L;
                var bad = 0;
                for (var i = start; i < end; i++)
                {
                    var texel = _texels[i];
                    ref readonly var chart = ref _charts.Charts[chartOf[i]];
                    var at = texel - chart.FirstTexel;
                    var lattice = new Vector2(at % chart.Width, at / chart.Width);
                    var t = _charts.TexelTriangle[texel];
                    PointOn(chart, t, lattice, false, out var p, out var n);
                    var ok = Open(p, n, rays, ref cast);
                    if (!ok)
                        foreach (var offset in s_tries)
                        {
                            PointOn(chart, t, lattice + offset, true, out var q, out var m);
                            if (!Open(q, m, rays, ref cast)) continue;
                            p = q;
                            n = m;
                            ok = true;
                            break;
                        }
                    _point[texel] = p;
                    _normal[texel] = n;
                    _valid[texel] = ok;
                    if (!ok) bad++;
                }
                Interlocked.Add(ref _rays, cast);
                Interlocked.Add(ref inside, bad);
            });
            _stats.TexelsInside = inside;
        }

        // Charts nothing of which shows (a piece's faces inside another) keep four texels.
        private void ShrinkBuried()
        {
            var old = _charts;
            var buried = new bool[old.Charts.Length];
            var levels = new List<byte>[scene.Instances.Length];
            for (var c = 0; c < old.Charts.Length; c++)
            {
                var chart = old.Charts[c];
                buried[c] = !_valid.AsSpan(chart.FirstTexel, chart.Width * chart.Height).Contains(true);
                (levels[chart.Instance] ??= []).Add(buried[c] ? BakeCharts.BuriedLevel : chart.Level);
            }
            _charts = BakeCharts.Build(scene, settings.Texel, token, i => levels[i]?.ToArray());
            Vector3[] point = new Vector3[_charts.TexelCount], normal = new Vector3[_charts.TexelCount];
            var valid = new bool[_charts.TexelCount];
            var read = new List<int>();
            for (var c = 0; c < buried.Length; c++)
            {
                var chart = _charts.Charts[c];
                var count = chart.Width * chart.Height;
                if (buried[c]) PlaceFlat(scene, _charts, chart, point, normal);
                else
                {
                    Array.Copy(_point, old.Charts[c].FirstTexel, point, chart.FirstTexel, count);
                    Array.Copy(_normal, old.Charts[c].FirstTexel, normal, chart.FirstTexel, count);
                    Array.Copy(_valid, old.Charts[c].FirstTexel, valid, chart.FirstTexel, count);
                }
                for (var i = chart.FirstTexel; i < chart.FirstTexel + count; i++)
                    if (_charts.TexelTriangle[i] >= 0) read.Add(i);
            }
            (_point, _normal, _valid, _texels) = (point, normal, valid, read.ToArray());
            _stats.TexelsInside = _texels.Count(i => !valid[i]);
        }

        // The point over lattice place `at` on triangle t, and the shading normal there. A place off
        // its triangle is where the next piece goes on in the same plane, if one does (so both sides
        // of a joint mean the same point), and else the triangle's nearest point: what lies past an
        // edge (a step's inside, the dark under a ledge) is no light of this face. on: always that.
        private void PointOn(in BakeChart chart, int t, Vector2 at, bool on, out Vector3 point, out Vector3 normal)
        {
            int i0 = scene.Index[t * 3], i1 = scene.Index[t * 3 + 1], i2 = scene.Index[t * 3 + 2];
            Vector3 a = scene.Position[i0], b = scene.Position[i1], c = scene.Position[i2];
            var ca = _charts.Coordinate(chart, a);
            var cb = _charts.Coordinate(chart, b);
            var cc = _charts.Coordinate(chart, c);
            var near = BakeCharts.Nearest(ca, cb, cc, at);
            var off = Vector2.DistanceSquared(near, at) > 1e-6f;
            if (on) at = near;
            Vector2 e1 = cb - ca, e2 = cc - ca, w = at - ca, wn = near - ca;
            var area = e1.X * e2.Y - e1.Y * e2.X;
            float u = 0f, v = 0f, un = 1f / 3f, vn = 1f / 3f;
            if (MathF.Abs(area) > 1e-9f)
            {
                u = (w.X * e2.Y - w.Y * e2.X) / area;
                v = (e1.X * w.Y - e1.Y * w.X) / area;
                un = (wn.X * e2.Y - wn.Y * e2.X) / area;
                vn = (e1.X * wn.Y - e1.Y * wn.X) / area;
            }
            var onPlane = a + (b - a) * u + (c - a) * v;
            point = a + (b - a) * un + (c - a) * vn;
            normal = Unit(scene.Normal[i0] * (1f - un - vn) + scene.Normal[i1] * un + scene.Normal[i2] * vn, Vector3.Cross(b - a, c - a));
            if (on || !off)
            {
                if (!off) point = onPlane;
                return;
            }
            // Within a centimetre of its plane and facing its way: the same surface going on.
            const float reach = 0.01f;
            var axis = Vector3.Zero;
            axis[chart.Axis] = chart.Negative ? -1f : 1f;
            if (!_tree.Closest(onPlane + axis * reach, -axis, reach * 2f, out var hit) || !hit.Front) return;
            var other = _casterTriangle[hit.Triangle] * 3;
            var m = Unit(scene.Normal[scene.Index[other]] * (1f - hit.U - hit.V) + scene.Normal[scene.Index[other + 1]] * hit.U +
                         scene.Normal[scene.Index[other + 2]] * hit.V, normal);
            if (Vector3.Dot(m, normal) < 0.98f) return;
            point = onPlane + axis * (reach - hit.Distance);
            normal = m;
        }

        private static Vector3 Unit(Vector3 v, Vector3 fallback)
        {
            var l = v.Length();
            if (l > 1e-6f) return v / l;
            l = fallback.Length();
            return l > 1e-12f ? fallback / l : Vector3.UnitY;
        }

        private bool Open(Vector3 p, Vector3 n, Vector3[] rays, ref long cast)
        {
            Frame(n, out var s, out var t);
            var origin = p + n * settings.Bias;
            var back = 0;
            var limit = (int)(rays.Length * BackLimit);
            foreach (var d in rays)
            {
                cast++;
                if (_tree.Closest(origin, s * d.X + t * d.Y + n * d.Z, float.MaxValue, out var hit) && !hit.Front && ++back > limit) return false;
            }
            return true;
        }

        // ---- the sun and the lamps straight on, for what they bounce ----

        private void DirectLight(Action<float> report)
        {
            var count = _charts.TexelCount;
            _skyOut = new Vector3[count];
            _sunDirect = new Vector3[count];
            _lampDirect = new Vector3[count];
            var toSun = -Vector3.Normalize(scene.SunDirection);
            Frame(toSun, out var ss, out var st);
            var disc = new Vector3[settings.SunRays];
            for (var i = 0; i < disc.Length; i++)
            {
                var r = MathF.Sqrt((i + 0.5f) / disc.Length) * MathF.Tan(scene.SunAngularRadius);
                var (sin, cos) = MathF.SinCos(i * 2.39996323f);
                disc[i] = Vector3.Normalize(toSun + ss * (r * cos) + st * (r * sin));
            }
            Each(_texels.Length, 256, report, (start, end) =>
            {
                var cast = 0L;
                for (var i = start; i < end; i++)
                {
                    var texel = _texels[i];
                    if (!_valid[texel]) continue;
                    var p = _point[texel];
                    var n = _normal[texel];
                    var origin = p + n * settings.Bias;
                    var facing = Vector3.Dot(n, toSun);
                    if (facing > 0f)
                    {
                        var seen = 0;
                        foreach (var d in disc)
                        {
                            cast++;
                            if (!_tree.Occluded(origin, d, float.MaxValue)) seen++;
                        }
                        _sunDirect[texel] = new Vector3(facing * seen / disc.Length);
                    }
                    var lamp = Vector3.Zero;
                    for (var l = 0; l < scene.Lamps.Length; l++)
                    {
                        if (!scene.Lamps[l].Bounces) continue;
                        var amount = LampAmount(scene.Lamps[l], p, n);
                        if (amount > 0f) lamp += BakeScene.Linear(scene.Lamps[l].Color * (amount * LampSeen(l, origin, ref cast)));
                    }
                    _lampDirect[texel] = lamp;
                }
                Interlocked.Add(ref _rays, cast);
            });
            Fill([_sunDirect, _lampDirect]);
            _sunOut = _sunDirect;
            _lampOut = _lampDirect;
        }

        // The game's lamp: lighting3d's point_lights.
        private static float LampAmount(in BakeLamp lamp, Vector3 p, Vector3 n)
        {
            var to = lamp.Position - p;
            var x = to.LengthSquared() / (lamp.Radius * lamp.Radius);
            if (x >= 1f) return 0f;
            const float wrap = 0.3f;
            var diffuse = Math.Clamp((Vector3.Dot(n, to) / MathF.Max(to.Length(), 1e-3f) + wrap) / (1f + wrap), 0f, 1f);
            return (1f - x) * (1f - x) * diffuse;
        }

        private float LampSeen(int l, Vector3 origin, ref long cast)
        {
            var seen = 0;
            var lamp = scene.Lamps[l];
            foreach (var b in _ball)
            {
                cast++;
                if (!_tree.Occluded(origin, lamp.Position + b * settings.LampSize - origin, 1f, _casterInstance, _fixture[l])) seen++;
            }
            return seen / (float)_ball.Length;
        }

        // ---- gathering ----

        // The light the pass before left on a surface a ray hit, and the surface's colour.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void LightAt(in BakeHit hit, Vector3 at, out Vector3 albedo, out Vector3 sky, out Vector3 sun, out Vector3 lamp)
        {
            var t = _casterTriangle[hit.Triangle];
            albedo = _albedo[scene.Index[t * 3]] * (1f - hit.U - hit.V) + _albedo[scene.Index[t * 3 + 1]] * hit.U + _albedo[scene.Index[t * 3 + 2]] * hit.V;
            sky = sun = lamp = Vector3.Zero;
            var number = _charts.TriangleChart[t];
            if (number < 0) return;
            ref readonly var chart = ref _charts.Charts[number];
            var c = _charts.Coordinate(chart, at);
            int x = Math.Clamp((int)MathF.Floor(c.X), 0, chart.Width - 2), y = Math.Clamp((int)MathF.Floor(c.Y), 0, chart.Height - 2);
            float fx = Math.Clamp(c.X - x, 0f, 1f), fy = Math.Clamp(c.Y - y, 0f, 1f);
            float w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
            int i = chart.FirstTexel + y * chart.Width + x, b = i + 1, d = i + chart.Width, e = d + 1;
            sky = _skyOut[i] * w00 + _skyOut[b] * w10 + _skyOut[d] * w01 + _skyOut[e] * w11;
            sun = _sunOut[i] * w00 + _sunOut[b] * w10 + _sunOut[d] * w01 + _sunOut[e] * w11;
            lamp = _lampOut[i] * w00 + _lampOut[b] * w10 + _lampOut[d] * w01 + _lampOut[e] * w11;
        }

        // final: what the result keeps, without the sun and the lamps straight on (the game's own).
        private void Gather(int rayCount, bool final, Action<float> report)
        {
            var rays = Hemisphere(rayCount);
            var count = _charts.TexelCount;
            var sky = new Vector3[count];
            var sun = new Vector3[count];
            var lamp = new Vector3[count];
            Each(_texels.Length, 128, report, (start, end) =>
            {
                var cast = 0L;
                for (var i = start; i < end; i++)
                {
                    var texel = _texels[i];
                    if (!_valid[texel]) continue;
                    var n = _normal[texel];
                    Frame(n, out var s, out var t);
                    var origin = _point[texel] + n * settings.Bias;
                    Vector3 skySum = default, sunSum = default, lampSum = default;
                    var weight = 0;
                    foreach (var d in rays)
                    {
                        var direction = s * d.X + t * d.Y + n * d.Z;
                        cast++;
                        if (!_tree.Closest(origin, direction, float.MaxValue, out var hit))
                        {
                            skySum += _sky.Radiance(direction);
                            weight++;
                            continue;
                        }
                        // The inside of something: dark, so a face a hair behind another one's edge
                        // never shines out from behind it.
                        weight++;
                        if (!hit.Front) continue;
                        LightAt(hit, origin + direction * hit.Distance, out var albedo, out var a, out var b, out var c);
                        skySum += albedo * a;
                        sunSum += albedo * b;
                        lampSum += albedo * c;
                    }
                    var scale = 1f / Math.Max(weight, 1);
                    sky[texel] = skySum * scale;
                    sun[texel] = sunSum * scale;
                    lamp[texel] = lampSum * scale + GlowAt(origin, n, ref cast);
                }
                Interlocked.Add(ref _rays, cast);
            });
            Fill([sky, sun, lamp]);
            if (!final)
                for (var i = 0; i < count; i++)
                {
                    sun[i] += _sunDirect[i];
                    lamp[i] += _lampDirect[i];
                }
            _skyOut = sky;
            _sunOut = sun;
            _lampOut = lamp;
        }

        private Vector3 GlowAt(Vector3 p, Vector3 n, ref long cast)
        {
            var sum = Vector3.Zero;
            foreach (var glow in _glows)
            {
                if (Vector3.Distance(Vector3.Clamp(p, glow.Min, glow.Max), p) > 12f) continue;
                var light = Vector3.Zero;
                for (var k = 0; k < glow.Points.Length; k++)
                {
                    var to = glow.Points[k] - p;
                    var d2 = to.LengthSquared();
                    var direction = to / MathF.Sqrt(MathF.Max(d2, 1e-8f));
                    var cosines = MathF.Max(Vector3.Dot(direction, n), 0f) * MathF.Max(-Vector3.Dot(direction, glow.Normals[k]), 0f);
                    light += glow.Powers[k] * (cosines / (MathF.PI * MathF.Max(d2, 0.02f)));
                }
                if (light == Vector3.Zero) continue;
                int seen = 0, tested = 0;
                for (var k = 0; k < glow.Points.Length; k += Math.Max(1, glow.Points.Length / 8))
                {
                    tested++;
                    cast++;
                    var to = glow.Points[k] + glow.Normals[k] * 0.01f - p;
                    if (!_tree.Closest(p, to, 1f, out var hit) || _casterInstance[hit.Triangle] == glow.Instance) seen++;
                }
                sum += light * (seen / (float)tested);
            }
            return sum;
        }

        // ---- texels with no free point ----

        private void Fill(Vector3[][] layers) => Parallel.ForEach(_charts.Charts, Options, chart => FillChart(chart, layers, null));

        // They take the mean of the valid ones beside them, ring by ring, so a bilinear read at a
        // wall's foot never meets the dark inside the wall. A chart with none is buried whole.
        private void FillChart(BakeChart chart, Vector3[][] layers, Vector4[]? mask)
        {
            var size = chart.Width * chart.Height;
            var first = chart.FirstTexel;
            var any = false;
            var all = true;
            for (var i = first; i < first + size; i++)
                if (_valid[i]) any = true;
                else all = false;
            if (all || !any) return;
            var have = new bool[size];
            Array.Copy(_valid, first, have, 0, size);
            var ring = new List<int>();
            while (true)
            {
                ring.Clear();
                for (var i = 0; i < size; i++)
                {
                    if (have[i]) continue;
                    int x = i % chart.Width, y = i / chart.Width;
                    var weight = 0f;
                    var sum = Vector4.Zero;
                    for (var k = 0; k < layers.Length; k++) layers[k][first + i] = Vector3.Zero;
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= chart.Width || ny >= chart.Height) continue;
                            var j = ny * chart.Width + nx;
                            if (!have[j]) continue;
                            var w = dx == 0 || dy == 0 ? 1f : 0.5f;
                            weight += w;
                            for (var k = 0; k < layers.Length; k++) layers[k][first + i] += layers[k][first + j] * w;
                            if (mask != null) sum += mask[first + j] * w;
                        }
                    if (weight <= 0f) continue;
                    for (var k = 0; k < layers.Length; k++) layers[k][first + i] /= weight;
                    if (mask != null) mask[first + i] = sum / weight;
                    ring.Add(i);
                }
                if (ring.Count == 0) break;
                foreach (var i in ring) have[i] = true;
            }
        }

        // A chart without one valid texel, if any of it shows at all, is lit as the air before it.
        private void FillBuried(BakeProbes probes, uint[] mask) => Parallel.ForEach(_charts.Charts, Options, chart =>
        {
            var size = chart.Width * chart.Height;
            for (var i = chart.FirstTexel; i < chart.FirstTexel + size; i++)
                if (_valid[i]) return;
            FillFromProbes(_charts, chart, probes, _point, _normal, _skyOut, _sunOut, _lampOut, mask);
        });

        // ---- what each lamp reaches ----

        private uint[] LampMask(out int[] channels, Action<float> report)
        {
            var count = _charts.TexelCount;
            var lamps = scene.Lamps.Length;
            var mask = new uint[count];
            Array.Fill(mask, uint.MaxValue);
            channels = new int[lamps];
            if (lamps == 0) return mask;

            // Lamps that light a common texel are neighbours.
            var together = new long[lamps * lamps];
            Each(_texels.Length, 1024, f => report(f * 0.1f), (start, end) =>
            {
                Span<int> near = stackalloc int[64];
                for (var i = start; i < end; i++)
                {
                    var texel = _texels[i];
                    if (!_valid[texel]) continue;
                    var n = 0;
                    for (var l = 0; l < lamps && n < near.Length; l++)
                        if (LampAmount(scene.Lamps[l], _point[texel], _normal[texel]) > 0.01f) near[n++] = l;
                    for (var a = 0; a < n; a++)
                        for (var b = 0; b < n; b++)
                            if (a != b) Interlocked.Increment(ref together[near[a] * lamps + near[b]]);
                }
            });
            channels = Channels(together, lamps, out _stats.LampChannelsShared);

            var of = channels;
            var value = new Vector4[count];
            Each(_texels.Length, 256, f => report(0.1f + f * 0.9f), (start, end) =>
            {
                var cast = 0L;
                for (var i = start; i < end; i++)
                {
                    var texel = _texels[i];
                    value[texel] = _valid[texel] ? LampsSeen(_point[texel], _normal[texel], of, ref cast) : Vector4.One;
                }
                Interlocked.Add(ref _rays, cast);
            });
            Parallel.ForEach(_charts.Charts, Options, chart => FillChart(chart, [], value));
            foreach (var texel in _texels) mask[texel] = PackMask(value[texel]);
            return mask;
        }

        // The four channels at a point. Lamps that share one are told apart by how much each would
        // give here: the game lights both by the channel, and gets what the two give together. n
        // zero: open air.
        private Vector4 LampsSeen(Vector3 p, Vector3 n, int[] channels, ref long cast)
        {
            Vector4 seen = Vector4.Zero, share = Vector4.Zero;
            for (var l = 0; l < scene.Lamps.Length; l++)
            {
                var channel = channels[l];
                if (channel < 0) continue;
                var lamp = scene.Lamps[l];
                var to = lamp.Position - p;
                var x = to.LengthSquared() / (lamp.Radius * lamp.Radius);
                // A little past its reach, so the edge never interpolates toward a guess.
                if (x >= 1.15f) continue;
                var falloff = MathF.Max(1f - x, 0f);
                var amount = n == Vector3.Zero ? falloff * falloff : LampAmount(lamp, p, n);
                var gives = BakeScene.Luma(lamp.Color) * amount + 1e-4f * (1.2f - x);
                share[channel] += gives;
                seen[channel] += gives * (n != Vector3.Zero && Vector3.Dot(n, to) <= -0.35f * to.Length() ? 0f : LampSeen(l, p + n * settings.Bias, ref cast));
            }
            for (var c = 0; c < 4; c++) seen[c] = share[c] > 0f ? seen[c] / share[c] : 1f;
            return seen;
        }

        // ---- probes ----

        private BakeProbes FillProbes(int[] channels, Action<float> report)
        {
            var probes = BakeProbes.Layout(scene, settings);
            _stats.Probes = probes.Count;
            var rays = Sphere(settings.ProbeRays);
            var cell = rays.Select(BakeProbes.DepthCell).ToArray();
            const int cells = BakeProbes.DepthSize * BakeProbes.DepthSize;
            var valid = 0;
            Each(probes.Count, 16, report, (start, end) =>
            {
                var cast = 0L;
                var depth = new float[cells];
                var hits = new int[cells];
                var sky = new Vector3[6];
                var sun = new Vector3[6];
                var lamp = new Vector3[6];
                var weight = new float[6];
                for (var i = start; i < end; i++)
                {
                    var home = probes.Place(i);
                    foreach (var offset in BakeProbes.Offsets)
                    {
                        var p = home + offset * (settings.ProbeSpacing * 0.4f);
                        Array.Clear(sky); Array.Clear(sun); Array.Clear(lamp); Array.Clear(weight); Array.Clear(depth); Array.Clear(hits);
                        var back = 0;
                        var close = float.MaxValue;
                        for (var k = 0; k < rays.Length; k++)
                        {
                            var d = rays[k];
                            cast++;
                            var found = _tree.Closest(p, d, float.MaxValue, out var hit);
                            var far = found ? hit.Distance : probes.MaxDepth;
                            close = MathF.Min(close, far);
                            depth[cell[k]] += 1f / Math.Clamp(far, 0.01f, probes.MaxDepth);      // a wall's 1 / distance is even across a cell
                            hits[cell[k]]++;
                            Vector3 a, b, c;
                            if (!found)
                            {
                                a = _sky.Radiance(d);
                                b = c = Vector3.Zero;
                            }
                            else if (!hit.Front)
                            {
                                back++;
                                continue;
                            }
                            else
                            {
                                var at = p + d * hit.Distance;
                                LightAt(hit, at, out var albedo, out a, out b, out c);
                                DirectAt(hit, at, out var sunHere, out var lampHere);      // the final pass left these out
                                a *= albedo;
                                b = albedo * (b + sunHere);
                                c = albedo * (c + lampHere);
                            }
                            for (var f = 0; f < 6; f++)
                            {
                                var cosine = (f & 1) == 0 ? d[f >> 1] : -d[f >> 1];
                                if (cosine <= 0f) continue;
                                weight[f] += cosine;
                                sky[f] += a * cosine;
                                sun[f] += b * cosine;
                                lamp[f] += c * cosine;
                            }
                        }
                        if (back > rays.Length * 0.1f || close < 0.04f) continue;
                        for (var f = 0; f < 6; f++)
                        {
                            var axis = Vector3.Zero;
                            axis[f >> 1] = (f & 1) == 0 ? 1f : -1f;
                            var scale = 1f / MathF.Max(weight[f], 1e-6f);
                            probes.Sky[i * 6 + f] = sky[f] * scale;
                            probes.Sun[i * 6 + f] = sun[f] * scale;
                            probes.Lamp[i * 6 + f] = lamp[f] * scale + GlowAt(p, axis, ref cast);
                        }
                        for (var k = 0; k < cells; k++)
                            probes.Depth[i * cells + k] = (byte)Math.Clamp(MathF.Round((depth[k] > 0f ? hits[k] / depth[k] : probes.MaxDepth) / probes.MaxDepth * 255f), 0f, 255f);
                        probes.Offset[i] = p - home;
                        probes.Mask[i] = PackMask(LampsSeen(p, Vector3.Zero, channels, ref cast));
                        probes.Valid[i] = true;
                        Interlocked.Increment(ref valid);
                        break;
                    }
                }
                Interlocked.Add(ref _rays, cast);
            });
            _stats.ProbesValid = valid;
            return probes;
        }

        private void DirectAt(in BakeHit hit, Vector3 at, out Vector3 sun, out Vector3 lamp)
        {
            sun = lamp = Vector3.Zero;
            var number = _charts.TriangleChart[_casterTriangle[hit.Triangle]];
            if (number < 0) return;
            ref readonly var chart = ref _charts.Charts[number];
            var c = _charts.Coordinate(chart, at);
            int x = Math.Clamp((int)MathF.Round(c.X), 0, chart.Width - 1), y = Math.Clamp((int)MathF.Round(c.Y), 0, chart.Height - 1);
            var i = chart.FirstTexel + y * chart.Width + x;
            sun = _sunDirect[i];
            lamp = _lampDirect[i];
        }
    }

    // Where a chart's texels are with nothing looked at but its own triangles: for lighting a piece
    // from the probes, which need no more.
    // first: the texel the two arrays start at.
    public static void PlaceFlat(BakeScene scene, BakeCharts charts, in BakeChart chart, Vector3[] point, Vector3[] normal, int first = 0)
    {
        for (var i = chart.FirstTexel; i < chart.FirstTexel + chart.Width * chart.Height; i++)
        {
            var t = charts.TexelTriangle[i];
            if (t < 0) continue;
            Vector3 a = scene.Position[scene.Index[t * 3]], b = scene.Position[scene.Index[t * 3 + 1]], c = scene.Position[scene.Index[t * 3 + 2]];
            var at = new Vector2((i - chart.FirstTexel) % chart.Width, (i - chart.FirstTexel) / chart.Width);
            Vector2 ca = charts.Coordinate(chart, a), cb = charts.Coordinate(chart, b), cc = charts.Coordinate(chart, c);
            at = BakeCharts.Nearest(ca, cb, cc, at);
            Vector2 e1 = cb - ca, e2 = cc - ca, w = at - ca;
            var area = e1.X * e2.Y - e1.Y * e2.X;
            float u = 1f / 3f, v = 1f / 3f;
            if (MathF.Abs(area) > 1e-9f)
            {
                u = (w.X * e2.Y - w.Y * e2.X) / area;
                v = (e1.X * w.Y - e1.Y * w.X) / area;
            }
            point[i - first] = a + (b - a) * u + (c - a) * v;
            var n = scene.Normal[scene.Index[t * 3]] * (1f - u - v) + scene.Normal[scene.Index[t * 3 + 1]] * u + scene.Normal[scene.Index[t * 3 + 2]] * v;
            normal[i - first] = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY;
        }
    }

    // The places PlaceFlat gives a chart's texels, from its first one on.
    public static Vector3[] PointsOf(BakeScene scene, BakeCharts charts, BakeChart chart)
    {
        var count = chart.Width * chart.Height;
        Vector3[] point = new Vector3[count], normal = new Vector3[count];
        PlaceFlat(scene, charts, chart, point, normal, chart.FirstTexel);
        return point;
    }

    public static void FillFromProbes(BakeCharts charts, in BakeChart chart, BakeProbes probes, Vector3[] point, Vector3[] normal,
        Vector3[] sky, Vector3[] sun, Vector3[] lamp, uint[] mask)
    {
        for (var i = chart.FirstTexel; i < chart.FirstTexel + chart.Width * chart.Height; i++)
        {
            if (charts.TexelTriangle[i] < 0) continue;
            if (!probes.Sample(point[i] + normal[i] * 0.25f, normal[i], out sky[i], out sun[i], out lamp[i], out var m)) continue;
            mask[i] = PackMask(m);
        }
    }

    public static uint PackMask(Vector4 v)
    {
        uint r = 0;
        for (var k = 0; k < 4; k++) r |= (uint)MathF.Round(Math.Clamp(v[k], 0f, 1f) * 255f) << (k * 8);
        return r;
    }

    public static Vector4 UnpackMask(uint m) => new Vector4(m & 255, m >> 8 & 255, m >> 16 & 255, m >> 24) / 255f;

    // A channel for each lamp so that neighbours differ, the most crowded first. With more than
    // four around one spot, a lamp shares the channel of the neighbour it shares the fewest texels
    // with (there the nearer one's shadow is kept); shared counts them.
    public static int[] Channels(long[] together, int lamps, out int shared)
    {
        shared = 0;
        var channels = new int[lamps];
        Array.Fill(channels, -1);
        var order = Enumerable.Range(0, lamps)
            .OrderByDescending(l => Enumerable.Range(0, lamps).Count(m => together[l * lamps + m] > 0)).ThenBy(l => l).ToArray();
        var cost = new long[4];
        foreach (var l in order)
        {
            Array.Clear(cost);
            for (var m = 0; m < lamps; m++)
                if (channels[m] >= 0) cost[channels[m]] += together[l * lamps + m];
            var best = 0;
            for (var k = 1; k < 4; k++)
                if (cost[k] < cost[best]) best = k;
            if (cost[best] > 0) shared++;
            channels[l] = best;
        }
        return channels;
    }
}
