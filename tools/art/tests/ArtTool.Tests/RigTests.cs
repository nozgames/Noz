//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  rig, view=weights and the weights step of an edit, on a made-up figure of tubes: sound it is clean, and a
//  fault of each kind put into it is found, at its place, with its cause.
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class RigTests : IClassFixture<TestGame>
{
    private const int Sides = 12;
    private const float Thick = 0.05f;

    private readonly TestGame _game;

    // The limbs, each a closed tube along its bones, weighted from one bone to the next over 8 cm to either side.
    private static readonly (string[] Bones, float Radius)[] Limbs =
    [
        (["Hips", "Spine", "Spine1", "Spine2", "Neck", "Head"], 0.1f), (["LeftArm", "LeftForeArm", "LeftHand"], Thick), (["RightArm", "RightForeArm", "RightHand"], Thick),
        (["LeftUpLeg", "LeftLeg", "LeftFoot"], 0.04f), (["RightUpLeg", "RightLeg", "RightFoot"], 0.04f),
    ];

    private const string Clips = "    clip bend \"tube/bend.anim\"\n    clip wring \"tube/wring.anim\"\n";

    // weigh: what a vertex hangs on in place of what is sound. own: faces that take vertices of their own, at the same places. arms: how thick those are, by radius.
    internal static string Tubes(Func<Vector3, (string Bone, float Weight)[], (string Bone, float Weight)[]?>? weigh = null, Func<Vector3, bool>? own = null, string clips = Clips, float high = 0.025f, float arms = Thick)
    {
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n" + clips + "}\nvertices {\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        foreach (var (bones, its) in Limbs)
        {
            var radius = bones[^1].EndsWith("Hand", StringComparison.Ordinal) ? arms : its;
            var heads = bones.Select(b => MotionTests.Bones.First(x => x.Name == b).Head).ToArray();
            var way = Vector3.Normalize(heads[^1] - heads[0]);
            var length = Vector3.Distance(heads[0], heads[^1]) + 0.1f;
            var rows = (int)MathF.Round(length / high);
            var first = count;
            (string, float)[] Sound(float along)
            {
                var on = new Dictionary<string, float> { [bones[0]] = 1f };
                for (var b = 1; b < bones.Length; b++)
                {
                    var over = MathF.Min(0.08f, 0.49f * Vector3.Distance(heads[b], heads[b - 1]));
                    var share = Math.Clamp((along - Vector3.Distance(heads[b], heads[0]) + over) / (2f * over), 0f, 1f);
                    if (share <= 0f) break;
                    (on[bones[b - 1]], on[bones[b]]) = (1f - share, share);
                }
                return [.. on.Where(w => w.Value > 0.001f).Select(w => (w.Key, w.Value))];
            }
            Vector3 At(int row, int side) => heads[0] + way * (row * length / rows) + radius * new Vector3(MathF.Sin(side * MathF.Tau / Sides), 0f, MathF.Cos(side * MathF.Tau / Sides));
            void Vertex(Vector3 p, float along)
            {
                var sound = Sound(along);
                text.Append(FormattableString.Invariant($"    v {p.X:0.####} {p.Y:0.####} {p.Z:0.####} {{ {string.Join("; ", (weigh?.Invoke(p, sound) ?? sound).Select(w => FormattableString.Invariant($"w {w.Item1} {w.Item2:0.###}")))} }}\n"));
                count++;
            }
            for (var row = 0; row <= rows; row++) for (var side = 0; side < Sides; side++) Vertex(At(row, side), row * length / rows);
            for (var row = 0; row < rows; row++)
                for (var side = 0; side < Sides; side++)
                {
                    int A(int r, int s) => first + r * Sides + s % Sides;
                    int[] face = way.Y < 0f ? [A(row, side), A(row + 1, side), A(row + 1, side + 1), A(row, side + 1)] : [A(row, side), A(row, side + 1), A(row + 1, side + 1), A(row + 1, side)];
                    faces.Append($"    f {string.Join(' ', face)} gradient=green\n");
                }
            var top = Enumerable.Range(0, Sides).Select(s => first + s);
            var end = Enumerable.Range(0, Sides).Select(s => first + rows * Sides + s);
            faces.Append($"    f {string.Join(' ', way.Y < 0f ? top : top.Reverse())} gradient=red\n    f {string.Join(' ', way.Y < 0f ? end.Reverse() : end)} gradient=red\n");
        }
        var mesh = text.ToString() + faces + "}\n";
        if (own == null) return mesh;
        // Faces at the place get vertices of their own, which hang wholly on the bone above.
        var read = MeshFile.Parse(mesh, "tube.mesh");
        var (positions, weights, all) = (read.Vertices.ToList(), read.Weights.ToList(), new List<MeshFace>());
        foreach (var face in read.Faces)
        {
            if (!own(Choice.Middle(read, face))) { all.Add(face); continue; }
            var corners = new int[face.Vertices.Length];
            for (var i = 0; i < corners.Length; i++) { corners[i] = positions.Count; positions.Add(read.Vertices[face.Vertices[i]]); weights.Add([new MeshWeight("LeftArm", 1f)]); }
            all.Add(new MeshFace { Vertices = corners, Gradient = face.Gradient, Tone = face.Tone });
        }
        read.Vertices = positions;
        read.Weights = weights;
        return read.WithFaces(all).Write();
    }

    public RigTests(TestGame game)
    {
        _game = game;
        if (File.Exists(Path.Combine(game.Root, "assets/tube.mesh"))) return;
        game.Write("assets/tube.mesh", Tubes());
        // An elbow and a knee bend, and the hand turns; and a forearm that is turned right round.
        game.Write("assets/tube/bend.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -60 0 0; r 30 0 0 0"), ("RightForeArm", "r 0 0 0 0; r 15 -60 0 0; r 30 0 0 0"), ("LeftHand", "r 0 0 0 0; r 15 -30 0 0"), ("LeftLeg", "r 0 0 0 0; r 15 50 0 0"), ("RightArm", "r 0 0 0 0; r 30 0 0 -60")));
        game.Write("assets/tube/wring.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 0 85 0; r 30 0 170 0")));
        game.Write("assets/tube/turn.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 30 0 120 0")));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "tubes");
    }

    private string Rig(string mesh, params string[] words)
    {
        var answer = _game.Call("rig", [mesh, "picture=false", .. words]);
        Assert.False(answer.Failed, answer.Text);
        return answer.Text;
    }

    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");
    private static string First(string text) => text.Split('\n').First(l => l.StartsWith("1. ", StringComparison.Ordinal));
    private static bool Forearm(Vector3 p) => p.X > 0.15f && MathF.Abs(p.Y - 1.075f) < 0.02f && p.Z > 0.02f;       // the front of its middle

    [Fact]
    public void A_sound_rig_is_clean()
    {
        var text = Rig("tube", "clip=bend");
        Has("tube: nothing past the limits; ", text);
        Has("of 1 clip measured", text);
        Assert.DoesNotContain("NOT", text);
    }

    // An arm that goes over from bone to bone along its whole length keeps its thickness and has no corner: thin, as the others, and as thick
    // as a loose sleeve. With sound weights each has one, and so it has after the step that is named.
    [Theory]
    [InlineData(0.025f)]
    [InlineData(0.05f)]
    [InlineData(0.085f)]
    public void An_arm_without_a_corner_is_a_hose(float arms)
    {
        _game.Write("assets/sound.mesh", Tubes(clips: "", arms: arms));
        Assert.DoesNotContain("like a hose", Rig("sound"));
        _game.Write("assets/pipe.mesh", Tubes(Hose, clips: "", arms: arms));
        var text = Rig("pipe");
        Has("bends like a hose; ", text);
        Has("broken: LeftForeArm bends like a hose: at 90 degrees there is no corner", text);
        Has("picture: look pipe bend=LeftForeArm:90:ahead", text);
        Assert.DoesNotContain("RightForeArm bends", text);
        Assert.DoesNotContain("Leg bends", text);
        Assert.Contains("LeftForeArm no longer like a hose", Mended("pipe", text, "LeftForeArm bends"));
        Assert.DoesNotContain("like a hose", Rig("pipe"));
        // The other way round an edit says it at once.
        Assert.Contains("! LeftForeArm bends like a hose", _game.Call("edit", "pipe", "undo=1", "picture=false").Text + _game.Call("edit", "sound", "do=weights bone:LeftArm,LeftForeArm from=pipe", "picture=false").Text);
    }

    // The same limbs on no person's skeleton: by its hinges, and nothing where its parts are stiff.
    [Fact]
    public void A_hinge_of_any_skeleton_has_a_corner()
    {
        using var game = new TestGame();
        game.Write("assets/still.anim", MotionTests.Clip("fps=30 end=30", ("Head", "r 0 0 0 0; r 30 5 0 0")));
        string Said() => game.Call("rig", "crane", "picture=false").Text;
        game.Write("assets/crane.mesh", Tubes(Hose, clips: "    clip still \"still.anim\"\n").Replace("Hips", "Base"));
        Assert.DoesNotContain("like a hose", Said());
        game.Write("art.cfg", "[skeleton crane]\nlimits = LeftForeArm 0..120, RightForeArm 0..120\n");
        Has("LeftForeArm bends like a hose", Said());
        Assert.DoesNotContain("RightForeArm bends", Said());
        game.Write("art.cfg", "[skeleton crane]\nlimits = LeftForeArm 0..120, RightForeArm 0..120\nstiff = on\n");
        Assert.DoesNotContain("like a hose", Said());

        // Without a clip or a test pose it is its limits it is bent to, its raised arms too; without those nobody knows.
        game.Write("assets/crane.mesh", Tubes(Hose, clips: "").Replace("Hips", "Base"));
        game.Write("art.cfg", "[skeleton crane]\nlimits = LeftArm 90, RightArm 90, LeftForeArm 0..120, RightForeArm 0..120\n");
        Has("so by its joints' limits alone", Said());
        Has("LeftForeArm bends like a hose", Said());
        Has("LeftForeArm caves in: turned 120 degrees in `ForeArm ahead`", Said());
        Has("Arm back, ", game.Call("poses", "crane").Text);
        Has("rig.hose.LeftForeArm", game.Call("ready", "crane").Text);
        game.Write("art.cfg", "[skeleton crane]\nfeet = LeftFoot\n");
        Has("neither test poses nor limits", Said());
    }

    // The front of the chest on the arm: it comes along when that is raised. What is near the shoulder may.
    [Fact]
    public void A_trunk_that_hangs_on_the_arm_is_drawn_along()
    {
        _game.Write("assets/near.mesh", Tubes((p, sound) => MathF.Abs(p.X) < 0.11f && p.X > 0.08f && p.Y is > 1.42f and < 1.5f ? [("Spine2", 0.7f), ("LeftArm", 0.3f)] : null, clips: ""));
        Assert.DoesNotContain("draws", Rig("near"));
        _game.Write("assets/chest.mesh", Tubes((p, sound) => MathF.Abs(p.X) < 0.11f && p.X > -0.01f && p.Y is > 1.05f and < 1.45f ? [("Spine2", 0.6f), ("LeftArm", 0.4f)] : null, clips: ""));
        var text = Rig("chest");
        Has("a raised arm draws the trunk along; ", text);
        Has("broken: LeftArm draws the trunk along", text);
        Assert.DoesNotContain("RightArm draws", text);
        Assert.Contains("LeftArm no longer: the trunk stays when it is raised", Mended("chest", text, "LeftArm draws"));
        Assert.DoesNotContain("draws", Rig("chest"));
    }

    // A sleeve three times as wide as the arm in it goes with the arm, and is no trunk.
    [Fact]
    public void A_wide_sleeve_is_no_trunk_that_is_drawn_along()
    {
        _game.Write("assets/sleeved.mesh", Sleeved(Tubes(clips: "", arms: 0.028f), 1.4f, 1.184f, 4, _ => 0f));
        Assert.DoesNotContain("draws", Rig("sleeved"));
    }

    // A sleeve, a wide tube, round the left arm from one height to another. below: what hangs on the forearm at a height. plane: of each row of faces.
    private static string Sleeved(string text, float from, float to, int rows, Func<float, float> below, Func<int, string>? plane = null)
    {
        var mesh = MeshFile.Parse(text, "tube.mesh");
        var (positions, weights, faces) = (mesh.Vertices.ToList(), mesh.Weights.ToList(), mesh.Groups[^1].Faces);
        const int sides = 12;
        var first = positions.Count;
        for (var row = 0; row <= rows; row++)
            for (var side = 0; side < sides; side++)
            {
                var y = from + (to - from) * row / rows;
                positions.Add(new Vector3(0.2f + 0.085f * MathF.Sin(side * MathF.Tau / sides), y, 0.085f * MathF.Cos(side * MathF.Tau / sides)));
                weights.Add(below(y) is var share && share <= 0f ? [new MeshWeight("LeftArm", 1f)] : share >= 1f ? [new MeshWeight("LeftForeArm", 1f)] : [new MeshWeight("LeftArm", 1f - share), new MeshWeight("LeftForeArm", share)]);
            }
        for (var row = 0; row < rows; row++)
            for (var side = 0; side < sides; side++)
                faces.Add(new MeshFace { Vertices = [first + row * sides + side, first + (row + 1) * sides + side, first + (row + 1) * sides + (side + 1) % sides, first + row * sides + (side + 1) % sides], Gradient = "red", Plane = plane?.Invoke(row) ?? "" });
        (mesh.Vertices, mesh.Weights) = (positions, weights);
        return mesh.Write();
    }

    // It folds at the elbow, hung hard on one bone and the other, and the arm in it is sound.
    [Fact]
    public void A_loose_sleeve_that_folds_is_no_arm_that_caves_in()
    {
        _game.Write("assets/loose.mesh", Sleeved(Tubes(clips: "", arms: 0.028f), 1.38f, 1.02f, 12, y => y > 1.2f ? 0f : 1f));
        Assert.DoesNotContain("caves in", Rig("loose"));
    }

    // The border of a hem just below the elbow, of the sleeve's colour: no crease, and no step that would draw the hem up to the elbow.
    [Fact]
    public void The_border_of_a_hem_near_an_elbow_is_no_crease()
    {
        _game.Write("assets/hemmed.mesh", Sleeved(Tubes(clips: "", arms: 0.028f), 1.4f, 1.12f, 14, y => Math.Clamp((1.28f - y) / 0.16f, 0f, 1f), row => row < 13 ? "sleeve" : "hem"));
        Assert.DoesNotContain("the crease drawn", _game.Call("ready", "hemmed").Text);
    }

    // Collar bones, and the arms' joints on the trunk's edge, as under a tight suit.
    private static string Collared(string mesh) => mesh
        .Replace("bone LeftArm parent=Spine2 { head 0.2 ", "bone LeftShoulder parent=Spine2 { head 0.03 1.47 0; length 0.1 }\n    bone LeftArm parent=LeftShoulder { head 0.13 ")
        .Replace("bone RightArm parent=Spine2 { head -0.2 ", "bone RightShoulder parent=Spine2 { head -0.03 1.47 0; length 0.1 }\n    bone RightArm parent=RightShoulder { head -0.13 ");

    // A collar bone that carries nothing, and after the steps that are named what it should; one side that is right; and none.
    [Fact]
    public void A_shoulder_goes_with_the_collar_bone()
    {
        Assert.DoesNotContain("a shoulder to look at", Rig("tube"));
        _game.Write("assets/doll.mesh", Collared(Tubes(clips: "")));
        var text = Rig("doll");
        Has("a shoulder to look at; ", text);
        Has("to look at: LeftShoulder carries 0 % of the skin round LeftArm's joint", text);
        Has("; the other side too", text.Split('\n').First(l => l.Contains("LeftShoulder carries", StringComparison.Ordinal)));
        Has("rig.shoulder.LeftArm: LeftShoulder carries", _game.Call("ready", "doll").Text);
        Has("no longer: the shoulder goes with the collar bone", Mended("doll", text, "LeftShoulder carries"));
        Assert.DoesNotContain("a shoulder to look at", Rig("doll"));

        _game.Write("assets/plate.mesh", Collared(Tubes((p, sound) => MathF.Abs(p.X) < 0.11f && p.X > 0.02f && p.Y > 1.3f && p.Y < 1.6f ? [("Spine2", 0.6f), ("LeftShoulder", 0.4f)] : null, clips: "")));
        text = Rig("plate");
        Assert.DoesNotContain("LeftShoulder carries", text);
        Has("RightShoulder carries 0 %", text);
        Has("no longer: the shoulder goes with the collar bone", Mended("plate", text, "RightShoulder carries"));
    }

    // What lies over a shoulder and hangs on the chest says nothing of how much of the skin the collar bone carries.
    [Fact]
    public void A_strap_over_a_shoulder_is_none_of_its_skin()
    {
        // The skin at the side goes with the arm, so the trunk is of one piece with it.
        var bare = Collared(Tubes((p, sound) => MathF.Abs(p.X) < 0.11f && p.X > 0.02f && p.Y > 1.3f && p.Y < 1.6f ? p.X > 0.08f && p.Y > 1.4f ? [("LeftArm", 1f)] : [("Spine2", 0.7f), ("LeftShoulder", 0.3f)] : null, clips: ""));
        var mesh = MeshFile.Parse(bare, "bare.mesh");
        var (positions, weights, faces) = (mesh.Vertices.ToList(), mesh.Weights.ToList(), mesh.Groups[^1].Faces);
        var first = positions.Count;
        for (var row = 0; row < 5; row++)
            foreach (var x in new[] { 0.03f, 0.07f })
            {
                positions.Add(new Vector3(x, 1.38f + row * 0.03f, 0.11f));
                weights.Add([new MeshWeight("Spine2", 1f)]);
            }
        for (var row = 0; row < 4; row++) faces.Add(new MeshFace { Vertices = [first + row * 2, first + row * 2 + 1, first + row * 2 + 3, first + row * 2 + 2], Gradient = "red" });
        (mesh.Vertices, mesh.Weights) = (positions, weights);
        _game.Write("assets/bare.mesh", bare);
        _game.Write("assets/strapped.mesh", mesh.Write());
        float Carries(string name) => Shoulder.All(_game.Studio.Game, _game.Studio.Model(name, _game.Root)).First(s => s.At.X > 0f).Carries;
        Assert.InRange(Carries("bare"), 0.02f, 0.5f);
        Assert.Equal(Carries("bare"), Carries("strapped"), 3);
    }

    private static (string, float)[]? Hose(Vector3 p, (string Bone, float Weight)[] sound) => p.X > 0.11f && p.Y > 0.94f && Math.Clamp((1.45f - p.Y) / 0.5f, 0f, 1f) is var share ? [("LeftArm", 1f - share), ("LeftForeArm", share)] : null;

    // What an edit says that takes the steps a line of `rig` names.
    private string Mended(string mesh, string text, string line)
    {
        var steps = System.Text.RegularExpressions.Regex.Matches(text.Split('\n').First(l => l.Contains(line, StringComparison.Ordinal)), "do=\"([^\"]+)\"");
        Assert.True(steps.Count > 0, text);
        var edited = _game.Call("edit", [mesh, .. steps.Select(s => "do=" + s.Groups[1].Value), "picture=false"]);
        Assert.False(edited.Failed, edited.Text);
        return edited.Text;
    }

    // Several in one list, each as it is told alone; clips behind the name; meshes and clips in one check.
    [Fact]
    public void Several_are_told_in_one_call()
    {
        _game.Write("assets/many_a.mesh", Tubes());
        _game.Write("assets/many_b.mesh", Tubes());
        var one = _game.Call("rig", "many_a", "picture=false").Text;
        var both = _game.Call("rig", "many_*");
        Assert.False(both.Failed, both.Text);
        Assert.Empty(both.Pictures);
        Assert.Contains(one, both.Text);
        Assert.Contains(one.Replace("many_a", "many_b"), both.Text);
        Assert.Equal(_game.Call("rig", "many_a", "clip=wring", "picture=false").Text, _game.Call("rig", "many_a:wr*", "picture=false").Text);
        Assert.Contains("NOT LOOKED AT", _game.Call("rig", "many_a", "nobody").Text);
        var mixed = _game.Call("check", "many_a", "many_a:wring", "many_b:bend", "through=false").Text;
        foreach (var name in new[] { "many_a", "many_a:wring", "many_b:bend" }) Assert.Contains(name, mixed);
    }

    // An elbow whose weights go over from bone to bone along the whole arm: its skin is stretched nowhere and it falls in on itself. No
    // approved one is asked, and the step it names mends it.
    [Fact]
    public void A_joint_whose_weights_were_smoothed_far_too_much_caves_in_however_calm_its_skin_is()
    {
        Has("each joint keeps its thickness in the test poses", Rig("tube"));
        static (string, float)[]? Soft(Vector3 p, (string Bone, float Weight)[] sound) =>
            MathF.Abs(p.X) < 0.15f || sound.Any(w => w.Bone.Contains("Leg", StringComparison.Ordinal) || w.Bone.Contains("Foot", StringComparison.Ordinal)) ? null
            : p.X > 0f ? [("LeftArm", Math.Clamp((p.Y - 0.75f) / 0.75f, 0f, 1f)), ("LeftForeArm", Math.Clamp((1.5f - p.Y) / 0.75f, 0f, 1f))] : null;
        _game.Write("assets/soft.mesh", Tubes(Soft));
        var text = Rig("soft");
        Has("soft: 1 joint caves in; ", text);
        var line = text.Split('\n').First(l => l.Contains("caves in: ", StringComparison.Ordinal));
        Has("broken: LeftForeArm caves in: turned ", line);
        Has(" in `elbows bent 140` (clip=poses frame=6) it keeps ", line);
        Assert.DoesNotContain("each joint keeps", text);
        Assert.DoesNotContain("LeftForeArm stretched", text);
        var ready = _game.Call("ready", "soft").Text;
        Has("rig.thin.LeftForeArm: LeftForeArm caves in", ready);
        Assert.DoesNotContain("rig.thin", _game.Call("ready", "tube").Text);

        // The edit that does it says so by itself, though the skin gets the calmer.
        _game.Write("assets/smoothed.mesh", Tubes());
        string[] often = [.. Enumerable.Repeat("do=weights points x>0.15 smooth=50", 8)];
        Assert.Matches("! LeftForeArm keeps [0-9]+ % of its thickness in `elbows bent 140`, before it was [0-9]+ %", _game.Call("edit", ["smoothed", "picture=false", .. often]).Text);

        var step = Regex.Match(line, "To try: edit soft do=\"(.+)\"$").Groups[1].Value;
        Has("fade=LeftArm,LeftForeArm", step);
        var edited = _game.Call("edit", "soft", "picture=false", "do=" + step);
        Assert.False(edited.Failed, edited.Text);
        Has("LeftForeArm no longer caves in", edited.Text);
        Assert.DoesNotContain("LeftForeArm caves in", Rig("soft"));
    }

    // A sleeve round the elbow that follows the fore arm late: at rest and in a calm clip the arm is well inside, in a throw it comes through
    // for a few frames, its front to the front, where no back of a face is to be seen.
    [Fact]
    public void Skin_that_comes_through_a_sleeve_in_a_few_frames_of_a_clip_is_found()
    {
        string Sleeved(float late, float wide)
        {
            var mesh = MeshFile.Parse(Tubes(clips: "    clip calm \"tube/calm.anim\"\n    clip throw \"tube/throw.anim\"\n"), "sleeve.mesh");
            var (points, weights, sleeve) = (mesh.Vertices.ToList(), mesh.Weights.ToList(), new MeshFaceGroup { Part = "sleeve" });
            var first = points.Count;
            const int Rows = 24;
            for (var row = 0; row <= Rows; row++)
                for (var side = 0; side < Sides; side++)
                {
                    var p = new Vector3(0.2f + wide * MathF.Sin(side * MathF.Tau / Sides), 1.36f - row * 0.3f / Rows, wide * MathF.Cos(side * MathF.Tau / Sides));
                    var share = Math.Clamp((1.2f + 0.08f - late - p.Y) / 0.16f, 0f, 1f);
                    points.Add(p);
                    weights.Add(share <= 0f ? [new MeshWeight("LeftArm", 1f)] : share >= 1f ? [new MeshWeight("LeftForeArm", 1f)] : [new MeshWeight("LeftArm", 1f - share), new MeshWeight("LeftForeArm", share)]);
                }
            for (var row = 0; row < Rows; row++)
                for (var side = 0; side < Sides; side++)
                {
                    int A(int r, int s) => first + r * Sides + s % Sides;
                    sleeve.Faces.Add(new MeshFace { Vertices = [A(row, side), A(row + 1, side), A(row + 1, side + 1), A(row, side + 1)], Gradient = "red", Tone = 0.5f });
                }
            (mesh.Vertices, mesh.Weights) = (points, weights);
            mesh.Groups.Add(sleeve);
            return mesh.Write();
        }
        _game.Write("assets/tube/throw.anim", MotionTests.Clip("fps=30 end=90", ("LeftForeArm", "r 0 0 0 0; r 38 0 0 0; r 45 -70 0 0; r 52 0 0 0; r 90 0 0 0")));
        _game.Write("assets/tube/calm.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -1 0 0; r 30 0 0 0")));
        _game.Write("assets/late.mesh", Sleeved(0.07f, 0.057f));
        _game.Write("assets/well.mesh", Sleeved(0f, 0.06f));
        var text = _game.Call("check", "late", "picture=false").Text;
        Has("what lies under comes through, ", text);
        Assert.True(Regex.IsMatch(text, "comes through, .* in throw frame 4[0-9]"), text);
        Assert.DoesNotContain(Under.What, _game.Call("check", "well", "picture=false").Text);
        Assert.DoesNotContain(Under.What, _game.Call("check", "late", "clip=calm", "picture=false").Text);
        // With no clip that bends it so, a test pose does.
        _game.Write("assets/still.mesh", Sleeved(0.07f, 0.057f).Replace("    clip throw \"tube/throw.anim\"\n", ""));
        foreach (var words in new[] { new[] { "still" }, ["still", "clip=poses"] })
            Assert.Matches("comes through, .* in the test pose `elbows bent [0-9]+`, in poses frame ", _game.Call("check", [.. words, "picture=false"]).Text);
        Has("like=faces:", _game.Call("ready", "late").Text);
    }

    // An arm of eight planes as long as the limb, that goes on out of its sleeve: a point on one of its edges lifts, and the edge comes through as a
    // slit in the middle of the cloth. The middle of each plane stays inside, and most of each plane is seen at rest, below the hem.
    [Theory]
    [InlineData(0.45f, true)]
    [InlineData(0.1f, false)]
    public void An_edge_that_comes_through_a_sleeve_as_a_slit_is_found(float lifts, bool comes)
    {
        const int Round = 8;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n    clip reach \"tube/reach.anim\"\n}\nvertices {\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        void Tube(string gradient, float turn, params (float Y, float Radius)[] rows)
        {
            var first = count;
            foreach (var (y, radius) in rows)
                for (var side = 0; side < Round; side++, count++)
                {
                    var (sin, cos) = MathF.SinCos((side + turn) * MathF.Tau / Round);
                    text.Append(FormattableString.Invariant($"    v {0.2f + radius * cos:0.#####} {y} {radius * sin:0.#####} {{ {(gradient == "green" && y == 1.24f && side == 0 ? $"w LeftArm {1f - lifts:0.##}; w LeftForeArm {lifts:0.##}" : "w LeftArm 1")} }}\n"));
                }
            for (var row = 0; row + 1 < rows.Length; row++)
                for (var side = 0; side < Round; side++)
                    faces.Append($"    f {first + row * Round + side} {first + row * Round + (side + 1) % Round} {first + (row + 1) * Round + (side + 1) % Round} {first + (row + 1) * Round + side} gradient={gradient}\n");
        }
        Tube("green", 0f, (1.36f, 0.05f), (1.24f, 0.05f), (1f, 0.05f));
        Tube("red", 0.5f, (1.38f, 0.0585f), (1.1f, 0.0585f));
        // So high as a person is.
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red\n");
        _game.Write("assets/tube/reach.anim", MotionTests.Clip("fps=30 end=40", ("LeftForeArm", "r 0 0 0 0; r 10 0 0 0; r 20 0 0 -30; r 30 0 0 0; r 40 0 0 0")));
        _game.Write("assets/slit.mesh", text.Append(faces).Append("}\n").ToString());
        foreach (var words in new[] { new[] { "slit" }, ["slit", "clip=reach"] })
        {
            var said = _game.Call("check", [.. words, "picture=false"]).Text;
            if (!comes) { Assert.DoesNotContain(Under.What, said); continue; }
            var row = said.Split('\n').First(l => l.Contains(Under.What, StringComparison.Ordinal));
            Assert.Matches("in reach frame (1[89]|2[0-2])", row);
            // As wide as the edge stands out over the cloth on both its sides.
            var size = Regex.Match(row, "([0-9.]+) by ([0-9.]+) cm");
            Assert.InRange(float.Parse(size.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), 7f, 14f);
            Assert.InRange(float.Parse(size.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture), 0.2f, 1.2f);
            Has("to try: edit slit do=\"weights faces:", said);
        }
        if (comes) Has(" cm, in reach frame ", _game.Call("ready", "slit").Text);
    }

    // A palm, and over it what is joined to it at one end and pressed into it in its middle: a thumb is no cloth the palm comes through, a thin flap is.
    [Theory]
    [InlineData(0.015f, false)]
    [InlineData(0.003f, true)]
    public void A_thumb_over_its_palm_is_no_cloth(float thick, bool comes)
    {
        const int Wide = 5, High = 10;
        float[] deep = [-0.015f, 0.015f, 0.021f, 0.021f + thick];
        static bool Solid(int i, int j, int k) => i is >= 0 and < Wide && j is >= 0 and < High && (k == 0 || k == 1 && j == High - 1 || k == 2 && j >= 2);
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n    clip press \"tube/press.anim\"\n}\nvertices {\n");
        var (faces, known) = (new StringBuilder("}\nfaces part=figure {\n"), new Dictionary<(int, int, int), int>());
        int Vertex(int i, int j, int k)
        {
            if (known.TryGetValue((i, j, k), out var at)) return at;
            text.Append(FormattableString.Invariant($"    v {0.2f + 0.02f * i:0.###} {0.9f + 0.02f * j:0.###} {deep[k]:0.###} {{ w {(k >= 2 && j is >= 4 and <= 7 && i is >= 1 and <= 4 ? "LeftHand" : "LeftForeArm")} 1 }}\n"));
            return known[(i, j, k)] = known.Count;
        }
        (int X, int Y, int Z)[] corners = [(0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1), (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], ways = [(0, 0, 1), (0, 0, -1), (0, -1, 0), (0, 1, 0), (1, 0, 0), (-1, 0, 0)];
        for (var i = 0; i < Wide; i++)
            for (var j = 0; j < High; j++)
                for (var k = 0; k < 3; k++)
                    for (var side = 0; side < 6; side++)
                        if (Solid(i, j, k) && !Solid(i + ways[side].X, j + ways[side].Y, k + ways[side].Z))
                            faces.Append($"    f {string.Join(' ', TestGame.Sides[side].Select(c => Vertex(i + corners[c].X, j + corners[c].Y, k + corners[c].Z)))} gradient={(k == 2 ? "red" : "green")}\n");
        // So high as a person is.
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {known.Count} {known.Count + 1} {known.Count + 2} {known.Count + 3} gradient=red\n");
        _game.Write("assets/tube/press.anim", MotionTests.Clip("fps=30 end=40", ("LeftHand", "t 0 0 0 0; t 10 0 0 0; t 20 0 0 -0.026; t 30 0 0 0; t 40 0 0 0")));
        _game.Write("assets/mitt.mesh", text.Append(faces).Append("}\n").ToString());
        var said = _game.Call("check", "mitt", "clip=press", "picture=false").Text;
        if (comes) Has(Under.What, said);
        else Assert.DoesNotContain(Under.What, said);
    }

    // A closed chest of 125 vertices and over it a strap of 3 by 9: which bone each of the strap's hangs on.
    internal static string Strap(Func<int, int, string> bone, string clips = "")
    {
        const int Wide = 11;
        const float Step = 0.03f;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n" + clips + "}\nvertices {\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        void Sheet(string paint, float x, float y, float z, int wide, int high, Func<int, int, string> bone)
        {
            var first = count;
            for (var j = 0; j < high; j++) for (var i = 0; i < wide; i++, count++) text.Append(FormattableString.Invariant($"    v {x + Step * i:0.####} {y + Step * j:0.####} {z} {{ w {bone(i, j)} 1 }}\n"));
            for (var j = 0; j + 1 < high; j++) for (var i = 0; i + 1 < wide; i++) faces.Append($"    f {first + j * wide + i} {first + j * wide + i + 1} {first + (j + 1) * wide + i + 1} {first + (j + 1) * wide + i} {paint}\n");
        }
        Sheet("gradient=green plane=chest", -0.15f, 1.05f, 0.1f, Wide, Wide, (_, _) => "Hips");
        // Its sides and its back.
        var back = count;
        foreach (var (x, y) in new[] { (-0.15f, 1.05f), (0.15f, 1.05f), (0.15f, 1.35f), (-0.15f, 1.35f) }) { text.Append(FormattableString.Invariant($"    v {x} {y} -0.1 {{ w Hips 1 }}\n")); count++; }
        int Round(int side, int i) => side switch { 0 => i, 1 => i * Wide + Wide - 1, 2 => Wide * Wide - 1 - i, _ => (Wide - 1 - i) * Wide };
        for (var side = 0; side < 4; side++)
        {
            for (var i = 0; i + 1 < Wide; i++) faces.Append($"    f {Round(side, i + 1)} {Round(side, i)} {back + side} gradient=green plane=side{side}\n");
            faces.Append($"    f {Round(side, Wide - 1)} {back + side} {back + (side + 1) % 4} gradient=green plane=side{side}\n");
        }
        faces.Append($"    f {back + 3} {back + 2} {back + 1} {back} gradient=green plane=back\n");
        Sheet("gradient=red plane=strap", -0.03f, 1.08f, 0.106f, 3, 9, bone);
        // So high as a person is.
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red\n");
        return text.Append(faces).Append("}\n").ToString();
    }

    // A strap over a closed chest, whose rim folds straight down into it: at one place, and the chest shows in a notch open to the side, that no ray from the
    // chest's own spots finds; all along, and the strap is only narrower.
    [Theory]
    [InlineData(true, -0.05f)]
    [InlineData(true, -0.08f)]
    [InlineData(false, -0.05f)]
    public void A_strap_whose_rim_goes_into_the_body_at_one_place_is_found(bool one, float deep)
    {
        var down = FormattableString.Invariant($"-0.03 0 {deep}");
        _game.Write("assets/tube/dip.anim", MotionTests.Clip("fps=30 end=40", ("LeftHand", $"t 0 0 0 0; t 10 0 0 0; t 11 {down}; t 29 {down}; t 30 0 0 0; t 40 0 0 0")));
        _game.Write("assets/strap.mesh", Strap((i, j) => i == 2 && (!one || j == 4) ? "LeftHand" : "Hips", "    clip dip \"tube/dip.anim\"\n"));
        var said = _game.Call("check", "strap", "clip=dip", "picture=false").Text;
        if (!one) { Assert.DoesNotContain(Under.What, said); return; }
        var row = said.Split('\n').First(l => l.Contains(Under.What, StringComparison.Ordinal));
        Assert.Matches("in dip frame (1[1-9]|2[0-9])", row);
        Has("(joint Hips, figure, green)", row);
    }

    // Skin that lies bare just below a sleeve's hem: lifted, the arm draws the sleeve down over it, and it comes through as a slit above the band at the hem. A flat arm doesn't.
    [Theory]
    [InlineData(0.063f, true)]
    [InlineData(0.05f, false)]
    public void Bare_skin_that_comes_through_the_sleeve_that_slides_over_it_is_found(float bulge, bool comes)
    {
        const int Round = 8;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append("}\nclips {\n    clip slide \"tube/slide.anim\"\n}\nvertices {\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        void Tube(string joint, float turn, string[] paint, params (float Y, float Radius, float Side)[] rows)
        {
            var first = count;
            foreach (var (y, radius, one) in rows)
                for (var side = 0; side < Round; side++, count++)
                {
                    var ((sin, cos), r) = (MathF.SinCos((side + turn) * MathF.Tau / Round), side == 0 ? one : radius);
                    text.Append(FormattableString.Invariant($"    v {0.2f + r * cos:0.#####} {y} {r * sin:0.#####} {{ w {joint} 1 }}\n"));
                }
            for (var row = 0; row + 1 < rows.Length; row++)
                for (var side = 0; side < Round; side++)
                    faces.Append($"    f {first + row * Round + side} {first + row * Round + (side + 1) % Round} {first + (row + 1) * Round + (side + 1) % Round} {first + (row + 1) * Round + side} {paint[row]}\n");
        }
        const string Skin = "gradient=green";
        Tube("LeftArm", 0f, [Skin, Skin, Skin, Skin], (1.36f, 0.05f, 0.05f), (1.1f, 0.05f, 0.05f), (1.06f, 0.05f, bulge), (1.02f, 0.05f, 0.05f), (0.9f, 0.05f, 0.05f));
        Tube("LeftHand", 0f, ["gradient=red tone=0.9", "gradient=red tone=0.4"], (1.38f, 0.0585f, 0.0585f), (1.13f, 0.0585f, 0.0585f), (1.1f, 0.0585f, 0.0585f));
        // So high as a person is.
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red\n");
        _game.Write("assets/tube/slide.anim", MotionTests.Clip("fps=30 end=40", ("LeftHand", "t 0 0 0 0; t 10 0 0 0; t 20 0 -0.09 0; t 30 0 0 0; t 40 0 0 0")));
        _game.Write("assets/bare.mesh", text.Append(faces).Append("}\n").ToString());
        var said = _game.Call("check", "bare", "clip=slide", "all=true", "picture=false").Text;
        if (!comes) { Assert.DoesNotContain(Under.What, said); return; }
        var row = said.Split('\n').First(l => l.Contains(Under.What, StringComparison.Ordinal));
        Assert.Matches("in slide frame (1[6-9]|2[0-4])", row);
        Has("(joint LeftArm, figure, green)", row);
        // The bulge is of one piece with the arm: hung on the sleeve's bone it would tear out of it, and that is said instead of the step.
        Assert.Matches("no step: `weights faces:[-0-9,]+ .*` takes corners apart that went together", said);
    }

    // At rest: a chest through a pocket's corner, of one piece in one colour with it, and a small one in another colour. A pocket whose rim is sunk into
    // the chest all round is sewn on, one that lies on it whole is one too.
    [Theory]
    [InlineData("green", 0.05f, 0f, true)]
    [InlineData("red", 0.03f, 0f, true)]
    [InlineData("red", 0f, 0.004f, false)]
    [InlineData("green", 0f, 0.004f, false)]
    [InlineData("red", 0f, 0f, false)]
    public void What_lies_through_a_cloth_at_rest_is_found(string gradient, float corner, float rim, bool comes)
    {
        var text = new StringBuilder("version 1\npalette paint\nbones {\n    bone Hips { head 0 1 0; length 0.1 }\n}\nvertices {\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        void Sheet(string colour, string plane, float half, float step, Func<float, float, float> depth)
        {
            var (first, n) = (count, (int)MathF.Round(half * 2f / step));
            for (var j = 0; j <= n; j++)
                for (var i = 0; i <= n; i++, count++) text.Append(FormattableString.Invariant($"    v {i * step - half:0.####} {1.2f + j * step - half:0.####} {depth(i * step, j * step):0.#####} {{ w Hips 1 }}\n"));
            for (var j = 0; j < n; j++)
                for (var i = 0; i < n; i++)
                    faces.Append($"    f {first + j * (n + 1) + i} {first + j * (n + 1) + i + 1} {first + (j + 1) * (n + 1) + i + 1} gradient={colour} plane={plane}\n    f {first + j * (n + 1) + i} {first + (j + 1) * (n + 1) + i + 1} {first + (j + 1) * (n + 1) + i} gradient={colour} plane={plane}\n");
        }
        Sheet("green", "chest", 0.15f, 0.03f, (_, _) => 0.1f);
        const float Half = 0.06f, Step = 0.004f;
        Sheet(gradient, "pocket", Half, Step, (x, y) =>
        {
            var edge = MathF.Min(MathF.Min(x, y), MathF.Min(Half * 2f - x, Half * 2f - y));
            return 0.1f + (x + y < corner ? -0.005f : edge < rim * 0.5f ? -0.002f : 0.004f);
        });
        // So high as a person is.
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red\n");
        // A file for each: the step below leaves a draft.
        var chest = FormattableString.Invariant($"chest_{gradient}_{corner * 100f:0}_{rim * 1000f:0}");
        _game.Write($"assets/{chest}.mesh", text.Append(faces).Append("}\n").ToString());
        var said = _game.Call("check", chest, "picture=false").Text;
        if (!comes) { Assert.DoesNotContain(Under.What, said); return; }
        Has($"to try: edit {chest} do=\"tuck points faces:", said);
        var row = said.Split('\n').First(l => l.Contains(Under.What, StringComparison.Ordinal));
        Assert.DoesNotContain("frame", row);
        Has("(joint Hips, figure, green)", row);
        // Its step puts it back.
        var step = Regex.Match(said, "do=\"(tuck points faces:[^\"]+)\"").Groups[1].Value;
        Assert.False(_game.Call("edit", chest, "do=" + step).Failed);
        Assert.DoesNotContain(Under.What, _game.Call("check", chest, "picture=false").Text);
    }

    // The bare arm bulges over the sleeve's hem at rest. The hem that comes out over it in motion is as it should be: the sleeve is worn over the arm.
    [Fact]
    public void A_hem_that_comes_out_from_under_the_arm_it_lies_on_is_no_fault()
    {
        _game.Write("assets/tube/lift.anim", MotionTests.Clip("fps=30 end=40", ("LeftHand", "t 0 0 0 0; t 10 0 0 0; t 20 0 0.05 0; t 30 0 0 0; t 40 0 0 0")));
        _game.Write("assets/hem.mesh", Sleeved("lift", [("LeftArm", 0f, "gradient=green", [(1.36f, 0.05f), (1.17f, 0.05f), (1.12f, 0.066f), (1.04f, 0.066f), (1f, 0.05f), (0.9f, 0.05f)]), ("LeftHand", 0f, "gradient=red", [(1.38f, 0.0585f), (1.2f, 0.0585f), (1.14f, 0.0585f), (1.12f, 0.0585f), (1.1f, 0.0585f)])]));
        // The arm that is through it at rest is one; the hem in motion none.
        Assert.DoesNotContain(_game.Call("check", "hem", "clip=lift", "all=true", "picture=false").Text.Split('\n'), l => l.Contains(Under.What, StringComparison.Ordinal) && l.Contains(" frame ", StringComparison.Ordinal));
    }

    // Tubes of eight sides round the left arm, each on one bone, in a mesh as high as a person that plays one clip.
    private static string Sleeved(string clip, (string Bone, float Turn, string Paint, (float Y, float Radius)[] Rows)[] tubes)
    {
        const int Round = 8;
        var text = new StringBuilder("version 1\npalette paint\nbones {\n");
        foreach (var (name, parent, head) in MotionTests.Bones) text.Append(FormattableString.Invariant($"    bone {name}{(parent == null ? "" : " parent=" + parent)} {{ head {head.X} {head.Y} {head.Z}; length 0.1 }}\n"));
        text.Append($"}}\nclips {{\n    clip {clip} \"tube/{clip}.anim\"\n}}\nvertices {{\n");
        var (faces, count) = (new StringBuilder("}\nfaces part=figure {\n"), 0);
        foreach (var (bone, turn, paint, rows) in tubes)
        {
            var first = count;
            foreach (var (y, radius) in rows)
                for (var side = 0; side < Round; side++, count++)
                {
                    var (sin, cos) = MathF.SinCos((side + turn) * MathF.Tau / Round);
                    text.Append(FormattableString.Invariant($"    v {0.2f + radius * cos:0.#####} {y} {radius * sin:0.#####} {{ w {bone} 1 }}\n"));
                }
            for (var row = 0; row + 1 < rows.Length; row++)
                for (var side = 0; side < Round; side++)
                    faces.Append($"    f {first + row * Round + side} {first + row * Round + (side + 1) % Round} {first + (row + 1) * Round + (side + 1) % Round} {first + (row + 1) * Round + side} {paint}\n");
        }
        text.Append("    v -0.1 0 0 { w Hips 1 }\n    v 0 0 0 { w Hips 1 }\n    v 0 1.8 0 { w Hips 1 }\n    v -0.1 1.8 0 { w Hips 1 }\n");
        faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red\n");
        return text.Append(faces).Append("}\n").ToString();
    }

    [Fact]
    public void A_wrung_joint_is_pinched()
    {
        var text = Rig("tube", "clip=wring");
        Has("LeftForeArm pinched to ", First(text));
        Has("wring frame ", First(text));
        Has("nothing stands out in its weights", text);
        Has("not known: whether the approved ones do the same", text);
        Has("; turned 170 degrees about its length against LeftArm", text);
    }

    // A box that stands round the elbow, with a slit in its front: so much of the limb shows there.
    internal static string Veiled(string slit)
    {
        var w = float.Parse(slit, System.Globalization.CultureInfo.InvariantCulture) / 2f;
        var mesh = Tubes();
        var first = Regex.Count(mesh, "(?m)^    v ");
        var (points, faces) = (new StringBuilder(), new StringBuilder());
        var n = first;
        void Wall(params (float X, float Y, float Z)[] corners)
        {
            foreach (var (x, y, z) in corners) points.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w Hips 1 }}\n"));
            faces.Append($"    f {n} {n + 1} {n + 2} {n + 3} gradient=red\n");
            n += 4;
        }
        const float Left = 0.11f, Right = 0.29f, Low = 0.8f, High = 1.45f, Far = 0.09f;
        Wall((Left, Low, Far), (0.2f - w, Low, Far), (0.2f - w, High, Far), (Left, High, Far));
        Wall((0.2f + w, Low, Far), (Right, Low, Far), (Right, High, Far), (0.2f + w, High, Far));
        Wall((Right, Low, -Far), (Left, Low, -Far), (Left, High, -Far), (Right, High, -Far));
        Wall((Right, Low, Far), (Right, Low, -Far), (Right, High, -Far), (Right, High, Far));
        Wall((Left, Low, -Far), (Left, Low, Far), (Left, High, Far), (Left, High, -Far));
        Wall((Left, High, Far), (Right, High, Far), (Right, High, -Far), (Left, High, -Far));
        Wall((Left, Low, -Far), (Right, Low, -Far), (Right, Low, Far), (Left, Low, Far));
        return mesh.Replace("}\nfaces part=figure {\n", points + "}\nfaces part=figure {\n" + faces, StringComparison.Ordinal);
    }

    // A pinch under a skirt has the largest number and nobody sees it; the sum that is to be gone by doesn't count it.
    [Fact]
    public void What_is_covered_in_its_pose_is_a_line_at_the_end_and_not_in_the_sum_one_sees()
    {
        _game.Write("assets/veiled.mesh", Veiled("0.02"));
        static int Seen(string text) => int.Parse(Regex.Match(text, "as one sees it ([0-9]+)").Groups[1].Value);
        var text = Rig("veiled", "clip=wring");
        Assert.DoesNotContain("1. LeftForeArm pinched", text);
        Has("hardly seen, covered in that pose: LeftForeArm pinched to ", text);
        Has("1 covered in the pose where it is past them", text);
        Assert.Matches("[1-9][0-9]* cm2 past the limits in all", text);
        Assert.True(Seen(text) < Seen(Rig("tube", "clip=wring")) / 4, text);
        Assert.Matches("LeftForeArm pinched to .*; covered in that pose, [0-9]+ % of it shows", Rig("veiled", "clip=wring", "all=true"));
    }

    [Fact]
    public void A_limb_wrung_to_a_thread_is_broken_in_the_clip_and_a_bent_one_is_not()
    {
        string Check(string clip) => _game.Call("check", clip).Text;
        Has("LeftForeArm is wrung to ", Check("tube:wring"));
        Has("of its width, turned 170 degrees about its length against LeftArm, frame 30", Check("tube:wring"));
        Assert.DoesNotContain("is wrung to", Check("tube:bend"));
        // A head on its neck, and in one frame alone: none is passed over, the worst is told.
        _game.Write("assets/nodder.mesh", Tubes(clips: "    clip head \"nodder/head.anim\"\n"));
        _game.Write("assets/nodder/head.anim", MotionTests.Clip("fps=30 end=20", ("Head", "r 0 0 0 0; r 9 0 60 0; r 10 0 175 0; r 11 0 60 0; r 20 0 0 0")));
        Assert.Matches("Head is wrung to [0-9]+ % of its width, turned 175 degrees about its length against Neck, frame 10", Check("nodder:head"));
        Assert.Matches("Head pinched to .* in head frame 10;", Rig("nodder"));
        // One that stands the other way round in the game.
        _game.Write("assets/round.mesh", Tubes());
        _game.Write("assets/round.mesh.meta", "[mesh]\nyaw = 180\n");
        string Told(string clip) => Check(clip).Split('\n').First(l => l.Contains("is wrung to", StringComparison.Ordinal));
        Assert.Equal(Told("tube:wring"), Told("round:wring"));
        Has("LeftForeArm pinched to ", First(Rig("round", "clip=wring")));
    }

    [Fact]
    public void One_of_bones_without_a_skin_is_checked_in_its_clip_and_said_to_have_none()
    {
        _game.Write("assets/bones.mesh", "version 1\nparent \"tube.mesh\"\n");
        var text = _game.Call("check", "bones:bend").Text;
        Has("bones:bend: dull in 1 thing; no fault besides", text);
        Has("not known: whether a limb is wrung thin", text);
        Has("has bones and no skin of its own", _game.Call("rig", "bones").Text);
    }

    [Fact]
    public void Skin_that_turns_too_fast_along_its_bone_is_wrung()
    {
        _game.Write("assets/rope.mesh", Tubes((p, _) => p.X > 0.15f && p.Y > 1f && Math.Clamp((1.22f - p.Y) / 0.04f, 0f, 1f) is var share ? [("LeftArm", 1f - share), ("LeftForeArm", share)] : null, clips: Clips + "    clip turn \"tube/turn.anim\"\n", high: 0.0125f));
        Has("wrung, ", Rig("rope", "clip=turn", "all=true"));
        Assert.DoesNotContain("wrung", Rig("rope", "clip=bend", "all=true"));
        _game.Write("assets/hose.mesh", Tubes(clips: "    clip turn \"tube/turn.anim\"\n", high: 0.0125f));
        Assert.DoesNotContain("wrung", Rig("hose", "all=true"));
    }

    [Fact]
    public void Places_on_a_bone_far_away_are_told_and_copied_back_from_the_other_side()
    {
        _game.Write("assets/far.mesh", Tubes((p, sound) => Forearm(p) ? [("LeftForeArm", 0.5f), ("RightHand", 0.5f)] : null));
        var text = Rig("far", "clip=bend");
        Assert.Matches("stretched [0-9.]+ times", text);
        var cause = text.Split('\n').First(l => l.Contains("hang on RightHand (0.5)", StringComparison.Ordinal));
        Has("LeftForeArm is ", cause);
        var step = Regex.Match(cause, "do=\"(weights [^\"]* mirror=on)\"").Groups[1].Value;
        Assert.NotEmpty(step);
        var edited = _game.Call("edit", "far", "do=" + step, "picture=false");
        Assert.False(edited.Failed, edited.Text);
        Has("weighted as their twins", edited.Text);
        Assert.Matches(@"seen most in bend frame [0-9.]+, up to [0-9.]+ cm: .*past the limit on [0-9.]+ -> 0 cm2", edited.Text);
        Has("nothing past the limits", Rig("far", "clip=bend"));
        // The draft is the better one: the file has faults the draft hasn't, and none the other way.
        Has("nothing past the limits that wasn't at file", Rig("far", "clip=bend", "since=file"));
        // All of it in one number, after and before.
        Assert.Matches(@"; 0 cm2 past the limits in all, [1-9]\d* at file", Rig("far", "clip=bend", "since=file"));
        _game.Call("edit", "far", "undo=all", "picture=false");
        Has("past the limits in", Rig("far", "clip=bend"));
    }

    [Fact]
    public void One_unlike_its_neighbours_is_told_and_smoothed()
    {
        _game.Write("assets/jump.mesh", Tubes((p, sound) => p.X > 0.15f && MathF.Abs(p.Y - 1.275f) < 0.01f && p.Z > 0.045f ? [("LeftArm", 0.1f), ("LeftHand", 0.9f)] : null));
        var text = Rig("jump", "clip=bend", "all=true");
        Has("out of proportion to what is round it", text);
        var cause = text.Split('\n').First(l => l.Contains("unlike its neighbours", StringComparison.Ordinal) || l.Contains("hangs on LeftHand", StringComparison.Ordinal));
        Has("vertex ", cause);
        var number = Regex.Match(cause, "vertex ([0-9]+)").Groups[1].Value;
        Assert.False(_game.Call("edit", "jump", $"do=weights vertices:{number} smooth=6", "picture=false").Failed);
        Assert.DoesNotContain("neighbours", Rig("jump", "clip=bend", "all=true"));
    }

    [Fact]
    public void A_hard_border_is_told()
    {
        _game.Write("assets/hard.mesh", Tubes((p, _) => p.X > 0.15f ? [(p.Y > 1.2f ? "LeftArm" : p.Y > 0.95f ? "LeftForeArm" : "LeftHand", 1f)] : null));
        var text = Rig("hard", "clip=bend", "all=true");
        Has("a border: LeftArm 1 beside LeftForeArm 1 within one edge", text.Replace("LeftForeArm 1 beside LeftArm 1", "LeftArm 1 beside LeftForeArm 1"));
        Has("smooth=3", text);
    }

    // Chest and arm of a sleeve, a stripe of another colour on it or not: the same weights, the same clip.
    [Fact]
    public void Skin_drawn_out_is_told_where_one_sees_it()
    {
        // Every other one of a ring hangs on the forearm: the skin goes to and fro, in one colour or in two.
        static (string, float)[]? Teeth(Vector3 p, (string, float)[] _) => p.X > 0.15f && MathF.Abs(p.Y - 1.35f) < 0.06f && p.Z > 0.02f ? [(p.X > 0.2f ? "LeftForeArm" : "LeftArm", 1f)] : null;
        _game.Write("assets/teeth.mesh", Tubes(Teeth));
        Assert.Matches("lines across it that rest has not|hang on|folds over", Rig("teeth", "clip=bend"));
        // Drawn out smoothly by the bend of an elbow it is not told, and said to be left out.
        _game.Write("assets/smooth.mesh", Tubes((p, _) => p.X > 0.15f && Math.Clamp((1.23f - p.Y) / 0.06f, 0f, 1f) is var share ? [("LeftArm", 1f - share), ("LeftForeArm", share)] : null));
        var text = Rig("smooth", "clip=bend");
        Has("smooth: nothing past the limits", text);
        Has("places left out that are specks or show no streaks (all=true)", text);
        Has("stretched ", Rig("smooth", "clip=bend", "all=true"));
    }

    [Fact]
    public void Corners_on_a_bone_of_the_other_side_lead_the_answer()
    {
        _game.Write("assets/strayed.mesh", Tubes((p, _) => Forearm(p) ? [("LeftForeArm", 0.5f), ("RightForeArm", 0.5f)] : null));
        var lines = Rig("strayed", "clip=bend").Split('\n');
        var first = Array.FindIndex(lines, l => l.StartsWith("broken: ", StringComparison.Ordinal));
        Assert.Matches("hang on RightForeArm \\(0.5\\), a bone of the other side, [0-9]+ cm away; LeftForeArm is [0-9]+ cm away. To try: ", lines[first]);
        Assert.True(first < Array.FindIndex(lines, l => l.StartsWith("1. ", StringComparison.Ordinal)));
        Assert.DoesNotContain("other side", Rig("tube", "clip=bend"));
    }

    [Fact]
    public void Edges_a_hair_long_are_the_cause_of_what_is_drawn_out()
    {
        static MeshFile Strip(float hair)
        {
            var text = new StringBuilder("version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 0.9 }\n    bone Head parent=Hips { head 0 1 0; length 0.9 }\n}\nvertices {\n");
            foreach (var (y, w) in new[] { (0f, 0f), (0.5f, 0.2f), (1f, 0.4f), (1f + hair, 0.6f), (1.5f, 0.8f), (2f, 1f) })
                foreach (var x in new[] { -0.2f, 0.2f }) text.Append(FormattableString.Invariant($"    v {x} {y} 0 {{ w Hips {1f - w}; w Head {w} }}\n"));
            text.Append("}\nfaces part=strip {\n");
            for (var a = 0; a < 10; a += 2) text.Append($"    f {a} {a + 1} {a + 3} {a + 2} gradient=green\n");
            return MeshFile.Parse(text.Append("}\n").ToString(), "strip.mesh");
        }
        var (why, step) = new Blame("strip", Strip(0.003f)).Of([2]);
        Has("2 edges only 3 mm long hang otherwise at one end than at the other, by up to ", why);
        Assert.Equal("edit strip do=\"weld vertices:4,5,6,7 within=0.004 weights=mean\"", step);
        Assert.DoesNotContain("mm long", new Blame("strip", Strip(0.2f)).Of([2]).Why);
    }

    [Fact]
    public void A_seam_with_two_weightings_tears_and_weights_not_one_in_sum_are_told()
    {
        _game.Write("assets/torn.mesh", Tubes(own: Forearm));
        var text = Rig("torn", "clip=bend");
        Has("lie on others and have not the same weights: the surface tears there", text);
        // It was so in the file already: no fault of what was done since.
        var since = Rig("torn", "clip=bend", "since=file");
        Assert.Matches("(?m)^so before, and no worse: [0-9]+ vertices that lie on others and have not the same weights \\(rig (mesh=)?torn\\)$", since);
        Assert.DoesNotContain("broken: ", since);
        Has("weld all weights=mean", _game.Call("check", "torn", "clip=bend").Text);
        Assert.False(_game.Call("edit", "torn", "do=weld all weights=mean", "picture=false").Failed);
        Assert.DoesNotContain("a hole", _game.Call("check", "torn", "clip=bend").Text);
        Assert.False(_game.Call("edit", "torn", "undo=1").Failed);
        Assert.False(_game.Call("edit", "torn", "do=weights points near:0.2,1.075,0.04,0.06 smooth=1", "picture=false").Failed);
        Assert.DoesNotContain("tears", Rig("torn", "clip=bend"));

        _game.Write("assets/sum.mesh", Tubes((p, sound) => Forearm(p) ? [("LeftForeArm", 0.7f)] : null));
        var uneven = Rig("sum", "clip=bend");
        Has("nothing past the limits", uneven);
        Has("are not 1 in sum", uneven);
    }

    [Fact]
    public void A_joint_that_is_not_opposite_its_twin_is_told()
    {
        Assert.DoesNotContain("opposite", Rig("tube", "clip=bend"));
        _game.Write("assets/knee.mesh", Tubes().Replace("bone LeftLeg parent=LeftUpLeg { head 0.1 0.5 0;", "bone LeftLeg parent=LeftUpLeg { head 0.1 0.6 0;", StringComparison.Ordinal));
        Has("LeftLeg lies 10 cm from the place opposite RightLeg", Rig("knee", "clip=bend"));
    }

    [Fact]
    public void What_an_approved_one_does_as_well_is_no_fault()
    {
        _game.Write("assets/twin.mesh", Tubes());
        var text = Rig("tube", "clip=wring", "beside=twin");
        Has("tube: nothing past the limits but ", text);
        Has("more that twin have too, no fault of the rig", text);
        // It may be the clip's: named, in full on demand, and told by `check`.
        Has("the same on twin, so the clip's if it is a fault (`check tube:wring` judges that; `ready` has it to be looked at): LeftForeArm pinched to ", text);
        // And `ready` says the same of it: to be looked at, not open, also where it was asked before anybody was approved.
        Assert.DoesNotContain("the same on twin", _game.Call("ready", "tube", "rows=rig").Text);
        _game.Write("art.cfg", "[approved]\ntubes = tube, twin\n");
        try
        {
            var asked = _game.Call("ready", "tube", "rows=rig").Text;
            Has("the same on twin, so the clip's if it is a fault", asked);
            var looks = asked.IndexOf("TO LOOK AT", StringComparison.Ordinal);
            Assert.True(looks >= 0 && looks < asked.IndexOf("the same on twin", StringComparison.Ordinal), asked);
        }
        finally { File.Delete(Path.Combine(_game.Root, "art.cfg")); }
        Assert.Matches("a\\. LeftForeArm pinched to .*; there twin [0-9]+ %", Rig("tube", "clip=wring", "beside=twin", "all=true"));
        // One that is worse than it is told, with both numbers.
        _game.Write("assets/far2.mesh", Tubes((p, _) => Forearm(p) ? [("LeftForeArm", 0.5f), ("RightHand", 0.5f)] : null));
        Has("; there twin nothing; near:", Rig("far2", "clip=bend", "beside=twin"));
        Has("no mesh `nobody`", _game.Call("rig", "tube", "clip=wring", "beside=nobody").Text);
    }

    [Fact]
    public void Since_tells_only_what_came_new()
    {
        var file = Path.Combine(_game.Root, "assets/tube.mesh");
        var sound = File.ReadAllText(file);
        Assert.Matches(@"nothing past the limits that wasn't at HEAD \([0-9]+ there already\)", Rig("tube", "since=HEAD"));
        try
        {
            _game.Write("assets/tube.mesh", Tubes((p, _) => Forearm(p) ? [("LeftForeArm", 0.5f), ("RightHand", 0.5f)] : null));
            var text = Rig("tube", "since=HEAD");
            Has("hang on RightHand", text);
            Assert.DoesNotContain("pinched", First(text));
            // A clip that came since shows the older mesh as well: no fault of the mesh's change.
            _game.Write("assets/tube.mesh", Tubes(clips: Clips + "    clip spun \"tube/spun.anim\"\n"));
            _game.Write("assets/tube/spun.anim", MotionTests.Clip("fps=30 end=10", ("RightForeArm", "r 0 0 170 0; r 10 0 170 0")));
            Has("pinched", Rig("tube", "clip=spun"));
            Has("nothing past the limits that wasn't at HEAD (", Rig("tube", "since=HEAD"));
        }
        finally { File.WriteAllText(file, sound); }
    }

    [Fact]
    public void What_was_not_looked_at_is_never_called_fine()
    {
        _game.Write("assets/still.mesh", Tubes(clips: ""));
        var still = _game.Call("rig", "still");
        Has("still: nothing past the limits; it has no clips, so by the test poses alone", still.Text);
        _game.Write("assets/lost.mesh", Tubes(clips: "    clip gone \"tube/gone.anim\"\n"));
        Assert.True(_game.Call("rig", "lost").Failed);
        _game.Write("assets/half.mesh", Tubes(clips: "    clip bend \"tube/bend.anim\"\n    clip gone \"tube/gone.anim\"\n"));
        Has("NOT LOOKED AT: 1 clip: ", Rig("half"));
        Assert.True(_game.Call("rig", "box").Failed);
        Has("has no clip `nope`", _game.Call("rig", "tube", "clip=nope").Text);
    }

    [Fact]
    public void Weights_are_copied_from_another_mesh()
    {
        _game.Write("assets/copy.mesh", Tubes((p, _) => Forearm(p) ? [("LeftHand", 1f)] : null));
        var edited = _game.Call("edit", "copy", "do=weights points near:0.2,1.075,0.04,0.06 from=tube", "picture=false");
        Assert.False(edited.Failed, edited.Text);
        Has("weighted as tube is there", edited.Text);
        Has("nothing past the limits", Rig("copy", "clip=bend"));
        // What lies there says so; and a cloth of another part of the body is none.
        Has("lie within 1 cm of it", edited.Text);
        Has("within= goes with from=", _game.Call("edit", "copy", "do=weights all smooth=2 within=0.05").Text);
        Has("needs one of smooth", _game.Call("edit", "copy", "do=weights all").Text);
        Has("needs one of smooth", _game.Call("edit", "copy", "do=weights all smooth=2 mirror=on").Text);
        // As a mesh was at a revision, itself too.
        _game.Write("assets/spoilt.mesh", Tubes());
        _game.Git("add", "assets/spoilt.mesh");
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "sound");
        _game.Write("assets/spoilt.mesh", Tubes((p, _) => Forearm(p) ? [("LeftHand", 1f)] : null));
        Has("weighted as spoilt@HEAD's bone:LeftForeArm,LeftHand is there", _game.Call("edit", "spoilt", "do=weights points near:0.2,1.075,0.04,0.06 from=spoilt@HEAD like=bone:LeftForeArm,LeftHand", "picture=false").Text);
        Has("nothing past the limits", Rig("spoilt", "clip=bend"));
        Assert.True(_game.Call("edit", "spoilt", "do=weights all from=spoilt@no_such", "picture=false").Failed);
    }

    // A cloth beside the approved one, hung on a hand as corners from nothing may be.
    // Smoothing leaves no trace of a bone far off, keeps to the bones it is told, and one bone is taken out with the rest made whole.
    [Fact]
    public void Weights_keep_to_the_bones_that_are_meant()
    {
        _game.Write("assets/meant.mesh", Tubes((p, _) => p.X > 0.15f ? [(p.Y > 1.2f ? "LeftArm" : p.Y > 0.95f ? "LeftForeArm" : "LeftHand", 1f)] : null));
        MeshFile Now(string how)
        {
            var said = _game.Call("edit", "meant", "picture=false", "do=" + how);
            Assert.False(said.Failed, said.Text);
            return _game.Studio.Model("meant", _game.Root).Source;
        }
        static float Least(MeshFile mesh) => mesh.Weights.SelectMany(w => w ?? []).Min(w => w.Weight);
        static float Of(MeshFile mesh, int v, string bone) => (mesh.WeightsOf(v) ?? []).Where(w => w.Bone == bone).Sum(w => w.Weight);
        var mesh = Now("weights bone:LeftArm smooth=30");
        Assert.True(Least(mesh) >= 0.01f, $"{Least(mesh)}");
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count).Where(v => mesh.Vertices[v].X > 0.15f), v => Assert.Equal(1f, mesh.WeightsOf(v)!.Sum(w => w.Weight), 3));
        // Of the hand and the fore arm alone: what the arm holds stays.
        var after = Now("weights bone:LeftArm smooth=10 only=LeftForeArm,LeftHand");
        var other = Now("weights bone:LeftArm smooth=10 not=LeftArm");
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count), v => Assert.True(MathF.Abs(Of(mesh, v, "LeftArm") - Of(after, v, "LeftArm")) < 0.004f && MathF.Abs(Of(mesh, v, "LeftArm") - Of(other, v, "LeftArm")) < 0.006f));
        Assert.Contains(Enumerable.Range(0, mesh.Vertices.Count), v => MathF.Abs(Of(mesh, v, "LeftHand") - Of(after, v, "LeftHand")) > 0.02f);

        Now("weights points near:0.2,0.86,0,0.07 to=LeftHand");
        var text = _game.Call("edit", "meant", "picture=false", "do=weights bone:LeftArm without=LeftHand").Text;
        Has("hang on nothing else and stay", text);
        mesh = _game.Studio.Model("meant", _game.Root).Source;
        Assert.All(Enumerable.Range(0, mesh.Vertices.Count), v => Assert.True(mesh.Vertices[v].X < 0.15f || Of(mesh, v, "LeftHand") is 0f or > 0.999f && MathF.Abs(mesh.WeightsOf(v)!.Sum(w => w.Weight) - 1f) < 0.001f));
        Has("none of these hangs on RightHand", _game.Call("edit", "meant", "do=weights bone:LeftArm without=RightHand").Text);
        Has("goes with smooth=", _game.Call("edit", "meant", "do=weights bone:LeftArm to=LeftArm only=LeftHand").Text);
    }

    // An arm's top beside the trunk, where the sleeve it could take from lies farther than the chest.
    [Fact]
    public void Weights_are_taken_from_the_same_limb()
    {
        _game.Write("assets/limb.mesh", Tubes());
        string Edit(params string[] steps)
        {
            _game.Call("edit", "limb", "undo=all", "picture=false");
            return _game.Call("edit", ["limb", .. steps.Select(s => "do=" + s), "picture=false"]).Text;
        }
        // How many of the arm's top hang on the trunk now.
        int Astray()
        {
            var mesh = _game.Studio.Model("limb", _game.Root).Source;
            return Enumerable.Range(0, mesh.Vertices.Count).Count(v => mesh.Vertices[v].X > 0.15f && mesh.Vertices[v].Y > 1.32f && mesh.WeightsOf(v)!.Where(w => w.Bone.StartsWith("Spine", StringComparison.Ordinal)).Sum(w => w.Weight) > 0.3f);
        }
        const string Top = "weights points x>0.15 y>1.3 ", Cloth = "like=bone:Spine1";
        var said = Edit(Top + Cloth);
        Has("weighted as bone:Spine1 is there", said);
        Assert.DoesNotContain("own limb", said);
        Assert.Equal(0, Astray());
        Edit(Top + Cloth + " limb=off");
        Assert.True(Astray() > 0);

        // Nothing of the limb there: they keep what they have, and it is told how many and where. None at all is an error.
        said = Edit("weights points x>-0.12 y>1.3 like=bone:Spine1+not:bone:LeftArm");
        Has("found nothing of bone:Spine1+not:bone:LeftArm on their own limb and keep their weights: ", said);
        Assert.Equal(0, Astray());
        Has("nothing of bone:Spine1+not:bone:LeftArm hangs on the limb these hang on: limb=off", Edit(Top + "like=bone:Spine1+not:bone:LeftArm"));

        // All on one bone far from them, as what was just made may: that is no limb to keep to.
        said = Edit(Top + "to=RightFoot", Top + Cloth);
        Has("which tells no limb: they took the nearest of any", said);
        Assert.True(Astray() > 0);

        // Of another mesh only where it is asked for.
        Edit(Top + "from=tube like=bone:Spine2+not:bone:LeftArm,RightArm");
        Assert.True(Astray() > 0);
        Has("nothing", Edit(Top + "from=tube like=bone:Spine2+not:bone:LeftArm,RightArm limb=on"));
        Assert.Equal(0, Astray());
        Has("which tells no limb", Edit(Top + "to=RightFoot", Top + "from=tube limb=on"));
        Assert.Equal(0, Astray());
        Has("limb= goes with like= or from=", Edit(Top + "to=Head limb=on"));
    }

    // A row in the middle of the fore arm that takes after the hand: a crack opens at both its ends, and the answer says so.
    [Fact]
    public void Weights_that_tear_from_what_lies_beside_them_are_told()
    {
        _game.Write("assets/limb.mesh", Tubes());
        var said = _game.Call("edit", "limb", "do=weights points x>0.15 y>1.17 y<1.24 like=bone:LeftHand limb=off", "picture=false").Text;
        Has("now hang otherwise than those beside them, which they went with before, and may tear there: ", said);
        _game.Call("edit", "limb", "undo=all", "picture=false");
        Assert.DoesNotContain("may tear", _game.Call("edit", "limb", "do=weights points x>0.15 y>1.17 y<1.2 like=bone:LeftForeArm", "picture=false").Text);
    }

    // A sleeve with an inner side of fewer rows: smoothed, the two go together at every height.
    [Fact]
    public void The_inner_side_of_a_cloth_is_smoothed_with_its_outer_one()
    {
        var mesh = MeshFile.Parse(Tubes(clips: ""), "sleeve.mesh");
        var (points, weights, sleeve) = (mesh.Vertices.ToList(), mesh.Weights.ToList(), new MeshFaceGroup { Part = "sleeve" });
        static float Share(float y) => y > 1.2f ? 0f : 1f;
        foreach (var (wide, rows, inner) in new[] { (0.066f, 30, false), (0.06f, 6, true) })
        {
            var first = points.Count;
            for (var row = 0; row <= rows; row++)
                for (var side = 0; side < Sides; side++)
                {
                    var p = new Vector3(0.2f + wide * MathF.Sin(side * MathF.Tau / Sides), 1.36f - row * 0.3f / rows, wide * MathF.Cos(side * MathF.Tau / Sides));
                    points.Add(p);
                    weights.Add([new MeshWeight(Share(p.Y) > 0.5f ? "LeftForeArm" : "LeftArm", 1f)]);
                }
            for (var row = 0; row < rows; row++)
                for (var side = 0; side < Sides; side++)
                {
                    int A(int r, int s) => first + r * Sides + s % Sides;
                    int[] face = [A(row, side), A(row + 1, side), A(row + 1, side + 1), A(row, side + 1)];
                    if (inner) Array.Reverse(face);
                    sleeve.Faces.Add(new MeshFace { Vertices = face, Gradient = "red", Tone = 0.5f });
                }
        }
        (mesh.Vertices, mesh.Weights) = (points, weights);
        mesh.Groups.Add(sleeve);
        _game.Write("assets/lined.mesh", mesh.Write());
        // How far the inner side hangs otherwise than the outer one at its height, at most.
        float Apart(string step)
        {
            _game.Call("edit", "lined", "undo=all", "picture=false");
            var answer = _game.Call("edit", "lined", "do=" + step, "picture=false");
            Assert.False(answer.Failed, answer.Text);
            var made = _game.Studio.Model("lined", _game.Root).Source;
            float Fore(int v) => made.WeightsOf(v)!.Where(w => w.Bone == "LeftForeArm").Sum(w => w.Weight);
            int[] outer = [.. Enumerable.Range(mesh.Vertices.Count - 38 * Sides, 31 * Sides)], under = [.. Enumerable.Range(mesh.Vertices.Count - 7 * Sides, 7 * Sides)];
            return under.Max(v => outer.OrderBy(o => MathF.Abs(made.Vertices[o].Y - made.Vertices[v].Y)).ThenBy(o => Vector3.DistanceSquared(made.Vertices[o], made.Vertices[v])).First() is var o ? MathF.Abs(Fore(o) - Fore(v)) : 1f);
        }
        Assert.InRange(Apart("weights part:sleeve smooth=6 layers=apart"), 0.15f, 1f);
        Assert.InRange(Apart("weights part:sleeve smooth=6"), 0f, 0.05f);
        Has("on the inner side of the cloth", _game.Call("edit", "lined", "do=weights part:sleeve smooth=1", "picture=false").Text);
        Assert.True(_game.Call("edit", "lined", "do=weights part:sleeve to=LeftArm layers=apart", "picture=false").Failed);
    }

    // From bone to bone along the height in one step, and no row jumps against the next.
    [Fact]
    public void A_fade_goes_over_many_bones_without_a_jump()
    {
        _game.Write("assets/faded.mesh", Tubes((p, _) => MathF.Abs(p.X) < 0.11f && p.Y > 0.99f ? [("Head", 1f)] : null));
        var said = _game.Call("edit", "faded", "picture=false", "do=weights bone:Head x>-0.11 x<0.11 fade=Spine,Spine1,Spine2,Neck over=0.08");
        Assert.False(said.Failed, said.Text);
        var mesh = _game.Studio.Model("faded", _game.Root).Source;
        var rows = Enumerable.Range(0, mesh.Vertices.Count).Where(v => MathF.Abs(mesh.Vertices[v].X) < 0.11f && mesh.Vertices[v].Y > 1f && !mesh.WeightsOf(v)!.Any(w => w.Bone is "Head" or "Hips")).GroupBy(v => MathF.Round(mesh.Vertices[v].Y, 3)).OrderBy(g => g.Key).Select(g => mesh.WeightsOf(g.First())!).ToArray();
        Assert.True(rows.Length > 10 && rows.SelectMany(r => r).Select(w => w.Bone).Distinct().Count() == 4, $"{rows.Length}");
        for (var i = 1; i < rows.Length; i++)
            Assert.True(rows[i].Sum(w => MathF.Abs(w.Weight - rows[i - 1].Where(o => o.Bone == w.Bone).Sum(o => o.Weight))) < 0.7f, $"row {i}: {string.Join(' ', rows[i - 1])} -> {string.Join(' ', rows[i])}");
    }

    [Theory]
    [InlineData(0.01f)]
    [InlineData(0.04f)]
    public void A_cloth_beside_the_approved_one_takes_its_weights(float off)
    {
        _game.Write("assets/cloth.mesh", Tubes());
        var was = _game.Studio.Model("cloth", _game.Root).Source;
        // All of the figure: arms beside the trunk, two legs with their insides to each other.
        var edited = _game.Call("edit", "cloth", "do=weights all to=RightHand", FormattableString.Invariant($"do=move all by={off}"), "do=weights all from=tube", "picture=false");
        Assert.False(edited.Failed, edited.Text);
        Assert.DoesNotContain("left as they were", edited.Text);
        if (off > 0.03f) Has("had to reach farther, the farthest", edited.Text);
        var now = _game.Studio.Model("cloth", _game.Root).Source;
        var (near, wrong) = (0, 0);
        for (var v = 0; v < was.Vertices.Count; v++)
        {
            var alike = was.WeightsOf(v)!.Sum(w => MathF.Min(w.Weight, now.WeightsOf(v)!.Where(o => o.Bone == w.Bone).Sum(o => o.Weight)));
            if (alike > 0.75f) near++;
            if (alike < 0.1f) wrong++;
        }
        Assert.True(near > was.Vertices.Count * 0.85f && wrong < was.Vertices.Count * 0.02f, $"{near} near and {wrong} wrong of {was.Vertices.Count}\n{edited.Text}");
    }

    [Fact]
    public void Of_the_other_mesh_only_the_faces_named_answer_and_only_within_reach()
    {
        _game.Write("assets/reach.mesh", Tubes());
        string Edit(params string[] steps) { _game.Call("edit", "reach", "undo=all", "picture=false"); var answer = _game.Call("edit", ["reach", .. steps.Select(s => "do=" + s), "picture=false"]); return answer.Text; }
        MeshWeight[] At(float x) { var m = _game.Studio.Model("reach", _game.Root).Source; return m.WeightsOf(Enumerable.Range(0, m.Vertices.Count).MinBy(v => Vector3.Distance(m.Vertices[v], new(x, 1.075f, 0.04f))))!; }
        Has("weighted as tube's bone:RightArm is there", Edit("weights points near:0.2,1.075,0.04,0.06 from=tube like=bone:RightArm"));
        // The left arm, asked of the right one: by the mirror it is its own side's.
        Assert.All(At(0.2f), w => Assert.StartsWith("Left", w.Bone));
        var far = Edit("move all by=0,0,0.3", "weights all from=tube within=0.05");
        Assert.Contains("nothing within 5 cm there", far);
        Has("A GUESS at", Edit("move all by=0,0,0.3", "weights all from=tube"));
    }

    // A body whose parent is in the game and not beside it.
    [Fact]
    public void Weights_come_from_a_body_outside_the_game_too()
    {
        var folder = Directory.CreateTempSubdirectory("art_out_").FullName;
        try
        {
            var body = Path.Combine(folder, "body.mesh");
            var text = Tubes(clips: "");
            File.WriteAllText(body, "version 1\nparent \"tube.mesh\"\npalette paint\n" + text[text.IndexOf("vertices {", StringComparison.Ordinal)..]);
            _game.Write("assets/lent.mesh", Tubes());
            var edited = _game.Call("edit", "lent", "do=weights all to=Hips", $"do=weights all from={body.Replace('\\', '/')}", "picture=false");
            Assert.False(edited.Failed, edited.Text);
            Has("LeftUpLeg ", edited.Text);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // On a hip with the hand beside it: new corners hang on the hip.
    [Fact]
    public void New_corners_do_not_hang_on_a_hand()
    {
        _game.Write("assets/hip.mesh", Tubes());
        var read = _game.Studio.Model("hip", _game.Root).Source;
        var hand = Enumerable.Range(0, read.Vertices.Count).Where(v => read.WeightsOf(v)!.MaxBy(w => w.Weight).Bone.StartsWith("LeftHand", StringComparison.Ordinal)).Select(v => read.Vertices[v]).ToArray();
        var (low, inner) = (hand.Min(p => p.Y), hand.Min(p => p.X));
        // Just inside of the hand, a plane that faces it.
        var (x, y) = (inner - 0.01f, (low + hand.Max(p => p.Y)) * 0.5f);
        var said = _game.Call("edit", "hip", FormattableString.Invariant($"do=corners new a={x},{y},0.03 b={x},{y},-0.03 c={x},{y + 0.05f},-0.03 d={x},{y + 0.05f},0.03"), "do=planes part=skirt side=a,b,c,d:red/0.5", "picture=false").Text;
        Has("hung as what lies beside them: ", said);
        Assert.DoesNotContain("LeftHand", said[said.IndexOf("hung as", StringComparison.Ordinal)..].Split('\n')[0].Split(';')[0]);
        // A glove's lie on the hand, and hang on it.
        var top = hand.MinBy(p => p.Y);
        said = _game.Call("edit", "hip", FormattableString.Invariant($"do=corners new glove={top.X},{top.Y - 0.003f},{top.Z}"), "picture=false").Text;
        Has("hung as what lies beside them: LeftHand 1", said);
    }

    // Limbs of twelve sides: the band has eight, and none of its flats cuts into them.
    [Theory]
    [InlineData("", 24)]
    [InlineData(" turns=2 step=0.03", 50)]
    public void A_band_lies_close_round_a_limb_and_goes_with_it(string more, int faces)
    {
        // Each its own mesh: the band stays in a draft, which the next one would begin with.
        var name = $"banded_{faces}";
        _game.Write($"assets/{name}.mesh", Tubes(clips: ""));
        var before = _game.Studio.Model(name, _game.Root).Source;
        var said = _game.Call("edit", name, $"do=band LeftForeArm@0.5 wide=0.05 off=0.005 to=wrap gradient=red both=on{more}", "picture=false");
        Assert.False(said.Failed, said.Text);
        var mesh = _game.Studio.Model(name, _game.Root).Source;
        MeshFace[] made = [.. mesh.Faces.Where(f => f.Plane.StartsWith("wrap_", StringComparison.Ordinal))];
        Assert.Equal(faces * 2, made.Length);
        Assert.Equal(before.Faces.Count() + made.Length, mesh.Faces.Count());
        Assert.All(made.SelectMany(f => f.Vertices).Distinct(), v => Assert.NotEmpty(mesh.WeightsOf(v)!));
        Assert.All(made.Where(f => char.IsAsciiDigit(f.Plane[^1])), f =>
        {
            var (middle, normal) = (Choice.Middle(mesh, f), Choice.Normal(mesh, f));
            var out_ = middle - new Vector3(middle.X > 0f ? 0.2f : -0.2f, middle.Y, 0f);
            Assert.True(Vector3.Dot(out_, normal) > 0f, f.Plane);
            Assert.InRange(out_.Length(), 0.03f, 0.075f);
        });
        Assert.DoesNotContain(Under.What, _game.Call("check", name, "picture=false").Text);
        Assert.Contains("is it past the limb's end", _game.Call("edit", name, "do=band LeftHand@1 wide=0.9 to=far gradient=red", "picture=false").Text);
    }

    [Fact]
    public void Skin_of_a_finger_is_not_to_be_smoothed()
    {
        Assert.All(new[] { "LeftHandIndex1", "RightHandThumb3", "LeftHandRing2", "LeftHandRing", "Pinky_01", "Finger" }, n => Assert.True(Blame.IsFinger(n), n));
        Assert.All(new[] { "LeftHand", "LeftForeArm", "Spring1", "String_2", "Earring1", "Spine1" }, n => Assert.False(Blame.IsFinger(n), n));
    }

    [Fact]
    public void A_limb_whose_twin_is_cut_otherwise_is_refused_and_the_step_for_both_is_named()
    {
        _game.Write("assets/unlike.mesh", Tubes());
        Assert.False(_game.Call("edit", "unlike", "do=move points x<-0.05 by=0,0.013,0.007", "picture=false").Failed);
        var said = _game.Call("edit", "unlike", "do=scale points bone:LeftForeArm by=1.2 both=on", "picture=false").Text;
        Has("have no twin on the other side", said);
        Has("nothing is done", said);
        Has("mirror image: `scale points bone:LeftForeArm,RightForeArm by=1.2 both=on`", said);
    }

    [Fact]
    public void Smooth_with_both_does_the_other_side_too()
    {
        MeshWeight[]? Of(string mesh, Vector3 near) { var m = _game.Studio.Model(mesh, _game.Root).Source; return m.WeightsOf(Enumerable.Range(0, m.Vertices.Count).MinBy(v => Vector3.Distance(m.Vertices[v], near))); }
        _game.Write("assets/both.mesh", Tubes((p, _) => MathF.Abs(p.X) > 0.14f ? [(p.X > 0f ? "Left" : "Right") is var side && p.Y > 1.2f ? (side + "Arm", 1f) : (side + "ForeArm", 1f)] : null));
        Assert.False(_game.Call("edit", "both", "do=weights points near:0.2,1.2,0,0.09 smooth=3 both=on", "picture=false").Failed);
        var (left, right) = (Of("both", new(0.2f, 1.2f, 0.05f)), Of("both", new(-0.2f, 1.2f, 0.05f)));
        Assert.Equal(2, left!.Length);
        Assert.Equal(left.Select(w => (w.Bone.Replace("Left", "Right"), w.Weight)).Order(), right!.Select(w => (w.Bone, w.Weight)).Order());
    }

    // The tubes with a cap on each shoulder, and a lock on the right of the head alone.
    private static string Capped(Func<Vector3, (string Bone, float Weight)[], (string Bone, float Weight)[]?>? weigh = null) => Tubes(weigh).Replace("bones {\n",
        "bones {\n    bone Cap_L parent=LeftArm { head 0.22 1.36 0; length 0.1 }\n    bone Cap_R parent=RightArm { head -0.22 1.36 0; length 0.1 }\n    bone Swing_LockR parent=Head { head -0.09 1.6 0; length 0.1 }\n", StringComparison.Ordinal);

    private MeshFile Source(string mesh) => _game.Studio.Model(mesh, _game.Root).Source;
    private static float On(MeshFile mesh, string bone, Func<Vector3, bool> where) => Enumerable.Range(0, mesh.Vertices.Count).Where(v => where(mesh.Vertices[v])).Sum(v => (mesh.WeightsOf(v) ?? []).Where(w => w.Bone == bone).Sum(w => w.Weight));

    [Fact]
    public void Weights_go_to_the_other_sides_own_bone_whatever_its_name()
    {
        static bool Sleeve(Vector3 p) => MathF.Abs(p.X) > 0.14f && p.Y > 1.2f;
        _game.Write("assets/capped.mesh", Capped((p, _) => Sleeve(p) ? [(p.X > 0f ? "Cap_L" : "Cap_R", 1f)] : null));
        _game.Write("assets/capless.mesh", Capped((p, _) => Sleeve(p) && p.X > 0f ? [("Cap_L", 1f)] : null));
        _game.Write("assets/capcopy.mesh", Capped());
        foreach (var (mesh, step) in new[] { ("capless", "weights x<-0.14 y>1.21 mirror=on"), ("capcopy", "weights y>1.21 from=capped") })
        {
            var edited = _game.Call("edit", mesh, "do=" + step, "picture=false");
            Assert.False(edited.Failed, edited.Text);
            Assert.DoesNotContain("of the other side:", edited.Text);
            var now = Source(mesh);
            Assert.True(On(now, "Cap_R", p => p.X < 0f) > 10f, mesh);
            Assert.True(On(now, "Cap_L", p => p.X > 0f) > 10f, mesh);
            Assert.True(On(now, "Cap_R", p => p.X > 0f) < 0.01f && On(now, "Cap_L", p => p.X < 0f) < 0.01f, mesh);
        }
    }

    [Fact]
    public void Corners_that_come_to_hang_on_the_other_side_are_told()
    {
        _game.Write("assets/astray.mesh", Capped());
        var edited = _game.Call("edit", "astray", "do=weights points near:0.2,1.3,0,0.06 to=Cap_R", "picture=false");
        Assert.False(edited.Failed, edited.Text);
        Assert.Matches(@"! [0-9]+ corners now hang on a bone of the other side: [0-9]+ on Cap_R \(instead of Cap_L\) about 0\.2[0-9]*,1\.[0-9]+,", edited.Text);
        // Once: what changes no weight says nothing of it, nor does what is right or lies in the middle.
        Assert.DoesNotContain("of the other side:", _game.Call("edit", "astray", "do=colour all tone=+0.1", "picture=false").Text);
        Assert.DoesNotContain("of the other side:", _game.Call("edit", "astray", "do=weights points near:0.2,1.3,0,0.06 to=Cap_L", "picture=false").Text);
        Assert.DoesNotContain("of the other side:", _game.Call("edit", "astray", "do=weights points near:0,1,0,0.12 to=LeftUpLeg:0.5,RightUpLeg:0.5", "picture=false").Text);
    }

    [Fact]
    public void A_bone_whose_pair_cannot_be_told_is_told()
    {
        _game.Write("assets/lock.mesh", Capped((p, _) => p.Y > 1.55f && p.X < -0.05f ? [("Swing_LockR", 1f)] : null));
        var edited = _game.Call("edit", "lock", "do=weights y>1.56 x>0.05 mirror=on", "picture=false");
        Assert.False(edited.Failed, edited.Text);
        Has("! which bone is Swing_LockR's pair on the other side cannot be told: what hangs on it hangs on Head there", edited.Text);
        // No clip turns the head: nothing to be seen in a pose, and no failure.
        Has("no clip shows a difference", edited.Text);
        var now = Source("lock");
        Assert.Equal(0f, On(now, "Swing_LockR", p => p.X > 0f));
        Assert.True(On(now, "Swing_LockR", p => p.X < 0f) > 1f);
    }

    // A bone more and every joint after it has another number: what is told of the edit poses each version by its own bones.
    [Theory]
    [InlineData("")]
    [InlineData("picture=false")]
    public void A_new_bone_and_its_weights_in_one_call_are_shown_in_a_clip(string picture)
    {
        var name = picture.Length > 0 ? "grown" : "grown_seen";
        _game.Write($"assets/{name}.mesh", Tubes());
        string Edit(params string[] words)
        {
            var answer = _game.Call("edit", [name, .. words, .. picture.Length > 0 ? new[] { picture } : []]);
            Assert.False(answer.Failed, answer.Text);
            return answer.Text;
        }
        var said = Edit("do=bone Swing_Cuff on=LeftForeArm at=0.2,1.05,0.04 to=0.2,0.95,0.04", "do=weights points near:0.2,1,0.04,0.05 to=Swing_Cuff");
        Has("new bone Swing_Cuff", said);
        Has("seen most in bend ", said);
        // A bone on the forearm goes as it does: another one more, before or after it, changes nothing.
        Edit("do=weights points near:0.2,1,0.04,0.05 to=LeftForeArm");
        Has("no clip shows a difference", Edit("do=bone Swing_Band on=Head at=0,1.7,0 to=0,1.6,0", "do=weights points near:0.2,1,0.04,0.05 to=Swing_Cuff"));
        Has("seen most in ", Edit("do=bone Swing_Strap on=RightArm at=0.2,1.05,0.04 to=0.2,0.95,0.04", "do=weights points near:0.2,1,0.04,0.05 to=Swing_Strap"));
        Has("seen most in ", Edit("undo=1", "do=weights points near:0.2,1,0.04,0.05 to=RightArm"));
        Edit("undo=all", "do=colour all tone=+0.1");
        // The same with what makes vertices, faces and a part beside it.
        foreach (var steps in new[] { new[] { "do=extrude bone:Head by=0.02", "do=part last to=cap" }, ["do=cut bone:LeftForeArm across=y at=1.01", "do=weights bone:LeftForeArm smooth=2"], ["do=cloth bone:Spine off=0.01 edge=0.005 to=vest", "do=weights vest smooth=2"], ["do=tube along=0,1.7,0.1:0,1.5,0.1 rows=0.02,0.02 to=plait gradient=red on=Swing_Lock"] })
        {
            Edit([$"do=bone Swing_Lock on=Head at=0,1.7,0.1 to=0,1.5,0.1", .. steps]);
            Edit("undo=1", "do=colour all tone=+0.1");
        }
    }

    [PictureFact]
    public void The_pictures_show_the_place_in_colours()
    {
        _game.Write("assets/shown.mesh", Tubes((p, _) => Forearm(p) ? [("LeftForeArm", 0.5f), ("RightHand", 0.5f)] : null));
        using var sheet = _game.Picture("rig", "shown", "clip=bend", "light=plain");
        Assert.True(Hot(sheet) > 100, $"{Hot(sheet)} hot pixels");
        using var weights = _game.Picture("rig", "tube", "view=weights", "bone=LeftForeArm", "light=plain");
        Assert.True(Hot(weights) > 100);
        Has("LeftForeArm moves ", _game.Call("rig", "tube", "view=weights", "bone=leftforearm", "picture=false").Text);
        Has("no bone `Tail`", _game.Call("rig", "tube", "view=weights", "bone=Tail").Text);
        using var edit = _game.Picture("edit", "shown", "do=weights points near:0.2,1.075,0.04,0.06 mirror=on", "light=plain");
        Assert.True(edit.Height > edit.Width / 2);

        static int Hot(SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32> image)
        {
            var hot = 0;
            for (var y = 0; y < image.Height; y++) for (var x = 0; x < image.Width; x++) if (image[x, y] is var p && p.R > 120 && p.G < 60) hot++;
            return hot;
        }
    }
}
