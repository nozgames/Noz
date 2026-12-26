# NoZ.Diagnostics

What agents and tests see of a running game, and how they drive it. A game references this
project only in its development builds; the engine knows it only through function pointers
(`DiagHooks`, `ToolFrame`, `AllocCheck.OnFrame`), so a shipping build holds none of it. It may
allocate; what it allocates on the main thread is booked as its own (`DiagHooks.AddWorkBytes`).

A game calls each `Init(args)` at its start, under its own `#if`; without its option each does
nothing.

- **The pipe** (`Diag.cs`): `--diag <name>` serves a named pipe with commands as lines of JSON.
  `Diag.AddCommand` adds a game's own; `help` lists them all. The engine's: `DiagBuiltins.cs`.
- **At most so many frames a second** (`Diag.cs`): `--diag-fps <n>`, with a pipe or without one, for a game that
  a script or a test starts in the background: the graphics card is shared.
- **Notes with F11** (`Annotate/`): [docs/Annotate.md](../../docs/Annotate.md).
- **Allocations** (`DiagAllocs.cs`): `--alloc-check` warns of every frame after the first five
  seconds that allocated managed memory on the main thread, with the bytes and the phase of the
  frame they came in; `DiagAllocs.Report()`, after the application has run, says PASS or FAIL and
  sets `Environment.ExitCode` to 1 on a fail, which a `Main` with a result of its own has to
  return. The command `allocs` has the counts so far. The counting itself is the engine's, in every
  build (`src/NoZ.Engine/Profiling/AllocCheck.cs`): a game calls `AllocCheck.Start()` at the end of its
  start and `AllocCheck.Next(nowMs)` at one place of every frame, which returns the bytes (for a stats
  overlay), and says `AllocCheck.SkipFrame()` where it does something once (a level load) or
  `AllocCheck.Accept(bytes)` for a log line it writes during play.
- **Pictures.** `--screenshot <png> [--screenshot-after <s>]` (`ScreenshotArg.cs`) saves frames so many
  seconds after the start, without a pipe; `Init(args, before)` lets a game set each one up, and `Done` says when
  none is still to come. `framestrip <dir> <count> <every ms> [delay ms]`
  (`FrameStrip.cs`: a game hands its command lines to `FrameStrip.TryCommand`) saves a run of frames, to see a
  motion that one picture hides. The command `frame` saves one, `burst` many, by their times.
- **As a player does it** (`DiagInput.cs`, by the same hand-over: `DiagInput.TryCommand`): `key <name>`,
  `mouse <x> <y> [click]`, `window <w> <h>`. The command `texts` says where on the screen each text of the UI is.
- **With another part of the engine**, each a project of its own so that a game without that part doesn't get
  it: `src/NoZ.Diagnostics.Steam` (`SteamDiag.Json`: how it stands with Steam, for a game's own `net` query) and
  `src/NoZ.Diagnostics.Graphics3D` (`SsaoDiag`: `ssao`, asked, switched and tuned; `Init` with how the game turns
  it on and what the player's setting says).
- **A film of the game's effects, and of how its characters move** (`--moments`): a project of its own, `src/NoZ.Diagnostics.Graphics3D`, as it needs the
  3D engine: [docs/Vfx3D.md "Moments"](../../docs/Vfx3D.md#moments).
- **A film's sound** (`FilmSound.cs`): the mix as a WAV, in the same steps as the pictures, for `--moments-sound` and for a film of
  the game's own: [docs/Audio.md "Capture"](../../docs/Audio.md#capture).
- **Does it stand out** (`StandOut.cs`, on the colours, blurs and masks of `EyePixels.cs`): from pictures of one still moment, with a
  thing and without it, how well it stands off its ground, for everybody's eyes, in lightness alone and to red-green blind eyes, how much
  of its outline is lost, and how much it draws the eye against others. A game says which pixels are the thing's (`StandOut.Painted`
  finds them between two pictures, or ids it draws), what counts as its ground, what colour weighs against lightness, and which numbers are good enough. From a shell:
  `art stands` (tools/art).
- `JsonArray.AddNode` (`JsonArrayExtensions.cs`) adds to an array without the reflection that `Add(text)` needs
  (docs/Annotate.md "JSON without reflection").
