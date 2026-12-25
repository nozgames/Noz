//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The left panel's editor outliner. Only the rows in view are drawn, however many there are: a row asks
//  RowOutOfView first and draws nothing when it is true; a spacer keeps its room. Where a row is follows from
//  what was drawn above it (_y), so every row is Control.Height high, and calls RowBegins (EditorOutliner's do).
//  In order, for each row: its index (its widgets' ids) counts up whether it is drawn or not.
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

    private const float RowHeight = EditorStyle.Control.Height;
    private const float Overscan = 8 * RowHeight;       // drawn past each end of the view
    private static float _y;                            // how far down what comes next is
    private static float _skipped;                      // the rows out of view since the last one drawn
    private static float _viewTop, _viewHeight;
    private static float _contentHeight;                // last frame's
    private static float? _reveal;                      // a row to bring into view: its top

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
            BeginRows();
            editor.OutlinerUI();
            Finish();
            _contentHeight = _y;
        }

        UI.ScrollBar(WidgetIds.ScrollBar, WidgetIds.Scroll, EditorStyle.Inspector.ScrollBar);
    }

    // How far the outliner is scrolled (an editor keeping it per document).
    public static float ScrollOffset
    {
        get => UI.GetScrollOffset(WidgetIds.Scroll);
        set
        {
            _viewTop = MathF.Max(0f, value);
            UI.SetScrollOffset(WidgetIds.Scroll, _viewTop);
        }
    }

    // ---- the rows in view ----

    private static void BeginRows()
    {
        var height = UI.GetElementRect(WidgetIds.Scroll).Height;
        _viewHeight = height > 0 ? height : UI.ScreenSize.Y;
        _viewTop = ScrollOffset;
        // Out of view: brought to the middle, so the rows around it show too.
        if (_reveal is { } top && (top < _viewTop || top + RowHeight > _viewTop + _viewHeight))
            ScrollOffset = MathF.Min(top + (RowHeight - _viewHeight) * 0.5f, MathF.Max(0f, _contentHeight - _viewHeight));
        _reveal = null;
        _y = _skipped = 0f;
    }

    // The next row is not to be drawn. keep: draw it all the same (one that is being renamed: its box would lose
    // the keys).
    public static bool RowOutOfView(bool keep = false)
    {
        if (!keep && (_y + RowHeight < _viewTop - Overscan || _y > _viewTop + _viewHeight + Overscan))
        {
            _skipped += RowHeight;
            _y += RowHeight;
            return true;
        }
        FlushSkipped();
        return false;
    }

    public static void RowBegins() => _y += RowHeight;

    // The next row comes into view with the next frame.
    public static void RevealRow() => _reveal = _y;

    public static bool IsInView(WidgetId id)
    {
        var (row, view) = (UI.GetElementWorldRect(id), UI.GetElementWorldRect(WidgetIds.Scroll));
        return row.Height > 0 && row.Y >= view.Y - 0.5f && row.Bottom <= view.Bottom + 0.5f;
    }

    private static void FlushSkipped()
    {
        if (_skipped > 0f) ElementTree.Spacer(_skipped);
        _skipped = 0f;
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
        if (_y > 0f) _y += EditorStyle.Control.Spacing;
        _y += EditorStyle.Control.Height;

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
            _y += EditorStyle.Control.Spacing;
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
            FlushSkipped();
            ElementTree.EndColumn();
            ElementTree.EndPadding();
        }

        _sectionCollapsed = false;

        ElementTree.EndColumn();

        _sectionOpen = false;
    }
}
