//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The outliner's public face for editors in other assemblies (as EditorInspector is the
//  inspector's): sections with a header and header buttons, and the tree row every outliner
//  shares (the 3D editors' level outliner, vfx stack and mesh outliner):
//
//    RowOutOfView        asked before each row of a list that can be long, before anything of the row
//                        is drawn: true, the row is out of view and nothing is drawn (its room is
//                        kept, its index counts); a row being renamed is kept
//    BeginRow / EndRow   one row the outliner's width, Control.Height high, lit when chosen or
//                        under the mouse (a drop marker for outliners that drag rows); a
//                        section's rows sit flush, no gap between them
//    Indent, Fold        a depth's indent, then the fold arrow (its own widget: a press toggles
//                        the fold, not the row) or NoFold's empty column, so icons line up
//    Icon, Label, Tag    the kind's icon, the name (ellipsized), a dim note at the right
//    Toggle / Eye        a small icon toggle (a tick at the right end; the eye at the row's left
//                        edge, before the indent, so a section's eyes line up in one column)
//    Link                a word at the right end that does something (Open)
//
//  TreeRow is the whole row of a tree outliner (the mesh outliner's; the vfx stack's look and
//  clicks), immediate mode: the editor keeps the fold, the eye, the tick and the chosen row,
//  draws each row with what they are, and acts on the TreeRowResult.
//
//    layout      the eye first, at the left edge (eyeColumn: an empty column where a row has no
//                eye but its section's rows do, so the names line up); depth 0 is a root (the
//                vfx effect row): no fold column; each depth below it is indented one IndentStep
//                more and has a fold column (the arrow when hasChildren, else empty, so icons
//                line up). Then the icon (none when every row of a section would show the same
//                one), the name (ellipsized; or the rename field while renaming), the tag (dim,
//                right), whatever the caller adds between BeginTreeRow and EndTreeRow, the tick.
//    ids         TreeRowIds: the row's own widget and its fold, eye and tick, four widgets apart
//                (TreeRowIds.At: EditorOutliner's own bases + the row's index, or the caller's
//                bases); the result carries them, for script verbs that move the mouse onto one
//                (EditorAutomation.MoveToUI on UI.GetElementWorldRect).
//    clicks      only the deepest widget under the mouse is pressed: the arrow toggles the fold
//                (FoldToggled) and the chosen row stays; the eye and the tick report EyeToggled /
//                TickToggled and neither choose nor fold; a left press on the row is Pressed
//                (with rowClickFolds and children, FoldToggled too); a right button released on
//                the row is MenuRequested (choose it, open the menu; Pressed isn't set).
//    rename      renaming: the row shows RenameField(renameId, renameText) (renameFocus makes it
//                hot: pass it once); the result has the text typed (RenameText) and RenameExited
//                (the field lost focus: commit). A press on another row should commit the rename
//                first (the caller's, as the vfx stack does).
//

namespace NoZ.Editor;

public static partial class EditorOutliner
{
    private static partial class WidgetIds
    {
        public static partial WidgetId TreeRow { get; }
        public static partial WidgetId TreeFold { get; }
        public static partial WidgetId TreeEye { get; }
        public static partial WidgetId TreeTick { get; }
    }

    // A tree row's widgets: the row, and its fold arrow, eye and tick (each its own widget).
    public readonly struct TreeRowIds(WidgetId row, WidgetId fold, WidgetId eye, WidgetId tick)
    {
        public readonly WidgetId Row = row;
        public readonly WidgetId Fold = fold;
        public readonly WidgetId Eye = eye;
        public readonly WidgetId Tick = tick;

        // The index-th row's ids on EditorOutliner's own bases (one tree outliner shows at a time).
        public static TreeRowIds At(int index) =>
            new(WidgetIds.TreeRow + index, WidgetIds.TreeFold + index, WidgetIds.TreeEye + index, WidgetIds.TreeTick + index);

        // On the caller's bases (an editor that already names its rows' widgets).
        public static TreeRowIds At(int index, WidgetId row, WidgetId fold, WidgetId eye, WidgetId tick) =>
            new(row + index, fold + index, eye + index, tick + index);
    }

    public struct TreeRowResult
    {
        public TreeRowIds Ids;
        public bool Pressed;            // a left press on the row (not on its arrow, eye or tick)
        public bool FoldToggled;        // the arrow (or, with rowClickFolds, the row) was pressed
        public bool EyeToggled;
        public bool TickToggled;
        public bool MenuRequested;      // the right button released over the row
        public bool DoubleClicked;      // a left double click on the row (not on its eye or tick): open what it names
        public bool RenameExited;       // renaming: the field lost focus (commit)
        public string? RenameText;      // renaming: the text as typed
        internal bool Hovered;
        internal bool Foldable;
        internal bool RowClickFolds;
        internal bool? Tick;
        internal bool? Eye;
    }
    public readonly struct AutoSection : IDisposable
    {
        public void Dispose() => Outliner.EndSection();
    }

    public enum RowDrop { None, Before, After, Into }

    // A depth's indent: a fold column and the spacing after it.
    public const float IndentStep = EditorStyle.Icon.SmallSize + EditorStyle.Control.Spacing;

    public static bool IsSectionCollapsed => Outliner.IsSectionCollapsed;

    // The last section's header was pressed this frame (it folds or unfolds).
    public static bool WasHeaderPressed => Outliner.WasHeaderPressed;

    // collapsedState: the editor keeps the fold itself (per document, say): the section shows it
    // and a header press only reports (WasHeaderPressed); null: the outliner keeps it.
    // empty: a header only (no fold arrow, no rows).
    public static AutoSection BeginSection(string name, Sprite? icon = null, Action? content = null, bool collapsible = true, bool? collapsedState = null,
        bool empty = false)
    {
        Outliner.BeginSection(name, icon, content, empty: empty, collapsible: collapsible, collapsedState: collapsedState);
        return new AutoSection();
    }

    // ---- tree rows ----

    public static bool RowOutOfView(bool keep = false) => Outliner.RowOutOfView(keep);

    public static void BeginRow(WidgetId id, bool chosen, bool hoverFill = true, RowDrop drop = RowDrop.None)
    {
        Outliner.RowBegins();
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        ElementTree.BeginSize(Size.Default, EditorStyle.Control.Height);
        var lit = chosen || (hoverFill && UI.IsHovered(id));
        var background = lit ? EditorStyle.Palette.Active : Color.Transparent;
        if (drop == RowDrop.Into) ElementTree.BeginFill(background, borderWidth: 1, borderColor: EditorStyle.Palette.Primary);
        else ElementTree.BeginFill(background);
        if (drop is RowDrop.Before or RowDrop.After)
        {
            ElementTree.BeginAlign(Align.Min, drop == RowDrop.After ? Align.Max : Align.Min);
            ElementTree.BeginSize(Size.Default, new Size(2));
            ElementTree.BeginFill(EditorStyle.Palette.Primary);
            ElementTree.EndFill();
            ElementTree.EndSize();
            ElementTree.EndAlign();
        }
        ElementTree.BeginPadding(EditorStyle.Item.Padding);
        ElementTree.BeginRow(EditorStyle.Control.Spacing);
    }

    public static void EndRow()
    {
        ElementTree.EndRow();
        ElementTree.EndPadding();
        ElementTree.EndFill();
        ElementTree.EndTree();
    }

    public static void Indent(int levels)
    {
        if (levels > 0) ElementTree.Spacer(levels * IndentStep - EditorStyle.Control.Spacing);
    }

    // The fold arrow, its own widget the row's height: true when pressed (toggle the fold).
    public static bool Fold(WidgetId id, bool folded)
    {
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        ElementTree.BeginSize(EditorStyle.Icon.SmallSize, Size.Default);
        var hovered = UI.IsHovered(id);
        ElementTree.Image(folded ? EditorAssets.Sprites.IconFoldoutOpen : EditorAssets.Sprites.IconFoldoutClosed,
            size: new Size2(EditorStyle.Icon.SmallSize, Size.Default), align: Align.Center,
            color: hovered ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText);
        var pressed = ElementTree.WasPressed();
        ElementTree.EndTree();
        return pressed;
    }

    // A row without children: the fold's column, empty.
    public static void NoFold() => ElementTree.Spacer(EditorStyle.Icon.SmallSize);

    // A row's text colour: dim (hidden, off), chosen, or as rows are.
    public static Color TextColor(bool chosen, bool dim = false) =>
        dim ? EditorStyle.Palette.Disabled : chosen ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText;

    public static void Icon(Sprite icon, Color color) =>
        ElementTree.Image(icon, size: new Size2(EditorStyle.Icon.Size, Size.Default), align: Align.Center, color: color);

    // The name: takes the room left, ends in ... where it doesn't fit.
    public static void Label(string text, Color color)
    {
        ElementTree.BeginFlex();
        ElementTree.BeginClip();
        ElementTree.Text(text, UI.DefaultFont, EditorStyle.Text.Size, color, new Align2(Align.Min, Align.Center), TextOverflow.Ellipsis);
        ElementTree.EndClip();
        ElementTree.EndFlex();
    }

    // A dim note at the right: its own width, or (flex > 0) a share of the room that ellipsizes
    // before the name does.
    public static void Tag(string text, Color? color = null, float flex = 0f)
    {
        var c = color ?? EditorStyle.Palette.Disabled;
        if (flex <= 0f)
        {
            ElementTree.Text(text, UI.DefaultFont, EditorStyle.Text.Size, c, new Align2(Align.Max, Align.Center));
            return;
        }
        ElementTree.BeginFlex(flex);
        ElementTree.BeginClip();
        ElementTree.Text(text, UI.DefaultFont, EditorStyle.Text.Size, c, new Align2(Align.Max, Align.Center), TextOverflow.Ellipsis);
        ElementTree.EndClip();
        ElementTree.EndFlex();
    }

    // An icon toggle at a row's right end, brighter under the mouse: true when pressed.
    // offColor: the icon's colour when off (Disabled for an eye, Separator for a tick).
    public static bool Toggle(WidgetId id, Sprite icon, bool on, Color? offColor = null)
    {
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var hovered = UI.IsHovered(id);
        ElementTree.Image(icon, size: new Size2(EditorStyle.Icon.Size, Size.Default), align: Align.Center,
            color: on ? (hovered ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText)
                : hovered ? EditorStyle.Palette.SecondaryText : offColor ?? EditorStyle.Palette.Disabled);
        var pressed = ElementTree.WasPressed();
        ElementTree.EndTree();
        return pressed;
    }

    // ---- the tree row ----

    // The whole row: BeginTreeRow then EndTreeRow, nothing between.
    public static TreeRowResult TreeRow(in TreeRowIds ids, int depth, Sprite? icon, string text,
        bool chosen = false, bool dim = false, bool hasChildren = false, bool open = false,
        bool? tick = null, bool? eye = null, string? tag = null, bool rowClickFolds = false,
        bool renaming = false, WidgetId renameId = default, bool renameFocus = false, string? renameText = null,
        bool eyeColumn = false, bool foldColumn = true)
    {
        var result = BeginTreeRow(ids, depth, icon, text, chosen, dim, hasChildren, open, tick, eye, tag, rowClickFolds,
            renaming, renameId, renameFocus, renameText, eyeColumn: eyeColumn, foldColumn: foldColumn);
        EndTreeRow(ref result);
        return result;
    }

    // The row up to its tag (the eye first, at the left edge); the caller may add trailing items
    // (Toggle, Link, Icon) before EndTreeRow, which draws the tick, ends the row and fills in the
    // clicks. tagFlex > 0: the tag takes that share of the room and ellipsizes (see Tag).
    // eyeColumn: a row without an eye keeps its column empty (its section's other rows have one).
    // foldColumn false: a flat list (no row of its section has children) has no fold column, so
    // the name sits right after the eye.
    public static TreeRowResult BeginTreeRow(in TreeRowIds ids, int depth, Sprite? icon, string text,
        bool chosen = false, bool dim = false, bool hasChildren = false, bool open = false,
        bool? tick = null, bool? eye = null, string? tag = null, bool rowClickFolds = false,
        bool renaming = false, WidgetId renameId = default, bool renameFocus = false, string? renameText = null,
        Color? textColor = null, float tagFlex = 0f, bool eyeColumn = false, bool foldColumn = true)
    {
        var result = new TreeRowResult
        {
            Ids = ids,
            Hovered = UI.IsHovered(ids.Row),
            Foldable = depth > 0 && hasChildren,
            RowClickFolds = rowClickFolds,
            Tick = tick,
            Eye = eye,
        };
        BeginRow(ids.Row, chosen);
        if (eye is { } shown) result.EyeToggled = Eye(ids.Eye, shown);
        else if (eyeColumn) NoEye();
        Indent(depth - 1);
        if (result.Foldable) result.FoldToggled = Fold(ids.Fold, !open);
        else if (depth > 0 && foldColumn) NoFold();

        var color = textColor ?? TextColor(chosen, dim);
        if (icon != null) Icon(icon, color);
        if (renaming)
        {
            ElementTree.BeginFlex();
            if (renameFocus) UI.SetHot(renameId);
            result.RenameText = RenameField(renameId, renameText ?? text);
            result.RenameExited = UI.HotExit();
            ElementTree.EndFlex();
        }
        else Label(text, color);
        if (tag != null) Tag(tag, flex: tagFlex);
        return result;
    }

    public static void EndTreeRow(ref TreeRowResult result)
    {
        var ids = result.Ids;
        if (result.Tick is { } tick)
            result.TickToggled = Toggle(ids.Tick, EditorAssets.Sprites.IconCheck, tick, EditorStyle.Palette.Separator);
        if (UI.WasPressed(ids.Row))
        {
            result.Pressed = true;
            if (result.RowClickFolds && result.Foldable) result.FoldToggled = true;
        }
        if (result.Hovered && Input.WasButtonReleased(InputCode.MouseRight)) result.MenuRequested = true;
        if (result.Hovered && !result.EyeToggled && !result.TickToggled && Input.WasButtonPressed(InputCode.MouseLeftDoubleClick))
            result.DoubleClicked = true;
        EndRow();
    }

    // A word that does something (Open), dim until the mouse is on it: true when pressed.
    public static bool Link(WidgetId id, string text)
    {
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var hovered = UI.IsHovered(id);
        ElementTree.Text(text, UI.DefaultFont, EditorStyle.Text.Size, hovered ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText,
            new Align2(Align.Max, Align.Center));
        var pressed = ElementTree.WasPressed();
        ElementTree.EndTree();
        return pressed;
    }

    // Shown (open eye) or hidden: true when pressed.
    public static bool Eye(WidgetId id, bool visible) =>
        Toggle(id, visible ? EditorAssets.Sprites.IconPreview : EditorAssets.Sprites.IconHidden, visible);

    // The eye's column on a row without one, so the names line up with the rows that have it.
    public static void NoEye() => ElementTree.Spacer(EditorStyle.Icon.Size);

    // Ends a section begun without `using` (BeginSection's AutoSection does the same).
    public static void EndSection() => Outliner.EndSection();

    // Scrolls the outliner so that the next row shows (the view selected it), also one out of view: call it
    // before RowOutOfView.
    public static void RevealRow() => Outliner.RevealRow();

    // A widget of a row, as last drawn, is in view whole.
    public static bool IsInView(WidgetId id) => Outliner.IsInView(id);

    // How far the outliner is scrolled (an editor keeping it per document).
    public static float ScrollOffset
    {
        get => Outliner.ScrollOffset;
        set => Outliner.ScrollOffset = value;
    }

    // An icon button for a section header (Add, ...), as the editors' own.
    public static bool HeaderButton(WidgetId id, Sprite icon)
    {
        ElementTree.BeginAlign(Align.Min, Align.Center);
        var pressed = UI.Button(id, icon, EditorStyle.Inspector.SectionButton);
        ElementTree.EndAlign();
        return pressed;
    }

    // The inline rename box of an outliner row.
    public static string RenameField(WidgetId id, string text)
    {
        ElementTree.BeginMargin(EdgeInsets.TopLeft(2, -2));
        var result = UI.TextInput(id, text, EditorStyle.SpriteEditor.OutlinerRename);
        ElementTree.EndMargin();
        return result;
    }
}
