# The editor's start

The editor's window appears at once and keeps answering (it can be moved, sized and closed) for
the whole start, on a busy machine too. Windows calls a window "Not Responding", and won't let it
be moved or closed, once its thread has gone 5 s without reading its messages; the start used to
load the whole project between showing the window and its first frame (3 to 13 s without a read,
"Not Responding" on most cold starts). Now nothing long runs on the editor thread between two reads
of the window's messages.

## The order

0. `Program.Main`, before anything else (`EnsureEditorAssets`): the editor's own assets
   (`artifacts/editor/assets`: its UI's sprites, fonts and shaders, imported from the engine's own folder) are
   brought up to date. Their import stamp (`artifacts/editor/assets.stamp`, the command-line
   import's, below) is checked without the importer's code line (`ImportStamp.Take(..., code:
   false)`, `HoldsWithoutCode`): a few milliseconds (about 400 files listed and stat'ed). When it
   holds nothing else happens; when the folder is missing or anything it records changed (a
   source added, removed or touched, `editor.cfg`, the output, the generated
   `EditorAssets.cs`: a pull bringing a new icon) a child `import --project <the engine>` runs first
   and logs `The editor's own assets are stale` (or `missing`). A rebuilt editor alone doesn't
   re-import them (the code line is left out). A failed import of stale assets is logged and the
   editor starts on what is there; a sprite then missing from the atlas draws nothing (below).
1. `EditorApplication.Run`, before the window: `Project.BeginPrefetch` (every `.mesh` and other
   prefetched source parsed on workers) and, in `Application.Init`, `IGraphicsDriver.BeginInit`
   (D3D12: the factory, adapter and device, the driver's load, on a worker).
2. `Application.Init` makes the window and shows it, filled with
   `ApplicationConfig.BackgroundColor` (the editor's workspace grey) until the first frame is
   presented. Between its steps (audio, graphics, the editor's own assets, text and UI) it reads the
   window's messages (`IPlatform.PumpMessages`: read and answered, what they mean delivered by the
   first frame's `PollEvents`); the D3D12 driver does too between its own steps and while it waits
   for the device.
3. `EditorApplication.BeginLoadProject` starts the project's load and the loop starts: from the
   first frame the editor draws the workspace grey with a quiet line saying what is loading
   (`UpdateLoading`).
4. Every frame `UpdateLoad` runs one stage of the load (`LoadStage`):
   - `Discover`: a worker finds the sources, waits for the prefetch and resolves each file's type
     (`Project.BeginInit` / `IsDiscovering`; resolving reads files: `.meta`, a mesh's bones); the
     editor thread then makes the documents (`Project.FinishInit`).
   - `Documents`: the documents' loads and then their `.meta`, a slice a frame within
     `LoadBudgetMs` (`Project.BeginLoadAll` / `LoadSome`).
   - `Palettes`, `Atlas` (the sprite atlas packed and uploaded), `Exports` (what is stale queued,
     the watchers started), `Manifest`: one each a frame.
   - `PostLoad`: the documents' post-loads (GPU uploads), a slice a frame
     (`Project.PostLoadSome`); the project is initialized when the last is done, and in the same
     frame the workspace is made (`Workspace.Init`, the user's settings) before anything draws it.
5. Then the work the load left for later runs a little each frame: stale exports
   (`Project.ExportStartupSlice`, 8 ms), background imports landing, what workers hand back
   (`EditorApplication.RunOnMainThread`, 8 ms a frame, `MainThreadQueueBudgetMs`), thumbnails.

`EditorApplication.LoadProject` (a project from a sync) runs the same stages at once. A headless
`editor import` calls `Project.Init` and `LoadAll`, which do the same work in place (see "The
command-line import" below).

Until the project is loaded the editor runs nothing that needs it: the workspace's late update,
automation steps and the work workers hand back wait; `--quit-after` counts from the first
interactive frame. Closed while loading, the editor keeps only the window's placement (the
workspace and documents were never all there to save).

## The startup timeline

The editor logs its start (`StartupTimeline`, `src/NoZ.Engine/Profiling/StartupTimeline.cs`), with
times since the process started:

```
Startup: +240 ms window shown
Startup: +613 ms graphics: device took 301 ms
Startup: +907 ms first frame
Startup: atlas packed sprites took 145 ms (in project: atlas)
Startup: +2777 ms first interactive frame
Startup: the window's messages unread for 358 ms, in frame: main-thread queue (322 ms of it paused for GC; last GC gen 2 compacting, heap 410 MB)
Startup: +12791 ms done, longest pump gap 550 ms; GC paused 2398 ms in all, heap 571 MB, working set 974 MB
```

- milestones: window shown, first frame, first interactive frame (the project loaded), done (10 s
  after the first interactive frame, `StartupWatchSeconds`);
- every named step of the editor thread that takes 50 ms or more (`StartupTimeline.Step`: the
  engine's start, the load's stages, the parts of a frame: `frame: exports`, `frame: workspace`,
  `frame: graphics end`, ...), and pieces of one that take 20 ms or more (`Detail`: a document's
  load or post-load, a pipeline made, an atlas packed, a thumbnail, an export, work handed back);
- a watchdog thread's warning whenever the window's messages go unread for 250 ms, with the step
  the editor thread is in and how much of the wait was the runtime's GC.

The game doesn't turn it on: its calls cost a static read and allocate nothing.

## Checking it

Start it in the background a few times and hold two numbers to a limit (a second is plenty) until the timeline's end:
from outside, the longest time the window went unanswered (a thread that sends it `WM_NULL` every 20 ms and times the
answers); from inside, the timeline's longest gap.

## The command-line import

`noz import --project <p> [--clean] [--force] [--times]` (
`ProjectImport.Run`, `Project.ImportAll`) loads every document, exports what is stale, packs the
atlas and writes the manifests, then exits:

- A load does only what finding the stale ones needs: a mesh's import of its source is not made at
  load there (`Project.DefersLoadImports`); its export makes it, and a document
  that asks for one (`MeshDocument.RequestSourceImport`) still gets it. The editor's own load is
  unchanged (its workers import every mesh from the first frame).
- Generated files are written only when their bytes change (`OutputFiles`: the `[manifest]`
  outputs such as `GameAssets.cs`, the game atlas), so an import that changes nothing leaves every
  write time alone and a build that checks write times has nothing to do.
- The stamp (`ImportStamp`, `<output_path>.stamp` beside the output folder, not in it): after an
  import that completed with no failed export, no error logged and nothing still stale, and during
  which no source, `editor.cfg` or importer file changed, it records the format's version, the
  project's folder, the importer's code (every assembly and executable beside it: name, size,
  write time, module version id), `editor.cfg`'s hash, every file under each source folder and the
  output folder (relative path, size, write time: listed and stat'ed, never read, folded into a
  count and two order-independent 64-bit sums per folder) and the size and write time of each
  generated file outside the output. The next import takes the same snapshot first; when it
  matches, it prints `Up to date (0.05 s, N files checked)` and exits without making a document.
  Any file added, removed, touched or resized there, another build or configuration of the
  importer, a copied project, an edited `editor.cfg` or a generated file touched or gone makes it
  import as before. `--clean` (the output emptied first) and `--force` delete the stamp and
  import in full; the stamp is deleted before every import starts.
- One import at a time writes a project's assets (`ImportLock`, `<output_path>.lock` beside the output, a file
  held open), whoever starts it: a script, a tool, a server, the editor for its own assets. A second one says
  once whom it waits for (`Waiting for another import of this project: process 1234 (noz), since 14:03:05`), then
  does what is left, mostly nothing. The system lets go of the file when the program ends, however it ends. A
  file that can't be opened for another reason is an error that says it, and after 30 minutes a wait is one
  too. An open editor takes the lock for the frames in which it exports and never stands still for it: while an
  import has it, its exports wait in their queue, and a project that is being opened waits before it asks what is stale.
- `<output_path>.importing` is there from an import's first change to its end, so also after one that was
  killed. The start scripts (`tools/eng`) and the drive tool import first when they see it. What was being written when the
  import was killed stands in the lock file; the next one deletes that and makes it again. An import that ends with failed exports has ended:
  the file goes, and the game starts with what was made.
- An asset that no source exports any more (deleted, renamed, `export = false`) is deleted at an import's end, and
  one line says which. Only what an importer wrote: `<output_path>.written` beside the output lists that
  (`WrittenAssets`), and a file that isn't in it is never touched. What was left over before there was a list
  goes with `--clean`.
- A level is also stale when the code that makes one changed (the navigation's bake, the level builder,
  what reads its pieces): `LevelImportCode.Hash`, a hash of those source files taken by the build
  (`NoZ.Editor.Import.csproj` lists the folders), stands in each level's header. Only levels are
  made again by it. There is no number to raise.
- It reads nothing of the editor's own imported assets (`artifacts/editor/assets`), so it doesn't
  make them first; the editor imports them (a child `import --project <the engine>`) when it opens
  and they are missing or stale ("The order", step 0).
- A sprite the code names but the atlas lacks (an icon added to `EditorAssets.cs` whose import
  never ran) is logged once when it loads (`Asset not found` or `Sprite '<name>' not found in
  atlas`) and is left without frames; every sprite draw (`Graphics.Draw`, `DrawFlat`, `DrawRaw`,
  `DrawSliced`) returns before reading a frame it doesn't have, so it draws nothing instead of
  crashing (`MissingSpriteTests`).
- It runs on a Mac too, where the
  editor's window doesn't (`EditorApplication.Run` exits off Windows; `import` is routed before
  it). With no DXC there (`Dxc.Available`: Windows DLLs) a shader asset is written with no DXIL,
  its bindings and vertex hash still read from the HLSL's text and its Metal source packed as
  ever; on Windows such an asset is stale (`Document.IsExportIncomplete`, checked by
  `Project.IsExportStale`) and exported again, and the D3D12 driver refuses one by name. Mesh
  normals go through `DeterministicMath` (`acos`, the matrix inverse), so a Mac exports the same
  normals and a level's bake key (`LevelBakeInput`) as Windows.
- It ends with `Imported: N asset(s) exported in S s` (and why no stamp was written, when none
  was); `--times` adds the phases (stamp check, init and discovery, load, post-load, export, atlas,
  manifest, check, stamp), the exports by asset type (count, seconds) and the 10 slowest documents.

## What is left

The longest waits left are the runtime's garbage collections during the load (a blocking gen 1 or
compacting gen 2 of a heap near 1 GB: the prefetch's parses and the mesh imports' allocations on
workers), 0.2 to 0.8 s on a busy machine, and `Present` waiting for a GPU other programs keep busy.
`GCLatencyMode.SustainedLowLatency` takes the compacting collections away but leaves the heap at
about twice the size (1.1 GB against 0.5 GB); allocating less in the parses and imports is the
better cure.
