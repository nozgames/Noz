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

using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;
using AnimFile = NoZ.Editor.Graphics3D.AnimFile;

namespace NoZ.Art;

public static class ClipCall
{
    public static readonly Call Call = new("clip",
        "Makes or changes a mesh's clip by steps, all or none, and answers with before and after in pictures, its numbers and what it newly broke (a jump at the seam, a pop, a foot that slides). `from` brings another clip in: the library's, a file's, another mesh's, put onto this one. It is a draft until `save` (or save=true), shown by look and compare under its name. The user's own edits on a clip stay and move along. "
        + "Steps: " + ClipWork.About + ".",
        [
            new("clip", ParamKind.Text, "`zebra:run`, the mesh and the clip's name; a new name makes a new clip, which `save` lists in the mesh", Main: true, Needed: true),
            new("from", ParamKind.Text, "the clip it is made from, any that `look` takes: run/sprint.fbx of the library, a file, `run`, `lion:run`. Default: itself"),
            new("do", ParamKind.List, "the steps in their order, one a string (or with `;` between them): \"cut 12..40\", \"loop\""),
            new("undo", ParamKind.Text, "before the steps, take back this many clip calls (1), or `all`"),
            new("save", ParamKind.Flag, "write it to its file at once, and list it in the mesh"),
            new("picture", ParamKind.Flag, "false: words only"),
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
        var draft = studio.Drafts.Of(FileOf(model, name));
        var steps = args.Lines("do");
        var source = args.Text("from") ?? "";
        var undo = args.Text("undo") ?? "";
        var text = new StringBuilder();
        if (undo.Length > 0)
        {
            if (undo != "all" && !(int.TryParse(undo, out var n) && n > 0)) throw new ArtException($"undo: `{undo}` is a number of calls or `all`");
            var was = draft.Last >= 0 ? draft.Now : "";
            var undone = undo == "all" ? draft.Unsaved != null ? -1 : 0 : draft.Last < 0 ? 0 : draft.Undo(int.Parse(undo));
            if (undone == 0) throw new ArtException($"{model.Name}:{name}: nothing to undo");
            if (undone < 0) draft.Drop();
            text.Append(undone < 0 ? $"{model.Name}:{name} is as its file has it\n" : $"{model.Name}:{name}: {undone} call{(undone > 1 ? "s" : "")} taken back\n");
            if (steps.Length == 0 && source.Length == 0)
            {
                var now = draft.Last >= 0 ? draft.Now : File.Exists(draft.Path) ? File.ReadAllText(draft.Path) : "";
                if (now.Length == 0) return new Answer { Text = text.Append("so there is no such clip").ToString() };
                var back = Motion(studio, model, name, now, args);
                var then = was.Length > 0 ? Motion(studio, model, name, was, args) : back;
                return Told(studio, args, text, model, then, [(name, draft, back, time => Moments.InStep(back.Course, then.Course, time))]);
            }
        }
        if (steps.Length == 0 && source.Length == 0) throw new ArtException("clip needs `from`, the clip it is made of, or `do`, its steps: do=\"cut 12..40; loop\"");

        if (draft.Last >= 0) foreach (var line in Follow(studio, draft)) text.Append(line).Append('\n');
        var made = Make(studio, model, name, source, steps, args.From, TextOf(draft), FileText(draft), out var before);
        // Every one of them is there and can be played before any is kept.
        var all = made.Select(m => (m.Name, m.Work, Draft: studio.Drafts.Of(FileOf(model, m.Name)), Text: m.Work.Write(m.Name))).ToArray();
        var after = all.Select(m => (m.Name, m.Draft, Motion: Motion(studio, model, m.Name, m.Text, args), (Func<float, float>)m.Work.Back)).ToArray();
        foreach (var (part, _, its, _) in all)
            if (part != name && FileText(its).Length > 0 && !Parsed(FileText(its), part).Edits.IsEmpty) throw new ArtException($"{model.Name}:{part} is there already, with keys edited by hand: give the part another name");
        foreach (var (part, _, its, now) in all)
        {
            if (part != name || its.Last < 0) Follow(studio, its);
            var recipe = new JsonObject
            {
                ["mesh"] = model.File, ["name"] = part, ["folder"] = args.From, ["part"] = made.Length > 1 || part != name,
                ["from"] = source.Length > 0 || part == name ? source : name, ["do"] = new JsonArray([.. steps.Select(s => (JsonNode)s)]),
            };
            its.Push(now, recipe);
        }
        for (var i = 0; i < made.Length; i++) foreach (var (time, seam) in made[i].Work.Seams) after[i].Motion.Course.Picks.Add(new Pick(time, seam, 200f));
        foreach (var (part, work) in made) text.Append($"{model.Name}:{part}: {string.Join("; ", work.Said.DefaultIfEmpty("as it was"))}\n");
        return Told(studio, args, text, model, before, after);
    }

    private static Motion Motion(Studio studio, Model model, string name, string text, Args args) =>
        new(model, model.Take(new MeshClipRef { Name = name, Path = studio.Kept(name, text) }), name) { Props = true, Close = args.Text("close") is { Length: > 0 } close ? new Choice(model.Whole, close) : null };

    // What it is now: the draft, else the file; empty when there is neither.
    private static string TextOf(Draft draft) => draft.Unsaved ?? FileText(draft);
    private static string FileText(Draft draft) => File.Exists(draft.Path) ? File.ReadAllText(draft.Path) : "";

    // The .anim a clip of this mesh is, or would be.
    public static string FileOf(Model model, string name)
    {
        if (!model.Rigged) throw new ArtException($"`{model.Name}` has no bones, so no clips");
        if (model.Source.IsKit) throw new ArtException($"`{model.Name}` is a kit: its clips are those of {Path.GetFileNameWithoutExtension(model.Source.Parent)}");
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
    private static (string Name, ClipWork Work)[] Make(Studio studio, Model model, string name, string source, string[] steps, string from, string text, string file, out Motion before)
    {
        Take take;
        var note = "";
        if (source.Length > 0)
        {
            take = Clips.Find(studio, model, source, from, out note);
        }
        else if (text.Length > 0) take = model.Take(new MeshClipRef { Name = name, Path = studio.Kept(name, text) });
        else throw new ArtException($"`{model.Name}` has no clip `{name}` yet: from=<clip> says what it is made of; it has {(model.Clips.Any() ? Look.Few([.. model.Clips], 60) : "none")}");
        before = new Motion(model, take, source.Length > 0 ? source : name);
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
        if (other && file.Length > 0) work.Put(Parsed(file, name).Edits);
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
        if ((bool)recipe["part"]!) throw new ArtException("it is a part of another clip: split that one again");
        var made = Make(studio, model, name, (string)recipe["from"]!, [.. recipe["do"]!.AsArray().Select(s => (string)s!)], (string)recipe["folder"]!, text, file, out _);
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

    private static Answer Told(Studio studio, Args args, StringBuilder text, Model model, Motion before, (string Name, Draft Draft, Motion Motion, Func<float, float> Back)[] after)
    {
        var several = after.Length > 1;
        var words = new List<string>();
        foreach (var (name, _, motion, _) in after)
        {
            var called = several ? name + ": " : "";
            words.Add($"{called}{MotionWords.Line(motion, before)} (in brackets: before)");
            text.Append($"{called}{Look.Describe(motion)}\n{words[^1]}\n");
            var (was, now) = (Broken(before), Broken(motion));
            var fresh = now.Where(f => !was.Exists(w => w.Kind == f.Kind && w.Joint == f.Joint && f.Much < w.Much * 1.3f)).ToArray();
            foreach (var fault in fresh.Take(5)) text.Append($"newly broken: {called}{fault.What}\n");
            if (fresh.Length > 5) text.Append($"and {fresh.Length - 5} more\n");
            var kept = now.Except(fresh).ToArray();
            if (kept.Length > 0) text.Append($"was so before: {called}{string.Join("; ", kept.Take(4).Select(f => f.What))}{(kept.Length > 4 ? $" and {kept.Length - 4} more" : "")}\n");
            if (now.Count == 0) text.Append($"{called}no jump at the seam, no pop{(motion.Feet.Length > 0 ? " and no sliding foot" : "")} measured{(motion.Feet.Length > 0 ? "" : "; it has no feet to measure")}\n");
        }
        if (args.Flag("save")) foreach (var (_, draft, _, _) in after) text.Append(Save(studio, draft));
        else if (after.Where(a => a.Draft.Unsaved != null).Select(a => $"{model.Name}:{a.Name}").ToArray() is { Length: > 0 } drafts) text.Append($"a draft, not in its file yet: save {string.Join(' ', drafts)}");
        else text.Append("as its file has it");
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (args.Has("picture") && !args.Flag("picture")) return answer;

        var shown = after.Take(3).Select(a => (a.Name, a.Motion, a.Back, Picks: Stage.Frames(a.Motion, args) ?? a.Motion.Choose(6))).ToArray();
        // What was there before at the same moments of it; of a clip cut into several, as a whole.
        var picks = several ? before.Choose(6) : before.Trace([.. shown[0].Picks.Select(p => p with { Time = Math.Clamp(shown[0].Back(p.Time), 0f, before.Course.Length) })]);
        var stage = new Stage
        {
            Lanes = [Stage.LaneOf(before, "before", picks), .. shown.Select(s => Stage.LaneOf(s.Motion, several ? s.Name : "after", s.Picks))],
            Views = Look.ViewsOf(args), Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 760), Below = Timeline.HighOf([before.Course, .. shown.Select(s => s.Motion.Course)], words),
        };
        studio.Sheet(answer, stage.Rows(), $"{model.Name}_{after[0].Name}_clip", args,
            width => Timeline.Draw([("before", before.Course, Look.Times(picks)), .. shown.Select(s => (several ? s.Name : "after", s.Motion.Course, Look.Times(s.Picks)))], width, words));
        if (after.Length > shown.Length) answer.Text += $"\nnot in the picture: {string.Join(", ", after.Skip(shown.Length).Select(a => a.Name))} (look {model.Name} clip=...)";
        return answer;
    }

    private sealed record Fault(string Kind, string Joint, float Much, string What);

    // What a step can break: the loop's seam, a joint that turns at once, a foot that slides.
    private static List<Fault> Broken(Motion motion)
    {
        var faults = new List<Fault>();
        if (motion.Seam is { } seam) faults.Add(new Fault("seam", "", 1f, $"the loop does not close: {seam}"));
        foreach (var foot in motion.Feet)
            if (foot.Stands.MaxBy(s => s.Slide) is { } worst && worst.Slide > NoZ.Art.Motion.SlideFault)
                faults.Add(new Fault("slide", foot.Name, worst.Slide, FormattableString.Invariant($"the {foot.Name} slides {worst.Slide * 100f:0} cm while it stands, frames {motion.Course.Call(worst.From)} to {motion.Course.Call(worst.To)}")));
        faults.AddRange(Pops(motion).Select(p => new Fault("pop", p.Joint, p.Turn, FormattableString.Invariant($"{p.Joint} pops: {p.Turn:0} degrees within a frame, at {motion.Course.Call(p.Time)}"))));
        return faults;
    }

    // A joint that turns much further in one frame than in those before and after it: each joint's worst.
    private static IEnumerable<(string Joint, float Turn, float Time)> Pops(Motion motion)
    {
        const float Least = 14f, Times = 3.5f;          // degrees; the frames beside it
        var (mesh, count) = (motion.Take.Mesh, motion.Count);
        if (count < 4) yield break;
        var poses = new JointPose[count][];
        var offsets = new JointPose[mesh.JointCount];
        for (var f = 0; f < count; f++) motion.Take.Sample(f * motion.Step, poses[f] = new JointPose[mesh.JointCount], offsets);
        var turns = new float[count - 1];
        for (var j = 0; j < mesh.JointCount; j++)
        {
            for (var f = 0; f < turns.Length; f++)
                turns[f] = 2f * MathF.Acos(MathF.Min(MathF.Abs(Quaternion(f).W), 1f)) * (180f / MathF.PI);
            System.Numerics.Quaternion Quaternion(int f) => System.Numerics.Quaternion.Conjugate(poses[f][j].Rotation) * poses[f + 1][j].Rotation;
            float Beside(int f) => motion.Course.Loop ? turns[(f + turns.Length) % turns.Length] : f >= 0 && f < turns.Length ? turns[f] : 0f;
            var (most, at) = (0f, -1);
            for (var f = 0; f < turns.Length; f++)
                if (turns[f] > Least && turns[f] > most && turns[f] > Times * MathF.Max(Beside(f - 1), Beside(f + 1))) (most, at) = (turns[f], f);
            if (at >= 0) yield return (mesh.JointNames[j][(mesh.JointNames[j].LastIndexOf(':') + 1)..], most, (at + 1) * motion.Step);
        }
    }
}
