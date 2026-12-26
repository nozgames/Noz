//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Borders between two planes that aren't clean, which one sees at once and no other number tells:
//
//      stairs   it goes down one column of quads, jumps sideways by one face and goes on in the next
//      tooth    it jumps out and back again within a face or two
//      off      one point lies off the line of its neighbours, which bend the other way for it
//      hook     it ends at another border a face to the side of where it was going: a hint, never more
//      scraps, slit: Scraps.cs
//      notch    a hem goes in or out for a few points where the other side's doesn't: Notches.cs
//
//  A corner is none of these, nor is a collar or a hem that bends one way. Stairs and teeth are told only where a few faces that go to the
//  other plane take them away: what is a pattern has no such column. Which faces is tried here (Mend), so that the step does what the row
//  says. Of planes with names: what a texture of colours divides is a drawing's. At rest: in motion every fold draws its borders aside, those
//  of the best bodies as far as of the worst, and no number was found between them.
//

using System.Numerics;
using System.Text;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public enum RoughKind { Stairs, Tooth, Off, Hook, Scraps, Slit, Notch }

// Aside: m, the largest of its steps, or how far the point lies off. Turn: degrees the border turns there. Count: steps of that border.
public sealed record Rough(RoughKind Kind, string One, string Other, Vector3 At, float Aside, float Turn, int Count, string Step)
{
    public int[] Faces = [];                            // those its step gives to the other plane
    public int Left;                                    // of its steps, those that stay: no few faces take them away

    public string Says => (Kind switch
    {
        RoughKind.Stairs => FormattableString.Invariant($"the border {One}/{Other} goes in stairs: {(Count > 1 ? $"{Count} times it goes" : "it goes")} down one column of faces and on in the next, {Aside * 1000f:0.#} mm aside{(Left > 0 ? $" ({Left} of them no few faces take away: draw that border anew)" : "")}"),
        RoughKind.Tooth => FormattableString.Invariant($"the border {One}/{Other} has a tooth, {Aside * 1000f:0.#} mm out of its line and back"),
        RoughKind.Off => FormattableString.Invariant($"a point of the border {One}/{Other} lies {Aside * 1000f:0.#} mm off the line of its neighbours, a bend of {Turn:0} degrees"),
        RoughKind.Scraps => $"the plane {One} lies in {Count} pieces, single faces among others of its colour that look its way: its border runs zigzag through one form",
        RoughKind.Slit => FormattableString.Invariant($"an open slit, {Turn:0.#} by {Aside * 1000f:0} mm{(One.Length > 0 ? $", at {One}{(Other.Length > 0 ? " and " + Other : "")}" : "")}: what is behind it shines through"),
        RoughKind.Notch => FormattableString.Invariant($"the hem {(One.Length > 0 ? One + " " : "")}has a notch since that the other side has not, {Aside * 1000f:0} mm out of its line over {Other} cm"),
        _ => FormattableString.Invariant($"the border {One}/{Other} ends in a hook, {Aside * 1000f:0.#} mm aside of where it was going"),
    }) + FormattableString.Invariant($"; near:{At.X:0.###},{At.Y:0.###},{At.Z:0.###},{MathF.Max(Aside * 3f, 0.05f):0.##}");
}

public sealed partial class RoughBorders
{
    private const float Bend = 40f, Back = 130f;        // degrees: from here on it is a corner; from there on a point, which no column makes
    private const float LeastStep = 0.004f;             // of the height, 7 mm on a person: less is no step to the eye
    private const float LeastOff = 0.0028f;             // of the height, 5 mm
    private const float Bends = 0.25f;                  // so much of a point's bend its neighbours bend the other way, or it is a corner
    private const float LeastHook = 0.002f, Turned = 60f;
    private const int Long = 3;                         // edges of a run that makes it a line one follows
    private const float Bent = LeakRows.BentMost;       // no face goes to a plane it looks so far away from
    private const float Told = 10f;                     // degrees between two planes of one colour: less is no border to the eye

    private readonly MeshFile _mesh;
    private readonly MeshFace[] _faces;
    private readonly int[][] _round;                    // each face's places; empty: not drawn
    private readonly List<List<int>> _at = [];          // each place's vertices
    private readonly Vector3[] _points, _normals, _areas;
    private readonly string[] _plane;
    private readonly Dictionary<(int A, int B), List<int>> _edges = [];
    private readonly ((int A, int B) Edge, int F, int G)[] _inner;      // edges between two faces with names
    private readonly Func<int, int, bool> _seen, _apart;     // _apart: lit each by itself, so that one sees the border once they are bent against each other
    private readonly float _height;

    public sealed record Line(string One, string Other, int[] Points);

    public RoughBorders(MeshFile mesh)
    {
        _mesh = mesh;
        _faces = [.. mesh.Faces];
        var place = Blame.Weld(mesh, _at);
        _points = [.. _at.Select(vs => mesh.Vertices[vs[0]])];
        _plane = [.. _faces.Select(f => f.Plane)];
        (_round, _areas, _normals) = (new int[_faces.Length][], new Vector3[_faces.Length], new Vector3[_points.Length]);
        var f = 0;
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                _round[f] = [];
                if (group.Drawn && MeshFile.IsFaceUsable(face, mesh.Vertices.Count))
                {
                    var its = face.Vertices.Select(v => place[v]).ToArray();
                    _round[f] = [.. its.Where((p, i) => p != its[(i + 1) % its.Length])];
                    _areas[f] = Choice.Area(mesh, face) * 0.5f;
                    foreach (var p in _round[f]) _normals[p] += _areas[f];
                    for (var i = 0; i < _round[f].Length; i++)
                    {
                        var key = MeshTopology.Key(_round[f][i], _round[f][(i + 1) % _round[f].Length]);
                        if (_edges.TryGetValue(key, out var there)) there.Add(f); else _edges[key] = [f];
                    }
                }
                f++;
            }
        for (var p = 0; p < _normals.Length; p++) _normals[p] = Unit(_normals[p]);
        _inner = [.. _edges.Where(e => e.Value.Count == 2 && _plane[e.Value[0]].Length > 0 && _plane[e.Value[1]].Length > 0).Select(e => (e.Key, e.Value[0], e.Value[1]))];
        _height = _points.Length == 0 ? 1f : MathF.Max(_points.Max(p => p.Y) - _points.Min(p => p.Y), 1e-3f);

        // Two of one colour are told apart by their light alone, where each is lit as one.
        var leaks = new Lazy<(int[] Of, Vector3[] Way)>(() =>
        {
            var (of, count, strength) = Leaks.Find(mesh);
            var way = new Vector3[count];
            for (var i = 0; i < of.Length; i++) if (of[i] >= 0 && strength[i] >= 0.5f) way[of[i]] += _areas[i];
            return (of, [.. way.Select(Unit)]);
        });
        _apart = (a, b) => leaks.Value.Of is var of && of[a] >= 0 && of[b] >= 0 && of[a] != of[b] && leaks.Value.Way[of[a]] != Vector3.Zero && leaks.Value.Way[of[b]] != Vector3.Zero;
        _seen = (a, b) => _faces[a].Gradient != _faces[b].Gradient || MathF.Abs(Tone(_faces[a]) - Tone(_faces[b])) > 0.02f
            || leaks.Value is var (of, way) && of[a] >= 0 && of[b] >= 0 && of[a] != of[b] && way[of[a]] != Vector3.Zero && way[of[b]] != Vector3.Zero && Leaks.Angle(way[of[a]], way[of[b]]) > Told;
    }

    private static float Tone(MeshFace face) => face.CornerTones is { Length: > 0 } tones ? tones.Average() : face.Tone;
    private static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-20f ? Vector3.Normalize(v) : Vector3.Zero;

    // ---- the lines ----

    // Where the same two planes meet, from end to end or round, by places. only: those that go by one of these planes.
    private List<Line> Lines(string[] plane, HashSet<string>? only = null)
    {
        var next = new Dictionary<(string, string), Dictionary<int, List<int>>>();
        foreach (var ((a, b), f, g) in _inner)
        {
            var (p, q) = (plane[f], plane[g]);
            if (p == q || only != null && !only.Contains(p) && !only.Contains(q)) continue;
            var pair = string.CompareOrdinal(p, q) < 0 ? (p, q) : (q, p);
            if (!next.TryGetValue(pair, out var its)) next[pair] = its = [];
            foreach (var (from, to) in new[] { (a, b), (b, a) }) if (its.TryGetValue(from, out var there)) there.Add(to); else its[from] = [to];
        }
        var lines = new List<Line>();
        foreach (var ((one, other), its) in next)
        {
            var done = new HashSet<(int, int)>();
            // From its ends and forks first; what is left goes round.
            foreach (var start in its.Keys.OrderBy(v => its[v].Count == 2).ThenBy(v => v))
                foreach (var second in its[start])
                {
                    if (!done.Add(MeshTopology.Key(start, second))) continue;
                    var line = new List<int> { start, second };
                    while (its[line[^1]] is { Count: 2 } ways && line[^1] != start)
                    {
                        var to = ways[0] == line[^2] ? ways[1] : ways[0];
                        if (!done.Add(MeshTopology.Key(line[^1], to))) break;
                        line.Add(to);
                    }
                    lines.Add(new Line(one, other, [.. line]));
                }
        }
        return lines;
    }

    // Degrees it turns at one of its points, as seen on the surface: plus one way, minus the other.
    private float Turn(int a, int b, int c)
    {
        var n = _normals[b];
        var (u, w) = (_points[b] - _points[a], _points[c] - _points[b]);
        (u, w) = (u - n * Vector3.Dot(u, n), w - n * Vector3.Dot(w, n));
        return MathF.Atan2(Vector3.Dot(Vector3.Cross(u, w), n), Vector3.Dot(u, w)) * (180f / MathF.PI);
    }

    private float[] Turns(int[] line)
    {
        var turns = new float[line.Length];
        for (var i = 1; i + 1 < line.Length; i++) turns[i] = Turn(line[i - 1], line[i], line[i + 1]);
        return turns;
    }

    // Every border one sees and every open edge, each as vertices of the file in their order: for whoever asks how they run in a pose (Teeth).
    // bent: those as well that one sees only once their planes are bent against each other.
    public IEnumerable<(string One, string Other, int[] Vertices)> Rims(bool bent = false)
    {
        foreach (var line in Lines(_plane))
            if (Enumerable.Range(0, line.Points.Length - 1).Any(i => _edges[MeshTopology.Key(line.Points[i], line.Points[i + 1])] is [var f, var g] && (_seen(f, g) || bent && _apart(f, g)))) yield return (line.One, line.Other, [.. line.Points.Select(p => _at[p][0])]);
        var next = new Dictionary<int, List<int>>();
        foreach (var ((a, b), its) in _edges)
            if (its.Count == 1) foreach (var (from, to) in new[] { (a, b), (b, a) }) if (next.TryGetValue(from, out var there)) there.Add(to); else next[from] = [to];
        var done = new HashSet<int>();
        foreach (var start in next.Keys.Where(v => next[v].Count == 2).Order())
        {
            if (!done.Add(start)) continue;
            var line = new List<int> { start };
            while (next[line[^1]].Where(n => next[n].Count == 2 && done.Add(n)).Select(n => (int?)n).FirstOrDefault() is { } on) line.Add(on);
            if (line.Count < 3) continue;
            if (next[line[^1]].Contains(start)) line.Add(start);
            yield return (_plane[_edges[MeshTopology.Key(line[0], line[1])][0]] is { Length: > 0 } name ? name : "skin", "its open edge", [.. line.Select(p => _at[p][0])]);
        }
    }

    // ---- steps aside ----

    private readonly record struct Aside(int From, int To, float Wide, float Turn, int Way);      // Way: to which side it goes

    // An edge sideways between two runs that go the same way, one of them long enough to be a line. wide: several edges too, a step as well but no stairs.
    private List<Aside> Asides(int[] line, float[] turns, bool wide = false)
    {
        var found = new List<Aside>();
        List<int> bends = [0, .. Enumerable.Range(1, Math.Max(line.Length - 2, 0)).Where(i => MathF.Abs(turns[i]) > Bend), line.Length - 1];
        float Far(int from, int to) { var sum = 0f; for (var i = from; i < to; i++) sum += Vector3.Distance(_points[line[i]], _points[line[i + 1]]); return sum; }
        for (var x = 1; x + 2 < bends.Count; x++)
        {
            var (i, j) = (bends[x], bends[x + 1]);
            if (j != i + 1 && !wide || turns[i] * turns[j] >= 0f || MathF.Max(MathF.Abs(turns[i]), MathF.Abs(turns[j])) > Back) continue;
            var far = Far(i, j);
            if (far < LeastStep * _height || Math.Max(i - bends[x - 1], bends[x + 2] - j) < Long || MathF.Max(Far(bends[x - 1], i), Far(j, bends[x + 2])) < 2f * far) continue;
            found.Add(new Aside(line[i], line[j], far, MathF.Max(MathF.Abs(turns[i]), MathF.Abs(turns[j])), MathF.Sign(turns[i])));
        }
        return found;
    }

    private (int Bends, int Asides, int Parts, float Wide, float Most) Count(string[] plane, HashSet<string> of)
    {
        var (bends, asides, wide, most) = (0, 0, 0f, 0f);
        foreach (var line in Lines(plane, of))
        {
            var turns = Turns(line.Points);
            bends += turns.Count(t => MathF.Abs(t) > Bend);
            asides += Asides(line.Points, turns).Count;
            foreach (var a in Asides(line.Points, turns, true)) (wide, most) = (wide + a.Wide, MathF.Max(most, a.Wide));
        }
        return (bends, asides, of.Sum(p => Parts(plane, p)), wide, most);
    }

    // In how many pieces a plane lies.
    private int Parts(string[] plane, string name)
    {
        var (left, parts) = (Enumerable.Range(0, plane.Length).Where(f => plane[f] == name && _round[f].Length > 0).ToHashSet(), 0);
        var open = new Stack<int>();
        while (left.Count > 0)
        {
            parts++;
            open.Push(left.First());
            left.Remove(open.Peek());
            while (open.TryPop(out var f))
                foreach (var next in Sides(f).SelectMany(e => _edges[e])) if (left.Remove(next)) open.Push(next);
        }
        return parts;
    }

    private IEnumerable<(int A, int B)> Sides(int f) => _round[f].Select((p, i) => MeshTopology.Key(p, _round[f][(i + 1) % _round[f].Length]));

    // From the edge aside on, the quads of its plane that lie along the other one.
    private List<int> Column(string[] plane, int face, (int, int) edge, string other)
    {
        var (own, column) = (plane[face], new List<int>());
        for (var f = face; _round[f].Length == 4 && plane[f] == own && !column.Contains(f); )
        {
            var sides = Sides(f).ToArray();
            var at = Array.IndexOf(sides, edge);
            if (at < 0 || !new[] { sides[(at + 1) % 4], sides[(at + 3) % 4] }.Any(e => _edges[e].Any(g => plane[g] == other))) break;
            column.Add(f);
            edge = sides[(at + 2) % 4];
            if (_edges[edge].Where(g => g != f).ToArray() is not [var next]) break;
            f = next;
        }
        return column;
    }

    // Whether the faces may go to a plane by the way they look.
    private bool Fits(string[] plane, List<int> faces, string to)
    {
        // What of it lies beside them: the same name may be on both sides of a body.
        var near = faces.SelectMany(f => Sides(f)).SelectMany(e => _edges[e]).Where(g => plane[g] == to).ToHashSet();
        var open = new Stack<int>(near);
        while (open.TryPop(out var f)) foreach (var g in Sides(f).SelectMany(e => _edges[e])) if (plane[g] == to && near.Add(g)) open.Push(g);
        var way = Unit(near.Concat(faces).Aggregate(Vector3.Zero, (sum, f) => sum + _areas[f]));
        return faces.All(f => _areas[f] == Vector3.Zero || Leaks.Angle(Unit(_areas[f]), way) <= Bent);
    }

    // The fewest faces that take the steps of a border away, one after the other: each to its new plane. Two small ones that become one large are no gain. left: steps nothing takes.
    private Dictionary<int, string> Mend(Line line, out int left)
    {
        var (plane, goes) = ((string[])_plane.Clone(), new Dictionary<int, string>());
        var both = new HashSet<string> { line.One, line.Other };
        var its = line.Points.ToHashSet();
        List<Aside> Its() => [.. Lines(plane, both).Where(l => l.One == line.One && l.Other == line.Other && l.Points.Any(its.Contains)).SelectMany(l => Asides(l.Points, Turns(l.Points)))];
        var now = Count(plane, both);
        for (var round = 0; ; round++)
        {
            var asides = Its();
            left = asides.Count;
            if (left == 0 || round > 12) return goes;
            (float Price, List<int> Faces, string To, (int, int, int, float, float) Then)? best = null;
            foreach (var aside in asides)
            {
                var edge = MeshTopology.Key(aside.From, aside.To);
                foreach (var f in _edges[edge])
                {
                    var to = plane[f] == line.One ? line.Other : line.One;
                    var column = Column(plane, f, edge, to);
                    if (column.Count == 0 || !Fits(plane, column, to)) continue;
                    var own = plane[f];
                    foreach (var c in column) plane[c] = to;
                    var then = Count(plane, both);
                    foreach (var c in column) plane[c] = own;
                    if (then.Bends >= now.Bends || then.Asides >= now.Asides || then.Parts > now.Parts || then.Wide >= now.Wide - 1e-4f || then.Most > now.Most * 1.1f || !plane.Where((p, i) => p == own && !column.Contains(i)).Any()) continue;
                    var price = column.Count / (float)(now.Asides - then.Asides);
                    if (best == null || price < best.Value.Price) best = (price, column, to, then);
                }
            }
            if (best is not { } take) return goes;
            foreach (var f in take.Faces)
            {
                plane[f] = take.To;
                if (_plane[f] == take.To) goes.Remove(f); else goes[f] = take.To;
            }
            now = take.Then;
        }
    }

    // ---- points off the line ----

    // How far each point lies aside of the line of its two neighbours, in m, plus one way and minus the other.
    private static float[] Offs(int[] line, Func<int, Vector3> at, Func<int, Vector3> normal)
    {
        var offs = new float[line.Length];
        for (var i = 1; i + 1 < line.Length; i++)
        {
            var (a, b) = (at(line[i - 1]), at(line[i + 1]));
            offs[i] = Vector3.Dot(at(line[i]) - a, Vector3.Cross(normal(line[i]), Unit(b - a)));
        }
        return offs;
    }

    // How far a point was moved out of a line that is straight else: it bends there, and both its neighbours half as much the other way. 0: it is a corner, or goes on round.
    private static float Off(float[] offs, int i)
    {
        if (i < 2 || i + 2 >= offs.Length) return 0f;
        var (own, side) = (MathF.Abs(offs[i]), MathF.Sign(offs[i]));
        var (a, b) = (-offs[i - 1] * side, -offs[i + 1] * side);
        return MathF.Min(a, b) < Bends * own || MathF.Max(a, b) > own ? 0f : (own + (a + b) * 0.5f) / 1.5f;
    }

    private string Straight(Line line, int i)
    {
        string At(int p) => FormattableString.Invariant($"{_points[p].X:0.####},{_points[p].Y:0.####},{_points[p].Z:0.####}");
        return $"straight border={line.One}/{line.Other} corners={At(line.Points[i - 1])}:{At(line.Points[i + 1])}";
    }

    // ---- what is told ----

    // The largest first.
    public List<Rough> Find()
    {
        var found = new List<Rough>();
        foreach (var line in Lines(_plane))
        {
            var points = line.Points;
            if (points.Length < Long + 2) continue;
            var turns = Turns(points);
            var asides = Asides(points, turns).Where(a => Seen(a.From, a.To)).ToList();
            var told = new HashSet<int>();
            if (asides.Count > 0 && Mend(line, out var left) is { Count: > 0 } goes)
            {
                var (first, bends) = (asides.MaxBy(a => a.Wide), turns.Count(t => MathF.Abs(t) > Bend));
                var step = string.Join("; ", goes.GroupBy(g => g.Value).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"plane {Check.Listed(g.Select(p => p.Key), 400)} to={g.Key}"));
                var tooth = goes.Count <= 2 && bends > 2 && (asides.Count == 1 || asides.Count == 2 && asides[0].Way != asides[1].Way);
                found.Add(new Rough(tooth ? RoughKind.Tooth : RoughKind.Stairs, line.One, line.Other, Middle(first.From, first.To), first.Wide, first.Turn, asides.Count, step) { Faces = [.. goes.Keys], Left = left });
                foreach (var a in asides) { told.Add(a.From); told.Add(a.To); }
            }
            var offs = Offs(points, p => _points[p], p => _normals[p]);
            for (var i = 2; i + 2 < points.Length; i++)
                if (Off(offs, i) is var off && off >= LeastOff * _height && !told.Contains(points[i]) && !told.Contains(points[i - 1]) && !told.Contains(points[i + 1]) && Seen(points[i], points[i + 1]))
                    found.Add(new Rough(RoughKind.Off, line.One, line.Other, _points[points[i]], off, MathF.Abs(turns[i]), 1, Straight(line, i)));
            if (points[0] == points[^1]) continue;
            foreach (var end in new[] { points, points.Reverse().ToArray() })
            {
                var (wide, turn, run) = (Vector3.Distance(_points[end[0]], _points[end[1]]), MathF.Abs(Turn(end[0], end[1], end[2])), 0f);
                if (turn is < Turned or > 180f - Turned || wide < LeastHook * _height || told.Contains(end[1]) || !Seen(end[0], end[1])) continue;
                var on = 1;
                for (; on + 1 < end.Length && (on == 1 || MathF.Abs(Turn(end[on - 1], end[on], end[on + 1])) <= Bend); on++) run += Vector3.Distance(_points[end[on]], _points[end[on + 1]]);
                if (on > Long && run > 3f * wide) found.Add(new Rough(RoughKind.Hook, line.One, line.Other, _points[end[1]], wide, turn, 1, ""));
            }
        }
        found.AddRange(Scraps());
        found.AddRange(Slits());
        found.AddRange(Notches());
        return [.. found.OrderBy(r => r.Kind == RoughKind.Hook).ThenByDescending(r => r.Aside)];

        Vector3 Middle(int a, int b) => (_points[a] + _points[b]) * 0.5f;
        bool Seen(int a, int b) => _edges[MeshTopology.Key(a, b)] is [var f, var g] && _seen(f, g);
    }

    // What this mesh has that the older one hasn't. A notch is that side's that lay elsewhere before: the other one is as unlike it.
    public static List<Rough> New(MeshFile now, MeshFile old)
    {
        var found = new RoughBorders(now).Find();
        if (found.Count == 0) return found;
        found = New(found, new RoughBorders(old).Find());
        if (!found.Exists(r => r.Kind == RoughKind.Notch)) return found;
        var lay = old.Vertices.ToHashSet();
        found.RemoveAll(r => r.Kind == RoughKind.Notch && lay.Contains(r.At));
        return found;
    }

    // Only what the older one hasn't, or has less of.
    public static List<Rough> New(List<Rough> now, List<Rough> old) =>
        [.. now.Where(r => !old.Exists(o => o.Kind == r.Kind && Vector3.Distance(o.At, r.At) < 0.03f && r.Aside < o.Aside * 1.25f && r.Count <= o.Count))];
}

// What `check` and `ready` say of them.
public sealed class RoughRows
{
    private const int Most = 6;

    private readonly string _name;
    private readonly bool _held;
    public readonly List<Rough> Told, Hints;            // Hints: hooks, which are often meant

    // than: only what that one hasn't.
    public RoughRows(Model model, Model? than)
    {
        // Whether a hem that is unlike the other side's was cut so nobody can tell: a notch is told where there was none.
        var found = than != null ? RoughBorders.New(model.Body, than.Body) : [.. new RoughBorders(model.Body).Find().Where(r => r.Kind != RoughKind.Notch)];
        (_name, _held, Told, Hints) = (model.Name, than != null, [.. found.Where(r => r.Kind != RoughKind.Hook)], [.. found.Where(r => r.Kind == RoughKind.Hook)]);
    }

    public string Verdict()
    {
        var n = Told.Select(r => (r.One, r.Other)).Distinct().Count();
        return n == 0 ? "" : $"{Steps.Of(n, "borders")} {(n == 1 ? "is" : "are")} {(_held ? "less clean" : "not clean")}";
    }

    public string Describe(int most, bool hints)
    {
        var text = new StringBuilder();
        foreach (var r in Told.Take(Math.Max(most, 1))) text.Append($"{r.Says}\n{(r.Step.Length > 0 ? $"   to try: edit {_name} do=\"{r.Step}\"\n" : "")}");
        if (Told.Count > Math.Max(most, 1)) text.Append($"and {Told.Count - Math.Max(most, 1)} more places where a border isn't clean (all=true)\n");
        if (hints && Hints.Count > 0) text.Append($"a hint: {string.Join("; ", Hints.Take(Most).Select(r => r.Says))}{(Hints.Count > Most ? $"; and {Hints.Count - Most} more" : "")}\n");
        return text.ToString();
    }

    // Whether a border is meant to run so no number tells: one row for all, with the steps for the largest that don't touch each other.
    public ReadyRow Row()
    {
        if (Told.Count == 0) return new ReadyRow { Id = "borders", State = ReadyState.Passed };
        var (most, taken) = (Told.Take(Most).ToArray(), new HashSet<int>());
        var steps = most.Where(r => !r.Faces.Any(taken.Contains)).Where(r => { taken.UnionWith(r.Faces); return true; }).OrderBy(r => r.Faces.Length == 0).Select(r => r.Step).Where(s => s.Length > 0).ToArray();
        return new ReadyRow
        {
            Id = "borders", State = ReadyState.Look, Past = 0.8f, Size = Told.Count, Unit = " places", At = Told[0].At, Try = steps.Length > 0 ? $"edit {_name} do=\"{string.Join("; ", steps)}\"" : "",
            Picture = FormattableString.Invariant($"look {_name} close=near:{Told[0].At.X:0.###},{Told[0].At.Y:0.###},{Told[0].At.Z:0.###},0.1"),
            Says = $"{string.Join("; ", most.Select(r => r.Says))}{(Told.Count > most.Length ? $"; and {Told.Count - most.Length} smaller places" : "")}: is it meant so?",
        };
    }
}
