//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The named views (numpad 1/3/7, Ctrl for the opposite side) are Blender's, mapped to our Y-up
//  space (Blender's Z up is our +Y, its +Y forward our -Z): projected the way the 3D view draws
//  them (MeshWorkspaceProjection, the workspace's Y down), each world axis points where Blender
//  shows it. Also Auto Perspective: a named view turns orthographic and any orbit away from it,
//  a drag's or a script's, turns perspective again.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DOrientationTests
{
    private const float Step = 0.1f;

    // Where a world axis points on screen from the orbit's target: x right, y up.
    private static Vector2 OnScreen(OrbitView orbit, Vector3 axis)
    {
        orbit.UpdateCamera();
        var toWorkspace = MeshWorkspaceProjection.ToWorkspace(orbit.Camera, new Rect(-1, -1, 2, 2), orbit.OrthographicHeight);
        Vector2 Project(Vector3 p)
        {
            var clip = Vector4.Transform(new Vector4(p, 1), toWorkspace);
            return new Vector2(clip.X / clip.W, -clip.Y / clip.W);
        }
        var d = Project(orbit.Target + axis * Step) - Project(orbit.Target);
        return d.Length() < 1e-4f ? Vector2.Zero : Vector2.Normalize(d);
    }

    private static OrbitView Named(string name)
    {
        View3DControls.ApplyBlender();
        var orbit = new OrbitView { Distance = 3, Target = new Vector3(0.3f, 0.2f, -0.1f) };
        orbit.SetPerspective(true);
        Assert.True(orbit.SetNamedView(name));
        return orbit;
    }

    private static void AssertPoints(OrbitView orbit, Vector3 axis, Vector2 expected)
    {
        var actual = OnScreen(orbit, axis);
        Assert.True(Vector2.Distance(actual, expected) < 1e-3f, $"{axis} points {actual}, expected {expected}");
    }

    private static readonly Vector2 Right = new(1, 0), Left = new(-1, 0), Up = new(0, 1), Down = new(0, -1);

    [Fact]
    public void FrontLooksAlongMinusZWithXRight()
    {
        var orbit = Named("front");
        Assert.False(orbit.Perspective);
        AssertPoints(orbit, Vector3.UnitX, Right);
        AssertPoints(orbit, Vector3.UnitY, Up);
        AssertPoints(orbit, Vector3.UnitZ, Vector2.Zero);
    }

    [Fact]
    public void BackHasXLeft()
    {
        var orbit = Named("back");
        AssertPoints(orbit, Vector3.UnitX, Left);
        AssertPoints(orbit, Vector3.UnitY, Up);
    }

    [Fact]
    public void RightHasMinusZRight()
    {
        var orbit = Named("right");
        AssertPoints(orbit, -Vector3.UnitZ, Right);
        AssertPoints(orbit, Vector3.UnitY, Up);
        AssertPoints(orbit, Vector3.UnitX, Vector2.Zero);
    }

    [Fact]
    public void LeftHasZRight()
    {
        var orbit = Named("left");
        AssertPoints(orbit, Vector3.UnitZ, Right);
        AssertPoints(orbit, Vector3.UnitY, Up);
    }

    [Fact]
    public void TopHasXRightAndMinusZUp()
    {
        var orbit = Named("top");
        AssertPoints(orbit, Vector3.UnitX, Right);
        AssertPoints(orbit, -Vector3.UnitZ, Up);
        AssertPoints(orbit, Vector3.UnitY, Vector2.Zero);
    }

    [Fact]
    public void BottomHasXRightAndZUp()
    {
        var orbit = Named("bottom");
        AssertPoints(orbit, Vector3.UnitX, Right);
        AssertPoints(orbit, Vector3.UnitZ, Up);
    }

    [Fact]
    public void NearVerticalOrbitMatchesTheAxisViewWithoutFlipping()
    {
        foreach (var degrees in new[] { 80f, 89.9f, 90f })
        {
            var orbit = Named("front");
            orbit.SetPerspective(true);
            orbit.OrbitTo(0, degrees * MathF.PI / 180);
            AssertPoints(orbit, Vector3.UnitX, Right);
            AssertPoints(orbit, -Vector3.UnitZ, Up);
            orbit.OrbitTo(0, -degrees * MathF.PI / 180);
            AssertPoints(orbit, Vector3.UnitX, Right);
            AssertPoints(orbit, Vector3.UnitZ, Up);
        }
    }

    [Fact]
    public void AnOrbitLeavesAnAutoPerspectiveView()
    {
        var orbit = Named("top");
        Assert.False(orbit.Perspective);
        orbit.OrbitTo(orbit.Yaw, orbit.Pitch);
        Assert.False(orbit.Perspective);
        orbit.OrbitTo(0.5f, 0.4f);
        Assert.True(orbit.Perspective);
    }

    [Fact]
    public void AnOrbitKeepsOrthographicChosenByHand()
    {
        var orbit = Named("front");
        orbit.SetPerspective(false);
        orbit.OrbitTo(0.5f, 0.4f);
        Assert.False(orbit.Perspective);
    }
}
