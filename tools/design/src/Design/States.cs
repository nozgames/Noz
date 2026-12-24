using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using static NoZ.Design.Html;

namespace NoZ.Design;

// One state system on every page: every thing has one of five states, kept in design/state.json; a
// parent's shown state and progress roll up from its children.
public enum DevState { Idea, Development, Complete, Backlog, RuledOut }

public static class States
{
    // A list's sections, in order; Ruled out is folded at the bottom.
    public static readonly DevState[] ListOrder = [DevState.Development, DevState.Idea, DevState.Complete, DevState.Backlog];
    // The bar's segments, resolved first.
    static readonly DevState[] BarOrder = [DevState.Complete, DevState.Backlog, DevState.RuledOut, DevState.Development, DevState.Idea];

    public static string Key(DevState s) => s switch
    {
        DevState.Idea => "idea",
        DevState.Development => "development",
        DevState.Complete => "complete",
        DevState.Backlog => "backlog",
        _ => "ruledout",
    };

    public static DevState? Parse(string? key) => key?.Trim().ToLowerInvariant() switch
    {
        "idea" => DevState.Idea,
        "development" => DevState.Development,
        "complete" => DevState.Complete,
        "backlog" => DevState.Backlog,
        "ruledout" => DevState.RuledOut,
        _ => null,
    };

    public static string Name(DevState s) => s switch
    {
        DevState.Idea => "Idea",
        DevState.Development => "In development",
        DevState.Complete => "Complete",
        DevState.Backlog => "Backlog",
        _ => "Ruled out",
    };

    // A list section's heading: Ideas in the plural.
    public static string Heading(DevState s) => s == DevState.Idea ? "Ideas" : Name(s);

    public static bool Resolved(DevState s) => s is DevState.Complete or DevState.Backlog or DevState.RuledOut;

    // Each state's own shape, so they read without their colour: a light bulb, and a circle half
    // filled, ticked, paused or struck through.
    static string Shape(DevState s) => s switch
    {
        DevState.Idea => "<path fill=\"currentColor\" stroke=\"none\" d=\"M9 17.5C9 14.5 5.5 13 5.5 8.75a6.5 6.5 0 0 1 13 0C18.5 13 15 14.5 15 17.5zM9 19.5h6L14 22h-4z\"/>",
        DevState.Development => Circle + "<path fill=\"currentColor\" stroke=\"none\" d=\"M12 3a9 9 0 0 1 0 18z\"/>",
        DevState.Complete => Circle + "<path d=\"M7.5 12.5l3.2 3.2 5.8-6.6\"/>",
        DevState.Backlog => Circle + "<path d=\"M9.5 8.5v7M14.5 8.5v7\"/>",
        _ => Circle + "<path d=\"M5.6 5.6l12.8 12.8\"/>",
    };

    const string Circle = "<circle cx=\"12\" cy=\"12\" r=\"9\"/>";

    // The one way a state is drawn, at the left edge of its row or card: its icon in its colour,
    // its name the tooltip. The name is written only in a list's section headings and once on the
    // thing's own page.
    public static string Icon(DevState s) =>
        $"<span class=\"state s-{Key(s)}\" role=\"img\" title=\"{Name(s)}\" aria-label=\"{Name(s)}\"><svg viewBox=\"0 0 24 24\" fill=\"none\" stroke=\"currentColor\" stroke-width=\"2.4\" stroke-linecap=\"round\" stroke-linejoin=\"round\" aria-hidden=\"true\">{Shape(s)}</svg></span>";

    // Resolved out of all and a thin bar of the states' shares (a list's row: the count alone);
    // "" for nothing to count.
    public static string Progress(IReadOnlyList<DevState> states, bool bar = true) => states.Count == 0 ? "" :
        $"<span class=\"progress\" title=\"{E(Shares(states))}\">{(bar ? Segments(states) : "")}<span class=\"pcount\">{states.Count(Resolved)} of {states.Count}</span></span>";

    // The bar without its count.
    public static string Bar(IReadOnlyList<DevState> states) => $"<span class=\"progress\" title=\"{E(Shares(states))}\">{Segments(states)}</span>";

    static string Shares(IReadOnlyList<DevState> states) =>
        string.Join(", ", BarOrder.Select(s => (s, n: states.Count(x => x == s))).Where(x => x.n > 0).Select(x => x.n + " " + Name(x.s).ToLowerInvariant()));

    static string Segments(IReadOnlyList<DevState> states)
    {
        var sb = new StringBuilder("<span class=\"bar\">");
        foreach (var s in BarOrder)
        {
            var n = states.Count(x => x == s);
            if (n > 0) sb.Append("<i class=\"s-").Append(Key(s)).Append("\" style=\"width:").Append((100.0 * n / states.Count).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)).Append("%\"></i>");
        }
        return sb.Append("</span>").ToString();
    }

    // A thing's progress: its children's shown states; "" for a thing without children.
    public static string ProgressOf(StateView v, StateItem item) => Progress(item.Children.Select(v.Shown).ToList());

    // On its list's row: the count alone, and only of more than one child ("0 of 1" says nothing).
    public static string RowCount(StateView v, StateItem item) =>
        item.Children.Count > 1 ? Progress(item.Children.Select(v.Shown).ToList(), bar: false) : "";
}

// An item's state as recorded, the day it was, and an optional note. Date: yyyy-MM-dd.
public sealed record StateEntry(DevState State, string Date, string Note = "");

// design/state.json: an object keyed by item id, one line an id, keys sorted (clean diffs):
//   "play.ball": { "state": "complete", "date": "2026-12-19" }
// The agents keep it with `state` (StateTool.cs). Written atomically; read again on every request.
public sealed class StateStore(string file)
{
    public string File { get; } = file;
    readonly Lock _lock = new();

    static readonly JsonSerializerOptions Strings = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // problem: why the file can't be read (one entry that can't be is enough), and no entry is known; else null.
    public IReadOnlyDictionary<string, StateEntry> Read(out string? problem)
    {
        problem = null;
        try { lock (_lock) return ReadFile(); }
        catch (JsonException e)
        {
            problem = $"{Path.GetFileName(Path.GetDirectoryName(File))}/state.json: {e.Message}";
            return new Dictionary<string, StateEntry>();
        }
    }

    Dictionary<string, StateEntry> ReadFile() =>
        System.IO.File.Exists(File) ? Parse(System.IO.File.ReadAllText(File)) : new(StringComparer.Ordinal);

    public void Write(IReadOnlyDictionary<string, StateEntry> all) { lock (_lock) ItemStore.WriteText(File, Format(all)); }

    public static Dictionary<string, StateEntry> Parse(string text)
    {
        var all = new Dictionary<string, StateEntry>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text)) return all;
        using var doc = JsonDocument.Parse(text);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("not an object of ids");
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            // An entry that says nothing is a mistake, not none: the next write would lose it.
            if (p.Value.ValueKind != JsonValueKind.Object) throw new JsonException($"{p.Name} is {p.Value.GetRawText()}, not {{ \"state\": ... }}");
            string Str(string name) => p.Value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            if (States.Parse(Str("state")) is not { } state) throw new JsonException($"{p.Name} has no state \"{Str("state")}\": {string.Join(", ", Enum.GetValues<DevState>().Select(States.Key))}");
            all[p.Name] = new StateEntry(state, Str("date"), Str("note"));
        }
        return all;
    }

    public static string Format(IReadOnlyDictionary<string, StateEntry> all)
    {
        if (all.Count == 0) return "{}\n";
        var sb = new StringBuilder("{\n");
        var keys = all.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        for (var i = 0; i < keys.Count; i++)
        {
            var e = all[keys[i]];
            sb.Append("  ").Append(J(keys[i])).Append(": { \"state\": ").Append(J(States.Key(e.State)))
              .Append(", \"date\": ").Append(J(e.Date));
            if (e.Note.Length > 0) sb.Append(", \"note\": ").Append(J(e.Note));
            sb.Append(" }").Append(i < keys.Count - 1 ? "," : "").Append('\n');
        }
        return sb.Append("}\n").ToString();
    }

    static string J(string s) => JsonSerializer.Serialize(s, Strings);
}

// A thing with a state, and the things that are a part of it. Link: its page.
public sealed class StateItem(string id, string name, string area, bool inBuild, string link)
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Area { get; } = area;
    public bool InBuild { get; } = inBuild;
    public string Link { get; } = link;
    public List<StateItem> Children { get; } = [];
    public StateItem? Parent { get; private set; }
    // Its parts, and theirs.
    public IEnumerable<StateItem> Below => Children.SelectMany(c => c.Below.Prepend(c));

    public StateItem Add(StateItem child)
    {
        child.Parent = this;
        Children.Add(child);
        return child;
    }

    // Until the user says otherwise: in development when the game has it, else an idea.
    public DevState Default => InBuild ? DevState.Development : DevState.Idea;
}

// Every item, by area in the nav's order.
public sealed class ItemTree
{
    readonly Dictionary<string, StateItem> _byId = new(StringComparer.Ordinal);
    readonly List<StateItem> _top = [];

    public IReadOnlyList<StateItem> Top => _top;
    public StateItem? Find(string id) => _byId.GetValueOrDefault(id);
    public IEnumerable<StateItem> InArea(string area) => _top.Where(i => i.Area == area);
    public IEnumerable<StateItem> All => _byId.Values;

    public static ItemTree From(DesignData data)
    {
        var tree = new ItemTree();
        StateItem Make(Thing t)
        {
            var item = new StateItem(t.Id, t.Name, t.Area, t.InBuild, t.Link);
            tree._byId.Add(t.Id, item);
            foreach (var child in data.ChildrenOf(t.Id)) item.Add(Make(child));
            return item;
        }
        foreach (var t in data.Things.Where(t => data.Parent(t) == null)) tree._top.Add(Make(t));
        return tree;
    }
}

// The states as one request sees them: the tree and the file's entries.
public sealed class StateView(ItemTree tree, IReadOnlyDictionary<string, StateEntry> entries)
{
    public ItemTree Tree { get; } = tree;
    public IReadOnlyDictionary<string, StateEntry> Entries { get; } = entries;

    public StateItem? Find(string id) => Tree.Find(id);

    public DevState Own(StateItem item) => Entries.TryGetValue(item.Id, out var e) ? e.State : item.Default;

    // Complete only when its own entry is and every child is resolved: an open child (a new idea)
    // puts a completed parent back in development by itself.
    public DevState Shown(StateItem item)
    {
        var own = Own(item);
        return own == DevState.Complete && OpenChildren(item) > 0 ? DevState.Development : own;
    }

    // An id's shown state; null for an id that is no item.
    public DevState? Shown(string id) => Find(id) is { } item ? Shown(item) : null;

    public bool RuledOut(string id) => Shown(id) == DevState.RuledOut;

    public int OpenChildren(StateItem item) => item.Children.Count(c => !States.Resolved(Shown(c)));

    // "3 parts open", "1 part open"; "" when none is.
    public string OpenWord(StateItem item) => OpenChildren(item) switch { 0 => "", 1 => "1 part open", var n => n + " parts open" };

    public IEnumerable<StateItem> OpenChildrenOf(StateItem item) => item.Children.Where(c => !States.Resolved(Shown(c)));

    // And the open parts of those.
    public IEnumerable<StateItem> OpenBelow(StateItem item) => OpenChildrenOf(item).SelectMany(c => OpenBelow(c).Prepend(c));
}
