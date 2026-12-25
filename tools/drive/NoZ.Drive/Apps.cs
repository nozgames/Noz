//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NoZ.Drive;

// The programs besides game instances that a working copy keeps running for its tools (the
// editor, a tool of the game's own): one record each in <StateDir>\apps, so a later CLI call
// or another MCP session finds what an earlier one started. Game instances have their own list
// (Instances), which game_list and game_stop all act on.
public static class Apps
{
    public static string Dir => Path.Combine(Instances.StateDir, "apps");
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static string FileFor(string hash, string name) => Path.Combine(Dir, $"{hash}-{name}.json");

    public static InstanceRecord? Find(GameRoot root, string name)
    {
        var file = FileFor(root.Hash, name);
        if (!File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<InstanceRecord>(File.ReadAllText(file), JsonOptions); }
        catch { return null; }
    }

    public static void Save(InstanceRecord rec)
    {
        Directory.CreateDirectory(Dir);
        var file = FileFor(rec.Hash, rec.Name);
        var tmp = file + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rec, JsonOptions));
        File.Move(tmp, file, overwrite: true);
    }

    public static void Remove(InstanceRecord rec)
    {
        try { File.Delete(FileFor(rec.Hash, rec.Name)); } catch { }
    }

    public static Task<FileStream> LockAsync(GameRoot root, string name, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        return LockFileAsync(Path.Combine(Dir, $"{root.Hash}-{name}.lock"), TimeSpan.FromSeconds(60), ct);
    }

    // A file held open by one process at a time.
    public static async Task<FileStream> LockFileAsync(string path, TimeSpan wait, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException) when (sw.Elapsed < wait) { await Task.Delay(100, ct); }
            catch (UnauthorizedAccessException) when (sw.Elapsed < wait) { await Task.Delay(100, ct); }
        }
    }

    public static void Kill(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            p.Kill(entireProcessTree: true);
            p.WaitForExit(3000);
        }
        catch { }
    }

    public static async Task<bool> WaitExitAsync(InstanceRecord rec, TimeSpan wait, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (rec.IsAlive())
        {
            if (sw.Elapsed > wait) return false;
            await Task.Delay(50, ct);
        }
        return true;
    }
}

