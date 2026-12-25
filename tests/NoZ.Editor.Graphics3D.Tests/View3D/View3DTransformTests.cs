//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The modal transform's math and typed values (View3D.Transform.cs): the delta about a pivot,
//  axis projection of a free move, snapping, the angle and spring inputs, typing rules, and the
//  mesh side (MeshEditor.Transform.cs): positions committed to Source rounded to 0.1 mm and
//  written with nothing else changed; proportional editing's falloff, partial deltas and the
//  nearest-selected distances.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class View3DTransformTests
{
    private const float Epsilon = 1e-4f;

    private static void Near(Vector3 expected, Vector3 actual, float epsilon = Epsilon) =>
        Assert.True(Vector3.Distance(expected, actual) <= epsilon, $"expected {expected}, got {actual}");

    // A perspective view from eye at target, 800 x 600 pixels.
    private static View3DTransformView View(Vector3 eye, Vector3 target, bool perspective = true)
    {
        var view = Matrix4x4.CreateLookAt(eye, target, MathF.Abs(Vector3.Normalize(eye - target).Y) > 0.99f ? -Vector3.UnitZ : Vector3.UnitY);
        var projection = perspective
            ? Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 800f / 600f, 0.1f, 100f)
            : Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f);
        return new View3DTransformView(view * projection, new Vector2(800, 600), eye, eye - target, perspective);
    }

    // ---- the delta ----

    [Fact]
    public void RotationTurnsAboutThePivot()
    {
        var delta = View3DTransformDelta.None(new Vector3(1, 0, 0)) with
        {
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f),
        };
        // Right-handed about +Y: +X goes to -Z.
        Near(new Vector3(1, 0, -1), delta.Apply(new Vector3(2, 0, 0)));
        Near(new Vector3(1, 0, 0), delta.Apply(new Vector3(1, 0, 0)));
    }

    [Fact]
    public void ScaleAlongAnAxisAboutThePivot()
    {
        View3DControls.ApplyBlender();
        var delta = View3DTransformDelta.None(new Vector3(0, 1, 0)) with { Scale = new Vector3(1, 0.5f, 1) };
        // Along Y, the engine's up: only heights about y = 1 halve.
        Near(new Vector3(2, 2, 3), delta.Apply(new Vector3(2, 3, 3)));
        Near(new Vector3(2, 0.5f, 3), delta.Apply(new Vector3(2, 0, 3)));
    }

    // ---- mouse input ----

    [Fact]
    public void AxisProjectionFollowsTheMouseAlongTheAxis()
    {
        var view = View(new Vector3(0, 0, 10), Vector3.Zero);
        // A free move up and right, constrained to X: the X part.
        var moved = View3DTransformMath.AxisProjection(view, Vector3.Zero, Vector3.UnitX, new Vector3(1, 1, 0));
        Near(new Vector3(1, 0, 0), moved);
    }

    [Fact]
    public void AxisProjectionReachesAcrossDepthForARecedingAxis()
    {
        // Seen from above and in front, the Z axis recedes: a move toward the bottom of the screen
        // comes toward the eye along Z, more than its length in the view plane.
        var view = View(new Vector3(0, 5, 5), Vector3.Zero);
        var center = Vector3.Zero;
        view.Project(center, out var c);
        var input = view.AtDepth(c + new Vector2(0, 40), center) - center;
        var moved = View3DTransformMath.AxisProjection(view, center, Vector3.UnitZ, input);
        Assert.True(moved.Z > input.Length(), $"moved {moved}, input {input}");
        // The moved point is where the cursor is, on screen.
        view.Project(center + moved, out var p);
        Assert.True(MathF.Abs(p.Y - (c.Y + 40)) < 0.5f, $"projected {p}, cursor {c + new Vector2(0, 40)}");
    }

    [Fact]
    public void AxisAlongTheViewTakesTheVerticalMotionSquared()
    {
        var view = View(new Vector3(0, 0, 10), Vector3.Zero);
        var up = view.ScreenUp(Vector3.Zero);
        var moved = View3DTransformMath.AxisProjection(view, Vector3.Zero, Vector3.UnitZ, up * 0.5f);
        // f = (2 * 0.5)^2 = 1, along -axis.
        Near(new Vector3(0, 0, -1), moved);
    }

    [Fact]
    public void RayRayFindsTheClosestPoint()
    {
        Assert.True(View3DTransformMath.RayRay(Vector3.Zero, Vector3.UnitX, new Vector3(2, 1, -1), Vector3.UnitZ, out var lambda));
        Assert.Equal(2f, lambda, 4);
        Assert.False(View3DTransformMath.RayRay(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitX, out _));
    }

    [Fact]
    public void AngleDeltaIsBlendersSign()
    {
        // From right of the centre to above it (y down): a quarter turn counter-clockwise on
        // screen, negative as Blender's InputAngle.
        var turn = View3DTransformMath.AngleDelta(Vector2.Zero, new Vector2(10, 0), new Vector2(0, -10));
        Assert.Equal(-MathF.PI / 2f, turn, 4);
        Assert.Equal(MathF.PI / 2f, View3DTransformMath.AngleDelta(Vector2.Zero, new Vector2(0, -10), new Vector2(10, 0)), 4);
        Assert.Equal(0f, View3DTransformMath.AngleDelta(Vector2.Zero, Vector2.Zero, new Vector2(10, 0)));
    }

    [Fact]
    public void AngleDeltaOfAHeldCursorIsZero()
    {
        // The arc cosine of a unit vector's dot with itself (0.99999994 in floats) gave up to
        // 0.04 degrees for a cursor that hadn't moved, about a third of the pixels around a pivot.
        var center = new Vector2(429.21454f, 370.25375f);
        for (var x = 0; x < 1600; x += 7)
            for (var y = 0; y < 900; y += 7)
                Assert.Equal(0f, View3DTransformMath.AngleDelta(center, new Vector2(x, y), new Vector2(x, y)));
    }

    // The mesh editor's Animate R on arms.mesh's rifle/mag (the pivot where that view showed it):
    // the cursor moved, then held on a pixel where the old per-frame sum crept 0.0198 degrees a frame.
    [Fact]
    public void RotateHoldsItsAngleWhileTheCursorIsHeld()
    {
        var center = new Vector2(429.21454f, 370.25375f);
        var angle = new View3DTransformAngle();
        angle.Begin(new Vector2(800, 420));
        for (var i = 1; i <= 5; i++) angle.Update(center, Vector2.Lerp(new Vector2(800, 420), new Vector2(879, 380), i / 5f));
        var held = angle.Angle;
        Assert.True(held < -0.1f && held > -0.12f, $"angle {held}");
        for (var frame = 0; frame < 600; frame++)
            Assert.Equal(held, angle.Update(center, new Vector2(879, 380)));
    }

    [Fact]
    public void RotateIsTheTurnFromTheStartWoundPastHalfTurns()
    {
        var center = new Vector2(100, 100);
        var angle = new View3DTransformAngle();
        var start = new Vector2(150, 100);
        angle.Begin(start);
        // Back and forth to the same place: the same angle (a function of the cursor, not a sum).
        angle.Update(center, new Vector2(140, 60));
        angle.Update(center, new Vector2(160, 130));
        Assert.Equal(0f, angle.Update(center, start), 6);
        // A turn and a half clockwise on screen (y down: from right to below): positive, 3 pi.
        const int steps = 90;
        for (var i = 1; i <= steps; i++)
        {
            var a = 3f * MathF.PI * i / steps;
            angle.Update(center, center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * 50f);
        }
        Assert.Equal(3f * MathF.PI, angle.Angle, 4);
    }

    [Fact]
    public void RotateTurnsNothingWhenOnlyThePivotMovesOnScreen()
    {
        // The wheel zooms during a transform: the pivot moves on screen, the cursor doesn't.
        var angle = new View3DTransformAngle();
        angle.Begin(new Vector2(200, 100));
        var turned = angle.Update(new Vector2(100, 100), new Vector2(100, 200));
        Assert.Equal(MathF.PI / 2f, turned, 5);
        Assert.Equal(turned, angle.Update(new Vector2(120, 90), new Vector2(100, 200)));
        Assert.Equal(turned, angle.Update(new Vector2(120, 90), new Vector2(100, 200)));
        // Then the cursor's turn about where the pivot is now.
        Assert.Equal(turned + MathF.PI / 2f, angle.Update(new Vector2(120, 90), new Vector2(10, 70)), 4);
    }

    [Fact]
    public void RotateStartedOnThePivotBeginsFromItsFirstDirection()
    {
        var center = new Vector2(100, 100);
        var angle = new View3DTransformAngle();
        angle.Begin(center);
        Assert.Equal(0f, angle.Update(center, center));
        Assert.Equal(0f, angle.Update(center, new Vector2(150, 100)));
        Assert.Equal(MathF.PI / 2f, angle.Update(center, new Vector2(100, 150)), 5);
        // Over the pivot the angle holds.
        Assert.Equal(MathF.PI / 2f, angle.Update(center, center), 5);
    }

    [Fact]
    public void SpringRatioFlipsAcrossTheCentre()
    {
        Assert.Equal(2f, View3DTransformMath.SpringRatio(Vector2.Zero, new Vector2(10, 0), new Vector2(20, 0)), 4);
        Assert.Equal(0.5f, View3DTransformMath.SpringRatio(Vector2.Zero, new Vector2(10, 0), new Vector2(0, 5)), 4);
        Assert.Equal(-0.5f, View3DTransformMath.SpringRatio(Vector2.Zero, new Vector2(10, 0), new Vector2(-5, 0)), 4);
    }

    [Fact]
    public void SnapIsTheNearestIncrement()
    {
        Assert.Equal(0.3f, View3DTransformMath.Snap(0.26f, 0.1f), 5);
        Assert.Equal(-0.25f, View3DTransformMath.Snap(-0.26f, 0.05f), 5);
        Assert.Equal(45f, View3DTransformMath.Snap(43f, 5f), 5);
        Assert.Equal(0.123f, View3DTransformMath.Snap(0.123f, 0f), 5);
    }

    [Fact]
    public void TheAxesAreTheEnginesUnderBothSchemesAndThemeColours()
    {
        View3DControls.ApplyUnreal();
        Assert.Equal(Vector3.UnitX, View3DControls.Axis(0));
        Assert.Equal(Vector3.UnitY, View3DControls.Axis(1));
        Assert.Equal(Vector3.UnitZ, View3DControls.Axis(2));
        View3DControls.ApplyBlender();
        Assert.Equal(Vector3.UnitX, View3DControls.Axis(0));
        Assert.Equal(Vector3.UnitY, View3DControls.Axis(1));
        Assert.Equal(Vector3.UnitZ, View3DControls.Axis(2));
        // make_axis_color: halfway to the light grey, 10 darker. Blender's X: #FF3352 -> (0xFF + 0xDC) / 2 - 10.
        var x = View3DTransform.ConstraintColor(0);
        Assert.Equal((0xFF + 0xDC) / 2f / 255f - 10f / 255f, x.R, 3);
    }

    // ---- orientation: the view's axes or the selection's own (View3DTransformLock) ----

    // A frame turned a quarter about the engine's Z: its X is the engine's +Y, its Y the engine's -X.
    private static readonly Quaternion QuarterAboutZ = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);

    [Fact]
    public void GlobalLockIsTheViewsAxesWhateverTheFrame()
    {
        View3DControls.ApplyBlender();
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(QuarterAboutZ, local: false);
        Assert.False(lockAxes.IsLocal);
        for (var i = 0; i < 3; i++) Assert.Equal(View3DControls.Axis(i), lockAxes.Vector(i));
        lockAxes.Press(2);
        // Away from the front view (engine -Z): Z with -0.1 typed.
        Near(new Vector3(0, 0, -0.1f), lockAxes.TypedMove(-0.1f));
        Assert.Equal(" along Z", lockAxes.Text);
        Assert.Null(lockAxes.ScaleFrame);
    }

    // An unturned frame: Local's X / Y / Z are Global's, letter for letter (one lettering).
    [Fact]
    public void AnIdentityFrameLocksAsGlobalDoes()
    {
        foreach (var blender in new[] { false, true })
        {
            if (blender) View3DControls.ApplyBlender();
            else View3DControls.ApplyUnreal();
            var local = new View3DTransformLock();
            local.Begin(Quaternion.Identity, local: true);
            Assert.True(local.IsLocal);
            var global = new View3DTransformLock();
            global.Begin(Quaternion.Identity, local: false);
            Assert.False(global.IsLocal);
            for (var i = 0; i < 3; i++)
            {
                Near(global.Vector(i), local.Vector(i));
                Near(View3DControls.Axis(i), local.Vector(i));
                local.Set(i);
                global.Set(i);
                Near(global.TypedMove(0.1f), local.TypedMove(0.1f));
                var pivot = new Vector3(1, 2, 3);
                var p = new Vector3(2, 3, 5);
                Near((View3DTransformDelta.None(pivot) with { Rotation = global.Turn(90f) }).Apply(p),
                    (View3DTransformDelta.None(pivot) with { Rotation = local.Turn(90f) }).Apply(p));
                var stretched = i switch { 0 => new Vector3(2, 1, 1), 1 => new Vector3(1, 2, 1), _ => new Vector3(1, 1, 2) };
                Near((View3DTransformDelta.None(pivot) with { Scale = stretched, ScaleFrame = global.ScaleFrame }).Apply(p),
                    (View3DTransformDelta.None(pivot) with { Scale = stretched, ScaleFrame = local.ScaleFrame }).Apply(p));
            }
        }
    }

    [Fact]
    public void LocalLockMovesAlongTheFramesOwnAxis()
    {
        View3DControls.ApplyBlender();
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(QuarterAboutZ, local: true);
        Assert.True(lockAxes.IsLocal);
        Near(Vector3.UnitY, lockAxes.Vector(0));
        Near(-Vector3.UnitX, lockAxes.Vector(1));
        Near(Vector3.UnitZ, lockAxes.Vector(2));
        // Typed with nothing locked: along the frame's X; locked to Y: along its Y.
        Near(new Vector3(0, 0.25f, 0), lockAxes.TypedMove(0.25f));
        lockAxes.Press(1);
        Near(new Vector3(-0.1f, 0, 0), lockAxes.TypedMove(0.1f));
        Assert.Equal(" along Y (local)", lockAxes.Text);
    }

    [Fact]
    public void LocalLockTurnsAboutTheFramesOwnAxis()
    {
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(QuarterAboutZ, local: true);
        lockAxes.Press(0);
        // R X 90 (local): about the engine's +Y, the frame's X; a point on +X goes to -Z.
        var delta = View3DTransformDelta.None(new Vector3(1, 2, 3)) with { Rotation = lockAxes.Turn(90f) };
        Near(new Vector3(1, 2, 2), delta.Apply(new Vector3(2, 2, 3)));
        Near(new Vector3(1, 2, 3), delta.Apply(new Vector3(1, 2, 3)));
        // The same with Global: about the engine's +X, so +X stays put.
        lockAxes.LocalWanted = false;
        var global = View3DTransformDelta.None(new Vector3(1, 2, 3)) with { Rotation = lockAxes.Turn(90f) };
        Near(new Vector3(2, 2, 3), global.Apply(new Vector3(2, 2, 3)));
    }

    [Fact]
    public void TheOrientationSwitchesUnderALockedAxis()
    {
        View3DControls.ApplyBlender();
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(QuarterAboutZ, local: false);
        lockAxes.Press(0);
        Near(Vector3.UnitX, lockAxes.Vector(0));
        Assert.Equal(" along X", lockAxes.Text);
        // L during the transform: the lock stays on X, now the frame's.
        lockAxes.LocalWanted = true;
        Assert.Equal(0, lockAxes.Axis);
        Near(Vector3.UnitY, lockAxes.Vector(0));
        Near(new Vector3(0, 0.5f, 0), lockAxes.TypedMove(0.5f));
        Assert.Equal(" along X (local)", lockAxes.Text);
        // And back; the same key twice more frees it (the second press: the other orientation).
        lockAxes.LocalWanted = false;
        Near(new Vector3(0.5f, 0, 0), lockAxes.TypedMove(0.5f));
        lockAxes.Press(0);
        Assert.Equal(" along X (local)", lockAxes.Text);
        lockAxes.Press(0);
        Assert.Equal(-1, lockAxes.Axis);
        Assert.Equal("", lockAxes.Text);
    }

    [Fact]
    public void ATargetWithoutAFrameIsGlobalWhateverTheSetting()
    {
        View3DControls.ApplyBlender();
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(null, local: true);
        Assert.False(lockAxes.IsLocal);
        lockAxes.Set(1);
        Assert.Equal(Vector3.UnitY, lockAxes.Vector(1));
        Assert.Equal(" along Y", lockAxes.Text);
        Assert.Null(lockAxes.ScaleFrame);
    }

    [Fact]
    public void ALocalScaleIsAlongTheFramesAxis()
    {
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(QuarterAboutZ, local: true);
        lockAxes.Press(0);
        // S X 2 (local): doubles along the frame's X, the engine's Y, about the pivot.
        var delta = View3DTransformDelta.None(Vector3.Zero) with { Scale = new Vector3(2, 1, 1), ScaleFrame = lockAxes.ScaleFrame };
        Near(new Vector3(1, 2, 1), delta.Apply(new Vector3(1, 1, 1)));
        Near(Vector3.UnitY, delta.ScaleAxis(0));
    }

    // ---- numeric input ----

    [Fact]
    public void TypedNumberReplacesTheMouseValue()
    {
        var num = new View3DNumInput();
        Assert.False(num.HasInput);
        num.Type("0.25");
        Assert.True(num.HasInput);
        Assert.Equal(0.25f, num.Value);
        num.Unit = " m";
        Assert.Equal("[0.25|] = 0.25 m", num.Text());
    }

    [Fact]
    public void MinusFlipsTheSign()
    {
        var num = new View3DNumInput();
        num.Type("4-");
        Assert.Equal(-4f, num.Value);
        Assert.StartsWith("[-4|]", num.Text());
        num.Type("-");
        Assert.Equal(4f, num.Value);
    }

    [Fact]
    public void BackspaceDeletesThenGoesBackToTheMouse()
    {
        var num = new View3DNumInput();
        num.Type("-12");
        num.Handle(View3DNumInput.Key.Backspace);
        Assert.Equal(-1f, num.Value);
        num.Handle(View3DNumInput.Key.Backspace);       // the digits gone, the sign left
        Assert.True(num.HasInput);
        num.Handle(View3DNumInput.Key.Backspace);       // nothing left: the mouse's value again
        Assert.False(num.HasInput);
    }

    [Fact]
    public void InvalidTextKeepsTheLastValue()
    {
        var num = new View3DNumInput();
        num.Type("1.");
        num.Type(".");
        Assert.Equal(1f, num.Value);
        Assert.Contains("Invalid", num.Text());
    }

    [Fact]
    public void SetValueIsAsTyped()
    {
        var num = new View3DNumInput();
        num.SetValue(-0.2f);
        Assert.Equal(-0.2f, num.Value);
        Assert.StartsWith("[-0.2|]", num.Text());
    }

    // ---- the mesh's side ----

    private const string Cube = """
        version 1
        vertices {
            v -0.5 0 -0.5
            v 0.5 0 -0.5
            v 0.5 0 0.5
            v -0.5 0 0.5
            v -0.5 1 -0.5
            v 0.5 1 -0.5
            v 0.5 1 0.5
            v -0.5 1 0.5
        }
        faces {
            f 0 1 2 3
            f 4 7 6 5
            f 0 4 5 1
            f 1 5 6 2
            f 2 6 7 3
            f 3 7 4 0
        }

        """;

    private static MeshFile CubeMesh() => MeshFile.Parse(Cube.Replace("\r\n", "\n"), "cube.mesh");

    [Fact]
    public void PositionsRoundToATenthOfAMillimetre()
    {
        Assert.Equal(0.1235f, MeshFile.RoundPosition(0.123456f));
        Assert.Equal(-0.2f, MeshFile.RoundPosition(-0.20000003f));
        Assert.Equal(0f, MeshFile.RoundPosition(-0.00001f));
        Assert.False(float.IsNegative(MeshFile.RoundPosition(-0.00001f)));
    }

    // What lies on the border between two steps goes where the double says, not where its cast lands.
    [Fact]
    public void ADoubleIsRoundedAsItIs()
    {
        Assert.Equal((0.0004f, 0.0003f), (MeshFile.RoundPosition(0.00035), MeshFile.RoundPosition((float)0.00035)));
        Assert.Equal((-0.9993f, -0.9992f), (MeshFile.RoundPosition(-0.99925), MeshFile.RoundPosition((float)-0.99925)));
        Assert.Equal((0.003f, 0.002f), (MeshFile.RoundTone(0.0025), MeshFile.RoundTone((float)0.0025)));
        Assert.Equal((1f, 0f, MeshFile.DefaultTone), (MeshFile.RoundTone(1.5), MeshFile.RoundTone(-0.2), MeshFile.RoundTone(double.NaN)));
        Assert.False(float.IsNegative(MeshFile.RoundPosition(-0.00001)));
    }

    [Fact]
    public void CommittedPositionsWriteOnlyThemselves()
    {
        var mesh = CubeMesh();
        var before = mesh.Write();
        var positions = mesh.Vertices.ToArray();
        var delta = View3DTransformDelta.None(new Vector3(0, 1, 0)) with { Translation = new Vector3(0, 0.2f, 0) };
        foreach (var v in (int[])[4, 5, 6, 7])
        {
            var p = delta.Apply(positions[v]);
            positions[v] = new Vector3(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
        }
        var moved = mesh.WithVertices(positions);
        var after = moved.Write();
        var a = before.Split('\n');
        var b = after.Split('\n');
        Assert.Equal(a.Length, b.Length);
        var changed = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).Select(i => b[i].Trim()).ToArray();
        Assert.Equal(["v -0.5 1.2 -0.5", "v 0.5 1.2 -0.5", "v 0.5 1.2 0.5", "v -0.5 1.2 0.5"], changed);
        // The faces are the same objects (never changed in place).
        Assert.Same(mesh.Groups, moved.Groups);
    }

    [Fact]
    public void TopologyWithPositionsKeepsTheSelection()
    {
        var topology = MeshTopology.Build(CubeMesh());
        var selection = new MeshSelection(topology);
        selection.Apply(MeshElementKind.Vertex, [4, 5], MeshSelectOp.Set);
        var positions = (Vector3[])topology.Positions.Clone();
        positions[4] += Vector3.UnitY;
        var moved = topology.WithPositions(positions);
        Assert.True(topology.SameShape(moved));
        selection.Bind(moved);
        Assert.True(selection.IsVertexSelected(4));
        Assert.True(selection.IsVertexSelected(5));
        Assert.Equal(1, selection.EdgeCount);
        Near(new Vector3(-0.5f, 2, -0.5f), selection.Topology.Positions[4]);
    }

    // ---- proportional editing ----

    [Fact]
    public void ProportionalWeightIsSmoothFromOneToZero()
    {
        var delta = View3DTransformDelta.None(Vector3.Zero) with { ProportionalSize = 2f };
        Assert.Equal(1f, delta.Weight(0f), 5);
        Assert.Equal(0.5f, delta.Weight(1f), 5);            // t = 0.5: 3/4 - 1/4
        Assert.Equal(0.15625f, delta.Weight(1.5f), 5);      // t = 0.25
        Assert.Equal(0f, delta.Weight(2f));
        Assert.Equal(0f, delta.Weight(5f));
        Assert.Equal(0f, (delta with { ProportionalSize = 0f }).Weight(0f));   // off
    }

    [Fact]
    public void PartialDeltaTakesItsShareOfMoveTurnAndScale()
    {
        var pivot = new Vector3(1, 0, 0);
        var move = View3DTransformDelta.None(pivot) with { Translation = new Vector3(0, 2, 0) };
        Near(new Vector3(3, 0.5f, 0), move.Apply(new Vector3(3, 0, 0), 0.25f));
        Near(new Vector3(3, 2, 0), move.Apply(new Vector3(3, 0, 0), 1f));
        Near(new Vector3(3, 0, 0), move.Apply(new Vector3(3, 0, 0), 0f));
        // A quarter turn about Y, half of it: 45 degrees.
        var turn = View3DTransformDelta.None(pivot) with { Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f) };
        var half = turn.Apply(new Vector3(2, 0, 0), 0.5f);
        Near(pivot + Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 4f)), half);
        // Scale 3 at half: 2.
        var scale = View3DTransformDelta.None(pivot) with { Scale = new Vector3(3f) };
        Near(new Vector3(3, 0, 0), scale.Apply(new Vector3(2, 0, 0), 0.5f));
    }

    [Fact]
    public void NearestMovedIsTheStraightDistanceToTheClosestSelected()
    {
        var positions = new[] { new Vector3(0, 0, 0), new Vector3(5, 0, 0), new Vector3(1, 1, 0), new Vector3(4, 0, 3), new Vector3(-2, 0, 0), new Vector3(9, 9, 9) };
        var skip = new[] { true, true, false, false, false, true };
        var nearest = View3DTransformMath.NearestMoved(positions, [0, 1], skip);
        Assert.True(float.IsPositiveInfinity(nearest[0]));
        Assert.True(float.IsPositiveInfinity(nearest[5]));          // hidden
        Assert.Equal(MathF.Sqrt(2f), nearest[2], 5);
        Assert.Equal(MathF.Sqrt(10f), nearest[3], 5);              // to (5,0,0)
        Assert.Equal(2f, nearest[4], 5);
        // Against brute force on a cloud.
        var random = new Random(7);
        var cloud = Enumerable.Range(0, 400).Select(_ => new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()) * 4f).ToArray();
        var moved = Enumerable.Range(0, 400).Where(i => i % 7 == 0).ToArray();
        var fixedOnes = Enumerable.Range(0, 400).Select(i => i % 7 == 0).ToArray();
        var swept = View3DTransformMath.NearestMoved(cloud, moved, fixedOnes);
        for (var v = 0; v < cloud.Length; v++)
        {
            if (fixedOnes[v]) continue;
            var brute = moved.Min(m => Vector3.Distance(cloud[m], cloud[v]));
            Assert.Equal(brute, swept[v], 4);
        }
    }
}
