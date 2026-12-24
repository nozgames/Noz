//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform;

public interface IAudioDriver
{
    void Init();
    void Shutdown();
    nint CreateSound(ReadOnlySpan<byte> pcmData, int sampleRate, int channels, int bitsPerSample);
    void DestroySound(nint handle);
    // pan: -1 = left only, 0 = center (both channels at full volume), 1 = right only (Audio.PanGains).
    ulong Play(nint sound, float volume, float pitch, bool loop, float pan = 0f);
    // A voice placed round the listener's head (Audio.PlaySpatial); a driver without the head
    // model pans it by its side.
    ulong PlaySpatial(nint sound, float volume, float pitch, bool loop, in AudioSpatial where, float start = 0f) =>
        Play(sound, volume, pitch, loop, Math.Clamp(where.Direction.X * where.Focus, -1f, 1f));
    void SetSpatial(ulong handle, in AudioSpatial where) => SetPan(handle, Math.Clamp(where.Direction.X * where.Focus, -1f, 1f));
    // The engine's mixer, when the driver mixes with it (diagnostics: cost, capture; the spatial mode).
    SoftwareMixer? Mixer => null;
    void Stop(ulong handle);
    // Fades a voice out over seconds, then stops it (drivers without fades just stop it).
    void FadeOut(ulong handle, float seconds) => Stop(handle);
    bool IsPlaying(ulong handle);
    void SetVolume(ulong handle, float volume);
    void SetPitch(ulong handle, float pitch);
    // A playing voice's pan (Play's pan), e.g. a looping positional sound following its source.
    void SetPan(ulong handle, float pan) { }
    // A paused voice holds its place, silent, until resumed (a game's pause); drivers without
    // it keep playing.
    void SetPaused(ulong handle, bool paused) { }
    // How loud the room is that what has a place in the world is heard in (0: none).
    float Room { get => Mixer?.Room ?? 0f; set { if (Mixer is { } m) m.Room = value; } }
    RoomShape RoomShape { get => Mixer?.RoomShape ?? new(); set { if (Mixer is { } m) m.RoomShape = value; } }

    // The mix stepping back for one great sound: every voice but the marked ones, turned down to Duck (0..1).
    float Duck { get => Mixer?.Duck ?? 1f; set { if (Mixer is { } m) m.Duck = value; } }
    void SetAbove(ulong handle, bool above) => Mixer?.SetAbove(handle, above);
    float GetVolume(ulong handle);
    float GetPitch(ulong handle);
    float GetPlaybackPosition(ulong handle);
    void PlayMusic(nint sound);
    void StopMusic();
    bool IsMusicPlaying();
    float MasterVolume { get; set; }
    float SoundVolume { get; set; }
    float MusicVolume { get; set; }
}
