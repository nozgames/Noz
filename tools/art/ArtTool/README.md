# ArtTool

A headless editor for agents: it draws a game's `.mesh` and `.vfx3d` files with the engine and the game's own shaders, palettes and light, from the
sources as they are, checks them, and changes them by steps. No editor is opened, and nothing is imported until `import`. Windows only (the D3D12 driver).

```
src\noz\tools\art\art.cmd guide                 the pages, one for each kind of work: agents read theirs first (PAGES.md; the long text in parts: GUIDE.md)
src\noz\tools\art\art.cmd look zebra lion       words, then the paths of the pictures
src\noz\tools\art\art.cmd help look             a call's entries
src\noz\tools\art\art.cmd mcp                   the same calls for an MCP client; its pictures come with the answer
```

In a game's `.mcp.json` it is started through [`tools/mcp`](../../mcp/README.md), which answers the client before the engine is checked out and the
tool is built, and starts it again when it has built itself anew:
`"art": { "command": "cmd", "args": ["/d", "/c", ".\\eng\\mcp.cmd", "art", "src\\noz\\tools\\art\\art.cmd", "mcp"] }`.

`art.cmd` builds the tool the first time (about 20 s) and again whenever its source or the engine's is newer (`Upkeep.cs`), into
`<engine>/.noz/art/app/<n>`. The first call starts a program that stays (`Server.cs`): one for each game folder and build, with a window
that is never shown, ended by `art stop`, by half an hour without a call and when its game's folder is gone. It runs from a copy of the
build in the user's local app data (`Away.cs`) and keeps no file of the game open, so a worktree can be removed while it runs. A character of 20,000 faces then takes about 0.3 s a sheet.
What was worked out stays: of a mesh as it is (`KeptOf`), and of a part of one or a clip by all that goes into it (`Kept`), so that a call with nothing changed is
answered at once, and one after an edit does again what the edit reached (a place under cloth from each side by itself, the sides beside each other: `Under.Seen.cs`). The program holds about 1.5 GB at most, what was not asked for the longest goes first, and
ten minutes without a call let all of it go (`Room.cs`). During a long call it may be some 2.5 GB, for from 2 on what is dead is let go while it runs (`Room.Watch`; the log's `memory in a call`): the collector is the server's with six heaps (`ArtTool.csproj`), for with one thread every call stood half its time waiting for it, and what is large to it is only what is larger than a pose of a mesh, for a few of those had it look through everything; how long it stood is in the log's `spent` line. Calls that only read run side by side in it, three at a time on half of the cores that nobody else uses, six at least (`Cores.cs`; loops go through `Parallel`, which here is the
kernel's `Share`: a few threads help all calls, nobody waits for one to come free) and as many light ones (`Calls.Light`) beside them, the parts of one `check` (`Together.Ahead`) and of one `ready` of a mesh too, and their pictures are drawn one after
the other on the thread that has the engine (`Studio.Take`); every other call, and one with an effect or a film, runs alone (`Calls.Beside`), but a `save` goes on while others read, `guide` always, and what `then=` asks after an edit is beside others again (`Order.cs`: which call waits for which, for the program and for a client's calls). Before a call it looks whether the shaders or `editor.cfg` have changed (`Studio.Fresh`): the engine is then started anew. What it writes is in `<game>/.noz/art`: compiled shaders and palettes, `pictures/`, what `ready` worked out, `log.txt`.

## What a game says

`art.cfg` in its root, the same file MeshConvert reads; all of it optional:

```
[look]
level = harbour             the level whose light pictures are taken in (default: editor.cfg [mesh] picture_level, else the engine's:
                            no tone can be judged then)
spot = spawn_3              where in it things stand: a marker, or x,y,z (default: the spawn in the middle)
own_light = 0.2             what the game adds to its characters by code (below)
shade_reach = 1.2           what it sets Shapes3D.ShadeReach to for them
own_skin = 0.05             ... and Shadows3D.OwnSkin, metres (default: the engine's)
gloss = 1                   what the game sets Shapes3D.Gloss to
rim = 1                     ... and Shapes3D.Rim for its characters
rim_even = on               ... and Shapes3D.RimEven, off when nothing is said. Every switch in here takes on, true, yes and 1, or off, false, no and 0
fov = 60                    its camera's, from top to bottom, for what is seen from afar: `shots=front 12m`
front = -z                  where its things look at rest: +z (the default), -z, +x or -x

[vfx]                       how effects are seen; a call can say otherwise
seen = own, 12, 40/64 fov 34        from where: its owner's eyes, or metres / degrees down / degrees round (4 at most), each with
                            a lens of its own where that camera has another
fov = 74                    the game camera's, from top to bottom
ground = #7FA05A            a colour, a mesh, or an object of the level by its name
owner = zebra:idle          whom they come from, their measure: a mesh, a clip's first frame, several as cart, horse
eye = 1.62                  how high its eyes are
guide = docs/effects.md     the game's style guide: its palette, and the limits of its groups (below)
shapes = any                for a game whose effects needn't be plain silhouettes in whole colours

[vfx shot_*]                the same and more for those of a name; the first section that fits
group = own shot            its group in the guide: seen from where that says, held to its limits
at = 0,1.2,0.4              where on its owner, front +Z (not used, nor up and turn, where the owner's own `effects` name it)
up = 0,0,1                  where the effect's +Y goes
turn = 180                  degrees round that way: one made with its front at -Z
travel = 30,0.4             along that way: metres a second, seconds. Another way, x,y,z and seconds: 0,0,30,0.4 is ahead.
                            0,0,30,0.4,owner: its owner goes too and the camera with him, what is left in the world stays behind
tint = #FFDE70              the colour the game plays it with
strength = 0.5              the strength the game plays it with, where the file says `byStrength` (unsaid 1)

[vfx moment:goal]           a moment of the game: its group, all else is the game's
group = goal

[moments]                   how `moment:<name>` is filmed (docs/Vfx3D.md, "Moments"): the game has to call MomentFilm.Init
run = bin/game.exe --level harbour --background --mute --window 1280x720        starts it; the tool adds --moments. Its log has to go
                            to the console. {port} becomes a free port. Never what a running game of the user's uses.
                            {mesh} becomes the mesh a moment is asked for, by the name of its file (`--as {mesh}`): one moment then serves
                            them all, each with films of its own. `check zebra:moment:run`, `look zebra clip=moment:run`; its pictures and
                            effects `look zebra:moment:run`; without a mesh it is refused. The game has to draw the Owner with that mesh
build = build.cmd           run when a source is newer than the build: it has to build the code and to import the assets
exe = bin/game.exe          the game itself, where `run` starts something else: its files' newest time is the build's age
sources = src, assets       where a newer file is looked for (default: src and editor.cfg's [source])
seconds = 240               it is ended when it takes longer

[camera]                    where the game looks at its things from, a line a camera, any name: what none of them
match = pitch 64 distance 40 fov 34         shows is no fault to `check`, what is largest there comes first. Degrees down,
follow = pitch 5..25 distance 7 fov 50      metres, degrees from top to bottom; `yaw -60..60`: from ahead only. `noz mesh holes` goes by them too

[needs zebra*]              what the game looks for in a mesh of such a name (several with commas; the last section that fits): `check` says what
parts = body                it lacks. Lists, with * in them: parts, bones, sockets, props, clips, gradients (colours the game replaces), planes,
bones = Swing_*             corners; meshes: files there have to be, {name} is its own
meshes = {name}_calm, {name}_joy
mix = LeftArm.. | * within 0.17 of LeftArm           a corner that hangs on bones of both, however little, lies so near that joint; `..`: and all under it, `*`: every
                            other bone (a collar bone and a neck too, which `Spine*` lets through); several with `;`
reach = *Shoulder 0.17      so far from its joint such a bone may hold anything, however little: several with commas
triangles = 4000..24000     and height, in metres. A section without a line counts as none: one that is let off gets a line it fulfils

[sheet]                     where the views of its concept sheets lie, for `look sheet=` and MeshConvert's `concept`; [sheet zebra*] of those
size = 2016x960             of a name, [sheet zebra/faces] of the one in that folder; the last that fits, those with a folder after the others.
                            The picture the numbers are of: one of another size and the same shape is scaled
pixels = 402                a metre
floor = 850                 the row the soles stand on, from the top
front = 250                 the column of each view's middle: front, left, back, right; one the sheet has not is left out
left = 764, 408             a view drawn larger: its own pixels a metre, and its own floor after them
back = 1261                 without all this `look sheet=` guesses, and gives the lines to write here
faces = calm, glad, sad     a sheet of faces, row by row from the left: how the meshes' names end; `front` and `floor` are the first one's

[shots card]                what everybody looks at each time, by one word: `look zebra shots=card`. Any entry of `look`; what a call says goes first
shots = front; back; front34 close=Head; front 5m; front 12m
dress = own, blue

[dress blue]                the colours of another team, as the game changes them, for `dress=blue`: a gradient of the palette = the one
red_* = blue_*              drawn in its place

[brief]                     what `brief` tells before a work begins: sections of the game's own texts,
all = docs/art.md#Rules     commas between; a heading may have some in it. 150 lines in all, more is said to be cut off
vfx = docs/effects.md#Words
characters = docs/people.md#Look, docs/said.md

[import]
run = import.cmd            the game's own importer (default: import.cmd where there is one, else the engine's)

[approved]                  the finished ones a new one has to fit beside, a line a kind
characters = zebra, lion
runs = zebra:run, lion:run@1a2b3c4, horse:trot*         clips as well, for `clips` and `check zebra:run`: a clip, one as it was at the
                            commit it was accepted in, all of a name

[plays]                     which meshes play a clip, where several share their parent's: calls that go over all clips of a mesh
wave_slow = zebra           leave out what only others play, and say so. A clip without a line is everybody's; one a mesh's own file
hop_* = zebra, lion*        lists it always plays; asked for by its name, any is looked at. A name nothing has any more is told

[mass]                      how heavy a mesh moves, 1 as people do (0.2 to 5): `clip`'s steps weight, follow, settle, windup
ogre* = 2.2

[weight]                    what the parts weigh, where people's hundredths are wrong for the game's figures: head, chest, belly, hips,
head = 14                   arm, forearm, hand, thigh, shin, foot (one side), or a bone by its name

[motion]                    what `check` allows a clip: of every mesh, or `[motion zebra]`, `[motion zebra:run*]`, the last that fits
slide = 3                   how far a standing foot may slide, cm
sink = 2.5                  how far it may go into the ground
air = 3                     how far over the ground it may stand
spot = travels              it goes over the ground in the clip itself, as a dodge the game doesn't move does: no fault that the body leaves its spot;
                            or how far it may, in cm (35)
limits = neck.back 120 (a long neck)      how far its joints may go instead of what a body's can, each with the reason in brackets: without
                            one it is refused. The names: `pose check <mesh> --limits 1`; and people.arm, leg, trunk, or a joint, people.hip: how far from the nearest recorded pose, or `off`, not asked of this body
strained = fault            a joint past what is usual is a fault, for clips made now: `[motion zebra:cheer]`. Unsaid it is advice
dull = still, stops         what looks lifeless or weightless on purpose: still, stops, together, beat, alike, windup, settle, hit, clock, fall, arc, about, over, landing,
                            support, thrust, hips, crouch, statue, beside, order
apart = 12, contact         the game plays what lies before and after these frames or markers apart and blends over: no jump there is a pop
hit = contact               which frames or markers are blows, beside the markers hit, strike and blow: a hand must not have stopped before it lands there
length = 1.2                what the game gives a clip, for `ready zebra:cheer`: the seconds,
speed = 3.2                 the metres a second it moves him at meanwhile,
from = idle, run 0.15       what plays before it and after it, and over how long the game blends (0.2 s),
to = idle
touch = hand_r Head 0.6s..1.2s     where a hand or a foot has to be, all that time or at one moment (0.6s), on every body that plays it; several with `;`
holds = ball 0.22           what the game's code puts in his hand: the bone it hangs on and how wide it is, in metres; is it in his body?
take = moment:chase         a take of the game in which he plays it, or a file: what is wrong in it is told as well
mass = game                 the game itself makes a clip heavier or lighter on whom [mass] says so (`[motion okapi:*]`, the mesh whose clips they are): `ready` doesn't ask
                            for a look at them beside each other
feet = game                 the game puts the feet on the ground itself: of a clip alone they are not known, in a take they are judged

[held]                      what the game's code puts in his hand, for the calls about his clips: by mesh and clip, the first that fits; `held=` says it for one
zebra:blow* = sword on RightHand       call. A mesh on a bone or a socket, more with `;`. In a hand it lies in the grip: its origin in the palm, its longest side out at the
zebra = shield on LeftForeArm at 0 0.1 0.05 turn 0 90 0      thumb; `at` (metres), `turn` (degrees) and `scale` in the bone's frame say otherwise

[skeleton horse*]           a skeleton that is no person's, once for all meshes that have it (by name, or the parent they stand on; the last that fits)
poses = assets/horse_poses.anim         its test poses: a clip whose markers name them, a pose every 3 frames; `poses horse draft=<file>` writes the first
feet = hoof.L, hoof.R       what it stands on, `hips` what carries it, `head`: left out they are guessed, and it is said so
limits = cannon.L -10..60, tail_0 25    how far a joint goes from rest, degrees: a hinge from..to, or a ball. Else its ragdoll's joints; else not known.
                                        A mesh without clips or test poses is bent to these
stiff = on                  its bones carry stiff parts, a turret or plates: nothing is asked of how a skin bends; `rig`, `poses` and `ready` say so, or which faces hang on two bones all the same

[ready]                     what has to be ready before the game's tests pass (`ready kept=true`, by files alone; it ends with 1 when one is
meshes = zebra, lion*       not): without a line, nothing
clips = zebra:*

[ready mesh zebra*]         what the game asks besides, a row a line; every section that fits holds, several names with commas
bat = look: he holds the bat by its grip | look {mesh} clip=hold         somebody has to see it; after `|` the call for the picture
hands = run: tools/hands.cmd {mesh}                                     passed when it ends with 0; its last line is what is told

[ready clip *:throw*]       the same of clips; one that bodies share is asked on the mesh whose clip it is, a command with {mesh} on each
aim = look: the ball leaves where he aims | look {mesh}:{clip} film=true

[turns]                     what the game makes of the arms after a clip, by the engine's ArmTurns3D (src/NoZ.Graphics3D/Animation): its numbers again. Every
caps = Cap_L, Cap_R         clip is then drawn, measured and judged so, a take as it is. Without the section, as the clip has them.
twist = cap 0.45, arm 0.78  caps: the bones on the two arms' joints that take the shoulders' share of a twist, left and right. twist: shares of it
collar = up 32, aside 18    (raised 45). collar: degrees the collar bone goes along with a lifted or reaching arm (from -40, to 70). wrist: degrees a hand
wrist = most 40, gives 0.35 is turned on its forearm at most, what of the rest the upper arm takes (middle 50, sure 80, bends 45, folds 125). In
                            brackets the engine's own; what isn't named is off

[stands]                    what `stands` holds a thing to; a call can say otherwise. Without a limit it tells numbers only
least = 0.8                 stands off its ground by, at least
lost = 25                   percent of its outline that may be lost
ahead = 1.5                 its pull against the strongest rival's, at least
colour = 2                  what colour weighs against lightness (2: the default; 1: plain OKLab). Limits are for one weight: with
                            another they have to be found again
part = 75                   the loudest part of a rival under `loudest=`: what this percent of its pixels stay under (the default)
fill = 0.32                 the share of its height squared that a thing fills (the default: a standing figure)
```

A line that begins with # is a comment, in any `.cfg`.

What only this PC has is in `<game>/.noz/art.cfg`, never in git; a worktree takes the main working copy's when it has none of its own:

```
[clips]
folders = D:/clips/people, D:/clips/animals     libraries of .fbx and .glb clips, for `clips` and for `clip=run/sprint.fbx`

[recorded]                                     (or in the game's own art.cfg) clips of people recorded, against which `check` and `ready` hold those of a person
folder = D:/clips/people                       .fbx and .glb; `clip=ball/pitch.fbx` finds them there too. Nothing of them, nor what is measured, goes into git
grade = good                                   which of its index.csv, where that has the column (the default); any: all of them

[known]
folder = D:/art-known                          where what was worked out lies for the next program, of all projects (default: %LOCALAPPDATA%/noz/art-known)
```

An `index.csv` in such a folder gives its clips words to be found by: the first line names the columns, `file` (the place in the folder) and
any others; `grade` says `good` or `maybe`. A library's files, measures and pictures stay on this PC.

### The game's light

A mesh is drawn as it is lit at that spot of that level when the game runs: the level's sun and the shadows of what stands there and of
itself, its lamps, its baked light, fog, tone mapping and look, by the same engine calls. The level is built from its `.level` into
`.noz/art/level` by the importer's code, again when it or a piece of it has changed. Held against a running game, the same character in the
same pose from the same place, the pixels are about 1 of 255 apart. Not in it: the ground and what lies on it, the glow, and the
screen-space occlusion, which leaves characters out unless a game asks for them.

What a game does to its light by code the tool can't know, it has to say it here:

- a light of its characters' own (`Shapes3D.Lighting` round their draws): `own_light`, how strong, white, from the eye's side and from above
  in equal parts, which is `LightDirection = normalize(normalize(middle - eye) - up)`. Is it another one in other places, name the usual.
- `Shapes3D.Rim`, `Gloss` and `ShadeReach` as it sets them: `rim`, `gloss`, `shade_reach`; `RimEven`: `rim_even`; `Shadows3D.OwnSkin`: `own_skin`. `Environment3D.ModelNeutral`: `editor.cfg` `[look]`.
- an environment it changes after loading the level (a time of day): put what it is most of the time into a `.level` of its own and name that.

Effects are seen in the level's environment and glow, without its lamps, shadows and baked light.

The rest is `editor.cfg`'s: `[source]`, `[mesh] flat_normals`, `[mesh] island_weights` (planes that turn as one: every picture, `check`'s leaks, and the marks `ready` keeps of what tells of light in a pose follow it), `[look] model_neutral`.

### The guide of its effects

`check` and `brief` read two tables in it, wherever they stand, known by their columns. No limit is the tool's or `art.cfg`'s.

```
| Colour | | Family | Kept for |
|---|---|---|---|
| `ember` | `#EAB366` | fire | the outside of a flame |

| Group | Seen from | Size, least - most | Stands, least - most | Gone after | Hides at most | Approved | Judged |
|---|---|---|---|---|---|---|---|
| own shot | own view | 0.8 - 1.6 % of the picture | 80 - 300 ms | *open*; before the next | *open* | 1a2b3c4d | "great", 2026-05-01 |
| shot of others | 12 m, 35 m | *open* - below 1.7 bodies | *open* | 2 s | 0.2 s | none | too big, 2026-05-01 |
```

Size is a share of the picture (`%`) or times its owner (any other word); times are `ms` or `s`. `open`: nobody has judged it, the number is
told and not judged. `below` and `above` leave the number itself out. What comes after a `;` is for people. A group can have several rows.
Approved is the commit the user accepted it in: `check` holds the file to it, `name@approved` names it in every call. A cell that is
none of this is named in the answer.

## The code

- What is kept of a file (art.cfg, palettes, meshes, clips, levels) goes by what is in it, never by its time alone: `FileMark` (`../MeshConvert/FileMark.cs`).
- `Lately.cs` is `check changed=true`: the mesh against what its last whole check saw (`.noz/art/checked`, written by `check` and `ready`), by `Broke.cs`, which holds two states of a mesh against each other in the few moments that bend most what is another in it. Whoever adds a look to `check` or `rig` that an edit can break adds it there.
  `Near.cs` says what lies near a change. After an edit the whole look at holes draws anew only the pixels it changed and corrects the sums of each side (the engine's `MeshBacks.Again.cs`); a copy on which a step is tried is held against the mesh itself, and a mesh nobody saw in that pose against the last one that was; cloth looks again only at places whose
  small pictures have another triangle in them (`Under.Seen.cs`). Both give what a look at everything gives, to the letter.
- What is kept of work: `Kept.cs`, by a key (`KeyOf`, `TakeKey.cs`) that has all that goes into it; whoever adds something to the work adds it to the key. `KeptTests` makes a row of edits and holds
  every answer against one of a program that has kept nothing, `KeptPosesTests` every pose of every clip. What could not be read, or was written while it was read, is never kept.
  `OnDisk.cs` leaves a part of it for the next program that is started, what lies under cloth, what every side showed of holes, the twist test and where a rig breaks (`Breaks.Known.cs`), which take longest: in one folder for the whole PC
  (`%LOCALAPPDATA%/noz/art-known`; `[known] folder` in `.noz/art.cfg` names another), in it a folder a build of the tool, 2 GB at most, the oldest going first. Only sums and numbers lie there, no name and no path. The folder may be deleted at any time.
  What several threads share is made whole before others see it: a table filled at the first asking is filled in a local one, then put in its field. `Spent.cs` counts what a call was made of; it stands behind the call in `log.txt`. `../speed.cmd` times all calls.
- `Game.cs` the project: names to files (`Settle`: those of a draft outside its folders), palettes, light. `Host.cs` the engine without an editor. `Together.cs` many of a kind at once, told in their order. `Unforeseen.cs` what goes wrong in the tool itself, told in its place without taking the rest of an answer along. `Model.cs` a `.mesh` made in memory
  into what the game draws, posed, with all it holds: `Whole` (the engine's `MeshWhole`) numbers the faces of a mesh and of its
  props through, and every call names, checks, compares and measures by it. The same at a git revision, its props as they were, is the engine's `MeshPast`.
- `Motion.cs` a clip on a mesh, posed by the engine and measured (feet, speeds); `Stance.cs` its numbers and what is different in words;
  `Clips.cs` which clip a name means, and one of another skeleton put onto this one (MeshConvert's `ClipRule.cs`).
- `ClipCall.cs` the call `clip`: its drafts, its answer, a new clip listed in its mesh. `ClipWork.cs` the clip as every joint's pose at every frame, and the
  steps that change it, by the engine's own mirror, layers and blends; `ClipFeet.cs` puts its feet where they belong, `ClipJoints.cs` smooths and untwists joints and rolls a thigh with its knee.
  `People.cs` what recorded people do, measured once from the folder of `[recorded]`; `ClipFaults.People.cs` a clip held against it, `NaturalArm.cs` the step that turns an arm back to them,
  `Grips.cs` what several clips have alike by how a thing lies in the fist, with the turn that mends it, `GripSheet.cs` a grip judged in poses before there is a clip, `ClipFaults.Order.cs` whether a blow goes through the body.
  `ClipLively.cs` mends what is dull (`follow`, `settle`, `windup`..). `ClipPoses.cs` lays poses said in words as keys on the user's own layer and keeps what it laid
  beside them (`posed` in the `.anim`), so that it knows its own from the user's; `PoseText.cs` reads the words, `PoseBody.cs` puts a body into them. The user's edits stay keys: what is written under them is whatever base gives
  the pose wanted. A draft keeps its steps, and they are done again when the file was written meanwhile.
- `Search.cs` the call `clips`: words and measures, and the sheet. `Library.cs` the clips there are, this PC's and the game's own.
  `Facts.cs` what a clip is, measured from its skeleton alone; kept in `.noz/art/facts.json` until its file changes.
- `Source.cs` what runs in time: a picture at any time, and its course. From that come the moments a sheet shows, two in step, and the
  strip with bars and curves under the pictures (`Timeline.cs`). A new kind of thing to look at is a new `ISource`.
- `Effect.cs` a `.vfx3d` as it plays in the game (`[vfx]` above): the same steps from the same seed each time. `Strength.cs` how strong
  it is, measured by the engine's `MomentPictures` like the film of a running game, and two held against each other. `EffectSheet.cs`
  its `look` and `compare`. `Style.cs` reads the guide, `EffectCheck.cs` holds an effect to it, `EffectBrief.cs` tells it with `EFFECTS.md`, what holds in every game. `GameView` in `Picture.cs` is the game's camera: a part of its picture, with the level's sun and glow.
- `Shown.cs` what both an effect and a moment of the game are to the sheets and to `check`. `Filmed.cs` a moment, read from its film (facts.json and
  pictures), and its takes, which are clips for every other call (`Clips.cs`: `moment:chase`); `Cinema.cs` makes the films, under `.noz/art/moments`, the last 24 of each mesh kept, and reuses one as long as nothing of the game is newer.
  `Outside.cs` starts the game's own programs.
  `Stalled.cs` tells of a call without an answer after a minute, what it waits for and since when: to who asked (a progress line), with the next answer, in the log; what stands
  still for five, or works for thirty, is given up and the program started anew. Whatever waits for somebody else says so (`Doing.For`).
- `Place.cs` a spot in a level, with all of the light the game has there.
- `Stage.cs` every sheet is lanes (meshes or versions) at some moments (rest, a clip's frames) from some views. `Picture.cs` takes the
  pictures, `Sheet.cs` puts them together. `Shots.cs`: pictures asked for one by one, on one sheet. `Choice.cs` names faces by words, `Layers.cs` those of a cloth, its lining and what lies under it. `PoseShots.cs`: the test poses in `shots` by name. `Difference.cs` says what changed: by the vertices, or by the faces where a mesh was made anew. `MotionChange.cs` the same of two motions: places, turns, sizes, the file's header.
- `Numbers.cs` numbers of vertices and faces on a picture and what lies at a spot, `Rims.cs` open edges in their order, `Where.cs` a place in words, `Depths.cs` where
  a place is on a picture and what hides it.
- `SheetLook.cs` the picture and the answer of `look sheet=`. `SheetPicture.cs` a sheet's figures and their outlines, finer than a pixel; `Flat.cs` the mesh
  seen flat, as a sheet is drawn, with the face at every point; `SheetFit.cs` where the views lie (MeshConvert's `ConceptLayout` reads `[sheet]`) and what of
  it is the painter's; `SheetUnlike.cs` what is unlike: limbs held otherwise, pieces moved, runs of the outline, patches of colour inside it. `SheetTones.cs` which colours of the palette its planes have there. `SheetTrace.cs` a
  sheet without a mesh, under a grid, in numbers. `Bend.cs` a bone turned, `Sweep.cs` farther and farther, with the bone above it as the clips turn that. `Swap.cs` all that can stand in a prop's place: a character's faces. `SheetFaces.cs` each of them against its own drawing, `SheetNames.cs` the named corners, `SheetPart.cs` which faces a sheet of a head means.
- `Cameras.cs` where the game sees its things from, and the state a mesh is in (`without`, `with`).
- `Faults.cs` what is broken in a mesh, `Needs.cs` what the game needs and it lacks, and which of it an edit broke, `Approved.cs` what is unlike the approved ones, `Worn.cs` which body wears a head and covers where it is open.
- `Suns.cs` the same picture with the sun from so many sides (`look suns=8`).
- `Leaks.cs` whether each plane is one even tone, measured on the normals the import made and the pose turned; `LeakSight.cs` draws it (`look leaks=true`), `Shares.cs` how much hangs on a bone (`look weights=`),
  `LeakRows.cs` says it (`check`), each with the step of `LeakMend.cs` that parts it, all sought side by side and kept (`LeakSought.cs`; `LeakLine.cs`: as a drawn line, where there are no rows of quads; none that would show as steps or a hairline), and `LeakTogether.cs` holds back what doesn't go with the steps before it; `IslandChange.cs` which islands became one or fell apart (`check since=`), `IslandParting.cs` whether one that fell apart is the worse for it,
  `IslandKeep.cs` the same after a step that puts faces together; `EdgeLines.cs` edges by their vertices' numbers.
- `Flipbook.cs` `film=true` of look and compare: the page that plays clips (`Flipbook.html`) and the sheet with the spacing on their paths. `Mp4.cs` writes the same as an .mp4, by Media Foundation, which Windows has; where it is missing the answer says so and the page is there all the same.
- `ClipScore.cs` one number for a clip beside the recording it is nearest to (`People.Alike` finds it), so that a change is seen to be better or worse: the one score, for every call that shows one. It opens and closes no row.
- `ClipCurves.cs` how a motion goes through the body, hips, chest, shoulder, elbow, wrist and the tip of what the hand holds: angle, speed, the frame each is fastest at in the same blow, their order, corners. The one place where that is worked out; `CurveSheet.cs` is its picture and words, `curves=` of `look`.
- `Jointed.cs` `as=figure`: a jointed figure in place of the skin, made at rest from any skeleton, a stiff solid a bone; `Model.InFigure` poses it wherever a mesh is posed, so sheets, films, `compare` and curves have it.
- `Silhouette.cs` `as=outline`: black on light, filled from the triangles a picture would have drawn, without the engine; `Model.InOutline` marks its surfaces.
- `Plays.cs` which mesh plays which clip (`[plays]` above).
- `ClipWords.cs` a clip written out as poses in words (`words=`).
- `ClipWeight.cs` the step `weight`; `BodyMiddle.cs` where the body's middle is, what each part weighs and where that sits (`[weight]`, `[mass]` above).
- `ClipFaults.cs` what is broken in a clip (feet, seam, pops, shakes (`ClipFaults.Shake.cs`), limbs wrung thin (`ClipFaults.Thin.cs`; `Turns.cs`: the arms as the game turns them), jerks, joints bent backward) and the numbers it is held to the approved ones by;
  `ClipFaults.Dull.cs` what makes it lifeless, as advice, with the numbers of recorded people it was measured against, `ClipFaults.Weight.cs` and `ClipFaults.Forces.cs`
  whether he weighs anything, by what the ground would have to do to him (`ClipForces.cs`); `ClipFaults.Bones.cs` how far joints go, of a skeleton that is no person's by `[skeleton]`; `ClipFits.cs` whether it fits what the game does with it (length to touch above);
  `ClipThrough.cs` a limb in another, by MeshConvert's scan, and the other hand through what a hand holds; `ClipVerdict.cs` which clips are its kind, and the answer of `check zebra:run`.
- `Since.cs` what `since=` of `check` and `rig` holds a mesh against, a revision or a mesh file anywhere, in the same poses and frames, a bone that only one of them has a `swing` row for swinging in both by that row, and `poses=` by their names.
- `Rig.cs` the call `rig`: where a rig breaks in motion, beside the approved ones, and its sum as one sees it (`Looks`). `Openings.cs` which open edge one looks in by, for `check`. `Strain.cs` what a pose does to each triangle, against rest
  and against those round it; `LimbRows.cs` the row of edges `ring:` means; `Breaks.Strains.cs` how much each clip strains each joint, kept by the skin that joint has, `Rings.cs` how thin a limb gets at its joints, for `rig` and `check`; `Holds.cs` how much of its thickness a joint keeps when it bends; `Overlaid.cs` what is worn there and counts for neither: a loose sleeve round the arm that bends in it, a strap over a shoulder; `Corners.cs` whether an elbow or a knee has a corner then; `Drags.cs` what of the trunk a raised arm draws along (a sleeve, which goes round the arm's bone, is none); `Shoulders.cs` whether chest and blade go with the collar bone; `Under.cs` what lies under a cloth and comes through it, at rest or in some frames, by an edge too and beside a hem, for `check` and `ready`; `Under.Sunk.cs` the other way round: a strap whose rim goes down into the body, which shows in a notch; `Breaks.cs` which poses are looked at; `Streaks.cs` whether one sees what is drawn out there; `Blame.cs` why, from the weights;
  `Weights.cs` weights as colours, and an edit of them before and after in a pose. `Try.cs` the steps of an edit with several values, side by side, none of them kept (`edit try=`), each with what it newly breaks where it shows more than the mesh does now (`Faults.Anew`).
- `Skeleton.cs` what is known of a skeleton: feet, hips, head, how far its joints go; `TestPoses.cs` the poses it is bent into besides its clips; `Twists.cs` the twist test, each joint turned and bent a third further than its clips do it, for `check` and `ready`; `Moves.cs` every frame of all of them at once, for `thin`; `Fades.cs` where a limb bends; `Spare.cs` which faces nobody would miss, for `ready` and `look density=idle`; `Poses.cs` the call `poses`.
- `Ends.cs` what is wrong at the ends of the limbs, near: splinters, a shin that runs on into the foot, toes stuck on, for `check` and `ready`; `Dangling.cs` a strap that ends in the air a little before what it runs at, told with them.
- `Swung.cs` how the swinging bones hang through a clip, by the engine's `Swing3D` and the mesh's own `swing`, pushed or drawn when a call asks for it; `SwingThrough.cs` whether that goes through a limb, for `check` and `ready`; `SwingStep.cs` the step that changes those numbers.
- `Creases.cs` whether the crease drawn at an elbow or a knee lies where the skin folds, and the step for it, tried on a copy, for `ready`; the border of a hem is none.
- `Rough.cs` borders that aren't clean, stairs, teeth and points off their line, with the step that was tried for each, for `check` and `ready`; `Notches.cs` a hem that has a notch since, which the other side's has not.
- `Scraps.cs` two more of them: a plane that lies in single faces among others, and a gap of a few millimetres where two parts meet.
- `Teeth.cs` a border that goes in teeth or waves in a bend since an edit of the weights, for `edit` and `rig since=` and `edit try=`, ranked by what the game's camera shows of it (`Sighted.cs`); `Even.cs` the step for it, the same shares all round a limb.
- `Causes.cs` why a cloth folds inside out and which open edge lets one see in, each with a step that was tried: for `ready`, and `check why=true`. `Brings.cs` what such a step breaks elsewhere: one that does is not printed; nor is one that was undone (`Draft.WasUndone`).
- `BothSides.cs` whether the other side is the same at a place, so that a step is told for both (`Causes.cs`, `Teeth.cs`). `Tried.Tears`: a step that takes neighbours apart is told no more, or with `fade=`.
- `StrapEnds.cs` the stiff piece an end of `band along=` hangs on, whose bone it takes and into which it goes on; `Lined.cs` `weights from=` of a garment with its lining, the outside first and the lining as that.
- `Strangers.cs` `check since=` another mesh that has nothing in common with it.
- `Folds.cs` an elbow or a knee that folds beside its joint, by its weights, for `ready`'s part `creases`.
- `Reach.cs` `rig drag=`: the shares of an arm and its collar bone on the trunk by distance from the joint, as a table.
- `StiffParts.cs` whether a mesh called stiff is so, for `rig`, `poses` and `ready`.
- `Patches.cs` faces that lie among another plane than the one whose name they have, for `ready`.
- `Loose.cs` points of two open edges that lie on each other and part in motion, for `ready`.
- `Ready.cs` the call `ready`: runs what there is to ask of a mesh (`MeshReady.cs`) or a clip (`ClipReady.cs`), a `ReadyPart` each: a name, the files its answer
  depends on, and its rows. A new check is an entry there. `ReadyRecord.cs` what is kept, in the tool's own folder and, once somebody accepted, saw or kept something, beside the mesh, the marks of the files, and who made it as git
  knows it; `ReadyMend.cs` the steps of a kind of rows done as one draft, in time: the same call goes on; `ReadyAccepted.cs` what was let stand of the light, listed with pictures (`accepted=light`), and a word taken back (`back=`); `ReadyShared.cs` what is asked where of a clip many bodies take from one parent; `ReadyGame.cs` the game's own rows, and the check by the kept files alone.
- `ReadyAnswers.cs` many accepted and seen rows in one call, also over several meshes (`answers=`); `Whole.cs` whether a step of `mend=` made the rest of the body worse.
- `Tried.cs` which step mends a joint: its own and those from approved bodies, one after the other on a copy until one does, before `rig` tells it; what came of it stays known until an edit reaches the place (`Tried.There` is its key; `Causes.cs` keeps by it what it tried for `broken`), and `ready` says for how many places that was so. What a step breaks (`Brings.cs`) is looked for pose by pose, and the first new fault that is surely one ends it. `Reworked.cs` where such a copy differs, so that no other joint is measured again.
- `Steps.cs` what an edit can do, a step an entry of `Verbs` with its one line for the call's text (the rest of its words: GUIDE.md, `guide steps`, a line there too), with `Join.cs` (two pieces made one, on the editor's `MeshEdit`), `Split.cs` (bent faces, which the test of the mesh files refuses), `Make.cs` (a face, what closes a hole, a sheet's thickness), `Lines.cs` (cuts and borders by a line drawn in a view, `Drawn.cs`), `Like.cs` (another mesh's planes), `Form.cs` (named corners and the planes between them; `FormFile.cs`: out of a file) and `Shapes.cs` (a tube, a cloth), `Hem.cs` (a sleeve or a skirt longer or wider as one; `HemTrial.cs`: how it bends, tried in the test poses), `Band.cs` (a band wound round a limb; `Strap.cs`: one flat on the body along a path), all on the editor's `MeshForm`, `OtherSide.cs` (what `both=on` leaves out), `Behind.cs` (points a move left behind), `Outline.cs` (an outline, rows between rows), `Follow.cs` (numbers of faces and vertices along the steps of a call), `Take.cs` (a part of another mesh, set on the bones here), `Spread.cs` (a bone's share evenly over the surface), `Swing.cs` (a bone and the weights that lead onto it; `BoneUse.cs`: who names a bone that is to go), `FaceRow.cs` (the faces `row:` means), `JointRows.cs` (a share each row round a joint), `ByDistance.cs` (a share by the distance from one), `ByPlace.cs` (`both=on` of weights where the other side is cut otherwise), the weights of another body in `Steps.cs` itself (`Copied`, on MeshConvert's `AutoRig/WeightReach.cs`), `Astray.cs` (corners a step hung on the other side's bone; which bone that is: the engine's `BoneSides`, nowhere else), `Islands.cs` (islands of light: listed, made planes), `New.cs` the call `new`,
  `Drafts.cs` what is not saved yet, meshes and clips: under `.noz/art/drafts`, put together with what others wrote
  (`MeshMerge`) before it goes into the file.
- `Hints.cs` the line at the end of an answer that names a shorter way: the same step two dozen times, or a `.mesh` that changed on disk since the last answer about it. It
  can't know whether that was the user in the editor, so it says what to do in either case; what git has at HEAD, and what the tool wrote itself, is no change.
  `Runs.cs` the third of several calls of which one could have done all, with that call; and the line of a started program's first answer. A run has its line once.
- `Stands.cs` whether a thing stands out in a running game's pictures: the measure is the engine's `StandOut` (`src/NoZ.Diagnostics`), which a
  game's own check calls as well. `Unused.cs` which assets nobody uses, followed from the code through the assets as text;
  `CodeNames.cs` reads the C# for it: the strings, and the names put together with holes in them.
- `Guide.cs` the call `guide`. PAGES.md: a kind of work on one page, its calls in their order and a step for each want, 6,000 letters at most; a step or an entry
  that is not there fails a test. GUIDE.md: the rest, `## name: what it is about` a part, 8,000 at most. What is said in one is not said again in the other.
- `Things.cs` (`list`: which meshes there are, their drafts, what is not imported or committed), `Config.cs` (`config`: art.cfg read and written by a call, comments
  kept), `Then.cs` (`then=` of `edit`, `new` and `clip`: more calls in the same answer), `PictureFile.cs` (`look` of a picture made before, or a drawing), `AtPixel.cs`
  (what lies under a pixel of one: the last pictures' cameras and posed meshes are kept in memory, of each mesh its faces alone: `Model.Alone`), `JointPlaces.cs` (where joints lie, for `poses`), `Spot.cs` (a
  place asked for by name or by where it is, also where no face is): what an agent with nothing but these calls needs. `PaletteSheet.cs`
  (`list colours`: the palette as a picture) as well.
- `Fields.cs`: words go out as MCP calls with their fields, `look mesh=zebra clip=run`. In the sources, the pages and a step's hint write the short form,
  `look zebra clip=run`: `Fields.In` puts the field's name in where the words leave the program, and a test holds that no answer is without. The shell's form is
  in this README and at the end of `help`.
- `Shell.cs`: an agent that types `art.cmd` in its shell, in a game whose `.mcp.json` has this server, is told in the answer's first line that the MCP call is faster and brings its
  pictures. An agent's session is known by `CLAUDECODE`, `AI_AGENT` or `CODEX_*` in the environment, a typed call by the shell right above `art.cmd` having `art.cmd` in its own
  command line; so a person's shell and a script's run are told nothing.
- `Brief.cs`, `Look.cs`, `Check.cs`, `Compare.cs`, `Edit.cs` (with save and import) the calls; `Calls.cs` lists them; a new one is an entry there, for the command line, MCP and the help at once.
