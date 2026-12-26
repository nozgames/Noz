//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the program keeps from one call to the next changes no word of an answer: the same edits, once in a program that keeps
//  everything, once in one that forgets everything before each call. And it is kept: how often each thing is worked out.
//

using System.Text.RegularExpressions;
using ArtTool.Speed;
using NoZ.Art;
using Xunit;
using Xunit.Abstractions;

namespace ArtTool.Tests;

public sealed class KeptTests(ITestOutputHelper output)
{
    private static TestGame Game()
    {
        var game = new TestGame();
        foreach (var (path, text) in SpeedBody.Game) game.Write(path, text);
        foreach (var (path, text) in SpeedBody.Files(parts: 4, clips: 3)) game.Write(path, text);
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a walker");
        return game;
    }

    private static string FileOf(TestGame game, string name) => Path.Combine(game.Root, "assets", name);

    private static void Change(TestGame game, string name, string from, string to)
    {
        var text = File.ReadAllText(FileOf(game, name));
        Assert.Contains(from, text);
        game.Write("assets/" + name, text.Replace(from, to, StringComparison.Ordinal));
    }

    private static readonly (string What, Action<TestGame> Do)[] Edits =
    [
        ("nothing", _ => { }),
        ("move", g => Edit(g, "move faces:28-55 by=0.03")),
        ("through the belt", g => Edit(g, "move points facing:front y>1 y<1.1 by=0,0,0.02")),
        ("as large as never before", g => Edit(g, "move points y>1.55 by=0,0.004,0")),
        ("delete", g => Edit(g, "delete faces:190-195")),
        ("undo", g => Did(g.Call("edit", SpeedBody.Name, "undo=1", "picture=false"))),
        ("weld", g => Edit(g, "weld faces:300-303 within=0.04")),
        ("part", g => Edit(g, "part faces:598-601 to=buckle")),
        ("weights", g => Edit(g, "weights arm_r smooth=2")),
        ("save", g => Did(g.Call("save", SpeedBody.Name))),
        ("a clip from outside", g => Change(g, SpeedBody.Name + "/move01.anim", "bone LeftLeg", "bone RightLeg_was_left")),
        ("the clip back", g => Change(g, SpeedBody.Name + "/move01.anim", "bone RightLeg_was_left", "bone LeftLeg")),
        ("the mesh from outside", g => Change(g, SpeedBody.Name + ".mesh", "gradient=red", "gradient=green")),
        ("art.cfg", g => g.Write("art.cfg", "[camera]\nplay = pitch 10..40 distance 6 fov 50\n")),
        ("a clip gone", g => File.Move(FileOf(g, SpeedBody.Name + "/move01.anim"), FileOf(g, "away.txt"))),
        ("and there again", g => File.Move(FileOf(g, "away.txt"), FileOf(g, SpeedBody.Name + "/move01.anim"))),
        ("the front", g => g.Write("art.cfg", "[camera]\nplay = pitch 10..40 distance 6 fov 50\n\n[look]\nfront = -z\n")),
    ];

    private static void Did(Answer answer) => Assert.False(answer.Failed, answer.Text);
    private static void Edit(TestGame game, string step) => Did(game.Call("edit", SpeedBody.Name, "do=" + step, "picture=false"));

    private static readonly string[][] Calls =
    [
        // First: the whole check after it is what the next edit is held against.
        ["check", SpeedBody.Name, "changed=true"], ["check", SpeedBody.Name], ["check", SpeedBody.Name, "since=HEAD"], ["check", SpeedBody.Name + ":move01"], ["check", SpeedBody.Name + ":*"], ["rig", SpeedBody.Name, "picture=false"],
        ["rig", SpeedBody.Name, "since=HEAD", "picture=false"], ["poses", SpeedBody.Name], ["ready", SpeedBody.Name], ["check", SpeedBody.Name],
    ];

    // `ready` says how long it took, changed=true when the whole check was.
    internal static string Timeless(string said) => Regex.Replace(Regex.Replace(Regex.Replace(said, @"(of them as kept), [\d.]+ s", "$1"), @"(?m)^took: .*\n?", ""), @"whole check at [-\d: ]+\d", "whole check");

    private static List<(string What, string Said)> Session(bool keeps)
    {
        using var game = Game();
        var said = new List<(string, string)>();
        foreach (var (what, act) in Edits)
        {
            act(game);
            foreach (var words in Calls)
            {
                if (!keeps) { Kept.Clear(); game.Studio.Forget(0); }
                said.Add(($"{what}: {string.Join(' ', words)}", Timeless(game.Call(words[0], words[1..]).Text.Replace(game.Root, ""))));
            }
        }
        return said;
    }

    // The first line in which two answers differ.
    internal static string Apart(string kept, string anew, string one = "kept", string other = "anew")
    {
        var (a, b) = (kept.Split('\n'), anew.Split('\n'));
        var at = Enumerable.Range(0, Math.Max(a.Length, b.Length)).First(i => i >= a.Length || i >= b.Length || a[i] != b[i]);
        return $"    {one} {at + 1}: {a.ElementAtOrDefault(at) ?? "(ends)"}\n    {other} {at + 1}: {b.ElementAtOrDefault(at) ?? "(ends)"}";
    }

    [Fact]
    public void What_is_kept_says_what_a_new_program_says()
    {
        Kept.Clear();
        var (kept, anew) = (Session(true), Session(false));
        output.WriteLine(string.Join("\n\n", anew.Take(Calls.Length).Select(a => $"== {a.What}\n{a.Said}")));
        var unlike = kept.Zip(anew).Where(p => p.First.Said != p.Second.Said).Select(p => $"{p.First.What}\n{Apart(p.First.Said, p.Second.Said)}").ToArray();
        Assert.True(unlike.Length == 0, $"{unlike.Length} of {kept.Count} answers differ\n{string.Join('\n', unlike.Take(12))}");
        // Else the row proves little: the edits have to change what is said.
        Assert.True(anew.Where(a => a.What.EndsWith(": check " + SpeedBody.Name, StringComparison.Ordinal)).Select(a => a.Said).Distinct().Count() >= 5, "the edits change nothing that check says");
    }

    // As in a program that was just started: what the last one left on disk, and nothing of it, for the same mesh and for one with a weight changed.
    [Fact]
    public void What_lies_on_disk_says_what_is_worked_out_anew()
    {
        using var game = Game();
        using var other = Game();
        var folder = Path.Combine(game.Root, ".noz", "art", "known");
        (string Said, int Asked) Check(bool disk, TestGame? of = null)
        {
            of ??= game;
            OnDisk.Folder = disk ? folder : null;
            Kept.Clear();
            of.Studio.Forget(0);
            var spent = Spent.Begin();
            var said = Timeless(of.Call("check", SpeedBody.Name).Text);
            output.WriteLine($"{(disk ? "with" : "without")} the disk: {spent}");
            return (said, spent.Times(Spent.Stands) + spent.Times(Spent.Bent));
        }
        try
        {
            var anew = Check(false);
            Assert.True(anew.Asked > 0);
            Assert.Equal(anew, Check(true));
            Assert.Equal((anew.Said, 0), Check(true));
            // The same mesh in another worktree. What tells them apart is its sum, no name.
            Assert.Equal((anew.Said, 0), Check(true, other));
            Assert.All(Directory.GetFiles(folder, "*", SearchOption.AllDirectories), f => Assert.Matches("^(stands|seen|holes|twists|breaks)-[0-9a-f]{32}[.]bin$", Path.GetFileName(f)));

            Edit(game, "weights points near:0.2,1.2,0,0.05 to=RightLeg");
            var kept = Check(true);
            Assert.True(kept.Asked > 0, "the triangles at the changed weight were not asked anew");
            Assert.Equal(Check(false).Said, kept.Said);

            // Damaged: it is as if there were none.
            foreach (var file in Directory.GetFiles(folder, "*.bin", SearchOption.AllDirectories)) File.WriteAllBytes(file, File.ReadAllBytes(file)[..^3]);
            Assert.Equal(kept.Said, Check(true).Said);
            OnDisk.Tidy(folder, 0);
            Assert.Empty(Directory.GetFiles(folder, "*", SearchOption.AllDirectories));
        }
        finally { OnDisk.Folder = null; }
    }

    // Written while others put something in.
    [Fact]
    public void A_book_is_written_while_it_is_added_to()
    {
        using var game = new TestGame();
        OnDisk.Folder = Path.Combine(game.Root, "known");
        try
        {
            Kept.Clear();
            var book = OnDisk.Book.Of("seen", 7)!;
            Parallel.For(0, 4, part =>
            {
                for (var i = 0; i < 20000; i++)
                {
                    book.Get((UInt128)(part * 20000 + i), () => [part, i]);
                    if (i % 200 == part) book.Save();
                }
            });
            book.Save();
            Assert.Equal([3, 19999], book.Get((UInt128)79999, () => []));
        }
        finally { OnDisk.Folder = null; }
    }

    [Fact]
    public void Where_a_rig_breaks_is_read_from_disk_as_it_was_found()
    {
        using var game = Game();
        var folder = Path.Combine(game.Root, ".noz", "art", "known");
        (string Said, int Found, int Looked) Look(bool disk)
        {
            OnDisk.Folder = disk ? folder : null;
            Kept.Clear();
            game.Studio.Forget(0);
            var spent = Spent.Begin();
            var its = new Breaks(game.Studio.Model(SpeedBody.Name, game.Root), [], []);
            var said = string.Join('\n', its.Found.Select(b => FormattableString.Invariant($"{b.What} {b.Joint} {b.Place} {b.In} {b.Much:R} {b.Area:R} {b.Share:R} {b.Why} {string.Join(',', b.Faces)} {b.At} {b.Rest} {b.From} {string.Join(',', b.Clips)} {b.Lines:R} {b.Folds:R} {b.Test}")))
                + string.Join('\n', its.Furthest) + its.Looked;
            return (said, its.Found.Count, spent.Times(Spent.Seen));
        }
        try
        {
            foreach (var edit in new[] { null, "weights points near:0.2,1.2,0,0.05 to=RightLeg" })
            {
                if (edit != null) Edit(game, edit);
                var anew = Look(false);
                Assert.Equal((anew.Said, anew.Found, 1), anew);
                if (edit != null) Assert.True(anew.Found > 0);
                Assert.Equal(anew, Look(true));
                Assert.Equal((anew.Said, anew.Found, 0), Look(true));
            }
        }
        finally { OnDisk.Folder = null; }
    }

    [Fact]
    public void Nothing_is_worked_out_twice_for_the_same_mesh()
    {
        using var game = Game();
        Kept.Clear();
        Spent Of(params string[] words) { var spent = Spent.Begin(); Did(game.Call(words[0], words[1..])); output.WriteLine($"{string.Join(' ', words)}: {spent}"); return spent; }
        string[] all = [Spent.Clip, Spent.Holes, Spent.Under, Spent.Stands, Spent.Light];

        // Its three clips, the test poses for the borders of a raised arm, and the twist test's.
        Assert.Equal(5, Of("check", SpeedBody.Name).Times(Spent.Clip));
        var again = Of("check", SpeedBody.Name);
        Assert.All(all, w => Assert.Equal(0, again.Times(w)));
        // No clip is sampled anew for an edit, and the mesh the edit made is the one that is checked.
        var edit = Of("edit", SpeedBody.Name, "do=move faces:28-55 by=0.03", "picture=false");
        Assert.Equal(0, edit.Times(Spent.Clip));
        Assert.Equal(1, edit.Times(Spent.Read));
        var after = Of("check", SpeedBody.Name);
        Assert.Equal(0, after.Times(Spent.Clip));
        // The mesh as its file has it, which the draft is held against, and the copy each step is tried on.
        Assert.Equal(1 + after.Times(Spent.Tried), after.Times(Spent.Read));
        // Its moments are looked over, and not again those of the file's.
        Assert.Equal(1, after.Times(Spent.Moments));
        Assert.All(all, w => Assert.Equal(0, Of("check", SpeedBody.Name).Times(w)));
        // The older version once.
        Of("check", SpeedBody.Name, "since=HEAD");
        var older = Of("check", SpeedBody.Name, "since=HEAD");
        Assert.All(all, w => Assert.Equal(0, older.Times(w)));
    }
}
