//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the mesh places, moved in View where it is drawn (MeshPlaced, MeshEditor.Placed.cs): an
//  own effect, a prop, a socket and a camera keep an offset on their bind, and a move made
//  where a clip draws them (the bind on a posed bone) is kept as the offset at rest that draws it
//  there: drawn' = drawn * delta. At rest it is exactly the Bind Pose's edit. What isn't this
//  file's refuses as the Bind Pose does.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPlacedTests
{
    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 2e-4f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    private static MeshFile Gun(out string folder)
    {
        folder = MeshPropTests.NewFolder();
        MeshPropTests.WriteFixture(folder);
        Directory.CreateDirectory(Path.Combine(folder, "fx"));
        MeshPropTests.Write(folder, "fx/smoke.vfx3d", """emitter "a" { startLifetime 10; emission { rateOverTime 20 } }""");
        var path = Path.Combine(folder, "gun.mesh");
        var gun = File.ReadAllText(path).Replace("\r\n", "\n").Replace("props {",
            "effects {\n    effect smoke \"fx/smoke.vfx3d\" bone=mag { position 0 0.1 0 }\n    effect wisp \"fx/smoke.vfx3d\" socket=muzzle\n    effect fire \"fx/smoke.vfx3d\" { position 0 1 0 }\n}\nprops {");
        MeshPropTests.Write(folder, "gun.mesh", gun);
        return MeshFile.LoadResolved(path);
    }

    [Theory]
    [InlineData(MeshRestKind.Effect, "smoke")]      // on a bone
    [InlineData(MeshRestKind.Effect, "wisp")]       // on a socket on a bone
    [InlineData(MeshRestKind.Prop, "magazine")]     // a held prop on a bone
    [InlineData(MeshRestKind.Socket, "muzzle")]
    public void AMoveWhereAClipDrawsItIsKeptAsItsOffsetAtRest(MeshRestKind kind, string name)
    {
        var gun = Gun(out _);
        var bone = MeshPlaced.BindBone(gun, kind, name)!;
        Assert.NotNull(bone);
        var boneRest = MeshRestEdit.BoneRest(gun.Bones[gun.FindBone(bone)]);
        var bonePosed = boneRest * Matrix4x4.CreateRotationY(MathF.PI / 2f) * Matrix4x4.CreateTranslation(0.2f, 0.5f, -0.1f);
        var pose = MeshPlaced.Pose(boneRest, bonePosed);
        var drawn = MeshPlaced.Rest(gun, kind, name)!.Value * pose;

        // G 0.1 along X where it is drawn, then R 30 degrees about Z round its drawn origin.
        var move = Matrix4x4.CreateTranslation(0.1f, 0f, 0f);
        var moved = MeshPlaced.Move(gun, kind, name, move, pose);
        Near(drawn * move, MeshPlaced.Rest(moved, kind, name)!.Value * pose);

        var at = (drawn * move).Translation;
        var turn = MeshRestEdit.Delta(at, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 6f), Vector3.Zero);
        var turned = MeshPlaced.Move(moved, kind, name, turn, pose);
        Near(drawn * move * turn, MeshPlaced.Rest(turned, kind, name)!.Value * pose);
        // The drawn origin stays where it was turned about.
        Assert.True(Vector3.Distance(at, (MeshPlaced.Rest(turned, kind, name)!.Value * pose).Translation) < 2e-4f);
        // Only its own offset changed: the bind and the bones as they were.
        Assert.Equal(gun.Bones.Select(b => (b.Name, b.Head)), turned.Bones.Select(b => (b.Name, b.Head)));
    }

    // At rest (no clip, model space) the move is the Bind Pose's own edit, exactly.
    [Fact]
    public void AtRestItIsTheBindPosesEdit()
    {
        var gun = Gun(out _);
        var delta = MeshRestEdit.Delta(new Vector3(0.04f, 0.2f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f), new Vector3(0f, 0.05f, 0.02f));
        Assert.Equal(MeshEffectEdit.Move(gun, "smoke", delta).Effects[0].Position, MeshPlaced.Move(gun, MeshRestKind.Effect, "smoke", delta, Matrix4x4.Identity).Effects[0].Position);
        Assert.Equal(MeshEffectEdit.Move(gun, "smoke", delta).Effects[0].Rotation, MeshPlaced.Move(gun, MeshRestKind.Effect, "smoke", delta, Matrix4x4.Identity).Effects[0].Rotation);
        // A model-space effect has no bone: the pose never moves it.
        Assert.Null(MeshPlaced.BindBone(gun, MeshRestKind.Effect, "fire"));
        var up = MeshPlaced.Move(gun, MeshRestKind.Effect, "fire", Matrix4x4.CreateTranslation(0, 0.5f, 0), Matrix4x4.Identity);
        Assert.Equal(new Vector3(0, 1.5f, 0), up.Effects[2].Position);
        // The pose of a joint not moved is none.
        Assert.True(MeshPlaced.Pose(Matrix4x4.CreateTranslation(1, 2, 3), Matrix4x4.CreateTranslation(1, 2, 3)).IsIdentity);
    }

    // S: a uniform factor, the pose or not.
    [Fact]
    public void SScalesAPropOrAnEffect()
    {
        var gun = Gun(out _);
        Assert.Equal(2f, MeshPlaced.Scale(gun, MeshRestKind.Effect, "smoke", 2f).Effects[0].Scale);
        Assert.Equal(0.5f, MeshPlaced.Scale(gun, MeshRestKind.Prop, "magazine", 0.5f).Props[0].Scale);
        Assert.Throws<RestEditException>(() => MeshPlaced.Scale(gun, MeshRestKind.Socket, "muzzle", 2f));
    }

    // What isn't this file's refuses as at the Bind Pose: a prop's effect, a held prop's
    // socket, a nested prop's placement (the holder's, arms.mesh holding gun holding magazine).
    [Fact]
    public void WhatIsAnotherFilesRefuses()
    {
        var folder = MeshPropTests.NewFolder();
        var arms = MeshFile.LoadResolved(MeshPropTests.WriteFixture(folder));
        Assert.Contains("gun.mesh", MeshPlaced.Refusal(arms, MeshRestKind.Socket, "gun/muzzle"));
        Assert.NotNull(MeshPlaced.Refusal(arms, MeshRestKind.Prop, "gun/magazine"));
        Assert.Null(MeshPlaced.Refusal(arms, MeshRestKind.Prop, "gun"));
        Assert.Null(MeshPlaced.Refusal(arms, MeshRestKind.Socket, "palm"));
        Assert.Throws<RestEditException>(() => MeshPlaced.Move(arms, MeshRestKind.Socket, "gun/muzzle", Matrix4x4.CreateTranslation(0.1f, 0, 0), Matrix4x4.Identity));
        // A posed bone's own prop moves on it (arms' gun on weapon).
        var weapon = MeshRestEdit.BoneRest(arms.Bones[arms.FindBone("weapon")]);
        var pose = MeshPlaced.Pose(weapon, weapon * Matrix4x4.CreateRotationZ(0.7f));
        var drawn = MeshPlaced.Rest(arms, MeshRestKind.Prop, "gun")!.Value * pose;
        var moved = MeshPlaced.Move(arms, MeshRestKind.Prop, "gun", Matrix4x4.CreateTranslation(0, 0, 0.3f), pose);
        Near(drawn * Matrix4x4.CreateTranslation(0, 0, 0.3f), MeshPlaced.Rest(moved, MeshRestKind.Prop, "gun")!.Value * pose);
        Assert.Equal("weapon", moved.Props[0].Bone);
    }
}
