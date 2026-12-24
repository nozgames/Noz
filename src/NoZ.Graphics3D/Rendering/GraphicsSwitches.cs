//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a game's settings page has to turn in the engine itself, live, without a restart:
//
//      shadows      Off / Low / Medium / High    Shadows3D.Quality (High = the look levels are made with)
//      msaa         Off / 2x / 4x / 8x           the scene's MSAA samples (Graphics.SceneSampleCount)
//      render scale 50..100 %                    the frame drawn smaller and stretched (Graphics.RenderScale)
//      frame cap    Off / refresh / 144 / 60     FrameLimiter (a precise wait between frames), beside VSync
//
//  Their words, for a settings file and a command, and how they get to the engine. Which one is
//  chosen, the defaults, the presets, the rows and the saving are the game's, and so is what it
//  has beside them (grass, a crowd, ambient occlusion).
//
//  A change remakes render targets (the shadow map, the MSAA targets): not per frame, so the few
//  frames after one are left out of --alloc-check (Update). Nothing here allocates per frame.
//

namespace NoZ;

public enum FrameCapMode : byte
{
    Off,
    Refresh,    // the display's refresh rate
    Fps144,
    Fps60,
}

public static class GraphicsSwitches
{
    public const float MinRenderScale = 0.5f;
    public const float RenderScaleStep = 0.05f;

    private const int SkipFramesAfterChange = 3;
    private const int RefreshPollMs = 2000;

    private static FrameCapMode _frameCap;
    private static int _skipFrames;
    private static int _refreshPolledMs;

    // ------------------------------------------------------------------ words

    public static string ShadowName(ShadowQuality q) => q switch
    {
        ShadowQuality.Off => "off",
        ShadowQuality.Low => "low",
        ShadowQuality.Medium => "medium",
        _ => "high",
    };

    public static string FrameCapName(FrameCapMode m) => m switch
    {
        FrameCapMode.Refresh => "refresh",
        FrameCapMode.Fps144 => "144",
        FrameCapMode.Fps60 => "60",
        _ => "off",
    };

    public static bool TryParseShadows(ReadOnlySpan<char> s, out ShadowQuality q)
    {
        for (q = ShadowQuality.Off; q <= ShadowQuality.High; q++)
            if (s.Equals(ShadowName(q), StringComparison.OrdinalIgnoreCase)) return true;
        q = ShadowQuality.High;
        return false;
    }

    public static bool TryParseFrameCap(ReadOnlySpan<char> s, out FrameCapMode m)
    {
        for (m = FrameCapMode.Off; m <= FrameCapMode.Fps60; m++)
            if (s.Equals(FrameCapName(m), StringComparison.OrdinalIgnoreCase)) return true;
        m = FrameCapMode.Off;
        return false;
    }

    // "off" | "1" -> 1, "2" | "2x" -> 2, 4, 8; else false, and 1.
    public static bool TryParseMsaa(ReadOnlySpan<char> s, out int samples)
    {
        samples = 1;
        if (s.Equals("off", StringComparison.OrdinalIgnoreCase)) return true;
        if (s.Length > 0 && (s[^1] == 'x' || s[^1] == 'X')) s = s[..^1];
        if (int.TryParse(s, out samples) && IsMsaa(samples)) return true;
        samples = 1;
        return false;
    }

    public static bool IsMsaa(int samples) => samples is 1 or 2 or 4 or 8;

    // 0.5 .. 1 in steps of 0.05 (a percentage 50..100 too).
    public static float CleanRenderScale(float scale)
    {
        if (scale > 1.001f) scale *= 0.01f;
        scale = MathF.Round(scale / RenderScaleStep) * RenderScaleStep;
        return Math.Clamp(scale, MinRenderScale, 1f);
    }

    // ------------------------------------------------------------------ to the engine

    // At the start and after any change, also of what the game has beside these (its targets are
    // remade in the same few frames).
    public static void Apply(ShadowQuality shadows, int msaa, float renderScale, FrameCapMode frameCap, int nowMs)
    {
        Shadows3D.Quality = shadows;
        if (Graphics.SceneSampleCount != msaa)
            Graphics.SceneSampleCount = msaa;
        Graphics.RenderScale = renderScale;
        _frameCap = frameCap;
        ApplyFrameCap(nowMs);
        _skipFrames = SkipFramesAfterChange;
    }

    // Once a frame, before AllocCheck.Next: leaves out the frames a change remade targets in, and
    // keeps the refresh-rate cap on the display the window is on now.
    public static void Update(int nowMs)
    {
        if (_skipFrames > 0)
        {
            _skipFrames--;
            AllocCheck.SkipFrame();
        }
        if (_frameCap == FrameCapMode.Refresh && nowMs - _refreshPolledMs >= RefreshPollMs)
            ApplyFrameCap(nowMs);
    }

    private static void ApplyFrameCap(int nowMs)
    {
        _refreshPolledMs = nowMs;
        FrameLimiter.FrameCap = _frameCap switch
        {
            FrameCapMode.Refresh => Application.DisplayRefreshRate,
            FrameCapMode.Fps144 => 144,
            FrameCapMode.Fps60 => 60,
            _ => 0,
        };
    }
}
