using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig arms` (Score/ArmShapeScan.cs): an arm like a hose fails, one with a point at its elbow and a slim
// one pass; an elbow that folds the way it was made is on its hinge, one that bends sideways is off it.
public class ArmShapeScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static List<ArmShape> Scan(string mesh)
    {
        var rig = Rigged.Load(mesh);
        return ArmShapeScan.Run(rig, ScoreClips.Load(rig));
    }

    [Fact]
    public void AnElbowBentSidewaysIsOffItsHinge()
    {
        static Dictionary<string, (int, float, float, float)[]> Bend(float x, float z) => new() { ["LeftForeArm"] = [(0, x, 0, z), (10, x, 0, z)], ["RightForeArm"] = [(0, 70, 0, 0), (10, 70, 0, 0)] };
        var arms = Scan(figure.With("hinge", new() { ["fold"] = Bend(70, 0), ["sideways"] = Bend(0, 70), ["again"] = Bend(0, 70) }));
        ArmShape left = arms.Single(a => a.Side == "Left"), right = arms.Single(a => a.Side == "Right");
        Assert.InRange(left.Clips.Single(c => c.Name == "fold").Off, 0f, 10f);
        Assert.InRange(left.Clips.Single(c => c.Name == "sideways").Off, 60f, 90f);
        Assert.Equal("fail", left.Level);
        Assert.InRange(right.Off, 0f, 10f);
        Assert.Equal("pass", right.Level);
    }

    [Theory]
    [InlineData(0.20f, 0.98f, 40f, 52f, "fail")]    // a thick arm that bends off its hinge, only tapers and has no elbow
    [InlineData(0.18f, 0.98f, 45f, 18f, "fail")]    // on its hinge, and still a hose
    [InlineData(0.20f, 1.05f, 60f, 52f, "fail")]    // the right shape bent the wrong way
    [InlineData(0.20f, 1.05f, 40f, 0f, "fail")]     // bent the right way without a point
    [InlineData(0.20f, 1.05f, 60f, 0f, "pass")]
    [InlineData(0.12f, 0.95f, 30f, 9f, "pass")]     // slim, read by its bend alone
    public void AHoseFailsAndASlimArmDoesNot(float slim, float swell, float corner, float off, string level)
    {
        var row = new ArmShape { Side = "Right", Slim = slim, Swell = swell, Corner = corner, Sharp = 1f };
        for (var i = 0; i < 3; i++) row.Clips.Add(new ArmShapeClip { Name = $"clip{i}", Bend = 60f, Off = off, Read = 60, Frames = 60 });
        ArmShapeScan.Judge(row);
        Assert.Equal(level == "fail", row.Level == "fail");
    }
}
