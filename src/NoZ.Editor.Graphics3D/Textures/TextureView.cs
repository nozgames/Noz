//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How the texture documents (an image, a palette texture, a .palette) look in the workspace and in
//  a list, and their inspectors.
//

namespace NoZ.Editor.Graphics3D;

public static partial class TextureView
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Filter { get; }
        public static partial WidgetId PaletteSize { get; }
        public static partial WidgetId PaletteFilter { get; }
        public static partial WidgetId GenerateTexture { get; }
        public static partial WidgetId GenerateColors { get; }
        public static partial WidgetId ImportMode { get; }
        public static partial WidgetId Import { get; }
    }

    // The import row's, for whichever palette is shown.
    private static string? _importError;
    private static bool _replaceImport;
    private static MeshPaletteDocument? _importedInto;

    internal static DocumentView Texture => new()
    {
        // Reuse the image icon until the editor has a dedicated texture icon.
        Icon = () => EditorAssets.Sprites.AssetIconSprite,
        Draw = doc => Draw(doc, ((TextureDocument)doc).PreviewTexture, ((TextureDocument)doc).Filter),
        DrawThumbnail = doc => DrawThumbnail(((TextureDocument)doc).PreviewTexture),
        InspectorUI = doc => InspectorUI((TextureDocument)doc),
    };

    internal static DocumentView PaletteTexture => new()
    {
        Icon = () => EditorAssets.Sprites.AssetIconSprite,
        EditorFactory = doc => new PaletteTextureEditor((PaletteTextureDocument)doc),
        Draw = doc => Draw(doc, ((PaletteTextureDocument)doc).PreviewTexture, ((PaletteTextureDocument)doc).Filter),
        DrawThumbnail = doc => DrawThumbnail(((PaletteTextureDocument)doc).PreviewTexture),
        InspectorUI = doc => InspectorUI((PaletteTextureDocument)doc),
    };

    internal static DocumentView Palette => new()
    {
        Icon = () => EditorAssets.Sprites.IconPalette,
        EditorFactory = PaletteTexture.EditorFactory,
        CreateNew = position => MeshPaletteDocument.CreateNew(position: position),
        Draw = PaletteTexture.Draw,
        DrawThumbnail = PaletteTexture.DrawThumbnail,
        InspectorUI = doc => InspectorUI((MeshPaletteDocument)doc),
    };

    private static void Draw(Document doc, Texture? texture, TextureFilter filter)
    {
        doc.DrawOrigin();
        if (texture == null)
        {
            doc.DrawBounds();
            return;
        }

        using (Graphics.PushState())
        {
            Graphics.SetTransform(doc.Transform);
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetShader(EditorAssets.Shaders.Texture);
            Graphics.SetTexture(texture);
            Graphics.SetTextureFilter(filter);
            Graphics.SetColor(Color.White);
            Graphics.Draw(doc.Bounds);
        }
    }

    private static bool DrawThumbnail(Texture? texture)
    {
        if (texture == null)
            return false;

        UI.Image(texture, ImageStyle.Center);
        return true;
    }

    public static void InspectorUI(TextureDocument doc)
    {
        if (EditorInspector.IsSectionCollapsed)
            return;

        using (EditorInspector.BeginProperty("Size"))
            UI.Text($"{doc.ImageSize.X} × {doc.ImageSize.Y}");

        using (EditorInspector.BeginProperty("Filter"))
        {
            UI.DropDown(WidgetIds.Filter, () =>
            [
                new PopupMenuItem
                {
                    Label = "Point",
                    Handler = () => doc.SetFilter(TextureFilter.Point)
                },
                new PopupMenuItem
                {
                    Label = "Linear",
                    Handler = () => doc.SetFilter(TextureFilter.Linear)
                }
            ], doc.Filter.ToString());
        }
    }

    public static void InspectorUI(PaletteTextureDocument doc)
    {
        if (EditorInspector.IsSectionCollapsed)
            return;

        using (EditorInspector.BeginProperty("Size"))
            doc.DrawSizeDropDown(WidgetIds.PaletteSize, size => ResizeWithUndo(doc, size));

        using (EditorInspector.BeginProperty("Color Grid"))
            UI.Text($"{doc.GridSize} × {doc.GridSize}");

        using (EditorInspector.BeginProperty("Cell Pixels"))
            UI.Text($"{PaletteTextureDocument.CellPixelSize} × {PaletteTextureDocument.CellPixelSize}");

        using (EditorInspector.BeginProperty("Filter"))
            doc.DrawFilterDropDown(WidgetIds.PaletteFilter, filter => SetFilterWithUndo(doc, filter));
    }

    internal static void DrawSizeDropDown(this PaletteTextureDocument doc, WidgetId id, Action<int> handler)
    {
        UI.DropDown(id, () => PaletteTextureDocument.SizeOptions.Where(doc.CanResize).Select(size => new PopupMenuItem
        {
            Label = $"{size} × {size}",
            Handler = () => handler(size)
        }).ToArray(), $"{doc.Size} × {doc.Size}");
    }

    internal static void DrawFilterDropDown(this PaletteTextureDocument doc, WidgetId id, Action<TextureFilter> handler)
    {
        UI.DropDown(id, () =>
        [
            new PopupMenuItem { Label = "Point", Handler = () => handler(TextureFilter.Point) },
            new PopupMenuItem { Label = "Linear", Handler = () => handler(TextureFilter.Linear) }
        ], doc.Filter.ToString());
    }

    private static void ResizeWithUndo(PaletteTextureDocument doc, int size)
    {
        if (size == doc.Size || !doc.CanResize(size))
            return;
        Undo.Record(doc);
        doc.Resize(size);
    }

    private static void SetFilterWithUndo(PaletteTextureDocument doc, TextureFilter filter)
    {
        if (filter == doc.Filter)
            return;
        Undo.Record(doc);
        doc.SetFilter(filter);
    }

    public static void InspectorUI(MeshPaletteDocument doc)
    {
        if (doc.IsGradientLayout)
        {
            if (EditorInspector.IsSectionCollapsed) return;
            using (EditorInspector.BeginProperty("Size")) UI.Text($"{doc.Size} × {doc.Size}");
            using (EditorInspector.BeginProperty("Gradients")) UI.Text($"{doc.Gradients.Count} of {doc.GradientSlotCount}");
            using (EditorInspector.BeginProperty("Filter")) UI.Text(doc.Filter.ToString());
            return;
        }
        InspectorUI((PaletteTextureDocument)doc);
        doc.DrawImportSettings();
    }

    internal static void DrawImportSettings(this MeshPaletteDocument doc)
    {
        if (!ReferenceEquals(_importedInto, doc)) (_importedInto, _importError, _replaceImport) = (doc, null, false);
        using (EditorInspector.BeginProperty("Generate texture"))
        {
            var enabled = UI.Toggle(WidgetIds.GenerateTexture, doc.GenerateTexture, EditorStyle.Inspector.Toggle);
            if (enabled != doc.GenerateTexture) { Undo.Record(doc); doc.SetOutputs(enabled, doc.GenerateColors); }
        }
        using (EditorInspector.BeginProperty("Export colors"))
        {
            var enabled = UI.Toggle(WidgetIds.GenerateColors, doc.GenerateColors, EditorStyle.Inspector.Toggle);
            if (enabled != doc.GenerateColors) { Undo.Record(doc); doc.SetOutputs(doc.GenerateTexture, enabled); }
        }
        using (EditorInspector.BeginProperty("Import mode"))
        {
            var chosen = AssetBrowser.Show(WidgetIds.ImportMode, ["Append", "Replace"], _replaceImport ? "Replace" : "Append");
            if (chosen != null) _replaceImport = chosen == "Replace";
        }
        if (UI.Button(WidgetIds.Import, "Import PAL / GPL…", EditorStyle.Button.Secondary))
        {
            var path = EditorInspector.OpenPaletteFile();
            if (path != null)
            {
                try { doc.ImportColors(path, _replaceImport); _importError = null; }
                catch (Exception ex) { _importError = ex.Message; }
            }
        }
        if (_importError != null) UI.Text(_importError, EditorStyle.Text.Secondary);
    }
}
