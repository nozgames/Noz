//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  since= of `check` and `rig` against a mesh file that lies anywhere, both in the same poses, and poses by their names.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class SinceTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    // Faces at the elbow have corners of their own that stay with the bone above: it opens when it bends, and only then.
    private static string Torn(string clips) => RigTests.Tubes(own: p => p.X > 0.1f && p.Y is > 1.1f and < 1.24f && p.Z > 0f, clips: clips);
    private static string Sound(string clips) => RigTests.Tubes(clips: clips);

    private string New(Func<string, string> mesh)
    {
        var name = $"since_{_next++}";
        game.Write($"assets/{name}.mesh", mesh($"    clip bent \"{name}/bent.anim\"\n    clip still \"{name}/still.anim\"\n"));
        game.Write($"assets/{name}/bent.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -100 0 0; r 30 0 0 0")));
        game.Write($"assets/{name}/still.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 30 0 0 0")));
        return name;
    }

    // As a copy of before lies about: outside of the game, and without a clip.
    private static string Outside(string mesh)
    {
        var folder = Directory.CreateTempSubdirectory("noz-since-");
        var path = Path.Combine(folder.FullName, "before.mesh");
        File.WriteAllText(path, mesh);
        return path;
    }

    [Fact]
    public void An_old_hole_in_a_pose_is_none_of_ones_own_against_a_file_that_lies_anywhere()
    {
        var name = New(Torn);
        Assert.Contains("a hole", game.Call("check", name).Text);
        var (same, sound) = (Outside(Torn("")), Outside(Sound("")));
        try
        {
            var held = game.Call("check", name, $"since={same}");
            Assert.False(held.Failed, held.Text);
            Assert.DoesNotContain("1. a hole", held.Text);
            Assert.Contains("1. a hole", game.Call("check", name, $"since={sound}").Text);
        }
        finally { foreach (var path in new[] { same, sound }) Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    // The poses every body is bent into are in no mesh's list of clips: the older one is looked at in them all the same.
    [Theory]
    [InlineData("poses")]
    [InlineData("twists")]
    public void An_old_hole_in_a_test_pose_is_none_of_ones_own(string clip)
    {
        var name = New(Torn);
        Assert.Contains("a hole", game.Call("check", name, "clip=" + clip).Text);
        var (same, sound) = (Outside(Torn("")), Outside(Sound("")));
        try
        {
            Assert.DoesNotContain("1. a hole", game.Call("check", name, $"since={same}", "clip=" + clip).Text);
            Assert.Contains("1. a hole", game.Call("check", name, $"since={sound}", "clip=" + clip).Text);
        }
        finally { foreach (var path in new[] { same, sound }) Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    // The older mesh is asked in the very frame in which a fault is told, wherever its own places are told.
    [Fact]
    public void What_the_older_one_shows_in_the_same_frame_is_not_new()
    {
        game.Write("assets/since/dip.anim", MotionTests.Clip("fps=30 end=40", ("LeftHand", "t 0 0 0 0; t 10 0 0 0; t 11 -0.03 0 -0.05; t 29 -0.03 0 -0.05; t 30 0 0 0; t 40 0 0 0")));
        const string Clips = "    clip dip \"since/dip.anim\"\n";
        game.Write("assets/since_notch.mesh", RigTests.Strap((i, j) => i == 2 && j == 4 ? "LeftHand" : "Hips", Clips));
        game.Write("assets/since_even.mesh", RigTests.Strap((i, _) => i == 2 ? "LeftHand" : "Hips", Clips));
        var (notch, even) = (game.Studio.Model("since_notch", game.Root), game.Studio.Model("since_even", game.Root));
        var found = Under.In(game.Studio.Game, notch, [], ["dip"]).First(f => f.Clip == "dip");
        Assert.True(Under.Stood(game.Studio.Game, notch, notch, found, []));
        Assert.False(Under.Stood(game.Studio.Game, even, notch, found, []));
    }

    // So many boxes beside each other, each without its lid.
    internal static string Open(int count)
    {
        var (vertices, faces) = ("", "");
        for (var n = 0; n < count; n++)
        {
            foreach (var z in new[] { 0.5f, -0.5f })
                foreach (var (x, y) in new[] { (0f, 0f), (1f, 0f), (1f, 2f), (0f, 2f) }) vertices += FormattableString.Invariant($"    v {x + n * 2f} {y} {z}\n");
            foreach (var side in TestGame.Sides.Where((_, i) => i != 3)) faces += $"    f {string.Join(' ', side.Select(c => c + n * 8))} gradient=green\n";
        }
        return "version 1\npalette paint\nvertices {\n" + vertices + "}\nfaces part=body {\n" + faces + "}\n";
    }

    [Fact]
    public void Of_several_the_rest_is_counted_with_the_call_that_names_it()
    {
        game.Write("assets/open_five.mesh", Open(5));
        game.Write("assets/open_one.mesh", Open(1));
        Assert.Matches(@"and 2 more, smaller \(check (mesh=)?open_five all=true\)", game.Call("check", "open_five", "open_one", "picture=0").Text);
    }

    [Fact]
    public void Rig_is_held_against_a_file_in_todays_clips()
    {
        var name = New(Sound);
        var before = Outside(Sound(""));
        try
        {
            var same = game.Call("rig", name, $"since={before}", "picture=false");
            Assert.False(same.Failed, same.Text);
            Assert.Contains("nothing past the limits that wasn't at", same.Text);
            Assert.False(game.Call("edit", name, "picture=0", "do=weights x>0.1 y<1.19 y>0.9 to=LeftForeArm", "do=weights x>0.1 y>1.19 to=LeftArm").Failed);
            Assert.Contains("past the limits in", game.Call("rig", name, $"since={before}", "picture=false").Text);
        }
        finally { Directory.Delete(Path.GetDirectoryName(before)!, true); }
    }

    [Fact]
    public void Poses_by_name_are_the_ones_looked_at()
    {
        var name = New(Torn);
        Assert.Contains("a hole", game.Call("check", name, "poses=bent:15").Text);
        Assert.DoesNotContain("a hole", game.Call("check", name, "poses=still:0,15; bent:0").Text);
        Assert.Contains("3 poses of 2 clips", game.Call("check", name, "poses=still:0,15; bent:0").Text);
        Assert.Contains("1 poses looked at", game.Call("rig", name, "poses=bent:15", "picture=false").Text);
        foreach (var (poses, why) in new[] { ("bent", "is no clip:frame"), ("bent:99", "ends at frame 30"), ("jump:3", "has no clip `jump`") })
        {
            var said = game.Call("check", name, "poses=" + poses);
            Assert.Contains(why, said.Text);
        }
    }

    [Fact]
    public void A_mesh_and_a_revision_that_are_not_there_are_told()
    {
        var name = New(Sound);
        Assert.Contains("no-such.mesh", game.Call("rig", name, "since=D:/nowhere/no-such.mesh", "picture=false").Text);
        Assert.True(game.Call("rig", name, "since=nothing_of_that_name", "picture=false").Failed);
    }
}
