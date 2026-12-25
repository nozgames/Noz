//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NoZ.Drive;

// UpToDate: nothing was run. Why: what made the build necessary. Code: null when it was ended at its time.
public sealed record Built(int? Code, bool UpToDate, string Why, double Seconds, string? Log);

// `dotnet build`, left out when nothing it reads has changed since its last success. Beside the build's output stands a
// stamp (artifacts/temp/drive-build/<name>-<hash>.json): what that build read and wrote (BuildRecorder.cs), each file by
// size, time and content, the SDK, the environment's variables that matter, and the arguments. Any difference builds, and
// so does whatever can't be told. Where MSBuild itself, which goes by "newer than", would miss the change, it is made to
// compile. One build of a checkout at a time: a call that finds another at work waits and then looks for itself.
public static class UpToDate
{
    // A file as it was looked at. Size -1: not there, -2: a folder, -3: not a file but what Mark is made of.
    public readonly record struct Seen(long Size, long Time, string Mark = "");

    public sealed class Stamp
    {
        public string Rules { get; set; } = "";
        public string Root { get; set; } = "";
        public string Key { get; set; } = "";
        public string Program { get; set; } = "";          // the dotnet that built
        public bool Good { get; set; }                     // the last build succeeded and nothing changed while it ran
        public string Bad { get; set; } = "";              // why not
        public bool Rebuild { get; set; }                  // the next one compiles everything
        public long Ended { get; set; }
        public BuildPlan Plan { get; set; } = new();
        public Dictionary<string, Seen> Inputs { get; set; } = new(BuildPlan.PathComparer);
        public Dictionary<string, Seen> Outputs { get; set; } = new(BuildPlan.PathComparer);
    }

    // Another program's rules may have looked at less.
    static string Rules => typeof(UpToDate).Module.ModuleVersionId.ToString("N");

    public static string FolderOf(string root) => Path.Combine(root, "artifacts", "temp", "drive-build");

    static string KeyOf(string root, string target, IEnumerable<string> args) => Path.GetRelativePath(root, target).Replace('\\', '/') + " " + string.Join(' ', args);

    public static string StampOf(string root, string target, IReadOnlyList<string> args) =>
        Path.Combine(FolderOf(root), $"{Path.GetFileNameWithoutExtension(target)}-{Hash(KeyOf(root, target, args))[..12]}.json");

    static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    // args: what makes this build another one than the same target's (-c Release, --runtime). line: who shares the lock;
    // the driver's own program stands in none behind the game's builds.
    public static async Task<Built> BuildAsync(string root, string target, IReadOnlyList<string> args, bool force, string log, TimeSpan timeout, CancellationToken ct, string line = "game")
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        target = Path.GetFullPath(target, root);
        var folder = FolderOf(root);
        Directory.CreateDirectory(folder);
        var sw = Stopwatch.StartNew();
        await using var turn = await LockAsync(Path.Combine(folder, line + ".lock"), timeout, ct);
        sw.Restart();

        var path = StampOf(root, target, args);
        var key = KeyOf(root, target, args);
        var dotnet = Resolve(Driver.DotnetExe());
        var (stamp, why, changed, before, rebuild) = Check(root, target, args, line);
        if (force) why ??= "asked for";
        if (why == null) return new(0, true, "", sw.Elapsed.TotalSeconds, null);

        // What was ended in the middle may have left half a file that looks new: whoever builds next, builds it all.
        var kind = args is ["-c", var c, ..] ? c : "";
        var unfinished = Path.Combine(folder, line + ".unfinished.json");
        var ended = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.Exists(unfinished) ? File.ReadAllText(unfinished) : "{}")!;
        var half = ended.Any(e => e.Key.StartsWith(kind + "|", StringComparison.Ordinal) && (e.Key == kind + "|" + key || !e.Value.Contains(key)));
        if (half) (rebuild, why) = (true, why + "; a build before it was cut off");
        ended[kind + "|" + key] = [];
        Write(unfinished, JsonSerializer.Serialize(ended));

        if (stamp != null && !rebuild) rebuild = !MakeStale(stamp, before!, changed);
        stamp ??= new Stamp { Rules = Rules, Root = root, Key = key };
        (stamp.Good, stamp.Bad, stamp.Rebuild) = (false, "the last build of it did not succeed", rebuild);
        Write(path, JsonSerializer.Serialize(stamp));
        var began = File.GetLastWriteTimeUtc(path).Ticks;       // by the clock of the files

        before?.MarkAll();

        // The recorder needs every file imported, also from MSBuild's other processes, which take it from the environment.
        Environment.SetEnvironmentVariable("MSBUILDLOGIMPORTS", "1");
        var plan = path + ".plan";
        File.Delete(plan);
        var words = new List<string> { "build", target };
        words.AddRange(args);
        words.AddRange(["-nologo", "-v:q", "-clp:NoSummary", "-nodeReuse:false"]);
        if (rebuild) words.Add("--no-incremental");
        var recorder = $"-logger:{nameof(NoZ)}.{nameof(Drive)}.{nameof(BuildRecorder)},{typeof(UpToDate).Assembly.Location};{plan}";
        var code = await Launcher.RunAsync(dotnet, [.. words, recorder], root, log, timeout, ct);
        // An MSBuild that can't load it builds without: then nothing is left out.
        if (code > 0 && !File.Exists(plan) && Driver.ReadAll(log).Contains(nameof(BuildRecorder), StringComparison.Ordinal))
            code = await Launcher.RunAsync(dotnet, words, root, log, timeout, ct);
        var seconds = sw.Elapsed.TotalSeconds;
        if (code == null) return new(null, false, why, seconds, log);

        if (code == 0)
        {
            foreach (var others in ended.Values) if (rebuild && !others.Contains(key)) others.Add(key);
            ended.Remove(kind + "|" + key);
        }
        else if (!half) ended.Remove(kind + "|" + key);
        Write(unfinished, JsonSerializer.Serialize(ended));

        BuildPlan? read = null;
        if (File.Exists(plan)) read = Ordered(JsonSerializer.Deserialize<BuildPlan>(File.ReadAllText(plan))!);
        File.Delete(plan);
        if (read == null || code != 0 && read.Projects.Count == 0)
        {
            if (code == 0) stamp.Bad = "that build left no list of what it read";
            stamp.Rebuild = rebuild && code != 0;
            Write(path, JsonSerializer.Serialize(stamp));
            return new(code, false, why, seconds, log);
        }
        var after = Look.At(read);
        after.MarkAll();
        // Changed while it ran, before or after the build read it: nobody knows. It would also look older than what was made of it.
        var during = after.Inputs.Where(i => i.Value.Size >= -2 && i.Value.Time >= began && !IsMade(read, i.Key)).Select(i => i.Key).ToList();
        if (before != null)
            during.AddRange(before.Inputs.Where(i => !IsMade(read, i.Key) && after.Inputs.TryGetValue(i.Key, out var now) && now != i.Value).Select(i => i.Key).Except(during));
        during.AddRange(after.Folders.Where(f => f.Value >= began).Select(f => f.Key));
        stamp.Plan = read;
        stamp.Program = dotnet;
        stamp.Inputs = after.Inputs;
        stamp.Outputs = after.Outputs;
        stamp.Good = code == 0 && during.Count == 0 && read.CantTell == null;
        stamp.Rebuild = rebuild && code != 0;
        if (during.Count > 0)
        {
            if (code == 0) stamp.Bad = Say(root, during) + " while the last build ran";
            Forget(read, during.SelectMany(d => after.Owners.GetValueOrDefault(d) ?? []));
        }
        else if (code == 0 && read.CantTell != null) stamp.Bad = "always: " + read.CantTell;
        stamp.Ended = DateTime.UtcNow.Ticks;
        Write(path, JsonSerializer.Serialize(stamp));
        // What two targets both make, the last to build it made: no stranger's work to the other.
        var all = ReadTable(Path.Combine(folder, line + ".outputs.json"));
        foreach (var (made, now) in after.Outputs) all[made] = now;
        Write(Path.Combine(folder, line + ".outputs.json"), JsonSerializer.Serialize(all));
        return new(code, false, why, seconds, log);
    }

    // Why this target would be built now. Null: it would be left out.
    public static string? Why(string root, string target, IReadOnlyList<string> args, string line = "game") =>
        Check(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Path.GetFullPath(target, root), args, line).Why;

    static (Stamp? Stamp, string? Why, List<string> Changed, Look? Before, bool Rebuild) Check(string root, string target, IReadOnlyList<string> args, string line)
    {
        var path = StampOf(root, target, args);
        var key = KeyOf(root, target, args);
        var dotnet = Resolve(Driver.DotnetExe());
        var stamp = Read(path);
        string? why = null;
        if (stamp == null || stamp.Rules != Rules || stamp.Key != key || !BuildPlan.PathComparer.Equals(stamp.Root, root)) (stamp, why) = (null, "no build of it on record");
        var changed = new List<string>();
        Look? before = null;
        var rebuild = stamp?.Rebuild == true;
        if (stamp != null)
        {
            if (!stamp.Good) why = stamp.Bad;
            else if (stamp.Program != dotnet) (why, rebuild) = ("another dotnet", true);
            before = Look.At(stamp.Plan);
            changed = Differences(stamp.Inputs, before.Inputs, before.Mark);
            var made = Differences(stamp.Outputs, before.Outputs, null);
            why ??= changed.Count > 0 ? Say(root, changed) : made.Count > 0 ? Say(root, made) + " (the build's output)" : null;
            // Made neither here nor from other sources: by a build with other words, or in another checkout. A missing one is only copied again.
            var ours = ReadTable(Path.Combine(FolderOf(root), line + ".outputs.json"));
            if (changed.Count == 0 && made.Exists(m => before.Outputs[m] is { Size: >= 0 } now && ours.GetValueOrDefault(m) != now)) rebuild = true;
        }
        return (stamp, why, changed, before, rebuild);
    }

    // Written by the build itself, though it is also read by one: the packages' .props in obj.
    static bool IsMade(BuildPlan plan, string path) => plan.OutputFolders.Any(f => BuildPlan.Under(path, f));

    static string Say(string root, List<string> paths)
    {
        var first = BuildPlan.Under(paths[0], root) ? Path.GetRelativePath(root, paths[0]) : paths[0];
        return $"{first}{(paths.Count > 1 ? $" and {paths.Count - 1} more" : "")} changed";
    }

    // The paths that are not as they were: names, sizes and times first, the contents only when those are all the same.
    static List<string> Differences(Dictionary<string, Seen> was, Dictionary<string, Seen> now, Action<Dictionary<string, Seen>>? mark)
    {
        var list = new List<string>();
        foreach (var (path, w) in was)
            if (!now.TryGetValue(path, out var n) || n.Size != w.Size || n.Time != w.Time || n.Size == -3 && n.Mark != w.Mark) list.Add(path);
        foreach (var path in now.Keys) if (!was.ContainsKey(path)) list.Add(path);
        if (list.Count > 0 || mark == null) return list;
        mark(now);
        foreach (var (path, w) in was) if (now[path].Mark != w.Mark) list.Add(path);
        return list;
    }

    // MSBuild compiles again what is older than something it reads, and when the list of a project's .cs files is another
    // one. The rest is made to happen here: another file with an old time under the same name builds all (false); one that
    // went, or came with an old time, its own projects.
    static bool MakeStale(Stamp stamp, Look now, List<string> changed)
    {
        var projects = new HashSet<int>();
        foreach (var path in changed)
        {
            var is_ = now.Inputs.GetValueOrDefault(path, new Seen(-1, 0));
            var was = stamp.Inputs.GetValueOrDefault(path, new Seen(-1, 0));
            if (is_.Size >= 0 && is_.Time > stamp.Ended) continue;
            if (is_.Size >= 0 && was.Size >= 0 || is_.Size == -3) return false;
            if (path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            var owners = now.Owners.GetValueOrDefault(path) ?? OwnersOf(stamp.Plan, path);
            if (owners.Count == 0) return false;
            projects.UnionWith(owners);
        }
        Forget(stamp.Plan, projects);
        return true;
    }

    static List<int> OwnersOf(BuildPlan plan, string path)
    {
        var owners = new List<int>(plan.Files.GetValueOrDefault(path) ?? []);
        for (var i = 0; i < plan.Projects.Count; i++) if (BuildPlan.Under(path, plan.Projects[i].Folder)) owners.Add(i);
        foreach (var g in plan.Globs) if (BuildPlan.Under(path, g.Root)) owners.Add(g.Owner);
        return owners;
    }

    static void Forget(BuildPlan plan, IEnumerable<int> projects)
    {
        foreach (var p in projects.Distinct())
            if (Directory.Exists(Path.GetDirectoryName(plan.Projects[p].Cache))) File.Delete(plan.Projects[p].Cache);
    }

    static Stamp? Read(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<Stamp>(File.ReadAllText(path)) is { } s ? Ordered(s) : null : null; }
        catch (Exception e) when (e is JsonException or IOException) { return null; }
    }

    static Dictionary<string, Seen> ReadTable(string path)
    {
        try { return new(File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, Seen>>(File.ReadAllText(path))! : [], BuildPlan.PathComparer); }
        catch (Exception e) when (e is JsonException or IOException) { return new(BuildPlan.PathComparer); }
    }

    // (JSON gives the tables back with a comparer of its own.)
    static Stamp Ordered(Stamp s)
    {
        s.Inputs = new(s.Inputs, BuildPlan.PathComparer);
        s.Outputs = new(s.Outputs, BuildPlan.PathComparer);
        Ordered(s.Plan);
        return s;
    }

    static BuildPlan Ordered(BuildPlan p)
    {
        p.Files = new(p.Files, BuildPlan.PathComparer);
        p.OutputFolders = new(p.OutputFolders, BuildPlan.PathComparer);
        return p;
    }

    static void Write(string path, string text)
    {
        File.WriteAllText(path + ".new", text);
        for (var tries = 0; ; tries++)
        {
            try { File.Move(path + ".new", path, overwrite: true); return; }
            // Somebody reads it just now (a scanner, a call that only asks).
            catch (Exception e) when (tries < 50 && e is (IOException or UnauthorizedAccessException)) { Thread.Sleep(20); }
        }
    }

    static string Resolve(string exe)
    {
        if (Path.IsPathRooted(exe)) return Path.GetFullPath(exe);
        var name = OperatingSystem.IsWindows() ? exe + ".exe" : exe;
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            if (File.Exists(Path.Combine(folder.Trim('"'), name))) return Path.GetFullPath(Path.Combine(folder.Trim('"'), name));
        return exe;
    }

    static async Task<FileStream> LockAsync(string path, TimeSpan timeout, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (sw.Elapsed > timeout) throw new ToolException($"Another build of this checkout has been going on for {timeout.TotalMinutes:0} min ({path} is held): {e.Message}");
            }
            await Task.Delay(100, ct);
        }
    }

    // Everything a plan names, as it is now.
    public sealed class Look
    {
        public Dictionary<string, Seen> Inputs { get; } = new(BuildPlan.PathComparer);
        public Dictionary<string, Seen> Outputs { get; } = new(BuildPlan.PathComparer);
        public Dictionary<string, List<int>> Owners { get; } = new(BuildPlan.PathComparer);
        public Dictionary<string, long> Folders { get; } = new(BuildPlan.PathComparer);     // walked, and when their list last changed

        BuildPlan _plan = null!;

        public static Look At(BuildPlan plan)
        {
            var look = new Look { _plan = plan };
            for (var i = 0; i < plan.Projects.Count; i++)
            {
                var p = plan.Projects[i];
                look.Walk(p.Folder, i, p.All ? null : new Regex("^(" + BuildPlan.UnnamedPattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), whole: false);
            }
            foreach (var g in plan.Globs) look.Walk(g.Root, g.Owner, new Regex("^" + g.Pattern + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), whole: true);
            foreach (var (path, owners) in plan.Files)
            {
                if (!look.Inputs.ContainsKey(path)) look.Inputs[path] = SeenAt(path);
                foreach (var o in owners) look.Own(path, o);
            }
            foreach (var folder in plan.Listings)
                look.Inputs[folder] = new(-3, 0, Directory.Exists(folder) ? Hash(string.Join('\n', Directory.GetFileSystemEntries(folder).Order(StringComparer.Ordinal))) : "");
            // Of a variable only a mark: it may be a secret.
            foreach (var name in plan.Variables)
                look.Inputs["the variable " + name] = new(-3, 0, Environment.GetEnvironmentVariable(name) is { } value ? Hash(value) : "");
            foreach (var path in plan.Outputs) look.Outputs[path] = SeenAt(path);
            foreach (var path in plan.Kept)
                if (!look.Outputs.ContainsKey(path)) look.Outputs[path] = new(File.Exists(path) ? 0 : -1, 0);
            return look;
        }

        void Own(string path, int owner)
        {
            if (!Owners.TryGetValue(path, out var list)) Owners[path] = list = [];
            if (!list.Contains(owner)) list.Add(owner);
        }

        static Seen SeenAt(string path)
        {
            var f = new FileInfo(path);
            if (f.Exists)
            {
                if (f.LinkTarget != null && f.ResolveLinkTarget(true) is FileInfo { Exists: true } real) f = real;
                return new(f.Length, f.LastWriteTimeUtc.Ticks);
            }
            return new(Directory.Exists(path) ? -2 : -1, 0);
        }

        readonly record struct Entry(string Path, bool Folder, bool Link, long Size, long Time);

        readonly Dictionary<string, List<Entry>> _read = new(BuildPlan.PathComparer);

        List<Entry> List(string folder)
        {
            if (_read.TryGetValue(folder, out var list)) return list;
            if (!Directory.Exists(folder)) return _read[folder] = [];
            Folders[folder] = Directory.GetLastWriteTimeUtc(folder).Ticks;
            return _read[folder] = [.. new FileSystemEnumerable<Entry>(folder,
                (ref FileSystemEntry e) => new(e.ToFullPath(), e.IsDirectory, (e.Attributes & FileAttributes.ReparsePoint) != 0, e.IsDirectory ? 0 : e.Length, e.LastWriteTimeUtc.UtcTicks),
                new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })];
        }

        // whole: a wildcard of the project's own goes into every folder but the outputs'; a project's folder has its bin,
        // obj and hidden ones left out, as the SDK does.
        void Walk(string root, int owner, Regex? names, bool whole)
        {
            var folders = new Stack<string>();
            folders.Push(root);
            while (folders.TryPop(out var folder))
                foreach (var e in List(folder))
                {
                    var name = Path.GetFileName(e.Path);
                    if (e.Folder)
                    {
                        if (name == ".git" || _plan.OutputFolders.Contains(e.Path)) continue;
                        if (!whole && (name.StartsWith('.') || name.Equals("bin", StringComparison.OrdinalIgnoreCase) || name.Equals("obj", StringComparison.OrdinalIgnoreCase))) continue;
                        if (e.Link && Directory.ResolveLinkTarget(e.Path, true) is { } to && (BuildPlan.Under(folder, to.FullName) || BuildPlan.PathComparer.Equals(folder, to.FullName))) continue;
                        folders.Push(e.Path);
                        continue;
                    }
                    if (names != null && !names.IsMatch(whole ? Path.GetRelativePath(root, e.Path).Replace('\\', '/') : name)) continue;
                    if (!Inputs.ContainsKey(e.Path)) Inputs[e.Path] = e.Link ? SeenAt(e.Path) : new(e.Size, e.Time);
                    Own(e.Path, owner);
                }
        }

        public void MarkAll() => Mark(Inputs);

        // Size and time can lie: a copy that keeps the time, a tool that puts it back, two saves in one tick of the clock.
        public void Mark(Dictionary<string, Seen> files)
        {
            var marks = new ConcurrentDictionary<string, string>();
            Parallel.ForEach(files.Where(f => f.Value.Size >= 0 && f.Value.Mark.Length == 0).Select(f => f.Key).ToList(), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) },
                path => marks[path] = MarkOf(path));
            foreach (var (path, mark) in marks) files[path] = files[path] with { Mark = mark };
        }

        // The content of a file up to 64 KB, which code is; of a larger one eight pieces spread over it, its ends among them.
        public static string MarkOf(string path)
        {
            const int Piece = 8 * 1024, Pieces = 8;
            try
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var size = RandomAccess.GetLength(file);
                var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(Piece * Pieces);
                var count = 0;
                if (size <= Piece * Pieces) count = Fill(file, buffer.AsSpan(0, (int)size), 0);
                else for (var i = 0; i < Pieces; i++) count += Fill(file, buffer.AsSpan(count, Piece), (size - Piece) * i / (Pieces - 1));
                var mark = Convert.ToHexString(SHA256.HashData(buffer.AsSpan(0, count)).AsSpan(0, 12));
                System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
                return mark;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "can't be read"; }
        }

        static int Fill(Microsoft.Win32.SafeHandles.SafeFileHandle file, Span<byte> into, long at)
        {
            var n = 0;
            while (n < into.Length && RandomAccess.Read(file, into[n..], at + n) is > 0 and var read) n += read;
            return n;
        }
    }
}
