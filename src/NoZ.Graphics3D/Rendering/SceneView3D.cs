//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A second view of the frame's world into a render texture (a scope's magnified picture), from
//  the same place as the scene's camera, looking where the caller says (its own projection with
//  the scene's view matrix: a narrower field of view, another centre), and a lens that shows it.
//
//  Nothing in the world is drawn twice on the CPU: the scene's draws recorded between Mark and
//  EndMark (several ranges a frame) are recorded again into the view's pass by
//  Graphics.RedrawScene, their projections changed from the scene's to the view's. The frame
//  then has them twice on the GPU, once for the scene and once for the view. What the caller
//  draws for the view itself goes between Begin and End: the sky (Sky3D.Draw with the view's
//  matrix: it reads its own inverse), particles (drawn for the view's camera; no soft particles,
//  they would read the scene's depth). The view's lit draws keep the frame's environment (its
//  lights, sun shadows and shafts are found through the scene's camera, from where a pixel is
//  in the world, so they are the same there) but not the screen-space occlusion from what moves
//  (Ssao3D: the scene's screen), turned off for the pass by a uniform override.
//
//    SetSize(size, samples)              the target (size x size, the scene's format, depth):
//                                        made when missing or changed (allocates: once)
//    Mark() ... EndMark()                around the scene draws the view shows, each frame
//    Begin(clear[, viewSize]) ... Redraw(scene, view) ... End()
//                                        the view's pass; after the frame's shadow map pass
//                                        (Shadows3D.Render), so it reads this frame's. viewSize
//                                        (pixels, below the target's size): the picture is drawn
//                                        smaller, into the target's top-left viewSize x viewSize
//                                        (fewer pixels to fill; no new target), and ViewShare
//                                        says how much of the target it fills
//    DrawLens(mesh, first, count, model, viewProjection, lens)
//                                        faces of a mesh showing the target, mapped by where
//                                        they are on the screen (view_lens3d.hlsl)
//
//  The surround: the world round a scope, softened (view_surround3d.hlsl). The same marked draws
//  again, with the scene's own projection, into a small target of its own (a share of the
//  scene's size), blurred there into a second one, and laid over the scene, smooth, in front of
//  the world and behind what is drawn in front of a depth (a view model's squeezed range):
//    SetSurroundSize(width, height, samples)   both targets (made when missing or changed)
//    BeginSurround(clear) ... Redraw(scene, scene) ... End()
//    DrawSurround(look, order)                 in the scene pass, in the current sort group at
//                                              order: the blur pass (before the scene pass) and
//                                              the full-screen draw
//
//  Allocates nothing per frame.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

// The surround's look (view_surround3d.hlsl's parameters, onto the scene).
public struct ViewSurround3D
{
    public float Alpha;             // how much of the softened picture covers the scene (0 none)
    public float Spacing;           // the blur's taps apart, in the small target's texels
    public Vector2 GlassCentre;     // the glass left clear (pixels of the scene)
    public float GlassRadius;       // (pixels; 0 none)
    public float EdgeFrom;          // the softening starts at this share of the glass's radius
    public float EdgeTo;            // and is whole from this share
    public float Depth;             // the depth it is drawn at (reversed Z): only over what lies behind it
}

// The lens's look (view_lens3d.hlsl's parameters).
[StructLayout(LayoutKind.Sequential)]
public struct ViewLens3D
{
    public Vector4 Map;         // xy: the picture's centre on the target (pixels); z: picture widths a pixel (1 / its diameter in pixels); w: blur radius (picture widths, 0 sharp)
    public Vector4 Look;        // x: the picture's share (0 the bare glass); y: where the rim's shade starts (share of the lens's radius); z: its strength; w: the lens's radius (texture widths)
    public Vector4 Reticle;     // x: line half width, y: post half width, z: where the posts start (texture widths from the centre); w: opacity (0 none)
    public Vector4 Ink;         // rgb: the reticle's colour
    public Vector4 Glass;       // rgb: the glass without a picture; w: the share of the target the picture fills (SceneView3D.ViewShare)
    public Vector4 Haze;        // x: grey (0..1, the picture's colour taken out); y: the glass's sheen; z: its haze (toward a pale grey, 0..1); w: the target's texel (SceneView3D.Texel)
}

public static class SceneView3D
{
    public const int MaxRanges = 4;

    private static Shader? _lensShader;
    private static Shader? _surroundShader;
    private static int _lensSlot = -1;
    private static int _surroundSlot = -1;
    private static RenderTexture? _target;
    private static RenderTexture? _surround, _surroundBlur;
    private static RenderMesh _fill;

    // Mirrored by view_surround3d after its 80-byte header.
    [StructLayout(LayoutKind.Sequential)]
    private struct SurroundParams
    {
        public Vector4 Surround;    // xy: the source's texel; z: 0 blur, 1 onto the scene; w: the taps' spacing (texels) / the alpha
        public Vector4 Mask;        // xy: the glass's centre (pixels); z: its radius; w: the depth drawn at
        public Vector4 Edge;        // x, y: the softening from / whole at (shares of the glass's radius)
    }
    private static readonly int[] _from = new int[MaxRanges];
    private static readonly int[] _to = new int[MaxRanges];
    private static int _ranges;
    private static int _open = -1;
    private static long _frame = -1;
    private static bool _inPass;

    public static bool IsInitialized => _lensShader != null;
    public static RenderTexture? Target => _target;
    public static int Size => _target?.Width ?? 0;
    public static int Samples => _target?.SampleCount ?? 0;
    // A texel of the target (1 / its side), for the lens's smooth taps.
    public static float Texel => _target != null && _target.Width > 0 ? 1f / _target.Width : 0f;
    public static bool SurroundAvailable => _surroundShader != null && _surroundSlot >= 0;
    public static Vector2Int SurroundSize => _surround != null ? new Vector2Int(_surround.Width, _surround.Height) : default;
    // The picture's side in the last Begin (pixels), and its share of the target's side.
    public static int ViewSize { get; private set; }
    public static float ViewShare => _target != null && _target.Width > 0 ? ViewSize / (float)_target.Width : 1f;
    // The frame the view was last drawn in (Graphics.FrameRevision), and what it drew.
    public static long LastFrame { get; private set; } = -1;
    public static int LastDrawn { get; private set; }
    public static int LastSkipped { get; private set; }
    public static bool DrawnThisFrame => LastFrame == Graphics.FrameRevision;

    // After the graphics driver is up: lensShader is the loaded view_lens3d, surroundShader
    // view_surround3d (none: no surround) (not owned).
    public static void Init(Shader lensShader, Shader? surroundShader = null)
    {
        _lensShader = lensShader;
        _lensSlot = Shapes3D.FindTextureSlot(lensShader, "view_texture");
        _surroundShader = surroundShader;
        _surroundSlot = surroundShader != null ? Shapes3D.FindTextureSlot(surroundShader, "source") : -1;
        // Its targets are made like the scene's, so what is drawn in them needs none of its own.
        Graphics.PreparePipeline<MeshVertex3D>(lensShader, BlendMode.None, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex3D>(surroundShader, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        Graphics.PreparePipeline<MeshVertex3D>(surroundShader, BlendMode.Alpha, PipelineTarget.Scene, DepthMode.Visible);
        if (surroundShader != null && _fill.Handle == nuint.Zero)
        {
            ReadOnlySpan<MeshVertex3D> vertices =
            [
                new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
                new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
            ];
            ReadOnlySpan<uint> indices = [0u, 1u, 2u];
            _fill = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "SceneView3D", MeshIndexFormat.UInt32);
            Graphics.UpdateMesh(_fill, vertices, indices);
        }
    }

    public static void Shutdown()
    {
        _target?.Dispose();
        _target = null;
        _surround?.Dispose();
        _surroundBlur?.Dispose();
        _surround = _surroundBlur = null;
        if (_fill.Handle != nuint.Zero) Graphics.DestroyMesh(_fill);
        _fill = default;
        _lensShader = _surroundShader = null;
    }

    // The target, size x size with the scene's format and depth: true when it was made now
    // (allocates; a caller that counts allocations skips the frame).
    public static bool SetSize(int size, int samples)
    {
        size = Math.Max(16, size);
        samples = Math.Max(1, samples);
        if (_target != null && _target.Width == size && _target.SampleCount == samples)
            return false;
        _target?.Dispose();
        var format = Graphics.RenderConfig.HDR ? TextureFormat.RGBA16F : TextureFormat.BGRA8;
        _target = RenderTexture.Create(size, size, samples, format, "SceneView3D", depth: true);
        return true;
    }

    // The surround's targets, width x height (the scene's format; the first with depth and
    // samples): true when they were made now (allocates; a caller that counts allocations skips
    // the frame).
    public static bool SetSurroundSize(int width, int height, int samples)
    {
        width = Math.Max(16, width);
        height = Math.Max(16, height);
        samples = Math.Max(1, samples);
        if (_surround != null && _surround.Width == width && _surround.Height == height && _surround.SampleCount == samples)
            return false;
        _surround?.Dispose();
        _surroundBlur?.Dispose();
        var format = Graphics.RenderConfig.HDR ? TextureFormat.RGBA16F : TextureFormat.BGRA8;
        _surround = RenderTexture.Create(width, height, samples, format, "SceneView3D surround", depth: true);
        _surroundBlur = RenderTexture.Create(width, height, 1, format, "SceneView3D surround blur");
        return true;
    }

    private static void NewFrame()
    {
        if (_frame == Graphics.FrameRevision) return;
        _frame = Graphics.FrameRevision;
        _ranges = 0;
        _open = -1;
    }

    // The scene draws recorded from here (to EndMark) are in the view.
    public static void Mark()
    {
        NewFrame();
        _open = Graphics.DrawMark;
    }

    public static void EndMark()
    {
        NewFrame();
        if (_open < 0) return;
        if (_ranges < MaxRanges)
        {
            _from[_ranges] = _open;
            _to[_ranges] = Graphics.DrawMark;
            _ranges++;
        }
        _open = -1;
    }

    // The view's pass: into the target, cleared, with the frame's environment less its
    // screen-space occlusion; viewSize > 0 draws into its top-left viewSize square only. False
    // (nothing begun) without a target.
    public static bool Begin(Color clear, int viewSize = 0)
    {
        if (_target == null || _inPass)
            return false;
        Graphics.BeginPass(_target, clear);
        ViewSize = viewSize > 0 ? Math.Min(viewSize, _target.Width) : _target.Width;
        if (ViewSize < _target.Width)
            Graphics.SetViewport(0, 0, ViewSize, ViewSize);
        BeginView();
        return true;
    }

    // The surround's pass: into its first target, cleared, as Begin. False without one.
    public static bool BeginSurround(Color clear)
    {
        if (_surround == null || _inPass)
            return false;
        Graphics.BeginPass(_surround, clear);
        BeginView();
        return true;
    }

    private static void BeginView()
    {
        var environment = Environment3D.Constants;
        environment.Ssao.X = 0f;
        Graphics.OverrideUniform(Environment3D.UniformName, environment);
        _inPass = true;
    }

    // The marked scene draws again, their projections from sceneProjection to projection (both
    // with the scene's view matrix, row-vector). Returns the draws recorded.
    public static int Redraw(in Matrix4x4 sceneProjection, in Matrix4x4 projection)
    {
        NewFrame();
        if (!_inPass || !Matrix4x4.Invert(sceneProjection, out var inverse))
            return 0;
        var change = inverse * projection;
        var drawn = 0;
        var skipped = 0;
        for (var i = 0; i < _ranges; i++)
        {
            drawn += Graphics.RedrawScene(_from[i], _to[i], change);
            skipped += Graphics.LastRedrawSkipped;
        }
        LastDrawn = drawn;
        LastSkipped = skipped;
        return drawn;
    }

    public static void End()
    {
        if (!_inPass) return;
        _inPass = false;
        Graphics.EndPass();
        LastFrame = Graphics.FrameRevision;
    }

    // The surround drawn this frame (BeginSurround ... End), blurred and laid over the scene pass
    // in the current sort group at order, over what lies behind look.Depth only. Outside any
    // render texture pass.
    public static void DrawSurround(in ViewSurround3D look, ushort order)
    {
        if (_surroundShader == null || _surroundSlot < 0 || _surround == null || _surroundBlur == null || _fill.Handle == nuint.Zero || _inPass || look.Alpha <= 0f)
            return;
        var texel = new Vector2(1f / _surround.Width, 1f / _surround.Height);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_surroundShader);
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_fill);

            Graphics.BeginPass(_surroundBlur, Color.Black);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(_surround.Handle, _surroundSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _surroundSlot);
            Graphics.SetDrawParameters(new SurroundParams { Surround = new Vector4(texel, 0f, MathF.Max(look.Spacing, 0f)) });
            Graphics.DrawElements(3, 0);
            Graphics.EndPass();

            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetDepthMode(DepthMode.Visible);
            Graphics.SetTexture(_surroundBlur.Handle, _surroundSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _surroundSlot);
            Graphics.SetDrawParameters(new SurroundParams
            {
                Surround = new Vector4(texel, 1f, Math.Clamp(look.Alpha, 0f, 1f)),
                Mask = new Vector4(look.GlassCentre, MathF.Max(look.GlassRadius, 0f), look.Depth),
                Edge = new Vector4(look.EdgeFrom, MathF.Max(look.EdgeTo, look.EdgeFrom + 1e-3f), 0f, 0f),
            });
            Graphics.DrawElements(3, 0, order);
            Graphics.ClearDrawParameters();
        }
    }

    // indexCount indices of mesh from firstIndex at model, drawn opaque with viewProjection
    // (the caller's: a view model's), showing the target as lens says.
    public static void DrawLens(Mesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, in Matrix4x4 viewProjection, in ViewLens3D lens)
    {
        if (_lensShader == null || _target == null || _lensSlot < 0 || mesh.RenderMesh.Handle == nuint.Zero || indexCount <= 0)
            return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(_lensShader);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(_target, _lensSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _lensSlot);
            Graphics.SetDrawParameters(lens);
            Graphics.SetViewProjection(model * viewProjection);
            Graphics.SetMesh(mesh.RenderMesh);
            Graphics.DrawElements(indexCount, firstIndex);
        }
    }
}
