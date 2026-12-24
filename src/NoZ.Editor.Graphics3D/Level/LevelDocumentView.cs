//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a .level looks in the workspace and in a list (its thumbnail, MeshThumbnail) and its inspector.
//

namespace NoZ.Editor.Graphics3D;

public static class LevelDocumentView
{
    internal static DocumentView View => new()
    {
        Icon = () => EditorAssets.Sprites.AssetIconMesh,
        EditorFactory = doc => new LevelEditor((LevelDocument)doc),
        Draw = doc => Draw((LevelDocument)doc),
        DrawThumbnail = doc => DrawThumbnail((LevelDocument)doc),
        InspectorUI = doc => InspectorUI((LevelDocument)doc),
    };

    public static void Draw(LevelDocument doc)
    {
        if (!doc.Thumbnail.DrawWorkspace(doc.Bounds))
            MeshThumbnail.DrawPlaceholder(doc.Thumbnail, EditorAssets.Sprites.AssetIconMesh);
    }

    public static bool DrawThumbnail(LevelDocument doc)
    {
        if (!doc.Thumbnail.DrawUI())
            UI.Image(EditorAssets.Sprites.AssetIconMesh, EditorStyle.Control.Icon);
        return true;
    }

    public static void InspectorUI(LevelDocument doc)
    {
        using (EditorInspector.BeginSection("LEVEL"))
        {
            if (EditorInspector.IsSectionCollapsed)
                return;
            doc.Thumbnail.Want();
            var style = EditorStyle.Text.Primary;
            using (EditorInspector.BeginProperty("Import"))
                UI.Text(doc.Stats?.ToString() ?? "Not exported this session", style);
        }
    }

    internal static MeshThumbnail CreateThumbnail(LevelDocument doc) => new(doc, token => PrepareThumbnailAsync(doc, token));

    // The exported level's render triangles from above at 3/4 (ThumbnailView.Level).
    private static Task<ThumbnailGeometry?> PrepareThumbnailAsync(LevelDocument doc, CancellationToken cancellationToken)
    {
        var library = System.IO.Path.Combine(Project.OutputPath, "level", doc.Name);
        if (!File.Exists(library))
            return Task.FromResult<ThumbnailGeometry?>(null);
        return MeshThumbnail.ParseAsync(() =>
        {
            Level3D level;
            using (var stream = new BufferedStream(File.OpenRead(library), 1 << 16))
                level = Level3D.Read(stream, doc.Name);
            return MeshThumbnail.FromMesh(level.Vertices, level.Indices, ThumbnailView.Level);
        }, cancellationToken);
    }
}
