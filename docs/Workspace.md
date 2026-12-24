# The workspace: collections and document positions

The editor's workspace shows a project's documents as a board of thumbnails. `editor.cfg`
`[collections]` names the boards (`meshes = Meshes`); the number keys switch between them,
Ctrl+number moves the selection to one. Each document belongs to one collection and has a
place on its board, both in its `.meta`:

```
[editor]
collection = meshes
position = (4.500000,6.500000)
```

Positions are in workspace units, Y down. Dragging documents moves them; a save writes the new
positions. Code: `src/NoZ.Editor.Import/Workspace/DocumentLayout.cs`.

## Auto-placement

A document with no `position` in its `.meta` (a file a tool or another person just added), or
one lying on top of another document of its collection when the project loads, moves to the
nearest free cell of the workspace grid: cells 2 units apart, centres at `2k + 0.5`, a cell free
when the document's bounds keep 0.25 from every other document's. "On top" means their bounds
share at least half of the smaller one's area, so documents that only touch or partly overlap stay
where someone put them: a layout made by hand is never reshuffled. Of a pile, the first by path
keeps its place. A document without a position starts its search beside the one before it by name
in the same folder (a batch of new files fills rows of 16), else below its collection. A
document appearing while the editor runs is placed the same way.

The new position isn't saved (`Document.PlacedAt`): it is the layout's choice, not a person's, and the
next load places the document the same way. Saving the document's other settings leaves the
`position` in its `.meta` as it was. Moved by hand or by Arrange, or made in the editor, a document's
position is its own and is saved. A `.meta` that would say the same is not written again.

So tools and agents that add an asset leave `[editor] position` out of the new `.meta` and never
copy another asset's position.

## Arrange

**Arrange Collection** (command palette, or the workspace's right-click menu) lays out the
visible collection in a tidy grid and frames it: documents grouped by the first folder under their
source root (`character`, `kit`, `level`, `prop`, ...; the document type for files at the root),
groups in bands top to bottom in name order with an empty row between them, each sorted by path and
wrapped at a column count that keeps the whole roughly square (at most 16). It starts at the
collection's top-left corner, is one undo step, and a save writes only the positions. **Frame
Collection** frames every document of the visible collection.

Headless, from a script (`--script <file>`, see `EditorAutomation.cs`):

```
collection meshes          # show a collection (id or name) and frame all of it
arrange meshes             # arrange it, show and frame it
save                       # write the positions (an automated run saves only here)
quit
```

```
dotnet run --project src/Hosts/NoZ.Editor.Desktop/NoZ.Editor.Desktop.csproj -- --project <root> \
    --background --window 1600x900 --script arrange.txt --quit-after 300
```

## Mouse drags: one owner per button

The workspace's left and right drags (`MouseDragTracker`, `Workspace.UpdateMouse`: box select,
moving documents, the right-drag pan, the right-click menu) and the open editor's own view drags
never share a button. While a 3D view's drag holds one (Unreal's right-button look, Alt + left
orbit, middle pan, Alt + right dolly: `DocumentEditor.ViewDragButton`, `View3D.DragButton`) the
workspace takes no press of it, so it starts no drag, pan, tool or menu from it. A workspace drag
ends when its button is up, also when the release was consumed or never arrived (a look consumes
its own; the window lost focus). Entering or leaving an editor drops every drag on both sides: the
view's (`View3D.EndDrags`: relative mouse let go, the cursor back where the press was, a fly
ended), the workspace's and its middle pan (mouse capture released); a button held across it is
nobody's until pressed again, so Tab during a look leaves nothing panning or hidden. The script
verb `workspace` logs the state, the camera and who holds what; `workspace mark` remembers the
camera, `workspace expect still|moved|idle|menu|nomenu` checks it.

## Side panels

The editor has one left panel, the **outliner**, and one right panel, the **inspector**, at the
root of the workspace: the same two panels in the workspace and in every document editor
(`Workspace.UpdateUI`). An editor only fills them (`DocumentEditor.HasOutliner`, `HasInspector`):

- outliner: the editor's own tree (a mesh's objects, a level's pieces, a vfx's stack, a sprite's
  layers), else the project tree (below; a document picked there opens in its editor);
- inspector: the editor's properties, else a short hint ("Nothing to inspect"); in the workspace,
  the selected document's properties, else "Nothing selected".

Each side has **one width**, dragged by its splitter in any mode and the same in all of them, and
**one shown/hidden toggle**: the toolbar's buttons (the outliner's at the left end, next to the
menu; the inspector's at the right end), or the command palette's Toggle Outliner / Toggle
Inspector. Both are user settings (`.noz/project.cfg` `[workspace]`: `show_outliner`,
`show_inspector`, `outliner_size`, `inspector_size`). The outliner is at least 262 wide (the vfx
stack's longest row), the inspector 150. A small window squeezes both by one rule for every mode
(`Workspace.FitPanels`: the middle keeps 40% of the width; only that frame's widths change, the
dragged ones come back when the window grows); their content copes with any width (names and
labels end in an ellipsis). Since nothing about the open editor goes into the layout
(`Workspace.PanelWidths`), entering or leaving an editor (Tab) leaves the middle, the view
between the panels, exactly where it was.

The script verb `workspace panels` logs both panels and the middle in window pixels;
`workspace panels mark` / `workspace panels expect same` check that they haven't moved (for
example across a Tab); `workspace drag outliner|inspector <dx>` drags a splitter,
`workspace outliner|inspector show|hide|toggle` toggles a side, `workspace trace <frames>` logs
them with the camera every frame, and `workspace savesettings` writes the user settings (an
automated run otherwise never does).

### The project tree

The project's documents in their folders **as on disk** (`ProjectTree`, drawn by
`Workspace.Outliner.cs`). The first source of `editor.cfg` `[source]` is the top level; every other
source is one folder of its own after it, so the engine's files don't mix with the game's. Such a
folder is named by what tells the sources apart, its name alone on the row: here `engine`
(`assets/engine`) and `graphics3d` (`assets/graphics3d`). Only folders
with documents in them show.

- **Folds** belong to the folder, by its path from the project. They and the **scroll** are the
  tree's own, not the UI's widget state (which is gone a frame after the tree stops being drawn),
  so they come back after an editor, nested ones too, after the panel was hidden, and when a
  document is added, removed or renamed. The open folders are user settings
  (`.noz/project.cfg` `[project_tree]`; a folder no longer on disk is dropped at the next save).
- **Search**, the box above the tree (it stays when the tree scrolls): the files every word
  matches, under their folders, all open. A word matches a file's name or the name of any folder it
  is in, whatever the case, so a folder found by name shows all it holds; a word with a dot is
  looked for in the whole file name (`figure.mesh`, `.anim`). Folding a folder in a search lasts
  until the words change; the kept folds never change. Escape in the box, or its x, clears it and
  the tree is back as it was, scroll included. The text stays across opening a document. An editor
  with an outliner of its own has no search box.

Only the rows in view are drawn, and the rows are made again only when the files, the folds or the
words change.

`workspace tree` logs it; `workspace tree expand|collapse <folder>`, `click|hover <folder|file>`,
`search <text>` and `clear` press and type as a person would (a row out of view is scrolled to
first), `scroll <offset>` scrolls; `mark` and `expect same` compare folds, search and scroll (across
a Tab, say), `expect open|closed <folder>`, `row|norow <folder|file>`, `rows <n>`, `files <n>`,
`scroll <offset>`, `search <text>|none`, `shown|hidden` check one thing
(`Workspace.Tree.Automation.cs`). A folder is named by its path from the project or as the tree
shows it (`assets/character/figure`, `character/figure`).

## The asset palette

Ctrl+P (`AssetPalette.cs`) lists every asset by name; a sound layer and a sprite field open the same
palette on one type, the sprites as a grid. A row is a square with the asset's thumbnail or its type's
icon, the name, and at the right, dim, its folder as the project tree shows it (`kit/ruin`,
`engine/shader`), which gives way when the name needs the room. The view is always so many whole rows
high: 8 in the list and 4 in the grid, fewer in a small window. Its sizes are in
`EditorStyle.AssetPalette`, the row's own and not the other lists' `List.ItemHeight`.

`workspace palette` logs what it shows; `workspace palette assets|sounds|sprites` opens it and
`workspace palette expect selected <name>|items <n>|closed` checks it (selected: its whole row is in
view).
