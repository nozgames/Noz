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
//
//  Its neighbours are the triangles near it over the surface, by rings until there are enough of them: near
//  small faces and near large ones alike. What is compared is their middle value, so that one more odd face
//  among them changes nothing.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.AutoRig;

namespace NoZ.Art;

public sealed class Skin
{
    public const float StretchMost = 2.5f, TwistMost = 150f;     // a sound forearm turned by 120 degrees has 60
    private const float OddStretch = 0.6f, OddSquash = 0.9f, OddTurn = 50f;         // logarithms (1.8 and 2.5 times), degrees
    private const int Enough = 14;

    public readonly SkinnedMesh Mesh;
    public readonly int Count;                          // triangles
    public readonly float Height;
    public readonly float Size;                         // the same, but of what lies flat, a sheet or a car, half its length
    public readonly int[] First, Corners;               // a place's vertex; the triangles' corners by place
    public readonly int[] Joint;                        // the joint a triangle is told by
    public readonly string[] Names;                     // the joints', without what stands before a colon
    public readonly string[] Canonical;
    public readonly Vector3[] Rest;                     // places
    public readonly float[] Radius;                     // of the limb at each joint
    public readonly int[] Told;                         // the joint a joint is told by: a finger the hand
    public readonly Vector3[] Heads, Tails;             // of the joints at rest

    private readonly int[][] _near;                     // the nearest ring first
    private readonly int[] _ring;                       // how many are in it
    private readonly (Vector3 E1, Vector3 E2, Vector3 N, float A, float B, float C)[] _frames;      // B's place is (A, 0), C's (B, C)
    private readonly Matrix4x4[] _unbind;

    // What the joints of a person are told by: a finger is the hand's, a twist bone its limb's.
    private static readonly HashSet<string> Person = ["hips", "spine", "spine1", "spine2", "neck", "head", "leftshoulder", "leftarm", "leftforearm", "lefthand", "rightshoulder", "rightarm", "rightforearm", "righthand",
        "leftupleg", "leftleg", "leftfoot", "rightupleg", "rightleg", "rightfoot"];

    private static readonly ConditionalWeakTable<SkinnedMesh, Lazy<Skin>> Known = [];

    // Once for each mesh, whoever asks: nothing in it changes.
    public static Skin Of(SkinnedMesh mesh) => Known.GetValue(mesh, m => new(() => new Skin(m))).Value;

    public static bool IsPerson(string bone) => ClipNames.Canonical(bone) is var name && (Person.Contains(name) || name.StartsWith("lefthand", StringComparison.Ordinal) || name.StartsWith("righthand", StringComparison.Ordinal));

    // Of a copy whose form is that of another, and only its weights are not: what goes by the form alone is taken over.
    public static Skin Of(SkinnedMesh mesh, Skin like) => Known.GetValue(mesh, m => new(() => new Skin(m, like))).Value;

    private Skin(SkinnedMesh mesh, Skin? like = null)
    {
        using var spent = Spent.On(Spent.Skin);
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
        Height = Rest.Length == 0 ? 1e-3f : MathF.Max(Rest.Max(p => p.Y) - Rest.Min(p => p.Y), 1e-3f);        // one of bones and props alone has no skin
        Size = Rest.Length == 0 ? Height : MathF.Max(Height, 0.5f * MathF.Max(Rest.Max(p => p.X) - Rest.Min(p => p.X), Rest.Max(p => p.Z) - Rest.Min(p => p.Z)));

        Canonical = [.. mesh.JointNames.Select(ClipNames.Canonical)];
        Names = [.. mesh.JointNames.Select(n => n[(n.LastIndexOf(':') + 1)..])];
        var person = Canonical.Contains("hips");
        var told = Told = new int[Names.Length];
        for (var j = 0; j < told.Length; j++) told[j] = !person || Person.Contains(Canonical[j]) || mesh.Parents[j] < 0 ? j : told[mesh.Parents[j]];

        // ---- the skeleton at rest ----
        // As the vertices lie in the file: the import may turn the pose it rests in.
        _unbind = mesh.InverseBindMatrices;
        Heads = [.. _unbind.Select(m => Matrix4x4.Invert(m, out var bind) ? bind.Translation : Vector3.Zero)];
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
        if (like != null && like.Rest.AsSpan().SequenceEqual(Rest) && like.Corners.AsSpan().SequenceEqual(Corners)) { (_frames, _near, _ring) = (like._frames, like._near, like._ring); return; }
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

    // ---- in a pose ----

    public sealed class Posed(int count)
    {
        public readonly float[] Stretched = new float[count], Squashed = new float[count], Twisted = new float[count], Odd = new float[count];
        internal readonly float[] Long = new float[count], Short = new float[count];
        internal readonly Quaternion[] Turn = new Quaternion[count];
    }

    // As a clip poses it at a frame of the .anim's.
    // only: these triangles alone are worked out, to the same numbers.
    public Posed At(Take take, float frame, out Vector3[] at, out Matrix4x4[] skin, int[]? only = null)
    {
        var (local, world) = (new JointPose[take.Mesh.JointCount], new Matrix4x4[take.Mesh.JointCount]);
        skin = new Matrix4x4[local.Length];
        take.Sample(frame / take.Fps, local, new JointPose[local.Length]);
        take.Mesh.ComputeSkin(local, world, skin);
        Place(skin, at = new Vector3[Rest.Length]);
        return Of(at, world, only);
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
        for (var i = 0; i < at.Length; i++) at[i] = Placed(skin, i);
    }

    public Vector3 Placed(Matrix4x4[] skin, int place)
    {
        ref readonly var v = ref Mesh.Vertices[First[place]];
        var (p, total) = (Vector3.Zero, 0f);
        for (var k = 0; k < 4; k++)
            if (v.Weights[k] is > 0f and var w) (p, total) = (p + Vector3.Transform(v.Position, skin[v.GetJoint(k)]) * w, total + w);
        return total > 0f ? p / total : v.Position;
    }

    // Each triangle's stretch (the logarithms of its longest and its shortest) and its turn from rest.
    private void Turned(Vector3[] at, Posed into, IReadOnlyList<int>? only = null)
    {
        for (var n = 0; n < (only?.Count ?? Count); n++)
        {
            var t = only == null ? n : only[n];
            into.Turn[t] = Quaternion.Identity;
            var (e1, e2, up, ax, bx, by) = _frames[t];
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
            into.Turn[t] = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(Lying(e1, e2, up) * Standing(r1, r2, normal)));
        }
        static Matrix4x4 Standing(Vector3 x, Vector3 y, Vector3 z) => new(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        static Matrix4x4 Lying(Vector3 x, Vector3 y, Vector3 z) => Matrix4x4.Transpose(Standing(x, y, z));
    }

    // The triangle that one is held against in Sums, -1: it is none that counts there.
    public int Beside(int t) => Fair(t) && _near[t].Length > 0 ? _near[t][0] : -1;

    // Cheap, for every frame: how much is wrong at each joint, by the surface. which: of these triangles; both: those and the ones beside them.
    public void Sums(Vector3[] at, Posed scratch, float[] sums, int[] which, int[] both)
    {
        Array.Clear(sums);
        Turned(at, scratch, both);
        foreach (var t in which)
        {
            var other = _near[t][0];
            var (gap, turn) = (MathF.Abs(scratch.Long[t] - scratch.Long[other]) / OddStretch, 1f - MathF.Abs(Quaternion.Dot(scratch.Turn[t], scratch.Turn[other])));
            var much = MathF.Max(0f, gap - 0.7f) + MathF.Max(0f, turn - 0.06f) * 6f + MathF.Max(0f, scratch.Long[t] - 0.7f) + MathF.Max(0f, -1f - scratch.Short[t]);
            if (much > 0f) sums[Joint[t]] += MathF.Min(much, 3f) * _frames[t].A * _frames[t].C;
        }
    }

    // Everything of one pose. world: its joints.
    public Posed Of(Vector3[] at, Matrix4x4[] world, int[]? only = null)
    {
        var posed = new Posed(Count);
        Turned(at, posed, only == null ? null : [.. only.Concat(only.SelectMany(t => _near[t] ?? [])).Distinct()]);
        var bones = new Quaternion[world.Length];
        for (var j = 0; j < bones.Length; j++) bones[j] = Matrix4x4.Decompose(_unbind[j] * world[j], out _, out var q, out _) ? q : Quaternion.Identity;
        var (longs, shorts) = (new float[256], new float[256]);
        for (var n = 0; n < (only?.Length ?? Count); n++)
        {
            var t = only == null ? n : only[n];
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
            var turned = sum.Length() < 1e-6f ? 180f : 2f * MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(Quaternion.Normalize(sum), posed.Turn[t])), 0f, 1f)) * (180f / MathF.PI);
            posed.Odd[t] = MathF.Max(MathF.Abs(posed.Long[t] - Middle(longs.AsSpan(0, many))) / OddStretch, MathF.Max(MathF.Abs(posed.Short[t] - Middle(shorts.AsSpan(0, many))) / OddSquash, turned / OddTurn));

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

        return posed;
    }

    // What would stand in the middle if they were sorted. They are put in another order.
    public static float Middle(Span<float> of)
    {
        var (low, high, middle) = (0, of.Length - 1, of.Length / 2);
        while (low < high)
        {
            var (by, i, j) = (of[(low + high) / 2], low, high);
            while (i <= j)
            {
                while (of[i] < by) i++;
                while (of[j] > by) j--;
                if (i > j) break;
                (of[i], of[j]) = (of[j], of[i]);
                (i, j) = (i + 1, j - 1);
            }
            if (middle <= j) high = j;
            else if (middle >= i) low = i;
            else break;
        }
        return of[middle];
    }

    private float Along(int t, Vector3 axis) => Vector3.Dot(Rest[Corners[t * 3]] + Rest[Corners[t * 3 + 1]] + Rest[Corners[t * 3 + 2]], axis) / 3f;
}
