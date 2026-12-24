//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;

namespace NoZ.Platform.Metal;

// GPU timing for FrameProfiler, per pass. Apple's GPUs sample timestamps only at stage
// boundaries (MTLCounterSamplingPointAtStageBoundary), not between draws: each encoder of the
// frame's command buffer (a render pass: shadow map, scene, a depth copy; a blit) has its vertex
// and fragment stages' start and end sampled into a counter sample buffer, one range per frame
// slot, read once the slot's command buffer has completed (nothing waits on it).
//
// An encoder's time goes to one section: the section marked before its first draw (Graphics.GpuMark,
// as D3D12's stamps), or "scene" when draws of several marks share it. The scene pass is one
// encoder unless something breaks it (CopyPassDepth: decals, soft particles), so its marks
// (level, decals, objects, vfx, ui) are mostly not apart. `Split` (diag `metal {"split":true}`)
// ends the encoder at each mark and loads it again in a new one, which times every section on
// its own at the price of storing and loading the targets at each mark (a tile GPU's pass broken
// up: the total grows; compare sections with each other, not with a normal frame).
//
// On a tile GPU the vertex stage of a pass (and its tiling) runs ahead of the fragment stage and
// can overlap the passes around it. The sections are made contiguous: an encoder's time runs
// from the previous one's end to its own fragment end. The vertex and fragment stages' own
// times are kept per section too (StageTimes, the `metal` diag command).
public unsafe partial class MetalGraphicsDriver
{
    private const int MaxTimedEncoders = 64;            // per frame; later ones go untimed
    private const int SamplesPerEncoder = 4;            // vertex start, end, fragment start, end (a blit: start, end)

    private nint _counterSet;
    private nint _sampleBuffer;
    private bool _gpuSections;                          // per-pass timing works here

    // The encoders of each slot's frame: their section, and whether a blit.
    private readonly byte[] _encSection = new byte[FrameCount * MaxTimedEncoders];
    private readonly bool[] _encBlit = new bool[FrameCount * MaxTimedEncoders];
    private readonly uint[] _encMarks = new uint[FrameCount * MaxTimedEncoders];   // the sections it drew under (bits)
    private readonly int[] _encCount = new int[FrameCount];
    private int _encIndex = -1;                         // the open render encoder's record (this frame), -1: none or untimed
    private bool _encoderDrew;
    private byte _passSection = FrameProfiler.SectionScene;     // the latest mark (resumes after a break go on with it)
    private byte _sceneSection = FrameProfiler.SectionScene;    // the scene pass's, for a resumed scene pass

    private readonly ulong[] _samples = new ulong[MaxTimedEncoders * SamplesPerEncoder];
    private readonly ulong[] _gpuStamps = new ulong[MaxTimedEncoders + 4];
    private readonly byte[] _gpuStampSections = new byte[MaxTimedEncoders + 4];
    private readonly long[] _slotProfileFrame = new long[FrameCount];
    private readonly long[] _slotSubmitTicks = new long[FrameCount];

    // GPU timestamp ticks to nanoseconds, from the CPU and GPU clocks read together a while apart.
    private double _nsPerTick = 1.0;
    private ulong _calCpu0, _calGpu0;
    private long _calTicks0;
    private int _calibrations;

    // Per section since the last reset: frames, vertex and fragment stage time (ns), span (ns).
    private readonly double[] _stageVertexNs = new double[FrameProfiler.MaxGpuSections];
    private readonly double[] _stageFragmentNs = new double[FrameProfiler.MaxGpuSections];
    private readonly double[] _stageSpanNs = new double[FrameProfiler.MaxGpuSections];
    private readonly long[] _stageEncoders = new long[FrameProfiler.MaxGpuSections];
    private long _stageFrames;
    // The last frame reported: each encoder's section, the sections it drew under, its span (ms).
    private readonly byte[] _lastEncSection = new byte[MaxTimedEncoders];
    private readonly uint[] _lastEncMarks = new uint[MaxTimedEncoders];
    private readonly float[] _lastEncMs = new float[MaxTimedEncoders];
    private int _lastEncCount;
    private double _cbSpanNs, _encSpanNs;               // the command buffers' GPU span vs the encoders', to check the clock

    private static readonly int _sampleMode = int.TryParse(Environment.GetEnvironmentVariable("NOZ_METAL_SAMPLE_MODE"), out var m) ? m : 9;

    // Diagnostics: each mark ends the encoder (see above).
    public bool Split { get; set; }
    public bool GpuSectionsAvailable => _gpuSections;
    public double NanosecondsPerTick => _nsPerTick;

    private void CreateTiming()
    {
        FrameProfiler.GpuTiming = true;     // the command buffers' GPU start and end at least
        FrameProfiler.GpuMarks = false;
        if (Environment.GetEnvironmentVariable("NOZ_METAL_NO_COUNTERS") == "1" ||
            !Metal.SupportsCounterSampling(_device, Metal.CounterSamplingPointAtStageBoundary))
            return;
        _counterSet = Metal.TimestampCounterSet(_device);
        if (_counterSet == 0)
            return;
        _sampleBuffer = Metal.NewCounterSampleBuffer(_device, _counterSet, FrameCount * MaxTimedEncoders * SamplesPerEncoder, out var said);
        if (_sampleBuffer == 0)
        {
            Log.Warning($"Metal: no GPU timestamps per pass ({said})");
            Release(ref _counterSet);
            return;
        }
        Metal.SampleTimestamps(_device, out _calCpu0, out _calGpu0);
        _calTicks0 = Stopwatch.GetTimestamp();
        _gpuSections = true;
        FrameProfiler.GpuMarks = true;
    }

    private void ReleaseTiming()
    {
        FrameProfiler.GpuMarks = false;
        _gpuSections = false;
        Release(ref _sampleBuffer);
        Release(ref _counterSet);
    }

    private void BeginFrameTiming()
    {
        _encCount[_frame] = 0;
        _encIndex = -1;
        _passSection = FrameProfiler.SectionScene;
        _sceneSection = FrameProfiler.SectionScene;
    }

    // A new record for an encoder of this frame, or -1 (untimed).
    private int NextEncoderRecord(byte section, bool blit)
    {
        if (!_gpuSections)
            return -1;
        var n = _encCount[_frame];
        if (n >= MaxTimedEncoders)
            return -1;
        _encCount[_frame] = n + 1;
        var index = _frame * MaxTimedEncoders + n;
        _encSection[index] = section;
        _encBlit[index] = blit;
        _encMarks[index] = 0;
        return index;
    }

    // A render pass about to be begun: its stages sampled; the encoder's time goes to section.
    private void TimeRenderPass(nint descriptor, byte section)
    {
        var index = NextEncoderRecord(section, false);
        if (index >= 0)
            Metal.SetRenderPassSamples(descriptor, _sampleBuffer, index * SamplesPerEncoder, _sampleMode);
        _encIndex = index;
        _encoderDrew = false;
    }

    // A blit encoder in the frame's command buffer, timed when it can be.
    private nint NewFrameBlitEncoder(byte section)
    {
        var index = NextEncoderRecord(section, true);
        _encIndex = -1;
        return index >= 0
            ? Metal.NewTimedBlitCommandEncoder(_frameCb, _sampleBuffer, index * SamplesPerEncoder)
            : Metal.NewBlitCommandEncoder(_frameCb);
    }

    private void EncoderEnded()
    {
        _encIndex = -1;
        _encoderDrew = false;
    }

    // A draw: the section it is under, for the encoder's record.
    private void EncoderDraw()
    {
        if (_encIndex >= 0)
            _encMarks[_encIndex] |= 1u << _passSection;
        _encoderDrew = true;
    }

    // An encoder's section: the one its draws were all under, "scene" when under several, the
    // one it began with when it drew nothing.
    private static byte EncoderSection(byte begun, uint marks)
    {
        // Draws before a pass's first mark (a render texture pass: "passes"; the scene: "scene")
        // don't make it mixed.
        var marked = marks & ~((1u << FrameProfiler.SectionPass) | (1u << FrameProfiler.SectionScene));
        if (marked != 0)
            marks = marked;
        if (marks == 0)
            return begun;
        if ((marks & (marks - 1)) != 0)
            return FrameProfiler.SectionScene;
        return (byte)System.Numerics.BitOperations.TrailingZeroCount(marks);
    }

    public void GpuMark(int section)
    {
        if (!_gpuSections || (uint)section >= FrameProfiler.MaxGpuSections)
            return;
        _stats.GpuMarks++;
        _passSection = (byte)section;
        if (_state.InPass && _state.PassRenderTexture == 0)
            _sceneSection = (byte)section;
        // Split timing: the encoder ends at the mark and the pass goes on in a new one.
        if (Split && _state.InPass && _encoder != 0 && _encoderDrew && _encoderLazy)
        {
            EndPassEncoder(EncoderEnd.Continue);
            ReopenEncoder((byte)section);
        }
    }

    // The slot's command buffers have completed: their GPU times, and the encoders' samples.
    private void ReportSlotGpu(int slot)
    {
        var frame = _slotProfileFrame[slot];
        _slotProfileFrame[slot] = 0;
        if (frame <= 0 || _slotFrameCb[slot] == 0)
            return;
        var frameStart = Metal.GpuStartTime(_slotFrameCb[slot]);
        var frameEnd = Metal.GpuEndTime(_slotFrameCb[slot]);
        if (frameStart <= 0 || frameEnd < frameStart)
        {
            FrameProfiler.ReportNoGpu(frame);
            return;
        }
        var n = 0;
        var uploadStart = _slotUploadCb[slot] != 0 ? Metal.GpuStartTime(_slotUploadCb[slot]) : 0;
        if (uploadStart > 0 && uploadStart <= frameStart)
        {
            _gpuStamps[n] = (ulong)(uploadStart * 1e9);
            _gpuStampSections[n++] = FrameProfiler.SectionUploads;
        }
        var frameStartNs = (ulong)(frameStart * 1e9);
        var frameEndNs = (ulong)(frameEnd * 1e9);
        var first = n == 1 ? uploadStart : frameStart;

        var encoders = _encCount[slot];
        if (!_gpuSections || encoders == 0 || !ReadSamples(slot, encoders))
        {
            _gpuStamps[n] = frameStartNs;
            _gpuStampSections[n++] = FrameProfiler.SectionScene;
            _gpuStamps[n] = frameEndNs;
            _gpuStampSections[n++] = FrameProfiler.SectionScene;
        }
        else
        {
            Calibrate();
            // The earliest sample is taken as the frame command buffer's start.
            var origin = ulong.MaxValue;
            for (var i = 0; i < encoders * SamplesPerEncoder; i++)
                if (_samples[i] != Metal.CounterErrorValue && _samples[i] != 0 && _samples[i] < origin)
                    origin = _samples[i];
            var previous = frameStartNs;
            var stampAt = n;
            _gpuStamps[n] = frameStartNs;
            _gpuStampSections[n++] = FrameProfiler.SectionScene;     // set to the first timed encoder's below
            var firstTimed = true;
            ulong lastEnd = 0;
            for (var e = 0; e < encoders; e++)
            {
                var s = e * SamplesPerEncoder;
                var section = EncoderSection(_encSection[slot * MaxTimedEncoders + e], _encMarks[slot * MaxTimedEncoders + e]);
                if (e < MaxTimedEncoders)
                {
                    _lastEncSection[e] = section;
                    _lastEncMarks[e] = _encMarks[slot * MaxTimedEncoders + e];
                    _lastEncMs[e] = -1f;
                }
                _lastEncCount = encoders;
                ulong start, end;
                if (_encBlit[slot * MaxTimedEncoders + e])
                {
                    start = _samples[s];
                    end = _samples[s + 1];
                }
                else
                {
                    start = _samples[s];
                    end = Valid(_samples[s + 3]) ? _samples[s + 3] : _samples[s + 1];
                    if (Valid(_samples[s]) && Valid(_samples[s + 1]) && _samples[s + 1] >= _samples[s])
                        _stageVertexNs[section] += (_samples[s + 1] - _samples[s]) * _nsPerTick;
                    if (Valid(_samples[s + 2]) && Valid(_samples[s + 3]) && _samples[s + 3] >= _samples[s + 2])
                        _stageFragmentNs[section] += (_samples[s + 3] - _samples[s + 2]) * _nsPerTick;
                }
                if (!Valid(start) || !Valid(end) || end < start || origin == ulong.MaxValue)
                    continue;
                _stageEncoders[section]++;
                _stageSpanNs[section] += (end - start) * _nsPerTick;
                _lastEncMs[e] = (float)((end - start) * _nsPerTick / 1e6);
                if (firstTimed)
                {
                    _gpuStampSections[stampAt] = section;
                    firstTimed = false;
                }
                else
                {
                    _gpuStampSections[n - 1] = section;
                }
                var at = frameStartNs + (ulong)((end - origin) * _nsPerTick);
                if (at < previous) at = previous;
                previous = at;
                if (end > lastEnd) lastEnd = end;
                _gpuStamps[n] = at;
                _gpuStampSections[n++] = FrameProfiler.SectionPresent;
            }
            if (!firstTimed && origin != ulong.MaxValue)
            {
                _cbSpanNs += frameEndNs - frameStartNs;
                _encSpanNs += (lastEnd - origin) * _nsPerTick;
                _stageFrames++;
            }
            _gpuStamps[n] = Math.Max(previous, frameEndNs);
            _gpuStampSections[n++] = FrameProfiler.SectionPresent;
        }
        FrameProfiler.ReportGpu(frame, _gpuStamps.AsSpan(0, n), _gpuStampSections.AsSpan(0, n), 1_000_000_000,
            (long)(first * Stopwatch.Frequency), _slotSubmitTicks[slot]);
    }

    private static bool Valid(ulong sample) => sample != Metal.CounterErrorValue && sample != 0;

    private bool ReadSamples(int slot, int encoders)
    {
        fixed (ulong* into = _samples)
            return Metal.ResolveCounters(_sampleBuffer, slot * MaxTimedEncoders * SamplesPerEncoder, encoders * SamplesPerEncoder, into);
    }

    // The GPU's ticks against the CPU's nanoseconds, a second after start and every 10 s after.
    private void Calibrate()
    {
        var elapsed = Stopwatch.GetElapsedTime(_calTicks0).TotalSeconds;
        if (elapsed < (_calibrations == 0 ? 1.0 : 10.0 * _calibrations))
            return;
        Metal.SampleTimestamps(_device, out var cpu, out var gpu);
        if (gpu > _calGpu0 && cpu > _calCpu0)
        {
            _nsPerTick = (double)(cpu - _calCpu0) / (gpu - _calGpu0);
            _calibrations++;
        }
    }

    // Diagnostics: the last frame's encoders in order: section, the sections drawn under, span ms. Allocates.
    public (string Section, string Marks, float Ms)[] LastFrameEncoders()
    {
        var n = Math.Min(_lastEncCount, MaxTimedEncoders);
        var list = new (string, string, float)[n];
        for (var e = 0; e < n; e++)
        {
            var marks = "";
            for (var i = 0; i < FrameProfiler.MaxGpuSections; i++)
                if ((_lastEncMarks[e] & (1u << i)) != 0)
                    marks += (marks.Length > 0 ? "+" : "") + FrameProfiler.SectionName(i);
            list[e] = (FrameProfiler.SectionName(_lastEncSection[e]), marks, _lastEncMs[e]);
        }
        return list;
    }

    // Diagnostics: per section, the mean a frame of the encoders' vertex and fragment stage time
    // and span (ms), and how many encoders a frame; the clock check (command buffers' GPU span
    // against the encoders', ms a frame). Allocates.
    public (string Section, double VertexMs, double FragmentMs, double SpanMs, double Encoders)[] StageTimes(out double cbMs, out double encodersMs, bool reset)
    {
        var frames = Math.Max(1, _stageFrames);
        var list = new List<(string, double, double, double, double)>();
        for (var i = 0; i < FrameProfiler.MaxGpuSections; i++)
        {
            if (_stageEncoders[i] == 0 && _stageVertexNs[i] == 0)
                continue;
            list.Add((FrameProfiler.SectionName(i), _stageVertexNs[i] / frames / 1e6, _stageFragmentNs[i] / frames / 1e6,
                _stageSpanNs[i] / frames / 1e6, (double)_stageEncoders[i] / frames));
        }
        cbMs = _cbSpanNs / frames / 1e6;
        encodersMs = _encSpanNs / frames / 1e6;
        if (reset)
        {
            Array.Clear(_stageVertexNs);
            Array.Clear(_stageFragmentNs);
            Array.Clear(_stageSpanNs);
            Array.Clear(_stageEncoders);
            _stageFrames = 0;
            _cbSpanNs = _encSpanNs = 0;
        }
        return list.ToArray();
    }
}
