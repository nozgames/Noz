using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig twist` (Score/TwistScan.cs) on the generated biped: a forearm rolled by a known angle reads
// that angle, signed, at that joint and in its chain's total; the skin's roll per radius is the
// roll over the weight band; a roll that jumps in one frame is a flip; a still clip passes.
public class TwistScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static TwistChain Chain(TwistReport report, string name) => report.Chains.Single(c => c.Name == name);

    [Theory]
    [InlineData(40f)]
    [InlineData(-75f)]
    public void AForearmRolledByAKnownAngleReadsThatAngle(float roll)
    {
        var mesh = figure.With($"twist{(int)roll}", new()
        {
            ["roll"] = new() { ["LeftForeArm"] = [(0, 0, 0, 0), (10, 0, roll, 0)] },
        });
        var rig = Rigged.Load(mesh);
        var report = TwistScan.Run(rig, ScoreClips.Load(rig));
        var arm = Chain(report, "arm_l");
        var forearm = arm.Joints.Single(j => j.Name == "LeftForeArm");
        Assert.Equal(roll, forearm.Fast, 0.5f);
        Assert.Equal("roll:10", forearm.FastAt);
        Assert.Equal(roll, arm.Total, 0.5f);
        Assert.All(arm.Joints.Where(j => j.Name != "LeftForeArm"), j => Assert.True(MathF.Abs(j.Fast) < 0.5f, $"{j.Name} {j.Fast}"));
        // The skin's roll per radius: at most the roll over the steepest weight band, and not far under it.
        Assert.InRange(arm.Density, 0.5f * MathF.Abs(roll) / forearm.Band, 1.01f * MathF.Abs(roll) / forearm.Band);
        // Over the warn limit at one joint it warns; it fails only on the skin's roll per radius, a flip,
        // or what the forearm and the hand hold together.
        Assert.Equal(MathF.Abs(roll) > TwistLimits.FastWarn || arm.Density > TwistLimits.DensityWarn, arm.Level != "pass");
        Assert.Equal("pass", Chain(report, "arm_r").Level);
    }

    // The forearm turned 52 and the hand 91 at once, each under its own limit's fail and spread too thin on the skin to read there. The other
    // arm turns 83 in all and passes.
    [Fact]
    public void AForearmHeldTurnedPastItsElbowFails()
    {
        var mesh = figure.With("below", new()
        {
            ["below"] = new()
            {
                ["RightForeArm"] = [(0, 0, 52, 0), (20, 0, 52, 0)], ["RightHand"] = [(0, 0, 91, 0), (20, 0, 91, 0)],
                ["LeftForeArm"] = [(0, 0, 42, 0), (20, 0, 42, 0)], ["LeftHand"] = [(0, 0, 41, 0), (20, 0, 41, 0)],
            },
        });
        var rig = Rigged.Load(mesh);
        var report = TwistScan.Run(rig, ScoreClips.Load(rig));
        var bad = Chain(report, "arm_r");
        Assert.Equal(143, bad.Below, 0.5f);
        Assert.Equal("fail", bad.Level);
        Assert.Contains("below the elbow", bad.Fault);
        var good = Chain(report, "arm_l");
        Assert.Equal(83, good.Below, 0.5f);
        Assert.DoesNotContain("below the elbow", good.Fault);
    }

    [Fact]
    public void ARollThatJumpsInOneFrameIsAFlip()
    {
        var mesh = figure.With("flip", new()
        {
            ["flip"] = new() { ["RightHand"] = [(0, 0, 0, 0), (4, 0, 20, 0), (5, 0, -50, 0), (10, 0, -55, 0)] },
        });
        var rig = Rigged.Load(mesh);
        var arm = Chain(TwistScan.Run(rig, ScoreClips.Load(rig)), "arm_r");
        var flip = Assert.Single(arm.Flips);
        Assert.True(flip.IsFlip);
        Assert.Equal("RightHand", flip.Joint);
        Assert.Equal("flip:4-5", flip.Where);
        Assert.Equal(-70, flip.Roll, 0.5f);
        Assert.Equal("fail", arm.Level);
    }

    [Fact]
    public void AStillClipPasses()
    {
        var mesh = figure.With("still", new() { ["still"] = new() { ["Spine"] = [(0, 0, 0, 0)] } });
        var rig = Rigged.Load(mesh);
        var report = TwistScan.Run(rig, ScoreClips.Load(rig));
        Assert.All(report.Chains, c => Assert.Equal("pass", c.Level));
        Assert.All(report.Chains, c => Assert.True(MathF.Abs(c.Total) < 0.01f));
    }

    // A wrist bent near 90 degrees one way or the other, with no roll: a bend is swing, never read as
    // roll. (A key turning 60 about X and then 60 about Z does read 37: the shortest swing to that
    // direction leaves that much wring about the bone, and the skin wrings with it.)
    [Theory]
    [InlineData(85, 0)]
    [InlineData(0, 85)]
    [InlineData(-85, 0)]
    public void AWristBentNear90IsNotReadAsRoll(float x, float z)
    {
        var mesh = figure.With($"twist_bend_{x}_{z}", new() { ["bend"] = new() { ["LeftHand"] = [(0, 0, 0, 0), (10, x, 0, z)] } });
        var rig = Rigged.Load(mesh);
        var report = TwistScan.Run(rig, ScoreClips.Load(rig));
        var hand = Chain(report, "arm_l").Joints.Single(j => j.Name == "LeftHand");
        Assert.True(MathF.Abs(hand.Fast) < 3, $"LeftHand reads {hand.Fast} deg of roll from a bend of {x}, {z}");
    }
}
