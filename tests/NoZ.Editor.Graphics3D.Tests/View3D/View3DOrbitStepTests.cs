//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An orbit drag's step is the scheme's angle over the display's scale (OrbitView.PixelScale,
//  Blender's UI_SCALE_FAC): Blender's turntable, 0.4 degrees a pixel, or in the Unreal scheme
//  Unity's Alt + left orbit, 0.003 radians a point; linear in the drag's pixels and the same at
//  any distance. It used to be 0.01 radians a pixel whatever the display: on a 4K display at
//  150 % that is 2.15 times Blender's step, and zoomed in close to the target, where a step moves
//  the background up to the lens's pixels per radian times the step, each pixel of the mouse
//  jumped the view 20-odd pixels: orbiting read as jerky. The camera an orbit leaves is the same
//  from frame to frame, and an orbit's frame (the step, the camera, the projection) allocates
//  nothing.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DOrbitStepTests
{
    private static readonly Rect Unit = new(-1, -1, 2, 2);

    private static OrbitView Framed(float pixelScale = 1f)
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(2814, 1926), PixelScale = pixelScale };
        // A figure's bounds.
        orbit.Frame(new Vector3(-0.5f, 0f, -0.3f), new Vector3(0.5f, 1.3f, 0.3f));
        return orbit;
    }

    // Where a point lands in the view, in pixels from its centre (y up).
    private static Vector2 Pixels(OrbitView orbit, Vector3 p)
    {
        orbit.UpdateCamera();
        var clip = Vector4.Transform(new Vector4(p, 1), orbit.ToWorkspace(Unit));
        return new Vector2(clip.X / clip.W, -clip.Y / clip.W) * orbit.ViewSize * 0.5f;
    }

    [Theory]
    [InlineData(1f, false)]
    [InlineData(1.5f, false)]
    [InlineData(2f, false)]
    [InlineData(1f, true)]
    [InlineData(1.5f, true)]
    [InlineData(2f, true)]
    public void APixelTurnsTheSchemesStepOverTheDisplayScale(float scale, bool blender)
    {
        try
        {
            if (blender) View3DControls.ApplyBlender();
            else View3DControls.ApplyUnreal();
            var orbit = Framed(scale);
            var expected = (blender ? 0.4f * MathF.PI / 180f : 0.003f) / scale;
            Assert.Equal(expected, orbit.OrbitRadiansPerPixel, 6);
            var (yaw, pitch) = (orbit.Yaw, orbit.Pitch);
            orbit.OrbitBy(new Vector2(1f, 1f));
            Assert.Equal(yaw - expected, orbit.Yaw, 6);
            Assert.Equal(pitch + expected, orbit.Pitch, 6);
        }
        finally
        {
            View3DControls.ApplyUnreal();
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ABadDisplayScaleIsOne(float scale)
    {
        var orbit = Framed(scale);
        Assert.Equal(1f, orbit.PixelScale);
        Assert.Equal(OrbitView.UnityRadiansPerPoint, orbit.LookRadiansPerPixel);
    }

    // However far in the view has zoomed, n one-pixel steps turn the view as far as one n-pixel
    // step, n times a pixel's angle: the distance never scales the turn.
    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(25)]
    [InlineData(60)]
    public void TheTurnIsLinearInPixelsAtAnyDistance(int notchesIn)
    {
        var orbit = Framed(1.5f);
        for (var i = 0; i < notchesIn; i++) orbit.Dolly(OrbitView.WheelFactor(1));
        var (yaw, pitch) = (orbit.Yaw, orbit.Pitch);
        for (var i = 0; i < 40; i++) orbit.OrbitBy(new Vector2(1f, -0.5f));
        var (steppedYaw, steppedPitch) = (orbit.Yaw, orbit.Pitch);
        orbit.OrbitTo(yaw, pitch);
        orbit.OrbitBy(new Vector2(40f, -20f));
        var step = orbit.OrbitRadiansPerPixel;
        Assert.Equal(yaw - 40f * step, orbit.Yaw, 5);
        Assert.Equal(pitch - 20f * step, orbit.Pitch, 5);
        Assert.Equal(orbit.Yaw, steppedYaw, 5);
        Assert.Equal(orbit.Pitch, steppedPitch, 5);
    }

    // The user's case, measured: a 2814 x 1926 px view on a 150 % display, zoomed in (25 notches)
    // toward the middle of a figure. A pixel's orbit leaves the target where it is and moves
    // something far behind it at most the lens's pixels per radian times the step: 10.8 px, where
    // the old 0.01 radians a pixel moved it 23 (Blender's scheme; the Unreal scheme's Unity step,
    // 0.115 degrees a pixel there, moves it 4.6).
    [Fact]
    public void ZoomedInAPixelsStepMovesTheBackgroundAtMostTheLensTimesTheStep()
    {
        View3DControls.ApplyBlender();
        try { ZoomedInStep(); }
        finally { View3DControls.ApplyUnreal(); }
    }

    private static void ZoomedInStep()
    {
        var orbit = Framed(1.5f);
        for (var i = 0; i < 25; i++) orbit.Dolly(OrbitView.WheelFactor(1));
        Assert.True(orbit.Distance < orbit.Radius * 0.3f);
        var behind = orbit.Target - orbit.Direction * orbit.Radius * 20f;
        var target = orbit.Target;
        var before = (Pixels(orbit, behind), Pixels(orbit, target));
        orbit.OrbitBy(new Vector2(1f, 0f));
        var after = (Pixels(orbit, behind), Pixels(orbit, target));
        var lensPixelsPerRadian = orbit.ViewSize.Y * 0.5f / MathF.Tan(orbit.HalfAngleY);
        var bound = lensPixelsPerRadian * orbit.OrbitRadiansPerPixel;
        Assert.InRange(bound, 10f, 11.5f);
        var moved = Vector2.Distance(before.Item1, after.Item1);
        Assert.True(moved > bound * 0.8f && moved <= bound * 1.001f, $"background moved {moved} px, bound {bound}");
        Assert.True(Vector2.Distance(before.Item2, after.Item2) < 1e-2f);
    }

    // A camera that doesn't move projects the same from frame to frame (no clip plane or matrix
    // jitter), zoomed in to the nearest the dolly goes; an orbit there and back returns to it.
    [Fact]
    public void AStillCameraProjectsTheSameEveryFrame()
    {
        var orbit = Framed(1.5f);
        for (var i = 0; i < 200; i++) orbit.Dolly(OrbitView.WheelFactor(1));
        Assert.Equal(orbit.MinDistance, orbit.Distance);
        orbit.UpdateCamera(12f);
        var first = orbit.ToWorkspace(Unit);
        for (var frame = 0; frame < 10; frame++)
        {
            orbit.UpdateCamera(12f);
            Assert.Equal(first, orbit.ToWorkspace(Unit));
        }
        orbit.OrbitBy(new Vector2(37f, -11f));
        orbit.UpdateCamera(12f);
        orbit.OrbitBy(new Vector2(-37f, 11f));
        orbit.UpdateCamera(12f);
        var back = orbit.ToWorkspace(Unit);
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(first[r, c] - back[r, c]) <= 1e-4f * MathF.Max(1f, MathF.Abs(first[r, c])), $"[{r},{c}] {first[r, c]} vs {back[r, c]}");
    }

    // An orbit frame's work (the step, the camera, the projections) allocates nothing.
    [Fact]
    public void AnOrbitFrameAllocatesNothing()
    {
        var orbit = Framed(1.5f);
        for (var i = 0; i < 25; i++) orbit.Dolly(OrbitView.WheelFactor(1));
        void Frame(int i)
        {
            orbit.OrbitBy(new Vector2((i & 3) - 1, (i & 1) == 0 ? 1f : -1f));
            orbit.UpdateCamera(orbit.FarDistance());
            _ = orbit.ToWorkspace(Unit);
            _ = orbit.Eye;
        }
        for (var i = 0; i < 10; i++) Frame(i);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) Frame(i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
