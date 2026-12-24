//
//  `hand check`'s skin rows: what the joints alone can't say, read from the mesh and its weights at
//  each finger joint (a long finger's knuckle, middle and end joint; the thumb's knuckle and end
//  joint), per hand, finger and joint, the worst joint counting and never a hand's average:
//
//    skin.loops     at rest: the rows of vertices the bend has to fold on, all the way round (the
//                   palm side, the back and both sides, each a quarter of the way round), counted
//                   where polygon edges cross each line down the finger within 0.6 of its
//                   thickness of the joint; the fewest on any side counts (a long finger's knuckle
//                   leaves its sides out: they are the web between the fingers).
//    skin.thick     posed: the finger's thickness at the joint (the slice through the joint's
//                   centre, across the bend's middle, palm side to back) over that of its phalanx
//                   beyond, against the same at rest: how much of it the bend lost. Each slice is
//                   the finger's own closed section, never the palm, the web or a neighbour the
//                   plane also cuts. Not at a long finger's knuckle (the slice there crosses the
//                   palm), nor under 20 degrees.
//    skin.fold      posed: the joint's skin (by its area at rest) turned over (a face's normal
//                   against the way its bone carries it) or crushed (under 15% of its area); its
//                   faces and skin.stretch's carried a quarter or more by the finger itself.
//    skin.stretch   posed: the edge round the joint stretched most, against its length at rest (and
//                   never less than a quarter of the finger's thickness: long faces, not a nail's).
//    skin.web       posed, the arms only: the skin the thumb's root shares with the palm, folded in
//                   under the eye. Every edge of it whose two faces close into a valley more than 20
//                   degrees deep, one of them at least turned to the eye: the degrees past 20 times
//                   the edge's length, summed. A shallow broad facet costs nothing, a row of thin
//                   dark triangles much.
//
//  Posed is every frame of a clip whose joint is on the screen (first-person: the arms' own
//  camera), and the bends `bend 45` and `bend far` (one joint at a time from the rest pose, the
//  rest of the hand as it rests; LOOK only, a probe of the skin: what fails is what the screen
//  shows). A character's body is held to the same rows, LOOK only, its limits those of something
//  seen far smaller on the screen.
//

using System.Numerics;
using MeshConvert.Arms;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Hands;

public sealed class HandSkin
{
    // The mesh: vertices at rest, their weights, its triangles, the skeleton.
    public Vector3[] Rest = [];
    public (int Bone, float W)[][] Weights = [];
    public (int A, int B, int C)[] Tris = [];
    public int[] TriFace = [];              // the polygon each triangle is of
    public IReadOnlyList<RigBone> Bones = [];
    public bool Body;                       // a character's body, not the first-person arms: LOOK only
    private Matrix4x4[] _restInverse = [];
    private readonly Dictionary<(Hand, int, int), Joint> _joints = [];
    private readonly Dictionary<Hand, (int A, int B, int C, int D)[]> _webs = [];     // an edge of the thumb's web, run along the first face, and the corner across it in each face
    private Vector3 _eye;                   // the arms' camera, model space

    public sealed class Joint
    {
        public int Finger, K, Parent, Child;
        public float D;                     // the phalanx's thickness at rest (measured; the rig's guess when it can't be)
        public int[] Verts = [];            // mesh vertices round the joint and over the phalanx beyond
        public (int A, int B, int C)[] Tris = [];       // over Verts' local indices
        public bool[] There = [];           // per triangle: at the joint (the fold and stretch rows)
        public float[] RestArea = [];
        public Vector3[] RestNormal = [];
        public int[] TriBone = [];          // the bone that carries each triangle most
        public (int A, int B, float L)[] Edges = [];    // at the joint, local indices and rest length
        public float RestRatio;             // thickness at the joint over the phalanx's, at rest
        public float Gap;                   // skin.loops: the widest step between rows across the joint, over D
        public int Rows;                    // rows within the bend's span on the side with the fewest
        public string Side = "";            // that side
        public (int Rows, float Gap)[] Sides = [];  // palm side, one side, back, other side
    }

    public static HandSkin? Of(ArmsScene scene)
    {
        var skin = new HandSkin
        {
            Rest = scene.Rest[..scene.ArmVertices], Weights = scene.Weights[..scene.ArmVertices],
            _eye = Matrix4x4.Invert(scene.View, out var camera) ? camera.Translation : default,
            Tris = [.. scene.Tris.Take(scene.ArmTris).Select(t => (t.A, t.B, t.C))], TriFace = [.. scene.Tris.Take(scene.ArmTris).Select(t => t.Face)], Bones = scene.Bones,
        };
        return skin;
    }

    public static HandSkin Of(Rigged body) => new() { Rest = body.Mesh.P, Weights = body.W, Tris = body.Mesh.Tris, TriFace = body.Mesh.TriFace, Bones = body.Bones, Body = true };

    private Matrix4x4 Move(int bone, Matrix4x4[] world) => _restInverse[bone] * world[bone];

    public void Build(HandRig rig)
    {
        _restInverse = [.. Bones.Select(b => Matrix4x4.Invert(b.Model, out var inverse) ? inverse : Matrix4x4.Identity)];
        var rest = Bones.Select(b => b.Model).ToArray();
        foreach (var hand in rig.Hands)
        {
            var read = HandMeasure.Read(rig, hand, rest);
            for (var i = 0; i < hand.Fingers.Count; i++)
                for (var k = hand.Fingers[i].Thumb ? 1 : 0; k < hand.Fingers[i].Bones.Length; k++)
                    if (Make(hand, read, i, k) is { } j) _joints[(hand, i, k)] = j;
            if (!Body && hand.Fingers.Find(f => f.Thumb) is { } thumb) _webs[hand] = Web(hand.Bone, thumb.Bones[0]);
        }
    }

    // The edges of the skin the hand and the thumb's root share: a corner of the face on each, none on the forearm.
    private (int A, int B, int C, int D)[] Web(int hand, int root)
    {
        float On(int v, int bone) => Weights[v].Sum(w => w.Bone == bone ? w.W : 0);
        bool Any((int A, int B, int C) t, int bone, float more) => bone >= 0 && (On(t.A, bone) > more || On(t.B, bone) > more || On(t.C, bone) > more);
        var sides = new Dictionary<(int, int), (int Across, bool Web)>();
        var edges = new List<(int, int, int, int)>();
        foreach (var t in Tris)
        {
            var web = Any(t, hand, WebShare) && Any(t, root, WebShare) && !Any(t, Bones[hand].ParentIndex, 0.02f);
            foreach (var (a, b, c) in new[] { (t.A, t.B, t.C), (t.B, t.C, t.A), (t.C, t.A, t.B) })
            {
                if (sides.TryGetValue((b, a), out var other) && (web || other.Web)) edges.Add((a, b, c, other.Across));
                sides[(a, b)] = (c, web);
            }
        }
        return [.. edges];
    }

    // How much of the thumb's web is folded in under the eye (degree-centimetres), and its deepest valley there.
    private (float Folded, float Deepest) WebFold(Hand hand, Matrix4x4[] world, Func<Vector3, bool>? seen)
    {
        float folded = 0, deepest = 0;
        foreach (var (a, b, c, d) in _webs[hand])
        {
            Vector3 pa = At(a, world), pb = At(b, world), pc = At(c, world), pd = At(d, world);
            var length = (pb - pa).Length();
            if (length < WebEdge) continue;
            Vector3 n = Vector3.Cross(pb - pa, pc - pa), m = Vector3.Cross(pa - pb, pd - pb);
            if (n.LengthSquared() < 1e-16f || m.LengthSquared() < 1e-16f || Vector3.Dot(n, pd - pa) <= 0) continue;       // a ridge
            if (Vector3.Dot(n, _eye - pa) <= 0 && Vector3.Dot(m, _eye - pa) <= 0 || seen != null && !seen((pa + pb) / 2)) continue;
            var valley = HandMath.Angle(Vector3.Normalize(n), Vector3.Normalize(m));
            deepest = MathF.Max(deepest, valley);
            folded += MathF.Max(0, valley - WebFlat) * length * 100;
        }
        return (folded, deepest);
    }

    private Vector3 At(int v, Matrix4x4[] world)
    {
        Vector3 sum = default;
        var total = 0f;
        foreach (var (bone, w) in Weights[v]) { sum += Vector3.Transform(Rest[v], Move(bone, world)) * w; total += w; }
        return total > 0 ? sum / total : Rest[v];
    }

    public IEnumerable<(int Finger, int K, Joint J)> JointsOf(Hand hand) => _joints.Where(x => x.Key.Item1 == hand).Select(x => (x.Key.Item2, x.Key.Item3, x.Value));

    // The joint's way in and way out, as posed: the phalanx before (a knuckle: its metacarpal line) and the one beyond.
    private static (Vector3 J, Vector3 In, Vector3 Out, Vector3 Pad, float Length) Frame(Hand hand, HandRead r, Matrix4x4[] world, int i, int k)
    {
        var f = hand.Fingers[i];
        var into = k == 0 ? HandRig.Out(world[hand.Bone], f.Base) : r.Dir[i][k - 1];
        return (r.Points[i][k], into, r.Dir[i][k], r.Pad[i][k], f.Length[k]);
    }

    private Joint? Make(Hand hand, HandRead r, int i, int k)
    {
        var f = hand.Fingers[i];
        var rest = Bones.Select(b => b.Model).ToArray();
        var (at, into, outof, pad, length) = Frame(hand, r, rest, i, k);
        var j = new Joint { Finger = i, K = k, Parent = k == 0 ? hand.Bone : f.Bones[k - 1], Child = f.Bones[k] };
        var chain = new HashSet<int>(f.Tip >= 0 ? f.Bones.Append(f.Tip) : f.Bones) { hand.Bone };
        var pair = new HashSet<int> { j.Parent, j.Child };
        var bisector = Vector3.Normalize(into + outof);
        var hinge = Vector3.Normalize(Vector3.Cross(outof, pad));
        var hingeIn = Vector3.Normalize(Vector3.Cross(into, pad));
        var padIn = Vector3.Normalize(Vector3.Cross(hingeIn, into));
        // Where a vertex is: along the finger from the joint (- before it), off its line, and the way
        // round it (0 the palm side, 90 the thumb's side's hinge end, 180 the back).
        (float T, Vector3 Off, float Round) Place(Vector3 p)
        {
            var d = p - at;
            var beyond = Vector3.Dot(d, bisector) >= 0;
            var way = beyond ? outof : into;
            var t = Vector3.Dot(d, way);
            var off = d - way * t;
            var round = beyond ? MathF.Atan2(Vector3.Dot(off, hinge), Vector3.Dot(off, pad)) : MathF.Atan2(Vector3.Dot(off, hingeIn), Vector3.Dot(off, padIn));
            return (t, off, round * HandMath.Degrees);
        }
        float Weight(int v, HashSet<int> of) => Weights[v].Sum(w => of.Contains(w.Bone) ? w.W : 0);
        // The phalanx's own radius: its skin over its length.
        var radii = new List<float>();
        for (var v = 0; v < Rest.Length; v++)
        {
            if (Weight(v, [j.Child]) < 0.5f) continue;
            var (t, off, _) = Place(Rest[v]);
            if (t > length * 0.1f && t < length * 0.9f) radii.Add(off.Length());
        }
        radii.Sort();
        var radius = radii.Count >= 3 ? radii[radii.Count / 2] : f.Thick(k) / 2;
        j.D = 2 * radius;
        var reachBack = k == 0 ? 1.5f * j.D : 1.05f * f.Length[k - 1];
        var reachOn = 1.05f * length;
        bool Near(int v, float more)
        {
            var (t, off, _) = Place(Rest[v]);
            return t > -reachBack * more && t < reachOn * more && off.Length() < radius * 2.2f * more;
        }
        var verts = new List<int>();
        var local = new Dictionary<int, int>();
        int Of(int v) { if (!local.TryGetValue(v, out var x)) { local[v] = x = verts.Count; verts.Add(v); } return x; }
        var tris = new List<(int, int, int)>();
        var faceOf = new List<int>();
        for (var t = 0; t < Tris.Length; t++)
        {
            var (a, b, c) = Tris[t];
            if (Weight(a, chain) < 0.5f || Weight(b, chain) < 0.5f || Weight(c, chain) < 0.5f) continue;
            // A face reaching into the finger, its corners not far beyond (a broad palm face at a knuckle).
            if (!Near(a, 1) && !Near(b, 1) && !Near(c, 1) || !Near(a, 1.6f) || !Near(b, 1.6f) || !Near(c, 1.6f)) continue;
            tris.Add((Of(a), Of(b), Of(c)));
            faceOf.Add(TriFace.Length > t ? TriFace[t] : t);
        }
        if (tris.Count < 4) return null;
        j.Verts = [.. verts];
        j.Tris = [.. tris];
        var place = verts.Select(v => Place(Rest[v])).ToArray();
        // At the joint: a face with a corner in the bend's span carried by the joint's two bones, and a
        // corner carried by the finger itself at least a quarter (at a knuckle the hand's bone carries
        // the palm round it too: 8 to 28 faces a knuckle with no weight on the finger at all).
        var own = new HashSet<int>(f.Tip >= 0 ? f.Bones.Append(f.Tip) : f.Bones);
        bool AtJoint(int x) => MathF.Abs(place[x].T) < 0.6f * j.D && Weight(verts[x], pair) >= 0.5f;
        bool Finger(int x) => Weight(verts[x], own) >= 0.25f;
        j.There = [.. tris.Select(t => (AtJoint(t.Item1) || AtJoint(t.Item2) || AtJoint(t.Item3)) && (Finger(t.Item1) || Finger(t.Item2) || Finger(t.Item3)))];
        j.RestArea = new float[tris.Count];
        j.RestNormal = new Vector3[tris.Count];
        j.TriBone = new int[tris.Count];
        var edges = new Dictionary<(int, int), float>();
        // The faces' own edges (a polygon's triangles share their diagonals, which are no row).
        var uses = new Dictionary<(int, int), List<int>>();
        for (var t = 0; t < tris.Count; t++)
        {
            var (a, b, c) = tris[t];
            var cross = Vector3.Cross(Rest[verts[b]] - Rest[verts[a]], Rest[verts[c]] - Rest[verts[a]]);
            j.RestArea[t] = cross.Length() / 2;
            j.RestNormal[t] = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
            var carry = new Dictionary<int, float>();
            foreach (var v in new[] { a, b, c })
                foreach (var (bone, w) in Weights[verts[v]]) carry[bone] = carry.GetValueOrDefault(bone) + w;
            j.TriBone[t] = carry.MaxBy(x => x.Value).Key;
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = (Math.Min(p, q), Math.Max(p, q));
                if (!uses.TryGetValue(key, out var list)) uses[key] = list = [];
                list.Add(faceOf[t]);
                if (j.There[t]) edges[key] = (Rest[verts[p]] - Rest[verts[q]]).Length();
            }
        }
        j.Edges = [.. edges.Where(e => e.Value > 1e-5f).Select(e => (e.Key.Item1, e.Key.Item2, e.Value))];

        // The rows the bend folds on: along each of four lines down the finger's skin (the palm side,
        // the back and both sides), where the faces' edges cross it, within the bend's span.
        var sides = new[] { (0f, "palm side"), (90f, "one side"), (180f, "back"), (-90f, "other side") };
        j.Gap = -1;
        j.Rows = int.MaxValue;
        j.Sides = new (int, float)[sides.Length];
        for (var si = 0; si < sides.Length; si++)
        {
            var (angle, name) = sides[si];
            var crossings = new List<float>();
            foreach (var ((p, q), faces) in uses)
            {
                if (faces.Count == 2 && faces[0] == faces[1]) continue;      // a diagonal
                var (tp, op, ap) = place[p];
                var (tq, oq, aq) = place[q];
                if (op.Length() < radius * 0.3f || oq.Length() < radius * 0.3f) continue;
                float da = HandMath.Wrap(ap - angle), db = HandMath.Wrap(aq - angle);
                if (MathF.Abs(da - db) > 180) continue;                     // round the far side
                if (da == db || da > 0 == db > 0 && da != 0 && db != 0) continue;
                var s = da / (da - db);
                crossings.Add((tp + (tq - tp) * s) / j.D);
            }
            var row = Cluster(crossings.Where(t => MathF.Abs(t) <= 0.6f).ToList(), 0.07f);
            var span = row.Prepend(-0.6f).Append(0.6f).Order().ToArray();
            var gap = 0f;
            for (var x = 1; x < span.Length; x++) gap = MathF.Max(gap, span[x] - span[x - 1]);
            j.Sides[si] = (row.Count, gap);
            // A knuckle's sides are the web between the fingers, which a flexion doesn't fold.
            if (k == 0 && !f.Thumb && si % 2 == 1) continue;
            if (gap > j.Gap) (j.Gap, j.Side) = (gap, name);
            j.Rows = Math.Min(j.Rows, row.Count);
        }
        var restPosed = new Vector3[verts.Count];
        for (var v = 0; v < verts.Count; v++) restPosed[v] = Rest[verts[v]];
        var (joint, beyond) = Thickness(j, restPosed, at, into, outof, pad, length, radius);
        j.RestRatio = beyond > 0 ? joint / beyond : 0;
        return j;
    }

    // Values within `tolerance` (of D) are one row.
    private static List<float> Cluster(List<float> values, float tolerance)
    {
        var rows = new List<float>();
        foreach (var v in values.Order())
            if (rows.Count == 0 || v - rows[^1] > tolerance) rows.Add(v);
        return rows;
    }

    // The finger's thickness, palm side to back, at the joint (a slice across the bend's middle) and
    // at the middle of the phalanx beyond, each within a strip about the finger's line.
    private static (float Joint, float Beyond) Thickness(Joint j, Vector3[] p, Vector3 at, Vector3 into, Vector3 outof, Vector3 pad, float length, float radius, List<(Vector3, Vector3, bool)>? drawn = null)
    {
        var n = Vector3.Normalize(into + outof);
        var inside = outof - into;
        var u = inside.Length() > 0.1f ? inside - n * Vector3.Dot(inside, n) : pad - n * Vector3.Dot(pad, n);
        u = Vector3.Normalize(u);
        if (Vector3.Dot(u, pad) < 0) u = -u;
        var joint = Slice(j, p, at, n, u, radius * 0.8f, radius * 2.2f, drawn);
        var mid = at + outof * length * 0.5f;
        var pu = Vector3.Normalize(pad - outof * Vector3.Dot(pad, outof));
        var beyond = Slice(j, p, mid, outof, pu, radius * 0.8f, radius * 2.2f, drawn);
        return (joint, beyond);
    }

    // The finger's own closed section through `origin` across `n`, palm side to back (along `u`, within
    // the strip |h| <= strip). The plane cuts the faces round the joint into segments, joined where they
    // share an edge into pieces: the finger's section is the piece round the finger's line (a ray from
    // `origin` crosses it an odd number of times), the smallest such; where none closes round it, the
    // piece nearest. The palm, the web and a neighbour cut by the same plane are pieces of their own
    // (a little finger's slice runs on through the web at the ring finger's knuckle).
    private static float Slice(Joint j, Vector3[] p, Vector3 origin, Vector3 n, Vector3 u, float strip, float reach, List<(Vector3, Vector3, bool)>? drawn = null)
    {
        var h = Vector3.Cross(n, u);
        var segments = new List<(Vector3 A, Vector3 B, int KA, int KB)>();
        var keys = new Dictionary<(long, long, long), int>();
        int Key(Vector3 x)
        {
            var q = ((long)MathF.Round(x.X * 1e5f), (long)MathF.Round(x.Y * 1e5f), (long)MathF.Round(x.Z * 1e5f));
            if (!keys.TryGetValue(q, out var k)) keys[q] = k = keys.Count;
            return k;
        }
        Span<Vector3> cut = stackalloc Vector3[3];
        foreach (var (a, b, c) in j.Tris)
        {
            var count = 0;
            static void Edge(Vector3 x, Vector3 y, Vector3 origin, Vector3 n, Span<Vector3> into, ref int k)
            {
                // The same edge cut the same way from either face: its ends in a fixed order.
                if (x.X > y.X || x.X == y.X && (x.Y > y.Y || x.Y == y.Y && x.Z > y.Z)) (x, y) = (y, x);
                float dx = Vector3.Dot(x - origin, n), dy = Vector3.Dot(y - origin, n);
                if (dx > 0 == dy > 0 || k >= 2) return;
                into[k++] = x + (y - x) * (dx / (dx - dy));
            }
            Edge(p[a], p[b], origin, n, cut, ref count);
            Edge(p[b], p[c], origin, n, cut, ref count);
            Edge(p[c], p[a], origin, n, cut, ref count);
            if (count < 2) continue;
            segments.Add((cut[0], cut[1], Key(cut[0]), Key(cut[1])));
        }
        if (segments.Count == 0) return 0;
        // The pieces: segments sharing an end.
        var root = Enumerable.Range(0, keys.Count).ToArray();
        int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }
        foreach (var sg in segments) root[Find(sg.KA)] = Find(sg.KB);
        var pieces = segments.GroupBy(sg => Find(sg.KA)).Select(g => g.ToList()).ToList();
        (float U, float H) In(Vector3 x) => (Vector3.Dot(x - origin, u), Vector3.Dot(x - origin, h));
        bool Round(List<(Vector3 A, Vector3 B, int KA, int KB)> piece)
        {
            // A ray from the origin along +u crosses a closed piece round it an odd number of times.
            var crossings = 0;
            foreach (var sg in piece)
            {
                var (ua, ha) = In(sg.A);
                var (ub, hb) = In(sg.B);
                if (ha > 0 == hb > 0) continue;
                if (ua + (ub - ua) * (ha / (ha - hb)) > 0) crossings++;
            }
            return crossings % 2 == 1;
        }
        float Near(List<(Vector3 A, Vector3 B, int KA, int KB)> piece) => piece.Min(sg => MathF.Min((sg.A - origin).Length(), (sg.B - origin).Length()));
        var round = pieces.Where(Round).ToList();
        var mine = (round.Count > 0 ? round : pieces).MinBy(Near)!;
        if (drawn != null) foreach (var sg in mine) drawn.Add((sg.A, sg.B, false));
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var (a, b, _, _) in mine)
        {
            // The segment clipped to the strip |h| <= strip, then its ends within reach.
            float h0 = Vector3.Dot(a - origin, h), h1 = Vector3.Dot(b - origin, h);
            float t0 = 0, t1 = 1;
            if (MathF.Abs(h1 - h0) > 1e-9f)
            {
                float ta = (-strip - h0) / (h1 - h0), tb = (strip - h0) / (h1 - h0);
                t0 = MathF.Max(0, MathF.Min(ta, tb));
                t1 = MathF.Min(1, MathF.Max(ta, tb));
                if (t0 > t1) continue;
            }
            else if (MathF.Abs(h0) > strip) continue;
            foreach (var t in new[] { t0, t1 })
            {
                var x = a + (b - a) * t;
                if ((x - origin).Length() > reach) continue;
                var along = Vector3.Dot(x - origin, u);
                lo = MathF.Min(lo, along);
                hi = MathF.Max(hi, along);
            }
        }
        if (drawn != null && hi > lo) drawn.Add((origin + u * lo, origin + u * hi, true));
        return hi > lo ? hi - lo : 0;
    }

    private Vector3[] Posed(Joint j, Matrix4x4[] world)
    {
        var p = new Vector3[j.Verts.Length];
        for (var v = 0; v < p.Length; v++)
        {
            var rest = Rest[j.Verts[v]];
            Vector3 sum = default;
            var total = 0f;
            foreach (var (bone, w) in Weights[j.Verts[v]]) { sum += Vector3.Transform(rest, Move(bone, world)) * w; total += w; }
            p[v] = total > 0 ? sum / total : rest;
        }
        return p;
    }

    // What skin.thick measured at a pose, for the sheet: the two sections (at the joint and over the
    // phalanx beyond) as segments, and the line across each it took.
    public List<(Vector3 A, Vector3 B, bool Across)> Sections(HandRig rig, Hand hand, Matrix4x4[] world, int i, int k)
    {
        var drawn = new List<(Vector3 A, Vector3 B, bool Across)>();
        if (!_joints.TryGetValue((hand, i, k), out var j)) return drawn;
        var (at, into, outof, pad, length) = Frame(hand, HandMeasure.Read(rig, hand, world), world, i, k);
        Thickness(j, Posed(j, world), at, into, outof, pad, length, j.D / 2, drawn);
        return drawn;
    }

    // The skin rows of one hand at one pose.
    public void Frame(Hand hand, HandRead r, Matrix4x4[] world, List<HandHit> hits, Func<Vector3, bool>? seen)
    {
        if (_webs.ContainsKey(hand))
        {
            var (folded, deepest) = WebFold(hand, world, seen);
            var thumb = hand.Fingers.First(f => f.Thumb);
            hits.Add(Hit("skin.web", thumb.Name, thumb.Joint(0), folded, $"the web of the thumb folds in under the eye: {folded:0} degree-centimetres of valleys past {WebFlat:0} degrees, the deepest {deepest:0}"));
        }
        foreach (var ((h, i, k), j) in _joints)
        {
            if (h != hand) continue;
            var f = hand.Fingers[i];
            var (at, into, outof, pad, length) = Frame(hand, r, world, i, k);
            if (seen != null && !seen(at)) continue;
            var p = Posed(j, world);
            var joint = f.Joint(k);
            var bend = HandMath.Angle(into, outof);
            var radius = j.D / 2;
            // A long finger's knuckle sits in the palm: a slice there crosses the web and the palm's
            // edge, and reads them as the finger (the old arms "lost" 82% at a 9 degree bend). Under
            // ThickFrom degrees nothing has folded yet.
            var (thick, beyond) = Thickness(j, p, at, into, outof, pad, length, radius);
            if (j.RestRatio > 0 && beyond > 0 && (k > 0 || f.Thumb) && bend >= HandLimits.ThickFrom)
            {
                var kept = thick / beyond / j.RestRatio;
                var lost = (1 - kept) * 100;
                hits.Add(Hit("skin.thick", f.Name, joint, lost, $"the {f.Name}'s {joint} keeps {kept * 100:0}% of its thickness at rest against its phalanx beyond, bent {bend:0} degrees ({thick * 1000:0} mm across the bend)"));
            }
            float turned = 0, all = 0;
            for (var t = 0; t < j.Tris.Length; t++)
            {
                if (!j.There[t]) continue;
                all += j.RestArea[t];
                var (a, b, c) = j.Tris[t];
                var cross = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
                var area = cross.Length() / 2;
                var carried = Vector3.TransformNormal(j.RestNormal[t], Move(j.TriBone[t], world));
                var over = area > 1e-12f && Vector3.Dot(cross, carried) < 0;
                if (over || area < j.RestArea[t] * 0.15f) turned += j.RestArea[t];
            }
            if (all > 0) hits.Add(Hit("skin.fold", f.Name, joint, turned / all * 100, $"{turned / all * 100:0}% of the {f.Name}'s skin at its {joint} turned over or crushed, bent {bend:0} degrees"));
            // What an edge grew by, against its length at rest but never less than a quarter of the
            // finger's thickness: a dense mesh's millimetre edge round a nail that grows by half a
            // millimetre is no long face stretched across the bend.
            float stretch = 0, longest = 0;
            foreach (var (a, b, l) in j.Edges)
            {
                var grew = ((p[a] - p[b]).Length() - l) / MathF.Max(l, j.D * StretchFloor);
                if (grew > stretch) (stretch, longest) = (grew, l);
            }
            if (j.Edges.Length > 0) hits.Add(Hit("skin.stretch", f.Name, joint, stretch * 100, $"an edge at the {f.Name}'s {joint} ({longest * 1000:0} mm at rest) grew by {stretch * 100:0}% of its length, bent {bend:0} degrees"));
        }
    }

    private const float StretchFloor = 0.25f;
    private const float WebShare = 0.15f, WebEdge = 0.008f, WebFlat = 20;       // skin.web: the weight that makes skin a bone's, metres, degrees

    private HandHit Hit(string rule, string finger, string joint, float value, string words)
    {
        var l = HandLimits.All[Body ? rule + ".body" : rule];
        return new HandHit { Rule = rule, Finger = finger, Joint = joint, Value = value, Look = l.Look, Fail = l.Fail, Words = words };
    }

    // At rest: the rows each joint folds on; and each joint bent alone to 45 degrees and as far as it goes.
    public List<HandRow> RestRows(HandRig rig, string owner)
    {
        var rows = new List<HandRow>();
        var restClip = new HandClip { Name = "rest", Owner = owner, Skin = this, World = [[.. Bones.Select(b => b.Model)]] };
        foreach (var hand in rig.Hands)
            foreach (var (i, k, j) in JointsOf(hand).OrderBy(x => x.Finger).ThenBy(x => x.K))
            {
                var f = hand.Fingers[i];
                var l = HandLimits.All[Body ? "skin.loops.body" : "skin.loops"];
                // Fewer is worse: LOOK under Look rows, FAIL under Fail.
                var value = (float)j.Rows;
                var status = value < l.Fail ? "FAIL" : value < l.Look ? "LOOK" : "PASS";
                rows.Add(new HandRow
                {
                    Clip = "rest", Hand = hand.Side, Finger = f.Name, Joint = f.Joint(k), Rule = "skin.loops", Status = status, Value = value, Look = l.Look, Fail = l.Fail, Unit = "rows",
                    Text = $"{j.Rows} row{(j.Rows == 1 ? "" : "s")} of vertices all the way round to fold on within the bend (palm side {j.Sides[0].Rows}, back {j.Sides[2].Rows}, sides {j.Sides[1].Rows} and {j.Sides[3].Rows}{(k == 0 && !f.Thumb ? ": a knuckle's sides are the web, not counted" : "")}), the widest step across it {j.Gap * j.D * 1000:0.0} mm on its {j.Side} (the finger {j.D * 1000:0} mm thick)",
                    Score = (l.Look - value) + (status == "FAIL" ? 1 : 0), Pose = restClip,
                });
            }
        foreach (var far in new[] { false, true })
        {
            var clip = new HandClip { Name = far ? "bend far" : "bend 45", Owner = owner, Skin = this, World = [] };
            var worlds = new List<Matrix4x4[]>();
            var hits = new List<HandHit>();
            foreach (var hand in rig.Hands)
                foreach (var (i, k, _) in JointsOf(hand))
                {
                    var world = Bones.Select(b => b.Model).ToArray();
                    var read = HandMeasure.Read(rig, hand, world);
                    var a = read.Joints[i][k];
                    var degrees = far ? HandLimits.BendFar(hand.Fingers[i].Thumb, k) : 45;
                    HandPose.Set(rig, hand, i, k, world, degrees, a.Side, a.Twist);
                    var mine = new List<HandHit>();
                    Frame(hand, HandMeasure.Read(rig, hand, world), world, mine, null);
                    var f = hand.Fingers[i];
                    foreach (var h in mine.Where(h => h.Finger == f.Name && h.Joint == f.Joint(k) && h.Value > h.Look))
                    {
                        rows.Add(new HandRow
                        {
                            Clip = clip.Name, Hand = hand.Side, Finger = h.Finger, Joint = h.Joint, Rule = h.Rule, Status = "LOOK",
                            Value = h.Value, Look = h.Look, Fail = h.Fail, Unit = HandLimits.All[h.Rule].Unit,
                            Text = h.Words + $" (that joint alone, from the rest; LOOK only{(h.Value > h.Fail ? ", past the FAIL limit" : "")})",
                            Frame = worlds.Count, Score = (h.Value - h.Look) / MathF.Max(1, float.IsInfinity(h.Fail) ? h.Look : h.Fail - h.Look),
                        });
                    }
                    worlds.Add(world);
                }
            clip.World = [.. worlds];
            foreach (var row in rows.Where(r => r.Clip == clip.Name)) row.Pose = clip;
        }
        return rows;
    }
}
