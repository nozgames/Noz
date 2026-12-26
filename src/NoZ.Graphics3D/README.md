# Optional 3D runtime

Reference `NoZ.Graphics3D.csproj` to opt in. It references only `NoZ.Engine`; the engine does not reference this project and knows nothing of it.

Types use the shared `NoZ` namespace but live in the optional `NoZ.Graphics3D` assembly. The extension provides:

- `Graphics3DModule.RegisterAssetTypes()` — call before loading mesh assets.
- `Camera3D` and `Ray3D` — perspective projection and screen picking using `System.Numerics` row-vector matrices, with reversed-Z depth in the 0–1 clip range (see Depth below).
- `Mesh`, `MeshVertex3D`, and `MeshPrimitive` — CPU/GPU mesh data and binary import/export. `MESH` v4 preserves source channel metadata for editor statistics; v1/v2/v3 remain readable with unknown channels. v3 adds a nonnegative emission strength scalar; v1/v2 load with emission off.
- `Graphics3D.Draw(mesh, model, camera.ViewProjectionMatrix)` — indexed submission using the caller's shader, textures, blend mode and layer, with a per-object inverse-transpose normal matrix. The two-matrix form keeps lighting in world space when objects rotate or scale. `Draw(mesh, viewProjection)` uses an identity model for previews or world-space geometry.
- `LineMesh3D` (`Lines3D.cs`, the `line3d` shader) — 3D line segments of a constant width in pixels, one `LineInstance3D` a segment (ends, a colour at each end, optional width; 40 bytes) in a resident instance buffer drawn on a shared corner quad (`Overlay3D.Quad`): built once (`LineMesh3D.Create(name, segments)`) and drawn every frame with no CPU work; the vertex stage projects both ends, cuts the segment at the near plane and widens it on screen (antialiased, alpha blended). A segment's colour or width is one instance to rewrite (`Update(index, ...)`, before its first draw of the frame): the drawing layer for an editor's selection. Colour: `new LineInstance3D(a, b, color)` fills both ends; `new LineInstance3D(a, b, colorA, colorB)` blends linearly from A's to B's along the segment in 3D (perspective interpolated; a cut at the near plane takes the colour where it cut: `OverlayLineCorner.end`), as Blender's edit-mesh edges in vertex select mode; each end RGBA8 unorm (`ColorA` / `ColorB`, `LineInstance3D.Pack`: clamped and rounded). The selection pass (`select_line3d`) ignores colour.
- `PointMesh3D` (`Points3D.cs`, the `point3d` shader) — 3D points as round antialiased dots of a constant diameter in pixels, one `PointInstance3D` (position, colour, optional size) per dot, otherwise as `LineMesh3D`. Mesh editors' vertices.
- Overlay depth (`Overlay3D.cs`, `overlay3d.hlsli` / `.metali`, used by both and by `Grid3D`): an `OverlayView3D` in the draw parameters (target size, eye, forward, pixels-to-world scale, depth offset, see-through). The shaders test depth without writing it; each overlay is pulled toward the eye by N pixels' worth of world at its depth (Blender's overlay offset: perspective moves a point `min(N·s, 0.5)` of the way to the eye, s = 2·tan(fov/2) / view height in pixels, so its depth shrinks by that share; orthographic steps it N·s along the view toward the eye), which puts an edge on a surface in front of it and keeps one behind the surface hidden, and is affine so a large quad interpolates it right. See-through puts the overlay on the near plane (passes every test: a wireframe's back edges). Default 4 px. `Fade` (`Depth.y`) takes a share of the overlays' alpha away: an editor's X-ray draws them twice, tested as usual and again only where the scene is in front of them (`Graphics.SetDepthMode(DepthMode.Behind)`) faded. A segment or dot with a negative size (`LineInstance3D.HiddenWidth`, `PointInstance3D.HiddenDiameter`) is clipped in the vertex stage: neither drawn nor picked (a mesh editor's hidden elements), its slot kept.
- `FaceMesh3D` (`Faces3D.cs`, the `face3d` shader) — overlay triangles whose corners carry a colour and an id (`FaceVertex3D`), 32-bit indices, static or dynamic (`Update(vertices, indices)`): alpha blended over the shaded surface with the overlays' depth test and offset (or see-through), a mesh editor's selected-face tint.
- Selection passes (`Select3D.cs`; shaders `select_face3d`, `select_line3d`, `select_point3d`, sharing the overlays' corner math in `overlay3d.hlsli` / `.metali`) — Blender's select buffer: what can be picked drawn again into an integer render texture (`TextureFormat.R32UInt`, with its own depth) as ids, and read back. `SelectBuffer3D.Begin(region, viewPixels, viewProjection, out regionViewProjection)` makes the target the region's size (a click's square, a box) and crops the projection to it; draw `FaceMesh3D.DrawSelect` first (writes depth, and ids or 0 per `SelectView3D.Select.y`), then `LineMesh3D` / `PointMesh3D.DrawSelect` (instance index plus the id base, at the overlay's widths and depth offset: what shows is what picks); `End` queues the read back (`Graphics.ReadRenderTextureAsync`: the whole texture copied after the frame, completed a frame or two later, failed if the frame isn't drawn); `TryTakeResult` gives `SelectIds3D` (`At`, `Nearest(point, radius, kinds)`, `Collect`). Ids (`SelectId3D`): a kind in the top 4 bits, an index in the rest, 0 none. Blending is off (an integer target): pixels are drawn or discarded. A pass is a render texture pass of its own, so it is begun outside any other (an editor: in `PreUpdate`, not inside the scene's draw).
- Selection outlines (`Outline3D.cs`; shader `outline3d`) — Blender's object outline: `OutlineBuffer3D.Begin(viewPixels)` opens a pass on an R32UInt mask the view's size with its own depth (cleared to 0); draw with `select_face3d` (`FaceMesh3D.DrawSelect`, id base 0, each corner's id its mark: `Outline3D.None` for what may hide the selection, `Selected`, `Active`) at the view's own projection; `End`; `Draw(shader, fullScreenTriangle, widthPixels, selected, active)` puts a band of the width (at most `Outline3D.MaxWidthPixels`) outside each marked region over the view, the active colour where it meets a selected one, its last pixel faded (`OutlineParams3D`). Nothing is read back. The mask must be drawn before the pass that reads it: from inside a render texture pass (an editor's view inside the workspace scene) step out with `Graphics.SuspendPass()` before the view has drawn and back with `Graphics.ResumeSuspendedPass(rt)` (the target's colour, MSAA samples and depth kept, the state, camera and projection as they were; a pass suspended before its first draw still gets its clear when its draws come). The editor's use: `View3D.Outline.cs`, a kit's selected parts; it refuses (one error, no outline) an `outline3d` asset whose bindings lack the mask (`Outline3D.HasMaskBinding`): a shader exported by an importer before `NOZ_TEXTURE2D_UINT` never gets its mask bound and reads whatever texture another draw left in that binding (a kit's outline drawn round the workspace's names). Shader assets are version 6 since, so every one exported before is exported again, and `Dxc.ParseBindings` refuses a `NOZ_<KIND>(name, n)` it does not know rather than leaving it out.
- `Shapes3D`'s emission: 0 lit, 1 the colour unlit, above 1 brighter and glowing, `Shapes3D.Flat` (-1) the colour unlit with no glow round it: the flat shapes of effects drawn in code. Such shapes are marked with `Shapes3D.Effect()`, aids to see among them with `Shapes3D.Aid()`, a body with `Shapes3D.Owner(number)`, for the film of a game's moments ([docs/Vfx3D.md](../../docs/Vfx3D.md#moments)).
- What each pixel is of (`Ids3D.cs`; shaders `id_mask3d`, `id_mask3d_skinned`, both twins): the frame's opaque draws again, each in the number it was given, a level's in its triangle's, once with everything and once with one range of numbers alone. For tools: nothing is recorded or allocated until it is asked for, and the shaders are left out of a shipping build.
- Hidden outlines (`HiddenOutline3D.cs`; shaders `hidden_mask3d`, `hidden_mask3d_skinned`, `hidden_outline3d`, `whole_tiles3d`, `whole_outline3d`, shared `hidden3d.hlsli`) — an outline of things the scene may hide, for finding what is behind a wall, in two styles (`HiddenOutlineStyle`): `Whole`, round the whole silhouette, through walls and in plain view alike, and `Hidden`, only where the scene is in front, nothing on a part in plain view. `SetSize(renderSize)` every frame (makes the mask target; true, and allocating, only when the size changed); `Begin(color, groundY)` … `End()` round a thing's `Shapes3D` draws records them (its opaque ones, as the shadow casters are; nothing is posed twice), and `Pause()` … `Resume()` leaves out what is drawn on it without being part of its shape (sparks, flames); after `Shapes3D.End`, `Draw(view, projection, eye, style, widthPixels, fill, order)` in the sort group of what can hide a thing, after it and before what may not (characters, the view model: they draw over the outlines). Two steps: the things alone into an R32UInt mask (id, and the distance the scene must be nearer than to hide that pixel), then a quad over each in the scene pass. `Whole`: no depth test (the shader has no `depth` flag); the band is outside the silhouette and a pixel inside it (the mask has one sample a pixel, the body several), and the thing's body, drawn later, covers the inside where it is seen; where two things overlap the nearer has the edge. So that a thing filling the screen doesn't have every pixel look for an edge, a pass between the two writes which things each 8 x 8 tile of the mask holds (`whole_tiles3d`, ids modulo 32) and a pixel with the thing in none of the tiles round it stops there. `Hidden`: the quad gives the mask's distance as its depth under `DepthMode.Behind`: no copy or resolve of the scene's depth, right for every MSAA sample; the band is inside the silhouette, where the thing's own depth is known. The band's far pixel is softened. `Hidden` only: what merely touches a thing doesn't hide it: `Margin` + `MarginPerMeter` (0.35 m + 0.01), and the ground given to `Begin` never hides feet sunk into it (`GroundSlack`). At most 64 things and 384 draws a frame (`Dropped`). With nothing recorded `Draw` does nothing; GPU section `hidden outline`.
- `Grid3D` (`Grid3D.cs`, the `grid3d` shader) — an editor's grid on a plane, Blender's overlay grid: one quad, lines worked out per pixel from the plane's coordinates (antialiased at a constant pixel width from their screen-space derivatives), levels of lines `spacing x subdivision^k` that fade in as they spread apart on screen with the one over the finest shown drawn stronger, the two axes in their colours, a fade toward the square's edge and where the plane is seen edge-on; depth-tested and pulled like the other overlays in any plane (`U`, `V`), so geometry in front hides it and a surface it lies on doesn't. All settings in `GridParams3D`.
- `SolidParams3D` (`SolidShading3D.cs`, the `solid3d` shader) — Blender's Solid viewport shading: one flat colour (light grey by default), no texture or environment, under studio lights placed from the camera's basis (`SolidParams3D.Studio(eye, forward, right, up, perspective)`: key from above the viewer's left, fill from the right, back light, hemisphere ambient along the view's up, a small highlight); `Draw(mesh, model, viewProjection)` with `solid3d` bound. Both sides of a face are lit as its front, a back face known by its triangle's winding (`SV_IsFrontFace`, a mirroring model allowed for), never by the interpolated normal, which leans away from the eye along a smooth low-poly silhouette. `Transparency.x` makes it see-through (alpha 1 - x; an editor's X-ray, drawn alpha blended with `DepthMode.ReadOnly`, then its depth alone with `Graphics.SetColorWrite(false)`).
- `FootGround` (`FootGround.cs`): the ground under a foot, a short ray down: the level's drawn surfaces that face up (`Build` once a level load, with the collision contents a foot stands on), its collision, or the higher of both. `Probe` is what a game's foot placement asks.
- `ArmTurns3D` (`ArmTurns3D.cs`): an arm's turn shared between the collar bone, the shoulder's cap, the upper arm, the elbow and the wrist, so that no joint's skin is wrung. Off until a game gives `ArmTurns` its numbers. `ArmTurnRig.Of` once a mesh; in the frame `Collar` for each arm when its hand is where it goes (`hold`: how much it stays there, which only the game knows), `Twist` last of all; `Apply` for a clip alone. The art tool turns the arms of a clip by the same (art.cfg `[turns]`).
- `DrawnFeet<TDoing>` (`DrawnFeet.cs`): how far the feet slide as drawn, in the world, and joints that jump between two frames, for any body with up to four feet. `Note` each body after its last joint moved (the two ends of each sole, `FootKind.Paw` for an animal's), `TryCommand` for `footslide on|off|only <entity>|draw 1`, then `Worst`, `Pops`, `Recent`, `Trace`. `TDoing` is the game's own word for what a body was doing. `DrawnFeet.Entities` before the first use; `DrawnFeet.MinMs`, `PawMinMs` and `WindowMs` are settings. Which ends of a sole are given matters: a runner's heel never comes down, so the ball of the foot and the toes' tip see a run's contacts, the heel and the toe joint a walk's roll.
- `GraphicsSwitches` (`GraphicsSwitches.cs`): what a settings page turns in the engine itself: shadows, MSAA, render scale, frame cap (`FrameCapMode`; Refresh follows the display the window is on). Their words for a settings file, `Apply` after a change, `Update` once a frame. Which is chosen, the presets and the saving are the game's.
- `PostProcess3D.RestoreSceneDepth()` — the opaque scene's depth beside the color a post-process pass has made, so that what is drawn next is tested against it (the authored effects do).

The host owns materials, render passes and scene/gameplay organization. Enable depth on the pass and in the mesh shader, and restore the 2D camera before submitting UI. Mesh vertices use positions/normals/tangents/UV0/colors at shader locations 0–4, emission strength at 14, and packed UV1/UV2 at 15. Locations 5–13 remain available for instance data. The importer supplies emission (a `.mesh` part's `emission=`; zero otherwise). Dispose mesh assets before graphics shutdown.

## Depth: reversed-Z

Depth is reversed-Z everywhere: a projection maps the near plane to 1 and the far plane to 0, the
driver clears depth to 0, and the nearer fragment passes (`Greater`, or `GreaterEqual` unless the
shader sets `DepthLess`). With the float depth buffer that keeps precision almost even over
distance (a standard 0.05..500 m projection has millimetre steps at 30–60 m; reversed, well under
0.1 mm), so distant coplanar-ish surfaces stop fighting. Make every projection you draw with
reversed: `Graphics3D.Perspective(fovY, aspect, near, far)` (`CreatePerspectiveFieldOfView`, then
reversed), or `Graphics3D.ReverseZ(projection)` for any 0..1 projection (orthographic included;
`Camera3D` applies it after its oblique clip plane). `Graphics3D.NearPlane(projection)` reads the
near distance back from either convention. Unprojecting: depth 1 is the near plane, 0 the far
one (`Camera3D.ScreenPointToRay`); the sky is at depth 0, so a depth of 0 means "nothing drawn"
(as every shader that reads it knows). The MSAA depth resolve keeps the nearest sample (the maximum). Shadow maps
are drawn reversed too (`Shadows3D` reverses each cascade's matrix for drawing only, and
`lighting3d.hlsli` reads `1 - depth` so its comparisons are unchanged).

## Pipelines before their first draw

A pipeline made at a draw stops that frame for as long as the graphics driver compiles, a tenth of a
second and more. So each module here declares the states it draws in at its `Init`
(`Graphics.PreparePipeline<TVertex[, TInstance]>(shader, blend, target, depthMode, colorWrite)`), and
the driver makes them on other threads while the game loads. Add a line there with every new shader,
blend, depth mode or target. One that is missing is still made, at its first draw, and shows as a
`pso` event.

## Scene MSAA

`GraphicsConfig.SceneSampleCount` (default 1; a 3D game wants 4 and the player's anti-aliasing
setting picks 1, 2, 4 or 8) sets the
main scene's samples, and `Graphics.SceneSampleCount` changes it live (applied at the next
frame; unsupported counts fall back to the nearest lower one). A flip-model swap chain can't be
multisampled, so the D3D12 driver draws the scene pass into its own MSAA color and depth targets
and resolves the color into the back buffer when the pass ends; render textures acquired for the
scene (`Graphics.Capture`, the `RenderScale` target) use the same count. Pipelines are kept per
sample count. Nothing in the 3D shaders is alpha-tested, so there is no alpha-to-coverage. The
Metal driver (macOS, `src/NoZ.Metal/README.md`) does the same: the scene is drawn into its
own multisampled targets and the color resolved into the window's drawable as the pass ends.

The scene depth is typeless (R32, a D32_FLOAT depth view) so it can also be read while the pass
is open: `Graphics.CopyPassDepth()` records a copy of the depth drawn so far into a single-sample
R32_FLOAT texture (the driver's `PassDepthCopyTexture`), sorted among the pass's draws like any
command. A multisampled scene copies through the same depth-resolve shader as the end of the pass
(the nearest sample, reversed-Z), a single-sample one with `CopyResource`; then the depth target
goes back to depth-write and the pass's targets, viewport and pipeline state are bound again. It
costs one full-screen resolve (or copy) and only happens on frames that ask for it. Decals3D uses
it; depth-only render textures can't be copied this way. On Metal the copy ends the render
encoder, resolves the depth into the copy (an empty pass with depth resolve filter Max, or a blit
when single-sampled) and opens a new encoder that loads the targets again.

## Decals

`Decals3D` (`Decals3D.cs`, shader `decal3d.hlsl`) draws projected ground marks that lie on the
surface under them: stair treads (and their risers, seen from below), slopes, deck edges and the
floor under a ledge, never a flat disc floating at one height. A decal is a box around a center
on the surface: a half extent in x/z, how far below and above the center surfaces receive it
(set from the gameplay reach: a mark shouldn't paint a floor the effect can't hit), a yaw, a
pattern. The pixel stage reads the copied depth, rebuilds each pixel's world position, keeps the
ones inside the box whose surface faces up (normal from the nearer neighbour depths, so stair
noses don't smear), and evaluates the pattern in the decal's own XZ plane in meters, with a
minimum on-screen width per band so edges still read at grazing angles. Unlit, premultiplied,
no depth test or write; the level's fog and grade apply as to lit3d's emissive draws. `Painted()`
after `Begin` makes the decal paint on the surface, as dark as it is where the level has baked light
(`docs/BakedLight.md`).
`Decals3D.BeginOriented(center, normal, extent, below, above)` puts one on any surface (a bullet
hole on a wall or a ceiling): the box's up is the surface normal, only surfaces facing about the
same way receive it (no riser test), and the pattern is worked out across the surface. At most
`MaxDecals` (128) a frame.

```csharp
// After Decals3D.Init(shader) (the game's decal3d), any time before the frame's Draw:
if (Decals3D.Begin(center, extent: 3f, below: 0.6f, above: 1.2f, yaw: 0f))
{
    Decals3D.Noise(0.3f, 1.7f, seed);                          // optional: roughen every radius
    Decals3D.Layer(0f, 2.5f, fill);                            // a disc
    Decals3D.Layer(2.4f, 2.6f, edge, emission: 1.6f, minPixels: 2f);   // a ring on top
    Decals3D.Dashes(12, 0.5f, spin);                           // ...dashed
    Decals3D.Layer(0.3f, 2.2f, crack, emission: 2f, minPixels: 1f);
    Decals3D.Pattern(DecalPattern.Cracks, length, seed, width); // ...this layer as radial cracks
}
// once a frame, after the receivers, before what mustn't receive:
Decals3D.Draw(viewProjection, cameraPosition, sortGroup);
```

Every layer has its own pattern (`DecalPattern`, default Begin's): `Rings` (bands, dashes, the
decal-wide noise), `Cracks` (jagged radial cracks grown to a length), `ClawGouges` (three tapered
parallel slashes along the decal's yaw), `EarthHole` (a ragged dark disc with a churned texture),
`Box` (a rectangle along the yaw) and `Sector` (a slice of a disc facing the yaw), whose inner and
outer are insets from the shape's boundary (0 to a width: its border; 0 to more: all of it),
`Burst` (a blast's soot: darkest in the middle, out along soft rays of uneven length, broken at the
rim) and `Star` (the same blast as flat shapes with straight edges);
`Pattern(pattern, a, b, c)` after a `Layer` sets it and its three parameters (see the enum). Thin
parts honour the layer's minimum width in pixels along their own direction.
Up to `MaxDecals` (64) a frame with `MaxLayers` (6) each; nothing allocates. `Draw` records the
depth copy and the decals in `sortGroup`: draw the receivers (level, static props) in a lower
sort group and everything that must not receive (characters, effects, the view model) in a higher
one, and decals queued late in the frame still land between them (for example: level and boxes in
group 0, decals 1, the rest 2). `IsAvailable` is false without the shader or
a driver that can copy depth; callers then draw their own fallback. New patterns: a value in
`DecalPattern` and a case in `decal3d.hlsl`'s `pattern_coverage` (a layer's `shape.xyz` are its
parameters; the draw parameters are at their 512-byte limit, so a layer has no room left).
Limits: one depth copy per `Draw`, so marks under translucent geometry show through it; a decal
paints everything up-facing in its box, so give it the gameplay's real height range.

Generic GPU facilities (vertex layouts, buffers, depth attachments, matrix submission, texture sampling, and post-process blits) remain in core. They do not require camera, mesh-asset, scene, lighting, or prefab concepts.

A game with a lit shader of its own binds the frame's lights and shadows to it ("A shader of the game's own").

## Shells

`Shells3D` (`Shells3D.cs`, shader `shell3d.hlsl`) draws a translucent second skin over a posed
character or a static mesh: a shield, a ward, a buff. It is the body's own surface pushed out, read
from the joint palette row the body was drawn with, so it follows every bone and costs no second
upload. `Prepare(mesh)` at load builds it (welded with smooth normals, so it has no cracks at hard edges,
and cut into shards); it allocates, so never in a frame.

```csharp
Shapes3D.SkinnedMesh(body, texture, model, skin, tint);
Shells3D.Add(body, Shapes3D.LastPaletteRow, model, look);   // at most MaxShells (24) a frame
// after everything opaque (Shapes3D.End()):
Shells3D.Draw(viewProjection, cameraPosition);
```

`Shell3DLook` is what it shows this frame: a see-through fill and a hard-edged rim, a colour
each, the distance off the skin
(`OffsetPerMetre` keeps it some pixels wide at range), `Grow` from a point, up to four hit rings in a third, hot colour, a
flash, and `Shatter` (0 whole to 1 gone, the shards flying from `ShatterFrom`). The constants' layout is
held to both shaders by `Shells3DTests`.

Shapes that stand still (a marking on the ground, a debug grid) are kept instead of added in every frame:

```csharp
using (Shapes3D.Keep(_marks))                   // a KeptShapes3D: once, and again when they change
    foreach (var m in marks) Shapes3D.Box(m.Min, m.Max, m.Color);
Shapes3D.Draw(_marks);                          // each frame, between Shapes3D.Begin and End
```

They look as they would added there, with the blend mode, the light and the level's baked light of the draw. Boxes, lines, quads
and rings; one set is one draw with one light of the level's probes, so what lies far apart goes into sets of its own.

`Shapes3D.SoftStrip(points, eye)` is a beam: one ribbon through its points turned to the eye, full in the
middle and fading at both edges, width and colour per point. A glow with a core is two of them, the core
after the glow: strips are tested against the depth but write none, so the second draws whole over the
first though both lie in one plane. Where strips join (a bolt and its forks), draw every glow, then every core.

## A shader of the game's own

What only one game draws is that game's: its shader lies in the game's assets and includes the engine's
`lighting3d.hlsli` (`.metali` in the `.metal` twin) by its path from there, and its code is the game's. A draw that is
lit as the engine's are binds the frame's lights, shadows, sun shafts and occlusion by `Shapes3D.BindScene`:

```csharp
_slots = new Shapes3D.SceneSlots(shader);       // once: where the shader takes them
// in a frame, between Shapes3D.Begin and End:
using (Graphics.PushState())
{
    Graphics.SetShader(shader);
    Shapes3D.BindScene(_slots);                 // submits the shapes waiting before it
    Graphics.SetDrawParameters(look);           // at most 512 bytes, after the shader's 80-byte header
    Graphics.SetMesh(mesh);
    Graphics.DrawElementsPersistent(indices, instances, first, count);   // or DrawElements, without instances
    Graphics.ClearDrawParameters();
}
```

The shapes that wait are drawn before it: what is seen through goes after the opaque draws behind it.

## Per-object transforms

For raw indexed geometry, call `Graphics3D.SetTransform(model, viewProjection)` before submitting it. Lit shaders use this globals layout:

```hlsl
NOZ_UNIFORM(globals, 0)
cbuffer globals : register(b0)
{
    float4x4 projection;
    float time;
    float3 globals_pad;
    float4x4 normal_to_world;   // byte 80
};
// In the vertex shader; normalize after interpolation in the fragment shader:
// output.normal = mul(normal_to_world, float4(input.normal, 0.0)).xyz;
```

The extension computes the normal matrix, including nonuniform scale. Core only copies opaque bytes via `Graphics.SetDrawParameters`, appending them to the existing 80-byte globals prefix. Parameters are snapshotted with each projection, deduplicated, and preserved through sorting and internal flushes. PushState/PopState also saves/restores them. Call `Graphics.ClearDrawParameters()` to stop supplying them. Blocks must be 16-byte aligned in size and at most 512 bytes; callers own the matching shader layout. `MaxGlobalSnapshots` bounds the snapshot count. Ordinary 2D shaders keep their existing layout and 80-byte uploads; driver buffers grow lazily only when extended data is used.

## SSAO from what moves

`Ssao3D` (`Ssao3D.cs`, shaders `ssao3d`, `ssao_blur3d` and the debug view `ssao_apply3d`, each with its `.metal` twin) is contact grounding, not general SSAO: only the draws made while `Ssao3D.Occluding` is on (the caller's characters, corpses and loose props) occlude, and the occlusion only scales the **ambient** light of what is round them. The level never occludes itself here (its contact darkening is its baked light), so with no occluder in view the picture is exactly as with it off.

Ambient only, because the lit shaders read it. `lighting3d.hlsli` `env_ssao(SV_Position)` (and its `.metali` twin) reads the occlusion at the pixel, and the shader multiplies `occ.x` by it: the factor that already scales the baked light, the probes and the environment's ambient (the capsule shadows' factor). The sun, point lights, emission and glow never see it. `lit3d` (binding 5), `lit3d_textured` and `lit3d_skinned` (binding 14) declare `ssao_texture` and `LIGHTING3D_SSAO`; `Shapes3D.BindSsao` binds `Ssao3D.Texture` there while it records, white otherwise; `env_ssao_on.x` (`Environment3DConstants.Ssao`, set by `Environment3D` from `Ssao3D.Active`) gates the read, so an editor or a draw without it reads 1.

The occlusion has to exist before the scene pass shades, and it does: render-texture passes run before the scene pass whatever the order they are recorded in (as `Shadows3D` and `Glow3D`). Between `Ssao3D.Begin()` and `Ssao3D.Render(viewProjection, projection)`, `Shapes3D` records every opaque draw (`Recording`: static, textured and skinned meshes and flushed opaque batches; strips, alpha and effects left out; at most `MaxDraws`, 2048, `Dropped` counts the rest) with its `Occluding` flag; the lit draws meanwhile bind the texture the passes will fill. `Render`, once after the last lit draw that should get it, records at half the scene's width and height (`HalfSize`, below; `SetSize` makes the targets when it is turned on and on a resize, returning true so the caller skips that frame's alloc check):

1. the occluders' depth into one `Depth32F` target, every other recorded draw's into a second; the nearer of the two is what a pixel shows (the receivers' positions and normals);
2. the occlusion (`ssao3d`): horizon-based, 8 directions turned by a 4x4 Bayer pattern, `Samples / 8` steps each, **sampling the occluders' depth only**; a step counts when it stands more than `Bias` (a sine) and `Thickness` above the surface's plane and within `Radius`; the result is `1 - min(sum * Strength, MaxDarkening)`, faded in over `NearFadeStart..NearFadeEnd` metres from the eye (no dark wedge on a wall at the lens) and out over `FadeStart..FadeEnd`; a pixel that is an occluder's own gets none unless `OccludersReceive`;
3. a blur across, then down (`ssao_blur3d`, a box four texels wide, weighed by depth, the occluders' own pixels left out), back into the texture the draws bound.

**Only round the occluders.** 2 and 3 are drawn over the tiles (`TileSize`, 32 texels) that the box round an occluder, grown by `Radius`, can touch on the screen (`ClipBox`: a mesh's bounds, or for a posed figure the box round its joints' own, `SkinnedMesh.JointBoxes`), and there work out only what lies as far from the eye as such a box; nothing else could get darker. `Everywhere` leaves nothing out, to compare (`ssao everywhere 1`): the picture differs by one level of 255 at most, where the blur of nothing is a rounding under 1. Six figures at 2560 x 1440 on an M6: 0.24 ms where it took 0.72. `LastShare` says how much of the picture was worked out. An occluder without known bounds takes the whole picture.

**Half size** (`Ssao3D.HalfSize`, the default; off: the scene's own size, about four times the cost). The blurred texture holds each texel's depth beside its occlusion. `env_ssao` takes the four texels round the pixel and counts each as far as its depth lies in the plane of the surface that is drawn there (from `SV_Position.z` and its screen derivatives); where none does, the pixel is open. So a figure's outline stays as sharp as the scene draws it, no occlusion leaks over it, and nothing crawls when the camera moves. A shader has to pass the whole `SV_Position`, in uniform control flow: with `.xy` alone it does not compile, so the import says so. `env_ssao_plane` takes the slope from the caller, for a shader that has no derivatives to give.

With no occluder recorded that frame it only clears the texture. Draws made after `Render` (a game's first-person gun) bind white. `DrawDebug(order)` in the scene pass shows `Debug`, the occlusion in grey (an occluder's own pixels blue), or `DebugDepth`, every draw's depth in 1 m bands with the occluders' in red.

Defaults: `Radius` 0.4 m, `Strength` 1, `Bias` 0.15, `Thickness` 0.01 m, `MaxDarkening` 0.1 (of the ambient), `Samples` 24, near fade 0.6..1.5 m, far fade 25..40 m. A game does well with it on or off and nothing between, off in its lowest graphics preset; plain to see is radius 0.5 m, strength 1.4, max darkening 0.16, which takes a median 5 to 6 % of the brightness off a shaded floor right round a figure's feet. Multiplying the whole colour by occlusion from everything, the level too, takes 34 to 41 % there: too much. Cost of that on an RTX 4090 at 1920x1080, 4x MSAA, Release, two characters and a barrel: about 0.36 ms of GPU at full size (the two depth passes and the three full-screen passes, mostly fixed). Off, nothing is recorded and it costs nothing.

## Skinned meshes and skeletal animation

`Graphics3DModule.RegisterAssetTypes()` also registers `SkinnedMesh` (`SKMS`, version 1,
library folder `skinnedmesh`): one mesh skinned to up to `SkinnedMesh.MaxJoints` (128)
joints, the skeleton (names, parents stored parents-first, inverse bind matrices, rest pose,
a root transform holding everything above the root joint plus the import options), the
texture name, and every `AnimationClip3D` authored for it. A clip is each joint's local
translation/rotation/scale sampled at a fixed rate (the editor resamples, 30 Hz by default),
frame-major, plus `RootSpeed`: the speed of the root motion removed to make it play in
place, for matching playback to ground speed.

All runtime calls work on caller-owned spans and never allocate:

```csharp
// Preallocate per draw site: JointPose[MaxJoints] x2, Matrix4x4[MaxJoints] x2.
clip.Sample(time, loop: true, pose);                // interpolates the two nearest frames
other.Sample(otherTime, loop: true, scratch);
Pose3D.Blend(pose, scratch, fadeWeight);            // crossfade: weight 1 = all scratch
mesh.ComputeSkin(pose, world, skin);                // skin[j] = InverseBind[j] * world[j]
Shapes3D.SkinnedMesh(mesh, texture, model, skin[..mesh.JointCount], tint);
```

`Shapes3D.Init(..., skinnedShader: litSkinned)` enables skinned drawing with this extension's
`lit3d_skinned` shader (`SkinnedVertex3D`: position, normal, uv, color at locations 0/1/3/4,
four `int` joints at 5, weights at 6; lit and tinted like `lit3d_textured`). Skin matrices
travel in a joint palette: an RGBA32F texture with one row per skinned draw of the frame
(`Shapes3D.MaxSkinnedDrawsPerFrame` = 128) and three texels per joint (the matrix columns),
bound at texture slot 2 (slot 1 is the engine's 2D bone texture). Each draw writes its row
with `UpdateTextureRegion` into the frame being recorded, so draws never overwrite each
other's matrices. Further skinned draws in a frame are skipped with one warning.

A vertex may have a second set of weights that turns only its normal (`NormalJoints`, `NormalWeights`; `SkinnedMesh.HasNormalWeights`): a
whole plane of a mesh with `island_normals` has one, so that it is one tone in every pose. The import makes them where the project's
`editor.cfg` says `[mesh] island_weights = mean` (docs/MeshFormat.md "Island normals"). They lie in the upper bytes of the four `int` joints, so the
vertex stays 80 bytes, and is the same bits without them: **a skinned shader reads a joint as `joints & 255`**, one of a game's own too.
`Shapes3D.IslandWeights = false` draws as if there were none, for looking at both in the running game; it changes nothing else. On the CPU:
`SkinnedMesh.SkinNormal(vertex, skin)`.

`SkinnedMesh`'s last argument, `shift`, moves the texture's v for that draw: a palette whose rows repeat
the same columns in other colours recolours the mesh (a game's team colours,
`docs/MeshFormat.md` "Team colours").

### Dissolve

`Shapes3D.Dissolve = new Dissolve3D { ... }` (cleared by `ClearDissolve()` and every
`Begin`) burns away the draws that follow, drawn with the variants `lit3d_skinned_dissolve`
and `lit3d_textured_dissolve` (each a `#define LIT3D_DISSOLVE` and an `#include` of the base
shader; shared `dissolve3d.hlsli` / `.metali`; passed to `Shapes3D.Init`): a 3D value-noise field over the mesh's own (bind-pose) space,
optionally mixed with a gradient along `Axis` (`Gradient` 0..1, `AxisOffset`), is clipped
below `Amount` (0 whole, 1 gone), with an `EdgeColor` glow `Edge` wide at the cut and a charred
band `Char` wide behind it. `NoiseScale` is cells per mesh unit. Being in mesh space, the
pattern sticks to an animated or ragdolled body. A draw dissolved past
`Shapes3D.DissolveShadowCutoff` (0.45) casts no shadow (the shadow pass has no pixel stage).
A game's corpses can go with it. The base shaders have no
dissolve on purpose: a pixel shader that can `clip`/`discard_fragment` runs without early depth
testing (and without hidden surface removal on Apple GPUs) for every pixel it draws, dissolving
or not. With the clip in `lit3d_textured` itself the whole world paid for it (a large
level 0.57 -> 0.67 ms a frame on an RTX 4090, the base 0.70 -> 0.81 ms on an M6).

## Ragdoll

A position-based (Verlet) ragdoll solver in `ragdoll/`, allocation-free per step and with no
draw calls, so a game and an editor preview run the same code (the model and its pieces are
described at the top of `ragdoll/RagdollRig.cs`).

- **Data**: `RagdollData` (`SkinnedMesh.Ragdoll`, the `.mesh` `ragdoll` block,
  `docs/MeshFormat.md`): capsule bodies on bones and the ball or hinge joint holding each
  to its parent. `RagdollData.ForMesh(mesh)` is the mesh's own, else
  `RagdollData.FromMixamo(mesh)`, a built-in 13-body humanoid for Mixamo-named rigs (33 kg,
  sizes for 1.8 m scaled by the mesh's height; the `Mixamo*` constants), else null.
- **Rig**: `RagdollRig.Build(mesh[, data])` (load time, allocates; null with a logged reason
  when the data doesn't fit, at most 24 bodies / 32 particles): particles, links, joints in bind
  space, self-collision pairs, per-particle inverse mass, `JointBody` (the body each mesh joint
  follows), `BodyNames`, `FindBody`. Change a `Bodies[b].Mass`, then `RecomputeMasses()`.
- **State**: `Ragdoll`, a plain struct (`Pos`/`Prev` per particle, rotations, carried twist,
  `Scale` = world m per mesh unit, contacts, `Sleeping`). Start one with
  `RagdollSim.PlaceFromPose(ref r, rig, jointWorld, place)` (model-space joint matrices, model
  to world), `SetVelocities(ref r, rig, v, settings.StepSeconds)`, then
  `CaptureTwist(ref r, rig, jointWorld, place)`.
- **Settings**: `RagdollSettings` (make it with `new()` or `Default`, not `default`), passed by
  `in` to every call: `StepSeconds` 1/90, `MaxSteps` 4, `Iterations` 6, `Gravity` 14.715,
  `Damping` 0.012, `MaxSpeed` 16, `Friction` 0.8, `StaticSlide` 0.25, `Restitution` 0.08,
  `BounceSpeed` 0.5, `ContactSkin` 0.01, `SleepSpeed` 0.15, `SleepPartSpeed` 1,
  `SleepSteps` 15, `SupportCheckSeconds` 0.25, `JointStiffness` 0.8, `TwistStiffness` 0.5,
  `HingeSlackDegrees` 20, `SelfCollision` on, `PairStiffness` 0.5, `ContactPlanes` on,
  `GroundDamping` 0.25, `EnergyGuard` on, `CarryTwist` on, `SpreadPoints` 3, `HitWindow` 0.15,
  `HitKeep` 0.5.
- **Stepping**: `RagdollSim.Advance(ref r, rig, dt, settings, world)` runs fixed steps (at most
  `MaxSteps` a call; returns how many); `Step` is one. `Bounds`, `Radius`, and for the skin
  `Rotations`, `Frame(rig, body, pos, rot)` and `InverseFrame`: capture each joint relative to
  its body's frame when the ragdoll takes over, draw it as that offset times the frame.
- **Contacts**: a sweep along a surface never hits it, so a part that touched last step keeps
  touching (its contact plane, its friction) while a probe finds its surface within
  `ContactSkin`; without that a lying body lost its contacts every other step and crept.
  Friction works against the whole push into a surface (the sweep's and the contact plane's),
  hits slower than `BounceSpeed` don't bounce, and with `EnergyGuard` a step never gains energy
  (limits that can't be met against a floor or wall otherwise pump a body or fling it).
- **Sleep**: touching something, with its mass-weighted RMS speed under `SleepSpeed` and no part
  over `SleepPartSpeed` for `SleepSteps`, a body sleeps (`Sleeping`; `Prev = Pos`). Asleep,
  `Advance` steps nothing and returns 0, but every `SupportCheckSeconds` it probes its contacts
  (`RagdollSim.Supported(r, rig, settings, world)`) and wakes when one has gone. Wake one with
  `RagdollSim.Wake(ref r)` (counts `Wakes`), or push it with `AddVelocities(ref r, rig, v,
  settings.StepSeconds)`, which adds to its velocities and wakes it.
- **Collision**: `RagdollCollision` is a context pointer and two `delegate*` callbacks, so the
  solver never knows the world: `Sweep(user, from, to, radius, out RagdollHit)` (where a
  particle stopped, the surface normal, or `StartSolid`: the particle is left free) and an
  optional `Gather(user, min, max)` called once an `Advance` with the box its sweeps stay in
  (for a broadphase). `RagdollCollision.None` hits nothing; `RagdollCollision.Plane(&plane)`
  with `RagdollPlane.Floor(height)` is a ready-made floor. `RagdollSim.Clear(world, from, to,
  radius)` pulls a starting particle out of the world along a sweep from a clear point.
- **Pushes** (add to a velocity span, m/s): `ImpulseAt(rig, pos, scale, point, J, v, spread)`
  spreads an impulse (N s) over the `spread` nearest particles by inverse squared distance
  (each gains J w / m: a light head snaps, a heavy chest folds); `BlastAt(rig, pos, centre,
  reach, J, v)` gives every particle a share by its cross-section, out from the centre, falling
  off linearly to nothing at `reach`.
- **Kills** (`RagdollImpacts`, `ragdoll/RagdollImpacts.cs`; allocation-free): what hit a body
  as `RagdollImpact` records (`Hit(time, point, direction, J)` along a unit direction, or
  `Blast(time, centre, J, reach)`), any order, in a span. `Push(rig, r, impacts, deathAt, until,
  settings, v)` adds the death's push to `v`: the killing hit is the newest point hit at least
  `deathAt - HitKeep`; every point hit within `HitWindow` before it pushes with it
  (`ImpulseAt`), then every blast that went off in `[deathAt - HitWindow, until]` whose reach
  meets the body's bounds (`BlastAt`), each in span order; it returns `RagdollImpactResult`
  (`Killed`, `KillTime`, `Hits`, `Blasts`). `Apply(rig, r, impact, settings, v)` is one push on
  its own (false: a blast out of reach), for a body already down (then `AddVelocities`).
  `Place(ref r, rig, jointWorld, place, world, safe)` takes a pose (`PlaceFromPose`), pulls the
  root's middle out of the world from `safe` (0.08 m) and each particle from it (`Clear`), and
  captures the twist; `Release(ref r, rig, jointWorld, place, inherited, impacts, deathAt,
  until, settings, world, safe)` is the whole kill: placed, every particle given `inherited`
  (m/s), the push, `SetVelocities`. `SpreadDirection(aim, coneDeg, count, k, seed)` is pellet
  `k` of a spread shot (one near the aim, the rest on a ring at 0.55 to 1 of the cone, turned by
  the seed), for N point hits from one trigger pull.

A game keeps its corpses' settings, and sweeps their particles through its level itself. The mesh
editor's impact test (Ragdoll mode) kills a ragdoll with `RagdollImpacts`; its presets come from
the project's editor.cfg.

## First-person view models

Draw a view model (gun and arms) after the world, in the same pass, with its own field of view
and a squeezed depth range so it is always in front and never clips into walls (Quake 3's
`RF_DEPTHHACK`):

```csharp
var projection = Graphics3D.DepthRange(
    Graphics3D.Perspective(fovY, aspect, 0.01f, 10f), 0.9f, 1f);
var saved = Shapes3D.Lighting;          // light the view model in camera space
Shapes3D.Lighting = viewModelLight;
Shapes3D.Begin(view * projection);
Shapes3D.SkinnedMesh(...);
Shapes3D.SetBlendMode(BlendMode.Additive);  // e.g. a muzzle flash
Shapes3D.Quad(center, halfU, halfV, color);
Shapes3D.SetBlendMode(BlendMode.None);
Shapes3D.End();
Shapes3D.Lighting = saved;
```

`DepthRange(projection, min, max)` remaps clip depth from [0, 1] to [min, max]. The world keeps
[0, 1]; under reversed-Z the view model in [0.9, 1] wins every depth test against it
(GreaterEqual: the world reaches 0.9 only nearer than about near / 0.9). A game draws
its first-person arms and gun this way.


### A second view of the world (a scope)

`SceneView3D` draws the frame's world again from another projection into a square render
texture, and `view_lens3d` shows it on a mesh's faces (a scope's glass) mapped by where they are
on the screen. The game marks the ranges of its world draws (`SceneView3D.Mark()` /
`EndMark()` around them); once they are recorded, `Begin(clear[, viewSize])` (a `viewSize`
below the target's draws a smaller picture into its top-left corner, fewer pixels for a blurred
one, no new texture; `ViewShare` is its share of the target), the sky drawn for the new
projection, `Redraw(sceneProjection, projection)` (the marked draws copied into the pass by
`Graphics.RedrawScene(from, to, change)`: each draw's `view * sceneProjection` turned into
`view * projection` by `change = inverse(sceneProjection) * projection`, so the same view and a
narrower field of view give a magnified picture along the same axis), any particles, `End()`.
Then `DrawLens(mesh, first, count, model, viewProjection, lens)` with a `ViewLens3D` (the glass's
centre in pixels and the picture's scale, a blur (a disc of 13 smooth taps, each a cubic B-spline
of 4 bilinear ones, for a scope seen off its axis), the picture's fade and its share of the
target, a rim shade, a crosshair, and `Haze`: grey, haze and a sheen that make it read as glass,
with the target's texel for the smooth taps, `Texel`). The surround, the world round a scope
softened: `SetSurroundSize(width, height, samples)` (a small target and a blur target, made
once), `BeginSurround(clear)`, the sky, `Redraw(sceneProjection, sceneProjection)` (the same
camera), `End()`, then `DrawSurround(look, order)` in the scene pass (`view_surround3d`: a blur
pass into the second target, then a full-screen draw through a cubic B-spline, alpha
`look.Alpha`, clear of a circle on the screen (the glass) and growing out from it, drawn at
`look.Depth` under `DepthMode.Visible`, so a view model drawn in front of that depth stays
sharp; `HiddenOutline3D.DrawAgain(order)` lays the frame's outlines over it again). Its pass
turns SSAO off (`Ssao.x`, read by pixel); clusters, shadows and capsules are found from world
positions and stay right. Draws that read the scene's own screen (decals, soft particles, glow,
outlines) are left out. Nothing allocates per frame; when the batch or globals budgets run low
the redraw stops short (`LastSkipped`) rather than throw.

## Levels

`Graphics3DModule.RegisterAssetTypes()` also registers `Level3D` (`LEVL`, version 2, library
folder `level`): a static level built from a `.level` source by the editor's
`LevelDocument` (docs/LevelFormat.md), in world space (meters, Y up). It holds one
vertex-colored render triangle list, one collision triangle list per object with a
`LevelCollisionKind` (Solid, Clip, PlayerClip, MonsterClip, SlideClip; the game maps kinds to its contents
bits), and `LevelMarker`s (the `.level`'s `marker` nodes: name, type, position, rotation, half
extents, yaw, `key=value` properties).

Loading parses into arrays and touches no GPU, so a server or a test can load a level for its
collision and markers headless (`Asset.Load(Level3D.Type, name)`, or `Level3D.Read(stream,
name)` without the asset system). A client calls `CreateRenderMesh()` once and draws it with
`Shapes3D.Level(level)`, which leaves out what lies outside the view: its triangles are cut at load
into runs of at most 1024 with their own bounds (`DrawRuns`), and `Ssao3D` gets the same
(`Shapes3D.LevelCulling = false` draws it whole, `LastLevelTriangles` counts). Collision goes
in with `CollisionWorld.AddMesh(part.Positions, part.Indices, Matrix4x4.Identity, id, contents)`.
`Mesh.Read(stream, name)` and `SkinnedMesh.Read(stream, name)` parse those assets the same way
without uploading them (any thread; their `RenderMesh` stays empty), e.g. for editor thumbnails.

Marker yaw: degrees, 0 facing -Z, positive turning left (the `.level`'s `yaw`).

Version 2 adds a per-vertex emission strength (material emission), the level's
`LevelEnvironment` (`Environment.Enabled` false when the level has none) and its `LevelLight`s
(`LevelLighting.cs`). Version 1 files still load (no emission, no environment, no lights).

Version 6 adds, per collision part, a piece table (`PieceFirstTriangle`: where each source
object's triangles start; null for one piece), so a part merged from many objects still welds
and bakes them one by one (`CollisionMesh.Build`/`CollisionWorld.AddMesh` take it). It also adds
`LevelFlags` (`CollisionCollection`: built by collection rules), `LevelEntity` records (kind,
asset, position, rotation, scale, `key=value` properties, `LevelEntityBox`es in model space
with an optional bone), and the navigation mesh baked at import (`NavMeshData`;
`TryReadNavMesh` reads it). Versions 1-5 still load. `LevelNavBake`/`LevelNavConfig` bake a
level's mesh from its data with settings read as text (the editor's `[navigation]` section).
They add each entity's footprint as a nav area (`NavBakeGeometry.AddArea`: polygons of its own,
`NavPoly.AreaId`; a bake without areas is unchanged), and that of each marker `area_markers` names. `NavMesh.Write`/`Read`/`Clone` save and
load a mesh.

## Level lighting: environment, sky, point lights

Authored in the `.level`: its `environment` node (ambient, sun, fog, sky, grade; the keys are
the editor's `LevelEnvironmentKeys`, docs/LevelFormat.md) and `light` nodes, plus the
`lights` of the `.mesh` pieces it places; applied by the client at level load, ignored by a
server.

- **`Environment3D`**: `Set(level.Environment)` / `Clear()` at level load; `Update(view,
  projection, cameraPosition, time)` once a frame before the lit draws (it builds the lights
  and sets the `environment` uniform, `Environment3DConstants`). Toggles `Enabled`,
  `FogEnabled`, `SkyEnabled` for comparisons.
- **`Lights3D`**: clustered forward point and spot lights. `SetLevelLights(level.Lights)` at
  load; `Add(position, color, radius, intensity)` for a light that lasts one frame (muzzle
  flash, explosion). `Build` culls lights to the view, assigns them to a 16 x 9 x 24 cluster
  grid (log depth slices from 1 to 200 m, per-slice tile bounds of each sphere) and writes one
  RGBA32F texture (1024 x 11: 3 texels per light, then 2 clusters per texel as offset/count,
  then 4 light indices per texel). CPU only, no allocation, about 0.06 ms for 42 lights in view.
  Limits: 256 lights in view, 32768 cluster entries (overflow drops entries with a one-time
  warning), 64 lights shaded per pixel, 1024 level lights, 64 dynamic lights. Falloff
  `(1 - d^2/r^2)^2` (exactly zero at the radius), wrapped diffuse, smoothstep spot cone,
  `Flicker` 0..1 as a sum of three sines with a per-light phase. No shadows. On a character
  (a draw with `Shapes3D.Rim` > 0) a level's lamp loses `Environment3D.CharacterLampNeutral`
  (0.8) of its colour cast, its luminance kept, as the baked light does on them
  (`BakedLight3D.CharacterNeutral`): a warm sconce otherwise turns the figures' olive skin lime.
  A frame's own lights (`Add`) keep their colour; the shader tells them apart by
  `Lights3D.LevelFlag` in the light's second texel. Game diag: `lights neutral <0..1>|reset`,
  `lights at <x> <y> <z>` (the level lights reaching a point and what each gives there).
  The ambient and the sun do the same on every model (`lit3d_textured`, `lit3d_skinned`):
  `Environment3D.ModelNeutral` (0: off) of their colour goes, down to the mean of its channels
  (`env_own_colours`). Game diag: `lights own <0..1>|reset`.
- **`Shadows3D`**: the sun's shadows, in one of two ways: a **fixed map** for a level that gave
  itself to `SetStaticScene` ("The fixed map" below; what a game's level uses), else **cascades**
  that follow the camera, as described here first. The filter is the same for both.
  `Environment3D.Update` fits four cascades ending at 7.5,
  20, 45 and 100 % of the shadow distance (6, 16, 36, 80 m by default; each starts 12 % of the
  previous span before the previous ends) and `Shapes3D` records casters while
  `Shapes3D.CastShadows` is on (meshes, skinned meshes with their palette row, opaque boxes;
  not alpha draws; with `CastOnly` as well they cast and are not drawn themselves; the game records a level's `Level3D.ShadowChunks`, its casting triangles grouped
  by area at import (`noshadow` objects are left out) with `Shapes3D.ShadowCaster`, and adjacent
  visible chunks merge into one draw per cascade).
  `Shadows3D.Render()` after `Shapes3D.End()` draws them depth-only into one 8192 x 2048
  `Depth32F` render texture (each cascade a 2048 square, with the casters' own vertex stage and
  no pixel stage), culling each caster's bounding sphere against the cascade. Texels are about
  0.9, 2.4, 5.4 and 12 cm at a 70 degree vertical field of view. Stable: each cascade is the
  bounding sphere of its view slice (its size doesn't change as the camera turns), the light
  view has a fixed orientation and the center snaps to whole texels. `SetSceneBounds(level
  bounds)` at load so casters outside the slice toward the sun still cast. Sampling
  (`lighting3d.hlsli`, `env_sun_shadow`) is smooth and deterministic (no per-pixel noise, so no
  grain and no crawl): 16 gathers read an 8 x 8 block of depths around the pixel; a blocker
  search over the block gives the average blocker distance, the penumbra is `0.03 m + 0.02 x
  that distance`, at most 0.25 m (all times the softness), and a tent filter of that width (1
  to 3.5 texels half width) is integrated over the depth texels, so the result is continuous
  in sub-texel motion. Narrow near the camera (at most about 6 cm in cascade 0), up to the cap
  further out. Biases: each texel is compared against the receiver plane from the screen
  derivatives of the position, plus a constant and a normal offset of about a texel; cascades
  blend over their overlap and shadows fade out near the distance. Only the sun term is
  shadowed (ambient and point lights are not). Environment fields `ShadowStrength` (0 = no
  pass, no lookups), `ShadowDistance`, `ShadowSoftness`, `ShadowBias`, `ShadowNormalBias`.
  Toggles `Enabled`, `Debug` (drops the ambient), `Blocks` (below). 512 casters a frame. Level files store the
  fields since `Level3D` version 3 (older ones get the defaults) and the shadow chunks since
  version 4 (older ones cast everything as one chunk).

  **The way round the filter** (`Shadows3D.Blocks.cs`, shader `shadow_blocks3d`). Nearly every lit pixel is
  wholly lit or wholly in shadow, and the filter only knew after its 16 gathers. A texture of an eighth of the
  map's size (RGBA32F) holds for each block of texels a plane its depths lie along and how far from it they are at
  most; one read against the receiver's plane then says lit, dark or "filter". A plane and not the least and the
  greatest depth, because open ground is a slope seen from the sun. The test only answers where the filter would
  answer the same, so no pixel changes (`LightTests` compares). Two small passes make it. The fixed map's part is made when the map is; each
  frame it is copied, and what lies near something that moves narrowed by that. The cascades' are made every frame.
  A shader of the game's own takes part with `#define LIGHTING3D_SHADOW_BLOCKS` beside `LIGHTING3D_SHADOWS` and
  `NOZ_TEXTURE2D(shadow_blocks, ...)`, in the `.metal` twin the texture after `shadow_base` in the call of
  `env_sun_shadow`; `Shapes3D.BindScene` binds it. Without them it filters every pixel, as before.

  **A character's own skin** (`Shadows3D.OwnSkin`, 0.05 m; `env_sun_shadow_skin(world, n, draw_rim)`). Normals can light a
  whole plane of a body in one tone (`island_normals`), but the map holds its real triangles, and those that turn from the
  sun stood in their own shadow and showed one by one, on a face most of all. So a draw with `Shapes3D.Rim` above 0 looks its shadow up so
  many metres toward the sun, and straight across the sun's ray instead of along the triangle. What is farther off
  casts on it as before. What lies wholly nearer along the ray doesn't: a finger on the chest, a strap, and a
  sheet of a wall or roof whose far side is nearer than that (3 cm of air and a wall thinner than 2 cm), through which it would
  be lit. More than the planes are uneven, less than what should cast is off: 0.05 for a person, less for a
  cat, more for a giant. 0: looked up as the world is. `lit3d`, `lit3d_textured` and `lit3d_skinned` (and their
  dissolves) do it; a shader of the game's own that draws characters calls it in place of `env_sun_shadow`.
  One value holds for all of a frame's draws.

  **The plain shadow** (`lighting3d.hlsli` `env_sun_shadow_plain(world, n, apart)`), for a game's grass, leaves and
  the like: four points `apart` meters from each other (0.02 is a good start) across the normal, one gather each,
  in place of `env_sun_shadow`. The full filter takes the surface's slope from screen derivatives; on a blade a few
  pixels wide that is the blade's own steep plane, so it finds the ground before it and draws dark flecks. `n` is
  the ground's normal there, as for the blade's light. With `LIGHTING3D_SHADOW_BLOCKS` it takes the way round too (the
  `.metal` twin then takes the texture after `shadow_base`): one read in place of its gathers wherever all is lit or
  all is dark, the same picture. `env_sun_visible_at(world)` is one point in open air.

  **Quality** (`Shadows3D.Quality`, a `ShadowQuality`: the player's setting; taken at the next
  `Prepare`, which remakes the map when its size changes, so a change allocates once):

  | Quality | Cascades | Texels | Distance | Splits (default 80 m) | Map |
  |---|---|---|---|---|---|
  | `High` | 4 | 2048² | the level's (80 m) | 6, 16, 36, 80 m | 8192 x 2048 (64 MB) |
  | `Medium` | 4 | 1024² | 0.75 of it (60 m) | 4.5, 12, 27, 60 m | 4096 x 1024 (16 MB) |
  | `Low` | 2 | 1024² | 0.4375 of it (35 m) | 7, 35 m | 2048 x 1024 (8 MB) |
  | `Off` | 0 | | | | none: no pass, no lookups |

  The map's size changes little of what a shadow costs: that is the lookup in every lit pixel. So
  the quality sets that too (`Shadows3D.Filter`): High takes the full filter, 16 gathers, sharp
  where the blocker is near and softer with its distance; Medium takes 4, an edge three texels
  wide and as soft everywhere; Low one, an edge a texel wide. Only edges change: what is wholly lit
  or wholly in shadow is the same (`LightTests.A_lower_shadow_quality_changes_the_edges_alone`).

  High is the look every level is made with (pixel-identical to before the setting existed).
  At 74 degrees and 16:9 the texels are about 1.2 / 3.2 / 7.2 / 16 cm at High, 1.8 / 4.8 / 10.8 /
  24 cm at Medium and 2.8 / 14 cm at Low (`ShadowCascades.CascadeCount`, `Resolution`,
  `DistanceScale`, `SplitFractions`). The shaders always take four cascades: with two, the
  splits from the last real one on are `ShadowCascades.UnusedSplit` (far past any distance), so
  no pixel picks or blends into the copies after it, and there is no extra branch. Everything
  in the filter is in meters or in texels of each cascade: the penumbra widths are meters, the
  biases are texels times each cascade's texel size (so a coarser map keeps the same bias
  relative to its texels: no acne, no extra peter-panning). The tent's half width is at least
  `max(1, 1792 / resolution)` texels: 1 at 2048 (as before), 1.75 at 1024, so a coarser map's
  texel steps stay blurred rather than showing as blocks; its soft edges are a little wider.

  **The fixed map** (`Shadows3D.Static.cs`, `ShadowSceneFit.cs`). The sun and the level stand
  still, so cascades draw the same triangles again every frame, at a texel size that depends on how
  far away the camera is: a shadow changes shape as a cascade's border passes over it.
  `SetStaticScene(level, focusMin, focusMax, reachMin, reachMax)` at load (after `Environment3D.Set`) puts the level in
  one view from the sun instead, fitted to the level and not to the camera. A still shadow is then
  the same from everywhere, to the end of the level.
  - Two atlases of 1.5 N x N, alike texel for texel: **static**, the level, drawn when it has to be
    (a new level or a live reload, the sun's direction, the quality, a replaced graphics device),
    and **live**, what moves, every frame. Three tiles: the focus (the rooms) at N x N, the focus
    again at N/2, the whole scene at N/2. `lighting3d` reads the focus's fine tile, its coarse one
    where a pixel covers over `StaticCoarserTexels` texels, the scene's outside the focus. Per texel
    the nearer of the static and the live depth goes into the one filter, so a character in a
    wall's shadow isn't darker and the two shadows join without a seam.
  - The live map is only read in the cells (16 x 16 a tile, `ShadowLiveMask`) something was drawn
    in, gather by gather. Reading two whole 8 x 8 blocks cost every lit pixel 0.1 ms a frame in
    registers (RTX 4090, 1080p), moving caster or not.
  - The fit: `ShadowedArea` keeps the places where the sun's ray crosses two surfaces, so a 400 m
    ground plane takes no texels; `BestAngle` turns the view about the sun's direction for the
    smallest square whose texels also suit straight edges (an edge at an unlucky slope keeps teeth
    along its shadow that no filter of this size removes: `EdgeWobble`).
  - The reach is everywhere something that moves can be (the game gives its collision's bounds). The
    scene's tile always holds it, so nobody loses their shadow on an open floor. Where a far backdrop
    makes that tile wider than 3 focuses (`MaxSpread`; a backdrop of far hills: 32 cm texels), players
    outside the room would see its texels: the focus then takes in the whole reach instead.
  - **Live level casters**: a run with `LevelShadowChunk.Live` moves in its vertex shader
    (`wind_cloth`, decided at import: the `noz_live_shadow` extra, its value the farthest a vertex
    moves, in meters). The game casts those every frame (`Shapes3D.ShadowCaster`); its bounds hold
    the whole motion. They come after the static ones in the level's indices
    (`Level3D.StaticShadowIndexCount`), `Level3D` version 9; older files are all static. The depth
    pass and the scene pass get the same `time`.
  - Cascades are used instead without a static scene (a mesh editor's preview, the greybox), when
    the focus's texels would pass `MaxStaticTexel` (6 cm), or with `StaticEnabled = false` (the
    game's `shadows static 0`). `ShadowDistance` only concerns cascades: the fixed map has no end.

  | Quality | N | Texels of a 60 m focus (near / far tile) | Both maps |
  |---|---|---|---|
  | `High` | 4096 | 1.5 / 2.9 cm | 192 MB |
  | `Medium` | 3072 | 2.0 / 3.9 cm | 108 MB |
  | `Low` | 2048 | 2.9 / 5.9 cm | 48 MB |

  The filter's smallest half width is 1.5 texels at each. What changes a map (load, quality, sun
  direction) allocates or fits once, in 12 to 40 ms of CPU time; a frame allocates nothing.
- **`Sky3D`**: `Init(sky3d shader)`; `Draw(viewProjection)` right after `Shapes3D.Begin` draws
  a full-screen triangle without depth (zenith/horizon/ground gradient, sun disc and glow,
  value-noise clouds, horizon haze in the fog color) when an environment is active.
- **`lighting3d.hlsli`** (in `assets/engine/shader/`): the shared shader side. A lit shader
  declares `NOZ_UNIFORM(environment, ...)` (its first named uniform, register b2) and
  `NOZ_TEXTURE2D(light_data, ...)` after its own bindings (and for sun shadows
  `NOZ_TEXTURE_DEPTH(shadow_map, ...)`, `NOZ_SAMPLER(shadow_sampler, ...)` and
  `#define LIGHTING3D_SHADOWS`), includes it, and in the pixel shader adds
  `env_ambient(n) + env_sun(n) * env_sun_shadow(world, n)` (only when `env_active()`, a
  uniform branch: it takes screen derivatives) and `point_lights(world, n)` to
  its light, then `env_emissive` and `env_finish` (fog, exposure/tint, contrast, saturation, a
  soft highlight shoulder). `lit3d`, `lit3d_textured`, `lit3d_skinned` and `sky3d` use it;
  `Shapes3D` binds the light texture to each shader's `light_data` slot and the shadow map to
  `shadow_map`.

Without an environment every term is off (`env_active()` false, no lights in view) and the
shaders compute exactly what they did before, so levels without one look unchanged. With one,
`Shapes3D.Lighting` is a per-draw light *added* on top: the client sets
`Shapes3D.EnvironmentLighting(grid)` (no extra light; the grid 0 when it has strong lines, `grid_major`, which `Shapes3D.Level` puts on the level alone) for the world and keeps a small fill
light for the view model. The cluster lookup projects the world position with the main
camera's view-projection (in the constants), so draws with another projection (a view model)
still find their lights.

### Sun shafts

Light in the air where the sun gets past a wall's top, a bridge's edge or an arch (`SunShafts3D.cs`),
for a level that asks (`sun_shafts`, `sun_shaft_distance`, `sun_shaft_focus` in its `environment`;
without them nothing is drawn and the picture is the same to the pixel). `SunShafts3D.Init(sun_volume3d,
sun_shafts3d)` once; the rest is called by `Environment3D.Update` and `Shadows3D.Render`.

- When the fixed shadow map is drawn, `sun_volume3d` turns its focus into 256 x 256 columns along the
  sun of 64 slices (1024², 4 MB): how much of the sun each part of the air gets, already blurred.
- Each frame, before the scene, the opaque draws the scene records (`Shapes3D` adds them while
  `SunShafts3D.Recording`, as for `Ssao3D`; at most 2048) are drawn again depth only into the rays' own
  320 x 180 depth (`Depth32F`), and `sun_shafts3d` marches 320 x 180 rays through the volume, four
  samples to each of 16 stretches, each stretch only as far as that depth. It keeps two numbers a
  stretch (1280 x 360, 4 x 2 tiles of four stretches): the sun the ray met in its part of the stretch,
  and how much of the stretch it crossed before the surface.
- `env_finish` of the lit shaders (`LIGHTING3D_SHAFTS`) adds up the stretches as far as the surface it
  draws, each by its sun over its crossed share, so the coarse target's neighbours behind an edge (a
  far mesa beside a near wall's top) don't lend their air to it; edges are exact at any sample count
  and nothing flickers: there is no noise to hide.

Four rules keep it from washing out a fight and from hugging silhouettes:

- A sunny stretch counts only by the shade the ray went through *before* it (across open sunny ground
  there is none), and by its square: `shade² / (shade² + 3²)` in metres (`SunShafts3D` takes
  another), so the blurred penumbra a ray grazes over a wall's top (a few centimetres of shade) lights
  nothing behind it. That graze was the pale rim along every crown and gallery against what lies far behind it.
- That shade fades by the sun the ray crosses after it (by e every 8 m, `SHAFT_FADE`), so a wall's
  shade lights a shaft right behind it and not the whole open court and what lies 30 m beyond (a
  flat veil on the distance).
- Characters and props take 0.35 of it and so stay dark before a bright shaft.
- The sky takes none (it would be a white halo round every roof).

What moves casts no shaft. No fixed map (shadows off, cascades) or the editor's view: no shafts. `SunShafts3D`'s
switches compare: on or off, the rays stopping at the surface or running their whole length, another shade.

### Glow

Bloom of what gives light, not of what is bright (`Glow3D.cs`), for a level that asks (`glow` in its
`environment`). A bloom that thresholds the finished picture would take sunlit stone, clouds and white
banners for lamps; this one draws the lights themselves into a small picture of the view (480 x 270,
4x MSAA, its own depth): every `Shapes3D` surface by its vertex emission, everything else black, so it
hides what is behind it, then the unlit particles that add or are painted brighter than 1
(`VfxSystem3D.DrawGlow`: an alpha-blended flame glows with a `startColor` above 1, smoke never does).
Four halvings and back, then one additive draw after the 3D scene and before the UI. That draw covers the whole
picture, so it reads twice a pixel at most, and once where no light is, which it then leaves alone: what can be
blurred at the small size is. It is what the glow costs: on an M6 at 2560 x 1440 0.12 of its 0.17 ms, and all the
surfaces drawn into the small picture 0.05. Tried and slower: that draw in squares, those without light dropped by
the vertex shader. It reads the blurred picture, so the scene's vertices wait until that is done.

`Glow3D.Init(glow3d, glow_blur3d)`; each frame `Begin()` before the world's draws, `Render(view)` after
them and `VfxSystem3D.Draw`, `Composite(order)` last in the scene pass. It holds still as the camera
moves (no threshold to cross; +-0.5 % over steps of 2 cm), keeps off the light itself so a flame keeps
its paint, and rolls off so a portal close by doesn't flood the picture. The editor's views don't draw it.
A textured mesh gives its light in the colours it is drawn in (`Shapes3D.Mesh`'s `shift`: a team's),
and as much of it as its `glow` says (1; a game's faces half).

What is drawn over the world with a projection of its own (a game's first-person arms and gun) comes
between `Foreground(viewProjection)` and `Render`: its opaque draws hide the glow of what is behind them,
surfaces and particles, as they hide it in the scene (give it the scene's matrix, with its `DepthRange`),
and an opening (a sight's window) lets it through. It gives none itself, nor do its additive shapes (a
reticle, a flash). Light that still shows beside it spills softly over its edge, as over any object's.
The foreground and characters are drawn first, depth only, so what shines behind them never is.

Its effects are another matter: a foreground with an effect world of its own (a game's first-person
muzzle flash) hands it over with `Glow3D.ForegroundEffects(world, shader, view, strength)` after
`Foreground` and before `Render`, with the `VfxView3D` it draws that world with. `Render` then draws
that world's glowing particles (as `VfxSystem3D.DrawGlow` chooses them) with the foreground's view
and projection, after the world's, so the gun's depth hides what is behind the gun and the flash in
front of it still glows. `strength` (0..1) scales the particles' alpha in the glow only (their colour
is already over 1 and the glow picture is 8-bit), the scene's draw is untouched; the hand-over lasts
one frame. Nothing is allocated: the world, shader and view are kept in static fields.

### Baked light

A level may carry its indirect light (`Level3D.Baked`, `LevelBakedLight.cs`): a light texture and
lamp masks for its surfaces, probes for everything that moves. `BakedLight3D.Set` makes it the
running one, `BakedLight3D.Enabled` compares, `SampleAt` asks the probes elsewhere than at a draw's
middle. Without one nothing changes. `docs/BakedLight.md`.

### The rim

There is no toon (cel) shading: bands look bad on faceted meshes. Every lit shader lights each
face plainly and continuously: the sun's N.L times its shadow, point lights and the per-draw light,
with no bands.

The rim (`env_rim_light` in `lighting3d.hlsli`, `Environment3D.Rim*`) is light wrapping round the
silhouette, continuous: where the surface grazes the view it rises smoothly (fresnel from
`1 - RimWidth` (0.12) to 1) and moves the pixel toward its fully sunlit colour
(`lerp(lit, max(lit, target), amount)`, never added on top, so a rim on a lit surface barely
changes and on the shade side it lifts the edge; it never reads as gloss). The amount is
`RimStrength` (1) times a backlight term, 1 when the camera looks into the sun and `RimFloor`
(0.25) looking away. It draws only where a draw asks for it: `Shapes3D.Rim` (the per-draw
`LightColor.W`, 0 for the world) is 1 around characters and the weapons they hold,
0.4 on the first person's arms. Any value above 0 also marks the draw as a character's to the shaders: the shade form, a level's
lamps and its shadow off its own skin (`Shadows3D.OwnSkin`). Its constant is `env_rim` (zero
= off, as in `Isolate` and editor previews).

`Shapes3D.RimEven` (off) takes the way to the camera for the whole draw from the middle of what is drawn. Pixel by pixel, a plane that has one normal but bends a little
(`island_normals`) shows the rim as lines running over it when it is seen almost edge on; from one point it is one tone and lights up as a whole. The world has no rim
and is as it was. Seen from near, a limb far from the body's middle has its rim some degrees early or late; `RimWidth` a little wider hides that. `lit3d` draws
(no texture) stay pixel by pixel. The art tool: art.cfg `[look] rim_even = true`.

Above 1, up to 2, `Shapes3D.Rim` adds a pale edge whichever way the light comes: the draw's lit colour moved `Environment3D.RimPale` (0.4) toward white, by as much as
the value is over 1. It reaches further in on a far body (`RIM_PALE_*`), whose edge would be thinner than a pixel. For a body before a dark or busy ground.

### Gloss: painted and bare metal

A gradient of a `.palette` may have a `gloss` (0 matt .. 1 polished; docs/MeshFormat.md "Gloss"), kept in the texture's
alpha as 1 - gloss. `Shapes3D.Gloss` (0..1, 0 at first) is how much of it the textured and skinned draws show
(`env_gloss` in `lighting3d.hlsli` and its `.metali` twin, where its strengths are): the diffuse light gives way a
little, and over it go the sun in a wide and a narrow lobe, none in its shadow, and the environment's sky against its
ground by the reflected direction, stronger at a grazing angle. It is worked out for each pixel, so it moves over a flat plate as
the plate turns, where Shine (below) keeps a facet to one tone; a game takes the one that suits its look, or both. With
`Shapes3D.Gloss` on, any texture with a real alpha drawn by these shaders shines where it is clear; at 0 a
texture's alpha does nothing.

### Materials: shine by facet

A material belongs to a colour of the shared palette (a gradient, `palette.palette`), not to a mesh:
three numbers, `shine` (0 none .. 1 the light's own colour), `metal` (0 polymer .. 1 bare metal: its
highlight takes its colour) and `tight` (0 a broad highlight .. 1 a small
one). They are a `shine` line under the gradient in the `.palette`, edited beside the colour (the
editor's graphics3d README "Shine"): an art setting, while the effect's own are `Materials3D`'s. The palette's export writes them
after the texture's pixels (`Materials3D.WriteChunk`, `Texture.Extra`), and the game gives them to
`Materials3D.Load` at start and when an asset is reloaded, which packs them into the environment constants (`env_materials`, 128 slots of one `uint`, and
`env_material_on` / `env_material_shape`): no new texture, no new read but that table. A colour
without a material, and every draw that doesn't ask, looks exactly as it did.

A mesh takes them when its `.meta` says `[mesh] shine = true` (`Mesh.Shines`, `SkinnedMesh.Shines`,
the asset header's `MeshFlags.Shines`), and a draw asks with `Shapes3D.Shine = (point, strength)` (`TexturedLit3DParams.Shine`,
`SkinnedLit3DParams.Shine`, after the old fields so the old layouts stay; zero = none). The
shaders (`lit3d_textured`, `lit3d_skinned`, `env_material_light` in `lighting3d.hlsli` and its
`.metali` twin) find a pixel's slot from its palette UV, and add:

- **Shine**: a Blinn lobe of the sun (times its shadow at the pixel) and of the lamps in the point's
  cluster, its power `PowerBroad` (10) to `PowerTight` (48) by `tight`; a metal's tinted to its hue.

Tried and dropped: metal that also reflects the room (the probes' colour in
the mirrored direction). One flat colour a facet shows nothing to recognise, so added it read as
brighter light, and in place of the ambient it barely showed.

Every term is taken from the flat normal and the one point the draw gave (the view and the lamps
from there, not from the pixel), so a flat facet is one tone, coplanar neighbours don't split, and
a facet's shine changes only as the whole piece turns. Shadows still cross a facet: the sun's
shine fades with them. `Materials3D.Facets` draws each facet's id instead (its normal and slot,
`env_material_facet`), for a tool that checks that a shading
adds no gradient inside a facet. `Isolate` (UI previews) has none. The editor's mesh view shows it in
its Studio light: the shaders' default light, given in `SunDirection` and `SunColor` with w 0.

A game may ask for it on its players' guns alone, in first and third person. Off draws exactly what was
drawn without it (compared pixel for pixel); on, a rifle's pass costs 0.06 ms more GPU time (RTX 4090, 2560x1440,
0.13 to 0.19 ms); three other players' guns in view add 0.001 ms to theirs.

### Characters in shade

In a room mostly in shadow, characters look flat and not grounded.

**Diagnosis**, from matched shots of the same
figures in the sun and in a wall's shadow,
most to least:

1. **No form in shade.** The sun's light is its N.L times its shadow; in a cast shadow that is
   0 everywhere, so the whole character is lit by the ambient alone: one flat value, no light
   direction. A sunlit character has a lit and a dark side and reads as a volume; a shaded one is a cutout.
2. **Nothing grounds it.** In the sun the character's own cast shadow ties its feet to the floor;
   no shadow can fall into a shadow, so in shade the feet float. Dark legs merge with the dark floor.
3. **Values close to the floor's.** The split tone pulls every shaded colour toward the same
   blue-grey, characters included (moderate; left alone, it is the level's grade).
4. **The rim.** `RimFloor` is the same in sun and shade, so it is not why shade looks worse,
   only too weak to rescue it.

**How shipped games handle it** (read for this; the links are the sources):

- Team Fortress 2, "Illustrative Rendering in Team Fortress 2" (Mitchell, Francke, Eng, 2007):
  half-Lambert, a warped ramp, an ambient cube for the indirect term and a dedicated rim from the
  ambient, so a character in shade keeps a shape and an edge.
  https://www.cs.princeton.edu/courses/archive/fall07/cos597B/papers/mitchell-team-fortress.pdf
- Guilty Gear Xrd, GDC 2015 (Motomura): a light vector per character, independent of the scene's
  sun, and a per-vertex shade threshold; the shading is art-directed, not physical.
  https://gdcvault.com/play/1022031/GuiltyGearXrd-s-Art-Style-The
- Valorant, "Shaders and gameplay clarity" (Riot): characters' darkness is clamped, gradients
  never go black, an up-biased fresnel rim; readability first.
  https://www.riotgames.com/en/news/valorant-shaders-and-gameplay-clarity
- Genshin Impact, Unity Dojo 2021 (miHoYo): capsule AO for characters on the ground, because
  without it characters in shadow look like they float.
  https://www.docswell.com/s/UnityJapan/KWRPQ5-210617-unity-dojo20211mihoyozhenzhongyi
- Unreal Engine capsule shadows: meant for indirectly lit areas, a minimum visibility, about
  0.29 ms for one character and 0.05 ms per extra one in their test.
  https://dev.epicgames.com/documentation/en-us/unreal-engine/capsule-shadows-overview-in-unreal-engine
- The Last of Us (Iwanicki, SIGGRAPH 2013): sphere and ellipsoid occluders for character ambient
  occlusion; without them characters looked like "a sticker slapped on the screen".
  https://history.siggraph.org/learning/lighting-technology-of-the-last-of-us-by-iwanicki
- Source's blob shadows straight down, up to 32, drawn in shade too (`clientshadowmgr.cpp`):
  https://raw.githubusercontent.com/ValveSoftware/source-sdk-2013/master/src/game/client/clientshadowmgr.cpp
- Screen-space contact shadows (Unreal, Bend Studio, Panos Karabelas) fix small gaps under a lit
  character's feet, but trace toward the sun: in shade there is nothing for them to add.
  https://dev.epicgames.com/documentation/en-us/unreal-engine/contact-shadows-in-unreal-engine ,
  https://www.bendstudio.com/blog/inside-bend-screen-space-shadows/

**What was built**, two parts, characters only, the world's grade untouched:

- **Shade form** (`Environment3D.ShadeForm*`, `lighting3d.hlsli` `env_character_shade` and
  `env_surface_shade_ao`; lit3d_skinned and lit3d_textured, the draws with `draw_rim` > 0). Each
  pixel of a character tests the sun's shadow map once (`env_sun_visible_at`: one 2 x 2 gather of
  the right cascade, blended bilinearly) at a point `ShadeReach` metres toward the sun: past the
  character's own body, which casts into the same map, so only another caster's shadow counts.
  Where it stands in shadow a second light takes the sun's place: from the sun's side lifted
  `ShadeFormLift` (0.35) toward straight up, in the sky's ambient colour warmed `ShadeFormWarmth`
  (0.35) toward the sun's, `ShadeFormStrength` (0.45) of it, continuous like the sun and only
  where the sun's own light isn't. A shaded character keeps
  its form and its lit side faces where the light comes from; it stays well darker and cooler
  than one in the sun, and the line where the shadow crosses a body still shows (the test is per
  pixel). `Shapes3D.ShadeReach` (`Lit3DParams.Surface.y`) sets the reach per draw (0: the
  environment's `ShadeFormReach`, 1.2 m); a body's width plus 0.4 m
  does well (0.9 for a person, 1.5 for one twice as wide). The rim is unchanged. This is
  the Guilty Gear / TF2 idea (a character's light is not the scene's sun) limited to where the
  sun is gone.
- **Contact shadows** (`CapsuleShadows3D`, off by default, `lighting3d.hlsli` `env_capsule_occlusion`; the world:
  lit3d and lit3d_textured with `draw_rim` 0). A game adds its capsules (a segment and a radius)
  every frame: best one a shoe, as one for the whole body reads as a round blob under it. The nearest 64 within `FadeEnd` (40 m, faded from
  `FadeStart` 30 m) go to the shaders as the `capsules` uniform (`b3`, Metal `buffer(3)`). Each
  is a sphere at the closest point of its segment, its occlusion about (r / d)^2 times the
  cosine to it, windowed to zero at `Reach` radii (4), scaled by `Strength` (1.6). It darkens the
  ambient, and direct light by `LitShare` (0) of it. For shoes 4.5, 0.75 and 0.6 do well: a small dark place
  under a sole that stands, gone as the foot lifts. It lies on whatever is near (floor, stairs, a slope, the wall beside), never
  overhangs a ledge (the floor below is far from the capsule), and characters don't receive it.
  The CPU marks for each capsule the square metres of the ground plan its reach touches
  (`CapsuleShadows3D.Mark`: 32 x 32 of them, over and over across the world, a 64-bit mask each), and a pixel
  visits only the capsules of the one it lies in: found from its place alone, and nearly always empty. The capsules are the game's: each sole as it is drawn, heel to
  tip, does well (not one's own in first person).
- **A level's gloss** (`Shapes3D.LevelGloss`, `lit3d`): lacquer on the walls below `LevelUpper`'s height. Along
  them one sees three plain colours (floor, level, above) more the flatter one looks, and banks of lamps as soft
  upright streaks (`lamp_gleam`). No picture is drawn again, so it costs next to nothing. Off without a strength.

Cost, Release at 1600 x 900, 4x MSAA, 31 characters in a room (frozen, fixed view; GPU means of
three 120-frame A/B pairs): 0.571 ms off, 0.621 ms on (+0.05 ms): the level pass +0.034 ms
(contact shadows), objects +0.013 ms. Untiled, the capsules cost +0.35 ms.

**Rejected**: brightening the shade or regrading the level (it changes the whole picture for the
characters' sake); a blob decal under each character (Decals3D is projected and would work on steps,
but doubles up under the sun's shadow and is a flat sticker); screen-space contact shadows (a sun
trace: nothing in shade); a shade-only rim from the ambient (TF2's; the rim already reads,
the form was what was missing); a depth prepass for real screen-space AO on characters (bigger:
a new pass over every opaque draw, ~0.2-0.4 ms, for a softer and less controllable result).

### No baked ambient occlusion

There is none on the vertices. Imported meshes, skinned
meshes and levels carry open vertices (colour alpha 1, which the lit shaders no longer read as
occlusion); `occ` starts at 1 and only the capsule contact shadows and the SSAO above lower it.
`lit3d`'s `Lit3DParams.Surface.x` still marks a mesh draw (`Shapes3D.Mesh`: mesh assets and the
level), whose output alpha is 1, since immediate shapes use the vertex alpha for blending.

## 3D VFX

Authored 3D particle effects: `.vfx3d` text files in Unity's Particle System vocabulary
(modules, setting names and defaults), imported to `Vfx3D` assets (`VFX3`, version 2,
registered by `Graphics3DModule.RegisterAssetTypes()`). **The format, every keyword, its
default and the runtime API are in [docs/Vfx3D.md](../../docs/Vfx3D.md).**

- `Vfx/Vfx3D.cs`: the asset: blittable `VfxEmitter3D` structs (start values, module settings,
  bursts, sub-emitters, curve/color slots) plus asset-wide sampled curve (64) and gradient (64)
  tables, texture and mesh names. Written by the editor's `Vfx3DSource.Bake`.
- `Vfx/VfxWorld3D*.cs`: simulation and drawing with fixed pools (particles, emitter runs,
  playing effects, trails); no managed allocation after the first `Draw`. World or local
  simulation, birth/death sub-emitters, trails and ribbons, billboard / stretched / horizontal /
  vertical / mesh rendering, flipbooks. `VfxMath3D`: curves, noise, shapes, hashing.
- `Vfx/VfxSystem3D.cs`: the static facade over one `VfxWorld3D` (`Init`, `Play`, `PlayFacing`,
  `SetTransform`, `Stop`, `Kill`, `Clear`, `Update`, `Draw`, `Shutdown`).
- `assets/shader/vfx3d.hlsl`: instanced particles and trail strips, unlit or lit with
  `lighting3d.hlsli` (environment, point lights), fogged and graded. Include this extension's
  assets directory in the editor sources so `vfx3d` and `restore_scene_depth` import. Before
  drawing, VFX restore the opaque scene depth if post-processing replaced it (water
  compositing), so particles stay occluded.

```csharp
VfxSystem3D.Init(vfx3dShader);
var h = VfxSystem3D.PlayFacing(sparks, hitPoint, hitNormal);
VfxSystem3D.Update(Time.DeltaTime);                       // once a frame
VfxSystem3D.Draw(VfxView3D.From(view, projection));       // after opaque geometry
VfxSystem3D.Shutdown();                                   // before graphics shutdown
```

### What swings

`Swing3D` turns bones that no clip moves, hair, a tail, a hem, by physics after the rest of the pose is done
(`Animation/Swing3D.cs`). Its numbers may stand in the `.mesh` (`swing`, [MeshFormat.md](../../docs/MeshFormat.md) "Swing"):
`SwingRig.Authored(mesh)` is the rig they make, null for a mesh that has none; a game may still build one row by row
(`SwingRig.Of`, `Add`, `AddBody`). In the asset: the optional `SWNG` chunk (`SwingData.cs`, `SkinnedMesh.Swing`).

### Effects a mesh carries

A `.mesh` names the effects it carries (`effects { effect wisp "x.vfx3d" socket=effect }`,
[MeshFormat.md](../../docs/MeshFormat.md) "Effects"); `Mesh.Effects` and
`SkinnedMesh.Effects` hold them as `MeshEffect` records (name, Vfx3D asset name, joint or -1, a
frame relative to that joint, the prop it came through or -1), from an optional `EFCT` chunk.
A level's placed meshes' effects are `Level3D.Effects` (`LevelEffect`: name, asset, transform).

- `MeshEffect.cs`: the record and its chunk; `Resolve` finds the `Vfx3D` (by name, once).
  `Auto` false: a manual effect (`auto=#false`), never started by the player nor placed in a
  level; its user finds it (`Mesh.FindEffect` / `SkinnedMesh.FindEffect`, a prop's as
  `<prop>/<effect>`), takes its frame (`FrameIn(model)`, or `FrameIn(skinned, model,
  jointWorld, out frame)`) and plays the resolved effect there itself, or keeps it alive through
  a `MeshEffectPlayer3D` with `UpdateManual(key, owner, index, effect, frame)` (every frame it
  should play, at the frame given; `EndFrame` stops it when not updated, `Kill` at once).
- `MeshEffectPlayer3D.cs`: keeps drawn instances' effects alive, a fixed table, no allocation
  after the constructor. Where a host draws a mesh it calls `Update(key, mesh, model)` (a static
  mesh: `Local * model`) or `Update(key, skinned, model, jointWorld, drawnProps)` (a rigged one:
  `Local * jointWorld[joint] * model`, joint -1 through `RootTransform`), with a key that stays
  the same while the instance does (an entity number); once a frame `EndFrame` stops the
  effects of the instances not updated (they stop emitting, what is alive plays out);
  `EndFrame(kill: true)` (a host where not updated means hidden: an editor's eye) ends them at
  once, particles and trails too, and `Kill(key, mesh, index)` ends one so; either forgets it, so
  the next `Update` plays it fresh. Looping
  effects follow the instance; a one-shot plays once each time it appears, a manual one never (`ReplayOneShots`, the
  editor's, plays it again when it ends). A prop's effect plays only when its bit is set in
  `drawnProps` (`NoProps`, `AllProps`). Counters: `Count`, `Playing`, `Started`, `Stopped`, `Killed`,
  `Dropped` (the table or the world's pools full: tried again after `RetryFrames`), `Missing` (no
  such asset loaded).

```csharp
fx.Update(entity, barrelMesh, world);                                // where it is drawn
fx.Update(entity, kit, place, jointWorld, MeshEffectPlayer3D.NoProps);
fx.EndFrame();                                                       // then VfxSystem3D.Update
```

The core 2D VFX system (`src/NoZ.Engine/Vfx`, `.vfx`) is separate and unchanged.
