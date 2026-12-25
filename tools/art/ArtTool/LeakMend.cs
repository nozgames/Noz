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

public sealed class LeakMend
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
    public int[] Parts(int island)
    {
        var its = _leaks.Islands[island];
        var planes = its.Select(f => _faces[f].Plane).ToArray();
        int[] part;
        if (planes.Distinct().Count() > 1)
        {
            var names = planes.Distinct().ToList();
            part = [.. planes.Select(p => names.IndexOf(p))];
        }
        else part = Halves(its) ?? Split(its);
        var size = part.Zip(its, (p, f) => (p, Area: _areas[f].Length())).GroupBy(p => p.p).OrderByDescending(g => g.Sum(x => x.Area)).Select(g => g.Key).ToList();
        return [.. part.Select(p => size.IndexOf(p))];
    }

    // The two sides of the middle, where an island goes over it by edges alone and each side is even by itself.
    private int[]? Halves(int[] its)
    {
        const float Near = 1e-3f;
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

    private int[] Split(int[] its)
    {
        var at = its.Select((f, i) => (f, i)).ToDictionary(x => x.f, x => x.i);
        var beside = its.Select(_ => new List<(int To, float Length, float Turn)>()).ToArray();
        foreach (var ((a, b), sides) in _leaks.Edges)
        {
            if (sides.Count != 2 || !at.TryGetValue(sides[0], out var x) || !at.TryGetValue(sides[1], out var y)) continue;
            var (length, turn) = (Vector3.Distance(_mesh.Vertices[a], _mesh.Vertices[b]), IslandMap.Angle(_areas[sides[0]], _areas[sides[1]]));
            beside[x].Add((y, length, turn));
            beside[y].Add((x, length, turn));
        }
        var unit = its.Select(f => _areas[f].LengthSquared() > 1e-24f ? Vector3.Normalize(_areas[f]) : Vector3.UnitY).ToArray();
        var area = its.Select(f => _areas[f].Length()).ToArray();
        return IslandMap.Split(unit, area, beside, BentMost, LeastShare * area.Sum(), PlanesMost, IslandMap.LineCost, part =>
            Enumerable.Range(0, part.Max() + 1).Max(p =>
            {
                var mine = its.Where((_, i) => part[i] == p).ToArray();
                var off = Off(_leaks, _areas, mine, out var noWay);
                return noWay ? 180f : off / MathF.Max(mine.Sum(f => _areas[f].Length()), 1e-12f) * 100f + BentMost - 5f;      // within the limit while under 5 % of it is off
            }));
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
        if (!Ours) return "";
        var its = _leaks.Islands[island];
        var before = Off(_leaks, _areas, its, out var noWay);
        var planes = its.Select(f => _faces[f].Plane).Distinct().ToArray();
        foreach (var step in Tried())
            if (step.Length > 0 && Mends(step)) return step;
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
            if (planes[0].Length == 0) { yield return "sharp edges=" + EdgeLines.Write(Between(island, part)); yield break; }
            // In one plane a mark is taken out again by the next `plane`: the parts need names of their own.
            var taken = _faces.Select(f => f.Plane).ToHashSet(StringComparer.Ordinal);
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
                if (kind == LeakKind.Stops) return true;
                if (planes.Length > 1) return islands.All(i => made.Islands[i].Select(f => _faces[f].Plane).Distinct().Count() == 1);
                return Off(made, its) <= before * (noWay ? 0.05f : 0.2f);
            }
            catch (ArtException) { return false; }
        }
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
