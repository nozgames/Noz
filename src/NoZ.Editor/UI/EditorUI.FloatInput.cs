//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

internal static partial class EditorUI
{
    private struct ScrubState
    {
        public float StartValue;
        public float StartMouseX;
        public byte Active;

    }

    private static WidgetId _typedInto;
    private const float ScrubDeadzone = 3f;
    private const float ScrubPixelsPerStep = 4f;
    private const float ScrubPixelsPerStepFine = 8f;

    public static float FloatInput(
        WidgetId id,
        float value,
        in TextInputStyle style,
        float step = 1f,
        float fineStep = 0.1f,
        float min = float.MinValue,
        float max = float.MaxValue,
        string format = "0.##",
        string? placeholder = null)
    {
        var text = value.ToString(format);

        // Narrow: the box can't hold the scrub icon and the number side by side, so the icon's
        // room goes to the number and the whole box is the handle (drag scrubs, a click types).
        // Last frame's width; the number is shortened to fit at draw (TextInput fitNumber), never cut.
        var iconRoom = EditorStyle.Icon.LargeSize + 8;
        var width = UI.GetElementRect(id + 1).Width;
        var narrow = width > 0 && width < style.Padding.Horizontal + iconRoom
            + TextRender.Measure(text, style.Font ?? UI.DefaultFont, style.FontSize).X;

        var boxStyle = style;
        if (!narrow)
            boxStyle.Padding = new EdgeInsets(style.Padding.T, style.Padding.L + iconRoom, style.Padding.B, style.Padding.R);

        var result = UI.TextInput(id + 1, text, boxStyle, placeholder ?? "0", fitNumber: true);
        var typing = ElementTree.IsHot(id + 1);
        if (!typing && _typedInto == id + 1) _typedInto = WidgetId.None;
        var typed = false;
        if (result != text && float.TryParse(result, out var parsed))
        {
            value = Math.Clamp(parsed, min, max);
            typed = true;
        }

        if (!narrow)
        {
            ElementTree.BeginMargin(EdgeInsets.Left(4));
            value = ScrubHandle(id, value, step, fineStep, min, max, style.TextColor, typeOnClick: WidgetId.None);
            ElementTree.EndMargin();
        }
        else if (!typing)
        {
            value = ScrubHandle(id, value, step, fineStep, min, max, style.TextColor, typeOnClick: id + 1);
        }

        ElementTree.SetLastWidget(id);

        // A typed number is a change like a scrub: its first keystroke starts it (one undo step
        // for the typing, and the document is modified), the rest go on with it.
        if (typed && _typedInto != id + 1)
        {
            _typedInto = typing ? id + 1 : WidgetId.None;
            UI.NotifyChanged(value);
        }

        return value;
    }

    private static float ScrubHandle(
        WidgetId id,
        float value,
        float step,
        float fineStep,
        float min,
        float max,
        Color color,
        WidgetId typeOnClick)
    {
        // typeOnClick: the handle covers the whole box (no icon) and a click without a drag
        // starts typing in that text input.
        var wholeBox = typeOnClick != WidgetId.None;
        ElementTree.BeginSize(wholeBox ? Size.Percent(1) : EditorStyle.Icon.LargeSize, Size.Default);
        ElementTree.BeginCursor(SystemCursor.ResizeEW);
        ref var state = ref ElementTree.BeginWidget<ScrubState>(id);
        var flags = ElementTree.GetWidgetFlags();

        if (!wholeBox)
            ElementTree.Image(EditorAssets.Sprites.IconScrub, EditorStyle.Icon.LargeSize, ImageStretch.Uniform, color, align: Align.Center);

        // Interaction
        switch (state.Active)
        {
            case 0: // Idle
                if (flags.HasFlag(WidgetFlags.Pressed))
                {
                    state.Active = 1;
                    state.StartValue = value;
                    state.StartMouseX = UI.MouseWorldPosition.X;
                    ElementTree.SetCapture();
                }
                break;

            case 1: // Potential scrub (in deadzone)
                if (!Input.IsButtonDownRaw(InputCode.MouseLeft))
                {
                    ElementTree.ReleaseCapture();
                    state.Active = 0;
                    if (wholeBox)
                        UI.SetHot(typeOnClick);
                }
                else
                {
                    var delta = UI.MouseWorldPosition.X - state.StartMouseX;
                    if (MathF.Abs(delta) >= ScrubDeadzone)
                    {
                        state.Active = 2;
                        UI.SetHot(id, state.StartValue);
                    }
                }
                break;

            case 2: // Scrubbing
            {
                var delta = UI.MouseWorldPosition.X - state.StartMouseX;

                var precise = Input.IsShiftDown();
                var activeStep = precise ? fineStep : step;
                var pixelsPerStep = precise ? ScrubPixelsPerStepFine : ScrubPixelsPerStep;
                var newValue = state.StartValue + (delta / pixelsPerStep) * activeStep;
                newValue = Math.Clamp(newValue, min, max);

                if (newValue != value)
                {
                    value = newValue;
                    UI.NotifyChanged(newValue);
                }

                if (!Input.IsButtonDownRaw(InputCode.MouseLeft))
                {
                    ElementTree.ReleaseCapture();
                    UI.ClearHot();
                    state.Active = 0;
                }
                break;
            }
        }

        ElementTree.EndWidget();
        ElementTree.EndCursor();
        ElementTree.EndSize();
        ElementTree.SetLastWidget(id);
        return value;
    }
}
