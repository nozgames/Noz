//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The header strip along the top of a view, laid out like a Blender editor's header: menus and
//  tools on the left, view settings on the right (UI.Flex between). The 3D views' toolbar
//  (View3D.ToolbarUI) is one; any view can draw its own. Inside it: Button (an icon or a word,
//  each with a tooltip), Group (a segmented group: buttons joined on one strip, the chosen one
//  lit), Divider, Gap (an empty space between two groups of the strip: the 3D view's toggles and
//  its shading modes) and Text (a modal operator's status shown in place of the items). The strip is a
//  widget: a press on it, between buttons too, is the strip's, not the view's under it (IsHovered
//  says when the mouse is over it). It is one height whatever it holds (EditorStyle.ViewToolbar.
//  StripHeight), so what is laid out under it doesn't move when its contents change.
//
//  A strip too narrow for its parts folds some into an overflow menu (Overflow, a button at its
//  right end): the view lays the foldable parts out as Segments, measures them (Width) and asks
//  Fits what the strip's width takes (View3D.Toolbar.cs).
//

namespace NoZ.Editor;

public static class ViewToolbar
{
    public readonly struct AutoToolbar : IDisposable
    {
        public void Dispose() => End();
    }

    public readonly struct AutoGroup : IDisposable
    {
        public void Dispose() => EndGroup();
    }

    // The strip at the top of the container it is drawn in (a column the strip's height).
    public static AutoToolbar Begin(WidgetId id)
    {
        UI.BeginColumn();
        UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow));
        UI.BeginRow(id, EditorStyle.ViewToolbar.Root);
        return new AutoToolbar();
    }

    public static void End()
    {
        UI.EndRow();
        UI.EndCursor();
        UI.EndColumn();
    }

    public static bool IsHovered(WidgetId id) => UI.IsHovered(id);

    // active false: greyed out (Blender's inactive header button), still pressable.
    public static bool Button(WidgetId id, Sprite icon, string tooltip, bool isSelected = false, bool active = true)
    {
        var pressed = UI.Button(id, icon, active ? EditorStyle.ViewToolbar.Button : EditorStyle.ViewToolbar.InactiveButton, isSelected);
        EditorUI.Tooltip(id, tooltip);
        return pressed;
    }

    // A button of a vertical column (the 3D view's tool column): its tooltip to its right.
    public static bool ColumnButton(WidgetId id, Sprite icon, string tooltip, bool isSelected, bool active = true)
    {
        var pressed = UI.Button(id, icon, active ? EditorStyle.ViewToolbar.Button : EditorStyle.ViewToolbar.InactiveButton, isSelected);
        EditorUI.Tooltip(id, tooltip, right: true);
        return pressed;
    }

    public static bool Button(WidgetId id, string text, string tooltip, bool isSelected = false)
    {
        var pressed = UI.Button(id, text, EditorStyle.ViewToolbar.TextButton, isSelected);
        EditorUI.Tooltip(id, tooltip);
        return pressed;
    }

    public static AutoGroup Group()
    {
        UI.BeginRow(EditorStyle.ViewToolbar.Group);
        return new AutoGroup();
    }

    public static void EndGroup() => UI.EndRow();

    // Text on the strip (a modal operator's status in place of the items, Blender's header text).
    public static void Text(string text)
    {
        UI.BeginContainer(EditorStyle.ViewToolbar.Header);
        UI.Text(text, EditorStyle.ViewToolbar.HeaderText);
        UI.EndContainer();
    }

    public static void Divider() => UI.Container(EditorStyle.ViewToolbar.Divider);

    // Space between two groups of the strip, GapWidth wide (with the strip's spacing either side).
    public static void Gap() => UI.Container(EditorStyle.ViewToolbar.Gap);

    public static float GapWidth => EditorStyle.ViewToolbar.GapWidth;

    // The tooltip of any widget of the strip (an editor's own control).
    public static void Tooltip(WidgetId id, string text) => EditorUI.Tooltip(id, text);

    // A part of the strip that may fold into the overflow menu: a row of its own, measured.
    public static AutoGroup Segment(WidgetId id)
    {
        UI.BeginRow(id, EditorStyle.ViewToolbar.Segment);
        return new AutoGroup();
    }

    // A widget's width as last laid out (0 before it first is, or while it isn't drawn).
    public static float Width(WidgetId id) => UI.GetElementWorldRect(id).Width;

    // Whether parts this wide (0: absent) fit side by side in a strip `room` wide, with the
    // strip's padding, the gaps between them and the flexible gap between left and right.
    public static bool Fits(float room, params ReadOnlySpan<float> widths)
    {
        var root = EditorStyle.ViewToolbar.Root;
        var needed = root.Padding.Horizontal;
        foreach (var width in widths)
            if (width > 0f) needed += width + root.Spacing;
        return needed <= room;
    }

    public const float OverflowWidth = 42f;

    // The overflow menu's button (at the strip's right end): its items built when it opens.
    public static void Overflow(WidgetId id, Func<PopupMenuItem[]> items)
    {
        if (UI.Button(id, DrawOverflow, EditorStyle.Button.ToggleIcon with { Width = OverflowWidth, Spacing = 4 }, isSelected: UI.IsPopupMenuOpen(id)))
            OpenMenu(id, items());
        EditorUI.Tooltip(id, "More");
    }

    // A menu below a button of the strip.
    public static void OpenMenu(WidgetId id, PopupMenuItem[] items) =>
        UI.OpenPopupMenu(id, items, style: EditorStyle.ContextMenu.Style,
            popupStyle: EditorStyle.PopupBelow with { AnchorRect = UI.GetElementWorldRect(id), ShowChecked = true });

    private static void DrawOverflow()
    {
        UI.Image(EditorAssets.Sprites.IconMenu, EditorStyle.Icon.Primary with { Size = EditorStyle.Icon.LargeSize });
        UI.Image(EditorAssets.Sprites.IconDropdown, EditorStyle.Icon.Primary with { Size = 8 });
    }
}
