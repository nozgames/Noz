//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How long the card has run, for everyone and for this program, asked every 50 ms while
//  someone reads the times (FrameProfiler.ReportGpuRunning). Windows counts it by the card's
//  engines ("nodes") and has it for the asking, as the Task Manager does; a question takes about
//  0.2 ms, so a thread of its own asks. Where Windows doesn't answer it ends, and nothing is reported.
//

using System.Runtime.InteropServices;

namespace NoZ.Platform.D3D12;

internal sealed unsafe class GpuRunning
{
    private const int EveryMs = 50;
    private const int LookMs = 1000;        // how often the engine is looked for
    private const int Nodes = 16;

    // D3DKMT_QUERYSTATISTICS (d3dkmthk.h): the question, the answer's 776 bytes, which engine.
    [StructLayout(LayoutKind.Explicit, Size = 816)]
    private struct Statistics
    {
        [FieldOffset(0)] public int Type;
        [FieldOffset(4)] public uint AdapterLow;
        [FieldOffset(8)] public int AdapterHigh;
        [FieldOffset(16)] public nint Process;
        [FieldOffset(24)] public long RunningTime;      // 100 ns
        [FieldOffset(800)] public uint Node;
    }

    private const int NodeOfAll = 5, NodeOfProcess = 6;

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryStatistics(Statistics* statistics);

    private readonly long _adapter;
    private readonly ManualResetEventSlim _stop = new();
    private readonly Thread _thread;

    public GpuRunning(long adapterLuid)
    {
        _adapter = adapterLuid;
        _thread = new Thread(Run) { IsBackground = true, Name = "gpu share", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Stop()
    {
        _stop.Set();
        _thread.Join();
        _stop.Dispose();
        FrameProfiler.ReportNoGpuRunning();
    }

    private void Run()
    {
        var (node, looked) = (-1, long.MinValue / 2);
        while (!_stop.Wait(EveryMs))
        {
            if (Environment.TickCount64 - looked >= LookMs)
            {
                // The engine that draws for this program: the one that worked for it the most.
                looked = Environment.TickCount64;
                var (before, most) = (node, 0L);
                for (var n = 0; n < Nodes; n++)
                    if (Ask(NodeOfProcess, n, out var time) && time > most) (node, most) = (n, time);
                if (node != before) FrameProfiler.ReportNoGpuRunning();
            }
            if (node < 0) continue;     // nothing drawn yet
            if (!Ask(NodeOfAll, node, out var all) || !Ask(NodeOfProcess, node, out var own)) return;
            FrameProfiler.ReportGpuRunning(own, all);
        }
    }

    private bool Ask(int type, int node, out long time)
    {
        var s = new Statistics { Type = type, AdapterLow = (uint)_adapter, AdapterHigh = (int)(_adapter >> 32), Process = -1, Node = (uint)node };
        var known = D3DKMTQueryStatistics(&s) >= 0;
        time = s.RunningTime;
        return known;
    }
}
