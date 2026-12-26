//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Every pose of every clip is, to the number, what a program that has seen nothing makes of it: after edits, checks and a save of a
//  mesh with a parent, and after its parent, its clips, art.cfg and the baked files were changed from outside. A clip that can't be
//  read is told, and nothing of that is kept.
//

using System.Numerics;
using System.Text.RegularExpressions;
using ArtTool.Speed;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class KeptPosesTests
{
    private const string Child = "wearer";

    // The walker, and one that stands on its bones and has one of its own.
    private static TestGame Game(int clips)
    {
        var game = new TestGame();
        foreach (var (path, text) in SpeedBody.Game.Concat(SpeedBody.Files(parts: 4, clips: clips))) game.Write(path, text);
        var mesh = File.ReadAllText(Path.Combine(game.Root, "assets", SpeedBody.Name + ".mesh"));
        mesh = Regex.Replace(mesh, @"bones \{\n.*?\n\}\nclips \{\n.*?\n\}\n", "bones {\n    bone Cap_L parent=LeftArm { head 0.2 1.45 0; length 0.1 }\n    bone Cap_R parent=RightArm { head -0.2 1.45 0; length 0.1 }\n}\n", RegexOptions.Singleline);
        game.Write($"assets/{Child}.mesh", mesh.Replace("version 1\n", $"version 1\nparent \"{SpeedBody.Name}.mesh\"\n", StringComparison.Ordinal));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a walker and who wears it");
        return game;
    }

    private static void Did(Answer answer) => Assert.False(answer.Failed, answer.Text);
    private static void Edit(TestGame game, string step) => Did(game.Call("edit", Child, "do=" + step, "picture=false"));

    private static void Change(TestGame game, string file, string from, string to)
    {
        var text = File.ReadAllText(Path.Combine(game.Root, file));
        Assert.Contains(from, text);
        game.Write(file, text.Replace(from, to, StringComparison.Ordinal));
    }

    // Each clip's joints in every frame, and where its skin is in a few.
    private static Dictionary<string, UInt128> PosesOf(Model model)
    {
        var all = new Dictionary<string, UInt128>();
        foreach (var clip in model.Played)
        {
            var take = model.Take(clip);
            var (pose, offsets, key) = (new JointPose[take.Mesh.JointCount], new JointPose[take.Mesh.JointCount], new KeyOf());
            for (var f = 0; f < take.Clip.FrameCount; f++)
            {
                take.Sample(f / take.Clip.SampleRate, pose, offsets);
                key.Add(pose);
                if (f % 10 == 0) key.Add(model.Pose(clip, f).SelectMany(s => s.Vertices).Select(v => v.Position).ToArray());
            }
            all[clip] = key.Done;
        }
        return all;
    }

    private static readonly (string What, Action<TestGame> Do)[] Steps =
    [
        ("nothing", _ => { }),
        ("delete", g => Edit(g, "delete faces:190-191")),
        ("fill", g => Edit(g, "fill faces:178,179,189,192,202,203")),
        ("plane", g => Edit(g, "plane faces:20 to=trunk_1")),
        ("save", g => Did(g.Call("save", Child))),
        ("a clip", g => Change(g, $"assets/{SpeedBody.Name}/move01.anim", "bone LeftLeg", "bone RightFoot")),
        ("the baked files", g => g.Write($"artifacts/assets/skinnedmesh/{Child}", "another's")),
        ("the clip back", g => Change(g, $"assets/{SpeedBody.Name}/move01.anim", "bone RightFoot", "bone LeftLeg")),
        ("the parent", g => Change(g, $"assets/{SpeedBody.Name}.mesh", "bone LeftLeg parent=LeftUpLeg { head 0.1 0.5 0;", "bone LeftLeg parent=LeftUpLeg { head 0.1 0.45 0.02;")),
        ("the turns", g => g.Write("art.cfg", SpeedBody.Game["art.cfg"] + "\n[turns]\ncaps = Cap_L, Cap_R\ntwist = cap 0.45, arm 0.78\n")),
        ("the front", g => g.Write("art.cfg", SpeedBody.Game["art.cfg"] + "\n[look]\nfront = -z\n")),
    ];

    [Fact]
    public void Every_pose_is_what_a_new_program_makes()
    {
        Kept.Clear();
        var (kept, anew) = (Session(true), Session(false));
        Assert.Equal(Steps.Length * 6, kept.Count);
        var unlike = kept.Where(k => anew[k.Key] != k.Value).Select(k => k.Key).ToArray();
        Assert.True(unlike.Length == 0, string.Join('\n', unlike));
        Assert.True(anew.Where(a => a.Key.Contains("move01")).Select(a => a.Value).Distinct().Count() >= 5, "the steps change no pose");
        Assert.NotEqual(anew["the parent: move01"], anew["the turns: move01"]);

        static Dictionary<string, UInt128> Session(bool keeps)
        {
            using var game = Game(clips: 6);
            var all = new Dictionary<string, UInt128>();
            foreach (var (what, act) in Steps)
            {
                act(game);
                if (keeps) game.Call("check", Child);
                else { Kept.Clear(); game.Studio.Forget(0); }
                NoZ.Art.Game.Begin();           // as each call does: else art.cfg is still what the last one saw
                foreach (var (clip, key) in PosesOf(game.Studio.Model(Child, game.Root))) all[$"{what}: {clip}"] = key;
            }
            return all;
        }
    }

    // The first who bake on a skeleton that nobody asked yet come at the same moment.
    [Fact]
    public void Clips_baked_side_by_side_are_those_baked_one_by_one()
    {
        using var game = Game(clips: SpeedBody.Clips);
        var one = Baked(_ => { });
        for (var time = 0; time < 200; time++) Assert.Equal(one, Baked(m => m.Bake(m.Played)));

        // All samples of each clip.
        Dictionary<string, UInt128> Baked(Action<Model> before)
        {
            Kept.Clear();
            game.Studio.Forget(0);
            var model = game.Studio.Model(Child, game.Root);
            before(model);
            return model.Played.ToDictionary(c => c, c => TakeKey.Of(model.Take(c)));
        }
    }

    [Fact]
    public void A_clip_that_cannot_be_read_is_told_and_not_kept()
    {
        using var game = Game(clips: 4);
        var file = Path.Combine(game.Root, "assets", SpeedBody.Name, "move02.anim");
        string Said(string call) => Regex.Replace(game.Call(call, call == "rig" ? [Child, "picture=false"] : [Child]).Text, @"(?m)^took: .*\n?|, [\d.]+ s", "");
        var (check, rig) = (Said("check"), Said("rig"));
        Assert.DoesNotContain("can't be read", check);

        var text = File.ReadAllText(file);
        foreach (var broken in new Action[] { () => File.Delete(file), () => File.WriteAllText(file, "bone {{{") })
        {
            broken();
            var without = game.Call("check", Child);
            Assert.Equal(2, without.Code);
            Assert.False(without.Failed, without.Text);
            Assert.Contains("1 clip can't be read", without.Text.Split('\n')[0]);
            Assert.Contains("NOT LOOKED AT: clip `move02`", without.Text);
            Assert.DoesNotContain(game.Root, without.Text);
            Assert.Contains("move02", Said("rig"));
        }

        File.WriteAllText(file, text);
        Assert.Equal(check, Said("check"));
        Assert.Equal(rig, Said("rig"));
    }

    private static string Untimed(string said) => Regex.Replace(said, @"(?m)^took: .*\n?|, [\d.]+ s\b", "");

    // `check` looks at a draft in the poses of its file, found again from that file: nobody has to have asked before, and what shows more comes beside.
    [Fact]
    public void An_edited_mesh_is_checked_in_the_poses_of_its_file_whoever_asks()
    {
        using var game = Game(clips: SpeedBody.Clips);
        var sights = Cameras.For(game.Studio.Model(Child, game.Root), Cameras.Of(game.Studio.Game, new Args([], game.Root)));
        var first = Faults.Poses(game.Studio.Model(Child, game.Root), 2, sights, out var looked);
        Assert.True(looked > 2 && first.Count == 2);
        foreach (var step in new[] { "delete faces:190-191", "move faces:20-40 by=0,0,0.05", "fill faces:178,179,189,192,202,203" })
        {
            Edit(game, step);
            var kept = Untimed(game.Call("check", Child, "poses=2").Text);
            Kept.Clear();
            game.Studio.Forget(0);
            Assert.Equal(kept, Untimed(game.Call("check", Child, "poses=2").Text));
            var (model, file) = (game.Studio.Model(Child, game.Root), game.Studio.At(Path.Combine(game.Root, "assets", Child + ".mesh"), "file"));
            Assert.Equal(first, Faults.Poses(model, file, 2, sights, sights, out _).Take(2));
        }
        // The same mesh shows nothing more than itself.
        var saved = game.Studio.At(Path.Combine(game.Root, "assets", Child + ".mesh"), "file");
        Assert.Equal(first, Faults.Poses(saved, saved, 2, sights, sights, out _));
    }

    // What was tried for a joint is known until an edit reaches it, and then it is what a new program finds.
    [Fact]
    public void A_step_is_tried_again_only_where_an_edit_reaches_it()
    {
        using var game = Game(clips: 2);
        Kept.Clear();
        int Tries(out string said) { var spent = Spent.Begin(); said = Untimed(game.Call("rig", SpeedBody.Name, "picture=false").Text); return spent.Times(Spent.Tried); }
        void Did(string step) => Assert.False(game.Call("edit", SpeedBody.Name, "do=" + step, "picture=false").Failed);
        Did("weights points near:0.1,0.5,0,0.2 bone:LeftUpLeg,LeftLeg smooth=50");
        var first = Tries(out var knee);
        Assert.Contains("LeftLeg", knee);
        Assert.True(first > 0, knee);
        // The head is far from the knee; a hand that hangs beside it is not, for a step there.
        Did("move points near:0,1.6,0.11,0.06 by=0,0,0.002");
        var again = Tries(out var far);
        Assert.True(again < first, $"{first} tries before, {again} after: {far}");
        Kept.Clear();
        game.Studio.Forget(0);
        Assert.Equal(far, Again());
        Did("move points near:0.1,0.55,0,0.08 by=0,0,0.002");
        Assert.True(Tries(out var near) > 0, near);
        Kept.Clear();
        game.Studio.Forget(0);
        Assert.Equal(near, Again());
        string Again() { Tries(out var said); return said; }
    }

    // So does a step that names its faces by number, unless one of them lies elsewhere or is another by then.
    [Fact]
    public void What_was_tried_for_faces_by_number_goes_by_what_lies_round_them()
    {
        using var game = Game(clips: 1);
        var knee = new System.Numerics.Vector3(0.1f, 0.5f, 0f);
        int Nearest(System.Numerics.Vector3 to)
        {
            var mesh = Now().Source;
            return mesh.Faces.Select((face, f) => (f, Far: face.Vertices.Min(v => System.Numerics.Vector3.Distance(mesh.Vertices[v], to)))).MinBy(f => f.Far).f;
        }
        Model Now() => game.Studio.Model(SpeedBody.Name, game.Root);
        UInt128 Key(params int[] faces) => Tried.There(game.Studio, Now(), "test", $"edit {SpeedBody.Name} do=\"weights faces:{string.Join(',', faces)} smooth=2\"", knee, 0);
        void Did(string step) => Assert.False(game.Call("edit", SpeedBody.Name, "do=" + step, "picture=false").Failed);
        var (there, head) = (Nearest(knee), Nearest(new(0f, 1.7f, 0f)));
        var (own, other) = (Key(there), Key(there, head));
        Did("move points near:0,1.6,0.11,0.06 by=0,0,0.002");
        Assert.Equal(own, Key(there));
        Assert.NotEqual(other, Key(there, head));
        Did("move points near:0.1,0.55,0,0.08 by=0,0,0.002");
        Assert.NotEqual(own, Key(there));
    }

    // Each triangle is held against the middle one of those round it.
    [Fact]
    public void The_middle_one_is_what_it_is_when_all_are_sorted()
    {
        var random = new Random(4);
        for (var n = 1; n < 200; n++)
        {
            var all = Enumerable.Range(0, n).Select(_ => random.Next(n) * 0.5f - 7f).ToArray();
            Assert.Equal(all.Order().ElementAt(n / 2), Skin.Middle([.. all]));
        }
    }

    // A joint an edit doesn't reach keeps what each clip was found to do to it: `rig` says what a new program says.
    [Fact]
    public void What_a_clip_strains_is_known_until_an_edit_reaches_the_joint()
    {
        using var game = Game(clips: 3);
        string Rig() => Untimed(game.Call("rig", SpeedBody.Name, "picture=false", "all=true").Text);
        Rig();
        foreach (var step in new[] { "weights points near:0.1,0.5,0,0.2 bone:LeftUpLeg,LeftLeg smooth=50", "move points near:0,1.6,0.11,0.06 by=0,0,0.002", "weights points near:0.2,1.2,0,0.05 to=RightLeg", "delete faces:190-191" })
        {
            Did(game.Call("edit", SpeedBody.Name, "do=" + step, "picture=false"));
            var kept = Rig();
            Kept.Clear();
            game.Studio.Forget(0);
            Assert.Equal(kept, Rig());
        }
    }

    // Written while a call is at it: what that call made goes by the clip's name, and is not what the next one gets with the file back.
    [Fact]
    public void A_clip_changed_and_put_back_within_a_call_leaves_nothing()
    {
        using var game = Game(clips: 3);
        Kept.Clear();
        var right = PosesOf(game.Studio.Model(Child, game.Root));
        Kept.Clear();
        game.Studio.Forget(0);
        var model = game.Studio.Model(Child, game.Root);
        Change(game, $"assets/{SpeedBody.Name}/move01.anim", "bone LeftLeg", "bone RightFoot");
        Assert.NotEqual(right["move01"], PosesOf(model)["move01"]);
        Change(game, $"assets/{SpeedBody.Name}/move01.anim", "bone RightFoot", "bone LeftLeg");
        Assert.Equal(right, PosesOf(game.Studio.Model(Child, game.Root)));
    }
}
