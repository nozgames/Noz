//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a pose does to each triangle of a rigged mesh, against rest and against the triangles round it:
//
//      Stretched     its longest way over the longest at rest where it is drawn out, or squashed: how many times
//      Twisted       how fast the skin turns about its bone along it: degrees over a length as long as the
//                    limb is thick (its radius)
//      Odd           how unlike its neighbours it is stretched, squashed or turned: 1 is the limit. A knee that
//                    stretches as a whole is not odd; one edge twice as long among others that are not, is
//      Pinched       a joint's cut thinner than the cuts above and below it became: the share that is left
//
//  Its neighbours are the triangles near it over the surface, by rings until there are enough of them: near
//  small faces and near large ones alike. What is compared is their middle value, so that one more odd face
//  among them changes nothing.
//

using System.Numerics;
using MeshConvert.AutoRig;

namespace NoZ.Art;

public sealed class Skin
{
    public const float StretchMost = 2.5f, TwistMost = 150f, PinchLeast = 0.7f;     // MeshConvert's (FaceLimits, TwistLimits); a third gone. A sound forearm turned by 120 degrees has 60
    private const float OddStretch = 0.6f, OddSquash = 0.9f, OddTurn = 50f;         // logarithms (1.8 and 2.5 times), degrees
    private const int Enough = 14;

    public readonly SkinnedMesh Mesh;
    public readonly int Count;                          // triangles
    public readonly float Height;
    public readonly int[] First, Corners;               // a place's vertex; the triangles' corners by place
    public readonly int[] Joint;                        // the joint a triangle is told by
    public readonly string[] Names;                     // the joints', without what stands before a colon
    public readonly string[] Canonical;
    public readonly Vector3[] Rest;                     // places
    public readonly float[] Radius;                     // of the limb at each joint
    public readonly Vector3[] Heads, Tails;             // of the joints at rest

    private readonly int[][] _near;                     // the nearest ring first
    private readonly int[] _ring;                       // how many are in it
    private readonly (Vector3 E1, Vector3 E2, Vector3 N, float A, float B, float C)[] _frames;      // B's place is (A, 0), C's (B, C)
    private readonly Matrix4x4[] _unbind;
    private readonly List<(int Joint, int[][] Cuts)> _cuts = [];

    // What the joints of a person are told by: a finger is the hand's, a twist bone its limb's.
    private static readonly HashSet<string> Person = ["hips", "spine", "spine1", "spine2", "neck", "head", "leftshoulder", "leftarm", "leftforearm", "lefthand", "rightshoulder", "rightarm", "rightforearm", "righthand",
        "leftupleg", "leftleg", "leftfoot", "rightupleg", "rightleg", "rightfoot"];

    public Skin(SkinnedMesh mesh)
    {
        Mesh = mesh;
        var vertices = mesh.Vertices;
        var (places, first, weld) = (new Dictionary<(int, int, int), int>(), new List<int>(), new int[vertices.Length]);
        for (var i = 0; i < vertices.Length; i++)
        {
            var p = vertices[i].Position;
            var key = ((int)MathF.Round(p.X * 1e5f), (int)MathF.Round(p.Y * 1e5f), (int)MathF.Round(p.Z * 1e5f));
            if (!places.TryGetValue(key, out weld[i])) { places[key] = weld[i] = first.Count; first.Add(i); }
        }
        First = [.. first];
        Rest = [.. first.Select(i => vertices[i].Position)];
        Corners = [.. mesh.Indices.Select(i => weld[i])];
        Count = Corners.Length / 3;
        Height = MathF.Max(Rest.Max(p => p.Y) - Rest.Min(p => p.Y), 1e-3f);

        Canonical = [.. mesh.JointNames.Select(ClipNames.Canonical)];
        Names = [.. mesh.JointNames.Select(n => n[(n.LastIndexOf(':') + 1)..])];
        var person = Canonical.Contains("hips");
        var told = new int[Names.Length];
        for (var j = 0; j < told.Length; j++) told[j] = !person || Person.Contains(Canonical[j]) || mesh.Parents[j] < 0 ? j : told[mesh.Parents[j]];

        // ---- the skeleton at rest ----
        var world = new Matrix4x4[mesh.JointCount];
        mesh.ComputeSkin(mesh.RestPose, world, new Matrix4x4[mesh.JointCount]);
        Heads = [.. world.Select(m => m.Translation)];
        _unbind = [.. world.Select(m => Matrix4x4.Invert(m, out var inverse) ? inverse : Matrix4x4.Identity)];
        Tails = new Vector3[Heads.Length];
        for (var j = 0; j < Heads.Length; j++)
        {
            // To the next joint of the body; a limb's end as far again as a half of what comes before it.
            var next = Enumerable.Range(0, Heads.Length).Where(c => mesh.Parents[c] == j && told[c] == c).Select(c => (int?)c).FirstOrDefault();
            Tails[j] = next is { } n ? Heads[n] : mesh.Parents[j] >= 0 ? Heads[j] + (Heads[j] - Heads[mesh.Parents[j]]) * 0.5f : Heads[j] + Vector3.UnitY * 0.05f * Height;
        }

        Joint = new int[Count];
        var main = new int[Rest.Length];
        for (var i = 0; i < main.Length; i++) main[i] = told[vertices[First[i]].Joint0];
        for (var t = 0; t < Count; t++)
        {
            var weights = new Dictionary<int, float>();
            for (var e = 0; e < 3; e++)
            {
                ref readonly var v = ref vertices[mesh.Indices[t * 3 + e]];
                for (var k = 0; k < 4; k++) if (v.Weights[k] > 0f) weights[told[v.GetJoint(k)]] = weights.GetValueOrDefault(told[v.GetJoint(k)]) + v.Weights[k];
            }
            Joint[t] = weights.Count == 0 ? 0 : weights.MaxBy(w => w.Value).Key;
        }
        Radius = new float[Heads.Length];
        for (var j = 0; j < Radius.Length; j++)
        {
            var far = Enumerable.Range(0, Rest.Length).Where(i => main[i] == j).Select(i => Off(Rest[i], Heads[j], Tails[j])).Order().ToArray();
            Radius[j] = far.Length == 0 ? 0.03f * Height : MathF.Max(far[far.Length / 2], 0.005f * Height);
        }

        // ---- triangles ----
        _frames = new (Vector3, Vector3, Vector3, float, float, float)[Count];
        var of = new List<int>[Rest.Length];
        for (var i = 0; i < of.Length; i++) of[i] = [];
        for (var t = 0; t < Count; t++)
        {
            var (a, b, c) = (Rest[Corners[t * 3]], Rest[Corners[t * 3 + 1]], Rest[Corners[t * 3 + 2]]);
            for (var e = 0; e < 3; e++) of[Corners[t * 3 + e]].Add(t);
            var n = Vector3.Cross(b - a, c - a);
            var longest = MathF.Max(Vector3.DistanceSquared(a, b), MathF.Max(Vector3.DistanceSquared(b, c), Vector3.DistanceSquared(c, a)));
            if (n.Length() < 0.03f * longest || longest < 1e-12f) continue;          // a needle has no shape to lose
            var e1 = Vector3.Normalize(b - a);
            n = Vector3.Normalize(n);
            var e2 = Vector3.Cross(n, e1);
            _frames[t] = (e1, e2, n, Vector3.Distance(a, b), Vector3.Dot(c - a, e1), Vector3.Dot(c - a, e2));
        }
        (_near, _ring) = (new int[Count][], new int[Count]);
        Parallel.For(0, Count, Quarter, t =>
        {
            var (ring, all) = (new List<int> { t }, new HashSet<int> { t });
            for (var step = 0; step < 4 && (step == 0 || all.Count <= Enough); step++)
            {
                var next = new List<int>();
                foreach (var r in ring) for (var e = 0; e < 3; e++) foreach (var o in of[Corners[r * 3 + e]]) if (Fair(o) && all.Add(o)) next.Add(o);
                ring = next;
                if (step == 0) _ring[t] = next.Count;
            }
            _near[t] = [.. all.Skip(1)];
        });
        Cut(told, main);
    }

    public static ParallelOptions Quarter => new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 4) };

    public bool Fair(int t) => _frames[t].A > 0f;

    // How far a place is from a bone.
    public static float Off(Vector3 p, Vector3 a, Vector3 b)
    {
        var way = b - a;
        var along = way.LengthSquared() < 1e-12f ? 0f : Math.Clamp(Vector3.Dot(p - a, way) / way.LengthSquared(), 0f, 1f);
        return Vector3.Distance(p, a + way * along);
    }

    // The joints of limbs with the places round them: across the joint in three cuts, and one above and one below.
    private void Cut(int[] told, int[] main)
    {
        for (var j = 0; j < Heads.Length; j++)
        {
            var up = Mesh.Parents[j] < 0 ? -1 : told[Mesh.Parents[j]];
            if (told[j] != j || up < 0 || Canonical[j] is "hips" or "head" or "leftshoulder" or "rightshoulder" || Canonical[j].StartsWith("spine", StringComparison.Ordinal)) continue;
            var (before, after) = (Vector3.Distance(Heads[up], Heads[j]), Vector3.Distance(Heads[j], Tails[j]));
            var wide = MathF.Min(0.25f * MathF.Min(before, after), Radius[j]);
            if (wide < 1e-4f) continue;
            var cuts = new List<int>[] { [], [], [], [], [] };
            for (var i = 0; i < Rest.Length; i++)
            {
                if (main[i] != j && main[i] != up) continue;
                var (a, b) = (Vector3.Dot(Rest[i] - Heads[j], Vector3.Normalize(Heads[j] - Heads[up])), Vector3.Dot(Rest[i] - Heads[j], Vector3.Normalize(Tails[j] - Heads[j])));
                var along = a + b < 0f ? MathF.Min(a, 0f) : MathF.Max(b, 0f);
                var cut = along / wide;
                if (cut is < -1.8f and > -3.6f) cuts[0].Add(i);
                else if (cut is > 1.8f and < 3.6f) cuts[4].Add(i);
                else if (cut is > -1.8f and < 1.8f) cuts[Math.Clamp((int)MathF.Floor((cut + 1.8f) / 1.2f), 0, 2) + 1].Add(i);
            }
            if (cuts[0].Count >= 5 && cuts[4].Count >= 5 && cuts[1..4].Any(c => c.Count >= 5)) _cuts.Add((j, [.. cuts.Select(c => c.ToArray())]));
        }
    }

    // ---- in a pose ----

    public sealed class Posed(int count)
    {
        public readonly float[] Stretched = new float[count], Squashed = new float[count], Twisted = new float[count], Odd = new float[count];
        public readonly List<(int Joint, float Left, int[] Places)> Pinched = [];
        internal readonly float[] Long = new float[count], Short = new float[count];
        internal readonly Quaternion[] Turn = new Quaternion[count];
    }

    // As a clip poses it at a frame of the .anim's.
    public Posed At(Take take, float frame, out Vector3[] at)
    {
        var (local, world, skin) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
        take.Sample(frame / take.Fps, local, new JointPose[local.Length]);
        take.Mesh.ComputeSkin(local, world, skin);
        Place(skin, at = new Vector3[Rest.Length]);
        return Of(at, world);
    }

    public float Area(Vector3[] at, int t) => 0.5f * Vector3.Cross(at[Corners[t * 3 + 1]] - at[Corners[t * 3]], at[Corners[t * 3 + 2]] - at[Corners[t * 3]]).Length();

    // The triangles at these places.
    public IEnumerable<int> Around(IEnumerable<int> places)
    {
        var its = places.ToHashSet();
        for (var t = 0; t < Count; t++) if (its.Contains(Corners[t * 3]) || its.Contains(Corners[t * 3 + 1]) || its.Contains(Corners[t * 3 + 2])) yield return t;
    }

    public void Place(Matrix4x4[] skin, Vector3[] at)
    {
        for (var i = 0; i < at.Length; i++)
        {
            ref readonly var v = ref Mesh.Vertices[First[i]];
            var (p, total) = (Vector3.Zero, 0f);
            for (var k = 0; k < 4; k++)
                if (v.Weights[k] is > 0f and var w) (p, total) = (p + Vector3.Transform(v.Position, skin[v.GetJoint(k)]) * w, total + w);
            at[i] = total > 0f ? p / total : v.Position;
        }
    }

    // Each triangle's stretch (the logarithms of its longest and its shortest) and its turn from rest.
    private void Turned(Vector3[] at, Posed into)
    {
        for (var t = 0; t < Count; t++)
        {
            into.Turn[t] = Quaternion.Identity;
            var (e1, e2, n, ax, bx, by) = _frames[t];
            if (ax <= 0f) continue;
            var a = at[Corners[t * 3]];
            var (u, w) = (at[Corners[t * 3 + 1]] - a, at[Corners[t * 3 + 2]] - a);
            var f1 = u / ax;
            var f2 = (w - f1 * bx) / by;
            var (c11, c12, c22) = (Vector3.Dot(f1, f1), Vector3.Dot(f1, f2), Vector3.Dot(f2, f2));
            var (half, root) = ((c11 + c22) * 0.5f, MathF.Sqrt(MathF.Max((c11 - c22) * (c11 - c22) * 0.25f + c12 * c12, 0f)));
            into.Long[t] = 0.5f * MathF.Log(MathF.Max(half + root, 1e-8f));
            into.Short[t] = 0.5f * MathF.Log(MathF.Max(half - root, 1e-8f));
            // The nearest pair of directions at a right angle: one half way from each.
            var normal = Vector3.Cross(f1, f2);
            if (normal.LengthSquared() < 1e-12f) continue;
            normal = Vector3.Normalize(normal);
            var r1 = f1 + Vector3.Cross(f2, normal);
            if (r1.LengthSquared() < 1e-12f) continue;
            r1 = Vector3.Normalize(r1);
            var r2 = Vector3.Cross(normal, r1);
            into.Turn[t] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Lying(e1, e2, n) * Standing(r1, r2, normal)));
        }
        static Matrix4x4 Standing(Vector3 x, Vector3 y, Vector3 z) => new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        static Matrix4x4 Lying(Vector3 x, Vector3 y, Vector3 z) => Matrix4x4.Transpose(Standing(x, y, z));
    }

    // Cheap, for every frame: how much is wrong at each joint, by the surface.
    public void Sums(Vector3[] at, Posed scratch, float[] sums)
    {
        Array.Clear(sums);
        Turned(at, scratch);
        for (var t = 0; t < Count; t++)
        {
            if (!Fair(t) || _near[t].Length == 0) continue;
            var other = _near[t][0];
            var (gap, turn) = (MathF.Abs(scratch.Long[t] - scratch.Long[other]) / OddStretch, 1f - MathF.Abs(Quaternion.Dot(scratch.Turn[t], scratch.Turn[other])));
            var much = MathF.Max(0f, gap - 0.7f) + MathF.Max(0f, turn - 0.06f) * 6f + MathF.Max(0f, scratch.Long[t] - 0.7f) + MathF.Max(0f, -1f - scratch.Short[t]);
            if (much > 0f) sums[Joint[t]] += MathF.Min(much, 3f) * _frames[t].A * _frames[t].C;
        }
    }

    // Everything of one pose. world: its joints.
    public Posed Of(Vector3[] at, Matrix4x4[] world)
    {
        var posed = new Posed(Count);
        Turned(at, posed);
        var bones = new Quaternion[world.Length];
        for (var j = 0; j < bones.Length; j++) bones[j] = Matrix4x4.Decompose(_unbind[j] * world[j], out _, out var q, out _) ? q : Quaternion.Identity;
        var (longs, shorts) = (new float[256], new float[256]);
        for (var t = 0; t < Count; t++)
        {
            if (!Fair(t)) continue;
            posed.Stretched[t] = MathF.Exp(posed.Long[t]);
            posed.Squashed[t] = MathF.Exp(-posed.Short[t]);
            var near = _near[t];
            if (near.Length < 3) continue;
            var many = Math.Min(near.Length, longs.Length);
            var sum = new Quaternion(0, 0, 0, 0);
            for (var i = 0; i < many; i++)
            {
                (longs[i], shorts[i]) = (posed.Long[near[i]], posed.Short[near[i]]);
                sum += Quaternion.Dot(posed.Turn[near[i]], posed.Turn[t]) < 0f ? -posed.Turn[near[i]] : posed.Turn[near[i]];
            }
            Array.Sort(longs, 0, many);
            Array.Sort(shorts, 0, many);
            var turned = sum.Length() < 1e-6f ? 180f : 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(sum), posed.Turn[t])), 0f, 1f)) * (180f / MathF.PI);
            posed.Odd[t] = MathF.Max(MathF.Abs(posed.Long[t] - longs[many / 2]) / OddStretch, MathF.Max(MathF.Abs(posed.Short[t] - shorts[many / 2]) / OddSquash, turned / OddTurn));

            // About the bone, seen from the bone: the slope of the turn along it.
            var joint = Joint[t];
            var axis = Tails[joint] - Heads[joint];
            // A bone shorter than its limb is thick has no length to turn about.
            if (axis.Length() < 1.2f * Radius[joint]) continue;
            axis = Vector3.Normalize(axis);
            var back = Quaternion.Conjugate(bones[joint]);
            // No turn about it can be told of one that is swung far aside (the inside of a sharp bend).
            float About(int o)
            {
                var q = back * posed.Turn[o];
                var along = Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis);
                return along * along + q.W * q.W < 0.6f ? float.NaN : 2f * MathF.Atan2(along, q.W);
            }
            var (mine, x0) = (About(t), Along(t, axis));
            if (float.IsNaN(mine)) continue;
            var (xx, xy, yy) = (0f, 0f, 0f);
            // The nearest alone: over more of them the steepest part of a turn is lost.
            for (var i = 0; i < Math.Min(_ring[t], many); i++)
            {
                var (x, y) = (Along(near[i], axis) - x0, MathF.IEEERemainder(About(near[i]) - mine, 2f * MathF.PI));
                if (!float.IsNaN(y)) (xx, xy, yy) = (xx + x * x, xy + x * y, yy + y * y);
            }
            // Neighbours all at one height say nothing of what is along it.
            // ... and where the turn doesn't go with it, it is no twist.
            if (xx > _ring[t] * 0.01f * Radius[joint] * Radius[joint] && xy * xy > 0.5f * xx * yy) posed.Twisted[t] = MathF.Abs(xy / xx) * Radius[joint] * (180f / MathF.PI);
        }

        foreach (var (joint, cuts) in _cuts)
        {
            var up = Mesh.Parents[joint];
            while (up >= 0 && Heads[up] == Heads[joint]) up = Mesh.Parents[up];
            if (up < 0) continue;
            var (a, b) = (world[up].Translation, world[joint].Translation);
            var c = Vector3.Transform(Vector3.Transform(Tails[joint], _unbind[joint]), world[joint]);
            // A bend folds a cut the way it goes and leaves it as wide across: only the wider way counts in one.
            var bent = Vector3.Dot(Vector3.Normalize(b - a), Vector3.Normalize(c - b)) - Vector3.Dot(Vector3.Normalize(Heads[joint] - Heads[up]), Vector3.Normalize(Tails[joint] - Heads[joint])) is < -0.06f or > 0.06f;
            float Thick(int[] cut) => Wide(cut, Rest, bent) is > 1e-6f and var was ? Wide(cut, at, bent) / was : 1f;
            // Above a shoulder or a hip is the body, which is no cut of the limb.
            var beside = Stub(joint) ? Thick(cuts[4]) : (Thick(cuts[0]) + Thick(cuts[4])) * 0.5f;
            var (least, thin) = (1f, cuts[2]);
            foreach (var cut in cuts[1..4]) if (cut.Length >= 5 && Thick(cut) / MathF.Max(beside, 0.05f) is var left && left < least) (least, thin) = (left, cut);
            if (least < PinchLeast) posed.Pinched.Add((joint, least, thin));
        }
        return posed;
    }

    // How wide these places lie: the widest way, or the middle of the two widest. Turning them changes nothing.
    private static float Wide(int[] cut, Vector3[] of, bool widest)
    {
        var middle = Vector3.Zero;
        foreach (var i in cut) middle += of[i] / cut.Length;
        var (xx, yy, zz, xy, xz, yz) = (0f, 0f, 0f, 0f, 0f, 0f);
        foreach (var i in cut)
        {
            var d = of[i] - middle;
            (xx, yy, zz, xy, xz, yz) = (xx + d.X * d.X, yy + d.Y * d.Y, zz + d.Z * d.Z, xy + d.X * d.Y, xz + d.X * d.Z, yz + d.Y * d.Z);
        }
        // The eigenvalues of what they spread, the greatest first.
        var mean = (xx + yy + zz) / 3f;
        var spread = MathF.Sqrt(((xx - mean) * (xx - mean) + (yy - mean) * (yy - mean) + (zz - mean) * (zz - mean) + 2f * (xy * xy + xz * xz + yz * yz)) / 6f);
        if (spread < 1e-12f) return MathF.Sqrt(mean / cut.Length);
        var (x, y, z, u, v, w) = ((xx - mean) / spread, (yy - mean) / spread, (zz - mean) / spread, xy / spread, xz / spread, yz / spread);
        var angle = MathF.Acos(Math.Clamp((x * (y * z - w * w) - u * (u * z - w * v) + v * (u * w - y * v)) * 0.5f, -1f, 1f)) / 3f;
        var first = mean + 2f * spread * MathF.Cos(angle);
        var last = mean + 2f * spread * MathF.Cos(angle + 2f * MathF.PI / 3f);
        var second = 3f * mean - first - last;
        return MathF.Sqrt(MathF.Max(widest ? first : MathF.Sqrt(MathF.Max(first * second, 0f)), 0f) / cut.Length);
    }

    private bool Stub(int joint) => Canonical[joint] is "leftarm" or "rightarm" or "leftupleg" or "rightupleg";

    private float Along(int t, Vector3 axis) => Vector3.Dot(Rest[Corners[t * 3]] + Rest[Corners[t * 3 + 1]] + Rest[Corners[t * 3 + 2]], axis) / 3f;
}
