//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A selection outline, Blender's object outline: the selected things drawn around in orange,
//  the active one lighter, at a width in pixels whatever their colour or size on screen.
//
//    OutlineBuffer3D   the mask: an R32UInt target the size of the view with its own depth.
//                      Begin clears it to 0; draw with select_face3d (FaceMesh3D.DrawSelect,
//                      the id base 0 and each corner's id its mark) everything that can hide
//                      the selection as 0 and the selected triangles as 1 (selected) or 2
//                      (active), all at their own depth, so a mark is only what is seen of
//                      them; End. Draw then puts the outline over the view with outline3d:
//                      a full-screen triangle (the view's, clip space) reading the mask, a band
//                      of the width outside each marked region (over the background and over
//                      what it lies on), the active one's colour where it meets a selected one.
//                      The mask is drawn in a render texture pass of this frame (before the
//                      scene, which reads it); nothing is read back.
//    OutlineParams3D   outline3d's draw parameters: the mask's size, the width, the colours.
//
//  The mask is drawn at one sample, so its edge steps a pixel at a time; the band's last pixel
//  fades by distance (between pixel centres), which smooths it.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct OutlineParams3D
{
    public Vector4 MaskSize;        // xy: the mask's size in texels; z: the width in texels
    public Vector4 SelectedColor;
    public Vector4 ActiveColor;

    public static OutlineParams3D Create(Vector2Int maskSize, float widthPixels, Color selected, Color active) => new()
    {
        MaskSize = new Vector4(maskSize.X, maskSize.Y, widthPixels, 0f),
        SelectedColor = new Vector4(selected.R, selected.G, selected.B, selected.A),
        ActiveColor = new Vector4(active.R, active.G, active.B, active.A),
    };
}

public static class Outline3D
{
    public const string ShaderName = "outline3d";
    public const int None = 0, Selected = 1, Active = 2;
    // The widest band outline3d draws (its MaxReach less the fading pixel).
    public const float MaxWidthPixels = 5.5f;

    // outline3d's mask, NOZ_TEXTURE2D_UINT(outline_mask, 1). A shader asset without it (exported
    // by an importer before that declaration) is never given the mask: the driver leaves the
    // binding as the last draw set it, and the outline is drawn around that texture's contents.
    public const uint MaskBinding = 1;
    public static bool HasMaskBinding(IReadOnlyList<ShaderBinding> bindings)
    {
        foreach (var binding in bindings)
            if (binding.Binding == MaskBinding && binding.Type == ShaderBindingType.Texture2DUnfilterable)
                return true;
        return false;
    }
}

public sealed class OutlineBuffer3D : IDisposable
{
    private RenderTexture? _target;
    private bool _inPass;

    public RenderTexture? Target => _target;
    public Vector2Int Size => _target != null ? new Vector2Int(_target.Width, _target.Height) : default;

    // The mask's pass at the view's size, cleared to 0; false for an empty view or while one is
    // open. Draw with the view's own projection (the target is the whole view).
    public bool Begin(Vector2Int viewPixels)
    {
        if (_inPass || viewPixels.X < 1 || viewPixels.Y < 1) return false;
        if (_target == null || _target.Width != viewPixels.X || _target.Height != viewPixels.Y)
        {
            _target?.Dispose();
            _target = RenderTexture.Create(viewPixels.X, viewPixels.Y, 1, TextureFormat.R32UInt, "OutlineBuffer3D", depth: true);
        }
        Graphics.BeginPass(_target, Color.Transparent);
        Graphics.SetBlendMode(BlendMode.None);
        _inPass = true;
        return true;
    }

    public void End()
    {
        if (!_inPass) return;
        Graphics.EndPass();
        _inPass = false;
    }

    // The outline over the view (the caller's layer and camera): outline3d on a full-screen
    // triangle (clip space), reading this frame's mask.
    public void Draw(Shader shader, RenderMesh fullScreenTriangle, float widthPixels, Color selected, Color active, ushort order = 0)
    {
        if (_target == null || _inPass || fullScreenTriangle.Handle == nuint.Zero) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.Alpha);
        Graphics.SetTexture(_target, 0);
        Graphics.SetTextureFilter(TextureFilter.Point, 0);
        Graphics.SetDrawParameters(OutlineParams3D.Create(Size, Math.Clamp(widthPixels, 0.5f, Outline3D.MaxWidthPixels), selected, active));
        Graphics.SetViewProjection(Matrix4x4.Identity);
        Graphics.SetMesh(fullScreenTriangle);
        Graphics.DrawElements(3, 0, order);
    }

    public void Dispose()
    {
        _target?.Dispose();
        _target = null;
    }
}
