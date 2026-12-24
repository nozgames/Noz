//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

internal static partial class AnimationView
{
    private static partial class WidgetIds
    {
        public static partial WidgetId AdditiveToggle { get; }
    }

    public static void InspectorUI(AnimationDocument doc)
    {
        using var section = Inspector.BeginSection("ANIMATION");
        if (Inspector.IsSectionCollapsed) return;

        using (Inspector.BeginProperty("Additive"))
        {
            var additive = UI.Toggle(WidgetIds.AdditiveToggle, doc.IsAdditive, EditorStyle.Inspector.Toggle);
            if (UI.WasChanged())
            {
                Undo.Record(doc);
                doc.IsAdditive = additive;
            }
        }
    }

    public static void Draw(AnimationDocument doc)
    {
        if (doc.Skeleton == null)
        {
            doc.DrawOrigin();
            return;
        }

        using (Gizmos.PushState(EditorLayer.Document))
        {
            DrawBones(doc);
            doc.DrawOrigin();
            Graphics.SetSortGroup(0);
            doc.DrawSprites();
        }
    }

    private static void DrawBones(AnimationDocument doc)
    {
        if (doc.Skeleton == null) return;

        var transform = doc.Transform;
        Graphics.SetTransform(transform);
        Graphics.SetSortGroup(1);
        Gizmos.SetColor(EditorStyle.Skeleton.BoneColor);

        for (var boneIndex = 0; boneIndex < doc.Skeleton.BoneCount; boneIndex++)
        {
            ref readonly var b = ref doc.Skeleton.Bones[boneIndex];
            ref readonly var boneTransform = ref doc.LocalToWorld[boneIndex];
            var p0 = Vector2.Transform(Vector2.Zero, boneTransform);
            var p1 = Vector2.Transform(new Vector2(b.Length, 0), boneTransform);
            Gizmos.DrawBone(p0, p1);

            if (!b.IsConnected && boneIndex > 0)
            {
                ref readonly var p = ref doc.Skeleton.Bones[b.ParentIndex];
                var pt = Vector2.Transform(new Vector2(p.Length, 0), doc.LocalToWorld[b.ParentIndex]);
                Gizmos.SetColor(EditorStyle.Skeleton.ParentLineColor);
                Gizmos.DrawDashedLine(p0, pt);
            }
        }
    }

    public static void DrawSprites(this AnimationDocument doc)
    {
        if (doc.Skeleton == null || doc.Skeleton.IsDisposed) return;

        using (Graphics.PushState())
        {
            Graphics.SetLayer(EditorLayer.Document);

            for (var i = 0; i < doc.Skeleton.Attachments.Count; i++)
                (doc.Skeleton.Attachments[i] as SpriteDocument)?.DrawSprite(
                    doc.Skeleton.WorldToLocal.AsReadonlySpan().Slice(0, doc.Skeleton.BoneCount),
                    doc.LocalToWorld.AsReadonlySpan().Slice(0, doc.BoneCount),
                    doc.Transform);
        }
    }

    public static int HitTestBones(
        this AnimationDocument doc,
        Matrix3x2 transform,
        Vector2 position,
        Span<int> bones,
        int maxBones = NoZ.Skeleton.MaxBones)
    {
        if (doc.Skeleton == null)
            return 0;

        var hitCount = 0;
        for (var boneIndex = doc.Skeleton.BoneCount - 1; boneIndex >= 0 && hitCount < maxBones; boneIndex--)
        {
            var bone = doc.Skeleton.Bones[boneIndex];
            var localToWorld = doc.LocalToWorld[boneIndex] * transform;
            var boneStart = Vector2.Transform(Vector2.Zero, localToWorld);
            var boneEnd = Vector2.Transform(new Vector2(bone.Length, 0), localToWorld);

            if (!Gizmos.HitTestBone(boneStart, boneEnd, position))
                continue;

            bones[hitCount++] = boneIndex;
        }

        return hitCount;
    }

    public static int HitTestBone(this AnimationDocument doc, Matrix3x2 transform, Vector2 position)
    {
        var bones = new int[1];
        if (doc.HitTestBones(transform, position, bones, 1) == 0)
            return -1;
        return bones[0];
    }
}
