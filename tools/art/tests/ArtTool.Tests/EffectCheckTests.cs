//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check and brief for effects, against a guide made here.
//

using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class EffectCheckTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    public EffectCheckTests(TestGame game)
    {
        _game = game;
        game.Write("art.cfg", """
            [look]
            level = field

            [vfx]
            guide = docs/effects.md
            seen = 20/30
            fov = 60
            ground = #406040
            owner = box

            [vfx pop*]
            group = burst
            at = 0,1,1.5
            [vfx odd*]
            group = odd
            at = 0,1,1.5
            [vfx inside_known]
            at = 0,0.5,0
            """);
        game.Write("assets/field.level", "version 1\nenvironment {\n    glow 1\n    sun_intensity 0.5\n}\n");
        Guide("none");
    }

    private void Guide(string approved) => _game.Write("docs/effects.md", $"""
        # How they look

        | Colour | | Family | Kept for |
        |---|---|---|---|
        | `gold` | `#FFC040` | fire | what bursts |
        | `ash` | `#808080` | grey | what is left |

        ## The groups

        | Group | Seen from | Size, least - most | Stands, least - most | Gone after | Hides at most | Approved | Judged |
        |---|---|---|---|---|---|---|---|
        | burst | 10 m | 0.2 - below 1.7 boxes | 200 - 900 ms | *open* | *open*; never whole | {approved} | great |
        | odd | 10 m | about two | *open* | *open* | *open* | none | *open* |
        """);

    private static string Pop(float size, float life, string more = "", string colour = "#FFC040", string emission = "burst { time 0; count 1 }") => FormattableString.Invariant($$"""
        version 1
        emitter "pop" { looping #false; duration 0.1; startLifetime {{life}}; startSpeed 0; startSize {{size}}; startColor "{{colour}}"
          emission { rateOverTime 0; {{emission}} } shape { enabled #false }
          sizeOverLifetime { size curve { key 0 1; key 0.8 1; key 1 0 } } renderer { {{(more.Length > 0 ? more : "silhouette octagon")}} } }
        """);

    private string Check(params string[] words) => _game.Call("check", words).Text;

    [Theory]
    [InlineData("0.8 - 1.6 % of the picture", false, false, 0.8f, 1.6f, Unit.Picture)]
    [InlineData("0.8-1.6%", false, false, 0.8f, 1.6f, Unit.Picture)]
    [InlineData("open - below 1.7 bodies", false, false, null, 1.7f, Unit.Owner)]
    [InlineData("1.2 bodies \u2013 open", false, false, 1.2f, null, Unit.Owner)]
    [InlineData("80 - 300 ms", true, false, 0.08f, 0.3f, Unit.Time)]
    [InlineData("0.5 s", true, true, null, 0.5f, Unit.Time)]
    public void A_limit_is_read(string text, bool time, bool alone, float? least, float? most, Unit unit)
    {
        Assert.True(Style.LimitOf(text, time, alone, out var limit));
        Assert.Equal(unit, limit!.Unit);
        Assert.Equal(least ?? -1f, limit.Least ?? -1f, 0.0001f);
        Assert.Equal(most ?? -1f, limit.Most ?? -1f, 0.0001f);
    }

    [Theory]
    [InlineData("about two", false)]
    [InlineData("0.8 - 1.6", false)]        // of what?
    [InlineData("1.7 bodies", false)]       // least or most?
    [InlineData("2 - 1 bodies", false)]
    [InlineData("80 - 300", true)]
    [InlineData("1 - 2 bodies", true)]
    [InlineData("", false)]
    public void What_is_no_limit_is_not_guessed(string text, bool time) => Assert.False(Style.LimitOf(text, time, false, out _));

    [Fact]
    public void Below_leaves_the_number_itself_out()
    {
        Assert.True(Style.LimitOf("1 - below 1.7 bodies", false, false, out var below));
        Assert.True(below!.Strong(1.7f) && !below.Strong(1.6f) && below.Weak(0.9f) && !below.Weak(1f));
        Assert.True(Style.LimitOf("1 - 1.7 bodies", false, false, out var to));
        Assert.False(to!.Strong(1.7f));
    }

    [PictureFact]
    public void Too_weak_and_too_strong_are_both_said()
    {
        _game.Write("assets/pop.vfx3d", Pop(1f, 0.6f));
        var good = Check("pop");
        Assert.StartsWith("pop: nothing broken\n", good);
        Assert.DoesNotContain("unlike", good);
        Assert.Contains("whether gone after, hides its owner are right from 10 m", good);
        Assert.Contains("10 m: largest", good);
        _game.Write("assets/pop_weak.vfx3d", Pop(0.3f, 0.12f));
        var weak = Check("pop_weak");
        Assert.Contains("too small from 10 m", weak);
        Assert.Contains("too short from 10 m", weak);
        _game.Write("assets/pop_strong.vfx3d", Pop(3f, 2f));
        var strong = _game.Call("check", "pop_strong", "picture=1");
        Assert.Contains("too big from 10 m", strong.Text);
        Assert.Contains("the most is below 1.7 x its owner", strong.Text);
        Assert.Contains("too long from 10 m", strong.Text);
        Assert.Single(strong.Pictures);
        Assert.Contains("what `check` finds: too small", _game.Call("look", "pop_weak").Text);
        var all = Check("pop*.vfx3d");
        Assert.Contains("nothing unlike: pop.vfx3d", all);
        Assert.Contains("too small", all);
        Assert.Contains("too big", all);
    }

    [PictureFact]
    public void The_approved_version_is_what_it_is_held_against()
    {
        _game.Write("assets/pop_shot.vfx3d", Pop(1.4f, 0.8f));
        _game.Git("add", ".");
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a shot");
        Guide(NoZ.Art.Studio.HashOf(Path.Combine(_game.Root, "assets", "pop_shot.vfx3d"), "HEAD")[..8]);
        Assert.DoesNotContain("unlike", Check("pop_shot"));
        _game.Write("assets/pop_shot.vfx3d", Pop(0.9f, 0.5f));       // within the limits, and yet much less
        var weaker = Check("pop_shot");
        Assert.Contains("clearly weaker", weaker);
        Assert.DoesNotContain("too small", weaker);
        Assert.Contains("clearly weaker", _game.Call("compare", "pop_shot", "with=approved", "words=1").Text);

        // The brief begins with it, as it was approved.
        var brief = _game.Call("brief", "burst");
        Assert.False(brief.Failed, brief.Text);
        Assert.Contains("fire: gold #FFC040 what bursts", brief.Text);
        Assert.Contains("0.2 - below 1.7 boxes", brief.Text);
        Assert.Contains("start from a copy of assets/pop", brief.Text);
        Assert.Single(brief.Pictures);
        Assert.Contains("effects: burst, odd", _game.Call("brief").Text);
    }

    [PictureFact]
    public void What_it_is_made_of_is_held_to_the_guide()
    {
        _game.Write("assets/pop_soft.vfx3d", Pop(1f, 0.6f, "blend additive", "#30A0FF"));
        var soft = Check("pop_soft");
        Assert.Contains("a soft round and no silhouette: pop", soft);
        Assert.Contains("light added to the picture: pop", soft);
        Assert.Contains("colours the palette doesn't have: pop #30A0FF", soft);
        _game.Write("assets/pop_stroke.vfx3d", Pop(1f, 0.6f).Replace("key 0.8 1; key 1 0", "key 1 1"));
        Assert.Contains("gone at a stroke", Check("pop_stroke"));
        // A ring as wide as ever that has thinned to a tenth of its area is gone by then; one that was thin all along is not.
        _game.Write("assets/pop_ring.vfx3d", Pop(1f, 0.6f, "silhouette octagon; hollow curve { key 0 0; key 1 0.95 }").Replace("key 0.8 1; key 1 0", "key 1 1"));
        Assert.DoesNotContain("gone at a stroke", Check("pop_ring"));
        _game.Write("assets/pop_thin.vfx3d", Pop(1f, 0.6f, "silhouette octagon; hollow 0.8").Replace("key 0.8 1; key 1 0", "key 1 1"));
        Assert.Contains("gone at a stroke instead of shrinking: pop at 100 %", Check("pop_thin"));
    }

    [PictureFact]
    public void Rays_left_to_chance_are_named_and_a_spread_burst_is_not()
    {
        string Rays(string arc) => Pop(0.2f, 0.6f, "silhouette diamond; renderAlignment velocity", emission: "burst { time 0; count 9 }")
            .Replace("startSpeed 0", "startSpeed 2").Replace("shape { enabled #false }", $"shape {{ angle 73; radius 0.2{arc} }}");
        _game.Write("assets/pop_rays.vfx3d", Rays(""));
        Assert.Contains("rays thrown at angles left to chance, they clump: pop, 9 of them, an empty 113 degrees as a rule and 40 if even", Check("pop_rays"));
        _game.Write("assets/pop_spread.vfx3d", Rays("; arcMode burstSpread; arcJitter 0.3"));
        Assert.DoesNotContain("left to chance", Check("pop_spread"));
    }

    [PictureFact]
    public void A_trail_that_makes_room_and_still_covers_is_named()
    {
        string Trail(string renderer, string emission = "rateOverDistance 20; ") => Pop(0.2f, 0.6f, "silhouette diamond" + renderer, emission: emission + "burst { time 0; count 1 }")
            .Replace("startSpeed 0", "startSpeed 0; simulationSpace world");
        _game.Write("assets/pop_trail.vfx3d", Trail("; yields #true"));
        Assert.Contains("a trail that yields and still covers what it follows, seen along its way: pop, `yieldLeast 0; yieldAge 0 0`", Check("pop_trail"));
        _game.Write("assets/pop_trail_free.vfx3d", Trail("; yields #true; yieldLeast 0; yieldAge 0 0"));
        Assert.DoesNotContain("still covers", Check("pop_trail_free"));
        _game.Write("assets/pop_puff.vfx3d", Trail("; yields #true", ""));       // smoke that stays where it was let out
        Assert.DoesNotContain("still covers", Check("pop_puff"));
    }

    // Cubes born before the eye: a picture full of them is named with the word that holds them.
    [PictureFact]
    public void Meshes_that_fill_the_picture_are_named()
    {
        string Cubes(string more) => Pop(0.5f, 0.6f, "renderMode mesh; mesh \"box\"" + more);
        _game.Write("assets/cubes.vfx3d", Cubes(""));
        Assert.Contains("with meshes of any size on it: pop; `maxMeshSize 0.2`", Check("cubes", "seen=own", "at=0,1.2,1"));
        _game.Write("assets/cubes_held.vfx3d", Cubes("; maxMeshSize 0.2"));
        var held = Check("cubes_held", "seen=own", "at=0,1.2,1");
        Assert.DoesNotContain("of any size", held);
        Assert.Contains("own view: largest", held);
        Assert.DoesNotContain("of any size", Check("cubes", "seen=10", "at=0,1.2,1"));
    }

    [PictureFact]
    public void What_cannot_be_known_is_named_and_nothing_seen_is_broken()
    {
        _game.Write("assets/odd.vfx3d", Pop(1f, 0.6f));
        Assert.Contains("can't be read at size `about two`", Check("odd"));
        _game.Write("assets/inside.vfx3d", Pop(0.2f, 0.3f));
        Assert.Contains("NOT SEEN", Check("inside"));                // art.cfg doesn't say where it plays
        _game.Write("assets/inside_known.vfx3d", Pop(0.2f, 0.3f));
        Assert.StartsWith("inside_known: broken\n- nothing of it is seen", Check("inside_known"));
        Assert.True(_game.Call("check", "odd", "since=HEAD").Failed);
        Assert.Contains("calls of their own", Check("odd", "box"));
    }
}
