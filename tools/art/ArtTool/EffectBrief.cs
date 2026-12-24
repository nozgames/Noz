//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  brief for an effect: how one is made (EFFECTS.md), the game's palette, what its group may be, least
//  and most, and what the user said of such; the nearest approved ones in one picture; and the file to
//  start from.
//

using System.Text;

namespace NoZ.Art;

public static class EffectBrief
{
    private const int MostShown = 4, MostLines = 60;

    // The groups a text means, the whole name before a part of it; an effect's own by art.cfg.
    private static string[] GroupsOf(Style? style, string what)
    {
        if (style == null) return [];
        var all = style.Groups.Select(g => g.Group).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return all.Where(g => g.Equals(what, StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } one ? one : [.. all.Where(g => g.Contains(what, StringComparison.OrdinalIgnoreCase))];
    }

    // Whether it is asked for an effect: a group of the guide, an effect, one art.cfg has a group for already.
    public static bool Means(Studio studio, string what, string from) =>
        what.Equals("effect", StringComparison.OrdinalIgnoreCase) || what.Equals("effects", StringComparison.OrdinalIgnoreCase) || what.EndsWith(".vfx3d", StringComparison.OrdinalIgnoreCase)
        || studio.Game.IsEffect(what, from) || Setting.Own(studio.Game.Art, what, "group") != null || GroupsOf(Style.Of(studio.Game), what).Length > 0;

    public static Answer Run(Studio studio, string what, Args args)
    {
        var (game, art) = (studio.Game, studio.Game.Art);
        var style = Style.Of(game);
        string? file = null;
        try { file = game.Effect(what, args.From); } catch (ArtException) { }
        var name = Path.GetFileNameWithoutExtension(what);
        var groups = GroupsOf(style, Setting.Own(art, name, "group") ?? what);
        var text = new StringBuilder(Calls.Read("EFFECTS.md")).Append("\n\n");

        // ---- the game's words ----
        if (style == null) text.Append("The game's own guide is not named: art.cfg, [vfx], `guide = docs/effects.md`, with its palette and the limits of its groups.\n\n");
        else
        {
            if (style.Palette.Count > 0)
            {
                text.Append($"## The palette ({style.File})\n");
                foreach (var family in style.Palette.GroupBy(p => p.Family))
                    text.Append($"- {family.Key}: {string.Join("; ", family.Select(p => $"{p.Name} {Hex(p.Value)} {p.For}"))}\n");
                text.Append('\n');
            }
            var rows = groups.Length > 0 ? style.Groups.Where(g => groups.Contains(g.Group, StringComparer.OrdinalIgnoreCase)).ToArray() : [.. style.Groups];
            if (rows.Length > 0)
            {
                text.Append($"## {(groups.Length > 0 ? "How strong it may be" : "The groups: name one for its limits and neighbours")}; open: nobody has judged it, ask or measure it beside its neighbours\n");
                if (groups.Length > 0) text.Append($"{style.Head}\n{string.Join("\n", rows.Select(r => r.Line))}\n\n");
                else text.Append(string.Join(", ", rows.Select(r => r.Group).Distinct())).Append("\n\n");
            }
        }
        var left = MostLines;
        foreach (var key in new[] { "vfx" }.Concat(groups))
            foreach (var section in art.GetString("brief", key, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                left -= Brief.Words(game, section, text, left);
        if (style != null && left == MostLines && style.Lines.Where(l => l.StartsWith("## ", StringComparison.Ordinal)).Select(l => l[3..].Trim()).Where(h => !h.Contains("palette", StringComparison.OrdinalIgnoreCase) && !h.Contains("groups", StringComparison.OrdinalIgnoreCase)).ToArray() is { Length: > 0 } headings)
            text.Append($"Read in {style.File} too: {string.Join(", ", headings)}. (`[brief] vfx = {style.File}#{headings[0]}` in art.cfg puts a section here.)\n\n");

        // ---- the approved ones, the nearest first ----
        var places = style?.Groups.Where(g => groups.Contains(g.Group, StringComparer.OrdinalIgnoreCase)).SelectMany(g => g.Seen).Select(s => s.Distance).ToHashSet() ?? [];
        var near = new List<string>(args.List("beside"));
        var missing = new List<string>();
        if (near.Count == 0 && style != null)
        {
            var all = game.Effects().Select(f => (File: f, Name: Path.GetFileNameWithoutExtension(f)))
                .Select(f => (f.File, f.Name, Rows: style.RowsOf(Setting.Own(art, f.Name, "group") ?? "")))
                .Where(f => f.Rows.Any(r => r.Approved != null))
                .OrderByDescending(f => groups.Contains(f.Rows[0].Group, StringComparer.OrdinalIgnoreCase)).ThenByDescending(f => f.Rows.SelectMany(r => r.Seen).Count(s => places.Contains(s.Distance)));
            foreach (var one in all)
            {
                if (near.Count == MostShown) break;
                if (file != null && one.File == file) continue;
                try { studio.Effect(one.Name + "@approved", args); near.Add(one.Name + "@approved"); }
                catch (ArtException) { missing.Add(one.Name); }
            }
        }
        var answer = new Answer();
        string[] shown = [.. near.Take(MostShown), .. file != null ? new[] { what } : []];
        if (shown.Length > 0)
        {
            var look = EffectSheet.Look(studio, shown, args);
            text.Append($"## {(near.Count > 0 ? "Approved: it has to look made by the same hand" : "")}{(file != null ? $"{(near.Count > 0 ? "; " : "")}{name} as it is now" : "")}\n{look.Text}\n");
            answer.Pictures.AddRange(look.Pictures);
        }
        if (near.Count == 0) text.Append($"No approved effect is known: a group in the guide has a commit under Approved, and art.cfg says which group an effect is in (`[vfx {name}]`, `group = ...`). Or name some: beside=.\n");
        if (missing.Count > 0) text.Append($"approved, but not a file at that commit: {string.Join(", ", missing)}\n");
        if (file != null)
        {
            var (code, log, _) = Studio.Git(Path.GetDirectoryName(file)!, "log", "-6", "--date=short", "--format=%h %ad %s", "--", Path.GetFileName(file));
            if (code == 0 && log.Trim().Length > 0) text.Append($"changed before: {string.Join("; ", log.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))}\n");
        }

        // ---- how to begin ----
        var from = near.Count > 0 ? near[0].Split('@')[0] : null;
        text.Append(file != null ? $"\nThen: change {game.Short(file)}, " : from != null ? $"\nThen: start from a copy of {game.Short(game.Effect(from, args.From))}, " : "\nThen: write the .vfx3d, ");
        if (Setting.Own(art, name, "group") == null) text.Append($"give it a section in art.cfg (`[vfx <name>]`: {(style != null ? $"group = {(groups.Length > 0 ? groups[0] : "...")}, " : "")}owner, at, up), ");
        text.Append($"`look` it{(from != null ? $" with neighbour={from}" : "")}, `check` it, and show it.");
        answer.Text = text.ToString();
        return answer;
    }

    private static string Hex(System.Numerics.Vector4 c) => $"#{(int)MathF.Round(c.X * 255f):X2}{(int)MathF.Round(c.Y * 255f):X2}{(int)MathF.Round(c.Z * 255f):X2}";
}
