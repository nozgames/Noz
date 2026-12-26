//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Clips on a figure of boxes with a person's bones: what is measured, which moments are chosen, which
//  clip a name means and what is said to be different. Its clips are written here, key by key.
//

using System.Numerics;
using System.Text;
using NoZ;
using NoZ.Art;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class MotionTests : IClassFixture<TestGame>
{
    private readonly TestGame _game;

    // Joint, parent, head. Every one rests turned as the world is, so an angle in a clip is about the world's axes.
    internal static readonly (string Name, string? Parent, Vector3 Head)[] Bones =
    [
        ("Hips", null, new(0, 1, 0)), ("Spine", "Hips", new(0, 1.1f, 0)), ("Spine1", "Spine", new(0, 1.2f, 0)), ("Spine2", "Spine1", new(0, 1.3f, 0)), ("Neck", "Spine2", new(0, 1.5f, 0)), ("Head", "Neck", new(0, 1.6f, 0)),
        ("LeftArm", "Spine2", new(0.2f, 1.45f, 0)), ("LeftForeArm", "LeftArm", new(0.2f, 1.2f, 0)), ("LeftHand", "LeftForeArm", new(0.2f, 0.95f, 0)),
        ("RightArm", "Spine2", new(-0.2f, 1.45f, 0)), ("RightForeArm", "RightArm", new(-0.2f, 1.2f, 0)), ("RightHand", "RightForeArm", new(-0.2f, 0.95f, 0)),
        ("LeftUpLeg", "Hips", new(0.1f, 0.95f, 0)), ("LeftLeg", "LeftUpLeg", new(0.1f, 0.5f, 0)), ("LeftFoot", "LeftLeg", new(0.1f, 0.05f, 0)),
        ("RightUpLeg", "Hips", new(-0.1f, 0.95f, 0)), ("RightLeg", "RightUpLeg", new(-0.1f, 0.5f, 0)), ("RightFoot", "RightLeg", new(-0.1f, 0.05f, 0)),
    ];

    private static readonly int[][] Sides = [[0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7]];

    internal static string Figure(string clips, float size = 1f, string rot = "")
    {
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in Bones)
            text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X * size} {head.Y * size} {head.Z * size}{rot}; length 0.1 }}\n"));
        text.Append("}\nclips {\n" + clips + "}\nvertices {\n");
        foreach (var (name, _, head) in Bones)
        {
            // A foot reaches down to the floor and ahead.
            var foot = name.EndsWith("Foot", StringComparison.Ordinal);
            var (low, high) = foot ? (new Vector3(-0.04f, -0.05f, -0.05f), new Vector3(0.04f, 0.05f, 0.15f)) : (new Vector3(-0.04f), new Vector3(0.04f));
            foreach (var z in new[] { high.Z, low.Z })
                foreach (var (x, y) in new[] { (low.X, low.Y), (high.X, low.Y), (high.X, high.Y), (low.X, high.Y) })
                    text.Append(FormattableString.Invariant($"    v {(head.X + x) * size} {(head.Y + y) * size} {(head.Z + z) * size} {{ w {name} 1 }}\n"));
        }
        text.Append("}\nfaces part=figure {\n");
        for (var box = 0; box < Bones.Length; box++)
            foreach (var side in Sides) text.Append($"    f {string.Join(' ', side.Select(v => v + box * 8))} gradient={(Bones[box].Name == "Head" ? "red" : "green")}\n");
        return text.Append("}\n").ToString();
    }

    internal static string Clip(string header, params (string Bone, string Keys)[] bones) =>
        $"version 1\nanim {header}\n" + string.Concat(bones.Select(b => $"bone {b.Bone} {{\n" + string.Concat(b.Keys.Split(';').Select(k => $"    {k.Trim()}\n")) + "}\n"));

    private const string Listed = "    clip stand \"doll/stand.anim\"\n    clip wide \"doll/wide.anim\"\n    clip belt \"doll/belt.anim\"\n    clip wave \"doll/wave.anim\"\n    clip go \"doll/go.anim\"\n";

    public MotionTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/doll.mesh"))) return;
        game.Write("assets/doll.mesh", Figure(Listed));
        game.Write("assets/doll/stand.anim", Clip("fps=30 end=30 loop=#true", ("Hips", "t 0 0 0 0")));
        // Legs out by 20 degrees, a bow of 25.
        game.Write("assets/doll/wide.anim", Clip("fps=30 end=30 loop=#true", ("LeftUpLeg", "r 0 0 0 20"), ("RightUpLeg", "r 0 0 0 -20"), ("Spine", "r 0 25 0 0")));
        // Both feet stand and go back under him by 0.6 m in the second: a clip in place that says it goes 0.6 m/s.
        const string back = "r 0 0 0 0";
        game.Write("assets/doll/belt.anim", Clip("fps=30 end=10 root_speed=0.6", ("Hips", "t 0 0 0 0; t 10 0 0 -0.2"), ("Spine", back)));
        // The right hand goes up fast at the end of a rest; a marker where it is at its top. At 24 frames, not the asset's 30.
        game.Write("assets/doll/wave.anim", Clip("fps=24 end=24", ("RightArm", "r 0 0 0 0; r 8 0 0 0; r 12 -150 0 0; r 24 -150 0 0")).Replace("bone", "markers {\n    marker top 12\n}\nbone", StringComparison.Ordinal));
        game.Write("assets/doll/go.anim", Clip("fps=30 end=30", ("Hips", "t 0 0 0 0; t 30 0 0 3")));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a doll");
    }

    private Motion Motion(string clip, string mesh = "doll") => NoZ.Art.Motion.Of(_game.Studio, _game.Studio.Model(mesh, _game.Root), clip, new Args([], _game.Root));
    private static float Value(Motion motion, string name) => MotionWords.Figures(motion).First(f => f.Name == name).Value;

    [Fact]
    public void A_stance_is_told_in_numbers()
    {
        var stand = Motion("stand");
        Assert.True(stand.Still);
        Assert.Equal(20f, Value(stand, "feet apart"), 1);
        Assert.Equal(0f, Value(stand, "knees bent"), 1);
        Assert.Equal(100f, Value(stand, "hips high"), 1);
        Assert.Equal(0f, Value(stand, "leans"), 1);
        Assert.Single(stand.Choose());

        var wide = Motion("wide");
        Assert.Equal(20f + 2f * 90f * MathF.Sin(20f * MathF.PI / 180f), Value(wide, "feet apart"), 0);
        Assert.True(Value(wide, "leans") > 15f);
        var unlike = MotionWords.Unlike(wide, stand);
        Assert.Contains(unlike, l => l.StartsWith("the feet are wider apart", StringComparison.Ordinal));
        Assert.Contains(unlike, l => l.StartsWith("leans further forward", StringComparison.Ordinal));
        Assert.Contains("(20)", MotionWords.Line(wide, stand));
        Assert.Empty(MotionWords.Unlike(stand, stand));
    }

    [Fact]
    public void Another_bodys_lengths_are_told_at_this_ones_size()
    {
        _game.Write("assets/giant.mesh", Figure("    clip stand \"doll/stand.anim\"\n", size: 2f));
        var giant = Motion("stand", "giant");
        Assert.Equal(40f, Value(giant, "feet apart"), 1);
        Assert.Empty(MotionWords.Unlike(Motion("stand"), giant));
    }

    // Legs a fifth longer lift the hips, and he stands no other way by it.
    [Fact]
    public void Longer_legs_are_no_higher_hips()
    {
        _game.Write("assets/tall.mesh", System.Text.RegularExpressions.Regex.Replace(Figure("    clip stand \"doll/stand.anim\"\n"), "(?m)^( *bone (?!LeftFoot|RightFoot).*head [^ ]+ )([^ ]+)", m => m.Groups[1].Value + (float.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) + 0.2f).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(120f, Value(Motion("stand", "tall"), "hips high"), 0);
        Assert.DoesNotContain(MotionWords.Unlike(Motion("stand", "tall"), Motion("stand")), l => l.StartsWith("the hips", StringComparison.Ordinal));
        Assert.DoesNotContain(ClipFaults.Unlike(Motion("stand", "tall"), [Motion("stand")]) ?? [], l => l.StartsWith("the hips", StringComparison.Ordinal));
    }

    [Fact]
    public void A_foot_slides_against_the_ground_that_the_game_moves()
    {
        var belt = Motion("belt");
        Assert.Equal(2, belt.Feet.Length);
        Assert.All(belt.Feet, f => Assert.InRange(f.Worst, 0f, 0.005f));
        _game.Write("assets/doll/skid.anim", File.ReadAllText(Path.Combine(_game.Root, "assets/doll/belt.anim")).Replace(" root_speed=0.6", ""));
        var skid = Motion("assets/doll/skid.anim");
        Assert.All(skid.Feet, f => Assert.InRange(f.Worst, 0.18f, 0.21f));
        Assert.Contains(skid.Course.Bars, b => b.Spans.Any(s => s.Fault == "slides 20 cm"));
        // A loop that says no speed: the feet's own, and it is said.
        _game.Write("assets/doll/silent.anim", File.ReadAllText(Path.Combine(_game.Root, "assets/doll/belt.anim")).Replace(" root_speed=0.6", " loop=#true"));
        var silent = Motion("assets/doll/silent.anim");
        Assert.True(silent.Guessed);
        Assert.Equal(0.6f, silent.Belt.Length(), 2);
        Assert.Contains("no root_speed", Look.Describe(silent));
        Assert.Contains("does not close", Look.Describe(silent) + (silent.Seam == null ? " does not close" : ""));
    }

    [Fact]
    public void The_moments_are_the_motions_own_by_its_own_frames()
    {
        var wave = Motion("wave");
        var picks = wave.Choose();
        Assert.Equal((0f, 1f), (picks[0].Time, picks[^1].Time));
        Assert.Contains(picks, p => p.Label == "top" || p.Label == "R hand fast");
        var top = wave.Course.Marks.Single();
        Assert.Equal("12", wave.Course.Call(top.Time));
        Assert.InRange(wave.Course.Picks.First(p => p.Label == "R hand fast").Time, 8f / 24f, 12f / 24f);
        Assert.DoesNotContain(wave.Course.Picks, p => p.Label == "L hand fast");
        Assert.True(Motion("go").Travels);
    }

    [Fact]
    public void A_clip_is_found_by_name_file_mesh_and_revision()
    {
        Assert.Equal(30f, Motion("stand").Take.Last);
        Assert.Equal(30f, Motion("doll:stand").Take.Last);
        Assert.Contains("wave", Assert.Throws<ArtException>(() => Motion("jump")).Message);
        Assert.Contains("no clip file", Assert.Throws<ArtException>(() => Motion("jump.anim")).Message);

        var path = Path.Combine(_game.Root, "assets/doll/stand.anim");
        var was = File.ReadAllText(path);
        try
        {
            File.WriteAllText(path, was.Replace("end=30", "end=60"));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
            Assert.Equal(60f, Motion("stand").Take.Last);
            Assert.Equal(30f, Motion("stand@HEAD").Take.Last);
            Assert.Equal(30f, Motion("stand", "doll@HEAD").Take.Last);
            Assert.Contains("its clips: stand", _game.Call("compare", "doll").Text);
        }
        finally { File.WriteAllText(path, was); File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(4)); }

        // A mesh on this one, without a clip it has: the parent's is found and said to be.
        _game.Write("assets/kid.mesh", "version 1\nparent \"doll.mesh\"\nclips {\n    hide wide\n}\n");
        var wide = Motion("wide", "kid");
        Assert.Contains("parent", wide.Note);
    }

    [Fact]
    public void A_clip_of_another_skeleton_is_put_onto_this_one_and_nothing_of_the_game_is_written()
    {
        // The same figure with its bones resting turned: its keys mean something else here.
        _game.Write("assets/other.mesh", Figure("    clip bow \"other/bow.anim\"\n", rot: "; rot 0 90 0"));
        _game.Write("assets/other/bow.anim", Clip("fps=30 end=30", ("Spine", "r 0 0 0 0; r 30 0 0 40")));
        string[] Files() => [.. Directory.GetFiles(Path.Combine(_game.Root, "assets"), "*", SearchOption.AllDirectories).Order().Select(f => f + File.GetLastWriteTimeUtc(f).Ticks)];
        var before = Files();
        var (theirs, ours) = (Motion("bow", "other"), Motion("other:bow"));
        Assert.Contains("another skeleton", ours.Note);
        var tilt = theirs.At[^1][theirs.Joint("head")] - ours.At[^1][ours.Joint("head")];
        Assert.True(tilt.Length() < 0.02f, $"{tilt}");
        Assert.Equal(before, Files());
    }

    [Fact]
    public void What_is_different_is_said_in_words()
    {
        var lines = new MotionChange(Motion("stand"), Motion("wide")).Lines;
        Assert.Contains(lines, l => l.StartsWith("the feet are wider apart", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.StartsWith("furthest from where they were", StringComparison.Ordinal));
        var same = new MotionChange(Motion("wave"), Motion("wave"));
        Assert.Empty(same.Lines);
        Assert.Equal("", same.Small);
        var shorter = new MotionChange(Motion("go"), Motion("belt")).Lines;
        Assert.Contains(shorter, l => l.StartsWith("0.67 s shorter", StringComparison.Ordinal));
    }

    // What no joint's place tells, and what a clip's file says beside its keys: "no difference" is said of none of it.
    [Fact]
    public void Nothing_that_is_other_is_called_the_same()
    {
        const string arm = "r 0 0 0 0; r 15 -60 0 0; r 30 0 0 0";
        string[] names = ["base", "roll", "little", "slow", "size", "aside", "marks", "rate", "back"];
        _game.Write("assets/puppet.mesh", Figure(string.Concat(names.Select(n => $"    clip {n} \"puppet/{n}.anim\"\n"))));
        void Write(string name, string header = "fps=30 end=30 root_speed=1", string hand = "r 0 0 0 0", string more = "", string marks = "marker hit 10; marker hit 20", params (string, string)[] others) =>
            _game.Write($"assets/puppet/{name}.anim", Clip(header, [("RightArm", arm), ("RightHand", hand), .. others]).Replace("bone RightArm", $"markers {{\n    {marks.Replace("; ", "\n    ")}\n}}\nbone RightArm", StringComparison.Ordinal) + more);
        Write("base");
        Write("roll", hand: "r 0 0 0 0; r 10 0 0 0; r 15 0 93 0; r 20 0 0 0; r 30 0 0 0");
        Write("little", hand: "r 0 0 0.4 0");
        Write("slow", header: "fps=30 end=30 root_speed=1.1");
        Write("size", others: ("Head", "s 0 1; s 15 1.2; s 30 1"));
        Write("aside", others: ("Hips", "t 0 0.05 0 0"));
        Write("marks", marks: "marker hit 10; marker hit 24");
        Write("rate", header: "fps=24 end=24 root_speed=1", marks: "marker hit 8; marker hit 16");
        Write("back", header: "fps=30 end=30 root_speed=1 direction=back");

        MotionChange Against(string clip) => new(Motion("base", "puppet"), Motion(clip, "puppet"));
        var roll = Against("roll");
        Assert.StartsWith("most turned against what carries it: RightHand 93 degrees about its length at 15, from ", Assert.Single(roll.Lines));
        Assert.True(roll.Hidden);
        Assert.Equal(0.5f, roll.Turned!.Value.Time, 3);
        // The arm that swings carries it: its turn is the hand's own.
        Assert.DoesNotContain("Arm", roll.Lines[0]);

        var little = Against("little");
        Assert.Empty(little.Lines);
        Assert.Equal("RightHand 0.4 degrees", little.Small);
        Assert.Equal("root_speed 1.1 instead of 1", Assert.Single(Against("slow").Lines));
        Assert.Contains("another size: Head 20 % larger at 15", Against("size").Lines);
        Assert.Contains("he is elsewhere over the ground: 5 cm at 0", Against("aside").Lines);
        Assert.Equal("`hit` at 0.33, 0.80 s instead of 0.33, 0.67", Assert.Single(Against("marks").Lines));
        Assert.Contains("24 frames a second instead of 30", Against("rate").Lines);
        Assert.Contains("its direction is back instead of forward", Against("back").Lines);
    }

    [PictureFact]
    public void A_turn_that_no_place_tells_is_shown_close()
    {
        const string arm = "r 0 0 0 0; r 15 -60 0 0; r 30 0 0 0";
        _game.Write("assets/carrier.mesh", Figure("    clip carry \"carrier/carry.anim\"\n    clip mended \"carrier/mended.anim\"\n"));
        _game.Write("assets/carrier/carry.anim", Clip("fps=30 end=30", ("RightArm", arm)));
        _game.Write("assets/carrier/mended.anim", Clip("fps=30 end=30", ("RightArm", arm), ("RightHand", "r 0 0 40 0")));
        var turned = _game.Call("compare", "carrier", "clip=mended", "with=carry", "view=front,right");
        Assert.Contains("RightHand 40 degrees about its length at 0, all through", turned.Text);
        using var close = Image.Load<Rgba32>(Assert.Single(turned.Pictures));
        using var whole = _game.Picture("compare", "carrier", "clip=mended", "with=carry", "view=front,right", "frame=0");
        Assert.True(close.Height > whole.Height, "nothing close under the whole");

        // The same is said to be, with what was looked at.
        var same = _game.Call("compare", "carrier", "clip=carry", "with=carry").Text;
        Assert.Contains("no difference to carry\n", same);
        Assert.Contains("Not looked at", same);
    }

    // What a mesh's file holds beside its surface.
    [Fact]
    public void A_bone_that_rests_elsewhere_is_a_difference()
    {
        _game.Write("assets/one.mesh", Figure(""));
        _game.Write("assets/two.mesh", Figure("").Replace("bone Head parent=Neck { head 0 1.6 0", "bone Head parent=Neck { head 0 1.62 0", StringComparison.Ordinal));
        Assert.Contains("also other in the file, and not told here how: bones", _game.Call("compare", "two", "with=one", "words=1").Text);
        Assert.Contains("no difference", _game.Call("compare", "one", "with=one", "words=1").Text);
    }

    [PictureFact]
    public void A_motion_sheet_has_both_views_and_the_strip()
    {
        var answer = _game.Call("look", "doll", "clip=wave", "neighbour=stand");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("unlike stand", answer.Text);
        using (var sheet = Image.Load<Rgba32>(Assert.Single(answer.Pictures)))
        {
            Assert.InRange(sheet.Width, 700, Sheet.Side);
            Assert.InRange(sheet.Height, 400, Sheet.Side + 60);
            // The feet's bars, the left one's blue and the right one's orange, as wide as the clip is long.
            int Row(Func<Rgba32, bool> ink) => Enumerable.Range(0, sheet.Height).Max(y => Enumerable.Range(230, sheet.Width - 230).Count(x => ink(sheet[x, y])));
            Assert.True(Row(p => p.B > 240 && p.R < 100) > 400);
            Assert.True(Row(p => p.R > 240 && p.B < 70) > 400);
        }
        Assert.False(_game.Call("look", "doll", "clip=wave,go").Failed);
        Assert.False(_game.Call("look", "doll", "clip=wave", "frame=12", "close=RightHand").Failed);
        Assert.False(_game.Call("look", "box", "doll", "clip=wave").Text.Contains("failed", StringComparison.Ordinal));
        Assert.True(_game.Call("look", "doll", "neighbour=stand").Failed);
        var two = _game.Call("compare", "doll", "clip=wide", "with=stand");
        Assert.Contains("wider apart", two.Text);
        Assert.Single(two.Pictures);
        Assert.Contains("no difference", _game.Call("compare", "doll", "clip=wide").Text);
    }

    [Fact]
    public void A_clip_of_two_revisions_is_compared()
    {
        void Commit() { _game.Git("add", "-A", "assets"); _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a step"); }
        string Compared(string mesh, params string[] words) => _game.Call("compare", [mesh, .. words, "words=1"]).Text;
        string Bow(int by) => Clip("fps=30 end=30 loop=#true", ("Spine", $"r 0 {by} 0 0"));
        _game.Write("assets/twin/bow.anim", Bow(5));
        Commit();
        _game.Write("assets/twin.mesh", Figure("    clip bow \"twin/bow.anim\"\n"));
        Commit();
        _game.Write("assets/twin/bow.anim", Bow(40));
        Commit();
        _game.Write("assets/twin/bow.anim", Bow(5));
        var bow = Compared("twin@HEAD", "clip=bow", "with=HEAD~1");
        Assert.StartsWith("twin@HEAD bow against HEAD~1 (last changed in ", bow);
        Assert.Contains("leans further forward", bow);
        Assert.Contains("leans further forward", Compared("twin@HEAD", "shots=bow:3 left", "with=HEAD~1"));
        Assert.Contains("no difference to HEAD~1", Compared("twin", "clip=bow", "with=HEAD~1"));
        Assert.Contains("its clips: bow", Compared("twin@HEAD", "with=HEAD~1"));
        // The clip was there before the mesh was.
        Assert.Contains("against HEAD~2, on the later mesh", Compared("twin@HEAD", "clip=bow", "with=HEAD~2"));
        Assert.Contains("git has no bow.anim at `HEAD~3`: it did not exist then", Compared("twin@HEAD", "clip=bow", "with=HEAD~3"));
    }

    [PictureFact]
    public void Moments_of_several_clips_stand_on_one_sheet()
    {
        var answer = _game.Call("look", "doll", "clip=wide:5@front,wave:12@left", "size=200");
        Assert.False(answer.Failed, answer.Text);
        Assert.Single(answer.Pictures);
        answer = _game.Call("look", "doll", "shots=wave:12 left close=RightHand; front");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("has no clip `jump`", _game.Call("look", "doll", "shots=jump:3 left").Text);
        // Against another clip's version: the same moments, what is different in words.
        Assert.Contains("no difference", _game.Call("compare", "doll", "clip=wide:5@front").Text);
    }
}
