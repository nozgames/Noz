//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

// What time it is on the server, as a client has it (Quake 3 CL_SetCGameTime, CL_AdjustTimeDelta). It runs as fast
// as the client's own clock and is nudged at each snapshot, so that it stays just behind the newest. Commands are
// stamped with it, and everything but the own player is drawn at it. It never goes back but at a reset.
public struct ServerClock
{
    private const int ResetMs = 500;        // further off than this: begin anew
    private const int FastMs = 100;         // ...than this: half the way at once
    private const int LateMs = 5;           // this close to the newest snapshot there may soon be none to draw towards

    // No snapshot is of a later time, 24 days: SnapshotClient refuses it, and the clock never comes round.
    public const int MaxTime = int.MaxValue - 3_600_000;

    private bool _set, _late;
    private int _last;

    public int Time;
    public int Delta;                       // Time less the client's clock

    public void Reset()
    {
        _set = false;
        Time = _last = 0;
    }

    // stepped: a film or slow motion steps the client's clock, and the time asked for is the time to stop at.
    public void Advance(int clockMs, int newestTime, bool isNew, bool stepped = false)
    {
        if (isNew) Adjust(clockMs, newestTime, stepped);
        Time = _last = Math.Max(clockMs + Delta, _last);
        if (clockMs + Delta >= newestTime - LateMs) _late = true;
    }

    // The client's clock may be anywhere, also below 0 or come round: the differences are right all the same.
    private void Adjust(int clockMs, int newestTime, bool stepped)
    {
        var delta = newestTime - clockMs;
        var off = Math.Abs((long)(delta - Delta));
        if (!_set || off > ResetMs)
        {
            _set = true;
            Delta = delta;
            _last = newestTime;
        }
        else if (stepped)
        {
        }
        else if (off > FastMs)
            Delta += (delta - Delta) >> 1;
        else if (_late)
        {
            _late = false;
            Delta -= 2;
        }
        else
            Delta++;
    }
}
