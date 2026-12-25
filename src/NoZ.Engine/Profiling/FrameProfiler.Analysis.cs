//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Final records (FrameProfiler.cs) into what a person reads: per-component baselines (the
//  median of the last BaselineFrames frames, one component refreshed a frame so no frame pays
//  for all of them), a spike log (a frame over max(SpikeFactor x the median frame, median +
//  SpikeMinMs), with the component that grew the most past its own median, or "preempted" when
//  the main thread lost its core for most of the excess, or "gc"), and a verdict over a window:
//  GPU-bound, CPU-bound (main / render thread), vsync- or present-limited, and how spiky and why.
//  Nothing here allocates.
//

namespace NoZ;

public enum FrameComponent : byte
{
    Frame,
    Between,    // the platform's loop and limiter, the OS between frames
    Poll,
    Begin,
    Update,     // fixed steps and the game's Update less its own marks
    Game0,
    Game1,
    Game2,
    Game3,
    Ui,
    Late,
    Submit,     // Graphics.EndFrame's own work: batches, uploads, recording, submitting
    Present,    // Present / the drawable: the display's queue (vsync, DWM)
    GpuWait,    // waiting for the GPU (frame fence) or the render thread
    Diag,
    Preempt,    // outside waits and not running: the machine had the core
    Gc,
    Gpu,        // the frame's GPU time (not wall time on the main thread)
    CpuWork,    // the main thread's frame less its waits
    Count
}

public enum FrameVerdict : byte
{
    Unknown,
    GpuBound,
    CpuMain,
    CpuRender,
    VsyncLimited,
    PresentLimited,
    GpuShared,      // waiting on the GPU, which was busy elsewhere: this game's GPU work is short, or others had a good part of its time
}

// The colour of a frame in the overlay's strip: what its time was mostly.
public enum FrameBarKind : byte
{
    Cpu,
    Gpu,
    Present,
    Preempt,
    Gc,
}

public struct FrameSpike
{
    public long Frame;
    public float FrameMs;
    public float BaseMs;            // the median frame then
    public FrameComponent Cause;
    public float CauseMs;           // how far the cause was past its own median
    public float GpuMs;
    public float PreemptMs;
    public ulong Events;            // 1 << FrameCounter for each counter this frame had, | the Event* flags

    // What else the frame had (the bits past the counters'): FrameProfiler.EventName.
    public const int FirstFlag = 40;
    public const ulong EventGcPause = 1ul << 40;      // a GC paused the runtime
    public const ulong EventGameAlloc = 1ul << 41;    // the main thread allocated outside diagnostics
    public const ulong EventDiagAlloc = 1ul << 42;    // ... serving diagnostics requests
    public const ulong EventPipeAlloc = 1ul << 43;    // the diagnostics pipe thread allocated
    public const ulong EventRenderAlloc = 1ul << 44;  // the render thread allocated
    public const ulong EventOtherAlloc = 1ul << 45;   // another thread allocated
    public const ulong EventJitTime = 1ul << 46;      // the JIT compiled
    public const ulong EventBackground = 1ul << 47;   // the window was not the foreground window
    public const ulong EventPreempted = 1ul << 48;    // the main thread was descheduled >= 0.25 ms
    public const ulong EventSlept = 1ul << 49;        // the main thread slept
    public const ulong EventECore = 1ul << 50;        // ... ran on an efficiency core
    public const int LastFlag = 50;
}

[System.Runtime.CompilerServices.InlineArray((int)FrameComponent.Count)]
public struct FrameComponentTimes { private float _e; }

public struct FrameSummary
{
    public FrameComponentTimes Means;   // every component's mean over the window (Gpu over GPU frames)
    public int Frames;
    public int GpuFrames;           // with GPU times
    public float WindowMs;
    public float FrameMs;           // means over the window
    public float CpuWorkMs;
    public float GpuMs;
    public float GpuOwnMs;          // for this program alone, and the share others had of the card's work; < 0 unknown
    public float GpuOthers;
    public float GpuIdleMs;
    public float PresentMs;
    public float GpuWaitMs;
    public float PreemptMs;
    public float UpdateMs;
    public float UiMs;
    public float SubmitMs;
    public float RenderThreadMs;
    public float MaxMs;
    public int ECoreFrames;
    public int Spikes;
    public FrameComponent SpikeCause;   // the most common cause among them
    public int SpikeCauseCount;
    public FrameVerdict Verdict;
    public FrameComponent MainPhase;    // the main thread's biggest phase
    public readonly bool Spiky => Frames > 0 && Spikes * 100 >= Frames;    // 1% or more over the threshold
}

public static partial class FrameProfiler
{
    public const int BaselineFrames = 256;
    public const int SpikeLogSize = 128;

    public static float SpikeFactor { get; set; } = 2f;
    public static float SpikeMinMs { get; set; } = 0.5f;

    // A hitch: a spike the player feels. Kept whole and apart from the spikes, whose log a busy PC
    // fills in seconds: the user's F11 note carries them (GameRecorder), minutes after they were.
    public const float HitchMs = 20f;
    public const int HitchLogSize = 32;

    public struct Hitch
    {
        public FrameRecord Frame;
        public FrameComponent Cause;
        public float CauseMs;
    }

    private static readonly Hitch[] _hitches = new Hitch[HitchLogSize];
    private static long _hitchTotal;

    public static long HitchTotal => _hitchTotal;

    // The i-th newest hitch (0 newest), false past the log.
    public static bool TryGetHitch(int i, out Hitch hitch)
    {
        var there = i >= 0 && i < HitchLogSize && i < _hitchTotal;
        hitch = there ? _hitches[(int)((_hitchTotal - 1 - i) % HitchLogSize)] : default;
        return there;
    }

    private static readonly float[] _baseline = new float[(int)FrameComponent.Count];
    private static readonly float[] _scratch = new float[BaselineFrames];
    private static readonly FrameSpike[] _spikes = new FrameSpike[SpikeLogSize];
    private static readonly long[] _spikeCounts = new long[(int)FrameComponent.Count];
    private static long _spikeTotal;
    private static long _analysed;
    private static long _finalFrames;
    private static int _baselineNext;
    private static bool _baselineReady;

    private static void InitAnalysis()
    {
        Array.Clear(_baseline);
        Array.Clear(_spikeCounts);
        _spikeTotal = 0;
    }

    public static long SpikeTotal => _spikeTotal;
    public static long FinalFrames => _finalFrames;
    public static long LastFinalFrame => _analysed;
    public static float Baseline(FrameComponent c) => _baseline[(int)c];
    public static long SpikeCount(FrameComponent c) => _spikeCounts[(int)c];

    // The i-th newest spike (0 newest), false past the log.
    public static bool TryGetSpike(int i, out FrameSpike spike)
    {
        if (i < 0 || i >= SpikeLogSize || i >= _spikeTotal)
        {
            spike = default;
            return false;
        }
        spike = _spikes[(int)((_spikeTotal - 1 - i) % SpikeLogSize)];
        return true;
    }

    // The spike log and its counts start again (diag perf reset).
    public static void ResetSpikes()
    {
        Array.Clear(_spikeCounts);
        _spikeTotal = 0;
    }

    public static string ComponentName(FrameComponent c) => c switch
    {
        FrameComponent.Frame => "frame",
        FrameComponent.Between => "between",
        FrameComponent.Poll => "poll",
        FrameComponent.Begin => "begin",
        FrameComponent.Update => "update",
        FrameComponent.Game0 => _gamePhaseNames[0],
        FrameComponent.Game1 => _gamePhaseNames[1],
        FrameComponent.Game2 => _gamePhaseNames[2],
        FrameComponent.Game3 => _gamePhaseNames[3],
        FrameComponent.Ui => "ui",
        FrameComponent.Late => "late",
        FrameComponent.Submit => "submit",
        FrameComponent.Present => "present",
        FrameComponent.GpuWait => "gpuWait",
        FrameComponent.Diag => "diag",
        FrameComponent.Preempt => "preempted",
        FrameComponent.Gc => "gc",
        FrameComponent.Gpu => "gpu",
        FrameComponent.CpuWork => "cpu",
        _ => "?",
    };

    public static string VerdictName(FrameVerdict v) => v switch
    {
        FrameVerdict.GpuBound => "GPU-bound",
        FrameVerdict.CpuMain => "CPU-bound (main)",
        FrameVerdict.CpuRender => "CPU-bound (render)",
        FrameVerdict.VsyncLimited => "vsync-limited",
        FrameVerdict.PresentLimited => "present-limited",
        FrameVerdict.GpuShared => "GPU shared (other programs' work holds the frame up)",
        _ => "unknown",
    };

    public static float Component(in FrameRecord r, FrameComponent c) => c switch
    {
        FrameComponent.Frame => r.FrameMs,
        FrameComponent.Between => r.Cpu[(int)CpuPhase.Between],
        FrameComponent.Poll => r.Cpu[(int)CpuPhase.Poll],
        FrameComponent.Begin => r.Cpu[(int)CpuPhase.Begin],
        FrameComponent.Update => r.Cpu[(int)CpuPhase.Fixed] + r.Cpu[(int)CpuPhase.Update],
        FrameComponent.Game0 => r.Cpu[(int)CpuPhase.Game0],
        FrameComponent.Game1 => r.Cpu[(int)CpuPhase.Game1],
        FrameComponent.Game2 => r.Cpu[(int)CpuPhase.Game2],
        FrameComponent.Game3 => r.Cpu[(int)CpuPhase.Game3],
        FrameComponent.Ui => r.Cpu[(int)CpuPhase.Ui],
        FrameComponent.Late => r.Cpu[(int)CpuPhase.Late],
        FrameComponent.Submit => r.SubmitWorkMs,
        FrameComponent.Present => r.Driver[(int)DriverStage.Present] + r.Driver[(int)DriverStage.Acquire],
        FrameComponent.GpuWait => r.Driver[(int)DriverStage.FenceWait] + r.RenderWaitMs,
        FrameComponent.Diag => r.Cpu[(int)CpuPhase.Diag],
        FrameComponent.Preempt => r.PreemptMs,
        FrameComponent.Gc => r.GcPauseMs,
        FrameComponent.Gpu => r.GpuState == 1 ? r.GpuMs : 0f,
        FrameComponent.CpuWork => r.CpuWorkMs,
        _ => 0f,
    };

    // Called as a frame ends (BeginFrame): every frame since the last that is now final.
    private static void Analyse()
    {
        var oldestKept = _frame - RingSize + 8;
        if (_analysed < oldestKept) _analysed = oldestKept;
        for (var n = 0; n < 16; n++)
        {
            var f = _analysed + 1;
            if (f > _frame) break;
            ref var r = ref Record(f);
            if (r.Frame != f)
            {
                _analysed = f;
                continue;
            }
            // The GPU reports two or three frames on; a driver that never will is given up on.
            if (r.GpuState == 0 && GpuTiming && f > _frame - 8)
                break;
            Finish(ref r);
            _analysed = f;
        }

        // One baseline a frame, round robin.
        if (_finalFrames >= 32)
        {
            RefreshBaseline((FrameComponent)_baselineNext);
            _baselineNext = (_baselineNext + 1) % (int)FrameComponent.Count;
            if (_baselineNext == 0) _baselineReady = true;
        }
    }

    private static void Finish(ref FrameRecord r)
    {
        r.Final = 1;
        _finalFrames++;
        if (_baselineReady)
        {
            var baseFrame = _baseline[(int)FrameComponent.Frame];
            var threshold = MathF.Max(SpikeFactor * baseFrame, baseFrame + SpikeMinMs);
            if (baseFrame > 0f && r.FrameMs > threshold)
            {
                r.Final = 2;
                AddSpike(in r, baseFrame);
            }
        }
        WriteLogLine(in r);
    }

    private static void AddSpike(in FrameRecord r, float baseFrame)
    {
        var excess = r.FrameMs - baseFrame;
        FrameComponent cause;
        float causeMs;
        var preempt = r.PreemptMs - _baseline[(int)FrameComponent.Preempt];
        if (preempt >= 0.5f * excess)
        {
            cause = FrameComponent.Preempt;
            causeMs = preempt;
        }
        else if (r.GcPauseMs >= 0.5f * excess)
        {
            cause = FrameComponent.Gc;
            causeMs = r.GcPauseMs;
        }
        else
        {
            cause = FrameComponent.Between;
            causeMs = float.MinValue;
            for (var c = FrameComponent.Between; c <= FrameComponent.Diag; c++)
            {
                var d = Component(in r, c) - _baseline[(int)c];
                if (d > causeMs)
                {
                    causeMs = d;
                    cause = c;
                }
            }
        }

        var events = Events(in r);

        ref var s = ref _spikes[(int)(_spikeTotal % SpikeLogSize)];
        s.Frame = r.Frame;
        s.FrameMs = r.FrameMs;
        s.BaseMs = baseFrame;
        s.Cause = cause;
        s.CauseMs = causeMs;
        s.GpuMs = r.GpuState == 1 ? r.GpuMs : -1f;
        s.PreemptMs = r.PreemptMs;
        s.Events = events;
        _spikeTotal++;
        _spikeCounts[(int)cause]++;

        if (r.FrameMs < HitchMs) return;
        ref var h = ref _hitches[(int)(_hitchTotal++ % HitchLogSize)];
        h.Frame = r;
        h.Cause = cause;
        h.CauseMs = causeMs;
    }

    // Everything non-zero in the frame besides its phases: counters and flags (FrameSpike).
    public static ulong Events(in FrameRecord r)
    {
        ulong events = 0;
        for (var i = 0; i < (int)FrameCounter.Count; i++)
            if (r.Counts[i] > 0) events |= 1ul << i;
        if (r.GcPauseMs > 0f) events |= FrameSpike.EventGcPause;
        if (r.GameAllocBytes > 0) events |= FrameSpike.EventGameAlloc;
        if (r.DiagAllocBytes > 0) events |= FrameSpike.EventDiagAlloc;
        if (r.PipeAllocBytes > 0) events |= FrameSpike.EventPipeAlloc;
        if (r.RenderAllocBytes > 0) events |= FrameSpike.EventRenderAlloc;
        if (r.OtherAllocBytes > 0) events |= FrameSpike.EventOtherAlloc;
        if (r.JitMs > 0f) events |= FrameSpike.EventJitTime;
        if (r.Foreground == 0) events |= FrameSpike.EventBackground;
        if (r.PreemptMs >= 0.25f) events |= FrameSpike.EventPreempted;
        if (r.SleepMs > 0f) events |= FrameSpike.EventSlept;
        if (r.ECore != 0) events |= FrameSpike.EventECore;
        return events;
    }

    // An Events bit's name: a counter's, or a flag's.
    public static string EventName(int bit) => bit switch
    {
        < (int)FrameCounter.Count => CounterName((FrameCounter)bit),
        40 => "gcPause",
        41 => "gameAlloc",
        42 => "diagAlloc",
        43 => "pipeAlloc",
        44 => "renderAlloc",
        45 => "otherAlloc",
        46 => "jitTime",
        47 => "background",
        48 => "preempted",
        49 => "slept",
        50 => "eCore",
        _ => "?",
    };

    private static void RefreshBaseline(FrameComponent c)
    {
        var n = 0;
        for (var f = _analysed; f > 0 && f > _frame - RingSize + 8 && n < BaselineFrames; f--)
        {
            ref var r = ref Record(f);
            if (r.Frame != f || r.Final == 0) continue;
            if (c == FrameComponent.Gpu && r.GpuState != 1) continue;
            _scratch[n++] = Component(in r, c);
        }
        if (n == 0) return;
        _baseline[(int)c] = Select(_scratch.AsSpan(0, n), n / 2);
    }

    // The k-th smallest (quickselect, in place; after it, a[k..] are the largest). Not Array.Sort:
    // in native AOT its float sort allocates a comparison delegate a call.
    public static float Select(Span<float> a, int k)
    {
        int lo = 0, hi = a.Length - 1;
        while (lo < hi)
        {
            var pivot = a[(lo + hi) >> 1];
            int i = lo, j = hi;
            while (i <= j)
            {
                while (a[i] < pivot) i++;
                while (a[j] > pivot) j--;
                if (i <= j)
                {
                    (a[i], a[j]) = (a[j], a[i]);
                    i++;
                    j--;
                }
            }
            if (k <= j) hi = j;
            else if (k >= i) lo = i;
            else break;
        }
        return a[k];
    }

    // Means and a verdict over the final frames of the last windowMs (at most the ring). O(n),
    // nothing sorted: cheap enough for the overlay a few times a second.
    public static void Summarize(float windowMs, out FrameSummary s)
    {
        s = default;
        Span<int> causes = stackalloc int[(int)FrameComponent.Count];
        causes.Clear();
        Span<double> means = stackalloc double[(int)FrameComponent.Count];
        means.Clear();
        double frame = 0, cpu = 0, gpu = 0, idle = 0, present = 0, wait = 0, preempt = 0, update = 0, ui = 0, submit = 0, render = 0, own = 0, others = 0;
        var shareFrames = 0;
        for (var f = _analysed; f > 0 && f > _frame - RingSize + 8; f--)
        {
            ref var r = ref Record(f);
            if (r.Frame != f || r.Final == 0) continue;
            if (frame >= windowMs) break;
            s.Frames++;
            frame += r.FrameMs;
            cpu += r.CpuWorkMs;
            present += Component(in r, FrameComponent.Present);
            wait += Component(in r, FrameComponent.GpuWait);
            preempt += r.PreemptMs;
            update += r.UpdateMs;
            ui += r.Cpu[(int)CpuPhase.Ui];
            submit += r.SubmitWorkMs;
            render += r.RenderThreadMs;
            if (r.FrameMs > s.MaxMs) s.MaxMs = r.FrameMs;
            for (var c = 0; c < (int)FrameComponent.Count; c++)
                means[c] += Component(in r, (FrameComponent)c);
            if (r.ECore != 0) s.ECoreFrames++;
            if (r.GpuOthers >= 0f)
            {
                shareFrames++;
                own += r.GpuOwnMs;
                others += r.GpuOthers;
            }
            if (r.GpuState == 1)
            {
                s.GpuFrames++;
                gpu += r.GpuMs;
                idle += r.GpuIdleMs;
            }
        }
        if (s.Frames == 0) return;
        var n = s.Frames;
        s.WindowMs = (float)frame;
        s.FrameMs = (float)(frame / n);
        s.CpuWorkMs = (float)(cpu / n);
        s.PresentMs = (float)(present / n);
        s.GpuWaitMs = (float)(wait / n);
        s.PreemptMs = (float)(preempt / n);
        s.UpdateMs = (float)(update / n);
        s.UiMs = (float)(ui / n);
        s.SubmitMs = (float)(submit / n);
        s.RenderThreadMs = (float)(render / n);
        for (var c = 0; c < (int)FrameComponent.Count; c++)
            s.Means[c] = (float)(means[c] / ((FrameComponent)c == FrameComponent.Gpu ? Math.Max(1, s.GpuFrames) : n));
        if (s.GpuFrames > 0)
        {
            s.GpuMs = (float)(gpu / s.GpuFrames);
            s.GpuIdleMs = (float)(idle / s.GpuFrames);
        }

        s.GpuOwnMs = shareFrames > 0 ? (float)(own / shareFrames) : -1f;
        s.GpuOthers = shareFrames > 0 ? (float)(others / shareFrames) : -1f;

        // The spikes in the window and their most common cause.
        var oldest = _analysed - n;
        for (var i = 0; i < SpikeLogSize && i < _spikeTotal; i++)
        {
            ref readonly var spike = ref _spikes[(int)((_spikeTotal - 1 - i) % SpikeLogSize)];
            if (spike.Frame <= oldest) break;
            s.Spikes++;
            causes[(int)spike.Cause]++;
        }
        for (var c = 0; c < causes.Length; c++)
        {
            if (causes[c] > s.SpikeCauseCount)
            {
                s.SpikeCauseCount = causes[c];
                s.SpikeCause = (FrameComponent)c;
            }
        }

        // The main thread's biggest phase (its work, not its waits).
        var best = -1f;
        for (var c = FrameComponent.Between; c <= FrameComponent.Diag; c++)
        {
            if (c is FrameComponent.Present or FrameComponent.GpuWait) continue;
            if (s.Means[(int)c] > best)
            {
                best = s.Means[(int)c];
                s.MainPhase = c;
            }
        }

        s.Verdict = Judge(in s);
    }

    internal static FrameVerdict Judge(in FrameSummary s)
    {
        // Bound by the card, but not by what this game draws alone.
        var verdict = JudgeAlone(in s);
        return verdict == FrameVerdict.GpuBound && s.GpuOthers >= SharedFrom ? FrameVerdict.GpuShared : verdict;
    }

    private static FrameVerdict JudgeAlone(in FrameSummary s)
    {
        var f = s.FrameMs;
        if (f <= 0f) return FrameVerdict.Unknown;
        var gpuKnown = s.GpuFrames * 2 >= s.Frames;
        // The GPU busy nearly the whole frame: it sets the pace.
        if (gpuKnown && s.GpuMs >= 0.85f * f)
            return FrameVerdict.GpuBound;
        // Mostly waiting: on the display (Present, the drawable) or on the GPU.
        var waits = s.PresentMs + s.GpuWaitMs;
        // A fence wait is the GPU's only when the GPU was busy: with the display holding the back
        // buffers (vsync, a full present queue) the GPU sits idle before the frame and the fence
        // waits on the display instead.
        if (waits >= 0.35f * f)
        {
            if (s.GpuWaitMs > s.PresentMs && (gpuKnown ? s.GpuMs >= 0.6f * f : true))
                return FrameVerdict.GpuBound;
            // The fence waited although the game's own GPU work was short and vsync is off: the
            // GPU ran something else first (other processes, the compositor at each refresh).
            if (s.GpuWaitMs > s.PresentMs && gpuKnown && !Present.VSync)
                return FrameVerdict.GpuShared;
            return Present.VSync ? FrameVerdict.VsyncLimited : FrameVerdict.PresentLimited;
        }
        if (Graphics.HasRenderThread && s.RenderThreadMs > s.CpuWorkMs)
            return FrameVerdict.CpuRender;
        return FrameVerdict.CpuMain;
    }

    // What a final frame's time was mostly (the overlay's strip).
    public static FrameBarKind BarKind(in FrameRecord r)
    {
        var f = r.FrameMs;
        if (r.GcPauseMs > 0.3f * f) return FrameBarKind.Gc;
        if (r.PreemptMs > 0.3f * f) return FrameBarKind.Preempt;
        var present = Component(in r, FrameComponent.Present);
        var gpuWait = Component(in r, FrameComponent.GpuWait);
        if (r.GpuState == 1 && r.GpuMs >= 0.85f * f) return FrameBarKind.Gpu;
        if (gpuWait > 0.35f * f) return r.GpuState != 1 || r.GpuMs >= 0.6f * f ? FrameBarKind.Gpu : FrameBarKind.Present;
        if (present + gpuWait > 0.35f * f) return FrameBarKind.Present;
        return FrameBarKind.Cpu;
    }
}
