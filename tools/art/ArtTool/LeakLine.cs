//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  LeakMend where the faces are no grid: a border along whole faces would step, so it is drawn as a line through them,
//  `cut island:.. line=..` and `plane .. side:..` after it. Each is done on a copy and measured there; one that does no
//  better than whole faces isn't told.
//

using System.Numerics;
using MeshConvert;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class LeakMend
{
    private const int LinesMost = 5, BendsMost = 3;
    private const float Stepping = 1.03f;                 // so much longer than its line a border steps
    private const float SnapMost = 0.012f, SliverShare = 0.1f;  // of a mean edge there
    private const float LineShare = 0.95f;                // of the new border lies on its line
    private const float LineBoth = 0.85f;                 // ... and of that of both sides, where the line holds on this one: the other is cut a little otherwise

    private readonly HashSet<int> _noGrid = [];         // islands parted by whole faces, for want of rows

    public LeakMend(MeshFile mesh)
    {
        (_mesh, File, Ours) = (mesh, "", true);
        _faces = [.. mesh.Faces];
        _leaks = new Leaks(mesh);
        _areas = [.. _faces.Select(f => MeshFile.IsFaceUsable(f, mesh.Vertices.Count) ? Choice.Area(mesh, f) * 0.5f : Vector3.Zero)];
        _middle = MeshMiddle.Of(mesh.Vertices);
    }

    // m2 of all that is lit as one and looks off its light.
    public float OffAll() => _offAll ??= Enumerable.Range(0, _leaks.Count).Where(i => _leaks.Strength[i] >= 0.5f).Sum(i => Off(_leaks, _areas, _leaks.Islands[i], out _));

    private float? _offAll;

    private sealed record Try(string Step, LeakMend Mend, float Off, Vector3 Rest);

    private HashSet<string> _taken = [];                // the planes' names of the whole mesh
    public void Without(IEnumerable<string> names) => _taken.UnionWith(names);     // handed out to other steps

    // One part after the other cut off by a line, until what is left is even. "": no line does it.
    private string Lines(int island, float share)
    {
        // Tried on the island, what is over the middle from it and the faces round both; done on the whole once it is found.
        var its = _leaks.Islands[island];
        var before = Off(_leaks, _areas, its, out _);
        var near = its.ToHashSet();
        foreach (var f in its.OrderByDescending(f => _areas[f].Length()).Take(4))
            if (Choice.Nearest(_mesh, _faces, Choice.Middle(_mesh, _faces[f]) is var m ? m with { X = 2f * _middle - m.X } : default) is { Face: >= 0, Distance: < 0.02f } over && _leaks.Of[over.Face] is >= 0 and var twin)
                near.UnionWith(_leaks.Islands[twin]);
        var corners = near.SelectMany(f => _faces[f].Vertices).ToHashSet();
        var (part, n) = (_mesh.Copy(), 0);
        part.Groups = [.. _mesh.Groups.Select(g => { var group = g.CloneShallow(); group.Faces = [.. g.Faces.Where(f => near.Contains(n++) | f.Vertices.Any(corners.Contains))]; return group; })];
        var small = new LeakMend(part) { _taken = _faces.Select(f => f.Plane).Concat(_taken).ToHashSet(StringComparer.Ordinal) };
        var (place, all) = (Choice.Middle(_mesh, _faces[its.MaxBy(f => _areas[f].Length())]), OffAll());
        if (small.LinesOf(place, before, share) is not { Length: > 0 } step) return "";
        var work = new Steps(_mesh.Copy(), null);
        try { foreach (var one in step.Split(';', StringSplitOptions.TrimEntries)) work.Do(one); }
        catch (ArtException) { return ""; }
        return new LeakMend(work.Mesh).OffAll() <= all - before * (1f - share) ? step : "";
    }

    private string LinesOf(Vector3 place, float before, float share)
    {
        var goal = OffAll() - before * (1f - share);
        var (steps, mend) = (new List<string>(), this);
        for (var n = 0; n < LinesMost; n++)
        {
            Try? best = null;
            var at = mend._leaks.Of[Choice.Nearest(mend._mesh, mend._faces, place).Face];
            if (at < 0) return "";
            var part = mend.Parts(at);
            if (part.Max() == 0 || part.Max() > LinesMost) return "";
            foreach (var p in Enumerable.Range(1, part.Max()).Append(0))
            {
                if (p == 0 && best != null) break;
                foreach (var one in mend.Tries(at, part, p))
                    if (best == null || one.Off < best.Off - before * 0.02f) best = one;
            }
            if (best == null) return "";
            steps.Add(best.Step);
            if (best.Off <= goal) return string.Join("; ", steps);
            (mend, place) = (best.Mend, best.Rest);
        }
        return "";
    }

    private IEnumerable<Try> Tries(int island, int[] part, int p)
    {
        var its = _leaks.Islands[island];
        var mine = its.Where((_, i) => part[i] == p).ToHashSet();
        var rest = its.Where(f => !mine.Contains(f)).ToArray();
        var border = _leaks.Edges.Where(e => e.Value.Count == 2 && _leaks.Of[e.Value[0]] == island && _leaks.Of[e.Value[1]] == island && mine.Contains(e.Value[0]) != mine.Contains(e.Value[1])).ToArray();
        if (Path([.. border.Select(e => e.Key)]) is not { Count: > 3 } path) yield break;
        // Seen from where the faces along it look, on the whole; one that goes round an edge of the body is no line in any view.
        var way = border.Aggregate(Vector3.Zero, (s, e) => s + (Unit(e.Value[0]) + Unit(e.Value[1])) * Vector3.Distance(_mesh.Vertices[e.Key.A], _mesh.Vertices[e.Key.B]));
        var mean = border.Average(e => Vector3.Distance(_mesh.Vertices[e.Key.A], _mesh.Vertices[e.Key.B]));
        // One that runs over the middle has no twin, its mirror image would cross it: it is alike on both sides itself, seen from the middle.
        var over = path.Min(v => _mesh.Vertices[v].X) < _middle - mean * 0.5f && path.Max(v => _mesh.Vertices[v].X) > _middle + mean * 0.5f;
        if (over) way.X = 0f;
        if (way.LengthSquared() < 1e-9f) yield break;
        way = Vector3.Normalize(way);
        if (border.Any(e => e.Value.Any(f => Vector3.Dot(Unit(f), way) < 0.15f))) yield break;
        var view = ViewOf(way);
        var (first, last) = (_mesh.Vertices[path[0]], _mesh.Vertices[path[^1]]);
        Drawn seen;
        try { seen = Drawn.Parse("", $"{Place(first)}:{Place(last)}", view); }
        catch (ArtException) { yield break; }

        Vector2[] on = [.. path.Select(v => seen.Of(_mesh.Vertices[v]))];
        var goes = Enumerable.Range(1, on.Length - 1).Sum(i => Vector2.Distance(on[i - 1], on[i]));
        var centre = seen.Of(first with { X = _middle }).X;
        // What stays is named by the face furthest from the line, of the large ones.
        var place = Choice.Middle(_mesh, _faces[rest.MaxBy(f => _areas[f].Length() * MathF.Min(1f, on.Min(q => Vector2.Distance(q, seen.Of(Choice.Middle(_mesh, _faces[f])))) / (mean * 3f)))]);
        var name = _faces[its[0]].Plane;
        var (free, taken) = (2, _faces.Select(f => f.Plane).Concat(_taken).ToHashSet(StringComparer.Ordinal));
        while (taken.Contains($"{name}_{free}")) free++;
        var (fits, both) = (0, !over);
        for (var bends = 1; bends <= BendsMost && fits < 2; bends++)
        {
            var (line, far) = Fit(on, bends);
            if (line.Length < 2 || far > mean * 0.8f && bends < BendsMost) continue;
            if (over)
            {
                var (least, most) = (line.Min(q => q.X), line.Max(q => q.X));
                if (Enumerable.Range(0, 17).Any(i => Vector2.Lerp(line[i * (line.Length - 1) / 17], line[i * (line.Length - 1) / 17 + 1], i * (line.Length - 1) / 17f % 1f) is var q && 2f * centre - q.X is var x && x >= least && x <= most
                    && Drawn.Far(line, new Vector2(x, q.Y)) > mean * 0.8f)) continue;
                if (bends == 1) line[0].Y = line[1].Y = (line[0].Y + line[1].Y) * 0.5f;
            }
            var runs = Enumerable.Range(1, line.Length - 1).Sum(i => Vector2.Distance(line[i - 1], line[i]));
            if (fits++ == 0 && goes < runs * Stepping) yield break;     // whole faces do it as well
            // On over both ends, for the border there isn't where the fit ends.
            (line[0], line[^1]) = (line[0] + Vector2.Normalize(line[0] - line[1]) * mean * 1.5f, line[^1] + Vector2.Normalize(line[^1] - line[^2]) * mean * 1.5f);
            var across = Vector2.Normalize(line[^1] - line[0]) is var a ? new Vector2(-a.Y, a.X) * mean : default;
            // A little beside it, or with corners taken from further off, where it leaves slivers.
            foreach (var (off, share) in Places)
                if (LineAt([.. line.Select(q => q + across * off)], MathF.Round(MathF.Min(mean * share, SnapMost), 4)) is { } one) { yield return one; break; }
        }

        Try? LineAt(Vector2[] line, float snap)
        {
            string Written(IEnumerable<Vector2> points) => string.Join(":", points.Select(q => Place(seen.At(q, _mesh.Vertices[path[Nearest(on, q)]]))));
            var text = Written(line);
            Drawn drawn;
            try { drawn = Drawn.Parse("", text, view); }
            catch (ArtException) { return null; }
            if (mine.Sum(f => drawn.Left(Choice.Middle(_mesh, _faces[f])) ? _areas[f].Length() : -_areas[f].Length()) < 0f) text = Written(line.Reverse());
            var taking = name.Length > 0 ? "plane" : "sharp";
            foreach (var other in both ? new[] { true, false } : [false])
            {
                if (Done(Step(other), drawn, other, mean, snap, LineShare, ref both) is not { } made) continue;
                // Done on one side alone it leaves two that were alike unlike.
                if (!other && !over && Done(Step(true), drawn, true, mean, snap, LineBoth, ref both) is { } pair && pair.OffAll() <= made.OffAll()) return new Try(Step(true), pair, pair.OffAll(), place);
                return new Try(Step(other), made, made.OffAll(), place);
            }
            return null;
            string Step(bool twins) => FormattableString.Invariant($"cut island:{Place(place)} line={text} view={view} through=on snap={snap}{(twins ? " both=on" : "")}; {taking} island:{Place(place)} side:{text}@{view}{(name.Length > 0 ? $" to={name}_{free}" : "")}{(twins ? " both=on" : "")}");
        }
    }

    // Beside the line, and the snap: both of a mean edge there.
    private static readonly (float Off, float Snap)[] Places = [(0f, 0.3f), (0f, 0.45f), (0.2f, 0.3f), (-0.2f, 0.3f), (0f, 0.15f)];

    // The step done on a copy, null where it leaves what a maker wouldn't: slivers, a border that isn't the line, one down the middle.
    private LeakMend? Done(string step, Drawn line, bool both, float mean, float snap, float share, ref bool twin)
    {
        var work = new Steps(_mesh.Copy(), null);
        try { foreach (var one in step.Split(';', StringSplitOptions.TrimEntries)) work.Do(one); }
        catch (ArtException) { return null; }
        var made = new LeakMend(work.Mesh) { _taken = _taken };
        var its = work.Last.ToHashSet();
        if (its.Count == 0) return null;
        var other = line.Mirrored(_middle);
        var (on, all) = (0f, 0f);
        foreach (var ((a, b), sides) in made._leaks.Edges)
        {
            if (sides.Count != 2 || its.Contains(sides[0]) == its.Contains(sides[1])) continue;
            var (f, g) = (made._faces[sides[0]], made._faces[sides[1]]);
            var (p, q) = (made._mesh.Vertices[a], made._mesh.Vertices[b]);
            // The rest of its border was there before.
            if (made._leaks.Of[sides[0]] == made._leaks.Of[sides[1]]) return null;
            if (Known(p, q)) continue;
            if (MathF.Abs(p.X - _middle) < Near && MathF.Abs(q.X - _middle) < Near && IslandMap.Angle(made._areas[sides[0]], made._areas[sides[1]] * new Vector3(-1f, 1f, 1f)) < 10f) return null;
            var (size, at) = (Vector3.Distance(p, q), (p + q) * 0.5f);
            all += size;
            if (MathF.Min(line.Far(at), both ? other.Far(at) : float.MaxValue) < MathF.Max(snap * 0.5f, 0.001f)) on += size;
        }
        if (all <= 0f || on < all * share) { twin &= !both; return null; }
        // Slivers that weren't there.
        for (var f = 0; f < made._faces.Length; f++)
            if (made._faces[f].Vertices.Any(v => v >= _mesh.Vertices.Count) && made.Thin(f) < mean * SliverShare) return null;
        return made;

        // An edge of an island's border before, or a piece of one.
        bool Known(Vector3 p, Vector3 q) => (_borders ??= [.. _leaks.Edges.Where(e => e.Value.Count != 2 || _leaks.Of[e.Value[0]] != _leaks.Of[e.Value[1]]).Select(e => (_mesh.Vertices[e.Key.A], _mesh.Vertices[e.Key.B]))])
            .Exists(e => Vector3.Distance(Choice.OnLine(p, e.A, e.B), p) < 1e-4f && Vector3.Distance(Choice.OnLine(q, e.A, e.B), q) < 1e-4f);
    }

    private List<(Vector3 A, Vector3 B)>? _borders;

    // Whether a step parts one side alone where the other has an island as large and as far off its light.
    public bool Lone(int island, string step)
    {
        if (!step.StartsWith("cut ", StringComparison.Ordinal) || step.Contains(" both=on", StringComparison.Ordinal)) return false;
        var its = _leaks.Islands[island];
        var over = Choice.Nearest(_mesh, _faces, Choice.Middle(_mesh, _faces[its.MaxBy(f => _areas[f].Length())]) is var m ? m with { X = 2f * _middle - m.X } : default);
        if (over.Face < 0 || over.Distance > 0.02f || _leaks.Of[over.Face] is var twin && (twin < 0 || twin == island)) return false;
        float Size(int i) => _leaks.Islands[i].Sum(f => _areas[f].Length());
        return Size(twin) is var size && size > Size(island) * 0.7f && size < Size(island) * 1.4f && Off(_leaks, _areas, _leaks.Islands[twin], out _) > Off(_leaks, _areas, its, out _) * 0.5f;
    }

    private float Thin(int f)
    {
        var v = _faces[f].Vertices;
        var longest = Enumerable.Range(0, v.Length).Max(k => Vector3.Distance(_mesh.Vertices[v[k]], _mesh.Vertices[v[(k + 1) % v.Length]]));
        return 2f * _areas[f].Length() / MathF.Max(longest, 1e-9f);
    }

    private Vector3 Unit(int f) => _areas[f].LengthSquared() > 1e-24f ? Vector3.Normalize(_areas[f]) : Vector3.Zero;

    private static string Place(Vector3 p)
    {
        static float At(float x) => MathF.Round(x, 3) + 0f;     // no -0
        return FormattableString.Invariant($"{At(p.X):0.###},{At(p.Y):0.###},{At(p.Z):0.###}");
    }

    // By its name where it is nearly one of them, else in whole degrees.
    private static string ViewOf(Vector3 way)
    {
        foreach (var name in new[] { "front", "back", "left", "right" })
            if (Vector3.Dot(way, Choice.Direction(name, name)) > 0.94f) return name;
        var yaw = MathF.Atan2(way.X, way.Z) * (180f / MathF.PI) - Model.Front;
        yaw -= 360f * MathF.Round(yaw / 360f);
        return FormattableString.Invariant($"{yaw:0}/{MathF.Asin(Math.Clamp(way.Y, -1f, 1f)) * (180f / MathF.PI):0}");
    }

    private static int Nearest(Vector2[] of, Vector2 p) => Enumerable.Range(0, of.Length).MinBy(i => Vector2.DistanceSquared(of[i], p));

    // Edges as one way from end to end, null where they are several, fork or go round.
    private static List<int>? Path((int A, int B)[] edges)
    {
        var next = new Dictionary<int, List<int>>();
        foreach (var (a, b) in edges)
            foreach (var (from, to) in new[] { (a, b), (b, a) })
                if (next.TryGetValue(from, out var its)) its.Add(to); else next[from] = [to];
        if (next.Values.Any(n => n.Count > 2) || next.Count(n => n.Value.Count == 1) != 2) return null;
        var path = new List<int> { next.First(n => n.Value.Count == 1).Key };
        for (var from = -1; next[path[^1]].FindIndex(n => n != from) is >= 0 and var to;)
        {
            var there = next[path[^1]][to];
            from = path[^1];
            path.Add(there);
        }
        return path.Count == next.Count ? path : null;
    }

    // The line of so many straight pieces that lies nearest to the middles of a border's edges, and how far the furthest is off it.
    private static (Vector2[] Line, float Far) Fit(Vector2[] border, int pieces)
    {
        Vector2[] points = [.. Enumerable.Range(1, border.Length - 1).Select(i => (border[i - 1] + border[i]) * 0.5f)];
        if (points.Length < pieces * 2) return ([], 0f);
        var along = new float[points.Length];
        for (var i = 1; i < points.Length; i++) along[i] = along[i - 1] + Vector2.Distance(points[i - 1], points[i]);
        if (along[^1] < 1e-6f) return ([], 0f);
        var (best, least) = (Array.Empty<Vector2>(), float.MaxValue);
        var step = Math.Max(1, points.Length / 16);
        if (pieces == 1) Take([along[0], along[^1]]);
        else
            for (var i = step; i < points.Length - 1; i += step)
                if (pieces == 2) Take([along[0], along[i], along[^1]]);
                else for (var k = i + step; k < points.Length - 1; k += step) Take([along[0], along[i], along[k], along[^1]]);
        return (best, best.Length == 0 ? 0f : points.Max(p => Drawn.Far(best, p)));

        // Least squares: each point lies between two knots, by its way along the border.
        void Take(float[] knots)
        {
            var n = knots.Length;
            for (var i = 1; i < n; i++) if (knots[i] - knots[i - 1] < along[^1] * 0.12f) return;
            var (m, r) = (new float[n, n], new Vector2[n]);
            for (var i = 0; i < points.Length; i++)
            {
                var k = 0;
                while (k < n - 2 && along[i] > knots[k + 1]) k++;
                var t = (along[i] - knots[k]) / (knots[k + 1] - knots[k]);
                var (a, b) = (1f - t, t);
                (m[k, k], m[k, k + 1], m[k + 1, k], m[k + 1, k + 1]) = (m[k, k] + a * a, m[k, k + 1] + a * b, m[k + 1, k] + a * b, m[k + 1, k + 1] + b * b);
                (r[k], r[k + 1]) = (r[k] + points[i] * a, r[k + 1] + points[i] * b);
            }
            for (var i = 0; i < n; i++)
            {
                if (m[i, i] < 1e-6f) return;
                for (var j = i + 1; j < n; j++)
                {
                    var by = m[j, i] / m[i, i];
                    for (var k = i; k < n; k++) m[j, k] -= by * m[i, k];
                    r[j] -= r[i] * by;
                }
            }
            for (var i = n - 1; i >= 0; i--)
            {
                for (var k = i + 1; k < n; k++) r[i] -= r[k] * m[i, k];
                r[i] /= m[i, i];
            }
            var off = points.Sum(p => Drawn.Far(r, p) is var d ? d * d : 0f);
            if (off < least) (best, least) = (r, off);
        }
    }
}
