//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An emitter moved, turned and scaled in the view (G / R / S, View3D.Transform.cs), as text:
//  the view's delta (world space, the view's axes) taken into the effect's space and written
//  to the emitter's lines, rounded, only where a value changes.
//
//    frame       where the effect's space sits in the view: the stand's origin and rotation
//                (Vfx3DPreviewScene), as VfxWorld3D.Play places the effect. A sub-emitter runs
//                at its parent's particles with no rotation of the effect's (VfxWorld3D: its
//                frame is its own then the particle's position), so its frame is the origin
//                alone and its pivot its offset from there.
//    Move        the emitter's `position` (m, 3 decimals).
//    Rotate      the emitter's `rotation`: the turn composed with what it says (the view's turn
//                about the pivot, so it acts in world axes), back to degrees in the format's
//                order (VfxMath3D.Euler: z of x of y) picking the angles nearest the ones
//                written, so a turn about one axis changes one number; 0.1 degree.
//    Scale       the shape's `scale` (the emitter has none): a uniform factor scales all three;
//                one along a locked axis scales the shape's own axis nearest to it (the emitter's
//                and the shape's rotation taken into account); 3 decimals.
//
//  A value whose rounded result is what the file says (or its default, unsaid) is left alone:
//  no line written. A line written keeps its place (Vfx3DTextEdit), as the inspector writes it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public readonly record struct Vfx3DEmitterFrame(Vector3 Origin, Quaternion Rotation)
{
    public static Vfx3DEmitterFrame Identity => new(Vector3.Zero, Quaternion.Identity);
}

public static class Vfx3DEmitterTransform
{
    public static Vector3 Position(Vfx3DEmitterSource e) => Vector(e, Vfx3DVocabulary.Emitter, "position");
    public static Vector3 Rotation(Vfx3DEmitterSource e) => Vector(e, Vfx3DVocabulary.Emitter, "rotation");
    public static Vector3 ShapeRotation(Vfx3DEmitterSource e) => Vector(e, Vfx3DVocabulary.Shape, "rotation");
    public static Vector3 ShapeScale(Vfx3DEmitterSource e) => Vector(e, Vfx3DVocabulary.Shape, "scale");

    private static Vector3 Vector(Vfx3DEmitterSource e, string place, string word) =>
        Vfx3DFields.Get(e, Vfx3DVocabulary.Term(place, word)!).Value.Vector;

    // Whether another emitter of the effect starts this one (it then runs at its parent's
    // particles: Vfx3DEmitterFrame's note).
    public static bool IsSubEmitter(Vfx3DSource source, string emitter) =>
        source.Emitters.Any(e => e.SubEmitters.Any(s => s.Emitter == emitter));

    // The emitter's place in the view (the transform's pivot).
    public static Vector3 Pivot(Vfx3DEmitterSource e, in Vfx3DEmitterFrame frame) =>
        frame.Origin + Vector3.Transform(Position(e), frame.Rotation);

    // The text with the emitter transformed by delta (delta.Pivot: its Pivot). Unchanged when
    // nothing rounds to a new value, or the emitter isn't there.
    public static string Apply(string text, string emitter, in View3DTransformDelta delta, in Vfx3DEmitterFrame frame)
    {
        var e = Vfx3DSource.Parse(text).Emitters.FirstOrDefault(x => x.Name == emitter);
        if (e == null) return text;
        var toEffect = Quaternion.Conjugate(Quaternion.Normalize(frame.Rotation));

        if (delta.Translation != Vector3.Zero)
        {
            var position = Position(e);
            var world = delta.Apply(frame.Origin + Vector3.Transform(position, frame.Rotation));
            var moved = RoundMetres(Vector3.Transform(world - frame.Origin, toEffect));
            if (moved != position) text = Write(text, emitter, Vfx3DVocabulary.Emitter, "position", moved);
        }

        var rotation = Rotation(e);
        if (!delta.Rotation.IsIdentity)
        {
            // In the effect's space: into the view's, turned, back (the rightmost acts first).
            var q = toEffect * delta.Rotation * frame.Rotation * VfxMath3D.Euler(rotation);
            var turned = RoundDegrees(ToEuler(q, rotation));
            if (turned != rotation)
            {
                text = Write(text, emitter, Vfx3DVocabulary.Emitter, "rotation", turned);
                rotation = turned;
            }
        }

        if (delta.Scale != Vector3.One)
        {
            var scale = ShapeScale(e);
            var s = delta.Scale;
            Vector3 scaled;
            if (s.X == s.Y && s.Y == s.Z)
                scaled = scale * s.X;
            else
            {
                var orientation = frame.Rotation * VfxMath3D.Euler(rotation) * VfxMath3D.Euler(ShapeRotation(e));
                scaled = scale;
                for (var i = 0; i < 3; i++)
                {
                    var factor = View3DTransform.Component(s, i);
                    if (factor == 1f) continue;
                    var k = NearestAxis(orientation, View3DControls.Axis(i));
                    scaled = k switch
                    {
                        0 => scaled with { X = scaled.X * factor },
                        1 => scaled with { Y = scaled.Y * factor },
                        _ => scaled with { Z = scaled.Z * factor },
                    };
                }
            }
            scaled = RoundMetres(scaled);
            if (scaled != scale) text = Write(text, emitter, Vfx3DVocabulary.Shape, "scale", scaled);
        }
        return text;
    }

    // The local axis (0 x, 1 y, 2 z) of a frame turned by orientation nearest to a world axis.
    public static int NearestAxis(Quaternion orientation, Vector3 axis)
    {
        var best = 0;
        var bestDot = -1f;
        for (var k = 0; k < 3; k++)
        {
            var local = Vector3.Transform(k == 0 ? Vector3.UnitX : k == 1 ? Vector3.UnitY : Vector3.UnitZ, orientation);
            var dot = MathF.Abs(Vector3.Dot(local, axis));
            if (dot > bestDot) { bestDot = dot; best = k; }
        }
        return best;
    }

    private static string Write(string text, string emitter, string place, string word, Vector3 v) =>
        Vfx3DFields.SetSetting(text, emitter, place, word, new Vfx3DValue { Kind = Vfx3DValueKind.Numbers, Numbers = [v.X, v.Y, v.Z] });

    // ---- rounding (no float noise: 0.3, never 0.30000001; never -0) ----

    public static float RoundMetres(float v) => Clean(MathF.Round(v * 1000f) / 1000f);
    public static float RoundDegrees(float v) => Clean(MathF.Round(v * 10f) / 10f);
    public static Vector3 RoundMetres(Vector3 v) => new(RoundMetres(v.X), RoundMetres(v.Y), RoundMetres(v.Z));
    public static Vector3 RoundDegrees(Vector3 v) => new(RoundDegrees(v.X), RoundDegrees(v.Y), RoundDegrees(v.Z));
    private static float Clean(float v) => v == 0f ? 0f : v;

    // ---- Euler angles (VfxMath3D.Euler's order) ----

    // Degrees x y z with VfxMath3D.Euler(result) == q (up to sign): of the two sets of angles
    // that make q, the one nearest `near`, each angle a whole turn from where it is nearest it
    // (Blender's compatible Euler: a turn past 180 keeps counting). At x = +-90 (gimbal lock)
    // z stays near's and y takes the rest.
    public static Vector3 ToEuler(Quaternion q, Vector3 near)
    {
        double x = q.X, y = q.Y, z = q.Z, w = q.W;
        var length = Math.Sqrt(x * x + y * y + z * z + w * w);
        if (length < 1e-12) return near;
        x /= length; y /= length; z /= length; w /= length;

        // M = Rz(c) Rx(a) Ry(b), column vectors (v' = M v): VfxMath3D.Euler's Qz * Qx * Qy.
        //   M21 = sin a, M20 = -cos a sin b, M22 = cos a cos b, M01 = -sin c cos a, M11 = cos c cos a
        var m00 = 1 - 2 * (y * y + z * z);
        var m01 = 2 * (x * y - w * z);
        var m02 = 2 * (x * z + w * y);
        var m10 = 2 * (x * y + w * z);
        var m11 = 1 - 2 * (x * x + z * z);
        var m12 = 2 * (y * z - w * x);
        var m20 = 2 * (x * z - w * y);
        var m21 = 2 * (y * z + w * x);
        var m22 = 1 - 2 * (x * x + y * y);

        const double Deg = 180.0 / Math.PI;
        var cosA = Math.Sqrt(m20 * m20 + m22 * m22);
        if (cosA > 1e-3)
        {
            var a = Math.Atan2(m21, cosA) * Deg;
            var b = Math.Atan2(-m20, m22) * Deg;
            var c = Math.Atan2(-m01, m11) * Deg;
            var first = Near(a, b, c, near);
            // The other set: a mirrored through 90, b and c half a turn on.
            var second = Near(180 - a, b + 180, c + 180, near);
            return Distance(first, near) <= Distance(second, near) ? first : second;
        }
        {
            // Gimbal lock: Rz(c)^-1 M = Rx(+-90) Ry(b), whose first row is (cos b, 0, sin b).
            var a = (m21 > 0 ? 90.0 : -90.0);
            var c = near.Z / Deg;
            var cc = Math.Cos(c);
            var sc = Math.Sin(c);
            var b = Math.Atan2(cc * m02 + sc * m12, cc * m00 + sc * m10) * Deg;
            return Near(a, b, near.Z, near);
        }
    }

    private static Vector3 Near(double a, double b, double c, Vector3 near) =>
        new((float)Wrap(a, near.X), (float)Wrap(b, near.Y), (float)Wrap(c, near.Z));

    // The angle a whole number of turns on, nearest to near.
    private static double Wrap(double angle, double near) => angle + 360.0 * Math.Round((near - angle) / 360.0);

    private static float Distance(Vector3 a, Vector3 b) => MathF.Abs(a.X - b.X) + MathF.Abs(a.Y - b.Y) + MathF.Abs(a.Z - b.Z);
}
