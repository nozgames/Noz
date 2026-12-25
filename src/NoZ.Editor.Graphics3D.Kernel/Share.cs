//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How the tools share a loop out among the cores. Kernel, Import, MeshTools, MeshConvert and the art tool say `Parallel` and
//  mean this one (each project's Usings.cs).
//
//  Helpers 0, as in the editor and on a command line: the system's own loops, on as many cores as they ask for.
//  Helpers n, in a program that stays and does several calls side by side: so many threads of their own help all loops
//  together, and who asks for a loop works at it himself. The PC keeps its other cores however many calls there are, and
//  nobody waits for a thread to come free: with none a loop is done by who asked, and at its end he waits for those only who
//  are at a piece of it. A cap on the system's pool does not do that: a query whose parts wait for each other, on fewer
//  threads than it has parts, stands for good.
//
//  A loop's body must not wait for a lock that who asked for the loop holds. For the same work on each of a list with the
//  answers in its order there is Select; no AsParallel, whose parts wait for each other.
//

using System.Collections.Concurrent;
using Pool = System.Threading.Tasks.Parallel;

namespace NoZ.Editor.Graphics3D;

public static class Share
{
    private static readonly ParallelOptions Any = new();
    private static readonly object Gate = new();
    private static readonly List<Loop> Loops = [];
    private static int _helpers, _begun;

    // Set once, by the program that stays, before its first call.
    public static int Helpers
    {
        get => _helpers;
        set
        {
            lock (Gate)
            {
                _helpers = Math.Max(value, 0);
                for (; _begun < _helpers; _begun++) new Thread(Help) { IsBackground = true, Name = $"shares {_begun}" }.Start(_begun);
                Monitor.PulseAll(Gate);
            }
        }
    }

    // Who wants to know that a thread waits, and for what: called before it, disposed after.
    public static Func<string, IDisposable?>? Waits;

    public static void For(int from, int to, Action<int> body) => For(from, to, Any, body);

    public static void For(int from, int to, ParallelOptions options, Action<int> body)
    {
        if (_helpers == 0) { Pool.For(from, to, options, body); return; }
        Run(from, to, options, (first, end) => { for (var i = first; i < end; i++) body(i); });
    }

    // local: what a thread keeps for itself from one to the next, put together at the end.
    public static void For<T>(int from, int to, Func<T> begin, Func<int, object?, T, T> body, Action<T> end) => For(from, to, Any, begin, body, end);

    public static void For<T>(int from, int to, ParallelOptions options, Func<T> begin, Func<int, object?, T, T> body, Action<T> end)
    {
        if (_helpers == 0) { Pool.For(from, to, options, begin, (i, _, local) => body(i, null, local), end); return; }
        var free = new ConcurrentBag<T>();
        Run(from, to, options, (first, last) =>
        {
            if (!free.TryTake(out var local)) local = begin();
            for (var i = first; i < last; i++) local = body(i, null, local);
            free.Add(local);
        });
        foreach (var local in free) end(local);
    }

    public static void ForEach<T>(IEnumerable<T> all, Action<T> body) => ForEach(all, Any, body);

    public static void ForEach<T>(IEnumerable<T> all, ParallelOptions options, Action<T> body)
    {
        if (_helpers == 0) { Pool.ForEach(all, options, body); return; }
        Each(all as IReadOnlyList<T> ?? [.. all], options, body);
    }

    // Taken one at a time, so that the longest, which often come first, are not all one thread's.
    public static void Each<T>(IReadOnlyList<T> all, Action<T> body) => Each(all, Any, body);

    private static void Each<T>(IReadOnlyList<T> all, ParallelOptions options, Action<T> body)
    {
        if (_helpers == 0) { Pool.ForEach(Partitioner.Create(all, EnumerablePartitionerOptions.NoBuffering), options, body); return; }
        Run(0, all.Count, options, (first, end) => { for (var i = first; i < end; i++) body(all[i]); }, alone: true);
    }

    // Each one's answer, in their order.
    public static TOut[] Select<T, TOut>(IReadOnlyList<T> all, Func<T, TOut> body, int most = -1)
    {
        var made = new TOut[all.Count];
        Each(Enumerable.Range(0, all.Count).ToArray(), most > 0 ? new ParallelOptions { MaxDegreeOfParallelism = most } : Any, i => made[i] = body(all[i]));
        return made;
    }

    private sealed class Loop(int from, int to, int most, bool alone, CancellationToken stop, Action<int, int> body)
    {
        private int _next = from;
        private List<Exception>? _wrong;
        private readonly ExecutionContext? _asker = ExecutionContext.Capture();
        public int Inside;                              // under Gate: the helpers at it

        public bool Wants => Inside < most - 1 && Volatile.Read(ref _next) < to;
        public IReadOnlyList<Exception> Wrong => _wrong ?? [];

        // What is known of who asked (an AsyncLocal) is known to a helper too, as on the system's threads.
        public void Help(int threads)
        {
            if (_asker == null) Work(threads);
            else ExecutionContext.Run(_asker, _ => Work(threads), null);
        }

        // Until none is left to begin: few at a time towards the end, so that nobody is long behind the others.
        public void Work(int threads)
        {
            while (!stop.IsCancellationRequested)
            {
                var first = Volatile.Read(ref _next);
                if (first >= to) return;
                var end = first + (alone ? 1 : (int)Math.Max(((long)to - first) / (threads * 8), 1));
                if (Interlocked.CompareExchange(ref _next, end, first) != first) continue;
                try { body(first, end); }
                catch (Exception e)
                {
                    lock (this) (_wrong ??= []).Add(e);
                    Volatile.Write(ref _next, to);
                    return;
                }
            }
        }
    }

    private static void Run(int from, int to, ParallelOptions options, Action<int, int> body, bool alone = false)
    {
        options.CancellationToken.ThrowIfCancellationRequested();
        if (to <= from) return;
        var most = Math.Min(options.MaxDegreeOfParallelism < 0 ? int.MaxValue : options.MaxDegreeOfParallelism, to - from);
        var loop = new Loop(from, to, most, alone, options.CancellationToken, body);
        var shared = most > 1;
        if (shared) lock (Gate) { Loops.Add(loop); Monitor.PulseAll(Gate); }
        loop.Work(Math.Min(most, _helpers + 1));
        if (shared)
            lock (Gate)
            {
                Loops.Remove(loop);
                if (loop.Inside > 0)
                {
                    var told = Waits?.Invoke("the rest of a loop it shares with the helpers");
                    try { while (loop.Inside > 0) Monitor.Wait(Gate); }
                    finally { told?.Dispose(); }
                }
            }
        options.CancellationToken.ThrowIfCancellationRequested();
        if (loop.Wrong.Count > 0) throw new AggregateException(loop.Wrong);
    }

    private static void Help(object? number)
    {
        while (true)
        {
            Loop? loop;
            lock (Gate)
            {
                // The one with the fewest at it: no call waits until another's is done.
                while ((loop = (int)number! < _helpers ? Loops.Where(l => l.Wants).MinBy(l => l.Inside) : null) == null) Monitor.Wait(Gate);
                loop.Inside++;
            }
            loop.Help(_helpers + 1);
            lock (Gate) if (--loop.Inside == 0) Monitor.PulseAll(Gate);
        }
    }
}
