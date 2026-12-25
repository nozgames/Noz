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
| F11 | opens a note, anywhere: the connecting screen, a fight, menus and panels open; any editor, nested ones, popups and palettes open |
| left drag on the picture | the red marker |
| typing | the text box, which has the keyboard from the start |
| Shift+Enter | a new line |
| Ctrl+Z | takes the last mark back (without marks it is the text box's) |
| Enter, or Done | saves; "Saved" shows for a moment |
| Esc | drops it: nothing is written |

Only marks or only words is fine. Nothing pressed while a note is open reaches the application, the
key that closes it included.

## While it is open

**The game** pauses itself, in its recorder's `Opening`: in the frame of the key, before the picture is even
read back, so that everything its time drives (enemies, projectiles, cooldowns, animations, effects, sounds)
stands still from that frame or the next and goes on from the same moment. A game that can't pause (other
players are connected) runs on under the picture with no input from you, and its recorder says so in the
note (`Saving`). A captured mouse is let go and taken again afterwards.

**The editor** stands still: a playing clip or effect is on the same frame when the note closes.
Scripts and live calls (`editor_exec`) go on, so automation can drive the note itself.

## A note

`<project>/artifacts/notes/<yyyyMMdd-HHmmss>-<game|editor>/` (ignored by git). The folder is
written under a name that begins with a dot and renamed when it is whole. `NOZ_NOTES_DIR=<folder>` in the
environment of the game or the editor puts the notes there instead: a test that makes one gives a folder of
its own, or whoever collects the notes takes it for the user's, and says `annotate expect notes <folder>` before it.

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

- **Game** (a recorder of its own, below; for example): an enemy or a player (kind, entity number, clip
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
the mesh editor's kit state, with a part of a kit selected or hidden). A game can test its
compiled programs for such calls.

The engine's side is one seam, `ToolFrame` (`src/NoZ.Engine/Application/ToolFrame.cs`): a tool sees each
frame's input first, and between `Take` and `GiveBack` it draws in the application's place; the
application's UI state, clock, held buttons and relative mouse are put aside and given back. Without
a tool it does nothing. Closed, annotation mode costs a key test a frame and allocates nothing; what
it allocates while open is booked as diagnostics' work, which `--alloc-check` leaves out.

In a shipping build there is no seam either: `ToolFrame`, everything it calls (`UI.Suspend`,
`Time.Suspend`, `Input.BeginTool`, `Graphics.FinishReadbacks`, ...) and every call of it are under
`#if NOZ_DIAGNOSTICS`, and the publish fails if the compiled program holds any of it
(a check of the game's own). Keep additions to the engine or the game the same
way.

## Driving it without a person

The same words in the editor's scripts (`annotate ...`, `editor_exec`) and in whatever command a
game passes them on with. They feed the events a hand would make.

```
annotate open                        F11; waits for the picture (a game: the key sent to it does the same)
annotate circle 800,450 60 [30]      round a point: radius, or the two radii
annotate stroke 100,100 200,150 ...  along points
annotate text weights are bad
annotate undo
annotate done [click]                Enter, or the button; answers when the note is on disk
annotate cancel
annotate state
annotate expect open|closed|strokes <n>|text <words>|place <words>|notes <folder>
```

## What a game's tools do with a note

The engine writes the note; reading, comparing and closing notes is for a game's own tools, on the files
above. What has worked:

- **Reading.** A `notes` tool lists the open ones and shows one with its pictures. A finished note is moved to
  `artifacts/notes/done/`, by its full name: a fragment could close a newer one.
- **The same view again.** `goBack` in `state.json` has the commands that bring it back. A picture taken from
  the recorded camera at the same window size, before an edit and after it, lies exactly over `shot.png`.
  The recorder's `state` should have what the picture depends on besides the camera: the gun in the hands
  and how far it is aimed, things in flight, fires and their age. What moves or is random won't match, so a
  short-lived thing is best taken alone.
- **A review.** Before and after of several notes on one page, with the marks and a closer second view.
- **Sharing.** Leave out the marked pictures, the words and the camera commands unless they are asked for, and
  look at the captions and pictures before they go out: they were made for the team.

Tests: `AnnotateTests` (the note, the marks).
