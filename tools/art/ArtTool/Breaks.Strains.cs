//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How much a clip strains each joint and how thin it wrings it, kept for the next state of the mesh: a joint's numbers go by the clip and by
//  the skin that is told by the joint, and an edit reaches one or two of them. Only those are gone through the clip's frames again.
//

using System.Collections.Concurrent;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Breaks
{
    // Of one clip on one skeleton.
    private sealed class Strains
    {
        public Vector3[][]? Joints;                         // at every Stride-th frame, where each joint is
        public readonly ConcurrentDictionary<UInt128, (float Sum, float Frame)> Sums = new();       // the worst frame's
        public readonly ConcurrentDictionary<UInt128, Wrung> Thin = new();
    }

    // First: the frame that it is too thin in first, -1 none. The rest is of the worst one.
    private readonly record struct Wrung(int First, float Gone, float Frame);

    // Of each joint the triangles that Skin.Sums adds up for it, and what they are; the same of its rings.
    private sealed class Reckoned
    {
        public readonly int[][] Triangles;
        public readonly UInt128[] Skins, Rings;             // 0: it has none

        public Reckoned(Skin skin, Rings rings)
        {
            var (count, corners) = (skin.Names.Length, Under.CornerKeys(skin));
            (Skins, Rings) = (new UInt128[count], new UInt128[count]);
            var its = new List<int>[count];
            for (var j = 0; j < count; j++) its[j] = [];
            for (var t = 0; t < skin.Count; t++)
            {
                if (skin.Beside(t) is not (>= 0 and var other)) continue;
                var j = skin.Joint[t];
                its[j].Add(t);
                Skins[j] = Under.Mix(Under.Mix(Skins[j], Under.Of(corners, skin, t)), Under.Of(corners, skin, other));
            }
            Triangles = [.. its.Select(i => i.ToArray())];
            foreach (var ring in rings.All)
            {
                ref var key = ref Rings[ring.Joint];
                key = Under.Mix(key, (UInt128)ring.Points.Length);
                foreach (var (a, b, to) in ring.Points) key = Under.Mix(Under.Mix(Under.Mix(key, corners[a]), corners[b]), BitConverter.SingleToUInt32Bits(to));
            }
        }
    }

    // sums: of each joint, 0 where nothing is wrong. thin: the joints it wrings too thin, in the order it does.
    private ((float Sum, float Frame)[] Sums, (int Joint, Wrung Its)[] Thin, Vector3[][] Joints) Strain(string name, Take take, Reckoned of)
    {
        var (count, step) = (Skin.Names.Length, name == TestPoses.Called ? TestPoses.Step : 1);
        var kept = Kept.Get("strains", new KeyOf().Add(TakeKey.Of(take)).Add(step).Done, () => new Strains(), s => 100L * count + 12L * count * (take.Clip.FrameCount / Stride + 1));
        // What older states had, once there is much of it.
        if (kept.Sums.Count > 40 * count) kept.Sums.Clear();
        if (kept.Thin.Count > 40 * count) kept.Thin.Clear();
        var (sums, thin) = (new (float Sum, float Frame)[count], new Wrung[count]);
        var (ask, wring) = (new bool[count], new bool[count]);
        for (var j = 0; j < count; j++)
        {
            thin[j] = new(-1, 0f, 0f);
            ask[j] = of.Skins[j] != 0 && !kept.Sums.TryGetValue(of.Skins[j], out sums[j]);
            wring[j] = of.Rings[j] != 0 && !kept.Thin.TryGetValue(of.Rings[j], out thin[j]);
            if (wring[j]) thin[j] = new(-1, 0f, 0f);
        }
        var (pose, offsets, world, skin) = (new JointPose[count], new JointPose[count], new Matrix4x4[count], new Matrix4x4[count]);
        void Put(int frame)
        {
            take.Sample(frame / take.Clip.SampleRate, pose, offsets);
            take.Mesh.ComputeSkin(pose, world, skin);
        }

        var joints = kept.Joints;
        if (joints == null || Array.Exists(ask, a => a))
        {
            int[] which = [.. Enumerable.Range(0, count).Where(j => ask[j]).SelectMany(j => of.Triangles[j])];
            int[] both = [.. which.Concat(which.Select(Skin.Beside)).Distinct()];
            int[] places = [.. both.SelectMany(t => Skin.Corners[(t * 3)..(t * 3 + 3)]).Distinct()];
            var (scratch, at, here, found) = (new Skin.Posed(Skin.Count), new Vector3[Skin.Rest.Length], new float[count], new Vector3[(take.Clip.FrameCount + Stride - 1) / Stride][]);
            for (var f = 0; f < found.Length; f++)
            {
                Put(f * Stride);
                found[f] = [.. world.Select(m => m.Translation)];
                if (which.Length == 0) continue;
                foreach (var i in places) at[i] = Skin.Placed(skin, i);
                Skin.Sums(at, scratch, here, which, both);
                for (var j = 0; j < count; j++) if (here[j] > sums[j].Sum) sums[j] = (here[j], f * Stride / take.Clip.SampleRate * take.Fps);
            }
            joints = kept.Joints = found;
            for (var j = 0; j < count; j++) if (ask[j]) kept.Sums[of.Skins[j]] = sums[j];
        }
        // Every frame of it: a joint is wrung for a moment.
        if (Array.Exists(wring, w => w))
        {
            for (var f = 0; f < take.Clip.FrameCount; f += step)
            {
                Put(f);
                foreach (var its in _rings.In(skin, wring))
                    if (its.Left < Rings.LeftLeast && thin[its.Joint] is var was && (was.First < 0 || its.Gone > was.Gone)) thin[its.Joint] = new(was.First < 0 ? f : was.First, its.Gone, f / take.Clip.SampleRate * take.Fps);
            }
            for (var j = 0; j < count; j++) if (wring[j]) kept.Thin[of.Rings[j]] = thin[j];
        }
        return (sums, [.. thin.Select((t, j) => (j, t)).Where(t => t.t.First >= 0).OrderBy(t => t.t.First).ThenBy(t => t.j)], joints);
    }
}
