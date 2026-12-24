//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view shows its lens: the projection fills the view rectangle (the viewport between the
//  panels) at its aspect, so the angle seen top to bottom is the camera's field of view and side
//  to side the aspect's, in perspective and orthographic, whatever the rectangle's shape. It used
//  to fill a square document rectangle padded inside a tall viewport: a 45 degree lens showed 72.
//  Frame fits the bounds to the narrower angle; pan keeps the point under the mouse, zoom the
//  target in the centre.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DLensTests
{
    private const float Lens = OrbitView.DefaultFieldOfView;

    public static TheoryData<float, float, bool> Views => new()
    {
        { 640, 776, true }, { 640, 776, false },
        { 1600, 900, true }, { 1600, 900, false },
        { 300, 1100, true }, { 1000, 1000, true },
        { 2400, 600, true }, { 2400, 600, false },
    };

    // A view rectangle of that many pixels somewhere in the workspace (y down), not at the origin.
    private static Rect RectFor(Vector2 pixels) => new(37f, -12f, pixels.X / 100f, pixels.Y / 100f);

    private static OrbitView Orbit(Vector2 pixels, bool perspective)
    {
        var orbit = new OrbitView { Yaw = 0.6f, Pitch = 0.35f, ViewSize = pixels };
        orbit.SetPerspective(perspective);
        orbit.Frame(new Vector3(-0.4f, 0f, -0.3f), new Vector3(0.4f, 1.7f, 0.3f));
        orbit.UpdateCamera();
        return orbit;
    }

    // Where a point lands in the rectangle: -1..1, y up.
    private static Vector2 InRect(OrbitView orbit, Rect rect, Vector3 p)
    {
        orbit.UpdateCamera();
        var clip = Vector4.Transform(new Vector4(p, 1), orbit.ToWorkspace(rect));
        var w = new Vector2(clip.X / clip.W, clip.Y / clip.W);
        return new Vector2((w.X - rect.Center.X) / (rect.Width * 0.5f), -(w.Y - rect.Center.Y) / (rect.Height * 0.5f));
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void TheViewShowsTheLensAtItsAspect(float width, float height, bool perspective)
    {
        var pixels = new Vector2(width, height);
        var orbit = Orbit(pixels, perspective);
        var rect = RectFor(pixels);
        var shown = View3D.MeasureFieldOfView(orbit.ToWorkspace(rect), rect, orbit.Eye, perspective, orbit.Distance);
        Assert.Equal(Lens, shown.Y, 3);
        Assert.Equal(2f * MathF.Atan(MathF.Tan(Lens * 0.5f) * width / height), shown.X, 3);
        Assert.Equal(Lens, orbit.Camera.FieldOfView);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void FrameFitsTheBoundsInsideTheView(float width, float height, bool perspective)
    {
        var pixels = new Vector2(width, height);
        var orbit = Orbit(pixels, perspective);
        var rect = RectFor(pixels);
        var min = new Vector3(-0.4f, 0f, -0.3f);
        var max = new Vector3(0.4f, 1.7f, 0.3f);
        var extent = 0f;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
            var at = InRect(orbit, rect, corner);
            Assert.InRange(at.X, -1f, 1f);
            Assert.InRange(at.Y, -1f, 1f);
            extent = MathF.Max(extent, MathF.Max(MathF.Abs(at.X), MathF.Abs(at.Y)));
        }
        // Blender's margin, not a speck: the bounds take a good part of the narrower side.
        Assert.InRange(extent, 0.35f, 1f);
    }

    [Theory]
    [MemberData(nameof(Views))]
    public void PanKeepsThePointUnderTheMouseAndZoomTheTargetInTheCentre(float width, float height, bool perspective)
    {
        var pixels = new Vector2(width, height);
        var orbit = Orbit(pixels, perspective);
        var rect = RectFor(pixels);
        var from = new Vector2(0.55f, -0.4f);
        var to = new Vector2(-0.2f, 0.3f);
        var grabbed = orbit.PointOnTargetPlane(from, orbit.Distance);
        var before = InRect(orbit, rect, grabbed);
        Assert.Equal(from.X, before.X, 3);
        Assert.Equal(from.Y, before.Y, 3);
        orbit.Pan(from, to);
        var panned = InRect(orbit, rect, grabbed);
        Assert.Equal(to.X, panned.X, 3);
        Assert.Equal(to.Y, panned.Y, 3);
        var target = orbit.Target;
        orbit.Dolly(OrbitView.WheelFactor(-3));
        Assert.Equal(target, orbit.Target);
        var centre = InRect(orbit, rect, target);
        Assert.Equal(0f, centre.X, 3);
        Assert.Equal(0f, centre.Y, 3);
    }

    [Fact]
    public void AWiderViewDoesNotChangeTheVerticalAngle()
    {
        var narrow = Orbit(new Vector2(500, 800), true);
        var wide = Orbit(new Vector2(1500, 800), true);
        // The narrow view backs off further: the fit is to its narrower, horizontal angle.
        Assert.True(narrow.Distance > wide.Distance);
        wide.Distance = narrow.Distance;
        var top = new Vector3(0.1f, 1.2f, 0f);
        var a = InRect(narrow, RectFor(new Vector2(500, 800)), top);
        var b = InRect(wide, RectFor(new Vector2(1500, 800)), top);
        Assert.Equal(a.Y, b.Y, 4);
        Assert.Equal(a.X, b.X * 3f, 4);
    }

    // Blender's pan: the orbit's pivot moves with the view. The target (and the eye with it)
    // moves across the view plane by what the mouse moved, the point grabbed stays under the
    // mouse, and an orbit afterwards turns about the new target, at the view's centre.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PanMovesThePivot(bool perspective)
    {
        var pixels = new Vector2(640, 776);
        var orbit = Orbit(pixels, perspective);
        var rect = RectFor(pixels);
        var from = new Vector2(0.3f, 0.1f);
        var to = new Vector2(-0.25f, 0.4f);
        var target = orbit.Target;
        var eyeOffset = orbit.Eye - orbit.Target;
        var half = orbit.Distance * MathF.Tan(orbit.Camera.FieldOfView * 0.5f);
        var expected = target - (orbit.Right * ((to.X - from.X) * orbit.Aspect) + orbit.Up * (to.Y - from.Y)) * half;
        var grabbed = orbit.PointOnTargetPlane(from, orbit.Distance);
        orbit.Pan(from, to);
        Assert.True(Vector3.Distance(expected, orbit.Target) < 1e-4f, $"target {orbit.Target}, expected {expected}");
        Assert.True(Vector3.Distance(eyeOffset, orbit.Eye - orbit.Target) < 1e-4f);
        var under = InRect(orbit, rect, grabbed);
        Assert.Equal(to.X, under.X, 3);
        Assert.Equal(to.Y, under.Y, 3);
        var pivot = orbit.Target;
        orbit.OrbitTo(orbit.Yaw + 0.7f, orbit.Pitch - 0.3f);
        Assert.Equal(pivot, orbit.Target);
        var centre = InRect(orbit, rect, pivot);
        Assert.Equal(0f, centre.X, 4);
        Assert.Equal(0f, centre.Y, 4);
    }
}
