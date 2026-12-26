//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ready zebra mend=light`: the steps the open rows of a kind name, all done as one draft with one `undo`. Whether a step helped is
//  asked of the part it came from: one that didn't is taken back and its row named. Nothing is accepted by it.
//

using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace NoZ.Art;

public static partial class Ready
{
    private const int Rounds = 8;                       // a part is asked again after each, for a step can change the numbers the next is told by
    private const float Helped = 0.9f, Worse = 1.05f;   // of its size: so much smaller is mended in part, so much larger is worse

    private static Answer Mend(Studio studio, ReadySubject subject, Args args)
    {
        var (path, asked) = (subject.Model.File, args.Only("mesh"));
        var before = Of(studio, subject, asked);
        // A row named by its number is that place alone, whatever number it has after the next step; `light.bent` is all of its kind.
        var (kinds, named) = (new List<string>(), new List<ReadyRow>());
        foreach (var k in args.List("mend"))
            if (int.TryParse(k, out var n)) named.Add(before.Numbered.ElementAtOrDefault(n - 1).Row ?? throw new ArtException($"there is no row {n}"));
            else if (BaseOf(k) != k) named.Add(before.Numbered.FirstOrDefault(r => r.Row.Id == k).Row ?? throw new ArtException($"{subject.Name}: no row is {k} now: `ready {subject.Name}` lists them"));
            else kinds.Add(k);
        bool Is(string part, ReadyRow row, string kind) => part == kind || row.Id == kind || BaseOf(row.Id) == kind;
        // What is only to be looked at is mended where it is named itself.
        List<(string Part, ReadyRow Row)> Meant(Report report) => [.. report.Open.Where(r => kinds.Exists(k => Is(r.Part, r.Row, k)) || named.Exists(o => Alike(o, r.Row))), .. report.Look.Where(r => kinds.Exists(k => k == r.Row.Id || k == BaseOf(r.Row.Id)) || named.Exists(o => Alike(o, r.Row)))];
        var first = Meant(before);
        if (first.Count == 0)
        {
            var there = before.Numbered.Where(r => Step(r.Row, out _, out _)).Select(r => r.Part).Distinct().ToArray();
            throw new ArtException($"{subject.Name}: no open row is of {string.Join(", ", args.List("mend"))}{(there.Length > 0 ? $"; steps are named by {string.Join(", ", there)}" : ", and no other names a step")}");
        }

        var draft = studio.Drafts.Of(path);
        var back = draft.Keep();
        draft.Follow();
        var was = draft.Now;
        var parts = PartsOf(studio.Game, subject.Kind, subject.Name, subject.Owner).Where(p => first.Exists(f => f.Part == p.Id)).ToArray();
        var (done, left, now) = (new List<string>(), new List<(ReadyRow Row, string Why)>(), first);
        try
        {
            for (var round = 0; round < Rounds; round++)
            {
                var (tried, start) = (new List<(string Part, ReadyRow Row, string Step)>(), draft.Now);
                var whole = AsAWhole();
                // What names places, no numbers, is as good after a cut as before it: so that comes last.
                var gone = false;
                foreach (var (part, row) in now.OrderBy(r => ByPlace(r.Row.Try)))
                {
                    if (left.Exists(l => Alike(l.Row, row)) || gone && !ByPlace(row.Try)) continue;
                    if (!Step(row, out var mesh, out var step)) { left.Add((row, "it names no step")); continue; }
                    if (!mesh.Equals(subject.Name, StringComparison.OrdinalIgnoreCase)) { left.Add((row, $"it is {mesh}'s: ready {mesh} mend={part}")); continue; }
                    if (tried.Exists(t => OverMiddle(t.Step, step))) continue;       // done with its twin's
                    var (counted, held) = (Counts(draft.Now), draft.Now);
                    try { Edit.Quiet(studio, path, step, args.From); }
                    catch (ArtException e) { left.Add((row, $"its step can't be done: {One(e.Message)}")); continue; }
                    // Even light is not worth a border in stairs: whole columns, or not at all.
                    if (Columns(Parsed(held), Parsed(draft.Now)) is not { } more)
                    {
                        left.Add((row, $"its step leaves stairs in a border: a `cut` along a line first, or by hand: {step}"));
                        draft.Push(held, []);
                        continue;
                    }
                    foreach (var one in more)
                    {
                        Edit.Quiet(studio, path, one, args.From);
                        step += "; " + one;
                    }
                    // Its own place is asked below, with the others'. What it does to all the rest is asked at once: many good steps can cut a body to pieces.
                    var made = AsAWhole();
                    if (made.WorseThan(whole) is { Length: > 0 } worse) { left.Add((row, $"put back, for its step makes the whole body worse: {worse}: {step}")); draft.Push(held, []); continue; }
                    whole = made;
                    tried.Add((part, row, step));
                    gone |= Counts(draft.Now) != counted;           // the numbers the others are told by
                }
                if (tried.Count == 0) break;
                now = Again();
                var failed = tried.Where(t => now.Exists(n => Alike(n.Row, t.Row) && n.Row.Size >= t.Row.Size * Helped)).ToArray();
                if (failed.Length > 0)
                {
                    left.AddRange(failed.Select(f => (f.Row, $"its step doesn't mend it: {f.Step}")));
                    draft.Push(start, []);
                    now = Again();
                    continue;
                }
                done.AddRange(tried.Select(t => t.Step));
            }
            var all = draft.Now;
            back();
            if (done.Count > 0)
            {
                draft.Follow();
                draft.Push(all, done);
            }
        }
        catch { back(); throw; }

        var text = new StringBuilder();
        if (done.Count == 0) text.Append($"{subject.Name}: nothing is mended\n");
        else
        {
            var after = Of(studio, Fresh(), asked);
            string Said(Report report) => report.Counts() is { Length: > 0 } counts ? counts : "nothing open";
            text.Append($"{subject.Name}: {done.Count} step{(done.Count > 1 ? "s" : "")} done as one draft (edit {subject.Name} undo=1 takes them back, save {subject.Name} keeps them)\n");
            foreach (var step in done) text.Append($"- {step}\n");
            text.Append($"before: {Said(before)}\nafter: {Said(after)}\n");
            foreach (var line in new Difference(studio.Made(path, was), studio.Model(path, args.From)).Lines) text.Append($"- {line}\n");
            var (old, its) = (before.Numbered.ToArray(), after.Numbered.Where(r => !r.Row.Id.StartsWith("look.", StringComparison.Ordinal)).ToArray());
            var grown = its.Select(r => (r.Row, Was: old.Where(o => Alike(o.Row, r.Row)).Select(o => o.Row).FirstOrDefault())).Where(r => r.Was == null || r.Row.Size > r.Was.Size * Worse).ToArray();
            text.Append(grown.Length == 0 ? "nothing is worse\n" : "WORSE than before:\n");
            foreach (var (row, then) in grown) text.Append($"! {row.Id}{(then == null ? " is new" : FormattableString.Invariant($", {then.Size:0.##}{then.Unit} before, {row.Size:0.##}{row.Unit} now"))}: {row.Says}\n");
            text.Append($"Look at it: compare {subject.Name}\n");
            now = Meant(after);
        }
        // Whatever of these is open yet, with why.
        foreach (var (_, row) in now) text.Append($"left: {row.Id}: {left.Where(l => Alike(l.Row, row)).Select(l => l.Why).FirstOrDefault() ?? "not reached: the same call again"}\n");
        return new Answer { Text = text.ToString().TrimEnd(), Code = now.Count > 0 ? 1 : 0 };

        Whole AsAWhole() => studio.Model(path, args.From) is var model ? Whole.Of(model, Cameras.For(model, Cameras.Of(studio.Game, args.Only("mesh")))) : default;
        ReadySubject Fresh() => Subjects(studio, path, asked).Single();
        List<(string, ReadyRow)> Again()
        {
            var (record, work) = (new ReadyRecord { Subject = subject.Name }, new ReadyWork(studio, Fresh(), asked));
            foreach (var part in parts)
            {
                List<ReadyRow> rows = [.. part.Rows(work)];
                Number(rows, before.Record);
                foreach (var row in rows) record.Rows.Add((part.Id, row));
                record.Parts[part.Id] = before.Record.Parts.GetValueOrDefault(part.Id) ?? "";
            }
            // What is accepted stays so while it holds.
            record.Said.AddRange(before.Record.Said);
            var report = new Report(subject.Name, record);
            report.Take(record);
            return Meant(report);
        }
    }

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
