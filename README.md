# NoZ

A game engine written in C#: 2D at its core, with a 3D extension (`src/NoZ.Graphics3D`) and an
editor, on Windows (Win32, WASAPI, Direct3D 12) and macOS (AppKit, Core Audio, Metal; there the
editor only imports). It belongs to no game. `docs/Overview.md` describes its systems; this page
says where each part is written down.

## Requirements

- .NET 11 SDK

```
winget install Microsoft.DotNet.SDK.11
```

## Project Structure

- `src/` - a folder for each project, named as it is:
  - `NoZ.Engine` the core and 2D, `NoZ.Graphics3D` the 3D engine, `NoZ.Diagnostics` the agents' channel
    into a running game (`NoZ.Diagnostics.Graphics3D`: the film of its effects and of how its characters move, and `ssao`; `NoZ.Diagnostics.Steam`:
    how it stands with Steam), `NoZ.NetGame` commands and snapshots of a Quake-style network game, for the
    games that ask for it, `NoZ.Generators` the source generators
  - `NoZ.Windows`, `NoZ.MacOS`, `NoZ.D3D12`, `NoZ.Metal`, `NoZ.Steam`, `NoZ.Cli` the platforms and drivers
    (`NoZ.Apple`: what the two Apple ones share)
  - `NoZ.Editor` the editor, `NoZ.Editor.Graphics3D` its 3D editors
  - Without an editor, for it and for tools, and no part of the engine: `NoZ.Editor.Import` the source
    formats and what makes a game's assets of them (`import`), `NoZ.Editor.MeshTools` edits, merges and
    checks of a `.mesh`; under both `NoZ.Editor.Graphics3D.Kernel` (the hot loops, always optimized)
    and `.Anim` (clips and levels as text)
  - `Hosts/` the programs: `NoZ.Editor.Desktop`, start-up only
- `assets/` - `engine/`, `graphics3d/` (each `.hlsl` with a hand-written `.metal` twin) and `editor/`, the
  editor's own. A game imports the first two.
- `tests/` - a project for each one tested, a folder for each feature
- `docs/`, `tools/` (scripts, and programs of their own, not in `NoZ.slnx` and built by neither the engine nor a game)
  - `tools/art` models, rigs, clips, worn items, icons and pictures for a game, and checks of them
    ([README](tools/art/README.md))
  - `tools/design` a design site for a game and its agents' tools ([README](tools/design/README.md))
  - `tools/mcp` is what a game's `.mcp.json` starts for each of its servers, so that a session in a worktree just made has
    the tools ([README](tools/mcp/README.md))
  - `tools/drive` drives a running game and the editor for agents: an MCP server and a shell command, for a small
    program of the game's own ([README](tools/drive/README.md))
  - `tools/eng` a game's start scripts for Windows (`game`, `editor`, `import`) and what builds only when it must,
    and its tests and builds on a Mac over ssh
    ([README](tools/eng/README.md))
  - `tools/shaders` holds each `.metal` against its `.hlsl` and compiles it on a Mac ([README](tools/shaders/README.md))
  - `tools/sound` finds, judges and exports sounds from a library on your PC; Python ([README](tools/sound/README.md))

Inside a project a folder is a feature, in PascalCase; a new project is only for something that ships or
is built apart. Namespaces don't follow the folders. A package's version is in `Directory.Packages.props`.

## Where each part is written down

- 3D rendering, lighting, levels, view models: [src/NoZ.Graphics3D/README.md](src/NoZ.Graphics3D/README.md).
  It covers the changes below; read it for the details.
  - **A second view of the world (a scope).** `SceneView3D` draws the frame's marked world draws
    again into a render texture with another projection (`Graphics.RedrawScene`, between two
    `Graphics.DrawMark`s; `src/NoZ.Engine/Graphics/Graphics.Redraw.cs` says what is copied and what is
    left out). The lens (`view_lens3d`) shows that picture on a scope's glass. Off the eye the
    glass reads as glass: `ViewLens3D.Haze` blurs it, greys it, hazes it and adds a sheen;
    `SceneView3D.Texel`, the picture's texel, spaces the taps of its smooth blur. The surround is the world round a scope,
    softened while aiming. `SetSurroundSize`, `BeginSurround` and `DrawSurround` (`view_surround3d`)
    do it: the view again at a quarter size, a blur, then drawn over the scene, clear of the glass,
    behind the view model's depth range. `HiddenOutline3D.DrawAgain` puts that frame's outlines
    back on top. `SceneView3D.Init(lensShader, surroundShader)` takes both shaders.
  - **Level lamps on characters.** A level's own lamps (`Lights3D.SetLevelLights`) are marked
    with `Lights3D.LevelFlag` in the light's second texel. On a character (a draw with
    `Shapes3D.Rim` > 0) such a lamp loses `Environment3D.CharacterLampNeutral` (0.8 by default)
    of its colour cast, and keeps its luminance. The baked light does the same
    (`BakedLight3D.CharacterNeutral`). A frame's own lights (a muzzle flash, fire) keep their
    colour. `lighting3d.hlsli` / `.metali` (`point_lights`) read it from `Environment3D.Tone.y`.
  - **Review and picture cameras.** `LevelReviewCamera` reads a level's `qa_*` review markers and
    its picture camera `camera_portal` (names a project can change). Both the game and the editor's `level shots` use it.
    See [LevelFormat.md](docs/LevelFormat.md) "The picture camera".
  - **Gates in the navmesh.** `LevelNavBake` gives each marker named by the level's
    `area_markers` prefix (a gate) an area of its own (`MarkerArea`). A shut gate then closes
    only the floor under it.
- The draw sort, instancing and their limits: [docs/graphics-instancing.md](docs/graphics-instancing.md).
- Audio: [docs/Audio.md](docs/Audio.md). The mixer's read position is
  32.32 fixed point, so a long sound keeps its pitch. `PlaySpatial` takes a `start` in seconds,
  for a cue joined late.
- Assets (`src/NoZ.Engine/Assets/Asset.cs`): an asset gets a place in the asset list (`Index`, for an
  `AssetHandle`) only when a handle is first made for it. Nothing else holds an asset, so one
  made at run time that nobody keeps (a level's own meshes, an editor preview) is freed.
- Text: `Graphics.MeasureTextInk` (`TextRender.MeasureInk`) gives the box round a line's visible
  ink, from each glyph's `InkMin` / `InkMax`. Use it to centre the glyphs themselves, not the
  line's advance. `TextLine` (`src/NoZ.Engine/Text/TextLine.cs`) formats a line into the caller's own
  buffer, so text that changes every frame allocates nothing. `Font.Read` reads a font file without the registry, for tools and tests.
- A network game, from an example of it: [docs/NetGame.md](docs/NetGame.md); its commands and snapshots:
  [src/NoZ.NetGame/README.md](src/NoZ.NetGame/README.md).
- The gamepad: the menus' focus, and in play the sticks' maths, the rumble and the zones fitted to a pad:
  [docs/PadFocus.md](docs/PadFocus.md).
- Full screen or a window (`src/NoZ.Engine/Platform/DisplayMode.cs`): the launch arguments, Alt+Enter,
  the system's own button, and when to save the window's place (`WindowPlace`): once it rests. `Configure`
  before the window, `Init` with what saves the player's choice and the place, `Update` each frame, `Set` from the settings row; a `--background` run
  stays a window.
- Saved data (`src/NoZ.Engine/Platform/DesktopFiles.cs`): `SavePersistentData` returns false when
  nothing was saved. `ReadPersistentData` tells a missing file from one it can't read
  (`PersistentRead.Unreadable`, after a few quick retries on a busy file).
- Shaders without DXC: an import on a Mac packs only the `.metal` source. Direct3D 12 refuses such
  a shader by name and says to run the import on Windows
  (`src/NoZ.D3D12/D3D12GraphicsDriver.Shaders.cs`; [src/NoZ.Metal/README.md](src/NoZ.Metal/README.md)).
- The agents' channel into a running game, `--alloc-check`:
  [src/NoZ.Diagnostics/README.md](src/NoZ.Diagnostics/README.md).
- The editor's own pages: `docs/` (formats, the editor's start, nested editors, live
  capture, F11 notes, baked light, 3D effects), and [src/NoZ.Editor.Graphics3D/README.md](src/NoZ.Editor.Graphics3D/README.md).

## Building

```
dotnet build NoZ.slnx
dotnet test NoZ.slnx --no-build
```

The benchmarks among the tests stay out; `NOZ_BENCH=1` runs them.

A test that binds a pipe, a socket or a port has `[Trait("Binds", "loopback")]`, in every test project, those under `tools/` too.
All of them run by default; where a sandbox refuses it (on macOS a named pipe is a socket as well), leave them out:

```
dotnet test NoZ.slnx --no-build --filter "Binds!=loopback"
```

The output goes to `artifacts/` (not in git). The engine uses no packages, the editor a few from NuGet
(images, polygon clipping), which the build fetches by itself.

The editor, on the project in the current folder:

```
dotnet run --project <the engine>/src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj -- --project .
```

`import --project .` in place of `--project .` imports every asset and exits.

## In a game

The engine lies whole in the game's `src/noz`, its tests and docs with it. Two folders above it the
game's `Directory.Build.props` comes first, so the game says where the output goes.

- The switch for the diagnostics is `NoZDiagnostics` (`NOZ_DIAGNOSTICS` in code), on unless the game
  says `false`, as a shipping build does.
- `<NoZGameTests>MyGame.Tests</NoZGameTests>` lets that test project see the engine's internals.
- What differs from game to game is a setting the game gives at its start, never a change here: the
  sound of a wall and of the air (`SpatialModel.OccludedGain`, `OccludedCutoff`, `AirDistance`), the
  Steam app id, the look (`Environment3D`, the palettes).
- Tests on a game's assets, or on Valve's SDK, run only inside a game. On its own the engine skips
  them and says so.

## License

MIT (`LICENSE`). Code and data of others, with their licenses: `THIRD-PARTY.md`.
