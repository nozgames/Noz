//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a file says of its own particles beyond Unity's words: values that go by the strength of the play
//  (byStrength), a wait before each is born, by its place or its order (startAlong, particleDelay), and
//  how large a mesh may be on the screen (maxMeshSize).
//

using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DStrengthTests
{
    private const float Frame = 1f / 60f;

    private static VfxParticleState3D[] Particles(VfxWorld3D world)
    {
        var buffer = new VfxParticleState3D[world.ParticleCount];
        return buffer[..world.CopyParticles(buffer)];
    }

    // What would be drawn of a world's first run, unsorted.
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

    // ---- strength ----

    // Every module at work, so that each value of a file has a say in where a particle is or how it is drawn.
    private const string Busy = """
        version 1
        emitter "a" {
            looping #false; duration 1; startLifetime 2; startSpeed 2; startSize3D #true; startRotation3D #true; startColor "#FF8040"
            emission { rateOverTime 30; rateOverDistance 5; burst { time 0; count 8 } }
            shape { arcMode burstSpread }
            velocityOverLifetime { linearX 1; orbitalY 1; radial 1; offsetX 1 }
            limitVelocityOverLifetime { speed 3; drag 1; dampen 0.5 }
            inheritVelocity { }
            forceOverLifetime { x 1 }
            colorOverLifetime { color "#FFFFFF" }
            colorBySpeed { color "#FFFFFF"; speedRange 0 5 }
            sizeOverLifetime { size 1 }
            sizeBySpeed { size 1; speedRange 0 5 }
            rotationOverLifetime { separateAxes #true }
            noise { strength 1; rotationAmount 0.5; sizeAmount 0.5; scrollSpeed 1 }
            textureSheetAnimation { numTilesX 4; numTilesY 4 }
            trails { }
            renderer { silhouette octagon }
        }
        """;

    private static readonly VfxView3D View = new() { Position = new(0f, 1f, 12f), Forward = -Vector3.UnitZ, Right = Vector3.UnitX, Up = Vector3.UnitY, TanHalfFovY = 0.5f };

    private static string Looks(string text, float strength)
    {
        using var effect = Vfx3DRuntimeTests.Effect(text);
        using var world = new VfxWorld3D(seed: 7);
        var handle = world.Play(effect, Matrix4x4.Identity, Vector4.One, strength: strength);
        for (var i = 1; i <= 50; i++)
        {
            world.SetTransform(handle, Matrix4x4.CreateTranslation(i * 0.02f, 0f, 0f));
            world.Update(Frame);
        }
        var all = Drawn(world, View);
        Assert.NotEmpty(all);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(all.AsSpan());
        var trail = new Vector4[32];
        var points = world.TrailStrip(handle, trail);
        return $"{all.Length} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))} {string.Join(" ", trail[..points])}";
    }

    private static string With(string place, string word, string value) => Vfx3DTextEdit.SetSettingText(Busy, "a", place, word, value);

    public static TheoryData<string, string> CurveTerms()
    {
        var all = new TheoryData<string, string>();
        foreach (var t in Vfx3DVocabulary.Terms.Where(t => t.Kind == Vfx3DKind.Curve)) all.Add(t.Place, t.Word);
        return all;
    }

    // Whatever value goes by the strength, at none of it the play is that of the first number, at all of it that of the second:
    // no place in the simulation or the drawing leaves the strength out.
    [Theory]
    [MemberData(nameof(CurveTerms))]
    public void EveryCurveGoesByTheStrength(string place, string word)
    {
        var by = With(place, word, "byStrength 0.4 .. 0.7");
        Assert.Equal(Looks(With(place, word, "0.4"), 1f), Looks(by, 0f));
        Assert.Equal(Looks(With(place, word, "0.7"), 1f), Looks(by, 1f));
    }

    [Theory]
    [InlineData("", "startColor")]
    [InlineData("colorOverLifetime", "color")]
    [InlineData("colorBySpeed", "color")]
    public void EveryColorGoesByTheStrength(string place, string word)
    {
        var by = With(place, word, "byStrength \"#204060\" .. \"#C0A080\"");
        Assert.Equal(Looks(With(place, word, "\"#204060\""), 1f), Looks(by, 0f));
        Assert.Equal(Looks(With(place, word, "\"#C0A080\""), 1f), Looks(by, 1f));
        Assert.NotEqual(Looks(by, 0f), Looks(by, 1f));
    }

    private const string Ring = """
        version 1
        emitter "ring" {
            looping #false; duration 0.1; startLifetime 1; startSpeed 0; startSize byStrength 1 .. 2; simulationSpace world
            emission { rateOverTime 0; burst { time 0; count byStrength 1 .. 3 } }
            shape { enabled #false }
            renderer { silhouette octagon; hollow byStrength 0.9 .. 0.5 }
        }
        """;

    // One held play for soft and hard: what is alive keeps the strength of its own burst.
    [Fact]
    public void AHeldPlaysBurstsKeepTheirOwnStrength()
    {
        using var effect = Vfx3DRuntimeTests.Effect(Ring);
        using var world = new VfxWorld3D(seed: 3);
        var held = world.Hold(effect);
        world.Burst(held, Matrix4x4.Identity, Vector4.One, 0f);
        world.Update(Frame);
        world.Burst(held, Matrix4x4.CreateTranslation(5f, 0f, 0f), Vector4.One);
        world.Burst(held, Matrix4x4.CreateTranslation(9f, 0f, 0f), Vector4.One, 0.5f);
        world.Update(Frame);
        var particles = Particles(world);
        Assert.Equal((1, 3, 2), (particles.Count(p => p.Position.X < 1f), particles.Count(p => p.Position.X is > 4f and < 6f), particles.Count(p => p.Position.X > 8f)));
        Assert.All(particles, p => Assert.Equal(p.Position.X < 1f ? 1f : p.Position.X < 6f ? 2f : 1.5f, p.Size, 4));
        var seen = new VfxInstanceState3D[1];
        world.CopyInstances(seen);
        // The area the open middles leave: their hollow is each its own too.
        Assert.Equal(1f * (1f - 0.81f) + 3 * 4f * (1f - 0.25f) + 2 * 2.25f * (1f - 0.49f), seen[0].Area, 3);
    }

    [Theory]
    [InlineData(-1f, 0f)]
    [InlineData(7f, 1f)]
    [InlineData(float.NaN, 1f)]
    public void AStrengthIsHeldTo0And1(float given, float taken) => Assert.Equal(Looks(Ring, taken), Looks(Ring, given));

    // What a particle leaves or dies into has the strength it was born with, not the one of the last burst.
    [Theory]
    [InlineData("birth")]
    [InlineData("death")]
    public void ASubEmitterHasTheStrengthOfItsParticle(string type)
    {
        using var effect = Vfx3DRuntimeTests.Effect($$"""
            version 1
            emitter "a" {
                looping #false; duration 0.1; startLifetime 0.1; startSpeed 0; simulationSpace world
                emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
                subEmitters { {{type}} "b" { } }
            }
            emitter "b" {
                looping #false; duration 0.05; startLifetime 1; startSpeed 0; startSize byStrength 1 .. 3; simulationSpace world
                emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
            }
            """);
        using var world = new VfxWorld3D();
        var held = world.Hold(effect);
        world.Burst(held, Matrix4x4.Identity, Vector4.One, 0f);
        world.Burst(held, Matrix4x4.CreateTranslation(5f, 0f, 0f), Vector4.One, 1f);
        for (var i = 0; i < 12; i++) world.Update(Frame);
        var left = Particles(world).Where(p => p.Emitter == 1).OrderBy(p => p.Position.X).Select(p => p.Size).ToArray();
        Assert.Equal([1f, 3f], left);
    }

    // ---- a time of its own ----

    private static string Field(string start, string shape = "shapeType circle; radius 4", string more = "", int count = 200) => $$"""
        version 1
        emitter "field" {
            looping #false; duration 0.1; startLifetime 0.5; startSpeed 0; startSize 0.3; {{start}}
            emission { rateOverTime 0; burst { time 0; count {{count}} } }
            shape { {{shape}} }
            {{more}}
        }
        """;

    // From the outside in: whoever is there has waited as long as its place says, and lives its whole life from then on.
    [Theory]
    [InlineData("shapeType circle; radius 4")]
    [InlineData("shapeType circle; radius 4; position 1 0 2; rotation 0 0 90")]
    [InlineData("shapeType sphere; radius 4")]
    public void AFieldGoesFromTheOutsideIn(string shape)
    {
        using var effect = Vfx3DRuntimeTests.Effect(Field("startAlong distance; particleDelay curve { key 0 0.4; key 1 0 }", shape));
        using var world = new VfxWorld3D(seed: 5);
        var handle = world.Play(effect, Vector3.Zero);
        var middle = shape.Contains("position") ? new Vector3(1f, 0f, 2f) : Vector3.Zero;
        var most = 0;
        for (var i = 1; i <= 60; i++)
        {
            world.Update(Frame);
            var time = (i - 1) * Frame;         // a burst of time 0 is born as the first frame ends
            var there = Particles(world);
            most = Math.Max(most, there.Length);
            Assert.Equal(there.Length, world.CountParticles(handle));
            Assert.Equal(there.Length, world.CountDrawnParticles(handle));
            foreach (var p in there)
            {
                var delay = 0.4f * (1f - Vector3.Distance(p.Position, middle) / 4f);
                Assert.InRange(time - delay, -0.005f, 0.505f);
                Assert.Equal(time - delay, p.Age, 0.005f);
                Assert.Equal(0.5f, p.Lifetime);
            }
            if (i == 7) Assert.All(there, p => Assert.True(Vector3.Distance(p.Position, middle) > 2.9f));
        }
        Assert.True(most > 150, $"{most} at once");
        Assert.False(world.IsPlaying(handle));          // over at 0.9 s, and nothing left behind
        Assert.Equal((0, 0L), (world.ParticleCount, world.DroppedParticles));
    }

    [Theory]
    [InlineData("x", "shapeType box; scale 4 1 2")]
    [InlineData("y", "shapeType box; scale 1 4 1")]
    [InlineData("z", "shapeType rectangle; scale 1 1 4")]
    public void AlongAnAxisItGoesFromEndToEnd(string axis, string shape)
    {
        using var effect = Vfx3DRuntimeTests.Effect(Field($"startAlong {axis}; startLifetime curve {{ key 0 1; key 1 3 }}", shape).Replace("startLifetime 0.5; ", ""));
        using var world = new VfxWorld3D(seed: 5);
        world.Play(effect, Vector3.Zero);
        world.Update(Frame);
        var there = Particles(world);
        Assert.Equal(200, there.Length);
        foreach (var p in there)
        {
            var at = axis == "x" ? p.Position.X : axis == "y" ? p.Position.Y : p.Position.Z;
            Assert.Equal(1f + 2f * (at / 4f + 0.5f), p.Lifetime, 0.02f);
        }
        Assert.True(there.Max(p => p.Lifetime) - there.Min(p => p.Lifetime) > 1.8f);
    }

    [Fact]
    public void ByOrderTheyComeOneAfterTheOther()
    {
        using var effect = Vfx3DRuntimeTests.Effect(Field("startAlong order; particleDelay curve { key 0 0; key 1 0.4 }", "shapeType circle; radius 1; radiusThickness 0; arcMode burstSpread", count: 5));
        using var world = new VfxWorld3D();
        world.Play(effect, Vector3.Zero);
        var seen = new List<int>();
        for (var i = 1; i <= 28; i++)
        {
            world.Update(Frame);
            seen.Add(Particles(world).Length);
        }
        // One every tenth of a second, the first at once and round the circle in order.
        Assert.Equal((1, 1, 2, 3, 4, 5), (seen[0], seen[5], seen[7], seen[13], seen[19], seen[25]));
        var oldest = Particles(world).OrderByDescending(p => p.Age).Select(p => (int)MathF.Round(MathF.Atan2(p.Position.Z, p.Position.X) / MathF.Tau * 5f + 5f) % 5);
        Assert.Equal([0, 1, 2, 3, 4], oldest);
    }

    // What begins with a particle begins when it is there: its trail, and the emitter it starts at its birth.
    [Fact]
    public void ATrailAndASubEmitterBeginWhenItIsBorn()
    {
        using var effect = Vfx3DRuntimeTests.Effect("""
            version 1
            emitter "a" {
                looping #false; duration 0.1; startLifetime 1; startSpeed 2; particleDelay 0.2
                emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
                trails { minimumVertexDistance 0.01 }
                subEmitters { birth "b" { } }
            }
            emitter "b" {
                looping #false; duration 0.05; startLifetime 1; startSpeed 0
                emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
            }
            """);
        using var world = new VfxWorld3D();
        var handle = world.Play(effect, Vector3.Zero);
        for (var i = 0; i < 11; i++) world.Update(Frame);
        Assert.Equal((0, 0, true), (Particles(world).Length, world.TrailCount, world.IsPlaying(handle)));
        for (var i = 0; i < 5; i++) world.Update(Frame);
        Assert.Equal((2, 1), (Particles(world).Length, world.TrailCount));
        var first = Particles(world).Single(p => p.Emitter == 0);
        Assert.Equal(2f * first.Age, first.Position.Y, 0.001f);         // it stood still so long
        Assert.InRange(first.Age, 0.045f, 0.07f);
    }

    [Fact]
    public void StopTakesWhatIsNotBornYet()
    {
        using var effect = Vfx3DRuntimeTests.Effect(Field("startAlong distance; particleDelay curve { key 0 0.4; key 1 0 }"));
        using var world = new VfxWorld3D(seed: 5);
        var handle = world.Play(effect, Vector3.Zero);
        for (var i = 0; i < 6; i++) world.Update(Frame);
        var there = Particles(world).Length;
        Assert.InRange(there, 20, 150);
        world.Stop(handle);
        Assert.Equal((there, there), (world.ParticleCount, world.CountParticles(handle)));
        for (var i = 0; i < 31; i++) world.Update(Frame);
        Assert.Equal((0, false), (world.ParticleCount, world.IsPlaying(handle)));
    }

    [Fact]
    public void WaitingAndStrengthAllocateNothing()
    {
        using var effect = Vfx3DRuntimeTests.Effect(Field("startAlong distance; particleDelay curve { key 0 0.4; key 1 0 }; simulationSpace world", more: "trails { } renderer { silhouette octagon; hollow byStrength 0.9 .. 0.5 }", count: 20));
        using var world = new VfxWorld3D(4096, 64, 8, 256);
        var held = world.Hold(effect);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                if (i % 5 == 0) world.Burst(held, Matrix4x4.Identity, Vector4.One, i % 10 * 0.1f);
                world.Update(Frame);
            }
        }
        Frames(100);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Frames(300);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // ---- a mesh's largest size ----

    // Nothing but its bounds: one made in full wants a graphics card.
    private static Mesh Box(Vector3 size)
    {
        var box = (Mesh)RuntimeHelpers.GetUninitializedObject(typeof(Mesh));
        GC.SuppressFinalize(box);
        typeof(Mesh).GetProperty(nameof(Mesh.BoundsMin))!.SetValue(box, size * -0.5f);
        typeof(Mesh).GetProperty(nameof(Mesh.BoundsMax))!.SetValue(box, size * 0.5f);
        return box;
    }

    // The share of the screen's height from corner to corner of a turned box, this far from the eye.
    private static float Share(string renderer, float far, Vector3 box, bool orthographic = false)
    {
        using var effect = Vfx3DRuntimeTests.Effect($$"""
            version 1
            emitter "cube" {
                looping #false; duration 0.1; startLifetime 1; startSpeed 0; startSize 0.5; startRotation3D #true
                startRotationX 20; startRotationY 50; startRotation 70
                emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false }
                renderer { renderMode mesh; mesh "box"; {{renderer}} }
            }
            """);
        effect.ResolveAssets(meshResolver: _ => Box(box));
        using var world = new VfxWorld3D();
        world.Play(effect, Vector3.Zero);
        world.Update(Frame);
        var view = new VfxView3D { Position = new(0f, 0f, far), Forward = -Vector3.UnitZ, Right = Vector3.UnitX, Up = Vector3.UnitY, TanHalfFovY = 0.5f, OrthographicHeight = orthographic ? 1f : 0f };
        var one = Assert.Single(Drawn(world, view));
        var (x, y, z) = (one.AxisX * box.X, one.AxisY * box.Y, one.AxisZ * box.Z);
        return new[] { x + y + z, x + y - z, x - y + z, x - y - z }.Max(d => d.Length()) / (orthographic ? 1f : far);
    }

    [Fact]
    public void AMeshNearTheEyeIsHeldToItsShareOfTheScreen()
    {
        var cube = Vector3.One;
        var whole = 0.5f * MathF.Sqrt(3f);
        foreach (var far in new[] { 0.3f, 1f, 3f, 12f })
        {
            Assert.Equal(whole / far, Share("", far, cube), 3);                             // unsaid as large as ever
            Assert.Equal(whole / far, Share("maxParticleSize 0.1", far, cube), 3);          // which has no say of a mesh
            Assert.Equal(MathF.Min(whole / far, 0.2f), Share("maxMeshSize 0.2", far, cube), 3);
        }
        // Of a mesh that isn't a metre wide what is seen of it, not its size.
        Assert.Equal(0.2f, Share("maxMeshSize 0.2", 2f, new Vector3(0.2f, 3f, 0.2f)), 3);
        Assert.Equal(0.5f * MathF.Sqrt(0.03f), Share("maxMeshSize 0.2", 1f, new Vector3(0.1f)), 3);
        Assert.Equal(0.2f, Share("maxMeshSize 0.2", 40f, cube, orthographic: true), 3);
    }
}
