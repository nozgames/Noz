//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The seam for a tool that takes the application's frames for a while (annotation mode,
//  NoZ.Diagnostics' Annotate): it draws its own UI over a frozen picture and hears the input,
//  while the application's Update, UpdateUI and LateUpdate are not called. The tool is a separate
//  assembly that registers these function pointers; without one nothing here does anything. A
//  shipping build (no NOZ_DIAGNOSTICS) doesn't have this class, so each call is under #if too:
//  one that isn't doesn't compile there.
//
//    OnBegin     every frame, once the platform's events and PreFrame's work (fed input) are in and
//                before anything is drawn: the tool's key
//    OnDraw      in place of the application while Active, between UI.Begin and UI.End
//    OnDrawOver  over the application's own frame while not Active, after its UI (a notice)
//    OnEnd       every frame, after it went to the GPU and before the diagnostics' requests: the
//                only place to call Take and GiveBack
//
//  Take puts aside what frames without the application would spoil (its UI's state, the clock,
//  the buttons it saw down, the relative mouse, an open popup's input scope) and GiveBack puts it
//  back, so the application's next frame follows its last one. Take and GiveBack allocate; the
//  rest does nothing per frame without a tool.
//

#if NOZ_DIAGNOSTICS

namespace NoZ;

public static unsafe class ToolFrame
{
    public static delegate*<void> OnBegin;
    public static delegate*<void> OnDraw;
    public static delegate*<void> OnDrawOver;
    public static delegate*<void> OnEnd;

    private static InputScope _scope;
    private static bool _relativeMouse;
    private static Color _clearColor;

    public static bool Active { get; private set; }
    // The tool's own input: what it must ask Input with while Active.
    public static InputScope Scope => _scope;

    // The tool is drawing with the mouse: its UI doesn't see the button, wherever the drag goes.
    public static bool MouseTaken;

    internal static void Begin()
    {
        if (OnBegin != null) OnBegin();
    }

    internal static void Draw()
    {
        // The application's fixed steps are not owed later (GiveBack puts its accumulator back).
        while (Time.ConsumeFixedStep()) { }
        UI.ProcessInput();
        UI.Begin();
        if (OnDraw != null) OnDraw();
        UI.End();
        Cursor.Update();
    }

    internal static void DrawOver()
    {
        if (OnDrawOver != null) OnDrawOver();
    }

    internal static void End()
    {
        if (OnEnd != null) OnEnd();
    }

    public static void Take()
    {
        if (Active) return;
        Active = true;
        _relativeMouse = Input.IsRelativeMouseMode;
        if (_relativeMouse) Input.SetRelativeMouseMode(false);
        _clearColor = Graphics.ClearColor;
        _scope = Input.BeginTool();
        UI.Suspend();
        Time.Suspend();
    }

    public static void GiveBack()
    {
        if (!Active) return;
        Active = false;
        MouseTaken = false;
        Time.Resume();
        UI.Resume();
        Input.EndTool(_scope);
        _scope = default;
        Graphics.ClearColor = _clearColor;
        // Only with the focus: without it the application had let the mouse go by now.
        if (_relativeMouse && Application.HasFocus) Input.SetRelativeMouseMode(true);
        _relativeMouse = false;
    }
}

#endif
