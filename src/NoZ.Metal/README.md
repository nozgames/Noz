# NoZ.Metal: the Metal graphics driver (macOS)

`MetalGraphicsDriver` implements `IGraphicsDriver` on Apple's Metal, for macOS on Apple silicon.
It sits beside the Direct3D 12 driver (`src/NoZ.D3D12`), is laid out the same way file for
file, and draws the same frames: the same assets, the same engine calls and the same pixels
within MSAA and floating-point noise. A game picks it at startup when
`OperatingSystem.IsMacOS()` (`src/platform/desktop/Program.cs`). How to build, deploy and run the
game on a Mac: the game's `docs/mac.md` at the repo root.

## Files

| File | Contents |
|------|----------|
| `Metal.cs` | Hand-written bindings: `objc_msgSend` through `delegate* unmanaged` (one typed pointer per signature), selectors and classes looked up once, Metal objects as `nint`, the enum values used. No packages, in the style of `D3D12.cs`. The runtime itself is `../NoZ.Apple/ObjC.cs`. |
| `MetalGraphicsDriver.cs` | Device, queue, the window's `CAMetalLayer` (from `IMetalPlatform`), frames, staging ring, uploads, vsync. |
| `MetalGraphicsDriver.Resources.cs` | Meshes, instance streams, textures and texture arrays, render textures, uniform buffers, readback. |
| `MetalGraphicsDriver.Shaders.cs` | Libraries compiled from source, the binding plan per shader, pipeline states per variant. |
| `MetalGraphicsDriver.Draw.cs` | Draw state, draws, render passes, scene MSAA and resolve, `CopyPassDepth`. |
| `MetalGraphicsDriver.Stats.cs` | Counters for diagnostics (a game's `metal` diag command). |

The platform side is `IMetalPlatform` (`src/NoZ.Engine/Platform`): the macOS platform
(`src/NoZ.MacOS`, AppKit) makes its window's view on a `CAMetalLayer` and hands that layer
over. The driver never sees the window system. The Objective-C runtime both use (classes,
selectors, retain and release, pools, `objc_msgSend`) is one shared source,
`src/NoZ.Apple/ObjC.cs`, a project both use.

## Design

- **Frames.** Three frames in flight (`FrameCount`). Each frame slot has a 32 MB shared staging
  ring and a globals buffer of `MaxGlobalSnapshots` slots of 768 bytes: 80 bytes of globals
  (the projection and time) plus up to 512 bytes of draw parameters. A slot is reused once
  its command buffers have completed.
- **Uploads.** Mesh, texture and instance data is copied into the ring. A blit encoder in an
  uploads command buffer then copies it into private buffers and textures. That command buffer
  is committed before the frame's own, so every upload made for a frame lands before the frame
  draws. Data too large for the ring, such as a big texture at load, gets a temporary buffer of
  its own.
- **Depth.** Reversed-Z everywhere, as in D3D12: near 1, far 0, cleared to 0, Greater or
  GreaterEqual. Metal's clip space, viewport, scissor and texture row order are Direct3D's, so
  nothing is flipped.
- **Scene MSAA.** The scene is drawn into the driver's own multisampled color and Depth32Float
  targets (`SetSceneSampleCount`, 4x in a game). The color resolves into the window's drawable
  as the scene pass ends, through the store action, with no resolve shader. The drawable is
  asked for as late as possible. When there is none (no window, or the system gave none), the
  frame is drawn into an offscreen texture of the window's size. A change either way is logged
  once.
- **CopyPassDepth.** The driver ends the render encoder and resolves the depth so far into the
  single-sample `PassDepthCopyTexture`. When multisampled, that is an empty render pass with
  depth resolve filter Max, which keeps the nearest sample under reversed-Z. Single-sampled, it
  is a blit. A new encoder then loads the targets again with the same viewport and scissor.
  Render textures with depth resolve the same way. D3D12's `depth_resolve` shader has no Metal
  twin because the hardware resolve does the job.
- **Pipelines.** One `MTLRenderPipelineState` per (shader, blend mode, vertex layout, instance
  layout, sample count, color format, depth format). The vertex descriptor comes from the
  mesh's `VertexFormatDescriptor`. Depth-only passes such as shadow maps get no fragment stage.
  Depth-stencil states are kept per shader depth flags.
- **Shaders compile at load.** The shader asset (version 6) carries the HLSL's DXIL and the
  `.metal` source beside it, with includes inlined by the editor. Imported on a Mac (no DXC
  there: `Dxc.Available`) it carries an empty DXIL and the same source and bindings, which is all
  this driver reads; Windows' import exports such an asset again, and D3D12 refuses it by name. `ShaderCodeFormat` is
  `MetalSource`, so the engine passes the source to `CreateShader`, which compiles it with
  `newLibraryWithSource`. Fast math is on by default; `NOZ_METAL_SAFE_MATH=1` turns it
  off. A compile or pipeline failure is logged once and the shader's draws are dropped.
- **Zero allocations per frame.** State and pipeline caches are sized up front: a
  `Dictionary` with room for each shader's variants, fixed arrays of textures, meshes and
  buffers. Every frame's objects live in one autorelease pool, popped at the end of the frame.
  a game's `--alloc-check` passes on the Mac.

## The binding contract

The editor reads bindings from the `.hlsl` (`NOZ_*` declarations), never from the `.metal`, so
the `.metal` must use the same numbers:

| HLSL | Metal |
|------|-------|
| `NOZ_UNIFORM(globals, 0)` | `constant Globals& globals [[buffer(0)]]` (the 80-byte prefix, then the draw's parameters) |
| first other named uniform (b2) | `[[buffer(2)]]` |
| second named uniform (b3) | `[[buffer(3)]]` |
| `NOZ_TEXTURE2D(name, N)` / `_ARRAY` / `NOZ_TEXTURE_DEPTH` | `texture2d<float>` / `texture2d_array<float>` / `depth2d<float>` at `[[texture(N)]]` |
| `NOZ_SAMPLER(name, N)`, `NOZ_SAMPLER_COMPARISON(name, N)` | `sampler name [[sampler(N)]]` (the comparison one compares GreaterEqual, bilinear, 0 outside) |
| `: LOCn` vertex inputs | `[[stage_in]]` struct with `[[attribute(n)]]`; mesh vertices at buffer 30, per-instance stream at buffer 29 |
| entry points `vs_main`, `fs_main`, `vs_instanced` | the same names, as `vertex` / `fragment` functions |

The translation rules (cbuffer packing and `packed_float3`, matrix order, `Load` vs `read`,
`SV_Position.w`, intrinsics) are at the top of `assets/engine/shader/noz.metali`.
`lighting3d.metali` is the twin of `lighting3d.hlsli`. Every `X.hlsl` has a hand-written
`X.metal` beside it that does exactly the same thing. Change both together, re-import
(`editor import`, `./import.sh` on a Mac; the compiled shaders are imported output, not in git).

## Checking and debugging on a Mac

- `eng/mac/mac.sh shadercheck [files]` compiles every `.metal` there (or the given ones) as
  the driver does, with fast and safe math. It needs no game and no import.
- `NOZ_METAL_SOURCE=<folder>` makes the driver compile `<folder>/<name>.metal` (includes already
  inlined) in place of the asset's source, and logs it. This lets you try a shader change on
  the Mac without re-importing.
- `MTL_DEBUG_LAYER=1` (through `MAC_ENV` in `mac.sh run`) turns on Apple's API validation.
- A game's `metal` diag command reports:
  - the device
  - whether frames go to the window
  - draws, dropped draws by reason (unbound, empty scissor, failed pipeline)
  - depth copies made and skipped
  - frames presented and offscreen
  - draws per shader

## Differs from Direct3D 12

- No device-lost recovery: a Metal device isn't removed the way a D3D12 one is.
  `--test-device-removed` and `gpu_remove` do nothing here.
- Shaders are compiled from source when they load, at startup; DXIL is precompiled.
- Fast math is on by default. Results can differ from DXIL in the last bits; scene-region
  differences against Windows measured at 0.06 to 0.9 of 255 on average.
- Three frames in flight instead of two.
- The editor's window does not run on Metal; only the game and the editor's headless import do.
