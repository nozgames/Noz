using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig faces` (Score/FaceScan.cs) on the generated biped: a clip that holds still finds no face;
// a hand turned inside out (mirrored by a negative scale) is an inverted patch on that hand, seen;
// a hand squashed flat is found collapsed, and counts by what is left of it; a wrist wrung 170
// degrees caves in under a volume-keeping skin.
public class FaceScanTests(ScoreFixture figure) : IClassFixture<ScoreFixture>
{
    [Fact]
    public void AStillClipFindsNoFace()
    {
        var mesh = figure.With("faces_still", new() { ["still"] = new() { ["Spine"] = [(0, 0, 0, 0)] } });
        var rig = Rigged.Load(mesh);
        var report = FaceScan.Run(rig, ScoreClips.Load(rig));
        Assert.DoesNotContain(report.Patches, p => p.Level != "pass");
        Assert.Equal(0, report.Faces["inverted"]);
        Assert.Equal(0, report.Faces["collapsed"]);
    }

    [Fact]
    public void AHandTurnedInsideOutIsAnInvertedPatchOnThatHand()
    {
        var mesh = figure.With("faces_mirror", new() { ["mirror"] = [] }, end: 4,
            scales: new() { ["mirror"] = new() { ["LeftHand"] = [(0, 1), (1, -1), (4, -1)] } });
        var rig = Rigged.Load(mesh);
        var report = FaceScan.Run(rig, ScoreClips.Load(rig));
        var row = report.Patches.First(p => p.Part == "hand_l" && (p.Kind == "inverted" || p.Also.Any(a => a.StartsWith("inverted", StringComparison.Ordinal))));
        Assert.True(row.Seen);
        Assert.NotEqual("pass", row.Level);
        Assert.StartsWith("mirror:", row.Where);
        Assert.NotEqual("mirror:0", row.Where);
        var inverted = report.Patches.Where(p => p.Kind == "inverted" && p.Part == "hand_l").Select(p => p.Worst).DefaultIfEmpty(180).Max();
        Assert.True(inverted > 150, $"turned {inverted}");
    }

    [Fact]
    public void AHandSquashedFlatIsFoundCollapsedAndCountsByWhatIsLeft()
    {
        var mesh = figure.With("faces_flat", new() { ["flat"] = [] }, end: 4,
            scales: new() { ["flat"] = new() { ["LeftHand"] = [(0, 1), (2, 0.05f), (4, 0.05f)] } });
        var rig = Rigged.Load(mesh);
        var report = FaceScan.Run(rig, ScoreClips.Load(rig));
        Assert.True(report.Faces["collapsed"] > 0);
        var collapsed = report.Patches.Where(p => p.Kind == "collapsed" && p.Part == "hand_l").ToList();
        // A crushed face shows only what is left of it: far less than it had.
        Assert.All(collapsed, p => Assert.True(p.SeenCm2 < 0.25f * p.AreaCm2 + 1e-3f || p.AreaCm2 < 1, $"{p.SeenCm2} of {p.AreaCm2}"));
    }

    [Fact]
    public void AWristWrungAroundCavesInUnderAVolumeKeepingSkin()
    {
        var mesh = figure.With("faces_wrung", new() { ["wrung"] = new() { ["LeftHand"] = [(0, 0, 0, 0), (4, 0, 170, 0)] } }, end: 4);
        var rig = Rigged.Load(mesh);
        var report = FaceScan.Run(rig, ScoreClips.Load(rig));
        Assert.Contains(report.Patches, p => p.Part is "hand_l" or "forearm_l" && (p.Kind == "caved" || p.Also.Any(a => a.StartsWith("caved", StringComparison.Ordinal))));
        // Still, the same clip without the turn caves nothing.
        var still = figure.With("faces_unwrung", new() { ["still"] = new() { ["LeftHand"] = [(0, 0, 0, 0)] } });
        var stillRig = Rigged.Load(still);
        Assert.Equal(0, FaceScan.Run(stillRig, ScoreClips.Load(stillRig)).Faces["caved"]);
    }
}
