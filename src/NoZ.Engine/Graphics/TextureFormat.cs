//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public enum TextureFormat : byte
{
    RGBA8 = 0,
    RGB8 = 1,
    R8 = 2,
    RG8 = 3,
    RGBA32F = 4,
    BGRA8 = 5,
    RGBA16F = 6,
    // Two floats a texel: numbers a shader reads with textureLoad, not colours.
    RG32F = 7,
    // Render textures only: depth alone, no colour (a shadow map). The render texture's own
    // handle samples the depth (0 near .. 1 far) as a TextureDepth binding.
    Depth32F = 8,
    // One unsigned integer a texel, not a colour: render textures that hold ids (a selection
    // pass's element ids, read back with Graphics.ReadRenderTextureAsync). Drawn with blending off.
    R32UInt = 9,
}

public enum TextureFilter : byte
{
    Point = 0,
    Linear = 1,
}

public enum TextureClamp : byte
{
    Repeat = 0,
    Clamp = 1,
}
