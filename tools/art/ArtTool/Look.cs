//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look: a mesh as the game draws it, on one sheet (Stage); with a clip its motion sheet: from ahead and
//  from the right, the moments chosen from the motion, paths, and a strip with the feet on the ground,
//  speeds and a few numbers (Motion, Stance).
//

namespace NoZ.Art;

public static class Look
{
    public static readonly Call Call = new("look",
        "A picture of a mesh as the game draws it, from its .mesh as it is now (saved or not, no import). One mesh: whole from four sides, a character's face close as well; with `clip` how it moves: chosen moments from ahead and from the side, when each foot stands and slides, speeds, and its stance in numbers. Several meshes: a line-up at one scale. An effect: seven moments of its course as the game's camera sees it, close and at the game's distances, on its ground, beside its owner, and in numbers how large it is, how long it stands and when it is gone. `moment:goal`: the same of a moment of the game itself, whatever draws its effects: the game is started hidden and films it. Answers with the picture's path and each mesh's size.",
        [
            new("mesh", ParamKind.List, "one or more meshes, or one or more effects (.vfx3d), by name or file, or moments of the game (moment:goal, moment:hit_*, moment:goal@before the film of the build before); name@HEAD~3 is it as git has it there. Or a picture that is there: 0066 of this tool's own by its number, concept.png a file, `close=left,top,width,height` a part of it", Main: true),
            .. Stage.Params,
            Ask.Param,
            Suns.Param,
            .. Setting.Params,
            Cinema.Build,
            new("neighbour", ParamKind.Text, "an approved one of its kind to see it beside, in the picture and in the numbers: with `clip` a clip, named as there; of an effect another effect"),
            new("alone", ParamKind.Flag, "with `close`: draw nothing else"),
            new("mark", ParamKind.Text, "faces to paint magenta, named as in `close`"),
            new("together", ParamKind.Flag, "several meshes at one place, as the game draws a thing of parts, not side by side"),
            new("props", ParamKind.Flag, "false: without what it holds or wears as a prop"),
            Flipbook.Param, Flipbook.Captions, Flipbook.Meet, CurveSheet.Param, CurveSheet.Side, GripSheet.Param, Jointed.Param,
            Planes.Param,
            Islands.Param,
            Wires.Param,
            Spare.Param,
            LeakSight.Param,
            Shares.Param,
            new("full", ParamKind.Flag, "lists of faces, vertices and numbers whole, however long, to be pasted into a step"),
            new("all", ParamKind.Flag, "with `planes`, `islands`, `density` or `leaks`: every one in the words, however small"),
            Numbers.Param,
            Numbers.What,
            .. SheetLook.Params,
            Bend.Param,
            Sweep.Param,
            Swap.Param,
            Dress.Param,
            State.Without,
            State.With,
            Studio.Parent, Held.Param,
            Studio.Set,
        ], Run);

    private const int FewFrames = 3;
    private static readonly string[] Sides = ["front34", "front", "right", "back34"];

    // What is close to these places: a sphere of a twelfth of the mesh, and what the places lie on.
    private static string Around(Model model, System.Numerics.Vector3[] spots)
    {
        var box = Box.Empty;
        foreach (var p in model.Whole.Mesh.Vertices) box = box.With(p);
        var near = Box.Empty;
        foreach (var p in spots) near = near.With(p);
        var (at, reach) = (near.Middle, near.Size.Length() * 0.5f + box.Size.Length() / 12f);
        return FormattableString.Invariant($"near:{at.X},{at.Y},{at.Z},{reach}");
    }

    private static string On(Model model, System.Numerics.Vector3[] spots)
    {
        var faces = model.Whole.Mesh.Faces.ToArray();
        return "faces:" + string.Join(',', spots.Select(s => Choice.Nearest(model.Whole.Mesh, faces, s, f => !model.Whole.IsHidden(f)).Face));
    }

    public static Answer Run(Studio studio, Args args)
    {
        args = Dress.Named(studio.Game, Call, args);
        var names = args.List("mesh");
        if (names.Length == 0) return args.Has("sheet") ? SheetTrace.Run(studio, args) : throw new ArtException("look: at which mesh, effect or moment? By name or file; without one only a concept sheet, `sheet=concept.png`");
        if (names.All(PictureFile.Means)) return PictureFile.Look(studio, names, args);
        if (names.Any(n => studio.Game.IsEffect(n, args.From)))
            return names.All(n => studio.Game.IsEffect(n, args.From)) ? EffectSheet.Look(studio, names, args) : throw new ArtException("effects and meshes don't go on one sheet; a mesh beside an effect is its `owner`");
        var models = names.Select(n => studio.Model(n, args.From, args)).ToArray();
        if (args.Has(CurveSheet.Param.Name)) return models.Length == 1 ? CurveSheet.Run(studio, args, models[0], names[0]) : throw new ArtException("`curves` is for one mesh at a time; another's clip goes over it, `with=lion:run`");
        if (args.Flag(GripSheet.Param.Name)) return models.Length == 1 ? GripSheet.Run(studio, models[0], names[0], args) : throw new ArtException("`grip` is for one mesh at a time");
        if (args.Has(CurveSheet.Side.Name)) throw new ArtException("`side` belongs to `curves`");
        args = PoseShots.Spelt(studio, models, args);
        // A head that is a mesh of its own has no bone of that name: it is all head.
        if (args.Text("close")?.Equals("Head", StringComparison.OrdinalIgnoreCase) == true && models.All(m => !m.Rigged)) args = args.Only([.. Call.Params.Select(p => p.Name).Where(n => n != "close")]);
        var each = models;
        if (models.Length > 1 && args.Flag("together")) models = [models[0].In([], [.. models[1..].Select(m => (m, (string[]?)null))])];
        models = [.. models.Select(m => State.Of(studio, m, args))];
        if (args.Flag("planes")) models = [.. models.Select(m => m.InPlanes())];
        if (args.Flag("leaks")) foreach (var other in new[] { "planes", "dress", "sheet", "numbers", "what", "clay", "light" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `leaks`, which is seen in a light and colours of its own");
        if (args.List("dress") is { Length: > 0 } dresses)
        {
            foreach (var other in new[] { "sheet", "each", "bend", "numbers", "what", "planes" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `dress`");
            var (bare, called) = (models, names);
            models = [.. dresses.SelectMany(d => Dress.Of(studio.Game, d) is var to ? bare.Select(m => to == null ? m : m.Dressed(to)) : [])];
            names = [.. dresses.SelectMany(d => called.Select(n => called.Length == 1 ? d : $"{n} {d}"))];
        }
        if (args.Has(Spare.Param.Name)) foreach (var other in new[] { "sheet", "each", "together" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `density`");
        if (args.Has("sheet") && (args.Has("each") || models.Length > 1)) return args.Has("each") ? models.Length > 1 ? throw new ArtException("`each` is for one mesh at a time") : Swap.Run(studio, models[0], args) : SheetFaces.Run(studio, models, [.. models.Select(m => m.Name)], ordered: true, args);
        if (args.Has("sheet") && SheetFaces.Is(studio, SheetPicture.Load(SheetLook.FileOf(studio, args.Text("sheet")!, args.From)), args)) return SheetFaces.Run(studio, models, [.. models.Select(m => m.Name)], ordered: false, args);
        if (args.Has("sheet") && (args.Has("tall") || args.Has("palette") || args.Has("whole"))) throw new ArtException("`tall`, `whole` and `palette` are for a sheet without a mesh");
        if (args.Has("sheet")) return SheetLook.Run(studio, models, names, args);
        foreach (var its in new[] { "least", "colours", "tall", "palette", "whole", "faces", "on" }) if (args.Has(its)) throw new ArtException($"`{its}` belongs to `sheet`");
        if (args.Flag("edges")) models = [.. models.Select(m => m.InEdges())];
        if (args.Flag("leaks")) models = [.. models.Select(m => m.InLeaks())];
        if (args.List("weights") is { Length: > 0 } bones)
        {
            foreach (var other in new[] { "planes", "leaks", "clay", "light", "dress", "sheet", "each", "density" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `weights`, which has colours and a light of its own");
            models = [.. models.Select(m => m.InShares(bones))];
        }
        Spare[] spares = [];
        if (args.Text(Spare.Param.Name) is { } density)
        {
            if (!density.Equals("idle", StringComparison.OrdinalIgnoreCase)) throw new ArtException($"density: `{density}` is nothing it can show, only idle");
            foreach (var other in new[] { "planes", "dress", "leaks", "numbers", "what", "weights" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `density`, which has colours of its own");
            spares = [.. each.Select(m => Spare.Of(m.Source, m.Source.Bones, Moves.Of(studio.Game, m)))];
            models = [.. models.Select((m, i) => m.InColours(spares[i].Colours()))];
        }
        var several = models.Length > 1;
        var spots = args.Lines("what").Select(w => Steps.Three(w) ?? throw new ArtException($"what: `{w}` is no place, x,y,z")).ToArray();
        var wanted = args.Has("numbers") && args.Text("numbers") is not ("false" or "off" or "0" or "no") ? args.Text("numbers")! : "";
        if ((wanted.Length > 0 || spots.Length > 0) && several) throw new ArtException("`numbers` and `what` are for one mesh at a time");
        if (spots.Length > 0 && !args.Has("close")) args = args.With("close", Around(models[0], spots));
        if (spots.Length > 0 && !args.Has("mark")) args = args.With("mark", On(models[0], spots));
        Numbers? numbers = null;
        if (wanted.Length > 0)
        {
            string[] named = [.. new[] { args.Text("close") }.Concat(Ask.Of(args).Select(a => a.Close)).Where(c => c is { Length: > 0 }).Distinct()!];
            if (args.Text("mark") is { Length: > 0 } marked && spots.Length == 0) named = [marked];
            if (named.Length == 0) throw new ArtException("numbers: of which? Name them with `close` or `mark`: all of a mesh's could not be read");
            var chosen = new bool[models[0].Whole.Mesh.FaceCount];
            foreach (var one in named) for (var (its, f) = (Spot.Faces(models[0].Whole, one)?.Faces ?? [], 0); f < its.Length; f++) chosen[f] |= its[f];
            numbers = new Numbers(models[0], wanted, chosen, [.. named.Select(n => Spot.Of(n)).OfType<(System.Numerics.Vector3, float)>()]);
            models = [models[0].InNumbers(numbers)];
        }
        if (Suns.Of(args, Ask.Of(args), models.Select(FaceOf).Distinct().ToArray() is [{ } head] ? head : "") is { Length: > 0 } asks)
        {
            if (args.Has("neighbour")) throw new ArtException("beside `shots` a neighbour is another mesh of the call, its clip as `lion:run:4`");
            var rows = models.Select((m, i) => Ask.Row.Of(studio, m, several ? names[i] : "", args, null, Marks(m))).ToArray();
            asks = Spot.There(asks, rows, out var missing);
            var told = new Answer { Text = Told() + missing + Spot.Hidden(asks, rows, args) };
            if (args.Has(Suns.Param.Name)) told.Text += "\n" + Suns.Words + (studio.Game.LevelOf(args.Text("light")) == null ? "; NO SHADOWS: no level is named to stand in (light=, or art.cfg [look] level)" : "");
            studio.Sheet(told, Ask.Rows(asks, rows, several, args, Stage.HeightOf(args, 620), studio.Game.Art.GetFloat("look", "fov", 60f)), string.Join("_", each.Take(3).Select(m => m.Name)) + "_shots", args);
            return told;
        }
        string Told() => string.Join("\n", each.Zip(args.List("mesh"), (m, n) => Describe(m, n, !several) + (spares.Length > 0 ? "\n" + spares[Array.IndexOf(each, m)].Describe(args.Flag("all")) : "") + (args.List("weights") is { Length: > 0 } hung ? "\n" + new Shares(m.Whole.Mesh, m.Name, hung).Words : "") + (args.Flag("planes") ? "\n" + Planes.Describe(m.Body, args.Flag("all"), args.Text("close") is { Length: > 0 } by ? Spot.Faces(m.Whole, by)?.Faces : null) : "") + (args.Flag("islands") ? "\n" + Islands.Describe(m.Body, args.Flag("all"), args.Text("close") is { Length: > 0 } there ? Spot.Faces(m.Whole, there)?.Faces : null) : "") + (args.Flag("edges") ? "\n" + Wires.Describe(m.Body) : "") + (args.Flag("leaks") ? "\n" + LeakRows.Of(m, Cameras.For(m, Cameras.Of(studio.Game, args)), args, several).Named(args.Flag("all")) : ""))) + string.Concat(spots.Select(s => "\n" + Numbers.At(models[0], s))) + (numbers != null ? "\n" + numbers.Describe(args.Flag("full")) : "");
        bool[]? Marks(Model m) => args.Text("mark") is { Length: > 0 } mark && numbers == null ? new Choice(m.Whole, mark).Faces : null;
        if (args.Flag("film") && args.List("clip").Length == 0) throw new ArtException("`film` needs a `clip`");
        if (args.Has("each")) return several ? throw new ArtException("`each` is for one mesh at a time") : Swap.Run(studio, models[0], args);
        if (args.Has(Sweep.Param.Name) && !args.Has("bend")) throw new ArtException("`along` goes with `bend`: bend=LeftArm:45,90,120,160 along=LeftShoulder");
        if (args.Text("bend") is { Length: > 0 } bend)
        {
            foreach (var other in new[] { "clip", "neighbour", "frame" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `bend`: it is the mesh at rest with a bone turned");
            var swept = new System.Text.StringBuilder();
            Lane Bent(Model m) => Sweep.Is(bend, args) ? Sweep.LaneOf(m, bend, args, Marks(m), swept) : Bend.LaneOf(m, bend, args, Marks(m));
            var bent = new Stage { Lanes = [.. models.Select((m, i) => Bent(m) with { Name = several ? names[i] : "" })], Apart = several, Views = Stage.ViewsOf(args, "front", "right"), Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 620) };
            var shown = new Answer { Text = Told() + swept };
            studio.Sheet(shown, bent.Rows(), models[0].Name + "_bend", args);
            return shown;
        }
        if (args.List("clip").Length > 0) return Moving(studio, args, names, models);
        if (args.Has("neighbour")) throw new ArtException("`neighbour` needs a `clip`");
        var lanes = models.Select((m, i) => Stage.LaneOf(m, several ? names[i] : "", args, Marks(m))).ToArray();
        var close = args.Text("close") is { Length: > 0 };
        var stage = new Stage
        {
            Lanes = lanes,
            Views = numbers != null && !args.Has("view") ? numbers.Views(lanes[0].Moments[0], models[0].Yaw) : Stage.ViewsOf(args, several ? ["front34", "back34"] : models[0].Rigged || close ? Sides : [.. Sides, "top", "below"]),
            Apart = several, Clay = args.Flag("clay"), Height = Stage.HeightOf(args, numbers != null ? 1000 : 620),
        };
        if (!several && !close && !args.Has("view") && Face(models[0]) is { } face)
        {
            var aspect = 0f;
            var camera = Viewpoint.Fit(Stage.PointsOf(lanes[0].Moments[0].Surfaces, face), View.Named[0], models[0].Yaw, ref aspect);
            stage.Extras.Add(new Extra("face", camera with { Distance = camera.Distance * 1.6f }, 0.8f, [(0, "face", lanes[0].Marked)]));
        }

        var answer = new Answer { Text = Told() };
        var name = string.Join("_", each.Take(3).Select(m => m.Name)) + (close ? "_close" : "");
        studio.Sheet(answer, stage.Rows(), name, args);
        return answer;
    }

    // ---- in a clip ----

    private static Answer Moving(Studio studio, Args args, string[] names, Model[] models)
    {
        var clips = args.List("clip");
        var pairs = models.SelectMany((m, i) => clips.Select(c => (Model: m, Mesh: names[i], Clip: c))).ToArray();
        if (pairs.Length > 4) throw new ArtException($"{pairs.Length} motions on one sheet are too small to see: four at most");
        var several = pairs.Length > 1;
        var motions = pairs.Select(p => Motion.Of(studio, p.Model, p.Clip, args)).ToArray();
        if (args.Flag("film"))
        {
            var film = new Answer { Text = string.Join("\n", motions.Select((m, i) => $"{pairs[i].Mesh} {pairs[i].Clip}: {Describe(m)}")) };
            string[] called = [.. pairs.Select(p => models.Length == 1 ? p.Clip : $"{p.Mesh} {p.Clip}")];
            if (args.Text("neighbour") is { Length: > 0 } other) (motions, called) = ([.. motions, Beside(studio, models[0], other, args)], [.. called, other]);
            Flipbook.Make(studio, film, motions, called, string.Join("_", models.Take(2).Select(m => m.Name)), args);
            return film;
        }
        if (!several && args.Has(Flipbook.Meet.Name)) throw new ArtException("`meet` is for two clips or more: clip=mine,run meet=contact");
        var picks = args.Has(Flipbook.Meet.Name) ? Flipbook.InStep(motions, [.. pairs.Select(p => p.Clip)], Stage.Frames(motions[0], args) ?? motions[0].Choose(6), args)
            : motions.Select(m => Stage.Frames(m, args) is { } asked ? asked : m.Choose(several ? 6 : 8)).ToArray();
        var lanes = motions.Select((m, i) => Stage.LaneOf(m, !several ? "" : models.Length == 1 ? Path.IsPathRooted(pairs[i].Clip) ? Path.GetFileName(pairs[i].Clip) : pairs[i].Clip : clips.Length == 1 ? pairs[i].Mesh : $"{pairs[i].Mesh} {pairs[i].Clip}", picks[i]) with { Marked = args.Text("mark") is { Length: > 0 } mark ? new Choice(m.Model.Whole, mark).Faces : null }).ToArray();
        var beside = args.Text("neighbour") is { Length: > 0 } named ? Beside(studio, models[0], named, args) : null;
        if (beside != null && !args.Has("close") && !args.Has("frame")) lanes = [.. lanes.Select((l, i) => l with { Moments = [.. l.Moments, With(motions[i], beside, picks[i], l.Yaw)] })];
        var stage = new Stage { Lanes = lanes, Views = ViewsOf(args, motions[0], picks.Max(p => p.Length)), Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 620) };

        var words = new List<string>();
        var told = new List<string>();
        for (var i = 0; i < motions.Length; i++)
        {
            var called = several ? lanes[i].Name + ": " : "";
            words.Add(called + MotionWords.Line(motions[i], beside));
            told.Add($"{pairs[i].Mesh} {pairs[i].Clip}: {Describe(motions[i])}\n{MotionWords.Line(motions[i], beside)}");
            if (beside == null) continue;
            var unlike = MotionWords.Unlike(motions[i], beside);
            told.Add($"unlike {beside.Name}: {(unlike.Count == 0 ? "nothing" : string.Join("; ", unlike))}");
            words[^1] += $" (in brackets: {beside.Name})";
            if (unlike.Count > 0) words.Add($"{called}unlike {beside.Name}: {string.Join("; ", unlike.Take(5))}");
        }
        stage.Below = Timeline.HighOf(motions.Select(m => m.Course), words);
        var answer = new Answer { Text = string.Join("\n", told) };
        var file = string.Join("_", models.Take(2).Select(m => m.Name)) + "_" + string.Join("_", clips.Take(3).Select(c => Path.GetFileNameWithoutExtension(string.Concat(c.Split(':', '@', '~')))));
        studio.Sheet(answer, stage.Rows(), file, args, width => Timeline.Draw([.. motions.Select((m, i) => (lanes[i].Name, m.Course, Times(picks[i])))], width, words));
        return answer;
    }

    // The neighbour itself, last in the row: at the moment that belongs to the middle one shown, as large
    // as it is.
    private static Moment With(Motion motion, Motion beside, Pick[] picks, float yaw)
    {
        var time = Moments.InStep(motion.Course, beside.Course, picks[picks.Length / 2].Time);
        var moment = ((ISource)beside).At(time, "= " + beside.Name) with { Other = true };
        if (beside.Yaw == yaw) return moment;
        var turn = System.Numerics.Matrix4x4.CreateRotationY((yaw - beside.Yaw) * (MathF.PI / 180f));
        return moment with
        {
            Surfaces = [.. moment.Surfaces.Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) })],
            Points = [.. moment.Points.Select(p => System.Numerics.Vector3.Transform(p, turn))], Shift = System.Numerics.Vector3.Transform(moment.Shift, turn),
        };
    }

    // From ahead and from the side, always: a wide stance shows in one, a stoop in the other. What is
    // asked for comes with them; close on a place, or at frames of one's own, it is what is asked for. A place close by with
    // no view named is seen from the side it lies on, at a few frames from all four: from the other side the body hides it.
    public static View[] ViewsOf(Args args, Motion? of = null, int moments = 0)
    {
        string[] both = ["front", "right"];
        var asked = args.List("view");
        if (asked.Length > 0 && !args.Has("close") && !args.Has("frame")) return [.. both.Union(asked, StringComparer.OrdinalIgnoreCase).Select(n => View.Parse(n.Replace('/', ',')))];
        if (of?.Close == null || asked.Length > 0) return Stage.ViewsOf(args, both);
        if (args.Has("frame") && moments <= FewFrames) return Stage.ViewsOf(args, "front", "right", "back", "left");
        var mesh = of.Model.Whole.Mesh;
        var its = mesh.Faces.ToArray().Where((_, f) => of.Close.Faces[f]).Select(f => System.Numerics.Vector3.Dot(Choice.Middle(mesh, f), Choice.Direction("left", "left"))).ToArray();
        return Stage.ViewsOf(args, "front", its.Average() > 0.02f * of.Height ? "left" : "right");
    }

    public static float[] Times(Pick[] picks) => [.. picks.Select(p => p.Time)];

    // On its own mesh, when it names one: what is told of it is what the game shows.
    private static Motion Beside(Studio studio, Model model, string named, Args args)
    {
        var colon = Clips.IsFile(named) ? -1 : named.IndexOf(':');
        if (colon <= 0) return Motion.Of(studio, model, named, args, named);
        var at = named.LastIndexOf('@');
        return Motion.Of(studio, studio.Model(named[..colon] + (at > colon ? named[at..] : ""), args.From), named[(colon + 1)..(at > colon ? at : named.Length)], args, named);
    }

    public static string Describe(Motion motion)
    {
        var course = motion.Course;
        var text = FormattableString.Invariant($"{course.Length:0.00} s, frames 0 to {course.Call(course.Length)}{(course.Loop ? ", a loop" : "")}{(motion.Belt.Length() > 0f && !motion.Guessed ? FormattableString.Invariant($", in place at {motion.Belt.Length():0.0#} m/s") : "")}; lines on the floor every {motion.Grid:0.##} m");
        if (!motion.Taken) text += motion.Take.File.Markers is { Count: > 0 } marks ? $"; markers {string.Join(", ", marks.Select(m => FormattableString.Invariant($"{m.Name} {m.Frame:0.#}")))}" : "; no markers";
        if (motion.Still) text += "; nothing moves in it: one pose";
        if (motion.Guessed) text += FormattableString.Invariant($"; it has no root_speed, its feet go {motion.Belt.Length():0.0#} m/s");
        if (motion.Seam is { } seam) text += $"; the loop does not close: {seam}";
        if (!motion.Taken) text += "; " + new ClipSpot(motion).Says;
        if (motion.Model.Held.Length > 0) text += $"; he holds {motion.Model.Held}";
        if (motion.Note.Length > 0) text += "; " + motion.Note;
        return text;
    }

    // A character's face: the prop of that name, else what goes with its head.
    private static Choice? Face(Model model) => FaceOf(model) is { } name ? new Choice(model.Whole, name) : null;

    private static string? FaceOf(Model model)
    {
        if (!model.Rigged) return null;
        foreach (var name in new[] { "prop:face", "bone:Head" })
            try { _ = new Choice(model.Whole, name); return name; }
            catch (ArtException) { }
        return null;
    }

    public static string Describe(Model model, string name, bool whole, int clips = 6)
    {
        var box = Box.Empty;
        foreach (var p in model.BodyPoints()) box = box.With(p);
        var size = box.Size;
        var mesh = model.Body;
        var triangles = mesh.Faces.Sum(f => Math.Max(f.Vertices.Length - 2, 0));
        var parts = mesh.Groups.Where(g => g.Part != null).Select(g => g.Part!).Distinct().ToArray();
        var text = FormattableString.Invariant($"{name}: {size.Y:0.00} m high, {size.X:0.00} wide, {size.Z:0.00} deep; {mesh.FaceCount} faces, {triangles} triangles");
        if (model.Found.Length > 0) text += $"; from the game's folders: {Few(model.Found, 6)}";
        if (!whole) return text;
        if (parts.Length > 1) text += $"; parts {Few(parts)}";
        if (model.Props.Any()) text += $"; props {Few([.. model.Props])}";
        if (model.Clips.Any()) text += $"; clips {Few([.. model.Clips], clips)}";
        if (mesh.Parent != null) text += $"; on {Path.GetFileName(mesh.Parent)}";
        return text;
    }

    public static string Few(string[] names, int most = 24) => string.Join(", ", names.Take(most)) + (names.Length > most ? $" and {names.Length - most} more" : "");
}
