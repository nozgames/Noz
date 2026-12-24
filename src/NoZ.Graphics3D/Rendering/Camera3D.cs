//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public sealed class Camera3D
{
    private Vector2Int _screenSize;

    public Vector3 Position { get; set; } = new(0f, 0f, 5f);
    public Vector3 Target { get; set; } = Vector3.Zero;
    public Vector3 Up { get; set; } = Vector3.UnitY;
    public float FieldOfView { get; set; } = MathF.PI / 4f;
    public float NearClip { get; set; } = 0.1f;
    public float FarClip { get; set; } = 256f;
    public Vector2 ProjectionOffset { get; set; }
    public Plane? ClipPlane { get; set; }

    public Vector2Int ScreenSize => _screenSize;
    public float AspectRatio { get; private set; } = 1f;
    public Matrix4x4 ViewMatrix { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 ProjectionMatrix { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 ViewProjectionMatrix { get; private set; } = Matrix4x4.Identity;

    public Vector3 Forward
    {
        get
        {
            var forward = Target - Position;
            return forward.LengthSquared() > float.Epsilon
                ? Vector3.Normalize(forward)
                : -Vector3.UnitZ;
        }
    }

    public void Update(Vector2Int screenSize)
        => Update(screenSize, NearClip);

    /// <summary>Use a scene-specific near plane for this render without changing
    /// the camera's configured close-up clipping distance.</summary>
    public void Update(Vector2Int screenSize, float sceneNearClip)
    {
        var width = Math.Max(screenSize.X, 1);
        var height = Math.Max(screenSize.Y, 1);
        Update(new Vector2Int(width, height), (float)width / height, sceneNearClip);
    }

    // A view whose pixels aren't whole (an editor's view rectangle): its exact aspect, the
    // screen size (for rays) rounded.
    public void Update(Vector2 viewSize)
    {
        var width = MathF.Max(viewSize.X, 1f);
        var height = MathF.Max(viewSize.Y, 1f);
        Update(new Vector2Int((int)MathF.Round(width), (int)MathF.Round(height)), width / height, NearClip);
    }

    private void Update(Vector2Int screenSize, float aspectRatio, float sceneNearClip)
    {
        _screenSize = screenSize;
        AspectRatio = aspectRatio;

        var forward = Forward;
        var up = Up.LengthSquared() > float.Epsilon ? Vector3.Normalize(Up) : Vector3.UnitY;
        if (Vector3.Cross(forward, up).LengthSquared() < 0.000001f)
            up = MathF.Abs(forward.Y) < 0.999f ? Vector3.UnitY : Vector3.UnitZ;

        var nearClip = MathF.Max(MathF.Max(NearClip, sceneNearClip), 0.0001f);
        var farClip = MathF.Max(FarClip, nearClip + 0.0001f);
        var fieldOfView = Math.Clamp(FieldOfView, 0.01f, MathF.PI - 0.01f);

        ViewMatrix = Matrix4x4.CreateLookAt(Position, Position + forward, up);
        ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(
            fieldOfView,
            AspectRatio,
            nearClip,
            farClip);
        if (ClipPlane is { } clip)
            ProjectionMatrix = ObliqueNearPlane(ProjectionMatrix, Plane.Transform(Plane.Normalize(clip), ViewMatrix));
        // Reversed-Z (Graphics3D.ReverseZ), after the oblique plane is set on the 0..1 depth.
        ProjectionMatrix = Graphics3D.ReverseZ(ProjectionMatrix);
        ViewProjectionMatrix = ViewMatrix * ProjectionMatrix *
                               Matrix4x4.CreateTranslation(ProjectionOffset.X, ProjectionOffset.Y, 0f);
    }

    /// <summary>
    /// Creates a world-space ray through a render-target pixel. The camera must
    /// have been updated for the current render size first.
    /// </summary>
    public Ray3D ScreenPointToRay(Vector2 screenPosition)
    {
        var width = Math.Max(_screenSize.X, 1);
        var height = Math.Max(_screenSize.Y, 1);
        var ndc = new Vector2(
            screenPosition.X / width * 2f - 1f,
            1f - screenPosition.Y / height * 2f);

        if (!Matrix4x4.Invert(ViewProjectionMatrix, out var inverse))
            return new Ray3D(Position, Forward);

        // Reversed-Z: depth 1 is the near plane, 0 the far one.
        var near = Unproject(new Vector4(ndc, 1f, 1f), inverse);
        var far = Unproject(new Vector4(ndc, 0f, 1f), inverse);
        var direction = far - near;
        if (direction.LengthSquared() < 0.000001f)
            direction = Forward;
        else
            direction = Vector3.Normalize(direction);

        return new Ray3D(Position, direction);
    }

    // Lengyel's oblique near plane for depth in 0..1: depth becomes the distance from the
    // view-space plane, scaled so the far plane still passes through the frustum corner
    // furthest along the plane.
    private static Matrix4x4 ObliqueNearPlane(Matrix4x4 projection, Plane plane)
    {
        var c = new Vector4(plane.Normal, plane.D);
        if (!Matrix4x4.Invert(projection, out var inverse)) return projection;
        var corner = Vector4.Transform(new Vector4(MathF.Sign(c.X), MathF.Sign(c.Y), 1f, 1f), inverse);
        var w = new Vector4(projection.M14, projection.M24, projection.M34, projection.M44);
        var along = Vector4.Dot(c, corner);
        if (MathF.Abs(along) < 0.000001f) return projection;
        var depth = c * (Vector4.Dot(w, corner) / along);
        projection.M13 = depth.X; projection.M23 = depth.Y; projection.M33 = depth.Z; projection.M43 = depth.W;
        return projection;
    }

    private static Vector3 Unproject(Vector4 point, Matrix4x4 inverse)
    {
        point = Vector4.Transform(point, inverse);
        if (MathF.Abs(point.W) > 0.000001f)
            point /= point.W;
        return new Vector3(point.X, point.Y, point.Z);
    }
}
