//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The headless import's whole-project stamp: a text file beside the output folder
//  (<output_path>.stamp, so nothing new lands in the output) written after an import that
//  completed with nothing failed, recording what that import saw:
//    - the stamp format's version and the project's folder (a copied project re-checks),
//    - the importer's code: every assembly and executable beside the running one (name, size,
//      write time and a managed one's module version id), so a new build or another
//      configuration re-checks once,
//    - editor.cfg's content hash,
//    - each source folder and the output folder: every file under it (path relative to the
//      folder, size, write time) folded into a count and two order-independent 64-bit sums
//      (listing and stat only: no file is read),
//    - each generated file outside the output (the [manifest] outputs): size and write time.
//  A bare import takes the same snapshot first; when it equals the stamp's text the import
//  would find nothing to do and stops there (ProjectImport). Any file added, removed, touched or
//  resized under a source folder or the output, a changed editor.cfg, a generated file touched or
//  gone, or another build of the importer makes them differ.
//  The editor's start (Program.EnsureEditorAssets) asks the same of its own assets without the
//  importer's code (Take with code: false, HoldsWithoutCode): a rebuilt editor doesn't import its
//  own assets again at every start, only changed sources, config, output or generated files do.
//

using System.Globalization;
using System.IO.Enumeration;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

namespace NoZ.Editor;

public static class ImportStamp
{
    public const int FormatVersion = 1;

    // A project's state as the stamp records it: Inputs is what the import reads (code, config,
    // sources), Text the whole stamp (Inputs, then the output folder and the generated files).
    public sealed class Snapshot
    {
        public required string Inputs;
        public required string Text;
        public int Files;
    }

    public static string PathFor(string outputPath) =>
        System.IO.Path.GetFullPath(outputPath).TrimEnd('\\', '/') + ".stamp";

    // code: false leaves the importer's code out (its line reads `code -`), for HoldsWithoutCode.
    public static Snapshot Take(string projectPath, EditorConfig config, bool code = true)
    {
        var project = Normalize(System.IO.Path.GetFullPath(projectPath));
        var sources = config.SourcePaths.Select(p => Normalize(System.IO.Path.GetFullPath(System.IO.Path.Combine(projectPath, p)))).ToArray();
        var output = Normalize(System.IO.Path.GetFullPath(System.IO.Path.Combine(projectPath, config.OutputPath)));
        var generated = new[] { config.GenerateCs, config.GenerateLua }
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Normalize(System.IO.Path.GetFullPath(System.IO.Path.Combine(projectPath, p!))))
            .ToArray();

        // The folders are walked at once (each its own listing).
        var folders = sources.Append(output).ToArray();
        var listings = new FolderListing[folders.Length];
        Parallel.For(0, folders.Length, i => listings[i] = ListFolder(folders[i]));
        var (codeHash, codeFiles) = code ? CodeIdentity() : ("-", 0);

        var ci = CultureInfo.InvariantCulture;
        var inputs = new StringBuilder();
        inputs.Append(ci, $"noz import stamp {FormatVersion}\n");
        inputs.Append(ci, $"project {project}\n");
        inputs.Append(ci, $"code {codeHash} {codeFiles}\n");
        inputs.Append(ci, $"config {ConfigHash(project)}\n");
        var files = codeFiles + 1;
        for (var i = 0; i < sources.Length; i++)
        {
            inputs.Append(ci, $"source {sources[i]} {listings[i]}\n");
            files += Math.Max(0, listings[i].Count);
        }

        var text = new StringBuilder(inputs.ToString());
        var outputListing = listings[^1];
        text.Append(ci, $"output {output} {outputListing}\n");
        files += Math.Max(0, outputListing.Count);
        foreach (var path in generated)
        {
            var info = new FileInfo(path);
            text.Append(info.Exists
                ? string.Create(ci, $"generated {path} {info.Length} {info.LastWriteTimeUtc.Ticks}\n")
                : $"generated {path} missing\n");
            files++;
        }
        return new Snapshot { Inputs = inputs.ToString(), Text = text.ToString(), Files = files };
    }

    // The stamp at stampPath is this snapshot's (false: none, or anything differs).
    public static bool Holds(string stampPath, Snapshot snapshot)
    {
        try { return File.Exists(stampPath) && File.ReadAllText(stampPath) == snapshot.Text; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // The stamp at stampPath is this snapshot's but for the importer's code (its `code` line).
    public static bool HoldsWithoutCode(string stampPath, Snapshot snapshot)
    {
        try { return File.Exists(stampPath) && WithoutCode(File.ReadAllText(stampPath)) == WithoutCode(snapshot.Text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static string WithoutCode(string text) =>
        string.Join('\n', text.Split('\n').Where(line => !line.StartsWith("code ", StringComparison.Ordinal)));

    public static void Write(string stampPath, Snapshot snapshot)
    {
        var temporary = stampPath + ".tmp";
        File.WriteAllText(temporary, snapshot.Text);
        File.Move(temporary, stampPath, overwrite: true);
    }

    public static void Delete(string stampPath)
    {
        if (File.Exists(stampPath)) File.Delete(stampPath);
    }

    // ---- listings ----

    private readonly record struct FolderListing(int Count, ulong Sum, ulong Xor)
    {
        // A missing folder: -1 (an empty one is 0).
        public override string ToString() => Count < 0
            ? "missing"
            : string.Create(CultureInfo.InvariantCulture, $"{Count} {Sum:x16} {Xor:x16}");
    }

    private static FolderListing ListFolder(string folder)
    {
        if (!Directory.Exists(folder)) return new FolderListing(-1, 0, 0);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        var entries = new FileSystemEnumerable<ulong>(folder,
            (ref FileSystemEntry entry) => EntryHash(entry),
            options)
        { ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory };
        int count = 0;
        ulong sum = 0, xor = 0;
        foreach (var hash in entries)
        {
            count++;
            sum += hash;
            xor ^= Mix(hash ^ 0x9E3779B97F4A7C15UL);
        }
        return new FolderListing(count, sum, xor);
    }

    // One file's path (relative to the folder, '/' between names), size and write time as 64 bits.
    private static ulong EntryHash(in FileSystemEntry entry)
    {
        var hash = 14695981039346656037UL;      // FNV-1a over the relative path's chars
        var directory = entry.Directory;
        var root = Math.Min(entry.RootDirectory.Length, directory.Length);
        var relative = directory[root..].TrimStart(['\\', '/']);
        foreach (var c in relative) hash = (hash ^ (c == '\\' ? '/' : c)) * 1099511628211UL;
        if (relative.Length > 0) hash = (hash ^ '/') * 1099511628211UL;
        foreach (var c in entry.FileName) hash = (hash ^ c) * 1099511628211UL;
        hash = Mix(hash ^ Mix((ulong)entry.Length + 0x632BE59BD9B4E019UL));
        hash = Mix(hash ^ Mix((ulong)entry.LastWriteTimeUtc.UtcTicks));
        return hash;
    }

    // splitmix64's finalizer.
    private static ulong Mix(ulong x)
    {
        x ^= x >> 30; x *= 0xBF58476D1CE4E5B9UL;
        x ^= x >> 27; x *= 0x94D049BB133111EBUL;
        x ^= x >> 31;
        return x;
    }

    // ---- the importer's code and the config ----

    private static (string Hash, int Files) CodeIdentity()
    {
        var folder = AppContext.BaseDirectory;
        var files = Directory.EnumerateFiles(folder)
            .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var lines = new string[files.Length];
        Parallel.For(0, files.Length, i =>
        {
            var info = new FileInfo(files[i]);
            lines[i] = string.Create(CultureInfo.InvariantCulture,
                $"{info.Name} {info.Length} {info.LastWriteTimeUtc.Ticks} {ModuleVersionId(files[i])}");
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        return (Convert.ToHexStringLower(hash), files.Length);
    }

    // A managed file's module version id (a new one every build of changed code); "-" for a
    // native one.
    private static string ModuleVersionId(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return "-";
            var metadata = pe.GetMetadataReader();
            return metadata.GetGuid(metadata.GetModuleDefinition().Mvid).ToString("N");
        }
        catch (Exception e) when (e is BadImageFormatException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return "-";
        }
    }

    private static string ConfigHash(string project)
    {
        var path = System.IO.Path.Combine(project, "editor.cfg");
        return File.Exists(path) ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) : "missing";
    }

    private static string Normalize(string path) => path.Replace('\\', '/').TrimEnd('/');
}
