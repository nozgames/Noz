using System.Text.RegularExpressions;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig carriage` (Score/CarriageScan.cs) on the generated biped: each fault is made in one clip and
// left out of its twin. Legs that stride under a chest that doesn't move are frozen, an arm held up
// over them is held; a throw of the arm alone has no weight; a body that follows its hand is out of
// order; a swing that ends dead at its marker has no follow-through; a foot standing in the air is
// off the floor; an arm raised on a run whose shoulder is behind the head, or whose elbow is straight, is
// no arm; a walk bowed over short steps is a stoop. `rig outline`: a character known by what it carries
// high, and a wind-up that is seen.
public class CarriageScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static (int, float, float, float)[] K(params (int, float, float, float)[] keys) => keys;

    private static CarriageReport Scan(string mesh)
    {
        var rig = Rigged.Load(mesh);
        return CarriageScan.Run(rig, ScoreClips.Load(rig), 1);
    }

    private static string[] Of(CarriageReport report, string clip) => [.. report.Rows.Where(r => r.Clip == clip && r.Level == "fail").Select(r => r.Measure).Order()];

    // Legs that go through 60 degrees, and what the rest of him does over them.
    private static Dictionary<string, (int, float, float, float)[]> Stride(float chest, float arm)
    {
        var bones = new Dictionary<string, (int, float, float, float)[]>
        {
            ["LeftUpLeg"] = K((0, 30, 0, 0), (12, -30, 0, 0), (24, 30, 0, 0)),
            ["RightUpLeg"] = K((0, -30, 0, 0), (12, 30, 0, 0), (24, -30, 0, 0)),
            ["Spine"] = K((0, 0, chest, 0), (12, 0, -chest, 0), (24, 0, chest, 0)),
        };
        if (arm != 0) bones["RightArm"] = K((0, 0, 0, arm), (24, 0, 0, arm));
        return bones;
    }

    [Fact]
    public void AChestStillOverStridingLegsIsFrozenAndAnArmHeldUpOverThemIsHeld()
    {
        var still = Scan(figure.With("carriage_still", new() { ["walk"] = Stride(0, 0) }, end: 24));
        Assert.Contains("frozen", Of(still, "walk"));
        var turning = Scan(figure.With("carriage_turning", new() { ["walk"] = Stride(8, 0) }, end: 24));
        Assert.Empty(Of(turning, "walk"));
        // An arm up at 85 degrees for the whole loop: held over a frozen chest, carried on a turning one.
        Assert.DoesNotContain("held", Of(still, "walk"));
        Assert.Contains("held", Of(Scan(figure.With("carriage_tray", new() { ["walk"] = Stride(0, -40) }, end: 24)), "walk"));
        Assert.Empty(Of(Scan(figure.With("carriage_carried", new() { ["walk"] = Stride(8, -40) }, end: 24)), "walk"));
        // The same legs in a clip that is no gait.
        var other = Scan(figure.With("carriage_kick", new() { ["kick"] = Stride(0, 0) }, end: 24));
        Assert.Empty(Of(other, "kick"));
    }

    // An arm raised over a run: the chest
    // turned away from it puts its shoulder behind the head, a straight elbow makes a tube of it.
    private CarriageReport Raised(string name, float yaw, float elbow, float raise = 75, string anim = "root_speed=5 loop=#true direction=forward")
    {
        var legs = Stride(8, 0);
        legs["Spine"] = K((0, 0, yaw - 8, 0), (12, 0, yaw + 8, 0), (24, 0, yaw - 8, 0));
        legs["RightArm"] = K((0, 0, 0, -raise), (24, 0, 0, -raise));
        legs["RightForeArm"] = K((0, elbow, 0, 0), (24, elbow, 0, 0));
        var mesh = figure.With(name, new() { ["run"] = legs }, end: 24);
        var file = Path.Combine(Path.GetDirectoryName(mesh)!, name, "run.anim");
        File.WriteAllText(file, File.ReadAllText(file).Replace(" end=24", " end=24 " + anim));
        return Scan(mesh);
    }

    [Fact]
    public void AnArmRaisedOnARunHasItsShoulderInSightAndItsElbowBent()
    {
        var good = Raised("carriage_raised", 0, 70);
        Assert.Empty(Of(good, "run"));
        Assert.True(good.Clips.Single(c => c.Clip == "run").Shoulder[1] > 0.8f, CarriageScan.Table(good));
        Assert.Equal(["hidden"], Of(Raised("carriage_hidden", 75, 70), "run"));
        Assert.Equal(["hidden"], Of(Raised("carriage_hidden_left", -75, 70), "run"));
        Assert.Equal(["locked"], Of(Raised("carriage_locked", 0, 10), "run"));
        // Hanging, or in a clip that goes nowhere, neither is asked.
        Assert.Empty(Of(Raised("carriage_hanging", 75, 10, 0), "run"));
        Assert.Empty(Of(Raised("carriage_on_the_spot", 75, 10, anim: "loop=#true"), "run"));
    }

    // Legs that go through `thigh` degrees under a chest that leans `lean` and turns 8 a side.
    private CarriageReport Bowed(string name, float thigh, float lean)
    {
        var t = thigh / 2;
        var mesh = figure.With(name, new()
        {
            ["walk"] = new()
            {
                ["LeftUpLeg"] = K((0, t, 0, 0), (12, -t, 0, 0), (24, t, 0, 0)),
                ["RightUpLeg"] = K((0, -t, 0, 0), (12, t, 0, 0), (24, -t, 0, 0)),
                ["Spine"] = K((0, lean, 8, 0), (12, lean, -8, 0), (24, lean, 8, 0)),
            },
        }, end: 24);
        var file = Path.Combine(Path.GetDirectoryName(mesh)!, name, "walk.anim");
        File.WriteAllText(file, File.ReadAllText(file).Replace(" end=24", " end=24 root_speed=1.2 loop=#true direction=forward"));
        return Scan(mesh);
    }

    [Fact]
    public void AWalkBowedOverShortStepsIsAStoop()
    {
        Assert.Contains("stoop", Of(Bowed("carriage_stoop", 40, 25), "walk"));
        Assert.DoesNotContain("stoop", Of(Bowed("carriage_upright", 40, 3), "walk"));
        // A body bent low that strides is a crouch.
        Assert.DoesNotContain("stoop", Of(Bowed("carriage_crouch", 64, 25), "walk"));
    }

    private string Throw(string name, float hips, int hipsAt, float after)
    {
        var mesh = figure.With(name, new()
        {
            ["throw"] = new()
            {
                ["RightArm"] = K((0, 0, 0, 0), (14, 0, 0, 70), (17, 0, 0, -50), (24, 0, 0, -50 - after)),
                ["Spine"] = K((0, 0, 0, 0), (hipsAt - 3, 0, 15, 0), (hipsAt, 0, -15, 0), (30, 0, -15 - after, 0)),
            },
        }, end: 30, moves: new() { ["throw"] = new() { ["Hips"] = K((0, 0, 0, 0), (hipsAt - 3, 0, 0, 0), (hipsAt, hips, 0, 0), (30, hips, 0, 0)) } });
        var anim = Path.Combine(Path.GetDirectoryName(mesh)!, name, "throw.anim");
        var lines = File.ReadAllText(anim).Replace("\r\n", "\n").Split('\n').ToList();
        lines.Insert(2, "markers {\n    marker release 18\n}");
        File.WriteAllText(anim, string.Join('\n', lines));
        return mesh;
    }

    [Fact]
    public void AThrowNeedsWeightTheBodyFirstAndAFollowThrough()
    {
        Assert.Empty(Of(Scan(Throw("carriage_good", 0.15f, 16, 40)), "throw"));
        Assert.Contains("weight", Of(Scan(Throw("carriage_planted", 0, 16, 40)), "throw"));
        Assert.Contains("order", Of(Scan(Throw("carriage_late", 0.15f, 22, 0)), "throw"));
        Assert.Contains("follow", Of(Scan(Throw("carriage_dead", 0.15f, 16, 0)), "throw"));
    }

    [Fact]
    public void AStandingFootOffTheFloorFails()
    {
        Assert.Empty(Of(Scan(figure.With("carriage_down", new() { ["idle"] = new() { ["Spine"] = K((0, 0, 0, 0)) } }, end: 24)), "idle"));
        var up = figure.With("carriage_up", new() { ["idle"] = new() { ["Spine"] = K((0, 0, 0, 0)) } }, end: 24,
            moves: new() { ["idle"] = new() { ["Hips"] = K((0, 0, 0.05f, 0), (24, 0, 0.05f, 0)) } });
        Assert.Contains("off", Of(Scan(up), "idle"));
    }

    // Known by the spear over his shoulder (carries_high in art.cfg): held low it is lost in the body,
    // held high it is clear of it from every side, and a run doubled over fails by its back.
    [Fact]
    public void ACharacterKnownByWhatItCarriesHighIsLookedAtForIt()
    {
        var low = OutlineScan.Run(TestProject.Character("captain"), [], "idle,walk,run").Rows;
        Assert.Equal(6, low.Count);
        Assert.All(low.Where(r => r.Measure == "carry"), r => Assert.Equal("fail", r.Level));
        Assert.All(low.Where(r => r.Measure == "back"), r => Assert.Equal("pass", r.Level));

        var high = OutlineScan.Run(TestProject.Character("bearer"), [], "idle,walk,run").Rows;
        // Not his run: doubled over, he brings the spear down before him.
        Assert.All(high.Where(r => r.Measure == "carry" && r.Other != "run"), r => Assert.True(r.Level == "pass", r.Text));
        Assert.Equal("fail", high.Single(r => r.Measure == "back" && r.Other == "run").Level);
    }

    // Two shapes that are one shape are 0% apart; a wind-up that stays inside the body's own shape
    // from the front fails, one that throws the arms up doesn't.
    [Fact]
    public void AWindupInsideHisOwnShapeIsNotSeen()
    {
        float Windup(string name, float arm)
        {
            var mesh = figure.With(name, new()
            {
                ["idle"] = new() { ["Spine"] = K((0, 0, 0, 0)) },
                ["swing"] = new() { ["RightArm"] = K((0, 0, 0, 0), (8, 0, 0, -arm)), ["LeftArm"] = K((0, 0, 0, 0), (8, 0, 0, arm)) },
            });
            var anim = Path.Combine(Path.GetDirectoryName(mesh)!, name, "swing.anim");
            var lines = File.ReadAllText(anim).Replace("\r\n", "\n").Split('\n').ToList();
            lines.Insert(2, "markers {\n    marker hit 8\n}");
            File.WriteAllText(anim, string.Join('\n', lines));
            var rows = OutlineScan.Run(mesh, [mesh]).Rows;
            Assert.All(rows.Where(r => r.Measure == "kin"), r => Assert.Equal(0, r.Share));
            return rows.Where(r => r.Measure == "windup").Min(r => r.Share);
        }
        Assert.True(Windup("outline_same", 4) < OutlineLimits.WindupFail);
        Assert.True(Windup("outline_up", 80) > OutlineLimits.WindupWarn);
    }
}
