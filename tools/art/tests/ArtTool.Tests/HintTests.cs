//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The hint at the end of an answer: when the same step comes two dozen times, when a .mesh was changed outside; and
//  above all when not.
//

using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class HintTests(TestGame game) : IClassFixture<TestGame>
{
    private static int _next;

    private string New()
    {
        var name = $"hinted_{_next++}";
        // As the editor writes it.
        game.Write($"assets/{name}.mesh", MeshFile.Parse(TestGame.Box(), "box.mesh").Write());
        return name;
    }

    private string Path(string name) => System.IO.Path.Combine(game.Root, "assets", name + ".mesh");
    private string Look(string name) => game.Call("look", name, "islands=true").Text;

    [PictureFact]
    public void What_a_program_wrote_is_said_once_with_the_step_for_it()
    {
        var name = New();
        Assert.DoesNotContain("hint:", Look(name));
        File.WriteAllText(Path(name), File.ReadAllText(Path(name)).Replace("gradient=red", "gradient=green"));
        var said = Look(name);
        Assert.Contains($"hint: assets/{name}.mesh was written outside this tool since its last answer: 1 face of another colour. From the editor: it is kept, go on.", said);
        Assert.Contains("`colour <faces>", said);
        Assert.DoesNotContain("hint:", Look(name));
    }

    // Calls that only read run side by side.
    [Fact]
    public void Of_many_at_once_a_change_is_said_by_one()
    {
        var names = Enumerable.Range(0, 80).Select(_ => New()).ToArray();
        var hints = new Hints(game.Studio.Game);
        for (var round = 0; round < 5; round++) Parallel.For(0, 400, i => hints.Outside(Path(names[i % names.Length])));
        var name = names[0];
        hints.Outside(Path(name));
        File.WriteAllText(Path(name), File.ReadAllText(Path(name)).Replace("gradient=red", "gradient=green"));
        var said = 0;
        Parallel.For(0, 64, _ => { if (hints.Outside(Path(name)) != null) Interlocked.Increment(ref said); });
        Assert.Equal(1, said);
    }

    [PictureFact]
    public void What_the_tool_or_git_wrote_and_a_change_of_nothing_are_no_hint()
    {
        var name = New();
        Look(name);
        Assert.False(game.Call("edit", name, "picture=0", "do=colour all tone=0.3", "save=true").Failed);
        Assert.DoesNotContain("hint:", Look(name));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a colour");
        Assert.False(game.Call("edit", name, "picture=0", "do=colour all tone=0.7", "save=true").Failed);
        game.Git("checkout", "-q", "--", $"assets/{name}.mesh");
        Assert.DoesNotContain("hint:", Look(name));
        File.AppendAllText(Path(name), "\n");
        Assert.DoesNotContain("hint:", Look(name));
    }

    [Fact]
    public void Two_dozen_of_one_step_are_told_the_shorter_way()
    {
        string[] Steps(int count, string step) => [.. Enumerable.Repeat(step, count)];
        Assert.Null(Hints.Again([], Steps(Hints.Dozens - 1, "plane faces:1 to=a")));
        Assert.Contains("plane all by=island", Hints.Again([], Steps(Hints.Dozens, "plane faces:1 to=a")));
        // Over several calls it is said when it comes to that, and then no more.
        Assert.Contains("24 `weights` steps", Hints.Again(Steps(20, "weights all smooth=1"), Steps(4, "weights all smooth=1")));
        Assert.Null(Hints.Again(Steps(24, "weights all smooth=1"), Steps(4, "weights all smooth=1")));
        // No shorter one is known.
        Assert.Null(Hints.Again([], Steps(40, "cut all across=y at=0.5")));
    }

    [Fact]
    public void Steps_out_of_a_file_are_done_and_draw_no_hint()
    {
        var name = New();
        var lines = Enumerable.Range(0, 30).Select(i => $"colour facing:up tone=0.{i + 10}   # the lid");
        game.Write("many.steps", $"# a table\n\n{string.Join('\n', lines)}\nplane facing:up to=lid\n");
        var answer = game.Call("edit", name, "picture=0", "do=many.steps");
        Assert.False(answer.Failed, answer.Text);
        Assert.DoesNotContain("hint:", answer.Text);
        var lid = Assert.Single(game.Studio.Model(name, game.Root).Source.Faces, f => f.Plane == "lid");
        Assert.Equal(0.39f, lid.Tone, 3);
        Assert.Contains("hint: 60 `colour` steps", game.Call("edit", [name, "picture=0", .. Enumerable.Range(0, 30).Select(i => $"do=colour facing:up tone=0.{i + 10}")]).Text);
        Assert.Contains("there is no other.steps", game.Call("edit", name, "do=other.steps").Text);
    }
}
