//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public static partial class AssetPalette
{
    private const int MaxFilteredItems = 1024;
    // The rows drawn at most: before the list's first layout its height is unknown and the
    // collection asks for every item, which overflowed the UI's frame data with a large project.
    private const int MaxDrawnItems = 64;
    private const float GridCellSize = 60.0f;
    private const float GridLabelHeight = 14.0f;
    private const float GridCellSpacing = 4.0f;
    private const float MinFolderWidth = 30.0f;     // less isn't worth reading

    private static partial class WidgetIds
    {
        public static partial WidgetId Close { get; }
        public static partial WidgetId Search { get; }
        public static partial WidgetId AssetList { get; }
        public static partial WidgetId Item { get; }
        public static partial WidgetId ScrollBar { get; }
    }

    private static string _text = string.Empty;
    private static string _lastFilterText = string.Empty;
    private static readonly Document?[] _filteredItems = new Document?[MaxFilteredItems];
    // What fits the window (Fit): the palette's width, the rows in view, the grid's columns.
    private static float _width = EditorStyle.AssetPalette.Width;
    private static int _visibleRows;
    private static int _gridColumns = 1;
    private static readonly string[] _filteredFolders = new string[MaxFilteredItems];
    private static int _filteredCount;
    private static int _selectedIndex;
    private static bool _scrollToSelection;
    private static AssetType _assetTypeFilter;
    private static bool _useGrid;
    private static Action<Document>? _onPicked;
    private static Func<Document, bool>? _filter;

    public static bool IsOpen { get; private set; }

    public static void Open(AssetType assetTypeFilter = default, bool grid = false,
        Action<Document>? onPicked = null, Func<Document, bool>? filter = null)
    {
        if (IsOpen) return;
        if (CommandPalette.IsOpen) return;

        IsOpen = true;
        _assetTypeFilter = assetTypeFilter;
        _useGrid = grid || assetTypeFilter == AssetType.Sprite;
        _onPicked = onPicked;
        _filter = filter;
        _text = string.Empty;
        _lastFilterText = string.Empty;
        _selectedIndex = 0;
        _filteredCount = 0;

        Fit();
        UpdateFilter();
        UI.SetHot(WidgetIds.Search);
    }

    public static void OpenSprites(Action<Document>? onPicked = null, Func<Document, bool>? filter = null) =>
        Open(AssetType.Sprite, grid: true, onPicked: onPicked, filter: filter);

    public static void OpenSounds(Action<Document>? onPicked = null, Func<Document, bool>? filter = null) =>
        Open(AssetType.Sound, onPicked: onPicked, filter: filter);

    public static void Close()
    {
        if (!IsOpen) return;

        UI.ClearHot();

        IsOpen = false;
        _text = string.Empty;
        _lastFilterText = string.Empty;
        _filteredCount = 0;
        _selectedIndex = 0;
        _onPicked = null;
        _filter = null;
    }

    public static void Update()
    {
        if (!IsOpen)
            return;

        if (Input.WasButtonPressed(InputCode.KeyEscape))
        {
            Input.ConsumeButton(InputCode.KeyEscape);
            Close();
            return;
        }

        if (Input.WasButtonPressed(InputCode.KeyEnter) ||
            Input.WasButtonPressed(InputCode.MouseLeftDoubleClick))
        {
            SelectCurrent();
            Close();
            return;
        }

        if (_assetTypeFilter == AssetType.Sound && Input.WasButtonPressed(InputCode.KeySpace))
        {
            Input.ConsumeButton(InputCode.KeySpace);
            PlayStopSelected();
        }

        if (_useGrid)
            UpdateGridNavigation();
        else
            UpdateListNavigation();

        if (_text != _lastFilterText)
        {
            UpdateFilter();
            _lastFilterText = _text;
            // Other items: from the first, which is the one selected.
            _scrollToSelection = true;
        }
    }

    private static void UpdateListNavigation()
    {
        if (Input.WasButtonPressed(InputCode.KeyUp, allowRepeat: true))
        {
            _selectedIndex = Math.Max(0, _selectedIndex - 1);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyDown, allowRepeat: true))
        {
            _selectedIndex = Math.Min(_filteredCount - 1, _selectedIndex + 1);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyPageUp, allowRepeat: true))
        {
            _selectedIndex = Math.Max(0, _selectedIndex - 10);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyPageDown, allowRepeat: true))
        {
            _selectedIndex = Math.Min(_filteredCount - 1, _selectedIndex + 10);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyHome))
        {
            _selectedIndex = 0;
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyEnd))
        {
            _selectedIndex = Math.Max(0, _filteredCount - 1);
            _scrollToSelection = true;
        }
    }

    private static void UpdateGridNavigation()
    {
        if (Input.WasButtonPressed(InputCode.KeyUp, allowRepeat: true))
        {
            _selectedIndex = Math.Max(0, _selectedIndex - _gridColumns);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyDown, allowRepeat: true))
        {
            _selectedIndex = Math.Min(_filteredCount - 1, _selectedIndex + _gridColumns);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyLeft, allowRepeat: true))
        {
            _selectedIndex = Math.Max(0, _selectedIndex - 1);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyRight, allowRepeat: true))
        {
            _selectedIndex = Math.Min(_filteredCount - 1, _selectedIndex + 1);
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyHome))
        {
            _selectedIndex = 0;
            _scrollToSelection = true;
        }

        if (Input.WasButtonPressed(InputCode.KeyEnd))
        {
            _selectedIndex = Math.Max(0, _filteredCount - 1);
            _scrollToSelection = true;
        }
    }

    public static void UpdateUI()
    {
        if (!IsOpen) return;

        Fit();

        using (UI.BeginContainer(WidgetIds.Close))
            if (UI.WasPressed())
                Close();

        using (UI.BeginColumn(EditorStyle.AssetPalette.Root with { Width = _width }))
        {
            var placeholder = _assetTypeFilter == AssetType.Sprite
                ? "Search sprites..."
                : "Search assets...";

            _text = UI.TextInput(WidgetIds.Search, _text, EditorStyle.AssetPalette.SearchTextBox, placeholder,
                icon: EditorAssets.Sprites.IconSearch);

            UI.Container(EditorStyle.AssetPalette.Separator);

            // Whole rows: the view is so many of them high.
            using (UI.BeginRow(new ContainerStyle { Height = _visibleRows * RowHeight }))
            {
                using (UI.BeginFlex())
                {
                    if (_filteredCount == 0)
                        using (UI.BeginContainer(EditorStyle.AssetPalette.Hint))
                            UI.Text("No matches", EditorStyle.Text.Secondary);
                    else if (_useGrid)
                        GridUI();
                    else
                        ListUI();
                }

                UI.ScrollBar(WidgetIds.ScrollBar, WidgetIds.AssetList, EditorStyle.CommandPalette.ScrollBar);
            }
        }
    }

    // A row's height, in the grid with the gap under it.
    private static float RowHeight => _useGrid ? GridCellSize + GridLabelHeight + GridCellSpacing : EditorStyle.AssetPalette.RowHeight;

    // The list's or the grid's own width.
    private static float ListWidth =>
        _width - EditorStyle.AssetPalette.Root.Padding.Horizontal - EditorStyle.CommandPalette.ScrollBar.Width - EditorStyle.CommandPalette.ScrollBar.Padding * 2;

    private static void Fit()
    {
        const float Margin = 12f;       // kept free round it
        const float Above = EditorStyle.Control.Height + 1 + EditorStyle.Control.Spacing * 4;   // the search box, the line, the padding
        var window = UI.ScreenSize;
        _width = window.X <= 0 ? EditorStyle.AssetPalette.Width : MathF.Min(EditorStyle.AssetPalette.Width, window.X - Margin * 2);
        var most = _useGrid ? EditorStyle.AssetPalette.GridRows : EditorStyle.AssetPalette.ListRows;
        _visibleRows = window.Y <= 0 ? most : Math.Clamp((int)((window.Y - Margin * 2 - Above) / RowHeight), 1, most);
        _gridColumns = Math.Max(1, (int)((ListWidth + GridCellSpacing) / (GridCellSize + GridCellSpacing)));
    }

    private static void ListUI()
    {
        using (UI.BeginScrollable(WidgetIds.AssetList, new ScrollableStyle { ScrollSpeed = RowHeight }))
        {
            ScrollToSelection();

            var listLayout = new CollectionLayout
            {
                Columns = 1,
                ItemHeight = EditorStyle.AssetPalette.RowHeight,
            };

            using (UI.BeginCollection(WidgetIds.AssetList, listLayout, _filteredCount, out var startIndex, out var endIndex))
            {
                endIndex = Math.Min(endIndex, startIndex + MaxDrawnItems);
                for (var i = startIndex; i < endIndex; i++)
                {
                    var doc = _filteredItems[i];
                    if (doc == null) continue;

                    using (UI.BeginRow(
                        id: WidgetIds.Item + i,
                        style: i == _selectedIndex
                            ? EditorStyle.AssetPalette.SelectedItem
                            : EditorStyle.AssetPalette.Item))
                    {
                        // A thumbnail takes the size of what it is in: without this square, half the row.
                        using (UI.BeginContainer(EditorStyle.AssetPalette.Thumbnail))
                            ThumbnailUI(doc, EditorStyle.AssetPalette.IconSize, EditorStyle.Palette.SecondaryText);

                        NameAndFolderUI(doc.Name, _filteredFolders[i]);

                        if (UI.WasPressed())
                            _selectedIndex = i;
                    }
                }
            }
        }
    }

    // The name in full as long as it fits, the folder at the right in what it leaves.
    private static void NameAndFolderUI(string name, string folder)
    {
        var style = EditorStyle.AssetPalette.Item;
        var room = ListWidth - style.Padding.Horizontal - EditorStyle.AssetPalette.ThumbnailSize - style.Spacing;
        var width = MathF.Ceiling(TextRender.Measure(name, UI.DefaultFont, EditorStyle.Control.TextSize).X) + 1;
        var left = room - width - style.Spacing;
        if (folder.Length == 0 || left < MinFolderWidth)
        {
            EditorOutliner.Label(name, EditorStyle.Palette.Content);
            return;
        }
        ElementTree.BeginSize(width, Size.Default);
        ElementTree.Text(name, UI.DefaultFont, EditorStyle.Control.TextSize, EditorStyle.Palette.Content, new Align2(Align.Min, Align.Center));
        ElementTree.EndSize();
        EditorOutliner.Tag(folder, flex: 1f);
    }

    private static void ThumbnailUI(Document doc, float iconSize, Color iconColor)
    {
        if (doc.DrawThumbnail()) return;
        if (doc.View().Icon?.Invoke() is { } icon)
            UI.Image(icon, new ImageStyle { Size = iconSize, Color = iconColor, Align = Align.Center });
    }

    private static void GridUI()
    {
        using (UI.BeginScrollable(WidgetIds.AssetList, new ScrollableStyle { ScrollSpeed = RowHeight }))
        {
            ScrollToSelection();

            var gridLayout = new CollectionLayout
            {
                Columns = _gridColumns,
                ItemWidth = GridCellSize,
                ItemHeight = GridCellSize + GridLabelHeight,
                Spacing = GridCellSpacing,
            };

            using (UI.BeginCollection(WidgetIds.AssetList, gridLayout, _filteredCount, out var startIndex, out var endIndex))
            {
                endIndex = Math.Min(endIndex, startIndex + MaxDrawnItems);
                for (var i = startIndex; i < endIndex; i++)
                {
                    var doc = _filteredItems[i];
                    if (doc == null) continue;

                    var isSelected = i == _selectedIndex;

                    using (UI.BeginColumn(WidgetIds.Item + i, new ContainerStyle
                    {
                        Width = GridCellSize,
                        Height = gridLayout.ItemHeight,
                    }))
                    {
                        using (UI.BeginContainer(new ContainerStyle
                        {
                            Width = GridCellSize,
                            Height = GridCellSize,
                            Background = isSelected ? EditorStyle.Palette.Active : EditorStyle.Palette.Control,
                            BorderRadius = EditorStyle.Control.BorderRadius,
                            AlignX = Align.Center,
                            AlignY = Align.Center,
                        }))
                            ThumbnailUI(doc, 24, isSelected ? EditorStyle.Palette.Content : EditorStyle.Palette.SecondaryText);

                        UI.Text(doc.Name, EditorStyle.AssetPalette.GridLabel);

                        if (UI.WasPressed())
                            _selectedIndex = i;
                    }
                }
            }
        }
    }

    private static void PlayStopSelected()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _filteredCount)
            return;

        if (_filteredItems[_selectedIndex] is not SoundDocument doc)
            return;

        if (doc.IsPlaying)
            doc.Stop();
        else if (doc.CanPlay)
            doc.Play();
    }

    private static void SelectCurrent()
    {
        if (_selectedIndex < 0 || _selectedIndex >= _filteredCount)
            return;

        var doc = _filteredItems[_selectedIndex];
        if (doc == null)
            return;

        if (_onPicked != null)
        {
            _onPicked(doc);
            return;
        }

        // From an editor the picked document opens in its own; in the workspace it is shown in its
        // collection, selected and framed.
        if (Workspace.State == WorkspaceState.Edit)
            Workspace.BeginEdit(doc);
        else
            Workspace.SelectAndFrame(doc);
    }

    private static void UpdateFilter()
    {
        _filteredCount = 0;
        _selectedIndex = 0;

        var filter = _text.Trim();

        foreach (var doc in Project.Documents)
        {
            if (_filteredCount >= MaxFilteredItems)
                break;

            if (!doc.Loaded || !doc.PostLoaded)
                continue;

            if (_assetTypeFilter != default && doc.Def.Type != _assetTypeFilter)
                continue;

            if (_filter != null && !_filter(doc))
                continue;

            if (!string.IsNullOrEmpty(filter) && !doc.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;

            _filteredItems[_filteredCount++] = doc;
        }

        // Sort alphabetically
        _filteredItems.AsSpan(0, _filteredCount).Sort((a, b) =>
            StringComparer.OrdinalIgnoreCase.Compare(a!.Name, b!.Name));

        Workspace.UpdateProjectTree();
        for (var i = 0; i < _filteredCount; i++)
            _filteredFolders[i] = Workspace.ProjectTree.FolderOf(_filteredItems[i]!);
    }

    // Called as the list is built: before that this frame has no widget to set a scroll on.
    private static void ScrollToSelection()
    {
        if (!_scrollToSelection) return;
        _scrollToSelection = false;

        var itemTop = _selectedIndex / (_useGrid ? _gridColumns : 1) * RowHeight;
        var viewHeight = _visibleRows * RowHeight;
        var scroll = UI.GetScrollOffset(WidgetIds.AssetList);
        UI.SetScrollOffset(WidgetIds.AssetList, Math.Clamp(scroll, itemTop + RowHeight - viewHeight, itemTop));
    }

    // For the `workspace palette` script verb: what is shown, what is selected and whether its
    // whole row is in view.
    internal static string Describe()
    {
        if (!IsOpen) return "palette: closed";
        var selected = _selectedIndex >= 0 && _selectedIndex < _filteredCount ? _filteredItems[_selectedIndex] : null;
        var view = UI.GetElementWorldRect(WidgetIds.AssetList);
        var item = UI.GetElementWorldRect(WidgetIds.Item + _selectedIndex);
        var inView = selected != null && item.Height > 0 && item.Y >= view.Y - 0.5f && item.Y + item.Height <= view.Y + view.Height + 0.5f;
        return FormattableString.Invariant(
            $"palette: {(_useGrid ? $"grid of {_gridColumns}" : "list")}, '{_text}', {_filteredCount} items, {_visibleRows} rows in view, width {_width:0.#}, scroll {UI.GetScrollOffset(WidgetIds.AssetList):0.#}, selected {selected?.Name ?? "none"}{(selected == null ? "" : inView ? " (in view)" : " (out of view)")}");
    }
}
