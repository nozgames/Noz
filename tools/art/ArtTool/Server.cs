//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The running program: calls come in over a named pipe. Those that only read (Calls.Beside) are worked
//  out side by side, a few at a time, and their pictures are drawn on the thread that has the engine; every
//  other one has that thread and the program to itself. Each begins after all that came before it have: a
//  look after an edit shows the edit. It runs from a copy (Away) and leaves no file of the game open between
//  calls, so that the game's folder can be removed while it runs; then it ends.
//

using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Art;

public static class Server
{
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    // One agent's calls leave the PC to the others: so many at once, and this many threads at once that help all of them (more come slowly).
    private const int Most = 3, Helpers = 5;

    private sealed record Job(JsonNode Request, bool Beside, TaskCompletionSource Begun, TaskCompletionSource<JsonObject> Done);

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
            // No most: a PLINQ query begins only when each of its parts has a thread, and calls side by side stood for good for want of one.
            ThreadPool.SetMinThreads(Math.Min(Helpers, Environment.ProcessorCount), 1);
            Log.ConsoleOutput = false;
            Log.Path = Path.Combine(work, "log.txt");
            var (todo, waiting) = (new BlockingCollection<object>(), new Queue<Job>());
            using var studio = new Studio(new Game(root));
            _ = Task.Run(() => Listen(root, studio.Game, first, todo));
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
    private static void Work(Studio studio, BlockingCollection<object> todo, Queue<Job> waiting)
    {
        var (last, looked) = (DateTime.UtcNow, DateTime.UtcNow);
        var build = Path.Combine(Away.Home, "art.dll");
        var built = File.GetLastWriteTimeUtc(build);
        var running = 0;
        studio.Post = todo.Add;
        while (running > 0 || waiting.Count > 0 || DateTime.UtcNow - last < Idle)
        {
            if (waiting.TryPeek(out var job) && (job.Beside ? running < Most : running == 0))
            {
                waiting.Dequeue();
                job.Begun.SetResult();
                if (job.Beside)
                {
                    running++;
                    new Thread(() =>
                    {
                        try { Do(studio, job); }
                        finally { todo.Add(() => { running--; last = DateTime.UtcNow; }); }
                    }) { IsBackground = true }.Start();
                    continue;
                }
                if ((string)job.Request["call"]! == "stop") { job.Done.SetResult(Front.Write(new Answer())); Thread.Sleep(50); return; }
                Do(studio, job);
                last = DateTime.UtcNow;
                continue;
            }
            // The hidden window takes its messages meanwhile: one that doesn't holds up whoever tells every window something.
            if (todo.TryTake(out var one, 100))
            {
                if (one is Job came) waiting.Enqueue(came);
                else ((Action)one)();
                continue;
            }
            studio.Idle();
            if (running > 0 || DateTime.UtcNow - looked < TimeSpan.FromSeconds(1)) continue;
            looked = DateTime.UtcNow;
            // Its game is gone, or its build is, or is another one: nobody can call it any more.
            if (Game.FindRoot(studio.Game.Root) != studio.Game.Root || File.GetLastWriteTimeUtc(build) != built) return;
        }
    }

    private static void Do(Studio studio, Job job)
    {
        var begun = DateTime.UtcNow;
        var (call, args) = ((string)job.Request["call"]!, job.Request["args"]!.AsObject());
        var said = args.ToJsonString();
        var answer = Calls.Run(studio, call, args, (string)job.Request["from"]!);
        Log.Info(FormattableString.Invariant($"{call} {said}: {(DateTime.UtcNow - begun).TotalMilliseconds:0} ms{(answer.Failed ? ", " + answer.Text : "")}"));
        job.Done.SetResult(Front.Write(answer));
    }

    private static NamedPipeServerStream Pipe(string root, PipeOptions options) =>
        new(Front.PipeName(root), PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, options | PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task Listen(string root, Game game, NamedPipeServerStream pipe, BlockingCollection<object> todo)
    {
        while (true)
        {
            NamedPipeServerStream? connected = pipe;
            try { await connected.WaitForConnectionAsync(); }
            catch (IOException) { connected.Dispose(); connected = null; }      // gone before it was taken
            pipe = Pipe(root, PipeOptions.None);        // the next one waits before this one is served
            if (connected != null) _ = Task.Run(() => Serve(game, connected, todo));
        }
    }

    private static async Task Serve(Game game, NamedPipeServerStream pipe, BlockingCollection<object> todo)
    {
        try
        {
            using (pipe)
            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true))
            {
                if (await reader.ReadLineAsync() is not { } line) return;
                var request = JsonNode.Parse(line)!;
                var job = new Job(request, Calls.Beside(game, (string)request["call"]!, request["args"]!.AsObject(), (string)request["from"]!), new(TaskCreationOptions.RunContinuationsAsynchronously), new(TaskCreationOptions.RunContinuationsAsynchronously));
                try
                {
                    todo.Add(job);
                    await job.Begun.Task;
                }
                catch (Exception e) when (e is InvalidOperationException or OperationCanceledException) { return; }      // it is ending
                await pipe.WriteAsync("begun\n"u8.ToArray());
                await pipe.WriteAsync(Encoding.UTF8.GetBytes((await job.Done.Task).ToJsonString() + "\n"));
                await pipe.FlushAsync();
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { Log.Warning($"a caller went away: {e.Message}"); }
    }
}
