//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  compare: a mesh before and after, against git, another file or another mesh: what changed in
//  words, and both from the same place, side by side.
//

using System.Numerics;

namespace NoZ.Art;

public static class Compare
{
    public static readonly Call Call = new("compare",
        "What changed in a mesh since a git revision (default HEAD: everything not committed yet, the user's edits too), or against another file: in words (vertices, faces, parts, colours, shading, size), and before and after from the same views, side by side, the changed faces in magenta, and close on a change that is small. With `clip` the motion: two versions of it, or two clips, in step, and what is different in words (longer, wider, lower, faster, where). An effect: both at the same moments, and whether it is clearly weaker or stronger. A moment of the game (moment:goal): against its film of the build before, or against an effect's file: whether an effect stayed the same when it moved.",
        [
            new("mesh", ParamKind.Text, "the mesh or the effect as it is now, by name or file (or `name@revision`)", Main: true, Needed: true),
            new("with", ParamKind.Text, "a git revision (HEAD, HEAD~3, a hash), `file` (as on disk, under unsaved edits), or another mesh's name or file; with `clip` also another clip, named as there. Default HEAD. Of a moment: `before` (the default), a folder with a film, another moment, an effect's file"),
            .. Stage.Params, Ask.Param, .. Setting.Params, Cinema.Build,
            Flipbook.Param, Flipbook.Captions, Flipbook.Meet, new("words", ParamKind.Flag, "no picture"), Studio.Parent, Studio.Set, Held.Param, Jointed.Param,
        ], Run);

    public static Answer Run(Studio studio, Args args)
    {
        var name = args.Text("mesh")!;
        if (studio.Game.IsEffect(name, args.From)) return EffectSheet.Compare(studio, name, args);
        var after = studio.Model(name, args.From, args);
        if (Ask.Of(args) is { Length: > 0 } asks) return Asked(studio, name, after, asks, args);
        if (args.List("clip") is { Length: > 0 } clips) return clips.Length == 1 ? Moving(studio, name, after, clips[0], args) : throw new ArtException("compare takes one clip; the other is `with`");
        var with = args.Text("with") is { Length: > 0 } given ? given : "HEAD";
        var (before, against) = Before(studio, after, with, args);
        var difference = new Difference(before, after);
        var answer = new Answer();
        if (!difference.Any)
        {
            var moved = ClipsChanged(studio, after, with);
            answer.Text = $"{name}: no difference to {against}" + (moved.Length > 0 ? $" but in its clips: {Look.Few(moved)} (clip={moved[0]} shows one)" : Last(studio, after.File));
            return answer;
        }
        answer.Text = $"{name} against {against}:\n- " + string.Join("\n- ", [.. difference.Lines, .. difference.Left]);
        if (ClipsChanged(studio, after, with) is { Length: > 0 } changed) answer.Text += $"\n- clips changed: {Look.Few(changed)} (clip={changed[0]} shows one)";
        if (!args.Flag("words")) studio.Sheet(answer, Rows(before, after, difference, args), $"{after.Name}_compare", args);
        return answer;
    }

    private static (Model Model, string Name) Before(Studio studio, Model after, string with, Args args)
    {
        // Another mesh, when it names one; a revision otherwise.
        if (with.Contains(".mesh", StringComparison.OrdinalIgnoreCase) || with.Contains('@') || studio.Game.Source(with, ".mesh") != null) return (studio.Model(with, args.From), with);
        var old = studio.At(after.File, with);
        if (with == "file") return (old, "the file");
        return (old, Named(studio, after.File, with));
    }

    public static string Named(Studio studio, string file, string with)
    {
        file = studio.Own(file).Path;
        var (code, line, _) = Studio.Git(Path.GetDirectoryName(file)!, "log", "-1", "--date=short", "--format=%h of %ad, \"%s\"", with, "--", Path.GetFileName(file));
        return code == 0 && line.Trim().Length > 0 ? $"{with} (last changed in {line.Trim()})" : with;
    }

    // Its clips whose files are not as they were at a revision; a mesh of a revision itself has those of then.
    private static string[] ClipsChanged(Studio studio, Model mesh, string with)
    {
        if (mesh.Source.Clips.Count == 0 || with == "file" || with.StartsWith('-')) return [];
        var (file, hash) = studio.Own(mesh.File);
        var folder = Path.GetDirectoryName(file)!;
        var (code, text, _) = Studio.Git(folder, ["diff", "--name-only", "--relative", with, .. hash.Length > 0 ? [hash] : Array.Empty<string>(), "--", "."]);
        if (code != 0) return [];
        var files = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(f => Path.GetFullPath(Path.Combine(folder, f))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. mesh.Source.Clips.Where(c => mesh.Source.ClipFiles(c).Any(f => files.Contains(Path.GetFullPath(studio.Own(f).Path)))).Select(c => c.Name)];
    }

    // ---- one by one ----

    private static Answer Asked(Studio studio, string name, Model after, Ask[] asks, Args args)
    {
        var with = args.Text("with") is { Length: > 0 } given ? given : "HEAD";
        var (before, against) = Before(studio, after, with, args);
        var difference = new Difference(before, after);
        var lines = new List<string>([.. difference.Lines, .. difference.Left]);
        var none = new List<string>();
        Dictionary<string, (Motion Then, Motion Now)> clips = new(StringComparer.OrdinalIgnoreCase);
        foreach (var clip in asks.Select(a => a.Clip).Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var pair = clips[clip] = (Then(studio, after, clip, with, args).Then, Motion.Of(studio, after, clip, args));
            var change = new MotionChange(pair.Then, pair.Now);
            lines.AddRange(change.Lines.Select(l => $"{clip}: {l}"));
            if (change.Lines.Count == 0) none.Add($"{clip}: {None(change)}");
        }
        var answer = new Answer { Text = lines.Count == 0 ? $"{name}: no difference to {against} in what is asked for" : $"{name} against {against}:\n- " + string.Join("\n- ", lines) };
        if (none.Count > 0) answer.Text += $"\n{string.Join("\n", none)}\n({MotionChange.Looked})";
        if (lines.Count == 0 || args.Flag("words")) return answer;

        var now = Ask.Row.Of(studio, after, "after", args, clip => clips[clip].Now);
        var old = Ask.Row.Of(studio, before, "before", args, clip => clips[clip].Then);
        var whole = old.At;
        old = old with { At = ask =>
        {
            try { return whole(ask); }
            catch (ArtException) when (ask.Close.Length > 0) { return whole(ask with { Close = "" }) with { Points = now.At(ask).Points }; }     // only the later one has it: the same place without it
        } };
        studio.Sheet(answer, Ask.Rows(asks, [old, now], false, args, Stage.HeightOf(args, 760)), $"{after.Name}_compare", args);
        return answer;
    }

    // ---- in a clip ----

    private static Answer Moving(Studio studio, string name, Model after, string clip, Args args)
    {
        var now = Motion.Of(studio, after, clip, args);
        var with = args.Text("with") is { Length: > 0 } given ? given : Filmed.MeansAny(clip) ? $"{clip}@{Cinema.Before}" : "HEAD";
        var (then, against, mesh) = Then(studio, after, clip, with, args);
        var change = new MotionChange(then, now);
        var lines = change.Lines;
        var still = lines.Count == 0;
        if (mesh is { Any: true }) lines.AddRange(mesh.Lines.Select(l => "the mesh: " + l));
        var answer = new Answer { Text = lines.Count == 0 ? $"{name} {clip}: {None(change, against)}\n({MotionChange.Looked})" : $"{name} {clip} against {against}:\n- " + string.Join("\n- ", lines) };
        if (still && lines.Count > 0) answer.Text += $"\nthe motion: {None(change)}\n({MotionChange.Looked})";
        if (then.Note.Length > 0) answer.Text += $"\n({with}: {then.Note})";
        if (lines.Count == 0 || args.Flag("words")) return answer;

        if (args.Flag("film"))
        {
            Flipbook.Make(studio, answer, [then, now], args.Has("with") ? [with, clip] : ["before", "after"], $"{after.Name}_compare", args);
            return answer;
        }
        var picks = Stage.Frames(now, args) ?? now.Choose(6);
        // Nothing moves in the later one: the earlier one says when to look.
        if (picks.Length == 1 && !args.Has("frame") && !then.Still) picks = [.. then.Choose(6).Select(p => p with { Time = Moments.InStep(then.Course, now.Course, p.Time) })];
        // Where a joint is turned most, in place of the nearest moment.
        var close = change.Turned != null && !args.Has("frame");
        if (close && change.Turned is var (_, when, label))
        {
            var near = Enumerable.Range(0, picks.Length).MinBy(i => MathF.Abs(picks[i].Time - when));
            Pick[] rest = picks.Length >= 6 || MathF.Abs(picks[near].Time - when) < 0.5f / now.Course.Rate ? [.. picks.Where((_, i) => i != near)] : picks;
            picks = [.. rest.Append(new Pick(when, label, 0f)).OrderBy(p => p.Time)];
        }
        close &= change.Hidden && args.Text("close") is not { Length: > 0 };
        Pick[] others = [.. picks.Select(p => p with { Time = Moments.InStep(now.Course, then.Course, p.Time) })];
        if (args.Has(Flipbook.Meet.Name)) (others, picks) = Flipbook.InStep([now, then], [clip, with], picks, args.With(Flipbook.Meet.Name, string.Join(',', args.List(Flipbook.Meet.Name).Reverse()))) is var met ? (met[1], met[0]) : default;
        now.Trace(picks);
        var same = then.Trace(others);
        var lanes = new[] { Stage.LaneOf(then, "before", same), Stage.LaneOf(now, "after", picks) };
        string[] words = [MotionWords.Line(now, then) + " (in brackets: before)"];
        var stage = new Stage { Lanes = lanes, Views = Look.ViewsOf(args), Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 760), Below = Timeline.HighOf([then.Course, now.Course], words) + (close ? Near + Sheet.Band : 0) };
        studio.Sheet(answer, [.. stage.Rows(), .. close ? change.Close(stage.Views, stage.Clay, Near) : []], $"{after.Name}_compare", args, width => Timeline.Draw([("before", then.Course, Look.Times(same)), ("after", now.Course, Look.Times(picks))], width, words));
        return answer;
    }

    private const int Near = 300;                       // pixels: a joint close under the whole

    private static string None(MotionChange change, string against = "") =>
        $"no difference{(against.Length > 0 ? " to " + against : "")}{(change.Small.Length > 0 ? $" one would see, but it is not the same: at most {change.Small}" : "")}";

    // Another clip on this mesh, the same clip on another mesh, or both as they were at a revision.
    private static (Motion Then, string Name, Difference? Mesh) Then(Studio studio, Model after, string clip, string with, Args args)
    {
        if (after.Listed(with) != null || Clips.IsFile(with) || with.Contains(':') || Clips.Drafted(studio, after, with) != null) return (Motion.Of(studio, after, with, args), with, null);
        if (with.Contains(".mesh", StringComparison.OrdinalIgnoreCase) || with.Contains('@') || studio.Game.Source(with, ".mesh") != null) return (Motion.Of(studio, studio.Model(with, args.From), clip, args), $"{with}'s", null);
        // A file by its path is a version of itself.
        if (!Clips.IsFile(clip))
        {
            try
            {
                var before = studio.At(after.File, with);
                return (Motion.Of(studio, before, clip, args), after.Listed(clip) is { } listed && with != "file" ? Named(studio, after.Source.ClipPath(listed), with) : with, new Difference(before, after));
            }
            catch (ArtException e) when (after.Listed(clip) != null && !e.Message.StartsWith('`'))
            {
                // The mesh of then can not be read here (a prop it held is gone, it lay elsewhere): its clip on the later one.
                return (Motion.Of(studio, after, $"{clip}@{with}", args), $"{with}, on {(studio.Own(after.File).Hash.Length > 0 ? "the later" : "today's")} mesh", null);
            }
        }
        var path = new[] { args.From, studio.Game.Root }.Select(f => Path.GetFullPath(Path.Combine(f, clip))).FirstOrDefault(File.Exists) ?? throw new ArtException($"no clip file `{clip}`");
        return (Motion.Of(studio, after, studio.Kept(path, Studio.TextAt(path, with)), args), with, null);
    }

    // Where to look next when nothing is different.
    public static string Last(Studio studio, string file)
    {
        (file, var hash) = studio.Own(file);
        var (code, lines, _) = Studio.Git(Path.GetDirectoryName(file)!, "log", "-3", "--date=short", "--format=%h of %ad, \"%s\"", hash.Length > 0 ? hash : "HEAD", "--", Path.GetFileName(file));
        var changes = code == 0 ? lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return changes.Length == 0 ? "" : $"\nit changed in:\n- {string.Join("\n- ", changes)}\nwith={changes[0].Split(' ')[0]}~1 shows the last of them";
    }

    public static List<List<Cell>> Rows(Model before, Model after, Difference difference, Args args, string[]? views = null, bool changes = true)
    {
        var now = Stage.LaneOf(after, "after", args);
        Lane old;
        try { old = Stage.LaneOf(before, "before", args); }
        catch (ArtException) when (args.Text("close") is { Length: > 0 })
        {
            // What only the later one has: the same place without it.
            old = new Lane("before", before.Yaw, [now.Moments[0] with { Surfaces = before.Pose() }]);
        }
        var close = args.Text("close") is { Length: > 0 };
        var stage = new Stage
        {
            Lanes = [old, now], Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 760),
            Views = Stage.ViewsOf(args, views ?? (after.Rigged ? ["front34", "front", "right", "back34"] : ["front34", "back34"])),
        };
        var share = difference.Changed.Count(c => c) / (float)Math.Max(difference.Changed.Length, 1);
        if (changes && share is > 0f and < 0.7f) Changes(stage, old, now, difference.Changed, close);
        return stage.Rows();
    }

    // What changed in magenta, from the first view, and close, from the side that shows most of it, when
    // it is a small part of the whole.
    private static void Changes(Stage stage, Lane old, Lane now, bool[] faces, bool close)
    {
        Vector3[] whole = [.. old.Points, .. now.Points];
        var aspect = 0f;
        var camera = Viewpoint.Fit(whole, stage.Views[0], now.Yaw, ref aspect);
        stage.Extras.Add(new Extra("changed", camera, aspect, [(1, $"{stage.Views[0].Name} changed", faces)]));
        if (close) return;

        var (all, some) = (Box.Empty, Box.Empty);
        foreach (var p in whole) all = all.With(p);
        var points = new List<Vector3>();
        foreach (var t in Surface.Triangles(now.Moments[0].Surfaces))
        {
            if (!faces[t.Face]) continue;
            some = some.With(t.A.Position).With(t.B.Position).With(t.C.Position);
            points.AddRange([t.A.Position, t.B.Position, t.C.Position]);
        }
        if (some.IsEmpty || some.Size.Length() > all.Size.Length() * 0.45f) return;
        var outward = Faults.BestSide(now.Moments[0].Surfaces, faces);
        if (outward == Vector3.Zero) return;
        const float Degrees = 180f / MathF.PI;
        var view = new View("close", MathF.Atan2(outward.X, outward.Z) * Degrees - now.Yaw, Math.Clamp(MathF.Asin(Math.Clamp(outward.Y, -1f, 1f)) * Degrees, -80f, 80f));
        aspect = 0f;
        camera = Viewpoint.Fit(points, view, now.Yaw, ref aspect);
        camera = camera with { Distance = MathF.Max(camera.Distance * 1.5f, all.Size.Length() * 0.15f) };
        stage.Extras.Add(new Extra("close", camera, Math.Clamp(aspect, 0.8f, 1.3f), [(0, "close before", null), (1, "close after", null), (1, "close changed", faces)]));
    }
}
