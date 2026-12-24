//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One controller's state as XInput reports it (buttons as XInput's mask, sticks as signed 16-bit
//  with Y up positive, triggers 0..255), and how a change of it becomes the engine's gamepad
//  events: the Windows platform reads XInput into a report, VirtualGamepad (a test's or an agent's
//  pad) builds one by hand, and both go through Diff, so the game sees the same events either way.
//  Sticks come out -1..1 with Y down positive, triggers 0..1. GamepadPick says which of several
//  plugged in is the one in use.
//

using NoZ.Platform;

namespace NoZ;

// Whose buttons a pad has, for the pictures of them.
public enum GamepadKind : byte
{
    Xbox,
    PlayStation,
    Plain,          // some other pad: its buttons by where they are
}

public struct GamepadReport
{
    public ushort Buttons;
    public short ThumbLX, ThumbLY, ThumbRX, ThumbRY;
    public byte LeftTrigger, RightTrigger;

    public const ushort DpadUp = 0x0001, DpadDown = 0x0002, DpadLeft = 0x0004, DpadRight = 0x0008;
    public const ushort Start = 0x0010, Back = 0x0020, LeftThumb = 0x0040, RightThumb = 0x0080;
    public const ushort LeftShoulder = 0x0100, RightShoulder = 0x0200;
    public const ushort A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    // A stick's -1..1 (Y up positive, as XInput has it) as the report's units.
    public static short StickUnits(float v) => (short)Math.Clamp(MathF.Round(v * 32767f), -32767f, 32767f);
    public static byte TriggerUnits(float v) => (byte)Math.Clamp(MathF.Round(v * 255f), 0f, 255f);
}

public static class GamepadEvents
{
    public const int MaxEvents = 20;        // 14 buttons and 6 axes

    private static readonly ushort[] ButtonMasks =
    [
        GamepadReport.A, GamepadReport.B, GamepadReport.X, GamepadReport.Y,
        GamepadReport.Back, GamepadReport.Start, GamepadReport.LeftThumb, GamepadReport.RightThumb,
        GamepadReport.LeftShoulder, GamepadReport.RightShoulder,
        GamepadReport.DpadUp, GamepadReport.DpadDown, GamepadReport.DpadLeft, GamepadReport.DpadRight,
    ];

    private static readonly InputCode[] ButtonCodes =
    [
        InputCode.GamepadA, InputCode.GamepadB, InputCode.GamepadX, InputCode.GamepadY,
        InputCode.GamepadBack, InputCode.GamepadStart, InputCode.GamepadLeftStickButton, InputCode.GamepadRightStickButton,
        InputCode.GamepadLeftShoulder, InputCode.GamepadRightShoulder,
        InputCode.GamepadDpadUp, InputCode.GamepadDpadDown, InputCode.GamepadDpadLeft, InputCode.GamepadDpadRight,
    ];

    private static readonly InputCode[] AxisCodes =
    [
        InputCode.GamepadLeftStickX, InputCode.GamepadLeftStickY,
        InputCode.GamepadRightStickX, InputCode.GamepadRightStickY,
        InputCode.GamepadLeftTrigger, InputCode.GamepadRightTrigger,
    ];

    // The events that take a controller from what was last said (lastButtons, lastAxes: six
    // floats, updated here) to the report; their count. events needs MaxEvents.
    public static int Diff(ref ushort lastButtons, Span<float> lastAxes, in GamepadReport now, Span<PlatformEvent> events)
    {
        var n = 0;
        var changed = (ushort)(now.Buttons ^ lastButtons);
        if (changed != 0)
        {
            for (var i = 0; i < ButtonMasks.Length; i++)
            {
                var mask = ButtonMasks[i];
                if ((changed & mask) == 0) continue;
                events[n++] = (now.Buttons & mask) != 0 ? PlatformEvent.GamepadDown(ButtonCodes[i]) : PlatformEvent.GamepadUp(ButtonCodes[i]);
            }
            lastButtons = now.Buttons;
        }

        Axis(lastAxes, 0, Stick(now.ThumbLX), events, ref n);
        Axis(lastAxes, 1, -Stick(now.ThumbLY), events, ref n);
        Axis(lastAxes, 2, Stick(now.ThumbRX), events, ref n);
        Axis(lastAxes, 3, -Stick(now.ThumbRY), events, ref n);
        Axis(lastAxes, 4, now.LeftTrigger / 255f, events, ref n);
        Axis(lastAxes, 5, now.RightTrigger / 255f, events, ref n);
        return n;
    }

    private static float Stick(short value) => Math.Max(value / 32767f, -1f);

    private static void Axis(Span<float> last, int index, float value, Span<PlatformEvent> events, ref int n)
    {
        if (last[index] == value) return;
        last[index] = value;
        events[n++] = PlatformEvent.GamepadAxisMove(AxisCodes[index], value);
    }
}

// A controller fed by hand (an agent's `pad` command, a test): its reports go through
// GamepadEvents.Diff into Input.ProcessEvent each frame (Pump), as the platform's XInput reports
// go through it into the event queue. Plugged in by the first Set; Unplug says it is gone, as a
// controller pulled out does.
public static class VirtualGamepad
{
    private static GamepadReport _report;
    private static ushort _lastButtons;
    private static readonly float[] _lastAxes = new float[6];
    private static readonly PlatformEvent[] _events = new PlatformEvent[GamepadEvents.MaxEvents];
    private static bool _connected, _sayConnected, _sayDisconnected;

    public static GamepadKind Kind { get; set; }
    // What its motors were last told (0..1, the slow heavy one and the quick light one).
    public static float RumbleLow { get; private set; }
    public static float RumbleHigh { get; private set; }
    public static void Rumble(float low, float high) => (RumbleLow, RumbleHigh) = (low, high);

    public static bool Connected => _connected;
    public static GamepadReport Report => _report;

    public static void Set(in GamepadReport report)
    {
        if (!_connected) { _connected = true; _sayConnected = true; }
        _report = report;
    }

    public static void Unplug()
    {
        if (!_connected) return;
        _connected = false;
        _sayDisconnected = true;
        _report = default;
        Rumble(0f, 0f);
    }

    // Once a frame, before the game reads Input.
    public static void Pump()
    {
        if (_sayConnected)
        {
            _sayConnected = false;
            Input.ProcessEvent(PlatformEvent.GamepadConnect(true));
        }
        var n = GamepadEvents.Diff(ref _lastButtons, _lastAxes, _report, _events);
        for (var i = 0; i < n; i++)
            Input.ProcessEvent(_events[i]);
        if (_sayDisconnected)
        {
            _sayDisconnected = false;
            Input.ProcessEvent(PlatformEvent.GamepadConnect(false));
        }
    }
}

// Which of the pads plugged in is the one in use. The first one there, until another is used: a
// button pressed on it, or a stick or trigger pushed well away from where it has been resting, so
// a worn stick that never comes back to the middle takes nothing over. A pad being played keeps its
// place: another has it only once the one in use has been let go of for QuietSeconds, or has not
// changed at all for StuckSeconds (one lying face down with a button pressed). Allocates nothing.
public sealed class GamepadPick(int pads)
{
    public const float QuietSeconds = 0.3f;
    public const float StuckSeconds = 3f;
    private const float PushedFrom = 0.5f;      // a stick this far beyond its rest is pushed on purpose
    private const float HeldFrom = 0.2f;        // ... and beyond this it is not let go of
    private const float ChangeFrom = 0.05f;
    private const int Axes = 6;

    private readonly bool[] _there = new bool[pads];
    private readonly ushort[] _buttons = new ushort[pads];
    private readonly float[] _rest = new float[pads * Axes];
    private readonly float[] _last = new float[pads * Axes];
    private float _quiet, _still;

    public int Current { get; private set; } = -1;

    public int Update(ReadOnlySpan<GamepadReport> reports, ReadOnlySpan<bool> there, float seconds)
    {
        var wants = -1;
        _quiet += seconds;
        _still += seconds;
        for (var i = 0; i < _there.Length; i++)
        {
            if (!there[i])
            {
                _there[i] = false;
                continue;
            }
            var look = Look(i, reports[i], isNew: !_there[i]);
            _there[i] = true;
            if (i == Current)
            {
                if (look.Held) _quiet = 0f;
                if (look.Changed) _still = 0f;
            }
            else if (look.Used && wants < 0)
                wants = i;
        }

        if (Current >= 0 && !there[Current]) Current = -1;
        if (Current < 0)
        {
            for (var i = 0; i < _there.Length && wants < 0; i++)
                if (there[i]) wants = i;
            Take(wants);
        }
        else if (wants >= 0 && (_quiet >= QuietSeconds || _still >= StuckSeconds))
            Take(wants);
        return Current;
    }

    private void Take(int pad)
    {
        Current = pad;
        _quiet = _still = 0f;
    }

    private (bool Used, bool Held, bool Changed) Look(int pad, in GamepadReport r, bool isNew)
    {
        Span<float> now = [r.ThumbLX / 32767f, r.ThumbLY / 32767f, r.ThumbRX / 32767f, r.ThumbRY / 32767f, r.LeftTrigger / 255f, r.RightTrigger / 255f];
        var rest = _rest.AsSpan(pad * Axes, Axes);
        var last = _last.AsSpan(pad * Axes, Axes);
        var used = !isNew && (r.Buttons & ~_buttons[pad]) != 0;
        var held = r.Buttons != 0;
        var changed = isNew || r.Buttons != _buttons[pad];
        for (var i = 0; i < Axes; i++)
        {
            // Its rest is the nearest to the middle it has been.
            if (isNew || MathF.Abs(now[i]) < MathF.Abs(rest[i])) rest[i] = now[i];
            var off = MathF.Abs(now[i] - rest[i]);
            used |= off > PushedFrom;
            held |= off > HeldFrom;
            if (!isNew && MathF.Abs(now[i] - last[i]) < ChangeFrom) continue;
            changed = true;
            last[i] = now[i];
        }
        _buttons[pad] = r.Buttons;
        return (used, held, changed);
    }
}
