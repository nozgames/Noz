//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public readonly struct InputScope
{
    public static readonly InputScope All = new(0);

    internal readonly int _id;

    internal InputScope(int id) => _id = id;
}

internal struct InputButton
{
    public bool Physical;
    public bool Logical;
    public bool Pressed;
    public bool Released;
    public bool Repeat;
    public bool Consumed;
    public float HeldTime;
}

public static class Input
{
    private static readonly InputButton[] Buttons = new InputButton[(int)InputCode.Count];
    private static readonly float[] AxisState = new float[(int)InputCode.Count];

    private static int _nextScopeId = 1;
    private static readonly Stack<int> _scopeStack = new();

    private const float RepeatDelay = 0.4f;
    private const float RepeatInterval = 0.05f;

    private static float _scrollX;
    private static float _scrollY;
    private static string _textInput = string.Empty;
    private static readonly List<Vector2> _penMoveSamples = new();

    // The device last used (the gamepad or the keyboard and mouse): a gamepad button, a stick
    // pushed past PadStickWake or a trigger past PadTriggerWake makes it the pad; a key, a mouse
    // button, the wheel or the mouse moved over MouseWakePixels makes it the keyboard. A resting
    // mouse's jitter changes nothing, and neither does a stick that never comes back to the middle:
    // a push counts from the nearest to it the stick has been since the keys were last used
    // (_axisRest). A pad unplugged hands it back to the keys.
    public static bool IsGamePad { get; private set; }
    public static int DeviceChanges { get; private set; }       // how often it changed (diagnostics)
    public static bool GamepadConnected { get; private set; }
    public static int GamepadDisconnects { get; private set; }  // pads unplugged since the start
    public const float PadStickWake = 0.3f;
    public const float PadTriggerWake = 0.25f;
    public const float MouseWakePixels = 3f;

    private static void SetDevice(bool pad)
    {
        if (IsGamePad == pad) return;
        IsGamePad = pad;
        DeviceChanges++;
        if (!pad) Array.Copy(AxisState, _axisRest, AxisState.Length);
    }

    private static readonly float[] _axisRest = new float[(int)InputCode.Count];

    // The pad in use as it is now, later than this frame's events (IPlatform.ReadGamepad): a game
    // reads its sticks and held buttons here at the moment it makes its input of them. Menus keep
    // to the events. One fed by hand comes before a real one.
    public static bool ReadGamepad(out GamepadReport report)
    {
        if (!VirtualGamepad.Connected)
            return Application.Platform.ReadGamepad(out report);
        report = VirtualGamepad.Report;
        return true;
    }

    public static GamepadKind GamepadKind => VirtualGamepad.Connected ? VirtualGamepad.Kind : Application.Platform.GamepadKind;

    // The pad's motors, 0..1 (the slow heavy one, the quick light one): every frame they run.
    public static void SetGamepadRumble(float low, float high)
    {
        if (VirtualGamepad.Connected) VirtualGamepad.Rumble(low, high);
        else Application.Platform.SetGamepadRumble(low, high);
    }

    // Alt+Enter, the full screen key (FullscreenKey on: an application that takes it). The press
    // is eaten here, before anything reads the keys: Enter is neither pressed, repeated nor
    // released for the application (no menu button pressed, nothing sent to the game), and Alt
    // stays as it was. Holding the keys counts once, also when the window loses the keyboard for
    // a moment as it changes (a Mac). FullscreenKeyPresses counts every press, so a reader
    // compares it with the count it last saw (no frame's flag to be cleared under it).
    public static bool FullscreenKey { get; set; }
    public static int FullscreenKeyPresses { get; private set; }
    private static bool _fullscreenEnterHeld;

    // True when the key event is Alt+Enter's (counted or eaten).
    private static bool FullscreenKeyEvent(in PlatformEvent evt)
    {
        if (evt.KeyCode != InputCode.KeyEnter) return false;
        if (evt.Type == PlatformEventType.KeyUp)
        {
            if (!_fullscreenEnterHeld) return false;
            _fullscreenEnterHeld = false;
            return true;
        }

        if (_fullscreenEnterHeld && evt.KeyRepeat) return true;
        _fullscreenEnterHeld = false;       // a new press: the last one's release went elsewhere
        if (!FullscreenKey || Buttons[(int)InputCode.KeyEnter].Physical) return false;     // Enter first, then Alt: Enter's
        if (!Buttons[(int)InputCode.KeyLeftAlt].Physical && !Buttons[(int)InputCode.KeyRightAlt].Physical) return false;

        _fullscreenEnterHeld = true;
#if NOZ_DIAGNOSTICS
        if (ToolFrame.Active) return true;  // a tool has the frames: nobody would act on it until it is done
#endif
        FullscreenKeyPresses++;
        return true;
    }

    // Buttons held by SetVirtualButton (the game's own presses: a pad button acting as a key).
    private static readonly bool[] _virtualHeld = new bool[(int)InputCode.Count];

    public static void Init()
    {
    }

    public static void Shutdown()
    {
    }

    public static InputScope PushScope()
    {
        var scope = new InputScope(_nextScopeId++);
        _scopeStack.Push(scope._id);

        // Inherit current button state by marking physically held buttons as pressed
        // so the new scope sees them as initial presses
        for (var i = 0; i < (int)InputCode.Count; i++)
        {
            if (Buttons[i].Physical && !Buttons[i].Consumed)
                Buttons[i].Pressed = true;
        }

        return scope;
    }

    public static void PopScope(InputScope scope)
    {
        if (_scopeStack.Count > 0 && _scopeStack.Peek() == scope._id)
        {
            _scopeStack.Pop();

            // Consume all pressed buttons to prevent leaking through to outer scope
            for (var i = 0; i < (int)InputCode.Count; i++)
            {
                if (Buttons[i].Pressed)
                    Buttons[i].Consumed = true;
            }
        }
    }

    private static bool CheckScope(InputScope scope) =>
        scope._id == 0 || (_scopeStack.Count > 0 && _scopeStack.Peek() == scope._id);

    public static void BeginFrame()
    {
        RelativeMouseDelta = Vector2.Zero;
        _scrollX = 0;
        _scrollY = 0;
        _textInput = string.Empty;
        _penMoveSamples.Clear();

        for (var i = 0; i < (int)InputCode.Count; i++)
        {
            Buttons[i].Pressed = false;
            Buttons[i].Released = false;
            Buttons[i].Repeat = false;

            // Clear consumed flags for buttons that are physically released
            if (Buttons[i].Consumed && !Buttons[i].Physical)
                Buttons[i].Consumed = false;
        }

#if NOZ_DIAGNOSTICS
        if (_releaseAfterTool != null) ReleaseAfterTool();
#endif
    }

#if NOZ_DIAGNOSTICS
    // A tool that takes the application's frames (ToolFrame): its own scope on top, whatever else
    // is open, and every button now down used up (not a press for the tool). When it gives the
    // frames back, what is down is used up until it is let go, so no press or held key of the
    // tool's reaches the application, and what the application last saw down (a drag's button)
    // is released for it in its first frame.
    private static bool[]? _heldBeforeTool;
    private static bool[]? _releaseAfterTool;

    internal static InputScope BeginTool()
    {
        _heldBeforeTool = new bool[Buttons.Length];
        for (var i = 0; i < Buttons.Length; i++)
            _heldBeforeTool[i] = Buttons[i].Logical;
        UseUpButtons();
        var scope = new InputScope(_nextScopeId++);
        _scopeStack.Push(scope._id);
        ReleaseMouseCapture();
        return scope;
    }

    internal static void EndTool(InputScope scope)
    {
        if (_scopeStack.Count > 0 && _scopeStack.Peek() == scope._id)
            _scopeStack.Pop();
        UseUpButtons();
        _releaseAfterTool = _heldBeforeTool;
        _heldBeforeTool = null;
        _textInput = string.Empty;
        ConsumeScroll();
        RelativeMouseDelta = Vector2.Zero;
    }

    private static void UseUpButtons()
    {
        for (var i = 0; i < Buttons.Length; i++)
        {
            ref var btn = ref Buttons[i];
            btn.Pressed = btn.Released = btn.Repeat = btn.Logical = false;
            btn.Consumed = btn.Physical;
        }
    }

    private static void ReleaseAfterTool()
    {
        for (var i = 0; i < Buttons.Length; i++)
            if (_releaseAfterTool![i]) Buttons[i].Released = true;
        _releaseAfterTool = null;
    }
#endif

    public static void Update()
    {
        UpdateRepeat();
    }

    private static void UpdateRepeat()
    {
        for (var i = 0; i < (int)InputCode.Count; i++)
        {
            ref var btn = ref Buttons[i];

            if (!btn.Logical)
            {
                btn.HeldTime = 0;
                continue;
            }

            var prevTime = btn.HeldTime;
            btn.HeldTime += Time.DeltaTime;

            if (prevTime < RepeatDelay)
            {
                if (btn.HeldTime >= RepeatDelay)
                    btn.Repeat = true;
            }
            else
            {
                var prevRepeats = (int)((prevTime - RepeatDelay) / RepeatInterval);
                var newRepeats = (int)((btn.HeldTime - RepeatDelay) / RepeatInterval);
                if (newRepeats > prevRepeats)
                    btn.Repeat = true;
            }
        }
    }

    private static void HandleButtonDown(InputCode code)
    {
        ref var btn = ref Buttons[(int)code];
        // Used up, then let go and pressed again before the next frame (a slow one): a new press.
        if (btn.Consumed && !btn.Physical && btn.Released)
            btn.Consumed = btn.Released = false;
        btn.Physical = true;
        if (btn.Consumed)
            return;

        if (!btn.Logical)
            btn.Pressed = true;
        
        btn.Logical = true;
    }

    private static void HandleButtonUp(InputCode code)
    {
        ref var btn = ref Buttons[(int)code];
        btn.Physical = false;
        btn.Logical = false;
        btn.Released = true;
    }

    // A press the game makes itself (a pad button standing in for a key in this context: B for
    // Esc in a menu, X for E at a prompt): down and up as the key would be, consumed as it would
    // be, and never a change of device. Call it every frame with what should be held.
    public static void SetVirtualButton(InputCode code, bool down)
    {
        ref var held = ref _virtualHeld[(int)code];
        if (down == held) return;
        held = down;
        if (down) HandleButtonDown(code);
        else HandleButtonUp(code);
    }

    public static bool IsVirtualButtonHeld(InputCode code) => _virtualHeld[(int)code];

    private static bool IsPadAxisWake(InputCode axis, float value)
    {
        ref var rest = ref _axisRest[(int)axis];
        if (MathF.Abs(value) < MathF.Abs(rest)) rest = value;
        return MathF.Abs(value - rest) > (axis is InputCode.GamepadLeftTrigger or InputCode.GamepadRightTrigger ? PadTriggerWake : PadStickWake);
    }

    public static void ProcessEvent(PlatformEvent evt)
    {
        switch (evt.Type)
        {
            case PlatformEventType.KeyDown:
                SetDevice(false);
                if (FullscreenKeyEvent(evt)) break;
                if (evt.KeyCode != InputCode.None)
                    HandleButtonDown(evt.KeyCode);
                break;

            case PlatformEventType.KeyUp:
                if (FullscreenKeyEvent(evt)) break;
                if (evt.KeyCode != InputCode.None)
                    HandleButtonUp(evt.KeyCode);
                break;

            case PlatformEventType.TextInput:
                if (!string.IsNullOrEmpty(evt.Text))
                    _textInput += evt.Text;
                break;

            case PlatformEventType.MouseButtonDown:
                SetDevice(false);
                if (evt.MouseButton != InputCode.None)
                    HandleButtonDown(evt.MouseButton);

                if (evt.ClickCount == 2 &&
                    evt.MouseButton == InputCode.MouseLeft &&
                    !Buttons[(int)InputCode.MouseLeftDoubleClick].Consumed)
                    Buttons[(int)InputCode.MouseLeftDoubleClick].Pressed = true;
                break;

            case PlatformEventType.MouseButtonUp:
                if (evt.MouseButton != InputCode.None)
                    HandleButtonUp(evt.MouseButton);

                Buttons[(int)InputCode.MouseLeftDoubleClick].Logical = false;

                // Auto-release capture when all mouse buttons are released (no platform: input
                // fed by a test)
                if (Application.Platform != null && Application.Platform.IsMouseCaptured &&
                    !Buttons[(int)InputCode.MouseLeft].Physical &&
                    !Buttons[(int)InputCode.MouseRight].Physical &&
                    !Buttons[(int)InputCode.MouseMiddle].Physical)
                {
                    Application.Platform.SetMouseCapture(false);
                }
                break;

            case PlatformEventType.MouseMove:
                if (Vector2.DistanceSquared(evt.MousePosition, MousePosition) > MouseWakePixels * MouseWakePixels)
                    SetDevice(false);
                MousePosition = evt.MousePosition;
                break;

            case PlatformEventType.MouseRelativeMove:
                if (evt.MouseDelta.LengthSquared() > MouseWakePixels * MouseWakePixels)
                    SetDevice(false);
                if (IsRelativeMouseMode)
                    RelativeMouseDelta += evt.MouseDelta;
                break;

            case PlatformEventType.WindowUnfocus:
                // Key-up events can be lost after Alt-Tab or browser blur.
                for (var i = 0; i < Buttons.Length; i++)
                {
                    var wasDown = Buttons[i].Physical || Buttons[i].Logical;
                    Buttons[i] = default;
                    Buttons[i].Released = wasDown;
                }
                Array.Clear(AxisState);
                SetRelativeMouseMode(false);
                ReleaseMouseCapture();
                break;

            case PlatformEventType.PenDown:
                HandleButtonDown(InputCode.Pen);
                PenPosition = evt.PenPosition;
                _penMoveSamples.Add(evt.PenPosition);
                break;

            case PlatformEventType.PenUp:
                HandleButtonUp(InputCode.Pen);
                break;

            case PlatformEventType.PenMove:
                PenPosition = evt.PenPosition;
                _penMoveSamples.Add(evt.PenPosition);
                break;

            case PlatformEventType.MouseScroll:
                if (evt.ScrollX != 0f || evt.ScrollY != 0f)
                    SetDevice(false);
                _scrollX = evt.ScrollX;
                _scrollY = evt.ScrollY;
                break;

            case PlatformEventType.GamepadButtonDown:
                SetDevice(true);
                GamepadConnected = true;
                if (evt.GamepadButton != InputCode.None)
                {
                    ref var btn = ref Buttons[(int)evt.GamepadButton];
                    btn.Physical = true;
                    if (!btn.Logical)
                        btn.Pressed = true;
                    btn.Logical = true;
                }
                break;

            case PlatformEventType.GamepadButtonUp:
                if (evt.GamepadButton != InputCode.None)
                {
                    ref var btn = ref Buttons[(int)evt.GamepadButton];
                    btn.Physical = false;
                    btn.Logical = false;
                    btn.Released = true;
                }
                break;

            case PlatformEventType.GamepadAxis:
                if (evt.GamepadAxis != InputCode.None)
                {
                    if (IsPadAxisWake(evt.GamepadAxis, evt.AxisValue))
                    {
                        SetDevice(true);
                        GamepadConnected = true;
                    }
                    AxisState[(int)evt.GamepadAxis] = evt.AxisValue;

                    switch (evt.GamepadAxis)
                    {
                        case InputCode.GamepadLeftStickX:
                            SetAxisButton(InputCode.GamepadLeftStickLeft, evt.AxisValue < -0.5f);
                            SetAxisButton(InputCode.GamepadLeftStickRight, evt.AxisValue > 0.5f);
                            break;
                        case InputCode.GamepadLeftStickY:
                            SetAxisButton(InputCode.GamepadLeftStickUp, evt.AxisValue < -0.5f);
                            SetAxisButton(InputCode.GamepadLeftStickDown, evt.AxisValue > 0.5f);
                            break;
                        case InputCode.GamepadLeftTrigger:      // 0..1 as the platform says it
                            SetAxisButton(InputCode.GamepadLeftTriggerButton, evt.AxisValue > 0.5f);
                            break;
                        case InputCode.GamepadRightTrigger:
                            SetAxisButton(InputCode.GamepadRightTriggerButton, evt.AxisValue > 0.5f);
                            break;
                    }
                }
                break;

            case PlatformEventType.GamepadConnected:
                GamepadConnected = true;
                break;

            case PlatformEventType.GamepadDisconnected:
                // What it held was let go of before this (the platform's last report); the keys
                // take over.
                if (GamepadConnected) GamepadDisconnects++;
                GamepadConnected = false;
                SetDevice(false);
                break;

            case PlatformEventType.WindowFocus:
                for (var i = 0; i < (int)InputCode.Count; i++)
                {
                    if (Buttons[i].Logical)
                        Buttons[i].Consumed = true;
                }
                break;
        }
    }

    private static void SetAxisButton(InputCode code, bool active)
    {
        ref var btn = ref Buttons[(int)code];
        if (active && !btn.Logical)
        {
            btn.Physical = true;
            btn.Pressed = true;
            btn.Logical = true;
        }
        else if (!active && btn.Logical)
        {
            btn.Physical = false;
            btn.Logical = false;
            btn.Released = true;
        }
    }

    public static bool IsButtonDownRaw(InputCode code) => Buttons[(int)code].Physical;
    public static bool WasButtonPressedRaw(InputCode code) => Buttons[(int)code].Pressed;
    public static bool WasButtonReleasedRaw(InputCode code) => Buttons[(int)code].Released;
    public static bool WasButtonRepeatRaw(InputCode code) => Buttons[(int)code].Repeat;

    internal static float GetAxisValue(InputCode code)
    {
        return code switch
        {
            InputCode.MouseX => MousePosition.X,
            InputCode.MouseY => MousePosition.Y,
            InputCode.MouseScrollX => _scrollX,
            InputCode.MouseScrollY => _scrollY,
            _ => AxisState[(int)code]
        };
    }

    public static bool IsButtonDown(InputCode code) =>
        _scopeStack.Count == 0 && Buttons[(int)code].Logical;
    public static bool IsButtonDown(InputCode code, InputScope scope) =>
        CheckScope(scope) && Buttons[(int)code].Logical;

    public static bool WasButtonPressed(InputCode code) =>
        _scopeStack.Count == 0 && Buttons[(int)code].Pressed && !Buttons[(int)code].Consumed;
    public static bool WasButtonPressed(InputCode code, InputScope scope) =>
        CheckScope(scope) && Buttons[(int)code].Pressed && !Buttons[(int)code].Consumed;
    public static bool WasButtonPressed(InputCode code, bool allowRepeat) =>
        _scopeStack.Count == 0 && (Buttons[(int)code].Pressed || (allowRepeat && Buttons[(int)code].Repeat)) && !Buttons[(int)code].Consumed;
    public static bool WasButtonPressed(InputCode code, bool allowRepeat, InputScope scope) =>
        CheckScope(scope) && (Buttons[(int)code].Pressed || (allowRepeat && Buttons[(int)code].Repeat)) && !Buttons[(int)code].Consumed;

    public static bool WasButtonReleased(InputCode code) =>
        _scopeStack.Count == 0 && Buttons[(int)code].Released && !Buttons[(int)code].Consumed;
    public static bool WasButtonReleased(InputCode code, InputScope scope) =>
        CheckScope(scope) && Buttons[(int)code].Released && !Buttons[(int)code].Consumed;

    public static bool WasAnyButtonPressed()
    {
        if (_scopeStack.Count != 0)
            return false;

        for (var i = 1; i < (int)InputCode.Count; i++)
        {
            if (((InputCode)i).IsButton() && Buttons[i].Pressed && !Buttons[i].Consumed)
                return true;
        }
        return false;
    }

    public static float GetAxis(InputCode code) =>
        _scopeStack.Count == 0 ? GetAxisValue(code) : 0f;
    public static float GetAxis(InputCode code, InputScope scope) =>
        CheckScope(scope) ? GetAxisValue(code) : 0f;

    // Everything let go of, the axes at rest, nothing pressed: input fed by a test starts from here.
    public static void Clear()
    {
        Array.Clear(Buttons);
        Array.Clear(AxisState);
        Array.Clear(_virtualHeld);
        _fullscreenEnterHeld = false;
        _penMoveSamples.Clear();
        MousePosition = default;
        RelativeMouseDelta = Vector2.Zero;
        _scrollX = _scrollY = 0;
        _textInput = string.Empty;
        IsGamePad = false;
    }

    public static void ConsumeButton(InputCode code)
    {
        ref var btn = ref Buttons[(int)code];
        btn.Pressed = false;
        btn.Released = false;
        btn.Logical = false;
        btn.Consumed = true;
    }

    public static void ConsumeScroll()
    {
        _scrollX = 0;
        _scrollY = 0;
    }

    public static bool IsShiftDown() => IsButtonDown(InputCode.KeyLeftShift) || IsButtonDown(InputCode.KeyRightShift);
    public static bool IsShiftDown(InputScope scope) => IsButtonDown(InputCode.KeyLeftShift, scope) || IsButtonDown(InputCode.KeyRightShift, scope);
    public static bool IsCtrlDown() => IsButtonDown(InputCode.KeyLeftCtrl) || IsButtonDown(InputCode.KeyRightCtrl);
    public static bool IsCtrlDown(InputScope scope) => IsButtonDown(InputCode.KeyLeftCtrl, scope) || IsButtonDown(InputCode.KeyRightCtrl, scope);
    public static bool IsSnapModifierDown() => IsCtrlDown() || Touch.IsSnapModifier;
    public static bool IsSnapModifierDown(InputScope scope) => IsCtrlDown(scope) || Touch.IsSnapModifier;
    public static bool IsAltDown() => IsButtonDown(InputCode.KeyLeftAlt) || IsButtonDown(InputCode.KeyRightAlt);
    public static bool IsAltDown(InputScope scope) => IsButtonDown(InputCode.KeyLeftAlt, scope) || IsButtonDown(InputCode.KeyRightAlt, scope);
    public static bool IsSuperDown() => IsButtonDown(InputCode.KeyLeftSuper) || IsButtonDown(InputCode.KeyRightSuper);
    public static bool IsSuperDown(InputScope scope) => IsButtonDown(InputCode.KeyLeftSuper, scope) || IsButtonDown(InputCode.KeyRightSuper, scope);

    public static string GetTextInput() => _scopeStack.Count == 0 ? _textInput : string.Empty;
    public static string GetTextInput(InputScope scope) => CheckScope(scope) ? _textInput : string.Empty;

    public static Vector2 MousePosition { get; private set; }

    public static void SetMousePosition(Vector2 position)
    {
        Application.Platform.SetMousePosition(position);
        MousePosition = position;
    }

    /// <summary>Accumulated relative motion this frame, in logical window pixels.</summary>
    public static Vector2 RelativeMouseDelta { get; private set; }
    public static bool IsRelativeMouseMode => Application.Platform.IsRelativeMouseMode;
    public static void SetRelativeMouseMode(bool enabled)
    {
        RelativeMouseDelta = Vector2.Zero;
        Application.Platform.SetRelativeMouseMode(enabled);
    }
    public static Vector2 PenPosition { get; private set; }

    // All pen positions received this frame, in order. Used by stroke tools
    // that need to reconstruct paths without losing intermediate samples.
    public static ReadOnlySpan<Vector2> PenMoveSamples => CollectionsMarshal.AsSpan(_penMoveSamples);

    public static bool MouseInWindow => Application.Platform.IsMouseInWindow;

    public static bool IsMouseCaptured => Application.Platform.IsMouseCaptured;

    public static void CaptureMouse() => Application.Platform.SetMouseCapture(true);

    public static void ReleaseMouseCapture() => Application.Platform.SetMouseCapture(false);
}
