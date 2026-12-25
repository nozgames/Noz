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
//    the border too       (`Border`) one line at a time, through the islands beside it: round the limb, or from
//                         open edge to open edge. The points on both sides are the same ones, so nothing
//                         opens. An open edge that another one lies on (a lining) keeps its own.
//
//  A line stays, and the result says how many for which reason, where
//
//    a joint needs it     the weights change over it by more than `Shift` of a bone: that row holds the stretch
//    it is the shape      the old surface would be further off than `Within`, at rest or in any of the mesh's clips
//                         (each looked at in up to `Moments` poses), or a face would turn further than `Turned`
//    paint differs        over it
//    a corner of it       has a name (MeshCorners)
//    it ends              and has none beside it to go with, or the rows there are too wide for the cells they end in
//
//  The line that costs least goes first, and each is measured against the surface as it was, not as the last
//  one left it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshThinOptions
{
    public float Within = 0.002f;           // m
    public int To;                          // so many of the chosen faces are to be left, 0: as many as go. `Within` is then the most, too
    public bool Border;                     // points of the border go as well, on both sides at once
    public MeshThinRows Rows;               // only those that run along the longer side of their island, or across it

    public const float Shift = 0.1f;        // of a vertex's weight
    public const float Turned = 30f;        // degrees
    public const int Moments = 10;          // of a clip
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
    public int Clips;                       // looked at ...
    public string Unposed = "";             // ... or why they could not be: only the weights told then what a joint needs
    public int Uncut;                       // of the chosen faces that are no quads: those have no rows (MeshQuads first)
    public float Shifted;                   // the most that a bone's weight is another one now where a point went
    public Dictionary<MeshThinLeft, int> Left = [];     // lines
    public Dictionary<string, (int Lines, string Clip, float Frame)> Joints = [];   // what holds rows, and where that shows most
    public bool Changed => Gone > 0;

    // In words, for a person.
    public string Say()
    {
        var said = Gone == 0 ? $"none of {Lines} rows can go" : $"{Faces} faces are {FacesAfter}, {Gone} of {Lines} rows are gone";
        if (Uncut > 0 && Lines == 0) return $"no rows there, {Uncut} of {Faces} faces are no quads: make quads of them first";
        if (Left.Count > 0) said += $"; what stays: {Why()}";
        if (Gone > 0)
        {
            said += FormattableString.Invariant($"; the surface is off by at most {Furthest * 1000f:0.0#} mm at rest");
            if (Clip.Length > 0) said += FormattableString.Invariant($", {Posed * 1000f:0.0#} mm in {Clip} frame {Frame:0} ({Clips} clips looked at), weights by {Shifted:0.00#}");
        }
        return Unposed.Length > 0 ? $"{said}; NOT LOOKED AT in its clips, only the weights told what a joint needs: {Unposed}" : said;
    }

    public string Why() => string.Join(", ", Left.OrderByDescending(l => l.Value).Select(l => $"{l.Value} {l.Key switch
    {
        MeshThinLeft.Joint => "held by a joint: " + string.Join(", ", Joints.OrderByDescending(j => j.Value.Lines).Take(4).Select(j => FormattableString.Invariant($"{j.Key} {j.Value.Lines}{(j.Value.Clip.Length > 0 ? $" ({j.Value.Clip} {j.Value.Frame:0})" : "")}"))),
        MeshThinLeft.Shape => "make its shape",
        MeshThinLeft.Motion => "would show in a clip",
        MeshThinLeft.Paint => "have uneven paint across",
        MeshThinLeft.Named => "go through a named corner",
        _ => "end at a border, a triangle or a corner of the grid, where no two can be gathered",
    }}"));
}

public static class MeshThin
{
    public static MeshThinResult Make(MeshFile mesh, MeshSelection selection, bool[] faces, MeshThinOptions? options = null)
    {
        options ??= new MeshThinOptions();
        var whole = MeshQuads.Whole(mesh);
        var work = new Work(mesh, whole, faces, options);
        var result = new MeshThinResult { Mesh = mesh, Topology = selection.Topology, Selection = selection, Faces = work.Chosen, Uncut = work.Uncut, Clips = work.Clips, Unposed = work.Unposed };
        result.Lines = work.Lines().Count;
        work.Run(result);
        result.FacesAfter = work.Chosen;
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
        public Vector3 Along;                           // the way its island is longest
        public bool New, Uneven;                        // the second: it had tones that its corners don't give
    }

    private enum End { Round, Border, Open }

    // From corner to corner; round: the last is before the first again. Left and right of each edge its cells.
    private sealed record Line(int[] V, Cell[] L, Cell[] R, End A, End B);

    private sealed record Cost(float Rest, float Posed, int Pose, float Shift, string Joint, MeshThinLeft? Stays);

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
        private readonly List<(string Clip, float Frame, Matrix4x4[] Skin)> _poses = [];
        private readonly Dictionary<int, Vector3[]> _posed = [];
        private readonly List<(int A, int B, float T)> _added = [];     // vertices behind the mesh's own
        private readonly string[] _joints = [];
        private readonly Dictionary<Line, Cost> _known = [];
        private readonly int _own;

        public int Clips { get; }
        public string Unposed { get; } = "";
        public int Chosen => _cells.Count(c => c.Chosen);
        public int Uncut => _cells.Count(c => c.Chosen && c.V.Length != 4);

        public Work(MeshFile mesh, MeshFile whole, bool[] chosen, MeshThinOptions options)
        {
            (_mesh, _options, _at, _own) = (mesh, options, [.. mesh.Vertices], mesh.Vertices.Count);
            _sharp = MeshNormals.SharpSet(mesh.SharpEdges);
            var index = 0;
            foreach (var face in mesh.Faces)
            {
                var f = index++;
                if (!MeshFile.IsFaceUsable(face, _own)) continue;
                Add(new Cell { V = face.Vertices, From = f, Chosen = chosen[f], Tones = [.. face.Vertices.Select((_, k) => face.CornerTone(k))], Normal = Way(face.Vertices) });
            }
            if (options.Rows != MeshThinRows.All) Lengths();
            var spots = new Dictionary<Vector3, int>();
            foreach (var v in _edges.Where(e => e.Value.Count == 1).SelectMany(e => (int[])[e.Key.Item1, e.Key.Item2]).Distinct())
                if (!spots.TryAdd(_at[v], v)) { _doubled.Add(v); _doubled.Add(spots[_at[v]]); }

            var number = new Dictionary<string, int>();
            for (var v = 0; v < _own; v++)
                _weights.Add([.. (mesh.WeightsOf(v) ?? []).Select(w => (number.TryGetValue(w.Bone, out var n) ? n : number[w.Bone] = number.Count, w.Weight))]);
            _joints = [.. number.Keys];
            if (_joints.Length == 0) return;
            try { Clips = Pose(whole.Bones.Count > 0 || mesh.Parent == null ? whole : MeshFile.Resolve(mesh.Copy())); }
            catch (Exception e) when (e is KdlException or InvalidDataException or IOException or UnauthorizedAccessException) { Unposed = e.Message; }
        }

        // The mesh's clips, each at a few moments.
        private int Pose(MeshFile whole)
        {
            var rig = RigImporter.BuildRig(whole, []);
            var at = Array.ConvertAll(_joints, name => Array.IndexOf(rig.BoneNames, name));
            var pose = new MeshPose();
            pose.Sync(whole, rig, null, 30f);
            var (local, world) = (new JointPose[rig.JointCount], new Matrix4x4[rig.JointCount]);
            var clips = 0;
            foreach (var clip in pose.Clips)
            {
                if (!(clip.EndFrame > 0f)) continue;
                clips++;
                var step = MathF.Max(clip.EndFrame / (MeshThinOptions.Moments - 1), 1f);
                for (var frame = 0f; frame <= clip.EndFrame; frame += step)
                {
                    pose.SamplerOf(clip).Evaluate(MathF.Round(frame), pose.EditsOf(clip), local, pose.Loops(clip));
                    var skin = new Matrix4x4[rig.JointCount];
                    SkinnedMesh.ComputeSkin(rig.Parents, Matrix4x4.Identity, rig.InverseBind, local, world, skin);
                    _poses.Add((clip.Name, MathF.Round(frame), Array.ConvertAll(at, j => j < 0 ? Matrix4x4.Identity : skin[j])));
                }
            }
            return clips;
        }

        // Where a vertex is in every pose.
        private Vector3[] Posed(int v)
        {
            if (_posed.TryGetValue(v, out var known)) return known;
            var at = new Vector3[_poses.Count];
            var total = _weights[v].Sum(w => w.Weight);
            for (var p = 0; p < at.Length; p++)
            {
                if (total <= 0f) { at[p] = _at[v]; continue; }
                foreach (var (joint, weight) in _weights[v]) at[p] += Vector3.Transform(_at[v], _poses[p].Skin[joint]) * (weight / total);
            }
            return _posed[v] = at;
        }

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
                if (others.Length != 2 || (!_options.Border && !Array.TrueForAll(others, c => c.Chosen))) return End.Border;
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

        // Quads in place of those beside a line, or beside two.
        private sealed record Change(Line Of, Line? With, List<Cell> Old, List<Cell> New, List<(int, int)> Sharp, List<int> Lost);

        public void Run(MeshThinResult result)
        {
            var tried = new Dictionary<string, (Change Change, Cost Cost)>();
            Change? last = null;
            var middle = MeshMiddle.Of(_mesh.Vertices);
            while (true)
            {
                // As far as asked, and the last one's twin on the other side with it.
                var enough = _options.To > 0 && Chosen <= _options.To;
                if (enough && last == null) break;
                (Change Change, Cost Cost)? best = null;
                foreach (var change in Changes())
                {
                    var key = string.Join(' ', change.Of.V) + "/" + (change.With != null ? string.Join(' ', change.With.V) : "") + "/" + string.Join(' ', change.Old.Select(c => c.GetHashCode()));
                    if (!tried.TryGetValue(key, out var known)) tried[key] = known = (change, CostOf(change));
                    if (enough && !Twins(change, last!)) continue;
                    // Whole lines before two together, which leave corners in the grid.
                    if (known.Cost.Stays == null && (best is not { } had || (had.Change.With != null, Worst(had.Cost)).CompareTo((change.With != null, Worst(known.Cost))) > 0)) best = known;
                }
                if (best is not { } take) break;
                last = enough ? null : take.Change;
                Do(take.Change);
                result.Gone += take.Change.With != null ? 2 : 1;
                result.Furthest = MathF.Max(result.Furthest, take.Cost.Rest);
                result.Shifted = MathF.Max(result.Shifted, take.Cost.Shift);
                if (take.Cost.Posed > result.Posed) (result.Posed, result.Clip, result.Frame) = (take.Cost.Posed, _poses[take.Cost.Pose].Clip, _poses[take.Cost.Pose].Frame);
            }

            // What stays, and why.
            var lines = Lines();
            var reasons = new Dictionary<Line, Cost>();
            foreach (var change in Changes())
            {
                var cost = tried.Values.FirstOrDefault(t => Same(t.Change, change)).Cost ?? CostOf(change);
                foreach (var line in change.With != null ? (Line[])[change.Of, change.With] : [change.Of])
                {
                    var its = lines.Find(l => l.V.Contains(line.V[0]) && l.V.Contains(line.V[1])) ?? line;
                    if (!reasons.TryGetValue(its, out var known) || (known.Stays != MeshThinLeft.Joint && cost.Stays == MeshThinLeft.Joint)) reasons[its] = cost;
                }
            }
            foreach (var line in lines)
            {
                var cost = reasons.GetValueOrDefault(line);
                if (cost != null && cost.Stays == null) continue;                               // enough were gone
                var (why, joint, pose) = cost != null ? (cost.Stays!.Value, cost.Joint, cost.Pose) : (MeshThinLeft.Ends, "", -1);
                if (cost == null && line.V.Where(_held.ContainsKey).Select(v => (V: v, Held: _held[v])).OrderBy(h => h.Held.Joint.Length == 0).ToList() is { Count: > 0 } held)
                {
                    (why, joint) = held[0].Held.Joint.Length > 0 ? (MeshThinLeft.Joint, held[0].Held.Joint) : (MeshThinLeft.Shape, "");
                    if (why == MeshThinLeft.Joint) pose = Most(held[0].V, held[0].Held.A, held[0].Held.D);
                }
                if (why != MeshThinLeft.Joint && line.V.Any(Named)) why = MeshThinLeft.Named;
                result.Left[why] = result.Left.GetValueOrDefault(why) + 1;
                if (why != MeshThinLeft.Joint) continue;
                var had = result.Joints.GetValueOrDefault(joint);
                var at = pose >= 0 ? _poses[pose] : default;
                result.Joints[joint] = (had.Lines + 1, had.Clip is { Length: > 0 } ? had.Clip : at.Clip ?? "", had.Clip is { Length: > 0 } ? had.Frame : at.Frame);
            }

            bool Twins(Change a, Change b)
            {
                var (p, q) = (Middle(a), Middle(b));
                return MathF.Abs(p.X - q.X) > 1e-3f && Vector3.Distance(p, q with { X = 2f * middle - q.X }) < 1e-3f;
            }
            Vector3 Middle(Change change) => change.Lost.Aggregate(Vector3.Zero, (sum, v) => sum + _at[v]) / change.Lost.Count;
            static float Worst(Cost cost) => MathF.Max(cost.Rest, cost.Posed);
            static bool Same(Change a, Change b) => a.Of.V.SequenceEqual(b.Of.V) && (a.With == null) == (b.With == null) && (a.With == null || a.With.V.SequenceEqual(b.With!.V)) && a.Old.SequenceEqual(b.Old);
        }

        // The pose in which a point is furthest from the line between two others.
        private int Most(int v, int a, int d)
        {
            var (most, pose) = (0f, -1);
            for (var p = 0; p < _poses.Count; p++)
            {
                var (from, to) = (Posed(a)[p], Posed(d)[p]);
                if (MeshDistance.Squared(Posed(v)[p], from, to, to) is var off && off > most) (most, pose) = (off, p);
            }
            return pose;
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
                if (line.A != End.Border && line.B != End.Border && Merged(line) is { } one) changes.Add(one);
                if (line.A == End.Round) continue;
                foreach (var way in (Line[])[line, new([.. line.V.Reverse()], [.. line.R.Reverse()], [.. line.L.Reverse()], line.B, line.A)])
                {
                    ways.Add(way);
                    for (var i = 0; i < way.L.Length; i++) edges[(way.V[i], way.V[i + 1])] = (way, i);
                }
            }
            foreach (var way in ways)
                for (var i = 0; i < way.L.Length; i++)
                {
                    if (Beside(way, i) is not { } beside) continue;
                    var n = 1;
                    while (i + n < way.L.Length && Beside(way, i + n) is { } next && next.Way == beside.Way && next.At == beside.At + n) n++;
                    // The same two from the other side.
                    if (n >= (AtBorder(way.V[i]) && AtBorder(way.V[i + n]) ? Least : Inside) && Math.Min(way.V[i], way.V[i + n]) < Math.Min(beside.Way.V[beside.At], beside.Way.V[beside.At + n]) && Pair(Part(way, i, n), Part(beside.Way, beside.At, n)) is { } two) changes.Add(two);
                    i += n - 1;
                }
            return changes;

            // The line over the next edge of the row on its right, where both can go: as the weights say, and the shape.
            (Line Way, int At)? Beside(Line way, int i) =>
                way.L[i].Chosen && way.R[i].Chosen && edges.TryGetValue((Over(way.R[i], way.V[i], way.V[i + 1]), Over(way.R[i], way.V[i + 1], way.V[i])), out var its) && its.Way.R[its.At].Chosen
                && Goes(way, its.Way, i, its.At, i + 1) && Goes(way, its.Way, i, its.At, i) ? its : null;

            bool Goes(Line one, Line two, int i, int j, int at)
            {
                var (b, c) = (one.V[at], two.V[j + at - i]);
                var (a, d) = (Over(one.L[i], b, one.V[2 * i + 1 - at]), Over(two.R[j], c, two.V[2 * j + 1 - (j + at - i)]));
                var (shift, joint) = (0f, "");
                Differ(_weights[a], _weights[d], ref shift, ref joint);
                var held = shift > MeshThinOptions.Shift;
                if (!held && MathF.Max(MeshDistance.Squared(_at[b], _at[a], _at[d], _at[d]), MeshDistance.Squared(_at[c], _at[a], _at[d], _at[d])) <= _options.Within * _options.Within) return true;
                foreach (var v in (int[])[b, c]) if (!_held.TryGetValue(v, out var had) || (held && had.Joint.Length == 0)) _held[v] = (joint, a, d);
                return false;
            }

            static Line Part(Line of, int from, int n) => new(of.V[from..(from + n + 1)], of.L[from..(from + n)], of.R[from..(from + n)], End.Border, End.Border);
        }

        private readonly Dictionary<int, (string Joint, int A, int D)> _held = [];      // points that a pair can't take: by a joint, or for the shape
        private const int Least = 5;                    // cells along: fewer, and the ends cost what the middle saves
        private const int Inside = 12;                  // where one ends within the island: there it is a knot between the rows that run on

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
            var sharp = new List<(int, int)>();
            for (var i = 0; i < line.V.Length; i++)
            {
                var (cellL, cellR) = i < n ? (line.L[i], line.R[i]) : (line.L[^1], line.R[^1]);
                var along = i < n ? line.V[(i + 1) % line.V.Length] : line.V[i - 1];
                var (a, c) = (Over(cellL, line.V[i], along), Over(cellR, line.V[i], along));
                if (_sharp.Contains(MeshTopology.Key(a, line.V[i])) && _sharp.Contains(MeshTopology.Key(line.V[i], c))) sharp.Add(MeshTopology.Key(a, c));
            }
            return new Change(line, null, [.. line.L, .. line.R], made, sharp, [.. line.V]);
        }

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
            var sharp = new List<(int, int)>();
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
            return new Change(first, second, [.. first.L, .. first.R, .. second.R], made, sharp, [.. gone]);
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
                V = v, From = over[0].From, Chosen = over[0].Chosen, Tones = tones, Under = under, New = true, Uneven = uneven, Along = over[0].Along, Normal = Vector3.Normalize(mean),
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

        private bool Named(int v) => v < _own && _mesh.NameOf(v).Length > 0;

        private Cost CostOf(Change change)
        {
            // The weights over each point that goes: from the point on its one side to that on its other.
            var (shift, joint, moved) = (0f, "", 0f);
            var lost = change.Lost.ToHashSet();
            var kept = new Dictionary<int, HashSet<int>>();
            foreach (var cell in change.New)
                foreach (var u in cell.Under)
                {
                    if (!kept.TryGetValue(u, out var its)) kept[u] = its = [];
                    foreach (var v in cell.V) its.Add(v);
                }
            foreach (var line in change.With != null ? (Line[])[change.Of, change.With] : [change.Of])
                for (var i = 0; i < line.V.Length; i++)
                {
                    if (!lost.Contains(line.V[i])) continue;
                    var (cellL, cellR, along) = i < line.L.Length ? (line.L[i], line.R[i], line.V[(i + 1) % line.V.Length]) : (line.L[^1], line.R[^1], line.V[i - 1]);
                    var (a, c) = (Over(cellL, line.V[i], along), Over(cellR, line.V[i], along));
                    Differ(_weights[a], _weights[c], ref shift, ref joint);
                    var none = "";
                    if (_weights[a].Length > 0) Differ(_weights[line.V[i]], Mean(_weights[a], _weights[c]), ref moved, ref none);
                }
            if (change.Lost.Exists(Named)) return new Cost(0f, 0f, -1, moved, "", MeshThinLeft.Named);
            if (change.New.Exists(c => c.Uneven)) return new Cost(0f, 0f, -1, moved, "", MeshThinLeft.Paint);

            var rest = 0f;
            var (posed, pose) = (0f, -1);
            foreach (var u in change.New.SelectMany(c => c.Under).Distinct())
            {
                var over = change.New.Where(c => c.Under.Contains(u)).ToArray();
                rest = MathF.Max(rest, over.Min(c => Off(_at[u], _at[c.V[0]], _at[c.V[1]], _at[c.V[2]], _at[c.V[3]])));
                if (_poses.Count == 0) continue;
                var at = Posed(u);
                var corners = over.Select(c => Array.ConvertAll(c.V, Posed)).ToArray();
                for (var p = 0; p < at.Length; p++)
                {
                    var off = float.MaxValue;
                    foreach (var c in corners) off = MathF.Min(off, Off(at[p], c[0][p], c[1][p], c[2][p], c[3][p]));
                    if (off > posed) (posed, pose) = (off, p);
                }
            }
            MeshThinLeft? stays = shift > MeshThinOptions.Shift ? MeshThinLeft.Joint
                : rest > _options.Within || change.New.Exists(c => c.Turn > MeshThinOptions.Turned) ? MeshThinLeft.Shape
                : posed > _options.Within ? MeshThinLeft.Motion : null;
            return new Cost(rest, posed, pose, moved, joint, stays);

            static (int, float)[] Mean((int Joint, float Weight)[] a, (int Joint, float Weight)[] b) => [.. a.Select(w => (w.Joint, w.Weight * 0.5f)), .. b.Select(w => (w.Joint, w.Weight * 0.5f))];
        }

        // How far a point is from the two triangles a quad is drawn as.
        private static float Off(Vector3 p, Vector3 a, Vector3 b, Vector3 c, Vector3 d) => MathF.Sqrt(MathF.Min(MeshDistance.Squared(p, a, b, c), MeshDistance.Squared(p, a, c, d)));

        private void Do(Change change)
        {
            foreach (var cell in change.Old) Remove(cell);
            foreach (var cell in change.New) Add(cell);
            foreach (var key in change.Sharp) _sharp.Add(key);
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
