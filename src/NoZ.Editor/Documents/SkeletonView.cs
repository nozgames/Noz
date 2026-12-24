//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

public static class SkeletonView
{
    public static void Draw(SkeletonDocument doc)
    {
        doc.DrawOrigin();

        using (Gizmos.PushState(EditorLayer.DocumentEditor))
        {
            Graphics.SetTransform(doc.Transform);

            for (var boneIndex = 0; boneIndex < doc.BoneCount; boneIndex++)
            {
                ref readonly var b = ref doc.Bones[boneIndex];
                if (b.ParentIndex >= 0 && !b.IsConnected)
                {
                    ref readonly var p = ref doc.Bones[b.ParentIndex];
                    Graphics.SetSortGroup(1);
                    Gizmos.SetColor(EditorStyle.Skeleton.ParentLineColor);
                    Gizmos.DrawDashedLine(b.HeadWorld, p.TailWorld, order: 1);
                }

                Gizmos.DrawBoneAndJoints(doc, boneIndex);
            }
        }

        doc.DrawSprites();
    }

    public static void DrawSprites(this SkeletonDocument doc)
    {
        using (Graphics.PushState())
        {
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetSortGroup(0);

            for (var i = 0; i < doc.Attachments.Count; i++)
                (doc.Attachments[i] as SpriteDocument)?.DrawSprite(
                    doc.WorldToLocal.AsReadonlySpan().Slice(0, doc.BoneCount),
                    doc.LocalToWorld.AsReadonlySpan().Slice(0, doc.BoneCount),
                    doc.Transform);
        }
    }

    public static int HitTestBones(this SkeletonDocument doc, Matrix3x2 transform, Vector2 position, Span<int> bones)
    {
        var hitCount = 0;
        for (var boneIndex = doc.BoneCount - 1; boneIndex >= 0 && hitCount < bones.Length; boneIndex--)
        {
            var b = doc.Bones[boneIndex];
            var localToWorld = doc.LocalToWorld[boneIndex] * transform;
            var boneStart = Vector2.Transform(Vector2.Zero, localToWorld);
            var boneEnd = Vector2.Transform(new Vector2(b.Length, 0), localToWorld);

            if (!Gizmos.HitTestBone(boneStart, boneEnd, position))
                continue;

            bones[hitCount++] = boneIndex;
        }

        return hitCount;
    }

    public static int HitTestBone(this SkeletonDocument doc, Matrix3x2 transform, Vector2 position, bool cycle = false)
    {
        Span<int> bones = stackalloc int[Skeleton.MaxBones];
        var boneCount = doc.HitTestBones(transform, position, bones);
        if (boneCount == 0)
            return -1;

        // Return topmost bone (first in list since we iterate in reverse order)
        if (!cycle)
            return bones[0];

        // Find the first selected bone and cycle to the next one
        for (var i = 0; i < boneCount; i++)
        {
            if (!doc.Bones[bones[i]].IsSelected)
                continue;

            // Return the next bone in the list (wrap around)
            return bones[(i + 1) % boneCount];
        }

        // No selected bone found, return topmost
        return bones[0];
    }

    public static int HitTestBone(this SkeletonDocument doc, Vector2 worldPos, bool cycle = false)
    {
        return doc.HitTestBone(Matrix3x2.CreateTranslation(doc.Position), worldPos, cycle);
    }

    public static BoneHitResult HitTestJoints(this SkeletonDocument doc, Vector2 worldPos, bool cycle = false)
    {
        Span<BoneHitResult> hits = stackalloc BoneHitResult[Skeleton.MaxBones * 3];
        var hitCount = 0;

        // Joints take priority over bone bodies: collect all joint hits first,
        // and only fall through to body hits if no joint was hit anywhere.
        for (var boneIndex = doc.BoneCount - 1; boneIndex >= 0; boneIndex--)
        {
            var bone = doc.Bones[boneIndex];
            var headPos = bone.HeadWorld + doc.Position;
            var tailPos = bone.TailWorld + doc.Position;

            if (Gizmos.HitTestJoint(headPos, worldPos))
                hits[hitCount++] = new BoneHitResult { BoneIndex = boneIndex, HitType = BoneHitType.Head };

            if (Gizmos.HitTestJoint(tailPos, worldPos))
                hits[hitCount++] = new BoneHitResult { BoneIndex = boneIndex, HitType = BoneHitType.Tail };
        }

        if (hitCount == 0)
        {
            for (var boneIndex = doc.BoneCount - 1; boneIndex >= 0; boneIndex--)
            {
                var bone = doc.Bones[boneIndex];
                var headPos = bone.HeadWorld + doc.Position;
                var tailPos = bone.TailWorld + doc.Position;

                if (Gizmos.HitTestBone(headPos, tailPos, worldPos))
                    hits[hitCount++] = new BoneHitResult { BoneIndex = boneIndex, HitType = BoneHitType.Bone };
            }
        }

        if (hitCount == 0)
            return new BoneHitResult { BoneIndex = -1, HitType = BoneHitType.None };

        if (!cycle)
            return hits[0];

        for (var i = 0; i < hitCount; i++)
        {
            var hit = hits[i];
            var isSelected = hit.HitType switch
            {
                BoneHitType.Head => doc.Bones[hit.BoneIndex].IsHeadSelected,
                BoneHitType.Tail => doc.Bones[hit.BoneIndex].IsTailSelected,
                BoneHitType.Bone => doc.Bones[hit.BoneIndex].IsFullySelected,
                _ => false
            };

            if (isSelected)
                return hits[(i + 1) % hitCount];
        }

        return hits[0];
    }
}
