//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready` of a clip (ClipReady.cs, ClipFits.cs): a figure of boxes whose foot slides, that strikes where its marker isn't,
//  whose hand doesn't get to its head on a longer body, and one with nothing wrong. Each fault is one row, and goes by its mend
//  or by a word.
//

using System.Numerics;
using NoZ.Art;
using System.Text.RegularExpressions;
using Xunit;

namespace ArtTool.Tests;

public sealed class ClipReadyTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;
    private const int End = 60;

    public ClipReadyTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/sprinter.mesh"))) return;
        string[] names = ["sways", "slides", "strikes", "hails", "far_off", "arms", "drags"];
        game.Write("assets/sprinter.mesh", MotionTests.Figure(string.Concat(names.Select(n => $"    clip {n} \"sprinter/{n}.anim\"\n"))));
        game.Write("assets/giant.mesh", MotionTests.Figure("    clip hails \"sprinter/hails.anim\"\n    clip slides \"sprinter/slides.anim\"\n", 1.6f));
        void Clip(string name, string markers, params (string Bone, Func<int, string> Key)[] bones) => game.Write($"assets/sprinter/{name}.anim",
            MotionTests.Clip($"fps=30 end={End}", [.. bones.Select(b => (b.Bone, string.Join("; ", Enumerable.Range(0, End + 1).Select(b.Key))))]).Replace("\nbone", markers.Length > 0 ? $"\nmarkers {{\n    marker {markers}\n}}\nbone" : "\nbone", StringComparison.Ordinal));
        static string T(int f, float x) => FormattableString.Invariant($"t {f} {x:0.####} 0 0");
        static string R(int f, float x, float z = 0f) => FormattableString.Invariant($"r {f} {x:0.####} 0 {z:0.####}");
        static float Wave(int f, float late) => MathF.Sin((f - late) / 23f * 2f * MathF.PI);
        static float Ease(int f, int from, int over) => Math.Clamp((f - from) / (float)over, 0f, 1f) is var t ? t * t * (3f - 2f * t) : 0f;
        Clip("sways", "", ("Spine", f => R(f, 4f * Wave(f, 0f))), ("Head", f => R(f, 5f * Wave(f, 4f))), ("LeftArm", f => R(f, 9f * Wave(f, 7f))));
        Clip("slides", "", ("Hips", f => T(f, 0.06f * Ease(f, 10, 40))), ("Spine", f => R(f, 4f * Wave(f, 0f))));
        // The arm is fastest at frame 33; the marker says 12.
        Clip("strikes", "impact 12", ("RightArm", f => R(f, -120f * Ease(f, 28, 10))), ("Hips", f => R(f, 0f)));
        Clip("hails", "", ("Spine", f => R(f, 4f * Wave(f, 0f))));
        Clip("far_off", "", ("Hips", f => T(f, 0f) + "; " + FormattableString.Invariant($"r {f} 0 120 0")));
        // Down on it, a foot goes ahead and back under him.
        Clip("drags", "", ("LeftUpLeg", f => R(f, -28f * MathF.Sin(f / (float)End * MathF.PI))), ("Hips", f => FormattableString.Invariant($"t {f} 0 {-0.9f * (1f - MathF.Cos(28f * MathF.Sin(f / (float)End * MathF.PI) * MathF.PI / 180f)):0.####} 0")));
        Clip("arms", "", ("RightArm", f => R(f, -90f * Ease(f, 28, 10))));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a sprinter");
    }

    private Answer Ready(params string[] words) => _game.Call("ready", words);
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");
    private static void Not(string expected, string text) => Assert.False(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is in: {text}");

    [Fact]
    public void One_with_nothing_wrong_is_only_to_be_looked_at_and_ready_when_somebody_has()
    {
        Has("limbs through him", Ready("sprinter:sways", "list=true").Text);
        var text = Ready("sprinter:sways").Text;
        Not("OPEN", text);
        Has("look sprinter clip=sways view=front", text);
        var picture = _game.Write("seen.png", "a picture");
        Assert.False(Ready("sprinter:sways", "seen=take", "saw=He stands and breathes, as the running game has it", "picture=" + picture, "by=Ada").Failed);
        // Its three looks by one picture and one answer; all of them or none; and one that is seen is asked no more.
        Has("look.tells, look.heavy, look.small by one picture: look sprinter shots=\"sways:", text);
        Has("then ready sprinter:sways seen=look.tells,look.heavy,look.small saw=", text);
        var one = Regex.Match(text, "by one picture: look sprinter shots=\"([^\"]+)\"").Groups[1].Value;
        Assert.Matches("^sways:[^ ]+ front; sways:[^ ]+ left; sways:[^ ]+ front34 [0-9]+m$", one);
        if (TestGame.HasGpu) Assert.False(_game.Call("look", "sprinter", "shots=" + one).Failed);
        Has("there is no row `look.none`", Ready("sprinter:sways", "seen=look.tells,look.none", "saw=He stands and breathes, slowly", "picture=" + picture, "by=Ada").Text);
        Has("look.tells, look.heavy, look.small by one picture", Ready("sprinter:sways").Text);
        Has("look.tells, look.heavy: seen by Ada", Ready("sprinter:sways", "seen=look.tells,look.heavy", "saw=He stands and breathes, slowly, the head last", "picture=" + picture, "by=Ada").Text);
        text = Ready("sprinter:sways").Text;
        Not("by one picture", text);
        Has("1. look.small:", text);
        Assert.False(Ready("sprinter:sways", "seen=1", "saw=The arms stand out from him in each of them", "picture=" + picture, "by=Ada").Failed);
        Has("sprinter:sways: READY", Ready("sprinter:sways").Text);
        Has("11 of them as kept", Ready("sprinter:sways").Text);
    }

    [Fact]
    public void A_foot_that_slides_is_one_row_that_stays_by_a_word_until_it_is_worse()
    {
        var text = Ready("sprinter:slides").Text;
        Has("1. slide:", text);
        Has("clip sprinter:slides do=\"plant\"", text);
        Assert.False(Ready("sprinter:slides", "accept=slide", "why=He pulls the foot after him, which is how he limps", "by=Ada").Failed);
        var kept = Ready("sprinter:slides").Text;
        Not("OPEN", kept);
        Has("how he limps\", Ada on ", kept);
        var file = Path.Combine(_game.Root, "assets/sprinter/slides.anim");
        var was = File.ReadAllText(file);
        try
        {
            File.WriteAllText(file, System.Text.RegularExpressions.Regex.Replace(was, @"t (\d+) ([\d.]+) 0 0", m => FormattableString.Invariant($"t {m.Groups[1].Value} {float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * 1.8f:0.####} 0 0")));
            Has("accepted before by Ada, at ", Ready("sprinter:slides").Text);
            // Beside the commit before it is worse than it was, and something that was so already is not told.
            Has("slide:", Ready("sprinter:slides", "since=HEAD").Text);
        }
        finally { File.WriteAllText(file, was); }
        Not("slide:", Ready("sprinter:slides", "since=HEAD").Text);
    }

    [Fact]
    public void What_the_game_gives_it_is_held_against_it()
    {
        With("[motion sprinter:strikes]\nlength = 1.5\nfrom = far_off\n", () =>
        {
            var text = Ready("sprinter:strikes").Text;
            Has("it is 2.00 s long, the game gives it 1.50 s", text);
            Has("the marker impact stands at frame 12, where nothing is fast", text);
            Has("he turns 120 degrees", text);
            Has("marker impact=", text);
        });
        With("[motion sprinter:strikes]\nlength = 2\nfrom = sways\n", () => { var text = Ready("sprinter:strikes").Text; Not("fit.length", text); Not("fit.from", text); });
    }

    [Fact]
    public void A_hand_that_has_to_be_somewhere_is_measured_on_every_body()
    {
        With("[motion *:hails]\ntouch = hand_r Head 0.5s..1s\n", () => Has("hand_r at Head: ", Ready("sprinter:hails").Text));
        With("[motion giant:hails]\ntouch = hand_r Head 0.5s\n", () =>
        {
            Not("fit.touch", Ready("sprinter:hails").Text);
            Has("fit.touch: hand_r at Head: ", Ready("giant:hails").Text);
        });
        With("[motion *:hails]\ntouch = hand_r RightForeArm 0.5s\n", () => Not("fit.touch", Ready("sprinter:hails").Text));
    }

    // People drag a foot too, so it is a number to look at and no fault.
    [Fact]
    public void A_foot_that_never_leaves_the_ground_is_told_with_its_way()
    {
        Has("ground.drag: ", Ready("sprinter:drags").Text);
        Has(" cm over the ground and never leaves it", Ready("sprinter:drags").Text);
        Not("ground.drag", Ready("sprinter:far_off").Text);
    }

    // The game's code puts it there, and no file knows of it.
    [Fact]
    public void What_the_game_puts_in_his_hand_is_looked_for_in_his_body()
    {
        With("[motion sprinter:*]\nholds = RightHand 0.1\n", () => Not("through.holds", Ready("sprinter:far_off").Text));
        With("[motion sprinter:*]\nholds = RightHand 1.2\n", () => Has("through.holds: what he holds at RightHand, 120 cm wide, goes ", Ready("sprinter:far_off").Text));
        With("[motion sprinter:*]\nholds = nothing 0.1\n", () => Has("has no bone `nothing`", Ready("sprinter:far_off").Text));
    }

    [Fact]
    public void Arms_alone_leave_the_legs_to_the_game_and_no_hips_are_missed()
    {
        var text = Ready("sprinter:arms").Text;
        Has("the legs and the hips, which are quite still in it", text);
        Not("the hips under it do nothing", text);
    }

    private void With(string cfg, Action then)
    {
        _game.Write("art.cfg", cfg);
        try { then(); }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }
}
