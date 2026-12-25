//
//  `rig tune` and the poses marked hard (AutoRig/RigTune.cs): the figure with its arm joints at the
//  armpit, tuned at the arm with the raised-arm poses and a few hard ones. Every try reads the hard
//  poses; with a tolerance no setting can meet (any hard pose's score must rise 50 points),
//  `--hard guard` refuses what helps and says it is the hard poses, `--hard report` keeps it and
//  says so on its line and in a note; with the default tolerances both say the same of each try.
//

using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class RigTuneHardTests(ShoulderFixture figure) : IClassFixture<ShoulderFixture>
{
    private const string Poses = """
        version 1
        pose rest
        pose arms_overhead {
            turn LeftShoulder 0 0 1 25
            turn RightShoulder 0 0 1 -25
            aim LeftArm 0.3 1 0
            aim RightArm -0.3 1 0
        }
        pose t_pose {
            aim LeftArm 1 0 0
            aim RightArm -1 0 0
        }
        pose overhead_hard hard=#true {
            aim LeftArm 0.3 1 0
            aim RightArm -0.3 1 0
        }
        pose arms_across_hard hard=#true {
            aim LeftArm -1 0 0.4
            aim RightArm 1 0 0.4
        }
        """;

    private TuneResult Tune(string hard, float drop)
    {
        var file = TestPaths.Scratch("hard_poses.kdl");
        File.WriteAllText(file, Poses);
        return RigTune.Run(new TuneOptions
        {
            Mesh = ShoulderFixture.Copy(figure.Low, $"figure_hard_{hard}_{(int)drop}"), Joints = ["LeftArm"], Knobs = ["place"], Poses = PoseSet.Load(file), Clips = false,
            Seconds = 600, Hard = hard, HardScoreDrop = drop,
        });
    }

    [Fact]
    public void AHardPoseMadeWorseIsRefusedUnlessOnlyReported()
    {
        // The tuning starts from 0.5 off: the hard poses' scores may not fall below theirs + 50.
        var reporting = Task.Run(() => Tune("report", -50));
        var guard = Tune("guard", -50);
        var report = reporting.Result;
        Assert.All(report.Tries, t => Assert.True(t.Numbers.HardCost > 0, $"{t.Value}: no reading in the hard poses"));
        Assert.Contains(report.Notes, n => n.Contains("overhead_hard, arms_across_hard", StringComparison.Ordinal));
        var kept = report.Tries.First(t => t.Kept);
        Assert.NotNull(kept.Hard);
        Assert.Contains(report.Notes, n => n.StartsWith($"KEPT LeftArm place {kept.Value}", StringComparison.Ordinal) && n.Contains("--hard report", StringComparison.Ordinal));
        var refused = guard.Tries.First(t => t.Value == kept.Value);
        Assert.False(refused.Kept);
        Assert.StartsWith("refused", refused.Verdict);
        Assert.Contains("in the poses marked hard (overhead_hard, arms_across_hard)", refused.Verdict);
        Assert.DoesNotContain(guard.Tries, t => t.Kept);
    }
}
