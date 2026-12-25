//
//  A .mesh's islands: faces joined through edges that aren't sharp, as the import's `island_normals` finds them
//  (NoZ.Editor.Graphics3D.MeshIslands, the same code; docs/MeshFormat.md "Island normals"), read off the
//  file's own surface at rest.
//
//  With island normals every corner of an island is lit by one normal, so an island has to be a plane that
//  faces one way. `Turn` says how far it is from that: the angle to the island's normal that 95 in 100 of its
//  area stay within (Worst: the face that turns most). An arm in one island turns 90 degrees: its average means nothing.
//  Only what is seen counts there (Look: from round about and above, at rest): a lining or what a fringe covers pulls
//  at the normal as the import has it, but how far it is off nobody sees.
//
//  Two kinds of island turn too far. A bent one turns as a whole: it wants a line. A folded one is a plane but for a
//  few faces (Folded: without the FoldedShare of it that is furthest off it stays within the limit): those faces want
//  mending or another island, a line through it helps nothing.
//
//  Seams: two islands of one colour that meet on the middle plane (MeshMiddle: x = 0 or near it) at a small angle. Each half has its own
//  normal, so a form that should be one plane shows a line down its middle.
//
//  Split parts such an island into planes along the edges it has: a proposal to be looked at (README "Islands"),
//  no substitute for looking. Faces gather round k seeds that face different ways (the faces' area pulls them
//  to the plane they face most like), then the lines between are drawn straight: a line costs its length, less
//  where the form turns under it, so it runs along the kneecap's or the calf's own edge when there is one. k
//  grows from 2 until every plane turns less than the limit. Scraps under `least` go to the plane beside them.
//

using System.Globalization;
using System.Numerics;
using MeshConvert.AutoRig;
using NoZ.Editor.Graphics3D;

namespace MeshConvert;

public sealed class Island
{
    public int Number;
    public int[] Faces = [];
    public Vector3 Normal, Lo, Hi, At;
    public float Area;                      // m2
    public float Turn, Worst;               // degrees, of what is seen
    public float Seen;                      // m2 of it
    public string Gradient = "", Bone = "", Plane = "";

    public string Text => string.Create(CultureInfo.InvariantCulture,
        $"{Turn,3:0} deg (worst {Worst,3:0}) {Seen * 1e4f,6:0.#} cm2 {Faces.Length,4} faces  {(Plane.Length > 0 ? $"{Plane}, " : "") + Gradient,-22} {Bone,-14} at {At.X * 100:0} {At.Y * 100:0} {At.Z * 100:0} cm, y {Lo.Y * 100:0}..{Hi.Y * 100:0}, faces {Normal.X:0.0} {Normal.Y:0.0} {Normal.Z:0.0}");
}

// Two islands that meet on the middle plane: the angle between their normals, how long they meet and where.
public readonly record struct IslandSeam(Island A, Island B, float Angle, float Length, float Low, float High, float Z)
{
    public string Text => string.Create(CultureInfo.InvariantCulture,
        $"{Angle,3:0} deg {Length * 100,5:0.#} cm  {(A.Plane.Length > 0 || B.Plane.Length > 0 ? $"{Named(A)} and {Named(B)}, " : "") + A.Gradient,-22} {A.Bone,-14} y {Low * 100:0}..{High * 100:0}, z {Z * 100:0} cm");

    private static string Named(Island i) => i.Plane.Length > 0 ? i.Plane : "no plane";
}

public sealed class IslandMap
{
    public const float FoldedShare = 0.15f;
    private const float Near = 1e-3f;       // m off the middle that is still on it
    private const float SeenShare = 0.2f;   // of a face, in the view that shows most of it

    public MeshText Mesh = new();
    public List<MeshFace> Faces = [];
    public int[] Face = [];                 // each face's island, -1 not drawn
    public Vector3[] Areas = [];            // each face's normal, its area long
    public float Middle;                    // the x its halves meet at
    public bool[] Seen = [];                // each face: some view shows it
    public List<Island> Islands = [];       // by number
    public Dictionary<(int, int), List<int>> Edges = [];

    public static IslandMap Load(string path)
    {
        var map = Of(MeshText.Read(path));
        if (map.Faces.Count == 0) throw new ArgumentException($"{Path.GetFileName(path)} has no surface of its own (a kit): ask its item");
        var weights = RigFile.Read(path).Weights();
        foreach (var island in map.Islands)
        {
            var share = new Dictionary<string, float>();
            foreach (var f in island.Faces)
                foreach (var v in map.Faces[f].Vertices)
                    foreach (var (bone, w) in weights[v]) share[bone] = share.GetValueOrDefault(bone) + w * map.Areas[f].Length();
            if (share.Count > 0) island.Bone = share.MaxBy(s => s.Value).Key is var name && name.Contains(':') ? name[(name.LastIndexOf(':') + 1)..] : name;
        }
        return map;
    }

    public static IslandMap Of(MeshText mesh)
    {
        var map = new IslandMap { Mesh = mesh, Middle = MeshMiddle.Of(mesh.Vertices) };
        var smooth = new List<bool>();
        var angle = new List<float>();
        var usable = new List<bool>();
        var areas = new List<Vector3>();
        foreach (var group in mesh.Groups)
            foreach (var face in group.Faces)
            {
                var flag = face.Smooth ?? group.Smooth;
                map.Faces.Add(face);
                smooth.Add(flag ?? true);
                angle.Add(mesh.SmoothAngle ?? (flag == true ? 180f : 30f));
                var v = face.Vertices;
                var area = Vector3.Zero;
                for (var k = 1; k + 1 < v.Length; k++) area += Vector3.Cross(mesh.Vertices[v[k]] - mesh.Vertices[v[0]], mesh.Vertices[v[k + 1]] - mesh.Vertices[v[0]]) * 0.5f;
                usable.Add(group.Drawn && area.LengthSquared() > 1e-20f);
                areas.Add(area);
            }
        map.Areas = [.. areas];
        map.Look([.. Enumerable.Range(0, areas.Count).Where(f => usable[f])]);
        var faces = map.Faces.Select(f => f.Vertices).ToArray();
        for (var f = 0; f < faces.Length; f++)
            for (var k = 0; usable[f] && k < faces[f].Length; k++)
            {
                var key = MeshIslands.Key(faces[f][k], faces[f][(k + 1) % faces[f].Length]);
                if (!map.Edges.TryGetValue(key, out var list)) map.Edges[key] = list = [];
                list.Add(f);
            }
        var marked = mesh.SharpEdges.Select(e => MeshIslands.Key(e.A, e.B)).ToHashSet();
        map.Face = MeshIslands.Find(faces, smooth, usable, marked,
            (a, b) => angle[a] == angle[b] && (angle[a] >= 180f || Angle(map.Areas[a], map.Areas[b]) <= angle[a]), out var count);
        for (var i = 0; i < count; i++) map.Islands.Add(new Island { Number = i });
        foreach (var g in Enumerable.Range(0, faces.Length).Where(f => map.Face[f] >= 0).GroupBy(f => map.Face[f])) map.Measure(map.Islands[g.Key], [.. g]);
        return map;
    }

    public Vector3 Centre(int f) => Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + Mesh.Vertices[v]) / Faces[f].Vertices.Length;

    private void Measure(Island island, int[] faces)
    {
        island.Faces = faces;
        var sum = Vector3.Zero;
        (island.Lo, island.Hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var f in faces)
        {
            sum += Areas[f];
            island.Area += Areas[f].Length();
            island.At += Centre(f) * Areas[f].Length();
            foreach (var v in Faces[f].Vertices) (island.Lo, island.Hi) = (Vector3.Min(island.Lo, Mesh.Vertices[v]), Vector3.Max(island.Hi, Mesh.Vertices[v]));
        }
        island.At /= island.Area;
        island.Normal = MeshIslands.Normal((sum, island.Area));
        (island.Turn, island.Worst) = Spread(faces, island.Normal);
        island.Seen = faces.Sum(f => Seen[f] ? Areas[f].Length() : 0f);
        island.Gradient = faces.GroupBy(f => Faces[f].Gradient).MaxBy(g => g.Sum(f => Areas[f].Length()))!.Key;
        island.Plane = faces.GroupBy(f => Faces[f].Plane).MaxBy(g => g.Sum(f => Areas[f].Length()))!.Key;
    }

    // Which faces show, looked at from round about and above, not from far below: the lining of a hem is out of sight.
    private void Look(int[] drawn)
    {
        Seen = new bool[Faces.Count];
        var (corners, of) = (new List<int>(), new List<int>());
        foreach (var f in drawn)
            for (var (v, k) = (Faces[f].Vertices, 1); k + 1 < v.Length; k++)
            {
                corners.AddRange([v[0], v[k], v[k + 1]]);
                of.Add(f);
            }
        if (of.Count == 0) return;
        var backs = new MeshBacks([.. Mesh.Vertices], [.. corners], [.. of]);
        var most = new float[Faces.Count];      // the pixels a face would take, in the view that faces it most
        var eyes = MeshBacks.Views.Where(v => v.Y > -0.5f).ToArray();
        Parallel.ForEach(eyes, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) }, eye =>
        {
            if (backs.Draw(eye, 0) is not { } picture) return;
            var pixels = new int[Faces.Count];
            foreach (var f in picture.Face)
                if (f >= 0) pixels[f]++;
            lock (most)
                foreach (var f in drawn)
                {
                    var whole = MathF.Abs(Vector3.Dot(Areas[f], eye)) / (picture.Pixel * picture.Pixel);
                    most[f] = MathF.Max(most[f], whole);
                    if (pixels[f] > 0 && pixels[f] >= whole * SeenShare) Seen[f] = true;
                }
        });
        // One too small to be sure of a pixel is as its neighbours are: it counts.
        foreach (var f in drawn)
            if (most[f] < 2f) Seen[f] = true;
    }

    // The faces of an island seen further off than the limit, when they are few and the rest is a plane; null: it is
    // bent as a whole, or within the limit.
    public int[]? Folded(Island island, float limit)
    {
        var off = island.Faces.Where(f => Seen[f] && Angle(Areas[f], island.Normal) > limit).ToArray();
        return island.Turn > limit && island.Normal != Vector3.Zero && off.Sum(f => Areas[f].Length()) <= FoldedShare * island.Seen ? off : null;
    }

    // Faces that are neighbours on the middle plane in two islands less than `angle` apart, a seam a pair, the longest first.
    // By place, not by vertex: halves that aren't joined there count as well.
    public List<IslandSeam> Seams(float angle)
    {
        var rows = new Dictionary<((int, int), (int, int)), List<int>>();
        (int, int)? At(int v) => Mesh.Vertices[v] is var p && MathF.Abs(p.X - Middle) < Near ? ((int)MathF.Round(p.Y * 5000), (int)MathF.Round(p.Z * 5000)) : null;
        for (var f = 0; f < Faces.Count; f++)
            for (var (v, k) = (Faces[f].Vertices, 0); Face[f] >= 0 && k < v.Length; k++)
            {
                if (At(v[k]) is not { } a || At(v[(k + 1) % v.Length]) is not { } b || a == b) continue;
                var key = a.CompareTo(b) < 0 ? (a, b) : (b, a);
                if (!rows.TryGetValue(key, out var list)) rows[key] = list = [];
                list.Add(f);
            }
        var seams = new Dictionary<(int, int), IslandSeam>();
        foreach (var ((a, b), list) in rows)
        {
            if (list.Count != 2 || !Seen[list[0]] || !Seen[list[1]]) continue;
            var (one, two) = (Math.Min(Face[list[0]], Face[list[1]]), Math.Max(Face[list[0]], Face[list[1]]));
            if (one == two || (Centre(list[0]).X - Middle) * (Centre(list[1]).X - Middle) >= 0f || Faces[list[0]].Gradient != Faces[list[1]].Gradient) continue;
            var between = Angle(Islands[one].Normal, Islands[two].Normal);
            if (between >= angle) continue;
            var (low, high) = (MathF.Min(a.Item1, b.Item1) / 5000f, MathF.Max(a.Item1, b.Item1) / 5000f);
            var length = new Vector2(a.Item1 - b.Item1, a.Item2 - b.Item2).Length() / 5000f;
            var z = (a.Item2 + b.Item2) / 10000f;
            seams[(one, two)] = seams.TryGetValue((one, two), out var s)
                ? s with { Length = s.Length + length, Low = MathF.Min(s.Low, low), High = MathF.Max(s.High, high), Z = (s.Z * s.Length + z * length) / (s.Length + length) }
                : new IslandSeam(Islands[one], Islands[two], between, length, low, high, z);
        }
        return [.. seams.Values.OrderByDescending(s => s.Length)];
    }

    public (float Turn, float Worst) Spread(IReadOnlyCollection<int> faces, Vector3 normal)
    {
        var by = faces.Where(f => Seen[f]).Select(f => (Angle: Angle(Areas[f], normal), Area: Areas[f].Length())).OrderBy(x => x.Angle).ToList();
        if (by.Count == 0) return (0, 0);
        if (normal == Vector3.Zero) return (180, 180);
        var left = 0.95f * by.Sum(x => x.Area);
        foreach (var (angle, area) in by)
            if ((left -= area) <= 0) return (angle, by[^1].Angle);
        return (by[^1].Angle, by[^1].Angle);
    }

    public static float Angle(Vector3 a, Vector3 b)
    {
        var l = a.Length() * b.Length();
        return l < 1e-20f ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / l, -1f, 1f)) * 180f / MathF.PI;
    }

    // ---- parting an island ----

    // m2 facing the wrong way that a metre of line costs (more: straighter lines, planes less true); how much of it a
    // real turn (30 degrees or more) saves.
    public const float LineCost = 0.006f;
    private const float TurnSaves = 0.85f;

    // The planes `island` should be parted into (a plane per face, in Faces order): the fewest, up to `most`, that
    // each turn less than `limit`.
    public int[] Split(Island island, float limit, float least, int most, float lineCost = LineCost)
    {
        var faces = island.Faces;
        var at = new Dictionary<int, int>();
        for (var i = 0; i < faces.Length; i++) at[faces[i]] = i;
        var beside = new List<(int To, float Length, float Turn)>[faces.Length];
        for (var i = 0; i < faces.Length; i++) beside[i] = [];
        foreach (var ((a, b), list) in Edges)
        {
            if (list.Count != 2 || !at.TryGetValue(list[0], out var x) || !at.TryGetValue(list[1], out var y)) continue;
            var length = (Mesh.Vertices[a] - Mesh.Vertices[b]).Length();
            var turn = Angle(Areas[list[0]], Areas[list[1]]);
            beside[x].Add((y, length, turn));
            beside[y].Add((x, length, turn));
        }
        var unit = faces.Select(f => Vector3.Normalize(Areas[f])).ToArray();
        var area = faces.Select(f => Areas[f].Length()).ToArray();
        return Split(unit, area, beside, limit, least, most, lineCost, plane => Enumerable.Range(0, plane.Max() + 1).Max(p => PlaneTurn(p, plane, faces)));
    }

    // Of any faces: which way each looks, its size, what it touches (how long, at what angle). turned: how far the worst of the planes turns.
    public static int[] Split(Vector3[] unit, float[] area, List<(int To, float Length, float Turn)>[] beside, float limit, float least, int most, float lineCost, Func<int[], float> turned)
    {
        // Straight lines first; where they join planes past the limit, ones that cost less, then as they fell.
        var best = new int[unit.Length];
        var bestTurn = float.MaxValue;
        for (var k = 2; k <= Math.Min(most, unit.Length) && bestTurn > limit; k++)
            foreach (var cost in (float[])[lineCost, lineCost / 4, 0])
            {
                var plane = Grow(k, unit, area, beside);
                Straighten(plane, k, limit, cost, unit, area, beside);
                Gather(plane, area, least, limit, unit, beside);
                var turn = turned(plane);
                if (turn >= bestTurn) continue;
                (best, bestTurn) = (plane, turn);
                if (turn <= limit) break;
            }
        return best;
    }

    private float PlaneTurn(int p, int[] plane, int[] faces)
    {
        var mine = faces.Where((_, i) => plane[i] == p).ToList();
        return mine.Count == 0 ? 0 : Spread(mine, MeshIslands.Normal((mine.Aggregate(Vector3.Zero, (s, f) => s + Areas[f]), mine.Sum(f => Areas[f].Length())))).Turn;
    }

    private static Vector3[] Normals(int[] plane, int k, Vector3[] unit, float[] area)
    {
        var sum = new Vector3[k];
        for (var i = 0; i < plane.Length; i++)
            if (plane[i] >= 0) sum[plane[i]] += unit[i] * area[i];
        return Array.ConvertAll(sum, s => s.LengthSquared() > 1e-20f ? Vector3.Normalize(s) : Vector3.UnitY);
    }

    // k planes grown from seeds: the face that faces the way most of the island does, then each time the one furthest from any seed's way.
    private static int[] Grow(int k, Vector3[] unit, float[] area, List<(int To, float Length, float Turn)>[] beside)
    {
        var n = unit.Length;
        var seeds = new List<int> { Enumerable.Range(0, n).MaxBy(i => Enumerable.Range(0, n).Sum(j => area[j] * MathF.Max(0, Vector3.Dot(unit[i], unit[j])))) };
        while (seeds.Count < k) seeds.Add(Enumerable.Range(0, n).Where(i => !seeds.Contains(i)).MaxBy(i => MathF.Sqrt(area[i]) * seeds.Min(s => 1 - Vector3.Dot(unit[i], unit[s]))));
        var plane = new int[n];
        var way = seeds.Select(s => unit[s]).ToArray();
        for (var round = 0; round < 12; round++)
        {
            Array.Fill(plane, -1);
            var queue = new PriorityQueue<(int Face, int Plane), float>();
            for (var p = 0; p < k; p++) queue.Enqueue((seeds[p], p), -1);
            while (queue.TryDequeue(out var next, out _))
            {
                if (plane[next.Face] >= 0) continue;
                plane[next.Face] = next.Plane;
                foreach (var (to, _, _) in beside[next.Face])
                    if (plane[to] < 0) queue.Enqueue((to, next.Plane), 1 - Vector3.Dot(unit[to], way[next.Plane]));
            }
            way = Normals(plane, k, unit, area);
            var moved = false;
            for (var p = 0; p < k; p++)
            {
                var seed = Enumerable.Range(0, n).Where(i => plane[i] == p).MaxBy(i => Vector3.Dot(unit[i], way[p]) * 100 + area[i]);
                moved |= seed != seeds[p];
                seeds[p] = seed;
            }
            if (!moved) break;
        }
        return plane;
    }

    // Faces along the lines moved to the plane beside while that makes the lines shorter or the planes truer; never to
    // one that faces more than `limit` off them.
    private static void Straighten(int[] plane, int k, float limit, float lineCost, Vector3[] unit, float[] area, List<(int To, float Length, float Turn)>[] beside)
    {
        for (var round = 0; round < 40; round++)
        {
            var way = Normals(plane, k, unit, area);
            var moved = 0;
            for (var i = 0; i < plane.Length; i++)
            {
                float Cost(int p) => area[i] * (1 - Vector3.Dot(unit[i], way[p])) +
                    lineCost * beside[i].Sum(b => plane[b.To] == p ? 0 : b.Length * (1 - TurnSaves * MathF.Min(1, b.Turn / 30f)));
                var best = plane[i];
                foreach (var p in beside[i].Select(b => plane[b.To]).Distinct())
                    if (Angle(unit[i], way[p]) <= limit && Cost(p) < Cost(best) - 1e-9f) best = p;
                if (best == plane[i]) continue;
                plane[i] = best;
                moved++;
            }
            if (moved == 0) break;
        }
    }

    // Numbered by connected piece, the pieces under `least` m2 given to the neighbour they face most like (one that
    // faces more than `limit` off them all stays).
    private static void Gather(int[] plane, float[] area, float least, float limit, Vector3[] unit, List<(int To, float Length, float Turn)>[] beside)
    {
        while (true)
        {
            var piece = new int[plane.Length];
            Array.Fill(piece, -1);
            var count = 0;
            for (var i = 0; i < plane.Length; i++)
            {
                if (piece[i] >= 0) continue;
                var walk = new Stack<int>([i]);
                piece[i] = count;
                while (walk.TryPop(out var f))
                    foreach (var (to, _, _) in beside[f])
                        if (piece[to] < 0 && plane[to] == plane[f]) { piece[to] = count; walk.Push(to); }
                count++;
            }
            Array.Copy(piece, plane, plane.Length);
            var size = new float[count];
            for (var i = 0; i < plane.Length; i++) size[plane[i]] += area[i];
            var small = Enumerable.Range(0, count).Where(p => size[p] < least).OrderBy(p => size[p]).ToList();
            var way = Normals(plane, count, unit, area);
            var to2 = -1;
            var scrap = -1;
            foreach (var p in small)
            {
                var near = Enumerable.Range(0, plane.Length).Where(i => plane[i] == p).SelectMany(i => beside[i]).Select(b => plane[b.To]).Where(q => q != p && Angle(way[p], way[q]) <= limit).Distinct().ToList();
                if (near.Count == 0) continue;
                (scrap, to2) = (p, near.MaxBy(q => Vector3.Dot(way[p], way[q])));
                break;
            }
            if (scrap < 0) return;
            for (var i = 0; i < plane.Length; i++)
                if (plane[i] == scrap) plane[i] = to2;
        }
    }
}
