using System.Text.RegularExpressions;

namespace NoZ.Design;

// The repository's files as a page's `game:` names them: a path from the root with '/' between its
// folders, '*' for any part of one name. Names are compared exactly, as git and the Mac do. A path
// that names a folder names the folder, not what is in it.
public sealed class GameFiles(string root)
{
    public string Root { get; } = root;

    // Read once for each page load: many pages name files of the same few folders.
    readonly Dictionary<string, string[]> _names = new(StringComparer.Ordinal);

    string[] Names(string folder)
    {
        if (_names.TryGetValue(folder, out var names)) return names;
        var path = Path.Combine(Root, folder);
        names = Directory.Exists(path) ? [.. Directory.EnumerateFileSystemEntries(path).Select(e => Path.GetFileName(e)).Order(StringComparer.Ordinal)] : [];
        return _names[folder] = names;
    }

    // What a path matches, as paths from the root; none: it names nothing.
    public IReadOnlyList<string> Match(string path)
    {
        var found = new List<string> { "" };
        foreach (var part in path.TrimEnd('/').Split('/'))
        {
            if (part is "" or "." or ".." || part.AsSpan().ContainsAny('\\', ':')) return [];
            var pattern = new Regex("^" + Regex.Escape(part).Replace("\\*", ".*") + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant);
            found = [.. found.SelectMany(folder => Names(folder).Where(n => pattern.IsMatch(n)).Select(n => folder.Length == 0 ? n : folder + "/" + n))];
        }
        return found;
    }
}
