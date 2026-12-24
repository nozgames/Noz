//
//  serve: MeshConvert kept running, so a command costs its own work and not a process start.
//
//    MeshConvert serve --pipe <name> [--idle 900] [--build <text>]
//
//  listens on the named pipe \\.\pipe\<name>. A request is one JSON object on a line, the answer
//  one JSON object on a line with the same id (the game's diagnostics protocol):
//
//    {"id":1,"cmd":"run","args":{"argv":["rig","pose","x.mesh","--json","p.json"],"cwd":"/work/game"}}
//    {"id":1,"ok":true,"result":{"exit":0,"out":"[INFO] pose test ...\n","ms":84.2}}
//
//  run   any command line, exactly as a process of its own would run it (Program.Run): the same
//        exit code, and `out` is what it would have printed. `cwd` is the folder relative paths
//        are read against (the process stands there for the command only, and in the folder it
//        was started in between commands). An exception no command expects answers exit 70 with
//        the error and its stack in `out`: the process stays up.
//  ping  {"build","pid","runs","idleSeconds","loaded"}
//  quit  answers, then the process exits.
//
//  Commands run one at a time, in the order they arrive (several connections may be open). What
//  the commands keep between runs (Kept: a rigged mesh as loaded from its files) is dropped when
//  a file it was read from changes. The process exits after --idle seconds without a request.
//  --build is any text the starter wants back from ping (its build's date), to tell an old
//  process from the current build.
//

using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private static readonly object ServeLock = new();
    private static StringBuilder? _serveOut;

    private static int ServeCommand(string[] args)
    {
        var (positional, opts) = Parse(args);
        var pipe = Take(opts, "pipe");
        var idle = Num(opts, "idle", 900);
        var build = Take(opts, "build") ?? "";
        if (pipe == null || positional.Count > 0 || opts.Count > 0) throw new ArgumentException("serve --pipe <name> [--idle 900] [--build <text>]");

        Kept.Enabled = true;
        Log.Listener = (level, message) =>
        {
            lock (ServeLock) _serveOut?.Append('[').Append(level.ToString().ToUpperInvariant()).Append("] ").Append(message).Append('\n');
        };
        var gate = new SemaphoreSlim(1, 1);
        var last = Stopwatch.StartNew();
        var runs = 0;
        var busy = 0;
        using var quit = new CancellationTokenSource();
        Log.Info($"serve: pipe {pipe}, build {build}, pid {Environment.ProcessId}, idle {idle:0} s");

        async Task Connection(NamedPipeServerStream stream)
        {
            await using var _ = stream;
            var utf8 = new UTF8Encoding(false);
            using var reader = new StreamReader(stream, utf8, false, 4096, leaveOpen: true);
            await using var writer = new StreamWriter(stream, utf8, 4096, leaveOpen: true) { NewLine = "\n" };
            try
            {
                while (await reader.ReadLineAsync(quit.Token) is { } line)
                {
                    if (line.Length == 0) continue;
                    JsonObject? request = null;
                    try { request = JsonNode.Parse(line) as JsonObject; }
                    catch (System.Text.Json.JsonException) { }
                    var answer = new JsonObject { ["id"] = request?["id"]?.DeepClone() ?? 0 };
                    var cmd = request?["cmd"]?.ToString();
                    Interlocked.Increment(ref busy);
                    await gate.WaitAsync(quit.Token);
                    try
                    {
                        switch (cmd)
                        {
                            case "run":
                                answer["ok"] = true;
                                answer["result"] = ServeRun(request!["args"] as JsonObject);
                                runs++;
                                break;
                            case "ping":
                            case "quit":
                                answer["ok"] = true;
                                answer["result"] = new JsonObject
                                {
                                    ["build"] = build, ["pid"] = Environment.ProcessId, ["runs"] = runs,
                                    ["idleSeconds"] = Math.Round(last.Elapsed.TotalSeconds, 1), ["loaded"] = Kept.Describe(),
                                };
                                break;
                            default:
                                answer["ok"] = false;
                                answer["error"] = $"unknown cmd {cmd} (run, ping, quit)";
                                break;
                        }
                    }
                    finally
                    {
                        last.Restart();
                        gate.Release();
                        Interlocked.Decrement(ref busy);
                    }
                    await writer.WriteLineAsync(answer.ToJsonString());
                    await writer.FlushAsync();
                    if (cmd == "quit") quit.Cancel();
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException) { }
        }

        var watch = Task.Run(async () =>
        {
            while (!quit.IsCancellationRequested)
            {
                try { await Task.Delay(1000, quit.Token); }
                catch (OperationCanceledException) { return; }
                if (Volatile.Read(ref busy) == 0 && last.Elapsed.TotalSeconds > idle)
                {
                    Log.Info($"serve: no request for {idle:0} s, exiting");
                    quit.Cancel();
                }
            }
        });

        try
        {
            while (!quit.IsCancellationRequested)
            {
                var stream = new NamedPipeServerStream(pipe, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try { stream.WaitForConnectionAsync(quit.Token).GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { stream.Dispose(); break; }
                _ = Task.Run(() => Connection(stream));
            }
        }
        finally
        {
            quit.Cancel();
            Log.Listener = null;
        }
        return 0;
    }

    private static JsonObject ServeRun(JsonObject? args)
    {
        var argv = (args?["argv"] as JsonArray ?? []).Select(x => x?.ToString() ?? "").ToArray();
        var output = new StringBuilder();
        var sw = Stopwatch.StartNew();
        var home = Directory.GetCurrentDirectory();
        int code;
        lock (ServeLock) _serveOut = output;
        try
        {
            if (args?["cwd"]?.ToString() is { Length: > 0 } cwd) Directory.SetCurrentDirectory(cwd);
            if (argv.Length > 0 && argv[0] == "serve") throw new ArgumentException("serve inside serve");
            code = Run(argv);
        }
        catch (Exception e)
        {
            // What Run does not catch would have ended a process of its own; here it ends the command only.
            Log.Error($"{e.GetType().Name}: {e.Message}\n{e.StackTrace}");
            code = 70;
            Kept.Clear();
        }
        try { Directory.SetCurrentDirectory(home); }
        catch (IOException) { }
        // A command may have changed a kept value and written nothing, or failed half way through
        // changing it: Kept.Check finds that out. (A failed check exits 2 as an error does, so the
        // exit code says nothing here.)
        Kept.Check();
        string text;
        lock (ServeLock)
        {
            _serveOut = null;
            text = output.ToString();
        }
        return new JsonObject { ["exit"] = code, ["out"] = text, ["ms"] = Math.Round(sw.Elapsed.TotalMilliseconds, 1) };
    }
}

// What `serve` keeps between commands: a value made from files (a rigged mesh as loaded), handed
// out again while every file it was read from is unchanged (date and size) and made anew when one
// is not. Off in a process that runs one command, where it would only cost.
//
// A kept value is shared by the commands that ask for it, so none may change it. That is checked,
// not trusted: `print` is a value's fingerprint, taken when it is made and again after every
// command that was handed it; a value whose print moved is dropped, and so is everything after a
// command that failed. A command that changes what it loaded costs the next one a load, no more.
public static class Kept
{
    public static bool Enabled;
    private const int Most = 12;

    private sealed class Entry
    {
        public required object Value;
        public required (string Path, DateTime Time, long Length)[] Files;
        public required Func<object, string>? Print;
        public string Printed = "";
        public long Used;
        public bool Handed;
    }

    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
    private static long _clock;
    private static int _hits, _loads, _changed;

    private static (string, DateTime, long) Stamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? (path, info.LastWriteTimeUtc, info.Length) : (path, default, -1);
    }

    // `files`: every file the value is read from (one that does not exist counts: its appearing
    // drops the value); `more`: files only the made value knows it was read from.
    public static T Get<T>(string kind, IEnumerable<string> files, Func<T> make, Func<T, IEnumerable<string>>? more = null, Func<T, string>? print = null) where T : class
    {
        if (!Enabled) return make();
        var paths = files.Select(Path.GetFullPath).ToArray();
        var key = kind + "|" + paths[0];
        lock (Entries)
        {
            if (Entries.TryGetValue(key, out var entry) && entry.Files.All(f => Stamp(f.Path) == f))
            {
                entry.Used = ++_clock;
                entry.Handed = true;
                _hits++;
                return (T)entry.Value;
            }
        }
        var stamps = paths.Select(Stamp).ToList();
        var value = make();
        if (more != null) stamps.AddRange(more(value).Select(Path.GetFullPath).Select(Stamp));
        lock (Entries)
        {
            _loads++;
            Entries[key] = new Entry
            {
                Value = value, Files = stamps.ToArray(), Print = print == null ? null : o => print((T)o),
                Printed = print?.Invoke(value) ?? "", Used = ++_clock, Handed = true,
            };
            while (Entries.Count > Most) Entries.Remove(Entries.MinBy(e => e.Value.Used).Key);
        }
        return value;
    }

    // After a command: the values it was handed are still what they were, or are dropped.
    public static void Check()
    {
        lock (Entries)
            foreach (var (key, entry) in Entries.ToArray())
            {
                if (!entry.Handed) continue;
                entry.Handed = false;
                if (entry.Print == null || entry.Print(entry.Value) == entry.Printed) continue;
                Entries.Remove(key);
                _changed++;
            }
    }

    public static void Clear()
    {
        lock (Entries) Entries.Clear();
    }

    public static JsonObject Describe()
    {
        lock (Entries)
            return new JsonObject
            {
                ["hits"] = _hits, ["loads"] = _loads, ["droppedChanged"] = _changed,
                ["kept"] = new JsonArray(Entries.OrderByDescending(e => e.Value.Used).Select(e => (JsonNode)e.Key).ToArray()),
            };
    }

    // A rigged mesh as loaded: from the mesh, its recipe, its .meta (the template's name) and a
    // template given as a file. Its print covers what the commands read from it: weights, joints,
    // welded positions, bones, the recipe.
    // (Kept under the path as the command spelled it: a report echoes that spelling.)
    public static AutoRig.Rigged Rig(string path, Func<string, AutoRig.Rigged> load) =>
        Get("rig " + path, [path, AutoRig.AutoRigger.RecipePathFor(path), path + ".meta"], () => load(path),
            rig => rig.Recipe is { } recipe && File.Exists(recipe.Template) ? [recipe.Template] : [], Print);

    private static string Print(AutoRig.Rigged rig)
    {
        var hash = new HashCode();
        hash.Add(rig.W.Length);
        foreach (var weights in rig.W)
        {
            hash.Add(weights.Length);
            foreach (var (bone, w) in weights)
            {
                hash.Add(bone);
                hash.Add(w);
            }
        }
        foreach (var v in rig.Head) hash.Add(v);
        foreach (var v in rig.Tail) hash.Add(v);
        foreach (var v in rig.Mesh.P) hash.Add(v);
        foreach (var bone in rig.Bones)
        {
            hash.Add(bone.Name);
            hash.Add(bone.Head);
            hash.Add(bone.Rot);
            hash.Add(bone.Length);
        }
        hash.Add(rig.File.Text.Length);
        hash.Add(rig.File.Vertices.Count);
        hash.Add(rig.Recipe?.Write());
        return hash.ToHashCode().ToString();
    }
}
