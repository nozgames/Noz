//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What an agent needs that has these calls and nothing else: no shell, no files, no second look at what one call can tell.
//

using System.Text;
using System.Text.Json.Nodes;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class AgentTests : IDisposable
{
    private readonly TestGame _game = new();
    public void Dispose() => _game.Dispose();

    private void Figure(string name = "figure")
    {
        _game.Write($"assets/{name}.mesh", TestGame.Rigged());
        if (!File.Exists(Path.Combine(_game.Root, "assets/nod.anim"))) _game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 20 0 0\n}\n");
    }

    [Fact]
    public void A_session_is_told_how_to_work_in_few_words()
    {
        Assert.InRange(Mcp.Instructions.Length, 500, 2000);
        foreach (var call in new[] { "guide", "brief", "look", "edit", "check", "rig", "ready", "save", "import", "list", "config" }) Assert.Contains($"`{call}", Mcp.Instructions);
        foreach (var page in Guide.Pages) Assert.Contains($"`guide what={page.Name}`", Mcp.Instructions);
    }

    [Fact]
    public void It_lists_the_meshes_and_what_is_not_finished()
    {
        _game.Write("assets/animals/okapi_calm.mesh", TestGame.Box(1f));
        var all = _game.Call("list").Text;
        Assert.Contains("assets (1): box", all);
        Assert.Contains("assets/animals (1): okapi_calm", all);
        Assert.Contains("not committed: assets/animals/", all);
        Assert.DoesNotContain("drafts", all);
        _game.Call("edit", "box", "do=move all by=0,0.1,0", "picture=false");
        var one = _game.Call("list", "box").Text;
        Assert.Contains("2.00 m high", one);
        Assert.Contains("drafts, not saved: assets/box.mesh", one);
        Assert.True(_game.Call("list", "nothing_*").Failed);
    }

    [Fact]
    public void The_games_own_settings_are_read_and_written_by_a_call()
    {
        var file = _game.Write("art.cfg", "# what we go by\n[look]\nfov = 60   # its camera's\n\n[needs okapi*]\nparts = body\n");
        Assert.Equal("[look]\n[needs okapi*]", _game.Call("config").Text);
        Assert.Contains("parts = body", _game.Call("config", "needs okapi*").Text);
        var set = Calls.Run(_game.Studio, "config", new JsonObject { ["section"] = "look", ["set"] = new JsonArray("fov = 50", "spot = 1,2,3") }, _game.Root);
        Assert.False(set.Failed, set.Text);
        Calls.Run(_game.Studio, "config", new JsonObject { ["section"] = "sheet", ["set"] = new JsonArray("pixels = 402") }, _game.Root);
        Calls.Run(_game.Studio, "config", new JsonObject { ["section"] = "needs okapi*", ["remove"] = new JsonArray("parts"), ["set"] = new JsonArray("bones = Swing_*") }, _game.Root);
        Assert.Equal("# what we go by\n[look]\nfov = 50\nspot = 1,2,3\n\n[needs okapi*]\nbones = Swing_*\n\n[sheet]\npixels = 402\n", File.ReadAllText(file));
        Assert.Equal(50f, _game.Studio.Game.Art.GetFloat("look", "fov", 0f));
        Assert.True(_game.Call("config", "nothing").Failed);
        Assert.True(Calls.Run(_game.Studio, "config", new JsonObject { ["section"] = "look", ["set"] = new JsonArray("[other]") }, _game.Root).Failed);
    }

    [PictureFact]
    public void One_call_changes_looks_and_checks()
    {
        var answer = Calls.Run(_game.Studio, "edit", new JsonObject
        {
            ["mesh"] = "box", ["do"] = new JsonArray("move all by=0,0.1,0"), ["picture"] = false,
            ["then"] = new JsonArray("look mesh=box shots=\"front; back34 close=near:0,1,0.5,0.3\"", "check mesh=box since=file"),
        }, _game.Root);
        Assert.False(answer.Failed, answer.Text);
        Assert.Single(answer.Pictures);
        Assert.True(answer.Text.IndexOf("---- look ----", StringComparison.Ordinal) is > 0 and var look && answer.Text.IndexOf("---- check ----", StringComparison.Ordinal) > look, answer.Text);
        // A misspelt one is refused before anything is done.
        var wrong = Calls.Run(_game.Studio, "edit", new JsonObject { ["mesh"] = "box", ["do"] = new JsonArray("move all by=0,1,0"), ["then"] = new JsonArray("chek mesh=box") }, _game.Root);
        Assert.Contains("no call `chek`", wrong.Text);
        Assert.Equal(1, _game.Studio.Drafts.Of(_game.Studio.Game.Mesh("box")).Last);
    }

    [PictureFact]
    public void What_is_not_there_is_named_and_the_rest_drawn()
    {
        Figure();
        var answer = _game.Call("look", "figure", "shots=front; run:6 left; nod:3 left; run:9 back");
        Assert.False(answer.Failed, answer.Text);
        Assert.Single(answer.Pictures);
        Assert.Contains("NOT DRAWN, 2 of 4: \"run 6 left\": `figure` has no clip `run`; it has nod", answer.Text);
        Assert.True(_game.Call("look", "figure", "shots=run:6 left").Failed);
        // A place in the air is a place.
        Assert.Single(_game.Call("look", "figure", "close=near:0,3,0,0.2").Pictures);
        Assert.Single(_game.Call("look", "figure", "shots=front; front close=near:0,3,0,0.2").Pictures);
        Assert.True(_game.Call("look", "figure", "close=plane:none").Failed);
    }

    [PictureFact]
    public void Vertices_in_no_face_are_shown_with_their_numbers()
    {
        _game.Write("assets/loose.mesh", TestGame.Box().Replace("}\nfaces", "    v 3 1 0\n    v 3 1.02 0\n}\nfaces", StringComparison.Ordinal));
        var answer = _game.Call("look", "loose", "close=near:3,1,0,0.1", "numbers=vertices");
        Assert.False(answer.Failed, answer.Text);
        Assert.Contains("in no face, blue: 8 3,1,0  9 3,1.02,0", answer.Text);
        Assert.Contains("no face and no vertex lies there", _game.Call("look", "loose", "close=near:3,5,0,0.1", "numbers=vertices").Text);
    }

    [PictureFact]
    public void Two_versions_are_bent_beside_each_other()
    {
        Figure();
        Figure("other");
        var answer = _game.Call("look", "figure", "other", "bend=Head:30");
        Assert.False(answer.Failed, answer.Text);
        Assert.Single(answer.Pictures);
    }

    [PictureFact]
    public void A_picture_that_is_there_is_shown_again()
    {
        var path = _game.Call("look", "box").Pictures[0];
        var number = Path.GetFileName(path)[..4];
        Assert.Contains($"{number}_box", _game.Call("look", number).Text);
        using var part = _game.Picture("look", number, "close=10,10,200,100");
        Assert.Equal((800, 400), (part.Width, part.Height));
        Assert.Contains("no picture", _game.Call("look", "none.png").Text);
    }

    [Fact]
    public void An_agent_at_a_shell_is_told_of_the_server_and_nobody_else()
    {
        var now = DateTime.Now;
        static string Coded(string line) => Convert.ToBase64String(Encoding.Unicode.GetBytes(line));
        string Of(params (string Name, string Line)[] above) => Shell.Of([.. above.Select(a => new Shell.Above(a.Name, a.Line, now.AddSeconds(-3)))], now, TimeSpan.FromSeconds(1));
        var tool = ("cmd", @"cmd /c ""src\noz\tools\art\art.cmd look zebra""");
        Assert.Contains("2.0 s longer", Of(tool, ("bash", "bash -c \"cd game && src/noz/tools/art/art.cmd look zebra\"")));
        Assert.Contains("MCP server `art`", Of(("art", "art.exe look zebra"), tool, ("pwsh", "pwsh -NoProfile -EncodedCommand " + Coded("& src\\noz\\tools\\art\\art.cmd look zebra"))));
        Assert.Equal("", Of(tool, ("bash", "bash tools/round.sh")));
        Assert.Equal("", Of(tool, ("python", "python tools/round.py art.cmd")));
        Assert.Equal("", Of(("dotnet", "dotnet test")));
        Assert.True(Shell.IsAgents("CLAUDECODE"));
        Assert.False(Shell.IsAgents("PATH"));
    }

    [Fact]
    public void One_that_is_in_no_commit_is_begun_once_more()
    {
        Assert.False(_game.Call("new", "crate", "from=box", "picture=false").Failed);
        _game.Call("edit", "crate", "do=move all by=0,1,0", "picture=false");
        Assert.Contains("replace=on", _game.Call("new", "crate", "from=box", "picture=false").Text);
        var again = _game.Call("new", "crate", "from=box", "replace=on", "picture=false");
        Assert.False(again.Failed, again.Text);
        Assert.DoesNotContain("drafts, not saved: assets/crate.mesh", _game.Call("list").Text);
        Assert.Contains("committed", _game.Call("new", "box", "replace=on", "picture=false").Text);
    }

    // What stands before the place is said, for the picture shows only that; from a side where nothing does it isn't.
    [PictureFact]
    public void A_place_behind_something_else_is_told()
    {
        _game.Write("assets/two.mesh", TestGame.Box());
        Assert.False(_game.Call("edit", "two", "do=add -0.4,0.3,-0.6 0.4,0.3,-0.6 0.4,1.1,-0.6 -0.4,1.1,-0.6 part=far gradient=red", "picture=false").Failed);
        var told = _game.Call("look", "two", "shots=front close=part:far; back close=part:far", "size=100").Text;
        Assert.Contains("HIDDEN", told);
        Assert.Contains("\"front part:far\"", told);
        Assert.DoesNotContain("\"back part:far\"", told);
        Assert.DoesNotContain("HIDDEN", _game.Call("look", "two", "shots=front close=part:far", "alone=true", "size=100").Text);
    }

    // Two hands on one handle: the other one hides it though it lies within the place's own reach, and the nearer to the eye the more.
    [PictureFact]
    public void Another_limb_close_before_the_place_is_told()
    {
        var text = new System.Text.StringBuilder("version 1\npalette paint\nbones {\n    bone Hips { head 0 0 0; length 1 }\n    bone LeftHand parent=Hips { head 0.1 1 0; length 0.1 }\n    bone RightHand parent=Hips { head -0.1 1 0; length 0.1 }\n}\nvertices {\n");
        // The other is a plate across it, a centimetre before it.
        foreach (var (bone, half, high, z0, z1) in new[] { ("LeftHand", 0.03f, 0.03f, -0.1f, 0.04f), ("RightHand", 0.1f, 0.1f, 0.05f, 0.06f), ("Hips", 0.3f, 0.02f, -0.02f, 0.02f) })
            foreach (var z in new[] { z1, z0 })
                foreach (var (x, y) in new[] { (-half, -high), (half, -high), (half, high), (-half, high) })
                    text.Append(FormattableString.Invariant($"    v {x} {y + (bone == "Hips" ? 0.5f : 1f)} {z} {{ w {bone} 1 }}\n"));
        text.Append("}\nfaces {\n");
        int[][] sides = [[0, 1, 2, 3], [7, 6, 5, 4], [4, 5, 1, 0], [3, 2, 6, 7], [1, 5, 6, 2], [4, 0, 3, 7]];
        for (var box = 0; box < 3; box++) foreach (var side in sides) text.Append($"    f {string.Join(' ', side.Select(v => v + box * 8))} gradient=green\n");
        _game.Write("assets/grip.mesh", text.Append("}\n").ToString());
        var told = _game.Call("look", "grip", "shots=front close=bone:LeftHand; back close=bone:LeftHand; front close=bone:RightHand", "size=100").Text;
        Assert.Contains("\"front bone:LeftHand\"", told[told.IndexOf("HIDDEN", StringComparison.Ordinal)..]);
        Assert.DoesNotContain("\"back bone:LeftHand\"", told);
        Assert.DoesNotContain("\"front bone:RightHand\"", told);
    }

    [PictureFact]
    public void The_colours_there_are_come_in_a_picture_and_by_a_part_of_their_name()
    {
        var all = _game.Call("list", "colours");
        Assert.False(all.Failed, all.Text);
        Assert.Single(all.Pictures);
        var name = _game.Studio.Game.Palette(_game.Studio.Game.PaletteNames()[0])!.Slots.Keys.First();
        Assert.Contains($"{name} #", _game.Call("list", $"colours:{name[..3]}*").Text);
    }

    [PictureFact]
    public void Ready_tells_only_the_rows_asked_for_and_counts_the_others()
    {
        var all = _game.Call("ready", "box").Text;
        var some = _game.Call("ready", "box", "list=true", "rows=look").Text;
        Assert.Contains("look.", some);
        Assert.Contains("other rows", some);
        Assert.True(some.Length < all.Length);
        Assert.Contains("nothing open and nothing to look at of nosuch", _game.Call("ready", "box", "list=true", "rows=nosuch").Text);
    }

    // As an MCP client sends what an answer prints: every field one string, a list's in an array of one.
    private Answer Sent(string printed)
    {
        var words = System.Text.RegularExpressions.Regex.Matches(printed, @"(?:[^\s""]|""[^""]*"")+").Select(m => m.Value).ToArray();
        var (call, values) = (Calls.Find(words[0]), new JsonObject());
        foreach (var word in words.Skip(1))
        {
            var (name, value) = (word[..word.IndexOf('=')], word[(word.IndexOf('=') + 1)..].Replace("\"", ""));
            values[name] = call.Params.FirstOrDefault(p => p.Name == name)?.Kind == ParamKind.List ? new JsonArray((JsonNode)value) : value;
        }
        return Calls.Run(_game.Studio, words[0], values, _game.Root);
    }

    [Fact]
    public void A_call_an_answer_prints_runs_as_it_stands()
    {
        Figure();
        _game.Write("assets/open.mesh", TestGame.Box().Replace("    f 0 1 2 3", "    # f 0 1 2 3"));
        _game.Write("assets/turned.mesh", TestGame.Box(turned: 2));
        string[] asked =
        [
            "list", "list what=box", "look mesh=box", "look mesh=figure", "look mesh=figure numbers=vertices close=Head", "look mesh=figure planes=true islands=true", "check mesh=open", "check mesh=turned", "check mesh=box,figure", "check mesh=figure:nod",
            "rig mesh=figure", "ready mesh=open", "ready mesh=turned", "ready mesh=figure", "ready mesh=figure:nod", "poses mesh=figure", "compare mesh=box", "edit mesh=turned do=\"move all by=0,0.1,0\" picture=false",
        ];
        var names = string.Join('|', Calls.All.Select(c => c.Name));
        var printed = new HashSet<string>();
        foreach (var one in asked)
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Fields.In(Sent(one).Text), $@"(?:`|(?<=: )|(?<=\())((?:{names})(?: [a-z]+=(?:[^\s""`();]|""[^""]*"")+)+)"))
                printed.Add(m.Groups[1].Value.TrimEnd(',', '.', ':'));
        // What stands for something the reader has to put in, and what goes out of this game or to its files.
        var whole = printed.Where(p => !p.Contains('<') && !p.Contains("..") && !p.Contains("accept=") && !p.Contains("seen=") && !p.StartsWith("save") && !p.StartsWith("import")).ToArray();
        Assert.True(whole.Length >= 8, string.Join('\n', printed));
        // An edit's step may find its fault mended by the one before: it was understood all the same. Any other call has to run.
        var wrong = whole.Select(p => (Call: p, Answer: Sent(p))).Where(p => p.Answer.Failed && p.Answer.Code != 1 && !p.Call.StartsWith("edit") || p.Answer.Text.Contains(" is no ") || p.Answer.Text.Contains(" has no `") || p.Answer.Text.Contains("nothing called") || p.Answer.Text.Contains("no mesh `")).Select(p => $"{p.Call}\n   {p.Answer.Text}").ToArray();
        Assert.True(wrong.Length == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void A_list_in_one_string_of_an_array_is_a_list()
    {
        Args Of(string name, params string[] entries) => new(new JsonObject { [name] = new JsonArray([.. entries.Select(e => (JsonNode)e)]) }, _game.Root);
        Assert.Equal(["face:a", "b", "c"], Of("each", "face:a,b,c").List("each"));
        Assert.Equal(["0,50", "front", "-30,-10"], Of("view", "0,50,front", "-30,-10").List("view"));
        Assert.Equal(["throw:14,18", "nod:3"], Of("clip", "throw:14,18,nod:3").List("clip"));
        Assert.Equal(["10", "12"], Of("frame", "10,12").List("frame"));
        Assert.Equal(["move a by=0,1,0"], Of("do", "move a by=0,1,0").Lines("do"));
    }

    [Fact]
    public void A_view_may_have_a_pitch_of_its_own_or_be_a_yaw_alone()
    {
        Assert.Equal((0f, -40f), (View.Parse("front,-40").Yaw, View.Parse("front,-40").Pitch));
        Assert.Equal((90f, 60f), (View.Parse("left,60").Yaw, View.Parse("left,60").Pitch));
        Assert.Equal((135f, 5f), (View.Parse("135").Yaw, View.Parse("135").Pitch));
        Assert.Contains("front/-40", Assert.Throws<ArtException>(() => View.Parse("ahead")).Message);
        Assert.False(_game.Call("look", "box", "shots=front/-40; -90; 0/50").Failed);
    }

    // `run` where there is a fast_run: taken, and said. Two as near: the names. What writes has to know the name.
    [Fact]
    public void A_clip_by_a_near_name_is_taken_when_there_is_one_alone()
    {
        Figure();
        var mesh = Path.Combine(_game.Root, "assets/figure.mesh");
        void Clips(params string[] names) => _game.Write("assets/figure.mesh", TestGame.Rigged().Replace("    clip nod \"nod.anim\"\n", string.Concat(names.Select(n => $"    clip {n} \"bow.anim\"\n"))));
        File.Move(Path.Combine(_game.Root, "assets/nod.anim"), Path.Combine(_game.Root, "assets/bow.anim"));         // a file nod.anim would be meant by `nod`
        Clips("fast_nod", "nod_back", "idle");
        foreach (var call in new[] { new[] { "look", "figure", "shots=nod:4 left; front" }, ["look", "figure", "clip=nod"], ["check", "figure", "clip=nod"], ["check", "figure:nod"], ["rig", "figure", "clip=nod"] })
            Assert.Contains("has no clip `nod`: `fast_nod` was taken", _game.Call(call[0], call[1..]).Text);
        Assert.Contains("`idle` was taken", _game.Call("look", "figure", "clip=idlle").Text);
        Assert.True(_game.Call("clip", "figure:nod", "do=shift 1", "picture=false").Failed);
        Clips("fast_nod", "slow_nod");
        var two = _game.Call("look", "figure", "clip=nod");
        Assert.True(two.Failed);
        Assert.Contains("fast_nod, slow_nod", two.Text);
        Assert.Contains("fast_nod", File.ReadAllText(mesh));
    }
}

public sealed class FieldsTests
{
    [Fact]
    public void A_call_is_written_with_its_fields()
    {
        foreach (var (typed, said) in new[]
        {
            ("`look zebra lion clip=run`", "`look mesh=zebra,lion clip=run`"),
            ("`clips catch high on=zebra`", "`clips words=\"catch high\" on=zebra`"),
            ("`guide tube`, then `brief`", "`guide what=tube`, then `brief`"),
            ("`edit zebra do=\"weld all; flip lid\"`", "`edit mesh=zebra do=\"weld all; flip lid\"`"),
            ("`look sheet=a.png tall=1.8`", "`look sheet=a.png tall=1.8`"),
            ("`cut bone:Head at=1`", "`cut bone:Head at=1`"),
            ("   to try: edit box do=\"weld all\"\n   picture: look box shots=\"run:6 left\"", "   to try: edit mesh=box do=\"weld all\"\n   picture: look mesh=box shots=\"run:6 left\""),
            ("ready: never run: ready box", "ready: never run: ready mesh=box"),
            ("(look box leaks=true shows them)", "(look mesh=box leaks=true shows them)"),
            ("look at it again; the check says so: look there first", "look at it again; the check says so: look there first"),
        }) Assert.Equal(said, Fields.In(typed));
    }

    // Whatever the guide and the tools' own words name can be given as it stands.
    [Fact]
    public void Nothing_an_agent_reads_has_a_call_without_its_fields()
    {
        var texts = Guide.Pages.Concat(Guide.Parts).Select(p => Guide.Of(p.Name)).Append(Guide.Of("")).Append(Mcp.Instructions).Concat(Calls.All.SelectMany(c => c.Params.Select(p => p.About).Append(c.About)));
        var wrong = new List<string>();
        foreach (var text in texts.Select(Fields.In))
            foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(text, $@"`((?:{string.Join('|', Calls.All.Select(c => c.Name))}) [^`]+)`"))
                if (!System.Text.RegularExpressions.Regex.IsMatch(call.Groups[1].Value, @"^\w+ [a-z]+=")) wrong.Add(call.Value);
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        foreach (var page in Guide.Pages) Assert.InRange(Fields.In(Guide.Of(page.Name)).Length, 1000, 6600);
    }
}
