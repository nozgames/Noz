//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A driver's stand-in while the system has no sound output: it mixes the time that passes and throws it
//  away, so that voices go on, end and free their slots, and don't all begin when an output comes back.
//  Its time is the thread's that calls Wait. Allocates nothing after it is made.
//

using System.Diagnostics;

namespace NoZ.Platform;

public sealed class NoOutput(SoftwareMixer mixer)
{
    private const int StepMs = 50;
    private const int BlockFrames = 1024;
    // A PC that slept: not all of the night is mixed.
    private const double LongestStep = 1.0;

    private readonly float[] _block = new float[BlockFrames * SoftwareMixer.Channels];
    private double _owed;           // frames

    // Returns after seconds, or as soon as quit says so (asked at each step).
    public void Wait(double seconds, Func<bool> quit)
    {
        var started = Stopwatch.GetTimestamp();
        var last = started;
        while (!quit() && Stopwatch.GetElapsedTime(started).TotalSeconds < seconds)
        {
            Thread.Sleep(StepMs);
            var now = Stopwatch.GetTimestamp();
            Pass(Stopwatch.GetElapsedTime(last, now).TotalSeconds);
            last = now;
        }
    }

    internal void Pass(double seconds)
    {
        _owed += Math.Min(seconds, LongestStep) * SoftwareMixer.SampleRate;
        while (_owed >= 1)
        {
            var frames = (int)Math.Min(_owed, BlockFrames);
            mixer.Mix(_block.AsSpan(0, frames * SoftwareMixer.Channels));
            _owed -= frames;
        }
    }
}
