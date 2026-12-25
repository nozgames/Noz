//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where each frame's time went, always on and allocation free: the main thread's phases
//  (Application marks them, the game splits its Update with Game0..3), the driver's stages
//  (recording, submitting, Present, the waits for the GPU or the display), the main thread's own
//  CPU time against the wall clock (the rest, outside waits, is time the OS gave its core to
//  someone else), the GPU's time per section from timestamps the driver reads back a frame or two
//  later, and what happened in the frame (pipelines and textures made, assets and levels loaded,
//  server ticks, snapshots, GC).
//
//  One record per frame in a ring of RingSize. A record is final once the next frame has begun
//  and the GPU has reported it (or never will): FrameProfiler.Analysis.cs turns final records into
//  baselines, a spike log and a verdict; FrameProfiler.Log.cs writes them to a CSV file.
//

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace NoZ;

public enum CpuPhase : byte
{
    Between,    // this frame's end to the next one's start: the platform's loop and limiter, the OS
    Poll,       // time, window events, input
    Begin,      // Graphics.BeginFrame: the driver's frame start (readbacks, a resize)
    Fixed,      // fixed steps
    Update,     // the game's Update, less what its own marks took (Game0..3)
    Ui,         // UpdateUI and the UI's layout
    Late,       // LateUpdate, VFX, cursor
    Submit,     // Graphics.EndFrame: batches, uploads and, without a render thread, the driver's frame
    Diag,       // diagnostics requests between frames (non-shipping)
    Game0,      // the game's own split of its Update (SetGamePhaseName)
    Game1,
    Game2,
    Game3,
    Count
}

public enum DriverStage : byte
{
    Record,     // the frame's batches handed to the driver (Graphics' replay)
    Execute,    // the command list closed and submitted
    Present,    // Present / presentDrawable: blocks while the display's queue is full
    FenceWait,  // waiting for the GPU to finish an older frame before its resources are reused
    Acquire,    // Metal: nextDrawable, which blocks while the display holds every drawable
    Stats,      // reading the swap chain's statistics
    Count
}

public enum FrameCounter : byte
{
    Pso,            // pipeline state objects made (a classic hitch)
    Shader,         // shaders made
    Texture,        // textures and render textures made
    TextureKb,      // texture data uploaded (KB)
    Mesh,           // meshes made
    AssetLoad,      // assets loaded
    LevelLoad,      // a level loaded or reloaded
    ServerTicks,    // the host's server ticks run this frame
    Snapshots,      // snapshots the client took in
    Vfx,            // effects started
    DiagRequests,   // diagnostics requests served
    Gc0,            // collections that ran this frame, by generation
    Gc1,
    Gc2,
    ThreadPool,     // thread-pool work items completed (the game queues none)
    Contention,     // Monitor lock contentions (any thread)
    Jit,            // methods compiled by the JIT (0 in native AOT)
    PageFaults,     // the process's page faults (soft and hard)
    CtxSwitches,    // the process's involuntary context switches (macOS; Windows has no cheap count: see PreemptMs)
    AudioUnderruns, // the audio device ran dry before the mixer refilled it
    RagdollSteps,   // ragdoll simulation steps
    Sleeps,         // Thread.Sleep calls on the main thread (frame limiter, occluded window)
    Count
}

[InlineArray((int)CpuPhase.Count)]
public struct CpuPhaseTimes { private float _e; }

[InlineArray((int)DriverStage.Count)]
public struct DriverStageTimes { private float _e; }

[InlineArray(FrameProfiler.MaxGpuSections)]
public struct GpuSectionTimes { private float _e; }

[InlineArray((int)FrameCounter.Count)]
public struct FrameCounters { private ushort _e; }

public struct FrameRecord
{
    public long Frame;
    public long StartTicks;         // Stopwatch ticks at the frame's start
    public float FrameMs;           // to the next frame's start (0 until it begins)
    public CpuPhaseTimes Cpu;       // main thread, wall ms per phase (they add up to FrameMs)
    public DriverStageTimes Driver; // within Submit (or on the render thread)
    public float RenderWaitMs;      // the main thread waiting for the render thread
    public float RenderThreadMs;
    public float CpuMs;             // the main thread's CPU time over the frame; < 0 unknown
    public float WaitCpuMs;         // ... of it inside the driver's waits
    public float GcPauseMs;
    public float GpuMs;             // the frame's command list on the GPU: first to last timestamp
    public float GpuOwnMs;          // what the card worked for this program alone, a frame of the last second or two; < 0 unknown (FrameProfiler.Share.cs)
    public float GpuOthers;         // ... and the share of its work that was other programs', 0..1; < 0 unknown
    public float GpuIdleMs;         // the GPU idle before it: the previous frame's end to its start
    public float GpuLatencyMs;      // submitted (CPU) to started (GPU): how far behind the GPU runs; < 0 unknown
    public GpuSectionTimes Gpu;     // GpuMs by section (SectionName)
    public FrameCounters Counts;
    // Managed bytes allocated over the frame, by who: the main thread outside diagnostics (the
    // game: should be 0), the main thread serving diagnostics requests, the diagnostics pipe
    // thread, the render thread, and every other thread (the process total less those; the
    // runtime counts other threads in allocation-context chunks of about 8 KB).
    public int GameAllocBytes;
    public int DiagAllocBytes;
    public int PipeAllocBytes;
    public int RenderAllocBytes;
    public int OtherAllocBytes;
    public float JitMs;             // JIT compile time (any thread; 0 in native AOT)
    public float JitMainMs;         // of it on the main thread: what the frame itself waited for
    public float SleepMs;           // main-thread Thread.Sleep: how long they took ...
    public float SleepAskedMs;      // ... and how long was asked
    public float TimerResMs;        // the system timer's resolution in effect (Windows; 0 unknown)
    public byte Foreground;         // 1 the window was the foreground window, 0 not (background)
    public uint PresentCount;       // DXGI frame statistics after this frame's Present (0 unknown)
    public uint SyncRefreshCount;
    public byte GpuState;           // 0 waiting for the GPU, 1 has GPU times, 2 never will
    public byte ECore;              // the main thread was on an efficiency core at a phase mark
    public byte Final;              // analysed (FrameProfiler.Analysis.cs)

    // Waiting, not working: Present, the GPU fence, the drawable, the render thread.
    public readonly float WaitMs => Driver[(int)DriverStage.Present] + Driver[(int)DriverStage.FenceWait] + Driver[(int)DriverStage.Acquire] + RenderWaitMs;
    public readonly float UpdateMs => Cpu[(int)CpuPhase.Fixed] + Cpu[(int)CpuPhase.Update] + Cpu[(int)CpuPhase.Game0] + Cpu[(int)CpuPhase.Game1] + Cpu[(int)CpuPhase.Game2] + Cpu[(int)CpuPhase.Game3];
    // The main thread's frame less its waits: what it would take with an idle GPU and display.
    public readonly float CpuWorkMs => MathF.Max(0f, FrameMs - WaitMs);
    // Submit's own work (batches, uploads, recording, submitting), less the waits inside it.
    public readonly float SubmitWorkMs => MathF.Max(0f, Cpu[(int)CpuPhase.Submit] - Driver[(int)DriverStage.Present] - Driver[(int)DriverStage.FenceWait] - Driver[(int)DriverStage.Acquire] - RenderWaitMs);
    // Wall time outside waits that the thread did not run: the machine had its core.
    public readonly float PreemptMs => CpuMs < 0f ? 0f : MathF.Max(0f, (FrameMs - WaitMs) - (CpuMs - WaitCpuMs));
}

public static partial class FrameProfiler
{
    public const int RingSize = 2048;
    public const int MaxGpuSections = 24;

    // Built-in GPU sections (the driver's own timestamps); the rest are registered by name.
    public const int SectionUploads = 0;    // the list's start: copies made between frames, the frame's vertices
    public const int SectionPass = 1;       // a render texture pass with no mark of its own
    public const int SectionScene = 2;      // the scene pass up to its first mark
    public const int SectionResolve = 3;    // the scene pass's end: the MSAA resolve
    public const int SectionDepthCopy = 4;  // CopyPassDepth mid-pass
    public const int SectionPresent = 5;    // after the last pass: the back buffer to present

    private static readonly FrameRecord[] _ring = new FrameRecord[RingSize];
    private static readonly string[] _sectionNames = new string[MaxGpuSections];
    private static int _sectionCount;
    private static readonly string[] _gamePhaseNames = ["game0", "game1", "game2", "game3"];

    private static long _frame;             // the frame being run (main thread)
    private static long _driverFrame;       // the frame the driver is drawing (Graphics sets it)
    private static long _markTicks;
    private static long _endTicks;
    private static ulong _startCycles;
    private static ulong _waitCycles;
    private static bool _inFrame;
    private static double _msPerTick;

    public static bool Enabled { get; set; } = true;
    // The driver reports each frame's GPU time (ReportGpu), a few frames on: records wait for it.
    public static bool GpuTiming { get; set; }
    // ... and times sections within the frame: Graphics.GpuMark records nothing without.
    public static bool GpuMarks { get; set; }
    public static long Frame => _frame;
    public static PresentInfo Present;      // the driver's swap chain and its latest statistics

    static FrameProfiler()
    {
        _msPerTick = 1000.0 / Stopwatch.Frequency;
        RegisterBuiltIn(SectionUploads, "uploads");
        RegisterBuiltIn(SectionPass, "passes");
        RegisterBuiltIn(SectionScene, "scene");
        RegisterBuiltIn(SectionResolve, "resolve");
        RegisterBuiltIn(SectionDepthCopy, "depthcopy");
        RegisterBuiltIn(SectionPresent, "present");
        _sectionCount = SectionPresent + 1;
    }

    // At startup (Application.Init): the thread clock calibrated and everything touched, so no
    // playing frame is the first to.
    public static void Init()
    {
        ThreadCpu.Init();
        ThreadCpu.Cycles();
        ThreadCpu.IsEfficiencyCore();
        ProcessStats.Init();
        InitPoolLock();
        SampleRuntime(out _runtime);
        _timerResMs = ProcessStats.TimerResolutionMs();
        InitAnalysis();
    }

    // ThreadPool.CompletedWorkItemCount takes a lock of the runtime's. The first frame that has to wait
    // for it (a pool thread starts or ends at that moment) runs its type's static constructor, which
    // allocates 64 B on this thread. So it is run here.
    private static void InitPoolLock()
    {
        if (Type.GetType("System.Threading.LowLevelLock") is { } type)
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
    }

    private static void RegisterBuiltIn(int id, string name) => _sectionNames[id] = name;

    // At startup: a GPU section's id for Graphics.GpuMark (the same name, the same id).
    public static int RegisterSection(string name)
    {
        for (var i = 0; i < _sectionCount; i++)
            if (_sectionNames[i] == name) return i;
        if (_sectionCount >= MaxGpuSections) return SectionScene;
        _sectionNames[_sectionCount] = name;
        return _sectionCount++;
    }

    public static int SectionCount => _sectionCount;
    public static string SectionName(int id) => (uint)id < (uint)_sectionCount ? _sectionNames[id] : "?";

    public static void SetGamePhaseName(int index, string name)
    {
        if ((uint)index < 4) _gamePhaseNames[index] = name;
    }

    public static string PhaseName(CpuPhase phase) => phase switch
    {
        CpuPhase.Between => "between",
        CpuPhase.Poll => "poll",
        CpuPhase.Begin => "begin",
        CpuPhase.Fixed => "fixed",
        CpuPhase.Update => "update",
        CpuPhase.Ui => "ui",
        CpuPhase.Late => "late",
        CpuPhase.Submit => "submit",
        CpuPhase.Diag => "diag",
        CpuPhase.Game0 => _gamePhaseNames[0],
        CpuPhase.Game1 => _gamePhaseNames[1],
        CpuPhase.Game2 => _gamePhaseNames[2],
        CpuPhase.Game3 => _gamePhaseNames[3],
        _ => "?",
    };

    public static string StageName(DriverStage stage) => stage switch
    {
        DriverStage.Record => "record",
        DriverStage.Execute => "execute",
        DriverStage.Present => "present",
        DriverStage.FenceWait => "fenceWait",
        DriverStage.Acquire => "acquire",
        DriverStage.Stats => "stats",
        _ => "?",
    };

    public static string CounterName(FrameCounter counter) => counter switch
    {
        FrameCounter.Pso => "pso",
        FrameCounter.Shader => "shader",
        FrameCounter.Texture => "texture",
        FrameCounter.TextureKb => "textureKb",
        FrameCounter.Mesh => "mesh",
        FrameCounter.AssetLoad => "assetLoad",
        FrameCounter.LevelLoad => "levelLoad",
        FrameCounter.ServerTicks => "serverTicks",
        FrameCounter.Snapshots => "snapshots",
        FrameCounter.Vfx => "vfx",
        FrameCounter.DiagRequests => "diag",
        FrameCounter.Gc0 => "gc0",
        FrameCounter.Gc1 => "gc1",
        FrameCounter.Gc2 => "gc2",
        FrameCounter.ThreadPool => "threadPool",
        FrameCounter.Contention => "contention",
        FrameCounter.Jit => "jit",
        FrameCounter.PageFaults => "pageFaults",
        FrameCounter.CtxSwitches => "ctxSwitches",
        FrameCounter.AudioUnderruns => "audioUnderruns",
        FrameCounter.RagdollSteps => "ragdollSteps",
        FrameCounter.Sleeps => "sleeps",
        _ => "?",
    };

    public static ref FrameRecord Record(long frame) => ref _ring[(int)(frame & (RingSize - 1))];

    // The record of a frame still in the ring, or false.
    public static bool TryGet(long frame, out FrameRecord record)
    {
        if (frame < 1 || frame > _frame || frame <= _frame - RingSize)
        {
            record = default;
            return false;
        }
        record = Record(frame);
        return record.Frame == frame;
    }

    // ------------------------------------------------------------ the main thread

    // Application.RunFrame, first thing.
    public static void BeginFrame()
    {
        NoteBytes(CpuPhase.Between);
        if (!Enabled) return;
        var now = Stopwatch.GetTimestamp();
        var cycles = ThreadCpu.Cycles();

        // The frame before ends here: its tail (the platform's loop) and its total.
        if (_frame > 0)
        {
            ref var last = ref Record(_frame);
            if (_inFrame) last.Cpu[(int)CpuPhase.Between] += Ms(now - _markTicks);
            else if (_endTicks != 0) last.Cpu[(int)CpuPhase.Between] += Ms(now - _endTicks);
            last.FrameMs = Ms(now - last.StartTicks);
            last.CpuMs = ThreadCpu.Available && _startCycles != 0 ? (float)(ThreadCpu.CyclesToUs(cycles - _startCycles) / 1000.0) : -1f;
            last.WaitCpuMs = ThreadCpu.Available ? (float)(ThreadCpu.CyclesToUs(_waitCycles) / 1000.0) : 0f;
            FinishRuntime(ref last);
            if (ThreadCpu.IsEfficiencyCore()) last.ECore = 1;
            Analyse();
        }
        else
        {
            SampleRuntime(out _runtime);
        }

        _frame++;
        ref var r = ref Record(_frame);
        r = default;
        r.Frame = _frame;
        r.GpuOwnMs = _gpuOwnMs;
        r.GpuOthers = _gpuOthers;
        r.StartTicks = now;
        r.CpuMs = -1f;
        r.GpuLatencyMs = -1f;
        _startCycles = cycles;
        _waitCycles = 0;
        _markTicks = now;
        _inFrame = true;
    }

    // The time since the last mark goes to phase.
    public static void Mark(CpuPhase phase)
    {
        if (!_inFrame) return;
        NoteBytes(phase);
        var now = Stopwatch.GetTimestamp();
        Record(_frame).Cpu[(int)phase] += Ms(now - _markTicks);
        _markTicks = now;
    }

    // Which phase the main thread's bytes came in, without diagnostics' own, until whoever reads it clears it.
    public static readonly long[] PhaseBytes = new long[(int)CpuPhase.Count];
    private static long _bytesMark, _bytesDiag;

    public static void NoteBytes(CpuPhase phase)
    {
        var (now, diag) = (GC.GetAllocatedBytesForCurrentThread(), DiagHooks.WorkBytesTotal);
        PhaseBytes[(int)phase] += now - _bytesMark - (diag - _bytesDiag);
        (_bytesMark, _bytesDiag) = (now, diag);
    }

    // Application.RunFrame, last thing (also where a frame is cut short).
    public static void EndFrame()
    {
        if (!_inFrame) return;
        var now = Stopwatch.GetTimestamp();
        Record(_frame).Cpu[(int)CpuPhase.Between] += Ms(now - _markTicks);
        _endTicks = now;
        _markTicks = now;
        _inFrame = false;
    }

    // The runtime's and the process's counters at a frame boundary.
    private struct RuntimeSample
    {
        public TimeSpan GcPause;
        public int Gc0, Gc1, Gc2;
        public long MainBytes, TotalBytes, DiagBytes, PipeBytes, RenderBytes;
        public long ThreadPool, Contention, JitMethods;
        public TimeSpan JitTime, JitMainTime;
        public long PageFaults, CtxSwitches, AudioUnderruns;
    }

    private static RuntimeSample _runtime;
    private static long _audioUnderruns;
    private static int _timerResCountdown;
    private static float _timerResMs;

    // Written by the render thread and the diagnostics pipe thread after their work: the bytes
    // they have allocated so far (GC.GetAllocatedBytesForCurrentThread).
    public static long RenderThreadBytes;
    public static long PipeThreadBytes;

    private static void SampleRuntime(out RuntimeSample s)
    {
        s.GcPause = GC.GetTotalPauseDuration();
        s.Gc0 = GC.CollectionCount(0);
        s.Gc1 = GC.CollectionCount(1);
        s.Gc2 = GC.CollectionCount(2);
        s.MainBytes = GC.GetAllocatedBytesForCurrentThread();
        s.TotalBytes = GC.GetTotalAllocatedBytes(false);
        s.DiagBytes = DiagHooks.WorkBytesTotal;
        s.PipeBytes = Volatile.Read(ref PipeThreadBytes);
        s.RenderBytes = Volatile.Read(ref RenderThreadBytes);
        s.ThreadPool = System.Threading.ThreadPool.CompletedWorkItemCount;
        s.Contention = Monitor.LockContentionCount;
        s.JitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(false);
        s.JitTime = System.Runtime.JitInfo.GetCompilationTime(false);
        s.JitMainTime = System.Runtime.JitInfo.GetCompilationTime(true);
        ProcessStats.Sample(out s.PageFaults, out s.CtxSwitches);
        s.AudioUnderruns = Volatile.Read(ref _audioUnderruns);
    }

    // The frame's runtime and process deltas: GC, allocations by thread, JIT, thread pool,
    // contention, page faults, the timer resolution.
    private static void FinishRuntime(ref FrameRecord r)
    {
        SampleRuntime(out var now);
        ref var was = ref _runtime;
        r.GcPauseMs = (float)(now.GcPause - was.GcPause).TotalMilliseconds;
        r.Counts[(int)FrameCounter.Gc0] = Clamp16(now.Gc0 - was.Gc0);
        r.Counts[(int)FrameCounter.Gc1] = Clamp16(now.Gc1 - was.Gc1);
        r.Counts[(int)FrameCounter.Gc2] = Clamp16(now.Gc2 - was.Gc2);
        var main = now.MainBytes - was.MainBytes;
        var diag = Math.Clamp(now.DiagBytes - was.DiagBytes, 0, main);
        var pipe = Math.Max(0, now.PipeBytes - was.PipeBytes);
        var render = Math.Max(0, now.RenderBytes - was.RenderBytes);
        r.GameAllocBytes = Clamp32(main - diag);
        r.DiagAllocBytes = Clamp32(diag);
        r.PipeAllocBytes = Clamp32(pipe);
        r.RenderAllocBytes = Clamp32(render);
        r.OtherAllocBytes = Clamp32(now.TotalBytes - was.TotalBytes - main - pipe - render);
        r.Counts[(int)FrameCounter.ThreadPool] = Clamp16(now.ThreadPool - was.ThreadPool);
        r.Counts[(int)FrameCounter.Contention] = Clamp16(now.Contention - was.Contention);
        r.Counts[(int)FrameCounter.Jit] = Clamp16(now.JitMethods - was.JitMethods);
        r.JitMs = (float)(now.JitTime - was.JitTime).TotalMilliseconds;
        r.JitMainMs = (float)(now.JitMainTime - was.JitMainTime).TotalMilliseconds;
        r.Counts[(int)FrameCounter.PageFaults] = Clamp16(now.PageFaults - was.PageFaults);
        r.Counts[(int)FrameCounter.CtxSwitches] = Clamp16(now.CtxSwitches - was.CtxSwitches);
        r.Counts[(int)FrameCounter.AudioUnderruns] = Clamp16(now.AudioUnderruns - was.AudioUnderruns);
        if (--_timerResCountdown <= 0)
        {
            _timerResMs = ProcessStats.TimerResolutionMs();
            _timerResCountdown = 60;
        }
        r.TimerResMs = _timerResMs;
        _runtime = now;
    }

    private static ushort Clamp16(long n) => (ushort)Math.Clamp(n, 0, ushort.MaxValue);
    private static int Clamp32(long n) => (int)Math.Clamp(n, 0, int.MaxValue);

    // The platform, each frame: whether the window is the foreground window.
    public static void SetForeground(bool foreground)
    {
        if (_inFrame) Record(_frame).Foreground = foreground ? (byte)1 : (byte)0;
    }

    // The audio thread: the device ran dry.
    public static void AudioUnderrun() => Interlocked.Increment(ref _audioUnderruns);

    // A main-thread Thread.Sleep (the frame limiter, an occluded window): asked and taken, in
    // Stopwatch ticks. The limiter sleeps after the frame: it goes to that frame.
    public static void NoteSleep(double askedMs, long tookTicks)
    {
        if (_frame == 0 || Environment.CurrentManagedThreadId != Graphics.MainThreadId) return;
        ref var r = ref Record(_frame);
        r.SleepAskedMs += (float)askedMs;
        r.SleepMs += Ms(tookTicks);
        Count(FrameCounter.Sleeps);
    }

    public static void Count(FrameCounter counter, int n = 1)
    {
        if (_frame == 0 || n <= 0) return;
        ref var c = ref Record(_frame).Counts[(int)counter];
        c = (ushort)Math.Min(ushort.MaxValue, c + n);
    }

    // Something that happened in the frame worth naming (a pipeline made for a shader, an asset
    // loaded): counted, and kept in a ring of the last EventLogSize with its name and time.
    // The name is a string that already exists (no formatting).
    public const int EventLogSize = 256;

    public struct FrameEvent
    {
        public long Frame;
        public FrameCounter Kind;
        public string? Name;
        public float Ms;
    }

    private static readonly FrameEvent[] _events = new FrameEvent[EventLogSize];
    private static long _eventTotal;

    public static long EventTotal => _eventTotal;

    public static void Note(FrameCounter kind, string? name, float ms = 0f, int count = 1)
    {
        Count(kind, count);
        ref var e = ref _events[(int)(_eventTotal % EventLogSize)];
        e.Frame = _frame;
        e.Kind = kind;
        e.Name = name;
        e.Ms = ms;
        _eventTotal++;
    }

    // The i-th newest event (0 newest), false past the ring.
    public static bool TryGetEvent(int i, out FrameEvent e)
    {
        if (i < 0 || i >= EventLogSize || i >= _eventTotal)
        {
            e = default;
            return false;
        }
        e = _events[(int)((_eventTotal - 1 - i) % EventLogSize)];
        return true;
    }

    // ------------------------------------------------------------ the driver

    // The frame the driver's work belongs to: set by Graphics on the thread that runs the
    // driver's frame, before it does.
    public static long DriverFrame
    {
        get => _driverFrame;
        set => _driverFrame = value;
    }

    public static void AddDriver(DriverStage stage, long ticks)
    {
        if (_driverFrame <= 0) return;
        Record(_driverFrame).Driver[(int)stage] += Ms(ticks);
    }

    // A wait's start: the wall clock and the thread's cycles (the waits' CPU is kept apart, so
    // what is left of the frame's CPU time is its work).
    public static long BeginWait(out ulong cycles)
    {
        cycles = ThreadCpu.Cycles();
        return Stopwatch.GetTimestamp();
    }

    public static void EndWait(DriverStage stage, long startTicks, ulong startCycles)
    {
        var now = Stopwatch.GetTimestamp();
        if (_driverFrame <= 0) return;
        Record(_driverFrame).Driver[(int)stage] += Ms(now - startTicks);
        if (Environment.CurrentManagedThreadId == Graphics.MainThreadId)
            _waitCycles += ThreadCpu.Cycles() - startCycles;
    }

    public static void SetRenderTimes(long frame, float renderWaitMs, float renderThreadMs)
    {
        if (frame <= 0 || frame <= _frame - RingSize) return;
        ref var r = ref Record(frame);
        if (r.Frame != frame) return;
        r.RenderWaitMs += renderWaitMs;
        r.RenderThreadMs = renderThreadMs;
    }

    public static void SetPresentCounts(uint presentCount, uint syncRefreshCount)
    {
        if (_driverFrame <= 0) return;
        ref var r = ref Record(_driverFrame);
        r.PresentCount = presentCount;
        r.SyncRefreshCount = syncRefreshCount;
    }

    private static long _lastGpuEnd;
    private static ulong _lastGpuFrequency;

    // A frame's timestamps, in the order the GPU wrote them: stamp i begins sections[i] (the
    // last stamp ends the frame, its section is ignored). frequency: stamps per second.
    // gpuStartTicks: the first stamp in Stopwatch ticks, 0 if the driver can't tell; submitTicks:
    // when the frame was submitted.
    public static void ReportGpu(long frame, ReadOnlySpan<ulong> stamps, ReadOnlySpan<byte> sections, ulong frequency, long gpuStartTicks, long submitTicks)
    {
        if (frame <= 0 || frame <= _frame - RingSize) return;
        ref var r = ref Record(frame);
        if (r.Frame != frame) return;
        if (stamps.Length < 2 || frequency == 0)
        {
            r.GpuState = 2;
            return;
        }
        var msPerStamp = 1000.0 / frequency;
        var first = stamps[0];
        var last = stamps[^1];
        if (last < first)
        {
            r.GpuState = 2;
            return;
        }
        r.GpuMs = (float)((last - first) * msPerStamp);
        r.GpuIdleMs = _lastGpuEnd != 0 && _lastGpuFrequency == frequency && first >= (ulong)_lastGpuEnd
            ? (float)((first - (ulong)_lastGpuEnd) * msPerStamp) : 0f;
        _lastGpuEnd = (long)last;
        _lastGpuFrequency = frequency;
        for (var i = 0; i + 1 < stamps.Length; i++)
        {
            var section = sections[i];
            if (section >= MaxGpuSections) section = SectionScene;
            var d = stamps[i + 1] >= stamps[i] ? (stamps[i + 1] - stamps[i]) * msPerStamp : 0.0;
            r.Gpu[section] += (float)d;
        }
        r.GpuLatencyMs = gpuStartTicks != 0 && submitTicks != 0 ? Ms(gpuStartTicks - submitTicks) : -1f;
        r.GpuState = 1;
    }

    // The driver can't time the frame on the GPU (no timestamps, a lost device).
    public static void ReportNoGpu(long frame)
    {
        if (frame <= 0 || frame <= _frame - RingSize) return;
        ref var r = ref Record(frame);
        if (r.Frame == frame && r.GpuState == 0) r.GpuState = 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Ms(long ticks) => (float)(ticks * _msPerTick);
}

// What the driver knows of its swap chain and the display (FrameProfiler.Present).
public struct PresentInfo
{
    public bool Known;
    public bool FlipModel;
    public bool TearingSupported;   // DXGI_FEATURE_PRESENT_ALLOW_TEARING
    public bool Tearing;            // presents with ALLOW_TEARING (vsync off)
    public bool VSync;
    public bool Waitable;           // a frame-latency waitable object
    public int BufferCount;
    public int FramesInFlight;
    public int MaxFrameLatency;     // 0: the system's default
    public int Composition;         // -1 unknown, 0 composed (DWM), 1 overlay (independent flip / MPO), 2 none, 3 failed
    public float RefreshHz;         // from the statistics: sync time over sync refreshes
    public uint PresentCalls;       // Present calls the swap chain counted (GetLastPresentCount)
    public uint PresentCount;       // frames that reached the display (statistics)
    public uint PresentRefreshCount;
    public uint SyncRefreshCount;
    public long SyncQpc;
    public int StatsFailures;       // GetFrameStatistics without numbers (disjoint, not yet)
    public bool MediaStats;         // the statistics come from IDXGISwapChainMedia (which says how frames are shown)
    public int StatsHr;             // the last statistics call's HRESULT
    public bool Occluded;           // Present said the window can't be seen (the driver then paces frames itself)

    public readonly string CompositionName => Composition switch
    {
        0 => "composed",
        1 => "overlay",
        2 => "none",
        3 => "failed",
        _ => "unknown",
    };
}
