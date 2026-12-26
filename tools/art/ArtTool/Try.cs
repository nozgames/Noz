//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  edit zebra do="weights ring:Neck@0 smooth=4" try="smooth=4|7|15": the same steps with each of these values, none of
//  them kept. A row a value under the mesh as it is now, from the same places in the same poses, and under each what `rig` and
//  `check` have in all, against now: a value is chosen by looking, not by one edit, one undo and two pictures for each.
//

using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Try
{
    public const int Most = 8;

    public static readonly Param Param = new("try", ParamKind.Text, "nothing is changed: the steps with each of these values, `smooth=4|7|15`, a row each in one picture under the mesh as it is now, with what `rig` and `check` have in all. Two values at once, `smooth=4|15 share=.5|1`, are their product, 8 at most; `2:smooth=4|7` only in the second step; `y<=1.05|1.12` or `near:..|..` instead of the place the step names");
    public static readonly Param Shots = new(Ask.Param.Name, ParamKind.Text, "with `try`: what each row shows, as in `look`: `run:4 left close=LeftArm; front34`. Default: where the values differ most");

    [GeneratedRegex(@"^(?:(\d+):)?([a-z_]+=)(\S+)$")]
    private static partial Regex Value();

    // A place in <what>: how far up, round where, of which bone.
    [GeneratedRegex(@"^(?:(\d+):)?([xyz](?:<=|>=|<|>)|(?:near|box|bone|plane|part|ring|island):)(\S+)$")]
    private static partial Regex Where();

    // One of them: how it is called, its steps, what came of it.
    private sealed class One
    {
        public required string Name;
        public required string[] Steps;
        public Model? Model;
        public string Why = "";                         // it couldn't be done
        public readonly Totals Is = new();
        public List<(string Clip, float Frame)> Moments = [];       // in which it shows more than the mesh does now
        public string Says = "";
        public List<Finding> New = [];                  // broken in it and not in the mesh as it is now, the largest first
        public List<string> Borders = [];               // that ran clean and go in teeth or waves in it, at rest or bent
        public int Worse => New.Count + Borders.Count;
    }

    private const int Anew = 3;                         // moments of its own, in which a value shows more than the mesh does now
    private const int Named = 3;                        // of what a value newly breaks

    private sealed class Totals
    {
        public float Past, Seen;
        public int Places;
        public List<Finding> Faults = [];
        public List<Leak> Uneven = [];
    }

    // typed: the steps as the call named them, a file by its name.
    public static Answer Run(Studio studio, string[] which, string[] typed, Args args)
    {
        if (which.Length != 1 || which[0].Contains('*')) throw new ArtException("`try` is for one mesh at a time");
        foreach (var other in new[] { "keep", "from", "save", "also", "view", "close", "edges" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `try`, which keeps nothing{(other is "view" or "close" ? ": `shots` says what is shown" : "")}");
        var steps = args.Lines("do");
        if (steps.Length == 0) throw new ArtException("try: the values of which step? do=\"weights ring:Neck@0 smooth=4\" try=\"smooth=4|7|15\"");
        var tries = Of(steps, args.Text(Param.Name)!);

        var (path, revision) = studio.Split(which[0], args.From);
        if (revision != null) throw new ArtException("try is made on the mesh as it is now: leave @ away");
        studio.Game.Use();
        var draft = studio.Drafts.Of(path);
        var (now, text, named) = (studio.Model(path, args.From), draft.Unsaved ?? File.ReadAllText(path), draft.Named);
        // With undo= each begins from before the calls it takes back, and the mesh as it is now is still what they are held against.
        var undo = args.Text("undo") ?? "";
        var start = now;
        if (undo.Length > 0)
        {
            (text, named) = draft.Before(undo, now.Name);
            start = studio.Made(path, text);
        }
        var sights = Cameras.For(now, Cameras.Of(studio.Game, args));
        var poses = now.Whole.Drawn > 0 ? Faults.Poses(now, 8, sights, out _) : [];
        // First the mesh as it is now, and beside it the others are made. What is asked of them then is known by that but for what a value changes: asked at once, each would be worked out whole.
        var today = new Totals();
        Side([.. Asked(studio, now, poses, args, today), () => Faults.Anew(studio, now, now, Anew, sights, sights), .. tries.Select(one => For(one, () =>
        {
            var work = Edit.On(studio, path, text, start, args.From);
            work.Before(named);
            work.CentreX = draft.Middle;
            work.Follows = one.Steps.Skip(1).Any(Steps.ByNumber);
            var idle = 0;
            foreach (var step in one.Steps)
                try { work.Do(step); }
                catch (IdleException e) { work.Pass(step, e); if (++idle == one.Steps.Length) throw; }
            work.Finish();
            one.Model = studio.Made(path, work.Mesh.Write());
        }))]);
        var made = Array.FindAll(tries, t => t.Model != null);
        Side([.. made.SelectMany(one => ((Action[])[.. Asked(studio, one.Model!, poses, args, one.Is),
            () => { if (one.Model!.Whole.Drawn > 0 && now.Whole.Drawn > 0) one.Moments = Faults.Anew(studio, one.Model, now, Anew, Cameras.For(one.Model, Cameras.Of(studio.Game, args)), sights); },
            () => { if (now.Rigged && one.Model!.Rigged && new Difference(now, one.Model).Weighted > 0) one.Says = Rig.Caved(studio, now, one.Model); },
            // Against what the values begin from: what an undone call tore is no better for having been torn already.
            () => one.Borders = Ragged(studio, start, one.Model!, args)]).Select(act => For(one, act)))]);
        Side([.. made.Where(o => o.Why.Length == 0).Select(one => For(one, () =>
        {
            one.New = Broken(studio, now, today, one.Model!, one.Is, one.Moments, sights, args);
            one.Is.Faults.AddRange([.. one.New.Where(n => !one.Is.Faults.Exists(f => f.What == n.What && f.Faces.Intersect(n.Faces).Any()))]);
        }))]);

        static void Side(Action[] all) => Together.Of(all.Length, i => { all[i](); return true; });
        static Action For(One one, Action act) => () =>
        {
            try { act(); }
            catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException) { lock (one) if (one.Why.Length == 0) one.Why = e.Message; }
        };

        var name = studio.Game.Again(path, now.Name);
        var good = tries.Where(t => t.Why.Length == 0).ToArray();
        if (good.Length == 0) throw new ArtException($"none of them can be done: {tries[0].Name}: {tries[0].Why}");
        var said = new StringBuilder($"{now.Name}, nothing of it is written{(undo.Length > 0 ? $"; each from before the last {(undo == "all" ? "calls, all of them" : undo == "1" ? "call" : undo + " calls")}, which stand" : "")}. Now: {Words(now, today, null)}\n");
        for (var i = 0; i < tries.Length; i++)
        {
            var one = tries[i];
            if (one.Why.Length > 0) { said.Append($"{i + 1}. {one.Name}: can't be done: {one.Why}\n"); continue; }
            said.Append($"{i + 1}. {one.Name}: {Words(one.Model!, one.Is, today)}{Spoilt(one)}\n{one.Says}");
            foreach (var fault in one.New.Take(Named)) said.Append($"! {(Faults.IsGap(fault) ? "newly to look at, a gap of a few pixels" : "newly broken")}: {Check.Describe(one.Model!, fault)}\n");
            foreach (var border in one.Borders.Take(Named)) said.Append($"! spoiled: {border}\n");
            if (one.Borders.Count > Named) said.Append($"  and {one.Borders.Count - Named} more borders\n");
            if (one.New.Count > Named) said.Append($"  and {one.New.Count - Named} more, which `check {name} changed=true` names once it is taken\n");
        }
        // One that breaks nothing before one with the better sum.
        One Least() => good.MinBy(t => (t.Worse, t.New.Sum(f => f.Share), t.Is.Seen, t.Is.Past, t.Is.Faults.Count))!;
        var least = Least();
        // What comes through a cloth takes the longest to find: asked of the one that is named, and of the next should it bring some.
        for (var i = 0; i < 2 && now.Rigged; i++)
        {
            var (old, near) = Near.Of(now, least.Model!);
            if (Brings.Cloth(studio, now, least.Model!, [.. Broke.Moments(now, least.Model!, old, near).Select(m => m.Clip).Distinct()], old, near) is not { } through) break;
            least.New.Add(through);
            said.Append($"! newly broken in {least.Name}: {Check.Describe(least.Model!, through)}\n");
            var next = Least();
            if (next == least) break;
            least = next;
        }
        var sum = good.MinBy(t => (t.Is.Seen, t.Is.Past))!;
        said.Append(least.Worse > 0 && good.Length > 1 ? $"each of them breaks something anew or spoils a border; {least.Name} the least\n" : sum != least && sum.Worse > 0 && now.Rigged ? $"{sum.Name} has the least past the limits as one sees it, but {(sum.New.Count > 0 ? "breaks what wasn't broken" : "spoils a border that was clean")}\n" : "");
        said.Append($"to take one, here {least.Name}: edit {name}{(undo.Length > 0 ? $" undo={undo}" : "")} do=\"{string.Join("; ", least.Steps)}\"");
        if (now.Rigged) said.Append(good.Length > 1 ? "\nthe least past the limits is not always the best form: look at the rows" : "");
        if (typed.Length == 1 && typed[0].EndsWith(Edit.StepsFile, StringComparison.OrdinalIgnoreCase)) said.Append($"\nor the value written into {typed[0]}, and the call without try=");
        var answer = new Answer { Text = said.ToString() };
        if (args.Has("picture") && !args.Flag("picture")) return answer;

        var shown = args.Only("size", "light", Ask.Param.Name);
        if (!shown.Has(Ask.Param.Name)) shown = shown.With(Ask.Param.Name, Where(now, good) ?? throw new ArtException($"{answer.Text}\nno value changes anything to be seen"));
        shown = PoseShots.Spelt(studio, [now], shown);
        var asks = Ask.Of(shown);
        var rows = Ask.Rows(asks, [Ask.Row.Of(studio, now, "now", shown), .. good.Select(t => Ask.Row.Of(studio, t.Model!, t.Name, shown))], false, shown, Stage.HeightOf(args, 420), studio.Game.Art.GetFloat("look", "fov", 60f));
        // The rows come as often as the shots need lines: each value's words under its first.
        var notes = good.Select(t => Words(t.Model!, t.Is, today) + Spoilt(t)).Prepend(Words(now, today, null)).ToArray();
        for (var i = 0; i < Math.Min(notes.Length, rows.Count); i++) rows[i][0].Note = notes[i];
        studio.Sheet(answer, rows, $"{now.Name}_try", args);
        return answer;
    }

    // Each value put into the steps that have it; where none does, into the one there is.
    private static One[] Of(string[] steps, string text)
    {
        List<One> all = [new One { Name = "", Steps = steps }];
        foreach (var word in text.Split([' ', ';', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var its = Value().Match(word);
            var place = !its.Success;
            if (place && !(its = Where().Match(word)).Success) throw new ArtException($"try: `{word}` is no option with its values, smooth=4|7|15, and no place in what a step names, y<=1.05|1.12 or near:0.2,1.4,0,0.1|0.2,1.4,0,0.2");
            var (option, values) = (its.Groups[2].Value, its.Groups[3].Value.Split('|', StringSplitOptions.RemoveEmptyEntries));
            var has = new Regex($@"(?<=\s){Regex.Escape(option)}(""[^""]*""|\S+)");
            var into = Enumerable.Range(0, steps.Length).Where(i => has.IsMatch(steps[i])).ToArray();
            // An option can be put to a step, a place only instead of the one it has.
            if (place && !(its.Groups[1].Success ? into.Contains(int.Parse(its.Groups[1].Value) - 1) : into.Length > 0)) throw new ArtException($"try: {(its.Groups[1].Success ? $"step {its.Groups[1].Value} names" : "no step names")} {(its.Groups[1].Success ? "no " : "")}`{option}..`: write it there with one value, and here the others");
            if (its.Groups[1].Success) into = int.Parse(its.Groups[1].Value) is var n && n >= 1 && n <= steps.Length ? [n - 1] : throw new ArtException($"try: there is no step {its.Groups[1].Value}, there are {steps.Length}");
            else if (into.Length == 0) into = steps.Length == 1 ? [0] : throw new ArtException($"try: no step has {option}; name the one it is for by its number, 2:{word}");
            all = [.. all.SelectMany(one => values.Select(value => new One
            {
                Name = $"{one.Name} {option}{value}".Trim(),
                Steps = [.. one.Steps.Select((s, i) => !into.Contains(i) ? s : has.IsMatch(s) ? has.Replace(s, _ => $"{option}{value}") : $"{s} {option}{value}")],
            }))];
            if (all.Count > Most) throw new ArtException($"try: {all.Count} at once are too many to look at, {Most} at most: the ends and the middle first");
        }
        return all.Count > 1 || all[0].Name.Length > 0 ? [.. all] : throw new ArtException("try: which values? smooth=4|7|15");
    }

    // What is asked of each, to be done side by side.
    private static Action[] Asked(Studio studio, Model model, IReadOnlyList<(string Clip, float Frame)> poses, Args args, Totals into)
    {
        if (model.Whole.Drawn == 0) return [];
        var sights = Cameras.For(model, Cameras.Of(studio.Game, args));
        return [() => (into.Past, into.Seen, into.Places) = Rig.Total(studio, model, args), () => into.Faults = [.. Faults.Find(model, poses, sights).Where(f => f.Fault)], () => into.Uneven = LeakRows.Of(model, sights, args, false).Told];
    }

    // Beside the poses all of them are looked at in: where this one shows more than the mesh as it is now, in the test poses too.
    private static List<Finding> Broken(Studio studio, Model now, Totals today, Model made, Totals its, List<(string Clip, float Frame)> anew, IReadOnlyList<MeshBacks.Sight> sights, Args args)
    {
        if (made.Whole.Drawn == 0 || now.Whole.Drawn == 0) return [];
        var seen = Cameras.For(made, Cameras.Of(studio.Game, args));
        var (was, has) = (new List<Finding>(today.Faults), new List<Finding>(its.Faults));
        foreach (var (clip, frame) in anew)
        {
            var found = Faults.In(made, clip, frame, seen).FindAll(f => f.Fault);
            // What is told of it already needs no look at the mesh as it is now.
            if (found.TrueForAll(f => was.Exists(w => w.What == f.What && w.Area * 3f > f.Area && w.Faces.Intersect(f.Faces).Any()))) continue;
            was.AddRange(Faults.In(now, clip, frame, sights));
            has.AddRange(found);
        }
        // One place is one fault, in however many poses.
        var places = new List<Finding>();
        foreach (var fault in Check.New(now, was, made, has).Where(f => f.Fault).OrderByDescending(f => f.Share).ThenByDescending(f => f.Area))
        {
            var same = places.Find(f => f.What == fault.What && f.Faces.Intersect(fault.Faces).Any());
            if (same == null) places.Add(fault);
            else if (fault.Clip.Length > 0 && same.Clip != fault.Clip && !same.Note.Contains(fault.Clip, StringComparison.Ordinal)) same.Note += (same.Note.Length == 0 ? "also in " : ", ") + fault.Clip;
        }
        return places;
    }

    private static string Spoilt(One one) => one.Borders.Count > 0 ? $", {Steps.Of(one.Borders.Count, "borders")} spoiled" : "";

    // What no sum past a limit tells: a border that was a clean line and is none.
    private static List<string> Ragged(Studio studio, Model start, Model made, Args args)
    {
        var difference = new Difference(start, made);
        List<string> found = [];
        if (difference.Shape) found.AddRange(RoughBorders.New(made.Body, start.Body).Where(r => r.Kind is RoughKind.Stairs or RoughKind.Tooth or RoughKind.Off or RoughKind.Notch).Select(r => r.Says));
        if (difference.Weighted > 0 && start.Rigged && made.Rigged) found.AddRange(Teeth.Seen(studio, start, made, Cameras.For(made, Cameras.Of(studio.Game, args))));
        return found;
    }

    private static string Words(Model model, Totals its, Totals? was)
    {
        static string By(float now, float? then) => then is { } t && MathF.Round(now) - MathF.Round(t) is var by && by != 0f ? FormattableString.Invariant($" ({by:+0;-0})") : "";
        var rig = model.Rigged ? FormattableString.Invariant($"rig {its.Past:0} cm2{By(its.Past, was?.Past)} past the limits in {its.Places}{By(its.Places, was?.Places)} places, {its.Seen:0}{By(its.Seen, was?.Seen)} as one sees it; ") : "";
        return FormattableString.Invariant($"{rig}check {its.Faults.Count}{By(its.Faults.Count, was?.Faults.Count)} broken, {its.Uneven.Count}{By(its.Uneven.Count, was?.Uneven.Count)} planes not one tone");
    }

    // Weights in the pose that shows most of what the values do, a form at rest; null: none does anything.
    private static string? Where(Model now, One[] tries)
    {
        foreach (var one in tries)
        {
            var difference = new Difference(now, one.Model!);
            if (!difference.Any) continue;
            if (!difference.Shape && difference.Weighted > 0 && now.Rigged && Weights.Most(now, one.Model!) is { } most)
                return FormattableString.Invariant($"{most.Clip}:{most.Frame:0.##} front34 close=near:{most.At.X:0.###},{most.At.Y:0.###},{most.At.Z:0.###},{most.Reach:0.###}; {most.Clip}:{most.Frame:0.##} back34 close=near:{most.At.X:0.###},{most.At.Y:0.###},{most.At.Z:0.###},{most.Reach:0.###}; {most.Clip}:{most.Frame:0.##} front34");
            // By its place: the same number is another face where the steps cut.
            var mesh = one.Model!.Whole.Mesh;
            System.Numerics.Vector3[] at = [.. mesh.Faces.Where((_, f) => difference.Changed[f]).Select(f => Choice.Middle(mesh, f))];
            if (at.Length == 0) return "front34; back34";
            if (at.Where(p => p.X > 0f).ToArray() is { Length: > 0 } left) at = left;
            var middle = at.Aggregate(System.Numerics.Vector3.Zero, (sum, p) => sum + p) / at.Length;
            var close = FormattableString.Invariant($"close=near:{middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###},{MathF.Max(at.Max(p => System.Numerics.Vector3.Distance(p, middle)) * 1.1f, 0.03f):0.###}");
            return $"front34 {close}; back34 {close}; front34";
        }
        return null;
    }
}
