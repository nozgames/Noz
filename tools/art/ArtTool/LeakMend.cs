//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The step that makes a leak even again (LeakRows): tried on the mesh, and told only when it did. Its numbers are those
//  of the file it is done on, a prop's own.
//

using System.Numerics;
using IslandMap = MeshConvert.IslandMap;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class LeakMend
{
    private const float BentMost = LeakRows.BentMost, LeastShare = 0.03f, TurnSaves = 0.85f;
    private const int PlanesMost = 8;

    public readonly string File;                        // the file the faces are in
    public readonly bool Ours;                          // its numbers are the mesh's: a step can be named
    private readonly MeshFile _mesh;
    private readonly int _first;                        // its first face's number in the whole
    private readonly Leaks _leaks;
    private readonly MeshFace[] _faces;
    private readonly Vector3[] _areas;                  // each face's normal, its area long
    private readonly float _middle;
    private readonly Dictionary<int, int[]> _parts = [];

    public int[]? Made { get; private set; }            // what the last step sought makes of it: a number a face of the island, the same for those that stay one
    public bool Seam { get; private set; }              // of the last step sought: only a border down the middle of the body would part it

    public string Why { get; private set; } = "";       // of the last step sought: it evens the light, but would look worse than the leak

    public LeakMend(Model model, int face)
    {
        var held = model.Whole.PropOf(face);
        (_mesh, _first) = (model.Source, 0);
        if (held is { } piece)
        {
            _first = piece.First;
            var at = Array.IndexOf(model.Whole.Props, piece);
            _mesh = at >= 0 ? model.Source.PropBindings[at].Mesh : new MeshFile { File = piece.File };
        }
        _faces = [.. _mesh.Faces];
        var local = face - _first;
        File = (uint)local < (uint)_faces.Length && _faces[local].File is { } written ? written : held?.File ?? model.File;
        // A kit's or a variant's faces are numbered otherwise where they are written.
        Ours = _faces.Length > 0 && !Array.Exists(_faces, f => f.File is { } other && !MeshFile.SamePath(other, _mesh.File ?? File));
        _leaks = new Leaks(_mesh);
        _areas = [.. _faces.Select(f => MeshFile.IsFaceUsable(f, _mesh.Vertices.Count) ? Choice.Area(_mesh, f) * 0.5f : Vector3.Zero)];
        _middle = MeshMiddle.Of(_mesh.Vertices);
    }

    // As it was made, for a face of the same file, with nothing sought yet: what it reads is shared, so several may seek at once.
    private LeakMend(LeakMend of, int face)
    {
        (_mesh, _first, _faces, _leaks, _areas, _middle, Ours) = (of._mesh, of._first, of._faces, of._leaks, of._areas, of._middle, of.Ours);
        var local = face - _first;
        File = (uint)local < (uint)_faces.Length && _faces[local].File is { } written ? written : of.File;
    }

    public LeakMend For(int face) => new(this, face);

    public MeshFile Mesh => _mesh;
    public Leaks Leaks => _leaks;
    public int[] Own(IEnumerable<int> faces) => [.. faces.Select(f => f - _first)];

    // How far each face of an island looks off the light they get at rest; 180: it faces no way.
    private static float Off(Leaks leaks, Vector3[] areas, IEnumerable<int> faces, out bool noWay)
    {
        var (sum, size, off) = (Vector3.Zero, 0f, 0f);
        foreach (var f in faces) (sum, size) = (sum + areas[f], size + areas[f].Length());
        var way = MeshIslands.Normal((sum, size));
        noWay = way == Vector3.Zero;
        if (noWay) return size;
        foreach (var f in faces) if (areas[f].Length() is > 1e-12f and var area && Leaks.Angle(areas[f] / area, way) > BentMost) off += area;
        return off;
    }

    private float Off(Leaks leaks, int[] its) => its.GroupBy(f => leaks.Of[f]).Where(g => g.Key >= 0).Sum(g => Off(leaks, _areas, leaks.Islands[g.Key], out _));

    // The parts an island falls in: by plane where it has several, else by the way its faces look. Each face's of `its`, 0 the largest.
    public int[] Parts(int island) => _parts.TryGetValue(island, out var known) ? known : _parts[island] = Parted(island);

    private int[] Parted(int island)
    {
        var its = _leaks.Islands[island];
        var planes = its.Select(f => _faces[f].Plane).ToArray();
        int[] part;
        if (planes.Distinct().Count() > 1)
        {
            var names = planes.Distinct().ToList();
            part = [.. planes.Select(p => names.IndexOf(p))];
        }
        else if ((Halves(its) ?? Rows(its)) is { } along) part = along;
        else
        {
            _noGrid.Add(island);
            part = Split(its);
        }
        var size = part.Zip(its, (p, f) => (p, Area: _areas[f].Length())).GroupBy(p => p.p).OrderByDescending(g => g.Sum(x => x.Area)).Select(g => g.Key).ToList();
        return [.. part.Select(p => size.IndexOf(p))];
    }

    private const float Near = 1e-3f;                   // m

    // An edge on the body's middle plane whose two sides are alike, the bridge of a nose: a border along it draws a seam down a face.
    // Two planes that have names of their own are two on purpose.
    private bool OnMiddle((int A, int B) edge, List<int> sides)
    {
        if (sides.Count != 2 || MathF.Abs(_mesh.Vertices[edge.A].X - _middle) > Near || MathF.Abs(_mesh.Vertices[edge.B].X - _middle) > Near) return false;
        var (f, g) = (_faces[sides[0]], _faces[sides[1]]);
        var (a, b) = (_areas[sides[0]], _areas[sides[1]]);
        return f.Plane == g.Plane && f.Gradient == g.Gradient && IslandMap.Angle(a, new Vector3(-b.X, b.Y, b.Z)) < 10f;
    }

    // The two sides of the middle, where an island goes over it by edges alone and each side is even by itself.
    private int[]? Halves(int[] its)
    {
        if (_leaks.Edges.Any(e => _leaks.Of[e.Value[0]] == _leaks.Of[its[0]] && OnMiddle(e.Key, e.Value))) return null;
        var part = new int[its.Length];
        for (var i = 0; i < its.Length; i++)
        {
            var (low, high) = (float.MaxValue, float.MinValue);
            foreach (var v in _faces[its[i]].Vertices) (low, high) = (MathF.Min(low, _mesh.Vertices[v].X - _middle), MathF.Max(high, _mesh.Vertices[v].X - _middle));
            if (low < -Near && high > Near) return null;
            part[i] = high > Near ? 1 : 0;
        }
        if (part.Distinct().Count() < 2) return null;
        var whole = Off(_leaks, _areas, its, out _);
        return Enumerable.Range(0, 2).Sum(p => Off(_leaks, _areas, its.Where((_, i) => part[i] == p), out _)) < whole * 0.1f ? part : null;
    }

    // How much of a set of faces is off its own light, of 100; 180: it faces no way.
    private float Bad(IEnumerable<int[]> parts) => parts.Max(mine =>
    {
        var off = Off(_leaks, _areas, mine, out var noWay);
        return noWay ? 180f : off / MathF.Max(mine.Sum(f => _areas[f].Length()), 1e-12f) * 100f;
    });

    private const float BadMost = 5f;

    // ---- along the rows of quads ----

    // Where the faces are a grid, along its rows from border to border: one long line after the other, each the one that leaves the planes
    // truest, and what is done on one side of the body done on the other. null: there is no grid, or its rows don't do it.
    private int[]? Rows(int[] its)
    {
        var inside = its.ToHashSet();
        var edges = _leaks.Edges.Where(e => e.Value.Count == 2 && inside.Contains(e.Value[0]) && inside.Contains(e.Value[1])).ToDictionary(e => e.Key, e => e.Value);
        var middle = edges.Where(e => OnMiddle(e.Key, e.Value)).Select(e => e.Key).ToHashSet();
        var around = new Dictionary<int, List<int>>();
        foreach (var f in its) foreach (var v in _faces[f].Vertices) if (around.TryGetValue(v, out var there)) there.Add(f); else around[v] = [f];
        var at = new Dictionary<int, List<(int A, int B)>>();
        foreach (var e in edges.Keys) foreach (var v in new[] { e.A, e.B }) if (at.TryGetValue(v, out var there)) there.Add(e); else at[v] = [e];
        // Inside the grid: four quads round it, and nothing else.
        bool Grid(int v) => at.TryGetValue(v, out var there) && there.Count == 4 && around[v].Count == 4 && around[v].All(f => _faces[f].Vertices.Length == 4);
        bool Open(int v) => !at.TryGetValue(v, out var there) || there.Count < around[v].Count;     // on the island's border

        var lines = new List<HashSet<(int A, int B)>>();
        var done = new HashSet<(int, int)>();
        foreach (var first in edges.Keys)
        {
            if (!done.Add(first) || middle.Contains(first)) continue;
            var (line, sound) = (new HashSet<(int, int)> { first }, true);
            foreach (var start in new[] { first.A, first.B })
                for (var (v, e) = (start, first); sound; )
                {
                    if (Open(v)) break;
                    if (!Grid(v)) { sound = false; break; }
                    var next = at[v].Find(n => n != e && !edges[n].Intersect(edges[e]).Any());
                    if (next == default) { sound = false; break; }
                    if (!line.Add(next)) break;         // round and closed
                    done.Add(next);
                    (v, e) = (next.A == v ? next.B : next.A, next);
                }
            if (sound && !line.Overlaps(middle)) lines.Add(line);
        }
        if (lines.Count == 0) return null;

        // Its like on the other side goes with it.
        var places = new Dictionary<(int, int, int), int>();
        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Round(p.X * 500f), (int)MathF.Round(p.Y * 500f), (int)MathF.Round(p.Z * 500f));
        foreach (var v in around.Keys) places.TryAdd(Cell(_mesh.Vertices[v]), v);
        int Over(int v) => _mesh.Vertices[v] is var p && places.TryGetValue(Cell(new Vector3(2f * _middle - p.X, p.Y, p.Z)), out var there) ? there : -1;
        var cuts = new List<HashSet<(int A, int B)>>();
        foreach (var line in lines)
        {
            var both = line.Select(e => MeshIslands.Key(Over(e.A), Over(e.B))).ToArray();
            var cut = lines.Find(l => l.SetEquals(both)) is { } twin ? line.Union(twin).ToHashSet() : line;
            if (!cuts.Exists(c => c.SetEquals(cut))) cuts.Add(cut);
        }

        var beside = its.ToDictionary(f => f, _ => new List<(int To, (int, int) Edge)>());
        foreach (var (e, two) in edges) { beside[two[0]].Add((two[1], e)); beside[two[1]].Add((two[0], e)); }
        List<int[]> Pieces(HashSet<(int A, int B)> apart)
        {
            var (pieces, seen) = (new List<int[]>(), new HashSet<int>());
            foreach (var f in its)
            {
                if (!seen.Add(f)) continue;
                var piece = new List<int> { f };
                for (var i = 0; i < piece.Count; i++) foreach (var (to, e) in beside[piece[i]]) if (!apart.Contains(e) && seen.Add(to)) piece.Add(to);
                pieces.Add([.. piece]);
            }
            return pieces;
        }
        // m2 that look another way than their plane, and what a metre of line costs.
        float Untrue(List<int[]> pieces) => pieces.Sum(p =>
        {
            var sum = p.Aggregate(Vector3.Zero, (s, f) => s + _areas[f]);
            return p.Sum(f => _areas[f].Length()) - sum.Length();
        });
        float Long(IEnumerable<(int A, int B)> line) => line.Sum(e => Vector3.Distance(_mesh.Vertices[e.A], _mesh.Vertices[e.B]) * (1f - TurnSaves * MathF.Min(1f, IslandMap.Angle(_areas[edges[e][0]], _areas[edges[e][1]]) / 30f)));

        var (made, all) = (new HashSet<(int A, int B)>(), its.Sum(f => _areas[f].Length()));
        var now = Pieces(made);
        while (Bad(now) >= BadMost)
        {
            var (best, least, its_) = (default(HashSet<(int, int)>), float.MaxValue, now);
            foreach (var cut in cuts)
            {
                if (cut.IsSubsetOf(made)) continue;
                var pieces = Pieces([.. made, .. cut]);
                if (pieces.Count <= now.Count || pieces.Count > PlanesMost || pieces.Exists(p => p.Sum(f => _areas[f].Length()) < LeastShare * all)) continue;
                var cost = Untrue(pieces) + IslandMap.LineCost * Long(cut.Except(made));
                if (cost < least) (best, least, its_) = (cut, cost, pieces);
            }
            if (best == null) return null;
            made.UnionWith(best);
            now = its_;
        }
        if (now.Count < 2) return null;
        var part = now.SelectMany((p, i) => p.Select(f => (f, i))).ToDictionary(x => x.f, x => x.i);
        return [.. its.Select(f => part[f])];
    }

    // ---- elsewhere ----

    // Where the middle has to stay whole one side is parted, and the other as it; what lies on both sides of the middle is one.
    private int[] Split(int[] its)
    {
        var inside = its.ToHashSet();
        if (!_leaks.Edges.Any(e => inside.Contains(e.Value[0]) && OnMiddle(e.Key, e.Value)) || Twins(its) is not { } twins) return SplitOf(its, p => p, its);
        int[] half = [.. Enumerable.Range(0, its.Length).Where(i => twins[i] == i || Choice.Middle(_mesh, _faces[its[i]]).X > _middle)];
        if (half.Length < 2 || half.Count(i => twins[i] != i) * 2 + half.Count(i => twins[i] == i) != its.Length) return SplitOf(its, p => p, its);
        int[] Whole(int[] part)
        {
            var (most, whole) = (part.Max() + 1, new int[its.Length]);
            for (var h = 0; h < half.Length; h++) (whole[twins[half[h]]], whole[half[h]]) = (part[h] + most, part[h]);
            var both = new HashSet<int>();
            for (var h = 0; h < half.Length; h++) if (twins[half[h]] == half[h] || _faces[its[half[h]]].Vertices.Count(v => MathF.Abs(_mesh.Vertices[v].X - _middle) <= Near) > 1) both.Add(part[h]);
            var names = whole.Select(p => p >= most && both.Contains(p - most) ? p - most : p).ToArray();
            var order = names.Distinct().ToList();
            return [.. names.Select(p => order.IndexOf(p))];
        }
        return Whole(SplitOf([.. half.Select(i => its[i])], Whole, its));
    }

    // Each face's like across the middle, itself where it lies over it; null: one has none.
    private int[]? Twins(int[] its)
    {
        static (int, int, int) Cell(Vector3 p, int x, int y, int z) => ((int)MathF.Round(p.X * 200f) + x, (int)MathF.Round(p.Y * 200f) + y, (int)MathF.Round(p.Z * 200f) + z);
        var middles = its.Select(f => Choice.Middle(_mesh, _faces[f])).ToArray();
        var at = Enumerable.Range(0, its.Length).ToLookup(i => Cell(middles[i], 0, 0, 0));
        var twins = new int[its.Length];
        for (var i = 0; i < its.Length; i++)
        {
            var (over, best, far) = (new Vector3(2f * _middle - middles[i].X, middles[i].Y, middles[i].Z), -1, 0.003f);
            for (var c = 0; c < 27; c++)
                foreach (var k in at[Cell(over, c % 3 - 1, c / 3 % 3 - 1, c / 9 - 1)])
                    if (Vector3.Distance(middles[k], over) is var off && off < far && IslandMap.Angle(_areas[its[i]], new Vector3(-_areas[its[k]].X, _areas[its[k]].Y, _areas[its[k]].Z)) < 10f) (best, far) = (k, off);
            if (best < 0) return null;
            twins[i] = best;
        }
        return Enumerable.Range(0, twins.Length).All(i => twins[twins[i]] == i) ? twins : null;
    }

    // whole: the parts of all, of those of its.
    private int[] SplitOf(int[] its, Func<int[], int[]> whole, int[] all)
    {
        var at = its.Select((f, i) => (f, i)).ToDictionary(x => x.f, x => x.i);
        var beside = its.Select(_ => new List<(int To, float Length, float Turn)>()).ToArray();
        foreach (var ((a, b), sides) in _leaks.Edges)
        {
            if (sides.Count != 2 || !at.TryGetValue(sides[0], out var x) || !at.TryGetValue(sides[1], out var y)) continue;
            var (length, turn) = (Vector3.Distance(_mesh.Vertices[a], _mesh.Vertices[b]), IslandMap.Angle(_areas[sides[0]], _areas[sides[1]]));
            // Unlike sides, or one of them on its own: dear enough that no line runs there while there is another way.
            if (OnMiddle((a, b), sides)) (length, turn) = (length * 100f, 0f);
            beside[x].Add((y, length, turn));
            beside[y].Add((x, length, turn));
        }
        var unit = its.Select(f => _areas[f].LengthSquared() > 1e-24f ? Vector3.Normalize(_areas[f]) : Vector3.UnitY).ToArray();
        var area = its.Select(f => _areas[f].Length()).ToArray();
        return IslandMap.Split(unit, area, beside, BentMost, LeastShare * area.Sum(), PlanesMost, IslandMap.LineCost, part =>
        {
            var named = whole(part);
            return Bad(all.Select((f, i) => (f, Part: named[i])).GroupBy(x => x.Part).Select(g => g.Select(x => x.f).ToArray())) + BentMost - BadMost;    // within the limit while under 5 % of it is off
        });
    }

    // What faces look which way in a pose, by their numbers in this file.
    public Dictionary<int, Vector3> Own(Dictionary<int, Vector3> posed) => posed.ToDictionary(p => p.Key - _first, p => p.Value);

    // How much of a part is off its light in a pose, each face's way its area long: it is lit the way it looks as a whole, which is what its mean
    // weights come to.
    public static float OffPosed(IEnumerable<Vector3> ways)
    {
        Vector3[] its = [.. ways];
        var way = its.Aggregate(Vector3.Zero, (s, w) => s + w);
        if (way.LengthSquared() < 1e-16f) return float.MaxValue;
        way = Vector3.Normalize(way);
        return its.Sum(w => w.Length() is > 1e-12f and var area && Leaks.Angle(w / area, way) > LeakRows.FoldsMost ? area : 0f);
    }

    // A plane that folds in a pose, parted between two of its bones, where that leaves at most half as much off its light. posed: which way each of
    // its faces looks there (the whole's numbers), its area long; off: how much of it was off. "" where no such border does it.
    public string Fold(int island, Dictionary<int, Vector3> posed, float off)
    {
        if (!Ours || island < 0) return "";
        var its = _leaks.Islands[island];
        var planes = its.Select(f => _faces[f].Plane).Distinct().ToArray();
        if (planes.Length != 1) return "";
        Vector3 Way(int f) => posed.GetValueOrDefault(f + _first);
        var (best, least, bone) = (Array.Empty<int>(), off * 0.5f, "");
        foreach (var b in its.SelectMany(f => _faces[f].Vertices).Distinct().SelectMany(v => _mesh.WeightsOf(v) ?? []).Select(w => w.Bone).Distinct().Order(StringComparer.Ordinal))
        {
            HashSet<int> hung;
            try { hung = [.. new Choice(_mesh, "bone:" + b).Faces.Select((on, f) => on ? f : -1).Where(f => f >= 0)]; } catch (ArtException) { continue; }
            int[][] parts = [[.. its.Where(hung.Contains)], [.. its.Where(f => !hung.Contains(f))]];
            var all = its.Sum(f => Way(f).Length());
            if (parts.Any(p => p.Sum(f => Way(f).Length()) < LeastShare * all)) continue;
            if (parts.Sum(p => OffPosed(p.Select(Way))) is var left && left < least) (best, least, bone) = (parts[0], left, b);
        }
        if (best.Length == 0) return "";
        var step = "";
        if (planes[0].Length == 0) step = "sharp edges=" + EdgeLines.Write(_leaks.Edges.Where(e => e.Value.Count == 2 && _leaks.Of[e.Value[0]] == island && _leaks.Of[e.Value[1]] == island && best.Contains(e.Value[0]) != best.Contains(e.Value[1])).Select(e => e.Key));
        else
        {
            var taken = _faces.Select(f => f.Plane).Concat(_taken).ToHashSet(StringComparer.Ordinal);
            var n = 2;
            while (taken.Contains($"{planes[0]}_{n}")) n++;
            // Halves of a body that share a name are parted alike.
            var both = BoneSides.Named(bone) != null && _faces.Select((f, i) => (f, i)).Any(x => x.f.Plane == planes[0] && (Choice.Middle(_mesh, x.f).X - _middle) * (Choice.Middle(_mesh, _faces[best[0]]).X - _middle) < 0f);
            step = $"plane plane:{planes[0]} bone:{bone} to={planes[0]}_{n}{(both ? " both=on" : "")}";
        }
        try
        {
            var work = new Steps(_mesh.Copy(), null);
            work.Do(step);
            var made = new Leaks(work.Mesh);
            return its.Select(f => made.Of[f]).Distinct().Count() > 1 ? step : "";
        }
        catch (ArtException) { return ""; }
    }

    // The edges between the parts.
    public (int A, int B)[] Between(int island, int[] part)
    {
        var at = _leaks.Islands[island].Select((f, i) => (f, i)).ToDictionary(x => x.f, x => part[x.i]);
        return [.. _leaks.Edges.Where(e => e.Value.Count == 2 && at.TryGetValue(e.Value[0], out var a) && at.TryGetValue(e.Value[1], out var b) && a != b).Select(e => e.Key)];
    }

    // "" where none was found that does it.
    public string Step(LeakKind kind, int island)
    {
        (Seam, Why, Made) = (false, "", null);
        if (!Ours) return "";
        var its = _leaks.Islands[island];
        var before = Off(_leaks, _areas, its, out var noWay);
        var planes = its.Select(f => _faces[f].Plane).Distinct().ToArray();
        foreach (var step in Tried())
            if (step.Length > 0 && (step.StartsWith("cut ", StringComparison.Ordinal) || Mends(step))) return step;
        // Nothing but the two sides of the middle: that is for a person to say.
        if (Why.Length == 0 && kind != LeakKind.Stops && its.Length > 1 && _leaks.Edges.Any(e => e.Value.Count == 2 && _leaks.Of[e.Value[0]] == island && _leaks.Of[e.Value[1]] == island && OnMiddle(e.Key, e.Value))) Seam = true;
        return "";

        IEnumerable<string> Tried()
        {
            if (kind == LeakKind.Stops) { yield return Finished(island); yield break; }
            if (planes.Length > 1)
            {
                yield return string.Join("; ", its.GroupBy(f => _faces[f].Plane).OrderByDescending(g => g.Count()).Select(g => g.Key).Where(p => p.Length > 0).Skip(planes.Contains("") ? 0 : 1).Select(p => $"plane plane:{p}"));
                yield break;
            }
            if (Finished(island) is { Length: > 0 } line) yield return line;
            var part = Parts(island);
            if (part.Max() == 0) yield break;
            // Whole faces would step: a line first, measured where it was drawn.
            if (_noGrid.Contains(island) && Lines(island, noWay ? 0.05f : 0.2f) is { Length: > 0 } drawn) { yield return drawn; yield break; }
            if (planes[0].Length == 0) { yield return "sharp edges=" + EdgeLines.Write(Between(island, part)); yield break; }
            // In one plane a mark is taken out again by the next `plane`: the parts need names of their own.
            var taken = _faces.Select(f => f.Plane).Concat(_taken).ToHashSet(StringComparer.Ordinal);
            var right = part.Max() == 1 && MathF.Abs(_middle) < 1e-3f && its.Where((_, i) => part[i] == 1).All(f => Choice.Middle(_mesh, _faces[f]).X < 0f);
            if (part.Max() == 1 && MathF.Abs(_middle) < 1e-3f && $"{planes[0]}{(right ? "_r" : "_l")}" is var side && !taken.Contains(side)) yield return $"plane plane:{planes[0]} {(right ? "x<0" : "x>0")} to={side}";
            var n = 1;
            yield return string.Join("; ", Enumerable.Range(1, part.Max()).Select(p =>
            {
                do n++; while (taken.Contains($"{planes[0]}_{n}"));
                return $"plane {Check.Listed(its.Where((_, i) => part[i] == p), int.MaxValue)} to={planes[0]}_{n}";
            }));
        }

        bool Mends(string step)
        {
            try
            {
                var work = new Steps(_mesh.Copy(), null);
                foreach (var one in step.Split(';', StringSplitOptions.TrimEntries)) work.Do(one);
                var made = new Leaks(work.Mesh);
                if (made.Of.Length != _leaks.Of.Length) return false;
                var islands = its.Select(f => made.Of[f]).Distinct().ToArray();
                if (islands.Length < 2) return false;
                // One that is on the middle already is taken on; a new one is not begun there.
                if (!_leaks.Stops.Any(e => _leaks.Of[_leaks.Edges[e][0]] == island && OnMiddle(e, _leaks.Edges[e]))
                    && _leaks.Edges.Any(e => e.Value.Count == 2 && _leaks.Of[e.Value[0]] == island && _leaks.Of[e.Value[1]] == island && made.Of[e.Value[0]] != made.Of[e.Value[1]] && OnMiddle(e.Key, e.Value))) return false;
                if (kind != LeakKind.Stops && !(planes.Length > 1 ? islands.All(i => made.Islands[i].Select(f => _faces[f].Plane).Distinct().Count() == 1) : Off(made, its) <= before * (noWay ? 0.05f : 0.2f))) return false;
                if (kind != LeakKind.Stops && planes.Length == 1 && !Looks(island, made)) return false;
                (Why, Made) = ("",  [.. its.Select(f => made.Of[f])]);
                return true;
            }
            catch (ArtException) { return false; }
        }
    }

    // ---- what the eye would see of it ----

    private const float StepsMost = 1.06f;              // so much longer than the same line made smooth a border steps
    private const float LeastWide = 0.0022f;            // of the body's height: a plane narrower than that is a hairline
    private const int LeastSteps = 5;                   // edges

    // The new borders inside an island: none in steps, and no strip so narrow that it is a line of another tone.
    private bool Looks(int island, Leaks made)
    {
        var borders = new Dictionary<(int, int), List<(int A, int B)>>();
        var round = new Dictionary<int, float>();
        foreach (var (e, sides) in _leaks.Edges)
        {
            if (!sides.Exists(f => _leaks.Of[f] == island)) continue;
            var length = Vector3.Distance(_mesh.Vertices[e.A], _mesh.Vertices[e.B]);
            var its = sides.Where(f => _leaks.Of[f] == island).Select(f => made.Of[f]).Distinct().Order().ToArray();
            if (its.Length == 1 && sides.Count == 2 && sides.TrueForAll(f => _leaks.Of[f] == island)) continue;
            foreach (var i in its) round[i] = round.GetValueOrDefault(i) + length;
            if (its.Length != 2) continue;
            if (borders.TryGetValue((its[0], its[1]), out var there)) there.Add(e); else borders[(its[0], its[1])] = [e];
        }
        var height = _mesh.Vertices.Max(v => v.Y) - _mesh.Vertices.Min(v => v.Y);
        foreach (var (i, length) in round)
        {
            var wide = 2f * made.Islands[i].Sum(f => _areas[f].Length()) / MathF.Max(length, 1e-9f);
            if (wide < height * LeastWide) { Why = FormattableString.Invariant($"the step that parts it leaves a strip {wide * 1000f:0.#} mm wide, a line of another tone: `weld` that strip away, or it stays"); return false; }
        }
        foreach (var edges in borders.Values)
        {
            var (goes, smooth) = Stepped(edges);
            if (edges.Count < LeastSteps || goes < smooth * StepsMost) continue;
            Why = "whole faces part it only in steps, and no straight line was found: it wants a `cut`";
            return false;
        }
        return true;
    }

    // How long a border is, and how long once its steps are smoothed out; its ends and forks stay.
    private (float Goes, float Smooth) Stepped(List<(int A, int B)> edges)
    {
        var next = new Dictionary<int, List<int>>();
        foreach (var (a, b) in edges)
            foreach (var (from, to) in new[] { (a, b), (b, a) }) if (next.TryGetValue(from, out var there)) there.Add(to); else next[from] = [to];
        var at = next.Keys.ToDictionary(v => v, v => _mesh.Vertices[v]);
        float Long() => edges.Sum(e => Vector3.Distance(at[e.A], at[e.B]));
        var goes = Long();
        for (var n = 0; n < 4; n++)
            at = at.ToDictionary(p => p.Key, p => next[p.Key] is [var a, var b] ? p.Value * 0.5f + (at[a] + at[b]) * 0.25f : p.Value);
        return (goes, MathF.Max(Long(), 1e-9f));
    }

    // The sharp edges that stop in an island, taken on to where they part it.
    private string Finished(int island)
    {
        var stops = _leaks.Stops.Where(e => _leaks.Of[_leaks.Edges[e][0]] == island).ToArray();
        if (stops.Length == 0) return "";
        // Every edge of its border, and the ends of its lines.
        var (inside, border, ends) = (new Dictionary<int, List<(int To, float Cost)>>(), new HashSet<int>(), new Dictionary<int, int>());
        var marked = stops.ToHashSet();
        foreach (var f in _leaks.Islands[island])
            for (var (v, k) = (_faces[f].Vertices, 0); k < v.Length; k++)
            {
                var key = MeshIslands.Key(v[k], v[(k + 1) % v.Length]);
                var sides = _leaks.Edges[key];
                if (marked.Contains(key)) { ends[v[k]] = ends.GetValueOrDefault(v[k]); continue; }
                if (sides.Count != 2 || _leaks.Of[sides[0]] != _leaks.Of[sides[1]]) { border.Add(key.Item1); border.Add(key.Item2); continue; }
                var cost = Vector3.Distance(_mesh.Vertices[key.Item1], _mesh.Vertices[key.Item2]) * (1f - TurnSaves * MathF.Min(1f, IslandMap.Angle(_areas[sides[0]], _areas[sides[1]]) / 30f));
                foreach (var (a, b) in new[] { key, (key.Item2, key.Item1) })
                    if ((inside.TryGetValue(a, out var its) ? its : inside[a] = []) is var list && !list.Exists(n => n.To == b)) list.Add((b, cost));
            }
        foreach (var (a, b) in stops) (ends[a], ends[b]) = (ends.GetValueOrDefault(a) + 1, ends.GetValueOrDefault(b) + 1);
        var added = new List<(int, int)>();
        foreach (var end in ends.Where(e => e.Value == 1 && !border.Contains(e.Key)).Select(e => e.Key))
        {
            // Not back along its own line: that is no way to part anything.
            var own = Line(end, stops);
            var (far, from, queue) = (new Dictionary<int, float> { [end] = 0f }, new Dictionary<int, int>(), new PriorityQueue<int, float>());
            queue.Enqueue(end, 0f);
            while (queue.TryDequeue(out var at, out var cost))
            {
                if (cost > far[at]) continue;
                if (at != end && border.Contains(at))
                {
                    for (var v = at; v != end; v = from[v]) added.Add(MeshIslands.Key(v, from[v]));
                    break;
                }
                foreach (var (to, more) in inside.GetValueOrDefault(at) ?? [])
                    if (!own.Contains(to) && cost + more is var sum && sum < far.GetValueOrDefault(to, float.MaxValue)) { (far[to], from[to]) = (sum, at); queue.Enqueue(to, sum); }
            }
        }
        return added.Count > 0 ? "sharp edges=" + EdgeLines.Write(added.Distinct()) : "";
    }

    private static HashSet<int> Line(int end, (int A, int B)[] stops)
    {
        var (its, more) = (new HashSet<int> { end }, true);
        while (more)
        {
            more = false;
            foreach (var (a, b) in stops) if (its.Contains(a) != its.Contains(b)) { its.Add(a); its.Add(b); more = true; }
        }
        return its;
    }
}
