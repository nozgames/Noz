# shadercheck

Every `X.hlsl` has a hand-written `X.metal` beside it. This holds the two against each other and, on a Mac, compiles the `.metal`.

```
dotnet run --project src/noz/tools/shaders                    every shader under the working directory
dotnet run --project src/noz/tools/shaders assets/shader      only of these folders
```

- **Anywhere** (`src/NoZ.Editor.Import/Shaders/ShaderTwin.cs`, about a second): the functions, each texture, sampler and buffer at the
  number the `.hlsl` declares, each parameter at its byte, the vertex inputs, what the fragment function writes, and constants both have
  under one name (`VOLUME_TILES`, `VolumeTiles`). The contract is in `src/NoZ.Metal/README.md`. The engine's own shaders are held by the
  test `ShaderTwinTests`, a game's by its import too, which warns.
- **On a Mac** also compiled as the driver does it when a shader loads, with fast math (its default) and with safe (`NOZ_METAL_SAFE_MATH=1`)
  side by side, and for each a pipeline made of each vertex function with the fragment's.
  Nothing has to be installed but .NET.

Not checked: that both compute the same. Compare pictures for that. Exit code 1 when a shader failed.
