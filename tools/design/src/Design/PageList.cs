using System.Text.RegularExpressions;

namespace NoZ.Design;

// A page of the site as an item names it.
public sealed record PageRow(string Id, string Name, string Path, string Area = "");

// Every page an item can be about, by its id: home, concepts, an area, a thing.
public sealed class PageList
{
    readonly Dictionary<string, PageRow> _pages = new(StringComparer.Ordinal);

    public PageList(IEnumerable<PageRow> pages) { foreach (var p in pages) _pages[p.Id] = p; }

    public PageList(DesignData data) : this(
    [
        new("home", "Home", "/"),
        new("concepts", "Concepts", "/concepts"),
        .. data.Areas.Select(a => new PageRow(a.Id, a.Name, "/" + a.Id, a.Id)),
        .. data.Things.Where(t => t.HasPage).Select(t => new PageRow(t.Id, t.Name, t.Link, t.Area)),
    ])
    {
        foreach (var t in data.Things.Where(t => !t.HasPage))
            if (Only(p => p.Path == t.Link) is { } page) _on[t.Id] = page;
        _about = note => Game.Current.About(note, data.Paths);
    }

    // The things without a page of their own, by the page they are on.
    readonly Dictionary<string, PageRow> _on = new(StringComparer.Ordinal);
    readonly Func<Note, IEnumerable<string>> _about = _ => [];

    public IEnumerable<PageRow> All => _pages.Values;
    public bool Has(string id) => _pages.ContainsKey(id);
    public string? Link(string id) => _pages.GetValueOrDefault(id)?.Path;
    public string Name(string id) => _pages.GetValueOrDefault(id)?.Name ?? id;
    public string Area(string id) => _pages.GetValueOrDefault(id)?.Area ?? "";

    // A page by its id, its name or its address ("gun.rifle", "Rifle", "/guns/rifle", with or without
    // the site's host), else null.
    public PageRow? Find(string asked)
    {
        asked = asked.Trim();
        if (_pages.TryGetValue(asked, out var page) || _on.TryGetValue(asked, out page)) return page;
        var path = "/" + Regex.Replace(asked, @"^https?://[^/]+", "").Split('#', '?')[0].Trim('/');
        return Only(p => p.Id.Equals(asked, StringComparison.OrdinalIgnoreCase))
            ?? Only(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            ?? Only(p => Plain(p.Name) == Plain(asked))
            ?? Only(p => p.Id.Contains('.') && Plain(p.Id[(p.Id.IndexOf('.') + 1)..]) == Plain(asked));
    }

    PageRow? Only(Func<PageRow, bool> is_) => _pages.Values.Where(is_).Take(2).ToList() is [var one] ? one : null;

    // The page, or what to say: the three nearest.
    public PageRow Get(string asked) => Find(asked) ?? throw new DesignToolException(NoPage(asked));

    public string NoPage(string asked) => $"no page '{asked}', nearest: {string.Join(", ", Nearest(asked, 3).Select(p => $"{p.Id} ({p.Name})"))}";

    public IEnumerable<PageRow> Nearest(string asked, int most)
    {
        var a = Plain(asked[(asked.LastIndexOfAny(['.', '/']) + 1)..]);
        double Off(string of)
        {
            var b = Plain(of);
            if (b.Length == 0 || a.Length == 0) return 1;
            return a.Contains(b) || b.Contains(a) ? 0.2 * Math.Abs(a.Length - b.Length) / Math.Max(a.Length, b.Length) : (double)Edits(a, b) / Math.Max(a.Length, b.Length);
        }
        return _pages.Values.OrderBy(p => Math.Min(Off(p.Name), Off(p.Id[(p.Id.IndexOf('.') + 1)..]))).ThenBy(p => p.Id, StringComparer.Ordinal).Take(most);
    }

    static string Plain(string s) => Regex.Replace(Regex.Replace(s.ToLowerInvariant(), "^the ", ""), "[^a-z0-9]", "");

    static int Edits(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (row[j], corner) = (Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1)), row[j]);
        }
        return row[b.Length];
    }

    // The pages an F11 note is likely about, most likely first: what the game says, what is named under its marks,
    // then the level it was taken in.
    public List<string> Suggest(Note note)
    {
        var found = new List<string>();
        void Add(string? id) { if (id != null && !found.Contains(id)) found.Add(id); }
        foreach (var id in _about(note)) if (Has(id)) Add(id);
        foreach (var (_, under) in note.Marks)
            foreach (var what in under)
                Add(Last(what.Split(',')[0].Trim()));
        if (note.Level is { } level) Add(Last(level));
        return found;
    }

    string? Last(string word) => word.Length == 0 ? null : (Only(p => Plain(p.Name) == Plain(word)) ?? Only(p => p.Id.Contains('.') && Plain(p.Id[(p.Id.LastIndexOf('.') + 1)..]) == Plain(word)))?.Id;
}
