//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What is felt in the hands: the application says what happened (Play), once, by a number of its own
//  for each kind of thing, and every frame the motors are told how strong the strongest of what still
//  runs is. Each ends by itself; Stop ends all of it at once, for when it is not play (a menu, the
//  window without the focus, the keys in use). Behind it the platform stops the motors when no frame has
//  told them anything for a while, and when the program ends. Allocates nothing.
//

namespace NoZ;

// One thing felt: the slow heavy motor (Low) and the quick light one (High), 0..1, at full for
// HoldMs, then falling to nothing at Ms; Pulses of it (none given: one), GapMs apart. A motor needs
// about 50 ms to be felt at all.
public struct Rumble
{
    public float Low, High;
    public int HoldMs, Ms;
    public int Pulses, GapMs;

    public readonly int TotalMs
    {
        get
        {
            var pulses = Math.Max(1, Pulses);
            return pulses * Ms + (pulses - 1) * GapMs;
        }
    }

    // How much of it there is so long after it began, 0..1.
    public readonly float LevelAt(int elapsedMs)
    {
        if (elapsedMs < 0 || elapsedMs >= TotalMs) return 0f;
        var t = elapsedMs % (Ms + GapMs);
        if (t >= Ms) return 0f;
        return t <= HoldMs ? 1f : 1f - (t - HoldMs) / (float)(Ms - HoldMs);
    }

    // From a (share 0) to b (1) in strength and length, with a's pulses.
    public static Rumble Between(in Rumble a, in Rumble b, float share)
    {
        var r = a;
        r.Low = float.Lerp(a.Low, b.Low, share);
        r.High = float.Lerp(a.High, b.High, share);
        r.HoldMs = (int)float.Lerp(a.HoldMs, b.HoldMs, share);
        r.Ms = (int)float.Lerp(a.Ms, b.Ms, share);
        return r;
    }
}

public static class PadRumble
{
    public const int MaxKinds = 32;
    private const int Never = int.MinValue;

    private struct Slot
    {
        public Rumble What;
        public float Strength;
        public int Started;
        public int Played;
    }

    private static readonly Slot[] _slots = Empty();

    // What the motors were told last.
    public static float Low { get; private set; }
    public static float High { get; private set; }

    public static int Played { get; private set; }      // diagnostics, since the start
    public static int PlayedOf(int kind) => _slots[kind].Played;

    private static Slot[] Empty()
    {
        var slots = new Slot[MaxKinds];
        foreach (ref var slot in slots.AsSpan()) slot.Started = Never;
        return slots;
    }

    // The same kind again starts it over.
    public static void Play(int kind, in Rumble what, int nowMs, float strength = 1f)
    {
        ref var slot = ref _slots[kind];
        slot.What = what;
        slot.Strength = strength;
        slot.Started = nowMs;
        slot.Played++;
        Played++;
    }

    public static void Stop()
    {
        for (var i = 0; i < MaxKinds; i++) Stop(i);
    }

    public static void Stop(int kind) => _slots[kind].Started = Never;

    public static bool Runs(int kind, int nowMs)
    {
        ref readonly var slot = ref _slots[kind];
        return slot.Started != Never && nowMs - slot.Started < slot.What.TotalMs;
    }

    // Once a frame, always: the motors are told 0 as well. strength: the player's setting.
    public static void Update(int nowMs, float strength = 1f)
    {
        Low = High = 0f;
        foreach (ref var slot in _slots.AsSpan())
        {
            if (slot.Started == Never) continue;
            var elapsed = nowMs - slot.Started;
            if (elapsed < 0 || elapsed >= slot.What.TotalMs)
            {
                slot.Started = Never;
                continue;
            }
            var level = slot.What.LevelAt(elapsed) * slot.Strength * strength;
            Low = MathF.Max(Low, slot.What.Low * level);
            High = MathF.Max(High, slot.What.High * level);
        }
        Input.SetGamepadRumble(Low, High);
    }
}
