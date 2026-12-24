//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static partial class FloatingToolbar
{
    public struct AutoFloatingToolbar : IDisposable
    {
        readonly void IDisposable.Dispose() => End();
    }

    private static bool _rowOpen;

    // id: the toolbar's own box (its size last frame: UI.GetElementWorldRect).
    public static AutoFloatingToolbar Begin(WidgetId id = default)
    {
        UI.BeginColumn();
        UI.Flex();
        UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow));
        UI.BeginColumn(id, EditorStyle.FloatingToolbar.Root);
        UI.BeginRow(EditorStyle.FloatingToolbar.Row);
        _rowOpen = true;
        return new AutoFloatingToolbar();
    }

    public static void Row()
    {
        if (_rowOpen)
            UI.EndRow();

        UI.BeginRow(EditorStyle.FloatingToolbar.Row);
        _rowOpen = true;
    }

    public static void End()
    {
        if (_rowOpen)
        {
            UI.EndRow();
            _rowOpen = false;
        }

        UI.EndColumn();
        UI.EndCursor();
        UI.EndColumn();
    }

    public static void Divider()
    {
        UI.Container(EditorStyle.FloatingToolbar.Divider);
    }

    public static bool Button(WidgetId id, Sprite icon, bool isSelected = false)
    {
        return UI.Button(id, icon, EditorStyle.FloatingToolbar.ToolButton, isSelected);
    }

    // A button that says what it does in a word (a playback speed, ...).
    public static bool Button(WidgetId id, string text, bool isSelected = false)
    {
        return UI.Button(id, text, EditorStyle.FloatingToolbar.ToolButton with
        {
            Width = Size.Fit, MinWidth = EditorStyle.Control.Height, FontSize = EditorStyle.Text.Size,
            Padding = EdgeInsets.LeftRight(6),
        }, isSelected);
    }

    public static Color ColorButton(WidgetId id, Color color)
    {
        return EditorUI.ColorButton(id, color, style: new ColorButtonStyle { Popup = EditorStyle.PopupAbove });
    }
}
