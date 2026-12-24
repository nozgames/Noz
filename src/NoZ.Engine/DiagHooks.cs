//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The engine's diagnostics seams (ToolFrame.cs is the other one: a tool that takes whole frames,
//  annotation mode). The calls in Application.RunFrame vanish unless
//  NOZ_DIAGNOSTICS is defined; with it, they do nothing until a diagnostics module (a
//  separate assembly that core noz never references) registers its function pointers.
//

using System.Diagnostics;

namespace NoZ;

public static unsafe class DiagHooks
{
    public static delegate*<void> OnFrameBegin;
    public static delegate*<void> OnFrameEnd;

    // Managed bytes diagnostics and tooling allocated on the main thread: request handling
    // between frames, and tooling work that has to run inside a frame (frame capture). Per-frame
    // allocation checks subtract them. WorkBytes is what the game hasn't taken yet; WorkBytesTotal
    // only grows, so a span can subtract what was added between its two ends.
    public static long WorkBytes;
    public static long WorkBytesTotal;

    public static void AddWorkBytes(long bytes)
    {
        WorkBytes += bytes;
        WorkBytesTotal += bytes;
    }

    [Conditional("NOZ_DIAGNOSTICS")]
    public static void FrameBegin()
    {
        if (OnFrameBegin == null) return;
        OnFrameBegin();
    }

    [Conditional("NOZ_DIAGNOSTICS")]
    public static void FrameEnd()
    {
        if (OnFrameEnd == null) return;
        OnFrameEnd();
    }

    // Diagnostics work between frames is bracketed by BeginWork/EndWork. A request can run a whole
    // frame inside it (resizing the window can render one from the platform's resize callback): PauseWork and
    // ResumeWork around that frame book the request's bytes so far as work, so the frame's
    // allocation check sees only the frame's own bytes, and the request's after it stay work.
    private static bool _inWork;
    private static long _workStart;

    public static void BeginWork(long bytes)
    {
        _inWork = true;
        _workStart = bytes;
    }

    public static void EndWork()
    {
        if (!_inWork) return;
        AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - _workStart);
        _inWork = false;
    }

    [Conditional("NOZ_DIAGNOSTICS")]
    public static void PauseWork()
    {
        if (!_inWork) return;
        AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - _workStart);
    }

    [Conditional("NOZ_DIAGNOSTICS")]
    public static void ResumeWork()
    {
        if (!_inWork) return;
        _workStart = GC.GetAllocatedBytesForCurrentThread();
    }

    public static long TakeWorkBytes()
    {
        var bytes = WorkBytes;
        WorkBytes = 0;
        return bytes;
    }
}
