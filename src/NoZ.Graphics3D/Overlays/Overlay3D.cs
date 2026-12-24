//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the overlay shaders share (line3d, point3d, grid3d, in assets/graphics3d/shader, with
//  overlay3d.hlsli / .metali): overlays an editor draws in its 3D pass over the shaded scene,
//  depth-tested against it, at sizes in pixels (lines, dots, a grid).
//
//    OverlayView3D   the view as they need it: the render target's size, the eye and the view
//                    direction, how big a pixel is in the world, and the depth mode. Depth-tested
//                    overlays are pulled toward the eye by DepthOffsetPixels of the view's pixels
//                    at their depth (Blender's overlay offset): an edge or a dot on a surface is
//                    drawn over it (no z-fighting) and one behind it stays hidden. The pull runs
//                    along the eye ray, so the overlay keeps its pixel on screen. SeeThrough draws
//                    them over everything: their depth is the near plane's. Fade takes a share of
//                    their alpha away: an editor's X-ray draws overlays twice, tested as usual and
//                    again where the scene hides them (Graphics.SetDepthMode(DepthMode.Behind))
//                    with a fade, so what is behind a surface shows dimmer (Blender's X-ray).
//    Overlay3D.Quad  the shared corner quad (four OverlayCorner3D, -1..1) the overlay shaders
//                    stretch on screen: a segment (x: which end, y: which side), a dot, the grid.
//
//  The shaders test depth without writing it (depth_read_only): overlays never hide each other
//  or what is drawn after them. An instance whose size (a segment's width, a dot's diameter) is
//  negative is hidden: neither drawn nor picked (a mesh editor's hidden elements).
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct OverlayView3D
{
    public Vector4 Viewport;    // xy: the render target's size in pixels; z: size in pixels (a line's width, a dot's diameter); w: 1 see-through
    public Vector4 Eye;         // xyz: the camera; w: 1 perspective, 0 orthographic
    public Vector4 Forward;     // xyz: where the camera looks (unit); w: world size of a pixel, per metre of depth in perspective
    public Vector4 Depth;       // x: depth offset in pixels toward the eye; y: fade (alpha taken away, 0..1)

    public const float DefaultDepthOffsetPixels = 4f;

    // pixelScale: the world size of one target pixel, at one metre of depth in perspective (it
    // grows with the depth) or anywhere in orthographic.
    public static OverlayView3D Create(Vector2 targetPixels, Vector3 eye, Vector3 forward, bool perspective, float pixelScale,
        float depthOffsetPixels = DefaultDepthOffsetPixels, bool seeThrough = false) => new()
    {
        Viewport = new Vector4(MathF.Max(targetPixels.X, 1f), MathF.Max(targetPixels.Y, 1f), 1f, seeThrough ? 1f : 0f),
        Eye = new Vector4(eye, perspective ? 1f : 0f),
        Forward = new Vector4(Vector3.Normalize(forward), pixelScale),
        Depth = new Vector4(depthOffsetPixels, 0f, 0f, 0f),
    };

    public bool SeeThrough
    {
        readonly get => Viewport.W > 0.5f;
        set => Viewport.W = value ? 1f : 0f;
    }

    public float DepthOffsetPixels
    {
        readonly get => Depth.X;
        set => Depth.X = value;
    }

    // The share of the overlays' alpha taken away (0: as they are, 1: gone).
    public float Fade
    {
        readonly get => Depth.Y;
        set => Depth.Y = Math.Clamp(value, 0f, 1f);
    }

    // This view with a fade.
    public readonly OverlayView3D WithFade(float fade)
    {
        var view = this;
        view.Fade = fade;
        return view;
    }

    // This view with a size in pixels (a line's width, a dot's diameter).
    public readonly OverlayView3D WithSize(float pixels)
    {
        var view = this;
        view.Viewport.Z = pixels;
        return view;
    }

    // The world size of a pixel at a point (what the shaders compute).
    public readonly float PixelSize(Vector3 at) =>
        Eye.W > 0.5f ? Forward.W * MathF.Max(Vector3.Dot(at - new Vector3(Eye.X, Eye.Y, Eye.Z), new Vector3(Forward.X, Forward.Y, Forward.Z)), 0f) : Forward.W;
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct OverlayCorner3D(float x, float y) : IVertex
{
    public readonly Vector2 Corner = new(x, y);

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<OverlayCorner3D>(),
        Attributes = [new VertexAttribute(0, 2, VertexAttribType.Float, 0)],
    };
}

public static class Overlay3D
{
    public const int QuadIndexCount = 6;

    private static RenderMesh _quad;

    // The corner quad: (-1, -1), (1, -1), (1, 1), (-1, 1), two triangles.
    public static RenderMesh Quad
    {
        get
        {
            if (_quad.Handle != nuint.Zero) return _quad;
            ReadOnlySpan<OverlayCorner3D> corners = [new(-1f, -1f), new(1f, -1f), new(1f, 1f), new(-1f, 1f)];
            ReadOnlySpan<uint> indices = [0u, 1u, 2u, 0u, 2u, 3u];
            _quad = Graphics.CreateMesh<OverlayCorner3D>(4, 6, BufferUsage.Static, "Overlay3D quad", MeshIndexFormat.UInt32);
            Graphics.UpdateMesh(_quad, corners, indices);
            return _quad;
        }
    }
}
