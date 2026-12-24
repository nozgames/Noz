//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  G / R / S on an emitter in the vfx editor (Vfx3DEmitterTransform): the view's delta into the
//  emitter's lines, and Euler angles back from a rotation in the format's order.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class Vfx3DEmitterTransformTests
{
    private const string Effect = """
        version 1
        // sparks
        emitter "sparks" {
            duration 1
            position 0 0.1 0
            shape { shapeType box; scale 0.5 1 2 }
        }
        emitter "smoke" {
            startSize 2
        }
        """;

    private static readonly Vfx3DEmitterFrame Floor = Vfx3DEmitterFrame.Identity;

    private static string Text => Effect.ReplaceLineEndings("\n");

    private static Vfx3DEmitterSource Emitter(string text, string name) => Vfx3DSource.Parse(text).Emitters.First(e => e.Name == name);

    private static View3DTransformDelta Delta(Vector3 pivot) => View3DTransformDelta.None(pivot);

    private static View3DTransformDelta Turn(Vector3 pivot, Vector3 axis, float degrees) =>
        Delta(pivot) with { Rotation = Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f) };

    // Same rotation (q and -q are one).
    private static void SameRotation(Quaternion a, Quaternion b, float tolerance = 1e-4f)
    {
        foreach (var v in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
        {
            var d = Vector3.Distance(Vector3.Transform(v, a), Vector3.Transform(v, b));
            Assert.True(d < tolerance, $"{a} vs {b}: {v} lands {d} apart");
        }
    }

    // ---- Euler round trip ----

    public static TheoryData<float, float, float> Angles => new()
    {
        { 0, 0, 0 }, { 30, 0, 0 }, { 0, 45, 0 }, { 0, 0, 60 }, { 10, 20, 30 }, { -35, 120, -150 },
        { 89, 10, 20 }, { -89.5f, 170, -170 }, { 45, -90, 90 }, { 12.3f, 45.6f, 78.9f }, { 179, -179, 1 },
    };

    [Theory]
    [MemberData(nameof(Angles))]
    public void EulerRoundTripGivesTheSameAngles(float x, float y, float z)
    {
        var v = new Vector3(x, y, z);
        var back = Vfx3DEmitterTransform.ToEuler(VfxMath3D.Euler(v), v);
        Assert.True(Vector3.Distance(back, v) < 1e-2f, $"{v} came back {back}");
    }

    [Fact]
    public void EulerFromAnyRotationRebuildsIt()
    {
        var random = new Random(7);
        for (var i = 0; i < 2000; i++)
        {
            var axis = Vector3.Normalize(new Vector3(random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1, random.NextSingle() * 2 - 1) + new Vector3(1e-3f));
            var q = Quaternion.CreateFromAxisAngle(axis, (random.NextSingle() * 2 - 1) * MathF.PI * 2);
            var near = new Vector3(random.Next(-180, 180), random.Next(-180, 180), random.Next(-180, 180));
            var euler = Vfx3DEmitterTransform.ToEuler(q, near);
            SameRotation(VfxMath3D.Euler(euler), q);
            // The nearer of the two sets: each angle within half a turn of near's.
            Assert.True(MathF.Abs(euler.X - near.X) <= 180.01f && MathF.Abs(euler.Y - near.Y) <= 180.01f && MathF.Abs(euler.Z - near.Z) <= 180.01f, $"{euler} far from {near}");
        }
    }

    [Theory]
    [InlineData(90f, 30f, 0f)]
    [InlineData(-90f, 0f, 40f)]
    [InlineData(90f, -120f, 15f)]
    public void EulerAtGimbalLockRebuildsTheRotation(float x, float y, float z)
    {
        var q = VfxMath3D.Euler(new Vector3(x, y, z));
        var euler = Vfx3DEmitterTransform.ToEuler(q, new Vector3(0, 0, z));
        SameRotation(VfxMath3D.Euler(euler), q);
        Assert.Equal(x, euler.X, 2);
        Assert.Equal(z, euler.Z, 2);
    }

    [Fact]
    public void ATurnAboutOneAxisChangesOneAngle()
    {
        // From 0 0 0, 120 degrees about X is `120 0 0`, not the other set (60 180 180).
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 120f * MathF.PI / 180f);
        Assert.Equal(new Vector3(120, 0, 0), Vfx3DEmitterTransform.RoundDegrees(Vfx3DEmitterTransform.ToEuler(q, Vector3.Zero)));
        // Past half a turn it keeps counting (Blender's compatible Euler).
        var near = new Vector3(0, 170, 0);
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 20f * MathF.PI / 180f) * VfxMath3D.Euler(near);
        Assert.Equal(new Vector3(0, 190, 0), Vfx3DEmitterTransform.RoundDegrees(Vfx3DEmitterTransform.ToEuler(turned, near)));
    }

    // ---- the text ----

    [Fact]
    public void MoveWritesThePositionLineRounded()
    {
        var text = Text;
        var e = Emitter(text, "sparks");
        var pivot = Vfx3DEmitterTransform.Pivot(e, Floor);
        Assert.Equal(new Vector3(0, 0.1f, 0), pivot);
        var after = Vfx3DEmitterTransform.Apply(text, "sparks", Delta(pivot) with { Translation = new Vector3(0.1000004f, 0.2f, 0) }, Floor);
        Assert.Equal(text.Replace("position 0 0.1 0", "position 0.1 0.3 0"), after);
    }

    [Fact]
    public void MoveOfAnUnsaidPositionInsertsItsLine()
    {
        var text = Text;
        var after = Vfx3DEmitterTransform.Apply(text, "smoke", Delta(Vector3.Zero) with { Translation = new Vector3(0, 0, -0.25f) }, Floor);
        Assert.Contains("position 0 0 -0.25", after);
        Assert.Equal(new Vector3(0, 0, -0.25f), Vfx3DEmitterTransform.Position(Emitter(after, "smoke")));
        Assert.Contains("// sparks", after);
        Assert.Contains("position 0 0.1 0", after);
    }

    [Fact]
    public void NothingChangedWritesNothing()
    {
        var text = Text;
        Assert.Equal(text, Vfx3DEmitterTransform.Apply(text, "smoke", Delta(Vector3.Zero), Floor));
        // Under the rounding: no line either.
        Assert.Equal(text, Vfx3DEmitterTransform.Apply(text, "smoke", Delta(Vector3.Zero) with { Translation = new Vector3(0.0002f, 0, 0) }, Floor));
        Assert.Equal(text, Vfx3DEmitterTransform.Apply(text, "smoke", Turn(Vector3.Zero, Vector3.UnitY, 0.01f), Floor));
    }

    [Fact]
    public void RotateWritesTheRotationLine()
    {
        var text = Text;
        var e = Emitter(text, "sparks");
        var after = Vfx3DEmitterTransform.Apply(text, "sparks", Turn(Vfx3DEmitterTransform.Pivot(e, Floor), Vector3.UnitZ, 45f), Floor);
        Assert.Contains("rotation 0 0 45", after);
        // The pivot is the emitter: it doesn't move.
        Assert.Contains("position 0 0.1 0", after);
        // Then about X: the world's X (the turn composes on the left).
        var again = Vfx3DEmitterTransform.Apply(after, "sparks", Turn(Vector3.Zero, Vector3.UnitX, 30f), Floor);
        var rotation = Vfx3DEmitterTransform.Rotation(Emitter(again, "sparks"));
        SameRotation(VfxMath3D.Euler(rotation),
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 6f) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4f), 2e-3f);
        foreach (var n in new[] { rotation.X, rotation.Y, rotation.Z })
            Assert.Equal(MathF.Round(n * 10f) / 10f, n);
    }

    [Fact]
    public void OnAWallTheMoveIsInTheEffectsSpace()
    {
        // On a Wall the effect's +Y points out of the wall (+Z): a move out of the wall is +Y.
        var wall = new Vfx3DEmitterFrame(new Vector3(0, 1.5f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f));
        var text = Text;
        var e = Emitter(text, "sparks");
        var pivot = Vfx3DEmitterTransform.Pivot(e, wall);
        Assert.True(Vector3.Distance(pivot, new Vector3(0, 1.5f, 0.1f)) < 1e-5f, $"{pivot}");
        var after = Vfx3DEmitterTransform.Apply(text, "sparks", Delta(pivot) with { Translation = new Vector3(0, 0, 0.2f) }, wall);
        Assert.Contains("position 0 0.3 0", after);
        // A turn about the view's Z is one about the effect's +Y (the wall maps its Y onto Z).
        var turned = Vfx3DEmitterTransform.Apply(text, "sparks", Turn(pivot, Vector3.UnitZ, 90f), wall);
        Assert.Contains("rotation 0 90 0", turned);
    }

    [Fact]
    public void ScaleWritesTheShapesScale()
    {
        var text = Text;
        var uniform = Vfx3DEmitterTransform.Apply(text, "sparks", Delta(Vector3.Zero) with { Scale = new Vector3(1.5f) }, Floor);
        Assert.Contains("shape { shapeType box; scale 0.75 1.5 3 }", uniform);
        // Along the world's up (the view's Y, the engine's) with the emitter turned 90
        // about Z: the shape's X lies along it.
        var turned = Vfx3DEmitterTransform.Apply(text, "sparks", Turn(Vector3.Zero, Vector3.UnitZ, 90f), Floor);
        var up = Enumerable.Range(0, 3).First(i => MathF.Abs(View3DControls.Axis(i).Y) > 0.5f);
        var factor = new Vector3(1);
        factor = up == 0 ? factor with { X = 2 } : up == 1 ? factor with { Y = 2 } : factor with { Z = 2 };
        var along = Vfx3DEmitterTransform.Apply(turned, "sparks", Delta(Vector3.Zero) with { Scale = factor }, Floor);
        Assert.Equal(new Vector3(1, 1, 2), Vfx3DEmitterTransform.ShapeScale(Emitter(along, "sparks")));
        // An emitter without a shape line gets one.
        var smoke = Vfx3DEmitterTransform.Apply(text, "smoke", Delta(Vector3.Zero) with { Scale = new Vector3(0.3f) }, Floor);
        Assert.Equal(new Vector3(0.3f), Vfx3DEmitterTransform.ShapeScale(Emitter(smoke, "smoke")));
        Assert.Contains("scale 0.3 0.3 0.3", smoke);
    }

    [Fact]
    public void SubEmittersAreKnown()
    {
        var text = Text.Replace("startSize 2", "startSize 2\n    subEmitters { birth \"sparks\" }");
        var source = Vfx3DSource.Parse(text);
        Assert.True(Vfx3DEmitterTransform.IsSubEmitter(source, "sparks"));
        Assert.False(Vfx3DEmitterTransform.IsSubEmitter(source, "smoke"));
    }
}
