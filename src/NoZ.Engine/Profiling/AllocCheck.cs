//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The managed bytes the main thread allocates in a frame: 0 while playing. The application calls
//  Next once a frame, always at the same place, and gets what was allocated since the last call,
//  without what diagnostics and tooling did meanwhile (DiagHooks). Work done once and not every
//  frame says so: SkipFrame (a level load), or Accept for just its log line's bytes.
//
//  What is made of the numbers is not here: OnFrame is the seam for the diagnostics (a separate
//  assembly, NoZ.Diagnostics' DiagAllocs: --alloc-check), null without them.
//

namespace NoZ;

public static unsafe class AllocCheck
{
    // Next's bytes and time, for every frame that wasn't skipped, with FrameProfiler.PhaseBytes still set.
    public static delegate*<long, int, void> OnFrame;

    private static long _mark;
    private static bool _skipNext;
    private static long _accepted;

    // While a background (generation 2) collection runs, .NET counts the unused rest of this thread's
    // allocation block as allocated, once, at no fixed moment. Only tooling's garbage (diagnostics'
    // replies) brings one on, as a game makes none. Next leaves out one such count a collection;
    // code that really allocates shows again in the next frames.
    private const int BlockBytes = 8192;
    private const int BackgroundFrames = 60;       // how long after a collection began it is looked for
    private static int _collections;
    private static int _blockFrames;

    // The last frame's.
    public static long Bytes { get; private set; }

    // The current frame does one-off work (a level load); don't count it.
    public static void SkipFrame() => _skipNext = true;

    // Bytes the current frame may allocate (a log line's own, Log.ThreadBytes); the rest counts.
    public static void Accept(long bytes) => _accepted += bytes;

    // Counting starts here: the end of the application's own start.
    public static void Start()
    {
        _skipNext = false;
        _accepted = 0;
        _collections = GC.CollectionCount(2);
        _blockFrames = 0;
        Bytes = 0;
        DiagHooks.TakeWorkBytes();
        _mark = GC.GetAllocatedBytesForCurrentThread();
    }

    public static long Next(int nowMs)
    {
        FrameProfiler.NoteBytes(CpuPhase.Update);
        var now = GC.GetAllocatedBytesForCurrentThread();
        var bytes = now - _mark - DiagHooks.TakeWorkBytes() - _accepted;
        _mark = now;
        _accepted = 0;
        Bytes = LessBlock(bytes, GC.CollectionCount(2));
        if (OnFrame != null && !_skipNext) OnFrame(Bytes, nowMs);
        _skipNext = false;
        Array.Clear(FrameProfiler.PhaseBytes);
        return Bytes;
    }

    // A frame's bytes without a background collection's count; collections: generation 2's so far.
    public static long LessBlock(long bytes, int collections)
    {
        if (collections != _collections)
        {
            _collections = collections;
            _blockFrames = BackgroundFrames;
        }
        else if (_blockFrames > 0)
            _blockFrames--;
        if (_blockFrames == 0 || bytes <= 0 || bytes >= BlockBytes)
            return bytes;
        _blockFrames = 0;
        return 0;
    }
}
