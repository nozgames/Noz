//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The project tree's model (Workspace.Outliner.cs draws it): the project's files in their folders
//  on disk, which folders are open, the search, and the rows that follow from them.
//
//    sources   the first source's folders and files are the top level; every other source is one
//              folder of its own after them, named by SourceNames. Only folders with documents
//              show.
//    folds     kept by the folder's path from the project (its key: "assets/character/goblin",
//              "src/noz/engine/assets/shader"), so they survive everything that rebuilds the tree
//              or stops drawing it; Save / Load keep them in the user settings.
//    search    while Search has words, the rows are the files every word matches, under their
//              folders, all open. A word matches a file by its name, or by the name of any folder
//              it is in (so a folder found by name shows what it holds); a word with a dot is
//              looked for in the file's whole name (goblin.mesh). The kept folds aren't read or
//              written: a folder folded in a search is so until the words change.
//    rows      made when the files, the folds or the words change, and kept until then.
//    scroll    the tree's and the search's apart: each comes back as it was left.
//

namespace NoZ.Editor;

public sealed class ProjectTree
{
    private const string SettingsGroup = "project_tree";

    public readonly record struct File(string Path, Document? Document = null);

    public sealed class Folder(string name, string path)
    {
        public readonly string Name = name;
        public readonly string Path = path;      // from the project, forward slashes: its key
        public readonly List<Folder> Folders = [];
        public readonly List<Item> Files = [];
        public bool IsSource;                    // another source's own folder
    }

    public sealed class Item(File file)
    {
        public readonly string Path = file.Path;
        public readonly Document? Document = file.Document;
        public readonly string FileName = System.IO.Path.GetFileName(file.Path);
        public readonly string Name = System.IO.Path.GetFileNameWithoutExtension(file.Path);
    }

    // A folder's row or a file's.
    public readonly record struct Row(Folder? Folder, Item? File, int Depth, bool Open);

    private readonly HashSet<string> _open = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _searchFolded = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Row> _rows = [];
    private string[] _words = [];
    private string _search = "";
    private bool _rowsStale = true;
    private float _treeScroll, _searchScroll;
    private readonly Dictionary<Document, string> _folderOf = [];
    private bool? _scrollOfSearch;               // whose offset the scrollable holds; null: to be set

    public Folder Root { get; private set; } = new("", "");

    // How often the rows were made (for tests: not every frame).
    public int RowBuilds { get; private set; }

    public bool IsSearching => _words.Length > 0;

    public string Search
    {
        get => _search;
        set
        {
            value ??= "";
            if (value == _search) return;
            _search = value;
            var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.AsSpan().SequenceEqual(_words)) return;
            _words = words;
            _searchFolded.Clear();
            _rowsStale = true;
            // Other matches: from their top.
            _searchScroll = 0;
            if (IsSearching) _scrollOfSearch = null;
        }
    }

    public IReadOnlyList<Row> Rows
    {
        get
        {
            if (_rowsStale) BuildRows();
            return _rows;
        }
    }

    // ---- the files ----

    public void SetFiles(string projectPath, IReadOnlyList<string> sources, IEnumerable<File> files)
    {
        var keys = sources.Select(s => Key(projectPath, s)).ToArray();
        var full = sources.Select(s => FullPath(s).TrimEnd('/') + "/").ToArray();
        var names = SourceNames(keys);
        var roots = new Folder[keys.Length];
        for (var i = 0; i < keys.Length; i++)
            roots[i] = new Folder(i == 0 ? "" : names[i], keys[i]) { IsSource = i > 0 };

        foreach (var file in files)
        {
            var path = FullPath(file.Path);
            // A source inside another one holds its own files.
            var source = -1;
            for (var i = 0; i < full.Length; i++)
                if (path.StartsWith(full[i], StringComparison.OrdinalIgnoreCase) && (source < 0 || full[i].Length > full[source].Length))
                    source = i;
            if (source < 0) continue;

            var parts = path[full[source].Length..].Split('/');
            var folder = roots[source];
            for (var i = 0; i < parts.Length - 1; i++)
            {
                var name = parts[i];
                var child = folder.Folders.Find(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (child == null)
                    folder.Folders.Add(child = new Folder(name, folder.Path.Length == 0 ? name : folder.Path + "/" + name));
                folder = child;
            }
            folder.Files.Add(new Item(file));
        }

        _folderOf.Clear();
        for (var i = 0; i < roots.Length; i++)
        {
            Sort(roots[i]);
            NoteFolders(roots[i], roots[i].Name);
        }
        Root = roots.Length > 0 ? roots[0] : new Folder("", "");
        for (var i = 1; i < roots.Length; i++)
            if (roots[i].Folders.Count > 0 || roots[i].Files.Count > 0)
                Root.Folders.Add(roots[i]);
        _rowsStale = true;
    }

    private static void Sort(Folder folder)
    {
        folder.Folders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        folder.Files.Sort((a, b) =>
        {
            var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return byName != 0 ? byName : string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
        });
        foreach (var child in folder.Folders) Sort(child);
    }

    private void NoteFolders(Folder folder, string shown)
    {
        foreach (var file in folder.Files)
            if (file.Document != null) _folderOf[file.Document] = shown;
        foreach (var child in folder.Folders)
            NoteFolders(child, shown.Length == 0 ? child.Name : shown + "/" + child.Name);
    }

    // The folder a document is in as the tree shows it ("kit/ch1_ruin", "engine/shader"); "" at the top.
    public string FolderOf(Document document) => _folderOf.GetValueOrDefault(document, "");

    private static string FullPath(string path) => System.IO.Path.GetFullPath(path).Replace('\\', '/');

    private static string Key(string projectPath, string source)
    {
        var key = System.IO.Path.GetRelativePath(System.IO.Path.GetFullPath(projectPath), System.IO.Path.GetFullPath(source)).Replace('\\', '/').TrimEnd('/');
        return key == "." ? "" : key;
    }

    // A source's name in the tree: its folder's, or the one above it where several sources' folders
    // have the same name ("src/noz/engine/assets" beside "assets" is "engine"), with more of its
    // path in front while two sources would still read the same.
    public static string[] SourceNames(IReadOnlyList<string> keys)
    {
        var parts = keys.Select(k => k.Split('/', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        var end = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var leaf = parts[i].LastOrDefault();
            var shared = parts.Count(p => string.Equals(p.LastOrDefault(), leaf, StringComparison.OrdinalIgnoreCase)) > 1;
            end[i] = shared && parts[i].Length > 1 ? parts[i].Length - 1 : parts[i].Length;
        }

        var count = Enumerable.Repeat(1, parts.Length).ToArray();
        string Name(int i) => string.Join('/', parts[i][Math.Max(0, end[i] - count[i])..end[i]]);
        while (true)
        {
            var names = Enumerable.Range(0, parts.Length).Select(Name).ToArray();
            var longer = false;
            // The first source has no folder of its own to be taken for.
            for (var i = 1; i < parts.Length; i++)
            {
                if (count[i] >= end[i]) continue;
                if (!names.Where((n, j) => j > 0 && j != i && string.Equals(n, names[i], StringComparison.OrdinalIgnoreCase)).Any()) continue;
                count[i]++;
                longer = true;
            }
            if (!longer) return names;
        }
    }

    // ---- the folds ----

    public bool IsOpen(string folder) => _open.Contains(folder);

    public void SetOpen(string folder, bool open)
    {
        if (open ? _open.Add(folder) : _open.Remove(folder)) _rowsStale = true;
    }

    // A press on a folder's row.
    public void Toggle(Folder folder)
    {
        if (!IsSearching) SetOpen(folder.Path, !IsOpen(folder.Path));
        else
        {
            if (!_searchFolded.Remove(folder.Path)) _searchFolded.Add(folder.Path);
            _rowsStale = true;
        }
    }

    public IEnumerable<string> OpenFolders => _open.Order(StringComparer.OrdinalIgnoreCase);

    public void Load(PropertySet props)
    {
        _open.Clear();
        foreach (var key in props.GetKeys(SettingsGroup))
            if (props.GetString(SettingsGroup, key, "") is { Length: > 0 } folder)
                _open.Add(folder.Trim());
        _rowsStale = true;
    }

    // exists: whether a folder is still there (one deleted on disk is forgotten).
    public void Save(PropertySet props, Func<string, bool>? exists = null)
    {
        var n = 0;
        foreach (var folder in OpenFolders)
            if (exists?.Invoke(folder) != false)
                props.SetString(SettingsGroup, "open" + n++, folder);
    }

    // ---- the rows ----

    private void BuildRows()
    {
        _rowsStale = false;
        RowBuilds++;
        _rows.Clear();
        AddContents(Root, 0, 0);
    }

    // matched: a bit for each word a folder on the way here has in its name.
    private void AddContents(Folder folder, int depth, ulong matched)
    {
        foreach (var child in folder.Folders)
        {
            if (!IsSearching)
            {
                var open = IsOpen(child.Path);
                _rows.Add(new Row(child, null, depth, open));
                if (open) AddContents(child, depth + 1, 0);
                continue;
            }

            var row = _rows.Count;
            var folded = _searchFolded.Contains(child.Path);
            _rows.Add(new Row(child, null, depth, !folded));
            AddContents(child, depth + 1, matched | Match(child.Name, child.Name));
            if (_rows.Count == row + 1) _rows.RemoveAt(row);                              // nothing found in it
            else if (folded) _rows.RemoveRange(row + 1, _rows.Count - row - 1);
        }

        var all = _words.Length >= 64 ? ulong.MaxValue : (1ul << _words.Length) - 1;
        foreach (var file in folder.Files)
            if (!IsSearching || (matched | Match(file.Name, file.FileName)) == all)
                _rows.Add(new Row(null, file, depth, false));
    }

    private ulong Match(string name, string fullName)
    {
        ulong matched = 0;
        for (var i = 0; i < _words.Length && i < 64; i++)
            if ((_words[i].Contains('.') ? fullName : name).Contains(_words[i], StringComparison.OrdinalIgnoreCase))
                matched |= 1ul << i;
        return matched;
    }

    // The row of a folder (its path from the project, or as the tree shows it: "character/goblin",
    // "engine/shader") or of a file (the same, with or without its extension, or its name alone).
    public int FindRow(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        var rows = Rows;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Folder is { } folder && (Same(folder.Path, path) || Same(ShownPath(i), path)))
                return i;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].File is { } file && (Same(file.Name, path) || Same(file.FileName, path) || Same(ShownPath(i), path) ||
                file.Path.Replace('\\', '/').EndsWith("/" + path, StringComparison.OrdinalIgnoreCase)))
                return i;
        return -1;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private string ShownPath(int row)
    {
        var path = _rows[row].Folder?.Name ?? _rows[row].File!.Name;
        var depth = _rows[row].Depth;
        for (var i = row - 1; i >= 0 && depth > 0; i--)
            if (_rows[i].Depth == depth - 1)
            {
                path = _rows[i].Folder!.Name + "/" + path;
                depth--;
            }
        return path;
    }

    // ---- the scroll ----

    // The offset for the tree's scrollable before its rows are drawn, from the one it holds.
    // shown: it was drawn the frame before (it loses its offset otherwise).
    public float UpdateScroll(bool shown, float offset)
    {
        if (shown && _scrollOfSearch == IsSearching)
        {
            if (IsSearching) _searchScroll = offset;
            else _treeScroll = offset;
        }
        _scrollOfSearch = IsSearching;
        return IsSearching ? _searchScroll : _treeScroll;
    }
}
