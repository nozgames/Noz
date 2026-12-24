//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public enum BlendMode : byte
{
    None = 0,           // No blending (opaque)
    Alpha = 1,          // Standard alpha blend: src*srcA + dst*(1-srcA)
    Additive = 2,       // Additive: src*srcA + dst
    Multiply = 3,       // Multiply: src * dst
    Premultiplied = 4,  // Premultiplied alpha: src + dst*(1-srcA)
    Max = 5,            // Max: max(src, dst) per channel
    MaxAddAlpha = 6,    // rgb: max(src, dst); alpha: src + dst (a count of what was drawn there)
}

// A draw's depth over its shader's own (Graphics.SetDepthMode), so one shader can draw a mesh in
// more than one way (an editor's X-ray: a surface translucent, then its depth alone; overlays in
// front of the scene and again, faded, where the scene hides them). Reversed-Z: nearer is greater.
public enum DepthMode : byte
{
    Shader = 0,         // the shader's flags (depth, depth_less, depth_read_only)
    ReadOnly = 1,       // the shader's test, without writing (where the shader tests depth)
    Behind = 2,         // only where it is behind what the pass holds (Less), without writing
    Visible = 3,        // in front of the scene (GreaterEqual), no writes, even for a 2D shader
}
