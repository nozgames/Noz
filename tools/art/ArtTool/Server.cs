//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The running program: calls come in over a named pipe and are done one after the other on the
//  thread that has the engine.
//

using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Art;

public static class Server
{
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    private sealed record Job(JsonNode Request, TaskCompletionSource<JsonObject> Done);

    public static int Run(string root)
    {
        var work = Directory.CreateDirectory(Path.Combine(root, ".noz", "art")).FullName;
        var why = Path.Combine(work, "start.txt");
        NamedPipeServerStream first;
        try { first = Pipe(root, PipeOptions.FirstPipeInstance); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }    // another was quicker

        try
        {
            Directory.SetCurrentDirectory(root);
            Log.ConsoleOutput = false;
            Log.Path = Path.Combine(work, "log.txt");
            var jobs = new BlockingCollection<Job>();
            _ = Task.Run(() => Listen(root, first, jobs));
            using var studio = new Studio(new Game(root));
            Work(studio, jobs);
            return 0;
        }
        catch (Exception e)
        {
            Log.Error(e.ToString());
            File.WriteAllText(why, e.Message);
            return 1;
        }
    }

    private static void Work(Studio studio, BlockingCollection<Job> jobs)
    {
        var last = DateTime.UtcNow;
        while (DateTime.UtcNow - last < Idle)
        {
            // The hidden window takes its messages meanwhile: one that doesn't holds up whoever tells every window something.
            if (!jobs.TryTake(out var job, 100)) { studio.Idle(); continue; }
            last = DateTime.UtcNow;
            var call = (string)job.Request["call"]!;
            if (call == "stop") { job.Done.SetResult(Front.Write(new Answer())); Thread.Sleep(50); return; }
            var answer = Calls.Run(studio, call, job.Request["args"]!.AsObject(), (string)job.Request["from"]!);
            Log.Info(FormattableString.Invariant($"{call} {job.Request["args"]!.ToJsonString()}: {(DateTime.UtcNow - last).TotalMilliseconds:0} ms{(answer.Failed ? ", " + answer.Text : "")}"));
            last = DateTime.UtcNow;
            job.Done.SetResult(Front.Write(answer));
        }
    }

    private static NamedPipeServerStream Pipe(string root, PipeOptions options) =>
        new(Front.PipeName(root), PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, options | PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task Listen(string root, NamedPipeServerStream pipe, BlockingCollection<Job> jobs)
    {
        while (true)
        {
            NamedPipeServerStream? connected = pipe;
            try { await connected.WaitForConnectionAsync(); }
            catch (IOException) { connected.Dispose(); connected = null; }      // gone before it was taken
            pipe = Pipe(root, PipeOptions.None);        // the next one waits before this one is served
            if (connected != null) _ = Task.Run(() => Serve(connected, jobs));
        }
    }

    private static async Task Serve(NamedPipeServerStream pipe, BlockingCollection<Job> jobs)
    {
        try
        {
            using (pipe)
            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), leaveOpen: true))
            {
                if (await reader.ReadLineAsync() is not { } line) return;
                var job = new Job(JsonNode.Parse(line)!, new(TaskCreationOptions.RunContinuationsAsynchronously));
                jobs.Add(job);
                await pipe.WriteAsync(Encoding.UTF8.GetBytes((await job.Done.Task).ToJsonString() + "\n"));
                await pipe.FlushAsync();
            }
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { Log.Warning($"a caller went away: {e.Message}"); }
    }
}
