//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What one sees of a place in a frame goes with what can lie in its small pictures, from whatever side: these triangles, how they
//  hang, their colours and spots, and which of them are one cloth. It is kept by that (Kept), so that after an edit only the
//  places are looked at again whose pictures it reaches into; and of such a place only the sides from which it does, each kept by
//  the triangles that the part of its picture that is drawn is made of.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class Under
{
    // What was seen of some spots: which of them, by their place among those asked for. None: nothing that counts.
    private sealed record Sighting(float Area, float Much, float Long, Vector3 Eye, int[] Spots)
    {
        public static readonly Sighting None = new(0f, 0f, 0f, default, []);

        // As it lies on disk.
        public int[] Numbers => Much <= 0f ? [] : [.. new[] { Area, Much, Long, Eye.X, Eye.Y, Eye.Z }.Select(BitConverter.SingleToInt32Bits), .. Spots];
        public static Sighting Of(int[] numbers)
        {
            if (numbers.Length == 0) return None;
            float At(int i) => BitConverter.Int32BitsToSingle(numbers[i]);
            return new(At(0), At(1), At(2), new Vector3(At(3), At(4), At(5)), numbers[6..]);
        }
    }

    // A triangle by all a picture of it goes with, but which cloth it is of. left: See's.
    private static UInt128[] Contents(Layers its, UInt128[] corners, bool[] left)
    {
        var (skin, all) = (its.Skin, new UInt128[its.Skin.Count]);
        Parallel.For(0, all.Length, Skin.Quarter, t =>
        {
            var key = Mix(Of(corners, skin, t), Coloured(its, t));
            for (var i = its.First[t]; its.Cut[t] > 0 && i < its.First[t + 1]; i++)
                if (its.Index[i] is >= 0 and var spot) key = Mix(key, new UInt128((ulong)(i - its.First[t]) + 1, left[spot] ? 2ul : 1ul));
            all[t] = key;
        });
        return all;
    }

    private static UInt128 Coloured(Layers its, int t) => its.Colour.Length == 0 ? 7 : Bits(its.Colour[t]);
    private static UInt128 Bits(Vector3 v) => new((ulong)BitConverter.SingleToUInt32Bits(v.X) << 32 | BitConverter.SingleToUInt32Bits(v.Y), BitConverter.SingleToUInt32Bits(v.Z));

    // pose: what the frame is, with the sides it is looked at from. Null: some of these can't be told apart, it is not kept.
    private static UInt128? SightKey(Layers its, MeshBacks picture, UInt128 pose, UInt128[] contents, int[] those, IReadOnlyList<Vector3> eyes, int[] layer, Kind kind, Vector3 middle, float reach, int size)
    {
        var (skin, covered) = (its.Skin, its.Covered);
        var (low, high) = picture.Extent;
        var key = Mix(Mix(Mix(pose, new UInt128((ulong)kind, (ulong)size << 32 | BitConverter.SingleToUInt32Bits(reach))), Bits(middle)), Mix(Bits(low), Bits(high)));
        key = Mix(key, BitConverter.SingleToUInt32Bits(skin.Size));
        var near = new List<int>();
        picture.Reached(eyes, size, middle, reach, near);
        // Which are one: by who of them comes first, for the numbers go through the whole mesh.
        var (layers, cloths, pieces) = (new Counted(), new Counted(), new Counted());
        foreach (var t in near)
        {
            if (t >= skin.Count)
            {
                var (a, b, c) = picture.CornersOf(t);
                key = Mix(Mix(Mix(key, Bits(a)), Bits(b)), Bits(c));
                continue;
            }
            key = Mix(Mix(key, contents[t]), new UInt128((ulong)layers.Of(its.Layer[t]), (ulong)cloths.Of(layer[t]) << 32 | (uint)pieces.Of(its.Piece[t])));
        }
        foreach (var i in those)
        {
            var (t, by) = (covered[i].Triangle, covered[i].By);
            var at = near.BinarySearch(t);
            if (at < 0) return null;
            key = Mix(Mix(key, new UInt128((ulong)at, (ulong)BitConverter.SingleToUInt32Bits(covered[i].U) << 32 | BitConverter.SingleToUInt32Bits(covered[i].V))), Coloured(its, by));
            key = Mix(key, new UInt128((ulong)layers.Of(its.Layer[by]), (ulong)cloths.Of(layer[by]) << 32 | (uint)pieces.Of(its.Piece[by])));
            if (kind != Kind.Rest) continue;
            var (on, under) = its.Buried.GetValueOrDefault((layer[t], layer[by]));
            key = Mix(key, new UInt128((ulong)on, (ulong)under));
        }
        return key;
    }

    // What one side shows of some spots. Beyond: one of them goes on where the picture is not drawn, it takes more round them.
    // Near, Least, Most: the picture's. The limit goes with the size of the whole mesh, and an edit far away changes that.
    private sealed record Side(Sighting Its, bool Beyond, float Near, float Least, float Most)
    {
        public bool Holds(float near) => near == Near || near > Least && near < Most;
    }

    // What the pictures of some spots go with from every side, but for the triangles in them and the limit (Side).
    private static UInt128 SidesKey(Layers its, UInt128 pose, int[] those, int[] layer, Kind kind, Vector3 middle, float reach, int size)
    {
        var key = Mix(Mix(Mix(pose, new UInt128((ulong)kind, (ulong)size << 32 | BitConverter.SingleToUInt32Bits(reach))), Bits(middle)), BitConverter.SingleToUInt32Bits(its.Skin.Size));
        var (layers, cloths) = (new Counted(), new Counted());
        foreach (var i in those)
        {
            var (t, by) = (its.Covered[i].Triangle, its.Covered[i].By);
            key = Mix(Mix(key, new UInt128((ulong)layers.Of(its.Layer[t]) << 32 | (uint)layers.Of(its.Layer[by]), (ulong)cloths.Of(layer[t]) << 32 | (uint)cloths.Of(layer[by]))), Coloured(its, by));
            key = Mix(key, Coloured(its, t));
            if (kind != Kind.Rest) continue;
            var (on, under) = its.Buried.GetValueOrDefault((layer[t], layer[by]));
            key = Mix(key, new UInt128((ulong)on, (ulong)under));
        }
        return key;
    }

    // Of each triangle asked for its spots, by their place among those asked for.
    private static Dictionary<int, UInt128> SpotsOf(Layers its, int[] those)
    {
        var spots = new Dictionary<int, UInt128>();
        for (var n = 0; n < those.Length; n++)
        {
            var spot = its.Covered[those[n]];
            spots[spot.Triangle] = Mix(spots.GetValueOrDefault(spot.Triangle), new UInt128((ulong)n + 1, (ulong)BitConverter.SingleToUInt32Bits(spot.U) << 32 | BitConverter.SingleToUInt32Bits(spot.V)));
        }
        return spots;
    }

    private sealed class Counted
    {
        private readonly Dictionary<int, int> _all = [];
        private (int It, int Number) _last = (-1, -1);

        public int Of(int it)
        {
            if (it == _last.It) return _last.Number;
            if (!_all.TryGetValue(it, out var number)) _all[it] = number = _all.Count;
            _last = (it, number);
            return number;
        }
    }
}
