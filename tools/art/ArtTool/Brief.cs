//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  brief: what an agent has to know before it makes or changes something, in the one call it starts
//  with. art.cfg says where the game's own words stand:
//
//      [brief]
//      all = docs/art.md#Rules                        for whatever is made: sections of files, commas between
//      characters = docs/people.md#Look, docs/said.md    for a kind of [approved]
//
//      vfx = docs/effects.md#Words                     for effects (EffectBrief)
//
//  A section goes from its heading to the next of its level; without # the whole file. A heading may have commas
//  in it: the longest that is there is meant. What was too long to be told whole is said at the top.
//

using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Brief
{
    public static readonly Call Call = new("brief",
        "Before you make or change something, a mesh or an effect: the game's rules for its kind, the approved ones it has to stand beside with their sizes, triangles and colours, what was said of it and changed on it before, and a picture of them at one scale. For an effect its palette, how large and how long it may be, and the approved file to start from. Without a name: the kinds there are.",
        [
            new("what", ParamKind.Text, "a kind (characters), a mesh or an effect by name, a group of effects as the game's guide has it, or `effects`", Main: true),
            new("beside", ParamKind.List, "other approved ones than its kind's, by name"),
            new("size", ParamKind.Number, "a cell's height in pixels"),
            new("read", ParamKind.Text, "what an answer said is cut off, as it is written there: `docs/art.md:151..320`, or a section, `docs/art.md#Rules`"),
            .. Setting.Params,
            new("light", ParamKind.Text, "a level whose light the picture is in, as in `look`"),
            new("out", ParamKind.Text, "the .png to write"),
        ], Run);

    private const int MostLines = 150, MostShown = 12, MostRead = 300;

    private static Answer Run(Studio studio, Args args)
    {
        var game = studio.Game;
        if (args.Text("read") is { } read) return new Answer { Text = Rest(game, read) };
        var kinds = Approved.Kinds(game);
        var what = args.Text("what") ?? "";
        if (what.Length > 0 && !kinds.ContainsKey(what) && EffectBrief.Means(studio, what, args.From)) return EffectBrief.Run(studio, what, args);
        if (what.Length == 0)
            return new Answer { Text = (kinds.Count == 0 ? "this game names no approved meshes yet: art.cfg, [approved], a line a kind: `characters = zebra, lion`"
                : string.Join("\n", kinds.Select(k => $"{k.Key}: {string.Join(", ", k.Value)}"))) + $"\neffects{(Style.Of(game) is { } style ? $": {string.Join(", ", style.Groups.Select(g => g.Group).Distinct())}" : "")}\n`brief <kind, group or name>` has the rules, sizes and colours" };

        string? file = null;
        if (!kinds.ContainsKey(what))
            try { file = game.Mesh(what, args.From); }
            catch (ArtException) when (args.Has("beside")) { }
            catch (ArtException e) { throw new ArtException($"{e.Message}. For something new name its kind: {(kinds.Count > 0 ? string.Join(", ", kinds.Keys) : "none in art.cfg [approved] yet")}, or beside=<approved ones>"); }
        var names = args.List("beside") is { Length: > 0 } beside ? beside : kinds.TryGetValue(what, out var of) ? [.. of.Where(n => !n.Contains(':'))] : Approved.For(studio, file!, []);
        var kind = kinds.ContainsKey(what) ? what : kinds.FirstOrDefault(k => k.Value.Any(n => names.Contains(n, StringComparer.OrdinalIgnoreCase))).Key;
        var text = new StringBuilder();

        // ---- the game's words ----
        var left = MostLines;
        var cut = new List<string>();
        foreach (var key in new[] { "all", kind }.Where(k => k != null).Distinct())
            left -= Words(game, key!, text, left, cut);
        if (left == MostLines) text.Append("The game's rules are not named: art.cfg, [brief], `all = docs/art.md#Rules` and a line a kind.\n\n");

        // ---- the approved ----
        var approved = names.Select(n => studio.Model(n, args.From)).ToArray();
        if (approved.Length > 0)
        {
            var measures = approved.Select(Measures.Of).ToArray();
            text.Append($"## Approved{(kind != null ? $" {kind}" : "")}: it has to look made by the same hand\n");
            for (var i = 0; i < approved.Length; i++) text.Append($"- {Line(approved[i].Name, measures[i])}\n");
            text.Append($"Gradients of palette {approved[0].Source.Palette} they use, share of their surface: {Shares(measures)}\n");
        }
        else text.Append("No approved ones are named for this kind: art.cfg, [approved].\n");

        // ---- itself ----
        Model? own = null;
        if (file != null)
        {
            own = studio.Model(what, args.From);
            var measure = Measures.Of(own);
            text.Append($"\n## {own.Name} as it is now\n- {Line(own.Name, measure)}\n");
            if (Approved.Unlike(measure, [.. approved.Select(Measures.Of)]) is { Count: > 0 } unlike) text.Append($"- unlike them: {string.Join("; ", unlike)}\n");
            var (code, log, _) = Studio.Git(Path.GetDirectoryName(file)!, "log", "-6", "--date=short", "--format=%h %ad %s", "--", Path.GetFileName(file));
            if (code == 0 && log.Trim().Length > 0) text.Append($"- changed before: {string.Join("; ", log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))}\n");
        }
        text.Append($"\nThen: leave quads in rows, not triangles (`edit do=\"quads all\"` last), they are what the user can change by hand. `edit`{(own == null ? " a copy of the nearest approved one" : "")}, `look` it beside {(names.Length > 0 ? string.Join(' ', names.Take(3)) : "its neighbours")}, `check` it, and show it.");

        var answer = new Answer { Text = CutOff(cut) + text };
        Model[] shown = [.. approved.Take(MostShown), .. own != null ? new[] { own } : []];
        if (shown.Length == 0) return answer;
        var stage = new Stage
        {
            Lanes = [.. shown.Select(m => Stage.LaneOf(m, m == own ? m.Name + " now" : m.Name, new Args([], args.From), null))],
            Views = Stage.ViewsOf(args, shown.Length > 1 ? ["front34"] : ["front34", "back34"]), Apart = true, Height = Stage.HeightOf(args, shown.Length > 6 ? 480 : 620),
        };
        studio.Sheet(answer, stage.Rows(), $"brief_{(own?.Name ?? kind ?? "approved")}", args);
        return answer;
    }

    private static string Line(string name, Measures m) =>
        FormattableString.Invariant($"{name}: {m.Height:0.00} m high, {m.Triangles} triangles, a middling edge {m.Edge * 100f:0.#} cm, {m.Smooth * 100f:0} % shaded smooth, {m.Colours.Count} colours: {string.Join(", ", m.Colours.OrderByDescending(c => c.Value).Take(4).Select(c => FormattableString.Invariant($"{c.Key} {c.Value * 100f:0} %")))}");

    private static string Shares(Measures[] them)
    {
        var all = them.SelectMany(m => m.Colours).GroupBy(c => c.Key).Select(g => (g.Key, Share: g.Sum(c => c.Value) / them.Length, In: g.Count())).OrderByDescending(g => g.Share).ToArray();
        return Look.Few([.. all.Select(g => FormattableString.Invariant($"{g.Key} {(g.Share < 0.005f ? "<1" : $"{g.Share * 100f:0}")} %{(them.Length > 1 ? $" in {g.In}" : "")}"))], 24);
    }

    // What art.cfg names for a kind. Answers with how many lines it took.
    public static int Words(Game game, string key, StringBuilder text, int most, List<string> cut)
    {
        var pieces = game.Art.GetString("brief", key, "").Split(',');
        var took = 0;
        for (var i = 0; i < pieces.Length;)
        {
            var many = pieces[i].Contains('#') ? pieces.Length - i : 1;
            while (many > 1 && !HasHeading(game, string.Join(',', pieces[i..(i + many)]))) many--;
            var where = string.Join(',', pieces[i..(i + many)]).Trim();
            if (where.Length > 0) took += Section(game, where, text, most - took, cut);
            i += many;
        }
        return took;
    }

    // Told first: who reads on takes what stands there for the whole.
    public static string CutOff(List<string> cut) =>
        cut.Count == 0 ? "" : $"CUT OFF, read the rest: {string.Join("; ", cut)}. (art.cfg [brief] can name the sections that matter: `file.md#Heading`)\n\n";

    // For who has no other way to a file than these calls: lines, a section or the whole of one of the game's texts.
    private static string Rest(Game game, string where)
    {
        var text = new StringBuilder();
        var lines = System.Text.RegularExpressions.Regex.Match(where, @"^(.+):(\d+)\.\.(\d+)$");
        var name = (lines.Success ? lines.Groups[1].Value : where.Split('#')[0]).Trim();
        var path = Path.GetFullPath(Path.Combine(game.Root, name));
        if (!path.StartsWith(Path.GetFullPath(game.Root), StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path) is not (".md" or ".txt")) throw new ArtException($"read={where}: a text (.md, .txt) in the game's folder, as [brief] in art.cfg names them");
        if (!File.Exists(path)) throw new ArtException($"read={where}: {name} is not there");
        if (!lines.Success)
        {
            var cut = new List<string>();
            Section(game, where, text, MostRead, cut);
            return text.ToString().TrimEnd();
        }
        var all = File.ReadAllLines(path);
        var (from, to) = (Math.Max(int.Parse(lines.Groups[2].Value), 1), Math.Min(int.Parse(lines.Groups[3].Value), all.Length));
        var last = to - from < MostRead ? to : from - 1 + Whole(all, from - 1, MostRead);
        for (var i = from; i <= last; i++) text.Append(all[i - 1]).Append('\n');
        if (last < to) text.Append($"... the rest: `brief read={name}:{last + 1}..{to}`");
        return text.ToString().TrimEnd();
    }

    private static bool HasHeading(Game game, string where)
    {
        var hash = where.IndexOf('#');
        var path = Path.Combine(game.Root, where[..hash].Trim());
        return File.Exists(path) && Heading(File.ReadAllLines(path), where[(hash + 1)..].Trim()) >= 0;
    }

    private static int Heading(string[] lines, string heading) =>
        Array.FindIndex(lines, l => l.StartsWith('#') && l.TrimStart('#').Trim().Equals(heading, StringComparison.OrdinalIgnoreCase));

    private static int Section(Game game, string where, StringBuilder text, int most, List<string> cut)
    {
        var hash = where.IndexOf('#');
        var name = hash < 0 ? where : where[..hash].Trim();
        var path = Path.Combine(game.Root, name);
        if (!File.Exists(path)) { text.Append($"art.cfg [brief] names {name}, which is not there\n\n"); return 1; }
        var lines = File.ReadAllLines(path);
        var (from, to) = (0, lines.Length);
        if (hash >= 0)
        {
            var heading = where[(hash + 1)..].Trim();
            from = Heading(lines, heading);
            if (from < 0) { text.Append($"art.cfg [brief] names {where}, but {name} has no heading `{heading}`\n\n"); return 1; }
            var level = lines[from].TakeWhile(c => c == '#').Count();
            var next = Array.FindIndex(lines, from + 1, l => l.StartsWith('#') && l.TakeWhile(c => c == '#').Count() <= level);
            if (next >= 0) to = next;
        }
        while (to > from && lines[to - 1].Trim().Length == 0) to--;
        var shown = most >= to - from ? to - from : Whole(lines, from, most);
        for (var i = from; i < from + shown; i++) text.Append(lines[i]).Append('\n');
        if (shown < to - from)
        {
            if (shown > 0) text.Append($"... the rest: `brief read={name}:{from + shown + 1}..{to}`\n");
            var unseen = lines[(from + shown)..to].Where(l => l.StartsWith('#')).Select(l => l.TrimStart('#').Trim()).ToArray();
            cut.Add($"{where}, {shown} of its {to - from} lines are here, the rest by `brief read={name}:{from + shown + 1}..{to}`{(unseen.Length > 0 ? $" ({Look.Few(unseen, 8)})" : "")}");
        }
        if (shown > 0) text.Append('\n');
        return shown;
    }

    // How many of these lines to show, `most` or a few less: up to the end of a paragraph or a point of a list, else of a sentence, and no
    // heading without a word under it.
    private static int Whole(string[] lines, int from, int most)
    {
        if (most <= 0) return 0;
        bool Begins(int i) => i >= lines.Length || lines[i].TrimStart() is var l && (l.Length == 0 || l[0] is '#' or '|' || System.Text.RegularExpressions.Regex.IsMatch(l, @"^([-*+]|\d+[.)])\s"));
        var shown = most;
        while (shown > most / 2 && !Begins(from + shown)) shown--;
        if (shown <= most / 2) for (shown = most; shown > 1 && !lines[from + shown - 1].TrimEnd().EndsWith('.'); shown--) { }
        if (shown <= 1) shown = most;                   // one sentence as long as that
        while (shown > 0 && lines[from + shown - 1].TrimStart() is var last && (last.Length == 0 || last[0] == '#')) shown--;
        return shown;
    }
}
