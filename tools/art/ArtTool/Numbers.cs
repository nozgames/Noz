//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look numbers=true: the numbers of the vertices and faces that are close or named, on the picture where they
//  are seen and as a list, and the open edges there in their order. look what=x,y,z: which face lies there.
//  The numbers are the mesh's own file's, as `faces:` and `vertices:` take them; what it holds has its own.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public sealed class Numbers
{
    public static readonly Param Param = new("numbers", ParamKind.Text, "true, `vertices` or `faces`: the numbers of what is `close` or in `mark`, on the picture (faces yellow, open edges blue) and as a list, with the open edges' vertices in order");
    public static readonly Param What = new("what", ParamKind.Text, "x,y,z (more with `;`): which face lies there, its number, corners, colour and weights, and what the place is called; the picture goes close to it");

    private const int MostVertices = 600, MostFaces = 200, MostRims = 8;
    private static readonly Rgba32 Dark = new(20, 20, 24), Light = new(255, 255, 255), Yellow = new(255, 222, 90), Open = new(0, 225, 255), Line = new(30, 30, 36);

    private readonly bool _vertices, _faces;
    private readonly bool[] _chosen;                    // faces of the mesh itself
    private readonly MeshFace[] _all;
    private readonly HashSet<int> _corners;             // the chosen faces' vertices
    private readonly List<Rim> _rims;                   // those that come near
    private readonly HashSet<(int, int)> _open = [];
    private readonly int[] _loose;                      // vertices in no face, at the places that are named
    private readonly MeshFile _mesh;

    // spots: the places that were named, where vertices may lie that are in no face.
    public Numbers(Model model, string which, bool[] chosen, (Vector3 At, float Reach)[] spots)
    {
        (_vertices, _faces) = which.ToLowerInvariant() switch
        {
            "true" or "on" or "1" or "yes" or "all" => (true, true), "vertices" => (true, false), "faces" => (false, true),
            _ => throw new ArtException($"numbers: `{which}` is true, vertices or faces"),
        };
        _mesh = model.Whole.Holder;
        _all = [.. _mesh.Faces];
        _chosen = chosen[..Math.Min(chosen.Length, model.Whole.Own)];
        var used = new HashSet<int>(_all.SelectMany(f => f.Vertices));
        _loose = _vertices ? [.. Enumerable.Range(0, _mesh.Vertices.Count).Where(v => !used.Contains(v) && spots.Any(s => Vector3.Distance(s.At, _mesh.Vertices[v]) <= s.Reach))] : [];
        if (!_chosen.Contains(true) && _loose.Length == 0) throw new ArtException(chosen.Contains(true) ? "numbers: what is named is of a prop, whose numbers are its own file's: look at that mesh" : "numbers: no face and no vertex lies there");
        _corners = [.. Enumerable.Range(0, _chosen.Length).Where(f => _chosen[f]).SelectMany(f => _all[f].Vertices)];
        var box = Box.Empty;
        foreach (var v in _corners) box = box.With(_mesh.Vertices[v]);
        box = box.Grown(box.Size.Length() * 0.1f);
        _rims = [.. Rim.Of(_mesh).Where(r => r.Vertices.Any(v => Vector3.Clamp(_mesh.Vertices[v], box.Min, box.Max) == _mesh.Vertices[v]))];
        foreach (var rim in _rims)
            for (var i = 0; i < rim.Faces.Length; i++) _open.Add(MeshTopology.Key(rim.Vertices[i], rim.Vertices[(i + 1) % rim.Vertices.Length]));
    }

    // The view that shows most of them, and another where that shows much more.
    public View[] Views(Moment moment, float yaw)
    {
        const int Size = 200;
        if (moment.Surfaces.FirstOrDefault(s => s.Numbers == this) is not { Corners: { } corners } surface) return [View.Named[0]];
        var at = new Dictionary<int, Vector3>();
        foreach (var i in surface.Indices) if (_corners.Contains(corners[i])) at[corners[i]] = surface.Vertices[i].Position;
        var candidates = new List<View>();
        foreach (var pitch in new[] { 15f, -20f, 50f, -60f }) for (var turn = 0; turn < 360; turn += 30) candidates.Add(new View(FormattableString.Invariant($"{(turn > 180 ? turn - 360 : turn)},{pitch}"), turn, pitch));
        var seen = Parallel.Select(candidates, view =>
        {
            var aspect = 1f;
            var depths = new Depths(new Shot { Surfaces = moment.Surfaces, From = Viewpoint.Fit(moment.Points, view, yaw, ref aspect), Width = Size, Height = Size }, 1, (s, face) => s == surface ? face : -1);
            // Faces below 0 are vertices.
            var its = depths.Tag.Where(f => f >= 0 && f < _chosen.Length && _chosen[f]).GroupBy(f => f).Where(g => g.Count() >= 20).Select(g => g.Key).ToHashSet();
            foreach (var (v, p) in at) if (depths.Sees(depths.On(p))) its.Add(-1 - v);
            return (View: view, Its: its);
        }, most: 4);
        var first = seen.MaxBy(s => s.Its.Count);
        if (first.Its.Count == 0) return [View.Named[0]];
        var second = seen.MaxBy(s => s.Its.Except(first.Its).Count());
        return second.Its.Except(first.Its).Count() * 4 > first.Its.Count ? [first.View, second.View] : [first.View];
    }

    // ---- as a list ----

    // full: however many there are.
    public string Describe(bool full = false)
    {
        var (text, mostVertices, mostFaces) = (new StringBuilder(), full ? int.MaxValue : MostVertices, full ? int.MaxValue : MostFaces);
        if (_rims.Count == 0) text.Append("no open edge there\n");
        foreach (var rim in _rims.OrderBy(r => r.Vertices.Length).Take(MostRims))
            text.Append($"open edge, {(rim.Closed ? "goes round" : "ends")}, {Steps.Of(rim.Vertices.Length, "vertices")} in order: {rim.Listed()} ({Where.Of(_mesh, rim.Vertices)}{Seam(rim)})\n");
        if (_rims.Count > MostRims) text.Append($"and {_rims.Count - MostRims} longer ones\n");
        if (_loose.Length > 0) text.Append($"in no face, blue: {string.Join("  ", _loose.Take(mostVertices).Select(v => FormattableString.Invariant($"{v} {_mesh.Vertices[v].X:0.####},{_mesh.Vertices[v].Y:0.####},{_mesh.Vertices[v].Z:0.####}")))}{(_loose.Length > mostVertices ? $" and {_loose.Length - mostVertices} more" : "")}\n");
        if (_vertices && _corners.Count > 0)
        {
            text.Append($"vertices: {string.Join("  ", _corners.Order().Take(mostVertices).Select(v => FormattableString.Invariant($"{v}{(_mesh.NameOf(v) is { Length: > 0 } name ? $" {name}" : "")} {_mesh.Vertices[v].X:0.####},{_mesh.Vertices[v].Y:0.####},{_mesh.Vertices[v].Z:0.####}")))}");
            text.Append(_corners.Count > mostVertices ? $" and {_corners.Count - mostVertices} more: name less, or `full=true`\n" : "\n");
        }
        if (_faces && _chosen.Contains(true))
        {
            var faces = Enumerable.Range(0, _chosen.Length).Where(f => _chosen[f]).ToArray();
            text.Append($"faces: {string.Join("  ", faces.Take(mostFaces).Select(f => FormattableString.Invariant($"{f} ({string.Join(' ', _all[f].Vertices)}, {_all[f].Gradient} {_all[f].CornerTone(0):0.##})")))}");
            text.Append(faces.Length > mostFaces ? $" and {faces.Length - mostFaces} more: name less, or `full=true`\n" : "\n");
        }
        return text.ToString().TrimEnd();
    }

    // Two rims at one place are a piece that only touches the other.
    private string Seam(Rim rim)
    {
        var there = _rims.Where(r => r != rim).SelectMany(r => r.Vertices).Except(rim.Vertices).Select(v => _mesh.Vertices[v]).ToHashSet();
        var on = rim.Vertices.Count(v => there.Contains(_mesh.Vertices[v]));
        return on > 1 ? $"; {on} of them lie on another open edge's: weld joins them" : "";
    }

    // Which face lies at a place, and the place in words.
    public static string At(Model model, Vector3 at)
    {
        var (mesh, whole) = (model.Whole.Mesh, model.Whole);
        var faces = mesh.Faces.ToArray();
        var near = Choice.Nearest(mesh, faces, at, f => !whole.IsHidden(f));
        return near.Face < 0 ? "no face" : Of(model, near.Face, at, FormattableString.Invariant($", {near.Distance * 1000f:0.#} mm off"));
    }

    // All there is to say of a face of the whole, and of a place on it at rest.
    public static string Of(Model model, int which, Vector3? place, string off = "")
    {
        var (mesh, whole) = (model.Whole.Mesh, model.Whole);
        var faces = mesh.Faces.ToArray();
        var parts = mesh.Groups.SelectMany(g => g.Faces.Select(_ => g.Part ?? "")).ToArray();
        var (face, prop) = (faces[which], whole.PropOf(which));
        var at = place ?? mesh.Vertices[face.Vertices[0]];
        var first = prop?.First ?? 0;
        var words = new List<string> { FormattableString.Invariant($"{at.X:0.###},{at.Y:0.###},{at.Z:0.###}: {Where.Of(mesh, NearestCorners(face))}; face {which - first}{(prop != null ? $" of prop {prop.Value.Name}" : "")}{off}") };
        if (parts[which].Length > 0) words.Add("part " + parts[which]);
        words.Add(FormattableString.Invariant($"{face.Gradient} {face.CornerTone(0):0.##}"));
        if (face.Plane.Length > 0) words.Add("plane " + face.Plane);
        words.Add("faces " + Choice.Facing(Choice.Normal(mesh, face)));
        if (prop != null) return string.Join(", ", words);
        words.Add("corners " + string.Join("  ", face.Vertices.Select(v => FormattableString.Invariant($"{v} {mesh.Vertices[v].X:0.####},{mesh.Vertices[v].Y:0.####},{mesh.Vertices[v].Z:0.####}{Weights(v)}"))));
        var touching = Enumerable.Range(0, whole.Own).Where(f => f != which && faces[f].Vertices.Count(face.Vertices.Contains) > 1).ToArray();
        if (touching.Length > 0) words.Add("beside it " + Check.Listed(touching));
        return string.Join(", ", words);

        int[] NearestCorners(MeshFace of) => [of.Vertices.MinBy(v => Vector3.DistanceSquared(mesh.Vertices[v], at))];
        string Weights(int v) => mesh.WeightsOf(v) is { Length: > 0 } w ? " " + string.Join(' ', w.OrderByDescending(x => x.Weight).Take(3).Select(x => FormattableString.Invariant($"{MeshWhole.LastOf(x.Bone)} {x.Weight:0.##}"))) : "";
    }

    // ---- on the picture ----

    public static void Write(Shot shot)
    {
        if (shot.Surfaces.FirstOrDefault(s => s.Numbers != null) is not { Corners: { } corners } surface || shot.Game != null) return;
        surface.Numbers!.Write(shot, surface, corners);
    }

    private void Write(Shot shot, Surface surface, int[] corners)
    {
        var image = shot.Image!;
        var scale = shot.Height >= 560 ? 2 : 1;
        var depths = new Depths(shot, 1, (s, face) => s == surface ? face : -1);
        var on = new Dictionary<int, Vector3>();
        foreach (var i in surface.Indices) if (corners[i] >= 0 && !on.ContainsKey(corners[i])) on[corners[i]] = depths.On(surface.Vertices[i].Position);

        var drawn = new HashSet<(int, int)>();
        for (var f = 0; f < _chosen.Length; f++)
            for (var (v, k) = (_all[f].Vertices, 0); _chosen[f] && k < v.Length; k++)
                if (MeshTopology.Key(v[k], v[(k + 1) % v.Length]) is var edge && !_open.Contains(edge) && drawn.Add(edge)) Stroke(edge, Line, 1);
        foreach (var edge in _open) Stroke(edge, Open, scale);

        bool In(Vector3 p) => p.X >= 0f && p.Y >= 0f && p.X < image.Width && p.Y < image.Height;
        var dots = _corners.Concat(_rims.SelectMany(r => r.Vertices)).Distinct().Where(v => on.TryGetValue(v, out var p) && In(p) && depths.Sees(p)).ToArray();
        // No number on a vertex: which one is meant would be hidden by it.
        var points = _vertices ? dots.Select(v => new Vector2(on[v].X, on[v].Y)).ToArray() : [];
        var tags = new Tags(image, scale, points);
        if (_vertices)
        {
            var rim = _rims.SelectMany(r => r.Vertices).ToHashSet();
            foreach (var v in dots.OrderBy(v => rim.Contains(v) ? 0 : 1).ThenBy(v => v)) tags.Put(_mesh.NameOf(v) is { Length: > 0 } name ? name : $"{v}", new Vector2(on[v].X, on[v].Y), Dark, rim.Contains(v) ? Open : Light, 3 * scale);
            foreach (var p in points) Letters.Fill(image, (int)p.X - scale, (int)p.Y - scale, 2 * scale + 1, 2 * scale + 1, Light);
            // Under the skin or in the air: seen through whatever is before them.
            foreach (var (v, p) in _loose.Select(v => (v, depths.On(_mesh.Vertices[v]))))
            {
                if (!In(p)) continue;
                Letters.Fill(image, (int)p.X - 2 * scale, (int)p.Y - 2 * scale, 4 * scale + 1, 4 * scale + 1, Open);
                tags.Put($"{v}", new Vector2(p.X, p.Y), Dark, Open, 4 * scale);
            }
        }
        if (_faces)
        {
            var sums = new Dictionary<int, (Vector2 Sum, int Count)>();
            for (var i = 0; i < depths.Tag.Length; i++)
                if (depths.Tag[i] is >= 0 and var f && f < _chosen.Length && _chosen[f])
                    sums[f] = sums.GetValueOrDefault(f) is var s ? (s.Sum + new Vector2(i % depths.Wide, i / depths.Wide), s.Count + 1) : default;
            var middles = sums.Where(s => s.Value.Count >= 12).OrderByDescending(s => s.Value.Count).ToDictionary(s => s.Key, s => s.Value.Sum / s.Value.Count);
            // Its middle may lie beside it, or under something.
            var best = middles.Keys.ToDictionary(f => f, _ => (At: default(Vector2), Far: float.MaxValue));
            for (var i = 0; i < depths.Tag.Length; i++)
                if (middles.TryGetValue(depths.Tag[i], out var m) && new Vector2(i % depths.Wide, i / depths.Wide) is var p && Vector2.DistanceSquared(p, m) is var far && far < best[depths.Tag[i]].Far) best[depths.Tag[i]] = (p, far);
            foreach (var f in middles.Keys) tags.Put($"{f}", best[f].At, Yellow, Dark, 0);
        }
        if (tags.Without > 0)
        {
            var words = $"{tags.Without} numbers had no room: name less, or size=";
            Letters.Fill(image, 0, image.Height - Letters.High - 4, Letters.Width(words, 1) + 6, Letters.High + 4, Dark);
            Letters.Draw(image, 3, image.Height - Letters.High - 1, words, 1, Light);
        }

        // Where it is seen.
        void Stroke((int A, int B) edge, Rgba32 ink, int thick)
        {
            if (!on.TryGetValue(edge.A, out var a) || !on.TryGetValue(edge.B, out var b)) return;
            var steps = Math.Clamp((int)Vector2.Distance(new Vector2(a.X, a.Y), new Vector2(b.X, b.Y)), 1, 4096);
            for (var i = 0; i <= steps; i++)
            {
                var t = i / (float)steps;
                var p = new Vector3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, 1f / ((1f - t) / a.Z + t / b.Z));
                if (In(p) && depths.Sees(p)) Letters.Fill(image, (int)p.X - thick / 2, (int)p.Y - thick / 2, thick, thick, ink);
            }
        }
    }
}

// Words at points of a picture, none over another and none on a point.
internal sealed class Tags(Image<Rgba32> image, int scale, Vector2[] points)
{
    private readonly List<RectInt> _taken = [];
    public int Without { get; private set; }            // had no room

    // As near to its point as there is room, a line to it where that is not beside it.
    public void Put(string text, Vector2 at, Rgba32 ground, Rgba32 ink, int gap)
    {
        var (w, h) = (Letters.Width(text, scale) + 2 * scale, Letters.High * scale + scale);
        for (var ring = 0; ring < 7; ring++)
            for (var way = 0; way < (ring == 0 && gap == 0 ? 1 : 12); way++)
            {
                var (sin, cos) = MathF.SinCos((way * 30f - 30f) * (MathF.PI / 180f));
                var out_ = ring == 0 && gap == 0 ? 0f : gap + ring * 9f * scale;
                var middle = at + new Vector2(cos * (out_ + (gap + ring > 0 ? w * 0.5f : 0f)), sin * (out_ + (gap + ring > 0 ? h * 0.5f : 0f)));
                var box = new RectInt((int)(middle.X - w * 0.5f), (int)(middle.Y - h * 0.5f), w, h);
                if (box.X < 0 || box.Y < Sheet.Band || box.X + w > image.Width || box.Y + h > image.Height) continue;
                if (_taken.Exists(o => box.X < o.X + o.Width && o.X < box.X + w && box.Y < o.Y + o.Height && o.Y < box.Y + h)) continue;
                if (points.Any(p => p.X >= box.X - scale && p.X <= box.X + w + scale && p.Y >= box.Y - scale && p.Y <= box.Y + h + scale)) continue;
                _taken.Add(box);
                if (ring > 0) Timeline.Stroke(image, at.X, at.Y, Math.Clamp(at.X, box.X, box.X + w), Math.Clamp(at.Y, box.Y, box.Y + h), ground, 1);
                Letters.Fill(image, box.X, box.Y, w, h, ground);
                Letters.Draw(image, box.X + scale, box.Y + scale, text, scale, ink);
                return;
            }
        Without++;
    }
}
