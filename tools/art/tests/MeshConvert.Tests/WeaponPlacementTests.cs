//
//  Weapons are placed by their longest axis: a generator lays a gun along X, and one scaled by its
//  upright extent comes out several times too long.
//

using System.Numerics;
using Xunit;

namespace MeshConvert.Tests;

public class WeaponPlacementTests
{
    // A gun as an image-to-3D model gives it from a left-side concept: along X, the stock (tall) at +X, the
    // barrel (thin) toward -X; 1.0 m long, 0.25 m tall at the stock.
    private static TestGlb Gun() => new TestGlb()
        .AddBox(new Vector3(0.35f, 0, 0), new Vector3(0.15f, 0.125f, 0.04f), true)
        .AddBox(new Vector3(-0.15f, 0.08f, 0), new Vector3(0.35f, 0.025f, 0.025f), false);

    private static (Vector3 Lo, Vector3 Hi, MeshText Mesh, ConvertOptions O) Convert(TestGlb glb, string orient, double length, double grip)
    {
        var path = glb.Save("weapon.glb");
        var o = new ConvertOptions
        {
            Glb = path, Out = Path.Combine(Path.GetDirectoryName(path)!, "weapon.mesh"), Name = "weapon", Kind = "weapon", Length = length, Grip = grip,
            Orient = orient, Rows = TestPaths.Rows, Palette = TestPaths.Palette, Median = 0,
        };
        Converter.Run(o);
        var mesh = MeshText.Read(o.Out);
        return (mesh.Vertices.Aggregate(Vector3.Min), mesh.Vertices.Aggregate(Vector3.Max), mesh, o);
    }

    [Fact]
    public void GunLaidAlongXBecomesAGunAlongMinusZ()
    {
        var (lo, hi, mesh, _) = Convert(Gun(), "gun", 0.9, 0.25);
        // The long axis is the length, along Z; up stays up; thin across X.
        Assert.Equal(0.9f, hi.Z - lo.Z, 3);
        Assert.Equal(0.25f * 0.9f, hi.Y - lo.Y, 3);
        Assert.Equal(0.08f * 0.9f, hi.X - lo.X, 3);
        // The muzzle (the barrel's thin end) is at -Z, the stock at +Z.
        var muzzle = mesh.Vertices.Where(v => v.Z < lo.Z + 0.01f).ToList();
        var butt = mesh.Vertices.Where(v => v.Z > hi.Z - 0.01f).ToList();
        Assert.True(muzzle.Max(v => v.Y) - muzzle.Min(v => v.Y) < 0.06f);
        Assert.True(butt.Max(v => v.Y) - butt.Min(v => v.Y) > 0.2f);
        // The grip, a quarter of the length from the butt, is the origin.
        Assert.Equal(0.25f * 0.9f, hi.Z, 3);
        // The barrel sits above the stock's middle, as it was.
        Assert.True(muzzle.Average(v => v.Y) > 0.05f);
    }

    [Fact]
    public void GripOptionMovesTheOrigin()
    {
        var (lo, hi, _, _) = Convert(Gun(), "gun", 0.9, 0.4);
        Assert.Equal(0.4f * 0.9f, hi.Z, 3);
        Assert.Equal(-0.6f * 0.9f, lo.Z, 3);
    }

    [Fact]
    public void GunPointingTheOtherWayIsTurned()
    {
        // The same gun mirrored: stock at -X, barrel toward +X.
        var glb = new TestGlb()
            .AddBox(new Vector3(-0.35f, 0, 0), new Vector3(0.15f, 0.125f, 0.04f), true)
            .AddBox(new Vector3(0.15f, 0.08f, 0), new Vector3(0.35f, 0.025f, 0.025f), false);
        var (lo, hi, mesh, _) = Convert(glb, "gun", 0.9, 0.25);
        Assert.Equal(0.9f, hi.Z - lo.Z, 3);
        var muzzle = mesh.Vertices.Where(v => v.Z < lo.Z + 0.01f).ToList();
        Assert.True(muzzle.Max(v => v.Y) - muzzle.Min(v => v.Y) < 0.06f);
        Assert.True(muzzle.Average(v => v.Y) > 0.05f);
    }

    [Fact]
    public void MeleeStandsOnItsHandle()
    {
        // An axe laid along Z: a thin handle, the wide head at -Z (its blade plane is X-Z... wide along X).
        var glb = new TestGlb()
            .AddBox(new Vector3(0, 0, 0.1f), new Vector3(0.02f, 0.02f, 0.4f), true)
            .AddBox(new Vector3(0.1f, 0, -0.25f), new Vector3(0.15f, 0.015f, 0.05f), false);
        var (lo, hi, mesh, _) = Convert(glb, "melee", 0.75, 0.25);
        Assert.Equal(0.75f, hi.Y - lo.Y, 3);
        // The head is up; the blade's plane is along Z, thin across X.
        var head = mesh.Vertices.Where(v => v.Y > hi.Y - 0.05f).ToList();
        Assert.True(head.Max(v => v.Z) - head.Min(v => v.Z) > 0.25f);
        Assert.True(hi.X - lo.X < 0.05f);
        Assert.Equal(-0.25f * 0.75f, lo.Y, 3);
    }

    [Fact]
    public void WindingStaysOutward()
    {
        var (_, _, mesh, _) = Convert(Gun(), "gun", 0.9, 0.25);
        var centre = mesh.Vertices.Aggregate(Vector3.Zero, (a, v) => a + v) / mesh.Vertices.Count;
        // The stock's +Z face (the butt plate) faces +Z.
        var hiZ = mesh.Vertices.Max(v => v.Z);
        foreach (var f in mesh.Groups.Single().Faces)
        {
            var a = mesh.Vertices[f.Vertices[0]];
            var b = mesh.Vertices[f.Vertices[1]];
            var c = mesh.Vertices[f.Vertices[2]];
            if (a.Z > hiZ - 1e-4 && b.Z > hiZ - 1e-4 && c.Z > hiZ - 1e-4)
                Assert.True(Vector3.Cross(b - a, c - a).Z > 0);
        }
        Assert.True(centre.Z > -1);
    }
}
