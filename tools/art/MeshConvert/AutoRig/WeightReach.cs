//
//  The weights of a new cloth, from a character that already deforms on the same skeleton: the art tool's
//  `weights <what> from=<mesh>`. WeightCopy asks each vertex' own weights which part of the body it belongs to
//  and copies nothing from afar. A cloth made from nothing has no weights to ask, and it never lies on the other
//  one's surface but beside it. So here the place alone answers, however far it is, on the reference laid onto
//  this skeleton: each place by its bone and its share of the way along it. Across the bone it keeps its metres:
//  how thick a limb is under a cloth that is half made can't be measured, and guessed widths did worse than none.
//
//
//    whose     the nearest surface, where three things make another one count as farther. It faces another way
//    surface   (the flank beside a sleeve, the other leg's inside; a lining, which faces the body, still finds
//              the skin under it before the far side of the trunk). The vertex would lie under it and not over it
//              (a hand beside the trousers: a cloth lies outside of what it covers). And, the second time round,
//              it hangs on other bones than what the cloth round the vertex found: a sleeve that touches the
//              trunk with one corner stays a sleeve.
//    sides     the mean of the place and of its mirror image with left and right swapped, where the two agree;
//              else the nearer one. Of a bone whose pair can't be told (BoneSides) the place alone.
//    a guess   is told as one by who asked: what lies far off (Far), what might as well be another part's (Rival).
//

using System.Numerics;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class ReachField
{
    public CopyField Fit = new();
    public float[][] W = [];                // [vertex][target bone], 1 in sum; empty: not asked for, or nothing within
    public float[] Far = [];                // metres to where they were read (NaN: none)
    public float[] Rival = [];              // how much farther the next part of the body counts, times what this one does; not one joined to it
    public string[] Other = [];             // that part's bone
}

public static class WeightReach
{
    public const float Facing = 0.25f;          // the cosine from which on it faces the same way
    public const float Turned = 0.06f;          // of the height: what a surface that faces the other way counts as farther
    public const float Foreign = 0.03f;         // of the height: the same of one on other bones than the cloth round it
    public const float Under = 1.5f;            // times as far again counts what the vertex would lie under
    private const float Torn = 0.7f;            // two joined corners that share less than this are a border
    private const int Bunch = 16;
    private const int Rounds = 2, Spread = 6, Soften = 8;

    // within: metres, beyond which nothing is taken. of: the reference's faces that answer (as in the file it was read from), all without.
    // limb: whether a vertex may take from a surface that hangs most on this bone.
    public static ReachField Find(Rigged reference, RigMesh mesh, CopyBones bones, float cx, bool[] taken, float within = float.MaxValue, Func<int, bool>? of = null, Func<int, int, bool>? limb = null)
    {
        var fit = WeightCopy.Fit(reference, mesh, bones, sections: false);
        // What swings on the other one and isn't here hangs with the bone it swings on.
        for (var r = 0; r < fit.RefToTarget.Length; r++)
            for (var up = r; fit.RefToTarget[r] < 0 && (up = reference.Bones[up].ParentIndex) >= 0;) fit.RefToTarget[r] = fit.RefToTarget[up];
        var (count, n, tris, warped) = (bones.Count, mesh.P.Length, reference.Mesh.Tris, fit.Warped);
        var (centre, radius, normal, weights) = (new Vector3[tris.Length], new float[tris.Length], new Vector3[tris.Length], new (int Bone, float W)[tris.Length][]);
        for (var t = 0; t < tris.Length; t++)
        {
            if (of != null && !of(reference.Mesh.FaceSource[reference.Mesh.TriFace[t]])) { weights[t] = []; continue; }
            var (a, b, c) = tris[t];
            centre[t] = (warped[a] + warped[b] + warped[c]) / 3f;
            radius[t] = MathF.Sqrt(MathF.Max((warped[a] - centre[t]).LengthSquared(), MathF.Max((warped[b] - centre[t]).LengthSquared(), (warped[c] - centre[t]).LengthSquared())));
            var cross = Vector3.Cross(warped[b] - warped[a], warped[c] - warped[a]);
            normal[t] = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
            var sum = new Dictionary<int, float>();
            foreach (var corner in new[] { a, b, c })
                foreach (var (bone, w) in reference.W[corner])
                    if (fit.RefToTarget[bone] is var to and >= 0) sum[to] = sum.GetValueOrDefault(to) + w / 3f;
            weights[t] = [.. sum.Select(s => (s.Key, s.Value))];
        }
        // Of so many triangles one after the other the ball they are in, a little wide.
        var bunches = new (Vector3 Middle, float Reach)[(tris.Length + Bunch - 1) / Bunch];
        for (var b = 0; b < bunches.Length; b++)
        {
            var its = Enumerable.Range(b * Bunch, Math.Min(Bunch, tris.Length - b * Bunch)).Where(t => normal[t] != Vector3.Zero).ToArray();
            if (its.Length == 0) { bunches[b] = (Vector3.Zero, float.NegativeInfinity); continue; }
            var middle = its.Aggregate(Vector3.Zero, (sum, t) => sum + centre[t]) / its.Length;
            bunches[b] = (middle, its.Max(t => (centre[t] - middle).Length() + radius[t]) * 1.0001f + 1e-5f);
        }
        int[] main = [.. weights.Select(w => w.Length > 0 ? w.MaxBy(x => x.W).Bone : -1)];
        // The body's height, not that of the piece.
        var height = warped.Max(p => p.Y) - warped.Min(p => p.Y);
        var (turned, foreign, sides) = (Turned * height, Foreign * height, new BoneSides(bones.Short, bones.Head, bones.Parent));

        // How far a triangle counts from there. None: as what is within `below` is wanted only.
        float Counts(int t, Vector3 p, Vector3 facing, bool swap, float[]? own, float below, out float far, out Vector3 at)
        {
            (far, at) = (0f, default);
            if (normal[t] == Vector3.Zero) return float.MaxValue;
            var way = Vector3.Dot(normal[t], facing);
            var more = way >= Facing ? 0f : turned * (Facing - way) / (1f + Facing);
            if (own != null)
            {
                var share = 0f;
                foreach (var (bone, w) in weights[t]) if ((swap ? sides[bone] : bone) is >= 0 and var k) share += MathF.Min(w, own[k]);
                more += (1f - MathF.Min(share, 1f)) * foreign;
            }
            if ((p - centre[t]).Length() - radius[t] + more >= below) return float.MaxValue;
            var (a, b, c) = tris[t];
            var off = p - WeightCopy.Closest(p, warped[a], warped[b], warped[c], out at);
            far = off.Length();
            // Only of what faces as it does: a lining lies over a skin that faces it.
            return far + more + Under * MathF.Max(0f, way >= Facing ? -Vector3.Dot(off, normal[t]) : 0f);
        }

        (int Tri, float Counts, float Far, Vector3 At) Look(Vector3 p, Vector3 facing, bool swap, float[]? own, Func<int, bool>? which = null)
        {
            var best = (Tri: -1, Counts: float.MaxValue, Far: float.NaN, At: Vector3.Zero);
            void Ask(int b)
            {
                for (var t = b * Bunch; t < Math.Min(b * Bunch + Bunch, tris.Length); t++)
                    if (which == null || which(t))
                        if (Counts(t, p, facing, swap, own, best.Counts, out var far, out var at) is var counts && counts < best.Counts) best = (t, counts, far, at);
            }
            // The nearest bunch says how much is too much; then all in their order, so that of two that count the same the first is told.
            var (first, least) = (-1, float.MaxValue);
            for (var b = 0; b < bunches.Length; b++) if ((p - bunches[b].Middle).Length() - bunches[b].Reach is var off && off < least) (first, least) = (b, off);
            if (first >= 0) Ask(first);
            if (best.Tri >= 0) best = (-1, MathF.BitIncrement(best.Counts), float.NaN, Vector3.Zero);
            for (var b = 0; b < bunches.Length; b++) if ((p - bunches[b].Middle).Length() - bunches[b].Reach < best.Counts) Ask(b);
            return best;
        }

        // False: there is a bone whose pair on the other side cannot be told.
        bool Read(int t, Vector3 at, bool swap, float[] into)
        {
            var lone = 0f;
            var (a, b, c) = tris[t];
            foreach (var (corner, share) in new[] { (a, at.X), (b, at.Y), (c, at.Z) })
                foreach (var (bone, w) in reference.W[corner])
                {
                    if (fit.RefToTarget[bone] is not (>= 0 and var to)) continue;
                    if (sides[to] == BoneSides.Untold) lone += share * w;
                    if ((swap ? sides[to] : to) is >= 0 and var k) into[k] += share * w;
                }
            var sum = into.Sum();
            if (sum > 1e-6f) for (var b2 = 0; b2 < into.Length; b2++) into[b2] /= sum;
            return lone < 0.02f;
        }

        var field = new ReachField { Fit = fit, W = new float[n][], Far = new float[n], Rival = new float[n], Other = new string[n] };
        float[][]? about = null;
        for (var round = 0; round < Rounds; round++)
        {
            var last = round == Rounds - 1;
            Parallel.For(0, n, v =>
            {
                field.W[v] = [];
                (field.Far[v], field.Rival[v], field.Other[v]) = (float.NaN, float.MaxValue, "");
                if (!taken[v]) return;
                var (p, facing, own) = (mesh.P[v], mesh.Normal[v], about?[v]);
                var (q, mirrored) = (p with { X = 2f * cx - p.X }, facing with { X = -facing.X });
                var (here, there) = limb == null ? (Look(p, facing, false, own), Look(q, mirrored, true, own))
                    : (Look(p, facing, false, own, t => main[t] >= 0 && limb(v, main[t])), Look(q, mirrored, true, own, t => main[t] >= 0 && sides[main[t]] is >= 0 and var o && limb(v, o)));
                if (there.Tri < 0) there = here;
                if (here.Tri < 0 || MathF.Min(here.Far, there.Far) > within) return;
                var (a, b) = (new float[count], new float[count]);
                var both = Read(here.Tri, here.At, false, a) & Read(there.Tri, there.At, true, b);
                if (!both) there = here;
                else if (Alike(a, b) >= 0.5f || MathF.Abs(p.X - cx) < 0.01f)
                    for (var k = 0; k < count; k++) a[k] = (a[k] + b[k]) * 0.5f;
                else if (there.Counts < here.Counts) (a, here) = (b, there);
                else there = here;
                if (a.Sum() < 1e-6f) return;
                (field.W[v], field.Far[v]) = (a, MathF.Min(here.Far, there.Far));
                if (!last) return;
                // Another part: nothing of what was found, and no bone joined to it.
                var most = Array.IndexOf(a, a.Max());
                var rival = Look(p, facing, false, own, t => main[t] is >= 0 and var to && to != most && bones.Parent[to] != most && bones.Parent[most] != to && a[to] < 0.1f);
                if (rival.Tri < 0) return;
                field.Rival[v] = (rival.Counts + 0.002f) / (here.Counts + 0.002f);
                field.Other[v] = bones.Short[main[rival.Tri]];
            });
            if (last) break;
            // What the cloth round each one found, the near ones' word first.
            about = [.. field.W.Select(w => w.Length > 0 ? w : new float[count])];
            var sure = new float[n];
            for (var v = 0; v < n; v++) sure[v] = field.W[v].Length > 0 ? 1f / (1f + MathF.Pow(field.Far[v] / (0.01f * height), 2f)) : 0f;
            for (var pass = 0; pass < Spread; pass++)
            {
                var (now, was) = (about, sure);
                (about, sure) = (new float[n][], new float[n]);
                Parallel.For(0, n, v =>
                {
                    about[v] = now[v];
                    sure[v] = was[v];
                    if (!taken[v]) return;
                    var sum = new float[count];
                    var all = 0f;
                    foreach (var o in mesh.Adj[v].Append(v))
                    {
                        if (was[o] <= 0f) continue;
                        for (var k = 0; k < count; k++) sum[k] += now[o][k] * was[o];
                        all += was[o];
                    }
                    if (all <= 0f) return;
                    for (var k = 0; k < count; k++) sum[k] /= all;
                    (about[v], sure[v]) = (sum, all / (mesh.Adj[v].Count + 1));
                });
            }
        }
        // Two corners side by side may have been read far apart: all are softened once, and where a border is so hard
        // that it would tear in a bend the ones at it again and again.
        for (var pass = 0; pass <= Soften; pass++)
        {
            var read = field.W;
            var next = new float[n][];
            Parallel.For(0, n, v =>
            {
                next[v] = read[v];
                if (read[v].Length == 0 || mesh.Adj[v].Where(o => read[o].Length > 0).ToArray() is not { Length: > 0 } near) return;
                if (pass > 0 && near.All(o => Alike(read[v], read[o]) > Torn)) return;
                next[v] = [.. read[v].Select((x, b) => 0.5f * x + 0.5f * near.Average(o => read[o][b]))];
            });
            field.W = next;
        }
        return field;
    }

    public static float Alike(float[] a, float[] b)
    {
        var sum = 0f;
        for (var k = 0; k < a.Length; k++) sum += MathF.Min(a[k], b[k]);
        return sum;
    }
}
