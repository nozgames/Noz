//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The sound of a film that is made in steps (MomentFilm.cs, or a game's own film). While it is there the mixer goes on
//  by the film's steps alone and not with the device, which hears silence: what a picture shows and what is heard
//  with it are at the same time in both, however long a picture takes. As long as the film: written as it comes.
//
//      using var sound = FilmSound.Begin();        // null: the audio driver has no mixer of the engine's
//      sound.Open("goal.wav");                     // 16-bit stereo; its first sample is the game as it stands now
//      sound.Step(1.0 / 60);                       // with each step of the game, before the game takes it
//      sound.Close();                              // its seconds
//
//  A sound the game starts in a step is heard from the end of that step, which is when the next picture shows it.
//
//  Tooling, so it allocates.
//

using NoZ.Platform;

namespace NoZ.Diagnostics;

public sealed class FilmSound : IDisposable
{
    private const int HeaderBytes = 44, FrameBytes = SoftwareMixer.Channels * sizeof(short);

    private readonly SoftwareMixer _mixer;
    private readonly float[] _mix = new float[1024 * SoftwareMixer.Channels];
    private BinaryWriter? _file;
    private double _seconds;        // stepped since Begin
    private long _mixed, _written;  // frames, since Begin and in the file

    public FilmSound(SoftwareMixer mixer)
    {
        _mixer = mixer;
        mixer.Hold(true);
    }

    public static FilmSound? Begin() => Audio.Mixer is { } mixer ? new FilmSound(mixer) : null;

    // How far the file is: where in it the game as it stands now begins to be heard.
    public double Seconds => _written / (double)SoftwareMixer.SampleRate;

    public void Open(string path)
    {
        Close();
        _file = new BinaryWriter(File.Create(path));
        _file.Write(new byte[HeaderBytes]);
        _written = 0;
    }

    public void Step(double seconds)
    {
        // Rounded over all steps, not in each: 16 ms are 705.6 frames.
        _seconds += seconds;
        for (var left = (long)Math.Round(_seconds * SoftwareMixer.SampleRate) - _mixed; left > 0;)
        {
            var frames = (int)Math.Min(left, _mix.Length / SoftwareMixer.Channels);
            var mix = _mix.AsSpan(0, frames * SoftwareMixer.Channels);
            _mixer.MixHeld(mix);
            (left, _mixed) = (left - frames, _mixed + frames);
            if (_file == null) continue;
            foreach (var value in mix) _file.Write((short)MathF.Round(Math.Clamp(value, -1f, 1f) * short.MaxValue));
            _written += frames;
        }
    }

    public double Close()
    {
        if (_file is not { } file) return 0;
        var bytes = (uint)Math.Min(_written * FrameBytes, uint.MaxValue - HeaderBytes);
        file.Seek(0, SeekOrigin.Begin);
        file.Write("RIFF"u8);
        file.Write(bytes + HeaderBytes - 8);
        file.Write("WAVEfmt "u8);
        file.Write(16);
        file.Write((short)1);
        file.Write((short)SoftwareMixer.Channels);
        file.Write(SoftwareMixer.SampleRate);
        file.Write(SoftwareMixer.SampleRate * FrameBytes);
        file.Write((short)FrameBytes);
        file.Write((short)16);
        file.Write("data"u8);
        file.Write(bytes);
        file.Dispose();
        _file = null;
        return Seconds;
    }

    // The mixer is the device's again.
    public void Dispose()
    {
        Close();
        _mixer.Hold(false);
    }
}
