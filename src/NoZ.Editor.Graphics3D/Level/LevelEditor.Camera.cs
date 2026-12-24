//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level's picture camera in the level editor: the marker `camera_portal` (LevelReviewCamera
//  .Picture, docs/LevelFormat.md "The picture camera"), moved and turned as any marker. It
//  draws what it sees as a pyramid to its square picture; it is the view's camera (View3D.Lens.cs):
//  numpad 0, or Look through, puts the view on it, and while it is selected the corner shows its
//  picture (the meshes as the view lights them, no sky: the game takes the real one). Place here
//  puts it where the view's eye is, looking the same way, its field of view kept; a level
//  without one gets it.
//
//  Script: level camera look | place | expect <x> <y> <z> <pitch> <yaw> [tolerance]
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId CameraLook { get; }
        public static partial WidgetId CameraPlace { get; }
    }

    private const float CameraDepth = 1.5f;     // the pyramid's, metres
    private const float CameraNear = 0.05f, CameraFar = 500f;
    private const float Degrees = 180f / MathF.PI;

    private static bool IsPictureCamera(LevelObject obj) =>
        obj.Kind == LevelObjectKind.Marker && obj.Name.Equals(LevelReviewCamera.PictureName, StringComparison.OrdinalIgnoreCase);

    private LevelObject? PictureCameraObject => _objects.Find(IsPictureCamera);

    // As the game reads it: where the marker is and heads, its pitch and fov (null: they don't read).
    private static LevelReviewCamera? PictureCamera(LevelObject obj)
    {
        if (LevelReviewCamera.View(LevelMarkerKinds.Property(obj, "pitch"), LevelMarkerKinds.Property(obj, "fov")) is not var (pitch, fov)) return null;
        var facing = Vector3.TransformNormal(-Vector3.UnitZ, LevelFile.RotationMatrix(obj.Yaw, obj.Rotation));
        return new LevelReviewCamera(obj.Name, obj.Position, pitch, MathF.Atan2(-facing.X, -facing.Z) * Degrees, fov);
    }

    private static Matrix4x4 CameraFrame(in LevelReviewCamera camera)
    {
        var frame = Matrix4x4.CreateRotationX(camera.Pitch / Degrees) * Matrix4x4.CreateRotationY(camera.Yaw / Degrees);
        frame.Translation = camera.Eye;
        return frame;
    }

    // Update, before View.Begin.
    private void UpdateCamera()
    {
        var obj = PictureCameraObject;
        View.Lens = obj != null && PictureCamera(obj) is { } camera
            ? new View3DLens(obj.Name, CameraFrame(camera), camera.FieldOfView / Degrees, CameraNear, CameraFar, Aspect: 1f)
            : null;
        View.LensInset = obj != null && IsSelected(obj);
        View.DrawLensContent ??= DrawCameraContent;
    }

    private void DrawCameraContent()
    {
        using var state = Graphics.PushState();
        View.BindWorld();
        foreach (var obj in _objects)
            if (!obj.IsGroup && !IsHidden(obj) && MeshOf(obj) is { } mesh)
                View.DrawMaterialInWorld(mesh, obj.Matrix);
    }

    // BuildOverlays: the eye to its picture's corners, the picture's edge, a tick at its top.
    private void CameraLines(LevelObject obj, Color color, float width, int owner)
    {
        if (PictureCamera(obj) is not { } camera) return;
        var frame = CameraFrame(camera);
        var half = CameraDepth * MathF.Tan(camera.FieldOfView * 0.5f / Degrees);
        Span<Vector3> corners = [new(-half, -half, -CameraDepth), new(half, -half, -CameraDepth), new(half, half, -CameraDepth), new(-half, half, -CameraDepth)];
        foreach (ref var corner in corners) corner = Vector3.Transform(corner, frame);
        for (var i = 0; i < 4; i++)
        {
            Line(obj.Position, corners[i], color, width, owner);
            Line(corners[i], corners[(i + 1) % 4], color, width, owner);
        }
        var top = Vector3.Transform(new Vector3(0f, half * 1.3f, -CameraDepth), frame);
        Line(Vector3.Lerp(corners[2], corners[3], 0.35f), top, color, width, owner);
        Line(Vector3.Lerp(corners[2], corners[3], 0.65f), top, color, width, owner);
    }

    private void CameraInspectorUI()
    {
        using (EditorInspector.BeginSection("PICTURE CAMERA"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var obj = PictureCameraObject;
            using (EditorInspector.BeginProperty("Camera"))
                UI.Text(obj == null ? "none" : PictureCamera(obj) == null ? "pitch or fov doesn't read" : obj.Name, EditorStyle.Text.Secondary);
            using (EditorInspector.BeginProperty("View"))
            using (UI.BeginRow(new ContainerStyle { Height = Size.Fit, Spacing = 4 }))
            {
                if (View.Lens != null && UI.Button(WidgetIds.CameraLook, View.IsLensView ? "Leave" : "Look through", EditorStyle.Button.Secondary)) View.ToggleLensView();
                EditorInspector.Tooltip(WidgetIds.CameraLook, "The view through the camera (numpad 0); moving the view leaves it");
                if (UI.Button(WidgetIds.CameraPlace, obj == null ? "Add here" : "Place here", EditorStyle.Button.Secondary)) PlaceCamera();
                EditorInspector.Tooltip(WidgetIds.CameraPlace, "The camera where this view is seen from, looking the same way");
            }
        }
    }

    // One undo step.
    private void PlaceCamera()
    {
        if (View.IsTransforming) View.Transform.Cancel();
        var orbit = View.Orbit;
        var pitch = LevelEdit.NormalizeDegrees(MathF.Round(Math.Clamp(-orbit.Pitch * Degrees, -LevelReviewCamera.MaxPitch, LevelReviewCamera.MaxPitch), 2));
        Undo.Record(_document);
        var obj = PictureCameraObject;
        if (obj == null)
        {
            obj = new LevelObject { Kind = LevelObjectKind.Marker, Name = LevelReviewCamera.PictureName, MarkerType = "single_arrow" };
            LevelMarkerKinds.SetProperty(obj, "fov", LevelReviewCamera.DefaultFieldOfView.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Level.Objects.Add(obj);
        }
        obj.Position = LevelEdit.RoundPosition(orbit.Eye);
        obj.Yaw = LevelEdit.NormalizeDegrees(MathF.Round(orbit.Yaw * Degrees, 2));
        obj.Rotation = null;
        LevelMarkerKinds.SetProperty(obj, "pitch", pitch.ToString(System.Globalization.CultureInfo.InvariantCulture));
        _document.Selected.Clear();
        _document.Selected.Add(obj.Name);
        _document.Active = obj.Name;
        Changed();
    }

    private string? CameraVerb(string[] args)
    {
        const string usage = "level: camera look | place | expect <x> <y> <z> <pitch> <yaw> [tolerance]";
        switch (args.Length > 2 ? args[2].ToLowerInvariant() : "")
        {
            case "look":
                UpdateCamera();
                return View.EnterLensView() ? null : $"level: no {LevelReviewCamera.PictureName} to look through";
            case "place":
                PlaceCamera();
                return null;
            case "expect" when args.Length > 7:
            {
                if (PictureCameraObject is not { } obj || PictureCamera(obj) is not { } camera) return $"level: no {LevelReviewCamera.PictureName} that reads";
                var tolerance = args.Length > 8 ? Float(args[8]) : 0.01f;
                var eye = new Vector3(Float(args[3]), Float(args[4]), Float(args[5]));
                return Vector3.Distance(camera.Eye, eye) <= tolerance && MathF.Abs(camera.Pitch - Float(args[6])) <= tolerance &&
                       MathF.Abs(MathF.IEEERemainder(camera.Yaw - Float(args[7]), 360f)) <= tolerance
                    ? null : FormattableString.Invariant($"level: the picture camera is at {Vec(camera.Eye)}, pitch {camera.Pitch:0.###}, yaw {camera.Yaw:0.###}");
            }
        }
        return usage;
    }
}
