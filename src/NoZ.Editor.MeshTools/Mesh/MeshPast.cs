//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh as it was at a git revision, whole: its file and every one it is made from (its parent, what
//  it holds, a kit's items, its effects, their .meta), each as it was then, in a tree of their own under a
//  folder of the caller's where they find each other as they do in the game. A thing of parts whose parts alone changed
//  is another one then, and a mesh that held something since deleted can still be read. Clips come when
//  they are asked for. What git doesn't have is an InvalidDataException, its message what is missing.
//

using System.Diagnostics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshPast(string folder)
{
    private const int KeptTrees = 24;

    private readonly Dictionary<string, string> _roots = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _trees = new(StringComparer.OrdinalIgnoreCase);     // whose files a tree has: its root
    private readonly HashSet<string> _swept = [];
    public bool Has(string path) => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);

    // The file one of here is an earlier state of, and the commit it is of; any other path as it is, without one.
    public (string Path, string Hash) Own(string path)
    {
        if (!Has(path)) return (path, "");
        var its = Path.GetRelativePath(folder, path);
        var tree = its.Split(Path.DirectorySeparatorChar, 2)[0];
        return _trees.TryGetValue(tree, out var root) ? (Path.Combine(root, its[(tree.Length + 1)..]), tree) : (path, "");
    }

    // Where this file is as it was then. hash: a commit's (HashOf).
    public string Mesh(string path, string hash)
    {
        path = Path.GetFullPath(path);
        var root = RootOf(path);
        var tree = Path.Combine(folder, hash[..16]);
        _trees[hash[..16]] = root;
        // In use again: the oldest go, and not this one with the next revision.
        if (Directory.Exists(tree)) Directory.SetLastWriteTimeUtc(tree, DateTime.UtcNow);
        if (_swept.Add(hash) && Directory.Exists(folder))
            foreach (var old in new DirectoryInfo(folder).GetDirectories().Where(d => d.Name != hash[..16]).OrderByDescending(d => d.LastWriteTimeUtc).Skip(KeptTrees - 1)) old.Delete(recursive: true);
        Fetch(root, tree, path, hash, needed: true);
        return In(root, tree, path);
    }

    // A file one of them names, a clip: by its place in the tree.
    public string Other(string path, string like, string hash)
    {
        var root = RootOf(like);
        var tree = Path.Combine(folder, hash[..16]);
        if (!Has(path)) return path;
        var then = Path.Combine(root, Path.GetRelativePath(tree, path));
        if (!File.Exists(path)) Take(root, tree, then, hash, needed: true);
        return path;
    }

    private void Fetch(string root, string tree, string path, string hash, bool needed)
    {
        var there = In(root, tree, path);
        // Read before with all it needs: the mesh itself is written last.
        if (File.Exists(there)) return;
        if (TextOf(path, hash, needed) is not { } text) return;
        var mesh = MeshFile.Parse(text, path);
        foreach (var other in new[] { mesh.ParentPath }.Concat(mesh.Props.Select(p => MeshFile.ResolvePath(path, p.Path))).Concat(mesh.ItemPaths))
            if (other != null && Inside(root, other)) Fetch(root, tree, other, hash, needed: false);
        foreach (var file in mesh.Effects.Select(e => MeshFile.ResolvePath(path, e.Path)).Append(path + ".meta"))
            if (Inside(root, file)) Take(root, tree, file, hash, needed: false);
        Write(there, text);
    }

    private static void Take(string root, string tree, string path, string hash, bool needed)
    {
        if (TextOf(path, hash, needed) is { } text) Write(In(root, tree, path), text);
    }

    // What git doesn't have then is a submodule's, taken as it is now, or was never there: then whoever
    // reads the mesh says which one is missing.
    private static string? TextOf(string path, string hash, bool needed)
    {
        if (needed) return TextAt(path, hash);
        return Show(path, hash) ?? (File.Exists(path) && !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase) ? File.ReadAllText(path) : null);
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string In(string root, string tree, string path) => Path.Combine(tree, Path.GetRelativePath(root, path));
    private static bool Inside(string root, string path) => !Path.GetRelativePath(root, path).StartsWith("..", StringComparison.Ordinal);

    private string RootOf(string path)
    {
        var its = Path.GetDirectoryName(Path.GetFullPath(path))!;
        if (_roots.TryGetValue(its, out var root)) return root;
        // Up from here, not git's own spelling of the path (a short name, a link).
        var (code, up, _) = Git(its, "rev-parse", "--show-cdup");
        if (code != 0) throw new InvalidDataException($"{its} is in no git repository");
        return _roots[its] = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(its, up.Trim())));
    }

    // ---- git ----

    public static string HashOf(string path, string revision)
    {
        var (code, hash, _) = Git(Path.GetDirectoryName(Path.GetFullPath(path))!, "rev-parse", "--verify", "--quiet", "--end-of-options", revision + "^{commit}");
        return code == 0 ? hash.Trim() : throw new InvalidDataException($"`{revision}` is no revision here");
    }

    // A file's text at a git revision.
    public static string TextAt(string path, string revision)
    {
        if (Show(path, revision) is { } text) return text;
        HashOf(path, revision);
        var then = PlaceAt(path, revision);
        throw new InvalidDataException($"git has no {Path.GetFileName(path)} at `{revision}`: " + (then == null ? "it did not exist then" : $"it was {then} then"));
    }

    // null: git has none there.
    private static string? Show(string path, string revision)
    {
        if (revision.StartsWith('-')) throw new InvalidDataException($"`{revision}` is no revision");
        var folder = Folder(path);
        var (code, text, _) = Git(folder, "show", $"{revision}:./{Path.GetRelativePath(folder, Path.GetFullPath(path)).Replace('\\', '/')}");
        return code == 0 ? text : null;
    }

    // Where git can be asked about a file: its folder may be gone since.
    private static string Folder(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        while (!Directory.Exists(folder) && Path.GetDirectoryName(folder) is { } above) folder = above;
        return folder;
    }

    // Where a file that is not in its place at a revision was then, from the repository's root: as the commits since say
    // it was moved, or, when the move is in none yet, the one file of its name that is gone today. null: nowhere.
    private static string? PlaceAt(string path, string revision)
    {
        var folder = Folder(path);
        var (code, top, _) = Git(folder, "rev-parse", "--show-toplevel");
        if (code != 0) return null;
        top = top.Trim();
        var all = Lines("ls-tree", "-r", "--name-only", "--full-tree", revision);
        var moved = Lines("log", "--follow", "--name-status", "--format=", $"{revision}..HEAD", "--", Path.GetFullPath(path)).Where(l => l.StartsWith('R')).Select(l => l.Split('\t')[1]).LastOrDefault();
        if (moved != null && all.Contains(moved)) return moved;
        var named = all.Where(f => Path.GetFileName(f).Equals(Path.GetFileName(path), StringComparison.OrdinalIgnoreCase) && !File.Exists(Path.Combine(top, f))).ToArray();
        return named.Length == 1 ? named[0] : null;

        string[] Lines(params string[] arguments) => Git(folder, ["-c", "core.quotepath=false", .. arguments]) is (0, var text, _) ? text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
    }

    public static (int Code, string Output, string Error) Git(string folder, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            // By a thread of its own: one of the pool's would have to come free first, and all of those may be waiting for what
            // whoever asks holds a lock on meanwhile (many clips of a revision, read at once).
            var error = "";
            var errors = new Thread(() => { try { error = process.StandardError.ReadToEnd(); } catch (IOException) { } }) { IsBackground = true, Name = "git's errors" };
            errors.Start();
            var output = process.StandardOutput.ReadToEnd();
            errors.Join();
            process.WaitForExit();
            return (process.ExitCode, output, error);
        }
        catch (System.ComponentModel.Win32Exception e) { throw new InvalidDataException($"git does not start: {e.Message}"); }
    }
}
