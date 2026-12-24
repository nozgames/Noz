# Annotation mode (F11)

F11 in the game or the editor takes the picture on the screen and holds the application. You draw on
the picture with a red marker, write what is wrong, and Enter or Done saves a note. An agent told
"I have notes" reads them with the `notes` tool: your words, the picture with the marks, where you
were, what is under each mark, and the steps that bring the same view back.

It is one tool (`src/NoZ.Diagnostics/Annotate`, part of NoZ.Diagnostics) with a recorder per
application. A shipping build has none of its code ([The engine's side](#adding-to-it)).

## Keys

| Key | Does |
|---|---|
| F11 | opens a note, anywhere: the connecting screen, base, a fight, menus and panels open; any editor, nested ones, popups and palettes open |
| left drag on the picture | the red marker |
| typing | the text box, which has the keyboard from the start |
| Shift+Enter | a new line |
| Ctrl+Z | takes the last mark back (without marks it is the text box's) |
| Enter, or Done | saves; "Saved" shows for a moment |
| Esc | drops it: nothing is written |

Only marks or only words is fine. Nothing pressed while a note is open reaches the application, the
key that closes it included.

## While it is open

**The game is paused** through the pause menu's own pause (docs/networking.md "Pause"): the request
goes out in the frame of the key, before the picture is even read back, so the server stands still
from that frame or the next, and everything driven by its time or the client's with it: enemies,
projectiles, hazards, cooldowns, spawn marks, animations, effects, world sounds. It goes on from the
same millisecond. With the pause menu open already the game stays paused when the note closes. With
other players connected the server refuses, as it does for the menu: the game runs on under the
picture with no input from you, the connection kept alive, and the note says so ("Not paused under
the note: ..."). A captured mouse is let go and taken again afterwards.

**The editor** stands still: a playing clip or effect is on the same frame when the note closes.
Scripts and live calls (`editor_exec`) go on, so automation can drive the note itself.

## A note

`<project>/artifacts/notes/<yyyyMMdd-HHmmss>-<game|editor>/` (ignored by git). The folder is
written under a name that begins with a dot and renamed when it is whole.

| File | Holds |
|---|---|
| `note.md` | the words first; *Where*: one line for the place, then a short summary; *Marks*: each mark's box and what is under it; *Back there*: commands that bring the view back |
| `marked.png` | the picture with the marks drawn in |
| `shot.png` | the picture without them, at the window's full resolution |
| `state.json` | `app`, `time`, `text`, `place`, `build`, `commit` (`-dirty` with local changes), `picture` {width, height}, `marks` [{`box`, `closed`, `picked`, `under` [{`what`, `points`, `middle`, `samples`}], `points`}], `goBack` [{`command`, `for`}], `state` (the recorder's) |

Every position of a mark is in the pictures' pixels, whatever size the picture was shown at. State
and picture are of the same frame, the one F11 was pressed in.

**Under a mark.** A mark that goes round something is looked under at its middle and at 16 points
inside it; a line or an arrow at its ends and along it; a tap where it is; and at the points of
interest a recorder adds inside the box (an enemy whose head shows over a wall). What the middle
found comes first, then things (a character, a prop) before what is behind them, then by how many of
the points found it. `samples` in `state.json` has every point's own answer: the exact position,
face, vertex, weights, what is `behind`.

What the recorders find:

- **Game** (`src/game/diagnostics/GameRecorder.cs`): an enemy or a player (kind, entity number, clip
  and time, body zone, the point in its model), a door, a station, a projectile, a level piece
  with its name in the `.level` file, its mesh and part, and the position. Not the HUD, not the first-person gun.
- **Mesh editor**: the part, item or prop, the strongest bone, face, vertex and weights, gradient
  and tone, the position on the pose; a kit's body behind an item; what is drawn around a nested one.
- **Level editor**: the placed piece, entity, light, marker or clip box, and where it was hit.
- **VFX editor**: the emitters with particles there.
- **Any editor**: the toolbar's or a panel's control (a panel's row by its texts); in the workspace
  the document.

## Adding to it

**A new application**: derive from `AnnotateRecorder` and call `Annotate.Init(recorder, projectRoot)`
once at start, under `NOZ_DIAGNOSTICS`.

| Override | For |
|---|---|
| `App` | the folder's suffix |
| `Opening` | the frame of the key, before the application updates in it: pause here |
| `Record` | the state, right after that frame was drawn: `Place` (one line), `Lines`, `GoBack`, `State` |
| `HeldFrame` | every frame while open, in place of the application's: what must not stop |
| `Saving` | what was only known later (did it pause?), before the picks |
| `PointsOfInterest`, `Pick` | what is under a point, for the moment of the picture: keep the camera and the poses in `Record` if the application goes on |
| `Closed` | let go of it |

**Another editor**: implement `IAnnotatedEditor` (`src/NoZ.Editor/Automation/EditorRecorder.cs`); an editor
on `View3D` overrides `View3DEditor`'s `AnnotateView` (words, lines, steps), `AnnotateRay` (what a
ray meets) and, for small things, `AnnotateNear` (`View3D.Annotate.cs`). Values an agent may want go
into a registered state (`EditorAutomation.RegisterState`), so scripts' `state` has them too. Without
any of it the note still has the document, the state and the picture.

**JSON without reflection.** The editor and the game run without `System.Text.Json`'s reflection, in
every build (`JsonSerializerIsReflectionEnabledByDefault=false` in both hosts' projects, as native
AOT has it): build a state of `JsonNode`s, a string or a number cast to `JsonNode`
(`new JsonArray([.. names.Select(n => (JsonNode)n)])`). `array.Add(text)` binds to `JsonArray.Add<T>`,
which throws there, and a recorder that throws leaves a note with the picture and the words but
`(the state could not be recorded: ...)` in place of the place, the state and Back there (2026-12-20:
the mesh editor's kit state, with a part of a kit selected or hidden). `JsonWithoutReflectionTests`
(in the game's tests) names any such call in the compiled engine, editor and game; the e2e test
`AnEditorNoteInAKitsNestedItemRecordsItsState` takes a note in the real editor with a kit's item open
nested and checks its state and Back there.

The engine's side is one seam, `ToolFrame` (`src/NoZ.Engine/Application/ToolFrame.cs`): a tool sees each
frame's input first, and between `Take` and `GiveBack` it draws in the application's place; the
application's UI state, clock, held buttons and relative mouse are put aside and given back. Without
a tool it does nothing. Closed, annotation mode costs a key test a frame and allocates nothing; what
it allocates while open is booked as diagnostics' work, which `--alloc-check` leaves out.

In a shipping build there is no seam either: `ToolFrame`, everything it calls (`UI.Suspend`,
`Time.Suspend`, `Input.BeginTool`, `Graphics.FinishReadbacks`, ...) and every call of it are under
`#if NOZ_DIAGNOSTICS`, and the publish fails if the compiled program holds any of it
(the game's `docs/publish.md` "What is in a shipping build"). Keep additions to the engine or the game the same
way.

## Driving it without a person

The same words in the editor's scripts (`annotate ...`, `editor_exec`) and the game's diag command
(`query <inst> annotate --args {"line":"..."}`). They feed the events a hand would make.

```
annotate open                        F11; waits for the picture (game: exec <inst> key f11 does the same)
annotate circle 800,450 60 [30]      round a point: radius, or the two radii
annotate stroke 100,100 200,150 ...  along points
annotate text weights are bad
annotate undo
annotate done [click]                Enter, or the button; answers when the note is on disk
annotate cancel
annotate state
annotate expect open|closed|strokes <n>|text <words>|place <words>
```

The agent's side is `notes` (in the game's tools): `notes` lists the open ones, `notes
latest` or `notes <name>` shows one with its pictures, `notes done <name>` moves it to
`artifacts/notes/done/`.

For a first-person weapon note, replay the **Back there** steps on a fresh host at the
recorded aspect ratio. The starting loadout specifies the primary gun. The next commands
select the hand pictured, wait for the switch if needed and hold the recorded sight position.
Run `drive exec host aimhold off` after inspecting it. The note records the held gun and
rounds in `state.player.weapon` and `state.player.ammo`. `state.player.aim` ranges from
0 at the hip to 1 fully aimed. The commands reproduce the hold. They do not spend ammunition
or replay a shot.

For a pickup note, look in `state.pickups.local.pieces`. Each snapshot entry has the
entity number, kind, value, stage, launch and landing positions, and flight time.
Gold values are in hundredths. Pieces drawn on this frame also have `position`,
`spinRadians`, `tumbleRadians` and `scale`. Use the drawn position for an airborne
mark. The landing position is where the piece will come to rest. Marks use the
transformed bounds of the visible piece and respect the level surface in front of it.

To compare a saved game view after an edit, start an instance in the same level with the same
window aspect ratio. `drive note_shot host <name> --width 1200` uses the recorded camera and
returns a new frame. The game keeps simulating and the note stays open. Set up any encounter,
lighting or UI state separately. `drive exec host freecam off` returns to the player.

For art comparisons add `--clean` to both passes. It hides the viewmodel and HUD, then
restores the camera, HUD and viewmodel even on a failed capture. To include the HUD
for an interface note, add `"hud": true` to that note's caption. Replay keeps both
the clean setting and the individual HUD choices.

To revisit a room, run `drive note_review host --out artifacts/shots/before` before the
edit, then `drive note_review host --baseline artifacts/shots/before` afterward. The
default is every open game note for the loaded level, oldest first. Give fragments after
the instance name to choose the order or include completed notes. Each call needs a new
or empty output folder. Without a baseline each note's original `shot.png` is the before
image. A named baseline must contain all the requested `<note>.png` files.

Open the output's `index.html` locally. The arrow keys move between notes. B and A show
the two captures and C brings up the comparison slider. Mark shows the original annotation.
The address includes the current note and view, for example `index.html#16-compare`.
To scout close-ups in a running level use `drive camera_sheet host base "[[0,2,-6,0,0,59],[0,2,-9,0,180,64]]"`.
Substitute the loaded level and up to twelve camera poses. The sheet uses input order.
Pick a row from the adjacent `cameras.json` for a close-up. Camera and overlays are
restored even on a failed frame. The game keeps simulating during the capture.

To check motion with the camera held still, add `--samples 4 --intervalMs 500` to
`camera_sheet`. It records up to twelve stills total and logs the intended time,
request start and completion for each sample in `timing.json`.

For labels, explanations or a closer angle, pass `--captions path/to/captions.json`.
Use each full note name as a key. `detailCamera` captures a second view from a position,
pitch, yaw and vertical field of view in degrees. To include an existing PNG, put it
beside the captions file and use `"detail": "torch.png"` in place of `detailCamera`.

For several angles or item variants, use `"gallery": {"West": "west.png", "East": "east.png"}`
in place of a single detail. The viewer adds a button per image in order. The first
image opens with Detail, and the second on note 9 has the link `#9-detail-2`. Supply
2–24 labelled PNGs beside the captions. In the base, `drive gadget_qa host --note <id>`
can capture the full gadget roster and write the captions file.

For an active fire patch in a gameplay note, add `--clean --fire` to `note_review`.
This replays the recorded positions, radii and elapsed fractions of active enemy and
player fire while taking both camera views. It clears only those previews afterward.
Use a quiet scene so fresh hazards do not overlap them. Other actors and the precise
random particle pattern can differ. Check timing and damage in a live run.

For a sound note, run `sound_take` (in the game's tools), copy its
`mix.wav` beside the captions and add `"audio": "mix.wav"`. The viewer shows playback
controls on that note and stops the sound when you change notes. Recreate the audio
when replaying a review. Attached audio stays out of exports unless selected.

```json
{
  "20261216-132056-game": {
    "title": "Wall torch",
    "summary": "The torch moved to the entry pier.",
    "detailCamera": [-1.3, 2.37, 14.03, -2, 142, 41]
  }
}
```

For a short-lived change, take the note in isolation during the event. For instance,
run `drive note_review host 074923 --clean --out artifacts/shots/session/countdown`
with the player on the pad. In `artifacts/shots/session/captions.json` give that
note the property `"captureFrom": "countdown"`. The next batch with those captions
copies that after-view and captures other notes live. Both captures must match on
level, full note ID, numeric camera, clean mode and HUD choice. The manifest marks
the reused still with `savedCapture`. Replay captures it live again unless given
the same explicit instruction.

The JSON manifest and images stay usable if the original note moves to Done. Keep the
output folder together. Neither capture command closes a note or executes its text.

After verifying the fixes, `drive notes done <full-name> <full-name> ...` moves just those
notes to Done. In MCP send `done=true` with a `names` array. This checks every name against
the open notes in both checkouts before moving the first one. A duplicate, a fragment or a
missing name stops the batch so newer notes stay open. Single-note shortcuts still work.

Run `drive note_review host --replay artifacts/shots/previous` to revisit a finished set.
This reads `previous/review.json` for the note order, titles and close-up coordinates. The
camera comes from the original F11 note, including notes in Done. The last captures become
the new baseline. Newer notes stay out of the comparison. Old summaries and supplied still
images describe the earlier edit, so only new ones passed with `--captions` appear.

### Sharing a review

Run `drive note_export artifacts/shots/previous --out artifacts/shots/site` to prepare
a new folder for static hosting. The game can be closed. The export includes titles,
summaries, lossless WebP images, thumbnails and an interactive `index.html`. The camera
commands, note IDs, replay manifest and unrelated files stay in the original folder.

For an offline handoff, end the output name in `.zip`. The recipient extracts the
archive and opens `index.html` with the `views` folder beside it. The same filtering
applies to both formats. An existing file or directory is never replaced.

```powershell
.\drive.cmd note_export artifacts/shots/previous --out artifacts/shots/review.zip
```

To combine maps, append `--also '["artifacts/shots/second"]'` to the export command.
The first folder comes first, then the additional folders in array order. Each
note keeps its own map heading. Supply up to 15 additional review folders.

Use `--audio` to include attached game mixes. Listen to each one first. It contains
the game’s full stereo mix, even if the diagnostic event list was filtered.
The default export omits raw feedback and marked screenshots. If a title repeats the
original feedback, it becomes a note number. Add `--marks` to include the feedback and
marked screenshots. Review the captions and images for the intended audience. The
original before images may show the HUD.

Open `index.html` to check the result. Publish only the new folder using a static host.
The command itself uploads nothing. On the hosted page, **Copy link** includes the
current note, view and divider position. For example, `#16-compare-38` opens note 16
with the original image covering the left 38 percent. **F** expands the image and
**Escape** closes it.

Tests: `AnnotateTests` (the note, the marks), `NotesToolTests` (the tool), `NoteExportTests` (sharing), `ANoteHoldsTheFight`
(end to end: a fight stands still under a note).
