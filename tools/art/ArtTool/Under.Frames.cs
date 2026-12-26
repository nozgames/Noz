//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which spots of what lies under stand out of the cloth over them, in every frame of a clip. That of one triangle goes with nothing but
//  its own corners, those of the cloth near it, their weights and the clip: it is kept by these (Kept), so that after an edit only the
//  triangles it reached are asked again. The cloth is asked eight triangles at a time, for each frame has millions of pairs.
//

using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace NoZ.Art;

public static partial class Under
{
    // Triangles of cloth that lie together, eight in a block.
    private sealed class Blocks
    {
        private const int Wide = 8;
        private readonly Skin _skin;
        private readonly int[] _of;                     // a block's triangles one after the other, -1: none
        private readonly int[] _at;                     // where a triangle is among them

        public int Count => _of.Length / Wide;

        public Blocks(Skin skin, int[] layer, int[] cloths)
        {
            _skin = skin;
            var cell = MathF.Max(skin.Size, 1e-3f) / 64f;
            long Near(int t)
            {
                var (p, code) = ((skin.Rest[skin.Corners[t * 3]] + skin.Rest[skin.Corners[t * 3 + 1]] + skin.Rest[skin.Corners[t * 3 + 2]]) / (3f * cell), 0L);
                var (x, y, z) = ((int)MathF.Floor(p.X) + 512, (int)MathF.Floor(p.Y) + 512, (int)MathF.Floor(p.Z) + 512);
                for (var b = 0; b < 10; b++) code |= (long)(x >> b & 1) << b * 3 | (long)(y >> b & 1) << b * 3 + 1 | (long)(z >> b & 1) << b * 3 + 2;
                return code;
            }
            int[] sorted = [.. cloths.OrderBy(t => layer[t]).ThenBy(Near).ThenBy(t => t)];
            (_of, _at) = (new int[(sorted.Length + Wide - 1) / Wide * Wide], new int[skin.Count]);
            Array.Fill(_of, -1);
            for (var i = 0; i < sorted.Length; i++) (_of[i], _at[sorted[i]]) = (sorted[i], i);
        }

        // What has to be placed for these.
        public void Places(int[] blocks, HashSet<int> into)
        {
            foreach (var b in blocks)
                for (var i = 0; i < Wide && _of[b * Wide + i] is >= 0 and var t; i++) for (var e = 0; e < 3; e++) into.Add(_skin.Corners[t * 3 + e]);
        }

        // Which of which blocks a list of them is.
        public (int Block, int Mask)[] Of(int[] triangles)
        {
            var masks = new SortedDictionary<int, int>();
            foreach (var t in triangles) masks[_at[t] / Wide] = masks.GetValueOrDefault(_at[t] / Wide) | 1 << _at[t] % Wide;
            return [.. masks.Select(m => (m.Key, m.Value))];
        }

        public struct Box
        {
            public Vector256<float> LowX, LowY, LowZ, HighX, HighY, HighZ;
            public Vector3 Low, High;
        }

        // The boxes these blocks' triangles are in.
        public void Take(Vector3[] at, int[] blocks, Box[] into)
        {
            Span<float> its = stackalloc float[Wide * 6];
            foreach (var b in blocks)
            {
                its[..(Wide * 3)].Fill(float.PositiveInfinity);
                its[(Wide * 3)..].Fill(float.NegativeInfinity);
                var (all, over) = (new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
                for (var i = 0; i < Wide && _of[b * Wide + i] is >= 0 and var t; i++)
                {
                    var (p, q, r) = (at[_skin.Corners[t * 3]], at[_skin.Corners[t * 3 + 1]], at[_skin.Corners[t * 3 + 2]]);
                    var (low, high) = (Vector3.Min(p, Vector3.Min(q, r)), Vector3.Max(p, Vector3.Max(q, r)));
                    (its[i], its[Wide + i], its[Wide * 2 + i], its[Wide * 3 + i], its[Wide * 4 + i], its[Wide * 5 + i]) = (low.X, low.Y, low.Z, high.X, high.Y, high.Z);
                    (all, over) = (Vector3.Min(all, low), Vector3.Max(over, high));
                }
                var lanes = MemoryMarshal.Cast<float, Vector256<float>>(its);
                into[b] = new Box { LowX = lanes[0], LowY = lanes[1], LowZ = lanes[2], HighX = lanes[3], HighY = lanes[4], HighZ = lanes[5], Low = all, High = over };
            }
        }

        // Those of a list whose boxes reach into this one, and that look the other way than this.
        public void Reach(Vector3[] at, Box[] boxes, (int Block, int Mask)[] list, Vector3 low, Vector3 high, Vector3 way, bool any, List<int> found)
        {
            foreach (var (b, mask) in list)
            {
                ref readonly var box = ref boxes[b];
                if (Vector3.GreaterThanAny(box.Low, high) || Vector3.LessThanAny(box.High, low)) continue;
                var off = Vector256.GreaterThan(box.LowX, Vector256.Create(high.X)) | Vector256.GreaterThan(box.LowY, Vector256.Create(high.Y)) | Vector256.GreaterThan(box.LowZ, Vector256.Create(high.Z))
                    | Vector256.LessThan(box.HighX, Vector256.Create(low.X)) | Vector256.LessThan(box.HighY, Vector256.Create(low.Y)) | Vector256.LessThan(box.HighZ, Vector256.Create(low.Z));
                for (var left = mask & ~(int)off.ExtractMostSignificantBits(); left != 0; left &= left - 1)
                    if (_of[b * Wide + BitOperations.TrailingZeroCount(left)] is var t && (any || !(Vector3.Dot(Normal(_skin, at, t), way) >= 0f))) found.Add(t);
            }
        }
    }

    // What a clip was found to do to triangles, by what each is and lies under. Those of one frame: the frame and the spot, by its place in the triangle's list.
    private sealed class Stands
    {
        public readonly ConcurrentDictionary<UInt128, int[]> All = new();
        public readonly ConcurrentDictionary<UInt128, int> Files = new();       // those on disk that are in it, and how many were asked anew since
    }

    private const int MostSpots = 1 << 10;              // of a triangle: Cuts squared, twice
    private static readonly int[] Never = [];

    // Of each take the frames in which some spot stands out, and which. near: the cloth over a triangle.
    private static List<(int Take, float Frame, int[] Which)>[] Standing(Layers its, IReadOnlyList<(string Name, Take Take)> takes, (int Triangle, int[] Spots)[] under, Dictionary<int, int[]> near)
    {
        var (skin, covered) = (its.Skin, its.Covered);
        var blocks = new Blocks(skin, its.Layer, Each(under.Select(u => near[u.Triangle]), skin.Count));
        var lists = new (int Block, int Mask)[under.Length][];
        var keys = new UInt128[under.Length];
        var corners = CornerKeys(skin);
        Parallel.For(0, under.Length, Skin.Quarter, u =>
        {
            var (t, spots) = under[u];
            lists[u] = blocks.Of(near[t]);
            var key = Of(corners, skin, t);
            // In whatever order: a spot stands out over any of them or over none.
            var cloth = (UInt128)0;
            foreach (var o in near[t]) cloth += Mix(Of(corners, skin, o), 1);
            key = Mix(key, cloth);
            foreach (var i in spots) key = Mix(key, new UInt128(BitConverter.SingleToUInt32Bits(covered[i].U), BitConverter.SingleToUInt32Bits(covered[i].V)));
            keys[u] = Mix(key, new UInt128(spots.Length > 0 && covered[spots[0]].Up ? 1ul : 0ul, BitConverter.SingleToUInt32Bits(skin.Size)));
        });

        var each = new List<(int Take, float Frame, int[] Which)>[takes.Count];
        Parallel.For(0, takes.Count, Skin.Quarter, c =>
        {
            var (take, step) = (takes[c].Take, takes[c].Name == TestPoses.Called ? TestPoses.Step : Stride);
            // Each kind by itself: the few of one would let go what the many of the other had.
            var stands = NoZ.Art.Kept.Get(under.Length > 0 && covered[under[0].Spots[0]].Up ? "sunk" : "under", new KeyOf().Add(TakeKey.Of(take)).Add(step).Done, () => new Stands(), _ => 64L * under.Length);
            var (known, file) = (stands.All, new KeyOf().Add(TakeKey.Of(take)).Add(step).Add(its.File).Done);
            if (stands.Files.TryAdd(file, 0)) foreach (var (key, there) in OnDisk.Read("stands", file)) known.TryAdd(key, there);
            // Its own list: another mesh asked beside this one may let go of what it has no use for.
            int[]?[] here = [.. keys.Select(known.GetValueOrDefault)];
            int[] asked = [.. Enumerable.Range(0, under.Length).Where(u => here[u] == null)];
            if (asked.Length > 0) Ask(its, take, step, under, asked, lists, near, blocks, here);
            foreach (var u in asked) known[keys[u]] = here[u]!;
            // Not for the few that an edit changes, and the next one again.
            if (stands.Files.AddOrUpdate(file, asked.Length, (_, before) => before + asked.Length) * 20 > under.Length)
            {
                stands.Files[file] = 0;
                OnDisk.Write("stands", file, [.. keys.Select((k, u) => KeyValuePair.Create(k, here[u]!)).DistinctBy(k => k.Key)]);
            }
            // As if each frame had been asked by itself.
            var frames = new SortedDictionary<int, List<int>>();
            for (var u = 0; u < under.Length; u++)
                foreach (var one in here[u]!)
                {
                    if (!frames.TryGetValue(one / MostSpots, out var which)) frames[one / MostSpots] = which = [];
                    which.Add(under[u].Spots[one % MostSpots]);
                }
            each[c] = [.. frames.Select(f => (c, MathF.Round(f.Key / take.Clip.SampleRate * take.Fps, 2), f.Value.ToArray()))];
            // What older meshes had is let go once it is most of it.
            if (known.Count > Math.Max(under.Length * 4, 1000))
            {
                var now = keys.ToHashSet();
                foreach (var key in known.Keys) if (!now.Contains(key)) known.TryRemove(key, out _);
            }
        });
        return each;
    }

    private static void Ask(Layers its, Take take, int step, (int Triangle, int[] Spots)[] under, int[] asked, (int Block, int Mask)[][] lists, Dictionary<int, int[]> near, Blocks blocks, int[]?[] here)
    {
        using var spent = Spent.On(Spent.Stands);
        var (skin, covered) = (its.Skin, its.Covered);
        int[] used = [.. asked.SelectMany(u => lists[u].Select(b => b.Block)).Distinct()];
        var places = new HashSet<int>();
        foreach (var u in asked)
            foreach (var t in near[under[u].Triangle].Append(under[u].Triangle)) for (var e = 0; e < 3; e++) places.Add(skin.Corners[t * 3 + e]);
        // A block is asked for whole.
        blocks.Places(used, places);
        int[] placed = [.. places];
        var count = take.Mesh.JointCount;
        var (local, offsets, world, joints, at) = (new JointPose[count], new JointPose[count], new Matrix4x4[count], new Matrix4x4[count], new Vector3[skin.Rest.Length]);
        var (boxes, behind, found) = (new Blocks.Box[blocks.Count], new List<int>(), new List<int>?[asked.Length]);
        Span<bool> sunken = stackalloc bool[MostUp];
        for (var f = 0; f < take.Clip.FrameCount; f += step)
        {
            take.Sample(f / take.Clip.SampleRate, local, offsets);
            take.Mesh.ComputeSkin(local, world, joints);
            foreach (var p in placed) at[p] = skin.Placed(joints, p);
            blocks.Take(at, used, boxes);
            for (var n = 0; n < asked.Length; n++)
            {
                var (t, spots) = under[asked[n]];
                var way = Normal(skin, at, t);
                if (way.LengthSquared() < 1e-16f) continue;
                (way, var up) = (-Vector3.Normalize(way), covered[spots[0]].Up);
                var (a, b, c, reach) = (at[skin.Corners[t * 3]], at[skin.Corners[t * 3 + 1]], at[skin.Corners[t * 3 + 2]], Close * skin.Size);
                var (low, high, deep) = (Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)), way * reach);
                (low, high) = up ? (low - new Vector3(Deep * skin.Size), high + new Vector3(Deep * skin.Size)) : (Vector3.Min(low, low + deep), Vector3.Max(high, high + deep));
                behind.Clear();
                blocks.Reach(at, boxes, lists[asked[n]], low, high, way, up, behind);
                if (up && behind.Count > 0)
                {
                    Span<bool> sunk = sunken[..spots.Length];
                    sunk.Clear();
                    Beneath(its, at, behind, spots, way, sunk);
                    for (var i = 0; i < sunk.Length; i++) if (sunk[i]) (found[n] ??= []).Add(f * MostSpots + i);
                    continue;
                }
                for (var i = 0; behind.Count > 0 && i < spots.Length; i++)
                {
                    var from = On(skin, at, covered[spots[i]]);
                    foreach (var o in behind)
                        if (Hit(skin, at, o, from, way) is { } hit && hit.Far > Out * skin.Size && hit.Far < reach) { (found[n] ??= []).Add(f * MostSpots + i); break; }
                }
            }
        }
        for (var n = 0; n < asked.Length; n++) here[asked[n]] = found[n]?.ToArray() ?? Never;
    }

    // ---- keys ----

    // All that are in some of these lists, once each: by a mark a triangle, for together the lists are some hundred times as long.
    private static int[] Each(IEnumerable<int[]> lists, int count)
    {
        var (each, listed) = (new List<int>(), new bool[count]);
        foreach (var list in lists) foreach (var t in list) if (!listed[t]) { listed[t] = true; each.Add(t); }
        return [.. each];
    }

    // All that places a corner in any pose: where it is at rest and what it hangs on.
    internal static UInt128[] CornerKeys(Skin skin)
    {
        var keys = new UInt128[skin.Rest.Length];
        for (var p = 0; p < keys.Length; p++)
        {
            ref readonly var v = ref skin.Mesh.Vertices[skin.First[p]];
            var key = Mix(new UInt128(BitConverter.SingleToUInt32Bits(v.Position.X), (ulong)BitConverter.SingleToUInt32Bits(v.Position.Y) << 32 | BitConverter.SingleToUInt32Bits(v.Position.Z)), 3);
            for (var k = 0; k < 4; k++) if (v.Weights[k] > 0f) key = Mix(key, new UInt128((ulong)v.GetJoint(k) + 1, BitConverter.SingleToUInt32Bits(v.Weights[k])));
            keys[p] = key;
        }
        return keys;
    }

    internal static UInt128 Of(UInt128[] corners, Skin skin, int t) => Mix(Mix(corners[skin.Corners[t * 3]], corners[skin.Corners[t * 3 + 1]]), corners[skin.Corners[t * 3 + 2]]);

    // One number of two, in this order.
    internal static UInt128 Mix(UInt128 a, UInt128 b)
    {
        var (x, y) = ((ulong)a ^ (ulong)b * 0x9E3779B97F4A7C15, (ulong)(a >> 64) + (ulong)(b >> 64) * 0xC2B2AE3D27D4EB4F + 0x165667B19E3779F9);
        x ^= (ulong)(b >> 64) + 0xD6E8FEB86659FD93;
        y ^= (ulong)b * 0xA0761D6478BD642F;
        var (h1, l1) = (Math.BigMul(x ^ 0xE7037ED1A0B428DB, (y >> 32 | y << 32) ^ 0x8EBC6AF09C88C6E3, out var low1), low1);
        var (h2, l2) = (Math.BigMul(y ^ 0x589965CC75374CC3, (x >> 29 | x << 35) ^ 0x1D8E4E27C47D124F, out var low2), low2);
        return new UInt128(h1 ^ l2 + x, l1 ^ h2 + y * 0x9FB21C651E98DF25);
    }
}
