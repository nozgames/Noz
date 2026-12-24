//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The transform's Normal orientation (View3D.Transform.cs "orientation", MeshNormalFrame): the
//  frame of a face, an edge and a vertex selection (Y the normal), a face moved with G Y along its
//  normal on a slanted face, the axis key pressed twice switching the lock to the other
//  orientation, the fallbacks, plane locks (Shift+axis) and Global's axes nested in a turned
//  placement.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshNormalFrameTests
{
    private const float Epsilon = 1e-4f;

    private static void Near(Vector3 expected, Vector3 actual, float epsilon = Epsilon) =>
        Assert.True(Vector3.Distance(expected, actual) <= epsilon, $"expected {expected}, got {actual}");

    private static Vector3 Axis(Quaternion q, int i) =>
        Vector3.Transform(i == 0 ? Vector3.UnitX : i == 1 ? Vector3.UnitY : Vector3.UnitZ, q);

    // A roof: two slanted faces meeting at a ridge along X at y = 1. Face 0 slopes down toward -Z
    // (normal (0, 1, -1) / sqrt 2), face 1 toward +Z (normal (0, 1, 1) / sqrt 2).
    private const string Roof = """
        version 1
        vertices {
            v -1 0 -1
            v 1 0 -1
            v 1 1 0
            v -1 1 0
            v 1 0 1
            v -1 0 1
        }
        faces {
            f 0 3 2 1
            f 3 5 4 2
        }

        """;

    // A box (the floor and the roof of a cube): opposite faces whose normals cancel.
    private const string Slab = """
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
        }

        """;

    private static readonly Vector3 SlopeMinusZ = Vector3.Normalize(new Vector3(0, 1, -1));

    private static MeshSelection Select(string text, MeshSelectModes mode, MeshElementKind kind, params int[] indices)
    {
        var topology = MeshTopology.Build(MeshFile.Parse(text.Replace("\r\n", "\n"), "test.mesh"));
        var selection = new MeshSelection(topology);
        selection.SetModes(mode);
        selection.Apply(kind, indices, MeshSelectOp.Set, lastActive: true);
        return selection;
    }

    private static void RightHanded(Quaternion q)
    {
        Near(Vector3.Cross(Axis(q, 0), Axis(q, 1)), Axis(q, 2));
        Assert.Equal(0f, Vector3.Dot(Axis(q, 0), Axis(q, 1)), 4);
    }

    // ---- the frames ----

    [Fact]
    public void AFacesYIsItsNormalAndXItsLongestEdge()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0));
        Assert.NotNull(frame);
        var q = frame!.Value.Rotation;
        Near(SlopeMinusZ, Axis(q, 1));
        // The longest edge runs along the ridge (2 m against the slope's 1.41 m).
        Assert.Equal(1f, MathF.Abs(Vector3.Dot(Axis(q, 0), Vector3.UnitX)), 4);
        RightHanded(q);
        // The origin is the face's vertices' median.
        Near(new Vector3(0, 0.5f, -0.5f), frame.Value.Origin);
    }

    [Fact]
    public void FacesAverageTheirNormalsByArea()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0, 1));
        Near(Vector3.UnitY, Axis(frame!.Value.Rotation, 1));
        RightHanded(frame.Value.Rotation);
    }

    [Fact]
    public void AnEdgesYIsItsFacesAverageAndXRunsAlongIt()
    {
        var selection = Select(Roof, MeshSelectModes.Edge, MeshElementKind.Edge);
        var ridge = selection.Topology.FindEdge(3, 2);
        selection.Apply(MeshElementKind.Edge, [ridge], MeshSelectOp.Set, lastActive: true);
        Assert.Equal(0, selection.FaceCount);
        var frame = MeshNormalFrame.Of(selection);
        var q = frame!.Value.Rotation;
        Near(Vector3.UnitY, Axis(q, 1));
        Assert.Equal(1f, MathF.Abs(Vector3.Dot(Axis(q, 0), Vector3.UnitX)), 4);
        RightHanded(q);
        // An edge on one face only: that face's normal.
        var eave = selection.Topology.FindEdge(0, 1);
        selection.Apply(MeshElementKind.Edge, [eave], MeshSelectOp.Set, lastActive: true);
        Near(SlopeMinusZ, Axis(MeshNormalFrame.Of(selection)!.Value.Rotation, 1));
    }

    [Fact]
    public void AVertexsYIsTheAverageOfTheFacesRoundIt()
    {
        var ridge = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Vertex, MeshElementKind.Vertex, 2));
        Near(Vector3.UnitY, Axis(ridge!.Value.Rotation, 1));
        RightHanded(ridge.Value.Rotation);
        Near(new Vector3(1, 1, 0), ridge.Value.Origin);
        var eave = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Vertex, MeshElementKind.Vertex, 0));
        Near(SlopeMinusZ, Axis(eave!.Value.Rotation, 1));
    }

    [Fact]
    public void OppositeFacesHaveNoNormalFrame()
    {
        Assert.Null(MeshNormalFrame.Of(Select(Slab, MeshSelectModes.Face, MeshElementKind.Face, 0, 1)));
        // Nearly opposite (two sides of a plank, slightly unlike): still none, not what is left over.
        var plank = Select(Slab.Replace("v 0.5 1 0.5", "v 0.5 1.05 0.5"), MeshSelectModes.Face, MeshElementKind.Face, 0, 1);
        Assert.Null(MeshNormalFrame.Of(plank));
        // One of them alone has one; nothing selected has none.
        Near(-Vector3.UnitY, Axis(MeshNormalFrame.Of(Select(Slab, MeshSelectModes.Face, MeshElementKind.Face, 0))!.Value.Rotation, 1));
        Assert.Null(MeshNormalFrame.Of(Select(Slab, MeshSelectModes.Face, MeshElementKind.Face)));
    }

    [Fact]
    public void AnEdgeAlongTheNormalLeavesXInThePlane()
    {
        var q = MeshNormalFrame.Frame(Vector3.UnitY, Vector3.UnitY);
        Near(Vector3.UnitY, Axis(q, 1));
        Assert.Equal(0f, Vector3.Dot(Axis(q, 0), Vector3.UnitY), 4);
        RightHanded(q);
    }

    // ---- moving along it ----

    // Normal on, a slanted face, G Y 0.25: every vertex of the face goes 0.25 m along the face's
    // normal (the face keeps its slope, its plane 0.25 m out), whatever the engine's axes.
    [Fact]
    public void GYMovesASlantedFaceAlongItsNormal()
    {
        View3DControls.ApplyBlender();
        var selection = Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0);
        var frame = MeshNormalFrame.Of(selection)!.Value;
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Normal, frame.Rotation, hasNormals: true);
        Assert.Equal(View3DOrientation.Normal, lockAxes.Chosen);
        lockAxes.Press(1);
        Assert.Equal(" along Y (normal)", lockAxes.Text);
        var delta = View3DTransformDelta.None(frame.Origin) with { Translation = lockAxes.TypedMove(0.25f) };
        var positions = selection.Topology.Positions;
        var moved = (Vector3[])positions.Clone();
        foreach (var v in selection.SelectedVertices()) moved[v] = delta.Apply(positions[v]);
        foreach (var v in selection.SelectedVertices()) Near(positions[v] + SlopeMinusZ * 0.25f, moved[v]);
        Near(SlopeMinusZ, Vector3.Normalize(MeshNormals.Newell(moved, selection.Topology.FaceVertices[0])));
        // The other face's own vertices stay.
        Near(positions[4], moved[4]);
        // R and S about Y turn about and stretch along the normal too.
        Near(SlopeMinusZ, lockAxes.Vector(1));
        var stretch = View3DTransformDelta.None(frame.Origin) with { Scale = lockAxes.Stretch(2f), ScaleFrame = lockAxes.ScaleFrame };
        Near(frame.Origin + SlopeMinusZ * 0.2f, stretch.Apply(frame.Origin + SlopeMinusZ * 0.1f));
        Near(frame.Origin + Vector3.UnitX * 0.1f, stretch.Apply(frame.Origin + Vector3.UnitX * 0.1f));
    }

    // A cursor drag with Y locked in Normal (Blender's axis projection on the normal): the move is
    // along the normal only.
    [Fact]
    public void ALockedDragStaysOnTheNormal()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0))!.Value;
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Normal, frame.Rotation, hasNormals: true);
        lockAxes.Press(1);
        var eye = new Vector3(3, 2, -4);
        var view = new View3DTransformView(Matrix4x4.CreateLookAt(eye, frame.Origin, Vector3.UnitY) *
            Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, 800f / 600f, 0.1f, 100f), new Vector2(800, 600), eye, eye - frame.Origin, true);
        var axis = lockAxes.Vector(1);
        var moved = View3DTransformMath.AxisProjection(view, frame.Origin, axis, new Vector3(0.1f, 0.3f, 0.05f));
        Assert.True(moved.Length() > 1e-3f);
        Near(axis * Vector3.Dot(moved, axis), moved);
    }

    // ---- the double press ----

    [Fact]
    public void TwiceSwitchesNormalToGlobalAndThriceFrees()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0))!.Value;
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Normal, frame.Rotation, hasNormals: true);
        lockAxes.Press(1);
        Assert.Equal(View3DOrientation.Normal, lockAxes.InForce);
        Near(SlopeMinusZ, lockAxes.Vector(1));
        lockAxes.Press(1);
        Assert.Equal(View3DOrientation.Global, lockAxes.InForce);
        Near(Vector3.UnitY, lockAxes.Vector(1));
        Assert.Equal(" along Y", lockAxes.Text);
        lockAxes.Press(1);
        Assert.Equal(-1, lockAxes.Axis);
        Assert.Equal(View3DOrientation.Normal, lockAxes.InForce);
    }

    // Global chosen in the edit modes: G Y Y is along the normal without changing the setting.
    [Fact]
    public void TwiceFromGlobalIsTheNormal()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0))!.Value;
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Global, frame.Rotation, hasNormals: true);
        lockAxes.Press(1);
        Near(Vector3.UnitY, lockAxes.Vector(1));
        lockAxes.Press(1);
        Assert.True(lockAxes.IsNormal);
        Near(SlopeMinusZ * 0.1f, lockAxes.TypedMove(0.1f));
        Assert.Equal(" along Y (normal)", lockAxes.Text);
        Assert.Equal(View3DOrientation.Global, lockAxes.Wanted);
        // Another axis starts again in the chosen orientation.
        lockAxes.Press(0);
        Assert.Equal(View3DOrientation.Global, lockAxes.InForce);
        lockAxes.Press(0);
        lockAxes.Press(0);
        Assert.Equal(-1, lockAxes.Axis);
    }

    // Global with nothing else here (no frames at all): the second press frees, as ever.
    [Fact]
    public void TwiceFreesWhereThereIsNoOtherOrientation()
    {
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(null, View3DOrientation.Normal);
        Assert.Equal(View3DOrientation.Global, lockAxes.Chosen);
        lockAxes.Press(2);
        Assert.Equal(2, lockAxes.Axis);
        lockAxes.Press(2);
        Assert.Equal(-1, lockAxes.Axis);
    }

    // ---- fallbacks ----

    [Fact]
    public void NormalWithoutNormalsIsTheModesLocal()
    {
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(turned, View3DOrientation.Normal);
        Assert.Equal(View3DOrientation.Local, lockAxes.Chosen);
        lockAxes.Press(0);
        Near(Vector3.UnitY, lockAxes.Vector(0));
        Assert.Equal(" along X (local)", lockAxes.Text);
        Assert.Equal("", lockAxes.Note);
    }

    [Fact]
    public void ADegenerateNormalIsGlobalAndSaysSo()
    {
        var selection = Select(Slab, MeshSelectModes.Face, MeshElementKind.Face, 0, 1);
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Normal, MeshNormalFrame.Of(selection)?.Rotation, hasNormals: true);
        Assert.Equal(View3DOrientation.Global, lockAxes.Chosen);
        Assert.True(lockAxes.NormalDegenerate);
        Assert.Contains("normal: none", lockAxes.Note);
        lockAxes.Press(1);
        Near(Vector3.UnitY, lockAxes.Vector(1));
    }

    // ---- plane locks ----

    [Fact]
    public void APlaneLockMovesAcrossTheLockedAxis()
    {
        var frame = MeshNormalFrame.Of(Select(Roof, MeshSelectModes.Face, MeshElementKind.Face, 0))!.Value;
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Normal, frame.Rotation, hasNormals: true);
        lockAxes.Press(1, plane: true);
        Assert.Equal(" locking Y (normal)", lockAxes.Text);
        // Typed: along the plane's first axis (X); S: both of its axes.
        Near(lockAxes.Vector(0) * 0.3f, lockAxes.TypedMove(0.3f));
        Assert.Equal(new Vector3(2, 1, 2), lockAxes.Stretch(2));
        // A drag slides into the face's plane and stays under the cursor (an orthographic view).
        var eye = frame.Origin + new Vector3(2, 3, -5);
        var view = new View3DTransformView(Matrix4x4.CreateLookAt(eye, frame.Origin, Vector3.UnitY) *
            Matrix4x4.CreateOrthographic(8f, 6f, 0.1f, 100f), new Vector2(800, 600), eye, eye - frame.Origin, false);
        view.Project(frame.Origin, out var c);
        var input = view.AtDepth(c + new Vector2(30, -20), frame.Origin) - frame.Origin;
        var onPlane = View3DTransformMath.PlaneProjection(view, frame.Origin, lockAxes.Vector(1), input);
        Assert.Equal(0f, Vector3.Dot(onPlane, lockAxes.Vector(1)), 4);
        view.Project(frame.Origin + onPlane, out var p);
        Assert.True(Vector2.Distance(p, c + new Vector2(30, -20)) < 0.5f, $"projected {p}");
        // Shift+Y again: the other orientation's plane; a plain Y after it locks the axis.
        lockAxes.Press(1, plane: true);
        Assert.Equal(" locking Y", lockAxes.Text);
        lockAxes.Press(1);
        Assert.Equal(" along Y (normal)", lockAxes.Text);
    }

    // ---- Global nested in a turned placement ----

    [Fact]
    public void GlobalIsTheWorldsAxesInATurnedPlacement()
    {
        // The mesh placed turned a quarter about Y (its +X along the world's -Z): the world's X is
        // the mesh's +Z (View3D.GlobalAxes: the placement's turn undone).
        var placed = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var lockAxes = new View3DTransformLock();
        lockAxes.Begin(Quaternion.Identity, View3DOrientation.Global, global: Quaternion.Inverse(placed));
        lockAxes.Press(0);
        var x = lockAxes.Vector(0);
        Near(Vector3.UnitZ, x);
        Near(Vector3.UnitX, Vector3.Transform(x, placed));
        // Local is the mesh's own.
        lockAxes.Wanted = View3DOrientation.Local;
        Near(Vector3.UnitX, lockAxes.Vector(0));
        // A free move's axes are Global's.
        Near(x, lockAxes.GlobalVector(0));
    }

    [Fact]
    public void TheOrientationsCycleAndParse()
    {
        Assert.Equal(View3DOrientation.Local, View3D.Next(View3DOrientation.Global));
        Assert.Equal(View3DOrientation.Normal, View3D.Next(View3DOrientation.Local));
        Assert.Equal(View3DOrientation.Global, View3D.Next(View3DOrientation.Normal));
        foreach (var o in new[] { View3DOrientation.Global, View3DOrientation.Local, View3DOrientation.Normal })
        {
            Assert.True(View3D.TryParseOrientation(View3D.OrientationName(o), out var back));
            Assert.Equal(o, back);
        }
        Assert.False(View3D.TryParseOrientation("sideways", out _));
    }
}
