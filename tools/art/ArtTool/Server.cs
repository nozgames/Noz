//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The running program: calls come in over a named pipe. Those that only read (Calls.Beside) are worked
//  out side by side, a few at a time, and their pictures are drawn on the thread that has the engine; every
//  other one has that thread to itself, and but for a save the program too. Which waits for which: Order. What an
//  edit's `then=` asks is worked out beside others when the edit is done. It runs from a copy (Away) and leaves no file of the game open between
//  calls, so that the game's folder can be removed while it runs; then it ends. How many cores its loops take is
//  limited where they are shared out (Share), never by a cap on the system's threads: what waits for all its parts
//  would stand for good. A call without an answer for long is told of and at last given up: Stalled.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Server
{
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    // One agent's calls leave the PC to the others: so many at once, and as many light ones, and this many threads that help all of them (Share).
    private const int Most = 3, Helpers = 5;

    private sealed record Job(JsonNode Request, Turn Turn, TaskCompletionSource Begun, TaskCompletionSource<JsonObject?> Done, Doing Doing)
    {
        private static int _last;
        public readonly int Number = Interlocked.Increment(ref _last);
        public readonly string Name = (string)Request["call"]!;
        public bool Beside => Turn == Turn.Reads;
        public bool Light => Beside && Calls.Light(Name);
        public bool Waits(Job before) => Order.Waits(Turn, Name, before.Turn, before.Name);
    }

    // home: where its build lies.
    public static int Run(string root, string home)
    {
        Away.Home = home;
        var work = Directory.CreateDirectory(Path.Combine(root, ".noz", "art")).FullName;
        var why = Path.Combine(work, "start.txt");
        NamedPipeServerStream first;
        try { first = Pipe(root, PipeOptions.FirstPipeInstance); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }    // another was quicker

        try
        {
            MeshConvert.Project.Fixed = MeshConvert.Project.Load(root);      // which it would look for from the working folder
            Share.Waits = what => Doing.For(what);
            Share.Helpers = Math.Min(Helpers, Math.Max(Environment.ProcessorCount / 2 - 1, 1));
            SixLabors.ImageSharp.Configuration.Default.MaxDegreeOfParallelism = 2;       // it shares out by itself
            Log.ConsoleOutput = false;
            Log.Path = Path.Combine(work, "log.txt");
            // The last one's words stay: how it ended is asked for when the next one runs already.
            if (File.Exists(Log.Path)) File.Move(Log.Path, Path.Combine(work, "log-before.txt"), overwrite: true);
            var (todo, waiting) = (new BlockingCollection<object>(), new List<Job>());
            using var studio = new Studio(new Game(root));
            OnDisk.Folder = new Library(studio.Game).Known;
            _ = Task.Run(() => Listen(root, studio, first, todo));
            // What the last ones asked for is on its way before it ends.
            Stalled.Watch(() => { Thread.Sleep(500); Process.GetCurrentProcess().Kill(); }, () => _ends = true);
            try { Work(studio, todo, waiting); }
            finally
            {
                // Who came too late is told by the pipe's end, before anything of his is begun: Front asks another one.
                todo.CompleteAdding();
                foreach (var late in waiting.Concat(todo.OfType<Job>())) late.Begun.SetCanceled();
            }
            if (Game.FindRoot(root) != root) Log.Path = null;
            return 0;
        }
        catch (Exception e)
        {
            Log.Error(e.ToString());
            File.WriteAllText(why, e.Message);
            return 1;
        }
    }

    // todo: the jobs that came in, and what the calls beside each other have for this thread (pictures, and that one is done).
    // waiting: the jobs taken from it that have not begun.
    private static void Work(Studio studio, BlockingCollection<object> todo, List<Job> waiting)
    {
        var (last, looked) = (DateTime.UtcNow, DateTime.UtcNow);
        var build = Path.Combine(Away.Home, "art.dll");
        var built = File.GetLastWriteTimeUtc(build);
        var (running, room) = (new List<Job>(), new Room(studio));      // of those beside this thread
        studio.Post = todo.Add;
        while (running.Count > 0 || waiting.Count > 0 || DateTime.UtcNow - last < Idle)
        {
            // The first that waits for none before it and has a place.
            var next = _ends ? null : waiting.Where((j, i) => (!j.Beside || running.Count(r => r.Light == j.Light) < Most) && !running.Exists(j.Waits) && !waiting[..i].Exists(j.Waits)).FirstOrDefault();
            if (next is { } job)
            {
                waiting.Remove(job);
                job.Begun.SetResult();
                if (job.Beside)
                {
                    Aside(job, () => Do(studio, job));
                    continue;
                }
                if (job.Name == "stop") { job.Done.TrySetResult(Front.Write(new Answer())); Log.Info("ended: `stop`"); Thread.Sleep(50); return; }
                // The rest of it only reads: from here on it is one of those.
                if (Do(studio, job) is { } rest) Aside(job with { Turn = Turn.Reads }, rest);
                last = DateTime.UtcNow;
                continue;
            }
            // The hidden window takes its messages meanwhile: one that doesn't holds up whoever tells every window something.
            if (todo.TryTake(out var one, 100))
            {
                if (one is Job came) waiting.Add(came);
                else ((Action)one)();
                continue;
            }
            studio.Idle();
            if (running.Count == 0) room.Between(last);
            if (running.Count > 0 || DateTime.UtcNow - looked < TimeSpan.FromSeconds(1)) continue;
            looked = DateTime.UtcNow;
            // Its game is gone, or its build is, or is another one: nobody can call it any more.
            if (Game.FindRoot(studio.Game.Root) != studio.Game.Root || File.GetLastWriteTimeUtc(build) != built) { Log.Info("ended: its game or its build is gone, or is another one"); return; }
        }
        Log.Info("ended: idle");

        void Aside(Job job, Action work)
        {
            running.Add(job);
            new Thread(() =>
            {
                try { work(); }
                finally { todo.Add(() => { running.Remove(job); last = DateTime.UtcNow; }); }
            }) { IsBackground = true }.Start();
        }
    }

    private static readonly Stalled Stalled = new();
    private static volatile bool _begun, _ends;

    // What is left of it to do beside others, which then has its answer; null: it is done.
    private static Action? Do(Studio studio, Job job)
    {
        Doing.Its = job.Doing;
        job.Doing.Begun = DateTime.UtcNow;
        var rest = (Action?)null;
        try { rest = Answered(studio, job); }
        finally { Doing.Its = null; if (rest == null) Stalled.End(job.Doing); }
        return rest == null ? null : () =>
        {
            Doing.Its = job.Doing;
            try { rest(); }
            finally { Doing.Its = null; Stalled.End(job.Doing); }
        };
    }

    private static Action? Answered(Studio studio, Job job)
    {
        var (begun, busy, stood, spent) = (DateTime.UtcNow, Process.GetCurrentProcess().TotalProcessorTime, (GC.GetTotalPauseDuration(), GC.CollectionCount(0), GC.CollectionCount(2)), Spent.Begin());
        var (call, args, from) = (job.Name, job.Request["args"]!.AsObject(), (string)job.Request["from"]!);
        var said = args.ToJsonString();
        var later = new List<(Call Call, JsonObject Values)>();
        var answer = Calls.Run(studio, call, args, from, later);
        if (later.Count == 0) { Ends(); return null; }
        return Spent.Carried(() => { Then.Run(studio, later, answer, from); Ends(); });

        void Ends()
        {
        // Once a start: whoever begins with the guide or the page of his work reads it there.
        if (!_begun && call is not ("guide" or "brief")) answer.Text = $"{answer.Text.TrimEnd()}\n{Runs.First}";
        _begun = true;
        Log.Info(FormattableString.Invariant($"{call} {said}: {(DateTime.UtcNow - begun).TotalMilliseconds:0} ms{(answer.Failed ? ", " + answer.Text : "")}"));
        // What a table of speed is made of (Spent.cs). The processor's is the program's, with all that ran beside it.
        var now = Process.GetCurrentProcess();
        Log.Info(FormattableString.Invariant($"spent {job.Number}: {call}; waited {(begun - job.Doing.Asked).TotalSeconds:0.00} s, took {(DateTime.UtcNow - begun).TotalSeconds:0.00} s, processor {(now.TotalProcessorTime - busy).TotalSeconds:0.0} s, all stood for the collector {(GC.GetTotalPauseDuration() - stood.Item1).TotalSeconds:0.0} s ({GC.CollectionCount(0) - stood.Item2}x, {GC.CollectionCount(2) - stood.Item3}x of all), memory {now.PrivateMemorySize64 >> 20} MB; {spent}"));
        answer.Text += Stalled.Others(job.Doing, DateTime.UtcNow);
        job.Done.TrySetResult(Front.Write(answer));
        }
    }

    private static NamedPipeServerStream Pipe(string root, PipeOptions options) =>
        new(Front.PipeName(root), PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, options | PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task Listen(string root, Studio studio, NamedPipeServerStream pipe, BlockingCollection<object> todo)
    {
        while (true)
        {
            NamedPipeServerStream? connected = pipe;
            try { await connected.WaitForConnectionAsync(); }
            catch (IOException) { connected.Dispose(); connected = null; }      // gone before it was taken
            pipe = Pipe(root, PipeOptions.None);        // the next one waits before this one is served
            if (connected != null) _ = Task.Run(() => Serve(studio, connected, todo));
        }
    }

    private static async Task Serve(Studio studio, NamedPipeServerStream pipe, BlockingCollection<object> todo)
    {
        try
        {
            using (pipe)
            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true))
            {
                if (await reader.ReadLineAsync() is not { } line) return;
                var request = JsonNode.Parse(line)!;
                var job = new Job(request, Order.Of(studio.Game, (string)request["call"]!, request["args"]!.AsObject(), (string)request["from"]!), new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously), new(Stalled.NameOf(request), DateTime.UtcNow));
                job.Doing.GiveUp = why => job.Done.TrySetResult(Front.Write(new Answer { Text = why, Failed = true, Code = Calls.CodeOf((string)request["call"]!) }));
                job.Doing.Again = () => job.Done.TrySetResult(null);
                var said = new ConcurrentQueue<string>();
                job.Doing.Tell = said.Enqueue;
                try
                {
                    if (_ends) return;
                    Stalled.Begin(job.Doing);
                    if (job.Turn == Turn.Free)
                    {
                        job.Begun.SetResult();
                        new Thread(() => Do(studio, job)) { IsBackground = true }.Start();
                    }
                    else todo.Add(job);
                    await Until(job.Begun.Task);
                    await job.Begun.Task;
                }
                catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { return; }      // it is ending
                await pipe.WriteAsync("begun\n"u8.ToArray());
                await Until(job.Done.Task);
                await pipe.WriteAsync(Encoding.UTF8.GetBytes((await job.Done.Task)?.ToJsonString() + "\n"));
                await pipe.FlushAsync();

                async Task Until(Task done)
                {
                    while (await Task.WhenAny(done, Task.Delay(1000)) != done)
                        while (said.TryDequeue(out var word)) { await pipe.WriteAsync(Encoding.UTF8.GetBytes(Front.Meanwhile + word + "\n")); await pipe.FlushAsync(); }
                }
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { Log.Warning($"a caller went away: {e.Message}"); }
    }
}
