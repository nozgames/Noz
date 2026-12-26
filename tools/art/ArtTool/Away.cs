//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The program that stays must not hold up a folder of the game's or of the engine's: a program's own files
//  and its working folder can't be removed while it runs. So it runs from a copy of its build in the
//  user's local app data, one for each build, and works from there:
//
//      <local app data>/noz/art/<build>/       the build's files
//      <local app data>/noz/art/<build>/home.txt    the folder it was copied from; written anew at each start
//
//  It ends when that build, or its game, is gone. What nobody runs any more goes when another is copied.
//

using System.Security.Cryptography;
using System.Text;

namespace NoZ.Art;

public static class Away
{
    private const string HomeFile = "home.txt";
    private static readonly TimeSpan Kept = TimeSpan.FromDays(7);

    // Where this build lies: its own folder, or for the copy the one it was made from.
    public static string Home = AppContext.BaseDirectory.TrimEnd('\\', '/');

    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "noz", "art");

    public static string CopyOf(string home)
    {
        var files = new DirectoryInfo(home).EnumerateFiles("*", SearchOption.AllDirectories).OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase);
        var build = home.ToUpperInvariant() + string.Concat(files.Select(f => FormattableString.Invariant($"\n{f.FullName} {f.Length} {f.LastWriteTimeUtc.Ticks}")));
        return Path.Combine(Folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(build)))[..16]);
    }

    // The program to start in place of this one, copied when it isn't there yet.
    public static string Program()
    {
        var copy = CopyOf(Home);
        var program = Path.Combine(copy, "art.exe");
        if (!File.Exists(Path.Combine(copy, HomeFile)))
        {
            Sweep();
            var making = copy + "." + Guid.NewGuid().ToString("N")[..8];
            foreach (var file in Directory.EnumerateFiles(Home, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(making, Path.GetRelativePath(Home, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            File.WriteAllText(Path.Combine(making, HomeFile), Home);
            try { Directory.Move(making, copy); }
            catch (IOException) when (File.Exists(program)) { Upkeep.Delete(making); }      // another was quicker
        }
        else
            try { File.SetLastWriteTimeUtc(Path.Combine(copy, HomeFile), DateTime.UtcNow); }
            catch (IOException) { }                     // another does it now
        return program;
    }

    private static void Sweep()
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var folder in Directory.GetDirectories(Folder))
        {
            var file = Path.Combine(folder, HomeFile);
            // Without the file it is being made, or was left half made.
            var idle = DateTime.UtcNow - (File.Exists(file) ? File.GetLastWriteTimeUtc(file) : Directory.GetLastWriteTimeUtc(folder));
            string? of;
            try { of = File.Exists(file) ? File.ReadAllText(file) : null; }
            catch (IOException) { continue; }           // one that starts now is marking it: in use
            if (idle > Kept || of == null && idle > TimeSpan.FromHours(1) || of != null && (!Directory.Exists(of) || of.Equals(Home, StringComparison.OrdinalIgnoreCase))) Upkeep.Delete(folder);
        }
    }
}
