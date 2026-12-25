//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Many calls at once on few threads, as the program that stays has them (Server): none waits for a thread that itself waits
//  for it, and what is registered on first use is registered by many at once. Each with a time limit: what hung, hung for good.
//

using NoZ;
using NoZ.Art;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class BusyTests(TestGame game) : IClassFixture<TestGame>
{
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(60);
    private const int Few = 5;

    // As Server sets it, and back again.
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

    [Fact]
    public void Calls_against_a_revision_end_on_few_threads()
    {
        const int Clips = 16;
        var listed = string.Concat(Enumerable.Range(0, Clips).Select(i => $"    clip c{i} \"crowd/c{i}.anim\"\n"));
        game.Write("assets/crowd.mesh", RigTests.Tubes(clips: listed));
        for (var i = 0; i < Clips; i++) game.Write($"assets/crowd/c{i}.anim", MotionTests.Clip("fps=30 end=30", ("LeftForeArm", $"r 0 0 0 0; r 15 {-20 - i} 0 0; r 30 0 0 0")));
        game.Git("add", ".");
        game.Git("-c", "user.name=test", "-c", "user.email=test@example.com", "commit", "-q", "-m", "a crowd");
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
        const int Rounds = 5, Checks = 3;
        for (var i = 0; i < Checks; i++) game.Write($"assets/fresh{i}.mesh", TestGame.Rigged());
        game.Write("assets/nod.anim", "version 1\nanim fps=30 end=30\nbone Head {\n    r 0 0 0 0; r 30 0 0 40\n}\n");
        try
        {
            for (var round = 0; round < Rounds; round++)
            {

                using var start = new Barrier(Checks);
                var asked = Enumerable.Range(0, Checks).Select(i => Task.Factory.StartNew(() => { start.SignalAndWait(); return game.Art("check", $"fresh{i}", "picture=false"); }, TaskCreationOptions.LongRunning)).ToArray();
                Assert.True(Task.WaitAll(asked, Most), "a check hangs");
                Assert.All(asked, a => Assert.DoesNotContain("exclusive access", a.Result.Text));
                Assert.All(asked, a => Assert.True(a.Result.Code < 2, a.Result.Text));
                game.Art("stop");
            }
        }
        finally { game.Art("stop"); }
    }
}
