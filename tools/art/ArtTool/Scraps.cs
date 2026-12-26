//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two more borders that aren't clean:
//
//      scraps   a plane that lies in single faces among others that look the same way: its border runs zigzag through one form. What a triangle's
//               name leaves behind when its neighbours lose theirs
//      slit     an open edge that goes round a gap many times as long as it is wide, where two parts meet: what is behind it shines through
//
//  A plane in two or four pieces is a pair of temples, and an open edge round something wide is a sleeve's end.
//

using System.Numerics;

namespace NoZ.Art;

public sealed partial class RoughBorders
{
    private const int Pieces = 8;                       // in so many a plane lies in scraps; a sound one has 1 to 4, a wing's feathers 14
    private const float Share = 0.25f;                  // of its faces, that lie alone or by two; those feathers 0.12
    private const float Flat = 20f;                     // degrees between a scrap and what lies beside it: one form
    private const float SlitWide = 0.00045f, SlitMost = 0.004f, SlitLong = 0.016f;  // of the height: 0.8 mm (less is shut), 7 mm, 3 cm
    private const float SlitThin = 6f;                  // times as long as wide

    private IEnumerable<Rough> Scraps()
    {
        foreach (var name in _inner.SelectMany(e => new[] { _plane[e.F], _plane[e.G] }).Concat(_plane).Where(p => p.Length > 0).Distinct().Order(StringComparer.Ordinal).ToArray())
        {
            var pieces = PiecesOf(_plane, name);
            if (pieces.Count < Pieces) continue;
            var small = pieces.Where(p => p.Count <= 2 && Alone(p)).SelectMany(p => p).ToArray();
            if (small.Length < Share * pieces.Sum(p => p.Count)) continue;
            // What it all but goes round is its own as well.
            var (plane, taken) = ((string[])_plane.Clone(), new List<int>());
            for (var more = true; more;)
            {
                more = false;
                foreach (var f in Enumerable.Range(0, plane.Length).Where(f => _round[f].Length > 0 && plane[f] != name))
                {
                    var beside = Sides(f).SelectMany(e => _edges[e]).Where(g => g != f && plane[g] == name).Distinct().ToArray();
                    if (beside.Length * 2 < _round[f].Length || !beside.All(g => Like(f, g))) continue;
                    (plane[f], more) = (name, true);
                    taken.Add(f);
                }
            }
            var worst = small.MaxBy(f => _areas[f].Length());
            yield return new Rough(RoughKind.Scraps, name, "", Choice.Middle(_mesh, _faces[worst]), MathF.Sqrt(small.Sum(f => _areas[f].Length())), 0f, pieces.Count, PiecesOf(plane, name).Count < pieces.Count ? $"plane {Check.Listed(taken, 400)} to={name}" : "") { Faces = [.. taken] };
        }

        bool Like(int f, int g) => _faces[f].Gradient == _faces[g].Gradient && Leaks.Angle(Unit(_areas[f]), Unit(_areas[g])) < Flat;
        // Half of what lies beside it at least looks its way, in its colour, and one sees the border all the same.
        bool Alone(List<int> piece)
        {
            var beside = piece.SelectMany(f => Sides(f).SelectMany(e => _edges[e]).Where(g => !piece.Contains(g)).Select(g => (F: f, G: g))).ToArray();
            return beside.Length > 0 && beside.Count(b => Like(b.F, b.G) && _seen(b.F, b.G)) * 2 >= beside.Length;
        }
    }

    private List<List<int>> PiecesOf(string[] plane, string name)
    {
        var (left, pieces) = (Enumerable.Range(0, plane.Length).Where(f => plane[f] == name && _round[f].Length > 0).ToHashSet(), new List<List<int>>());
        while (left.Count > 0)
        {
            var piece = new List<int> { left.First() };
            left.Remove(piece[0]);
            for (var i = 0; i < piece.Count; i++)
                foreach (var next in Sides(piece[i]).SelectMany(e => _edges[e])) if (left.Remove(next)) piece.Add(next);
            pieces.Add(piece);
        }
        return pieces;
    }

    private IEnumerable<Rough> Slits()
    {
        // Open edges the way their face goes round, from corner to corner.
        var next = new Dictionary<int, Stack<(int To, int Face)>>();
        foreach (var ((a, b), its) in _edges)
        {
            if (its is not [var f]) continue;
            var forth = Enumerable.Range(0, _round[f].Length).Any(i => _round[f][i] == a && _round[f][(i + 1) % _round[f].Length] == b);
            var (from, to) = forth ? (a, b) : (b, a);
            if (!next.TryGetValue(from, out var ways)) next[from] = ways = new();
            ways.Push((to, f));
        }
        foreach (var start in next.Keys.Order())
        {
            // Where a way comes back to a corner it has been at, what lies between is one gap, and the way goes on from there.
            var (path, faces) = (new List<int> { start }, new List<int>());
            while (next.TryGetValue(path[^1], out var ways) && ways.TryPop(out var step))
            {
                faces.Add(step.Face);
                var at = path.IndexOf(step.To);
                if (at < 0) { path.Add(step.To); continue; }
                if (Slit(path[at..], faces[at..]) is { } slit) yield return slit;
                path.RemoveRange(at + 1, path.Count - at - 1);
                faces.RemoveRange(at, faces.Count - at);
            }
        }
    }

    private Rough? Slit(List<int> round, List<int> faces)
    {
        if (round.Count < 3) return null;
        var middle = round.Aggregate(Vector3.Zero, (sum, p) => sum + _points[p]) / round.Count;
        var (area, way) = (Vector3.Zero, 0f);
        for (var i = 0; i < round.Count; i++)
        {
            var (a, b) = (_points[round[i]], _points[round[(i + 1) % round.Count]]);
            area += Vector3.Cross(a - middle, b - middle) * 0.5f;
            way += Vector3.Distance(a, b);
        }
        var length = round.Max(a => round.Max(b => Vector3.Distance(_points[a], _points[b])));
        var wide = 2f * area.Length() / MathF.Max(way, 1e-9f);
        if (wide < SlitWide * _height || wide > SlitMost * _height || length < SlitLong * _height || length < SlitThin * wide) return null;
        // The faces' own border goes the other way round than a gap in them: a strap's end is no slit.
        if (Vector3.Dot(area, faces.Distinct().Aggregate(Vector3.Zero, (sum, f) => sum + _areas[f])) >= 0f) return null;
        var names = faces.Select(f => _plane[f]).Where(p => p.Length > 0).Distinct().Take(2).ToArray();
        return new Rough(RoughKind.Slit, names.FirstOrDefault() ?? "", names.Length > 1 ? names[1] : "", middle, length, wide * 1000f, round.Count, $"fill {Check.Listed(faces.Distinct(), 400)}");
    }
}
