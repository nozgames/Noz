//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A box in clip space before its division: across, up and the distance along the view (w). Of an axis-aligned box
//  carried by a matrix, or of a posed skinned mesh from its joints' own boxes; what the box holds lies in it.
//

using System.Numerics;

namespace NoZ;

internal struct ClipBox
{
    public Vector3 Min, Max;        // x, y, w of the clip position

    // Not known: it may be everywhere.
    public static ClipBox Anywhere => new() { Min = new Vector3(float.NegativeInfinity), Max = new Vector3(float.PositiveInfinity) };
    private static ClipBox Nothing => new() { Min = new Vector3(float.PositiveInfinity), Max = new Vector3(float.NegativeInfinity) };

    public static ClipBox Of(in Vector3 min, in Vector3 max, in Matrix4x4 toClip)
    {
        var box = Nothing;
        box.Grow((min + max) * 0.5f, (max - min) * 0.5f, toClip);
        return box;
    }

    // A posed vertex is a mean of its rest position carried by each joint it follows, so it lies between those
    // joints' boxes: in the box round all of them.
    public static ClipBox Of(SkinnedMesh mesh, ReadOnlySpan<Matrix4x4> skin, in Matrix4x4 toClip) => Of(mesh.JointBoxes, mesh.WholeWeights, skin, toClip);

    public static ClipBox Of(ReadOnlySpan<(Vector3 Center, Vector3 Extents)> boxes, bool wholeWeights, ReadOnlySpan<Matrix4x4> skin, in Matrix4x4 toClip)
    {
        if (boxes.Length == 0 || boxes.Length > skin.Length) return Anywhere;
        var box = Nothing;
        if (!wholeWeights) box.Grow(default, default, toClip);
        for (var j = 0; j < boxes.Length; j++)
            if (boxes[j].Extents.X >= 0f)
                box.Grow(boxes[j].Center, boxes[j].Extents, skin[j] * toClip);
        return box;
    }

    private void Grow(in Vector3 center, in Vector3 extents, in Matrix4x4 m)
    {
        var c = new Vector3(
            center.X * m.M11 + center.Y * m.M21 + center.Z * m.M31 + m.M41,
            center.X * m.M12 + center.Y * m.M22 + center.Z * m.M32 + m.M42,
            center.X * m.M14 + center.Y * m.M24 + center.Z * m.M34 + m.M44);
        var e = new Vector3(
            extents.X * MathF.Abs(m.M11) + extents.Y * MathF.Abs(m.M21) + extents.Z * MathF.Abs(m.M31),
            extents.X * MathF.Abs(m.M12) + extents.Y * MathF.Abs(m.M22) + extents.Z * MathF.Abs(m.M32),
            extents.X * MathF.Abs(m.M14) + extents.Y * MathF.Abs(m.M24) + extents.Z * MathF.Abs(m.M34));
        Min = Vector3.Min(Min, c - e);
        Max = Vector3.Max(Max, c + e);
    }
}
