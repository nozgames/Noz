//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The dead zones and the edge fitted to the pad in hand: with the sticks let go it sees how far
//  from the middle they rest, then, rolled round the edge, how far out they come in the worst of eight
//  directions. A stick that wasn't let go or didn't go all the way round gives nothing. The
//  application says in its own words what State asks of the player, and takes the three zones
//  (PadStick.Shape's) when Update says they are there. Allocates nothing.
//

using System.Numerics;

namespace NoZ;

public enum PadFitState : byte
{
    Off,
    LetGo,          // asks: let go of both sticks
    Roll,           // asks: roll both round the edge, slowly
    Fitted,         // over: the zones are there
    Held,           // over, nothing found: a stick was held, or rests too far out
    NotRound,       // over, nothing found: not all the way round
}

// What the application's settings allow.
public struct PadFitLimits
{
    public float MinDeadZone, MaxDeadZone, MinOuterZone, MaxOuterZone;
}

public static class PadFit
{
    private const int Ways = 8;
    private const float SettleSeconds = 1f;         // the thumbs come off first
    private const float RestSeconds = 1.5f;
    private const float LeastRollSeconds = 4f;      // round once, and a moment more for the furthest of each way
    private const float RollSeconds = 15f;          // at the longest
    private const float RestMargin = 0.03f;
    private const float MoveMargin = 0.05f;         // the move stick a little more: it stands still more often than it must be fine
    private const float EdgeMargin = 0.03f;
    private const float Pushed = 0.5f;              // this far out it counts as out that way

    private static float _seconds;
    private static float _restMove, _restLook;
    private static readonly float[] _out = new float[2 * Ways];

    public static PadFitState State { get; private set; }
    public static bool Running => State is PadFitState.LetGo or PadFitState.Roll;

    public static float MoveDeadZone { get; private set; }
    public static float LookDeadZone { get; private set; }
    public static float OuterZone { get; private set; }

    public static void Start()
    {
        State = PadFitState.LetGo;
        _seconds = 0f;
        _restMove = _restLook = 0f;
        Array.Clear(_out);
    }

    public static void Cancel() => State = PadFitState.Off;

    // Each frame while Running: the sticks as they are read, nothing taken off. True once: fitted.
    public static bool Update(bool there, Vector2 move, Vector2 look, float dt, in PadFitLimits limits)
    {
        if (!Running) return false;
        if (!there)
        {
            Cancel();
            return false;
        }
        _seconds += dt;
        if (State == PadFitState.LetGo)
        {
            if (_seconds < SettleSeconds) return false;
            _restMove = MathF.Max(_restMove, move.Length());
            _restLook = MathF.Max(_restLook, look.Length());
            if (_seconds < SettleSeconds + RestSeconds) return false;
            State = MathF.Max(_restMove, _restLook) + MoveMargin > limits.MaxDeadZone ? PadFitState.Held : PadFitState.Roll;
            _seconds = 0f;
            return false;
        }

        Reach(move, _out.AsSpan(0, Ways));
        Reach(look, _out.AsSpan(Ways, Ways));
        var least = 1f;
        foreach (var o in _out) least = MathF.Min(least, o);
        if (least >= Pushed && _seconds >= LeastRollSeconds)
        {
            LookDeadZone = Whole(_restLook + RestMargin, limits.MinDeadZone, limits.MaxDeadZone);
            MoveDeadZone = Whole(_restMove + MoveMargin, limits.MinDeadZone, limits.MaxDeadZone);
            OuterZone = Whole(least - EdgeMargin, limits.MinOuterZone, limits.MaxOuterZone);
            State = PadFitState.Fitted;
            return true;
        }
        if (_seconds >= RollSeconds) State = PadFitState.NotRound;
        return false;
    }

    private static float Whole(float v, float min, float max) => Math.Clamp(MathF.Round(v * 100f) / 100f, min, max);

    private static void Reach(Vector2 stick, Span<float> ways)
    {
        var tilt = MathF.Min(1f, stick.Length());
        if (tilt < 0.3f) return;
        var way = (int)MathF.Round(MathF.Atan2(stick.Y, stick.X) / MathF.Tau * Ways) & (Ways - 1);
        ways[way] = MathF.Max(ways[way], tilt);
    }
}
