//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  --screenshot <png> [--screenshot-after <s>] (non-shipping): saves one frame, read back from
//  the graphics driver (Graphics.CaptureFrameAsync, UI included, full size), <s> seconds after
//  the process starts (default 5). Made for machines where nothing can reach the diagnostics pipe,
//  such as a Mac driven over ssh. Several shots: --screenshot a.png,b.png --screenshot-after 5,12;
//  one without a time comes two seconds after the one before. A game with options of its own for
//  its pictures sets each up in `before`; one that quits after them waits for Done.
//
//  Tooling, so it allocates: a background thread waits and asks for the capture, which the
//  render loop fulfils as for the diag "frame" command.
//

namespace NoZ.Diagnostics;

public static class ScreenshotArg
{
    // No picture is still to come.
    public static bool Done => _done;
    private static volatile bool _done = true;

    // before: called with each picture's number (from 0) when its time has come, on this file's own
    // thread; the frame is taken once it returns, so it waits as long as what it set takes to show.
    public static void Init(string[] args, Action<int>? before = null)
    {
        var plan = Plan(args);
        if (plan.Length == 0)
            return;
        _done = false;
        var thread = new Thread(() => Run(plan, before)) { IsBackground = true, Name = "screenshot" };
        thread.Start();
    }

    // The pictures asked for, each with its seconds after the start; none without --screenshot.
    public static (string Path, double At)[] Plan(string[] args)
    {
        string? paths = null;
        string? afters = null;
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == "--screenshot") paths = args[i + 1];
            else if (args[i] == "--screenshot-after") afters = args[i + 1];
        }
        if (paths == null)
            return [];

        var shots = paths.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var times = (afters ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var plan = new (string Path, double At)[shots.Length];
        var last = 5.0;
        for (var i = 0; i < shots.Length; i++)
        {
            if (i < times.Length && double.TryParse(times[i], System.Globalization.CultureInfo.InvariantCulture, out var at))
                last = at;
            else if (i > 0 && i >= times.Length)
                last += 2.0;
            plan[i] = (System.IO.Path.GetFullPath(shots[i]), last);
        }
        return plan;
    }

    private static void Run((string Path, double At)[] plan, Action<int>? before)
    {
        var start = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < plan.Length; i++)
        {
            var (path, at) = plan[i];
            var wait = at - start.Elapsed.TotalSeconds;
            if (wait > 0)
                Thread.Sleep(TimeSpan.FromSeconds(wait));
            try
            {
                before?.Invoke(i);
                var frame = Graphics.CaptureFrameAsync().GetAwaiter().GetResult();
                var png = DiagPng.Encode(frame.Pixels, frame.Width, frame.Height);
                var dir = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, png);
                Log.Info($"screenshot: saved {path} ({frame.Width}x{frame.Height}) at {start.Elapsed.TotalSeconds:0.0} s, frame {Time.FrameCount}, {Time.FrameCount / start.Elapsed.TotalSeconds:0} fps on average");
            }
            catch (Exception e)
            {
                Log.Error($"screenshot: {path}: {e.Message}");
            }
        }
        _done = true;
    }
}
