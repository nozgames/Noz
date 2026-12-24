//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Held effects (VfxWorld3D.Hold, Burst): one play for many small bursts, each with its own place and
//  tint, its sub-emitters' too, and every run given back; the room a yielding particle leaves
//  (VfxWorld3D.Room); and trails that empty while their particle lives.
//

using System.Numerics;
using System.Reflection;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DHeldTests
{
    private readonly VfxParticleState3D[] _seen = new VfxParticleState3D[8192];

    // What stands between the eye and a sphere kept clear is drawn smaller (renderer yields); nothing else.
    [Fact]
    public void WhatYieldsMakesRoom()
    {
        var view = new VfxView3D { Position = new Vector3(0f, 20f, 0f), Forward = -Vector3.UnitY, Right = Vector3.UnitX, Up = -Vector3.UnitZ };
        var kept = new Vector4(0f, 1f, 0f, 1f);
        float Room(Vector3 at, float radius = 1f, float age = 1f) => VfxWorld3D.Room(at, radius, age, kept, view);

        var over = Room(new Vector3(1.6f, 3f, 0f));
        Assert.InRange(over, 0.2f, 0.9f);
        // What is left of it ends where the sphere does, as the camera sees it.
        Assert.InRange(1.6f * 19f / 17f - over * 19f / 17f, 0.99f, 1.3f);
        Assert.True(Room(new Vector3(0f, 3f, 0f)) is > 0.1f and < 0.3f);        // right over it: small, not gone
        Assert.Equal(1f, Room(new Vector3(3f, 3f, 0f)));                        // beside it
        Assert.Equal(1f, Room(new Vector3(0f, -1.1f, 0f)));                     // behind it
        Assert.Equal(1f, Room(new Vector3(0f, 3f, 0f), age: 0.02f));            // the flash of a shot covers all
        Assert.True(Room(new Vector3(0f, 3f, 0f), age: 0.09f) > Room(new Vector3(0f, 3f, 0f)));     // it draws in, it doesn't jump
    }

    // One particle for each burst, from a point, along +Y at 1 m/s, for a tenth of a second.
    private static VfxEmitter3D Emitter()
    {
        var e = Vfx3D.DefaultEmitter();
        e.Modules = VfxModules3D.Emission;
        (e.Duration, e.Looping, e.SimulationSpace, e.BurstCount) = (0.1f, 0, VfxSpace3D.World, 1);
        e.Bursts[0] = new VfxBurst3D { CountMin = 1, CountMax = 1, Cycles = 1, Probability = 1f };
        e.Curves[(int)VfxCurveId3D.RateOverTime] = VfxCurve3D.Constant(0f);
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(0.1f);
        e.Curves[(int)VfxCurveId3D.StartSpeed] = VfxCurve3D.Constant(1f);
        return e;
    }

    private static Vfx3D Effect(params VfxEmitter3D[] emitters) =>
        Vfx3D.Create("test", emitters, [.. emitters.Select((_, i) => $"e{i}")], [], [], [], []);

    private static Vfx3D WithSubEmitter(VfxSubEmitterType3D type)
    {
        var (root, sub) = (Emitter(), Emitter());
        root.Modules |= VfxModules3D.SubEmitters;
        root.SubEmitterCount = 1;
        root.SubEmitters[0] = new VfxSubEmitter3D { Type = type, Emitter = 1, Probability = 1f };
        sub.IsSubEmitter = 1;
        return Effect(root, sub);
    }

    // Its +Y points along X.
    private static Matrix4x4 Sideways(Vector3 at) => Matrix4x4.CreateRotationZ(-MathF.PI / 2f) * Matrix4x4.CreateTranslation(at);

    [Theory]
    [InlineData(VfxSubEmitterType3D.Birth)]
    [InlineData(VfxSubEmitterType3D.Death)]
    public void Held_SubEmittersEmitWhereTheBurstWas_AndGiveTheirRunsBack(VfxSubEmitterType3D type)
    {
        using var world = new VfxWorld3D(maxRuns: 64);
        var held = world.Hold(WithSubEmitter(type));
        var (runs, seen) = (world.RunCount, 0);
        for (var i = 0; i < 300; i++)
        {
            // Two places by turns: what comes of one burst stays with it when the next is elsewhere.
            var (far, tint) = (i & 1) == 0 ? (new Vector3(50f, 1f, 0f), new Vector4(1f, 0f, 0f, 1f)) : (new Vector3(-50f, 1f, 0f), new Vector4(0f, 1f, 0f, 1f));
            world.Burst(held, (i & 1) == 0 ? Sideways(far) : Matrix4x4.CreateTranslation(far), tint);
            world.Update(0.02f);
            foreach (ref readonly var p in _seen.AsSpan(0, world.CopyParticles(_seen)))
            {
                Assert.InRange(MathF.Abs(p.Position.X), 49.9f, 50.5f);
                var way = p.Position.X > 0f ? Vector3.UnitX : Vector3.UnitY;
                Assert.True(Vector3.Distance(way, p.Velocity) < 0.001f, $"{p.Velocity} at {p.Position}");
                if (p.Emitter == 1) seen++;
            }
            foreach (var (at, color) in Colors(world)) Assert.Equal(at.X > 0f ? new Vector4(1f, 0f, 0f, 1f) : new Vector4(0f, 1f, 0f, 1f), color);
        }
        for (var i = 0; i < 50; i++) world.Update(0.02f);
        Assert.Equal((runs, 0, true), (world.RunCount, world.ParticleCount, world.IsPlaying(held)));
        Assert.True(seen > 300, $"{seen} particles of the sub-emitter");
        Assert.Equal((0L, 0L), (world.DroppedPlays, world.DroppedParticles));
        world.Stop(held);
        world.Update(0.02f);
        Assert.Equal((0, 0), (world.RunCount, world.InstanceCount));
    }

    // Where each live particle is and the colour it was born with.
    private static IEnumerable<(Vector3, Vector4)> Colors(VfxWorld3D world)
    {
        var all = (Array)typeof(VfxWorld3D).GetField("_particles", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(world)!;
        var type = all.GetType().GetElementType()!;
        for (var i = 0; i < 64; i++)
            if (all.GetValue(i) is { } p && (int)type.GetField("Run")!.GetValue(p)! >= 0)
                yield return ((Vector3)type.GetField("Position")!.GetValue(p)!, (Vector4)type.GetField("StartColor")!.GetValue(p)!);
    }

    // What lies in its emitter's own plane keeps the plane of the burst it came from while others burst elsewhere: one held play
    // draws what a play for each place would, a slanted, stretched and mirrored one too.
    [Theory]
    [InlineData(VfxRenderMode3D.Billboard, 0f)]
    [InlineData(VfxRenderMode3D.Billboard, 30f)]
    [InlineData(VfxRenderMode3D.Mesh, 30f)]
    public void Held_AlignedParticlesKeepTheirBurstsPlane(VfxRenderMode3D mode, float turned)
    {
        var e = Emitter();
        e.MaxParticleSize = 0f;         // the view below has no size to hold them to
        (e.RenderMode, e.Alignment, e.Rotation) = (mode, VfxAlignment3D.Local, Quaternion.CreateFromAxisAngle(Vector3.UnitX, turned * MathF.PI / 180f));
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(1f);
        var effect = Effect(e);
        Matrix4x4[] places =
        [
            Matrix4x4.CreateTranslation(1f, 0f, 0f),
            Sideways(new Vector3(0f, 2f, 0f)),
            Matrix4x4.CreateScale(2f, 1f, 0.5f) * Matrix4x4.CreateRotationY(1f) * Matrix4x4.CreateTranslation(0f, 0f, 3f),
            Matrix4x4.CreateScale(-1f, 1f, 1f) * Matrix4x4.CreateRotationX(0.7f),
        ];
        using var world = new VfxWorld3D();
        var held = world.Hold(effect);
        foreach (var place in places) world.Burst(held, place, Vector4.One);
        world.Update(0.02f);        // and once the run has gone on to the last of them
        Assert.Equal((1, places.Length), (world.RunCount, world.ParticleCount));

        var drawn = Drawn(world, places.Length);
        foreach (var place in places)
        {
            using var alone = new VfxWorld3D();
            alone.Play(effect, place, Vector4.One);
            alone.Update(0.02f);
            var one = Assert.Single(Drawn(alone, 1));
            Assert.Contains(drawn, d => Vector3.Distance(d.AxisX, one.AxisX) + Vector3.Distance(d.AxisY, one.AxisY) + Vector3.Distance(d.AxisZ, one.AxisZ) < 1e-4f);
        }
        Assert.Equal(places.Length, drawn.Select(d => (d.AxisX, d.AxisY)).Distinct().Count());
    }

    // The first run's particles as Draw builds them for the graphics card.
    private static VfxParticleInstance3D[] Drawn(VfxWorld3D world, int count)
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        T Field<T>(string name) => (T)typeof(VfxWorld3D).GetField(name, hidden)!.GetValue(world)!;
        var (start, order) = (Field<int[]>("_runStart"), Field<int[]>("_order"));
        (start[0], start[1]) = (0, count);
        for (var i = 0; i < count; i++) order[i] = i;
        var view = new VfxView3D { Position = new Vector3(0f, 0f, 20f), Forward = -Vector3.UnitZ, Right = Vector3.UnitX, Up = Vector3.UnitY };
        Assert.Equal(count, (int)typeof(VfxWorld3D).GetMethod("BuildParticles", hidden)!.Invoke(world, [0, view])!);
        return Field<VfxParticleInstance3D[]>("_drawInstances")[..count];
    }

    [Fact]
    public void Held_EmitsNothingByItself_EvenPrewarmed()
    {
        using var world = new VfxWorld3D();
        var e = Emitter();
        (e.Looping, e.Prewarm, e.Duration) = (1, 1, 1f);
        e.Curves[(int)VfxCurveId3D.RateOverTime] = VfxCurve3D.Constant(50f);
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(1f);
        var effect = Effect(e);
        var held = world.Hold(effect);
        Assert.Equal((0, true), (world.ParticleCount, world.IsPlaying(held)));
        for (var i = 0; i < 20; i++) world.Update(0.05f);
        Assert.Equal((0, true), (world.ParticleCount, world.IsPlaying(held)));
        world.Play(effect, Vector3.Zero);
        Assert.True(world.ParticleCount > 0);       // played, it does
    }

    [Theory]
    [InlineData(VfxInheritMode3D.Initial)]
    [InlineData(VfxInheritMode3D.Current)]
    public void Held_BurstsInheritNoVelocityFromEachOther(VfxInheritMode3D mode)
    {
        using var world = new VfxWorld3D();
        var e = Emitter();
        e.Modules |= VfxModules3D.InheritVelocity;
        e.InheritMode = mode;
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(1f);
        var held = world.Hold(Effect(e));
        for (var i = 0; i < 20; i++)
        {
            world.Burst(held, Matrix4x4.CreateTranslation((i & 1) == 0 ? 50f : -50f, 0f, 0f), Vector4.One);
            world.Update(0.02f);
            world.Burst(held, Matrix4x4.CreateTranslation((i & 1) == 0 ? 50f : -50f, 0f, 0f), Vector4.One);
            foreach (ref readonly var p in _seen.AsSpan(0, world.CopyParticles(_seen)))
            {
                Assert.Equal(50f, MathF.Abs(p.Position.X), 0.001f);
                Assert.True(Vector3.Distance(Vector3.UnitY, p.Velocity) < 0.001f, $"{p.Velocity} at {p.Position}");
            }
        }
    }

    // One particle that stands where it is born for 100 s, with a trail whose points live a tenth of a second.
    private static VfxEmitter3D StandingTrail()
    {
        var e = Emitter();
        e.Modules |= VfxModules3D.Trails;
        (e.SimulationSpace, e.TrailWorldSpace, e.TrailMinVertexDistance) = (VfxSpace3D.Local, 1, 0.2f);
        e.Curves[(int)VfxCurveId3D.StartLifetime] = VfxCurve3D.Constant(100f);
        e.Curves[(int)VfxCurveId3D.StartSpeed] = VfxCurve3D.Constant(0f);
        e.Curves[(int)VfxCurveId3D.TrailLifetime] = VfxCurve3D.Constant(0.001f);
        return e;
    }

    // A particle that doesn't move leaves no new points; the old ones die and the trail empties while it lives, then
    // starts again. Once its head went round the ring to 0, the newest point of the empty trail in slot 0 was index -1.
    [Fact]
    public void Trail_ThatEmptiesWhileItsParticleLives_StartsAgain_RoundTheRing()
    {
        using var world = new VfxWorld3D(maxTrails: 4);
        var effect = world.Play(Effect(StandingTrail()), Vector3.Zero);
        var (empties, last) = (0, -1);
        for (var i = 0; i < 500; i++)
        {
            world.Update(0.02f);
            var points = world.TrailPoints(0);
            if (last >= 0) Assert.InRange(points, 0, 1);
            if (points == 0 && last != 0) empties++;
            if (last == 0) Assert.Equal(1, points);        // started again at once
            last = points;
        }
        Assert.True(empties > VfxWorld3D.MaxTrailPoints + 1, $"{empties} times empty");
        Assert.Equal((1, 1, true), (world.ParticleCount, world.TrailCount, world.IsPlaying(effect)));
    }

    // A full ring that wraps by overflow, empties while its particle is held still, then fills again.
    [Fact]
    public void Trail_FullAndWrapped_EmptiesWhileHeld_AndFillsAgain()
    {
        using var world = new VfxWorld3D(maxTrails: 4);
        var effect = world.Play(Effect(StandingTrail()), Vector3.Zero);
        var x = 0f;
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < VfxWorld3D.MaxTrailPoints + 13; i++)      // a point a step, each new one pushing the oldest out
            {
                world.SetTransform(effect, Matrix4x4.CreateTranslation(x += 1f, 0f, 0f));
                world.Update(0.001f);
            }
            Assert.Equal(VfxWorld3D.MaxTrailPoints, world.TrailPoints(0));
            var held = 0;
            for (; held < 20 && world.TrailPoints(0) > 0; held++) world.Update(0.02f);     // held where it is: every point dies
            Assert.Equal((0, 1), (world.TrailPoints(0), world.ParticleCount));
            world.Update(0.02f);
            Assert.Equal(1, world.TrailPoints(0));
        }
        Assert.Equal(-1, world.TrailPoints(1));
    }
}
