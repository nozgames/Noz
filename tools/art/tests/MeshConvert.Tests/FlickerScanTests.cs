using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig flicker` (Score/FlickerScan.cs) on the generated biped: the spine jerked 6 cm forward and
// back every other frame tumbles the faces round the hips and the spine against the
// faces round them, out and back: a flick, found where it happens; the spine turned slowly and smoothly bends
// the same faces together with their neighbours: nothing.
public class FlickerScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    private static FlickerReport Flicker(string mesh)
    {
        var rig = Rigged.Load(mesh);
        return FlickerScan.Run(rig, ScoreClips.Load(rig));
    }

    [Fact]
    public void ASpineJerkedBackAndForthFlickersBetweenTheHipsAndTheSpine()
    {
        var keys = Enumerable.Range(0, 13).Select(f => (f, 0f, 0f, f % 4 == 2 ? 0.06f : 0f)).ToArray();
        var mesh = figure.With("flicker_jerk", new() { ["jerk"] = new() { ["Hips"] = [(0, 0, 0, 0)] } }, end: 12,
            moves: new() { ["jerk"] = new() { ["Spine"] = keys } });
        var report = Flicker(mesh);
        Assert.NotEmpty(report.Patches);
        var worst = report.Patches[0];
        Assert.StartsWith("jerk:", worst.Where);
        Assert.True(worst.Swing >= FlickerLimits.Swing, $"{worst.Swing}");
        Assert.All(report.Patches, p => Assert.DoesNotMatch("Head|Hand|Foot|Arm", p.Bone));
    }

    [Fact]
    public void ASpineTurnedSlowlyAndSmoothlyDoesNot()
    {
        var mesh = figure.With("flicker_smooth", new() { ["bend"] = new() { ["Spine"] = [(0, 0, 0, 0), (24, 25, 0, 0)] } }, end: 24);
        Assert.Empty(Flicker(mesh).Patches);
    }
}
