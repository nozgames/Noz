//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The project tree: what the left panel shows in the workspace and in an editor without an
//  outliner of its own (Outliner.UpdateUI). A search box that stays at the top, and under it the
//  project's folders and files as they are on disk (ProjectTree: the folds, the search, the rows).
//  Only the rows in view are drawn. Nothing about it is kept in UI widget state, which is gone a
//  frame after the tree stops being drawn (an editor's outliner in its place).
//

namespace NoZ.Editor;

public static partial class Workspace
{
    private static partial class WidgetIds
    {
        public static partial WidgetId TreeSearch { get; }
        public static partial WidgetId TreeSearchClear { get; }
        public static partial WidgetId TreeScroll { get; }
        public static partial WidgetId TreeScrollBar { get; }
        public static partial WidgetId TreeRow { get; }
    }

    private const float TreeRowHeight = EditorStyle.Control.Height;
    private const float TreeIndent = 16f;
    // Rows drawn past each end of the view: the wheel and the scroll bar move it after the rows
    // are chosen.
    private const int TreeOverscan = 8;

    private static bool _projectFilesStale = true;
    private static bool _treeSearchFocused;
    private static float _treeViewHeight = 1000f;       // as last laid out

    public static ProjectTree ProjectTree { get; } = new();

    // The project's files as they are now, put in the tree when they changed.
    internal static void UpdateProjectTree()
    {
        if (_projectFilesStale)
        {
            _projectFilesStale = false;
            ProjectTree.SetFiles(Project.Path, Project.SourcePaths, Project.Documents.Select(d => new ProjectTree.File(d.Path, d)));
        }
    }

    internal static void ProjectViewUI()
    {
        UpdateProjectTree();

        using var column = UI.BeginColumn(new ContainerStyle { Spacing = EditorStyle.Control.Spacing });
        TreeSearchUI();
        using (UI.BeginFlex())
        using (UI.BeginRow())
        {
            using (UI.BeginFlex())
            using (UI.BeginScrollable(WidgetIds.TreeScroll))
                TreeRowsUI();
            UI.ScrollBar(WidgetIds.TreeScrollBar, WidgetIds.TreeScroll, EditorStyle.Inspector.ScrollBar);
        }
    }

    private static void TreeSearchUI()
    {
        // The text box gave up its focus on the key already (before the UI is built).
        if (_treeSearchFocused && Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            ClearTreeSearch();
        }

        using (UI.BeginRow(EditorStyle.ProjectTree.Search))
        {
            using (UI.BeginFlex())
                ProjectTree.Search = UI.TextInput(WidgetIds.TreeSearch, ProjectTree.Search, EditorStyle.ProjectTree.SearchTextBox,
                    "Search...", icon: EditorAssets.Sprites.IconSearch);
            _treeSearchFocused = ElementTree.IsHot(WidgetIds.TreeSearch);

            if (ProjectTree.Search.Length > 0 &&
                UI.Button(WidgetIds.TreeSearchClear, EditorAssets.Sprites.IconClose, EditorStyle.Inspector.SectionButton))
                ClearTreeSearch();
        }
    }

    private static void ClearTreeSearch()
    {
        UI.ClearHot(WidgetIds.TreeSearch);
        ProjectTree.Search = "";
    }

    private static void TreeRowsUI()
    {
        // A scrollable drawn last frame has its content's height; one that comes back starts empty.
        var shown = ElementTree.GetWidgetState<ScrollState>(WidgetIds.TreeScroll).ContentHeight > 0;
        var offset = ProjectTree.UpdateScroll(shown, UI.GetScrollOffset(WidgetIds.TreeScroll));
        UI.SetScrollOffset(WidgetIds.TreeScroll, offset);
        if (UI.GetElementRect(WidgetIds.TreeScroll).Height is > 0 and var height) _treeViewHeight = height;

        var rows = ProjectTree.Rows;
        if (rows.Count == 0)
        {
            using (UI.BeginContainer(EditorStyle.ProjectTree.Hint))
                UI.Text(ProjectTree.IsSearching ? "No matches" : "No assets", EditorStyle.Text.Secondary);
            return;
        }

        offset = Math.Clamp(offset, 0, Math.Max(0, rows.Count * TreeRowHeight - _treeViewHeight));
        var start = Math.Max(0, (int)(offset / TreeRowHeight) - TreeOverscan);
        var end = Math.Min(rows.Count, (int)((offset + _treeViewHeight) / TreeRowHeight) + 1 + TreeOverscan);

        var pressed = -1;
        using (UI.BeginColumn())
        {
            if (start > 0) UI.Spacer(start * TreeRowHeight);
            for (var i = start; i < end; i++)
                if (TreeRowUI(WidgetIds.TreeRow + i, rows[i]))
                    pressed = i;
            if (end < rows.Count) UI.Spacer((rows.Count - end) * TreeRowHeight);
        }
        if (pressed < 0) return;

        if (rows[pressed].Folder is { } folder)
            ProjectTree.Toggle(folder);
        else if (rows[pressed].File!.Document is { IsDisposed: false } doc)
        {
            // While editing, a document picked here opens in its editor (switching collections under
            // an editor moved its camera); in the workspace it is shown, selected and framed.
            if (State == WorkspaceState.Edit)
                BeginEdit(doc);
            else
                SelectAndFrame(doc);
        }
    }

    private static bool TreeRowUI(WidgetId id, in ProjectTree.Row row)
    {
        ElementTree.BeginTree();
        ElementTree.BeginWidget(id);
        var lit = ElementTree.IsHovered() || row.File?.Document?.IsSelected == true;
        var pressed = ElementTree.WasPressed();

        // A file has no arrow: its icon is under its folder's name.
        var left = row.Depth * TreeIndent + 4 + (row.Folder == null ? EditorStyle.Icon.Size + EditorStyle.Control.Spacing : 0);
        ElementTree.BeginSize(Size.Default, TreeRowHeight);
        ElementTree.BeginFill(lit ? EditorStyle.Palette.Active : Color.Transparent, radius: EditorStyle.Control.BorderRadius);
        ElementTree.BeginPadding(new EdgeInsets(0, left, 0, EditorStyle.Control.Spacing));
        ElementTree.BeginRow(EditorStyle.Control.Spacing);

        if (row.Folder is { } folder)
        {
            ElementTree.Image(row.Open ? EditorAssets.Sprites.IconFoldoutClosed : EditorAssets.Sprites.IconFoldoutOpen,
                EditorStyle.Icon.Size, ImageStretch.Uniform, EditorStyle.Palette.SecondaryText, 1.0f, Align.Center);
            ElementTree.Image(row.Open ? EditorAssets.Sprites.IconFolderOpen : EditorAssets.Sprites.IconFolder,
                EditorStyle.Icon.HugeSize, ImageStretch.Uniform, EditorStyle.Palette.SecondaryText, 1.0f, Align.Center);
            EditorOutliner.Label(folder.Name, EditorStyle.Palette.Content);
        }
        else
        {
            if (row.File!.Document?.View().Icon?.Invoke() is { } icon)
                ElementTree.Image(icon, EditorStyle.Control.IconSize, ImageStretch.Uniform, EditorStyle.Palette.SecondaryText, 1.0f,
                    new Align2(Align.Center, Align.Center));
            EditorOutliner.Label(row.File.Name, EditorStyle.Palette.Content);
        }

        ElementTree.EndTree();
        return pressed;
    }

    internal static void InvalidateProjectView() => _projectFilesStale = true;
}
