using System.Text;
using System.Text.Json.Nodes;

namespace NoZ.Design;

// `state`: how far the pages' things are (States.cs). An agent keeps it right as it works: an idea that
// is being built is in development, one put off is backlog. Complete and ruled out are the user's to
// say, so those need their words. Complete also waits for the thing's parts and its todos.
public sealed partial class ItemTools
{
    public static readonly string[] StateFields = ["page", "state", "said", "note", "parts"];

    public string State(JsonObject args)
    {
        var a = new Fields(args, "states");
        var errors = a.Others([.. Common, .. StateFields, "states"]).Select(o => $"no argument '{o}' (there are {string.Join(", ", StateFields)}, or states: a list of them)").ToList();
        var nodes = Try(errors, "", () => a.List("states")) ?? [];
        if (StateFields.Any(a.Has))
        {
            var own = new JsonObject();
            foreach (var f in StateFields) if (args[f] is { } v) own[f] = v.DeepClone();
            nodes.Insert(0, own);
        }
        var commit = Try<bool?>(errors, "", () => a.Flag("commit")) ?? false;

        var store = new StateStore(paths.StateFile);
        // Read and written with nobody between: two agents of a checkout may set one at the same moment.
        using var adding = _store.Adding();
        // Nothing is said or written over a file that can't be read.
        var view = new StateView(ItemTree.From(DesignData.Load(paths)), store.Read(out var broken));
        if (broken != null) throw new DesignToolException(broken);
        if (nodes.Count == 0)
        {
            Refuse("Nothing set", errors);
            return End(new StringBuilder(Counts(view)), false, [], "");
        }

        var asked = new StringBuilder();
        var set = new List<(StateItem Item, DevState State, string Note, List<StateItem> Parts)>();
        foreach (var node in nodes)
        {
            if (node is not JsonObject o) { errors.Add("not an object with " + string.Join(", ", StateFields)); continue; }
            var f = new Fields(o, "state");
            errors.AddRange(f.Others(StateFields).Select(x => $"no field '{x}' (there are {string.Join(", ", StateFields)})"));
            string Text(string key) => Try(errors, f.Where, () => f.Text(key)) ?? "";
            var parts = Try<bool?>(errors, f.Where, () => f.Flag("parts")) ?? false;
            var (key, said, note) = (Text("state"), Text("said"), Text("note"));
            var state = States.Parse(key.Replace(" ", "").Replace("in", "", StringComparison.OrdinalIgnoreCase));
            if (key.Length > 0 && state == null) errors.Add($"no state '{key}': idea, development, complete, backlog or ruledout");
            if (key.Length == 0 && (said + note).Length > 0) errors.Add("no state: idea, development, complete, backlog or ruledout");
            if (state is DevState.Complete or DevState.RuledOut && said.Length == 0) errors.Add($"{States.Key(state.Value)} is the user's to say: give said, their own words (or ask them, or give it to try with review)");
            var names = Try(errors, f.Where, () => f.Texts("page")) ?? [];
            if (names.Count == 0) errors.Add("no page");
            foreach (var name in names)
            {
                // One without a page of its own has a state all the same.
                if (view.Find(name) is not { } item)
                {
                    if (Pages.Find(name) is not { } page) { errors.Add(Pages.NoPage(name)); continue; }
                    if (view.Find(page.Id) is not { } its) { errors.Add($"{page.Id} has no state: only a thing's page has one"); continue; }
                    item = its;
                }
                if (key.Length == 0) asked.Append(Describe(view, item));
                if (state is { } s) set.Add((item, s, string.Join(". ", new[] { said, note }.Where(t => t.Length > 0)), parts ? [.. view.OpenBelow(item)] : []));
            }
        }
        foreach (var twice in set.GroupBy(s => s.Item.Id).Where(g => g.Count() > 1)) errors.Add($"{twice.Key} is there twice");

        // As it would be, then looked at: a thing and its parts can be set in one call.
        var entries = view.Entries.ToDictionary(StringComparer.Ordinal);
        var day = DateTime.Now.ToString("yyyy-MM-dd");
        foreach (var s in set)
            foreach (var i in s.Parts) entries[i.Id] = new(s.State, day, s.Note);
        // What is said of a thing itself goes before what its parent says.
        foreach (var s in set) entries[s.Item.Id] = new(s.State, day, s.Note);
        var after = new StateView(view.Tree, entries);
        foreach (var s in set.Where(s => s.State == DevState.Complete))
        {
            if (after.OpenChildrenOf(s.Item).ToList() is { Count: > 0 } open)
                errors.Add($"{s.Item.Id} can't be complete, {after.OpenWord(s.Item)}: {string.Join(", ", open.Select(c => $"{c.Id} ({States.Key(after.Shown(c))})"))}. Set those too, or parts=true sets all of them with it (only when that is what the user said)");
            foreach (var i in s.Parts.Prepend(s.Item))
                if (after.Own(i) == DevState.Complete && _store.Todos(i.Id) is { Count: > 0 } todos)
                    errors.Add($"{i.Id} can't be complete, its page has {ItemText.Counted(todos)}: {string.Join("; ", todos.Select(t => $"{t.Id} \"{Courier.Short(t.Title, 80)}\""))}. Finish what is done first");
        }
        Refuse("Nothing set", errors);

        var sb = new StringBuilder();
        if (set.Count > 0)
        {
            store.Write(entries);
            foreach (var s in set)
            {
                sb.Append(s.Item.Id).Append(": ").Append(States.Key(view.Shown(s.Item))).Append(" -> ").Append(States.Key(after.Shown(s.Item)));
                if (s.Parts.Count > 0) sb.Append($", with {s.Parts.Count} open part{(s.Parts.Count == 1 ? "" : "s")}: {string.Join(", ", s.Parts.Select(p => p.Id))}");
                sb.Append('\n');
            }
            foreach (var p in set.Select(s => s.Item.Parent).OfType<StateItem>().Distinct().Where(p => after.Shown(p) != view.Shown(p) && set.All(s => s.Item != p))) sb.Append(p.Id).Append(" shows ").Append(States.Key(after.Shown(p))).Append(" now\n");
            // In git with the pages, so this checkout's own.
            if (commit && paths.Own == null)
            {
                try { sb.Append("Committed ").Append(Git.Commit(paths.Root, [Path.GetRelativePath(paths.Root, paths.StateFile).Replace('\\', '/')], [], Courier.Short($"States: {string.Join(", ", set.Select(s => $"{s.Item.Id} {States.Key(s.State)}"))}", 200))).Append('\n'); }
                catch (DesignToolException e) { sb.Append("NOT COMMITTED, it is done on disk: ").Append(e.Message).Append('\n'); }
            }
        }
        return End(sb.Append(asked), false, [], "");
    }

    static string Counts(StateView view)
    {
        var sb = new StringBuilder();
        var order = States.ListOrder.Append(DevState.RuledOut).ToList();
        foreach (var area in view.Tree.Top.Select(i => i.Area).Distinct())
        {
            var items = view.Tree.InArea(area).ToList();
            var parts = items.SelectMany(i => i.Below).ToList();
            sb.Append(area).Append(": ").Append(string.Join(", ", order.Select(s => (s, n: items.Count(i => view.Shown(i) == s))).Where(x => x.n > 0).Select(x => $"{x.n} {States.Key(x.s)}")));
            if (parts.Count > 0) sb.Append($" (and {parts.Count(c => States.Resolved(view.Shown(c)))} of {parts.Count} parts resolved)");
            sb.Append('\n');
        }
        var top = view.Tree.Top;
        return sb.Append($"{top.Count(i => States.Resolved(view.Shown(i)))} of {top.Count} resolved (complete, backlog or ruled out). A page nobody set is in development when the game has it, else an idea.\n").ToString();
    }

    string Describe(StateView view, StateItem item)
    {
        var sb = new StringBuilder(item.Id).Append(" (").Append(item.Name).Append("): ").Append(States.Key(view.Shown(item)));
        if (view.Entries.TryGetValue(item.Id, out var e))
        {
            sb.Append(", ").Append(e.State == view.Shown(item) ? "" : $"recorded {States.Key(e.State)}, ").Append("set ").Append(e.Date);
            if (e.Note.Length > 0) sb.Append(", \"").Append(e.Note).Append('"');
        }
        else sb.Append(", never set");
        sb.Append(item.InBuild ? ", in the build" : ", not in the build");
        if (item.Parent != null) sb.Append(", part of ").Append(item.Parent.Id);
        sb.Append('\n');
        if (item.Children.Count > 0) sb.Append("  parts: ").Append(string.Join(", ", item.Children.Select(c => $"{c.Id} {States.Key(view.Shown(c))}"))).Append('\n');
        if (_store.Todos(item.Id) is { Count: > 0 } todos) sb.Append("  todos: ").Append(string.Join("; ", todos.Select(t => $"{t.Id} \"{Courier.Short(t.Title, 80)}\""))).Append('\n');
        return sb.ToString();
    }
}
