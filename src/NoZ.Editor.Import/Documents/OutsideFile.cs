//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The other program's version of a file that a save here wrote over without having taken it in:
//  kept beside it as <file>.theirs (a second one as <file>.2.theirs, ...). Such a file is no source:
//  never found, imported or watched (Project), and git ignores *.theirs.
//

namespace NoZ.Editor;

public static class OutsideFile
{
    public const string Extension = ".theirs";

    public static bool IsKept(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase);

    // Keeps what the file holds now; the path it is kept as (the one that holds the same already).
    public static string Keep(string path)
    {
        var bytes = File.ReadAllBytes(path);
        for (var i = 1; ; i++)
        {
            var kept = path + (i == 1 ? "" : $".{i}") + Extension;
            if (File.Exists(kept))
            {
                if (!bytes.AsSpan().SequenceEqual(File.ReadAllBytes(kept))) continue;
                return kept;
            }
            File.WriteAllBytes(kept, bytes);
            return kept;
        }
    }
}
