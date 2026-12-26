//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look 0066 at=420,310: what lies under a pixel of a picture this tool made: the face with its plane, colour and bones,
//  where that place is at rest, and what lies behind it. The program remembers what stood in its last pictures, and
//  from where each was seen; a picture of a program before it has to be made again.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class AtPixel
{
    // Positions alone: a posed mesh is drawn with four times as much.
    private sealed record Posed(Vector3[] At, uint[] Indices, int[] Faces, int[]? Corners, Model Model);
    private sealed record Piece(string Label, RectInt Box, Viewpoint From, float Zoom, Posed[] Posed);
    private sealed record Kept(string File, Piece[] Pieces, long Bytes);

    private readonly record struct Hit(float Far, Posed Of, int Triangle, float U, float V);

    private const long Most = 128L << 20;               // bytes, about: of the positions, and of each mesh once
    private const int OfFace = 500;
    private const int Behind = 5;
    private static readonly List<Kept> _kept = [];       // the newest last
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Model, Model> Bare = [];      // of each its faces alone: all that was worked out of it would stay with the picture

    // What a sheet shows, as it was laid out.
    public static void Keep(string file, IReadOnlyList<IReadOnlyList<Cell>> rows)
    {
        var known = new Dictionary<Surface, Posed>(ReferenceEqualityComparer.Instance);
        var bytes = 0L;
        Posed Of(Surface s)
        {
            if (known.TryGetValue(s, out var its)) return its;
            bytes += s.Vertices.Length * 12L;
            return known[s] = new Posed(Array.ConvertAll(s.Vertices, v => v.Position), s.Indices, s.Faces!, s.Corners, Bare.GetValue(s.Model!, m => m.Alone()));
        }
        Piece[] pieces = [.. Sheet.Laid(rows).Where(l => l.Cell.Shot.Game == null && l.Cell.Shot.Surfaces.Any(s => s.Model != null)).Select(l =>
            new Piece(l.Cell.Label, l.Box, l.Cell.Shot.From, l.Cell.Shot.Zoom, [.. l.Cell.Shot.Surfaces.Where(s => s is { Model: not null, Faces: not null }).Select(Of)]))];
        lock (_kept)
        {
            _kept.RemoveAll(k => k.File.Equals(file, StringComparison.OrdinalIgnoreCase));
            _kept.Add(new Kept(file, pieces, bytes));
            while (_kept.Count > 1 && Bytes > Most) _kept.RemoveAt(0);
        }
    }

    private static long Bytes => _kept.Sum(k => k.Bytes) + _kept.SelectMany(k => k.Pieces).SelectMany(p => p.Posed).Select(p => p.Model).Distinct().Sum(m => (long)m.Whole.Mesh.FaceCount * OfFace);

    // How many meshes its pictures hold.
    public static int Meshes { get { lock (_kept) return _kept.SelectMany(k => k.Pieces).SelectMany(p => p.Posed).Select(p => p.Model).Distinct().Count(); } }

    public static string Said(string file, string name, string[] places)
    {
        Kept? kept;
        lock (_kept) kept = _kept.Find(k => k.File.Equals(file, StringComparison.OrdinalIgnoreCase));
        if (kept == null) throw new ArtException($"at: what stood in {name} is no longer remembered, or this tool didn't make it: make the same call once more, and ask of that picture");
        if (kept.Pieces.Length == 0) throw new ArtException($"at: in {name} stands no mesh seen by this tool's own camera: only of those it can say what lies there");
        return string.Join("\n", places.Select(p => One(kept, name, p)));
    }

    private static string One(Kept kept, string name, string place)
    {
        if (place.Split(',') is not [var a, var b] || !Text.Number(a, out var x) || !Text.Number(b, out var y)) throw new ArtException($"at: `{place}` is no pixel of {name}, x,y from its upper left corner; several with `;`");
        var start = FormattableString.Invariant($"{name} at {x:0},{y:0}");
        if (Array.Find(kept.Pieces, p => x >= p.Box.X && y >= p.Box.Y && x < p.Box.X + p.Box.Width && y < p.Box.Y + p.Box.Height) is not { } piece)
            return $"{start}: no mesh is shown there; they are in {string.Join("  ", kept.Pieces.Take(12).Select(p => $"{(p.Label.Length > 0 ? $"\"{p.Label}\" " : "")}{p.Box.X},{p.Box.Y} to {p.Box.X + p.Box.Width},{p.Box.Y + p.Box.Height}"))}";
        if (piece.Label.Length > 0) start += $", in \"{piece.Label}\"";
        var hits = Hits(piece, x + 0.5f - piece.Box.X, y + 0.5f - piece.Box.Y);
        if (hits.Count == 0) return $"{start}: nothing but the ground";
        var text = $"{start}: {Words(hits[0])}";
        var rest = hits.Skip(1).DistinctBy(h => (h.Of.Model, h.Of.Faces[h.Triangle])).Where(h => h.Of.Faces[h.Triangle] != hits[0].Of.Faces[hits[0].Triangle] || h.Of.Model != hits[0].Of.Model).ToArray();
        return text + (rest.Length == 0 ? "\n   behind it nothing" : $"\n   behind it: {string.Join("; ", rest.Take(Behind).Select(h => $"{Short(h)}, {SheetUnlike.Cm(h.Far - hits[0].Far)}"))}{(rest.Length > Behind ? $"; and {rest.Length - Behind} more" : "")}");
    }

    private static List<Hit> Hits(Piece piece, float x, float y)
    {
        var from = piece.From;
        from.Axes(out var right, out var up);
        var scale = piece.Box.Height * 0.5f / MathF.Tan(Viewpoint.FieldOfView * 0.5f) * piece.Zoom;
        var eye = from.Target + from.ToEye * from.Distance;
        var way = Vector3.Normalize(-from.ToEye + right * ((x - piece.Box.Width * 0.5f) / scale) - up * ((y - piece.Box.Height * 0.5f) / scale));
        var hits = new List<Hit>();
        foreach (var its in piece.Posed)
            for (var t = 0; t < its.Faces.Length; t++)
            {
                if (its.Faces[t] < 0) continue;
                var a = its.At[its.Indices[t * 3]];
                var (ab, ac) = (its.At[its.Indices[t * 3 + 1]] - a, its.At[its.Indices[t * 3 + 2]] - a);
                var p = Vector3.Cross(way, ac);
                var det = Vector3.Dot(ab, p);
                if (MathF.Abs(det) < 1e-14f) continue;
                var s = eye - a;
                var u = Vector3.Dot(s, p) / det;
                var q = Vector3.Cross(s, ab);
                var v = Vector3.Dot(way, q) / det;
                var far = Vector3.Dot(ac, q) / det;
                if (u >= 0f && v >= 0f && u + v <= 1f && far > 1e-3f) hits.Add(new Hit(far, its, t, u, v));
            }
        hits.Sort((a, b) => a.Far.CompareTo(b.Far));
        return hits;
    }

    // At rest, in the numbers of its file, as `near:` takes them; null: its import cut the mesh, so no drawn corner is one of the file's.
    private static Vector3? AtRest(Hit hit)
    {
        if (hit.Of.Corners is not { } corners) return null;
        var mesh = hit.Of.Model.Whole.Mesh;
        Vector3 At(int k) => mesh.Vertices[corners[hit.Of.Indices[hit.Triangle * 3 + k]]];
        return At(0) * (1f - hit.U - hit.V) + At(1) * hit.U + At(2) * hit.V;
    }

    private static string Words(Hit hit)
    {
        var (model, face) = (hit.Of.Model, hit.Of.Faces[hit.Triangle]);
        var its = Numbers.Of(model, face, AtRest(hit));
        return $"{model.Name}, {its}{(Shares(hit) is { Length: > 0 } shares ? $"; there it hangs on {shares}" : "")}";
    }

    private static string Short(Hit hit)
    {
        var (whole, face) = (hit.Of.Model.Whole, hit.Of.Faces[hit.Triangle]);
        var prop = whole.PropOf(face);
        var its = whole.Mesh.Faces.ElementAt(face);
        return $"face {face - (prop?.First ?? 0)}{(prop is { } p ? $" of prop {p.Name}" : "")} ({string.Join(", ", new[] { whole.JointOf([face]) is { Length: > 0 } bone ? Where.Said(bone) : "", its.Plane.Length > 0 ? its.Plane : its.Gradient }.Where(w => w.Length > 0))})";
    }

    // Of the very place, not of the face's corners.
    private static string Shares(Hit hit)
    {
        if (hit.Of.Corners is not { } corners) return "";
        var mesh = hit.Of.Model.Whole.Mesh;
        var sums = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (k, part) in new[] { (0, 1f - hit.U - hit.V), (1, hit.U), (2, hit.V) })
            foreach (var w in mesh.WeightsOf(corners[hit.Of.Indices[hit.Triangle * 3 + k]]) ?? []) sums[w.Bone] = sums.GetValueOrDefault(w.Bone) + w.Weight * part;
        return string.Join(", ", sums.Where(s => s.Value >= 0.005f).OrderByDescending(s => s.Value).Select(s => FormattableString.Invariant($"{MeshWhole.LastOf(s.Key)} {s.Value:0.##}")));
    }
}
