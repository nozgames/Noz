//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is kept beside a file so that no work is lost (a second one as <file>.2.<extension>, ...):
//
//    <file>.theirs    the other program's version, which a save here wrote over without having
//                     taken it in
//    <file>.unsaved   what the editor couldn't save when it closed (Project.KeepUnsaved)
//
//  Such a file is no source: never found, imported or watched (Project), and git ignores both.
//

namespace NoZ.Editor;

public static class OutsideFile
{
    public const string Extension = ".theirs";
    public const string UnsavedExtension = ".unsaved";

    public static bool IsKept(string path) => path.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) || IsUnsaved(path);
    public static bool IsUnsaved(string path) => path.EndsWith(UnsavedExtension, StringComparison.OrdinalIgnoreCase);

    // The file a kept one is of: "a.level" of "a.level.unsaved" and "a.level.2.unsaved".
    public static string Original(string kept)
    {
        var path = kept[..kept.LastIndexOf('.')];
        var number = path.LastIndexOf('.');
        return number > 0 && int.TryParse(path.AsSpan(number + 1), out _) ? path[..number] : path;
    }

    // Keeps what the file holds now; the path it is kept as (the one that holds the same already).
    public static string Keep(string path) => Keep(path, File.ReadAllBytes(path), Extension);

    public static string Keep(string path, byte[] bytes, string extension)
    {
        for (var i = 1; ; i++)
        {
            var kept = path + (i == 1 ? "" : $".{i}") + extension;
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
