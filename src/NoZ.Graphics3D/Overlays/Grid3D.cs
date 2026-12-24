//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An editor's grid as a shader on a plane (the grid3d shader in assets/graphics3d/shader),
//  Blender's overlay grid: one quad over the grid's square, the lines drawn per pixel from the
//  plane's coordinates, antialiased at a constant width in pixels; levels of lines (spacing x
//  subdivision^k) fade in and out with their spacing on screen, so finer ones show close up and
//  coarser ones far away and the density on screen stays even, the next level's lines stronger
//  (major) over the finest shown; the axes through the centre in
//  their colours; fading toward the square's edge and where the plane is seen edge-on.
//  Depth-tested against the scene, pulled toward the eye like the other overlays (Overlay3D.cs),
//  in any plane (U, V): the editor's floor, or in an orthographic view along an axis the plane
//  through the centre across that axis (Blender's), so geometry in front hides it.
//
//      Graphics.SetShader(grid3d); Graphics.SetBlendMode(BlendMode.Alpha);
//      Grid3D.Draw(parameters, viewProjection);
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct GridParams3D
{
    public OverlayView3D View;
    public Vector4 Center;      // xyz: the centre; w: half the extent (m)
    public Vector4 U;           // xyz: the plane's first axis (unit); w: the line spacing (m)
    public Vector4 V;           // xyz: its second axis (unit); w: where the edge fade begins (share of the half extent)
    public Vector4 Lines;       // x: line width, y: axis width (pixels); z: unused; w: facing where lines are whole
    public Vector4 Levels;      // x: subdivision; y / z: pixels apart where a level starts to show / is whole; w: finest level
    public Vector4 LineColor;
    public Vector4 AxisUColor;  // the axis along U (through the centre)
    public Vector4 AxisVColor;  // the axis along V
    public Vector4 Shade;       // x: a major line's alpha over the line colour's (a level's lines are major once the level under them shows); y / z: the lines' scroll along U / V (m; the axes and the square stay)

    public const float DefaultSubdivision = 10f;
    public const float DefaultLevelStartPixels = 8f;
    public const float DefaultLevelWholePixels = 40f;
    public const float DefaultFinestLevel = -3f;
    public const float DefaultWholeFacing = 0.12f;
    public const float DefaultMajorStrength = 1.8f;
}

public static class Grid3D
{
    public const string ShaderName = "grid3d";

    // With the caller's shader (grid3d), blend mode and layer.
    public static void Draw(in GridParams3D parameters, in Matrix4x4 viewProjection, ushort order = 0)
    {
        if (parameters.Center.W <= 0f || parameters.U.W <= 0f) return;
        Graphics.SetDrawParameters(parameters);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(Overlay3D.Quad);
        Graphics.DrawElements(Overlay3D.QuadIndexCount, 0, order);
    }
}
