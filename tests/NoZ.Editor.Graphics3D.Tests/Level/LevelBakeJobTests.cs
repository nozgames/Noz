//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's checks of a lighting file (LevelBakeJob.Check): one running and one waiting
//  however often they are asked for, the newest answer shown, and any failure shown as well.
//

using System.Collections.Concurrent;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public sealed class LevelBakeJobTests : IDisposable
{
    private readonly Func<string, EditorConfig, (LevelBakeState, bool, string)> _look = LevelBakeJob.Look;
    private readonly Action<Action> _post = LevelBakeJob.Post;
    private readonly BlockingCollection<Action> _main = [];

    public LevelBakeJobTests() => LevelBakeJob.Post = _main.Add;

    public void Dispose() => (LevelBakeJob.Look, LevelBakeJob.Post) = (_look, _post);

    // The main thread's turn: what the next worker hands back.
    private void Next()
    {
        Assert.True(_main.TryTake(out var action, TimeSpan.FromSeconds(20)), "no check came back");
        action();
    }

    [Fact]
    public void OneCheckRunsAndOneWaits()
    {
        var level = Guid.NewGuid() + ".level";
        using var go = new SemaphoreSlim(0);
        var runs = 0;
        LevelBakeJob.Look = (_, _) =>
        {
            var run = Interlocked.Increment(ref runs);
            go.Wait();
            return (run == 1 ? LevelBakeState.Stale : LevelBakeState.Current, false, $"run {run}");
        };
        for (var i = 0; i < 20; i++) LevelBakeJob.Check(level);
        go.Release(20);
        Next();
        Assert.True(LevelBakeJob.IsChecking(level));        // the first one's answer is old
        Assert.Null(LevelBakeJob.State(level));
        Next();
        Assert.False(LevelBakeJob.IsChecking(level));
        Assert.Equal((LevelBakeState.Current, "run 2"), (LevelBakeJob.State(level), LevelBakeJob.Text(level)));
        Assert.Equal(2, runs);
    }

    [Fact]
    public void AnyFailureIsShown()
    {
        var level = Guid.NewGuid() + ".level";
        LevelBakeJob.Look = (_, _) => throw new IndexOutOfRangeException("beyond the end");
        LevelBakeJob.Check(level);
        Next();
        Assert.False(LevelBakeJob.IsChecking(level));
        Assert.Null(LevelBakeJob.State(level));
        Assert.Contains("beyond the end", LevelBakeJob.Text(level));
    }
}
