//
//  A garment recipe changed by one line at a time (`garment set`, `garment try --set`, a re-mirror
//  keeping the other side's own settings). A line is a recipe line as the recipe writes it, merged
//  into the line it names, or a `no` line that drops one:
//
//      fit gap=0.006 min=0.002                 the `fit` line's gap and min; the rest of it kept
//      place turn="-6 0 0"                     place's turn (offset and scale kept)
//      hold bone=Head rim=1.06                 the hold (made when there is none)
//      lay bone=LeftFoot where="plane 0 0.062 -0.03 0 -0.92 0.39" at=0.39   the LeftFoot lay (made when none)
//      part 0 scale="1.05 0.87 1.18"           part 0's line in `parts` (made when none)
//      region shoulders through=0.003         a region of `limits`
//      skirt below=0.56                        the skirt in `skin`
//      drape on=0.03                           the drape in `skin` (made when none: drape arms="LeftArm RightArm")
//      touch LeftEar* RightEar*                the touch list, replaced
//      open bones="LeftEar* RightEar*" margin=0.008   the opening for those bones (made when none)
//      at=#null                                a property dropped (lay bone=LeftFoot at=#null)
//      no hold | no lay bone=LeftFoot | no part 2 | no region shoulders | no skirt | no drape | no touch | no open [bones="..."]
//
//  The recipe is written again from what it parses to (GarmentRecipe), so a line that does not
//  read is refused with the reader's message and the recipe is left as it was.
//

using System.Text;

namespace MeshConvert.Garment;

public static class RecipeLines
{
    // A line's words: a quoted string is one word with its quotes; key=value one word.
    public static List<string> Words(string line)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '\\' && quoted && i + 1 < line.Length) { sb.Append(c).Append(line[++i]); continue; }
            if (c == '"') quoted = !quoted;
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (sb.Length > 0) words.Add(sb.ToString());
                sb.Clear();
                continue;
            }
            sb.Append(c);
        }
        if (quoted) throw new ArgumentException($"recipe line `{line}`: a quote not closed");
        if (sb.Length > 0) words.Add(sb.ToString());
        return words;
    }

    // `text` split at `;` outside quotes (several lines in one argument).
    public static List<string> Split(string text)
    {
        var parts = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        foreach (var c in text)
        {
            if (c == '"') quoted = !quoted;
            if (c == ';' && !quoted)
            {
                if (sb.ToString().Trim().Length > 0) parts.Add(sb.ToString().Trim());
                sb.Clear();
                continue;
            }
            sb.Append(c);
        }
        if (sb.ToString().Trim().Length > 0) parts.Add(sb.ToString().Trim());
        return parts;
    }

    // Is this a recipe line (some word key=value, or `no ...`, or `touch ...`) rather than an
    // adjust command's words (`place turn -6 0 0`, `hold Head --rim 1.06`)?
    public static bool IsRecipeLine(string line)
    {
        var words = Words(line);
        return words.Count > 0 && (words[0] is "no" or "touch" || words.Skip(1).Any(w => !w.StartsWith('"') && w.Contains('=')));
    }

    private static string Unquote(string w) => w.Length >= 2 && w[0] == '"' && w[^1] == '"' ? w[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\") : w;

    private static (string Key, string Value)? Prop(string w)
    {
        if (w.StartsWith('"')) return null;
        var eq = w.IndexOf('=');
        return eq > 0 ? (w[..eq], w[(eq + 1)..]) : null;
    }

    // The recipe's line `name` with the line's properties (and arguments) merged in.
    private static string Merge(string target, List<string> given, bool replaceArgs)
    {
        var words = Words(target.Trim());
        var open = words.Count > 0 && words[^1] == "{";
        if (open) words.RemoveAt(words.Count - 1);
        var args = new List<string>();
        var props = new List<(string Key, string Value)>();
        foreach (var w in words.Skip(1))
            if (Prop(w) is { } p) props.Add(p);
            else args.Add(w);
        var newArgs = new List<string>();
        foreach (var w in given.Skip(1))
        {
            if (Prop(w) is not { } p) { newArgs.Add(w); continue; }
            props.RemoveAll(x => x.Key == p.Key);
            if (p.Value != "#null") props.Add(p);
        }
        if (replaceArgs || newArgs.Count > 0) args = newArgs;
        var indent = target[..(target.Length - target.TrimStart().Length)];
        return indent + string.Join(' ', new[] { words[0] }.Concat(args).Concat(props.Select(p => $"{p.Key}={p.Value}"))) + (open ? " {" : "");
    }

    private static string Bones(string? list) => string.Join(' ', (list ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string? Get(List<string> words, string key) => words.Select(Prop).FirstOrDefault(p => p?.Key == key)?.Value is { } v ? Unquote(v) : null;

    // The recipe's text with `line` applied; what it did, in a few words.
    public static (string Text, string Said) Apply(string text, string line)
    {
        var given = Words(line);
        if (given.Count == 0) throw new ArgumentException("an empty recipe line");
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        var remove = given[0] == "no";
        if (remove) given.RemoveAt(0);
        if (given.Count == 0) throw new ArgumentException("no <hold|lay bone=B|part n|region name|skirt|touch>");
        var name = given[0];
        string Head(int i) => Words(lines[i].Trim()) is { Count: > 0 } w ? w[0] : "";
        int Depth(int upto)
        {
            var depth = 0;
            for (var i = 0; i < upto; i++) depth += lines[i].Count(c => c == '{') - lines[i].Count(c => c == '}');
            return depth;
        }
        // The block a line of this kind lives in, and how one is told from another of its kind.
        string? block = name switch { "part" => "parts", "region" => "limits", "skirt" or "drape" or "edit" => "skin", _ => null };
        Func<List<string>, bool> same = name switch
        {
            "lay" => w => Get(w, "bone") is var b && (b == null || b == Get(given, "bone")) && (Get(given, "part") == null || Get(w, "part") == Get(given, "part")),
            "part" or "region" => w => w.Count > 1 && given.Count > 1 && Unquote(w[1]) == Unquote(given[1]),
            "open" => w => Get(given, "bones") is not { } b || Bones(Get(w, "bones")) == Bones(b),
            _ => _ => true,
        };
        if (name is "lay" && Get(given, "bone") == null) throw new ArgumentException("lay bone=<Bone> ...: the lay is found by its bone");
        if (name is "painted" or "moved" or "written" or "version") throw new ArgumentException($"{name}: not a setting (the tool keeps it)");
        var at = -1;
        for (var i = 0; i < lines.Count; i++)
        {
            if (Head(i) != name) continue;
            var depth = Depth(i);
            if (block == null ? depth != 0 : depth != 1) continue;
            if (block != null)
            {
                var opener = Enumerable.Range(0, i).LastOrDefault(j => Depth(j) == 0 && lines[j].TrimEnd().EndsWith('{'));
                if (Head(opener) != block) continue;
            }
            if (same(Words(lines[i].Trim()))) { at = i; break; }
        }
        string said;
        if (remove)
        {
            if (at < 0) return (text, $"no {name}: there was none");
            if (lines[at].TrimEnd().EndsWith('{')) throw new ArgumentException($"no {name}: it holds a block; change it instead");
            lines.RemoveAt(at);
            said = $"dropped: {string.Join(' ', given)}";
        }
        else if (at >= 0)
        {
            var before = lines[at].Trim();
            lines[at] = Merge(lines[at], given, name == "touch");
            said = $"{before}  ->  {lines[at].Trim()}";
        }
        else
        {
            var made = string.Join(' ', given.Where(w => Prop(w) is not { } p || p.Value != "#null"));
            if (block != null)
            {
                var open = Enumerable.Range(0, lines.Count).FirstOrDefault(i => Depth(i) == 0 && Head(i) == block && lines[i].TrimEnd().EndsWith('{'), -1);
                if (open < 0)
                {
                    if (block == "skin")
                    {
                        var skin = lines.FindIndex(l => Words(l.Trim()) is { Count: > 0 } w && w[0] == "skin");
                        if (skin < 0) throw new ArgumentException("the recipe has no skin line");
                        lines[skin] = lines[skin].TrimEnd() + " {";
                        lines.Insert(skin + 1, "}");
                        open = skin;
                    }
                    else
                    {
                        var before = lines.FindIndex(l => Words(l.Trim()) is { Count: > 0 } w && w[0] is "limits" or "skin");
                        if (before < 0) before = lines.Count;
                        lines.Insert(before, block + " {");
                        lines.Insert(before + 1, "}");
                        open = before;
                    }
                }
                var close = open + 1;
                for (var depth = 1; close < lines.Count; close++)
                {
                    depth += lines[close].Count(c => c == '{') - lines[close].Count(c => c == '}');
                    if (depth == 0) break;
                }
                lines.Insert(close, "    " + made);
            }
            else
            {
                // After the last line of its kind, else where the recipe writes it: before `fit`.
                var last = lines.FindLastIndex(l => Words(l.Trim()) is { Count: > 0 } w && w[0] == name);
                var fit = lines.FindIndex(l => Words(l.Trim()) is { Count: > 0 } w && w[0] == "fit");
                lines.Insert(last >= 0 ? last + 1 : fit >= 0 ? fit : lines.Count, made);
            }
            said = $"added: {made}";
        }
        var result = string.Join('\n', lines);
        var recipe = GarmentRecipe.Parse(result, "the recipe with `" + line + "`");
        return (recipe.Write(), said);
    }
}
