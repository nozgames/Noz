//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The navigation schemes (View3DControls: Unreal's by default, Blender's selectable and saved).
//  Unreal's right button held looks about the eye (the eye stays, the orbit point swings round
//  it), flies with the fly keys (consumed while held: no S scale or A select all) and a right
//  click without moving stays a click (the knife's cancel); the wheel moves forward and never
//  sticks at the orbit point; an orbit or a look from a top view turns a pixel's worth, no snap;
//  switching schemes is one setting, saved, and the editing keys are the same in both. Input is
//  fed to NoZ's Input as the platform would (no platform: relative mode is never entered).
//

using System.Numerics;
using NoZ.Platform;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DNavigationTests : IDisposable
{
    private static readonly Vector2 Start = new(400, 300);

    public View3DNavigationTests()
    {
        ReleaseAll();
        Time.DeltaTime = 1f / 60f;
    }

    public void Dispose()
    {
        ReleaseAll();
        View3DControls.SetNavigation(View3DNavigation.Unreal);
    }

    // Every button and key let go, nothing pressed, released or consumed.
    private static void ReleaseAll()
    {
        Input.BeginFrame();
        for (var code = (InputCode)1; code < InputCode.Count; code++)
        {
            if (!Input.IsButtonDownRaw(code)) continue;
            Input.ProcessEvent(code.IsMouse() ? PlatformEvent.MouseUp(code) : PlatformEvent.KeyUp(code));
        }
        Input.BeginFrame();
    }

    // One frame of input: these events, then the view's drags and wheel over the scene.
    private static void Frame(OrbitView orbit, params PlatformEvent[] events)
    {
        Input.BeginFrame();
        foreach (var e in events) Input.ProcessEvent(e);
        orbit.UpdateInput(overScene: true, panZoom: true, viewRect: new Rect(-1, -1, 2, 2));
    }

    private static OrbitView Framed(float scale = 1f)
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(800, 600) };
        orbit.SetPerspective(true);
        orbit.Frame(new Vector3(-1f, 0f, -1f) * scale, new Vector3(1f, 2f, 1f) * scale);
        return orbit;
    }

    private static void Near(Vector3 expected, Vector3 actual, float epsilon = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) <= epsilon, $"expected {expected}, got {actual}");

    [Fact]
    public void RightDragLooksAboutTheEye()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        Frame(orbit, PlatformEvent.MouseMove(Start));
        Frame(orbit, PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.True(orbit.IsLooking);
        var (eye, target, yaw, pitch, distance) = (orbit.Eye, orbit.Target, orbit.Yaw, orbit.Pitch, orbit.Distance);
        // Under the click threshold nothing turns.
        Frame(orbit, PlatformEvent.MouseMove(Start + new Vector2(2, 0)));
        Assert.Equal(yaw, orbit.Yaw);
        Frame(orbit, PlatformEvent.MouseMove(Start + new Vector2(30, -10)));
        Frame(orbit, PlatformEvent.MouseMove(Start + new Vector2(40, -10)));
        // Right turns right (the yaw down), up looks up (the pitch down); all of the move counts.
        Assert.Equal(yaw - 40f * orbit.LookRadiansPerPixel, orbit.Yaw, 5);
        Assert.Equal(pitch - 10f * orbit.LookRadiansPerPixel, orbit.Pitch, 5);
        Near(eye, orbit.Eye);
        Assert.True(Vector3.Distance(target, orbit.Target) > 0.01f, "the orbit point swings round the eye");
        Assert.Equal(distance, orbit.Distance);
        Frame(orbit, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.False(orbit.IsDragging);
        Assert.False(orbit.TakeClick(out _));
        // An orbit after it turns about the new point (what the view looks at).
        var lookedAt = orbit.Target;
        orbit.OrbitBy(new Vector2(25, 0));
        Assert.Equal(lookedAt, orbit.Target);
    }

    [Fact]
    public void ALookStopsShortOfStraightUpOrDown()
    {
        var orbit = Framed();
        orbit.LookBy(new Vector2(0, 100000));
        Assert.Equal(OrbitView.LookMaxPitch, orbit.Pitch, 5);
        orbit.LookBy(new Vector2(0, -100000));
        Assert.Equal(-OrbitView.LookMaxPitch, orbit.Pitch, 5);
    }

    [Fact]
    public void FlyKeysAreTheViewsWhileTheRightButtonIsHeld()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        Frame(orbit, PlatformEvent.MouseMove(Start));
        Frame(orbit, PlatformEvent.MouseDown(InputCode.MouseRight));
        var (eye, distance) = (orbit.Eye, orbit.Distance);
        var forward = -orbit.Direction;
        // W and S held, as the editor's frame takes them: the view's capture first.
        Input.BeginFrame();
        Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyW));
        Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyA));
        View3D.CaptureFlyKeys(orbit);
        Assert.False(Input.WasButtonPressed(InputCode.KeyA), "A (select all) would fire");
        Assert.False(View3DControls.WasKeyPressed(View3DAction.SelectAll));
        orbit.UpdateInput(overScene: true, panZoom: true);
        for (var i = 0; i < 30; i++)
        {
            Input.BeginFrame();
            View3D.CaptureFlyKeys(orbit);
            orbit.UpdateInput(overScene: true, panZoom: true);
        }
        Assert.True(orbit.IsFlying);
        var moved = orbit.Eye - eye;
        Assert.True(Vector3.Dot(moved, forward) > 0.01f, $"moved {moved}");
        Assert.True(Vector3.Dot(moved, orbit.Right) < -0.01f, "A strafes left");
        Assert.Equal(distance, orbit.Distance, 4);
        // The wheel while looking sets the camera speed (Unity's: 0.03 of its range a notch), not
        // the distance.
        var speed = orbit.CameraSpeed;
        Frame(orbit, PlatformEvent.MouseScroll(0, 2));
        Assert.Equal(speed + 2f * OrbitView.CameraSpeedNotch * (Editor3DViewSettings.CameraSpeedMax - Editor3DViewSettings.CameraSpeedMin), orbit.CameraSpeed, 4);
        Assert.Equal(distance, orbit.Distance, 4);
        // Let go of the button: a fly, not a click; the keys are the editor's again once let go.
        Frame(orbit, PlatformEvent.KeyUp(InputCode.KeyW), PlatformEvent.KeyUp(InputCode.KeyA), PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.False(orbit.IsDragging);
        Assert.False(orbit.TakeClick(out _));
        // Let go, the fly glides on to rest over Unity's easing (0.4 s), then stays.
        var released = orbit.Eye;
        Frame(orbit);
        Assert.True(orbit.IsGliding);
        for (var i = 0; i < 30; i++) Frame(orbit);
        Assert.False(orbit.IsGliding);
        Assert.Equal(Vector3.Zero, orbit.FlyVelocity);
        Assert.True(Vector3.Dot(orbit.Eye - released, forward) > 0.001f, "the glide carries on forward");
        var rested = orbit.Eye;
        Frame(orbit);
        Assert.Equal(rested, orbit.Eye);
        Input.BeginFrame();
        Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyA));
        View3D.CaptureFlyKeys(orbit);
        Assert.True(View3DControls.WasKeyPressed(View3DAction.SelectAll));
    }

    // The fly keys fly only in the scheme's fly drag (its Fly binding's button with exactly its
    // modifiers): Unreal's plain right look, not Alt + right's dolly; Blender's plain middle
    // orbit, not Shift + middle's pan. Outside it they stay the editor's keys.
    [Fact]
    public void FlyKeysFlyOnlyInThePlainLook()
    {
        void Hold(OrbitView orbit, InputCode button, InputCode modifier)
        {
            Frame(orbit, PlatformEvent.MouseMove(Start));
            Frame(orbit, PlatformEvent.KeyDown(modifier), PlatformEvent.MouseDown(button));
            Assert.True(orbit.IsDragging, $"{modifier} + {button} drags");
            Assert.False(orbit.IsFlyDrag, $"{modifier} + {button} is no fly drag");
            var eye = orbit.Eye;
            Input.BeginFrame();
            Input.ProcessEvent(PlatformEvent.KeyDown(InputCode.KeyW));
            View3D.CaptureFlyKeys(orbit);
            Assert.True(Input.IsButtonDownRaw(InputCode.KeyW));
            Assert.True(Input.WasButtonPressed(InputCode.KeyW), "W is still the editor's");
            orbit.UpdateInput(overScene: true, panZoom: true, viewRect: new Rect(-1, -1, 2, 2));
            for (var i = 0; i < 30; i++) Frame(orbit);
            Assert.False(orbit.IsFlying);
            Near(eye, orbit.Eye, 1e-5f);
            ReleaseAll();
            Frame(orbit);
            Assert.False(orbit.IsDragging);
        }

        View3DControls.ApplyUnreal();
        Hold(Framed(), InputCode.MouseRight, InputCode.KeyLeftAlt);
        View3DControls.ApplyBlender();
        Hold(Framed(), InputCode.MouseMiddle, InputCode.KeyLeftShift);

        // The plain look is the fly drag.
        View3DControls.ApplyUnreal();
        var look = Framed();
        Frame(look, PlatformEvent.MouseMove(Start));
        Frame(look, PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.True(look.IsLooking);
        Assert.True(look.IsFlyDrag);
        var start = look.Eye;
        Frame(look, PlatformEvent.KeyDown(InputCode.KeyW));
        for (var i = 0; i < 30; i++) Frame(look);
        Assert.True(look.IsFlying);
        Assert.True(Vector3.Dot(look.Eye - start, -look.Direction) > 0.01f);
    }

    // Unreal: a right click (no move) is the modal tool's, on its release (the knife cancels);
    // a right drag looks and isn't. Blender: the right press is the tool's at once.
    [Fact]
    public void ARightClickStillCancelsTheKnife()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        var cancels = 0;
        void Knife(InputCode code)
        {
            if (View3DControls.Matches(View3DAction.KnifeCancel, code)) cancels++;
        }
        void ModalFrame(params PlatformEvent[] events)
        {
            Input.BeginFrame();
            foreach (var e in events) Input.ProcessEvent(e);
            View3D.ModalPresses(orbit, overScene: true, Knife);
            orbit.UpdateInput(overScene: true, panZoom: true);
        }
        ModalFrame(PlatformEvent.MouseMove(Start));
        ModalFrame(PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.Equal(0, cancels);
        Assert.True(orbit.IsLooking);
        ModalFrame(PlatformEvent.MouseMove(Start + new Vector2(1, 1)));
        ModalFrame(PlatformEvent.MouseUp(InputCode.MouseRight));
        ModalFrame();
        Assert.Equal(1, cancels);
        // A look: no cancel.
        ModalFrame(PlatformEvent.MouseDown(InputCode.MouseRight));
        ModalFrame(PlatformEvent.MouseMove(Start + new Vector2(60, 0)));
        ModalFrame(PlatformEvent.MouseUp(InputCode.MouseRight));
        ModalFrame();
        Assert.Equal(1, cancels);

        View3DControls.ApplyBlender();
        ModalFrame(PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.Equal(2, cancels);
        Assert.False(orbit.IsDragging);
        ModalFrame(PlatformEvent.MouseUp(InputCode.MouseRight));
    }

    // Unreal's wheel: forward a notch at a time the eye goes through the orbit point and on, the
    // steps never under the floor, the point carried ahead in front of the eye; far from it a
    // notch out undoes a notch in. Blender's dolly stops at MinDistance short of the point.
    [Theory]
    [InlineData(1f)]
    [InlineData(20f)]
    public void TheWheelKeepsGoingPastTheOrbitPoint(float scale)
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed(scale);
        var forward = -orbit.Direction;
        var target = orbit.Target;
        var start = orbit.Eye;
        var floor = orbit.FramedDistance * OrbitView.WheelNearShare * (1f - 1f / (1f + OrbitView.WheelZoomStep));
        var cap = MathF.Max(orbit.Radius * OrbitView.WheelCapRadii, OrbitView.WheelMinCap) * orbit.CameraSpeed;
        Assert.Equal((floor, cap), orbit.WheelStepRange());
        var last = start;
        for (var i = 0; i < 300; i++)
        {
            orbit.WheelZoom(1f);
            var step = Vector3.Dot(orbit.Eye - last, forward);
            Assert.True(step >= floor * 0.999f, $"notch {i}: {step} under the floor {floor}");
            Assert.True(step <= cap * 1.001f, $"notch {i}: {step} over the cap {cap}");
            Near(Vector3.Zero, orbit.Eye - last - forward * step, 1e-3f * scale);
            Assert.True(orbit.Distance >= orbit.MinDistance);
            last = orbit.Eye;
        }
        Assert.True(Vector3.Dot(orbit.Eye - target, forward) > orbit.FramedDistance, "went on past the first orbit point");
        // A pivot left far ahead (a fly keeps the distance): a notch is capped by the fly speed.
        var flown = Framed(scale);
        flown.Distance = flown.FramedDistance * 4f;
        var eye = flown.Eye;
        flown.WheelZoom(1f);
        Assert.Equal(cap, Vector3.Distance(eye, flown.Eye), 3);
        Assert.True(Vector3.Dot(orbit.Target - orbit.Eye, forward) > 0f, "the orbit point stays ahead");

        var far = Framed(scale);
        var distance = far.Distance;
        far.WheelZoom(1f);
        far.WheelZoom(-1f);
        Assert.Equal(distance, far.Distance, 3);
        Near(Framed(scale).Target, far.Target, 1e-5f * scale);

        View3DControls.ApplyBlender();
        var blender = Framed(scale);
        for (var i = 0; i < 400; i++) blender.WheelZoom(1f);
        Assert.Equal(blender.MinDistance, blender.Distance, 5);
        Near(Framed(scale).Target, blender.Target, 1e-5f * scale);
    }

    // The wheel's scale is the last frame's: in a courtyard-sized scene (36 m across) Home steps
    // in metres, F on a small prop or on one vertex in millimetres to centimetres, so a notch
    // never jumps through what F framed; and through the orbit point it never stalls.
    [Fact]
    public void TheWheelStepsAtTheScaleJustFramed()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed(18f);
        Assert.True(orbit.WheelStepLength() > 1f, $"Home: {orbit.WheelStepLength()} m a notch");

        // A 0.25 m prop: framed about half a metre away, the first notch a tenth of that.
        var prop = new Vector3(3f, 1f, -2f);
        orbit.FrameSelection(prop - new Vector3(0.125f), prop + new Vector3(0.125f));
        Assert.InRange(orbit.Distance, 0.3f, 0.7f);
        Steps(orbit, orbit.Distance * (1f - 1f / (1f + OrbitView.WheelZoomStep)));

        // One vertex: framed at MinDistance, steps under 2 mm.
        orbit.FrameSelection(prop, prop);
        Assert.Equal(orbit.MinDistance, orbit.Distance, 5);
        Steps(orbit, 0.002f);

        // Home again: scene-sized steps.
        orbit.Frame(new Vector3(-18f, 0f, -18f), new Vector3(18f, 36f, 18f));
        Assert.True(orbit.WheelStepLength() > 1f, $"Home again: {orbit.WheelStepLength()} m a notch");

        // Every notch moves the eye forward by at least the floor (never stalls at the point, which
        // is carried ahead) and never more than the first notch after the frame (never a leap
        // through what was framed).
        static void Steps(OrbitView orbit, float most)
        {
            var forward = -orbit.Direction;
            var (floor, _) = orbit.WheelStepRange();
            Assert.True(floor > 0f);
            var pivot = orbit.Target;
            var last = orbit.Eye;
            for (var i = 0; i < 200; i++)
            {
                orbit.WheelZoom(1f);
                var step = Vector3.Dot(orbit.Eye - last, forward);
                Assert.True(step >= floor * 0.999f, $"notch {i}: {step} under the floor {floor}");
                Assert.True(step <= most * 1.001f, $"notch {i}: {step} over {most}");
                last = orbit.Eye;
            }
            Assert.True(Vector3.Dot(orbit.Eye - pivot, forward) > 0f, "went on past the framed point");
            Assert.True(Vector3.Dot(orbit.Target - orbit.Eye, forward) > 0f, "the orbit point stays ahead");
        }
    }

    [Fact]
    public void TheWheelIsTheDollyInOrthographic()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        orbit.SetPerspective(false);
        var (target, distance) = (orbit.Target, orbit.Distance);
        orbit.WheelZoom(2f);
        Assert.Equal(target, orbit.Target);
        Assert.Equal(distance / ((1f + OrbitView.WheelZoomStep) * (1f + OrbitView.WheelZoomStep)), orbit.Distance, 4);
    }

    [Fact]
    public void TheWheelOverTheSceneZooms()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        var distance = orbit.Distance;
        Frame(orbit, PlatformEvent.MouseMove(Start), PlatformEvent.MouseScroll(0, 1));
        Assert.Equal(distance / (1f + OrbitView.WheelZoomStep), orbit.Distance, 4);
    }

    // From a top view (pitch pi/2) the first pixel of an orbit or a look turns one pixel's
    // worth (it used to jump to 1.45 rad, about 7 degrees), and the view's up stays defined.
    [Fact]
    public void NoPitchSnapFromATopView()
    {
        View3DControls.ApplyUnreal();
        foreach (var look in new[] { false, true })
        {
            var orbit = Framed();
            Assert.True(orbit.SetNamedView("top"));
            Assert.Equal(MathF.PI / 2f, orbit.Pitch);
            if (look) orbit.LookBy(new Vector2(0, -1));
            else orbit.OrbitBy(new Vector2(0, -1));
            var step = look ? orbit.LookRadiansPerPixel : orbit.OrbitRadiansPerPixel;
            Assert.Equal(MathF.PI / 2f - step, orbit.Pitch, 5);
            Assert.True(orbit.Perspective, "turning away from a named view turns perspective");
            orbit.OrbitTo(orbit.Yaw, MathF.PI / 2f);
            orbit.OrbitBy(new Vector2(0, 5));
            Assert.Equal(MathF.PI / 2f, orbit.Pitch, 6);
            var up = orbit.Up;
            Assert.Equal(1f, up.Length(), 4);
            Assert.Equal(0f, Vector3.Dot(up, orbit.Direction), 4);
        }
    }

    [Fact]
    public void ALookLeavesAnAutoPerspectiveView()
    {
        View3DControls.ApplyUnreal();
        var orbit = Framed();
        orbit.SetNamedView("front");
        Assert.False(orbit.Perspective);
        orbit.LookBy(new Vector2(10, 0));
        Assert.True(orbit.Perspective);
    }

    [Fact]
    public void TheSchemeIsOneSavedSetting()
    {
        View3DControls.SetNavigation(View3DNavigation.Blender);
        Assert.Equal(View3DControls.BlenderScheme, View3DControls.Scheme);
        Assert.True(View3DControls.IsFlyButton(InputCode.MouseMiddle));
        Assert.Empty(View3DControls.Bindings(View3DAction.Look));
        Assert.Equal("Shift+Middle drag", View3DControls.DescribeMouse(View3DAction.Pan));
        Assert.Equal("Ctrl+Middle drag, wheel", View3DControls.DescribeMouse(View3DAction.Zoom));
        var saved = new PropertySet();
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.Equal("blender", saved.GetString("view_3d", "navigation", ""));

        View3DControls.SetNavigation(View3DNavigation.Unreal);
        Assert.Equal(View3DControls.UnrealScheme, View3DControls.Scheme);
        Assert.True(View3DControls.IsFlyButton(InputCode.MouseRight));
        Assert.False(View3DControls.IsFlyButton(InputCode.MouseMiddle));
        Assert.Equal("Middle drag", View3DControls.DescribeMouse(View3DAction.Pan));
        Assert.Equal("Alt+Right drag, wheel", View3DControls.DescribeMouse(View3DAction.Zoom));
        Assert.Equal("Alt+Left drag", View3DControls.DescribeMouse(View3DAction.Orbit));
        Assert.Contains("hold Right", View3D.NavGizmoTooltip());

        // Loading the saved Blender setting applies it (Sync, as a view does each frame).
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        View3DControls.Sync();
        Assert.Equal(View3DControls.BlenderScheme, View3DControls.Scheme);
        Assert.Contains("hold Middle", View3D.NavGizmoTooltip());
        // No setting: Unreal.
        Editor3DViewSettings.LoadUserSettings(new PropertySet());
        View3DControls.Sync();
        Assert.Equal(View3DControls.UnrealScheme, View3DControls.Scheme);
    }

    // Only navigation differs: every key action has the same keys in both schemes.
    [Fact]
    public void TheEditingKeysAreTheSameInBothSchemes()
    {
        View3DControls.ApplyBlender();
        var blender = new List<KeyBinding>[(int)View3DAction.Count];
        for (var a = 0; a < blender.Length; a++)
            blender[a] = View3DControls.Bindings((View3DAction)a).Where(b => b.Key.IsKeyboard()).ToList();
        View3DControls.ApplyUnreal();
        for (var a = 0; a < blender.Length; a++)
            Assert.Equal(blender[a], View3DControls.Bindings((View3DAction)a).Where(b => b.Key.IsKeyboard()).ToList());
        // The left button without Alt stays selection's.
        Assert.Contains(View3DControls.Bindings(View3DAction.SelectBox), b => b.Key == InputCode.MouseLeft && !b.Alt && !b.Ctrl && !b.Shift);
        Assert.DoesNotContain(View3DControls.Bindings(View3DAction.Orbit), b => b.Key == InputCode.MouseLeft && !b.Alt);
        Assert.True(View3DControls.AutoPerspective);
    }
}
