//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `plane <faces> like=<mesh>`: the planes of another mesh where the two have the same faces, be they moved or
//  turned as a whole (a hand that two figures share). How they lie to each other is found by faces of one shape
//  (Fits); then each face is of the plane on whose faces it lies. A mesh whose planes have no names has them all the
//  same, between its sharp lines (its islands of shading): they are named by their bone and a number.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private void PlaneLike(Words words)
    {
        if (words["to"] != null || words["gradient"] != null) throw new ArtException($"`{words.Text}`: like= brings the names, so without to= and gradient=");
        var faces = Faces(words, alike: true);
        var name = words["like"]!;
        var source = other == null ? throw new ArtException($"`{words.Text}`: no other mesh is to be had here") : other(name);
        var planes = source.Faces.Select(f => f.Plane).ToArray();
        var byLines = planes.All(p => p.Length == 0);
        if (byLines && source.SharpEdges.Count == 0) throw new ArtException($"`{words.Text}`: {name} has no planes, neither names nor sharp lines between them");
        if (byLines) planes = Lined(source);
        var within = words.Number("within") ?? 0.001f;
        if (within is < 0.0001f or > 0.05f) throw new ArtException($"`{words.Text}`: within is 0.0001 to 0.05 metres");
        var (all, theirs) = (Mesh.Faces.ToArray(), source.Faces.ToArray());
        var chosen = Numbers(faces).Where(f => MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count)).ToArray();
        var fits = Fits.Find(Mesh, all, chosen, source, theirs, within);

        // Each face by what lies under its middle and under places near its corners: theirs may be cut otherwise.
        var tree = TreeOf(source, theirs);
        var middles = new Dictionary<(int, int, int), List<int>>();
        (int, int, int) Cell(Vector3 p) => ((int)MathF.Floor(p.X / within), (int)MathF.Floor(p.Y / within), (int)MathF.Floor(p.Z / within));
        for (var f = 0; f < theirs.Length; f++)
            if (MeshFile.IsFaceUsable(theirs[f], source.Vertices.Count))
                (middles.TryGetValue(Cell(Choice.Middle(source, theirs[f])), out var here) ? here : middles[Cell(Choice.Middle(source, theirs[f]))] = []).Add(f);
        // The very same face, its corners as many and its middle there.
        int Same(int f, Vector3 at, Vector3 way)
        {
            var (x, y, z) = Cell(at);
            var (best, nearest) = (-1, within);
            for (var i = 0; i < 27; i++)
                foreach (var o in middles.GetValueOrDefault((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), []))
                    if (theirs[o].Vertices.Length == all[f].Vertices.Length && Vector3.Distance(Choice.Middle(source, theirs[o]), at) is var d && d <= nearest && Vector3.Dot(Choice.Normal(source, theirs[o]), way) > 0.9f) (best, nearest) = (o, d);
            return best;
        }
        var by = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var (none, unnamed) = (new List<int>(), 0);
        foreach (var f in chosen)
        {
            var (middle, normal) = (Choice.Middle(Mesh, all[f]), Choice.Normal(Mesh, all[f]));
            var found = false;
            foreach (var fit in fits)
            {
                var way = Vector3.TransformNormal(normal, fit);
                var votes = new Dictionary<string, int>(StringComparer.Ordinal);
                var tried = 0;
                if (Same(f, Vector3.Transform(middle, fit), way) is >= 0 and var same) votes[planes[same]] = 1;
                else foreach (var p in all[f].Vertices.Select(v => Vector3.Lerp(middle, Mesh.Vertices[v], 0.6f)).Append(middle))
                {
                    tried++;
                    var at = Vector3.Transform(p, fit);
                    if (!tree.Raycast(at + way * within * 2f, -way, within * 4f, out _, out var hit) || Vector3.Dot(Choice.Normal(source, theirs[hit]), way) < 0.9f) continue;
                    votes[planes[hit]] = votes.GetValueOrDefault(planes[hit]) + 1;
                }
                if (votes.Values.Sum() * 2 <= tried) continue;
                found = true;
                var plane = votes.MaxBy(v => v.Value).Key;
                if (plane.Length == 0) { unnamed++; break; }
                if (!by.TryGetValue(plane, out var list)) by[plane] = list = [];
                list.Add(f);
                break;
            }
            if (!found) none.Add(f);
        }
        if (by.Count == 0) throw new ArtException($"`{words.Text}`: none of these faces has its like in {name}{(fits.Count > 0 ? " that is in a plane" : FormattableString.Invariant($": their shapes differ by more than {within * 1000f:0.##} mm (within=)"))}");

        var its = by.Keys.ToDictionary(p => p, p => MeshPlanes.Mean(source, theirs.Where((_, f) => planes[f] == p)), StringComparer.Ordinal);
        var joined = by.Keys.Where(p => Enumerable.Range(0, all.Length).Any(f => !faces[f] && all[f].Plane == p)).ToArray();
        var edit = Begin();
        foreach (var (plane, list) in by)
        {
            float? tone = words["tone"] switch
            {
                null => its[plane],
                "keep" => null,
                "mean" => MeshPlanes.Mean(Mesh, list.Select(f => all[f])),
                _ => Tone(words) is (var value, var add) && add ? Math.Clamp(its[plane] + value!.Value, 0f, 1f) : value,
            };
            MeshPlanes.Assign(edit, list, plane, null, tone);
        }
        Mesh = edit.Commit().Mesh;
        _last = [.. by.Values.SelectMany(l => l).Order()];
        Said.Add($"{Of(by.Count, "planes")} of {name}{(byLines ? " (between its sharp lines, for it has no names)" : "")} on {Of(_last.Length, "faces")}: {Look.Few([.. by.Select(p => $"{p.Key} ({p.Value.Count})")], 30)}"
            + (none.Count > 0 ? $"; {Of(none.Count, "faces")} without their like there: {Check.Listed(none)}" : "")
            + (unnamed > 0 ? $"; {Of(unnamed, "faces")} whose like is in no plane" : "")
            + (joined.Length > 0 ? $"; {string.Join(", ", joined)} had faces here already, which take its tone too" : ""));
    }

    private static string[] Lined(MeshFile mesh)
    {
        Difference.Islands(mesh, out var of);
        var (all, names, counts) = (mesh.Faces.ToArray(), new Dictionary<int, string>(), new Dictionary<string, int>());
        foreach (var island in Enumerable.Range(0, all.Length).Where(f => of[f] >= 0).GroupBy(f => of[f]))
        {
            var bones = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var v in island.SelectMany(f => all[f].Vertices)) foreach (var w in mesh.WeightsOf(v) ?? []) bones[w.Bone] = bones.GetValueOrDefault(w.Bone) + w.Weight;
            var name = bones.Count > 0 ? Where.Said(bones.MaxBy(b => b.Value).Key).Replace(' ', '_') : "plane";
            names[island.Key] = $"{name}_{counts[name] = counts.GetValueOrDefault(name) + 1}";
        }
        return [.. of.Select(i => names.GetValueOrDefault(i, ""))];
    }

    private static MeshRayTree TreeOf(MeshFile mesh, MeshFace[] all) => new Steps(mesh, null).Tree(all);
}

// How faces of one mesh lie to the same ones of another: turned and moved, not scaled nor mirrored. One fit a piece
// that lies otherwise than the rest (a left and a right hand), the one that fits most faces first.
public static class Fits
{
    private const int Seeds = 48, Tries = 400, Sample = 48;

    private sealed class Points(float cell)
    {
        private readonly Dictionary<(int, int, int), List<Vector3>> _cells = [];
        private (int, int, int) Key(Vector3 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell), (int)MathF.Floor(p.Z / cell));
        public void Add(Vector3 p) => (_cells.TryGetValue(Key(p), out var list) ? list : _cells[Key(p)] = []).Add(p);

        // The nearest one, no further than a cell.
        public bool Near(Vector3 p, float reach, out Vector3 found)
        {
            (found, var nearest, var (x, y, z)) = (default, reach, Key(p));
            var any = false;
            for (var i = 0; i < 27; i++)
                if (_cells.TryGetValue((x + i % 3 - 1, y + i / 3 % 3 - 1, z + i / 9 - 1), out var list))
                    foreach (var q in list)
                        if (Vector3.Distance(p, q) is var d && d <= nearest) (found, nearest, any) = (q, d, true);
            return any;
        }
    }

    public static List<Matrix4x4> Find(MeshFile mesh, MeshFace[] all, int[] chosen, MeshFile other, MeshFace[] theirs, float within)
    {
        var points = new Points(within * 4f);
        foreach (var v in theirs.SelectMany(f => f.Vertices).Where(v => (uint)v < (uint)other.Vertices.Count).Distinct()) points.Add(other.Vertices[v]);
        // Theirs by how long they are round.
        var step = within * 4f;
        var round = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < theirs.Length; f++)
        {
            if (!MeshFile.IsFaceUsable(theirs[f], other.Vertices.Count)) continue;
            var key = (theirs[f].Vertices.Length, (int)MathF.Floor(Round(other, theirs[f]) / step));
            (round.TryGetValue(key, out var list) ? list : round[key] = []).Add(f);
        }
        var middles = chosen.ToDictionary(f => f, f => Choice.Middle(mesh, all[f]));
        bool Fit(int f, Matrix4x4 at, float reach) => all[f].Vertices.All(v => points.Near(Vector3.Transform(mesh.Vertices[v], at), reach, out _));

        var found = new List<Matrix4x4>();
        var rest = chosen.ToList();
        var least = Math.Min(8, chosen.Length);
        while (rest.Count >= least && found.Count < 12)
        {
            var best = (Fit: Matrix4x4.Identity, Count: rest.Count(f => Fit(f, Matrix4x4.Identity, within)));
            if (best.Count * 10 < rest.Count * 9)
            {
                // The large ones say best how it is turned; of those some from everywhere.
                var large = rest.OrderByDescending(f => Choice.Area(mesh, all[f]).Length()).Take(Math.Max(Seeds, rest.Count / 4)).ToArray();
                var rough = new List<(Matrix4x4 Fit, int Count, int Seed)>();
                for (var s = 0; s < Math.Min(Seeds, large.Length); s++)
                {
                    var seed = large[s * large.Length / Math.Min(Seeds, large.Length)];
                    var near = rest.OrderBy(f => Vector3.DistanceSquared(middles[f], middles[seed])).Take(Sample).ToArray();
                    var tries = 0;
                    var cell = (int)MathF.Floor(Round(mesh, all[seed]) / step);
                    for (var c = cell - 1; c <= cell + 1; c++)
                        foreach (var like in round.GetValueOrDefault((all[seed].Vertices.Length, c), []))
                            for (var turn = 0; turn < all[seed].Vertices.Length && tries < Tries; turn++)
                            {
                                if (On(mesh, all[seed], other, theirs[like], turn, within * 2f) is not { } at) continue;
                                tries++;
                                rough.Add((at, near.Count(f => Fit(f, at, within * 4f)), seed));
                            }
                }
                foreach (var (at, count, seed) in rough.OrderByDescending(r => r.Count).Take(8))
                {
                    if (count < Math.Min(4, rest.Count)) break;
                    // From the seed outwards, each time by all that fits so far.
                    var fit = at;
                    var far = rest.Max(f => Vector3.Distance(middles[f], middles[seed]));
                    foreach (var share in (float[])[0.1f, 0.25f, 0.5f, 1f, 1f, 1f])
                        fit = Better(fit, [.. rest.Where(f => Vector3.Distance(middles[f], middles[seed]) <= far * share + 1e-4f).SelectMany(f => all[f].Vertices).Distinct().Select(v => mesh.Vertices[v])], points, within * 4f);
                    var its = rest.Count(f => Fit(f, fit, within));
                    if (its > best.Count) best = (fit, its);
                }
            }
            if (best.Count < least) break;
            found.Add(best.Fit);
            rest.RemoveAll(f => Fit(f, best.Fit, within));
        }
        return found;
    }

    private static float Round(MeshFile mesh, MeshFace face)
    {
        var sum = 0f;
        for (var k = 0; k < face.Vertices.Length; k++) sum += Vector3.Distance(mesh.Vertices[face.Vertices[k]], mesh.Vertices[face.Vertices[(k + 1) % face.Vertices.Length]]);
        return sum;
    }

    // One face laid on another, its first corner on that one's `turn`th; null: they are not alike.
    private static Matrix4x4? On(MeshFile mesh, MeshFace face, MeshFile other, MeshFace like, int turn, float off)
    {
        var n = face.Vertices.Length;
        Vector3 A(int k) => mesh.Vertices[face.Vertices[k % n]];
        Vector3 B(int k) => other.Vertices[like.Vertices[(k + turn) % n]];
        for (var k = 0; k < n; k++)
            if (MathF.Abs(Vector3.Distance(A(k), A(k + 1)) - Vector3.Distance(B(k), B(k + 1))) > off || MathF.Abs(Vector3.Distance(A(k), A(k + 2)) - Vector3.Distance(B(k), B(k + 2))) > off) return null;
        var longest = Enumerable.Range(0, n).MaxBy(k => Vector3.DistanceSquared(A(k), A(k + 1)));
        if (Frame(A(longest), A(longest + 1), Choice.Normal(mesh, face), Choice.Middle(mesh, face)) is not { } a || Frame(B(longest), B(longest + 1), Choice.Normal(other, like), Choice.Middle(other, like)) is not { } b) return null;
        return Matrix4x4.Invert(a, out var back) ? back * b : null;
    }

    private static Matrix4x4? Frame(Vector3 a, Vector3 b, Vector3 normal, Vector3 middle)
    {
        var x = b - a - normal * Vector3.Dot(b - a, normal);
        if (normal == Vector3.Zero || x.LengthSquared() < 1e-14f) return null;
        x = Vector3.Normalize(x);
        var y = Vector3.Cross(normal, x);
        return new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, normal.X, normal.Y, normal.Z, 0f, middle.X, middle.Y, middle.Z, 1f);
    }

    // The small turn and move that bring the points nearer to those they lie by.
    private static Matrix4x4 Better(Matrix4x4 at, Vector3[] from, Points points, float reach)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var pairs = new List<(Vector3 P, Vector3 Q)>();
            foreach (var v in from)
                if (Vector3.Transform(v, at) is var p && points.Near(p, reach, out var q)) pairs.Add((p, q));
            if (pairs.Count < 4) return at;
            var (cp, cq) = (pairs.Aggregate(Vector3.Zero, (s, x) => s + x.P) / pairs.Count, pairs.Aggregate(Vector3.Zero, (s, x) => s + x.Q) / pairs.Count);
            // The turn w with p + w x p nearest to q: (sum |p|2 - p p) w = sum p x q.
            var (r0, r1, r2, right) = (Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero);
            foreach (var (P, Q) in pairs)
            {
                var (p, q) = (P - cp, Q - cq);
                var size = p.LengthSquared();
                r0 += new Vector3(size, 0f, 0f) - p * p.X;
                r1 += new Vector3(0f, size, 0f) - p * p.Y;
                r2 += new Vector3(0f, 0f, size) - p * p.Z;
                right += Vector3.Cross(p, q);
            }
            var whole = Vector3.Dot(r0, Vector3.Cross(r1, r2));
            var turn = Matrix4x4.Identity;
            if (MathF.Abs(whole) > 1e-24f)
            {
                var w = (Vector3.Cross(r1, r2) * right.X + Vector3.Cross(r2, r0) * right.Y + Vector3.Cross(r0, r1) * right.Z) / whole;
                if (w.Length() is > 1e-9f and < 1f) turn = Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(w), w.Length());
            }
            at = at * Matrix4x4.CreateTranslation(-cp) * turn * Matrix4x4.CreateTranslation(cq);
        }
        return at;
    }
}
