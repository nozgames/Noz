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
        Assert.False(_game.Call("edit", "two", "do=add 0.2,0.5,-3 0.4,0.5,-3 0.4,0.7,-3 0.2,0.7,-3 part=far gradient=red", "picture=false").Failed);
        var told = _game.Call("look", "two", "shots=front close=part:far; back close=part:far", "size=100").Text;
        Assert.Contains("HIDDEN", told);
        Assert.Contains("\"front part:far\"", told);
        Assert.DoesNotContain("\"back part:far\"", told);
        Assert.DoesNotContain("HIDDEN", _game.Call("look", "two", "shots=front close=part:far", "alone=true", "size=100").Text);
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
