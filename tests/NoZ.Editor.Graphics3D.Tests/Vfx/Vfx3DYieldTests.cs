//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a yielding particle leaves of what the game keeps clear: unsaid as it always was, and with yieldLeast 0,
//  yieldAge 0 0 and yieldCorners nothing of a mesh before it.
//

using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DYieldTests
{
    // Room as it was before a file could say anything of it (0.05 s, 0.13 s, a fifth).
    private static float Before(in Vector3 position, float radius, float age, in Vector4 sphere, in VfxView3D view)
    {
        const float from = 0.05f, by = 0.13f, least = 0.2f;
        if (age <= from || radius <= 0f) return 1f;
        var ray = new Vector3(sphere.X, sphere.Y, sphere.Z) - view.Position;
        var far = view.Orthographic ? Vector3.Dot(ray, view.Forward) : ray.Length();
        if (far <= 0.01f) return 1f;
        var way = view.Orthographic ? view.Forward : ray / far;
        var off = position - view.Position;
        var along = Vector3.Dot(off, way);
        if (along <= 0.01f || along >= far + sphere.W) return 1f;
        var nearer = view.Orthographic ? 1f : far / along;
        var aside = view.Orthographic ? (off - ray - way * (along - far)).Length() : (off - way * along).Length() * nearer;
        var room = Math.Clamp((aside - sphere.W) / (radius * nearer), least, 1f);
        var much = MathF.Min((age - from) / (by - from), 1f) * MathF.Min((far + sphere.W - along) / sphere.W, 1f);
        return 1f + (room - 1f) * much;
    }

    private static VfxView3D View(Vector3 at, Vector3 to, bool orthographic = false)
    {
        var forward = Vector3.Normalize(to - at);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        return new() { Position = at, Forward = forward, Right = right, Up = Vector3.Cross(right, forward), OrthographicHeight = orthographic ? 10f : 0f };
    }

    private static Vector3 Any(Random random, float most) => new((random.NextSingle() * 2f - 1f) * most, (random.NextSingle() * 2f - 1f) * most, (random.NextSingle() * 2f - 1f) * most);

    // A box, off its own middle and longer than it is wide.
    private static readonly Vector3 Low = new(-0.5f, -0.2f, -0.9f), High = new(0.5f, 0.6f, 0.4f);

    // A mesh that is nothing but its bounds: one made in full wants a graphics card.
    private static Mesh Box()
    {
        var box = (Mesh)RuntimeHelpers.GetUninitializedObject(typeof(Mesh));
        GC.SuppressFinalize(box);
        typeof(Mesh).GetProperty(nameof(Mesh.BoundsMin))!.SetValue(box, Low);
        typeof(Mesh).GetProperty(nameof(Mesh.BoundsMax))!.SetValue(box, High);
        return box;
    }

    // 64 of them, turned any way and of any shape, along the way from the eye to past the sphere.
    private static VfxWorld3D Trail(bool free, VfxRenderMode3D mode = VfxRenderMode3D.Mesh)
    {
        var e = Vfx3D.DefaultEmitter();
        e.Modules = VfxModules3D.Emission | VfxModules3D.Shape;
        (e.Duration, e.Looping, e.SimulationSpace, e.BurstCount) = (10f, 0, VfxSpace3D.World, 1);
        e.Bursts[0] = new VfxBurst3D { CountMin = 64, CountMax = 64, Cycles = 1, Probability = 1f };
        (e.ShapeType, e.ShapeScale) = (VfxShapeType3D.Box, new(0.7f, 0.7f, 7.5f));
        (e.RenderMode, e.Mesh, e.MaxParticleSize, e.Pivot) = (mode, mode == VfxRenderMode3D.Mesh ? 0 : -1, 0f, mode == VfxRenderMode3D.Mesh ? new(0.1f, 0f, -0.3f) : default);
        (e.StartRotation3D, e.StartSize3D, e.Yields) = (1, 1, 1);
        e.Curves[(int)VfxCurveId3D.RateOverTime] = VfxCurve3D.Constant(0f);
        e.Curves[(int)VfxCurveId3D.StartSpeed] = VfxCurve3D.Constant(0f);
        foreach (var id in new[] { VfxCurveId3D.StartRotationX, VfxCurveId3D.StartRotationY, VfxCurveId3D.StartRotationZ }) e.Curves[(int)id] = VfxCurve3D.Range(0f, 360f);
        foreach (var id in new[] { VfxCurveId3D.StartSizeX, VfxCurveId3D.StartSizeY, VfxCurveId3D.StartSizeZ }) e.Curves[(int)id] = VfxCurve3D.Range(0.05f, 0.5f);
        if (free) (e.YieldLeast, e.YieldAge, e.YieldCorners) = (0f, Vector2.Zero, 1);
        var effect = Vfx3D.Create("test", [e], ["e"], [], mode == VfxRenderMode3D.Mesh ? ["box"] : [], [], []);
        effect.ResolveAssets(meshResolver: _ => Box());
        var world = new VfxWorld3D();
        world.Play(effect, new Vector3(0f, 0f, 3f));
        return world;
    }

    private static VfxParticleInstance3D[] Drawn(VfxWorld3D world, VfxView3D view)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(VfxWorld3D).GetField(name, hidden)!.GetValue(world)!;
        var (start, order) = (Field<int[]>("_runStart"), Field<int[]>("_order"));
        (start[0], start[1]) = (0, world.ParticleCount);
        for (var i = 0; i < world.ParticleCount; i++) order[i] = i;
        var built = (int)typeof(VfxWorld3D).GetMethod("BuildParticles", hidden)!.Invoke(world, [0, view])!;
        return Field<VfxParticleInstance3D[]>("_drawInstances")[..built];
    }

    // How many of the sphere's sight lines, its rim among them, meet a box before they meet it.
    private static int Covered(VfxParticleInstance3D[] boxes, in Vector4 sphere, in VfxView3D view)
    {
        var middle = new Vector3(sphere.X, sphere.Y, sphere.Z);
        var toward = view.Orthographic ? view.Forward : Vector3.Normalize(middle - view.Position);
        var side = Vector3.Normalize(Vector3.Cross(toward, MathF.Abs(toward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var up = Vector3.Cross(side, toward);
        var far = Vector3.Distance(middle, view.Position);
        var covered = 0;
        for (var ring = 0; ring <= 8; ring++)
            for (var k = 0; k < 24; k++)
            {
                var (sin, cos) = MathF.SinCos(k * MathF.Tau / 24f);
                var share = ring / 8f * 0.999f;
                Vector3 from, way;
                if (view.Orthographic) (from, way) = (middle - toward * Vector3.Dot(middle - view.Position, toward) + (side * cos + up * sin) * sphere.W * share, toward);
                else
                {
                    // An angle up to the rim's, as the eye sees it.
                    var (s, c) = MathF.SinCos(MathF.Asin(sphere.W / far) * share);
                    (from, way) = (view.Position, toward * c + (side * cos + up * sin) * s);
                }
                var b = Vector3.Dot(middle - from, way);
                var hit = b - MathF.Sqrt(MathF.Max(0f, sphere.W * sphere.W - (middle - from - way * b).LengthSquared()));
                if (boxes.Any(box => Meets(box, from, way) is { } at && at < hit)) covered++;
            }
        return covered;
    }

    private static float? Meets(in VfxParticleInstance3D box, Vector3 from, Vector3 way)
    {
        var turned = new Matrix4x4(box.AxisX.X, box.AxisX.Y, box.AxisX.Z, 0f, box.AxisY.X, box.AxisY.Y, box.AxisY.Z, 0f, box.AxisZ.X, box.AxisZ.Y, box.AxisZ.Z, 0f, box.Position.X, box.Position.Y, box.Position.Z, 1f);
        if (!Matrix4x4.Invert(turned, out var back)) return null;       // nothing is left of it
        var (o, d) = (Vector3.Transform(from, back), Vector3.TransformNormal(way, back));
        var (first, last) = (0f, float.MaxValue);
        for (var a = 0; a < 3; a++)
        {
            var (x, y) = ((Low[a] - o[a]) / d[a], (High[a] - o[a]) / d[a]);
            (first, last) = (MathF.Max(first, MathF.Min(x, y)), MathF.Min(last, MathF.Max(x, y)));
        }
        return first <= last ? first : null;
    }

    [Fact]
    public void UnsaidIsAsBefore()
    {
        var random = new Random(7);
        var e = Vfx3D.DefaultEmitter();
        Assert.Equal((0.2f, new Vector2(0.05f, 0.13f), (byte)0, (byte)0), (e.YieldLeast, e.YieldAge, e.Yields, e.YieldCorners));
        for (var i = 0; i < 20000; i++)
        {
            var view = View(Any(random, 4f), Any(random, 4f), (i & 1) == 0);
            var (at, sphere) = (Any(random, 3f), new Vector4(Any(random, 2f), 0.1f + random.NextSingle()));
            var (radius, age) = (random.NextSingle(), i % 5 == 0 ? random.Next(3) * 0.065f : random.NextSingle() * 0.2f);
            Assert.Equal(Before(at, radius, age, sphere, view), VfxWorld3D.Room(at, radius, age, sphere, view, e.YieldLeast, e.YieldAge));
        }
    }

    // What is drawn of an effect that says only `yields`, a mesh and a flat one: to the number what half the size made of it.
    [Theory]
    [InlineData(VfxRenderMode3D.Mesh)]
    [InlineData(VfxRenderMode3D.Billboard)]
    public void UnsaidIsDrawnAsBefore(VfxRenderMode3D mode)
    {
        var sphere = new Vector4(0f, 0f, 4f, 0.3f);
        var view = View(new(0.1f, 0.2f, -2f), new(0f, 0f, 4f));
        using var world = Trail(free: false, mode);
        foreach (var wait in new[] { 0.04f, 0.05f, 0.3f })
        {
            world.Update(wait);
            world.KeepClear([]);
            var whole = Drawn(world, view);
            world.KeepClear([sphere]);
            var drawn = Drawn(world, view);
            var states = new VfxParticleState3D[64];
            Assert.Equal(64, world.CopyParticles(states));
            Assert.Equal(64, whole.Length);
            Assert.Equal(64, drawn.Length);
            for (var i = 0; i < 64; i++)
            {
                float Length(Vector3 v) => v.Length();
                var size = MathF.Max(Length(whole[i].AxisX), Length(whole[i].AxisY));
                var pivot = mode == VfxRenderMode3D.Mesh ? whole[i].AxisX * 0.1f - whole[i].AxisZ * 0.3f : Vector3.Zero;
                var room = Before(whole[i].Position - pivot, size * 0.5f, states[0].Age, sphere, view);
                Assert.Equal(Length(whole[i].AxisX) * room, Length(drawn[i].AxisX), 1e-4f);
                Assert.Equal(Length(whole[i].AxisZ) * (mode == VfxRenderMode3D.Mesh ? room : 1f), Length(drawn[i].AxisZ), 1e-4f);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NothingOfAFreeTrailIsBeforeTheSphere(bool orthographic)
    {
        var random = new Random(3);
        var (coveredBefore, pieces) = (0, 0);
        for (var round = 0; round < 12; round++)
        {
            // From behind the trail, looking along it: near it, in it, and from afar; the sphere on its far part.
            var sphere = new Vector4(Any(random, 0.3f) + new Vector3(0f, 0f, 2f + round * 0.4f), 0.1f + 0.4f * random.NextSingle());
            var view = View(Any(random, 0.3f) - new Vector3(0f, 0f, 1.2f + round * round * 0.1f), new(sphere.X, sphere.Y, sphere.Z), orthographic);
            foreach (var free in new[] { false, true })
            {
                using var world = Trail(free);
                world.KeepClear([sphere]);
                foreach (var wait in new[] { 0.0001f, 0.06f, 0.3f })        // at once: from its birth on
                {
                    world.Update(wait);
                    var drawn = Drawn(world, view);
                    var covered = Covered(drawn, sphere, view);
                    if (!free) { coveredBefore += covered; continue; }
                    Assert.True(covered == 0, $"round {round}, at {wait} s: {covered} of its lines of sight");
                    pieces += drawn.Length;
                }
            }
        }
        Assert.True(coveredBefore > 200, $"{coveredBefore} covered without the words: the test sees nothing");
        Assert.True(pieces > 12 * 3 * 20, $"{pieces} drawn: the trail is gone, not out of the way");
    }

    // What is beside the sphere's sight, or behind it, keeps its size, and nothing jumps on its way behind it.
    [Fact]
    public void WhatIsInNobodysWayKeepsItsSize()
    {
        var view = View(Vector3.Zero, Vector3.UnitZ);
        var sphere = new Vector4(0f, 0f, 5f, 0.5f);
        float Room(Vector3 at, float age = 0f) => VfxWorld3D.RoomAround(at, 0.2f, age, sphere, view, 0f, Vector2.Zero);
        Assert.Equal(0f, Room(new(0f, 0f, 2f)));
        Assert.Equal(1f, Room(new(1f, 0f, 2f)));
        Assert.Equal(1f, Room(new(0f, 0f, 5.71f)));
        Assert.Equal(1f, Room(new(0f, 0f, -1f)));
        var last = Room(new(0f, 0f, 4.9f));
        for (var z = 4.9f; z < 5.8f; z += 0.01f)
        {
            var room = Room(new(0f, 0f, z));
            Assert.InRange(room - last, -1e-4f, 0.03f);
            last = room;
        }
        // From an age on, not at once: whole, less, least.
        float Aged(float age) => VfxWorld3D.RoomAround(new(0f, 0f, 2f), 0.2f, age, sphere, view, 0.1f, new(0.1f, 0.3f));
        Assert.Equal(1f, Aged(0.1f));
        Assert.Equal(0.1f, Aged(0.3f), 1e-4f);
        Assert.Equal(0.55f, Aged(0.2f), 1e-4f);
    }

    [Fact]
    public void TheWordsAreRead()
    {
        VfxEmitter3D Bake(string words) => Vfx3DSource.Parse($"emitter \"a\" {{ renderer {{ {words} }} }}").Bake().Emitters[0];
        var unsaid = Bake("yields #true");
        Assert.Equal((1, 0, 0.2f, new Vector2(0.05f, 0.13f)), (unsaid.Yields, unsaid.YieldCorners, unsaid.YieldLeast, unsaid.YieldAge));
        var said = Bake("yields #true; yieldLeast 0; yieldAge 0 0; yieldCorners #true");
        Assert.Equal((1, 1, 0f, Vector2.Zero), (said.Yields, said.YieldCorners, said.YieldLeast, said.YieldAge));
    }
}
