//
//  Which bone is the other side's (AutoRig/Sides.cs), and that one whose pair cannot be told is never made one of two
//  with a stranger: not in the solver's halves, not in a copy's.
//

using System.Numerics;
using MeshConvert.AutoRig;
using Xunit;

namespace MeshConvert.Tests;

public class SidesTests(BipedFixture biped) : IClassFixture<BipedFixture>
{
    private static Sides Of(params (string Name, string? On, float X, float Y)[] bones) =>
        new([.. bones.Select(b => b.Name)], [.. bones.Select(b => new Vector3(b.X, b.Y, 0f))], [.. bones.Select(b => Array.FindIndex(bones, p => p.Name == b.On))]);

    private static readonly (string, string?, float, float)[] Body =
        [("Hips", null, 0f, 1f), ("LeftArm", "Hips", 0.2f, 1.4f), ("RightArm", "Hips", -0.2f, 1.4f), ("Head", "Hips", 0.01f, 1.6f)];

    [Theory]
    [InlineData("LeftCuff", "RightCuff")]
    [InlineData("rig:LeftCuff", "rig:RightCuff")]
    [InlineData("hand_l", "hand_r")]
    [InlineData("hand_l_01", "hand_r_01")]
    [InlineData("Ear.L", "Ear.R")]
    [InlineData("Cap_L", "Cap_R")]
    [InlineData("HemL", "HemR")]
    [InlineData("HemFL", "HemFR")]
    [InlineData("EarL2", "EarR2")]
    public void Pairs_AreKnown_WhereverTheNameSaysTheSide(string left, string right)
    {
        var sides = Of([.. Body, (left, "LeftArm", 0.3f, 1.3f), (right, "RightArm", -0.3f, 1.3f)]);
        Assert.Equal((5, 4), (sides[4], sides[5]));
        Assert.Equal((1, -1), (sides.Side(4), sides.Side(5)));
        Assert.Equal((right, left), (sides.Other(left), sides.Other(right)));
        Assert.Equal((0, 3), (sides[0], sides[3]));
    }

    [Fact]
    public void WhatHasNoPair_IsUntold_AndTheBoneItHangsOnAnswersForIt()
    {
        // A lock on one side alone, two of one side whose names end so, and a pair under two unlike names.
        var sides = Of([.. Body, ("LockR", "Head", -0.1f, 1.7f), ("BagL", "RightArm", -0.2f, 1f), ("BagR", "RightArm", -0.3f, 1f), ("Holster", "LeftArm", 0.2f, 0.9f), ("Pouch", "RightArm", -0.2f, 0.9f)]);
        for (var b = 4; b < 9; b++) Assert.Equal((Sides.Untold, 0), (sides[b], sides.Side(b)));
        Assert.Equal((3, 1, 1, 2, 1), (sides.Turn(4), sides.Turn(5), sides.Turn(6), sides.Turn(7), sides.Turn(8)));
        Assert.Null(sides.Other("Pouch"));
        Assert.Equal(["LockR", "BagL", "BagR", "Holster", "Pouch"], sides.Lone(Enumerable.Range(0, 9)));
    }

    [Theory]
    [InlineData("LeftEar*", "RightEar*")]
    [InlineData("HemL", "HemR")]
    [InlineData("Cape_L", "Cape_R")]
    [InlineData("L foot", "R foot")]
    [InlineData("Tail", null)]
    [InlineData("Swing_Lock", null)]
    [InlineData("ALL", null)]
    public void TheOtherName_IsToldFromTheNameAlone(string name, string? other) => Assert.Equal(other, Sides.Named(name));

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
