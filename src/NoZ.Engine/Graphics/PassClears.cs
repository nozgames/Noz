//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which of a frame's render texture passes clear their target as it is replayed (Graphics.Replay). A
//  target may have several: each that asked for a clear gets it when it begins, and a resumed one
//  (Graphics.ResumePass) draws over what the ones before it left.
//

namespace NoZ;

// drawn: as long as passes, whatever is in it.
internal ref struct PassClears
{
    private readonly ReadOnlySpan<(nuint Handle, Color ClearColor, bool Load)> _passes;
    private readonly Span<bool> _drawn;

    public PassClears(ReadOnlySpan<(nuint Handle, Color ClearColor, bool Load)> passes, Span<bool> drawn)
    {
        _passes = passes;
        _drawn = drawn;
        drawn.Clear();
    }

    // The pass with this number (from 1) begins: whether it clears its target, and to what. A resumed one
    // clears it if the pass before it that should have drew nothing (Graphics.SuspendPass before its first
    // draw), or the target would keep the last frame. A number of no pass here is one that was
    // open across a flush: its target was cleared before it.
    public bool Begin(nuint target, int number, out Color clear)
    {
        clear = default;
        var pass = number - 1;
        if ((uint)pass >= (uint)_passes.Length) return false;
        var by = pass;
        while (by >= 0 && (_passes[by].Load || _passes[by].Handle != target)) by--;
        var clears = by >= 0 && !_drawn[by];
        if (clears)
        {
            clear = _passes[by].ClearColor;
            _drawn[by] = true;
        }
        _drawn[pass] = true;
        return clears;
    }

    // After the last draw: nothing was drawn in this pass, nor into its target since, so it is
    // still to be cleared.
    public bool IsOwed(int pass)
    {
        if (_drawn[pass] || _passes[pass].Load) return false;
        for (var later = pass + 1; later < _passes.Length; later++)
            if (_drawn[later] && _passes[later].Handle == _passes[pass].Handle) return false;
        return true;
    }
}
