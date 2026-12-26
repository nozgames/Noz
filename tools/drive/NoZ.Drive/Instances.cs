//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// A working copy (worktree) the tools act on, and the names derived from it. Every pipe name and
// the UDP port come from a hash of the root path, so agents in different worktrees never collide.
public sealed record GameRoot(string Path, string Hash)
{
    public static string ProjectRelative => Driver.Game.Project;
    public const int PortBase = 28000;
    public const int PortRange = 1000;

    public string Project => System.IO.Path.GetFullPath(ProjectRelative, Path);
    public int Port => PortFor(Hash);
    public string PipeFor(string instance) => $"{Driver.Game.Short}-{Hash}-{instance}";

    // artifacts/: everything generated or temporary (ignored by git). Its assets/ holds the game's
    // imported assets (editor.cfg output_path), artifacts/shots/ screenshots, temp/ tool scratch.
    public string Artifacts => System.IO.Path.Combine(Path, "artifacts");
    public string ImportedAssets => System.IO.Path.Combine(Artifacts, "assets");
    // There, and no import at work on them or cut off (the importer's ImportLock.cs).
    public bool HasImportedAssets => Directory.Exists(ImportedAssets) && !File.Exists(ImportedAssets + ".importing");
    public string Shots => System.IO.Path.Combine(Artifacts, "shots");
    public string Temp => System.IO.Path.Combine(Artifacts, "temp");

    // The scratch folder every tool writes its drafts, pictures, checks and steps to (ignored by git;
    // editor.cfg [editor] staging_path names the same folder for the editor), and its gen/ folder.
    public const string StagingRelative = "artifacts/art";
    public static string StagingIn(string root) => System.IO.Path.Combine(root, "artifacts", "art");
    public string Staging => StagingIn(Path);
    public string Gen => System.IO.Path.Combine(Staging, "gen");

    // A project's bin or obj folder (kind), as Directory.Build.props places them:
    // artifacts/<src|tests|tools>/<project name>/<kind> under the working copy (the folder that
    // holds the solution). A project outside one keeps them in its own folder.
    public static string BuildDirOf(string project, string kind)
    {
        var full = System.IO.Path.GetFullPath(project);
        var dir = System.IO.Path.GetDirectoryName(full)!;
        for (var d = dir; d != null; d = System.IO.Path.GetDirectoryName(d))
        {
            var parent = System.IO.Path.GetDirectoryName(d);
            if (parent == null || !File.Exists(System.IO.Path.Combine(parent, Driver.Game.Solution))) continue;
            var group = System.IO.Path.GetFileName(d) is "src" or "tests" or "tools" ? System.IO.Path.GetFileName(d) : "other";
            return System.IO.Path.Combine(parent, "artifacts", group, System.IO.Path.GetFileNameWithoutExtension(full), kind);
        }
        return System.IO.Path.Combine(dir, kind);
    }

    // <GAME>_ROOT: drive.cmd sets this to its own folder, so `<worktree>\drive.cmd ...` acts on that worktree from any directory.
    public static string RootVariable => Driver.Game.Variable("ROOT");

    public static string DefaultPath =>
        Environment.GetEnvironmentVariable(RootVariable) is { Length: > 0 } env ? env : Environment.CurrentDirectory;

    // Walks up from `path` (default: RootVariable, else the current directory) to the folder that holds the game project.
    public static GameRoot Resolve(string? path)
    {
        var start = Normalize(string.IsNullOrWhiteSpace(path) ? DefaultPath : path);
        for (var dir = start; dir != null; dir = System.IO.Path.GetDirectoryName(dir))
        {
            if (File.Exists(System.IO.Path.Combine(dir, ProjectRelative)))
                return new GameRoot(dir, HashOf(dir));
        }
        throw new ToolException($"'{start}' is not inside a {Driver.Game.Name} working copy (no {ProjectRelative} found in it or above it). Pass root=<worktree path>.");
    }

    public static string Normalize(string path)
    {
        var full = System.IO.Path.GetFullPath(path.Trim().Trim('"'));
        if (!OperatingSystem.IsWindows()) return System.IO.Path.TrimEndingDirectorySeparator(full);
        full = full.Replace('/', '\\');
        return full.Length > 3 ? full.TrimEnd('\\') : full;
    }

    // 6 hex characters of SHA-256 over the lower-cased full path (backslashed on Windows).
    public static string HashOf(string normalizedPath)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath.ToLowerInvariant()));
        return Convert.ToHexStringLower(bytes, 0, 3);
    }

    public static int PortFor(string hash) => PortBase + (int)(Convert.ToUInt32(hash, 16) % PortRange);
}

// One running game instance as recorded on disk. The record is what lets a later CLI call (a new
// process) or another MCP session find an instance it did not start.
public sealed class InstanceRecord
{
    public string Name { get; set; } = "";
    public string Root { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Pid { get; set; }
    public long StartTicks { get; set; }
    public string Pipe { get; set; } = "";
    public int Port { get; set; }
    public string Config { get; set; } = "Debug";
    public string Log { get; set; } = "";
    public string? Connect { get; set; }
    public int? ParentPid { get; set; }
    public DateTime StartedUtc { get; set; }

    // On the Mac: Pid is the ssh that runs it, Pipe a MacGame's address.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool OnMac => MacGame.Parse(Pipe) != null;

    public bool IsAlive()
    {
        try
        {
            using var p = Process.GetProcessById(Pid);
            if (p.HasExited) return false;
            try { return StartTicks == 0 || p.StartTime.ToUniversalTime().Ticks == StartTicks; }
            catch { return true; }
        }
        catch { return false; }
    }

    public JsonObject ToJson(bool alive) => new()
    {
        ["name"] = Name,
        ["root"] = Root,
        ["pid"] = Pid,
        ["on"] = OnMac ? "mac" : "here",
        ["pipe"] = Pipe,
        ["port"] = Port,
        ["config"] = Config,
        ["alive"] = alive,
        ["log"] = Log,
        ["started"] = StartedUtc.ToString("u"),
    };
}

public static class Instances
{
    public static string[] Names => ["host", .. Driver.Game.Joins, .. Driver.Game.Alone, .. Driver.Game.FrameRate != null ? new[] { Driver.FrameRateHere, Driver.FrameRateThere } : []];

    // Logs, shots and scratch: %TEMP%\<game>-mcp, overridable for tests.
    public static string StateDir { get => _stateDir ??= TempState; set => _stateDir = value; }
    static string? _stateDir;

    // Where the lists of what runs are, the same for every program of this user: a server and a shell needn't have the same
    // %TEMP%, so it is asked of the system and not of the environment. Tests keep theirs with their StateDir.
    public static string ListsDir
    {
        get
        {
            if (_stateDir != null && _stateDir != TempState) return _stateDir;
            var own = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            return own.Length > 0 ? Path.Combine(own, "noz", "drive", Driver.Game.Short) : StateDir;
        }
    }
    static string TempState => Path.Combine(Path.GetTempPath(), Driver.Game.Short + "-mcp");

    static string InstancesDir => Path.Combine(ListsDir, "instances");
    public static string LogsDir => Path.Combine(StateDir, "logs");
    public static string ShotsDir => Path.Combine(StateDir, "shots");

    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    static string FileFor(string hash, string name) => Path.Combine(InstancesDir, $"{hash}-{name}.json");

    public static void ValidateName(string name)
    {
        if (Array.IndexOf(Names, name) < 0)
            throw new ToolException($"Unknown instance name '{name}'. Use one of: {string.Join(", ", Names)}.");
    }

    public static InstanceRecord? Find(GameRoot root, string name)
    {
        var file = FileFor(root.Hash, name);
        if (!File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<InstanceRecord>(File.ReadAllText(file), JsonOptions); }
        catch { return null; }
    }

    // The instance, or a clear error if it isn't running.
    public static InstanceRecord Require(GameRoot root, string name)
    {
        ValidateName(name);
        var rec = Find(root, name);
        if (rec == null)
            throw new ToolException($"No instance '{name}' is running in {root.Path}. Start it with game_start.");
        if (!rec.IsAlive())
        {
            Remove(rec);
            throw new ToolException($"Instance '{name}' (pid {rec.Pid}) has exited. Log tail:\n{LogTail(rec.Log, 30)}");
        }
        return rec;
    }

    public static void Save(InstanceRecord rec)
    {
        Directory.CreateDirectory(InstancesDir);
        var file = FileFor(rec.Hash, rec.Name);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rec, JsonOptions));
        File.Move(tmp, file, overwrite: true);
    }

    public static void Remove(InstanceRecord rec)
    {
        try { File.Delete(FileFor(rec.Hash, rec.Name)); } catch { }
    }

    public static List<InstanceRecord> All()
    {
        var list = new List<InstanceRecord>();
        if (!Directory.Exists(InstancesDir)) return list;
        foreach (var file in Directory.GetFiles(InstancesDir, "*.json"))
        {
            try
            {
                var rec = JsonSerializer.Deserialize<InstanceRecord>(File.ReadAllText(file), JsonOptions);
                if (rec != null) list.Add(rec);
            }
            catch { }
        }
        list.Sort((a, b) => string.CompareOrdinal(a.Root + "|" + Array.IndexOf(Names, a.Name), b.Root + "|" + Array.IndexOf(Names, b.Name)));
        return list;
    }

    // One after the other: two builds of a working copy at once write the same files. Dispose it to end the turn.
    public static async Task<IDisposable> BuildTurn(GameRoot root, CancellationToken ct)
    {
        Directory.CreateDirectory(root.Temp);
        while (true)
        {
            try { return new FileStream(Path.Combine(root.Temp, "build.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(250, ct); }
        }
    }

    public static string LogTail(string path, int lines)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            var all = reader.ReadToEnd().Split('\n');
            var start = Math.Max(0, all.Length - lines);
            return string.Join('\n', all[start..]).TrimEnd();
        }
        catch (Exception e)
        {
            return $"(no log: {e.Message})";
        }
    }
}
