//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The twist test (Twists): how far a joint is turned goes by the clips; what shears there is told by `check` and `ready`, what the
//  approved ones have too is not; and the quick check says that it left it out.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class TwistTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public TwistTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/sound.mesh"))) return;
        const string clips = "    clip quarter \"quarter.anim\"\n";
        game.Write("assets/quarter.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 0 80 0; r 30 0 0 0")));
        // So far that half and half leaves less than a third of the elbow's width.
        const string far = "    clip far \"far.anim\"\n";
        game.Write("assets/far.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 0 110 0; r 30 0 0 0")));
        game.Write("assets/sound.mesh", RigTests.Tubes(clips: clips));
        // Half and half over 9 cm to either side of the elbow, and from there to nothing within one row.
        (string, float)[]? Soft(System.Numerics.Vector3 p, (string, float)[] sound) => p.X > 0.1f && MathF.Abs(p.Y - 1.2f) < 0.09f ? [("LeftArm", 0.5f), ("LeftForeArm", 0.5f)] : null;
        game.Write("assets/soft.mesh", RigTests.Tubes(Soft, clips: far));
        game.Write("assets/soft_too.mesh", RigTests.Tubes(Soft, clips: far));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "arms");
    }

    [Fact]
    public void A_joint_is_turned_a_third_further_than_its_clips_both_ways()
    {
        var model = _game.Studio.Model("sound", _game.Root);
        var take = Twists.Of(_game.Studio.Game, model)!;
        string[] names = [.. Enumerable.Range(0, (int)(take.Last / TestPoses.Step) + 1).Select(i => Twists.Name(_game.Studio.Game, model, i * TestPoses.Step))];
        Assert.Equal("at rest", names[0]);
        Assert.Contains(names, n => n.StartsWith("ForeArm turned 10", StringComparison.Ordinal));
        Assert.Contains(names, n => n.StartsWith("ForeArm turned -10", StringComparison.Ordinal));
        // One no clip turns is turned somewhat all the same.
        Assert.Contains("Foot turned 20", names);
        Assert.False(_game.Call("look", "sound", "clip=twists").Failed);
    }

    [Fact]
    public void What_shears_is_told_and_what_the_approved_ones_have_too_is_not()
    {
        Assert.DoesNotContain("in the twist test", _game.Call("check", "sound").Text);
        var said = _game.Call("check", "soft").Text;
        Assert.Contains("fails the twist test", said.Split('\n')[0]);
        Assert.Contains("LeftForeArm in the twist test", said);
        _game.Write("art.cfg", "[approved]\narms = soft_too\n");
        try { Assert.DoesNotContain("LeftForeArm in the twist test", _game.Call("check", "soft", "beside=soft_too").Text); }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }

    [Fact]
    public void Of_several_it_is_told_too_and_named_where_it_is_left_out()
    {
        var several = _game.Call("check", "mesh=sound,soft");
        Assert.Equal(1, several.Code);
        Assert.Matches("soft: [^\n]*fails the twist test", several.Text);
        var rest = _game.Call("check", "sound", "poses=0").Text;
        Assert.DoesNotContain("nothing broken", rest);
        Assert.Matches("NOT LOOKED AT: [^\n]*the twist test", rest);
    }

    [Fact]
    public void The_quick_check_names_it_as_left_out()
    {
        Assert.False(_game.Call("edit", "sound", "picture=false", "do=move faces:0-1 by=0.001").Failed);
        Assert.Matches("NOT LOOKED AT: [^\n]*the twist test", _game.Call("check", "sound", "changed=true").Text);
    }
}
