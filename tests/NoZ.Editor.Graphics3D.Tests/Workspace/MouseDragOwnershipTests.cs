//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One owner per mouse button's drag: while a 3D view's drag holds a button (Unreal's right-button
//  look, Alt + left orbit, middle pan, Alt + right dolly: View3D.DragButton), the workspace's drags
//  (MouseDragTracker, Workspace.UpdateMouse) take no press of it and start no drag, pan or right
//  click from it; a workspace drag whose release was consumed (the look consumes its own) or never
//  delivered ends with the button up instead of panning the workspace forever after Tab; a button
//  held across a change of owner (Tab during a look) starts nothing; leaving the editor ends the
//  view's drag. The 2D workspace's own right-drag pan and right click still work. Input is fed to
//  NoZ's Input as the platform would (no platform: relative mode is never entered).
//

using System.Numerics;
using NoZ.Platform;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class MouseDragOwnershipTests : IDisposable
{
    private const float MinDistance = 5f;
    private static readonly Vector2 Start = new(400, 300);

    private sealed class Stub3D(Document document) : View3DEditor(document);

    public MouseDragOwnershipTests()
    {
        ReleaseAll();
        Time.DeltaTime = 1f / 60f;
        View3DControls.ApplyUnreal();
    }

    public void Dispose()
    {
        ReleaseAll();
        View3DControls.SetNavigation(View3DNavigation.Unreal);
    }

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

    // One frame as the editor runs it: the events, the view's input first (the editor's
    // PreUpdate), then the workspace's drags with the button the view holds.
    private static void Frame(OrbitView? orbit, ref MouseDragTracker drag, params PlatformEvent[] events)
    {
        Input.BeginFrame();
        foreach (var e in events) Input.ProcessEvent(e);
        orbit?.UpdateInput(overScene: true, panZoom: true, viewRect: new Rect(-1, -1, 2, 2));
        drag.Update(Input.MousePosition, orbit is { IsDragging: true } ? orbit.DragButton : InputCode.None, MinDistance);
    }

    private static OrbitView Framed()
    {
        var orbit = new OrbitView { Yaw = 0.4f, Pitch = 0.3f, ViewSize = new Vector2(800, 600) };
        orbit.SetPerspective(true);
        orbit.Frame(new Vector3(-1f, 0f, -1f), new Vector3(1f, 2f, 1f));
        return orbit;
    }

    // The bug: a look's release is consumed (it was a look, no menu), so a workspace drag on the
    // same button never saw it and panned the workspace with the mouse after Tab. Now the
    // workspace never starts one while the look holds the button, and nothing is left after.
    [Fact]
    public void ALookLeavesTheWorkspaceNoDrag()
    {
        var orbit = Framed();
        var drag = new MouseDragTracker();
        Frame(orbit, ref drag, PlatformEvent.MouseMove(Start));
        Frame(orbit, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.True(orbit.IsLooking);
        Assert.Equal(InputCode.None, drag.PressButton);
        for (var i = 1; i <= 10; i++)
        {
            Frame(orbit, ref drag, PlatformEvent.MouseMove(Start + new Vector2(6 * i, 0)));
            Assert.False(drag.IsDragging, $"frame {i}: the workspace dragged the look's button");
        }
        Frame(orbit, ref drag, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.False(orbit.IsDragging);
        Assert.False(drag.IsDragging);
        Assert.False(drag.RightPressTaken, "the look's release would be a right click");
        // Back in the workspace (no view): the mouse moving with no button starts nothing.
        for (var i = 1; i <= 5; i++)
        {
            Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(80 + 10 * i, 20)));
            Assert.False(drag.IsDragging);
        }
    }

    // The other buttons the view drags with: Unreal's Alt + left (orbit) and Alt + right (dolly),
    // Blender's middle (orbit; Unreal's middle pan is the same drag, its pan needs the workspace).
    [Theory]
    [InlineData(InputCode.MouseLeft, true, false)]
    [InlineData(InputCode.MouseRight, true, false)]
    [InlineData(InputCode.MouseMiddle, false, true)]
    public void TheViewsOtherDragsAreItsAlone(InputCode button, bool alt, bool blender)
    {
        if (blender) View3DControls.ApplyBlender();
        var orbit = Framed();
        var drag = new MouseDragTracker();
        Frame(orbit, ref drag, PlatformEvent.MouseMove(Start));
        if (alt) Frame(orbit, ref drag, PlatformEvent.KeyDown(InputCode.KeyLeftAlt));
        Frame(orbit, ref drag, PlatformEvent.MouseDown(button));
        Assert.True(orbit.IsDragging);
        Assert.Equal(button, orbit.DragButton);
        for (var i = 1; i <= 8; i++)
            Frame(orbit, ref drag, PlatformEvent.MouseMove(Start + new Vector2(8 * i, 4 * i)));
        Assert.False(drag.IsDragging);
        Frame(orbit, ref drag, PlatformEvent.MouseUp(button));
        if (alt) Frame(orbit, ref drag, PlatformEvent.KeyUp(InputCode.KeyLeftAlt));
        Assert.False(orbit.IsDragging);
        Assert.False(drag.IsDragging);
        Assert.False(drag.RightPressTaken);
    }

    // A workspace drag whose release someone consumed (or that never arrived) still ends: the
    // button is up.
    [Fact]
    public void ADragEndsWithItsButtonUpEvenIfTheReleaseWasConsumed()
    {
        var drag = new MouseDragTracker();
        Frame(null, ref drag, PlatformEvent.MouseMove(Start));
        Frame(null, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(20, 0)));
        Assert.True(drag.IsDragging);
        Assert.Equal(InputCode.MouseRight, drag.Button);

        Input.BeginFrame();
        Input.ProcessEvent(PlatformEvent.MouseUp(InputCode.MouseRight));
        Input.ConsumeButton(InputCode.MouseRight);
        drag.Update(Input.MousePosition, InputCode.None, MinDistance);
        Assert.False(drag.IsDragging);
        Assert.True(drag.Ended);
        Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(90, 40)));
        Assert.False(drag.IsDragging);
    }

    // Tab with the look's button still held: the button is nobody's in the workspace until it is
    // pressed again (no drag from a stale press point, no right click on its release).
    [Fact]
    public void AButtonHeldAcrossAChangeOfOwnerStartsNothing()
    {
        var orbit = Framed();
        var drag = new MouseDragTracker();
        Frame(orbit, ref drag, PlatformEvent.MouseMove(Start));
        Frame(orbit, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Frame(orbit, ref drag, PlatformEvent.MouseMove(Start + new Vector2(30, 0)));
        Assert.Equal(InputCode.MouseRight, orbit.DragButton);
        // Leaving the editor: its view's drags end (View3D.EndDrags), the workspace's are dropped.
        orbit.StopOrbit();
        drag.Cancel();
        for (var i = 1; i <= 6; i++)
        {
            Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(30 + 10 * i, 0)));
            Assert.False(drag.IsDragging, $"frame {i}: a drag from the look's press");
        }
        Frame(null, ref drag, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.False(drag.RightPressTaken, "its release would open the workspace's menu");
        Assert.False(drag.IsDragging);
    }

    // The 2D workspace on its own: a right drag is its drag (its pan), a right click its menu.
    [Fact]
    public void TheWorkspacesOwnRightDragAndClickStillWork()
    {
        var drag = new MouseDragTracker();
        Frame(null, ref drag, PlatformEvent.MouseMove(Start));
        Frame(null, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Assert.True(drag.Pressed);
        Assert.True(drag.RightPressTaken);
        Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(3, 0)));
        Assert.False(drag.IsDragging);
        Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(12, 0)));
        Assert.True(drag.Started);
        Assert.Equal(InputCode.MouseRight, drag.Button);
        Assert.Equal(Start, drag.PressPosition);
        Frame(null, ref drag, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.True(drag.Ended, "a drag's release is no click");

        Frame(null, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Frame(null, ref drag, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.True(drag.RightPressTaken && !drag.Ended && Input.WasButtonReleased(InputCode.MouseRight), "a right click");
        Frame(null, ref drag);
        Assert.False(drag.RightPressTaken);

        // A left drag too (box select, moving documents).
        Frame(null, ref drag, PlatformEvent.MouseDown(InputCode.MouseLeft));
        Frame(null, ref drag, PlatformEvent.MouseMove(Start + new Vector2(0, 20)));
        Assert.Equal(InputCode.MouseLeft, drag.Button);
        Frame(null, ref drag, PlatformEvent.MouseUp(InputCode.MouseLeft));
        Assert.False(drag.IsDragging);
    }

    // A right click in the view without moving stays the view's click (the knife's cancel,
    // OrbitView.TakeClick), not the workspace's menu.
    [Fact]
    public void AViewsRightClickIsNotTheWorkspaces()
    {
        var orbit = Framed();
        var drag = new MouseDragTracker();
        Frame(orbit, ref drag, PlatformEvent.MouseMove(Start));
        Frame(orbit, ref drag, PlatformEvent.MouseDown(InputCode.MouseRight));
        Frame(orbit, ref drag, PlatformEvent.MouseUp(InputCode.MouseRight));
        Assert.True(orbit.TakeClick(out var clicked));
        Assert.Equal(InputCode.MouseRight, clicked);
        Assert.False(drag.RightPressTaken);
    }

    // Leaving the editor ends its view's drag (the look, a press on the navigation gizmo): the
    // editor reports no button held, the orbit no drag or fly.
    [Fact]
    public void LeavingTheEditorEndsTheViewsDrag()
    {
        var editor = new Stub3D(new FontDocument());
        var view = editor.View;
        Assert.Equal(InputCode.None, editor.ViewDragButton);
        view.Orbit.BeginDrag(View3DAction.Look, InputCode.MouseRight);
        Assert.Equal(InputCode.MouseRight, view.DragButton);
        Assert.Equal(InputCode.MouseRight, editor.ViewDragButton);
        view.Orbit.BeginFly();
        view.EndDrags();
        Assert.False(view.Orbit.IsDragging);
        Assert.False(view.Orbit.IsFlying);
        Assert.Equal(InputCode.None, editor.ViewDragButton);

        view.Orbit.BeginDrag(View3DAction.Orbit, InputCode.MouseLeft);
        Assert.Equal(InputCode.MouseLeft, editor.ViewDragButton);
        view.Dispose();
        Assert.Equal(InputCode.None, view.DragButton);
    }
}
