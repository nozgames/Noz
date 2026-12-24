//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clips: finds a clip among the library's and the game's own (Library), by words and by measures (Facts),
//  and shows the best on one sheet, on the character asked for. Nothing is written.
//
//  A word counts by how rare it is and where it stands: a file's name and its use before the rest. A measure
//  has to hold. What could not be read is told as that, never left out in silence.
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Search
{
    public static readonly Call Call = new("clips",
        "Finds a clip for a motion: among the clip library of this PC and the game's own, by words and measures, at most a dozen, the best first, all on one sheet on the character you name. Without words: what there is. `look mesh clip=<name>` then shows one of them whole. Nothing is written.",
        [
            new("words", ParamKind.Text, "what it should be: `catch high`, `run sideways loop speed>4`. Measures have to hold: loop, travels, inplace, lying, left hand, right hand, and length, speed, way, turn, falls, air, hips each with > or < (seconds, metres, degrees, footfalls)", Main: true),
            new("on", ParamKind.Text, "the mesh it is shown on (default: the first approved one that has bones)"),
            new("from", ParamKind.Text, "library: only this PC's; game: only the game's own"),
            new("most", ParamKind.Number, "how many (default 12, the most a sheet holds)"),
            new("view", ParamKind.Text, "from where (default front34)"),
            new("light", ParamKind.Text, "a level whose light it stands in"),
            new("out", ParamKind.Text, "the .png to write"),
        ], Run);

    private const int Most = 12, Moments = 5;

    // ---- what is asked ----

    private sealed record Hold(string Name, bool More, float Than);

    private sealed class Asked
    {
        public readonly List<string> Words = [];        // stems
        public readonly List<Hold> Holds = [];
        public bool Loop, Travels, InPlace, Lying;
        public int Hand;
        public bool Measures => Loop || Travels || InPlace || Lying || Hand != 0 || Holds.Count > 0;
    }

    [GeneratedRegex(@"^([a-z]+)\s*([<>])\s*(-?[0-9.]+)$")] private static partial Regex Comparison();
    [GeneratedRegex(@"\s*([<>])=?\s*")] private static partial Regex Around();
    [GeneratedRegex(@"[a-z]+")] private static partial Regex Letters();

    private static readonly string[] Numbers = ["length", "speed", "way", "turn", "falls", "air", "hips"];
    private static readonly HashSet<string> Small = ["a", "an", "the", "with", "of", "to", "at", "in", "on", "and", "or", "for", "as", "his", "her", "its", "by", "clip", "clips"];

    private static Asked Read(string text)
    {
        var asked = new Asked();
        text = Around().Replace(text.ToLowerInvariant().Replace(',', ' '), "$1").Replace("in place", "inplace").Replace("left hand", "lefthand").Replace("right hand", "righthand");
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.AsSpan().IndexOfAny('<', '>') >= 0)
            {
                if (Comparison().Match(word) is not { Success: true } m || !Numbers.Contains(m.Groups[1].Value) || !Text.Number(m.Groups[3].Value, out var than))
                    throw new ArtException($"`{word}`: a measure is one of {string.Join(", ", Numbers)} with > or < and a number, as speed>4");
                asked.Holds.Add(new Hold(m.Groups[1].Value, m.Groups[2].Value == ">", than));
            }
            else if (word is "loop" or "loops" or "looping") asked.Loop = true;
            else if (word is "travels" or "travelling" or "traveling") asked.Travels = true;
            else if (word is "inplace") asked.InPlace = true;
            else if (word is "lying") asked.Lying = true;
            else if (word is "lefthand") asked.Hand = 1;
            else if (word is "righthand") asked.Hand = -1;
            else asked.Words.AddRange(Letters().Matches(word).Select(w => w.Value).Where(w => !Small.Contains(w)).Select(Stem));
        }
        return asked;
    }

    // running, runs, run: one word.
    public static string Stem(string word)
    {
        foreach (var end in new[] { "ing", "ed", "es", "s" })
            if (word.Length >= end.Length + 3 && word.EndsWith(end, StringComparison.Ordinal) && !word.EndsWith("ss", StringComparison.Ordinal)) { word = word[..^end.Length]; break; }
        if (word.Length > 3 && word[^1] == word[^2] && word[^1] is not ('l' or 's')) word = word[..^1];
        return word.Length > 3 && word[^1] == 'e' ? word[..^1] : word;
    }

    private static bool Fits(Asked asked, Facts facts, float leg)
    {
        if (asked.Loop && !facts.Loop) return false;
        if (facts.Unknown.Length > 0) return !asked.Travels && !asked.InPlace && !asked.Lying && asked.Hand == 0 && asked.Holds.All(h => h.Name == "length" && Is(h, facts.Length));
        if (asked.Travels && !facts.Travels || asked.InPlace && facts.Travels || asked.Lying && facts.Lying < 0.3f || asked.Hand != 0 && facts.Hand != asked.Hand) return false;
        return asked.Holds.All(h => Is(h, h.Name switch
        {
            "length" => facts.Length, "speed" => facts.Speed * leg, "way" => facts.Way * leg, "turn" => MathF.Abs(facts.Turn), "falls" => facts.Falls, "air" => facts.Air, _ => (h.More ? facts.High : facts.Low) * leg,
        }));
        static bool Is(Hold hold, float value) => hold.More ? value > hold.Than : value < hold.Than;
    }

    // ---- which come first ----

    // The parts of a clip's words: its name, what its index says, its folder, what was measured.
    private static (string Stem, float Worth)[] Said(LibraryClip clip, string measured = "") =>
        [.. clip.Words.SelectMany((text, at) => Letters().Matches(Split(text).ToLowerInvariant()).Select(m => (Stem(m.Value), at == 0 ? 1f : at == clip.Words.Length - 1 ? 0.6f : at == clip.Words.Length - 2 ? 1f : 0.8f))),
            .. measured.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => (Stem(w), 0.6f))];

    // CatchHigh: two words.
    private static string Split(string text) => Capital().Replace(text, "$1 $2");
    [GeneratedRegex(@"([a-z])([A-Z])")] private static partial Regex Capital();

    private static List<(LibraryClip Clip, float Score)> Ranked(List<LibraryClip> clips, List<string> words, Func<LibraryClip, string> measured)
    {
        var said = clips.Select(c => Said(c, measured(c))).ToArray();
        if (words.Count == 0) return [.. clips.Select(c => (c, Liked(c))).OrderByDescending(c => c.Item2)];
        static float Match((string Stem, float Worth) its, string word) =>
            its.Stem == word ? its.Worth : word.Length >= 4 && its.Stem.StartsWith(word, StringComparison.Ordinal) || its.Stem.Length >= 4 && word.StartsWith(its.Stem, StringComparison.Ordinal) ? 0.7f * its.Worth : 0f;
        var rare = words.Select(w => MathF.Log(1f + clips.Count / (1f + said.Count(s => s.Any(i => Match(i, w) > 0f))))).ToArray();
        // Of two that have the words the one whose name says little else.
        float Plain(int c) => Said(clips[c] with { Words = [clips[c].Words[0]] }) is { Length: > 0 } name ? 0.85f + 0.15f * name.Count(n => words.Any(w => Match(n, w) > 0f)) / name.Length : 0.85f;
        var scores = said.Select((s, c) => words.Select((w, i) => rare[i] * (s.Length == 0 ? 0f : s.Max(x => Match(x, w)))).Sum() / rare.Sum() * Liked(clips[c]) * Plain(c)).ToArray();
        var best = scores.DefaultIfEmpty(0f).Max();
        // Far below the best it only shares a common word.
        return best <= 0f ? [] : [.. clips.Zip(scores).Where(c => c.Second > 0.5f * best).OrderByDescending(c => c.Second).Select(c => (c.First, c.Second))];
    }

    private static float Liked(LibraryClip clip) => clip.Approved ? 1.15f : clip.Grade.Equals("good", StringComparison.OrdinalIgnoreCase) ? 1.05f : 1f;

    // ---- the call ----

    public static Answer Run(Studio studio, Args args)
    {
        var asked = Read(args.Text("words") ?? "");
        var from = (args.Text("from") ?? "").ToLowerInvariant();
        if (from is not ("" or "library" or "game")) throw new ArtException($"from: `{from}`: library or game");
        var library = studio.Library;
        var folders = library.Folders;
        var note = folders.Length > 0 ? "" : "This PC names no clip library: a line `folders = <folder>, ...` under [clips] in .noz/art.cfg (this PC's own, not in git).\n";
        if (from == "library" && folders.Length == 0) throw new ArtException(note.TrimEnd());
        var failed = new List<string>();
        var (bought, own) = (from == "game" ? [] : library.Clips(), from == "library" ? [] : library.Own(failed));
        List<LibraryClip> all = [.. own, .. bought];
        if (all.Count == 0) throw new ArtException(note + "no clip to look through");
        if (asked.Words.Count == 0 && !asked.Measures) return new Answer { Text = note + Contents(bought, own) + Missed(failed) };

        var measured = library.Measure(all);
        (Facts? Facts, string Error) Of(LibraryClip clip) => measured[clip.Name + "|" + clip.Path];
        var ranked = Ranked(all, asked.Words, c => Of(c).Facts?.Words ?? "");
        if (ranked.Count == 0) throw new ArtException($"{note}none of {Many(bought, own)} is called anything like `{string.Join(' ', asked.Words)}`; there is\n{Contents(bought, own)}");

        var figure = Figure(studio, args, out var leg);
        var fit = ranked.Where(r => Of(r.Clip).Facts is { } facts && Fits(asked, facts, leg)).Select(r => r.Clip).ToArray();
        var text = new StringBuilder(note);
        var most = Math.Clamp((int)(args.Number("most") ?? Most), 1, Most);

        // A clip that can't be shown on him makes room for the next.
        var shown = new List<(LibraryClip Clip, Motion Motion)>();
        var twins = new Dictionary<string, string>();
        failed.AddRange(ranked.Where(r => Of(r.Clip).Facts == null).Select(r => $"{r.Clip.Name}: {Of(r.Clip).Error}"));
        foreach (var clip in fit)
        {
            if (shown.Count == most) break;
            // The same clip on another of the game's meshes.
            if (clip.Mesh != null && shown.Find(s => s.Clip.Mesh != null && s.Clip.Words[0] == clip.Words[0] && Of(s.Clip).Facts!.Text(leg) == Of(clip).Facts!.Text(leg)).Clip is { } twin)
            {
                twins[twin.Name] = twins.GetValueOrDefault(twin.Name, "") + ", " + clip.Name;
                continue;
            }
            try { shown.Add((clip, Motion.Of(studio, figure, clip.Mesh != null ? clip.Name : clip.Path, args, clip.Name))); }
            catch (ArtException e) { failed.Add($"{clip.Name}: {e.Message}"); }
        }
        if (fit.Length == 0) text.Append($"{ranked.Count} of {Many(bought, own)} fit the words, none of them the measures\n");
        else text.Append($"{shown.Count} of {(fit.Length > shown.Count ? $"{fit.Length} that fit, of " : "")}{Many(bought, own)}, shown on {figure.Name}:\n");
        for (var i = 0; i < shown.Count; i++)
        {
            var clip = shown[i].Clip;
            text.Append($"{i + 1}. {clip.Name}{(clip.Mesh != null ? clip.Approved ? " (the game's, approved)" : " (the game's)" : "")}{(clip.Told.Length > 0 ? $" \"{clip.Told}\"" : "")}{(clip.Grade.Length > 0 && clip.Grade != "good" ? $" ({clip.Grade})" : "")}: {Of(clip).Facts!.Text(leg)}{(twins.TryGetValue(clip.Name, out var also) ? $"; the same{also}" : "")}\n");
        }
        var strange = asked.Measures ? ranked.Where(r => Of(r.Clip).Facts is { Unknown.Length: > 0 } && !fit.Contains(r.Clip)).Select(r => r.Clip.Name).ToArray() : [];
        if (strange.Length > 0) text.Append($"not held against the measures, no person's skeleton, {strange.Length}: {Look.Few(strange, 6)}\n");
        if (failed.Count > 0) text.Append(Missed(failed).TrimStart('\n') + "\n");
        if (shown.Count > 0) text.Append($"look {figure.Name} clip={shown[0].Clip.Name} shows one whole and with its numbers; nothing was written\n");
        var answer = new Answer { Text = text.ToString().TrimEnd(), Failed = shown.Count == 0 };
        if (shown.Count > 0) answer.Pictures.Add(studio.Sheet(Rows([.. shown.Select(s => s.Motion)], args), "clips", args));
        return answer;
    }

    private static string Missed(List<string> failed) =>
        failed.Count == 0 ? "" : $"\nNOT LOOKED AT, {failed.Count}: {string.Join("; ", failed.Take(6))}{(failed.Count > 6 ? "; ..." : "")}";

    private static string Many(List<LibraryClip> bought, List<LibraryClip> own) =>
        string.Join(" and ", new[] { bought.Count > 0 ? $"{bought.Count} clips of the library" : "", own.Count > 0 ? $"{own.Count} of the game" : "" }.Where(t => t.Length > 0));

    private static string Contents(List<LibraryClip> bought, List<LibraryClip> own)
    {
        var text = new StringBuilder();
        foreach (var folder in bought.GroupBy(c => c.Words[^1]))
            text.Append($"library {(folder.Key.Length > 0 ? folder.Key : ".")}, {folder.Count()}: {Look.Few([.. folder.Select(c => Path.GetFileNameWithoutExtension(c.Name))], 40)}\n");
        foreach (var mesh in own.GroupBy(c => c.Words[^1]))
            text.Append($"the game's {mesh.Key}, {mesh.Count()}: {Look.Few([.. mesh.Select(c => c.Words[0])], 40)}\n");
        return text.ToString().TrimEnd();
    }

    // Whom they are shown on. leg: his hips over the ground at rest, in metres.
    private static Model Figure(Studio studio, Args args, out float leg)
    {
        Model? found = null;
        if (args.Text("on") is { Length: > 0 } named) found = studio.Model(named, args.From);
        else
            foreach (var name in Approved.Kinds(studio.Game).Values.SelectMany(k => k).Where(n => !n.Contains(':')).Concat(studio.Library.Own().GroupBy(c => c.Mesh).OrderByDescending(g => g.Count()).Select(g => g.Key!)))
            {
                try { found = studio.Model(name, args.From); }
                catch (ArtException) { continue; }
                if (Leg(found) > 0f) break;
                found = null;
            }
        if (found == null) throw new ArtException("name the mesh to show them on: on=<mesh>");
        leg = Leg(found);
        return leg > 0f ? found : throw new ArtException($"`{found.Name}` has no hips and feet to put a person's clip on: on=<another mesh>");
    }

    private static float Leg(Model model)
    {
        if (!model.Rigged) return 0f;
        var bones = model.Source.Bones.Select(b => (Name: MeshConvert.AutoRig.ClipNames.Canonical(b.Name), b.Head.Y)).ToArray();
        var feet = bones.Where(b => b.Name is "leftfoot" or "rightfoot" or "lefttoebase" or "righttoebase").Select(b => b.Y).ToArray();
        return feet.Length < 2 || !bones.Any(b => b.Name == "hips") ? 0f : bones.First(b => b.Name == "hips").Y - feet.Min();
    }

    // Its first moment and those that are least like the ones before: what happens in it, also where no foot
    // comes down.
    private static Pick[] Telling(Motion motion)
    {
        if (motion.Still) return [new Pick(0f, "", 0f)];
        var picks = new List<int> { 0 };
        var hips = motion.Hips;
        float Unlike(int a, int b)
        {
            var sum = 0f;
            for (var j = 0; j < motion.At[a].Length; j++) sum += Vector3.DistanceSquared(motion.At[a][j] - Motion.Flat(motion.At[a][hips]), motion.At[b][j] - Motion.Flat(motion.At[b][hips]));
            return sum;
        }
        var least = Enumerable.Range(0, motion.Count).Select(f => Unlike(f, 0)).ToArray();
        while (picks.Count < Math.Min(motion.Calm ? 2 : Moments, motion.Count))
        {
            var next = Array.IndexOf(least, least.Max());
            if (least[next] <= 0f) break;
            picks.Add(next);
            for (var f = 0; f < least.Length; f++) least[f] = MathF.Min(least[f], Unlike(f, next));
        }
        return [.. picks.Order().Select(f => new Pick(f * motion.Step, "", 0f))];
    }

    // A clip a strip, its moments from left to right; two strips side by side when they are many.
    private static List<List<Cell>> Rows(Motion[] motions, Args args)
    {
        var view = View.Parse((args.Text("view") ?? "front34").Replace('/', ','));
        var strips = motions.Select((motion, n) =>
        {
            var lane = Stage.LaneOf(motion, "", Telling(motion));
            var aspect = 0f;
            Viewpoint.Fit(lane.Points, view, lane.Yaw, ref aspect);
            aspect = Math.Clamp(aspect, 0.5f, 1.1f);
            var from = Viewpoint.Fit(lane.Points, view, lane.Yaw, ref aspect);
            return (Lane: lane, From: from, Aspect: aspect, Label: $"{n + 1} {Path.GetFileNameWithoutExtension(motion.Name[(motion.Name.LastIndexOf(':') + 1)..])}");
        }).ToArray();
        var rows = strips.Chunk(motions.Length > 3 ? 2 : 1).ToArray();
        var height = Sheet.CellHeight([.. rows.Select(r => (IReadOnlyList<float>)[.. r.SelectMany(s => s.Lane.Moments.Select(_ => s.Aspect))])], 420, rows.Length * Sheet.Band);
        return [.. rows.Select(row => row.SelectMany(s => s.Lane.Moments.Select((m, i) => new Cell(i == 0 ? s.Label : m.Label, new Shot
        {
            Surfaces = m.Surfaces, Points = m.Points, From = s.From with { Target = s.From.Target + m.Shift }, Width = Math.Max((int)(height * s.Aspect), 32), Height = height,
        }, above: true))).ToList())];
    }
}
