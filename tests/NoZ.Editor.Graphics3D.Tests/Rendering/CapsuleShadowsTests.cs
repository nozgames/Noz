//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// A pixel asks only the capsules marked in its square metre: each that reaches it is among them.
public class CapsuleShadowsTests
{
    private static readonly uint[] Masks = new uint[CapsuleShadows3D.Cells * CapsuleShadows3D.Cells * 2];

    [Theory]
    [InlineData(0.3f, 40f)]     // shoes on a field
    [InlineData(2.5f, 300f)]    // large ones, far from the origin
    [InlineData(20f, 60f)]      // one that reaches past all the cells there are
    public void ACapsuleIsMarkedWhereverItReaches(float reach, float across)
    {
        var random = new Random(5);
        Vector3 Any(float size) => new((random.NextSingle() - 0.5f) * size, (random.NextSingle() - 0.5f) * size, (random.NextSingle() - 0.5f) * size);
        for (var n = 0; n < 300; n++)
        {
            Array.Clear(Masks);
            var index = random.Next(CapsuleShadows3D.MaxCapsules);
            var a = Any(across);
            var b = a + Any(0.6f);
            CapsuleShadows3D.Mark(Masks, index, a, b, reach);
            for (var k = 0; k < 50; k++)
            {
                var p = Vector3.Lerp(a, b, random.NextSingle()) + Vector3.Normalize(Any(1f)) * reach * random.NextSingle();
                var cell = CapsuleShadows3D.CellOf((int)MathF.Floor(p.X), (int)MathF.Floor(p.Z));
                Assert.True((Masks[cell * 2 + (index >> 5)] & 1u << (index & 31)) != 0, $"{p} is not in a cell of {a} to {b}, {reach} m");
            }
        }
    }

    [Fact]
    public void AShoeLeavesNearlyAllOfThemEmpty()
    {
        Array.Clear(Masks);
        for (var i = 0; i < 20; i++)
            CapsuleShadows3D.Mark(Masks, i, new Vector3(i * 3.3f, 0.1f, i * 1.7f), new Vector3(i * 3.3f + 0.2f, 0.1f, i * 1.7f), 0.3f);
        Assert.InRange(Masks.Count(m => m != 0), 20, 80);
    }
}
