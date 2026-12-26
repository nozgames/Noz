//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One program does everybody's calls for hours: it holds no more after hundreds of them than after a few, is
//  never full for good, and one that is told to stop loses nobody's call.
//

using System.Collections.Concurrent;
using System.Text;
using NoZ;
using NoZ.Art;
using Xunit;

namespace ArtTool.Tests;

public sealed class HostTests : IDisposable
{
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    private Answer Call(string name, params string[] words)
    {
        var answer = _game.Call(name, words);
        Assert.False(answer.Failed, answer.Text);
        return answer;
    }

    // What the engine holds when nothing waits to be freed any more.
    private int Held()
    {
        _game.Studio.Host.Free();
        return _game.Studio.Host.Meshes;
    }

    [PictureFact]
    public void Hundreds_of_looks_at_changing_drafts_hold_no_more_than_a_few()
    {
        _game.Write("assets/pop.vfx3d", "version 1\nemitter \"flash\" { duration 0.1; startLifetime 0.1; startSpeed 0; startSize 1; emission { rateOverTime 0; burst { time 0; count 1 } } shape { enabled #false } renderer { renderMode mesh; mesh box } }\n");
        Assert.DoesNotContain("not there", Call("look", "pop", "seen=10", "out=pop.png").Text);
        Call("edit", "box", "do=plane facing:front to=front; plane facing:left to=side");
        void Round(int i)
        {
            Call("edit", "box", FormattableString.Invariant($"do=move facing:up by=0,{(i % 2 == 0 ? 0.01 : -0.01)},0"), "picture=false");
            Call("look", "box", "view=front", "size=64", "out=a.png", i % 3 == 0 ? "planes=1" : "clay=1");
            if (i % 5 == 0) Call("look", "box@HEAD", "view=front", "size=64", "out=a.png");
            if (i % 5 == 0) Call("compare", "box", "view=front", "size=64", "out=a.png");
            // One that fails holds nothing either.
            Assert.True(_game.Call("look", "pop", "seen=10", "ground=nothing_there").Failed);
        }
        for (var i = 0; i < 4; i++) Round(i);
        var few = Held();
        for (var i = 4; i < 250; i++) Round(i);
        Call("look", "pop", "seen=10", "out=pop.png");
        Assert.Equal(few, Held());
    }

    // A shader and editor.cfg that change while it runs, by an import or by hand, are the next picture's.
    [PictureFact]
    public void What_changes_while_it_runs_is_in_the_next_picture()
    {
        var its = Path.Combine(TestGame.Engine, "assets", "graphics3d", "shader");
        var text = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Path.Combine(its, "lit3d_textured.hlsl")), "(#include \")", "$1" + its.Replace('\\', '/') + "/");
        (byte R, byte G, byte B) Middle()
        {
            using var image = _game.Picture("look", ["box", "view=front", "size=100"]);
            var p = image[image.Width / 2, image.Height * 3 / 5];
            return (p.R, p.G, p.B);
        }
        var before = Middle();
        Assert.True(before.R > before.B * 2);
        const string Ends = "return float4(rgb, 1.0);";
        Assert.Contains(Ends, text);
        _game.Write("assets/shader/lit3d_textured.hlsl", text.Replace(Ends, "return float4(rgb.bgr, 1.0);"));
        File.Copy(Path.Combine(its, "lit3d_textured.hlsl.meta"), Path.Combine(_game.Root, "assets", "shader", "lit3d_textured.hlsl.meta"));
        var after = Middle();
        Assert.True(after.B > after.R * 2, $"{before} then {after}");

        // One that does not compile is named, and the next one that does is taken.
        _game.Write("assets/shader/lit3d_textured.hlsl", text + "nonsense\n");
        var wrong = _game.Call("look", "box", "view=front");
        Assert.True(wrong.Failed);
        Assert.Contains("the shader assets/shader/lit3d_textured.hlsl: ", wrong.Text);
        _game.Write("assets/shader/lit3d_textured.hlsl", text);
        Assert.Equal(before, Middle());

        _game.Write("more/crate.mesh", TestGame.Box());
        Assert.True(_game.Call("look", "crate").Failed);
        _game.Write("editor.cfg", File.ReadAllText(Path.Combine(_game.Root, "editor.cfg")) + "more\n");
        Call("look", "crate", "view=front");
    }

    // Each picture in four frames, every plane in a colour of its own: one mesh for them all.
    [PictureFact]
    public void Many_planes_in_many_pictures_have_room()
    {
        var text = new StringBuilder("version 2\npalette paint\nvertices {\n");
        const int Many = 400;
        for (var i = 0; i < Many; i++)
            foreach (var (x, y) in new[] { (0, 0), (1, 0), (1, 1), (0, 1) }) text.Append(FormattableString.Invariant($"    v {(i % 20 + x) * 0.1f} {(i / 20 + y) * 0.1f} {i % 2 * 0.01f}\n"));
        text.Append("}\nfaces part=wall {\n");
        for (var i = 0; i < Many; i++) text.Append($"    f {4 * i} {4 * i + 1} {4 * i + 2} {4 * i + 3} gradient=green plane=p{i}\n");
        _game.Write("assets/wall.mesh", text.Append("}\n").ToString());
        var before = Held();
        Call("look", "wall", "planes=1", "view=front,front34,left,back34,right,back", "size=200", "out=wall.png");
        Assert.InRange(_game.Studio.Host.Meshes - before, 0, 8);
    }

    [PictureFact]
    public void Where_the_engine_is_full_what_waits_is_freed_and_the_picture_drawn()
    {
        Call("look", "box", "out=first.png");
        var host = _game.Studio.Host;
        var full = Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            for (var i = 0; i < 5000; i++) host.Retire(Mesh.Create("fill", new MeshVertex3D[3], [0, 1, 2], [], ""));
        }));
        Assert.Contains("budget exhausted", full.Message);
        Call("look", "box", "out=second.png");
        Assert.Equal(File.ReadAllBytes(Path.Combine(_game.Root, "first.png")), File.ReadAllBytes(Path.Combine(_game.Root, "second.png")));
    }

    // Each from a thread of its own, its picture drawn on this one: the same words and pictures as one after the other.
    [PictureFact]
    public void Calls_beside_each_other_answer_as_alone()
    {
        _game.Write("assets/figure.mesh", TestGame.Rigged());
        _game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        string[][] calls = [["look", "figure", "view=front", "size=64", "out=a.png"], ["look", "box", "view=back", "size=64", "out=b.png"], ["look", "figure", "clip=nod", "size=64", "out=c.png"],
            ["check", "figure", "picture=false"], ["rig", "figure", "picture=false"], ["look", "box@HEAD", "view=front", "size=64", "out=d.png"]];
        (string, string) Told(string[] call)
        {
            var answer = _game.Call(call[0], call[1..]);
            Assert.False(answer.Failed, answer.Text);
            return (answer.Text, answer.Pictures.Count > 0 ? Convert.ToBase64String(File.ReadAllBytes(answer.Pictures[0])) : "");
        }
        var alone = Array.ConvertAll(calls, Told);
        for (var round = 0; round < 3; round++)
        {
            // Nothing is kept: all of them want the same mesh made anew.
            File.AppendAllText(Path.Combine(_game.Root, "assets", "figure.mesh"), "\n");
            using var posted = new BlockingCollection<Action>();
            _game.Studio.Post = posted.Add;
            var beside = calls.Select(c => Task.Factory.StartNew(() => Told(c), TaskCreationOptions.LongRunning)).ToArray();
            var all = Task.WhenAll(beside);
            while (!all.IsCompleted) if (posted.TryTake(out var work, 5)) work();
            _game.Studio.Post = null;
            Assert.Equal(alone, all.GetAwaiter().GetResult());
        }
    }

    [Fact]
    public void Only_calls_that_read_go_beside_others()
    {
        _game.Write("assets/pop.vfx3d", "version 1\n");
        bool Beside(string name, params string[] words) => Calls.Beside(_game.Studio.Game, name, Args.FromWords(Calls.Find(name), words), _game.Root);
        Assert.True(Beside("look", "box") && Beside("check", "box,box@HEAD") && Beside("rig", "box") && Beside("compare", "box") && Beside("look", "not_there") && Beside("brief", "box") && Beside("poses", "box"));
        Assert.False(Beside("look", "pop") || Beside("look", "moment:goal") || Beside("check", "box", "clip=moment:goal") || Beside("edit", "box", "do=quads") || Beside("save") || Beside("import") || Beside("poses", "box", "draft=a.anim") || Beside("brief", "pop") || Beside("brief", "effects"));
        Assert.True(Beside("ready", "box") && Beside("ready", "box", "list=true") && Beside("edit", "box", "do=colour all tone=0.1", "try=tone=0.1|0.2"));
        Assert.False(Beside("ready", "box", "mend=light") || Beside("ready", "box", "accept=1") || Beside("ready", "box", "answers=a.txt") || Beside("ready", "box", "keep=on"));
    }

    // What reads or is words passes a long one; what changes a mesh waits for whoever reads it, and holds up all who come after it.
    [Fact]
    public void A_short_call_passes_a_long_one_and_none_an_edit_before_it()
    {
        (Turn Turn, string Name) Call(string name, params string[] words) => (Order.Of(_game.Studio.Game, name, Args.FromWords(Calls.Find(name), words), _game.Root), name);
        bool Waits((Turn Turn, string Name) one, (Turn Turn, string Name) before) => Order.Waits(one.Turn, one.Name, before.Turn, before.Name);
        var (ready, look, save, guide, edit) = (Call("ready", "box"), Call("look", "box"), Call("save", "box"), Call("guide", "look"), Call("edit", "box", "do=quads"));
        Assert.True(!Waits(look, ready) && !Waits(save, ready) && !Waits(guide, ready) && !Waits(guide, edit) && !Waits(edit, guide) && !Waits(ready, look));
        Assert.True(Waits(edit, ready) && Waits(look, edit) && Waits(save, edit) && Waits(edit, save) && Waits(look, save) && Waits(ready, ready) && Waits(edit, look));
        Assert.True(Waits(Call("save", "box", "import=true"), ready));
    }

    // A save while somebody reads the draft again and again: before or after it, and never less of it.
    [Fact]
    public void A_draft_is_whole_to_whoever_reads_it_while_it_is_saved()
    {
        var path = _game.Write("assets/read.mesh", TestGame.Box(1f));
        var (first, second) = (File.ReadAllText(path), TestGame.Box(2f));
        _game.Studio.Drafts.Of(path).Follow();
        var stop = false;
        var reads = Task.Factory.StartNew(() =>
        {
            while (!Volatile.Read(ref stop)) if (_game.Studio.Drafts.Of(path).Unsaved is { } text) Assert.Contains(text, new[] { first, second });
        }, TaskCreationOptions.LongRunning);
        for (var i = 0; i < 40; i++)
        {
            var draft = _game.Studio.Drafts.Of(path);
            draft.Push(i % 2 == 0 ? second : first, []);
            draft.Save();
        }
        Volatile.Write(ref stop, true);
        reads.GetAwaiter().GetResult();
        Assert.Null(_game.Studio.Drafts.Of(path).Unsaved);
    }

    // Before a save the draft is put together with what somebody else wrote: whoever reads it meanwhile never has theirs alone.
    [Fact]
    public void A_draft_is_never_without_its_steps_while_it_is_put_together_with_the_file()
    {
        var (first, mine) = (TestGame.Box(), TestGame.Box(front: "blue"));
        var theirs = first.Replace("0.5 2 -0.5", "0.5 2 -0.7", StringComparison.Ordinal);
        Assert.NotEqual(first, theirs);
        var (at, stop, reads) = ((string?)null, false, 0);
        var reader = Task.Factory.StartNew(() =>
        {
            while (!Volatile.Read(ref stop))
                if (Volatile.Read(ref at) is { } path)
                {
                    var text = _game.Studio.Drafts.Of(path).Unsaved;
                    // Saved or another one's turn by now: what was read may be either.
                    if (Volatile.Read(ref at) != path) continue;
                    Assert.True(text != null && text.Contains("blue", StringComparison.Ordinal), "the file as somebody else wrote it, without the steps of the draft");
                    Interlocked.Increment(ref reads);
                }
        }, TaskCreationOptions.LongRunning);
        for (var i = 0; i < 40 && !reader.IsCompleted; i++)
        {
            var path = _game.Write($"assets/both{i}.mesh", first);
            var draft = _game.Studio.Drafts.Of(path);
            draft.Follow();
            draft.Push(mine, []);
            File.WriteAllText(path, theirs);
            var before = Volatile.Read(ref reads);
            Volatile.Write(ref at, path);
            SpinWait.SpinUntil(() => Volatile.Read(ref reads) > before || reader.IsCompleted, 10000);
            draft.Follow();
            Volatile.Write(ref at, null);
            draft.Save();
            var saved = File.ReadAllText(path);
            Assert.True(saved.Contains("blue", StringComparison.Ordinal) && saved.Contains("-0.7", StringComparison.Ordinal), saved);
        }
        Volatile.Write(ref stop, true);
        reader.GetAwaiter().GetResult();
        Assert.True(reads >= 40);
    }

    // Ended from outside in the middle of a call: what only reads is asked again, a change is told, for it may be made.
    [Fact]
    public void A_look_whose_program_was_ended_is_asked_again_and_an_edit_is_not()
    {
        var root = Directory.CreateTempSubdirectory("noz_art_lost").FullName;
        var pipes = new List<IDisposable>();
        try
        {
            string Asked(string call, int lost)
            {
                // Both are there from the start, so that the second is found the moment the first is gone.
                var taken = 0;
                for (var i = 0; i < 2; i++)
                {
                    var pipe = new System.IO.Pipes.NamedPipeServerStream(Front.PipeName(root), System.IO.Pipes.PipeDirection.InOut, 4, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.CurrentUserOnly);
                    pipes.Add(pipe);
                    _ = Task.Factory.StartNew(() =>
                    {
                        try { pipe.WaitForConnection(); }
                        catch (Exception e) when (e is IOException or ObjectDisposedException) { return; }
                        using var reader = new StreamReader(pipe, leaveOpen: true);
                        reader.ReadLine();
                        var answered = Interlocked.Increment(ref taken) > lost;
                        pipe.Write(Encoding.UTF8.GetBytes("begun\n" + (answered ? Front.Write(new Answer { Text = "here" }).ToJsonString() + "\n" : "")));
                        pipe.WaitForPipeDrain();
                        pipe.Dispose();
                    }, TaskCreationOptions.LongRunning);
                }
                try { return Front.Read(Front.Ask(root, Front.Request(call, [], root), start: false)!).Text; }
                catch (ArtException e) { return e.Message; }
            }
            Assert.Equal("here", Asked("look", lost: 1));
            Assert.Contains("whether the change was made", Asked("edit", lost: 1));
        }
        finally
        {
            pipes.ForEach(p => p.Dispose());
            Directory.Delete(root, recursive: true);
        }
    }

    // `stop` has answered while the program is still ending.
    [PictureFact, Trait("Binds", "loopback")]
    public void A_call_right_after_stop_is_done_by_another_one()
    {
        AwayTests.WithShaders(_game);
        try
        {
            for (var i = 0; i < 3; i++)
            {
                var told = Path.Combine(_game.Root, $"{i}.png");
                var look = _game.Art("look", "box", "size=64", "out=" + told);
                Assert.True(look.Code == 0 && File.Exists(told), look.Text);
                Assert.Contains("stopped", _game.Art("stop").Text);
            }
            Assert.Equal(0, _game.Art("look", "box", "size=64", "out=last.png").Code);
            // Asked while it is told to stop: whichever it takes first.
            var asked = Enumerable.Range(0, 4).Select(i => Task.Run(() => _game.Art("look", "box", "size=64", $"out=many{i}.png"))).ToArray();
            _game.Art("stop");
            Task.WaitAll(asked);
            Assert.All(asked, a => Assert.True(a.Result.Code == 0, a.Result.Text));
        }
        finally { _game.Art("stop"); }
    }
}
