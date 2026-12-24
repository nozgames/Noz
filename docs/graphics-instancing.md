# The draw sort and instancing

## The draw sort

Every draw call records a command (`Graphics.*`, `src/NoZ.Engine/Graphics/`); at a flush they are sorted, joined into
batches and handed to the driver.

- **The order** (`DrawCommand.Compare`): first the pass (render textures in the order they were begun, then the scene),
  then the sort key, `Layer(12) | Group(16) | Order(16) | Index(16)` from the top (`Graphics.MakeSortKey`). Layer and
  group are state (`SortLayer`, `SortGroup`), order is the draw's own argument, index is its place among the frame's
  commands: draws alike in the rest keep the order they were made in.
- **Batches** (`Graphics.CreateBatches`): neighbours after the sort with the same state (shader, textures, blend, depth,
  mesh, globals ...) and with index ranges that follow on become one driver draw. So give things that share a shader the
  same order: another state between them splits the batch.
- **Nothing sorts by depth.** Blended draws go back to front only if the caller makes them so (the 3D effects do:
  [Vfx3D.md](Vfx3D.md)).
- **Limits** (`GraphicsConfig`): `MaxDrawCommands`, `MaxBatches`, `MaxGlobalSnapshots`, `MaxMeshes`, and the instances' below.

## Instanced draws

`Graphics.DrawElementsInstanced<T>` draws the selected indexed mesh once for each record of a span. It knows nothing of
scenes, materials, visibility or transforms: what a record means is the shader's business.

```csharp
// InstanceColor implements IVertex and describes a Vector4 at shader location 5.
Graphics.SetShader(shader);
Graphics.SetMesh(mesh);
Graphics.SetViewProjection(cameraMatrix);
Graphics.DrawElementsInstanced<InstanceColor>(indexCount, colors);
```

- **The shader** has `vs_instanced` and `fs_main` (an ordinary draw: `vs_main` and `fs_main`). Mesh attributes are in
  vertex buffer slot 0, the record's in slot 1; their locations must not collide. `T`'s descriptor stride is its size, a
  multiple of four bytes.
- **The span is copied** at the call: stack or scratch memory can be used again at once. Mesh, shader and textures must
  live until the frame's commands have run.
- **One call is one draw in the sort**, its records in the order given. Neighbouring calls with the same state, mesh and
  records that follow on share a driver draw.
- **The limit:** `MaxInstancesPerFrame` (65,536) records a frame for each record type, over every view. Past it the call
  throws; nothing is dropped in silence.
- **Memory:** pages of 256 records and more, doubling, kept until `Graphics.Shutdown`; each takes one of `MaxMeshes`. A
  page made in a playing frame is a hitch: `Graphics.ReserveInstances<T>(count)` makes the room at load.

**Records that stay:** `PersistentInstanceBuffer<T>` keeps them on the GPU and `Graphics.DrawElementsPersistent` draws a
range of them without a copy each frame (`Lines3D`, `Points3D`). Update it before its first draw of the frame. Past
`MaxPersistentInstancesPerFrame` the draw returns false.

**Drivers:** Direct3D 12, Metal (the records at buffer 29, read through `[[stage_in]]`) and the null driver, which
accepts the draws and shows nothing, have it. For another driver `Graphics.Driver.SupportsInstancing` is false until it
implements the instance calls of `IGraphicsDriver`, and the calls throw.
