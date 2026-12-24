//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//
//  How a type of document is shown and edited: its icon, what draws it in the workspace and in a
//  list, its inspector, its editor. The documents themselves (what they hold, how they load, save
//  and export) are NoZ.Editor.Import's, which knows nothing of these; the 3D ones' views are set by
//  Graphics3DEditor.RegisterDocumentTypes.
//

using System.Numerics;

namespace NoZ.Editor;

public sealed class DocumentView
{
    public Func<Sprite?>? Icon { get; init; }
    public Func<Document, DocumentEditor>? EditorFactory { get; init; }
    public Func<Document, bool>? CanEdit { get; init; }
    /// <summary>Optional factory shown in the workspace's New menu; receives the click position.</summary>
    public Func<Vector2, Document?>? CreateNew { get; init; }
    // Unsaid: the icon where the document stands.
    public Action<Document>? Draw { get; init; }
    public Func<Document, bool>? DrawThumbnail { get; init; }
    public Action<Document>? InspectorUI { get; init; }

    private static readonly DocumentView None = new() { Draw = _ => { } };
    private static readonly Dictionary<Type, DocumentView> Views = new()
    {
        [typeof(AnimationDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconAnimation,
            EditorFactory = doc => new AnimationEditor((AnimationDocument)doc),
            Draw = doc => AnimationView.Draw((AnimationDocument)doc),
            InspectorUI = doc => AnimationView.InspectorUI((AnimationDocument)doc),
        },
        [typeof(BinDocument)] = new() { Icon = () => EditorAssets.Sprites.AssetIconBin },
        [typeof(FontDocument)] = new() { Draw = doc => DrawFont((FontDocument)doc) },
        [typeof(GenerationConfig)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconGenstyle,
            EditorFactory = doc => new GenerationConfigEditor((GenerationConfig)doc),
        },
        [typeof(PaletteDocument)] = new()
        {
            EditorFactory = doc => new PaletteEditor((PaletteDocument)doc),
            Draw = doc => DrawPalette((PaletteDocument)doc),
        },
        [typeof(SceneDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconSprite,
            EditorFactory = doc => new SceneEditor((SceneDocument)doc),
            Draw = doc => SceneView.Draw((SceneDocument)doc),
        },
        [typeof(ShaderDocument)] = new() { Draw = _ => DrawIcon(EditorAssets.Sprites.AssetIconShader) },
        [typeof(SkeletonDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.IconBone,
            EditorFactory = doc => new SkeletonEditor((SkeletonDocument)doc),
            Draw = doc => SkeletonView.Draw((SkeletonDocument)doc),
        },
        [typeof(SoundDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconSound,
            EditorFactory = doc => ((SoundDocument)doc).IsComposite
                ? new CompositeSoundEditor((SoundDocument)doc)
                : new SoundEditor((SoundDocument)doc),
        },
        [typeof(VectorSpriteDocument)] = SpriteView.Of(doc => new VectorSpriteEditor((VectorSpriteDocument)doc)),
        [typeof(PixelDocument)] = SpriteView.Of(doc => new PixelEditor((PixelDocument)doc), inspector: doc => SpriteView.InspectorUI((PixelDocument)doc)),
        [typeof(GeneratedSpriteDocument)] = SpriteView.Of(doc => new GeneratedSpriteEditor((GeneratedSpriteDocument)doc),
            doc => SpriteView.Draw((GeneratedSpriteDocument)doc), doc => SpriteView.DrawThumbnail((GeneratedSpriteDocument)doc)),
        [typeof(ImageSpriteDocument)] = SpriteView.Of(null,
            doc => SpriteView.Draw((ImageSpriteDocument)doc), doc => SpriteView.DrawThumbnail((ImageSpriteDocument)doc)),
        [typeof(SpriteInstanceDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconSprite,
            Draw = doc => SpriteView.Draw((SpriteInstanceDocument)doc),
            DrawThumbnail = doc => SpriteView.DrawThumbnail((SpriteInstanceDocument)doc),
            InspectorUI = doc => SpriteView.InspectorUI((SpriteInstanceDocument)doc),
        },
        [typeof(VfxDocument)] = new()
        {
            Icon = () => EditorAssets.Sprites.AssetIconVfx,
            EditorFactory = doc => new VfxEditor((VfxDocument)doc),
            Draw = doc => DrawVfx((VfxDocument)doc),
        },
    };

    public static void Set<T>(DocumentView view) where T : Document => Views[typeof(T)] = view;

    public static DocumentView Of(Type documentType) => Views.GetValueOrDefault(documentType, None);

    // Whether the document opens in an editor (Tab, the edit button, --open): a type without
    // an EditorFactory stays in the workspace.
    public bool HasEditor(Document doc) => EditorFactory != null && (CanEdit?.Invoke(doc) ?? true);

    public static void DrawIcon(Sprite icon)
    {
        using (Graphics.PushState())
        {
            Graphics.SetShader(EditorAssets.Shaders.Sprite);
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetColor(Color.White);
            Graphics.Draw(icon);
        }
    }

    private static void DrawFont(FontDocument doc)
    {
        if (doc.Font is not { AtlasTexture: not null } font)
        {
            DrawIcon(EditorAssets.Sprites.AssetIconFont);
            return;
        }

        using (Graphics.PushState())
        {
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetColor(Color.White);
            TextRender.DrawAtlas(font, doc.Bounds);
        }
    }

    private static void DrawPalette(PaletteDocument doc)
    {
        const int columns = 8;
        var cellSize = 1f / columns;

        doc.Bounds = new Rect(-0.5f, -0.5f, 1f, 1f);

        using (Graphics.PushState())
        {
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetTransform(doc.Transform);
            Graphics.SetShader(EditorAssets.Shaders.Texture);
            Graphics.SetTexture(Graphics.WhiteTexture);

            for (int i = 0; i < doc.ColorCount; i++)
            {
                int col = i % columns;
                int row = i / columns;
                float x = -0.5f + col * cellSize;
                float y = -0.5f + row * cellSize;

                Graphics.SetColor(doc.Colors[i]);
                Graphics.Draw(x, y, cellSize, cellSize);
            }
        }
    }

    private static void DrawVfx(VfxDocument doc)
    {
        if (doc.IsPlaying && doc.Emitters.Count > 0)
            doc.UpdatePlayback();
        else if (!doc.IsEditing)
            DrawIcon(EditorAssets.Sprites.AssetIconVfx);
    }
}

public static class DocumentDrawing
{
    public static DocumentView View(this Document doc) => DocumentView.Of(doc.GetType());

    public static void Draw(this Document doc)
    {
        var view = doc.View();
        if (view.Draw != null) view.Draw(doc);
        else if (view.Icon?.Invoke() is { } icon) DocumentView.DrawIcon(icon);
    }

    public static bool DrawThumbnail(this Document doc) => doc.View().DrawThumbnail?.Invoke(doc) ?? false;
    public static void InspectorUI(this Document doc) => doc.View().InspectorUI?.Invoke(doc);

    public static void DrawBounds(this Document doc, bool selected=false)
    {
        using (Gizmos.PushState(selected ? EditorLayer.Selection : EditorLayer.Document))
        {
            Graphics.SetTransform(doc.Transform);
            Graphics.SetColor(selected
                ? EditorStyle.Workspace.SelectionColor
                : EditorStyle.Workspace.BoundsColor);
            Gizmos.DrawRect(doc.Bounds, EditorStyle.Workspace.DocumentBoundsLineWidth, outside: true);
        }
    }

    public static void DrawOrigin(this Document doc)
    {
        var selected = doc.IsSelected || doc.IsEditing;
        using (Gizmos.PushState(selected ? EditorLayer.Selection : EditorLayer.Document))
            Gizmos.DrawOrigin(selected
                ? EditorStyle.Workspace.OriginColor
                : EditorStyle.Workspace.BoundsColor,
                order: 1);
    }
}
