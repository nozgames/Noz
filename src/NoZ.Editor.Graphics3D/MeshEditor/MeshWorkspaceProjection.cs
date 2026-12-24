//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using NoZ;

namespace NoZ.Editor.Graphics3D;

public static class MeshWorkspaceProjection
{
    public static Matrix4x4 Create(Camera3D camera, in Matrix3x2 workspaceView, Rect worldBounds)
        => Create(camera, workspaceView, worldBounds, 0);

    // A positive height uses an orthographic editing view, retaining workspace pan/zoom.
    // viewSize: the pixel size of the rectangle the camera fills (its aspect is the projection's;
    // null: square, the rectangle stretching it).
    public static Matrix4x4 Create(Camera3D camera, in Matrix3x2 workspaceView, Rect worldBounds, float orthographicHeight, Vector2? viewSize = null)
        => ToWorkspace(camera, worldBounds, orthographicHeight, viewSize) * new Matrix4x4(workspaceView) * Matrix4x4.CreateScale(1f, -1f, 1f);

    // Model space to the workspace (homogeneous: divide x, y by w): where an overlay drawn with
    // the workspace camera (Gizmos) lands on the projected mesh.
    public static Matrix4x4 ToWorkspace(Camera3D camera, Rect worldBounds, float orthographicHeight, Vector2? viewSize = null)
    {
        // The camera's aspect is the rectangle's (View3D: the viewport the person sees), so the
        // vertical field of view is what that rectangle shows; square without a size (a
        // thumbnail's). Pan and zoom are supplied by the workspace after projecting the model.
        if (viewSize is { } size && size.X >= 1f && size.Y >= 1f && float.IsFinite(size.X) && float.IsFinite(size.Y)) camera.Update(size);
        else camera.Update(new Vector2Int(1, 1));

        // Map perspective NDC into the document's workspace rectangle. The
        // workspace uses downward Y, while the perspective camera uses upward Y.
        var clipToDocument = Matrix4x4.CreateScale(worldBounds.Width * 0.5f, -worldBounds.Height * 0.5f, 1f) *
                             Matrix4x4.CreateTranslation(worldBounds.Center.X, worldBounds.Center.Y, 0f);

        // Create adds the workspace-to-clip transform (Graphics.SetCamera's Y flip, preserving
        // Z/W for depth testing), so cursor-anchored zoom moves every projected point exactly
        // like a 2D asset at the same workspace position.
        var projection = orthographicHeight > 0
            ? camera.ViewMatrix * OrthographicProjection(camera, orthographicHeight) *
              Matrix4x4.CreateTranslation(camera.ProjectionOffset.X, camera.ProjectionOffset.Y, 0)
            : camera.ViewProjectionMatrix;
        return projection * clipToDocument;
    }

    // An orthographic view's depth range, in view distance along the camera's forward from its
    // position (the orbit's eye, Target + Direction x Distance): a box FarClip deep on each side
    // of the target, so nothing is cut behind the eye however the view is turned (an orthographic
    // view has no "behind": looking up from below, the floor is still drawn). Near is negative
    // (behind the eye) when FarClip exceeds the eye's distance to the target, which it always
    // does. Linear depth, reversed (near 1, far 0) like every 3D projection here; its precision
    // is the range over 2^24, a tenth of a millimetre for a 1 km box.
    public static (float Near, float Far) OrthographicDepth(Camera3D camera)
    {
        var toTarget = Vector3.Distance(camera.Position, camera.Target);
        var half = MathF.Max(camera.FarClip, 1e-3f);
        return (toTarget - half, toTarget + half);
    }

    // The reversed-Z orthographic projection of a view orthographicHeight tall at the camera's
    // aspect (as its last Update), over OrthographicDepth's range.
    public static Matrix4x4 OrthographicProjection(Camera3D camera, float orthographicHeight)
    {
        var (near, far) = OrthographicDepth(camera);
        return global::NoZ.Graphics3D.ReverseZ(Matrix4x4.CreateOrthographic(orthographicHeight * camera.AspectRatio, orthographicHeight, near, far));
    }
}
