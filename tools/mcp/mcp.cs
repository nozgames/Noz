//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  mcp: stands between an MCP client and a server that may not be there yet (README.md). mcp.cmd compiles this file with the
//  compiler that every Windows has (C# 5), once. The client is answered at once, with what the server said the last time it
//  ran on this PC; the server is started when the game's submodules are checked out, started again whenever it ends, and what
//  it says it can is held against what the client was told: is it another list, the client hears so and asks again.
//
//      client  <- lines ->  this (Client, on the main thread)  <- lines ->  the server (Keep, on a thread of its own)
//
//  A server started from here finds NOZ_MCP=1 in its environment. One that ends with the exit code 75 has begun nothing of
//  what it did not answer: another one is started and gets it. So a server whose program is out of date ends itself.
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

static class Mcp
{
    const int Again = 75, Usage = 2;
    const string Ready = "wait_for_tools";              // the one tool there is while nobody knows the others

    static readonly TimeSpan
        FirstList = TimeSpan.FromSeconds(15),           // so long a client waits for a list that nobody on this PC knows yet
        Quiet = TimeSpan.FromSeconds(90),               // so long a call waits where nobody checks the submodule out
        Longest = TimeSpan.FromMinutes(10);             // and at the longest, whatever is under way
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

    sealed class Ask
    {
        public string Line, Id, Method, Tool, Token;
        public long Number;                             // the order they came in
        public DateTime Came = DateTime.UtcNow, Told = DateTime.UtcNow;
        public int Tries, Failed;                       // how often a server got it; how many did not start meanwhile
        public readonly List<string> Why = new List<string>();      // what it waited for
        public TimeSpan Waited { get { return DateTime.UtcNow - Came; } }
    }

    static string _name, _command, _program, _root;
    static readonly object Gate = new object(), Out = new object();
    static readonly List<Ask> Waiting = new List<Ask>();                                    // not sent yet
    static readonly Dictionary<string, Ask> Sent = new Dictionary<string, Ask>();           // by id, not answered yet
    static readonly Dictionary<string, string> Known = new Dictionary<string, string>(),    // method -> what the server answers: initialize, tools/list ..
        ToldClient = new Dictionary<string, string>();                                      // .. and what the client was answered
    static readonly HashSet<string> Reading = new HashSet<string>();                        // tools that change nothing
    static readonly List<string> Said = new List<string>();                                 // the last lines of the server's stderr
    static string _hello, _asked;                       // the client's initialize, and the version it asked for
    static string _what = "";                           // what is waited for
    static bool _nobody;                                // .. and nobody is at it
    static bool _up, _closing;
    static Process _process;                            // the server's, from its start to its end
    static BlockingCollection<string> _server;          // the lines on their way to it
    static long _number;

    static int Main()
    {
        try
        {
            var rest = Environment.CommandLine;
            Word(ref rest);
            _name = Word(ref rest);
            _command = rest.Trim();
            _program = Word(ref rest);
            if (_program.Length == 0) { Say("mcp <name> <program> <arguments>: README.md"); return Usage; }
            _root = Directory.GetCurrentDirectory();
            Recall();
            // UTF-8 with a mark at its beginning, and .NET would put that mark into every server's input.
            try { if (Console.InputEncoding.CodePage == 65001) Console.InputEncoding = Utf8; } catch (IOException) { }
            new Thread(Keep) { IsBackground = true }.Start();
            new Thread(Watch) { IsBackground = true }.Start();
            Client();
            return 0;
        }
        catch (Exception e) { Say(e.ToString()); return 125; }
    }

    static void Say(string text) { try { Console.Error.WriteLine("mcp " + _name + ": " + text); } catch (IOException) { } }

    static string Word(ref string line)
    {
        line = line.TrimStart();
        var end = 0;
        for (var inside = false; end < line.Length && (inside || !char.IsWhiteSpace(line[end])); end++) if (line[end] == '"') inside = !inside;
        var word = line.Substring(0, end).Replace("\"", "");
        line = line.Substring(end);
        return word;
    }

    // ---- the client ----

    static void Client()
    {
        using (var input = new StreamReader(Console.OpenStandardInput(), Utf8))
            for (string line; (line = input.ReadLine()) != null;)
                if (line.Trim().Length > 0) Take(line);
        // It has gone. What it still asked for is answered, if that is soon.
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10); Thread.Sleep(50))
            lock (Gate) if (Waiting.Count + Sent.Count == 0) break;
        lock (Gate)
        {
            _closing = true;
            if (_server == null) { End(); return; }     // it is being started, or built: nobody waits for that any more
            _server.CompleteAdding();
        }
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(5); Thread.Sleep(50))
            lock (Gate) if (_server == null) return;
        lock (Gate) End();
    }

    // A server that has not answered yet, with all it started: its build does not hear that the client has gone. (One that is up
    // ends itself, and may leave what it was asked to start.)
    static void End()
    {
        var process = _process;
        if (process == null || _up) return;
        try
        {
            using (var kill = Process.Start(new ProcessStartInfo("taskkill", "/t /f /pid " + process.Id) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })) kill.WaitForExit(5000);
        }
        catch (Exception) { }                           // it has ended by itself
    }

    static void Take(string line)
    {
        var message = Json.Top(line);
        string id, method, values;
        message.TryGetValue("id", out id);
        message.TryGetValue("params", out values);
        method = message.TryGetValue("method", out method) ? Json.Text(method) : null;
        lock (Gate)
        {
            if (method == null || id == null)
            {
                // An answer to the server, or a notification. What is cancelled before it was sent is not sent.
                if (method == "notifications/initialized") return;
                string which;
                if (method == "notifications/cancelled" && Json.Top(values).TryGetValue("requestId", out which) && Waiting.RemoveAll(a => a.Id == which) > 0) return;
                if (_up) Send(line);
                return;
            }
            if (method == "initialize")
            {
                _asked = Json.Get(values, "protocolVersion") ?? "\"2025-06-18\"";
                Answer(id, Hello());
                _hello = line;
                Monitor.PulseAll(Gate);
                return;
            }
            if (method == "ping") { Answer(id, "{}"); return; }
            var ask = new Ask { Line = line, Id = id, Method = method, Number = _number++ };
            if (method == "tools/call")
            {
                ask.Tool = Json.Text(Json.Get(values, "name") ?? "\"\"");
                ask.Token = Json.Get(Json.Get(values, "_meta"), "progressToken");
            }
            string known;
            if (IsList(method) && !_up && Json.Get(values, "cursor") == null && Known.TryGetValue(method, out known)) { Listed(method, known); Answer(id, known); return; }
            if (_up && ask.Tool != Ready) { Pass(ask); return; }
            Waiting.Add(ask);
            Monitor.PulseAll(Gate);
        }
    }

    static bool IsList(string method) { return method.EndsWith("/list", StringComparison.Ordinal); }

    // What the client was told last, to be held against what the server says.
    static void Listed(string method, string result) { ToldClient[method] = result; }

    static void Answer(string id, string result) { Write("{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":" + result + "}"); }

    static void AnswerText(string id, string text, bool wrong)
    {
        Answer(id, "{\"content\":[{\"type\":\"text\",\"text\":" + Json.Quote(text) + "}],\"isError\":" + (wrong ? "true" : "false") + "}");
    }

    static void Write(string line)
    {
        var bytes = Utf8.GetBytes(line + "\n");
        lock (Out)
        {
            if (_out == null) _out = Console.OpenStandardOutput();
            try { _out.Write(bytes, 0, bytes.Length); _out.Flush(); }
            catch (IOException) { End(); Environment.Exit(0); }     // nobody reads it any more
        }
    }
    static Stream _out;

    // As the server said it the last time, in the version the client speaks, and that the lists can change.
    static string Hello()
    {
        string known, asked;
        if (!Known.TryGetValue("initialize", out known))
            return "{\"protocolVersion\":" + _asked + ",\"capabilities\":{\"tools\":{\"listChanged\":true}},\"serverInfo\":{\"name\":" + Json.Quote(_name) + ",\"version\":\"0\"},\"instructions\":" +
                Json.Quote("The tools of `" + _name + "` are made ready for the first time on this PC. They appear by themselves; `" + Ready + "` waits for them.") + "}";
        var all = Json.Top(known);
        if (!Known.TryGetValue("asked", out asked) || asked != _asked) all["protocolVersion"] = _asked;
        string can;
        var able = Json.Top(all.TryGetValue("capabilities", out can) ? can : "{}");
        able["tools"] = "{\"listChanged\":true}";
        all["capabilities"] = Json.Object(able);
        return Json.Object(all);
    }

    // ---- who waits ----

    // Tells them what for, and no longer than makes sense.
    static void Watch()
    {
        for (; ; Thread.Sleep(250))
            lock (Gate)
            {
                foreach (var ask in Waiting.ToArray())
                {
                    if (_what.Length > 0 && !ask.Why.Contains(_what)) ask.Why.Add(_what);
                    if (ask.Token != null && DateTime.UtcNow - ask.Told > TimeSpan.FromSeconds(3))
                    {
                        ask.Told = DateTime.UtcNow;
                        Write("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":" + ask.Token + ",\"progress\":" + ((long)ask.Waited.TotalSeconds).ToString(CultureInfo.InvariantCulture) + ",\"message\":" + Json.Quote(_what) + "}}");
                    }
                    if (ask.Tool == Ready && _up && Known.ContainsKey("tools/list"))
                    {
                        Waiting.Remove(ask);
                        AnswerText(ask.Id, "They are there: " + string.Join(", ", Json.Items(Json.Get(Known["tools/list"], "tools")).Select(t => Json.Text(Json.Get(t, "name")))) + ". Where they are not listed, connect to `" + _name + "` again.", false);
                    }
                    else if (ask.Method == "tools/list" && ask.Waited > FirstList && !_up)
                    {
                        Waiting.Remove(ask);
                        var only = "{\"tools\":[{\"name\":\"" + Ready + "\",\"description\":" + Json.Quote("The tools of `" + _name + "` are being built for the first time on this PC. This waits until they are there; then they are listed.") + ",\"inputSchema\":{\"type\":\"object\",\"properties\":{}}}]}";
                        Listed(ask.Method, only);
                        Answer(ask.Id, only);
                    }
                    else if (ask.Failed >= 3) Refuse(ask, "`" + _name + "` does not start: " + _command + "\n" + Last());
                    else if (_nobody && ask.Waited > Quiet || ask.Waited > Longest) Refuse(ask, "`" + _name + "` is not ready after " + (int)ask.Waited.TotalSeconds + " s: " + _what + "\n" + Last());
                }
            }
    }

    static string Last() { lock (Said) return string.Join("\n", Said).Trim(); }

    static void Refuse(Ask ask, string why)
    {
        Waiting.Remove(ask);
        if (ask.Method == "tools/call") AnswerText(ask.Id, why.Trim(), true);
        else Write("{\"jsonrpc\":\"2.0\",\"id\":" + ask.Id + ",\"error\":{\"code\":-32603,\"message\":" + Json.Quote(why.Trim()) + "}}");
    }

    // Null: it can be started.
    static string Missing(out bool nobody)
    {
        nobody = false;
        var modules = Path.Combine(_root, ".gitmodules");
        if (File.Exists(modules))
            foreach (var line in File.ReadAllLines(modules))
            {
                var equals = line.IndexOf('=');
                if (equals < 0 || line.Substring(0, equals).Trim() != "path") continue;
                var path = line.Substring(equals + 1).Trim();
                var git = GitFolder(Path.Combine(_root, path));
                nobody = git == null;
                if (nobody) return path + " is not checked out: `git submodule update --init`, which a new worktree's setup does";
                // The index comes when all files are there; it has a lock while they change.
                var held = Path.Combine(git, "index.lock");
                if (!File.Exists(Path.Combine(git, "index")) || File.Exists(held) && DateTime.UtcNow - File.GetCreationTimeUtc(held) < Longest) return path + " is being checked out";
            }
        nobody = !File.Exists(Path.Combine(_root, _program)) && _program.IndexOfAny(new[] { '\\', '/' }) >= 0;
        return nobody ? "there is no " + _program : null;
    }

    static string GitFolder(string folder)
    {
        var git = Path.Combine(folder, ".git");
        if (Directory.Exists(git)) return git;
        try { return File.Exists(git) ? Path.GetFullPath(Path.Combine(folder, File.ReadAllText(git).Replace("gitdir:", "").Trim())) : null; }
        catch (IOException) { return null; }            // it is being written
    }

    // ---- the server ----

    static void Keep()
    {
        for (var failed = 0; ;)
        {
            string missing;
            bool nobody;
            while ((missing = Missing(out nobody)) != null)
            {
                lock (Gate) { _what = missing; _nobody = nobody; }
                Thread.Sleep(250);
            }
            lock (Gate) { _nobody = false; _what = "it is being started"; if (_closing) return; }
            var clock = Stopwatch.StartNew();
            var code = -1;
            var was = false;
            try { code = Serve(out was); }
            catch (Exception e) { lock (Said) Said.Add(e.Message); }
            lock (Gate)
            {
                _up = false;
                _server = null;
                if (_closing) return;
                foreach (var ask in Sent.Values.OrderByDescending(a => a.Number))
                {
                    // Nothing of it was begun, or it only reads: once more. Else nobody knows how far it came.
                    if (code == Again || ask.Tries < 2 && (ask.Tool == null || Reading.Contains(ask.Tool))) { Waiting.Insert(0, ask); continue; }
                    AnswerText(ask.Id, "`" + _name + "` ended (" + code + ") before it had answered this; it is started again. Look what was done before you ask for it once more.\n" + Last(), true);
                }
                Sent.Clear();
                if (code == Again && was) { failed = 0; continue; }
                Say("the server ended (" + code + "), started again");
                if (was && clock.Elapsed > TimeSpan.FromSeconds(30)) failed = 0;
                failed++;
                if (!was) foreach (var ask in Waiting) ask.Failed++;
                _what = "it did not start and is started again: " + Last();
                // Every time a little later; when it goes on so, only when somebody wants something.
                var until = DateTime.UtcNow.AddSeconds(failed == 1 ? 0.5 : Math.Min(2 * failed, 30));
                while (DateTime.UtcNow < until) Monitor.Wait(Gate, 250);
                while (failed > 6 && Waiting.Count == 0) Monitor.Wait(Gate);
            }
        }
    }

    // One server from its start to its end. was: it answered.
    static int Serve(out bool was)
    {
        was = false;
        lock (Said) Said.Clear();
        var start = new ProcessStartInfo("cmd.exe", "/d /s /c \"" + _command + "\"") { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardErrorEncoding = Utf8 };
        start.EnvironmentVariables["NOZ_MCP"] = "1";
        Process process;
        lock (Gate)
        {
            if (_closing) return 0;
            _process = process = Process.Start(start);
        }
        using (process)
        try
        {
            process.ErrorDataReceived += (_, e) => Heard(e.Data);
            process.BeginErrorReadLine();
            // By a thread of its own: a server that is busy and reads nothing holds up nobody here.
            var lines = new BlockingCollection<string>();
            var input = process.StandardInput.BaseStream;
            new Thread(() =>
            {
                try
                {
                    foreach (var line in lines.GetConsumingEnumerable())
                    {
                        var bytes = Utf8.GetBytes(line + "\n");
                        input.Write(bytes, 0, bytes.Length);
                        input.Flush();
                    }
                    input.Close();
                }
                catch (Exception e) { if (!(e is IOException || e is ObjectDisposedException)) throw; }     // it has ended: Keep sees to what was sent
            }) { IsBackground = true }.Start();
            lock (Gate)
            {
                _server = lines;
                while (_hello == null) Monitor.Wait(Gate);
                var hello = Json.Top(_hello);
                hello["id"] = "\"noz-initialize\"";
                Send(Json.Object(hello));
            }
            // One that never answers its first message is ended, with all it started.
            var answered = false;
            var limit = new Timer(_ =>
            {
                if (answered) return;
                Say("no answer to its first message in " + Longest.TotalMinutes + " minutes");
                lock (Gate) if (_process == process) End();
            }, null, Longest, Timeout.InfiniteTimeSpan);
            using (limit)
            using (var output = new StreamReader(process.StandardOutput.BaseStream, Utf8))
                for (string line; (line = output.ReadLine()) != null;)
                    if (line.TrimStart().StartsWith("{", StringComparison.Ordinal)) { Give(line); if (_up) was = answered = true; }
            process.WaitForExit();
            lines.CompleteAdding();
            return process.ExitCode;
        }
        finally { lock (Gate) _process = null; }
    }

    static void Heard(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (Said) { Said.Add(line); if (Said.Count > 12) Said.RemoveAt(0); }
        try { Console.Error.WriteLine(line); } catch (IOException) { }
        lock (Gate) if (!_up && !line.StartsWith("Time Elapsed", StringComparison.Ordinal)) _what = line.Trim();
    }

    // Under Gate, like all that follows.
    static void Send(string line) { if (!_server.IsAddingCompleted) _server.Add(line); }

    static void Pass(Ask ask)
    {
        ask.Tries++;
        Sent[ask.Id] = ask;
        Send(ask.Line);
    }

    static void Give(string line)
    {
        var message = Json.Top(line);
        string id, result;
        message.TryGetValue("id", out id);
        message.TryGetValue("result", out result);
        lock (Gate)
        {
            if (id == "\"noz-initialize\"")
            {
                if (result == null) { lock (Said) Said.Add(line); return; }
                Known["initialize"] = result;
                Known["asked"] = _asked;
                Send("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
                Relist();
                _up = true;
                foreach (var ask in Waiting.Where(a => a.Tool != Ready).ToArray()) { Waiting.Remove(ask); Pass(ask); }
                return;
            }
            if (id != null && id.StartsWith("\"noz-list ", StringComparison.Ordinal))
            {
                if (result != null) Compare(Json.Text(id).Substring(9), result);
                return;
            }
            Ask asked;
            if (id != null && !message.ContainsKey("method") && Sent.TryGetValue(id, out asked))
            {
                Sent.Remove(id);
                if (result != null && IsList(asked.Method) && Json.Get(result, "nextCursor") == null) { Listed(asked.Method, result); Known[asked.Method] = result; Remember(); }
                if (asked.Tool != null && asked.Waited > TimeSpan.FromSeconds(2) && asked.Why.Count > 0) line = Noted(line, asked);
            }
        }
        Write(line);
        if (!message.ContainsKey("id") && message.ContainsKey("method") && Json.Text(message["method"]).EndsWith("/list_changed", StringComparison.Ordinal)) lock (Gate) Relist();
    }

    // What it waited for, as a text of its own before the others.
    static string Noted(string line, Ask ask)
    {
        const string begin = "\"content\":[";
        var at = line.IndexOf(begin, StringComparison.Ordinal);
        if (at < 0) return line;
        at += begin.Length;
        var note = "{\"type\":\"text\",\"text\":" + Json.Quote("(this waited until `" + _name + "` was ready: " + string.Join("; ", ask.Why.Distinct().Take(4)) + ")") + "}";
        return line.Substring(0, at) + note + (line[at] == ']' ? "" : ",") + line.Substring(at);
    }

    // Asks the server for its lists: those the client may have been told of.
    static void Relist()
    {
        var can = Json.Top(Json.Get(Known["initialize"], "capabilities"));
        foreach (var what in new[] { "tools", "prompts", "resources" })
            if (can.ContainsKey(what)) Send("{\"jsonrpc\":\"2.0\",\"id\":\"noz-list " + what + "/list\",\"method\":\"" + what + "/list\"}");
    }

    static void Compare(string method, string result)
    {
        if (Json.Get(result, "nextCursor") != null) return;
        Known[method] = result;
        Remember();
        string told;
        if (!ToldClient.TryGetValue(method, out told) || told == result) return;
        ToldClient[method] = result;
        Write("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/" + method + "_changed\"}");
    }

    // ---- what it said the last time ----

    //      %LOCALAPPDATA%\noz\mcp\<name>-<of what>.txt         a line each: method, tab, the server's answer
    //
    //  of this worktree; the newest of all worktrees of this game; and of a server that lies in a submodule, and so is the
    //  same for every game that has it, the newest of any.

    static string[] Files()
    {
        var folder = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "noz", "mcp");
        var of = new List<string> { _root, Game() };
        var modules = Path.Combine(_root, ".gitmodules");
        var program = _program.Replace('\\', '/');
        if (program.StartsWith("./", StringComparison.Ordinal)) program = program.Substring(2);
        if (File.Exists(modules) && File.ReadAllLines(modules).Select(l => l.Split('=')).Any(l => l.Length == 2 && l[0].Trim() == "path" && program.StartsWith(l[1].Trim() + "/", StringComparison.OrdinalIgnoreCase))) of.Add(program);
        return of.Select(o => Path.Combine(folder, string.Concat(_name.Where(char.IsLetterOrDigit)) + "-" + Hash(o.ToLowerInvariant() + "|" + _command) + ".txt")).ToArray();
    }

    // The git folder that all worktrees of the game share.
    static string Game()
    {
        var git = GitFolder(_root);
        if (git == null) return _root;
        var common = Path.Combine(git, "commondir");
        return File.Exists(common) ? Path.GetFullPath(Path.Combine(git, File.ReadAllText(common).Trim())) : git;
    }

    static string Hash(string text)
    {
        using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(Utf8.GetBytes(text)).Take(8).Select(b => b.ToString("x2")));
    }

    static void Recall()
    {
        foreach (var file in Files())
            try
            {
                if (!File.Exists(file)) continue;
                foreach (var line in File.ReadAllLines(file, Utf8))
                {
                    var tab = line.IndexOf('\t');
                    if (tab > 0) Known[line.Substring(0, tab)] = line.Substring(tab + 1);
                }
                Readers();
                return;
            }
            catch (IOException) { }
    }

    static void Remember()
    {
        Readers();
        var text = string.Join("\n", Known.Select(k => k.Key + "\t" + k.Value)) + "\n";
        foreach (var file in Files())
            try
            {
                if (File.Exists(file) && File.ReadAllText(file, Utf8) == text) { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var making = file + "." + Guid.NewGuid().ToString("N").Substring(0, 8);
                File.WriteAllText(making, text, Utf8);
                File.Copy(making, file, true);
                File.Delete(making);
            }
            catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
        try
        {
            // Those of worktrees that are long gone.
            foreach (var old in Directory.GetFiles(Path.GetDirectoryName(Files()[0]), "*.txt*")) if (DateTime.UtcNow - File.GetLastWriteTimeUtc(old) > TimeSpan.FromDays(60)) File.Delete(old);
        }
        catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException)) throw; }
    }

    static void Readers()
    {
        Reading.Clear();
        string list;
        if (!Known.TryGetValue("tools/list", out list)) return;
        foreach (var tool in Json.Items(Json.Get(list, "tools"))) if (Json.Get(Json.Get(tool, "annotations"), "readOnlyHint") == "true") Reading.Add(Json.Text(Json.Get(tool, "name")));
    }
}

// As much of it as is needed: what lies in an object or a list, each piece as it was written. A picture's megabytes go by unread.
static class Json
{
    public static Dictionary<string, string> Top(string text)
    {
        var all = new Dictionary<string, string>();
        if (text == null) return all;
        var at = Skip(text, 0);
        if (at >= text.Length || text[at] != '{') return all;
        for (at = Skip(text, at + 1); at < text.Length && text[at] == '"';)
        {
            var end = End(text, at);
            var key = Text(text.Substring(at, end - at));
            at = Skip(text, end);
            if (at >= text.Length || text[at] != ':') break;
            at = Skip(text, at + 1);
            end = End(text, at);
            all[key] = text.Substring(at, end - at);
            at = Skip(text, end);
            if (at < text.Length && text[at] == ',') at = Skip(text, at + 1);
        }
        return all;
    }

    public static List<string> Items(string text)
    {
        var all = new List<string>();
        if (text == null || !text.StartsWith("[", StringComparison.Ordinal)) return all;
        for (var at = Skip(text, 1); at < text.Length && text[at] != ']';)
        {
            var end = End(text, at);
            all.Add(text.Substring(at, end - at));
            at = Skip(text, end);
            if (at < text.Length && text[at] == ',') at = Skip(text, at + 1);
        }
        return all;
    }

    public static string Get(string text, string key)
    {
        string value;
        return Top(text).TryGetValue(key, out value) && value != "null" ? value : null;
    }

    public static string Object(Dictionary<string, string> all) { return "{" + string.Join(",", all.Select(a => Quote(a.Key) + ":" + a.Value)) + "}"; }

    static int Skip(string text, int at) { while (at < text.Length && char.IsWhiteSpace(text[at])) at++; return at; }

    // Where the value that begins here ends.
    static int End(string text, int at)
    {
        for (var depth = 0; at < text.Length; at++)
        {
            var c = text[at];
            if (c == '"')
            {
                for (at++; at < text.Length && text[at] != '"'; at++) if (text[at] == '\\') at++;
                if (depth == 0) return Math.Min(at + 1, text.Length);
            }
            else if (c == '{' || c == '[') depth++;
            else if (c == '}' || c == ']')
            {
                if (depth == 0) return at;              // after a number or a word
                if (--depth == 0) return at + 1;
            }
            else if (depth == 0 && (c == ',' || char.IsWhiteSpace(c))) return at;
        }
        return text.Length;
    }

    public static string Text(string quoted)
    {
        if (quoted == null || quoted.Length < 2 || quoted[0] != '"') return quoted ?? "";
        var text = new StringBuilder();
        for (var i = 1; i < quoted.Length - 1; i++)
        {
            if (quoted[i] != '\\') { text.Append(quoted[i]); continue; }
            var c = quoted[++i];
            if (c == 'u' && i + 4 < quoted.Length) { text.Append((char)int.Parse(quoted.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; }
            else text.Append(c == 'n' ? '\n' : c == 't' ? '\t' : c == 'r' ? '\r' : c == 'b' ? '\b' : c == 'f' ? '\f' : c);
        }
        return text.ToString();
    }

    public static string Quote(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (var c in text)
            if (c == '"' || c == '\\') quoted.Append('\\').Append(c);
            else if (c < ' ') quoted.Append("\\u").Append(((int)c).ToString("x4"));
            else quoted.Append(c);
        return quoted.Append('"').ToString();
    }
}
