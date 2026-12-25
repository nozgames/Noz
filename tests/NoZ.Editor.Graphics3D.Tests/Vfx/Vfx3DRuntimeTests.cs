//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  VfxWorld3D without graphics: emission, bursts, sub-emitters, spaces, pools, handles, and
//  that stepping and playing allocate nothing once warm.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DRuntimeTests
{
    // The effects in the assets/vfx of the game around the engine, whatever their names; none without a game.
    internal static readonly string[] GameEffects = EffectsOf(EngineFolder.Game);

    internal static string[] EffectsOf(string? game) =>
        game != null && Path.Combine(game, "assets", "vfx") is var folder && Directory.Exists(folder) ? EffectsIn(folder) : [];

    private static string[] EffectsIn(string folder) =>
        Directory.GetFiles(folder, "*.vfx3d").Select(p => Path.GetFileNameWithoutExtension(p)).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    // The game's effects and the tests' own (fixtures/effects); of two with one name, the game's.
    internal static string[] AllEffects() =>
        GameEffects.Union(EffectsIn(Path.GetDirectoryName(OwnPath("sparks"))!)).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    internal static string SamplePath(string name) =>
        GameEffects.Contains(name) ? Path.Combine(EngineFolder.Game!, "assets", "vfx", name + ".vfx3d") : OwnPath(name);

    private static string OwnPath(string name) => EngineFolder.File($"tests/NoZ.Editor.Graphics3D.Tests/fixtures/effects/{name}.vfx3d");

    // One of AllEffects. With CRLF line ends whatever the checkout has (a Mac's has LF): what the text tests edit and keep.
    internal static string Sample(string name) => File.ReadAllText(SamplePath(name)).ReplaceLineEndings("\r\n");

    // The tests' own of that name, for a test that knows what is in it: a game's may be another effect.
    internal static string Own(string name) => File.ReadAllText(OwnPath(name)).ReplaceLineEndings("\r\n");

    // A file of the tests' own, with the comments, ranges and blocks they edit: the game's change with its look.
    internal static string Fixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "vfx", name + ".vfx3d")).ReplaceLineEndings("\r\n");

    internal static Vfx3D Effect(string text, string name = "test")
    {
        Graphics3DModule.RegisterAssetTypes();
        return Vfx3DSource.Parse(text).Bake().ToAsset(name);
    }

    private static void Run(VfxWorld3D world, float seconds, float dt = 1f / 60f)
    {
        for (var t = 0f; t < seconds - 1e-5f; t += dt) world.Update(MathF.Min(dt, seconds - t));
    }

    private static VfxParticleState3D[] Particles(VfxWorld3D world)
    {
        var buffer = new VfxParticleState3D[world.ParticleCount];
        var n = world.CopyParticles(buffer);
        return buffer[..n];
    }

    // A scale in the play's transform spreads the shape and the speeds, never the particles; the
    // play's sizeScale scales the particles too, once, a size inherited by a sub-emitter included.
    [Fact]
    public void SizeScaleScalesTheParticlesAndTheTransformOnlySpreadsThem()
    {
        using var effect = Effect("""
            version 1
            emitter "coal" {
                looping #false; duration 0.1; startLifetime 1; startSpeed 2; startSize 0.4
                emission { rateOverTime 0; burst { time 0; count 1 } }
                subEmitters { birth "spark" { inherit size } }
            }
            emitter "spark" {
                looping #false; duration 0.1; startLifetime 1; startSpeed 0; startSize 0.5
                emission { rateOverTime 0; burst { time 0; count 1 } }
            }
            """);
        float Size(float scale, float sizeScale, int emitter)
        {
            using var world = new VfxWorld3D(64, 16, 4, 0, seed: 7);
            world.Play(effect, Matrix4x4.CreateScale(scale), Vector4.One, sizeScale);
            world.Update(1f / 60f);
            world.Update(1f / 60f);
            return Particles(world).First(p => p.Emitter == emitter).Size;
        }
        Assert.Equal(0.4f, Size(1f, 1f, 0), 4);
        Assert.Equal(0.4f, Size(0.3f, 1f, 0), 4);
        Assert.Equal(0.12f, Size(0.3f, 0.3f, 0), 4);
        Assert.Equal(0.2f, Size(1f, 1f, 1), 4);
        Assert.Equal(0.06f, Size(0.3f, 0.3f, 1), 4);
    }

    // A burst at time 0 is born at age 0 on the frame its effect was played in, however long that
    // frame: a 31 ms flash on a 33 ms frame is drawn once at full strength, not dropped.
    [Fact]
    public void ABurstIsBornAtAgeZeroOnItsFirstFrame()
    {
        using var effect = Effect("""
            version 1
            emitter "flash" {
                looping #false; duration 0.08; startLifetime 0.031; startSpeed 0
                emission { rateOverTime 0; burst { time 0; count 1 } }
            }
            """);
        using var world = new VfxWorld3D(16, 4, 2, 0);
        world.Play(effect, Vector3.Zero);
        world.Update(0.033f);
        var born = Particles(world);
        Assert.Single(born);
        Assert.Equal(0f, born[0].Age);
        world.Update(0.033f);
        Assert.Equal(0, world.ParticleCount);
    }

    [Fact]
    public void DiagnosticsIncludeMissingTrailAndRendererAssets()
    {
        using var effect = Effect("""
            version 1
            emitter "streak" {
                trails { texture "tail" }
                renderer { texture "head" }
            }
            emitter "chip" {
                renderer { renderMode mesh; mesh "rock" }
            }
            """);
        effect.ResolveAssets(_ => null, _ => null);
        Assert.Equal(["mesh/rock", "texture/head", "texture/tail"], effect.MissingAssets().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FrozenWorldCanReplaceAnEffectThatLostAnEmitter()
    {
        using var changing = Effect("""
            version 1
            emitter "fire" { prewarm #true }
            emitter "old" { prewarm #true; trails { ratio 1 } }
            """, "reload-frozen");
        using var other = Effect("version 1\nemitter \"other\" { prewarm #true }", "other");
        using var world = new VfxWorld3D(512, 3, 2, 128);
        using var preview = new VfxWorld3D(256, 2, 1, 128);
        var held = preview.Play(changing, Vector3.Zero);
        Assert.True(preview.IsPlaying(held));
        var steady = world.Play(other, Vector3.Zero);
        var old = world.Play(changing, Vector3.Zero);
        Assert.True(world.TrailCount > 0);
        var kept = world.CountParticles(steady);
        var time = world.Time;

        // The editor can reimport between frames while the game skips Update.
        using var stream = new MemoryStream();
        Vfx3DSource.Parse("version 1\nemitter \"fire\" { prewarm #true }").Bake().Write(stream);
        stream.Position = 0;
        changing.LoadFromStream(stream, changing.Name);
        Assert.False(world.IsPlaying(old));
        var fresh = world.Play(changing, Vector3.Zero);
        Assert.True(world.IsPlaying(fresh));
        Assert.False(world.IsPlaying(old));
        Assert.Equal(time, world.Time);
        Assert.Equal(kept, world.CountParticles(steady));
        Assert.Equal(2, world.RunCount);
        Assert.Equal(0, world.TrailCount);
        Assert.Equal(0, world.DroppedPlays);

        // Each world observes the reload, even if another world already replayed it.
        preview.Update(0);
        Assert.False(preview.IsPlaying(held));
        Assert.Equal(0, preview.InstanceCount);
        Assert.Equal(0, preview.RunCount);
        Assert.Equal(0, preview.ParticleCount);
        Assert.Equal(0, preview.TrailCount);
    }

    [Fact]
    public void SeededPreviewReplaysAfterOtherFramesWithoutRevivingHandles()
    {
        using var effect = Effect(Fixture("sparks"));
        using var world = new VfxWorld3D(4096, 64, 8, 64, seed: 123);
        var first = world.Play(effect, Vector3.Zero);
        Run(world, 0.1f);
        var particles = Particles(world);
        Run(world, 0.3f);
        world.Reset(123);
        Assert.Equal(0f, world.Time);
        Assert.Equal(0, world.PeakParticles);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.1f);
        Assert.False(world.IsPlaying(first));
        Assert.Equal(particles, Particles(world));
        world.Reset(42);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.1f);
        Assert.NotEqual(particles, Particles(world));
    }

    [Theory]
    [MemberData(nameof(Vfx3DTextEditTests.Samples), MemberType = typeof(Vfx3DTextEditTests))]
    public void SampleReplaysWithItsTrailsAndReleasesItsSlots(string name)
    {
        using var effect = Effect(Sample(name), name);
        using var world = new VfxWorld3D(2048, 128, 4, 256, seed: 123);
        void Preview()
        {
            var handle = world.Play(effect, Vector3.Zero);
            Assert.True(handle.IsValid);
            for (var i = 1; i <= 10; i++)
            {
                world.SetTransform(handle, new Vector3(i * 0.22f, 0f, 0f), Quaternion.Identity);
                world.Update(1f / 60f);
            }
        }

        Preview();
        var before = Particles(world);
        var trails = world.TrailCount;
        Run(world, 0.8f);
        world.Reset(123);
        Assert.Equal(0, world.TrailCount);
        Assert.Equal(0, world.RunCount);
        Preview();
        Assert.Equal(before, Particles(world));
        Assert.Equal(trails, world.TrailCount);
        Run(world, 3f);
        // A looping effect may wait for its first burst, or have only a chance of one each time round (a siege shot's stone
        // after 4 s, a forge's sparks): it runs on until something shows. An effect that shows nothing in 90 s is wrong.
        for (var left = 90f; effect.Loops && world.PeakParticles == 0 && left > 0f; left -= 0.5f) Run(world, 0.5f);
        Assert.True(world.PeakParticles > 0);
        Assert.Equal(0, world.DroppedParticles);
        Assert.Equal(0, world.DroppedPlays);
        Assert.Equal(0, world.DroppedTrails);
        if (effect.Loops) world.Clear();
        else Run(world, 7f);
        Assert.Equal(0, world.InstanceCount);
        Assert.Equal(0, world.ParticleCount);
        Assert.Equal(0, world.TrailCount);
        Assert.Equal(0, world.RunCount);
    }

    [Fact]
    public void StunStarsStayVisibleAcrossOrbitBoundaries()
    {
        using var effect = Effect(Own("stunned"));
        using var world = new VfxWorld3D(256, 16, 4, 8);
        world.Play(effect, Vector3.Zero);
        var stars = Array.IndexOf(effect.EmitterNames, "stars");
        for (var i = 0; i < 160; i++)
        {
            world.Update(1f / 60f);
            // Exclude the short fade-in and fade-out on each star.
            Assert.True(Particles(world).Count(p => p.Emitter == stars &&
                p.Age > p.Lifetime * 0.06f && p.Age < p.Lifetime * 0.94f) >= 3);
        }
    }

    [Fact]
    public void SparksFlyOut()
    {
        var effect = Effect(Fixture("sparks"));
        using var world = new VfxWorld3D(4096, 64, 8, 64, seed: 1);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.1f);
        var particles = Particles(world);
        Assert.InRange(particles.Length, 28 + 6 + 1, 40 + 10 + 1);     // two bursts and the flash
        Assert.Contains(particles, p => p.Position.Length() > 0.25f && p.Velocity.Length() > 2f);
        Run(world, 1.5f);
        Assert.Equal(0, world.ParticleCount);
        Assert.Equal(0, world.InstanceCount);                           // a one-shot ends by itself
    }

    [Fact]
    public void RateOverTimeEmitsEvenly()
    {
        var effect = Effect("""emitter "a" { startLifetime 10; emission { rateOverTime 20 } }""");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Run(world, 1f);
        Assert.InRange(world.ParticleCount, 19, 21);
        Run(world, 1f, 0.1f);                                           // a coarse step emits the same
        Assert.InRange(world.ParticleCount, 39, 41);
    }

    [Fact]
    public void BurstCyclesAndInterval()
    {
        var effect = Effect("""
            emitter "a" {
                duration 2; looping #false; startLifetime 10
                emission { rateOverTime 0; burst { time 0.1; count 5; cycles 3; interval 0.2 } }
            }
            """);
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.05f);
        Assert.Equal(0, world.ParticleCount);
        Run(world, 0.1f);
        Assert.Equal(5, world.ParticleCount);
        Run(world, 1f);
        Assert.Equal(15, world.ParticleCount);
    }

    [Fact]
    public void DeathSubEmitterStartsWhereParticlesDie()
    {
        var effect = Effect("""
            emitter "parent" {
                looping #false; duration 1; startLifetime 0.5; startSpeed 2
                emission { rateOverTime 0; burst { time 0; count 4 } }
                shape { shapeType sphere; radius 0 }
                subEmitters { death "pop" { inherit color } }
            }
            emitter "pop" {
                looping #false; duration 0.5; startLifetime 2; startSpeed 0
                emission { rateOverTime 0; burst { time 0; count 3 } }
                shape { enabled #false }
            }
            """);
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.25f);
        Assert.Equal(4, world.ParticleCount);                           // the sub-emitter does not play by itself
        Run(world, 0.5f);
        var particles = Particles(world);
        Assert.Equal(12, particles.Length);
        Assert.All(particles, p => Assert.Equal(1, p.Emitter));
        Assert.All(particles, p => Assert.InRange(p.Position.Length(), 0.8f, 1.2f));   // 2 m/s for 0.5 s
    }

    [Fact]
    public void BirthSubEmitterFollowsItsParticle()
    {
        var effect = Effect("""
            emitter "rocket" {
                looping #false; duration 1; startLifetime 1; startSpeed 4
                emission { rateOverTime 0; burst { time 0; count 1 } }
                shape { enabled #false }
                subEmitters { birth "smoke" }
            }
            emitter "smoke" {
                startLifetime 0.05; startSpeed 0; simulationSpace world
                emission { rateOverTime 200 }
                shape { enabled #false }
            }
            """);
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.5f);
        var particles = Particles(world);
        var rocket = Assert.Single(particles, p => p.Emitter == 0);
        var smoke = particles.Where(p => p.Emitter == 1).ToArray();
        Assert.NotEmpty(smoke);
        Assert.All(smoke, s => Assert.True(Vector3.Distance(s.Position, rocket.Position) < 0.3f, $"{s.Position} vs {rocket.Position}"));
    }

    // A hidden emitter (the editor's eye) is left out of drawing only: the same particles live,
    // at the same places, and its sub-emitters fire on time, whatever is hidden.
    [Fact]
    public void HiddenEmittersSimulateButAreNotDrawn()
    {
        const string Text = """
            emitter "parent" {
                looping #false; duration 1; startLifetime 0.5; startSpeed 2
                emission { rateOverTime 0; burst { time 0; count 4 } }
                shape { shapeType sphere; radius 0 }
                subEmitters { death "pop" }
            }
            emitter "pop" {
                looping #false; duration 0.5; startLifetime 2; startSpeed 0
                emission { rateOverTime 0; burst { time 0; count 3 } }
                shape { enabled #false }
            }
            """;
        var effect = Effect(Text);
        using var shown = new VfxWorld3D(4096, 64, 8, 64, seed: 7);
        using var hidden = new VfxWorld3D(4096, 64, 8, 64, seed: 7);
        var a = shown.Play(effect, Vector3.Zero);
        var b = hidden.Play(effect, Vector3.Zero);
        Assert.Equal(0u, hidden.GetHiddenEmitters(b));
        hidden.SetHiddenEmitters(b, 1u);                                // the parent hidden
        Assert.Equal(1u, hidden.GetHiddenEmitters(b));

        Run(shown, 0.25f);
        Run(hidden, 0.25f);
        Assert.Equal(4, hidden.CountParticles(b));
        Assert.Equal(0, hidden.CountDrawnParticles(b));                 // only the parent's are alive
        Assert.Equal(4, shown.CountDrawnParticles(a));

        Run(shown, 0.5f);
        Run(hidden, 0.5f);
        var p = Particles(shown);
        var q = Particles(hidden);
        Assert.Equal(12, q.Length);                                     // the hidden parent's deaths fired its pops
        Assert.Equal(p.Select(x => x.Position), q.Select(x => x.Position));
        Assert.Equal(12, hidden.CountDrawnParticles(b));                // the pops keep their own eye

        hidden.SetHiddenEmitters(b, 0b11u);
        Assert.Equal(0, hidden.CountDrawnParticles(b));
        hidden.SetHiddenEmitters(b, 0u);
        Assert.Equal(12, hidden.CountDrawnParticles(b));

        // A new play starts with nothing hidden; a stale handle reads and sets nothing.
        hidden.SetHiddenEmitters(b, 1u);
        hidden.Kill(b);
        Assert.Equal(0u, hidden.GetHiddenEmitters(b));
        var c = hidden.Play(effect, Vector3.Zero);
        Assert.Equal(0u, hidden.GetHiddenEmitters(c));
        hidden.SetHiddenEmitters(b, 1u);
        Assert.Equal(0u, hidden.GetHiddenEmitters(c));
    }

    // Hiding and showing every frame allocates nothing.
    [Fact]
    public void HidingAllocatesNothing()
    {
        var effect = Effect(Own("sparks"), "sparks");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        var h = world.Play(effect, Vector3.Zero);
        world.Update(1f / 60f);
        world.SetHiddenEmitters(h, 1u);
        world.CountDrawnParticles(h);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++)
        {
            world.SetHiddenEmitters(h, (uint)i & 3u);
            world.Update(1f / 60f);
            world.CountDrawnParticles(h);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void LocalSpaceMovesWithTheEffectWorldSpaceStays()
    {
        var local = Effect("""emitter "a" { startLifetime 10; startSpeed 0; emission { rateOverTime 0; burst { time 0; count 1 } }; shape { enabled #false } }""");
        var world = Effect("""emitter "a" { simulationSpace world; startLifetime 10; startSpeed 0; emission { rateOverTime 0; burst { time 0; count 1 } }; shape { enabled #false } }""");
        using var w = new VfxWorld3D(4096, 64, 8, 64);
        var a = w.Play(local, Vector3.Zero);
        var b = w.Play(world, Vector3.Zero);
        Run(w, 0.1f);
        w.SetTransform(a, Matrix4x4.CreateTranslation(5, 0, 0));
        w.SetTransform(b, Matrix4x4.CreateTranslation(5, 0, 0));
        Run(w, 0.1f);
        var particles = Particles(w);
        Assert.Equal(2, particles.Length);
        Assert.Contains(particles, p => Vector3.Distance(p.Position, new Vector3(5, 0, 0)) < 1e-3f);
        Assert.Contains(particles, p => p.Position.Length() < 1e-3f);
    }

    [Fact]
    public void ShapesPointAlongPlusY()
    {
        var effect = Effect("""emitter "a" { startLifetime 10; startSpeed 1; emission { rateOverTime 0; burst { time 0; count 50 } }; shape { shapeType cone; angle 0; radius 0 } }""");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero, VfxMath3D.FromUp(Vector3.UnitX));
        Run(world, 0.5f);
        Assert.All(Particles(world), p => Assert.True(Vector3.Distance(p.Position, new Vector3(0.5f, 0, 0)) < 0.02f, p.Position.ToString()));
    }

    [Fact]
    public void GravityModifierFallsAtNineEightyOne()
    {
        var effect = Effect("""emitter "a" { startLifetime 10; startSpeed 0; gravityModifier 1; emission { rateOverTime 0; burst { time 0; count 1 } }; shape { enabled #false } }""");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Run(world, 1f, 1f / 240f);
        var p = Assert.Single(Particles(world));
        Assert.InRange(p.Position.Y, -4.95f, -4.85f);      // ½ g t²
        Assert.InRange(p.Velocity.Y, -9.9f, -9.7f);
    }

    [Fact]
    public void MaxParticlesAndPoolsDropAndCount()
    {
        var effect = Effect("""emitter "a" { startLifetime 10; maxParticles 30; emission { rateOverTime 0; burst { time 0; count 50 } } }""");
        using var world = new VfxWorld3D(64, 8, 2, 8);
        var a = world.Play(effect, Vector3.Zero);
        var b = world.Play(effect, Vector3.Zero);
        var c = world.Play(effect, Vector3.Zero);
        Assert.True(a.IsValid && b.IsValid);
        Assert.False(c.IsValid);
        Assert.Equal(1, world.DroppedPlays);
        Run(world, 0.1f);
        Assert.Equal(60, world.ParticleCount);              // 30 + 30 of the 64 slots
        Assert.Equal(40, world.DroppedParticles);           // 20 + 20 over maxParticles
    }

    [Fact]
    public void AFullTrailPoolIsCounted()
    {
        var effect = Effect("""emitter "a" { startLifetime 10; emission { rateOverTime 0; burst { time 0; count 12 } } trails { } }""");
        using var world = new VfxWorld3D(64, 8, 2, 8);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.1f);
        Assert.Equal(12, world.ParticleCount);
        Assert.Equal(8, world.TrailCount);
        Assert.Equal(4, world.DroppedTrails);
    }

    // A live trail whose points all expire before its particle has gone a point's spacing is
    // empty while its particle lives; it starts again from the particle's next position. Each
    // point here (every 0.25 m at 1 m/s) is gone after 0.1 s, so the trail empties 32 times and
    // its ring's head comes round to 0 while it is empty: the newest point was then read at
    // slot -1 (Head + Count - 1), an IndexOutOfRangeException for the trail in slot 0.
    [Fact]
    public void ATrailThatEmptiesStartsAgainRoundTheRing()
    {
        var effect = Effect("""
            emitter "a" {
                looping #false; startLifetime 12; startSpeed 1
                emission { rateOverTime 0; burst { time 0; count 1 } }
                trails { lifetime 0.008333; minimumVertexDistance 0.25 }
            }
            """);
        using var world = new VfxWorld3D(16, 4, 2, 4);
        world.Play(effect, Vector3.Zero);
        var empties = 0;
        var restarts = 0;
        var previous = 1;
        for (var frame = 0; frame < 60 * 10; frame++)
        {
            world.Update(1f / 60f);
            Assert.Equal(1, world.ParticleCount);
            Assert.Equal(1, world.TrailCount);              // never freed while its particle lives
            var points = world.TrailPoints(0);
            Assert.InRange(points, 0, 1);
            if (points == 0 && previous == 1) empties++;
            if (points == 1 && previous == 0) restarts++;
            previous = points;
        }
        Assert.True(empties > VfxWorld3D.MaxTrailPoints, $"the trail emptied {empties} times");
        Assert.True(restarts >= VfxWorld3D.MaxTrailPoints, $"the trail started again {restarts} times");
    }

    // The ring filled past its 32 points (the oldest overwritten), then every point expiring while
    // the particle is held still, then the particle moving again: the trail fills again from empty.
    [Fact]
    public void AFullTrailRingEmptiesAndFillsAgain()
    {
        var effect = Effect("""
            emitter "a" {
                looping #false; startLifetime 6; startSpeed 4
                emission { rateOverTime 0; burst { time 0; count 1 } }
                velocityOverLifetime { speedModifier curve { key 0 1; key 0.25 1; key 0.2501 0; key 0.75 0; key 0.7501 1; key 1 1 } }
                trails { lifetime 0.1; minimumVertexDistance 0.05 }
            }
            """);
        using var world = new VfxWorld3D(16, 4, 2, 4);
        world.Play(effect, Vector3.Zero);
        var most = 0;
        var emptied = false;
        var refilled = 0;
        for (var frame = 0; frame < 60 * 5; frame++)
        {
            world.Update(1f / 60f);
            Assert.Equal(1, world.TrailCount);
            var points = world.TrailPoints(0);
            Assert.InRange(points, 0, VfxWorld3D.MaxTrailPoints);
            if (!emptied) most = Math.Max(most, points);
            if (points == 0) emptied = true;
            else if (emptied) refilled = Math.Max(refilled, points);
        }
        Assert.Equal(VfxWorld3D.MaxTrailPoints, most);      // the ring wrapped: 1.5 s of points kept to 32
        Assert.True(emptied);
        Assert.True(refilled > 1, $"after emptying the trail held at most {refilled} points");
    }

    [Fact]
    public void HandlesGoStaleAndStopPlaysOut()
    {
        var effect = Effect("""emitter "a" { startLifetime 0.5; emission { rateOverTime 50 } }""");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        var h = world.Play(effect, Vector3.Zero);
        Run(world, 0.3f);
        world.Stop(h);
        var alive = world.ParticleCount;
        Assert.True(alive > 0);
        Assert.True(world.IsPlaying(h));                    // still playing out
        Run(world, 0.6f);
        Assert.False(world.IsPlaying(h));
        Assert.Equal(0, world.ParticleCount);
        var h2 = world.Play(effect, Vector3.Zero);          // the slot is reused, the old handle stays stale
        Assert.True(world.IsPlaying(h2));
        Assert.False(world.IsPlaying(h));
        world.Kill(h2);
        Assert.False(world.IsPlaying(h2));
        Assert.Equal(0, world.ParticleCount);
    }

    [Fact]
    public void PrewarmStartsFull()
    {
        var effect = Effect("""emitter "a" { duration 2; prewarm #true; startLifetime 1; emission { rateOverTime 30 } }""");
        using var world = new VfxWorld3D(4096, 64, 8, 64);
        world.Play(effect, Vector3.Zero);
        Assert.InRange(world.ParticleCount, 25, 35);
    }

    [Fact]
    public void AllSamplesRunWithoutAllocating()
    {
        var effects = new[] { "sparks", "smoke_puff", "ribbon_trail", "ember_aura" }.Select(n => Effect(Sample(n), n)).ToArray();
        using var world = new VfxWorld3D(16384, 1024, 256, 1024);
        // Warm: every effect once through (JIT, first-use paths).
        foreach (var e in effects) world.Play(e, Vector3.Zero);
        Run(world, 3f);
        world.Clear();

        var handles = new VfxHandle3D[64];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 600; frame++)
        {
            if (frame % 10 == 0)
            {
                var e = effects[frame / 10 % effects.Length];
                handles[frame / 10 % handles.Length] = world.Play(e, new Vector3(frame * 0.01f, 0, 0), Quaternion.CreateFromYawPitchRoll(frame, 0, 0));
            }
            if (frame % 37 == 0) world.Stop(handles[frame % handles.Length]);
            world.SetTransform(handles[0], new Vector3(MathF.Sin(frame * 0.1f), 0, 0), Quaternion.Identity);
            world.Update(1f / 60f);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(world.PeakParticles > 100, $"peak {world.PeakParticles}");
        Assert.Equal(0, allocated);
    }

    // Freed slots above a shrunken high-water mark are reused: every live particle must still be
    // stepped, counted and drawn (a slot reused above the mark was once skipped, its trail left
    // pointing at a dead run).
    [Fact]
    public void ReusedSlotsStayVisible()
    {
        var effects = new[] { "sparks", "smoke_puff", "ribbon_trail", "ember_aura" }.Select(n => Effect(Sample(n), n)).ToArray();
        using var world = new VfxWorld3D(4096, 256, 32, 256);
        var states = new VfxParticleState3D[4096];
        for (var round = 0; round < 40; round++)
        {
            world.Play(effects[round % effects.Length], new Vector3(round, 0, 0));
            if (round % 3 == 0) world.Play(effects[(round + 2) % effects.Length], Vector3.Zero);
            for (var frame = 0; frame < 20 + round % 7 * 9; frame++)
            {
                world.Update(1f / 60f);
                Assert.Equal(world.ParticleCount, world.CopyParticles(states));
            }
            if (round % 5 == 4) world.Clear();
        }
    }

    [Fact]
    public void WrittenAssetLoadsBack()
    {
        Graphics3DModule.RegisterAssetTypes();
        var baked = Vfx3DSource.Parse(Own("ember_aura")).Bake();
        using var stream = new MemoryStream();
        baked.Write(stream);
        stream.Position = 0;
        var loaded = (Vfx3D)Asset.LoadFromStream(Vfx3D.Type, stream, "ember_aura", useRegistry: false)!;
        Assert.Equal(baked.Names, loaded.EmitterNames);
        Assert.Equal(baked.Curves, loaded.Curves);
        Assert.Equal(baked.Gradients, loaded.Gradients);
        Assert.Equal(System.Runtime.InteropServices.MemoryMarshal.AsBytes(baked.Emitters.AsSpan()).ToArray(),
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(loaded.Emitters.AsSpan()).ToArray());
    }

    // The vector shapes' words bake to what the renderer reads: the silhouette, its hollow over
    // the particle's life, a flat trail, a colour the play's tint leaves alone. Soft unless said.
    [Fact]
    public void VectorShapesBake()
    {
        using var effect = Effect("""
            version 1
            emitter "ring" {
                startColor "#FF0000"
                trails { flat #true }
                renderer { silhouette octagon; hollow curve { key 0 0; key 1 1 }; tinted #false }
            }
            emitter "chip" { renderer { silhouette chip } }
            emitter "round" { }
            emitter "cross" { renderer { silhouette cross } }
            """);
        ref readonly var ring = ref effect.Emitters[0];
        Assert.Equal(VfxSilhouette3D.Octagon, ring.Silhouette);
        Assert.Equal(1, ring.TrailFlat);
        Assert.Equal(1, ring.OwnColor);
        var hollow = ring.Curves[(int)VfxCurveId3D.Hollow];
        Assert.Equal(0f, VfxMath3D.Evaluate(hollow, effect.Curves, 0f, 0.5f), 4);
        Assert.Equal(1f, VfxMath3D.Evaluate(hollow, effect.Curves, 1f, 0.5f), 4);
        Assert.Equal(VfxSilhouette3D.Chip, effect.Emitters[1].Silhouette);
        Assert.Equal(VfxSilhouette3D.Soft, effect.Emitters[2].Silhouette);
        Assert.Equal(VfxSilhouette3D.Cross, effect.Emitters[3].Silhouette);
        Assert.Equal(0, effect.Emitters[2].TrailFlat);
        Assert.Equal(0, effect.Emitters[2].OwnColor);
        Assert.Equal(0f, VfxMath3D.Evaluate(effect.Emitters[2].Curves[(int)VfxCurveId3D.Hollow], effect.Curves, 0.5f, 0.5f), 4);
    }

    [Fact]
    public void ARoundShapeHasItsSides()
    {
        using var effect = Effect("""
            version 1
            emitter "ring" { renderer { silhouette round; sides 24; hollow 0.8 } }
            emitter "plain" { renderer { silhouette round } }
            """);
        Assert.Equal((VfxSilhouette3D.Round, (byte)24), (effect.Emitters[0].Silhouette, effect.Emitters[0].Sides));
        Assert.Equal(16, effect.Emitters[1].Sides);
        Assert.Equal(0.8f, VfxWorld3D.HollowAt(effect, effect.Emitters[0], 0.5f, 0.5f), 4);
    }

    // The tests' own effects, none of which knows arcMode or sides: as many particles as before there were such, as far
    // out. The numbers are those of the build before (17b6a92).
    [Theory]
    [InlineData("ember_aura", 12, 7.09f)]
    [InlineData("ribbon_trail", 14, 4.99f)]
    [InlineData("sample_bomb_blast", 30, 31.45f)]
    [InlineData("sample_brazier_fire", 16, 8.07f)]
    [InlineData("sample_heal_pulse", 21, 11.65f)]
    [InlineData("sample_impact_sparks", 12, 7.48f)]
    [InlineData("sample_muzzle_flash", 3, 0.83f)]
    [InlineData("smoke_puff", 9, 2.85f)]
    [InlineData("sparks", 7, 6.04f)]
    [InlineData("stunned", 16, 5.76f)]
    public void AnEffectWithoutTheNewWordsIsAsItWas(string name, int count, float reach)
    {
        using var effect = Effect(Own(name), name);
        using var world = new VfxWorld3D(seed: 5);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.2f);
        var particles = Particles(world);
        Assert.Equal((count, reach), (particles.Length, MathF.Round(particles.Sum(p => p.Position.Length()), 2)));
    }

    private static string Spreads(string shape, string burst = "count 9", string more = "") => $$"""
        version 1
        emitter "rays" {
            looping #false; duration 0.1; startLifetime 5; startSpeed 1; {{more}}
            emission { rateOverTime 0; burst { time 0; {{burst}} } }
            shape { arcMode burstSpread; {{shape}} }
        }
        """;

    private static VfxParticleState3D[] Burst(string text, uint seed)
    {
        using var effect = Effect(text);
        using var world = new VfxWorld3D(maxInstances: 4, maxParticles: 256, seed: seed);
        world.Play(effect, Vector3.Zero);
        world.Update(1f / 60f);
        return Particles(world);
    }

    // The way each goes round +Y, degrees 0 to 360, in order.
    private static float[] Angles(VfxParticleState3D[] particles) =>
        [.. particles.Select(p => MathF.Atan2(p.Velocity.Z, p.Velocity.X) * (180f / MathF.PI)).Select(a => a < -0.01f ? a + 360f : MathF.Max(a, 0f)).Order()];

    // Unity's burst spread: a burst goes off at even angles, whatever the seed; on a part of the circle each in the
    // middle of its equal share, so that parts beside each other make one whole.
    [Theory]
    [InlineData("shapeType circle", 0f, 40f)]
    [InlineData("shapeType cone; angle 73; radiusThickness 0.38", 0f, 40f)]
    [InlineData("shapeType coneVolume; angle 45; radiusThickness 0", 0f, 40f)]
    [InlineData("shapeType circle; arcStart 15", 15f, 40f)]
    [InlineData("shapeType circle; arc 180", 10f, 20f)]
    [InlineData("shapeType circle; arc 180; arcStart 90", 100f, 20f)]
    public void ABurstIsSpreadEvenlyRoundTheArc(string shape, float first, float step)
    {
        for (var seed = 1u; seed < 6; seed++)
        {
            var angles = Angles(Burst(Spreads(shape), seed));
            Assert.Equal(9, angles.Length);
            for (var i = 0; i < 9; i++) Assert.Equal(first + step * i, angles[i], 0.05f);
        }
    }

    [Fact]
    public void ABurstIsSpreadRoundADonutAndAlongAnEdge()
    {
        var ring = Burst(Spreads("shapeType donut; radius 2; donutRadius 0", "count 8", "startSpeed 0").Replace("startSpeed 1; ", ""), 3);
        Assert.Equal([0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f],
            ring.Select(p => MathF.Atan2(p.Position.Z, p.Position.X) * (180f / MathF.PI)).Select(a => MathF.Round(a < -0.01f ? a + 360f : MathF.Abs(a))).Order());
        var line = Burst(Spreads("shapeType edge; radius 2", "count 4"), 3);
        Assert.Equal([-1.5f, -0.5f, 0.5f, 1.5f], line.Select(p => MathF.Round(p.Position.X, 3)).Order());
    }

    // Over a sphere no two are nearer to each other than half of what is even, and none has a wide empty place.
    [Theory]
    [InlineData("sphere", 2f)]
    [InlineData("hemisphere", 1f)]
    public void ABurstIsSpreadOverASphere(string shape, float part)
    {
        foreach (var count in (ReadOnlySpan<int>)[4, 9, 30])
        {
            var ways = Burst(Spreads($"shapeType {shape}", $"count {count}"), 7).Select(p => Vector3.Normalize(p.Velocity)).ToArray();
            var even = MathF.Sqrt(part * MathF.Tau / count);
            for (var i = 0; i < count; i++)
                Assert.True(ways.Where((_, k) => k != i).Min(w => Vector3.Distance(w, ways[i])) > 0.5f * even, $"{shape} {count}: {i}");
            if (part < 2f) Assert.All(ways, w => Assert.True(w.Y >= 0f));
            else Assert.True(ways.Aggregate(Vector3.Zero, (a, b) => a + b).Length() / count < 0.25f);
        }
    }

    // Jitter leaves each in its own share, so none can clump; without a fixed start every burst is turned another way.
    [Fact]
    public void JitterStaysInItsShareAndTheStartIsPickedABurst()
    {
        var moved = 0f;
        for (var seed = 1u; seed < 20; seed++)
        {
            var angles = Angles(Burst(Spreads("shapeType circle; arc 180; arcJitter 0.5"), seed));
            for (var i = 0; i < 9; i++)
            {
                Assert.InRange(angles[i], 10f + 20f * i - 5.05f, 10f + 20f * i + 5.05f);
                moved = MathF.Max(moved, MathF.Abs(angles[i] - 10f - 20f * i));
            }
        }
        Assert.True(moved > 4f);

        // Two bursts of one play begin at two places, each even in itself.
        var both = Burst(Spreads("shapeType circle; arcStart 0 .. 360", "count 4; cycles 2; interval 0.01"), 11);
        Assert.Equal(8, both.Length);
        var starts = both.GroupBy(p => MathF.Round(p.Age, 4)).Select(g => Angles([.. g])).ToArray();
        Assert.Equal(2, starts.Length);
        foreach (var four in starts)
            for (var i = 1; i < 4; i++) Assert.Equal(90f, four[i] - four[i - 1], 0.05f);
        Assert.True(MathF.Abs(starts[0][0] - starts[1][0]) > 1f);
    }

    // What no more fit are not born, and the others close up; what a rate gives has no burst to be even in.
    [Fact]
    public void SpreadCountsOnlyWhatIsBorn()
    {
        var angles = Angles(Burst(Spreads("shapeType circle", "count 9", "maxParticles 4"), 2));
        Assert.Equal(4, angles.Length);
        for (var i = 0; i < 4; i++) Assert.Equal(90f * i, angles[i], 0.05f);
        const string Rate = "version 1\nemitter \"a\" { startSpeed 1; emission { rateOverTime 600 } shape { shapeType circle; MODE } }";
        Assert.Equal(Burst(Rate.Replace("MODE", "arcMode random"), 4), Burst(Rate.Replace("MODE", "arcMode burstSpread; arcStart 90"), 4));
    }

    // Held bursts (Burst) are spread as played ones, and spreading allocates nothing.
    [Fact]
    public void AHeldBurstIsSpreadAndAllocatesNothing()
    {
        using var effect = Effect(Spreads("shapeType circle; arcJitter 0.3; arcStart 0 .. 360", "count 6", "simulationSpace world"));
        using var world = new VfxWorld3D(maxInstances: 4, maxParticles: 4096, seed: 3);
        var held = world.Hold(effect);
        world.Burst(held, Matrix4x4.Identity, Vector4.One);
        var angles = Angles(Particles(world));
        Assert.Equal(6, angles.Length);
        for (var i = 1; i < 6; i++) Assert.InRange(angles[i] - angles[i - 1], 60f - 18.1f, 60f + 18.1f);
        world.Update(1f / 60f);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100; i++) { world.Burst(held, Matrix4x4.Identity, Vector4.One); world.Update(1f / 60f); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static string Shape(string renderer, string size = "curve { key 0 1; key 1 1 }") => $$"""
        version 1
        emitter "shape" {
            looping #false; duration 0.1; startLifetime 1; startSpeed 0; startSize 2
            emission { rateOverTime 0; burst { time 0; count 1 } }
            sizeOverLifetime { size {{size}} }
            renderer { {{renderer}} }
        }
        """;

    // What the one playing effect covers after so long, m², and how old its particle is.
    private static (float Area, float Age) AreaAfter(string text, float seconds)
    {
        using var effect = Effect(text);
        using var world = new VfxWorld3D(maxInstances: 4, maxParticles: 16, seed: 1);
        world.Play(effect, Vector3.Zero);
        Run(world, seconds);
        var states = new VfxInstanceState3D[4];
        Assert.Equal(1, world.CopyInstances(states));
        Assert.Equal(1, states[0].Drawn);
        return (states[0].Area, Particles(world)[0].Age);
    }

    // An effect's area is what is drawn of it: a ring's without its hole, and whole for what the
    // renderer never opens (a cross, the soft spot), whatever its hollow says.
    [Theory]
    [InlineData("silhouette octagon", 4f)]
    [InlineData("silhouette octagon; hollow 0.8", 4f * 0.36f)]
    [InlineData("silhouette diamond; hollow 0.5", 4f * 0.75f)]
    [InlineData("silhouette octagon; hollow 1", 0f)]
    [InlineData("silhouette round; sides 32; hollow 0.8", 4f * 0.36f)]
    [InlineData("silhouette cross; hollow 0.8", 4f)]
    [InlineData("hollow 0.8", 4f)]
    public void AreaIsWithoutTheHoleOfARing(string renderer, float area) =>
        Assert.Equal(area, AreaAfter(Shape(renderer), 0.5f).Area, 3);

    // One that runs out and thins covers less at its end than in between, where a plate covers its most;
    // its hole is the one of the particle's age.
    [Fact]
    public void AreaOfAGrowingRingFollowsItsAge()
    {
        const string Grows = "curve { key 0 0.2; key 1 1 }";
        const string Ring = "silhouette octagon; hollow curve { key 0 0; key 1 1 }";
        foreach (var t in (ReadOnlySpan<float>)[0.25f, 0.5f, 0.95f])
        {
            using var effect = Effect(Shape(Ring, Grows));
            var (plate, age) = AreaAfter(Shape("silhouette octagon", Grows), t);
            var hollow = VfxMath3D.Evaluate(effect.Emitters[0].Curves[(int)VfxCurveId3D.Hollow], effect.Curves, age, 0.5f);
            Assert.Equal(plate * (1f - hollow * hollow), AreaAfter(Shape(Ring, Grows), t).Area, 4);
        }
        Assert.True(AreaAfter(Shape(Ring, Grows), 0.95f).Area < 0.5f * AreaAfter(Shape(Ring, Grows), 0.5f).Area);
        Assert.True(AreaAfter(Shape("silhouette octagon", Grows), 0.95f).Area > AreaAfter(Shape("silhouette octagon", Grows), 0.5f).Area);
    }

    // What an effect's file says of its end: a ring that opens is as wide as ever and yet nearly gone.
    [Fact]
    public void WhatIsLeftOfARingIsWithoutItsHole()
    {
        static (float Dies, float Opens, float Left) Of(string text)
        {
            using var effect = Effect(text);
            ref readonly var e = ref effect.Emitters[0];
            return (NoZ.Diagnostics.VfxFacts.SizesOf(effect, e).Dies, NoZ.Diagnostics.VfxFacts.Opens(effect, e), NoZ.Diagnostics.VfxFacts.Left(effect, e));
        }
        Assert.Equal((1f, 0f, 1f), Of(Shape("silhouette octagon")));
        var ring = Of(Shape("silhouette octagon; hollow curve { key 0 0; key 1 0.95 }"));
        Assert.Equal(1f, ring.Dies, 3);
        Assert.Equal(MathF.Sqrt(1f - 0.95f * 0.95f), ring.Left, 3);
        Assert.Equal(1f, Of(Shape("silhouette octagon; hollow 0.8")).Left, 3);        // thin all along: it goes at a stroke
        Assert.Equal((1f, 0f, 1f), Of(Shape("silhouette cross; hollow curve { key 0 0; key 1 1 }")));
    }

    // The view an effect is drawn for: perspective as before; orthographic (the editor's numpad
    // views) known as such, its screen one height at every depth and "toward the camera" back
    // along its rays, off centre too.
    [Fact]
    public void ViewKnowsOrthographic()
    {
        var eye = new Vector3(0f, 0f, 5f);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var perspective = global::NoZ.Graphics3D.ReverseZ(Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 1f, 0.1f, 100f));
        var p = VfxView3D.From(view, perspective);
        Assert.False(p.Orthographic);
        Assert.Equal(MathF.Tan(MathF.PI / 6f), p.TanHalfFovY, 4);
        Assert.Equal(2f * 5f * MathF.Tan(MathF.PI / 6f), p.ScreenHeight(5f), 4);
        var offCentre = new Vector3(2f, 0f, 0f);
        Assert.Equal(eye - offCentre, p.ToCamera(offCentre));

        var orthographic = global::NoZ.Graphics3D.ReverseZ(Matrix4x4.CreateOrthographic(3f, 3f, -20f, 30f));
        var o = VfxView3D.From(view, orthographic);
        Assert.True(o.Orthographic);
        Assert.Equal(3f, o.OrthographicHeight, 4);
        Assert.Equal(3f, o.ScreenHeight(1f), 4);
        Assert.Equal(3f, o.ScreenHeight(40f), 4);
        Assert.Equal(Vector3.UnitZ, o.ToCamera(offCentre));
        Assert.Equal(eye, o.Position);
    }
}
