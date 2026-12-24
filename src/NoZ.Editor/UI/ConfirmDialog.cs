//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static partial class ConfirmDialog
{
    private static partial class WidgetIds 
    {
        public static partial WidgetId Yes { get; }
        public static partial WidgetId No { get; }
        public static partial WidgetId Close { get; }
    }

    private static bool _visible;
    private static bool _focus;     // shown since the last frame, or outside of one (the window asked to close)
    private static string _message = string.Empty;
    private static Action? _onConfirm;
    private static Action? _pendingConfirm;
    private static string _yesText = "Yes";
    private static string _noText = "No";

    public static bool IsVisible => _visible;
    public static string Message => _message;

    public static void Init()
    {
    }

    public static void Shutdown()
    {
        _visible = false;
        _message = string.Empty;
        _onConfirm = null;
        _pendingConfirm = null;
    }

    public static void Show(string message, Action onConfirm, string yes="Yes", string no="No")
    {
        _yesText = yes;
        _noText = no; 
        _message = message;
        _onConfirm = onConfirm;
        _visible = _focus = true;
    }

    public static void Close()
    {
        _visible = false;
        _message = string.Empty;
        _onConfirm = null;
        UI.ClearHot();
    }

    public static void Update()
    {
        var pending = _pendingConfirm;
        _pendingConfirm = null;
        pending?.Invoke();

        if (!_visible)
            return;

        if (Input.WasButtonPressed(InputCode.KeyEscape))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            Close();
            return;
        }

        if (Input.WasButtonPressed(InputCode.KeyEnter))
        {
            Input.ConsumeButton(InputCode.KeyEnter);
            var callback = _onConfirm;
            Close();
            callback?.Invoke();
            return;
        }
    }

    public static void UpdateUI()
    {
        if (!_visible)
            return;

        if (_focus) UI.SetHot(WidgetIds.No);
        _focus = false;
        Action? executed = null;

        using (UI.BeginContainer(WidgetIds.Close, EditorStyle.Confirm.Backdrop))
        {
            // A message of several lines: each wrapped, in a column of its own width.
            var lines = _message.Split('\n');
            using (UI.BeginColumn(lines.Length > 1 ? EditorStyle.Confirm.Wide : EditorStyle.Confirm.Root))
            {
                foreach (var line in lines)
                    UI.Text(line, lines.Length > 1 ? EditorStyle.Confirm.Line : EditorStyle.Confirm.MessageLabel);

                using (UI.BeginRow(EditorStyle.Confirm.ButtonContainer))
                {
                    if (UI.Button(WidgetIds.Yes, _yesText, EditorStyle.Button.Primary))
                        executed = _onConfirm;

                    if (UI.Button(WidgetIds.No, _noText, EditorStyle.Button.Secondary))
                    {
                        Input.ConsumeButton(InputCode.MouseLeft);
                        Close();
                    }
                }
            }

            if (UI.WasPressed())
            {
                Input.ConsumeButton(InputCode.MouseLeft);
                Close();
            }
        }

        if (executed != null)
        {
            Input.ConsumeButton(InputCode.MouseLeft);
            Close();
            // Earlier UI elements may still reference resources destroyed by this
            // action. Run it before layout on the next update, after this frame draws.
            _pendingConfirm = executed;
        }
    }
}
