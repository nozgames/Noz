# art: this game's meshes and effects, seen, checked and changed without an editor

It draws a `.mesh` or a `.vfx3d` as the game does, from the file as it is now. Nothing has to be built or imported to see a change. Names are asset
names or files; `name@HEAD~3` is the mesh as git has it there, `name@file` as it is on disk. The user may work on the same mesh in the
editor at any time: nothing of theirs is lost.

## Job: the way of a job

1. `brief zebra`, or `brief animals` for something new: the rules, the approved neighbours, their sizes and colours. Before anything else.
   What it had to cut off it names with the call that reads on, `brief read=docs/art.md:151..320`.
2. `edit zebra do=...`: several steps in one call; it answers with what changed, what that broke (`check=true`: also in the clips that bend it most, and what it mended), and a picture before and after.
3. `look zebra lion giraffe`: beside its approved neighbours, at one scale. Then close, from below and in a clip.
4. `check zebra changed=true` after each edit: what it broke, in seconds; its first line says what it did not look at. At the end `check zebra since=HEAD`, whole. Then `save zebra`, several `save zebra_*`: one without a draft is passed over.
5. `import` once, when all of the work is done: only then the game has it.

One call does several: `look zebra,zebra_b shots="front; run:4 left"` a row a version and a picture a shot, `edit` many steps, `edit zebra do=".." try="smooth=4|7|15"` a row a value with nothing written.
`list` says which meshes there are, and what is not saved, imported or committed yet. What the game says once and for all stands in its art.cfg:
`config` shows and writes it. `edit`, `new` and `clip` take `then=`: a look and a check in the same answer. A picture once more, or a part of it:
`look 0066 close=200,100,400,300`, by its number or its file. What is that there: `look 0066 at=420,310`, pixels of the picture: the face, its plane and bones, the place at rest, what lies behind.

`brief`, `look`, `poses`, `check`, `rig`, `compare`, `ready` and `edit try=` may be sent several at a time: they are worked out side by side, and the first three wait for none of the others. `guide` and `save` pass whatever only reads: send them with a long `ready`. Each shows what every call sent before it did: an edit waits for those before it.

## Look: which picture answers which question

- what does it look like: `look zebra`: four sides and, with bones, the face
- one place of it: `look zebra close=Head`, `close=jacket`, `close=near:0,1.7,0.1,0.1`
- where its joints lie, in numbers: `poses zebra`, fingers with `joints=LeftHand*`; without what is in the way: `look zebra without=part:cape,LeftHand`
- in motion: `poses:15` is a frame of the test poses, which every mesh with bones has, `poses:arms_up back34` one by its name; `shots=elbows`, `arms`, `knees`, `trunk` those one looks at after a change there, also among others: `shots="front34; elbows; arms"`. `run`, `jump` stand for clips yours has: `list zebra`
- what colours there are: `list colours`, or `list colours:*leather*`
- several places at once, each close by itself: `look zebra shots="front; right; front34 close=Head; left close=near:0.2,0.4,0,0.1"`; moments
  of several clips the same way, `clip=run:4@left,throw:14@left`, or in `shots` with a place: `run:4,9 left close=LeftHand`, a take of the game out of
  a film's folder `moment:chase@films/a:30 front close=LeftHand`,
  a place `run:4 back close=near:0.2,1.4,0,0.1`, a bone turned `bend=LeftArm:90:up front close=LeftArm`. One sheet and one
  call: ask for all you want to see. In `compare` the version before stands above it. `front 12m` is as small as the game shows it from there.
  What this game looks at each time has one word, `look zebra shots=card`: art.cfg's `[shots card]`
- in another team's colours: `look zebra dress=own,blue`, by art.cfg's `[dress blue]`; with `shots` too
- a new one from a drawing, before there is a mesh: `look sheet=concept.png`: the sheet's front, side and back under a grid in the mesh's own metres,
  its outlines as corners and its patches of colour with their corners and the palette's nearest gradient and tone, in numbers to write down.
  `close=1.45..1.85` a band of heights, `close=near:0.04,1.7,0.1,0.06` a place: brows, eyes and mouth. See `guide drawing`
- is it like its concept: `look zebra sheet=concept.png`: the mesh over the sheet's own front, side and back at one scale, blue its outline,
  magenta the sheet's, and a list, the largest first: *left thigh, outer side, 0.61 m up: 2.3 cm too thin*, the first three with the
  `edit` that would put them right. `close=Head` for one part, larger, from 2 mm on: brows, eyes, mouth and the borders of colours too. Put the
  first right, look again: the rest is measured anew. What it says of the sheet itself (a view drawn larger, an arm held otherwise) is not the mesh's to
  follow. Too far apart to be compared, it says of each view whether size, place or build differs, with the line for `art.cfg` or both widths at several heights. *A GUESS*: write the lines it gives into `art.cfg`, once a game. The last line says what it doesn't compare: look at that yourself
- has it the concept's colours: add `colours=true`: which gradient and tone each named plane has on the sheet, the painter's light taken out, each with
  the `edit` for it. A proposal: a plane with a shadow painted into it comes out too dark
- how a bone's share falls: `look zebra weights=LeftArm close=LeftArm`: grey none, blue a little, green half, red all, the key in the picture; `weights=LeftArm,LeftShoulder,Spine2` each a colour of its own; at rest, `clip=`, `bend=` or `shots=`
- does a new part swing well: `look zebra bend=LeftEar:30` (`look zebra zebra@HEAD bend=` beside the one before): at rest, then the bone's end 30 degrees ahead, back, left and right;
  `bend=LeftArm:45,90,120,160 along=LeftShoulder` one joint farther and farther in one picture, the bone above it turned as the clips turn it when the arm is there (it says where none goes): a fault at 160 is seen before the weights for 90 are made;
  `bend=LeftEar:30:back` one way, `bend=LeftUpLeg:40:ahead,LeftLeg:60:back` a pose, `close=LeftEar` its root
- the faces it can make, or whatever else takes a prop's place: `look zebra each=face`, `each=face:zebra_*`, `each=hand:sword,axe`: all on one sheet,
  from ahead and from three quarters, and below as small as from afar. Faces are told from each other by brows and mouth there, or not at all
- does it belong with the others: `look zebra lion giraffe`: one scale, one ground
- its tones: every answer ends with `light: ...`, whose light it stands in. *As the game lights it*: what you see is what the game shows,
  the back dark when the sun is ahead. *No tone can be judged*: the game names no level; add `light=<level>`, and never set a colour by
  such a picture. Another place: `light=harbour`, `light=@spawn_3`, `light=harbour@4,0,-7`; a character has to be readable in the darkest too
- the form without its colours: add `clay=true`; `light=plain` lights every side alike
- a new one: `new okapi from=zebra without=head`, then `edit`: `guide new`
- what is there: `look zebra what=0.2,1.1,0`: the face at that spot, its number, corners, colour and weights, and what the place is called
  (`left ear, lower back`: say it so to the user). The numbers round it, on the picture and as a list, for steps that join or add:
  `look zebra close=near:0.2,1.1,0,0.06 numbers=true`, from where most is seen; yellow is a face, blue an open edge, whose vertices are listed in order.
  Vertices that are in no face are blue, where `close=near:` names their place. Look before an `add`, a `weld` or a `join`, not after it. Most steps renumber: look again then
- its named planes, each in a colour with its name: add `planes=true`
- whether each plane is one even tone: add `leaks=true` (*Planes*)
- its faces' edges, the triangles tinted, with the number of quads and the longest rows: add `edges=true`
- a setting tried, nothing written: `look zebra set=island_normals=1`, beside the last commit `compare zebra set=island_normals=1`

A `.mesh` out of a generator, or somebody's draft: `look` and `check` read any file. It need not lie in the game's
folders: `look D:/try/zebra.mesh` finds the parent, props and clips it names in the game when they are not beside it, and says so;
`compare D:/try/zebra.mesh with=zebra` holds it against the game's. `parent=horse`: for this call on another one's bones and clips.

## Check: what is broken, what changed, does the rig hold, take it back

- what did I, or somebody else, change: `compare zebra` (since the last commit), `compare zebra with=HEAD~3`, `with=<hash>`,
  two states of then `compare zebra@HEAD~1 with=HEAD~3` (a clip and an effect too),
  `with=other_mesh`, `with=file` (your draft against what is saved). Made anew by a generator (*made anew*): its faces are paired by
  their corners, a millimetre is the same; what is left over is told with bone, colour, tone and place
- is anything broken: `check zebra`, with pictures `picture=true`, only your own doing `since=HEAD`, all of a kind `check horse_*`;
  while you work `check zebra changed=true`: what the edits since the last whole check broke and mended, in the three clips that bend it most, joints too. A whole one first, one at the end;
  *NOT LOOKED AT*: clips that can't be read, and why;
  of its clips it looks at the eight poses that show most, after an edit still in those of the file, and in what shows more now (`poses=20`, `clip=run`); it names the clips left out, `ready` asks all.
  *what lies under comes through*, with how long and wide the slit is: skin or a shirt that stands out through what is worn over it, or beside a strap sunk in, looked for in every other
  frame of every clip, in the test poses and at rest (of one colour too). Its step, tried: the lower one gets the weights of what
  covers it (`weights <faces> like=<the cloth's>`), at rest it goes further in (`tuck points <faces> behind <the cloth's>`).
  *an inner layer comes through*: a lining or what lies under a cloth stands out in that pose; move it in or give both the same `weights`.
  The first line is the verdict on all below it: *nothing broken*, or what is (*a strap ends in the air*, numbered as holes are). What a call leaves out it counts there (*held back*, *NOT LOOKED AT*, *so before*), with the call that shows it;
  *the border a/b goes in stairs* (down one column of faces, a face aside, on in the next), *has a tooth*, or *a point of it lies off the line of its neighbours*: the step below
  it gives the few faces to the other plane that make one column run through, or lays the point straight.
  With `since=` the planes your change turned off their light or further off, and islands that became one across 15 degrees and more, come first and are a fault of it (slivers or a ragged ring taken away on purpose are none);
  why the largest are there, with a step tried on a copy: `why=true`. *but then there is, newly*: it breaks that. One undone isn't offered again;
  exit code 0: nothing broken, 1: something is or *a gap of a few pixels* (under 12) is to be looked at, as in `ready`, 2: not all could be looked at;
  parts of one thing cover each other: `check cart with=horse,wheel`, and are seen together with `look cart horse together=true`
- a head that is a mesh of its own: `check okapi_*` puts each on the body that holds it (or its calm one): where that covers its open neck is no fault,
  and it is held against the heads the approved bodies wear, not against bodies. On another: `on=zebra`. Only at rest
- a new body made out of another: `check okapi since=zebra` tells only what the zebra hasn't (two that have nothing in common: each by itself); against a copy of before, wherever it lies, `check zebra since=D:/x/before.mesh`, `rig` the same; its clips too, `check okapi:* since=zebra`.
  Both in the same poses, those of today's clips; what a clip's own change does: `compare`, `check zebra:run`. Certain poses alone: `check zebra poses="landing:0; run:4,9"`, `rig` too
- what a new one still lacks for the game: `check okapi` says it, where the game names what it needs (art.cfg `[needs ...]`)
- does its rig hold in motion: `rig zebra` (several `rig zebra_*`, in some clips `rig zebra:run_*`): first what is wrong in the weights whatever the pose (corners that hang on a bone of the other side), then,
  in the worst poses of every clip: pinched joints, and skin stretched, squashed or wrung so that one sees it: streaks, or folds
  where another colour begins (cloth of one colour that stretches smoothly shows nothing: `all=true` tells it), a joint that isn't opposite its twin, the largest first, with the step to try; what the approved ones do as
  well is the clip's (in full with `all=true`), and `check zebra:run` judges that. Only your own doing `since=HEAD`, only one clip `clip=run`, one bone's weights in colours `view=weights bone=LeftArm`;
  how far an arm and its collar bone reach into chest, blade, top and flank, every 2 cm from the joint, beside the last commit: `rig zebra drag=LeftArm since=HEAD` (or `beside=lion`).
  Beside its clips it is bent into test poses, elbows and knees to the end, arms up and across, trunk and head turned: what only they show is said so
  The first line ends with two sums, before your change too: cm2 past the limits, and *as one sees it*, which to go by: a changed outline, a joint that caves in count whole,
  drawn-out shades a quarter, what is covered nothing (*hardly seen*, a line at the end). `rig zebra since=file` after a step, `undo=1` when it has grown. Cracks between layers it doesn't know
- does each joint keep its form: the same `rig`, line *caves in*: how much of its thickness a joint keeps in the test poses (a loose sleeve isn't the arm), against its own rest and, where
  approved ones are named, against theirs. **A low number of places and cm2 is no proof of good weights**: smoothed far too much they stretch the skin nowhere, and the
  shoulder falls in. Smooth a few times at a place, never a whole body often; `edit` says when a joint loses a tenth
- has each limb a corner, and does the trunk stay: the same `rig`, lines *bends like a hose* and *draws the trunk along*. An elbow at 90 degrees is an upper arm, a corner
  and a forearm; where the two bones share too long a piece of a sleeve it is one arc, and keeps its thickness doing it. A flank or a belly that hangs on the arm swells out when it is
  raised. Each limb is turned by itself for it; the line names the step and the picture
- does the shoulder go along: the same `rig`, line *carries .. of the skin*, to be looked at. When an arm goes up the collar bone lifts chest, blade and top, and the arm carries only its end:
  about half at 8 cm from the arm's joint, a third at 14, nothing from 18 on. Where it carries nothing the arm looks set in like a doll's.
  Not by giving the arm more of the chest: that draws it along
- what is the same for every game: the rules, the poses of a person's skeleton and the list of `ready`. What a game gives: its clips, `[plays]`, `[needs]`, `[mass]`,
  `[motion]`, `[moments]`, rows of its own, and for a skeleton that is no person's its test poses, feet and limits, once (`poses horse` says what is missing and
  drafts them, art.cfg `[skeleton horse*]`; until then one without clips is bent to its limits alone), or `stiff = on` there, where bones carry stiff parts and no skin bends (`rig` names faces that hang on two all the same). What is kept a mesh: the reasons and looks in its `.ready`
- a state of it, as the game shows it: `check cart without=deck with=worn:torn_deck`, the same in `look`: a joint or prop hidden, another
  mesh's in its stead. Look at every state a player sees: what a plate covers is open only without it.
  `since=whole` tells only what that state adds to the whole mesh's faults
- as the game's camera sees it: that is what `check` goes by, where the game says its cameras; `camera=any` for every side, or
  `camera="pitch 30 distance 18 fov 46"`. px is how large a fault is on the screen
- take it back: `edit zebra undo=1`, everything not saved `edit zebra undo=all`. It names the steps; right after a
  refused call `undo=1` only says so, once more takes back the one before

## Motion: is a clip there, is it good, how a motion sheet is read

- does it move well: `look zebra clip=run neighbour=lion:run`: always from ahead and from the side, beside an approved clip of its kind
- one frame of it: `look zebra clip=run frame=12 close=LeftHand`, from all four sides unless `view=` says which; two clips: `clip=walk,run`
- how it is timed: `look zebra clip=run,lion:run film=true`, `compare zebra clip=cheer with=HEAD film=true`, two blows in step with words over them `look zebra clip=chop,chop2 film=true meet=contact captions="as it was;hips lead"`: a sheet with a dot on the paths of hands,
  hips and head for every thirtieth of a second, wide apart is fast, close together slow: a move that starts and ends softly has its dots
  closing up at both ends, one that stops dead has not; and a page for a person that plays both side by side, at full speed and slow, in any browser, with an .mp4 of the same beside it.
  A long one shows its fastest second and a half, `frame=20,65` another stretch. `clip=moment:flip` films a take of the game
- does a blow or a throw go through the body, angles and speeds over the frames, `look zebra clip=chop curves=true`; skin and clothes in the way, `as=figure`: `guide curves`
- which clip is there for a motion: `clips catch high on=zebra`: of this PC's clip library and the game's own the best dozen on one sheet, each
  with its measures. Measures can be asked for: `clips run loop speed>4`, `clips turn>70`, `clips getting up`. The user says which is right:
  show the sheet, and look at one whole before you take it
- would that clip suit it: `look zebra clip=lion:run`, `clip=run/sprint.fbx` (the library's, as `clips` names it), `clip=drafts/run.anim`, `clip=D:/clips/run.fbx`: put onto it, nothing is written
- make it, or change one: `clip zebra:cheer from=life/jump.fbx do="cut 0.4s..2.1s; loop"`: `guide clips`
- is a clip broken: `check zebra:run`, all it plays (art.cfg `[plays]`) `check zebra:*`, a file `check zebra:drafts/run.anim`, takes `check zebra:moment:hit_*@films/a`, all of them in one call: feet that slide, sink or hang over
  the ground, a body off the spot the game puts it on (hips and the middle between the feet, at the start, the farthest and the end; meant to go:
  art.cfg `[motion zebra:dodge] spot = travels`), a loop that doesn't close, joints that jump or are folded further than any body folds them (a knee the wrong way, a hand back on its forearm, a
  whole turn of the head in one joint: which way, how far, the limit, when), a limb wrung to a thread or in another; then what is unlike the approved clips of its
  kind (`beside=lion:run` names others): stoop, stance, arms, chest, stride. Only what is new `since=HEAD`. `picture=true` shows the worst
  where it is seen. A hand that goes in by less than half isn't told: look for it. What it could not know stands there as *not known*: look at that yourself. Of more than 16 at once no limb is looked at
  for being in another, unless `through=true`. *Strained* is advice: past what is usual, or a limb only rolled about its own length; `[motion zebra:*] strained = fault` keeps `check` and `ready` open on it. Whether a person moves so at all is held against recorded ones: `guide people`. A creature whose joints go further has
  its own limit, with the reason: art.cfg `[motion zebra] limits = neck.back 120 (a long neck)`; that a clip looks odd is none. Where the game's
  code shares an arm's turn between its joints, its shares stand in art.cfg `[turns]`, and `look`, `rig`, `check` and `compare` show and judge a clip with
  the turn shared, as the game draws it. An arm that is wrung then is wrung in the game too; what its hands do on something they hold, a take shows
- is it lifeless: the same `check zebra:cheer` says so as *dull, as advice*, never as broken: a body quite still, joints that go from pose to
  pose and rest between or all arrive in one frame, moves equally long, both arms alike, a fastest move without a wind-up or that stops dead, a turn
  as even as a clock, a hand that has stopped before it hits (a marker `hit`, `strike` or `blow`; `contact` may be a catch, unless art.cfg `[motion robot:punch] hit = contact`). And does he weigh anything: a jump snatched down, a middle that leaves its arc in the air, a flip about another place than
  the middle, one foot he isn't over, a landing the legs don't give under, a leap without a push before it, a stand he would fall out of, a foot lifted while his weight stays beside the other (`weight` mends most of it), a body shoved or stopped faster than any ground can, a quick hand over hips that do nothing, a pose that hangs in the air like a statue. Each with its frames, its number beside that of recorded people, and the step of `clip` that mends it. A robot may be
  meant so: art.cfg `[motion robot:*] dull = still, stops` says it for good. Told by none is not lively yet: look at it. What the game's code turns or moves is not in the clip:
  film it, `check zebra:moment:flip`
- does he move well in the game itself, where he turns, blends and has the game's speed: `check zebra:moment:chase`, `look zebra
  clip=moment:chase`, `compare zebra clip=moment:chase` (with the film of the build before). The game films the moment, and how he was drawn
  in it is a clip like any other, also on another mesh: `clip=lion:moment:chase`. No such moment yet: the game has to name it,
  `docs/Vfx3D.md`, "Takes". One moment for many meshes: `{mesh}` in art.cfg `[moments] run`
- is it done: `ready zebra:cheer`, all of the above in one list; one that many play is looked at on the mesh whose clip it is, and `ready *:cheer` tells on whom it breaks
  (`guide ready`)
- a change in motion: `compare zebra clip=run` (since the last commit), `with=HEAD~3`, or two clips `with=walk`: in step, and what is different in words.
  A joint turned where no place tells it, a hand rolled about its forearm, is named with degrees and frames and shown close. *no difference one would see* names what is other all the same


The pictures are the moments that matter, named by the clip's own frames. The dots over the first and the last are the way of hands, feet,
hips and head, a dot a frame: close together is slow. `= ...` at the end of a row is the neighbour. Below, a bar while a foot stands, red
where it slides; what stands also stays on the lines of the floor. The numbers are the whole clip's, the neighbour's in brackets.

No number is wrong by itself. Say first how he holds himself, back, chest, head, arms, legs, from the front row and from the side row,
without a verdict: "back rounded, head pushed ahead". Then put it beside the user's words and the neighbour. Whether that is a menace or
an old man is a matter of taste: asked for a verdict at once, one finds a reason why it fits. A clip can be clean here and slide in the
game: blends, turning and speed are not in it, but in a take of it (`zebra:moment:chase`). `check` can't say whether it is good, only that nothing is broken and what is unlike.

Four things to look for:

- a blow or a throw: the hips turn before the hand gets there, not with it or after it: `check` says so (*order*) where a marker `hit` or `release` names the blow, or the hand holds something; `curves=true` has the frames;
- after a blow: the body goes on with it for a moment, and doesn't stop dead where it hit;
- a raised arm: from the front the shoulder isn't hidden behind the head;
- a raised arm: the elbow isn't locked straight.

## People: does he move as recorded people do

Where the game names a folder of recorded clips (art.cfg, or `.noz/art.cfg` for one PC, `[recorded] folder = D:/clips/people`), `check zebra:chop` and
`ready zebra:chop` hold every pose of a person's clip against them; without a folder it stands there as *not known*. Not joint by joint, for a hundred clips
go nearly anywhere once, but what belongs together: the collar bone with the raise of the arm, the forearm's turn with the elbow's bend and the upper
arm's roll, the wrist with the forearm, the thigh with knee and trunk, chest and head. What is told:

    the right wrist bent back 62 with the right forearm turned palm up 100 is 25 degrees from every one of 105 recorded clips (it comes back to them
    20 degrees towards `the wrist bent toward the palm`), most at 18 (the nearest recorded one: life/dance.fbx:204); tried: the right elbow swung 15 degrees ..

- *broken* (`people.arm`, `people.leg`, `people.trunk` in `ready`): such a pair further from every recording than two in a hundred recordings are from all the others, for more
  than 0.15 s. *Strained*: another pair, or a walk or run whose arm no recorded walk or run has. That may be a motion nobody recorded: look at it.
- look first: `ready` has the call, his pose and the nearest recorded one put on him side by side; `check zebra:chop picture=true` too. The number says how far, the picture what is wrong
- the step it names has been tried on the clip, and after it nothing of that arm is told any more: `clip zebra:chop do="natural arm_r 14..22"`. The elbow swings round
  the line from shoulder to hand, the hand turns about the forearm, the wrist straightens, as little of each as brings the arm to where people have it. The hand stays where it is. How much
  the hand turns is said: what it holds turns with it, so look where it points. `natural arm_r gait` holds a walk or a run against recorded ones. `untwist` doesn't
  help here, it only shares the roll among the bones
- no step named: turn that joint by what the brackets say, `pose at 0.4s | hand_r by 0 0.05 0.1, elbow out` (`guide poses`), or the collar bone; then `check` again. Three rows of one arm have one cause: the elbow is on the wrong side, or
  the thing is held the wrong way round
- meant so, a spell no person casts: art.cfg `[motion zebra:cast] limits = people.arm 60 (he throws it from behind his back)`: degrees from the nearest, with the reason
- a body that is no person's there (it crouches deeper): `[motion ogre] limits = people.hip off (it squats on its heels), people.knee 40 (..)`, for all its clips; people.collar, shoulder, elbow, forearm,
  wrist, hip, knee, ankle, spine, neck. The answer names what was left out
- *the same in 9 clips: the grip, not the clip* (`grip` in `ready zebra`): the thing lies wrong in the fist, and every clip bends the wrist to have it point right. Told once, with the turn of the thing in the
  hand that brings the arm back, tried on all those clips. Lay it so in the mesh (`prop`, or `held=`), then `clip zebra:* do="regrip arm_r turn=.. at=.."`: the hand goes round the thing, which stays in every frame where it was.
  Every clip that holds it, not only those named. `check zebra:*` once more
- a grip before there is any clip: `look zebra held="axe on RightHand" grip=true` has the arm carry, raise, strike and let go with it, each with its picture, how far it is from people there, and which turn in the fist is best for all
- what recordings don't tell: a motion that none of them has. A folder without blows says of a blow only that no person's arm goes there; more clips in it, and it knows more

What is usual is told by the recordings where there are any, by fixed limits where not; what no body can do is broken either way.

**In one number.** The last line of `check zebra:chop`: `score 48 of 100`, the mean of four, each beside the recording he is nearest to: *order* (hips, chest, shoulder, elbow and wrist
as much sooner than the hand's tip as there; not of a walk or a run), *corners* (jerks a second), *pairs* (joints that go together as nobody's do), *weight*. It tells two versions of one
clip apart and is no verdict: what is open says `ready`, and what is good the film. Another clip has another recording beside it, so theirs aren't compared.

## Curves: how a blow goes through the body, joint by joint, and a figure without skin and clothes

`look zebra clip=chop curves=true`: angle and speed of hips, chest, shoulder, elbow, wrist and of the tip of what the hand holds, a row a part, one under the
other over the clip's frames, with its markers and a bar while a foot stands. The text and the picture's first lines say at which frame each is fastest, in their order.

- In recorded throws that steps on, hips first, the tip last. Three or more *in one frame* is an arm swung like a stick.
- A white diamond is a corner, a dead stop or a start at once where a person would ease; the text has both its sides: `shoulder 12: falling 90 deg/s, then rising 1400`.
- *at contact 15: wrist 5 %, tip 20 % of their fastest*: the blow was over before it hit; it lands well at nearly all of it. Markers called contact, impact, hit, strike, blow or slam.
- The shoulder has two angles, raised and across the chest, and over them the collar bone's, lifted and ahead: one that stays flat while the arm goes up is a shoulder that doesn't come along.
- The list of peaks has how fast each part turns and how fast it goes, each with its frame. `curves=rows`: every frame's numbers. The arm is the one that moves more; `side=left` the other. `frame=10,40` a stretch.
- Another clip or a recording over it, in a second colour: `look zebra clip=chop with=chop2 meet=contact curves=true`, `with=D:/clips/throw.fbx meet=13,26`: in step
  at a marker both have or at a frame of each. All frames are the axis's, the second clip's own in brackets; the text says which joint differs most, at which frame and by how much.

**`as=figure`** in `look`, `compare`, films and under the curves: a jointed figure in place of the skin, stiff, of this skeleton's own lengths: left blue, right
orange, dark where he looks, pale palms, and what he holds. For the motion alone, on any body. With `curves=true` small figures stand under the curves, each at its frame.
Two clips in step on a sheet: `look zebra clip=chop,chop2 meet=contact as=figure`.

**`as=outline`** in the same places: he alone, black on light, no floor: does the pose read by its outline. Frames of your choice side by side:
`look zebra clip=chop frame=5,12,15,20 as=outline view=right`; the figure's outline: `as=figure,outline`.

## Game: does it stand out, does anybody use it

- does it stand out where it is, in the running game: `stands with=a.png bare=empty.png painted=a-runner.png against=a-crates.png`. The game takes
  the pictures, all of one still moment from one place: as it is, without the things, and with one thing at a time painted in a colour it
  doesn't have. The limits are the game's (`least`, `lost`, `ahead`; art.cfg `[stands]`). Without `bare` it tells only what draws the eye. A thing
  half hidden is left out when `whole=` shows all of it; a thin or patchy rival, a rim, goes under `loudest=`, for its mean hides what shouts
- which assets nobody uses: `unused`, one kind `unused wav`. Before deleting, read the line of code it names: it
  puts a name together, and whatever fits is perhaps in use. One like `$"{a}_{b}"` fits nearly everything; what no word near such a line
  speaks for is told apart as probably not in use, and is still to be looked up, or loaded or not in a run of the game

## Effects: a `.vfx3d` and a moment of the running game

- an effect, a `.vfx3d`: `look frost_burst`; beside an approved one `neighbour=ice_hit`; several, one scale: `look small medium large`
- is it stronger or weaker than before: `compare frost_burst` (since the last commit), `with=<hash>`, `with=ice_hit`, `with=approved`
- what may it be, and what is there already: `brief frost_burst`, `brief hits` (a group of the game's guide), `brief effects`
- is it as the guide and the approved version ask: `check frost_burst`, all of them `check *.vfx3d`


`brief` first: how one is made, the palette, how large and how long, the approved ones in a picture, the file to start a copy from.
Write or change the `.vfx3d` itself, then `look`: no build, no import. A row is one place it is seen from, a cell a part of the game's own
picture at that moment, in milliseconds; the first row is close when it is small. Under them its size over the time. The numbers:

- **largest**: against its owner, the one it comes from; in one's own view a share of the picture. **stands**: how long it has 70 % of
  that or more. **sum**: size over time, the best single number for how strong it feels. **hides**: how long half its owner is covered.
- `check` holds it to the limits of its group in the game's guide, both ways, and to the version approved there. *Unlike* means change
  it. *Not known* means nobody has judged that yet: put it beside its neighbours; never write a limit or an approval yourself, they
  come from the user's word. *NOT SEEN*: `art.cfg` lacks its place, give `at=` or `travel=`.
- `check` also names rays left to chance: how wide an empty angle so few leave as a rule, against an even burst (`arcMode burstSpread`)
- `check` also names a trail that makes room (`yields`) but still covers what it follows: `yieldLeast`, `yieldAge`, `yieldCorners`
- `check` also names meshes of any size in an effect that fills a quarter of a picture or more: `maxMeshSize`
- `compare` says clearly weaker or stronger from a third less or half as much again. Too weak is as wrong as too much.

`art.cfg` knows where each plays and from where it is seen. An effect that its owner names in its own `effects` plays there, turned and as
large as the mesh says, as in the game; `at=`, `up=` and `turn=` in the call go before that. For one that is in neither, or to try: `owner=zebra:idle`, `at=0,1.2,0.4` on it
(its front +Z), `up=0,0,1` where the effect's +Y goes, `seen=own,12,40/64` (its owner's eyes; 12 m; 40 m and 64 degrees down),
`ground=#7FA05A`, `tint=#FFDE70`, `strength=0.3` (`strength=0,1`: a row for each, of a file that says `byStrength`). What is laid by a moving thing needs `travel=8,0.5`: metres a second, seconds; another way than `up`,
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
- where art.cfg `[moments] run` has `{mesh}`, a moment is asked for with the mesh it is filmed with: `look zebra:moment:goal`, `compare
  zebra:moment:goal`; there `check zebra:moment:goal` judges how he moves, and `look` says what is wrong with the effects
- `check` judges the files a moment plays and how strong all of it is; what code draws it names as not known: look at that yourself

## Drawing: a head or a character from its concept sheet

A head, or all of a character, from its concept sheet. The sheet leads: every look tells what is still unlike and where.

1. `look sheet=concept.png`. Does `art.cfg` not say how large it is: `tall=1.85`; of a sheet of a head `look sheet=head.png whole=concept.png tall=1.85`, all in
   one, which lays the head where it is on the whole figure, or without one `tall=1.45..1.85`. Write the `[sheet]` it gives into `art.cfg` when the grid lies
   right (the soles on 0, the magenta line through the middle of the face; from the side through ankles and neck). Of a head it says as well how far its
   chin and nose lie from those of the approved characters: is *the sheet's 0 not the game's skeleton*, take the column it gives before the first corner.
2. `look sheet=head.png` (or `close=1.45..1.85` of the whole), then `close=near:...` for the eyes and the mouth. Take the corners from the text: x and y from the front,
   z from the side at the same height. A painter's shading makes patches smaller than the planes you want: fewer, larger faces.
   What the sheet draws half turned: `view=left34` looks from the character's left, `front34` from the right.
3. Make the form out of named corners and planes, all in one call (`guide form`); what is no plane form by `add`.
4. `look zebra sheet=concept.png part=head`; a sheet of a head means that by itself, collar and chest only with `part=all`. `close=1.6..1.9` is a band of heights. *named corners* tells of each how far it is off, and gives one `corners ...` step that brings all of them
   to where the sheet has them: take it, look again. Once or twice, while *outline: half of it within* gets smaller, and leave out of it what the picture says is right:
   it is for a draft; a third time it bends ears and eyes after lines that are others'. A line that goes straight on says nothing along itself, such a corner stays where it is that way;
   what the sheet doesn't show is yours to judge. The numbered list has what no corner names, the largest first. When the outlines lie well, brows,
   eyes, mouth and borders come to the top by themselves. Views of one sheet are seldom quite alike: the front leads in x and y, the side in z.
   Then the colours: `colours=true` says what the sheet has, `edit zebra do="colour all sheet=concept.png"` takes it, plane by plane; name fewer
   faces than `all` where a mark is painted on purpose.
5. `look zebra close=Head shots="front34; right; back34; below"`: a sheet shows three sides, the rest is yours. Then without the sheet beside approved ones.
   Look at the rows of the drawing and of the mesh, not only at the two over each other: there the drawing shines through and flatters.
6. The other faces, on a sheet that has all of them in rows: `look sheet=faces.png whole=head.png faces=calm,glad,sad on=okapi_calm` reads each drawing by itself: the
   calm one in numbers, of the others what they have otherwise, each corner as x,y,z with its height taken from the calm head. Make them out of that head
   (`guide faces`); shut eyes, teeth or round eyes are other planes: `delete` the old ones, then `planes`. Then `look okapi_calm okapi_glad okapi_sad sheet=faces.png whole=head.png`, the meshes in the order of
   the drawings, or `look okapi each=face:okapi_calm,okapi_glad sheet=faces.png whole=head.png` when the body holds them. Each is held against its own drawing: first what
   all of them have (the head's, for `also=`), then what is only one's. It gives the `[sheet okapi/faces]` for `art.cfg`, by the picture's folder and name, with `faces = calm, glad, sad`;
   then `look okapi each=face sheet=faces.png` is enough.

## Naming: which faces and corners a step means, a line drawn in a view, several meshes at once

In `close`, `mark` and an edit's steps: a part, a prop, a bone (with all that hangs from it: `bone:Spine` has the arms and the head), a gradient or a plane by its name (`plane:thigh` when the name is another's too; several with commas, `bone:LeftArm,LeftHand`, are any of them, and `plane:brow+bone:Neck` any of several terms), `not:bone:Head,LeftArm` (none of these), `near:x,y,z,radius` (faces with their middle in it, and always the one the place lies on), `patch:x,y,z` (all joined
in one colour to the face there: what was drawn as one plane), `island:x,y,z` (all that is lit as one with it: no sharp edge between), `tone:0.4`, `box:x,y,z,x,y,z`,
`x>0.1`, `facing:up` (within 45 degrees; `facing:left,front` what lies between the two, `facing:0.5,1,0` or `facing:40/10` a way in numbers), `layer:outer` (of a limb or the trunk what nothing lies over; `inner` all the rest, `lining` what looks in, `2` the next that looks out: `list zebra` counts them by bone), `faces:12,30-41`, `row:7544..7576` (the strip of quads from the one face to the other, a row or a column of a grid, round a limb the shorter way; `row:x,y,z:x,y,z` by a place on each; `row:7544`, `column:7544` the strip through that face to the border of its plane, a row round the bone it hangs on, a column along it, `row:7544:past` over that border), `side:` and `inside:` of a line drawn in a view (below); several with a space between them have to hold together. Places are the file's: metres,
up +Y. Front is +Z and its left +X, unless the game says otherwise (art.cfg `[look] front`): `front`, `left` and the views follow it,
x, y and z never do. `check` and `compare` name places in these words. In an edit also `last` (what the step before left, of the last call too) and
`points` (vertices by their own place: `move points y>1.9 by=0,0.02,0`).
A file of steps tried again from the beginning, also after a `save`: `edit zebra from=start do=zebra.steps`. Of more than eight steps the answer
has one line for those that went as told and words only for the others.
A list of faces that ends in `... 127 in all` is cut short: the same call with `full=true` writes it whole, to be pasted into a step.

An edit takes also what is hidden inside: read what each step says it took, and look at the picture.

    edit zebra do="extrude y>1.3 facing:up by=0.1" do="scale last by=0.7" do="colour last tone=+0.1"
    edit zebra do="move points near:0.2,1.5,0,0.05 by=0.01,0,0 soft=0.08 both=on"
    edit zebra do="cut all across=x at=0" do="mirror x>0 replace=on"          the right side from the left
    edit zebra do="weights points near:0.2,1.4,0,0.06 smooth=3"               toward their neighbours; or mirror=on, from=lion
    edit zebra do="bone Lock.L on=Head at=0.08,1.84,-0.1 to=0.09,1.6,-0.17 both=on" do="weights plane:lock x>0 fade=Head,Lock.L over=0.1 both=on"     a lock that swings
    edit zebra do="swing body thigh_l on=LeftUpLeg to=0,-0.38,0 radius=0.085 both=on" do="swing bone Swing_Cloak* rate=1.6 damp=0.4 most=70 past=thigh_l,thigh_r firm=on"     how it swings, and what it stays out of
    edit zebra do="weights lining like=coat"                                  as the coat is weighted there; to=Head, to=Head:0.7,LeftEar:0.3
    edit zebra do="join bone:LeftEar to bone:Head skin* both=on"              a piece that only sticks in or on another, made one with it
    edit zebra do="fill near:0.1,0.4,0.2,0.05"                                closes the hole these faces border, in their colour

**A line drawn in a view.** `box:` and `x>` leave a jagged border where a plane should end on a slant. Draw it: places from one end to the other,
taken from `look ... numbers=true` or `what=`, and from where you look. `cut` puts edges along it, with its bends inside the faces; ended where it began
it cuts a piece out. After it `side:<line>@front` is what lies to the left of who walks along the line as you see it (the places the other way round:
the other side; the answer says which side it took, and the words for the other), `inside:<line>@front` what it goes round. Only what faces you is cut (`through=on`: all). A border that is there already and wavers:
`straight <faces> corners=<places>` lays it straight from place to place, on the surface.

    edit zebra do="cut bone:Head line=0,1.9,0.1:0.05,1.86,0.12:0.1,1.9,0.08 view=front both=on" do="plane last side:0,1.9,0.1:0.05,1.86,0.12:0.1,1.9,0.08@front to=brow"
    edit zebra do="straight plane:brow corners=0,1.9,0.1:0.1,1.9,0.08 view=front"

**A step that finds nothing to do** (no row can go, all is welded, the copy is there already, no face of what you named lies at `x>0.13`) is told as *NOTHING TO DO* and the others are done all the same.
One that is wrong, a name or a number that names nothing, stops the whole call, and nothing is changed; with `keep=on` what the steps before it did stays, and
the answer names it and those after it, not done (of several meshes the others are done). Nothing is saved then.
**Numbers** (`faces:12`, `vertices:3`, `v7`, `row:7544`) are in every step those from before the call's first step: a face that was cut is all its pieces, one that went is told.
What a step made is `last`. Steps out of several calls put into one file have the numbers of several meshes: name these by place or plane.

**Several meshes by the same steps:** `edit zebra,lion do=...` or `edit zebra_* do=...`, all or none; one of them on which there is nothing to do stops none of the others.

**Many steps, a table of planes:** in a file, a step a line, what follows a `#` is for the reader; one call, all or none, no letter too many for a command line.
A face named by two lines is the later one's, so the rest of a patch comes first and what is cut out of it after it.

    edit zebra do=zebra.steps

    # the jacket
    plane island:0.05,1.3,0.12 to=chest tone=0.5 both=on
    plane island:0.05,1.3,0.12 x>0.18 facing:back to=chest_side tone=0.44 both=on
    plane patch:0,1.02,0.14+0.12,1.02,0.1 to=stripe gradient=light tone=0.8

## Joining: two pieces made one

**Joining.** Something "looks stuck on": it is a piece of its own with an open edge, a ring. `join <piece> to <the other's faces>` puts the ring
on the other's edges, takes away what is under it, and says who moved, how far, and what is still open. The first one named comes, the other stays
as it is (`moves=to` the other way, `moves=both` half way); the seam is a sharp edge (`seam=soft`), its weights lie between the two (`weights=first`,
`weights=to`). Name of the other only what is meant, `bone:Head skin*` and not the hat beside it. What is further than `within` stays open: the answer
has the `add` that closes it, with `both=on` for the other side as well, if it is seen. After it look at the place in a clip, and `weights points near:... smooth=2` where it creases. Vertices that lie at one
place already: `weld`; it is also the first thing for a hole that shows only in motion: two that lie together and are weighted otherwise part there, `weld all weights=mean`.

`both=on` names what finds no twin over there. For `plane` and `colour` a twin is of the same colour and of the plane opposite: a belt or a bandage over there stays and is named. Where the two sides are cut otherwise: `delete`, `colour`, `shade` and `part` take the faces there that lie wholly on yours and name those
that reach past. A few that have no twin are done on this side alone and named; where most have none the step is refused, with the one for each side.

**A part of another mesh**, a shoe, a belt, a head: `edit okapi do="take bone:LeftFoot from=zebra over=bone:LeftFoot both=on"`, then the `join` or `bridge` its answer names. For a new file out of one mesh it is `new okapi from=zebra only=..`.
**Bridging.** Two open edges that go round and lie apart, or differ much in their corners (a head of planes, a neck of 48): `bridge part:head to bone:Neck`
puts a band between them and moves neither. An edge that is hard to name by its faces is the one nearest to a place: `bridge part:head to edge:0,1.5,0.05`,
`bridge edge:0.1,1.4,0 to edge:0.1,1.5,0`; with faces before it, `part:coat edge:0,1,0`, the nearest of theirs. `name=` makes it a plane, its colour is the first one's.

## Faces: the moods of a head, and whether a head is its own mesh

**One head, several faces.** Make the calm one first, then `new okapi_glad,okapi_sad from=okapi_calm` and give each its look by moving corners and
colouring. Is the head changed later, change the calm one and carry it over: `also=` puts what the steps did onto the others, on top of what is
their own (a corner that the smile has moved goes along and stays moved, a face painted otherwise stays so). All of them or none.

    edit okapi_calm also=okapi_* do="corners both=on brow=0.05,1.82,0.1" do="colour plane:cheek tone=0.6"

A mood whose eyes or mouth are other planes and not only moved ones (shut lids, teeth) keeps the corners' names and changes what lies between them, in one
call: the old planes away, the new ones on the same corners, and new corners only where there are none.

    edit okapi_glad do="delete plane:mouth*" do="corners new both=on tooth=0.02,1.665,0.128" do="planes both=on mouth_dark=lip,mouth,tooth:dark/0.1 mouth_teeth=lip,tooth,mouth_low:bone/0.9"

**A whole head or a face?** Look at what the approved bodies do before the first corner: `look zebra_calm zebra`, and `look zebra without=face`. Is there a skull with
ears and hair on the body, the head mesh is only the face laid on it: end its rim a little inside the skull and give every mood the same rim. Is the body
open at the neck, the mesh is the whole head with its neck, down into the collar; a body made from another then loses its own: `new okapi from=zebra without=bone:Head,mane hold=face:okapi_calm`.
Two skulls in one place shine through each other. Set the eyes, nose and neck where those of the approved heads are (`look okapi_calm zebra_calm` from the side): a drawing's
depth is not the skeleton's.

## Form: faces, corners and planes, a body's proportions, what sits askew

**Making faces.** `add` with the corners in order round the face, from `look ... numbers=true`: it faces as its neighbours do, whichever way round
you wrote it, and `both=on` makes the other side's. Four corners not in one plane are cut by a diagonal, and the answer says which: near
another layer choose it (`diagonal=2-4`) or the two cross. Where no neighbour has an open edge the answer says "facing as told": then the corners run
against the clock seen from its front. A sheet seen from both sides needs a thickness, never the same faces turned round at the same place: `thicken`
gives it a back with walls where it ends (a reverse that lies there already goes), `last` is then the back and the walls. `fill` closes holes; read
which it left open and why.

    edit zebra do="add v12 v14 0.1,0.4,0.2 both=on"
    edit zebra do="thicken cape by=0.008 gradient=lining tone=0.3"

**A form out of corners.** A head, a helmet, a stone: name its corners, then say which of them make a plane. All of it goes in one call,
sixty corners and sixty planes as well as six. `both=on` makes the other side: give the left one and those on the middle (x=0).

    edit zebra do="corners new on=Head both=on crown=0,1.92,0.02 brow=0.05,1.80,0.10 nose=0,1.74,0.14 jaw=0.06,1.65,?"
               do="planes both=on part=head forehead=crown,brow,nose:skin/0.7 cheek=brow,jaw,nose:skin/0.6"

- `corners new` makes them, `corners` alone also moves: a short name that you took before (`jaw`) would pull that corner away, so say `new` whenever you
  mean new ones. A name that is there is then told with its place, and nothing is done.
- more than thirty or so go into a file, `head.form`: a Windows command line ends at 8,000 letters. `edit zebra do="corners head.form" do="planes head.form"`;
  each takes what is under its own heading, options too, and the file is changed and played again:

      corners new on=Head both=on              # without `new` once they are there
      crown=0,1.92,0.02  brow=0.05,1.80,0.10
      nose=0,1.74,0.14   jaw=0.06,1.65,?
      planes both=on part=head
      forehead=crown,brow,nose:skin/0.7

- `on=Head` is the bone they hang on: say it for all that hangs on one. Without it each is weighted as the surface beside it that faces as its planes do, a hand's only where nothing else is near,
  and the answer says on which bones they hang; a cloth over joints is weighted from an approved body next (`guide deform`). One number of a new corner may be `?`: it is laid on its plane.
- a plane is its corners in order round it, either way round: it is turned to face outward. Then `:gradient/tone`. The same name twice in one `planes` is
  one plane of two polygons (a cheek round an eye): the colour once is enough, and between them is no sharp edge.
- the answer says which planes are not flat and by how much (bent by more than 1 mm it is split where it lies furthest out), and which edges are open, by the corners' names. Is something wrong, all of it is said at once
  and nothing is done.
- the same names again, without `new`, move the corners (`?`: that number stays, one or two of them), the answer says each by name and how far; and a plane named again takes the place of the old one, of all its polygons,
  with the back and the walls `thicken` gave it. That is
  how a head is brought into form: ten corners in one call and not ten calls. One alone: `move corner:brow by=0,0.004,0 both=on`.
- `on=surface`: a corner given as x,y lies on the surface there as seen from the front, `lift=0.006` before it: brows and mouths on a face. What hangs on the corners the step
  moves is no surface for them. It is weighted as what lies under it.
- a name that is there already is made anew: its old faces go, the answer names it, and says with `!` when they lay elsewhere.
- `planes add=on neck=a,b,c` beside the faces that plane has, in its colour, not in their place.
- other planes than before on the same corners: `delete plane:mouth*`, then `planes`, in one call: a corner that no plane has at the end of it is gone.
- `brow` means the left one, `brow.R` the right, `corner:lid*` all that begin so. `look zebra close=corner:brow numbers=true` shows the names.
  They stay in the file, the user sees and changes them in the editor.

**A body's proportions**, row by row: `ring:LeftUpLeg@0.3` is the closed row of edges round a limb there, 0 where the bone begins, 1 where it ends (without
`@`: the middle), `@0.61m` at that height; what lies over the skin and goes round as well (a trouser leg) is taken with it. `scale` by one number
makes it thicker or thinner about its own middle, several each about theirs, and `soft=0.15` takes the limb's skin so far along it with it, less with the way: on a
skin of many rows always say it, else one row stands out as a ridge.

    edit zebra do="scale ring:LeftUpLeg@0.2,0.5,LeftLeg@0.3 by=1.12 soft=0.15 both=on" do="scale ring:Spine@0.5 by=0.9 soft=0.1" do="move ring:LeftLeg@1 by=0,0,0.01 both=on"

Onto an outline, a trunk or a leg in one step: `profile` with the half width at some heights (`x=`, front to back `z=`). Between them it goes over in one curve, past the first and the
last it runs out over a quarter of the way, and only what is named moves: name the trunk without the arms.

    edit zebra do="profile part:torso x=0.95:0.15,1.1:0.12,1.35:0.18 z=0.95:0.1,1.35:0.12"

**What sits askew** (a tilted cap on a head that is the same on both sides): a part of its own, made upright with `both=on` as the head is, and turned
last, without it. The answer says what it was turned about. To shape it further turn it back, shape, and turn it again, in one call: `corners` are
places of the upright one.

    edit zebra do="corners new on=Head both=on cap_top=0,1.94,0 cap_front=0,1.82,0.13 ..." do="planes both=on part=cap ..." do="rotate part:cap by=0,0,14 about=0,1.8,0"
    edit zebra do="rotate part:cap by=0,0,14 about=0,1.8,0 back=on" do="corners both=on cap_front=0,1.81,0.15" do="rotate part:cap by=0,0,14 about=0,1.8,0"

The face goes on with `both=on` as before. On the tilted part itself `colour`, `plane` and the like do both its sides without it.

## Garment: a tube, a band, a cloth, a sleeve or a skirt longer or wider

**A tube**: a sleeve, a leg, a lock of hair, a horn, a post. It follows places or bones; `rows=` is its width x depth at each, one number for both, one alone for every place, `0` a point
at an end, `0.45:0.1` a row at that share of the way. Give rows only where the form changes, and a row on each side of a joint that bends. Along bones
it is weighted from one to the next, `on=Head` hangs all of it on one, else it is weighted as the surface nearest to it. Its sides are the planes
`lock_1`, `lock_2`.. (with `sides=4`, a box, `box_front`, `box_left`..); `plane:lock` means them all, and `tone=` can be one a side, the front first.

    edit zebra do="tube along=0.03,1.9,-0.02:0.08,1.84,-0.06:0.09,1.74,-0.06 rows=0.05x0.02,0.045x0.02,0 sides=4 ends=start to=lock gradient=mane tone=0.4 on=Head both=on"
    edit zebra do="tube along=LeftArm,LeftForeArm rows=0:0.14,0.42:0.11,0.58:0.11,1:0.09 to=sleeve gradient=cloth tone=0.6 part=jacket both=on"

More rows on one that is there: `rows plane:lock by=2 round=on`.

**A band** round a limb, a wrap or a strap: `band LeftForeArm@0.85 wide=0.06 to=wrap gradient=cloth both=on`, `off=` over the skin and what is worn there, moving as that does.
**A strap** that lies flat on the body along a path, a backpack's, a sash: `along=` the places it goes by, six or seven for one over the shoulder and under the arm (`look zebra what=x,y,z`). They need
not lie on the surface: it follows that from one to the next, its outside `off=` over it, weighted as what lies under each corner. `over=not:part:pack` lies on the body only, and so runs into the pack.
An end near a stiff piece, all of one bone, goes on into it, takes that bone and less of it over `fade=0.1` metres (`hang=off`: as the skin); so the pack first, then its straps. It is closed underneath.

    edit zebra do="band along=0.06,1.42,-0.12:0.08,1.5,-0.07:0.09,1.52,0.02:0.09,1.42,0.14:0.09,1.31,0.16:0.11,1.23,0.03:0.06,1.21,-0.09 wide=0.034 off=0.014 over=not:part:pack to=strap gradient=cloth part=pack both=on"

**A cloth** over a body that is there: `off=` metres off those faces, with their weights and so moving as they do, `edge=` its thickness, with a lining inside.
It is the part `vest`; where the skin has planes it has them too (`vest_chest`), its lining is the plane `vest_lining`. Then `delete` the skin nobody sees any more.

    edit zebra do="cloth bone:Spine not:bone:Neck,LeftArm,RightArm off=0.015 edge=0.008 to=vest gradient=cloth tone=0.55 lining=cloth/0.2"

**A sleeve, a trouser leg, a skirt longer or shorter, wider or narrower**: `hem` with the planes of its outside. Hem, lining and shares go along, `longer=` and `wider=` are
centimetres along the limb and off it (`-3`: shorter, narrower), one alone will do. Above it runs out, from `from=` on (0 where it closes round the limb, 1 the hem), and it stays off what it lies over.
Over a joint the way it bends is tried in the test poses and the best is taken; the answer names the poses in which more comes through than before. `even=on`: a hem that wavers in one line round the limb.

    edit zebra do="hem plane:sleeve_* longer=10 wider=2 both=on"
    edit zebra do="hem plane:skirt_* longer=-5 even=on"

## Deform: a new cloth's weights, from an approved body

A jersey or trousers out of `corners` and `planes` hang on whatever lay beside them. Take them from an approved body, the one built most
like it: `from=` finds the nearest surface there that faces the same way, however far beside it the cloth lies; bodies with longer arms are laid onto each other bone
by bone. With `like=` only those faces of the other one answer, named as its own parts, planes, gradients or bones are (`+` between words): always say it, a jersey's
collar else takes a beard for its like and a sleeve the trunk beside it. Piece by piece is surest. Of a garment that is named with its lining the outside is
weighted so, and the lining as its own outside, in the one step (`lining=off`: each by itself).

    edit zebra do="weights plane:sleeve* from=lion like=bone:LeftArm,RightArm+not:bone:LeftHand,RightHand" do="weights plane:front*,back* from=lion like=bone:Spine+not:bone:Neck,LeftArm,RightArm"
    edit zebra do="weights part:trousers from=lion like=bone:LeftUpLeg,RightUpLeg,Hips+not:bone:Spine,LeftFoot,RightFoot"
    look zebra bend=LeftArm:60:ahead,RightArm:50:back,Spine1:25:ahead          the jersey; bend=LeftUpLeg:70:ahead,LeftLeg:80:back the trousers

The answer says how many lie near, which had to reach far, and on which bones the cloth hangs now: a jersey with some on `Head` or `LeftHand` is wrong there. *A GUESS* names
the places that might as well be another part's, or lie more than 6 cm off: look at these bent, and then `like=` narrower, or `weights points near:... to=<bone>` and `smooth=2`.
What is not named as a guess can be wrong too, where the two cloths are cut otherwise (a long hem over a thigh): `rig zebra` at the end. `within=0.05` takes nothing from farther than that.
Where the weights are nearly right already, `limb=on` lets a corner take only from its own limb: a cuff not from the trunk beside it. Not for a cloth that hangs on whatever lay beside it: it would stay there.

## Weights: the step `weights`, one joint, several values of a step at once

**Which value?** Not one edit, a picture and `undo=1` for each: `try=` does the steps with every value and keeps none.

    edit zebra do="weights points near:0.2,1.4,0,0.14 smooth=4 both=on" try="smooth=4|15|40"
    edit zebra do=shoulder.steps try="2:smooth=4|15 share=.5|1" shots="run:8 front close=near:0.2,1.4,0,0.2; cheer:30 back34 close=near:0.2,1.4,0,0.2"

The first row is the mesh as it is now, then a row a value, all from the same places in the same poses, and under each what `rig` and `check` have in all, with the difference
to now. With `undo=1` each begins from before the last call: the way to better values for a step already done. Two options are their product, 8 at once at most; the value goes into every step that has the option, `2:smooth=` only into the second; `y<=1.05|1.12`, `near:..|..` instead of the place a step names. Without `shots=` it shows
the pose in which the values differ most. The answer has the call that takes one of them. Under a value stands what it *newly* breaks, looked for in the test poses too, and the borders it spoils (*in teeth* or *waves*, a notch in a hem); the call that is named is the one that breaks least, not the one with the best sum. That is often smoothed too far: the rows decide.

**A hinge** (elbow, knee, wrist): a share for each row of edges round it, as many before the joint as after it.

    edit zebra do="weights joint=LeftForeArm rows=.07,.25,.5,.75,.93 both=on"          a wrist: rows=.05,.3,.7,.96

It finds the rows by itself, on each side its own, and says how far from the joint they lie; what lies between two or over them (a sleeve) takes the share of its place, and
where an arm ends under its glove the rows go on in the glove. Too few rows there: it says which there are, and `cut` makes one.
Where a cloth has no rows: `fade=LeftArm,LeftForeArm over=0.1 centre=on`, half and half at the joint. Without `centre=on` a
fade *begins* there, for what swings from a root, a lock or a tail: an elbow made so bends too low.

**A shoulder, a hip**: a share by the distance from a joint, in centimetres, eased between and exactly nothing past the last.

    edit zebra do="weights bone:Spine not:bone:Neck,LeftArm,RightArm x>0.02 to=LeftShoulder at=LeftArm by=8:.5,14:.28,17:0 both=on"

It is set, not added: the same step again changes nothing, and what held some of that bone farther off holds none. The way is through the air: name only what is meant, for an arm that
hangs beside the trunk is near it too. `spread=` is the other one: it goes over the surface and never over a gap, so an armpit stays shut out by itself, but how it falls off is its own.
Certain shares at certain distances, or an end that nothing of the bone passes: `by=`; a bone that is to reach evenly into what lies round it: `spread=`. Alone it ends
hard: `smooth=7` round it after it. For a shoulder that doesn't go with its collar bone `rig` prints both steps with this body's numbers. `both=on` needs no twins: where the other side is cut otherwise it goes by the place, and what has nothing opposite is told.

**All that `weights` takes.** In brackets what may be left out; `both=on` does the other side as well.

- `weights <what>` one of `even=on` all round a limb with the shares most of that ring has (`ring:LeftArm@0.8` a row, a sleeve's planes, `points near:`), so that a border or a hem bends in one line, `smooth=3` toward their neighbours so many times (`[only=Spine,Spine1]` or `[not=Head]` what these hold alone; a cloth's inner side goes as its outer one, `[layers=apart]` each by itself), `without=LeftArm,Cap_L` those bones taken out and the rest made whole, `mirror=on` as their twins on the other side (what has none stays), `from=mesh [like=<its faces>] [within=0.05] [limb=on] [lining=off]` (`from=zebra@HEAD`: as it was) as an approved one is weighted there, of these faces only, no farther than so many metres (with `from=`, `like=` or `to=` also `[fade=0.08]`: on over the surface beside them, less and less), `like=<faces of this mesh>`
  as a lining is as its cloth, each corner only from its own limb (what finds none keeps its weights and is told; `limb=off` the nearest of any), `fade=Spine,Spine1,Spine2 [over=0.05] [centre=on]` metres from each bone onto the next (from the next one's joint on; `centre=on` half and half there, as an elbow or a knee folds), `to=Head`, `to=Head:0.7,LeftEar:0.3`, `[between=x,y,z:x,y,z]` its share rising evenly from none at the one place to whole at the other (a skirt that folds inside out: cloth, lining and what is under them in one step); `[share=0..1]` only so far, of `without=` too;
  `spread=LeftArm,Cap_L reach=0.16` with what hangs from them, evenly over the surface: into what lies round so far from where they go over today, never over a gap (an armpit), layers alike; `[reach=0.16,down:0,front:0.2]` another way another reach,
  `[whole=0.06]` whole again so far back on their own side (or `<faces>`), `[gives=Spine1,Spine2]` only these give; `spread=LeftShoulder:0.6 whole=<faces>` so much there and less from there on.
  A bone's pair is known by its name (`LeftEar`, `hand_l`, `Cap_L`, `HemL`); of one without a pair the answer says which bone took its weight on the other side. `! 75 corners now hang on a bone of the other side`: weight them again
  `to=LeftShoulder at=<joint or x,y,z> by=8:.5,14:.28,17:0` by distance, cm; `joint=LeftForeArm rows=.07,.25,.5,.75,.93` a share a row: both above

## New: a character from nothing to the game, what the game asks of it

The calls in their order are on `guide character`.

What the game itself looks for in a player's character is written once in its art.cfg, before the first new one is made. `check okapi` then says
what the okapi still lacks, and exits with 1 until it has it all:

    [needs zebra,lion,okapi]                    the players' bodies by name; the last section that fits holds
    parts = body                                what the game shows, hides or colours by name
    props = face                                the head it wears, a mesh of its own here
    bones = Head, LeftHand, RightHand, Tail_*   what the code looks up and what has to swing
    sockets = hand_right, back                  where things are held
    clips = idle, run, jump, cheer, hit         what it plays
    gradients = team                            the colour the game replaces
    meshes = {name}_calm, {name}_glad, {name}_sad
    triangles = 8000..24000
    height = 1.6..2.0

    [needs *_calm,*_glad,*_sad]                 the faces
    corners = mouth.L, mouth.R
    triangles = 500..1500

Take the names from the code and from a character that is finished: `check zebra` with the new section has to find nothing lacking.
An `edit` that breaks one of these rules says so at once.

**A mesh that isn't there yet**: `new okapi from=zebra without=head,mane` is a file at once, beside the other, with its skeleton, clips, weights and colours; the
answer names the open edges that are left, for the `bridge` or `join` of what you make. `only=head` takes nothing else, `new okapi_calm,okapi_glad from=zebra_calm` makes several. Is the head a mesh of its own that the body holds, make that first,
then `new okapi from=zebra hold=face:okapi_calm`: else it wears the zebra's.
Without `from=` it is empty, its planes lit as the approved meshes' are: `new crate`, then a `tube` or `corners`. `new okapi_calm from=zebra_calm without=zebra_calm`
(all its parts) is as empty and has the shading, colours and import of that one, a body its bones and clips as well.

## Planes: planes, their colours, quads, fewer rows

**Planes.** A form of few faces reads as planes, one tone each; with `island_normals` each is lit as one. Say which faces are one plane, never which
edges are sharp: `plane` names them, makes the border sharp, clears what is marked inside and gives them one colour. `look zebra planes=true`
lists what is in none yet by its patches of one colour, each as the words a step takes, and shows the planes: move faces from one to the
other by naming them again. After steps that cut or move a border: `plane all`. The list is cut short on a large mesh: `all=true`.
`plane <faces> like=<mesh>` takes the planes of another mesh where it has the same faces (hands that two figures share), also moved or turned as a
whole, and says which faces found no like (a plane's faces elsewhere keep their colour); a mesh without names gives those between its sharp lines, named by bone and number.

    edit zebra do="plane bone:LeftUpLeg x>0.1 to=thigh_side tone=0.55 both=on" do="plane bone:LeftUpLeg facing:front to=thigh_front tone=0.7 both=on"

A border round a limb is not counted face by face: `border sleeve_*/sleeve_low_* to=LeftForeArm both=on` lays the one between each two planes on the row of
edges at that joint, `to=LeftArm@0.9` at that share of the bone. Where no row lies near enough the answer says so: `cut` one there first.

A paint that wavers inside its planes: `colour all tone=mean except=eyes,bone:Jaw` gives every plane, and where none is named every island of light,
its own mean tone, each colour of the palette for itself. `plane all by=island tone=mean` names every island there is in no plane yet as well, by the bone it hangs
on or `to=name`, twins alike. `look zebra islands=true` lists them, each with its faces as a step takes them, where it is, which way it faces and which is its twin (`all=true`: the small ones too).
Its face numbers are the draft's, as in every answer here; `MeshConvert islands` counts those of the file as it was saved. After a `fill` or a `cut` ask again.
One that *cancels out*, a ring's rim or a sheet with its back in one island, is lit wrongly from every side: `plane all by=direction to=rim` splits these, and
no others, into `rim_up`, `rim_front` and so on. A large surface that has no borders yet cancels out as well: that one it leaves, its planes want names. `colour <faces> gradient=other tone=match`: another colour, each face as bright as it was. `except=` leaves parts out (names with commas between); the answer names faces unlike
the rest, a painted seam perhaps.

**One even tone each.** With `island_normals` an island, the faces between sharp edges, gets one light. It is wrong where that is no one plane, and hard
to see under paint and shadow. `look zebra leaks=true` leaves both away: a grey an island, **orange** where a face looks elsewhere than it is lit (two
planes in one, or one bent too far), **magenta** where the light changes inside an island, a **yellow** line where a sharp edge stops half way. Also in
motion: `shots="poses:15 front34"`, `clip=run`, `each=face`. `check zebra` has the same as rows, the largest on the screen first, each with the step that parts it,
tried before it is told: copy it, then look again. `check since=HEAD` begins with the planes newly off their light and tells every island that became one or fell apart.
A parting is a fault only where it leaves the light worse (`guide rows`). A weld, a join or
a bridge marks the new edge itself where planes meet that look different ways, and says so.

`look zebra suns=8` is head and body with the sun from eight sides, with its shadows (any number; with `close=`, `view=`, `shots=`): a shadow that is wrong on a face shows only from some.
A dark patch that `leaks=true` does not show is a shadow something throws, or paint: no edge helps. Magenta only in a clip is the weights: the corners of
one plane go with different joints. An edge does not help there either; the fade belongs on the line between two planes, or the plane whole to one joint
(`weights <faces> to=Bone`), and `rig` says whether it still bends well. At a joint a little is always there.

**One tone in every pose.** With `[mesh] island_weights = mean` in `editor.cfg` a plane's light turns as one, by the mean of its corners' weights: no magenta in any clip,
in the game and in every picture here. For a project whose bodies are planes with a border at each fold. Before turning it on, look at each body bent: a plane that
goes over a joint can't face two ways and becomes one wrong tone where it was a smear. `border a/b to=LeftForeArm both=on` puts the border at the fold; a smaller plane on
either side turns more as its surface does. `ready` then asks again what tells of light in a pose, and wants the looks in motion seen anew.

Weights changed are shown before and after in the pose where it is seen most, in the colours of `rig`: grey is well, yellow at the limit, red
at twice it. More yellow after than before: `undo=1`. A smoothing takes one place's fault to the next: `rig zebra since=file` after it.

**Quads.** The user changes meshes by hand: selects a loop, moves an edge, extrudes a row. So leave quads in rows that run on, not triangles, and end
the work on a mesh with `quads all`: it joins triangles where nobody sees it, never over a border of colour, plane or part or a sharp edge, never
where a joint would fold the quad, the same on both sides, and takes out the edges and points nothing needs any more; a named corner stays, here and in `thin`. The answer says what was left and
why; a triangle beside a slanted border of colour stays. `check` says when many could be quads.

    edit zebra do="quads all"
    edit zebra do="quads part:saddle bend=15"         also pairs bent so far, though it shows
    edit zebra do="quads part:crate flat=0.001"       points may move a millimetre so that the quads are flat; it says how many did

**Fewer rows in an island**, only where the user asks for it, never as a habit; tried on a copy, `rig zebra_less as=zebra` and `check zebra_less as=zebra` judge that by zebra's clips and neighbours. `thin` takes whole rows out of what it is given, as
long as nothing moves by more than 2 mm without them, outlines and borders included, at rest, in every frame of every clip the mesh plays and in its test
poses; quads stay quads, both sides stay alike. Rows are judged together, so what it says holds for all that went: *6 rows of 14 out, 112 faces are 64, most
1.7 mm in dive:40*, and what stays, over which bones and in which frame it would have shown. A clip that could not be read is named: it was not looked at.
How many faces a plane needs is told by how much it bends in motion and how deep it is at rest; the number of different weights in it is a fair first guess,
how far its bones travel is none. Rows subdivided for soft shading are seen by nobody where a plane has one normal. The border keeps its points; with `border=on` those of
open edges go too. It never leaves the faces it is given: for a row round a limb name all that lies round it. The picture shows the island before and after, at rest and in the frame where it
moved most; `undo` takes it back. `look zebra density=idle`
colours the body by the share of each island's faces that move nothing, with a list, the most first. `thin all keep=joints` does it in one call: the rows in a joint's fade stay, whatever the measure says, for a
clip nobody has made yet may bend it further.

    edit zebra do="thin plane:shin_* border=on"       round the leg: every plane of it
    edit zebra do="thin plane:back rows=along"        only rows along its longer side
    edit zebra do="thin plane:shin_* border=on to=120"    no further than 120 faces; within=0.001 is stricter
    edit zebra do="thin all keep=joints"              the whole body, but for where its limbs bend

## Steps: every step of an edit, with all it takes

In brackets what may be left out; `both=on` does the other side as well, on all but `mirror` and `set`; of what is named on both sides one goes as told, the other as its mirror image.
In an option `+` stands for the space, between names of one kind for "or": `like=plane:a+plane:b`.

- `move <what> by=x,y,z`, `by=0.01` (outward), `to=x,y,z`; `[soft=0.08]` takes what lies so near and hangs together with it along, less with the way (with `by=0.01` each its own way out); `[in=all|<faces>]` also what lies over or under it
- `rotate <what> by=x,y,z` in degrees, `[about=x,y,z]` the place it goes round, else its own middle; `[back=on]` with the same `by=` and `about=` undoes it
- `scale <what> by=1.1` or `by=x,y,z`, `[about=x,y,z]`, `[soft=0.15] [in=]` as in `move`
- `extrude <faces> by=0.02` outward or `by=x,y,z`; `[wall=lapel_edge] [top=lapel_top]` name the planes its sides and what is lifted become, borders sharp
- `colour <faces> [gradient=name] [tone=0..1]`; `tone=+0.1` lighter, `tone=mean` each plane its own mean, `tone=match` with `gradient=` as bright as it was; `[except=eyes,bone:Jaw]`; `sheet=concept.png` each plane as that sheet has it
- `delete <faces>`; `delete loose` the loose vertices, those in no face; or `delete bone Swing_A,Swing_B*`: bones of its own, also those an approved mesh left you; one on which something hangs, or that a prop, a clip, the ragdoll or a setting names, stays and the answer says why; or `delete swing Swing_A*,thigh_l`: rows and bodies of its `swing`. `flip <faces>`, `shade <faces> smooth=on|off|angle`, `sharp <faces>` (their rim), `soften <faces>`, both also `edges=3-4-5,8-9` (these edges, by their vertices' numbers), `part <faces> to=name`
- `cut <faces> across=x at=0.1`, or `line=x,y,z:x,y,z:x,y,z [view=front|40/10]`; `[through=on]` also what is turned away, `[snap=0.004]` a corner so near is taken for on it (drawn: 4 mm on a body; across: only when told); drawn, such a corner inside a plane goes onto the line, one on a border stays (`straight`)
- `straight <faces> corners=x,y,z:v12:brow [view=]` their border, from place, vertex or named corner to the next (so `line=` too); `straight border=vest_chest/coat_front corners=..` the one between these two planes alone (`[moves=coat_front]` only that one's points, where the two have their own). Without `view=` seen from the front, at the side from the side; a place off the border means its point nearest as seen
- `fill <faces> [to=name] [gradient=] [tone=0.6|+0.1]`, else as what lies round it; of several, an unseen one whose edge would draw a line stays open and is told, `[buried=on]` closes it too
- `weld <what> [within=0.0005] [weights=mean|first|<a part or gradient>]`; `weld along=lapel_edge/lapel_top within=0.004` the points of that border alone, each with its nearest. The two sides of a thin wall stay two: what is left is told, why and where
- `join <faces of a piece> to <faces> [within=] [moves=first|to|both] [weights=mean|first|to] [seam=sharp|soft]`; `[open=on]` where the edge closes nowhere on them: what lies along theirs is joined, the rest stays open
- `tuck <points or faces> behind <faces> [by=0.001]` a row, or the open edge of these faces (of two feet both), laid so far under another surface from inside, `[soft=0.03] [in=]` as in `move`; `[clip=run:12]` what of them comes through in that frame, laid back as it is there. One that lies over 5 cm off (3 % of a tall mesh) is refused and named; `far=0.3` if it is meant
- `bridge <faces>|edge:x,y,z to <faces>|edge:x,y,z [name=] [gradient=] [tone=]`
- `quads <faces|all> [bend=20]` degrees between the two, though it shows, `[flat=0.001]` metres its points may move, `[rows=keep|all]` leaves every edge between quads there or takes those out too, `[polygons=on]` faces of more than four corners
- `thin <island|faces> [border=on] [to=120]` faces left, `[within=0.002] [rows=along|across]`; `thin all keep=joints` the whole body, but for the rows in a joint's fade
- `mirror <faces> [across=x] [replace=on]` takes away what is there: of a whole side of a part the whole other side, of a piece what lies opposite it. A piece by itself goes onto the bones there where the two sides' differ (`[bones=on|off]`)
- `take <faces there> from=zebra` a part of another mesh, named as there, with its planes, tones, borders and weights, set on the same bones here; `[over=<faces here>]` away with the old one,
  `[scale=1.1|fit]` larger, or as each bone is longer here, `[gradient=]` for colours this palette lacks, or all of it where it lacks none, `[part=]`. `last` is what came; the answer names what is open on both sides and the step that closes it
- `plane <faces> to=name [gradient=] [tone=0.6|+0.1|mean]`; without `to=` closes their planes' borders again; `by=island [to=name] [tone=mean]`; `by=direction to=name` the islands that cancel out, split into name_up, name_front ..; `like=<mesh> [within=0.001] [tone=keep]`
- `border <plane>/<plane> to=LeftForeArm|LeftArm@0.9 [both=on]` where the two meet round a limb, on the row of edges there; `sleeve_*/sleeve_low_*` each two that fit
- `add <corner> <corner> <corner>.. [gradient=] [tone=] [part=] [turn=keep]` as told and not as its neighbours face, `[diagonal=1-3|2-4]`
- `corners [new] [on=Bone|surface] [lift=0.006] name=x,y,z ..`, with `new` a name that is there is refused; or `corners head.form` and `planes head.form`, out of a file; `planes [part=] [gradient=]` for all that name none, `[add=on]` beside the plane's faces, `name=corner,corner,corner:gradient/tone ..`, a corner also a vertex there is, `v12`
- `tube along=x,y,z:x,y,z|LeftArm,LeftForeArm rows=0.1x0.08,0.09,0 to=name gradient= [sides=6] [tone=] [ends=open|closed|start|end] [on=Bone] [turn=degrees] [part=]`
- `band <bone>@0..1 wide=0.06 to=name gradient= [off=0.006] [turns=1] [step=0.04] [sides=8] [tone=] [part=]` round a limb, `step` from turn to turn; `band along=x,y,z:x,y,z wide=0.034 [off=0.01] [step=0.03] [over=<faces>] [ends=open] [hang=off] [fade=0.1]` flat on the body by these places, `step` from row to row
- `profile <faces> x=0.9:0.14,1.1:0.17 [z=..]` so wide from the middle at each height, on one curve
- `rows <tube> [by=2] [round=on]` so many rows out of each, on a curve
- `hem <its outside> longer=10 wider=3 [even=on] [from=0..0.95]` a sleeve, a trouser leg, a skirt in centimetres along the limb and off it: `guide garment`
- `cloth <faces> off=0.015 to=name [edge=0.008] [gradient=] [tone=] [lining=dark/0.2] [part=]`
- `split <faces>` the bent ones among them, over the line across that lies furthest out
- `thicken <faces> by=0.01` (a face bent by more than 1 mm is split, alike in both layers, and told) a back so far behind it, `[rim=0.03]` only so deep from the open edge, `by=-0.01` grows forward; `[gradient=] [tone=]` the back's; `[wall=] [back=]` their planes, borders sharp, those of before replaced
- `weights`: all of it in `guide weights`
- `bone name on=Head at=x,y,z to=x,y,z`; the same name again moves it
- `swing bone <Name or Name*> rate=1.6 damp=0.4 most=70` how a bone swings: to and fro a second, 0 for ever to 1 back without passing its rest, degrees at the most; `[weight=0.7]` hangs down when the body tips, `[follows=1]` of the body's movement, under 0 (to -1) ahead of it, `[thick=0.03]` its own radius, `[past=thigh_l,arm_l|+thigh_l|-arm_l|none]` the bodies it stays out of, `[firm=on]` also where a pose takes its rest into one, `[hinge=1,0,0]` a jaw, `[drawn=x,y,z]`. What isn't named stays; the first row that fits a bone is the bone's. `swing body thigh_l on=LeftUpLeg [from=x,y,z] to=x,y,z radius=0.085 [pushes=on]`: a capsule from the bone's head, along the mesh's axes at rest; `[both=on]`
- `set [island_normals=1] [smooth_angle=30] [shading=own]`

## Clips: finding, making and changing one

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
    clip zebra:chop do="natural arm_r 14..22"                          an arm no person has, back to where recorded ones are (`guide people`)
    clip zebra:* from=lion                                                 every clip of another mesh; zebra:walk,run some of them
    clip zebra:*                                                           which of them loop, and which would and do not say so (do="loop on")

- `loop` looks for the end that is most like the start and spreads what is left over the last part. *closed: ... was 40 cm off* is too much to
  hide: take the `cut` it names, or another start. `in_place` first when it travels
- `layer` over a loop takes as many rounds of both as fit. A hard line at the waist: grade it, `from=Spine:0.3,Spine1:0.6,Spine2`
- `plant`: a foot that stands stays there, one in the ground comes out of it, the leg bends for it; what plays once ends with a foot where it began, if it was within 3 % of his height. After `join`, `layer from=Hips` or a closed loop
  when *slides* is among what was newly broken. In a `join` a foot that stands elsewhere afterwards steps there by itself
- another skeleton's clip sits wrong: `source=true` shows its own skeleton above this mesh and says how far off the bones are. `fit="align=build"`
  leaves back, neck, hands and feet the posture they rest in here, `fit="feet=fk"` lets the legs turn as they do there; `keep=` and `aim=` name single bones
- a clip that plays once, laid over a loop, makes the whole play once; `loop` after it makes it go round
- a shorter or faster clip has the same keys; `mirror` changes the markers' names as well; `travel` and `in_place` turn into each other.
  `in_place` also puts the body back over its spot, a loop by its middle and what plays once by its start, and says by how much
- keys the user set on the clip in the editor stay and move along with what is under them, also when they set another one before you save;
  the answer says which had to go
- *newly broken* is what `check` finds in it and not in the one before. *nothing broken* is not *it looks good*: see the sheet, above all the moments called `closing` and `joined`

## Poses: poses in words

**Poses in words.** `pose` sets a few joints at a few moments; everything it does not name goes on as the clip has it. Copy the one that is nearest:

    clip zebra:wave from=idle do="pose at 0.4s | hand_r to Head -0.3 0.1 0.15, palm ahead, fingers up | head lean right 5 | at 0.6s | hand_r to Head -0.45 0.05 0.15 | at 0.8s | hand_r to Head -0.3 0.1 0.15 | at 1.2s off"        a gesture over an idle
    clip zebra:guard from=idle do="pose at 0.5s | hand_r to chest -0.1 -0.2 0.25, palm left, fingers ahead | hand_l on staff | chest lean ahead 8 | at 1.5s hold | at 2s off"        a hold, both hands on what the right one has
    clip zebra:throw do="pose at lock over 0.15s | chest turn right 20, lean back 10 | hand_r by 0 0.05 -0.1 | at release off"        one moment mended
    clip zebra:sulk from=rest do="pose at 0.4s | hands on Hips out, fingers down ahead | hips by 0.05 -0.03 0, lean left 4 | head tip down 15 | at 2s hold"        a clip of its own
    clip zebra:shrug from=rest do="pose at 0.15s hold | at 0.5s over 0.35s | shoulders up 28 | hands to Hips 0.42 0.3 0.18, palm up, fingers out ahead, open | elbows down back | head lean right 18, tip up 5 | at 1.2s | shoulders up 24 | head lean right 20 | at 1.75s off; uneven; settle"        elbows bent, both hands open

- `|` is a new line; a longer one goes into a file: `do="pose zebra/wave.pose"`. `at` takes `0.4s`, a frame (`12`) or a marker the clip has (its answer lists
  them); `hold` is the moment before again; `at 12 off`: from frame 12 on it is the clip again, and on its way there from the moment before. So one moment mended
  up to a release that has to stay: `at release off`. A part says only what changes, the rest of it stays as the moment before had it. `hand_r off`: that one alone
- three numbers are metres to his left, up, ahead: his right hand is at a minus. `to Head`, `to chest`, to any joint, socket, the other hand: from that joint's middle
  to the wrist, so a palm at the brow is `Head -0.15 0.05 0.15` and not at its height, and further out where he wears a hood or a helmet (`-0.24 0.08 0.2`);
  `by`: from where the clip has it, turned with the chest if that is posed, and with from=rest that is where the mesh was modelled, arms mostly out: take `to` there;
  `on Hips out`: the palm on the body's surface that way. `feet to ground`: flat on it where they are; `to ground 0.2 0 0.1`: the ankle from under the hips, 0 up is standing;
  the same words at a later moment are the same spot, though the hips have shifted a little meanwhile: a foot named so at the start and at the end ends where it began
- a weapon the game puts in his hand: `held="sword on RightHand"` for one call of `clip`, `look`, `check`, `compare`, or art.cfg `[held]` for good; then it is seen, judged and
  named like his own, `hand_l on sword`
- on what is held: `hand_l on staff` finds a place beside the other hand. `on staff 0.2 up`: 0.2 m along it from the hand that holds it, towards its end that is up; `palm up`
  or `palm down` then says from which side: up is from below. How the thing itself lies is up to the hand that holds it, it runs across the palm out at the thumb: `palm down,
  fingers ahead` has it across in front of him, `palm left, fingers ahead` (the right hand) upright. A few degrees off: `fingers ahead 25 right`. Then lay the other
- a hand goes straight to its place. Where the thing itself, a head or a hat is in that way, give it a moment beside it first: `at 0.35s | hand_l to chest 0.2 0.1 0.24, palm down | at 0.7s | hand_l on staff`.
  `check` says when a hand or its forearm goes through what the other one holds; fingers it does not look at: see the frames on the way (`shots=`)
- `palm`, `fingers`, `elbow` belong to a hand, `knee` to a foot, each with a direction: left right up down ahead back, out and in for what there are two of; two of them
  are half way between; `down 40 ahead`: from down 40 degrees towards ahead. `open` is his hand as at rest, `fist 0.15` nearly flat, `fist`, `grip`, `point`, `thumb`.
  `hands`, `feet`, `arms`, `elbows`: both, the first number outward
- `hips`, `chest`, `head`, a foot or a joint's name: `turn left 15`, `lean ahead 5`, `tip up 10` (chin, toes), degrees on top of the clip; `head = turn left 15` from rest,
  `foot_l = tip up 0` level. Enough to be seen: a chest 10 to 20, a head 10, `shoulders up 8`, 28 for a shrug. `arm_l points down 40 ahead`
- a blow, a stamp, a throw: `at contact hit | hand_r to chest 0 0 0.6`. The arm it names (without one the leg, or what of the trunk) is fastest as it gets there, where a
  moment else is slowed down into, and so are the chest and the hips named there. After it `hit stop`, the default, stands there as at a wall, `hit through` goes on past
  it and comes back, `hit back` springs off it. No `follow` after it: he would stop before it lands. `marker hit=12` there, and `check` knows it for a blow
- it comes in over 0.2 s, a hand from the hip to the head better over 0.4 s (`at 0.6s over 0.4s`, or `over 0.4s` first for all), the joints one after the other; `follow 0` first: all at once
- it lays keys the user sees and moves in the editor's timeline, on top of the clip. Run again its own give way, what the user changed stays and is
  named (`anew` at the end: lay it all again). `pose second: at ..` keeps two apart, `pose off` takes it away
- parts that go at times of their own, over each other: a `track` each, with its own moments, the body first and what it carries after it:
  `pose track body | at 0.3s | chest turn right 30 | at 0.8s off | track arm | at 0.45s | hand_r to Head -0.2 0.1 0.1 | at 1s off`
- *short of its place*: bring the chest or the place nearer; a centimetre or two nobody sees, but the elbow is locked straight then. How big he is: `look zebra`, its height
- a clip there is, as such words, to read, change and play again: `clip zebra:cheer words=cheer.pose`, then `clip zebra:cheer2 from=rest do="pose cheer.pose"`; with
  from=rest the clip is as long as its last moment. To hold one longer, put as much onto every later `at`. A stretch of many moments a little higher: leave the text and lay
  a second one over it, `pose higher: at 0.4s | hand_r by 0 0.05 0 | at 0.8s hold | at 0.9s off`. Beside the old clip: `compare zebra clip=cheer2 with=cheer`

## Lively: a clip that is dull or weighs nothing

**Dull though nothing is broken.** Typed poses, everything arriving at once, stopping dead. Two or three of these, in this order; look after each at every second
frame of what changed (`frame=10,12,14,16`), for the sheet shows only a few moments:

    clip zebra:cheer do="follow; settle arm_r; uneven"
    clip zebra:kick do="windup leg_r contact; sharpen contact"

`follow` joints arrive one after the other, `follow trunk by=2` hips and chest that many frames before the arms (a blow whose hand is as soon as the body: *order*); `windup [chain] [moment]` back before it goes; `settle [chain] [moment]` past its mark and back; `sharpen` and
`soften <moment>` quicker or slower round it (`length=free`: the whole may change); `push` the poses further out, `by=0.8` held back; `uneven` one arm later
than the other; `breathe [12..40]` where he stands still. Chains: hips, spine, neck, arm_l, arm_r, leg_l, leg_r, none is the whole body. `by=` is how much: frames for
`follow` (1) and `uneven` (2), a share of the way for `windup` and `settle` (0.15) and `sharpen` (0.4); a motion that is quick already takes half of it. Feet that stand and
two hands on one thing stay. He freezes between two moves: a small beat there, `pose at 0.57s | hands by 0 -0.12 0.04 | chest lean ahead 10 | head tip up 8 | at 0.72s off`. `settle` without a moment takes one arrival, the fastest that has room after it: name others, `settle 0.4s`. `hinge` rolls thighs and
upper arms so that knees and elbows bend the way they are made to, no joint moves: `clip zebra:* do=hinge` for all of them.

**No weight.** `clip zebra:jump do=weight`: the hips sink before he is off, feet, knees, hips, chest and head take the landing up one after the
other, deeper the higher the fall; in the air his middle goes along one arc and a flip turns about it, faster curled up; before a foot lifts he is
over the other one, and his hips go against big arms. The clip stays as long, the jump as high, off and down when it was, each jump by itself; the answer names the frames of each,
and how many more a body would need where there are too few. A clip the game lifts, or one that begins on the ground as he lands: `weight off=6 land=contact fall=1.2`
(metres). How heavy he is stands in art.cfg `[mass]`, `ogre* = 2.2`, or `mass=2.2`: deeper and slower, below 1 light and springy; `follow`, `settle` and `windup` take their
measure from it too. A big heavy man out of anybody's hop: `do="push by=0.75; weight mass=2.2"`, for `push` below 1 is what makes the arms and the jump smaller, and `weight` leaves that as
high as `push` made it. It names what it took for a hop: one so low that he might be on his toes needs its own `weight off=7 land=15` first. Arms still over his head, or two
hops with no time between them: `pose` last, `hands by 0 -0.3 0` in the air, `hips by 0 -0.07 0` between, then `plant`. Then the steps for a dull clip, `pose` after them.

## Ready: when a mesh or a clip is finished, and what the game's tests ask of it

`ready zebra` is the end of every job: it goes through all there is to ask (what is broken, at rest, in its clips and bent into test poses; its faces; its rig;
planes that are not one even tone; what the game needs of it; its clips; triangles that could be quads; what is unlike the approved ones) and through what no number tells, each a row to look at.
The first run of a character with ninety clips takes about half a minute; the next asks only what has changed.
It goes through every clip by itself, where `check zebra` looks at the eight poses that show most, and tells a place once, with the clips it shows in.

- what a kind of row means and how it is mended: `guide rows`
- a row is **open**, with the step to try; **to look at**, with the call for its picture; or gone: mended, accepted or seen. There is no score. `list=true` reads it out
  without a run, `since=HEAD` tells only what your own change brought (*nothing worse since*, *WORSE since*: no word on the whole)
- mend it: that is what a row is for. What is there once and stays has a reason: `ready zebra accept=rig.Hips why="the seat of the trousers is one plane, and creases" by=Ada`.
  One row at a time, in words that are true of that place; "the others have it too", "small" and the same words twice are refused, or read by the judge, who
  gets every reason (MeshConvert `judge`). It comes back when the fault has grown by a quarter or its clip has changed.
  Not every row is its maker's to accept: `guide word`
- a look: make the picture, look at it whole and close, and say what is to be seen: `ready zebra seen=look.far saw="known at 35 m by the two buns" picture=far.png by=Bea`.
  Several that one picture can show, a clip's three, stand under the list with one call for it: one answer for all, `seen=look.tells,look.heavy,look.small`.
  While a row is open the looks are one line of names, for each edit asks them anew: their calls are in `list=true`. Many answers are one call, also over several meshes:
  `ready zebra answers="rig.Hips = why; look.far = what is seen"`, `ready zebra,lion answers=answers.txt`, a line each, `zebra look.far = ..`; one that is refused and none is written.
  A look ends when what it is about has changed, the mesh, for `look.teams` the dresses, for `look.sheet` the drawing's lines; not because the tool asks more by now or by
  another rule. Only where it asks something else is it to be made again, and the row says so: *asked otherwise since*. Whoever made it is no good witness: it is written down when maker and witness are the same as far as git knows it
  (the branch the mesh was changed on); two names in one checkout it can't tell apart. Have it looked at by somebody who didn't make it
- many rows of one kind: `ready zebra mend=light` (or `quads`, one row by its name, `light.bent:3`, several with commas) does the steps they name as one draft, `edit zebra undo=1` takes all of it
  back. It says what was open before and after and what got worse; a step that doesn't mend its row, leaves stairs in a border that whole columns don't end, or after which the whole body has more planes that aren't even or more unclean borders, is put back and the row named. Look at it: `compare zebra`.
  Only the parts those rows are of are asked before and after. It answers after some 20 s (`within=60` gives it longer) with what it has mended; its last line is the call that goes on, which tries nothing again that has failed
- of a job on one place: `ready zebra rows=shoulder,LeftArm`: only the rows with such a word in their name or text, the others counted
- a plain `ready` changes nothing in the sources; what it worked out stays in the tool's own folder, and the next run is quick. `zebra.ready` beside the mesh (a clip's:
  `run.zebra.ready`) is written by `accept=`, `seen=` and, at the end of a job, `ready zebra keep=on`: a line a thing, commit it with the mesh. Where it is there, a plain run
  writes it only when a file it goes by has changed or a row is open, seen or accepted that was not, or the reverse: not for a step of the tool alone, by which `kept=true` stays as it was. Two branches' files merge line by line

**A clip**, `ready zebra:cheer`, is asked the same way: bones, limbs through him, ground, weight, life, fit, skin, light, the running game, eyes.
A draft is asked as it stands, before `save`.

- first the open rows, the worst on top: bones and `through` before `plant`, for a turned hip moves the feet, and `weight`, `follow` or `settle` last. Then `ready` once more
- then the advice, *weight* and *life*: numbers recorded people keep to. Mend what one sees in the film too; `accept=weight why=".."` for a game's quick blow, or for good
  `[motion robot:*] dull = thrust, still`. *Not judged* is no pass: look, or give what is missing, `[skeleton horse*] limits=`, `feet=`
- `through.deep`: a hand deep in a leg. What the game's code lays over another, a throw in a leap, is in no clip: draft it, `clip zebra:try from=leap do="layer throw from=Spine1"`,
  and ask that, `ready zebra:try rows=through`; or a take of the game
- a clip many bodies take from their parent is looked at once, on the mesh whose clip it is: `ready okapi:cheer`. `ready zebra:cheer`, of a body that shares it, asks only what
  this body makes of it (joints, limbs through him, feet, balance, fit) and tells what is so here and not there: no looks but for what a measure says is clearly otherwise.
  Where its skin breaks or light runs `ready zebra` tells, each place once for all clips. `ready *:cheer` asks them all: on whom does it
  break? Mend it for that one by a clip of its own, `clip zebra:cheer from=cheer do=".."`. The row `clips` of `ready zebra` goes by the same: its own clips, and the shared
  ones with something open on it. Whoever weighs otherwise (art.cfg `[mass]`) is one look for them all, `others.mass`, there too; where the
  game's code makes it heavier itself, `[motion okapi:*] mass = game` answers it for good
- what no file says of a new clip, art.cfg does, `[motion zebra:cheer]`. Always: `from = idle`, `to = idle`, what plays before and after. Where the game's code says so: `length = 1.2`,
  `speed = 3.2`. Where he touches something: `touch = hand_r Head 0.6s..1.2s`; what the code puts in his hand: `holds = ball 0.22`, bone and width. `apart = 12` where the game plays
  what lies before and after that frame apart. `take = moment:cheer` when the game can film it. Its moments, as `contact` and `release`, are markers in the clip
- the looks, each by its own call, by somebody who doesn't know what it should be. `look.tells`: say what he does and feels before you read the name. `look.heavy`: at full speed, then at a
  quarter: what pushes, what gives, what comes last. `look.small`: at the game's distance, are the outlines different ones. `look.changed` (`since=HEAD`): is it better, was anything lost.
  In `saw=` stands what is to be seen, "he sinks before he leaps, the arms come after the chest", not "looks good"

**In the game's own tests**: art.cfg `[ready] meshes = zebra, lion*` names what has to be ready, `clips = zebra:*` the clips; begin with one that is, and add the next when it is.
`art.cmd ready kept=true` then goes by the kept files alone, in a fraction of a second and without a picture: exit code 0 when all are, 1 with a line for each that
isn't, has no file (with the call that writes it: `ready zebra keep=on`), or has changed since. What only this game can ask are rows of its own: `[ready mesh zebra*] bat = look: he holds the bat by its grip | look {mesh} clip=hold`,
`hands = run: tools/hands.cmd {mesh}` (README). A mesh is judged in poses, by `look`;
a row that needs the running game is looked at once, at the end.

## Rows: what each kind of row of `ready` means: light, borders, patches, quads, creases, rig, needs, tool

The name before the dot is the part that asked. How rows are closed: `guide ready`.

- `light`: its steps part a plane along whole rows of quads where there are any, so after `quads all`. None of them begins a border down the middle of the body where both sides
  are alike, a seam down a face: a place that would need one is `light.middle`, to be looked at. Where there are no such rows it is a drawn line, `cut island:.. line=`, and whole
  faces only where no line does it without slivers
- `light.parted`: an island that fell apart since the last commit. Open where a part is not even at rest, its light runs further in the clips than it did in that place, its border has a hole or slit, or there are
  more parts than its form has planes; else to be looked at. One parted along the lines `check` told has no row. `check since=` says the same: `fell apart` is a fault, `parted` none
- `light.folds`, only with `[mesh] island_weights = mean`: a plane that goes over a joint and turns as one, so that in a tenth of the moments or more over half of it looks 45 degrees or more off its light. Its step
  draws a border at the fold, between two bones; where none is enough it is to be looked at, and wants smaller planes there. `check` begins with the same planes
- `borders`, as `check` tells them, to be looked at: *goes in stairs*, down one column of faces, a face aside, on in the next; *has a tooth*; *a point of it lies off the line of its
  neighbours*. The step gives the few faces to the other plane that make one column run through, or lays the point straight. A corner, a zigzag, a hem that bends are not told; beside an earlier
  mesh (`since=`, `edit`) *a notch* in a hem is, that the other side's has not. *A hint*: a border that ends a face beside where it was going
- a border that *goes in teeth* or *in waves since* an edit, its points out of line by turns where the limb bends: `edit`, `rig since=` and `edit try=` say so: worse whatever
  the number says. The step was tried; those that none mends are one line, those hardly seen another (`all=true`: each)
- `patches`: a few faces of one plane that lie among another of the same colour and face its way, so that the border runs in and out: `plane faces:.. to=` for each. To be looked at: a border may be meant so
- `borders`, *lies in scraps*: a plane in many single faces among others that look the same way, a zigzag over one form; the step gives it the faces it all but goes round
- `borders`, *an open slit*: a gap of a few millimetres, long and thin, where two parts meet and what is behind shines through; the step fills it
- `quads.rows`, once the triangles are quads: how many faces `thin all keep=joints` would take out, and where most. Only advice: rows may be there for what the game does with them
- `creases`: an elbow or a knee drawn into the shade or between two planes, and the skin folds elsewhere: how far off, and the `move` that lays it there. A border of two colours
  near the joint, a sleeve's, is only to be looked at with the limb bent
- `creases.fold`: an elbow or a knee whose skin goes over a quarter of the limb's width beside the joint, and the step for it; then `rig zebra since=file`
- `rig` has one row for what lies at one place, however many points it is, and a step only where one mended it on a copy: *1160 -> 610 cm2
  past the limits round it*. That is the mesh's own, or `from=` an approved body that has the joint better; *which it opens a little more*: look at the joint bent before you keep it.
  It tells more than a row does: `rig zebra all=true`. A place in a test pose the game's clips come near is open like one of theirs; one they never come near is to be looked at,
  and so is what the approved ones do as well: `rig` calls that the clip's
- `needs.mix`, `needs.reach`: corners that hang on bones the game doesn't let share them, or that a bone holds farther from its joint than the game allows; any share
  counts. The limits stand in art.cfg, and `check` and `ready` ask them of every mesh of that section: `[needs] mix = LeftArm.. | * within 0.17 of LeftArm`, `reach = *Shoulder 0.17`. Off without them
- a place that opens in motion alone tells its cause at rest, where there is one: `rig.loose`, points of two edges that lie on each other and part, with the `weld` for them
- a cloth or a lining that *folds inside out* in a pose, in `check why=true` too: the share of a bone jumps from one row to the next, *by 0.35 in 55 mm*. The step lets it rise evenly
- a hole names the open edge behind it (`check` with `why=true`), *what lets one in*, and the step that closes that: not the faces in front. All looks into
  one opening, a wide sleeve's, are one place, with their number; a missing face is its own
- `raised`: a border round a shoulder that is clean at rest and goes in teeth where the arm is highest or widest, in `check` too, with the clip and the frame. Its points hang unlike each other from one to the
  next: the shares of arm, shoulder and chest have to change evenly along the seam and across it. Sound shoulders have two teeth at most, five or more where the seam bends at rest
- `twist`: each joint by itself turned about its length and bent both ways, a third further than its clips do it, in `check` too: *pinched to 38 % of its width*, or the share of
  the skin round it that is stretched, squashed or wrung too far, told where it is a fifth more than on the worst of the approved bodies bent the same way. The poses
  are a clip of their own: `look zebra clip=twists`. `twist.look` is all joints near in one picture. `check` tries its steps with `why=true`, `check changed=true` leaves the test out
- `ends`: feet, ankles, toes and hands, in `check` too. *A splinter*: a plane like a needle from the joint out over the foot. *No corner at its joint*: planes of the shin run on into
  the foot, so nothing shows where the ankle is; the step makes what lies below the joint planes of their own. *Toes .. pieces of their own*: to be looked at, with
  the approved ones that have them so. *A strap ends in the air*, up to 4 cm before what it runs at; the step moves its end there. `ends.look`: a foot and a hand near
- `swing`: what hangs on bones that swing, held against the body's own limbs, in `check` too, in every clip and with `check zebra clip=<take>` in a take of the game: *what hangs on Swing_Cloak\* goes
  through the left thigh in run, frames 23 to 34, 4 cm deep*, from 2 cm on, a picture from the side it lies on, and with `why=true` the step that was tried on a copy: a body on that limb, the row that stays
  out of it, firm, thicker, more way to go. In its clips alone: the game's blends, dashes and knocks take it up to twice as deep. `check zebra pushed=0,0,-20` has him at that speed at once, metres a
  second along the mesh's axes, as each clip begins, `drawn=1` turns the rows with `drawn` as the game does, a take has it all. The bones swing by the mesh's own numbers, its `swing` (docs/MeshFormat.md, "Swing"), at 60 frames a second as in the game. Bones named so without numbers are seen
  as if they stood still, and it says so: write the game's into the mesh, `swing bone ..` (`SwingRig.Authored`). `since=`: a row that only one of the two has goes for both, and is named
- a plane that *faces no way as a whole*: the walls round a small drawn-out triangle, a cap's rim, however small: their ways cancel out and each has two tones. The step marks the edges between them
- `light.round`: it has no `island_normals` where the approved ones have, so nobody asked whether its planes are even. `check` says so in its first line
- `tool.<part>`: the tool itself failed there, which says nothing of the mesh. Nobody can accept it and it is asked again at each run; the trace is in `.noz/art/log.txt`, for whoever
  keeps the tool

## Word: whose word closes a row of `ready`, and what was let stand of the light

- What the test of the project's mesh files refuses (a bent face: `split`) nobody can accept. A plane off its light (`light...`, `smears`) that is new or worse than in the last commit
  is accepted by somebody who didn't make it, never by its maker. Any other row by anybody, with a reason.
- The last commit is, on a branch, the one the branch began at: committing your own work makes it no older. A mesh that commit doesn't have is held against nothing:
  there its maker may accept what the test lets pass, and it stands in the list below.
- What was let stand: `ready accepted=light`, over all or `ready zebra_* accepted=light`: every accepted or seen row of a plane off its light, the worst first, whose word it is and whether its
  maker's, why, and near: where it is, as it is, and each face in its own light. A mesh that has changed since it was asked is named: `ready` it first. For somebody who didn't make them; beside each is the call that takes it back, `ready zebra back=light.bent`: the row is open again.

## Show: before you show it to the user

1. `check` it: what is broken in any style, and what is unlike the approved ones of its kind. A place it names goes into `look` as it
   is: `close=near:...`. Unlike is no fault, but know why. What was there before and is accepted: leave it.
2. Look at the picture yourself, whole and close, from the side and from below as well as from the front (`shots` has them on one sheet). What was sent back in this
   work before was seldom broken; it was seen from the front only, at rest, and not beside its neighbours.
3. `look` it beside two or three that are approved.
4. In a clip or two, when it has bones: necks, shoulders and hips open there and not at rest. `rig` finds the poses; look at its furthest
   ones yourself. A clip of its own: `check zebra:run`, which finds an arm in the ribs as well, then `look` beside its neighbour.
5. `compare` it with the version the user last saw. If they liked something there, it must still be so.
