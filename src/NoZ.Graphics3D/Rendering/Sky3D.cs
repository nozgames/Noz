//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level sky: one full-screen triangle with this extension's sky3d shader, drawn before
//  the world (the shader neither tests nor writes depth, so whatever is drawn after covers
//  it). Its colors come from the environment (Environment3D); with no environment, or the sky
//  toggled off, nothing is drawn and the clear color shows as before.
//
//  Frame use, in the depth-enabled scene pass, first thing after Shapes3D.Begin (whose End
//  restores the 2D camera):
//      Sky3D.Draw(viewProjection);
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static class Sky3D
{
    public const string ShaderName = "sky3d";

    [StructLayout(LayoutKind.Sequential)]
    private struct SkyParams
    {
        public Matrix4x4 InverseViewProjection;
    }

    private static Shader? _shader;
    private static RenderMesh _mesh;
    private static int _lightSlot = -1;

    public static bool IsInitialized => _shader != null && _mesh.Handle != nuint.Zero;

    // After the graphics driver is up; shader: the loaded sky3d shader (not owned).
    public static void Init(Shader? shader)
    {
        Shutdown();
        if (shader == null) return;
        _shader = shader;
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.None, PipelineTarget.Scene);
        _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
        ReadOnlySpan<MeshVertex3D> vertices =
        [
            new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
        ];
        ReadOnlySpan<uint> indices = [0u, 1u, 2u];
        _mesh = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "Sky3D", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_mesh, vertices, indices);
    }

    public static void Shutdown()
    {
        if (_mesh.Handle != nuint.Zero)
            Graphics.DestroyMesh(_mesh);
        _mesh = default;
        _shader = null;
        _lightSlot = -1;
    }

    public static void Draw(in Matrix4x4 viewProjection)
    {
        if (!IsInitialized || !Environment3D.DrawsSky)
            return;
        if (!Matrix4x4.Invert(viewProjection, out var inverse))
            return;

        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader!);
            Graphics.SetBlendMode(BlendMode.None);
            if (_lightSlot >= 0)
            {
                Graphics.SetTexture(Lights3D.Texture != nuint.Zero ? Lights3D.Texture : ((ITexture)Graphics.WhiteTexture).Handle, _lightSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _lightSlot);
            }
            Graphics.SetDrawParameters(new SkyParams { InverseViewProjection = inverse });
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_mesh);
            Graphics.DrawElements(3);
        }
    }
}
