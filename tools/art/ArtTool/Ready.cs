//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  ready: the end of a job on a mesh or a clip: everything the tool knows to ask of it (its parts), a row for each thing
//  that is open, to be looked at or accepted. There is no score: it is ready when no row is open and none unseen.
//  What a run worked out stays in the tool's own folder, so that the next asks only what has changed, and nobody who only wants to
//  look changes a source. Beside the mesh (ReadyRecord) is what somebody accepted, saw or kept: for the others, and for a game's
//  test, which needs no engine. Once it is there, a run brings it up to date when it no longer says what is so.
//  The parts of a mesh are in MeshReady.cs, those of a clip in ClipReady.cs, the game's own in ReadyGame.cs; a clip many bodies share: ReadyShared.cs.
//

using System.Diagnostics;
using System.IO.Enumeration;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// What was accepted or seen is the record's to say, never a row's own.
public enum ReadyState { Passed, Open, Look }

public sealed class ReadyRow
{
    public required string Id;                          // the same at each run, no spaces: `slide`, `look.far`. Two alike in a part are numbered: `slide:2`
    public ReadyState State = ReadyState.Open;
    public string Says = "";                            // one sentence
    public float Past;                                  // how far past its limit, 1: at it. The largest is told first
    public float Size;                                  // what an acceptance is held to; 0: to the files its part was asked of
    public string Unit = "";
    public Vector3? At;                                 // on the body, where it has a place
    public string Try = "", Picture = "";               // calls to copy, without `art`
    public string Shots = "";                           // of a look that may share a picture with others of its part: its views as `shots=` takes them
    public string[] Held = [];                          // files whose change ends what was said of it: an acceptance, of the same size too, or a look. Without: Size, and of a look all files of its part
    public bool Firm;                                   // the test of the project's meshes refuses it: mended, never accepted
    public bool Fresh;                                  // a plane off its light that wasn't so, or less, in the last commit (ReadyMaker.Before): its maker's word doesn't close it
    public int Asked = 1;                               // raised when a look asks something else, so that what was seen is no answer to it; its part's Rule with it
    public string Since = "";                           // ... and since when, for whoever has to look again
    public bool Turned;                                 // a look at the light in a pose: another once planes turn as one (ReadyMarks.Turned)
}

// Record: the file it is kept in. Owner: the mesh whose clip it is, where that is another (ReadyShared.cs).
public sealed record ReadySubject(string Name, string Kind, string Record, Model Model, string? Clip = null, string? Owner = null);

public sealed record ReadyWork(Studio Studio, ReadySubject Subject, Args Args)
{
    public bool All { get; init; }                      // a row for each, however many: what is less seen isn't put together in one

    // What `since=` names, as it was; null: it wasn't asked.
    public Model? Than() => Args.Text("since") is { Length: > 0 } since ? Since.Of(Studio, Subject.Model, since, Args.From) : null;
}

// Files: what its answer depends on; while none of them changes it is not asked again. `art.cfg#motion` is what art.cfg says
// under every heading that begins so. Rule: raised when the part tells other things of the same files than it did: it is
// asked again then, and what somebody saw or accepted stays (ReadyRow.Asked).
// Anew: as long as it is open it is asked at each run: what mends it may be in the tool's own folder, where no mark tells of it.
// Once: of a clip that many play, asked on the mesh whose clip it is and on none of the others.
// Turned: it tells of the light in a pose, which is another once planes turn as one (ReadyMarks.Turned).
public sealed record ReadyPart(string Id, string Kind, string About, Func<ReadyWork, IEnumerable<string>> Files, Func<ReadyWork, IEnumerable<ReadyRow>> Rows, int Rule = 1, bool Once = false, bool Anew = false, bool Turned = false);

public static partial class Ready
{
    public const string Mesh = "mesh", Clip = "clip";
    private const float Grown = 1.25f, Near = 0.08f;    // an accepted fault may be so much larger, and lie so far off (m), and be the same

    public static readonly ReadyPart[] Parts = [.. MeshReady.Parts, .. ClipReady.Parts];

    public static readonly Call Call = new("ready",
        "The end of every job on a mesh or a clip: goes through everything there is to ask of it and says what is open, each with the step to try, and what a person has to look at, each with the call for its picture. It is ready when no row is open and none unseen. A row goes by a mend, or by a reason: `ready zebra accept=3 why=\"...\" by=<whose word>`; a look by saying what was seen: `ready zebra seen=4 saw=\"...\" picture=<file> by=<who looked>`. A second run asks only what has changed. Nothing is written into the sources but the file beside the mesh (zebra.ready) that accept=, seen= and keep=on make; a later run brings it up to date when something has changed. `list=true`: as it was at the last run.",
        [
            new("mesh", ParamKind.List, "a mesh by name or file, or clips: `zebra:run`, `zebra:*`, `*:run`", Main: true),
            new("mend", ParamKind.List, "a kind of open rows (light, quads, rig), or rows by number or name: does the steps they name, as one draft with one undo, says what was open before and after and what got worse. What its step doesn't mend is put back and named; nothing is accepted. It answers in time and names the call that goes on"),
            new("within", ParamKind.Number, "with mend: seconds after which it answers with what it has mended by then; 20 where nothing is said"),
            new("accept", ParamKind.Text, "one open row, by its number or name, that stays as it is: with why= and by="),
            new("why", ParamKind.Text, "the reason, in a sentence that is true of this place alone: whoever judges it reads it"),
            new("seen", ParamKind.List, "rows to look at that one picture shows, by number or name, several with commas: with saw=, picture= and by="),
            new("saw", ParamKind.Text, "what is to be seen there, in a sentence"),
            new("picture", ParamKind.Text, "with seen: the picture's file that was looked at"),
            new("by", ParamKind.Text, "with accept, seen: whose word it is"),
            AnswersParam,
            new("back", ParamKind.Text, "one row, by its name, whose acceptance or look is taken back: it is open again"),
            new("accepted", ParamKind.Text, "`light`: every accepted or seen row of all meshes, or of those named, that speaks of a plane off its light, the worst first, with whose word it is, whether the maker's, why, near pictures (picture=false: none), and the call that takes it back"),
            new("keep", ParamKind.Flag, "writes the file beside the mesh or the clip that a game's tests go by, also where nothing was accepted or seen: at the end of a job, and commit it"),
            new("list", ParamKind.Flag, "the list as the last run left it, nothing asked anew"),
            new("kept", ParamKind.Flag, "for a game's tests: whether all that art.cfg [ready] names, or what is named here, is ready by its kept files alone. No engine; exit code 1 when one is not"),
            new("rows", ParamKind.List, "to be told only the rows whose name or text has one of these words: shoulder, LeftArm, quads; the rest is asked too, and counted"),
            new("since", ParamKind.Text, "only what a git revision (HEAD) didn't have yet, as `check` and `rig` take it; nothing of it is kept"),
            new("full", ParamKind.Flag, "lists of faces whole, however long, to be pasted into a step"),
            new("again", ParamKind.Flag, "ask everything anew, also what hasn't changed"),
        ], Run);

    private static Answer Run(Studio studio, Args args)
    {
        if (args.Flag("kept")) return Kept(studio.Game, args.List("mesh"), studio.Drafts);
        if (args.Has("accepted")) return Accepted(studio, args.List("mesh"), args);
        if (args.List("mesh") is not { Length: > 0 } names) throw new ArtException("ready needs a mesh or a clip: `ready zebra`, `ready zebra:run`");
        var subjects = names.SelectMany(n => Subjects(studio, n, args)).DistinctBy(s => s.Record).ToArray();
        if (args.Flag("keep") && (args.Has("since") || args.Flag("list"))) throw new ArtException("keep=on keeps what a whole run found: without since= and list=");
        if (args.Has("answers")) return Several(studio, subjects, args);
        if (args.Has("mend"))
        {
            if (subjects.Length != 1 || subjects[0].Kind != Mesh) throw new ArtException("mend= is for one mesh; a clip's rows name their steps, each to be looked at");
            foreach (var other in new[] { "accept", "seen", "since", "list", "keep" }) if (args.Has(other)) throw new ArtException($"mend= goes without {other}=");
            return Mend(studio, subjects[0], args);
        }
        if (args.Has("back"))
        {
            if (subjects.Length != 1) throw new ArtException("back= is for one row of one mesh or clip");
            foreach (var also in new[] { "accept", "seen", "since", "list", "keep" }) if (args.Has(also)) throw new ArtException($"back= goes without {also}=");
            return Back(studio, subjects[0], args);
        }
        if (args.Has("accept") || args.Has("seen"))
        {
            if (subjects.Length != 1) throw new ArtException("one row of one mesh or clip at a time: each has its own reason");
            if (args.Has("since")) throw new ArtException("since= is only asked, nothing of it is kept: accept without it");
            return Said(studio, subjects[0], args);
        }
        var unread = ClipFaults.Unread(studio.Game, subjects.SelectMany(s => s.Clip != null ? [s.Name] : s.Model.Played.Select(c => $"{s.Name}:{c}")));
        if (subjects.Length == 1) return new Answer { Text = Of(studio, subjects[0], args) is var one ? $"{one.Text(args.List("rows"))}\n{unread}".TrimEnd() : "", Code = one.IsReady ? 0 : 1 };

        var all = new List<Report>();
        var (text, missed) = (new StringBuilder(), 0);
        foreach (var subject in subjects)
            try { all.Add(Of(studio, subject, args)); }
            catch (Exception e) { text.Append($"{subject.Name}: {Unforeseen.Tell($"ready {subject.Name}", e)}\n"); missed++; }
        text.Insert(0, $"{all.Count(r => r.IsReady)} of {subjects.Length} ready\n");
        foreach (var report in all.OrderBy(r => r.IsReady).ThenByDescending(r => r.Open.Count)) text.Append(report.Line()).Append('\n');
        text.Append(Owners(studio, subjects)).Append(unread);
        // Of a shared clip with nothing open on it there is nothing to keep.
        if (!args.Has("since") && all.Count(r => r.IsReady && !r.Beside && r.Shared.Length == 0) is > 0 and var loose) text.Append($"{loose} ready and without a file for the game's tests: the same with keep=on, then commit\n");
        return new Answer { Text = text.ToString().TrimEnd(), Code = missed > 0 || all.Exists(r => !r.IsReady) ? 1 : 0 };
    }

    // ---- whom it is asked of ----

    private static IEnumerable<ReadySubject> Subjects(Studio studio, string name, Args args)
    {
        if (ClipFaults.Parse(name) is not { } its)
        {
            foreach (var mesh in name.Contains('*') ? studio.Game.Named(name) : [name])
                yield return studio.Model(mesh, args.From) is var model && studio.Game.Mesh(mesh, args.From) is var file ? new ReadySubject(model.Name, Mesh, RecordOf(file), model) : null!;
            yield break;
        }
        var any = its.Mesh.Contains('*');
        var found = false;
        foreach (var mesh in any ? studio.Game.Named(its.Mesh) : [its.Mesh])
        {
            Model model;
            try { model = studio.Model(mesh, args.From); }
            catch (ArtException) when (any) { continue; }
            if (!model.Rigged && any) continue;
            foreach (var clip in its.Clip.Contains('*') || any ? model.Played.Where(c => FileSystemName.MatchesSimpleExpression(its.Clip, c)) : [its.Clip])
            {
                found = true;
                yield return new ReadySubject($"{model.Name}:{clip}", Clip, ClipRecord(studio, model, clip), model, clip, OwnerOf(model, clip));
            }
        }
        if (!found) throw new ArtException($"no clip fits `{name}`");
    }

    private static string RecordOf(string mesh) => Path.ChangeExtension(mesh, ReadyRecord.Extension);

    // Beside its .anim, with the mesh in its name: the same clip can be right on one body and wrong on another.
    private static string RecordOf(string mesh, string anim) => Path.ChangeExtension(anim, "." + Path.GetFileNameWithoutExtension(mesh) + ReadyRecord.Extension);

    private static string ClipRecord(Studio studio, Model model, string clip)
    {
        var listed = model.Listed(clip) ?? Clips.Drafted(studio, model, clip) ?? throw new ArtException($"`{model.Name}` has no clip `{clip}`");
        var path = Path.GetFullPath(model.Source.ClipPath(listed));
        return RecordOf(model.File, studio.Drafts.Unsaved().FirstOrDefault(d => d.IsClip && Same(d.Current, path))?.Path ?? path);
    }

    private static bool Same(string a, string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    // ---- a run ----

    private static Report Of(Studio studio, ReadySubject subject, Args args)
    {
        var parts = PartsOf(studio.Game, subject.Kind, subject.Name, subject.Owner);
        var marks = new ReadyMarks(studio.Game, studio.Drafts);
        var (since, record, beside) = (args.Has("since"), Last(studio.Game, subject.Record, marks, parts), ReadyRecord.Load(subject.Record));
        var report = new Report(subject.Name, record) { Shared = SharedWith(studio, subject), Beside = since || File.Exists(subject.Record), Listed = args.Flag("list"), Than = args.Text("since") ?? "" };
        var work = new ReadyWork(studio, subject, args);
        if (args.Flag("list"))
        {
            if (record.Parts.Count == 0) report.Note = "never run: " + string.Join("; ", parts.Select(p => p.About));
            else if (Behind(record, marks, parts, step: true) is { Length: > 0 } behind) report.Note = "OUT OF DATE, " + behind;
            report.Take(record);
            return report;
        }
        var now = new ReadyRecord { Subject = subject.Name };
        var (clock, stood) = (Stopwatch.StartNew(), Spent.SoFar(Spent.Stood));
        var asks = parts.Select(part =>
        {
            (string Path, string Mark)[] files = [];
            Exception? none = null;
            try
            {
                var asked = part.Files(work).Select(marks.Named).ToHashSet(StringComparer.Ordinal);
                if (part.Turned && marks.Turns(asked)) asked.Add(ReadyMarks.Turned);
                files = [.. asked.Order(StringComparer.Ordinal).Select(f => (f, marks.Of(f)))];
            }
            catch (Exception e) { none = e; }
            var mark = ReadyMarks.Together(files, part.Rule);
            var kept = since || args.Flag("again") || none != null ? null : new[] { record, beside }.FirstOrDefault(r => r.Parts.GetValueOrDefault(part.Id) == mark && !r.Rows.Exists(o => o.Part == part.Id && (IsFailed(o.Row) || part.Anew && o.Row.State == ReadyState.Open)));
            return (Part: part, Files: files, Mark: mark, Kept: kept, None: none);
        }).ToArray();
        // A mesh's parts side by side, told in their order; the game's own, which may be programs of its, and a clip's one after the other.
        var beside_ = asks.Where(a => a.Kept == null && a.None == null && subject.Kind == Mesh && !a.Part.Id.StartsWith(OfGame, StringComparison.Ordinal)).Select(a => a.Part).ToArray();
        var worked = beside_.Zip(Together.Of(beside_.Length, i => Asked(beside_[i]))).ToDictionary(p => p.First, p => p.Second);
        foreach (var (part, files, mark, kept, failed) in asks)
        {
            var (none, seconds) = (failed, 0.0);
            List<ReadyRow> rows;
            if (kept != null) rows = [.. kept.Rows.Where(r => r.Part == part.Id).Select(r => r.Row)];
            else
            {
                rows = [];
                if (none == null) (rows, none, seconds) = worked.TryGetValue(part, out var its) ? its : Asked(part);
                if (none != null)
                {
                    rows = [new ReadyRow { Id = Unforeseen.Is(none) ? Failed + part.Id : part.Id, Says = (Unforeseen.Is(none) ? $"{part.About}: " : "") + Unforeseen.Tell($"ready {subject.Name}, its part {part.Id}", none), Past = float.MaxValue }];
                }
                Number(rows, record);
                // By the names the record knows files by.
                var turned = files.Any(f => f.Path == ReadyMarks.Turned);
                foreach (var row in rows) row.Held = [.. row.Held.Select(marks.Named), .. turned && row.Turned ? [ReadyMarks.Turned] : Array.Empty<string>()];
            }
            now.Parts[part.Id] = mark;
            foreach (var (path, its_) in files) now.File(path, its_, part.Id);
            foreach (var row in rows) now.Rows.Add((part.Id, row));
            report.Took.Add((part.Id, kept != null ? null : seconds));
        }
        report.Seconds = clock.Elapsed.TotalSeconds;
        report.Stood = Spent.SoFar(Spent.Stood) - stood;
        if (report.Took.Exists(t => t.Seconds > 0.1)) Log.Info(FormattableString.Invariant($"ready {subject.Name}, seconds a part: {string.Join(", ", report.Took.Where(t => t.Seconds > 0.1).OrderByDescending(t => t.Seconds).Select(t => FormattableString.Invariant($"{t.Part} {t.Seconds:0.0}")))}"));
        // What is said of a row that is no more goes with it.
        foreach (var said in beside.Said.Where(s => now.Rows.Exists(r => r.Row.Id == s.Id))) now.Said.Add(said);
        report.Take(now);
        if (since) return report;
        now.Save(Worked(studio.Game, subject.Record));
        if (subject.Kind == Mesh && !now.Rows.Exists(r => IsFailed(r.Row))) Lately.Keep(studio, subject.Model);
        // One that says what is still so is left alone: other words, or other marks because the tool asks more or otherwise, are no news of the mesh. Where the tool
        // itself failed it knows less than the file does.
        IEnumerable<string> AsItStands(ReadyRecord its)
        {
            var told = new Report(subject.Name, its);
            told.Take(its);
            return told.Open.Select(r => "open " + r.Row.Id).Concat(told.Look.Select(r => "look " + r.Row.Id)).Concat(told.Accepted.Concat(told.Seen).Select(r => "said " + r.Row.Id)).Order(StringComparer.Ordinal);
        }
        if (args.Flag("keep") || report.Beside && !now.Rows.Exists(r => IsFailed(r.Row)) && (Behind(beside, marks, parts).Length > 0 || !AsItStands(beside).SequenceEqual(AsItStands(now)))) now.Save(subject.Record);
        report.Beside |= args.Flag("keep");
        return report;

        (List<ReadyRow> Rows, Exception? None, double Seconds) Asked(ReadyPart part)
        {
            var (own, rows) = (Stopwatch.StartNew(), new List<ReadyRow>());
            try { rows = [.. part.Rows(work)]; }
            catch (Exception e) { return ([], e, own.Elapsed.TotalSeconds); }
            // No step is told that can't be done.
            foreach (var row in rows.Where(r => r.Try.Length > 0 && subject.Clip == null))
                if (Tried.Fails(studio, subject.Model, row.Try) is { Length: > 0 } fails) (row.Try, row.Says) = ("", $"{row.Says}. No step: {(fails == Tried.Undone ? $"`{row.Try.Split('"')[1]}` {fails}" : $"the one there is was tried on a copy and can't be done: {fails}")}");
            // Nor one that closes or lays something under and breaks another place by it. Those of `broken` are judged where they are found (Causes).
            ReadyRow[] closing = part.Id == "broken" ? [] : [.. rows.Where(r => r.Try.Contains(" do=\"fill ", StringComparison.Ordinal) || r.Try.Contains(" do=\"tuck ", StringComparison.Ordinal))];
            foreach (var (row, brought) in closing.Zip(Together.Of(closing.Length, i => Tried.Brought(studio, subject.Model, closing[i].Try))))
                if (brought.Length > 0) (row.Try, row.Says) = ("", $"{row.Says}. No step: `{row.Try.Split('"')[1]}` was tried on a copy, and then there is, newly: {brought}");
            return (rows, null, own.Elapsed.TotalSeconds);
        }
    }

    // The row of a part in which the tool itself failed: asked again at each run, and nobody's to accept.
    private const string Failed = "tool.";
    private const string Refused = "the test of the project's mesh files refuses it";
    private const string News = "it is new or worse than in the last commit, so its maker's word doesn't close it";
    private static bool IsFailed(ReadyRow row) => row.Id.StartsWith(Failed, StringComparison.Ordinal);

    // Rows of one name keep their numbers from run to run, each by its place.
    internal static void Number(List<ReadyRow> rows, ReadyRecord before)
    {
        foreach (var alike in rows.GroupBy(r => KindOf(r.Id)).ToArray())
        {
            // What somebody said of one first: a place that no run found in between comes back under the name it was accepted by.
            var known = before.Said.Where(s => s.At != null).Select(s => (s.Id, At: s.At!.Value)).Concat(before.Rows.Where(r => r.Row.At != null).Select(r => (r.Row.Id, At: r.Row.At!.Value))).Where(k => KindOf(BaseOf(k.Id)) == alike.Key).DistinctBy(k => k.Id).ToList();
            var free = new List<ReadyRow>();
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in alike)
                if (row.At is { } at && known.Where(k => Vector3.Distance(k.At, at) < Near).OrderBy(k => Vector3.Distance(k.At, at)).FirstOrDefault() is { Id: not null } old)
                {
                    known.Remove(old);
                    taken.Add(row.Id = old.Id);
                }
                else free.Add(row);
            foreach (var row in free)
                for (var (n, name) = (1, row.Id); !taken.Add(row.Id = n == 1 ? name : $"{name}:{n}"); n++) { }
        }
    }

    // Rows that may be one and the same from run to run. A place where the skin breaks is named by the bone that is worst there, which may be the
    // next one after a change elsewhere: those are all of one kind, and know each other by their place.
    private static readonly string[] Others = ["clips", "torn", "loose", "stray", "stiff"];
    private static string KindOf(string id) => id.StartsWith("rig.", StringComparison.Ordinal) && id.IndexOf('.', 4) < 0 && !Others.Contains(id[4..]) ? "rig." : id;

    private static string BaseOf(string id) => id.LastIndexOf(':') is > 0 and var at && id[(at + 1)..].All(char.IsAsciiDigit) ? id[..at] : id;

    // What has been said of a row, where it still holds. why: where it doesn't.
    private static ReadySaid? Holding(ReadyRecord record, string part, ReadyRow row, out string why)
    {
        why = "";
        if (IsFailed(row)) return null;
        if (row.Firm)
        {
            if (record.Said.Find(s => s.Id == row.Id) is { } word) why = $"accepted before by {word.By}, but {Refused}";
            return null;
        }
        foreach (var said in record.Said.Where(s => s.Id == row.Id))
        {
            var word = said.Seen ? "seen" : "accepted";
            if (row.Fresh && said.Maker) { why = $"{word} before by {said.By}, who made it: {News}"; continue; }
            // What the tool no longer asks of the row, or asks besides, is no change; planes that turn as one now, or no longer, are.
            var changed = said.Lapsed || said.Of.Any(f => (row.Held.Length == 0 || row.Held.Contains(f.Path)) && record.Files.TryGetValue(f.Path, out var now) && now.Mark != f.Mark)
                || said.Of.Any(f => f.Path == ReadyMarks.Turned) != record.About(part, row, said.Seen).Any(f => f.Path == ReadyMarks.Turned);
            if (said.Seen && said.Asked > 0 && said.Asked != row.Asked) { why = $"{word} before by {said.By}, and asked otherwise since{(row.Since.Length > 0 ? " " + row.Since : "")}"; continue; }
            if (!changed && (said.Seen || (said.At is not { } was || row.At is not { } at || Vector3.Distance(was, at) <= Near * 2f) && (said.Size <= 0f || row.Size <= said.Size * Grown))) return said;
            why = $"{word} before by {said.By}, {(!said.Seen && said.Size > 0f && row.Size > said.Size * Grown ? FormattableString.Invariant($"at {said.Size:0.##}{said.Unit}: it is {row.Size:0.##}{row.Unit} now") : "and what it was said of has changed since")}";
        }
        return null;
    }

    // ---- what somebody says of a row ----

    private static readonly Regex Everybody = new(@"\b(others?|approved (ones?|characters?)|everybody|all of them)\b.{0,24}\b(have|has|do|does|too|as well|same)\b|\bsame as\b|\b(as|see) (above|before)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static Answer Said(Studio studio, ReadySubject subject, Args args)
    {
        if (args.Has("accept") && args.Has("seen")) throw new ArtException("accept= or seen=, one at a time");
        var seen = args.Has("seen");
        string[] asked = seen ? [.. args.List("seen").Distinct()] : [args.Text("accept")!.Trim()];
        // A number is one of the list that was shown.
        var before = Before(studio, subject);
        string[] ids = [.. asked.Select(which => int.TryParse(which, out var number) ? before.Numbered.ElementAtOrDefault(number - 1).Row?.Id ?? throw new ArtException($"there is no row {number} in the list of the last run: `ready {subject.Name}`") : which)];
        var by = args.Text("by")?.Trim() ?? "";
        if (by.Length < 2) throw new ArtException($"by= is missing: whose word it is, a name{(seen ? "" : ". A reason is not yours alone when you made it: say whose it is")}");
        var words = One(args.Text(seen ? "saw" : "why") ?? "");
        if (words.Count(char.IsLetter) < 20 || words.Split(' ').Length < 4) throw new ArtException(seen ? "saw= says what is to be seen on the picture, in a sentence" : "why= is the reason, in a sentence: what is there, and why it may stay");
        if (!seen && Everybody.IsMatch(words)) throw new ArtException("that others have it too is no reason: what is to be seen at this place, and why may it stay?");

        var report = Of(studio, subject, args.Only("mesh"));
        var record = report.Record;
        // All of them or none.
        var its = ids.Select((id, i) => Its(id, asked[i])).ToArray();
        var picture = "";
        if (seen)
        {
            if (args.Text("picture") is not { Length: > 0 } file) throw new ArtException($"picture= is missing: the file that was looked at{(its[0].Row.Picture.Length > 0 ? $"; `{its[0].Row.Picture}` makes one" : "")}");
            var path = new[] { args.From, studio.Game.Root }.Select(f => Path.GetFullPath(Path.Combine(f, file))).FirstOrDefault(File.Exists) ?? throw new ArtException($"there is no picture {file}");
            picture = $"{Path.GetFileName(path)} {ReadyMarks.OfFile(path)}";
        }
        var made = false;
        foreach (var (part, row) in its)
        {
            var (branch, maker) = ReadyMaker.Who(studio.Game.Root, subject.Record, record.Paths(part).Select(p => Path.Combine(studio.Game.Root, p)));
            if (row.Fresh && maker) throw new ArtException($"`{row.Id}` is not yours to accept: {News}. Mend it{(row.Try.Length > 0 ? $": {row.Try}" : "")}; or commit, and somebody who didn't make it looks at it and accepts it in a checkout of their own");
            made |= maker;
            record.Said.RemoveAll(s => s.Id == row.Id);
            record.Said.Add(new ReadySaid(row.Id, seen, words, by)
            {
                From = branch, Maker = maker, On = DateTime.Now.ToString("yyyy-MM-dd"), Picture = picture, Size = seen ? 0f : row.Size, Unit = row.Unit, At = row.At,
                Asked = row.Asked, Of = record.About(part, row, seen),
            });
        }
        record.Save(subject.Record);
        report.Beside = true;
        report.Take(record);
        return new Answer { Text = $"{string.Join(", ", ids)}: {(seen ? "seen" : "accepted")} by {by}{(made ? ", who made it or works where it was made: whoever reads the list sees that" : "")}. {report.Line()}", Code = report.IsReady ? 0 : 1 };

        (string Part, ReadyRow Row) Its(string id, string which)
        {
            if (record.Rows.Find(r => r.Row.Id == id) is not { Row: { } row } found)
                throw new ArtException(which.Contains('*') || which == "all" ? "one row at a time: each has its own reason" : before.Record.Rows.Exists(r => r.Row.Id == id) ? $"`{id}` is no more: nothing to say of it" : $"there is no row `{id}`; there is {string.Join(", ", report.Numbered.Select(r => r.Row.Id))}{(report.Shared.Length > 0 ? $"; {report.Shared}" : "")}");
            if (row.State == ReadyState.Passed) throw new ArtException($"`{id}` has passed");
            if (IsFailed(row)) throw new ArtException($"`{id}` is a fault of the tool itself, nothing of {subject.Name} to accept: whoever keeps the tool mends it, and the next run asks it again");
            if (row.Firm) throw new ArtException($"`{id}` is not to be accepted: {Refused}. Mend it{(row.Try.Length > 0 ? $": {row.Try}" : "")}");
            if (seen && row.State != ReadyState.Look) throw new ArtException($"`{id}` is measured, not looked at: mend it, or accept={id}");
            if (record.Said.Exists(s => !ids.Contains(s.Id) && s.Words.Equals(words, StringComparison.OrdinalIgnoreCase))) throw new ArtException("the same words stand at another row already: what is it at this one?");
            return found;
        }
    }

    public static string One(string text) => Regex.Replace(text.Replace('"', '\''), @"\s+", " ").Trim();

    // ---- the answer ----

    private sealed class Report(string name, ReadyRecord record)
    {
        public ReadyRecord Record = record;
        public string Note = "", Shared = "";            // Shared: told, and nothing that is open
        public string Than = "";                        // since=: what is told is only what that one hasn't
        public bool Beside;                             // its file is there
        public bool Listed;                             // read, not run: every row with its call
        public readonly List<(string Part, ReadyRow Row)> Open = [], Look = [];
        public readonly List<(ReadyRow Row, ReadySaid Said)> Accepted = [], Seen = [];
        public readonly List<(string Part, double? Seconds)> Took = [];     // each by itself: several at a time
        public double Seconds;                          // all of them
        public int Stood;                               // places whose steps were not tried again
        public bool IsReady => Open.Count == 0 && Look.Count == 0 && Note.Length == 0 && Record.Parts.Count > 0;
        public IEnumerable<(string Part, ReadyRow Row)> Numbered => Open.Concat(Look);

        public void Take(ReadyRecord now)
        {
            Record = now;
            Open.Clear(); Look.Clear(); Accepted.Clear(); Seen.Clear();
            foreach (var (part, row) in now.Ranked.Where(r => r.Row.State != ReadyState.Passed))
                if (Holding(now, part, row, out _) is { } said) (said.Seen ? Seen : Accepted).Add((row, said));
                else (row.State == ReadyState.Open ? Open : Look).Add((part, row));
        }

        // How it stands, in one line.
        public string Counts()
        {
            var made = Accepted.Concat(Seen).Count(s => s.Said.Maker);
            string[] said = [.. new[] { Open.Count > 0 ? $"{Open.Count} open" : "", Look.Count > 0 ? $"{Look.Count} to look at" : "", Accepted.Count > 0 ? $"{Accepted.Count} accepted" : "", Seen.Count > 0 ? $"{Seen.Count} seen" : "" }.Where(s => s.Length > 0)];
            return string.Join(", ", said) + (made > 0 ? $" ({made} by its maker alone)" : "");
        }

        // Beside another it is no word on the whole: that has a word of its own.
        private string Word(string ready) => Than.Length == 0 ? IsReady ? ready : "NOT READY" : IsReady ? $"nothing worse since {Than}" : $"WORSE since {Than}";

        public string Line() => $"{name}: {Word("ready")}{(Counts() is { Length: > 0 } counts ? ": " + counts : "")}{(Note.Length > 0 ? $"; {Note}" : "")}"
            + (IsReady ? "" : $": {string.Join(", ", Numbered.Take(6).Select(r => r.Row.Id))}{(Open.Count + Look.Count > 6 ? " ..." : "")}".TrimEnd(' ', ':'));

        // only: words of the rows to tell; none: all of them.
        public string Text(params string[] only)
        {
            var text = new StringBuilder($"{name}: {Word("READY")}{(Counts() is { Length: > 0 } counts ? ": " + counts : "")}; {Record.Parts.Count} parts");
            if (Took.Count > 0) text.Append(FormattableString.Invariant($", {Took.Count(t => t.Seconds == null)} of them as kept, {Seconds:0.0} s"));
            text.Append(Than.Length > 0 ? $"; whether it is finished: ready {name}\n" : "\n");
            if (Shared.Length > 0) text.Append(Shared).Append('\n');
            if (Note.Length > 0) text.Append(Note).Append('\n');
            var n = 0;
            Rows("OPEN", Open);
            // What no number tells is looked at once the rest is done, and asked again after each edit till then: its names, and the calls where the list is read.
            var later = Open.Count > 0 && !Listed && only.Length == 0 ? Look.Where(l => l.Part == "look").ToList() : [];
            Rows("TO LOOK AT", Look, later);
            if (only.Length > 0)
            {
                var (told, all) = (Open.Concat(Look).Count(r => Wanted(r.Row)), Open.Count + Look.Count);
                return text.Append(told == 0 ? $"nothing open and nothing to look at of {string.Join(", ", only)}; {all} other rows" : $"{all - told} other rows").Append(" (without `rows` all are told)").ToString();
            }
            foreach (var some in Look.Except(later).Where(l => l.Row.Shots.Length > 0).GroupBy(l => l.Part).Where(g => g.Count() > 1))
                text.Append($"   {string.Join(", ", some.Select(l => l.Row.Id))} by one picture: look {name.Split(':')[0]} shots=\"{string.Join("; ", some.Select(l => l.Row.Shots))}\"; then ready {name} seen={string.Join(',', some.Select(l => l.Row.Id))} saw=\"...\" picture=<file> by=<who looked>\n");
            Told("ACCEPTED, for whoever judges it", Accepted);
            Told("SEEN", Seen);
            var busy = Open.Concat(Look).Select(r => r.Part).ToHashSet();
            var passed = Record.Parts.Keys.Where(p => !busy.Contains(p)).Select(p => p + (Record.Rows.Find(r => r.Part == p && r.Row.State == ReadyState.Passed).Row is { Says.Length: > 0 } row ? $" ({row.Says})" : "")).ToArray();
            if (passed.Length > 0) text.Append($"PASSED: {string.Join(", ", passed)}\n");
            // What a part says besides the rows that keep it open, and besides its first.
            string[] besides = [.. Record.Rows.Where(r => r.Row is { State: ReadyState.Passed, Says.Length: > 0 }).GroupBy(r => r.Part).SelectMany(g => busy.Contains(g.Key) ? g : g.Skip(1)).Select(r => r.Row.Says)];
            if (besides.Length > 0) text.Append($"besides: {string.Join("; ", besides)}\n");
            if (Stood > 0) text.Append($"as before: what was tried for {Stood} place{(Stood > 1 ? "s" : "")}, for no change since reaches there\n");
            var slow = Took.Where(t => t.Seconds >= 0.1).OrderByDescending(t => t.Seconds).ToArray();
            if (slow.Length > 0) text.Append($"took: {string.Join(", ", slow.Select(t => FormattableString.Invariant($"{t.Part} {t.Seconds:0.0} s")))}\n");
            if (Open.Count > 0) text.Append($"A row goes by its mend, or by a reason: ready {name} accept=<row> why=\"...\" by=<whose word>\n");
            if (Look.Count > 0) text.Append($"Seen: ready {name} seen=<row> saw=\"...\" picture=<file> by=<who looked>; best by somebody who didn't make it\n");
            if (IsReady && !Beside && Took.Count > 0) text.Append($"For the game's tests: ready {name} keep=on, and commit the file it writes\n");
            return text.ToString().TrimEnd();

            bool Wanted(ReadyRow row) => only.Length == 0 || only.Any(o => row.Id.Contains(o, StringComparison.OrdinalIgnoreCase) || row.Says.Contains(o, StringComparison.OrdinalIgnoreCase));

            void Rows(string title, List<(string Part, ReadyRow Row)> rows, List<(string Part, ReadyRow Row)>? later = null)
            {
                if (rows.Any(r => Wanted(r.Row))) text.Append(title).Append('\n');
                foreach (var (part, row) in rows)
                {
                    if (!Wanted(row)) { n++; continue; }
                    if (later?.Exists(l => l.Row == row) == true) { n++; continue; }
                    Holding(Record, part, row, out var why);
                    text.Append($"{++n}. {row.Id}: {row.Says}{(why.Length > 0 ? $" ({why})" : "")}\n");
                    if (row.Try.Length > 0) text.Append($"   to try: {row.Try}\n");
                    if (row.Picture.Length > 0) text.Append($"   picture: {row.Picture}\n");
                }
                if (later?.Count > 0) text.Append($"{later.Count} looks for the end, when nothing is open: {string.Join(", ", later.Select(l => l.Row.Id))} (their calls: ready {name} list=true)\n");
            }

            void Told(string title, List<(ReadyRow Row, ReadySaid Said)> rows)
            {
                if (rows.Count > 0) text.Append(title).Append('\n');
                foreach (var (row, said) in rows)
                    text.Append($"   {row.Id}: {row.Says}\n      \"{said.Words}\", {said.By} on {said.On}{(said.Maker ? ", ITS MAKER" : "")}{(said.From.Length > 0 ? $", from {said.From}" : "")}{(said.Picture.Length > 0 ? $", {said.Picture.Split(' ')[0]}" : "")}\n");
            }
        }
    }
}
