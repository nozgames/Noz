//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Evaluation of an effect's baked values (MinMaxCurves and MinMaxGradients against the
//  asset's sample tables), per-particle hashed randoms, and a small 3D value noise for the
//  Noise module. Pure functions, nothing allocates.
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ;

public static class VfxMath3D
{
    public const float Gravity = 9.81f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Sample(float[] table, int first, float t)
    {
        const int last = Vfx3D.CurveSamples - 1;
        var x = Math.Clamp(t, 0f, 1f) * last;
        var i = (int)x;
        if (i >= last) return table[first + last];
        var a = table[first + i];
        return a + (table[first + i + 1] - a) * (x - i);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector4 Sample(Vector4[] table, int first, float t)
    {
        const int last = Vfx3D.GradientSamples - 1;
        var x = Math.Clamp(t, 0f, 1f) * last;
        var i = (int)x;
        if (i >= last) return table[first + last];
        return Vector4.Lerp(table[first + i], table[first + i + 1], x - i);
    }

    // t: where in its life (0..1); random: the particle's fixed random for this value; strength: the play's, which picks
    // between the two instead of the random where the file says `byStrength`.
    public static float Evaluate(in VfxCurve3D c, float[] table, float t, float random, float strength = 1f) => c.Mode switch
    {
        VfxValueMode3D.Constant => c.A,
        VfxValueMode3D.TwoConstants => c.A + (c.B - c.A) * (c.ByStrength != 0 ? strength : random),
        VfxValueMode3D.Curve => c.A * Sample(table, c.CurveA, t),
        _ => c.A * (Sample(table, c.CurveA, t) + (Sample(table, c.CurveB, t) - Sample(table, c.CurveA, t)) * (c.ByStrength != 0 ? strength : random)),
    };

    public static Vector4 Evaluate(in VfxColor3D c, Vector4[] table, float t, float random, float strength = 1f) => c.Mode switch
    {
        VfxColorMode3D.Color => c.A,
        VfxColorMode3D.TwoColors => Vector4.Lerp(c.A, c.B, c.ByStrength != 0 ? strength : random),
        VfxColorMode3D.Gradient => Sample(table, c.GradientA, t),
        VfxColorMode3D.TwoGradients => Vector4.Lerp(Sample(table, c.GradientA, t), Sample(table, c.GradientB, t), c.ByStrength != 0 ? strength : random),
        _ => Sample(table, c.GradientA, random),
    };

    // A uniform 0..1 from a particle's seed and a value's salt (stable over its life).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Random(uint seed, uint salt)
    {
        var h = seed ^ (salt * 0x9E3779B9u);
        h ^= h >> 16; h *= 0x7FEB352Du;
        h ^= h >> 15; h *= 0x846CA68Bu;
        h ^= h >> 16;
        return (h >> 8) * (1f / 16777216f);
    }

    // xorshift32 step; state must not be zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Next(ref uint state)
    {
        var x = state;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        state = x;
        return x;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float NextFloat(ref uint state) => (Next(ref state) >> 8) * (1f / 16777216f);

    public static Vector3 InsideSphere(ref uint state)
    {
        var d = OnSphere(ref state);
        return d * MathF.Cbrt(NextFloat(ref state));
    }

    public static Vector3 OnSphere(ref uint state)
    {
        var z = NextFloat(ref state) * 2f - 1f;
        var a = NextFloat(ref state) * MathF.Tau;
        var r = MathF.Sqrt(MathF.Max(0f, 1f - z * z));
        return new Vector3(r * MathF.Cos(a), z, r * MathF.Sin(a));
    }

    // Smooth value noise in -1..1.
    public static float Noise(Vector3 p)
    {
        var x0 = MathF.Floor(p.X); var y0 = MathF.Floor(p.Y); var z0 = MathF.Floor(p.Z);
        var fx = p.X - x0; var fy = p.Y - y0; var fz = p.Z - z0;
        var ix = (int)x0; var iy = (int)y0; var iz = (int)z0;
        fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy); fz = fz * fz * (3f - 2f * fz);
        var c000 = Lattice(ix, iy, iz); var c100 = Lattice(ix + 1, iy, iz);
        var c010 = Lattice(ix, iy + 1, iz); var c110 = Lattice(ix + 1, iy + 1, iz);
        var c001 = Lattice(ix, iy, iz + 1); var c101 = Lattice(ix + 1, iy, iz + 1);
        var c011 = Lattice(ix, iy + 1, iz + 1); var c111 = Lattice(ix + 1, iy + 1, iz + 1);
        var x00 = c000 + (c100 - c000) * fx; var x10 = c010 + (c110 - c010) * fx;
        var x01 = c001 + (c101 - c001) * fx; var x11 = c011 + (c111 - c011) * fx;
        var y0v = x00 + (x10 - x00) * fy; var y1v = x01 + (x11 - x01) * fy;
        return y0v + (y1v - y0v) * fz;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Lattice(int x, int y, int z)
    {
        var h = (uint)(x * 73856093 ^ y * 19349663 ^ z * 83492791);
        h ^= h >> 13; h *= 0x5BD1E995u; h ^= h >> 15;
        return (h & 0xFFFF) * (2f / 65535f) - 1f;
    }

    // Three decorrelated noise channels summed over octaves (Unity's Noise module's field).
    public static Vector3 Noise3(Vector3 p, int octaves, float octaveMultiplier, float octaveScale)
    {
        var sum = Vector3.Zero;
        var amplitude = 1f;
        var total = 0f;
        for (var o = 0; o < octaves; o++)
        {
            sum += new Vector3(
                Noise(p),
                Noise(p + new Vector3(31.4f, 17.7f, 5.3f)),
                Noise(p + new Vector3(-11.2f, 43.9f, 27.1f))) * amplitude;
            total += amplitude;
            amplitude *= octaveMultiplier;
            p *= octaveScale;
        }
        return total > 0f ? sum / total : sum;
    }

    // Unity's Euler order (Z, then X, then Y), degrees.
    public static Quaternion Euler(Vector3 degrees)
    {
        var r = degrees * (MathF.PI / 180f);
        return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, r.Z)
             * Quaternion.CreateFromAxisAngle(Vector3.UnitX, r.X)
             * Quaternion.CreateFromAxisAngle(Vector3.UnitY, r.Y);
    }

    // A rotation taking +Y (an emitter's axis) onto direction.
    public static Quaternion FromUp(Vector3 direction)
    {
        var d = direction.LengthSquared() > 1e-12f ? Vector3.Normalize(direction) : Vector3.UnitY;
        var dot = Vector3.Dot(Vector3.UnitY, d);
        if (dot > 0.99999f) return Quaternion.Identity;
        if (dot < -0.99999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI);
        var axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, d));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(dot));
    }

    // Which of its burst a particle is, for arcMode burstSpread; Count 0: of none (born of a rate), anywhere.
    public struct BurstPlace
    {
        public int Index, Count;
        public float Start;         // radians: where the burst begins
    }

    private const float GoldenAngle = 2.3999632f;

    // Where along 0..1 the particle is born: anywhere, or in its own of Count equal shares, in the share's middle or
    // (closed: the end is the beginning again) at its start, off that by up to half a share.
    private static float Along(in VfxEmitter3D e, in BurstPlace place, bool closed, ref uint state)
    {
        var random = NextFloat(ref state);
        if (place.Count <= 0) return random;
        return (place.Index + (closed ? 0f : 0.5f) + (random - 0.5f) * Math.Clamp(e.ArcJitter, 0f, 1f)) / place.Count;
    }

    // A burst over a sphere (a spiral from its top down, each as far from the next); half: only the upper half.
    private static Vector3 Spread(in VfxEmitter3D e, in BurstPlace place, bool half, ref uint state)
    {
        var share = (place.Index + 0.5f) / place.Count;
        var y = half ? 1f - share : 1f - 2f * share;
        var a = place.Start + place.Index * GoldenAngle;
        var s = MathF.Sqrt(MathF.Max(0f, 1f - y * y));
        // Half the way to a neighbour at most.
        var room = 0.5f * MathF.Sqrt((half ? MathF.Tau : 2f * MathF.Tau) / place.Count);
        return Vector3.Normalize(new Vector3(MathF.Cos(a) * s, y, MathF.Sin(a) * s) + InsideSphere(ref state) * (MathF.Min(room, 0.9f) * Math.Clamp(e.ArcJitter, 0f, 1f)));
    }

    // A point and direction of an emitter's shape, in the emitter's space (shapes along +Y).
    public static void Shape(in VfxEmitter3D e, ref uint state, out Vector3 position, out Vector3 direction) => Shape(e, default, ref state, out position, out direction);

    public static void Shape(in VfxEmitter3D e, in BurstPlace place, ref uint state, out Vector3 position, out Vector3 direction)
    {
        if (!e.Has(VfxModules3D.Shape))
        {
            position = Vector3.Zero;
            direction = Vector3.UnitY;
            return;
        }
        var thickness = Math.Clamp(e.RadiusThickness, 0f, 1f);
        var arc = Math.Clamp(e.Arc, 0f, 360f) * (MathF.PI / 180f);
        var closed = e.Arc >= 360f;
        switch (e.ShapeType)
        {
            case VfxShapeType3D.Sphere:
            case VfxShapeType3D.Hemisphere:
            {
                var half = e.ShapeType == VfxShapeType3D.Hemisphere;
                var d = place.Count > 0 ? Spread(e, place, half, ref state) : OnSphere(ref state);
                if (half) d.Y = MathF.Abs(d.Y);
                position = d * ShellRadius(e.Radius, thickness, 3, ref state);
                direction = d;
                break;
            }
            case VfxShapeType3D.Cone:
            case VfxShapeType3D.ConeVolume:
            {
                var a = place.Start + Along(e, place, closed, ref state) * arc;
                var r = ShellRadius(1f, thickness, 2, ref state);
                var ring = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                var spread = Math.Clamp(e.Angle, 0f, 90f) * (MathF.PI / 180f) * r;
                direction = Vector3.Normalize(Vector3.UnitY * MathF.Cos(spread) + ring * MathF.Sin(spread));
                position = ring * (r * e.Radius);
                if (e.ShapeType == VfxShapeType3D.ConeVolume)
                    position += direction * (NextFloat(ref state) * e.Length);
                break;
            }
            case VfxShapeType3D.Box:
                position = new Vector3(NextFloat(ref state) - 0.5f, NextFloat(ref state) - 0.5f, NextFloat(ref state) - 0.5f);
                direction = Vector3.UnitY;
                break;
            case VfxShapeType3D.BoxShell:
            case VfxShapeType3D.BoxEdge:
            {
                position = new Vector3(NextFloat(ref state) - 0.5f, NextFloat(ref state) - 0.5f, NextFloat(ref state) - 0.5f);
                var axis = (int)(NextFloat(ref state) * 3f) % 3;
                var side = NextFloat(ref state) < 0.5f ? -0.5f : 0.5f;
                Set(ref position, axis, side);
                if (e.ShapeType == VfxShapeType3D.BoxEdge)
                    Set(ref position, (axis + 1 + (int)(NextFloat(ref state) * 2f) % 2) % 3, NextFloat(ref state) < 0.5f ? -0.5f : 0.5f);
                direction = Vector3.UnitY;
                break;
            }
            case VfxShapeType3D.Circle:
            {
                var a = place.Start + Along(e, place, closed, ref state) * arc;
                var ring = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                position = ring * ShellRadius(e.Radius, thickness, 2, ref state);
                direction = ring;
                break;
            }
            case VfxShapeType3D.Edge:
                position = new Vector3((Along(e, place, closed: false, ref state) * 2f - 1f) * e.Radius, 0f, 0f);
                direction = Vector3.UnitY;
                break;
            case VfxShapeType3D.Rectangle:
                position = new Vector3(NextFloat(ref state) - 0.5f, 0f, NextFloat(ref state) - 0.5f);
                direction = Vector3.UnitY;
                break;
            default:    // Donut: a ring of radius Radius around Y, the tube DonutRadius thick
            {
                var a = place.Start + Along(e, place, closed, ref state) * arc;
                var ring = new Vector3(MathF.Cos(a), 0f, MathF.Sin(a));
                var b = NextFloat(ref state) * MathF.Tau;
                var tube = ring * MathF.Cos(b) + Vector3.UnitY * MathF.Sin(b);
                position = ring * e.Radius + tube * ShellRadius(e.DonutRadius, thickness, 2, ref state);
                direction = tube;
                break;
            }
        }

        position = Vector3.Transform(position * e.ShapeScale, e.ShapeRotation) + e.ShapePosition;
        direction = Vector3.Transform(direction, e.ShapeRotation);
        if (e.SpherizeDirection > 0f && position.LengthSquared() > 1e-12f)
            direction = Vector3.Normalize(Vector3.Lerp(direction, Vector3.Normalize(position), Math.Clamp(e.SpherizeDirection, 0f, 1f)));
        if (e.RandomizeDirection > 0f)
        {
            var random = OnSphere(ref state);
            var mixed = Vector3.Lerp(direction, random, Math.Clamp(e.RandomizeDirection, 0f, 1f));
            direction = mixed.LengthSquared() > 1e-12f ? Vector3.Normalize(mixed) : random;
        }
        if (e.RandomizePosition > 0f)
            position += InsideSphere(ref state) * e.RandomizePosition;
    }

    // Where a particle is born along what its emitter's start values run along (startAlong), 0..1: cycle and order as they
    // are given, else by its place in the shape as it lies unturned: from its middle (0) to its farthest point (1), or from
    // one end of an axis to the other.
    public static float Along(in VfxEmitter3D e, Vector3 position, float cycle, float order)
    {
        if (e.StartAlong == VfxStartAlong3D.Cycle) return cycle;
        if (e.StartAlong == VfxStartAlong3D.Order) return order;
        if (!e.Has(VfxModules3D.Shape)) return 0f;
        var p = Vector3.Transform(position - e.ShapePosition, Quaternion.Conjugate(e.ShapeRotation));
        var (angle, box, up) = (Math.Clamp(e.Angle, 0f, 90f) * (MathF.PI / 180f), false, false);
        Vector3 half;
        switch (e.ShapeType)
        {
            case VfxShapeType3D.Sphere: half = new Vector3(e.Radius); break;
            case VfxShapeType3D.Hemisphere: (half, up) = (new Vector3(e.Radius), true); break;
            case VfxShapeType3D.Cone:
            case VfxShapeType3D.Circle: half = new Vector3(e.Radius, 0f, e.Radius); break;
            case VfxShapeType3D.ConeVolume:
                var wide = e.Radius + e.Length * MathF.Sin(angle);
                (half, up) = (new Vector3(wide, e.Length, wide), true);
                break;
            case VfxShapeType3D.Edge: half = new Vector3(e.Radius, 0f, 0f); break;
            case VfxShapeType3D.Rectangle: (half, box) = (new Vector3(0.5f, 0f, 0.5f), true); break;
            case VfxShapeType3D.Donut: half = new Vector3(e.Radius + e.DonutRadius, e.DonutRadius, e.Radius + e.DonutRadius); break;
            default: (half, box) = (new Vector3(0.5f), true); break;
        }
        half *= Vector3.Abs(e.ShapeScale);
        if (e.StartAlong == VfxStartAlong3D.Distance)
        {
            var far = box ? half.Length()
                : e.ShapeType == VfxShapeType3D.ConeVolume ? MathF.Sqrt(MathF.Pow(MathF.Max(half.X, half.Z), 2f) + MathF.Pow(half.Y * MathF.Cos(angle), 2f))
                : MathF.Max(half.X, MathF.Max(half.Y, half.Z));
            return far > 1e-6f ? MathF.Min(p.Length() / far, 1f) : 0f;
        }
        var (at, most) = e.StartAlong switch { VfxStartAlong3D.X => (p.X, half.X), VfxStartAlong3D.Y => (p.Y, half.Y), _ => (p.Z, half.Z) };
        if (most <= 1e-6f) return 0f;
        return Math.Clamp(up && e.StartAlong == VfxStartAlong3D.Y ? at / most : (at / most + 1f) * 0.5f, 0f, 1f);
    }

    // Radius Thickness: 0 emits from the surface, 1 from the whole volume (area for dim 2).
    private static float ShellRadius(float radius, float thickness, int dimensions, ref uint state)
    {
        var inner = 1f - thickness;
        var u = NextFloat(ref state);
        if (dimensions == 3)
        {
            var i3 = inner * inner * inner;
            return radius * MathF.Cbrt(i3 + (1f - i3) * u);
        }
        var i2 = inner * inner;
        return radius * MathF.Sqrt(i2 + (1f - i2) * u);
    }

    private static void Set(ref Vector3 v, int axis, float value)
    {
        if (axis == 0) v.X = value; else if (axis == 1) v.Y = value; else v.Z = value;
    }
}
