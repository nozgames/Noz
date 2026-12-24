//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

internal static partial class Outliner
{
    public struct AutoSection : IDisposable { readonly void IDisposable.Dispose() => EndSection(); }

    private struct SectionState
    {
        public byte Collapsed;
    }

    private static partial class WidgetIds
    {
        public static partial WidgetId Root { get; }
        public static partial WidgetId Scroll { get; }
        public static partial WidgetId ScrollBar { get; }
        public static partial WidgetId Section { get; }
    }

    private static WidgetId _nextSectionId;
    private static bool _sectionCollapsed;
    private static bool _wasHeaderPressed;
    private static bool _sectionOpen;

    public static bool IsSectionCollapsed => _sectionCollapsed;
    public static bool WasHeaderPressed => _wasHeaderPressed;

    public static void UpdateUI()
    {
        _nextSectionId = WidgetIds.Section;
        _sectionOpen = false;

        using var row = UI.BeginRow(WidgetIds.Root, EditorStyle.Inspector.Root);

        // An editor without an outliner of its own leaves the project tree here (a document picked
        // in it opens in its editor), which has a search box above its own scrollable.
        if (Workspace.ActiveEditor is not { HasOutliner: true } editor)
        {
            using (UI.BeginFlex())
            using (UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow)))
                Workspace.ProjectViewUI();
            return;
        }

        using (UI.BeginFlex())
        using (UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow)))
        using (UI.BeginScrollable(WidgetIds.Scroll))
        using (UI.BeginColumn(new ContainerStyle { Spacing = EditorStyle.Control.Spacing }))
        {
            editor.OutlinerUI();
            Finish();
        }

        UI.ScrollBar(WidgetIds.ScrollBar, WidgetIds.Scroll, EditorStyle.Inspector.ScrollBar);
    }

    // How far the outliner is scrolled (an editor keeping it per document).
    public static float ScrollOffset
    {
        get => UI.GetScrollOffset(WidgetIds.Scroll);
        set => UI.SetScrollOffset(WidgetIds.Scroll, MathF.Max(0f, value));
    }

    // Scrolls so a widget laid out last frame (an outliner row) is in view.
    public static void ScrollIntoView(WidgetId id)
    {
        var row = UI.GetElementWorldRect(id);
        var view = UI.GetElementWorldRect(WidgetIds.Scroll);
        if (row.Height <= 0 || view.Height <= 0) return;
        var offset = UI.GetScrollOffset(WidgetIds.Scroll);
        // Out of view: brought to the middle, so the rows around it show too.
        if (row.Y < view.Y || row.Y + row.Height > view.Y + view.Height)
            UI.SetScrollOffset(WidgetIds.Scroll, MathF.Max(0, offset + (row.Y + row.Height * 0.5f) - (view.Y + view.Height * 0.5f)));
    }

    public static AutoSection BeginSection(
        string name,
        Sprite? icon = null,
        Action? content = null,
        bool isActive = false,
        bool collapsed = false,
        bool empty = false,
        bool collapsible = true,
        bool? collapsedState = null)
    {
        BeginSectionCore(name, icon, content, isActive, collapsed, empty, collapsible, collapsedState);
        return new AutoSection();
    }

    public static void Section(
        string name,
        Sprite? icon = null,
        Action? content = null,
        bool isActive = false,
        bool collapsed = false,
        bool empty = false,
        bool collapsible = true)
    {
        if (_sectionOpen)
            EndSection();

        BeginSectionCore(name, icon, content, isActive, collapsed, empty, collapsible, null);
        _sectionOpen = true;
    }

    private static void BeginSectionCore(
        string name,
        Sprite? icon,
        Action? content,
        bool isActive,
        bool collapsed,
        bool empty,
        bool collapsible,
        bool? collapsedState)
    {
        var sectionId = _nextSectionId++;

        ElementTree.BeginColumn();

        // header
        ElementTree.BeginTree();
        ref var state = ref ElementTree.BeginWidget<SectionState>(sectionId);
        var flags = ElementTree.GetWidgetFlags();
        var hovered = collapsible && flags.HasFlag(WidgetFlags.Hovered);

        _wasHeaderPressed = collapsible && flags.HasFlag(WidgetFlags.Pressed);
        // The editor's own fold (collapsedState): shown as it says, a press only reported.
        _sectionCollapsed = collapsible && (empty || (collapsedState ?? state.Collapsed != 0) || collapsed);

        if (_wasHeaderPressed && collapsedState == null)
            state.Collapsed = (byte)(state.Collapsed != 0 ? 0 : 1);

        var iconColor = isActive ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText;
        var headerBg = hovered ? EditorStyle.Palette.Active : EditorStyle.Palette.Separator;
        var chevron = _sectionCollapsed
            ? EditorAssets.Sprites.IconFoldoutOpen
            : EditorAssets.Sprites.IconFoldoutClosed;

        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        ElementTree.BeginFill(headerBg, radius: BorderRadius.Only(
            topLeft: EditorStyle.Control.BorderRadius,
            topRight: EditorStyle.Control.BorderRadius,
            bottomLeft: _sectionCollapsed ? EditorStyle.Control.BorderRadius : 0,
            bottomRight: _sectionCollapsed ? EditorStyle.Control.BorderRadius : 0));
        ElementTree.BeginPadding(EdgeInsets.LeftRight(8));

        ElementTree.BeginRow(EditorStyle.Control.Spacing);
        if (!collapsible)
        {
            // no chevron, no spacer — text aligns to left padding
        }
        else if (empty)
            ElementTree.Spacer(EditorStyle.Icon.Size);
        else
            ElementTree.Image(chevron, EditorStyle.Icon.Size, ImageStretch.Uniform, iconColor, 1.0f, Align.Center);

        if (icon != null)
            ElementTree.Image(icon, EditorStyle.Control.IconSize, ImageStretch.Uniform, iconColor, 1.0f, new Align2(Align.Center, Align.Center));

        ElementTree.Text(name, UI.DefaultFont, EditorStyle.Control.TextSize, EditorStyle.Palette.SecondaryText, new Align2(Align.Min, Align.Center));
        ElementTree.Flex();

        content?.Invoke();

        ElementTree.EndTree();

        // content

        if (!_sectionCollapsed)
        {
            ElementTree.BeginPadding(new EdgeInsets(
                EditorStyle.Control.Spacing,
                EditorStyle.Control.Spacing,
                0,
                EditorStyle.Control.Spacing));
            // The rows sit flush (a list reads as one block, as every outliner's).
            ElementTree.BeginColumn();
        }
    }

    public static void Finish()
    {
        if (_sectionOpen)
        {
            EndSection();
            _sectionOpen = false;
        }
    }

    public static void EndSection()
    {
        if (!_sectionCollapsed)
        {
            ElementTree.EndColumn();
            ElementTree.EndPadding();
        }

        _sectionCollapsed = false;

        ElementTree.EndColumn();

        _sectionOpen = false;
    }
}
