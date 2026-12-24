//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Maths an import must give bit for bit the same on every system. MathF's transcendental
//  functions are the platform's C library (the UCRT on Windows, Apple's libm on a Mac), which
//  differ in the last bit; an import that used them would write other normals on a Mac than on
//  Windows, and the level's baked light (its pieces keyed by their exact vertices) would read as
//  stale there. These use only IEEE operations (+ - * /, sqrt, fused multiply-add, conversions),
//  which every system rounds the same.
//
//    Acos   Windows' MathF.Acos to the bit: a port of the acosf AMD gave Windows' C library
//           (THIRD-PARTY.md; a minimax rational for arcsin on [0, 0.5] in float, the ends
//           carried in double) with its fused multiply-adds, checked equal on every float in
//           [-1, 1]. So what Windows imported before stays byte for byte, and a Mac imports
//           the same.
//    Invert Windows' Matrix4x4.Invert to the bit: .NET's x64 path (DirectXMath's
//           XMMatrixInverse in SSE, THIRD-PARTY.md; fused multiply-adds), written with
//           Vector128's portable shuffles; on Arm .NET takes its scalar fallback, whose zeros come out with other signs
//           (a placed piece's normal (-1, 0, -0) on a Mac, (-1, 0, 0) on Windows).
//

using System.Numerics;
using System.Runtime.Intrinsics;

namespace NoZ.Editor.Graphics3D;

public static class DeterministicMath
{
    private const double PiBy2 = 1.5707963267948966;          // 0x3ff921fb54442d18
    private const double PiBy2Tail = 6.123233995736766E-17;    // 0x3c91a62633145c07
    private const double Pi = 3.141592653589793;               // 0x400921fb54442d18

    public static float Acos(float x)
    {
        var bits = BitConverter.SingleToUInt32Bits(x);
        var abs = bits & 0x7fffffffu;
        var exponent = (bits >> 23) & 0xffu;
        if (abs > 0x7f800000u)
            return BitConverter.UInt32BitsToSingle(bits | 0x00400000u);    // NaN, quieted
        if (exponent < 0x65)
            return BitConverter.UInt32BitsToSingle(0x3fc90fdbu);           // |x| < 2^-26: pi/2
        if (exponent >= 0x7f)
        {
            if (x == 1f) return 0f;
            if (x == -1f) return BitConverter.UInt32BitsToSingle(0x40490fdbu);
            return float.NaN;
        }

        var negative = (bits & 0x80000000u) != 0;
        var y = negative ? -x : x;
        var transform = exponent >= 0x7e;                                   // |x| >= 0.5
        float r, s = 0f;
        if (transform)
        {
            r = (1f - y) * 0.5f;
            s = MathF.Sqrt(r);
            y = s;
        }
        else
            r = y * y;

        var p = MathF.FusedMultiplyAdd(BitConverter.UInt32BitsToSingle(0xbb81ce6bu), r, BitConverter.UInt32BitsToSingle(0xbc5b3fe1u));
        p = MathF.FusedMultiplyAdd(p, r, BitConverter.UInt32BitsToSingle(0xbd678bddu));
        p = MathF.FusedMultiplyAdd(p, r, BitConverter.UInt32BitsToSingle(0x3e3c94dcu));
        var q = MathF.FusedMultiplyAdd(BitConverter.UInt32BitsToSingle(0xbf561f0du), r, BitConverter.UInt32BitsToSingle(0x3f8d6fa5u));
        var u = p * r / q;

        if (!transform)
            return (float)(PiBy2 - (x - (PiBy2Tail - (double)(u * x))));
        if (negative)
        {
            var t = (double)(y * u) - PiBy2Tail + s;
            return (float)(Pi - (t + t));
        }
        var s1 = BitConverter.UInt32BitsToSingle(BitConverter.SingleToUInt32Bits(s) & 0xffff0000u);
        var c = MathF.FusedMultiplyAdd(-s1, s1, r) / (s1 + s);
        return MathF.FusedMultiplyAdd(u, y + y, c + c) + (s1 + s1);
    }

    // _mm_shuffle_ps(a, b, _MM_SHUFFLE(d, c, b', a')): a's lanes i0, i1 then b's lanes i2, i3.
    private static Vector128<float> Shuffle(Vector128<float> a, Vector128<float> b, int i0, int i1, int i2, int i3) =>
        Vector128.Create(a.GetElement(i0), a.GetElement(i1), b.GetElement(i2), b.GetElement(i3));

    private static Vector128<float> Permute(Vector128<float> a, int i0, int i1, int i2, int i3) =>
        Vector128.Create(a.GetElement(i0), a.GetElement(i1), a.GetElement(i2), a.GetElement(i3));

    private static Vector128<float> MulSub(Vector128<float> c, Vector128<float> a, Vector128<float> b) =>
        Vector128.FusedMultiplyAdd(-a, b, c);

    public static bool Invert(Matrix4x4 matrix, out Matrix4x4 result)
    {
        var row1 = Vector128.Create(matrix.M11, matrix.M12, matrix.M13, matrix.M14);
        var row2 = Vector128.Create(matrix.M21, matrix.M22, matrix.M23, matrix.M24);
        var row3 = Vector128.Create(matrix.M31, matrix.M32, matrix.M33, matrix.M34);
        var row4 = Vector128.Create(matrix.M41, matrix.M42, matrix.M43, matrix.M44);

        // Transposed.
        var t1 = Shuffle(row1, row2, 0, 1, 0, 1);
        var t3 = Shuffle(row1, row2, 2, 3, 2, 3);
        var t2 = Shuffle(row3, row4, 0, 1, 0, 1);
        var t4 = Shuffle(row3, row4, 2, 3, 2, 3);
        row1 = Shuffle(t1, t2, 0, 2, 0, 2);
        row2 = Shuffle(t1, t2, 1, 3, 1, 3);
        row3 = Shuffle(t3, t4, 0, 2, 0, 2);
        row4 = Shuffle(t3, t4, 1, 3, 1, 3);

        var v00 = Permute(row3, 0, 0, 1, 1);
        var v10 = Permute(row4, 2, 3, 2, 3);
        var v01 = Permute(row1, 0, 0, 1, 1);
        var v11 = Permute(row2, 2, 3, 2, 3);
        var v02 = Shuffle(row3, row1, 0, 2, 0, 2);
        var v12 = Shuffle(row4, row2, 1, 3, 1, 3);
        var d0 = v00 * v10;
        var d1 = v01 * v11;
        var d2 = v02 * v12;

        v00 = Permute(row3, 2, 3, 2, 3);
        v10 = Permute(row4, 0, 0, 1, 1);
        v01 = Permute(row1, 2, 3, 2, 3);
        v11 = Permute(row2, 0, 0, 1, 1);
        v02 = Shuffle(row3, row1, 1, 3, 1, 3);
        v12 = Shuffle(row4, row2, 0, 2, 0, 2);
        d0 = MulSub(d0, v00, v10);
        d1 = MulSub(d1, v01, v11);
        d2 = MulSub(d2, v02, v12);

        v11 = Shuffle(d0, d2, 1, 3, 1, 1);
        v00 = Permute(row2, 1, 2, 0, 1);
        v10 = Shuffle(v11, d0, 2, 0, 3, 0);
        v01 = Permute(row1, 2, 0, 1, 0);
        v11 = Shuffle(v11, d0, 1, 2, 1, 2);
        var v13 = Shuffle(d1, d2, 1, 3, 3, 3);
        v02 = Permute(row4, 1, 2, 0, 1);
        v12 = Shuffle(v13, d1, 2, 0, 3, 0);
        var v03 = Permute(row3, 2, 0, 1, 0);
        v13 = Shuffle(v13, d1, 1, 2, 1, 2);
        var c0 = v00 * v10;
        var c2 = v01 * v11;
        var c4 = v02 * v12;
        var c6 = v03 * v13;

        v11 = Shuffle(d0, d2, 0, 1, 0, 0);
        v00 = Permute(row2, 2, 3, 1, 2);
        v10 = Shuffle(d0, v11, 3, 0, 1, 2);
        v01 = Permute(row1, 3, 2, 3, 1);
        v11 = Shuffle(d0, v11, 2, 1, 2, 0);
        v13 = Shuffle(d1, d2, 0, 1, 2, 2);
        v02 = Permute(row4, 2, 3, 1, 2);
        v12 = Shuffle(d1, v13, 3, 0, 1, 2);
        v03 = Permute(row3, 3, 2, 3, 1);
        v13 = Shuffle(d1, v13, 2, 1, 2, 0);
        c0 = MulSub(c0, v00, v10);
        c2 = MulSub(c2, v01, v11);
        c4 = MulSub(c4, v02, v12);
        c6 = MulSub(c6, v03, v13);

        v00 = Permute(row2, 3, 0, 3, 0);
        v10 = Shuffle(d0, d2, 2, 2, 0, 1);
        v10 = Permute(v10, 0, 3, 2, 0);
        v01 = Permute(row1, 1, 3, 0, 2);
        v11 = Shuffle(d0, d2, 0, 3, 0, 1);
        v11 = Permute(v11, 3, 0, 1, 2);
        v02 = Permute(row4, 3, 0, 3, 0);
        v12 = Shuffle(d1, d2, 2, 2, 2, 3);
        v12 = Permute(v12, 0, 3, 2, 0);
        v03 = Permute(row3, 1, 3, 0, 2);
        v13 = Shuffle(d1, d2, 0, 3, 2, 3);
        v13 = Permute(v13, 3, 0, 1, 2);
        v00 *= v10;
        v01 *= v11;
        v02 *= v12;
        v03 *= v13;

        var c1 = c0 - v00;
        c0 += v00;
        var c3 = c2 + v01;
        c2 -= v01;
        var c5 = c4 - v02;
        c4 += v02;
        var c7 = c6 + v03;
        c6 -= v03;
        c0 = Permute(Shuffle(c0, c1, 0, 2, 1, 3), 0, 2, 1, 3);
        c2 = Permute(Shuffle(c2, c3, 0, 2, 1, 3), 0, 2, 1, 3);
        c4 = Permute(Shuffle(c4, c5, 0, 2, 1, 3), 0, 2, 1, 3);
        c6 = Permute(Shuffle(c6, c7, 0, 2, 1, 3), 0, 2, 1, 3);

        // The determinant as x64's dot product adds it: the lanes' products in pairs.
        var p = c0 * row1;
        var det = (p.GetElement(0) + p.GetElement(1)) + (p.GetElement(2) + p.GetElement(3));
        if (float.Abs(det) < float.Epsilon)
        {
            var nan = float.NaN;
            result = new Matrix4x4(nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan, nan);
            return false;
        }
        var scale = Vector128<float>.One / det;
        var x = c0 * scale; var y = c2 * scale; var z = c4 * scale; var w = c6 * scale;
        result = new Matrix4x4(
            x.GetElement(0), x.GetElement(1), x.GetElement(2), x.GetElement(3),
            y.GetElement(0), y.GetElement(1), y.GetElement(2), y.GetElement(3),
            z.GetElement(0), z.GetElement(1), z.GetElement(2), z.GetElement(3),
            w.GetElement(0), w.GetElement(1), w.GetElement(2), w.GetElement(3));
        return true;
    }
}
