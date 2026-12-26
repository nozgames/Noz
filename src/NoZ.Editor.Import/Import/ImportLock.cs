//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One program at a time writes a project's imported assets. Two files beside the output folder:
//    - <output_path>.lock, held open for as long as something is written: by an import for its whole
//      run, by an open editor for the frames in which it exports. The system lets go of it when the
//      program ends, however it ends. It is a file and no named mutex because the system finds a file
//      by whatever path it is asked for (letter case, a junction, a trailing slash) where a mutex' name
//      would be another one, and because a mutex on a Mac is .NET's own, in the temp folder, which two
//      programs may have different ones of. It is never deleted: on a Mac a third program could then
//      hold a new one while a second has the old. In it stands which asset is being written, and
//      nothing when none is: what the next holder finds there was cut off, half a file that is newer
//      than its source, and is deleted, so that it is made again.
//    - <output_path>.importing, from an import's first change to its end: who imports, for the one
//      that waits to say. There while the assets are not finished: an import is at it or was cut off. The start
//      scripts (tools/eng) and the drive tool look for it.
//

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace NoZ.Editor;

public sealed class ImportLock : IDisposable
{
    private const int PollMs = 100;
    // Whoever holds it this long hangs: an import takes minutes.
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(30);

    private readonly SafeFileHandle _file;
    private readonly string _output;

    private ImportLock(SafeFileHandle file, string output) => (_file, _output) = (file, output);

    public static string PathFor(string outputPath) => Beside(outputPath, ".lock");
    public static string UnfinishedPathFor(string outputPath) => Beside(outputPath, ".importing");

    private static string Beside(string outputPath, string extension) =>
        Path.GetFullPath(outputPath).TrimEnd('\\', '/') + extension;

    // An import is at work there or was cut off.
    public static bool IsUnfinished(string outputPath) => File.Exists(UnfinishedPathFor(outputPath));

    // Null: another program has it. ImportException: nobody has it and it can't be had.
    public static ImportLock? TryTake(string outputPath)
    {
        var path = PathFor(outputPath);
        SafeFileHandle file;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            file = File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e) when (IsHeld(e)) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ImportException($"Can't import: {path}, which keeps two imports apart, can't be opened: {e.Message}");
        }
        var taken = new ImportLock(file, Path.GetFullPath(outputPath));
        try { taken.DeleteCutOff(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            taken.Dispose();
            throw new ImportException($"Can't import: what an import before this left half written can't be deleted: {e.Message}");
        }
        return taken;
    }

    // Waits for whoever has it, saying once for whom.
    public static ImportLock Wait(string outputPath, out bool waited) => Wait(outputPath, Limit, out waited);

    internal static ImportLock Wait(string outputPath, TimeSpan limit, out bool waited)
    {
        waited = false;
        var started = Stopwatch.GetTimestamp();
        for (var tries = 0; ; tries++)
        {
            if (TryTake(outputPath) is { } taken) return taken;
            waited = true;
            // (Not at the first: an editor's export of one asset is over by then.)
            if (tries == 2) Log.Info($"Waiting for {Holder(outputPath)}");
            if (Stopwatch.GetElapsedTime(started) > limit)
                throw new ImportException($"Can't import: waited {limit.TotalMinutes:0.#} minutes for {Holder(outputPath)}");
            Thread.Sleep(PollMs);
        }
    }

    public static string Holder(string outputPath)
    {
        try
        {
            using var stream = new FileStream(UnfinishedPathFor(outputPath), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (new StreamReader(stream).ReadToEnd().Trim() is { Length: > 0 } who) return $"another import of this project: {who}";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return $"another program that writes {Path.GetFullPath(outputPath)} (an open editor?)";
    }

    // The import begins to change the assets, and has finished them.
    public void Begin() => File.WriteAllText(UnfinishedPathFor(_output), string.Create(CultureInfo.InvariantCulture,
        $"process {Environment.ProcessId} ({Path.GetFileNameWithoutExtension(Environment.ProcessPath)}), since {DateTime.Now:HH:mm:ss}\n"));

    public void Finish() => File.Delete(UnfinishedPathFor(_output));

    // This asset (a file or folder in the output) is being written; null: it is done.
    public void Writing(string? target)
    {
        if (target == null) RandomAccess.SetLength(_file, 0);
        else RandomAccess.Write(_file, Encoding.UTF8.GetBytes(Path.GetRelativePath(_output, Path.GetFullPath(target))), 0);
    }

    private void DeleteCutOff()
    {
        var length = (int)Math.Min(RandomAccess.GetLength(_file), 4096);
        if (length == 0) return;
        var bytes = new byte[length];
        var name = Encoding.UTF8.GetString(bytes, 0, RandomAccess.Read(_file, bytes, 0));
        // Only what lies in the output, whatever stands there.
        if (name.IndexOfAny(Path.GetInvalidPathChars()) < 0)
        {
            var target = Path.GetFullPath(Path.Combine(_output, name));
            if (target.StartsWith(_output.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                if (File.Exists(target)) File.Delete(target);
                else if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Log.Info($"The import before this was cut off at {name.Replace('\\', '/')}: it is made again");
            }
        }
        Writing(null);
    }

    // Another program has the file open: a sharing or lock violation on Windows; elsewhere EWOULDBLOCK, the system's
    // own number (35 on a Mac, 11 on Linux), of the flock that FileShare.None is there.
    private static bool IsHeld(IOException e) => OperatingSystem.IsWindows()
        ? (e.HResult & 0xFFFF) is 32 or 33
        : e.HResult is 35 or 11;

    public void Dispose() => _file.Dispose();
}
