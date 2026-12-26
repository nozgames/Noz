//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the importer wrote into a project's output: <output_path>.written beside the output folder, a
//  line `type/name` for each asset. An import deletes from it what no document exports any more (its
//  source deleted, renamed, or no longer exported), so that it isn't shipped, and then writes the list anew.
//  A file in the output that isn't in the list was put there by something else and is never touched.
//  Between imports an open editor adds a line for what it exports.
//

namespace NoZ.Editor;

public static class WrittenAssets
{
    public static string PathFor(string outputPath) => Path.GetFullPath(outputPath).TrimEnd('\\', '/') + ".written";

    // The importer wrote this asset (its file or folder in the output).
    internal static void Add(string outputPath, string target) =>
        File.AppendAllText(PathFor(outputPath), NameOf(outputPath, target) + "\n");

    // exported: the targets of all documents that export. kinds: the output's folders whose documents
    // this import knows; what lies in another one, a program that knows its type may still export.
    // The names of what was deleted.
    internal static List<string> DeleteLeftOver(string outputPath, IEnumerable<string> exported, IReadOnlySet<string> kinds)
    {
        var deleted = new List<string>();
        var list = PathFor(outputPath);
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in exported) names.Add(NameOf(outputPath, target));

        var keep = new SortedSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var had = File.Exists(list) ? File.ReadAllLines(list) : [];
        foreach (var name in had.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (names.Contains(name) || !IsName(name)) continue;
            var target = Path.Combine(outputPath, name);
            var file = File.Exists(target);
            if (!file && !Directory.Exists(target)) continue;
            if (!kinds.Contains(name[..name.IndexOf('/')]))
            {
                keep.Add(name);
                continue;
            }
            try
            {
                if (file) File.Delete(target);
                else Directory.Delete(target, recursive: true);
                deleted.Add(name);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Log.Warning($"No source exports {name} any more, and it can't be deleted: {e.Message}");
                keep.Add(name);
            }
        }
        if (!had.SequenceEqual(keep)) File.WriteAllLines(list, keep);
        return deleted;
    }

    private static string NameOf(string outputPath, string target) =>
        Path.GetRelativePath(Path.GetFullPath(outputPath), Path.GetFullPath(target)).Replace('\\', '/');

    // type/name and nothing that leads out of the output.
    private static bool IsName(string name)
    {
        var parts = name.Split('/');
        return parts.Length == 2 && parts.All(p => p.Trim(' ', '.').Length > 0 && p.IndexOfAny(['\\', ':']) < 0);
    }
}
