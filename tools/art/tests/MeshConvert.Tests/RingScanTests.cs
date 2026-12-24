using System.Numerics;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

// `rig rings` (Score/RingScan.cs) on made-up limbs a metre long, 10 cm round: a tube of one
// thickness is a tube (a fail on an arm, a warning on a leg); the same tube swelling smoothly
// to 16 cm in its middle is muscle; swelling in three bulges with sharp creases between them is
// a stack of rings, and a slanted crease still counts as one round the limb.
public class RingScanTests
{
    // A closed tube along x from 0 to 1, its radius r(x) and its centre shifted up by lift(x).
    private static RigMesh Tube(Func<float, float> r, Func<float, float>? lift = null, int rows = 200, int sides = 24)
    {
        var p = new List<Vector3>();
        var faces = new List<int[]>();
        for (var i = 0; i <= rows; i++)
        {
            var x = i / (float)rows;
            for (var j = 0; j < sides; j++)
            {
                var a = MathF.Tau * j / sides;
                // A slanted band: the profile read at x shifted by how far up this side is.
                var y = MathF.Cos(a);
                var z = MathF.Sin(a);
                var radius = r(x + (lift?.Invoke(x) ?? 0) * y);
                p.Add(new Vector3(x, y * radius, z * radius));
            }
        }
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < sides; j++)
            {
                int a = i * sides + j, b = i * sides + (j + 1) % sides;
                faces.Add([a, b, b + sides, a + sides]);
            }
        int c0 = p.Count, c1 = p.Count + 1;
        p.Add(new Vector3(0, 0, 0));
        p.Add(new Vector3(1, 0, 0));
        for (var j = 0; j < sides; j++)
        {
            faces.Add([c0, j, (j + 1) % sides]);
            faces.Add([c1, rows * sides + (j + 1) % sides, rows * sides + j]);
        }
        return RigMesh.Build(p, faces);
    }

    private static RingLimb Scan(RigMesh mesh, bool arm = true) => RingScan.Scan(mesh, "test", "A", "B", Vector3.Zero, Vector3.UnitX, arm);

    [Fact]
    public void ATubeOfOneThicknessIsATubeFailingOnAnArmWarningOnALeg()
    {
        var arm = Scan(Tube(_ => 0.1f));
        Assert.Equal("tube", arm.Kind);
        Assert.Equal("fail", arm.Level);
        Assert.True(arm.Range < 0.02f, $"{arm.Range}");
        Assert.Equal("warn", Scan(Tube(_ => 0.1f), arm: false).Level);
    }

    [Fact]
    public void ASmoothSwellIsMuscle()
    {
        var limb = Scan(Tube(x => 0.1f + 0.06f * MathF.Pow(MathF.Sin(MathF.PI * x), 2)));
        Assert.True(limb.Kind == "muscle", $"{limb.Kind} {limb.From01} {limb.To01} range {limb.Range} r {limb.Radius} {RingScan.Trace(limb)}");
        Assert.Equal("pass", limb.Level);
        Assert.Empty(limb.Rings);
        Assert.InRange(limb.Belly, 0.1f, 0.5f);
    }

    [Fact]
    public void BulgesWithSharpCreasesBetweenThemAreAStackOfRings()
    {
        static float Bulges(float x) => 0.1f + 0.03f * MathF.Abs(MathF.Sin(MathF.PI * (x - 0.1f) / 0.27f));
        var limb = Scan(Tube(Bulges));
        Assert.Equal("rings", limb.Kind);
        Assert.Equal("fail", limb.Level);
        Assert.True(limb.Rings.Count >= 2, $"{limb.Rings.Count}");
        Assert.All(limb.Rings, r => Assert.True(r.Bend < 0, "creases are pinches"));

        // The same bands slanted 2 cm across the limb from one side to the other.
        var slanted = Scan(Tube(Bulges, _ => 0.02f));
        Assert.Equal("rings", slanted.Kind);
    }
}
