# Baked light

A level's indirect light, computed once by an agent or a button and kept in a file beside the
level: how much sky every surface sees, sunlight bounced in the colour of what it bounced off,
lamps stopped by walls, the light of glowing parts, and a grid of probes that gives everything
that moves the same light. No hand placement: no light volumes, no lightmap UVs, no probes to set.

The file is `<level>.lighting` beside the `.level` (`ch1_x.level`, `ch1_x.lighting`); making it is a
**bake**. A level that has one is drawn with it; one without is lit by its environment's flat
ambient, pixel for pixel as before baked light existed. An import only reads the file, it never
bakes.

The sun's own light and its shadow are not in the bake: they stay in the shader (shadow maps).

| Code | What |
|---|---|
| `src/NoZ.Editor.Graphics3D.Kernel/Bake/` | the baker, in the project compiled optimised in every configuration: `BakeScene` (what is lit), `BakeCharts` (the texels), `BakeRayTree`, `LightBaker`, `BakeProbes`, `BakeLook` (layers to light), `BakePreview` |
| `src/NoZ.Editor.Graphics3D/Bake/` | `LevelBakeInput` (`.level` to `BakeScene`), `LevelBakeFile` (`<level>.lighting`), `LevelBake` (the entry point), `LevelBakeCommand` (the command line), `LevelBakeCompare` (two files held against each other), `LevelBakeKeys` (the settings) |
| `eng/mac/bake.sh`, `eng/mac/bake-there.sh` | the bake on the Mac, from Windows |
| `src/NoZ.Editor.Graphics3D/Bake/LevelBakeJob.cs`, `Level/LevelEditor.Bake.cs` | the level editor's bake, in the background |
| `src/NoZ.Graphics3D/Levels/LevelBakedLight.cs` | `LevelBakedLight` (what a `Level3D` carries) and `BakedLight3D` (the running level's, read by `Shapes3D`) |
| `tests/NoZ.Editor.Graphics3D.Tests/Level/LightBakeTests.cs`, `LevelBakePackTests.cs` | scenes whose light is known; what the import packs |

## On the Mac

**Agents bake on the Mac**, from the worktree whose level it is (Git Bash):

```bash
eng/mac/mac.sh bake <level> [<level>...]     # <level>.lighting beside each .level, when it is done
eng/mac/mac.sh bake <level> --draft          # coarse, about 10 s: to try, never to keep
eng/mac/mac.sh bake stop                     # end this worktree's bake
eng/mac/mac.sh bake clean                    # before the worktree goes: its folder there
```

Then `import`, as after any bake. On the PC (the command below) an agent bakes only when the Mac can't
be reached, and says so in its report: beside other agents' work a room took 41 to 51 minutes there. The
user bakes where they like: `editor bake <level>` here, `editor bake <level> --on mac` there.

- **What is baked** is the worktree as it is, uncommitted changes too, sent as `mac.sh play` sends it
  (the game's docs/mac.md): about 30 s the first time, then the changed files. The import is not needed.
- **All of the Mac's cores, one level after another.** A bake waits in line behind a publish, a test
  run or another worktree's bake there, and says what it waits for.
- **A file comes back whole or not at all**: fetched beside the build output, its hash compared, then
  moved into place. A level that fails leaves its file as it was, says why, and the others go on (exit 1).
- **Nothing is left running** by a call that was stopped or a connection that was lost: the bake there
  ends within seconds (a minute when the line just goes silent).

| Level (Apple M6, 2026-12-23) | Texels | Rays | Bake | of it the final gather |
|---|---|---|---|---|
| `ch1_cloister` | 2.77 M | 4,175 M | 75 s | 35 s |
| `hub` | 2.53 M | 4,217 M | 84 s | 38 s |
| `ch1_great_hall` | 3.30 M | 5,354 M | 148 s | 63 s |

**It is the same light.** The bytes differ (most likely the two systems' maths libraries, which round their last bits
differently), what is seen does not: "Comparing two bakes". A Mac's bake reads as current on the PC.

## Comparing two bakes

```bat
noz bake <level> --compare <other.lighting> [--out <file>]
```

How far the level's lighting file (or the one at `--out`) is from another, **as seen on screen**: both
are put together as the import does it and light the same places through the same shading, grade and
tonemap (without the fog), every texel and a mover at every probe. It prints the mean and the largest
difference in steps of 255, where that is, and the shares over 1, 2 and 4; texels inside other
geometry, which nobody sees, apart. Exit 1 when it is not the same light: a mean over 0.1, more than
one place in 100,000 over 2, any over 4, or a probe valid in only one. It takes about ten seconds and
works across baker versions, so **hold a change of the baker to it**: bake before and after, compare.

PC against Mac, the same inputs:

| Level | Texels: mean, largest | Probes: largest |
|---|---|---|
| `ch1_cloister` | under 0.001, 1.2 (0.002 % over 1) | 0.4 |
| `ch1_great_hall` | under 0.001, 0.9 | 0.1 |
| `hub` | under 0.001, under 0.1 | under 0.1 |

A draft of the Cloister against its bake: mean 2.6, 30 % over 2.

## The command

```bat
noz bake <level>...                      # bakes each, writes <level>.lighting beside the .level
noz bake <level>... --check              # says current, stale or missing for each; exit 1 when one is not current or a draft
noz bake --check --all                   # every level that has a lighting file (what publish asks)
noz bake <level> --draft                 # 0.2 m, few rays: for trying a change of the baker, never to keep
noz bake <level> --use --out <file> --preview <folder> --views <file> [--size <w>x<h>]
                 [--figures "x,y,z; ..."] [--look bake_min=0.4,bake_bounce=1.2] [--pick "<view>:<x>,<y>; ..."]
```

While it runs it names each stage and, every 10 s, how far it is. `noz` is the editor's executable (`artifacts/NoZ.Editor.Desktop/bin/<config>/net11.0/win-x64/noz.exe`),
run from the project's folder or with `--project`; `editor bake <level>` is the same for a person. Also `--texel <m>`, `--threads <n>`.

The **preview** casts the level from each camera of `--views` (a line is
`<name> <x> <y> <z> <pitch> <yaw> <fov>`, the arguments of the game's `freecam`) and writes three
pictures: `_flat` (as the game lights it today), `_light` (the baked light alone) and `_full`
(baked light, sun, lamps and colours). It reads the same 8-bit texture and bilinear weights the
shader will. `--figures` stands a person-sized dummy lit by the probes at each point. `--look`
tries settings without writing them, `--pick` names what a pixel shows.

An import never bakes.

## Settings

Six optional numbers in the `.level`'s `environment` block. They are applied when the level is
imported: changing one needs **no new bake**.

| Key | Default | |
|---|---|---|
| `bake_sky` | 1.2 | the sky's light. 1: open ground has exactly `ambient_up` |
| `bake_bounce` | 1.7 | sunlight off the surfaces it lands on. 1: what physics gives for the level's sun |
| `bake_bounce_saturation` | 0.8 | how much of the surfaces' colour the bounce carries; 0: grey |
| `bake_lamps` | 0.4 | lamps' bounce and the light of glowing parts |
| `bake_min` | 0.6 | the least light anywhere, as a share of `ambient_up`, on the level and on what moves |

The colours come from the environment that is there (`ambient_up`, `sun_color`, `sun_intensity`);
the sky's shape (more horizon on walls, more zenith on floors) from `sky_horizon` and `sky_zenith`.
`ambient_down` and the hemisphere between them have no part where there is a bake: the bake knows
what is really below a surface.

The minimum is a soft floor, `(light^4 + min^4)^(1/4)`: no visible edge where it takes over, and
shape stays readable just above it.

**Tuning.** Edit the `.level`, `import`, and the running game reloads it: look keys take no bake.
`envset` in the game changes what is not baked (grade, sun, characters' floor) but not the surfaces,
whose light the import put together. Changing a lamp, the sun's direction or a piece needs a bake.
A level's flat ambient is usually set bright to make up for the bounce it lacks; with a bake, lower
and cool `ambient_up`, warm `sun_color`, and let the bounce fill in (`ch1_banner_keep_bridge`).

## What is stored, and why

**A light texture on the level, an ambient cube per probe for what moves.**

Light per vertex was the cheap choice, and the levels rule it out. Within the playable area:

| | `ch1_banner_keep_bridge` | `ch1_room03` | `ch1_courtyard` |
|---|---|---|---|
| triangles | 120,912 | 736 | 300,052 |
| surface, whole level / playable | 29,258 / 16,665 m² | 166,370 / 6,370 m² | 57,466 / 11,707 m² |
| longest edge, median | 0.44 m | | 0.23 m |
| area in triangles with an edge over 1 m | 88 % | 100 % | 94 % |
| triangles under 100 cm² | 40 % | | 64 % |

Most triangles are tiny (chamfers, cracks, studs) and most *area* is in a few large ones: a wall
under an arcade is two triangles, and the gradient it should show has no vertex to live on.
Splitting the walls to one vertex per 0.25 m would cost about 270,000 more vertices on the bridge
alone, in every pass that draws the level, for a quarter of the resolution.

### Charts on a world lattice

Connected, nearly coplanar triangles of one placed piece make a **chart**, projected along its main
axis. Texels lie on a lattice fixed in the **world** (every 0.1 m), not in the chart. So:

- two wall pieces side by side sample the same world points along their joint: no seam between
  pieces, with no welding and no blending;
- the texture coordinate is a formula of position and chart (an axis, an origin, a step): nothing
  to unwrap, and a bilinear read never leaves its chart, so there is no padding;
- a piece that did not move keeps its texels whatever happens around it.

A chart's density falls with its distance from where a player can walk (the navigation mesh):
0.1 m to 10 m away, then 0.2, 0.4 and 0.8 m beyond 10, 22 and 45 m. A chart entirely inside other
geometry takes four texels.

How fine the lattice is was measured (i9-13900KS, 24 threads; *texture* is the two RGBA8 atlases in
memory, *file* the `.lighting`):

| Level | Texel | Texels | Atlas | Texture | File | Bake |
|---|---|---|---|---|---|---|
| `ch1_banner_keep_bridge` | 0.2 m | 0.93 M | 1024x1008 | 7.9 MB | 3.9 MB | 29 s |
| | **0.1 m** | 2.50 M | 2048x1408 | 22.0 MB | 7.5 MB | 60 to 70 s |
| | 0.05 m | 8.11 M | 4096x2352 | 73.5 MB | 17.4 MB | 191 s |
| `ch1_room03` | **0.1 m** | 1.64 M | 2048x1248 | 19.5 MB | 1.2 MB | 16 to 19 s |
| | 0.05 m | 3.51 M | 2048x2360 | 36.9 MB | 2.9 MB | 54 s |
| `ch1_courtyard` | **0.1 m** | 3.99 M | 4096x1772 | 55.4 MB | 12.6 MB | 136 to 146 s |

0.1 m is where a lamp's shadow edge and the darkening into a corner look right from a player's
distance; 0.05 m costs three times the memory for edges that read soft from a player's distance anyway. The
greybox room costs as much texture as it does because its walls and ground are large, not detailed.

**A wall must be at least two texels (0.2 m) thick** where a floor or ceiling runs through it from a
lit side to a dark one: the texels over a thinner wall mix both sides, which shows as a faint line
along its foot.

### Layers

Each texel keeps three colours, in linear light and per unit of its source: **sky**, **bounced
sun**, **lamps' bounce and glow**. The import puts them together with the settings above into one
RGBA8 texture; the layers are only in the file. A second RGBA8 texture holds the **lamp masks**:
four lamps a texel, each 0 to 1.

### Lamps

A lamp keeps its place in the shader: falloff, colour, flicker, the switch. The bake only says how
much of it a point *sees*, which multiplies it. Lamps that reach a common surface get different
channels (graph colouring, so 13 lamps fit in 4 channels); when five meet, the pair that shares the
least surface shares a channel and the bake's log says so. A shared channel holds each lamp's
visibility weighted by the light it gives at that texel, so the two lamps times the channel add up
to what they should: there is no seam where one lamp gives way to the other, only, in places, a
lamp's shadow tinted by the other's colour.

| Light | Today | With the bake |
|---|---|---|
| `light` nodes of the `.level` | level light | mask and bounce |
| lights carried by placed pieces (sconces, cookfire) | level light | mask and bounce |
| glowing parts (`emission`) | glow only | light what is round them (not within 0.7 m of a lamp: that lamp is their light) |
| braziers, portals, doors, reward stations | entity lights | unchanged: they can go out, move or be destroyed |
| muzzle flashes, blasts, effects | live | unchanged |

The bounce of a lamp that goes out stays. No level lamp does today; one that must should be an entity.

### Probes

A grid over the walkable area, every 1.5 m from 0.5 m above the lowest floor to 4.5 m above the
highest. Each has an **ambient cube**: six colours, the light arriving along +X, -X, +Y, -Y, +Z, -Z.
Why that and not spherical harmonics: two bands (L1, four coefficients) cannot hold light that comes
from both sides and not from above or below, which is exactly the space under a bridge or in a
gateway (opposite sides cancel to a flat average), and they go negative behind a strong side.
Three bands (L2) can, at nine colours and a harder shader. The cube is exact along the axes, never
negative and costs the shader three products.

- A probe inside a wall is moved to the nearest open place within half a cell, or marked not valid.
- Each keeps the distance to geometry in 64 directions. Reading asks a probe only if it sees the
  point: a wall between a dark room and a sunny yard leaks nothing.
- Each has the lamps' masks, so a goblin behind the pillar is not lit by the lamp in front of it.

Read on the CPU, once for each thing drawn, and passed as constants: no 3D texture, nothing new on
the Mac. The first-person arms and gun read at the eye.

### What blocks and what receives

| | Blocks light | Is lit by |
|---|---|---|
| drawn parts | yes | the texture |
| parts with `noshadow` (grass, small decor) | no | the texture |
| cloth that moves (`wind_cloth`) | no | the probes |
| entities: doors, kegs, braziers, portals | no | the probes |
| collision-only and shot-only parts | no | |

Doors are entities, so a gateway is baked open. A back face met from inside is dark, not light.

## How a bake is made

1. **Texels.** Each finds its point on its chart, a point off the triangle's edge included when the
   same plane goes on in the next piece. One that is inside other geometry tries 24 other places on
   its triangle and, if none is free, takes its free neighbours' light: a wall standing through a
   floor draws no dark line at its foot.
2. **Direct light** at each texel: sun (16 rays over its disc) and lamps (48 rays to a ball 0.15 m
   across its radius, the piece that holds the lamp left out).
3. **Bounces.** Three passes of 256 rays a texel, each reading the one before, then a final one of
   1,024. Every texel uses the same evenly spread directions, weighted by cosine. Nothing is random
   from one texel to the next, so there is **no noise and nothing to denoise**; what a fixed set
   leaves instead, faint steps in a gradient, is below one level in 255 at 1,024 rays.
4. **Lamp masks**, then **probes** (1,024 rays each).

Work is split into blocks whose results do not depend on their order: one thread or 24 write the
same bytes.

**Limits**, the same at the bake, the import and the load: a light texture of 8192 a side and 1,048,576
probes. A level that needs more isn't baked, and one that grew past them since is imported without its
light, both saying so.

`LightBaker.Version` goes up whenever the numbers change; that makes every bake stale.

## The `.lighting` file

`<level>.lighting`, beside the `.level`, a source like it: the command writes it (to a `.tmp` first, so
a cancelled bake leaves the old one), the import packs it. `NZBK`, a format number, the baker's
version, the key it was baked from, then Brotli sections: pieces (key, name, chart sizes), the three
layers, masks, lamps, probes; last a hash of all of it, so a damaged file is refused and never
read as other light. Colours are stored as display values in steps of 1/1024 as brightness
and colour differences, each texel as the difference from what its neighbours predict.

**Git.** The file is compressed, so git cannot store one bake as a difference from the last: moving
four pieces of the bridge and baking again added the whole 7.5 MB to a packed repository (7.7 MB to
15.4 MB). Ten dressed levels baked ten times each is about 0.8 GB of history. So lighting files are in
**Git LFS** (`.gitattributes`: `*.lighting filter=lfs diff=lfs merge=lfs -text`), as the sounds are,
and a normal checkout fetches them. Where it didn't, a pointer
file stands in its place and is refused by name: the import warns and writes the level without baked
light (once: it knows the file again), until `git lfs pull` has fetched it; `bake --check` fails, and so does
`publish`, with `--allow-stale` too. Commit a level's lighting file with the level it was baked for;
drafts and trials stay out of `assets/`.

Reading one at import costs 0.6 s (bridge) to 1.1 s (courtyard), fitting it to the level 0.1 to
0.3 s, and putting the light together 0.1 to 0.3 s: only when the level itself is imported.

### Current, stale, missing

The key covers what light depends on: each piece's geometry, colours, glow and flags, the lamps, the
sun's direction, the sky's colours, the ground, what the walkable area is made from (the collision the
navigation mesh is baked from, and its settings) and the baker's version. **Not** in it: markers,
spawns, triggers, entities, effects, fog and grading, the `bake_*` settings, the names and the order
of pieces. Moving those never makes a bake stale. The walkable area decides the texels' density and the
probe grid; its collision counts bit for bit, as the pieces do, so a `clip` box that changes size makes
a bake stale even where nobody could walk there anyway, and float rounding never does.

A **stale** bake is still used. Each piece has its own key (world geometry and flags), and what it
finds in the file is its light:

- a piece that did not change keeps its light, with the mark of what used to stand there if
  something beside it moved: a soft dark patch, or a missing one;
- a moved, new or edited piece is lit from the bake's probes, like an enemy: smooth, right for the
  place, without detail;
- a new or moved lamp shines through walls, as today, and gives no bounce.

So a level rearranged for gameplay stays playable and sane until someone bakes it again.

## Contact: the bake alone

There is no vertex ambient occlusion on the pieces (removed 2026-12-21: the game looks better
without it; until then `bake_crease` kept a share of it on the baked light). Creases and contacts
are the bake's own, as fine as its texels; what moves keeps the probes' light, the capsule contact
shadows and the screen-space AO round it.

## What the import does

`LevelDocument` takes `<level>.lighting` as one more source, fits it to the level's pieces, puts the
layers together with the settings and writes the result at the end of the `Level3D` (version 10;
nothing for a level without a bake): the light atlas and the mask atlas (RGBA8, no mips), the
light's scale, each lamp's channel and the probes (and a reserved float where the crease share
was, written 0 so the format stays the same). Each vertex has its place in
the atlas in `TexCoord1`, already in the vertex, so none grows; a vertex shared by two charts is
split. A stale one logs a line: ``ch1_x: its lighting file is stale: 3 piece(s) moved or new (...); run
`editor bake ch1_x` ``.

On the bridge level the asset goes from 12.2 to 38.2 MB (two 11 MB textures; the rest is probes and
split vertices).

## What the game does

- **The level** (`Shapes3D.Level`, `lit3d` and `lit3d_textured`, both twins): the light texture in
  place of the two ambient colours, each lamp times its mask channel. The sun and the lamps light it
  as before; the baked light stays smooth.
- **Everything else** asks the probes, on the CPU, once a draw at the thing's middle: six colours
  and the four lamp channels in `Lit3DParams`. `BakedLight3D.SampleAt` asks elsewhere: the
  first-person arms and gun are lit as at the eye, since they reach through walls.
- **Characters and held weapons** (draws with `Shapes3D.Rim`) stay readable in the darkest corner:
  their light levels off at 0.95 of the open floor's (`CharacterLight`) and loses 0.4 of its colour
  cast (`CharacterNeutral`). Without it they were half as bright as before under the bridge, dark on
  dark. The shade form (README "Characters in shade") takes its colour from the probes' brightest
  side and gives back some of the ambient, so a character is not lit twice.
- **Lit particles** (`renderer { lit #true }`: smoke, dust, chips) take the probes at their middle, the
  lamps by their masks, and the sun only where its shadow map lets it through (`vfx3d`); before, a
  puff under a roof stood in full sun. Unlit ones are drawn as painted.
- **Paint on a surface** (`Decals3D.Painted()` after `Begin`: blood, scorches, bullet holes) is darkened and
  tinted as the surface is: the light there over that of an open sunlit floor, which the colours are
  picked on. Every other decal is unlit, so telegraphs and spawn marks read the same everywhere.
- **Not lit by it yet**: the level editor's own view.

Game console, client-local: `bake 0|1` (alone: toggles), `bake character <x>`, `bake neutral <x>`,
`bake reset`. `bake 0` shows the level's present environment without its bake, which is not how a
level looked before it was tuned for one.

**What it costs** (`ch1_banner_keep_bridge`, Release, toon shading off (since removed), bake on against off):

| | GPU | CPU |
|---|---|---|
| RTX 4090, 2560x1440, High (4x MSAA) | level pass 0.63 to 0.66 ms | +0.01 to 0.02 ms |
| RTX 4090, 2560x1440, Low, 2x MSAA | level pass 0.71 to 0.73 ms | +0.01 to 0.02 ms |
| Mac (M6), 1600x900, High | frame 1.39 to 1.43 ms | under 0.005 ms |

No allocation in a frame. Reading the level takes about 45 ms on the server and 48 on the client,
24 and 38 without the bake. No quality setting turns it off.

## In the level editor

The inspector's **LIGHT BAKE** section says current, stale (and why) or missing, and has **Bake**,
**Draft** (0.2 m, a few seconds, to see roughly) and, while one runs, its progress and **Cancel**.
It is the command's code on a background thread, with two cores left for the editor, and goes on if
the level is closed. It bakes the file **as last saved** and says so while there are unsaved edits;
when it is done the level is imported and a running game reloads it. A cancelled bake leaves the old
one as it was; a draft replaces it, and the section then says so.

Script: `level bake [draft]`, `level bake cancel|state|wait`,
`level expect bake current|stale|missing|baking`.

## Publishing

`publish` runs `noz bake --check --all` after its import and stops on a lighting file that is stale, a
draft or unreadable, naming the level. `--allow-stale` lets a stale one or a draft through. A level that was never baked passes.

## Left

Memory: the courtyard's two atlases are 55 MB; BC7 would quarter it, if gradients survive it. The
level loads them whole.
