//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a file says of its own particles beyond Unity's words: values that go by the strength of the play
//  (byStrength).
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

    [Fact]
    public void StrengthAllocatesNothing()
    {
        using var effect = Vfx3DRuntimeTests.Effect(Ring);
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
}
