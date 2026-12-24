//
//  Where a first-person clip's fingers come from: its `.keys` recipe beside the arms
//  (assets/viewmodel/arms/<gun>.keys). A clip's `left { k <ms> <hold> }` / `right { ... }` keys name
//  holds declared at the top (`right grip on=gun ... { fingers wrap }`): the fingers are the hold's,
//  so `hand fix` refuses such a clip and names the key and the hold's line instead.
//

using System.Globalization;
using System.Text.RegularExpressions;

namespace MeshConvert.Hands;

public sealed class HandKeys
{
    public sealed class Key
    {
        public string Hand = "", Hold = "", HoldText = "";
        public double Ms;
        public int HoldLine;
    }

    public string File = "";
    public bool InRecipe;                                       // the clip has its own block in the file
    public List<Key> Keys = [];
    public List<(string Hand, string Hold, int Line, string Text)> Holds = [];   // every hold the gun declares

    // The key in force at a time for a hand: the last at or before it.
    public Key? At(string hand, double ms) => Keys.Where(k => k.Hand == hand && k.Ms <= ms + 0.5).OrderBy(k => k.Ms).LastOrDefault()
        ?? Keys.Where(k => k.Hand == hand).OrderBy(k => k.Ms).FirstOrDefault();

    // The recipe a first-person clip is made from, or its gun's (`<gun>.keys`, whose holds its hands
    // take) when it has no block of its own; null when there is none beside the mesh.
    public static HandKeys? Find(string mesh, string clip)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mesh))!, "arms");
        if (!Directory.Exists(folder)) return null;
        var files = Directory.GetFiles(folder, "*.keys").OrderBy(f => f, StringComparer.Ordinal).ToList();
        var gunFile = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f) == clip.Split('_')[0]);
        foreach (var file in files.OrderBy(f => f == gunFile ? 0 : 1))
        {
            var lines = System.IO.File.ReadAllLines(file);
            var start = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"^\s*clip\s+{Regex.Escape(clip)}(\s|\{{|$)"));
            if (start < 0 && file != gunFile) continue;
            var found = new HandKeys { File = Path.GetRelativePath(Project.Current.Root, file).Replace('\\', '/'), InRecipe = start >= 0 };
            var holds = new Dictionary<string, (int Line, string Text)>();
            for (var i = 0; i < (start < 0 ? lines.Length : start); i++)
            {
                var m = Regex.Match(lines[i], @"^\s*(left|right)\s+(\w+)\s+on=");
                if (!m.Success) continue;
                holds[$"{m.Groups[1].Value} {m.Groups[2].Value}"] = (i + 1, lines[i].Trim());
                found.Holds.Add((m.Groups[1].Value, m.Groups[2].Value, i + 1, lines[i].Trim()));
            }
            if (start < 0) return found;
            var depth = 0;
            string? hand = null;
            for (var i = start; i < lines.Length; i++)
            {
                var line = lines[i];
                var part = Regex.Match(line, @"^\s*(left|right)\s*\{");
                if (part.Success && depth == 1) hand = part.Groups[1].Value;
                foreach (Match k in Regex.Matches(line, @"\bk\s+([0-9.]+)\s+([A-Za-z_]\w*)"))
                    if (hand != null)
                    {
                        var hold = k.Groups[2].Value;
                        var at = holds.TryGetValue($"{hand} {hold}", out var h) ? h : (0, "");
                        found.Keys.Add(new Key { Hand = hand, Ms = double.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture), Hold = hold, HoldLine = at.Item1, HoldText = at.Item2 });
                    }
                depth += line.Count(c => c == '{') - line.Count(c => c == '}');
                if (depth <= 1) hand = null;
                if (depth <= 0 && i > start) break;
            }
            return found;
        }
        return null;
    }
}
