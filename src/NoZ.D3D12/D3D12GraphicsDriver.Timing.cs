//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

// GPU timing and the swap chain's statistics for FrameProfiler. Each frame slot has MaxStamps
// timestamp queries: one as the list opens (what was recorded between frames: copies and the
// frame's vertices), one as each pass begins and at each Graphics.GpuMark, around a mid-pass
// depth copy, one before the back buffer goes back to the swap chain and one last. They are
// resolved into a readback buffer at the end of the list and read when the slot comes round
// again (its fence passed, so nothing waits on them), a frame later. Stamp i's time goes to the
// section it was stamped with until stamp i + 1.
//
// After each Present: the swap chain's Present count, its frame statistics (frames that reached
// the display, the refreshes) and, through IDXGISwapChainMedia, how it is shown (composed by
// DWM or as an overlay: independent flip / MPO).
public unsafe partial class D3D12GraphicsDriver
{
    private const int MaxStamps = 96;

    private nint _queryHeap;
    private nint _queryReadback;
    private ulong* _queryMapped;
    private ulong _timestampFrequency;
    private readonly byte[] _stampSections = new byte[FrameCount * MaxStamps];
    private readonly int[] _stampCount = new int[FrameCount];
    private readonly long[] _stampFrame = new long[FrameCount];
    private readonly long[] _submitTicks = new long[FrameCount];
    private byte _passSection;          // what the pass's time goes to now (back after a depth copy)
    private byte _sceneSection;         // ... the scene pass's, for when it is resumed
    private ulong _calibrationGpu;
    private long _calibrationCpu;
    private int _calibrationCountdown;

    private long _adapterLuid;
    private GpuRunning? _running;       // what others draw meanwhile, once someone reads the times

    private nint _swapChainMedia;
    private uint _statsLastRefresh;
    private long _statsLastQpc;

    private void CreateTiming()
    {
        FrameProfiler.GpuTiming = false;
        FrameProfiler.GpuMarks = false;
        ulong frequency = 0;
        if (GetTimestampFrequency(_queue, &frequency) < 0 || frequency == 0)
            return;

        var desc = new QueryHeapDesc { Type = QueryHeapTypeTimestamp, Count = FrameCount * MaxStamps };
        if (CreateQueryHeap(_device, &desc, out _queryHeap) < 0 || _queryHeap == 0)
        {
            _queryHeap = 0;
            return;
        }
        _queryReadback = CreateBuffer(HeapReadback, FrameCount * MaxStamps * sizeof(ulong), StateCopyDest);
        if (_queryReadback == 0)
        {
            Release(ref _queryHeap);
            return;
        }
        void* mapped;
        var range = new D3DRange { Begin = 0, End = FrameCount * MaxStamps * sizeof(ulong) };
        if (Map(_queryReadback, &range, &mapped) < 0)
        {
            Release(ref _queryReadback);
            Release(ref _queryHeap);
            return;
        }
        _queryMapped = (ulong*)mapped;
        _timestampFrequency = frequency;
        Array.Clear(_stampCount);
        Array.Clear(_stampFrame);
        _calibrationCountdown = 0;
        FrameProfiler.GpuTiming = true;
        FrameProfiler.GpuMarks = true;
    }

    private void CreatePresentInfo()
    {
        Release(ref _swapChainMedia);
        Query(_swapChain, IID_DxgiSwapChainMedia, out _swapChainMedia);
        FrameProfiler.Present.MediaStats = _swapChainMedia != 0;
        _statsLastRefresh = 0;
        _statsLastQpc = 0;
        ref var p = ref FrameProfiler.Present;
        p.Known = true;
        p.FlipModel = true;
        p.TearingSupported = _tearingSupported;
        p.VSync = _vsync;
        p.Tearing = !_vsync && _tearingSupported;
        p.Waitable = false;
        p.BufferCount = BackBufferCount;
        p.FramesInFlight = FrameCount;
        p.MaxFrameLatency = 0;
        p.Composition = -1;
    }

    private void ReleaseTiming()
    {
        FrameProfiler.GpuTiming = false;
        FrameProfiler.GpuMarks = false;
        _queryMapped = null;
        Release(ref _queryReadback);
        Release(ref _queryHeap);
        Release(ref _swapChainMedia);
        Array.Clear(_stampCount);
        _running?.Stop();
        _running = null;
    }

    // A timestamp from which the GPU's time goes to section.
    private void Stamp(byte section, bool last = false)
    {
        if (_queryHeap == 0 || _deviceLost)
            return;
        var n = _stampCount[_frame];
        // The last query of the slot is kept for the frame's end.
        if (n >= MaxStamps - (last ? 0 : 1))
            return;
        var index = _frame * MaxStamps + n;
        EndQuery(_list, _queryHeap, QueryTypeTimestamp, (uint)index);
        _stampSections[index] = section;
        _stampCount[_frame] = n + 1;
        _passSection = section;
        if (_state.InPass && _state.PassRenderTexture == 0)
            _sceneSection = section;
    }

    public void GpuMark(int section)
    {
        if ((uint)section < FrameProfiler.MaxGpuSections)
            Stamp((byte)section);
    }

    // The list has just been reset for this slot: its first stamp.
    private void BeginStamps()
    {
        _stampCount[_frame] = 0;
        Stamp(FrameProfiler.SectionUploads);
    }

    // Before the list is closed: the last stamp, and the slot's stamps into the readback buffer.
    private void EndStamps()
    {
        if (_queryHeap == 0 || _deviceLost)
            return;
        Stamp(FrameProfiler.SectionPresent, last: true);
        var n = _stampCount[_frame];
        _stampFrame[_frame] = FrameProfiler.DriverFrame;
        if (n > 0)
            ResolveQueryData(_list, _queryHeap, QueryTypeTimestamp, (uint)(_frame * MaxStamps), (uint)n,
                _queryReadback, (ulong)(_frame * MaxStamps * sizeof(ulong)));
    }

    // The slot's fence has passed: its stamps are in the readback buffer.
    private void ReadStamps(int slot)
    {
        var frame = _stampFrame[slot];
        if (frame <= 0)
            return;
        _stampFrame[slot] = 0;
        var n = _stampCount[slot];
        if (_queryMapped == null || n < 2)
        {
            FrameProfiler.ReportNoGpu(frame);
            return;
        }

        // GPU ticks to Stopwatch ticks (QPC), calibrated every so often.
        if (--_calibrationCountdown <= 0)
        {
            ulong gpu, cpu;
            if (GetClockCalibration(_queue, &gpu, &cpu) >= 0)
            {
                _calibrationGpu = gpu;
                _calibrationCpu = (long)cpu;
            }
            _calibrationCountdown = 120;
        }
        var stamps = new ReadOnlySpan<ulong>(_queryMapped + slot * MaxStamps, n);
        long gpuStart = 0;
        if (_calibrationGpu != 0)
        {
            var delta = (double)((long)stamps[0] - (long)_calibrationGpu);
            gpuStart = _calibrationCpu + (long)(delta * Stopwatch.Frequency / _timestampFrequency);
        }
        FrameProfiler.ReportGpu(frame, stamps, new ReadOnlySpan<byte>(_stampSections, slot * MaxStamps, n),
            _timestampFrequency, gpuStart, _submitTicks[slot]);
    }

    // After Present: what the swap chain counted.
    private void ReadPresentStats()
    {
        var started = Stopwatch.GetTimestamp();
        if (_running == null && FrameProfiler.WatchGpuShare && _adapterLuid != 0) _running = new GpuRunning(_adapterLuid);
        ref var p = ref FrameProfiler.Present;
        p.VSync = _vsync;
        p.Tearing = !_vsync && _tearingSupported;
        p.Occluded = _occluded;
        uint calls;
        if (GetLastPresentCount(_swapChain, &calls) >= 0)
            p.PresentCalls = calls;

        int hr;
        uint presentCount, presentRefresh, syncRefresh;
        long syncQpc;
        if (_swapChainMedia != 0)
        {
            FrameStatisticsMedia media;
            hr = GetFrameStatisticsMedia(_swapChainMedia, &media);
            presentCount = media.PresentCount;
            presentRefresh = media.PresentRefreshCount;
            syncRefresh = media.SyncRefreshCount;
            syncQpc = media.SyncQPCTime;
            if (hr >= 0) p.Composition = media.CompositionMode;
        }
        else
        {
            FrameStatistics stats;
            hr = GetFrameStatistics(_swapChain, &stats);
            presentCount = stats.PresentCount;
            presentRefresh = stats.PresentRefreshCount;
            syncRefresh = stats.SyncRefreshCount;
            syncQpc = stats.SyncQPCTime;
        }

        p.StatsHr = hr;
        if (hr >= 0)
        {
            p.PresentCount = presentCount;
            p.PresentRefreshCount = presentRefresh;
            p.SyncRefreshCount = syncRefresh;
            p.SyncQpc = syncQpc;
            FrameProfiler.SetPresentCounts(presentCount, syncRefresh);
            // The refresh rate from a second or so of refreshes.
            if (_statsLastQpc == 0 || syncRefresh < _statsLastRefresh)
            {
                _statsLastRefresh = syncRefresh;
                _statsLastQpc = syncQpc;
            }
            else if (syncRefresh - _statsLastRefresh >= 60 && syncQpc > _statsLastQpc)
            {
                p.RefreshHz = (float)((syncRefresh - _statsLastRefresh) * (double)Stopwatch.Frequency / (syncQpc - _statsLastQpc));
                _statsLastRefresh = syncRefresh;
                _statsLastQpc = syncQpc;
            }
        }
        else
        {
            p.StatsFailures++;
        }
        FrameProfiler.AddDriver(DriverStage.Stats, Stopwatch.GetTimestamp() - started);
    }
}
