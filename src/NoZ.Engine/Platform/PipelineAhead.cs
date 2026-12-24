//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A driver's pipelines made before the first draw that needs them (Graphics.PreparePipeline), by a
//  few low priority threads: the graphics driver compiles a pipeline it has not cached for a tenth
//  of a second and more, which was a frame of 265 ms at a run's first kill. The driver asks for a
//  key, and at the first draw with it takes the pipeline, waiting only if it isn't ready yet; the
//  thread making one that is waited for is raised above the others until it is done.
//

using System.Diagnostics;

namespace NoZ.Platform;

public sealed class PipelineAhead<TInfo, TKey>(Func<TInfo, TKey, nint> make)
    where TInfo : class
    where TKey : struct, IEquatable<TKey>
{
    private enum State : byte { Queued, Making, Ready }

    private sealed class Job(TInfo info, TKey key)
    {
        public readonly TInfo Info = info;
        public readonly TKey Key = key;
        public State State;
        public nint Pipeline;
        public Thread? Maker;       // while Making
    }

    private static readonly int MaxThreads = Math.Clamp(Environment.ProcessorCount / 4, 1, 6);

    private readonly object _lock = new();
    private readonly Dictionary<TKey, Job> _jobs = new(128);
    private readonly Queue<Job> _queue = new(128);
    private int _threads;
    private int _making;
    private int _made;
    private long _started;
    private float _slowestMs;

    // Asked for and not made yet.
    public int Pending
    {
        get { lock (_lock) return _queue.Count + _making; }
    }

    public void Ask(TInfo info, in TKey key)
    {
        lock (_lock)
        {
            if (_jobs.ContainsKey(key)) return;
            var job = new Job(info, key);
            _jobs[key] = job;
            _queue.Enqueue(job);
            if (_threads >= MaxThreads) return;
            if (_threads++ == 0)
            {
                _made = 0;
                _slowestMs = 0f;
                _started = Stopwatch.GetTimestamp();
            }
        }
        new Thread(Work) { Name = "pipelines", IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
    }

    // The pipeline of key, which is the caller's from now on; false when it was never asked for.
    // waited: it wasn't ready, so the caller waited for it or made it itself.
    public bool Take(in TKey key, out nint pipeline, out bool waited)
    {
        pipeline = 0;
        waited = false;
        Job? job;
        // Spun for, not blocked on: a frame of play allocates nothing, and a contended lock would (its event).
        var spin = new SpinWait();
        while (true)
        {
            if (!Monitor.TryEnter(_lock))
            {
                spin.SpinOnce();
                continue;
            }
            try
            {
                if (!_jobs.TryGetValue(key, out job)) return false;
                waited |= job.State != State.Ready;
                // The maker's low priority is for what nobody waits for: on a busy machine it hardly
                // runs, and the frame waiting for it (the first decal's: 1.2 s) no more than it.
                if (job.State == State.Making && job.Maker is { Priority: ThreadPriority.BelowNormal } maker)
                    maker.Priority = ThreadPriority.AboveNormal;
                if (job.State != State.Making)
                {
                    _jobs.Remove(key);
                    pipeline = job.Pipeline;
                    if (job.State == State.Ready) return true;
                    job.State = State.Ready;        // still queued: made here, and passed over in the queue
                    break;
                }
            }
            finally { Monitor.Exit(_lock); }
            spin.SpinOnce();
        }
        pipeline = make(job.Info, job.Key);
        return true;
    }

    // Forgets what was asked for info (null: for all) and wasn't taken, once nothing is being made
    // of it: its shader or the device can go.
    public void Drop(TInfo? info, Action<nint> release)
    {
        lock (_lock)
        {
            foreach (var (key, job) in _jobs)
            {
                if (info != null && job.Info != info) continue;
                while (job.State == State.Making) Monitor.Wait(_lock);
                job.State = State.Ready;
                if (job.Pipeline != 0) release(job.Pipeline);
                _jobs.Remove(key);      // allowed while enumerating
            }
        }
    }

    private void Work()
    {
        while (true)
        {
            Job? job;
            lock (_lock)
            {
                do
                {
                    if (!_queue.TryDequeue(out job))
                    {
                        // Compiled, not taken from the graphics driver's own cache on disk.
                        if (--_threads == 0 && _slowestMs >= 20f)
                            Log.Info($"Pipelines: {_made} made ahead in {Stopwatch.GetElapsedTime(_started).TotalMilliseconds:0} ms, the slowest in {_slowestMs:0.0}");
                        return;
                    }
                } while (job.State != State.Queued);
                job.State = State.Making;
                job.Maker = Thread.CurrentThread;
                _making++;
            }
            nint pipeline = 0;
            var start = Stopwatch.GetTimestamp();
            try { pipeline = make(job.Info, job.Key); }
            catch (Exception e) { Log.Error($"pipeline: {e.Message}"); }
            lock (_lock)
            {
                job.Pipeline = pipeline;
                job.State = State.Ready;
                job.Maker = null;
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;     // a waiting frame may have raised it
                _making--;
                _made++;
                _slowestMs = Math.Max(_slowestMs, (float)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Monitor.PulseAll(_lock);
            }
        }
    }
}
