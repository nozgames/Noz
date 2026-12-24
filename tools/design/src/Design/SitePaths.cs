using System.Security.Cryptography;
using System.Text;

namespace NoZ.Design;

// Where the site reads and writes. Root: the working copy it runs in (the folder that has
// design/areas.json); its design/ gives the pages, pictures and states, all in git, so the
// checkout's own. Home: the main checkout, where the items are, whichever worktree asks (Items.cs):
// that is the site the user reads. The user's F11 notes are looked for in both.
//
// A design site can also have a folder of its own (Own), out of the game's repository, one for all checkouts, laid out as a
// web site is: src/ (its program), content/ (what is read: pages, areas, items, states), wwwroot/ (what is served as it is:
// images, concepts, the items' pictures, game.css) and artifacts/ (what is built). Root and Home are the game's then too:
// whose numbers and files are looked at, whose notes come in, whose port it is.
public sealed record SitePaths(string Root)
{
    public string Home { get => home ??= MainCheckout(Root); init => home = value; }
    string? home;
    public string? Own { get; init; }
    // Whose content and program these are.
    public string Site => Own ?? Root;
    public string Items => Path.Combine(DesignDir ?? (Own != null ? Design : Path.Combine(Home, "design")), "items");
    public string ItemPictures => Own != null ? Path.Combine(Served, "items") : Path.Combine(Made, "items");
    // Files that are there only while a program holds them.
    public string Locks => Path.Combine(Made, "locks");
    // In no git.
    string Made => Own != null ? Path.Combine(Own, "artifacts") : Path.Combine(DesignDir != null ? Path.GetDirectoryName(DesignDir)! : Home, "artifacts", "design");

    // DesignDir: another design folder in place of the root's (the tests' fixtures).
    public string? DesignDir { get; init; }
    public string Design => DesignDir ?? (Own != null ? Path.Combine(Own, "content") : Path.Combine(Root, "design"));
    string Served => Own != null ? Path.Combine(Own, "wwwroot") : Design;
    public string Images => Path.Combine(Served, "images");
    // Concepts that belong to no thing, a folder a topic (/concepts); a thing's own are in
    // images/<id>/concepts.
    public string Concepts => Path.Combine(Served, "concepts");
    public string Pages => Path.Combine(Design, "pages");
    // What the areas' pages say, a file each (areas/<id>.md).
    public string Areas => Path.Combine(Design, "areas");
    // Every item's state (States.cs), in git; the tests give one of their own.
    public string StateFile { get => stateFile ?? Path.Combine(Design, "state.json"); init => stateFile = value; }
    readonly string? stateFile;
    // Where the user's F11 notes are looked for (artifacts/notes): the main checkout and its worktrees, wherever they played.
    public IReadOnlyList<string> NoteCheckouts { get => noteCheckouts ?? [.. Worktrees(Home).Prepend(Root).Prepend(Home).Distinct(StringComparer.OrdinalIgnoreCase)]; init => noteCheckouts = value; }
    readonly IReadOnlyList<string>? noteCheckouts;
    // The game's own look, served when it is there (game.css, game.js).
    public string Web => Own != null ? Served : Path.Combine(Program, "web");
    string Program => Own != null ? Path.Combine(Own, "src") : Path.Combine(Root, "tools", "DesignSite");
    public string Settings => Path.Combine(Program, "appsettings.json");
    // A file or folder as an agent is told of it: design/pages/x.md, or content/pages/x.md in a folder of its own.
    public string Called(string path) => Path.GetRelativePath(DesignDir != null ? Path.GetDirectoryName(DesignDir)! : Site, path).Replace('\\', '/');
    public string Temp => Path.Combine(Root, "artifacts", "temp", "designsite");

    // The port from a hash of the root path: each worktree gets its own site.
    public int DefaultPort => PortFor(Root);

    // asked: a folder in the checkout that is meant, when it is not this one.
    public static SitePaths Resolve(string? asked = null)
    {
        if (Environment.GetEnvironmentVariable("DESIGN_SITE") is not { Length: > 0 } own)
            return new(asked == null ? FindRoot() : Above(asked) ?? throw new InvalidOperationException($"No design in {asked} (no design/areas.json there or above)."));
        own = Whole(own);
        if (!File.Exists(Path.Combine(own, "content", "areas.json"))) throw new InvalidOperationException($"No design site in {own} (no content/areas.json).");
        // The game's design.cmd says which checkout of it.
        var game = asked ?? Environment.GetEnvironmentVariable("DESIGN_ROOT");
        if (game is not { Length: > 0 } || !Directory.Exists(game)) throw new InvalidOperationException($"No game for the design site in {own}: call the game's design.cmd.");
        return new(asked != null ? Checkout(asked) : Whole(game)) { Own = own };
    }
    static string Whole(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    // The working copy a folder is in.
    static string Checkout(string start)
    {
        for (var dir = Path.GetFullPath(start); dir != null; dir = Path.GetDirectoryName(dir))
            if (Path.Exists(Path.Combine(dir, ".git"))) return Path.TrimEndingDirectorySeparator(dir);
        throw new InvalidOperationException($"{start} is in no checkout of the game.");
    }

    public static string FindRoot()
    {
        // design.cmd says whose it is, wherever it is called from.
        foreach (var start in new[] { Environment.GetEnvironmentVariable("DESIGN_ROOT") is { Length: > 0 } given ? given : Environment.CurrentDirectory, AppContext.BaseDirectory })
            if (Above(start) is { } root) return root;
        throw new InvalidOperationException("Not inside a working copy with a design (no design/areas.json above the program or the current folder).");
    }

    public static string? Above(string start)
    {
        for (var dir = Path.GetFullPath(start); dir != null; dir = Path.GetDirectoryName(dir))
            if (File.Exists(Path.Combine(dir, "design", "areas.json"))) return Path.TrimEndingDirectorySeparator(dir);
        return null;
    }

    public static bool SafeName(string name) => name.Length > 0 && !name.Contains("..") && name.IndexOfAny(['/', '\\', ':']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    // The main checkout when root is a worktree of it (its .git is a file: "gitdir: <main>/.git/worktrees/<name>").
    public static string MainCheckout(string root)
    {
        var link = Path.Combine(root, ".git");
        if (!File.Exists(link)) return root;
        var text = File.ReadAllText(link).Trim();
        if (!text.StartsWith("gitdir:", StringComparison.Ordinal)) return root;
        var main = new DirectoryInfo(Path.GetFullPath(text[7..].Trim(), root)).Parent?.Parent?.Parent;
        return main is { Exists: true } ? Path.TrimEndingDirectorySeparator(main.FullName) : root;
    }

    // Those of a main checkout: each has a folder in its .git/worktrees that says where it is.
    static IEnumerable<string> Worktrees(string main)
    {
        var all = Path.Combine(main, ".git", "worktrees");
        if (!Directory.Exists(all)) yield break;
        foreach (var link in Directory.GetDirectories(all).Select(d => Path.Combine(d, "gitdir")).Where(File.Exists))
            if (Path.GetDirectoryName(File.ReadAllText(link).Trim()) is { Length: > 0 } at && Path.IsPathRooted(at) && Directory.Exists(at)) yield return Path.GetFullPath(at);
    }

    public static int PortFor(string root)
    {
        var full = Path.GetFullPath(root).Replace('/', '\\');
        full = full.Length > 3 ? full.TrimEnd('\\') : full;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant()));
        var hash = Convert.ToHexStringLower(bytes, 0, 3);
        return Game.Current.PortBase + (int)(Convert.ToUInt32(hash, 16) % Game.Current.PortRange);
    }
}
