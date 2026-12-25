//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  edit, save, import: the mesh changed by steps (Steps) as a draft (Drafts) that every other call
//  shows, written to its file when it is right, and imported once when all is done.
//

using System.Diagnostics;
using System.Text;
using NoZ.Editor;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Edit
{
    public static readonly Call Call = new("edit",
        "Changes a mesh by steps, all or none, and answers with what changed, what that broke and a picture before and after. It is a draft until `save` (or save=true): look, check and compare show the draft, the file and the game don't have it. "
        + "Steps: move <what> by=x,y,z|by=n (outward)|to=x,y,z [soft=radius]; rotate <what> by=degrees x,y,z [about=x,y,z]; scale <what> by=n|x,y,z [about=]; extrude <faces> by=n; colour <faces> gradient=name tone=0..1 (+0.1 is lighter, mean, match: with gradient=, as bright as it was); delete, flip, fill <faces> (closes the hole they border; one nobody sees whose edge would draw a line on another surface stays open and is told, buried=on closes it too); thicken <faces> by=0.01 (a sheet gets a back so far behind it and walls at its open edges; by=-0.01 grows forward) [gradient= tone=] (the back's); "
        + "quads <faces|all> (their triangles become quads in rows that run on, where it can't be seen; the picture shows the edges) [bend=20 (degrees between the two, though it shows)] [flat=0.001 (points may move so far onto the plane)] [rows=keep|all] [polygons=on]; thin <island|faces> (rows of quads out of it where neither the shape nor a joint in its clips needs them; for whoever asked for fewer, never of itself) [border=on (the border's points go too, on both sides)] [to=120 (faces left)] [within=0.002] [rows=along|across]; cut <faces> across=x at=0.1, or along a line drawn in a view: line=x,y,z:x,y,z:x,y,z [view=front|40/10] (ending where it began it cuts a piece out; through=on also what is turned away), its two sides are then side:<line>@front and inside:<line>@front; straight <faces> corners=x,y,z:x,y,z [view=] (their border between these places laid straight, on the surface); mirror <faces> [across=x] [replace=on]; weld <what> [within=0.0005] [weights=mean|first|<a part or gradient>] (vertices at one place, or as near); join <faces of a piece> to <faces> [within=] [moves=first|to|both] [weights=mean|first|to] [seam=sharp|soft] (an ear to a head: the piece's open edge onto the other's edges, whatever the number of vertices; what lies under it goes; says who moved and what is still open); bridge <faces> to <faces> [name=] [gradient= tone=] [both=on] (a band between their two open edges, whatever their numbers of corners: a head on a neck); shade <faces> smooth=on|off|angle; sharp <faces> (marks their rim), soften <faces>; part <faces> to=name; corners [on=Bone] [both=on] name=x,y,z name=x,y,z ... then planes [both=on] [part=] name=corner,corner,corner:gradient/tone ... (a form out of named corners, all in one call; the same names again move them; guide: A form out of corners); tube along=x,y,z:x,y,z|along=LeftArm,LeftForeArm rows=0.1x0.08,0.09,0 (width x depth at each) to=name gradient= [sides=6] [tone=] [ends=open|closed|start|end] [on=Bone] [turn=degrees] [part=] [both=on] (a sleeve, a lock, a horn, with sides=4 a box); cloth <faces> off=0.015 [edge=0.008] to=name [gradient=] [tone=] [lining=dark/0.2] [part=] [both=on] (a garment off the skin, with the skin's weights and planes, the part `name`); plane <faces> to=name [gradient=] [tone=0.6|+0.1|mean] (names them as one plane: its border sharp, no mark inside, one colour; without to=: closes their planes' borders again), or by=island [to=name] [tone=mean] (every island of light a plane of its own), or like=<mesh> [within=0.001] [tone=keep] (the planes of another mesh where it has the same faces, also moved or turned); add <corner> <corner> <corner>.. [gradient= tone= part=] [turn=keep] [diagonal=1-3|2-4] (x,y,z or v12, in order round it: it turns by itself to face as its neighbours do, and a bent one says which diagonal it is cut by; both=on makes its twin); set island_normals=1 smooth_angle=30 shading=own; bone name on=Head at=x,y,z to=x,y,z [both=on] (a bone of its own for what swings; the same name again moves it); weights <what> smooth=n (toward their neighbours, n times)|mirror=on (as their twins on the other side)|from=mesh (as an approved one is weighted there)|like=<faces of this mesh> (a lining as its cloth; + between words)|fade=Head,Swing_Lock [over=0.05] (from a bone onto the next)|to=Head or to=Head:0.7,LeftEar:0.3 [share=0..1]: its answer shows the pose of its clips where that is seen most. "
        + "<what> is as in look's `close`, bone:Spine not:bone:LeftArm,Neck too; `points` before places picks vertices, corner:brow_in a named one; `last` is what the step before left; look numbers=true shows the numbers for v12, faces:12 and vertices:3,7; both=on also does the other side of its middle.",
        [
            new("mesh", ParamKind.Text, "the mesh, by name or file; several by the same steps, all or none: `zebra,lion` or `zebra_*`", Main: true, Needed: true),
            new("do", ParamKind.List, "the steps in their order, one a string (or with `;` between them): \"extrude lid by=0.02\", \"scale last by=0.9\""),
            new("also", ParamKind.List, "meshes made out of this one that keep what is their own: the other faces of a head, `okapi_*`. What the steps did here is carried to them, each keeps its look; `undo` with it takes back theirs too"),
            new("undo", ParamKind.Text, "before the steps, take back this many edit calls (1), or `all`: it names their steps; after a call that failed it takes nothing back and says so"),
            new("save", ParamKind.Flag, "write it to its file at once"),
            new("picture", ParamKind.Flag, "false: words only"),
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
            new("mesh", ParamKind.List, "which, by name or file, or `zebra:run` for a clip (default: every draft)", Main: true),
            new("import", ParamKind.Flag, "import afterwards"),
        ], Save);

    public static readonly Call ImportCall = new("import",
        "Imports the game's changed sources, once, when all the work is done: until then the game doesn't have it. Says what was imported and every warning and error about it.",
        [], Import);

    private static Answer Run(Studio studio, Args args)
    {
        var which = args.Text("mesh")!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (args.List("also") is { Length: > 0 } also) return which.Length == 1 && !which[0].Contains('*') ? Carried(studio, which[0], also, args) : throw new ArtException("also= goes with one mesh, the one the steps are made on");
        if (which.Length == 1 && !which[0].Contains('*')) return One(studio, which[0], args);
        var names = which.SelectMany(w => w.Contains('*') ? Fitting(studio, w) : [w]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (args.Has("out") && args.Has("close") && names.Length > 6) throw new ArtException("one picture shows six meshes at most");

        // All or none, what was taken back too; a failed call is every one's, so that `undo` takes no good one of any.
        var drafts = names.Select(n => studio.Drafts.Of(studio.Split(n, args.From).Path)).ToArray();
        var back = drafts.Select(d => d.Keep()).ToArray();
        var (text, shown, at) = (new StringBuilder(), new List<(Model, Model, Difference)>(), 0);
        try
        {
            for (; at < names.Length; at++) text.Append(One(studio, names[at], args.With("save", "false"), shown).Text).Append("\n\n");
        }
        catch (ArtException e)
        {
            var failed = drafts[at].HasFailed;
            foreach (var put in back) put();
            if (failed) foreach (var draft in drafts) draft.Failed(args.Lines("do"));
            throw new ArtException($"{Path.GetFileNameWithoutExtension(names[at])}: {e.Message}{(names.Length > 1 ? "\nNone of the meshes is changed." : "")}");
        }
        if (args.Flag("save")) foreach (var draft in drafts) text.Append(SaveOne(studio, draft));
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
        var others = also.SelectMany(w => w.Contains('*') ? Fitting(studio, w) : [w]).Select(n => studio.Split(n, args.From).Path).Where(p => !MeshFile.SamePath(p, path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (others.Length == 0) throw new ArtException("also= names no other mesh than the one itself");
        var (steps, undo) = (args.Lines("do"), args.Text("undo") ?? "");
        var (own, drafts) = (studio.Drafts.Of(path), others.Select(studio.Drafts.Of).ToArray());
        var way = new List<string>();
        var back = drafts.Prepend(own).Select(d => d.Keep()).ToArray();
        var (text, shown, name) = (new StringBuilder(), new List<(Model, Model, Difference)>(), Path.GetFileNameWithoutExtension(path));
        try
        {
            text.Append(One(studio, main, args.With("save", "false"), shown, way).Text).Append("\n\n");
            foreach (var draft in drafts)
            {
                name = Path.GetFileNameWithoutExtension(draft.Path);
                var said = new StringBuilder();
                Model? was = null;
                if (undo.Length > 0)
                {
                    was = draft.Undoable(undo) ? studio.Made(draft.Path, draft.Now) : null;
                    said.Append(was != null ? draft.TakeBack(undo, name, false).Said : $"{name}: nothing to undo").Append('\n');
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
            var failed = own.HasFailed;
            foreach (var put in back) put();
            if (failed) foreach (var draft in drafts.Prepend(own)) draft.Failed(steps);
            throw new ArtException($"{name}: {e.Message}\nNone of the meshes is changed.");
        }
        if (args.Flag("save")) foreach (var draft in drafts.Prepend(own)) text.Append(SaveOne(studio, draft));
        var answer = new Answer { Text = text.ToString().TrimEnd() };
        if (shown.Count > 0 && (!args.Has("picture") || args.Flag("picture")))
            studio.Sheet(answer, [.. shown.Take(6).SelectMany(s => Compare.Rows(s.Item1, s.Item2, s.Item3, args, ["front34"]))], $"{shown[0].Item2.Name}_and_{shown.Count - 1}_edit", args);
        return answer;
    }

    private static string[] Fitting(Studio studio, string pattern)
    {
        var like = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        var found = studio.Game.Meshes().Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => System.Text.RegularExpressions.Regex.IsMatch(n, like, System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        return found.Length > 0 ? found : throw new ArtException($"no mesh is called `{pattern}`");
    }

    // shown: where what is to be seen of it goes when it is one of several; null: a picture of its own.
    // way: how the mesh was before the steps and after each.
    private static Answer One(Studio studio, string which, Args args, List<(Model, Model, Difference)>? shown = null, List<string>? way = null)
    {
        var (path, revision) = studio.Split(which, args.From);
        if (revision != null) throw new ArtException("edit changes the mesh as it is now: leave @ away. `compare` shows what a revision had");
        var name = Path.GetFileNameWithoutExtension(path);
        var draft = studio.Drafts.Of(path);
        var steps = args.Lines("do");
        var undo = args.Text("undo") ?? "";
        var text = new StringBuilder();
        Action? keep = null;
        if (undo.Length > 0)
        {
            if (shown != null && !draft.Undoable(undo)) return new Answer { Text = $"{name}: nothing to undo; a clip of it: clip {name}:<clip> undo=1" };
            var was = draft.Last >= 0 ? draft.Now : null;
            if (steps.Length > 0) keep = draft.Keep();
            var (said, taken) = draft.TakeBack(undo, name, steps.Length > 0);
            text.Append(said).Append('\n');
            if (!taken) return new Answer { Text = said };
            if (steps.Length == 0)
            {
                var back = studio.Model(path, args.From);
                return Told(studio, args, text, was == null ? back : studio.Made(path, was), back, draft, shown);
            }
        }
        if (steps.Length == 0) throw new ArtException("edit needs `do`: one or more steps, as do=\"colour jacket tone=+0.1\"");

        var clashes = draft.Follow();
        foreach (var clash in clashes) text.Append($"both you and somebody else changed {clash}: yours is kept\n");
        studio.Game.Use();
        var before = studio.Made(path, draft.Now);
        MeshFile own;
        try { own = MeshFile.Parse(draft.Now, path); }
        catch (Exception e) when (e is KdlException or InvalidDataException) { throw new ArtException(e.Message); }
        if (own.FaceCount == 0 && own.Parent != null)
            throw new ArtException($"{name} has no surface of its own, it is that of {Path.GetFileNameWithoutExtension(own.Parent)}{(own.IsKit ? " and its items " + string.Join(", ", own.ItemPaths.Select(Path.GetFileNameWithoutExtension)) : "")}: edit there");

        var work = new Steps(own, studio.Game.Palette(before.Source.Palette), before.Source.Bones, other => Reference(studio, other, args.From), other => studio.Model(other, args.From).Source);
        way?.Add(draft.Now);
        for (var i = 0; i < steps.Length; i++)
            try
            {
                work.Do(steps[i]);
                if (i == steps.Length - 1) work.End();
                way?.Add(work.Mesh.Write());
            }
            catch (Exception e) when (e is ArtException or ArgumentException or InvalidOperationException)
            {
                // All or none, what was taken back for them too.
                keep?.Invoke();
                draft.Failed(steps);
                throw new ArtException($"{(work.Told ? "" : $"step {i + 1}{(e is ArtException ? "" : $" `{steps[i]}`")}: ")}{e.Message}{(steps.Length > 1 ? "\nNone of the steps is done." : "")}{(keep != null ? "\nNothing is taken back either." : "")}");
            }
        var after = work.Mesh.Write();
        var made = studio.Made(path, after);
        draft.Push(after, steps);
        text.Append($"{name}: {string.Join("; ", work.Said)}\n");
        if (work.Last.Count > 0) text.Append($"last is {Check.Listed(work.Last)}\n");
        return Told(studio, args, text, before, made, draft, shown, steps.Length == 1 ? work.Thinned : null);
    }

    private static MeshConvert.AutoRig.Rigged Reference(Studio studio, string name, string from)
    {
        try { return MeshConvert.AutoRig.Rigged.Load(studio.Game.Mesh(name, from)); }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException) { throw new ArtException(e.Message); }
    }

    // What came of it: the difference, what is newly broken, whether it is saved, the picture.
    private static Answer Told(Studio studio, Args args, StringBuilder text, Model before, Model after, Draft draft, List<(Model, Model, Difference)>? shown, (bool[] Before, string Clip, float Frame)? thinned = null)
    {
        var difference = new Difference(before, after);
        foreach (var line in difference.Lines) text.Append($"- {line}\n");
        if (!difference.Any) text.Append("- nothing is different\n");
        if (difference.Changed.Any(c => c) && !Faults.Seen(after, difference.Changed)) text.Append("! what changed is inside, out of sight: were these the faces you meant?\n");
        var cameras = Cameras.Of(studio.Game, args);
        var old = before.Whole.Drawn > 0 ? Faults.Find(before, [], Cameras.For(before, cameras)) : [];
        if (after.Whole.Drawn == 0) text.Append("! it has no face left\n");
        var broken = after.Whole.Drawn > 0 ? Check.New(before, old, after, Faults.Find(after, [], Cameras.For(after, cameras))).Where(f => f.Fault).ToArray() : [];
        for (var i = 0; i < Math.Min(broken.Length, 4); i++) text.Append($"newly broken: {Check.Describe(after, broken[i])}\n");
        if (broken.Length > 4) text.Append($"and {broken.Length - 4} more: check {after.Name}\n");

        if (thinned is { } place && after.Rigged && before.Rigged && after.Clips.Any()) text.Append(Rig.Newly(studio, before, after, place.Before, args));

        // Weights alone are not to be seen at rest.
        var wanted = !args.Has("picture") || args.Flag("picture");
        var posed = difference.Weighted > 0 && after.Rigged && before.Rigged ? Weights.Changed(before, after, args, text) : null;
        if (!wanted || difference.Shape || args.Has("view") || args.Has("close")) posed = null;

        if (args.Flag("save")) text.Append(SaveOne(studio, draft));
        else text.Append(draft.Unsaved != null ? $"a draft, not in its file yet: save {after.Name}" : "as its file has it");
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
        return $"{name} saved to {studio.Game.Short(draft.Path)}{(clashes.Count > 0 ? $"; somebody else changed the same, yours is kept: {string.Join(", ", clashes)}" : "")}\n";
    }

    private static Answer Save(Studio studio, Args args)
    {
        var names = args.List("mesh");
        var drafts = names.Length > 0 ? [.. names.SelectMany(n => Named(studio, n, args.From))] : studio.Drafts.Unsaved().ToArray();
        if (drafts.Length == 0 && args.Flag("import")) return Import(studio, args);
        if (drafts.Length == 0) return new Answer { Text = "nothing to save" + Waiting(studio) };
        var text = new StringBuilder();
        var failed = false;
        foreach (var draft in drafts)
            try { text.Append(draft.Last < 0 ? $"{Called(draft)}: nothing to save\n" : SaveOne(studio, draft)); }
            catch (ArtException e) { text.Append(e.Message).Append('\n'); failed = true; }
        if (args.Flag("import") && !failed) return new Answer { Text = text + Import(studio, args).Text };
        return new Answer { Text = text.ToString().TrimEnd() + Waiting(studio), Failed = failed };
    }

    // `zebra`: the mesh's, with those of its clips; `zebra:run`: that clip's.
    private static IEnumerable<Draft> Named(Studio studio, string name, string from)
    {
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
        return ProjectImport.Run(root, config, Graphics3DImport.RegisterDocumentTypes, new ImportOptions()) == ProjectImport.Outcome.ImportedWithFailures ? 1 : 0;
    }
}
