//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The command "framestrip <dir> <count> <every ms> [delay ms]" (a game hands its lines to TryCommand):
//  captures count frames every <every ms> on a
//  background thread (Graphics.CaptureFrameAsync, as the screenshot command) and writes them as
//  <dir>/strip_NN.png once all are taken, so motion a still hides (a hit reaction, a burst) can
//  be looked at frame by frame. Tooling: it allocates.
//

namespace NoZ.Diagnostics;

public static class FrameStrip
{
    private static volatile bool _running;

    public static bool TryCommand(string line, out string reply)
    {
        reply = "";
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts[0] != "framestrip")
            return false;
        if (parts.Length < 4 || !int.TryParse(parts[2], out var count) || !int.TryParse(parts[3], out var every) || count < 1 || count > 120)
        {
            reply = "usage: framestrip <dir> <count 1..120> <every ms> [delay ms]";
            return true;
        }
        var delay = parts.Length > 4 && int.TryParse(parts[4], out var d) ? d : 0;
        if (_running)
        {
            reply = "framestrip: one is running";
            return true;
        }
        var dir = Path.GetFullPath(parts[1]);
        _running = true;
        var thread = new Thread(() => Run(dir, count, every, delay)) { IsBackground = true, Name = "framestrip" };
        thread.Start();
        reply = $"framestrip: {count} frames every {every} ms into {dir} (after {delay} ms)";
        return true;
    }

    private static void Run(string dir, int count, int every, int delay)
    {
        try
        {
            if (delay > 0) Thread.Sleep(delay);
            var frames = new (byte[] Pixels, int Width, int Height, double At, int Frame)[count];
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < count; i++)
            {
                var wait = i * every - clock.Elapsed.TotalMilliseconds;
                if (wait > 0) Thread.Sleep(TimeSpan.FromMilliseconds(wait));
                var f = Graphics.CaptureFrameAsync().GetAwaiter().GetResult();
                frames[i] = (f.Pixels, f.Width, f.Height, clock.Elapsed.TotalMilliseconds, Time.FrameCount);
            }
            Directory.CreateDirectory(dir);
            var times = "";
            for (var i = 0; i < count; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, $"strip_{i:00}.png"), DiagPng.Encode(frames[i].Pixels, frames[i].Width, frames[i].Height));
                times += $" {frames[i].At:0}";
            }
            Log.Info($"framestrip: {count} frames into {dir} at ms{times}");
        }
        catch (Exception e)
        {
            Log.Error($"framestrip: {e.Message}");
        }
        finally
        {
            _running = false;
        }
    }
}
