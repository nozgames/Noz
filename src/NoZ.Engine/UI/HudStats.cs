//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The stats a player can turn on, top left, for every game. Which mode is on, the key that changes it and
//  where it is remembered are the game's.
//
//    Slim      one row: FPS (tinted: Good >= 120, white, Warn < 60, Critical < 30), frame ms and
//              the ping (HOST on the host, whose own client is on loopback)
//    Detailed  the slim row, then the frame time's 1% low and max over the last second; where the frame
//              went (FrameProfiler, the last second): the main thread's work, the GPU's time and the
//              waits (Present, the GPU fence), the verdict (CPU-BOUND / GPU-BOUND / VSYNC / PRESENT) with
//              what the spikes were if more than 1% of frames spiked, and a strip of the last BarCount
//              frames, each bar its frame time coloured by what it mostly was: blue the CPU, orange the
//              GPU, grey Present (the display), purple preempted (the machine took the core), red GC;
//              the main thread's and the render thread's ms (main = frame - its wait for the render
//              thread); the game's numbers (HudStatsNumbers); allocations this frame (AllocCheck); then
//              the game's own rows
//
//  A game calls Sample(mode) once a frame, always, and where it draws its HUD:
//
//      using (var stats = HudStats.Begin(mode, numbers, style))
//          stats.Row("ROOM", name);        // rows of its own, Detailed only; none: just Begin().Dispose()
//
//  The shown numbers refresh 4 times a second so they can be read. Allocates nothing.
//

using System.Diagnostics;
using System.Numerics;

namespace NoZ;

// How a game's stats look. Sizes are UI units.
public struct HudStatsStyle()
{
    public Font? Font = null;
    public Color OutlineColor = Color.Transparent;
    public float OutlineWidth = 0.22f;                      // of the big number; the rest is thinner
    public Color Good = new(0.45f, 0.95f, 0.4f, 1f);
    public Color Warn = new(1f, 0.78f, 0.18f, 1f);
    public Color Critical = new(1f, 0.24f, 0.20f, 1f);
    public float Top = 16f;                                 // from the screen's edges
    public float Left = 24f;
}

// What only the game knows.
public struct HudStatsNumbers
{
    public bool IsHost;
    public bool IsActive;               // false: still connecting
    public int ClientNum;
    public int Ping;                    // ms
    public int Snapshots;
    public int Entities;
    public float PredictionError;       // m, the last one
    public int PredictionMisses;
    public Vector3 Position;
    public Vector3 Velocity;            // m/s; along the ground is shown
}

public static class HudStats
{
    public const int Off = 0;
    public const int Slim = 1;
    public const int Detailed = 2;
    public const int ModeCount = 3;

    private const int RingSize = 1024;
    private const double RefreshMs = 250.0;
    private const double WindowMs = 1000.0;       // 1% low and max over this much

    private static readonly float[] _frameMs = new float[RingSize];
    private static readonly float[] _sorted = new float[RingSize];
    private static int _head;
    private static int _count;
    private static long _lastTicks;
    private static long _refreshTicks;

    // The period being summed (since the last refresh).
    private static int _periodFrames;
    private static double _periodMs;
    private static double _periodMainMs;
    private static double _periodRenderMs;

    // What is shown (refreshed RefreshMs apart).
    public static float Fps { get; private set; }
    public static float FrameMs { get; private set; }
    public static float LowFps { get; private set; }      // the slowest 1% of the last second's frames, as FPS
    public static float MaxMs { get; private set; }
    public static float MainMs { get; private set; }
    public static float RenderMs { get; private set; }
    public static int WindowFrames { get; private set; }
    public static FrameSummary Profile;                   // FrameProfiler over the last second (detailed only)

    // Where the box ended when last drawn, from the top of the screen (0 hidden; a little generous), for
    // what else a game has at the left edge.
    public static float Bottom { get; private set; }
    private const float SlimHeight = 34f;
    private const float RowHeight = 19f;
    private const float SlimGap = 3f;

    private const float LabelSize = 13f;
    private const float DetailedWidth = 252f;
    private const int BarCount = 120;
    private const float BarWidth = 2f;
    private const float BarHeight = 26f;

    private static readonly Color CpuBarColor = new(0.35f, 0.65f, 1f, 0.95f);
    private static readonly Color GpuBarColor = new(1f, 0.6f, 0.2f, 0.95f);
    private static readonly Color PresentBarColor = new(0.6f, 0.62f, 0.66f, 0.9f);
    private static readonly Color PreemptBarColor = new(0.75f, 0.4f, 1f, 0.95f);
    private static readonly Color GcBarColor = new(1f, 0.25f, 0.25f, 1f);

    private static readonly Color PlateColor = new(0.02f, 0.03f, 0.05f, 0.5f);
    private static readonly Color LabelColor = new(0.72f, 0.76f, 0.84f, 0.9f);
    private static readonly Color ValueColor = new(1f, 1f, 1f, 0.92f);

    private static HudStatsStyle _style = new();
    private static int _rows;

    public static ReadOnlySpan<char> ModeName(int mode) => mode switch
    {
        Slim => "slim",
        Detailed => "detailed",
        _ => "off",
    };

    public static bool TryParseMode(ReadOnlySpan<char> s, out int mode)
    {
        mode = s switch
        {
            "0" or "off" => Off,
            "1" or "slim" => Slim,
            "2" or "detailed" or "detail" or "full" => Detailed,
            _ => -1,
        };
        return mode >= 0;
    }

    // Once a frame, whatever the mode: the overlay has a second's history the moment it is turned on.
    public static void Sample(int mode)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastTicks == 0)
        {
            _lastTicks = now;
            _refreshTicks = now;
            return;
        }
        var ms = (float)((now - _lastTicks) * 1000.0 / Stopwatch.Frequency);
        _lastTicks = now;
        _frameMs[_head] = ms;
        _head = (_head + 1) % RingSize;
        if (_count < RingSize) _count++;

        _periodFrames++;
        _periodMs += ms;
        _periodMainMs += MathF.Max(0f, ms - Graphics.RenderWaitMilliseconds);
        _periodRenderMs += Graphics.RenderThreadMilliseconds;

        if ((now - _refreshTicks) * 1000.0 / Stopwatch.Frequency >= RefreshMs)
        {
            _refreshTicks = now;
            Refresh(mode);
        }
    }

    private static void Refresh(int mode)
    {
        if (_periodFrames > 0 && _periodMs > 0)
        {
            Fps = (float)(_periodFrames * 1000.0 / _periodMs);
            FrameMs = (float)(_periodMs / _periodFrames);
            MainMs = (float)(_periodMainMs / _periodFrames);
            RenderMs = (float)(_periodRenderMs / _periodFrames);
        }
        _periodFrames = 0;
        _periodMs = _periodMainMs = _periodRenderMs = 0;

        if (mode != Detailed)
            return;

        FrameProfiler.WatchGpuShare = true;
        FrameProfiler.Summarize((float)WindowMs, out Profile);

        // The last second's frames, newest first, into the scratch array; sorted, the slowest
        // 1% (at least one frame) averaged is the 1% low.
        var n = 0;
        var total = 0.0;
        var max = 0f;
        for (var k = 0; k < _count && total < WindowMs; k++)
        {
            var ms = _frameMs[(_head - 1 - k + RingSize) % RingSize];
            _sorted[n++] = ms;
            total += ms;
            if (ms > max) max = ms;
        }
        WindowFrames = n;
        MaxMs = max;
        if (n == 0)
        {
            LowFps = 0f;
            return;
        }
        // The worst 1% to the end (not Array.Sort: in native AOT it allocates a delegate a call).
        var worst = Math.Max(1, n / 100);
        FrameProfiler.Select(_sorted.AsSpan(0, n), n - worst);
        var sum = 0f;
        for (var k = n - worst; k < n; k++)
            sum += _sorted[k];
        var lowMs = sum / worst;
        LowFps = lowMs > 0f ? 1000f / lowMs : 0f;
    }

    private static Color FpsColor(float fps) =>
        fps >= 120f ? _style.Good : fps >= 60f ? ValueColor : fps >= 30f ? _style.Warn : _style.Critical;

    private static Color PingColor(int ping) =>
        ping < 80 ? ValueColor : ping < 150 ? _style.Warn : _style.Critical;

    // ------------------------------------------------------------------ draw

    // Draws them; the game's own rows go in before Dispose. Off: nothing.
    public static Rows Begin(int mode, in HudStatsNumbers numbers, in HudStatsStyle style)
    {
        if (mode == Off)
        {
            Bottom = 0f;
            return default;
        }

        _style = style;
        _rows = 0;
        UI.BeginContainer(new ContainerStyle
        {
            Size = Size2.Fit,
            MinWidth = mode == Detailed ? DetailedWidth : 0f,     // moving numbers don't make the box breathe
            Align = new Align2(Align.Min, Align.Min),
            Margin = new EdgeInsets(style.Top, style.Left, 0, 0),
            Padding = new EdgeInsets(3, 9, 5, 10),
            Background = PlateColor,
            BorderRadius = 7f,
        });
        UI.BeginColumn(new ContainerStyle { Size = Size2.Fit, Spacing = 1 });

        Span<char> buffer = stackalloc char[64];
        DrawSlim(numbers, buffer);
        if (mode == Detailed)
        {
            UI.Container(new ContainerStyle { Size = new Size2(Size.Fit, SlimGap) });
            DrawDetailed(numbers, buffer);
        }
        return new Rows(mode);
    }

    public readonly ref struct Rows
    {
        private readonly int _mode;
        internal Rows(int mode) => _mode = mode;

        public void Row(ReadOnlySpan<char> label, ReadOnlySpan<char> value)
        {
            if (_mode != Detailed) return;
            using (BeginRow())
            {
                Label(label);
                Value(value, ValueColor);
            }
        }

        public void Dispose()
        {
            if (_mode == Off) return;
            UI.EndColumn();
            UI.EndContainer();
            Bottom = _style.Top + SlimHeight + (_mode == Detailed ? 4f + RowHeight * _rows + BarHeight + 4f : 0f);
        }
    }

    private static void DrawSlim(in HudStatsNumbers n, Span<char> buffer)
    {
        using (UI.BeginRow(new ContainerStyle { Size = Size2.Fit, Spacing = 5 }))
        {
            var line = new TextLine(buffer);
            line.Add((int)MathF.Round(Fps));
            Cell(line.Text, 42f, Text(23, FpsColor(Fps), 0.8f));
            Label("FPS");
            Gap(4f);

            line = new TextLine(buffer);
            line.Add(FrameMs, "F1");
            Cell(line.Text, 32f, Text(16, ValueColor, 0.7f));
            Label("MS");
            Gap(6f);

            if (n.IsHost)
                Label("HOST");
            else
            {
                Label("PING");
                line = new TextLine(buffer);
                line.Add(n.Ping);
                UI.Text(line.Text, Text(16, PingColor(n.Ping), 0.7f) with { Align = new Align2(Align.Min, Align.Center) });
            }
        }
    }

    private static void DrawDetailed(in HudStatsNumbers n, Span<char> buffer)
    {
        using (BeginRow())
        {
            Label("1% LOW");
            var line = new TextLine(buffer);
            line.Add((int)MathF.Round(LowFps));
            Value(line.Text, FpsColor(LowFps));
            Gap(6f);
            Label("MAX");
            line = new TextLine(buffer);
            line.Add(MaxMs, "F1");
            line.Add(" ms");
            Value(line.Text, ValueColor);
        }

        DrawProfile(buffer);

        if (Graphics.HasRenderThread)
            using (BeginRow())
            {
                Label("MAIN");
                var line = new TextLine(buffer);
                line.Add(MainMs, "F1");
                line.Add(" ms");
                Value(line.Text, ValueColor);
                Gap(6f);
                Label("RENDER");
                line = new TextLine(buffer);
                line.Add(RenderMs, "F1");
                line.Add(" ms");
                Value(line.Text, ValueColor);
            }

        using (BeginRow())
        {
            var line = new TextLine(buffer);
            line.Add(n.IsHost ? "HOST #" : "CLIENT #");
            line.Add(n.ClientNum);
            if (!n.IsActive) line.Add(" CONNECTING");
            Value(line.Text, ValueColor);
            Gap(6f);
            Label("PING");
            line = new TextLine(buffer);
            line.Add(n.Ping);
            line.Add(" ms");
            Value(line.Text, PingColor(n.Ping));
        }

        using (BeginRow())
        {
            Label("SNAPS");
            var line = new TextLine(buffer);
            line.Add(n.Snapshots);
            Value(line.Text, ValueColor);
            Gap(6f);
            Label("ENTITIES");
            line = new TextLine(buffer);
            line.Add(n.Entities);
            Value(line.Text, ValueColor);
        }

        using (BeginRow())
        {
            Label("PRED ERR");
            var line = new TextLine(buffer);
            line.Add(n.PredictionError * 1000f, "F1");
            line.Add(" mm");
            Value(line.Text, ValueColor);
            Gap(6f);
            Label("MISSES");
            line = new TextLine(buffer);
            line.Add(n.PredictionMisses);
            Value(line.Text, ValueColor);
        }

        using (BeginRow())
        {
            Label("POS");
            var line = new TextLine(buffer);
            line.Add(n.Position.X, "F1");
            line.Add("  ");
            line.Add(n.Position.Y, "F1");
            line.Add("  ");
            line.Add(n.Position.Z, "F1");
            Value(line.Text, ValueColor);
            Gap(6f);
            Label("SPEED");
            line = new TextLine(buffer);
            line.Add(new Vector2(n.Velocity.X, n.Velocity.Z).Length(), "F1");
            Value(line.Text, ValueColor);
        }

        using (BeginRow())
        {
            Label("ALLOC");
            var line = new TextLine(buffer);
            line.Add(AllocCheck.Bytes);
            line.Add(" B/frame");
            Value(line.Text, AllocCheck.Bytes > 0 ? _style.Warn : ValueColor);
        }
    }

    // Where the frame went (FrameProfiler): CPU / GPU / waits, the verdict and the strip.
    private static void DrawProfile(Span<char> buffer)
    {
        ref readonly var p = ref Profile;
        using (BeginRow())
        {
            Label("CPU");
            var line = new TextLine(buffer);
            line.Add(p.CpuWorkMs, "F2");
            Value(line.Text, ValueColor);
            Gap(4f);
            Label("GPU");
            line = new TextLine(buffer);
            if (p.GpuFrames > 0) line.Add(p.GpuMs, "F2");
            else line.Add("--");
            Value(line.Text, ValueColor);
            Gap(4f);
            Label("WAIT");
            line = new TextLine(buffer);
            line.Add(p.PresentMs + p.GpuWaitMs, "F2");
            line.Add(" ms");
            Value(line.Text, ValueColor);
        }

        using (BeginRow())
        {
            var line = new TextLine(buffer);
            line.Add(VerdictText(p.Verdict));
            if (p.Verdict == FrameVerdict.CpuMain)
            {
                line.Add(": ");
                AddComponent(ref line, p.MainPhase);
            }
            Value(line.Text, p.Verdict == FrameVerdict.GpuBound ? GpuBarColor : p.Verdict is FrameVerdict.VsyncLimited or FrameVerdict.PresentLimited or FrameVerdict.GpuShared ? PresentBarColor : CpuBarColor);
            if (p.Spiky)
            {
                Gap(4f);
                line = new TextLine(buffer);
                line.Add("SPIKY ");
                line.Add(p.Spikes * 100 / Math.Max(1, p.Frames));
                line.Add("%: ");
                AddComponent(ref line, p.SpikeCause);
                Value(line.Text, _style.Warn);
            }
        }

        // The last BarCount final frames, oldest on the left; the scale is four median frames
        // (at least 2 ms), so a usual frame stands a quarter high and a spike to the top.
        var scale = MathF.Max(2f, 4f * FrameProfiler.Baseline(FrameComponent.Frame));
        using (UI.BeginRow(new ContainerStyle { Size = new Size2(Size.Fit, BarHeight), Spacing = 0, Align = new Align2(Align.Min, Align.Max) }))
        {
            var newest = FrameProfiler.LastFinalFrame;
            for (var k = BarCount - 1; k >= 0; k--)
            {
                var height = 0f;
                var color = CpuBarColor;
                if (FrameProfiler.TryGet(newest - k, out var r) && r.Final != 0)
                {
                    height = MathF.Max(1f, MathF.Min(1f, r.FrameMs / scale) * BarHeight);
                    color = FrameProfiler.BarKind(in r) switch
                    {
                        FrameBarKind.Gpu => GpuBarColor,
                        FrameBarKind.Present => PresentBarColor,
                        FrameBarKind.Preempt => PreemptBarColor,
                        FrameBarKind.Gc => GcBarColor,
                        _ => CpuBarColor,
                    };
                }
                using (UI.BeginContainer(new ContainerStyle { Size = new Size2(BarWidth, BarHeight), Align = new Align2(Align.Min, Align.Max) }))
                    UI.Container(new ContainerStyle { Size = new Size2(BarWidth, height), Align = new Align2(Align.Min, Align.Max), Background = color });
            }
        }
    }

    private static string VerdictText(FrameVerdict v) => v switch
    {
        FrameVerdict.GpuBound => "GPU-BOUND",
        FrameVerdict.CpuMain => "CPU-BOUND",
        FrameVerdict.CpuRender => "CPU-BOUND: RENDER",
        FrameVerdict.VsyncLimited => "VSYNC",
        FrameVerdict.PresentLimited => "PRESENT-LIMITED",
        FrameVerdict.GpuShared => "GPU SHARED",
        _ => "MEASURING",
    };

    // The game's own phases by the names it gave them (FrameProfiler.SetGamePhaseName).
    private static void AddComponent(ref TextLine line, FrameComponent c)
    {
        Span<char> letter = stackalloc char[1];
        foreach (var ch in c switch
        {
            FrameComponent.Between => "OS/LOOP",
            FrameComponent.Poll => "INPUT",
            FrameComponent.GpuWait => "GPU WAIT",
            _ => FrameProfiler.ComponentName(c),
        })
        {
            letter[0] = char.ToUpperInvariant(ch);
            line.Add(letter);
        }
    }

    private static UI.AutoRow BeginRow()
    {
        _rows++;
        return UI.BeginRow(new ContainerStyle { Size = Size2.Fit, Spacing = 5 });
    }

    private static TextStyle Text(float size, Color color, float outline) => new()
    {
        FontSize = size,
        Color = color,
        Font = _style.Font,
        OutlineColor = _style.OutlineColor,
        OutlineWidth = _style.OutlineWidth * outline,
    };

    private static void Label(ReadOnlySpan<char> text) =>
        UI.Text(text, Text(LabelSize, LabelColor, 0.5f) with { Align = new Align2(Align.Min, Align.Center) });

    private static void Value(ReadOnlySpan<char> text, Color color) =>
        UI.Text(text, Text(15, color, 0.5f) with { Align = new Align2(Align.Min, Align.Center) });

    // A number in a fixed-width box, right-aligned, so the row doesn't shift as it changes.
    private static void Cell(ReadOnlySpan<char> text, float width, TextStyle style)
    {
        using (UI.BeginContainer(new ContainerStyle { Size = new Size2(width, Size.Fit), Align = new Align2(Align.Min, Align.Center) }))
            UI.Text(text, style with { Align = new Align2(Align.Max, Align.Center) });
    }

    private static void Gap(float width) => UI.Container(new ContainerStyle { Size = new Size2(width, 1f) });
}
