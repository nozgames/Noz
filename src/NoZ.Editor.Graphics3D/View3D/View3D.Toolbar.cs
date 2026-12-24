//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's toolbar, Blender's 3D viewport header (ViewToolbar): the editor's ToolbarLeft
//  items on the left; the editor's ToolbarRight items, the X-ray button and the shading modes on
//  the right (X-ray just left of them, as Blender's; greyed out where the shading has no X-ray,
//  View3D.XRay.cs), a gap (ViewToolbar.Gap) between the editor's toggles and them, so the view's
//  toggles (bones, grid, snap, scene world) and the shading read as two groups. GridToolbarItem
//  is the view's grid toggle for an editor's ToolbarRight (its last item, next to the gap).
//  Every part is a measured segment; when the strip is too narrow for them all,
//  they go into one overflow menu at its right end, the editor's items first, then X-ray with
//  the shading modes. The views (front, side, top...), Frame and the projection have no menu
//  here: their keys, and the navigation gizmo in the view's top right (View3D.Navigation.cs).
//  A segment's width is measured while it shows and kept
//  while it is folded away, so the strip doesn't flicker between the two at a given width.
//  The shading buttons press and light through View3D.ShadingButtons.cs (an editor's mode may give
//  them a meaning of its own).
//  While a transform runs (or HeaderText is set) the strip shows its text instead, as Blender's
//  header shows a modal operator's; the strip keeps its height either way, so the view under it
//  (UpdateViewRect: from the strip's bottom) never moves.
//

namespace NoZ.Editor.Graphics3D;

// An editor's toolbar item: a button (OnPress, lit while IsSelected) or a menu button (Menu: its
// items, opened below it). Folded into the overflow menu it is an item there, or a submenu.
public sealed record View3DToolbarItem(WidgetId Id, Sprite Icon, string Label)
{
    public Action? OnPress { get; init; }
    public Func<bool>? IsSelected { get; init; }
    // Shown only while true (null: always): left out of the strip and its overflow menu.
    public Func<bool>? IsShown { get; init; }
    public bool Shown => IsShown?.Invoke() ?? true;
    // Live only while true (null: always): else greyed out, in the overflow menu too, and a press
    // does nothing.
    public Func<bool>? IsEnabled { get; init; }
    public bool Enabled => IsEnabled?.Invoke() ?? true;
    public Func<PopupMenuItem[]>? Menu { get; init; }
    // The tooltip, else Label.
    public string? Tooltip { get; init; }
    // A button that shows a choice (the orientation's): its icon and tooltip now, over Icon and
    // Tooltip.
    public Func<Sprite>? IconNow { get; init; }
    public Func<string>? TooltipNow { get; init; }
    public Sprite ShownIcon => IconNow?.Invoke() ?? Icon;
    public string ShownTooltip => TooltipNow?.Invoke() ?? Tooltip ?? Label;
    // Items next to each other with the same group are one segmented group (Blender's select
    // modes); null: a button of its own.
    public string? Group { get; init; }
}

// What the strip folded into its overflow menu.
public enum View3DToolbarFold { None, EditorItems, EditorItemsAndShading }

public sealed partial class View3D
{
    private float _leftWidth, _rightWidth, _shadingWidth;
    public View3DToolbarFold ToolbarFold { get; private set; }
    // A state note shown in place of the editor's left items (the mesh editor's pose view:
    // its select modes do nothing there), the right side kept; null: the items.
    public string? StatusText { get; set; }
    private bool HasLeft => ToolbarLeft.Count > 0 || !string.IsNullOrEmpty(StatusText);

    // The view's toolbar, at the top of the container it is drawn in, and the navigation gizmo
    // and buttons in its top right corner, under the strip.
    public void ToolbarUI()
    {
        StripUI();
        // The mode's tools in the top left corner, under the strip (View3D.Tools.cs).
        ToolColumnUI();
        // The camera view's passepartout under the navigation gizmo (Blender's order).
        LensUI();
        NavigationUI();
        CameraSpeedNoteUI();
    }

    // The camera speed for a moment after the wheel changes it during a fly (Unity's scene view
    // notification): a label in the middle of the view, not a widget (clicks go through).
    private void CameraSpeedNoteUI()
    {
        if (CameraSpeedNote is not { } note) return;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Center, AlignY = Align.Center, Width = Size.Fit, Height = Size.Fit,
                   Padding = new EdgeInsets(6f, 12f, 6f, 12f), BorderRadius = 4f,
                   Background = EditorStyle.Palette.Popup.WithAlpha(0.85f),
               }))
            UI.Text(note, EditorStyle.Text.Primary);
    }

    private void StripUI()
    {
        // A modal operator's status in place of the items (Blender's header during a transform).
        var header = IsTransforming ? Transform.HeaderText : Modal?.HeaderText ?? HeaderText;
        if (!string.IsNullOrEmpty(header))
        {
            using var strip = ViewToolbar.Begin(WidgetIds.Toolbar);
            ViewToolbar.Text(header);
            return;
        }
        ToolbarFold = PlanToolbar();
        var editorItems = ToolbarFold == View3DToolbarFold.None;
        var shading = ToolbarFold != View3DToolbarFold.EditorItemsAndShading;
        using var toolbar = ViewToolbar.Begin(WidgetIds.Toolbar);
        if (editorItems && HasLeft)
            using (ViewToolbar.Segment(WidgetIds.ToolbarLeftItems))
            {
                if (!string.IsNullOrEmpty(StatusText)) ViewToolbar.Text(StatusText);
                else ItemsUI(ToolbarLeft);
            }
        UI.Flex();
        if (editorItems && ToolbarRight.Count > 0)
        {
            using (ViewToolbar.Segment(WidgetIds.ToolbarRightItems))
                ItemsUI(ToolbarRight);
            if (shading && Options.ShadingModes != View3DShadingModes.None) ViewToolbar.Gap();
        }
        if (shading && Options.ShadingModes != View3DShadingModes.None)
            using (ViewToolbar.Segment(WidgetIds.ShadingGroup))
                ShadingUI();
        if (ToolbarFold != View3DToolbarFold.None)
            ViewToolbar.Overflow(WidgetIds.ToolbarOverflow, OverflowItems);
    }

    // What folds this frame, from the strip's width and its segments' (last laid out).
    private View3DToolbarFold PlanToolbar()
    {
        if (HasLeft) Measure(WidgetIds.ToolbarLeftItems, ref _leftWidth);
        if (ToolbarRight.Count > 0) Measure(WidgetIds.ToolbarRightItems, ref _rightWidth);
        if (Options.ShadingModes != View3DShadingModes.None) Measure(WidgetIds.ShadingGroup, ref _shadingWidth);
        var room = ViewToolbar.Width(WidgetIds.Toolbar);
        if (room <= 0f) return ToolbarFold;
        var left = HasLeft ? _leftWidth : 0f;
        var right = ToolbarRight.Count > 0 ? _rightWidth : 0f;
        var shading = Options.ShadingModes != View3DShadingModes.None ? _shadingWidth : 0f;
        // The gap between the editor's right items and the shading only while both show.
        var gap = right > 0f && shading > 0f ? ViewToolbar.GapWidth : 0f;
        if (ViewToolbar.Fits(room, left, right, gap, shading)) return View3DToolbarFold.None;
        var overflow = ViewToolbar.OverflowWidth;
        if (left + right > 0f && ViewToolbar.Fits(room, shading, overflow)) return View3DToolbarFold.EditorItems;
        return View3DToolbarFold.EditorItemsAndShading;
    }

    // The view's grid shown or hidden (ShowGrid; Ctrl+', View3DAction.ToggleGrid), as a toolbar
    // item for an editor's ToolbarRight: the last of its toggles, before the gap and the shading.
    public View3DToolbarItem GridToolbarItem => _gridItem ??= new(WidgetIds.GridToggle, EditorAssets.Sprites.IconGrid, "Grid")
    {
        OnPress = ToggleGrid,
        IsSelected = () => ShowGrid,
        Tooltip = ShadingTooltip("Show / hide the grid", View3DAction.ToggleGrid),
    };
    private View3DToolbarItem? _gridItem;

    public void ToggleGrid() => ShowGrid = !ShowGrid;

    // Gradient shading on or off (View3D.Gradients.cs), for the ToolbarRight of an editor whose view
    // has it (View3DOptions.Gradients), beside the grid: lit while the gradients show, greyed out
    // where the choice does nothing.
    public View3DToolbarItem GradientsToolbarItem => _gradientsItem ??= new(WidgetIds.GradientsToggle, EditorAssets.Sprites.IconGradientShading, "Gradient Shading")
    {
        OnPress = () => ToggleGradients(),
        IsSelected = () => !FlatColors,
        IsEnabled = () => GradientsAvailable,
        Tooltip = "Show / hide the gradient shading (hidden: flat colours)",
    };
    private View3DToolbarItem? _gradientsItem;

    // The transform orientation (L, View3DAction.ToggleOrientation; View3D.Transform.cs
    // "orientation"): its icon is the one chosen (a globe: Global, a turned triad: Local, a face's
    // normal: Normal), a press the next; lit while the chosen one is in force here and not Global,
    // unlit where the mode falls back (the tooltip says to what). Shown where the editor's mode
    // gives its selection a frame (IView3DTransformTarget.HasLocalFrames or HasNormalFrames: the
    // mesh editor's 1 / 2 / 3, Animate, View's placed things), else hidden.
    public View3DToolbarItem OrientationToolbarItem => _orientationItem ??= new(WidgetIds.OrientationToggle, EditorAssets.Sprites.IconOrientGlobal, "Transform Orientation")
    {
        OnPress = () => ToggleOrientation(),
        IsSelected = () => Editor3DViewSettings.Orientation != View3DOrientation.Global &&
            OrientationHere(Editor3DViewSettings.Orientation) == Editor3DViewSettings.Orientation,
        IsShown = () => HasLocalFrames || HasNormalFrames,
        IconNow = () => Editor3DViewSettings.Orientation switch
        {
            View3DOrientation.Local => EditorAssets.Sprites.IconOrientLocal,
            View3DOrientation.Normal => EditorAssets.Sprites.IconOrientNormal,
            _ => EditorAssets.Sprites.IconOrientGlobal,
        },
        TooltipNow = () => OrientationTooltip(Editor3DViewSettings.Orientation),
    };
    private View3DToolbarItem? _orientationItem;

    // "Transform orientation: Normal (X / Y / Z lock to the selection's normal frame, Y the
    // normal; press for Global)   L", with where the mode falls back.
    public string OrientationTooltip(View3DOrientation orientation)
    {
        var what = orientation switch
        {
            View3DOrientation.Local => "Local: X / Y / Z lock to the selection's own axes",
            View3DOrientation.Normal => "Normal: X / Y / Z lock to the selection's normal frame, Y along the normal",
            _ => "Global: X / Y / Z lock to the world's axes",
        };
        var here = OrientationHere(orientation);
        var fallback = here == orientation ? "" : $" (not here: {OrientationName(here)} axes)";
        var next = Next(orientation) switch { View3DOrientation.Local => "Local", View3DOrientation.Normal => "Normal", _ => "Global" };
        return ShadingTooltip($"Transform orientation, {what}{fallback}; press for {next}", View3DAction.ToggleOrientation);
    }

    // Proportional editing (W, View3DAction.ToggleProportional): lit, G / R / S also move what lies
    // within its size of the selection (View3D.Transform.cs "proportional"); shown where the
    // editor's mode has it (IView3DTransformTarget.HasProportional: the mesh editor's 1 / 2 / 3).
    public View3DToolbarItem ProportionalToolbarItem => _proportionalItem ??= new(WidgetIds.ProportionalToggle, EditorAssets.Sprites.IconCircleMode, "Proportional Editing")
    {
        OnPress = () => ToggleProportional(),
        IsSelected = () => Editor3DViewSettings.Proportional,
        IsShown = () => HasProportional,
        Tooltip = ShadingTooltip("Proportional editing: G / R / S also move what is near the selection, less with distance (lit); during a move the wheel or [ / ] sets its size", View3DAction.ToggleProportional),
    };
    private View3DToolbarItem? _proportionalItem;

    private static void Measure(WidgetId id, ref float width)
    {
        var measured = ViewToolbar.Width(id);
        if (measured > 0f) width = measured;
    }

    private static void ItemsUI(IReadOnlyList<View3DToolbarItem> items)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var group = items[i].Group;
            if (group == null)
            {
                ItemUI(items[i]);
                continue;
            }
            using (ViewToolbar.Group())
                for (; i < items.Count && items[i].Group == group; i++)
                    ItemUI(items[i]);
            i--;
        }
    }

    private static void ItemUI(View3DToolbarItem item)
    {
        if (!item.Shown) return;
        var enabled = item.Enabled;
        if (!ViewToolbar.Button(item.Id, item.ShownIcon, item.ShownTooltip, item.IsSelected?.Invoke() ?? false, active: enabled) || !enabled) return;
        if (item.Menu != null) ViewToolbar.OpenMenu(item.Id, item.Menu());
        else item.OnPress?.Invoke();
    }

    // The folded parts as one menu: the editor's items (a menu item's items as its submenu), then
    // the shading modes when they are folded too.
    private PopupMenuItem[] OverflowItems()
    {
        var items = new List<PopupMenuItem>();
        void Add(IReadOnlyList<View3DToolbarItem> list)
        {
            foreach (var item in list)
            {
                if (!item.Shown) continue;
                if (item.Menu != null)
                {
                    items.Add(PopupMenuItem.Submenu(item.Label, showChecked: true, isChecked: item.IsSelected) with { GetEnabled = item.IsEnabled });
                    foreach (var sub in item.Menu())
                    {
                        var nested = sub;
                        nested.Level = sub.Level + 1;
                        items.Add(nested);
                    }
                }
                else if (item.OnPress != null)
                    items.Add(PopupMenuItem.Item(item.Label, item.OnPress, enabled: item.IsEnabled, isChecked: item.IsSelected, icon: item.ShownIcon));
            }
        }
        if (string.IsNullOrEmpty(StatusText)) Add(ToolbarLeft);
        Add(ToolbarRight);
        if (ToolbarFold == View3DToolbarFold.EditorItemsAndShading && Options.ShadingModes != View3DShadingModes.None)
        {
            if (items.Count > 0) items.Add(PopupMenuItem.Separator());
            if (Options.XRay)
            {
                items.Add(PopupMenuItem.Item("X-Ray", () => ToggleXRay(), isChecked: () => XRayState.On, icon: EditorAssets.Sprites.IconXray));
                items.Add(PopupMenuItem.Separator());
            }
            void Mode(View3DShading mode, string label, Sprite icon)
            {
                if (Supports(mode)) items.Add(PopupMenuItem.Item(label, () => PressShading(mode), isChecked: () => IsShadingLit(mode), icon: icon));
            }
            Mode(View3DShading.Wireframe, "Wireframe", EditorAssets.Sprites.IconShadingWireframe);
            Mode(View3DShading.Solid, "Solid", EditorAssets.Sprites.IconShadingSolid);
            Mode(View3DShading.Material, "Material Preview", EditorAssets.Sprites.IconShadingMaterial);
        }
        return [.. items];
    }

    // Blender's X-ray button, then its shading buttons: one per mode this view offers, the shown
    // one lit (or what the editor's mode gives them to mean, ShadingButtons).
    private void ShadingUI()
    {
        if (Options.XRay &&
            ViewToolbar.Button(WidgetIds.XRay, EditorAssets.Sprites.IconXray, ShadingTooltip("Toggle X-Ray", View3DAction.ToggleXRay),
                XRayState.On, active: XRayAvailable))
            ToggleXRay();
        using var group = ViewToolbar.Group();
        if (Supports(View3DShading.Wireframe) &&
            ViewToolbar.Button(WidgetIds.ShadingWireframe, EditorAssets.Sprites.IconShadingWireframe,
                ShadingButtonTooltip(View3DShading.Wireframe, ShadingTooltip("Wireframe", View3DAction.ToggleWireframe)), IsShadingLit(View3DShading.Wireframe)))
            PressShading(View3DShading.Wireframe);
        if (Supports(View3DShading.Solid) &&
            ViewToolbar.Button(WidgetIds.ShadingSolid, EditorAssets.Sprites.IconShadingSolid, ShadingButtonTooltip(View3DShading.Solid, "Solid"), IsShadingLit(View3DShading.Solid)))
            PressShading(View3DShading.Solid);
        if (Supports(View3DShading.Material) &&
            ViewToolbar.Button(WidgetIds.ShadingMaterial, EditorAssets.Sprites.IconShadingMaterial, ShadingButtonTooltip(View3DShading.Material, "Material Preview"), IsShadingLit(View3DShading.Material)))
            PressShading(View3DShading.Material);
    }

    private static string ShadingTooltip(string name, View3DAction toggle)
    {
        var keys = View3DControls.Shortcuts(toggle);
        return keys is { Length: > 0 } ? $"{name}   {KeyText(keys[0])}" : name;
    }

    private static string KeyText(KeyBinding key)
    {
        var text = key.Key == InputCode.KeyQuote ? "'" : key.Key.ToString();
        if (text.StartsWith("Key", StringComparison.Ordinal)) text = text[3..];
        return (key.Ctrl ? "Ctrl+" : "") + (key.Alt ? "Alt+" : "") + (key.Shift ? "Shift+" : "") + text;
    }
}
