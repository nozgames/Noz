//
//  What the eye sees at a joint, in numbers. A joint's zone is the surface around it: within 2.5
//  times the body's radius there, joined over the surface to where its bone's weights blend with
//  the bone above, and moved mostly by the two bones that meet at the joint (the bone with the
//  bones below it, and the bone above; a neighbouring finger or the head beside a shoulder is
//  another joint's). Each measure is the zone's worst case, with the place it was found:
//
//    jump       at rest: the largest step of the joint's own share of a vertex's weight (its bone
//               and the bones below) across one edge. A step near 1 is a hard weight edge: the two
//               sides move as separate pieces.
//    volume     posed: the solid between the joint and the zone's surface against the same at
//               rest (two bones that share the joint leave it as it was, a blend loses some), and
//               by the six sides of the joint: the side that gained most (a lobe, a swelling) and
//               the one that lost most (a collapse). Read on the zone's largest joined piece of
//               surface: a strap or a flap lying in the zone is a sheet, and a sheet holds nothing.
//    pinch      posed: the vertex drawn nearest the joint, as a share of its distance at rest.
//    stretch, squash   posed: the longest and shortest edge against rest.
//    crease, ridge     posed: the edge folded in (a valley) or out (a ridge) most beyond what it
//               was at rest, in degrees, and the length of the edges so folded, in body radii.
//
//  Every number is local: nothing is averaged over the mesh, so one collapsed joint reads the same
//  on a mesh of 3 000 vertices and on one of 30 000.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public sealed class JointZone
{
    public int Bone;                        // the joint is this bone's head
    public string Name = "";
    public Vector3 At;
    public float Radius;                    // the body's radius at the joint
    public int[] Vertices = [];
    public int[] Tris = [];
    public int[] Skin = [];                 // the triangles of the zone's largest joined piece: the volume is read on these
    public (int A, int B)[] Edges = [];
    public (int A, int B, int T0, int T1)[] Folds = [];     // edges between two of the zone's triangles
    public float[] Own = [];                // per vertex: the weight on this bone and the bones below it
    public float Jump;
    public (int A, int B) JumpEdge;
    public float JumpLength;                // that edge's length in radii
    public bool Minor;                      // a thin part's joint: a finger's, an extra bone's (an ear), one under 1.5 % of the height across
}

public sealed class JointRead
{
    public JointZone Zone = new();
    public float Bend;                      // degrees the bone is turned against the bone above, from rest
    public float Twist;                     // the part of that about the bone's own axis
    public float Volume;                    // posed / rest - 1
    public float Gain, Loss;                // the worst side, as a share of the zone's volume at rest
    public Vector3 GainAt, LossAt;          // posed: on the surface, where that side changed most
    public string GainSide = "", LossSide = "";
    public float Pinch = 1;
    public int PinchVertex = -1;
    public float Stretch = 1, Squash = 1;
    public (int A, int B) StretchEdge, SquashEdge;
    public float Crease, Ridge;             // degrees beyond rest
    public (int A, int B) CreaseEdge, RidgeEdge;
    public float CreaseLength, RidgeLength; // in radii
}

public static class JointScan
{
    public const float Reach = 2.5f;        // the zone's radius, in body radii
    public const float MinBend = 5;         // degrees: a joint turned less than this is not read in a pose
    public const float VolumeFree = 0.25f;  // a joint's volume this far off rest is what hand-made rigs show in the test poses (0.25 at most)
    public const float FoldSharp = 60, FoldNew = 45;     // an edge counted into a fold's length: folded past 60 degrees, 45 more than at rest
    public const float FoldRest = 120;      // an edge folded sharper than this at rest (a blade, a flap's rim) is not read
    public const float MinEdge = 0.03f;     // edges shorter than this share of the radius are not read
    public const float MinVolume = 0.3f;    // a zone holding less than this many cubed radii has no volume to read
    public const float MinorRadius = 0.015f;    // of the height
    public const float OwnShare = 0.5f;     // a vertex is in a joint's zone when the bones meeting there hold this much of its weight

    public static readonly string[] Sides = ["out", "in", "above", "below", "front", "back"];

    public static List<JointZone> Zones(Rigged rig)
    {
        var mesh = rig.Mesh;
        var n = mesh.P.Length;
        var count = rig.Bones.Count;
        mesh.Prepare();
        var below = new List<int>[count];
        for (var b = 0; b < count; b++) below[b] = [b];
        for (var b = count - 1; b >= 0; b--)
            if (rig.Bones[b].ParentIndex is var p and >= 0 && p < b) below[p].AddRange(below[b]);
        var edgeTris = new Dictionary<(int, int), (int T0, int T1)>();
        for (var t = 0; t < mesh.Tris.Length; t++)
        {
            var (a, b, c) = mesh.Tris[t];
            foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = u < v ? (u, v) : (v, u);
                edgeTris[key] = edgeTris.TryGetValue(key, out var had) ? (had.T0, t) : (t, -1);
            }
        }
        // Thin parts: any bone below a hand, an extra bone and what hangs from it.
        var thin = new bool[count];
        for (var b = 0; b < count; b++)
            thin[b] = rig.Extra[b] || rig.Bones[b].ParentIndex is var p and >= 0 && p < b && (thin[p] || rig.Short[p] is "LeftHand" or "RightHand");
        var zones = new List<JointZone>();
        for (var bone = 0; bone < count; bone++)
        {
            if (rig.Bones[bone].ParentIndex < 0) continue;
            var inSubtree = new bool[count];
            foreach (var b in below[bone]) inSubtree[b] = true;
            var own = new float[n];
            var joint = new float[n];           // own, and the bone above
            var any = false;
            var above = rig.Bones[bone].ParentIndex;
            for (var v = 0; v < n; v++)
            {
                foreach (var (b, w) in rig.W[v])
                {
                    if (inSubtree[b]) own[v] += w;
                    if (inSubtree[b] || b == above) joint[v] += w;
                }
                any |= own[v] > 0.05f;
            }
            if (!any) continue;
            var at = rig.Head[bone];
            var radius = BodyRadius(rig, bone);
            var reach = Reach * radius;
            var near = new bool[n];
            for (var v = 0; v < n; v++) near[v] = joint[v] >= OwnShare && (mesh.P[v] - at).LengthSquared() <= reach * reach;
            var inZone = new bool[n];
            var queue = new Queue<int>();
            for (var v = 0; v < n; v++)
            {
                if (!near[v]) continue;
                var seed = own[v] is > 0.05f and < 0.95f;
                if (!seed)
                    foreach (var u in mesh.Adj[v])
                        if (own[u] >= 0.5f != own[v] >= 0.5f) { seed = true; break; }
                if (seed) { inZone[v] = true; queue.Enqueue(v); }
            }
            while (queue.Count > 0)
            {
                var v = queue.Dequeue();
                foreach (var u in mesh.Adj[v])
                    if (near[u] && !inZone[u]) { inZone[u] = true; queue.Enqueue(u); }
            }
            var zone = new JointZone
            {
                Bone = bone, Name = rig.Short[bone], At = at, Radius = radius, Own = own, Vertices = [.. Enumerable.Range(0, n).Where(v => inZone[v])],
                Minor = thin[bone] || radius < MinorRadius * mesh.H,
            };
            if (zone.Vertices.Length < 6) continue;
            var tris = new List<int>();
            for (var t = 0; t < mesh.Tris.Length; t++)
            {
                var (a, b, c) = mesh.Tris[t];
                if (inZone[a] && inZone[b] && inZone[c]) tris.Add(t);
            }
            if (tris.Count < 4) continue;
            zone.Tris = [.. tris];
            var triIn = new HashSet<int>(tris);
            zone.Skin = LargestPiece(mesh, tris, edgeTris);
            var edges = new List<(int, int)>();
            var folds = new List<(int, int, int, int)>();
            foreach (var a in zone.Vertices)
                foreach (var b in mesh.Adj[a])
                {
                    if (b <= a || !inZone[b]) continue;
                    edges.Add((a, b));
                    var step = MathF.Abs(own[a] - own[b]);
                    if (step > zone.Jump)
                    {
                        zone.Jump = step;
                        zone.JumpEdge = (a, b);
                        zone.JumpLength = (mesh.P[a] - mesh.P[b]).Length() / radius;
                    }
                }
            foreach (var ((a, b), (t0, t1)) in edgeTris)
                if (t1 >= 0 && triIn.Contains(t0) && triIn.Contains(t1)) folds.Add((a, b, t0, t1));
            folds.Sort();
            zone.Edges = [.. edges];
            zone.Folds = [.. folds];
            zones.Add(zone);
        }
        return zones;
    }

    // Of a set of triangles, the largest piece joined over shared edges (by area).
    private static int[] LargestPiece(RigMesh mesh, List<int> tris, Dictionary<(int, int), (int T0, int T1)> edgeTris)
    {
        var index = new Dictionary<int, int>();
        for (var k = 0; k < tris.Count; k++) index[tris[k]] = k;
        var piece = new int[tris.Count];
        Array.Fill(piece, -1);
        var best = -1;
        var bestArea = 0f;
        var pieces = 0;
        var stack = new Stack<int>();
        for (var k = 0; k < tris.Count; k++)
        {
            if (piece[k] >= 0) continue;
            var area = 0f;
            piece[k] = pieces;
            stack.Push(k);
            while (stack.Count > 0)
            {
                var t = tris[stack.Pop()];
                var (a, b, c) = mesh.Tris[t];
                area += Vector3.Cross(mesh.P[b] - mesh.P[a], mesh.P[c] - mesh.P[a]).Length();
                foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
                {
                    var (t0, t1) = edgeTris[u < v ? (u, v) : (v, u)];
                    var other = t0 == t ? t1 : t0;
                    if (other >= 0 && index.TryGetValue(other, out var o) && piece[o] < 0) { piece[o] = pieces; stack.Push(o); }
                }
            }
            if (area > bestArea) (best, bestArea) = (pieces, area);
            pieces++;
        }
        return [.. tris.Where((_, k) => piece[k] == best)];
    }

    // The body's radius at a joint: from the joint to the surface across its bone, the median of
    // eight ways; a joint outside the surface takes the distance to the nearest of it.
    public static float BodyRadius(Rigged rig, int bone)
    {
        var mesh = rig.Mesh;
        var at = rig.Head[bone];
        var along = rig.Tail[bone] - at;
        var exits = new List<float>();
        if (along.Length() > 1e-6f && mesh.Inside(at))
        {
            along = Vector3.Normalize(along);
            var u = Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            u = Vector3.Normalize(u);
            var v = Vector3.Cross(along, u);
            for (var k = 0; k < 8; k++)
            {
                var angle = k * MathF.PI / 4;
                var t = ShoulderProbe.Exit(mesh, at, u * MathF.Cos(angle) + v * MathF.Sin(angle));
                if (!float.IsNaN(t)) exits.Add(t);
            }
        }
        float radius;
        if (exits.Count >= 4)
        {
            exits.Sort();
            radius = exits[exits.Count / 2];
        }
        else radius = 1.2f * (mesh.P[mesh.Nearest(at)] - at).Length();
        return Math.Clamp(radius, 0.004f * mesh.H, 0.2f * mesh.H);
    }

    private static float Fold(Vector3[] p, RigMesh mesh, int a, int b, int t0, int t1)
    {
        Vector3 Normal(int t)
        {
            var (x, y, z) = mesh.Tris[t];
            var n = Vector3.Cross(p[y] - p[x], p[z] - p[x]);
            return n.Length() > 1e-12f ? Vector3.Normalize(n) : Vector3.Zero;
        }
        Vector3 n0 = Normal(t0), n1 = Normal(t1);
        if (n0 == Vector3.Zero || n1 == Vector3.Zero) return 0;
        var (x1, y1, z1) = mesh.Tris[t1];
        var other = x1 != a && x1 != b ? x1 : y1 != a && y1 != b ? y1 : z1;
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(n0, n1), -1f, 1f)) * 180 / MathF.PI;
        return Vector3.Dot(n0, p[other] - p[a]) > 0 ? angle : -angle;       // a valley positive, a ridge negative
    }

    public static float BendOf(Rigged rig, Posed posed, int bone)
    {
        var parent = rig.Bones[bone].ParentIndex;
        if (parent < 0 || !Matrix4x4.Invert(posed.Move[parent], out var inverse)) return 0;
        var own = posed.Move[bone] * inverse;
        var cos = (own.M11 + own.M22 + own.M33 - 1) * 0.5f;
        return MathF.Acos(Math.Clamp(cos, -1f, 1f)) * 180 / MathF.PI;
    }

    // How far the bone is turned about its own length against the bone above (a forearm's roll taken
    // at the wrist): skinning by weights narrows the surface there by the cosine of half of it, whatever the weights.
    public static float TwistOf(Rigged rig, Posed posed, int bone)
    {
        var parent = rig.Bones[bone].ParentIndex;
        if (parent < 0 || !Matrix4x4.Invert(posed.Move[parent], out var inverse)) return 0;
        var axis = rig.Tail[bone] - rig.Head[bone];
        if (axis.Length() < 1e-6f) return 0;
        var q = Quaternion.CreateFromRotationMatrix(posed.Move[bone] * inverse);
        var along = Vector3.Dot(new Vector3(q.X, q.Y, q.Z), Vector3.Normalize(axis));
        return 2 * MathF.Atan2(MathF.Abs(along), MathF.Abs(q.W)) * 180 / MathF.PI;
    }

    public static JointRead Read(Rigged rig, JointZone zone, Posed posed)
    {
        var mesh = rig.Mesh;
        var read = new JointRead { Zone = zone, Bend = BendOf(rig, posed, zone.Bone), Twist = TwistOf(rig, posed, zone.Bone) };
        Vector3 rest = zone.At, now = posed.Heads[zone.Bone];
        var left = zone.At.X >= rig.Cx;

        // ---- volume, whole and by side ----
        var before = new double[6];
        var after = new double[6];
        var most = new (double Change, int Tri)[6];      // per side, the triangle that gained most
        var least = new (double Change, int Tri)[6];
        var any = new bool[6];
        foreach (var t in zone.Skin)
        {
            var (a, b, c) = mesh.Tris[t];
            var mid = (mesh.P[a] + mesh.P[b] + mesh.P[c]) / 3 - rest;
            float ax = MathF.Abs(mid.X), ay = MathF.Abs(mid.Y), az = MathF.Abs(mid.Z);
            var side = ax >= ay && ax >= az ? (mid.X >= 0 == left ? 0 : 1) : ay >= az ? (mid.Y >= 0 ? 2 : 3) : mid.Z >= 0 ? 4 : 5;
            var was = Vector3.Dot(mesh.P[a] - rest, Vector3.Cross(mesh.P[b] - rest, mesh.P[c] - rest)) / 6.0;
            var isNow = Vector3.Dot(posed.P[a] - now, Vector3.Cross(posed.P[b] - now, posed.P[c] - now)) / 6.0;
            before[side] += was;
            after[side] += isNow;
            if (!any[side] || isNow - was > most[side].Change) most[side] = (isNow - was, t);
            if (!any[side] || isNow - was < least[side].Change) least[side] = (isNow - was, t);
            any[side] = true;
        }
        var whole = before.Sum();
        if (whole > MinVolume * zone.Radius * zone.Radius * zone.Radius)
        {
            Vector3 Middle(int t) => (posed.P[mesh.Tris[t].A] + posed.P[mesh.Tris[t].B] + posed.P[mesh.Tris[t].C]) / 3;
            read.Volume = (float)(after.Sum() / whole - 1);
            for (var s = 0; s < 6; s++)
            {
                if (!any[s]) continue;
                var change = (float)((after[s] - before[s]) / whole);
                if (change > read.Gain) { read.Gain = change; read.GainAt = Middle(most[s].Tri); read.GainSide = Sides[s]; }
                if (-change > read.Loss) { read.Loss = -change; read.LossAt = Middle(least[s].Tri); read.LossSide = Sides[s]; }
            }
        }

        // ---- pinch ----
        foreach (var v in zone.Vertices)
        {
            var d = (mesh.P[v] - rest).Length();
            if (d < 0.5f * zone.Radius) continue;
            var ratio = (posed.P[v] - now).Length() / d;
            if (ratio < read.Pinch) { read.Pinch = ratio; read.PinchVertex = v; }
        }

        // ---- edges ----
        foreach (var (a, b) in zone.Edges)
        {
            var d = (mesh.P[a] - mesh.P[b]).Length();
            if (d < MinEdge * zone.Radius) continue;
            var ratio = (posed.P[a] - posed.P[b]).Length() / d;
            if (ratio > read.Stretch) { read.Stretch = ratio; read.StretchEdge = (a, b); }
            if (ratio < read.Squash) { read.Squash = ratio; read.SquashEdge = (a, b); }
        }

        // ---- folds ----
        foreach (var (a, b, t0, t1) in zone.Folds)
        {
            var length = (mesh.P[a] - mesh.P[b]).Length() / zone.Radius;
            if (length < MinEdge) continue;
            var was = Fold(mesh.P, mesh, a, b, t0, t1);
            if (MathF.Abs(was) > FoldRest) continue;
            var fold = Fold(posed.P, mesh, a, b, t0, t1);
            // A valley against what it was at rest, a ridge at rest counting as flat; and the other way round.
            float valley = fold - MathF.Max(was, 0), ridge = -fold - MathF.Max(-was, 0);
            if (valley > read.Crease) { read.Crease = valley; read.CreaseEdge = (a, b); }
            if (ridge > read.Ridge) { read.Ridge = ridge; read.RidgeEdge = (a, b); }
            if (fold > FoldSharp && valley > FoldNew) read.CreaseLength += length;
            if (fold < -FoldSharp && ridge > FoldNew) read.RidgeLength += length;
        }
        return read;
    }
}
