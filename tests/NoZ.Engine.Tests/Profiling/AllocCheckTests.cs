//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  --alloc-check's accounting: a frame's own bytes and nobody else's; the check's own reports are
//  tooling work, not the application's. (Asserts allocate, so samples are collected first and
//  checked afterwards.)
//

using System.Reflection;
using NoZ.Diagnostics;
using Xunit;

namespace NoZ.Tests;

[Collection("Alone")]
public class AllocCheckTests
{
    private const int AfterWarmupMs = 10_000;

    [Fact]
    public void OwnReportIsNotCountedInTheNextFrame()
    {
        DiagAllocs.Enable(true);
        var samples = new long[6];
        try
        {
            WarmUp();

            // One frame allocates once; the check reports it (the report allocates).
            GC.KeepAlive(new byte[256]);
            samples[0] = AllocCheck.Next(AfterWarmupMs);

            // The frames after it allocate nothing, so none of them may count the report.
            for (var i = 1; i < samples.Length; i++)
                samples[i] = AllocCheck.Next(AfterWarmupMs);

            Assert.InRange(samples[0], 256, 4096);
            for (var i = 1; i < samples.Length; i++)
                Assert.Equal(0, samples[i]);
            Assert.Equal(samples.Length, DiagAllocs.FramesChecked);
            Assert.Equal(1, DiagAllocs.FramesAllocating);
            Assert.Equal(samples[0], DiagAllocs.Bytes);
        }
        finally
        {
            DiagAllocs.Enable(false);
        }
    }

    [Fact]
    public void WorkDoneOnceIsLeftOut()
    {
        DiagAllocs.Enable(true);
        try
        {
            WarmUp();
            AllocCheck.SkipFrame();
            GC.KeepAlive(new byte[512]);
            var skipped = AllocCheck.Next(AfterWarmupMs);
            var before = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new byte[512]);
            AllocCheck.Accept(GC.GetAllocatedBytesForCurrentThread() - before);
            var accepted = AllocCheck.Next(AfterWarmupMs);
            GC.KeepAlive(new byte[512]);
            var counted = AllocCheck.Next(AfterWarmupMs);

            Assert.InRange(skipped, 512, 4096);         // said, but not checked
            Assert.Equal(0, accepted);
            Assert.InRange(counted, 512, 4096);         // each only once
            Assert.Equal((2, 1), (DiagAllocs.FramesChecked, DiagAllocs.FramesAllocating));
        }
        finally
        {
            DiagAllocs.Enable(false);
        }
    }

    [Fact]
    public void DiagnosticsWorkIsSubtracted()
    {
        WarmUp();

        var before = GC.GetAllocatedBytesForCurrentThread();
        GC.KeepAlive(new byte[512]);
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);

        var a = AllocCheck.Next(0);
        var b = AllocCheck.Next(0);
        Assert.Equal(0, a);
        Assert.Equal(0, b);
    }

    // A background collection leaves the rest of the thread's allocation block counted as allocated
    // once (AllocCheck.LessBlock); code that allocates every frame, or more than a block, still shows.
    [Fact]
    public void ABackgroundCollectionsCountIsLeftOutOnce()
    {
        AllocCheck.Start();
        var gen2 = GC.CollectionCount(2) + 1_000_000;      // apart from the process's own
        AllocCheck.LessBlock(0, gen2);
        for (var i = 0; i < 100; i++)
            AllocCheck.LessBlock(0, gen2);
        Assert.Equal(112, AllocCheck.LessBlock(112, gen2));         // no collection: an allocation

        Assert.Equal(0, AllocCheck.LessBlock(0, gen2 + 1));         // one began
        Assert.Equal(0, AllocCheck.LessBlock(8056, gen2 + 1));      // its count, a frame later
        Assert.Equal(40, AllocCheck.LessBlock(40, gen2 + 1));       // once a collection

        Assert.Equal(8192, AllocCheck.LessBlock(8192, gen2 + 2));   // more than a block can leave
        for (var i = 0; i < 100; i++)
            AllocCheck.LessBlock(0, gen2 + 2);
        Assert.Equal(40, AllocCheck.LessBlock(40, gen2 + 2));       // long after it
        AllocCheck.Start();
    }

    // First calls (type initializers, JIT) may allocate; measure from after them.
    private static void WarmUp()
    {
        AllocCheck.Start();
        for (var i = 0; i < 3; i++)
            AllocCheck.Next(0);
    }

    // The frame profiler reads the thread pool's count every frame, under a lock of the runtime's. The
    // first wait for that lock allocates (64 B, seen once in a long while), so startup has it done.
    // Here another thread holds the lock of such a count while this one reads it.
    [Fact]
    public void AFrameThatWaitsForTheThreadPoolsLockAllocatesNothing()
    {
        FrameProfiler.Init();
        var type = Type.GetType("System.Threading.ThreadInt64PersistentCounter");
        var counter = type == null ? null : Activator.CreateInstance(type);
        var held = type?.GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(counter);
        Assert.True(held != null, "the runtime's thread pool counts another way: look at FrameProfiler.InitPoolLock again");
        var count = type!.GetProperty("Count")!.GetMethod!.CreateDelegate<Func<long>>(counter);
        var acquire = held.GetType().GetMethod("Acquire")!.CreateDelegate<Action>(held);
        var release = held.GetType().GetMethod("Release")!.CreateDelegate<Action>(held);
        count();

        // On a busy PC the other thread may have let go before this one gets to run: then again.
        for (var attempt = 1; ; attempt++)
        {
            using var ready = new ManualResetEventSlim();
            var other = new Thread(() =>
            {
                acquire();
                ready.Set();
                Thread.Sleep(50);
                release();
            });
            other.Start();
            ready.Wait();
            var started = Environment.TickCount64;
            var before = GC.GetAllocatedBytesForCurrentThread();
            count();
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var waited = Environment.TickCount64 - started;
            other.Join();
            Assert.Equal(0, bytes);
            if (waited >= 15)
                return;
            Assert.True(attempt < 20, $"it never waited ({waited} ms the last time)");
        }
    }
}
