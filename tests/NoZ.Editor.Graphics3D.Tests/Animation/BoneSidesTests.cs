//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which bone is the other side's (Animation/BoneSides.cs), and what a mirrored clip makes of it (ClipMirror3D).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class BoneSidesTests
{
    private static BoneSides Of(params (string Name, string? On, float X, float Y)[] bones) =>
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
        for (var b = 4; b < 9; b++) Assert.Equal((BoneSides.Untold, 0), (sides[b], sides.Side(b)));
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
    public void TheOtherName_IsToldFromTheNameAlone(string name, string? other) => Assert.Equal(other, BoneSides.Named(name));

    // A cap turned on the left turns on the right in the mirrored clip; a lock without a pair stays where it is, the other way round.
    [Fact]
    public void AMirroredClip_MovesTheOtherSidesBone_WhateverItsName()
    {
        string[] names = ["Hips", "Cap_L", "Cap_R", "HemL", "HemR", "LockR"];
        Vector3[] at = [new(0f, 1f, 0f), new(0.2f, 0.4f, 0f), new(-0.2f, 0.4f, 0f), new(0.1f, -0.1f, 0f), new(-0.1f, -0.1f, 0f), new(-0.1f, 0.7f, 0f)];
        JointPose[] rest = [.. at.Select(p => new JointPose(p, Quaternion.Identity, Vector3.One))];
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [], [], names, [-1, 0, 0, 0, 0, 0], [.. names.Select(_ => Matrix4x4.Identity)], rest, Matrix4x4.Identity, [], -Vector3.One, Vector3.One, null);
        stream.Position = 0;
        var mesh = SkinnedMesh.Read(stream, "body");
        Assert.Equal([0, 2, 1, 4, 3, 5], ClipMirror3D.Partners(mesh));

        static Quaternion Turn(float z) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, z);
        var frame = (JointPose[])rest.Clone();
        (frame[1].Rotation, frame[4].Rotation, frame[5].Rotation) = (Turn(0.5f), Turn(0.3f), Turn(0.2f));
        var mirrored = ClipMirror3D.Mirror(mesh, new AnimationClip3D("lift", 30, 1, names.Length, 0f, frame), "lift'").GetFrame(0);
        float[] turned = [0f, 0f, -0.5f, -0.3f, 0f, -0.2f];
        for (var j = 0; j < names.Length; j++)
        {
            Assert.True(MathF.Abs(Quaternion.Dot(Turn(turned[j]), mirrored[j].Rotation)) > 0.99999f, names[j]);
            Assert.True(Vector3.Distance(at[j], mirrored[j].Translation) < 1e-5f, names[j]);
        }
    }

    // A tool bakes a clip at a time and shares the mesh between them.
    [Fact]
    public void TheSameMeshPlaysAnotherClip_AndKeepsItsOwn()
    {
        string[] names = ["Hips", "Cap_L"];
        JointPose[] rest = [new(Vector3.UnitY, Quaternion.Identity, Vector3.One), new(Vector3.UnitX, Quaternion.Identity, Vector3.One)];
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [], [], names, [-1, 0], [Matrix4x4.Identity, Matrix4x4.Identity], rest, Matrix4x4.Identity, [new AnimationClip3D("still", 30, 1, 2, 0f, rest)], -Vector3.One, Vector3.One, null);
        stream.Position = 0;
        var mesh = SkinnedMesh.Read(stream, "body");
        var lift = new AnimationClip3D("lift", 30, 1, 2, 0f, rest);
        var playing = mesh.Playing(lift);
        Assert.Same(lift, Assert.Single(playing.Clips));
        Assert.Equal("still", Assert.Single(mesh.Clips).Name);
        Assert.Same(mesh.JointNames, playing.JointNames);
        Assert.Equal((mesh.BoundsMin, mesh.BoundsMax, mesh.SkinJointCount), (playing.BoundsMin, playing.BoundsMax, playing.SkinJointCount));
        // Every array and value of it but the clips: one that is added to the class later is shared as well.
        foreach (var its in typeof(SkinnedMesh).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.Name != nameof(SkinnedMesh.Clips) && (p.PropertyType.IsArray || p.PropertyType.IsValueType)))
            Assert.Equal(its.GetValue(mesh), its.GetValue(playing));
        Assert.Throws<ArgumentException>(() => mesh.Playing(new AnimationClip3D("of another", 30, 1, 1, 0f, [rest[0]])));
    }
}
