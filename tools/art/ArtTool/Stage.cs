//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a sheet shows: lanes (meshes, or versions of one), each at some moments (at rest, or frames
//  of a clip), from some views. Every picture call is this one thing with other lanes:
//
//      one moment      a group a view, its lanes side by side; the groups in as few rows as fit
//      several         a row a view and lane, its moments from left to right: a film, two versions of
//                      it in step
//
//  Within a view everything is at one scale and the camera stands still over the moments, so that a
//  size, a change and a motion all show as what they are.
//

using System.Numerics;

namespace NoZ.Art;

// A lane at one moment. Points: what the picture has to have in it.
public sealed record Moment(string Label, List<Surface> Surfaces, Vector3[] Points)
{
    public Vector3 Shift;                               // how far the camera goes along with what travels
    public Path3D[] Paths = [];                         // drawn over the picture
    public Action<DrawView>? Also;                      // what more is drawn here: an effect as it is at this moment
}

public sealed record Lane(string Name, float Yaw, Moment[] Moments, bool[]? Marked = null)
{
    public Vector3[] Points => Moments.Length == 1 ? Moments[0].Points : [.. Moments.SelectMany(m => m.Shift == default ? m.Points : m.Points.Select(p => p - m.Shift))];
}

// A group of its own beside the views', in a sheet of one moment: a face, a changed place.
public sealed record Extra(string Name, Viewpoint From, float Aspect, (int Lane, string Label, bool[]? Marked)[] Cells);

public sealed class Stage
{
    public required Lane[] Lanes;
    public required View[] Views;
    public List<Extra> Extras = [];
    public bool Apart;                                  // the lanes are different things: each on its own middle, on one ground
    public bool Clay;
    public int Height = 620;                            // of a cell, less when they are many

    private sealed record Seen(int Lane, int Moment, string Label, Viewpoint From, float Aspect, bool[]? Marked);

    // ---- what the calls have in common ----

    public static readonly Param[] Params =
    [
        new("view", ParamKind.List, "front34, front, right, left, back, back34, top, below (aslant from under), bottom, or yaw/pitch in degrees as 40/10"),
        new("close", ParamKind.Text, "close on a part, a prop (face), a bone (Head) or a gradient by name, or near:x,y,z,r | box:x,y,z,x,y,z | x>0.1 | facing:up | faces:12,30-41; several words: all must hold"),
        new("clip", ParamKind.Text, "in this animation clip: a film of six frames, or those of `frame`"),
        new("frame", ParamKind.List, "which frames of the clip, one or more"),
        new("clay", ParamKind.Flag, "without colours: the form and its shading alone"),
        new("light", ParamKind.Text, "a level whose light it stands in (default: art.cfg [look] level)"),
        new("size", ParamKind.Number, "a cell's height in pixels (less when they are many)"),
        new("out", ParamKind.Text, "the .png to write (default: a new one under .noz/art/pictures)"),
    ];

    public static View[] ViewsOf(Args args, params string[] otherwise)
    {
        var names = args.List("view");
        return [.. (names.Length > 0 ? names : otherwise).Select(n => View.Parse(n.Replace('/', ',')))];
    }

    public static int HeightOf(Args args, int otherwise) => Math.Clamp((int)(args.Number("size") ?? otherwise), 48, 1500);

    // The clip's frames a call asks for, null at rest.
    public static float[]? Frames(Model model, Args args, int count)
    {
        if (args.Text("clip") is not { Length: > 0 } clip)
            return args.Has("frame") ? throw new ArtException("`frame` needs a `clip`") : null;
        var length = model.Clip(clip).FrameCount;
        var given = args.List("frame");
        if (given.Length > 0) return [.. given.Select(f => Text.Number(f, out var n) ? Math.Clamp(n, 0, length - 1) : throw new ArtException($"frame: `{f}` is not a number"))];
        if (count == 1) return [MathF.Round((length - 1) * 0.5f)];
        count = Math.Min(count, length);
        return [.. Enumerable.Range(0, count).Select(i => MathF.Round(i * (length - 1f) / Math.Max(count - 1, 1)))];
    }

    public static Lane LaneOf(Model model, string name, Args args, float[]? frames, bool[]? marked = null)
    {
        var clip = args.Text("clip");
        var props = !args.Has("props") || args.Flag("props");
        var close = args.Text("close") is { Length: > 0 } named ? new Choice(model.Source, named, model.Props) : null;
        var moments = (frames ?? [0f]).Select(frame =>
        {
            var surfaces = model.Pose(clip, frame, props);
            var points = close == null ? PointsOf(surfaces) : PointsOf(surfaces, close);
            if (close != null && args.Flag("alone")) surfaces = Only(surfaces, close);
            return new Moment(frames == null ? "" : FormattableString.Invariant($"{frame:0.#}"), surfaces, points);
        }).ToArray();
        return new Lane(name, model.Yaw, moments, marked);
    }

    public static Lane LaneOf(ISource source, string name, IEnumerable<Pick> moments) =>
        new(name, source.Yaw, [.. moments.Select(m => source.At(m.Time, $"{source.Course.Call(m.Time)} {m.Label}".TrimEnd()))]);

    public static Vector3[] PointsOf(IReadOnlyList<Surface> surfaces) => [.. surfaces.SelectMany(s => s.Indices.Select(i => s.Vertices[i].Position)).Distinct()];

    public static Vector3[] PointsOf(IReadOnlyList<Surface> surfaces, Choice choice)
    {
        var points = PointsOf(Only(surfaces, choice));
        return points.Length > 0 ? points : throw new ArtException("what is named is not drawn here");
    }

    private static List<Surface> Only(IReadOnlyList<Surface> surfaces, Choice choice)
    {
        var kept = new List<Surface>();
        foreach (var surface in surfaces)
        {
            if (surface.Faces == null)
            {
                if (choice.Props.Contains(surface.Name)) kept.Add(surface);
                continue;
            }
            var indices = new List<uint>();
            var faces = new List<int>();
            for (var t = 0; t < surface.Faces.Length; t++)
                if (surface.Faces[t] is >= 0 and var f && f < choice.Faces.Length && choice.Faces[f])
                {
                    indices.AddRange(surface.Indices.AsSpan(t * 3, 3));
                    faces.Add(f);
                }
            if (indices.Count > 0) kept.Add(surface with { Indices = [.. indices], Faces = [.. faces] });
        }
        return kept;
    }

    // ---- the sheet ----

    public List<List<Cell>> Rows()
    {
        var lanes = Apart ? [.. Lanes.Select(OnItsMiddle)] : Lanes;
        var film = lanes.Any(l => l.Moments.Length > 1);
        var cameras = Views.Select(v => Cameras(lanes, v)).ToArray();
        var distance = cameras.Max(c => c.Max(l => l.Distance));

        // Groups that stay together: a view's lanes side by side; in a film a lane's moments.
        var groups = new List<List<Seen>>();
        for (var v = 0; v < Views.Length; v++)
        {
            var from = cameras[v].Select(c => c with { Distance = distance }).ToArray();
            var aspects = lanes.Select((l, i) => from[i].AspectOf(l.Points)).ToArray();
            if (!Apart) Array.Fill(aspects, aspects.Max());
            string Name(int lane, string moment) => string.Join(' ', new[] { Views.Length > 1 || lanes.Length == 1 ? Views[v].Name : "", lanes[lane].Name, moment }.Where(t => t.Length > 0));
            if (film)
                for (var l = 0; l < lanes.Length; l++)
                    groups.Add([.. lanes[l].Moments.Select((m, i) => new Seen(l, i, i == 0 ? Name(l, m.Label) : m.Label, from[l] with { Target = from[l].Target + m.Shift }, aspects[l], lanes[l].Marked))]);
            else
                groups.Add([.. lanes.Select((l, i) => new Seen(i, 0, Name(i, l.Moments[0].Label), from[i], aspects[i], l.Marked))]);
        }
        if (!film)
            foreach (var extra in Extras)
                groups.Add([.. extra.Cells.Select(c => new Seen(c.Lane, 0, c.Label, extra.From, extra.Aspect, c.Marked))]);

        List<List<Seen>> rows;
        if (film) rows = groups;
        else if (groups.Count == 1 && lanes.Length > 1)
            rows = [.. Sheet.Flow([.. groups[0].Select(s => s.Aspect)], Height).Select(r => r.Select(i => groups[0][i]).ToList())];
        else rows = [.. Sheet.Flow([.. groups.Select(g => g.Sum(s => s.Aspect))], Height).Select(r => r.SelectMany(i => groups[i]).ToList())];
        var height = Sheet.CellHeight([.. rows.Select(r => (IReadOnlyList<float>)[.. r.Select(s => s.Aspect)])], Height);
        return [.. rows.Select(r => r.Select(s => (s, m: lanes[s.Lane].Moments[s.Moment])).Select(c => new Cell(c.s.Label, new Shot
        {
            Surfaces = c.m.Surfaces, Points = c.m.Points, Paths = c.m.Paths, Also = c.m.Also, From = c.s.From, Width = Math.Clamp((int)(height * c.s.Aspect), 32, 2048), Height = height, Marked = c.s.Marked, Clay = Clay,
        })).ToList())];
    }

    // A camera a lane: the same for all of them, but that things apart may be turned differently by
    // their import. A picture is as wide as its lane, so there only the height has to fit.
    private Viewpoint[] Cameras(Lane[] lanes, View view)
    {
        if (!Apart)
        {
            var aspect = 0f;
            var all = Viewpoint.Fit([.. lanes.SelectMany(l => l.Points)], view, lanes[0].Yaw, ref aspect);
            return [.. lanes.Select(_ => all)];
        }
        static Vector3 Turned(Vector3 p, float yaw) => Vector3.Transform(p, Matrix4x4.CreateRotationY(yaw * (MathF.PI / 180f)));
        var wide = 50f;
        var one = Viewpoint.Fit([.. lanes.SelectMany(l => l.Points.Select(p => Turned(p, -l.Yaw)))], view, 0f, ref wide);
        return [.. lanes.Select(l => one with { Target = Turned(one.Target, l.Yaw), Yaw = one.Yaw + l.Yaw })];
    }

    private static Lane OnItsMiddle(Lane lane)
    {
        var box = Box.Empty;
        foreach (var p in lane.Points) box = box.With(p);
        var move = Matrix4x4.CreateTranslation(-box.Middle.X, 0f, -box.Middle.Z);
        return lane with { Moments = [.. lane.Moments.Select(m => m with
        {
            Surfaces = [.. m.Surfaces.Select(s => s with { Vertices = Model.Moved(s.Vertices, move) })], Points = [.. m.Points.Select(p => Vector3.Transform(p, move))],
        })] };
    }
}
