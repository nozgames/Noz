//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;
using static NoZ.Platform.Apple.ObjC;

namespace NoZ.Platform.MacOS;

// The keyboard, text, the mouse and the trackpad, as our view is told of them.
//
// A key is known by where it is on the keyboard (the system's key codes, which are places: those
// of an American keyboard), as Windows' scan codes are: W, A, S and D are the same four keys on any
// layout. What a key types is text and comes separately. While a text field is typed into
// (ShowTextbox), it comes from the system's text input (NSTextInputClient): every key press is
// handed to it, and it answers with the text to insert, or with text that is still being composed
// (a dead key waiting for its letter, an input method's syllables), or with nothing. While none
// is, a key types the character the system says it does, and the text input is not asked: it
// would bring up its list of accents for a held letter, and an input method would take the keys
// that move a camera for syllables.
//
// Relative mouse mode (the FPS camera): the cursor is hidden, put in the middle of the view and
// held there (CGAssociateMouseAndMouseCursorPosition), and the mouse's own movement comes as
// MouseRelativeMove, from each event's deltaX and deltaY, in points.
public unsafe partial class MacPlatform
{
    private const nuint EventKeyUp = 11;
    private const nuint ModifierShift = 1 << 17, ModifierControl = 1 << 18, ModifierOption = 1 << 19, ModifierCommand = 1 << 20;

    // Which of a pair of modifier keys is down, as the system keeps it beside the above.
    private const nuint LeftControl = 0x0001, LeftShift = 0x0002, RightShift = 0x0004, LeftCommand = 0x0008, RightCommand = 0x0010;
    private const nuint LeftOption = 0x0020, RightOption = 0x0040, RightControl = 0x2000;

    // NSEventPhase, of a pinch on the trackpad.
    private const nuint PhaseBegan = 1, PhaseEnded = 8, PhaseCancelled = 16;

    private const string CoreGraphicsLibrary = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    // CoreGraphics' mouse functions, looked up once: a DllImport's first call allocates, and the
    // first grab of the mouse happens in play.
    private static readonly nint s_coreGraphics = NativeLibrary.Load(CoreGraphicsLibrary);
    private static readonly delegate* unmanaged<int, int> s_associateMouse =
        (delegate* unmanaged<int, int>)NativeLibrary.GetExport(s_coreGraphics, "CGAssociateMouseAndMouseCursorPosition");
    private static readonly delegate* unmanaged<NSPoint, int> s_warpMouse =
        (delegate* unmanaged<NSPoint, int>)NativeLibrary.GetExport(s_coreGraphics, "CGWarpMouseCursorPosition");

    private static void CGAssociateMouseAndMouseCursorPosition(int connected) => s_associateMouse(connected);
    private static void CGWarpMouseCursorPosition(NSPoint at) => s_warpMouse(at);

    // ------------------------------------------------------------ keys and text

    // Text that is being composed and is not yet the field's. Empty when nothing is.
    private string _marked = "";
    private bool _composed;
    private bool _inKeyPress;
    private readonly List<PlatformEvent> _pending = new(16);
    private bool _textEntry;

    // The modifier keys said to be down, each until it is said to be up.
    private readonly List<InputCode> _modifiersDown = new(8);

    // A string for each ASCII character, made once: a key that types one says it without
    // making a string each time.
    private static readonly string[] s_ascii = MakeAscii();

    private static string[] MakeAscii()
    {
        var made = new string[128];
        for (var i = 0; i < made.Length; i++) made[i] = ((char)i).ToString();
        return made;
    }

    public bool IsTextboxVisible => _textEntry;

    // The game draws its own text fields; while one is typed into, keys go through the system's
    // text input, so dead keys and input methods work.
    public void ShowTextbox(Rect rect, string text, NativeTextboxStyle style)
    {
        _textEntry = true;
        TextIsAt(rect);
    }

    public void HideTextbox()
    {
        _textEntry = false;
        DropComposition();
    }

    public bool UpdateTextboxText(ref string text) => false;

    [UnmanagedCallersOnly]
    private static void KeyDown(nint self, nint selector, nint e) => s_instance?.KeyPressed(self, e);

    private void KeyPressed(nint view, nint e)
    {
        FollowModifiers(e);
        var code = KeyToInputCode(e);
        var repeat = Flag(e, Names.isARepeat);

        if (!_textEntry)
        {
            if (code != InputCode.None) Note(PlatformEvent.KeyDown(code, repeat));

            // With Command held a key is a shortcut and types nothing, as the text input has it.
            if ((Number(e, Names.modifierFlags) & ModifierCommand) == 0 && Typed(Get(e, Names.characters)) is { } typed)
                Note(PlatformEvent.TextInputEvent(typed));
            return;
        }

        // The press goes to the system's text input, which says what it types, through InsertText
        // and SetMarkedText below. A key that goes into a composition (or ends one) is the input
        // method's and not the game's: only its text is said.
        var composing = _marked.Length > 0;
        _composed = false;
        _pending.Clear();
        _inKeyPress = true;
        try
        {
            Set(view, Names.interpretKeyEvents, Get(Names.NSArray, Names.arrayWithObject, e));
        }
        finally
        {
            _inKeyPress = false;
        }

        // The key first, then what it typed, as everywhere.
        if (code != InputCode.None && !composing && !_composed) Note(PlatformEvent.KeyDown(code, repeat));
        FlushPending();
    }

    private void FlushPending()
    {
        for (var i = 0; i < _pending.Count; i++) Note(_pending[i]);
        _pending.Clear();
    }

    // The text of an NSString a key typed, or null when it is no text (a control character, an
    // arrow's private character). One ASCII character comes from s_ascii.
    private static string? Typed(nint text)
    {
        if (text == 0) return null;
        var length = Number(text, Names.length);
        if (length == 0) return null;

        var first = (char)CharacterAt(text, Names.characterAtIndex, 0);
        if (!IsText(first)) return null;
        if (length == 1 && first < 128) return s_ascii[first];
        return Text(text);
    }

    // Control characters are keys and not text (Enter comes as a key), and so are the characters
    // of the private range the arrows and the function keys "type".
    private static bool IsText(char first) => first >= ' ' && first != (char)0x7F && first is not (>= '' and <= '');

    [UnmanagedCallersOnly]
    private static void KeyUp(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;
        platform.FollowModifiers(e);

        var code = KeyToInputCode(e);
        if (code != InputCode.None) platform.Note(PlatformEvent.KeyUp(code));
    }

    // A modifier key went down or came up: which one is the event's key, and whether it is down
    // is in the flags, where each of a pair has a bit of its own.
    [UnmanagedCallersOnly]
    private static void FlagsChanged(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;

        var flags = Number(e, Names.modifierFlags);
        var (code, bit) = Short(e, Names.keyCode) switch
        {
            56 => (InputCode.KeyLeftShift, LeftShift),
            60 => (InputCode.KeyRightShift, RightShift),
            59 => (InputCode.KeyLeftCtrl, LeftControl),
            62 => (InputCode.KeyRightCtrl, RightControl),
            58 => (InputCode.KeyLeftAlt, LeftOption),
            61 => (InputCode.KeyRightAlt, RightOption),
            55 => (InputCode.KeyLeftSuper, LeftCommand),
            54 => (InputCode.KeyRightSuper, RightCommand),
            _ => (InputCode.None, (nuint)0)
        };

        if (code == InputCode.None) return;
        var down = (flags & bit) != 0;
        if (down && !platform._modifiersDown.Contains(code)) platform._modifiersDown.Add(code);
        else if (!down) platform._modifiersDown.Remove(code);
        platform.Note(down ? PlatformEvent.KeyDown(code) : PlatformEvent.KeyUp(code));
    }

    // A modifier said to be down that an event's flags say is not held is let go of. Its release
    // can go to another program (the system's screen capture takes the keyboard without the
    // window losing its key status), so the window never hears it come up.
    private void FollowModifiers(nint e)
    {
        if (_modifiersDown.Count == 0) return;

        var flags = Number(e, Names.modifierFlags);
        for (var i = _modifiersDown.Count - 1; i >= 0; i--)
        {
            var code = _modifiersDown[i];
            var held = code switch
            {
                InputCode.KeyLeftShift or InputCode.KeyRightShift => ModifierShift,
                InputCode.KeyLeftCtrl or InputCode.KeyRightCtrl => ModifierControl,
                InputCode.KeyLeftAlt or InputCode.KeyRightAlt => ModifierOption,
                _ => ModifierCommand
            };
            if ((flags & held) != 0) continue;

            _modifiersDown.RemoveAt(i);
            Note(PlatformEvent.KeyUp(code));
        }
    }

    // The engine's code for the key of an event, by its place on the keyboard.
    private static InputCode KeyToInputCode(nint e) => Short(e, Names.keyCode) switch
    {
        0 => InputCode.KeyA, 1 => InputCode.KeyS, 2 => InputCode.KeyD, 3 => InputCode.KeyF, 4 => InputCode.KeyH,
        5 => InputCode.KeyG, 6 => InputCode.KeyZ, 7 => InputCode.KeyX, 8 => InputCode.KeyC, 9 => InputCode.KeyV,
        11 => InputCode.KeyB, 12 => InputCode.KeyQ, 13 => InputCode.KeyW, 14 => InputCode.KeyE, 15 => InputCode.KeyR,
        16 => InputCode.KeyY, 17 => InputCode.KeyT, 31 => InputCode.KeyO, 32 => InputCode.KeyU, 34 => InputCode.KeyI,
        35 => InputCode.KeyP, 37 => InputCode.KeyL, 38 => InputCode.KeyJ, 40 => InputCode.KeyK, 45 => InputCode.KeyN,
        46 => InputCode.KeyM,

        18 => InputCode.Key1, 19 => InputCode.Key2, 20 => InputCode.Key3, 21 => InputCode.Key4, 23 => InputCode.Key5,
        22 => InputCode.Key6, 26 => InputCode.Key7, 28 => InputCode.Key8, 25 => InputCode.Key9, 29 => InputCode.Key0,

        24 => InputCode.KeyEquals, 27 => InputCode.KeyMinus, 30 => InputCode.KeyRightBracket, 33 => InputCode.KeyLeftBracket,
        39 => InputCode.KeyQuote, 41 => InputCode.KeySemicolon, 43 => InputCode.KeyComma, 44 => InputCode.KeySlash,
        47 => InputCode.KeyPeriod, 50 => InputCode.KeyTilde,

        36 => InputCode.KeyEnter, 76 => InputCode.KeyEnter, 48 => InputCode.KeyTab, 49 => InputCode.KeySpace,
        51 => InputCode.KeyBackspace, 53 => InputCode.KeyEscape,

        122 => InputCode.KeyF1, 120 => InputCode.KeyF2, 99 => InputCode.KeyF3, 118 => InputCode.KeyF4, 96 => InputCode.KeyF5,
        97 => InputCode.KeyF6, 98 => InputCode.KeyF7, 100 => InputCode.KeyF8, 101 => InputCode.KeyF9, 109 => InputCode.KeyF10,
        103 => InputCode.KeyF11, 111 => InputCode.KeyF12,

        123 => InputCode.KeyLeft, 124 => InputCode.KeyRight, 125 => InputCode.KeyDown, 126 => InputCode.KeyUp,
        114 => InputCode.KeyInsert, 115 => InputCode.KeyHome, 116 => InputCode.KeyPageUp, 117 => InputCode.KeyDelete,
        119 => InputCode.KeyEnd, 121 => InputCode.KeyPageDown,

        82 => InputCode.KeyNumpad0, 83 => InputCode.KeyNumpad1, 84 => InputCode.KeyNumpad2, 85 => InputCode.KeyNumpad3,
        86 => InputCode.KeyNumpad4, 87 => InputCode.KeyNumpad5, 88 => InputCode.KeyNumpad6, 89 => InputCode.KeyNumpad7,
        91 => InputCode.KeyNumpad8, 92 => InputCode.KeyNumpad9, 65 => InputCode.KeyNumpadPeriod, 69 => InputCode.KeyNumpadPlus,
        78 => InputCode.KeyNumpadMinus, 67 => InputCode.KeyNumpadMultiply, 75 => InputCode.KeyNumpadDivide,
        _ => InputCode.None
    };

    // ---- what the system's text input asks of the view, and tells it (NSTextInputClient)

    // Text to insert: what a key typed, what a composition came to, an accent chosen from the
    // list a held key brings up. With a range it takes the place of that many characters before
    // the caret: the game is sent a Backspace for each, and then the text.
    [UnmanagedCallersOnly]
    private static void InsertText(nint self, nint selector, nint text, NSRange replacement)
    {
        if (s_instance is not { } platform) return;

        platform._marked = "";

        if (replacement.Location != NotFound && replacement.Length is > 0 and < 16)
        {
            for (nuint i = 0; i < replacement.Length; i++)
            {
                platform._pending.Add(PlatformEvent.KeyDown(InputCode.KeyBackspace));
                platform._pending.Add(PlatformEvent.KeyUp(InputCode.KeyBackspace));
            }
        }

        var inserted = Text(text);
        if (inserted.Length > 0 && IsText(inserted[0])) platform._pending.Add(PlatformEvent.TextInputEvent(inserted));

        // While a key press is being worked out, KeyPressed says it after the key. By itself (an
        // input method's window, the list of accents, the emoji picker) it is said at once.
        if (!platform._inKeyPress) platform.FlushPending();
    }

    [UnmanagedCallersOnly]
    private static void SetMarkedText(nint self, nint selector, nint text, NSRange selected, NSRange replacement)
    {
        if (s_instance is not { } platform) return;
        platform._marked = Text(text);
        platform._composed = true;
    }

    [UnmanagedCallersOnly]
    private static void UnmarkText(nint self, nint selector)
    {
        if (s_instance is { } platform) platform._marked = "";
    }

    [UnmanagedCallersOnly]
    private static byte HasMarkedText(nint self, nint selector) => s_instance is { _marked.Length: > 0 } ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static NSRange MarkedRange(nint self, nint selector) =>
        s_instance is { _marked.Length: > 0 } platform ? new NSRange { Location = 0, Length = (nuint)platform._marked.Length } : new NSRange { Location = NotFound, Length = 0 };

    // Where the caret is in the text: the platform does not know the game's text, and says the
    // start of nothing, which is enough for the system to go on.
    [UnmanagedCallersOnly]
    private static NSRange SelectedRange(nint self, nint selector) => new() { Location = 0, Length = 0 };

    [UnmanagedCallersOnly]
    private static nint ValidAttributesForMarkedText(nint self, nint selector) => Get(Names.NSArray, Names.array);

    [UnmanagedCallersOnly]
    private static nint AttributedSubstring(nint self, nint selector, NSRange range, NSRange* actual) => 0;

    [UnmanagedCallersOnly]
    private static nuint CharacterIndexForPoint(nint self, nint selector, NSPoint point) => 0;

    // Where on the screen the text being typed is: where the system puts an input method's
    // candidates and the list of accents. The text field the game last said (ShowTextbox,
    // UpdateTextboxRect), or the view's lower left corner when it has said none.
    [UnmanagedCallersOnly]
    private static NSRect FirstRectForCharacterRange(nint self, nint selector, NSRange range, NSRange* actual)
    {
        if (s_instance is not { _window: not 0 } platform) return default;

        var bounds = GetRect(platform._view, Names.bounds);
        var scale = platform._scale;
        var caret = platform._caretKnown
            ? new NSRect(platform._caret.X / scale, bounds.Height - (platform._caret.Y + platform._caret.Height) / scale, Math.Max(1, platform._caret.Width / scale), platform._caret.Height / scale)
            : new NSRect(0, 0, 1, 16);

        return GetRect(platform._window, Names.convertRectToScreen, GetRect(platform._view, Names.convertRectToView, caret, 0));
    }

    // A key that is a command to a text field of the system's own (move left, delete backwards,
    // insert a new line): the game hears those as keys. Answered, so that the system does not
    // sound its "nothing took this" for each.
    [UnmanagedCallersOnly]
    private static void DoCommandBySelector(nint self, nint selector, nint command)
    {
    }

    // ------------------------------------------------------------ the mouse

    private bool _isMouseInWindow = true;
    private bool _captureWanted;
    private bool _relative;
    private bool _mouseHeld;
    private bool _warped;       // the cursor was put elsewhere while held: the next event's delta has the jump in it
    private Vector2 _mouse = new(float.MinValue, float.MinValue);
    private float _wheelX, _wheelY;
    private bool _pinching;

    public bool IsMouseInWindow => _isMouseInWindow;
    public bool IsMouseCaptured => _captureWanted;
    public bool IsRelativeMouseMode => _relative;

    // A background window grabs nothing unless it was given the keyboard anyway.
    private bool RefuseMouseGrab(bool enabled) => enabled && _background && !HasInputFocus;

    // The system keeps a drag the view's own until its button comes up, wherever the mouse goes:
    // there is nothing to take or let go of, and this only keeps what was asked.
    public void SetMouseCapture(bool enabled)
    {
        if (_captureWanted == enabled || RefuseMouseGrab(enabled)) return;
        _captureWanted = enabled;
    }

    // What is asked is kept (IsRelativeMouseMode), and the mouse is only held while the window
    // has the keyboard: a game that asks for it as it starts, behind another app,
    // doesn't take the mouse from that app. It is held as the window becomes the key window
    // (HoldMouse from WindowDidBecomeKey), and let go of as it stops being it.
    public void SetRelativeMouseMode(bool enabled)
    {
        if (_relative == enabled || _window == 0 || RefuseMouseGrab(enabled)) return;

        _relative = enabled;
        HoldMouse();
    }

    private void HoldMouse()
    {
        var hold = _relative && _window != 0 && HasInputFocus;
        if (hold == _mouseHeld) return;

        _mouseHeld = hold;
        _warped = false;
        if (hold)
        {
            WarpToMiddle();
            CGAssociateMouseAndMouseCursorPosition(0);
        }
        else
        {
            CGAssociateMouseAndMouseCursorPosition(1);
        }

        ApplyCursor();
    }

    // The cursor is held in the middle of the view, so a click while it is held lands on the
    // window.
    private void WarpToMiddle()
    {
        var pool = PoolPush();
        var bounds = GetRect(_view, Names.bounds);
        WarpTo(new NSPoint { X = bounds.Width * 0.5, Y = bounds.Height * 0.5 });
        PoolPop(pool);
    }

    // The window is another size or elsewhere (full screen and back): the held cursor goes to
    // its new middle, and the view does not turn by the way there.
    private void HoldMouseThere()
    {
        if (!_mouseHeld) return;
        WarpToMiddle();
        _warped = true;
    }

    // Pixels of the view, as MouseMove has them. Not while the mouse is held (relative mode).
    public void SetMousePosition(Vector2 position)
    {
        if (_window == 0 || _mouseHeld) return;

        var pool = PoolPush();
        var bounds = GetRect(_view, Names.bounds);
        WarpTo(new NSPoint { X = position.X / _scale, Y = bounds.Height - position.Y / _scale });
        PoolPop(pool);
    }

    // Puts the cursor at a point of the view (in points, from its bottom left). CoreGraphics
    // counts from the top left of the first display, downwards.
    private void WarpTo(NSPoint inView)
    {
        var inWindow = GetRect(_view, Names.convertRectToView, new NSRect(inView.X, inView.Y, 0, 0), 0);
        var onScreen = GetRect(_window, Names.convertRectToScreen, inWindow);
        CGWarpMouseCursorPosition(new NSPoint { X = onScreen.X, Y = FirstDisplayHeight() - onScreen.Y });
    }

    // Where the event's mouse is, in the view's pixels from its top left.
    private Vector2 MouseOf(nint e)
    {
        var point = GetPoint(_view, Names.convertPointFromView, GetPoint(e, Names.locationInWindow), 0);
        var bounds = GetRect(_view, Names.bounds);
        return new Vector2((float)(point.X * _scale), (float)((bounds.Height - point.Y) * _scale));
    }

    private void MouseAt(nint e)
    {
        if (_mouseHeld)
        {
            if (_warped)
            {
                _warped = false;
                return;
            }

            var delta = new Vector2((float)Real(e, Names.deltaX), (float)Real(e, Names.deltaY));
            if (delta != Vector2.Zero) Note(PlatformEvent.MouseRelativeMove(delta));
            return;
        }

        var at = MouseOf(e);
        if (at == _mouse) return;

        _mouse = at;
        Note(PlatformEvent.MouseMove(at));
    }

    // Which button an event is of: the left's and the right's events are kinds of their own
    // (down, up, dragged), and every other button's are one kind, with the button's number in
    // them (the middle one is 2).
    private static InputCode ButtonOf(nint e) => Number(e, Names.type) switch
    {
        1 or 2 or 6 => InputCode.MouseLeft,
        3 or 4 or 7 => InputCode.MouseRight,
        _ => (nint)Number(e, Names.buttonNumber) switch
        {
            3 => InputCode.MouseButton4,
            4 => InputCode.MouseButton5,
            _ => InputCode.MouseMiddle
        }
    };

    [UnmanagedCallersOnly]
    private static void MouseMoved(nint self, nint selector, nint e) => s_instance?.MouseAt(e);

    [UnmanagedCallersOnly]
    private static void MouseDown(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;

        // The press is where the event says, whether or not a move there was said first; the
        // system counts the presses that follow one another closely.
        if (!platform._mouseHeld) platform.MouseAt(e);
        platform.FollowModifiers(e);
        var button = ButtonOf(e);
        if (button != InputCode.None) platform.Note(PlatformEvent.MouseDown(button, Math.Max(1, (int)(nint)Number(e, Names.clickCount))));
    }

    [UnmanagedCallersOnly]
    private static void MouseUp(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;

        if (!platform._mouseHeld) platform.MouseAt(e);
        var button = ButtonOf(e);
        if (button != InputCode.None) platform.Note(PlatformEvent.MouseUp(button));
    }

    [UnmanagedCallersOnly]
    private static void MouseEntered(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;
        platform._isMouseInWindow = true;
        platform.ApplyCursor();
    }

    [UnmanagedCallersOnly]
    private static void MouseExited(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;
        if (!platform._captureWanted) platform._isMouseInWindow = false;
        platform.ApplyCursor();
    }

    // A wheel turns in lines, of which a notch is one; a trackpad, or a mouse with a surface for
    // it, in points, of which ten are taken for a line. Up and to the right are positive, and
    // which way a turn scrolls is the system's setting ("natural" or not), as it comes. What a
    // frame's events turned is said as one event, summed (FlushWheel).
    [UnmanagedCallersOnly]
    private static void ScrollWheel(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;

        var x = Real(e, Names.scrollingDeltaX);
        var y = Real(e, Names.scrollingDeltaY);
        if (Flag(e, Names.hasPreciseScrollingDeltas))
        {
            x *= 0.1;
            y *= 0.1;
        }

        platform._wheelX += (float)-x;
        platform._wheelY += (float)y;
    }

    private void FlushWheel()
    {
        if (_wheelX == 0f && _wheelY == 0f) return;
        _events.Add(PlatformEvent.MouseScroll(_wheelX, _wheelY));
        _wheelX = _wheelY = 0f;
    }

    // A pinch on the trackpad: PinchBegin, a PinchUpdate for each step with the scale it is
    // (1 + the step's magnification), and PinchEnd.
    [UnmanagedCallersOnly]
    private static void Magnify(nint self, nint selector, nint e)
    {
        if (s_instance is not { } platform) return;

        var phase = Number(e, Names.phase);
        if ((phase & PhaseBegan) != 0 && !platform._pinching)
        {
            platform._pinching = true;
            platform.Note(PlatformEvent.PinchBeginEvent());
        }

        if (platform._pinching && (phase & (PhaseBegan | PhaseEnded | PhaseCancelled)) == 0)
            platform.Note(PlatformEvent.PinchUpdateEvent(1f + (float)Real(e, Names.magnification)));

        if ((phase & (PhaseEnded | PhaseCancelled)) != 0 && platform._pinching)
        {
            platform._pinching = false;
            platform.Note(PlatformEvent.PinchEndEvent());
        }
    }

    // The window is no longer the one being typed into: the mouse is let go of (as on any lost
    // focus), and a composition that was under way is dropped. The engine hears
    // WindowUnfocus and lets go of what was held.
    private void LetGoOfInput()
    {
        SetRelativeMouseMode(false);
        _captureWanted = false;
        DropComposition();
    }

    private void DropComposition()
    {
        if (_marked.Length == 0 || _view == 0) return;

        _marked = "";
        var context = Get(_view, Names.inputContext);
        if (context != 0) Set(context, Names.discardMarkedText);
    }
}
