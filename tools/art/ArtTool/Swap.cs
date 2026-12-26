//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look zebra each=face: every mesh that can stand in a prop's place, side by side: the faces a character makes, from
//  ahead and from three quarters, and below as small as a player sees them.
//

using System.IO.Enumeration;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class Swap
{
    public static readonly Param Param = new("each", ParamKind.List, "a prop and the meshes that take its place, all of them on one sheet, close and as small as from afar: `each=face` (those named as the one it holds: zebra_calm, zebra_joy), `each=face:zebra_*`, `each=hand:sword,axe`");

    private const int Most = 12;
    private static readonly int[] Small = [90, 40, 24];     // pixels high

    public static Answer Run(Studio studio, Model model, Args args)
    {
        foreach (var other in new[] { "clip", "neighbour", "shots", "numbers", "what", "bend", "frame", "planes" }) if (args.Has(other)) throw new ArtException($"`{other}` does not go with `each`");
        var words = args.List(Param.Name);
        var colon = words[0].IndexOf(':');
        var name = colon < 0 ? words[0] : words[0][..colon];
        var held = model.Source.PropBindings.Find(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new ArtException($"each: `{model.Name}` holds no `{name}`; its props: {(model.Props.Any() ? string.Join(", ", model.Props) : "none; meshes that are whole each are seen side by side as `look a b c close=Head`")}");
        string[] patterns = colon < 0 ? [Family(held.Asset)] : [words[0][(colon + 1)..], .. words[1..].Select(w => w.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase) ? w[(colon + 1)..] : w)];
        var files = new List<string>();
        foreach (var pattern in patterns)
        {
            var its = pattern.Contains('*') && studio.Game.Beside(pattern, args.From) is { Length: > 0 } beside ? beside : pattern.Contains('*') ? studio.Game.ByName(MeshFile.Extension).Where(m => FileSystemName.MatchesSimpleExpression(pattern, m.Key)).Select(m => m.Value).Where(f => !Path.GetFullPath(f).Equals(Path.GetFullPath(model.File), StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray() : [studio.Game.Mesh(pattern, args.From)];
            if (its.Length == 0) throw new ArtException($"each: no mesh is named `{pattern}`; say which, `each={name}:a,b`");
            files.AddRange(its);
        }
        if (files.Count > Most) throw new ArtException($"each: {files.Count} meshes fit `{string.Join(", ", patterns)}`, more than {Most} are too small to see: name them");

        var close = args.Text("close") is { Length: > 0 } named ? named : name;
        var (left, lane) = (new List<string>(), new List<Lane>());
        var held_ = new List<Model>();
        foreach (var f in files.ToArray())
        {
            Model its;
            try { its = studio.Holding(model, held, f); }
            catch (ArtException) when (patterns.Any(p => p.Contains('*'))) { left.Add(Path.GetFileNameWithoutExtension(f)); files.Remove(f); continue; }
            if (args.Flag("leaks")) its = its.InLeaks();
            held_.Add(its);
            var mark = args.Text("mark") is { Length: > 0 } marked ? new Choice(its.Whole, marked).Faces : null;
            lane.Add(new Lane(its.Name, its.Yaw, [Stage.MomentOf(its, close, args)], mark));
        }
        if (lane.Count == 0) throw new ArtException($"each: none of {string.Join(", ", left)} can be held as `{name}`");
        if (args.Has("sheet")) return SheetFaces.Run(studio, [.. held_], [.. files.Select(f => Path.GetFileNameWithoutExtension(f))], ordered: patterns.All(p => !p.Contains('*')), args);
        var lanes = lane.ToArray();
        var views = Stage.ViewsOf(args, "front", "front34");
        var stage = new Stage { Lanes = lanes, Views = views };
        var rows = new List<List<Cell>>();
        var seen = views.Select(v => stage.From(v)).ToArray();
        var across = lanes.Length <= 6 ? lanes.Length : (lanes.Length + 1) / 2;
        var lines = views.Length * ((lanes.Length + across - 1) / across);
        // All at one scale, a little air round them.
        var far = seen.Max(s => s.From.Max(f => f.Distance)) * 1.1f;
        var aspects = seen.Select(s => s.From.Select((f, i) => (f with { Distance = far }).AspectOf(lanes[i].Points)).Max()).ToArray();
        var high = Sheet.CellHeight([.. Enumerable.Range(0, lines).Select(l => (IReadOnlyList<float>)[.. Enumerable.Repeat(aspects.Max(), across)])], Stage.HeightOf(args, 560), Small[0] + Sheet.Band * lines + 8);
        Shot ShotOf(int view, int lane, int height) => new()
        {
            Surfaces = lanes[lane].Moments[0].Surfaces, Points = lanes[lane].Points, From = seen[view].From[lane] with { Distance = far }, Width = Math.Clamp((int)(height * aspects[view]), 16, 2048), Height = height,
            Marked = lanes[lane].Marked, Clay = args.Flag("clay"), Front = lanes[lane].Yaw,
        };
        for (var from = 0; from < lanes.Length; from += across)
            for (var v = 0; v < views.Length; v++)
                rows.Add([.. Enumerable.Range(from, Math.Min(across, lanes.Length - from)).Select(i => new Cell($"{Path.GetFileNameWithoutExtension(files[i])}{(v > 0 ? " " + views[v].Name : "")}", ShotOf(v, i, high), above: true))]);
        // As small as it is from afar: can they still be told from each other?
        var small = Small.SelectMany(s => Enumerable.Range(0, lanes.Length).Select(i => new Cell("", ShotOf(0, i, s)))).ToList();
        while (small.Sum(c => c.Shot.Width + 4) > Sheet.Side) small.RemoveRange(small.Count - lanes.Length, lanes.Length);
        if (small.Count > 0) rows.Add(small);

        var answer = new Answer { Text = $"{model.Name} with each of {files.Count} as its `{name}`: {string.Join(", ", files.Select(Path.GetFileNameWithoutExtension))}{(left.Count > 0 ? $"; not {string.Join(", ", left)}, which cannot be held" : "")}\nbelow, from the front, {string.Join(", ", Small.Take(small.Count / lanes.Length))} pixels high: are they still told from each other?" };
        studio.Sheet(answer, rows, model.Name + "_each_" + name, args);
        return answer;
    }

    // zebra_calm: zebra_*
    private static string Family(string asset) => asset.LastIndexOf('_') is > 0 and var at ? asset[..(at + 1)] + "*" : asset;
}
