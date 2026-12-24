//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Keys on the screen, for a pad (docs/PadFocus.md "Text"). A pressed on any UI.TextInput
//  opens them for that box; the application draws them over its screen (UI.PadKeyboard, each frame,
//  its look the application's). The d-pad picks a key and A types it, X deletes and Y is a space
//  without going there, B or Menu is done. The box has the text as it is typed. They close too when
//  the pad is no longer the device in use: a real keyboard goes on from there.
//  They open only where they are drawn: an application that doesn't call UI.PadKeyboard has none.
//  A new string is made only when the text changes; nothing else allocates.
//

using System.Numerics;

namespace NoZ;

public struct PadKeyboardStyle()
{
    public ContainerStyle Panel = ContainerStyle.Fit;
    public TextStyle Text;                  // the text so far
    public ContainerStyle TextBox = ContainerStyle.Fit;
    public ButtonStyle Key;
    public ButtonStyle WideKey;             // shift, space, delete, done
    public float Spacing = 8f;
    public string Shift = "SHIFT", Space = "SPACE", Delete = "DELETE", Done = "DONE";
}

public static partial class UI
{
    public const int PadKeyboardMaxLength = 64;
    private const int PadKeyColumns = 10;
    private const string PadKeysLow = "1234567890qwertyuiopasdfghjkl-zxcvbnm._:";
    private const string PadKeysHigh = "1234567890QWERTYUIOPASDFGHJKL-ZXCVBNM._:";

    private static readonly string[] _padKeysLow = PadKeyTexts(PadKeysLow);
    private static readonly string[] _padKeysHigh = PadKeyTexts(PadKeysHigh);
    private static readonly char[] _padText = new char[PadKeyboardMaxLength + 1];      // one more: the caret
    private static WidgetId _padTextId;
    private static int _padTextCount, _padTextMax;
    private static bool _padTextChanged, _padTextClosing, _padShift;
    private static float _padDeleteHeld;
    private static ushort _padKeyboardFrame;        // the last frame the application called PadKeyboard in

    private static partial class PadKeyIds
    {
        public static partial WidgetId Keyboard { get; }
        public static partial WidgetId Shift { get; }
        public static partial WidgetId Space { get; }
        public static partial WidgetId Delete { get; }
        public static partial WidgetId Done { get; }
        public static partial WidgetId Key { get; }
    }

    public static bool PadKeyboardOpen => _padTextId != WidgetId.None && PadKeyboardDrawn;

    // The application draws the keys: it called PadKeyboard in this frame or the last (a box comes before them).
    private static bool PadKeyboardDrawn => (ushort)(_frame - _padKeyboardFrame) <= 1;

    private static string[] PadKeyTexts(string keys)
    {
        var texts = new string[keys.Length];
        for (var i = 0; i < keys.Length; i++) texts[i] = keys[i].ToString();
        return texts;
    }

    // From TextInput, for the box being drawn: opens on a press of the pad, and hands back what was typed.
    private static string PadKeyboardEdits(WidgetId id, string value, int maxLength)
    {
        if (_padTextId == id)
        {
            if (!_padTextChanged)
            {
                if (!PadKeyboardDrawn) _padTextId = WidgetId.None;
                return value;
            }
            _padTextChanged = false;
            if (_padTextClosing) _padTextId = WidgetId.None;
            return new string(_padText, 0, _padTextCount);
        }
        if (PadKeyboardOpen || !ElementTree.IsPadFocused(id) || (ElementTree.GetWidgetFlags(id) & WidgetFlags.Pressed) == 0)
            return value;
        if (ElementTree.PadFocusKeys)       // there are keys: it is typed into
        {
            SetHot(id);
            return value;
        }
        if (!PadKeyboardDrawn) return value;
        _padTextId = id;
        _padTextMax = maxLength > 0 ? Math.Min(maxLength, PadKeyboardMaxLength) : PadKeyboardMaxLength;
        _padTextCount = Math.Min(value.Length, _padTextMax);
        value.AsSpan(0, _padTextCount).CopyTo(_padText);
        _padTextChanged = _padTextClosing = false;
        _padShift = _padTextCount == 0;
        return value;
    }

    private static void PadType(char c)
    {
        if (_padTextCount >= _padTextMax) return;
        _padText[_padTextCount++] = c;
        _padTextChanged = true;
        _padShift = false;
    }

    private static void PadDelete()
    {
        if (_padTextCount == 0) return;
        _padTextCount--;
        _padTextChanged = true;
    }

    // Draws the keys when they are open; true while they are. In the application's UI pass, after
    // the screen that holds the box; every frame, open or not: the boxes open them only while it does.
    public static bool PadKeyboard(in PadKeyboardStyle style)
    {
        if (_padTextClosing || !PadKeyboardDrawn) _padTextId = WidgetId.None;     // (its box isn't drawn any more)
        _padKeyboardFrame = _frame;
        if (!PadKeyboardOpen) return false;
        var done = !ElementTree.PadFocusEnabled || Input.WasButtonPressed(InputCode.GamepadB) || Input.WasButtonPressed(InputCode.GamepadStart);
        if (!done)
        {
            if (Input.WasButtonPressed(InputCode.GamepadY)) PadType(' ');
            // Held it goes on, as a key does.
            if (Input.WasButtonPressed(InputCode.GamepadX)) { PadDelete(); _padDeleteHeld = -ElementTree.PadRepeatDelay; }
            else if (Input.IsButtonDown(InputCode.GamepadX) && (_padDeleteHeld += Time.DeltaTime) >= ElementTree.PadRepeatFast) { PadDelete(); _padDeleteHeld = 0f; }

            ElementTree.PadScreen(PadKeyIds.Keyboard, PadKeyIds.Key + PadKeyColumns, ElementTree.PadScreenDepth + 1);
            var middle = new Rect(0f, 0f, ElementTree.ScreenSize.X, ElementTree.ScreenSize.Y);
            ElementTree.BeginPopup(middle, new Align2(Align.Center, Align.Center), new Align2(Align.Center, Align.Center), autoClose: false);
            done = DrawPadKeyboard(style);
            ElementTree.EndPopup();
        }
        if (done) ClosePadKeyboard();
        return PadKeyboardOpen;
    }

    // What was typed last goes to its box first, the next time that is drawn.
    private static void ClosePadKeyboard()
    {
        if (_padTextChanged) _padTextClosing = true;
        else _padTextId = WidgetId.None;
    }

    private static bool DrawPadKeyboard(in PadKeyboardStyle style)
    {
        var done = false;
        using (BeginContainer(style.Panel))
        using (BeginColumn(new ContainerStyle { Size = Size2.Fit, Spacing = style.Spacing }))
        {
            _padText[_padTextCount] = '_';
            using (BeginContainer(style.TextBox))
                Text(_padText.AsSpan(0, _padTextCount + 1), style.Text);

            var keys = _padShift ? _padKeysHigh : _padKeysLow;
            for (var row = 0; row < keys.Length; row += PadKeyColumns)
                using (BeginRow(new ContainerStyle { Size = Size2.Fit, Spacing = style.Spacing }))
                    for (var i = row; i < row + PadKeyColumns; i++)
                        if (Button(PadKeyIds.Key + i, keys[i], style.Key)) PadType(keys[i][0]);

            using (BeginRow(new ContainerStyle { Size = Size2.Fit, Spacing = style.Spacing }))
            {
                if (Button(PadKeyIds.Shift, style.Shift, style.WideKey, _padShift)) _padShift = !_padShift;
                if (Button(PadKeyIds.Space, style.Space, style.WideKey)) PadType(' ');
                if (Button(PadKeyIds.Delete, style.Delete, style.WideKey)) PadDelete();
                done = Button(PadKeyIds.Done, style.Done, style.WideKey);
            }
        }
        return done;
    }
}
