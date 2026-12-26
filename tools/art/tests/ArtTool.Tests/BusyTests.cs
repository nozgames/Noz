//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Many calls at once on few threads, as the program that stays has them (Server) and on a pool that grows slowly: none waits for a thread that itself waits
//  for it, and what is registered on first use is registered by many at once. Each with a time limit: what hung, hung for good.
//

using System.Text.RegularExpressions;
using NoZ;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class BusyTests(TestGame game) : IClassFixture<TestGame>
{
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(60);
    private const int Few = 5;

    // As few as a PC in use has free for it, and back again.
    private static void OnFewThreads(Action work)
    {
        ThreadPool.GetMinThreads(out var least, out var leastPorts);
        ThreadPool.GetMaxThreads(out var most, out var mostPorts);
        Assert.True(ThreadPool.SetMinThreads(1, 1) && ThreadPool.SetMaxThreads(Few, mostPorts));
        try { work(); }
        finally { ThreadPool.SetMaxThreads(most, mostPorts); ThreadPool.SetMinThreads(least, leastPorts); }
    }

    [Fact]
    public void Git_answers_while_every_thread_of_the_pool_waits()
    {
        OnFewThreads(() =>
        {
            using var free = new ManualResetEventSlim();
            using var waiting = new CountdownEvent(Few * 4);
            for (var i = 0; i < waiting.InitialCount; i++) ThreadPool.QueueUserWorkItem(_ => { free.Wait(); waiting.Signal(); });
            var code = -1;
            var asks = new Thread(() => code = MeshPast.Git(game.Root, "rev-parse", "HEAD").Code) { IsBackground = true };
            asks.Start();
            var answered = asks.Join(Most);
            free.Set();
            waiting.Wait(Most);
            Assert.True(answered, "git waits for a thread of the pool");
            Assert.Equal(0, code);
        });
    }

    // A mesh of many clips, each of which a revision of it asks git for.
    private void Crowd()
    {
        if (File.Exists(Path.Combine(game.Root, "assets", "crowd.mesh"))) return;
        const int Clips = 16;
        var listed = string.Concat(Enumerable.Range(0, Clips).Select(i => $"    clip c{i} \"crowd/c{i}.anim\"\n"));
        game.Write("assets/crowd.mesh", RigTests.Tubes(clips: listed));
        for (var i = 0; i < Clips; i++) game.Write($"assets/crowd/c{i}.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", $"r 0 0 0 0; r 15 {-20 - i} 0 0; r 30 0 0 0")));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a crowd");
        File.AppendAllText(Path.Combine(game.Root, "assets", "crowd.mesh"), "\n");         // another one than that of HEAD
    }

    [Fact]
    public void Calls_against_a_revision_end_on_few_threads()
    {
        Crowd();
        OnFewThreads(() =>
        {
            string[][] calls = [["rig", "crowd", "since=HEAD", "picture=false"], ["check", "crowd", "since=HEAD", "picture=false"], ["rig", "crowd@HEAD", "picture=false"]];
            var answers = new Answer?[calls.Length];
            var asked = calls.Select((c, i) => new Thread(() => answers[i] = game.Call(c[0], c[1..])) { IsBackground = true }).ToArray();
            foreach (var one in asked) one.Start();
            var until = DateTime.UtcNow + Most;
            Assert.All(asked, a => Assert.True(a.Join(until - DateTime.UtcNow is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero), "a call hangs"));
            Assert.All(answers, a => Assert.DoesNotContain("NOT LOOKED AT", a!.Text));
        });
    }

    [Fact]
    public void Kinds_of_assets_are_registered_by_many_at_once()
    {
        const int Threads = 8, Each = 250;
        static AssetType Kind(int thread, int n) => new((uint)(0x7E000000 + thread * 0x10000 + n));
        using var start = new Barrier(Threads);
        var failed = new Exception?[Threads];
        var threads = Enumerable.Range(0, Threads).Select(t => new Thread(() =>
        {
            try
            {
                start.SignalAndWait();
                for (var n = 0; n < Each; n++)
                {
                    Asset.RegisterDef(new AssetDef(Kind(t, n), "made up", typeof(BusyTests), (_, _) => null));
                    // One kind by all of them.
                    Asset.RegisterOnce(new AssetDef(Kind(Threads, n), "made up", typeof(BusyTests), (_, _) => null));
                }
            }
            catch (Exception e) { failed[t] = e; }
        }) { IsBackground = true }).ToArray();
        foreach (var one in threads) one.Start();
        Assert.All(threads, t => Assert.True(t.Join(Most), "hangs"));
        Assert.All(failed, Assert.Null);
        for (var t = 0; t <= Threads; t++) for (var n = 0; n < Each; n++) Assert.NotNull(Asset.GetDef(Kind(t, n)));
        Assert.Throws<InvalidOperationException>(() => Asset.RegisterOnce(new AssetDef(Kind(0, 0), "another", typeof(TestGame), (_, _) => null)));
    }

    // Every check bakes a mesh of its own (Model.Bake) with nothing registered yet, in one program after another.
    [PictureFact, Trait("Binds", "loopback")]
    public void Checks_at_once_in_a_program_just_started()
    {
        AwayTests.WithShaders(game);
        for (var i = 0; i < 3; i++) game.Write($"assets/fresh{i}.mesh", TestGame.Rigged());
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        AtOnce(5, afresh: true, ["check", "fresh0", "picture=false"], ["check", "fresh1", "picture=false"], ["check", "fresh2", "picture=false"]);
    }

    // What stood for good: two of these asked git for the same mesh. Cold: a new program with nothing kept; then the same once more.
    [PictureFact, Trait("Binds", "loopback")]
    public void A_mesh_checked_beside_itself_against_a_revision()
    {
        AwayTests.WithShaders(game);
        Crowd();
        string[][] calls = [["check", "crowd", "picture=false"], ["rig", "crowd", "since=HEAD", "picture=false"], ["ready", "crowd"]];
        for (var i = 0; i < 3; i++)
        {
            var kept = Path.Combine(game.Root, ".noz", "art");
            if (Directory.Exists(kept)) Upkeep.Delete(kept);
            AtOnce(2, afresh: false, calls);
        }
    }

    // What stood for good: a sheet laid on another, by itself and beside two meshes held against one.
    [PictureFact, Trait("Binds", "loopback")]
    public void A_sheet_on_another_has_its_answer_alone_and_beside_others()
    {
        AwayTests.WithShaders(game);
        SheetTests.Sheets(game);
        AtOnce(2, afresh: true, ["look", "sheet=bust.png", "whole=figure.png", "out=one.png"]);
        AtOnce(4, afresh: false, ["look", "sheet=bust.png", "whole=figure.png", "out=one.png"], ["look", "doll", "sheet=figure.png", "planes=1", "out=two.png"], ["look", "doll", "sheet=figure.png", "out=three.png"]);
    }

    [PictureFact, Trait("Binds", "loopback")]
    public void Calls_of_every_kind_at_once_in_a_program_just_started()
    {
        AwayTests.WithShaders(game);
        SheetTests.Sheets(game);
        game.Write("assets/figure.mesh", TestGame.Rigged());
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        AtOnce(3, afresh: true, ["check", "figure", "out=a.png"], ["rig", "figure", "out=b.png"], ["poses", "figure"], ["brief", "characters"], ["look", "doll", "sheet=figure.png", "out=c.png"], ["look", "figure", "view=front,back", "out=d.png"]);
    }

    // In a program just started with nothing kept, one at a time and then all at the same moment, on meshes of their own and on one: the same words and pictures.
    [PictureFact, Trait("Binds", "loopback")]
    public void Calls_at_once_answer_what_they_answer_one_at_a_time()
    {
        AwayTests.WithShaders(game);
        string[] meshes = ["ada", "bea"];
        for (var i = 0; i < meshes.Length; i++)
        {
            game.Write($"assets/{meshes[i]}.mesh", RigTests.Tubes(high: 0.025f - 0.002f * i, clips: $"    clip bend \"{meshes[i]}/bend.anim\"\n    clip nod \"{meshes[i]}/nod.anim\"\n"));
            game.Write($"assets/{meshes[i]}/bend.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", $"r 0 0 0 0; r 15 {-60 - 15 * i} 0 0; r 30 0 0 0")));
            game.Write($"assets/{meshes[i]}/nod.anim", MotionTests.Clip("fps=30 end=20", ("RightForeArm", $"r 0 0 0 0; r 10 {-30 - 10 * i} 0 0; r 20 0 0 0")));
        }
        // One of many clips, each of all its joints, baked side by side by each call on it.
        const int Clips = 16;
        string[] joints = [.. Regex.Matches(RigTests.Tubes(), @"(?m)^\s*bone (\S+)").Select(m => m.Groups[1].Value)];
        game.Write("assets/many.mesh", RigTests.Tubes(clips: string.Concat(Enumerable.Range(0, Clips).Select(c => $"    clip c{c} \"many/c{c}.anim\"\n"))));
        for (var c = 0; c < Clips; c++) game.Write($"assets/many/c{c}.anim", MotionTests.Clip("fps=30 end=4", [.. joints.Select(j => (j, $"r 0 0 0 0; r 2 {-2 - c} 0 0; r 4 0 0 0"))]));
        string[][] calls =
        [
            .. meshes.SelectMany((m, i) => new string[][] { ["check", $"{m}:bend,nod", $"out=check{i}.png"], ["rig", m, $"out=rig{i}.png"], ["look", m, "shots=bend:15 front; nod:10 left", $"out=look{i}.png"] }),
            ["check", "ada", "out=mesh.png"], ["check", "many:*", "picture=false"], ["rig", "many", "picture=false"], ["ready", "ada:bend"], ["ready", "ada:nod"],
        ];

        // Without what the calls before it change in it: the hint that is said once, how `ready` stands, how much of it was kept.
        static string Own(string said) => Regex.Replace(Regex.Replace(KeptTests.Timeless(said).Replace("\r", ""), @"(?m)^(hint|ready): .*\n?", ""), @"\d+ of them as kept", "").TrimEnd();
        void Anew()
        {
            game.Art("stop");
            var kept = Path.Combine(game.Root, ".noz", "art");
            if (Directory.Exists(kept)) Upkeep.Delete(kept);
            foreach (var picture in Directory.GetFiles(game.Root, "*.png")) File.Delete(picture);
        }
        // A picture isn't always made: `check` has none of a mesh without a fault.
        (string Said, string Pictures) Heard(string[] call, string said)
        {
            var picture = Path.Combine(game.Root, call.FirstOrDefault(w => w.StartsWith("out="))?["out=".Length..] ?? "none");
            return (Own(said), !File.Exists(picture) ? "" : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(picture))));
        }
        var alone = new List<(string Said, string Pictures)>();
        Anew();
        foreach (var call in calls)
        {
            alone.Add(Heard(call, game.Art(call).Text));
        }
        for (var round = 0; round < 2; round++)
        {
            Anew();
            var said = AtOnce(1, afresh: false, calls);
            var wrong = calls.Select((c, i) => (Call: string.Join(' ', c), Alone: alone[i], Beside: Heard(c, said[i]))).Where(c => c.Alone != c.Beside)
                .Select(c => c.Alone.Said == c.Beside.Said ? $"{c.Call}: another picture" : $"{c.Call}:\n{KeptTests.Apart(c.Beside.Said, c.Alone.Said, "beside", "alone")}").ToArray();
            Assert.True(wrong.Length == 0, $"round {round + 1}\n{string.Join('\n', wrong)}");
        }
    }

    // The same calls from as many callers at the same moment, round after round; none hangs and none fails for the others. What the last round said.
    private string[] AtOnce(int rounds, bool afresh, params string[][] calls)
    {
        var said = new string[calls.Length];
        try
        {
            for (var round = 0; round < rounds; round++)
            {
                using var start = new Barrier(calls.Length);
                var asked = calls.Select(c => Task.Factory.StartNew(() => { start.SignalAndWait(); return game.Art(c); }, TaskCreationOptions.LongRunning)).ToArray();
                Assert.True(Task.WaitAll(asked, Most), $"no answer: {string.Join("; ", calls.Where((_, i) => !asked[i].IsCompleted).Select(c => string.Join(' ', c)))}");
                Assert.All(asked, a => Assert.True(a.Result.Code < 2 && !a.Result.Text.Contains("log.txt"), a.Result.Text));
                said = [.. asked.Select(a => a.Result.Text)];
                if (afresh) game.Art("stop");
            }
            return said;
        }
        finally
        {
            // One that hangs answers no `stop` either.
            if (!Task.Factory.StartNew(() => game.Art("stop"), TaskCreationOptions.LongRunning).Wait(TimeSpan.FromSeconds(10)))
                foreach (var left in AwayTests.Running(Away.CopyOf(Away.Home))) { left.Kill(); left.WaitForExit(); }
        }
    }
}
