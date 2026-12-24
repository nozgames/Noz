//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The drivers' pipelines made before their draws (src/NoZ.Engine/Platform/PipelineAhead.cs).
//

using NoZ.Platform;
using Xunit;

namespace NoZ.Engine.Tests;

public class PipelineAheadTests
{
    private static void UntilIdle(PipelineAhead<object, int> ahead) =>
        Assert.True(SpinWait.SpinUntil(() => ahead.Pending == 0, 5000));

    [Fact]
    public void WhatWasAskedForIsReadyOnceAndMadeOnce()
    {
        var made = 0;
        var ahead = new PipelineAhead<object, int>((_, key) => { Interlocked.Increment(ref made); return key * 10; });
        var shader = new object();
        for (var i = 1; i <= 40; i++) ahead.Ask(shader, i);
        ahead.Ask(shader, 7);
        UntilIdle(ahead);
        for (var i = 1; i <= 40; i++)
        {
            Assert.True(ahead.Take(i, out var pipeline, out var waited));
            Assert.Equal(i * 10, pipeline);
            Assert.False(waited);
        }
        Assert.Equal(40, made);
        Assert.False(ahead.Take(7, out _, out _));      // the driver's own now
        Assert.False(ahead.Take(99, out _, out _));
    }

    // A draw that comes first gets the pipeline all the same, and is told it waited (the miss the profiler names).
    [Fact]
    public async Task ADrawThatComesFirstWaitsOrMakesItItself()
    {
        using var go = new ManualResetEventSlim();
        var ahead = new PipelineAhead<object, int>((_, key) => { if (key <= 6) go.Wait(); return key; });
        var shader = new object();
        for (var i = 1; i <= 20; i++) ahead.Ask(shader, i);     // at most 6 threads: 1..6 hold them all
        if (Environment.ProcessorCount >= 24)
        {
            Assert.True(ahead.Take(20, out var queued, out var made));
            Assert.Equal(20, queued);
            Assert.True(made);
        }
        var late = Task.Run(() => { Thread.Sleep(50); go.Set(); });
        Assert.True(ahead.Take(1, out var pipeline, out var waited));
        Assert.Equal(1, pipeline);
        Assert.True(waited);
        await late;
        UntilIdle(ahead);
    }

    [Fact]
    public void ADroppedShadersPipelinesAreReleasedAndTheOthersStay()
    {
        var ahead = new PipelineAhead<object, int>((_, key) => key);
        object gone = new(), kept = new();
        for (var i = 1; i <= 10; i++) ahead.Ask(i <= 5 ? gone : kept, i);
        UntilIdle(ahead);
        var released = new List<nint>();
        ahead.Drop(gone, released.Add);
        Assert.Equal([1, 2, 3, 4, 5], released.Order());
        Assert.False(ahead.Take(3, out _, out _));
        Assert.True(ahead.Take(8, out _, out _));
    }

    // On a busy machine a low priority thread hardly runs: the frame that waits for its pipeline
    // raises it (the first decal waited 1.2 s), and what it makes next is made quietly again.
    [Fact]
    public void AWaitedForPipelinesThreadIsRaisedUntilItIsMade()
    {
        using var making = new ManualResetEventSlim();
        var raised = false;
        var after = ThreadPriority.Highest;
        var ahead = new PipelineAhead<object, int>((_, key) =>
        {
            if (key == 1)
            {
                making.Set();
                raised = SpinWait.SpinUntil(() => Thread.CurrentThread.Priority == ThreadPriority.AboveNormal, 10_000);
                return 1;
            }
            after = Thread.CurrentThread.Priority;
            return 2;
        });
        var info = new object();
        ahead.Ask(info, 1);
        Assert.True(making.Wait(10_000));
        Assert.True(ahead.Take(1, out var pipeline, out var waited));
        Assert.Equal(1, pipeline);
        Assert.True(waited);
        Assert.True(raised);

        ahead.Ask(info, 2);
        UntilIdle(ahead);
        Assert.Equal(ThreadPriority.BelowNormal, after);
    }
}
