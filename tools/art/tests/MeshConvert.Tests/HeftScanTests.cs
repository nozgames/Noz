using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig heft` (Score/HeftScan.cs) on the generated biped, a body of known shape: its weight goes
// with its size cubed and its centre sits between its knees and its chest; standing still the
// ground carries his weight and nothing is found; the same rise and fall played at half and
// double speed pushes the ground a quarter and four times as hard; lifted and held off the
// ground he floats, thrown up and falling as a body falls he doesn't; an arm that stops dead in
// one frame is a dead stop unless it hits something there; a pose held still while awake is a
// dead hold, the same pose drifting is not.
public class HeftScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static HeftReport Heft(string mesh, float scale = 1) => HeftScan.Run(ThroughScan.Scene.Load(mesh), ScoreClips.Load(Rigged.Load(mesh)), scale);

    // The hips moved up by y(frame) metres, a key every frame; the axis of the hips' own frame
    // that is up at rest is found from the rig.
    private string Lifted(string name, int frames, float fps, Func<int, float> y)
    {
        var probe = Rigged.Load(figure.Figure);
        var hips = probe.Need("Hips");
        var up = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.TransformNormal(System.Numerics.Vector3.UnitY, Invert(probe.Bones[hips].Model)));
        var keys = Enumerable.Range(0, frames + 1).Select(f => (f, up.X * y(f), up.Y * y(f), up.Z * y(f))).ToArray();
        return figure.With(name, new() { [name] = new() { ["Spine"] = [(0, 0, 0, 0)] } }, end: frames, fps: fps, moves: new() { [name] = new() { ["Hips"] = keys } });
    }

    private static System.Numerics.Matrix4x4 Invert(System.Numerics.Matrix4x4 m) =>
        System.Numerics.Matrix4x4.Invert(m, out var inverse) ? inverse : System.Numerics.Matrix4x4.Identity;

    [Fact]
    public void HisWeightGoesWithHisSizeCubedAndItsCentreSitsInHisMiddle()
    {
        var mesh = figure.With("heft_mass", new() { ["still"] = new() { ["Spine"] = [(0, 0, 0, 0)] } });
        var scene = ThroughScan.Scene.Load(mesh);
        var one = HeftScan.Weigh(scene, 1);
        var two = HeftScan.Weigh(scene, 2);
        Assert.InRange(two.Total / one.Total, 7.8, 8.2);
        Assert.InRange(one.Total, 20, 200);
        var report = HeftScan.Run(scene, ScoreClips.Load(scene.Rig), 1, one);
        var centre = report.Clips.Single().Com[0].Y - scene.Rig.Mesh.Min.Y;
        Assert.InRange(centre / report.Height, 0.4, 0.7);
    }

    // A held thing weighs what it is made of, by its name: a shield is planks and no solid iron, a chain is iron.
    [Fact]
    public void AShieldIsPlanksAndAChainIron()
    {
        var weight = HeftScan.Weigh(ThroughScan.Scene.Load(TestProject.Character("captain")), 1);
        Assert.InRange(weight.Parts.Single(p => p.Part.Contains("shield")).Kg, 5, 20);
        Assert.Equal(HeftLimits.Iron, HeftScan.Density("chain").Kg);
    }

    [Fact]
    public void StandingStillTheGroundCarriesHisWeightAndNothingIsFound()
    {
        var report = Heft(figure.With("heft_still", new() { ["idle"] = new() { ["Spine"] = [(0, 0, 0, 0)] } }, end: 24));
        var clip = report.Clips.Single();
        Assert.All(clip.Push, p => Assert.InRange(p, 0.99, 1.01));
        Assert.All(clip.Down, d => Assert.True(d[0] && d[1]));
        Assert.Empty(report.Rows);
    }

    [Fact]
    public void TheSameRiseAndFallTwiceAsFastPushesTheGroundFourTimesAsHard()
    {
        float Range(float fps)
        {
            var push = Heft(Lifted($"heft_bob{fps}", 24, fps, f => 0.1f * MathF.Pow(MathF.Sin(MathF.PI * f / 24), 2))).Clips.Single().Push;
            return push.Max() - push.Min();
        }
        var half = Range(12);
        var normal = Range(24);
        var twice = Range(48);
        Assert.InRange(normal / half, 3.2, 4.8);
        Assert.InRange(twice / normal, 3.2, 4.8);
    }

    [Fact]
    public void HeldOffTheGroundHeFloatsThrownUpAndFallingHeDoesnt()
    {
        // 24 fps: lifted 0.3 m over 6 frames, held for 20, let down over 6.
        const float fps = 24, flight = 12f / fps;
        static float Smooth(float x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);
        var held = Heft(Lifted("heft_hang", 40, fps, f => 0.3f * (Smooth((f - 3) / 6f) - Smooth((f - 29) / 6f))));
        Assert.Contains(held.Rows, r => r.Measure == "floats");
        var lifted = held.Clips.Single();
        Assert.True(lifted.Com[20].Y > lifted.Com[0].Y + 0.25f, "the hips' up axis lifted him");

        var v0 = HeftLimits.G * flight / 2;
        var thrown = Heft(Lifted("heft_throw", 22, fps, f =>
        {
            if (f < 4 || f > 16) return 0;
            var t = (f - 4) / fps;
            return v0 * t - HeftLimits.G * t * t / 2;
        }));
        Assert.DoesNotContain(thrown.Rows, r => r.Measure == "floats");
        var air = thrown.Clips.Single().Push.Skip(7).Take(6).Average();
        Assert.InRange(air, -0.15, 0.15);
    }

    [Fact]
    public void AnArmStoppedDeadInOneFrameIsADeadStopUnlessItHitsSomething()
    {
        var keys = new Dictionary<string, (int, float, float, float)[]> { ["RightArm"] = [(0, 0, 0, 0), (4, 0, 0, 0), (6, 0, 0, 120), (10, 0, 0, 120)], ["Spine"] = [(0, 0, 0, 0)] };
        var dead = Heft(figure.With("heft_stop", new() { ["strike"] = keys }));
        Assert.Contains(dead.Rows, r => r.Measure == "stop" && r.Level == "fail" && r.Where == "strike:6-7");

        var hit = figure.With("heft_hit", new() { ["strike"] = keys });
        var anim = Path.Combine(Path.GetDirectoryName(hit)!, "heft_hit", "strike.anim");
        var lines = File.ReadAllLines(anim).ToList();
        lines.Insert(2, "markers {\n    marker impact 7\n}");
        File.WriteAllLines(anim, lines);
        Assert.DoesNotContain(Heft(hit).Rows, r => r.Measure == "stop");
    }

    [Fact]
    public void APoseHeldStillWhileAwakeIsADeadHoldTheSamePoseDriftingIsNot()
    {
        var held = Heft(figure.With("heft_held", new() { ["wave"] = new() { ["Spine"] = [(0, 0, 0, 0), (5, 30, 0, 0), (20, 30, 0, 0)] } }, end: 20));
        Assert.Contains(held.Rows, r => r.Measure == "hold" && r.Where == "wave:6-20");
        var drifting = Heft(figure.With("heft_drift", new() { ["wave"] = new() { ["Spine"] = [(0, 0, 0, 0), (5, 30, 0, 0), (20, 45, 0, 0)] } }, end: 20));
        Assert.DoesNotContain(drifting.Rows, r => r.Measure == "hold");
    }

    [Fact]
    public void BentBackwardsFromTheWaistWithNothingUnderHimHeHangsPastHisHeels()
    {
        var bent = Heft(figure.With("heft_bent", new() { ["wave"] = new() { ["Spine"] = [(0, -95, 0, 0)] } }, end: 24));
        Assert.Contains(bent.Rows, r => r.Measure == "balance");
    }
}
