//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether an elbow folds at its joint: tubes that go over from one bone to the next at the joint, and 3 cm below it.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class FoldTests(TestGame game) : IClassFixture<TestGame>
{
    // off: m, how far below its elbow the left arm goes over.
    private List<Fold> Arm(string name, float off)
    {
        var elbow = MotionTests.Bones.First(b => b.Name == "LeftForeArm").Head.Y;
        // Its lower arm points down, as one that a person was drawn on does.
        game.Write($"assets/{name}.mesh", Regex.Replace(RigTests.Tubes((p, its) => p.X > 0f && its.Any(w => w.Bone is "LeftArm" or "LeftForeArm") && its.All(w => w.Bone is "LeftArm" or "LeftForeArm")
            ? Math.Clamp((elbow - off - p.Y) / 0.1f + 0.5f, 0f, 1f) is var low && low <= 0f ? [("LeftArm", 1f)] : low >= 1f ? [("LeftForeArm", 1f)] : [("LeftArm", 1f - low), ("LeftForeArm", low)] : its, clips: ""), "(bone LeftForeArm [^;]+;)", "$1 rot 180 0 0;"));
        return Fold.Of(game.Studio.Model(name, game.Root));
    }

    [Fact]
    public void An_elbow_that_folds_beside_its_joint_is_named_with_the_step_that_brings_it_there()
    {
        Assert.Empty(Arm("at_it", 0f));
        var one = Assert.Single(Arm("below", 0.03f));
        Assert.Equal("LeftForeArm", one.Joint);
        Assert.InRange(one.Off, -0.04f, -0.02f);
        var said = game.Call("ready", "below").Text;
        var step = Regex.Match(said, "creases\\.fold\\.LeftForeArm: LeftForeArm folds [23](\\.[0-9])? cm below its joint.*\n   to try: edit below do=\"([^\"]+)\"");
        Assert.True(step.Success, said);
        var done = game.Call("edit", "below", "picture=0", "do=" + step.Groups[2].Value);
        Assert.False(done.Failed, done.Text);
        Assert.Empty(Fold.Of(game.Studio.Model("below", game.Root)));
    }
}
