//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Engine built-in commands: about, help, quit, log, errors, frame, perf, allocs.
//

using System.Text.Json.Nodes;

namespace NoZ.Diagnostics;

internal static class DiagBuiltins
{
    public static void Register()
    {
        Diag.AddCommand("about", "Process info: pid, exe, cwd, role, pipe, frame, uptime, active driven features, window {background, focused, foreground}, build.",
            static r => r.Reply(Diag.About()));

        Diag.AddCommand("help", "List commands: [{name, help}].",
            static r => r.Reply(Diag.Commands.Help()));

        Diag.AddCommand("quit", "Reply, then exit cleanly at the end of the frame.",
            static r =>
            {
                r.Reply(new JsonObject { ["quitting"] = true });
                Diag.RequestQuit("quit command");
            });

        Diag.AddCommand("log", "{since?: seq, max?: n (200)} Recent log lines: {lines:[{seq, level, text}], next}. Without since: the newest max lines.",
            static r => r.Reply(Query(r, warningsOnly: false)));

        Diag.AddCommand("errors", "{since?: seq, max?: n (200)} Like log, warnings and errors only.",
            static r => r.Reply(Query(r, warningsOnly: true)));

        Diag.AddCommand("frame", "{path: absolute .png, width?: px (640)} Capture the next rendered frame, downscaled to width keeping aspect: {path, width, height}.",
            Frame);

        Diag.AddCommand("perf", "{frames?: n (120)} Sample the next n frames: frame time p50/p95/p99/max ms, fps, game-span ms, managed bytes/frame (game span only), GC counts; profile (FrameProfiler over the last n frames, at most 2040): verdict (GPU-/CPU-bound, vsync/present-limited, spiky and why), cpu phases, driver stages (record, execute, present, fenceWait, acquire), cpuWork/preempt/wait, gpu ms/idle/latency and sections, counters (pso, shader, texture, assetLoad, serverTicks, snapshots, gc...), present (swap chain, composition, refresh, shown/not shown), spikes {count, byCause, log[frame, frameMs, cause, causeMs, events, parts]}, events (pipelines and assets made, by name).",
            static r =>
            {
                var frames = r.GetInt("frames", 120, 1, DiagPerf.MaxWindow);
                DiagPerf.Start(r, frames);
            });

        Diag.AddCommand("allocs", "What --alloc-check has counted: on, frames (looked at so far: none while the application starts), allocating (how many of them allocated), bytes.",
            static r => r.Reply(DiagAllocs.Json()));

        DiagFrameProfile.Register();
        DiagJit.Register();
    }

    private static JsonObject Query(DiagRequest r, bool warningsOnly)
    {
        long? since = r.Has("since") ? r.GetLong("since", 0) : null;
        var max = r.GetInt("max", 200, 1, DiagLog.Capacity);
        return DiagLog.Query(since, max, warningsOnly);
    }

    private static void Frame(DiagRequest r)
    {
        var path = r.RequireString("path");
        if (!Path.IsPathFullyQualified(path))
            throw new DiagArgException("'path' must be absolute");
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            throw new DiagArgException("'path' must end in .png");
        var width = r.GetInt("width", 640, 16, 8192);
        var requestedFrame = Time.FrameCount;

        DiagPerf.Captures++;
        Graphics.CaptureFrameAsync().ContinueWith(task =>
        {
            if (task.IsFaulted)
            {
                r.Fail($"capture failed: {task.Exception!.InnerException?.Message}");
                return;
            }
            try
            {
                var frame = task.Result;
                var pixels = DiagPng.Downscale(frame.Pixels, frame.Width, frame.Height, width, out var w, out var h);
                var png = DiagPng.Encode(pixels, w, h);
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, png);
                r.Reply(new JsonObject
                {
                    ["path"] = path,
                    ["width"] = w,
                    ["height"] = h,
                    ["sourceWidth"] = frame.Width,
                    ["sourceHeight"] = frame.Height,
                    ["requestedAtFrame"] = requestedFrame,
                    // The frame is drawn offscreen and still presented, so no frame is lost.
                    ["costFrame"] = false,
                });
            }
            catch (Exception e)
            {
                r.Fail($"writing {path}: {e.Message}");
            }
        }, TaskScheduler.Default);
    }
}
