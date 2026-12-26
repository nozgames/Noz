//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an answer of `check`, `rig` and `ready` must not do: name a step that can't be done or makes it worse, call worse what is better, or
//  say one thing many times.
//

using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class TrialTests(TestGame game) : IClassFixture<TestGame>
{
    private string Call(string name, params string[] words) => game.Call(name, words).Text;
    private static void Fits(string pattern, string said) => Assert.True(Regex.IsMatch(said, pattern), $"{pattern}\nis not in\n{said}");

    // ---- one measure for a bent face ----

    // Five corners folded at a notch: seen flat it lies over itself, and no line between two of its corners looked like a cut.
    [Fact]
    public void A_face_that_is_named_as_bent_is_split()
    {
        game.Write("assets/notch.mesh", "version 2\npalette paint\nvertices {\n    v 0 0 0\n    v 0 0.4 0.9\n    v 1.7 -3 0.7\n    v 1.7 -3.6 2.1\n    v 0 -1 0.9\n}\nfaces part=body {\n    f 0 1 2 3 4 gradient=red\n}\n");
        var said = Call("edit", "notch", "picture=0", "do=split all");
        Assert.Contains("1 of 1 face split", said);
        var mesh = game.Studio.Model("notch", game.Root).Source;
        Assert.DoesNotContain(mesh.Faces, f => MeshFileCheck.IsBent(mesh.Vertices, f.Vertices));
        Assert.Contains("none of these is bent", Call("edit", "notch", "picture=0", "do=split all"));
    }

    // ---- steps that are tried first ----

    // Its elbow hangs half and half over 9 cm to either side.
    private static (string, float)[]? Soft(System.Numerics.Vector3 p, (string, float)[] sound) =>
        p.X > 0.1f && MathF.Abs(p.Y - 1.2f) < 0.09f ? [("LeftArm", 0.5f), ("LeftForeArm", 0.5f)] : null;

    [Fact]
    public void A_step_is_told_only_after_it_was_done_on_a_copy()
    {
        game.Write("assets/firm.mesh", RigTests.Tubes(clips: ""));
        game.Write("assets/soft.mesh", RigTests.Tubes(Soft, clips: ""));
        game.Write("art.cfg", "[approved]\ntubes = firm, soft\n");
        try
        {
            var line = Call("rig", "soft", "picture=false").Split('\n').First(l => l.Contains("LeftForeArm caves in", StringComparison.Ordinal));
            Assert.Matches("Tried on a copy: [0-9]+ -> [0-9]+ cm2 past the limits round it", line);
            var step = Regex.Match(line, "To try: edit soft do=\"([^\"]+)\"");
            Assert.True(step.Success, line);
            var done = game.Call("edit", "soft", "picture=false", "do=" + step.Groups[1].Value);
            Assert.False(done.Failed, done.Text);
            Assert.DoesNotContain("LeftForeArm caves in", Call("rig", "soft", "picture=false"));
        }
        finally { File.Delete(Path.Combine(game.Root, "art.cfg")); }
    }

    [Fact]
    public void A_step_that_can_not_be_done_is_known_before_it_is_told()
    {
        game.Write("assets/tried.mesh", TestGame.Rigged());
        var model = game.Studio.Model("tried", game.Root);
        Assert.Equal("", Tried.Fails(game.Studio, model, "edit tried do=\"weights faces:0-2 smooth=3\""));
        Assert.NotEqual("", Tried.Fails(game.Studio, model, "edit tried do=\"weights near:9,9,9,0.1 smooth=3\""));
        // One of several that finds nothing is no reason against the others; another mesh's step, or one to fill in, is not tried.
        Assert.Equal("", Tried.Fails(game.Studio, model, "edit tried do=\"weights near:9,9,9,0.1 smooth=3\" do=\"weights faces:0-2 smooth=3\""));
        Assert.Equal("", Tried.Fails(game.Studio, model, "edit other do=\"weights near:9,9,9,0.1 smooth=3\""));
        Assert.Equal("", Tried.Fails(game.Studio, model, "edit tried do=\"swap <file>\""));
    }

    // ---- better, and not worse ----

    // An arm in two colours that meet at the elbow. Every second point of the ring where they meet hangs on the other bone by more.
    private string Sleeve(string name, float apart, float ring = 1.2f, string above = "LeftArm", string below = "LeftForeArm") => Sleeve(game, name, apart, ring, above, below);
    internal static string Sleeve(TestGame game, string name, float apart, float ring, string above, string below)
    {
        (string, float)[]? Weigh(System.Numerics.Vector3 p, (string, float)[] sound) => apart > 0f && p.X > 0.1f && MathF.Abs(p.Y - ring) < 0.013f
            ? (int)MathF.Round((MathF.Atan2(p.X - 0.2f, p.Z) + MathF.Tau) / MathF.Tau * 12f) % 2 == 0 ? [(above, 0.5f + apart), (below, 0.5f - apart)] : [(above, 0.5f - apart), (below, 0.5f + apart)] : null;
        var mesh = MeshFile.Parse(RigTests.Tubes(Weigh, clips: ""), "a.mesh");
        foreach (var face in mesh.Faces)
        {
            var at = Choice.Middle(mesh, face);
            if (at.X > 0.1f && at.Y > 0.9f) (face.Plane, face.Gradient) = at.Y > ring ? ("upper", "red") : ("lower", "green");
        }
        game.Write($"assets/{name}.mesh", mesh.Write());
        return name;
    }

    // The sum of what is past a limit may fall by it all the same.
    [Fact]
    public void A_border_that_goes_in_teeth_since_is_no_better()
    {
        var (even, torn) = (game.Studio.Model(Sleeve("even", 0f), game.Root), game.Studio.Model(Sleeve("torn", 0.35f), game.Root));
        var one = Teeth.New(game.Studio, even, torn)[0];
        Assert.Equal(("lower", "upper"), (one.One, one.Other));
        Assert.InRange(one.Teeth, 3, 12);
        Assert.Empty(Teeth.New(game.Studio, torn, even));
        Assert.Empty(Teeth.New(game.Studio, torn, torn));
        // Every second point of the ring to the other bone, by an edit.
        var ring = Enumerable.Range(0, even.Source.Vertices.Count).Where(v => even.Source.Vertices[v] is var p && p.X > 0.1f && MathF.Abs(p.Y - 1.2f) < 0.013f).ToLookup(v => (int)MathF.Round((MathF.Atan2(even.Source.Vertices[v].X - 0.2f, even.Source.Vertices[v].Z) + MathF.Tau) / MathF.Tau * 12f) % 2);
        Fits("! the border lower/upper goes in teeth since: [0-9]+ of its points stand up to [0-9]+ mm out of its line in `", Call("edit", "even", "picture=false", $"do=weights vertices:{string.Join(',', ring[0])} to=LeftArm share=0.85; weights vertices:{string.Join(',', ring[1])} to=LeftForeArm share=0.85"));
        // `try=` counts it too: the value that leaves the border alone is the one it names, though it sets no limit right.
        var tried = Call("edit", "even", "picture=false", "undo=1", $"do=weights vertices:{string.Join(',', ring[0])} to=LeftForeArm share=0.85", "try=share=0.85|0.01");
        Fits("1\\. share=0.85: .*, [0-9]+ borders? spoiled", tried);
        Fits("(?m)^! spoiled: .*lower/upper", tried);
        Fits("to take one, here share=0.01:", tried);
    }

    // The same teeth from near and from far, and between two planes of one colour: what nobody sees is a line at the end, and no word of the verdict.
    [Fact]
    public void A_border_in_teeth_is_told_by_what_the_camera_shows_of_it()
    {
        var (even, torn) = (game.Studio.Model(Sleeve("calmly", 0f), game.Root), game.Studio.Model(Sleeve("sharply", 0.35f), game.Root));
        string Said(float scale, bool all = false) => Teeth.Said(game.Studio, even, torn, [new(System.Numerics.Vector3.UnitZ, scale), new(System.Numerics.Vector3.UnitX, scale)], "rig sharply since=calmly", all);
        Fits("^! the border lower/upper goes in teeth since: .*; [0-9]+ px on the game's screen; near:", Said(2f));
        Fits("^hardly seen, 1 border in teeth or waves since, .*: lower/upper [0-9]+ mm, [0-9]+ px \\(rig sharply since=calmly all=true\\)\n$", Said(0.05f));
        Fits("^hardly seen: the border lower/upper goes in teeth since: ", Said(0.05f, true));
        // The worst tooth is at the back of the arm: from the front nobody sees it.
        Assert.True(Teeth.Spoil(game.Studio, even, torn, [new(System.Numerics.Vector3.UnitX, 2f)]) > 0f);
        Assert.Equal(0f, Teeth.Spoil(game.Studio, even, torn, [new(System.Numerics.Vector3.UnitX, 0.05f)]));
        Assert.Equal(0f, Teeth.Spoil(game.Studio, torn, even, [new(System.Numerics.Vector3.UnitX, 2f)]));
        Assert.Equal(0f, Teeth.Spoil(game.Studio, even, torn, [new(System.Numerics.Vector3.UnitZ, 2f)]));
    }

    // A sleeve that is open at its end, looked into from two sides, and a face that is missing further up.
    [Fact]
    public void Looks_into_one_opening_are_one_place_and_a_missing_face_is_its_own()
    {
        const int Round = 12, Rows = 10, Gone = 5 * Round;
        var text = new System.Text.StringBuilder("version 2\npalette paint\nvertices {\n");
        for (var row = 0; row <= Rows; row++)
            for (var side = 0; side < Round; side++) text.Append(FormattableString.Invariant($"    v {0.1f * MathF.Cos(side * MathF.Tau / Round):0.#####} {row / (float)Rows} {0.1f * MathF.Sin(side * MathF.Tau / Round):0.#####}\n"));
        text.Append("}\nfaces part=sleeve {\n");
        for (var f = 0; f < Rows * Round; f++)
            if (f != Gone) text.Append($"    f {f} {f + Round} {f / Round * Round + Round + (f + 1) % Round} {f / Round * Round + (f + 1) % Round} gradient=red\n");
        text.Append($"    f {string.Join(' ', Enumerable.Range(Rows * Round, Round).Reverse())} gradient=red\n}}\n");
        game.Write("assets/gape.mesh", text.ToString());
        var model = game.Studio.Model("gape", game.Root);
        Finding Look(float x, float y, float z, float share, params int[] rim) => new() { What = Faults.Hole, Area = 0.01f, At = new(x, y, z), Rim = rim, Share = share };
        // The file has the missing one's number no more: those after it are one less.
        var (front, back, hole) = (Look(0.1f, 0f, 0f, 0.03f, 0, 1), Look(-0.1f, 0f, 0f, 0.02f, 6, 7), Look(0.1f, 0.5f, 0.02f, 0.01f, Gone - Round, Gone));
        List<Finding> found = [front, back, hole];
        var more = Openings.One(model, found);
        Assert.Equal([front, hole], found);
        Assert.Equal(1, more[front]);
        Assert.False(more.ContainsKey(hole));
    }

    // Nothing changed, and nobody approved: a sleeve's seam at the shoulder that is clean at rest.
    [Fact]
    public void A_seam_that_goes_in_teeth_with_the_arm_raised_is_a_row_with_its_pose()
    {
        Sleeve("calm", 0f, 1.37f, "Spine2", "LeftArm");
        Sleeve("jagged", 0.35f, 1.37f, "Spine2", "LeftArm");
        var said = Call("check", "jagged", "camera=any");
        Fits("the border lower/upper goes in teeth with the arm raised: [0-9]+ of its [0-9]+ points there stand up to [0-9]+ mm out of its line, a bend at rest, in .* frame [0-9]+; near:", said);
        Fits("(?m)^jagged: .*1 border goes in teeth with an arm raised", said);
        Assert.Contains("raised.Left: the border lower/upper goes in teeth", Call("ready", "jagged"));
        Assert.DoesNotContain("in teeth", Call("check", "calm", "camera=any"));
        Assert.DoesNotContain("raised.", Call("ready", "calm"));
    }

    // Two slopes and between them a band so wide, each an island of its own; then the band goes to the first.
    private static (MeshFile Was, MeshFile Is) Seam(float wide)
    {
        string Of(string edges) => FormattableString.Invariant($"version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {{\n    v -1 0 1\n    v -1 0 -1\n    v 0 1 1\n    v 0 1 -1\n    v {wide} 1 1\n    v {wide} 1 -1\n    v {1 + wide} 0 1\n    v {1 + wide} 0 -1\n}}\nfaces part=roof {{\n    f 0 2 3 1 gradient=green\n    f 2 4 5 3 gradient=green\n    f 4 6 7 5 gradient=green\n}}\nedges {{\n{edges}}}\n");
        return (MeshFile.Parse(Of("    sharp 2 3\n    sharp 4 5\n"), "a.mesh"), MeshFile.Parse(Of("    sharp 4 5\n"), "b.mesh"));
    }

    [Theory]
    [InlineData(0.01f, "was a sliver 10 mm wide", 0)]
    [InlineData(0.3f, "was a piece 261 mm wide", 1)]
    public void An_island_that_went_into_its_neighbour_is_told_by_what_it_was(float wide, string kind, int seen)
    {
        var (was, now) = Seam(wide);
        var change = new IslandChange(was, now);
        Assert.Contains(kind, change.Says(Assert.Single(change.Joined)));
        Assert.Equal(seen, change.Seen);
        Assert.Equal(seen == 0, change.Verdict().Length == 0);
    }

    // The light of the older one went over every border: that there are planes now, and one of them is not even, is no step back.
    [Fact]
    public void A_body_that_had_no_light_by_planes_is_not_better_than_one_that_has()
    {
        game.Write("assets/lit.mesh", LeakTests.Roof(2f));
        game.Write("assets/unlit.mesh", LeakTests.Roof(2f).Replace("island_normals 1\n", ""));
        var said = Call("check", "lit", "camera=any", "since=unlit");
        Assert.DoesNotMatch("(?<!no )worse than before", said);
        Assert.Contains("all of them no worse than before", said);
    }

    [Fact]
    public void A_step_that_mends_its_place_and_cuts_the_rest_is_worse()
    {
        var was = new Whole(10, 0.05f, 2);
        Assert.Equal("", new Whole(9, 0.04f, 2).WorseThan(was));
        Assert.Equal("", new Whole(11, 0.03f, 2).WorseThan(was));          // a large one, parted
        Assert.Contains("10 -> 11", new Whole(11, 0.05f, 2).WorseThan(was));
        Assert.Contains("border isn't clean 2 -> 3", new Whole(9, 0.04f, 3).WorseThan(was));
    }

    // ---- one thing once ----

    [Fact]
    public void Looks_wait_in_one_line_while_a_row_is_open()
    {
        // A lid with a hole in its middle.
        var box = TestGame.Box().Replace("}\nfaces", "    v -0.2 2 0.2\n    v 0.2 2 0.2\n    v 0.2 2 -0.2\n    v -0.2 2 -0.2\n}\nfaces", StringComparison.Ordinal);
        game.Write("assets/lidless.mesh", box.Replace("    f 3 2 6 7 gradient=green\n", "    f 3 2 9 8 gradient=green\n    f 2 6 10 9 gradient=green\n    f 6 7 11 10 gradient=green\n    f 7 3 8 11 gradient=green\n", StringComparison.Ordinal));
        var said = Call("ready", "lidless");
        Fits("(?m)^[0-9]+ looks for the end, when nothing is open: look\\.[a-z]+, ", said);
        Assert.DoesNotContain("picture: look lidless clay=true", said);
        // Where the eye goes in, not the middle of the wall it sees from behind.
        Fits("broken\\.hole: a hole.*; one looks in past faces:[0-9,-]+ at near:[^;]+; what one sees there: near:", said);
        Assert.Contains("picture: look lidless clay=true", Call("ready", "lidless", "list=true"));
    }

    // Whoever judged the list says all of it in one call, each row in words of its own; one that is refused takes none.
    [Fact]
    public void Several_rows_are_answered_in_one_call()
    {
        game.Write("assets/one.mesh", TestGame.Box());
        game.Write("assets/two.mesh", TestGame.Box());
        game.Write("shot.png", "a picture");
        Call("ready", "one");
        Call("ready", "two");
        string[] By = ["by=Ada", "picture=shot.png"];
        const string Far = "one look.far = a red and green post, known at once from afar", Form = "two look.form = a plain box in clay, all its corners read";
        var refused = game.Call("ready", ["one,two", $"answers={Far}; {Form}; two look.none = there is no such row at all", .. By]);
        Assert.True(refused.Failed);
        Assert.Contains("two has no open row `look.none`", refused.Text);
        Assert.Contains("None of the rows is taken", refused.Text);
        refused = game.Call("ready", ["one,two", $"answers={Far}; two look.form = good", .. By]);
        Assert.True(refused.Failed);
        Assert.False(File.Exists(Path.Combine(game.Root, "assets/one.ready")));
        game.Write("answers.txt", $"# judged by Ada\n- {Far}\n- {Form}\n");
        var said = game.Call("ready", ["one,two", "answers=answers.txt", .. By]);
        Assert.False(said.Failed, said.Text);
        Assert.Contains("look.far: seen by Ada", said.Text);
        Assert.Contains("look.form: seen by Ada", said.Text);
        Assert.Contains("a red and green post", File.ReadAllText(Path.Combine(game.Root, "assets/one.ready")));
    }

    [Fact]
    public void A_list_is_the_same_from_a_shell_and_from_a_program()
    {
        string[] List(JsonNode value) => new Args(new JsonObject { ["each"] = value }, game.Root).List("each");
        Assert.Equal(["face:a", "b"], List("face:a,b"));
        Assert.Equal(["face:a", "b"], List(new JsonArray("face:a,b")));
        Assert.Equal(["face:a", "b"], List(new JsonArray("face:a", "b")));
    }

    // ---- why ----

    [Fact]
    public void A_hole_is_told_by_the_open_edge_behind_it_and_filled_there()
    {
        var box = TestGame.Box().Replace("}\nfaces", "    v -0.2 2 0.2\n    v 0.2 2 0.2\n    v 0.2 2 -0.2\n    v -0.2 2 -0.2\n}\nfaces", StringComparison.Ordinal);
        game.Write("assets/leaky.mesh", box.Replace("    f 3 2 6 7 gradient=green\n", "    f 3 2 9 8 gradient=green\n    f 2 6 10 9 gradient=green\n    f 6 7 11 10 gradient=green\n    f 7 3 8 11 gradient=green\n", StringComparison.Ordinal));
        Assert.Contains("why, with a step that was tried: check leaky why=true", Call("check", "leaky", "camera=any"));
        var said = Call("check", "leaky", "camera=any", "why=true");
        Fits("what lets one in is the open edge behind it, 4 corners round near:-?0,2,-?0,", said);
        var step = Regex.Match(said, "to try: edit leaky do=\"(fill [^\"]+)\"").Groups[1].Value;
        Assert.NotEqual("", step);
        Assert.False(game.Call("edit", "leaky", "picture=false", "do=" + step).Failed);
        Assert.DoesNotContain("a hole", Call("check", "leaky", "camera=any"));
    }

    // Whoever took it back knows why. The numbers of its faces may be others by then; done again it is meant after all.
    [Fact]
    public void A_step_that_was_taken_back_is_not_offered_again()
    {
        var box = TestGame.Box().Replace("}\nfaces", "    v -0.2 2 0.2\n    v 0.2 2 0.2\n    v 0.2 2 -0.2\n    v -0.2 2 -0.2\n}\nfaces", StringComparison.Ordinal);
        game.Write("assets/again.mesh", box.Replace("    f 3 2 6 7 gradient=green\n", "    f 3 2 9 8 gradient=green\n    f 2 6 10 9 gradient=green\n    f 6 7 11 10 gradient=green\n    f 7 3 8 11 gradient=green\n", StringComparison.Ordinal));
        var step = Regex.Match(Call("check", "again", "camera=any", "why=true"), "to try: edit again do=\"(fill [^\"]+)\"").Groups[1].Value;
        Assert.NotEqual("", step);
        Call("edit", "again", "picture=false", "do=" + step);
        Call("edit", "again", "picture=false", "undo=1");
        var said = Call("check", "again", "camera=any", "why=true");
        Assert.DoesNotContain("to try: edit again do=\"fill", said);
        Assert.Contains($"no step: `{step}` was done here and taken back", said);
        var draft = game.Studio.Drafts.Of(Path.Combine(game.Root, "assets", "again.mesh"));
        var mesh = NoZ.Editor.Graphics3D.MeshFile.Parse(File.ReadAllText(draft.Path), draft.Path);
        Assert.True(draft.WasUndone([step], mesh));
        Assert.False(draft.WasUndone(["fill faces:0"], mesh));
        Call("edit", "again", "picture=false", "do=" + step);
        Assert.False(draft.WasUndone([step], mesh));
    }

    // A step is judged by all it does: what mends one place and opens another is none.
    [Fact]
    public void What_a_step_breaks_elsewhere_is_named()
    {
        game.Write("assets/shut.mesh", TestGame.Box());
        game.Write("assets/ajar.mesh", TestGame.Box().Replace("    f 3 2 6 7 gradient=green\n", "", StringComparison.Ordinal));
        var (shut, ajar) = (game.Studio.Model("shut", game.Root), game.Studio.Model("ajar", game.Root));
        Assert.StartsWith("a hole, ", Brings.Of(game.Studio, shut, ajar), StringComparison.Ordinal);
        Assert.Equal("", Brings.Of(game.Studio, ajar, shut));
    }

    [Fact]
    public void A_share_that_jumps_between_two_rows_is_named_with_its_width()
    {
        static MeshFile Skirt(params float[] shares) => MeshFile.Parse("version 1\npalette paint\nbones {\n    bone Hips { head 0 1 0; length 1 }\n    bone LeftUpLeg parent=Hips { head 0 1 0; length 1 }\n}\nvertices {\n"
            + string.Concat(shares.SelectMany((w, row) => new[] { 0f, 0.05f }.Select(x => FormattableString.Invariant($"    v {x} {1f - row * 0.05f} 0 {{ w LeftUpLeg {w}; w Hips {1f - w} }}\n")))) + "}\nfaces part=skirt {\n"
            + string.Concat(Enumerable.Range(0, shares.Length - 1).Select(r => $"    f {r * 2} {r * 2 + 2} {r * 2 + 3} {r * 2 + 1} gradient=red\n")) + "}\n", "skirt.mesh");
        var at = new System.Numerics.Vector3(0f, 0.9f, 0f);
        var torn = Causes.Most(Skirt(0f, 0.1f, 0.45f, 0.75f, 1f), at, 0.2f, 0.01f);
        Assert.Equal((0.35f, 0.05f), (MathF.Round(torn.By, 3), MathF.Round(torn.Over, 3)));
        Assert.InRange(Causes.Most(Skirt(0f, 0.25f, 0.5f, 0.75f, 1f), at, 0.2f, 0.01f).By, 0.24f, 0.26f);
        // A hem's two points are no two rows.
        Assert.Equal(0f, Causes.Most(Skirt(0f, 0.5f, 1f), at, 0.2f, 0.06f).By);
    }

    [Fact]
    public void Round_shading_is_told_where_the_approved_ones_have_planes()
    {
        game.Write("assets/planed.mesh", LeakTests.Roof(2f));
        game.Write("assets/rounded.mesh", LeakTests.Roof(2f).Replace("island_normals 1\n", ""));
        Assert.Contains("its planes were not judged: it has no `island_normals`", Call("check", "rounded", "camera=any", "beside=planed"));
        Assert.DoesNotContain("not judged", Call("check", "planed", "camera=any", "beside=rounded"));
    }

    // ---- the wrong one of two ----

    // A flat front, above it a small band of another plane, turned by 30 degrees, in which two faces have the front's name.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Of_two_planes_the_smaller_is_the_one_out_of_place(bool elsewhere)
    {
        var (points, faces) = (new System.Text.StringBuilder(), new System.Text.StringBuilder());
        var count = 0;
        void Quad(float x, float y, float z, System.Numerics.Vector3 up, string plane)
        {
            foreach (var p in new[] { new System.Numerics.Vector3(x, y, z), new(x + 1, y, z), new System.Numerics.Vector3(x + 1, y, z) + up, new System.Numerics.Vector3(x, y, z) + up }) points.Append(FormattableString.Invariant($"    v {p.X:0.######} {p.Y:0.######} {p.Z:0.######}\n"));
            faces.Append($"    f {count} {count + 1} {count + 2} {count + 3} gradient=red plane={plane}\n");
            count += 4;
        }
        var turned = new System.Numerics.Vector3(0f, MathF.Cos(MathF.PI / 6f), -MathF.Sin(MathF.PI / 6f));
        for (var x = 0; x < 10; x++) for (var y = -10; y < 0; y++) Quad(x, y, 0f, System.Numerics.Vector3.UnitY, "front");
        for (var x = 0; x < 6; x++) for (var y = 0; y < 2; y++) Quad(x, turned.Y * y, turned.Z * y, turned, y == 0 && (x is 1 or 4) ? "front" : "side");
        if (elsewhere) for (var x = 20; x < 25; x++) for (var y = 0; y < 5; y++) Quad(x, turned.Y * y, turned.Z * y, turned, "side");
        var found = Patch.Find(MeshFile.Parse($"version 1\npalette paint\nvertices {{\n{points}}}\nfaces part=thigh {{\n{faces}}}\n", "thigh.mesh"));
        if (!elsewhere) { Assert.Empty(found); return; }
        var one = Assert.Single(found);
        Assert.Equal(("side", "front", 10), (one.Of, one.Among, one.Faces.Length));
    }

    [Fact]
    public void Two_that_have_nothing_in_common_are_told_each_by_itself()
    {
        game.Write("assets/first.mesh", TestGame.Box());
        game.Write("assets/second.mesh", LeakTests.Arch(3));
        game.Write("assets/taller.mesh", TestGame.Box(2.2f));
        var said = Call("check", "first", "since=second", "camera=any");
        Assert.Contains("first and second are meshes of their own, neither made out of the other", said);
        Assert.DoesNotContain("worse than before", said);
        Fits("(?m)^second: ", said);
        // Made out of it: half of its points are where they were.
        Assert.DoesNotContain("meshes of their own", Call("check", "taller", "since=first", "camera=any"));
    }

    // What swings goes with its bone; what a clip turns or something else hangs on stays.
    [Fact]
    public void A_bone_left_out_by_name_goes_with_what_hung_on_it()
    {
        var text = TestGame.Rigged().Replace("    bone Head parent=Hips { head 0 1 0; length 1 }\n", "    bone Head parent=Hips { head 0 1 0; length 1 }\n    bone Swing_Curl parent=Head { head 0 1.5 0; length 0.2 }\n    bone Swing_Band parent=Head { head 0 1.5 0; length 0.2 }\n", StringComparison.Ordinal)
            .Replace("}\nfaces part=figure {\n", "    v 0 1.5 0 { w Swing_Curl 1 }\n    v 0.1 1.5 0 { w Swing_Curl 1 }\n    v 0 1.8 0 { w Swing_Curl 1 }\n    v 0.3 1.5 0 { w Swing_Band 1 }\n    v 0.4 1.5 0 { w Swing_Band 1 }\n    v 0.3 1.8 0 { w Swing_Band 1 }\n}\nfaces part=curl {\n    f 16 17 18 gradient=red\n}\nfaces part=band {\n    f 19 20 21 gradient=red\n}\nfaces part=figure {\n", StringComparison.Ordinal);
        game.Write("assets/curly.mesh", text);
        var said = Call("new", "cropped", "from=curly", "without=bone:Swing_Curl", "picture=false");
        Assert.Contains("and the bone Swing_Curl, on which nothing else hung", said);
        Assert.Equal(["Hips", "Head", "Swing_Band"], game.Studio.Model("cropped", game.Root).Source.Bones.Select(b => b.Name));
    }

    // ---- walls round nothing ----

    // Three walls of a drawn-out triangle on a large even floor: too small for the rows of the light, and yet each of them has two tones.
    [Fact]
    public void A_small_ring_of_walls_that_faces_no_way_is_told_with_the_marks_that_mend_it()
    {
        game.Write("assets/ring.mesh", "version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n    v -1 0 1\n    v 1 0 1\n    v 1 0 -1\n    v -1 0 -1\n"
            + "    v 0 0.3 0.01\n    v 0.0087 0.3 -0.005\n    v -0.0087 0.3 -0.005\n    v 0 0.32 0.01\n    v 0.0087 0.32 -0.005\n    v -0.0087 0.32 -0.005\n}\nfaces part=body {\n    f 0 1 2 3 gradient=green\n    f 4 5 8 7 gradient=red\n    f 5 6 9 8 gradient=red\n    f 6 4 7 9 gradient=red\n}\n");
        var said = Call("check", "ring", "camera=any");
        Assert.Contains("faces no way as a whole", said);
        Assert.Contains("faces:1-3", said);
        var step = Regex.Match(said, "to part it: edit ring do=\"([^\"]+)\"").Groups[1].Value;
        Assert.Equal("sharp edges=4-7,5-8,6-9", step);
        Assert.False(game.Call("edit", "ring", "picture=false", "do=" + step).Failed);
        Assert.DoesNotContain("faces no way", Call("check", "ring", "camera=any"));
    }
}
