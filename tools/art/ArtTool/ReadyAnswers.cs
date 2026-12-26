//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready zebra answers=".."`: what somebody says of several rows, also of several meshes, in one call: a line a row, each with words of its own.
//  Whoever judged a list writes them down as they looked, and the call takes them all or none.
//

using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Ready
{
    private static Param AnswersParam => new("answers", ParamKind.Text, "several rows in one call, each with its own words: `rig.Hips = <why it stays>; look.far = <what is to be seen>`, before a row its mesh where several are named (`lion look.far = ..`); or a text file with a line each. With by=, and picture= for the looks");

    [GeneratedRegex(@"^(?:(\S+)\s+)?(\S+)\s*=\s*(.+)$")]
    private static partial Regex Answered();

    private static Answer Several(Studio studio, ReadySubject[] subjects, Args args)
    {
        foreach (var other in new[] { "accept", "seen", "why", "saw", "mend", "back", "since", "list", "keep" }) if (args.Has(other)) throw new ArtException($"answers= goes without {other}=");
        var said = args.Text("answers")!;
        var file = new[] { args.From, studio.Game.Root }.Select(f => Path.GetFullPath(Path.Combine(f, said.Contains('\n') || said.Contains('=') ? "" : said))).FirstOrDefault(File.Exists);
        var lines = file != null ? File.ReadAllLines(file).Select(l => l.Trim().TrimStart('-', '*').Trim()).Where(l => l.Length > 0 && l[0] != '#').ToArray() : args.Lines("answers");
        if (lines.Length == 0) throw new ArtException("answers= is empty: `rig.Hips = <why it stays>; look.far = <what is to be seen>`");

        var before = subjects.ToDictionary(s => s, s => Before(studio, s));
        var asked = new List<(ReadySubject Subject, string Id, bool Seen, string Words)>();
        var wrong = new List<string>();
        foreach (var line in lines)
        {
            if (Answered().Match(line) is not { Success: true } its) { wrong.Add($"`{line}` is no `<row> = <words>`"); continue; }
            var (mesh, id, words) = (its.Groups[1].Value, its.Groups[2].Value, its.Groups[3].Value.Trim());
            var subject = mesh.Length > 0 ? subjects.FirstOrDefault(s => s.Name.Equals(mesh, StringComparison.OrdinalIgnoreCase)) : subjects.Length == 1 ? subjects[0] : null;
            if (subject == null) { wrong.Add(mesh.Length > 0 ? $"`{line}`: {mesh} is none of {string.Join(", ", subjects.Select(s => s.Name))}" : $"`{line}`: which of the {subjects.Length} meshes? `<mesh> {id} = ..`"); continue; }
            if (before[subject].Numbered.FirstOrDefault(r => r.Row.Id == id).Row is not { } row) { wrong.Add($"{subject.Name} has no open row `{id}`{(int.TryParse(id, out _) ? ": by its name here, for the numbers move" : "")}"); continue; }
            asked.Add((subject, id, row.State == ReadyState.Look, words));
        }
        if (wrong.Count == 0 && asked.GroupBy(a => (a.Subject, a.Id)).FirstOrDefault(g => g.Count() > 1) is { } twice) wrong.Add($"{twice.Key.Subject.Name} {twice.Key.Id} is there twice");
        if (wrong.Count > 0) throw new ArtException($"{string.Join("\n", wrong)}\nNone of the rows is taken.");

        // What one of them refuses is found out before the first is written down.
        var held = subjects.ToDictionary(s => s.Record, s => File.Exists(s.Record) ? File.ReadAllText(s.Record) : null);
        var (text, code) = (new StringBuilder(), 0);
        try
        {
            foreach (var (subject, id, seen, words) in asked)
            {
                var one = args.Only("mesh", "by", "picture").With("mesh", (JsonNode)subject.Name).With(seen ? "seen" : "accept", (JsonNode)id).With(seen ? "saw" : "why", (JsonNode)words);
                try { var answer = Said(studio, subject, one); text.Append(answer.Text).Append('\n'); code = answer.Code; }
                catch (ArtException e) { throw new ArtException($"{subject.Name} {id}: {e.Message}\nNone of the rows is taken."); }
            }
        }
        catch
        {
            foreach (var (path, was) in held) if (was != null) File.WriteAllText(path, was); else File.Delete(path);
            throw;
        }
        return new Answer { Text = text.ToString().TrimEnd(), Code = code };
    }

    // The list as it was shown last.
    private static Report Before(Studio studio, ReadySubject subject)
    {
        var before = new Report(subject.Name, Last(studio.Game, subject.Record, new ReadyMarks(studio.Game, studio.Drafts), PartsOf(studio.Game, subject.Kind, subject.Name, subject.Owner)));
        before.Take(before.Record);
        return before;
    }
}
