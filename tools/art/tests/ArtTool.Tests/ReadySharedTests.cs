//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready` of a clip many bodies take from one parent (ReadyShared.cs): looked at once, on the mesh whose clip it is; on each other body
//  only what that body makes of it.
//

using System.Text.RegularExpressions;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class ReadySharedTests : IDisposable
{
    private readonly TestGame _game = new();
    private const string Touch = "[motion *:*]\ntouch = hand_r RightUpLeg 0s..2s\n\n";
    private const string Own = "[ready clip *:sways]\naim = look: he sways as he should | look {mesh}\nsize = run: echo {mesh} fits\n\n[ready clip ben:*]\nbig = look: he fills the door\n";
    private static readonly string[] Bodies = ["ann", "ben", "cy", "thin"];

    public void Dispose() => _game.Dispose();

    public ReadySharedTests()
    {
        _game.Write("assets/troupe.mesh", MotionTests.Figure("    clip sways \"troupe/sways.anim\"\n    clip nods \"troupe/nods.anim\"\n"));
        Sways(4f);
        Clip("nods", ("Head", f => FormattableString.Invariant($"r {f} {5f * Wave(f, 4f):0.####} 0 0")), ("Spine", f => FormattableString.Invariant($"r {f} {3f * Wave(f, 0f):0.####} 0 0")));
        _game.Write("art.cfg", Touch);
        foreach (var body in Bodies) _game.Write($"assets/{body}.mesh", Body(body == "thin"));
    }

    private static float Wave(int f, float late) => MathF.Sin((f - late) / 23f * 2f * MathF.PI);
    private void Clip(string name, params (string Bone, Func<int, string> Key)[] bones) =>
        _game.Write($"assets/troupe/{name}.anim", MotionTests.Clip("fps=30 end=60", [.. bones.Select(b => (b.Bone, string.Join("; ", Enumerable.Range(0, 61).Select(b.Key))))]));
    private void Sways(float far) => Clip("sways", ("Spine", f => FormattableString.Invariant($"r {f} {far * Wave(f, 0f):0.####} 0 0")), ("Head", f => FormattableString.Invariant($"r {f} {5f * Wave(f, 4f):0.####} 0 0")), ("LeftArm", f => FormattableString.Invariant($"r {f} {9f * Wave(f, 7f):0.####} 0 0")));

    // The same figure on its parent's bones; thin: its right hand and thigh have hardly any flesh, and lie further apart.
    private static string Body(bool thin)
    {
        var text = MotionTests.Figure("");
        text = "version 1\nparent \"troupe.mesh\"\npalette paint\n" + text[text.IndexOf("vertices {", StringComparison.Ordinal)..];
        static float N(Group g) => float.Parse(g.Value, System.Globalization.CultureInfo.InvariantCulture);
        return !thin ? text : Regex.Replace(text, @"v (\S+) (\S+) (\S+) (\{ w Right(Hand|UpLeg) 1 \})", m => (m.Groups[5].Value == "Hand" ? -0.2f : -0.1f) is var x ? FormattableString.Invariant($"v {x + (N(m.Groups[1]) - x) * 0.1f} {0.95f + (N(m.Groups[2]) - 0.95f) * 0.1f} {N(m.Groups[3]) * 0.1f} {m.Groups[4].Value}") : "");
    }

    private Answer Ready(params string[] words) => _game.Call("ready", words);
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");
    private static void Not(string expected, string text) => Assert.False(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is in: {text}");
    private static int Times(string what, string text) => Regex.Count(text, Regex.Escape(what));

    private void Looked(string clip)
    {
        _game.Write("seen.png", "a picture");
        foreach (var id in Regex.Matches(Ready(clip).Text, @"^\d+\. ([a-z.]+):", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToArray())
            Assert.False(Ready(clip, "seen=" + id, "by=Ada", $"saw=He sways from the hips up, which is what {id} asks", "picture=seen.png").Failed);
    }

    [Fact]
    public void A_shared_clip_is_looked_at_once_on_the_mesh_whose_clip_it_is()
    {
        var all = Ready("*:sways").Text;
        Has("3 of 5 ready", all);
        Assert.Equal(1, Times("look.tells", all));
        Has("troupe:sways: NOT READY: ", all);
        var ann = Ready("ann:sways");
        Assert.Equal(0, ann.Code);
        Has("ann:sways: READY", ann.Text);
        Assert.EndsWith("ready ann:sways keep=on, and commit the file it writes", ann.Text);
        Has("a clip of troupe, looked at there (not ready: ready troupe:sways)", ann.Text);
        Has("looked at there", Ready("ann:sways", "seen=look.tells", "by=Ada", "saw=He sways from the hips up", "picture=x.png").Text);
        // Asked of bodies alone, the owner is told once for all of them.
        var some = Ready("ann:*", "ben:*").Text;
        Has("4 of 4 ready", some);
        Assert.False(File.Exists(Path.Combine(_game.Root, "assets/troupe/sways.ann.ready")));
        Assert.Equal(1, Times("ready troupe:*", some));
        Looked("troupe:sways");
        Has("looked at there (ready)", Ready("ann:sways").Text);
        Has("ready troupe:nods", Ready("ann:*", "ben:*").Text);
    }

    [Fact]
    public void What_one_body_makes_of_it_is_told_on_that_body()
    {
        var text = Ready("thin:sways").Text;
        Has("fit.touch: hand_r at RightUpLeg: ", text);
        // A step on the clip itself would change it for all.
        Has("clip thin:sways from=sways do=\"", text);
        Not("look.", text);
        Not("fit.touch", Ready("troupe:sways").Text);
        Ready("thin:nods"); Ready("ann:*");
        var row = Ready("thin").Text;
        Has("2 that it shares have something open on it: ", row);
        Has("Of all it plays 2 it shares with troupe, where they are looked at (ready troupe:*)", row);
        Has("clips (all 0 of its own, and 2 it shares with troupe", Ready("ann").Text);
        Has("2 that it shares were not asked on it", Ready("ben").Text);
    }

    [Fact]
    public void A_changed_clip_asks_its_looks_again_on_its_owner_alone()
    {
        _game.Write("art.cfg", Touch + "[ready]\nclips = ann:sways, ben:sways\n");
        Has("ann:sways: no file of it: art ready ann:sways keep=on", Ready("kept=true").Text);
        Ready("*:sways", "keep=on");
        var kept = Ready("kept=true");
        Has("2 of 3 ready", kept.Text);
        Assert.Equal(1, Times("troupe:sways: NOT READY", kept.Text));
        Looked("troupe:sways");
        Assert.Equal(0, Ready("kept=true").Code);
        Sways(4.5f);
        Has("0 of 3 ready", Ready("kept=true").Text);
        Has("ann:sways: READY", Ready("ann:sways").Text);
        Has("(seen before by Ada", Ready("troupe:sways").Text);
        Has("ben:sways: out of date", Ready("kept=true").Text);
        Ready("ben:sways");
        Has("2 of 3 ready", Ready("kept=true").Text);
        // Of a mesh its clips' looks have to be there too.
        _game.Write("art.cfg", Touch + "[ready]\nmeshes = ann, ben\n");
        Assert.Equal(1, Times("troupe:sways: ", Ready("kept=true").Text));
    }

    [Fact]
    public void Who_weighs_otherwise_is_one_look_for_all_until_the_game_does_it()
    {
        _game.Write("art.cfg", Touch + "[mass]\nben = 2\n");
        Assert.Equal(1, Times("others.mass: the same motion on bodies that weigh otherwise (troupe 1): ben 2", Ready("troupe:sways").Text));
        Not("mass", Ready("ben:sways").Text);
        _game.Write("art.cfg", Touch + "[mass]\nben = 2\n\n[motion troupe:*]\nmass = game\n");
        var games = Ready("troupe:sways").Text;
        Not("others.mass", games);
        Has("others (the game itself gives it the weight of ben 2: art.cfg [motion troupe:*] mass = game)", games);
    }

    [Fact]
    public void The_games_own_looks_are_asked_there_too()
    {
        _game.Write("art.cfg", Touch + Own);
        Has("game.aim", Ready("troupe:sways").Text);
        var ben = Ready("ben:sways").Text;
        Not("game.aim", ben);
        Has("game.size (ben fits)", ben);
        Has("game.big", ben);
    }
}
