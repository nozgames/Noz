//
//  A bone whose pair on the other side cannot be told (the engine's BoneSides) is never made one of two with a stranger:
//  not in the solver's halves, not in a copy's.
//

using MeshConvert.AutoRig;
using NoZ;
using Xunit;

namespace MeshConvert.Tests;

public class SidesTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    // The forearms under names of which neither tells the other.
    private Rigged Strangers()
    {
        var rig = Rigged.Load(biped.Rig.Path);
        (rig.Short[rig.Find("LeftForeArm")], rig.Short[rig.Find("RightForeArm")]) = ("Mitten", "Claw");
        return rig;
    }

    [Fact]
    public void ACopy_KeepsStrangersApart()
    {
        var rig = Strangers();
        var (left, right) = (Array.IndexOf(rig.Short, "Mitten"), Array.IndexOf(rig.Short, "Claw"));
        var own = WeightDiff.Dense(rig);
        var field = WeightCopy.Transfer(rig, rig.Mesh, CopyBones.Of(rig), rig.Cx, "both", own);
        Assert.Contains(own, w => w[right] > 0.9f);
        for (var v = 0; v < own.Length; v++)
        {
            if (own[v][right] < 0.1f && own[v][left] < 0.1f) continue;
            Assert.True(MathF.Abs(field.W[v][right] - own[v][right]) < 0.05f && MathF.Abs(field.W[v][left] - own[v][left]) < 0.05f, $"vertex {v}: {field.W[v][left]} {field.W[v][right]}, was {own[v][left]} {own[v][right]}");
        }
    }

    [Fact]
    public void TheSolversHalves_KeepStrangersApart_AndSaySo()
    {
        var rig = Strangers();
        List<SkeletonBone> bones = [.. rig.Bones.Select((b, i) => new SkeletonBone { Name = b.Name, Short = rig.Short[i], Parent = b.ParentIndex, Head = rig.Head[i], Tail = rig.Tail[i], Deform = b.Deform })];
        var said = new List<string>();
        var set = RigWeights.Solve(rig.Mesh, bones, new Recipe(), rig.Mesh.Mirror(rig.Cx, rig.Mesh.MirrorTolerance), rig.Cx, said.Add);
        Assert.Contains(said, s => s.Contains("no pair on the other side is known for", StringComparison.Ordinal) && s.Contains("Mitten", StringComparison.Ordinal) && s.Contains("Claw", StringComparison.Ordinal));
        var (left, right) = (Array.IndexOf(rig.Short, "Mitten"), Array.IndexOf(rig.Short, "Claw"));
        for (var v = 0; v < set.Kept.Length; v++)
        {
            Assert.InRange(set.Kept[v].Sum(k => k.W), 0.999f, 1.001f);
            Assert.DoesNotContain(set.Kept[v], k => k.W > 0.02f && k.Bone == (rig.Mesh.P[v].X > rig.Cx + 0.1f ? right : rig.Mesh.P[v].X < rig.Cx - 0.1f ? left : -1));
        }
        Assert.Contains(set.Kept, k => k[0].Bone == left && k[0].W > 0.9f);
    }
}
