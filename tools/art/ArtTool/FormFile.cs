//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Corners and planes out of a file, `corners head.form` and `planes head.form`, for more of them than a command
//  line holds:
//
//      # anything after it is said to the reader
//      corners new on=Head both=on
//      crown=0,1.92,0.02  brow=0.05,1.80,0.10
//      planes both=on part=head
//      forehead=crown,brow,nose:skin/0.7
//
//  Each step takes the words under its own heading, those of the heading's line too; without headings, all of them.
//

using System.Text.RegularExpressions;

namespace NoZ.Art;

public static class FormFile
{
    public const string Extension = ".form";

    public static bool Is(string word) => word.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) && !word.Contains('=');

    public static string[] Words(string text, string verb, string file)
    {
        var (under, headings, words) = ("", new HashSet<string>(StringComparer.Ordinal), new List<string>());
        foreach (var whole in text.Split('\n'))
        {
            var hash = whole.IndexOf('#');
            // `x, y, z` is meant as well as `x,y,z`.
            var line = Regex.Replace(hash >= 0 ? whole[..hash] : whole, @"\s*,\s*", ",").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (line.Length == 0) continue;
            if (line[0].TrimEnd(':') is "corners" or "planes")
            {
                under = line[0].TrimEnd(':');
                if (words.Count > 0 && headings.Count == 0) throw new ArtException($"{file}: `{words[0]}` stands before the heading `{under}`: under which is it, corners or planes?");
                headings.Add(under);
                line = line[1..];
            }
            if (under.Length == 0 || under == verb) words.AddRange(line);
        }
        if (headings.Count > 0 && !headings.Contains(verb)) throw new ArtException($"{file} has no line `{verb}`, only {string.Join(" and ", headings)}");
        return words.Count > 0 ? [.. words] : throw new ArtException($"{file}: nothing is in it for `{verb}`");
    }
}
