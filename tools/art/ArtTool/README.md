# ArtTool

A headless editor for agents: it draws a game's `.mesh` and `.vfx3d` files with the engine and the game's own shaders, palettes and light, from the
sources as they are, checks them, and changes them by steps. No editor is opened, and nothing is imported until `import`. Windows only (the D3D12 driver).

```
src\noz\tools\art\art.cmd guide                 which call to use when: agents read this first (GUIDE.md)
src\noz\tools\art\art.cmd look zebra lion       words, then the paths of the pictures
src\noz\tools\art\art.cmd help look             a call's entries
src\noz\tools\art\art.cmd mcp                   the same calls for an MCP client; its pictures come with the answer
```

In a game's `.mcp.json`: `"art": { "command": "cmd", "args": ["/c", "src\\noz\\tools\\art\\art.cmd", "mcp"] }`.

`art.cmd` builds the tool the first time (about 20 s) and again whenever its source or the engine's is newer (`Upkeep.cs`), into
`<engine>/.noz/art/app/<n>`. The first call starts a program that stays (`Server.cs`): one for each game folder and build, with a window
that is never shown, ended by `art stop` or half an hour without a call. A character of 20,000 faces then takes about 0.3 s a sheet, 1 to
2 s when its file has changed. What it writes is in `<game>/.noz/art`: compiled shaders and palettes, `pictures/`, `log.txt`.

## What a game says

`art.cfg` in its root, the same file MeshConvert reads; all of it optional:

```
[look]
level = harbour             the level whose light pictures are taken in (default: editor.cfg [mesh] picture_level, else the engine's)
gloss = 1                   what the game sets Shapes3D.Gloss to
rim = 1                     ... and Shapes3D.Rim for its characters
front = -z                  where its things look at rest: +z (the default), -z, +x or -x

[vfx]                       how effects are seen; a call can say otherwise
seen = own, 12, 40/64       from where: its owner's eyes, or metres / degrees down / degrees round (4 at most)
fov = 74                    the game camera's, from top to bottom
ground = #7FA05A            a colour, a mesh, or an object of the level by its name
owner = zebra:idle          whom they come from, their measure: a mesh, a clip's first frame, several as cart, horse
eye = 1.62                  how high its eyes are

[vfx shot_*]                the same and more for those of a name; the first section that fits
at = 0,1.2,0.4              where on its owner, front +Z
up = 0,0,1                  where the effect's +Y goes
travel = 30,0.4             along that way: metres a second, seconds
tint = #FFDE70              the colour the game plays it with

[camera]                    where the game looks at its things from, a line a camera, any name: what none of them
match = pitch 64 distance 40 fov 34         shows is no fault to `check`, what is largest there comes first. Degrees down,
follow = pitch 5..25 distance 7 fov 50      metres, degrees from top to bottom; `yaw -60..60`: from ahead only

[brief]                     what `brief` tells before a work begins: sections of the game's own texts
all = docs/art.md#Rules
characters = docs/people.md#Look, docs/said.md

[import]
run = import.cmd            the game's own importer (default: import.cmd where there is one, else the engine's)

[approved]                  the finished ones a new one has to fit beside, a line a kind
characters = zebra, lion
```

The rest is `editor.cfg`'s: `[source]`, `[mesh] flat_normals`, `[look] model_neutral`.

## The code

- `Game.cs` the project: names to files, palettes, light. `Host.cs` the engine without an editor. `Model.cs` a `.mesh` made in memory
  into what the game draws, posed, with all it holds: `Whole` (the engine's `MeshWhole`) numbers the faces of a mesh and of its
  props through, and every call names, checks, compares and measures by it. `Past.cs` the same at a git revision, its props as they were.
- `Motion.cs` a clip on a mesh, posed by the engine and measured (feet, speeds); `Stance.cs` its numbers and what is different in words;
  `Clips.cs` which clip a name means, and one of another skeleton put onto this one (MeshConvert's `clip` rule).
- `Source.cs` what runs in time: a picture at any time, and its course. From that come the moments a sheet shows, two in step, and the
  strip with bars and curves under the pictures (`Timeline.cs`). A new kind of thing to look at is a new `ISource`.
- `Effect.cs` a `.vfx3d` as it plays in the game (`[vfx]` above): the same steps from the same seed each time. `Strength.cs` how strong
  it is, measured by the engine's `MomentPictures` like the film of a running game, and two held against each other. `EffectSheet.cs`
  its `look` and `compare`. `GameView` in `Picture.cs` is the game's camera: a part of its picture, with the level's sun and glow.
- `Stage.cs` every sheet is lanes (meshes or versions) at some moments (rest, a clip's frames) from some views. `Picture.cs` takes the
  pictures, `Sheet.cs` puts them together. `Choice.cs` names faces by words. `Difference.cs` says what changed.
- `Cameras.cs` where the game sees its things from, and the state a mesh is in (`without`, `with`).
- `Faults.cs` what is broken in a mesh, `Approved.cs` what is unlike the approved ones.
- `Steps.cs` what an edit can do, `Drafts.cs` what is not saved yet: under `.noz/art/drafts`, put together with what others wrote
  (`MeshMerge`) before it goes into the file.
- `Brief.cs`, `Look.cs`, `Check.cs`, `Compare.cs`, `Edit.cs` (with save and import) the calls; `Calls.cs` lists them; a new one is an entry there, for the command line, MCP and the help at once.
