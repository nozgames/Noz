# Optional 3D editor

Reference `NoZ.Editor.Graphics3D.csproj` in a custom editor host. It depends on `NoZ.Editor`, `NoZ.Editor.Import`, `NoZ.Editor.MeshTools` and `NoZ.Graphics3D`, never on a game assembly. The documents, the import and the mesh edits this page describes are in the middle two, which need no editor (docs/Overview.md, "Editor"). Core NoZ editor excludes `ext/**` from compilation and has no extension references.

Register explicitly through the existing host callbacks:

```csharp
using NoZ;
using NoZ.Editor;
using NoZ.Editor.Graphics3D;

var config = new EditorApplicationConfig
{
    // Also set the usual title, project and editor paths.
    RegisterAssetTypes = Graphics3DModule.RegisterAssetTypes,
    RegisterDocumentTypes = () => Graphics3DEditor.RegisterDocumentTypes(
        new MeshPreviewSettings("my_mesh_shader")
        {
            TextureName = "my_texture", // Optional: null binds white.
            TextureFilter = TextureFilter.Linear,
        }),
    Update = Graphics3DEditor.Update,
};
```

Call `Graphics3DEditor.Shutdown()` before `Application.Shutdown()` and before replacing/shutting down a project. For headless imports, use the same registration callback, or `Graphics3DImport.RegisterDocumentTypes` without an editor; no GPU is needed to export a mesh. Shutdown releases thumbnail meshes, the thumbnail atlas, cached preview assets and event subscriptions. Register again for a new project.

The preview shader and optional texture are exported asset names in `Project.OutputPath`. The host supplies the shader: it must accept `MeshVertex3D`, use the supplied object-to-clip matrix and enable depth testing. Lit shaders can append `float4x4 normal_to_world` to their globals cbuffer after projection/time (byte 80), as described in the runtime extension guide. The optional texture is bound to slot 0. This leaves palette selection and lighting policy with the host. Missing shaders leave the document's icon visible until the shader is exported. Shader/texture exports invalidate cached thumbnails automatically.

Included tools:

- Only NoZ's own sources: `.mesh` / `.anim` (`MeshDocument`, a rigged one `SkinnedMeshDocument`, its subclass; keeping the `Mesh` document identity and `MESH` binary format), `.level` (`LevelDocument`), `.palette` and `.vfx3d`. There is no glTF, FBX or `.blend` importer: a model from another tool is converted to `.mesh` outside the editor and the engine (for example: `tools/art/MeshConvert`). `ImportedMesh`, `ImportedSkinnedMesh` and `ImportedSceneNode` (`ImportedMesh.cs`) are the importers' in-memory results; `SkinnedCompare` compares two `SkinnedMesh` exports.
- `TextureDocument` for standalone PNG/JPEG/TGA/WebP/BMP texture import, with point/linear filtering in the inspector.
- `MeshPaletteDocument` (`.palette`) and the **Palette** entry in the New menu: fixed 8×8-pixel cells, names, alpha, continuous multi-stop gradients, how a gradient shines ("Shine" below), and undoable PAL/GPL import. Token-based sources own optional generated PNG companions and export runtime textures and/or color constants. `IPaletteSource` connects these documents to the normal color picker; `EditorInspector.PaletteField` selects a stable cell from a specific source. Legacy `PaletteTextureDocument` PNG/metadata sources remain readable.
- `TextureAssetWriter` for shared RGBA8 texture export, also usable by host-owned image importers.
- **`View3D`, the 3D view every 3D document editor shares** (`View3D.cs`; `MeshEditor`, `LevelEditor`, `Vfx3DEditor`): one component instead of a camera and controls per editor. It owns the orbit camera (`OrbitView`: yaw and pitch shared by every view through `Editor3DViewSettings`; the projection is the view's own, not saved, so every editor opens in perspective; framed on a box or a sphere (Blender's View All / View Selected fit: half the box's largest side times `OrbitView.FrameMargin` 1.4, as a sphere seen whole in the lens's narrower angle), projected into the view rectangle (`View.ViewRect`: the viewport the person sees, between the panels and under the view's toolbar, or the editor's `View.ViewArea`, the vfx preview's half beside its text pane) at that rectangle's aspect (`OrbitView.ViewSize`), so the lens, 45 degrees vertical, is exactly what the view shows at any window or panel size, in perspective and orthographic (`view3d info` reports the measured `shown fov`, `View3D.MeasureFieldOfView`); the workspace camera's own pan and zoom don't move the 3D image, only the 2D overlays drawn through `View.ToWorkspace` use it), the controls (`View3DControls` actions; two navigation schemes, the editing keys Blender's in both: the saved setting `Editor3DViewSettings.Navigation`, `view_3d navigation unreal|blender` in the editor's settings, switched by the commands Navigation: Unreal / Navigation: Blender or `view3d navigation <scheme>`, applied by `View3DControls.Sync` / `SetNavigation`; **Unreal** (`ApplyUnreal()`, the default, Unreal Editor's viewport navigation): hold the right button to look (`OrbitView.LookBy`: the mouse turns the camera about the eye, the yaw about the world's up and the pitch about the view's right, Unity's turn (`SceneViewMotion`: 0.003 radians, 0.172 degrees, a GUI point; `OrbitView.LookRadiansPerPixel` = that times `LookSensitivity`, the saved `view_3d look_sensitivity`, default 1, over the display scale `OrbitView.PixelScale`: 0.115 degrees a pixel at 150 %, 11.5 degrees for a 100 px move; in relative mode a raw mouse count is taken as a pixel, `RawCountPixels`, what the cursor moves at Windows' default pointer speed without Enhance Pointer Precision), stopping a degree short of straight up or down; the eye stays and the orbit point swings round it at the same distance; it starts once the mouse has moved 3 px from the press, then in the platform's relative mode (the cursor hidden and held, no screen edge) and the cursor goes back where the press was; a background window, where relative mode is refused, turns by the cursor's moves), and while it is held (the plain right button only, `OrbitView.IsFlyDrag`: not during Alt + right's dolly) W S A D move along and across the view, E / Q up and down, Shift 5x, the wheel sets the camera speed (below: Unity's flythrough); a right click (let go without looking or flying) stays a click, a modal tool's (`OrbitView.TakeClick`, `View3D.ModalPresses`: the knife's cancel), and a look's release is consumed (no context menu); each button's drag has one owner: while the view's drag holds a button (`View.DragButton`, `DocumentEditor.ViewDragButton`) the workspace starts no drag, pan, tool or menu from it, and leaving the editor ends the view's drags (`View.EndDrags`, from `Dispose`: relative mode let go, the cursor back) and drops the workspace's (`docs/Workspace.md` "Mouse drags"); middle drag and Alt + middle pan, Alt + left orbits about the orbit point (at the look's angle a pixel, Unity's Alt + left orbit), Alt + right dollies (`OrbitView.Dolly`), the wheel moves the eye forward and back and never sticks (`OrbitView.WheelZoom` with `View3DControls.WheelThroughTarget`: the dolly's 10 % of the distance a notch, but at least a floor (`WheelNearShare` of that step at `OrbitView.FramedDistance`, the distance of the last frame: after Home the scene's scale, after F on a small prop or a vertex that prop's or vertex's, so a notch never jumps through what was framed) and at most a cap (`WheelCapRadii` 0.2 frame radii, at least `WheelMinCap` 2.5 cm, times the camera speed), the orbit point carried ahead once the eye would come nearer than `WheelPivotShare` of that distance: after Home the arms mesh steps 1.6 to 10.7 cm, the courtyard level 1.2 to 7.2 m, after F on a 0.25 m prop (0.46 m away) 4.2 cm down to 4.2 mm, on one vertex 1.7 mm; the eye never comes nearer than `MinDistance`, so a step never falls under 1.7 mm and forward never stalls; orthographic keeps the dolly); plain left drag stays box select (Unreal's left drag moves the camera; editing needs it here); **Blender** (`ApplyBlender()`): middle drag orbits (Blender's turntable, `OrbitView.TurntableSensitivity` 0.4 degrees a pixel over the display scale; the fly is the same as the Unreal scheme's), Shift + middle pans (Blender's: `OrbitView.Pan` moves the target across the view, what was under the mouse stays under it), Ctrl + middle, the wheel and the gizmo's zoom button zoom (Blender's, without Zoom to Mouse Position: `OrbitView.Dolly` moves the eye along the line to the target, nearer or farther within `MinDistance`..`MaxDistance`; the target and the field of view never change, so what is framed stays in the centre; orthographic changes its scale about the target), Alt + left orbits, Alt + Shift + left pans, Ctrl + Alt + left zooms (Emulate 3 Button Mouse), fly on the middle button (Unity's flythrough: while a middle drag is held the fly keys move the eye and the orbit point together and the mouse goes on orbiting about it; from the first fly key until the button is let go the wheel sets the speed instead of zooming); in both, fly (`View3DControls` `Fly` (the scheme's fly drag: its button with exactly its modifiers) and `FlyForward` / `FlyBack` / `FlyLeft` / `FlyRight` / `FlyUp` / `FlyDown` / `FlyFast`, W S A D E Q and Shift: the fly keys move the eye and the orbit point together by the same vector along the view, across it and along its up (`OrbitView.Fly`), the distance between them kept, with Unity's flythrough numbers (`SceneViewMotion.GetMovementDirection` and the default `CameraSettings`): the target speed starts at `FlyStartSpeed` 9 m/s times the camera speed (`OrbitView.CameraSpeed`, Unity's 0.01..2, default 1) and, below a level's size, times the frame's radius over `FlySizeRadius` 5 m (`FlySizeFactor`: Unity's speed is absolute, too fast for a 0.5 m mesh), grows `FlyAcceleration` 1.8x a second while a key is held (Unity's is unbounded; here at most `FlyMaxBoost` 20x the start, reached after 5.1 s), Shift `FlyFastFactor` 5x, a diagonal no faster (normalized); the velocity, kept in the view's axes so it turns with a look, chases the target as Unity's `AnimVector3` does when its target moves every frame (each frame restarts the 0.4 s quartic ease-out from where it is: rate 4 / 0.4 s, `FlyChaseRate`) and, once the keys (or the button) are let go, glides to rest over `FlyEaseSeconds` 0.4 s (the speed (1 - t / 0.4)^4 of the release speed, 0.08 s of it in all; `OrbitView.Glide`); a frame, a named view or a transform stops it dead (`ResetMotion`, Unity's on a LookAt); stepped in at most 1/240 s so frames cut it the same (`FlyHeldStep`, `FlyHeldDistance`). Measured with `view3d fly`: the arms mesh (radius 0.53 m) starts at 0.96 m/s, 1.15 m after 1 s held (1.64 m/s at release, 0.13 m of glide), 7.4 m after 3 s (5.3 m/s); the courtyard level (radius 36 m) starts at 9 m/s, 10.7 m after 1 s (15.3 m/s, 1.2 m of glide), 69 m after 3 s (49.6 m/s). The wheel during a fly or a look moves the camera speed as Unity's does, linearly in its `speedNormalized`: `CameraSpeedNotch` 0.03 a notch (Unity's 0.01 times the ~3 Windows reports a notch), 0.06 of speed, clamped to 0.01..2; every view shares it, saved as `view_3d camera_speed` (`Editor3DViewSettings.CameraSpeed`), and it shows for a second in the middle of the view (`Camera speed 1.06`, Unity's notification; `View3D.CameraSpeedNote`); an orthographic view turns perspective on the first fly key. While the button is held the fly keys are the view's alone: `View3DEditor.CaptureInput` (`DocumentEditor.CaptureInput`, before `PreUpdate` and the commands) consumes them, so no S, A, Shift+D, E or other command fires; let go, the keys are the editor's again), the orbit's pitch reaches straight up and down (a top view orbits a pixel's worth on its first pixel, no snap), one orbit point always (`OrbitView.Target`, the view's centre, `Distance` in front of the eye): only Frame / Frame Selected (set it), a pan and a fly (move it), a look (swings it round the eye) and Unreal's wheel (carries it ahead once reached) change it, an orbit or the dolly never does, Home frames the whole, F (and numpad .) frames the selection (Frame Selected, Blender's View Selected: the editor's `View.FrameSelection` bounds, else the whole, fitted tightly on their own size as Frame fits the whole (`OrbitView.FrameSelection`: a 1 cm face fills the view as a 1 m one does; a point, a zero-length edge or a sliver as a box `OrbitView.MinFrameHalfSize` (5 mm) round it, which is also `MinDistance`, the nearest a dolly goes, whatever the whole's size; the near plane is a hundredth of the whole's radius or a tenth of the distance, whichever is nearer, so nothing framed is cut); the `.mesh` editor's per mode, `MeshFrameTarget`: Animate the selected bone as posed (at Rest the selected socket's point, a prop's own sockets included, or the selected prop's geometry with its nested props), Ragdoll its body, weight paint the bone and the vertices it mainly deforms, View the outliner's bone, the select and UV paint modes the mesh selection at the drawn positions; F is the 2D workspace's frame key, so it frames in every 3D editor too (the vfx editor, which has no selection, frames the whole); Make Face is Shift+F in the `.mesh` editor), numpad 1/3/7 views with Ctrl for the opposite side (Blender's, in our Y-up space: front looks along -Z with +X right, back has +X left, right looks along -X with -Z right, left has +Z right, top looks down with +X right and -Z up, bottom looks up with +X right and +Z up; the camera's up is the orbit's own, `OrbitView.Up`, so nothing flips at or near straight up or down), numpad 5 orthographic, Shift+Z toggles Wireframe (and back to the shading before it), Alt+Z toggles X-ray, Tab leaves, and Blender's Auto Perspective (`View3DControls.AutoPerspective`, on in both schemes: a numpad view turns orthographic, orbiting or looking away from it turns perspective again, a drag or a script's `view3d yaw .. pitch ..` alike (`OrbitView.OrbitTo`); numpad 5 switches by hand and stays); `View.Commands(...)` turns them into the editor's commands, Shading: Wireframe / Solid / Material Preview among them), the toolbar (`View.ToolbarUI()`, drawn by `View3DEditor.UpdateUI` over the middle, or by an editor where its view is, as the vfx editor over its preview's half: a header strip along the top of the view laid out like Blender's 3D viewport header, made of `ViewToolbar` (src/NoZ.Editor/UI: `Begin`, `Button` with a tooltip, `Group` a segmented group, `Divider`; any view can use it): the editor's `View.ToolbarLeft` items on the left; on the right the editor's `View.ToolbarRight` items (the view's toggles: the bones, the level editor's Scene World and Snap, the vfx editor's stand and Scene World, and last `View.GridToolbarItem`, the grid shown or hidden, `View.ShowGrid`, also Ctrl+' (`View3DAction.ToggleGrid`; the 2D workspace's grid key, which the open 3D editor's command takes over: `CommandManager`)), a gap (`ViewToolbar.Gap`, counted when the strip plans its fold), the X-ray button (lit while on, greyed out but still pressable where the shading has no X-ray) and the shading modes, a segmented group of icons with the shown one lit. An editor's items are `View3DToolbarItem`s (an icon and a label; `OnPress` and `IsSelected` for a button, `Menu` for a menu button), so they can fold: when the strip is too narrow the editor's items and then X-ray with the shading modes go into an overflow menu at its right end (`ViewToolbar.Segment` / `Fits` / `Overflow`; a menu item becomes a submenu; `View.ToolbarFold`, reported by `view3d info` with the strip's width). The strip is a widget: a press on it, between its buttons too, never orbits or selects (`View.IsOverScene` is false over it, `IsOverToolbar` true; also over the panels beside the view, `Workspace.IsMouseOverViewport`); the views, the frames and the projection have no menu, only their keys and the navigation gizmo), the navigation gizmo (`View3D.Navigation.cs`, Blender's, drawn by `ToolbarUI` in the view's top right under the strip: an axis gizmo of our Y-up axes turning with the view, a ball at each end in the theme's axis colours (X red, Y green, Z blue; the positive ends filled with their letter and a line from the centre, the negative ends dimmer and hollow, nearer balls over farther ones, the one under the mouse lit, a negative one then showing its letter); a click on a ball looks along that axis from its side, the numpad views (X right, -X left, Y top, -Y bottom, Z front, -Z back; with Auto Perspective orthographic, as the keys), a click on the ball of the view shown goes to the opposite side, and a drag from the disc orbits; snaps are instant (the camera has no smooth view transition); no buttons under it (zoom and pan are the mouse's, perspective / orthographic Numpad 5); its tooltip names the active scheme's bindings (`View3DControls.DescribeMouse` / `DescribeButton`). Its widgets don't take presses (the view's input does, `UpdateNavigationInput`), and `View.IsOverScene` is false over the disc and the buttons, so box select, picking, the knife and G/R/S never see a press there and a press anywhere else is the scene's (`View.IsDragging` while one is held). Isometric, once in the old View menu, has no key (Blender has none): only the script verb `view3d iso` keeps it), the shading (`View3D.Shading.cs`, Blender's viewport shading: **Wireframe** draws every edge a line of constant pixel width (`LineMesh3D` and the `line3d` shader of the engine's graphics3d extension), a mesh's triangle edges with corners welded by position (`View3D.TriangleEdges`) or the editor's own (the `.mesh` editor and its props: the polygons' edges, sharp ones in Blender's cyan band), over a faint see-through tint of the surfaces (`DrawWireSurface`, `View3D.WireFaceColor`); always X-ray (below): back edges show, dimmer, and nothing hides the grid; **Solid**, the default, a light grey under studio lights that turn with the camera (key from above the viewer's left, fill from the right, a back light, a hemisphere ambient along the view's up, a small highlight: the `solid3d` shader and `SolidParams3D.Studio`), no texture or level environment; **Material Preview** the preview material lit by the view's world (`View3D.World.cs`, Blender's Material Preview world: `View3DWorld` with a name, a `LevelEnvironment` and a revision; the built-in `View3DWorld.Studio` has no environment, so the shaders keep their own light, the look Material Preview always had; an editor offers its own world as `View.World`, shown when `View.SceneWorld`, Blender's Scene World toggle, is on: off by default, saved per kind of editor as `view_3d scene_world_<kind>`; `View.ActiveWorld` is null in Solid and Wireframe, which ignore worlds; `View.WorldConstants` / `View.BindWorld()` give its `Environment3D` constants for the frame's camera, the perspective twin's in orthographic; a scene world's sky (`sky3d`) is drawn by `View.Begin` on `View3D.BackgroundLayer`, below `SceneLayer`, without depth, as the perspective twin sees it in orthographic, so the scene, grid and overlays draw over it as over the plain background; `View.SceneWorldToolbarItem` is the toggle for an editor's `ToolbarRight`; point lights and sun shadows are scene content, not the world's). The choice is per kind of editor, Blender's per viewport (`View3DOptions.ShadingKind`: the mesh, `.mesh` and level views share `mesh`, the vfx editor has `vfx`), saved with yaw and pitch (`Editor3DViewSettings.GetShading` / `SetShading`, `view_3d shading_<kind>`; an older single `view_3d shading` becomes the mesh views' choice); until one is made a kind shows its `View3DOptions.DefaultShading` (Solid; the vfx editor Material Preview, Studio until its Scene World is turned on). `View3DOptions.ShadingModes` hides modes an editor doesn't offer, and the view then shows the nearest one it does without changing the choice. Editors draw through `View.DrawMesh(mesh, revision)` or, for their own geometry, `DrawSolid(renderMesh, indexCount, first)`, `DrawMaterial(mesh)`, `DrawWire(key, revision, build)` (lines kept per key) and `DrawWireSurface(renderMesh, indexCount, first)` (Wireframe's surfaces: their faint tint and their depth), `DrawWeights(renderMesh, indexCount, first)` (weight paint's heat map, the `weight3d` shader), and branch on `View.Shading` for the rest; overlays drawn with the view's defaults follow its X-ray; the vfx editor's shading is its stand's props' (Material lit by the view's world, Solid grey, Wireframe their edges over their faint tint, no depth so the particles show; On the Floor the grid is the floor), the particles always draw as they are, under the active world), Blender's grid (`View3DGrid` on the engine's `Grid3D` and its `grid3d` shader: one quad on the floor y = 0 drawn in the view's 3D pass, the lines worked out per pixel from the plane's coordinates, antialiased at a constant width in pixels from their screen-space derivatives and depth-tested against the scene, so the floor's axes pass under and behind a mesh as in Blender; adaptive like Blender's: lines every `Spacing` x `Subdivision`^k (1 m, 10 cm, 1 cm... and 10 m), each level fading in from `LevelStartPixels` to `LevelWholePixels` apart on screen and the level over the finest shown drawn stronger (`MajorStrength`), so the density on screen stays even from 1 cm to 100 m away; X red, Z green; a 10 m square by default, fading toward its edges (`FadeStart`) and where the floor is seen edge-on (`WholeFacing`); in an orthographic view along an axis (front/side/top...) the grid lies in the plane through the centre across that axis, as Blender 5 draws it: top and bottom keep the floor grid at the centre's y, front/back the XY plane (Y blue) at its z, the sides the ZY plane at its x, depth-tested and pulled 1 px toward the eye like the floor grid, so geometry in front hides it and a floor it lies on doesn't; every setting in one record, `View3DGridStyle.Default`, plus `OnBright` for light backdrops; the view's far plane reaches the grid's far edge), the overlays (`View.DrawLines(LineMesh3D, widthPixels)` and `View.DrawPoints(PointMesh3D, diameterPixels)` on `View3D.OverlayLayer`: the engine's instanced `line3d` / `point3d`, constant pixel size, depth-tested without writing against what the view drew and pulled a few pixels toward the eye (`View.Overlay(depthOffsetPixels)`, the engine's `OverlayView3D`, Blender's overlay depth offset: 4 px by default, the grid 1 px), so an edge or vertex on a surface shows and one behind it is hidden; with X-ray drawn a second time where the scene hides them, faded (below); per-instance colour and size, so a selection is one instance rewritten), and the `view3d` script verb (alias `meshview`: `front|back|right|left|top|bottom|iso|persp|ortho|frame [selected]|info`, `gizmo` (the navigation gizmo's parts in window pixels, what is lit, the view shown) and `gizmo hover x|-x|y|-y|z|-z|disc|zoom|pan|persp` (the mouse onto a part; then `click`, or `down` / `moveby` / `up` to drag), `fly <forward> <right> <up> <seconds> [fast]` (the fly keys held that long from rest, then let go: the eye and the orbit point move together; logs the distance held, the speed at release and the glide), `speed [<0.01..2>]` (logs or sets the camera speed, saved, shown as the wheel's change is), `orbit <dx> <dy>` (an orbit drag by those pixels, about the target; logs the degrees turned), `zoom <notches>` (the wheel, up nearer: `OrbitView.WheelZoom`, the scheme's), `look <dx> <dy>` (a look drag by those pixels, about the eye; logs the degrees turned), `navigation [unreal|blender]` (logs or sets the scheme, saved), `grid 0|1|on|off`, `shading [hover] wireframe|solid|material` (a press of that toolbar button, as Shift+Z and the Shading commands are: `View.PressShading`, so in UV and weight paint Wireframe toggles the wire over the surface; `hover` puts the mouse on the button for a `click`), `xray 0|1 [alpha]`, `yaw <deg> pitch <deg> [distance <radii>]`, `expect shading <mode>|button <mode> on|off (lit on the toolbar: `View.IsShadingLit`)|grid on|off|camera <yaw> <pitch> <distance> persp|ortho [tolerance]|target <x> <y> <z> [tolerance] (the orbit's target)|frame <x> <y> <z> [tolerance] (the centre Frame Selected frames)|frame all|restored|framed|view front|back|right|left|top|bottom|none|projection persp|ortho|gizmo hover <part>|none`; it drives the view drawn last; `info` reports the target and the eye, where the target shows against the view's centre (window pixels), whether it is flying and the fly speed, the shading, the X-ray (on or off, alpha, whose state, greyed out, see-through), the edges a wireframe draws and the `.mesh` editor's overlay: its edges and vertices, depth-tested or see-through). `View3DEditor` is the editors' base: it owns `View` and forces what a 3D view needs of the workspace (`ForceIsolation`: only the edited document shows, no names or references, and Tab restores the workspace's camera; no 2D grid; depth; the view's own input), so a new 3D editor gets all of it by deriving from it. Per-editor differences are `View3DOptions` (`LeftOrbits` for views without selection, `CrosshairCursor` (on by default: over the scene the cursor is a crosshair, Blender's edit-mode cursor, set by `UpdateInput`; the vfx preview turns it off and keeps the arrow, as Blender's object mode; a handle under the mouse may set its own after; `view3d info` reports the cursor the scene got), `FrameOnEnter`, `FrameAngles`, `FrameLabel`, grid style and layers, `ShadingModes`, `ShadingKind`, `DefaultShading`, `XRay` (the view offers X-ray, on by default), `EditMode` (Blender's edit mode: the `.mesh` editor)) and a few properties (`GridCenter`, `ShowGrid`, `FrameWorkspace`, `Describe` for `view3d info`, `ToolbarLeft` / `ToolbarRight` for the editor's own toolbar items, `View3DToolbarItem` lists, items sharing a `Group` drawn as one segmented group; `FrameSelection` for Frame Selected): a level's grid covers its frame, the vfx editor's grid is the mesh editor's (its extent widened for big effects), hides behind the wall or rifle stand and sits under the particles. A frame: `PreUpdate` calls `View.UpdateInput()` after the editor's own presses, `Update` calls `View.Begin()`, draws with `View.ViewProjection` on `View3D.SceneLayer`, then `View.DrawGrid()`, 3D overlays with `View.DrawLines` / `DrawPoints`, and 2D ones (labels, gizmos) with `View.ToWorkspace`. No CPU depth buffer: overlays are hidden by the GPU's depth, and picking is a selection pass of its own (`View3D.Select.cs`: `BeginSelect(region)`, `DrawSelectFaces` / `DrawSelectLines` / `DrawSelectPoints`, `EndSelect`, `TryTakeSelect` a frame or two later; on the engine's `SelectBuffer3D`, below "Mesh edit-mode selection"), plus `Project` (a point to view pixels) for picking without occlusion, `DrawFaces` (overlay triangles, `FaceMesh3D`) and `DrawSelectBox` (the dashed box).
- **X-ray, Blender's** (`View3D.XRay.cs`: "so you can select stuff under faces"). The header's button left of the shading modes and Alt+Z (`View3DAction.ToggleXRay`, the `Toggle X-Ray` command, the overflow menu's `X-Ray`) toggle Solid's state (`View3DXRay`: on, and the surfaces' alpha while on), per kind of editor like the shading, saved as `view_3d xray_<kind>` / `xray_alpha_<kind>` (`Editor3DViewSettings.GetXRay` / `SetXRay`), off at 0.5 as Blender's factory default. **Wireframe is always X-ray** at alpha 0 (`Editor3DViewSettings.WireframeXRay`, Blender's factory default for Wireframe, fixed), in every view, those without the button too (the `.mesh` editor's View mode): the surfaces are see-through, the grid and every edge show through them and picking reaches every element; its button shows on, greyed out (still pressable, toggling Solid's); an older file's `xray_wireframe_<kind>` / `xray_alpha_wireframe_<kind>` are skipped and dropped on save. Material Preview has no X-ray: its button is greyed out (still pressable, toggling Solid's), except in an edit-mode view (`View3DOptions.EditMode`, the `.mesh` editor), where it stays live and Material Preview follows Solid's toggle for the overlays and picking while the surface stays opaque. The rules are `View3DXRayRules` (tested): `XRay` the flag (Blender's XRAY_FLAG_ENABLED; always in Wireframe), `XRayActive` surfaces see-through (Wireframe, or Solid on below alpha 1: XRAY_ACTIVE), `XRayAvailable` the button live, `PickPath`. Drawing, on the GPU's depth with per-draw depth state (the engine's `Graphics.SetDepthMode` / `SetColorWrite`, in both drivers' pipeline keys): **Solid** draws the surfaces alpha blended at the alpha without writing depth (`DepthMode.ReadOnly`, `SolidParams3D.Transparency`), then their depth alone, no colour, on `View3D.XRayDepthLayer` after every surface, so the grid, the overlays and the vfx particles test the surfaces as in plain Solid; **overlays** (`DrawLines` / `DrawPoints` / `DrawFaces`, the grid) are drawn twice from the same instances, depth-tested as usual and again only where the scene is in front of them (`DepthMode.Behind`: Less, no write) with a fade (`OverlayView3D.Fade`, the share of alpha taken away), so every fragment is in exactly one pass and what a surface hides keeps 1 - alpha of itself (Blender's XrayFade); an edit-mode view's own overlay (edges, vertices, face dots) shows what the surface hides at half opacity whenever the flag is on, whatever the alpha (Blender's `backwire_opacity`), its face tints over everything while the surfaces are see-through; **Wireframe** draws a faint tint of the surfaces (`DrawWireSurface`: `WireFaceColor`, flat, a few percent of white, alpha blended without writing depth, so layers add up and the form reads), then their depth alone on `XRayDepthLayer`: nothing is hidden by it (alpha 0), but the wire's edges and the `.mesh` editor's overlay draw what the surfaces hide at `BackwireOpacity` (half), so the near side reads in a dense mesh; the vfx editor's stand draws the tint alone (its particles show through). Picking (the `.mesh` editor) follows the flag: on (Wireframe always), every element by projection on the CPU, back ones too (Blender: no depth buffer); off, the GPU selection pass with the faces' depth. Script: `view3d xray 0|1 [alpha]`.
- A document type without an editor (no `DocumentView.EditorFactory`) never enters edit mode: Tab and the edit button leave it selected in the workspace. A static or rigged `.mesh` opens in `MeshEditor`, a `.level` in `LevelEditor` (below).
- Asset grid thumbnails for meshes, skinned meshes and levels (`MeshThumbnail`): 256 px renders with the preview material, rendered outside the workspace pass and kept in cells of a shared atlas (`ThumbnailStorage`, `ThumbnailAtlas`): 256 px cells on 2048 px RGBA8 pages, at most 8 pages (512 cells), plus one 4x MSAA scratch target with depth that each render draws into and that a pass keeping the rest of the page (`Graphics.ResumePass`) copies into the thumbnail's cell, so the render textures stay at most 9 however many assets there are (before, one each: the 129th mesh exhausted D3D12's 128 render texture slots). A cell is the thumbnail's while it is drawn; when the atlas is full the cell drawn least recently (not in the last 60 frames) goes to the next thumbnail, and its former owner, its generation no longer current, renders again into a new cell when it is drawn again, so a recycled cell never shows another asset; with every cell on screen a thumbnail waits, drawn as the stand-in below, until one frees up. A replaced graphics device (D3D12 device-lost recovery; `Graphics.DeviceGeneration` moves on) leaves the pages empty: the next update (`ThumbnailStorage.CheckDevice`, `ThumbnailAtlas.SyncDevice`) makes no cell current, each page's next copy clears it, and every thumbnail drawn renders again (try it: `editor --test-device-removed <frame>` in a Debug build). Meshes and props: a 3/4 view from +X +Z (yaw 45°, pitch 27°), framed to the bounds' corners. Skinned meshes: the rest pose skinned on the CPU (the first frame of the first clip when the rest pose collapses the mesh), turned to face +Z so the same view and light show the front. A mesh with props shows them too (nested ones as well), each with its own texture where the rest pose has it (`MeshPropPreview.AtRest`, what the mesh editor draws), framed to the bounds of all it draws; it renders again when a prop's file changes. The props hidden by their eyes in the mesh editor's outliner (with those nested in them) are left out, so a mesh that holds several weapons in one hand shows the one left shown: the set kept per user (`MeshKitHidden`, "Its parts in object mode"), so also before the mesh is opened, and a change of an eye renders it again; a solo doesn't count, nor do a kit's hidden body, items and effects; with nothing left to show, the icon. Levels: the render triangles from the same side and higher up (pitch 54°: rooms, walls and cover all read; a top-down view loses the walls' height), framed to where the geometry is (2nd to 98th vertex percentile per axis, so a wide ground plane doesn't shrink the room). Sources: the exported library asset; a mesh that is not exported (or not yet) reads the document's import (`MeshDocument.RequestSourceImport`, below) without exporting anything. Lazy: only thumbnails drawn in the last frames (the workspace, an asset browser) or whose inspector is open load (a workspace draw that finds nothing read starts the read in that draw, a frame before the next update would); files parse on workers, two at a time; the editor thread renders at most four a frame and 250k vertices (one big level) and then keeps only the image in its cell. A re-export, a new import of an unexported mesh or a preview material change renders again; the old image stays until then. The same load fills the inspector's statistics when this session has not imported the asset. Until its image is there a document draws a stand-in (`MeshThumbnail.Look`, `DrawPlaceholder`): while one is coming (never drawn, reading, waiting to render or for a cell, rendering again after its cell went to another) its type's icon dim in the workspace's own grey (`EditorStyle.Workspace.PlaceholderColor`), so a mesh framed from the project tree, or coming into view, no longer flashes the full-white icon over its bounds for the frames its thumbnail takes (two at least before, one now; seconds when a zoom out shows hundreds); the white icon only when there is nothing to show (no geometry, its read failed) until the document changes. A burst logs one line (`Thumbnails: n rendered in t ms, longest render m ms`); on a game, 53 thumbnails fill in about 0.8 s after startup with the longest render near 20 ms. Texture: the document's `PreviewTexture` when it names one (a `.mesh`: its palette, as the mesh editor's Material Preview, also when its `.meta` exports no texture; rigged `.mesh` files, whose thumbnail is the static import of the rest pose, also turn as a character), else the texture the asset or the import names, else the host's preview texture or white. A texture named before it is exported draws white and is remembered (`MeshPreviewRenderer.Missing`): its export, or the file appearing on disk (looked for twice a second), renders every thumbnail again. Nothing is cached on disk. Script verb `thumbnail <asset>|all [expect textured|untextured|mesh|host|white|missing|image]`: one line a thumbnail (state, renders, the texture named and what the base slot got: `mesh`, `host`, `white`, `missing` or its own `image`); naming an asset loads and renders it over the next 120 frames even off screen; `expect` fails the step unless its last render (every rendered one, with `all`) drew so. `thumbnail atlas [max <n>]` logs thumbnails, those drawn now, those with an image, cells, pages, evictions, device resets and render textures (`max` fails the step above n); `thumbnail atlas limit <cells>` starts the storage over with fewer cells, to see them recycled. `thumbnail trace <frames>` logs a line a frame for that many frames (0 stops): the thumbnails the workspace drew the frame before with their image and without, each without one with why (`not started`, `parsing`, `waiting to render`, `waiting for a cell`, `evicted`, `nothing to show`), the cells in use and the evictions since.
- `MeshWorkspaceProjection` for custom 3D document editors: a camera projected into a workspace rectangle (at a given pixel size's aspect, else square), the 2D workspace's pan and zoom carried into it, with depth preserved (`View3D` passes its view rectangle, so the workspace camera only places it). `OrbitView` is `View3D`'s orbit camera (yaw, pitch, distance, framing, named views, pan and zoom drags).
- Native `.mesh` sources (`MeshDocument`, KDL text, **format: [docs/MeshFormat.md](../../docs/MeshFormat.md)**): low-poly polygon meshes written by hand, by agents or by converters, imported by `MeshImporter` into the same `Mesh` asset (n-gons triangulated, flat / smooth / sharp normals, palette gradients and tones, sockets), with located warnings instead of failures. Tab opens `MeshEditor` in View mode (below, "Mesh View mode"); its edit modes show the shaded mesh with Blender's edit-mode overlay (edges, sharp edges, vertex dots, face dots, hidden behind the surface) and Blender's selection (below, "Mesh edit-mode selection"), in the shared `View3D` (Blender's controls and grid). Script verbs `view3d` / `meshview` (`view3d info` adds how many edges and vertices show and the selection) and `meshselect` for repeatable shots; automation steps `select <asset>`, `wheel`, `drag ... middle|right alt|shift|ctrl`.
- A picture of a mesh as the game draws it, for a page (`MeshPicture`; the design site's pictures): script step `picture <mesh> <out.png> [view=front34|front|right|left|back|back34|top] [yaw= pitch=] [clip= frame=] [props=all|none|<a,b>] [hold=<mesh>] [hand=] [curl=] [grip=] [gripturn=] [fists=left,right] [upper=<clip>@<frame|marker|end>] [carry=<clip>@...] [rim=0..1] [env=<level>] [sun=yaw,pitch] [size=] [crop=on|off] [fov=]`. The exported library asset (a `SkinnedMesh` posed at the clip's frame and skinned on the CPU, or a `Mesh`), its props as the game draws them (`PropMatrix`, `ComputePropSkin`, a prop's own clip by `SamplePropClip`), a static mesh in a closed fist (the frame from the knuckles, fingers curled 72°), the game's carry poses on the upper body (Spine 0.3, Spine1 0.6, Spine2 and below 1: `upper` blends a clip's moment in, `carry` adds its change from the first frame), drawn with the preview shader (`lit3d_textured`: the palette's gradients, the vertex colours) under a level's environment (`env=`, else `editor.cfg` `[mesh] picture_level = <level>`, else the engine's default environment; the sun turned to come from the camera's upper left; no shadow map, clustered lights or SSAO) with the rim on characters and held weapons (`Lit3DParams.LightColor.w` the rim, 1 characters and held weapons, 0 the world's look), into a 4x MSAA RGBA8 target at twice the size, read back (`Graphics.ReadRenderTextureAsync`), halved, cropped to the alpha with a margin and written as a straight-alpha PNG with a transparent background. Views are named from the source's front (+Z) as MeshConvert's `render` names them, turned by the `.meta`'s `[mesh] yaw` (the characters' 180). Steps run before the frame draws, so the verb queues the request and `MeshPreviewRenderer.Update` renders one a frame; the step waits for its file (`EditorAutomation.RegisterAsyncVerb`). Many pictures take one editor run: `noz --project <root> --background --script <file>` (about 25 s for the design site's 22).
- Loading `.mesh` sources when the editor opens a project: every `.mesh` is parsed once, on worker threads, before the documents are created (`DocumentDef.Prefetch`, `MeshFile.Prefetch`), into a cache shared by everything that reads a `.mesh` (`MeshFile.LoadShared`: the type claim, the document's `Source`, its imports, a variant's parent, a holder's props; keyed by the full path and checked against the file's hash on every read, so a changed file parses again). A parsed `MeshFile` is shared, so it must never be changed in place (the `With...` methods copy). The load's import runs on a worker and lands on the editor thread; it is **the document's import** (`MeshDocument.SourceImport`, `MeshSourceImport`: the importer's output before the `[mesh]` options, a `.mesh`'s with each vertex's source vertex), which everything reads: statistics, warnings, the thumbnail of a mesh not exported as a `Mesh` (a rigged one too), the props another mesh's editor draws. It is replaced only when the file, its `.meta` or a dependency (the palette, a variant's parent) changes: by the export (whose import it is: a static `.mesh`'s `ImportSource`, a rigged one's `RigImporter.Import` rest import), or for a mesh that isn't exported by a worker import at once (on a change on disk, `Reload`, and on the editor's own save, `OnSaved`, which is not reloaded). `RequestSourceImport` gives it to a consumer at once when current, else when it lands (an export queued makes it; otherwise one worker import however many ask); `SourceImportRevision` counts replacements, `IsSourceImportCurrent` / `IsSourceImportPending` say where it stands. `MeshDocument.SourceImports` counts every import run (script verb `meshimports [reset|expect <n>]`). Until the load's import lands the inspector's statistics are empty, and the import's warnings (beyond the parse's, logged at load) are logged when it lands. A headless `import` loads in place as before.
- `MeshPreviewRenderer.GetShader()` / `BindTexture()` for host editors that share the preview material. Returned shader ownership remains with the service.

The extension registers Texture and Palette Texture after the core sprite importer, preserving the inspector order Image / Texture / Palette Texture. Ordinary PNGs still default to sprites. Prefabs, snapping and terrain remain host-owned. Palette selection for mesh shading still comes from the host's preview settings. The runtime graphics3d extension also supplies SSAO; include its `assets` directory in the project's source list to import its shaders using the normal Shader importer.

### Mesh import settings

`MeshImportOptions` reads the `[mesh]` section of a `.mesh` source's `.meta` file (static and rigged alike). Geometry settings are baked into the exported vertices (crop, then yaw, then scale, then origin):

```ini
[mesh]
crop_min = (-0.18, -1, -1)
crop_max = (0.18, 2, 2)
height = 1.75
yaw = 180
origin = base
```

| Key | Meaning |
|---|---|
| `crop_min`, `crop_max` | Keep only triangles whose centroid is inside this box, in source coordinates (both or neither); static meshes only |
| `height` | Uniform scale so the bounds are this tall (meters); 0 (default) keeps the size |
| `yaw` | Degrees about +Y, counter-clockwise seen from above (180 turns a model facing +Z to face -Z) |
| `origin` | `base`: bounds centered on X/Z with the bottom at y = 0; `none` (default): as authored |
| `animation_rate` | Rigged meshes: the rate (Hz) every clip is sampled at |
| `shine` | `true`: the mesh takes the palette's shine ("Shine" below). Written into the exported asset's header (`MeshFlags.Shines`) and read as `Mesh.Shines` / `SkinnedMesh.Shines` by the game's draws and by this editor alike, so both show it on the same meshes. A game: the players' guns and their parts |

A `.mesh` samples the shared palette (the texture its `palette` names); it carries no image of its own, so the `texture*` keys have nothing to export.

### A project's look in the editor

What a game sets in code as it starts (`Environment3D.ModelNeutral`, `SkyGrain`, `GridAcross`, `GridUp`), its editor.cfg says too, so that the views, thumbnails and `picture` show meshes as the game does. Absent: the engine's defaults.

```ini
[look]
model_neutral = 1
sky_grain = true
```

### Flat normals: a project switch

The normals rules (smooth by default, sharp by angle and by mark, `smooth=#false` flat; docs/MeshFormat.md "What the importer does") can be overridden for the whole project by the project's `editor.cfg` (not a `.meta`):

```ini
[mesh]
flat_normals = true
```

On, every face of every mesh is shaded flat: `MeshFile.FaceShading` gives every face `smooth=#false`, so each corner takes its face's normal bit for bit, and a mesh's `smooth_angle`, `smooth=#true` and sharp edges are ignored. It reaches everything that takes its faces from `FaceShading`: the import (static, rigged, kits and variants), the mesh editor's surface, the level editor and `MeshPicture` (through the import) and a level's bake (its input is the imported pieces). The switch is `MeshNormals.ForceFlat` (`EditorConfig.FlatNormals`; the `bake` command sets it from its config). The mesh editor then draws no sharp-edge bands (`MeshEditOverlay`: a mark shades nothing; the marks stay in the file and Mark Sharp still sets them). A `.mesh` with the line `shading own` keeps its smooth flags, angle and sharp marks (and its bands in the mesh editor) with the switch on: `MeshFile.OwnShading`, docs/MeshFormat.md "Nodes". Off (the default, or absent) it changes nothing. A style test: the `flat-test` branch turned it on to play the game flat; a level's `.lighting` baked one way reads as moved pieces the other (rebake). `MeshFlatNormalsTests` holds it to the figure.

### Planes that turn as one (`[mesh] island_weights = mean`)

Off by default. In a rigged mesh with `island_normals` every corner's normal of an island is turned by the island's mean weights, so a plane is one tone in every pose (docs/MeshFormat.md "Island normals": what it asks of the planes). `IslandWeights` (`NoZ.Editor.Import/Rig`; `On`, from `EditorConfig.IslandWeights`) works the sets out for the import, and for the views that skin by themselves: the mesh being edited in a pose (`MeshEditSurface.SetPositions` with the pose's joints; a weight stroke counts at once), the body and the props beside it (`MeshBodyPreview`, `MeshPropPreview`). `MeshPicture` and the thumbnails read them from the import (`SkinnedMesh.SkinNormal`). Changing the setting imports those meshes again and no other: the asset says in its flags which it was made with (`MeshFlags.IslandWeights`, `SkinnedMeshDocument.IsExportIncomplete`). `IslandWeightsTests`.

### No baked ambient occlusion

The import bakes none (removed 2026-12-21: the game looks better without it). Every vertex is
written open (colour alpha 1), the mesh editor shows no AO and has no AO button or `meshao` verb,
and a mesh's or level's `.meta` has no `ao` keys. The ray tree the bake used (`NoZ.Editor.Graphics3D.Kernel/MeshRayTree.cs`)
stays for the paint brush, the knife, the auto-merge, the level's shot checks and the light bake.

### Gradient shading on or off

The mesh editor's Gradient Shading button (`icon_gradient_shading`, beside the grid; `View3D.Gradients.cs`) hides the shading that comes from the palette's gradients: off, Material Preview shows every face in its gradient's middle colour (tone 0.5), flat, under the same light. Lit (the default) the gradients show. The choice is the user's, one for every mesh editor, kept in `.noz/project.cfg` (`view_3d gradient_shading`).

- **How.** Nothing of the mesh changes. `View3D.DrawMaterial` binds the palette texture's flat twin: the same size and filter, each gradient's slot filled with its colour at 0.5, slots without a gradient as they are (`MeshPalette.FlatPixels`, `MeshPreviewRenderer.BindMaterialTextures(texture, flat)`). It is the picture pinning every corner's u to the middle would give, so props, a kit's items, the body under an item, the camera inset and unsaved edits all follow. The twin is made the first time it is asked for and again after the palette is exported; a texture that isn't a gradient palette's stays as it is. Thumbnails and the paint panel's gradient strips never turn flat.
- **Where.** In every mode. Greyed out, a press doing nothing, where the choice doesn't show: Solid and Wireframe, and UV and weight paint, which show the gradients whatever the choice (`View3D.KeepGradients`); leaving paint brings the choice back. Editors drawn behind a nested one take the top view's choice. Only a view with `View3DOptions.Gradients` has it: a level's pieces have the palette baked into their vertex colours.
- A toolbar item is greyed out the same way, on the strip and in its overflow menu, by `View3DToolbarItem.IsEnabled`.

```
view3d gradients [on|off|toggle]       logs or sets it; on|off|toggle fail while the button is greyed out
view3d expect gradients on|off|disabled
```

### Shine

How much a colour of the palette shines is a line under its gradient in the `.palette`:

```
gradient 60 metal_gunmetal_dark
    role ...
    shine 0.38 0.85 0.45
    stop 0 ...
```

`shine <shine> <metal> <tight>`, 0..1 each: how bright a facet turned into the light gets, how much of the metal's own colour the highlight has, how small it is (what it draws: the engine's graphics3d README "Materials: shine by facet"). No line, no shine; all three at zero takes the line out. Slots 0 to 127 can have it (`Materials3D.MaxSlots`). The pixels don't change; the texture's export carries the lines behind them (`Texture.Extra`), and a running game follows a save.

- **Edited with the mesh in view.** A mesh that shines (`[mesh] shine = true`) has a **SHINE** section in the mesh editor's inspector (`MeshShinePanel.cs`; View, 1 / 2 / 3, and UV paint under the brush): the colours on this mesh, most faces first, each with its shine; click one, then drag or type its Shine, Metal and Tight. In UV paint it is the brush's gradient. What changes is the palette, so every mesh with that colour; Ctrl+Z undoes it in the mesh's editor, and Ctrl+S saves the palette with the rest.
- **Edited on the palette.** The palette editor's GRADIENT section has the same three fields for the chosen slot.
- **Seen.** Material Preview draws the highlight the game draws, in Studio's light, from the palette as it is being edited, unsaved too (`View3D.Shine.cs`); it moves over the facets as the view orbits. A gun and the parts it holds take it from one point, the gun's middle, as in the game. The toolbar's **Shine** button (`icon_shine`, beside Gradient Shading, in the overflow menu when the view is narrow) turns it off and on: on by default, one choice for every mesh editor (`view_3d shine` in `.noz/project.cfg`), greyed out in Solid and Wireframe and on a mesh that doesn't shine. Level views, thumbnails and pictures have none.
- A save of the palette keeps every comment in the file.

```
meshshine info | pick <gradient> | set <gradient> <shine> <metal> <tight> | expect <gradient> <shine> <metal> <tight>
view3d shine [on|off|toggle]           logs or sets it; on|off|toggle fail while the button is greyed out
view3d expect shine on|off|disabled
```

`PaletteShineTests` holds the line through load, edit, undo, save and export, and a game's `GunShineTests` the real palette and the meshes that have it.

`view3d info` says it, and `state` has `view3d.gradients` (`on`, `off` or `disabled`).

## Mesh View mode

A `.mesh` opens in **View mode** (`MeshEditorMode.cs`, the mode rules apart from the editor so
they are tested; `MeshEditor.View.cs`): the model as it is, Blender's object mode, with no
edit overlay at all (no vertex dots, edges, face tint, selection, active highlight, sharp or
seam marks, entity boxes) and the faces hidden with H drawn (`MeshEditSurface.Prepare(...,
showHidden)`); hiding and the selection are kept for going back. ` (grave / tilde, left of 1;
`View3DAction.ViewMode`, bound by `ApplyBlender`) from an edit mode enters View and remembers
that mode, from View goes back to it (selecting the first time); 1 / 2 / 3, 4, 5, 6 and 7 leave View
for their own mode (the clip shown stays: see "The clip shown across the modes" below). The
toolbar's eye button, left of vertex / edge / face in the same segmented group, does the same.

- **Shading**: View swaps the view's options for `MeshEditorModes.ViewOptions(edit)`: its own
  shading kind (`Editor3DViewSettings.MeshViewShadingKind`, `view_3d shading_mesh_view`),
  Material Preview until one is chosen, so a shading chosen in View doesn't change the edit
  modes' and the reverse; Shift+Z's way back from Wireframe is per kind. In Wireframe View draws
  the polygons' edges in one plain colour (no selection colours or sharp bands, hidden faces'
  edges too), see-through as Wireframe always is. X-ray doesn't apply otherwise (no button, Alt+Z
  does nothing); the cursor is the arrow.
- **Still works**: orbit, pan, zoom, framing, the numpad views, the outliner (its eyes, and a
  bone or socket clicked there is highlighted) and the clip transport (Space plays the first clip
  at rest too, Escape goes to rest). The inspector works as ever.
- **Placing what the outliner lists** (below, "Placing in View"): a click picks an effect, a
  prop, a socket, a camera or a static mesh's part (a kit's parts as "Mesh kits" says), and G / R
  / S move it where it is drawn.
- **Does nothing, quietly**: vertex, edge and face selection and boxes, X / Shift+X / M / Shift+F
  / Ctrl+E / Shift+E, the knife, paint and weight paint, entity box drags. Undo, redo and
  Ctrl+S work. Their script verbs log a refusal (`meshxform: ... refused in View mode`).
- **Script**: `meshselect mode view|return|vertex|...` (`return`: back to the mode before),
  `meshselect expect mode view|select|paint|weight`, `meshselect expect return <mode>`;
  `key tilde` (also `grave`, `` ` ``, `~`) presses the key. `view3d info` names the mode.

**Each model remembers its view for the editor session** (in memory only, a weak table keyed
by the document: nothing in the `.meta`, no `[editor]` keys; a new editor session opens framed,
in View). On the way out `MeshEditor` keeps the mode and the mode View goes back to, the
outliner's eyes (skeleton, sockets; each prop's is kept across restarts, below), its folds and scroll, and the clip shown with its frame, playing or
paused (or rest), Animate's selected bone and its compare toggle, Ragdoll's selected body, and `View3D` (`View3D.Memory.cs`, `View3DOptions.RememberView`, also on for the level
editor) the orbit (`OrbitView.State`: yaw, pitch, target, distance, perspective or orthographic,
Auto Perspective's too), the workspace point in the middle of the viewport and its zoom
(`Workspace.CenterOn`), the grid, and the shading and X-ray of every shading kind it showed. Tab
out and back, or another asset and back, lands in the same place; the selection and hidden
faces are the document's and survive as ever. Undo history is the editor's one global stack and
is kept across Tab out / in, as before. `view3d expect restored|framed`, `view3d expect shading
<mode>` and `view3d expect camera <yaw> <pitch> <distance> persp|ortho [tolerance]` check it;
`view3d camera <yaw> <pitch> <distance> <x> <y> <z> [persp|ortho]` puts the view there (degrees,
meters, the target). `state` has the view as `view3d`, and what the open editor shows as `mesh`,
`level` or `vfx`: an F11 note records the same (docs/Annotate.md; `View3D.Annotate.cs`,
`MeshEditor.Annotate.cs`, `LevelEditor.Annotate.cs`, `Vfx3DEditor.Annotate.cs`).

### Placing in View

**What has a placement is moved in View** (`MeshEditor.Placed.cs`; the keys' rules in
`MeshRigKeys.cs`, the edits in `MeshPlaced.cs`), with no mode of its own: a row clicked in the
outliner's EFFECTS, PROPS, SOCKETS or CAMERAS (from any mode but Animate at the Bind Pose, which
keeps its own selection: "Animate mode") goes to View with that thing selected, and so does a
click on it in the view (an effect's origin or a camera within 10 px, a socket's dot, a prop's
surface; on a kit the parts' pick, "Mesh kits"). The selected effect, prop or camera shows its
origin as a triad, X red, Y green, Z blue, 40 px on screen, drawn through the model, the effect
still playing; a socket shows its own (Sockets, below). Then the shared transform, as the edit
modes have it: G moves, R rotates, S scales, X / Y / Z lock, typed values, L for the orientation
(Local: the thing's own frame as drawn), Enter or a click confirms, Escape or right click cancels exactly,
Ctrl+Z undoes each as one step; Alt+G / Alt+R put its offset position / rotation back to `0 0 0`.
A click on nothing or Alt+A clears the selection; picking a part or entering an edit mode leaves it.

- **Where it is drawn**: with a clip shown (paused or playing; a playing clip pauses while the
  drag runs and plays on after) the thing is dragged where the pose puts it, and the move is
  turned back into its offset on its bind (`MeshPlaced.AtRest`: the drawn delta conjugated by
  the bind joint's pose, inv(rest) x posed), the same offset Animate's Bind Pose edits; so a move
  made on frame 12 of a swing is the same file edit as the move it stands for at rest.
- **What each kind does**: an **effect** (own, `effects { }`): G / R on its offset, S its
  `scale`. A **prop** (own, top level): G / R its offset, S its uniform `scale`; on a kit it is
  also the kit part selected; the prop selected is outlined in orange in any mesh, Tab opens it and
  X / Delete removes it (one undo step). A **socket** (a rigged mesh's own): G / R; S says
  it doesn't scale. A **camera**: G / R; S says so. A **part** of a static mesh (a face group, picked
  by its PARTS row or a click, with the orange outline): G / R / S move its vertices
  as a whole about their median, the same edit as selecting its faces in 1 / 2 / 3 and pressing
  G (no Auto Merge; the vertices kept to 0.1 mm). A **bone** goes to Animate at the Bind Pose
  as before ("Animate mode").
- **What can't move here says why** (the two-line note above the strip): a parent's effect or
  prop on a variant or kit, a prop's effect or socket, a nested prop (read-only, naming the file
  that places it); a kit's item or body (`Kit part <n> has no placement of its own`: it is
  skinned to the body, Tab edits its surface); a static mesh's socket (the rest edits need
  bones: `MeshRestEdit.Refusal`); a variant's or kit's part (the parent's mesh); S on a socket
  or camera. A mesh's `lights` are not listed in the outliner nor drawn by the mesh editor, so
  they are placed in the text alone.
- **Script**: `meshplaced select <effect|prop|socket|camera|part> <name>|none`, `meshplaced hover
  <kind> <name>` (the mouse over its origin), `meshplaced move|rotate|scale <v> [axis x|y|z]`
  (the modal's own path, typed and confirmed; the rig keys' notes when refused), `meshplaced
  clear position|rotation`, `meshplaced info`, `meshplaced expect selected <kind> <name>|none`,
  `expect at <kind> <name> x y z [tol]` (where it is drawn), `expect gizmo shown|none`. The
  rows' verbs (`mesheffects select`, `meshprops select`, `meshoutliner select socket`, `meshcamera
  select`, `meshkit select part:<n>`) select the same way.

| Key (View mode) | |
|---|---|
| ` (grave / tilde) | Back to the edit mode View came from (from an edit mode: into View) |
| G / R / S, Alt+G / Alt+R | Move, rotate, scale the selected effect, prop, socket, camera or part; put its offset back ("Placing in View") |
| 1 / 2 / 3, 4, 5, 6, 7 | Leave View for that select mode, UV paint, weight paint, Animate, Ragdoll |
| Space / Escape | Play or pause a clip (the first at rest) / rest |
| Shift+Z, numpad, Home, the navigation drags, wheel | The view, as in the edit modes |

## Mesh edit-mode selection

`MeshEditor` selects as Blender's edit mode does (selection only: no transforms or
operators yet). The model is `MeshSelection.cs`: `MeshTopology` (the vertices, every face of
the file in order with groups flattened, and the unique edge table built from the faces' loops,
an edge two faces share counted once, in the order the loops meet them) and `MeshSelection`
(selected vertices, edges and faces, the select modes as a flag set and the active element).

- **Modes** are a set (`MeshSelectModes`); the selection lives in the lowest one on and the
  rest follow (flushing, Blender's): with vertices an edge is selected when both its ends are
  and a face when all its corners are; with edges a face when all its edges are, a vertex when
  an edge of it is; with faces their edges and vertices. Selecting a face therefore selects its
  edges and vertices in every mode. Switching converts: vertex to edge keeps the edges with both
  ends selected, to face the faces with every corner selected; going down keeps the vertices or
  edges of what was selected.
- **Picking sees what the view shows.** In Solid and Material Preview a selection pass on the
  GPU: the overlay's own instances drawn again (`MeshEditOverlay.DrawSelect`: the faces first,
  writing depth and, in face mode, their ids; then the edges and vertices with their ids at the
  sizes and depth offset they are drawn with) into the engine's `SelectBuffer3D` (an `R32UInt`
  render texture the size of the click's square or the box, the projection cropped to it, read
  back with `Graphics.ReadRenderTextureAsync`); ids are a kind in the top 4 bits and an index
  (`SelectId3D`). Elements behind the surface are not in it; that is picking without X-ray.
  Nor are those behind what is drawn around the mesh edited, as if it were one mesh
  (`MeshEditor.DrawSelectOccluders`): the kit around an item or its body (the kit's surface as
  drawn, its props shown), and the item's own body (full or worn); each into the pass's depth
  with no id, 2 mm behind where it is drawn, so a strap lying on the skin is still picked. With
  X-ray (`View3D.XRay`, Alt+Z; always in Wireframe) every element can be
  picked, back ones too, by projecting them on the CPU (as Blender does there): a box takes the
  vertices in it, the edges with both ends in it (none such: any edge crossing it) and the faces
  whose centre is in it. Without it a box takes the vertices and faces
  whose ids it holds and the edges whose ids it holds with both ends inside (none such: all of
  them). The pass runs from `PreUpdate`, outside the scene's render pass, on what the view
  showed the frame before; picks queue and resolve in order.
- **A click picks as Blender's does** (`MeshPick`, in `MeshEditor.Select.cs`; Blender's
  `unified_findnearest` and `EDBM_vert/edge/face_find_nearest_ex` in editmesh_select.cc): the
  nearest element within 75 px (`ED_view3d_select_dist_px`) times `View3D.PixelSize`
  (Blender's `U.pixelsize`, from Blender's own inputs: `dpi = max(system DPI, 96) x
  resolution scale x 72 / 96`, `max(1, dpi / 64)` whole pixels; the resolution scale is the
  editor's UI scale over its default, `EditorApplication.DefaultUIScale`, so at its default the
  editor matches Blender at its default: pixel size 1 on 100 % and 150 % displays, 2 at 200 %),
  by manhattan distance.
  Faces are searched first, then edges, then vertices, of the modes on, each within what the
  one before left: a face found leaves the smaller of half the distance and the distance to its
  centre, an edge found the smaller of half the distance and the distance to its middle, so a
  vertex near the cursor wins over the edge it ends; the vertex wins over the edge over the
  face. Without X-ray (the GPU pass, 151 x 151 px at pixel size 1, about 90 KB read back) the
  face is the one under the cursor's pixel, edges and vertices the nearest id in square rings
  out from it (Blender's spiral), strictly within the distance; with nothing taken, an edge the
  rings saw past the distance is, else the face under the cursor. With X-ray every visible
  element is projected (inside the view, edges cut at the near plane and the view's sides):
  faces by their centre (the face dot), edges by their nearest point; a selected element
  counts 5 px farther (Blender's select bias, so a click on a selected vertex with another on
  top takes the other), and a click where the last one was (within 2 px times `View3D.ScaleFactor`, Blender's `UI_SCALE_FAC` = dpi / 72)
  takes the first element after the last one picked, by index, nearer than 3 px: clicking again
  steps through elements on top of each other. A click on nothing deselects everything.
- **Colours and sizes** are Blender's default theme (userdef_default_theme.c, `space_view3d`)
  as its edit-mesh overlay uses them: edges black (`wire_edit`), selected `#FF9900`
  (`edge_select`), with edge select mode on `#FFD800` (`edge_mode_select`). In vertex select
  mode (alone or with edge or face mode on too) an edge's colour fades along it from one end's
  to the other's, as Blender's `edge_vertex_color`: a selected vertex's end `edge_select`
  orange (`edge_mode_select` yellow with edge select mode on too), an unselected one's black
  (in Wireframe the wire colour), blended linearly along the edge in 3D (smooth, perspective
  interpolated; a cut at the near plane keeps the colour where it cut); a selected edge, both
  ends selected, is the select colour end to end (Blender's `select_override`), and there is no
  white active edge in vertex mode (Blender's `edge_vertex_color` has none). In edge or face
  select mode an edge is one colour (`edge_color_inner`). The colour per end is the engine's
  `LineInstance3D` (`ColorA` / `ColorB`, RGBA8, 40 bytes an instance; one colour fills both
  ends). Sharp edges a cyan
  `#00FFFF` band either side of the edge (`sharp`, drawn as Blender's outer colour); vertices
  black, selected `#FF7A00` (`vertex_select`); face dots black, selected `face_select`'s
  `#FFA300` opaque; the active vertex, edge and face dot white (`editmesh_active`). Edges 1 px
  (`edge_width`), vertices 4.24 px (`vertex_size` 3 x sqrt 2), face dots 3 px (`facedot_size`),
  sharp bands 3 px, each times `View3D.PixelSize`. Selected faces a translucent orange tint
  (`face3d` shader, `FaceMesh3D`): `face_select` `#FFA300`, in face select mode
  `face_mode_select` `#FFB700`, at 0.22 alpha (the theme's 0.2, a little more for our lighter
  Solid shading), 60 % of it in Wireframe as Blender. The active face (face select mode only)
  is Blender's `face_color()`: halfway from `face_mode_select` to `editmesh_active` (white) at
  the same alpha, a pale beige that still reads as part of the selection.
  Face dots show in face mode with X-ray, and without it with `meshselect facedots 1` (Blender's
  Face Center overlay, off by default). With X-ray the edges, vertices and face dots behind the
  surface show at half opacity (Blender's backwire).
- **Hide / reveal** (Blender's H, Shift+H, Alt+H; `MeshSelection.Hide` / `Reveal`): H hides
  what of the selection's primary kind is selected, Shift+H what isn't, flushed as Blender's
  `BM_*_hide_set`: a hidden vertex hides its edges and faces; a hidden edge its faces, and its
  ends once no visible edge has them; a hidden face only itself, then its edges and corners no
  visible face still has. Hidden elements are deselected and gone from the view: their edges,
  dots and tints get the overlay instances' hidden size (`LineInstance3D.HiddenWidth`,
  `PointInstance3D.HiddenDiameter`: clipped in the vertex stage, neither drawn nor in the
  selection pass), the selection pass's faces leave them out, and the shaded surface is drawn
  from a copy of the exported mesh without their triangles (the importer's indices are the
  faces' triangulations in face order, `MeshEditOverlay.FaceTriangles`; rebuilt when what is
  hidden changes, `MeshSelection.HiddenRevision`, not per frame; a mesh not exported again yet
  is shaded whole), in Solid, Material Preview and X-ray, and its faint tint and depth in Wireframe. Picks,
  boxes, select all, invert, mode changes and Frame Selected skip them. Alt+H reveals
  everything and selects it (Blender's `select=True`: the revealed elements of each mode that
  is on, flushed). Hide and reveal are undo steps that don't modify the document, like
  selection; the hidden state is never saved and is kept across a reload as the selection is.
- **Undo**: every change that changes something is an undo step (`Undo.RecordState`: a step
  that restores the snapshot like any other but never changes the document's version, so the
  file isn't marked modified or saved for it). Selection is never written to the file; when the
  file changes on disk it is kept where it still fits (edges by their two vertices, the rest by
  index) and dropped elsewhere.

| Control (`View3DControls`, `ApplyBlender`) | Action |
|---|---|
| Left click | Select the nearest element within 75 px times the pixel size, as Blender (vertex over edge over face, above); nothing there deselects all; again at the same spot with X-ray steps through elements on top of each other |
| Shift + left click | Toggle: an unselected element is added and made active, a selected one made active, the active one deselected |
| Left drag (4 px) | Box select, a new selection (`SelectBox`) |
| Shift + left drag | Box select, added (`SelectBoxExtend`) |
| Ctrl + left drag | Box select, subtracted (`SelectBoxSubtract`) |
| A / Alt+A / Ctrl+I | Select all / deselect all / invert |
| Ctrl+A | Select linked (Blender's Ctrl+L), in two steps: first the faces joined to the selection in its colour (the same gradient, whatever the tone, `MeshColour.Same`, as the face the walk started from; no face selected: from the faces round the selected vertices), never across another colour; pressed again, once the colour adds nothing, every island the selection touches, whole; vertex and edge modes walk visible edges from the selected vertices, face mode the faces sharing a visible edge; hidden elements are neither crossed nor selected; one undo step |
| Shift+L | Select loop, as far as the quads run on (`MeshSelectionLoops.cs`). Vertex and edge modes: each selected edge on at both ends, at a vertex of four edges into the opposite one, along an open border into the next border edge, along a sharp line where that is the only one going on. Face mode: the row the way two selected neighbours point; from one face its longer row, pressed again the other |
| Alt+L | Select ring: from each selected edge over the quads to their opposite sides, as a loop cut would run; in face mode the active face's other row |
| ` (grave / tilde) | View mode, and back (above, "Mesh View mode"; the toolbar's eye button) |
| 1 / 2 / 3 | Vertex / edge / face select mode (also the toolbar's three buttons) |
| Shift + 1 / 2 / 3 | That mode added to or taken from the others (Shift+click on a toolbar button too) |
| H / Shift+H / Alt+H | Hide selected / hide unselected / reveal hidden (selected) |
| Alt+Z | X-ray (the toolbar's button left of the shading modes) |
| F, numpad . | Frame Selected (the selection, or everything without one); Home frames everything |
| X / Delete, Shift+X / Ctrl+X, Alt+J, Shift+J / Ctrl+J, M / Shift+M / Alt+M, Ctrl+E, Shift+F, Shift+E | Delete, dissolve, triangles to quads, rows out, merge, rotate edge, make face, mark / clear sharp ("Mesh operators" below) |
| P, Shift+P | The selected faces a new plane, or into the active face's (MeshEditor.Planes.cs, `meshplane`; docs/MeshFormat.md "Planes") |
| K | The knife ("Mesh knife: K" below) |
| Ctrl+Z / Ctrl+Y (or Ctrl+Shift+Z) | Undo / redo, selection steps included |

Script verb `meshselect` (window pixels, as the script's mouse steps; real mouse steps such as
`click`, `drag ... shift|ctrl`, `down` / `moveby` / `up` go through the same input):

```
meshselect mode vertex|edge|face[+...]           the select modes; toggle <mode> flips one
meshselect mode view|return                      View mode / back to the mode View came from
meshselect expect mode|return <mode>             view|select|paint|weight: the mode now / View's way back
meshselect vertex|edge|face <i,j,...> [add|sub]  by index (the last one active)
meshselect active vertex|edge|face <i>           the active element (it must be selected)
meshselect all|none|invert|linked                linked: Ctrl+A (colour first, again the island)
meshselect loop | ring                           Shift+L / Alt+L
meshselect hide [unselected] | reveal            H / Shift+H / Alt+H
meshselect click <x> <y> [shift|ctrl]            a click there, picked as the mouse's
meshselect clickon vertex|edge|face <i> [shift]  a click where that element shows
meshselect box <x0> <y0> <x1> <y1> [shift|ctrl]  a box
meshselect waitpick                              wait until queued picks are resolved
meshselect where vertex|edge|face <i>            logs its window pixel
meshselect facedots 0|1                          face dots in Solid / Material Preview
meshselect expect vertices|edges|faces <n>       fails the script otherwise (also hiddenvertices|hiddenedges|hiddenfaces <n>, active <kind> <i>|none)
meshselect info                                  modes, counts, hidden counts, active, index lists, picks, modified
```

### Mesh operators: X, Shift+X, Alt+J, Shift+J, M, Ctrl+E, Shift+F, Shift+E

One direct key per job, Blender's keys without its menus, option panels or F9 (the action is
chosen by the select mode, never asked). The operators are plain functions over a `MeshFile`
and a `MeshSelection` (`MeshOps.cs`, testable without the editor) on one topology edit core
(`MeshEdit.cs`: remove and add vertices and faces, merge vertices, set a face's corners; its
`Commit` renumbers vertices and faces in order, remaps faces, sharp edges, per-corner tones,
the selection, its select history and what's hidden, and builds the new `MeshFile` and its
`MeshTopology`). Faces keep their gradient, tone, per-corner tones (following their corners),
smooth flag and group; the source is never changed in place, so one operator is one undo step
that marks the document modified and an undo gives back the mesh, its attributes and the
selection exactly (`MeshEditor.Ops.cs`). One that can't do its job logs why (the editor's
log, `meshop info`) and changes nothing: nothing to act on, a face left with fewer than 3
corners, a hole, a non-manifold or two-way-wound join. Not during a transform or the knife, and
inert in View, UV paint, weight paint, Animate and Ragdoll mode (the keys, Shift+F among them, do
nothing there; F frames the selection everywhere).

| Key | Operator |
|-----|----------|
| X / Delete | Delete by the select mode. Vertex: the vertices and every face using them. Edge: the edges' faces and the vertices left with no face. Face: the faces and the vertices only they used (Blender's Delete Faces) |
| Shift+X / Ctrl+X | Dissolve by the select mode. Vertex: each vertex's faces join into one without it (a boundary vertex too; a vertex between two edges just leaves its faces). Edge: faces join across the selected edges only, one edge at a time; a join that would leave an unselected edge inside the face, close a ring (round a cylinder) or a hole, or touch itself is skipped and that edge stays (the log says how many); the dissolved edges' ends left between two edges go. Face: each connected region of selected faces becomes one face, its inner vertices go. The joined face is drawn as near to the old surface as it can be: two triangles become a quad over the same diagonal, so a lining under it stays under it; where the surface moves all the same the log says of how many faces and by how much |
| Alt+J | Triangles to quads (Blender's Tris to Quads key, but made to be edited: `MeshQuads.cs`), the selected faces', or with nothing selected all that show. Quads in rows that run on count for more than the most quads, in line with the quads beside them and with borders, limbs and the mirrored side. It looks as before: the same triangles are drawn, and a pair whose bend would turn a drawn normal by more than 1.5 degrees stays. Never across a change of gradient, tone, smooth, plane or part, a sharp edge or an open one; nor where a joint's turn would fold the quad (judged by the weights, so it holds for clips not made yet). Between quads made at once the edges and points nothing needs go, a flat strip is one quad; rows that were there before stay. The log says how many triangles stayed and why |
| Shift+J, Ctrl+J | Rows of quads out of the selected faces (`MeshThin.cs`), as many as go without the surface leaving its old place by more than 2 mm, at rest or in any of the mesh's clips; quads stay quads, and what is selected stays. Shift+J keeps the border with all its points: rows go two by two, and where they end three cells become one over four quads. Ctrl+J takes the points of open edges too, a row at a time, round a limb or from open edge to open edge; it never leaves the selected faces, so select all that lies round the limb. What would move the surface by more than that without it stays, in whichever frame of whichever clip (`MeshMotion.cs`), as does what makes the shape: rows are judged together, against the surface as it was, and both sides alike. The log says how many over which joint and in which clip. A mesh with bones and no clip keeps every row over which the weights change. Never the whole mesh by itself: faces have to be selected |
| M | Merge the selected vertices at their centre: faces left with fewer than 3 different corners go, repeated corners collapse, edges that meet merge |
| Shift+M | Merge at the first vertex selected (the select history: clicks and index selections in order, deselecting forgets; a box adds in no order), else at the active vertex; else refused |
| Alt+M | Merge by distance: the selected vertices lying on one spot (within 0.01 mm) joined along their seams, where two open edges lie on each other; A then Alt+M makes a mesh that came in split whole. Left as they are, counted by reason in the log: weights that differ by more than 0.02, other parts, an edge that would have a third face, faces doubled, back to back or wound against each other, surfaces that only touch. The rules are `MeshWeld` (`anim/MeshWeld.cs`), shared with a game's `MeshConvert weld`; a joined edge over 30 degrees between `smooth=#true` faces, hard while it was open, is marked sharp. `meshop merge distance <mm>` takes a distance |
| Ctrl+E | Rotate each selected edge one step clockwise inside its two faces (Blender's Rotate Edge CW): the faces keep their corner counts; a boundary, non-manifold or opposite-wound edge is refused |
| Shift+E | Mark the selected edges sharp, or clear them when every one already is (a mixed selection is marked; Blender's Mark Sharp, there in the Ctrl+E menu, on Blender's crease key). The edges are the selection's, as it flushes: edge mode the selected edges, vertex mode the edges with both ends selected, face mode the selected faces' edges. Only the marks change (the selection stays); a smooth face then stops blending its normals across the edge, which the edit overlay draws as a cyan band. The normals are Blender's split normals (`MeshNormals`, one code for the import and the editor's surface; `MeshNormalsTests`): faces are smooth unless flagged `smooth=#false`, and on faces with no flag an edge whose faces' normals are more than the mesh's smooth angle apart (`smooth_angle`, 30 degrees unless the file says; the DETAILS row Smooth angle shows it) is sharp as if marked (Blender's Smooth by Angle), so a mark is for a crease under the angle; faces written `smooth=#true` (every smooth surface authored before 2026-12-20) have no angle unless the file writes one, only their marks; round each vertex its smooth faces split into fans at sharp and boundary edges, each fan the corner-angle-weighted sum of its faces' normals; a vertex where only one sharp edge arrives (a chain that stops in the middle of a surface) is not split, so its normal is the average across the crease and the faces round it shade toward it: end a chain on another chain or a boundary where the crease should stay hard; a mark on an edge whose two faces are nearly flat to each other splits nothing visible (mark the edge the crease actually runs along); and a single row of faces beside a sharp line turns through the whole bend on its own, so it shades as one gradient across that row (its other edge sharp too makes it an even band, or a loop next to the line narrows it). Logs "marked N sharp" / "cleared N sharp"; nothing selected: "sharp: no edges selected" |
| Shift+F | Make one face of exactly the selected vertices (3 or more, not already a face), its corners in the order the mesh gives (`MeshFaceLoop.cs`): every open (boundary) edge between two of them is a side, run against its face; those sides join into chains, and the chains and the vertices on no side are joined end to start by the shortest closing sides (seen along the surface; a hole's whole ring is filled as it is). So a gap between two strips, three sides of a missing quad or part of a hole fill as the faces beside them run, on a curved or concave shell too; loose vertices go round their outline. Refused, saying why: an edge with two faces already as a side (non-manifold), selected vertices that close a ring by themselves plus others, a loop that can only cross itself (when its order was a guess from positions; a strip folded over the shell's edge whose order its sides give is made). Wound as the faces beside it (else as the faces at its corners, else away from the mesh's middle); it takes the gradient and tones of the active face if that is beside it, else the first face sharing an edge, a corner, or the nearest |

A joined face (dissolve) takes the gradient, tone and smooth flag of the active face when it is
one of those joined, else of the largest; corners that survive keep their per-corner tones.
Loose edges are not supported: the `.mesh` format keeps faces only (loose vertices are fine), so
F with two vertices is refused, and deleting edges leaves no edge without a face. Script verb
(the keys' own handlers):

```
meshop delete | dissolve | merge [center|first|distance [mm]] | rotate | face | sharp
meshop expect faces|vertices|edges <n> | expect refused|changed   the mesh's counts, the last operator
meshop expect sharp|notsharp <a> <b> | expect sharpcount <n>      an edge's mark (by its ends), the sharp edges
meshop info                                                       counts, the last operator and its time
```

### Mesh knife: K

Blender's knife kept to one job (`MeshKnife.cs` the rules and the cut, `MeshOps.Knife` the
operator, `MeshEditor.Knife.cs` the tool; it runs as the view's modal tool,
`View3D.Modal.cs`: while it runs it takes every key and click but the view's navigation, which
still orbits, pans, zooms and takes the numpad views, Home, numpad ., Shift+Z and Alt+Z).

- **Points** sit on an existing vertex or on an edge (a new vertex there); never inside a face.
  The marker under the cursor is the nearest vertex (or point placed already) within 10 px
  (Blender's knife distance), else the nearest point on an edge within the pick distance (75 px),
  both times the pixel size; only what the view shows (without X-ray nothing the surface hides),
  never a hidden element. A mouse move looks only near the cursor (`MeshKnifeSnapper`: the
  shown vertices and edges projected once a view into a grid of 32 px cells; at most 64
  occlusion rays a move, past which there is no marker): on a 50k-face mesh a move costs
  ~0.04 ms in Debug, a new view (orbiting) ~7 ms, the first snap ~0.5 s (the occlusion tree). A vertex is a big green dot, a point on an edge a smaller one with its
  edge lit olive.
- **A steady marker.** It is found when the frame draws, with that frame's camera (an orbit,
  zoom or fly never shows it a frame behind), and a click takes it as drawn. The element it is
  on is held until another is 3 px nearer (`KnifeHoldPixels`; a vertex until 3 px past its
  10 px), so a cursor between two never flips between them pixel by pixel. On an edge it sits
  where the edge shows under the cursor (the screen's nearest point, the ray through it meeting
  the edge), in perspective too. A point is never hidden by its own faces (the occlusion ray
  goes to the exact point and through the faces it lies on: the 0.1 mm an edge point is rounded
  to once put it a hair behind them, and at a grazing angle 6-9 % of the shown edge points read
  as hidden, the marker skipping to another edge for a pixel). Over the middle of a face the
  marker still moves from one edge to the nearer one: there are no points inside faces.
- **Cuts**: each point after the first must share a face with the one before; that face is split
  along the segment between them, and the next point carries the chain on (back to its first
  point closes a ring). The marker and the line from the last point turn red, the header says
  why and a click does nothing when the two are already joined by an edge (or the cut would run
  along one), share no face, the face between them is hidden, or the segment would leave the face
  (a concave face) or leave a piece with fewer than 3 corners.
- **Applying** (Enter / Space; one undo step): a point on an edge splits that edge in every face
  that uses it, so the neighbours gain the vertex too (watertight; hidden faces as well, they are
  only never cut); each segment splits its face, both parts keeping the gradient, smooth flag and
  group (`part`). Corner tones are kept; a new vertex gets the tones interpolated along its edge.
  A sharp edge stays sharp in both parts. The new cut edges are selected. New vertices are
  rounded to 0.1 mm and tones to 0.001, and land at the end of the vertex list, so a save adds
  only their lines and the faces cut. On a rigged mesh a new vertex's skin weights are its edge's
  ends' interpolated by where it sits (`MeshFile.LerpWeights`: the 4 strongest, renormalised,
  0.001 steps; `MeshEdit.AddVertexBetween`, which also remembers the edge and parameter,
  `VertexBetween`).
- Escape or right click cancels (nothing changes), Backspace or Ctrl+Z takes the last point back.
  The pending points and segments are drawn over the mesh in Blender's knife theme colours (cut
  lines #901070, the snapped edge #909000, points #40C030; invalid #FF2020).

| Key | While the knife runs |
|-----|----------------------|
| K | Start (over the view) |
| left button | A point at the marker (refused when red) |
| Enter, Space | Cut: apply every segment, one undo step |
| right button, Escape | Cancel |
| Backspace, Ctrl+Z | Take the last point back |

Script verb (the same handlers as the mouse and keys; `point at` snaps as the mouse does):

```
meshknife start                                     K
meshknife point vertex <i> | edge <a> <b> <t>       a cut point (a refused one is logged)
meshknife point at <x> <y>                          window pixels: snapped, then placed as a click there
meshknife moveto vertex <i> | edge <a> <b> <t>      the mouse to where that point shows (a `move` step)
meshknife undo | apply | cancel                     Backspace / Enter / Escape
meshknife info                                      state, points, marker, the last result
meshknife expect running|idle | points <n> | segments <n> | snap none|vertex <i>|edge <a> <b>
          | valid | invalid [text] | placed | refused [text]
meshknife trace start | stop [file.csv] | trace       the marker frame by frame as drawn: summary
          (cursor steps, the marker's move max/mean, jumps, element changes, toggles (back to the
          element of two frames before), vertex/edge flips, dropouts (gone 1-2 frames), frames
          snapped with another camera than drawn) and every frame as CSV (MeshEditor.KnifeTrace.cs)
```

### Mesh transform: G / R / S

`View3D.Transform.cs` is the shared view's modal transform on Blender's keys, kept small; an
editor plugs in as an `IView3DTransformTarget` (its selection as points, a live preview of a
delta, commit as one undo step, cancel back exactly). The mesh editor moves the selected
vertices (`MeshEditor.Transform.cs`; a selected edge or face moves its vertices, hidden
ones never move). The pivot is the points' median.

| Key | During a transform |
|-----|--------------------|
| G / R / S | Start Move / Rotate / Scale over the view; pressed during one, switch to that mode |
| X / Y / Z | Lock to that axis of the orientation (Global: the world's, Y up, Z toward the front view; Local, Normal: below); the same key again switches to the other orientation, a third time frees it |
| Shift+X / Y / Z | Lock to the plane across that axis: move in it, rotate about the axis, scale along the other two |
| L | Global / Local / Normal in turn: switches the axes in force in place (also before a transform; below) |
| W | Proportional editing on / off (Blender's O; also before a transform; below) |
| wheel, [ / ], Page Up / Page Down | Proportional editing's size a tenth larger / smaller (wheel up: larger; while it is on the wheel doesn't zoom) |
| digits . - Backspace | A typed value: metres along the locked axis (without one: X), degrees, a factor; `-` flips the sign; Backspace with nothing left goes back to the mouse |
| Ctrl (held) | Snap: Move to the grid step shown at the pivot, Rotate to 5 degrees, Scale to 0.1. In the mesh editor Ctrl on Move is the vertex snap instead (below) |
| left button, Enter, Space | Confirm (one undo step) |
| right button, Escape | Cancel |

**Proportional editing** (Blender's; `Editor3DViewSettings.Proportional` and `ProportionalSize`,
kept in `.noz/project.cfg` `view_3d proportional` / `proportional_size`, 0.25 m to start; W (Blender's O), the
toolbar's Proportional Editing button, `view3d proportional on|off|toggle|size <m>`, `view3d expect
proportional on|off|size <m>`): G / R / S also move the vertices that are neither selected nor
hidden within the size of a selected one (straight-line distance to the nearest, from where they
started; not along the surface, Blender's default) by a smooth falloff, `3t² - 2t³` with t = 1 -
distance / size: all the way at the selection, not at all at the size. Each takes that share of
the move, the turn (a slerp) and the scale (`View3DTransformDelta.Weight`, `Apply(p, weight)`); the
same undo step, written at 0.1 mm like the rest. During a transform the wheel (up: larger), [ / ]
and Page Up / Page Down step the size by 1.1, a dashed circle of the size follows the pivot and the
header ends `Proportional <size>`. Only the mesh editor's 1 / 2 / 3 have it
(`IView3DTransformTarget.HasProportional`; elsewhere W does nothing and the button hides); Auto Merge
and the Ctrl vertex snap still act on the selected vertices alone.

**Transform orientation** (Blender's; `Editor3DViewSettings.Orientation`, kept in `.noz/project.cfg`
`view_3d orientation global|local|normal`; L cycles Global, Local, Normal, as does the toolbar's
orientation button, whose icon is the one chosen (a globe, a turned triad, a face's normal) and
whose tooltip names it and where it falls back; `view3d orientation global|local|normal|cycle`,
`toggle` = `cycle`). It decides the locked axis's line, where a typed value goes (without a lock:
X of the orientation; a plane: its first axis), the axis a locked R turns about and the axes a
locked S stretches along; a free move or turn is the same either way, and the delta stays in the
editor's own space, so no commit path changes. Every frame is taken as the transform starts
(`View3DTransformLock`):

- **Global** (the default): the world's axes, the view's above. An editor nested where its document
  is placed (a level's placed mesh, a prop on its bone) works in the document's own space, so
  Global there is the world's axes turned back into it (`View3D.GlobalAxes`).
- **Local**: the selection's own frame (`IView3DTransformTarget.LocalFrame`, its native X / Y / Z;
  a bone's Y runs head to tail): in the mesh editor's 1 / 2 / 3 the mesh's own axes (nested, its
  placed axes; alone they are Global's); in Animate on a clip the selected bone as posed on the
  frame shown; at the Bind Pose a bone's rest frame and a socket's, prop's, effect's or camera's
  as placed (its bind, then its offset); in View the selected placed thing's frame where it is
  drawn.
- **Normal**: the selection's normal frame, **Y along the normal** (Blender's Z; our Y up), the
  mesh editor's 1 / 2 / 3 only (`NormalFrame`, `HasNormalFrames`; `MeshNormalFrame.cs`): faces
  selected, Y the area-weighted average of their normals and X the active (else largest) face's
  longest edge laid into the plane; edges, Y the average normal of the faces beside them and X
  along the active (else longest) edge; vertices, Y the average normal of the faces round them
  and X the active vertex's longest edge; Z completes a right-handed frame. Select a face, G Y:
  it moves along its normal. Where the normals cancel (their sum under a tenth of their lengths: opposite faces, two sides
  of a plank, a closed ring) the transform takes Global
  and its header ends `normal: none (the normals cancel), global axes`.

A mode without the orientation chosen falls back and keeps the setting: Normal is the mode's
Local (Animate, View's placed things), Local is Global where there is no frame (Ragdoll, the paint
modes, a part in View, the level and vfx editors); L and `view3d orientation` there log what is in
force (`transform axes: normal (not here: local axes)`), and the button is unlit with its tooltip
saying so (shown where the mode has Local or Normal frames). **The axis key twice** switches the
lock to the other orientation, as Blender's: Global from Local or Normal, and from Global Normal
where the mode has it (else Local), so G Y Y moves a face along its normal without changing the
setting; a third press frees it (where there is no other, the second does). Another axis starts
again in the chosen one. The header says `along Y (normal)`, `locking X (local)` (a plane); L
during a transform keeps the lock on its letter and swaps the axes. A small triad in the theme's
axis colours marks the frame in force at the pivot while Local or Normal is (48 px times the
pixel size). `view3d info` and `view3d orientation` print the setting and the frame here; `view3d
expect orientation global|local|normal` checks the setting; `meshxform grab|rotate|scale <v>
[axis|plane x|y|z] [other]` runs a transform in it (`other`: the double press). Giving the level
editor or the vfx editor frames means a target's `LocalFrame` / `HasLocalFrames` (the object's or
emitter's rotation), the button in its toolbar, and its scale apply reading
`View3DTransformDelta.ScaleAxis` (a non-uniform S on a turned frame).

The view's toolbar strip keeps one height whatever it shows (`EditorStyle.ViewToolbar.StripHeight`:
its tallest part, a segmented group, and its padding), so the view laid out under it never moves
when a transform's or the knife's text replaces the buttons, or a mode changes them
(`view3d expect rect same` checks it against the last `view3d info`).

**Vertex snap and Auto Merge** (the mesh editor, `MeshEditor.AutoMerge.cs`; Blender's vertex
snapping and Auto Merge; Auto Merge is the toolbar's button beside Proportional Editing, in the
select modes, on by default, kept as `view_3d auto_merge`, `Editor3DViewSettings.AutoMerge`;
`meshxform automerge on|off|toggle`):

- Ctrl held during Move (nothing typed, no axis locked) puts the anchor on the nearest visible
  vertex under the cursor that isn't moving (within 14 px times the pixel size; without X-ray not
  one hidden behind the surface): the active vertex if it is moved, else the moved vertex nearest
  where the grab started. The target is drawn as an orange dot in a white ring and the header says
  `Snap: vertex N`; with none under the cursor the move is unsnapped. Pressing or letting go of
  Ctrl mid-drag turns it on and off; X / Y / Z and typed values work as always and turn it off.
  Rotate and Scale keep Ctrl's increment snap; the level and vfx editors keep theirs (a target
  takes Ctrl for its own snap through `IView3DTransformTarget.SnapsMove` / `SnapMove`).
- Confirming any Move / Rotate / Scale welds each moved vertex that ended within 0.01 mm
  (`MeshOps.WeldDistance`; a hundredth of Blender's 1 mm, which welded vertices a drag only
  brought near: the user's word, 2026-12-20) of a vertex that didn't move into it, the target
  kept, in the same undo step as the move (`MeshOps.FindWelds` / `MeshOps.Weld`: M's face
  rebuild; collapsed faces go, a pinched face splits, weights carried as M does). Moved positions
  are rounded to 0.1 mm, so in practice only a vertex put exactly on another welds: a Ctrl snap,
  or a typed move onto a vertex that sits on the 0.1 mm grid (one off it, from an import, is
  missed by up to 0.05 mm: snap to it, or select both and M). A pair already that close when the
  transform began isn't welded, so a generated mesh's split seams stay split when a selection
  moves; the vertex a Ctrl snap landed on always is. Two vertices of a rigged mesh without a bone in
  common never are (`MeshOps.ShareBone`), a Ctrl snap's neither: rigid parts, a plate on a hull, stay
  apart however close a move brings them. Auto Merge off: a plain move (a Ctrl snap still puts the
  anchor on its vertex). Cancel merges nothing.
  `FindWelds` is a spatial hash of the moved vertices (about 8 ms for a 50k-vertex grid with half
  of it moved, in a debug build).

The toolbar shows the transform's text (`D: 0.2 m (0.2 m) along Z`, `Rotation: 45.00`,
`Scale: 1.5000`); the locked axis is drawn through the pivot in the theme's axis colour, and
Rotate and Scale draw a dashed line from the pivot to the cursor. Confirmed positions are
rounded to 0.1 mm (vertices not moved keep their exact values), so a save changes only the moved
vertex lines. Script verb (`--script`; `keydown` / `keyup ctrl` hold Ctrl across steps: a snapping
grab is `key g`, `keydown ctrl`, `meshxform hover <v>`, `meshxform expect snap <v>`, `key enter`,
`keyup ctrl`, `meshxform expect welded 1`):

```
meshxform grab|move <m> [axis x|y|z]       the modal's own path: the value typed, then confirmed
meshxform rotate <degrees> [axis x|y|z]
meshxform scale <factor> [axis x|y|z]
meshxform cancel | confirm                 end a running modal transform
meshxform hover <vertex>                   the mouse onto where a vertex shows (a Ctrl snap's target)
meshxform info                             state, header, the last transform, vertex snap and last merge, the selected vertices' positions, modified, undo/redo
meshxform expect vertex <i> <x> <y> <z> [tolerance] | expect running|idle|modified|unmodified | expect header <text>
meshxform expect snap <v>|none | expect anchor <v>   the running Move's vertex snap
meshxform expect welded <n> | expect count <vertices> [<faces>]   the last confirm's welds, the mesh's size
meshxform write <file>                     the document's text as a save would write it
```

The vfx editor is a target too (`Vfx/Vfx3DEditor.Transform.cs`): G / R / S move, turn and
scale the chosen emitter (its `position`, its `rotation`, its shape's `scale`), pivot at the
emitter where the preview plays it. The preview rewrites the text as an inspector drag does
(`Document.Apply`), the commit is one `Edit`, cancel puts the text back; the delta goes into the
effect's space and the lines in `Vfx/Vfx3DEmitterTransform.cs` (rounded to 1 mm / 0.1 degree,
written only when they change; Euler angles back in `VfxMath3D.Euler`'s order, nearest the
ones written). Script: `vfx xform g|r|s <value> [axis x|y|z] | begin g|r|s | cancel | confirm |
info | expect ...` (docs/Vfx3D.md, "The editor").

### The view's tool column

A 3D view can show a column of tool buttons at its top left, under the header strip
(`View3D.Tools.cs`): one icon a tool, one lit, its tooltip (to the right) the tool's name, the key
that picks it and what a click does. An editor gives the view a function returning its mode's
`View3DToolSet` (`View3D.Tools`; null: no column): the set's kind (the settings' key), its tools
in order (the first the default), `Running` (a tool running now, lit in place of the chosen one:
the knife while it cuts) and `Chosen` (told when a button or verb chooses one). The choice is
kept per kind in `.noz/project.cfg` (`view_3d tool_<kind>`, saved at once): every document of
that kind has it, and it survives a restart. A press on the column is never the scene's
(`IsOverTools`). The mesh editor's (`MeshEditor.Tools.cs`):

| Mode | Kind | Tools |
|------|------|-------|
| 1 / 2 / 3 | `mesh_edit` | Select (box select, the default), Knife (K; a click in the view with Knife chosen starts the knife there, its first point placed; Esc or Enter ends the cut and Knife stays chosen) |
| 4 UV paint | `mesh_paint` | Soft, Hard, Face, Fill (below, "Mesh UV paint") |
| 5 weight paint | `mesh_weight` | Soft, Hard (its own choice, apart from UV paint's) |
| View, 6, 7 | `mesh_view`, `mesh_animate`, `mesh_ragdoll` | Select (what a click does there today) |

G / R / S, the operators and the bone and entity handles stay keys and operators, not tools.
Another editor adopts it by setting `View.Tools` to its own function (the level editor: Select,
say, then a place tool) and reading `ToolSet.Active` in its input.

Verbs: `view3d tools` (the mode's tools, the chosen and the lit one), `view3d tool <name>` (a
click on its button), `view3d tool hover <name>` (the mouse on its button; a `wait` then shows the
tooltip), `view3d expect tool <name>` (the lit one), `view3d expect tool chosen <name>`; `state`
has `view3d.tool {kind, tool, chosen, tools}`.

### Mesh UV paint

UV paint mode (`MeshEditor.Paint.cs`, the model in `MeshPaint.cs`, the panel in
`MeshPaintPanel.cs`) paints which palette gradient a face uses and where along it (its tone) on
the shaded mesh. 4 (or the toolbar's
brush button) enters it; 1 / 2 / 3 go back to selecting.

**The view buttons in paint mode** (`MeshPaintViewButtons.cs`, hooked on the view by
`View3D.ShadingButtons`, `View3D.ShadingButtons.cs`): the three shading buttons stay on the
toolbar but mean something else while painting.

| Button | In UV paint | Verb |
|--------|-------------|------|
| Material Preview | **Colour**: the palette's colours, as before | `meshpaint view colour` |
| Solid | **Tone**: each corner's position along its gradient as grey, 0 black to 1 white, unlit, interpolated across the face (no colour, no light: `View3D.DrawTones`, the `weight3d` shader's tone view reading `MeshEditSurface`'s TexCoord1.x; the value is written as is, so a face at 0.25 reads 64 of 255) | `meshpaint view tone` |
| Wireframe | **A toggle**, beside either view: the mesh's edges over the surface, 1 px black at 45 %, depth-tested (hidden faces' and far sides' edges not drawn), following the pose (`MeshEditOverlay.DrawWireOver`); it never replaces the surface | `meshpaint wire on\|off` |

Colour or tone and the wire are kept in the editor's settings (`.noz/project.cfg`, group
`view_3d`: `shading_mesh_paint`, `wire_over_mesh_paint`; the first time: colour, no wire),
held on entering (`View3D.HoldShading`) and let go on leaving, so the other modes' shading
never changes. Shift+Z, the palette's Shading commands, the overflow menu and
`view3d shading <mode>` press the same buttons (Wireframe toggles the wire); `view3d expect
shading` names the shading drawn (Solid in the tone view), `view3d expect button <mode> on|off`
the buttons as shown. The brushes, Smooth, Sample, Fill and the live preview work the same in
both views and with the wire.

**The tools** are the view's column ("The view's tool column"), out of the panel: **Soft** and
**Hard** (the two brushes, below), **Face** and **Fill**. The one chosen is kept for every mesh and
across restarts (`view_3d tool_mesh_paint`); Face and Fill keep the Soft or Hard chosen before
for Shift + drag's Smooth. **Fill** is a click: the faces joined to the face under the cursor
through shared edges on its gradient (the paint bucket's same-colour area, any tone;
`MeshPaint.Region`), among the faces the brushes may paint (shown, inside the mask), go onto the
chosen gradient at Position, one flat tone a face; one undo step, logs `UV paint: filled N faces
(region of face F)`; no brush circle under it. Shift + K still fills the selection (or every face
shown), as before.

**Soft is relative** (no target tone, nothing to set first): a drag raises the tones under it
(lighter, toward 1) by Strength x falloff, Ctrl + drag lowers them (darker, toward 0; Blender's
brush invert). One stroke moves a corner at most Strength x the largest falloff it got in that
stroke, from where it was when the stroke began, clamped to 0..1: the dabs along a drag (every 10 %
of the radius) never build up, and dragging over the same place in one stroke adds nothing; let go
and stroke again to go further. Strength is UV paint's own (`MeshEditor.PaintToneStrength`, default
0.1: ten strokes cross a gradient; weight paint keeps its own Strength).

**Hard is absolute** (`MeshPaint.DrawDab`, weight paint's Draw toward Weight): a drag takes the
tones under it toward Position on the chosen gradient, Strength squared x falloff of the way
(Hard's falloff: 1 inside the circle) from where each was when the stroke began, at most that
much a stroke (Strength 0.1: 1 % of the way, 0.5: a quarter, 1: there at once); a face under it
on another gradient goes onto the chosen one at Position, every corner, as a Face dab puts it
(its old tone means nothing on the new gradient). Ctrl + drag is the same drag (no lowering: a
darker Position darkens), Shift + drag smooths with the hard falloff. Position is Hard's, Face's
and Fill's: the panel lists it under "Hard, Face and Fill", after the brush; Shift+B sets it
under those three (below). (The first brush set the
tones toward Position, 0.5 by default; a mesh never painted has every corner at the file's 0.5, as
the mage's mask and mantle do, so a stroke with the panel's defaults changed nothing, nested or
not, and a sample put Position at the tone under the cursor, so the next stroke changed nothing
there either.)

| Key (paint mode) | |
|------------------|-|
| left drag | Soft: Raise, the tones under the brush go up by Strength squared x falloff (at most that much a stroke; Strength 0.1: 0.01, 0.5: 0.25); Hard: toward Position on the chosen gradient, Strength squared of the way a stroke, faces on another gradient onto it at Position; with the Face tool: every face under the brush onto the chosen gradient at Position, one flat colour (Fill under the brush) |
| Ctrl + left drag | Soft: Lower, the same, down (Hard and Face: as a plain drag) |
| left click (Fill tool) | Fill the region under the cursor (above) |
| Shift + left drag | Smooth: toward the neighbours on the same gradient (with Face too: Smooth with the Soft or Hard chosen before) |
| S | Sample: the gradient and Position from the corner under the cursor (logs it; S never scales while painting) |
| Shift + K | Fill: the selected faces (none selected: every face shown) onto the chosen gradient at Position (one tone a face); logs `UV paint: filled N faces` |
| [ / ] | The brush radius a tenth smaller / larger (view pixels) |
| B, Shift + B | The brush radius / strength with the mouse (Blender's F / Shift+F): a ring left of the cursor, the cursor's offset right of its centre is the value (left smaller, right larger, 0 at the centre and past it; strength: a share of a 200 px ring); Shift fine, Ctrl snaps (5 px, 0.05); click / Enter sets, right click / Escape puts it back. Under Hard, Face and Fill, Shift + B sets **Position** instead (`MeshBrushControl`'s Position kind), with the strength's circle: its radius the value (a share of a 200 px ring, the faint ring marking 1), filled with the chosen gradient's colour there, a thin strip of the gradient along the radius to the right as the scale, the number beside the rim; the header says `Brush position 0.80 on <gradient>`. Soft keeps Strength |
| M | The selection mask on / off (on by default; also the panel's Mask toggle; logs what it means now) |
| H, Alt + H | Hide / reveal as ever: hidden faces are neither drawn nor painted |
| A, Alt + A, Ctrl + I | Selection as ever, not shown here: it is the mask (and Shift + K's faces) |
| Space / Escape | Pose view's play / pause and rest: UV paint shows the clip shown and paints the posed surface |

The rules, the add-on's: brushes only change tones (never which gradient); only Fill and the Face
brush change a face's gradient. The selection isn't drawn as a selection (no face tint, no selected or active edge, vertex or
face dot colours: the model's own colours) but it is the mask, shown as one (below). Hidden faces (H, in 1 / 2 / 3
or here) are neither drawn nor painted. The selection itself is kept
as it was, so 1 / 2 / 3 show it again; Fill takes the selected faces (none: every face shown), mask
on or off. The brush paints wherever it is, not only where a vertex is
under it (`MeshBrushCover`): each face is split into its corners' areas (the part of the face
nearer to that corner than to its others: a quad's quarters), and a corner takes the falloff
(Soft, a smoothstep, or Hard, by the distance to the cursor in pixels) at the nearest point of
its area under the brush, or at its vertex when the vertex itself shows under the brush,
whichever is more. So a dab inside a big face paints the corners of the part it covers (all
four at a quad's middle, the nearest one near a corner), a face whose corners all hide behind
other faces (a keg's plank between its hoops) is painted where it shows, and on a mesh finer
than the brush it is the vertices under it. Only what shows is painted: a vertex on a face
turned toward the view and not behind the surface (a ray from the eye against `MeshRayTree`, an
AABB tree over the triangles; each vertex's answer kept for the stroke), an area where a ray
through the brush (a grid of view pixels an eighth of the radius apart, and the cursor; each
ray cast once a stroke) meets its face first, from the front. A vertex under the brush paints
all its corners; an area only its own face's gradient's corners at that vertex. A vertex's
corners on one gradient move together: Raise and Lower move each by the same amount, so a tone
edge between them (a Face or Fill boundary) stays as it is; Smooth evens them out to their mean
the first time a stroke touches the vertex (the evening blends, which is Smooth's job; a relative
brush that evened would jump a hard edge to its mean on the first dab). Corners on different
gradients stay independent. Dabs fall every 10 % of the radius along the drag.

**The selection mask** (`MeshEditor.PaintMask.cs`; UV and weight paint share it). With faces
selected (in 1 / 2 / 3 before switching to 4 or 5) the brushes, Face and Fill paint only them;
with none selected, every face that shows, as without a mask. M toggles it (M is Merge in the
select modes and does nothing while painting, so the paint modes take it first), as does the
panel's Mask row (it says what it takes: `662 selected faces`, `no selection: every face`, `off:
every face`); on until turned off, kept as `view_3d paint_mask`. While it applies, the faces
outside it are drawn as not paintable, in the renderer: `MeshEditSurface.SetMasked` flags each of
their corners (no rebuild: the vertices are composed again and uploaded once a change), Material
multiplies their colour by `MeshEditSurface.MaskShade` (0.3) through the vertex colour, the tone
view and weight paint's heat map draw them dark in 6 px diagonal stripes (the `weight3d` shader
reads the flag from the second UV's y, so a dark stripe never reads as a tone or a weight), under
the wire too. Off, or nothing selected, the flag is 0 and the colour 1: the surface is the same
bytes as before the mask existed. Faces outside the mask still hide what is behind them and can
be sampled (S). The mask's edge: a corner is UV paint's unit and a face outside has its own
corners (no welding), so they are in no corner group (`MeshPaint`'s groups are paintable corners
only); at a vertex shared by a selected face and one outside, the selected face's corners move
and the outside face's keep their tones: the mask's edge becomes a hard tone edge, and nothing
outside it changes, Raise, Lower, Smooth or Face. Weight paint's unit is the vertex, so there the
vertices of the selected faces are painted, those on the mask's edge too (Blender's face
selection mask): an outside face beside them sees its edge vertices' weights as far as its
interpolation reaches. Verbs: `meshpaint mask [on|off|toggle]`, `meshpaint expect mask
on|off|active|inactive` (active: on and a face selected), the same under `meshweight`; `state`
has `paintMask {on, active, selectedFaces, outsideFaces, painting, drawn, toggles}`.

**Face** (the third tool of the column; `MeshPaint.FaceDab`) is Fill
under the brush, for painting faces a single colour: a click or drag puts every face that shows
under the brush circle (any of it: a ray through the brush, the cursor's or the grid's, meets it
first from the front, or, for a face smaller than the grid, a ray at its outline's point nearest
the cursor does) onto the chosen gradient at Position, every corner, one flat colour (one `tone=`
a face). It changes the gradient as well as the tone. Only the painted faces' own corners
change: a neighbour sharing a vertex keeps its tones, on the same gradient too, so the edge
between them stays hard. No falloff or Strength (Strength is unused under Face); at the smallest
radius it is the face under the cursor. Each face is painted once a stroke; hidden faces, faces
turned away and faces behind others are never painted; with the selection mask, only selected
faces, as for the other brushes. Shift + drag smooths as ever (Face isn't a smoothing brush; Smooth uses the Soft
or Hard chosen before Face) and S samples: sample a face, then a Face drag over others gives them
exactly its gradient and tone. After a Face stroke the corner groups are those of the new
gradients. A later Raise or Lower over a vertex where a flat face meets another face on the same
gradient at another tone keeps the edge (both move by the same amount); a Smooth stroke there
evens those corners out first (the group rule), as after a Fill: the hard tone edge blends there.
Face is UV paint's alone: weight paint (5) shares Radius (not Strength) and has its own Soft /
Hard tools; weight paint's Ctrl + click still samples its bone and weight. The panel: the
chosen gradient (swatch at Position, name, strip with a marker), the brush (Radius, Strength),
the Mask toggle, then "Hard, Face and Fill" (Position, the Fill button), and the picker (name
and strip of each gradient from the palette texture: the mesh's own first, most faces first, then
the palette's by category).

A stroke shows live through the shaded surface (`MeshEditSurface.SetCornerTone`: only the
changed corners' vertices are uploaded, `Graphics.UpdateMeshVertices`, nearby ones as one range
of the vertex buffer); it changes the document once, at its end (one undo step; the surface and the model
take the new Source without a rebuild). Fill is one undo step too. The file keeps `tone=` on a
face whose corners are equal and a child `tone` node only when they differ, to 0.001; nothing
else in the file changes. The chosen gradient and the brush are editor state (not undone, not
saved; the tool is the view's setting, above). On a 32k-quad mesh a 40 px dab takes about 0.3 ms (Debug), the whole mesh under one
brush about 70 ms on its first dab; the brush's rays add about 0.1 to 0.25 ms a dab (Debug, the
keg and the figure), less along a drag (each grid point's ray cast once a stroke).

Script verb (window pixels, as the script's mouse steps; the same code the mouse runs):

```
meshpaint mode [on|off]
meshpaint gradient <name> | position <t> | radius <px> | strength <s> | falloff soft|hard|face|fill   (falloff: the tool)
meshpaint dab <x> <y> [radius] [strength] [raise|lower]   one dab (a click; lower: Ctrl); also `set` (Hard: toward Position, raise or lower alike)
meshpaint stroke <x0> <y0> <x1> <y1> [raise|lower|smooth]  a drag (Hard: a Draw drag; Face: a Face drag)
meshpaint sample <x> <y>                       S there
meshpaint fill [gradient] [tone]               Shift+K
meshpaint fillat <x> <y>                       the Fill tool's click there
meshpaint brushcontrol radius|strength <x> <y> B / Shift+B there (strength: what Shift+B sets, Position under Hard / Face / Fill)
meshpaint brushcontrol move <x> <y> [fine] [snap] | confirm | cancel
meshpaint brushcontrol expect none|radius|strength|position | expect shiftb strength|position | expect value <v> [tolerance]
meshpaint where vertex|face <i>                logs its window pixel
meshpaint expect tone <face> <corner> <t> [tolerance] | expect gradient <face> <name>
meshpaint expect face <face> <gradient> <t> [tolerance]   on that gradient, every corner at t
meshpaint view tone|colour | wire on|off       the Solid / Material buttons, the Wireframe toggle (kept)
meshpaint expect view tone|colour | expect wire on|off
meshpaint mask [on|off|toggle] | expect mask on|off|active|inactive   the selection mask (M; weight paint's too)
meshpaint info                                 view and wire, mask, brush, the faces the brushes and Fill take, the last stroke (dabs, ms), surface uploads, gradients used
```

### Mesh outliner

The `.mesh` editor's left side is an outliner (`MeshEditor.Outliner.cs`; the rows built
apart from the UI in `MeshOutlinerTree.cs`, so they are tested), as the vfx editor's stack and the
level editor's outliner, on the same tree row (`EditorOutliner.TreeRow`, below). A section shows
only when the mesh has one. Lean rows: a section's rows sit flush (no gap), the eye is at a row's
left edge (its own column), no row has a kind icon, and none a kind or provenance word (`parent`,
`item`, `editing`, a clip's length or whose it is: the tooltips say those; in PROPS a prop is the
row with the eye, its bones under it, its sockets grey). The order: MESH (KIT first while the kit's
body is edited in it), PARTS, PROPS, EFFECTS, CAMERAS, SKELETON, SOCKETS, ANIMATIONS, RAGDOLL;
when a document first opens all but MESH, KIT, PARTS and PROPS are folded (a bone chosen in the
view opens SKELETON):

- **MESH**: no row for the mesh itself (its name is the tab's and the breadcrumb's, its source vertex and face counts DETAILS' first rows); a variant's parent (a double click on its row or the row's menu, right click, opens it), a kit's items;
  the warnings and the source error as one row (its tooltip lists them; a click logs them all). Without any of them the section is only its header, for the camera "+", or gone.
- **SKELETON**: no eye (the bones' visibility is the toolbar's bone button: below, "Bones"), no
  filter. The bones as their hierarchy, the root open at first, labelled without the
  namespace most of them share (Mixamo's `mixamorig:`; a bone added by hand, as the arms'
  `weapon`, keeps its name). A click selects the bone in Animate (6), Ragdoll (7) and weight paint
  (5, where the bones that can't be painted are dimmed); in the select modes (1 / 2 / 3) it selects
  the faces whose every vertex has it as its strongest weight (one undo step: a rigged mesh's rigid
  part whole in one click) and highlights it; elsewhere it highlights it in the view
  (drawn selected, as every mode's chosen bone: below, "Bones"; again: off). Animate marks the bones with edits on the clip (a diamond, orange when one
  is on the frame shown), Ragdoll those with a body (a variant's overrides green). A bone chosen
  in the view opens its branch and the outliner scrolls to it.
- **SOCKETS**: the header's eye shows or hides every socket in the view (static meshes too; the
  props' sockets are listed under their props, so a mesh with only those has the header alone);
  each of the mesh's own sockets has its own eye too (hidden: not drawn, not picked; view state,
  kept with the document's view for the session); each socket by its name alone (its bone is the row's tooltip and the inspector's: BIND POSE in Animate at the Bind Pose,
  else a read-only SOCKET section with its bone and prop, and where it moves); a click selects it
  in View (a bigger dot in the active colour; "Placing in View"), at the Bind Pose selects it there
  (again: still selected). Outside the Bind Pose one thing is picked at a time: a bone's
  highlight, a socket, a prop, an effect or a camera. A prop's sockets are its file's (they can't move here): their rows are
  grey, unless chosen.
- **PROPS**: each prop by its name and its own eye (what it is bound to, `on weapon`, is the
  row's tooltip and the inspector's): hiding a prop leaves out its surface, its bones and its
  sockets in the view, and the props nested in it. A click selects it in View, from any mode
  ("Placing in View"), or at the Bind Pose in Animate (again: still selected; BIND POSE shows its
  asset with *Open*, which opens the prop's document, then bind and offset); the row's right-click
  menu opens it too. Under it its bones (their hierarchy, named as in the prop; they select as the
  mesh's do), its sockets and its nested props. On a variant or a kit the parent's props come
  first (`MeshOutlinerNode.Inherited`; their tooltip says so and names the file that holds
  them, their menu opens it), then the variant's own; "+" adds a prop to this file.
- **ANIMATIONS**: *Bind Pose*, then each clip (its length the tooltip's; a take tagged `take`), a diamond when it has additive edits and
  its loop icon (a click sets the clip's loop flag, one undo step; on a variant or a kit the
  parent's clip, set on the parent's document: Loop below). A click
  plays the clip; in Animate it shows it paused at Animate's frame (Bind Pose is dimmed there: Animate
  edits a clip).
- **RAGDOLL**: the bodies with their joints (`ball`, `hinge`); a click selects the body, entering
  Ragdoll mode if needed.
- **PARTS** (a static mesh): each
  face group by its part name and its eye (the EFFECTS rows' eye: same look, same place), no role
  words (the row's tooltip has them, `render, noshot, 1328 faces`, and the inspector's PART). A
  row's click selects the part (below, "A static mesh's parts"; Shift adds), a double click edits
  it, the eye hides it (not drawn, not picked, in View and every edit mode; view state). The
  active part is the inspector's. The header's eye is the **Collision view**:
  off (the default), parts never drawn (`role=collision`, `shot`) are hidden: not shown, never
  picked, selected, painted or cut (`MeshSelection.SetExcluded`, a layer apart from H / Alt+H);
  on, they show as faces like the rest and, over the shaded mesh, see-through in their kind's
  colour (the level editor's clip colours; shot parts red).

**PART** (the inspector, the chosen part, View and the select modes): *Role* (a click cycles
render, collision, both, shot), *Kind* (colliding parts: solid, clip, playerclip, monsterclip, slideclip),
*No shot* and *No shadow* (drawn parts), *Emission* (drawn parts, 0 = none). Each change is one
undo step writing `faces` properties (docs/MeshFormat.md, "Parts: collision, shots,
emission"); the topology and selection stay. Script verb:

```
meshpart list                                         every part: role, kind, flags, faces (logged)
meshpart collision on|off                             the PARTS eye
meshpart select <part>|none
meshpart set <part> role render|collision|both|shot | kind solid|clip|playerclip|monsterclip|slideclip |
    noshot on|off | noshadow on|off | emission <x>
meshpart expect role <part> <role> | expect kind <part> <kind> | expect collision on|off |
    expect hidden <n> (faces the view hides) | expect overlay <n> (collision triangles drawn)
```

A part is named as the outliner lists it (its name, or `#<index>`). A static mesh only: a rigged
mesh's face groups are its skin. `meshpart select <part>` selects the part as a click does (below).

#### A static mesh's parts: select, hide, Tab to edit one

A static mesh's drawn face groups are parts as a kit's body and items are (`MeshEditor.PartEdit.cs`,
the model in `MeshKitParts.cs`: `part:<name>`; a portal's shell, monitor, cradle, recess and
backing; a mesh of one unnamed group is one part, named as the mesh). Its props are parts too.

- **Select** (View): a click on a part selects it, drawn with Blender's orange outline, light
  orange for the active one (the kit's, `View3D.Outline.cs`); Shift adds or takes the active one
  out, a click on nothing or Alt+A clears, A selects every part shown. The PARTS row of a selected
  part is chosen and the inspector's PART shows the active one. A collision part isn't drawn, so
  isn't picked (its row still selects it).
- **Hide**: each PARTS row's eye, and in View H (the selected parts), Shift+H (the others), Alt+H
  (all shown again). A hidden part is not drawn and not picked, in View and in every edit mode.
  One hide set per mesh (`MeshKitHidden`, as a kit's: `.noz/project.cfg` group `mesh_kit_hidden`,
  `base_portal = part:monitor`), never in the `.mesh` or its `.meta`; no undo step.
- **Edit** (Tab): with a part active in View, Tab (or its row's double click) edits that part in
  the mode View came from (1 / 2 / 3, or UV paint): only its faces are pickable, selectable and
  changed (A selects its faces alone), the other parts drawn as they are but out of the edit
  (`MeshSelection.SetExcluded`, as the hidden ones; H / Alt+H hide and reveal faces as ever, the
  faces H hid not drawn). 1 / 2 / 3 / 4 from View with a part active do the same; with nothing
  selected they edit the whole mesh as before. Another PARTS row's click while editing edits that
  part. Tab (or View) goes back to View with the part still selected; with nothing selected Tab
  leaves as everywhere (nested: back to the opener). The part edited is remembered with the
  document's modes for the session. Chosen over opening a part as a document of its own: a part is
  faces of this mesh, not a file, and Blender's edit mode on the active object is the model.
  Known limit: a click while editing goes through the other parts to the edited part's faces
  behind them (the pick pass draws only what can be picked).
- **Nested**: all of it works where the mesh is opened in a level's context (Tab on a placed piece
  or an entity, then a click on its part, Tab into it, Tab back, Tab back to the level).

Script (the kit's verb): `meshkit select part:<name>|<name> [add] | none`, `meshkit selectall`,
`meshkit hide|show <part>`, `meshkit hideselected`, `meshkit showall`, `meshkit tab`,
`meshkit hover part|row|eye <part>` (then `click` / `dclick`), `meshkit expect selected <part>|none
[active]`, `meshkit expect hidden|shown <part>`, `meshkit expect hiddencount <n>`,
`meshkit expect editing <part>|none`, `meshkit parts`; `state` has `meshKit` (selected, active,
hidden, editing).

The eyes, the folds (rows and sections), the filter and the scroll are this document's, kept
with its view for the editor session (above): never in the `.mesh` or the `.meta`, not undo steps.
The props' eyes are kept per user across restarts (`MeshKitHidden`, `.noz/project.cfg`), and the
mesh's workspace preview and the view's frame (opening it, Home) leave the hidden props out.

**The inspector** shows only what applies to the mode and its selection (what the mesh holds is
the outliner's): UV paint's brush and gradients (4), the weight brush (5: bone, weight, radius,
strength, falloff), Animate's bone with its key on the frame shown (6: *Rotate* in degrees and
*Move* in metres as the curves have them there; typing or dragging keys the frame, one undo step a
drag; on a variant's parent clip it goes into the variant's layer; read-only while playing) and the clip's edits in a line, Ragdoll's bone
and body fields first, then the ragdoll's own (7); the clip transport when a clip is shown (*CLIP
name*: the frame slider with marker ticks, play / pause, loop, the readout, *Bones in front* when
bones are drawn); a highlighted socket's SOCKET (outside Bind Pose); the ENTITY panel in View and the
select modes; then DETAILS, folded (the source's vertices and faces, palette, sharp edges, weights,
a variant's overrides or *New variant*, the exported mesh's statistics).

**The workspace inspector** (a `.mesh` selected in the workspace, not open) shows the document's
own section (Type, Name, Export) and one read-only STATISTICS section, a line only when it
applies: the errors (source, rig, export, entity), the warnings (count and the first three),
*Status* (unsaved changes, not exported, exporting), then vertices, faces, sharp edges, size,
palette, *Variant of*, sockets, bones (with the deform count when some aren't), max influences,
unweighted vertices, clips, props, ragdoll bodies (and overrides) and the entity's kind and boxes.
Everything that edits the mesh (ENTITY, *New variant*, props, clips) is the mesh editor's.

**The tree row** (`EditorOutliner.TreeRow` / `BeginTreeRow` ... `EndTreeRow`, in
`src/NoZ.Editor/UI/EditorOutliner.cs`) is one immediate-mode row for any tree outliner: depth
(0 is a root flush left with no fold column, every depth below has one), fold arrow, icon, the
ellipsized name (or the rename field), a dim tag, then a tick and an eye; the caller keeps the
fold, eye, tick and chosen state and reads a `TreeRowResult` (Pressed, FoldToggled, EyeToggled,
TickToggled, MenuRequested, RenameText / RenameExited, and the widgets' `TreeRowIds` for script
verbs that move the mouse onto one). Only the deepest widget gets a press: the arrow folds and
leaves the chosen row, the eye and the tick neither choose nor fold; `rowClickFolds` folds on a
click anywhere on the row too.

**Isolate a prop** by Alt-clicking its eye in PROPS or choosing **Isolate prop** from its
right-click menu. The prop and its holders stay visible, siblings hide, and the children
keep their own eye settings. A **Solo** tag marks the isolated row. Alt-click its eye again
to restore the previous visibility. Eye changes during solo are temporary.

Use `shot <file.png> nogrid` for a still without the 3D grid. The grid setting stays
unchanged and the next regular shot includes it if enabled.

Script verb (the same handlers the rows run):

```
meshoutliner show|hide skeleton|sockets|body|prop <name>   (body: a variant's parent row's eye, as its click)
meshoutliner solo prop <name> | solo off              (isolate a prop or restore the previous eyes)
meshoutliner select bone|socket|clip|body <name>      (as the row's click: a socket at the Bind Pose selects, again too, elsewhere toggles its highlight; clip bind (or rest): Bind Pose; body enters Ragdoll)
meshoutliner fold|unfold <section|path> | info
meshoutliner reveal <path>                            scroll to that row (only the rows in view are drawn; hover, click and drag need it there)
meshoutliner hover row|fold|eye <path>|body            the mouse onto that widget (then `click`); body: the parent row
meshoutliner expect visible|hidden skeleton|sockets|body|prop <name>
meshoutliner expect row <path> [shown|folded] | expect chosen <path> | expect highlight bone|socket <name>|none
```

A path is the section and the rows' labels (or names) down to the row: `skeleton/Hips/Spine`,
`props/rifle/magazine`, `animations/Bind Pose` (also `animations/bind`, `animations/rest`), `ragdoll/LeftUpLeg`. `expect visible prop` also checks
the view draws the prop as the eye says.

### Mesh rig and animation preview

A rigged `.mesh` (one with `bones`) shows its rig and plays its clips in the mesh editor
(`MeshEditor.Anim.cs`; the pose in `MeshPose.cs`, the bones in `MeshBoneOverlay.cs`).

- **Bones:** Cascadeur's simple skeleton, joint to joint, flat and solid (`MeshBoneOverlay.cs`,
  `MeshBoneInstances`): a solid round dot at every bone's head and a thin solid line (1.5 px times
  `View3D.PixelSize`) from every bone's head to each child's head, so a hand with five fingers has
  five lines from its joint to each finger's root, whatever the hand bone's own length and
  direction (Mixamo rigs, fingers rooted at the knuckles). No halo, no rim, no shading, no
  octahedrons. Dots come in three sizes: 14 px for a root or a branch point (two or more lines
  leave it: the pelvis, the chest, a hand), 8 px for every other joint, 6 px at a chain end's tail.
  A chain end (no child away from its head: a fingertip, the head's top, `weapon`) also has its
  own line, head to tail, and the tail dot, so its length shows. A child on its parent's head (a
  prop's root bone on the bone it is bound to: props bind by parenting, so `rifle/weapon` is
  `weapon`'s child) gets no line from it, and leaves the holder a chain end. Roots have only their
  dot (and their own line if a chain end). One plain look: Cascadeur's green, lightened to #1E7A2E
  so lines leaving the mesh still read on the dark background (Cascadeur's own #0D4A17 vanished
  there), lines and dots alike. A line from a parent's head to a child's is the parent's (its
  extent), as is a chain end's own line: a bone's look colours its dot and its outgoing lines, a
  hidden bone (a hidden prop's) draws neither, and a line into a hidden child is hidden too. The
  chosen bone (one rule in every mode: Animate's selected bone, at the Bind Pose too, weight paint's bone,
  Ragdoll's selected bone, View's outliner-highlighted bone) is flat Blender selected pose blue
  (#50C8FF): its lines 3 px, its dot a size up (18 / 12 / 8 px); a keyed one (an edit on the frame
  shown, Animate) has flat orange (#FFBE33) lines and dot; selected and keyed keeps the blue lines
  and sizes with an orange dot. Every line draws under every dot (a line ends at a dot's centre);
  within each, the plain bones first, then the keyed ones, then the selected one, so a bone lying
  on another (a prop's root bone on the bone holding it, as arms' `rifle/weapon` on `weapon`)
  never hides it (tested in `MeshBoneOverlayTests`). A click picks the nearest dot within 7 px (a
  joint's dot picks the bone whose head it is, a chain end's tail dot that bone), else the nearest
  line within 5 px (both times `View3D.PixelSize`), which picks its owner (a parent-to-child line
  the parent); a tie keeps the bone first in the rig, so `weapon` and not `rifle/weapon`.
  Prop bones and nested props' are drawn the same. (drawn over the mesh, as
  Blender's armature In Front; the clip transport's *Bones in front* turns it off: the lines depth-tested like
  the edit overlay, the dots still on top, at half strength where the mesh hides them; shown only while the bones are). One switch shows or hides them, the only
  thing deciding whether they draw, in every mode (View, 1 / 2 / 3, 4, 5, 6, 7 and Ragdoll's
  Play): the toolbar's bone button (right side, before the grid button; a rigged mesh only) and the
  outliner's SKELETON eye both set it and both show it. On at first on a rigged mesh, so opening a
  character shows what it is rigged to. Entering Animate (6) or Ragdoll (7) turns it on (a bone is
  what they edit; `MeshEditorModes.ShowsBonesOnEntry`); no mode turns it off, and the person's
  toggle holds until the next such entry. Hidden bones can't be picked in the view: Animate's click
  picks nothing (the selected bone stays), Ragdoll's click picks the bodies alone (they are its own
  overlay and always show), weight paint's Ctrl+click samples the mesh; the outliner's bone rows
  still choose the bone in 5 / 6 / 7. No key (Blender has none; the command palette's *Toggle
  Bones*). The switch is per document and *Bones in front* shared, both for the editor session,
  never saved.
- **Sockets** (`MeshSocketOverlay.cs`) show by their own eye (the outliner's SOCKETS), on a static
  mesh too: a yellow dot at each of the mesh's own sockets and its axes (X red, Y green, Z blue),
  `MeshSocketInstances.AxisPixels` long on screen at any zoom; a held prop's sockets
  (`rifle/scope/aim`, nested props' too) only as a small light grey dot in a thin dark ring, no
  axes, where the prop's frame puts them (where it is matters there, not which way); the
  highlighted one (the outliner, Bind Pose's selection) in the active colour, larger, a prop's still
  without axes. Where the pose shown puts them: a socket on a bone (`bone=`)
  follows the bone in View, Animate, the pose preview and Ragdoll's Play; one on no bone stays in
  model space. View (where the pose shows it: "Placing in View") and Animate at the Bind Pose move
  and turn them (G / R, the inspector's Position and Rotation at the Bind Pose: "Animate mode"
  below, `docs/MeshFormat.md` "Editing the rig at rest"); a socket is added or removed in
  the text (`docs/MeshFormat.md`, "Sockets on bones").
- **Props** (`MeshPropPreview.cs`; `docs/MeshFormat.md`, "Props"): the meshes a rigged mesh
  holds are drawn on it where the pose puts them, each from its own file, in the view's shading:
  each prop's geometry and source map are its document's import (`MeshPropImports`), never
  imported by the editor; a prop whose import is still coming appears when it lands, and a prop
  file saved (its export: a new import revision) redraws that prop, the others kept.
  The outliner lists them with their bones (Animate keys them, weight paint can't) and an eye
  each; BIND POSE's *Open* (the prop selected) or the row's menu opens one, nested in the holder
  on the bone that holds it (docs/NestedEditors.md; `meshprops open <name>`: every mode,
  Animate on the prop's own timeline, the holder drawing the prop's unsaved edits); a prop file's change
  re-resolves an open holder in place. A prop's `scale` is drawn as the game draws it (a skinned
  prop's palette `IB * S * world`, a static one at its scaled `Local`).
- **A prop's own clip** (`prop staff "staff.mesh" bone=RightHand clip=bob`; MeshFormat.md "Props",
  "Its own clip"): in the pose preview, over whatever holder clip is shown, the prop's clip runs
  on its own clock (`MeshPose.PropClips`, `PropTime`: it advances while a clip is posed,
  played or paused, and loops when the prop's `.anim` loops), evaluated as the bake evaluates it
  (`RigImporter.PropClipAnim` on the holder's rig: its keys renamed to the holder's
  `<prop>/<bone>`); a holder clip that keys the prop's bones wins (nothing of the prop's clip
  under it, as `SkinnedMesh.SamplePropClip`); at the Bind Pose everything is at rest. The BIND
  POSE inspector's **Clip** (a skinned prop, the holder's own) picks one of the prop's clips or
  none (one undo step; `MeshRestEdit.SetPropClip`), saved as the node's `clip=` (a variant or a
  kit: its `props` block only). The prop's `.anim` is a source dependency of the holder. Script:
  `meshprops clip <prop> <clip>|none`, `meshprops cliptime <s>|off` (the props' clock pinned for
  a shot), `meshprops expect prop <prop> bound <bind> ... clip <c>|none`, `meshprops expect joint
  <joint> above <joint> <dy> [tol]` (logs the height either way); `meshkit info` and `meshprops
  list` show the clip.
- **Clips** are the outliner's ANIMATIONS (a click plays one); the inspector's CLIP section is the
  transport: a scrub slider in the clip's own frames with a tick per marker, play / pause, loop and
  a readout (`frame 12.0 / 22  0.50 s`, then the marker the frame is on); while the clip has edits
  (Animate, below) a *Show edits* toggle, off: the generated clip alone, to compare (C).
- **Loop** is the chosen clip's own `loop` flag (the `.anim` header's `loop=#true|#false`;
  `docs/MeshFormat.md`), not a playback setting: playback loops when it is set and plays once
  when it isn't, and the clip's edits wrap round its end (Animate, below) in the preview and the
  bake alike. A file that doesn't say is off. Setting it is one undo step
  (`MeshDocument.SetClipLoop`), and Ctrl+S writes only that header line of that clip's
  `.anim` (`AnimFile.WithLoop`, through the same `ChangedClipFiles` save as the edits; switching
  it off on a file that doesn't say writes nothing). On a variant (a kit, an item) the clips are
  the parent's: the button, the outliner's loop icons and `meshanim loop` set the flag on the
  parent's document (`MeshDocument.ClipOwner`, the document the project has for the parent
  file), as one step of the undo of the editor where it was clicked (`Undo.RecordOn`: Ctrl+Z there
  takes it back), marking the parent modified and not the variant; Ctrl+S saves the parent, which
  writes the header line as its own save does. The variant's playback, outliner rows and edits'
  wrap follow the parent document's flag at once, unsaved included, and so does every other
  variant of that parent when next shown. With no document for the parent in the project the
  button is greyed and the verb refuses (nothing is written behind the editor's back); a take
  (`<staging>/mocap`) has no flag. A prop's own clip (`prop ... clip=`) plays by its file's flag
  and has no button. `meshanim play <clip> once` still plays a looping
  clip once (that playback only: Space, the play button or a click on a clip plays by the flag
  again). The runtime clip (`AnimationClip3D`) has no loop notion (the game passes `loop` when it
  samples), so the bake carries none: the flag changes a bake only through the edits' wrap.
- **Ground** (`MeshEditor.Ground.cs`, `ClipGround.cs`), the CLIP section's Ground row: the
  clip's `root_speed` (the `.anim` header, m/s: how fast the clip travels played at its own rate;
  the game plays a walk or run at the character's speed / root_speed), to see feet slide. The
  way and a speed are measured from the planted feet (`ClipGround.Measure`: the ball of each
  foot or a paw's toe, sampled at 60 Hz with the edits as shown; while a contact is within 1.5 %
  of the rig's height of its lowest it rides a belt backward, the belt's way the sum of those
  steps, its speed their median, read along the way the clip travels, which is never measured: the
  header's `direction=forward|back|left|right` (not set: forward), set by hand with the row's
  dropdown (one undo step, saved like root_speed by `AnimFile.WithDirection`), with how far the
  feet drift off it; under 6
  steps or 0.05 m/s not measured: an idle, an attack). The row's second line says the
  measurement, a drift of 3° or more and how far root_speed is from it; **Measure** sets root_speed to it. While a measured clip is posed
  the grid's lines scroll under the character at root_speed straight along that axis
  (`View3D.GridScroll`; the grid shader's `grid_shade.yz`; the axes, the square and its fade
  stay), so a planted foot that keeps pace with the lines doesn't slide; scrubbing moves them
  with the frame. Kept like the loop flag: one undo step a change, the parent's document for a
  variant's clip, Ctrl+S writes only that header value (`AnimFile.WithRootSpeed`).
  `meshanim rootspeed <m/s> [<clip>]`, `meshanim measure [<clip>]`,
  `meshanim direction forward|back|left|right|none [<clip>]`, `meshanim expect direction <way> [<clip>]`,
  `meshanim expect rootspeed <m/s> [<clip>] [tol]`, `meshanim expect measured <m/s> <way> [<clip>] [tol]`,
  `meshanim expect scroll <x> <z> [tol]` (the grid's scroll, world X / Z); `meshanim info` ends
  with the ground and the scroll. `NOZ_CLIPGROUND=1 dotnet test tests/NoZ.Editor.Graphics3D.Tests
  --filter FullyQualifiedName~ClipGroundTests.EveryProjectClip` lists every project clip's
  measurement against its root_speed.
- **Pose view:** choosing, playing or scrubbing a clip shows it. The clip is sampled as the game
  samples it (`RigImporter.BakeClip` at the `.meta`'s `animation_rate`, `AnimationClip3D.Sample`,
  `SkinnedMesh.ComputeSkin`), each vertex skinned on the CPU (`Rig.SkinVertex`), and the
  positions pushed through the shaded surface (`MeshEditSurface.SetPositions`: every shading
  follows, normals recomputed) and in Wireframe the overlay's edges; the bones follow.
  Bind Pose (the outliner's Bind Pose, Escape or `meshanim bind`) puts back the rest positions bit for bit.
  Nothing about the clip shown is undoable or saved; an undo or redo while posed shows the state
  undone to, still posed.
- **The clip shown across the modes:** one per document (the clip, its frame, playing or paused,
  or rest), kept across mode switches and in the editor session's memory (Tab out and back), and
  changed only by the person (a clip or Bind Pose in the outliner, the CLIP section, Space / Escape, the
  `meshanim` verbs). Each mode either shows it or shows rest, one table (`MeshEditorModes.ShowsPose`):

  | Mode | Shows |
  |------|-------|
  | View (`) | the clip shown |
  | 1 / 2 / 3 select and edit | rest: G / R / S, the operators, the knife and entity drags work on rest positions |
  | 4 UV paint | the clip shown: the brush, Sample and `meshpaint where` see the posed surface (`MeshPaint.SetPositions` at a stroke's start) |
  | 5 weight paint | the clip shown (below) |
  | 6 Animate | the clip shown (it needs one: the first if none) |
  | 7 Ragdoll | rest: bodies are edited on the rest bones; the impact test arms its own pose |

  A mode that shows rest holds the clip (`MeshPose.Hold`): the clock stops, the CLIP section
  stays with "At rest while editing" and its frame and play greyed, and the outliner keeps the clip
  highlighted. The next mode that shows it shows it again at its frame, playing again if it was.
  Nothing has to be put to rest to edit, and editing doesn't lose the clip. A click on a clip in
  the outliner from 1 / 2 / 3 or Ragdoll is asking to see it, so it goes to View (` goes back), as
  a click on a body enters Ragdoll; the `meshanim` verbs there only set the clip shown.
- **Clips** are read when the editor opens (baked on first show) and again when the document is
  exported or a clip's `.anim` (or the `.meta`) changes on disk (polled twice a second).
- **Weight edits** (weight paint, below): `Rig.UpdateVertex` then the editor's
  `RefreshPoseVertex(v)` (or `MeshPose.Reskin(v)`) re-skins that one vertex in the posed
  preview. A rig built again with the same skeleton (only weights changed: a commit, its undo)
  keeps the baked clips (`Rig.SameSkeleton`).

On a character (8,268 vertices, 9,199 faces, 65 bones): the editor builds in about 140 ms (overlay
40, surface 90; Debug), an orbit frame's update 0.05 to 0.1 ms; reading the 4 clips about 15 ms.
A posed frame costs 0.05 ms to evaluate and 1.4 ms to push into the surface in Release (0.7 and
about 7 ms in Debug): face normals and moved n-gons 0.3, corner normals 0.8, vertices and upload
0.3 (`meshanim info` prints the split).

| Key (pose view: View, UV and weight paint) | |
|-----------------|-|
| Space | Play / pause |
| Escape | Bind Pose |

Script verbs (screenshots use `frame`, so they're deterministic):

```
meshrig show | hide | infront on|off | info | sockets | props
meshrig click|pick <bone> head|mid|tail [dx dy]   a click on the bone as drawn (pick only logs what it would select; mid: the middle of
                                         its own line, or of the line to its first child)
meshrig expect pick <x> <y> <bone>|none  the bone a click at those view pixels picks
meshrig hover button                     the mouse onto the toolbar's bone button (then `click`)
meshrig expect drawn|notdrawn            whether the last frame drew the bones (`frames 1` after a change;
                                         fails too if the switch the button and the eye show disagrees)
meshrig expect bones <n> | expect head <bone> <x> <y> <z> [tolerance]   (model space, posed or rest)
meshrig expect socket <name> <x> <y> <z> [tolerance]                    (its origin, posed or rest)
meshrig expect prop <name> <vertex> <x> <y> <z> [tolerance]             (a prop vertex as drawn)
meshanim list | info | play [<clip>] [once] | pause | rest
meshanim loop on|off [<clip>]           the clip's loop flag, as the button (one undo step; Ctrl+S saves it; a variant's: the parent's)
meshanim frame <f> [<clip>] | time <s> [<clip>]                          (holds the pose, paused)
meshanim expect clip <name> | expect frame <f> [tolerance] | expect playing|paused|bind
meshanim expect shown <clip>|none [playing|paused]   the clip shown, held at rest by the mode or not
meshanim expect held                    the mode shows rest with a clip shown kept
meshanim expect loop on|off [<clip>]    (no clip named: the one shown, else the first)
```

`meshanim expect bind` (or `rest`) also checks that the surface's positions and normals are the rest ones,
bit for bit, and that the overlay isn't showing a pose (in a mode that holds the clip too). In
such a mode `play`, `frame`, `time` and `pause` set the clip shown, and `expect frame` checks
its frame.

### Mesh weight paint

Weight paint mode (`MeshEditor.Weight.cs`, the model in `MeshWeightPaint.cs`) paints how
much a bone moves each vertex of a rigged `.mesh`: Blender's weight paint, simpler. 5 (or the
toolbar's droplet button beside UV paint's brush; only a rigged mesh has it, and 5 does nothing
on a static one) enters it; 1 / 2 / 3 / 4 leave it. It holds Solid shading (as UV paint holds
Material; leaving goes back) and draws the surface as a heat map of the active bone's weights
on Blender's ramp: blue 0, cyan, green, yellow, red 1 (the `weight3d` shader, a twin of
`solid3d` reading the vertex colour's x, the weight, per pixel). The Wireframe button is UV
paint's toggle here too: the wire over the heat map (`meshweight wire on|off`), its own on/off
kept as `view_3d wire_over_mesh_weight`; Solid and Material choose as ever.
As in UV paint the selection isn't shown as a selection (no tint, no selected or active colours)
and is kept as it was for 1 / 2 / 3; it is the mask (UV paint's, "The selection mask": M, the
panel's Mask row, the faces outside drawn dark and striped over the heat map; here the selected
faces' vertices are painted, those on the mask's edge too).

| Key (weight paint) | |
|--------------------|-|
| left drag | Draw: the active bone's weight under the brush toward Weight (Strength squared x falloff, at most that share of the way a stroke (Strength 0.1: 1 %, 0.5: a quarter): the dabs along a drag don't build up, Blender's Draw without Accumulate); Weight 0 takes it away |
| Shift + left drag | Smooth: toward the mean of the edge neighbours' weights on the active bone (gentle: half the way a radius of travel at strength 1) |
| Ctrl + left click | On a bone (its dot within 7 px, else its line within 5 px, bones shown): that bone becomes active. On the mesh: the bone that moves that vertex most becomes active, and Weight its weight there |
| [ / ] | The brush radius a tenth smaller / larger (view pixels) |
| B, Shift + B | The brush radius / strength with the mouse (Blender's F / Shift+F): a ring left of the cursor, the cursor's offset right of its centre is the value (left smaller, right larger, 0 at the centre and past it; strength: a share of a 200 px ring); Shift fine, Ctrl snaps (5 px, 0.05); click / Enter sets, right click / Escape puts it back |
| M | The selection mask on / off (shared with UV paint) |
| H, Alt + H | Hide / reveal as ever (at rest or posed): hidden faces are neither drawn nor painted |
| T | Stretch overlay on / off (below; also the inspector's Stretch toggle) |
| Up / Down | Hold the next / previous marker of the clip (below; also the inspector's Pose row) |
| Space / Escape | Pose view's play / pause and rest (posed) |

- **Active bone:** a click on a bone in the outliner's SKELETON (non-deform bones dimmed) makes it
  active. It opens on the first
  deform bone that moves a vertex. The active bone is drawn selected (Blender's selected pose
  blue, thicker, its dot larger; "Mesh rig and animation preview", Bones). A non-deform bone (`deform=#false`) is refused with a log line.
- **Normalised as it paints** (Blender's auto-normalise, no locks): every touched vertex keeps at
  most 4 bones summing to 1, the active one as painted, the others scaled to make up the rest
  (the weakest dropped when a fifth comes in). A vertex on the active bone alone gives what it
  loses to the bone's nearest deform ancestor (the forearm's to the upper arm, what a joint's
  skin blends with); on a root bone it keeps 1.
- **The brush** is UV paint's (one Radius and Strength for both); its Soft / Hard are weight
  paint's own tools in the view's column (`view_3d tool_mesh_weight`, kept apart from UV paint's
  and across restarts; "The view's tool column"): Soft (smoothstep) or
  Hard falloff at the vertex, or at the nearest point under the brush of its area of a face
  (`MeshBrushCover`, as UV paint: a dab inside a big face paints the vertices whose areas it
  covers), whichever is more, dabs every 10 % of the radius, only what shows (vertices facing
  the view and not behind the surface, areas a ray through the brush meets first; `MeshRayTree`
  over the shown faces), every face that shows, or with the selection mask the selected faces'
  vertices (the faces outside still hide what is behind them; hidden faces never).
- **Under a body:** when the variant draws its parent under it ("Mesh variants", Body: full or
  worn), the body as drawn, posed with it, hides the item from the brush as the item's own
  faces do: a vertex or a part of a face that lies behind the body by more than a slack along
  the view's ray is neither painted nor sampled (`MeshWeightPaint.SetOccluder`: the body's
  drawn triangles in a `MeshRayTree`, built once per pose when a stroke or a sample begins).
  The slack is the kit's default margin (`SurfaceCover.DefaultMargin` of the parent, 1.25 % of
  its height: 1.5 cm on the 1.2 m figure): cloth just under skin that pokes through is still
  painted, since that is the cloth to fix; cloth on the far side of a limb is not. Body off:
  as without it. The stretch overlay's marks (below) let a brush take a vertex that faces
  away, not one the body hides. UV paint and the edit modes' picking don't look at the body. On the figure
  under a 562-face tunic (Debug): 0.03 ms more a dab, and 23 to 29 ms once per pose when the
  first stroke builds the body's tree (16,249 triangles).
- **Posed:** painting works in pose view. A clip chosen before or after entering stays; the
  brush sees the posed surface (the tree made from the pose's positions when the stroke
  begins), and each dab re-skins the vertices it changed on the document's rig
  (`Rig.UpdateVertex` with the stroke's weights, then `RefreshPoseVertex`), so the pose
  follows the stroke live. Scrubbing and play still work; leaving the mode keeps the clip (1 / 2 /
  3 show rest with it held, View shows it).
- **Live and committed:** a stroke works on its own unrounded weights: the heat map updates as a
  few ranges of the vertex buffer (`MeshEditSurface.SetVertexHeat`, `Graphics.UpdateMeshVertices`:
  the changed vertices' corners, nearby ones as one range).
  At its end the touched vertices whose weights the file would keep differently become one undo
  step (`MeshDocument.SetWeights`: Source with them, the rig kept with those vertices read
  again; the surface and the model take the new Source without a rebuild). The file writes only
  those vertices' `w` children, to 0.001 summing to 1 (what rounding leaves over goes to a bone
  other than the painted one). An undo or redo is exact (Source and the rig built again from
  it) and, when only weights changed, keeps the pose.

On a character (8,268 vertices, 65 bones) a 60 px dab costs about 0.2 to 0.3 ms (Debug and
Release alike: the brush, then 0.02 to 0.03 ms for the heat map and re-skin; the brush's rays
through its area add about 0.5 ms a dab in Debug along a posed 40 px drag); a stroke's start
builds the ray tree when the positions changed (rest once, then each new pose: 40 to 60 ms), else
a few ms; posed, each frame of a stroke pushes the re-skinned positions into the surface (the
pose's own push, 1.4 ms Release, about 7 ms Debug). `meshweight info` prints a stroke's split.

Script verb (window pixels, as the script's mouse steps; the same code the mouse runs):

```
meshweight mode [on|off]
meshweight bone <name>                          exact, or the part after ':' (LeftForeArm)
meshweight weight <w> | radius <px> | strength <s> | falloff soft|hard
meshweight set <x> <y> [radius] [strength]      one Draw dab (a click)
meshweight stroke <x0> <y0> <x1> <y1> [smooth]  a drag
meshweight smooth <x0> <y0> <x1> <y1>           a Shift drag
meshweight sample <x> <y>                       Ctrl+click
meshweight where <v>                            logs vertex v's window pixel (posed when posed)
meshweight expect weight <v> <bone> <w> [tolerance] | expect bone <name> | expect heat <v> <w> [tolerance]
meshweight wire on|off | expect wire on|off     the Wireframe toggle: the wire over the heat map (kept)
meshweight mask [on|off|toggle] | expect mask on|off|active|inactive   the selection mask (M; shared with UV paint)
meshweight info                                 wire, bone, brush, the vertices the brushes take, the last stroke (dabs, ms, vertices changed)
meshweight stretch on|off|toggle                the stretch overlay (T)
meshweight stretch info                         vertices past each mark, the worst 6 (ratio, strongest bone), overlay triangles, timings
meshweight stretch ratio <v>                    logs vertex v's ratio
meshweight stretch expect squashed|stretched|marked le|ge|eq <n> | expect ratio <v> <r> [tolerance]
meshweight marker next|prev|first|last|<name>|<n>   holds that marker of the clip (Up / Down); n counts from 1
meshweight marker info | expect <name>|none     the clip's markers and the one held
```

#### Stretch overlay and markers

**The stretch overlay** (`MeshStretchOverlay.cs`: `MeshStretch`, `MeshStretchMap`; the editor's
side in `MeshEditor.Stretch.cs`) shows how the pose deforms the skin, so a bad weight is
seen without scrubbing for it. T (or the inspector's Stretch toggle; on for the session until
turned off, in weight paint only) colours the surface as posed against rest: each vertex's
ratio is the worst of its edges' posed over rest length (worst by `max(r, 1/r)`, so a halving
counts as much as a doubling; an edge shorter than 1e-6 at rest has none). Squashed is blue,
stretched red: neutral within 5 % of 1 (no colour), a smooth ramp in log space from pale to the
mark's colour (alpha up to 0.6), and saturated past the marks, `SquashMark` 0.67 and
`StretchMark` 1.5 (alpha 0.92). At rest everything is 1. The heat map gives way to plain Solid
under it (the `weight3d` shader reads only the weight), and the colours are a `FaceMesh3D`
overlay on the surface's own corners and indices (`View.DrawFaces`, depth-tested, pulled toward
the eye as the edit overlays are; only triangles with a coloured corner; no shader of its own).
It follows the pose (a clip played, scrubbed or held) and each dab's re-skin
(`RefreshPoseVertex`), so it updates live while the brush changes weights.

With the overlay on, the brushes take the vertices it colours (`MeshWeightPaint.SetMarked`, set
as a stroke begins) even facing away from the view, still only where nothing hides them: a
collapse folds the skin over, so what shows red or blue is often its back, which a brush that
takes only front-facing vertices can't reach. Smooth pulls those vertices all the way to their
neighbours' mean at strength 1 (times the falloff), not by the travel's share, so a few passes
over a collapse clear it. Smoothing is diffusion: a wide patch painted hard to 0 fills only from
its edge, and is quicker repainted with Draw first.

On a character (8,268 vertices, 17,445 edges, 9,199 faces; Debug editor) the ratios take 0.7 to
1.0 ms and a whole update (ratios, colours, upload) 1.6 to 2.9 ms, once per pose change or dab
(nothing on a frame where neither changed); the first update, which makes the GPU mesh, 5 to
70 ms. At the test clip's "up" (the arms raised 120 degrees) it marks 81 squashed and 21
stretched vertices at the armpits and shoulders.

**Markers** (a clip's `markers` section, `MeshPoseClip.Markers`, as Animate shows them on
its timeline): Up / Down hold the next / previous marker of the clip shown (`MeshMarkerStep`,
round the ends; with no clip shown the first clip that has markers is chosen), paused at its
frame, so a deformation is checked pose by pose. The inspector's Pose row has the same two
buttons and shows the marker held and its number (`up  3/4`), or the frame between markers.

### Mesh animate: edits on top of a clip

Animate mode (`MeshEditor.AnimEdit.cs`; the data and maths in `NoZ.Editor.Graphics3D.Anim/AnimEdits.cs` and
`NoZ.Editor.Graphics3D.Anim/AnimSampler.cs`, the format in docs/MeshFormat.md "Edits") adjusts a generated clip
(a Mixamo or Mesh2Motion bake) without touching its keys: what a person changes is kept as sparse
**edit keys** on top, in the clip file's `edits` section, and the clip played and baked is the
base plus the edits, the editor's preview and the bake through the same `AnimSampler`, so
the two are the same pose bit for bit. `NoZ.Editor.Graphics3D.Anim` (AnimFile, AnimEdits, AnimSampler) is a project
of its own on the engine alone, so tools/art/MeshConvert poses clips through the same code
(its `Rig/GameClip.cs`; the sampler takes any `IAnimRig`, the importer's `Rig` among them). 6 (or the toolbar's keyframe button after weight paint's;
a rigged mesh has it) enters it on the clip shown, or the first, paused on a whole frame, and at
the Bind Pose when that is what the person chose and still shows (the Bind Pose row in View,
Escape; a mesh just opened shows rest without a choice and enters on its first clip, so 6 then R
keys a clip, never the rig); 1 to 5
and ` leave it as they leave the other modes, and View remembers it (with the bone and the compare
toggle). With **Bind Pose** shown (the outliner's Bind Pose row; a mesh without clips is always at it) the
mode edits the rig itself instead: bones' rest frames, sockets, props' placement, props added and
removed (`MeshEditor.Rest.cs`, the edits in `MeshRestEdit.cs`; docs/MeshFormat.md
"Editing the rig at rest"). In View G / R on a bone picked in the outliner go straight there with
it selected and start the move (`MeshEditor.RigKeys.cs`, the rules in `MeshRigKeys.cs`); a socket,
prop, effect or camera is moved in View itself, where it is drawn ("Placing in View"), to the
same offsets.

- **Alt+G / Alt+R at the Bind Pose put a thing back on its bind** (`MeshRigKeys.DecideClear`,
  the edit `MeshRestEdit.ClearOffset`): the selected prop's, socket's or own effect's offset
  position (Alt+G) or rotation (Alt+R) goes to `0 0 0`, the other left as it is, one undo step
  each, through the same edits its inspector fields make (a save writes what `0 0 0` typed would;
  the same read-only rules). Nothing is dragged, so the mouse may be anywhere (over the outliner
  after a row's click). Already `0 0 0`, a read-only selection (a parent's prop, a held prop's
  socket or effect), a bone, a camera or nothing selected: a note saying so and what to do
  instead. In View the same keys clear the selected socket, prop, effect or camera where it is
  ("Placing in View"). On a clip a bone still
  gets the "no change" key (below); no bone selected is a note. Script: `meshrest clear
  position|rotation` (the same answer where the editor is), `meshprops expect prop <n> bound <b>
  offset x y z rx ry rz`, `meshrest expect socket <n> offset x y z [rx ry rz] [tol]` (in its
  bone's frame), `mesheffects expect effect <n> bound <b> offset ...`.

- **The rig keys say why** (`MeshRigKeys.cs`): G / R / S (and Alt+G / Alt+R) that move nothing in Animate, at the
  Bind Pose or on a thing picked in View show a two-line note in the view above the strip (what
  happened, then what to do; four seconds; logged as `mesh editor: ...`): nothing or no bone
  selected, a read-only selection and its file, S where nothing scales, the mouse not over the
  view (the keys act only there: `View3D.BeginTransform`), a bone selected on a clip in View (moved
  at the Bind Pose), a kit's item or body (no placement of its own), clips that take no keys (a take, LIVE; a variant's clip of its parent's takes them into its layer, Mesh variants "Clips"). A refused rig
  edit from a field or a verb is a note too. `meshrest info` ends with the last note,
  `meshrest expect note <text>|none` checks the one shown.

- **Bones** show when it is entered (the bone button hides them again). One is selected at a time:
  a click on it in the view (its dot, else its line, as drawn: "Mesh rig and animation preview"; a click on nothing deselects; with the
  bones hidden a click does nothing) or in the outliner. It is drawn selected (blue, thicker, a larger dot:
  "Mesh rig and animation preview", Bones); the bones with an edit on the frame shown are drawn
  orange (#FFBE33, Blender's selected keyframe) in the view (the selected one keeps its blue look
  with an orange head dot), and their outliner rows have a diamond (orange on such a frame).
  The inspector's ANIMATE section edits its key on the frame shown (*Rotate*, *Move*).
- **The timeline** is a strip along the bottom of the view (`View3D.BottomPanel`: the view's
  presses and the cursor leave it alone, as the toolbar): frame numbers, the playhead (Blender's
  blue) and the clip's markers on a ruler; a **summary** row with a diamond on every frame where
  any bone has an edit, and the selected **bone**'s row with its edits. The base keys aren't shown
  (every frame of a bake has one). A click or drag on the strip sets the frame (whole frames); a
  click on a diamond selects it (orange), a drag retimes it (on the summary row every bone's edits
  on that frame move together; one undo step on release; a key dropped onto another replaces it).
- **Keys**: R rotates the selected bone about its head, G moves it, through the shared transform
  (X / Y / Z lock, the bone's own axes as posed with Local (L; Normal is Local here), typed values, Ctrl snaps, Escape or right click cancels exactly; S does
  nothing, and says so). Confirming always makes or updates the edit key on the frame shown (there is no
  auto-key toggle): R keys only the rotation channel, G only translation. Alt+R / Alt+G key "no
  change" (offset nothing), so an edit fades out by there instead of holding (no bone selected:
  a note; at the Bind Pose the same keys clear a prop's, socket's or effect's offset, above).
- **Other keys**: X or Delete deletes the selected diamond (on the summary row, every bone's edits
  on that frame); Space plays and pauses (a pause lands on a whole frame); Left / Right step a
  frame (held: repeats); Up / Down jump to the next / previous edit (the selected bone's when it
  has any, else any bone's); Escape deselects the diamond; **C** (and the CLIP section's
  *Show edits* toggle, shown while the clip has edits or they are hidden) shows the clip without
  its edits and back.
- **Copy and paste** (`MeshEditor.AnimCopy.cs`, the rules in `AnimEditCopy.cs`):
  **Ctrl+C** copies the selected bone's whole edit track in the clip shown (every key, its frame
  and its rotation / move values); with no bone selected, every bone's edits in the clip. It
  changes nothing and logs what it copied (`copied 3 keys of rifle/mag from rifle_idle`); a bone
  or clip without edits leaves the clipboard as it was. **Ctrl+V** pastes onto the same-named
  bones of the clip shown (usually another clip; the same clip, or a clip of another rigged mesh,
  works too): each copied bone's edits there are replaced by the copied keys at the same frame
  numbers (both channels), and bones the copy doesn't name keep theirs. Keys past the clip's last
  frame are dropped; a channel whose keys all lie past it keeps its last key, moved onto the last
  frame. Bones the rig doesn't have are skipped (none left: refused); the log says what was
  pasted, dropped and skipped. One undo step; on a variant it goes into its layer, as R / G. The clipboard is the
  editor session's own (not the system clipboard). Both are commands too (*Copy Bone Edits*,
  *Paste Bone Edits* in the palette; outside Animate they only log that they need it).
- **Undo**: each adjustment, retime, delete and "no change" key is one undo step; the edits are
  immutable values in the document (`MeshDocument.ClipEdits` / `SetClipEdits`), so undo and
  redo restore them exactly and the pose follows (bit for bit: `meshpose remember` / `expect
  same`). Undoing back to the saved edits still shows the document modified. A step from before
  a save or before another program changed the clip's file takes back only what was done here.
- **Save** (Ctrl+S) writes each clip whose edits or loop flag differ from its file: only the
  `edits` section and the header's `loop` change (`AnimFile.WithEdits`, `AnimFile.WithLoop`),
  every other byte of the `.anim` and the `.mesh` stays as it was. A clip's file another program
  wrote meanwhile is put together with the edits, key by key (`docs/MeshFormat.md` "Two at one mesh");
  the clip files are the mesh's source dependencies, so a save (or a converter run) re-exports it.
  A converter that rewrites a clip (`MeshConvert clip`) keeps its edits and loop flag;
  a clip it writes new gets `loop=#true` when it measures as a closed cycle (`MeshConvert clip
  cycles` lists that measurement for every clip of a mesh).

Script verb (the same handlers the keys and the strip run):

```
meshpose mode [on|off] | clip <name> | bone <name>|none | frame <f> | step <n> | next | prev
meshpose rotate <deg> [axis x|y|z] | move <m> [axis x|y|z]      R / G, typed and confirmed
meshpose zero r|t | select summary|bone <f> | select none | delete | retime <from> <to> [all]
meshpose edits on|off|toggle | play | pause | info | where <bone> | write <clip> <file> | remember
meshpose copy | paste                                            Ctrl+C / Ctrl+V
meshpose expect same | key <bone> r|t <f> [x y z [tol]] | nokey <bone> <f> [r|t] | frames <f,..|none> [bone]
    | bone <name>|none | frame <f> | edits on|off | keyed <bone,..|none> | head <bone> x y z [tol]
    | mode on|off | modified | unmodified | clipboard none|<bone,..>|all [keys]
```

### Mesh live capture: LIVE and takes

A webcam tracker that speaks the VMC protocol (OSC over UDP to 127.0.0.1:39539) poses the open
character live and records takes: Animate's LIVE section (Live, the port, the status line,
Calibrate and Record after a countdown, a take's Length, Stop, Smooth), the view's overlay for a
performer 3 m away (the countdown, CALIBRATED, REC and its seconds, a stalled stream; a tick and a
tone), takes in `<project>/<staging>/mocap/<body>/take_NNN.anim` (`<staging>`: `editor.cfg` `[editor]
staging_path`, default `staging`) listed after the clips (tagged
`take`, never saved with the mesh, edits on them refused; the row menu renames or deletes a take's
.anim, .json and .vmc together, or retargets it again), the stream's switches folded under the
buttons (**Stream**: handedness, rest, facing, Reset; applied live, kept across restarts in
`.noz/project.cfg`), `meshlive` verbs, a test sender that plays one of our clips as a tracker
would (`noz vmc send <mesh> <clip>`, `meshlive send`), and the tools to study a recorded session
without the performer: `meshlive replay` (a `.vmc` fed into the receiver with its own timing, a
frame held), `meshlive describe` (the stream in numbers: rate, bundling, bones, the readings of
its conventions, best first) and `meshlive retake` (a take retargeted again from its `.vmc`). The
stream, its conventions (what is unverified), the map, the retarget, Calibrate, Record, "When it
looks wrong", "Studying a session" and how to try it: `docs/LiveCapture.md`. Code: `Live/`
(Osc, VmcReceiver, HumanoidNames, LiveRetarget, LiveTake, VmcSender, VmcReplay, LiveDescribe,
LiveCues, LiveCapture) and `MeshEditor.Live.cs`.

### Mesh ragdoll: bodies and joints

Ragdoll mode (`MeshEditor.Ragdoll.cs`; the edits in `MeshRagdollEdit.cs`, auto-generate in
`MeshRagdollAuto.cs`, the drawing in `MeshRagdollOverlay.cs`, the format in docs/MeshFormat.md
"Ragdoll") edits a rigged mesh's `ragdoll` block, and its impact test shoots it down with the
engine's kill code and solver (below). The overlay draws from one matrix per bone: the rest pose,
or the test's while it runs. 7 (or the toolbar's button after Animate's; a rigged mesh whose rig
builds) enters it; 1 to 6 and ` leave it as they leave the other modes, and View remembers it
with the selected body. The toolbar lights only the current mode's button (the select modes'
only in Select mode).

- **Shows** the rest pose (the clip shown is held, and shows again in the next mode that shows
  it), the bones, no edit cage, and every body as a
  tapered capsule drawn with the View3D overlays: translucent light blue faces and outlines,
  depth-tested with what the skin hides fainter (`behindFade`), the selected body orange. The
  selected body's joint: a ball's swing cone (gold, around its cone axis, opening `swing`) and
  twist arc (light blue, `min`..`max` about the bone); a hinge's axis line and its `min`..`max`
  arc. Its handles are white dots in front of everything, the hovered one orange.
- **Select** one body at a time: a click on a handle drags it; else on a bone (its dot within 7 px,
  else its line within 5 px, while the bones show) selects the bone; else on a capsule (a swept-sphere ray test) its body;
  else nothing. The outliner picks a bone too (its RAGDOLL section a body); bones with a body
  are marked there. A bone without a body can be selected, for Shift+A.
- **Edit**: Shift+A adds a body on the selected bone fitted to its skin (`RagdollAuto.FitOne`:
  the auto rules for one body, its part's mass, else its capsule at the ragdoll's density);
  X / Delete deletes it. Handles: start radius, end radius, length (the tip), the cone's edge
  (swing), the arc's ends (min, max); a drag previews, its release is one edit, Escape or right
  click cancels. S scales the radius (both ends) through the shared transform (typed values,
  Escape cancels). Numpad . frames the selected body (every body without one).
- **Inspector** (RAGDOLL): the selected bone first: radius, end radius, length, offset, mass (the
  body's own kg), joint (None / Ball / Hinge), the cone or hinge axis, swing, twist or hinge min /
  max, Delete (or Add body); then Total kg (typing a total rescales every mass in proportion),
  Symmetry, the impact test, Auto-generate, Copy from....
- **Symmetry** (on by default, for the editor session; `RagdollSymmetry`): a bone's partner is
  its name with the other side, as a mirrored clip pairs them (the engine's `BoneSides`): `Left`/`Right`
  (as a prefix, suffix or after a namespace: `mixamorig:LeftArm`), `.L`/`.R`, `_l`/`_r`, `-l`/`-r`, any
  case, and a last `L`/`R` (`HemL`) of two that lie on two sides. An edit on one side is made on
  the partner too, mirrored across X = 0 (`RagdollEdit.Mirror`, in model space so any bone roll
  works: offset and cone axis by M = diag(-1, 1, 1), a hinge axis by -M with min / max kept, a
  ball's twist `min..max` to `-max..-min`), copying only the fields the edit changed; add and
  delete act on both; a partner without a body gets the whole mirror. The inspector lists bones
  with a side and no partner (`meshragdoll unpaired`).
- **Auto-generate** replaces the ragdoll (one undo step): the rules are the header of
  `MeshRagdollAuto.cs`. Bones by name (hips / pelvis, spine, chest, neck or head, upper arm,
  forearm, thigh, shin, foot), else by the hierarchy's shape; capsules along the bone to its
  farthest child, radii the 40th percentile of the skin's distances from the bone (vertices
  weighted to it, its own segment, each half for its end), never below the floor; masses by part
  from the game's built-in humanoid table (pelvis 7, chest 8, head 3, upper arm 1.5, forearm 1.2,
  thigh 2.6, shin 1.6, foot 0.6 kg; a separate spine body takes 3 of the pelvis's 7; not scaled by
  height); the built-in's joints (knees hinges 0..130, the rest balls: waist 35 / +-30, neck
  50 / +-60, shoulder 120 / +-80, elbow 135 / +-80, hip 72 / +-40 leaning forward, ankle 40 / +-20).
- **Copy from** opens the asset browser (`AssetBrowser.OpenAt`) on the other rigged meshes and
  copies the chosen one's ragdoll by bone name (one undo step); bodies whose bone this mesh
  doesn't have are logged and left out.
- **Undo** is exact (the ragdoll is an immutable value in the document's `Source`,
  `MeshDocument.SetRagdoll`). **Save** (Ctrl+S) rewrites only the `ragdoll` block's lines
  when nothing else changed (`MeshFile.WithRagdollText`); every other byte stays.
- **Impact test** (Space or the inspector's Arm; `MeshEditor.RagdollPlay.cs`, the
  simulation in `MeshRagdollPlay.cs`) is a test: nothing in it is undoable or saved. It builds
  the solver's rig from the document's ragdoll as it is in memory (unsaved edits count; a
  variant's is its parent's with its overrides): `RigImporter.Import` of the Source,
  written and read back as a `SkinnedMesh` (no upload), then `RagdollRig.Build` (about 0.1 to
  0.25 s on figure, once per Source: a reset or a replay builds nothing).
  - **Armed**, the body stands in the inspector's **Pose** (Bind pose, or a clip at a **Frame**,
    evaluated as the pose preview does) until it's shot, its bodies drawn where the pose has
    them. The floor is a plane at the skin's lowest rest point (the grid is drawn at that height
    while the test runs). **Speed m/s** is how fast it runs along the model's forward (the
    engine's -Z turned back by the .meta's `[mesh] yaw`) when it's shot; it keeps `inherit` of
    it (0.7 in a game: the game's corpses keep 0.7 of the enemy's last velocity, upward part
    dropped, every particle the same).
  - **Shooting**: a click casts the view ray against the skinned triangles where they are drawn
    (every usable face's triangulation over the current positions, a `MeshRayTree` rebuilt as
    the skin moves; not the capsules) with the **Preset** at its **Strength** (N s; the field
    starts at the preset's value). A point preset hits at the point along the ray (a spread one
    casts its `count` pellets round the ray with `RagdollImpacts.SpreadDirection`, each that
    lands a hit); a blast goes off where the ray meets the skin, or else the floor. A miss does
    nothing. Each shot shows a mark for 2 s (an arrow along a hit, a cross and its reach on the
    ground for a blast).
  - **Stacking and the release** are the game's: the first shot starts the window (`window`,
    `RagdollSettings.HitWindow`, 0.15 s); every shot until it closes stacks, and then the body is
    released with them all (`RagdollImpacts.Release` from the held pose: placed, pulled out of
    the floor, the inherited velocity, the stacked push), as a game kill takes every hit in the
    window before the killing one (the last) and the blasts that went off as it died. A shot on
    the ragdoll after that pushes it at once (`RagdollImpacts.Apply`, `AddVelocities`, which
    wakes it). It then runs in real time with `RagdollSettings.Default` (sleep as below), the
    skin following its bodies on the CPU.
  - **Replay** (P, or the inspector's) arms the last run's pose again and makes its shots at the
    same moments (before the release at the same times after the first, after it at the same
    solver tick). The same document gives the same particles bit for bit. A shot is made at the
    **Strength now when the Preset now is the one it was made with** (change the strength and
    replay to compare), else at its recorded impulse; an edited document (masses, limits) takes
    each point from its joint where the body is when it is made. **Slow motion** (T): 0.25x.
  - Space again or Escape resets to the held pose (armed with nothing shot, Space turns it off);
    leaving the mode and any edit (handles, S, fields, Shift+A, X, Auto-generate, Copy from,
    undo: anything that replaces the document's `Source`) stop it first. Asleep
    (`RagdollSettings.Default`'s sleep: under 0.15 m/s mass-weighted RMS, no part over 1 m/s,
    touching for 15 steps; figure shot in the chest sleeps under a second after it
    lands), its clock stops and it lies where it fell.
  - **Presets** are the project's, in editor.cfg (`MeshRagdollImpactConfig`; problems are logged,
    and without the section there are a built-in `push` (point 120) and `blast` (blast 240
    reach 1)):

    ```
    [ragdoll_impacts]
    window = 0.15                               s: shots this soon after the first stack
    inherit = 0.7                               share of the Speed field the body keeps
    <name> = point <N s> [count <n>] [cone <deg>]   a shot; count pellets in a cone (its radius)
    <name> = blast <N s> reach <m>                  a blast; its push falls off to nothing at reach
    ```

    A blast preset holds its reach (how far it still pushes, about 1.5 times what it harms), not the
    radius. For scale: a pistol's round 7, a rifle's 34,
    a shotgun 8 x 7 in 4.5 deg, a grenade 200 reach 6.

| Key (Ragdoll mode) | |
|---|---|
| left click / drag | Select a handle (drag it), a bone or a capsule |
| Shift+A | Add a body on the selected bone, fitted to the skin |
| X / Delete | Delete the selected body (and its partner with Symmetry) |
| S | Scale the radius (typed values) |
| numpad . | Frame the selected body |
| Space | Impact test: arm it (held in the Pose) / reset to the pose / off when nothing's shot |
| left click (armed) | Shoot the preset at the skin under the mouse (a blast: there or on the floor) |
| Escape (armed) | Reset to the held pose |
| P | Replay the last shots from the same pose |
| T | Slow motion (0.25x) on / off |

Script verb (the same handlers the keys, clicks and fields run):

```
meshragdoll mode [on|off] | select <bone>|none | add [bone] | delete [bone] | mirror on|off
meshragdoll set radius|end|length|mass|swing|min|max <v>|none | set offset|axis <x> <y> <z>|none | set joint none|ball|hinge
meshragdoll total <kg> | auto | copy <mesh> | scale <f> | info | unpaired | write <file> | remember
meshragdoll press <handle>|<bone>      the mouse onto it, left button down (then moveby / up)
meshragdoll click <bone>
meshragdoll expect mode on|off | selected <bone>|none | count <n> | body <bone> [<field> <v..> [tol]] | nobody <bone>
    | total <kg> [tol] | same (as remembered) | text <file> | modified | unmodified | handle <name>|none
    | equal <bone> <bone> radius|end|length|mass|swing|joint
meshragdoll revert [bone]                a variant's override taken away (below, "Mesh variants")
meshragdoll expect override|inherited <bone>
meshragdoll arm [<clip> <frame>] [<speed>] [live]   armed in the pose (no clip: bind), its clock held
                                         for `step` (live: real time, as Space)
meshragdoll hit <x> <y> [preset] [N s]   a shot at view pixels (the click's handler)
meshragdoll hitbone <bone> [preset] [N s]   a real click on the bone's middle where it's drawn
meshragdoll blastat <x> <y> <z> [preset] [N s]   a blast there
meshragdoll preset <name> [N s] | strength <N s> | replay | slowmo on|off | step <seconds> | reset | off
meshragdoll keep                         the particles now (for expect kept)
meshragdoll expect off|armed|stacking|released|falling|asleep | hits|blasts|shots|wakes <n>
    | above|below <bone> <y> | moved <m> | kept [tol]
```

### Mesh variants: a surface on another mesh's rig

A variant (`MeshFile.Variant.cs`; the format in docs/MeshFormat.md "Variants") is a `.mesh`
with `parent "<path>"`: its own surface and weights on the parent's skeleton, clips and ragdoll.
It is a skinned mesh document (`SkinnedMeshDocument.HasBones` claims a `parent` too) and the
editor opens it as any rigged mesh, showing the whole result (`MeshDocument` resolves it on
load: `Source` is the complete mesh; a save writes only what the variant owns).

- **New variant**: the mesh editor's DETAILS (folded at first) of a rigged mesh that is not a
  variant has a "New variant" button: it writes `<name>_variant.mesh`
  beside the mesh (`_variant_2`, ... when taken; F2 in the workspace renames it) with the mesh's
  surface and weights as saved and `parent` naming it, and a `.meta` with its import settings
  (`[mesh]` yaw / height / origin, `[editor]` export and collection) but no workspace position;
  the project adds it (`Project.AddWrittenFile`) and it opens (`Workspace.BeginEditNextFrame`).
- The mesh editor's outliner shows a variant's parent (its row opens it: double click or the row's menu), DETAILS how
  many bodies it overrides; the workspace inspector's STATISTICS names the parent (*Variant of*).
- **Own parts**: View, selection, G / R / S, the operators, the knife, UV paint and weight paint
  work as on any mesh (weights name the parent's bones).
- **Own props** (docs/MeshFormat.md "Props", "A variant's own props"): a variant or a kit
  holds props of its own after its parent's. View ("Placing in View") and Animate (6) at the
  Bind Pose place them as a holder's (select, G / R, S for the uniform `scale`, the inspector's offset and Scale fields,
  Bind lists the parent's bones and sockets, X removes; one undo step each); PROPS' "+" adds one
  to this file. The parent's props are shown and refused (`prop gun is the parent's: it is placed
  by arms.mesh, edit it there`; the row's menu and the inspector open that file), and so is every
  other rest edit (the rig is the parent's). Under a clip the own props follow the pose. A save
  of prop edits rewrites the file's `props` block only (`MeshFile.WithPropsText`; parent,
  items, ragdoll and surface bytes kept); an own prop file changing on disk exports the variant
  again and re-resolves it in place (`Source.PropFiles` are its source dependencies).
- **Inherited, read-only**: the bones (shown; there are no rig edits).
- **Clips: adjusted for this variant, or its own** (docs/MeshFormat.md "A variant's own
  clips"; `MeshFile.Variant.cs`, `MeshEditor.Variant.cs`). The clips play in View and the
  outliner as the resolved mesh has them: the parent's, the variant's layers over them, its own.
  In Animate (6) every clip of the parent's is shown as a layer on it (`MeshFile.LoadClipForEditing`:
  the parent clip's keys and its edits are the base, `AnimSampler.BaseEdits`, with the parent
  document's unsaved edits through `MeshPose.BaseEditsFor`), so the timeline shows the
  variant's edits only. An edit of one (G / R confirmed, Alt+G / Alt+R, a paste, a retime, a
  delete, the inspector's fields) goes into the variant's layer: the first makes it, in that
  edit's undo step (`MeshDocument.AdjustClip`: the line `clip idle "figure_mage/idle.anim"
  over=idle` in `Source.OwnClips`), and the view says once, on two lines, `idle is now adjusted
  for figure_mage only` / `figure's own idle unchanged; Open parent for every figure`; undo past it takes the layer away. Edits may key the variant's own props'
  bones. C (Show edits) compares with and without the layer: off is the parent's clip as the
  parent has it. A clip's tooltip says whether it is the parent's, adjusted or the kit's own (the row
  carries no tag); an adjusted clip's row menu has **Remove adjustments** (an own clip's **Remove clip**):
  one undo step, the line goes at save and its unsaved edits with it, the parent's clip plays
  again, the layer's file is left on disk (the log says so; delete it by hand if unwanted). The
  loop button on a parent's clip, adjusted or not, sets the parent's flag (a layer loops as the
  clip under it; its file never gets a loop line); on a clip of its own, its own file's. A save
  writes the layer's file (`<variant name>/<clip>.anim` beside the variant: a new one is the
  parent clip's fps and the `edits` section, an existing one only its `edits` section changed)
  and of the `.mesh` only its `clips` block (`MeshFile.WithClipsText`: put in before `props`,
  `effects` or the surface, or after a kit's `items`; every other byte kept); never the
  parent's `.anim`. Takes and LIVE still refuse edits (`ClipEditsRefusal`). Renaming a clip has
  no command in the editor: rename it in the text (the `clip` line and the file). Making a
  standalone copy of a parent's clip has no command either: copy the `.anim` beside the
  variant and add its `clip` line without `over=`.
- **Ragdoll (7)**: the parent's bodies with the variant's overrides. Editing a body (a handle,
  S, a field, the total mass) makes an override for its bone (`MeshDocument.SetRagdoll` keeps
  the changed bodies as overrides); overrides are drawn green and listed "(override)", inherited
  bodies "(inherited)"; the selected body says which, and an overridden one has "Revert to parent"
  (one undo step; `meshragdoll revert [bone]`). Adding, deleting, Auto-generate and Copy from are
  refused (the parent's to do). Undo is exact; a save of only ragdoll changes rewrites only the
  variant's `ragdoll` block (its overrides; gone with the last one).
- **Body** (`MeshBodyPreview.cs`, `MeshEditor.Body.cs`): a variant that is not a kit can
  draw its parent's surface under its own, so an item (a tunic alone on the bones) is seen on
  the body it is worn on. Three states, named in DETAILS: **off** (the default), **full** (the
  parent's whole surface) and **worn** (the parent's surface without the faces hidden under this
  variant, by the kit's rule and default margin, `MeshFile.HiddenUnder`: exactly the skin a kit
  of this one item draws, so skin that shows through the cloth in a pose is skin the game would
  show). The outliner's parent row (`figure  parent  worn  <eye>`) has the **eye**, where
  props and effects have theirs: closed is off (the row dim, no link), open draws the body; while
  it is drawn the link beside Open reads `worn` or `full` and a click takes the other. Shown
  again, the body comes back as it was before it was hidden (for the editor session,
  `MeshDocument.BodyShown`; worn when it never was shown). A kit's parent row has no eye
  (its surface is the body already). Saved in the variant's `.mesh.meta` as
  `[editor] show_parent = off|full|worn` (the key is left out when off; an item whose meta says
  `worn` opens that way); no undo step, the `.mesh` is not modified.
  - Drawn in every mode, at rest and posed: skinned on the parent's own weights by the pose the
    variant's surface is in (the clip played or scrubbed, Animate's edits, Ragdoll's play, the
    live pose of a weight-paint stroke), joints matched by name.
  - A backdrop: never selected, picked, edited, painted or framed, not in the statistics, not
    saved, no part of undo, not in the camera inset or the thumbnail. It is drawn with depth, so
    skin in front of the cloth is seen in front. Solid shading gives it a warmer, darker grey
    than the variant's surface (`MeshBodyPreview.BodyColor`), Material its palette colours,
    Wireframe its edges; weight paint always the plain grey, so the heat map stands out.
  - It makes no import of its own: the vertices are the parent document's import (the one its
    export and thumbnail use, `MeshSourceImport`; read here only when the project has no such
    document), and **worn** is that same buffer with the hidden faces' triangles left out of
    the index list (`MeshSourceImport.TriangleFaces`). The hidden set is worked out when the
    view next draws after the variant's vertices or faces changed (not per frame, not for a
    weight change): the first time on the editor's thread (the figure under a 562-face tunic:
    19 ms in a Debug build), later ones on a worker with the previous set drawn meanwhile.
  - Cost: nothing when off. Otherwise one draw; a new pose skins the parent's exported vertices
    on the CPU and uploads them once (the figure's 10,073: 1.3 ms in a Debug build, 0.1 ms of it
    the upload, measured over a played clip with `meshvariant info`; the first two poses of an
    editor run took 40 ms each, all of it in the skinning loop), an unchanged pose costs the
    draw alone (a pose evaluated again with every joint where it was, as when a weight stroke
    ends, skins nothing).
- **The parent changing** on disk (a converter run, or a save of it in this editor) re-exports the
  variant (the parent .mesh and its .anim files are the variant's `SourceDependencies`, its
  `SourceWriteTimeUtc` the newest of them; `Project.UpdateExports` queues it), and an open variant
  takes the new rig, clips and ragdoll in place (`Document.OnSourceDependencyChanged`; its unsaved
  surface edits and overrides kept, undo steps rebased on the new parent). A parent's clip file
  changing re-bakes the open variant's preview as the parent's own does.
- **The parent edited and not saved** (opened nested with `meshvariant parent`, edited, closed;
  or open in another tab): the open variant is resolved again on the parent's document as it is
  (`MeshDocument.TakeOpenSources`, asked as the editor resumes and each frame, a reference
  compare unless something changed; logged `figure_helmet: figure.mesh as edited (unsaved) taken
  in`): its rig, ragdoll and props, the Body preview (off/full/worn, from the parent's edited
  surface), and the parent's unsaved clip edits and loop flags in Animate. Only shown: the
  variant's document is not modified, its undo steps rebase on what is shown, and its export
  still reads the parent's file (`MeshFile.Resolve(LoadShared(path))`), so nothing unsaved
  reaches `artifacts/assets/`. Saved, the parent is the file again. A parent edit the variant no longer
  fits (a bone it is weighted on gone) is reported once and what was shown is kept.

Script verb (the handlers the buttons run; `meshragdoll revert` and `expect override|inherited
<bone>` are Ragdoll mode's):

```
meshvariant new [name]       a variant of the open rigged mesh (default <name>_variant), then it opens
meshvariant parent           open the parent, nested (a double click on the outliner's parent row, Animate's "Open parent"; in a kit's context from a kit, else in isolation; the breadcrumb back)
meshvariant info                 (with the Body view: what is drawn, the hidden faces, the poses skinned and their ms: mean, slowest, last and its upload)
meshvariant body off|full|worn   the Body view (the outliner parent row's eye and worn / full link)
meshvariant clips                the clips as shown, tagged (`idle (adjusted), walk (parent), cast (own)`)
meshvariant clip adjust <name>   the variant's layer over the parent's clip, no edit yet (what a first edit does)
meshvariant clip remove <name>   Remove adjustments (an adjusted clip), Remove clip (one of its own)
meshvariant expect clip <name> parent|adjusted|own
meshvariant expect variant|notvariant | parent <name> | open <name> | overrides <n> | body off|full|worn
meshvariant expect resolved edited|file   resolved on the parent's document as edited (unsaved) or on its file
```

`meshvariant expect body <state>` checks the state chosen and that it is what the view drew last.

### Mesh kits: a body and what it wears

A kit (`MeshFile.Kit.cs`; the format in docs/MeshFormat.md "Kits") is a variant with an
`items` node instead of a surface: `MeshFile.Resolve` reads the parent and each item and
composes one surface from them (`Compose`: the parent's without the faces hidden under the items,
`SurfaceCover.HiddenFaces`, then each item's with its indices offset), and the importer exports
that as one `SkinnedMesh`. The resolved mesh's `Kit` (`MeshKit`) says what went where:
`HiddenParentFaces`, `ParentVertices`, `ParentFaces`, `ItemFirstVertex`, `ItemFirstFace`,
`ItemFaceCounts`. The last 32 compositions are kept by their inputs (the parent's and the items'
lists, never changed in place), so resolving the same kit again (the document, its import, a
thumbnail) doesn't cast the rays again.

The editor's own composition (`MeshFile.KeepCovered`, set by the mesh document on what it shows)
keeps the body's hidden faces, in their places, so hiding an item never leaves holes in the body:
for each, `MeshKit.CoveredBy` are the items that alone hide it (the kit's rule asked item by item,
about those faces only) and `TouchedBy` the items its rays meet; `MeshKitPart.Omits` leaves it out
while an item of `CoveredBy` is shown, or every item of `TouchedBy` is (hidden only by several
together, the waist between trousers and shirt), so with every item shown the kit draws exactly as
the import composes it. Left out, a face is out of the smooth normals too (`MeshEditSurface`), so
the body around it shades as the import's. `CoveredFaces` lists them; `meshkit expect faces|vertices|triangles` still count
the import's surface, `meshkit expect revealed <n>` the kept faces drawn now. The import, the
export and the tools compose without them, as ever. Up to 64 items (more: left out as the import
does).

- **A kit opens** as a variant does, showing the composed result: the parent's bones, the clips
  played in View and the outliner, the pose preview, Ragdoll mode with its overrides (the
  kit's own `ragdoll` block), its clips (adjusted, or its own, as a variant's: Mesh variants,
  "Clips"; Animate works on a kit with every item and prop shown), and its props: the parent's
  and its own, placed at the Bind Pose as a variant's (Mesh variants, "Own props"). Placing a prop on a kit from a script:

  ```
  open figure_scout
  meshprops add spear ../weapon/giant_spear/giant_spear.mesh bone=RightHand
  meshrest select prop spear
  meshrest move 0.05 axis y        (or: meshprops offset spear x y z rx ry rz, in the bind's frame)
  meshrest rotate 90 axis x        (the engine's axes, Y up, as every transform's)
  meshprops scale spear 0.9        (or meshrest scale 0.9: times the current scale)
  meshprops clip spear sway        (one of the spear's own clips, looping while held; none: off)
  meshprops expect own spear
  save
  ```
- **Its body is edited in it** (Blender's Tab between object and edit mode;
  `MeshEditor.KitBody.cs`, the rules `MeshKitPart.EditTarget` / `FromBodyEdit`). The kit has no
  surface of its own; the edit modes (1 / 2 / 3, with every operator, the knife and G / R / S),
  UV paint (4) and weight paint (5) asked of it (keys, the toolbar's buttons, `meshselect mode
  vertex|edge|face`, `meshpaint mode on`, `meshweight mode on`) edit the body in the kit: the
  body's document opens nested in the kit's `parent` context *seamlessly*
  (`NestedContext.Seamless`, `SkinnedMeshDocument.OpenParent` on a kit): no crumb of its own
  (the kit's crumb reads as the current one; the kit opened alone shows no strip), always drawn
  in the kit (the items, props and effects around it, posed as the body is, whatever the context
  eye says), its outliner starting with the kit's parts (KIT: the body tagged `editing`, the
  others with their eyes), then the body's own sections; the inspector, undo and Ctrl+S are the
  body's: the save writes the body's file (`giant.mesh`) and every kit that wears it composes it
  again. With an item or a prop the active part, 1 to 5 open that part instead, nested as Tab
  opens it (with its crumb), in the mode asked (Blender's "edit the active object"). Tab with the
  body selected, the View key from the kit's View (when it goes back to a surface mode) and a
  double click on the body's row edit the body in its last mode. Leaving: View (its key, its
  button, `meshselect mode view`) and Tab go back to the kit in View, the body still selected;
  6 and 7 go back to the kit in Animate / Ragdoll (the kit's clip layers and ragdoll
  overrides); 1 to 5 stay on the body. The kit itself stays in View meanwhile and is never in a
  surface mode (one it would be in, a file that became a kit while open, is put back in View,
  `HoldKitMode`). The kit document's setters refuse a surface change (`MeshDocument
  .RefuseKitEdit`), and `MeshFile.Write` writes a kit's own nodes only, so no path writes
  geometry into a kit. Script: `meshkit expect editing body|none|<part>`, `state` meshKit's
  `editing` and `bodyEdit`, `nested expect seamless on|off`, `nested expect crumbs <n>`.
- **The outliner** lists the parent and then the items (`MeshOutlinerKind.Item`), each
  opened (the item's document, `SkinnedMeshDocument.OpenItem`) by a double click on its row, its
  menu's Open (right click) or, selected, Tab; no Open word on the rows (a click selects); the inspector's KIT section
  names the body, the items and how many of the body's faces are hidden; DETAILS has the same
  counts.
- **Its parts in object mode** (Blender's; `MeshEditor.KitParts.cs`, the model `MeshKitParts.cs`).
  A kit's parts are its body, its items, its props (the top ones: a prop nested in a prop goes
  with its holder) and its effects.
  - *Hide:* every part has an eye (MESH: the parent row, the body, and each item; PROPS and
    EFFECTS as before). H hides the selected parts, Shift+H the others, Alt+H shows every part.
    A hidden part is not drawn (its faces left out of the composed surface, `MeshEditSurface.
    SetOmitted`; a prop or effect as its eye) and not picked; the body's faces under it show
    when no shown item hides them (the editor's composition, above): no holes. One hide set per kit
    (`MeshKitHidden`, by the kit's name), shared by the kit's editor and every editor nested in
    it. It is view state: no undo step, nothing modified, never in the `.mesh`, its `.meta` or the
    export; kept per user across restarts in `.noz/project.cfg` (group `mesh_kit_hidden`, a line
    per kit with something hidden: `giant_guard = item:giant_scarf body`), written when it changes.
    A mesh that only holds props keeps their eyes in the same group (`arms = prop:shotgun
    prop:rifle/suppressor`; a nested prop's own eye by its full name, in a kit too), and the
    workspace preview of either leaves its hidden props out (Asset grid thumbnails, above).
    Not the `.meta` beside `[editor] show_parent`: that is the item's own body view, shared by
    whoever opens it; which of a kit's parts are out of the way is one person's working state.
  - *Select:* in View a click on a part selects it (Shift: adds it, or takes the active one out;
    a click on nothing or Alt+A clears; A selects every part shown). Selected parts get
    Blender's object outline (`View3D.Outline.cs`, the engine's `OutlineBuffer3D`): orange
    around each, light orange around the active one, 2 px times the display scale, whatever the
    part's colour, over the background and over what it lies on, and where a part in front
    hides it the outline follows what is seen of it; a light tint over them; their outliner
    rows are chosen. How it is drawn: before the view draws anything this frame (this frame's
    camera, pose and props), the workspace scene's pass is suspended (`Graphics.SuspendPass`),
    every part shown is drawn into a mask (an R32UInt target the view's size with its own
    depth, `select_face3d`: 0 the parts not selected, 1 selected, 2 active) and the scene's pass
    resumed as it was (`Graphics.ResumeSuspendedPass`: target, MSAA, depth and state kept; a
    pass suspended before its first draw still gets its clear); with the face tints,
    `outline3d` (a full-screen triangle reading the mask with `NOZ_TEXTURE2D_UINT`) draws a band
    of pixels near a higher mark. In View only. The rows select the same way (a prop row in
    View too; in Animate a prop row places the prop as before). Hidden parts leave the selection. The
    selection is kept with the editor's memory of the document for the session.
  - *Tab:* with a part selected, Tab opens the active one nested in the kit's context (as its
    Open: an item, a prop; the body is edited in the kit, seamlessly, above). Tab there closes back to the kit with the part still
    selected and the outliner where it was (a row's double click or menu Open leaves the part selected too), and
    Tab again goes back in, in the mode that editor was left in (the editor's memory of each
    document for the session: weight paint 5, UV paint 4, a select mode), so Tab flips between
    the kit and the part until the selection is cleared. With nothing selected Tab leaves the kit
    as it leaves every editor (nested: back to the opener; the root: to the workspace, the only
    key out of an editor, so it is kept).
  - *In context:* the item, body or prop opened from the kit lists the kit's parts in its
    outliner's MESH section (its body, items and props; the part being edited the chosen row), every other one
    with its eye; in that editor's View a row's click selects a kit part (Shift adds) and H / Shift+H / Alt+H, A / Alt+A
    hide, show and select the kit's parts as whole meshes, as they do faces (never the part being edited), on the same hide set: the pauldron hidden while painting the wrist band is
    hidden in the kit when Tab goes back. The kit around it leaves the hidden parts out; a hidden
    body is not drawn under the item either (whether the item's row says worn or full; the item's
    own parent row still switches its own body). The breadcrumb's context eye still hides the
    whole kit around an item or a prop (never around the body edited in it).
- **An item or the parent changing** on disk (a save in this editor, a tool's run) exports the
  kit again: they are its `SourceDependencies`, and an open kit composes again in place
  (`OnSourceDependencyChanged`, logged: `figure_tunic: item tunic.mesh changed; the kit composed
  again`). An item with `[editor] export = false` does this too: `Project.UpdateExports` queues
  a changed file's dependents whether or not the file itself is exported. (Such a document's
  own save used to leave it deaf to later writes by other programs, `SilentExport` never ended:
  `Project.QueueExport` ends it now. Its own import, which no export renews, is renewed by the
  save itself (`Document.OnSaved`, `MeshDocument.OnSaved`: one worker import, without reading
  the document again), so its thumbnail, statistics and the props other editors draw follow the
  save; it used to keep the import from before the edit until the editor restarted.)
- **An item or the body edited and not saved** (opened from the outliner, edited, closed; the
  bug was the kit showing the item as it was until the kit was opened again): the open kit is
  composed again from the item's or the body's document as it is (`TakeOpenSources`, as the
  editor resumes and each frame; `Compose` takes a lookup of the edited items, `ResolveWith` /
  `Rebase` pass it; logged `figure_scout: figure_helmet.mesh as edited (unsaved) taken in,
  the kit composed again (7,677 vertices)`). The kit's document is not modified by it and keeps
  its undo; the kit's export reads its items from their files, so the unsaved edit is never
  composed into `artifacts/assets/`. An item edit that no longer fits the body (weighted on a bone it
  lacks) is reported once and the kit keeps what it showed. `meshkit info` says for each item
  `as edited (unsaved)` or `its file` and its bounds.
- **An item or the body edited in the kit's context** (`MeshEditor.KitContext.cs`; the mantle
  opened from the mage is edited with the mage around it): the kit gives an `item` context
  naming one of its items, and a `parent` context naming its body, an identity frame (the same
  model space), so the item's editor is drawn in context with the kit as its backdrop. The kit
  follows the nested editor's pose (`MeshPose.Follow`: its joints as it shows them this frame,
  its clip and frame, rest, the Bind Pose, Ragdoll's Play, by joint name; the kit's own prop
  bones on their holders with their own clips) and keeps its own clip, frame and playback for
  when it resumes. It draws its composed surface without the edited item (`MeshEditSurface.
  SetOmitted`) and with the body unless the kit hides it (its eye in the kit's parts, the
  nested outliner's body row): the body is drawn once, the kit's, without the faces hidden
  under every item it wears (the item as edited included), whatever the item's own parent row
  says (its off is for the item alone, out of the kit); an item whose row says full draws its
  own full body instead; the body opened from the kit
  draws itself and the kit adds its items. Then its props and effects. In weight paint the
  composed surface is the plain body grey. The context is only drawn: nothing in it is picked,
  selected, painted or snapped to; the weight brush's occluder stays the item's own body
  (prepared, not drawn, when the kit draws it), so the other items never stop the brush. The
  breadcrumb's context eye hides it (the item alone, with its own body if its row shows one).
  The kit takes the item's unsaved edits as it is drawn (`TakeOpenSources(coverMayLag: true)`):
  a weight edit reuses the faces hidden from the composition kept (`CompositionKey.SameCover`,
  ~10 ms instead of the cover's ~160 ms, Debug); an edit that moves or changes faces is composed
  at once with the faces the last composition hid while a worker finds the right ones
  (`MeshKit.PendingCover`, never kept in the cache), and the next take after it lands has them
  (the item preview's worn body does the same). The import and the export never lag.
- **Warnings** of a kit's import name the file the thing is written in, the parent's or an
  item's, never the kit: a face (`tunic.mesh(1272,5): face is not planar`), a sharp edge that is
  no edge of a face (by the item's own numbers), and what is wrong with weights, said once for
  each file at the first such vertex's line (`tunic.mesh(412,0): 3 vertices have no weights`;
  `MeshFile.VertexFile`, the composed `VertexLines`; a mesh that is not a kit says these for
  its own file without a line, as before). The inspector and the outliner's warnings row show
  the file's name beside the line (`tunic.mesh line 1272`, `MeshDiagnostic.Where`).

Script verb:

```
meshkit info                       the items (vertices, faces, triangles, where they start), the composed counts, the body's kept and hidden faces, the margin, its props (own: bind, offset, scale; then the inherited ones and whose)
meshkit open <item name|index>     open an item's document, nested in the kit's context (a double click on its outliner row; the breadcrumb back)
meshkit context                    (from the item or body nested in a kit) what the kit drew around it last frame: triangles, the item left out, whose body, posed or at rest, props
meshkit expect context drawn|notdrawn|posed|rest | body kit|item|none | omits <item>|none | props <n> | triangles <n>
meshkit expect kit|notkit
meshkit expect items <n> | hidden <n> | faces <n> | vertices <n> | triangles <n>    (hidden: the body's faces left out; the others: the composed surface)
meshkit expect item <name|index> edited|file | center <x> <y> <z> [tolerance=0.001]   (shown from its document's unsaved edits or its file; its bounds' centre in the kit)
meshkit parts                      the kit's parts, the selection (the active one starred) and the hidden ones
meshkit select <part>|none [add]   as a click on it (add: Shift+click); selectall as A
meshkit hide|show <part> | hideselected | showall    the hide set (from the kit or an editor nested in it)
meshkit tab                        as Tab (`key tab` presses the real key)
meshkit hover row|eye <part>       the mouse onto its outliner row or eye (the kit's, or the MESH rows nested), then `click`
meshkit hover part <part>          the mouse onto a pixel of the view where the part is drawn and a click picks it, then `click`
meshkit expect selected <part>|none [active] | hidden|shown <part> | hiddencount <n>
```

A part is `body`, `item:<name>`, `prop:<name>`, `effect:<name>`, or a bare item, prop or effect
name. `state` has `meshKit` (the kit, the selection, the active part, the hidden ones, the part
being edited when nested, the last pick).

### Mesh effects

A mesh's `effects` (docs/MeshFormat.md "Effects"; `MeshFile.Effects.cs`: parse, write,
bindings; `MeshEffectEdit.cs`: the edits; `MeshEditor.Effects.cs`: the editor) are `.vfx3d`
effects bound to a socket, a bone or the model. The importer exports them as `Mesh.Effects` /
`SkinnedMesh.Effects` (an `EFCT` chunk, only when there are some), a holder its props' as
`<prop>/<effect>`, a variant or a kit its parent's then its own; a level's placed meshes give
`Level3D.Effects`. The export reads an effect's file name, not its content, so a `.vfx3d` edit
re-exports no mesh.

- **Preview:** every effect plays in the viewport at its bind (the editor's own particle world,
  a one-shot again after it ends), following the pose shown (a clip, the Bind Pose, Ragdoll's
  Play, a running G / R, a held prop's own clip). A hidden prop hides its effects. A changed
  `.vfx3d` (or an open Vfx3D document's edit) plays the new version.
- **Hiding is at once:** an effect the preview stops showing is gone the same frame, its
  particles and trails too, never left to die off: its eye off, the eye of a prop that carries it
  (any prop up its chain), left out of the backdrop because a nested editor shows it (the prop
  or the effect opened nested), removed from the mesh, made manual or auto
  (`MeshEffectPlayer3D.EndFrame(kill: true)`). Shown again, it starts fresh. What ends as
  playback still plays out: a one-shot finishing, the inspector's Stop of a manual effect.
- **Outliner:** EFFECTS, a row an effect, the parent's tagged `inherited`, a prop's tagged `prop`,
  an eye each (not saved). "+" picks a `.vfx3d` from the asset browser: a new effect on the
  selected socket, else the selected bone, else in model space, named after the file (`smoke`,
  `smoke_2`). A row's right-click menu: Remove (its own), Open (the `.vfx3d`, nested on its bind:
  it plays there, on the pose, the holder's copy left out; docs/NestedEditors.md), Open the
  file that holds it (nested too; a crumb back when it is in the chain).
- **Inspector:** EFFECT, the selected one: its asset and Open, Auto, the bind (a menu of
  sockets, bones and model), offset, rotation, scale, Remove. A parent's or a prop's effect is
  read-only.
- **Manual effects** (`auto=#false`: Auto off, tagged `manual`) don't play by themselves; the
  inspector's Play fires one once at its bind, following the pose (a looping one plays until
  Stop, the same button).
- **G / R / S** in View, with its origin shown as a triad where the pose draws it (its row's
  click goes there: "Placing in View"), and at the Bind Pose (`meshrest select effect <name>`)
  move it on its bind, turn it, scale it, as a prop; Alt+G / Alt+R put its offset position /
  rotation back to `0 0 0`; Ctrl+Z undoes each.
- **Save** rewrites the `effects` block alone (`MeshFile.WithEffectsText`).

Script verb (the path relative to the `.mesh`; `-` for the name takes the file's):

```
mesheffects list                                 every effect: name, path, bind, own|inherited|prop, offset, scale, hidden, playing, its live particles; the selection, the preview's counts (kept, playing, started, killed, particles, trails)
mesheffects add <name>|- <path> [bone=<b>|socket=<s>]
mesheffects remove <name>
mesheffects bind <name> bone=<b>|socket=<s>|model
mesheffects offset <name> x y z [rx ry rz]       in the bind's frame, degrees
mesheffects scale <name> <s>
mesheffects select <name>|none | hide <name> 0|1 | browse (opens "+"'s asset browser)
mesheffects auto <name> on|off                   off: manual (`auto=#false`), never plays by itself
mesheffects play <name>                          a manual one once at its bind (a looping one: again stops it)
mesheffects open <name>                          its .vfx3d nested on its bind (`nested` lists the chain, `nested close` goes back)
mesheffects expect effect <name> bound <bone|socket|model> [offset x y z [rx ry rz] [tol]] [scale s] [auto on|off]
mesheffects expect count <n> | none <name> | own|inherited|prop <name> | playing|stopped <name>   (a manual one: only after play)
mesheffects expect particles <name>|all <n>|some  an effect's live particles; all: the preview's particles and trails (0 the frame after a hide)
mesheffects backdrop list | backdrop expect ...   the same of the mesh editor under a nested one, as its backdrop plays them
meshrest select effect <name>; meshrest move|rotate|scale ...; meshrest expect selected effect <name>
```

Adding the mage staff's wisp from a script:
`open mage_staff`, `mesheffects add wisp ../vfx/mage_staff_wisp.vfx3d socket=effect`, `save`.

## Levels (`.level`)

A `.level` file (KDL text, `docs/LevelFormat.md`) places static `.mesh` pieces (`mesh`; one
piece a file, read by `ScenePieceLibrary.FromMesh`, its parts' roles saying what draws, collides
and stops shots: docs/MeshFormat.md "Parts"), entity assets (`entity`), collision boxes
(`clip`), point lights, markers and the environment (`LevelEnvironmentKeys`) by name.
`LevelDocument` imports it as a `Level3D` asset (`artifacts/assets/level/<name>`; format and runtime:
`Level3D` in the graphics3d runtime) in the background (`BackgroundImport`): `LevelAssembly`
places every piece's nodes with its instance's matrix, named `<part>@<instance>`, and
`LevelBuilder.BuildCollectionRules` builds the asset. Every marker becomes a `LevelMarker` (name,
type, position, rotation, half extents, yaw, its `props` as `key=value` lines); the game decides
what marker names mean.

A palette piece is coloured at import: the palette's texel at each corner's UV becomes the vertex
colour, so a kit piece draws in a level as it does as a mesh (a palette edit re-imports the
level). Emission is per vertex: a part's `emission=` is the strength (1 = unlit, more glows), the
hue stays the palette's (`glow_*` gradients).

### Collision, shots and roles

- A part with `role=collision` is collision only, never drawn; `role=both` draws and collides
  with the same triangles; a `clip` box in the `.level` is a closed box of collision. The kind
  (`solid`, `clip`, `playerclip`, `monsterclip`, `slideclip`) is the part's `kind` or the box's.
  `collide=#false` on a placement leaves its piece's collision out.
- Collision is merged into one part per kind (closed outward objects in one part, the rest in
  another), keeping a per-object piece table so welding and the nav bake still treat objects one
  by one. Closed pieces in one part may touch but should not overlap: a point inside two
  overlapping pieces can read as outside (`ContainsPoint` uses the nearest face).
- The collision is for movement (players, monsters, the navigation mesh). Shots stop on what is
  drawn: the import makes a **shot mesh** (Unity's non-convex MeshCollider, cooked at import) of
  every render node, welded at 0.1 mm, without degenerate, tiny (under 1 mm²) and repeated
  triangles (`LevelShotMesh`), saved in the asset (Level3D version 7). The game loads it as one
  compact collision mesh with one BVH. Two opt-outs:
  - `noshot`: a drawn part that doesn't stop shots (grass tufts, hanging cloth, debris), the part's
    `noshot=#true` or a placement's `props noshot=#true` for a whole piece. `noshadow` alone still
    stops them (the base's floor); grass that shots pass takes both.
  - `shot`: a `role=shot` part, never drawn and not collision, stands in for its mesh's drawn
    parts (a very heavy piece's simple shot shape; the drawn parts are then `noshot`).

Example: a game's `kit.level` places `assets/kit/kit/` pieces (`kit_floor_4`,
`kit_wall_4` with a `clip` part, `kit_stairs` (drawn steps, one wedge collides), `kit_platform`,
`kit_crate`), `clip` boxes (a pillar's, a `monsterclip`), kegs and braziers.

### Entities

An *entity asset* placed by an `entity` node is not baked into the level. An entity asset is a
mesh whose `.meta` has an `[entity]` section (see "Entity assets" below). Each becomes a
`LevelEntity` record (`LevelEntityRecord` at import): kind, asset name, position, full rotation,
scale, and the `.meta`'s boxes. Its properties are the `.meta`'s defaults overridden by the
node's `props`, as sorted `key=value` lines. Kinds are checked against `editor.cfg` `[entities] kinds` when it
lists any (an unknown kind warns). Zero, mirrored or non-uniform scale also warns; the game
uses the mean scale and yaw only. Entity collision is not in the level collision or the baked
navmesh.

### Navmesh baked at import

A level bakes its navigation mesh at import and saves it in the asset
(`Level3D.NavMeshData`); the game loads it instead of baking. Settings are data: the
`[navigation]` section of the level's `.meta`, over `editor.cfg`'s:

```ini
[navigation]
agent_radius = 0.45        ; NavBakeSettings, meters and degrees
agent_height = 1.9
agent_climb = 0.5
agent_max_slope = 44
agent_max_drop = 3.2
cell_size = 0.225
cell_height = 0.1
min_region_area = 1
bake_kinds = solid clip monsterclip     ; collision kinds laid in the bake
walkable_kinds = solid                  ; kinds whose tops are floor
area_markers = door                     ; markers whose boxes get an area each (none by default)
```

`LevelNavBake` builds the geometry from the level data (per collision piece, closed outward
pieces as solids), so a test can bake the same level at run time and compare. Each entity's
footprint (its boxes' world bounds grown by the agent radius) is a nav *area*
(`NavBakeGeometry.AddArea`): its floor gets polygons of its own (`NavPoly.AreaId` = entity index
+ 1). The game blocks them while the entity stands and frees them when it goes. Each marker named
by `area_markers` (`door`, `door_exit`, not `doorway`) has one too, numbered after the entities in
the markers' order (`LevelNavBake.MarkerArea`): a shut gate closes the floor under it and no more.
A changed `editor.cfg` exports every level again.

### Native level editor

`LevelEditor` (`Level/LevelEditor*.cs`) edits a `.level` as Blender's object mode
in the shared view, with an outliner and an inspector. Each placed piece draws its own render
mesh through its matrix (`LevelEditScene`: a piece's `.mesh` read once, its render nodes merged
into one mesh) in the view's shading; Material Preview with the Scene World toggle is lit by the
level's environment. Pieces still loading show a 1 m box. Clip boxes draw in the Collision view
colours (solid orange, clip blue, playerclip green, monsterclip magenta, slideclip yellow), markers as wire boxes or axes with a facing arrow, a
marker of a kind the project describes as that kind's shape and colour (below), lights as dots (their radius ring
when selected), entity boxes in collider green.

The selection is drawn with Blender's orange object outline, as a kit's parts are
(`LevelEditor.Outline.cs`; `View3D.Outline.cs`, the engine's `OutlineBuffer3D`): orange around each
selected placed mesh and entity, light orange around the active one, at a width in pixels whatever
their colour. It is depth-aware: before the view draws, every placed mesh shown goes into the
outline's mask, one draw each (`View3D.DrawOutlineMesh`, the `select_mesh3d` shader, as picking
draws them), the unselected only to hide the selected where they stand in front; with X-ray or in
Wireframe only the selected go in, so each is outlined whole through what is in front. Nothing is
drawn into the mask while no mesh is selected; with the whole base selected (A: 132 meshes) a
frame costs about 0.4 ms more. What has no mesh drawn keeps its lines in the selection's orange:
a piece still loading its bounds box, an entity without a mesh its boxes, clip boxes, markers and
lights (with its radius ring); an entity's collider boxes stay green, selected or not. Without the
outline's shaders a selected mesh gets its orange bounds box back.

Tab opens the active placed mesh or entity (`mesh <name> asset=<piece>`, `entity <name>
asset=<piece>`: a portal, a keg, a training target) nested at its placement, the room around it as
the backdrop (docs/NestedEditors.md; `LevelEditor.Nested.cs`, the model `LevelTab.cs`), as
Open in Context and a double click on its outliner row do; Tab there closes back with that object
still selected and the active one (opened by `level open` without being selected, it alone is
selected). With anything else active (a marker, a light, a clip box, a group) or nothing, Tab
leaves the level as before. Shift+Tab stays the snap toggle.

Picking is a GPU pass of object ids: each visible placed mesh as one id
(`View3D.DrawSelectMesh`, the `select_mesh3d` shader), the overlay lines and dots as theirs.
With X-ray objects are picked by their origins. A locked group's objects are not drawn into the
pass, so picking goes through them.

| Key | In the level editor's view |
|-----|----------------------------|
| click / Shift+click | Select the object under the cursor alone (and active) / add it, make a selected one active, deselect the active one; on nothing, deselect everything |
| drag | Box select; Shift adds, Ctrl subtracts |
| A / Alt+A / Ctrl+I | Select all / none / invert |
| H / Shift+H / Alt+H | Hide the selection / the rest / show everything (editor state: not saved, not undone) |
| G / R / S | Move / rotate / scale the selected objects (the shared modal transform, Median Point); snapping is on by default: Move to a 0.5 m grid anchored on the active object (its origin lands on the grid: T' = snap(anchor + T) - anchor), Rotate 90 degrees, Scale 0.1; Ctrl held frees it, the toolbar magnet (Shift+Tab) turns it off. Scale is uniform, or along one axis onto the object's nearest local axis (a clip's or marker's size, a light's radius); quarter turns are exact |
| Shift+A | The asset browser at the mouse: kit pieces (static `.mesh` files), entity assets, a clip box of each kind, the marker kinds the project describes (first in the list), a marker, a light; the pick lands on the placed meshes under the mouse (else on y = 0), snapped across (X and Z; Y kept on a floor), selected and active; one undo step |
| Shift+D (Ctrl+D) | Duplicate into a move: copies after their sources with free names; one undo step with the move, and a cancelled move leaves them where the sources are |
| Ctrl+C / Ctrl+V / Ctrl+Shift+V | Copy the selection as `.level` text (the system clipboard) / paste with the copied active object at the snapped point under the mouse, the layout kept / paste in place; into the active object's group, renamed to free names |
| X / Delete | Delete the selection (a group with what it holds) |
| Ctrl+G | Group the selection (where its first object was) |
| Tab | Open the active placed mesh or entity nested in its placement (Tab there: back, still selected); nothing that opens active: leave the level, as before |
| F2 | Rename the active object in the outliner |
| Ctrl+S | Save the text; the background import rewrites `artifacts/assets/level/<name>`, a running game reloads it |

The outliner lists an Environment row (the inspector then edits the `environment` keys as text),
then the objects in file order, groups folded until opened or until the view selects something
in them (the row is scrolled into view). A click selects, Ctrl or Shift+click toggles, a double
click opens a placed mesh or entity in context (as Tab) and renames any other row, F2 renames, a drag moves rows before or after another or into a group, the eye hides
(not saved), a group's lock is saved (`locked=#true`). A row is its icon, its name, its eye and
its lock: no asset name or marker kind on it (its tooltip names them; a marker of no known kind is
named in red). The inspector edits the active object:
name, collide, position, yaw (rotation when tilted), scale, a clip's kind and size, a marker's
type and size, a light's colour, radius, intensity and flicker; properties, an entity's `.meta`
defaults dimmed and its overrides bright, each override with a revert. Every edit is one undo
step; selection changes are undo steps that don't mark the file modified.

**Marker kinds** (`LevelMarkerKinds.cs`, `LevelMarkerShapes.cs`, `LevelEditor.*`; the config's format:
docs/LevelFormat.md "Marker kinds"). What a project's `editor.cfg` `[markers]` describes the
editor offers by name in Shift+A and shows as what it is: its shape and colour in the view (faintly
through what stands in front of it, so one set against a wall is never lost in it; all of it picks), its
icon in the outliner (its kind the row's tooltip), its properties as drop-downs in the inspector, in place of a plain
marker's type, size and property rows (a property no line knows keeps its row). A kind with `ahead` is
turned square to the nearest solid thing as it is added, and so is a marker that had no facing and is
made into one; nothing turns one that has been turned. One whose value no line has says so there and is
drawn as a plain marker in red. Choosing a kind is one undo step, and copies, duplicates and the saved text are
a plain marker's. No `[markers]`: none of this.

**The picture camera** (`LevelEditor.Camera.cs`): the marker `camera_portal` is where the level's picture
is taken from (docs/LevelFormat.md "The picture camera"). It moves and turns as any marker and
draws the pyramid it sees. While it is selected the corner shows its square picture, as the view lights
the meshes, without sky or fog: the real one is the game's. Numpad 0 or the inspector's Look through puts
the view on it (again: back). Place here puts it at the view's eye, looking the same way, its field of
view kept, one undo step; a level without one has Add here (nothing selected). The lens is the mesh
editor's (`View3D.Lens.cs`), with a shape of its own: `View3DLens.Aspect`, 1 here.

Script verb (`--script`):

```
level list | info                              objects / counts, selection, active, modified, undo, picks
level effects [reload|expect ok|<playing>]    automatic effects, particles, drops and missing assets, also as a backdrop
level expect canonical|pieces                 exact source write-back or successful piece imports
level clearance around <name> [margin] [all|a,b] [expect-clear]     oriented prop bounds against render triangles
level clearance box <min xyz> <max xyz> [margin] [all|a,b] [expect-clear]    world box against the same surfaces
level support <world|placement> <all|a,b> <radius> <tolerance> [normal <nx ny nz>] <x y z> ... [expect-supported]
                                               up to 64 contacts in world or placement coordinates. The outward
                                               normal is always in world space (default 0 1 0). Surfaces must
                                               face within 60 degrees. Tolerance runs along the normal. A positive
                                               radius samples four corners of a square of that half-width, too.
level select <a,b,..>|all|none [add]
level add <item> <x> <y> <z> [yaw] [k=v ..]    an add browser item: a piece, entity:<asset>, clip:<kind>, marker, light,
                                               a marker kind's id (no yaw: turned to what is nearest, if it has `ahead`)
level move <name> <x> <y> <z> | rotate <name> <yaw>|<x y z> | remove <a,b,..> | duplicate <a,b,..>
level set <name> position|yaw|rotation|scale|size|color|radius|intensity|flicker|name|type|kind|collide <values>
level set <name> prop <key> <value>
level choose <name> <key> <value>              a described marker's property, as its drop-down sets it
level snap 0|1 | world 0|1 | hide <a,b,..> | reveal
level clickon <name> [shift]                   a click (the GPU pick) where the object shows; then level waitpick
level where <name>                             logs that window pixel
level expect node <name> position <x> <y> <z> [tolerance] | node <name> yaw <deg> | selected <n>
          | node <name> prop <key> <value>|none | node <name> marker <kind>|unknown|plain
          | active <name>|none | modified | unmodified | exists <name> | missing <name> | count <n>
level write <file>                             the text as Ctrl+S would write it
level bake [draft] | bake cancel|state|wait    the level's baked light, from the file as last saved (docs/BakedLight.md)
level expect bake current|stale|missing|baking
level camera look|place                        through the picture camera and back; put it where the view is
level camera expect <x> <y> <z> <pitch> <yaw> [tolerance]
level open <name>                              the placed mesh's .mesh nested in its placement, the room as its backdrop (Open in Context)
level tab                                      the Tab key: in the level, the active placed mesh or entity opens nested (else it leaves);
                                               in the editor nested over the level, that editor's Tab (back to the level)
level expect nested <name>|none                the placement nested over the level (from the level or the editor over it)
level expect outline <name> selected|active|none | outline count <n>
                                               the outline drawn last frame: an object's mark, how many objects are outlined
```

`state` has `level` (also under an editor nested over it): its objects, selection, active, hidden,
snap, `nested` (the placement open over it, or null) and `outline {drawn, selected, active, objects}`
(objects: the meshes drawn into the mask).

Left: the view keeps a piece's model for the editor's life, so a piece `.mesh` saved while the
level is open shows its old shape until the level is opened again; comments in the file are not
kept (as `LevelFile.Write`).

## Entity assets (mesh `.meta` `[entity]`)

A static `.mesh` becomes an entity asset with this text in its `.meta`
(`EntityMeta`):

```ini
[entity]
kind = keg                                   ; a word the game reads
box = -0.3 0 -0.3 0.3 0.75 0.3               ; min x y z, max x y z: model space, meters, Y up
box_lid = -0.25 0.7 -0.25 0.25 0.8 0.25      ; more boxes: box_<name>, in name order

[entity_properties]
fuse_ms = 600                                ; defaults; a placed `entity` node's `props` override
```

A box value may end in `bone=<joint>`, reserved for a skinned mesh's box that follows a joint
(characters' shot boxes, later). Boxes without it belong to the model.

The `.mesh` editor shows the boxes over the mesh only while the
inspector's **Edit bounds** toggle is on (`MeshEntityPanel`; an icon button like Unity's Edit
Collider, lit while on; off by default and again when another mesh is shown, so the boxes never
cover the mesh or take its clicks otherwise). The boxes are drawn in a collider green, apart from
the selection's orange. A white handle in the middle of each face drags that face along its axis.
The larger centre handle moves the box in the two axes that face the view most. The handles take
a press before mesh selection or the view; over one the cursor is Move (centre) or Scale along
the face's axis. A click that moves nothing is no edit. Values snap to 1 cm. The inspector's ENTITY section edits the kind,
each box's min and max (and bone), and the properties (an empty key drops the row). It also has
Add/Remove box, Add property, and Add/Remove entity (a new box fits the mesh's bounds). Edits are
undoable; Ctrl+S writes the `.meta`, keeping its other sections and their order. Script verb:
`entity edit [0|1]` (Edit bounds off or on; no argument logs it; `view3d info` reports `bounds
edit on|off`), `entity handles` (logs each handle's window position), `entity drag <box>
<center|minx|maxx|miny|maxy|minz|maxz> <dx> <dy> [frames]` (drags it with the mouse; both need
Edit bounds on), `entity print`.

## VFX3D authoring

`.vfx3d` files are text, written by hand or by agents in Unity's Particle System vocabulary;
**the format is documented in [docs/Vfx3D.md](../../docs/Vfx3D.md)**. Registration
adds **Vfx3D** to the New menu (a default emitter `emitter`: Unity's new Particle System),
written to `assets/vfx/` (`DocumentDef.Folder`).

- `Vfx/Vfx3DText.cs`: the syntax (KDL-like entries, values, properties, blocks), every token
  with its line and column.
- `Vfx/Vfx3DValues.cs`: curves (keys, tangents, multiplier; Unity's Hermite evaluation) and
  gradients as written, read and written back.
- `Vfx/Vfx3DVocabulary.cs`: the one table of settings (place, word, Unity label, kind,
  default, how it bakes) and modules; the reader, writer, baker, docs and a future inspector
  all go through it. Unity words not supported yet are listed there for clear errors.
- `Vfx/Vfx3DSource.cs`: the effect as data (`Parse` with all errors, `ToText`, `Bake` to the
  runtime tables).
- `Vfx/Vfx3DText.cs` also keeps every entry's offsets (start, end, block open and close), which
  `Vfx/Vfx3DTextEdit.cs` uses to change the text surgically: set or remove a setting, add or
  remove a module, emitter, burst, collision plane or sub-emitter line, rename, duplicate. An edit rewrites only
  the lines it is about; comments, blank lines, order, line endings and lines the editor can't
  read stay as they are (one-line blocks stay one line while they fit in 100 columns).
- `Vfx/Vfx3DFields.cs`: the inspector's value model: defaults from the vocabulary, Unity's
  curve modes (Constant, Curve, Random Between Two Constants/Curves) and color modes and what a
  value becomes in another, which settings Unity shows for the current choices, modules by
  category (Spawn, Motion, Size, Color, Rotation, Look), curve presets and key edits (Unity's
  tangent modes: Clamped Auto, Auto, Free Smooth, Flat, Broken with Free/Linear/Constant
  sides), gradient key edits (colour and alpha keys apart), `AddModule` (Unity's starting
  values: a rising size curve, a white gradient; Collision starts with one `plane { }`, the
  effect's ground) and `AddSubEmitter` (a one-shot burst).
- `Vfx/Vfx3DDocument.cs`: the text is the document's only state. `Edit(text)` is one undo step
  (`Undo.Record` keeps the text), `Apply(text)` changes it inside a step (a drag); `Parsed` is
  what the text says now, `Source` the last version without errors (the preview's). Save writes
  the text byte for byte (BOM kept). Import bakes the file on disk. `Typed(text, now)` takes the
  text pane's typing: a burst of typing (no pause of a second) is one undo step.
- `Vfx/Vfx3DEditor*.cs`: the editor, after Unity's Particle System inspector:
  - **Stack** (left, `Vfx3DEditor.Stack.cs`): the effect, each emitter (sub-emitters under their
    parent with Birth/Death) followed by Main and its modules in Unity's order, with category
    icons and a tick that turns a module off (`enabled #false`). Right-click an emitter: Add
    Module (by category), Rename, Duplicate, Remove; a module: Remove (Turn Off and Reset for
    Emission, Shape, Renderer). `+` in the header adds an emitter and opens its name; Delete
    removes the chosen row, F2 renames, Ctrl+D duplicates. Emitters open folded (`_open`, empty
    on open: the first emitter's row chosen, not its Main); a left click on an emitter's row
    (sub-emitters too) chooses it and opens or folds it (`Row`'s press then `toggleFold`; the
    arrow, tick and eye are their own widgets, so a click there doesn't press the row: the arrow
    folds once, the eye only hides; no fold on a right-click or on the row being renamed);
    choosing a row inside one opens it, `+` and Duplicate open theirs, folding moves the choice
    to the emitter's row. The eye at an
    emitter row's right end (`_hidden`, by name) hides its particles and trails in the preview:
    `ApplyHiddenEmitters` maps the names onto the playing effect's emitter indices after every
    `Restart` (edits rebuild and replay it) and every toggle, `VfxWorld3D.SetHiddenEmitters`
    leaves those runs out of `Draw` and the simulation runs as ever. Neither is in the text, an
    edit or an undo step; a rename carries both (`RenamedEmitter`, stack or inspector), a removal
    drops them. The stack lives in the workspace's one outliner, whose width is the same in
    every editor (`Workspace.OutlinerMinWidth`, 262, fits its longest row); a small window
    squeezes it (and the inspector) by the workspace's one rule (`Workspace.FitPanels`: the
    middle keeps 40%; `UI.FlexSplitter`'s `limit` caps a pane for the frame and keeps the
    dragged width), and a name that doesn't fit ends in an ellipsis (docs/Workspace.md
    "Side panels").
  - **Inspector** (`Vfx3DEditor.Inspector.cs`): a field per kind (numbers scrub, Unity's
    curve/color mode menu, HDR color, gradient, enum menu with Unity's labels, toggle, vector);
    a setting at its default is dim and has no line in the file, editing writes the line, the
    reset arrow removes it; a label too long for a narrow inspector ends in an ellipsis. Bursts,
    collision planes (type planes only: Position, Rotation) and sub-emitter lines are rows of
    their own. An HDR colour of an additive emitter (or trail) opens the picker with
    `ColorButtonStyle.ClipPreview`: above intensity 0 it shows the HDR swatch and the colour
    stopped at 1 a channel beside it, what the game's 8-bit scene will show. The file's
    errors (line and message) and lines it can't read show at the top, read-only; the text is
    never lost. Burst Count has Unity's Constant / Random Between Two Constants arrow. Texture
    and mesh fields open the asset browser (`AssetBrowser`: search, thumbnails) with the chosen
    texture's thumbnail beside the field. Field ids come from what a field edits
    (`Vfx3DFields.FieldId(emitter, module, setting[, index, part])`, FNV-1a with 16 low bits
    for the field's parts), never from drawing order: a module ticked on, a burst removed or
    another row chosen can't hand a value being typed to another field.
  - **Curve and gradient editors** (`Vfx3DEditor.Graphs.cs`), opened from a field's thumbnail:
    drag keys (tangents kept), the chosen key's tangent handles, double-click adds one,
    right-click a curve key for Unity's key menu (Delete Key, the tangent modes, Left / Right /
    Both Tangents), right-click a gradient key removes it (one colour key stays); Time and Value
    (or Location and Color / Alpha) of the chosen key, the curve's multiplier, presets (which
    fill the graph's range, as Unity's: `Vfx3DFields.Preset(name, multiplier, lo, hi)`). A drag
    is one undo step.
  - **Text pane** (`Vfx3DEditor.Text.cs`, Ctrl+T): the file in the left half, numbered, error
    lines marked; typing re-reads it live and undoes with the inspector's edits. The view is
    framed in its half once the panels have their new widths (`Workspace.FrameRect(bounds,
    area)`; F and Home do the same while the pane is open). The editor's text budget is 16000
    glyphs a frame (the pane draws the whole file; 4096 left the inspector's labels undrawn).
  - **The view**: the mesh editor's view with the effect in it (the shared `View3D` over the
    whole middle, as the `.mesh` editor uses it: no square, scissor or backdrop of its own; the same
    background, `View3DGrid` (`View3DGridStyle.Default`, its extent widened for big effects),
    camera, controls, framing, toolbar and navigation gizmo; left drag orbits (and the scheme's drags: Alt + left orbits, right looks, middle pans; Blender's middle orbits), the
    gizmo and its keys, numpad views and orthographic, the wheel zooms, F or Home frames), isolated in the
    workspace. Its own `VfxWorld3D`, rebuilt on every edit and stepped back to the age it had;
    play/pause, restart, loop, speed (0.1x to 2x) and the text pane on its floating toolbar
    (under the view's half, or the whole middle column where it doesn't fit there); the grid,
    the stand menu and `View.SceneWorldToolbarItem` in the view's header (`View.ToolbarRight`,
    folding into its overflow menu when narrow); Playback Time (type or scrub: paused there);
    the counts of this play (particles, peak, collisions once there are some, and each kind of
    drop only when it isn't 0: `VfxWorld3D.ResetStats` on every restart). The stand
    (`Vfx3DPreviewScene.cs`): On the Floor (the grid; no floor mesh), On a Wall, At a Muzzle;
    the props draw in the view's shading (`View.DrawMaterial(renderMesh, count, first)` lit by
    the view's world, `DrawSolid`, Wireframe edges). Collision type world collides with the
    stand (`Vfx3DPreviewScene.Raycast`: the grid's plane y 0, and On a Wall the wall's face and
    top); soft particles fade against the props only (the scene's depth: there is no floor
    mesh). The particles draw under the view's world (`View.BindWorld`): Studio by default (as
    they are), the scene world with Scene World on: `View.World` is the environment of the level
    named by `editor.cfg` `[vfx3d] preview_level`, else `LevelEnvironment.Defaults` (sky, sun,
    ambient, fog and grade, as the game draws). The target is 8-bit as the game's scene
    (`SceneFormat` BGRA8: the editor's float workspace let additive alpha pile past 1).
  - **Script verbs** (`Vfx3DEditor.Script.cs`) for `--script` runs: `vfx new <name>`,
    `vfx choose <emitter> [main|<module>]`, `vfx graph <module|main> <setting>`, `vfx hoverfield
    <label> [n]`, `hovermode`, `hoverreset`, `hoverbutton`, `hoverkey`, `hovercolor`,
    `hoveralpha`, `hoverhandle`, `hovertrack`, `at <s>`, `restart`, `speed`, `pause`, `play`,
    `world [0|1]` (Scene World), `stand floor|wall|muzzle`, `grid`, `orbit`,
    `errors`, `text [0|1]`, `hoverline <n>`, `hide|show <emitter>` (the eye), `fold|unfold
    <emitter>`, `hovereye <emitter>`, `hoverfold <emitter>` (the foldout arrow), `hoverrow <emitter>` (its row's name: then `click`
    chooses and opens or folds it; `choose` and `fold|unfold` don't toggle), `expect hidden|visible|folded|open <emitter>`, `expect
    chosen <emitter>|- [main|<module>]`, `info` (the chosen row, each emitter's fold, eye,
    particles alive and drawn, the play's hidden mask); `hoverbutton` takes `addburst`, `addsub`,
    `addplane`, `addemitter`, `preset0..4`, `keytime`, `keyvalue`, `multiplier`, `location`, `alpha`,
    `color`, the playback toolbar's `play`, `restart`, `repeat`, `speed`, `texttoggle` and the
    view header's `grid`, `stand` and `world` (not drawn while folded into its overflow menu). In an
    orthographic view the particles are drawn for it (`VfxView3D.From` with the orthographic
    projection: billboards and trails face back along the view, Min / Max Particle Size share
    the view's height); soft particles invert the workspace-composed `View.ViewProjection`, the
    one the floor's depth was drawn with, so they fade alike in perspective and orthographic.

Editor UI fixes found authoring the samples, in the core editor and engine: a typed number
(`EditorUI.FloatInput`) starts an undoable change on its first keystroke (it used to be neither
undoable nor a modification); a colour button clears only its own hot state when its picker
closes; a popup menu's picking click is consumed; widget state carries its type, so an id drawn
as another kind of widget starts clean (`ElementTree.BeginWidgetInternal`). Found making
`frost_burst` and the texture library: a splitter holds its style's minimum between drags too
(`UI.FlexSplitter`), and the workspace keeps the viewport's middle in place when the panels
change width (the preview was framed against the old viewport and cut at its edge).

Found in the last round (soft particles, Collision, `sample_bomb_blast` made in the editor):
the outliner kept the Vfx3D editor's width in every other editor; inspector labels ran under
their values in a narrow inspector; additive HDR colours looked orange in the picker and
read pale yellow in the game (the clipped swatch).

Found in the round after: at 1280x720 the panels left the preview ~265 px (now the middle keeps
its share); a script went on after a failed step (a missed field let the next typing land in
the previous one: now the first failure ends it, exit code 1); the scene menu opened over the
preview. A press on a splitter bar now changes nothing until the mouse moves, so a click on a
squeezed pane's bar doesn't store the squeezed width.
