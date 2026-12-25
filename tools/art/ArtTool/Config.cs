//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  config: a section of the game's art.cfg, read and written by a call: where a drawing's views lie, what a clip can't say
//  itself, what is ready. The file stays as somebody wrote it, its comments and its order too.
//

using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static class Config
{
    public static readonly Call Call = new("config",
        "The game's art.cfg, what these calls go by: alone its sections, one section's lines, or `set` to write some. What may stand there: `guide` of the thing it is about (drawing, ready, motion, new).",
        [
            new("section", ParamKind.Text, "without its brackets: `sheet`, `motion zebra:cheer`, `needs okapi*`", Main: true),
            new("set", ParamKind.List, "lines to write there, `key = value` each; a key that is there gets the new value, a section that isn't is made"),
            new("remove", ParamKind.List, "keys to take out of it"),
        ], Run);

    private static readonly Regex Head = new(@"^\s*\[(.+?)\]\s*$");

    private static Answer Run(Studio studio, Args args)
    {
        var file = Path.Combine(studio.Game.Root, "art.cfg");
        var text = File.Exists(file) ? File.ReadAllText(file) : "";
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').ToList();
        if (args.Text("section")?.Trim().Trim('[', ']') is not { Length: > 0 } section)
            return new Answer { Text = lines.Select(l => Head.Match(l)).Where(m => m.Success).Select(m => $"[{m.Groups[1].Value}]").ToArray() is { Length: > 0 } heads ? string.Join("\n", heads) : "art.cfg has no section yet" };
        var (first, end) = Of(lines, section);
        // One text with several lines, too: a value has commas and `;` of its own.
        string[] set = [.. (args.Node("set") is System.Text.Json.Nodes.JsonArray list ? list.Select(n => (string)n!) : [args.Text("set") ?? ""]).SelectMany(l => l.Split('\n')).Select(l => l.Trim()).Where(l => l.Length > 0)];
        var remove = args.List("remove");
        if (set.Length == 0 && remove.Length == 0) return first < 0 ? throw new ArtException($"art.cfg has no [{section}]; `config` alone lists its sections") : new Answer { Text = string.Join("\n", lines[first..end]).TrimEnd() };

        foreach (var line in set) if (line.StartsWith('[') || line.IndexOf('=') <= 0) throw new ArtException($"set: `{line}` is no `key = value`");
        if (first < 0)
        {
            if (remove.Length > 0) throw new ArtException($"art.cfg has no [{section}]");
            if (lines is [""]) lines.Clear(); else lines.Add("");
            lines.Add($"[{section}]");
            (first, end) = (lines.Count - 1, lines.Count);
        }
        static string KeyOf(string line) => line.TrimStart().StartsWith('#') || line.IndexOf('=') is not (> 0 and var at) ? "" : line[..at].Trim();
        var last = end;
        while (last > first + 1 && lines[last - 1].Trim().Length == 0) last--;
        foreach (var key in remove)
            if (lines.FindIndex(first + 1, last - first - 1, l => KeyOf(l).Equals(key, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at) { lines.RemoveAt(at); last--; }
            else throw new ArtException($"[{section}] has no `{key}`");
        foreach (var line in set)
            if (lines.FindIndex(first + 1, last - first - 1, l => KeyOf(l).Equals(KeyOf(line), StringComparison.OrdinalIgnoreCase)) is >= 0 and var at) lines[at] = line;
            else lines.Insert(last++, line);
        var made = string.Join(text.Contains("\r\n") ? "\r\n" : "\n", lines) + (text.Contains("\r\n") ? "\r\n" : "\n");
        File.WriteAllText(file, made, new UTF8Encoding(false));
        return new Answer { Text = "art.cfg:\n" + string.Join("\n", lines[first..last]) };
    }

    // From its heading to the next one; -1: it isn't there.
    private static (int First, int End) Of(List<string> lines, string section)
    {
        var first = lines.FindIndex(l => Head.Match(l) is { Success: true } head && head.Groups[1].Value.Trim().Equals(section, StringComparison.OrdinalIgnoreCase));
        if (first < 0) return (-1, -1);
        var next = lines.FindIndex(first + 1, l => Head.IsMatch(l));
        return (first, next < 0 ? lines.Count : next);
    }
}
