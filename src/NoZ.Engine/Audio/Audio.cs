//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform;

namespace NoZ;

public static class Audio
{
    public static IAudioDriver Driver { get; private set; } = null!;

    // Silent output with everything else unchanged: sounds still get voices, play, stop and
    // finish on time (agents and tests verify what would be heard without making noise).
    public static bool Muted { get; set; }

    internal static void Init(IAudioDriver driver)
    {
        Driver = driver;
        Driver.Init();
        if (Driver.Mixer is { } mixer) mixer.Mode = _spatialMode;
    }

    internal static void Shutdown()
    {
        StopMusic();
        Driver.Shutdown();
    }

    // pan: -1 left .. 0 center .. 1 right. Allocates nothing.
    public static SoundHandle Play(Sound sound, float volume = 1f, float pitch = 1f, bool loop = false, float pan = 0f)
    {
        if (sound == null || volume <= 0f || sound.PlatformHandle == 0)
            return default;

        volume *= RandomRange(sound.VolumeMin, sound.VolumeMax);
        pitch *= RandomRange(sound.PitchMin, sound.PitchMax);

        return new(Driver.Play(sound.PlatformHandle, volume, pitch, loop, Math.Clamp(pan, -1f, 1f)));
    }

    // A sound placed round the listener's head (AudioSpatial: direction in listener space,
    // distance, occlusion), mixed through the head model (SpatialModel) in the current
    // SpatialMode. start: seconds into the sound to begin at (ramped in). Allocates nothing.
    public static SoundHandle PlaySpatial(Sound sound, float volume, float pitch, bool loop, in AudioSpatial where, float start = 0f)
    {
        if (sound == null || volume <= 0f || sound.PlatformHandle == 0)
            return default;

        volume *= RandomRange(sound.VolumeMin, sound.VolumeMax);
        pitch *= RandomRange(sound.PitchMin, sound.PitchMax);

        return new(Driver.PlaySpatial(sound.PlatformHandle, volume, pitch, loop, where, start));
    }

    // Where a playing spatial voice is now (its source moved, the listener turned): ramped in
    // over the next mixed block.
    public static void SetSpatial(SoundHandle handle, in AudioSpatial where) => Driver.SetSpatial(handle.Value, where);

    // How every spatial voice is rendered: Headphones (the default), Speakers, or Off (the old
    // pan from the side only, for comparison). Switched live.
    public static SpatialMode SpatialMode
    {
        get => Driver?.Mixer?.Mode ?? _spatialMode;
        set
        {
            _spatialMode = value;
            if (Driver?.Mixer is { } mixer) mixer.Mode = value;
        }
    }

    private static SpatialMode _spatialMode = SpatialMode.Headphones;

    // The engine's mixer when the driver uses one (null for the null driver): its cost counters
    // and capture, for diagnostics.
    public static SoftwareMixer? Mixer => Driver?.Mixer;

    public static SoundHandle Play(Sound[]? sounds, float volume = 1f, float pitch = 1f, bool loop = false, float pan = 0f)
    {
        if (sounds == null || sounds.Length == 0) return default;
        var sound = sounds[(int)(NextRandom() % (uint)sounds.Length)];
        return Play(sound, volume, pitch, loop, pan);
    }

    // Sound variation draws from its own generator so it never disturbs a seeded gameplay
    // stream (MathEx.SetRandomSeed). Not Random.Shared: its first use on a thread allocates,
    // which showed up as an allocation on the first sound played mid-game.
    private static uint _randomState = 0x9E3779B9u;

    private static uint NextRandom()
    {
        var x = _randomState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _randomState = x;
        return x;
    }

    // Equal-power pan law, scaled so a centred sound plays at full volume in both channels (as
    // before pan existed): the power stays the same across the pan, so a sound to one side is
    // not quieter than one ahead (the near channel reaches sqrt 2 at a hard pan).
    public static void PanGains(float pan, out float left, out float right)
    {
        pan = Math.Clamp(pan, -1f, 1f);
        if (pan == 0f)
        {
            left = right = 1f;
            return;
        }
        var angle = (pan + 1f) * (MathF.PI / 4f);
        left = MathF.Sqrt(2f) * MathF.Cos(angle);
        right = MathF.Sqrt(2f) * MathF.Sin(angle);
        if (pan == 1f) left = 0f;
        if (pan == -1f) right = 0f;
    }

    private static float RandomRange(float min, float max) =>
        min == max ? min : min + (max - min) * ((NextRandom() >> 8) / (float)(1 << 24));

    public static SoundHandle PlayRandomPitch(Sound sound, float volume, float minPitch, float maxPitch, bool loop = false)
    {
        var pitch = RandomRange(minPitch, maxPitch);
        return Play(sound, volume, pitch, loop);
    }



    public static void Stop(SoundHandle handle) => Driver.Stop(handle.Value);

    // A stop that doesn't click: the voice fades out over seconds first.
    public static void FadeOut(SoundHandle handle, float seconds) => Driver.FadeOut(handle.Value, seconds);

    public static bool IsPlaying(SoundHandle handle) => Driver.IsPlaying(handle.Value);

    // Per-instance control
    public static void SetVolume(SoundHandle handle, float volume) => Driver.SetVolume(handle.Value, volume);
    public static void SetPitch(SoundHandle handle, float pitch) => Driver.SetPitch(handle.Value, pitch);
    public static void SetPan(SoundHandle handle, float pan) => Driver.SetPan(handle.Value, pan);
    // Holds a playing voice where it is, silent (faded over one mix block), until resumed (faded
    // in again); it still counts as playing. A game's pause holds its world sounds this way.
    public static void SetPaused(SoundHandle handle, bool paused) => Driver.SetPaused(handle.Value, paused);
    // The room that what has a place in the world is heard in, a hall's echo: how loud it answers, 0: none (RoomEcho).
    public static float Room { get => Driver.Room; set => Driver.Room = value; }
    // How big and how dull that room is; the default is a big hall. Set it with the level, while Room is 0.
    public static RoomShape RoomShape { get => Driver.RoomShape; set => Driver.RoomShape = value; }
    // The mix stepping back for one great sound: every voice but those set above it is turned down to this
    // (1: not at all), ramped; not the music. The caller moves it over time.
    public static float Duck { get => Driver.Duck; set => Driver.Duck = value; }
    public static void SetAbove(SoundHandle handle, bool above) => Driver.SetAbove(handle.Value, above);
    public static float GetVolume(SoundHandle handle) => Driver.GetVolume(handle.Value);
    public static float GetPitch(SoundHandle handle) => Driver.GetPitch(handle.Value);
    public static float GetPlaybackPosition(SoundHandle handle) => Driver.GetPlaybackPosition(handle.Value);

    // Music
    public static void PlayMusic(Sound sound)
    {
        if (IsMusicPlaying())
            StopMusic();
        Driver.PlayMusic(sound.PlatformHandle);
    }

    public static void StopMusic() => Driver.StopMusic();

    public static bool IsMusicPlaying() => Driver.IsMusicPlaying();

    // Volume hierarchy
    public static float MasterVolume
    {
        get => Driver.MasterVolume;
        set => Driver.MasterVolume = value;
    }

    public static float SoundVolume
    {
        get => Driver.SoundVolume;
        set => Driver.SoundVolume = value;
    }

    public static float MusicVolume
    {
        get => Driver.MusicVolume;
        set => Driver.MusicVolume = value;
    }
}
