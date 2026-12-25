//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Rows taken out of one island, or of the faces chosen: only ever where a person asks for it, for rows are
//  what a joint stretches. What is taken out is a line of edges between two rows of quads, whole, so that
//  quads stay quads:
//
//    two together         lines side by side, as far as both run over quads: to the island's border, or to where a
//                         triangle, a mark or a point with other than four edges stops them. At each end the
//                         three cells become one over four quads (Pair), so what lies there keeps its points.
//    the border too       (`Border`) one line at a time, from open edge to open edge or all the way round, over the borders
//                         between the chosen islands. It never leaves the chosen faces: a line that would go on into others
//                         keeps its points there. An open edge that another one lies on (a lining) keeps its own.
//
//  A line may go when nothing moves by more than `Within` without it: every point taken out so far, this line's and those before
//  it, is held against the surface there is left, at rest and in each frame of each clip (MeshMotion); one of an outline or of a
//  border between two looks against its new edge, for there a slide shows too. So rows are judged together and against the
//  surface as it was, never each against what the last one left. Else it stays, and the result says how many for which reason:
//
//    it is the shape      it would be further off than that at rest, or a face turned further than `Turned` (`TurnedAsOne` where
//                         an island is lit as one), or the light would part where faces are smooth now
//    it shows in motion   in a clip, and over which bones
//    paint differs        over it
//    a corner of it       has a name (MeshCorners)
//    it ends              and has none beside it to go with, or the rows there are too wide for the cells they end in
//
//    whoever asked keeps it   (`Kept`), as those of a joint's fade
//
//  A mesh with bones and no clip to be seen in has nothing that tells what they need: there a row stays over which the weights
//  change by more than `Shift` of a bone.
//
//  What costs least goes first, a line and its twin on the other side of the middle together or neither.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshThinOptions
{
    public float Within = 0.002f;           // m
    public int To;                          // so many of the chosen faces are to be left, 0: as many as go. `Within` is then the most, too
    public bool Border;                     // points of open edges go as well
    public IReadOnlyList<MeshMotionClip>? Clips;    // what it is seen in, null: every frame of the mesh's own
    public bool[]? Kept;                    // vertices whose rows stay whatever they do
    public MeshThinRows Rows;               // only those that run along the longer side of their island, or across it

    public const float Shift = 0.1f;        // of a vertex's weight
    public const float Turned = 30f;        // degrees
    public const float TurnedAsOne = 60f;
}

public enum MeshThinRows { All, Along, Across }

public enum MeshThinLeft { Joint, Shape, Motion, Paint, Named, Ends }

public sealed class MeshThinResult
{
    public required MeshFile Mesh;
    public required MeshTopology Topology;
    public required MeshSelection Selection;
    public int Faces, FacesAfter;           // of the chosen ones
    public int Lines, Gone;                 // that ran through them, and how many went
    public float Furthest, Posed;           // m, at rest and in the clip where it is most ...
    public string Clip = "";                // ... which is this one,
    public float Frame;                     // ... at this frame
    public int Clips, Frames;               // looked at ...
    public string Unposed = "";             // ... or why they could not be: only the weights told then what a joint needs
    public int[] Standing = [];             // of the chosen faces that are left: which of the faces before each has its look from
    public int Uncut;                       // of the chosen faces that are no quads: those have no rows (MeshQuads first)
    public Dictionary<MeshThinLeft, int> Left = [];     // lines
    public Dictionary<string, int> Joints = [], Bends = [];     // over which bones those lie that a joint keeps, and those that motion does
    public (float Off, string Clip, float Frame) Worst; // what the first of those would have moved, and when
    public bool Changed => Gone > 0;

    // In words, for a person.
    public string Say()
    {
        if (Uncut > 0 && Lines == 0) return $"no rows there, {Uncut} of {Faces} faces are no quads: make quads of them first";
        var seen = Frames > 0 ? $"{Clips} clips, {Frames} frames looked at" : "no clip to look at";
        var said = Gone == 0 ? $"none of {Lines} rows can go ({seen})" : $"{Gone} rows of {Lines} out, {Faces} faces are {FacesAfter}, {Most()} ({seen})";
        if (Left.Count > 0) said += $"; what stays: {Why()}";
        return Unposed.Length > 0 ? $"{said}; NOT LOOKED AT in its clips, only the weights told what a joint needs: {Unposed}" : said;
    }

    // "most 1.7 mm in dive:40".
    public string Most() => Posed > Furthest ? FormattableString.Invariant($"most {Posed * 1000f:0.0} mm in {Clip}:{Frame:0.#}") : FormattableString.Invariant($"most {Furthest * 1000f:0.0} mm at rest");

    public string Why() => string.Join(", ", Left.OrderByDescending(l => l.Value).Select(l => $"{l.Value} {l.Key switch
    {
        MeshThinLeft.Joint => $"held by a joint: {Over(Joints)}",
        MeshThinLeft.Shape => "make its shape",
        MeshThinLeft.Motion => FormattableString.Invariant($"would show in motion, as by {Worst.Off * 1000f:0.0} mm in {Worst.Clip}:{Worst.Frame:0.#} (over {Over(Bends)})"),
        MeshThinLeft.Paint => "have uneven paint across",
        MeshThinLeft.Named => "go through a named corner",
        _ => "end at a border, a triangle or a corner of the grid, where no two can be gathered",
    }}"));

    private static string Over(Dictionary<string, int> bones) => string.Join(", ", bones.OrderByDescending(j => j.Value).Take(4).Select(j => $"{j.Key} {j.Value}"));
}

public static class MeshThin
{
    public static MeshThinResult Make(MeshFile mesh, MeshSelection selection, bool[] faces, MeshThinOptions? options = null)
    {
        options ??= new MeshThinOptions();
        var whole = MeshQuads.Whole(mesh);
        var work = new Work(mesh, whole, faces, options);
        var result = new MeshThinResult { Mesh = mesh, Topology = selection.Topology, Selection = selection, Faces = work.Chosen, Uncut = work.Uncut, Clips = work.Motion.Clips, Frames = work.Motion.Count - 1, Unposed = work.Unposed };
        var lines = work.Lines();
        result.Lines = lines.Count;
        work.Run(result);
        work.Tell(result, lines);
        result.FacesAfter = work.Chosen;
        result.Standing = work.Standing;
        if (result.Gone == 0) return result;
        var edit = new MeshEdit(mesh, selection);
        work.Write(edit);
        MeshQuads.Keep(edit, selection);
        var made = edit.Commit();
        (result.Mesh, result.Topology, result.Selection) = (made.Mesh, made.Topology, made.Selection);
        return result;
    }

    private sealed class Cell
    {
        public required int[] V;
        public required int From;                       // the file's face it is, or whose look it has
        public required float[] Tones;
        public required bool Chosen;
        public List<int> Under = [];                    // the vertices that were here, for the measuring
        public Vector3 Normal;                          // of the surface as it was
        public float Turn;                              // degrees that surface turns within it already
        public Vector3 Now;                             // of itself
        public readonly int Id = Interlocked.Increment(ref _cells);
        public Vector3 Along;                           // the way its island is longest
        public bool New, Uneven;                        // the second: it had tones that its corners don't give
    }

    private static int _cells;

    private enum End { Round, Border, Open }

    // From corner to corner; round: the last is before the first again. Left and right of each edge its cells.
    private sealed record Line(int[] V, Cell[] L, Cell[] R, End A, End B);

    private sealed record Cost(MeshMotion.Off Off, string Joint, MeshThinLeft? Stays)
    {
        public float Worst => MathF.Max(Off.Rest, Off.Posed);
    }

    private sealed class Work
    {
        private readonly MeshFile _mesh;
        private readonly MeshThinOptions _options;
        private readonly List<Vector3> _at;
        private readonly List<(int Joint, float Weight)[]> _weights = [];
        private readonly Dictionary<(int, int), List<Cell>> _edges = [];
        private readonly Dictionary<int, HashSet<Cell>> _around = [];
        private readonly HashSet<Cell> _cells = [];
        private readonly HashSet<(int, int)> _sharp;
        private readonly HashSet<int> _doubled = [];                    // on an open edge, and another lies there too
        private readonly Dictionary<(int, int), int[]> _went = [];      // points gone from an outline or a border, by the edge that is there now
        private readonly List<(int A, int B, float T)> _added = [];     // vertices behind the mesh's own
        private readonly string[] _joints = [];
        private readonly float[] _limit;                                // of each file's face: the least dot of two normals it is still smooth over
        private readonly bool[] _asOne;                                 // ... and whether its island is lit as one
        private readonly float _middle;
        private readonly int _own;

        public MeshMotion Motion { get; }
        public string Unposed { get; } = "";
        public int Chosen => _cells.Count(c => c.Chosen);
        public int[] Standing => [.. _cells.Where(c => c.Chosen).Select(c => c.From)];
        public int Uncut => _cells.Count(c => c.Chosen && c.V.Length != 4);

        public Work(MeshFile mesh, MeshFile whole, bool[] chosen, MeshThinOptions options)
        {
            (_mesh, _options, _at, _own) = (mesh, options, [.. mesh.Vertices], mesh.Vertices.Count);
            _sharp = MeshNormals.SharpSet(mesh.SharpEdges);
            _middle = MeshMiddle.Of(mesh.Vertices);
            // Of the whole: a variant has its shading from its parent.
            _limit = [.. mesh.Groups.SelectMany(g => g.Faces.Select(f => MeshNormals.MinDot(!whole.DrawnSmooth(g, f) ? 180f : (f.Smooth ?? g.Smooth) == true ? whole.GroupMarkedSmoothAngle(g) : whole.GroupSmoothAngle(g))))];
            _asOne = [.. mesh.Groups.SelectMany(g => g.Faces.Select(f => whole.DrawnSmooth(g, f) && (whole.IslandNormals ?? g.IslandNormals ?? 0f) > 0.5f))];
            var index = 0;
            foreach (var face in mesh.Faces)
            {
                var f = index++;
                if (!MeshFile.IsFaceUsable(face, _own)) continue;
                Add(new Cell { V = face.Vertices, From = f, Chosen = chosen[f], Tones = [.. face.Vertices.Select((_, k) => face.CornerTone(k))], Normal = Way(face.Vertices), Now = Way(face.Vertices) });
            }
            if (options.Rows != MeshThinRows.All) Lengths();
            var spots = new Dictionary<Vector3, int>();
            foreach (var v in _edges.Where(e => e.Value.Count == 1).SelectMany(e => (int[])[e.Key.Item1, e.Key.Item2]).Distinct())
                if (!spots.TryAdd(_at[v], v)) { _doubled.Add(v); _doubled.Add(spots[_at[v]]); }

            var number = new Dictionary<string, int>();
            for (var v = 0; v < _own; v++)
                _weights.Add([.. (mesh.WeightsOf(v) ?? []).Select(w => (number.TryGetValue(w.Bone, out var n) ? n : number[w.Bone] = number.Count, w.Weight))]);
            _joints = [.. number.Keys];
            Motion = new MeshMotion([], []);
            if (_joints.Length == 0) return;
            try { Motion = new MeshMotion(_joints, options.Clips ?? MeshMotion.Of(whole.Bones.Count > 0 || mesh.Parent == null ? whole : MeshFile.Resolve(mesh.Copy()))); }
            catch (Exception e) when (e is KdlException or InvalidDataException or IOException or UnauthorizedAccessException) { Motion = new MeshMotion(_joints, []); Unposed = e.Message; }
        }

        private bool Moves => Motion.Count > 1;

        private (Vector3, (int, float)[]) Vertex(int v) => (_at[v], _weights[v]);

        // ---- the cells ----

        private void Add(Cell cell)
        {
            _cells.Add(cell);
            for (var k = 0; k < cell.V.Length; k++)
            {
                var key = MeshTopology.Key(cell.V[k], cell.V[(k + 1) % cell.V.Length]);
                if (!_edges.TryGetValue(key, out var its)) _edges[key] = its = [];
                its.Add(cell);
                if (!_around.TryGetValue(cell.V[k], out var round)) _around[cell.V[k]] = round = [];
                round.Add(cell);
            }
        }

        private void Remove(Cell cell)
        {
            _cells.Remove(cell);
            for (var k = 0; k < cell.V.Length; k++)
            {
                var key = MeshTopology.Key(cell.V[k], cell.V[(k + 1) % cell.V.Length]);
                _edges[key].Remove(cell);
                if (_edges[key].Count == 0) _edges.Remove(key);
                _around[cell.V[k]].Remove(cell);
            }
        }

        private Vector3 Way(int[] v) => MeshNormals.Newell(_at, v) is var n && n.LengthSquared() > 1e-20f ? Vector3.Normalize(n) : Vector3.Zero;

        private bool Alike(Cell a, Cell b)
        {
            var (f, g) = (Face(a.From), Face(b.From));
            return _group[a.From] == _group[b.From] && f.Gradient == g.Gradient && f.Smooth == g.Smooth && f.Plane == g.Plane && (HasTones(f) || HasTones(g) || f.Tone == g.Tone);

            static bool HasTones(MeshFace face) => face.CornerTones != null;
        }

        private MeshFace[]? _faces;
        private int[] _groupOf = [];
        private MeshFace Face(int f) => (_faces ??= [.. _mesh.Faces])[f];
        private int[] _group => _groupOf.Length > 0 ? _groupOf : _groupOf = [.. _mesh.Groups.SelectMany((g, i) => g.Faces.Select(_ => i))];

        // ---- lines ----

        public List<Line> Lines()
        {
            var lines = new List<Line>();
            var done = new HashSet<(int, int)>();
            foreach (var cell in _cells.Where(c => c.Chosen).OrderBy(c => c.From).ThenBy(c => c.V[0]).ToArray())
                for (var k = 0; k < cell.V.Length; k++)
                {
                    var key = MeshTopology.Key(cell.V[k], cell.V[(k + 1) % cell.V.Length]);
                    if (done.Contains(key) || !Free(key) || !_edges[key].TrueForAll(c => c.Chosen)) continue;
                    if (Follow(cell.V[k], cell.V[(k + 1) % cell.V.Length], done) is { } line && Wanted(line)) lines.Add(line);
                }
            return lines;
        }

        // An edge between two quads that differ in nothing.
        private bool Free((int, int) key) =>
            _edges.TryGetValue(key, out var its) && its.Count == 2 && !its.Exists(c => c.V.Length != 4) && !_sharp.Contains(key) && Alike(its[0], its[1]);

        private Line? Follow(int a, int b, HashSet<(int, int)> done)
        {
            var v = new List<int> { a, b };
            done.Add(MeshTopology.Key(a, b));
            var end = On(v, done);
            var start = end;
            if (end != End.Round)
            {
                v.Reverse();
                end = On(v, done);
                if (end == End.Round) return null;
            }
            else v.RemoveAt(v.Count - 1);
            var n = end == End.Round ? v.Count : v.Count - 1;
            var (l, r) = (new Cell[n], new Cell[n]);
            for (var i = 0; i < n; i++)
            {
                var (p, q) = (v[i], v[(i + 1) % v.Count]);
                var its = _edges[MeshTopology.Key(p, q)];
                var left = Directed(its[0], p, q) ? 0 : 1;
                (l[i], r[i]) = (its[left], its[1 - left]);
                if (Directed(r[i], p, q)) return null;          // wound both ways
            }
            // Over itself, or two of its own rows side by side. Both ends may be one point: round, but for that point, which stays.
            var own = start == End.Border && end == End.Border && v[0] == v[^1] ? v.Count - 1 : v.Count;
            return v.Distinct().Count() != own || l.Concat(r).Distinct().Count() != 2 * n ? null : new Line([.. v], l, r, start, end);
        }

        private static bool Directed(Cell c, int a, int b) => Array.IndexOf(c.V, a) is >= 0 and var i && c.V[(i + 1) % c.V.Length] == b;

        // On from the last two, as far as it goes.
        private End On(List<int> v, HashSet<(int, int)> done)
        {
            var first = v[0];
            while (true)
            {
                var (from, at) = (v[^2], v[^1]);
                var beside = _edges[MeshTopology.Key(from, at)];
                var others = _around[at].Where(c => !beside.Contains(c)).ToArray();
                if (others.Length == 0) return _options.Border && !_doubled.Contains(at) ? End.Open : End.Border;
                if (others.Length != 2 || !Array.TrueForAll(others, c => c.Chosen)) return End.Border;
                // The edge that the two others share, and each of them one with those beside the line.
                var next = -1;
                foreach (var c in others[0].V) if (c != at && _edges.TryGetValue(MeshTopology.Key(at, c), out var its) && its.Count == 2 && its.Contains(others[0]) && its.Contains(others[1])) next = c;
                if (next < 0 || !Free(MeshTopology.Key(at, next))) return End.Border;
                // Sharp on one side of it alone: a mark that ends here needs its point.
                var across = _around[at].SelectMany(c => c.V).Distinct().Where(o => o != at && o != from && o != next && _edges.ContainsKey(MeshTopology.Key(at, o))).ToArray();
                if (across.Length != 2 || _sharp.Contains(MeshTopology.Key(at, across[0])) != _sharp.Contains(MeshTopology.Key(at, across[1]))) return End.Border;
                // Round only where it goes on over its first point as over any other: one that stops it stops it here too.
                if (at == first && next == v[1]) return End.Round;
                if (!done.Add(MeshTopology.Key(at, next))) return End.Border;
                v.Add(next);
            }
        }

        private bool Wanted(Line line)
        {
            if (_options.Rows == MeshThinRows.All) return true;
            var (along, total) = (0f, 0f);
            for (var i = 0; i < line.L.Length; i++)
            {
                var way = _at[line.V[(i + 1) % line.V.Length]] - _at[line.V[i]];
                along += MathF.Abs(Vector3.Dot(way, line.L[i].Along));
                total += way.Length();
            }
            return along > total * 0.7f == (_options.Rows == MeshThinRows.Along);
        }

        // Of each island of the chosen cells the way it is longest.
        private void Lengths()
        {
            var seen = new HashSet<Cell>();
            foreach (var first in _cells.Where(c => c.Chosen))
            {
                if (!seen.Add(first)) continue;
                var island = new List<Cell> { first };
                for (var i = 0; i < island.Count; i++)
                    for (var k = 0; k < island[i].V.Length; k++)
                        foreach (var next in _edges[MeshTopology.Key(island[i].V[k], island[i].V[(k + 1) % island[i].V.Length])])
                            if (next.Chosen && seen.Add(next)) island.Add(next);
                Vector3[] places = [.. island.SelectMany(c => c.V).Distinct().Select(v => _at[v])];
                var middle = places.Aggregate(Vector3.Zero, (sum, p) => sum + p) / places.Length;
                var along = places.MaxBy(p => Vector3.DistanceSquared(p, middle)) - middle;
                for (var pass = 0; pass < 32 && along.LengthSquared() > 1e-20f; pass++)
                    along = places.Aggregate(Vector3.Zero, (sum, p) => sum + (p - middle) * Vector3.Dot(p - middle, Vector3.Normalize(along)));
                if (along.LengthSquared() > 1e-20f) along = Vector3.Normalize(along);
                foreach (var cell in island) cell.Along = along;
            }
        }

        // The corner of a cell beside the line's one: over the edge that crosses it.
        private static int Over(Cell cell, int at, int along) => cell.V[(Array.IndexOf(cell.V, at) + 1) % 4] is var next && next != along ? next : cell.V[(Array.IndexOf(cell.V, at) + 3) % 4];

        // ---- which go ----

        // Quads in place of those beside a line, or beside two. Rims: what went from an outline or a border, by its new edge.
        private sealed record Change(Line Of, Line? With, List<Cell> Old, List<Cell> New, List<(int, int)> Sharp, List<int> Lost, List<((int, int) Edge, int[] Went)> Rims, ulong Key);

        private readonly Dictionary<ulong, Change?> _made = [];
        private readonly Dictionary<ulong, Cost> _costs = [];
        private static readonly ParallelOptions Half = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };

        private static ulong Mix(ulong hash, int with) => (hash ^ (uint)with) * 1099511628211ul ^ (hash >> 29);

        private static ulong KeyOf(Line of, Line? with)
        {
            var hash = 14695981039346656037ul;
            foreach (var line in with != null ? (Line[])[of, with] : [of])
            {
                foreach (var v in line.V) hash = Mix(hash, v);
                foreach (var cell in line.L) hash = Mix(hash, cell.Id);
                foreach (var cell in line.R) hash = Mix(hash, cell.Id);
                hash = Mix(hash, -1);
            }
            return hash;
        }

        private void Price(List<Change> changes)
        {
            Change[] open = [.. changes.Where(c => !_costs.ContainsKey(c.Key)).DistinctBy(c => c.Key)];
            var costs = new Cost[open.Length];
            Parallel.For(0, open.Length, Half, i => costs[i] = CostOf(open[i]));
            for (var i = 0; i < open.Length; i++) _costs[open[i].Key] = costs[i];
        }

        private const float Near = 0.25f;               // of `Within`: what costs less goes as if it cost nothing, many at a time

        public void Run(MeshThinResult result)
        {
            var refused = new HashSet<ulong>();
            while (_options.To == 0 || Chosen > _options.To)
            {
                var changes = Changes();
                Price(changes);
                var twins = new Dictionary<ulong, Change>();
                foreach (var change in changes) twins.TryAdd(Lost(change, v => v)!.Value, change);
                Change? TwinOf(Change change) => Lost(change, Twin) is { } its && twins.TryGetValue(its, out var twin) && twin.Of != change.Of ? twin : null;
                var good = new List<(Change Change, Change? Twin, float Worst)>();
                foreach (var change in changes)
                {
                    var (cost, twin) = (_costs[change.Key], TwinOf(change));
                    if (cost.Stays != null || refused.Contains(change.Key) || twin != null && (_costs[twin.Key].Stays != null || refused.Contains(twin.Key))) continue;
                    good.Add((change, twin, MathF.Max(cost.Worst, twin != null ? _costs[twin.Key].Worst : 0f)));
                }
                // Whole lines before two together, which leave corners in the grid.
                if (good.Exists(g => g.Change.With == null)) good.RemoveAll(g => g.Change.With != null);
                if (good.Count == 0) break;
                good.Sort((a, b) => a.Worst != b.Worst ? a.Worst.CompareTo(b.Worst) : a.Change.Of.V[0].CompareTo(b.Change.Of.V[0]));
                var most = MathF.Max(good[0].Worst * 1.5f, _options.Within * Near);
                foreach (var (change, twin, worst) in good)
                {
                    if (worst > most || _options.To > 0 && Chosen <= _options.To) break;
                    if (refused.Contains(change.Key) || !change.Old.TrueForAll(_cells.Contains)) continue;
                    if (twin == null) { Take(change); continue; }
                    if (!twin.Old.TrueForAll(_cells.Contains)) continue;
                    if (!twin.Old.Exists(change.Old.Contains)) { Take(change); Take(twin); continue; }
                    // Side by side over the middle: the second is another one once the first is gone.
                    var marks = Do(change);
                    if (Again(twin) is { } again && (_costs[again.Key] = CostOf(again)) is { Stays: null }) { Take(change, done: true); Take(again); continue; }
                    Undo(change, marks);
                    refused.Add(change.Key);
                    refused.Add(twin.Key);
                }
            }
            if (result.Gone > 0) (result.Furthest, result.Posed, result.Clip, result.Frame) = All() is var off && Motion.At(off.Pose) is var at ? (off.Rest, off.Posed, at.Clip, at.Frame) : default;

            void Take(Change change, bool done = false)
            {
                if (!done) Do(change);
                result.Gone += change.With != null ? 2 : 1;
            }
        }

        // What stays, and why: each of the lines there were once, by the first of its pieces' reasons in this order.
        private static readonly MeshThinLeft[] First = [MeshThinLeft.Motion, MeshThinLeft.Joint, MeshThinLeft.Named, MeshThinLeft.Shape, MeshThinLeft.Paint, MeshThinLeft.Ends];

        public void Tell(MeshThinResult result, List<Line> were)
        {
            // By two points that are on both: the edges between are others where rows across it went.
            var first = new Dictionary<int, List<int>>();
            for (var i = 0; i < were.Count; i++)
                foreach (var v in were[i].V) if (first.TryGetValue(v, out var its)) its.Add(i); else first[v] = [i];
            var told = new (MeshThinLeft Why, Cost? Cost)?[were.Count];
            var (lines, changes) = (Lines(), Changes());
            Price(changes);
            var of = new Dictionary<(int, int), int>();
            for (var i = 0; i < lines.Count; i++)
                for (var k = 0; k < lines[i].L.Length; k++) of[MeshTopology.Key(lines[i].V[k], lines[i].V[(k + 1) % lines[i].V.Length])] = i;
            var reasons = new Cost?[lines.Count];
            foreach (var change in changes)
                foreach (var line in change.With != null ? (Line[])[change.Of, change.With] : [change.Of])
                    if (of.TryGetValue(MeshTopology.Key(line.V[0], line.V[1]), out var its) && (reasons[its] == null || reasons[its]!.Stays != MeshThinLeft.Motion && _costs[change.Key].Stays == MeshThinLeft.Motion)) reasons[its] = _costs[change.Key];
            for (var i = 0; i < lines.Count; i++)
            {
                var cost = reasons[i] ?? lines[i].V.Where(_held.ContainsKey).Select(v => _held[v]).OrderBy(c => Array.IndexOf(First, c.Stays!.Value)).ThenByDescending(c => c.Worst).FirstOrDefault();
                if (reasons[i] is { Stays: null }) continue;                                    // enough were gone, or its twin stays
                var why = cost?.Stays ?? MeshThinLeft.Ends;
                if (why is not (MeshThinLeft.Joint or MeshThinLeft.Motion) && Array.Exists(lines[i].V, Named)) why = MeshThinLeft.Named;
                for (var k = 0; k < lines[i].L.Length; k++)
                    if (first.TryGetValue(lines[i].V[k], out var one) && first.TryGetValue(lines[i].V[(k + 1) % lines[i].V.Length], out var other))
                        foreach (var its in one.Intersect(other))
                            if (told[its] is not { } had || Array.IndexOf(First, why) < Array.IndexOf(First, had.Why)) told[its] = (why, cost);
            }
            foreach (var one in told)
            {
                if (one == null) continue;
                var (why, cost) = one.Value;
                result.Left[why] = result.Left.GetValueOrDefault(why) + 1;
                if (why is not (MeshThinLeft.Joint or MeshThinLeft.Motion)) continue;
                var bones = why == MeshThinLeft.Joint ? result.Joints : result.Bends;
                bones[cost!.Joint] = bones.GetValueOrDefault(cost.Joint) + 1;
                if (why == MeshThinLeft.Motion && cost.Off.Posed > result.Worst.Off) result.Worst = (cost.Off.Posed, Motion.At(cost.Off.Pose).Clip, Motion.At(cost.Off.Pose).Frame);
            }
        }

        // All that is gone against all that is there.
        private MeshMotion.Off All()
        {
            var points = Points(_cells.Where(c => c.New), _went.Where(w => _edges.ContainsKey(w.Key)).Select(w => (w.Key, w.Value)));
            const int Some = 32;
            var each = new MeshMotion.Off[(points.Count + Some - 1) / Some];
            Parallel.For(0, each.Length, Half, i => each[i] = Motion.Furthest(points.GetRange(i * Some, Math.Min(Some, points.Count - i * Some)), Vertex));
            var worst = each.Length > 0 ? each.MaxBy(o => o.Posed) : default;
            return worst with { Rest = each.Length > 0 ? each.Max(o => o.Rest) : 0f };
        }

        // Where to look for what went: on the cells that took its place, on the new edge of its outline or border; and a point
        // made between two on the edge it lies on, which weights bend.
        private List<MeshMotion.Point> Points(IEnumerable<Cell> cells, IEnumerable<((int A, int B) Edge, int[] Went)> rims)
        {
            var (on, points, made) = (new Dictionary<int, List<int>>(), new List<MeshMotion.Point>(), new HashSet<int>());
            foreach (var cell in cells)
            {
                foreach (var u in cell.Under)
                {
                    if (!on.TryGetValue(u, out var its)) on[u] = its = [];
                    its.AddRange([cell.V[0], cell.V[1], cell.V[2], cell.V[0], cell.V[2], cell.V[3]]);
                }
                foreach (var v in cell.V) if (v >= _own && made.Add(v)) points.Add(new(v, [_added[v - _own].A, _added[v - _own].B, _added[v - _own].B]));
            }
            foreach (var (u, its) in on) points.Add(new(u, [.. its]));
            foreach (var (edge, went) in rims) foreach (var u in went) points.Add(new(u, [edge.A, edge.B, edge.B]));
            return points;
        }

        // ---- both sides ----

        private readonly Dictionary<int, int> _twin = [];
        private Dictionary<(int, int, int), List<int>>? _places;
        private int _placed;

        // The vertex at the other side of the middle, -1: none.
        private int Twin(int v)
        {
            const float Size = 0.002f, Reach = 0.0006f;
            if (_twin.TryGetValue(v, out var known) && known >= 0) return known;
            static int Cell(float x) => (int)MathF.Floor(x / Size);
            _places ??= [];
            for (; _placed < _at.Count; _placed++) (_places.TryGetValue((Cell(_at[_placed].X), Cell(_at[_placed].Y), Cell(_at[_placed].Z)), out var list) ? list : _places[(Cell(_at[_placed].X), Cell(_at[_placed].Y), Cell(_at[_placed].Z))] = []).Add(_placed);
            var p = _at[v] with { X = 2f * _middle - _at[v].X };
            var (best, near) = (-1, Reach);
            for (var i = 0; i < 27; i++)
                if (_places.TryGetValue((Cell(p.X) + i % 3 - 1, Cell(p.Y) + i / 3 % 3 - 1, Cell(p.Z) + i / 9 - 1), out var there))
                    foreach (var o in there)
                        if (_around.TryGetValue(o, out var its) && its.Count > 0 && Vector3.Distance(_at[o], p) is var off && off < near) (best, near) = (o, off);
            return _twin[v] = best;
        }

        // What a change takes out, as one number whatever its order; null: a vertex has none there.
        private static ulong? Lost(Change change, Func<int, int> of)
        {
            var sum = 0ul;
            foreach (var v in change.Lost)
            {
                if (of(v) is not (>= 0 and var its)) return null;
                sum += Mix(Mix(14695981039346656037ul, its), its ^ 0x5bd1e995);
            }
            return sum;
        }

        // The same line where the cells beside it are others now.
        private Change? Again(Change change)
        {
            if (change.With != null) return null;
            var line = change.Of;
            var (l, r) = (new Cell[line.L.Length], new Cell[line.L.Length]);
            for (var i = 0; i < l.Length; i++)
            {
                var (p, q) = (line.V[i], line.V[(i + 1) % line.V.Length]);
                if (!Free(MeshTopology.Key(p, q))) return null;
                var its = _edges[MeshTopology.Key(p, q)];
                var left = Directed(its[0], p, q) ? 0 : 1;
                (l[i], r[i]) = (its[left], its[1 - left]);
                if (Directed(r[i], p, q)) return null;
            }
            return Merged(line with { L = l, R = r });
        }

        private List<Change> Changes()
        {
            var changes = new List<Change>();
            var lines = Lines();
            _held.Clear();
            // Each way along, by its edges.
            var ways = new List<Line>();
            var edges = new Dictionary<(int, int), (Line Way, int At)>();
            foreach (var line in lines)
            {
                if (line.A != End.Border && line.B != End.Border)
                {
                    var key = KeyOf(line, null);
                    if (!_made.TryGetValue(key, out var one)) _made[key] = one = Merged(line);
                    if (one != null) changes.Add(one);
                }
                if (line.A == End.Round) continue;
                foreach (var way in (Line[])[line, new([.. line.V.Reverse()], [.. line.R.Reverse()], [.. line.L.Reverse()], line.B, line.A)])
                {
                    ways.Add(way);
                    for (var i = 0; i < way.L.Length; i++) edges[(way.V[i], way.V[i + 1])] = (way, i);
                }
            }
            Columns();
            foreach (var way in ways)
                for (var i = 0; i < way.L.Length; i++)
                {
                    if (Beside(way, i) is not { } beside) continue;
                    var n = 1;
                    while (i + n < way.L.Length && Beside(way, i + n) is { } next && next.Way == beside.Way && next.At == beside.At + n) n++;
                    // The same two from the other side.
                    if (n >= (AtBorder(way.V[i]) && AtBorder(way.V[i + n]) ? Least : Inside) && Math.Min(way.V[i], way.V[i + n]) < Math.Min(beside.Way.V[beside.At], beside.Way.V[beside.At + n]) && Paired(Part(way, i, n), Part(beside.Way, beside.At, n)) is { } two) changes.Add(two);
                    i += n - 1;
                }
            return changes;

            // The line over the next edge of the row on its right, where both can go.
            (Line Way, int At)? Beside(Line way, int i)
            {
                if (Next(way, i) is not { } its) return null;
                var goes = true;
                foreach (var at in (int[])[i, i + 1])
                {
                    var column = Column(way, its.Way, i, its.At, at);
                    if (_columns[column] is not { Stays: not null } cost) continue;
                    goes = false;
                    foreach (var v in (int[])[column.B, column.C]) if (!_held.TryGetValue(v, out var had) || cost.Worst > had.Worst) _held[v] = cost;
                }
                return goes ? its : null;
            }

            (Line Way, int At)? Next(Line way, int i) =>
                way.L[i].Chosen && way.R[i].Chosen && edges.TryGetValue((Over(way.R[i], way.V[i], way.V[i + 1]), Over(way.R[i], way.V[i + 1], way.V[i])), out var its) && its.Way.R[its.At].Chosen ? its : null;

            // From row to row over two lines: a | b | c | d.
            static (int A, int B, int C, int D) Column(Line one, Line two, int i, int j, int at)
            {
                var (b, c) = (one.V[at], two.V[j + at - i]);
                return (Over(one.L[i], b, one.V[2 * i + 1 - at]), b, c, Over(two.R[j], c, two.V[2 * j + 1 - (j + at - i)]));
            }

            // Whether b and c lie near enough to the line from a to d, of all at once.
            void Columns()
            {
                var open = new HashSet<(int A, int B, int C, int D)>();
                foreach (var way in ways)
                    for (var i = 0; i < way.L.Length; i++)
                        if (Next(way, i) is { } its)
                            foreach (var at in (int[])[i, i + 1])
                                if (Column(way, its.Way, i, its.At, at) is var column && !_columns.ContainsKey(column)) open.Add(column);
                var (all, costs) = (open.ToArray(), new Cost[open.Count]);
                Parallel.For(0, all.Length, Half, n =>
                {
                    var (a, b, c, d) = all[n];
                    var (shift, joint) = (0f, "");
                    Differ(_weights[a], _weights[d], ref shift, ref joint);
                    var off = Motion.Furthest([new(b, [a, d, d]), new(c, [a, d, d])], Vertex, _options.Within);
                    if (joint.Length == 0) joint = Heaviest(b);
                    costs[n] = new Cost(off, joint, Kept(b) || Kept(c) || !Moves && shift > MeshThinOptions.Shift ? MeshThinLeft.Joint : off.Rest > _options.Within ? Flat(a, b, c, d) ? MeshThinLeft.Ends : MeshThinLeft.Shape : off.Posed > _options.Within ? MeshThinLeft.Motion : null);
                });
                for (var n = 0; n < all.Length; n++) _columns[all[n]] = costs[n];
            }

            // Off the line, but aside: a corner in the grid, no shape.
            bool Flat(int a, int b, int c, int d) => _around[b].First().Normal is var way && Array.TrueForAll((int[])[b, c, d], v => MathF.Abs(Vector3.Dot(_at[v] - _at[a], way)) <= _options.Within);

            Change? Paired(Line first, Line second)
            {
                var key = KeyOf(first, second);
                return _made.TryGetValue(key, out var known) ? known : _made[key] = Pair(first, second);
            }

            static Line Part(Line of, int from, int n) => new(of.V[from..(from + n + 1)], of.L[from..(from + n)], of.R[from..(from + n)], End.Border, End.Border);
        }

        private readonly Dictionary<(int A, int B, int C, int D), Cost> _columns = [];
        private readonly Dictionary<int, Cost> _held = [];                  // points that a pair can't take, and why
        private const int Least = 5;                    // cells along: fewer, and the ends cost what the middle saves
        private const int Inside = 8;                   // where one ends within the island: there it is a knot between the rows that run on

        private bool AtBorder(int v) => _around[v].Any(c => !c.Chosen || Array.Exists(c.V, o => o != v && _edges.TryGetValue(MeshTopology.Key(v, o), out var its) && its.Count == 1));


        // The two rows beside a line as one.
        private Change? Merged(Line line)
        {
            var n = line.L.Length;
            var made = new List<Cell>();
            for (var i = 0; i < n; i++)
            {
                var (p, q) = (line.V[i], line.V[(i + 1) % line.V.Length]);
                if (Quad(line.V, [line.L[i], line.R[i]], Over(line.L[i], q, p), Over(line.L[i], p, q), Over(line.R[i], p, q), Over(line.R[i], q, p)) is not { } cell) return null;
                made.Add(cell);
            }
            var (sharp, rims) = (new List<(int, int)>(), new List<((int, int), int[])>());
            for (var i = 0; i < line.V.Length; i++)
            {
                var (cellL, cellR) = i < n ? (line.L[i], line.R[i]) : (line.L[^1], line.R[^1]);
                var along = i < n ? line.V[(i + 1) % line.V.Length] : line.V[i - 1];
                var (a, c) = (Over(cellL, line.V[i], along), Over(cellR, line.V[i], along));
                if (_sharp.Contains(MeshTopology.Key(a, line.V[i])) && _sharp.Contains(MeshTopology.Key(line.V[i], c))) sharp.Add(MeshTopology.Key(a, c));
                if (Rim(a, line.V[i], c) is { } rim) rims.Add(rim);
            }
            return new Change(line, null, [.. line.L, .. line.R], made, sharp, [.. line.V], rims, KeyOf(line, null));
        }

        // The points between the first and the last of these that an outline or a border loses, those it lost there before too.
        private ((int, int), int[])? Rim(params ReadOnlySpan<int> along)
        {
            var (edge, went) = (false, new List<int>());
            for (var i = 0; i + 1 < along.Length; i++)
            {
                var key = MeshTopology.Key(along[i], along[i + 1]);
                edge |= Parts(key);
                if (_went.TryGetValue(key, out var its)) went.AddRange(its);
                if (i > 0) went.Add(along[i]);
            }
            return edge ? (MeshTopology.Key(along[0], along[^1]), [.. went]) : null;
        }

        // An edge that is seen as one: open, marked, between two looks, or one the light does not go over.
        private bool Parts((int, int) key) => _edges[key] is var its && (its.Count != 2 || _sharp.Contains(key) || !Alike(its[0], its[1]) || !Smooth(its[0], its[1], its[0].Now, its[1].Now));
        private bool Smooth(Cell a, Cell b, Vector3 one, Vector3 other) => _limit[a.From] == _limit[b.From] && Vector3.Dot(one, other) >= _limit[a.From];

        // a | first | second | d: three rows as one, but for the cells at both ends, where the border keeps its points.
        private Change? Pair(Line first, Line second)
        {
            var n = first.L.Length;
            if (first.V.Intersect(second.V).Any()) return null;
            int A(int i) => i < n ? Over(first.L[i], first.V[i], first.V[i + 1]) : Over(first.L[n - 1], first.V[n], first.V[n - 1]);
            int D(int i) => i < n ? Over(second.R[i], second.V[i], second.V[i + 1]) : Over(second.R[n - 1], second.V[n], second.V[n - 1]);
            if (second.V.Select((v, i) => (v, i)).Any(p => _edges.GetValueOrDefault(MeshTopology.Key(p.v, first.V[p.i])) == null)) return null;
            // Marks across the rows beside the border would have no edge to go to.
            foreach (var i in (int[])[1, n - 1])
                if (_sharp.Contains(MeshTopology.Key(A(i), first.V[i])) || _sharp.Contains(MeshTopology.Key(first.V[i], second.V[i])) || _sharp.Contains(MeshTopology.Key(second.V[i], D(i)))) return null;
            int[] gone = [.. first.V[1..^1], .. second.V[1..^1]];
            var made = new List<Cell>();
            var (sharp, rims) = (new List<(int, int)>(), new List<((int, int), int[])>());
            for (var i = 1; i < n; i++) if (Rim(A(i), first.V[i], second.V[i], D(i)) is { } rim) rims.Add(rim);
            for (var i = 1; i < n - 1; i++)
            {
                if (Quad(gone, [first.L[i], first.R[i], second.R[i]], A(i + 1), A(i), D(i), D(i + 1)) is not { } cell) return null;
                made.Add(cell);
                if (i > 1 && _sharp.Contains(MeshTopology.Key(A(i), first.V[i])) && _sharp.Contains(MeshTopology.Key(first.V[i], second.V[i])) && _sharp.Contains(MeshTopology.Key(second.V[i], D(i)))) sharp.Add(MeshTopology.Key(A(i), D(i)));
            }
            foreach (var (outer, inner, flip) in (ReadOnlySpan<(int, int, bool)>)[(0, 1, false), (n, n - 1, true)])
            {
                var i = Math.Min(outer, inner);
                var (p, q) = (Between(first.V[outer], first.V[inner], A(inner)), Between(second.V[outer], second.V[inner], D(inner)));
                var (a0, b0, c0, d0, a1, d1) = (A(outer), first.V[outer], second.V[outer], D(outer), A(inner), D(inner));
                foreach (var (corners, over) in ((int[], Cell[])[])[([a1, a0, b0, p], [first.L[i]]), ([p, b0, c0, q], [first.R[i]]), ([q, c0, d0, d1], [second.R[i]]), ([a1, p, q, d1], [first.L[i], first.R[i], second.R[i]])])
                {
                    var c = flip ? (int[])[.. corners.Reverse()] : corners;
                    if (Quad(gone, over, c[0], c[1], c[2], c[3]) is not { } cell) return null;
                    made.Add(cell);
                }
            }
            return new Change(first, second, [.. first.L, .. first.R, .. second.R], made, sharp, [.. gone], rims, KeyOf(first, second));
        }

        // On the old edge from the border in, as far before its end as the row is wide: 45 degrees from there to `beside`.
        private int Between(int a, int b, int beside)
        {
            var t = MathF.Round(Math.Clamp(1f - Vector3.Distance(_at[b], _at[beside]) / MathF.Max(Vector3.Distance(_at[a], _at[b]), 1e-6f), 0.35f, 0.85f), 2);
            var has = _added.FindIndex(x => x.A == a && x.B == b && x.T == t);
            if (has >= 0) return _own + has;
            _added.Add((a, b, t));
            var p = Vector3.Lerp(_at[a], _at[b], t);
            _at.Add(new Vector3(MathF.Round(p.X, 4), MathF.Round(p.Y, 4), MathF.Round(p.Z, 4)));
            var mixed = new Dictionary<int, float>();
            foreach (var (joint, weight) in _weights[a]) mixed[joint] = weight * (1f - t);
            foreach (var (joint, weight) in _weights[b]) mixed[joint] = mixed.GetValueOrDefault(joint) + weight * t;
            _weights.Add([.. mixed.OrderByDescending(m => m.Value).Take(4).Select(m => (m.Key, m.Value))]);
            return _own + _added.Count - 1;
        }

        // Null where it is no quad to edit: a corner under 20 or over 165 degrees.
        private Cell? Quad(int[] gone, Cell[] over, params int[] v)
        {
            if (!Directed(over[0], v[0], v[1]) && over.Length == 2) Array.Reverse(v);
            if (v.Distinct().Count() != 4) return null;
            var normal = Way(v);
            if (normal == Vector3.Zero) return null;
            if (Vector3.Dot(normal, over[0].Normal) < 0f) { Array.Reverse(v); normal = -normal; }
            for (var k = 0; k < 4; k++)
            {
                var (a, b) = (_at[v[(k + 3) % 4]] - _at[v[k]], _at[v[(k + 1) % 4]] - _at[v[k]]);
                var angle = MathF.Atan2(Vector3.Dot(Vector3.Cross(b, a), normal), Vector3.Dot(a, b)) * (180f / MathF.PI);
                if (angle is < 20f or > 165f) return null;
            }
            float Tone(int at)
            {
                foreach (var cell in over) if (Array.IndexOf(cell.V, at) is >= 0 and var k) return cell.Tones[k];
                return over[0].Tones[0];
            }
            var under = over.SelectMany(c => c.Under.Concat(c.V.Where(gone.Contains))).Distinct().ToList();
            // Cut where the old surface is nearer.
            if (under.Sum(u => Off(_at[u], _at[v[0]], _at[v[1]], _at[v[2]], _at[v[3]])) > under.Sum(u => Off(_at[u], _at[v[1]], _at[v[2]], _at[v[3]], _at[v[0]])) + 1e-7f) v = [v[1], v[2], v[3], v[0]];
            var tones = Array.ConvertAll(v, Tone);
            var uneven = false;
            foreach (var cell in over)
                for (var k = 0; k < cell.V.Length; k++)
                    uneven |= gone.Contains(cell.V[k]) && MathF.Abs(cell.Tones[k] - Across(_at[cell.V[k]], v, tones)) > 0.03f;
            var mean = over.Aggregate(Vector3.Zero, (s, c) => s + c.Normal);
            return new Cell
            {
                V = v, From = over[0].From, Chosen = over[0].Chosen, Tones = tones, Under = under, New = true, Uneven = uneven, Along = over[0].Along, Normal = Vector3.Normalize(mean), Now = normal,
                Turn = over.Max(c => c.Turn + Degrees(c.Normal, normal)),
            };
        }

        // What a place has of the corners' tones: over the nearer of the two triangles.
        private float Across(Vector3 p, int[] v, float[] tones)
        {
            var second = MeshDistance.Squared(p, _at[v[0]], _at[v[2]], _at[v[3]]) < MeshDistance.Squared(p, _at[v[0]], _at[v[1]], _at[v[2]]);
            var (i, j) = second ? (2, 3) : (1, 2);
            var (a, b, c) = (_at[v[0]], _at[v[i]], _at[v[j]]);
            var n = Vector3.Cross(b - a, c - a);
            var area = n.LengthSquared();
            if (area < 1e-20f) return tones[0];
            var (one, two) = (Vector3.Dot(Vector3.Cross(p - a, c - a), n) / area, Vector3.Dot(Vector3.Cross(b - a, p - a), n) / area);
            return tones[0] + (tones[i] - tones[0]) * one + (tones[j] - tones[0]) * two;
        }

        private void Differ((int Joint, float Weight)[] a, (int Joint, float Weight)[] b, ref float most, ref string name)
        {
            foreach (var j in a.Concat(b).Select(w => w.Joint).Distinct())
            {
                var by = MathF.Abs(a.Where(w => w.Joint == j).Sum(w => w.Weight) - b.Where(w => w.Joint == j).Sum(w => w.Weight));
                if (by > most) (most, name) = (by, _joints[j]);
            }
        }

        private static float Degrees(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b)) * (180f / MathF.PI);

        private bool Kept(int v) => v < _own && _options.Kept is { } kept && kept[v];
        private string Heaviest(int v) => _weights[v].Length > 0 ? _joints[_weights[v].MaxBy(w => w.Weight).Joint] : "no bone";
        private bool Named(int v) => v < _own && _mesh.NameOf(v).Length > 0;

        private Cost CostOf(Change change)
        {
            // The bone that differs most over it, for who asks what bends there.
            var (shift, joint) = (0f, "");
            var lost = change.Lost.ToHashSet();
            foreach (var line in change.With != null ? (Line[])[change.Of, change.With] : [change.Of])
                for (var i = 0; i < line.V.Length; i++)
                {
                    if (!lost.Contains(line.V[i])) continue;
                    var (cellL, cellR, along) = i < line.L.Length ? (line.L[i], line.R[i], line.V[(i + 1) % line.V.Length]) : (line.L[^1], line.R[^1], line.V[i - 1]);
                    Differ(_weights[Over(cellL, line.V[i], along)], _weights[Over(cellR, line.V[i], along)], ref shift, ref joint);
                }
            if (joint.Length == 0) joint = Heaviest(change.Lost[0]);
            Cost Stays(MeshThinLeft why) => new(default, joint, why);
            if (change.Lost.Exists(Named)) return Stays(MeshThinLeft.Named);
            if (change.New.Exists(c => c.Uneven)) return Stays(MeshThinLeft.Paint);
            if (!Moves && shift > MeshThinOptions.Shift || change.Lost.Exists(Kept)) return Stays(MeshThinLeft.Joint);
            if (change.New.Exists(c => c.Turn > (_asOne[c.From] ? MeshThinOptions.TurnedAsOne : MeshThinOptions.Turned)) || Breaks(change)) return Stays(MeshThinLeft.Shape);
            var off = Motion.Furthest(Points(change.New, change.Rims), Vertex, _options.Within);
            return new Cost(off, joint, off.Rest > _options.Within ? MeshThinLeft.Shape : off.Posed > _options.Within ? MeshThinLeft.Motion : null);
        }

        // Whether two faces that the light goes over would be bent too far for that afterwards.
        private bool Breaks(Change change)
        {
            var (old, now) = (change.Old.ToHashSet(), new Dictionary<(int, int), List<Cell>>());
            foreach (var cell in change.New)
                for (var k = 0; k < cell.V.Length; k++)
                {
                    var key = MeshTopology.Key(cell.V[k], cell.V[(k + 1) % cell.V.Length]);
                    if (!now.TryGetValue(key, out var its)) now[key] = its = [.. _edges.GetValueOrDefault(key)?.Where(c => !old.Contains(c)) ?? []];
                    its.Add(cell);
                }
            foreach (var (key, its) in now)
            {
                if (its.Count != 2 || _sharp.Contains(key) || change.Sharp.Contains(key) || Smooth(its[0], its[1], its[0].Now, its[1].Now)) continue;
                if (_edges.TryGetValue(key, out var were) ? !Parts(key) : Smooth(its[0], its[1], its[0].Normal, its[1].Normal)) return true;
            }
            return false;
        }

        // How far a point is from the two triangles a quad is drawn as.
        private static float Off(Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 d) => MathF.Sqrt(MathF.Min(MeshDistance.Squared(p, a, b, c), MeshDistance.Squared(p, a, c, d)));

        // Its marks that were none before.
        private List<(int, int)> Do(Change change)
        {
            foreach (var cell in change.Old) Remove(cell);
            foreach (var cell in change.New) Add(cell);
            foreach (var (edge, went) in change.Rims) _went[edge] = went;
            return [.. change.Sharp.Where(_sharp.Add)];
        }

        private void Undo(Change change, List<(int, int)> marks)
        {
            foreach (var cell in change.New) Remove(cell);
            foreach (var cell in change.Old) Add(cell);
            foreach (var (edge, _) in change.Rims) _went.Remove(edge);
            foreach (var key in marks) _sharp.Remove(key);
        }

        // ---- into the file ----

        public void Write(MeshEdit edit)
        {
            var added = new int[_added.Count];
            Array.Fill(added, -1);
            int Id(int v)
            {
                if (v < _own) return v;
                var (a, b, t) = _added[v - _own];
                if (added[v - _own] < 0) added[v - _own] = edit.AddVertexBetween(Id(a), Id(b), t, _at[v]);
                return added[v - _own];
            }
            var made = _cells.Where(c => c.New).OrderBy(c => c.From).ToArray();
            var whole = _cells.Where(c => !c.New).Select(c => c.From).ToHashSet();
            var taken = new HashSet<int>();
            var touched = new HashSet<int>();
            foreach (var cell in made)
            {
                var v = Array.ConvertAll(cell.V, Id);
                if (taken.Add(cell.From)) { foreach (var o in edit.FaceVertices(cell.From)) touched.Add(o); edit.SetFace(cell.From, v, cell.Tones); }
                else edit.AddFace(cell.From, v, cell.Tones);
            }
            for (var f = 0; f < _group.Length; f++)
            {
                if (whole.Contains(f) || taken.Contains(f) || !edit.IsFaceLive(f)) continue;
                foreach (var o in edit.FaceVertices(f)) touched.Add(o);
                edit.RemoveFace(f);
            }
            foreach (var cell in made)
                for (var k = 0; k < 4; k++)
                {
                    var (a, b) = (cell.V[k], cell.V[(k + 1) % 4]);
                    if (_sharp.Contains(MeshTopology.Key(a, b))) edit.SetSharp(Id(a), Id(b), true);
                }
            foreach (var v in touched) if (edit.IsVertexLive(v) && edit.VertexFaces(v).Count == 0) edit.RemoveVertex(v);
        }
    }
}
