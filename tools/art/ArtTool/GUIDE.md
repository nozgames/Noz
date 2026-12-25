# art: this game's meshes and effects, seen, checked and changed without an editor

It draws a `.mesh` or a `.vfx3d` as the game does, from the file as it is now. Nothing has to be built or imported to see a change. Names are asset
names or files; `name@HEAD~3` is the mesh as git has it there, `name@file` as it is on disk. The user may work on the same mesh in the
editor at any time: nothing of theirs is lost.

## The way of a job

1. `brief zebra`, or `brief animals` for something new: the rules, the approved neighbours, their sizes and colours. Before anything else.
2. `edit zebra do=...`: several steps in one call; it answers with what changed, what that broke, and a picture before and after.
3. `look zebra lion giraffe`: beside its approved neighbours, at one scale. Then close, from below and in a clip.
4. `check zebra since=HEAD`: what you broke. Then `save zebra`.
5. `import` once, when all of the work is done: only then the game has it.

## Which call

- what does it look like: `look zebra`: four sides and, with bones, the face
- one place of it: `look zebra close=Head`, `close=jacket`, `close=near:0,1.7,0.1,0.1`
- several places at once, each close by itself: `look zebra shots="front; right; front34 close=Head; left close=near:0.2,0.4,0,0.1"`; moments
  of several clips the same way, `clip=run:4@left,throw:14@left`, or in `shots` with a place: `run:4 left close=LeftHand`. One sheet and one
  call: ask for all you want to see. In `compare` the version before stands above it
- does it move well: `look zebra clip=run neighbour=lion:run`: always from ahead and from the side, beside an approved clip of its kind
- one frame of it: `look zebra clip=run frame=12 close=LeftHand`; two clips: `clip=walk,run`
- which clip is there for a motion: `clips catch high on=zebra`: of this PC's clip library and the game's own the best dozen on one sheet, each
  with its measures. Measures can be asked for: `clips run loop speed>4`, `clips turn>70`, `clips getting up`. The user says which is right:
  show the sheet, and look at one whole before you take it
- would that clip suit it: `look zebra clip=lion:run`, `clip=run/sprint.fbx` (the library's, as `clips` names it), `clip=drafts/run.anim`, `clip=D:/clips/run.fbx`: put onto it, nothing is written
- make it, or change one: `clip zebra:cheer from=life/jump.fbx do="cut 0.4s..2.1s; loop"`, see *Clips* below
- does it belong with the others: `look zebra lion giraffe`: one scale, one ground
- its tones: every answer ends with `light: ...`, whose light it stands in. *As the game lights it*: what you see is what the game shows,
  the back dark when the sun is ahead. *No tone can be judged*: the game names no level; add `light=<level>`, and never set a colour by
  such a picture. Another place: `light=harbour`, `light=@spawn_3`, `light=harbour@4,0,-7`; a character has to be readable in the darkest too
- the form without its colours: add `clay=true`; `light=plain` lights every side alike
- what is there: `look zebra what=0.2,1.1,0`: the face at that spot, its number, corners, colour and weights, and what the place is called
  (`left ear, lower back`: say it so to the user). The numbers round it, on the picture and as a list, for steps that join or add:
  `look zebra close=near:0.2,1.1,0,0.06 numbers=true`, from where most is seen; yellow is a face, blue an open edge, whose vertices are listed in order.
  Look before an `add`, a `weld` or a `join`, not after it. Most steps renumber: look again then
- its named planes, each in a colour with its name: add `planes=true`
- what did I, or somebody else, change: `compare zebra` (since the last commit), `compare zebra with=HEAD~3`, `with=<hash>`,
  `with=other_mesh`, `with=file` (your draft against what is saved). Made anew by a generator (*made anew*): its faces are paired by
  their corners, a millimetre is the same; what is left over is told with bone, colour, tone and place
- is anything broken: `check zebra`, with pictures `picture=true`, only your own doing `since=HEAD`, all of a kind `check horse_*`;
  of its clips it looks at the eight poses that show most, chosen from all of them (`poses=20` for more, `clip=run` for one of them alone).
  *an inner layer comes through*: a lining or what lies under a cloth stands out in that pose; move it in or give both the same `weights`.
  A joint that folds into itself in its own colour is not told: `rig` judges it;
  as a program it exits with 0 for nothing broken, 1 for something broken, 2 when something could not be looked at;
  parts of one thing cover each other: `check cart with=horse,wheel`, and are seen together with `look cart horse together=true`
- is a clip broken: `check zebra:run`, all it plays (art.cfg `[plays]`) `check zebra:*`, a file `check zebra:drafts/run.anim`: feet that slide, sink or hang over
  the ground, a loop that doesn't close, joints that jump or bend backward, a limb wrung to a thread or in another; then what is unlike the approved clips of its
  kind (`beside=lion:run` names others): stoop, stance, arms, chest, stride. Only what is new `since=HEAD`. `picture=true` shows the worst
  where it is seen. A hand that goes in by less than half isn't told: look for it. What it could not know stands there as *not known*: look at that yourself. Of more than 16 at once no limb is looked at
  for being in another, unless `through=true`
- does he move well in the game itself, where he turns, blends and has the game's speed: `check zebra:moment:chase`, `look zebra
  clip=moment:chase`, `compare zebra clip=moment:chase` (with the film of the build before). The game films the moment, and how he was drawn
  in it is a clip like any other. No such moment yet: the game has to name it, `docs/Vfx3D.md`, "Takes"
- does its rig hold in motion: `rig zebra`: every clip measured, the worst poses looked at: pinched joints, wrung skin, faces that stretch too
  far or unlike those round them, a joint that isn't opposite its twin, the largest first, with what is wrong in the weights and the step to try; what the approved ones do as
  well is no fault of the rig: it is named all the same, in full with `all=true`, for then it is the clip's, and `check zebra:run` judges that. Only your own doing `since=HEAD`, only one clip `clip=run`, one bone's weights in colours `view=weights bone=LeftArm`
- a state of it, as the game shows it: `check cart without=deck with=worn:torn_deck`, the same in `look`: a joint or prop hidden, another
  mesh's in its stead. Look at every state a player sees: what a plate covers is open only without it.
  `since=whole` tells only what that state adds to the whole mesh's faults
- as the game's camera sees it: that is what `check` goes by, where the game says its cameras; `camera=any` for every side, or
  `camera="pitch 30 distance 18 fov 46"`. px is how large a fault is on the screen
- take it back: `edit zebra undo=1`, everything not saved `edit zebra undo=all`. It names the steps it took back. A call that failed did nothing:
  `undo=1` after it says so and leaves the good one before it alone
- a setting tried, nothing written: `look zebra set=island_normals=1`, beside the last commit `compare zebra set=island_normals=1`
- a change in motion: `compare zebra clip=run` (since the last commit), `with=HEAD~3`, or two clips `with=walk`: in step, and what is different in words.
  A joint turned where no place tells it, a hand rolled about its forearm, is named with degrees and frames and shown close. *no difference one would see* names what is other all the same

- an effect, a `.vfx3d`: `look frost_burst`; beside an approved one `neighbour=ice_hit`; several, one scale: `look small medium large`
- is it stronger or weaker than before: `compare frost_burst` (since the last commit), `with=<hash>`, `with=ice_hit`, `with=approved`
- what may it be, and what is there already: `brief frost_burst`, `brief hits` (a group of the game's guide), `brief effects`
- is it as the guide and the approved version ask: `check frost_burst`, all of them `check *.vfx3d`

- does it stand out where it is, in the running game: `stands with=a.png bare=empty.png painted=a-runner.png against=a-crates.png`. The game takes
  the pictures, all of one still moment from one place: as it is, without the things, and with one thing at a time painted in a colour it
  doesn't have. The limits are the game's (`least`, `lost`, `ahead`; art.cfg `[stands]`). Without `bare` it tells only what draws the eye. A thing
  half hidden is left out when `whole=` shows all of it; a thin or patchy rival, a rim, goes under `loudest=`, for its mean hides what shouts
- which assets nobody uses: `unused`, one kind `unused wav`. Before deleting, read the line of code it names: it
  puts a name together, and whatever fits is perhaps in use. One like `$"{a}_{b}"` fits nearly everything; what no word near such a line
  speaks for is told apart as probably not in use, and is still to be looked up, or loaded or not in a run of the game

## Effects

`brief` first: how one is made, the palette, how large and how long, the approved ones in a picture, the file to start a copy from.
Write or change the `.vfx3d` itself, then `look`: no build, no import. A row is one place it is seen from, a cell a part of the game's own
picture at that moment, in milliseconds; the first row is close when it is small. Under them its size over the time. The numbers:

- **largest**: against its owner, the one it comes from; in one's own view a share of the picture. **stands**: how long it has 70 % of
  that or more. **sum**: size over time, the best single number for how strong it feels. **hides**: how long half its owner is covered.
- `check` holds it to the limits of its group in the game's guide, both ways, and to the version approved there. *Unlike* means change
  it. *Not known* means nobody has judged that yet: put it beside its neighbours; never write a limit or an approval yourself, they
  come from the user's word. *NOT SEEN*: `art.cfg` lacks its place, give `at=` or `travel=`.
- `compare` says clearly weaker or stronger from a third less or half as much again. Too weak is as wrong as too much.

`art.cfg` knows where each plays and from where it is seen. An effect that its owner names in its own `effects` plays there, turned and as
large as the mesh says, as in the game; `at=`, `up=` and `turn=` in the call go before that. For one that is in neither, or to try: `owner=zebra:idle`, `at=0,1.2,0.4` on it
(its front +Z), `up=0,0,1` where the effect's +Y goes, `seen=own,12,40/64` (its owner's eyes; 12 m; 40 m and 64 degrees down),
`ground=#7FA05A`, `tint=#FFDE70`. What is laid by a moving thing needs `travel=8,0.5`: metres a second, seconds; another way than `up`,
`travel=0,0,8,0.5` (left, up, ahead). A boost, a trail, dust: `travel=0,0,8,0.5,owner`, he goes along and the camera with him. Made with its front at -Z: `turn=180`. A camera with another lens: `seen=66/64 fov 34`. What holds goes into `[vfx <name>]`.

A file shows an effect alone. The gun in the hand, several at once, what is still drawn in code and whether it comes at the right time, only
the game shows: `look moment:goal`, `check moment:hit_*`. The game is built when something of it is newer than its build, started hidden, films
the moments it names itself and ends; a game someone plays is not touched. The answer says how old the build is. A wrong name lists the moments.

- did I keep it as it was: `look moment:goal` before the change, `compare moment:goal` after it, against the film of the build before;
  `with=<folder>` any older film (the answers name theirs). It says how much of the pictures differs, with the effects and without
- an effect moves out of the code into a file: `compare moment:goal with=goal_burst.vfx3d` while the file is made, in owners and
  milliseconds from as far; then play it in the game and `compare moment:goal`. That one decides
- its times and places are the game's (`Moment.Pictures`, `Views`); `seen=own` or `frame=200` choose among them. No such moment yet: the
  game has to name it, `docs/Vfx3D.md`, "Moments"
- `check` judges the files a moment plays and how strong all of it is; what code draws it names as not known: look at that yourself

## Naming faces

In `close`, `mark` and an edit's steps: a part, a prop, a bone, a gradient or a plane by its name (`plane:thigh` when the name is another's too), `near:x,y,z,radius` (faces with their middle in it, and always the one the place lies on), `patch:x,y,z` (all joined
in one colour to the face there: what was drawn as one plane), `tone:0.4`, `box:x,y,z,x,y,z`,
`x>0.1`, `facing:up`, `faces:12,30-41`, `side:` and `inside:` of a line drawn in a view (below); several with a space between them have to hold together. Places are the file's: metres,
up +Y. Front is +Z and its left +X, unless the game says otherwise (art.cfg `[look] front`): `front`, `left` and the views follow it,
x, y and z never do. `check` and `compare` name places in these words. In an edit also `last` (what the step before left) and
`points` (vertices by their own place: `move points y>1.9 by=0,0.02,0`).

An edit takes also what is hidden inside: read what each step says it took, and look at the picture.

    edit zebra do="extrude y>1.3 facing:up by=0.1" do="scale last by=0.7" do="colour last tone=+0.1"
    edit zebra do="move points near:0.2,1.5,0,0.05 by=0.01,0,0 soft=0.08 both=on"
    edit zebra do="cut all across=x at=0" do="mirror x>0 replace=on"          the right side from the left
    edit zebra do="weights points near:0.2,1.4,0,0.06 smooth=3"               toward their neighbours; or mirror=on, from=lion
    edit zebra do="weights lining like=coat"                                  as the coat is weighted there; to=Head, to=Head:0.7,LeftEar:0.3
    edit zebra do="join bone:LeftEar to bone:Head skin* both=on"              a piece that only sticks in or on another, made one with it
    edit zebra do="fill near:0.1,0.4,0.2,0.05"                                closes the hole these faces border

**Joining.** Something "looks stuck on": it is a piece of its own with an open edge, a ring. `join <piece> to <the other's faces>` puts the ring
on the other's edges, takes away what is under it, and says who moved, how far, and what is still open. The first one named comes, the other stays
as it is (`moves=to` the other way, `moves=both` half way); the seam is a sharp edge (`seam=soft`), its weights lie between the two (`weights=first`,
`weights=to`). Name of the other only what is meant, `bone:Head skin*` and not the hat beside it. What is further than `within` stays open: the answer
has the `add` that closes it, with `both=on` for the other side as well, if it is seen. After it look at the place in a clip, and `weights points near:... smooth=2` where it creases. Vertices that lie at one
place already: `weld`.

`both=on` where the two sides are cut otherwise: `delete`, `colour`, `shade` and `part` take the faces there that lie wholly on yours and name those
that reach past; the other steps say so and do nothing.

**A line drawn in a view.** `box:` and `x>` leave a jagged border where a plane should end on a slant. Draw it: places from one end to the other,
taken from `look ... numbers=true` or `what=`, and from where you look. `cut` puts edges along it, with its bends inside the faces; ended where it began
it cuts a piece out. After it `side:<line>@front` is what lies to the left of who walks along the line as you see it (the places the other way round:
the other side), `inside:<line>@front` what it goes round. Only what faces you is cut (`through=on`: all). A border that is there already and wavers:
`straight <faces> corners=<places>` lays it straight from place to place, on the surface.

    edit zebra do="cut bone:Head line=0,1.9,0.1:0.05,1.86,0.12:0.1,1.9,0.08 view=front both=on" do="plane last side:0,1.9,0.1:0.05,1.86,0.12:0.1,1.9,0.08@front to=brow"
    edit zebra do="straight plane:brow corners=0,1.9,0.1:0.1,1.9,0.08 view=front"

**Several meshes by the same steps:** `edit zebra,lion do=...` or `edit zebra_* do=...`, all or none.

**Making faces.** `add` with the corners in order round the face, from `look ... numbers=true`: it faces as its neighbours do, whichever way round
you wrote it, and `both=on` makes the other side's. Four corners not in one plane are cut by a diagonal, and the answer says which: near
another layer choose it (`diagonal=2-4`) or the two cross. Where no neighbour has an open edge the answer says "facing as told": then the corners run
against the clock seen from its front. A sheet seen from both sides needs a thickness, never the same faces turned round at the same place: `thicken`
gives it a back with walls where it ends (a reverse that lies there already goes), `last` is then the back and the walls. `fill` closes holes; read
which it left open and why.

    edit zebra do="add v12 v14 0.1,0.4,0.2 both=on"
    edit zebra do="thicken cape by=0.008 gradient=lining tone=0.3"

**Planes.** A form of few faces reads as planes, one tone each; with `island_normals` each is lit as one. Say which faces are one plane, never which
edges are sharp: `plane` names them, makes the border sharp, clears what is marked inside and gives them one colour. `look zebra planes=true`
lists what is in none yet by its patches of one colour, each as the words a step takes, and shows the planes: move faces from one to the
other by naming them again. After steps that cut or move a border: `plane all`. The list is cut short on a large mesh: `all=true`.
`plane <faces> like=<mesh>` takes the planes of another mesh where it has the same faces (hands that two figures share), also moved or turned as a
whole, and says which faces found no like; a mesh without names gives those between its sharp lines, named by bone and number.

    edit zebra do="plane bone:LeftUpLeg x>0.1 to=thigh_side tone=0.55 both=on" do="plane bone:LeftUpLeg facing:front to=thigh_front tone=0.7 both=on"

A paint that wavers inside its planes: `colour all tone=mean except=eyes,bone:Jaw` gives every plane, and where none is named every island of light,
its own mean tone, each colour of the palette for itself. `except=` leaves parts out (names with commas between); the answer names faces that were far
from the rest, a painted mark perhaps.

Weights changed are shown before and after in the pose where it is seen most, in the colours of `rig`: grey is well, yellow at the limit, red
at twice it. More yellow after than before: `undo=1`. A smoothing takes one place's fault to the next: `rig zebra since=file` after it.

A `.mesh` made or changed by a script of your own is as good: write the file, then `look` and `check` it. It need not lie in the game's
folders: `look D:/try/zebra.mesh` finds the parent, props and clips it names in the game when they are not beside it, and says so;
`compare D:/try/zebra.mesh with=zebra` holds it against the game's. `parent=horse`: for this call on another one's bones and clips.

## Clips

`clips` finds one, `clip` makes the mesh's own of it, and changes those there are. The steps go in one call, all or none; the answer is the
motion sheet before and after with what was newly broken. A draft like an edit's: `look zebra clip=cheer` and `compare` show it, `save zebra`
writes it and lists a new one in the mesh, `undo=1` takes a call back.

    clip zebra:cheer from=life/jump.fbx do="cut 0.4s..2.1s; loop"
    clip zebra:run_cheer from=run do="layer cheer from=Spine1"             the run's legs, the other one's back, head and arms
    clip zebra:throw do="split raise=start..release follow=release..end"   by markers, seconds or frames
    clip zebra:throw do="length release=0.25s end=0.6s"                    a marker to its time, the rest goes smoothly along
    clip zebra:rise do="join idle over=0.2s"
    clip zebra:throw do="marker release=1.6s contact=40; plant"
    clip zebra:throw do="smooth; untwist arm_r"                            where it trembles most; the wrung wrist's roll on the whole arm
    clip zebra:* from=lion                                                 every clip of another mesh; zebra:walk,run some of them
    clip zebra:*                                                           which of them loop, and which would and do not say so (do="loop on")

- `loop` looks for the end that is most like the start and spreads what is left over the last part. *closed: ... was 40 cm off* is too much to
  hide: take the `cut` it names, or another start. `in_place` first when it travels
- `layer` over a loop takes as many rounds of both as fit. A hard line at the waist: grade it, `from=Spine:0.3,Spine1:0.6,Spine2`
- `plant`: a foot that stands stays there, one in the ground comes out of it, the leg bends for it. After `join`, `layer from=Hips` or a closed loop
  when *slides* is among what was newly broken. In a `join` a foot that stands elsewhere afterwards steps there by itself
- another skeleton's clip sits wrong: `source=true` shows its own skeleton above this mesh and says how far off the bones are. `fit="align=build"`
  leaves back, neck, hands and feet the posture they rest in here, `fit="feet=fk"` lets the legs turn as they do there; `keep=` and `aim=` name single bones
- a clip that plays once, laid over a loop, makes the whole play once; `loop` after it makes it go round
- a shorter or faster clip has the same keys; `mirror` changes the markers' names as well; `travel` and `in_place` turn into each other
- keys the user set on the clip in the editor stay and move along with what is under them, also when they set another one before you save;
  the answer says which had to go
- *newly broken* is what `check` finds in it and not in the one before. *nothing broken* is not *it looks good*: see the sheet, above all the moments called `closing` and `joined`

## Reading a motion sheet

The pictures are the moments that matter, named by the clip's own frames. The dots over the first and the last are the way of hands, feet,
hips and head, a dot a frame: close together is slow. `= ...` at the end of a row is the neighbour. Below, a bar while a foot stands, red
where it slides; what stands also stays on the lines of the floor. The numbers are the whole clip's, the neighbour's in brackets.

No number is wrong by itself. Say first how he holds himself, back, chest, head, arms, legs, from the front row and from the side row,
without a verdict: "back rounded, head pushed ahead". Then put it beside the user's words and the neighbour. Whether that is a menace or
an old man is a matter of taste: asked for a verdict at once, one finds a reason why it fits. A clip can be clean here and slide in the
game: blends, turning and speed are not in it, but in a take of it (`zebra:moment:chase`). `check` can't say whether it is good, only that nothing is broken and what is unlike.

Four things nobody measures, so look for them:

- a blow or a throw: the hips turn before the hand gets there, not with it or after it;
- after a blow: the body goes on with it for a moment, and doesn't stop dead where it hit;
- a raised arm: from the front the shoulder isn't hidden behind the head;
- a raised arm: the elbow isn't locked straight.

## Before you show it to the user

1. `check` it: what is broken in any style, and what is unlike the approved ones of its kind. A place it names goes into `look` as it
   is: `close=near:...`. Unlike is no fault, but know why. What was there before and is accepted: leave it.
2. Look at the picture yourself, whole and close, from the side and from below as well as from the front (`shots` has them on one sheet). What was sent back in this
   work before was seldom broken; it was seen from the front only, at rest, and not beside its neighbours.
3. `look` it beside two or three that are approved.
4. In a clip or two, when it has bones: necks, shoulders and hips open there and not at rest. `rig` finds the poses; look at its furthest
   ones yourself. A clip of its own: `check zebra:run`, which finds an arm in the ribs as well, then `look` beside its neighbour.
5. `compare` it with the version the user last saw. If they liked something there, it must still be so.
