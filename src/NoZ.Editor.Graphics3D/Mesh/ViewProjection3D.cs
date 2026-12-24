//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Points and segments of the model in a view's pixels, for what works by the pixel without a view
//  (a brush's reach, picking).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class ViewProjection3D
{
    // A point in view pixels; false behind the near plane (reversed-Z: z > w).
    public static bool Project(in Matrix4x4 viewProjection, Vector2 viewPixels, Vector3 world, out Vector2 pixel)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        pixel = default;
        if (!InFront(clip)) return false;
        pixel = ClipToPixels(clip, viewPixels);
        return true;
    }

    // A segment in view pixels, cut where it crosses the near plane (Blender's edge projection,
    // V3D_PROJ_TEST_CLIP_NEAR); false when it is wholly behind.
    public static bool ProjectSegment(in Matrix4x4 viewProjection, Vector2 viewPixels, Vector3 a, Vector3 b, out Vector2 pa, out Vector2 pb)
    {
        var ca = Vector4.Transform(new Vector4(a, 1f), viewProjection);
        var cb = Vector4.Transform(new Vector4(b, 1f), viewProjection);
        pa = pb = default;
        var inA = InFront(ca);
        var inB = InFront(cb);
        if (!inA && !inB) return false;
        if (!inA || !inB)
        {
            // Reversed-Z: the near plane is z = w, in front where w - z >= 0.
            var da = ca.W - ca.Z;
            var db = cb.W - cb.Z;
            var t = da / (da - db);
            var cut = Vector4.Lerp(ca, cb, Math.Clamp(t, 0f, 1f));
            if (inA) cb = cut;
            else ca = cut;
        }
        pa = ClipToPixels(ca, viewPixels);
        pb = ClipToPixels(cb, viewPixels);
        return true;
    }

    private const float NearW = 1e-6f;
    private static bool InFront(Vector4 clip) => clip.W > NearW && clip.Z <= clip.W;
    private static Vector2 ClipToPixels(Vector4 clip, Vector2 size) =>
        new((clip.X / clip.W + 1f) * 0.5f * size.X, (1f - clip.Y / clip.W) * 0.5f * size.Y);
}
