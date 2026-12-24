//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The workspace's left and right mouse drags (Workspace.UpdateMouse), one owner per button:
//
//    press       a left or right press the workspace takes, unless another owner's drag holds
//                that button (the active editor's view: a 3D view's look, orbit, pan or dolly,
//                DocumentEditor.ViewDragButton). Only a press it took becomes its drag, and only
//                a right press it took is a right click (the context menu, RightPressTaken). A
//                button held across a change of owner (Tab during a look) is nobody's here
//                until it is pressed again: no drag from a stale press point.
//    drag        the press's button still down and the mouse MinDistance from the press.
//    end         the button's release, or the button simply up (a release someone else
//                consumed, as a look does; one never delivered: the window lost focus), or
//                another owner's drag taking the button; Cancel (entering or leaving an editor)
//                drops everything at once.
//
//  Input is NoZ's: the button states of this frame (Input.WasButtonPressed / Released, and the
//  raw state, which no consume hides).
//

using System.Numerics;

namespace NoZ.Editor;

public struct MouseDragTracker
{
    // The press this frame was taken (PressPosition is where), a drag began, a drag ended.
    public bool Pressed { get; private set; }
    public bool Started { get; private set; }
    public bool Ended { get; private set; }
    // The button of the press taken and not yet a drag, or None.
    public InputCode PressButton { get; private set; }
    // The button of the drag running, or None.
    public InputCode Button { get; private set; }
    public readonly bool IsDragging => Button != InputCode.None;
    public Vector2 PressPosition { get; private set; }
    // A right press the workspace took, until the frame after its release: that release is a
    // right click unless it ended a drag (Ended).
    public bool RightPressTaken { get; private set; }

    // One frame: the mouse (window pixels), the button another owner's drag holds (None: none)
    // and how far a press moves before it is a drag.
    public void Update(Vector2 mouse, InputCode heldElsewhere, float minDistance)
    {
        Pressed = false;
        Started = false;
        Ended = false;

        if (IsDragging && Button == heldElsewhere)
            End();
        if (PressButton != InputCode.None && (PressButton == heldElsewhere || !Input.IsButtonDownRaw(PressButton)))
            PressButton = InputCode.None;
        // Kept through its release's frame (Workspace's context menu reads it then), dropped after.
        if (RightPressTaken && (heldElsewhere == InputCode.MouseRight ||
                                !Input.IsButtonDownRaw(InputCode.MouseRight) && !Input.WasButtonReleasedRaw(InputCode.MouseRight)))
            RightPressTaken = false;

        if (IsDragging)
        {
            if (Input.WasButtonReleased(Button, InputScope.All) || !Input.IsButtonDownRaw(Button))
                End();
            return;
        }

        var pressed =
            Input.WasButtonPressed(InputCode.MouseLeft) && heldElsewhere != InputCode.MouseLeft ? InputCode.MouseLeft :
            Input.WasButtonPressed(InputCode.MouseRight, InputScope.All) && heldElsewhere != InputCode.MouseRight ? InputCode.MouseRight :
            InputCode.None;
        if (pressed != InputCode.None)
        {
            PressButton = pressed;
            PressPosition = mouse;
            Pressed = true;
            if (pressed == InputCode.MouseRight) RightPressTaken = true;
            return;
        }

        var down = PressButton switch
        {
            InputCode.MouseLeft => Input.IsButtonDown(InputCode.MouseLeft),
            InputCode.MouseRight => Input.IsButtonDown(InputCode.MouseRight, InputScope.All),
            _ => false,
        };
        if (down && Vector2.Distance(mouse, PressPosition) >= minDistance)
        {
            Button = PressButton;
            PressButton = InputCode.None;
            Started = true;
        }
    }

    // Everything dropped: the drag (Ended, as a drag let go: no click after it), the press taken.
    public void Cancel()
    {
        if (IsDragging) End();
        PressButton = InputCode.None;
        RightPressTaken = false;
    }

    private void End()
    {
        Button = InputCode.None;
        Started = false;
        Ended = true;
    }
}
