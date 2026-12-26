## character: one from nothing to the game, beside its drawing

`zebra` is an approved one to begin from, `okapi` the new one. All of it is a draft until `save`, and `edit okapi undo=1` takes a call back. No script
reads or writes a `.mesh`: many steps go into one call, corners and planes into a file; what no step does, tell whoever keeps the tool, with the call
you wished for. A step's words: `guide tube`, any step by its name.

1. `brief animals`: the rules, the approved ones, how tall. The game says once in art.cfg `[needs]` what it looks for in a new one (`guide new`).
2. `look sheet=concept.png tall=1.85`, then `close=Head`: the drawing under a grid in metres, its corners and colours in numbers. Write the `[sheet]` it
   gives into art.cfg (`guide drawing`).
3. `new okapi from=zebra without=bone:Head,mane`: skeleton, clips, hands and feet are there. Do the approved ones hold their face as a prop (`look zebra`
   names it), the skull, hair and hat go on the body and only the face into a mesh of its own, made first: `new okapi_calm from=zebra_calm`, then
   `new okapi from=zebra without=bone:Head,mane hold=face:okapi_calm` (`guide faces`).
4. Make it. One call for a whole head or garment, sixty corners as well as six:

| I want | step |
|---|---|
| a head, a cap, a shoe, a jersey: a form of planes | `corners new on=Head both=on brow=0.05,1.8,0.1 ..` and `planes both=on part=head cheek=brow,jaw,nose:skin/0.6 ..`; more than thirty in a file: `corners head.form`, `planes head.form` (`guide form`) |
| a sleeve, a leg, a lock, a horn | `tube along=LeftArm,LeftForeArm rows=0.14,0.11,0.09 to=sleeve gradient=cloth both=on` |
| a strap, a sash flat on the body | `band along=x,y,z:x,y,z.. wide=0.034 over=not:part:pack to=strap gradient=cloth both=on` |
| a garment off the skin | `cloth bone:Spine off=0.015 edge=0.008 to=vest gradient=cloth`: it ends where the faces it is laid on end, so lay its hem first, `cut bone:Spine across=y at=1.05`, `straight`; a sheet gets a back: `thicken cape by=0.008`, a sleeve's end or a mask only its rim: `rim=0.03` |
| two pieces one: head and neck, ear and head | `bridge part:head to bone:Neck`, `join part:ear to bone:Head`, `weld all` |
| a hole closed | `fill near:0.1,0.4,0.2,0.05`; one face: `add v12 v14 0.1,0.4,0.2` |
| a limb thicker, longer | `scale ring:LeftUpLeg@0.2,0.5 by=1.1 soft=0.15 both=on`, `move ring:LeftLeg@1 by=0,0,0.01 soft=0.1` |
| something that swings | `bone Lock.L on=Head at=0.08,1.84,-0.1 to=0.09,1.6,-0.17 both=on`, then `weights plane:lock x>0 fade=Head,Lock.L over=0.1 both=on`, then how: `swing bone Lock.L rate=1.6 damp=0.4 most=60 both=on`, and what it stays out of: `swing body chest on=Spine1 to=0,0.2,0 radius=0.14`, `swing bone Lock.L past=+chest both=on` |
| the other side | `both=on` on the step itself, or `mirror x>0 replace=on` |
| the six moods | the calm one first, `new okapi_glad,okapi_sad from=okapi_calm`; what all have: `edit okapi_calm also=okapi_*` |

5. `look okapi sheet=concept.png`, whole and `close=Head`: what is unlike, the largest first, with the step for it. Take the one `corners ..` step it
   gives, look again, twice at most. Colours: `look okapi sheet=concept.png colours=true`, then `edit okapi do="colour all sheet=concept.png"`.
6. Weights: `weights part:vest from=zebra like=jacket` first, for each new part, as those faces of the approved one hang (`guide deform`); *A GUESS* in the answer
   names what to look at bent. `weights lining like=vest` for what lies under it. More rows where it bends with
   `cut`. Then `rig okapi`, before any detail, and after every change of weights: it names the place and the step. A shoulder or a hip as a whole:
   `weights points near:0.2,1.4,0,0.14 smooth=40 both=on`, not sixty points by hand. Better or worse in one number, beside the approved ones:
   `rig okapi clip=run,jump since=file`. When it falls to nothing, look whether the cloth still goes with the limb.
7. `look okapi bend=Lock:30` for each bone that swings; `check okapi why=true` says where it goes through a limb in the clips.
8. `check okapi` and each face; `check okapi:*`, every clip it plays.
9. Quads, when form and weights are done: `edit okapi do="quads all"`, each face too. It is what whoever edits by hand selects rows in. Where fewer rows are wanted, in an island with far more than
   its form needs: `edit okapi do="thin plane:vest_back"`, island by island, or the whole body by `thin all keep=joints`. `look okapi edges=true` shows both, and `check` and `rig` once more.
10. Look, all of it: `look okapi zebra`, `look okapi shots=card`, `look okapi leaks=true` (each plane one tone?), `look okapi each=face`, and in poses, all in one call:
   `look okapi shots="front; below; poses:6 left34; poses:15 front"`. Poses judge a mesh: start no game for it. `guide show` before anybody else sees it.
11. `save okapi`, once `import`, then `ready okapi`: every check in one list.

## clean: a mesh that is there: planes, borders, joints, holes

Nothing the user accepted may change: every step is held against the last commit. The user edits the same mesh in the editor, and both are kept. No
script reads or writes a `.mesh`: many steps go into one call; what no step does, tell whoever keeps the tool, with the call you wished for.
A step's words: `guide plane`, any step by its name.

1. `brief zebra`. Then the numbers at the start, written down: `check zebra`, `rig zebra`, `check zebra:*`, `look zebra shots=card`, each face too.
2. What it is made of: `look zebra planes=true all=true`, its planes and by patches of colour what is in none yet; `look zebra islands=true all=true`, all that
   is lit as one: number, faces, colour, area, place, the way it faces, its twin; with `close=LeftFoot` only those there. Both give words a step takes as they stand.
3. Mend, planes first, joints last:

| I want | step |
|---|---|
| planes named, one tone each | `plane patch:0.05,1.3,0.1 facing:front to=chest tone=0.5 both=on`, and `island:0.05,1.3,0.1` for what is lit as one; a table of them in a file, a step a line: `edit zebra do=zebra.steps`; the rest at once: `plane all by=island tone=mean`; the same hands or shoes as another's: `plane bone:LeftHand like=lion` |
| a rim or a doubled sheet that *cancels out* in the light | `plane all by=direction to=rim` |
| a paint that wavers | `colour all tone=mean except=eyes`; another colour as bright: `colour part:cap gradient=cloth tone=match` |
| a border that wavers | `straight plane:brow corners=0,1.9,0.1:0.1,1.9,0.08 view=front` |
| a border in stairs, with a tooth, with a point off its line | `check zebra` names it with the step: `plane faces:12,31 to=chest`, `straight border=chest/flank corners=..` |
| a border round a limb, off its joint | `border sleeve_*/sleeve_low_* to=LeftForeArm both=on` |
| a border where there is no edge | `cut bone:Head line=0,1.9,0.1:0.05,1.86,0.12 view=front`, then `plane last side:0,1.9,0.1:0.05,1.86,0.12@front to=brow` |
| borders sharp again after a cut or a move | `plane all` |
| a plane not one even tone | `look zebra leaks=true` shows it, `check zebra` gives the step |
| the other side alike | `both=on` on the step; made anew: `mirror x>0 replace=on`, a piece: `mirror plane:shoe* x>0 replace=on`; weights only: `weights x<0 mirror=on` |
| a hole that shows only in motion | `weld all` first, `weights=mean` where it says the weights differ: two vertices at one place part there; then `check` again |
| holes, faces turned round | what `check` names: `weld all` first, then `fill near:0.1,0.4,0.2,0.05`, `flip faces:12` |
| a sheet seen from both sides | `thicken cape by=0.008` |
| a part that looks stuck on | `join part:ear to bone:Head both=on`; vertices at one place: `weld all`; an edge that is to lie under another piece: `tuck part:neck behind part:collar` |
| a sleeve, leg, skirt longer, wider | `hem plane:sleeve_* longer=10 wider=2 both=on` (cm), hem, lining and weights with it |
| a border or a hem in teeth where it bends | `weights points near:0.2,1.2,0,0.12 even=on both=on` |
| a joint pinched or wrung | the step `rig` names; a hinge by its rows: `weights joint=LeftForeArm rows=.07,.25,.5,.75,.93 both=on`; the whole joint: `weights points near:0.2,1.4,0,0.14 smooth=40 both=on`; as an approved one: `weights bone:LeftArm from=lion`; a lining as its cloth: `weights lining like=coat`; more rows: `cut bone:LeftForeArm across=x at=0.5` |
| a corner moved, softly | `move corner:brow by=0,0.004,0 both=on`, `move points near:0.2,1.5,0,0.05 by=0.01,0,0 soft=0.08` |
| the same on six faces | `edit zebra_calm also=zebra_*`; on meshes that are not made out of each other `edit zebra,lion` |

4. After each call read what it says it took and what is *newly broken*. `edit zebra undo=1` when it is worse; to try without writing: `look zebra set=island_normals=1`.
5. After every change of weights `rig zebra clip=run,jump since=file`, better or worse in one number; worse: `undo=1` and another reach or `smooth=`; several at once: `try=` (`guide weights`). Of a joint with layers
   on it name one, `weights points part:coat near:0.2,1.4,0,0.14 smooth=20`, then `weights lining like=coat`. No number tells of a crack between two layers or of a
   cloth that left its limb: `look zebra clip=poses frame=15 close=LeftArm`, a place of it `shots="poses:15 back close=near:0.2,1.4,0,0.1"`. At the end `rig zebra since=HEAD`.
6. `check zebra since=HEAD`, `compare zebra`: nothing is other than what you meant. `compare zebra clip=run` for weights. Then `check zebra:*` once more.
7. Quads, when the rest is done: `edit zebra do="quads all"`, each face too. It is what whoever edits by hand selects rows in. Where fewer rows are wanted, in an island with far more than its form
   needs: `edit zebra do="thin plane:shin"`, island by island, or the whole body by `thin all keep=joints`. `look zebra edges=true` shows both; then 6 once more.
8. Look: `look zebra lion`, `look zebra shots=card`, `look zebra each=face`, and in poses, all in one call, the places `rig` named close and in that very frame:
   `look zebra shots="run:12 back close=LeftArm; jump:8 front"`. Poses judge a mesh: start no game for it. `guide show` before anybody else sees it.
9. `save zebra`, once `import`, then `ready zebra`: every check in one list.

## clip: a motion, found, made or mended

A clip's steps go in one call, all or none; a draft until `save`, `clip zebra:cheer undo=1` takes a call back. No script writes an `.anim`.

1. Is it there already: `clips catch high on=zebra`. Show the sheet, the user says which; look at one whole before you take it: `look zebra clip=life/jump.fbx`.
2. Make it, `clip zebra:cheer from=life/jump.fbx do="cut 0.4s..2.1s; loop"`, or from the mesh's own: `clip zebra:cheer from=idle`, `from=rest`. Then, in this order:

| I want | step |
|---|---|
| a stretch of it, faster, turned round | `cut 0.4s..2.1s`, `length 0.6s`, `length release=0.25s end=0.6s`, `mirror` |
| it to go round | `loop`; where it travels `in_place` first |
| the run's legs with another's arms | `layer cheer from=Spine:0.3,Spine1:0.6,Spine2` |
| one after the other | `join idle over=0.2s` |
| a hand there, a head turned, a gesture | `pose at 0.4s \| hand_r to Head -0.3 0.1 0.15, palm ahead, elbow out \| at 1.2s hold \| at 1.6s off`: palm, fingers and elbow stand in the hand's own part; look at the hand from close and move it by centimetres (`guide poses`) |
| both hands on what one holds | `pose at 0.5s \| hand_l on staff \| at 2s off` |
| feet that slide or sink | `plant` |
| a body that stands off its spot, or goes where the game moves it | `in_place` |
| a joint that trembles, an arm wrung, a knee aside | `smooth`, `untwist arm_r`, `hinge` |
| an arm no person has | `natural arm_r 14..22` (`guide people`) |
| life: nothing arrives at once, nothing stops dead | `follow`, `settle arm_r`, `windup leg_r contact`, `sharpen contact`, `uneven`, two or three of them (`guide lively`) |
| weight | `weight` |
| moments the game asks for | `marker release=1.6s contact=40` |

3. `check zebra:cheer`: feet, seam, pops, joints too far, limbs in another, and what is dull, each with its frames and the step. A mesh made just now is
   saved first, its face too: limbs in another are looked for in the file.
4. `look zebra clip=cheer neighbour=lion:cheer`; first say how he holds himself, then judge (`guide motion`). How it is timed:
   `look zebra clip=cheer film=true`, whether a blow goes through the body from the hips to the hand: `look zebra clip=cheer curves=true`. A changed one: `compare zebra clip=cheer`.
5. Does the skin hold in it: `rig zebra clip=cheer`. Where the game's code shares an arm's turn between its joints, art.cfg `[turns]` says so once; without it arms
   look wrung here that are whole in the game (`guide motion`).
6. Say in art.cfg what the clip can't, under [motion zebra:cheer]: what plays before and after it (from, to), its length, where a hand has to be (touch), and a take of it
   once the game plays it. `guide ready` has the lines.
7. `save zebra`, once `import`. In the running game, where he turns and blends: `check zebra:moment:chase`, `look zebra clip=moment:chase`.
8. Mend the open rows, worst first, each with the step it names, then run it again; what is meant gets a reason, the looks go to somebody who didn't make it.
   At the end `ready zebra:cheer`, of one that many play `ready *:cheer`: every check in one list.
