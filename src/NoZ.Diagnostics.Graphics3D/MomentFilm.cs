//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Films a game's named moments (Moment.cs), one after another, for whoever judges its effects:
//
//      --moments <folder> [--moments-of goal,hit_*] [--moments-fast] [--moments-sound]
//
//  The game goes in steps of a 60th of a second, however long a frame takes, from the same seed: the same
//  moments give the same pictures. At a picture's time it stands still, and each view takes it with the effects,
//  without them (VfxWorld3D.Undrawn, Shapes3D.Effect) and without them with the owner painted (Shapes3D.Owner):
//      <moment>-<view>-<ms>.png, ...-<ms>-bare.png, ...-<ms>-owner.png, and <moment>-<view>-before.png
//  Between them it is measured the same way and not kept: each step of the first quarter second, then each fourth, up
//  to the moment's Seconds. --moments-fast measures the pictures alone. facts.json has the numbers (MomentPictures.cs), the particles of each moment, and what each
//  effect of the game is made of. How the owner moved is written as clips (MomentTake.cs). The game quits by itself, with exit code 1 when it could not film.
//
//  --moments-sound takes each moment's sound with it, <moment>.wav, in the same steps (FilmSound.cs).
//
//  Tooling, so it allocates.
//

using System.Diagnostics;

namespace NoZ.Diagnostics;

public static class MomentFilm
{
    public const float Step = 1f / 60f;
    private const double StuckSeconds = 120;

    private static MomentRun? _run;
    private static MomentStage _stage = null!;
    private static string _folder = "";
    private static string[] _only = [];
    private static bool _fast, _loud, _drawn, _begun;
    private static FilmSound? _sound;
    private static long _last;          // when it last went on
    private static int _steps;

    // The step the game is in, for a clock in whole milliseconds: 17, 17, 16, or 0 while the moment stands.
    public static int StepMs { get; private set; }
    public static bool On { get; private set; }

    public static void Init(string[] args, MomentStage stage)
    {
        if (Value(args, "--moments") is not { } folder) return;
        _folder = Path.GetFullPath(folder);
        _only = (Value(args, "--moments-of") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        _fast = Array.IndexOf(args, "--moments-fast") >= 0;
        _loud = Array.IndexOf(args, "--moments-sound") >= 0;
        (_stage, _drawn, On) = (stage, true, true);
        _last = Stopwatch.GetTimestamp();
        Application.PreFrame += Frame;
    }

    private static string? Value(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private static void Frame()
    {
        Application.PreFrame += Frame;      // the engine calls it once
        if (Stopwatch.GetElapsedTime(_last).TotalSeconds > StuckSeconds)
        {
            End(_run == null ? $"the game was not ready after {StuckSeconds} s" : $"{_run.Current}: nothing went on for {StuckSeconds} s");
            return;
        }
        if (!_drawn) return;        // the last frame never was: its picture is still to come, and the moment must not go on
        try
        {
            if (_run == null)
            {
                if (!_stage.Ready()) return;
                Application.SetVSync(false);
                FrameLimiter.FrameCap = 0;
                Graphics.PaceOccluded = false;
                if (_loud && (_sound = FilmSound.Begin()) == null) throw new InvalidOperationException("--moments-sound: the audio driver has no mixer of the engine's");
                _run = new MomentRun(_stage, _folder, _only, _fast, Graphics.CaptureFrameAsync, _sound);
            }
            var went = _run.Progress;
            if (!_run.Next(out var step))
            {
                End(null);
                return;
            }
            if (_run.Progress != went) _last = Stopwatch.GetTimestamp();
            StepMs = step > 0f ? _steps++ % 3 == 2 ? 16 : 17 : 0;
            _stage.Step(step);
            _drawn = false;
            if (!_begun) Application.BeginFrame += Begun;
            _begun = true;
        }
        catch (Exception e)
        {
            End($"{_run?.Current}: {e}");
        }
    }

    private static void Begun() => (_drawn, _begun) = (true, false);

    private static void End(string? problem)
    {
        if (problem != null)
        {
            Log.Error($"moments: {problem}");
            Environment.ExitCode = 1;
        }
        Application.PreFrame -= Frame;
        _sound?.Dispose();
        Application.Quit();
    }
}
