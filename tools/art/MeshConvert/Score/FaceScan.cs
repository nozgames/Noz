//
//  `rig faces`: the health of the posed faces, ranked by what a player sees of them. Every triangle
//  the importer draws (DrawnSurface.Triangles), in every clip frame (the clips as the game plays
//  them, Score/ScoreClips.cs), on the dressed character (Score/ScoreTarget.cs: a body is judged in
//  the kit that wears it), against itself at rest:
//
//    inverted    inside out: its normal against the normal the bone carrying it gives its rest
//                normal (the face turned over by the pose)
//    folded      folded onto its neighbour: an edge whose two faces face away from each other past
//                FoldDegrees where at rest they were within FoldRest
//    creased     an edge whose fold turned CreaseDegrees from its fold at rest and stands past
//                CreaseAt, valley or ridge (a notch, a shelf, a spike in the outline)
//    caved       sunk: its corners inside where a volume-keeping skin (dual quaternion blending of
//                the same bones and weights) puts them, by CaveRatio of their distance from their
//                bone (a twist wrung into a candy wrapper, a joint caving in)
//    collapsed   its area under CollapseShare of its area at rest (crushed flat or to a line)
//    stretched   an edge over StretchRatio times its rest length (torn open)
//    sliver      fair at rest (quality over SliverRest) and a needle posed (under SliverQuality)
//
//  A triangle thinner at rest than NormalQuality has no normal worth reading: never inverted,
//  folded or creased. Bad triangles of one kind are joined into patches per clip (over the
//  surface, one part: a body part or a worn item), each read at its worst frame and counted by what
//  a player sees of the triangles bad at that frame: each one's own posed area (a crushed one shows
//  little), or for a fold or a crease its edge's length as a band CreaseBand wide, at the drawn
//  size, times the share of views from outside (Views: round the figure a little above level, and
//  from above) in which it faces the eye (as its rest normal carried by its bone faces) and nothing
//  of the body or its items is in the way. A valley fold, a crease or a cave on the inside of a
//  bending joint (the side the child bone swung to) is what skin does there: InsideWeight of it
//  counts. Score: that seen area x (0.25 + 0.75 x the share of its clip's frames that show it).
//  Patches of the same place (one part, near at rest; any kind, any clip) are one row, the others
//  named under it. Each row: kind, part, clip:frame, triangles, area seen, frames, the vertices (the
//  .mesh's indices) and a close-up command; `--probe` says why a place is or isn't found.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public static class FaceLimits
{
    public const float CollapseShare = 0.2f;
    public const float SliverQuality = 0.08f, SliverRest = 0.25f;
    public const float NormalQuality = 0.05f;
    public const float FoldDegrees = 120, FoldRest = 60;
    public const float CaveRatio = 0.4f;
    public const float StretchRatio = 2.5f;
    public const float InsideWeight = 0.3f;
    public const float CreaseDegrees = 60, CreaseAt = 75;
    public const float CreaseBand = 0.03f;      // of the height: how wide a fold's crease reads, beside its length
    public const float SeenFail = 60, SeenWarn = 20;   // a patch's score (cm2 seen at the drawn size x frames) to fail / warn
}

public sealed class FacePatch
{
    public string Kind = "";                // inverted | folded | caved | collapsed | stretched | sliver
    public string Part = "";
    public List<int> Tris = [];
    public int FrameCount;                  // frames that show any of it
    public string Where = "";               // its worst frame
    public float Worst;                     // the worst value (degrees, ratio, area share, quality)
    public float AreaCm2;                   // its bad triangles' own area at the drawn size, at the worst frame
    public float SeenCm2;                   // of it, what the views see (inside a bend at InsideWeight)
    public float SeenShare => AreaCm2 > 0 ? SeenCm2 / AreaCm2 : 0;
    public float InsideShare;               // of its area, the share on the inside of a bend
    public bool Seen => SeenShare >= 0.1f;
    public float Score;
    public string Level = "pass";
    public int[] Vertices = [];             // .mesh vertex indices
    public Fault? Spot;
    public List<string> Also = [];          // lesser patches of the same place: "kind clip:frame"
}

public sealed class FaceReport
{
    public List<FacePatch> Patches = [];
    public int Tris, Frames, Clips;
    public float Scale = 1;
    public Dictionary<string, int> Faces = [];  // kind -> triangles found in any frame
    public double Seconds;
    public int Fails => Patches.Count(p => p.Level == "fail");
    public int Warns => Patches.Count(p => p.Level == "warn");
}

public static class FaceScan
{
    private static readonly string[] Kinds = ["inverted", "folded", "creased", "caved", "collapsed", "stretched", "sliver"];
    private const int Inverted = 0, Folded = 1, Creased = 2, Caved = 3, Collapsed = 4, Stretched = 5, Sliver = 6;

    // Two neighbours sharing the edge U-V: Far1 is T1's corner off it; Rest the signed fold at rest.
    private readonly record struct Pair(int T0, int T1, int U, int V, int Far1, float Rest);

    // The fold between two neighbours in degrees, signed: + a valley (the other rises in front of
    // the first), - a ridge.
    private static float Signed(Vector3 n0, Vector3 n1, Vector3 far, Vector3 u)
    {
        var theta = MathF.Acos(Math.Clamp(Vector3.Dot(n0, n1), -1f, 1f)) * 180 / MathF.PI;
        return Vector3.Dot(n0, far - u) > 0 ? theta : -theta;
    }

    // What an edge is posed: Folded (past FoldDegrees from within FoldRest at rest), Creased (turned
    // CreaseDegrees from its rest and standing past CreaseAt), or -1; and the value.
    private static (int Kind, float Value) EdgeKind(float posed, float rest)
    {
        var theta = MathF.Abs(posed);
        if (theta >= FaceLimits.FoldDegrees && MathF.Abs(rest) <= FaceLimits.FoldRest) return (Folded, theta);
        var turn = MathF.Abs(posed - rest);
        if (turn >= FaceLimits.CreaseDegrees && theta >= FaceLimits.CreaseAt && theta < FaceLimits.FoldDegrees) return (Creased, turn);
        return (-1, 0);
    }

    private static float Quality(Vector3 a, Vector3 b, Vector3 c)
    {
        var area = Vector3.Cross(b - a, c - a).Length() * 0.5f;
        var sum = (b - a).LengthSquared() + (c - b).LengthSquared() + (a - c).LengthSquared();
        return sum > 0 ? 4 * MathF.Sqrt(3) * area / sum : 0;
    }

    // The views a player has of a figure: around it at eye height (a little above level), and from
    // above; each the direction from the figure toward the eye.
    public static readonly Vector3[] Views = MakeViews();

    private static Vector3[] MakeViews()
    {
        var views = new List<Vector3>();
        foreach (var (count, elevation) in new[] { (12, 10f), (6, 40f) })
            for (var k = 0; k < count; k++)
            {
                var yaw = (k + (elevation > 20 ? 0.5f : 0)) * 2 * MathF.PI / count;
                var e = elevation * MathF.PI / 180;
                views.Add(new Vector3(MathF.Cos(e) * MathF.Sin(yaw), MathF.Sin(e), MathF.Cos(e) * MathF.Cos(yaw)));
            }
        return [.. views];
    }

    public static FaceReport Run(Rigged rig, List<ScoreClip> clips, float scale = 1)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var mesh = rig.Mesh;
        var (triList, _) = DrawnSurface.Triangles(mesh, rig.File.Faces);
        var tris = triList.ToArray();
        var n = tris.Length;
        var report = new FaceReport { Tris = n, Clips = clips.Count, Frames = clips.Sum(c => c.Play.Frames), Scale = scale };
        var h = mesh.H;
        var vertexCount = mesh.P.Length;

        // At rest: area, quality, normal, edge lengths, the bone carrying the face (most weight
        // over its corners), the neighbour pairs (each with the corner across the shared edge).
        var restArea = new float[n];
        var restQuality = new float[n];
        var restNormal = new Vector3[n];
        var restEdge = new float[n * 3];
        var carrier = new int[n];
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = tris[t];
            var cross = Vector3.Cross(mesh.P[b] - mesh.P[a], mesh.P[c] - mesh.P[a]);
            restArea[t] = cross.Length() * 0.5f;
            restNormal[t] = restArea[t] > 0 ? Vector3.Normalize(cross) : Vector3.Zero;
            restQuality[t] = Quality(mesh.P[a], mesh.P[b], mesh.P[c]);
            restEdge[3 * t] = (mesh.P[b] - mesh.P[a]).Length();
            restEdge[3 * t + 1] = (mesh.P[c] - mesh.P[b]).Length();
            restEdge[3 * t + 2] = (mesh.P[a] - mesh.P[c]).Length();
            var weight = new Dictionary<int, float>();
            foreach (var v in (int[])[a, b, c])
                foreach (var (bone, w) in rig.W[v]) weight[bone] = weight.GetValueOrDefault(bone) + w;
            carrier[t] = weight.Count > 0 ? weight.MaxBy(kv => kv.Value).Key : -1;
        }
        var readable = new bool[n];
        for (var t = 0; t < n; t++) readable[t] = restQuality[t] >= FaceLimits.NormalQuality && restArea[t] > 1e-12f;
        var pairs = new List<Pair>();
        {
            var byEdge = new Dictionary<(int, int), int>();
            for (var t = 0; t < n; t++)
            {
                var (a, b, c) = tris[t];
                foreach (var (u, v, w) in new[] { (a, b, c), (b, c, a), (c, a, b) })
                {
                    var key = u < v ? (u, v) : (v, u);
                    if (byEdge.Remove(key, out var other))
                    {
                        if (readable[t] && readable[other])
                            pairs.Add(new Pair(other, t, u, v, w, Signed(restNormal[other], restNormal[t], mesh.P[w], mesh.P[u])));
                    }
                    else byEdge[key] = t;
                }
            }
        }
        // Each vertex's distance from its main bone (the cave's measure), at least 1% of the height.
        var thickness = new float[vertexCount];
        for (var v = 0; v < vertexCount; v++)
        {
            var bone = rig.W[v].Length > 0 ? rig.W[v][0].Bone : -1;
            thickness[v] = MathF.Max(0.01f * h, bone >= 0 ? DistanceToSegment(mesh.P[v], rig.Head[bone], rig.Tail[bone]) : 0.05f * h);
        }

        // Per triangle and kind: frames found and the worst.
        var kinds = Kinds.Length;
        // Per clip, so a place is read in the clip that shows it: frames found, the worst and its frame.
        var clipFound = new int[clips.Count][];
        var clipWorst = new float[clips.Count][];
        var clipAt = new int[clips.Count][];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        var shape = new Shape(rig, tris, restArea, restQuality, restNormal, restEdge, carrier, readable, pairs, thickness);
        Parallel.For(0, clips.Count, options, ci =>
        {
            var play = clips[ci].Play;
            var localFound = new int[n * kinds];
            var localWorst = new float[n * kinds];
            var localAt = new int[n * kinds];
            Array.Fill(localWorst, float.NaN);
            var bad = new float[n * kinds];
            var scratch = new Scratch(n, vertexCount, rig.Bones.Count);
            for (var f = 0; f < play.Frames; f++)
            {
                shape.Evaluate(play.Skin(f), bad, scratch);
                for (var i = 0; i < bad.Length; i++)
                {
                    var value = bad[i];
                    if (float.IsNaN(value)) continue;
                    localFound[i]++;
                    var lower = i % kinds is Collapsed or Sliver;
                    if (float.IsNaN(localWorst[i]) || (lower ? value < localWorst[i] : value > localWorst[i])) { localWorst[i] = value; localAt[i] = f; }
                }
            }
            clipFound[ci] = localFound;
            clipWorst[ci] = localWorst;
            clipAt[ci] = localAt;
        });
        for (var k = 0; k < kinds; k++) report.Faces[Kinds[k]] = Enumerable.Range(0, n).Count(t => clipFound.Any(found => found[t * kinds + k] > 0));

        // The source vertex of each welded one, and which part a source vertex is (a worn item's by
        // its file, else the body part of the bone carrying the triangle).
        var first = new int[vertexCount];
        Array.Fill(first, -1);
        for (var s = mesh.Weld.Length - 1; s >= 0; s--) first[mesh.Weld[s]] = s;
        var items = ItemRanges(rig);
        var partOf = new string[n];
        for (var t = 0; t < n; t++)
        {
            var source = first[tris[t].A];
            var item = items.LastOrDefault(r => source >= r.Start);
            partOf[t] = item.Name ?? (carrier[t] >= 0 ? PoseTest.Segment(rig, carrier[t]) : "?");
        }
        // Each triangle's neighbours across its edges: the other triangle, the edge, the other's far corner.
        var pairsOf = new Dictionary<int, List<Pair>>();
        foreach (var pair in pairs)
        {
            (pairsOf.TryGetValue(pair.T0, out var l0) ? l0 : pairsOf[pair.T0] = []).Add(pair);
            (pairsOf.TryGetValue(pair.T1, out var l1) ? l1 : pairsOf[pair.T1] = []).Add(pair);
        }

        // Patches: per kind, triangles found joined over shared vertices, one part.
        var trisOf = new List<int>[vertexCount];
        for (var v = 0; v < trisOf.Length; v++) trisOf[v] = [];
        for (var t = 0; t < n; t++) { trisOf[tris[t].A].Add(t); trisOf[tris[t].B].Add(t); trisOf[tris[t].C].Add(t); }
        var moved = new Dictionary<(int, int), (RigMesh Body, float[] Bad)>();
        var readScratch = new Scratch(n, vertexCount, rig.Bones.Count);
        var scale2 = scale * scale * 1e4f;
        for (var ci = 0; ci < clips.Count; ci++)
        for (var k = 0; k < kinds; k++)
        {
            var found = clipFound[ci];
            var worst = clipWorst[ci];
            var taken = new bool[n];
            for (var start = 0; start < n; start++)
            {
                if (taken[start] || found[start * kinds + k] == 0) continue;
                var patch = new FacePatch { Kind = Kinds[k], Part = partOf[start] };
                var queue = new Queue<int>([start]);
                taken[start] = true;
                while (queue.Count > 0)
                {
                    var t = queue.Dequeue();
                    patch.Tris.Add(t);
                    var (a, b, c) = tris[t];
                    foreach (var v in (int[])[a, b, c])
                        foreach (var u in trisOf[v])
                            if (!taken[u] && found[u * kinds + k] > 0 && partOf[u] == patch.Part) { taken[u] = true; queue.Enqueue(u); }
                }
                var lower = k is Collapsed or Sliver;
                var lead = patch.Tris.OrderBy(t => lower ? worst[t * kinds + k] : -worst[t * kinds + k]).First();
                patch.Worst = worst[lead * kinds + k];
                var (clip, frame) = (ci, clipAt[ci][lead * kinds + k]);
                patch.Where = $"{clips[clip].Name}:{frame}";
                var frames = patch.Tris.Max(t => found[t * kinds + k]);
                // Read at the worst frame: each bad triangle's own area and what the views see of it.
                var play = clips[clip].Play;
                var posed = play.Skin(frame);
                if (!moved.TryGetValue((clip, frame), out var read))
                {
                    var flags = new float[n * kinds];
                    shape.Evaluate(posed, flags, readScratch);
                    moved[(clip, frame)] = read = (mesh.Moved(posed.P), flags);
                }
                var body = read.Body;
                Vector3 Carried(int t) => carrier[t] >= 0 ? Vector3.Normalize(Vector3.TransformNormal(restNormal[t], posed.Move[carrier[t]])) : Vector3.Zero;
                float area = 0, seen = 0, inside = 0;
                var byView = new float[Views.Length];
                var verts = new HashSet<int>();
                foreach (var t in patch.Tris)
                {
                    var (a, b, c) = tris[t];
                    verts.Add(a); verts.Add(b); verts.Add(c);
                    if (float.IsNaN(read.Bad[t * kinds + k])) continue;     // fine at this frame
                    var cross = Vector3.Cross(posed.P[b] - posed.P[a], posed.P[c] - posed.P[a]);
                    if (k is Folded or Creased)
                    {
                        // A fold is seen as its crease: each such edge's length, as a band CreaseBand wide.
                        foreach (var pair in pairsOf.GetValueOrDefault(t) ?? [])
                        {
                            var n0 = TriCross(tris[pair.T0], posed.P);
                            var n1 = TriCross(tris[pair.T1], posed.P);
                            if (n0.LengthSquared() < 1e-20f || n1.LengthSquared() < 1e-20f) continue;
                            var signed = Signed(Vector3.Normalize(n0), Vector3.Normalize(n1), posed.P[pair.Far1], posed.P[pair.U]);
                            if (EdgeKind(signed, pair.Rest).Kind != k) continue;
                            var (u, v) = (pair.U, pair.V);
                            var band = (posed.P[u] - posed.P[v]).Length() * FaceLimits.CreaseBand * h;
                            area += band;
                            var valley = signed > 0;
                            var bendFold = valley && InsideBend(rig, posed, tris[t], posed.P);
                            var weightFold = bendFold ? FaceLimits.InsideWeight : 1;
                            if (bendFold) inside += band;
                            // Facing as the surface there should (the rest normals carried by their bones): a fold's own normals cancel.
                            var facing = Carried(pair.T0) + Carried(pair.T1);
                            seen += band * SeenEdge(body, posed.P[u], posed.P[v], facing, h, byView, band * weightFold) * weightFold;
                        }
                        continue;
                    }
                    var own = cross.Length() * 0.5f;      // what is drawn of it (a crushed face: what is left)
                    area += own;
                    var bend = k is Caved && InsideBend(rig, posed, tris[t], posed.P);
                    var weight = bend ? FaceLimits.InsideWeight : 1;
                    if (bend) inside += own;
                    seen += own * Visible(body, posed.P, tris[t], cross, k is Inverted or Collapsed, h, byView, own * weight) * weight;
                }
                patch.AreaCm2 = area * scale2;
                patch.SeenCm2 = seen * scale2;
                patch.InsideShare = area > 0 ? inside / area : 0;
                var share = frames / (float)Math.Max(1, play.Frames);     // the share of its clip's frames
                patch.Score = patch.SeenCm2 * (0.25f + 0.75f * share);
                patch.FrameCount = frames;
                patch.Level = patch.Score >= FaceLimits.SeenFail ? "fail" : patch.Score >= FaceLimits.SeenWarn ? "warn" : "pass";
                patch.Vertices = [.. verts.Select(v => first[v]).Where(v => v >= 0).OrderBy(v => v)];
                var edges = new List<(int, int)>();
                foreach (var t in patch.Tris) { var (a, b, c) = tris[t]; edges.Add((a, b)); edges.Add((b, c)); edges.Add((c, a)); }
                var centre = Vector3.Zero;
                var rest = Vector3.Zero;
                foreach (var v in verts) { centre += posed.P[v]; rest += mesh.P[v]; }
                centre /= verts.Count;
                rest /= verts.Count;
                patch.Spot = new Fault
                {
                    Level = patch.Level, Kind = patch.Kind, Joint = patch.Part, Where = patch.Where, Value = patch.Worst, At = centre, Rest = rest,
                    Radius = MathF.Max(0.02f * h, verts.Max(v => (posed.P[v] - centre).Length()) * 1.2f), Posed = posed, Edges = edges, Blame = "clip",
                    Text = $"{patch.Kind} {patch.Part}",
                };
                // Looked at from the view that sees most of it, with what is round it.
                var bestView = byView.Max() > 0 ? Views[Array.IndexOf(byView, byView.Max())] : Vector3.UnitZ;
                patch.Spot.View = new View
                {
                    Name = FormattableString.Invariant($"at:{centre.X:0.####},{centre.Y:0.####},{centre.Z:0.####}:{bestView.X:0.###},{bestView.Y:0.###},{bestView.Z:0.###}:{0.3f * h:0.###}"),
                    Centre = centre, Radius = 0.3f * h, Back = bestView,
                };
                report.Patches.Add(patch);
            }
        }
        // One row a place: a patch on the part of a higher one and near it at rest (any kind, any
        // clip) joins it; the row names the clips that show the place.
        var kept = new List<FacePatch>();
        foreach (var patch in report.Patches.OrderByDescending(p => p.Score))
        {
            var host = kept.FirstOrDefault(k => k.Part == patch.Part && k.Spot != null && patch.Spot != null
                && (k.Spot.Rest - patch.Spot.Rest).Length() < MathF.Max(0.06f * h, 0.5f * (k.Spot.Radius + patch.Spot.Radius)));
            if (host != null)
            {
                if (patch.Score > 0) host.Also.Add($"{patch.Kind} {patch.Where}");
                continue;
            }
            kept.Add(patch);
        }
        report.Patches = kept;
        report.Seconds = watch.Elapsed.TotalSeconds;
        return report;
    }

    private sealed class Scratch(int tris, int vertices, int bones)
    {
        public readonly Vector3[] Normal = new Vector3[tris];
        public readonly float[] Area = new float[tris];
        public readonly Vector3[] VertexNormal = new Vector3[vertices];
        public readonly float[] Cave = new float[vertices];
        public readonly (Quaternion Q, Quaternion D)[] Dual = new (Quaternion, Quaternion)[bones];
    }

    // The mesh at rest, and the tests of one posed frame: bad[t * kinds + kind] = the value, NaN
    // where the triangle is fine.
    private sealed class Shape(Rigged rig, (int A, int B, int C)[] tris, float[] restArea, float[] restQuality, Vector3[] restNormal, float[] restEdge,
        int[] carrier, bool[] readable, List<Pair> pairs, float[] thickness)
    {

        public void Evaluate(Posed posed, float[] bad, Scratch s)
        {
            var kinds = Kinds.Length;
            Array.Fill(bad, float.NaN);
            var p = posed.P;
            var mesh = rig.Mesh;
            var n = tris.Length;
            Array.Clear(s.VertexNormal);
            for (var t = 0; t < n; t++)
            {
                var (a, b, c) = tris[t];
                var cross = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
                s.Area[t] = cross.Length() * 0.5f;
                s.Normal[t] = s.Area[t] > 0 ? cross / (2 * s.Area[t]) : Vector3.Zero;
                s.VertexNormal[a] += cross; s.VertexNormal[b] += cross; s.VertexNormal[c] += cross;
            }
            // The volume-keeping skin: each bone's move as a dual quaternion, blended by the weights.
            for (var j = 0; j < s.Dual.Length; j++) s.Dual[j] = Dual(posed.Move[j]);
            for (var v = 0; v < p.Length; v++)
            {
                s.Cave[v] = 0;
                var weights = rig.W[v];
                if (weights.Length < 2 || s.VertexNormal[v].LengthSquared() < 1e-20f) continue;
                var q0 = s.Dual[weights[0].Bone].Q;
                Quaternion sq = default, sd = default;
                foreach (var (bone, w) in weights)
                {
                    var (q, d) = s.Dual[bone];
                    var sign = Quaternion.Dot(q, q0) < 0 ? -w : w;
                    sq += q * sign;
                    sd += d * sign;
                }
                var length = sq.Length();
                if (length < 1e-6f) continue;
                sq *= 1 / length;
                sd *= 1 / length;
                var tq = sd * Quaternion.Conjugate(sq);
                var kept = Vector3.Transform(mesh.P[v], sq) + 2 * new Vector3(tq.X, tq.Y, tq.Z);
                s.Cave[v] = Vector3.Dot(kept - p[v], Vector3.Normalize(s.VertexNormal[v])) / thickness[v];
            }
            for (var t = 0; t < n; t++)
            {
                var (a, b, c) = tris[t];
                if (restArea[t] <= 1e-12f) continue;
                var area = s.Area[t];
                var share = area / restArea[t];
                if (share < FaceLimits.CollapseShare) bad[t * kinds + Collapsed] = share;
                var quality = Quality(p[a], p[b], p[c]);
                if (quality < FaceLimits.SliverQuality && share >= FaceLimits.CollapseShare && restQuality[t] >= FaceLimits.SliverRest) bad[t * kinds + Sliver] = quality;
                if (readable[t] && carrier[t] >= 0 && area > 0)
                {
                    var expected = Vector3.TransformNormal(restNormal[t], posed.Move[carrier[t]]);
                    if (Vector3.Dot(s.Normal[t], expected) < -0.2f * expected.Length())
                        bad[t * kinds + Inverted] = MathF.Acos(Math.Clamp(Vector3.Dot(s.Normal[t], Vector3.Normalize(expected)), -1f, 1f)) * 180 / MathF.PI;
                }
                var e0 = (p[b] - p[a]).Length() / MathF.Max(restEdge[3 * t], 1e-9f);
                var e1 = (p[c] - p[b]).Length() / MathF.Max(restEdge[3 * t + 1], 1e-9f);
                var e2 = (p[a] - p[c]).Length() / MathF.Max(restEdge[3 * t + 2], 1e-9f);
                var longest = MathF.Max(e0, MathF.Max(e1, e2));
                if (longest > FaceLimits.StretchRatio) bad[t * kinds + Stretched] = longest;
                var sunk = (s.Cave[a] + s.Cave[b] + s.Cave[c]) / 3;
                if (sunk > FaceLimits.CaveRatio) bad[t * kinds + Caved] = sunk;
            }
            foreach (var pair in pairs)
            {
                if (s.Normal[pair.T0] == Vector3.Zero || s.Normal[pair.T1] == Vector3.Zero) continue;
                var (kind, value) = EdgeKind(Signed(s.Normal[pair.T0], s.Normal[pair.T1], p[pair.Far1], p[pair.U]), pair.Rest);
                if (kind < 0) continue;
                var t = s.Area[pair.T0] <= s.Area[pair.T1] ? pair.T0 : pair.T1;
                var i = t * kinds + kind;
                if (float.IsNaN(bad[i]) || value > bad[i]) bad[i] = value;
            }
        }
    }

    // A bone's move (rest -> posed, row vectors: p' = p R + t) as a unit dual quaternion.
    private static (Quaternion Q, Quaternion D) Dual(Matrix4x4 move)
    {
        if (!Matrix4x4.Decompose(move, out _, out var q, out var t)) { q = Quaternion.Identity; t = move.Translation; }
        q = Quaternion.Normalize(q);
        var d = new Quaternion(t.X, t.Y, t.Z, 0) * q * 0.5f;
        return (q, d);
    }

    private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var len = ab.LengthSquared();
        var s = len > 0 ? Math.Clamp(Vector3.Dot(p - a, ab) / len, 0, 1) : 0;
        return (p - (a + ab * s)).Length();
    }

    // The worn items' first source vertices in a kit (the body's vertices come first).
    private static List<(int Start, string? Name)> ItemRanges(Rigged rig)
    {
        var ranges = new List<(int, string?)>();
        Garment.Worn? worn;
        try { worn = Garment.Worn.Read(rig.Path); }
        catch (Exception e) when (e is InvalidDataException or IOException or NoZ.KdlException) { return ranges; }
        if (worn is not { IsKit: true }) return ranges;
        var start = RigFile.Read(worn.BodyPath).Vertices.Count;
        foreach (var item in worn.Items)
        {
            ranges.Add((start, Path.GetFileNameWithoutExtension(item)));
            start += RigFile.Read(item).Vertices.Count;
        }
        return ranges;
    }

    // Why a place is or isn't found: the edges within `reach` of a point at one frame, sharpest
    // turn first, with their posed and rest folds and what they count as; then the faces' tests.
    public static string Probe(Rigged rig, ScoreClip clip, int frame, Vector3 at, float reach)
    {
        var mesh = rig.Mesh;
        var (triList, _) = DrawnSurface.Triangles(mesh, rig.File.Faces);
        var tris = triList.ToArray();
        var posed = clip.Play.Skin(Math.Clamp(frame, 0, clip.Play.Frames - 1));
        var p = posed.P;
        var sb = new StringBuilder($"probe {clip.Name}:{frame} at ({at.X:0.###} {at.Y:0.###} {at.Z:0.###}) within {reach:0.###} m\n");
        var byEdge = new Dictionary<(int, int), (int T, int Far)>();
        var rows = new List<(float Turn, string Text)>();
        for (var t = 0; t < tris.Length; t++)
        {
            var (a, b, c) = tris[t];
            foreach (var (u, v, w) in new[] { (a, b, c), (b, c, a), (c, a, b) })
            {
                var key = u < v ? (u, v) : (v, u);
                if (!byEdge.Remove(key, out var other)) { byEdge[key] = (t, w); continue; }
                var mid = (p[u] + p[v]) * 0.5f;
                if ((mid - at).Length() > reach) continue;
                var r0 = TriCross(tris[other.T], mesh.P);
                var r1 = TriCross(tris[t], mesh.P);
                var n0 = TriCross(tris[other.T], p);
                var n1 = TriCross(tris[t], p);
                if (r0.LengthSquared() < 1e-20f || r1.LengthSquared() < 1e-20f || n0.LengthSquared() < 1e-20f || n1.LengthSquared() < 1e-20f) continue;
                var rest = Signed(Vector3.Normalize(r0), Vector3.Normalize(r1), mesh.P[w], mesh.P[u]);
                var now = Signed(Vector3.Normalize(n0), Vector3.Normalize(n1), p[w], p[u]);
                var (kind, _) = EdgeKind(now, rest);
                rows.Add((MathF.Abs(now - rest), $"  edge {u}-{v}: {now,7:0.0} deg posed, {rest,7:0.0} at rest (+ valley), {(p[u] - p[v]).Length() * 100,5:0.0} cm{(kind >= 0 ? $"  -> {Kinds[kind]}" : "")}"));
            }
        }
        foreach (var row in rows.OrderByDescending(r => r.Turn).Take(16)) sb.Append(row.Text).Append('\n');
        return sb.ToString();
    }

    private static Vector3 TriCross((int A, int B, int C) tri, Vector3[] p) => Vector3.Cross(p[tri.B] - p[tri.A], p[tri.C] - p[tri.A]);

    // The share of the views that see an edge's middle, a little off the surface along its normal.
    private static float SeenEdge(RigMesh body, Vector3 a, Vector3 b, Vector3 normal, float h, float[]? byView, float area)
    {
        if (normal.LengthSquared() < 1e-12f) return 0;
        normal = Vector3.Normalize(normal);
        var from = (a + b) * 0.5f + normal * 0.006f * h;
        var seen = 0;
        for (var k = 0; k < Views.Length; k++)
        {
            var facing = Vector3.Dot(normal, Views[k]);
            if (facing <= 0.05f) continue;
            if (body.Cast(from, Views[k], 3 * h) != null) continue;
            seen++;
            if (byView != null) byView[k] += area * facing;
        }
        return seen / (float)Views.Length;
    }

    // Is the triangle on the inside of a bending joint: weighted to a bone and its child, on the
    // side the child swung toward (from where its parent carries its rest direction)?
    private static bool InsideBend(Rigged rig, Posed posed, (int A, int B, int C) tri, Vector3[] p)
    {
        var weight = new Dictionary<int, float>();
        foreach (var v in (int[])[tri.A, tri.B, tri.C])
            foreach (var (bone, w) in rig.W[v]) weight[bone] = weight.GetValueOrDefault(bone) + w;
        var best = (Child: -1, Share: 0f);
        foreach (var (bone, w) in weight)
        {
            var parent = rig.Bones[bone].ParentIndex;
            if (parent < 0 || !weight.TryGetValue(parent, out var wp)) continue;
            var share = MathF.Min(w, wp);
            if (share > best.Share) best = (bone, share);
        }
        if (best.Child < 0) return false;
        var child = best.Child;
        var parentBone = rig.Bones[child].ParentIndex;
        var restDir = rig.Tail[child] - rig.Head[child];
        if (restDir.LengthSquared() < 1e-12f) return false;
        var carried = Vector3.Normalize(Vector3.TransformNormal(restDir, posed.Move[parentBone]));
        var now = posed.Tails[child] - posed.Heads[child];
        if (now.LengthSquared() < 1e-12f) return false;
        var swung = Vector3.Normalize(now) - carried;
        if (swung.Length() < 0.35f) return false;       // under 20 degrees: no bend to be inside of
        var middle = (p[tri.A] + p[tri.B] + p[tri.C]) / 3;
        return Vector3.Dot(middle - posed.Heads[child], swung) > 0;
    }

    // The share of the views (Views) that see the triangle: a few points on it, each seen from a
    // view when it faces that way (or is turned over or crushed: a hole shows from any side) and a
    // ray from it toward the eye meets nothing of the body or its items.
    private static float Visible(RigMesh body, Vector3[] p, (int A, int B, int C) tri, Vector3 cross, bool anySide, float h, float[]? byView = null, float area = 0)
    {
        var normal = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
        var middle = (p[tri.A] + p[tri.B] + p[tri.C]) / 3;
        Span<Vector3> points = [middle, (middle + p[tri.A]) * 0.5f, (middle + p[tri.B]) * 0.5f, (middle + p[tri.C]) * 0.5f];
        var count = cross.Length() * 0.5f > 4e-4f * h * h ? 4 : 1;
        var lift = 0.003f * h;
        int seen = 0, tried = 0;
        for (var k = 0; k < Views.Length; k++)
        {
            var view = Views[k];
            var facing = Vector3.Dot(normal, view);
            for (var i = 0; i < count; i++)
            {
                tried++;
                if (!anySide && facing <= 0.05f) continue;
                var from = points[i] + view * lift + normal * (anySide ? 0 : lift * 0.5f);
                if (body.Cast(from, view, 3 * h) != null) continue;
                seen++;
                if (byView != null) byView[k] += area / count * MathF.Max(0.2f, MathF.Abs(facing));
            }
        }
        return tried > 0 ? seen / (float)tried : 0;
    }

    private static string Value(FacePatch p) => p.Kind switch
    {
        "collapsed" => $"{p.Worst * 100:0}% of its area left",
        "sliver" => $"quality {p.Worst:0.000}",
        "inverted" => $"turned {p.Worst:0} deg from its normal",
        "folded" => $"{p.Worst:0} deg between neighbours",
        "creased" => $"an edge turned {p.Worst:0} deg from its rest fold",
        "caved" => $"sunk {p.Worst * 100:0}% of its depth under a volume-keeping skin",
        "stretched" => $"an edge x{p.Worst:0.0}",
        _ => "",
    };

    public static string Table(Rigged rig, FaceReport report, int top = 12)
    {
        var sb = new StringBuilder();
        sb.Append($"faces: {report.Fails} fail, {report.Warns} warn; {report.Patches.Count} patches over {report.Tris} triangles x {report.Frames} frames, {report.Clips} clips, drawn x{report.Scale:0.##} (" +
                  string.Join(", ", report.Faces.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key} {kv.Value}")) + $") ({report.Seconds:0.0} s)\n");
        var shown = report.Patches.Where(p => p.Level != "pass").Take(top).ToList();
        foreach (var p in shown)
        {
            var vertices = p.Vertices.Length <= 8 ? string.Join(" ", p.Vertices) : string.Join(" ", p.Vertices.Take(8)) + $" (+{p.Vertices.Length - 8})";
            sb.Append($"  {p.Level.ToUpperInvariant(),-4} {p.Kind,-9} {p.Part,-14} {p.Where,-18} {p.Tris.Count,3} tris {p.SeenCm2,6:0} of {p.AreaCm2,6:0} cm2 seen{(p.InsideShare > 0.5f ? " (inside a bend)" : "")} {p.FrameCount,4} frames  score {p.Score:0}: {Value(p)}{(p.Also.Count > 0 ? $"; also {string.Join(", ", p.Also.Take(3))}{(p.Also.Count > 3 ? $" (+{p.Also.Count - 3})" : "")}" : "")}; vertices {vertices}\n");
            if (p.Spot != null) sb.Append($"         look: {RigDoctor.ShotCommand(rig, p.Spot)}\n");
        }
        if (shown.Count == 0) sb.Append("  no patch would be seen\n");
        return sb.ToString();
    }

    public static JsonObject Json(FaceReport report, int top = 40) => new()
    {
        ["fails"] = report.Fails, ["warns"] = report.Warns, ["patches"] = report.Patches.Count, ["tris"] = report.Tris, ["frames"] = report.Frames, ["clips"] = report.Clips,
        ["scale"] = report.Scale, ["seconds"] = Math.Round(report.Seconds, 2),
        ["faces"] = new JsonObject(report.Faces.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
        ["limits"] = new JsonObject
        {
            ["collapseShare"] = FaceLimits.CollapseShare, ["sliverQuality"] = FaceLimits.SliverQuality, ["foldDegrees"] = FaceLimits.FoldDegrees, ["creaseDegrees"] = FaceLimits.CreaseDegrees, ["caveRatio"] = FaceLimits.CaveRatio,
            ["stretchRatio"] = FaceLimits.StretchRatio, ["insideWeight"] = FaceLimits.InsideWeight, ["score"] = new JsonArray(FaceLimits.SeenWarn, FaceLimits.SeenFail),
        },
        ["worst"] = new JsonArray([.. report.Patches.Take(top).Select(p => (JsonNode)new JsonObject
        {
            ["level"] = p.Level, ["kind"] = p.Kind, ["part"] = p.Part, ["at"] = p.Where, ["tris"] = p.Tris.Count, ["areaCm2"] = Math.Round(p.AreaCm2, 1), ["seenCm2"] = Math.Round(p.SeenCm2, 1),
            ["inside"] = Math.Round(p.InsideShare, 2), ["frames"] = p.FrameCount, ["score"] = Math.Round(p.Score, 1), ["value"] = Math.Round(p.Worst, 3),
            ["centre"] = p.Spot is { } spot ? new JsonArray(Math.Round(spot.At.X, 3), Math.Round(spot.At.Y, 3), Math.Round(spot.At.Z, 3)) : null,
            ["also"] = new JsonArray([.. p.Also.Select(a => (JsonNode)a)]), ["vertices"] = new JsonArray([.. p.Vertices.Select(v => (JsonNode)v)]),
        })]),
    };
}
