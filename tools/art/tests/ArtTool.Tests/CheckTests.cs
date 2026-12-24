//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check: faults made on purpose are found and named by their place, a sound mesh has none.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class CheckTests(TestGame game) : IClassFixture<TestGame>
{
    private string Text(params string[] words)
    {
        var answer = game.Call("check", words);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    // A box without one of its sides.
    private static string Open() => string.Join('\n', TestGame.Box().Split('\n').Where(l => !l.Contains("4 5 1 0") && !l.Contains("1 5 6 2")));

    [Fact]
    public void A_sound_mesh_has_no_fault() => Assert.StartsWith("box: nothing broken", Text("box"));

    [Fact]
    public void A_side_that_is_missing_and_one_wound_backwards_are_told_with_their_place()
    {
        game.Write("assets/open.mesh", Open());
        var open = Text("open");
        Assert.Contains("a hole", open);
        Assert.Contains("(body, ", open);
        game.Write("assets/turned.mesh", TestGame.Box(turned: 0));
        var turned = Text("turned");
        Assert.Contains("wound against each other", turned);
        Assert.Contains("near:0,1,0.5", turned);
        // The place is in the words the other calls take.
        Assert.True(new Choice(game.Studio.Model("turned", game.Root).Source, "near:0,1,0.5,0.05").Faces[0]);
    }

    [Fact]
    public void What_stands_at_the_same_place_covers_a_hole()
    {
        game.Write("assets/open.mesh", Open());
        Assert.StartsWith("open: broken", Text("open"));
        Assert.StartsWith("open: nothing broken", Text("open", "with=box"));
    }

    [Fact]
    public void Two_colours_in_one_plane_a_double_and_an_empty_face_are_faults()
    {
        var box = TestGame.Box().TrimEnd().TrimEnd('}');
        game.Write("assets/twice.mesh", box + "    f 0 1 2 gradient=green\n    f 1 5 6 2 gradient=green\n    f 0 1 1 gradient=green\n}\n");
        var text = Text("twice", "all=1");
        Assert.Contains("flicker", text);
        Assert.Contains("a face twice at one place", text);
        Assert.Contains("without an area", text);
    }

    [Fact]
    public void Since_tells_only_what_is_new()
    {
        game.Write("assets/old.mesh", Open());
        game.Git("add", "assets/old.mesh");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "open");
        Assert.StartsWith("old: nothing broken that wasn't before", Text("old", "since=HEAD"));
        game.Write("assets/old.mesh", Open().Replace("f 3 2 6 7", "f 7 6 2 3"));
        Assert.Contains("against each other", Text("old", "since=HEAD"));
    }

    [Fact]
    public void It_is_held_against_the_approved_ones_with_both_numbers()
    {
        game.Write("assets/tall.mesh", TestGame.Box(height: 4f));
        var text = Text("tall", "beside=box");
        Assert.Contains("unlike box", text);
        Assert.Contains("height 4.00 m, they 2.00 m", text);
        Assert.DoesNotContain("unlike", Text("box", "beside=box"));
    }

    [Fact]
    public void Several_are_told_in_a_few_words()
    {
        game.Write("assets/many_a.mesh", TestGame.Box());
        game.Write("assets/many_b.mesh", TestGame.Box(turned: 2));
        var text = Text("many_*");
        Assert.Contains("nothing broken: many_a", text);
        Assert.Contains("many_b: broken", text);
        Assert.True(game.Call("check", "nobody_*").Failed);
    }

    [PictureFact]
    public void A_picture_marks_the_place()
    {
        game.Write("assets/turned.mesh", TestGame.Box(turned: 0));
        using var picture = game.Picture("check", "turned", "picture=1", "size=200");
        Assert.True(picture.Width > 300);
    }
}
