//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Calls one after the other of which one could have done all: the third of them has a line at its end with that call, ready to be
//  copied. Of a run once, however long it gets; a call of another kind between them, or a quarter of an hour, ends it. And the
//  line that the first answer of a running program has, for whoever begins without the guide.
//

using System.Text.Json.Nodes;

namespace NoZ.Art;

public sealed class Runs
{
    public const int Few = 3;
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(15);

    public const string First = "hint: one call does several: `look a,b,c shots=\"front; run:4 left close=LeftArm\"` a row a mesh or version and a picture a shot, `look zebra bend=LeftArm:45,90,120,160`, `edit zebra do=\"..\" do=\"..\"` or do=<file> many steps, `edit .. try=\"smooth=4|7|15\"` a row a value with nothing written, `check`, `rig` and `compare` with since=. No script is needed for these; `guide` has the page of each kind of work, `help <call>` all a call takes";

    // What a run may differ in, and what of a picture does not make it another one.
    private static readonly string[] Sides = ["view", "clip", "frame", "close", "shots"], Aside = ["out", "size"];

    private sealed record Made(string Name, string Mesh, Dictionary<string, string> Args, string[] Steps, DateTime At);

    private readonly List<Made> _last = [];                     // under its own lock: calls that read run side by side
    private readonly Dictionary<string, string> _told = [];     // by the kind of run, which one had its line

    // A call that was done. Answers with its line, null: none.
    public string? After(string name, JsonObject values, DateTime at)
    {
        if (name is not ("look" or "edit")) { lock (_last) if (!Calls.Reads(name)) _last.Clear(); return null; }
        var args = new Args(values, "");
        var all = values.Where(v => v.Key is not ("mesh" or "do") && !Aside.Contains(v.Key)).ToDictionary(v => v.Key, v => args.Text(v.Key) ?? "");
        var made = new Made(name, args.Text("mesh") ?? "", all, args.Lines("do"), at);
        lock (_last)
        {
            if (_last.Count > 0 && at - _last[^1].At > Pause) { _last.Clear(); _told.Clear(); }
            _last.Add(made);
            if (_last.Count > 40) _last.RemoveAt(0);
            return name == "edit" ? Steps(made) : Tried(made) ?? Meshes(made) ?? Views(made);
        }
    }

    private string? Once(string kind, string run, bool enough, Func<string> say)
    {
        if (_told.TryGetValue(kind, out var known) && known != run) _told.Remove(kind);
        return enough && _told.TryAdd(kind, run) ? "hint: " + say() : null;
    }

    private static string Of(Dictionary<string, string> args, params string[] without) => string.Join(' ', args.Where(a => !without.Contains(a.Key)).OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => $"{a.Key}={Quoted(a.Value)}"));

    private static string Quoted(string text) => text.IndexOfAny([' ', ';', '|']) >= 0 ? $"\"{text}\"" : text;

    private static string Joined(params string[] words) => string.Join(' ', words.Where(w => w.Length > 0));

    // The last ones for which it holds, the latest last.
    private List<Made> Back(Func<Made, bool> fits) => [.. Enumerable.Reverse(_last).TakeWhile(fits).Reverse()];

    // Versions of one mesh, or meshes, each looked at by itself in the same way.
    private string? Meshes(Made last)
    {
        var how = Of(last.Args);
        var names = Back(m => m.Name == "look" && Of(m.Args) == how).Select(m => m.Mesh).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (last.Args.ContainsKey("bend") || last.Args.ContainsKey("sheet") || names.Any(n => n.Contains(','))) return null;
        return Once("meshes", how, names.Length >= Few, () => $"these {names.Length} in one picture, a row each: `{Joined("look", string.Join(',', names), how)}`");
    }

    // One mesh from several sides, at several frames, each a call.
    private string? Views(Made last)
    {
        if (last.Args.ContainsKey("bend") || last.Args.ContainsKey("sheet") || last.Args.ContainsKey("film")) return null;
        var how = Of(last.Args, Sides);
        var its = Back(m => m.Name == "look" && m.Mesh.Equals(last.Mesh, StringComparison.OrdinalIgnoreCase) && Of(m.Args, Sides) == how);
        var shots = its.SelectMany(Shots).Distinct().ToArray();
        return Once("views", last.Mesh + " " + how, its.Select(m => Of(m.Args)).Distinct().Count() >= Few && shots.Length >= Few, () => $"these {shots.Length} in one picture: `{Joined("look", last.Mesh, $"shots=\"{string.Join("; ", shots)}\"", how)}`");
    }

    // A call's pictures, each as `shots` has it. A whole clip without a frame is a sheet of its own: none.
    private static IEnumerable<string> Shots(Made of)
    {
        string Text(string name) => of.Args.GetValueOrDefault(name, "");
        var close = Text("close") is { Length: > 0 } on ? " close=" + on : "";
        if (Text("shots") is { Length: > 0 } shots) return shots.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => s.Contains("close=", StringComparison.Ordinal) ? s : s + close);
        var clip = Text("clip");
        if (clip.Length > 0 && Text("frame").Length == 0 || clip.Contains(',')) return [];
        var at = clip.Length > 0 ? $"{clip}:{Text("frame")} " : "";
        return (Text("view") is { Length: > 0 } views ? views : "front34").Split(',').Select(v => at + v + close);
    }

    // Edits of one step each, with nothing looked at between them.
    private string? Steps(Made last)
    {
        var its = Back(m => m.Name == "edit" && m.Mesh.Equals(last.Mesh, StringComparison.OrdinalIgnoreCase) && m.Steps.Length == 1 && !m.Args.ContainsKey("undo") && !m.Args.ContainsKey("try"));
        return Once("steps", last.Mesh, its.Count >= Few, () => $"many steps are one edit, all or none, with one picture: `edit {last.Mesh} {string.Join(' ', its.TakeLast(6).Select(m => $"do=\"{m.Steps[0]}\""))}`, or do=<name>.steps, a step a line");
    }

    // The same view after each edit: a value looked for.
    private string? Tried(Made last)
    {
        var how = Of(last.Args);
        var edits = new List<Made>();
        var pairs = 0;
        for (var i = _last.Count - 1; i >= 0; i--)
        {
            if (_last[i] is var m && !m.Mesh.Equals(last.Mesh, StringComparison.OrdinalIgnoreCase)) break;
            if (m.Name == "look") { if (Of(m.Args) != how) break; continue; }
            if (m.Steps.Length == 0) continue;                  // an undo alone
            if (i + 1 < _last.Count && _last[i + 1].Name == "look") pairs++;
            edits.Insert(0, m);
        }
        return Once("tried", last.Mesh + " " + how, pairs >= Few, () =>
        {
            var shots = Shots(last).ToArray() is { Length: > 0 } some ? $" shots=\"{string.Join("; ", some)}\"" : "";
            return Differs([.. edits.TakeLast(6).Select(m => string.Join("; ", m.Steps))]) is var (step, tries)
                ? $"values of one step beside each other, with nothing written and no undo: `edit {last.Mesh} do=\"{step}\" try=\"{tries}\"{shots}`"
                : $"after each edit the same picture: an edit has its own, before and after (view=, close=), and one step with several values is one call with a row each, `edit {last.Mesh} do=\"{edits[^1].Steps[^1]}\" try=\"<option>=a|b|c\"{shots}`";
        });
    }

    // The same steps but for the value of one option; null: they differ otherwise.
    private static (string Step, string Tries)? Differs(string[] steps)
    {
        var words = steps.Select(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        if (words.Any(w => w.Length != words[0].Length)) return null;
        var at = Enumerable.Range(0, words[0].Length).Where(i => words.Any(w => w[i] != words[0][i])).ToArray();
        if (at.Length != 1 || words.Any(w => w[at[0]].IndexOf('=') < 1) || words.Select(w => w[at[0]].Split('=')[0]).Distinct().Count() > 1) return null;
        var option = words[0][at[0]].Split('=')[0];
        return (steps[^1], $"{option}={string.Join('|', words.Select(w => w[at[0]][(option.Length + 1)..].TrimEnd(';')).Distinct())}");
    }
}
