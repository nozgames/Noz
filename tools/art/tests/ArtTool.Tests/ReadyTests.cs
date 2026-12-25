//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  ready: what is open, what goes by a reason and what doesn't, what comes back, and the check of a game's tests by the kept
//  files alone.
//

using NoZ.Art;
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

    public ReadyTests() => _game.Write("assets/paint_box.mesh", TestGame.Box(3f));

    [Fact]
    public void An_open_row_goes_by_a_reason_of_its_own_and_the_next_run_asks_nothing_anew()
    {
        Rules();
        var first = Ready("box");
        Assert.Equal(1, first.Code);
        Has("box: NOT READY: 1 open", first.Text);
        Has("1. needs.socket: the game needs of it what it has not: socket hinge", first.Text);
        Assert.True(File.Exists(Record));
        Has($"{NoZ.Art.Ready.Parts.Count(p => p.Kind == NoZ.Art.Ready.Mesh)} of them as kept", Ready("box").Text);

        Has("by= is missing", Ready("box", "accept=1", Reason).Text);
        Has("in a sentence", Ready("box", "accept=1", "by=Ada", "why=it is fine").Text);
        Has("no reason", Ready("box", "accept=1", "by=Ada", "why=the other approved ones have this fault too").Text);
        Has("one row at a time", Ready("box", "accept=all", "by=Ada", Reason).Text);
        Has("one row of one mesh", Ready("box,paint_box", "accept=1", "by=Ada", Reason).Text);
        Has("there is no row 4", Ready("box", "accept=4", "by=Ada", Reason).Text);
        Assert.Equal(1, Kept().Code);

        var accepted = Ready("box", "accept=1", "by=Ada", Reason);
        Assert.False(accepted.Failed, accepted.Text);
        Assert.Equal(0, accepted.Code);
        var text = Ready("box").Text;
        Has("box: READY: 1 accepted", text);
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
        Has("box: never run", Kept().Text);
        Ready("box");
        Ready("box", "accept=needs.socket", "by=Ada", Reason);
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
