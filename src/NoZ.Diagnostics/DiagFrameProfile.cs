//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The frame profiler (FrameProfiler) as JSON, for 'perf' (its "profile" block) and 'perflog':
//  percentiles of every phase, driver stage and GPU section over the last frames, the swap
//  chain and the display, the spike log with each spike's cause and what happened in its frame,
//  the named events (pipelines, assets), and the verdict. Allocates (diagnostics).
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

internal static class DiagFrameProfile
{
    public static void Register()
    {
        FrameProfiler.WatchGpuShare = true;
        Diag.AddCommand("perflog", "{path?: file, stop?: bool} Write every frame's profile (FrameProfiler) to a CSV file (start with path, stop with stop:true; also --perf-log <file>): {logging, path, lines, dropped}.",
            static r =>
            {
                if (r.GetBool("stop", false))
                    FrameProfiler.StopLog();
                else if (r.Has("path"))
                {
                    var path = r.RequireString("path");
                    if (!Path.IsPathFullyQualified(path))
                        throw new DiagArgException("'path' must be absolute");
                    FrameProfiler.StartLog(path);
                }
                r.Reply(LogState());
            });

        Diag.AddCommand("hitches", $"The frames of {FrameProfiler.HitchMs} ms and more since the start (and over the spike rule), the newest {FrameProfiler.HitchLogSize}, newest first: {{total, overMs, log [{{agoS, frame, frameMs, cause, causeMs, gpuMs, preemptMs, events, made [names], parts, ...}}]}}. An F11 note carries them.",
            static r => r.Reply(Hitches()));

        Diag.AddCommand("perfspikes", "{factor?: x (2), minMs?: ms (0.5), reset?: bool} The spike rule: a frame over max(factor x the median frame, median + minMs) is a spike; reset clears the spike log. Replies the rule and the log's counts by cause.",
            static r =>
            {
                if (r.Has("factor")) FrameProfiler.SpikeFactor = r.GetFloat("factor", 2f, 1.1f, 100f);
                if (r.Has("minMs")) FrameProfiler.SpikeMinMs = r.GetFloat("minMs", 0.5f, 0f, 1000f);
                if (r.GetBool("reset", false)) FrameProfiler.ResetSpikes();
                var byCause = new JsonObject();
                for (var c = FrameComponent.Frame; c < FrameComponent.Count; c++)
                    if (FrameProfiler.SpikeCount(c) > 0) byCause[FrameProfiler.ComponentName(c)] = FrameProfiler.SpikeCount(c);
                r.Reply(new JsonObject
                {
                    ["factor"] = FrameProfiler.SpikeFactor,
                    ["minMs"] = FrameProfiler.SpikeMinMs,
                    ["spikes"] = FrameProfiler.SpikeTotal,
                    ["finalFrames"] = FrameProfiler.FinalFrames,
                    ["byCause"] = byCause,
                });
            });
    }

    public static JsonObject LogState() => new()
    {
        ["logging"] = FrameProfiler.Logging,
        ["path"] = FrameProfiler.LogPath,
        ["lines"] = FrameProfiler.LogLines,
        ["dropped"] = FrameProfiler.LogDropped,
    };

    // The last `frames` final frames (at most the ring).
    public static JsonObject Summarize(int frames)
    {
        var last = FrameProfiler.LastFinalFrame;
        var list = new List<FrameRecord>(frames);
        for (var f = last; f > 0 && list.Count < frames; f--)
        {
            if (!FrameProfiler.TryGet(f, out var r) || r.Final == 0) break;
            list.Add(r);
        }
        list.Reverse();
        var result = new JsonObject { ["frames"] = list.Count };
        if (list.Count == 0) return result;
        var first = list[0].Frame;

        var gpu = list.Where(r => r.GpuState == 1).ToList();
        result["gpuFrames"] = gpu.Count;
        result["gpuTiming"] = FrameProfiler.GpuTiming;
        result["gpuSections"] = FrameProfiler.GpuMarks;

        // The verdict, from the same means the overlay uses.
        var windowMs = list.Sum(r => r.FrameMs);
        FrameProfiler.Summarize(windowMs + 0.01f, out var s);
        var verdict = FrameProfiler.VerdictText(in s);
        var spikePct = s.Frames > 0 ? Math.Round(100.0 * s.Spikes / s.Frames, 2) : 0;
        result["verdict"] = s.Spiky
            ? $"{verdict}; spiky ({spikePct}% of frames over the spike threshold), mostly {FrameProfiler.ComponentName(s.SpikeCause)} ({s.SpikeCauseCount} of {s.Spikes})"
            : verdict;
        result["bound"] = FrameProfiler.VerdictName(s.Verdict);
        result["mainPhase"] = FrameProfiler.ComponentName(s.MainPhase);

        result["frameMs"] = Stats(list.Select(r => r.FrameMs));
        result["cpuWorkMs"] = Stats(list.Select(r => r.CpuWorkMs));
        result["cpuMs"] = Stats(list.Select(r => r.CpuMs));
        result["preemptMs"] = Stats(list.Select(r => r.PreemptMs));
        result["waitMs"] = Stats(list.Select(r => r.WaitMs));
        result["gcPauseMs"] = Stats(list.Select(r => r.GcPauseMs));
        if (gpu.Count > 0)
        {
            result["gpuMs"] = Stats(gpu.Select(r => r.GpuMs));
            // gpuMs holds the turns of other programs too: what the card did for this one, and the others' share.
            var shared = gpu.Where(r => r.GpuOthers >= 0).ToList();
            if (shared.Count > 0)
            {
                result["gpuOwnMs"] = Stats(shared.Select(r => r.GpuOwnMs));
                result["gpuOthers"] = Stats(shared.Select(r => r.GpuOthers));
            }
            result["gpuIdleMs"] = Stats(gpu.Select(r => r.GpuIdleMs));
            var latency = gpu.Where(r => r.GpuLatencyMs >= 0).Select(r => r.GpuLatencyMs).ToList();
            if (latency.Count > 0) result["gpuLatencyMs"] = Stats(latency);
            var sections = new JsonObject();
            for (var g = 0; g < FrameProfiler.SectionCount; g++)
            {
                var values = gpu.Select(r => r.Gpu[g]).ToList();
                if (values.Any(v => v > 0)) sections[FrameProfiler.SectionName(g)] = Stats(values);
            }
            result["gpu"] = sections;
        }

        var phases = new JsonObject();
        for (var p = CpuPhase.Between; p < CpuPhase.Count; p++)
        {
            var values = list.Select(r => r.Cpu[(int)p]).ToList();
            if (values.Any(v => v > 0)) phases[FrameProfiler.PhaseName(p)] = Stats(values);
        }
        result["cpu"] = phases;
        result["submitWorkMs"] = Stats(list.Select(r => r.SubmitWorkMs));

        var stages = new JsonObject();
        for (var d = DriverStage.Record; d < DriverStage.Count; d++)
        {
            var values = list.Select(r => r.Driver[(int)d]).ToList();
            if (values.Any(v => v > 0)) stages[FrameProfiler.StageName(d)] = Stats(values);
        }
        if (Graphics.HasRenderThread)
        {
            stages["renderWait"] = Stats(list.Select(r => r.RenderWaitMs));
            stages["renderThread"] = Stats(list.Select(r => r.RenderThreadMs));
        }
        result["driver"] = stages;

        var counters = new JsonObject();
        for (var c = FrameCounter.Pso; c < FrameCounter.Count; c++)
        {
            var total = list.Sum(r => (long)r.Counts[(int)c]);
            if (total > 0)
                counters[FrameProfiler.CounterName(c)] = new JsonObject { ["total"] = total, ["frames"] = list.Count(r => r.Counts[(int)c] > 0) };
        }
        result["counters"] = counters;
        result["eCoreFrames"] = list.Count(r => r.ECore != 0);
        result["thread"] = new JsonObject
        {
            ["cpuClock"] = ThreadCpu.Available,
            ["hybrid"] = ThreadCpu.Hybrid,
            ["powerThrottlingOff"] = ThreadCpu.PowerThrottlingOff,
            ["renderThread"] = Graphics.HasRenderThread,
        };

        result["runtime"] = Runtime(list);
        result["present"] = Present(list);
        result["spikes"] = Spikes(first, s);
        result["events"] = Events(first);
        result["log"] = LogState();
        return result;
    }

    // What the runtime and the system did over the window, every frame accounted: GC, managed
    // allocations by thread, JIT, thread pool, lock contention, page faults, sleeps, the timer
    // resolution and the window's foreground state. Each "frames" is how many frames had any.
    private static JsonObject Runtime(List<FrameRecord> list)
    {
        JsonObject Bytes(Func<FrameRecord, int> f) => new() { ["total"] = list.Sum(r => (long)f(r)), ["frames"] = list.Count(r => f(r) > 0), ["max"] = list.Max(f) };
        JsonObject Counted(FrameCounter c) => new() { ["total"] = list.Sum(r => (long)r.Counts[(int)c]), ["frames"] = list.Count(r => r.Counts[(int)c] > 0), ["max"] = list.Max(r => (int)r.Counts[(int)c]) };
        var pauses = list.Where(r => r.GcPauseMs > 0).Select(r => r.GcPauseMs).ToList();
        var sleeps = list.Where(r => r.SleepMs > 0).ToList();
        return new JsonObject
        {
            ["gc"] = new JsonObject
            {
                ["gen0"] = Counted(FrameCounter.Gc0),
                ["gen1"] = Counted(FrameCounter.Gc1),
                ["gen2"] = Counted(FrameCounter.Gc2),
                ["pauseMs"] = new JsonObject { ["total"] = Round(pauses.Sum()), ["frames"] = pauses.Count, ["max"] = Round(pauses.Count > 0 ? pauses.Max() : 0) },
            },
            ["allocBytes"] = new JsonObject
            {
                ["game"] = Bytes(r => r.GameAllocBytes),       // main thread, outside diagnostics: should be 0
                ["diag"] = Bytes(r => r.DiagAllocBytes),       // main thread serving diagnostics requests
                ["pipe"] = Bytes(r => r.PipeAllocBytes),       // the diagnostics pipe thread
                ["render"] = Bytes(r => r.RenderAllocBytes),
                ["other"] = Bytes(r => r.OtherAllocBytes),     // every other thread (~8 KB granular)
            },
            ["jit"] = new JsonObject
            {
                ["methods"] = Counted(FrameCounter.Jit),
                ["ms"] = Round(list.Sum(r => r.JitMs)),
                ["nativeAot"] = !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported,
            },
            ["threadPoolItems"] = Counted(FrameCounter.ThreadPool),
            ["lockContentions"] = Counted(FrameCounter.Contention),
            ["pageFaults"] = Counted(FrameCounter.PageFaults),
            ["ctxSwitches"] = OperatingSystem.IsMacOS() ? Counted(FrameCounter.CtxSwitches) : "n/a on Windows: see preemptMs (wall minus CPU time)",
            ["audioUnderruns"] = Counted(FrameCounter.AudioUnderruns),
            ["ragdollSteps"] = Counted(FrameCounter.RagdollSteps),
            ["sleeps"] = new JsonObject
            {
                ["frames"] = sleeps.Count,
                ["askedMs"] = Round(sleeps.Sum(r => r.SleepAskedMs)),
                ["tookMs"] = Round(sleeps.Sum(r => r.SleepMs)),
                ["worstOverMs"] = Round(sleeps.Count > 0 ? sleeps.Max(r => r.SleepMs - r.SleepAskedMs) : 0),
            },
            ["timerResolutionMs"] = Round(list[^1].TimerResMs),
            ["foregroundFrames"] = list.Count(r => r.Foreground != 0),
            ["backgroundFrames"] = list.Count(r => r.Foreground == 0),
            ["preemptedFrames"] = list.Count(r => r.PreemptMs >= 0.25f),
        };
    }

    private static JsonObject Present(List<FrameRecord> list)
    {
        var p = FrameProfiler.Present;
        var o = new JsonObject
        {
            ["known"] = p.Known,
            ["vsync"] = p.VSync,
            ["tearingSupported"] = p.TearingSupported,
            ["tearing"] = p.Tearing,
            ["flipModel"] = p.FlipModel,
            ["waitable"] = p.Waitable,
            ["maxFrameLatency"] = p.MaxFrameLatency == 0 ? "default" : p.MaxFrameLatency.ToString(),
            ["bufferCount"] = p.BufferCount,
            ["framesInFlight"] = p.FramesInFlight,
            ["composition"] = p.CompositionName,
            ["occluded"] = p.Occluded,
            ["mediaStats"] = p.MediaStats,
            ["statsHr"] = $"0x{p.StatsHr:X8}",
            ["refreshHz"] = Math.Round(p.RefreshHz, 2),
            ["statsFailures"] = p.StatsFailures,
        };
        // What reached the display over the window (DXGI statistics): frames shown, refreshes.
        var counted = list.Where(r => r.PresentCount != 0).ToList();
        if (counted.Count >= 2)
        {
            var shown = counted[^1].PresentCount - counted[0].PresentCount;
            var refreshes = counted[^1].SyncRefreshCount - counted[0].SyncRefreshCount;
            var presented = counted.Count - 1;
            o["window"] = new JsonObject
            {
                ["presented"] = presented,
                ["shown"] = shown,
                ["refreshes"] = refreshes,
                ["notShown"] = Math.Max(0, presented - (int)shown),          // replaced before a refresh took them (vsync off) or dropped
                ["refreshesWithoutNewFrame"] = Math.Max(0, (int)refreshes - (int)shown),  // vsync on: missed refreshes
            };
            // More frames shown than refreshes: torn onto the display, so not composed by DWM
            // (independent flip or an overlay plane). IDXGISwapChainMedia, which would say, is
            // not offered for this swap chain.
            o["path"] = !p.VSync && shown > refreshes + refreshes / 10
                ? "independent flip / overlay (frames torn onto the display)"
                : p.VSync ? "vsync (composed or independent: DXGI does not say)" : "composed or capped (no more frames shown than refreshes)";
        }
        return o;
    }

    private static JsonObject Spikes(long firstFrame, in FrameSummary s)
    {
        var o = new JsonObject
        {
            ["count"] = s.Spikes,
            ["share"] = s.Frames > 0 ? Math.Round((double)s.Spikes / s.Frames, 4) : 0,
            ["rule"] = $"frame > max({FrameProfiler.SpikeFactor} x median, median + {FrameProfiler.SpikeMinMs} ms)",
            ["medianFrameMs"] = Round(FrameProfiler.Baseline(FrameComponent.Frame)),
        };
        var byCause = new Dictionary<string, int>();
        var log = new JsonArray();
        for (var i = 0; FrameProfiler.TryGetSpike(i, out var spike); i++)
        {
            if (spike.Frame < firstFrame) break;
            var cause = FrameProfiler.ComponentName(spike.Cause);
            byCause[cause] = byCause.GetValueOrDefault(cause) + 1;
            if (log.Count >= 40) continue;
            var events = EventList(spike.Events);
            var entry = new JsonObject
            {
                ["frame"] = spike.Frame,
                ["frameMs"] = Round(spike.FrameMs),
                ["baseMs"] = Round(spike.BaseMs),
                ["cause"] = cause,
                ["causeMs"] = Round(spike.CauseMs),
                ["gpuMs"] = Round(spike.GpuMs),
                ["preemptMs"] = Round(spike.PreemptMs),
                ["events"] = events,
            };
            if (spike.Cause == FrameComponent.GpuWait && spike.GpuMs >= 0)
                entry["gpuWaitOn"] = spike.GpuMs < 0.5f * spike.CauseMs
                    ? "GPU work outside the game (other processes, the compositor) or the display holding buffers"
                    : "the game's own GPU work";
            // The frame's phases, while it is still in the ring.
            if (FrameProfiler.TryGet(spike.Frame, out var r)) AddParts(entry, in r);
            log.Add((JsonNode)entry);
        }
        var causes = new JsonObject();
        foreach (var (k, v) in byCause.OrderByDescending(kv => kv.Value)) causes[k] = v;
        o["byCause"] = causes;
        o["log"] = log;
        return o;
    }

    // The frame's phases, and what else of it was not nothing.
    private static void AddParts(JsonObject entry, in FrameRecord r)
    {
        var parts = new JsonObject();
        for (var c = FrameComponent.Between; c < FrameComponent.Count; c++)
        {
            var v = FrameProfiler.Component(in r, c);
            if (v >= 0.05f) parts[FrameProfiler.ComponentName(c)] = Round(v);
        }
        entry["parts"] = parts;
        if (r.GpuState == 1)
        {
            entry["gpuIdleMs"] = Round(r.GpuIdleMs);
            if (r.GpuLatencyMs >= 0) entry["gpuLatencyMs"] = Round(r.GpuLatencyMs);
        }
        if (r.GcPauseMs > 0) entry["gcPauseMs"] = Round(r.GcPauseMs);
        if (r.GameAllocBytes + r.DiagAllocBytes + r.PipeAllocBytes + r.RenderAllocBytes + r.OtherAllocBytes > 0)
            entry["allocBytes"] = new JsonObject { ["game"] = r.GameAllocBytes, ["diag"] = r.DiagAllocBytes, ["pipe"] = r.PipeAllocBytes, ["render"] = r.RenderAllocBytes, ["other"] = r.OtherAllocBytes };
        if (r.JitMs > 0) entry["jitMs"] = Round(r.JitMs);
        if (r.JitMainMs > 0) entry["jitMainMs"] = Round(r.JitMainMs);
        if (r.SleepMs > 0) entry["sleep"] = new JsonObject { ["askedMs"] = Round(r.SleepAskedMs), ["tookMs"] = Round(r.SleepMs) };
        entry["foreground"] = r.Foreground != 0;
    }

    // The hitches since the start, newest first: the F11 note's too.
    private static JsonObject Hitches()
    {
        var log = new JsonArray();
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        for (var i = 0; FrameProfiler.TryGetHitch(i, out var h); i++)
        {
            ref readonly var r = ref h.Frame;
            var made = new JsonArray();
            for (var e = 0; FrameProfiler.TryGetEvent(e, out var ev); e++)
                if (ev.Frame == r.Frame) made.Add((JsonNode)$"{FrameProfiler.CounterName(ev.Kind)} {ev.Name} {Round(ev.Ms)}");
            var entry = new JsonObject
            {
                ["agoS"] = Math.Round((now - r.StartTicks) / (double)System.Diagnostics.Stopwatch.Frequency, 1),
                ["frame"] = r.Frame,
                ["frameMs"] = Round(r.FrameMs),
                ["cause"] = FrameProfiler.ComponentName(h.Cause),
                ["causeMs"] = Round(h.CauseMs),
                ["gpuMs"] = r.GpuState == 1 ? Round(r.GpuMs) : -1,
                ["preemptMs"] = Round(r.PreemptMs),
                ["events"] = EventList(FrameProfiler.Events(in r)),
                ["made"] = made,
            };
            AddParts(entry, in r);
            log.Add((JsonNode)entry);
        }
        return new JsonObject { ["total"] = FrameProfiler.HitchTotal, ["overMs"] = FrameProfiler.HitchMs, ["log"] = log };
    }

    private static JsonArray EventList(ulong events)
    {
        var a = new JsonArray();
        for (var bit = 0; bit <= FrameSpike.LastFlag; bit++)
            if ((events & (1ul << bit)) != 0) a.Add((JsonNode)JsonValue.Create(FrameProfiler.EventName(bit)));
        return a;
    }

    private static JsonArray Events(long firstFrame)
    {
        var a = new JsonArray();
        for (var i = 0; FrameProfiler.TryGetEvent(i, out var e); i++)
        {
            if (e.Frame < firstFrame) break;
            a.Add((JsonNode)new JsonObject
            {
                ["frame"] = e.Frame,
                ["kind"] = FrameProfiler.CounterName(e.Kind),
                ["name"] = e.Name,
                ["ms"] = Round(e.Ms),
            });
        }
        return a;
    }

    private static JsonObject Stats(IEnumerable<float> source)
    {
        var values = source.ToArray();
        Array.Sort(values);
        return new JsonObject
        {
            ["mean"] = Round(values.Length > 0 ? values.Average() : 0),
            ["p50"] = Round(At(values, 0.50)),
            ["p95"] = Round(At(values, 0.95)),
            ["p99"] = Round(At(values, 0.99)),
            ["max"] = Round(values.Length > 0 ? values[^1] : 0),
        };
    }

    private static double At(float[] sorted, double p)
    {
        if (sorted.Length == 0) return 0;
        var i = (int)Math.Ceiling(p * sorted.Length) - 1;
        return sorted[Math.Clamp(i, 0, sorted.Length - 1)];
    }

    private static double Round(double ms) => Math.Round(ms, 3);
}
