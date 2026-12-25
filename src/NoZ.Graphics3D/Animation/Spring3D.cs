//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Critically damped springs and inertialization, solved exactly for any time step: the same way at 30
//  and at 240 frames a second, whatever the steps are.
//
//  Spring3D.To        a value drawn to a goal (no overshoot from rest, its speed continuous).
//  Spring3D.Away      the same with the goal at nothing: what is left of a difference.
//  Rate         what a spring needs to be 95% there after a time.
//
//  Inertia: a motion that is switched to another takes the new one at once, and the difference to where
//  the old one was going, and its speed, dies away over it (inertialization; Bollo 2018, Holden 2023). No
//  second pose is kept or played on. A switch in the middle of the last one's difference is no special
//  case: what is measured is what was shown.
//
//      TurnInertia i;                              per joint, plain data
//      if (switched) i.Switch(target, targetSpeed, dt);
//      shown = i.Step(target, rate, dt);           every frame
//
//  Turns are rotation vectors (axis x angle, radians) in the space the rotation is in (its parent's).
//

using System.Numerics;

namespace NoZ;

public static class Spring3D
{
    // (1 + x) e^-x = 0.05 at x = 4.744.
    public static float Rate(float settleTime) => 4.744f / MathF.Max(settleTime, 1e-4f);

    public static void To(ref float value, ref float speed, float goal, float rate, float dt)
    {
        var off = value - goal;
        Away(ref off, ref speed, rate, dt);
        value = goal + off;
    }

    public static void To(ref Vector2 value, ref Vector2 speed, Vector2 goal, float rate, float dt)
    {
        var e = MathF.Exp(-rate * dt);
        var off = value - goal;
        var j = speed + off * rate;
        value = goal + (off + j * dt) * e;
        speed = (speed - j * (rate * dt)) * e;
    }

    public static void To(ref Vector3 value, ref Vector3 speed, Vector3 goal, float rate, float dt)
    {
        var off = value - goal;
        Away(ref off, ref speed, rate, dt);
        value = goal + off;
    }

    public static void Away(ref float off, ref float speed, float rate, float dt)
    {
        var e = MathF.Exp(-rate * dt);
        var j = speed + off * rate;
        off = (off + j * dt) * e;
        speed = (speed - j * (rate * dt)) * e;
    }

    public static void Away(ref Vector3 off, ref Vector3 speed, float rate, float dt)
    {
        var e = MathF.Exp(-rate * dt);
        var j = speed + off * rate;
        off = (off + j * dt) * e;
        speed = (speed - j * (rate * dt)) * e;
    }

    // The turn as axis x angle, the short way round (up to pi).
    public static Vector3 Log(Quaternion q)
    {
        if (q.W < 0f) q = -q;
        var v = new Vector3(q.X, q.Y, q.Z);
        var sin = v.Length();
        if (sin < 1e-6f) return v * 2f;
        return v * (2f * MathF.Atan2(sin, q.W) / sin);
    }

    public static Quaternion Exp(Vector3 turn)
    {
        var angle = turn.Length();
        if (angle < 1e-6f) return Quaternion.Normalize(new Quaternion(turn * 0.5f, 1f));
        var (sin, cos) = MathF.SinCos(angle * 0.5f);
        return new Quaternion(turn * (sin / angle), cos);
    }

    // The turn that takes from onto to, in the space both are in.
    public static Vector3 Between(in Quaternion from, in Quaternion to) => Log(to * Quaternion.Conjugate(from));

    public static Vector3 Limit(Vector3 v, float most)
    {
        var l = v.LengthSquared();
        return l > most * most ? v * (most / MathF.Sqrt(l)) : v;
    }
}

public struct TurnInertia
{
    public const float MostSpeed = 25f;     // rad/s taken over from the old motion: a cut pose is not a speed
    private const float FarRound = 2.2f;    // rad
    private const float Gone = 1e-4f;

    public Quaternion Shown;                // last frame's
    private Quaternion _before;             // the one's before
    private float _dt;                      // s between them
    public Vector3 Off, OffSpeed;           // what is left of the switches
    private bool _switched;

    // Of what is shown, rad/s. Only a switch asks for it: it is worked out then, not every frame.
    public readonly Vector3 Speed => _dt > 0f ? Spring3D.Between(_before, Shown) / _dt : Vector3.Zero;

    public void Reset(in Quaternion target)
    {
        this = default;
        Shown = target;
    }

    // Before Step in the frame another motion takes over: target is its pose now, targetSpeed its own speed.
    public void Switch(in Quaternion target, Vector3 targetSpeed, float dt)
    {
        var speed = Spring3D.Limit(Speed, MostSpeed);
        var going = Spring3D.Exp(speed * dt) * Shown;
        var off = Spring3D.Between(target, going);
        // Nearly half round from it either way is as far: it goes on the way round it was going.
        if (off.LengthSquared() > FarRound * FarRound && Off.LengthSquared() > FarRound * FarRound && Vector3.Dot(off, Off) < 0f) off *= 1f - 2f * MathF.PI / off.Length();
        Off = off;
        OffSpeed = Spring3D.Limit(speed - targetSpeed, MostSpeed);
        _switched = true;
    }

    public Quaternion Step(in Quaternion target, float rate, float dt)
    {
        var shown = target;
        if (_switched)
            _switched = false;
        else if (Off != Vector3.Zero || OffSpeed != Vector3.Zero)
        {
            Spring3D.Away(ref Off, ref OffSpeed, rate, dt);
            if (Off.LengthSquared() < Gone * Gone && OffSpeed.LengthSquared() < Gone)
                Off = OffSpeed = Vector3.Zero;
        }
        if (Off != Vector3.Zero)
            shown = Quaternion.Normalize(Spring3D.Exp(Off) * target);
        // No time has passed: the speed stays what it was.
        (_before, _dt) = dt > 0f ? (Shown, dt) : (_before * Quaternion.Conjugate(Shown) * shown, _dt);
        Shown = shown;
        return shown;
    }
}

public struct PlaceInertia
{
    public const float MostSpeed = 12f;     // m/s

    public Vector3 Shown, Speed, Off, OffSpeed;
    private bool _switched;

    public void Reset(Vector3 target)
    {
        this = default;
        Shown = target;
    }

    public void Switch(Vector3 target, Vector3 targetSpeed, float dt)
    {
        var speed = Spring3D.Limit(Speed, MostSpeed);
        Off = Shown + speed * dt - target;
        OffSpeed = Spring3D.Limit(speed - targetSpeed, MostSpeed);
        _switched = true;
    }

    public Vector3 Step(Vector3 target, float rate, float dt)
    {
        if (_switched)
            _switched = false;
        else
            Spring3D.Away(ref Off, ref OffSpeed, rate, dt);
        var shown = target + Off;
        if (dt > 0f)
            Speed = (shown - Shown) / dt;
        Shown = shown;
        return shown;
    }
}
