//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `<kind> format <file|folder>... [--check]`, the command `mesh format` (MeshFileFormat) and
//  `level format` (LevelFileFormat) share: every file named (a folder: every one of its kind under
//  it) that is not in the canonical form is rewritten into it, only after the format's own proof
//  that the two texts hold the same thing. --check writes nothing.
//

namespace NoZ.Editor.Graphics3D;

public static class FileFormatCommand
{
    // The canonical text, or null when the text is already canonical; throws what a parse throws.
    public delegate string? CanonicalText(string text, string path);
    // Do the two texts hold the same thing? `why`: the first difference.
    public delegate bool SameText(string a, string b, string path, out string why);

    // The first line where `text` and `back` differ: "file(12): `a` is written `b`".
    public static string FirstDifference(string file, string text, string back)
    {
        var a = text.Split('\n');
        var b = back.Split('\n');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            if (a[i] != b[i]) return $"{file}({i + 1}): `{a[i].Trim()}` is written `{b[i].Trim()}`";
        return $"{file}: {a.Length} lines are written as {b.Length}";
    }

    // The exit code: 0 all canonical or rewritten; 1 a file not canonical under --check, a file
    // that doesn't parse, or one whose rewrite would change its content, which is never written.
    public static int Run(string kind, string extension, string usage, string[] args, CanonicalText canonicalText, SameText same)
    {
        var check = false;
        var paths = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--check") check = true;
            else if (args[i] == "--project" && i + 1 < args.Length) i++;     // editor.cmd adds it to every command
            else if (args[i].StartsWith("--", StringComparison.Ordinal)) { Log.Error($"{kind} format: unknown option {args[i]}\n{usage}"); return 1; }
            else paths.Add(args[i]);
        }
        if (paths.Count == 0) { Log.Error(usage); return 1; }

        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path)) files.AddRange(Directory.GetFiles(path, "*" + extension, SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal));
            else if (File.Exists(path)) files.Add(path);
            else { Log.Error($"{kind} format: no file or folder {path}"); return 1; }
        }

        int canonical = 0, rewritten = 0, failed = 0;
        foreach (var file in files)
        {
            string text;
            string? back;
            try
            {
                text = File.ReadAllText(file);
                back = canonicalText(text, file);
            }
            catch (Exception e) when (e is KdlException or IOException or InvalidDataException)
            {
                Log.Error($"{file}: {e.Message}");
                failed++;
                continue;
            }
            if (back == null) { canonical++; continue; }
            var difference = FirstDifference(file, text, back);
            if (!same(text, back, file, out var why))
            {
                Log.Error($"{difference}: the canonical form would change the {kind} ({why}); not written");
                failed++;
                continue;
            }
            if (check)
            {
                Log.Info($"not canonical: {difference}");
                failed++;
                continue;
            }
            File.WriteAllText(file, back);
            Log.Info($"rewritten: {difference}");
            rewritten++;
        }
        Log.Info($"{kind} format: {files.Count} files, {canonical} canonical, {rewritten} rewritten{(failed > 0 ? $", {failed} {(check ? "not canonical or failed" : "failed")}" : "")}");
        return failed > 0 ? 1 : 0;
    }
}
