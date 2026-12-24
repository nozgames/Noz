//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The keyboard, text and the mouse, as the window's messages have them.
//
//  A key is known by where it is on the keyboard (its scan code), whatever the layout: KeyW is
//  the key left of E's place on a US keyboard, so WASD is the same four keys on AZERTY. What a
//  key types is text and comes separately (WM_CHAR), worked out by the layout, dead keys and
//  AltGr included.
//
//  Relative mouse mode (the FPS camera): the mouse's own counts come as raw input (WM_INPUT,
//  no acceleration, as the device reports them), the cursor is hidden and held at the middle
//  of the client area (ClipCursor), and absolute moves are not reported. Buttons and the wheel
//  still come as the usual messages.
//

using System.Numerics;
using static NoZ.Platform.Windows.Win32;

namespace NoZ.Platform.Windows;

public unsafe partial class WindowsPlatform
{
    // ------------------------------------------------------------ keys and text

    private bool _leftShift, _rightShift;
    private char _highSurrogate;

    // One string per ASCII character, made once: typing (and WASD, which types too) allocates
    // nothing here.
    private static readonly string[] _asciiText = new string[128];

    private static void InitText()
    {
        for (var i = 0; i < _asciiText.Length; i++)
            _asciiText[i] ??= ((char)i).ToString();
    }

    private bool HandleInput(nint window, uint message, nuint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            // All four are answered here and never left to the system, which would make of them
            // the menu's keys (Alt, F10) and the window's (Alt+F4, done in Key).
            case WM_KEYDOWN:
            case WM_SYSKEYDOWN:
                Key(wParam, lParam, down: true);
                return true;

            case WM_KEYUP:
            case WM_SYSKEYUP:
                Key(wParam, lParam, down: false);
                return true;

            // A key's text, in UTF-16: a character outside the first plane comes as two
            // messages. Control characters (Enter, Backspace, Ctrl with a letter) are keys and
            // not text.
            case WM_CHAR:
            {
                var unit = (char)wParam;
                if (char.IsHighSurrogate(unit))
                {
                    _highSurrogate = unit;
                    return true;
                }

                if (char.IsLowSurrogate(unit))
                {
                    if (_highSurrogate != 0) Note(PlatformEvent.TextInputEvent(new string([_highSurrogate, unit])));
                    _highSurrogate = '\0';
                    return true;
                }

                _highSurrogate = '\0';
                if (unit >= ' ' && unit != 0x7F)
                    Note(PlatformEvent.TextInputEvent(unit < 128 ? _asciiText[unit] : unit.ToString()));
                return true;
            }

            // The same from a program that sends whole code points. Answering the question
            // "do you take these" with yes is what has it send them.
            case WM_UNICHAR:
            {
                if (wParam == UNICODE_NOCHAR)
                {
                    result = 1;
                    return true;
                }

                var point = (int)wParam;
                if (point >= ' ' && point != 0x7F && point <= 0x10FFFF && point is < 0xD800 or > 0xDFFF)
                    Note(PlatformEvent.TextInputEvent(point < 128 ? _asciiText[point] : char.ConvertFromUtf32(point)));
                return true;
            }

            // Alt with a key that types: the system would look for it in a menu, and beep.
            case WM_SYSCHAR:
                return true;

            case WM_MOUSEMOVE:
                MouseAt(lParam);
                return true;

            case WM_MOUSELEAVE:
                _trackingLeave = false;
                if (!IsMouseCaptured) _isMouseInWindow = false;
                return true;

            case WM_INPUT:
                RawInput(lParam);
                return false;   // the system cleans up after it

            case WM_LBUTTONDOWN: MouseButton(0, lParam, down: true); return true;
            case WM_LBUTTONUP: MouseButton(0, lParam, down: false); return true;
            case WM_MBUTTONDOWN: MouseButton(1, lParam, down: true); return true;
            case WM_MBUTTONUP: MouseButton(1, lParam, down: false); return true;
            case WM_RBUTTONDOWN: MouseButton(2, lParam, down: true); return true;
            case WM_RBUTTONUP: MouseButton(2, lParam, down: false); return true;

            // The two side buttons; which one is in the message. Answered with 1, as the system
            // asks of whoever takes them.
            case WM_XBUTTONDOWN:
            case WM_XBUTTONUP:
                MouseButton(((wParam >> 16) & 0xFFFF) == 2 ? 4 : 3, lParam, message == WM_XBUTTONDOWN);
                result = 1;
                return true;

            // A notch is 120; a wheel or a pad that turns smoothly sends less at a time. Up and
            // to the right are positive.
            case WM_MOUSEWHEEL:
                _wheelY += HighSigned(wParam) / (float)WHEEL_DELTA;
                return true;

            case WM_MOUSEHWHEEL:
                _wheelX += HighSigned(wParam) / (float)WHEEL_DELTA;
                return true;

            // Something else took the mouse while a button was held (the system's own loop,
            // another window): the release will not come here, so it is said now.
            case WM_CAPTURECHANGED:
                if (lParam != window) ReleaseHeldButtons();
                return true;
        }

        return false;
    }

    private void Key(nuint wParam, nint lParam, bool down)
    {
        var key = (int)wParam;
        var scan = (int)((lParam >> 16) & 0xFF);
        var extended = ((lParam >> 24) & 1) != 0;

        // A key that was made up by a program may come with no scan code: the layout says
        // which it would be.
        if (scan == 0)
        {
            var mapped = MapVirtualKeyW((uint)key, MAPVK_VK_TO_VSC_EX);
            scan = (int)(mapped & 0xFF);
            extended = (mapped & 0xFF00) == 0xE000;
        }

        // AltGr is sent as the left Ctrl key and then the right Alt key, at the same moment.
        // Only the Alt key was pressed: with the Ctrl taken as held, what AltGr types would be
        // read as a shortcut.
        if (key == VK_CONTROL && !extended && IsFollowedByAltGr()) return;

        // Alt+F4 closes the window, which the system would do were the key left to it.
        if (down && key == VK_F4 && ((lParam >> 29) & 1) != 0) _quitAsked = true;

        // A key an input method takes for itself is not the game's.
        if (key == VK_PROCESSKEY) return;

        var code = ScanToInputCode(scan, extended);
        if (code == InputCode.KeyLeftShift) _leftShift = down;
        if (code == InputCode.KeyRightShift) _rightShift = down;
        if (code != InputCode.None) Note(down ? PlatformEvent.KeyDown(code, repeat: ((lParam >> 30) & 1) != 0) : PlatformEvent.KeyUp(code));

        // With both Shift keys held the system says the release of one only: the other's is
        // said here once neither is down.
        if (!down && key == VK_SHIFT)
        {
            if (_leftShift && GetAsyncKeyState(VK_LSHIFT) >= 0)
            {
                _leftShift = false;
                Note(PlatformEvent.KeyUp(InputCode.KeyLeftShift));
            }

            if (_rightShift && GetAsyncKeyState(VK_RSHIFT) >= 0)
            {
                _rightShift = false;
                Note(PlatformEvent.KeyUp(InputCode.KeyRightShift));
            }
        }
    }

    private static bool IsFollowedByAltGr()
    {
        Msg next;
        var time = (uint)GetMessageTime();
        if (PeekMessageW(&next, 0, 0, 0, PM_NOREMOVE) == 0) return false;

        return next.Message is WM_KEYDOWN or WM_SYSKEYDOWN or WM_KEYUP or WM_SYSKEYUP
            && (int)next.WParam == VK_MENU && ((next.LParam >> 24) & 1) != 0 && next.Time == time;
    }

    // The engine's code for a key's place (scan code set 1, with whether it is one of the keys
    // added to the first keyboards: the arrows, the right Ctrl and Alt, the Windows keys). The
    // numeric pad's keys are their own codes whatever Num Lock is (its plain scan codes; the
    // arrows, Home, ... of the extended keys are the separate cluster); the made-up Shift the
    // system sends around a numeric pad key with Num Lock on (extended 0x2A / 0x36) is not a key.
    internal static InputCode ScanToInputCode(int scan, bool extended)
    {
        if (extended)
        {
            return scan switch
            {
                0x1C => InputCode.KeyEnter,          // the numeric pad's Enter
                0x1D => InputCode.KeyRightCtrl,
                0x35 => InputCode.KeyNumpadDivide,
                0x38 => InputCode.KeyRightAlt,
                0x47 => InputCode.KeyHome,
                0x48 => InputCode.KeyUp,
                0x49 => InputCode.KeyPageUp,
                0x4B => InputCode.KeyLeft,
                0x4D => InputCode.KeyRight,
                0x4F => InputCode.KeyEnd,
                0x50 => InputCode.KeyDown,
                0x51 => InputCode.KeyPageDown,
                0x52 => InputCode.KeyInsert,
                0x53 => InputCode.KeyDelete,
                0x5B => InputCode.KeyLeftSuper,
                0x5C => InputCode.KeyRightSuper,
                _ => InputCode.None
            };
        }

        return scan switch
        {
            0x01 => InputCode.KeyEscape,
            0x02 => InputCode.Key1,
            0x03 => InputCode.Key2,
            0x04 => InputCode.Key3,
            0x05 => InputCode.Key4,
            0x06 => InputCode.Key5,
            0x07 => InputCode.Key6,
            0x08 => InputCode.Key7,
            0x09 => InputCode.Key8,
            0x0A => InputCode.Key9,
            0x0B => InputCode.Key0,
            0x0C => InputCode.KeyMinus,
            0x0D => InputCode.KeyEquals,
            0x0E => InputCode.KeyBackspace,
            0x0F => InputCode.KeyTab,
            0x10 => InputCode.KeyQ,
            0x11 => InputCode.KeyW,
            0x12 => InputCode.KeyE,
            0x13 => InputCode.KeyR,
            0x14 => InputCode.KeyT,
            0x15 => InputCode.KeyY,
            0x16 => InputCode.KeyU,
            0x17 => InputCode.KeyI,
            0x18 => InputCode.KeyO,
            0x19 => InputCode.KeyP,
            0x1A => InputCode.KeyLeftBracket,
            0x1B => InputCode.KeyRightBracket,
            0x1C => InputCode.KeyEnter,
            0x1D => InputCode.KeyLeftCtrl,
            0x1E => InputCode.KeyA,
            0x1F => InputCode.KeyS,
            0x20 => InputCode.KeyD,
            0x21 => InputCode.KeyF,
            0x22 => InputCode.KeyG,
            0x23 => InputCode.KeyH,
            0x24 => InputCode.KeyJ,
            0x25 => InputCode.KeyK,
            0x26 => InputCode.KeyL,
            0x27 => InputCode.KeySemicolon,
            0x28 => InputCode.KeyQuote,
            0x29 => InputCode.KeyTilde,
            0x2A => InputCode.KeyLeftShift,
            0x2C => InputCode.KeyZ,
            0x2D => InputCode.KeyX,
            0x2E => InputCode.KeyC,
            0x2F => InputCode.KeyV,
            0x30 => InputCode.KeyB,
            0x31 => InputCode.KeyN,
            0x32 => InputCode.KeyM,
            0x33 => InputCode.KeyComma,
            0x34 => InputCode.KeyPeriod,
            0x35 => InputCode.KeySlash,
            0x36 => InputCode.KeyRightShift,
            0x38 => InputCode.KeyLeftAlt,
            0x39 => InputCode.KeySpace,
            0x3B => InputCode.KeyF1,
            0x3C => InputCode.KeyF2,
            0x3D => InputCode.KeyF3,
            0x3E => InputCode.KeyF4,
            0x3F => InputCode.KeyF5,
            0x40 => InputCode.KeyF6,
            0x41 => InputCode.KeyF7,
            0x42 => InputCode.KeyF8,
            0x43 => InputCode.KeyF9,
            0x44 => InputCode.KeyF10,
            0x57 => InputCode.KeyF11,
            0x58 => InputCode.KeyF12,
            0x37 => InputCode.KeyNumpadMultiply,
            0x47 => InputCode.KeyNumpad7,
            0x48 => InputCode.KeyNumpad8,
            0x49 => InputCode.KeyNumpad9,
            0x4A => InputCode.KeyNumpadMinus,
            0x4B => InputCode.KeyNumpad4,
            0x4C => InputCode.KeyNumpad5,
            0x4D => InputCode.KeyNumpad6,
            0x4E => InputCode.KeyNumpadPlus,
            0x4F => InputCode.KeyNumpad1,
            0x50 => InputCode.KeyNumpad2,
            0x51 => InputCode.KeyNumpad3,
            0x52 => InputCode.KeyNumpad0,
            0x53 => InputCode.KeyNumpadPeriod,
            _ => InputCode.None
        };
    }

    // ------------------------------------------------------------ the mouse

    private const int ClickRadius = 4;

    private bool _captureWanted;
    private int _buttonsHeld;
    private WinPoint _mouse = new() { X = int.MinValue, Y = int.MinValue };
    private float _wheelX, _wheelY;
    private bool _isMouseInWindow = true;
    private bool _trackingLeave;

    // The last press of each button, to count the presses that follow it closely.
    private readonly uint[] _clickTime = new uint[5];
    private readonly WinPoint[] _clickAt = new WinPoint[5];
    private readonly int[] _clicks = new int[5];

    private static readonly InputCode[] _buttons = [InputCode.MouseLeft, InputCode.MouseMiddle, InputCode.MouseRight, InputCode.MouseButton4, InputCode.MouseButton5];

    public bool IsMouseInWindow => _isMouseInWindow;
    public bool IsMouseCaptured => _captureWanted;

    public void SetMousePosition(Vector2 position)
    {
        if (_window == 0) return;
        var at = new WinPoint { X = (int)position.X, Y = (int)position.Y };
        ClientToScreen(_window, &at);
        SetCursorPos(at.X, at.Y);
    }

    // The mouse is the window's while a button is held (a drag that leaves the window goes on,
    // and its release is heard), and for as long as the engine asks besides.
    public void SetMouseCapture(bool enabled)
    {
        if (_captureWanted == enabled || RefuseMouseGrab(enabled)) return;
        _captureWanted = enabled;
        UpdateCapture();
    }

    private void UpdateCapture()
    {
        if (_window == 0) return;

        if (_buttonsHeld != 0 || _captureWanted)
        {
            if (GetCapture() != _window) SetCapture(_window);
            return;
        }

        if (GetCapture() == _window) ReleaseCapture();
    }

    private void MouseAt(nint lParam)
    {
        int x = LowSigned(lParam), y = HighSigned(lParam);

        if (!_trackingLeave && _window != 0)
        {
            var track = new TrackMouseEventInfo { Size = (uint)sizeof(TrackMouseEventInfo), Flags = TME_LEAVE, Track = _window };
            _trackingLeave = TrackMouseEvent(&track) != 0;
        }
        _isMouseInWindow = true;

        // In relative mode the position is not news; where the mouse's own counts are not read
        // (NOZ_REAL_INPUT, or raw input refused), its moves are the motion.
        if (_relative)
        {
            if (!_relativeRaw && _mouse.X != int.MinValue)
            {
                _relativeX += x - _mouse.X;
                _relativeY += y - _mouse.Y;
            }
            _mouse = new WinPoint { X = x, Y = y };
            return;
        }

        if (x == _mouse.X && y == _mouse.Y) return;
        _mouse = new WinPoint { X = x, Y = y };
        Note(PlatformEvent.MouseMove(new Vector2(x, y)));
    }

    private void MouseButton(int index, nint lParam, bool down)
    {
        // The press is where the message says, whether or not a move there was said first.
        MouseAt(lParam);
        var code = _buttons[index];

        if (down)
        {
            // Another press of the same button, soon after the last and beside it, is the
            // second of a double click, the third of a triple.
            var time = (uint)GetMessageTime();
            var near = Math.Abs(_mouse.X - _clickAt[index].X) <= ClickRadius && Math.Abs(_mouse.Y - _clickAt[index].Y) <= ClickRadius;
            _clicks[index] = _clicks[index] > 0 && near && time - _clickTime[index] <= GetDoubleClickTime() ? _clicks[index] + 1 : 1;
            _clickTime[index] = time;
            _clickAt[index] = _mouse;

            _buttonsHeld |= 1 << index;
            UpdateCapture();
            Note(PlatformEvent.MouseDown(code, _clicks[index]));
        }
        else
        {
            _buttonsHeld &= ~(1 << index);
            Note(PlatformEvent.MouseUp(code));
            UpdateCapture();
        }
    }

    private void ReleaseHeldButtons()
    {
        for (var index = 0; index < _buttons.Length; index++)
            if ((_buttonsHeld & (1 << index)) != 0) Note(PlatformEvent.MouseUp(_buttons[index]));
        _buttonsHeld = 0;
    }

    // The window is no longer the one being typed into: what was held is let go of by the
    // engine (it hears WindowUnfocus), and the mouse is given back.
    private void LetGoOfMouse()
    {
        _buttonsHeld = 0;
        _captureWanted = false;
        _leftShift = _rightShift = false;
        _highSurrogate = '\0';
        UpdateCapture();
    }

    // ------------------------------------------------------------ relative mode

    private bool _relative;         // asked for (IsRelativeMouseMode)
    private bool _relativeRaw;      // raw input registered: motion is the mouse's own counts
    private bool _relativeGrabbed;  // the cursor hidden and held (not in NOZ_REAL_INPUT runs)
    private float _relativeX, _relativeY;
    private bool _absoluteKnown;
    private int _absoluteX, _absoluteY;
    private bool _rawRefusedLogged;

    public bool IsRelativeMouseMode => _relative;

    public void SetRelativeMouseMode(bool enabled)
    {
        if (RefuseMouseGrab(enabled) || _relative == enabled || _window == 0) return;

        _relative = enabled;
        _relativeX = _relativeY = 0f;
        _absoluteKnown = false;
        if (enabled)
            GrabRelativeMouse();
        else
            ReleaseRelativeMouse();
    }

    private void GrabRelativeMouse()
    {
        // A background run that hears posted messages (NOZ_REAL_INPUT) leaves the person's
        // cursor alone: its motion is the posted moves (MouseAt).
        if (_realInput) return;

        var device = new RawInputDevice { UsagePage = HID_USAGE_PAGE_GENERIC, Usage = HID_USAGE_GENERIC_MOUSE, Flags = 0, Target = _window };
        _relativeRaw = RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice)) != 0;
        if (!_relativeRaw && !_rawRefusedLogged)
        {
            _rawRefusedLogged = true;
            NoZ.Log.Warning($"Raw mouse input was refused (error {System.Runtime.InteropServices.Marshal.GetLastSystemError()}); relative motion follows the cursor");
        }

        _relativeGrabbed = _relativeRaw;
        if (!_relativeGrabbed) return;

        Win32.SetCursor(0);
        ClipRelativeMouse();
    }

    private void ReleaseRelativeMouse()
    {
        if (_relativeRaw)
        {
            var device = new RawInputDevice { UsagePage = HID_USAGE_PAGE_GENERIC, Usage = HID_USAGE_GENERIC_MOUSE, Flags = RIDEV_REMOVE, Target = 0 };
            RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice));
            _relativeRaw = false;
        }

        if (!_relativeGrabbed) return;
        _relativeGrabbed = false;
        UnclipRelativeMouse();
        if (IsMouseOverClient()) Win32.SetCursor(_cursorShown);
    }

    // The cursor held at the middle of the client area, while the window is the foreground one
    // (another window's activation lets go of a clip; it is taken again here).
    private void ClipRelativeMouse()
    {
        if (!_relativeGrabbed || _window == 0 || GetForegroundWindow() != _window) return;

        var middle = new WinPoint { X = WindowSize.X / 2, Y = WindowSize.Y / 2 };
        ClientToScreen(_window, &middle);
        var clip = new WinRect { Left = middle.X, Top = middle.Y, Right = middle.X + 1, Bottom = middle.Y + 1 };
        SetCursorPos(middle.X, middle.Y);
        ClipCursor(&clip);
    }

    private void UnclipRelativeMouse()
    {
        if (_window != 0) ClipCursor(null);
    }

    // Every PollEvents: the clip taken again if the system let it go (cheap: one read).
    private void UpdateRelativeMouse()
    {
        if (!_relativeGrabbed || GetForegroundWindow() != _window) return;

        WinRect clip;
        var middle = new WinPoint { X = WindowSize.X / 2, Y = WindowSize.Y / 2 };
        ClientToScreen(_window, &middle);
        if (GetClipCursor(&clip) == 0 || clip.Left != middle.X || clip.Top != middle.Y || clip.Width != 1 || clip.Height != 1)
            ClipRelativeMouse();
    }

    // One RAWINPUT: the mouse's counts since the last. A mouse that reports where it is
    // instead (a remote desktop, a virtual machine's) is turned into counts against its last.
    private void RawInput(nint handle)
    {
        if (!_relative || !_relativeRaw) return;

        RawInputMouse input;
        var size = (uint)sizeof(RawInputMouse);
        if (GetRawInputData(handle, RID_INPUT, &input, &size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1)) return;
        if (input.Header.Type != RIM_TYPEMOUSE) return;

        ref var mouse = ref input.Mouse;
        if ((mouse.Flags & MOUSE_MOVE_ABSOLUTE) != 0)
        {
            var virtualDesktop = (mouse.Flags & MOUSE_VIRTUAL_DESKTOP) != 0;
            var width = GetSystemMetrics(virtualDesktop ? SM_CXVIRTUALSCREEN : SM_CXSCREEN);
            var height = GetSystemMetrics(virtualDesktop ? SM_CYVIRTUALSCREEN : SM_CYSCREEN);
            var x = (int)(mouse.LastX / 65535f * width);
            var y = (int)(mouse.LastY / 65535f * height);
            if (_absoluteKnown)
            {
                _relativeX += x - _absoluteX;
                _relativeY += y - _absoluteY;
            }
            _absoluteX = x;
            _absoluteY = y;
            _absoluteKnown = true;
            return;
        }

        _relativeX += mouse.LastX;
        _relativeY += mouse.LastY;
    }

    // What the wheel turned and the mouse moved (relative mode) since the engine was last told,
    // one event each: a wheel that turns smoothly, and a mouse read at 1000 Hz, send many.
    private void FlushMouseMotion()
    {
        if (_wheelX != 0f || _wheelY != 0f)
        {
            Note(PlatformEvent.MouseScroll(_wheelX, _wheelY));
            _wheelX = _wheelY = 0f;
        }

        if (_relativeX != 0f || _relativeY != 0f)
        {
            if (_relative) Note(PlatformEvent.MouseRelativeMove(new Vector2(_relativeX, _relativeY)));
            _relativeX = _relativeY = 0f;
        }
    }
}
