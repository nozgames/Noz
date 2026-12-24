//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What workers hand back to the thread that owns the documents and the graphics: Post from any
//  thread, Run by that thread (the editor once a frame, a tool in its own loop). A headless import
//  posts nothing.
//

namespace NoZ.Editor;

public static class MainThread
{
    private static readonly Queue<Action> _queue = new();

    public static void Post(Action action)
    {
        lock (_queue)
            _queue.Enqueue(action);
    }

    // In order, within budgetMs (at least one): the load posts one per mesh, which would
    // otherwise all run in the first frame after it.
    public static void Run(double budgetMs)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            Action action;
            lock (_queue)
            {
                if (_queue.Count == 0) return;
                action = _queue.Dequeue();
            }
            var actionStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            action();
            if (StartupTimeline.Enabled)
                StartupTimeline.Detail("main-thread work", $"{action.Method.DeclaringType?.Name}.{action.Method.Name}", actionStarted);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= budgetMs)
                return;
        }
    }
}
