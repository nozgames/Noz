//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  turn: heavy work of every program and agent on this PC, one after the other (README.md). turn.cmd compiles this file with the
//  compiler that every Windows has (C# 5), once, and hands on its arguments as they were typed.
//
//  A job in the line is a file, %LOCALAPPDATA%\noz\turn\<ticket>.waiting.json or .running.json, which the system deletes when this
//  process ends, however it ends. Whoever is first (InOrder) waits for the places, which are mutexes: free again, too,
//  whatever happened to their owner. The program runs in a job object, so what it starts keeps its cores and priority, and ends
//  with it, with this process, or at the limit.
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32.SafeHandles;

static class Turn
{
    const int Usage = 2, TooLong = 124, Broken = 125, NotFound = 127;

    static readonly string Home = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? Path.GetTempPath(), "noz");
    static readonly string Line = Path.Combine(Home, "turn");
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    // This PC's own: turn.env.
    static string _name = "NoZTurn", _inside = "NOZ_TURN", _priority = "BelowNormal";
    static int _places, _cores, _shortCores;
    static double _shortMax = 5;     // a tool's test project with all it stands on, on two cores: ended half way it is built twice
    static int[] _all;              // the cores there are, for this process
    static double _max = 20;

    static int Main()
    {
        try
        {
            ReadSettings();
            return Run(Environment.CommandLine);
        }
        catch (Exception e)
        {
            Say(e.Message);
            return Broken;
        }
    }

    static void Say(string text) { Console.Error.WriteLine("turn: " + text); }

    static int Run(string line)
    {
        var at = 0;
        Word(line, ref at);
        string by = Environment.GetEnvironmentVariable("TURN_AS") ?? "";
        var small = false;
        var max = 0.0;
        while (true)
        {
            var from = at;
            var word = Word(line, ref at);
            if (word == "--where") { Console.WriteLine(typeof(Turn).Assembly.Location); return 0; }
            if (word == "--as") { by = Word(line, ref at) ?? ""; continue; }
            if (word == "--short") { small = true; continue; }
            if (word == "--max")
            {
                if (!double.TryParse(Word(line, ref at), NumberStyles.Float, CultureInfo.InvariantCulture, out max) || !(max > 0 && max < 10000)) { Say("--max takes minutes"); return Usage; }
                continue;
            }
            if (word == "status") return Status(Word(line, ref at) == "--json");
            if (word == "--") { from = at; word = Word(line, ref at); }
            else if (word != null && word.StartsWith("-")) { Say("no option " + word); return Usage; }
            if (string.IsNullOrEmpty(word))
            {
                Console.Error.WriteLine("turn [--as <name>] [--max <minutes, " + Number(_max) + ">] <program> <arguments>\nturn --short <program> <arguments>      " + Number(_shortMax) + " minutes at most, on a place of its own\nturn status [--json]");
                return Usage;
            }
            if (small && max > _shortMax) { Say("--short is " + Number(_shortMax) + " minutes at most"); return Usage; }
            _max = max > 0 ? max : small ? _shortMax : _max;
            return Work(small, word, line.Substring(from).Trim(), line.Substring(at).Trim(), by);
        }
    }

    // The next argument as every program reads it, and where it ends; null when there is none.
    static string Word(string line, ref int at)
    {
        while (at < line.Length && (line[at] == ' ' || line[at] == '\t')) at++;
        if (at == line.Length) return null;
        var word = new StringBuilder();
        var quoted = false;
        for (; at < line.Length && (quoted || line[at] != ' ' && line[at] != '\t'); at++)
            if (line[at] == '"') quoted = !quoted;
            else word.Append(line[at]);
        return word.ToString();
    }

    static void ReadSettings()
    {
        var file = Path.Combine(Home, "turn.env");
        var said = new Dictionary<string, string>();
        if (File.Exists(file))
            foreach (var line in File.ReadAllLines(file))
            {
                var m = Regex.Match(line, @"^([A-Z]+)=(.*\S)\s*$");
                if (m.Success) said[m.Groups[1].Value] = m.Groups[2].Value;
            }
        var mine = (ulong)Process.GetCurrentProcess().ProcessorAffinity.ToInt64();
        _all = Enumerable.Range(0, 64).Where(c => (mine >> c & 1) != 0).ToArray();
        var all = _all.Length;
        string value;
        if (said.TryGetValue("NAME", out value)) _name = value;
        if (said.TryGetValue("INSIDE", out value)) _inside = value;
        if (said.TryGetValue("PRIORITY", out value)) _priority = value;
        if (said.TryGetValue("MAX", out value)) _max = double.Parse(value, CultureInfo.InvariantCulture);
        if (said.TryGetValue("SHORTMAX", out value)) _shortMax = double.Parse(value, CultureInfo.InvariantCulture);
        // Half of the PC stays free: the other half is the short place's and what the places share.
        _places = said.TryGetValue("PLACES", out value) ? Math.Max(1, Math.Min(32, int.Parse(value))) : all >= 12 ? 2 : 1;
        _shortCores = said.TryGetValue("SHORTCORES", out value) ? Math.Max(1, int.Parse(value)) : all >= 24 ? 4 : all >= 12 ? 2 : 1;
        _cores = said.TryGetValue("CORES", out value) ? Math.Max(1, int.Parse(value)) : Math.Max(1, (all / 2 - _shortCores) / _places);
    }

    // ---- the line ----

    static int Work(bool small, string program, string whole, string rest, string by)
    {
        string path, command;
        if (!Find(program, whole, rest, out path, out command)) { Say("there is no " + program); return NotFound; }
        // In somebody's turn already: straight through.
        if (Set("NOZ_TURN") || Set(_inside))
        {
            var info = Start(path, command, 0);
            Native.ResumeThread(info.hThread);
            Native.WaitForSingleObject(info.hProcess, uint.MaxValue);
            return ExitCode(info.hProcess);
        }

        Directory.CreateDirectory(Line);
        var asked = DateTime.Now;
        var parent = Parent();
        var job = Describe(small, whole, by, asked);
        var ticket = 0;
        Entry entry = null;
        Alone(rounds =>
        {
            foreach (var old in Directory.GetFiles(Line, "*.tmp")) if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddMinutes(-1)) Delete(old);
            ticket = Math.Max(rounds.Ticket, rounds.All.Select(e => e.Ticket).DefaultIfEmpty().Max()) + 1;
            rounds.Ticket = ticket;
            job["ticket"] = ticket;
            job["round"] = rounds.Join(small, (string)job["project"], ticket);
            entry = new Entry(job, "waiting");
        });

        var names = small ? new[] { "short" } : Places();
        var places = names.Select(p => (WaitHandle)new Mutex(false, @"Global\" + _name + p)).Concat(new[] { parent }).ToArray();
        // Until nobody is before it, then for a place. That is one long wait, as scripts with the same mutexes and no files have theirs.
        var told = false;
        while (true)
        {
            var before = 0;
            Alone(rounds =>
            {
                Wait its;
                if (rounds.Waits.TryGetValue(ticket.ToString(), out its)) job["round"] = its.Round;
                before = InOrder(rounds.All, small).FindIndex(e => e.Ticket == ticket);
                if (before <= 0) rounds.Now[small ? 1 : 0] = (int)job["round"];      // who comes now is behind this one
            });
            if (before <= 0) break;
            if (!told) Say("waiting, " + before + " before this" + (small ? "" : " (turn status; what takes under " + Number(_shortMax) + " min: turn --short)"));
            told = true;
            if (parent.WaitOne(250)) return Broken;
        }
        var place = Any(places, told ? 0 : 50);
        if (place < 0)
        {
            if (!told) Say("waiting, next in the line");
            place = Any(places, Timeout.Infinite);
        }
        if (place == names.Length) return Broken;       // whoever asked is gone

        job["place"] = names[place];
        job["started"] = Time(DateTime.Now);
        Entry running = null;
        Alone(rounds =>
        {
            rounds.Waits.Remove(ticket.ToString());     // its round is used, however it ends
            running = new Entry(job, "running");
            entry.Close();
        });
        Say(string.Format(CultureInfo.InvariantCulture, "place {0} after {1:0} s, for {2} min at most", names[place], (DateTime.Now - asked).TotalSeconds, Number(_max)));
        try { return Job(path, command, small ? _places * _cores : place * _cores, small ? _shortCores : _cores, ticket, parent); }
        finally
        {
            running.Close();
            ((Mutex)places[place]).ReleaseMutex();
        }
    }

    static int Job(string path, string command, int first, int count, int ticket, WaitHandle parent)
    {
        Environment.SetEnvironmentVariable("NOZ_TURN", ticket.ToString());
        Environment.SetEnvironmentVariable(_inside, ticket.ToString());
        // A compiler or build server would outlive the turn: each build does without.
        Environment.SetEnvironmentVariable("UseSharedCompilation", "false");
        Environment.SetEnvironmentVariable("MSBUILDDISABLENODEREUSE", "1");

        ulong cores = 0;
        for (var c = first; c < first + count; c++) cores |= 1UL << _all[c % _all.Length];
        var limits = new Native.Limits { LimitFlags = 0x2000 | 0x10 | 0x20, Affinity = (UIntPtr)cores, PriorityClass = Priority() };      // kill on close, cores, priority
        var group = Native.CreateJobObject(IntPtr.Zero, null);
        if (!Native.SetInformationJobObject(group, 9, ref limits, Marshal.SizeOf(limits))) throw new Win32Exception();
        var info = Start(path, command, 0x4);       // suspended: it does nothing before it is in the group
        if (!Native.AssignProcessToJobObject(group, info.hProcess))
        {
            var why = new Win32Exception();
            Native.TerminateProcess(info.hProcess, Broken);
            throw why;
        }
        Native.ResumeThread(info.hThread);

        var ended = WaitHandle.WaitAny(new WaitHandle[] { new Held(info.hProcess), parent }, TimeSpan.FromMinutes(_max));
        var code = ended == 0 ? ExitCode(info.hProcess) : ended == 1 ? Broken : TooLong;
        if (ended == WaitHandle.WaitTimeout) Say("ended after " + Number(_max) + " min, the most a turn may take (--max). Split the work into several turns.");
        // What it left behind ends too, and only then the place is free.
        Native.TerminateJobObject(group, TooLong);
        for (var i = 0; i < 200; i++)
        {
            Native.Accounting left;
            if (!Native.QueryInformationJobObject(group, 1, out left, Marshal.SizeOf(typeof(Native.Accounting)), IntPtr.Zero) || left.ActiveProcesses == 0) break;
            Thread.Sleep(25);
        }
        return code;
    }

    static string[] Places() { return Enumerable.Range(0, _places).Select(p => p.ToString()).ToArray(); }

    // Who waits, the next one first: by rounds, and in a round as they came.
    static List<Seen> InOrder(List<Seen> all, bool small)
    {
        return all.Where(e => !e.Running && e.Short == small).OrderBy(e => (int)e.Job["round"]).ThenBy(e => e.Ticket).ToList();
    }

    // Every project folder has one job a round, so one with many leaves the others their turns; and as a job's round never
    // goes up and nobody joins one that is over, everybody's turn comes. Who is next stays next, whoever comes. The short place has rounds of its own.
    // A job that is ended before it had a place gives its round back: those of its folder behind it, and those that come, are a round sooner.
    sealed class Rounds
    {
        public int Ticket;                      // the last one
        public int[] Now = new int[2];          // the round that is on; [1]: of the short place
        public Dictionary<string, int> Last = new Dictionary<string, int>();       // a folder's last job is in this one

        [ScriptIgnore] public Dictionary<string, Wait> Waits;       // by ticket
        [ScriptIgnore] public List<Seen> All;                       // everybody in the line now

        public int Join(bool small, string project, int ticket)
        {
            var folder = (small ? "short " : "") + project.ToLowerInvariant();
            int last;
            var round = Math.Max(Now[small ? 1 : 0], Last.TryGetValue(folder, out last) ? last + 1 : 0);
            Last[folder] = round;
            Waits[ticket.ToString()] = new Wait { Folder = folder, Round = round };
            return round;
        }

        // Whoever has the door sees who is gone.
        public void GiveBack()
        {
            foreach (var gone in Waits.Where(w => !All.Any(e => e.Ticket.ToString() == w.Key)).OrderByDescending(w => w.Value.Round).ToArray())
            {
                var its = gone.Value;
                Waits.Remove(gone.Key);
                if (its.Round < Now[its.Folder.StartsWith("short ") ? 1 : 0]) continue;        // over: nobody joins it any more
                foreach (var behind in Waits.Values.Where(w => w.Folder == its.Folder && w.Round > its.Round)) behind.Round--;
                int last;
                if (Last.TryGetValue(its.Folder, out last) && last >= its.Round) Last[its.Folder] = last - 1;
            }
            Overlay(All, Waits);
        }
    }

    // A job that has had no place yet, and its round now: the one in its file is that it came with. They are in a file of their own, for the
    // turn.cs of an older worktree writes rounds.txt anew with what it knows.
    sealed class Wait { public string Folder; public int Round; }
    static string WaitsFile { get { return Path.Combine(Line, "waits.txt"); } }

    static Dictionary<string, Wait> ReadWaits()
    {
        try { return Json.Deserialize<Dictionary<string, Wait>>(File.ReadAllText(WaitsFile)) ?? new Dictionary<string, Wait>(); }
        catch (IOException) { } catch (UnauthorizedAccessException) { } catch (ArgumentException) { } catch (InvalidOperationException) { }
        return new Dictionary<string, Wait>();
    }

    static List<Seen> Overlay(List<Seen> all, Dictionary<string, Wait> waits)
    {
        Wait its;
        foreach (var seen in all) if (waits.TryGetValue(seen.Ticket.ToString(), out its)) seen.Job["round"] = its.Round;
        return all;
    }

    // Whole for whoever reads it.
    static void Write(string file, string text)
    {
        File.WriteAllText(file + ".tmp", text);
        Delete(file);
        File.Move(file + ".tmp", file);
    }

    // One turn at a time in here, with what they all know of the rounds.
    static void Alone(Action<Rounds> what)
    {
        using (var door = new Mutex(false, @"Global\" + _name + "Line"))
        {
            Take(door);
            try
            {
                var file = Path.Combine(Line, "rounds.txt");
                var was = "";
                Rounds rounds = null;
                try { was = File.ReadAllText(file); rounds = Json.Deserialize<Rounds>(was); }
                catch (IOException) { } catch (ArgumentException) { } catch (InvalidOperationException) { }
                rounds = rounds ?? new Rounds();
                rounds.Waits = ReadWaits();
                rounds.All = Entries();
                var waited = Json.Serialize(rounds.Waits);
                rounds.GiveBack();
                what(rounds);
                foreach (var over in rounds.Last.Where(l => l.Value < rounds.Now[l.Key.StartsWith("short ") ? 1 : 0]).Select(l => l.Key).ToArray()) rounds.Last.Remove(over);
                var now = Json.Serialize(rounds);
                if (now != was) Write(file, now);
                var waits = Json.Serialize(rounds.Waits);
                if (waits != waited) Write(WaitsFile, waits);
            }
            finally { door.ReleaseMutex(); }
        }
    }

    static bool Set(string variable) { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable(variable)); }

    static void Take(Mutex mutex) { try { mutex.WaitOne(); } catch (AbandonedMutexException) { } }

    static int Any(WaitHandle[] of, int time)
    {
        try { var got = WaitHandle.WaitAny(of, time); return got == WaitHandle.WaitTimeout ? -1 : got; }
        catch (AbandonedMutexException e) { return e.MutexIndex; }       // its owner was killed
    }

    static Dictionary<string, object> Describe(bool small, string command, string by, DateTime asked)
    {
        var folder = Environment.CurrentDirectory;
        var project = folder;
        for (var d = folder; d != null; d = Path.GetDirectoryName(d))
            if (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git"))) { project = d; break; }
        var session = "";
        foreach (var variable in new[] { "ORCA_AGENT_SESSION_ID", "CLAUDE_CODE_SESSION_ID", "CODEX_THREAD_ID" })
            if (session == "" && Set(variable)) session = variable + "=" + Environment.GetEnvironmentVariable(variable);
        var pid = Process.GetCurrentProcess().Id;
        return new Dictionary<string, object>
        {
            { "ticket", 0 }, { "round", 0 }, { "state", "" }, { "place", null }, { "short", small }, { "as", by }, { "session", session }, { "project", project }, { "folder", folder }, { "command", command },
            { "asked", Time(asked) }, { "started", null }, { "maxMinutes", _max }, { "pid", pid }, { "born", Born(pid).ToString() },
        };
    }

    static string Time(DateTime t) { return t.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture); }
    static string Number(double n) { return n.ToString("0.##", CultureInfo.InvariantCulture); }

    // One job's file. Whole from the first moment it has its name, and gone with this process.
    sealed class Entry
    {
        readonly SafeFileHandle _held;

        public Entry(Dictionary<string, object> job, string state)
        {
            job["state"] = state;
            var file = Path.Combine(Line, string.Format("{0:000000}.{1}.json", job["ticket"], state));
            var temp = Path.Combine(Line, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(temp, Json.Serialize(job));
            _held = Native.CreateFile(temp, 0x10000, 7, IntPtr.Zero, 3, 0x04000000, IntPtr.Zero);        // delete on close
            if (_held.IsInvalid) throw new Win32Exception();
            Delete(file);       // (one that a power cut left)
            File.Move(temp, file);
        }

        public void Close() { _held.Close(); }
    }

    sealed class Seen { public int Ticket; public bool Running, Short; public Dictionary<string, object> Job; }

    // Everybody in the line who is alive.
    static List<Seen> Entries()
    {
        var all = new Dictionary<int, Seen>();
        if (!Directory.Exists(Line)) return new List<Seen>();
        foreach (var file in Directory.GetFiles(Line, "*.json"))
        {
            Dictionary<string, object> job;
            try
            {
                using (var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                    job = Json.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
            }
            catch (IOException) { continue; }
            catch (UnauthorizedAccessException) { continue; }        // just deleted
            var born = Born((int)job["pid"]);
            if (born == 0 || born > 0 && born.ToString() != (string)job["born"]) { Delete(file); continue; }
            var seen = new Seen { Ticket = (int)job["ticket"], Running = (string)job["state"] == "running", Short = (bool)job["short"], Job = job };
            Seen other;
            if (!all.TryGetValue(seen.Ticket, out other) || seen.Running) all[seen.Ticket] = seen;       // both for a moment, as its turn begins
        }
        return all.Values.OrderBy(s => s.Ticket).ToList();
    }

    static void Delete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- status ----

    static int Status(bool json)
    {
        var all = Overlay(Entries(), ReadWaits());
        var places = new List<Dictionary<string, object>>();
        var text = new StringBuilder();
        var names = Places().Concat(new[] { "short" }).ToArray();
        foreach (var p in names)
        {
            var on = all.FirstOrDefault(e => e.Running && (string)e.Job["place"] == p);
            var free = on == null && Free(p);
            places.Add(new Dictionary<string, object> { { "place", p }, { "cores", p == "short" ? _shortCores : _cores }, { "free", free }, { "ticket", on == null ? null : (object)on.Ticket } });
            text.Append("place " + p + ": " + (on != null ? About(on, "started") : free ? "free" : "taken by a script that keeps no file here") + "\n");
        }
        // On a place this PC no longer has.
        foreach (var on in all.Where(e => e.Running && !names.Contains((string)e.Job["place"]))) text.Append("place " + on.Job["place"] + ": " + About(on, "started") + "\n");
        List<Seen> waiting = InOrder(all, false), small = InOrder(all, true);
        for (var i = 0; i < waiting.Count; i++) text.Append("waiting " + (i + 1) + ": " + About(waiting[i], "asked") + "\n");
        for (var i = 0; i < small.Count; i++) text.Append("waiting for short " + (i + 1) + ": " + About(small[i], "asked") + "\n");
        if (waiting.Count + small.Count > 1) text.Append("First come, first served; a folder's second job stands behind every other folder's first.\n");
        if (json)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine(Json.Serialize(new Dictionary<string, object>
            {
                { "places", places }, { "priority", _priority },
                { "running", all.Where(e => e.Running).Select(e => e.Job).ToArray() }, { "waiting", waiting.Concat(small).Select(e => e.Job).ToArray() },
            }));
        }
        else Console.Write(text);
        return 0;
    }

    static string About(Seen seen, string since)
    {
        var job = seen.Job;
        var time = DateTime.Parse((string)job[since], CultureInfo.InvariantCulture);
        var who = string.Join(", ", new[] { (string)job["as"], (string)job["session"] }.Where(w => w.Length > 0));
        return string.Format(CultureInfo.InvariantCulture, "#{0} since {1:HH:mm:ss} ({2:0.0} min{3})  {4}  {5}{6}", seen.Ticket, time, (DateTime.Now - time).TotalMinutes,
            seen.Running ? " of " + Number(Convert.ToDouble(job["maxMinutes"])) : "", job["project"], job["command"], who.Length > 0 ? "  [" + who + "]" : "");
    }

    static bool Free(string place)
    {
        using (var mutex = new Mutex(false, @"Global\" + _name + place))
        {
            try { if (!mutex.WaitOne(0)) return false; } catch (AbandonedMutexException) { }
            mutex.ReleaseMutex();
            return true;
        }
    }

    // ---- processes ----

    // The program's file, and the command line that starts it: what was typed, as it was typed.
    static bool Find(string program, string whole, string rest, out string path, out string command)
    {
        command = whole;
        path = null;
        var endings = (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';').Concat(new[] { ".ps1", ".sh" }).Where(e => e.Length > 0).ToArray();
        var named = program.IndexOfAny(new[] { '/', '\\', ':' }) >= 0;
        var folders = named ? new[] { "" } : new[] { "." }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')).ToArray();
        foreach (var folder in folders)
        {
            string file;
            try { file = Path.GetFullPath(Path.Combine(folder.Trim('"'), program)); } catch (ArgumentException) { continue; } catch (NotSupportedException) { continue; }
            path = Path.HasExtension(file) && File.Exists(file) ? file : endings.Select(e => file + e).FirstOrDefault(File.Exists) ?? (named && File.Exists(file) ? file : null);
            if (path != null) break;
        }
        if (path == null) return false;
        var ending = Path.GetExtension(path).ToLowerInvariant();
        if (ending == ".cmd" || ending == ".bat") return Through("cmd.exe", "/d /s /c \"\"" + path + "\" " + rest + "\"", ref path, out command);
        if (ending == ".ps1") return Through("pwsh.exe", "-NoProfile -File \"" + path + "\" " + rest, ref path, out command)
            || Through("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + path + "\" " + rest, ref path, out command);
        if (ending == ".sh" || IsScript(path)) return Through("bash.exe", "\"" + path.Replace('\\', '/') + "\" " + rest, ref path, out command);
        return true;
    }

    static bool IsScript(string path)
    {
        try { using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) return file.ReadByte() == '#' && file.ReadByte() == '!'; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    // Git's own bash, where only its git is in PATH: beside that git, or where Git is installed.
    static IEnumerable<string> GitBash(IEnumerable<string> folders)
    {
        return folders.Where(f => File.Exists(Path.Combine(f, "git.exe"))).SelectMany(f => new[] { Path.Combine(f, ".."), Path.Combine(f, @"..\..") })
            .Concat(new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 }.Select(f => Path.Combine(Environment.GetFolderPath(f), "Git")))
            .Concat(new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git") })
            .Select(f => Path.GetFullPath(Path.Combine(f, @"bin\bash.exe")));
    }

    static bool Through(string shell, string arguments, ref string path, out string command)
    {
        command = "\"" + shell + "\" " + arguments;
        // (The bash of Windows itself is another system's.)
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Select(f => f.Trim('"')).Where(f => f.Length > 0 && f.IndexOfAny(Path.GetInvalidPathChars()) < 0).ToArray();
        var file = folders.Select(f => Path.Combine(f, shell)).Concat(shell == "bash.exe" ? GitBash(folders) : new string[0])
            .FirstOrDefault(f => File.Exists(f) && !(shell == "bash.exe" && (f.IndexOf("system32", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("WindowsApps", StringComparison.OrdinalIgnoreCase) >= 0)));
        if (file != null) path = file;
        return file != null;
    }

    static Native.ProcessInformation Start(string path, string command, uint flags)
    {
        var startup = new Native.StartupInfo { dwFlags = 0x100, hStdInput = Native.GetStdHandle(-10), hStdOutput = Native.GetStdHandle(-11), hStdError = Native.GetStdHandle(-12) };
        startup.cb = Marshal.SizeOf(startup);
        Native.ProcessInformation info;
        if (!Native.CreateProcess(path, new StringBuilder(command, Math.Max(command.Length + 1, 32768)), IntPtr.Zero, IntPtr.Zero, true, flags, IntPtr.Zero, null, ref startup, out info))
            throw new Exception(path + ": " + new Win32Exception().Message);
        return info;
    }

    static uint Priority()
    {
        switch (_priority.ToLowerInvariant())
        {
            case "idle": return 0x40;
            case "belownormal": return 0x4000;
            case "normal": return 0x20;
            default: throw new Exception("turn.env: PRIORITY is Idle, BelowNormal or Normal");
        }
    }

    static int ExitCode(IntPtr process)
    {
        uint code;
        return Native.GetExitCodeProcess(process, out code) ? unchecked((int)code) : Broken;
    }

    // When a process began; 0: there is none, -1: it is another user's.
    static long Born(int pid)
    {
        var process = Native.OpenProcess(0x1000 | 0x100000, false, pid);
        if (process == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5 ? -1 : 0;
        try
        {
            long born, exit, kernel, user;
            if (Native.WaitForSingleObject(process, 0) == 0) return 0;       // ended, and somebody still holds it
            return Native.GetProcessTimes(process, out born, out exit, out kernel, out user) ? born : -1;
        }
        finally { Native.CloseHandle(process); }
    }

    // Whoever started this and waits for it: the shell of turn.cmd. Is it killed alone, nobody wants the turn any more.
    static WaitHandle Parent()
    {
        Native.BasicInformation about;
        int length;
        if (Native.NtQueryInformationProcess(Native.GetCurrentProcess(), 0, out about, Marshal.SizeOf(typeof(Native.BasicInformation)), out length) != 0) return new ManualResetEvent(false);
        var pid = (int)about.Parent;
        var born = Born(pid);
        var process = Native.OpenProcess(0x100000, false, pid);
        return process == IntPtr.Zero || born > Born(Process.GetCurrentProcess().Id) ? new ManualResetEvent(false) : (WaitHandle)new Held(process);
    }

    sealed class Held : WaitHandle { public Held(IntPtr process) { SafeWaitHandle = new SafeWaitHandle(process, false); } }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct StartupInfo
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [StructLayout(LayoutKind.Sequential)]
        public struct BasicInformation { public IntPtr ExitStatus, Peb, Affinity, Priority, Id, Parent; }

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        [StructLayout(LayoutKind.Sequential)]
        public struct Limits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
            public ulong Read, Write, Other, ReadBytes, WriteBytes, OtherBytes;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Accounting { public long User, Kernel, PeriodUser, PeriodKernel; public uint PageFaults, TotalProcesses, ActiveProcesses, TerminatedProcesses; }

        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcess(string path, StringBuilder command, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr environment, string folder, ref StartupInfo startup, out ProcessInformation info);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
        [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32", SetLastError = true)] public static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
        [DllImport("kernel32", SetLastError = true)] public static extern bool QueryInformationJobObject(IntPtr job, int kind, out Accounting count, int size, IntPtr got);
        [DllImport("kernel32", SetLastError = true)] public static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32", SetLastError = true)] public static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32", SetLastError = true)] public static extern bool TerminateProcess(IntPtr process, uint code);
        [DllImport("kernel32", SetLastError = true)] public static extern uint ResumeThread(IntPtr thread);
        [DllImport("kernel32", SetLastError = true)] public static extern uint WaitForSingleObject(IntPtr handle, uint time);
        [DllImport("kernel32", SetLastError = true)] public static extern bool GetExitCodeProcess(IntPtr process, out uint code);
        [DllImport("kernel32", SetLastError = true)] public static extern bool GetProcessTimes(IntPtr process, out long born, out long exit, out long kernel, out long user);
        [DllImport("kernel32", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32")] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32")] public static extern IntPtr GetStdHandle(int which);
        [DllImport("ntdll")] public static extern int NtQueryInformationProcess(IntPtr process, int kind, out BasicInformation about, int size, out int length);
    }
}
