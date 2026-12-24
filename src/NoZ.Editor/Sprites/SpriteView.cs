//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a sprite document of each kind looks in the workspace and in a list, and its inspector.
//

using System.Numerics;

namespace NoZ.Editor;

public static partial class SpriteView
{
    // A sprite of one kind: its editor, and what it draws in its own way.
    internal static DocumentView Of(Func<Document, DocumentEditor>? editor, Action<Document>? draw = null,
        Func<Document, bool>? thumbnail = null, Action<Document>? inspector = null) => new()
    {
        Icon = () => EditorAssets.Sprites.AssetIconSprite,
        EditorFactory = editor,
        Draw = draw ?? (doc => Draw((SpriteDocument)doc)),
        DrawThumbnail = thumbnail ?? (doc => DrawThumbnail((SpriteDocument)doc)),
        InspectorUI = inspector ?? (doc => InspectorUI((SpriteDocument)doc)),
    };

    internal static partial class WidgetIds
    {
        public static partial WidgetId PixelsPerUnit { get; }
        public static partial WidgetId FilterDropDown { get; }
        public static partial WidgetId SkeletonDropDown { get; }
        public static partial WidgetId BoneDropDown { get; }
        public static partial WidgetId ShowInSkeleton { get; }
        public static partial WidgetId ConstraintDropDown { get; }
        public static partial WidgetId SortOrder { get; }
        public static partial WidgetId AnimatedToggle { get; }
    }

    private static partial class InstanceWidgetIds
    {
        public static partial WidgetId SourceField { get; }
        public static partial WidgetId FlipXToggle { get; }
        public static partial WidgetId FlipYToggle { get; }
        public static partial WidgetId RotationDropDown { get; }
    }

    public static void Draw(SpriteDocument doc)
    {
        doc.DrawOrigin();

        if (doc.Sprite != null)
            doc.DrawSprite();
        else
            doc.DrawBounds();
    }

    public static bool DrawThumbnail(SpriteDocument doc)
    {
        if (doc.Sprite != null)
        {
            UI.Image(doc.Sprite, ImageStyle.Center);
            return true;
        }

        return false;
    }

    private static void DrawTexturedRect(SpriteDocument doc, Texture texture, Rect bounds, Color color, Rect? uv = null)
    {
        using (Graphics.PushState())
        {
            Graphics.SetTransform(doc.Transform);
            Graphics.SetTexture(texture);
            Graphics.SetShader(EditorAssets.Shaders.Texture);
            Graphics.SetTextureFilter(doc.TextureFilter);
            Graphics.SetColor(color);
            if (uv.HasValue)
                Graphics.Draw(bounds, uv.Value, order: doc.SortOrder);
            else
                Graphics.Draw(bounds, order: doc.SortOrder);
        }
    }

    public static void DrawSprite(this SpriteDocument doc, in Vector2 offset = default, float alpha = 1.0f, int frame = 0)
    {
        var sprite = doc.Sprite;
        if (sprite == null) return;

        using (Graphics.PushState())
        {
            Graphics.SetTextureFilter(doc.TextureFilter);
            Graphics.SetShader(EditorAssets.Shaders.Sprite);
            Graphics.SetColor(Color.White.WithAlpha(alpha * Workspace.XrayAlpha));
            if (offset != default)
                Graphics.SetTransform(Matrix3x2.CreateTranslation(offset) * Graphics.Transform);
            Graphics.Draw(sprite, doc.SortOrder, frame: frame);
        }
    }

    public static void DrawSprite(this SpriteDocument doc, ReadOnlySpan<Matrix3x2> bindPose, ReadOnlySpan<Matrix3x2> animatedPose, in Matrix3x2 baseTransform, int frame = 0, Color? tint = null)
    {
        if (doc.IsMultiSprite)
        {
            foreach (var part in doc.GetExportParts())
            {
                var atlasPart = new SpriteAtlasPart(part.Group, part.Group == null);
                var spritePart = doc.GetPartSprite(atlasPart, part.AssetName);
                if (spritePart == null)
                    continue;

                var boneIndex = part.Group != null ? doc.ResolveGroupBone(part.Group) : doc.BoneIndex;
                var sortOrder = part.Group != null ? doc.ResolveGroupSortOrder(part.Group) : doc.SortOrder;
                DrawSkinnedSprite(
                    doc,
                    spritePart,
                    boneIndex,
                    sortOrder,
                    bindPose,
                    animatedPose,
                    baseTransform,
                    frame,
                    tint);
            }
            return;
        }

        var sprite = doc.Sprite;
        if (sprite == null)
        {
            Log.Info($"[SKEL DEBUG] '{doc.Name}': Sprite is null");
            return;
        }

        DrawSkinnedSprite(
            doc,
            sprite,
            doc.BoneIndex,
            doc.SortOrder,
            bindPose,
            animatedPose,
            baseTransform,
            frame,
            tint);
    }

    private static void DrawSkinnedSprite(
        SpriteDocument doc,
        Sprite sprite,
        int boneIndex,
        byte sortOrder,
        ReadOnlySpan<Matrix3x2> bindPose,
        ReadOnlySpan<Matrix3x2> animatedPose,
        in Matrix3x2 baseTransform,
        int frame,
        Color? tint)
    {
        using var _ = Graphics.PushState();
        Graphics.SetShader(EditorAssets.Shaders.Sprite);
        Graphics.SetColor(tint ?? Color.White);

        var transform = boneIndex >= 0 &&
                        boneIndex < bindPose.Length &&
                        boneIndex < animatedPose.Length
            ? bindPose[boneIndex] * animatedPose[boneIndex] * baseTransform
            : baseTransform;
        Graphics.SetTextureFilter(doc.TextureFilter);
        Graphics.SetTransform(transform);
        Graphics.Draw(sprite, sortOrder, frame: frame);
    }

    public static void InspectorUI(SpriteDocument doc)
    {
        if (Inspector.IsSectionCollapsed)
            return;

        using (Inspector.BeginProperty("Pixels Per Unit"))
        {
            var current = doc.PixelsPerUnitOverride ?? EditorApplication.Config.PixelsPerUnit;
            var label = doc.PixelsPerUnitOverride.HasValue
                ? $"{current}"
                : $"{current} (Default)";
            UI.DropDown(WidgetIds.PixelsPerUnit, () =>
            [
                ..new[] { 8, 16, 32, 64, 128, 256 }.Select(v => new PopupMenuItem
                {
                    Label = v == EditorApplication.Config.PixelsPerUnit ? $"{v} (Default)" : $"{v}",
                    Handler = () =>
                    {
                        Undo.Record(doc);
                        doc.PixelsPerUnitOverride = v == EditorApplication.Config.PixelsPerUnit ? null : v;
                        doc.UpdateBounds();
                        AtlasManager.UpdateSource(doc);
                        AssetManifest.IsModified = true;
                    }
                })
            ], label);
        }

        using (Inspector.BeginProperty("Filter"))
        {
            var current = doc.TextureFilterOverride ?? doc.DefaultTextureFilter;
            var filterLabel = doc.TextureFilterOverride.HasValue
                ? $"{current}"
                : $"{current} (Default)";
            UI.DropDown(WidgetIds.FilterDropDown, () =>
            [
                new PopupMenuItem
                {
                    Label = doc.DefaultTextureFilter == TextureFilter.Point ? "Point (Default)" : "Point",
                    Handler = () =>
                    {
                        Undo.Record(doc);
                        doc.TextureFilterOverride = doc.DefaultTextureFilter == TextureFilter.Point ? null : TextureFilter.Point;
                        doc.MarkSpriteDirty();
                        AssetManifest.IsModified = true;
                    }
                },
                new PopupMenuItem
                {
                    Label = doc.DefaultTextureFilter == TextureFilter.Linear ? "Linear (Default)" : "Linear",
                    Handler = () =>
                    {
                        Undo.Record(doc);
                        doc.TextureFilterOverride = doc.DefaultTextureFilter == TextureFilter.Linear ? null : TextureFilter.Linear;
                        doc.MarkSpriteDirty();
                        AssetManifest.IsModified = true;
                    }
                }
            ], filterLabel);
        }

        using (Inspector.BeginProperty("Size"))
        {
            var sizes = EditorApplication.Config.SpriteSizes;
            var constraintLabel = "Auto";
            if (doc.ConstrainedSize.HasValue)
                for (int i = 0; i < sizes.Length; i++)
                    if (doc.ConstrainedSize.Value == sizes[i].Size)
                    {
                        constraintLabel = sizes[i].Label;
                        break;
                    }

            UI.DropDown(WidgetIds.ConstraintDropDown, () =>
            [
                ..EditorApplication.Config.SpriteSizes.Select(s =>
                    new PopupMenuItem { Label = s.Label, Handler = () =>
                    {
                        Undo.Record(doc);
                        doc.ConstrainedSize = s.Size;
                        doc.UpdateBounds();
                        AtlasManager.UpdateSource(doc);
                        AssetManifest.IsModified = true;
                    }}),
                new PopupMenuItem { Label = "Auto", Handler = () =>
                {
                    Undo.Record(doc);
                    doc.ConstrainedSize = null;
                    doc.UpdateBounds();
                    AtlasManager.UpdateSource(doc);
                    AssetManifest.IsModified = true;
                }}
            ], constraintLabel, EditorAssets.Sprites.IconConstraint);
        }

        using (Inspector.BeginProperty("Sort Order"))
        {
            EditorUI.SortOrderDropDown(WidgetIds.SortOrder, doc.SortOrderId, id =>
            {
                Undo.Record(doc);
                doc.SortOrderId = id;
                AssetManifest.IsModified = true;
            });
        }

        using (Inspector.BeginProperty("Skeleton"))
        {
            var skeleton = EditorUI.SkeletonField(WidgetIds.SkeletonDropDown, doc.Skeleton.Value);
            if (UI.WasChanged())
            {
                Undo.Record(doc);
                if (skeleton != null)
                {
                    doc.Skeleton = skeleton;
                    skeleton.UpdateSprites();
                }
                else
                {
                    var old = doc.Skeleton.Value;
                    doc.Skeleton.Clear();
                    doc.BoneName = null;
                    old?.UpdateSprites();
                }
            }
        }

        if (doc.Skeleton.IsResolved)
        {
            using (Inspector.BeginProperty("Bone"))
            {
                var skeleton = doc.Skeleton.Value!;
                var boneLabel = doc.BoneName ?? "None";

                UI.DropDown(WidgetIds.BoneDropDown, () =>
                {
                    var boneItems = new List<PopupMenuItem>();
                    for (var i = 0; i < skeleton.BoneCount; i++)
                    {
                        var boneName = skeleton.Bones[i].Name;
                        boneItems.Add(new PopupMenuItem
                        {
                            Label = boneName,
                            Handler = () =>
                            {
                                Undo.Record(doc);
                                doc.BoneName = boneName;
                                doc.ResolveBone();
                                doc.Skeleton.Value?.UpdateSprites();
                            }
                        });
                    }
                    boneItems.Add(new PopupMenuItem
                    {
                        Label = "None",
                        Handler = () =>
                        {
                            Undo.Record(doc);
                            doc.BoneName = null;
                            doc.ResolveBone();
                            doc.Skeleton.Value?.UpdateSprites();
                        }
                    });
                    return [.. boneItems];
                }, boneLabel, EditorAssets.Sprites.IconBone);
            }

            using (Inspector.BeginProperty("Show In Skeleton"))
            {
                var showInSkeleton = UI.Toggle(WidgetIds.ShowInSkeleton, doc.ShowInSkeleton, EditorStyle.Inspector.Toggle);
                if (UI.WasChanged())
                {
                    Undo.Record(doc);
                    doc.ShowInSkeleton = showInSkeleton;
                    doc.Skeleton.Value?.UpdateSprites();
                }
            }
        }
    }

    public static void Draw(SpriteInstanceDocument doc)
    {
        doc.DrawOrigin();

        var srcDoc = doc.Source.Value;
        var srcSprite = srcDoc?.Sprite;
        if (srcSprite == null)
        {
            doc.DrawBounds();
            return;
        }

        using (Graphics.PushState())
        {
            Graphics.SetTextureFilter(srcDoc!.TextureFilter);
            Graphics.SetShader(EditorAssets.Shaders.Sprite);
            Graphics.SetColor(Color.White.WithAlpha(Workspace.XrayAlpha));

            Graphics.SetTransform(doc.LocalTransform * Graphics.Transform);
            Graphics.Draw(srcSprite, order: 0);
        }
    }

    public static bool DrawThumbnail(SpriteInstanceDocument doc)
    {
        var srcSprite = doc.Source.Value?.Sprite;
        if (srcSprite == null)
            return false;

        UI.Image(srcSprite, ImageStyle.Center);
        return true;
    }

    public static void InspectorUI(SpriteInstanceDocument doc)
    {
        if (Inspector.IsSectionCollapsed) return;

        using (Inspector.BeginProperty("Source"))
        {
            var newRef = EditorUI.SpriteField(InstanceWidgetIds.SourceField, doc.Source);
            if (newRef.Value != doc.Source.Value)
            {
                Undo.Record(doc);
                doc.Source = newRef;
            }
        }

        using (Inspector.BeginProperty("Flip X"))
        {
            if (UI.Toggle(InstanceWidgetIds.FlipXToggle, doc.FlipX, EditorStyle.Inspector.Toggle))
            {
                Undo.Record(doc);
                doc.FlipX = !doc.FlipX;
            }
        }

        using (Inspector.BeginProperty("Flip Y"))
        {
            if (UI.Toggle(InstanceWidgetIds.FlipYToggle, doc.FlipY, EditorStyle.Inspector.Toggle))
            {
                Undo.Record(doc);
                doc.FlipY = !doc.FlipY;
            }
        }

        using (Inspector.BeginProperty("Rotation"))
        {
            UI.DropDown(InstanceWidgetIds.RotationDropDown, () =>
            [
                ..new[] { 0, 90, 180, 270 }.Select(deg => new PopupMenuItem
                {
                    Label = $"{deg}°",
                    Handler = () =>
                    {
                        Undo.Record(doc);
                        doc.Rotation = deg;
                    }
                })
            ], $"{doc.Rotation}°");
        }
    }

    public static void Draw(ImageSpriteDocument doc)
    {
        doc.DrawOrigin();

        if (doc.Sprite != null)
            doc.DrawSprite();
        else if (doc.PreviewTexture is { } texture)
            DrawTexturedRect(doc, texture, doc.Bounds, Color.White);
        else
            doc.DrawBounds();
    }

    public static bool DrawThumbnail(ImageSpriteDocument doc)
    {
        if (DrawThumbnail((SpriteDocument)doc))
            return true;
        if (doc.PreviewTexture is not { } texture)
            return false;
        UI.Image(texture, ImageStyle.Center);
        return true;
    }

    public static void InspectorUI(PixelDocument doc)
    {
        InspectorUI((SpriteDocument)doc);

        using var section = Inspector.BeginSection("PIXEL");
        if (Inspector.IsSectionCollapsed) return;

        using (Inspector.BeginProperty("Animated"))
        {
            if (UI.Toggle(WidgetIds.AnimatedToggle, doc.IsAnimated, EditorStyle.Inspector.Toggle))
            {
                Undo.Record(doc);
                doc.IsAnimated = !doc.IsAnimated;
                doc.MarkSpriteDirty();
            }
        }
    }

    public static bool DrawThumbnail(GeneratedSpriteDocument doc)
    {
        if (doc.Generation.Job.Texture is not { } texture)
            return DrawThumbnail((SpriteDocument)doc);
        UI.Image(texture, ImageStyle.Center);
        return true;
    }

    public static void Draw(GeneratedSpriteDocument doc)
    {
        doc.DrawOrigin();

        var gen = doc.Generation;
        var texture = gen.Job.Texture;
        if (texture != null)
        {
            var ppu = 1.0f / doc.PixelsPerUnit;
            var cs = doc.ConstrainedSize ?? new Vector2Int(256, 256);
            var rect = new Rect(
                cs.X * ppu * -0.5f,
                cs.Y * ppu * -0.5f,
                cs.X * ppu,
                cs.Y * ppu);

            using (Graphics.PushState())
            {
                Graphics.SetTransform(doc.Transform);
                Graphics.SetTexture(texture);
                Graphics.SetShader(EditorAssets.Shaders.Texture);
                var alpha = gen.IsGenerating ? 0.3f : Workspace.XrayAlpha;
                Graphics.SetColor(Color.White.WithAlpha(alpha));
                Graphics.Draw(rect);
            }
        }
        else if (doc.Sprite != null)
            doc.DrawSprite(alpha: gen.IsGenerating ? 0.3f : 1.0f);
        else
            doc.DrawBounds();

        if (gen.IsGenerating)
        {
            var angle = Time.TotalTime * 3f;
            var rotation = Matrix3x2.CreateRotation(angle);
            var pulse = 0.7f + 0.3f * (0.5f + 0.5f * MathF.Sin(Time.TotalTime * 3f));
            var scale = Matrix3x2.CreateScale(pulse);

            using (Graphics.PushState())
            {
                Graphics.SetShader(EditorAssets.Shaders.Sprite);
                Graphics.SetTransform(scale * rotation * doc.Transform);
                Graphics.SetSortGroup(7);
                if (doc.IsEditing)
                    Graphics.SetLayer(EditorLayer.DocumentEditor);
                Graphics.SetColor(Color.White);
                Graphics.Draw(EditorAssets.Sprites.IconGenerating);
            }
        }
    }
}
