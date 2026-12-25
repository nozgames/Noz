# The engine (NoZ): its systems

A game engine written in C#: 2D at its core, a 3D extension in `src/NoZ.Graphics3D`. .NET 11; Windows (Win32, WASAPI, Direct3D 12) and macOS (AppKit, Core Audio, Metal), each on the engine's own platform code.

## Project Structure

```
NoZ/
├── src/
│   ├── NoZ.Engine/                  # the core and 2D
│   │   ├── Application/             # entry point, frame loop, time, cursor
│   │   ├── Assets/                  # Asset, its types, bundles
│   │   ├── Audio/                   # Audio, SoftwareMixer, the spatial model, the room
│   │   ├── Collections/             # NativeArray<T>, UnsafeList<T>, UnsafeSpan<T>, UnsafeRef<T>, NativeHashMap<T>
│   │   ├── Graphics/                # batching, shaders, sprites, text, skeletons, render textures, cameras
│   │   ├── Input/                   # keyboard, mouse, touch, pads, scopes
│   │   ├── Kdl/                     # the KDL 2 reader and writer of the text formats
│   │   ├── Navigation/              # the navigation mesh: bake, paths, crowd
│   │   ├── Network/                 # server and client, transports (loopback, UDP), deltas
│   │   ├── Physics/, Physics3D/     # 2D overlaps and casts; box traces against boxes and triangle meshes
│   │   ├── Platform/                # IPlatform, IGraphicsDriver, IAudioDriver, DesktopFiles
│   │   ├── Profiling/, Text/, Math/
│   │   ├── UI/                      # the immediate-mode UI
│   │   └── Vfx/                     # the 2D particle system
│   ├── NoZ.Graphics3D/              # meshes, animation, levels, light, shadows, post-processing, 3D effects
│   ├── NoZ.NetGame/                 # commands and snapshots of a Quake-style game (docs/NetGame.md); the engine never references it
│   ├── NoZ.Diagnostics/, NoZ.Diagnostics.Graphics3D/   # the channel into a running game; the film of its effects and characters
│   ├── NoZ.Windows/, NoZ.MacOS/, NoZ.Apple/, NoZ.D3D12/, NoZ.Metal/, NoZ.Steam/, NoZ.Cli/   # platforms and drivers
│   ├── NoZ.Generators/              # C# source generators
│   ├── NoZ.Editor.Import/           # source formats, documents, the import (no editor)
│   ├── NoZ.Editor.MeshTools/        # edits, merges and checks of a .mesh (no editor)
│   ├── NoZ.Editor/, NoZ.Editor.Graphics3D/ (.Kernel, .Anim)   # the editor and its 3D editors
│   └── Hosts/NoZ.Editor.Desktop/    # the editor's program
├── assets/                          # engine/ and graphics3d/ (shaders, .hlsl with a .metal twin), editor/
├── tests/                           # a project for each one tested
├── tools/                           # programs of their own: art/, design/, drive/, shaders/, sound/; migration scripts
└── docs/
```

Its build output goes to `artifacts/<project>/`, or where the `Directory.Build.props` of the game around it says.

## Core Systems

### Application & Game Loop (`src/NoZ.Engine/Application/Application.cs`)

Games implement `IApplication`: `Update()`, and as needed `UpdateUI()`, `LateUpdate()`, `LoadConfig()`, `LoadAssets()`, `WantsToQuit()`, etc.

Frame loop: `Time.Update → Input.BeginFrame → PollEvents → Input.Update → PreFrame → Graphics.BeginFrame → BeginFrame → UI.Begin → Update() → UpdateUI() → UI.End → LateUpdate() → VfxSystem.Update → Cursor.Update → Graphics.EndFrame`

### Graphics (`src/NoZ.Engine/Graphics/`)

Sort-based batched rendering. Key files: `Graphics.cs`, `Graphics.State.cs`, `Graphics.Draw.cs`.

- **Sort key**: the pass, then `Layer(12) | Group(16) | Order(16) | Index(16)`, built via `MakeSortKey()` ([graphics-instancing.md](graphics-instancing.md) "The draw sort")
- Commands sorted via `_commands.AsSpan().Sort()`, then `CreateBatches()` merges adjacent commands with matching state
- `SortKeyMergeMask = 0x7FFFFFFFFFFF0000` masks out Index bits for merge checks
- **Render passes**: `RenderTexture = 0` (offscreen, up to 64 a frame, each into a texture of its own) before `Scene = 1` (the main framebuffer). In 3D the shadow maps, the occlusion of what moves and other views go into the first; the world, its sky, effects and glow, then the UI, into the second (`src/NoZ.Graphics3D/README.md`)
- **Layers**: 0 to 4095 (`Graphics.SetLayer`), a game's to name. The UI draws on `UIConfig.UILayer` (1000 unless set), the cursor on the last
- **State management**: Single authority (driver `CachedState`), no redundant diffing. Driver resets state on every pass boundary.
- **Vertex types**: `MeshVertex` (standard), `UIVertex` (UI-specific format)
- **Bone texture**: 128 width x 1024 rows, 64 bones x 2 texels per bone (3x2 affine transform)
- **Limits**: 65536 vertices, 196608 indices, 10 texture slots, 64 render texture passes a frame
- **Blend modes**: None, Alpha, Additive, Multiply, Premultiplied, Max, MaxAddAlpha
- **Default draw order**: containers=0, images=1 (`ImageStyle`), labels=2 (`LabelStyle`) — groups same-shader draws
- Viewport clamping uses current RT dimensions, not always surface size

### UI System (`src/NoZ.Engine/UI/`)

Immediate-mode hierarchical UI built on `ElementTree`. Facade: `UI.cs`. Core: `ElementTree.cs` (partial class split across files).

**Key files:**
| File | Contents |
|------|----------|
| `ElementTree.cs` | Enums, structs, fields, Init/Shutdown, Begin/End, element allocation |
| `ElementTree.API.cs` | Public element creation (Size, Padding, Fill, Row, Column, Label, Image, Scene, etc.) |
| `ElementTree.Widget.cs` | Widget state, focus and capture |
| `ElementTree.Layout.cs` | FitAxis, LayoutAxis, GetElementSize, UpdateTransforms |
| `ElementTree.Input.cs` | HandleInput, popup auto-close, scrollable input, cursor |
| `ElementTree.Draw.cs` | Draw, DrawElement, DrawLabel, DrawImage, DrawScene, DrawScrollbar, debug dump |
| `ElementTree.Shape.cs` | `UI.Shape`: a filled polygon, its corners as fractions of the box, with a soft edge of a pixel |
| `ElementTree.EditableText.cs` | TextBox/TextArea editable text widgets |
| `ElementTree.PadFocus.cs` | Focus moved with a pad ([PadFocus.md](PadFocus.md)) |
| `UI.Button.cs`, `UI.Toggle.cs`, `UI.Slider.cs`, ... | The widgets, a file each |
| `UI.cs` | Public facade — delegates to ElementTree, manages camera, text buffer |
| `UI.Draw.cs` | `DrawTexturedRect` helper, mesh flush (used by ElementTree) |
| `HudStats.cs` | The stats a player can turn on, top left (FPS and ping; or where the frame went, the net and the player): a game hands in its style and numbers and adds rows of its own |

- **Element types**: Widget, Size, Padding, Fill, Margin, Row, Column, Flex, FlexSplitter, Align, Clip, Spacer, Opacity, Text, Image, Shape, EditableText, Popup, Cursor, Transform, Collection, Scene, Scroll, Track
- **Layout**: Flexbox-inspired axis-independent layout. Size modes: Default, Percent, Fixed, Fit. Alignment: Min, Center, Max.
- **Building pattern**: `ElementTree.BeginSize(...)` ... `ElementTree.EndSize()`. UI facade wraps with style structs.
- **Input**: `UI.IsHovered()`, `UI.WasPressed()`, `UI.IsHot()`, `UI.SetHot()`, `UI.ClearHot()` (the widget that holds the mouse or the keys) — all delegate to ElementTree
- **Input inside popups**: Use `UI.IsDown()` / `UI.WasPressed()` instead of `Input.IsButtonDown()`. When popups are open, the UI system consumes the mouse button via `Input.ConsumeButton()`, making raw `Input.IsButtonDown()` return false. `UI.IsDown()` checks the pre-consumption state.
- **Element positioning**: During the UI build phase, the current frame's elements have uninitialized `WorldToLocal` matrices (lazy-computed on first access for input). Use `UI.GetElementWorldRect(id)` to get the previous frame's laid-out rect.
- **EdgeInsets constructor**: `EdgeInsets(top, left, bottom, right)` — note the TLBR order, **not** TRBL. `L` is the 2nd parameter, `R` is the 4th.
- **Rendering**: Custom `UIVertex` mesh, renders on `UIConfig.UILayer`. Commands with custom meshes need contiguous index merging.
- **Limits**: 4096 elements a frame, 1024 widgets, 256 KB of texts and widget state (double-buffered, so it lasts from frame to frame), 512 deep, 4 popups. What there is no room for of the first three is left out of the frame, with one line in the log; a box being typed in keeps its text
- **Long lists**: a list draws only the rows in view, so its length costs nothing: `UI.BeginCollection` for a grid or rows of one height, `EditorOutliner.RowOutOfView` for the rows of an editor's outliner
- **Scaling**: `UIScaleMode` with reference resolution for responsive design

### Asset System (`src/NoZ.Engine/Assets/Asset.cs`, `AssetDef.cs`)

- **Types**: Texture, Sprite, Animation, Skeleton, Font, Shader, Sound, Atlas, Vfx, Scene, Bundle, Lua, Event, Bin (`AssetType.cs`); the 3D extension registers its own (`Graphics3DModule.RegisterAssetTypes`: Mesh, SkinnedMesh, Level3D, Vfx3D, ...)
- **Loading**: `Asset.Load<T>(type, name)` — platform stream → embedded resource fallback → per-type deserialization → registry cache
- **Binary format**: Header (4-byte signature + type + version + flags) then type-specific data
- **Key asset classes**: `Texture`, `Shader`, `Font`, `Sprite`, `Atlas`, `Sound`, `Animation`, `Skeleton`, `Vfx`

### Input System (`src/NoZ.Engine/Input/Input.cs`)

- **Button states**: Physical, Logical, Pressed, Released, Repeat, Consumed
- **Scoped input**: Stack-based scopes for popup priority (prevents input leakage)
- **Repeat timing**: 0.4s initial delay, 0.05s repeat interval
- **Input codes**: `InputCode` enum covers keyboard, mouse, gamepad

### Audio (`src/NoZ.Engine/Audio/Audio.cs`)

- `IAudioDriver` abstraction. `Audio.Play(sound, volume, pitch, loop, pan)` (equal-power pan), `Audio.PlaySpatial(sound, volume, pitch, loop, in AudioSpatial)` / `Audio.SetSpatial(handle, where)` for a voice placed around the listener's head (`AudioSpatial.FromWorld`: direction in listener space, distance, occlusion 0..1), `Audio.SpatialMode` Headphones (default) / Speakers / Off, `Audio.Muted`. `SoundHandle` for instance control. The drivers (WASAPI on Windows, Core Audio on a Mac) feed the engine's `SoftwareMixer` (`src/NoZ.Engine/Audio/SoftwareMixer.cs`): 44.1 kHz stereo float, gains and filter settings ramped across each block (no clicks), interpolated pitch, soft clip; a spatial voice goes through a spherical-head model (`src/NoZ.Engine/Audio/AudioSpatial.cs`, `SpatialModel`: Woodworth arrival delay per ear, head-shadow shelf, broadband level difference, a frontal presence peak and a graded rear high shelf for front/back (live knobs: diag `spatial knobs|set|reset`), air absorption by distance, an occlusion low-pass), about 0.35 ms per 10 ms block for 104 moving voices in Release; mixer cost counters on `SoftwareMixer` (`Audio.Mixer`), `StartCapture` records the mix to a buffer. `Audio.Muted` mixes as usual and writes silence. `Audio.Room` and `Audio.RoomShape` give the spatial voices a room's echo. Reference: `docs/Audio.md` (the model, its constants, the room). Which sounds play, and their tuning, are the game's.
- One music track that cross-fades (0.5 s) into the next or out when stopped. Volume hierarchy: Master, Sound, Music. 132 voices (`SoftwareMixer.MaxSources`). Which sounds a game plays when, and how many of a kind at once, is the game's.

### VFX System (`src/NoZ.Engine/Vfx/`)

- **Pools**: 4096 particles, 2024 emitters, 256 instances (fixed-size, no GC)
- **Hierarchy**: Instance → Emitter → Particle
- **Curves**: Linear, EaseIn/Out, Quadratic, Cubic, Sine
- **Text format**: `.vfx` files with curve syntax (`start => end : ease_type`), parsed by editor, exported as binary
- **API**: `VfxSystem.Play/Stop/Kill/IsPlaying/Clear`, returns `VfxHandle`
- Renders on the layer its `Play` is given, with a single shader, the white texture and vertex colours
- **3D VFX** (`src/NoZ.Graphics3D/Vfx`, `.vfx3d` text in Unity Particle System vocabulary, authored by agents or in the editor): format reference, runtime API, pools and agent workflow in `docs/Vfx3D.md`. A game plays them from its client, for show only, and does well to have diagnostic commands that play, stop, freeze, step and count them. Soft particles (`softParticles near far`) and the Collision module (planes, or world = the client's level collision, 1024 rays a frame) run in game and editor preview.

### Physics (`src/NoZ.Engine/Physics/`, `Physics3D/`)

2D: triangle overlap, line intersection, point-in-polygon, raycast, circle cast, collision bounds. 3D: a box or a line traced against boxes and triangle meshes (`BoxTrace`, `CollisionMesh`, `MeshTrace`), a world of moving shapes (`CollisionWorld`). No rigid bodies; the ragdoll solver is the 3D extension's. Boxes that come and go while playing (walls that players build) are put into the world and taken out by a handle (`CollisionWorld.InitLoose`, `SetLoose`, `RemoveLoose`).

### Animation & Skeleton (`src/NoZ.Engine/Graphics/Animation.cs`, `Skeleton.cs`, `Animator.cs`)

- Keyframe-based bone animation with easing/interpolation
- `Animator`: play/pause/stop, speed multiplier, event callbacks
- `Skeleton`: bone hierarchy with parent-child transforms
- GPU bone lookup via bone texture

## Shaders

HLSL, each with a hand-written Metal twin (`X.metal` beside `X.hlsl`, shared `noz.metali` / `lighting3d.metali`; binding contract in `src/NoZ.Metal/README.md`), in `assets/engine/shader/` (shared declarations in `noz.hlsli`) and `assets/graphics3d/shader/`. The editor compiles each `.hlsl` with DXC (SM 6.6) into `artifacts/assets/shader/<name>` (DXIL + bindings); editing a `.hlsl`/`.hlsli` re-exports. Compiled shaders are imported output, not in git: the game's in `artifacts/assets/` (`import`), the editor's own in `artifacts/editor/assets/`, which the editor imports headless (a child `import --project <the engine>`, `editor.cfg` `output_path`) before it starts when the folder is missing or stale (its stamp `artifacts/editor/assets.stamp` checked without the importer's code, a few ms: a pull with a new icon re-imports, a rebuilt editor alone doesn't; docs/EditorStartup.md "The order"); a sprite missing from the atlas is logged once at load and draws nothing. The D3D12 driver's own `depth_resolve` is compiled at build time by `NoZ.D3D12.csproj` with `dxc.exe` from the same pinned package.

| Shader | Purpose |
|--------|---------|
| `sprite.hlsl` | Sprite rendering with bone transforms, UV animation, texture array, vertex color |
| `text.hlsl` | SDF text rendering with outline support |
| `texture.hlsl` | Simple texture display |
| `ui.hlsl` | UI elements with border radius, shadows, gradients |
| `pp_*.hlsl` | Post-processing |
| `lit3d.hlsl`, `lit3d_textured.hlsl` | Greybox / textured 3D meshes |
| `lit3d_skinned.hlsl` | GPU-skinned characters (4 weights, joint palette texture at slot 2) |
| `sky3d.hlsl` | Level sky gradient, clouds, sun |
| `vfx3d.hlsl`, `decal3d.hlsl`, `shell3d.hlsl` | 3D effects, marks on surfaces, a skin over a mesh |
| `ssao*3d.hlsl`, `glow*3d.hlsl`, `sun_*3d.hlsl` | Occlusion from what moves, glow, the sun in the air |
| `outline3d.hlsl`, `hidden_*3d.hlsl`, `whole_*3d.hlsl`, `select_*3d.hlsl`, `id_mask3d*.hlsl` | Outlines, and the editor's marks |
| `lighting3d.hlsli` | Shared level environment (ambient, sun, fog, grade), baked light (texture, lamp masks, probes), crisp soft-edged sun shadows (the level's fixed map plus a live one, or cascades; deterministic tent PCF) + clustered point lights for every lit shader |

## Platform Layer

- **IPlatform** (`src/NoZ.Engine/Platform/IPlatform.cs`): Window, events, display scale, clipboard, cursor, persistent data, URL open
- **IGraphicsDriver**: GPU resources, render passes, state management, shader compilation
- **Windows** (`src/NoZ.Windows/`, NoZ.Windows, its README): `WindowsPlatform` on Win32 (window, keys by scan code, text, mouse, raw-input relative mouse with the cursor clipped and hidden, XInput gamepad, clipboard, cursors) and `WasapiAudioDriver`; no packages, no native libraries. `--background`: `WS_EX_NOACTIVATE`, shown without activating at the bottom of the z-order, no focus, relative mouse or capture. `NOZ_REAL_INPUT=1` (environment) on a background run lets a test drive it with posted `WM_` messages (focus reported, relative mode from `WM_MOUSEMOVE`, the person's cursor left alone).
- **macOS** (`src/NoZ.MacOS/`, NoZ.MacOS, its README): `MacPlatform` on AppKit through the Objective-C runtime (`src/NoZ.Apple/ObjC.cs`, shared with Metal) and `AppleAudioDriver` on a Core Audio output unit. `--background`: an accessory app (no Dock icon or menu bar) whose window is ordered back and can't become key, so no focus, relative mouse or capture.
- Both use the engine's `DesktopFiles` (asset files, persistent data, `NOZ_DATA_DIR`), `SoftwareMixer` and `UdpTransport` (`src/NoZ.Engine/Network`).
- **Metal** (`src/NoZ.Metal/`): macOS driver, hand-written objc_msgSend bindings, same features as D3D12 except device-lost recovery; MSL compiled from source at load; Metal's own depth resolve (Max).
- **Steam** (`src/NoZ.Steam/`, NoZ.Steam, its README): Valve's `steam_api` through its flat C functions and function pointers, loaded at start (missing means "Steam off"), and `SteamTransport`, an `INetTransport` over Steam's P2P sockets through Valve's relay (its README). Starting it, lobbies and invites as a player sees them are the game's.
- **D3D12** (`src/NoZ.D3D12/`): the Windows driver. Bindless SM 6.6, 2 frames in flight, reversed-Z depth (near 1, far 0, clear 0, Greater), scene MSAA (`GraphicsConfig.SceneSampleCount`) into driver-owned targets resolved to the back buffer, MSAA with depth resolve, depth-only render textures (`Depth32F`) and a comparison sampler (`NOZ_SAMPLER_COMPARISON`).

## Editor (`src/NoZ.Editor/`)

- **Without an editor**: the documents (what a source holds, how it is read, written and exported), `Project`, undo and the import are `src/NoZ.Editor.Import`; edits, merges (its clips' `.anim` files too) and checks of a `.mesh`, and the merges of a `.vfx3d` (`Vfx3DMerge`) and a `.level` (`LevelMerge`), are `src/NoZ.Editor.MeshTools`, built on it. Neither references an editor and no engine or game project references them (`tests/NoZ.Editor.MeshTools.Tests`). A tool registers the 3D documents with `Graphics3DImport.RegisterDocumentTypes` and the merges for files another program wrote with `MeshMerge.Register`. How a type of document looks and what edits it is the editor's: `DocumentView` (`DocumentView.Set<T>` for one from outside).
- **Two at one file** (`Document.cs`, `DocumentNotes`, `OutsideFile`): the user and an agent may write the same source. Unsaved edits are never dropped for a change on disk, and a save never writes over one it hasn't seen: a `.mesh` with its clips is put together (`docs/MeshFormat.md` "Two at one mesh"), a `.vfx3d` and a `.level` too (`MergedDocument`; what counts as one thing: `Vfx3DMerge.cs`, `LevelMerge.cs`), any other type keeps the other version beside the file as `<file>.theirs` (never imported; git ignores it: a game puts `*.theirs` in its own `.gitignore`). The workspace says what happened in a line along the bottom of the window, and what couldn't be saved. Closing the window over a file that can't be saved keeps the editor open and says which and why; its Quit, and an end nothing holds up (a shutdown of the system, `IApplication.BeforeQuit`), keep the state as `<file>.unsaved` (ignored the same way: `*.unsaved`), which every start names until it is gone (`Project.KeepUnsaved`).
- **Document editors**: Texture, Sprite, Font, Skeleton, Animation, Atlas, Shader, Sound, Vfx
- **Tools**: Move, Rotate, Scale, Pen, Knife, BoxSelect, SpriteSelect, BoneSelect, Rename, Curve
- **Font import** (`src/NoZ.Editor.Import`): TTF parsing (`TrueType/TrueTypeFont.Reader.cs`) → SDF generation (`Msdf/Msdf.Font.cs`) → binary font asset (RGBA8 atlas)
- **SDF generation**: Multi-channel signed distance fields (MSDF algorithm) for sprites and fonts. Port of msdfgen by Viktor Chlumsky.
- **Asset pipeline**: Source files → Importer → binary assets. AtlasManager for texture packing. AssetManifest for registry.
- **Project init**: `--init --project .` scaffolds game project from embedded templates
- **Nested editors** (`docs/NestedEditors.md`; `DocumentEditor.OpenNested`, `Workspace.Nested.cs`, `View3D.Nested.cs`): an editor opens a document it refers to as an editor nested in itself, edited in its context (Unity's prefab stage): the opener stays alive, suspended, and is drawn as the backdrop; it comes back as it was. A mesh's effect at its bind on the pose (no stand); a holder's prop mesh on its bone, every mode, Animate on the prop's own timeline (a staff in a hand, a scope on a gun); a level's placed mesh or entity at its placement (Tab on the active one, Open in Context, its outliner row's double click; Tab back keeps it selected; the level's selection has the kits' orange outline; there, as when it is opened alone, a static mesh's parts (its face groups) are selected by a click with the same outline, their PARTS rows have the effects' eye, Tab edits the active part in place (only its faces editable, the others drawn) and Tab comes back with it selected; `meshkit select part:<name>`, `meshkit expect editing part:<name>|none`); a kit's item or body in the kit's context (the kit drawn around it, posed as it is: its other items, props and effects; the body drawn once, by the kit when the item's body is worn; only the item is picked or painted; its outliner's MESH rows have an eye per kit part on the kit's hide set; Tab in a kit opens the selected part and closes back to it; `meshkit context`, `meshkit expect context drawn|posed|rest|body|omits …`); a plain variant's parent in isolation. The breadcrumb (root first, a click closes back to a crumb) and the context eye sit at the head of the toolbar; 4 deep at most; Tab closes one; closing neither saves nor discards, every document keeps its undo; a parent shows the child's unsaved edits once it resumes (a prop, an effect, a kit's item or body, a variant's parent, a level's placed `.mesh`; not yet a level's placed entity) without being modified itself, and exports stay file-based (`meshkit expect item <n> edited|file`, `meshvariant expect resolved edited|file`); an open from the workspace, the palette or a script's `open` starts a new root. An editor implements `TryGetContextFrame` / `DrawBackdrop` as a parent and places its content at the context frame as a child; one that does neither still nests in isolation. Any "open what this refers to" in an editor goes through this, never a jump. Verbs: `nested [close [n]|root|context on|off|hovercrumb <i>|expect depth|top|chain|context|frame|shown|backdrop …]`, `mesheffects open <n>`, `meshprops open <n>`, `level open <name>`, `level tab`, `level expect nested <name>|none`, `level expect outline <name> selected|active|none|count <n>`; `state` shows the chain.
- **Live capture** (`docs/LiveCapture.md`; `src/NoZ.Editor.Graphics3D/Live/`): a webcam tracker the user runs (XR Animator, TDPT: anything sending the VMC protocol, OSC over UDP) to 127.0.0.1:39539 poses the open character in the mesh editor (Animate's LIVE section: Live, Port (edited while off), the status line, Calibrate and Record after a countdown (Calibrate in 5 s, Record in 3 s, pressed again: cancel), a take's Length (stops by itself; Stop stops at once), Smooth; the stream's switches fold under them (**Stream**: Handed Left/Right, Rest T-pose/Stream, Facing 0/90/180/270, Reset; each tooltip says what looks wrong; applied live and kept across restarts in `.noz/project.cfg`, group `live`, with the port, Smooth and the countdowns)); while LIVE is on the view shows in large type the countdown, CALIBRATED, REC and its seconds, and a stalled stream, with a tick and a tone (silent when scripted), for a performer 3 m from the desk; kits, held props, sockets and effects follow as under a clip. Takes go to `artifacts/art/mocap/<body>/take_NNN.anim` (the project's `editor.cfg` `staging_path`) (+ `.json`, the raw `.vmc`; a kit records into its body's folder), listed after the clips tagged `take`, never saved with the mesh; a take's row menu renames, deletes or retargets again its files. The receiver is loopback only and off unless turned on. The stream's handedness, rest and facing are unverified until a real tracker's log is read; a recorded session is studied without the performer (LiveCapture.md "Studying a session"): `meshlive replay <file.vmc|take> [--speed x] [--loop true] [--from s] [--for s]` (into the receiver with its own timing; `--speed 0` / `replay step <n>` holds a frame), `meshlive describe [file.vmc|take]` (rate, bundling, bones, the readings of handed x rest scored against a T-pose and standing, best first; JSON), `meshlive retake <take> [--write true]` (again from its `.vmc` with the current switches; the worst joint's change; writes `.anim`/`.json` only), `meshlive log <file> [s]`. Without a camera: `noz vmc send <mesh> <clip>` (the editor executable) or `meshlive send <mesh> <clip> [s]` plays one of our clips out as a tracker would. Verbs `meshlive on [port]|off|port <n>|status|calibrate [s]|calibrate cancel|record start [name] [--in s] [--for s]|record stop|record cancel|takes|take rename <n> [<new>]|take delete <n>|smooth on|off|handed left|right|rest tpose|stream|turn <deg>|reset|stream open|close|replay …|describe …|retake <take> [--write true]|expect stream <h> <rest> <turn>|expect replay playing|stopped|held <n>|expect describe <h> <rest>|expect retake below|above <deg>|expect receiving|mapped <n>|joint <b> rotated <deg>|take <n> frames <f>|no take <n>|recording on|off|overlay <text>|none` (no seconds: the panel's countdowns; 0 = now); `state` shows `live`.
- **Paint mode view buttons** (`MeshPaintViewButtons.cs` on `View3D.ShadingButtons`): in the mesh editor's UV paint (4) Material = colour, Solid = tone (each corner's position along its gradient as unlit grey, 0 black to 1 white), Wireframe = a toggle drawing the wire over the surface; weight paint (5) has the same wire toggle over the heat map. The choices are the paint modes' own, kept in `.noz/project.cfg` (`view_3d shading_mesh_paint`, `wire_over_mesh_paint`, `wire_over_mesh_weight`); Shift+Z, the Shading commands and `view3d shading` press the same buttons. Verbs: `meshpaint view tone|colour | wire on|off | expect view|wire …`, `meshweight wire on|off | expect wire …`, `view3d shading hover <mode>`, `view3d expect button <mode> on|off`.
- **The view's tool column** (`View3D.Tools.cs`, the mesh editor's `MeshEditor.Tools.cs`; graphics3d README "The view's tool column"): icon buttons top left of a 3D view, per mode, one lit, a tooltip each; the choice kept per mode for every mesh and across restarts (`.noz/project.cfg`, `view_3d tool_<kind>`). Edit 1 / 2 / 3: Select, Knife (K; a click starts the cut there); UV paint (4): Soft (relative: drag raises, Ctrl lowers), Hard (absolute: toward Position on the chosen gradient, Strength squared of the way a stroke, faces on another gradient taken onto it at Position), Face, Fill (a click fills the face's joined same-gradient region; Shift+K still fills the selection); weight paint (5): its own Soft, Hard; View, Animate, Ragdoll: Select. Shift+B under Hard, Face and Fill sets Position: the strength's circle filled with the gradient's colour there, the number beside it. Another 3D editor adopts it by setting `View.Tools`. Verbs: `view3d tools`, `view3d tool <name>|hover <name>`, `view3d expect tool [chosen] <name>`, `meshpaint fillat <x> <y>`, `meshpaint brushcontrol expect position|shiftb strength|position`; `state` has `view3d.tool`.
- **Paint selection mask** (`MeshEditor.PaintMask.cs`; README "Mesh UV paint", "The selection mask"): in UV paint (4) and weight paint (5), faces selected in 1 / 2 / 3 are the mask: the brushes, Face and Fill paint only them, the faces outside are drawn dark (Material: the vertex colour at 0.3; tones and the heat map dark diagonal stripes, `weight3d` reading the second UV's y), nothing selected paints every face shown; M or the panel's Mask row turns it off and on (on by default, `view_3d paint_mask` in `.noz/project.cfg`). UV paint: a corner shared with a face outside never changes that face (the mask's edge becomes a hard tone edge); weight paint: the selected faces' vertices, the edge ones too. Hidden faces never. Verbs `meshpaint|meshweight mask [on|off|toggle] | expect mask on|off|active|inactive`; `state` has `paintMask`.
- **Transform orientation** (`View3D.Transform.cs` "orientation"; `Editor3DViewSettings.Orientation`, kept in `.noz/project.cfg` as `view_3d orientation`; the graphics3d README's Transform orientation): L, or the view toolbar's orientation button (its icon the one chosen, its tooltip naming it), cycles what X / Y / Z lock to in G / R / S, Blender's: Global (the default: the world's axes, X right, Y up, Z toward the front view's eye, under both navigation schemes, coloured as the corner gizmo and the floor lines: X red, Y green, Z blue; nested in a turned placement, the world's turned back into the document's space), Local (the selection's own: the mesh's own axes in 1 / 2 / 3, its placed ones when nested; a bone as posed on a clip; at the Bind Pose a bone, socket, prop, effect or camera as placed) and Normal (the mesh editor's 1 / 2 / 3: **Y along the selection's normal**, Blender's Z; faces: their area-weighted normal, X the active face's longest edge; edges: their faces' average, X along the edge; vertices: their faces' average; `MeshNormalFrame.cs`), before or during a transform. A mode without the one chosen falls back (Normal to Local, Local to Global; normals that cancel: Global, the header says so) and keeps the setting. The axis key twice switches the lock to the other orientation (Global from Local or Normal; from Global, Normal in 1 / 2 / 3, else Local: G Y Y moves a face along its normal), a third time frees it; Shift+X / Y / Z locks the plane across the axis. The header says `(local)` / `(normal)` and a small triad shows the frame in force. A target gives its frames through `IView3DTransformTarget.LocalFrame` / `HasLocalFrames` and `NormalFrame` / `HasNormalFrames`. Verbs: `view3d orientation [global|local|normal|cycle]` (`toggle` = `cycle`), `view3d expect orientation global|local|normal`, `meshxform grab|rotate|scale <v> [axis|plane x|y|z] [other]`.
- **Proportional editing** (`View3D.Transform.cs` "proportional"; `Editor3DViewSettings.Proportional` / `ProportionalSize`, kept in `.noz/project.cfg`): W (Blender's O), or the view toolbar's Proportional Editing button, in the mesh editor's 1 / 2 / 3: G / R / S also move the unselected vertices within the size of a selected one, by a smooth falloff (Blender's); during a transform the wheel, [ / ] and Page Up / Page Down set the size (a dashed circle shows it, the header ends with it). Verbs `view3d proportional [on|off|toggle|size <m>]`, `view3d expect proportional on|off|size <m>`.
- **Annotation mode** (F11; `docs/Annotate.md`; `EditorRecorder.cs`, `View3D.Annotate.cs` and each 3D editor's `*.Annotate.cs`; the tool itself in `src/NoZ.Diagnostics/Annotate`, shared with the game): the picture held, red marks, a text box, Enter saves a note with what the editor showed and what is under each mark. An editor adds its part through `IAnnotatedEditor` and a registered state; `view3d camera <yaw> <pitch> <m> <x> <y> <z> [persp|ortho]` puts a view back.
- **Style**: `EditorStyle.cs` for editor UI theme (the UI font is one line, `EditorStyle.FontName`: Roboto Medium)

## Dependencies

| Package | Project | Purpose |
|---------|---------|---------|
| `SixLabors.ImageSharp` | Editor, Import | Image processing |
| `Clipper2`, `LibTessDotNet` | Editor, Import | Polygon clipping and tessellation |
| `CrypticWizard.RandomWordGenerator` | Import | Names for new documents |
| `Microsoft.Direct3D.DXC` | Import, D3D12 (build) | HLSL → DXIL compiler (version pinned in `Directory.Build.props`) |

Engine itself has zero external dependencies.
