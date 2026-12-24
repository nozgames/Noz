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
        "What changed in a mesh since a git revision (default HEAD: everything not committed yet, the user's edits too), or against another file: in words (vertices, faces, parts, colours, shading, size), and before and after from the same views, side by side (with `clip` two films in step), the changed faces in magenta, and close on a change that is small.",
        [
            new("mesh", ParamKind.Text, "the mesh as it is now, by name or file (or `name@revision`)", Main: true, Needed: true),
            new("with", ParamKind.Text, "a git revision (HEAD, HEAD~3, a hash), `file` (as on disk, under unsaved edits), or another mesh's name or file. Default HEAD"),
            .. Stage.Params,
            new("words", ParamKind.Flag, "no picture"),
        ], Run);

    public static Answer Run(Studio studio, Args args)
    {
        var name = args.Text("mesh")!;
        var after = studio.Model(name, args.From);
        var with = args.Text("with") is { Length: > 0 } given ? given : "HEAD";
        var (before, against) = Before(studio, after, with, args);
        var difference = new Difference(before.Source, after.Source);
        var answer = new Answer();
        if (!difference.Any)
        {
            answer.Text = $"{name}: no difference to {against}" + Last(after.File);
            return answer;
        }
        answer.Text = $"{name} against {against}:\n- " + string.Join("\n- ", difference.Lines);
        if (!args.Flag("words")) answer.Pictures.Add(studio.Sheet(Rows(before, after, difference, args), $"{after.Name}_compare", args));
        return answer;
    }

    private static (Model Model, string Name) Before(Studio studio, Model after, string with, Args args)
    {
        // Another mesh, when it names one; a revision otherwise.
        if (with.Contains(".mesh", StringComparison.OrdinalIgnoreCase) || with.Contains('@') || studio.Game.Source(with, ".mesh") != null) return (studio.Model(with, args.From), with);
        var text = Studio.TextAt(after.File, with);
        if (with == "file") return (studio.Made(after.File, text), "the file");
        var (code, line, _) = Studio.Git(Path.GetDirectoryName(after.File)!, "log", "-1", "--date=short", "--format=%h of %ad, \"%s\"", with, "--", Path.GetFileName(after.File));
        return (studio.Made(after.File, text), code == 0 && line.Trim().Length > 0 ? $"{with} (last changed in {line.Trim()})" : with);
    }

    // Where to look next when nothing is different.
    private static string Last(string file)
    {
        var (code, lines, _) = Studio.Git(Path.GetDirectoryName(file)!, "log", "-3", "--date=short", "--format=%h of %ad, \"%s\"", "--", Path.GetFileName(file));
        var changes = code == 0 ? lines.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : [];
        return changes.Length == 0 ? "" : $"\nit changed in:\n- {string.Join("\n- ", changes)}\nwith={changes[0].Split(' ')[0]}~1 shows the last of them";
    }

    public static List<List<Cell>> Rows(Model before, Model after, Difference difference, Args args, string[]? views = null)
    {
        var frames = Stage.Frames(after, args, 6);
        var now = Stage.LaneOf(after, "after", args, frames);
        Lane old;
        try { old = Stage.LaneOf(before, "before", args, frames); }
        catch (ArtException) when (args.Text("close") is { Length: > 0 })
        {
            // What only the later one has: the same place without it.
            old = new Lane("before", before.Yaw, [.. now.Moments.Select((m, i) => m with { Surfaces = before.Pose(args.Text("clip"), frames?[i] ?? 0f) })]);
        }
        var close = args.Text("close") is { Length: > 0 };
        var film = now.Moments.Length > 1;
        var stage = new Stage
        {
            Lanes = [old, now], Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 760),
            Views = Stage.ViewsOf(args, views ?? (film ? ["front34"] : after.Rigged ? ["front34", "front", "right", "back34"] : ["front34", "back34"])),
        };
        var share = difference.Changed.Count(c => c) / (float)Math.Max(difference.Changed.Length, 1);
        if (!film && share is > 0f and < 0.7f) Changes(stage, old, now, difference.Changed, close);
        return stage.Rows();
    }

    // What changed in magenta, from the first view, and close, from the side the changed faces look
    // to, when it is a small part of the whole.
    private static void Changes(Stage stage, Lane old, Lane now, bool[] faces, bool close)
    {
        Vector3[] whole = [.. old.Points, .. now.Points];
        var aspect = 0f;
        var camera = Viewpoint.Fit(whole, stage.Views[0], now.Yaw, ref aspect);
        stage.Extras.Add(new Extra("changed", camera, aspect, [(1, $"{stage.Views[0].Name} changed", faces)]));
        if (close) return;

        var surface = now.Moments[0].Surfaces[0];
        var (all, some, outward) = (Box.Empty, Box.Empty, Vector3.Zero);
        foreach (var p in whole) all = all.With(p);
        var points = new List<Vector3>();
        for (var t = 0; t < surface.Faces!.Length; t++)
        {
            if (surface.Faces[t] is not (>= 0 and var f) || !faces[f]) continue;
            for (var k = 0; k < 3; k++)
            {
                ref readonly var v = ref surface.Vertices[surface.Indices[t * 3 + k]];
                some = some.With(v.Position);
                outward += v.Normal;
                points.Add(v.Position);
            }
        }
        if (some.IsEmpty || some.Size.Length() > all.Size.Length() * 0.45f) return;
        outward = outward.LengthSquared() > 1e-6f ? Vector3.Normalize(outward) : Vector3.UnitZ;
        const float Degrees = 180f / MathF.PI;
        var view = new View("close", MathF.Atan2(outward.X, outward.Z) * Degrees - now.Yaw - 20f, Math.Clamp(MathF.Asin(outward.Y) * Degrees + 10f, -80f, 80f));
        aspect = 0f;
        camera = Viewpoint.Fit(points, view, now.Yaw, ref aspect);
        camera = camera with { Distance = MathF.Max(camera.Distance * 1.5f, all.Size.Length() * 0.15f) };
        stage.Extras.Add(new Extra("close", camera, Math.Clamp(aspect, 0.8f, 1.3f), [(0, "close before", null), (1, "close after", null), (1, "close changed", faces)]));
    }
}
