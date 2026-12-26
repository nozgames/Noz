//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How far the light runs inside each island in each moment of the clips. That of one island goes with nothing but its own corners, how
//  they are lit and hung, and the moment: it is kept by these (Kept), so that after an edit only the islands it reached are asked again.
//

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Art;

public sealed partial class LeakRows
{
    private sealed class Known { public readonly ConcurrentDictionary<UInt128, float> All = new(); }

    // Of each moment, of each of these islands; 0 for the others.
    private float[][] Runs(List<(Take Clip, float Frame)> moments, bool[] asked)
    {
        var (off, keys) = (new float[moments.Count][], Keys(asked));
        Parallel.For(0, moments.Count, Skin.Quarter, m =>
        {
            var (clip, frame) = moments[m];
            var known = Kept.Get("light", new KeyOf().Add(TakeKey.Of(clip)).Add(frame).Done, () => new Known(), _ => 64L * keys.Length).All;
            var (its, left, any) = (off[m] = new float[keys.Length], new bool[keys.Length], false);
            for (var i = 0; i < its.Length; i++)
                if (asked[i] && !(keys[i] is { } key && known.TryGetValue(key, out its[i]))) any = left[i] = true;
            if (!any) return;
            var found = Runs(_leaks.In(_model.Pose(clip, frame / clip.Fps), left), keys.Length, out _);
            for (var i = 0; i < its.Length; i++)
            {
                if (!left[i]) continue;
                its[i] = found[i];
                if (keys[i] is { } key) known[key] = found[i];
            }
            // What older meshes had is let go once it is most of it.
            if (known.Count <= Math.Max(keys.Length * 4, 1000)) return;
            var now = keys.OfType<UInt128>().ToHashSet();
            foreach (var key in known.Keys) if (!now.Contains(key)) known.TryRemove(key, out _);
        });
        return off;
    }

    // Null: part of it is a prop's, or the mesh is shown otherwise than it is; it is asked each time.
    private UInt128?[] Keys(bool[] asked)
    {
        var (keys, mesh, surfaces) = (new UInt128?[asked.Length], _model.Skeleton, _model.Pose());
        if (!_model.Plain || !ReferenceEquals(surfaces[0].Indices, mesh.Indices)) return keys;
        var others = new bool[asked.Length];
        foreach (var surface in surfaces.Skip(1))
            foreach (var f in surface.Faces ?? []) if ((uint)f < (uint)_leaks.Of.Length && _leaks.Of[f] is >= 0 and var i) others[i] = true;
        var corners = new List<Hung>?[asked.Length];
        for (var t = 0; t < surfaces[0].Faces!.Length; t++)
        {
            if ((uint)surfaces[0].Faces![t] >= (uint)_leaks.Of.Length || _leaks.Of[surfaces[0].Faces![t]] is not (>= 0 and var i) || !asked[i] || others[i]) continue;
            var its = corners[i] ??= [];
            for (var e = 0; e < 3; e++)
            {
                ref readonly var v = ref mesh.Vertices[mesh.Indices[t * 3 + e]];
                its.Add(new(v.Position, v.Normal, v.Weights, v.GetJoint(0) | v.GetJoint(1) << 8 | v.GetJoint(2) << 16 | v.GetJoint(3) << 24, v.NormalJoints, v.NormalWeights));
            }
        }
        for (var i = 0; i < keys.Length; i++) if (corners[i] is { } its) keys[i] = new KeyOf().Add<Hung>(CollectionsMarshal.AsSpan(its)).Done;
        return keys;
    }

    private readonly record struct Hung(Vector3 Position, Vector3 Normal, Vector4 Weights, int Joints, uint NormalJoints, uint NormalWeights);
}
