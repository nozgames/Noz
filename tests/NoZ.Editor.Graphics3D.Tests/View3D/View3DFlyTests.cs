//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Fly (WASD on the scheme's Fly button, OrbitView.Fly): the eye and the orbit point move together
//  by the same vector and keep their distance, Blender's middle drag then orbits about the moved
//  point (Unreal's right button looks from the eye: View3DNavigationTests), a zoom keeps it, the
//  distance flown doesn't depend on how the time is cut into frames, and an orthographic view
//  turns perspective on the first step. The numbers are Unity's SceneViewMotion: 9 m/s times the
//  camera speed (below a level's size times the frame's radius over 5 m), 1.8x a second while
//  held (capped at 20x), Shift 5x, the velocity chasing the target at 4 / 0.4 s and gliding to
//  rest over 0.4 s once let go; the wheel moves the camera speed 0.03 of its 0.01..2 range a
//  notch; a look and an Unreal orbit turn 0.003 radians a point (pixels over the display scale).
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DFlyTests
{
    private static OrbitView Orbit()
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(800, 600) };
        orbit.SetPerspective(true);
        orbit.Frame(new Vector3(-1f, 0f, -1f), new Vector3(1f, 2f, 1f));
        return orbit;
    }

    [Fact]
    public void EyeAndTargetMoveTogether()
    {
        var orbit = Orbit();
        var target = orbit.Target;
        var eye = orbit.Eye;
        var forward = -orbit.Direction;
        var distance = orbit.Distance;
        orbit.Fly(new Vector3(0f, 0f, 1f), 1f, fast: false);
        var moved = OrbitView.FlyHeldDistance(1f, orbit.FlySpeed(false));
        Assert.True(Vector3.Distance(target + forward * moved, orbit.Target) < 1e-4f);
        Assert.True(Vector3.Distance(eye + forward * moved, orbit.Eye) < 1e-4f);
        Assert.Equal(distance, orbit.Distance);
        Assert.Equal(distance, Vector3.Distance(orbit.Eye, orbit.Target), 4);
        Assert.True(orbit.IsFlying);
        // Strafing and rising: along the view's right and up.
        var before = orbit.Target;
        orbit.EndFly();
        orbit.ResetMotion();
        orbit.Fly(new Vector3(1f, 0f, 0f), 0.5f, fast: false);
        var side = orbit.Target - before;
        Assert.Equal(0f, Vector3.Dot(side, orbit.Direction), 4);
        Assert.True(Vector3.Dot(side, orbit.Right) > 0f);
    }

    private static OrbitView Sphere(float radius)
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(800, 600) };
        orbit.FrameSphere(Vector3.Zero, radius);
        return orbit;
    }

    // Unity's 9 m/s at a level's size; below FlySizeRadius the start scales with the radius: the
    // arms mesh (0.53 m) starts near 1 m/s, the courtyard (36 m) at 9.
    [Theory]
    [InlineData(0.53f, 0.954f)]
    [InlineData(2.5f, 4.5f)]
    [InlineData(5f, 9f)]
    [InlineData(36f, 9f)]
    public void StartSpeedIsUnitysAtALevelsSize(float radius, float start)
    {
        var orbit = Sphere(radius);
        Assert.Equal(start, orbit.FlySpeed(false), 3);
        Assert.Equal(start * 5f, orbit.FlySpeed(true), 3);
    }

    // The target speed grows 1.8x a second while held; the velocity chases it (dv/dt = 10 (T - v)).
    // Checked against the same equation stepped finely here, and Unity's own frame-by-frame form
    // (each frame restarts the quartic ease toward the grown target) at 60 fps.
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    [InlineData(3f)]
    public void HeldDistanceFollowsUnitysAcceleration(float seconds)
    {
        const float start = 9f;
        var fine = 0.0;
        var v = 0.0;
        const double dt = 1e-5;
        for (var t = 0.0; t < seconds - dt * 0.5; t += dt)
        {
            var target = start * Math.Min(Math.Pow(1.8, t + dt * 0.5), 20.0);
            v += (target - v) * (1.0 - Math.Exp(-10.0 * dt));
            fine += v * dt;
        }
        var ours = OrbitView.FlyHeldDistance(seconds, start);
        Assert.True(Math.Abs(ours - fine) < 0.005 * fine, $"{seconds} s: {ours} vs {fine}");
        // Unity's loop: speed target 9, then x1.8^dt a frame; the velocity restarts its quartic
        // ease (2.5 a second) from where it is each frame, read before the ease advances.
        var unity = 0.0;
        double uv = 0, ut = 0;
        const double frame = 1.0 / 60.0;
        for (var i = 0; i < (int)Math.Round(seconds / frame); i++)
        {
            ut = ut < 1e-6 ? start : ut * Math.Pow(1.8, frame);
            unity += uv * frame;
            var p = 1.0 - Math.Pow(1.0 - frame * 2.5, 4);
            uv += (ut - uv) * p;
        }
        Assert.True(Math.Abs(ours - unity) < 0.05 * unity, $"{seconds} s: ours {ours} vs Unity's frames {unity}");
    }

    [Fact]
    public void TheBoostStopsAtTwentyTimesTheStart()
    {
        Assert.Equal(1f, OrbitView.FlyBoost(0f));
        Assert.Equal(1.8f, OrbitView.FlyBoost(1f), 4);
        Assert.Equal(1.8f * 1.8f * 1.8f, OrbitView.FlyBoost(3f), 3);
        Assert.Equal(OrbitView.FlyMaxBoost, OrbitView.FlyBoost(6f));
        Assert.Equal(OrbitView.FlyMaxBoost, OrbitView.FlyBoost(60f));
    }

    [Fact]
    public void ShiftFliesFiveTimesAsFar()
    {
        var slow = Sphere(36f);
        var fast = Sphere(36f);
        var (a, b) = (slow.Target, fast.Target);
        slow.Fly(new Vector3(0f, 0f, 1f), 1f, fast: false);
        fast.Fly(new Vector3(0f, 0f, 1f), 1f, fast: true);
        Assert.Equal(Vector3.Distance(a, slow.Target) * 5f, Vector3.Distance(b, fast.Target), 2);
    }

    // A diagonal is no faster (Unity normalizes the motion).
    [Fact]
    public void ADiagonalIsNoFaster()
    {
        var straight = Sphere(36f);
        var diagonal = Sphere(36f);
        var (a, b) = (straight.Target, diagonal.Target);
        straight.Fly(new Vector3(0f, 0f, 1f), 1f, fast: false);
        diagonal.Fly(new Vector3(1f, 0f, 1f), 1f, fast: false);
        Assert.Equal(Vector3.Distance(a, straight.Target), Vector3.Distance(b, diagonal.Target), 3);
    }

    // Let go, the velocity eases out to rest over 0.4 s ((1 - t / 0.4)^4 of it): it covers
    // 0.08 s of the release speed, a sixteenth of the speed left halfway, none after.
    [Fact]
    public void LetGoItGlidesToRest()
    {
        var orbit = Sphere(36f);
        orbit.Fly(new Vector3(0f, 0f, 1f), 1f, fast: false);
        var speed = orbit.FlyVelocity.Length();
        Assert.True(speed > 14f && speed < 16.2f, $"speed at release {speed}");
        var released = orbit.Target;
        orbit.Glide(0.2f);
        Assert.True(orbit.IsGliding);
        Assert.Equal(speed / 16f, orbit.FlyVelocity.Length(), 3);
        for (var i = 0; i < 12; i++) orbit.Glide(1f / 60f);
        Assert.False(orbit.IsGliding);
        Assert.Equal(Vector3.Zero, orbit.FlyVelocity);
        Assert.Equal(speed * OrbitView.FlyEaseSeconds / 5f, Vector3.Distance(released, orbit.Target), 3);
        var rested = orbit.Target;
        orbit.Glide(0.5f);
        Assert.Equal(rested, orbit.Target);
        // Pressing again starts from rest and from the start speed (the boost reset).
        orbit.Fly(new Vector3(0f, 0f, 1f), 1f, fast: false);
        Assert.Equal(OrbitView.FlyHeldDistance(1f, orbit.FlySpeed(false)), Vector3.Distance(rested, orbit.Target), 3);
    }

    // A frame stops a glide dead (Unity's ResetMotion on a LookAt).
    [Fact]
    public void AFrameStopsTheGlide()
    {
        var orbit = Sphere(36f);
        orbit.Fly(new Vector3(0f, 0f, 1f), 0.5f, fast: false);
        orbit.FrameSphere(Vector3.Zero, 36f);
        var target = orbit.Target;
        orbit.Glide(0.2f);
        Assert.Equal(target, orbit.Target);
        Assert.False(orbit.IsGliding);
    }

    // The wheel during a fly: Unity's speedNormalized 0.03 a notch over 0.01..2 (0.0597 of speed),
    // up faster, clamped at both ends.
    [Fact]
    public void TheWheelStepsTheCameraSpeedLinearly()
    {
        var orbit = Sphere(36f);
        Assert.Equal(1f, orbit.CameraSpeed);
        orbit.StepCameraSpeed(1f);
        Assert.Equal(1.0597f, orbit.CameraSpeed, 4);
        orbit.StepCameraSpeed(-2f);
        Assert.Equal(0.9403f, orbit.CameraSpeed, 4);
        Assert.Equal(9f * 0.9403f, orbit.FlySpeed(false), 3);
        orbit.StepCameraSpeed(100f);
        Assert.Equal(Editor3DViewSettings.CameraSpeedMax, orbit.CameraSpeed);
        orbit.StepCameraSpeed(-100f);
        Assert.Equal(Editor3DViewSettings.CameraSpeedMin, orbit.CameraSpeed);
        orbit.CameraSpeed = 50f;
        Assert.Equal(Editor3DViewSettings.CameraSpeedMax, orbit.CameraSpeed);
    }

    // A look turns Unity's 0.003 radians a point: 17.19 degrees for 100 pixels at 100 %, 11.46 at
    // 150 % (100 pixels are 66.7 points), times the sensitivity; the Unreal orbit turns the same.
    [Theory]
    [InlineData(1f, 1f, 17.189f)]
    [InlineData(1.5f, 1f, 11.459f)]
    [InlineData(1.5f, 2f, 22.918f)]
    public void ALookTurnsUnitysAnglePerPoint(float scale, float sensitivity, float degrees)
    {
        View3DControls.ApplyUnreal();
        var orbit = Sphere(1f);
        orbit.PixelScale = scale;
        orbit.LookSensitivity = sensitivity;
        var yaw = orbit.Yaw;
        orbit.LookBy(new Vector2(100f, 0f));
        Assert.Equal(degrees, (yaw - orbit.Yaw) * 180f / MathF.PI, 2);
        yaw = orbit.Yaw;
        orbit.OrbitBy(new Vector2(100f, 0f));
        Assert.Equal(degrees, (yaw - orbit.Yaw) * 180f / MathF.PI, 2);
    }

    [Fact]
    public void EyeAndTargetMoveByTheSameVector()
    {
        var orbit = Orbit();
        var (target, eye, distance) = (orbit.Target, orbit.Eye, orbit.Distance);
        orbit.Fly(new Vector3(0.6f, -0.4f, 0.8f), 0.7f, fast: true);
        var moved = orbit.Target - target;
        Assert.True(moved.Length() > 0.01f);
        Assert.True(Vector3.Distance(eye + moved, orbit.Eye) < 1e-4f, $"eye moved {orbit.Eye - eye}, target {moved}");
        Assert.Equal(distance, orbit.Distance);
    }

    // A middle drag during a fly orbits (the drag's step, OrbitBy) about the orbit point as the
    // fly moved it: the point stays, the eye turns round it at the same distance.
    [Fact]
    public void OrbitingDuringAFlyTurnsAboutTheMovedTarget()
    {
        var orbit = Orbit();
        var start = orbit.Target;
        orbit.Fly(new Vector3(1f, 0f, 0.5f), 0.4f, fast: false);
        Assert.True(orbit.IsFlying);
        var moved = orbit.Target;
        Assert.True(Vector3.Distance(start, moved) > 0.01f);
        var (eye, yaw, distance) = (orbit.Eye, orbit.Yaw, orbit.Distance);
        orbit.OrbitBy(new Vector2(80f, -40f));
        Assert.Equal(moved, orbit.Target);
        Assert.Equal(distance, orbit.Distance);
        Assert.NotEqual(yaw, orbit.Yaw);
        Assert.True(Vector3.Distance(eye, orbit.Eye) > 0.01f);
        Assert.Equal(distance, Vector3.Distance(orbit.Eye, orbit.Target), 4);
        // Flying on carries the turned view's point, still at the same distance.
        orbit.Fly(new Vector3(0f, 0f, 1f), 0.2f, fast: false);
        Assert.Equal(distance, Vector3.Distance(orbit.Eye, orbit.Target), 4);
    }

    [Fact]
    public void AZoomAfterAFlyKeepsTheMovedTarget()
    {
        var orbit = Orbit();
        orbit.Fly(new Vector3(0f, 1f, 1f), 0.3f, fast: false);
        orbit.EndFly();
        var target = orbit.Target;
        orbit.Dolly(OrbitView.WheelFactor(-4));
        orbit.Dolly(OrbitView.WheelFactor(2));
        Assert.Equal(target, orbit.Target);
    }

    [Theory]
    [InlineData(1f / 30f)]
    [InlineData(1f / 144f)]
    [InlineData(0.1f)]
    public void FlyingDoesNotDependOnTheFrameRate(float dt)
    {
        var reference = Orbit();
        reference.Fly(new Vector3(0.5f, 0f, 1f), 1.2f, fast: true);
        var stepped = Orbit();
        var steps = (int)MathF.Round(1.2f / dt);
        for (var i = 0; i < steps; i++) stepped.Fly(new Vector3(0.5f, 0f, 1f), 1.2f / steps, fast: true);
        Assert.True(Vector3.Distance(reference.Target, stepped.Target) < 1e-3f, $"{reference.Target} vs {stepped.Target}");
        // The ease-in: the first tenth of a second covers less than half a tenth of a second at the
        // start speed.
        var start = Orbit();
        var at = start.Target;
        start.Fly(new Vector3(0f, 0f, 1f), 0.1f, fast: false);
        Assert.True(Vector3.Distance(at, start.Target) < start.FlySpeed(false) * 0.1f * 0.5f);
    }

    [Fact]
    public void OrthographicTurnsPerspectiveOnTheFirstStep()
    {
        var orbit = Orbit();
        orbit.SetPerspective(false);
        orbit.Fly(new Vector3(0f, 0f, 1f), 0.05f, fast: false);
        Assert.True(orbit.Perspective);
        orbit.EndFly();
        Assert.False(orbit.IsFlying);
    }
}
