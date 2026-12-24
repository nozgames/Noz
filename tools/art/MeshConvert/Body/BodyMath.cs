//
//  The small sums body keys are made of (README "Body keys"): turns as yaw, pitch and roll in the
//  body's model axes (x his left, y up, z forward), a turn that carries one frame onto another, a
//  turn's part about one axis, and the curve through a track's keys.
//
//  yaw pitch roll: q = Ry(yaw) * Rx(pitch) * Rz(roll), the roll applied first. Yaw + turns him to
//  his left, pitch + tips the top forward, roll + lowers his right side. Quaternions compose as
//  Hamilton products (a * b: b first, then a), as Vector3.Transform applies them.
//

using System.Numerics;

namespace MeshConvert.Body;

public static class BodyMath
{
    public const float Deg = 180f / MathF.PI;

    public static Quaternion Ypr(float yaw, float pitch, float roll) =>
        Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw / Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch / Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll / Deg));

    public static Quaternion Ypr(Vector3 ypr) => Ypr(ypr.X, ypr.Y, ypr.Z);

    // The yaw, pitch and roll of q; `near` picks, of the two triples that make the same turn, the
    // one closer to it, each angle unwrapped to within 180 degrees of it.
    public static Vector3 ToYpr(Quaternion q, Vector3? near = null)
    {
        var c0 = Vector3.Transform(Vector3.UnitX, q);
        var c1 = Vector3.Transform(Vector3.UnitY, q);
        var c2 = Vector3.Transform(Vector3.UnitZ, q);
        var yaw = MathF.Atan2(c2.X, c2.Z) * Deg;
        var pitch = MathF.Asin(Math.Clamp(-c2.Y, -1f, 1f)) * Deg;
        var roll = MathF.Atan2(c0.Y, c1.Y) * Deg;
        var a = new Vector3(yaw, pitch, roll);
        if (near is not { } n) return a;
        var b = new Vector3(yaw + 180, 180 - pitch, roll + 180);
        a = Unwrap(a, n);
        b = Unwrap(b, n);
        return (a - n).LengthSquared() <= (b - n).LengthSquared() ? a : b;
    }

    private static Vector3 Unwrap(Vector3 v, Vector3 near) => new(Near(v.X, near.X), Near(v.Y, near.Y), Near(v.Z, near.Z));

    public static float Near(float angle, float near)
    {
        while (angle - near > 180) angle -= 360;
        while (angle - near < -180) angle += 360;
        return angle;
    }

    public static float Wrap(float degrees) => Near(degrees, 0);

    // The shortest turn taking direction a onto b.
    public static Quaternion Swing(Vector3 a, Vector3 b)
    {
        a = Vector3.Normalize(a);
        b = Vector3.Normalize(b);
        var d = Vector3.Dot(a, b);
        if (d > 0.999999f) return Quaternion.Identity;
        if (d < -0.999999f)
        {
            var axis = Vector3.Cross(a, Vector3.UnitX);
            if (axis.LengthSquared() < 1e-6f) axis = Vector3.Cross(a, Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        var c = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }

    // The turn that carries direction a0 onto a1 and the side b0 (its part across a0) onto b1's.
    public static Quaternion FromFrames(Vector3 a0, Vector3 b0, Vector3 a1, Vector3 b1)
    {
        a0 = Vector3.Normalize(a0);
        a1 = Vector3.Normalize(a1);
        var q = Swing(a0, a1);
        var moved = Across(Vector3.Transform(b0, q), a1);
        var target = Across(b1, a1);
        if (moved.LengthSquared() < 1e-12f || target.LengthSquared() < 1e-12f) return q;
        moved = Vector3.Normalize(moved);
        target = Vector3.Normalize(target);
        var angle = MathF.Atan2(Vector3.Dot(a1, Vector3.Cross(moved, target)), Vector3.Dot(moved, target));
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(a1, angle) * q);
    }

    // v without its part along the unit axis.
    public static Vector3 Across(Vector3 v, Vector3 axis) => v - axis * Vector3.Dot(v, axis);

    // The signed angle (degrees) of q's turn about the unit axis (the twist of a swing-twist split).
    public static float TwistAbout(Quaternion q, Vector3 axis)
    {
        var p = Vector3.Dot(new Vector3(q.X, q.Y, q.Z), axis);
        return Wrap(2 * MathF.Atan2(p, q.W) * Deg);
    }

    public static float Angle(Quaternion a, Quaternion b)
    {
        var d = MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)));
        return 2 * MathF.Acos(Math.Clamp(d, 0f, 1f)) * Deg;
    }

    // The turn's axis times its angle (degrees).
    public static Vector3 Log(Quaternion q)
    {
        if (q.W < 0) q = Quaternion.Negate(q);
        var v = new Vector3(q.X, q.Y, q.Z);
        var s = v.Length();
        if (s < 1e-9f) return Vector3.Zero;
        return v / s * (2 * MathF.Atan2(s, q.W) * Deg);
    }

    public static Quaternion Part(Quaternion q, float share) => Quaternion.Normalize(Quaternion.Slerp(Quaternion.Identity, q.W < 0 ? Quaternion.Negate(q) : q, share));

    public static Quaternion Rotation(Matrix4x4 m)
    {
        var x = Vector3.Normalize(new Vector3(m.M11, m.M12, m.M13));
        var y = Vector3.Normalize(new Vector3(m.M21, m.M22, m.M23));
        var z = Vector3.Normalize(new Vector3(m.M31, m.M32, m.M33));
        var r = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(r));
    }

    public static Matrix4x4 World(Quaternion q, Vector3 at) => Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(at);

    // A monotone cubic (pchip) through the keys, flat at the ends; `period` > 0: a loop of that many
    // frames (keys at or past it wrap), its tangents taken across the seam.
    public static float Curve(IReadOnlyList<float> xs, IReadOnlyList<float> ys, float x, float period = 0)
    {
        var n = xs.Count;
        if (n == 0) return 0;
        if (n == 1) return ys[0];
        if (period > 0)
        {
            // Keys within one period, shifted copies before and after.
            var px = new List<float>(3 * n);
            var py = new List<float>(3 * n);
            for (var k = -1; k <= 1; k++)
                for (var i = 0; i < n; i++)
                {
                    if (xs[i] >= period - 1e-4f) continue;
                    var at = xs[i] + k * period;
                    if (px.Count > 0 && at <= px[^1] + 1e-4f) continue;
                    px.Add(at);
                    py.Add(ys[i]);
                }
            x %= period;
            if (x < 0) x += period;
            return Pchip(px, py, x, flatEnds: false);
        }
        return Pchip(xs, ys, x, flatEnds: true);
    }

    private static float Pchip(IReadOnlyList<float> xs, IReadOnlyList<float> ys, float x, bool flatEnds)
    {
        var n = xs.Count;
        if (n == 1 || x <= xs[0]) return ys[0];
        if (x >= xs[n - 1]) return ys[n - 1];
        var i = 0;
        while (i < n - 2 && xs[i + 1] <= x) i++;
        float Slope(int k) => (ys[k + 1] - ys[k]) / (xs[k + 1] - xs[k]);
        float Tangent(int k)
        {
            if (k == 0 || k == n - 1) return flatEnds ? 0 : k == 0 ? Slope(0) : Slope(n - 2);
            float a = Slope(k - 1), b = Slope(k);
            if (a * b <= 0) return 0;
            float h0 = xs[k] - xs[k - 1], h1 = xs[k + 1] - xs[k];
            float w1 = 2 * h1 + h0, w2 = h1 + 2 * h0;
            return (w1 + w2) / (w1 / a + w2 / b);
        }
        float h = xs[i + 1] - xs[i], t = (x - xs[i]) / h;
        float m0 = Tangent(i), m1 = Tangent(i + 1);
        float t2 = t * t, t3 = t2 * t;
        return ys[i] * (2 * t3 - 3 * t2 + 1) + m0 * h * (t3 - 2 * t2 + t) + ys[i + 1] * (-2 * t3 + 3 * t2) + m1 * h * (t3 - t2);
    }
}
