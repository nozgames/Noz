//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

/// <summary>Mesh submission using the caller's current shader, textures, blend mode and layer.</summary>
public static class Graphics3D
{
    /// <summary>
    /// Draws an untransformed mesh with world-space normals.
    /// The caller owns the render pass and must restore the projection before drawing 2D UI.
    /// This deliberately does not choose materials, lighting or render targets.
    /// </summary>
    public static void Draw(Mesh mesh, in Matrix4x4 objectToClip, ushort order = 0)
        => Draw(mesh, Matrix4x4.Identity, objectToClip, order);

    /// <summary>Draws a transformed mesh with a per-draw inverse-transpose normal matrix.</summary>
    public static void Draw(Mesh mesh, in Matrix4x4 model, in Matrix4x4 viewProjection, ushort order = 0)
    {
        if (mesh.RenderMesh.Handle == nuint.Zero || mesh.Indices.Length == 0)
            return;

        SetTransform(model, viewProjection);
        Graphics.SetMesh(mesh.RenderMesh);
        Graphics.DrawElements(mesh.Indices.Length, order: order);
    }

    /// <summary>
    /// Sets transforms for mesh or raw indexed draws. Shaders append a mat4x4
    /// normal_to_world after projection/time in globals (byte offset 80), then
    /// model (byte offset 144) for world-space material sampling. Shaders that
    /// only use the normal matrix retain the same prefix layout.
    /// </summary>
    public static void SetTransform(in Matrix4x4 model, in Matrix4x4 viewProjection)
    {
        if (!Matrix4x4.Invert(model, out var inverseModel))
            throw new ArgumentException("The model transform must be invertible.", nameof(model));

        // System.Numerics uses row vectors. Raw matrix bytes are read as columns
        // by HLSL (column_major by default), so no additional transpose is needed during upload.
        var normalToWorld = Matrix4x4.Transpose(inverseModel);
        Graphics.SetDrawParameters(new MeshDraw(normalToWorld, model));
        Graphics.SetViewProjection(model * viewProjection);
    }

    // Depth is reversed-Z everywhere (the D3D12 driver): near maps to 1 and far to 0, depth
    // clears to 0 and the nearer fragment passes (Greater). With a float depth buffer that keeps
    // precision almost even over distance (a standard 0.05..500 m projection has 1-4 mm steps at
    // 30-60 m; reversed, well under 0.1 mm). Every projection drawn with is made reversed:
    // Perspective, or ReverseZ of any 0..1 projection (orthographic included).
    //
    // ReverseZ: clip depth z' = w - z, so the 0..1 projection's near plane lands on 1 and its far
    // plane on 0. Row-vector (System.Numerics) matrices.
    public static Matrix4x4 ReverseZ(in Matrix4x4 projection)
    {
        var m = projection;
        m.M13 = projection.M14 - projection.M13;
        m.M23 = projection.M24 - projection.M23;
        m.M33 = projection.M34 - projection.M33;
        m.M43 = projection.M44 - projection.M43;
        return m;
    }

    // A reversed-Z perspective projection (CreatePerspectiveFieldOfView's, then ReverseZ).
    public static Matrix4x4 Perspective(float fieldOfViewY, float aspect, float near, float far) =>
        ReverseZ(Matrix4x4.CreatePerspectiveFieldOfView(fieldOfViewY, aspect, near, far));

    // The near plane distance of a perspective projection made by Perspective (or of a standard
    // CreatePerspectiveFieldOfView one: their depth terms have opposite signs).
    public static float NearPlane(in Matrix4x4 projection)
    {
        if (projection.M33 > 0f)    // reversed: M33 = n / (f - n), M43 = n f / (f - n)
            return projection.M43 / (projection.M33 - projection.M34);
        return projection.M33 != 0f ? projection.M43 / projection.M33 : 0f;
    }

    // A projection whose 0..1 clip depth is squeezed into min..max (Quake 3's RF_DEPTHHACK
    // depth range, without a viewport change): z' = z * (max - min) + w * min. Under reversed-Z
    // a first-person view model drawn with [0.9, 1] in the same depth-tested pass stays in front
    // of every world surface whose depth is below 0.9 (anything further than about near / 0.9)
    // and still occludes itself. Row-vector (System.Numerics) matrices; D3D-style 0..1 depth.
    public static Matrix4x4 DepthRange(in Matrix4x4 projection, float min, float max)
    {
        var m = projection;
        var scale = max - min;
        m.M13 = projection.M13 * scale + projection.M14 * min;
        m.M23 = projection.M23 * scale + projection.M24 * min;
        m.M33 = projection.M33 * scale + projection.M34 * min;
        m.M43 = projection.M43 * scale + projection.M44 * min;
        return m;
    }

    private readonly record struct MeshDraw(Matrix4x4 NormalToWorld, Matrix4x4 Model);
}
