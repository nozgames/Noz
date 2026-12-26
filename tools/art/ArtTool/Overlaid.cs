//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is worn over the skin near a joint, told by the form at rest alone: a strap across a shoulder is no skin of it (Shoulder), and a sleeve
//  that hangs loose about an arm folds when that bends, which says nothing of the arm in it (Holds).
//

using System.Numerics;
using System.Runtime.CompilerServices;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Overlaid
{
    private const float Worn = 0.6f;                    // of the faces near a shoulder: more than that is no strap over it
    private const float Loose = 0.3f, Off = 0.0055f;    // of the arm's thickness, and of the height, 1 cm: a cloth that stands off so far hangs loose
    private const float Goes = 0.6f;                    // of the reach to each side of the joint, that the arm in the sleeve has to go
    private const int Ways = 12, Round = 10;            // round the limb, and how many of them the arm has to have

    private static readonly ConditionalWeakTable<Skin, Overlaid> Known = [];
    // A copy with other weights has a skin of its own, and is laid the same.
    public static Overlaid Of(Skin skin) => Known.GetValue(skin, s => new Overlaid(s));

    private readonly Skin _skin;
    private readonly MeshRayTree _tree;
    private readonly int[] _piece;                      // of each triangle

    private Overlaid(Skin skin)
    {
        (_skin, _tree) = (skin, new MeshRayTree(skin.Rest, skin.Corners, [.. Enumerable.Range(0, skin.Count)]));
        var top = Enumerable.Range(0, skin.Rest.Length).ToArray();
        int Root(int p) { while (top[p] != p) p = top[p] = top[top[p]]; return p; }
        for (var t = 0; t < skin.Count; t++) for (var e = 1; e < 3; e++) top[Root(skin.Corners[t * 3 + e])] = Root(skin.Corners[t * 3]);
        _piece = [.. Enumerable.Range(0, skin.Count).Select(t => Root(skin.Corners[t * 3]))];
    }

    private Vector3 Middle(int t) => (_skin.Rest[_skin.Corners[t * 3]] + _skin.Rest[_skin.Corners[t * 3 + 1]] + _skin.Rest[_skin.Corners[t * 3 + 2]]) / 3f;
    private Vector3 Normal(int t)
    {
        var way = Vector3.Cross(_skin.Rest[_skin.Corners[t * 3 + 1]] - _skin.Rest[_skin.Corners[t * 3]], _skin.Rest[_skin.Corners[t * 3 + 2]] - _skin.Rest[_skin.Corners[t * 3]]);
        return way.LengthSquared() > 1e-20f ? Vector3.Normalize(way) : Vector3.Zero;
    }

    // The next front of another surface that way: how far, -1: none.
    private float Next(int t, Vector3 from, Vector3 way, float most)
    {
        var d = 1e-4f;
        for (var n = 0; n < 16 && d < most && _tree.Raycast(from + way * d, way, most - d, out var hit, out var face, out var front); n++)
        {
            d += hit;
            if (front && face != t) return d;
            d += 1e-4f;
        }
        return -1f;
    }

    // Of these triangles near a shoulder those of what is worn over it, a strap, a pack: a piece of its own of which nothing goes with the arm, beside
    // a skin that does. Is that only a narrow rim there, what lies on it is a vest over skin that was taken away, and the shoulder itself.
    public HashSet<int> Straps(IReadOnlyCollection<int> its, Func<int, bool> arm)
    {
        var goes = Enumerable.Range(0, _skin.Count).Where(arm).Select(t => _piece[t]).ToHashSet();
        var worn = its.Where(t => !goes.Contains(_piece[t])).ToHashSet();
        return worn.Sum(t => _skin.Area(_skin.Rest, t)) > its.Sum(t => _skin.Area(_skin.Rest, t)) * Worn ? [] : worn;
    }

    // Of the triangles near a joint those of the limb itself, where a cloth hangs loose about it: what faces away from its bones and has nothing of
    // the kind under it. null: nothing does, or what is in there doesn't go round the limb on both sides of the joint, and then the cloth is the limb.
    public HashSet<int>? Within(int joint, IReadOnlyCollection<int> its, float reach)
    {
        var (head, above) = (_skin.Heads[joint], _skin.Mesh.Parents[joint]);
        if (above < 0) return null;
        Vector3 up = _skin.Heads[_skin.Told[above]], down = _skin.Tails[joint];
        if (Vector3.DistanceSquared(up, head) < 1e-10f || Vector3.DistanceSquared(down, head) < 1e-10f) return null;
        var along = Vector3.Normalize(Vector3.Normalize(head - up) + Vector3.Normalize(down - head));
        if (!float.IsFinite(along.X)) return null;
        var side = Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var ahead = Vector3.Cross(along, side);

        var (limb, cloth) = (new List<(int T, float Off)>(), (Size: 0f, Gap: 0f));
        foreach (var t in its)
        {
            var at = Middle(t);
            var (a, b) = (Choice.OnLine(at, up, head), Choice.OnLine(at, head, down));
            var from = Vector3.DistanceSquared(at, a) < Vector3.DistanceSquared(at, b) ? a : b;
            var far = Vector3.Distance(at, from);
            if (far < 1e-4f || Vector3.Dot(Normal(t), at - from) < 0.2f * far) continue;
            var under = Next(t, at, (from - at) / far, far);
            if (under < 0f) { limb.Add((t, far)); continue; }
            var size = _skin.Area(_skin.Rest, t);
            cloth = (cloth.Size + size, cloth.Gap + size * under);
        }
        if (cloth.Size <= 0f || limb.Count == 0) return null;
        var thick = limb.Sum(l => l.Off * _skin.Area(_skin.Rest, l.T)) / MathF.Max(limb.Sum(l => _skin.Area(_skin.Rest, l.T)), 1e-12f);
        if (cloth.Gap / cloth.Size < MathF.Max(Loose * thick, Off * _skin.Height)) return null;
        foreach (var way in new[] { 1f, -1f })
        {
            // By its corners: a tube of a few long faces has their middles nowhere near.
            var (ways, most) = (new bool[Ways], 0f);
            foreach (var (t, _) in limb)
                for (var e = 0; e < 3; e++)
                {
                    var (p, q) = (_skin.Rest[_skin.Corners[t * 3 + e]] - head, _skin.Rest[_skin.Corners[t * 3 + (e + 1) % 3]] - head);
                    for (var k = 0; k <= 4; k++)
                    {
                        var r = Vector3.Lerp(p, q, k / 4f);
                        if (Vector3.Dot(r, along) * way < 0f) continue;
                        most = MathF.Max(most, Vector3.Dot(r, along) * way);
                        ways[(int)((MathF.Atan2(Vector3.Dot(r, ahead), Vector3.Dot(r, side)) / MathF.Tau + 1f) * Ways) % Ways] = true;
                    }
                }
            if (ways.Count(w => w) < Round || most < Goes * reach) return null;
        }
        return [.. limb.Select(l => l.T)];
    }
}
