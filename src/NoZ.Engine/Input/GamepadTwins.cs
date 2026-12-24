//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  One pad there twice: a program that hands a PlayStation pad on as an Xbox one (Steam, DS4Windows)
//  leaves the pad itself to be seen beside its copy. A pair is one pad when each press of the
//  one comes with a press of the other, Sure times running; and is two again when as many come
//  alone. Which button is not asked: the program may have given it another. Allocates nothing.
//

namespace NoZ;

public sealed class GamepadTwins(int copies, int pads)
{
    public const float Together = 0.1f;     // seconds between the two at most
    public const int Sure = 3;
    private const byte Pulled = 128;        // a trigger from here on is a press

    private struct Pair
    {
        public bool Same;
        public int Agreed, Alone;           // running
        public int First;                   // 1 the copy pressed and the pad not yet, 2 the other way, 0 neither
        public float Age;
    }

    private readonly Pair[] _pairs = new Pair[copies * pads];
    private readonly uint[] _held = new uint[copies + pads];

    // reports and there: the copies (XInput's), then the pads themselves.
    public void Update(ReadOnlySpan<GamepadReport> reports, ReadOnlySpan<bool> there, float seconds)
    {
        Span<bool> pressed = stackalloc bool[copies + pads];
        for (var i = 0; i < pressed.Length; i++)
        {
            var held = there[i] ? Held(reports[i]) : 0u;
            pressed[i] = (held & ~_held[i]) != 0;
            _held[i] = held;
        }
        for (var c = 0; c < copies; c++)
            for (var p = 0; p < pads; p++)
            {
                ref var pair = ref _pairs[c * pads + p];
                if (there[c] && there[copies + p]) Look(ref pair, pressed[c], pressed[copies + p], seconds);
                else pair = default;
            }
    }

    private static void Look(ref Pair pair, bool copy, bool pad, float seconds)
    {
        pair.Age += seconds;
        if (pair.First != 0 && pair.Age > Together) Say(ref pair, false);
        if (copy && pad || copy && pair.First == 2 || pad && pair.First == 1)
            Say(ref pair, true);
        else if (copy || pad)
        {
            if (pair.First != 0) Say(ref pair, false);
            pair.First = copy ? 1 : 2;
            pair.Age = 0f;
        }
    }

    private static void Say(ref Pair pair, bool together)
    {
        pair.First = 0;
        pair.Agreed = together ? pair.Agreed + 1 : 0;
        pair.Alone = together ? 0 : pair.Alone + 1;
        if (pair.Agreed >= Sure) pair.Same = true;
        if (pair.Alone >= Sure) pair.Same = false;
    }

    private static uint Held(in GamepadReport r) =>
        r.Buttons | (r.LeftTrigger >= Pulled ? 1u << 16 : 0u) | (r.RightTrigger >= Pulled ? 1u << 17 : 0u);

    public bool HasCopy(int pad)
    {
        for (var c = 0; c < copies; c++)
            if (_pairs[c * pads + pad].Same) return true;
        return false;
    }

    public bool IsCopy(int copy)
    {
        for (var p = 0; p < pads; p++)
            if (_pairs[copy * pads + p].Same) return true;
        return false;
    }
}
