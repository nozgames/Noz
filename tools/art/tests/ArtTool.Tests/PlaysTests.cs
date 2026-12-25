using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

// art.cfg [plays]: two that stand on one body and share its clips, of which some are one's own.
public sealed class PlaysTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public PlaysTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/ann.mesh"))) return;
        string[] clips = ["walk", "wave_slow", "wave_fast", "hop"];
        game.Write("assets/both.mesh", RigTests.Tubes(clips: string.Concat(clips.Select(c => $"    clip {c} \"both/{c}.anim\"\n"))));
        foreach (var clip in clips) game.Write($"assets/both/{clip}.anim", MotionTests.Clip("fps=30 end=10", ("Head", "r 0 0 0 0; r 10 0 20 0")));
        // The same figure on the other's bones; bob's own file has one more clip.
        static string Child(string clips) => "version 1\nparent \"both.mesh\"\n" + System.Text.RegularExpressions.Regex.Replace(RigTests.Tubes(clips: ""), @"^version 1\n|(?ms)^bones \{\n.*?^\}\n|^clips \{\n\}\n", "") + clips;
        game.Write("assets/ann.mesh", Child(""));
        game.Write("assets/bob.mesh", Child("clips {\n    clip nod \"both/hop.anim\"\n}\n"));
    }

    private string With(string plays, Func<string> then)
    {
        var path = Path.Combine(_game.Root, "art.cfg");
        try { _game.Write("art.cfg", "[plays]\n" + plays); return then(); }
        finally { File.Delete(path); }
    }

    private string Call(string name, params string[] args) => _game.Call(name, args).Text;
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    [Fact]
    public void What_only_others_play_is_left_out_and_said()
    {
        const string plays = "wave_* = bob\nwave_slow = ann\nhop = b*, both\nnod = ann\n";
        const string left = "left out 2 clips that ann doesn't play (art.cfg [plays]): wave_fast, hop; asked for by name, one is looked at";
        var text = With(plays, () => Call("check", "ann:*", "through=false"));
        Has("ann:walk", text);
        Has("ann:wave_slow", text);         // its own line goes before the one with `*`
        Assert.DoesNotContain("ann:hop", text);
        Has(left, text);
        Has("of 2 clips and the test poses measured", With(plays, () => Call("rig", "ann", "picture=false")));
        Has(left, With(plays, () => Call("rig", "ann", "picture=false")));
        Has(left, With(plays, () => Call("check", "ann")));
        Has("left out 1 clip that ann doesn't play (art.cfg [plays]): wave_fast;", With(plays, () => Call("check", "ann:wave_*", "through=false")));
        // bob's file lists nod itself; the body has all that it lists.
        text = With(plays, () => Call("check", "bob:*", "through=false"));
        Has("bob:nod", text);
        Has("left out 1 clip that bob doesn't play (art.cfg [plays]): wave_slow;", text);
        Assert.DoesNotContain("left out", With(plays, () => Call("check", "both:*", "through=false")));
        // Without a list everybody plays everything.
        Assert.DoesNotContain("left out", Call("check", "ann:*", "through=false"));
    }

    // Under another name it plays by default what no line names; as the one it is a copy of, what that one plays.
    [Fact]
    public void A_copy_is_judged_as_what_it_is_a_copy_of()
    {
        const string plays = "wave_* = bob\nwave_slow = ann\nhop = b*, both\n";
        _game.Write("assets/ann_less.mesh", File.ReadAllText(Path.Combine(_game.Root, "assets/ann.mesh")));
        Has("of 1 clip and the test poses measured", With(plays, () => Call("rig", "ann_less", "picture=false")));
        var text = With(plays, () => Call("rig", "ann_less", "as=ann", "picture=false"));
        Has("of 2 clips and the test poses measured", text);
        Has("judged as ann: by its clips, test poses, needs and approved ones", text);
        Has("judged as ann", With(plays, () => Call("check", "ann_less", "as=ann")));
        text = With("wave_slow = ann\n[needs ann]\nparts = tail\n", () => Call("check", "ann_less", "as=ann"));
        Has("part tail", text);
        Assert.DoesNotContain("part tail", With("wave_slow = ann\n[needs ann]\nparts = tail\n", () => Call("check", "ann_less")));
        Has("one mesh at a time", With(plays, () => Call("check", "ann_less,bob", "as=ann")));
        Has("one mesh at a time", With(plays, () => Call("rig", "ann_less,bob", "as=ann")));
    }

    // `thin` looks at every clip the mesh plays, and at its test poses.
    [Fact]
    public void Rows_are_judged_by_the_clips_it_plays()
    {
        const string plays = "wave_* = bob\nwave_slow = ann\nhop = b*, both\n";
        string Thin(string name) => With(plays, () => { var said = Call("edit", name, "do=thin all keep=joints", "picture=0"); _game.Call("edit", name, "undo=all", "picture=0"); return said; });
        Has("(3 clips, ", Thin("ann"));
        Has("(5 clips, ", Thin("bob"));
    }

    [Fact]
    public void One_asked_for_by_name_is_looked_at_all_the_same()
    {
        const string plays = "hop = bob\n";
        Has("ann:hop: nothing broken", With(plays, () => Call("check", "ann:hop", "through=false")));
        Has("1 clip measured", With(plays, () => Call("rig", "ann", "clip=hop", "picture=false")));
        var none = With(plays, () => Call("check", "ann:ho*", "through=false"));
        Has("only others play what fits `ann:ho*`", none);
        Has("left out 1 clip", none);
    }

    [Fact]
    public void A_name_nothing_has_any_more_is_told()
    {
        var text = With("hop = bob, carl\nskip = ann\nwave_* = zed*\n", () => Call("check", "ann:*", "through=false"));
        Has("art.cfg [plays] is out of date: ", text);
        Has("there is no mesh `carl` (hop)", text);
        Has("ann has no clip `skip`", text);
        Has("there is no mesh `zed*` (wave_*)", text);
        Assert.DoesNotContain("out of date", With("hop = bob\n", () => Call("check", "ann:*", "through=false")));
    }
}
