//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which triangle of another mesh answers for a place (WeightReach): the one that counts as nearest, the first of those that count the same.
//  Sixteen after another are in a ball, and those of a ball that is too far away are not asked.
//

using System.Numerics;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class ReachSearch
{
    private const int Bunch = 16;
    private const float Spare = 0.99999f;               // of a distance: what is left out for being too far away is so whatever the rounding

    public readonly int[] Main;                         // the bone a triangle hangs on most, -1: none
    public readonly BoneSides Sides;
    public int Count => _tris.Length;

    private readonly (int A, int B, int C)[] _tris;
    private readonly Vector3[] _warped, _centre, _normal;
    private readonly float[] _radius;
    private readonly (int Bone, float W)[][] _weights;
    private readonly float _turned, _foreign;
    private readonly (Vector3 Middle, float Reach)[] _bunches;

    // of: the reference's faces that answer, all without.
    public ReachSearch(Rigged reference, CopyField fit, float height, BoneSides sides, Func<int, bool>? of = null)
    {
        (_tris, _warped, Sides) = (reference.Mesh.Tris, fit.Warped, sides);
        (_turned, _foreign) = (WeightReach.Turned * height, WeightReach.Foreign * height);
        (_centre, _radius, _normal, _weights) = (new Vector3[Count], new float[Count], new Vector3[Count], new (int Bone, float W)[Count][]);
        for (var t = 0; t < Count; t++)
        {
            if (of != null && !of(reference.Mesh.FaceSource[reference.Mesh.TriFace[t]])) { _weights[t] = []; continue; }
            var (a, b, c) = _tris[t];
            _centre[t] = (_warped[a] + _warped[b] + _warped[c]) / 3f;
            _radius[t] = MathF.Sqrt(MathF.Max((_warped[a] - _centre[t]).LengthSquared(), MathF.Max((_warped[b] - _centre[t]).LengthSquared(), (_warped[c] - _centre[t]).LengthSquared()))) * 1.0001f + 1e-6f;
            var cross = Vector3.Cross(_warped[b] - _warped[a], _warped[c] - _warped[a]);
            _normal[t] = cross.LengthSquared() > 1e-20f ? Vector3.Normalize(cross) : Vector3.Zero;
            var sum = new Dictionary<int, float>();
            foreach (var corner in new[] { a, b, c })
                foreach (var (bone, w) in reference.W[corner])
                    if (fit.RefToTarget[bone] is var to and >= 0) sum[to] = sum.GetValueOrDefault(to) + w / 3f;
            _weights[t] = [.. sum.Select(s => (s.Key, s.Value))];
        }
        Main = [.. _weights.Select(w => w.Length > 0 ? w.MaxBy(x => x.W).Bone : -1)];
        _bunches = new (Vector3, float)[(Count + Bunch - 1) / Bunch];
        for (var b = 0; b < _bunches.Length; b++)
        {
            var its = Enumerable.Range(b * Bunch, Math.Min(Bunch, Count - b * Bunch)).Where(t => _normal[t] != Vector3.Zero).ToArray();
            if (its.Length == 0) { _bunches[b] = (Vector3.Zero, float.NegativeInfinity); continue; }
            var middle = its.Aggregate(Vector3.Zero, (sum, t) => sum + _centre[t]) / its.Length;
            _bunches[b] = (middle, its.Max(t => (_centre[t] - middle).Length() + _radius[t]) * 1.0001f + 1e-5f);
        }
    }

    // How far a triangle counts from there. None: as what is within `below` is wanted only.
    public float Counts(int t, Vector3 p, Vector3 facing, bool swap, float[]? own, float below, out float far, out Vector3 at)
    {
        (far, at) = (0f, default);
        if (_normal[t] == Vector3.Zero) return float.MaxValue;
        var way = Vector3.Dot(_normal[t], facing);
        var more = way >= WeightReach.Facing ? 0f : _turned * (WeightReach.Facing - way) / (1f + WeightReach.Facing);
        if (own != null)
        {
            var share = 0f;
            foreach (var (bone, w) in _weights[t]) if ((swap ? Sides[bone] : bone) is >= 0 and var k) share += MathF.Min(w, own[k]);
            more += (1f - MathF.Min(share, 1f)) * _foreign;
        }
        if ((p - _centre[t]).Length() * Spare - _radius[t] + more >= below) return float.MaxValue;
        var (a, b, c) = _tris[t];
        var off = p - WeightCopy.Closest(p, _warped[a], _warped[b], _warped[c], out at);
        far = off.Length();
        // Only of what faces as it does: a lining lies over a skin that faces it.
        return far + more + WeightReach.Under * MathF.Max(0f, way >= WeightReach.Facing ? -Vector3.Dot(off, _normal[t]) : 0f);
    }

    public (int Tri, float Counts, float Far, Vector3 At) Look(Vector3 p, Vector3 facing, bool swap, float[]? own, Func<int, bool>? which = null)
    {
        var best = (Tri: -1, Counts: float.MaxValue, Far: float.NaN, At: Vector3.Zero);
        void Ask(int b)
        {
            for (var t = b * Bunch; t < Math.Min(b * Bunch + Bunch, Count); t++)
                if (which == null || which(t))
                    if (Counts(t, p, facing, swap, own, best.Counts, out var far, out var at) is var counts && counts < best.Counts) best = (t, counts, far, at);
        }
        float Off(int b) => (p - _bunches[b].Middle).Length() * Spare - _bunches[b].Reach;
        // The nearest bunch says how much is too much; then all in their order, so that of two that count the same the first is told.
        var (first, least) = (-1, float.MaxValue);
        for (var b = 0; b < _bunches.Length; b++) if (Off(b) is var off && off < least) (first, least) = (b, off);
        if (first >= 0) Ask(first);
        if (best.Tri >= 0) best = (-1, MathF.BitIncrement(best.Counts), float.NaN, Vector3.Zero);
        for (var b = 0; b < _bunches.Length; b++) if (Off(b) < best.Counts) Ask(b);
        return best;
    }
}
