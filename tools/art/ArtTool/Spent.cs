//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a call is made of: how often each kind of work was done for it and how long that took, all threads together. The running
//  program writes it behind the call in .noz/art/log.txt; `art-speed` (tests/ArtTool.Speed) makes its table of it, and a test
//  holds the numbers of times, which no busy PC changes. Work inside work is counted in both.
//

using System.Collections.Concurrent;
using System.Diagnostics;

namespace NoZ.Art;

public sealed class Spent
{
    public const string Read = "mesh read", Drawable = "made drawable", Clip = "clip baked", Pose = "pose skinned", Holes = "hole search", Moments = "moments looked over", Flicker = "flicker", Under = "under cloth", Stands = "clip over cloth", Sighted = "place under cloth", Notched = "notch in a cloth", Sunk = "what sinks in", Side = "side of one", Light = "light", LightSeen = "light seen", Skin = "skin measured",
        Frames = "rig frames", Seen = "rig poses", Holds = "joints", Loose = "loose edges", Older = "older version", Drawn = "drawing", Queued = "waiting to draw", Frame = "a frame", Back = "reading back", Smooth = "making smooth", Packed = "packing", Difference = "difference", Broke = "what it broke", Text = "text read", Tried = "step tried", Stood = "step as before", Brings = "what a step brings", Twisted = "twist test", Bent = "joints bent", Swung = "swing", Hung = "cloth against limbs";

    private static readonly AsyncLocal<Spent?> Now = new();
    private readonly ConcurrentDictionary<string, (int Times, long Ticks)> _all = new(StringComparer.Ordinal);

    // From here on, for what this thread does and starts.
    public static Spent Begin() => Now.Value = new Spent();

    // The same tally on another thread, which does this for the call (the engine's).
    public static Action Carried(Action work)
    {
        var its = Now.Value;
        return () =>
        {
            var was = Now.Value;
            Now.Value = its;
            try { work(); }
            finally { Now.Value = was; }
        };
    }

    public static Span On(string what) => new(Now.Value, what, Stopwatch.GetTimestamp());

    public readonly struct Span(Spent? of, string what, long from) : IDisposable
    {
        public void Dispose()
        {
            var ticks = Stopwatch.GetTimestamp() - from;
            of?._all.AddOrUpdate(what, (1, ticks), (_, was) => (was.Times + 1, was.Ticks + ticks));
        }
    }

    // So often for this call as yet; 0 where nobody counts.
    public static int SoFar(string what) => Now.Value?.Times(what) ?? 0;

    public int Times(string what) => _all.TryGetValue(what, out var its) ? its.Times : 0;

    // `clip baked 58x 3.1 s; hole search 9x 1.2 s`, the longest first.
    public override string ToString() =>
        string.Join("; ", _all.ToArray().OrderByDescending(a => a.Value.Ticks).Select(a => FormattableString.Invariant($"{a.Key} {a.Value.Times}x {(double)a.Value.Ticks / Stopwatch.Frequency:0.00} s")));
}
