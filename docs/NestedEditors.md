# Nested editors

An editor opens a document it refers to as an editor **nested** in itself, edited in its
context: Unity's prefab stage. The staff a figure holds opens on the figure's hand, the wisp on
the staff opens on the staff's skull in the figure's clip, a kit piece placed in a level opens
where it stands in the room. The opener stays alive underneath; a breadcrumb at the head of the
toolbar shows the chain and goes back.

Code: `src/NoZ.Editor/Workspace/Workspace.Nested.cs` (the chain), `DocumentEditor` (what an editor
implements), `src/NoZ.Editor.Graphics3D/View3D/View3D.Nested.cs` (the 3D view's share),
`MeshEditor.Nested.cs`, `Level/LevelEditor.Nested.cs`, the Vfx3D editor. Tests:
`NestedEditorTests`, `LevelTabTests`, `MeshPlainPartsTests`.

## The chain

- **Opening.** `DocumentEditor.OpenNested(document, new NestedContext(kind, name))` from an
  editor's button, menu or verb: at the start of the next frame (a button inside the editor's own
  UI can't swap it out from under itself) the opener is suspended and the document's editor opens
  over it. False when the document has no editor.
- **Roots.** Opening from the workspace (Tab, a double-click), the asset palette, a script's
  `open`, `--open` or `Workspace.BeginEdit` / `BeginEditNextFrame` starts a new root: the chain is
  emptied first. An open asked for by an editor that is no longer in the chain opens as a root.
- **Depth.** At most `Workspace.MaxNestedDepth` (4) editors, the root included. Opening from the
  fourth replaces it (the new one goes beside it, on the same parent).
- **Already open.** A document already in the chain is a crumb back to it, not a second editor
  (the holder opened from its prop's "Open the file that holds it"). An open asked for by an
  editor below the top first closes back to that editor.
- **Driving.** Only the top editor is the active one: update, input, commands, the inspector,
  the outliner and the toolbar are its. The ones beneath are suspended (`IsSuspended`): each frame
  they only advance what their backdrop shows (`UpdateBackdrop`: a playing clip keeps playing)
  and draw it when the top asks (`DrawBackdrop`).
- **Closing.** Tab (the editor's Exit Edit Mode, the workspace's Edit) closes one nested editor;
  at the root it leaves to the workspace as before. The one exception is a mesh kit with a part
  selected (object mode, MeshEditor.KitParts.cs): there Tab opens that part nested (the body
  seamlessly), as it opens the prop selected in View or at the Bind Pose of any other mesh that holds
  props, and only with nothing selected does it leave. The body edited in a kit also goes
  back to the kit on View, and on Animate / Ragdoll (entered on the kit). A click on an earlier crumb closes back to
  it. The parent resumes as it was (`OnResume(closed)`, the closed editor still alive to take
  what to keep of it), then the closed one is disposed.
- **Saving and undo.** Closing a nested editor neither saves nor discards: its document keeps its
  unsaved edits, Ctrl+S saves every document, the root's leaving saves them all (a scripted run
  only on its `save` step). Every document keeps its own undo; Ctrl+Z acts on the top's. A
  parent shows a child's unsaved edits where it draws the child's document (a prop's mesh, its
  clip edits, an effect, a kit's item or body: the kit composed again from it as edited, as the
  kit is drawn around it and again as it resumes), and when it resumes from a child it doesn't
  draw (a variant's parent) it takes them in at once: the
  variant (an item is one) resolved again on its parent as edited (its surface preview, the
  Body preview off/full/worn, its rig, ragdoll and props, the parent's clip edits and loop flags).
  A level draws a placed `.mesh` as its document has it. What is shown that way is only shown:
  the parent's document is not modified by it and keeps its undo (an undo step taken while it
  showed the edit rebases on it), and exports and saves stay file-based (the kit's or variant's
  import reads the item and the parent from their files, so an unsaved edit never reaches
  `artifacts/assets/` or another file). A saved child is the file again; an edit that no longer fits
  (an item weighted on a bone the body lacks) is reported once and what was shown is kept.
  Asked each frame, this costs a reference compare unless something changed
  (`MeshDocument.TakeOpenSources`, `LevelEditScene.Piece`).

## The breadcrumb and the context toggle

A strip at the head of the editor's toolbar, root first, each crumb the document's name with its
type's icon, the top bright, an earlier one highlighted under the mouse; no strip for a root
alone. The eye after it is the **context toggle** (for the session): shown, the top is drawn in
its parent's context; hidden, as it would be opened alone (a Vfx3D effect on its stand, a mesh
at the origin). Switching it keeps the camera of each: hidden fits the document alone, shown
gives back the view of the context.

## Frames and backdrops

Each frame, before the top's Update, from the top down: each link's place in its parent
(`TryGetContextFrame(context, out frame)`: an effect's socket on this frame's pose, a prop's
bone, a placement in a level) is taken, until a parent has none (a break). The frames are
composed into the space of the lowest editor reached, the **backdrop's base**:
`Workspace.NestedFrame(editor)` is where an editor's own origin is in that space. The base and
every editor above it up to the top are drawn as the backdrop, root first, each leaving out what
the editor over it is (`Workspace.BackdropOmit`); an editor above a break, or with the toggle
off, is shown in isolation (`Workspace.IsInContext` false).

The 3D view (`View3D`) does the rest for a View3DEditor: its camera orbits in the base's space,
its `ViewProjection` and `ToWorkspace` include the frame, so everything the editor draws, picks
and gizmos in its own space lands in place (`Eye`, `Direction` and `PixelScale` are its own space's
too; the shading helpers and the grid use the base's, `WorldViewProjection`). Before drawing,
`View3D.Begin` draws each backdrop editor's `DrawBackdrop` in the top's view: its camera, rect,
shading and X-ray.

**Camera.** A nested View3DEditor whose parent is one takes its parent's view as it opens (the
same camera, not refit, nor is the workspace's 2D camera), until F, Home or a frame command fits
its own document. On closing, the parent gets the camera as the child left it (Unity's choice),
when the child was in context; otherwise the parent's own.

## What an editor implements

Nothing, to be opened nested: any editor nests and is shown in isolation with the breadcrumb.
To be a good parent or child:

| Member | When |
|--------|------|
| `TryGetContextFrame(context, out frame)` | as a parent, every frame: where the reference is in this editor's own space; false: none (the child in isolation) |
| `UpdateBackdrop()` | as a parent, every frame while suspended, before any frame is asked for |
| `DrawBackdrop(top, omit)` | as a parent, from the top's `View3D.Begin`: draw this editor in top's view, without what `omit` is |
| `OnNested()` | as a child, opened (NestedParent and Context set), before its first Update |
| `OnContextShownChanged(shown)` | as the top, the toggle changed |
| `OnSuspend()` / `OnResume(closed)` | as a parent, a child opens over it / the one over it closes |

`NestedContext(Kind, Name, Label)` is what refers to the child in the parent: kinds used are
`effect` (`wisp`, a prop's `staff/wisp`), `prop`, `item`, `parent` and `placement`.

A context can be **seamless** (`NestedContext.Seamless`; `Workspace.IsSeamless`): the child is
presented as one of its parent's modes rather than a document of its own. It has no crumb (the
crumb under it reads as the current one, and a chain whose only other crumb is the root shows no
strip: `Workspace.CrumbCount`, `CrumbTop`), it is always in its parent's context (the context eye
hides the other links, never it, and doesn't tell it), and `ChainText` joins it with ` + `
(`giant_guard + giant`). Everything else is a nested editor's: it is the active one (its undo, its
inspector, its document saved by Ctrl+S), Tab closes it. The one seamless pair so far is a mesh
kit's body (below). Verbs: `nested expect seamless on|off`, `nested expect crumbs <n>`; `state`'s
chain marks it `seamless`.

## The pairs

| Parent | Child | Context | Frame |
|--------|-------|---------|-------|
| mesh | effect (`.vfx3d`): its own, an inherited one, a prop's | `effect <name>` | the effect's bind on the parent's pose; the parent doesn't draw its copy; the effect plays at that frame, no stand |
| mesh | a prop's mesh (the staff, the suppressor, the rifle on the arms) | `prop <name>` | the prop's binding on its holder bone (its socket) on the pose; the parent doesn't draw its copy (nor the prop's effects); every mode works in the prop's own space, Animate on the prop's own timeline (the holder keeps its clip at the time it showed, or keeps playing); the holder shows the prop's unsaved edits and clip edits |
| mesh kit | an item (or its body, seamless: edited in the kit as its edit modes 1 to 5, MeshEditor.KitBody.cs) | `item <name>` (`parent <name>`) | identity: the kit's own model space. The kit is the backdrop posed as the nested editor shows its mesh (`MeshPose.Follow`: its clip and frame, rest, the Bind Pose; the kit's prop bones on their holders), without the item edited and with the body unless the kit hides it (the body drawn once: the kit's, under every item, whatever the item's own parent row says out of the kit; full, the item's own; the body opened from the kit draws itself), with the kit's props and effects; in weight paint the plain body grey. Only drawn: never picked, painted or snapped to; the weight brush's occluder stays the item's own body. The kit takes the item's unsaved edits as it is drawn (faces hidden under an item whose shape changed found on a worker meanwhile) and on closing (`meshkit expect item <n> edited`); `meshkit context`, `meshkit expect context …` (MeshEditor.KitContext.cs). The nested editor's outliner lists the kit's parts (KIT: the body, items, props, effects, the edited one tagged `editing`), each with its eye on the kit's own hide set (hidden here, hidden in the kit; a prop opened from the kit gets the same section). Tab opens the part selected in the kit (object mode) and Tab closes back with it still selected, the kit's outliner where it was (MeshEditor.KitParts.cs) |
| mesh variant (not a kit) | its parent | `parent <name>` | none: isolation, the breadcrumb; on closing the variant is resolved on the parent's unsaved edits (`meshvariant expect resolved edited`) |
| level | a placed mesh or entity's `.mesh` | `placement <name>` | the placement's transform; the room is the backdrop without that object; the mesh editor takes the level's scene world; a placed `.mesh` piece shows its document's unsaved edits (entities show their exported asset) |

Openers: the mesh editor's EFFECTS row menu and EFFECT inspector's Open (`mesheffects open
<name>`), BIND POSE's Open and the prop row's menu (`meshprops open <name>`), the menus' "Open the
file that holds it" (a crumb back when it is in the chain), the kit's item rows (a double click
or the row's menu; Tab on the selected part; `meshkit open`), the variant's parent row (a double
click or its menu; `meshvariant parent`), a prop row's double click, the level editor's Tab on the
active placed mesh or entity, its Open in Context command and a double click on the object's outliner
row (`level open <name>`, `level tab`). Tab in the mesh opened from a level closes back with that
object selected and the active one (`LevelTab.cs`; the level editor's selection is drawn with the
kits' orange outline, `LevelEditor.Outline.cs`). Opened there, a static mesh's parts (its face groups) are its
objects as a kit's are: a click selects one with the same outline, Tab edits it in place (only its
faces editable, the others drawn), Tab comes back to the mesh's View with it selected, and Tab
again (nothing selected) back to the level (`MeshEditor.PartEdit.cs`; src/NoZ.Editor.Graphics3D
README, "A static mesh's parts: select, hide, Tab to edit one"). A part is edited in place, not
opened nested: it is faces of the mesh, not a document.

## Script verb

```
nested                                    the chain: each editor, its context, suspended, its frame; the backdrop; opens and closes
nested close [n]                          closes n (1) nested editors
nested root                               closes back to the root
nested context on|off                     the context toggle
nested hovercrumb <i>                     the mouse onto crumb i (0 the root); then click
nested expect depth <n> | top <document> | chain <a> <b> ... | context <reference>|none
nested expect frame <x> <y> <z> [tol]     the top's frame's translation
nested expect shown on|off | backdrop <n>
```

`state` has `nested {depth, chain [{document, editor, context}], contextShown, backdrop}`.

## Not done

- A variant's parent opened from a variant that is not a kit has no frame (an item's body opened
  from the item: isolation). A kit's own clips (a layer adjusting the staff arm) don't show
  around its item: the kit follows the item's pose, the body's clips (as the game plays them).
- A Vfx3D editor has nothing to nest (an effect names no other document).
- A level's placed entity is drawn from its exported asset (`artifacts/assets/mesh/<asset>`), so an
  unsaved edit of its `.mesh` shows in the level after a save, not before.
- A level's placed mesh is opened from the level editor only (Tab, Open in Context, the outliner's
  double click, `level open`), not by a double click in the view.
