//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's transform (View3DTransformDelta: about the median point) on a level's object: its
//  origin and its orientation (delta * orientation), scale uniform or along the local axis nearest
//  the world axis; and where a placement snaps.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public static class LevelTransform
{
    // The delta's move of a point (View3DTransformDelta.Apply with exact quarter turns).
    public static Vector3 ApplyDelta(in View3DTransformDelta delta, Vector3 point, in Matrix4x4 rotation)
    {
        var local = point - delta.Pivot;
        if (delta.Scale != Vector3.One)
        {
            var scaled = local;
            for (var i = 0; i < 3; i++)
            {
                var axis = View3DControls.Axis(i);
                scaled += axis * (Vector3.Dot(local, axis) * (View3DTransform.Component(delta.Scale, i) - 1f));
            }
            local = scaled;
        }
        return delta.Pivot + Vector3.Transform(local, rotation) + delta.Translation;
    }

    // An object's pose moved from `start` by the delta (positions to 0.1 mm, angles to 0.001
    // degrees); its orientation and size only where the delta turns or scales.
    public static LevelObjectPose Apply(LevelObjectKind kind, in LevelObjectPose start, in View3DTransformDelta delta)
    {
        var rotation = LevelEdit.ExactRotation(delta.Rotation);
        var pose = start;
        pose.Position = LevelEdit.RoundPosition(ApplyDelta(delta, start.Position, rotation));

        var turns = !delta.Rotation.IsIdentity;
        if (turns && kind != LevelObjectKind.Light)
        {
            if (start.Rotation == null && LevelEdit.TryAxisAngle(delta.Rotation, out var axis, out var degrees) && (axis == 1 || degrees == 0f))
            {
                pose.Yaw = LevelEdit.NormalizeDegrees(start.Yaw + degrees);
            }
            else
            {
                var m = LevelFile.RotationMatrix(start.Yaw, start.Rotation) * rotation;
                LevelEdit.SetOrientation(ref pose, m);
            }
        }

        if (delta.Scale != Vector3.One)
        {
            var uniform = delta.Scale.X == delta.Scale.Y && delta.Scale.Y == delta.Scale.Z;
            var factor = Vector3.One;
            if (uniform) factor = new Vector3(delta.Scale.X);
            else
            {
                // Along the world axis scaled: the object's local axis nearest it.
                var local = LevelFile.RotationMatrix(start.Yaw, start.Rotation);
                for (var i = 0; i < 3; i++)
                {
                    var k = View3DTransform.Component(delta.Scale, i);
                    if (k == 1f) continue;
                    var world = View3DControls.Axis(i);
                    var best = 0;
                    var bestDot = -1f;
                    for (var j = 0; j < 3; j++)
                    {
                        var row = j switch { 0 => new Vector3(local.M11, local.M12, local.M13), 1 => new Vector3(local.M21, local.M22, local.M23), _ => new Vector3(local.M31, local.M32, local.M33) };
                        var d = MathF.Abs(Vector3.Dot(row, world));
                        if (d > bestDot) { bestDot = d; best = j; }
                    }
                    factor = best switch { 0 => factor with { X = factor.X * k }, 1 => factor with { Y = factor.Y * k }, _ => factor with { Z = factor.Z * k } };
                }
            }
            switch (kind)
            {
                case LevelObjectKind.Mesh or LevelObjectKind.Entity:
                    pose.Scale = RoundScale(start.Scale * factor);
                    break;
                case LevelObjectKind.Clip or LevelObjectKind.Marker:
                    pose.Size = RoundScale(Vector3.Abs(start.Size * factor));
                    break;
                case LevelObjectKind.Light when uniform:
                    pose.Radius = LevelFile.RoundPosition(MathF.Abs(start.Radius * factor.X));
                    break;
            }
        }
        return pose;
    }

    // Where a placement lands: the hit snapped to the grid across (X, Z), its height kept on a
    // floor (an upward face) and snapped on anything else; step 0 doesn't snap.
    public static Vector3 SnapPlacement(Vector3 hit, Vector3 normal, float step)
    {
        if (step <= 0f) return LevelEdit.RoundPosition(hit);
        var x = View3DTransformMath.Snap(hit.X, step);
        var z = View3DTransformMath.Snap(hit.Z, step);
        var y = normal.Y > 0.7f ? hit.Y : View3DTransformMath.Snap(hit.Y, step);
        return LevelEdit.RoundPosition(new Vector3(x, y, z));
    }

    private static Vector3 RoundScale(Vector3 s) => LevelEdit.RoundPosition(s);
}
