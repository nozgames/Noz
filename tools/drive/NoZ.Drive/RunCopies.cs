//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Drive;

// drive.cmd runs the server from a copy of its build (artifacts\temp\<program>\run\<stamp>, made by the RunCopy target of
// NoZ.Drive.targets), never from the build output itself: a running program's files are locked on
// Windows, so building the tools while an MCP session runs them would otherwise fail. Old copies
// that nothing runs any more are removed here.
public static class RunCopies
{
    public static void Cleanup()
    {
        try
        {
            var self = AppContext.BaseDirectory.TrimEnd('\\', '/');
            var runDir = Path.GetDirectoryName(self);
            if (runDir == null || !Path.GetFileName(runDir).Equals("run", StringComparison.OrdinalIgnoreCase)) return;
            var current = File.Exists(Path.Combine(runDir, "current")) ? File.ReadAllText(Path.Combine(runDir, "current")).Trim() : "";
            foreach (var dir in Directory.GetDirectories(runDir))
            {
                var name = Path.GetFileName(dir);
                if (name == current || Path.GetFullPath(dir).TrimEnd('\\') == self) continue;
                if (Directory.GetLastWriteTimeUtc(dir) > DateTime.UtcNow.AddMinutes(-10)) continue;
                if (InUse(Path.Combine(dir, Driver.Game.Program + ".dll"))) continue;
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Best effort: a copy left behind costs only disk space.
        }
    }

    static bool InUse(string dll)
    {
        if (!File.Exists(dll)) return false;
        try
        {
            using var _ = new FileStream(dll, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}
