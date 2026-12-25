# tools/art

Programs that make and check a game's art. Built beside the engine from its source, in no game's build and not in `NoZ.slnx`; a game
needs only to have the engine at `src/noz`.

- [`ArtTool`](ArtTool/README.md), started by `art.cmd`: a headless editor for agents: a `.mesh` seen as the game draws it, without an
  import, checked, compared with what it was, and changed
- [`MeshConvert`](MeshConvert/README.md) models made elsewhere (GLB, FBX) to `.mesh`, rigs, clips, worn items, icons, pictures
- `tests/ArtTool.Tests`, `tests/MeshConvert.Tests` their tests, on models and clips made by code
- `speed.cmd` (`tests/ArtTool.Speed`): how long every call takes that an agent makes while it models, on a person of 20,000 triangles with twenty clips, beside the
  table that was kept last; about a minute. Run it before and after a change to what a call works out, on a PC as busy as the first time; `--keep` writes the table anew

```
dotnet build tools/art/Art.slnx
dotnet test tools/art/Art.slnx --no-build
```

MeshConvert's tests take about two minutes and most of the processor: they run a class a thread. A long test goes in a class of its own, or
the whole run waits for it. A test's files go through `TestPaths.Scratch`; the game the tests work for is `Fixtures/project` with what
`TestProject.cs` adds to it.

## In a game

From the game's root, with the engine as its submodule:

```
src\noz\tools\art\art.cmd guide
dotnet build src/noz/tools/art/MeshConvert
dotnet run --no-build --project src/noz/tools/art/MeshConvert -- rig check assets/character/guard.mesh
```

What differs between games (the palette's rows, who the characters are and how tall, the guns) is in `art.cfg` in the game's root,
beside `editor.cfg`: [its entries](MeshConvert/README.md#artcfg). No game's name, asset or rule goes in here, and none of its models
into the tests: a check of a game's own files is a test in that game.
