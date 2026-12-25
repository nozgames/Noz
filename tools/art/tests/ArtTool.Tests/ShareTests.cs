//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Loops shared out among few helpers (Share): each index once, no more threads than there are, none waits for one to come
//  free, inside each other too. And every loop of the art tool goes that way.
//

using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace ArtTool.Tests;

public sealed class ShareTests
{
    private static readonly TimeSpan Most = TimeSpan.FromSeconds(60);

    // By as many threads that ask at once, each of which must come back.
    private static void Shared(int helpers, int askers, Action<int> ask)
    {
        var was = Share.Helpers;
        Share.Helpers = helpers;
        try
        {
            var failed = new ConcurrentQueue<Exception>();
            var threads = Enumerable.Range(0, askers).Select(i => new Thread(() => { try { ask(i); } catch (Exception e) { failed.Enqueue(e); } }) { IsBackground = true }).ToArray();
            foreach (var one in threads) one.Start();
            Assert.All(threads, t => Assert.True(t.Join(Most), "a loop hangs"));
            Assert.Empty(failed);
        }
        finally { Share.Helpers = was; }
    }

    [Theory, InlineData(0), InlineData(1), InlineData(5)]
    public void Each_is_done_once_and_its_answer_in_its_place(int helpers) => Shared(helpers, 6, _ =>
    {
        foreach (var count in new[] { 0, 1, 7, 10_000 })
        {
            var (done, each, sum, gate) = (new int[count], new int[count], 0L, new object());
            Share.For(0, count, i => Interlocked.Increment(ref done[i]));
            Share.ForEach(Enumerable.Range(0, count), new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => Interlocked.Increment(ref each[i]));
            Share.For(0, count, () => 0L, (i, _, local) => local + i, local => { lock (gate) sum += local; });
            Assert.All(done, d => Assert.Equal(1, d));
            Assert.All(each, d => Assert.Equal(1, d));
            Assert.Equal(count * (count - 1L) / 2, sum);
            Assert.Equal(Enumerable.Range(0, count).Select(i => i * 2), Share.Select([.. Enumerable.Range(0, count)], i => i * 2));
        }
    });

    [Fact]
    public void Loops_inside_loops_end_and_take_no_more_threads_than_there_are()
    {
        const int Helpers = 2, Askers = 3;
        var (now, most) = (0, 0);
        Shared(Helpers, Askers, _ => Share.For(0, 12, _ => Share.For(0, 12, _ => Share.Select([.. Enumerable.Range(0, 8)], i =>
        {
            var here = Interlocked.Increment(ref now);
            for (var seen = Volatile.Read(ref most); here > seen; seen = Volatile.Read(ref most)) Interlocked.CompareExchange(ref most, here, seen);
            Thread.SpinWait(2000);
            Interlocked.Decrement(ref now);
            return i;
        }))));
        Assert.InRange(most, 1, Helpers + Askers);
    }

    [Theory, InlineData(0), InlineData(5)]
    public void A_helper_knows_who_asked(int helpers)
    {
        var who = new AsyncLocal<int>();
        Shared(helpers, 4, asker =>
        {
            who.Value = asker + 1;
            var others = 0;
            Share.For(0, 200, _ => { if (who.Value != asker + 1) Interlocked.Increment(ref others); Thread.SpinWait(2000); });
            Assert.Equal(0, others);
        });
    }

    [Fact]
    public void No_more_at_once_than_asked_for_and_what_goes_wrong_is_told()
    {
        Shared(5, 1, _ =>
        {
            var (now, over) = (0, false);
            Share.For(0, 200, new ParallelOptions { MaxDegreeOfParallelism = 2 }, _ => { if (Interlocked.Increment(ref now) > 2) over = true; Thread.SpinWait(2000); Interlocked.Decrement(ref now); });
            Assert.False(over);
            Assert.IsType<InvalidDataException>(Assert.Throws<AggregateException>(() => Share.For(0, 100, i => { if (i == 40) throw new InvalidDataException("no"); })).InnerException);
            using var stopped = new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(() => Share.For(0, 100, new ParallelOptions { CancellationToken = stopped.Token }, _ => stopped.Cancel()));
        });
    }

    [Fact]
    public void No_loop_of_the_art_tool_goes_another_way()
    {
        string[] projects = ["tools/art/ArtTool", "tools/art/MeshConvert", "src/NoZ.Editor.Import", "src/NoZ.Editor.Graphics3D.Kernel", "src/NoZ.Editor.MeshTools"];
        foreach (var project in projects)
        {
            var folder = Path.Combine(TestGame.Engine, project);
            Assert.Contains("global using Parallel = NoZ.Editor.Graphics3D.Share;", File.ReadAllText(Path.Combine(folder, "Usings.cs")));
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            {
                // Share itself; `mesh holes` is a command line of its own, told as it goes.
                if (Path.GetFileName(file) is "Share.cs" or "MeshHoles.cs" || Path.GetRelativePath(folder, file).StartsWith("obj", StringComparison.Ordinal)) continue;
                Assert.False(Regex.IsMatch(File.ReadAllText(file), @"\.AsParallel\(|Tasks\.Parallel\b|SetMaxThreads\("), $"{file}: loops go through Share");
            }
        }
    }
}
