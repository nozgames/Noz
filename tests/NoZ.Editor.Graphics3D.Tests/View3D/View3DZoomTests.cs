//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's zoom is Blender's: the eye dollies toward or away from the target and the lens
//  never changes (OrbitView.Dolly). It used to scale the workspace, so after Frame Selected close
//  to a face a zoom out shrank the document's rectangle and showed far more than the lens sees, a
//  fish-eye. Framed on a point or a tiny box, zoomed out and in any number of steps, the field
//  of view stays, the distance stays finite inside its limits, the clip planes stay sane, and the
//  target never moves (no Zoom to Mouse Position): what was framed stays in the centre. Frame
//  Selected is tight (Blender's): a selection fills the view by its own size, a point frames at
//  MinDistance, and the near plane is always in front of what was framed.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DZoomTests
{
    private const float Lens = MathF.PI / 4f;

    // Where a point lands in the view (the document's rectangle at -1..1, y up).
    private static Vector2 OnScreen(OrbitView orbit, Vector3 p)
    {
        orbit.UpdateCamera();
        var toWorkspace = MeshWorkspaceProjection.ToWorkspace(orbit.Camera, new Rect(-1, -1, 2, 2), orbit.OrthographicHeight);
        var clip = Vector4.Transform(new Vector4(p, 1), toWorkspace);
        return new Vector2(clip.X / clip.W, -clip.Y / clip.W);
    }

    private static void AssertSane(OrbitView orbit)
    {
        orbit.UpdateCamera();
        var camera = orbit.Camera;
        Assert.Equal(Lens, camera.FieldOfView);
        Assert.True(float.IsFinite(orbit.Distance), $"distance {orbit.Distance}");
        Assert.InRange(orbit.Distance, orbit.MinDistance, orbit.MaxDistance);
        Assert.True(float.IsFinite(orbit.Eye.X) && float.IsFinite(orbit.Eye.Y) && float.IsFinite(orbit.Eye.Z));
        Assert.True(camera.NearClip > 0f);
        // The target is never nearer than twice the near plane, and the whole is inside the far one.
        Assert.True(camera.NearClip * 2f <= orbit.Distance + 1e-6f, $"near {camera.NearClip} distance {orbit.Distance}");
        Assert.True(float.IsFinite(camera.FarClip));
        Assert.True(camera.FarClip >= Vector3.Distance(orbit.Eye, orbit.Center) + orbit.Radius,
            $"far {camera.FarClip} misses the whole at {Vector3.Distance(orbit.Eye, orbit.Center) + orbit.Radius}");
    }

    // As View3D.FrameSelected frames a selection inside a whole: the whole framed (its radius
    // and centre for the clip planes), then the selection tightly (OrbitView.FrameSelection).
    private static OrbitView FramedOnSelection(Vector3 min, Vector3 max, Vector2? viewSize = null)
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = viewSize ?? new Vector2(1f, 1f) };
        orbit.Frame(new Vector3(-0.4f, 0f, -0.3f), new Vector3(0.4f, 1.7f, 0.3f));
        orbit.FrameSelection(min, max);
        return orbit;
    }

    // How much of the view's height a box covers (its projected corners, the view -1..1).
    private static float ShareOfHeight(OrbitView orbit, Vector3 min, Vector3 max)
    {
        var low = float.MaxValue;
        var high = float.MinValue;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
            var y = OnScreen(orbit, corner).Y;
            low = MathF.Min(low, y);
            high = MathF.Max(high, y);
        }
        return (high - low) * 0.5f;
    }

    // Blender's View Selected: a selection fills the view by its own size, not the whole's. A
    // 1 cm face on a 1.7 m whole fills as much of the view as a 50 cm one, both centred.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASmallFaceFillsTheViewAsABigOneDoes(bool perspective)
    {
        // Flat faces (zero height in Z), seen square on.
        var small = (Min: new Vector3(0.20f, 1.30f, 0.1f), Max: new Vector3(0.21f, 1.31f, 0.1f));
        var big = (Min: new Vector3(-0.25f, 0.6f, 0.1f), Max: new Vector3(0.25f, 1.1f, 0.1f));
        var shares = new float[2];
        var i = 0;
        foreach (var face in new[] { small, big })
        {
            var orbit = FramedOnSelection(face.Min, face.Max, new Vector2(1280, 720));
            orbit.OrbitTo(0f, 0f);
            orbit.SetPerspective(perspective);
            AssertSane(orbit);
            var centre = OnScreen(orbit, (face.Min + face.Max) * 0.5f);
            Assert.Equal(0f, centre.X, 4);
            Assert.Equal(0f, centre.Y, 4);
            shares[i++] = ShareOfHeight(orbit, face.Min, face.Max);
        }
        // Each fills most of the view (its side over FrameMargin's sphere: about half the height).
        Assert.InRange(shares[0], 0.35f, 0.75f);
        Assert.Equal(shares[1], shares[0], 2);
        // The small one up close: well under a tenth of the whole's frame distance.
        var close = FramedOnSelection(small.Min, small.Max, new Vector2(1280, 720));
        var whole = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(1280, 720) };
        whole.Frame(new Vector3(-0.4f, 0f, -0.3f), new Vector3(0.4f, 1.7f, 0.3f));
        Assert.True(close.Distance < whole.Distance * 0.05f, $"framed at {close.Distance}, the whole at {whole.Distance}");
    }

    // One vertex (or a zero-length edge): framed at the nearest a dolly goes, MinDistance, the
    // same for a small mesh or a big level; the near plane in front of it, and zooming out works.
    [Fact]
    public void AVertexFramesAtTheMinimumDistanceWithoutClipping()
    {
        var p = new Vector3(0.12f, 1.4f, 0.05f);
        foreach (var scale in new[] { 1f, 40f })
        {
            var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(1280, 720) };
            orbit.Frame(new Vector3(-0.4f, 0f, -0.3f) * scale, new Vector3(0.4f, 1.7f, 0.3f) * scale);
            orbit.FrameSelection(p, p);
            Assert.Equal(p, orbit.Target);
            Assert.Equal(orbit.MinDistance, orbit.Distance, 6);
            Assert.InRange(orbit.Distance, 0.005f, 0.05f);
            AssertSane(orbit);
            // What a point frames as (MinFrameHalfSize round it) is past the near plane.
            orbit.UpdateCamera();
            var frameRadius = OrbitView.MinFrameHalfSize * OrbitView.FrameMargin;
            Assert.True(orbit.Camera.NearClip < orbit.Distance - frameRadius, $"near {orbit.Camera.NearClip}, framed box from {orbit.Distance - frameRadius}");
            // Zooming in stops there; out and back again works.
            orbit.Dolly(OrbitView.WheelFactor(3));
            Assert.Equal(orbit.MinDistance, orbit.Distance, 6);
            for (var i = 0; i < 60; i++)
            {
                orbit.Dolly(OrbitView.WheelFactor(-1));
                AssertSane(orbit);
            }
            Assert.True(orbit.Distance > 1f, $"zoomed out to {orbit.Distance}");
            for (var i = 0; i < 60; i++) orbit.Dolly(OrbitView.WheelFactor(1));
            AssertSane(orbit);
            Assert.Equal(p, orbit.Target);
        }
        // A zero-length edge and a sliver frame the same as the point.
        var edge = FramedOnSelection(p, p, new Vector2(1280, 720));
        var sliver = FramedOnSelection(p, p + new Vector3(0.001f, 0, 0), new Vector2(1280, 720));
        Assert.Equal(edge.Distance, sliver.Distance, 6);
    }

    // Wherever Frame Selected puts the eye, the near plane is in front of everything it framed.
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0.002f, 0.001f, 0f)]
    [InlineData(0.013f, 0f, 0.004f)]
    [InlineData(0.1f, 0.05f, 0.02f)]
    [InlineData(0.8f, 1.7f, 0.6f)]
    public void TheNearPlaneIsInFrontOfTheFramedBox(float x, float y, float z)
    {
        var min = new Vector3(-0.2f, 1.1f, 0.1f);
        var max = min + new Vector3(x, y, z);
        foreach (var size in new[] { new Vector2(1280, 720), new Vector2(500, 900) })
            foreach (var yaw in new[] { 0f, 0.7f, 2.4f })
            {
                var orbit = FramedOnSelection(min, max, size);
                orbit.OrbitTo(yaw, 0.3f);
                orbit.UpdateCamera();
                AssertSane(orbit);
                for (var i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
                    var depth = Vector3.Dot(corner - orbit.Eye, -orbit.Direction);
                    Assert.True(depth > orbit.Camera.NearClip, $"corner {corner} at depth {depth}, near {orbit.Camera.NearClip}");
                }
            }
    }

    [Fact]
    public void FramingAPointThenZoomingOutKeepsTheLens()
    {
        var p = new Vector3(0.12f, 1.4f, 0.05f);
        var orbit = new OrbitView();
        orbit.Frame(p, p);
        AssertSane(orbit);
        var previous = orbit.Distance;
        for (var i = 0; i < 40; i++)
        {
            orbit.Dolly(OrbitView.WheelFactor(-1));
            AssertSane(orbit);
            Assert.True(orbit.Distance > previous, $"step {i}: {orbit.Distance} after {previous}");
            Assert.Equal(p, orbit.Target);
            previous = orbit.Distance;
        }
        // A point beside the target comes nearer the middle as the eye backs off, never off screen.
        var beside = p + Vector3.UnitY * 0.001f;
        Assert.InRange(OnScreen(orbit, beside).Y, 0f, 0.01f);
    }

    [Fact]
    public void ATinySelectionZoomedOutAndBackIsWhereItWas()
    {
        var orbit = FramedOnSelection(new Vector3(-0.21f, 1.12f, -0.15f), new Vector3(-0.2f, 1.13f, -0.15f));
        var start = orbit.State;
        var lens = orbit.Camera.FieldOfView;
        for (var i = 0; i < 25; i++)
        {
            orbit.Dolly(OrbitView.WheelFactor(-1));
            AssertSane(orbit);
        }
        for (var i = 0; i < 25; i++)
        {
            orbit.Dolly(OrbitView.WheelFactor(1));
            AssertSane(orbit);
        }
        Assert.Equal(lens, orbit.Camera.FieldOfView);
        Assert.Equal(start.Distance, orbit.Distance, 4);
        Assert.Equal(start.Target, orbit.Target);
    }

    [Fact]
    public void ZoomingInStopsBeforeTheNearPlane()
    {
        var orbit = FramedOnSelection(new Vector3(0.1f, 1f, 0f), new Vector3(0.1f, 1f, 0f));
        for (var i = 0; i < 200; i++)
        {
            orbit.Dolly(OrbitView.WheelFactor(1));
            AssertSane(orbit);
        }
        Assert.Equal(orbit.MinDistance, orbit.Distance);
        for (var i = 0; i < 400; i++) orbit.Dolly(OrbitView.WheelFactor(-1));
        AssertSane(orbit);
        Assert.Equal(orbit.MaxDistance, orbit.Distance);
    }

    // The eye moves along the line to the target; the target, the view's direction and where the
    // target shows (the centre) stay. A point beside it moves toward or away from the centre
    // along its own line (perspective), or scales about the centre (orthographic).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ZoomKeepsTheTargetAndItsScreenPosition(bool perspective)
    {
        var orbit = FramedOnSelection(new Vector3(0.2f, 1.3f, 0.1f), new Vector3(0.25f, 1.35f, 0.1f));
        orbit.SetPerspective(perspective);
        var target = orbit.Target;
        var direction = orbit.Direction;
        var beside = target + orbit.Right * 0.01f + orbit.Up * 0.005f;
        var start = OnScreen(orbit, beside);
        foreach (var wheel in new[] { -1f, -1f, -3f, 2f, -1f, 5f, -4f })
        {
            var distance = orbit.Distance;
            var before = OnScreen(orbit, beside);
            orbit.Dolly(OrbitView.WheelFactor(wheel));
            AssertSane(orbit);
            Assert.Equal(target, orbit.Target);
            Assert.Equal(direction, orbit.Direction);
            var centre = OnScreen(orbit, target);
            Assert.Equal(0f, centre.X, 4);
            Assert.Equal(0f, centre.Y, 4);
            // The eye on the same line, the distance changed by the wheel's ratio.
            Assert.Equal(distance / OrbitView.WheelFactor(wheel), orbit.Distance, 4);
            Assert.True(Vector3.Distance(target + direction * orbit.Distance, orbit.Eye) < 1e-4f);
            // A point beside the target stays on its ray from the centre, scaled by the ratio.
            var after = OnScreen(orbit, beside);
            Assert.Equal(before.X * distance / orbit.Distance, after.X, 3);
            Assert.Equal(before.Y * distance / orbit.Distance, after.Y, 3);
            Assert.Equal(start.Y / start.X, after.Y / after.X, 3);
        }
    }

    // The user's case: a face framed (Frame Selected), zoomed far out with the mouse anywhere
    // and back in, then orbited: the face is where it was, in the centre.
    [Fact]
    public void AFramedPointStaysTheTargetThroughZoomsAndOrbits()
    {
        var face = new Vector3(0.31f, 0.42f, -0.17f);
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(1280, 720) };
        orbit.Frame(new Vector3(-0.4f, 0f, -0.3f), new Vector3(0.4f, 1.7f, 0.3f));
        orbit.FrameSphere(face, 0.05f);
        var distance = orbit.Distance;
        for (var i = 0; i < 30; i++) orbit.Dolly(OrbitView.WheelFactor(-1));
        Assert.Equal(face, orbit.Target);
        Assert.True(orbit.Distance > distance * 10f);
        for (var i = 0; i < 30; i++) orbit.Dolly(OrbitView.WheelFactor(1));
        Assert.Equal(face, orbit.Target);
        Assert.Equal(distance, orbit.Distance, 4);
        orbit.OrbitBy(new Vector2(120f, -45f));
        Assert.Equal(face, orbit.Target);
        Assert.Equal(distance, orbit.Distance, 4);
        var centre = OnScreen(orbit, face);
        Assert.Equal(0f, centre.X, 4);
        Assert.Equal(0f, centre.Y, 4);
    }

    [Fact]
    public void ZoomedFarOutTheWholeStaysInsideTheFarPlaneFromAnySide()
    {
        var orbit = FramedOnSelection(new Vector3(0.3f, 1.6f, 0.2f), new Vector3(0.3f, 1.6f, 0.2f));
        for (var i = 0; i < 30; i++) orbit.Dolly(OrbitView.WheelFactor(-1));
        for (var yaw = 0f; yaw < MathF.Tau; yaw += 0.5f)
        {
            orbit.OrbitTo(yaw, -0.6f);
            AssertSane(orbit);
        }
    }

    [Fact]
    public void ABadZoomChangesNothing()
    {
        var orbit = FramedOnSelection(Vector3.Zero, Vector3.Zero);
        var state = orbit.State;
        orbit.Dolly(0f);
        orbit.Dolly(-2f);
        orbit.Dolly(float.NaN);
        orbit.Dolly(float.PositiveInfinity);
        Assert.Equal(state, orbit.State);
    }
}
