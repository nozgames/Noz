//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Collision (planes and world), soft particles' and collision's words, and the trail pool's
//  overflow: the response math, particles bouncing in a world, kill speeds, lifetime loss, the
//  ray budget, and that colliding allocates nothing.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public unsafe class Vfx3DCollisionTests
{
    private static Vfx3D Effect(string text) => Vfx3DRuntimeTests.Effect(text);

    private static void Run(VfxWorld3D world, float seconds, float dt = 1f / 60f)
    {
        for (var t = 0f; t < seconds - 1e-5f; t += dt) world.Update(MathF.Min(dt, seconds - t));
    }

    private static VfxParticleState3D[] Particles(VfxWorld3D world)
    {
        var buffer = new VfxParticleState3D[world.ParticleCount];
        return buffer[..world.CopyParticles(buffer)];
    }

    private static byte[] Bytes(VfxEmitter3D e) => MemoryMarshal.AsBytes(new[] { e }.AsSpan()).ToArray();

    // A world of one floor at y 0 (a sphere of the radius stops its radius above it).
    private static int s_rays;
    private static bool Floor(in Vector3 start, in Vector3 end, float radius, out VfxCollisionHit3D hit)
    {
        s_rays++;
        hit = new VfxCollisionHit3D { Fraction = 1f };
        var d0 = start.Y - radius;
        var d1 = end.Y - radius;
        if (d0 < 0f || d1 >= 0f) return false;
        hit = new VfxCollisionHit3D { Fraction = d0 / (d0 - d1), Normal = Vector3.UnitY };
        return true;
    }

    // ---- the response ----

    [Fact]
    public void BounceTurnsTheIntoPartAroundAndDampenTakesTheWhole()
    {
        var v = VfxWorld3D.Bounce(new Vector3(3f, -4f, 0f), Vector3.UnitY, 1f, 0f);
        Assert.Equal(new Vector3(3f, 4f, 0f), v);                               // a mirror
        v = VfxWorld3D.Bounce(new Vector3(3f, -4f, 0f), Vector3.UnitY, 0f, 0f);
        Assert.Equal(new Vector3(3f, 0f, 0f), v);                               // slides along
        v = VfxWorld3D.Bounce(new Vector3(3f, -4f, 0f), Vector3.UnitY, 0.5f, 0.5f);
        Assert.Equal(new Vector3(1.5f, 1f, 0f), v);                             // half up, all halved
        v = VfxWorld3D.Bounce(new Vector3(3f, 4f, 0f), Vector3.UnitY, 1f, 0.25f);
        Assert.Equal(new Vector3(2.25f, 3f, 0f), v);                            // leaving: only dampen
    }

    [Fact]
    public void PlaneContactPutsTheParticleBackOnThePlane()
    {
        var to = new Vector3(1f, -0.2f, 0f);
        Assert.True(VfxWorld3D.PlaneContact(Vector3.UnitY, 0.1f, new Vector3(1f, 0.5f, 0f), ref to));
        Assert.Equal(0.1f, to.Y, 5);
        Assert.Equal(1f, to.X);
        to = new Vector3(0f, 0.3f, 0f);
        Assert.False(VfxWorld3D.PlaneContact(Vector3.UnitY, 0.1f, new Vector3(0f, 0.5f, 0f), ref to));   // in front
        to = new Vector3(0f, -2.1f, 0f);
        Assert.False(VfxWorld3D.PlaneContact(Vector3.UnitY, 0f, new Vector3(0f, -2f, 0f), ref to));      // born behind it: passes
        to = new Vector3(0f, -0.06f, 0f);
        Assert.True(VfxWorld3D.PlaneContact(Vector3.UnitY, 0.1f, new Vector3(0f, -0.05f, 0f), ref to, slack: 0.2f));   // born on it: out
    }

    // ---- planes ----

    [Fact]
    public void PlanesBounceParticlesAndTheyComeToRest()
    {
        var effect = Effect("""
            emitter "a" {
                startLifetime 3; startSpeed 0; gravityModifier 1; startSize 0.2
                emission { rateOverTime 0; burst { time 0; count 1 } }
                shape { enabled #false }
                collision { bounce 0.5; plane { position 0 -1 0 } }
            }
            """);
        using var world = new VfxWorld3D(64, 8, 2, 0);
        world.Play(effect, new Vector3(0f, 2f, 0f));           // the plane 1 m below: y 1
        var lowest = float.MaxValue;
        var rose = false;
        var last = 0f;
        for (var i = 0; i < 120; i++)
        {
            world.Update(1f / 60f);
            var p = Particles(world)[0];
            lowest = MathF.Min(lowest, p.Position.Y);
            if (p.Velocity.Y > 0.5f) rose = true;
            last = p.Position.Y;
        }
        Assert.True(world.Collisions > 0);
        Assert.True(rose, "it bounced up");
        Assert.True(lowest >= 1.1f - 1e-3f, $"stops its radius above the plane: {lowest}");
        Assert.InRange(last, 1.1f - 1e-3f, 1.6f);
    }

    [Fact]
    public void APlaneTurnsWithTheEffect()
    {
        // A wall 1 m out along the effect's +X, facing back (+Y turned 90 about Z: -X); the
        // effect played turned 180 about Y puts it 1 m out along the world's -X.
        var text = """
            emitter "a" {
                startLifetime 2; startSpeed 0; startSize 0.1
                emission { rateOverTime 0; burst { time 0; count 1 } }
                shape { enabled #false }
                velocityOverLifetime { linearX 4 }
                collision { bounce 0; plane { position 1 0 0; rotation 0 0 90 } }
            }
            """;
        var baked = Vfx3DSource.Parse(text).Bake().Emitters[0];
        Assert.Equal(1, baked.PlaneCount);
        Assert.Equal(-1f, baked.Planes[0].Normal.X, 4);
        foreach (var turned in new[] { false, true })
        {
            using var world = new VfxWorld3D(64, 8, 2, 0);
            world.Play(Effect(text), Vector3.Zero, turned ? Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI) : Quaternion.Identity);
            Run(world, 1f);
            var x = Particles(world)[0].Position.X;
            Assert.Equal(turned ? -0.95f : 0.95f, x, 2);                    // stopped its radius short
        }
    }

    // ---- world ----

    [Fact]
    public void WorldCollisionBouncesOffTheHostsFloor()
    {
        foreach (var quality in new[] { "high", "medium", "low" })
        {
            var effect = Effect($$"""
                emitter "a" {
                    simulationSpace world
                    startLifetime 4; startSpeed 0; gravityModifier 1; startSize 0.2
                    emission { rateOverTime 0; burst { time 0; count 8 } }
                    shape { shapeType sphere; radius 0.5 }
                    collision { type world; bounce 0.6; collisionQuality {{quality}} }
                }
                """);
            using var world = new VfxWorld3D(64, 8, 2, 0);
            world.CollisionRaycast = &Floor;
            world.Play(effect, new Vector3(0f, 3f, 0f));
            var lowest = float.MaxValue;
            for (var i = 0; i < 180; i++)
            {
                world.Update(1f / 60f);
                foreach (var p in Particles(world)) lowest = MathF.Min(lowest, p.Position.Y);
            }
            Assert.True(world.Collisions >= 8, $"{quality}: {world.Collisions}");
            Assert.True(lowest > 0.09f, $"{quality}: fell through to {lowest}");
            Assert.All(Particles(world), p => Assert.InRange(p.Position.Y, 0.09f, 0.6f));
        }
    }

    // Steps 0.25 m high and 0.5 m deep climbing +x, ending in a drop at z = 1.
    private static bool Steps(in Vector3 start, in Vector3 end, float radius, out VfxCollisionHit3D hit)
    {
        hit = new VfxCollisionHit3D { Fraction = 1f };
        var top = MathF.Floor(start.X / 0.5f) * 0.25f;
        if (start.Z > 1f || start.Y < top || end.Y > top) return false;
        hit = new VfxCollisionHit3D { Fraction = (start.Y - top) / (start.Y - end.Y), Normal = Vector3.UnitY };
        return true;
    }

    [Theory]
    [InlineData("world")]
    [InlineData("local")]
    public unsafe void GroundPutsEachParticleOnTheStepUnderIt(string space)
    {
        var effect = Effect($$"""
            emitter "a" {
                simulationSpace {{space}}
                position 0 0.1 0
                maxParticles 400
                startLifetime 4; startSpeed 0
                emission { rateOverTime 0; burst { time 0; count 400 } }
                shape { shapeType circle; radius 1; ground 1.2 0.5 }
            }
            """);
        using var world = new VfxWorld3D(512, 8, 2, 0);
        world.CollisionRaycast = &Steps;
        // Scaled 3 m wide across the floor, twice as high, turned: the reach stays in meters.
        world.Play(effect, Matrix4x4.CreateScale(3f, 2f, 3f) * Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(0f, 0.01f, 0f), Vector4.One);
        world.Update(1f / 60f);
        var tops = new HashSet<float>();
        foreach (var p in Particles(world))
        {
            var top = MathF.Floor(p.Position.X / 0.5f) * 0.25f;
            Assert.True(MathF.Abs(p.Position.Y - (top + 0.2f)) < 0.02f, $"at {p.Position} over a step at {top}");
            Assert.True(p.Position.Z <= 1.001f, $"born past the edge at {p.Position}");
            Assert.InRange(top, -0.49f, 1.21f);
            tops.Add(top);
        }
        Assert.Equal(6, tops.Count);        // -0.25 to 1: the steps within reach
    }

    // A holder's scale: only the spread (Unity's Shape), or the particles too (Hierarchy).
    [Theory]
    [InlineData("shape", "local", 1f)]
    [InlineData("shape", "world", 1f)]
    [InlineData("hierarchy", "local", 0.5f)]
    [InlineData("hierarchy", "world", 0.5f)]
    public void ScalingModeSizesTheParticles(string mode, string space, float size)
    {
        var effect = Effect($$"""
            emitter "a" {
                simulationSpace {{space}}
                scalingMode {{mode}}
                startLifetime 4; startSpeed 0; startSize 1
                emission { rateOverTime 0; burst { time 0; count 3 } }
                shape { shapeType circle; radius 1 }
            }
            """);
        using var world = new VfxWorld3D(64, 8, 2, 0);
        world.Play(effect, Matrix4x4.CreateScale(0.5f) * Matrix4x4.CreateRotationY(0.7f), Vector4.One);
        world.Update(1f / 60f);
        Assert.All(Particles(world), p => Assert.Equal(size, p.Size, 3));
    }

    [Fact]
    public void QualityIsHowOftenItLooks()
    {
        long Rays(string quality)
        {
            var effect = Effect($$"""
                emitter "a" {
                    simulationSpace world
                    startLifetime 2; startSpeed 2; gravityModifier 1
                    emission { rateOverTime 0; burst { time 0; count 20 } }
                    collision { type world; collisionQuality {{quality}} }
                }
                """);
            using var world = new VfxWorld3D(64, 8, 2, 0);
            world.CollisionRaycast = &Floor;
            world.Play(effect, new Vector3(0f, 0.5f, 0f));
            s_rays = 0;
            Run(world, 1f);
            return s_rays;
        }
        var high = Rays("high");
        var medium = Rays("medium");
        var low = Rays("low");
        Assert.True(high > medium && medium > low, $"high {high}, medium {medium}, low {low}");
        Assert.InRange(high, 20 * 55, 20 * 61);                 // every step
        Assert.InRange(low, 20 * 8, 20 * 12);                   // every 0.1 s
    }

    [Fact]
    public void TheRayBudgetDefersLooks()
    {
        var effect = Effect("""
            emitter "a" {
                simulationSpace world
                startLifetime 2; startSpeed 0; gravityModifier 1
                emission { rateOverTime 0; burst { time 0; count 50 } }
                collision { type world }
            }
            """);
        using var world = new VfxWorld3D(64, 8, 2, 0) { CollisionRayBudget = 10 };
        world.CollisionRaycast = &Floor;
        world.Play(effect, new Vector3(0f, 2f, 0f));
        world.Update(1f / 60f);     // the burst is born at age 0 (its first frame): nothing has moved yet
        world.Update(1f / 60f);
        Assert.Equal(10, world.LastCollisionRays);
        Assert.Equal(40, world.LastCollisionDeferred);
    }

    [Fact]
    public void NoRaycastNoCollision()
    {
        var effect = Effect("""emitter "a" { simulationSpace world; startSpeed 0; gravityModifier 1; emission { rateOverTime 0; burst { time 0; count 1 } } collision { type world } }""");
        using var world = new VfxWorld3D(64, 8, 2, 0);
        world.Play(effect, new Vector3(0f, 0.5f, 0f));
        Run(world, 1f);
        Assert.True(Particles(world)[0].Position.Y < -1f);
        Assert.Equal(0, world.Collisions);
    }

    [Fact]
    public void KillSpeedsAndLifetimeLossEndParticles()
    {
        string Text(string extra) => $$"""
            emitter "a" {
                simulationSpace world
                startLifetime 5; startSpeed 0; gravityModifier 1
                emission { rateOverTime 0; burst { time 0; count 10 } }
                collision { type world; {{extra}} }
                subEmitters { death "b" }
            }
            emitter "b" { startLifetime 5; emission { rateOverTime 0; burst { time 0; count 1 } } }
            """;
        foreach (var extra in new[] { "minKillSpeed 100", "maxKillSpeed 0.5", "lifetimeLoss 1" })
        {
            using var world = new VfxWorld3D(64, 32, 2, 0);
            world.CollisionRaycast = &Floor;
            world.Play(Effect(Text(extra)), new Vector3(0f, 1f, 0f));
            Run(world, 1f);
            var particles = Particles(world);
            Assert.DoesNotContain(particles, p => p.Emitter == 0);              // died at the floor
            Assert.Equal(10, particles.Count(p => p.Emitter == 1));             // a death: sub-emitters play
        }
        using (var world = new VfxWorld3D(64, 32, 2, 0))
        {
            world.CollisionRaycast = &Floor;
            world.Play(Effect(Text("lifetimeLoss 0.25")), new Vector3(0f, 1f, 0f));
            Run(world, 0.6f);
            Assert.All(Particles(world).Where(p => p.Emitter == 0), p => Assert.True(p.Age > 0.25f * p.Lifetime));
        }
    }

    [Fact]
    public void CollidingAllocatesNothing()
    {
        var effect = Effect(Vfx3DRuntimeTests.Sample("sample_impact_sparks"));
        using var world = new VfxWorld3D(8192, 512, 128, 256);
        world.CollisionRaycast = &Floor;
        world.Play(effect, new Vector3(0f, 0.3f, 0f));
        Run(world, 2f);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 300; frame++)
        {
            if (frame % 5 == 0) world.Play(effect, new Vector3(frame * 0.01f, 0.2f, 0f));
            world.Update(1f / 60f);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(world.Collisions > 50, $"{world.Collisions}");
    }

    // ---- the words ----

    [Fact]
    public void CollisionAndSoftParticlesBake()
    {
        var e = Vfx3DSource.Parse("""
            emitter "a" {
                collision {
                    type world; dampen 0.2; bounce 0.4 .. 0.6; lifetimeLoss 0.1
                    minKillSpeed 0.5; maxKillSpeed 20; radiusScale 0.5; collisionQuality low
                }
                renderer { softParticles 0.1 0.6 }
            }
            """).Bake().Emitters[0];
        Assert.True(e.Has(VfxModules3D.Collision));
        Assert.Equal(VfxCollisionType3D.World, e.CollisionType);
        Assert.Equal(VfxCollisionQuality3D.Low, e.CollisionQuality);
        Assert.Equal(0.2f, e.Curves[(int)VfxCurveId3D.CollisionDampen].A);
        Assert.Equal(0.4f, e.Curves[(int)VfxCurveId3D.CollisionBounce].A);
        Assert.Equal(0.6f, e.Curves[(int)VfxCurveId3D.CollisionBounce].B);
        Assert.Equal(0.1f, e.Curves[(int)VfxCurveId3D.CollisionLifetimeLoss].A);
        Assert.Equal(0.5f, e.MinKillSpeed);
        Assert.Equal(20f, e.MaxKillSpeed);
        Assert.Equal(0.5f, e.CollisionRadiusScale);
        Assert.Equal(new Vector2(0.1f, 0.6f), e.SoftParticles);

        var d = Vfx3DSource.Parse("emitter \"a\" { collision { } }").Bake().Emitters[0];
        Assert.Equal(VfxCollisionType3D.Planes, d.CollisionType);
        Assert.Equal(VfxCollisionQuality3D.High, d.CollisionQuality);
        Assert.Equal(1f, d.Curves[(int)VfxCurveId3D.CollisionBounce].A);
        Assert.Equal(0f, d.Curves[(int)VfxCurveId3D.CollisionDampen].A);
        Assert.Equal(10000f, d.MaxKillSpeed);
        Assert.Equal(1f, d.CollisionRadiusScale);
        Assert.Equal(0, d.PlaneCount);
        Assert.Equal(Vector2.Zero, d.SoftParticles);
    }

    [Fact]
    public void PlanesParseWriteAndRoundTrip()
    {
        var text = """
            emitter "a" {
                collision {
                    bounce 0.5
                    plane { }
                    plane { position 0 0 -1; rotation 90 0 0 }
                }
                renderer { softParticles 0 0.4 }
            }
            """;
        var source = Vfx3DSource.Parse(text);
        var written = source.ToText();
        Assert.Contains("        plane { }\n", written.Replace("\r\n", "\n"));
        Assert.Contains("        plane { position 0 0 -1; rotation 90 0 0 }\n", written.Replace("\r\n", "\n"));
        Assert.Contains("softParticles 0 0.4", written);
        var again = Vfx3DSource.Parse(written);
        Assert.Equal(written, again.ToText());
        var a = source.Bake().Emitters[0];
        var b = again.Bake().Emitters[0];
        Assert.Equal(Bytes(a), Bytes(b));
        Assert.Equal(2, a.PlaneCount);
        Assert.Equal(Vector3.UnitY, a.Planes[0].Normal);
        Assert.Equal(new Vector3(0f, 0f, -1f), a.Planes[1].Point);
        Assert.Equal(1f, a.Planes[1].Normal.Z, 4);                      // +Y turned 90 about X: +Z
    }

    [Fact]
    public void PlaneErrors()
    {
        var errors = new List<Vfx3DDiagnostic>();
        Vfx3DSource.Parse("emitter \"a\" { collision { plane { position 1 2 } } }", errors);
        Assert.Contains("takes 3 numbers", Assert.Single(errors).Message);
        errors.Clear();
        Vfx3DSource.Parse("emitter \"a\" { collision { plane { normal 0 1 0 } } }", errors);
        Assert.Contains("unknown plane setting", Assert.Single(errors).Message);
        errors.Clear();
        Vfx3DSource.Parse("emitter \"a\" { collision { " + string.Concat(Enumerable.Repeat("plane { } ", 7)) + "} }", errors);
        Assert.Contains($"at most {Vfx3D.MaxPlanes} planes", Assert.Single(errors).Message);
        errors.Clear();
        Vfx3DSource.Parse("emitter \"a\" { shape { plane { } } }", errors);
        Assert.Single(errors);                                          // only Collision has planes
    }

    [Fact]
    public void PlanesAreAddedSetAndRemovedAsLines()
    {
        var text = "emitter \"a\" {\n    startSpeed 2\n}\n";
        var added = Vfx3DFields.AddModule(text, "a", Vfx3DVocabulary.Collision);
        Assert.Contains("    collision {\n        plane { }\n    }", added.Replace("\r\n", "\n"));
        var two = Vfx3DTextEdit.AddPlane(added, "a");
        Assert.Equal(2, Vfx3DSource.Parse(two).Emitters[0].Planes.Count);
        var set = Vfx3DTextEdit.SetPlaneField(two, "a", 1, "rotation", "90 0 0");
        Assert.Contains("plane { rotation 90 0 0 }", set);
        set = Vfx3DTextEdit.SetPlaneField(set, "a", 1, "position", "0 0 -1");
        Assert.Contains("plane { position 0 0 -1; rotation 90 0 0 }", set);
        Assert.Equal(two, Vfx3DTextEdit.SetPlaneField(Vfx3DTextEdit.SetPlaneField(set, "a", 1, "position", null), "a", 1, "rotation", null));
        Assert.Equal(added, Vfx3DTextEdit.RemovePlane(two, "a", 1));
        var bounce = Vfx3DTextEdit.SetSetting(added, "a", Vfx3DVocabulary.Collision, "bounce", Vfx3DValue.Constant(0.5f));
        var lines = bounce.Replace("\r\n", "\n");
        Assert.True(lines.IndexOf("bounce 0.5", StringComparison.Ordinal) < lines.IndexOf("plane { }", StringComparison.Ordinal), "settings before the plane lines");
    }

    // ---- the trail pool ----

    [Fact]
    public void AFullTrailPoolRecyclesFadingTrailsFirst()
    {
        // 8 trails whose particles die at once, their trails fading for a second; then 8 more.
        var effect = Effect("""
            emitter "a" {
                duration 1; looping #false; startLifetime 0.4
                emission { rateOverTime 0; burst { time 0; count 8 }; burst { time 0.45; count 8 } }
                trails { lifetime 1; dieWithParticles #false }
            }
            """);
        using var world = new VfxWorld3D(64, 8, 2, 8);
        world.Play(effect, Vector3.Zero);
        Run(world, 0.5f);
        Assert.Equal(8, world.RecycledTrails);
        Assert.Equal(0, world.DroppedTrails);
        Assert.Equal(8, world.TrailCount);
    }

    // A trail tapers to its last point however old that is: one still growing, thrown a moment ago, was cut off blunt at the
    // hand it came from (the user, 2026-12-23: "the trail is ugly it should taper"). Its points stay where they were dropped.
    [Fact]
    public void AYoungTrailTapersToItsEnd()
    {
        var effect = Effect("""
            emitter "a" {
                duration 6; looping #true; startLifetime 6; startSpeed 0; startSize 0.1; maxParticles 1
                emission { rateOverTime 0; burst { time 0; count 1 } }
                shape { enabled #false }
                trails { lifetime 0.5; minimumVertexDistance 0.1; worldSpace #true; flat #true; widthOverTrail curve { key 0 1; key 1 0 } }
                renderer { renderMode none }
            }
            """);
        using var world = new VfxWorld3D(64, 8, 2, 8);
        var handle = world.Play(effect, Vector3.Zero);
        var strip = new Vector4[64];
        for (var i = 0; i <= 6; i++)
        {
            world.SetTransform(handle, new Vector3(i * 0.2f, 0f, 0f), Quaternion.Identity);
            world.Update(1f / 60f);
        }
        var n = world.TrailStrip(handle, strip);
        Assert.True(n >= 6, $"{n} points");
        Assert.Equal(1.2f, strip[0].X, 3);
        Assert.Equal(0.1f, strip[0].W, 3);
        Assert.Equal(0f, strip[n - 1].X, 3);
        Assert.Equal(0f, strip[n - 1].W, 3);
        for (var i = 1; i < n; i++) Assert.True(strip[i].W <= strip[i - 1].W, $"point {i} is wider than the one before");
    }

    // ---- the editor: Collision's Type ----

    private static Vfx3DValue Type(string word) => new() { Kind = Vfx3DValueKind.Word, Text = word, Index = word == "world" ? 1 : 0 };

    [Fact]
    public void TypeWorldDropsTheGroundPlaneAndPlanesBringsItBack()
    {
        // A CRLF file with a comment: every step is undone byte for byte.
        var original = "// a test\r\nemitter \"a\" {\r\n    startSpeed 2   // fast\r\n}\r\n";
        var temp = Path.Combine(Path.GetTempPath(), $"vfx3d_{Guid.NewGuid():N}.vfx3d");
        File.WriteAllText(temp, original);
        try
        {
            var doc = new Vfx3DDocument { Path = temp };
            doc.Load();
            Assert.True(doc.Edit(Vfx3DFields.AddModule(doc.Text, "a", Vfx3DVocabulary.Collision)));
            Assert.Single(doc.Parsed.Emitters[0].Planes);
            var added = doc.Text;

            // World: the ground the module was given goes (Unity keeps the list, but this one says nothing).
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", Type("world"))));
            Assert.Empty(doc.Parsed.Emitters[0].Planes);
            Assert.DoesNotContain("plane", doc.Text);
            Assert.Contains("type world", doc.Text);
            Assert.Empty(doc.Errors);

            // Back to Planes with none: the ground again. The reset arrow (the unsaid planes) does the same.
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", Type("planes"))));
            Assert.Single(doc.Parsed.Emitters[0].Planes);
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", Type("world"))));
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", null)));
            Assert.Equal(added, doc.Text);
            Assert.Contains("\r\n        plane { }\r\n", doc.Text);

            // A plane that says something stays under World, and Planes adds none beside it.
            Assert.True(doc.Edit(Vfx3DTextEdit.AddPlane(doc.Text, "a", "plane { position 0 -1 0 }")));
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", Type("world"))));
            Assert.Equal(new Vector3(0f, -1f, 0f), Assert.Single(doc.Parsed.Emitters[0].Planes).Position);
            Assert.True(doc.Edit(Vfx3DFields.SetSetting(doc.Text, "a", Vfx3DVocabulary.Collision, "type", Type("planes"))));
            Assert.Single(doc.Parsed.Emitters[0].Planes);

            for (var i = 0; i < 8; i++) Assert.True(Undo.DoUndo());
            Assert.Equal(original, doc.Text);
            doc.Save();
            Assert.Equal(System.Text.Encoding.UTF8.GetBytes(original), File.ReadAllBytes(temp));
        }
        finally
        {
            Undo.Clear();
            File.Delete(temp);
        }
    }
}
