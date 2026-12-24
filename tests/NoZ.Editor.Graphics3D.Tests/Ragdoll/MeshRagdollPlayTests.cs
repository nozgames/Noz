//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ragdoll mode's impact test (MeshRagdollPlay): the solver rig built from the document's ragdoll
//  in memory is the one the exported asset gives once that ragdoll is saved; armed, figure
//  stands in its pose until the first shot, shots within the window stack into the release, later
//  ones push at once; a replay is the same bit for bit; the inherited velocity carries it; a ray
//  hits the skinned triangles; it sleeps and a shot wakes it; the presets parse; an edit or an
//  undo (a new Source) stops it; a variant plays its parent's rig with its overrides; a mesh
//  without bodies doesn't play.
//

using System.Numerics;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshRagdollPlayTests(ITestOutputHelper output)
{
    private const string Thigh = "mixamorig:LeftUpLeg";
    private const string Chest = "mixamorig:Spine1";

    private static string CopyFigure(out string folder)
    {
        folder = Path.Combine(Path.GetTempPath(), "noz_ragdollplay_tests", Guid.NewGuid().ToString("N"));
        return RagdollTests.CopyFigure(folder);
    }

    private static SkinnedMeshDocument Open(string path)
    {
        var document = new SkinnedMeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        document.Load();
        return document;
    }

    private static void WithPalette(Action action)
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => RigTests.Palette;
        try { action(); }
        finally { MeshDocument.Palettes = previous; }
    }

    private static (MeshFile Mesh, Rig Rig) Figure()
    {
        var mesh = MeshFile.Parse(RagdollTests.FigureText(), "figure.mesh");
        return (mesh, RigImporter.BuildRig(mesh, [])!);
    }

    private static void SameRig(RagdollRig a, RagdollRig b)
    {
        Assert.Equal(a.BodyCount, b.BodyCount);
        Assert.Equal(a.PointCount, b.PointCount);
        Assert.Equal(a.BodyNames, b.BodyNames);
        Assert.Equal(a.Order, b.Order);
        Assert.Equal(a.JointBody, b.JointBody);
        Assert.Equal(a.PointJoint, b.PointJoint);
        Assert.Equal(a.RestPoint, b.RestPoint);
        Assert.Equal(a.PointLocal, b.PointLocal);
        Assert.Equal(a.PointRadius, b.PointRadius);
        Assert.Equal(a.InverseMass, b.InverseMass);
        Assert.Equal(a.Height, b.Height);
        Assert.Equal(a.TwistMin, b.TwistMin);
        Assert.Equal(a.TwistMax, b.TwistMax);
        Assert.Equal(a.Links.Length, b.Links.Length);
        for (var i = 0; i < a.Links.Length; i++)
            Assert.Equal((a.Links[i].A, a.Links[i].B, a.Links[i].Min, a.Links[i].Max), (b.Links[i].A, b.Links[i].B, b.Links[i].Min, b.Links[i].Max));
        Assert.Equal(a.Pairs.Select(p => (p.A, p.B)), b.Pairs.Select(p => (p.A, p.B)));
        Assert.Equal(a.Joints.Length, b.Joints.Length);
        for (var i = 0; i < a.Joints.Length; i++)
        {
            var (x, y) = (a.Joints[i], b.Joints[i]);
            Assert.Equal((x.Parent, x.Child, x.Type, x.ConeAxis, x.ConeCos, x.TwistMin, x.TwistMax, x.HingeAxis, x.HingeRest, x.HingeMin, x.HingeMax),
                (y.Parent, y.Child, y.Type, y.ConeAxis, y.ConeCos, y.TwistMin, y.TwistMax, y.HingeAxis, y.HingeRest, y.HingeMin, y.HingeMax));
        }
        for (var i = 0; i < a.Bodies.Length; i++)
        {
            var (x, y) = (a.Bodies[i], b.Bodies[i]);
            Assert.Equal((x.Head, x.Tail, x.AcrossA, x.AcrossB, x.Parent, x.RestDir, x.RestFrameInverse, x.Radius, x.Reach, x.Mass),
                (y.Head, y.Tail, y.AcrossA, y.AcrossB, y.Parent, y.RestDir, y.RestFrameInverse, y.Radius, y.Reach, y.Mass));
        }
    }

    // An unsaved edit plays: the rig from the document's Source is the one the exported asset
    // (the .meta's options, written and read back) gives after the edit is saved.
    [Fact]
    public void TheRigFromTheDocumentInMemoryIsTheExportedAssetsRig()
    {
        var path = CopyFigure(out var folder);
        try
        {
            WithPalette(() =>
            {
                var document = Open(path);
                var rig = document.Rig!;
                var thigh = document.Source.Ragdoll!.FindBody(Thigh)!.Clone();
                thigh.Radius = 0.07f;
                thigh.Mass = 3.5f;
                document.SetRagdoll(RagdollEdit.Edit(document.Source.Ragdoll!, thigh, RagdollField.Radius | RagdollField.Mass, document.Source, rig, true, out _));

                var inMemory = MeshRagdollPlay.Build(document.Source, out var mesh, out var error);
                Assert.Null(error);
                Assert.NotNull(inMemory);
                Assert.Equal(13, inMemory!.BodyCount);
                Assert.Equal(3.5f, inMemory.Bodies[inMemory.FindBody("LeftUpLeg")].Mass);

                // The file as it was doesn't have the edit.
                var before = MeshRagdollPlay.Build(MeshFile.Parse(File.ReadAllText(path), path), out _, out _)!;
                Assert.NotEqual(before.InverseMass, inMemory.InverseMass);

                document.Save();
                var exported = Path.Combine(folder, "figure.skinnedmesh");
                document.Export(exported, PropertySet.LoadFile(path + ".meta")!);
                SkinnedMesh asset;
                using (var stream = File.OpenRead(exported))
                    asset = SkinnedMesh.Read(stream, "figure");
                var fromAsset = RagdollRig.Build(asset, asset.Ragdoll!);
                Assert.NotNull(fromAsset);
                // The asset carries the .meta's yaw in its root transform; the rig is the same.
                Assert.NotEqual(Matrix4x4.Identity, asset.RootTransform);
                SameRig(inMemory, fromAsset!);
                Assert.Equal(mesh!.JointNames, asset.JointNames);
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    private static bool Arm(MeshRagdollPlay play, MeshFile mesh, Rig rig, out string? error, Vector3 inherited = default)
    {
        var armed = play.Arm(mesh, rig, default, default, inherited, out error);
        play.StepFor(0f);       // the clock held: whole ticks from StepFor only
        return armed;
    }

    // A rifle shot along the ray (its point on the skin, the joint carrying it).
    private static bool Shoot(MeshRagdollPlay play, Vector3 origin, Vector3 direction, float impulse = 34f)
    {
        direction = Vector3.Normalize(direction);
        if (!play.Raycast(origin, direction, out var point, out var joint)) return false;
        return play.Shoot(new MeshRagdollShot
        {
            Kind = RagdollImpactKind.Point, Preset = "rifle", Impulse = impulse, Point = point, Joint = joint,
            Local = play.LocalOn(joint, point), Direction = direction,
        });
    }

    // A shot at a body's middle from in front (the figure faces +Z: from +Z toward -Z).
    private static bool ShootBody(MeshRagdollPlay play, string bone, float impulse = 34f)
    {
        Assert.True(play.BodyCentre(bone, out var centre));
        return Shoot(play, centre + new Vector3(0f, 0f, 3f), -Vector3.UnitZ, impulse);
    }

    private static float Lowest(MeshRagdollPlay play)
    {
        var rig = play.Rig!;
        var low = float.MaxValue;
        for (var i = 0; i < rig.PointCount; i++) low = MathF.Min(low, play.State.Pos[i].Y - RagdollSim.Radius(rig, play.State, i));
        return low;
    }

    // Armed in the bind pose it stands where the rest pose is, on the floor at the skin's lowest
    // point, and stays (time passing does nothing) until the first shot; the window after it, it
    // is released with that shot's push and falls back, away from the shot, onto the floor.
    [Fact]
    public void ArmedItStandsUntilTheFirstHitThenFalls()
    {
        var (mesh, rig) = Figure();
        var play = new MeshRagdollPlay();
        Assert.True(Arm(play, mesh, rig, out var error), error);
        output.WriteLine($"built in {play.BuildMs:0} ms");
        Assert.Equal(RagdollTestPhase.Armed, play.Phase);
        Assert.Equal(mesh.Vertices.Min(v => v.Y), play.Floor);
        for (var v = 0; v < mesh.Vertices.Count; v += 97)
            Assert.Equal(mesh.Vertices[v], play.Positions[v]);
        var standing = play.Centre;
        Assert.Equal(0, play.StepFor(2f));
        Assert.Equal(RagdollTestPhase.Armed, play.Phase);
        Assert.Equal(standing, play.Centre);

        Assert.True(ShootBody(play, Chest));
        Assert.Equal(RagdollTestPhase.Stacking, play.Phase);
        play.StepFor(0.1f);
        Assert.Equal(RagdollTestPhase.Stacking, play.Phase);
        play.StepFor(0.1f);
        Assert.True(play.Released);
        Assert.Equal(1, play.Hits);
        Assert.True(play.LastRelease.Killed);
        // Released where it stood: the skin hasn't jumped.
        Assert.True(Vector3.Distance(standing, play.Centre) < 0.1f, $"centre {play.Centre} from {standing}");

        play.StepFor(3f);
        output.WriteLine($"after 3 s: centre {play.Centre}, lowest {Lowest(play) - play.Floor:0.####} over the floor, {play.Steps} steps, asleep {play.Asleep}");
        Assert.InRange(Lowest(play), play.Floor - 0.005f, play.Floor + 0.03f);
        Assert.True(play.Centre.Y < standing.Y - 0.3f, $"centre {play.Centre.Y:0.###}, stood at {standing.Y:0.###}");
        Assert.True(play.Centre.Z < standing.Z, "fell back along the shot");
    }

    // Shots within the window after the first stack into one release (each pushes there); a
    // shot after the release pushes the ragdoll at once.
    [Fact]
    public void ShotsWithinTheWindowStack()
    {
        var (mesh, rig) = Figure();
        Vector3 Momentum(MeshRagdollPlay p)
        {
            var sum = Vector3.Zero;
            for (var i = 0; i < p.Rig!.PointCount; i++) sum += (p.State.Pos[i] - p.State.Prev[i]) / p.Settings.StepSeconds / p.Rig.InverseMass[i];
            return sum;
        }

        var one = new MeshRagdollPlay();
        Assert.True(Arm(one, mesh, rig, out _));
        Assert.True(ShootBody(one, Chest));
        one.StepFor(0.2f - one.Settings.StepSeconds * 0.5f);
        Assert.True(one.Released);

        var five = new MeshRagdollPlay();
        Assert.True(Arm(five, mesh, rig, out _));
        for (var n = 0; n < 5; n++)
        {
            Assert.True(ShootBody(five, Chest));
            five.StepFor(0.03f);
        }
        Assert.Equal(5, five.Stacked);
        five.StepFor(0.2f - 0.15f - five.Settings.StepSeconds * 0.5f);
        Assert.True(five.Released);
        Assert.Equal(5, five.LastRelease.Hits);
        Assert.Equal(5, five.Hits);
        var (p1, p5) = (Momentum(one), Momentum(five));
        output.WriteLine($"momentum after one shot {p1}, after five {p5}");
        Assert.True(-p5.Z > -p1.Z * 2.5f, $"five stacked shots: {p5.Z:0.##} against {p1.Z:0.##}");

        // After the release: at once, not stacked.
        Assert.True(ShootBody(five, Chest));
        Assert.Equal(6, five.Hits);
        Assert.Equal(5, five.Stacked);
        Assert.Equal(five.Steps, five.Shots[^1].Tick);
        Assert.All(five.Shots.Take(5), s => Assert.Equal(-1, s.Tick));
    }

    // A replay (Arm again, Schedule the shots) gives the same particles, bit for bit: shots
    // stacked before the release, one after it and a blast.
    [Fact]
    public void AReplayIsTheSameBitForBit()
    {
        var (mesh, rig) = Figure();
        var play = new MeshRagdollPlay();
        Assert.True(Arm(play, mesh, rig, out _, new Vector3(0f, 0f, 2f)));
        Assert.True(ShootBody(play, "mixamorig:Neck"));
        play.StepFor(0.06f);
        Assert.True(ShootBody(play, Thigh, 60f));
        play.StepFor(0.5f);
        Assert.True(play.Released);
        Assert.True(play.Shoot(new MeshRagdollShot { Kind = RagdollImpactKind.Blast, Preset = "frag", Impulse = 200f, Reach = 6f, Point = play.Centre + new Vector3(1f, -0.3f, 0f), Joint = -1 }));
        play.StepFor(0.4f);
        Assert.True(ShootBody(play, Chest));
        play.StepFor(1.5f);
        var steps = play.Steps;
        var expected = new Vector3[play.Rig!.PointCount];
        for (var i = 0; i < expected.Length; i++) expected[i] = play.State.Pos[i];
        var shots = play.Shots.ToList();
        var positions = (Vector3[])play.Positions.Clone();
        Assert.Equal(4, shots.Count);

        Assert.True(Arm(play, mesh, rig, out _, new Vector3(0f, 0f, 2f)));
        play.Schedule(shots, fromJoints: false);
        Assert.Equal(RagdollTestPhase.Stacking, play.Phase);
        for (var n = 0; n < 2000 && play.Steps < steps; n++) play.StepFor(play.Settings.StepSeconds);
        Assert.Equal(steps, play.Steps);
        Assert.Equal(4, play.Shots.Count);
        for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], play.State.Pos[i]);
        Assert.Equal(positions, play.Positions);
        output.WriteLine($"replayed {shots.Count} shots over {steps} steps: the same particles");

        // Taken from their joints (an edited document): the shots stacked on the held pose land
        // on the points recorded, give or take rounding (Vector3.Transform rounds a point a last
        // bit apart from the one recorded, otherwise on ARM64, whose fused multiply-adds round
        // once). Nothing after that is compared: the falling body grows that last bit (6e-8 m
        // here) into the chest shot's point 0.1 mm off and the body 2 mm off at the end here,
        // 3 cm and 13 cm on the Mac, so the later shots are held only to their joints.
        Assert.True(Arm(play, mesh, rig, out _, new Vector3(0f, 0f, 2f)));
        play.Schedule(shots, fromJoints: true);
        for (var n = 0; n < 2000 && play.Steps < steps; n++) play.StepFor(play.Settings.StepSeconds);
        Assert.Equal(steps, play.Steps);
        Assert.Equal(4, play.Shots.Count);
        var worstStacked = 0f;
        for (var i = 0; i < shots.Count; i++)
        {
            Assert.Equal(shots[i].Joint, play.Shots[i].Joint);
            Assert.Equal(shots[i].Tick, play.Shots[i].Tick);
            var off = Vector3.Distance(shots[i].Point, play.Shots[i].Point);
            output.WriteLine($"shot {i} ({shots[i].Kind}, joint {shots[i].Joint}, tick {shots[i].Tick}) from its joint: {off:0.#########} m from the one recorded");
            if (shots[i].Tick < 0) worstStacked = MathF.Max(worstStacked, off);
        }
        var worst = 0f;
        for (var i = 0; i < expected.Length; i++) worst = MathF.Max(worst, Vector3.Distance(expected[i], play.State.Pos[i]));
        output.WriteLine($"the body {worst:0.######} m off at the end");
        Assert.True(worstStacked < 0.0001f, $"a stacked shot's point {worstStacked} m from the one recorded");
    }

    // Moving when shot (the inherited velocity, along +Z here): it goes further that way.
    [Fact]
    public void TheInheritedVelocityCarriesIt()
    {
        var (mesh, rig) = Figure();
        float Travel(Vector3 inherited)
        {
            var play = new MeshRagdollPlay();
            Assert.True(Arm(play, mesh, rig, out _, inherited));
            var start = play.Centre;
            Assert.True(ShootBody(play, Chest));
            play.StepFor(1.5f);
            return play.Centre.Z - start.Z;
        }
        var still = Travel(Vector3.Zero);
        var running = Travel(new Vector3(0f, 0f, 3.5f));
        output.WriteLine($"along Z: {still:0.###} m standing, {running:0.###} m running at 3.5 m/s");
        Assert.True(running > still + 0.5f);
    }

    // The ray finds the skin where it is drawn: on the bind pose the nearest of every face's
    // triangles (checked against a brute-force fan of each face), then on the ragdoll lying down.
    [Fact]
    public void ARayHitsTheSkinnedTriangles()
    {
        var (mesh, rig) = Figure();
        var play = new MeshRagdollPlay();
        Assert.True(Arm(play, mesh, rig, out _));
        Assert.True(play.BodyCentre(Chest, out var chest));
        var origin = chest + new Vector3(0.02f, 0.01f, 3f);
        var direction = -Vector3.UnitZ;
        Assert.True(play.Raycast(origin, direction, out var point, out var joint));
        Assert.True(joint >= 0);
        var name = rig.BoneNames[joint];
        // The joint carrying the hit rides the chest's body (Spine1, or a bone under it without
        // its own body: Spine2, the shoulders, whose weights reach over the figure's chest).
        var body = play.Rig!.BodyNames[play.Rig.JointBody[joint]];
        output.WriteLine($"the chest ray: {point} on {name} (body {body})");
        Assert.Equal("Spine1", body);

        var nearest = float.MaxValue;
        foreach (var face in mesh.Faces)
        {
            var v = face.Vertices;
            for (var k = 1; k + 1 < v.Length; k++)
                if (RayTriangle(origin, direction, mesh.Vertices[v[0]], mesh.Vertices[v[k]], mesh.Vertices[v[k + 1]], out var t))
                    nearest = MathF.Min(nearest, t);
        }
        Assert.True(Vector3.Distance(origin + direction * nearest, point) < 0.01f, $"brute force {origin + direction * nearest}, the tree {point}");
        Assert.False(play.Raycast(origin + new Vector3(5f, 0f, 0f), direction, out _, out _));

        // Lying down: straight down over its middle hits it low, not where it stood.
        Assert.True(ShootBody(play, Chest));
        play.StepFor(3f);
        var c = play.Centre;
        Assert.True(play.Raycast(new Vector3(c.X, 5f, c.Z), -Vector3.UnitY, out var down, out _));
        output.WriteLine($"lying: the ray down at {down}");
        Assert.True(down.Y < play.Floor + 0.6f, $"hit at {down.Y:0.###}");
    }

    private static bool RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
    {
        t = 0f;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return false;
        var inv = 1f / det;
        var s = o - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return false;
        var q = Vector3.Cross(s, e1);
        var w = Vector3.Dot(d, q) * inv;
        if (w < 0f || u + w > 1f) return false;
        t = Vector3.Dot(e2, q) * inv;
        return t > 0f;
    }

    // Shot down, figure lands and falls asleep within a few seconds (the clock stops); a
    // shot wakes it through the solver (Wakes counted) and it sleeps again; so does a blast.
    [Fact]
    public void GoesToSleepAndAShotWakesIt()
    {
        var (mesh, rig) = Figure();
        var play = new MeshRagdollPlay();
        Assert.True(Arm(play, mesh, rig, out var error), error);
        var step = play.Settings.StepSeconds;
        Assert.True(ShootBody(play, Chest));
        play.StepFor(0.2f);
        Assert.True(play.Released);

        int SleepFrom(int from)
        {
            for (var s = 0; s < (int)(6f / step) && !play.Asleep; s++) play.StepFor(step);
            Assert.True(play.Asleep, $"still awake {(play.Steps - from) * step:0.##} s on");
            return play.Steps;
        }
        var asleep = SleepFrom(0);
        output.WriteLine($"asleep {asleep * step:0.###} s after the release");
        Assert.InRange(asleep * step, 0f, 5f);
        Assert.Equal(0, play.StepFor(1f));
        Assert.Equal(asleep, play.Steps);

        var lying = play.Centre;
        Assert.True(play.BodyCentre(Chest, out var chest));
        Assert.True(Shoot(play, chest + new Vector3(-1.5f, 1.5f, 0f), new Vector3(1f, -1f, 0f), 120f));
        Assert.False(play.Asleep);
        Assert.Equal(1, play.Wakes);
        var again = SleepFrom(asleep);
        var moved = new Vector2(play.Centre.X - lying.X, play.Centre.Z - lying.Z).Length();
        output.WriteLine($"shot: asleep again {(again - asleep) * step:0.###} s later, {moved:0.###} m along");
        Assert.True(moved > 0.05f, $"moved {moved:0.###} m");

        Assert.True(play.Shoot(new MeshRagdollShot { Kind = RagdollImpactKind.Blast, Preset = "frag", Impulse = 200f, Reach = 6f, Point = play.Centre - new Vector3(0.5f, 0.2f, 0f), Joint = -1 }));
        Assert.False(play.Asleep);
        Assert.Equal(2, play.Wakes);
        Assert.Equal(1, play.Blasts);
        SleepFrom(again);
    }

    // The presets from editor.cfg's [ragdoll_impacts]: in order, every kind's options; a line
    // that doesn't read is left out and said why; without one, the built-in pair (a game's own
    // section is checked against its numbers in its tests).
    [Fact]
    public void ImpactPresetsParse()
    {
        var config = MeshRagdollImpactConfig.Parse(
        [
            new("window", "0.2"),
            new("inherit", "0.7"),
            new("rifle", "point 34"),
            new("buckshot", "point 7 count 8 cone 4.5"),
            new("frag", "blast 200 reach 6"),
            new("broken", "blast 200"),
            new("odd", "spray 3"),
            new("cone_on_blast", "blast 10 reach 2 cone 3"),
        ]);
        Assert.Equal(0.2f, config.Window);
        Assert.Equal(0.7f, config.Inherit);
        Assert.False(config.BuiltIn);
        Assert.Equal(["rifle", "buckshot", "frag"], config.Presets.Select(p => p.Name));
        Assert.Equal(new MeshRagdollImpactPreset("buckshot", RagdollImpactKind.Point, 7f, 8, 4.5f), config.Presets[1]);
        Assert.Equal(new MeshRagdollImpactPreset("frag", RagdollImpactKind.Blast, 200f, Reach: 6f), config.Presets[2]);
        Assert.Equal(3, config.Problems.Count);
        Assert.Same(config.Presets[0], config.Find("RIFLE"));

        var none = MeshRagdollImpactConfig.Parse([]);
        Assert.True(none.BuiltIn);
        Assert.Equal(["push", "blast"], none.Presets.Select(p => p.Name));
        Assert.Equal(RagdollSettings.Default.HitWindow, none.Window);

        var props = new PropertySet();
        props.SetString(MeshRagdollImpactConfig.Section, "slug", "point 55");
        Assert.Equal(55f, MeshRagdollImpactConfig.Parse(props).Find("slug")!.Impulse);
    }

    // Any edit replaces the document's Source: Play stops; an undo too.
    [Fact]
    public void AnEditOrAnUndoStopsIt()
    {
        var path = CopyFigure(out var folder);
        try
        {
            WithPalette(() =>
            {
                var document = Open(path);
                var play = new MeshRagdollPlay();
                Assert.True(Arm(play, document.Source, document.Rig!, out _));
                Assert.True(ShootBody(play, Chest));
                play.StepFor(0.2f);
                Assert.False(play.Follow(document.Source, document.Rig));
                Assert.True(play.Active);

                var snapshot = new SkinnedMeshDocument();
                snapshot.Clone(document);
                document.SetRagdoll(RagdollEdit.WithTotalMass(document.Source.Ragdoll!, 40f));
                Assert.True(play.Follow(document.Source, document.Rig));
                Assert.False(play.Active);

                Assert.True(Arm(play, document.Source, document.Rig!, out _));
                document.Clone(snapshot);       // the undo
                Assert.True(play.Follow(document.Source, document.Rig));
                Assert.False(play.Active);
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    // A variant plays its parent's rig with its overrides (the resolved mesh).
    [Fact]
    public void AVariantPlaysItsParentsRigWithItsOverrides()
    {
        var parentPath = CopyFigure(out var folder);
        try
        {
            WithPalette(() =>
            {
                var parent = Open(parentPath);
                var variantPath = parent.WriteVariant("figure_play_variant", out var error);
                Assert.Null(error);
                var own = MeshFile.Load(variantPath!);
                var thigh = parent.Source.Ragdoll!.FindBody(Thigh)!.Clone();
                thigh.Radius *= 1.5f;
                thigh.EndRadius = (thigh.EndRadius ?? thigh.Radius) * 1.5f;
                own.RagdollOverrides = new MeshRagdoll { Bodies = [thigh] };
                File.WriteAllBytes(variantPath!, Encoding.UTF8.GetBytes(own.Write()));

                var variant = Open(variantPath!);
                Assert.True(variant.Source.IsResolvedVariant);
                var play = new MeshRagdollPlay();
                Assert.True(Arm(play, variant.Source, variant.Rig!, out var playError), playError);
                var fromParent = MeshRagdollPlay.Build(parent.Source, out _, out _)!;
                var rig = play.Rig!;
                Assert.Equal(fromParent.BodyCount, rig.BodyCount);
                Assert.Equal(fromParent.BodyNames, rig.BodyNames);
                var b = rig.FindBody("LeftUpLeg");
                Assert.Equal(fromParent.Bodies[b].Radius * 1.5f, rig.Bodies[b].Radius, 4);
                var other = rig.FindBody("RightUpLeg");
                Assert.Equal(fromParent.Bodies[other].Radius, rig.Bodies[other].Radius);
                Assert.Equal(variant.Source.Vertices.Count, play.Positions.Length);
                Assert.True(ShootBody(play, Chest));
                play.StepFor(2f);
                Assert.True(play.Centre.Y < play.Floor + 0.4f);
            });
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AMeshWithoutBodiesDoesntPlay()
    {
        var (mesh, rig) = Figure();
        var play = new MeshRagdollPlay();
        Assert.False(play.Arm(mesh.WithRagdoll(null), rig, default, default, default, out var error));
        Assert.Contains("no ragdoll bodies", error);
        Assert.False(play.Active);
    }
}
