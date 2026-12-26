# Audio

The engine mixes every sound itself (`src/NoZ.Engine/Audio/SoftwareMixer.cs`) on the audio
driver's thread: WASAPI on Windows (`src/NoZ.Windows/WasapiAudioDriver.cs`), a Core Audio output
unit on a Mac (`src/NoZ.MacOS/AppleAudioDriver.cs`). Both drivers hand their buffer to the same
`SoftwareMixer.Mix`, so everything below is one code path on both systems. Managed, in-process, no
native library, nothing allocated while mixing.

- 44.1 kHz, stereo float out, mono sources, 132 voices (`SoftwareMixer.MaxSources`).
- Interpolated pitch, soft clip at the end. A voice's read position is 32.32 fixed point, so a
  sound keeps its exact pitch however far into it a voice is (`LongSoundTests`:
  62 s of a sine, across its loop points, in a slow glide, and past 6 min 20 s). Never a `float`,
  which rounds the pitch more the further in it reads (up to 27 cents off past 6 s, then worse) and
  stands still at 2^24 samples; nor a `double`, which makes a plain voice cost over five times as much.
- Master / Sound / Music volumes; one music track cross-fading over 0.5 s.
- Every gain and filter setting is ramped linearly across the block it changes in, so a moving
  source, a volume change or a fade never clicks.
- Without a sound output (headphones pulled out, none at the start) the voices go on and end unheard
  (`NoOutput`), and the drivers ask for one every 2 s.
- `Audio.Muted` mixes exactly as usual and writes silence (so the mixer's cost, its counters and
  a capture are the same muted or not).

## Two kinds of voice

**Plain** (`Audio.Play(sound, volume, pitch, loop, pan)`, `Audio.SetPan`): an equal-power pan
(`Audio.PanGains`), normalized so the centre is 1 / 1 and a hard side is
√2 / 0 (the same power). The UI, music, your own weapon, stingers.

**Spatial** (`Audio.PlaySpatial(sound, volume, pitch, loop, in AudioSpatial)`,
`Audio.SetSpatial(handle, where)`): the voice is placed around the listener's head, and the mixer
works out what each ear hears.

```csharp
var where = AudioSpatial.FromWorld(eye, right, up, forward, source, nearDistance: 1f, occlusion: 0f);
var handle = Audio.PlaySpatial(sound, volume, 1f, false, where);
```

A last argument, `start`, begins that many seconds into the sound, ramped in over its first block: a
cue heard late joins where its picture is.

`AudioSpatial` holds:

| Field | Meaning |
|-------|---------|
| `Direction` | unit vector in listener space: X right, Y up, Z ahead |
| `Distance` | metres (air absorption) |
| `Occlusion` | 0 open .. 1 blocked (the caller decides how: rays, portals) |
| `Focus` | 0..1, how much of the direction to apply; `FromWorld` fades it in over `nearDistance` so a sound on top of you doesn't flip from ear to ear |

Volume and distance attenuation stay the caller's (its falloff over distance).
`Azimuth` / `Elevation` are degrees for diagnostics (azimuth 0 ahead, +90 right, ±180 behind).

## The spatial model

`SpatialModel.Compute(in AudioSpatial, SpatialMode, out SpatialEars)` (`AudioSpatial.cs`) turns
a place into each ear's settings, once per voice per block; the mixer then runs them per sample.
It is a spherical head (Brown and Duda's structural model, without pinnae) tuned to the level
differences a real head gives, plus two front/back colourings standing in for the pinna:

| Cue | How | Knobs (default) |
|-----|-----|-----------------|
| Arrival time (ITD) | Woodworth's formula per ear, a fractional delay line of 32 samples per voice: 0.13 ms at 15°, 0.26 at 30°, 0.38 at 45°, 0.66 ms (29 samples) on the far ear at 90° | `ItdScale` 1 (at most 1.05); `HeadRadius` 0.0875 m, `SpeedOfSound` 343 |
| Head shadow | a one-pole / one-zero shelf per ear above ~1 kHz (bilinear transform, the pole fixed by the head size, only the zero moves), growing with the cosine c to that ear's axis: the near ear up to `NearBoostDb` (× c), the far ear down to `ShadowDb` × (u − `BrightSpot` u⁴), u = −c: −2.8 dB at 15°, −5.4 at 30°, −7.4 at 45°, −8.8 at 60°, −9.7 at 90° (the sphere's bright spot); flat dead ahead and behind | `NearBoostDb` 3.5, `ShadowDb` 11, `BrightSpot` 0.12 |
| Level (ILD) | a small constant-power broadband split by the source's side, the 1–3 dB a head gives at low frequencies (the shadow does the highs); speakers a full pan | `LevelDepthHeadphones` 0.25, `LevelDepthSpeakers` 1 |
| Front | a presence peak: a fixed band-pass round 3.5 kHz (Q 1, Blauert's frontal band) added at `PresenceDb` × the front/back cosine (`Direction.Z`), none from the ear axis back | `PresenceDb` 3 (`PresenceHz`, `PresenceQ`) |
| Back | a high shelf at 2.5 kHz and a broadband cut, weighted by w = (`RearStart` − z) / (`RearStart` + 1), 0..1: nothing ahead of 73°, then steadily to −`RearDb` above the shelf and −`RearGainDb` overall dead behind (90° gets −1.5 dB above the shelf, 135° −7 dB) | `RearDb` 10.5, `RearGainDb` 1.4, `RearStart` 0.3 (`RearShelfHz` 2500) |
| Air | a one-pole low-pass whose cutoff falls with distance: 20 kHz / (1 + d / `AirDistance`), at least `AirFloor`: 12.3 kHz at 10 m, 8.9 at 20 m, 7.8 at 25. About real air (20 °C, half humid: 3 dB at 10 kHz over 20 m), so a shot keeps its edge across a room. A sound 25 m ahead keeps more above 4 kHz than the same one 3 m behind, and far more than an occluded one. A smaller `AirDistance` makes far sounds dull rather than far: leave how far a sound is to its volume | `AirDistance` 16 m, `AirFloor` 2500 Hz |
| Occlusion | gain 0.7 (−3 dB) and a two-pole low-pass to 1800 Hz at full occlusion: a wall says where a sound is and lays no blanket over it (at 0.5 and 800 Hz a gunshot behind a corner lost 14 to 16 dB, and in a room full of cover most are behind one). A caller may take less of it, or more | `OccludedGain`, `OccludedCutoff` |

The knobs are static fields of `SpatialModel` read by `Compute` every block, so a listening
session can change them live (a diagnostic command of the game's);
`SpatialModel.Defaults()` puts them back. They are not saved.

**Measured** through the real mixer on an impulse (`SpatialAudioTests`,
`AzimuthTableIsNearARealHead` prints the whole table for ±15° steps to 180°; with
`NOZ_SPATIAL_REPORT=1` it also writes it to `%TEMP%/noz_spatial_table.txt`): the
interaural delay by cross-correlation, the level difference per band (a third of an octave) and
each ear against a source dead ahead. Right over left ear, dB, against a real head (Feddersen et
al. 1957 and the MIT KEMAR set, rounded; the test holds the model within ±3 dB of it):

| Azimuth | ITD ms | 250 Hz | 500 Hz | 1 kHz | 2 kHz | 4 kHz | 8 kHz | reference 4 / 8 kHz |
|---------|--------|--------|--------|-------|-------|-------|-------|---------------------|
| 15° | 0.136 | 0.7 | 1.0 | 1.9 | 3.2 | 4.2 | 5.0 | 4 / 5 |
| 30° | 0.265 | 1.3 | 1.9 | 3.4 | 5.8 | 7.8 | 9.7 | 7 / 9 |
| 45° | 0.386 | 1.8 | 2.6 | 4.5 | 7.5 | 10.2 | 12.1 | 9 / 12 |
| 60° | 0.495 | 2.2 | 3.1 | 5.2 | 8.7 | 12.0 | 14.7 | 11 / 14 |
| 90° | 0.659 | 2.6 | 3.5 | 5.8 | 9.5 | 13.0 | 15.1 | 11 / 15 |

The two ears together stay within ±0.6 dB of dead ahead above 2 kHz out to 75°, then dull steadily to the back:
behind against ahead −1.5 dB at 250 Hz, −9.6 dB at 4 kHz, −12.2 dB at 8 kHz. A stronger shadow or split reads as hard right
for a sound ahead-right, and without the frontal peak sounds ahead drift toward the side or behind.

Elevation only reaches the model through the lateral angle and the front/back cosine (a source
overhead is centred and undelayed); there are no pinna notches, so up and down are not told apart
by the model itself.

### Modes (`Audio.SpatialMode`)

- **Headphones** (default): everything above.
- **Speakers**: no arrival delay (it smears between two speakers and the room), 30% of the head
  shadow, the level as a full constant-power pan; the presence peak, the rear shelf, air and
  occlusion stay.
- **Off**: a balance pan with width 0.75 from the direction's X, no filters.
  The A/B for listening tests.

## The mix

Per voice per block (`SoftwareMixer.Mix`):

1. A voice slot carries a generation; per-voice DSP state (`VoiceDsp`) is reset when the slot is
   reused, so a new sound never inherits another's filter history.
2. Plain voices without filters take the cheap path (`MixSound`, ramped gains).
3. Spatial voices take `MixFiltered` in chunks of 512 frames: a mono pass (resample, air,
   occlusion, rear shelf, the presence band-pass: fixed coefficients, only its level ramps) into
   a scratch line that keeps the voice's last 32 samples of history,
   then an ears pass that reads both delays and runs both shadow filters in one loop. The filter
   stages are written decoupled (each reads its input's previous value) so the CPU overlaps them.
4. Filter states under 1e-20 are flushed to zero (no denormals in tails).

**Cost** (`SpatialAudioTests.AFullMixerCostsWellUnderAMillisecondPerBlock`,
`NOZ_AUDIO_BENCH=1` for 6000 blocks, Release, 441-frame blocks = 10 ms): 104 moving spatial
voices about 0.35 ms median a block (3.5% of real time; the presence
stage added ~8%), 104 plain voices about 0.13 ms, with games running beside it. In game the
mixer reports its own cost: `SoftwareMixer.LastMixTicks`, `MaxMixTicks`, `TotalMixTicks`,
`MixCount`, `LastVoices`, `LastSpatialVoices` (`Audio.Mixer`).

## Capture

`SoftwareMixer.StartCapture(float[] interleaved)` records the next frames of the final mix
(before the mute) into the buffer; `CaptureDone`, `CapturedFrames`, `StopCapture`. The
spatial audio tests listen to the mix through it.

A film made in steps takes its sound with `FilmSound` (`src/NoZ.Diagnostics`): it holds the mixer (`SoftwareMixer.Hold`), so that
the device hears silence and every voice stands, and mixes exactly one step for each step of the film into a 16-bit stereo WAV, muted or
not and however long. `--moments-sound` does it for a game's moments ([Vfx3D.md](Vfx3D.md#the-sound)). A film of the game's own:

```csharp
_sound = FilmSound.Begin();             // null without the engine's mixer; held until Dispose
_sound.Open(Path.Combine(dir, "film.wav"));
_sound.Step(stepMs / 1000.0);           // once a step, before the game takes it (Application.PreFrame)
```

`Seconds` is then where in the WAV the game as it stands is heard: written beside each picture (or the first, with the time of a replay it
shows), nothing has to be lined up by hand.

## The room

`Audio.Room` (0..1, `RoomEcho`): how loud the room answers. The mixer mixes the spatial voices first, sends what they add up to
through two single echoes (90 and 145 ms, a hall's far sides) and a feedback delay network of four lines (down 60 dB after about
0.9 s, the highs sooner, nothing under about 125 Hz), and lays the music and the panned voices over it, so that a menu and the
like stay dry. The game sets it with the level (0.1 is a big open hall, plain to hear and never loud). At 0 it costs nothing.
`Audio.RoomShape` says what room it is, that hall by default: the two echoes in seconds, how much comes round again (how long it
rings), how fast the highs go and what is kept out below. Set it with the level too, before `Room`. `RoomEchoTests` holds how
long and how loud.

## Later

- Pinna / elevation cues (a notch moving with elevation), a measured HRTF, Doppler, occlusion through doors and portals rather
  than rays, SIMD for the ears pass.
