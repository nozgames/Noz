//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The engine's own mixer, for an audio driver that hands the system finished frames
//  (WASAPI on Windows, Core Audio on a Mac): 44.1 kHz stereo float, 104 voices, pitch by linear
//  interpolation, one music track that cross-fades into the next, the Master/Sound/Music
//  volumes, Audio.Muted (mixed as always, written as silence) and a soft clip. Sounds are
//  converted to mono at the mixer's rate as they load.
//
//  A voice is either panned (an equal-power pan, Audio.PanGains) or spatial: placed round the
//  listener's head (AudioSpatial) and mixed through its own filters by SpatialModel's head
//  model (interaural delay, head shadow, level difference, the front and rear cues, air absorption,
//  occlusion; docs/Audio.md), in this per-voice loop, so it adds no latency. Every gain
//  and coefficient ramps linearly from the last block's value to this block's across the block:
//  a moving source or a volume change never zippers. The spatial voices are mixed first, and what they
//  add up to goes through the room (RoomEcho, Room); the music and the panned voices are laid over it.
//
//  The voices are set from the main thread and mixed on the driver's: a voice's slot carries a
//  generation, so a mix running over a slot that was stopped and reused drops its write-back.
//  Mix allocates nothing.
//

using System.Threading;

namespace NoZ.Platform;

public sealed class SoftwareMixer
{
    public const int MaxSources = 132;
    public const int SampleRate = 44100;
    public const int Channels = 2;

    // How long the music track that is stopped or replaced takes to fade out, and the next to
    // fade in after it.
    private const int MusicFadeFrames = SampleRate / 2;

    // A voice's read position is in samples, 32.32 fixed point: as exact an hour into a sound as
    // at its start. (A float has 1/32 of a sample left 6 s in, so the pitch was rounded to that, and
    // counts no further than 2^24 samples; a double makes a plain voice cost over five times as much.)
    private const double PositionOne = 1L << 32;
    private const float PositionFraction = 1f / (1L << 31);     // of the fraction's top 31 bits, a signed int (the fast conversion)

    private static long ToPosition(double samples) => (long)(samples * PositionOne);

    private readonly AudioSource[] _sources = new AudioSource[MaxSources];
    private float[]?[] _sounds = new float[]?[64];
    private int _soundCount;
    private readonly object _soundsLock = new();

    private readonly object _musicLock = new();
    private MusicTrack _music;
    private MusicTrack _musicOut;

    private float _masterVolume = 1f;
    private float _soundVolume = 1f;
    private float _musicVolume = 1f;

    public float MasterVolume
    {
        get => _masterVolume;
        set => _masterVolume = Held(value, 0f, 1f, _masterVolume);
    }

    public float SoundVolume
    {
        get => _soundVolume;
        set => _soundVolume = Held(value, 0f, 1f, _soundVolume);
    }

    // What every voice but the ones marked with SetAbove is turned down to (1: not at all): the mix stepping back
    // for one great sound. Ramped across each block like any gain; the music is left as it is.
    private float _duck = 1f;
    public float Duck
    {
        get => _duck;
        set => _duck = Held(value, 0f, 1f, _duck);
    }

    // How loud the room is that the spatial voices are heard in (RoomEcho), 0: none.
    private float _room;
    private readonly RoomEcho _echo = new();
    public float Room
    {
        get => _room;
        set => _room = Held(value, 0f, 1f, _room);
    }

    // How that room sounds. Taken whole at the next block: set it while the room is silent, a new echo length clicks.
    public RoomShape RoomShape { get; set; } = new();

    public void SetAbove(ulong handle, bool above)
    {
        if (Owns(handle, out var index)) _sources[index].Above = above;
    }

    public float MusicVolume
    {
        get => _musicVolume;
        set => _musicVolume = Held(value, 0f, 1f, _musicVolume);
    }

    // Math.Clamp lets NaN through; here it changes nothing.
    private static float Held(float value, float low, float high, float was) => float.IsNaN(value) ? was : Math.Clamp(value, low, high);

    // A slower voice would hold its slot for ever, one that runs backwards read before its samples.
    public const float MinPitch = 0.5f, MaxPitch = 2f;

    public nint CreateSound(ReadOnlySpan<byte> pcmData, int sampleRate, int channels, int bitsPerSample)
    {
        // Pre-convert PCM to mono float samples at the mixer's rate, at load time. The mixer
        // reads one sample per output frame, so other rates or channel counts would play at the
        // wrong speed.
        var bytesPerSample = bitsPerSample / 8;
        if (channels < 1) channels = 1;
        var frameCount = bytesPerSample > 0 ? pcmData.Length / bytesPerSample / channels : 0;
        var samples = new float[frameCount];

        if (bytesPerSample == 2)
        {
            for (var i = 0; i < frameCount; i++)
            {
                var sum = 0f;
                for (var c = 0; c < channels; c++)
                {
                    var offset = (i * channels + c) * 2;
                    sum += (short)(pcmData[offset] | (pcmData[offset + 1] << 8)) / 32768f;
                }
                samples[i] = sum / channels;
            }
        }

        if (sampleRate > 0 && sampleRate != SampleRate && frameCount > 1)
            samples = Resample(samples, sampleRate, SampleRate);

        lock (_soundsLock)
        {
            if (_soundCount == _sounds.Length)
            {
                var grown = new float[]?[_sounds.Length * 2];
                Array.Copy(_sounds, grown, _soundCount);
                Volatile.Write(ref _sounds, grown);
            }
            _sounds[_soundCount++] = samples;
            return _soundCount; // 1-indexed handle
        }
    }

    public void DestroySound(nint handle)
    {
        lock (_soundsLock)
        {
            var index = (int)handle - 1;
            if (index >= 0 && index < _soundCount)
                _sounds[index] = null;
        }
    }

    private float[]? Samples(int index)
    {
        var sounds = Volatile.Read(ref _sounds);
        return (uint)index < (uint)sounds.Length ? sounds[index] : null;
    }

    private static float[] Resample(float[] samples, int fromRate, int toRate)
    {
        var ratio = (double)fromRate / toRate;
        var result = new float[(int)(samples.Length / ratio)];
        for (var i = 0; i < result.Length; i++)
        {
            var pos = i * ratio;
            var idx = (int)pos;
            var frac = (float)(pos - idx);
            var a = samples[Math.Min(idx, samples.Length - 1)];
            var b = samples[Math.Min(idx + 1, samples.Length - 1)];
            result[i] = a + (b - a) * frac;
        }
        return result;
    }

    // No allocation: a free slot in the fixed source array is claimed and its fields set.
    // pan: -1 left .. 0 centre .. 1 right, an equal-power pan (Audio.PanGains).
    public ulong Play(nint sound, float volume, float pitch, bool loop, float pan = 0f) =>
        Start(sound, volume, pitch, loop, pan, spatial: false, default);

    // A voice placed round the listener's head (AudioSpatial, SpatialModel): the direction,
    // distance and occlusion cues are mixed in by the voice's own filters.
    // start: seconds into the sound (a cue joined late), ramped in over its first block.
    // Either is refused (0) when its volume, pitch or start is not a number.
    public ulong PlaySpatial(nint sound, float volume, float pitch, bool loop, in AudioSpatial where, float start = 0f) =>
        Start(sound, volume, pitch, loop, 0f, spatial: true, where, start);

    private ulong Start(nint sound, float volume, float pitch, bool loop, float pan, bool spatial, in AudioSpatial where, float start = 0f)
    {
        if (float.IsNaN(volume) || float.IsNaN(pitch) || float.IsNaN(start)) return 0;
        var soundIndex = (int)sound - 1;
        var samples = Samples(soundIndex);
        var position = ToPosition(Math.Max(0.0, (double)start * SampleRate));
        if (samples == null || position > 0 && position >> 32 >= samples.Length)
            return 0;

        for (var i = 0; i < MaxSources; i++)
        {
            ref var source = ref _sources[i];
            if (!Volatile.Read(ref source.Playing))
            {
                // New generation first: a mix still running over this slot (it was stopped
                // mid-mix) sees the change and drops its write-back (Mix).
                var generation = source.Generation + 1;
                Volatile.Write(ref source.Generation, generation);
                source.SoundIndex = soundIndex;
                source.Position = position;
                source.Volume = volume;
                source.Pitch = Math.Clamp(pitch, MinPitch, MaxPitch);
                source.Pan = Held(pan, -1f, 1f, 0f);
                source.Spatial = spatial;
                source.Where = where;
                source.Loop = loop;
                source.FadeGain = 1f;
                source.FadeStep = 0f;
                source.Paused = false;
                source.Above = false;
                Volatile.Write(ref source.Playing, true);

                return ((ulong)generation << 32) | (uint)i;
            }
        }

        return 0;
    }

    private static (uint index, uint generation) DecodeHandle(ulong handle) =>
        ((uint)(handle & 0xFFFFFFFF), (uint)(handle >> 32));

    private bool Owns(ulong handle, out uint index)
    {
        (index, var generation) = DecodeHandle(handle);
        return index < MaxSources && _sources[index].Generation == generation;
    }

    public void Stop(ulong handle)
    {
        if (Owns(handle, out var index))
            Volatile.Write(ref _sources[index].Playing, false);
    }

    // Fades a voice out over seconds and then stops it (a cut that doesn't click: a shot's tail
    // replaced by the next shot's). It keeps its slot until the fade ends.
    public void FadeOut(ulong handle, float seconds)
    {
        if (!Owns(handle, out var index))
            return;
        if (seconds <= 0f)
        {
            Volatile.Write(ref _sources[index].Playing, false);
            return;
        }
        var step = 1f / (seconds * SampleRate);
        if (_sources[index].FadeStep < step)
            _sources[index].FadeStep = step;
    }

    // Held: the voice ramps to silence over its next block and then stands where it is (no
    // position advance, its filters' state kept) until resumed, when it ramps in again.
    public void SetPaused(ulong handle, bool paused)
    {
        if (Owns(handle, out var index))
            Volatile.Write(ref _sources[index].Paused, paused);
    }

    public bool IsPlaying(ulong handle) => Owns(handle, out var index) && Volatile.Read(ref _sources[index].Playing);

    public void SetVolume(ulong handle, float volume)
    {
        if (Owns(handle, out var index))
            _sources[index].Volume = Held(volume, 0f, 1f, _sources[index].Volume);
    }

    // A plain pan again (the voice leaves the head model).
    public void SetPan(ulong handle, float pan)
    {
        if (!Owns(handle, out var index))
            return;
        _sources[index].Pan = Held(pan, -1f, 1f, _sources[index].Pan);
        _sources[index].Spatial = false;
    }

    // A playing voice's place (a looping sound following its source, the listener turning):
    // the mix ramps to it over its next block.
    public void SetSpatial(ulong handle, in AudioSpatial where)
    {
        if (!Owns(handle, out var index))
            return;
        _sources[index].Where = where;
        _sources[index].Spatial = true;
    }

    public void SetPitch(ulong handle, float pitch)
    {
        if (Owns(handle, out var index))
            _sources[index].Pitch = Held(pitch, MinPitch, MaxPitch, _sources[index].Pitch);
    }

    public float GetVolume(ulong handle) => Owns(handle, out var index) ? _sources[index].Volume : 0f;

    public float GetPitch(ulong handle) => Owns(handle, out var index) ? _sources[index].Pitch : 1f;

    public float GetPlaybackPosition(ulong handle)
    {
        if (!Owns(handle, out var index) || !Volatile.Read(ref _sources[index].Playing))
            return 0f;

        var samples = Samples(_sources[index].SoundIndex);
        if (samples == null || samples.Length == 0)
            return 0f;

        return (float)Math.Clamp(_sources[index].Position / PositionOne / samples.Length, 0.0, 1.0);
    }

    // A track that starts while another fades out fades in over the same time; one that
    // starts in silence starts at full volume.
    public void PlayMusic(nint sound)
    {
        var samples = Samples((int)sound - 1);
        if (samples == null)
            return;

        lock (_musicLock)
        {
            if (_music.Samples != null)
                FadeOutMusic();
            _music = new MusicTrack
            {
                Samples = samples,
                Gain = _musicOut.Samples != null ? 0f : 1f,
                Step = 1f / MusicFadeFrames,
            };
        }
    }

    public void StopMusic()
    {
        lock (_musicLock)
            FadeOutMusic();
    }

    private void FadeOutMusic()
    {
        if (_music.Samples == null) return;
        _musicOut = _music;
        _musicOut.Step = -1f / MusicFadeFrames;
        _music = default;
    }

    public bool IsMusicPlaying()
    {
        lock (_musicLock)
            return _music.Samples != null;
    }

    // ------------------------------------------------------------------ the mix

    // The spatial mode every spatial voice is mixed with (Audio.SpatialMode sets it).
    public SpatialMode Mode = SpatialMode.Headphones;

    // What the last mixes cost on the driver's thread (Stopwatch ticks), for diagnostics.
    public long LastMixTicks;
    public long MaxMixTicks;
    public long TotalMixTicks;
    public long MixCount;
    public long MixedFrames;
    public int LastVoices;
    public int LastSpatialVoices;

    private readonly float _rearPole = SpatialModel.OnePole(SpatialModel.RearShelfHz);
    private readonly Presence _presence = Presence.Create();

    // Fills output (interleaved stereo frames) with the mix. Called by the driver's thread.
    public void Mix(Span<float> output)
    {
        lock (_mixLock)
        {
            if (_held)
            {
                output.Clear();
                return;
            }
            MixNow(output);
        }
        if (Audio.Muted)
            output.Clear();
    }

    // Held, the driver gets silence and every voice stands, until whoever holds it mixes the next frames himself
    // (MixHeld, muted or not): a film's sound goes on by its pictures and not by the clock. The lock is otherwise the
    // driver's alone, so it never waits.
    private readonly Lock _mixLock = new();
    private bool _held;

    public void Hold(bool held)
    {
        lock (_mixLock) _held = held;
    }

    public void MixHeld(Span<float> output)
    {
        lock (_mixLock) MixNow(output);
    }

    private unsafe void MixNow(Span<float> output)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        output.Clear();

        var frames = output.Length / Channels;
        if (frames == 0) return;
        // Muted mixes at full volume and is silenced at the end (Mix), so a capture still hears it.
        var masterVol = _masterVolume;
        var soundVol = _soundVolume * masterVol;
        var musicVol = _musicVolume * masterVol;
        var duck = _duck;
        var mode = Mode;
        var voices = 0;
        var spatialVoices = 0;

        fixed (float* outputPtr = output)
        fixed (float* ringBase = _delay)
        fixed (float* scratch = _scratch)
        {
            // Each source is mixed from a copy of its position; the result is written back only if
            // the slot wasn't stopped and reused by Play meanwhile. Its filters' state (_dsp) is
            // the mix thread's own and starts again when the slot's generation changes.
            // The spatial ones first: until then output holds nothing else, so the room hears them alone. A voice that
            // changes its kind meanwhile stays what it was for this block.
            var placed = stackalloc bool[MaxSources];
            for (var i = 0; i < MaxSources; i++)
                placed[i] = _sources[i].Spatial;
            for (var n = 0; n < MaxSources * 2; n++)
            {
                if (n == MaxSources)
                {
                    _echo.Add(outputPtr, frames, _room, RoomShape);
                    lock (_musicLock)
                    {
                        MixMusic(ref _music, outputPtr, frames, musicVol);
                        MixMusic(ref _musicOut, outputPtr, frames, musicVol);
                    }
                }
                var i = n % MaxSources;
                if (placed[i] != n < MaxSources) continue;
                ref var source = ref _sources[i];
                // The generation first: a slot stopped and started again between the two is then
                // another's, and what is written back below is dropped instead of ending the new voice.
                var generation = Volatile.Read(ref source.Generation);
                if (!Volatile.Read(ref source.Playing)) continue;

                var samples = Samples(source.SoundIndex);
                if (samples == null)
                {
                    if (source.Generation == generation)
                        Volatile.Write(ref source.Playing, false);
                    continue;
                }

                // Paused: one block ramping to silence, then held (gains reached 0) until resumed.
                var paused = Volatile.Read(ref source.Paused);
                if (paused && _dsp[i].Generation == generation && _dsp[i].Begun && _dsp[i].GainLeft == 0f && _dsp[i].GainRight == 0f)
                    continue;

                voices++;
                var vol = paused ? 0f : source.Volume * soundVol * (source.Above ? 1f : duck);
                SpatialEars ears;
                if (placed[i])
                {
                    var where = source.Where;
                    SpatialModel.Compute(where, mode, out ears);
                    spatialVoices++;
                }
                else
                {
                    ears = default;
                    Audio.PanGains(source.Pan, out ears.GainLeft, out ears.GainRight);
                }

                ref var dsp = ref _dsp[i];
                var ring = ringBase + i * DelaySize;
                var fresh = dsp.Generation != generation || !dsp.Begun;
                if (fresh)
                {
                    dsp = default;
                    dsp.Generation = generation;
                    dsp.Begun = true;
                    if (source.Position == 0)
                    {
                        dsp.GainLeft = vol * ears.GainLeft;
                        dsp.GainRight = vol * ears.GainRight;
                    }
                }
                if (ears.Filtered && (fresh || !dsp.Filtered))
                {
                    // Into the filters: they start from silence at their targets.
                    new Span<float>(ring, DelaySize).Clear();
                    dsp.ClearState();
                    SetCoefficients(ref dsp, ears);
                }
                dsp.Filtered = ears.Filtered;

                var position = source.Position;
                var fadeGain = source.FadeGain;
                var fadeStep = source.FadeStep;
                bool done;
                fixed (float* samplePtr = samples)
                {
                    if (ears.Filtered)
                        done = MixFiltered(samplePtr, samples.Length, ref position, source.Pitch, source.Loop, outputPtr, frames, fadeGain, fadeStep,
                            ref dsp, vol, ears, ring, scratch, _rearPole, _presence);
                    else
                    {
                        var left = vol * ears.GainLeft;
                        var right = vol * ears.GainRight;
                        done = MixSound(samplePtr, samples.Length, ref position, dsp.GainLeft, dsp.GainRight,
                            (left - dsp.GainLeft) / frames, (right - dsp.GainRight) / frames,
                            source.Pitch, source.Loop, outputPtr, frames, fadeGain, fadeStep);
                        dsp.GainLeft = left;
                        dsp.GainRight = right;
                    }
                }
                if (Volatile.Read(ref source.Generation) != generation)
                    continue;
                source.Position = position;
                if (fadeStep > 0f)
                {
                    source.FadeGain = fadeGain - fadeStep * frames;
                    done |= source.FadeGain <= 0f;
                }
                if (done)
                    Volatile.Write(ref source.Playing, false);
            }

            // Soft-clip instead of a hard clamp: below the knee nothing changes, above it peaks bend
            // smoothly toward 1, so several loud sounds at once saturate instead of crackling.
            var count = frames * Channels;
            for (var i = 0; i < count; i++)
                outputPtr[i] = SoftClip(outputPtr[i]);

            Capture(outputPtr, frames);
        }

        var ticks = System.Diagnostics.Stopwatch.GetTimestamp() - started;
        LastMixTicks = ticks;
        TotalMixTicks += ticks;
        MixCount++;
        MixedFrames += frames;
        if (ticks > MaxMixTicks) MaxMixTicks = ticks;
        LastVoices = voices;
        LastSpatialVoices = spatialVoices;
    }

    public void ResetMixStats()
    {
        MaxMixTicks = 0;
        TotalMixTicks = 0;
        MixCount = 0;
        MixedFrames = 0;
    }

    private static void SetCoefficients(ref VoiceDsp dsp, in SpatialEars ears)
    {
        dsp.Air = SpatialModel.OnePole(MathF.Min(ears.AirCutoff, ears.OcclusionCutoff));
        dsp.Occlusion = SpatialModel.OnePole(ears.OcclusionCutoff);
        dsp.Rear = ears.RearHigh;
        dsp.Presence = ears.Presence;
        dsp.DelayLeft = ears.DelayLeft;
        dsp.DelayRight = ears.DelayRight;
        dsp.ShadowLeft = ears.ShadowLeft;
        dsp.ShadowRight = ears.ShadowRight;
    }

    // A music track, a block at a time: the fade is ramped across each block.
    private static unsafe void MixMusic(ref MusicTrack track, float* output, int frames, float volume)
    {
        if (track.Samples == null) return;

        var gain = Math.Clamp(track.Gain, 0f, 1f);
        var next = Math.Clamp(track.Gain + track.Step * frames, 0f, 1f);
        var step = (next - gain) * volume / frames;
        fixed (float* samples = track.Samples)
            MixSound(samples, track.Samples.Length, ref track.Position, volume * gain, volume * gain, step, step, 1f, true, output, frames);
        track.Gain += track.Step * frames;
        if (track.Step < 0f && track.Gain <= 0f)
            track = default;
        else if (track.Step > 0f && track.Gain >= 1f)
        {
            track.Gain = 1f;
            track.Step = 0f;
        }
    }

    public const float SoftClipKnee = 0.8f;

    public static float SoftClip(float x)
    {
        var a = MathF.Abs(x);
        if (a <= SoftClipKnee) return x;
        const float range = 1f - SoftClipKnee;
        var y = SoftClipKnee + range * MathF.Tanh((a - SoftClipKnee) / range);
        return x < 0f ? -y : y;
    }

    // Linear interpolation between source samples, so pitch variation doesn't add grit.
    // left, right: the gains at the first frame, moving by leftStep / rightStep a frame (the
    // block's ramp from the last block's gains, so a moving pan or a volume change never zippers).
    // gain, gainStep: a fade, gain at the first frame falling by gainStep a frame (0 = none).
    private static unsafe bool MixSound(float* samples, int totalSamples, ref long positionRef, float left, float right, float leftStep, float rightStep,
        float pitch, bool loop, float* output, int framesToMix, float gain = 1f, float gainStep = 0f)
    {
        if (totalSamples == 0) return true;

        // A local, not the ref: a store through output could alias it, so the ref would be
        // reloaded every frame.
        var position = positionRef;
        var advance = ToPosition(pitch);
        var ended = false;

        for (var frame = 0; frame < framesToMix; frame++)
        {
            var srcFrame = (int)(position >> 32);
            if (srcFrame >= totalSamples)
            {
                if (!loop) { ended = true; break; }
                position -= (long)totalSamples << 32;
                if (position < 0 || position >> 32 >= totalSamples) position = 0;
                srcFrame = (int)(position >> 32);
            }

            var next = srcFrame + 1 < totalSamples ? samples[srcFrame + 1] : loop ? samples[0] : 0f;
            var sample = samples[srcFrame] + (next - samples[srcFrame]) * ((int)((uint)position >> 1) * PositionFraction);
            if (gainStep > 0f)
            {
                var g = gain - gainStep * frame;
                if (g <= 0f) { ended = true; break; }
                sample *= g;
            }
            output[frame * 2] += sample * left;
            output[frame * 2 + 1] += sample * right;
            left += leftStep;
            right += rightStep;

            position += advance;
        }

        positionRef = position;
        return ended;
    }

    // A spatial voice (SpatialModel), a chunk at a time in two passes over a scratch line that
    // starts with the voice's last DelaySize samples: the source through air absorption and
    // occlusion (two one-pole low-passes), the rear shelf (a one-pole split: low + rear *
    // high) and the presence peak (plus a fixed band-pass round 3.5 kHz times its level) into the
    // line; then each ear reads the line at its own fractional delay (the
    // interaural time difference) through its head-shadow shelf (Brown and Duda's first-order
    // filter) at its own gain into its channel. Every coefficient ramps linearly from the last
    // block's to this one's across the block. (Two short loops keep their values in registers.)
    private static unsafe bool MixFiltered(float* samples, int totalSamples, ref long positionRef, float pitch, bool loop, float* output, int frames,
        float gain, float gainStep, ref VoiceDsp d, float volume, in SpatialEars ears, float* history, float* scratch, float rearPole, in Presence band)
    {
        if (totalSamples == 0) return true;

        var target = new VoiceDsp();
        SetCoefficients(ref target, ears);
        target.GainLeft = volume * ears.GainLeft;
        target.GainRight = volume * ears.GainRight;
        var inv = 1f / frames;
        var left = new Ear { Gain = d.GainLeft, Delay = d.DelayLeft, Shadow = d.ShadowLeft, X1 = d.XLeft, Y1 = d.YLeft };
        left.GainStep = (target.GainLeft - left.Gain) * inv;
        left.DelayStep = (target.DelayLeft - left.Delay) * inv;
        left.ShadowStep = (target.ShadowLeft - left.Shadow) * inv;
        var right = new Ear { Gain = d.GainRight, Delay = d.DelayRight, Shadow = d.ShadowRight, X1 = d.XRight, Y1 = d.YRight };
        right.GainStep = (target.GainRight - right.Gain) * inv;
        right.DelayStep = (target.DelayRight - right.Delay) * inv;
        right.ShadowStep = (target.ShadowRight - right.Shadow) * inv;
        float air = d.Air, airStep = (target.Air - air) * inv;
        float occ = d.Occlusion, occStep = (target.Occlusion - occ) * inv;
        float rear = d.Rear, rearStep = (target.Rear - rear) * inv;
        float pres = d.Presence, presStep = (target.Presence - pres) * inv;
        float lp1 = d.Lp1, lp2 = d.Lp2, rlp = d.RearLp;
        float rq = d.RearOut, px1 = d.PresX1, px2 = d.PresX2, py1 = d.PresY1, py2 = d.PresY2;
        float pb0 = band.B0, pa1 = band.A1, pa2 = band.A2;
        var rearKeep = 1f - rearPole;
        var position = positionRef;     // a local: see MixSound
        var advance = ToPosition(pitch);

        Buffer.MemoryCopy(history, scratch, DelaySize * sizeof(float), DelaySize * sizeof(float));
        var line = scratch + DelaySize;
        var done = false;
        for (var mixed = 0; mixed < frames; )
        {
            var n = Math.Min(ScratchFrames, frames - mixed);
            var i = 0;
            if (!done)
            {
                for (; i < n; i++)
                {
                    var srcFrame = (int)(position >> 32);
                    if (srcFrame >= totalSamples)
                    {
                        if (!loop) { done = true; break; }
                        position -= (long)totalSamples << 32;
                        if (position < 0 || position >> 32 >= totalSamples) position = 0;
                        srcFrame = (int)(position >> 32);
                    }

                    var next = srcFrame + 1 < totalSamples ? samples[srcFrame + 1] : loop ? samples[0] : 0f;
                    var sample = samples[srcFrame] + (next - samples[srcFrame]) * ((int)((uint)position >> 1) * PositionFraction);
                    if (gainStep > 0f)
                    {
                        var g = gain - gainStep * (mixed + i);
                        if (g <= 0f) { done = true; break; }
                        sample *= g;
                    }
                    position += advance;

                    // Each stage reads the one before as it was a sample ago: four short
                    // chains that run side by side instead of one long one (three samples late).
                    // The last: the presence peak, the line plus pres times a band-pass of it.
                    var bp = pb0 * (rq - px2) - pa1 * py1 - pa2 * py2;
                    line[i] = rq + pres * bp;
                    px2 = px1;
                    px1 = rq;
                    py2 = py1;
                    py1 = bp;
                    rq = rlp + rear * (lp2 - rlp);
                    rlp = rearKeep * rlp + rearPole * lp2;
                    lp2 = (1f - occ) * lp2 + occ * lp1;
                    lp1 = (1f - air) * lp1 + air * sample;
                    air += airStep;
                    occ += occStep;
                    rear += rearStep;
                    pres += presStep;
                }
            }
            // An ended source leaves silence: the delayed ear still plays out what is in the line.
            for (; i < n; i++)
                line[i] = 0f;

            MixEars(ref left, ref right, scratch, n, output + mixed * 2);

            Buffer.MemoryCopy(scratch + n, scratch, DelaySize * sizeof(float), DelaySize * sizeof(float));
            mixed += n;
        }
        Buffer.MemoryCopy(scratch, history, DelaySize * sizeof(float), DelaySize * sizeof(float));
        positionRef = position;

        // The block's end values (a voice that ended stops here anyway). States too small to hear
        // are flushed to zero so a voice going quiet never decays into denormals.
        d.GainLeft = target.GainLeft;
        d.GainRight = target.GainRight;
        d.Air = target.Air;
        d.Occlusion = target.Occlusion;
        d.Rear = target.Rear;
        d.Presence = target.Presence;
        d.DelayLeft = target.DelayLeft;
        d.DelayRight = target.DelayRight;
        d.ShadowLeft = target.ShadowLeft;
        d.ShadowRight = target.ShadowRight;
        d.Lp1 = Flush(lp1);
        d.Lp2 = Flush(lp2);
        d.RearLp = Flush(rlp);
        d.RearOut = Flush(rq);
        d.PresX1 = Flush(px1);
        d.PresX2 = Flush(px2);
        d.PresY1 = Flush(py1);
        d.PresY2 = Flush(py2);
        d.XLeft = Flush(left.X1);
        d.YLeft = Flush(left.Y1);
        d.XRight = Flush(right.X1);
        d.YRight = Flush(right.Y1);
        return done;
    }

    // The ears' reads of the line: line[DelaySize + i] is this chunk's i-th sample, and each ear
    // hears it Delay samples late, through its shelf, into its channel of output. The shelf
    // y = b0 x + b1 x1 - A1 y1 with b0 = P + Q alpha, b1 = P - Q alpha (SpatialModel), so only
    // alpha ramps. Both ears in one loop: their two filter chains run side by side.
    private static unsafe void MixEars(ref Ear left, ref Ear right, float* line, int frames, float* output)
    {
        float gl = left.Gain, glStep = left.GainStep, gr = right.Gain, grStep = right.GainStep;
        float dl = left.Delay, dlStep = left.DelayStep, dr = right.Delay, drStep = right.DelayStep;
        float al = left.Shadow, alStep = left.ShadowStep, ar = right.Shadow, arStep = right.ShadowStep;
        float xl1 = left.X1, yl1 = left.Y1, xr1 = right.X1, yr1 = right.Y1;
        const float a1 = SpatialModel.ShadowA1, p = SpatialModel.ShadowP, q = SpatialModel.ShadowQ;
        for (var i = 0; i < frames; i++)
        {
            var at = DelaySize + i - dl;
            var i0 = (int)at;
            var xl = line[i0] + (line[i0 + 1] - line[i0]) * (at - i0);
            at = DelaySize + i - dr;
            i0 = (int)at;
            var xr = line[i0] + (line[i0 + 1] - line[i0]) * (at - i0);
            var yl = (p * (xl + xl1) + q * al * (xl - xl1)) - a1 * yl1;
            var yr = (p * (xr + xr1) + q * ar * (xr - xr1)) - a1 * yr1;
            xl1 = xl;
            yl1 = yl;
            xr1 = xr;
            yr1 = yr;
            output[i * 2] += yl * gl;
            output[i * 2 + 1] += yr * gr;
            gl += glStep;
            gr += grStep;
            dl += dlStep;
            dr += drStep;
            al += alStep;
            ar += arStep;
        }
        left.Gain = gl;
        left.Delay = dl;
        left.Shadow = al;
        left.X1 = xl1;
        left.Y1 = yl1;
        right.Gain = gr;
        right.Delay = dr;
        right.Shadow = ar;
        right.X1 = xr1;
        right.Y1 = yr1;
    }

    private struct Ear
    {
        public float Gain, GainStep;
        public float Delay, DelayStep;
        public float Shadow, ShadowStep;
        public float X1, Y1;
    }

    private static float Flush(float x) => MathF.Abs(x) < 1e-20f ? 0f : x;

    // ------------------------------------------------------------------ capture

    // The mix's next frames copied into a buffer the caller owns (diagnostics: a WAV of what the
    // mixer made, muted or not). CaptureDone once it is full.
    private float[]? _capture;
    private int _captureFrames;

    public void StartCapture(float[] interleaved)
    {
        Volatile.Write(ref _captureFrames, 0);
        Volatile.Write(ref _capture, interleaved);
    }

    public bool CaptureDone => Volatile.Read(ref _capture) is { } c && Volatile.Read(ref _captureFrames) * Channels >= c.Length;

    public int CapturedFrames => Volatile.Read(ref _captureFrames);

    public void StopCapture() => Volatile.Write(ref _capture, null);

    private unsafe void Capture(float* output, int frames)
    {
        var capture = Volatile.Read(ref _capture);
        if (capture == null) return;
        var at = _captureFrames * Channels;
        var count = Math.Min(frames * Channels, capture.Length - at);
        if (count <= 0) return;
        new ReadOnlySpan<float>(output, count).CopyTo(capture.AsSpan(at, count));
        Volatile.Write(ref _captureFrames, _captureFrames + count / Channels);
    }

    // ------------------------------------------------------------------ state

    private const int DelaySize = 32;           // > the largest interaural delay (~29 samples) + 1
    private const int ScratchFrames = 512;      // a spatial voice is mixed in chunks of this many frames
    private readonly float[] _delay = new float[MaxSources * DelaySize];     // each spatial voice's last DelaySize samples
    private readonly float[] _scratch = new float[DelaySize + ScratchFrames + 1];      // +1: an ear with no delay reads one past (weighted 0)
    private readonly VoiceDsp[] _dsp = new VoiceDsp[MaxSources];

    private struct AudioSource
    {
        public int SoundIndex;
        public long Position;       // in samples, 32.32 fixed point (PositionOne)
        public float Volume;
        public float Pitch;
        public float Pan;           // a plain voice's pan (-1..1)
        public bool Spatial;        // placed round the head (Where) instead of panned
        public AudioSpatial Where;
        public bool Loop;
        public bool Playing;
        public bool Paused;         // held silent where it is (SetPaused)
        public bool Above;          // not turned down by Duck
        public uint Generation;
        public float FadeGain;      // 1 until FadeOut, then falling by FadeStep a frame to 0 (stopped)
        public float FadeStep;
    }

    // A voice's filters as the mix thread left them: the coefficients reached at the end of the
    // last block (the next block ramps from them) and the filters' memory.
    private struct VoiceDsp
    {
        public uint Generation;
        public bool Begun;
        public bool Filtered;
        public float GainLeft, GainRight;
        public float Air, Occlusion, Rear, Presence;
        public float DelayLeft, DelayRight;
        public float ShadowLeft, ShadowRight;
        public float Lp1, Lp2, RearLp;
        public float RearOut, PresX1, PresX2, PresY1, PresY2;
        public float XLeft, YLeft, XRight, YRight;

        public void ClearState()
        {
            Lp1 = Lp2 = RearLp = 0f;
            RearOut = PresX1 = PresX2 = PresY1 = PresY2 = 0f;
            XLeft = YLeft = XRight = YRight = 0f;
        }
    }

    // The presence peak's fixed band-pass (SpatialModel.PresenceBandPass); only its level ramps.
    private readonly struct Presence(float b0, float a1, float a2)
    {
        public readonly float B0 = b0, A1 = a1, A2 = a2;

        public static Presence Create()
        {
            SpatialModel.PresenceBandPass(out var b0, out var a1, out var a2);
            return new Presence(b0, a1, a2);
        }
    }

    private struct MusicTrack
    {
        public float[]? Samples;
        public long Position;
        public float Gain;
        public float Step;
    }
}
