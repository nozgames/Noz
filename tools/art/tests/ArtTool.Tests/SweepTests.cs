//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look bend=<bone>:45,90 along=<the bone above>: one joint farther and farther, the other as the clips turn it then.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SweepTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    // The upper arm goes up by 100 degrees, and the bone it hangs from by 30 with it, evenly.
    private string New(bool clips = true)
    {
        var name = $"swept_{_next++}";
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: clips ? $"    clip up \"{name}/up.anim\"\n" : ""));
        if (clips) game.Write($"assets/{name}/up.anim", MotionTests.Clip("fps=30 end=60", ("LeftForeArm", "r 0 0 0 0; r 60 -70 0 0"), ("LeftArm", "r 0 0 0 0; r 60 -30 0 0")));
        return name;
    }

    private static float Turned(string text, int angle) =>
        float.Parse(System.Text.RegularExpressions.Regex.Match(text, $@"^{angle} degrees: LeftArm turned (\d+)", System.Text.RegularExpressions.RegexOptions.Multiline).Groups[1].Value);

    [PictureFact]
    public void The_bone_above_goes_as_far_as_the_clips_turn_it()
    {
        var said = game.Call("look", New(), "bend=LeftForeArm:20,50,80,170", "along=LeftArm", "size=120");
        Assert.False(said.Failed, said.Text);
        Assert.Single(said.Pictures);
        Assert.Contains("as in its clips", said.Text);
        Assert.InRange(Turned(said.Text, 50), 8f, 22f);
        Assert.InRange(Turned(said.Text, 80), 18f, 30f);
        Assert.True(Turned(said.Text, 20) < Turned(said.Text, 50) && Turned(said.Text, 50) < Turned(said.Text, 80));
        Assert.Contains("170 degrees: LeftArm turned 30; NO CLIP brings LeftForeArm there", said.Text);
    }

    [PictureFact]
    public void Angles_alone_need_no_other_bone_and_no_clip()
    {
        var name = New(clips: false);
        var said = game.Call("look", name, "bend=LeftForeArm:45,90:ahead", "size=120");
        Assert.False(said.Failed, said.Text);
        Assert.Single(said.Pictures);
        Assert.Contains("not known, it has no clips", game.Call("look", name, "bend=LeftForeArm:45:ahead", "along=LeftArm", "size=120").Text);
    }

    [Theory]
    [InlineData("along=LeftArm", "", "goes with `bend`")]
    [InlineData("bend=LeftForeArm:45,90", "along=RightArm", "does not hang from")]
    [InlineData("bend=LeftForeArm:45,90", "along=Wing", "has no bone `Wing`")]
    [InlineData("bend=LeftForeArm:45,190", "", "half turn")]
    [InlineData("bend=LeftForeArm:45,90:sideways", "", "is no way")]
    public void What_can_not_be_is_told(string one, string two, string why)
    {
        var said = game.Call("look", [New(), one, .. two.Length > 0 ? new[] { two } : []]);
        Assert.True(said.Failed);
        Assert.Contains(why, said.Text);
    }
}
