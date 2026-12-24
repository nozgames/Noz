//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The light of open air, for everything that moves: a grid of points over the playable space
//  (LightBaker fills it), each with the three layers' light on six sides, how much of the lamps
//  it sees, and how far it sees in 64 directions.
//
//  That last part is what keeps light on its side of a wall: a point asks the eight probes round
//  it, and a probe that does not see as far as the point in its direction does not answer. A probe
//  inside something moves to a free place near its own, or is marked invalid.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class BakeProbes
{
    public const int DepthSize = 8;
    public const int MaxCount = 1 << 20;    // as the game loads them (LevelBakedLight.MaxProbes)

    public Vector3 Origin;
    public float Spacing;
    public int X, Y, Z;
    public int Count => X * Y * Z;
    public float MaxDepth => Spacing * 2.5f;

    public bool[] Valid = [];
    public Vector3[] Offset = [];       // from its place on the grid
    public Vector3[] Sky = [], Sun = [], Lamp = [];     // six a probe: +X -X +Y -Y +Z -Z, linear
    public uint[] Mask = [];
    public byte[] Depth = [];           // DepthSize^2 a probe, octahedral, of MaxDepth

    public static readonly Vector3[] Offsets = MakeOffsets();

    private static Vector3[] MakeOffsets()
    {
        // Its own place, then nearby, upward first: most blocked probes are in the ground.
        var list = new List<Vector3> { Vector3.Zero, new(0, 0.5f, 0), new(0, 1, 0) };
        ReadOnlySpan<float> heights = [0f, 0.5f, 1f, -0.5f];
        ReadOnlySpan<float> rings = [0.5f, 1f];
        foreach (var y in heights)
            foreach (var r in rings)
                for (var k = 0; k < 8; k++)
                {
                    var (sin, cos) = MathF.SinCos(k * MathF.PI / 4f);
                    list.Add(new Vector3(cos * r, y, sin * r));
                }
        return list.ToArray();
    }

    public int Index(int x, int y, int z) => (y * Z + z) * X + x;

    public Vector3 Place(int i) => Origin + new Vector3(i % X, i / X / Z, i / X % Z) * Spacing;

    // The grid over where players can be, half a cell round it and up to 4.5 m above its highest floor.
    // More than MaxCount: InvalidDataException.
    public static BakeProbes Layout(BakeScene scene, BakeSettings settings)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in scene.Walkable.Length > 0 ? scene.Walkable : scene.Position)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (min.X > max.X) min = max = Vector3.Zero;
        if (scene.Walkable.Length > 0) max.Y += 4.5f;
        var spacing = settings.ProbeSpacing;
        // The lowest layer at knee height above the lowest floor.
        var origin = new Vector3(min.X - spacing * 0.5f, min.Y + 0.5f, min.Z - spacing * 0.5f);
        var probes = new BakeProbes
        {
            Origin = origin, Spacing = spacing,
            X = Math.Clamp((int)MathF.Ceiling((max.X + spacing * 0.5f - origin.X) / spacing) + 1, 2, 256),
            Y = Math.Clamp((int)MathF.Ceiling((max.Y - origin.Y) / spacing) + 1, 2, 64),
            Z = Math.Clamp((int)MathF.Ceiling((max.Z + spacing * 0.5f - origin.Z) / spacing) + 1, 2, 256),
        };
        if (probes.Count > MaxCount)
            throw new InvalidDataException($"its walkable area, {max.X - min.X:0} x {max.Z - min.Z:0} m and {max.Y - min.Y:0} m high, needs {probes.Count:n0} probes (at most {MaxCount:n0})");
        probes.Allocate();
        return probes;
    }

    public void Allocate()
    {
        Valid = new bool[Count];
        Offset = new Vector3[Count];
        Sky = new Vector3[Count * 6];
        Sun = new Vector3[Count * 6];
        Lamp = new Vector3[Count * 6];
        Mask = new uint[Count];
        Depth = new byte[Count * DepthSize * DepthSize];
    }

    // How far a probe sees along d: between its cells by 1 / distance, which a flat wall keeps exact.
    private float Sees(int probe, Vector3 d)
    {
        var at = Octahedral(d) * DepthSize - new Vector2(0.5f);
        int x = (int)MathF.Floor(at.X), y = (int)MathF.Floor(at.Y);
        float fx = at.X - x, fy = at.Y - y, near = 0f;
        for (var k = 0; k < 4; k++)
        {
            int cx = x + (k & 1), cy = y + (k >> 1);
            // Over an edge of the square the sphere goes on at the same edge, mirrored.
            if (cx < 0 || cx >= DepthSize) { cx = Math.Clamp(cx, 0, DepthSize - 1); cy = DepthSize - 1 - cy; }
            if (cy < 0 || cy >= DepthSize) { cy = Math.Clamp(cy, 0, DepthSize - 1); cx = DepthSize - 1 - cx; }
            var depth = MathF.Max(Depth[(probe * DepthSize + cy) * DepthSize + cx], 1f) / 255f * MaxDepth;
            near += ((k & 1) == 0 ? 1f - fx : fx) * (k < 2 ? 1f - fy : fy) / depth;
        }
        return 1f / near;
    }

    // Octahedral cell of a direction (any length).
    public static int DepthCell(Vector3 d)
    {
        var at = Octahedral(d) * DepthSize;
        return Math.Clamp((int)at.Y, 0, DepthSize - 1) * DepthSize + Math.Clamp((int)at.X, 0, DepthSize - 1);
    }

    private static Vector2 Octahedral(Vector3 d)
    {
        d /= MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z);
        float u = d.X, v = d.Z;
        if (d.Y < 0f)
            (u, v) = ((1f - MathF.Abs(v)) * (u >= 0f ? 1f : -1f), (1f - MathF.Abs(u)) * (v >= 0f ? 1f : -1f));
        return new Vector2(u, v) * 0.5f + new Vector2(0.5f);
    }

    // The eight probes about a point and how much each answers (they sum to 1), or false when none
    // does. Outside the grid: its edge.
    public bool Weights(Vector3 point, Span<int> index, Span<float> weight)
    {
        var g = Vector3.Clamp((point - Origin) / Spacing, Vector3.Zero, new Vector3(X - 1.001f, Y - 1.001f, Z - 1.001f));
        int x = (int)g.X, y = (int)g.Y, z = (int)g.Z;
        var f = g - new Vector3(x, y, z);
        var from = Origin + g * Spacing;
        var total = 0f;
        for (var pass = 0; pass < 2 && total <= 1e-5f; pass++)
        {
            // Second pass: nobody sees it (a point inside something), so whoever is there answers.
            total = 0f;
            for (var c = 0; c < 8; c++)
            {
                int cx = c & 1, cy = c >> 1 & 1, cz = c >> 2;
                var i = Index(x + cx, y + cy, z + cz);
                index[c] = i;
                weight[c] = 0f;
                if (!Valid[i]) continue;
                var w = (cx == 0 ? 1f - f.X : f.X) * (cy == 0 ? 1f - f.Y : f.Y) * (cz == 0 ? 1f - f.Z : f.Z);
                w = MathF.Max(w, 1e-4f);
                var to = from - (Place(i) + Offset[i]);
                var distance = to.Length();
                if (pass == 0 && distance > 0.05f)
                {
                    var seen = Sees(i, to);
                    // Fading out over the last stretch, so a step never shows; squared, so what little
                    // a probe behind a thin wall has left does not count.
                    var share = Math.Clamp((seen - distance) / (Spacing * 0.12f) + 1f, 0f, 1f);
                    w *= share * share;
                }
                weight[c] = w;
                total += w;
            }
        }
        if (total <= 0f) return false;
        for (var c = 0; c < 8; c++) weight[c] /= total;
        return true;
    }

    // The layers' light on a surface facing n at a point: each axis's own two sides, by n squared
    // (an ambient cube). False: no probe near.
    public bool Sample(Vector3 point, Vector3 n, out Vector3 sky, out Vector3 sun, out Vector3 lamp, out Vector4 mask)
    {
        sky = sun = lamp = Vector3.Zero;
        mask = Vector4.Zero;
        Span<int> index = stackalloc int[8];
        Span<float> weight = stackalloc float[8];
        if (!Weights(point, index, weight)) return false;
        for (var c = 0; c < 8; c++)
        {
            if (weight[c] <= 0f) continue;
            mask += LightBaker.UnpackMask(Mask[index[c]]) * weight[c];
            for (var a = 0; a < 3; a++)
            {
                var side = index[c] * 6 + a * 2 + (n[a] < 0f ? 1 : 0);
                var w = weight[c] * n[a] * n[a];
                sky += Sky[side] * w;
                sun += Sun[side] * w;
                lamp += Lamp[side] * w;
            }
        }
        return true;
    }
}
