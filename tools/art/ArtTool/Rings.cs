//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How thin a limb gets where one joint hands it to the next. A ring is cut round it where the joint (with all
//  that hangs on it) has a given share of the weight, through the skin and through each piece of cloth by itself:
//  there the skin follows two bones at once, and falls in on itself when one is turned far against the other.
//  In a pose the same places are measured again. A bend folds a ring one way and leaves it as wide across: only
//  what got thinner from every side counts, so a bent elbow is none and a wrung wrist is.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ.Art;

public sealed class Rings
{
    // Points: on the way from a place to another. Lengths: how much of the ring each stands for.
    public sealed record Ring(int Joint, (int A, int B, float To)[] Points, float[] Lengths, float Wide)
    {
        public IEnumerable<int> Places => Points.SelectMany(p => new[] { p.A, p.B });
    }

    // Left: the share of its width that is left. Gone: about how much of a limb there is no more, m2 as one sees it.
    public readonly record struct Thin(int Joint, float Left, float Gone, Ring Ring);

    public const float LeftLeast = 0.45f;               // a wrist at 0.43 is seen to be a thread, a sleeve at 0.5 is not seen
    private const float Open = 0.25f, Least = 0.004f;   // a ring that is not closed, of its length; one too small to be a limb, of the height
    private static readonly float[] Shares = [0.2f, 0.35f, 0.5f, 0.65f, 0.8f];

    public readonly List<Ring> All = [];

    private static readonly ConditionalWeakTable<Model, Rings> Known = [];
    private readonly Skin _skin;
    private readonly int[] _places;                     // that rings go by

    public static Rings Of(Model model) => Known.GetValue(model, m => new Rings(Skin.Of(m.Skeleton)));

    public Rings(Skin skin)
    {
        _skin = skin;
        var mesh = skin.Mesh;
        for (var j = 0; j < skin.Heads.Length; j++)
        {
            if (skin.Told[j] != j || mesh.Parents[j] < 0) continue;
            var under = new bool[skin.Heads.Length];
            for (var k = 0; k < under.Length; k++) under[k] = k == j || mesh.Parents[k] >= 0 && under[mesh.Parents[k]];
            var share = new float[skin.Rest.Length];
            for (var i = 0; i < share.Length; i++)
            {
                ref readonly var v = ref mesh.Vertices[skin.First[i]];
                var total = 0f;
                for (var k = 0; k < 4; k++)
                {
                    total += v.Weights[k];
                    if (v.Weights[k] > 0f && under[v.GetJoint(k)]) share[i] += v.Weights[k];
                }
                if (total > 0f) share[i] /= total;
            }
            foreach (var level in Shares) Cut(j, level, share);
        }
        _places = [.. All.SelectMany(r => r.Places).Distinct()];
    }

    private void Cut(int joint, float level, float[] share)
    {
        // A line through each triangle that has places on both sides, from edge to edge.
        var lines = new Dictionary<(int, int), List<(int, int)>>();
        Span<(int, int)> cut = stackalloc (int, int)[2];
        for (var t = 0; t < _skin.Count; t++)
        {
            var n = 0;
            for (var e = 0; e < 3 && n < 2; e++)
            {
                var (a, b) = (_skin.Corners[t * 3 + e], _skin.Corners[t * 3 + (e + 1) % 3]);
                if (a != b && share[a] > level != share[b] > level) cut[n++] = (Math.Min(a, b), Math.Max(a, b));
            }
            if (n < 2 || cut[0] == cut[1]) continue;
            if (lines.TryGetValue(cut[0], out var one)) one.Add(cut[1]); else lines[cut[0]] = [cut[1]];
            if (lines.TryGetValue(cut[1], out var two)) two.Add(cut[0]); else lines[cut[1]] = [cut[0]];
        }
        // Cloth may be open: from its ends first.
        foreach (var first in lines.OrderBy(l => l.Value.Count).Select(l => l.Key).ToArray())
        {
            var chain = new List<(int A, int B)>();
            for ((int, int)? at = first; at is { } here && lines.Remove(here, out var ways); )
            {
                chain.Add(here);
                at = ways.Where(lines.ContainsKey).Select(w => ((int, int)?)w).FirstOrDefault();
            }
            if (chain.Count < 5) continue;
            (int A, int B, float To)[] points = [.. chain.Select(c => (c.A, c.B, (level - share[c.A]) / (share[c.B] - share[c.A])))];
            var rest = On(points, _skin.Rest);
            var lengths = new float[points.Length];
            for (var i = 0; i < lengths.Length; i++) lengths[i] = 0.5f * (Vector3.Distance(rest[i], rest[(i + 1) % lengths.Length]) + Vector3.Distance(rest[i], rest[(i + lengths.Length - 1) % lengths.Length]));
            if (Vector3.Distance(rest[0], rest[^1]) > Open * lengths.Sum()) continue;
            var (wide, narrow) = Widths(rest, lengths);
            if (narrow > Least * _skin.Height && Round(rest, joint)) All.Add(new Ring(joint, points, lengths, wide));
        }
    }

    // Whether it goes round the bone, or round the one before it: a patch of cloth beside it is no limb.
    private bool Round(Vector3[] at, int joint)
    {
        var head = _skin.Heads[joint];
        foreach (var axis in new[] { _skin.Tails[joint] - head, head - _skin.Heads[_skin.Mesh.Parents[joint]] })
        {
            if (axis.LengthSquared() < 1e-10f) continue;
            var z = Vector3.Normalize(axis);
            var x = Vector3.Normalize(Vector3.Cross(z, MathF.Abs(z.X) < 0.8f ? Vector3.UnitX : Vector3.UnitY));
            var y = Vector3.Cross(z, x);
            float Turn(int i) => MathF.Atan2(Vector3.Dot(at[i % at.Length] - head, y), Vector3.Dot(at[i % at.Length] - head, x));
            if (MathF.Abs(Enumerable.Range(0, at.Length).Sum(i => MathF.IEEERemainder(Turn(i + 1) - Turn(i), MathF.Tau))) > 5f) return true;
        }
        return false;
    }

    private static Vector3[] On((int A, int B, float To)[] points, Vector3[] at) => [.. points.Select(p => Vector3.Lerp(at[p.A], at[p.B], p.To))];

    // Its two widths, as those of a round one that lies as far from its middle.
    private static (float Wide, float Narrow) Widths(Vector3[] at, float[] lengths)
    {
        var total = lengths.Sum();
        var middle = Vector3.Zero;
        for (var i = 0; i < at.Length; i++) middle += at[i] * (lengths[i] / total);
        var (xx, yy, zz, xy, xz, yz) = (0f, 0f, 0f, 0f, 0f, 0f);
        for (var i = 0; i < at.Length; i++)
        {
            var (d, w) = (at[i] - middle, lengths[i] / total);
            (xx, yy, zz, xy, xz, yz) = (xx + w * d.X * d.X, yy + w * d.Y * d.Y, zz + w * d.Z * d.Z, xy + w * d.X * d.Y, xz + w * d.X * d.Z, yz + w * d.Y * d.Z);
        }
        // The greatest two of the spread's eigenvalues.
        var mean = (xx + yy + zz) / 3f;
        var spread = MathF.Sqrt(((xx - mean) * (xx - mean) + (yy - mean) * (yy - mean) + (zz - mean) * (zz - mean) + 2f * (xy * xy + xz * xz + yz * yz)) / 6f);
        var (first, second) = (mean, mean);
        if (spread > 1e-12f)
        {
            var (x, y, z, u, v, s) = ((xx - mean) / spread, (yy - mean) / spread, (zz - mean) / spread, xy / spread, xz / spread, yz / spread);
            var angle = MathF.Acos(Math.Clamp((x * (y * z - s * s) - u * (u * z - s * v) + v * (u * s - y * v)) * 0.5f, -1f, 1f)) / 3f;
            first = mean + 2f * spread * MathF.Cos(angle);
            second = 3f * mean - first - (mean + 2f * spread * MathF.Cos(angle + 2f * MathF.PI / 3f));
        }
        return (MathF.Sqrt(MathF.Max(8f * first, 0f)), MathF.Sqrt(MathF.Max(8f * second, 0f)));
    }

    // The thinnest ring of each joint in a pose. skin: its joints' matrices. only: of these joints.
    public List<Thin> In(Matrix4x4[] skin, bool[]? only = null)
    {
        var at = new Vector3[_skin.Rest.Length];
        if (only == null) foreach (var i in _places) at[i] = _skin.Placed(skin, i);
        else foreach (var ring in All) if (only[ring.Joint]) foreach (var (a, b, _) in ring.Points) (at[a], at[b]) = (_skin.Placed(skin, a), _skin.Placed(skin, b));
        var found = new List<Thin>();
        foreach (var its in (only == null ? All : All.Where(r => only[r.Joint])).GroupBy(r => r.Joint))
        {
            // A joint drawn smaller is meant to be.
            var small = MathF.Min(1f, 0.5f * (Size(skin[its.Key]) + Size(skin[_skin.Mesh.Parents[its.Key]])));
            var worst = its.Select(r => Widths(On(r.Points, at), r.Lengths).Wide / (r.Wide * MathF.Max(small, 1e-3f)) is var left ? new Thin(r.Joint, left, r.Wide * r.Wide * MathF.Max(1f - left, 0f), r) : default).MinBy(t => t.Left);
            found.Add(worst);
        }
        return found;
        static float Size(Matrix4x4 m) => MathF.Cbrt(MathF.Abs(m.GetDeterminant()));
    }

    // Those too thin, the thinnest first. The same place of a sleeve is the shoulder's and the arm's: told once, by
    // the one further out, which is the one that is turned.
    public List<Thin> Told(IEnumerable<Thin> thins)
    {
        var (told, places) = (new List<Thin>(), new HashSet<int>());
        foreach (var thin in thins.Where(t => t.Left < LeftLeast).OrderBy(t => MathF.Round(t.Left, 1)).ThenByDescending(t => t.Joint))
        {
            if (thin.Ring.Points.Count(p => places.Contains(p.A) || places.Contains(p.B)) * 3 > thin.Ring.Points.Length) continue;
            places.UnionWith(_skin.Around(thin.Ring.Places).SelectMany(t => _skin.Corners[(t * 3)..(t * 3 + 3)]));
            told.Add(thin);
        }
        return told;
    }

    // A number a triangle, 1 at the limit.
    public float[] Heat(Matrix4x4[] skin)
    {
        var values = new float[_skin.Count];
        foreach (var thin in In(skin).Where(t => t.Left < LeftLeast))
            foreach (var t in _skin.Around(thin.Ring.Places)) values[t] = MathF.Max(values[t], LeftLeast / MathF.Max(thin.Left, 0.05f));
        return values;
    }

    // The joints of a person's limbs no ring goes round: nobody knows how thin it gets there.
    public string[] Unseen => [.. Enumerable.Range(0, _skin.Names.Length).Where(j => Limbs.Contains(_skin.Canonical[j]) && !All.Exists(r => r.Joint == j)).Select(NameOf)];
    private static readonly string[] Limbs = ["head", .. new[] { "arm", "forearm", "hand", "upleg", "leg", "foot" }.SelectMany(n => new[] { "left" + n, "right" + n })];

    // How far the joint is turned about its own length against the one before it, from rest: degrees.
    public float Rolled(Matrix4x4[] skin, int joint)
    {
        var axis = _skin.Tails[joint] - _skin.Heads[joint];
        if (axis.LengthSquared() < 1e-10f || !Matrix4x4.Decompose(skin[joint], out _, out var its, out _) || !Matrix4x4.Decompose(skin[_skin.Mesh.Parents[joint]], out _, out var before, out _)) return 0f;
        var q = Quaternion.Conjugate(before) * its;
        return MathF.Abs(MathF.IEEERemainder(2f * MathF.Atan2(Vector3.Dot(new Vector3(q.X, q.Y, q.Z), Vector3.Normalize(axis)), q.W), MathF.Tau)) * (180f / MathF.PI);
    }

    public string NameOf(int joint) => _skin.Names[joint];
    public string Before(int joint) => _skin.Names[_skin.Told[_skin.Mesh.Parents[joint]]];

    public string Turned(int joint, Matrix4x4[] skin) => FormattableString.Invariant($"turned {Rolled(skin, joint):0} degrees about its length against {Before(joint)}");
}
