//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Triangles to quads, for a person who edits the mesh afterwards: selects a loop, moves an edge, extrudes a row.
//  So quads that run on as rows are worth more than the most quads, and nothing may look different.
//
//    which pairs     two triangles over an edge that only they have, of one paint (gradient, tone, smooth), plane and
//                    part, the edge not sharp (marked, or by the smooth angle), bent by no more than `Bend`, the
//                    quad convex with corners between 20 and 160 degrees and flat as the importer sees it. In a rigged
//                    mesh the pair must not fold when a joint it hangs on turns (Fold): by the weights, so
//                    it holds for clips that aren't made yet.
//    the look        the importer cuts a convex quad from its first corner to its third. A quad here begins at the edge
//                    that went, so the very same triangles are drawn, at rest and in any pose; only the
//                    normals of a bent pair can differ, by half its bend at most.
//    the flow        what way the rows should run: a direction a triangle, with its right angles alike (a cross).
//                    Borders, creases, right angles and the bone's way vote for it, and it is evened out over the
//                    neighbours. A quad is as good as its sides follow it and its corners are square.
//    which of them   the best sum of the quads' own worth and of how straight each runs on into the next
//                    (Straight). Grown from the best pair outwards, then bettered by exchanges: a pair
//                    taken in place of those it lies on, the triangles they leave paired anew, as far as it pays.
//    left and right  a pair and its mirror image (MeshMiddle) are taken and left together, and so are the edges and points
//                    that go after them: a mesh that was alike on both sides stays so.
//    nothing shows   the corners' normals before and after are held against each other (Shown): a pair that turns one
//                    further than `Shade` is left, unless pairs bent by so much were asked for (`Bent`).
//    then            the edges nothing needs go (MeshQuadRows.cs), and when asked for, points move onto the
//                    quads' planes (`Flat`) and what is left of a flat patch becomes one polygon (`Polygons`).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshQuadOptions
{
    public float Bent;                      // degrees between a quad's two triangles up to which it is made though it shows
    public float Flat;                      // m that points may move so that quads bent a little are flat
    public bool Rows = true;                // the edges nothing needs go, between quads made here ...
    public bool OldRows;                    // ... and between those that were quads before: somebody may have cut them there
    public bool Polygons;                   // what is left of a flat patch becomes one face of many corners

    public const float Bend = 10f;          // degrees up to which a quad is made where it doesn't show
    public const float Shade = 1.5f;        // degrees a corner's normal may turn: a picture by the game's own light differs by 3 of 255
    public const float Fold = 75f;          // degrees a pair may fold when a joint turns by 45: more is a corner torn from the others
}

// Why a triangle stayed one: the last thing that stood in its way, over all its edges.
public enum MeshQuadLeft { Paint, Sharp, Open, Shape, Bent, Shows, Folds, Neighbours }

public sealed class MeshQuadResult
{
    public required MeshFile Mesh;
    public required MeshTopology Topology;
    public required MeshSelection Selection;
    public Dictionary<MeshQuadLeft, int> Left = [];
    public int Triangles, Joined;           // looked at; pairs of them that are a quad now
    public int Edges, Points;               // that nothing needed
    public int Polygons;
    public int Moved;                       // points, onto their quads' planes, by at most ...
    public float Furthest;                  // ... m
    internal bool[] Fresh = [];             // the faces made here
    public bool Changed => Joined + Edges + Points + Polygons + Moved > 0;

    // Of all triangles looked at how many are in a quad now.
    public string Why() => string.Join(", ", Left.OrderByDescending(l => l.Value).Select(l => $"{l.Value} {l.Key switch
    {
        MeshQuadLeft.Paint => "beside another paint, plane or part",
        MeshQuadLeft.Sharp => "between sharp edges",
        MeshQuadLeft.Open => "at open edges",
        MeshQuadLeft.Shape => "too pointed",
        MeshQuadLeft.Bent => "too bent",
        MeshQuadLeft.Shows => "bent so that it would show",
        MeshQuadLeft.Folds => "torn apart by a joint",
        _ => "left over between quads",
    }}"));
}

public static partial class MeshQuads
{
    private const float LeastCorner = 20f, MostCorner = 160f;
    private const float Turn = 45f * MathF.PI / 180f;
    private const float Mirrored = 6e-4f;           // m, as near a vertex's twin has to be
    private const float Rounding = 1.5e-4f;         // m off the plane that is only the file's rounding ...
    private const float RoundingBend = 3f;          // ... and up to how many degrees that is believed

    // What a quad is worth: itself, by its sides along the flow and its corners, and each quad it runs on into.
    private const float Base = 0.25f, Along = 0.9f, Square = 0.6f, Row = 0.55f;

    private sealed record Pair(int F, int G, int[] Corners, float Bend)
    {
        public bool Eased;                          // flat only when its points may move (MeshQuadOptions.Flat)
        public float Worth;
        public int Twin = -1;                     // the pair that is its mirror image; itself on the middle
        public bool Barred;                         // would show; or lies on its own mirror image, and one of the two alone would be lopsided
    }

    // The vertices at each one's place on the other side: a seam has several, none where the sides are not alike.
    private static List<int>[] Across(MeshFile mesh)
    {
        var middle = MeshMiddle.Of(mesh.Vertices);
        static int Cell(float x) => (int)MathF.Floor(x / (Mirrored * 2f));
        var cells = new Dictionary<(int, int, int), List<int>>();
        for (var v = 0; v < mesh.Vertices.Count; v++)
        {
            var p = mesh.Vertices[v];
            var key = (Cell(p.X), Cell(p.Y), Cell(p.Z));
            if (!cells.TryGetValue(key, out var its)) cells[key] = its = [];
            its.Add(v);
        }
        var where = new List<int>[mesh.Vertices.Count];
        for (var v = 0; v < where.Length; v++)
        {
            var p = mesh.Vertices[v] with { X = 2f * middle - mesh.Vertices[v].X };
            where[v] = [];
            for (var i = 0; i < 27; i++)
                if (cells.TryGetValue((Cell(p.X) + i % 3 - 1, Cell(p.Y) + i / 3 % 3 - 1, Cell(p.Z) + i / 9 - 1), out var its))
                    foreach (var o in its) if (Vector3.Distance(mesh.Vertices[o], p) <= Mirrored) where[v].Add(o);
        }
        return where;
    }

    // Of these faces, null: all.
    public static MeshQuadResult Make(MeshFile mesh, bool[]? faces = null, MeshQuadOptions? options = null)
    {
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        return Make(mesh, selection, faces, options);
    }

    // The same, `selection` (bound to the mesh) carried over.
    public static MeshQuadResult Make(MeshFile mesh, MeshSelection selection, bool[]? faces = null, MeshQuadOptions? options = null)
    {
        options ??= new MeshQuadOptions();
        var result = new MeshQuadResult { Mesh = mesh, Topology = selection.Topology, Selection = selection, Fresh = new bool[mesh.FaceCount] };
        var chosen = faces ?? [.. Enumerable.Repeat(true, mesh.FaceCount)];
        var search = new Search(mesh, Whole(mesh), chosen, options);
        result.Triangles = search.Triangles;
        var before = MeshImporter.ExportCornerNormals(search.Whole);
        List<Pair> pairs;
        while (true)
        {
            pairs = search.Choose();
            if (pairs.Count == 0) break;
            Commit(mesh, selection, pairs, chosen, result, out var now);
            if (search.Bar(before, MeshImporter.ExportCornerNormals(Dressed(result.Mesh, search.Whole)))) continue;
            if (options.Flat > 0f && search.BarBent(Flattened(result.Mesh, now, options.Flat))) continue;
            chosen = now;
            break;
        }
        (result.Joined, result.Left) = (pairs.Count, search.Left());
        if (pairs.Count == 0) (result.Mesh, result.Topology, result.Selection, result.Fresh) = (mesh, selection.Topology, selection, new bool[mesh.FaceCount]);
        if (options.Flat > 0f) Flatten(result, chosen, options.Flat);
        if (options.Rows || options.OldRows) Thin(result, search.Whole, options.OldRows, ref chosen);
        if (options.Polygons) Join(result, ref chosen);
        return result;
    }

    // With its parent's bones and smooth angle, when it is there to be read.
    internal static MeshFile Whole(MeshFile mesh)
    {
        if (mesh.Parent == null || mesh.ParentMesh != null) return mesh;
        try { return MeshFile.Resolve(mesh.Copy()); }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException or UnauthorizedAccessException) { return mesh; }
    }

    // A mesh changed, as its whole shades it.
    private static MeshFile Dressed(MeshFile mesh, MeshFile whole)
    {
        if (whole.ParentMesh == mesh.ParentMesh) return mesh;
        var dressed = mesh.Copy();
        dressed.SmoothAngle = whole.SmoothAngle ?? whole.ParentMesh?.SmoothAngle;
        return dressed;
    }

    // Each pair in the place of its first triangle.
    private static void Commit(MeshFile mesh, MeshSelection selection, List<Pair> pairs, bool[] chosen, MeshQuadResult result, out bool[] now)
    {
        var edit = new MeshEdit(mesh, selection);
        Join(edit, pairs);
        Keep(edit, selection);
        result.Fresh = new bool[mesh.FaceCount];
        foreach (var pair in pairs) result.Fresh[pair.F] = true;
        Take(edit.Commit(), chosen, result, out now);
    }

    // What was selected stays selected, as far as it is there.
    internal static void Keep(MeshEdit edit, MeshSelection selection)
    {
        foreach (var v in selection.SelectedVertices()) edit.SelectVertex(v);
        if (selection.Primary != MeshElementKind.Vertex) foreach (var e in selection.SelectedEdges()) if (selection.Primary == MeshElementKind.Edge) edit.SelectEdge(selection.Topology.Edges[e].A, selection.Topology.Edges[e].B);
        foreach (var f in selection.SelectedFaces()) edit.SelectFace(f);
    }

    private static void Take(MeshEdit.Result made, bool[] chosen, MeshQuadResult result, out bool[] now)
    {
        (result.Mesh, result.Topology, result.Selection) = (made.Mesh, made.Topology, made.Selection);
        now = Carried(chosen);
        result.Fresh = Carried(result.Fresh);

        bool[] Carried(bool[] of)
        {
            var on = new bool[made.Mesh.FaceCount];
            for (var f = 0; f < of.Length; f++) if (of[f] && made.FaceMap[f] >= 0) on[made.FaceMap[f]] = true;
            return on;
        }
    }

    private static void Join(MeshEdit edit, List<Pair> pairs)
    {
        foreach (var pair in pairs)
        {
            float Tone(int v)
            {
                var at = Array.IndexOf(edit.FaceVertices(pair.F), v);
                return at >= 0 ? edit.CornerTone(pair.F, at) : edit.CornerTone(pair.G, Array.IndexOf(edit.FaceVertices(pair.G), v));
            }
            var tones = Array.ConvertAll(pair.Corners, Tone);
            edit.RemoveFace(pair.G);
            edit.SetFace(pair.F, pair.Corners, tones);
        }
    }

    private sealed class Search
    {
        private readonly MeshFile _mesh, _whole;
        private readonly MeshQuadOptions _options;
        private readonly MeshFace[] _faces;
        private readonly int[] _group;
        private readonly MeshFaceGroup[] _groups;
        private readonly bool[] _usable, _free;             // free: a triangle that may become part of a quad
        private readonly Vector3[] _normal;
        private readonly Dictionary<(int, int), List<int>> _edges = [];
        private readonly HashSet<(int, int)> _sharp;
        private readonly List<MeshBone> _bones;
        private readonly List<Pair> _pairs = [];
        private readonly List<int>[] _of;                   // each triangle's pairs
        private readonly int[] _quad;                       // each triangle's pair now, -1: none
        private readonly bool[] _fixed;                     // a quad that was there
        private Complex[] _flow = [];
        private Vector3[] _right = [];                      // each face's own direction 0
        private readonly Dictionary<int, List<int>> _at = [];   // each vertex's triangles that may be joined
        private readonly MeshQuadLeft[] _left;
        private readonly HashSet<int> _shows = [];          // pairs that were barred for it

        public MeshFile Whole => _whole;
        public int Triangles => _free.Count(f => f);

        // whole: the mesh with its parent's bones and smooth angle.
        public Search(MeshFile mesh, MeshFile whole, bool[] chosen, MeshQuadOptions options)
        {
            (_mesh, _whole, _options, _bones) = (mesh, whole, options, whole.Bones);
            _faces = [.. mesh.Faces];
            _groups = [.. mesh.Groups];
            _group = [.. mesh.Groups.SelectMany((g, i) => g.Faces.Select(_ => i))];
            var n = _faces.Length;
            (_usable, _free, _normal, _of, _quad, _fixed, _left) = (new bool[n], new bool[n], new Vector3[n], new List<int>[n], new int[n], new bool[n], new MeshQuadLeft[n]);
            _sharp = MeshNormals.SharpSet(mesh.SharpEdges);
            for (var f = 0; f < n; f++)
            {
                (_of[f], _quad[f]) = ([], -1);
                var v = _faces[f].Vertices;
                if (!MeshFile.IsFaceUsable(_faces[f], mesh.Vertices.Count)) continue;
                for (var k = 0; k < v.Length; k++)
                {
                    var key = MeshTopology.Key(v[k], v[(k + 1) % v.Length]);
                    if (!_edges.TryGetValue(key, out var its)) _edges[key] = its = [];
                    its.Add(f);
                }
                var normal = MeshNormals.Newell(mesh.Vertices, v);
                if (normal.LengthSquared() < 1e-20f) continue;
                (_usable[f], _normal[f], _fixed[f]) = (true, Vector3.Normalize(normal), v.Length == 4);
                _free[f] = v.Length == 3 && chosen[f];
                if (_free[f]) foreach (var c in v) (_at.TryGetValue(c, out var list) ? list : _at[c] = []).Add(f);
            }
        }

        private Vector3 At(int v) => _mesh.Vertices[v];

        // The pairs, at first; and again after some were barred.
        public List<Pair> Choose()
        {
            if (_flow.Length == 0)
            {
                foreach (var (edge, faces) in _edges.OrderBy(e => e.Value[0]).ThenBy(e => e.Key)) Offer(edge, faces);
                FindTwins();
                Flow();
                foreach (var pair in _pairs) pair.Worth = WorthOf(pair);
                foreach (var pair in _pairs)                    // bit for bit the same on both sides
                    if (pair.Twin >= 0) pair.Worth = _pairs[pair.Twin].Worth = (pair.Worth + _pairs[pair.Twin].Worth) * 0.5f;
            }
            Grow();
            Better();
            return [.. Enumerable.Range(0, _pairs.Count).Where(Taken).Select(p => _pairs[p])];
        }

        public Dictionary<MeshQuadLeft, int> Left()
        {
            var left = new Dictionary<MeshQuadLeft, int>();
            for (var f = 0; f < _free.Length; f++)
            {
                if (!_free[f] || _quad[f] >= 0) continue;
                var why = _of[f].Exists(p => !_shows.Contains(p)) ? MeshQuadLeft.Neighbours : _of[f].Count > 0 ? MeshQuadLeft.Shows : _left[f];
                left[why] = left.GetValueOrDefault(why) + 1;
            }
            return left;
        }

        // Bars the pairs that turn a corner's normal further than may be, each with its mirror image; false: none does.
        public bool Bar(Vector3[] before, Vector3[] after)
        {
            var least = MathF.Cos(MeshQuadOptions.Shade * (MathF.PI / 180f));
            // The faces keep their order; a pair's second one is gone.
            var start = new int[_faces.Length + 1];
            for (var f = 0; f < _faces.Length; f++) start[f + 1] = start[f] + _faces[f].Vertices.Length;
            var beside = new Dictionary<int, List<int>>();      // the pairs at a vertex, that may be barred
            for (var p = 0; p < _pairs.Count; p++)
                if (Taken(p) && MayBar(p))
                    foreach (var v in _pairs[p].Corners)
                    {
                        if (!beside.TryGetValue(v, out var its)) beside[v] = its = [];
                        its.Add(p);
                    }
            var (bar, turned, at) = (new HashSet<int>(), new HashSet<int>(), 0);
            for (var f = 0; f < _faces.Length; f++)
            {
                var p = _quad[f];
                if (p >= 0 && _pairs[p].G == f) continue;
                foreach (var v in p >= 0 ? _pairs[p].Corners : _faces[f].Vertices)
                {
                    var now = after[at++];
                    foreach (var part in p >= 0 ? (int[])[f, _pairs[p].G] : [f])
                    {
                        if (Array.IndexOf(_faces[part].Vertices, v) is not (>= 0 and var k) || before[start[part] + k] is var was && (was == Vector3.Zero || Vector3.Dot(was, now) >= least)) continue;
                        if (p >= 0 && MayBar(p)) bar.Add(p);
                        else turned.Add(v);
                    }
                }
            }
            // Turned from beside: by the most bent pair there.
            if (bar.Count == 0)
                foreach (var v in turned)
                    if (beside.TryGetValue(v, out var its)) bar.Add(its.MaxBy(p => _pairs[p].Bend));
            return Bar(bar);
        }

        private bool MayBar(int p) => _pairs[p].Bend > _options.Bent && !_pairs[p].Eased;

        private bool Bar(HashSet<int> bar)
        {
            foreach (var p in bar.ToArray()) if (_pairs[p].Twin >= 0) bar.Add(_pairs[p].Twin);
            foreach (var p in bar)
            {
                if (Taken(p)) Set(p, false);
                Stir(p);
                _pairs[p].Barred = true;
                _shows.Add(p);
            }
            return bar.Count > 0;
        }

        // Those that were to be flat by their points moving and are not, with the points where they are now.
        public bool BarBent(Vector3[] at) => Bar([.. Enumerable.Range(0, _pairs.Count).Where(p => _pairs[p].Eased && Taken(p) && _pairs[p].Corners is var v
            && Degrees(Vector3.Cross(at[v[1]] - at[v[0]], at[v[2]] - at[v[0]]), Vector3.Cross(at[v[2]] - at[v[0]], at[v[3]] - at[v[0]])) > RoundingBend)]);

        // ---- which may be joined ----

        private void Offer((int A, int B) edge, List<int> faces)
        {
            void No(MeshQuadLeft why) { foreach (var f in faces) if (_left[f] < why) _left[f] = why; }
            if (faces.Count != 2 || faces[0] == faces[1]) { No(MeshQuadLeft.Open); return; }
            var (f, g) = (faces[0], faces[1]);
            if (!_free[f] || !_free[g]) return;
            if (_sharp.Contains(edge)) { No(MeshQuadLeft.Sharp); return; }
            var (x, y) = (_faces[f], _faces[g]);
            if (_group[f] != _group[g] || x.Gradient != y.Gradient || x.Smooth != y.Smooth || x.Plane != y.Plane || !SameTones(x, y)) { No(MeshQuadLeft.Paint); return; }
            var k = Array.FindIndex(x.Vertices, v => v == edge.A);
            if (x.Vertices[(k + 1) % 3] != edge.B) k = (k + 2) % 3;
            var (a, b, c) = (x.Vertices[k], x.Vertices[(k + 1) % 3], x.Vertices[(k + 2) % 3]);
            var at = Array.IndexOf(y.Vertices, b);
            if (y.Vertices[(at + 1) % 3] != a) { No(MeshQuadLeft.Open); return; }         // wound against each other
            var d = y.Vertices[(at + 2) % 3];
            if (c == d) { No(MeshQuadLeft.Shape); return; }

            var bend = Degrees(_normal[f], _normal[g]);
            var off = MathF.Min(MathF.Abs(Vector3.Dot(At(d) - At(a), _normal[f])), MathF.Abs(Vector3.Dot(At(c) - At(a), _normal[g])));
            var group = _groups[_group[f]];
            var limit = MathF.Max(_options.Bent, off <= Rounding ? RoundingBend : 0f);
            // Faces that are lit flat show their bend: half of it at least.
            var most = MathF.Max(limit, _mesh.DrawnSmooth(group, x) ? MeshQuadOptions.Bend : 2f * MeshQuadOptions.Shade);
            var eased = bend > most && off <= 2f * _options.Flat;
            if (bend > most && !eased) { No(bend > MathF.Max(limit, MeshQuadOptions.Bend) ? MeshQuadLeft.Bent : MeshQuadLeft.Shows); return; }
            if (MeshFile.FaceSmooth(group, x) && Vector3.Dot(_normal[f], _normal[g]) < MeshNormals.MinDot((x.Smooth ?? group.Smooth) == true ? _whole.GroupMarkedSmoothAngle(group) : _whole.GroupSmoothAngle(group))) { No(MeshQuadLeft.Sharp); return; }

            int[] corners = [a, d, b, c];
            var normal = _normal[f] + _normal[g];
            for (var i = 0; i < 4; i++)
            {
                var (p, before, after) = (At(corners[i]), At(corners[(i + 3) % 4]), At(corners[(i + 1) % 4]));
                var angle = Degrees(before - p, after - p);
                if (Vector3.Dot(Vector3.Cross(p - before, after - p), normal) <= 0f || angle is < LeastCorner or > MostCorner) { No(MeshQuadLeft.Shape); return; }
            }
            if (MeshImporter.Bent(_mesh.Vertices, corners, Vector3.Normalize(MeshNormals.Newell(_mesh.Vertices, corners)), out _, out _)) { No(MeshQuadLeft.Bent); return; }
            if (Folds(corners, bend)) { No(MeshQuadLeft.Folds); return; }
            _of[f].Add(_pairs.Count);
            _of[g].Add(_pairs.Count);
            // Begun where the first triangle did, when that is an end of the edge that goes: the file changes least.
            _pairs.Add(new Pair(Math.Min(f, g), Math.Max(f, g), _faces[Math.Min(f, g)].Vertices[0] == b ? [b, c, a, d] : corners, bend) { Eased = eased });
        }

        // Along the edge between them they are one colour: the corners they share have one tone.
        private static bool SameTones(MeshFace x, MeshFace y)
        {
            for (var i = 0; i < x.Vertices.Length; i++)
                if (Array.IndexOf(y.Vertices, x.Vertices[i]) is >= 0 and var j && x.CornerTone(i) != y.CornerTone(j)) return false;
            return x.CornerTones != null || y.CornerTones != null || x.Tone == y.Tone;
        }

        private readonly Dictionary<string, int> _bone = [];
        private readonly Dictionary<int, Dictionary<int, float>> _hang = [];

        // Whether the two halves turn against each other when one of the joints they hang on does, about any way.
        private bool Folds(int[] v, float rest)
        {
            if (_bones.Count == 0 || _mesh.Weights.Count == 0) return false;
            if (_bone.Count == 0) for (var b = 0; b < _bones.Count; b++) _bone[_bones[b].Name] = b;
            var hang = Array.ConvertAll(v, Hang);
            Span<Vector3> p = stackalloc Vector3[4];
            foreach (var b in hang.SelectMany(h => h.Keys).Distinct())
            {
                float low = 1f, high = 0f;
                foreach (var h in hang) (low, high) = (MathF.Min(low, h.GetValueOrDefault(b)), MathF.Max(high, h.GetValueOrDefault(b)));
                if (high - low < 0.02f) continue;
                for (var axis = 0; axis < 3; axis++)
                {
                    var turn = Quaternion.CreateFromAxisAngle(axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ, Turn);
                    for (var i = 0; i < 4; i++) p[i] = Vector3.Lerp(At(v[i]), _bones[b].Head + Vector3.Transform(At(v[i]) - _bones[b].Head, turn), hang[i].GetValueOrDefault(b));
                    if (Degrees(Vector3.Cross(p[1] - p[0], p[2] - p[0]), Vector3.Cross(p[2] - p[0], p[3] - p[0])) - rest > MeshQuadOptions.Fold) return true;
                }
            }
            return false;
        }

        // How much of a vertex goes with each joint: its own weight and those of what hangs on it.
        private Dictionary<int, float> Hang(int v)
        {
            if (_hang.TryGetValue(v, out var known)) return known;
            var hang = new Dictionary<int, float>();
            foreach (var w in _mesh.WeightsOf(v) ?? [])
                for (var (b, guard) = (_bone.GetValueOrDefault(w.Bone, -1), 0); b >= 0 && guard < 256; guard++)
                {
                    hang[b] = hang.GetValueOrDefault(b) + w.Weight;
                    b = _bones[b].Parent is { } parent ? _bone.GetValueOrDefault(parent, -1) : -1;
                }
            return _hang[v] = hang;
        }

        public static float Degrees(Vector3 a, Vector3 b) => MathF.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b)) * (180f / MathF.PI);

        // ---- left and right ----

        private void FindTwins()
        {
            var where = Across(_mesh);
            var byCorner = new Dictionary<int, List<int>>();
            for (var q = 0; q < _pairs.Count; q++)
                foreach (var v in _pairs[q].Corners)
                {
                    if (!byCorner.TryGetValue(v, out var its)) byCorner[v] = its = [];
                    its.Add(q);
                }
            for (var q = 0; q < _pairs.Count; q++)
            {
                if (_pairs[q].Twin >= 0) continue;
                var twin = where[_pairs[q].Corners[0]].SelectMany(v => byCorner.GetValueOrDefault(v, [])).Distinct()
                    .Where(o => (_pairs[o].Twin < 0 || o == q) && _pairs[q].Corners.All(v => where[v].Exists(t => Array.IndexOf(_pairs[o].Corners, t) >= 0))).DefaultIfEmpty(-1).First();
                if (twin < 0)
                {
                    // Two triangles that may not be joined over there: joined here alone, neither side's faces would find their like.
                    _pairs[q].Barred = _pairs[q].Corners.SelectMany(v => where[v]).SelectMany(v => _at.GetValueOrDefault(v, [])).Distinct()
                        .Count(f => _free[f] && Array.TrueForAll(_faces[f].Vertices, t => Array.Exists(_pairs[q].Corners, v => where[v].Contains(t)))) >= 2;
                    continue;
                }
                (_pairs[q].Twin, _pairs[twin].Twin) = (twin, q);
                if (twin != q && (_pairs[q].F == _pairs[twin].F || _pairs[q].F == _pairs[twin].G || _pairs[q].G == _pairs[twin].F || _pairs[q].G == _pairs[twin].G))
                    _pairs[q].Barred = _pairs[twin].Barred = true;
            }
        }

        // ---- the flow ----

        private void Flow()
        {
            var n = _faces.Length;
            _right = new Vector3[n];
            var votes = new Complex[n];
            for (var f = 0; f < n; f++)
            {
                if (!_usable[f]) continue;
                var v = _faces[f].Vertices;
                _right[f] = Vector3.Normalize(At(v[1]) - At(v[0]) is var e && e.LengthSquared() > 1e-16f ? e - _normal[f] * Vector3.Dot(e, _normal[f]) : Vector3.Cross(_normal[f], MathF.Abs(_normal[f].X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
                var around = 0f;
                for (var k = 0; k < v.Length; k++) around += Vector3.Distance(At(v[k]), At(v[(k + 1) % v.Length]));
                for (var k = 0; k < v.Length; k++)
                {
                    var (a, b) = (v[k], v[(k + 1) % v.Length]);
                    var its = _edges[MeshTopology.Key(a, b)];
                    var other = its.Count == 2 ? its[0] == f ? its[1] : its[0] : -1;
                    var weight = other < 0 || !_usable[other] ? 2f
                        : MathF.Max(_fixed[f] ? 3f : 0f, MathF.Max(_sharp.Contains(MeshTopology.Key(a, b)) || _group[f] != _group[other] || _faces[f].Gradient != _faces[other].Gradient || _faces[f].Plane != _faces[other].Plane ? 2f : 0f,
                            MathF.Min(Degrees(_normal[f], _normal[other]) / 30f, 1f) * 1.5f));
                    votes[f] += Way(f, At(b) - At(a)) * (weight * Vector3.Distance(At(a), At(b)) / around);
                    // A corner near a right angle is a grid's, its two sides run along the rows.
                    var (to, from) = (At(b) - At(a), At(v[(k + v.Length - 1) % v.Length]) - At(a));
                    var square = 1f - MathF.Abs(Degrees(to, from) - 90f) / 25f;
                    if (square > 0f) votes[f] += (Way(f, to) + Way(f, from)) * (0.35f * square);
                }
                if (BoneWay(f) is var bone && bone != Vector3.Zero)
                    votes[f] += Way(f, bone) * (0.5f * (bone - _normal[f] * Vector3.Dot(bone, _normal[f])).LengthSquared());
            }
            _flow = (Complex[])votes.Clone();
            var links = _edges.Where(e => e.Value.Count == 2 && _usable[e.Value[0]] && _usable[e.Value[1]] && e.Value[0] != e.Value[1]).OrderBy(e => e.Key).Select(e =>
            {
                var (f, g, way) = (e.Value[0], e.Value[1], At(e.Key.Item2) - At(e.Key.Item1));
                var share = _normal[f] is var x && Vector3.Dot(x, _normal[g]) is var dot && dot > 0.5f ? 1f : 0.25f;
                return (f, g, Turn: Way(g, way) * Complex.Conjugate(Way(f, way)), share);
            }).ToArray();
            for (var pass = 0; pass < 40; pass++)
            {
                var next = (Complex[])votes.Clone();
                foreach (var (f, g, turn, share) in links)
                {
                    next[g] += _flow[f] * turn * share;
                    next[f] += _flow[g] * Complex.Conjugate(turn) * share;
                }
                for (var f = 0; f < n; f++) _flow[f] = next[f].Magnitude is > 1.0 and var size ? next[f] / size : next[f];
            }
        }

        // A direction on a face as a number that is the same for all four ways of a cross.
        private Complex Way(int f, Vector3 way)
        {
            var up = Vector3.Cross(_normal[f], _right[f]);
            var (x, y) = ((double)Vector3.Dot(way, _right[f]), (double)Vector3.Dot(way, up));
            if (x * x + y * y < 1e-16) return Complex.Zero;
            return Complex.FromPolarCoordinates(1.0, 4.0 * Math.Atan2(y, x));
        }

        private Vector3 BoneWay(int f)
        {
            if (_bones.Count == 0 || _mesh.Weights.Count == 0) return Vector3.Zero;
            if (_bone.Count == 0) for (var b = 0; b < _bones.Count; b++) _bone[_bones[b].Name] = b;
            var best = (Weight: 0f, Bone: -1);
            foreach (var w in _mesh.WeightsOf(_faces[f].Vertices[0]) ?? [])
                if (w.Weight > best.Weight && _bone.TryGetValue(w.Bone, out var b)) best = (w.Weight, b);
            if (best.Bone < 0) return Vector3.Zero;
            var bone = _bones[best.Bone];
            return Vector3.Transform(Vector3.UnitY, bone.RestRotation ?? MeshImporter.SocketRotation(bone.Rotation));
        }

        // ---- what a pair is worth ----

        private float WorthOf(Pair pair)
        {
            var v = pair.Corners;
            var normal = Vector3.Normalize(_normal[pair.F] + _normal[pair.G]);
            float along = 0f, length = 0f, square = 0f;
            for (var i = 0; i < 4; i++)
            {
                var (p, after, before) = (At(v[i]), At(v[(i + 1) % 4]), At(v[(i + 3) % 4]));
                // The side is one of the triangle's that has both ends.
                var f = Array.IndexOf(_faces[pair.F].Vertices, v[i]) >= 0 && Array.IndexOf(_faces[pair.F].Vertices, v[(i + 1) % 4]) >= 0 ? pair.F : pair.G;
                var size = Vector3.Distance(p, after);
                along += (float)(Way(f, after - p) * Complex.Conjugate(_flow[f])).Real * size;
                length += size;
                square = MathF.Max(square, MathF.Abs(Degrees(before - p, after - p) - 90f));
            }
            return Base + Along * along / length + Square * (1f - square / 45f) - 0.1f * pair.Bend / MeshQuadOptions.Bend;
        }

        // How straight a quad runs on over a side into another: 1 where their sides are one line, below 0 where they are a corner.
        private float Straight(int[] q, int[] r, int a, int b)
        {
            return Row * (At(a) == At(b) ? 0f : (On(a, b) + On(b, a)) * 0.5f);
            float On(int v, int along) => MathF.Max(1f - MathF.Abs(Corner(q, v) + Corner(r, v) - 180f) / 45f, -1f);
        }

        private float Corner(int[] q, int v)
        {
            var i = Array.IndexOf(q, v);
            return Degrees(At(q[(i + 1) % 4]) - At(v), At(q[(i + 3) % 4]) - At(v));
        }

        // All that running on into the quads there are now is worth to a pair.
        private float Rows(int p)
        {
            var pair = _pairs[p];
            var sum = 0f;
            for (var i = 0; i < 4; i++)
            {
                var (a, b) = (pair.Corners[i], pair.Corners[(i + 1) % 4]);
                var its = _edges[MeshTopology.Key(a, b)];
                if (its.Count != 2) continue;
                var other = its[0] == pair.F || its[0] == pair.G ? its[1] : its[0];
                if (_fixed[other]) sum += Straight(pair.Corners, _faces[other].Vertices, a, b);
                else if (_quad[other] is >= 0 and var o && o != p) sum += Straight(pair.Corners, _pairs[o].Corners, a, b);
            }
            return sum;
        }

        // ---- which of them ----

        private bool Taken(int p) => _quad[_pairs[p].F] == p;
        private void Set(int p, bool on) => _quad[_pairs[p].F] = _quad[_pairs[p].G] = on ? p : -1;
        private int[] Both(int p) => _pairs[p].Twin is >= 0 and var t && t != p ? [p, t] : [p];

        // Takes a pair and its mirror image out or puts them in: what the whole is worth more by it.
        private float Put(int p, bool on, List<(int, bool)>? log)
        {
            var sum = 0f;
            foreach (var q in Both(p))
            {
                if (Taken(q) == on) continue;
                if (on) { Set(q, true); sum += _pairs[q].Worth + Rows(q); }
                else { sum -= _pairs[q].Worth + Rows(q); Set(q, false); }
                log?.Add((q, on));
            }
            return sum;
        }

        private bool Free(int p)
        {
            if (_pairs[p].Barred) return false;
            foreach (var q in Both(p)) if (_quad[_pairs[q].F] >= 0 || _quad[_pairs[q].G] >= 0) return false;
            return true;
        }

        private void Grow()
        {
            var next = new PriorityQueue<int, (float, int)>();
            void Ask(int p) { if (Free(p)) next.Enqueue(p, (-(_pairs[p].Worth + Rows(p)), p)); }
            for (var p = 0; p < _pairs.Count; p++) Ask(p);
            while (next.TryDequeue(out var p, out var told))
            {
                if (!Free(p)) continue;
                var now = -(_pairs[p].Worth + Rows(p));
                if (now > told.Item1 + 1e-5f) { next.Enqueue(p, (now, p)); continue; }
                if (now >= 0f) continue;
                Put(p, true, null);
                foreach (var q in Both(p))
                    foreach (var o in Around(q)) Ask(o);
            }
        }

        // The pairs that would run on from this one.
        private IEnumerable<int> Around(int p)
        {
            for (var i = 0; i < 4; i++)
                foreach (var f in _edges[MeshTopology.Key(_pairs[p].Corners[i], _pairs[p].Corners[(i + 1) % 4])])
                    if (_quad[f] < 0) foreach (var o in _of[f]) yield return o;
        }

        private SortedSet<int> _again = [];                 // pairs that may be worth taking now

        // A pair came or went: those that share a triangle with it or lie beside it.
        private void Stir(int p)
        {
            for (var i = 0; i < 4; i++)
                foreach (var f in _edges[MeshTopology.Key(_pairs[p].Corners[i], _pairs[p].Corners[(i + 1) % 4])]) _again.UnionWith(_of[f]);
        }

        private void Better()
        {
            const int Passes = 12, Far = 24;
            var log = new List<(int, bool)>();
            var tried = new HashSet<int>();
            // Again only where something changed.
            if (_again.Count == 0) for (var p = 0; p < _pairs.Count; p++) _again.Add(p);
            for (var pass = 0; pass < Passes && _again.Count > 0; pass++)
            {
                var now = _again;
                _again = [];
                foreach (var p in now)
                {
                    if (Taken(p) || Both(p).Any(q => _pairs[q].Barred)) continue;
                    log.Clear();
                    tried.Clear();
                    var (gain, best, kept) = (0f, 1e-4f, 0);
                    for (var (at, step) = (p, 0); at >= 0 && step < Far; step++)
                    {
                        tried.Add(at);
                        // In place of those it lies on; each leaves a triangle over.
                        var over = new List<int>();
                        foreach (var q in Both(at))
                            foreach (var f in (int[])[_pairs[q].F, _pairs[q].G])
                                if (_quad[f] is >= 0 and var o)
                                {
                                    gain += Put(o, false, log);
                                    foreach (var t in Both(o)) over.AddRange([_pairs[t].F, _pairs[t].G]);
                                }
                        gain += Put(at, true, log);
                        // Those over find another free one, or the chain goes on over the best neighbour.
                        var (go, most) = (-1, float.MinValue);
                        foreach (var f in over.Distinct())
                        {
                            if (_quad[f] >= 0) continue;
                            var (take, worth) = (-1, 0f);
                            foreach (var o in _of[f])
                            {
                                if (tried.Contains(o) || _pairs[o].Barred) continue;
                                if (Free(o)) { if (_pairs[o].Worth + Rows(o) is var w && w > worth) (take, worth) = (o, w); }
                                else if (_pairs[o].Worth + Rows(o) - Losing(o) is var l && l > most) (go, most) = (o, l);
                            }
                            if (take >= 0) gain += Put(take, true, log);
                        }
                        if (gain > best) (best, kept) = (gain, log.Count);
                        at = go;
                    }
                    for (var i = log.Count - 1; i >= kept; i--) Set(log[i].Item1, !log[i].Item2);
                    for (var i = 0; i < kept; i++) Stir(log[i].Item1);
                }
            }
        }

        private float Losing(int p)
        {
            var sum = 0f;
            foreach (var f in (int[])[_pairs[p].F, _pairs[p].G]) if (_quad[f] is >= 0 and var o) sum += _pairs[o].Worth + Rows(o);
            return sum;
        }
    }
}
