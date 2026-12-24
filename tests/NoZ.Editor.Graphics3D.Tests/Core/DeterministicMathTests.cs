//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  DeterministicMath, the maths an import gives bit for bit the same on every system: Acos (a
//  port of the UCRT's acosf) and Invert (a port of .NET's x64 Matrix4x4.Invert). Golden values,
//  the bits Windows' MathF.Acos and Matrix4x4.Invert gave for them (x64, .NET 10; .NET 11 the
//  same), hold on every system: a Mac must import what Windows imports; so do the hashes of a
//  sweep of [-1, 1] and of 4000 matrices. On Windows x64 the port is also compared with the
//  functions it was ported from, value by value: the tripwire for a .NET or a Windows whose
//  MathF.Acos or Matrix4x4.Invert changes.
//

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// A fact that runs only where DeterministicMath's sources are the functions it was ported from:
// Windows on x64 with fused multiply-adds (the UCRT's acosf and .NET's x64 Invert take their
// FMA3 paths there).
public sealed class WindowsX64FactAttribute : FactAttribute
{
    public WindowsX64FactAttribute()
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64 || !Fma.IsSupported)
            Skip = "compares with MathF.Acos and Matrix4x4.Invert as Windows x64 has them (FMA3); elsewhere they differ by design, and the golden values check the port";
    }
}

public class DeterministicMathTests
{
    private const string Tripwire =
        "DeterministicMath is the reference for imported assets: the import's normals (MeshNormals, " +
        "LevelAssembly) come from it, and every level's baked light is keyed by those exact bits. " +
        "This system's {0} no longer matches the port it was taken from. Decide: keep the port (the " +
        "imports stay byte for byte; nothing else changes; this comparison then checks a function the " +
        "import no longer follows and can go, the golden values stay), or port the new {0} again " +
        "(every placed piece's normals may change, so every level's .lighting reads as stale until baked again).";

    private static readonly (uint X, uint Acos)[] AcosGolden =
    [
        (0x3f800000, 0x00000000),   // 1: 1
        (0xbf800000, 0x40490fdb),   // -1: -1
        (0x00000000, 0x3fc90fdb),   // 0: 0
        (0x80000000, 0x3fc90fdb),   // -0: -0
        (0x3f000000, 0x3f860a92),   // 0.5: 0.5
        (0xbf000000, 0x40060a92),   // -0.5: -0.5
        (0x3effffff, 0x3f860a92),   // below 0.5: 0.49999997
        (0x3f000001, 0x3f860a91),   // above 0.5: 0.50000006
        (0xbeffffff, 0x40060a92),   // -below 0.5: -0.49999997
        (0xbf000001, 0x40060a92),   // -above 0.5: -0.50000006
        (0x3f7fffff, 0x39b504f3),   // below 1: 0.99999994
        (0xbf7fffff, 0x40490a32),   // -below 1: -0.99999994
        (0x32800000, 0x3fc90fdb),   // 2^-26: 1.4901161E-08
        (0x327fffff, 0x3fc90fdb),   // below 2^-26: 1.490116E-08
        (0xb2800000, 0x3fc90fdb),   // -2^-26: -1.4901161E-08
        (0xb27fffff, 0x3fc90fdb),   // -below 2^-26: -1.490116E-08
        (0x00000001, 0x3fc90fdb),   // epsilon: 1E-45
        (0x80000001, 0x3fc90fdb),   // -epsilon: -1E-45
        (0x0da24260, 0x3fc90fdb),   // 1e-30: 1E-30
        (0x2edbe6ff, 0x3fc90fdb),   // 1e-10: 1E-10
        (0xb3d6bf95, 0x3fc90fdb),   // -1e-7: -1E-07
        (0x00800000, 0x3fc90fdb),   // smallest normal: 1.1754944E-38
        (0x3f800001, 0xffc00000),   // above 1: 1.0000001
        (0xbf800001, 0xffc00000),   // -above 1: -1.0000001
        (0x40000000, 0xffc00000),   // 2: 2
        (0xc0000000, 0xffc00000),   // -2: -2
        (0x7149f2ca, 0xffc00000),   // 1e30: 1E+30
        (0x7f7fffff, 0xffc00000),   // max: 3.4028235E+38
        (0xff7fffff, 0xffc00000),   // -max: -3.4028235E+38
        (0x7f800000, 0xffc00000),   // inf: Infinity
        (0xff800000, 0xffc00000),   // -inf: -Infinity
        (0x7fc00000, 0x7fc00000),   // nan: NaN
        (0xffc00000, 0xffc00000),   // -nan: NaN
        (0x7f800001, 0x7fc00001),   // snan: NaN
        (0x7fc12345, 0x7fc12345),   // nan payload: NaN
        (0xff812345, 0xffc12345),   // -snan payload: NaN
        (0x3c04f497, 0x3fc805f1),   // v0: 0.008114955
        (0xbe59f4b9, 0x3fe48436),   // v1: -0.2128476
        (0x3f251ae8, 0x3f5eae70),   // v2: 0.6449418
        (0xbec75c5a, 0x3ffc4190),   // v3: -0.38937646
        (0xbf17e777, 0x400d2fcc),   // v4: -0.5933756
        (0x3a1c4002, 0x3fc8fc53),   // v5: 0.00059604656
        (0xbeabcccf, 0x3ff4dc99),   // v6: -0.33554694
        (0xbc2a0a71, 0x3fca63f1),   // v7: -0.010378466
        (0xbf7861ad, 0x403968be),   // v8: -0.9702404
        (0x3e9a6441, 0x3fa1da90),   // v9: 0.30154613
        (0xbbf53f15, 0x3fca051a),   // v10: -0.0074843266
        (0xbf6d2225, 0x40305667),   // v11: -0.92630225
        (0xbe4bf3d7, 0x3fe2ba46),   // v12: -0.19917236
        (0x3f4a8f38, 0x3f286f5f),   // v13: 0.79124784
        (0x3dc24587, 0x3fbce6d4),   // v14: 0.094859175
        (0xbc11948c, 0x3fca3305),   // v15: -0.008885514
        (0x3e776ca7, 0x3fa9d322),   // v16: 0.24162541
        (0x3d2922cd, 0x3fc3c662),   // v17: 0.041292954
        (0x3eb48d0f, 0x3f9aee9d),   // v18: 0.3526387
        (0x3f31fcec, 0x3f4d5056),   // v19: 0.69526553
        (0x3ba8d292, 0x3fc86708),   // v20: 0.005152055
        (0xbf2dce5d, 0x40144b61),   // v21: -0.6789301
        (0xbe99cae8, 0x3ff01cf2),   // v22: -0.30037618
        (0xbf65dbee, 0x402be335),   // v23: -0.8978871
        (0x3f26dccb, 0x3f5c5f80),   // v24: 0.65180653
        (0x3b8d07ab, 0x3fc882d3),   // v25: 0.0043038926
        (0xbed2d5f5, 0x3fff631e),   // v26: -0.4117886
        (0x3e88c768, 0x3fa67263),   // v27: 0.26714635
        (0xbee83a49, 0x4002a8f8),   // v28: -0.45356968
        (0xbebb8f94, 0x3ff911df),   // v29: -0.3663298
        (0x3c002d0d, 0x3fc80f80),   // v30: 0.007823241
        (0xbb1234f6, 0x3fc958f5),   // v31: -0.00223094
        (0x3e93bb2f, 0x3fa398b2),   // v32: 0.28853747
        (0xbe92a27c, 0x3fee3dbf),   // v33: -0.2863959
        (0x3f362bcd, 0x3f476d89),   // v34: 0.71160585
        (0x3bae04d9, 0x3fc861d6),   // v35: 0.0053106365
        (0x3f4e3e04, 0x3f225138),   // v36: 0.8056338
        (0xbb649e46, 0x3fc9822a),   // v37: -0.0034884377
        (0x3e53c8d4, 0x3fae657b),   // v38: 0.20682079
        (0x3f53f11b, 0x3f186f3b),   // v39: 0.8278977
    ];
    private static readonly (string Name, uint[] M, bool Ok, uint[] Inverse)[] InvertGolden =
    [
        ("identity", [0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000],
            true, [0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000]),   // 0 negative zero(s)
        ("quarter turn about y, moved", [0x00000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x40400000, 0xc0000000, 0x40a00000, 0x3f800000],
            true, [0x00000000, 0x80000000, 0x3f800000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x00000000, 0x40a00000, 0x40000000, 0xc0400000, 0x3f800000]),   // 1 negative zero(s)
        ("quarter turn about x", [0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000],
            true, [0x3f800000, 0x80000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000]),   // 1 negative zero(s)
        ("half turn about z, moved", [0xbf800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x00000000, 0xc0800000, 0x3f000000, 0x40000000, 0x3f800000],
            true, [0xbf800000, 0x00000000, 0x00000000, 0x80000000, 0x00000000, 0xbf800000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x3f800000, 0x80000000, 0xc0800000, 0x3f000000, 0xc0000000, 0x3f800000]),   // 2 negative zero(s)
        ("rotation with scale", [0x3e882318, 0x3fa37829, 0xbf3d8fde, 0x00000000, 0xbf13742b, 0x3ea666be, 0x3eb518d9, 0x00000000, 0x3fb13f82, 0x3f2a383d, 0x3fd26fb2, 0x00000000, 0x3fa00000, 0xc0600000, 0x3e000000, 0x3f800000],
            true, [0x3df2057d, 0xbf8311eb, 0x3e8c0c3f, 0x00000000, 0x3f114e5b, 0x3f13e98b, 0x3e067e9c, 0x00000000, 0xbea87fe0, 0x3f20f9a4, 0x3ea64549, 0x00000000, 0x3ff0a4b4, 0x404e4fbf, 0x3d9e1669, 0x3f7fffff]),   // 0 negative zero(s)
        ("general", [0x40000000, 0xbf800000, 0x3f000000, 0x3e800000, 0x3e99999a, 0x40800000, 0xc0000000, 0x3f800000, 0xbf800000, 0x3f400000, 0x40400000, 0xbf000000, 0x3dcccccd, 0x3e4ccccd, 0x3e99999a, 0x3fc00000],
            true, [0x3eff2fa6, 0x3e0438ba, 0x3c9dfcae, 0xbe26a081, 0x3d4fda0a, 0x3e73c4e2, 0x3e257454, 0xbde80b21, 0x3e11758b, 0xbcb7e824, 0x3e927254, 0x3db16d47, 0xbd8c170f, 0xbd12e0eb, 0xbda3e95d, 0x3f2ce020]),   // 0 negative zero(s)
        ("singular", [0x3f800000, 0x40000000, 0x40400000, 0x40800000, 0x40000000, 0x40800000, 0x40c00000, 0x41000000, 0x00000000, 0x3f800000, 0x00000000, 0x3f800000, 0x40a00000, 0x40c00000, 0x40e00000, 0x41000000],
            false, [0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000]),   // 0 negative zero(s)
        ("zero", [0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000],
            false, [0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000, 0xffc00000]),   // 0 negative zero(s)
    ];

    private static uint Bits(float f) => BitConverter.SingleToUInt32Bits(f);
    private static float Float(uint u) => BitConverter.UInt32BitsToSingle(u);

    // Built and read field by field, not through the indexer (the game's docs/mac.md: a vector's indexer
    // wrote the wrong element under .NET 10 on osx-arm64).
    private static Matrix4x4 Matrix(uint[] m) => Matrix(Array.ConvertAll(m, Float));

    private static Matrix4x4 Matrix(float[] m) => new(
        m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7],
        m[8], m[9], m[10], m[11], m[12], m[13], m[14], m[15]);

    private static string Hex(Matrix4x4 m)
    {
        float[] f = [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
        return string.Join(" ", Array.ConvertAll(f, x => Bits(x).ToString("x8")));
    }

    [Fact]
    public void AcosGivesTheGoldenBits()
    {
        var wrong = new List<string>();
        foreach (var (x, expected) in AcosGolden)
        {
            var got = Bits(DeterministicMath.Acos(Float(x)));
            if (got != expected)
                wrong.Add($"acos(0x{x:x8}) = 0x{got:x8}, expected 0x{expected:x8}");
        }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void InvertGivesTheGoldenBits()
    {
        foreach (var (name, m, ok, inverse) in InvertGolden)
        {
            var got = DeterministicMath.Invert(Matrix(m), out var r);
            Assert.True(got == ok, $"{name}: Invert returned {got}, expected {ok}");
            Assert.True(Hex(r) == Hex(Matrix(inverse)), $"{name}:\n  got      {Hex(r)}\n  expected {Hex(Matrix(inverse))}");
        }
    }

    // Every 509th float of [0, 1] and of [-1, -0] (about 4.2 million), with both ends.
    private static IEnumerable<float> AcosSweep()
    {
        const uint one = 0x3f800000u;
        foreach (var sign in (uint[])[0u, 0x80000000u])
            for (var u = 0u; u <= one + 508; u += 509)
                yield return Float(sign | Math.Min(u, one));
    }

    // 4000 matrices from a fixed sequence (no trigonometry, nothing that differs between systems):
    // general ones and affine ones (last column 0 0 0 1) in turn, entries in [-4, 4).
    private static IEnumerable<Matrix4x4> InvertSweep()
    {
        var state = 0x9e3779b97f4a7c15UL;
        var f = new float[16];
        for (var i = 0; i < 4000; i++)
        {
            for (var k = 0; k < 16; k++)
            {
                state = state * 6364136223846793005UL + 1442695040888963407UL;
                f[k] = (float)((state >> 40) / 16777216.0 * 8 - 4);
            }
            if (i % 2 == 1) { f[3] = 0; f[7] = 0; f[11] = 0; f[15] = 1; }
            yield return Matrix(f);
        }
    }

    private static void Fnv(ref ulong hash, uint value)
    {
        for (var i = 0; i < 4; i++)
        {
            hash ^= (value >> (8 * i)) & 0xff;
            hash *= 1099511628211UL;
        }
    }

    // The sweeps' results hashed (FNV-1a over their bits), the hashes MathF.Acos and
    // Matrix4x4.Invert gave on Windows x64 (.NET 10 and 11): a change in any one result anywhere.
    [Fact]
    public void AcosSweepGivesTheGoldenHash()
    {
        var hash = 14695981039346656037UL;
        foreach (var x in AcosSweep())
            Fnv(ref hash, Bits(DeterministicMath.Acos(x)));
        Assert.Equal(0xba92369cd7c19a8aUL, hash);
    }

    [Fact]
    public void InvertSweepGivesTheGoldenHash()
    {
        var hash = 14695981039346656037UL;
        foreach (var m in InvertSweep())
        {
            var ok = DeterministicMath.Invert(m, out var r);
            Fnv(ref hash, ok ? 1u : 0u);
            foreach (var x in (float[])[r.M11, r.M12, r.M13, r.M14, r.M21, r.M22, r.M23, r.M24, r.M31, r.M32, r.M33, r.M34, r.M41, r.M42, r.M43, r.M44])
                Fnv(ref hash, Bits(x));
        }
        Assert.Equal(0x7b7744cf207b7458UL, hash);
    }

    [WindowsX64Fact]
    public void AcosEqualsMathFAcosAcrossTheRange()
    {
        var wrong = new List<string>();
        foreach (var x in AcosSweep())
        {
            var got = Bits(DeterministicMath.Acos(x));
            var expected = Bits(MathF.Acos(x));
            if (got != expected && wrong.Count < 8)
                wrong.Add($"acos(0x{Bits(x):x8}) = 0x{got:x8}, MathF.Acos gives 0x{expected:x8}");
        }
        Assert.True(wrong.Count == 0, string.Format(Tripwire, "MathF.Acos") + "\n" + string.Join("\n", wrong));
    }

    // Seeded random matrices: general ones, and affine ones (a rotation, scale and translation)
    // as the import inverts.
    [WindowsX64Fact]
    public void InvertEqualsMatrix4x4InvertOnRandomMatrices()
    {
        var random = new Random(4242);
        var wrong = new List<string>();
        for (var i = 0; i < 4000 && wrong.Count < 4; i++)
        {
            Matrix4x4 m;
            if (i % 2 == 0)
            {
                var f = new float[16];
                for (var k = 0; k < 16; k++)
                    f[k] = (float)(random.NextDouble() * 8 - 4);
                m = Matrix(f);
            }
            else
            {
                var axis = Vector3.Normalize(new Vector3((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f));
                m = Matrix4x4.CreateScale((float)(random.NextDouble() * 3 + 0.1), (float)(random.NextDouble() * 3 + 0.1), (float)(random.NextDouble() * 3 + 0.1))
                    * Matrix4x4.CreateFromAxisAngle(axis, (float)(random.NextDouble() * 7))
                    * Matrix4x4.CreateTranslation((float)(random.NextDouble() * 40 - 20), (float)(random.NextDouble() * 10), (float)(random.NextDouble() * 40 - 20));
            }
            var expectedOk = Matrix4x4.Invert(m, out var expected);
            var gotOk = DeterministicMath.Invert(m, out var got);
            if (gotOk != expectedOk || Hex(got) != Hex(expected))
                wrong.Add($"{Hex(m)}\n  port   {gotOk} {Hex(got)}\n  .NET   {expectedOk} {Hex(expected)}");
        }
        Assert.True(wrong.Count == 0, string.Format(Tripwire, "Matrix4x4.Invert") + "\n" + string.Join("\n", wrong));
    }
}
