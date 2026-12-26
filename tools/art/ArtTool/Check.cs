//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  check: every fault of a mesh in one call (Faults), each with its place in the words `look` takes; of a clip
//  in ClipVerdict.cs, of an effect in EffectCheck.cs.
//  Three verdicts: broken (a fact, in any style), unlike the approved ones (Approved, with both
//  numbers), not known. The program's exit code: 0 nothing broken, 1 something is, 2 something was not looked at.
//  "nothing broken" and "no other fault" stand for the whole of it: a call that leaves something out says what and how many, and the call
//  that tells it.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Check
{
    public static readonly Call Call = new("check",
        "What is broken in a mesh or an effect, all at once: holes and backwards faces one can see from any side, at rest and in poses of its clips, colours that flicker in one plane, as far as the game's cameras see them (art.cfg [camera]) and the largest on the screen first, faces that are double, empty or wound against their neighbours, planes that are not one even tone (`island_normals`), at rest and in its clips, the importer's warnings. Each with its place, ready for `look close=`. And what is unlike the approved ones of its kind, with both numbers. With `picture` each place is seen whole and close. An effect: whether its shapes, colours, size and time are what the game's guide and the approved version ask for, too weak as well as too strong. A clip, `zebra:run`: feet that slide, sink or walk on air, a loop that does not close, a joint that pops or is folded further than a body can, a limb wrung to a thread or inside another, each with its frames; and how he holds himself, moves and goes, unlike the approved clips of its kind. Several: a few words each. Nothing broken does not mean it looks good: look at it.",
        [
            new("mesh", ParamKind.List, "one or more meshes or effects, by name or file, or moments of the game (moment:goal), `*` for any part of a name (tank_*, *.vfx3d, moment:hit_*); name@revision as git has it. Or clips: `zebra:run`, `zebra:run_*`, `zebra:drafts/run.anim`, takes of the game `zebra:moment:hit_*`, `zebra:moment:hit_*@films/a`; as many as you like in one call", Main: true, Needed: true),
            Lately.Param, State.Without, State.With, Worn.Param, Studio.Parent, Studio.As, Held.Param,
            Cameras.Param,
            new("beside", ParamKind.List, "the approved ones to hold it against, by name or kind (default: its kind's in art.cfg [approved])"),
            new("since", ParamKind.Text, "only what a git revision (HEAD) didn't have yet, or `file` (as saved): the faults of your own change, in the same poses. Another mesh, since=zebra or a file anywhere, since=D:/x/before.mesh: only what that one hasn't, for one that began as it. `whole`: only what this state (without=, with=) has and the whole mesh hasn't"),
            new("clip", ParamKind.List, "look at it in these clips, five moments each"),
            SwingThrough.Pushed, SwingThrough.Drawn,
            new("through", ParamKind.Flag, "clips: look for limbs inside others also in more than sixteen at once, or not at all (false); about a second a clip"),
            new("poses", ParamKind.Text, "how many moments of its clips to look at, those that show most (default 8, of several meshes 0), or which: `landing:0; run:4,9`"),
            new("why", ParamKind.Flag, "also why the largest holes and folds are there, each with a step that was tried on a copy; takes some seconds more (`ready` always says it)"),
            new("picture", ParamKind.Flag, "a sheet of the first six: whole, close with the faces in magenta, close as it is"),
            new("full", ParamKind.Flag, "lists of faces whole, however long, to be pasted into a step"),
            new("all", ParamKind.Flag, "every one, also what is no fault by itself (single layers, seen from below only)"),
            new("size", ParamKind.Number, "a cell's height in pixels"),
            new("light", ParamKind.Text, "a level whose light the picture is in, as in `look`"),
            .. Setting.Params, Cinema.Build,
            new("out", ParamKind.Text, "the .png to write"),
        ], (studio, args) => Studio.Judged(Run(studio, args), args));

    private const int Told = 6, ToldOfMany = 3;
    internal const int Pictured = 6;

    public static Answer Run(Studio studio, Args args)
    {
        if (args.Flag(Lately.Param.Name)) return Lately.Run(studio, args);
        if (args.List("mesh") is var named && named.Any(n => ClipFaults.Parse(n) != null))
        {
            // What stands before the first clip, or is a mesh and no clip of the one before it, is a mesh's own check.
            var first = Array.FindIndex(named, n => ClipFaults.Parse(n) != null);
            var others = named.Where((n, i) => ClipFaults.Parse(n) == null && (i < first || Filmed.Means(n) || n.Contains('*') || studio.Game.Source(n, MeshFile.Extension) != null)).ToArray();
            if (others.Length == 0) return ClipFaults.Run(studio, named, args);
            foreach (var one in new[] { "out", "picture" }) if (args.Has(one)) throw new ArtException($"`{one}` is for meshes alone or clips alone");
            var (meshes, clips) = (Beside(() => Run(studio, args.With("mesh", string.Join(',', others))), others), Beside(() => ClipFaults.Run(studio, [.. named.Except(others)], args), [.. named.Except(others)]));
            return new Answer { Text = $"{meshes.Text}\n{clips.Text}", Failed = meshes.Failed && clips.Failed, Code = Math.Max(meshes.Code, clips.Code) };
        }
        var asked = args.List("mesh").SelectMany(n => n.Contains('*') && !Filmed.Means(n) ? studio.Game.Named(n, args.From) : [n]).Distinct().ToArray();
        var effects = asked.Where(n => studio.Game.IsEffect(n, args.From)).ToArray();
        if (effects.Length == asked.Length && asked.Length > 0) return EffectCheck.Run(studio, effects, args);
        if (effects.Length > 0) throw new ArtException($"effects and meshes are checked in calls of their own; effects: {Look.Few(effects)}");
        if (Strangers.Told(studio, args, asked) is { } apart) return apart;
        var names = asked;
        var several = names.Length > 1;
        if (several && args.Has(Studio.As.Name)) throw new ArtException("`as` is for one mesh at a time");
        var (text, good, unformed) = (new StringBuilder(), new List<(string Name, string But)>(), new List<string>());
        var (missed, broken, over, blind) = (0, 0, 0, 0);
        var left = new StringBuilder();
        var pictured = new List<(Model Model, Finding Finding, string Label)>();
        var all = args.Flag("all");
        var cameras = Cameras.Of(studio.Game, args);
        for (var n = 0; n < names.Length; n++)
        {
            if (several && n % Ahead == 0) Prepare(studio, names.AsSpan(n, Math.Min(Ahead, names.Length - n)).ToArray(), args, cameras);
            // One that can't be looked at takes no other along.
            var (at, seen, was) = (text.Length, pictured.Count, broken);
            // Of several the call that names the rest is one for that mesh alone.
            try
            {
                One(names[n]);
                if (several) text.Replace("(all=true)", $"(check {names[n]} all=true)", at, text.Length - at);
            }
            catch (Exception e) when (several)
            {
                text.Length = at;
                pictured.RemoveRange(seen, pictured.Count - seen);
                good.RemoveAll(g => g.Name == names[n]);
                text.Append($"{names[n]}: {Unforeseen.Tell($"check {names[n]}", e)}\n");
                (missed, broken) = (missed + 1, was);
            }
        }

        void One(string name)
        {
            var model = State.Of(studio, studio.Model(name, args.From, args), args);
            var sights = Cameras.For(model, cameras);
            var asked = args.Text("since");
            // Of a state the whole, of one that git doesn't have yet the mesh it began as.
            var other = asked is { Length: > 0 } than ? (than == "whole" ? "the whole mesh" : Since.IsMesh(studio, than) ? Path.GetFileNameWithoutExtension(than) : null) : null;
            var past = asked is not { Length: > 0 } ? null : asked == "whole" ? studio.Model(name, args.From, args) : State.Of(studio, Since.Of(studio, model, asked, args.From), args, other != null ? null : asked);
            if (past != null && asked != "whole" && Since.Hung(studio, model, past) is { Lent: not null } hung) (model, past) = (State.Of(studio, hung, args), State.Of(studio, Since.Of(studio, hung, asked!, args.From), args, other != null ? null : asked));
            // Its parts don't wait for each other. One left out here is only slower: each is asked for again where it is told. The longest first: who asks stays at it.
            if (!several)
                Together.Ahead($"check {model.Name}",
                    () => Under.In(studio.Game, model, sights, Since.Clips(model, args), still: args.Text("poses") == "0"),
                    () => Faults.Find(model, Posed(out _), sights),
                    () => LeakRows.Of(model, Cameras.For(model, cameras), args, several),
                    () => { if (Bends(model, args)) Twists.Found(studio, model, null); },
                    () => { if (Bends(model, args)) Teeth.Faults(studio, model); },
                    () => Ends.Found(studio, model, null),
                    () => { if (model.Rigged && args.Text("poses") != "0") SwingThrough.Found(studio, model, null, args); },
                    () => Approved.For(studio, model.JudgedFile, args.List("beside")));
            var poses = Posed(out over);
            if (over > 0) left.Append(Plays.Note(studio.Game, model));
            string[] unread = [];
            if (!args.Has("clip") && (!several || args.Has("poses"))) model.Readable(out unread);
            blind += unread.Length;
            var found = Faults.Find(model, poses, sights);
            found = Sorted([.. found, .. Under.In(studio.Game, model, sights, Since.Clips(model, args), still: poses.Count == 0)]);
            var before = 0;
            var uneven = LeakRows.Of(model, Cameras.For(model, cameras), args, several);
            IslandChange? changed = null;
            if (past is { } older)
            {
                (uneven, changed) = LeakRows.Since(older, model, uneven, Cameras.For(older, cameras), args, several, asked == "whole");
                var old = older.Whole.Drawn == 0 ? [] : Faults.Find(older, [.. poses.Where(p => older.CanPlay(p.Clip))], Cameras.For(older, cameras));
                if (older.Whole.Drawn > 0 && found.Exists(f => f.What == Under.What)) old.AddRange(Under.In(studio.Game, older, Cameras.For(older, cameras), Since.Clips(model, args), model, still: poses.Count == 0));
                var were = found.Count;
                found = New(older, old, model, found, studio.Game, Cameras.For(older, cameras));
                before = were - found.Count;
            }
            var near = Approved.For(studio, model.JudgedFile, args.List("beside"));
            var wears = Worn.Param.Name;
            if (!model.Rigged && (args.Has(wears) || found.Exists(f => f.Fault && f.What == Faults.Hole)) && Worn.By(studio, model, args.Text(wears), args.From, near) is { } worn)
                Faults.Cover(found, model, worn, Cameras.For(worn.Body, cameras));
            var form = studio.Form(name, args.From);
            if (form != null) found.Add(new Finding { What = form, Fault = false });

            // A wide sleeve is one opening, however many clips show it from however many sides.
            var looks = all ? [] : Openings.One(model, found);
            // The gaps of a few pixels are to be looked at, as in `ready`; and count for the exit code, for one may be a face that is missing.
            var gaps = found.Count(Faults.IsGap);
            var faults = found.Count(f => f.Fault) - gaps;
            // What the game asks of it is not what somebody broke.
            var lacks = args.Has("since") ? [] : Needs.Lacks(studio, model);
            var held = args.Has("since");
            var round = Approved.Round(studio, model, near, args.From);
            var rough = new RoughRows(model, past);
            // Those that bend it in poses of their own: not at rest, nor in some clips that were asked for.
            var bent = Bends(model, args);
            var raised = !bent ? [] : past != null ? Teeth.Since(studio, past, model) : Teeth.Faults(studio, model);
            var twists = bent ? Twists.Found(studio, model, past) : [];
            var ends = Ends.Found(studio, model, past);
            var (wrong, hanging) = (ends.Count(e => !e.End.Look && e.End.What != End.Short), ends.Count(e => e.End.What == End.Short));
            // Of the clips a call names too: a take of the game is one.
            var hangs = several || !model.Rigged || args.Text("poses") == "0" ? [] : SwingThrough.Found(studio, model, past, args);
            string[] limbs = [.. new[] { hangs.Count > 0 ? $"what swings goes through {Steps.Of(hangs.Count, "limbs")}" : "", wrong > 0 ? $"{Steps.Of(wrong, "things")} wrong at the ends of its limbs" : "", hanging > 0 ? $"{Steps.Of(hanging, "straps")} end{(hanging > 1 ? "" : "s")} in the air" : "", twists.Count > 0 ? $"{Steps.Of(twists.Count, "joints")} fail{(twists.Count > 1 ? "" : "s")} the twist test" : "" }.Where(s => s.Length > 0)];
            string[] light = [.. new[] { uneven.Verdict(), changed?.Verdict() ?? "", rough.Verdict(), raised.Count > 0 ? $"{Steps.Of(raised.Count, "borders")} go{(raised.Count > 1 ? "" : "es")} in teeth with an arm raised" : "" }.Where(s => s.Length > 0)];
            // One's own change of the light is a fault of it; what is so of the whole mesh is told, and may be meant.
            if (faults + gaps > 0 || limbs.Length > 0 || lacks.Count > 0 || held && light.Length > 0) broken++;
            var shown = found.Where(f => f.Fault || all).ToList();
            var told = all ? shown.Count : several ? ToldOfMany : Told;
            var where = poses.Count > 0 ? $"at rest and in {poses.Count} poses of {poses.Select(p => p.Clip).Distinct().Count()}{(over > 0 ? $" of its {Steps.Of(model.Played.Count(), "clips")}, those that show most (every clip by itself: `ready {model.Name}`)" : " clips")}" : model.Clips.Any() ? "at rest only" : "";
            var idle = several || args.Has("since") ? 0 : Wires.Idle(model.Source);
            var unlike = args.Has("since") ? [] : Approved.Unlike(Measures.Of(model), [.. near.Select(n => Measures.Of(studio.Model(n, args.From)))]);
            // What this call leaves out: "nothing broken" and "no other fault" stand for all there is to know of it, or say what they are without.
            var whole = $"check {studio.Game.Again(model.File, model.Name)}";
            // over: they were looked over, and where no pose came of it none shows more than it does at rest.
            var omitted = poses.Count == 0 ? 0 : model.Played.Except(poses.Select(p => p.Clip), StringComparer.OrdinalIgnoreCase).Count();
            string[] not = [.. new[] { model.Rigged && poses.Count == 0 && over == 0 && model.Clips.Any() ? "its clips" : several && over > 0 && omitted > 0 ? $"{Steps.Of(omitted, "clips")} of its {model.Played.Count()}" : "", model.Rigged && !bent ? "the twist test and its borders with an arm raised" : "", several && model.Rigged && model.Skeleton.Swing != null ? "whether what swings goes through a limb" : "" }.Where(s => s.Length > 0)];
            string[] back = [.. found.Where(f => !f.Fault && !all && f.What != form).GroupBy(f => f.Note.Length > 0 ? $"{f.What}, {f.Note}" : f.What).Select(g => (g.Count() > 1 ? $"{g.Count()} x " : "") + g.Key), .. several && rough.Hints.Count > 0 ? new[] { Steps.Of(rough.Hints.Count, "hints") + " at its borders" } : []];
            var kept = back.Length == 0 ? "" : $"held back, no fault by itself: {string.Join("; ", back)} ({whole} all=true)";
            var there = 0;                              // so many were so before
            var stood = !held ? "" : Stood();
            if (form != null && several) unformed.Add(name);
            if (shown.Count == 0 && unlike.Count == 0 && lacks.Count == 0 && several && uneven.Told.Count == 0 && rough.Told.Count == 0 && raised.Count == 0 && ends.Count == 0 && twists.Count == 0 && unread.Length == 0 && changed is not { Joined.Count: > 0 } and not { Parted.Count: > 0 })
            {
                good.Add((name, string.Join("; ", new[] { not.Length > 0 ? $"NOT LOOKED AT: {string.Join(", ", not)} (`check` one alone{(poses.Count == 0 ? ", or poses=8" : "")})" : "", kept, stood, past != null ? Since.Lent(model, past).TrimEnd().Replace("\n", "; ") : "" }.Where(s => s.Length > 0))));
                return;
            }
            // The first line is the verdict on all below it: "nothing broken" stands before nothing that one sees.
            var small = gaps == 0 ? "" : $"{Steps.Of(gaps, "gaps")} of a few pixels to look at";
            var places = faults == 0 ? "" : faults == 1 ? "broken in 1 place" : $"broken in {faults} places";
            string[] first = [.. unread.Length > 0 ? new[] { $"{Steps.Of(unread.Length, "clips")} can't be read" } : [], .. held ? light : [], .. faults > 0 ? new[] { places } : [], .. gaps > 0 ? new[] { small } : [], .. limbs, .. held ? [] : light, .. round.Length > 0 ? new[] { round } : [], .. lacks.Count > 0 ? new[] { $"the game needs {Steps.Of(lacks.Count, "things")} it has not" } : [], .. unlike.Count > 0 ? new[] { $"unlike the approved ones in {Steps.Of(unlike.Count, "things")}" } : []];
            var besides = not.Length > 0 ? " in what was looked at" : "";
            var verdict = first.Length == 0 ? not.Length > 0 ? $"no fault{besides}" : "nothing broken" : string.Join("; ", first) + (faults == 0 ? $"; no other fault{besides}" : "");
            text.Append($"{name}: {(held && light.Length + limbs.Length > 0 ? "worse than before: " : "")}{verdict}{(there > 0 ? $" {(other != null ? $"that {other} doesn't have" : "that wasn't before")} ({there} {(other != null ? "it has too" : "there already")})" : "")}{(model.Found.Length > 0 ? $" (from the game's folders: {Look.Few(model.Found, 6)})" : "")}");
            if (kept.Length > 0) text.Append($"; {kept}");
            if (where.Length > 0 && !several) text.Append($", {where}");
            if (over > 0 && !several && model.Played.Except(poses.Select(p => p.Clip), StringComparer.OrdinalIgnoreCase).ToArray() is { Length: > 0 } others) text.Append($", not in {Look.Few(others, 4)}");
            if (cameras.Length > 0 && !several) text.Append($", as the game's camera sees it ({string.Join(", ", cameras.Select(c => c.Name.Length > 0 ? c.Name : "the one named"))}; px on a screen 1080 high)");
            text.Append('\n');
            if (not.Length > 0) text.Append($"NOT LOOKED AT: {string.Join(", ", not)} ({whole})\n");
            if (stood.Length > 0) text.Append($"{stood}\n");
            if (past != null) text.Append(Since.Lent(model, past));
            if (unread.Length > 0) text.Append($"NOT LOOKED AT: {string.Join("; ", unread.Take(4))}{(unread.Length > 4 ? $"; and {unread.Length - 4} more" : "")}\n");
            if (lacks.Count > 0) text.Append($"the game needs of it what it has not (art.cfg [needs]): {string.Join("; ", lacks)}\n");
            var (most, ours) = (all ? int.MaxValue : several ? ToldOfMany : Told, model.Source.Vertices.Count);
            if (held) text.Append(changed?.Describe(model.Name, ours, most, true)).Append(uneven.Describe(most, all));
            for (var i = 0; i < Math.Min(told, shown.Count); i++)
            {
                text.Append($"{i + 1}. {(Faults.IsGap(shown[i]) ? "to look at, " : "")}{Describe(model, shown[i])}\n");
                if (looks.TryGetValue(shown[i], out var again)) text.Append($"   and {again} smaller look{(again > 1 ? "s" : "")} into the same opening, from other sides or in other clips: one place (all=true names each). Is it meant to be open?\n");
                if (shown[i].What == Faults.BentFace) text.Append($"   to try: edit {model.Name} do=\"split {Listed(shown[i].Faces, 400)}\"; the test of the project's mesh files refuses it\n");
                // A step is told once it was tried: what comes through is seldom there, and tried at once.
                if (!several && i < Reasons && Causes.May(model, shown[i]))
                    if (!args.Flag("why") && shown[i].What != Under.What) text.Append($"   why, with a step that was tried: check {model.Name} why=true\n");
                    else if (Causes.Of(studio, model, shown[i], poses, sights) is { Says.Length: > 0 } why) text.Append($"   {why.Says}\n{(why.Step.Length > 0 ? $"   to try: {why.Step}\n" : "")}");
                    else text.Append("   why: not found\n");
                if (shown[i].Faces.Length > 0) pictured.Add((model, shown[i], several ? $"{model.Name} {i + 1}" : $"{i + 1}"));
            }
            if (shown.Count > told) text.Append($"and {shown.Count - told} more, smaller (all=true)\n");
            // As much a fault as a hole, and told with them.
            text.Append(Ends.Lines(studio, model, ends, most, Math.Min(told, shown.Count))).Append(Twists.Lines(studio, model, twists, most, args.Flag("why"), Math.Min(told, shown.Count) + Math.Min(most, wrong + hanging)));
            text.Append(SwingThrough.Lines(studio, model, hangs, all, args.Flag("why")));
            if (!several) text.Append(SwingThrough.Beyond(model, args));
            if (!several && SwingThrough.Untold(model) is { Length: > 0 } untold) text.Append(SwingThrough.NotKnown(untold).Replace("<mesh>", studio.Game.Again(model.File, model.Name))).Append('\n');
            if (model.Rigged && found.Exists(f => f.Fault && f.What == Faults.Hole && f.Clip.Length > 0) && new Blame(model.Name, model.Source) is var blame && blame.Facts().Torn is { Length: > 0 } torn)
                text.Append($"a hole only in motion: {blame.Vertices(torn)} lie on others and have not the same weights, so they part there. That first, before a `fill`: edit {model.Name} do=\"weld all weights=mean\"\n");
            if (!held) text.Append(uneven.Describe(most, all));
            else text.Append(changed?.Describe(model.Name, ours, most, false));
            text.Append(rough.Describe(most, !several));
            foreach (var r in raised.Take(most)) text.Append(Teeth.Describe(studio, model, r)).Append($"\n   picture: {Teeth.Picture(model, r)}\n");
            if (raised.Count > most) text.Append($"and {raised.Count - most} more borders in teeth with an arm raised (all=true)\n");
            if (unlike.Count > 0) text.Append($"unlike {Look.Few(near, 6)}: {string.Join("; ", unlike)}\n");
            else if (near.Length == 0 && !several && !args.Has("since")) text.Append("not known: whether it is like the approved ones, none are named for its kind (beside=, or art.cfg [approved])\n");
            if (idle > 0) text.Append($"{idle} of its triangles could be quads, which are easier to change by hand and look the same: edit {studio.Game.Again(model.File, model.Name)} do=\"quads all\"\n");
            if (!several) Lately.Keep(studio, model, args, first.Length == 0 ? "nothing broken" : string.Join("; ", first));
            if (form != null && !several && !all) text.Append($"no fault by itself: {form}\n");

            // What an edit mends would be gone from the list only because another clip shows most now: a draft is looked at in the poses of its file.
            List<(string Clip, float Frame)> Posed(out int looked)
            {
                var poses = PosesOf(studio, model, args, several, sights, out looked);
                return looked > 0 && !several && (past ?? Saved(studio, model, name, args)) is { Rigged: true } begun ? Faults.Poses(model, begun, Many(args, several), sights, Cameras.For(begun, cameras), out _) : poses;
            }

            // With since=: what was so before is not told by itself, so it is counted.
            string Stood()
            {
                string Many(int n, string things, string one = "", string many = "") { there += Math.Max(n, 0); return n > 0 ? $"{Steps.Of(n, things)}{(n > 1 ? many : one)}" : ""; }
                var all = Ends.Found(studio, model, null);
                string[] had = [.. new[]
                {
                    Many(uneven.Before, "planes", " not one even tone", " not one even tone"), Many(before, "places", " that is broken or to be looked at", " that are broken or to be looked at"),
                    Many(new RoughRows(model, null).Told.Count - rough.Told.Count, "places", " where a border isn't clean", " where a border isn't clean"),
                    Many(all.Count(e => !e.End.Look) - wrong - hanging, "things", " wrong at the ends of its limbs", " wrong at the ends of its limbs"),
                    Many(all.Count(e => e.End.Look) - (ends.Count - wrong - hanging), "things", " to be looked at there", " to be looked at there"),
                    bent ? Many(Twists.Found(studio, model, null).Count - twists.Count, "joints", " that fails the twist test", " that fail the twist test") : "",
                    Many(SwingThrough.Found(studio, model, null, args).Count - hangs.Count, "limbs", " that what swings goes through", " that what swings goes through"),
                    bent ? Many(Teeth.Faults(studio, model).Count - raised.Count, "borders", " in teeth with an arm raised", " in teeth with an arm raised") : "",
                }.Where(s => s.Length > 0)];
                string[] never = [.. new[] { Needs.Lacks(studio, model).Count > 0 ? "what the game needs of it and it has not" : "", near.Length > 0 ? "whether it is like the approved ones" : "" }.Where(s => s.Length > 0)];
                return (had.Length > 0 ? $"so before, and no worse: {string.Join("; ", had)} (`{whole}` names them)" : "") + (never.Length > 0 ? $"{(had.Length > 0 ? "; " : "")}not told with since=: {string.Join(", ", never)} ({whole})" : "");
            }
        }
        foreach (var alike in good.GroupBy(g => g.But).OrderBy(g => g.Key.Length > 0)) text.Append(Look.Few([.. alike.Select(g => g.Name)], 60) is var its && alike.Key.Length == 0 ? $"nothing broken: {its}\n" : $"{its}: {(args.Has("since") ? "nothing new" : "no fault")} in what was looked at; {alike.Key}\n");
        if (unformed.Count > 0) text.Append($"no fault by itself, not written as the editor would: {Look.Few([.. unformed], 60)}\n");
        Plays.Once(text, left);
        // How the whole of it stands: this is one part of what there is to ask.
        if (!several && missed == 0 && !names[0].Contains('@') && !args.Has("since") && studio.Game.Source(Path.GetFileNameWithoutExtension(names[0]), MeshFile.Extension) != null) text.Append(Ready.Stands(studio, studio.Model(names[0], args.From))).Append('\n');
        var answer = new Answer { Text = text.ToString().TrimEnd(), Failed = missed == names.Length, Code = missed > 0 || blind > 0 ? 2 : broken > 0 ? 1 : 0 };
        if (args.Flag("picture") && pictured.Count > 0) studio.Sheet(answer, Rows(pictured, args), (several ? "several" : pictured[0].Model.Name) + "_check", args);
        return answer;
    }

    // Meshes and clips in one call: neither takes the other along.
    private static Answer Beside(Func<Answer> run, string[] names)
    {
        try { return run(); }
        catch (Exception e) { return new Answer { Text = $"{Look.Few(names)}: {Unforeseen.Tell("check " + string.Join(' ', names), e)}", Failed = true, Code = 2 }; }
    }

    // Of many the next few at once: what takes long is found then, and what is wrong with one is told in its turn.
    private const int Ahead = 12;
    private static void Prepare(Studio studio, string[] names, Args args, MeshSight[] cameras) => Together.Of(names.Length, i =>
    {
        try
        {
            var model = State.Of(studio, studio.Model(names[i], args.From, args), args);
            var sights = Cameras.For(model, cameras);
            Faults.Find(model, PosesOf(studio, model, args, true, sights, out _), sights);
            if (Bends(model, args)) Twists.Found(studio, model, null);
        }
        catch (Exception) { }                       // told where it is asked
        return true;
    });

    private static List<(string Clip, float Frame)> PosesOf(Studio studio, Model model, Args args, bool several, IReadOnlyList<NoZ.Editor.Graphics3D.MeshBacks.Sight> sights, out int looked)
    {
        looked = 0;
        if (Since.Poses(model, args) is { } named) return named;
        if (args.List("clip") is { Length: > 0 } clips)
            return [.. clips.SelectMany(c => c.Contains('*') ? model.Played.Where(p => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(c, p)).ToArray() is { Length: > 0 } fit ? fit : throw new ArtException($"`{model.Name}` plays no clip `{c}`") : [Clips.Named(studio, model, c, args)]).SelectMany(c => InClip(model, c, sights)).Distinct()];
        return Faults.Poses(model, Many(args, several), sights, out looked);
    }

    // A clip goes on from frame to frame, so five spread over it tell of it. In a row of poses each stands for itself: all are looked over, and those looked
    // at that show what no other does.
    private const int OfRow = 24;
    private static IEnumerable<(string, float)> InClip(Model model, string clip, IReadOnlyList<NoZ.Editor.Graphics3D.MeshBacks.Sight> sights)
    {
        var take = model.Take(clip);
        return take.Stands ? Faults.Poses(model, OfRow, sights, out _, [clip]) : Enumerable.Range(0, 5).Select(i => (clip, MathF.Round(take.Last * i / 4f)));
    }

    // Whether it is bent in poses that are in none of its clips.
    private static bool Bends(Model model, Args args) => model.Rigged && args.Text("poses") != "0" && !args.Has("clip");

    private static int Many(Args args, bool several) => Math.Clamp((int)(args.Number("poses") ?? (several ? 0 : 8)), 0, 60);

    // The file a draft was made on, in its clips. null: nothing is unsaved, or there was no such mesh.
    private static Model? Saved(Studio studio, Model model, string name, Args args)
    {
        if (name.Contains('@') || !studio.Drafts.Of(model.File).IsUnsaved) return null;
        try { return State.Of(studio, Since.Of(studio, model, "file", args.From), args, "file"); }
        catch (ArtException) { return null; }
    }

    private const int Reasons = 4;                      // of the largest: those whose cause is looked for with why=true

    private static List<Finding> Sorted(List<Finding> found) => [.. found.OrderByDescending(f => f.Fault).ThenByDescending(f => f.Share)];

    // game, sights: what is new under a cloth is looked for in the older mesh in the same frame, too.
    public static List<Finding> New(Model before, IReadOnlyList<Finding> old, Model after, IReadOnlyList<Finding> now, Game? game = null, IReadOnlyList<NoZ.Editor.Graphics3D.MeshBacks.Sight>? sights = null)
    {
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(after.Pose())) box = box.With(p);
        var size = box.Size.Length();
        var found = Faults.SeenAnew(before, after, Faults.New(Pieces(before, old), Pieces(after, now), size), size);
        if (game != null) found.RemoveAll(f => f.Fault && f.What == Under.What && Under.Stood(game, before, after, f, sights ?? []));
        return found;

        static (Finding, string, Vector3[])[] Pieces(Model model, IReadOnlyList<Finding> found)
        {
            var (mesh, faces) = (model.Whole.Mesh, model.Whole.Mesh.Faces.ToArray());
            return [.. found.Select(f => (f, f.Faces.Length == 0 ? "" : model.Whole.PropOf(f.Faces[0])?.Name ?? "", f.Faces.Select(i => Choice.Middle(mesh, faces[i])).ToArray()))];
        }
    }

    public static string Describe(Model model, Finding f)
    {
        var text = new StringBuilder(f.What);
        if (f.Area > 0) text.Append(FormattableString.Invariant($", {f.Area * 1e4f:0.#} cm2"));
        if (f.Share > 0) text.Append(FormattableString.Invariant($", {f.Pixels:0} px"));
        if (f.Long > 0) text.Append(FormattableString.Invariant($", {f.Long * 100f:0.#} by {f.Wide * 100f:0.#} cm"));
        if (f.Note.Length > 0 && !f.Note.StartsWith("also", StringComparison.Ordinal)) text.Append($", {f.Note}");
        if (f.Clip.Length > 0) text.Append(FormattableString.Invariant($", in {f.Clip} frame {f.Frame:0}"));
        if (f.Note.StartsWith("also", StringComparison.Ordinal)) text.Append($", {f.Note}");
        if (f.Faces.Length == 0) return text.ToString();
        // A lining is seen from one end to the other: its middle is nowhere near the gap it is seen through.
        if (f.Rim.Length > 0)
        {
            var (rim, all) = (Choice.Middle(model.Whole.Mesh, model.Whole.Mesh.Faces.ElementAt(f.Rim[0])), model.Whole.Mesh.Faces.ToArray());
            var planes = f.Rim.Select(r => all[r].Plane).Where(p => p.Length > 0).Distinct().Take(2).ToArray();
            text.Append(FormattableString.Invariant($"; one looks in past {(planes.Length > 0 ? string.Join(" and ", planes) + ", " : "")}{Listed(f.Rim)} at near:{rim.X:0.###},{rim.Y:0.###},{rim.Z:0.###},0.05; what one sees there:"));
        }
        text.Append(FormattableString.Invariant($"{(f.Rim.Length > 0 ? "" : ";")} near:{f.At.X:0.###},{f.At.Y:0.###},{f.At.Z:0.###},{MathF.Max(MathF.Sqrt(f.Area) * 1.5f, 0.05f):0.##}"));
        var its = f.Faces.ToHashSet();
        var (parts, gradients, n) = (new List<string>(), new List<string>(), 0);
        foreach (var group in model.Whole.Mesh.Groups)
            foreach (var face in group.Faces)
                if (its.Contains(n++))
                {
                    if (group.Part != null && !parts.Contains(group.Part)) parts.Add(group.Part);
                    if (!gradients.Contains(face.Gradient)) gradients.Add(face.Gradient);
                }
        var props = f.Faces.Select(face => model.Whole.PropOf(face)).OfType<MeshWhole.Piece>().Distinct().Take(3).Select(p => $"{(model.Whole.Others.Contains(p) ? "" : $"prop {p.Name}, ")}{Path.GetFileName(p.File)}").ToArray();
        string[] joint = model.Whole.JointOf(f.Faces) is { Length: > 0 } named ? [$"joint {named}"] : [];
        text.Append(" (").Append(string.Join(", ", props.Concat(joint).Concat(parts.Take(3)).Concat(gradients.Take(3)))).Append(')');
        if (f.From != default) text.Append(" seen from ").Append(Side(f.From, model.Yaw));
        return text.Append("; ").Append(Listed(f.Faces)).ToString();
    }

    private static string Side(Vector3 from, float yaw)
    {
        from = Vector3.Transform(from, Matrix4x4.CreateRotationY(-yaw * (MathF.PI / 180f)));
        if (MathF.Abs(from.Y) > 0.95f) return from.Y > 0 ? "above" : "below";
        var side = MathF.Abs(from.Z) >= MathF.Abs(from.X) ? from.Z > 0 ? "the front" : "the back" : from.X > 0 ? "its left" : "its right";
        return from.Y > 0.5f ? $"above and {side}" : from.Y < -0.5f ? $"below and {side}" : side;
    }

    // faces:1-3,7 as `close` takes them, shortened where they are many and the call isn't `full`.
    [ThreadStatic] public static bool Full;
    public static string Listed(IEnumerable<int> faces, int most = 6)
    {
        if (Full) most = int.MaxValue;
        var sorted = faces.Distinct().Order().ToArray();
        var runs = new List<(int From, int To)>();
        foreach (var f in sorted)
            if (runs.Count > 0 && runs[^1].To == f - 1) runs[^1] = (runs[^1].From, f);
            else runs.Add((f, f));
        return "faces:" + string.Join(',', runs.Take(most).Select(r => r.From == r.To ? $"{r.From}" : $"{r.From}-{r.To}")) + (runs.Count > most ? $" ... {sorted.Length} in all" : "");
    }

    // own: a fourth beside them, each face in its own light, for what a plane's shading makes of the form.
    internal static List<List<Cell>> Rows(List<(Model Model, Finding Finding, string Label)> found, Args args, bool own = false)
    {
        var rows = new List<List<Cell>>();
        var shown = found.Take(Pictured).ToArray();
        var across = shown.Length > 2 && !own ? 2 : 1;
        var height = Sheet.CellHeight([.. shown.Chunk(across).Select(c => (IReadOnlyList<float>)[.. c.SelectMany(_ => Enumerable.Repeat(1f, own ? 4 : 3))])], Stage.HeightOf(args, 500));
        foreach (var row in shown.Chunk(across))
        {
            var cells = new List<Cell>();
            foreach (var (model, finding, label) in row)
            {
                var surfaces = model.Pose(finding.Clip, finding.Frame);
                var marked = new bool[model.Whole.Mesh.FaceCount];
                foreach (var f in finding.Faces) marked[f] = true;
                var (points, normal) = (new List<Vector3>(), Vector3.Zero);
                foreach (var t in Surface.Triangles(surfaces))
                {
                    if (!marked[t.Face]) continue;
                    points.AddRange([t.A.Position, t.B.Position, t.C.Position]);
                    normal += t.A.Normal + t.B.Normal + t.C.Normal;
                }
                var whole = Stage.PointsOf(surfaces);
                var from = finding.From != default ? finding.From : normal.LengthSquared() > 1e-6f ? Vector3.Normalize(normal) : Vector3.Normalize(new Vector3(-0.5f, 0.4f, 1f));
                // On it, and about its middle.
                var middle = points.Aggregate(Vector3.Zero, (s, p) => s + p) / Math.Max(points.Count, 1);
                var seen = finding.From != default ? finding.Seen : points.Count > 0 ? points.MinBy(p => Vector3.DistanceSquared(p, middle)) : whole[0];
                const float Degrees = 180f / MathF.PI;
                var view = new View("", MathF.Atan2(from.X, from.Z) * Degrees, Math.Clamp(MathF.Asin(Math.Clamp(from.Y, -1f, 1f)) * Degrees, -89.5f, 89.5f));
                var aspect = 1f;
                var far = Viewpoint.Fit(whole, view, 0f, ref aspect);
                var reach = MathF.Max(MathF.Sqrt(finding.Area) * 2.5f, far.Distance * 0.02f);
                // From where the whole is seen: nearer the camera might stand in the coat it looks under.
                var near = far with { Target = seen };
                var zoom = MathF.Max(far.Distance * MathF.Tan(Viewpoint.FieldOfView * 0.5f) / reach, 1.6f);
                var pose = finding.Clip.Length > 0 ? FormattableString.Invariant($" {finding.Clip} {finding.Frame:0}") : "";
                Add(label + pose, far, marked, 1f);
                Add(label + " close", near, marked, zoom);
                Add(label + " as it is", near, null, zoom);
                if (own) cells.Add(new Cell(label + " each face by itself", new Shot { Surfaces = [.. surfaces.Select(Faceted)], From = near, Width = height, Height = height, Zoom = zoom }));

                void Add(string name, Viewpoint camera, bool[]? mark, float closer) =>
                    cells.Add(new Cell(name, new Shot { Surfaces = surfaces, From = camera, Width = height, Height = height, Marked = mark, Zoom = closer }));
            }
            rows.Add(cells);
        }
        return rows;
    }

    // The same with every face shaded flat, whatever its plane is.
    private static Surface Faceted(Surface surface)
    {
        var (vertices, ways) = (new MeshVertex3D[surface.Indices.Length], new Dictionary<int, Vector3>());
        int Of(int t) => surface.Faces is { } faces && t < faces.Length && faces[t] >= 0 ? faces[t] : -1 - t;
        Vector3 Way(int t) => Vector3.Cross(surface.Vertices[surface.Indices[t * 3 + 1]].Position - surface.Vertices[surface.Indices[t * 3]].Position, surface.Vertices[surface.Indices[t * 3 + 2]].Position - surface.Vertices[surface.Indices[t * 3]].Position);
        for (var t = 0; t < surface.Indices.Length / 3; t++) ways[Of(t)] = ways.GetValueOrDefault(Of(t)) + Way(t);
        for (var i = 0; i < vertices.Length; i++)
        {
            var (v, way) = (surface.Vertices[surface.Indices[i]], ways[Of(i / 3)]);
            vertices[i] = new MeshVertex3D(v.Position, way.LengthSquared() > 1e-16f ? Vector3.Normalize(way) : v.Normal, v.Tangent, v.TexCoord0, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
        }
        return surface with { Vertices = vertices, Indices = [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)], Corners = null };
    }
}
