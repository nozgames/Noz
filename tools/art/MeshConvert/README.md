# MeshConvert

A console tool for a game's art, outside the engine and the editor: models made elsewhere (GLB, FBX)
to native `.mesh` files on the project's palette, rigs and clips, worn items and kits, icons, pictures
to look at, and checks that measure what an eye would mind. The editor imports only native files.

```
MeshConvert help                      every command and its options
MeshConvert rig carry                 a command alone (most of them): its own usage
```

Build and run it from the repository's root, or from a game's with the engine at `src/noz`:

```
dotnet build tools/art/MeshConvert                                   -> artifacts/MeshConvert/bin/Debug/net11.0/MeshConvert(.exe)
dotnet run --project src/noz/tools/art/MeshConvert -- stats assets/prop/crate.mesh
```

It compiles optimized in every configuration: it does nothing but arithmetic, and a character's score
takes three times as long without.

Every command prints what it did and, on a last line, `RESULT {json}`; `--json <file>` writes the same.
Exit codes: 0 done, 1 no command, 2 an error or a check that fails, 3 a file it refuses to write over
("Hand-edited masters"). Lengths are metres, angles degrees, Y up, a character faces +Z.

What a file's comment at its top says about its method and limits is not said again here: "The code map"
at the end says which file that is.

## art.cfg

What the tool knows of a game comes from `art.cfg` in the project's root, beside `editor.cfg` and in its
format: groups in brackets, `key = the rest of the line`. The format has no comments. Every entry may be
left out; without the file every command works on the files it is given. A command that needs an entry
says which one and where it goes.

The root is the nearest folder with an `art.cfg` above the working directory, else the nearest with an
`editor.cfg`. Paths are from the root.

```
[paths]
palette = assets/texture/palette.palette
palette_rows = art/palette_rows.json
icons = assets/texture/ui
arms = assets/viewmodel/arms.mesh

[character npc.guard]
name = Guard
model = assets/character/guard.mesh
height = 1.8
scale = 1.1
weapon = club assets/prop/club.mesh mixamorig:RightHand 0 0.08 0.03

[character hero]
model = assets/character/hero.mesh
height = 1.8
player = true
aims = rifle

[silhouettes]
raised = raise guard
line_up camp = player, guard, giant

[judge]
game = a quiet village
words = art/look.md#Words for bad

[arms]
guns = rifle pistol
body = assets/character/hero.mesh
against = assets/character/guard.mesh

[gun rifle]
eye_relief = 0.09
```

| group | entry | what |
|---|---|---|
| `paths` | `palette`, `icons` | where they are; the ones above are the defaults |
| | `palette_rows` | the colour match's rows ("Models from GLB and FBX"); without it each gradient of the palette is one |
| | `arms` | the first-person arms' mesh |
| `character <id>` | `model` | its `.mesh` or kit, the only entry it must have. A file is somebody's by its name, so a draft elsewhere is too |
| | `name` | shown; default the id's last part |
| | `height`, `scale` | metres at rest, and how much larger the game draws it. A check measures it at this size |
| | `player` | `true` for the measure in a line-up |
| | `weapon` | `<name> <file> <bone> [x y z]`: a thing the game's code puts in its fist. |
| | `aims` | the gun it holds at the shoulder as the first-person arms hold it (`silhouettes`) |
| | `throws`, `empty_in` | the prop that leaves its hand from a clip's `release` marker to its `grab`; clips with the prop gone |
| | `carries_high` | the prop it is known by (`rig outline`) |
| | `staged` | props drawn only in one stage of a fight: left out of its line-up |
| `silhouettes` | `raised` | `<clip> <marker>`: a clip held on the upper body at that marker by whoever has it (a shield up) |
| | `line_up <name>` | a list for `silhouettes --line-up <name>` |
| `judge` | `game`, `words` | one line about the game for the judge's prompt; the file, and after `#` the heading, with the project's words for what is bad |
| `arms` | `guns` | the guns looked at when none are named |
| | `body`, `against` | the player's own body, and the bodies `arms style` compares the arms with |
| | `fitted`, `attachments` | parts on every gun; parts `arms check --only inside` puts on |
| | `aimed_fov`, `converge` | degrees through the sights (54); metres at which the shots meet the crosshair (17) |
| `gun <name>` | `eye_relief`, `converge`, `optic` | the eye behind the sight in the aim; its own convergence; the fitted sight's two points on the rail |
| | `mounted` | `<part> <bone>`, by commas: parts its mesh has no prop line for |
| | `hold <ending>`, `hidden [<word>]` | the part a clip with that ending is played with (`<part> [<bone it replaces>]`); a bone not drawn in clips with that word |
| | `tube_hold` | the ending of the clips whose support hand holds a round tube and no fore-end |

The folders of `assets/` say what a file is where a command goes over all of them (`surface`):
`character`, `level`, `kit` (pieces a level is built of), `weapon`, `prop`, `vfx`. A gun is
`../weapon/<gun>/<gun>.mesh` from the arms, its clips `<gun>_<clip>`; a gait is a clip named `walk`, `run`
or `strafe`, a rest `idle`.

## Models from GLB and FBX

```
glb <in.glb> <out.mesh> --kind prop|weapon|character --height <m> [--hints wood,brass] [--reference front.png]
fbx <in.fbx> <out.mesh> [the same options] [--front +x]
```

A GLB holds triangles only. A model whose quads matter comes as an FBX: every polygon is kept.
`fbx-info` lists an FBX's axes, unit, nodes and textures. An FBX is read static; a rigged character comes as a
GLB with `--kind character`: its bones, weights and animations are kept (`Rig/Character.cs`).

1. **Placed**: scaled to `--height` (or `--length`), standing on y = 0; a weapon's grip at the origin
   (`--grip`: where along it), its muzzle to -Z. `--front +x|-x|-z`: which side of the file is the front.
   converted wrongly, the art tool's `look <mesh> sheet=<picture>` says which by its outline.
2. **Coloured**: the texture's colours are gathered into at most `--materials` clusters, each matched to a
   row of the palette; every face gets that row's gradient and its tone. `--hints` names the rows meant,
   `--prefer` likes some. A rows file (`PaletteMatch.cs` has its format) gives each row its colours, its
   gradient, and the kinds of model it is for.
3. **Welded**, its edges over `--smooth-angle` marked sharp, its triangles joined to quads in rows where that can't be seen (the editor's own
   operation, `MeshQuads`; `--quads 0` leaves them as they came), and written.

**Colours by rule** (`--paint "<gradient> <what> ...; ..."` or `@<file>`, `Paint.cs`), for what a texture
can't tell apart: `--paint "metal_iron part 0.1 0.8 0; glow_eye colour #ffc824 mirror"`.

**Faces cut out** (`--cut`, `Cut.cs`), for openings a generator closed: `--cut "caps above 1.2; webs"`. A
run without `--cut` lists what it finds with the line that cuts it.

`stats` counts a mesh. `roundness` says whether a turned shape is round. `picture-box` reads an item's place
on a body from pictures of the two together.

## Pictures

```
render <model> <prefix> [--modes textured,clay,wire] [--views a,b,c,d,t] [--size 512]
render <model> [<model> ...] --sheet out.png [--labels before,after] [--close "head_top,0.3 front,left"]
render <model> --sheet out.png --range 8,15,20                             as small as a player sees it
render <kit> --sheet out.png --clip walk@6 | --pose squat
render <item>@0,1.2,0 <body>@0,0,0 --sheet out.png                         several placed as one
```

It draws in software, opens nothing, and draws a kit composed. A model is compared by its sheet with the
one before it, always in the same views. From C#: `Render.Run`, `Render.Sheet` and `Render.Range`, what a call
wants in `Render.Options`.

## Icons

```
icon <picture.png> <name|out.sprite> [--pixels 256] [--tolerance 0.5] [--alphamax 1] [--turdsize 16]
weapon-icon <weapon.mesh> <name|out.sprite> [--view side|left|top] [--props a,b] [--attach part.mesh@mount]
sprite-render <x.sprite> <out.png>
```

`icon` traces a white shape on black or on nothing into a vector `.sprite`: outlines, then curves
(`Icon/OutlineTracer.cs`), then as few points as `--fit` allows. `weapon-icon` draws the gun's own outline from
its mesh and traces that. A bare name goes to art.cfg's `icons` folder.

## Auto-rig

```
rig <in.mesh> [<out.mesh>] [--height m] [--fingers n] [--extra ears]        a standing biped, arms out or hanging
rig joint <mesh> LeftArm nudge 0 0.01 0 --mirror 1                          a joint moved, the rig made again
rig tune <mesh> --joint LeftArm --write 1                                   settings at a joint tried, what folds it least kept
rig sheet <mesh> --kind rest|pose|weights|closeups|clip --out png           looked at
```

Joints are fitted from the mesh's own shape and the template (`rigs/human.rig`), named as Mixamo names
them, one `Hips` as the root; weights by bone heat. Only the `bones` node and the vertices' weights change:
polygons, colours and clips stay as they were.

What is particular to a character lies in `<mesh>.recipe` beside it (`AutoRig/RigRecipe.cs` has the
format): joints set by hand, extra bones, weight rules. The same mesh and recipe give the same bytes.
`rig joint`, `rig extra` and `rig weight` edit the recipe and rig again; a text editor does as well.

The order that works: `rig`, then the art tool's `rig` (`../ArtTool/GUIDE.md`), mend the worst it names,
again. `rig check` holds the rules of a rig at rest, `rig pose` measures the test poses, `rig compare` two of
its runs, `rig versus` draws versions beside each other. `rig rom` writes the test poses as one clip to scrub
in the editor. `rig bench` rigs figures with known joints and says how far off it was.

### Weights from a reference

`rig weight <mesh> copy --from <rigged.mesh>` takes the weights of a character that already bends well on
the same skeleton, whatever its build (`AutoRig/WeightCopy.cs` says how the two are laid on each other). Which bone is another's pair on the other side is told in
one place, the engine's `BoneSides` (`src/NoZ.Graphics3D/Animation`); a bone whose pair cannot be told is never averaged with another.
`rig weight fit` says how well one would do, `rig weight diff` where two rigs differ.

### Painted by hand

Weights painted in the mesh editor survive every later run: the recipe marks what the tool wrote, and what
differs is yours. `rig painted` lists it, `rig unpaint` drops it. A mesh rigged before the marks is refused
until a run says `--painted keep` or `--painted replace`.

## Clips

```
art.exe clip zebra:run from=run/sprint.fbx           `clip` of the art tool (`guide clips`)
```

It puts a clip onto a character, one or all of another's, cuts, splits, loops, times, mirrors, layers, joins, smooths and
plants it, and shows it; `check zebra:run` says what is broken in one. What lies here is what it does that with.

A clip of any humanoid skeleton goes onto a character by the bones' names (`rigs/names.kdl` knows the
usual ones) and by what each bone turns from its own rest, so builds may differ (`AutoRig/ClipRule.cs`). Recorded clips often
have a thigh or an upper arm rolled off the plane its knee or elbow bends in; the roll is taken back as far as hip and shoulder carry it, with no
joint moved (`Joints/LimbRoll.cs`). A
clip written keeps the loop flag of the file it replaces; a new one gets it by measurement (`Rig/Cycles.cs`).

## Body keys

```
clip guide <mesh> <reference> [--out walk.anim] [--gain ...]           another body's movement as a clip for this one
```

It reads the reference as a person would key it: the hips, chest and head, the hands and feet, where an elbow and a
knee point, each finger's curl, when a foot is planted (`Body/BodyKeys.cs`), lays that movement over this body with
our timing, and writes the clip. Numbers between keys follow a smooth curve; limbs are solved from their ends, and a
planted foot stays where it came down. It fails when a limb is asked past its length or a planted foot slides over
2 cm. Any biped named as Mixamo names one will do; a rig it can't take is refused with the joint that is missing.

A clip as text to read and edit, and back, is the art tool's: `clip <mesh>:<clip> words=<file>` writes it, and
`clip <mesh>:<clip> from=rest do="pose <file>"` plays it (`guide poses`).

### Shapes

A finger is its curl over the shape its joints have in the clip's first frame. A joint that turns in a way
its rule can't carry is keyed by itself, over the rule.

### Limits

The few the solver holds (a limb's reach, a forearm's twist, which way an elbow and a knee fold) are in
`Body/BodyLimitsTable.cs`. What a finger or another joint can do is checked by `hand check` and `pose check`.

## Worn items

```
garment <static.mesh> <body.mesh> <item.mesh> --offset x,y,z      fitted to the body and weighted: an item
garment kit <kit.mesh> <body.mesh> <item.mesh> ...                a body and what it wears
garment check <item|kit>                                          every pose and clip judged; the worst with its fix
garment sheets <item|kit> <folder>                                all its pictures
garment try <item> --set "fit gap=0.006" --views front,left       a change tried on a copy, before and after
garment set <item> "fit gap=0.006"                                the same change made
```

An item is the garment as it was modelled, vertex for vertex, fitted to a body at rest and weighted to its
bones, as a variant of that body. A kit lists a body and its items; the editor's import makes one model of
it and leaves out the skin underneath (docs/MeshFormat.md, "Kits"). A variant may have bones of its own (hair, a hem):
every command works on its parent's bones and those (`RigMath.ReadBones`), and what nothing keys goes with its parent bone.

Beside an item lie `<item>.recipe` (every number of the fit, `Garment/GarmentRecipe.cs`) and `<item>.source` (the
garment as modelled). The verbs `place`, `fit`, `hang`, `part`, `hold`, `lay`, `skirt`, `drape`, `open`, `touch`,
`skin` and `weight` edit the recipe and build again; `MeshConvert help` describes each. Which one an item needs:

| the item | the verb |
|---|---|
| a helmet, a mask, goggles: one stiff thing | `hold <Bone>` |
| a wrap or a bracer along a limb | `lay <Bone>` |
| cloth that hangs free | `hang "below Hips"`; under the hips `skirt` |
| a poncho or a cape over the arms | `drape on` |
| a buckle, a pouch, a plate on the cloth | `part <n> rigid`, `from top` when it hangs |
| a belt or a strap | `part <n> rope` |
| an ear through a hood | `open <Bone>` |

`garment mirror` makes the other side's item, `garment colours` takes only the colours of another conversion.

### Cleaning an item up by hand

Weights painted and vertices moved in the mesh editor are kept by every later run. What a run can't carry
(faces added, an opening's rim changed) it refuses, exit 3: `garment source <item>` takes the item as it
stands as its new source, `--hand discard` drops the edits. When nothing is to be fitted again,
`garment accept <item>` removes the recipe and the item is a master.

## Hand-edited masters

An asset with no recipe beside it is a hand-edited master: what a person made of it is the original.
`accept <asset>` removes the recipe, the source and cached checks, and from then on

- a command that would make it again is refused (exit 3): `--start-over 1` or `--replace 1` does it on purpose;
- a generator (`glb`, `icon`, ...) never writes over a file under a project's `assets/` without
  `--replace 1`. Elsewhere it writes over its own drafts;
- these change it in place, only the lines meant, every other byte as it was:

```
weights <mesh> assign Head 1 --where "sphere 0 1.6 0 0.1"     set, assign, smooth, blend, mirror, copy, skin
move <mesh> --where "part 2" --move "0 0.01 0"
gradient <mesh> wood_brown=wood_pale
close <mesh> --part 1          a belt that stops short of closing
```

A `--where` selection is shapes joined by `;`, all of which must hold: `sphere x y z r`, `box`, `above <y|Joint>`,
`below`, `side left|right`, `plane`, `part <n>`, `bone <Bone>`, `all`.

## Mending a mesh

### Faces cut to be planar

`planar <mesh>` cuts faces the importer calls not planar into planar ones, adding no vertex. Every item build
does it at its end.

### Twin vertices joined

`weld <mesh|folder>` joins vertices on the same spot along seams, by the rules of the mesh editor's Merge by
Distance (`MeshWeld`), and lists those that must stay apart with the reason. `--check` writes nothing and exits 2.

### Smooth by angle, and joined files

`shade <in> <out> --angle 40` marks the creases again. `join <out> <a.mesh> <b.mesh>@x,y,z` puts static meshes
into one, their parts, sockets and lights kept.

### Islands

A mesh with `island_normals` (docs/MeshFormat.md, "Island normals") lights each island of faces by one
normal, so an island should be a plane that faces one way. `islands <mesh>` lists, of what is seen from outside:

- those **bent** over 40 degrees as a whole: they want a line. A hint and no fault: 40 suits a limb, 60 a dome, a palm or hair (`--limit`);
- planes with **a few faces folded** off, and which: mend those, a line through the plane helps nothing;
- **seams** down the middle (x = 0, or where the mesh has it), where two islands of one colour meet at less than 15 degrees (`--seam`).

The faces it names are numbered as in the file as it was saved. While a draft of the art tool is open, `look <mesh> islands=true` there has the draft's.

`--split 1` proposes sharp edges for the bent ones, `--mark` and `--unmark` set them by hand. Look before keeping a proposal.
Where planes have names (docs/MeshFormat.md, "Planes") change the planes, not the edges: closing them again takes the marks inside away.

### Every model's surface checked

`surface <mesh|folder>` looks at each model from where a player does (a level's piece from that level's
floor, an item on its kits, a character over its clips, a gun in the hands) and lists what shows, worst first:

| it says | it is |
|---|---|
| a hole | open edges a face's back is seen through |
| a one-sided sheet's back | the same on cloth or a leaf: mostly meant |
| turned faces | wound against their neighbours, or a closed part inside out |
| twins to join | what `weld` joins |
| edges with more than two faces, faces without area, doubled faces | as it says |

`--edges` leaves out the looking and takes seconds. `--turn`, `--drop` and `--cap x,y,z` mend one mesh in place.

## Measuring

`measure <mesh> <what>` answers in numbers what a picture leaves open: `bounds`, `bands` along an axis,
`standoff` off the skin, `distance` to another mesh, `inside` (does a head fit a helmet), `landmarks` of a body,
`joints`, `weights`, `faces`, `contacts` (loose pieces), `overlaps` (faces that will flicker), `section`, `edges`.
It takes a selection, a pose or a clip's frame.

## Looking at a character's shape

What is wrong with a character or a clip is what `rig`, `check` and `look` of the art tool say
(`../ArtTool/GUIDE.md`). What is here looks at one thing more; exit 2 when a row fails.

### Arms

`rig arms`: does an arm read as bone and muscle or as a hose: its outline at the elbow, how sharp the bend
is, and whether it bends about the hinge its shape has.

### The outline at a distance

`rig outline`: the black shape at 10 and 20 m against the other kits on the same body, and each wind-up
against the idle. A character known by a thing it `carries_high` must show it.

### The line-up

`silhouettes guard,giant,player` or `--line-up camp` draws everyone in black at true size on one floor, then as
small as a player sees them, and says for every two how much of their shapes differs. Under 20% they are taken
for each other (exit 2); under 30% look. `guard=<file>` puts a draft, or a picture of its front, in its place.


## Joints

`pose check <mesh>` holds every joint from the neck to the toes, in every clip, against what a person's can
do: LOOK past the usual range, FAIL where one sees a joint broken. A limb only rolled about its own length is LOOK at most.
`art check <mesh>:<clip>` holds a clip to the same limits, in takes of the running game too, and may have others by art.cfg.
The limits are wider than anatomy's, by some 280 recorded and accepted clips on several builds of character: a rig's joint is not a body's. `--limits 1` prints them all, `--trace <clip>`
follows a joint through a clip. A rig without arms and legs of the usual names passes. `Joints/PoseLimits.cs` has
the limits and where each comes from.

## Fingers

`hand check <mesh>` does the same for each finger's joints, the thumb as a whole, and the skin at each joint.
`--pose flat|fist|point|pinch|grip|curl:40` tries the mesh in a known hand. `hand fix <mesh> <clip>` brings finger
joints back inside their limits with the least turn, and puts the clip back when a finger got worse. The limits and their sources: `Hands/HandLimits.cs`.

## First-person arms

```
arms check <arms.mesh> [--guns rifle] [--clips a,b] [--only hold,moves]     exit 2 on a fail; --trace <clip>: every frame
arms shot  <arms.mesh> out.png --clip rifle_reload@14 --views eye,left34:left
arms strip <arms.mesh> out.png --clip rifle_reload [--played 1]             frames side by side; as the game plays them
arms grip  <arms.mesh> rifle.keys fore                                      a hold seated on the gun
arms key   <arms.mesh> rifle.keys [--clips a,b] [--install 1]               clips made from a recipe
arms style <arms.mesh>                                                      do the arms look like the game's characters
```

The arms are one mesh with a bone `weapon`; the clips lie in `arms/` beside it, `<gun>_<clip>.anim`. `arms check` has
these parts, each with its limits at the top of its file in `Arms/`. None of them says that a hold looks good.

### The hold

In a gun's idles, aim and fire: is skin deep in the gun, the finger on the trigger, the palm and each finger
on what they hold, the thumb round the far side, the forearm out of the picture (`ArmsHold.cs`).

### What a hand carries

A magazine or a shell while a hand has it: thumb and two fingers on it, none deep in it (`ArmsCarry.cs`).

### Moves

Each way of a hand from one contact to the next: not there in a frame or two, and slowing before it takes
hold (`ArmsMoves.cs`). A move meant to be quick says so in the recipe: `quick="<reason>"`.

### The gun's motion

Does the gun shake, or stop dead, by itself (`ArmsMotion.cs`).

### The arm in the gun

A forearm inside the gun, with every attachment on, at the hip and aimed (`ArmsThrough.cs`); `--inside-sheet` draws it.

### The aim

Does the bore point at the crosshair from the player's eye, and at the sights in the aim (`ArmsAim.cs`);
`--aim-sheet` draws it. A gun whose bore the mesh can't tell names a socket `breech`.

### Keying a clip

A recipe `<gun>.keys` says where the hands take hold and when; `arms key` solves the arms behind them and
closes the fingers on the gun. Centimetres, degrees, milliseconds.

```
gun rifle view=eye {
    left mag on=mag at="-2 -13 -13.6" palm="1 0.05 -0.1" along="0.05 0.35 -0.93" { fingers wrap; thumb wrap side=35 }
    clip rifle_reload ms=1300 {
        gun  { k 0 0 0 0  0 0 0; k 225 -7 9.6 -3  19 8 -38 pass=#true }
        left { k 0 fore; k 200 mag open=0.55; k 400 pouch ease=in }
        part mag { k 0 home; k 215 left at=mag; k 712 home }
        hit 712  0 1.9 -0.6  5 0 4 rise=22 fall=170
        marker seat 712
    }
}
```

- A **place** is on the `gun`, on the `view` or on a part, which it then follows: the palm's middle `at`, the way
  it faces `palm`, the way the knuckles point `along`. `fingers` is `wrap` (closed on what is there), `open`,
  `loose`, `rest`, `fist` or three angles; `pinch=2.1` holds something that wide between thumb and two fingers.
  `hold` is the place the base clip has. `right hold at= ...` puts another in its stead.
- A **key** is a time and a place. `ease=` is how it is arrived at (`io`, `out`, `in`, `snap`, `lin`), `pass=#true` goes
  through it, `open=` opens the fingers on the way.
- A **part** is `home`, in a hand, `gone`, or at `x y z rx ry rz`; a key with `v=` lets go of it and it falls.
- `gun` keys are offset and turn in the player's axes. `hit` is a blow the gun answers.
- `body=#true` moves the whole upper body with the gun: for aim and fire. `base=` names the clip it starts from
  (default `<gun>_idle`); `like=<clip> swap="fore=under"` is another clip of the recipe with a hand elsewhere.
- `gun rifle with=drum places=rifle.keys` is a recipe for the gun with another magazine.

Without `--install 1` the clips are drafts in `artifacts/art/arms`, and `--from` that folder checks them. A clip
the tool wrote says so in its first line; changed by hand since, it is a master and `--install` refuses it.

## Concept sheets

```
concept sheet <mesh> --out body.png                     the body flat: front, left, back, at a known scale: paint on it
concept parts <part_map.png>                            the painting again, one flat colour a piece: each in metres
concept diff <mesh> <part_map.png>                      the mesh against it
```

Whether a painted figure lies on the mesh, and where not, in cm and with the step to take: the art tool's `look <mesh> sheet=<concept.png>`
(tools/art/ArtTool/GUIDE.md). Where a sheet's views lie is art.cfg's `[sheet]` for all of them (tools/art/ArtTool/README.md); without it
as `concept sheet` draws.

`--legend name=#rrggbb,...` names the part map's colours; `Concept/ConceptChecks.cs` has the default.

## The character judge

`judge <folder> --versions "a=<mesh>,b=<mesh>" [--concept png] [--clips "walk; strike"]` makes pictures of the
versions, shuffled under letters, and a prompt for somebody who has seen none of the work; the key stays
outside the folder. The words for what is bad are the project's (`--words`, else art.cfg's `[judge] words`).

## Kept running

`serve --pipe <name>` answers command lines over a named pipe, so a call costs its own work and not a
process start. `Program.Serve.cs` has the protocol. What it keeps between calls is dropped when a file changes.

## Changing it

- A folder a feature; `Program.*.cs` hold only the command lines. Options are passed along, never kept in statics:
  the next command in the same process must not see them.
- A limit lives once, as a constant at the top of its file, with what it was set on.
- The same input gives the same bytes. Nothing random without a fixed seed, no order from a hash.
- A new command goes into the table below; a test checks it.
- `dotnet test tools/art/tests/MeshConvert.Tests` (tools/art/README.md). Models, clips and pictures in the tests are made by code.

### MeshConvert: the code map

Where each command starts and where its work is done.

| command | starts in (file: function) | main logic |
|---|---|---|
| `glb`, `fbx` | Program.cs: `Glb` | Converter.cs (palette match PaletteMatch.cs, Paint.cs, Cut.cs (the loops' report by part: `PartShapeOf`, `LoopOnPart`; `Webs`), Geometry.cs), Glb.cs, Fbx/FbxModel.cs; `--kind character`: Rig/Character.cs |
| `fbx-info` | Program.cs: `FbxInfoCommand` | Fbx/FbxInfo.cs |
| `stats` | Program.cs: `Stats` | MeshText.cs |
| `render` | Program.cs: `RenderCommand` | Render.cs (`Scene`: models placed together, Placement.cs; `Box`: a close-up; `Close`: close-up rows; `Options`: what a call asks for, passed along and kept nowhere); a landmark: Landmarks.cs |
| `icon` | Program.cs: `IconCommand` | Icon/IconTrace.cs, Icon/OutlineTracer.cs, Icon/SpriteWriter.cs |
| `weapon-icon` | Program.cs: `WeaponIconCommand` | Icon/WeaponIcon.cs |
| `sprite-render` | Program.cs: `SpriteRenderCommand` | Icon/SpriteWriter.cs |
| `roundness` | Program.cs: `RoundnessCommand` | Roundness.cs |
| `picture-box` | Program.cs: `PictureBoxCommand` | PictureBox.cs |
| `anim-diff` | Program.cs: `AnimDiffCommand` | Rig/Rig.cs (`RigMath.ReadAnim`) |
| `measure` | Program.Measure.cs: `MeasureCommand` | Measure.cs (`MeasureMesh`, `Measures`; a model placed: Placement.cs); `overlaps`, `contacts`: MeasureOverlaps.cs, MeasureContacts.cs over DrawnSurface.cs; `inside`: MeasureInside.cs; `landmarks`: Landmarks.cs; `section`, `edges`: Garment/GarmentRope.cs (`Section`, `OpenEdges`, the same code the check's rope facts use) |
| `serve` | Program.Serve.cs: `ServeCommand` | Program.Serve.cs (`Kept`: loaded meshes kept while their files are unchanged) |
| `clip`, `clip guide` | Program.BodyKeys.cs: `ClipCommand`, Program.BodyGuide.cs: `ClipGuideCommand` | Body/BodyGuide.cs (the warp, the means and gains, the arms by reach, the steps laid again), Body/BodyClip.cs (`ToKeys`, `Plants`, the refinement; `Build`: the curves, the feet's lock; `Write`), Body/BodyKeys.cs (the tracks, `Reduce`), Body/BodyPose.cs (`Read`; `Solve`: two-bone limbs, fingers, shares), Body/BodyRig.cs (the body's joints), Body/BodyLimitsTable.cs |
| `concept` (sheet, parts, diff) | Program.Concept.cs: `ConceptCommand` | Concept/ConceptFigure.cs (the mesh or kit drawn flat by part), Concept/ConceptLayout.cs (where a sheet's views lie: art.cfg `[sheet]`, for the art tool as well), Concept/ConceptChecks.cs (`Parts`: the part map's pieces in metres and palette colours; `Diff`: the outlines against ours) |
| `judge` | Program.Judge.cs: `JudgeCommand` (the versions, the clip rows, the leak check, the key) | Judge/CharacterJudge.cs (`Make`: the range rows beside the concept, the views, the strips without markers or frame numbers, `Prompt`) |
| `rig` | Program.Rig.cs: `RigRunCommand` | AutoRig/AutoRigger.cs (BodyScan.cs, JointScan.cs, RigFit.cs, RigWeights.cs, RigTemplate.cs, RigRecipe.cs), AutoRig/RigCheck.cs |
| `rig template` | Program.Rig.cs: `RigTemplateCommand` | AutoRig/TemplateBuilder.cs |
| `rig shot` | Program.Rig.cs: `RigShotCommand` | AutoRig/RigRender.cs |
| `rig sheet` | Program.Rig.cs: `RigSheetCommand` | AutoRig/RigRender.cs, AutoRig/PoseTest.cs |
| `rig joint` | Program.RigTools.cs: `RigJointCommand` | AutoRig/RigRecipe.cs, then `rig` again |
| `rig extra` | Program.RigTools.cs: `RigExtraCommand` | AutoRig/RigRecipe.cs, AutoRig/HandFit.cs |
| `rig weight` | Program.RigTools.cs: `RigWeightCommand` | AutoRig/RigRecipe.cs, AutoRig/RigWeights.cs; copy, fit, diff: Program.RigCopy.cs, AutoRig/WeightCopy.cs, AutoRig/WeightDiff.cs |
| `rig section` | Program.RigTools.cs: `RigSectionCommand` | AutoRig/RigMesh.cs |
| `rig limb` | Program.RigTools.cs: `RigLimbCommand` | AutoRig/RigCheck.cs |
| `rig joints` | Program.RigTools.cs: `RigJointsCommand` | AutoRig/RigCheck.cs |
| `rig shoulders` | Program.RigTools.cs: `RigShouldersCommand` | AutoRig/ShoulderProbe.cs |
| `rig arms` | Program.Shape.cs: `RigArmsCommand` | Score/ArmShapeScan.cs (the outline, the elbow's hinge, its sharpness, how long it is straight, the hand's turn), AutoRig/RigCheck.cs (`RigProbe.Section`) |
| `rig outline` | Program.Shape.cs: `RigOutlineCommand` | Score/OutlineScan.cs (the shapes at 10 and 20 m), Score/ScoreTarget.cs (the kit, the drawn size) |
| `silhouettes` | Program.Silhouettes.cs: `SilhouettesCommand` | Silhouettes/Cast.cs (who, posed and sized as the game draws them), Silhouettes/Silhouettes.cs (the shapes, the sheets, the pairs) |
| `hand` (check, fix) | Program.Hand.cs: `HandCommand` | Hands/HandCheck.cs (where the hands come from: arms, clips, poses), Hands/HandScan.cs over Hands/HandLimits.cs (the limits), Hands/HandFix.cs, Hands/HandSheet.cs |
| `pose` (check) | Program.Pose.cs: `PoseCommand` | Joints/PoseCheck.cs, Joints/PoseScan.cs over Joints/PoseLimits.cs (the limits), Joints/BodyRig.cs (the joints found) |
| `arms` (check, shot, strip, key, grip) | Program.Arms.cs: `ArmsCommand` | Arms/ArmsScene.cs (the arms and one gun on one skeleton), Arms/ArmScan.cs (the measures, `Limits`), Arms/ArmsHold.cs, ArmsThrough.cs (an arm in the gun), ArmsCarry.cs, ArmsMoves.cs, ArmsMotion.cs, ArmsAim.cs (what the player reads), Arms/ArmsView.cs (the pictures), Arms/ArmsKeys.cs (the recipe, the bake), Arms/ArmsHand.cs (a hand on its hold, the fingers closed), Arms/ArmsSolve.cs (the arm behind it), Arms/ArmsGrip.cs (a hold seated on the gun) |
| `rig tune` | Program.RigTools.cs: `RigTuneCommand` | AutoRig/RigTune.cs |
| `rig check` | Program.RigTools.cs: `RigCheckCommand` | AutoRig/RigCheck.cs |
| `rig carry` | Program.RigTools.cs: `RigCarryCommand` | AutoRig/RigCarry.cs |
| `rig painted` | Program.RigPaint.cs: `RigPaintedCommand` | AutoRig/RigPaint.cs |
| `rig unpaint` | Program.RigPaint.cs: `RigUnpaintCommand` | AutoRig/RigPaint.cs |
| `rig rom` | Program.RigTools.cs: `RigRomCommand` | AutoRig/RigRom.cs |
| `rig pose` | Program.RigTools.cs: `RigPoseCommand` | AutoRig/PoseTest.cs |
| `rig compare` | Program.RigTools.cs: `RigCompareCommand` | AutoRig/PoseTest.cs |
| `rig biped` | Program.RigTools.cs: `RigBipedCommand` | AutoRig/BipedGen.cs |
| `rig bench` | Program.RigTools.cs: `RigBenchCommand` | AutoRig/RigBench.cs |
| `rig versus` | Program.RigCopy.cs: `RigVersusCommand` | AutoRig/RigRender.cs |
| `garment` (make, again) | Program.Garment.cs: `GarmentMake` | Garment/GarmentBuild.cs (GarmentPlace.cs, GarmentFit.cs, GarmentHold.cs (`GarmentRing`: a ring seated round its bone's part), GarmentRope.cs (`GarmentRope.Lay`: rope parts; `GarmentRide`: parts riding another), GarmentSkin.cs), Garment/GarmentRecipe.cs; what was changed by hand (every command that writes an item): Garment/GarmentHand.cs (`Guard`, `Find`) |
| `garment place`, `fit`, `hang`, `part`, `skirt`, `drape`, `skin`, `weight`, `hold`, `touch`, `lay`, `limit` | Program.Garment.cs: `GarmentAdjust` (the recipe edit: `AdjustRecipe`) | Garment/GarmentEdits.cs, Garment/GarmentRecipe.cs, then GarmentBuild.cs |
| `garment open` | Program.Garment.cs: `GarmentAdjust` (`AdjustRecipe`, case `open`) | Garment/GarmentOpen.cs (`Run` at the end of GarmentBuild.cs's build, `Facts` for the check, `OpenMap`), GarmentRender.cs (`open<n>`, `at_<Bone>` views) |
| `garment set` | Program.GarmentTry.cs: `GarmentSetCommand` | Garment/RecipeLines.cs, `AdjustRecipe` |
| `garment try` | Program.GarmentTry.cs: `GarmentTryCommand` | Garment/RecipeLines.cs, GarmentBuild.cs, Garment/GarmentCheck.cs (`GarmentCheck.Rows`), Garment/GarmentRender.cs |
| `garment mirror` | Program.Garment.cs: `GarmentMirror` (a final item: `GarmentMirrorFinal`) | Garment/GarmentEdits.cs (`Mirror`, `MirrorMesh`, `MirrorItem`) |
| `garment unpaint`, `unpin` | Program.Garment.cs: `GarmentForget` | Garment/Worn.cs (`GarmentFiles` marks) |
| `garment source` | Program.Garment.cs: `GarmentSource` | Garment/GarmentHand.cs (`Adopt`, `AdoptedConflicts`, `RefuseVerb`), GarmentBuild.cs (an adopted item written as its source has it) |
| `accept`, `garment accept`, `rig accept` | Program.InPlace.cs: `AcceptCommand` (`Accept`) | Master.cs (`Traces`: the recipe, source, a mirror's record, cached checks; `Size`); what a final item is: Garment/GarmentHand.cs (`GarmentFinal`) |
| `weights`, `garment reskin` / `weight assign\|smooth` / `part <n> weights` on a final item, `rig weight assign\|smooth\|blend\|mirror\|copy` on a body without its recipe | Program.InPlace.cs: `WeightsCommand`, `GarmentInPlace`, `RigWeightInPlace` (`InPlaceWeights`) | InPlace.cs (`Weights`: the edit on the welded vertices, AutoRig/RigWeights.cs `Edit`, `Relax`, `Keep`, AutoRig/WeightCopy.cs `Apply`, Garment/GarmentSkin.cs for `skin`; only the changed vertex lines written, `RigFile.Write(only)`) |
| `rig weights`, `rig move`, `rig gradient` (the same edits as rig verbs) | Program.Rig.cs: `RigDispatch` -> Program.InPlace.cs | InPlace.cs |
| `move`, `garment part <n> move\|turn\|scale` on a final item | Program.InPlace.cs: `MoveCommand`, `GarmentInPlace` | InPlace.cs (`Move`) |
| `gradient`, `garment gradient` | Program.InPlace.cs: `GradientCommand`, `GarmentInPlace` | InPlace.cs (`Gradient`) |
| `close`, `garment close` | Program.InPlace.cs: `CloseCommand` | Close.cs (`Run`: `Analyse` the part (Cut.cs `PartShapeOf`, the ends' open edges `EndChain`), the path, the blend, the sections, `Write` (only the lines it changes, new lines appended)); its pictures: Garment/GarmentRender.cs views `waist_l_back`, `waist_r_back`, `waist_top` |
| `shade` | Program.Shade.cs: `ShadeCommand` | `Geometry.Edges` and `Geometry.SharpEdges` recalculate creases in selected render groups of a native mesh. |
| `planar` | Program.InPlace.cs: `PlanarCommand` | Planar.cs (`Cut`: the faces `Geometry.OffPlane` reports cut by `Geometry.CutPlanar`, their lines only; `Record`/`Merge`/`Uncut`: the recipe's `written planar`); also called by Garment/GarmentBuild.cs (every build's last step) and InPlace.cs `Write` (`Bent`: the faces an edit bent) |
| `weld` | Program.Weld.cs: `WeldCommand` | Weld.cs (`WeldFile`: the document, `Plan`, `Write`; `Fresh`: what `glb`, `fbx` write goes through it, `join` likewise) over the engine's `MeshWeld` (src/NoZ.Editor.Graphics3D.Anim/MeshWeld.cs: what may join and what may not, shared with the mesh editor's Alt+M) |
| `islands` | Program.Islands.cs: `IslandsCommand` | IslandMap.cs (`Load`: the islands as the import finds them, the engine's `MeshIslands`; `Seen`, `Folded`, `Seams`; `Split`: the proposed planes); its pictures: Render.cs `Islands`, mode `islands` |
| `surface` | Program.Surface.cs: `SurfaceCommand` | Surface/SurfaceCheck.cs (`Run`: which looks each model gets; `Line`, `Json`), SurfaceMesh.cs (shells, rings, which faces of a shell are turned, crowded edges, flat and doubled faces), SurfaceSight.cs (`Sight`: what a player sees of each face's back; `SurfacePicture`: the depth buffer), SurfaceScenes.cs (by itself, a character over its clips, a gun in the hands), SurfaceLevel.cs (a level walked at eye height), SurfaceFix.cs (`--turn`, `--drop`, `--cap`), SurfaceShot.cs (`--shots`) |
| `join` | Join.cs: `Program.JoinCommand` | `Join.Run` (the inputs read as KDL, refusals, parts and their prefixes, vertices placed by Placement.cs, faces and sharp edges re-indexed, sockets/cameras/lights `Placed`, `Turned` for a yaw), `Join.Json`; Master.cs `Exists` for assets |
| `garment open` on a final item | Program.InPlace.cs: `GarmentInPlace` | InPlace.cs (`Open`: Garment/GarmentOpen.cs `Run` on the item as it stands) |
| what refuses (exit 3) | Master.cs (`Message`: a regenerating command on an asset without its recipe; `Exists`: a generator onto a file that exists) | the commands' own checks: `Glb`, `IconCommand`, `WeaponIconCommand`, `ClipCommand` / `ClipSetCommand` (`--replace 1`), `RigRunCommand` (`--start-over 1`), `LoadWithRecipe`, `RigTuneCommand`, `RigCarryCommand`, `GarmentMake`, `GarmentInPlace` |
| `garment reskin` | Program.Garment.cs: `GarmentReskin` | Garment/GarmentSkin.cs on the item as it stands (GarmentFit.cs's adopted branch: not fitted) |
| `garment colours`, `colors` | Program.Garment.cs: `GarmentColours` | Program.Garment.cs (`Recoloured`) |
| `garment kit` | Program.Garment.cs: `GarmentKit` | Garment/Worn.cs (`Compose`, `HiddenFaces`) |
| `garment check` | Program.Garment.cs: `GarmentCheckCommand` (`GarmentChecked`) | Garment/GarmentCheck.cs (`Rows`, `WearSubject`, `WearFrame`, `RestFacts`), Garment/GarmentFaults.cs, Garment/GarmentPairs.cs |
| `garment shot` | Program.Garment.cs: `GarmentShot` | Garment/GarmentRender.cs (`Shot`, `Colours`), AutoRig/RigRender.cs |
| `garment sheet` | Program.Garment.cs: `GarmentSheet` | Garment/GarmentRender.cs (`Sheet`) |
| `garment sheets` | Program.Garment.cs: `GarmentSheets` | the check and every sheet |
