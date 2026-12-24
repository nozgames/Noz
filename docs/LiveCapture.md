# Live capture: a tracker posing the mesh editor's character

A webcam motion tracker on the same machine streams a performer's pose over the VMC protocol; the
mesh editor receives it, poses the open character as it comes, and records takes as native clips.
Code: `src/NoZ.Editor.Graphics3D/Live/` and `MeshEditor.Live.cs`; tests:
`tests/NoZ.Editor.Graphics3D.Tests/Live/LiveCaptureTests.cs`.

```
tracker (XR Animator, TDPT, ...)  --UDP 127.0.0.1:39539, OSC-->  VmcReceiver  (its own thread)
    --> VmcFrame (the stream's values as received)  --> LiveRetarget (onto the rig)
    --> MeshPose live source  --> skin, items, props, sockets, effects  (the editor's view)
    --> Record: LiveTake  --> <staging>/mocap/<body>/take_NNN.anim + .json + .vmc
```

Nothing here belongs to one game: any rigged `.mesh` with humanoid joint names (Mixamo's, Unity's,
UE's, `upperarm_l`...) takes a stream.

## The stream

VMC is OSC 1.0 over UDP. The receiver (`VmcReceiver`) binds **127.0.0.1 only** (no firewall
prompt; a tracker on another machine can't reach it), default port 39539, and is **off until
LIVE is turned on**. It is a plain `Socket` on a background thread, not the engine's
`UdpTransport`: that one is polled from the game loop and frames its own packets, while VMC
datagrams are bare OSC whose arrival times should not depend on the editor's frame rate (the
editor slows down when idle).

OSC as read (`Osc.Parse`): a packet is a message (address, `,` type tags, arguments) or a bundle
(`#bundle`, an 8-byte time tag, then elements each a big-endian int32 size and a message or a
nested bundle, 8 deep at most). Strings are NUL-terminated and padded to 4 bytes; int32 and
float32 are big endian. Tags read: `s f i` (and `S d h t T F N I`); an unknown tag ends that
message's arguments. A bad packet or element (truncated, a size past the end, no NUL, a short
argument) is counted (`parseErrors`) and skipped; nothing throws.

Messages used (everything else, `/VMC/Ext/Blend/...` included, is counted and ignored):

| Address | Arguments | |
|---|---|---|
| `/VMC/Ext/Root/Pos` | `"root" px py pz qx qy qz qw` | the avatar's root |
| `/VMC/Ext/Bone/Pos` | `<name> px py pz qx qy qz qw` | a bone, local to its humanoid parent |
| `/VMC/Ext/T` | `<time>` | the sender's clock (seconds); commits the frame |
| `/VMC/Ext/OK` | `<loaded> ...` | commits the frame |

**Frames.** Messages build one pose; it is committed at the end of a bundle that brought any, at
`/VMC/Ext/OK` or `/VMC/Ext/T`, or when a bone comes again before either (a sender of single
messages). A sender that splits one pose over several bundles shows as several frames a pose (each
complete: a bone not in a bundle keeps its last values); the log tells. The latest frame is what LIVE shows; the last 256 are kept in a ring (Calibrate
averages them), and while recording every frame is kept with its arrival time. Bone names are
Unity's `HumanBodyBones` (`HumanoidNames.Humanoid`, with their parents); a name that isn't one is
listed as unknown (`state` → `live.unmapped`).

Counters (`meshlive status`, `state` → `live`): packets, frames, frames in the last second
(`fps`), last frame age, bones seen, bones in the frame, mapped, unmapped names, parse errors, the
sender's address.

## Conventions: what is assumed, and switchable

**None of this has been checked against a real tracker yet.** What the study found, believed but
unverified, and the one switch each (`LiveConventions`; the LIVE section's **Stream** block and
verbs; kept for the next start; recorded in every take's `.json`):

| Assumption | Default | Switch |
|---|---|---|
| Values are Unity's: left-handed, Y up, metres. Ours are right-handed, Y up: a position `(x, y, z)` becomes `(-x, y, z)`, a rotation `(x, y, z, w)` becomes `(x, -y, -z, w)` | `handed left` (convert) | `meshlive handed left\|right` (right: used as they come) |
| Bone values are local to the humanoid parent (a parent not sent: the next one up), under the root | always | (the log shows it) |
| The avatar's rest is a T-pose with every local rotation identity (a VRM avatar normalized by UniVRM) | `rest tpose` | `meshlive rest tpose\|stream`; Calibrate sets `stream` |
| The avatar faces +Z in Unity, which stays +Z here (x is what flips), as our characters face | `turn 0` | `meshlive turn <deg>` (about Y) |

Getting one wrong shows at once: the wrong handedness mirrors every turn (the test
`RightHandedReadingOfALeftHandedStreamIsWrong`: 179 degrees off on swing_2h), the wrong facing
turns the character round, a wrong rest bends a T-pose performer's character out of its rest.
`meshlive log <file> [seconds]` writes the raw stream (one message a line with its arrival time:
`VmcLog`) so the first real session can be read, and every take keeps its own raw stream
(`<take>.vmc`, `meshlive raw on|off`): it can be replayed, described and retargeted again with
other conventions ("Studying a session").

The switches, the port, Smooth, the countdowns and a take's length are the performer's: kept
across editor restarts in the project's per-user file (`.noz/project.cfg`, group `live`; ignored
by git, through `UserSettings.Register`), written when one changes in the panel or by a verb and at
exit. The calibration is not kept: a T-pose frame belongs to a sitting.

## The map

A joint takes the humanoid bone of the same **canonical name**: the name after its last `:`, lower
case, without spaces, dots, dashes and underscores, then through an alias table (`HumanoidNames`,
the table a game's offline retarget keeps in `tools/MeshConvert/rigs/names.kdl`, carried into the
editor so it stands alone). Canonical names are Mixamo's: `Chest` → `spine1`, `UpperChest` →
`spine2`, `LeftUpperArm` / `upperarm_l` → `leftarm`, `LeftLowerArm` → `leftforearm`, `LeftToes`
→ `lefttoebase`, `LeftThumbProximal` → `lefthandthumb1`, `RightLittleIntermediate` →
`righthandpinky2`. One joint per bone.

A joint the stream doesn't name (the goblin's ears, `HeadTop_End`, the fourth finger joints, a
prop's bones) keeps its rest under its parent, so it rides along. The goblin maps 46 of its 61
joints: 6 trunk, 8 arm, 24 finger, 8 leg.

## The retarget

`LiveRetarget.Pose(frame, local)`, every joint written:

- **The performer's model space**: the frame's bones composed under the root, converted (above).
- **Bones**: each mapped joint takes its source bone's turn from its rest in model space,
  `D = W(t) * W_rest^-1`, onto its own rest: `R(t) = D * R_rest` (the offline tool's
  `retarget=world`). A performer at rest gives the character its rest whatever their rest poses
  are: a T-pose performer gives our A-pose character its A-pose. Bone lengths never change.
- **Hips**: they move as the source's do from a reference (the calibration frame, else the first
  frame since LIVE was turned on), scaled by the character's leg (hips above the ankles at rest)
  over the performer's (from the rest's bone offsets). The goblin's stream on the troll moves the
  troll's hips 2.54 times as far.
- **No foot IK, no smoothing by default.** `meshlive smooth on` (the section's Smooth) runs a
  One-Euro filter on the joints' rotations and the hips (live only: takes are always raw).

## Calibrate

The performer presses Calibrate (`meshlive calibrate [seconds]`), walks back and stands in a
T-pose; at the end of the countdown (**Calibrate in**, 5 s by default; 0 = at once; pressed again
it cancels) the last half second of frames, averaged (positions averaged, rotations a normalized sum on one hemisphere),
becomes the stream's rest (`rest stream`), and the hips' reference. Calibration is the
performer's: it holds when another character is opened, for the editor session. Use it when the
tracker's avatar rest isn't identity rotations or the performer's T-pose isn't the avatar's.

## LIVE in the mesh editor

Animate (6) has a **LIVE** section: Live (on/off), the port, a status line (`30 fps, 17 ms ago,
46/46 bones`: frames in the last second, the last frame's age, bones mapped of those in the
frame), the stream's names nothing takes, Calibrate, Record / Stop, **Calibrate in**, **Record
in**, **Length**, Smooth, the last action (while recording: the take's frames received so far),
and **Stream** folded under them (closed until opened; it shows the reading in one line, `left,
T-pose, 0`): **Handed** Left / Right, **Rest** T-pose / Stream, **Facing** 0 / 90 / 180 / 270 and
**Reset**, applied to the live pose at once. The port is edited there while Live is off and
applied when it is turned on.

- While on, every new frame is retargeted and given to `MeshPose` as a live source in place
  of the clip: the revision moves, so the skin, a kit's worn items, held props (with their own
  clips), sockets and effects follow, for a body, a variant or a kit. A mode that edits at rest
  holds it, as it holds a clip.
- The editor runs at full rate while LIVE is on (`PowerMode.Performance`); clip edits and rest
  edits are refused (the pose isn't the clip's), and the clip shown waits underneath.
- One editor at a time owns LIVE: turning it on in another moves it there; closing the editor
  turns it off.
- **Nested editors**: opening a prop, an effect or an item nested on the live character leaves
  the character's editor suspended and drawn as the backdrop, and the backdrop's pose is still fed:
  the character keeps moving round the nested document. The nested editor's own mesh is not
  driven (LIVE belongs to the editor it was turned on in), and `meshlive` verbs other than `on`
  act on that editor while it is suspended.

## Readable from 3 m

The performer stands 2.5 to 3 m from the desk and cannot read the inspector. While LIVE is on the
view shows, in large type (`LiveCues`, sized to the view):

- a countdown's number, with what comes at zero under it (`T-POSE: CALIBRATE AT ZERO`, `RECORD
  AT ZERO`, `RECORD 10 S AT ZERO`), then `CALIBRATED` for a second: the number has no backing,
  only a dark outline (it reads on a bright or a dark view and the character shows round it), its
  line a backing as tight as REC's;
- `REC 4.2` (or `REC 4.2 / 10` with a length) at the top while recording;
- `NO TRACKER YET` / `NO FRAMES FOR 3 S` under it when the stream has stalled (no frame for over
  a second).

Nothing is drawn while LIVE is off. Each second of a countdown ticks, and a tone sounds at zero
and when a timed take stops (generated in the editor, no asset; silent in a background or scripted
editor, counted as `beeps`). A mesh editor nested on the live character draws the overlay too
(an effect's editor does not).

## Record

Record starts after its countdown (**Record in**, 3 s by default; 0 = at once; Record pressed
during it, now Cancel, drops it) and keeps every frame received (and the raw stream) until Stop,
which stops at once, or until the take has run its **Length** (seconds; 0 = until Stop); then the
take is written:

- `<project>/<staging>/mocap/<body>/take_NNN[_name].anim` (`<staging>` is the project's scratch
  folder, `editor.cfg` `[editor] staging_path`, default `staging`): the frames retargeted onto the
  character without smoothing, resampled to **30 fps** by their arrival times (each joint's pose
  between the two frames around a sample, slerped; translation lerped), a key on **every frame**
  on every joint the stream moves (rotation; the hips' translation too). `<body>` is the mesh's
  parent for a kit or a variant (the joints a take keys are the body's), so the goblin and every
  goblin kit list the same takes. Never under `assets/`, never added to the `.mesh`.
- `<take>.json`: the sender's address, when, seconds, frames received / used / written, the rate
  received, the conventions, whether calibrated and the calibration frame, the hips' scale, the
  mapped joints, the stream's names nothing took.
- `<take>.vmc`: the raw stream as received (`meshlive raw off` leaves it out).

The editor lists the takes after the mesh's clips (the outliner tags them `take`), played and
scrubbed in Animate like a clip; a mesh save never writes them, and edits on them are refused
(trims and turning a take into a clip are later steps). A take's row menu (right click):
**Rename** (a box in the inspector: Enter renames its `.anim`, `.json` and `.vmc` together, Esc
leaves it; a name taken by another take or one of the mesh's clips is refused) and **Delete** (the
three files, asked once).

## Verbs

```
meshlive on [port] | off | port <n> | status | takes
meshlive calibrate [seconds] | calibrate cancel          seconds: the countdown (default the panel's, 5; 0 = now)
meshlive record start [name] [--in s] [--for s] | record stop | record cancel
                                          --in: the countdown (default the panel's, 3; 0 = now);
                                          --for: the take's length (default the panel's, 0 = until Stop)
meshlive take rename <name> [<new>] | take delete <name> | take menu <name>
                                          rename without <new> opens the box; delete asks nothing
meshlive log <file> [seconds] | log stop                 the raw stream to a file (VmcLog text)
meshlive handed left|right | rest tpose|stream | turn <deg> | reset | smooth on|off | raw on|off
                                          the Stream block's switches (saved); reset: left, tpose, 0
meshlive stream open|close                the Stream block folded or not (for shots)
meshlive replay <file.vmc|take> [--speed x] [--loop true] [--from s] [--for s]
meshlive replay step <n> | replay speed <x> | replay resume | replay stop
                                          a raw stream played into the receiver (LIVE on);
                                          --speed 0 or step <n> holds a frame
meshlive describe [file.vmc|take] [--at s] [--out file]  the stream (or a log) in numbers, JSON
meshlive retake <take> [--write true]     a take retargeted again from its .vmc
meshlive send <mesh> <clip> [seconds] [port] [lead] | send stop      the test sender, in the editor
meshlive expect receiving | expect mapped <n> | expect joint <bone> rotated <deg> [tolerance]
    | expect take <name> frames <n> | expect no take <name> | expect recording on|off
    | expect overlay <text>|none                         the overlay's lines, `|`-joined, contain text
    | expect stream <left|right> <tpose|stream> <turn>   the switches as they are
    | expect replay playing|stopped|held <n>
    | expect describe <left|right> <tpose|stream>        the last describe's best reading
    | expect retake below|above <deg>                    the last retake's worst joint
```

`state` answers `live` (on, port, owner, status, sender, packets, frames, fps, lastFrameAgeMs,
parseErrors, bonesSeen, bonesInFrame, mappedJoints, mappedInFrame, unmapped, handed, rest, turn,
smooth, calibrated, hipsUnit, recording, recordedFrames, settingsSaves, replay {file, playing,
speed, loop, held, frames, sent, atS, seconds}, raw, log, sending, countdown {cue, leftMs, name,
length}, recordElapsed, recordLength, calibrateIn, recordIn, recordFor, beeps, overlay {big, line,
rec, stall}, renamingTake, streamOpen, lastRetake, describeBest, takes, lastTake). A file a verb
names is from the project root, or a take's name (the character's takes folder). `expect joint ...
rotated` is the bone's turn from its rest in model space as the view shows it (tolerance 5).

## Trying it without a camera

A test sender (`VmcSender`) plays one of our clips out as a tracker with a T-pose-rest humanoid
avatar would send it: each bone the character's map names, its turn from our rest as its world
rotation, local to the humanoid parent; positions our rest offsets; the hips where the clip has
them; written in Unity's convention (the one assumed above); a bundle a frame (Root/Pos, every
Bone/Pos, T, OK); one second of rest first, so the receiver's first frame is the rest.

```
noz vmc send <character.mesh> <clip> [--port 39539] [--fps 30] [--seconds s] [--lead 1] [--once]
                                          (the editor executable; loops until Ctrl+C)
meshlive send <mesh> <clip> [seconds] [port] [lead]     (the same in the editor, for scripts)
```

Sent and received back onto the same character, the clip comes back: on the goblin, the worst
mapped joint is 0.07 degrees off (idle), 0.06 (run), 0.04 (swing_2h) at every frame, the hips
exact (float32 on the wire), bundled or as single messages (`RoundTripGivesTheClipBack`). The
goblin's run on the grunt and the troll keeps their feet on the floor and every limb pointing
where the goblin's does.

## The desk steps

1. Start the tracker (XR Animator first, TDPT second); in its settings turn on sending over the
   VMC protocol to `127.0.0.1`, port `39539`.
2. In the editor open the character (`goblin`, or a kit such as `goblin_skirmisher`), press 6
   (Animate), turn on **Live** in the LIVE section (another port: set it in **Port** first). The
   status line counts frames and bones; from now on the view shows what happens in large type.
3. Set **Calibrate in** (5 s), **Record in** (3 s) and, if wanted, a take **Length** (0 = until
   Stop): the trims are marked afterwards anyway, so a length long enough is enough.
4. Press **Calibrate**, walk back to the spot, stand in a T-pose: the countdown ticks each second,
   the view shows `CALIBRATED` at zero.
5. Press **Record**, walk back: `REC` and its seconds at the top of the view after the countdown.
   Perform. With a length the take stops by itself (a tone); without one, **Stop** stops at once.
   The take appears after the clips, tagged `take`; play it there; right click it to Rename or
   Delete.
6. A `NO FRAMES` line in the view: the tracker lost the performer or stopped sending.
7. If the character doesn't move as you do: open **Stream** under the buttons ("When it looks
   wrong"). Whatever is chosen there stays for the next start. Every take keeps its raw stream, so
   nothing recorded is lost to a wrong switch: it can be retargeted again later.

## When it looks wrong

Open **Stream** in the LIVE section (under the buttons). Each switch acts on the live pose at
once; hover one for what it fixes. Try them in this order, standing still in front of the camera:

| What you see | Switch |
|---|---|
| The character mirrors you: you lift your left arm and it lifts its right (a turn of your head goes the other way) | **Handed**: Right (or back to Left) |
| The character faces away from you, or sideways | **Facing**: 180 (or 90, 270) |
| Bent or twisted while you stand straight (arms wrong at rest, a lean) | **Calibrate** first (in a T-pose), then **Rest**: Stream; back to T-pose if it got worse |
| It moves as you do, a little jittery | **Smooth** |

**Reset** brings Handed, Rest and Facing back to the defaults (left, T-pose, 0). A take records
the switches it was made with in its `.json`; `meshlive retake <take> --write true` (or the take's
row menu: **Retarget again**) makes it again from its `.vmc` with the switches as they are now.

## Studying a session

Every take keeps the stream as received (`<take>.vmc`; also `meshlive log <file>`), so a session
can be studied later, by an agent in a background editor, without the performer:

- **Replay** (`meshlive replay <file|take>`, LIVE on): the log is fed straight into the editor's
  receiver (not through the socket: the port stays free, nothing is lost or reordered), each
  packet at its own time from the log scaled by `--speed`, stamped with the receiver's clock; so
  the status line, the live pose, Calibrate, Record and the overlay all see a running tracker. The
  lines of one arrival time were one packet (several: a bundle, its frame committed at its end).
  `--from` / `--for` (seconds of the log) cut it, `--loop true` repeats it; `--speed 0` holds the
  frame at `--from`, `replay step <n>` holds frame n (given again 30 times a second: hold the
  T-pose frame and Calibrate on it), `replay resume` plays on. `VmcReplay`.
- **Describe** (`meshlive describe [file|take]`; without a file the live stream's last ~8 s)
  prints JSON (`LiveDescribe`): the sender, seconds, frames and their rate, packets per pose and
  whether bundled, the bone names sent (humanoid, unknown; with a character open, those it maps and
  those it lacks), whether Root/Pos and the hips' position move; for one moment (the calmest half
  second, presumably the T-pose; `--at s` picks one) each main bone's local rotation as sent (the
  quaternion and its angle from identity: a VRM avatar in a T-pose sends identity); and the
  readings, best first: where the arms, spine and legs point under handed left|right x rest
  tpose|stream (`tpose`: each bone's composed turn applied to its T-pose direction, as `rest tpose`
  reads it; `stream`: from the stream's own joint positions, as its avatar really stands), scored
  against a T-pose and against standing (the mean angle off, +45 when the left hand is not on the
  left), each with where the hips face and the turn that would face the character the same way.
  The test sender's stream reads `handed left, rest tpose: tpose (0 deg off), turn 0`.
- **Retake** (`meshlive retake <take>`): the take's `.vmc` retargeted again with the conventions
  and calibration as they are now; without `--write` it says what would change (the worst joint's
  model-space difference in degrees, which joint and frame, the mean), with `--write true` it
  writes the `.anim` and `.json` again (the `.json` keeps when it was recorded, adds when it was
  retargeted and the conventions before) and leaves the `.vmc` as it is. A take with no `.vmc` is
  refused by name. With the same conventions nothing changes (under 0.1 degrees, the `.anim`'s
  written precision); right-handed instead of left, swing_2h's worst joint is 180 degrees off.

A first session's study: `meshlive describe take_001` names the reading; switch to it, `meshlive
replay take_001 --loop true`, look (shots, `expect joint`), then `meshlive retake take_001 --write
true` for each take.
