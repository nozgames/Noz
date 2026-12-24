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

    // Put together from props, with no face of its own: the whole is looked at, a prop's fault told as the prop's.
    [Fact]
    public void A_mesh_of_props_alone_is_looked_at_as_the_whole()
    {
        game.Write("assets/cart/bed.mesh", TestGame.Box());
        game.Write("assets/cart/wheel.mesh", Open());
        game.Write("assets/cart/cart.mesh", TestGame.Cart());
        var text = Text("cart");
        Assert.StartsWith("cart: broken", text);
        Assert.Contains("prop near, wheel.mesh", text);
        Assert.Contains("prop far, wheel.mesh", text);
        Assert.DoesNotContain("prop bed", text);
        // Where it is held, and turned as it is held: the far one's open side is on the other side.
        var model = game.Studio.Model("cart", game.Root);
        var found = Faults.Find(model, [], []).Where(f => f.Fault).ToArray();
        Assert.All(found, f => Assert.InRange(MathF.Abs(f.At.X), 1.4f, 2.6f));
        Assert.InRange(new Choice(model.Whole, "far").Count, 1, 6);
        Assert.Contains("5.00 wide", Look.Describe(model, "cart", true));
        Assert.Contains("14 faces", Look.Describe(model, "cart", true));
    }

    [Fact]
    public void What_has_no_face_is_an_error_and_never_sound()
    {
        game.Write("assets/bare.mesh", "version 1\npalette paint\nbones {\n    bone root { head 0 0 0; length 1 }\n}\n");
        var bare = game.Call("check", "bare");
        Assert.True(bare.Failed);
        Assert.Contains("nothing was looked at", bare.Text);
        var both = Text("bare", "box");
        Assert.Contains("bare: NOT LOOKED AT", both);
        Assert.Contains("nothing broken: box", both);
        Assert.DoesNotContain("bare", both[both.IndexOf("nothing broken", StringComparison.Ordinal)..]);
    }

    // A prop changed since: the whole of then has the prop of then.
    [Fact]
    public void Since_sees_the_props_as_they_were()
    {
        game.Write("assets/wagon/bed.mesh", TestGame.Box());
        game.Write("assets/wagon/wheel.mesh", TestGame.Box());
        game.Write("assets/wagon/wagon.mesh", TestGame.Cart());
        game.Git("add", "assets/wagon");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "wagon");
        Assert.Contains("no difference", game.Call("compare", "wagon").Text);
        game.Write("assets/wagon/wheel.mesh", Open());
        var text = Text("wagon", "since=HEAD");
        Assert.StartsWith("wagon: broken", text);
        Assert.Contains("prop near, wheel.mesh", text);
        Assert.Contains("props near, far: faces 6 -> 4", game.Call("compare", "wagon", "words=1").Text);
        game.Write("assets/wagon/wagon.mesh", TestGame.Cart().Replace("position 2 0 0", "position 2 0.5 0"));
        Assert.Contains("prop near: held elsewhere: 2,0,2 -> 2,0.5,2", game.Call("compare", "wagon", "words=1").Text);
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
