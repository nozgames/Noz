//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The ends of the limbs (Ends): a splinter over the ankle, a shin that runs on into the foot, toes stuck on, each on a leg made here; a sound
//  leg has none of them, and the steps that are told mend them.
//

using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class EndsTests(TestGame game) : IClassFixture<TestGame>
{
    // A square leg 1.2 m high with a foot ahead of it. splinter: a needle from the ankle's corner out over the foot. runs: the shin's planes go down to
    // the sole. toes: two boxes stuck into the front.
    private static string Leg(bool splinter = false, bool runs = false, bool toes = false)
    {
        var (points, faces, count) = (new StringBuilder(), new StringBuilder(), 0);
        int V(float x, float y, float z, string bone) { points.Append(FormattableString.Invariant($"    v {0.1f + x} {y} {z} {{ w {bone} 1 }}\n")); return count++; }
        void F(string plane, params int[] corners) => faces.Append($"    f {string.Join(' ', corners)} gradient=green plane={plane}\n");
        int[] Ring(float y, string bone) => [V(-0.03f, y, 0.03f, bone), V(0.03f, y, 0.03f, bone), V(0.03f, y, -0.03f, bone), V(-0.03f, y, -0.03f, bone)];
        int[][] rings = [Ring(1.2f, "LeftUpLeg"), Ring(0.55f, "LeftUpLeg"), Ring(0.5f, "LeftLeg"), Ring(0.1f, "LeftFoot")];
        string[] sides = ["shin_front", "shin_out", "calf", "shin_in"];
        F("top", rings[0]);
        for (var r = 0; r < 3; r++) for (var s = 0; s < 4; s++) F((r == 0 ? "thigh_" : "") + sides[s], rings[r][s], rings[r + 1][s], rings[r + 1][(s + 1) % 4], rings[r][(s + 1) % 4]);
        var (a, b, c, d) = (rings[3][0], rings[3][1], rings[3][2], rings[3][3]);
        int heel1 = V(0.03f, 0f, -0.03f, "LeftFoot"), heel2 = V(-0.03f, 0f, -0.03f, "LeftFoot");
        int low1 = V(-0.03f, 0f, 0.16f, "LeftFoot"), low2 = V(0.03f, 0f, 0.16f, "LeftFoot"), tip1 = V(-0.03f, 0.03f, 0.16f, "LeftFoot"), tip2 = V(0.03f, 0.03f, 0.16f, "LeftFoot");
        if (splinter)
        {
            var part = V(0.016f, 0.03f, 0.16f, "LeftFoot");
            F("foot_top", a, tip1, part, b);
            F("foot_needle", b, part, tip2);
            F("foot_front", tip1, low1, low2, tip2, part);
        }
        else
        {
            F("foot_top", a, tip1, tip2, b);
            F("foot_front", tip1, low1, low2, tip2);
        }
        F(runs ? "shin_out" : "foot_out", b, tip2, low2, heel1, c);
        F(runs ? "calf" : "heel", c, heel1, heel2, d);
        F(runs ? "shin_in" : "foot_in", d, heel2, low1, tip1, a);
        F("sole", heel1, low2, low1, heel2);
        for (var t = 0; toes && t < 2; t++)
        {
            var x = t * 0.03f - 0.027f;
            int[] near = [V(x, 0f, 0.15f, "LeftFoot"), V(x + 0.024f, 0f, 0.15f, "LeftFoot"), V(x + 0.024f, 0.025f, 0.15f, "LeftFoot"), V(x, 0.025f, 0.15f, "LeftFoot")];
            int[] far = [V(x, 0f, 0.19f, "LeftFoot"), V(x + 0.024f, 0f, 0.19f, "LeftFoot"), V(x + 0.024f, 0.02f, 0.19f, "LeftFoot"), V(x, 0.02f, 0.19f, "LeftFoot")];
            F("toes_back", near.Reverse().ToArray());
            F("toes_front", far);
            for (var s = 0; s < 4; s++) F($"toes_{s}", near[s], near[(s + 1) % 4], far[(s + 1) % 4], far[s]);
        }
        return "version 2\npalette paint\nshading own\nisland_normals 1\nbones {\n    bone Hips { head 0 1.25 0; length 0.1 }\n    bone LeftUpLeg parent=Hips { head 0.1 1.2 0; length 0.65 }\n    bone LeftLeg parent=LeftUpLeg { head 0.1 0.52 0; length 0.42 }\n"
            + $"    bone LeftFoot parent=LeftLeg {{ head 0.1 0.1 0; length 0.12 }}\n    bone LeftToeBase parent=LeftFoot {{ head 0.1 0.02 0.12; length 0.05 }}\n}}\nvertices {{\n{points}}}\nfaces part=leg {{\n{faces}}}\n";
    }

    private string Check(string name, string mesh) { game.Write($"assets/{name}.mesh", mesh); return game.Call("check", name).Text; }

    private IReadOnlyList<End> Found(string name) => Ends.Of(game.Studio.Game, game.Studio.Model(name, game.Root));

    [Fact]
    public void A_sound_leg_has_nothing_at_its_end()
    {
        Assert.DoesNotContain("ends of its limbs", Check("leg", Leg()));
        Assert.Empty(Found("leg"));
    }

    [Theory]
    [InlineData(End.Splinter, "foot_needle is a splinter")]
    [InlineData(End.Ankle, "LeftFoot has no corner at its joint")]
    public void A_fault_is_told_with_the_step_that_mends_it(string what, string says)
    {
        var name = "leg_" + what;
        var said = Check(name, Leg(splinter: what == End.Splinter, runs: what == End.Ankle));
        Assert.Contains("1 thing wrong at the ends of its limbs", said.Split('\n')[0]);
        Assert.Contains(says, said);
        Assert.Equal(what, Assert.Single(Found(name)).What);
        var step = Regex.Match(said, "to try: edit " + name + " do=\"(plane [^\"]+)\"");
        Assert.True(step.Success, said);
        var done = game.Call("edit", name, "picture=false", "do=" + step.Groups[1].Value);
        Assert.False(done.Failed, done.Text);
        Assert.Empty(Found(name));
    }

    // However it is asked: "no other fault" over a foot nobody told of was taken for a clean one.
    [Theory]
    [InlineData("several")]
    [InlineData("pattern")]
    [InlineData("rest")]
    public void The_short_check_tells_it_like_a_hole(string how)
    {
        var name = $"short_{how}_bad";
        game.Write($"assets/{name}.mesh", Leg(splinter: true));
        game.Write($"assets/short_{how}_good.mesh", Leg());
        string[] call = how switch { "several" => ["check", $"mesh={name},short_{how}_good"], "pattern" => ["check", $"short_{how}_*"], _ => ["check", name, "poses=0"] };
        var answer = game.Call(call[0], call[1..]);
        Assert.Equal(1, answer.Code);
        Assert.Contains($"{name}: 1 thing wrong at the ends of its limbs", answer.Text);
        Assert.Contains("\n1. foot_needle is a splinter", answer.Text);
    }

    [Fact]
    public void What_was_there_before_is_counted_and_what_an_edit_breaks_is_told()
    {
        game.Write("assets/leg_was.mesh", Leg(splinter: true));
        game.Write("assets/leg_is.mesh", Leg(splinter: true));
        Assert.Matches("so before, and no worse: [^\n]*1 thing wrong at the ends of its limbs", game.Call("check", "leg_is", "since=leg_was").Text);
        Assert.StartsWith("leg_is: nothing broken that leg_was doesn't have (", game.Call("check", "leg_is", "since=leg_was").Text);
        Assert.Equal(1, game.Call("check", "leg_is").Code);
        Assert.False(game.Call("edit", "leg_is", "picture=false", "do=move faces:0 by=0.001").Failed);
        Assert.Matches("NOT LOOKED AT: [^\n]*which said: 1 thing wrong at the ends of its limbs", game.Call("check", "leg_is", "changed=true").Text);
        game.Write("assets/leg_new.mesh", Leg());
        game.Call("check", "leg_new");
        game.Write("assets/leg_new.mesh", Leg(splinter: true));
        var said = game.Call("check", "leg_new", "changed=true");
        Assert.Equal(1, said.Code);
        Assert.Contains("newly broken: foot_needle is a splinter", said.Text);
    }

    // A pack behind a body, and a flat strap along its side that ends `gap` before it.
    private static string Strap(float gap, bool pointed = false)
    {
        var (points, faces, count) = (new StringBuilder(), new StringBuilder(), 0);
        int V(float x, float y, float z) { points.Append(FormattableString.Invariant($"    v {x} {y} {z}\n")); return count++; }
        void F(string plane, params int[] corners) => faces.Append($"    f {string.Join(' ', corners)} gradient=green plane={plane}\n");
        void Box(string plane, float x0, float x1, float y0, float y1, float z0, float z1, int rows, bool tip)
        {
            int[][] rings = [.. Enumerable.Range(0, rows + 1).Select(r => (z: z1 + (z0 - z1) * r / rows, thin: tip && r == rows ? 0.1f : 1f)).Select(r => ((y0 + y1) * 0.5f, (y1 - y0) * 0.5f * r.thin) is var (mid, half) ? new[] { V(x0, mid - half, r.z), V(x1, mid - half, r.z), V(x1, mid + half, r.z), V(x0, mid + half, r.z) } : [])];
            F(plane, rings[0]);
            for (var r = 0; r < rows; r++) for (var s = 0; s < 4; s++) F(plane, rings[r][s], rings[r + 1][s], rings[r + 1][(s + 1) % 4], rings[r][(s + 1) % 4]);
            F(plane, [.. rings[rows].Reverse()]);
        }
        Box("body", -0.2f, 0.2f, 0f, 1.8f, -0.1f, 0.2f, 1, false);
        Box("pack", 0f, 0.3f, 0.9f, 1.4f, -0.3f, -0.15f, 1, false);
        Box("strap", 0.205f, 0.215f, 1.1f, 1.14f, -0.15f + gap, 0.2f, 8, pointed);
        return $"version 1\npalette paint\nvertices {{\n{points}}}\nfaces part=figure {{\n{faces}}}\n";
    }

    [Fact]
    public void A_strap_that_ends_in_the_air_is_told_with_the_step_that_takes_it_there()
    {
        var said = Check("strap_short", Strap(0.03f));
        Assert.Contains("1 strap ends in the air", said.Split('\n')[0]);
        Assert.Matches("strap ends in the air, (2\\.9|3|3\\.1) cm before pack, which it runs straight at", said);
        var step = System.Text.RegularExpressions.Regex.Match(said, "edit strap_short do=\"(move vertices:[^\"]+)\"");
        Assert.True(step.Success, said);
        Assert.False(game.Call("edit", "strap_short", "do=" + step.Groups[1].Value, "picture=false").Failed);
        Assert.Empty(Found("strap_short"));
        // One that is there, one that ends far from anything, and one that runs out in a point.
        Assert.DoesNotContain("in the air", Check("strap_there", Strap(-0.01f)));
        Assert.DoesNotContain("in the air", Check("strap_far", Strap(0.1f)));
        Assert.DoesNotContain("in the air", Check("strap_tip", Strap(0.03f, pointed: true)));
    }

    [Fact]
    public void Toes_that_are_stuck_on_are_told()
    {
        var said = Check("leg_toes", Leg(toes: true));
        Assert.Contains("to be looked at, no fault by itself: 2 toes at LeftFoot are closed pieces of their own", said);
        Assert.DoesNotContain("wrong at the ends of its limbs", said);
        Assert.Equal(End.Toes, Assert.Single(Found("leg_toes")).What);
        // Who of the approved ones has them so is named, and it stays a row.
        game.Write("assets/leg_like.mesh", Leg(toes: true));
        game.Write("art.cfg", "[approved]\nlegs = leg_like, leg_toes\n");
        try { Assert.Contains("leg_like has them so too", game.Call("check", "leg_toes").Text); }
        finally { File.Delete(Path.Combine(game.Root, "art.cfg")); }
    }
}
