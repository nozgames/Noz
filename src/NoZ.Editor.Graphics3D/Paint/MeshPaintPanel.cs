//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor's inspector in UV paint mode (MeshEditor.Paint.cs):
//
//    UV PAINT    the chosen gradient (a swatch of its colour at Position, its name, its strip
//                with a marker at Position); the brush: Radius (view pixels), Strength (how far
//                a stroke raises, or with Ctrl lowers, the tones; under Hard, the share of the
//                way to Position); the brush's tool (Soft / Hard /
//                Face / Fill) is the view's tool column's (MeshEditor.Tools.cs), not here; then,
//                under "Hard, Face and Fill", Position (the tone Hard paints toward and Face and Fill put faces at; Soft doesn't use it)
//                (before it, Mask: the selection mask toggle, M, MeshEditor.PaintMask.cs)
//                and Fill (the selected faces, or every face shown when none is, onto the
//                gradient at Position; Shift+K).
//    GRADIENTS   the picker: every gradient as its name and a strip of it (dark left, light
//                right), drawn from the palette texture the mesh shades with: first those the
//                mesh uses (most faces first), then the palette's by category
//                (MeshPaint.PickerOrder, the add-on's order). A click picks it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal static partial class MeshPaintPanel
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Position { get; }
        public static partial WidgetId Radius { get; }
        public static partial WidgetId Strength { get; }
        public static partial WidgetId Fill { get; }
        public static partial WidgetId Gradient { get; }
    }

    private const float StripHeight = 12f;
    private const float SwatchSize = 16f;
    private const float NameWidth = 132f;

    private static readonly ImageStyle Strip = new() { Size = new Size2(Size.Percent(1), StripHeight), Stretch = ImageStretch.Fill };
    private static readonly ImageStyle Swatch = new() { Size = new Size2(SwatchSize, SwatchSize), Stretch = ImageStretch.Fill };
    private static readonly ContainerStyle Marker = new() { Size = new Size2(2f, StripHeight + 4f), Background = Color.White, BorderWidth = 1f, BorderColor = Color.Black };

    // The picker's cached order (made again when the mesh's Source or palette is).
    private static MeshFile? _orderSource;
    private static MeshPalette? _orderPalette;
    private static List<MeshPaintPickerEntry> _order = [];
    private static MeshPalette? _palette;
    private static MeshFile? _paletteSource;

    public static void InspectorUI(MeshEditor editor, MeshDocument document)
    {
        var palette = Palette(document.Source);
        var texture = palette != null ? MeshPreviewRenderer.GetMeshTexture(palette.Name) : null;
        var order = Order(palette, document.Source);

        using (EditorInspector.BeginSection("UV PAINT"))
        {
            if (!EditorInspector.IsSectionCollapsed)
            {
                var gradient = MeshEditor.PaintGradient;
                using (EditorInspector.BeginProperty("Gradient"))
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    if (texture != null && palette != null && palette.Slots.TryGetValue(gradient, out var slot))
                        UI.Image(texture, ToneRect(palette, slot, MeshEditor.PaintPosition), Swatch);
                    UI.Text(gradient.Length > 0 ? gradient : "none", EditorStyle.Text.Primary);
                }
                if (texture != null && palette != null && palette.Slots.TryGetValue(gradient, out var chosen))
                    using (EditorInspector.BeginProperty(""))
                        StripWithMarker(texture, palette, chosen, MeshEditor.PaintPosition);

                using (EditorInspector.BeginProperty("Radius"))
                    MeshEditor.PaintRadius = EditorInspector.FloatField(WidgetIds.Radius, MeshEditor.PaintRadius, step: 5f, fineStep: 1f,
                        min: MeshEditor.MinBrushRadius, max: MeshEditor.MaxBrushRadius, format: "0");
                EditorInspector.Tooltip(WidgetIds.Radius, "Brush radius in view pixels ([ / ] a tenth smaller / larger, B with the mouse)");
                using (EditorInspector.BeginProperty("Strength"))
                    MeshEditor.PaintToneStrength = EditorInspector.FloatField(WidgetIds.Strength, MeshEditor.PaintToneStrength, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.##");
                EditorInspector.Tooltip(WidgetIds.Strength, "How far one stroke moves a tone at the brush's centre, squared (0.1: 0.01, 0.5: 0.25, 1: all the way): Soft's drag raises (lighter), Ctrl+drag lowers (darker); Hard's drag goes that share of the way to Position; Shift+drag smooths, S samples. Stroke again to go further");
                // Soft / Hard / Face / Fill: the view's tool column (MeshEditor.Tools.cs).
                // The selection mask (M): with faces selected the brush paints only them.
                editor.PaintMaskInspectorRow();
                Header("Hard, Face and Fill");
                using (EditorInspector.BeginProperty("Position"))
                    MeshEditor.PaintPosition = EditorInspector.FloatField(WidgetIds.Position, MeshEditor.PaintPosition, step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.###");
                EditorInspector.Tooltip(WidgetIds.Position, "The tone Hard paints toward (Strength of the way a stroke) and Face and Fill put faces at (S sets it from the surface; Shift+B with the mouse under Hard, Face and Fill, its colour shown). Soft doesn't use it: it raises and lowers by Strength");
                using (EditorInspector.BeginProperty(""))
                    if (UI.Button(WidgetIds.Fill, document.Selection.FaceCount > 0 ? "Fill selected faces" : "Fill all shown faces", EditorStyle.Button.Secondary))
                        editor.FillFromPanel();
                EditorInspector.Tooltip(WidgetIds.Fill, "Put the faces on the gradient at Position (Shift+K). Brush: drag raises, Ctrl+drag lowers, Shift+drag smooths, S samples");
            }
        }

        using (EditorInspector.BeginSection("GRADIENTS"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var category = "";
            var usedHeader = false;
            for (var i = 0; i < order.Count; i++)
            {
                var entry = order[i];
                if (entry.Uses > 0 && !usedHeader)
                {
                    usedHeader = true;
                    Header("In this mesh");
                }
                else if (entry.Uses == 0 && entry.Category != category)
                {
                    category = entry.Category;
                    Header(category);
                }
                var id = WidgetIds.Gradient + i;
                var selected = entry.Name == MeshEditor.PaintGradient;
                using (UI.BeginContainer(id, selected ? EditorStyle.ItemSelected : EditorStyle.Item))
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                    GradientRowUI(entry, texture, selected ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary);
                if (UI.WasPressed(id)) MeshEditor.PaintGradient = entry.Name;
            }
        }
    }

    // A gradient of the mesh's palette in a list, in the row it is called in: its name and strip.
    internal static void GradientRowUI(MeshPaintPickerEntry entry, Texture? texture, TextStyle style)
    {
        using (UI.BeginContainer(new ContainerStyle { Width = NameWidth, AlignY = Align.Center }))
            UI.Text(entry.Name.Replace('_', ' '), style);
        using (UI.BeginFlex())
        using (UI.BeginContainer(new ContainerStyle { AlignY = Align.Center }))
            if (texture != null && _palette != null && entry.Slot >= 0)
                UI.Image(texture, GradientRect(_palette, entry.Slot), Strip);
    }

    // The mesh's colours, most faces first, then the rest of its palette.
    internal static List<MeshPaintPickerEntry> Order(MeshFile source) => Order(Palette(source), source);

    private static readonly ContainerStyle HeaderStyle = new() { Width = Size.Percent(1), Padding = new EdgeInsets(10f, 8f, 4f, 8f) };

    private static void Header(string text)
    {
        using (UI.BeginContainer(HeaderStyle))
            UI.Text(text, EditorStyle.Text.SecondarySmall);
    }

    internal static MeshPalette? Palette(MeshFile source)
    {
        if (ReferenceEquals(source, _paletteSource) && _palette != null) return _palette;
        _palette = MeshDocument.ResolvePalette(source.Palette, source.File, []);
        _paletteSource = source;
        return _palette;
    }

    private static List<MeshPaintPickerEntry> Order(MeshPalette? palette, MeshFile source)
    {
        if (!ReferenceEquals(_orderSource, source) || !ReferenceEquals(_orderPalette, palette))
        {
            _order = MeshPaint.PickerOrder(palette, source);
            _orderSource = source;
            _orderPalette = palette;
        }
        return _order;
    }

    // A gradient's ramp in the palette texture (pixels): the inset span along its row's middle.
    private static Rect GradientRect(MeshPalette palette, int slot)
    {
        const int width = MeshPaletteDocument.GradientWidth;
        const int height = MeshPaletteDocument.GradientHeight;
        const int inset = MeshPaletteDocument.GradientInset;
        var column = slot % palette.Columns;
        var row = slot / palette.Columns;
        return new Rect(column * width + inset, row * height + 2, width - 2 * inset, height - 4);
    }

    // One texel's width of a gradient at a tone: its colour there.
    private static Rect ToneRect(MeshPalette palette, int slot, float tone)
    {
        var ramp = GradientRect(palette, slot);
        var x = ramp.X + Math.Clamp(tone, 0f, 1f) * (ramp.Width - 1);
        return new Rect(MathF.Floor(x) + 0.25f, ramp.Y + 1, 0.5f, 1f);
    }

    private static void StripWithMarker(ITexture texture, MeshPalette palette, int slot, float position)
    {
        using (UI.BeginContainer(new ContainerStyle { Size = new Size2(Size.Percent(1), StripHeight + 4f) }))
        {
            using (UI.BeginContainer(new ContainerStyle { Padding = new EdgeInsets(2f, 0f, 2f, 0f) }))
                UI.Image(texture, GradientRect(palette, slot), Strip);
            // The marker at Position, over the strip.
            using (UI.BeginRow())
            {
                UI.Flex(Math.Max(1e-4f, position));
                using (UI.BeginContainer(Marker)) { }
                UI.Flex(Math.Max(1e-4f, 1f - position));
            }
        }
    }
}
