//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  ready: what is open, what goes by a reason and what doesn't, what comes back, and the check of a game's tests by the kept
//  files alone.
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class ReadyTests : IDisposable
{
    private const string Reason = "why=The lid has no hinge because this one is nailed shut";
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    private Answer Ready(params string[] words) => _game.Call("ready", words);
    private Answer Kept() => Ready("kept=true");
    private string Record => Path.Combine(_game.Root, "assets/box.ready");
    private static void Has(string expected, string text) => Assert.True(text.Contains(expected, StringComparison.Ordinal), $"`{expected}` is not in: {text}");

    private void Rules(string more = "") => _game.Write("art.cfg", "[ready]\nmeshes = box\n\n[needs box]\nsockets = hinge\n" + more);

    // Whatever there is to look at on it, seen.
    private void Looked(string mesh)
    {
        _game.Write("seen.png", "a picture");
        foreach (var line in Ready(mesh, "list=true").Text.Split('\n').Select(l => l.Split(' ')).Where(w => w.Length > 1 && w[1].StartsWith("look.", StringComparison.Ordinal)).ToArray())
            Assert.False(Ready(mesh, "seen=" + line[1].TrimEnd(':'), "by=Ada", $"saw=It stands there whole, as one looks for {line[1]}", "picture=seen.png").Failed);
    }

    public ReadyTests() => _game.Write("assets/paint_box.mesh", TestGame.Box(3f));

    [Fact]
    public void An_open_row_goes_by_a_reason_of_its_own_and_the_next_run_asks_nothing_anew()
    {
        Rules();
        var first = Ready("box");
        Assert.Equal(1, first.Code);
        Has("box: NOT READY: 1 open, 3 to look at", first.Text);
        Has("1. needs.socket: the game needs of it what it has not: socket hinge", first.Text);
        Assert.False(File.Exists(Record));
        Has($"{NoZ.Art.Ready.Parts.Count(p => p.Kind == NoZ.Art.Ready.Mesh)} of them as kept", Ready("box").Text);

        Has("by= is missing", Ready("box", "accept=1", Reason).Text);
        Has("in a sentence", Ready("box", "accept=1", "by=Ada", "why=it is fine").Text);
        Has("no reason", Ready("box", "accept=1", "by=Ada", "why=the other approved ones have this fault too").Text);
        Has("one row at a time", Ready("box", "accept=all", "by=Ada", Reason).Text);
        Has("one row of one mesh", Ready("box,paint_box", "accept=1", "by=Ada", Reason).Text);
        Has("there is no row 40", Ready("box", "accept=40", "by=Ada", Reason).Text);
        Looked("box");
        Assert.Equal(1, Kept().Code);

        var accepted = Ready("box", "accept=1", "by=Ada", Reason);
        Assert.False(accepted.Failed, accepted.Text);
        Assert.Equal(0, accepted.Code);
        var text = Ready("box").Text;
        Has("box: READY: 1 accepted, 3 seen", text);
        Has("nailed shut\", Ada on ", text);
        Assert.Equal(0, Kept().Code);
        Has("1 of 1 ready", Kept().Text);
        Has("box: READY", Ready("box", "list=true").Text);
    }

    [Fact]
    public void What_has_changed_since_is_out_of_date_and_other_line_ends_are_no_change()
    {
        Has("nothing has to be ready", Kept().Text);
        Rules();
        Has("box: no file of it: art ready box keep=on", Kept().Text);
        Ready("box");
        Has("box: no file of it", Kept().Text);
        Ready("box", "accept=needs.socket", "by=Ada", Reason);
        Looked("box");
        Assert.Equal(0, Kept().Code);
        var file = Path.Combine(_game.Root, "assets/box.mesh");
        var sound = File.ReadAllText(file);
        File.WriteAllText(file, sound.Replace("\n", "\r\n"));
        Assert.Equal(0, Kept().Code);
        _game.Write("assets/box.mesh", TestGame.Box(2.5f));
        Has("box: out of date, changed since: box.mesh", Kept().Text);
        Has("not run since", NoZ.Art.Ready.Stands(_game.Studio, _game.Studio.Model("box", _game.Root)));
        Has("(accepted before by Ada, and what it was said of has changed since)", Ready("box").Text);

        // A half that a merge left, and a line it broke.
        var kept = File.ReadAllText(Record);
        File.WriteAllText(Record, string.Join('\n', kept.Split('\n').Where(l => !l.StartsWith("part needs", StringComparison.Ordinal))));
        Has("out of date, never asked: needs", Kept().Text);
        File.WriteAllText(Record, kept + "<<<<<<< HEAD\n");
        Has("a line of its file is none", Kept().Text);
        // Rules of the game that change are asked anew as well.
        File.WriteAllText(Record, kept);
        Rules("bones = Tail\n");
        Has("out of date", Kept().Text);
    }

    // Older tools asked every mesh of a game with moments for a look in the running game.
    [Fact]
    public void A_mesh_is_judged_in_poses_and_the_row_that_sent_to_the_running_game_is_read_and_dropped()
    {
        Rules("\n[moments]\nrun = game.exe\n");
        _game.Write("assets/figure.mesh", TestGame.Rigged().Replace("clips {\n    clip nod \"nod.anim\"\n}\n", ""));
        Assert.DoesNotContain("moment:", Ready("figure").Text);
        Ready("box", "accept=needs.socket", "by=Ada", Reason);
        Looked("box");
        Assert.Equal(0, Kept().Code);
        var kept = File.ReadAllText(Record);
        var row = "row look.game part=look state=look says=\"in the running game, in a moment of it\" picture=\"look box clip=moment:<one>\"\n";
        foreach (var said in new[] { "", "seen look.game saw=\"He stands there as in the pose\" picture=\"a.png 0123\" by=\"Ada\" from=\"\" on=2026-12-25 asked=1 of=\"assets/box.mesh 0123\"\n" })
        {
            File.WriteAllText(Record, kept + row + said);
            Assert.Equal(0, Kept().Code);
            var text = Ready("box").Text;
            Has("box: READY: 1 accepted, 3 seen", text);
            Assert.DoesNotContain("look.game", text);
        }
    }

    [Fact]
    public void Whoever_only_looks_changes_no_source()
    {
        _game.Write("art.cfg", "[ready]\nmeshes = box\n");
        string[] Sources() => [.. Directory.EnumerateFiles(Path.Combine(_game.Root, "assets"), "*", SearchOption.AllDirectories).Order().Select(f => $"{f} {File.GetLastWriteTimeUtc(f).Ticks}")];
        var before = Sources();
        Ready("box");
        var parts = NoZ.Art.Ready.Parts.Count(p => p.Kind == NoZ.Art.Ready.Mesh);
        Has($"{parts} of them as kept", Ready("box").Text);
        Ready("box", "list=true");
        Assert.Equal(before, Sources());
        Has("keep=on keeps", Ready("box", "keep=on", "list=true").Text);

        Has("box: NOT READY", Ready("box", "keep=on").Text);
        Has("box: NOT READY: 3 to look at", Kept().Text);
        // As it is there it is left alone, also by one whose own folder is empty.
        before = Sources();
        Directory.Delete(Path.Combine(_game.Root, ".noz/art/ready"), true);
        Has($"{parts} of them as kept", Ready("box").Text);
        Assert.Equal(before, Sources());
        // It follows the mesh.
        _game.Write("assets/box.mesh", TestGame.Box(2.5f));
        Has("out of date", Kept().Text);
        Ready("box");
        Has("box: NOT READY: 3 to look at", Kept().Text);
        Looked("box");
        Assert.Equal(0, Kept().Code);
    }

    [Fact]
    public void What_is_to_be_looked_at_stays_so_until_somebody_says_what_was_seen_on_which_picture()
    {
        _game.Write("art.cfg", "[ready]\nmeshes = b*\n\n[ready mesh box]\nmenu = look: it stands well in the menu | look {mesh} light=plain\ncount = run: echo 12 lids\nlid = run: echo {mesh} has none&& exit 3\n");
        var text = Ready("box").Text;
        Has("game.lid: box has none", text);
        Has("game.count (12 lids)", text);
        Has("game.menu: it stands well in the menu\n   picture: look box light=plain", text);
        const string saw = "saw=The lid lies flat and the front is red";
        Has("picture= is missing", Ready("box", "seen=game.menu", "by=Ada", saw).Text);
        Has("there is no picture", Ready("box", "seen=game.menu", "by=Ada", saw, "picture=none.png").Text);
        Has("is measured, not looked at", Ready("box", "seen=game.lid", "by=Ada", saw, "picture=art.cfg").Text);
        _game.Write("menu.png", "a picture");
        Assert.DoesNotContain("game.menu", Ready("box", "seen=game.menu", "by=Ada", saw, "picture=menu.png").Text.Split(':')[^1]);
        Has("SEEN\n   game.menu: it stands well in the menu\n      \"The lid lies flat and the front is red\", Ada on ", Ready("box").Text);
        // Nobody has seen the mesh as it is now.
        _game.Write("assets/box.mesh", TestGame.Box(2.5f));
        Has("game.menu: it stands well in the menu (seen before by Ada", Ready("box").Text);
    }

    [Fact]
    public void Whoever_made_it_is_told_as_its_maker()
    {
        Rules();
        _game.Git("checkout", "-q", "-B", "main");
        _game.Git("checkout", "-q", "-b", "maker");
        _game.Write("assets/box.mesh", TestGame.Box(2.2f));
        Ready("box");
        Has("whoever reads the list sees that", Ready("box", "accept=1", "by=Ada", Reason).Text);
        Has("ITS MAKER, from maker", Ready("box").Text);
        _game.Git("add", ".");
        _game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "higher");
        _game.Git("branch", "-f", "main");
        _game.Git("checkout", "-q", "-b", "reader", "main");
        Assert.DoesNotContain("maker", Ready("box", "accept=needs.socket", "by=Bea", Reason).Text);
        Assert.DoesNotContain("ITS MAKER", Ready("box").Text);
    }

    // A call that comes later has to say here where `ready` asks it, or why it doesn't: nobody forgets a check.
    [Fact]
    public void Every_call_is_asked_by_a_part_or_says_why_not()
    {
        Assert.Equal(Calls.All.Select(c => c.Name).Order(StringComparer.Ordinal), MeshReady.Asks.Keys.Order(StringComparer.Ordinal));
        var parts = MeshReady.Parts.Select(p => p.Id).ToArray();
        foreach (var (call, asked) in MeshReady.Asks)
            if (!asked.StartsWith('-')) Assert.All(asked.Split(", "), p => Assert.True(parts.Contains(p), $"{call}: no part {p}")); else Assert.True(asked.Length > 6, call);
        Assert.Equal(parts.Length, parts.Distinct().Count());
        // Each of them is asked by a call, or is ready's own.
        Assert.All(parts, p => Assert.Contains(MeshReady.Asks.Values, a => a.Split(", ").Contains(p)));
    }

    [Fact]
    public void A_rig_that_breaks_is_a_row_with_its_step_and_goes_by_the_mend()
    {
        // The elbow's two bones meet in one line.
        static (string, float)[]? Hard(System.Numerics.Vector3 p, (string, float)[] sound) => p.X > 0.15f && p.Y is > 1.05f and < 1.36f ? [(p.Y > 1.2f ? "LeftArm" : "LeftForeArm", 1f)] : null;
        _game.Write("assets/bend.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 0 85 0; r 30 0 170 0")));
        _game.Write("assets/tube.mesh", RigTests.Tubes(Hard, clips: "    clip bend \"bend.anim\"\n"));
        var text = Ready("tube").Text;
        Has("rig.Left", text);
        Has("clip=bend", text);
        Has("look.bent", text);
        var row = text.Split('\n').First(l => l.Contains(" rig.Left", StringComparison.Ordinal)).Split(' ')[1].TrimEnd(':');
        Has("accepted by Ada", Ready("tube", "accept=" + row, "by=Ada", "why=The elbow of this doll is a peg in a hole").Text);
        Assert.DoesNotContain($" {row}:", Ready("tube").Text.Split("ACCEPTED")[0]);
        // It bends otherwise now: whatever was said was said of another movement.
        _game.Write("assets/bend.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 0 84 0; r 30 0 168 0")));
        Has("(accepted before by Ada", Ready("tube").Text);
        _game.Write("assets/bend.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", "r 0 0 0 0; r 15 -60 0 0; r 30 0 0 0")));
        _game.Write("assets/tube.mesh", RigTests.Tubes(clips: "    clip bend \"bend.anim\"\n"));
        Assert.DoesNotContain($" {row}:", Ready("tube").Text);
    }

    // The list that is shown is made of what was just found, `accept=2` is looked up in what was written of it: rounded.
    [Fact]
    public void A_number_means_the_same_row_in_the_list_and_in_its_record()
    {
        var record = new ReadyRecord { Subject = "box" };
        foreach (var part in new[] { "broken", "light", "rig" }) record.Parts[part] = "0";
        record.Rows.Add(("light", new() { Id = "light.bent", State = ReadyState.Open, Says = "bent", Past = 1.201f }));
        record.Rows.Add(("broken", new() { Id = "broken.hole", State = ReadyState.Open, Says = "a hole", Past = 1.199f }));
        record.Rows.Add(("rig", new() { Id = "rig.LeftArm", State = ReadyState.Open, Says = "thin", Past = 3f }));
        var path = Path.Combine(_game.Root, "ranked.ready");
        record.Save(path);
        string[] shown = [.. record.Ranked.Select(r => r.Row.Id)];
        Assert.Equal(["rig.LeftArm", "broken.hole", "light.bent"], shown);
        Assert.Equal(shown, ReadyRecord.Load(path).Ranked.Select(r => r.Row.Id));
    }

    [Fact]
    public void A_place_that_breaks_keeps_its_name_when_another_bone_is_the_worst_there()
    {
        static ReadyRow Row(string id, float y) => new() { Id = id, At = new(0.2f, y, 0f) };
        var before = new ReadyRecord();
        before.Said.Add(new("rig.LeftArm", false, "A peg in a hole", "Ada") { At = new(0.2f, 1.2f, 0f) });
        before.Rows.Add(("rig", Row("rig.LeftHand", 0.9f)));
        var rows = new List<ReadyRow> { Row("rig.LeftForeArm", 1.21f), Row("rig.LeftForeArm", 0.91f), Row("rig.LeftForeArm", 0.5f), Row("rig.LeftArm", 0.2f), Row("rig.torn", 1.2f) };
        NoZ.Art.Ready.Number(rows, before);
        // The third is new; the fourth finds its name taken; what is torn is another kind of fault.
        Assert.Equal(["rig.LeftArm", "rig.LeftHand", "rig.LeftForeArm", "rig.LeftArm:2", "rig.torn"], rows.Select(r => r.Id));
    }

    [Fact]
    public void What_is_broken_is_open_and_one_without_clips_is_bent_all_the_same()
    {
        // A box without its lid.
        var lines = TestGame.Box().Split('\n');
        _game.Write("assets/open.mesh", string.Join('\n', lines.Where(l => !l.Contains("f 3 2 6 7", StringComparison.Ordinal))));
        Has("broken.hole: a hole", Ready("open").Text);
        _game.Write("assets/still.mesh", RigTests.Tubes(clips: ""));
        var still = Ready("still").Text;
        Has("rig (0 clips and the test poses)", still);
        Assert.DoesNotContain("skeleton.poses", still);
    }

    // Two halves of a post, one on the hips and one on the head, whose rims lie half a millimetre apart.
    private static string Post(string upper)
    {
        var text = new System.Text.StringBuilder("version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 0.5 }\n    bone Head parent=Hips { head 0 1 0; length 0.5 }\n}\nclips {\n    clip nod \"nod.anim\"\n}\nvertices {\n");
        foreach (var (y, bone) in new[] { (0f, "Hips"), (1f, "Hips"), (1.0005f, upper), (2f, upper) })
            foreach (var (x, z) in new[] { (-0.3f, 0.3f), (0.3f, 0.3f), (0.3f, -0.3f), (-0.3f, -0.3f) }) text.Append(FormattableString.Invariant($"    v {x} {y} {z} {{ w {bone} 1 }}\n"));
        text.Append("}\nfaces part=post {\n");
        foreach (var half in new[] { 0, 8 })
            for (var side = 0; side < 4; side++) text.Append($"    f {half + side} {half + (side + 1) % 4} {half + 4 + (side + 1) % 4} {half + 4 + side} gradient=green\n");
        return text.Append("    f 3 2 1 0 gradient=green\n    f 12 13 14 15 gradient=green\n}\n").ToString();
    }

    [Fact]
    public void Points_on_each_other_are_told_when_they_part_and_one_sees_in()
    {
        _game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 40 0 0\n}\n");
        _game.Write("assets/post.mesh", Post("Head"));
        var said = Ready("post").Text;
        Has("rig.loose: 8 points lie on others and are not welded: they part by ", said);
        Has(" in nod frame 30", said);
        Has("to try: edit post do=\"weld vertices:4,5,6,7,8,9,10,11 within=0.001 weights=mean\"", said);
        // What one sees of it tells the cause.
        Assert.Matches("broken\\.[a-z_]+: 8 points lie on others", said);
        Assert.False(_game.Call("edit", "post", "do=weld vertices:4,5,6,7,8,9,10,11 within=0.001 weights=mean", "picture=false").Failed);
        Assert.DoesNotContain("points lie on others", Ready("post").Text);
        // Two that go together are meant to be two.
        _game.Write("assets/post2.mesh", Post("Hips"));
        Assert.DoesNotContain("points lie on others", Ready("post2").Text);
    }

    [Fact]
    public void A_plane_that_is_not_one_tone_is_a_row_until_its_step()
    {
        _game.Write("assets/roof.mesh", LeakTests.Roof(2f));
        var said = Ready("roof").Text;
        Has("light.", said);
        Has("to try: edit roof do=\"sharp edges=1-4-7\"", said);
        Assert.False(_game.Call("edit", "roof", "do=sharp edges=1-4-7", "picture=false").Failed);
        Has("light (each plane in one tone)", Ready("roof").Text);
    }

    // A part of the tool that throws is told as the tool's own fault in its place, and all others are asked.
    [Fact]
    public void A_part_that_fails_takes_no_other_along_and_is_nobodys_to_accept()
    {
        Rules();
        var parts = NoZ.Art.Ready.Parts;
        var (at, asked) = (Array.FindIndex(parts, p => p.Id == "quads"), 0);
        var (was, log) = (parts[at], Path.Combine(_game.Root, "log.txt"));
        try
        {
            NoZ.Log.Path = log;
            parts[at] = was with { Rows = _ => { asked++; throw new KeyNotFoundException("the given key was not there"); } };
            var said = Ready("box");
            Assert.Equal((false, 1), (said.Failed, said.Code));
            Has("1. tool.quads: ", said.Text);
            Has("the tool itself failed here", said.Text);
            Has("the given key was not there (KeyNotFoundException", said.Text);
            Has("needs.socket: the game needs", said.Text);
            Has("PASSED: borders, broken (at rest", said.Text);
            Looked("box");
            Has("a fault of the tool itself", Ready("box", "accept=tool.quads", "by=Ada", Reason).Text);
            Has("a fault of the tool itself", Ready("box", "accept=1", "by=Ada", Reason).Text);
            Assert.False(Ready("box", "accept=needs.socket", "by=Ada", Reason).Failed);
            Has("box: NOT READY: 1 open", Ready("box").Text);
            Assert.Equal(1, Kept().Code);
            // It is not kept as an answer: nothing of the mesh has to change for it to be asked again.
            var before = asked;
            Ready("box");
            Assert.Equal(before + 1, asked);
            // Neither does it take another mesh along.
            Has("paint_box: NOT READY", Ready("box,paint_box").Text);
            parts[at] = was with { Files = _ => throw new InvalidOperationException("no files") };
            Has("1. tool.quads: ", Ready("box").Text);
        }
        finally { parts[at] = was; NoZ.Log.Path = null; }
        Has("KeyNotFoundException", File.ReadAllText(log));
        Has("box: READY", Ready("box").Text);
    }

    // The same measure as the test of a project's mesh files (MeshFileTests.ProjectMeshes).
    [Fact]
    public void What_the_test_of_the_mesh_files_refuses_is_nobodys_to_accept()
    {
        Rules();
        var file = Path.Combine(_game.Root, "assets/box.mesh");
        List<NoZ.Editor.Graphics3D.MeshFileFault> Refused() => NoZ.Editor.Graphics3D.MeshFileCheck.Of(file, name => NoZ.Editor.Graphics3D.MeshPalette.Load(Directory.GetFiles(_game.Root, name + ".palette", SearchOption.AllDirectories)[0]));
        Assert.Empty(Refused());
        _game.Write("assets/box.mesh", TestGame.Box().Replace("v 0.5 2 0.5", "v -0.9 3 -1"));
        Assert.NotEmpty(Refused());
        var text = Ready("box").Text;
        Has("broken.bent_face: a bent face, ", text);
        var step = Regex.Match(text, "edit box do=\"(split faces:[0-9,-]+)\"").Groups[1].Value;
        Assert.NotEmpty(step);
        var no = Ready("box", "accept=broken.bent_face", "by=Ada", Reason);
        Has("the test of the project's mesh files refuses it", no.Text);
        Has(step, no.Text);
        Has(step, _game.Call("check", "box").Text);
        // Accepted by an older tool: it holds no more.
        Ready("box", "keep=on");
        File.WriteAllText(Record, File.ReadAllText(Record).TrimEnd('\n') + "\naccept broken.bent_face size=\"9999 cm\" why=\"The lid is meant to be warped by the rain\" by=Ada on=2026-12-20 asked=1\n");
        Has("accepted before by Ada, but the test of the project's mesh files refuses it", Ready("box").Text);

        Assert.False(_game.Call("edit", "box", "do=split all").Failed);
        Assert.False(_game.Call("save", "box").Failed);
        Assert.Empty(Refused());
        Assert.DoesNotContain("bent_face", Ready("box").Text);
        Has("none of these is bent", _game.Call("edit", "box", "do=split all").Text);
    }

    // The tool asks by another rule, of more files, and nothing of the mesh is another: what somebody saw and accepted stays, and the file is left alone.
    [Fact]
    public void What_somebody_saw_outlives_a_step_of_the_tool()
    {
        Rules();
        Ready("box", "accept=needs.socket", "by=Ada", Reason);
        Looked("box");
        Has("box: READY: 1 accepted, 3 seen", Ready("box").Text);
        var (written, record) = (File.ReadAllText(Record), ReadyRecord.Load(Record));
        // As a tool before this one wrote it: one mark for all of a part's files and its rule.
        string Mark(string part, int rule) => ReadyMarks.Together(record.AskedOf(part), rule);
        var older = string.Join('\n', written.Split('\n').Select(line =>
        {
            var part = line.StartsWith("seen ", StringComparison.Ordinal) || line.StartsWith("part look ", StringComparison.Ordinal) ? "look" : line.StartsWith("accept ", StringComparison.Ordinal) || line.StartsWith("part needs ", StringComparison.Ordinal) ? "needs" : "";
            if (part.Length == 0) return line.StartsWith("row look.", StringComparison.Ordinal) ? Regex.Replace(line, " held=\"[^\"]*\"", "") : line;
            return line.StartsWith("part ", StringComparison.Ordinal) ? $"part {part} {Mark(part, 7)}" : Regex.Replace(line, " asked=[0-9]+ of=\"[^\"]*\"", $" mark=\"{Mark(part, 7)}\"");
        }));
        Assert.Equal(4, Regex.Matches(older, " mark=\"").Count);
        Assert.DoesNotContain(" of=", older);

        var parts = NoZ.Art.Ready.Parts;
        var at = Array.FindIndex(parts, p => p.Id == "look");
        var was = parts[at];
        try
        {
            foreach (var kept in new[] { older, written })
            {
                parts[at] = was with { Rule = 9, Files = w => [.. was.Files(w), "art.cfg#mass"] };
                File.WriteAllText(Record, kept);
                Assert.Equal(0, Kept().Code);
                Has("box: READY: 1 accepted, 3 seen", Ready("box", "again=true").Text);
                Assert.Equal(kept, File.ReadAllText(Record));
                // Another question: what an older tool wrote without its number counts, what was said to the one before doesn't.
                parts[at] = parts[at] with { Rule = 10, Rows = w => was.Rows(w).Select(r => { if (r.Id == "look.far") (r.Asked, r.Since) = (2, "2026-12-30"); return r; }) };
                var asked = Ready("box");
                if (kept == older) { Assert.Equal(0, asked.Code); continue; }
                Has("box: NOT READY: 1 to look at, 1 accepted, 2 seen", asked.Text);
                Has("(seen before by Ada, and asked otherwise since 2026-12-30)", asked.Text);
                Assert.Equal(1, Kept().Code);
                Assert.False(Ready("box", "seen=look.far", "by=Bea", "saw=A red front on a green box, known at once", "picture=seen.png").Failed);
                Assert.Equal(0, Kept().Code);
            }
        }
        finally { parts[at] = was; }

        // The dresses are what one look is about, the mesh what all are.
        File.WriteAllText(Record, older);
        Rules("\n[dress blue]\nred = green\n");
        Has("box: NOT READY: 1 to look at, 1 accepted, 3 seen", Ready("box").Text);
        _game.Write("assets/box.mesh", TestGame.Box(2.5f));
        Ready("box");
        Has("(seen before by Ada, and what it was said of has changed since)", Ready("box", "list=true").Text);
    }

    // Bones without a clip or a test pose, one bone for all, none, no vertex; and parts on bones, with a clip and without.
    [Fact]
    public void Every_part_of_the_list_can_ask_any_kind_of_mesh()
    {
        static string Bare(string mesh) => System.Text.RegularExpressions.Regex.Replace(mesh, "clips \\{[^}]*\\}\n", "");
        _game.Write("assets/bent.mesh", Bare(RigTests.Tubes(clips: "").Replace("Hips", "Base")));
        _game.Write("assets/plate.mesh", Bare(TestGame.Rigged()).Replace("w Head 1", "w Hips 1"));
        _game.Write("assets/turret.mesh", Bare(TestGame.Rigged()));
        _game.Write("assets/cart.mesh", TestGame.Cart());
        _game.Write("assets/bed.mesh", TestGame.Box());
        _game.Write("assets/wheel.mesh", TestGame.Box());
        _game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 40 0 0\n}\n");
        _game.Write("assets/mast.mesh", TestGame.Rigged());
        foreach (var name in new[] { "bent", "plate", "turret", "mast", "cart", "box" })
        {
            var said = Ready(name).Text;
            Assert.DoesNotContain("NOT LOOKED AT", said);
            Assert.DoesNotContain("no elements", said);
        }
        // Whoever has every corner on one bone is told how to say that its parts are stiff; then nothing is asked of how it bends.
        var turret = Ready("turret").Text;
        Has("skeleton.poses: no test poses for this skeleton", turret);
        Has("art.cfg [skeleton turret*] stiff = on", turret);
        Assert.DoesNotContain("stiff = on", Ready("bent").Text);
        _game.Write("art.cfg", "[skeleton turret, plate, mast]\nstiff = on\n");
        foreach (var name in new[] { "turret", "plate", "mast" })
        {
            var said = Ready(name).Text;
            Has("rig (stiff parts on bones", said);
            foreach (var row in new[] { "skeleton.", "rig.", "creases.", "look.bent", "NOT LOOKED AT" }) Assert.DoesNotContain(row, said.Replace("art.cfg [skeleton]", ""));
        }
        // `rig` and `poses` by themselves read the same line and say the same, and name what hangs on two bones though it is called stiff.
        foreach (var call in new[] { "rig", "poses" }) Has("stiff parts on bones, no skin bends (art.cfg [skeleton] stiff): each vertex hangs on one bone", _game.Call(call, "turret").Text);
        _game.Write("assets/turret.mesh", Bare(TestGame.Rigged()).Replace("-0.2 1 0.2 { w Head 1 }", "-0.2 1 0.2 { w Head 0.7; w Hips 0.3 }"));
        foreach (var call in new[] { "rig", "poses", "ready" }) Has("calls it stiff parts on bones, but 3 faces hang on two bones and bend: faces:", _game.Call(call, "turret").Text);
        var parted = System.Text.RegularExpressions.Regex.Match(_game.Call("rig", "turret").Text, "do=\"(weights vertices:[^\"]+ to=Head)\"");
        Assert.True(parted.Success);
        Assert.False(_game.Call("edit", "turret", "do=" + parted.Groups[1].Value, "picture=false").Failed);
        Has("each vertex hangs on one bone", _game.Call("rig", "turret").Text);
        Assert.DoesNotContain("bones.limits", _game.Call("ready", "mast:nod").Text);
        _game.Write("art.cfg", "[skeleton turret]\nstiff = perhaps\n");
        Has("on or off, not perhaps", _game.Call("ready", "turret").Text);
    }

    // Two metres of a box, and a cube of 2 cm beside it that is open on one side.
    [Fact]
    public void What_is_hardly_seen_is_left_out_and_said_to_be()
    {
        var box = TestGame.Box();
        var cube = string.Concat(new[] { 0.01f, -0.01f }.SelectMany(z => new[] { (0.7f, 1f), (0.72f, 1f), (0.72f, 1.02f), (0.7f, 1.02f) }.Select(p => FormattableString.Invariant($"    v {p.Item1} {p.Item2} {z}\n"))));
        var sides = string.Concat(TestGame.Sides.Skip(1).Select(s => $"    f {string.Join(' ', s.Select(v => v + 8))} gradient=green\n"));
        _game.Write("assets/speck.mesh", box.Replace("}\nfaces part=body {\n", cube + "}\nfaces part=body {\n" + sides));
        var said = Ready("speck").Text;
        Has("1 place hardly seen, left out: check speck all=true", said);
        Assert.DoesNotContain("broken.hole", said);
        Has("hardly seen", _game.Call("check", "speck", "all=true").Text);
        Assert.DoesNotContain("hardly seen", Ready("box").Text);
    }

    [Fact]
    public void Faces_that_lie_among_another_plane_are_a_row_until_they_are_named_by_it()
    {
        // A box of 6 x 6 faces a side; one of its front beside the top's edge has the top's name, and lies among the front.
        string Crate(string name, bool dealt)
        {
            const int n = 6;
            var (points, faces) = (new List<Vector3>(), new List<string>());
            var sides = new (string Name, Vector3 Way, Vector3 Across)[] { ("front", Vector3.UnitZ, Vector3.UnitX), ("back", -Vector3.UnitZ, Vector3.UnitX), ("left", Vector3.UnitX, Vector3.UnitZ), ("right", -Vector3.UnitX, Vector3.UnitZ), ("top", Vector3.UnitY, Vector3.UnitX), ("under", -Vector3.UnitY, Vector3.UnitX) };
            var at = new Dictionary<(int, int, int), int>();
            foreach (var (side, way, across) in sides)
            {
                var up = Vector3.Cross(way, across);
                int Point(int i, int j)
                {
                    var p = way * n + across * (2 * i - n) + up * (2 * j - n);
                    var key = ((int)p.X, (int)p.Y, (int)p.Z);
                    if (!at.TryGetValue(key, out var v)) { at[key] = v = points.Count; points.Add(p * 0.1f); }
                    return v;
                }
                for (var i = 0; i < n; i++)
                    for (var j = 0; j < n; j++)
                    {
                        int[] corners = [Point(i, j), Point(i + 1, j), Point(i + 1, j + 1), Point(i, j + 1)];
                        var high = corners.Average(v => points[v].Y) > 0.45f && corners.Average(v => points[v].X) is > 0f and < 0.15f;
                        faces.Add($"    f {string.Join(' ', corners)} gradient=red tone=0.5 plane={(dealt && side == "front" && high ? "top" : side)}\n");
                    }
            }
            _game.Write($"assets/{name}.mesh", $"version 1\nvertices {{\n{string.Concat(points.Select(p => FormattableString.Invariant($"    v {p.X:0.###} {p.Y:0.###} {p.Z:0.###}\n")))}}}\nfaces part=crate {{\n{string.Concat(faces)}}}\n");
            return Ready(name).Text;
        }
        var said = Crate("crate", true);
        Has("faces that lie among another plane and face its way: 1 of top among front near:", said);
        var step = System.Text.RegularExpressions.Regex.Match(said, "edit crate do=\"(plane faces:[^\"]+ to=front)\"");
        Assert.True(step.Success, said);
        Assert.False(_game.Call("edit", "crate", "do=" + step.Groups[1].Value, "picture=false").Failed);
        Assert.DoesNotContain("lie among another plane", Ready("crate").Text);
        Assert.DoesNotContain("lie among another plane", Crate("sound", false));
        Crate("dealt", true);
        Crate("dealt_too", true);
        Assert.DoesNotContain("lie among another plane", Ready("dealt", "since=dealt_too").Text);
        Has("lie among another plane", Ready("dealt", "since=sound").Text);
        // Held against another it is no word on the whole.
        var beside = Ready("dealt", "since=dealt_too").Text;
        Assert.StartsWith("dealt: nothing worse since dealt_too", beside);
        Has("whether it is finished: ready dealt\n", beside);
        Assert.StartsWith("dealt: WORSE since sound: ", Ready("dealt", "since=sound").Text);
        Assert.StartsWith("dealt: NOT READY", Ready("dealt").Text);
        // Flat sides of 36 quads are too few for a word on their rows; a flat sheet of 100 is not.
        Assert.DoesNotContain("quads.rows", said);
        var sheet = new StringBuilder("version 1\nvertices {\n");
        for (var i = 0; i < 121; i++) sheet.Append(FormattableString.Invariant($"    v {i % 11 * 0.1f} 0 {i / 11 * -0.1f}\n"));
        sheet.Append("}\nfaces part=sheet {\n");
        for (var i = 0; i < 100; i++) { var v = i / 10 * 11 + i % 10; sheet.Append($"    f {v} {v + 1} {v + 12} {v + 11} gradient=red\n"); }
        _game.Write("assets/sheet.mesh", sheet + "}\n");
        var rows = Ready("sheet").Text;
        Has("quads.rows: 99 of 100 faces could go in all, rows that neither the form nor any frame needs (most 0.0 mm at rest, 0 clips looked at): red, faces:0-99: 100 -> 1", rows);
        Has("edit sheet do=\"thin all keep=joints\"", rows);
        // The step does what the row says.
        Has("100 faces are 1,", _game.Call("edit", "sheet", "do=thin all keep=joints", "picture=false").Text);
    }

    [Fact]
    public void Of_triangles_only_those_are_told_that_the_older_one_has_not()
    {
        // A flat sheet of four squares, so many of them halved.
        void Halved(string name, int many)
        {
            var text = new StringBuilder("version 1\nvertices {\n");
            for (var i = 0; i < 10; i++) text.Append(FormattableString.Invariant($"    v {i % 5 * 0.1f} 0 {i / 5 * -0.1f}\n"));
            text.Append("}\nfaces part=sheet {\n");
            for (var i = 0; i < 4; i++) text.Append(i < many ? $"    f {i} {i + 1} {i + 6} gradient=red\n    f {i} {i + 6} {i + 5} gradient=red\n" : $"    f {i} {i + 1} {i + 6} {i + 5} gradient=red\n");
            _game.Write($"assets/{name}.mesh", text + "}\n");
        }
        Halved("halved", 3);
        Halved("less", 1);
        Has("quads: 6 of 6 triangles could be quads", Ready("halved").Text);
        var said = Ready("halved", "since=less").Text;
        Has("quads: 4 of 6 triangles that weren't there before could be quads", said);
        Has("do=\"quads faces:2-5\"", said);
        Assert.DoesNotContain("could be quads", Ready("less", "since=halved").Text);
    }

    [Fact]
    public void The_steps_of_one_kind_are_done_in_one_call()
    {
        _game.Write("assets/arch.mesh", LeakTests.Arch());
        var said = _game.Call("ready", "arch", "mend=light").Text;
        Has("1 step done as one draft (edit arch undo=1", said);
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(said, "of light, each by itself, before: 1 open.*\nafter: "), said);
        Has("light (each plane in one tone)", Ready("arch").Text);
        _game.Call("edit", "arch", "undo=1", "picture=false");
        Has("light.bent", Ready("arch").Text);

        // One row by its number, and no other that comes to that number after it.
        _game.Write("assets/arches.mesh", LeakTests.Arch(3));
        said = Ready("arches").Text;
        Has("light.bent:3", said);
        said = _game.Call("ready", "arches", "mend=light.bent:2").Text;
        Has("1 step done as one draft", said);
        said = Ready("arches").Text;
        Has("light.bent: ", said);
        Has("light.bent:3: ", said);
        Assert.DoesNotContain("light.bent:2", said);
        Assert.Contains("no row is light.bent:9 now", _game.Call("ready", "arches", "mend=light.bent:9").Text);

        // Two rows in a call; what is only to be looked at stays, and is mended by its own name alone.
        Has("no open row is of rig; steps are named by light", _game.Call("ready", "arches", "mend=rig").Text);
        // A step that was taken back is not offered again, so it isn't named here either.
        said = _game.Call("ready", "arch", "mend=rig").Text;
        Has("no open row is of rig", said);
        Assert.DoesNotContain("light", said);
        _game.Write("assets/nose.mesh", LeakTests.Roof(2f, middle: true));
        Has("light.middle: ", Ready("nose").Text);
        Assert.True(_game.Call("ready", "nose", "mend=light").Failed);
        Assert.True(_game.Call("ready", "arch", "mend=light", "keep=on").Failed);
    }

    // A call that has no time does one lot and names the call that goes on; what comes of all of them is what one call with time makes.
    [Fact]
    public void A_mend_that_is_out_of_time_goes_on_by_the_call_it_names()
    {
        _game.Write("assets/long.mesh", LeakTests.Arch(3));
        _game.Write("assets/short.mesh", LeakTests.Arch(3));
        Has("steps done as one draft", _game.Call("ready", "long", "mend=light", "within=600").Text);
        var (said, calls) = (_game.Call("ready", "short", "mend=light", "within=0").Text, 1);
        Has("done as one draft", said);
        for (; System.Text.RegularExpressions.Regex.Match(said, "Go on: ready \\S*short mend=(\\S+)") is { Success: true } on; calls++)
        {
            Assert.True(calls < 9, said);
            said = _game.Call("ready", "short", "mend=" + on.Groups[1].Value, "within=0").Text;
        }
        string[] Light(string mesh) => [.. Ready(mesh).Text.Split('\n').Where(l => l.Contains("light", StringComparison.Ordinal) && !l.StartsWith("took: ", StringComparison.Ordinal)).Select(l => l.Replace(mesh, "it"))];
        Assert.Equal(Light("long"), Light("short"));
        // Nothing is left: said by the part that was asked.
        Has("no open row is of light", _game.Call("ready", "long", "mend=light").Text);
    }

    // The first call for a mesh, of a kind it has no row of: the part that is called so says it, and a name of no part is sought in one after the other.
    [Fact]
    public void A_mend_of_a_kind_that_is_not_there_answers_in_time()
    {
        _game.Write("assets/fresh.mesh", LeakTests.Arch());
        Has("no open row is of rig. The other parts weren't asked: ready fresh", _game.Call("ready", "fresh", "mend=rig").Text);
        var (said, calls) = (_game.Call("ready", "fresh", "mend=nosuch", "within=0").Text, 1);
        Has("asked yet, for a call answers after 0 s. Go on: ready fresh mend=nosuch", said);
        for (; said.Contains("Go on: ", StringComparison.Ordinal); calls++)
        {
            Assert.True(calls < 40, said);
            said = _game.Call("ready", "fresh", "mend=nosuch", "within=0").Text;
        }
        Has("no open row is of nosuch: every part was asked", said);
        // One that is in a part of another name is found on the way.
        _game.Write("assets/other.mesh", LeakTests.Arch());
        Has("1 step done as one draft", _game.Call("ready", "other", "mend=light.bent").Text);
    }

    [Fact]
    public void An_elbow_drawn_into_the_shade_lies_where_the_skin_folds()
    {
        // The dark inside of an arm, wider from a height on: a step across the limb. The elbows are at 1.2.
        void Arms(string name, float step)
        {
            var mesh = MeshFile.Parse(RigTests.Tubes(clips: ""), name + ".mesh");
            foreach (var face in mesh.Faces)
                if (Choice.Middle(mesh, face) is var at && MathF.Abs(at.X) > 0.14f && at.Y > 0.8f) face.Tone = MathF.Abs(at.X) - 0.2f < (at.Y > step ? 0f : 0.04f) ? 0.3f : 0.6f;
            _game.Write($"assets/{name}.mesh", mesh.Write());
        }
        Arms("high", 1.27f);
        var said = Ready("high").Text;
        Assert.Matches("creases.LeftForeArm: the crease drawn at LeftForeArm lies [6-8](\\.[0-9])? cm above where the skin folds, [0-9]+ % of the limb's width; .*; the other side alike", said);
        Assert.DoesNotContain("creases.Right", said);
        // Against one that has it too it is no news.
        Arms("before", 1.27f);
        Assert.DoesNotContain("creases.LeftForeArm", Ready("high", "since=before").Text);
        Arms("lower", 1.2f);
        Has("creases.LeftForeArm: ", Ready("high", "since=lower").Text);
        // So far off no move takes it to the fold: the rows between turn over. Nearer by one there is a step, and it mends it.
        Has("No step for it", said);
        Assert.DoesNotContain("edit high do=\"move", said);
        Arms("nearer", 1.245f);
        said = Ready("nearer").Text;
        var step = System.Text.RegularExpressions.Regex.Match(said, "edit nearer do=\"(move vertices:[^\"]+ both=on)\"");
        Assert.True(step.Success, said);
        Assert.False(_game.Call("edit", "nearer", "do=" + step.Groups[1].Value, "picture=false").Failed);
        Assert.DoesNotContain("the crease drawn", Ready("nearer").Text);
        Arms("right", 1.2f);
        Assert.DoesNotContain("creases.", Ready("right").Text);
    }

    [Fact]
    public void Where_bones_may_share_a_corner_is_the_games_rule()
    {
        _game.Write("assets/arm.mesh", RigTests.Tubes(clips: ""));
        _game.Write("art.cfg", "[needs arm]\nmix = LeftForeArm.. | LeftArm within 0.05 of LeftForeArm\n");
        var said = _game.Call("check", "arm").Text;
        Assert.Matches("mix LeftForeArm\\.\\. \\| LeftArm within 0.05 of LeftForeArm: [0-9]+ vertices hang on both and lie up to 0\\.[01][0-9]* from it\\. Each to what it hangs on most: `weights vertices:[0-9,]+ without=", said);
        Has("needs.mix: ", Ready("arm").Text);
        Has("look.far, look.near by one picture: look arm shots=\"front 3m; front 12m; front 35m; back 12m; front; right; back; left; below\"; then ready arm seen=look.far,look.near", Ready("arm", "list=true").Text);
        Assert.False(_game.Call("edit", "arm", "do=" + System.Text.RegularExpressions.Regex.Match(said, "hangs on most: `([^`]+)`").Groups[1].Value, "picture=false").Failed);
        Assert.DoesNotContain("mix ", _game.Call("check", "arm").Text);
        _game.Write("art.cfg", "[needs arm]\nmix = LeftForeArm.. | LeftArm within 0.2 of LeftForeArm\n");
        Assert.DoesNotContain("mix ", _game.Call("check", "arm").Text);
        _game.Write("art.cfg", "[needs arm]\nmix = LeftForeArm near LeftArm\n");
        Has("is no rule, as ", _game.Call("check", "arm").Text);
    }

    // At the edit that breaks it, not at the end of the work; and not again at an edit that has nothing to do with it.
    [Fact]
    public void An_edit_that_breaks_a_rule_of_the_game_says_so()
    {
        _game.Write("assets/ruled.mesh", RigTests.Tubes(clips: ""));
        _game.Write("art.cfg", "[needs ruled]\nmix = LeftForeArm.. | LeftArm within 0.12 of LeftForeArm\n");
        Assert.DoesNotContain("a rule of the game", _game.Call("edit", "ruled", "do=weights x>0.1 y>1.35 to=LeftArm", "picture=false").Text);
        var said = _game.Call("edit", "ruled", "do=weights x>0.1 y>1.35 to=LeftForeArm share=0.3", "picture=false").Text;
        Has("! a rule of the game (art.cfg [needs]) that it kept before this edit, or broke at fewer places: mix LeftForeArm.. | LeftArm within 0.12 of LeftForeArm: ", said);
        Assert.DoesNotContain("a rule of the game", _game.Call("edit", "ruled", "do=colour x>0.1 tone=+0.1", "picture=false").Text);
    }

    [Fact]
    public void A_bone_holds_nothing_farther_than_the_game_lets_it_however_little()
    {
        _game.Write("assets/arm.mesh", RigTests.Tubes(clips: ""));
        var at = NoZ.Editor.Graphics3D.MeshFile.Load(Path.Combine(_game.Root, "assets/arm.mesh"));
        var fore = at.Bones.Find(b => b.Name.EndsWith("LeftForeArm", StringComparison.Ordinal))!;
        // The corner farthest from that joint, that hangs on none of it.
        var far = Enumerable.Range(0, at.Vertices.Count).Where(v => at.WeightsOf(v)!.All(w => w.Bone != fore.Name)).MaxBy(v => System.Numerics.Vector3.Distance(at.Vertices[v], fore.Head));
        var reach = System.Numerics.Vector3.Distance(at.Vertices[far], fore.Head) - 0.01f;
        _game.Write("art.cfg", FormattableString.Invariant($"[needs arm]\nreach = LeftForeArm {reach:0.###}\nmix = LeftForeArm.. | * within {reach:0.###} of LeftForeArm\n"));
        Assert.DoesNotContain("reach ", _game.Call("check", "arm").Text);
        Assert.False(_game.Call("edit", "arm", $"do=weights vertices:{far} to=LeftForeArm share=0.004", "picture=false").Failed);
        var said = _game.Call("check", "arm").Text;
        Has("reach LeftForeArm ", said);
        Has("it holds 0.4 to 0.4 % of 1 vertices", said);
        Has("mix LeftForeArm.. | * within", said);
        Has("needs.reach: ", Ready("arm").Text);
        Assert.False(_game.Call("edit", "arm", "do=" + System.Text.RegularExpressions.Regex.Match(said, "To the others there: `([^`]+)`").Groups[1].Value, "picture=false").Failed);
        Assert.DoesNotContain("reach ", _game.Call("check", "arm").Text);
        _game.Write("art.cfg", "[needs arm]\nreach = LeftForeArm\n");
        Has("reach: `LeftForeArm` is no rule, as ", _game.Call("check", "arm").Text);
    }

    [Fact]
    public void Save_and_check_end_with_how_it_stands_and_the_calls_lead_there()
    {
        Has("ready: never run: ready box", _game.Call("check", "box").Text);
        Ready("box");
        Has("ready: nothing open, 3 to look at: ready box list=true", _game.Call("check", "box").Text.Replace("0 open", "nothing open"));
        Has("then `ready box`", _game.Call("edit", "box", "do=colour all gradient=red", "picture=false").Text);
        Has("not run since (changed since: box.mesh): ready box", _game.Call("save", "box").Text);
        Has("`ready crate`", _game.Call("new", "crate").Text);
    }

    [Fact]
    public void Triangles_are_open_until_the_step_leaves_them()
    {
        // A sheet of triangles on the lid.
        var text = new System.Text.StringBuilder("version 1\npalette paint\nvertices {\n");
        for (var z = 0; z <= 4; z++) for (var x = 0; x <= 4; x++) text.Append(FormattableString.Invariant($"    v {x * 0.25f} 0 {-z * 0.25f}\n"));
        text.Append("}\nfaces part=sheet {\n");
        for (var z = 0; z < 4; z++)
            for (var x = 0; x < 4; x++)
            {
                var a = z * 5 + x;
                text.Append($"    f {a} {a + 1} {a + 6} gradient=green\n    f {a} {a + 6} {a + 5} gradient=green\n");
            }
        _game.Write("assets/sheet.mesh", text.Append("}\n").ToString());
        var said = Ready("sheet").Text;
        Has("quads: 32 of 32 triangles could be quads and look the same: 32 in green, faces:0-31", said);
        Has("to try: edit sheet do=\"quads all\"", said);
        Assert.False(_game.Call("edit", "sheet", "do=quads all", "picture=false").Failed);
        // The draft is what is asked.
        Assert.DoesNotContain("quads:", Ready("sheet").Text);
        _game.Call("save", "sheet");
        Has("as kept", Ready("sheet").Text);
        Assert.DoesNotContain("changed since", Ready("kept=true", "sheet").Text);
    }
}
