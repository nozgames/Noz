//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Solid shading (the solid3d shader in assets/graphics3d/shader), Blender's Solid viewport
//  mode: a mesh in one flat colour under studio lights that turn with the camera, no textures
//  and no level environment, so its form reads clearly. SolidParams3D.Studio places the lights
//  from the camera's basis; Draw submits a mesh with them (solid3d bound by the caller).
//  Transparency (0: opaque) is the alpha it gives away: an editor's X-ray draws it alpha blended.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// solid3d's draw parameters: after projection and time in its globals (byte 80).
[StructLayout(LayoutKind.Sequential)]
public struct SolidParams3D
{
    public Matrix4x4 NormalToWorld;
    public Matrix4x4 Model;
    public Vector4 BaseColor;       // rgb; a: specular strength
    public Vector4 KeyLight;        // xyz: direction the light travels (world); w: intensity
    public Vector4 FillLight;
    public Vector4 BackLight;
    public Vector4 AmbientUp;       // rgb: ambient from the view's up
    public Vector4 AmbientDown;     // rgb: ambient from below
    public Vector4 ViewUp;          // xyz
    public Vector4 Eye;             // xyz: the camera; w: 1 perspective, 0 orthographic
    public Vector4 ViewForward;     // xyz: where the camera looks
    public Vector4 Transparency;    // x: how see-through (0 opaque; X-ray: 1 - its alpha); yzw: unused

    // Blender's Solid default: a light grey surface. The lights from the camera's right, up and
    // forward (world, unit length): the key from above the viewer's left, the fill from the right,
    // the back light from behind the subject.
    public static readonly Color DefaultColor = new(0.8f, 0.8f, 0.8f, 1f);

    public static SolidParams3D Studio(in Vector3 eye, in Vector3 forward, in Vector3 right, in Vector3 up, bool perspective) =>
        Studio(eye, forward, right, up, perspective, DefaultColor);

    public static SolidParams3D Studio(in Vector3 eye, in Vector3 forward, in Vector3 right, in Vector3 up, bool perspective, Color color)
    {
        var toViewer = -forward;
        static Vector4 Light(Vector3 from, float intensity) => new(-Vector3.Normalize(from), intensity);
        return new SolidParams3D
        {
            NormalToWorld = Matrix4x4.Identity,
            Model = Matrix4x4.Identity,
            BaseColor = new Vector4(color.R, color.G, color.B, 0.10f),
            KeyLight = Light(-right * 0.55f + up * 0.75f + toViewer * 0.6f, 0.62f),
            FillLight = Light(right * 0.85f + up * 0.05f + toViewer * 0.5f, 0.24f),
            BackLight = Light(up * 0.45f + forward * 1f + right * 0.25f, 0.30f),
            AmbientUp = new Vector4(0.42f, 0.42f, 0.44f, 0f),
            AmbientDown = new Vector4(0.22f, 0.22f, 0.23f, 0f),
            ViewUp = new Vector4(up, 0f),
            Eye = new Vector4(eye, perspective ? 1f : 0f),
            ViewForward = new Vector4(forward, 0f),
        };
    }

    // A mesh with these lights (solid3d bound by the caller), transformed by model.
    public void Draw(Mesh mesh, in Matrix4x4 model, in Matrix4x4 viewProjection, ushort order = 0)
    {
        if (mesh.RenderMesh.Handle == nuint.Zero || mesh.Indices.Length == 0) return;
        Draw(mesh.RenderMesh, mesh.Indices.Length, 0, model, viewProjection, order);
    }

    // Any MeshVertex3D triangles: a range of a mesh's indices.
    public void Draw(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, in Matrix4x4 viewProjection, ushort order = 0)
    {
        if (mesh.Handle == nuint.Zero || indexCount <= 0) return;
        if (!Matrix4x4.Invert(model, out var inverse))
            throw new ArgumentException("The model transform must be invertible.", nameof(model));
        var parameters = this;
        parameters.NormalToWorld = Matrix4x4.Transpose(inverse);
        parameters.Model = model;
        Graphics.SetDrawParameters(parameters);
        Graphics.SetViewProjection(model * viewProjection);
        Graphics.SetMesh(mesh);
        Graphics.DrawElements(indexCount, firstIndex, order);
    }
}
