//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready zebra mend=light`: the steps the open rows of a kind name, all done as one draft with one `undo`. Whether a step helped is
//  asked of the part it came from: one that didn't is taken back and its row named. Nothing is accepted by it. Steps that number no corner
//  or face anew are done at once, and by halves where that is refused. It answers in time with what it has: the same call goes on.
//

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Ready
{
    private const int Rounds = 8;                       // a part is asked again after each, for a step can change the numbers the next is told by
    private const float Helped = 0.9f, Worse = 1.05f;   // of its size: so much smaller is mended in part, so much larger is worse
    private const float Within = 20f, Ending = 1.5f;    // s: when a call answers, and what its answer takes at the end
    private const int LeftTold = 8;

    // What a call of these kinds left open and why, by the mesh's file, and its text then: as long as it is that, the next call doesn't try it again.
    private static readonly ConcurrentDictionary<string, (string Text, string[] Kinds, (ReadyRow Row, string Why)[] Left)> _left = new(StringComparer.OrdinalIgnoreCase);

    // The parts that had no row of the kind a call named, by the mesh's file and its text then.
    private static readonly ConcurrentDictionary<string, (string Text, string[] Parts)> _without = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Long = ["twist", "faces", "light", "rig", "broken"];

    private static Answer Mend(Studio studio, ReadySubject subject, Args args)
    {
        var clock = Stopwatch.StartNew();
        var (path, asked, within) = (subject.Model.File, args.Only("mesh"), args.Number("within") ?? Within);
        var all = PartsOf(studio.Game, subject.Kind, subject.Name, subject.Owner);
        var last = Last(studio.Game, subject.Record, new ReadyMarks(studio.Game, studio.Drafts), all);
        // A row named by its number is that place alone, whatever number it has after the next step; `light.bent` is all of its kind.
        var (kinds, named) = (new List<string>(), new List<ReadyRow>());
        var shown = new Lazy<Report>(() => last.Parts.Count > 0 ? Before(studio, subject) : Of(studio, subject, asked));
        foreach (var k in args.List("mend"))
            if (int.TryParse(k, out var n)) named.Add(shown.Value.Numbered.ElementAtOrDefault(n - 1).Row ?? throw new ArtException($"there is no row {n}"));
            else if (BaseOf(k) != k) named.Add(shown.Value.Numbered.FirstOrDefault(r => r.Row.Id == k).Row ?? throw new ArtException($"{subject.Name}: no row is {k} now: `ready {subject.Name}` lists them"));
            else kinds.Add(k);
        bool Is(string part, ReadyRow row, string kind) => part == kind || row.Id == kind || BaseOf(row.Id) == kind;
        // What is only to be looked at is mended where it is named itself.
        List<(string Part, ReadyRow Row)> Meant(Report report) => [.. report.Open.Where(r => kinds.Exists(k => Is(r.Part, r.Row, k)) || named.Exists(o => Alike(o, r.Row))), .. report.Look.Where(r => kinds.Exists(k => k == r.Row.Id || k == BaseOf(r.Row.Id)) || named.Exists(o => Alike(o, r.Row)))];

        // Only the parts those rows are of are asked: by their names, else by all there is.
        var parts = all.Where(p => kinds.Exists(k => k == p.Id || k.StartsWith(p.Id + ".", StringComparison.Ordinal) || last.Rows.Exists(r => r.Part == p.Id && Is(r.Part, r.Row, k)))
            || named.Exists(o => shown.Value.Numbered.Any(r => r.Part == p.Id && r.Row == o))).ToArray();
        var (before, cost_) = (Ask(subject), 0.0);
        var draft = studio.Drafts.Of(path);
        if (Meant(before).Count == 0)
        {
            // The last run knows whose rows are called so, or the last call of this left none: then those parts have answered it, and all the others needn't be asked.
            var mended = _left.TryGetValue(path, out var then) && draft.Last >= 0 && draft.Now == then.Text;
            var known = last.Parts.Count > 0 && named.Count == 0 && kinds.TrueForAll(k => Array.Exists(all, p => p.Id == k) || mended && then.Kinds.Contains(k) || last.Rows.Exists(r => Is(r.Part, r.Row, k)));
            var none = $"{subject.Name}: no open row is of {string.Join(", ", args.List("mend"))}";
            if (known)
            {
                var there = shown.Value.Numbered.Where(r => Step(r.Row, out _, out _)).Select(r => r.Part).Where(p => !Array.Exists(parts, a => a.Id == p)).Distinct().ToArray();
                throw new ArtException($"{none}{(there.Length > 0 ? $"; steps are named by {string.Join(", ", there)}" : ", and no other names a step")}");
            }
            // No run yet. A part that is called so has answered.
            if (named.Count == 0 && kinds.TrueForAll(k => Array.Exists(all, p => k == p.Id))) throw new ArtException($"{none}. The other parts weren't asked: ready {subject.Name}");
            // Else one after the other until one has such a row, those that take long last: what there is no time for is the next call's.
            var text_ = draft.Unsaved ?? File.ReadAllText(path);
            string[] empty = [.. (_without.TryGetValue(path, out var ago_) && ago_.Text == text_ ? ago_.Parts : []).Union(parts.Select(p => p.Id))];
            var left_ = all.Where(p => !empty.Contains(p.Id)).OrderBy(p => Array.IndexOf(Long, p.Id)).ToArray();
            var some = parts.Length > 0;                // a call asks one at least, so that the next has fewer left
            for (var n = 0; Meant(before).Count == 0; n++)
            {
                _without[path] = (text_, empty);
                if (n == left_.Length) throw new ArtException($"{none}: every part was asked");
                if ((some || n > 0) && clock.Elapsed.TotalSeconds + cost_ + Ending > within)
                    return new Answer { Text = $"{none} in {string.Join(", ", empty)}; {string.Join(", ", left_[n..].Select(p => p.Id))} {(left_.Length - n > 1 ? "aren't" : "isn't")} asked yet{FormattableString.Invariant($", for a call answers after {within:0.#} s")}. Go on: ready {subject.Name} mend={string.Join(',', args.List("mend"))}", Code = 1 };
                parts = [left_[n]];
                var one = Stopwatch.StartNew();
                before = Ask(subject);
                cost_ = one.Elapsed.TotalSeconds;
                if (Meant(before).Count == 0) empty = [.. empty, left_[n].Id];
            }
        }
        var cost = clock.Elapsed.TotalSeconds;          // of asking them, and below of doing one lot of steps
        var slow = 0.0;

        var back = draft.Keep();
        draft.Follow();
        var was = draft.Now;
        // A row that is named itself is tried again: with others done it may go.
        var left = _left.TryGetValue(path, out var ago) && ago.Text == was ? ago.Left.Where(l => !named.Exists(o => Alike(o, l.Row))).ToList() : [];
        var (done, now, late) = (new List<string>(), before, false);
        try
        {
            for (var round = 0; round < Rounds && !late; round++)
            {
                var (tried, made, start, whole) = (new List<(string Part, ReadyRow Row, string Step)>(), new List<string>(), draft.Now, AsAWhole());
                var lot = new List<(string Part, ReadyRow Row, string Step)>();
                foreach (var (part, row) in Meant(now))
                {
                    if (left.Exists(l => Alike(l.Row, row))) continue;
                    if (!Step(row, out var mesh, out var step)) left.Add((row, "it names no step"));
                    else if (!mesh.Equals(subject.Name, StringComparison.OrdinalIgnoreCase)) left.Add((row, $"it is {mesh}'s: ready {mesh} mend={part}"));
                    else lot.Add((part, row, step));
                }
                Do([.. lot.Where(r => NumbersStay(r.Step))]);
                // What names places, no numbers, is as good after a cut as before it: so that comes last.
                var counted = Counts(draft.Now);
                foreach (var one in lot.Where(r => !NumbersStay(r.Step)).OrderBy(r => ByPlace(r.Step)))
                    if ((ByPlace(one.Step) || Counts(draft.Now) == counted) && !tried.Exists(t => OverMiddle(t.Step, one.Step))) Do([one]);     // else done with its twin's
                if (tried.Count == 0) break;
                var asking = Stopwatch.StartNew();
                var then_ = Ask(Fresh());
                cost = asking.Elapsed.TotalSeconds;
                var open = Meant(then_);
                var failed = tried.Where(t => open.Exists(n => Alike(n.Row, t.Row) && n.Row.Size >= t.Row.Size * Helped)).ToArray();
                if (failed.Length > 0)
                {
                    // The others once more without them: where nothing is mended yet also when it is late.
                    left.AddRange(failed.Select(f => (f.Row, $"its step doesn't mend it: {f.Step}")));
                    draft.Push(start, []);
                    late &= done.Count > 0;
                    continue;
                }
                now = then_;
                done.AddRange(made);

                // All of them in one, and where that is refused each half by itself, down to the one that is why.
                void Do((string Part, ReadyRow Row, string Step)[] some)
                {
                    if (some.Length == 0) return;
                    if (late |= tried.Count + done.Count > 0 && clock.Elapsed.TotalSeconds + slow + cost + Ending > within) return;
                    var (held, took) = (draft.Now, Stopwatch.StartNew());
                    var (why, more, after) = ("", Array.Empty<string>(), default(Whole));
                    try { Edit.Quiet(studio, path, string.Join("; ", some.Select(s => s.Step)), args.From); }
                    catch (ArtException e) { why = $"its step can't be done: {One(e.Message)}"; }
                    // Even light is not worth a border in stairs: whole columns, or not at all.
                    if (why.Length == 0)
                    {
                        if (Columns(Parsed(held), Parsed(draft.Now)) is { } columns) more = columns;
                        else why = $"its step leaves stairs in a border: a `cut` along a line first, or by hand: {some[0].Step}";
                    }
                    // Its own place is asked with the others' when all are done. What it does to all the rest is asked at once: many good steps can cut a body to pieces.
                    if (why.Length == 0)
                    {
                        if (more.Length > 0) Edit.Quiet(studio, path, string.Join("; ", more), args.From);
                        after = AsAWhole();
                        if (after.WorseThan(whole) is { Length: > 0 } worse) why = $"put back, for its step makes the whole body worse: {worse}: {some[0].Step}";
                    }
                    slow = took.Elapsed.TotalSeconds;
                    if (why.Length == 0)
                    {
                        whole = after;
                        tried.AddRange(some);
                        made.AddRange([.. some.Select(s => s.Step), .. more]);
                        return;
                    }
                    if (draft.Now != held) draft.Push(held, []);
                    if (some.Length == 1) { left.Add((some[0].Row, why)); return; }
                    Do(some[..(some.Length / 2)]);
                    Do(some[(some.Length / 2)..]);
                }
            }
            var end = draft.Now;
            if (done.Count == 0) end = was;
            back();
            if (done.Count > 0)
            {
                draft.Follow();
                draft.Push(end, done);
            }
            _left[path] = (end, [.. kinds], [.. left]);
        }
        catch { back(); throw; }

        var text = new StringBuilder();
        if (done.Count == 0) text.Append($"{subject.Name}: nothing is mended\n");
        else
        {
            string Said(Report report) => report.Counts() is { Length: > 0 } counts ? counts : "nothing open";
            var its = string.Join(", ", parts.Select(p => p.Id));
            text.Append($"{subject.Name}: {done.Count} step{(done.Count > 1 ? "s" : "")} done as one draft (edit {subject.Name} undo=1 takes them back, save {subject.Name} keeps them)\n");
            foreach (var step in done) text.Append($"- {step}\n");
            text.Append($"of {its}, each by itself, before: {Said(before)}\nafter: {Said(now)}\n");
            foreach (var line in new Difference(studio.Made(path, was), studio.Model(path, args.From)).Lines) text.Append($"- {line}\n");
            var (old, news) = (before.Numbered.ToArray(), now.Numbered.Where(r => !r.Row.Id.StartsWith("look.", StringComparison.Ordinal)).ToArray());
            var grown = news.Select(r => (r.Row, Was: old.Where(o => Alike(o.Row, r.Row)).Select(o => o.Row).FirstOrDefault())).Where(r => r.Was == null || r.Row.Size > r.Was.Size * Worse).ToArray();
            text.Append(grown.Length == 0 ? "nothing of it is worse\n" : "WORSE than before:\n");
            foreach (var (row, old_) in grown) text.Append($"! {row.Id}{(old_ == null ? " is new" : FormattableString.Invariant($", {old_.Size:0.##}{old_.Unit} before, {row.Size:0.##}{row.Unit} now"))}: {row.Says}\n");
            if (parts.Length < all.Length) text.Append($"The other parts weren't asked: ready {subject.Name}\n");
            text.Append($"Look at it: compare {subject.Name}\n");
        }
        // Whatever of these is open yet, with why; what there was no time for is the next call's.
        var rest = Meant(now).Select(r => (r.Row, Why: left.Where(l => Alike(l.Row, r.Row)).Select(l => l.Why).FirstOrDefault())).ToArray();
        var (stays, waits) = (rest.Where(r => r.Why != null).ToArray(), rest.Where(r => r.Why == null).ToArray());
        foreach (var (row, why) in stays.Take(LeftTold)) text.Append($"left: {row.Id}: {why}\n");
        if (stays.Length > LeftTold) text.Append($"left: {stays.Length - LeftTold} more: {Look.Few([.. stays[LeftTold..].Select(r => r.Row.Id)], LeftTold)}\n");
        if (waits.Length > 0)
        {
            string[] on = [.. kinds.Where(k => now.Numbered.Any(r => waits.Any(w => w.Row == r.Row) && Is(r.Part, r.Row, k))), .. waits.Where(w => named.Exists(o => Alike(o, w.Row))).Select(w => w.Row.Id)];
            text.Append($"{waits.Length} row{(waits.Length > 1 ? "s" : "")} not reached yet{(late ? FormattableString.Invariant($", for a call answers after {within:0.#} s") : "")}. Go on: ready {subject.Name} mend={string.Join(',', on.Distinct())}\n");
        }
        return new Answer { Text = text.ToString().TrimEnd(), Code = rest.Length > 0 ? 1 : 0 };

        Whole AsAWhole() => studio.Model(path, args.From) is var model ? Whole.Of(model, Cameras.For(model, Cameras.Of(studio.Game, args.Only("mesh")))) : default;
        ReadySubject Fresh() => Subjects(studio, path, asked).Single();
        // Every row by itself, also those a list puts together.
        Report Ask(ReadySubject its)
        {
            var (record, work) = (new ReadyRecord { Subject = subject.Name }, new ReadyWork(studio, its, asked) { All = true });
            foreach (var part in parts)
            {
                List<ReadyRow> rows = [.. part.Rows(work)];
                Number(rows, last);
                foreach (var row in rows) record.Rows.Add((part.Id, row));
                record.Parts[part.Id] = last.Parts.GetValueOrDefault(part.Id) ?? "";
            }
            // What is accepted stays so while it holds.
            record.Said.AddRange(last.Said);
            var report = new Report(subject.Name, record);
            report.Take(record);
            return report;
        }
    }

    // One that only says of which plane faces are, or marks edges: every number and name after it is what it was before.
    private static bool NumbersStay(string step) => step.Split(';', StringSplitOptions.TrimEntries).All(s => s.StartsWith("plane ", StringComparison.Ordinal) || s.StartsWith("sharp ", StringComparison.Ordinal));

    // The step of a row that is an edit and complete: one to fill in, `<file>`, is nobody's to guess.
    private static bool Step(ReadyRow row, out string mesh, out string step)
    {
        var its = Regex.Match(row.Try, "^edit (\\S+) do=\"([^\"<]+)\"$");
        (mesh, step) = (its.Groups[1].Value, its.Groups[2].Value);
        return its.Success;
    }

    private static bool ByPlace(string step) => !Regex.IsMatch(step, "faces:|vertices:|edges=|row:\\d");

    // Whether one step does with both=on what the other is to do on the other side: its first place is the first's twin.
    private static bool OverMiddle(string done, string step)
    {
        static Vector3? At(string step) => Regex.Match(step, "island:([^ ]+)") is { Success: true } its ? Steps.Three(its.Groups[1].Value) : null;
        return done.Contains(" both=on", StringComparison.Ordinal) && At(done) is { } a && At(step) is { } b && Vector3.Distance(a with { X = -a.X }, b) < 0.03f;
    }

    // The same fault, before and after: by its name and place, for the numbers behind the names follow the order.
    private static bool Alike(ReadyRow a, ReadyRow b) => KindOf(BaseOf(a.Id)) == KindOf(BaseOf(b.Id)) && (a.At is { } p && b.At is { } q ? Vector3.Distance(p, q) < Near : a.Id == b.Id);

    private static NoZ.Editor.Graphics3D.MeshFile Parsed(string mesh) => NoZ.Editor.Graphics3D.MeshFile.Parse(mesh, "");

    // The steps that take the stairs and teeth out again which a step has left in its borders, column by column; null: these can't.
    internal static string[]? Columns(NoZ.Editor.Graphics3D.MeshFile before, NoZ.Editor.Graphics3D.MeshFile after)
    {
        var (old, work, steps) = (new RoughBorders(before).Find(), new Steps(after.Copy(), null), new List<string>());
        for (var round = 0; round < 4; round++)
        {
            var news = RoughBorders.New(new RoughBorders(work.Mesh).Find(), old).Where(r => r.Kind is RoughKind.Stairs or RoughKind.Tooth).ToArray();
            if (news.Length == 0) return [.. steps];
            // One after the other: a step's numbers are those of the mesh it was found on, and none of them cuts.
            foreach (var one in news[0].Step.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                try { work.Do(one); }
                catch (ArtException) { return null; }
                steps.Add(one);
            }
        }
        return null;
    }

    private static (int, int) Counts(string mesh) => NoZ.Editor.Graphics3D.MeshFile.Parse(mesh, "") is var its ? (its.Vertices.Count, its.FaceCount) : default;
}
