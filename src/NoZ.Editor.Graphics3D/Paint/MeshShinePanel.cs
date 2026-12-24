//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How the palette's colours shine, edited:
//
//    SHINE     a section of the mesh editor's inspector on a mesh that shines (MeshDocument.Shines),
//              in View, 1 / 2 / 3 and UV paint, so the mesh stays in view: the mesh's own colours
//              (most faces first, how much each shines at the right), a click picks one, and the
//              picked one's Shine, Metal and Tight. In UV paint the picked colour is the brush's
//              (S samples it from the surface), so the list is GRADIENTS'. What it changes is the
//              palette (MeshPaletteDocument, a `shine` line), for every mesh with the colour; the
//              undo is this editor's (Undo.RecordOn), and Ctrl+S saves the palette with the rest.
//    Fields    the three numbers, the palette editor's too (PaletteTextureEditor.Gradients.cs).
//
//  Script verb (the same code as the fields):
//    meshshine info | pick <gradient> | set <gradient> <shine> <metal> <tight>
//    meshshine expect <gradient> <shine> <metal> <tight>
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

internal static partial class MeshShinePanel
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Shine { get; }
        public static partial WidgetId Metal { get; }
        public static partial WidgetId Tight { get; }
        public static partial WidgetId Colour { get; }
    }

    private const float ValueWidth = 34f;

    // The three fields of a slot of the palette; record: takes the undo step before a change.
    public static void Fields(WidgetId shineId, WidgetId metalId, WidgetId tightId, MeshPaletteDocument palette, int slot, Action record)
    {
        if (!MeshPaletteDocument.CanShine(slot))
        {
            using (EditorInspector.BeginProperty("Shine"))
                UI.Text($"slots 0 to {Materials3D.MaxSlots - 1} only", EditorStyle.Text.Secondary);
            return;
        }
        Field("Shine", shineId, "How bright a facet turned into the light gets: 0 none, 1 the light's own colour", (s, v) => s with { Shine = v }, s => s.Shine);
        Field("Metal", metalId, "Whose colour the highlight has: 0 the light's (polymer, wood), 1 the metal's own", (s, v) => s with { Metal = v }, s => s.Metal);
        Field("Tight", tightId, "How small the highlight is: 0 a facet shines over a wide turn, 1 it flashes", (s, v) => s with { Tight = v }, s => s.Tight);

        void Field(string label, WidgetId id, string tooltip, Func<MeshPaletteDocument.GradientShine, float, MeshPaletteDocument.GradientShine> with, Func<MeshPaletteDocument.GradientShine, float> of)
        {
            using (EditorInspector.BeginProperty(label))
            {
                var have = palette.GetGradient(slot)?.Shine ?? default;
                var value = EditorInspector.FloatField(id, of(have), step: 0.05f, fineStep: 0.01f, min: 0f, max: 1f, format: "0.###");
                if (UI.WasChangeStarted()) record();
                if (UI.WasChanged() || value != of(have)) palette.SetShine(slot, with(have, value));
                if (UI.WasChangeCancelled()) Undo.Cancel();
            }
            EditorInspector.Tooltip(id, tooltip);
        }
    }

    public static void InspectorUI(MeshEditor editor, MeshDocument document)
    {
        if (MeshDocument.FindPaletteDocument(document.Source.Palette) is not { Loaded: true, IsGradientLayout: true } palette) return;
        using (EditorInspector.BeginSection("SHINE"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var picked = Picked(document, editor.IsPainting);
            if (!editor.IsPainting)
            {
                var order = MeshPaintPanel.Order(document.Source);
                var texture = MeshPreviewRenderer.GetMeshTexture(palette.Name);
                for (var i = 0; i < order.Count && order[i].Uses > 0; i++)
                    ColourUI(WidgetIds.Colour + i, order[i], palette, texture, order[i].Name == picked);
            }
            if (picked == null || palette.FindGradient(picked) is not { } gradient) return;
            using (EditorInspector.BeginProperty("Colour"))
                UI.Text(picked.Replace('_', ' '), EditorStyle.Text.Primary);
            Fields(WidgetIds.Shine, WidgetIds.Metal, WidgetIds.Tight, palette, gradient.Slot, () => Undo.RecordOn(document, palette));
            using (EditorInspector.BeginProperty(""))
                UI.Text("The palette's: on every gun with this colour", EditorStyle.Text.SecondarySmall with { Overflow = TextOverflow.Wrap });
        }
    }

    private static void ColourUI(WidgetId id, MeshPaintPickerEntry entry, MeshPaletteDocument palette, Texture? texture, bool selected)
    {
        var style = selected ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary;
        using (UI.BeginContainer(id, selected ? EditorStyle.ItemSelected : EditorStyle.Item))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            MeshPaintPanel.GradientRowUI(entry, texture, style);
            using (UI.BeginContainer(new ContainerStyle { Width = ValueWidth, AlignY = Align.Center }))
                UI.Text((palette.FindGradient(entry.Name)?.Shine.Shine ?? 0f) is > 0f and var shine ? shine.ToString("0.##", CultureInfo.InvariantCulture) : "-", style);
        }
        if (UI.WasPressed(id)) MeshEditor.PaintGradient = entry.Name;
    }

    // The colour the fields are of: the brush's (UV paint) or the one picked, if the mesh has it,
    // else the mesh's first.
    private static string? Picked(MeshDocument document, bool painting)
    {
        if (painting) return MeshEditor.PaintGradient;
        var order = MeshPaintPanel.Order(document.Source);
        foreach (var entry in order)
            if (entry.Uses > 0 && entry.Name == MeshEditor.PaintGradient) return entry.Name;
        return order.Count > 0 && order[0].Uses > 0 ? order[0].Name : null;
    }

    private const string Usage = "meshshine: info | pick <gradient> | set <gradient> <shine> <metal> <tight> | expect <gradient> <shine> <metal> <tight>";

    internal static string? Verb(MeshDocument document, string[] args)
    {
        if (MeshDocument.FindPaletteDocument(document.Source.Palette) is not { Loaded: true, IsGradientLayout: true } palette)
            return "meshshine: the mesh has no gradient palette";
        if (args.Length < 2) return Usage;
        if (args[1] == "info")
        {
            var rows = MeshPaintPanel.Order(document.Source).Where(e => e.Uses > 0).Select(e => $"{e.Name} {Text(palette.FindGradient(e.Name)?.Shine ?? default)}");
            Log.Info($"meshshine: {document.Name} {(document.Shines ? "shines" : "doesn't shine")}, palette {palette.Name}{(palette.IsModified ? " (modified)" : "")}: {string.Join("; ", rows)}");
            return null;
        }
        if (args.Length < 3 || palette.FindGradient(args[2]) is not { } gradient) return args.Length < 3 ? Usage : $"meshshine: no gradient {args[2]}";
        if (args[1] == "pick")
        {
            MeshEditor.PaintGradient = gradient.Name;
            return null;
        }
        Span<float> v = stackalloc float[3];
        if (args.Length < 6) return Usage;
        for (var i = 0; i < 3; i++)
            if (!float.TryParse(args[3 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i])) return Usage;
        var shine = new MeshPaletteDocument.GradientShine(v[0], v[1], v[2]).Rounded();
        switch (args[1])
        {
            case "set":
                if (!MeshPaletteDocument.CanShine(gradient.Slot)) return $"meshshine: {gradient.Name} is slot {gradient.Slot}, which can't shine";
                Undo.RecordOn(document, palette);
                palette.SetShine(gradient.Slot, shine);
                return null;
            case "expect":
                return gradient.Shine == shine ? null : $"meshshine: expected {gradient.Name} {Text(shine)}, is {Text(gradient.Shine)}";
            default:
                return Usage;
        }
    }

    private static string Text(MeshPaletteDocument.GradientShine s) =>
        s.IsNone ? "none" : string.Create(CultureInfo.InvariantCulture, $"{s.Shine:0.###} {s.Metal:0.###} {s.Tight:0.###}");
}
