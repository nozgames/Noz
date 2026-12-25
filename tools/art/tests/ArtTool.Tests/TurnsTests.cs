//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Arms whose turn the game shares (art.cfg [turns]), on a made-up body of tubes with shoulders and their caps: a clip is
//  shown and judged with the turn shared, a take as it is, and what is wrung all the same is still found.
//

using System.Numerics;
using System.Text;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class TurnsTests : IClassFixture<TestGame>
{
    private const string Twist = "[turns]\ncaps = Cap_L, Cap_R\ntwist = cap 0.45, arm 0.78\n";
    private static readonly (string Name, string? Parent, Vector3 Head)[] Bones =
    [
        ("Hips", null, new(0f, 1f, 0f)), ("Spine2", "Hips", new(0f, 1.3f, 0f)),
        ("LeftShoulder", "Spine2", new(0.05f, 1.5f, 0f)), ("LeftArm", "LeftShoulder", new(0.2f, 1.5f, 0f)), ("Cap_L", "LeftArm", new(0.2f, 1.5f, 0f)), ("LeftForeArm", "LeftArm", new(0.5f, 1.5f, 0f)), ("LeftHand", "LeftForeArm", new(0.75f, 1.5f, 0f)),
        ("RightShoulder", "Spine2", new(-0.05f, 1.5f, 0f)), ("RightArm", "RightShoulder", new(-0.2f, 1.5f, 0f)), ("Cap_R", "RightArm", new(-0.2f, 1.5f, 0f)), ("RightForeArm", "RightArm", new(-0.5f, 1.5f, 0f)), ("RightHand", "RightForeArm", new(-0.75f, 1.5f, 0f)),
    ];

    private readonly TestGame _game;

    // Two arms straight out, each a tube from its collar bone to its hand. capped: the shoulder's skin hangs on the cap.
    private static string Arms(bool capped, float over = 0.06f)
    {
        const int Sides = 12, Rows = 36;
        const float From = 0.05f, To = 0.85f, Thick = 0.05f;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n    clip turn \"arms/turn.anim\"\n    clip far \"arms/far.anim\"\n    clip hand \"arms/hand.anim\"\n    clip still \"arms/still.anim\"\n}\nvertices {\n");
        var faces = new StringBuilder("}\nfaces part=arms {\n");
        for (var arm = 0; arm < 2; arm++)
        {
            var (side, way) = arm == 0 ? ("Left", 1f) : ("Right", -1f);
            (string Bone, float At, float Over)[] chain = capped
                ? [(side + "Shoulder", 0f, 0f), (arm == 0 ? "Cap_L" : "Cap_R", 0.2f, over), (side + "Arm", 0.34f, 0.06f), (side + "ForeArm", 0.5f, 0.06f), (side + "Hand", 0.75f, 0.06f)]
                : [(side + "Shoulder", 0f, 0f), (side + "Arm", 0.2f, 0.06f), (side + "ForeArm", 0.5f, 0.06f), (side + "Hand", 0.75f, 0.06f)];
            for (var row = 0; row <= Rows; row++)
            {
                var along = From + (To - From) * row / Rows;
                var on = Array.FindLastIndex(chain, c => c.Over == 0f || along > c.At - c.Over);
                var share = on == 0 ? 1f : Math.Clamp((along - chain[on].At + chain[on].Over) / (2f * chain[on].Over), 0f, 1f);
                var weights = share >= 0.999f ? $"w {chain[on].Bone} 1" : FormattableString.Invariant($"w {chain[on - 1].Bone} {1f - share:0.###}; w {chain[on].Bone} {share:0.###}");
                for (var s = 0; s < Sides; s++)
                    text.Append(FormattableString.Invariant($"    v {way * along:0.#####} {1.5f + Thick * MathF.Sin(s * MathF.Tau / Sides):0.#####} {Thick * MathF.Cos(s * MathF.Tau / Sides):0.#####} {{ {weights} }}\n"));
            }
            int V(int row, int s) => arm * (Rows + 1) * Sides + row * Sides + s % Sides;
            for (var row = 0; row < Rows; row++)
                for (var s = 0; s < Sides; s++)
                {
                    int[] face = [V(row, s), V(row + 1, s), V(row + 1, s + 1), V(row, s + 1)];
                    faces.Append($"    f {string.Join(' ', arm == 0 ? face : face.Reverse())} gradient=green\n");
                }
            foreach (var row in new[] { 0, Rows })
            {
                var end = Enumerable.Range(0, Sides).Select(s => V(row, s));
                faces.Append($"    f {string.Join(' ', row == 0 == (arm == 0) ? end.Reverse() : end)} gradient=red\n");
            }
        }
        return text.ToString() + faces + "}\n";
    }

    public TurnsTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/arms.mesh"))) return;
        game.Write("assets/arms.mesh", Arms(capped: true));
        game.Write("assets/bare.mesh", Arms(capped: false));
        // The same with something on the ground: as high as a person, by which it goes how far round a joint one measures, and soft at the shoulder.
        var arms = Arms(capped: true, over: 0.12f);
        game.Write("assets/standing.mesh", arms.Replace("}\nfaces part=arms {\n", "    v 0 0 0 { w Hips 1 }\n    v 0.1 0 0 { w Hips 1 }\n    v 0 0 0.1 { w Hips 1 }\n" + FormattableString.Invariant($"}}\nfaces part=arms {{\n    f {arms.Split("\n    v ").Length - 1} {arms.Split("\n    v ").Length} {arms.Split("\n    v ").Length + 1} gradient=red\n")));
        // Keys are degrees about the model's axes for bones that rest unturned: X is along the arms.
        const string Turned = "r 0 0 0 0; r 10 75 0 0; r 20 150 0 0; r 30 0 0 0";
        game.Write("assets/arms/turn.anim", MotionTests.Clip("fps=30 end=30", ("LeftArm", Turned)));
        game.Write("assets/arms/far.anim", MotionTests.Clip("fps=30 end=30", ("LeftArm", "r 0 0 0 0; r 10 86 0 0; r 20 172 0 0; r 30 0 0 0")));
        game.Write("assets/arms/hand.anim", MotionTests.Clip("fps=30 end=30", ("LeftHand", "r 0 0 0 0; r 10 -70 0 0; r 20 -140 0 0; r 30 0 0 0")));
        game.Write("assets/arms/still.anim", MotionTests.Clip("fps=30 end=30", ("LeftArm", "r 0 0 0 0")));
        game.Write("assets/arms/taken.anim", MotionTests.Clip("fps=30 end=30 travels=#true", ("LeftArm", Turned)));
    }

    private string Text(string call, params string[] words) => _game.Call(call, [.. words, call == "check" ? "through=false" : "picture=false"]).Text;

    private T With<T>(string cfg, Func<T> does)
    {
        try { _game.Write("art.cfg", cfg); return does(); }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
    }

    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    private JointPose[] At(string clip, float time)
    {
        var take = Clips.Find(_game.Studio, _game.Studio.Model("arms", _game.Root), clip, _game.Root, out _);
        var pose = new JointPose[take.Mesh.JointCount];
        take.Sample(time, pose, new JointPose[pose.Length]);
        return pose;
    }

    [Fact]
    public void An_arm_is_wrung_by_its_clip_alone_and_whole_with_its_turn_shared()
    {
        Has("LeftArm is wrung to ", Text("check", "arms:turn"));
        Has("LeftArm pinched to ", Text("rig", "arms", "clip=turn"));
        With(Twist, () =>
        {
            Has("arms:turn: nothing broken", Text("check", "arms:turn"));
            Has("nothing past the limits", Text("rig", "arms", "clip=turn"));
            return true;
        });
        // ... and what was measured with it is not told without it.
        Has("LeftArm pinched to ", Text("rig", "arms", "clip=turn"));
    }

    // No skin on the caps: at the shoulder there is still nearly all of the turn.
    [Fact]
    public void A_pinch_that_is_there_with_the_turn_shared_is_found()
    {
        var (check, rig) = With(Twist, () => (Text("check", "bare:arms:far"), Text("rig", "bare", "clip=far")));
        Has("LeftArm is wrung to ", check);
        Has("turned 134 degrees about its length against LeftShoulder", check);
        Has("LeftArm pinched to ", rig);
        Has("arms:far: nothing broken", With(Twist, () => Text("check", "arms:far")));
        // A hand laid the other way round is not the shoulders' to share...
        Has("LeftHand is wrung to ", With(Twist, () => Text("check", "arms:hand")));
        // ... but the wrist's, where the game says so.
        Has("arms:hand: nothing broken", With(Twist + "wrist = most 40, gives 0.35\n", () => Text("check", "arms:hand")));
    }

    [Fact]
    public void A_take_is_as_the_game_drew_it()
    {
        var plain = At("assets/arms/taken.anim", 20f / 30f);
        var (taken, shared) = With(Twist, () => (At("assets/arms/taken.anim", 20f / 30f), At("turn", 20f / 30f)));
        Assert.Equal(plain, taken);
        Assert.NotEqual(plain, shared);
        Has("LeftArm is wrung to ", With(Twist, () => Text("check", "arms:assets/arms/taken.anim")));
    }

    // A game that still has the old line is told, once in an answer, however many clips there are.
    [Fact]
    public void Arms_that_were_the_games_are_no_longer_read_and_that_is_said()
    {
        const string Old = "[motion arms]\narms = game\n";
        (string Call, string[] Words)[] asked = [("check", ["arms:turn", "arms:far"]), ("check", ["arms:turn"]), ("rig", ["arms", "clip=turn"]), ("rig", ["arms", "bare"]), ("ready", ["arms:turn"]), ("ready", ["arms:turn", "arms:far"])];
        foreach (var (call, words) in asked)
        {
            string Told(string cfg) => With(cfg, () => _game.Call(call, [.. words, .. call == "check" ? ["through=false"] : call == "rig" ? new[] { "picture=false" } : []]).Text);
            Assert.Equal(2, Told(Old).Split("art.cfg [motion arms] arms = game is no longer read, [turns] takes its place: the game's shares").Length);
            Has("it is there, so that line can go", Told(Twist + Old));
            Assert.DoesNotContain("no longer read", Told("[motion bird]\narms = game\n"));
        }
        Has("LeftArm is wrung to ", With(Old, () => Text("check", "arms:turn")));
    }

    // How much of its thickness a joint keeps is measured with the turn shared too, and not told of other shares.
    [Fact]
    public void A_joint_in_the_test_poses_is_measured_with_the_turn_shared()
    {
        const string Poses = "[skeleton standing]\nposes = assets/arms/round.anim\n";
        _game.Write("assets/arms/round.anim", MotionTests.Clip("fps=30 end=18", ("LeftArm", "r 0 0 0 0; r 9 89 0 0; r 18 178 0 0")));
        Model Made() => _game.Studio.Model("standing", _game.Root);
        var alone = With(Poses, Made);
        var shared = With(Twist + Poses, Made);
        Has("LeftArm keeps ", With(Poses, () => Holds.Fell(_game.Studio.Game, shared, alone)));
        Assert.Equal("", With(Poses, () => Holds.Fell(_game.Studio.Game, alone, Made())));
        Has("LeftArm keeps ", With(Twist + Poses, () => Holds.Fell(_game.Studio.Game, Made(), alone)));
    }

    // Calls run side by side: what one works with stays as it was when art.cfg is written meanwhile.
    [Fact]
    public void A_model_keeps_the_shares_it_was_made_with()
    {
        JointPose[] Pose(Model model)
        {
            var take = Clips.Find(_game.Studio, model, "turn", _game.Root, out _);
            var pose = new JointPose[take.Mesh.JointCount];
            take.Sample(20f / 30f, pose, new JointPose[pose.Length]);
            return pose;
        }
        var before = _game.Studio.Model("arms", _game.Root);
        var plain = Pose(before);
        With(Twist, () =>
        {
            var now = _game.Studio.Model("arms", _game.Root);
            Assert.NotEqual(plain, Pose(now));
            Assert.Equal(plain, Pose(before));
            Assert.Same(now, _game.Studio.Model("arms", _game.Root));
            return true;
        });
    }

    // What `ready` keeps of a clip goes by the game's shares too.
    [Fact]
    public void Other_shares_make_what_ready_kept_out_of_date()
    {
        _game.Call("ready", "arms:turn", "keep=on");
        Has("changed since: ", With(Twist, () => _game.Call("ready", "kept=true", "arms:turn").Text));
        Assert.DoesNotContain("changed since: ", _game.Call("ready", "kept=true", "arms:turn").Text);
    }

    // The mesh's row `clips` tells how the clips' own files stand, so it is asked again by all that puts one of them out of date.
    [Fact]
    public void What_puts_a_clip_out_of_date_has_the_meshs_row_of_clips_asked_again()
    {
        var model = _game.Studio.Model("arms", _game.Root);
        ReadyWork Work(string kind, string? clip) => new(_game.Studio, new ReadySubject("arms", kind, model.File, model, clip), new Args([], _game.Root));
        string[] Sections(IEnumerable<ReadyPart> parts, ReadyWork work) => [.. parts.SelectMany(p => p.Files(work)).Where(f => f.StartsWith("art.cfg#", StringComparison.Ordinal)).Distinct()];
        var clips = Sections(ClipReady.Parts, Work(NoZ.Art.Ready.Clip, "turn"));
        Assert.Contains("art.cfg#turns", clips);
        Assert.Empty(clips.Except(Sections(MeshReady.Parts.Where(p => p.Id == "clips"), Work(NoZ.Art.Ready.Mesh, null))));
    }

    [Theory]
    [InlineData("[turns]\ntwist = cap 0.45, arm 0.78\n", "which bones are the shoulders' caps")]
    [InlineData("[turns]\ncaps = Cap_L\n", "two bones")]
    [InlineData("[turns]\ncaps = Cap_L, Cap_R\n", "says nothing")]
    [InlineData("[turns]\ncaps = Cap_L, Cap_R\ntwist = cap 0.45, elbow 1\n", "what is `elbow 1`?")]
    [InlineData("[turns]\ncaps = Cap_L, Cap_R\ntwist = cap much\n", "`cap much` is no name and number")]
    public void What_cannot_be_meant_is_refused(string cfg, string why) => Has(why, With(cfg, () => Text("check", "arms:still")));

    [Fact]
    public void The_right_arm_and_the_left_are_told_apart_by_the_order_of_the_caps()
    {
        const string Collar = "collar = up 30\n";
        _game.Write("assets/arms/up.anim", MotionTests.Clip("fps=30 end=1", ("LeftArm", "r 0 0 0 80"), ("RightArm", "r 0 0 0 -80")));
        var pose = With(Twist + Collar, () => At("assets/arms/up.anim", 0f));
        var names = _game.Studio.Model("arms", _game.Root).Skeleton.JointNames.ToList();
        var (left, right) = (pose[names.IndexOf("LeftShoulder")].Rotation, pose[names.IndexOf("RightShoulder")].Rotation);
        Assert.Equal(30f, 2f * MathF.Acos(MathF.Min(MathF.Abs(left.W), 1f)) * 180f / MathF.PI, 0.1f);
        Assert.Equal(MathF.Abs(left.W), MathF.Abs(right.W), 1e-4f);
    }
}
