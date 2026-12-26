//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  edit try=: the steps with several values, none of them kept, each held against the mesh as it is now.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class TryTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string New()
    {
        var name = $"tried_{_next++}";
        game.Write($"assets/{name}.mesh", RigTests.Tubes(clips: $"    clip bent \"{name}/bent.anim\"\n"));
        game.Write($"assets/{name}/bent.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -80 0 0; r 30 0 0 0")));
        return name;
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(game.Root, "assets", name + ".mesh"));

    [Fact]
    public void Each_value_is_told_against_now_and_nothing_is_kept()
    {
        var name = New();
        var file = Read(name);
        var said = game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=1", "try=smooth=1|9");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("nothing of it is written", said.Text);
        Assert.Contains("1. smooth=1: rig ", said.Text);
        Assert.Contains("2. smooth=9: rig ", said.Text);
        Assert.Equal(file, Read(name));
        Assert.Null(game.Studio.Drafts.Of(Path.Combine(game.Root, "assets", name + ".mesh")).Unsaved);

        // The call it names does what the row said.
        var at = said.Text.IndexOf("do=\"", StringComparison.Ordinal) + 4;
        var step = said.Text[at..said.Text.IndexOf('"', at)];
        Assert.StartsWith("weights bone:LeftForeArm smooth=", step);
        Assert.False(game.Call("edit", name, "picture=0", $"do={step}").Failed);
    }

    [Fact]
    public void A_place_the_step_names_can_be_tried_as_well()
    {
        var name = New();
        var said = game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm x<0.6 smooth=2", "try=1:x<0.6|0.5");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("1. x<0.6: rig ", said.Text);
        Assert.Contains("2. x<0.5: rig ", said.Text);
        Assert.Contains("write it there with one value", game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=2", "try=y<=1|2").Text);
        Assert.Contains("no place in what a step names", game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=2", "try=4|7").Text);
    }

    [Fact]
    public void Several_patterns_list_together()
    {
        var (one, other) = (New(), New());
        var said = game.Call("list", $"{one[..^1]}*,{other}").Text;
        Assert.Contains(one, said);
        Assert.Contains(other, said);
        Assert.Contains("is called `nobody_*`", game.Call("list", $"{one},nobody_*").Text);
    }

    [Fact]
    public void A_clip_is_held_against_the_same_on_another_mesh()
    {
        var (one, other) = (New(), New());
        var said = game.Call("check", $"{one}:*", $"since={other}").Text;
        Assert.DoesNotContain("no revision", said);
        Assert.DoesNotContain("NOT LOOKED AT", said);
        Assert.Contains($"{one}:bent", said);
    }

    [Fact]
    public void It_stands_on_the_draft_and_a_value_that_fails_takes_no_other_along()
    {
        var name = New();
        Assert.False(game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=2").Failed);
        var path = Path.Combine(game.Root, "assets", name + ".mesh");
        var draft = game.Studio.Drafts.Of(path).Unsaved;
        var said = game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm to=LeftForeArm", "try=to=NoSuchBone|LeftForeArm");
        Assert.False(said.Failed, said.Text);
        Assert.Contains("1. to=NoSuchBone: can't be done", said.Text);
        Assert.Contains("2. to=LeftForeArm: rig ", said.Text);
        Assert.Equal(draft, game.Studio.Drafts.Of(path).Unsaved);
        Assert.DoesNotContain("nothing to undo", game.Call("edit", name, "picture=0", "undo=1").Text);
    }

    // They are worked out side by side, each from what is known of the mesh and of the others.
    [Fact]
    public void A_value_says_among_others_what_it_says_alone()
    {
        var name = New();
        string Row(string values, string value)
        {
            Kept.Clear();
            game.Studio.Forget(0);
            var said = game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=1", $"try=smooth={values}").Text;
            return said[(said.IndexOf($"smooth={value}: ", StringComparison.Ordinal))..].Split("\n")[0];
        }
        foreach (var value in new[] { "1", "4", "9" }) Assert.Equal(Row(value, value), Row("1|4|9", value));
    }

    [Fact]
    public void Two_options_are_their_product_and_a_number_names_the_step()
    {
        var name = New();
        var both = game.Call("edit", name, "picture=0", "do=weights bone:LeftForeArm smooth=1", "try=smooth=1|9 share=.5|1");
        Assert.Contains("4. smooth=9 share=1:", both.Text);
        string[] two = ["do=weights bone:LeftForeArm smooth=1", "do=weights bone:LeftArm smooth=1"];
        Assert.Contains("do=\"weights bone:LeftForeArm smooth=1; weights bone:LeftArm smooth=9\"", game.Call("edit", [name, "picture=0", .. two, "try=2:smooth=9"]).Text);
        Assert.Contains("do=\"weights bone:LeftForeArm smooth=9; weights bone:LeftArm smooth=9\"", game.Call("edit", [name, "picture=0", .. two, "try=smooth=9"]).Text);
    }

    // A rim of a strap that is torn off by a bone it doesn't belong to: in the test poses alone, for the mesh plays no clip.
    [Fact]
    public void What_a_value_newly_breaks_is_told_and_the_one_that_breaks_least_is_named()
    {
        game.Write("assets/strapped.mesh", RigTests.Strap((_, _) => "Hips"));
        var said = game.Call("edit", "strapped", "picture=0", "do=weights vertices:139 to=Hips", "try=to=LeftHand|Spine").Text;
        var rows = said.Split('\n');
        var first = Array.FindIndex(rows, r => r.StartsWith("1. to=LeftHand", StringComparison.Ordinal));
        Assert.StartsWith("! newly broken: ", rows[first + 1]);
        Assert.Contains("in poses frame ", rows[first + 1]);
        Assert.Contains("to take one, here to=Spine", said);
    }

    [Theory]
    [InlineData("try=smooth=1|2|3|4|5|6|7|8|9", "8 at most")]
    [InlineData("try=smooth", "no option with its values")]
    [InlineData("try=3:smooth=1|2", "there is no step 3")]
    public void What_can_not_be_tried_is_said(string tried, string why)
    {
        var said = game.Call("edit", New(), "picture=0", "do=weights bone:LeftForeArm smooth=1", tried);
        Assert.True(said.Failed);
        Assert.Contains(why, said.Text);
    }

    [PictureFact]
    public void A_picture_has_a_row_a_value()
    {
        var name = New();
        var said = game.Call("edit", name, "do=weights bone:LeftForeArm smooth=1", "try=smooth=1|9", "size=160", "shots=bent:15 front34; bent:15 back34");
        Assert.False(said.Failed, said.Text);
        using var three = SixLabors.ImageSharp.Image.Load(Assert.Single(said.Pictures));
        using var two = SixLabors.ImageSharp.Image.Load(Assert.Single(game.Call("edit", name, "do=weights bone:LeftForeArm smooth=1", "try=smooth=9", "size=160", "shots=bent:15 front34; bent:15 back34").Pictures));
        Assert.True(three.Height > two.Height + 100);
        Assert.Single(game.Call("edit", name, "do=weights bone:LeftForeArm smooth=1", "try=smooth=1|9", "size=160").Pictures);
    }
}
