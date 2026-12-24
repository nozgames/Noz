//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look: a mesh as the game draws it, on one sheet (Stage).
//

namespace NoZ.Art;

public static class Look
{
    public static readonly Call Call = new("look",
        "A picture of a mesh as the game draws it, from its .mesh as it is now (saved or not, no import). One mesh: whole from four sides, a character's face close as well; with `clip` a film. Several meshes: a line-up at one scale. Answers with the picture's path and each mesh's size.",
        [
            new("mesh", ParamKind.List, "one or more meshes, by name or file; name@HEAD~3 is the mesh as git has it there", Main: true, Needed: true),
            .. Stage.Params,
            new("alone", ParamKind.Flag, "with `close`: draw nothing else"),
            new("mark", ParamKind.Text, "faces to paint magenta, named as in `close`"),
            new("together", ParamKind.Flag, "several meshes at one place, as the game draws a thing of parts, not side by side"),
            new("props", ParamKind.Flag, "false: without what it holds or wears as a prop"),
        ], Run);

    private static readonly string[] Around = ["front34", "front", "right", "back34"];

    public static Answer Run(Studio studio, Args args)
    {
        var names = args.List("mesh");
        var models = names.Select(n => studio.Model(n, args.From)).ToArray();
        var together = models.Length > 1 && args.Flag("together");
        var several = models.Length > 1 && !together;
        var lanes = (together ? models[..1] : models).Select((m, i) => Stage.LaneOf(m, several ? names[i] : "", args, Stage.Frames(m, args, several ? 1 : 6),
            args.Text("mark") is { Length: > 0 } mark ? new Choice(m.Source, mark, m.Props).Faces : null)).ToArray();
        if (together)
        {
            // The first is what `close` and `mark` name; the others stand with it.
            var rest = models[1..].SelectMany(m => m.Pose()).Select(s => s with { Faces = null }).ToArray();
            lanes = [lanes[0] with { Moments = [.. lanes[0].Moments.Select(m => m with { Surfaces = [.. m.Surfaces, .. rest], Points = args.Text("close") is { Length: > 0 } ? m.Points : [.. m.Points, .. Stage.PointsOf(rest)] })] }];
        }
        var film = lanes.Any(l => l.Moments.Length > 1);
        var close = args.Text("close") is { Length: > 0 };
        var stage = new Stage
        {
            Lanes = lanes,
            Views = Stage.ViewsOf(args, film ? ["front34", "right"] : several ? ["front34", "back34"] : models[0].Rigged || close ? Around : [.. Around, "top", "below"]),
            Apart = several, Clay = args.Flag("clay"), Height = Stage.HeightOf(args, 620),
        };
        if (!several && !film && !close && !args.Has("view") && Face(models[0]) is { } face)
        {
            var aspect = 0f;
            var camera = Viewpoint.Fit(Stage.PointsOf(lanes[0].Moments[0].Surfaces, face), View.Named[0], models[0].Yaw, ref aspect);
            stage.Extras.Add(new Extra("face", camera with { Distance = camera.Distance * 1.6f }, 0.8f, [(0, "face", lanes[0].Marked)]));
        }

        var answer = new Answer { Text = string.Join("\n", models.Zip(names, (m, n) => Describe(m, n, !several))) };
        var name = string.Join("_", models.Take(3).Select(m => m.Name)) + (close ? "_close" : "") + (args.Text("clip") is { Length: > 0 } clip ? "_" + clip : "");
        answer.Pictures.Add(studio.Sheet(stage.Rows(), name, args));
        return answer;
    }

    // A character's face: the prop of that name, else what goes with its head.
    private static Choice? Face(Model model)
    {
        if (!model.Rigged) return null;
        foreach (var name in new[] { "prop:face", "bone:Head" })
            try { return new Choice(model.Source, name, model.Props); }
            catch (ArtException) { }
        return null;
    }

    public static string Describe(Model model, string name, bool whole)
    {
        var box = Box.Empty;
        foreach (var p in Stage.PointsOf(model.Pose(props: false))) box = box.With(p);
        var size = box.Size;
        var mesh = model.Source;
        var triangles = mesh.Faces.Sum(f => Math.Max(f.Vertices.Length - 2, 0));
        var parts = mesh.Groups.Where(g => g.Part != null).Select(g => g.Part!).Distinct().ToArray();
        var text = FormattableString.Invariant($"{name}: {size.Y:0.00} m high, {size.X:0.00} wide, {size.Z:0.00} deep; {mesh.FaceCount} faces, {triangles} triangles");
        if (!whole) return text;
        if (parts.Length > 1) text += $"; parts {Few(parts)}";
        if (model.Props.Any()) text += $"; props {Few([.. model.Props])}";
        if (model.Clips.Any()) text += $"; clips {Few([.. model.Clips], 16)}";
        if (mesh.Parent != null) text += $"; on {Path.GetFileName(mesh.Parent)}";
        return text;
    }

    public static string Few(string[] names, int most = 24) => string.Join(", ", names.Take(most)) + (names.Length > most ? $" and {names.Length - most} more" : "");
}
