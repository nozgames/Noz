//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A modal tool in the shared 3D view (the mesh editor's knife): while one runs it owns the
//  view's keys and clicks, as Blender's modal operators do, and the view still navigates.
//
//    input       ModalPresses: every key pressed this frame, and every mouse button pressed over
//                the scene, goes to the tool and is consumed (no command, click or drag sees it),
//                but the view's own navigation: the Look / Orbit / Pan / Zoom drags and the
//                wheel, and the view keys (Home, F and numpad ., the numpad views, numpad 5,
//                Shift+Z, Alt+Z), which pass on to the view and its commands as usual. A look's
//                button clicked (Unreal's right button, let go without looking or flying:
//                OrbitView.TakeClick) goes to the tool as that button's press, on its release (the
//                knife's right-click cancel). Buttons over the toolbar or a panel are left to the UI.
//    frame       View.UpdateInput runs the tool's UpdateModal, then the navigation; the editor
//                draws it with DrawModal after its overlays; the toolbar shows its HeaderText.
//    ending      the tool calls EndModal; Cancel (the view's Dispose, another tool) ends it
//                without changing anything.
//
//  The transform (View3D.Transform.cs) is its own modal: it takes every key and click.
//

namespace NoZ.Editor.Graphics3D;

public interface IView3DModal
{
    // The toolbar's text while it runs.
    string HeaderText { get; }
    // A frame's input (View3D.ModalPresses) and state.
    void UpdateModal();
    void DrawModal();
    // Ended from outside: nothing it would have done is done.
    void CancelModal();
}

public sealed partial class View3D
{
    private static readonly InputCode[] ModalButtons = [InputCode.MouseLeft, InputCode.MouseRight, InputCode.MouseMiddle, InputCode.MouseButton4, InputCode.MouseButton5];

    // What passes a modal tool by: the view's navigation keys (their commands still run).
    private static readonly View3DAction[] NavigationKeys =
    [
        View3DAction.FrameAll, View3DAction.FrameSelected, View3DAction.ViewFront, View3DAction.ViewBack,
        View3DAction.ViewRight, View3DAction.ViewLeft, View3DAction.ViewTop, View3DAction.ViewBottom,
        View3DAction.ToggleOrthographic, View3DAction.ToggleWireframe, View3DAction.ToggleXRay,
    ];

    private static readonly View3DAction[] NavigationDrags = [View3DAction.Orbit, View3DAction.Pan, View3DAction.Zoom, View3DAction.Look];

    public IView3DModal? Modal { get; private set; }
    public bool IsModal => Modal != null;

    // Starts a modal tool (false: a transform or another tool is running).
    public bool BeginModal(IView3DModal modal)
    {
        if (IsTransforming || Modal != null) return false;
        Modal = modal;
        return true;
    }

    public void EndModal(IView3DModal modal)
    {
        if (Modal == modal) Modal = null;
    }

    public void CancelModal()
    {
        if (Modal is not { } modal) return;
        Modal = null;
        modal.CancelModal();
    }

    public void DrawModal() => Modal?.DrawModal();

    // The keys and buttons pressed this frame that are the tool's (see above), consumed after
    // `handle` sees them, in order: buttons first, then keys.
    public void ModalPresses(Action<InputCode> handle) => ModalPresses(Orbit, IsOverScene, handle);

    // The same for a view's orbit with the mouse over its scene or not (tests).
    public static void ModalPresses(OrbitView orbit, bool overScene, Action<InputCode> handle)
    {
        if (overScene)
            foreach (var button in ModalButtons)
            {
                if (!Input.WasButtonPressed(button, InputScope.All) || IsNavigation(button)) continue;
                Input.ConsumeButton(button);
                handle(button);
            }
        // A look's button clicked last frame (its release): the tool's, as a press.
        if (orbit.TakeClick(out var clicked)) handle(clicked);
        for (var code = InputCode.KeyA; code <= InputCode.KeyNumpadDivide; code++)
        {
            if (IsModifier(code) || !Input.WasButtonPressed(code, InputScope.All) || IsNavigation(code)) continue;
            Input.ConsumeButton(code);
            handle(code);
        }
    }

    private static bool IsModifier(InputCode code) => code is InputCode.KeyLeftShift or InputCode.KeyRightShift or
        InputCode.KeyLeftCtrl or InputCode.KeyRightCtrl or InputCode.KeyLeftAlt or InputCode.KeyRightAlt or
        InputCode.KeyLeftSuper or InputCode.KeyRightSuper;

    private static bool IsNavigation(InputCode code)
    {
        foreach (var action in code.IsMouse() ? NavigationDrags : NavigationKeys)
            if (View3DControls.Matches(action, code)) return true;
        return false;
    }

    // While a modal tool runs: its input, then the view's navigation.
    private void UpdateModalInput()
    {
        Modal!.UpdateModal();
        UpdateNavigationInput();
        var over = IsOverScene;
        if (over && Options.CrosshairCursor) EditorCursor.SetCrosshair();
        UpdateOrbitInput(over, leftOrbits: false);
    }
}
