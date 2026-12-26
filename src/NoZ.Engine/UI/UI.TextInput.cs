//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public static partial class UI
{
    // What is typed in the box that has the focus is entered in the next input, as with Enter; one of many lines, where
    // Enter is a new line, keeps the focus.
    public static void EnterText() => ElementTree.EnterText();

    public static string TextInput(
        WidgetId id,
        string value,
        TextInputStyle style,
        string? placeholder = null,
        Sprite? icon = null,
        bool multiLine = false,
        bool fitNumber = false)
    {
        value ??= "";

        ElementTree.BeginTree();

        ref var state = ref ElementTree.BeginWidget<EditableTextState>(id);

        // A pad has no keys: pressed on, the box opens some on the screen (UI.PadKeyboard.cs).
        value = PadKeyboardEdits(id, value, style.PadMaxLength);

        // Auto-focus when SetHot was called externally (e.g. RenameTool.Begin)
        if (ElementTree._hotId == id && state.Focused == 0 && state.FocusExited == 0 && ElementTree.EditFrom(ref state, value))
        {
            state.Focused = 1;
            state.JustFocused = 1;
            state.PrevTextHash = string.GetHashCode(value.AsSpan());
            state.TextHash = state.PrevTextHash;
            state.SelectionStart = 0;
            state.CursorIndex = value.Length;

            Application.Platform.ShowTextbox(
                GetElementWorldRect(id),
                value,
                new Platform.NativeTextboxStyle { FontSize = (int)style.FontSize });
        }

        // Use _prevHotId to resolve style — SetHot happens after defocus check below
        var wasHot = ElementTree._prevHotId == id;
        var flags = ElementTree.GetWidgetFlags();
        if (wasHot)
            flags |= WidgetFlags.Hot;
        var s = style.Resolve != null ? style.Resolve(style, flags) : style;

        var font = s.Font ?? DefaultFont;
        const float DefaultHeightScale = 1.8f;
        var height = s.Height.IsFixed ? s.Height : multiLine ? Size.Fit : new Size(s.FontSize * DefaultHeightScale);

        ElementTree.BeginCursor(SystemCursor.Text);
        ElementTree.BeginSize(s.Width, height, s.MinWidth, s.MaxWidth, s.MinHeight, s.MaxHeight);

        if (s.BackgroundColor.A > 0 || s.BorderWidth > 0)
            ElementTree.BeginFill(s.BackgroundColor, s.BorderRadius, s.BorderWidth, s.BorderColor);

        var hasPadding = !s.Padding.IsZero;
        if (hasPadding)
            ElementTree.BeginPadding(s.Padding);

        var hasIcon = icon != null;
        if (hasIcon)
        {
            ElementTree.BeginRow(style.IconSpacing);
            ElementTree.Spacer(0);
            ElementTree.Image(
                icon!,
                s.IconSize,
                ImageStretch.Uniform,
                s.IconColor,
                1.0f,
                new Align2(Align.Min, Align.Center));
        }

        value = ElementTree.EditableText(
            ref state,
            value,
            font,
            s.FontSize,
            s.TextColor,
            s.TextColor,
            s.SelectionColor,
            placeholder,
            s.PlaceholderColor,
            multiLine,
            false,
            s.Scope,
            fitNumber && !multiLine,
            keepsKeys: s.KeepsKeys);

        if (hasIcon)
            ElementTree.EndRow();

        ElementTree.EndTree();
        ElementTree.SetLastWidget(id);      // what is asked after it (IsHot, HotExit, WasChanged) is asked of the box

        if (state.JustFocused != 0)
            SetHot(id, state.PrevTextHash);

        if (state.Focused != 0 && state.TextHash != state.PrevTextHash)
            NotifyChanged(state.TextHash);

        if (state.FocusExited != 0)
            ClearHot();

        return value;
    }

    public static bool NumberInput(
        WidgetId id,
        ref float value,
        in TextInputStyle style,
        float min = float.MinValue,
        float max = float.MaxValue,
        float step = 0,
        string format = "0.##",
        Sprite? icon = null)
    {
        var text = value.ToString(format);
        var result = TextInput(id, text, style, icon: icon, fitNumber: true);
        if (result == text)
            return false;

        if (!float.TryParse(result, out var parsed))
            return false;

        if (step > 0)
            parsed = MathF.Round(parsed / step) * step;

        parsed = Math.Clamp(parsed, min, max);

        if (parsed == value)
            return false;

        value = parsed;
        return true;
    }

    public static bool NumberInput(
        WidgetId id,
        ref int value,
        in TextInputStyle style,
        int min = int.MinValue,
        int max = int.MaxValue,
        Sprite? icon = null)
    {
        var text = value.ToString();
        var result = TextInput(id, text, style, icon: icon, fitNumber: true);
        if (result == text)
            return false;

        if (!int.TryParse(result, out var parsed))
            return false;

        parsed = Math.Clamp(parsed, min, max);

        if (parsed == value)
            return false;

        value = parsed;
        return true;
    }
}
