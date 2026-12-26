//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  rig: where a character breaks in the poses its clips really play (Breaks), beside what the approved ones do
//  at that place, with why (Blame) and the step of `edit` to try. In colours: grey is well, yellow at the limit,
//  red at twice, magenta past that.
//
//  Its clips are what counts; the test poses of its skeleton (TestPoses) are gone through as well, so that one with three calm
//  clips, or none yet, is held to the same: what only they show is said to be so, with how far its clips go that way.
//
//  Whether a joint keeps its form is measured by itself: the skin's numbers get the better the more the weights are smoothed. How much of
//  its thickness it keeps (Holds), whether an elbow or a knee has a corner (Corner), what a raised
//  arm draws along (Drag), and whether chest and blade go with the collar bone (Shoulder), which is to be looked at.
//
//  Three verdicts, as in check: worse than on the approved ones; as they do it, which is no fault of the rig but may
//  be the clip's, so it is always named (`check` judges the clip); and not known, where none are named. A clip that could not be played is said to be not looked at.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Rig
{
    public static readonly Call Call = new("rig",
        "Where a rigged mesh breaks in the poses its clips really play: every clip is measured, the worst poses are looked at, and the test poses every body is bent into besides (elbows, knees, arms up, trunk turned ...: `poses`). Joints that cave in, elbows and knees that bend like a hose, a trunk that a raised arm draws along, shoulders that stand still when it goes up, whatever the skin's numbers say; pinched joints, skin wrung about a bone, faces stretched or squashed too far, and faces that stretch or turn unlike those round them. The largest on the screen first, at most ten lines, each with clip, frame, joint, place, the same place on the approved ones (what they do as well is no fault), what is wrong in the weights there, and the step of `edit` to try. With a sheet: the furthest poses, then each place whole and close, in colours (yellow at the limit, red at twice it) and as it is. `since=HEAD` tells only what your own change broke; `view=weights bone=LeftArm` shows one bone's weights as colours. The numbers don't see everything: look at the furthest poses too.",
        [
            new("mesh", ParamKind.List, "the rigged mesh, by name or file; name@revision as git has it; several, `zebra_*`: one list, words only; `zebra:run_*`: in those clips", Main: true, Needed: true),
            new("clip", ParamKind.List, "only in these of its clips (default: all it plays, art.cfg [plays]), named as in `look`: also a file, or takes of the running game, moment:chase, moment:hit_*@films/a; `*` for any part of a name"),
            new("since", ParamKind.Text, "only what a git revision (HEAD) didn't have yet, or `file`: what your draft broke, or another mesh, by name or a file anywhere (D:/x/before.mesh); both in the same poses of today's clips"),
            new("poses", ParamKind.Text, "only in these poses, not in the worst of its clips: `landing:0; run:4,9`"),
            new("beside", ParamKind.List, "the approved ones to hold it against, by name or kind (default: its kind's in art.cfg [approved])"),
            Cameras.Param,
            new("view", ParamKind.Text, "`weights`: how much each place hangs on one bone, blue nothing, red all of it"),
            new("bone", ParamKind.Text, "with view=weights: which bone"),
            new("frame", ParamKind.Number, "with view=weights and one clip: in that frame of it (default: at rest)"),
            new("drag", ParamKind.Text, "an upper arm, LeftArm: a table of what it and its collar bone hold of chest, blade, top and flank by distance from the joint, and how far that moves; with since= or beside= the same of those under it"),
            new("all", ParamKind.Flag, "also specks, and skin that is drawn out, squashed or wrung without a line to be seen of it"),
            new("picture", ParamKind.Flag, "false: words only"),
            new("light", ParamKind.Text, "a level whose light the picture is in, as in `look`"),
            new("size", ParamKind.Number, "a cell's height in pixels"),
            new("out", ParamKind.Text, "the .png to write"), Studio.Parent, Studio.As, Cinema.Build,
        ], (studio, args) => Studio.Judged(Run(studio, args), args));

    private const int Told = 10, Beside = 3;
    private const float Alike = 1.25f, AsLarge = 1.5f, AndSo = 4.5e-4f;       // so much past an approved one's is still as it does it (15 cm2 more, on a person)
    private const float LeastPixels = 6f, LeastStreaked = 18f, Least = 3e-4f;     // on the game's screen; without a camera of its height squared: 10 cm2 on a person

    private static readonly ConditionalWeakTable<Model, Dictionary<string, Breaks>> Known = [];

    public static Answer Run(Studio studio, Args args)
    {
        // Each mesh with the clips said behind its name.
        var asked = new List<(string Mesh, List<string> Clips)>();
        foreach (var name in args.List("mesh"))
        {
            var (mesh, clip) = ClipFaults.Parse(name) ?? (name, "");
            foreach (var one in mesh.Contains('*') ? studio.Game.Named(mesh, args.From).Where(n => !n.EndsWith(".vfx3d", StringComparison.OrdinalIgnoreCase)) : [mesh])
            {
                if (asked.FindIndex(a => a.Mesh == one) is var at && at < 0) { at = asked.Count; asked.Add((one, [])); }
                if (clip.Length > 0) asked[at].Clips.Add(clip);
            }
        }
        if (asked.Count > 1 && args.Has(Studio.As.Name)) throw new ArtException("`as` is for one mesh at a time");
        if (asked.Count == 0) throw new ArtException($"rig: `{args.Text("mesh")}` is no mesh");
        if (asked.Exists(a => a.Clips.Count > 0) && args.Has("clip")) throw new ArtException("the clips either behind the mesh, `zebra:run`, or as clip=run");
        Args Of((string Mesh, List<string> Clips) one) => one.Clips.Count > 0 ? args.With("mesh", one.Mesh).With("clip", string.Join(',', one.Clips)) : args.With("mesh", one.Mesh);
        // Of the clips asked for, or of all it plays.
        string Unread() => args.Has("view") || args.Has("drag") ? "" : ClipFaults.Unread(studio.Game, asked.SelectMany(a =>
        {
            try
            {
                var model = studio.Model(a.Mesh, args.From, args);
                string[] clips = [.. a.Clips.Count > 0 ? a.Clips : [.. args.List("clip")]];
                return (clips.Length > 0 && !clips.Any(c => c.Contains('*')) ? clips : model.Played).Select(c => $"{model.Name}:{c}").ToArray();
            }
            catch (Exception) { return []; }          // told where it was asked
        }));
        if (asked.Count == 1)
        {
            var one = One(studio, Of(asked[0]));
            if (Unread() is { Length: > 0 } unread) one.Text = $"{one.Text}\n{unread.TrimEnd()}";
            return one;
        }
        if (args.Has("out") || args.Has("view")) throw new ArtException("`out` and `view` are for one mesh at a time");
        var (all, failed) = (new Answer(), 0);
        foreach (var one in asked)
            try
            {
                var its = One(studio, args.Has("picture") ? Of(one) : Of(one).With("picture", "false"));
                (all.Text, failed) = ($"{all.Text}{its.Text}\n\n", failed + (its.Failed ? 1 : 0));
                all.Pictures.AddRange(its.Pictures);
            }
            catch (Exception e) { (all.Text, failed) = ($"{all.Text}{one.Mesh}: {Unforeseen.Tell($"rig {one.Mesh}", e)}\n\n", failed + 1); }
        all.Failed = failed == asked.Count;
        all.Text += Unread();
        all.Text += args.Has("picture") ? "" : "pictures: one mesh by itself, or picture=true";
        all.Text = all.Text.TrimEnd();
        return all;
    }

    private static Answer One(Studio studio, Args args)
    {
        var model = studio.Model(args.Text("mesh")!, args.From, args);
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones, so nothing to break");
        if (model.Skeleton.Vertices.Length == 0) throw new ArtException($"`{model.Name}` has bones and no skin of its own, so nothing to break");
        if (args.Text("view") is { Length: > 0 } view)
            return view.Equals("weights", StringComparison.OrdinalIgnoreCase) ? Weights.Shown(studio, model, args) : throw new ArtException($"rig has no view `{view}`, only weights");
        if (args.Has("drag")) return Reach.Shown(studio, model, args);
        if (args.Has("bone") || args.Has("frame")) throw new ArtException("bone= and frame= are for view=weights; clip= takes whole clips");
        if (StiffParts.Of(studio.Game, model) is { } parts) return parts.Answer(model);
        var left = new StringBuilder();
        if (args.List("clip") is { Length: > 0 } asked && asked.Any(c => c.Contains('*'))) args = args.With("clip", string.Join(',', asked.SelectMany(c => Clips.Fitting(studio, model, c, args, left)).Distinct()));
        foreach (var clip in args.List("clip")) Clips.Find(studio, model, clip, args.From, out _, args);        // says which there are

        var named = Art.Since.Poses(model, args);
        var breaks = Of(studio, model, Art.Since.Clips(model, args), args, named);
        var text = new StringBuilder();
        if (breaks.Looked == 0 || breaks.Clips == 0 && breaks.Failed.Count > 0)
        {
            text.Append($"{model.Name}: NOT LOOKED AT: {(breaks.Failed.Count > 0 ? "none of its clips could be played" : model.Clips.Any() ? "it plays none of its clips" : "it has no clips and its skeleton neither test poses nor limits, so nobody knows how it bends (parent=, clips in its file, or `poses`)")}\n");
            Missed(text, breaks);
            if (!args.Has("clip") && named == null) text.Append(Plays.Note(studio.Game, model));
            return new Answer { Text = text.ToString().TrimEnd(), Failed = true };
        }

        var found = breaks.Found.Where(f => args.Flag("all") || Shows(breaks, f)).ToList();
        var small = breaks.Found.Count - found.Count;
        // All places at their worst, one number to hold a change against.
        float Sum(Breaks b) => Placed(b.Found.Where(f => args.Flag("all") || Shows(b, f))).Sum(p => p.Break.Area) * 1e4f;
        var sum = FormattableString.Invariant($"{Sum(breaks):0} cm2 past the limits in all");
        var before = 0;
        var form = !args.Has("clip") && named == null;
        var them = form ? Holds.Beside(studio, model, args.List("beside")) : [];
        var looks = "";
        if (args.Text("since") is { Length: > 0 } since)
        {
            before = Since(studio, model, breaks, found, since, args, out var old);
            Missed(text, old, $" at {since}");
            sum += FormattableString.Invariant($", {Sum(old):0} at {since}");
            var (cameras, older) = (Cameras.Of(studio.Game, args), Art.Since.Of(studio, model, since, args.From));
            var (seen, saw) = (Cameras.For(model, cameras), Cameras.For(older, cameras));
            float[] both = [Looks(studio, breaks, them, form), Looks(studio, old, them, form)];
            if (form) both = [both[0] + Teeth.Spoil(studio, older, model, seen) * 1e4f, both[1] + Teeth.Spoil(studio, model, older, saw) * 1e4f];
            looks = FormattableString.Invariant($"; as one sees it {both[0]:0}, {both[1]:0} at {since}");
        }
        else looks = FormattableString.Invariant($"; as one sees it {Looks(studio, breaks, them, form):0}");
        // What the body or its clothes cover in that pose is one line at the end.
        var covered = args.Flag("all") ? [] : Placed(found.Where(f => f.Covered));
        found.RemoveAll(f => f.Covered && !args.Flag("all"));

        // What the approved ones do as well, half of them at least: one may have a fault of its own there.
        var beside = found.Count == 0 ? [] : Others(studio, model, args, why => text.Append(why));
        // Where only some clips are asked for, theirs too.
        var sums = beside.Select(b => (b.Name, Breaks: args.List("clip") is not { Length: > 0 } some ? b.Breaks : some.Where(c => b.Breaks.Model.Listed(c) != null).ToArray() is { Length: > 0 } its ? Of(studio, b.Breaks.Model, its, args) : null)).Where(b => b.Breaks != null).Select(b => FormattableString.Invariant($"{b.Name} {Sum(b.Breaks!):0}")).ToArray();
        if (sums.Length > 0) sum += $" ({string.Join(", ", sums)})";
        sum += looks;
        // One's own change is told whoever else has the like, with their numbers beside it.
        var excused = args.Has("since") ? [] : Placed(found.Where(f => TheyToo(beside, breaks, f)));
        var alike = found.RemoveAll(excused.SelectMany(e => e.Also.Prepend(e.Break)).ToHashSet().Contains);

        // One place, whatever is wrong there.
        var told = Placed(found);
        // What is too small to be told by itself says more of a place that is told.
        foreach (var f in breaks.Found.Where(f => !args.Has("since") && !told.Exists(t => t.Break == f || t.Also.Contains(f))))
            told.Find(t => f.In == t.Break.In && f.Faces.Count(t.Break.Faces.Contains) * 2 >= f.Faces.Length).Also?.Add(f);

        // Whether each joint keeps its thickness: another question, and no answer to the first says anything of it.
        var tested = TestPoses.Of(studio.Game, model) != null;
        var caved = !form ? [] : Holds.Of(studio.Game, model, them);
        if (args.Text("since") is { Length: > 0 } then) caved = Holds.New(model, caved, Art.Since.Of(studio, model, then, args.From), Holds.Of(studio.Game, Art.Since.Of(studio, model, then, args.From), them));
        (Holds.Hold Hold, bool Twin)[] pairs = [.. Holds.Paired(model, caved)];
        var blame = breaks.Blame;
        // Steps are tried for each joint, form and place: all side by side.
        var trials = Together.Of<object>(1 + pairs.Length + Math.Min(Told, told.Count), i =>
            i == 0 ? !form ? new List<ReadyRow>() : Formed(studio, model, them, args)
            : i <= pairs.Length ? Held(studio, model, pairs[i - 1].Hold, them, pairs[i - 1].Twin) is var its ? $"broken: {its.Says}{(pairs[i - 1].Twin ? "; the other side too" : "")}{Tell(its.Step)}\n" : ""
            : $"{i - pairs.Length}. {Line(studio, breaks, blame, told[i - pairs.Length - 1].Break, told[i - pairs.Length - 1].Also, beside)}\n");
        var formed = (List<ReadyRow>)trials[0];
        var teeth = args.Text("since") is { Length: > 0 } once && form ? Teeth.Said(studio, Art.Since.Of(studio, model, once, args.From), model, Cameras.For(model, Cameras.Of(studio.Game, args)), $"rig {studio.Game.Again(model.File, model.Name)} since={once}", args.Flag("all")) : "";
        var where = FormattableString.Invariant($"{(breaks.Clips == 0 && breaks.Failed.Count == 0 ? $"it has no clips, so by {(TestPoses.ByLimits(studio.Game, model) ? "its joints' limits" : "the test poses")} alone" : $"{breaks.Frames:n0} frames of {breaks.Clips} clip{(breaks.Clips == 1 ? "" : "s")}{(breaks.Tested ? " and the test poses" : "")} measured")}, {breaks.Looked} poses looked at");
        // The first line is the verdict on all below it. An older one's own are no news.
        var (torn, uneven) = blame.Facts();
        var strays = blame.Strays();
        var past = args.Text("since") is { Length: > 0 } earlier && Art.Since.Of(studio, model, earlier, args.From) is var was ? new Blame(was.Name, was.Source) : null;
        var (tears, stray) = (past != null && torn.Length <= past.Facts().Torn.Length ? 0 : torn.Length, past != null && strays.Count <= past.Strays().Count ? 0 : strays.Count);
        var places = told.Count == 1 ? "1 place" : $"{told.Count} places";
        text.Insert(0, $"{model.Name}: " + (caved.Count > 0 ? $"{caved.Count} joint{(caved.Count > 1 ? "s cave" : " caves")} in; " : "") + (teeth.Contains("! ", StringComparison.Ordinal) ? "a border goes in teeth where it bends, so it is worse whatever the sum says; " : "") + Headline(formed) + (tears > 0 ? $"tears where {tears} vertices lie on others and have not the same weights; " : "") + (stray > 0 ? $"weights that belong elsewhere in {Steps.Of(stray, "places")}; " : "") + (told.Count == 0 ? "nothing past the limits" : $"past the limits in {places}")
            + (args.Has("since") ? $" that wasn't at {args.Text("since")}{(before > 0 ? $" ({before} there already)" : "")}" : "")
            + (alike > 0 ? $"{(told.Count == 0 ? " but" : ";")} {alike} more that {string.Join(", ", beside.Select(b => b.Name))} have too{(beside.Count > 1 ? " (half of them or more)" : "")}, no fault of the rig" : told.Count > 0 && beside.Count > 0 && !args.Has("since") ? $" and worse there than {string.Join(", ", beside.Select(b => b.Name))}" : "")
            + $"; {where}{(small > 0 ? $"; {small} places left out that are specks or show no streaks (all=true)" : "")}{(covered.Count > 0 ? $"; {covered.Count} covered in the pose where it is past them" : "")}; {sum}\n");
        Missed(text, breaks);
        text.Append(left);
        if (!args.Has("clip") && named == null) text.Append(Plays.Note(studio.Game, model));
        // What was so before is no news, and named by the call without since=.
        string[] stood = [.. new[] { torn.Length > 0 && tears == 0 ? $"{Steps.Of(torn.Length, "vertices")} that lie on others and have not the same weights" : "", strays.Count > 0 && stray == 0 ? $"weights that belong elsewhere in {Steps.Of(strays.Count, "places")}" : "" }.Where(l => l.Length > 0)];
        if (tears > 0) text.Append($"broken: {blame.Vertices(torn)} lie on others and have not the same weights: the surface tears there\n");
        if (stray > 0) foreach (var (why, step) in strays.Take(4)) text.Append($"broken: {why}{Tell(Tried.Fails(studio, model, step).Length > 0 ? "" : step)}\n");
        if (uneven.Length > 0) text.Append($"the weights of {blame.Vertices(uneven)} are not 1 in sum; the importer evens them out\n");
        if (blame.Aside() is not { } aside) text.Append("not known: whether a joint lies where the limb bends: left and right are not alike at rest\n");
        else foreach (var (bone, twin, off) in aside.Take(4)) text.Append(FormattableString.Invariant($"to look at: {bone} lies {off * 100f:0.#} cm from the place opposite {twin}: one of the two is not where the limb bends\n"));
        foreach (var said in trials[1..(1 + pairs.Length)]) text.Append(said);
        text.Append(teeth);
        foreach (var f in formed) text.Append($"{(f.State == ReadyState.Look ? "to look at" : "broken")}: {f.Says}{Tell(f.Try)}\n   picture: {f.Picture}\n");
        if (!args.Has("clip") && named == null && !args.Has("since") && caved.Count == 0)
            text.Append(tested ? "each joint keeps its thickness in the test poses. That is measured by itself: few and small places above are no proof of it\n" : "not known: whether each joint keeps its thickness: its skeleton has no test poses (`poses`). Few and small places are no proof of it\n");
        foreach (var line in trials[(1 + pairs.Length)..]) text.Append(line);
        if (told.Count > Told) text.Append($"and {told.Count - Told} more, smaller\n");
        if (excused.Count > 0)
        {
            // Whoever plays the clip has it: then it is the clip's, and nobody else would say so.
            text.Append($"the same on {string.Join(", ", beside.Select(b => b.Name))}, so the clip's if it is a fault (`check {model.Name}:{excused[0].Break.In.Clip}` judges that; `ready` has it to be looked at): ");
            if (args.Flag("all")) text.Append('\n').AppendJoin('\n', excused.Select((e, i) => $"{Letter(i)}. {Line(studio, breaks, blame, e.Break, e.Also, beside)}")).Append('\n');
            else text.AppendJoin("; ", excused.Take(3).Select(e => Short(e.Break))).Append(excused.Count > 3 ? $"; and {excused.Count - 3} more (all=true)\n" : "\n");
        }
        if (covered.Count > 0) text.Append($"hardly seen, covered in {(covered.Count == 1 ? "that pose" : "those poses")}: ").AppendJoin("; ", covered.Take(3).Select(c => Short(c.Break))).Append($"{(covered.Count > 3 ? $"; and {covered.Count - 3} more" : "")} (rig {studio.Game.Again(model.File, model.Name)}{(args.Text("since") is { Length: > 0 } held ? $" since={held}" : "")} all=true)\n");
        if (stood.Length > 0) text.Append($"so before, and no worse: {string.Join("; ", stood)} (rig {studio.Game.Again(model.File, model.Name)})\n");
        if (told.Count > 0 && beside.Count == 0) text.Append("not known: whether the approved ones do the same, none are named for its kind (beside=, or art.cfg [approved]). Bends that every character has are among these: look at the pictures\n");

        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (!args.Has("picture") || args.Flag("picture")) studio.Sheet(answer, Rows(breaks, [.. told.Select((t, i) => (t.Break, $"{i + 1}")).Concat(args.Flag("all") ? excused.Select((e, i) => (e.Break, Letter(i))) : []).OrderByDescending(t => t.Break.Share).ThenByDescending(t => t.Break.Area).Take(Told)], args), $"{model.Name}_rig", args);
        return answer;
    }

    // Takes away what was there already, and says how many.
    private static int Since(Studio studio, Model model, Breaks breaks, List<Break> found, string since, Args args, out Breaks old)
    {
        var older = Art.Since.Of(studio, model, since, args.From);
        if (!older.Rigged) throw new ArtException($"{model.Name} had no bones at {since}, so there is nothing to hold it against: leave since= away");
        // In the same poses, so that nothing is new only because nobody looked; both in today's clips: what a clip's change does is for `compare`.
        var clips = Art.Since.Clips(model, args) is { Length: > 0 } only ? only : [.. model.Played];
        var named = Art.Since.Poses(model, args)?.Select(p => new Played(p.Clip, p.Frame));
        var then = old = new Breaks(older, clips, Cameras.For(older, Cameras.Of(studio.Game, args)), named ?? found.Select(f => f.In), c => model.Listed(c) is { } listed ? older.Take(model.Read(listed)) : Clips.Find(studio, older, c, args.From, out _, args), breaks.Tested ? TestPoses.Of(studio.Game, older) : null, named != null);
        return found.RemoveAll(f => WasThere(then, breaks, f));
    }

    // The approved ones of its kind, a few, and where each breaks.
    private static List<(string Name, Breaks Breaks)> Others(Studio studio, Model model, Args args, Action<string>? not = null)
    {
        var beside = new List<(string Name, Breaks Breaks)>();
        foreach (var name in Approved.For(studio, model.JudgedFile, args.List("beside")))
        {
            if (beside.Count == Beside) break;
            try { if (studio.Model(name, args.From) is { Rigged: true } other && Of(studio, other, [], args) is { Looked: > 0 } its) beside.Add((name, its)); }
            catch (ArtException e) { not?.Invoke($"NOT HELD AGAINST {name}: {e.Message}\n"); }
        }
        return beside;
    }

    // Whether half of them at least break there as well, and as badly.
    private static bool TheyToo(List<(string Name, Breaks Breaks)> beside, Breaks breaks, Break f) =>
        beside.Count > 0 && beside.Count(b => b.Breaks.Found.Exists(o => Same(o, b.Breaks, f, breaks) && AsBad(o, f, Alike) && f.Area / Squared(breaks) <= MathF.Max(o.Area / Squared(b.Breaks) * AsLarge, o.Area / Squared(b.Breaks) + AndSo))) * 2 >= beside.Count;

    // ---- for `ready` ----

    // Every place, each decided by itself. To be looked at is what the approved ones do as well, which `rig` calls no fault of the rig, and what only a
    // test pose shows and its clips come nowhere near: it may be told of a pose the game never plays.
    public static IEnumerable<ReadyRow> Rows(ReadyWork work)
    {
        var (studio, model, args) = (work.Studio, work.Subject.Model, work.Args.Only("since", Cameras.Param.Name));
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return [new ReadyRow { Id = "rig", State = ReadyState.Passed, Says = "it has no bones of its own that move a skin" }];
        if (StiffParts.Of(studio.Game, model) is { } parts) return [parts.Row(model)];
        // That there is nothing to bend it by is the row skeleton.poses.
        if (!model.Played.Any() && TestPoses.Of(studio.Game, model) == null) return [new ReadyRow { Id = "rig", State = ReadyState.Passed, Says = "nothing bends it: no clips and no test poses" }];
        var (breaks, rows) = (Of(studio, model, [], args), new List<ReadyRow>());
        if (breaks.Failed.Count > 0) rows.Add(new ReadyRow { Id = "rig.clips", Past = 100f, Says = $"{breaks.Failed.Count} of its clips could not be played: {string.Join("; ", breaks.Failed.Take(3))}" });
        var found = breaks.Found.Where(f => Shows(breaks, f)).ToList();
        if (args.Text("since") is { Length: > 0 } since) Since(studio, model, breaks, found, since, args, out _);
        var covered = Placed(found.Where(f => f.Covered));
        found.RemoveAll(f => f.Covered);
        if (covered.Count > 0) rows.Add(new ReadyRow { Id = "rig.covered", State = ReadyState.Passed, Says = $"covered in the pose where it is past the limits, so hardly seen: {string.Join("; ", covered.Take(3).Select(c => Short(c.Break)))}{(covered.Count > 3 ? $"; and {covered.Count - 3} more" : "")} (rig {studio.Game.Again(model.File, model.Name)} all=true)" });
        var blame = breaks.Blame;
        if (!args.Has("since"))
        {
            if (blame.Facts().Torn is { Length: > 0 } torn) rows.Add(new ReadyRow { Id = "rig.torn", Past = 50f, Size = torn.Length, Unit = " vertices", Says = $"{blame.Vertices(torn)} lie on others and have not the same weights: the surface tears there", Try = $"edit {model.Name} do=\"weights {blame.Vertices(torn).Split(' ')[^1]} smooth=1\"" });
            foreach (var loose in Loose.Of(studio, model, Cameras.For(model, Cameras.Of(studio.Game, args)))) rows.Add(new ReadyRow { Id = "rig.loose", Past = 45f, Size = loose.Gap * 100f, Unit = " cm", At = loose.At, Says = loose.Says, Try = loose.Step(model.Name), Picture = FormattableString.Invariant($"look {model.Name} clip={loose.Clip} frame={loose.Frame:0} close=near:{loose.At.X:0.###},{loose.At.Y:0.###},{loose.At.Z:0.###},{MathF.Max(loose.Reach, 0.05f):0.###}") });
            foreach (var (why, step) in blame.Strays()) rows.Add(new ReadyRow { Id = "rig.stray", Past = 40f, Says = why, Try = step });
            foreach (var (bone, twin, off) in blame.Aside() ?? []) rows.Add(new ReadyRow { Id = "rig.twin." + MeshWhole.LastOf(bone), State = ReadyState.Look, Past = 1f, Size = off * 100f, Unit = " cm", Says = FormattableString.Invariant($"{bone} lies {off * 100f:0.#} cm from the place opposite {twin}: does each lie where its limb bends?"), Picture = $"look {model.Name} bend={bone}:60" });
        }
        var them = Holds.Beside(studio, model, []);
        var caved = Holds.Of(studio.Game, model, them);
        if (args.Text("since") is { Length: > 0 } then) caved = Holds.New(model, caved, Art.Since.Of(studio, model, then, args.From), Holds.Of(studio.Game, Art.Since.Of(studio, model, then, args.From), them));
        (Holds.Hold Hold, bool Twin)[] pairs = [.. Holds.Paired(model, caved)];
        var spots = Spots(Placed(found), breaks.Skin.Height).ToArray();
        bool Near(Break f) => !f.Test || breaks.Clips > 0 && breaks.Reach(f) is var reach && reach.Gone > reach.Asked - Close;
        // One's own change is one's own, whoever else has the like. They are asked only where a place would be open.
        var others = args.Has("since") || !spots.Any(s => Near(s.Break)) ? [] : Others(studio, model, args);
        // All that is tried on copies side by side.
        var trials = Together.Of(1 + pairs.Length + spots.Length, i => (object)(i == 0 ? Formed(studio, model, them, args)
            : i <= pairs.Length ? Held(studio, model, pairs[i - 1].Hold, them, pairs[i - 1].Twin) : Line(studio, breaks, blame, spots[i - 1 - pairs.Length].Break, spots[i - 1 - pairs.Length].Also, [])));
        foreach (var ((hold, twin), (says, step, at)) in pairs.Zip(trials[1..].Take(pairs.Length).Cast<(string, string, System.Numerics.Vector3)>()))
        {
            rows.Add(new ReadyRow { Id = "rig.thin." + MeshWhole.LastOf(model.Skeleton.JointNames[hold.Joint]), Past = 40f * hold.Gone, Size = (1f - hold.Keeps) * 100f, Unit = " % gone", At = at, Says = says + (twin ? "; the other side too" : ""), Try = step, Picture = $"look {model.Name} clip={TestPoses.Called} frame={hold.Frame}" });
        }
        rows.AddRange((List<ReadyRow>)trials[0]);
        foreach (var ((f, also), said) in spots.Zip(trials[(1 + pairs.Length)..].Cast<string>()))
        {
            var (near, too) = (Near(f), TheyToo(others, breaks, f));
            var line = said.Split('\n', 2);
            var to = line[1].IndexOf(ToTry, StringComparison.Ordinal);
            var large = f.Share > 0f ? f.Pixels : MathF.Sqrt(f.Area / Squared(breaks) / Least) * LeastPixels;
            rows.Add(new ReadyRow
            {
                Id = "rig." + MeshWhole.LastOf(f.Place), State = near && !too ? ReadyState.Open : ReadyState.Look, Past = large / LeastPixels, Size = large, Unit = " px", At = f.Rest, Says = $"{line[0]}; {(to >= 0 ? line[1][..to] : line[1]).Trim()}{(too ? $"; the same on {string.Join(", ", others.Select(o => o.Name))}, so the clip's if it is a fault" : "")}", Try = to >= 0 ? line[1][(to + ToTry.Length)..] : "",
                Picture = f.Test ? FormattableString.Invariant($"look {model.Name} clip={TestPoses.Called} frame={f.In.Frame:0}") : FormattableString.Invariant($"rig {model.Name} clip={f.In.Clip}"),
                Held = f.Test ? [] : [.. Ready.ClipFiles(studio, model, f.In.Clip)],
            });
        }
        if (rows.TrueForAll(r => r.State == ReadyState.Passed)) rows.Insert(0, new ReadyRow { Id = "rig", State = ReadyState.Passed, Says = $"{breaks.Clips} clips{(breaks.Tested ? " and the test poses" : "")}" });
        return rows;
    }

    private static string Headline(List<ReadyRow> formed)
    {
        bool Any(string id) => formed.Exists(f => f.Id.StartsWith($"rig.{id}.", StringComparison.Ordinal));
        return (Any("hose") ? "bends like a hose; " : "") + (Any("drag") ? "a raised arm draws the trunk along; " : "") + (Any("shoulder") ? "a shoulder to look at; " : "");
    }

    // All places at their worst, one number to hold a change against; the same as one sees it; and how many there are.
    public static (float Past, float Seen, int Places) Total(Studio studio, Model model, Args args)
    {
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return (0f, 0f, 0);
        var breaks = Of(studio, model, [], args.Only(Cameras.Param.Name));
        var placed = Placed(breaks.Found.Where(f => Shows(breaks, f)));
        return (placed.Sum(p => p.Break.Area) * 1e4f, Looks(studio, breaks, Holds.Beside(studio, model, []), true), placed.Count);
    }

    // The same as one sees it, cm2: what changes the outline counts whole, a limb that is pinched or caves in, a trunk that is drawn along; what only
    // draws the shades of the skin out counts a part; what is covered counts nothing. form: its joints in the test poses as well.
    private const float Shade = 0.25f;
    private static float Looks(Studio studio, Breaks breaks, Model[] them, bool form)
    {
        var (game, model, skin) = (studio.Game, breaks.Model, breaks.Skin);
        var sum = Placed(breaks.Found.Where(f => Shows(breaks, f) && !f.Covered)).Sum(p => p.Also.Prepend(p.Break).Max(f => f.What == Breaks.Pinched ? f.Area * f.Open : f.Area * Shade));
        // Of a limb as thick as it is long there.
        if (form) sum += Holds.Of(game, model, them).Sum(h => h.Gone * 4f * skin.Radius[h.Joint] * skin.Radius[h.Joint]) + Drag.Of(game, model).Sum(d => d.Area);
        return sum * 1e4f;
    }

    // Whether its limbs keep their form: a corner at the hinge, a trunk that stays where the arm alone is raised, a shoulder that goes with the collar bone.
    private static List<ReadyRow> Formed(Studio studio, Model model, Model[] them, Args args)
    {
        var game = studio.Game;
        var (corners, drags, shoulders) = (Corner.Of(game, model, them), Drag.Of(game, model), Shoulder.Of(game, model));
        if (args.Text("since") is { Length: > 0 } since && Art.Since.Of(studio, model, since, args.From) is var old)
            (corners, drags, shoulders) = (Corner.New(model, corners, old, Corner.Of(game, old, them)), Drag.New(model, drags, old, Drag.Of(game, old)), Shoulder.New(model, shoulders, old, Shoulder.Of(game, old)));
        var rows = Formed(game, model, corners, drags, shoulders);
        Parallel.ForEach(rows, Skin.Quarter, row =>
        {
            var its = Tried.Joint(studio, model, row.Try, m => Formed(game, m, Corner.Of(game, m, them), Drag.Of(game, m), Shoulder.Of(game, m)).Exists(r => r.Id == row.Id), row.At!.Value, row.Says.EndsWith(Twin, StringComparison.Ordinal));
            (row.Try, row.Says) = (its.Step, With(row.Says, its.Says));
        });
        return rows;
    }

    // A joint that caves in, with the step that was tried and holds.
    private static (string Says, string Step, Vector3 At) Held(Studio studio, Model model, Holds.Hold hold, Model[] them, bool twin)
    {
        var (says, step, at) = Holds.Describe(studio.Game, model, hold, them, twin);
        var its = Tried.Joint(studio, model, step, m => Holds.Of(studio.Game, m, them).Exists(h => h.Joint == hold.Joint), at, twin, hold.Frame);
        return (With(says, its.Says), its.Step, at);
    }

    private const string Twin = "; the other side too";
    private static string Tell(string step) => step.Length > 0 ? ToTry + step : "";
    private static string With(string says, string more) => more.Length > 0 ? $"{says}. {more}" : says;

    private static List<ReadyRow> Formed(Game game, Model model, List<Corner> corners, List<Drag> drags, List<Shoulder> shoulders)
    {
        ReadyRow Row(string id, int joint, bool twin, float past, float size, string unit, Vector3 at, string says, string step, string picture) =>
            new() { Id = $"rig.{id}.{MeshWhole.LastOf(model.Skeleton.JointNames[joint])}", Past = past, Size = size, Unit = unit, At = at, Says = says + (twin ? Twin : ""), Try = step, Picture = picture };
        var rows = new List<ReadyRow>();
        foreach (var (c, twin) in Holds.Paired(model, corners, c => c.Joint))
            if (Corner.Describe(game, model, c, twin) is var its) rows.Add(Row("hose", c.Joint, twin, 40f * (1f - c.Turns / c.Bent), c.Bent - c.Turns, " degrees missing", its.At, its.Says, its.Step, its.Picture));
        foreach (var (d, twin) in Holds.Paired(model, drags, d => d.Joint))
            if (Drag.Describe(model, d, twin) is var its) rows.Add(Row("drag", d.Joint, twin, 150f * d.Moves / d.Height, d.Moves * 100f, " cm", its.At, its.Says, its.Step, its.Picture));
        foreach (var (s, twin) in Holds.Paired(model, shoulders, s => s.Joint))
            if (Shoulder.Describe(model, s, twin) is var its)
            {
                var row = Row("shoulder", s.Joint, twin, 2f, 0f, "", s.At, its.Says, its.Step, its.Picture);
                (row.State, row.Held) = (ReadyState.Look, [model.File]);
                rows.Add(row);
            }
        return rows;
    }

    private const string ToTry = ". To try: ";
    private const float Close = 30f;                    // degrees: a clip that comes so near a test pose will show the same, or the next one will

    // A limb that is pinched is seen by its outline. What is drawn out, squashed or wrung is seen by its streaks (Streaks); where there
    // are none it is a fault only if the weights are wrong by themselves, which another clip or a colour would show.
    private static bool Shows(Breaks breaks, Break f)
    {
        var large = f.Share > 0f ? f.Pixels : MathF.Sqrt(f.Area / Squared(breaks) / Least) * LeastPixels;
        return f.What == Breaks.Pinched ? large >= LeastPixels : large >= LeastStreaked && f.Seen || large >= LeastPixels && breaks.Blame.Plain(f.Faces);
    }

    // One place, whatever is wrong there.
    private static List<(Break Break, List<Break> Also)> Placed(IEnumerable<Break> found)
    {
        // What a clip shows leads, whatever a test pose shows there.
        var places = new List<(Break Break, List<Break> Also)>();
        foreach (var f in found.OrderBy(f => f.Test))
        {
            var same = places.Find(t => f.Faces.Count(t.Break.Faces.Contains) * 2 >= f.Faces.Length);
            if (same.Break != null) same.Also.Add(f); else places.Add((f, []));
        }
        return [.. places.OrderByDescending(p => p.Break.Share).ThenByDescending(p => p.Break.Area)];
    }

    // For `ready`, whose rows are kept by their name: a shoulder that breaks on its front in one clip and on its top in another is one row, however
    // the next edit moves the worst of it from the one to the other.
    private static List<(Break Break, List<Break> Also)> Spots(List<(Break Break, List<Break> Also)> places, float height)
    {
        var spots = new List<(Break Break, List<Break> Also)>();
        foreach (var (f, also) in places.OrderBy(p => p.Break.Test))
        {
            var same = spots.Find(s => Vector3.Distance(s.Break.Rest, f.Rest) < Spot * height && s.Break.Rest.X * f.Rest.X >= 0f);
            if (same.Break != null) same.Also.AddRange([f, .. also]); else spots.Add((f, also));
        }
        return spots;
    }

    private const float Spot = 0.09f;                   // of the height: 16 cm on a person, a shoulder or a knee all round
    private static string Letter(int i) => $"{(char)('a' + i % 26)}{(i < 26 ? "" : i / 26)}";
    private static string Short(Break f) => FormattableString.Invariant($"{f.Place} {Much(f.What, f.Much)} in {f.In.Clip} frame {f.In.Frame:0.#}");

    // Where the skin breaks in this clip, the largest first, pinches aside: whether it is the clip's or the rig's nobody knows by it alone.
    public static string[] In(Studio studio, Model model, Take take, Args args)
    {
        if (model.Skeleton.Vertices.Length == 0) return [];
        var breaks = new Breaks(model, [take.Reference.Name], Cameras.For(model, Cameras.Of(studio.Game, args)), null, _ => take);
        return [.. Placed(breaks.Found.Where(f => f.What != Breaks.Pinched && Shows(breaks, f))).Select(p => Short(p.Break))];
    }

    private static bool WasThere(Breaks old, Breaks breaks, Break f) =>
        old.Found.Exists(o => o.What == f.What && Vector3.Distance(o.Rest, f.Rest) < 0.08f * breaks.Skin.Height && AsBad(o, f, 1.1f) && f.Area <= o.Area * 1.3f);

    // What an edit of these faces put past the limits there, over all clips, in lines.
    public static string Newly(Studio studio, Model before, Model after, bool[] faces, Args args)
    {
        const float Round = 0.05f;
        var breaks = Of(studio, after, [], args);
        if (breaks.Looked == 0) return "";
        var box = Box.Empty;
        foreach (var t in Surface.Triangles(before.Pose())) if (t.Face < faces.Length && faces[t.Face]) box = box.With(t.A.Position).With(t.B.Position).With(t.C.Position);
        bool There(Vector3 p) => Vector3.Distance(p, Vector3.Clamp(p, box.Min, box.Max)) < Round;
        var found = breaks.Found.Where(f => Shows(breaks, f) && There(f.Rest)).ToList();
        if (found.Count > 0)
        {
            var old = new Breaks(before, [.. found.Where(f => !f.Test).Select(f => f.In.Clip).Distinct()], Cameras.For(before, Cameras.Of(studio.Game, args)), found.Select(f => f.In), c => before.Take(after.Read(after.Listed(c)!)), TestPoses.Of(studio.Game, before));
            found.RemoveAll(f => WasThere(old, breaks, f));
        }
        var text = new StringBuilder();
        Missed(text, breaks);
        var fresh = Placed(found);
        foreach (var f in fresh.Take(3)) text.Append($"rig, newly past the limits there: {Short(f.Break)}\n");
        if (fresh.Count > 3) text.Append($"and {fresh.Count - 3} more: rig {after.Name} since=file\n");
        return fresh.Count > 0 ? text.ToString() : text.Append($"rig: nothing newly past the limits there in {breaks.Clips} clips\n").ToString();
    }

    // What is past the limits near a change in these clips and wasn't in them before, a line each.
    public static (string Says, bool Covered)[] Newly(Studio studio, Model before, Model after, string[] clips, Near was, Near now, Args args)
    {
        var cameras = Cameras.Of(studio.Game, args);
        var breaks = new Breaks(after, clips, Cameras.For(after, cameras), near: now);
        var found = breaks.Found.Where(f => Shows(breaks, f)).ToList();
        if (found.Count == 0) return [];
        var old = new Breaks(before, clips, Cameras.For(before, cameras), found.Select(f => f.In), c => before.Take(after.Read(after.Listed(c)!)), near: was);
        found.RemoveAll(f => WasThere(old, breaks, f));
        return [.. Placed(found).Select(f => (Line(studio, breaks, breaks.Blame, f.Break, f.Also, []), f.Break.Covered))];
    }

    // The joints that lose their form by an edit's weights, and those that have it again, in lines: what the skin alone shows gets the better by it.
    public static string Caved(Studio studio, Model before, Model after)
    {
        var (game, them) = (studio.Game, Holds.Beside(studio, after, []));
        var (corners, round) = (Corner.Of(game, after, them), Corner.Of(game, before, them));
        var (drags, drew) = (Drag.Of(game, after), Drag.Of(game, before));
        var (shoulders, stood) = (Shoulder.Of(game, after), Shoulder.Of(game, before));
        string Gone(IEnumerable<int> was, IEnumerable<int> now, string says) => was.Select(j => before.Skeleton.JointNames[j]).Except(now.Select(j => after.Skeleton.JointNames[j])).Select(MeshWhole.LastOf).ToArray() is { Length: > 0 } its ? $"{string.Join(", ", its)} {says}\n" : "";
        return Caved(studio, before, after, them)
            + string.Concat(Formed(game, after, Corner.New(after, corners, before, round), Drag.New(after, drags, before, drew), Shoulder.New(after, shoulders, before, stood)).Select(f => $"! {f.Says}\n"))
            + Gone(round.Select(c => c.Joint), corners.Select(c => c.Joint), "no longer like a hose")
            + Gone(drew.Select(d => d.Joint), drags.Select(d => d.Joint), "no longer: the trunk stays when it is raised")
            + Gone(stood.Select(s => s.Joint), shoulders.Select(s => s.Joint), "no longer: the shoulder goes with the collar bone");
    }

    private static string Caved(Studio studio, Model before, Model after, Model[] them)
    {
        var (now, was) = (Holds.Of(studio.Game, after, them), Holds.Of(studio.Game, before, them));
        var caved = Holds.Paired(after, Holds.New(after, now, before, was)).ToArray();
        string[] mended = [.. was.Select(h => before.Skeleton.JointNames[h.Joint]).Except(now.Select(h => after.Skeleton.JointNames[h.Joint])).Select(MeshWhole.LastOf)];
        // What holds because it is hung hard on one bone and the other opens like a lid: no mending.
        var opened = was.Where(h => mended.Contains(MeshWhole.LastOf(before.Skeleton.JointNames[h.Joint]))).Select(h => Tried.Opened(studio, before, after, Array.IndexOf(after.Skeleton.JointNames, before.Skeleton.JointNames[h.Joint]))).Where(s => s.Length > 0).ToArray();
        if (opened.Length > 0) return string.Concat(opened.Select(s => $"! {s}\n"));
        if (mended.Length > 0 && caved.Length == 0) return $"{string.Join(", ", mended)} no longer cave{(mended.Length == 1 ? "s" : "")} in. A little more skin past a limit is what a joint that holds costs: look at it bent\n";
        if (caved.Length == 0) return Holds.Fell(studio.Game, before, after) is { Length: > 0 } fell ? $"! {fell}\n" : "";
        return string.Concat(caved.Take(3).Select(c => $"! {Holds.Describe(studio.Game, after, c.Hold, [], c.Twin).Says}{(c.Twin ? "; the other side too" : "")}\n")) + (caved.Length > 3 ? $"and {caved.Length - 3} more joints: rig {after.Name}\n" : "");
    }

    private static Breaks Of(Studio studio, Model model, string[] clips, Args args, List<(string Clip, float Frame)>? poses = null)
    {
        var known = Known.GetOrCreateValue(model);
        var test = clips.Length == 0 ? TestPoses.Of(studio.Game, model) : null;
        var sights = Cameras.For(model, Cameras.Of(studio.Game, args));
        var key = string.Join("|", poses ?? []) + "||" + KeptOf.Sights(sights) + "||" + (clips.Length > 0 ? "" : string.Join("|", model.Played)) + "||" + string.Join("|", clips.Select(c => model.Listed(c) != null ? c : Clips.Find(studio, model, c, args.From, out _, args).Reference.Path is var path ? $"{path} {MeshConvert.FileMark.Of(path)}" : "")) + "||" + (test == null ? "" : test.Reference.Path + MeshConvert.FileMark.Of(test.Reference.Path)) + "||" + string.Join("|", studio.Game.Art.GetKeys("camera").Select(k => studio.Game.Art.GetString("camera", k, "")));
        lock (known)
        {
            if (known.TryGetValue(key, out var its)) return its;
            its = new Breaks(model, clips, sights, poses?.Select(p => new Played(p.Clip, p.Frame)), c => Clips.Find(studio, model, c, args.From, out _, args), test, poses != null);
            if (its.Failed.Count == 0) known[key] = its;            // a clip that can't be read is tried again
            return its;
        }
    }

    private static void Missed(StringBuilder text, Breaks breaks, string when = "")
    {
        if (breaks.Failed.Count > 0) text.Append($"NOT LOOKED AT{when}: {breaks.Failed.Count} clip{(breaks.Failed.Count > 1 ? "s" : "")}: {string.Join("; ", breaks.Failed.Take(3))}{(breaks.Failed.Count > 3 ? " ..." : "")}\n");
    }

    // ---- against another ----

    private static float Squared(Breaks breaks) => breaks.Skin.Height * breaks.Skin.Height;
    private static bool AsBad(Break old, Break now, float slack) => now.What == Breaks.Pinched ? now.Much * slack >= old.Much : now.Much <= old.Much * slack;

    // The same joint, left or right.
    private static bool Same(Break o, Breaks other, Break f, Breaks breaks) => o.What == f.What && Sideless(other, o) == Sideless(breaks, f);
    private static string Sideless(Breaks breaks, Break f) => breaks.Skin.Canonical[f.Joint] is var name && name.StartsWith("left", StringComparison.Ordinal) ? name[4..] : name.StartsWith("right", StringComparison.Ordinal) ? name[5..] : name;

    // ---- in words ----

    public static string Much(string what, float much) => what switch
    {
        Breaks.Pinched => FormattableString.Invariant($"pinched to {much * 100f:0} % of its width"),
        Breaks.Twisted => FormattableString.Invariant($"wrung, {much:0} degrees within its own thickness"),
        Breaks.Stretched => FormattableString.Invariant($"stretched {much:0.#} times"),
        Breaks.Squashed => FormattableString.Invariant($"squashed {much:0.#} times"),
        _ => FormattableString.Invariant($"out of proportion to what is round it, {much:0.#} times the limit"),
    };

    private static string Line(Studio studio, Breaks breaks, Blame blame, Break f, List<Break> also, List<(string Name, Breaks Breaks)> beside)
    {
        var text = new StringBuilder(FormattableString.Invariant($"{f.Place} {Much(f.What, f.Much)}, {f.Area * 1e4f:0.#} cm2"));
        if (f.Share > 0f) text.Append(FormattableString.Invariant($", {f.Pixels:0} px"));
        text.Append(FormattableString.Invariant($", in {f.In.Clip} frame {f.In.Frame:0.#}")).Append(f.Test ? $" (`{TestPoses.Name(studio.Game, breaks.Model, f.In.Frame)}`, which no clip of its shows so{Gone(breaks, f)})" : f.Clips.Count > 1 ? $" and {f.Clips.Count - 1} more clip{(f.Clips.Count > 2 ? "s" : "")}" : "");
        if (f.Why.Length > 0) text.Append($"; {f.Why}");
        if (f.Covered) text.Append(FormattableString.Invariant($"; covered in that pose, {f.Open * 100f:0} % of it shows"));
        if (f.Lines >= Streaks.Most) text.Append(FormattableString.Invariant($"; {f.Lines:0} lines across it that rest has not"));
        if (f.Folds >= Streaks.MostFolds) text.Append("; it folds over where another colour begins");
        foreach (var other in also.DistinctBy(a => a.What).Where(a => a.What != f.What)) text.Append($"; also {Much(other.What, other.Much)}");
        if (beside.Count > 0)
            text.Append("; there ").Append(string.Join(", ", beside.Select(b => $"{b.Name} " + (b.Breaks.Found.Where(o => Same(o, b.Breaks, f, breaks)).MaxBy(o => o.Area) is { } o ? FormattableString.Invariant($"{Number(o)} on {o.Area * 1e4f:0.#} cm2") : "nothing"))));
        var (at, reach) = SourceOf(breaks.Model, f);
        text.Append(FormattableString.Invariant($"; near:{at.X:0.###},{at.Y:0.###},{at.Z:0.###},{reach:0.##}"));
        var (why, step) = blame.Of(f.Faces);
        // A speck, told where all=true asks for them, is worth no trial.
        var its = Shows(breaks, f) ? Tried.Break(studio, breaks.Model, step, breaks.TakeOf(f.In), f.In.Frame, at, reach) : new(step, "");
        return text.Append($"\n   {With(why, its.Says)}{Tell(its.Step)}").ToString();
    }

    private static string Gone(Breaks breaks, Break f) =>
        breaks.Clips > 0 && breaks.Reach(f) is { Asked: > 5f } its ? FormattableString.Invariant($"; they turn {its.Joint} {MathF.Min(its.Gone, its.Asked):0} of its {its.Asked:0} degrees") : "";

    private static string Number(Break f) => f.What == Breaks.Pinched ? FormattableString.Invariant($"{f.Much * 100f:0} %") : f.What == Breaks.Twisted ? FormattableString.Invariant($"{f.Much:0} degrees") : FormattableString.Invariant($"{f.Much:0.#}");

    // Its place in the file.
    private static (Vector3 At, float Reach) SourceOf(Model model, Break f)
    {
        var (mesh, its) = (model.Whole.Mesh, f.Faces.ToHashSet());
        Vector3[] middles = [.. mesh.Faces.Where((_, i) => its.Contains(i)).Select(face => Choice.Middle(mesh, face))];
        var at = middles.Aggregate(Vector3.Zero, (a, b) => a + b) / middles.Length;
        return (at, MathF.Max(middles.Max(m => Vector3.Distance(m, at)) + 0.005f, 0.03f));
    }

    // ---- the sheet ----

    private static List<List<Cell>> Rows(Breaks breaks, (Break Break, string Name)[] told, Args args)
    {
        // An arm at its highest, a leg up and one back, from ahead and behind: what no number tells.
        Played[] far = [.. new[] { "left arm up", "right leg up", "left leg back", "right arm ahead" }.Select(n => breaks.Furthest.Find(f => f.Name == n)).Where(f => f.Name != null).Select(f => f.At).Distinct().Take(3)];
        var (across, lines) = (Math.Max(far.Length * 2, told.Length > 1 ? 6 : 3), (far.Length > 0 ? 1 : 0) + (told.Length + 1) / 2);
        if (lines == 0) { far = [breaks.First]; (across, lines) = (3, 1); }
        var height = Sheet.CellHeight([.. Enumerable.Range(0, lines).Select(_ => (IReadOnlyList<float>)[.. Enumerable.Repeat(1f, across)])], Stage.HeightOf(args, 420));
        var rows = new List<List<Cell>>();
        if (far.Length > 0) rows.Add([.. far.SelectMany(p =>
        {
            var surfaces = Posed(breaks, p);
            return new[] { -35f, 145f }.Select(yaw => new Cell(FormattableString.Invariant($"{p.Clip} {p.Frame:0}"), new Shot { Surfaces = surfaces, From = Whole(surfaces, new View("", yaw + breaks.Model.Yaw, 10f)), Width = height, Height = height }));
        })]);
        rows.AddRange(told.Chunk(2).Select(pair => pair.SelectMany(p =>
        {
            var (f, surfaces) = (p.Break, Posed(breaks, p.Break.In));
            var values = breaks.Heat(f.In, f.What);
            return Cells(surfaces, [.. values.Select(Heat)], f.From, f.At, MathF.Max(MathF.Sqrt(f.Area) * 2f, 0.07f * breaks.Skin.Height), height, FormattableString.Invariant($"{p.Name} {f.In.Clip} {f.In.Frame:0}"), $"{p.Name} close", $"{p.Name} as it is");
        }).ToList()));
        return rows;
    }

    // By its take: a file or a moment is no clip of the mesh.
    private static List<Surface> Posed(Breaks breaks, Played at) => breaks.Model.Pose(breaks.TakeOf(at), at.Frame / breaks.TakeOf(at).Fps);

    public static Viewpoint Whole(List<Surface> surfaces, View view)
    {
        var aspect = 1f;
        return Viewpoint.Fit(Stage.PointsOf(surfaces), view, 0f, ref aspect);
    }

    // Whole and close in colours, a colour a triangle of its own, and close as it is.
    public static List<Cell> Cells(List<Surface> surfaces, Vector4[] colours, Vector3 from, Vector3 at, float reach, int height, string whole, string close, string own)
    {
        const float Degrees = 180f / MathF.PI;
        var hot = Coloured(surfaces, i => colours[i / 3]);
        var far = Whole(surfaces, new View("", MathF.Atan2(from.X, from.Z) * Degrees, Math.Clamp(MathF.Asin(Math.Clamp(from.Y, -1f, 1f)) * Degrees, -89.5f, 89.5f)));
        var zoom = MathF.Max(far.Distance * MathF.Tan(Viewpoint.FieldOfView * 0.5f) / reach, 1.6f);
        Cell Of(string name, Viewpoint camera, List<Surface> what, float closer) => new(name, new Shot { Surfaces = what, From = camera, Width = height, Height = height, Zoom = closer });
        return [Of(whole, far, hot, 1f), Of(close, far with { Target = at }, hot, zoom), Of(own, far with { Target = at }, surfaces, zoom)];
    }

    // Its own surface in colours, one for each corner of its triangles; what it holds white.
    public static List<Surface> Coloured(List<Surface> surfaces, Func<int, Vector4> colour)
    {
        var s = surfaces[0];
        var vertices = new MeshVertex3D[s.Indices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            ref readonly var v = ref s.Vertices[s.Indices[i]];
            vertices[i] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, default, colour(i));
        }
        return [s with { Vertices = vertices, Indices = [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)], Texture = "" }, .. surfaces.Skip(1).Select(p => p with { Texture = "" })];
    }

    private static readonly (float At, Vector3 Ink)[] Hot = [(0.5f, new(0.45f, 0.47f, 0.5f)), (0.99f, new(0.75f, 0.7f, 0.35f)), (1f, new(1f, 0.8f, 0f)), (2f, new(0.95f, 0.1f, 0.05f)), (4f, new(1f, 0f, 0.8f))];

    public static Vector4 Heat(float value) => Between(Hot, value);

    public static Vector4 Between((float At, Vector3 Ink)[] steps, float value)
    {
        for (var i = 0; i < steps.Length; i++)
            if (value <= steps[i].At) return new Vector4(i == 0 ? steps[0].Ink : Vector3.Lerp(steps[i - 1].Ink, steps[i].Ink, (value - steps[i - 1].At) / (steps[i].At - steps[i - 1].At)), 1f);
        return new Vector4(steps[^1].Ink, 1f);
    }
}
