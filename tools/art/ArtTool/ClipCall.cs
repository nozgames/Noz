//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  clip: a mesh's clip made from another one or changed by steps (ClipWork), as a draft that every other
//  call shows in its place, and what the change did: before and after in pictures, its numbers, and what
//  it newly broke.
//
//  A draft remembers the steps of each call (Draft.Recipe). When somebody else wrote the clip's file
//  meanwhile, they are done again on what is there now: a key the user set at frame 20 of the whole
//  clip belongs to another frame of the cut one, which putting two texts together could not know.
//
//  zebra:* and zebra:walk,run do the same to several, all or none, and say it in a line each; with neither
//  `from` nor `do` they tell which go round.
//

using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;

namespace NoZ.Art;

public static class ClipCall
{
    public static readonly Call Call = new("clip",
        "Makes or changes a mesh's clip by steps, all or none, and answers with before and after in pictures, its numbers and what it newly broke (a jump at the seam, a pop, a foot that slides). `from` brings another clip in: the library's, a file's, another mesh's, put onto this one. It is a draft until `save` (or save=true), shown by look and compare under its name. The user's own edits on a clip stay and move along. "
        + "Several at once: `zebra:*` or `zebra:walk,run`, each by the same steps, with from=lion each from lion's of its name; `zebra:*` alone tells which loop. "
        + "Steps: " + ClipWork.About + ".",
        [
            new("clip", ParamKind.Text, "`zebra:run`, the mesh and the clip's name; a new name makes a new clip, which `save` lists in the mesh; `zebra:*` all of them, `zebra:walk,run` some", Main: true, Needed: true),
            new("from", ParamKind.Text, "the clip it is made from, any that `look` takes: run/sprint.fbx of the library, a file, `run`, `lion:run`; `rest`: he stands as his mesh does. Default: itself. For several clips the mesh they are of: lion"),
            new("fit", ParamKind.Text, Clips.FitAbout),
            new("source", ParamKind.Flag, "a second picture: the skeleton it was made for above, this mesh below, the same frames, and how far off its bones are"),
            new("do", ParamKind.List, "the steps in their order, one a string (or with `;` between them): \"cut 12..40\", \"loop\""),
            new("undo", ParamKind.Text, "before the steps, take back this many clip calls (1), or `all`: it names their steps. After a refused call, which changed nothing, undo=1 takes nothing back and says so"),
            new("save", ParamKind.Flag, "write it to its file at once, and list it in the mesh"),
            new("words", ParamKind.Text, "writes what he does into this file as poses in words (after the steps, if there are any): words=cheer.pose; the clip stays. To read it, change it and play it again with do=\"pose cheer.pose\""),
            new("picture", ParamKind.Flag, "false: words only"),
            Then.Param, Held.Param,
            .. Stage.Params.Where(p => p.Name is "view" or "close" or "frame" or "size" or "light" or "clay" or "out"),
        ], Run);

    public static string Called(Draft draft) => draft.Recipe is { } recipe ? $"{Path.GetFileNameWithoutExtension((string)recipe["mesh"]!)}:{(string)recipe["name"]!}" : Path.GetFileNameWithoutExtension(draft.Path);

    // `zebra:run`; a drive's colon is none.
    public static (string Mesh, string Clip) Split(string named)
    {
        var colon = named.LastIndexOf(':');
        return colon > 1 && colon < named.Length - 1 ? (named[..colon], named[(colon + 1)..]) : throw new ArtException($"`{named}`: name the mesh and the clip, as zebra:run");
    }

    private static Answer Run(Studio studio, Args args)
    {
        var (mesh, name) = Split(args.Text("clip")!);
        if (name.Contains('@') || mesh.Contains('@')) throw new ArtException("clip changes the clip as it is now: leave @ away. from=run@HEAD~3 takes it as it was");
        var model = studio.Model(mesh, args.From);
        return name == "*" || name.Contains(',') ? Several(studio, model, name, args) : One(studio, model, name, args.Text("from") ?? "", args);
    }

    // ---- several of them ----

    private static Answer Several(Studio studio, Model model, string which, Args args)
    {
        var from = args.Text("from") ?? "";
        if (from.Contains(':') || Clips.IsFile(from)) throw new ArtException($"from={from}: for several clips name the mesh they are of, as from=lion");
        if (args.Flag("source")) throw new ArtException("source: one clip at a time");
        var owner = from.Length > 0 ? studio.Model(from, args.From) : model;
        var its = owner.Source.Clips.Where(c => owner.Source.Parent == null || c.Own || from.Length > 0).ToArray();
        // Onto this mesh only what it plays.
        var others = which == "*" && from.Length > 0 && model.Source.Parent != null ? its.Where(c => !Plays.Has(studio.Game, model.Name, c.Name)).Select(c => c.Name).ToArray() : [];
        // A layer and an additive clip are offsets on another one.
        string? Why(MeshClipRef clip) => clip.Base != null ? "lies over its parent's" : owner.Take(clip.Name).File.Additive != null ? "is additive" : null;
        var left = which == "*" ? its.Select(c => (c.Name, Why: Why(c))).Where(c => c.Why != null).ToArray() : [];
        var names = which == "*" ? [.. its.Select(c => c.Name).Except(left.Select(l => l.Name)).Except(others)] : which.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0) throw new ArtException($"`{owner.Name}` has no clips of its own");
        var text = new StringBuilder();
        if (from.Length == 0 && !args.Has("do") && !args.Has("undo")) foreach (var name in names) text.Append(Round(studio, model, name, args));
        else
        {
            // All or none, what was taken back for it too; a failed call is every one's, so that `undo` takes no good one of any.
            var all = names.Select(n => studio.Drafts.Of(FileOf(model, n))).ToArray();
            var back = all.Select(d => d.Keep()).ToArray();
            var at = 0;
            try
            {
                for (; at < names.Length; at++) text.Append(One(studio, model, names[at], from.Length > 0 ? $"{owner.Name}:{names[at]}" : "", args, few: true).Text).Append('\n');
            }
            catch (ArtException e)
            {
                var failed = all[at].HasFailed || !args.Has("undo");
                foreach (var put in back) put();
                if (failed) foreach (var draft in all) draft.Failed(Called(from, args.Lines("do")));
                throw new ArtException($"{model.Name}:{names[at]}: {e.Message}{(names.Length > 1 ? "\nNone of them is changed." : "")}");
            }
            var drafts = all.Where(d => d.Unsaved != null).ToArray();
            if (args.Flag("save")) foreach (var draft in drafts) text.Append(Save(studio, draft));
            else if (drafts.Length > 0) text.Append($"{drafts.Length} drafts, not in their files yet: save {studio.Game.Again(model.File, model.Name)}; to see some: look {studio.Game.Again(model.File, model.Name)} clip={string.Join(',', names.Take(3))}\n");
        }
        if (others.Length > 0) text.Append(Plays.Left(model, others));
        foreach (var (name, why) in left) text.Append($"{owner.Name}:{name} {why}: left as it is\n");
        return new Answer { Text = text.ToString().TrimEnd() };
    }

    // Whether it goes round: as its file says, and as it moves (ClipCycles).
    private static string Round(Studio studio, Model model, string name, Args args)
    {
        var take = Clips.Find(studio, model, name, args.From, out _);
        var bones = RigMath.ReadBones(Clips.BonesOf(model));
        var frames = (int)MathF.Round(take.Last) + 1;
        var measure = ClipCycles.Measure(bones, new GameClip(bones, take.Reference.Path), frames);
        var says = take.File.Loop switch
        {
            true => measure.Seam > 0.02 * measure.Height ? FormattableString.Invariant($"loops, though its end is {measure.SeamCm:0.#} cm off its start: check {studio.Game.Again(model.File, model.Name)}:{name}") : "loops",
            false => "plays once",
            _ => measure.Cyclic ? $"does not say it, but goes round as it moves: clip {model.Name}:{name} do=\"loop on\"" : "plays once",
        };
        return FormattableString.Invariant($"{name}: {take.Clip.Duration:0.00} s, {frames - 1} frames, {says}\n");
    }

    // ---- one ----

    private static Answer One(Studio studio, Model model, string name, string source, Args args, bool few = false)
    {
        // What he holds is there for the steps, `hand_l on sword`, and in the pictures; the clip's file knows nothing of it.
        var holds = Held.Of(studio.Game, model, name, args);
        model = Held.In(studio, model, holds, args.From);
        var draft = studio.Drafts.Of(FileOf(model, name));
        var steps = args.Lines("do");
        var fit = args.Text("fit") ?? "";
        var undo = args.Text("undo") ?? "";
        var text = new StringBuilder();
        Action? keep = null;
        if (undo.Length > 0)
        {
            var was = draft.Last >= 0 ? draft.Now : "";
            if (few && !draft.Undoable(undo)) return new Answer { Text = $"{model.Name}:{name}: nothing to undo" };
            var goesOn = steps.Length > 0 || source.Length > 0;
            if (goesOn) keep = draft.Keep();
            text.Append(draft.TakeBack(undo, $"{model.Name}:{name}")).Append('\n');
            if (steps.Length == 0 && source.Length == 0)
            {
                var now = draft.Last >= 0 ? draft.Now : File.Exists(draft.Path) ? File.ReadAllText(draft.Path) : "";
                if (few) return new Answer { Text = text.ToString().TrimEnd() };
                if (now.Length == 0) return new Answer { Text = text.Append("so there is no such clip").ToString() };
                var back = Motion(studio, model, name, now, args);
                var then = was.Length > 0 ? Motion(studio, model, name, was, args) : back;
                return Told(studio, args, text, model, then, [(name, draft, back, time => Moments.InStep(back.Course, then.Course, time), false)]);
            }
        }
        if (args.Text("words") is { Length: > 0 } words)
        {
            if (few) throw new ArtException("words: one clip at a time");
            if (!words.EndsWith(".pose", StringComparison.OrdinalIgnoreCase)) words += ".pose";
            var file = Path.GetFullPath(Path.Combine(args.From, words));
            if (File.Exists(file)) throw new ArtException($"{file} is there already: another name, or take it away first");
            var (_, its) = Make(studio, model, name, source, fit, steps, args.From, TextOf(draft), FileText(draft), out _)[0];
            var (lines, about) = its.Words(fps => Rest(studio, model, fps), words);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, lines);
            return new Answer { Text = text.Append($"{file}: {about}").ToString() };
        }
        if (steps.Length == 0 && source.Length == 0) throw new ArtException("clip needs `from`, the clip it is made of, or `do`, its steps: do=\"cut 12..40; loop\"");

        if (draft.Last >= 0) foreach (var line in Follow(studio, draft)) text.Append(line).Append('\n');
        (string Name, ClipWork Work)[] made;
        Motion before;
        try { made = Make(studio, model, name, source, fit, steps, args.From, TextOf(draft), FileText(draft), out before); }
        catch (ArtException e)
        {
            keep?.Invoke();
            draft.Failed(Called(source, steps), keep != null);
            throw new ArtException($"{e.Message}\n{(keep == null ? "Nothing is changed, so there is nothing to undo." : "Nothing is taken back either: give undo= again with the steps put right.")}");
        }
        // Every one of them is there and can be played before any is kept.
        var all = made.Select(m => (m.Name, m.Work, Draft: studio.Drafts.Of(FileOf(model, m.Name)), Text: m.Work.Write(m.Name))).ToArray();
        var after = all.Select(m => (m.Name, m.Draft, Motion: Motion(studio, model, m.Name, m.Text, args), (Func<float, float>)m.Work.Back, m.Work.Turned)).ToArray();
        foreach (var (part, _, its, _) in all)
            if (part != name && FileText(its).Length > 0 && !Parsed(FileText(its), part).Edits.IsEmpty) throw new ArtException($"{model.Name}:{part} is there already, with keys edited by hand: give the part another name");
        foreach (var (part, _, its, now) in all)
        {
            if (part != name || its.Last < 0) Follow(studio, its);
            var recipe = new JsonObject
            {
                ["mesh"] = model.File, ["name"] = part, ["folder"] = args.From, ["part"] = made.Length > 1 || part != name,
                ["from"] = source.Length > 0 || part == name ? source : name, ["fit"] = fit, ["held"] = holds, ["do"] = new JsonArray([.. steps.Select(s => (JsonNode)s)]),
            };
            its.Push(now, Called(source, steps), recipe);
        }
        for (var i = 0; i < made.Length; i++) foreach (var (time, seam) in made[i].Work.Seams) after[i].Motion.Course.Picks.Add(new Pick(time, seam, 200f));
        foreach (var (part, work) in made) text.Append($"{model.Name}:{part}: {string.Join("; ", work.Said.DefaultIfEmpty("as it was"))}\n");
        if (few) return new Answer { Text = Broken(studio, text, model, before, after).ToString().TrimEnd() };
        (Image<Rgba32> Picture, string Words)? beside = args.Flag("source") ? Clips.Beside(before.Take) : null;
        if (beside != null) text.Append($"held against its own skeleton: {beside.Value.Words}\n");
        var answer = Told(studio, args, text, model, before, after);
        if (beside == null) return answer;
        using (beside.Value.Picture) answer.Pictures.Add(studio.Save(beside.Value.Picture, $"{model.Name}_{name}_source", new Args([], args.From)));
        return answer;
    }

    // What each of them newly broke.
    private static StringBuilder Broken(Studio studio, StringBuilder text, Model model, Motion before, (string Name, Draft Draft, Motion Motion, Func<float, float> Back, bool Mirrored)[] after)
    {
        foreach (var (name, _, motion, back, mirrored) in after)
        {
            var (fresh, _) = ClipFaults.Since(studio.Game, motion, before, back, mirrored);
            foreach (var fault in fresh.Take(3)) text.Append($"  newly broken: {fault.What}, {ClipFaults.When(motion, fault)}\n");
            if (fresh.Count > 3) text.Append($"  and {fresh.Count - 3} more: check {studio.Game.Again(model.File, model.Name)}:{name}\n");
        }
        return text;
    }

    private static string[] Called(string source, string[] steps) => source.Length > 0 ? [$"from={source}", .. steps] : steps;

    private static Motion Motion(Studio studio, Model model, string name, string text, Args args) =>
        new(studio.Game, model, model.Take(new MeshClipRef { Name = name, Path = studio.Kept(name, text) }), name) { Props = true, Close = args.Text("close") is { Length: > 0 } close ? new Choice(model.Whole, close) : null };

    // What it is now: the draft, else the file; empty when there is neither.
    private static string TextOf(Draft draft) => draft.Unsaved ?? FileText(draft);
    private static string FileText(Draft draft) => File.Exists(draft.Path) ? File.ReadAllText(draft.Path) : "";

    // As he stands, for one frame.
    private static Take Rest(Studio studio, Model model, float fps) =>
        model.Take(new MeshClipRef { Name = "rest", Path = studio.Kept("rest", FormattableString.Invariant($"version 1\nanim fps={fps} end=0\n")) });

    // The .anim a clip of this mesh is, or would be.
    public static string FileOf(Model model, string name)
    {
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones, so no clips");
        if (model.Listed(name) is { } listed)
        {
            var parent = Path.GetFileNameWithoutExtension(model.Source.Parent ?? "");
            if (listed.Base != null) throw new ArtException($"{model.Name}:{name} lies over {parent}'s clip and has only edits: change {parent}:{listed.Base.Name}, or make one of its own under another name with from={name}");
            if (model.Source.Parent != null && !listed.Own) throw new ArtException($"{model.Name}:{name} is {parent}'s clip: change {parent}:{name}, or make one of its own under another name with from={name}");
            return Path.GetFullPath(model.Source.ClipPath(listed));
        }
        if (name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.')) || Clips.IsFile(name)) throw new ArtException($"`{name}` is no name for a clip: letters, digits, _ and -");
        // Where most of its own lie, else in the folder called after it.
        var own = model.Source.Clips.Where(c => c.Base == null && (model.Source.Parent == null || c.Own)).Select(c => Path.GetDirectoryName(Path.GetFullPath(model.Source.ClipPath(c)))!).GroupBy(f => f, StringComparer.OrdinalIgnoreCase).MaxBy(g => g.Count())?.Key;
        return own != null ? Path.Combine(own, name + AnimFile.Extension) : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(model.File))!, model.Source.LayerPath(name)));
    }

    // The steps done on a clip: itself, one or, split, several. text: what it is now; file: what its file has,
    // whose edits stay when another clip takes its place. before: what they began with, on this mesh.
    private static (string Name, ClipWork Work)[] Make(Studio studio, Model model, string name, string source, string fit, string[] steps, string from, string text, string file, out Motion before)
    {
        Take take;
        var note = "";
        if (source.Length > 0)
        {
            // `rest`: as he stands at rest, as long as what a pose does in it.
            take = source == "rest" && model.Listed(source) == null ? Rest(studio, model, 30f)
                : Clips.Find(studio, model, source, from, out note, fit: fit);
            if (fit.Length > 0 && !note.Contains("another skeleton", StringComparison.Ordinal)) throw new ArtException($"fit says how another skeleton's clip is put on; `{source}` rests as `{model.Name}` does and is played as it is");
        }
        else if (fit.Length > 0) throw new ArtException("fit says how the clip of `from` is put on, and there is no `from`");
        else if (text.Length > 0) take = model.Take(new MeshClipRef { Name = name, Path = studio.Kept(name, text) });
        else throw new ArtException($"`{model.Name}` has no clip `{name}` yet: from=<clip> says what it is made of; it has {(model.Clips.Any() ? Look.Few([.. model.Clips], 60) : "none")}");
        before = new Motion(studio.Game, model, take, source.Length > 0 ? source : name);
        // An older version of itself comes with the edits it had; another clip is made its own.
        var other = source.Length > 0 && !source.Split('@')[0].Equals(name, StringComparison.OrdinalIgnoreCase);
        var work = new ClipWork(studio, model, take, from, bake: other);
        if (source.Length > 0) work.Said.Insert(0, $"from {source}{(note.Length > 0 ? $", {note}" : "")}");
        for (var i = 0; i < steps.Length; i++)
            try
            {
                if (work.Do(steps[i]) is not { } parts) continue;
                if (i < steps.Length - 1) throw new ArtException("split comes last: each part is then a clip of its own, with steps of its own");
                if (parts.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() < parts.Count) throw new ArtException("split: two parts have one name");
                return [.. parts];
            }
            catch (ArtException e) { throw new ArtException($"step {i + 1}: {e.Message}{(steps.Length > 1 ? "\nNone of the steps is done." : "")}"); }
        if (other && file.Length > 0) work.Put(Parsed(file, name));
        return [(name, work)];
    }

    private static AnimFile Parsed(string text, string name)
    {
        try { return AnimFile.Parse(text, name); }
        catch (KdlException e) { throw new ArtException(e.Message); }
    }

    // ---- the draft and its file ----

    // Takes up the file as it is now; when somebody wrote it, the steps not saved yet are done again on it.
    private static List<string> Follow(Studio studio, Draft draft) => draft.Follow((text, file, recipe) =>
    {
        var model = studio.Model((string)recipe["mesh"]!, studio.Game.Root);
        var name = (string)recipe["name"]!;
        model = Held.In(studio, model, (string?)recipe["held"] ?? "", (string)recipe["folder"]!);
        if ((bool)recipe["part"]!) throw new ArtException("it is a part of another clip: split that one again");
        var made = Make(studio, model, name, (string)recipe["from"]!, (string?)recipe["fit"] ?? "", [.. recipe["do"]!.AsArray().Select(s => (string)s!)], (string)recipe["folder"]!, text, file, out _);
        return made[0].Work.Write(name);
    });

    // Writes it, and lists it in its mesh.
    public static string Save(Studio studio, Draft draft)
    {
        var called = Called(draft);
        var said = Follow(studio, draft);
        if (draft.Unsaved == null) return $"{called}: nothing to save\n";
        var recipe = draft.Recipe;
        Directory.CreateDirectory(Path.GetDirectoryName(draft.Path)!);
        draft.Save();
        studio.Drafts.Saved(draft.Path);
        var text = $"{called} saved to {studio.Game.Short(draft.Path)}{string.Concat(said.Select(s => "; " + s))}";
        if (recipe != null && (string)recipe["mesh"]! is var mesh && File.Exists(mesh) && List(mesh, (string)recipe["name"]!, draft.Path))
        {
            studio.Drafts.Saved(mesh);
            text += $", and listed in {Path.GetFileName(mesh)}";
        }
        // Whose it is, is known of one that was made here.
        if (recipe != null && File.Exists((string)recipe["mesh"]!)) text += "\n" + Ready.StandsClip(studio, (string)recipe["mesh"]!, (string)recipe["name"]!, draft.Path);
        return text + "\n";
    }

    // Puts a clip into the mesh's `clips`; false when it is there.
    private static bool List(string mesh, string name, string path)
    {
        var text = File.ReadAllText(mesh);
        MeshFile file;
        try { file = MeshFile.Parse(text, mesh); }
        catch (Exception e) when (e is KdlException or InvalidDataException) { throw new ArtException($"the clip is saved, but not listed: {e.Message}"); }
        var clips = file.Parent != null ? file.OwnClips : file.Clips;
        if (clips.Exists(c => !c.Hidden && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) return false;
        var relative = Path.GetRelativePath(Path.GetDirectoryName(mesh)!, path).Replace('\\', '/');
        // A line more: every other one stays as it is.
        var windows = text.Contains("\r\n", StringComparison.Ordinal);
        text = text.Replace("\r\n", "\n");
        text = clips.Count > 0 || file.Bones.Count > 0 ? RigMath.SetClip(text, name, relative) : MeshFile.WithClipsText(text, [.. clips, new MeshClipRef { Name = name, Path = relative }], mesh);
        var temporary = mesh + ".art-tmp";
        try
        {
            File.WriteAllText(temporary, windows ? text.Replace("\n", "\r\n") : text);
            File.Move(temporary, mesh, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return true;
    }

    // ---- the answer ----

    private static Answer Told(Studio studio, Args args, StringBuilder text, Model model, Motion before, (string Name, Draft Draft, Motion Motion, Func<float, float> Back, bool Mirrored)[] after)
    {
        var several = after.Length > 1;
        var words = new List<string>();
        foreach (var (name, _, motion, back, mirrored) in after)
        {
            var called = several ? name + ": " : "";
            words.Add($"{called}{MotionWords.Line(motion, before)} (in brackets: before)");
            text.Append($"{called}{Look.Describe(motion)}\n{words[^1]}\n");
            var (fresh, kept) = ClipFaults.Since(studio.Game, motion, before, back, mirrored);
            foreach (var fault in fresh.Take(5)) text.Append($"newly broken: {called}{fault.What}, {ClipFaults.When(motion, fault)}\n");
            if (fresh.Count > 5) text.Append($"and {fresh.Count - 5} more\n");
            if (kept.Count > 0) text.Append($"was so before: {called}{string.Join("; ", kept.Take(4).Select(f => $"{f.What}, {ClipFaults.When(motion, f)}"))}{(kept.Count > 4 ? $" and {kept.Count - 4} more" : "")}\n");
            if (fresh.Count + kept.Count == 0) text.Append($"{called}nothing broken\n");
            text.Append($"not known{(several ? $" of {name}" : "")}: {(ClipFaults.FeetAreTheGames(studio.Game, motion) ? "whether the feet slide or sink, which the game puts on the ground itself; " : motion.Feet.Length == 0 ? "whether the feet slide: it has none that are called so; " : "")}whether a limb goes through another (check {studio.Game.Again(model.File, model.Name)}:{name})\n");
        }
        if (args.Flag("save")) foreach (var (_, draft, _, _, _) in after) text.Append(Save(studio, draft));
        else if (after.Where(a => a.Draft.Unsaved != null).Select(a => $"{studio.Game.Again(model.File, model.Name)}:{a.Name}").ToArray() is { Length: > 0 } drafts) text.Append($"a draft, not in its file yet: save {string.Join(' ', drafts)}");
        else text.Append("as its file has it");
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (args.Has("picture") && !args.Flag("picture")) return answer;

        var shown = after.Take(3).Select(a => (a.Name, a.Motion, a.Back, Picks: Stage.Frames(a.Motion, args) ?? a.Motion.Choose(6))).ToArray();
        // What was there before at the same moments of it; of a clip cut into several, as a whole.
        var picks = several ? before.Choose(6) : before.Trace([.. shown[0].Picks.Select(p => p with { Time = Math.Clamp(shown[0].Back(p.Time), 0f, before.Course.Length) })]);
        // From rest there is one still picture before it, and that says nothing beside a motion.
        var had = before.Course.Length > 0f;
        var stage = new Stage
        {
            Lanes = [.. had ? new[] { Stage.LaneOf(before, "before", picks) } : [], .. shown.Select(s => Stage.LaneOf(s.Motion, several ? s.Name : "after", s.Picks))],
            Views = Look.ViewsOf(args), Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 760), Below = Timeline.HighOf([.. had ? new[] { before.Course } : [], .. shown.Select(s => s.Motion.Course)], words),
        };
        studio.Sheet(answer, stage.Rows(), $"{model.Name}_{after[0].Name}_clip", args,
            width => Timeline.Draw([.. had ? new[] { ("before", before.Course, Look.Times(picks)) } : [], .. shown.Select(s => (several ? s.Name : "after", s.Motion.Course, Look.Times(s.Picks)))], width, words));
        if (after.Length > shown.Length) answer.Text += $"\nnot in the picture: {string.Join(", ", after.Skip(shown.Length).Select(a => a.Name))} (look {studio.Game.Again(model.File, model.Name)} clip=...)";
        return answer;
    }
}
