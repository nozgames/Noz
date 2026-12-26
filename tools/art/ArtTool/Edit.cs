//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  edit, save, import: the mesh changed by steps (Steps) as a draft (Drafts) that every other call
//  shows, written to its file when it is right, and imported once when all is done.
//

using System.Diagnostics;
using System.Numerics;
using System.Text;
using NoZ.Editor;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Edit
{
    public static readonly Call Call = new("edit",
        "Changes a mesh by steps, all or none (one that finds nothing to do is told and passed over), and answers with what changed, what that broke and a picture before and after. It is a draft until `save` (or save=true): look, check and compare show the draft, the file and the game don't have it. "
        + "The steps, a line each; what else one takes: `guide <step>`, of all `guide steps`:\n" + Steps.InLines + "\n"
        + "<what> is as in look's `close`, bone:Spine not:bone:LeftArm,Neck too; `points` before places picks vertices, corner:brow_in a named one, ring:LeftUpLeg@0.3 the row of edges round a limb there; `last` is what the step before left. "
        + "look numbers=true shows the numbers for v12, faces:12 and vertices:3,7. both=on, on most steps, also does the other side of the middle.",
        [
            new("mesh", ParamKind.Text, "the mesh, by name or file; several by the same steps, all or none: `zebra,lion` or `zebra_*`", Main: true, Needed: true),
            new("do", ParamKind.List, "the steps in their order, one a string (or with `;` between them): \"extrude lid by=0.02\", \"scale last by=0.9\"; or a file of them, a step a line: zebra.steps"),
            new("also", ParamKind.List, "meshes made out of this one that keep what is their own: the other faces of a head, `okapi_*`. What the steps did here is carried to them, each keeps its look; `undo` with it takes back theirs too"),
            new("from", ParamKind.Text, "`start`: the steps on the mesh as `new` made it, else as it was before the first edit here, also after a `save`: a file of steps tried again; undo=1 takes it back"),
            new("undo", ParamKind.Text, "before the steps, take back this many edit calls (1), or `all`: it names their steps. After a refused call, which changed nothing, undo=1 takes nothing back and says so"),
            new("keep", ParamKind.Flag, "where a step fails, keep what those before it did, and name it and those after it, not done; of several meshes the others are done. Without it all or none"),
            new("full", ParamKind.Flag, "lists of faces whole, however long, to be pasted into a step"),
            Try.Param, Try.Shots,
            new("save", ParamKind.Flag, "write it to its file at once"),
            new("picture", ParamKind.Flag, "false: words only"),
            Broke.Param,
            Then.Param,
            Wires.Param,
            new("view", ParamKind.List, "of the picture, as in look"),
            new("close", ParamKind.Text, "of the picture, as in look"),
            new("size", ParamKind.Number, "a cell's height in pixels"),
            new("light", ParamKind.Text, "a level whose light the picture is in, as in `look`"),
            new("out", ParamKind.Text, "the .png to write"),
        ], Run);

    public static readonly Call SaveCall = new("save",
        "Writes drafts to their .mesh and .anim files; a new clip is listed in its mesh. What the user or another program wrote there meanwhile is kept and put together with it; when that can't be done nothing is written and it says why. The game sees it after `import`.",
        [
            new("mesh", ParamKind.List, "which, by name or file, `*` for any part of a name (okapi_*), or `zebra:run`, `zebra:*` for clips (default: every draft)", Main: true),
            new("import", ParamKind.Flag, "import afterwards"),
        ], Save);

    public static readonly Call ImportCall = new("import",
        "Imports the game's changed sources, once, when all the work is done: until then the game doesn't have it. Says what was imported and every warning and error about it.",
        [], Import);

    internal const string StepsFile = ".steps";
    private const int Many = 8;                         // more steps than these are told in short
    private const string NotSaved = "not saved, for not all of it is done\n";

    private static Answer Run(Studio studio, Args args)
    {
        var typed = args.Lines("do");
        if (typed.Any(s => s.EndsWith(StepsFile, StringComparison.OrdinalIgnoreCase) && !s.Contains(' '))) args = args.With("do", typed.SelectMany(s => s.EndsWith(StepsFile, StringComparison.OrdinalIgnoreCase) && !s.Contains(' ') ? LinesOf(Read(studio, null, s, args.From), s) : [s]));
        var which = args.Text("mesh")!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (args.Has(Try.Param.Name)) return Try.Run(studio, which, typed, args);
        if (args.Has(Try.Shots.Name)) throw new ArtException("`shots` goes with `try`; a picture of what is edited: `look`");
        Answer answer;
        try { answer = Changed(studio, args, which); }
        catch (ArtException) when (typed.Length > 0 && !args.Has("undo") && which.Length == 1 && !which[0].Contains('*'))
        {
            // Whatever refused it.
            try { studio.Drafts.Of(studio.Split(which[0], args.From).Path).Failed(args.Lines("do")); } catch (ArtException) { }
            throw;
        }
        // What was read from a file is the short way already.
        var first = which[0].Contains('*') ? Fitting(studio, which[0], args.From)[0] : which[0];
        if (!answer.Failed && typed.Length > 0 && Hints.Again(studio.Drafts.Of(studio.Split(first, args.From).Path).Waiting.SkipLast(args.Lines("do").Length), typed) is { } hint) answer.Text = $"{answer.Text.TrimEnd()}\n{hint}";
        return answer;
    }

    // One step on a mesh, and not a word of what it changed.
    public static void Quiet(Studio studio, string mesh, string step, string from) =>
        One(studio, mesh, new Args(new System.Text.Json.Nodes.JsonObject { ["mesh"] = mesh, ["do"] = step }, from), quiet: true);

    // A step a line; what follows a # is for the reader.
    private static string[] LinesOf(string text, string file)
    {
        var lines = text.Split('\n').Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"(^|\s)#.*$", "").Trim()).Where(l => l.Length > 0).ToArray();
        return lines.Length > 0 ? lines : throw new ArtException($"{file}: no step is in it");
    }

    private static Answer Changed(Studio studio, Args args, string[] which)
    {
        if (args.Has("also") && args.Has("from")) throw new ArtException("from=start goes with one mesh, without also=");
        if (args.List("also") is { Length: > 0 } also) return which.Length == 1 && !which[0].Contains('*') ? Carried(studio, which[0], also, args) : throw new ArtException("also= goes with one mesh, the one the steps are made on");
        if (which.Length == 1 && !which[0].Contains('*')) return One(studio, which[0], args);
        var names = which.SelectMany(w => w.Contains('*') ? Fitting(studio, w, args.From) : [w]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (args.Has("out") && args.Has("close") && names.Length > 6) throw new ArtException("one picture shows six meshes at most");

        // All or none, what was taken back too; a failed call is every one's, so that `undo` takes no good one of any.
        var drafts = names.Select(n => studio.Drafts.Of(studio.Split(n, args.From).Path)).ToArray();
        var back = drafts.Select(d => d.Keep()).ToArray();
        var (text, shown, at, idle, partly) = (new StringBuilder(), new List<(Model, Model, Difference)>(), 0, 0, false);
        try
        {
            for (; at < names.Length; at++)
                // One where the steps find nothing to do stops none of the others.
                try
                {
                    var one = One(studio, names[at], args.With("save", "false"), shown);
                    partly |= one.Partly;
                    text.Append(one.Text).Append("\n\n");
                }
                catch (ArtException e) when ((e is IdleException || args.Flag("keep")) && ++idle < names.Length)
                {
                    partly |= e is not IdleException;
                    text.Append($"{Path.GetFileNameWithoutExtension(names[at])}: {e.Message}\n\n");
                }
        }
        catch (ArtException e)
        {
            var failed = drafts[at].HasFailed || !args.Has("undo");
            foreach (var put in back) put();
            if (failed) foreach (var draft in drafts) draft.Failed(args.Lines("do"));
            throw new ArtException($"{Path.GetFileNameWithoutExtension(names[at])}: {e.Message}{(names.Length > 1 ? "\nNone of the meshes is changed." : "")}");
        }
        if (partly && args.Flag("save")) text.Append(NotSaved);
        else if (args.Flag("save")) foreach (var draft in drafts) text.Append(SaveOne(studio, draft));
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (shown.Count > 0 && (!args.Has("picture") || args.Flag("picture")))
            studio.Sheet(answer, [.. shown.Take(6).SelectMany(s => Compare.Rows(s.Item1, s.Item2, s.Item3, args, ["front34"]))], $"{shown[0].Item2.Name}_and_{shown.Count - 1}_edit", args);
        return answer;
    }

    // The steps on one, and what they made of it on those that were made out of it: not the steps again, for `tone=mean`
    // or a cut would come out otherwise on a face that smiles.
    private static Answer Carried(Studio studio, string main, string[] also, Args args)
    {
        var path = studio.Split(main, args.From).Path;
        var others = also.SelectMany(w => w.Contains('*') ? Fitting(studio, w, args.From) : [w]).Select(n => studio.Split(n, args.From).Path).Where(p => !MeshFile.SamePath(p, path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (others.Length == 0) throw new ArtException("also= names no other mesh than the one itself");
        var (steps, undo) = (args.Lines("do"), args.Text("undo") ?? "");
        var (own, drafts) = (studio.Drafts.Of(path), others.Select(studio.Drafts.Of).ToArray());
        var way = new List<string>();
        var back = drafts.Prepend(own).Select(d => d.Keep()).ToArray();
        var (text, shown, name, partly) = (new StringBuilder(), new List<(Model, Model, Difference)>(), Path.GetFileNameWithoutExtension(path), false);
        try
        {
            var one = One(studio, main, args.With("save", "false"), shown, way);
            // keep=on: only what was done there is carried.
            if (one.Partly) (partly, steps) = (true, steps[..(way.Count - 1)]);
            text.Append(one.Text).Append("\n\n");
            foreach (var draft in drafts)
            {
                name = Path.GetFileNameWithoutExtension(draft.Path);
                var said = new StringBuilder();
                Model? was = null;
                if (undo.Length > 0)
                {
                    was = draft.Undoable(undo) ? studio.Made(draft.Path, draft.Now) : null;
                    said.Append(was != null ? draft.TakeBack(undo, name) : $"{name}: nothing to undo").Append('\n');
                }
                if (steps.Length > 0)
                {
                    foreach (var clash in draft.Follow()) said.Append($"both you and somebody else changed {clash}: yours is kept\n");
                    var before = draft.Now;
                    was = studio.Made(draft.Path, before);
                    // Step by step: after a cut and a wide move at once no corner is found again by its place.
                    var (made, clashes) = (before, new List<string>());
                    for (var i = 0; i < steps.Length; i++)
                    {
                        var next = MeshMerge.Carry(way[i], made, way[i + 1], draft.Path);
                        made = next.Text ?? throw new ArtException($"what step {i + 1} did to {Path.GetFileNameWithoutExtension(path)} can't be carried here: {next.Why}");
                        clashes.AddRange(next.Clashes);
                    }
                    draft.Push(made, steps);
                    said.Append($"{name}: carried over from {Path.GetFileNameWithoutExtension(path)}{(clashes.Count > 0 ? $"; its own is kept where both differ: {Look.Few([.. clashes.Distinct()], 4)}" : "")}\n");
                }
                if (was != null) Told(studio, args.With("save", "false"), said, was, studio.Model(draft.Path, args.From), draft, shown);
                text.Append(said.ToString().TrimEnd()).Append("\n\n");
            }
        }
        catch (ArtException e)
        {
            var failed = own.HasFailed || undo.Length == 0;
            foreach (var put in back) put();
            if (failed) foreach (var draft in drafts.Prepend(own)) draft.Failed(steps);
            throw new ArtException($"{name}: {e.Message}\nNone of the meshes is changed.");
        }
        if (partly && args.Flag("save")) text.Append(NotSaved);
        else if (args.Flag("save")) foreach (var draft in drafts.Prepend(own)) text.Append(SaveOne(studio, draft));
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (shown.Count > 0 && (!args.Has("picture") || args.Flag("picture")))
            studio.Sheet(answer, [.. shown.Take(6).SelectMany(s => Compare.Rows(s.Item1, s.Item2, s.Item3, args, ["front34"]))], $"{shown[0].Item2.Name}_and_{shown.Count - 1}_edit", args);
        return answer;
    }

    private static string[] Fitting(Studio studio, string pattern, string from)
    {
        if (studio.Game.Beside(pattern, from) is { Length: > 0 } beside) return beside;
        var like = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        var found = studio.Game.Meshes().Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, like, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return found.Length > 0 ? found : throw new ArtException($"no mesh is called `{pattern}`");
    }

    // shown: where what is to be seen of it goes when it is one of several; null: a picture of its own.
    // way: how the mesh was before the steps and after each.
    // quiet: whoever asks looks for himself at what came of it.
    private static Answer One(Studio studio, string which, Args args, List<(Model, Model, Difference)>? shown = null, List<string>? way = null, bool quiet = false)
    {
        var (path, revision) = studio.Split(which, args.From);
        if (revision != null) throw new ArtException("edit changes the mesh as it is now: leave @ away. `compare` shows what a revision had");
        var name = Path.GetFileNameWithoutExtension(path);
        var draft = studio.Drafts.Of(path);
        var steps = args.Lines("do");
        var undo = args.Text("undo") ?? "";
        var text = new StringBuilder();
        var again = args.Text("from") is { } from && (from == "start" ? true : throw new ArtException($"from={from}: only `start`, the mesh as it was when it was made or first edited"));
        if (again && (undo.Length > 0 || steps.Length == 0)) throw new ArtException("from=start goes with `do` and without `undo`");
        Action? keep = null;
        if (undo.Length > 0)
        {
            if (shown != null && !draft.Undoable(undo)) return new Answer { Text = $"{name}: nothing to undo; a clip of it: clip {name}:<clip> undo=1" };
            var was = draft.Last >= 0 ? draft.Now : null;
            if (steps.Length > 0) keep = draft.Keep();
            text.Append(draft.TakeBack(undo, name)).Append('\n');
            if (steps.Length == 0)
            {
                var back = studio.Model(path, args.From);
                return Told(studio, args, text, was == null ? back : studio.Made(path, was), back, draft, shown);
            }
        }
        if (steps.Length == 0) throw new ArtException("edit needs `do`: one or more steps, as do=\"colour jacket tone=+0.1\"");

        if (Steps.Wrong(steps) is { Length: > 1 } wrong)
        {
            keep?.Invoke();
            draft.Failed(steps, keep != null);
            throw new ArtException($"{string.Join('\n', wrong)}\nNone of the steps is done.{Undone(keep != null)}");
        }
        var clashes = draft.Follow();
        foreach (var clash in clashes) text.Append($"both you and somebody else changed {clash}: yours is kept\n");
        studio.Game.Use();
        var before = studio.Made(path, draft.Now);
        var work = On(studio, path, again ? draft.Begin : draft.Now, before, args.From);
        if (!again) work.Before(draft.Named);
        else text.Append($"begun again from what it was {draft.BeginsAt}: all that was done since is away but for these steps\n");
        work.CentreX = draft.Middle;
        work.Follows = steps.Skip(1).Any(Steps.ByNumber);
        way?.Add(draft.Now);
        var idle = 0;
        for (var i = 0; i < steps.Length; i++)
            try
            {
                try { work.Do(steps[i]); }
                catch (IdleException e)
                {
                    // Told, and on with the others; where all found nothing, nothing is done.
                    work.Pass(steps[i], e);
                    if (++idle == steps.Length) throw steps.Length == 1 ? e : new IdleException(string.Join("; ", work.Said));
                }
                if (i == steps.Length - 1) work.Finish();
                way?.Add(work.Mesh.Write());
            }
            catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException)
            {
                // A wrong one stops all, what was taken back for them too.
                keep?.Invoke();
                if (i > 0 && e is not IdleException && args.Flag("keep"))
                {
                    way?.Clear();
                    var kept = One(studio, which, args.With("do", steps[..i]).With("save", "false"), shown, way);
                    var not = steps[(i + 1)..];
                    kept.Text = $"! step {i + 1} failed: {e.Message}\n{(not.Length > 0 ? $"! nor done, after it: {Look.Few([.. not.Select(s => $"`{s}`")], 12)}\n" : "")}kept, the {i} before it:\n{kept.Text}{(args.Flag("save") ? "\n" + NotSaved.TrimEnd() : "")}";
                    kept.Partly = true;
                    return kept;
                }
                draft.Failed(steps, keep != null);
                var why = $"{(work.Told || e is IdleException && steps.Length > 1 ? "" : $"step {i + 1}{(e is ArtException ? "" : $" `{steps[i]}`")}: ")}{e.Message}{(steps.Length > 1 ? $"\nNone of the steps is done{(i > 0 && e is not IdleException ? $" (keep=on keeps the {i} before it)" : "")}." : "")}{Undone(keep != null)}";
                throw e is IdleException ? new IdleException(why) : new ArtException(why);
            }
        var after = work.Mesh.Write();
        var made = studio.Made(path, after);
        draft.Push(after, steps, named: work.Last);
        text.Append($"{name}: {(steps.Length > Many ? work.InShort() : string.Join("; ", work.Said))}\n");
        foreach (var doubt in work.Doubts) text.Append($"! {doubt}\n");
        if (work.Last.Count > 0) text.Append($"last is {Check.Listed(work.Last)}\n");
        if (quiet) return new Answer { Text = text.ToString().TrimEnd() };
        return Told(studio, args, text, before, made, draft, shown, steps.Length == 1 ? work.Thinned : null);
    }

    // What a refused call says of `undo`, which the next one may ask for.
    private static string Undone(bool undoing) => undoing ? "\nNothing is taken back either: give undo= again with the steps put right." : "\nNothing is changed, so there is nothing to undo.";

    // The steps' place of work: this text of the mesh, which `before` is made of.
    internal static Steps On(Studio studio, string path, string text, Model before, string from)
    {
        MeshFile own;
        try { own = MeshFile.Parse(text, path); }
        catch (Exception e) when (e is KdlException or InvalidDataException) { throw new ArtException(e.Message); }
        return On(studio, path, own, before, from);
    }

    internal static Steps On(Studio studio, string path, MeshFile own, Model before, string from)
    {
        if (own.FaceCount == 0 && own.Parent != null)
            throw new ArtException($"{Path.GetFileNameWithoutExtension(path)} has no surface of its own, it is that of {Path.GetFileNameWithoutExtension(own.Parent)}{(own.IsKit ? " and its items " + string.Join(", ", own.ItemPaths.Select(Path.GetFileNameWithoutExtension)) : "")}: edit there");
        return new Steps(own, studio.Game.Palette(before.Source.Palette), before.Source.Bones, other => Reference(studio, other, from), other => studio.Model(other, from).Source, file => Read(studio, path, file, from))
        {
            Painted = (MeshFile mesh, string sheet, bool[] faces, out string said) => SheetTones.Painted(studio, studio.Made(path, mesh.Write()), SheetLook.FileOf(studio, sheet, from), faces, out said),
            Posed = (clip, frame) =>
            {
                var take = Clips.Find(studio, before, clip, from, out _);
                if (frame < 0f || frame > take.Last) throw new ArtException(FormattableString.Invariant($"{clip} goes from frame 0 to {take.Last:0.#}"));
                var (pose, world, skin) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
                take.Sample(frame / take.Fps, pose, new JointPose[pose.Length]);
                take.Mesh.ComputeSkin(pose, world, skin);
                return take.Mesh.JointNames.Index().ToDictionary(j => j.Item, j => skin[j.Index], StringComparer.Ordinal);
            },
            Bent = () => TestPoses.All(studio.Game, before),
            Swings = before.Source.Parent != null ? before.Source.Swing : null,
            Uses = (bone, going) => BoneUse.Of(studio.Game, path, before.Source, bone, going),
            Moved = () => Moves.Of(studio.Game, before),
        };
    }

    // From where the call was made, from the game's folder, or beside the mesh.
    private static string Read(Studio studio, string? mesh, string file, string from) =>
        new[] { from, studio.Game.Root, Path.GetDirectoryName(mesh) ?? from }.Select(f => Path.GetFullPath(Path.Combine(f, file))).FirstOrDefault(File.Exists) is { } there ? File.ReadAllText(there) : throw new ArtException($"there is no {file} in {from}");

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, MeshConvert.AutoRig.Rigged> References = [];

    private static MeshConvert.AutoRig.Rigged Reference(Studio studio, string name, string from)
    {
        // Read once while its files stay as they are: a step that is tried asks the same few again and again, several at once.
        try
        {
            return References.GetValue(studio.Model(name, from), m =>
            {
                var made = MeshConvert.AutoRig.Rigged.Load(studio.Split(name, from).Revision != null ? Laid(studio, m.Source) : m.Found.Length > 0 ? m.Settled : studio.Game.Mesh(name, from));
                made.Mesh.Prepare();
                return made;
            });
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException) { throw new ArtException(e.Message); }
    }

    // A mesh as it was at a revision, as a file for who reads one: what it names by paths beside itself by whole ones.
    private static string Laid(Studio studio, MeshFile older)
    {
        var mesh = MeshFile.Parse(older.Write(), older.File);
        string Whole(string path) => MeshFile.ResolvePath(older.File, path);
        if (mesh.Parent != null) mesh.Parent = Whole(mesh.Parent);
        foreach (var prop in mesh.Props) prop.Path = Whole(prop.Path);
        foreach (var item in mesh.Items?.Items ?? []) item.Path = Whole(item.Path);
        foreach (var clip in mesh.Clips.Concat(mesh.OwnClips)) if (clip.Path.Length > 0) clip.Path = Whole(clip.Path);
        foreach (var effect in mesh.Effects) effect.Path = Whole(effect.Path);
        return studio.Kept(Path.GetFileName(older.File), mesh.Write());
    }

    // What came of it: the difference, what is newly broken, whether it is saved, the picture.
    private static Answer Told(Studio studio, Args args, StringBuilder text, Model before, Model after, Draft draft, List<(Model, Model, Difference)>? shown, (bool[] Before, string Clip, float Frame)? thinned = null)
    {
        var difference = new Difference(before, after);
        foreach (var line in difference.Lines) text.Append($"- {line}\n");
        if (!difference.Any) text.Append("- nothing is different\n");
        if (difference.Changed.Any(c => c) && !Faults.Seen(after, difference.Changed)) text.Append("! what changed is inside, out of sight: were these the faces you meant?\n");
        // By itself only what is broken at rest is told: the rest takes some seconds.
        var close = args.Flag(Broke.Param.Name) && difference.Any && after.Whole.Drawn > 0;
        if (close) text.Append(new Broke(studio, before, after, args).Told(studio.Game.Again(after.File, after.Name)));
        var cameras = Cameras.Of(studio.Game, args);
        var old = !close && before.Whole.Drawn > 0 ? Faults.Find(before, [], Cameras.For(before, cameras)) : [];
        if (after.Whole.Drawn == 0) text.Append("! it has no face left\n");
        // The game's own rules: else `ready` would say it at the end of the work.
        if (difference.Any && before.Whole.Drawn > 0 && after.Whole.Drawn > 0) foreach (var broke in Needs.Newly(studio, before, after)) text.Append($"! a rule of the game (art.cfg [needs]) that it kept before this edit, or broke at fewer places: {broke}\n");
        var broken = !close && after.Whole.Drawn > 0 ? Check.New(before, old, after, Faults.Find(after, [], Cameras.For(after, cameras))).Where(f => f.Fault).ToArray() : [];
        for (var i = 0; i < Math.Min(broken.Length, 4); i++) text.Append($"newly broken: {Check.Describe(after, broken[i])}\n");
        if (broken.Length > 4) text.Append($"and {broken.Length - 4} more: check {studio.Game.Again(after.File, after.Name)}\n");

        if (thinned is { } place && after.Rigged && before.Rigged && after.Clips.Any()) text.Append(Rig.Newly(studio, before, after, place.Before, args));

        // Weights alone are not to be seen at rest.
        var wanted = !args.Has("picture") || args.Flag("picture");
        var posed = difference.Weighted > 0 && after.Rigged && before.Rigged ? Weights.Changed(before, after, args, text) : null;
        if (!close && difference.Weighted > 0 && after.Rigged && before.Rigged) text.Append(Rig.Caved(studio, before, after)).Append(Teeth.Said(studio, before, after, Cameras.For(after, cameras), $"rig {studio.Game.Again(after.File, after.Name)} since=file"));
        if (!wanted || difference.Shape || args.Has("view") || args.Has("close")) posed = null;

        if (args.Flag("save")) text.Append(SaveOne(studio, draft));
        else text.Append(draft.Unsaved != null ? $"a draft, not in its file yet: save {studio.Game.Again(after.File, after.Name)}, then `ready {studio.Game.Again(after.File, after.Name)}`" : "as its file has it");
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (shown != null)
        {
            if (difference.Any) shown.Add((before, after, difference));
        }
        else if (posed != null) studio.Sheet(answer, posed, $"{after.Name}_edit", args);
        else if (difference.Any && wanted && thinned is { } rows && !args.Has("view") && !args.Has("close"))
            studio.Sheet(answer, Wires.Rows(before.InEdges(), after.InEdges(), rows, args), $"{after.Name}_edit", args);
        else if (difference.Any && wanted && (args.Flag("edges") || args.Lines("do").Any(s => s.TrimStart().StartsWith("quads", StringComparison.OrdinalIgnoreCase) || s.TrimStart().StartsWith("thin ", StringComparison.OrdinalIgnoreCase))))
            studio.Sheet(answer, Compare.Rows(before.InEdges(), after.InEdges(), difference, args, ["front34"], changes: false), $"{after.Name}_edit", args);
        else if (difference.Any && wanted)
            studio.Sheet(answer, Compare.Rows(before, after, difference, args, ["front34"]), $"{after.Name}_edit", args);
        return answer;
    }

    private static string SaveOne(Studio studio, Draft draft)
    {
        if (draft.IsClip) return ClipCall.Save(studio, draft);
        var name = Path.GetFileNameWithoutExtension(draft.Path);
        var clashes = draft.Follow();
        if (draft.Unsaved == null) return $"{name}: nothing to save\n";
        draft.Save();
        studio.Drafts.Saved(draft.Path);
        return $"{name} saved to {studio.Game.Short(draft.Path)}{(clashes.Count > 0 ? $"; somebody else changed the same, yours is kept: {string.Join(", ", clashes)}" : "")}\n{Ready.Stands(studio, name, draft.Path)}\n";
    }

    private static Answer Save(Studio studio, Args args)
    {
        var names = args.List("mesh");
        var (text, failed) = (new StringBuilder(), false);
        // One of several that has no draft, or isn't there, keeps none of the others from its file.
        IEnumerable<Draft> Its(string name)
        {
            try { return [.. Named(studio, name, args.From)]; }
            catch (ArtException e) when (names.Length > 1)
            {
                failed |= !name.Contains('*');
                text.Append($"passed over: {e.Message}\n");
                return [];
            }
        }
        Draft[] drafts = names.Length > 0 ? [.. names.SelectMany(Its).DistinctBy(d => d.Path)] : [.. studio.Drafts.Unsaved()];
        if (drafts.Length == 0 && args.Flag("import") && !failed) return Import(studio, args);
        if (drafts.Length == 0) return new Answer { Text = text + "nothing to save" + Waiting(studio), Failed = failed };
        foreach (var draft in drafts)
            try { text.Append(draft.Last < 0 ? $"{Called(draft)}: nothing to save\n" : SaveOne(studio, draft)); }
            catch (ArtException e) { text.Append(e.Message).Append('\n'); failed = true; }
        if (args.Flag("import") && !failed) return new Answer { Text = text + Import(studio, args).Text };
        return new Answer { Text = text.ToString().TrimEnd() + Waiting(studio), Failed = failed };
    }

    // `zebra`: the mesh's, with those of its clips; `zebra:run`: that clip's. With `*` the drafts there are whose names fit.
    private static IEnumerable<Draft> Named(Studio studio, string name, string from)
    {
        if (name.Contains('*'))
        {
            var all = studio.Drafts.Unsaved().ToArray();
            var clip = name.LastIndexOf(':') > 1;
            var fit = all.Where(d => clip ? d.IsClip && Fits(Called(d)) : Fits(Called(d).Split(':')[0])).ToArray();
            return fit.Length > 0 ? fit : throw new ArtException($"no draft fits `{name}`: {(all.Length > 0 ? $"there {(all.Length > 1 ? "are" : "is")} {Look.Few([.. all.Select(Called)])}" : "there is none")}");
            bool Fits(string its) => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(name, its);
        }
        if (name.LastIndexOf(':') > 1)
        {
            var (mesh, clip) = ClipCall.Split(name);
            return [studio.Drafts.Of(ClipCall.FileOf(studio.Model(mesh, from), clip))];
        }
        var path = studio.Game.Mesh(name, from);
        var clips = studio.Drafts.Unsaved().Where(d => d.IsClip && d.Recipe is { } recipe && MeshFile.SamePath((string)recipe["mesh"]!, path)).ToArray();
        return clips.Length > 0 && studio.Drafts.Of(path).Unsaved == null ? clips : [studio.Drafts.Of(path), .. clips];
    }

    private static string Called(Draft draft) => draft.IsClip ? ClipCall.Called(draft) : Path.GetFileNameWithoutExtension(draft.Path);

    private static string Waiting(Studio studio) =>
        studio.Drafts.NotImported is { Length: > 0 } waiting ? $"\nnot imported yet, so not in the game: {Look.Few([.. waiting.Select(f => Path.GetFileNameWithoutExtension(f)!)])} (`import` when all is done)" : "";

    // ---- import ----

    // By the game's own importer, which knows the game's own kinds of assets: art.cfg [import] run, else
    // its import.cmd; without either the engine's importer in a process of its own.
    private static Answer Import(Studio studio, Args args)
    {
        var game = studio.Game;
        var waiting = studio.Drafts.NotImported;
        var run = game.Art.GetString("import", "run", File.Exists(Path.Combine(game.Root, "import.cmd")) ? "import.cmd" : "");
        var ended = run.Length > 0 ? Outside.Run(game.Root, run) : Outside.Run(game.Root, new ProcessStartInfo(Environment.ProcessPath!) { ArgumentList = { "import-now" } });
        var lines = ended.Lines;
        var ends = lines.LastOrDefault(l => l.Contains("Imported:", StringComparison.Ordinal) || l.Contains("Up to date", StringComparison.Ordinal));
        var wrong = lines.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase) || l.Contains("[warn", StringComparison.OrdinalIgnoreCase) || l.Contains("warning", StringComparison.OrdinalIgnoreCase))
            .Where(l => !l.Contains("0 Warning(s)", StringComparison.Ordinal) && !l.Contains("0 Error(s)", StringComparison.Ordinal)).Distinct().ToArray();
        var text = new StringBuilder(ended.Code == 0 ? FormattableString.Invariant($"imported in {ended.Seconds:0.#} s: {ends ?? "done"}\n") : $"the import failed (exit code {ended.Code}): {ends ?? lines.LastOrDefault() ?? "it said nothing"}\n");
        // What concerns the meshes of this work first, and only a few of the rest.
        var names = waiting.Select(f => Path.GetFileNameWithoutExtension(f)!).ToArray();
        foreach (var line in wrong.OrderByDescending(l => names.Any(n => l.Contains(n, StringComparison.OrdinalIgnoreCase))).Take(8)) text.Append(line).Append('\n');
        if (wrong.Length > 8) text.Append($"and {wrong.Length - 8} more\n");
        if (ended.Code == 0) studio.Drafts.Imported(waiting);
        var drafts = studio.Drafts.Unsaved().Select(Called).ToArray();
        if (drafts.Length > 0) text.Append($"not in it, only drafts so far: {string.Join(", ", drafts)} (`save`)\n");
        return new Answer { Text = text.ToString().TrimEnd(), Failed = ended.Code != 0 };
    }

    // `art import-now`: the engine's importer on the game of this folder, in this process.
    public static int ImportNow(string root)
    {
        var config = new EditorConfig(PropertySet.LoadFile(Path.Combine(root, "editor.cfg")) ?? new PropertySet());
        Log.Listener = (level, message) => Console.WriteLine(level is LogLevel.Error or LogLevel.Warning ? $"[{level.ToString().ToLowerInvariant()}] {message}" : message);
        try { return ProjectImport.Run(root, config, Graphics3DImport.RegisterDocumentTypes, new ImportOptions()) == ProjectImport.Outcome.ImportedWithFailures ? 1 : 0; }
        catch (ImportException e) { Console.WriteLine("error: " + e.Message); return 1; }
    }
}
