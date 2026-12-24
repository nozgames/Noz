//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A stick's reading made into what it asks for. Shape is the one way in: a radial dead zone (the
//  stick's tilt, its distance from the middle, reads 0 within it and 1 from the outer zone out) and a
//  direction that leans to the nearest axis. From there AsKeys is the move and Look the view's turn
//  over a frame's time, so that the same push turns as far a second at any frame rate, the quick
//  turn's rise included. Everything is continuous: nothing jumps at an edge. Pure functions; the
//  numbers are the application's.
//

using System.Numerics;

namespace NoZ;

// How a stick turns the view.
public struct PadTurn
{
    public float Power, Bend;           // the curve on its tilt (PadStick.Curve)
    public float YawDegPerSec;          // at full, sideways
    public float PitchDegPerSec;        // ... up and down
    public float BoostDegPerSec;        // a quick turn round: so much more, held out sideways
    public float BoostFrom;             // ... from this tilt
    public float BoostUntil;            // ... until less than this
    public int BoostDelayMs;            // ... after so long
    public int BoostRampMs;             // ... reached over so long
}

public static class PadStick
{
    // The stick (x right, y down as the engine reads it, -1..1) without its dead zone: where it
    // points, leaning to the nearest axis, as long as its tilt between the two zones (0..1).
    // axialZone: a push that strays no further than this across is straight.
    public static Vector2 Shape(Vector2 stick, float deadZone, float outerZone, float axialZone)
    {
        var tilt = stick.Length();
        if (tilt <= deadZone || tilt < 1e-6f) return Vector2.Zero;
        var t = Math.Clamp((tilt - deadZone) / MathF.Max(1e-4f, outerZone - deadZone), 0f, 1f);

        // Straight within the axial zone, from there on by how far beyond it (no step). It stays
        // inside the dead zone's own circle, so that the two are never both nothing outside it.
        var straight = MathF.Min(axialZone, 0.7f * deadZone);
        var way = new Vector2(Beyond(stick.X, straight), Beyond(stick.Y, straight));
        var length = way.Length();
        return length < 1e-6f ? Vector2.Zero : way * (t / length);
    }

    private static float Beyond(float v, float zone) =>
        MathF.Abs(v) <= zone ? 0f : v - MathF.CopySign(zone, v);

    // Of a tilt t: t to the power, bent into an S on its side by bend (quick off the middle and at the
    // edge, slow between). Always 0 at 0 and 1 at 1, never falling while bend < 1.
    public static float Curve(float t, float power, float bend)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        var p = MathF.Pow(t, MathF.Max(0.1f, power));
        return p + bend * MathF.Sin(MathF.Tau * p) / MathF.Tau;
    }

    // A shaped stick as two pairs of keys would say it, where a diagonal is both at full: full tilt any
    // way is full on the bigger axis, less tilt a share of it.
    public static Vector2 AsKeys(Vector2 shaped, float full)
    {
        var t = shaped.Length();
        if (t < 1e-6f) return Vector2.Zero;
        return shaped * (full * t / MathF.Max(MathF.Abs(shaped.X), MathF.Abs(shaped.Y)));
    }

    // The view's turn over the last dt seconds, degrees (x > 0 turns left, y > 0 looks up): shaped,
    // through the curve, at turn's speeds times the player's sensitivities (across, up and down). held:
    // how long the stick has been held out sideways (seconds, kept by the caller), which adds the quick
    // turn's extra.
    public static Vector2 Look(Vector2 shaped, in PadTurn turn, Vector2 sensitivity, bool invertY, float dt, ref float held)
    {
        var t = shaped.Length();
        if (t < 1e-6f)
        {
            held = 0f;
            return Vector2.Zero;
        }
        var v = shaped * (Curve(t, turn.Power, turn.Bend) / t);
        var yaw = v.X * turn.YawDegPerSec * dt;
        var pitch = v.Y * turn.PitchDegPerSec * dt;

        if (turn.BoostDegPerSec > 0f && MathF.Abs(shaped.X) >= (held > 0f ? turn.BoostUntil : turn.BoostFrom))
        {
            var from = held;
            held += dt;
            yaw += MathF.Sign(shaped.X) * turn.BoostDegPerSec * (Risen(held, turn) - Risen(from, turn));
        }
        else
            held = 0f;

        return new Vector2(-yaw * sensitivity.X, -pitch * sensitivity.Y * (invertY ? -1f : 1f));
    }

    // The quick turn's rise (0 until its delay, up to 1 over its ramp) summed from the start to held:
    // a frame's part is the difference between its two ends, however long the frame.
    private static float Risen(float held, in PadTurn turn)
    {
        var t = held - turn.BoostDelayMs * 0.001f;
        if (t <= 0f) return 0f;
        var ramp = turn.BoostRampMs * 0.001f;
        return t < ramp ? 0.5f * t * t / ramp : t - 0.5f * ramp;
    }
}
