//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The search for a clip: what is measured of one, how words find it, and that nothing is passed over in
//  silence. The library is made here: GLB files of a skeleton twice the figure's size, key by key.
//

using System.Numerics;
using MeshConvert.Rig;
using MeshConvert.Tests;
using NoZ.Art;
using SixLabors.ImageSharp;
using Xunit;

namespace ArtTool.Tests;

public sealed class ClipsTests : IClassFixture<TestGame>
{
    private const float Size = 2f, Leg = 0.95f * Size;  // hips over the feet at rest
    private readonly TestGame _game;

    public ClipsTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, ".noz/art.cfg"))) return;
        game.Write("assets/doll.mesh", MotionTests.Figure("    clip high_catch \"doll/high_catch.anim\"\n    clip nap \"doll/nap.anim\"\n"));
        game.Write("assets/twin.mesh", MotionTests.Figure("    clip high_catch \"doll/high_catch.anim\"\n"));
        game.Write("assets/doll/high_catch.anim", MotionTests.Clip("fps=30 end=30", ("RightArm", "r 0 0 0 0; r 12 -150 0 0; r 30 -150 0 0")));
        game.Write("assets/doll/nap.anim", MotionTests.Clip("fps=30 end=30 loop=#true", ("Spine", "r 0 2 0 0; r 15 6 0 0; r 30 2 0 0")));
        game.Write(".noz/art.cfg", "[clips]\nfolders = .noz/bought\n");
        Bought("run/sprint.glb", (0, "translation", [0, 1], [0, 2, 0, 0, 2, 8]));
        Bought("run/strafe_left.glb", (0, "translation", [0, 1], [0, 2, 0, 6, 2, 0]));
        Bought("ball/catch_overhead.glb", Arm("LeftArm", 150f));
        Bought("ball/catch_low.glb", Arm("RightArm", 40f));
        Bought("turn.glb", (0, "rotation", [0, 0.5f, 1], [.. About(Vector3.UnitY, 0), .. About(Vector3.UnitY, 45), .. About(Vector3.UnitY, 90)]));
        game.Write(".noz/bought/index.csv", "file,use,description,grade\nball/catch_overhead.glb,catch,\"A high ball, taken with \"\"one\"\" hand\",good\nball/catch_low.glb,catch,A low ball,maybe\nrun/sprint.glb,move,Runs fast,good\n");
    }

    private static float[] About(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f) is var q ? [q.X, q.Y, q.Z, q.W] : [];
    private static int J(string bone) => Array.FindIndex(MotionTests.Bones, b => b.Name == bone);
    private static (int, string, float[], float[]) Arm(string arm, float up) => (J(arm), "rotation", [0, 0.4f, 1], [.. About(Vector3.UnitX, 0), .. About(Vector3.UnitX, -up), .. About(Vector3.UnitX, -up)]);

    private string Bought(string name, params (int Joint, string Path, float[] Times, float[] Values)[] channels)
    {
        var glb = new TestGlb();
        foreach (var (bone, parent, head) in MotionTests.Bones)
            glb.Joints.Add(new TestGlb.Joint { Name = bone, Parent = parent == null ? -1 : J(parent), Translation = Size * (head - (parent == null ? default : MotionTests.Bones[J(parent)].Head)) });
        glb.Animations.Add(("take", [.. channels.Select(c => new TestGlb.Channel { Joint = c.Joint, Path = c.Path, Times = c.Times, Values = c.Values })]));
        var path = _game.Write(".noz/bought/" + name, "");
        File.WriteAllBytes(path, glb.Build());
        return path;
    }

    private Facts Of(string name) => Facts.Of(SourceClip.Load(Path.Combine(_game.Root, ".noz/bought", name)));

    private static string[] Names(Answer answer) => [.. answer.Text.Split('\n').Where(l => l.Length > 3 && char.IsAsciiDigit(l[0]) && l.Contains(". ")).Select(l => l[(l.IndexOf(' ') + 1)..].Split(' ', ':')[0])];

    private void Refused(string why, string call, params string[] words)
    {
        var answer = _game.Call(call, words);
        Assert.True(answer.Failed);
        Assert.Contains(why, answer.Text);
    }

    [Theory]
    [InlineData("running", "run"), InlineData("runs", "run"), InlineData("catches", "catch"), InlineData("dribble", "dribbl"), InlineData("dribbling", "dribbl"), InlineData("pass", "pass"), InlineData("falling", "fall")]
    public void One_word_in_its_forms(string word, string stem) => Assert.Equal(stem, Search.Stem(word));

    [Fact]
    public void An_index_is_read_with_its_quotes()
    {
        var rows = Library.Csv("\uFEFFfile,said\r\na.glb,\"one, \"\"two\"\"\r\nthree\"\r\n\r\nb.glb,");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["a.glb", "one, \"two\"\r\nthree"], rows[1]);
        Assert.Equal(["b.glb", ""], rows[2]);
    }

    [Fact]
    public void Where_a_clip_goes_is_measured_in_legs()
    {
        var sprint = Of("run/sprint.glb");
        Assert.Equal(8f / Leg, sprint.Way, 2);
        Assert.Equal(8f / Leg, sprint.Speed, 2);
        Assert.Equal(0f, sprint.Heading, 0);
        Assert.True(sprint.Travels);
        Assert.Contains("ahead", sprint.Text(1f));
        var strafe = Of("run/strafe_left.glb");
        Assert.Equal(90f, strafe.Heading, 0);
        Assert.Contains(" left", strafe.Text(1f));
        Assert.Contains("strafe", strafe.Words);
    }

    [Fact]
    public void A_turn_a_hand_and_a_fall_are_measured()
    {
        var turn = Of("turn.glb");
        Assert.Equal(90f, turn.Turn, 0);
        Assert.False(turn.Travels);
        Assert.Contains("turns 90 left", turn.Text(1f));
        Assert.Equal(1, Of("ball/catch_overhead.glb").Hand);
        Assert.Equal(-1, Of("ball/catch_low.glb").Hand);

        var falls = Facts.Of(SourceClip.Load(Aside(() => Bought("falls.glb", (0, "translation", [0, 1], [0, 2, 0, 0, 0.3f, 0]), (0, "rotation", [0, 1], [.. About(Vector3.UnitX, 0), .. About(Vector3.UnitX, -85)])))));
        Assert.True(falls.LiesLast);
        Assert.False(falls.LiesFirst);
        Assert.Contains("ends lying", falls.Text(1f));
    }

    // Read, and gone from the library again.
    private static string Aside(Func<string> make)
    {
        var path = make();
        var aside = Path.Combine(Path.GetTempPath(), $"art_{Guid.NewGuid():N}.glb");
        File.Move(path, aside);
        return aside;
    }

    [Fact]
    public void Steps_in_place_are_no_way()
    {
        // Each foot goes back on the ground and forward through the air, by its hip joint alone.
        float[] Leg(bool first) => [.. new[] { 0, 1, 2, 3, 4 }.SelectMany(q => About(Vector3.UnitX, 35f * MathF.Cos(q * MathF.PI / 2f) * (first ? -1f : 1f)))];
        float[] Bend(bool first) => [.. new[] { 0, 1, 2, 3, 4 }.SelectMany(q => About(Vector3.UnitX, q == (first ? 3 : 1) ? 70f : 0f))];
        float[] times = [0, 0.2f, 0.4f, 0.6f, 0.8f];
        var clip = Aside(() => Bought("jog.glb", (J("LeftUpLeg"), "rotation", times, Leg(true)), (J("RightUpLeg"), "rotation", times, Leg(false)), (J("LeftLeg"), "rotation", times, Bend(true)), (J("RightLeg"), "rotation", times, Bend(false))));
        var jog = Facts.Of(SourceClip.Load(clip));
        Assert.True(jog.Loop);
        Assert.True(jog.InPlace);
        Assert.False(jog.Travels);
        Assert.Equal(0f, jog.Heading, 0);
        Assert.True(jog.Speed > 0.8f);
        // What its file says goes before.
        Assert.Equal(3f / 1.9f, Facts.Of(SourceClip.Load(clip), true, 3).Speed, 2);
    }

    [Fact]
    public void Nothing_asked_tells_what_there_is()
    {
        var text = _game.Call("clips").Text;
        Assert.Contains("library run, 2: sprint, strafe_left", text);
        Assert.Contains("the game's doll, 2: high_catch, nap", text);
    }

    [PictureFact]
    public void Words_find_the_games_and_the_librarys_on_one_sheet()
    {
        var answer = _game.Call("clips", "catch high", "on=doll");
        Assert.False(answer.Failed, answer.Text);
        Assert.Equal(["doll", "ball/catch_overhead.glb"], Names(answer)[..2]);
        Assert.Contains("the same, twin:high_catch", answer.Text);
        Assert.Contains("A high ball, taken with \"one\" hand", answer.Text);
        Assert.DoesNotContain("sprint", answer.Text);
        Assert.DoesNotContain("NOT LOOKED AT", answer.Text);
        using var sheet = Image.Load(Assert.Single(answer.Pictures));
        Assert.True(sheet.Width > 600);
        Assert.StartsWith(Path.Combine(_game.Root, ".noz"), Path.GetFullPath(answer.Pictures[0]));
    }

    [PictureFact]
    public void Measures_have_to_hold()
    {
        // On him the bought run goes half as far as on its own body.
        Assert.Equal(["run/sprint.glb", "run/strafe_left.glb"], Names(_game.Call("clips", "travels", "from=library", "on=doll")).Order());
        Assert.Equal(["run/sprint.glb"], Names(_game.Call("clips", "speed > 3.5", "from=library", "on=doll")));
        Assert.Equal(["ball/catch_overhead.glb"], Names(_game.Call("clips", "catch left hand", "from=library", "on=doll")));
        Assert.Equal(["turn.glb"], Names(_game.Call("clips", "turn>70", "from=library", "on=doll")));
        var none = _game.Call("clips", "catch speed>20", "on=doll");
        Assert.True(none.Failed);
        Assert.Empty(none.Pictures);
        Assert.Contains("none of them the measures", none.Text);
        Refused("a measure is one of", "clips", "height>3", "on=doll");
    }

    [PictureFact]
    public void An_approved_clip_comes_first()
    {
        _game.Write("art.cfg", "[approved]\ncatches = twin:high_catch\n");
        try
        {
            var text = _game.Call("clips", "high catch", "on=doll", "from=game").Text;
            Assert.Contains("1. twin:high_catch (the game's, approved)", text);
        }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }

    [PictureFact]
    public void What_cannot_be_read_is_told()
    {
        var broken = _game.Write(".noz/bought/ball/catch_broken.glb", "no clip");
        var mesh = _game.Write("assets/gone.mesh", MotionTests.Figure("    clip catch_gone \"gone/catch.anim\"\n"));
        try
        {
            var some = _game.Call("clips", "catch", "on=doll");
            Assert.False(some.Failed, some.Text);
            Assert.Contains("NOT LOOKED AT, 2", some.Text);
            Assert.Contains("ball/catch_broken.glb: ", some.Text);
            Assert.Contains("gone:catch_gone: ", some.Text);
            var none = _game.Call("clips", "broken", "on=doll", "from=library");
            Assert.True(none.Failed);
            Assert.Contains("NOT LOOKED AT, 1", none.Text);
        }
        finally { File.Delete(broken); File.Delete(mesh); }
    }

    [PictureFact]
    public void A_clip_of_the_library_is_taken_by_every_call()
    {
        var answer = _game.Call("look", "doll", "clip=run/sprint.glb");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("sprint", answer.Text);
        Refused("no clip file", "look", "doll", "clip=run/none.glb");
    }

    [Fact]
    public void A_worktree_has_the_main_ones_folders()
    {
        var tree = Path.Combine(_game.Root, ".noz", "tree");
        _game.Git("worktree", "add", "-q", "--detach", tree);
        try { Assert.Equal([Path.Combine(_game.Root, ".noz", "bought")], new Library(new Game(tree)).Folders, StringComparer.OrdinalIgnoreCase); }
        finally { _game.Git("worktree", "remove", "--force", tree); }
    }

    [Fact]
    public void A_PC_without_a_library_is_told_how_to_name_one()
    {
        var file = Path.Combine(_game.Root, ".noz/art.cfg");
        var text = File.ReadAllText(file);
        File.Delete(file);
        try
        {
            Assert.Contains("[clips] in .noz/art.cfg", _game.Call("clips").Text);
            Refused("names no clip library", "clips", "catch", "from=library");
            File.WriteAllText(file, "[clips]\nfolders = .noz/nowhere\n");
            Refused("no folder", "clips");
        }
        finally { File.WriteAllText(file, text); }
    }
}
