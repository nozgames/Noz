//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The performer's cues (docs/LiveCapture.md "The desk steps"): he stands 2.5 to 3 m from the
//  desk, so Calibrate and Record start after a countdown, a take may have a length that stops it,
//  and the viewport shows what is happening in large type. A clock in, the cues out: the editor
//  passes the receiver's clock (seconds) and does what comes due; nothing here touches the stream.
//
//    countdown   Calibrate (default 5 s) or Record (default 3 s) after `seconds`; one at a time
//                (a new one replaces the pending one); Cancel drops it; 0 = due at once
//    take        a recording started with a length (seconds, 0 = until Stop) comes due to stop
//                when it has run that long
//    overlay     the countdown's number (and what comes at zero), CALIBRATED for a second after,
//                REC with the seconds recorded (and the length), and a line when the stream has
//                stalled (no frame for over a second, or none yet); nothing while live is off
//

using System.Globalization;

namespace NoZ.Editor.Graphics3D;

public enum LiveCue { None, Calibrate, Record }

// Big: the countdown or CALIBRATED (the middle of the view); Line: under it; Rec: REC and its
// seconds (the top); Stall: the stream stalled (under REC).
public readonly record struct LiveOverlay(string? Big, string? Line, string? Rec, string? Stall)
{
    public bool IsEmpty => Big == null && Rec == null && Stall == null;
}

public sealed class LiveCues
{
    public const float CalibrateDefault = 5f;
    public const float RecordDefault = 3f;
    public const float CalibratedShown = 1f;
    public const float StallAfter = 1f;

    public LiveCue Pending { get; private set; }
    public double DueAt { get; private set; }
    // The pending Record's take name and length (seconds, 0 = until Stop).
    public string? PendingName { get; private set; }
    public float PendingLength { get; private set; }

    public bool Recording { get; private set; }
    public double RecordStartedAt { get; private set; }
    public float RecordLength { get; private set; }
    public double CalibratedAt { get; private set; } = double.NegativeInfinity;
    // Whole seconds left on the countdown last time Tick saw it (a tick sound a second).
    private int _lastWhole = -1;

    public void Begin(LiveCue cue, float seconds, double now, string? name = null, float length = 0f)
    {
        Pending = cue;
        DueAt = now + MathF.Max(0f, seconds);
        PendingName = name;
        PendingLength = MathF.Max(0f, length);
        _lastWhole = -1;
    }

    public void Cancel()
    {
        Pending = LiveCue.None;
        PendingName = null;
        PendingLength = 0f;
        _lastWhole = -1;
    }

    // Seconds left on the countdown (0 when none).
    public float Remaining(double now) => Pending == LiveCue.None ? 0f : (float)Math.Max(0.0, DueAt - now);

    // The countdown come to zero: its cue, once (the caller does it), else None. `tick` is true on
    // the frame the countdown crosses a whole second (3, 2, 1), for a sound.
    public LiveCue Due(double now, out bool tick)
    {
        tick = false;
        if (Pending == LiveCue.None) return LiveCue.None;
        if (now < DueAt)
        {
            var whole = (int)Math.Ceiling(DueAt - now);
            tick = _lastWhole > 0 && whole < _lastWhole;
            _lastWhole = whole;
            return LiveCue.None;
        }
        var cue = Pending;
        Pending = LiveCue.None;
        _lastWhole = -1;
        return cue;
    }

    public void Started(double now, float length)
    {
        Recording = true;
        RecordStartedAt = now;
        RecordLength = MathF.Max(0f, length);
    }

    public void Stopped() => Recording = false;

    public void Calibrated(double now) => CalibratedAt = now;

    public double Elapsed(double now) => Recording ? Math.Max(0.0, now - RecordStartedAt) : 0.0;

    // A take with a length that has run it.
    public bool StopDue(double now) => Recording && RecordLength > 0f && now - RecordStartedAt >= RecordLength;

    // What the viewport shows (frameAge: seconds since the stream's last frame, infinite when none).
    public LiveOverlay Overlay(double now, bool live, double frameAge)
    {
        if (!live) return default;
        string? big = null, line = null;
        if (Pending != LiveCue.None)
        {
            big = ((int)Math.Ceiling(Math.Max(0.0, DueAt - now))).ToString(CultureInfo.InvariantCulture);
            line = Pending == LiveCue.Calibrate ? "T-POSE: CALIBRATE AT ZERO"
                : PendingLength > 0f ? string.Create(CultureInfo.InvariantCulture, $"RECORD {PendingLength:0.#} S AT ZERO") : "RECORD AT ZERO";
        }
        else if (now - CalibratedAt < CalibratedShown)
            big = "CALIBRATED";
        string? rec = null;
        if (Recording)
        {
            var elapsed = Elapsed(now);
            rec = RecordLength > 0f
                ? string.Create(CultureInfo.InvariantCulture, $"REC {elapsed:0.0} / {RecordLength:0.#}")
                : string.Create(CultureInfo.InvariantCulture, $"REC {elapsed:0.0}");
        }
        string? stall = null;
        if (double.IsPositiveInfinity(frameAge)) stall = "NO TRACKER YET";
        else if (frameAge > StallAfter) stall = string.Create(CultureInfo.InvariantCulture, $"NO FRAMES FOR {frameAge:0} S");
        return new LiveOverlay(big, line, rec, stall);
    }
}
