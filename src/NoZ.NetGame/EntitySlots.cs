//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// Which entity numbers are taken. A number that is given back rests before somebody else gets it: a client that
// has not heard of the one would take the other for it. The first ones can be kept for players, by client slot.
public sealed class EntitySlots
{
    private readonly bool[] _taken, _rests;
    private readonly int[] _freedAt;
    private readonly int _reserved, _restMs;

    public int End { get; private set; }        // one past the last ever taken: loops go up to here

    public EntitySlots(int count, int reserved = 0, int restMs = 1000)
    {
        _taken = new bool[count];
        _rests = new bool[count];
        _freedAt = new int[count];
        End = _reserved = reserved;
        _restMs = restMs;
    }

    public bool Has(int number) => _taken[number];

    // -1: none is free and rested.
    public int Take(int nowMs)
    {
        for (var i = _reserved; i < _taken.Length; i++)
        {
            if (_taken[i] || _rests[i] && nowMs - _freedAt[i] < _restMs) continue;
            TakeReserved(i);
            End = Math.Max(End, i + 1);
            return i;
        }
        return -1;
    }

    public void TakeReserved(int number) => _taken[number] = true;

    public void GiveBack(int number, int nowMs)
    {
        _taken[number] = false;
        _rests[number] = true;
        _freedAt[number] = nowMs;
    }

    public void Reset()
    {
        Array.Clear(_taken);
        Array.Clear(_rests);
        End = _reserved;
    }
}
