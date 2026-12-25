//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's cameras in the mesh editor (docs/MeshFormat.md "Cameras"; the format is
//  MeshFile.Cameras.cs, the edits MeshRestEdit's, the views View3D.Lens.cs):
//
//    outliner    CAMERAS (a mesh with cameras): a row per camera, its fov as the tag. The eye shows
//                or hides its frustum in the view (the pyramid to the 16:9 game frame, a triangle
//                over its top for up), editor-session state. The camera toggle at the row's end
//                makes it the active camera (one at a time; again: none): the view's corner
//                inset shows what it sees, numpad 0 looks through it. A click selects it (drawn
//                orange; the inspector's CAMERA fields: fov, near, far, position, rotation, one
//                undo step each; F frames it); at Rest (Animate at Rest) G / R move and turn it as
//                a socket, a click on its eye point in the view picks it, X / Delete removes it
//                (also in View mode, and Remove in the row's menu). The section's "+" adds one at
//                the origin looking -Z, fov 54; a mesh without cameras has the "+" on its MESH
//                section header.
//    toolbar     the camera button (a mesh with cameras): the inset on for the last active
//                camera (the first one at first), or off.
//    numpad 0    looks through the active camera (none active: the first becomes it), and back.
//
//  A camera on a bone is where the pose puts it (a rest edit's preview while one runs). The
//  active camera, the eyes and the inset are the editor's view of the document, kept for the
//  editor session with its mode; never written.
//
//  Script verb (agents, tests; the handlers the rows, fields and keys run):
//    meshcamera list | info | add <name> [fov] | remove <name> | select <name>|none | active <name>|none |
//        view on|off | inset on|off | eye <name> on|off | set <name> fov <f> | near <n> | far <f> |
//        pos x y z | rot x y z
//    meshcamera expect active <name>|none | expect view on|off | expect selected <name>|none |
//        expect camera <name> pos x y z [tol] | expect camera <name> rot x y z [tol] | expect count <n> |
//        expect refused <text> | expect inset rendered | expect inset lens (the last inset render's
//        draws all projected through the camera, none by the orbit's view, so the inset holds
//        still while the view turns) | expect crosshair centred (drawn this frame
//        on the camera's axis: the frame's centre in the camera view, the picture's in the inset)
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId CameraAdd { get; }
        public static partial WidgetId CameraAddMesh { get; }
        public static partial WidgetId CameraLook { get; }
        public static partial WidgetId CameraMenu { get; }
        public static partial WidgetId CameraFov { get; }
        public static partial WidgetId CameraNear { get; }
        public static partial WidgetId CameraFar { get; }
        public static partial WidgetId CameraPosition { get; }
        public static partial WidgetId CameraRotation { get; }
        public static partial WidgetId CameraRemove { get; }
        public static partial WidgetId CameraToolbar { get; }
    }

    private const string CamerasSection = "cameras";
    private const float CameraPickPixels = 10f;
    private static readonly Color CameraColor = new(0.82f, 0.82f, 0.82f, 0.9f);
    private static readonly Color CameraSelectedColor = Color.FromRgb(0xFFA028);
    private static readonly Color CameraActiveColor = Color.FromRgb(0x50C8FF);

    // The selected camera (the inspector's, G / R's at Rest), the active one (the inset's,
    // numpad 0's) and the last active one (the toolbar's).
    private string? _selectedCamera;
    private readonly MeshCameraChoice _cameraChoice = new();
    private string? ActiveCamera => _cameraChoice.Active;
    private readonly HashSet<string> _hiddenCameras = new(StringComparer.Ordinal);
    private LineMesh3D? _cameraLines;
    private LineSegment3D[] _cameraSegments = [];
    private (List<Vector3>? Vertices, float Size) _cameraSize;
    private View3DToolbarItem? _cameraItem;
    private IReadOnlyList<View3DToolbarItem>? _toolbarRight;
    private Mesh? _lensSurface;
    private int _lensSurfaceRevision;
    private string _lastCamera = "none";
    private string? _cameraRefusal;

    private bool HasCameras => _document.Source.Cameras.Count > 0;
    private bool CanEditCameras => !IsVariant;

    // ---- each frame ----

    // Update, before View.Begin: the selection and the active camera kept to cameras there are,
    // the view's lens on the active one, the toolbar's camera button while there are cameras.
    private void UpdateCameras()
    {
        var source = _document.Source;
        if (_selectedCamera != null && source.FindCamera(_selectedCamera) == null) _selectedCamera = null;
        _cameraChoice.Keep(source);
        View.Lens = ActiveCamera != null && CameraFrame(ActiveCamera) is { } frame && source.FindCamera(ActiveCamera) is { } camera
            ? new View3DLens(camera.Name, frame, camera.FovY * (MathF.PI / 180f), camera.Near, camera.Far)
            : null;
        View.DrawLensContent ??= DrawLensContent;
        View.ViewCameraAction ??= ViewCamera;
        _toolbarRight ??= View.ToolbarRight;
        _cameraItem ??= new(WidgetIds.CameraToolbar, EditorAssets.Sprites.IconCamera, "Camera")
        {
            OnPress = ToggleCameraInset,
            IsSelected = () => ActiveCamera != null,
            Tooltip = "The active camera's view in the corner (numpad 0 looks through it)",
        };
        IReadOnlyList<View3DToolbarItem> right = HasCameras ? [_cameraItem, .. _toolbarRight] : _toolbarRight;
        if (right.Count != View.ToolbarRight.Count) View.ToolbarRight = right;
    }

    // The inset's meshes (View3D.Lens.cs): the surface and the props as this frame shows them.
    private void DrawLensContent()
    {
        if (_lensSurface is { } surface && surface.RenderMesh.Handle != nuint.Zero) View.DrawMesh(surface, _lensSurfaceRevision);
        if (_document.Source.PropBindings.Count > 0 && IsRigged) _propPreview.Draw(View, _hiddenProps);
    }

    // A camera's model frame as the view shows it: on its bone where the pose (or a rest edit's
    // preview) puts it, else at rest.
    private Matrix4x4? CameraFrame(string name)
    {
        RestPreviewWorld(out var world, out _, out var source);
        if (source.FindCamera(name) is not { } camera) return null;
        if (camera.Bone == null) return camera.Local;
        if (IsRigged && _pose.Rig is { } rig && rig.FindJoint(camera.Bone) is var joint and >= 0)
        {
            if (world.Length > joint) return camera.Local * world[joint];
            SyncPose();
            _pose.Evaluate();
            return camera.Local * (joint < _pose.World.Length ? _pose.World[joint] : rig.RestModel[joint]);
        }
        return MeshRestEdit.CameraRest(source, camera);
    }

    // ---- choices ----

    // At the Bind Pose selected there; elsewhere in View (entered from any mode), where G / R
    // place it (MeshEditor.Placed.cs). null: none.
    private void SelectCamera(string? name)
    {
        if (IsRestEdit)
        {
            SelectRest(MeshRestKind.Camera, name);
            return;
        }
        if (name == null)
        {
            _selectedCamera = null;
            return;
        }
        PickPlacedRow(MeshRestKind.Camera, name);
    }

    // The radio: one active camera (null: none, the inset gone).
    private void SetActiveCamera(string? name)
    {
        if (!_cameraChoice.Set(_document.Source, name)) return;
        if (name == null) View.ExitLensView();
        _lastCamera = name != null ? $"active {name}" : "none active";
    }

    // The toolbar's camera button: the inset for the last active camera, or off.
    private void ToggleCameraInset()
    {
        SetActiveCamera(ActiveCamera != null ? null : _cameraChoice.Resume(_document.Source));
    }

    // Numpad 0: through the active camera (none: the first), and back.
    private void ViewCamera()
    {
        if (View.IsLensView)
        {
            View.ExitLensView();
            return;
        }
        if (_cameraChoice.ForView(_document.Source) is not { } name)
        {
            Log.Info("camera: the mesh has no camera (the outliner's MESH or CAMERAS \"+\" adds one)");
            return;
        }
        _lastCamera = $"active {name}";
        UpdateCameras();
        View.EnterLensView();
    }

    // ---- edits ----

    private bool TryCamera(Func<MeshFile, MeshFile> edit, string what, bool record = true)
    {
        try
        {
            if (record) Undo.Record(_document);
            _document.SetRig(edit(_document.Source));
            _lastCamera = what;
            _cameraRefusal = null;
            return true;
        }
        catch (Exception e) when (e is RestEditException or InvalidDataException)
        {
            _cameraRefusal = e.Message;
            _lastCamera = "refused: " + e.Message;
            Log.Info("camera: " + e.Message);
            return false;
        }
    }

    private bool AddCameraFromEditor(string? name = null, float fovY = MeshCamera.DefaultFovY)
    {
        name ??= MeshRestEdit.DefaultCameraName(_document.Source);
        if (!TryCamera(s => MeshRestEdit.AddCamera(s, name, fovY), $"added camera {name}")) return false;
        _closedSections.Remove(CamerasSection);
        // Selected where the editor is (a new camera: the mode kept).
        if (IsRestEdit) SelectRest(MeshRestKind.Camera, name);
        else
        {
            ClearPicked();
            _selectedCamera = name;
        }
        return true;
    }

    private bool RemoveCameraFromEditor(string name)
    {
        if (!TryCamera(s => MeshRestEdit.RemoveCamera(s, name), $"removed camera {name}")) return false;
        if (_selectedCamera == name) _selectedCamera = null;
        if (ActiveCamera == name) SetActiveCamera(null);
        _hiddenCameras.Remove(name);
        return true;
    }

    // X / Delete with a camera selected (Rest and View mode): true when it took the key.
    private bool DeleteSelectedCamera()
    {
        if (_selectedCamera == null || !View3DControls.WasKeyPressed(View3DAction.Delete)) return false;
        RemoveCameraFromEditor(_selectedCamera);
        return true;
    }

    // A click in the view on a camera's eye (Rest): its name.
    private string? PickCameraAt(Vector2 pixel)
    {
        var view = View.TransformView;
        string? best = null;
        var bestDistance = CameraPickPixels;
        foreach (var camera in _document.Source.Cameras)
        {
            if (_hiddenCameras.Contains(camera.Name) || CameraFrame(camera.Name) is not { } frame || !view.Project(frame.Translation, out var p)) continue;
            var d = Vector2.Distance(p, pixel);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = camera.Name;
            }
        }
        return best;
    }

    // ---- drawing ----

    // The shown cameras' frustums (the active one's not while looking through it).
    private void DrawCameras()
    {
        RestPreviewWorld(out _, out _, out var shown);
        if (shown.Cameras.Count == 0)
        {
            _cameraSegments = [];
            return;
        }
        var size = CameraGizmoSize(shown);
        var segments = new List<LineSegment3D>(shown.Cameras.Count * 12);
        foreach (var camera in shown.Cameras)
        {
            if (_hiddenCameras.Contains(camera.Name) || (View.IsLensView && camera.Name == ActiveCamera)) continue;
            if (CameraFrame(camera.Name) is not { } frame) continue;
            // Looking through a camera: one at its eye (the shotgun's beside the rifle's) would
            // only frame the view.
            if (View.IsLensView && View.Lens is { } lens && Vector3.Distance(frame.Translation, lens.Eye) < size * 0.5f) continue;
            var color = camera.Name == _selectedCamera ? CameraSelectedColor : camera.Name == ActiveCamera ? CameraActiveColor : CameraColor;
            AddFrustum(segments, frame, camera.FovY * (MathF.PI / 180f), size, color);
        }
        if (!segments.SequenceEqual(_cameraSegments) || _cameraLines == null)
        {
            _cameraSegments = [.. segments];
            if (_cameraLines != null) MeshPreviewRenderer.Retire(_cameraLines);
            _cameraLines = segments.Count > 0 ? LineMesh3D.Create("MeshEditor cameras", _cameraSegments) : null;
        }
        if (_cameraLines != null) View.DrawLines(_cameraLines, 1.5f * View3D.PixelSize, seeThrough: true);
    }

    // The pyramid from the eye to the 16:9 frame `depth` in front of it, and the up triangle.
    public static void AddFrustum(List<LineSegment3D> segments, Matrix4x4 frame, float fovY, float depth, Color color)
    {
        var h = depth * MathF.Tan(fovY * 0.5f);
        var w = h * View3D.LensAspect;
        var eye = frame.Translation;
        Vector3 At(float x, float y, float z) => Vector3.Transform(new Vector3(x, y, z), frame);
        Span<Vector3> corners = [At(-w, h, -depth), At(w, h, -depth), At(w, -h, -depth), At(-w, -h, -depth)];
        for (var i = 0; i < 4; i++)
        {
            segments.Add(new LineSegment3D(eye, corners[i], color));
            segments.Add(new LineSegment3D(corners[i], corners[(i + 1) % 4], color));
        }
        var b0 = At(-w * 0.6f, h * 1.1f, -depth);
        var b1 = At(w * 0.6f, h * 1.1f, -depth);
        var top = At(0f, h * 1.1f + w * 0.5f, -depth);
        segments.Add(new LineSegment3D(b0, b1, color));
        segments.Add(new LineSegment3D(b1, top, color));
        segments.Add(new LineSegment3D(top, b0, color));
    }

    // How far a frustum reaches: a share of the mesh's size.
    private float CameraGizmoSize(MeshFile source)
    {
        if (ReferenceEquals(_cameraSize.Vertices, source.Vertices)) return _cameraSize.Size;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in source.Vertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }
        var extent = source.Vertices.Count > 0 ? MathF.Max(max.X - min.X, MathF.Max(max.Y - min.Y, max.Z - min.Z)) : 1f;
        _cameraSize = (source.Vertices, Math.Clamp(extent * 0.15f, 0.02f, 2f));
        return _cameraSize.Size;
    }

    private void DisposeCameras()
    {
        if (_cameraLines != null) MeshPreviewRenderer.Retire(_cameraLines);
        _cameraLines = null;
        View.Lens = null;
        View.ExitLensView();
    }

    // ---- outliner ----

    private void CamerasOutlinerUI()
    {
        var cameras = _document.Source.Cameras;
        if (cameras.Count == 0) return;
        if (Section(CamerasSection, CanEditCameras ? CamerasHeaderUI : null))
            for (var i = 0; i < cameras.Count; i++) CameraRow(cameras[i], i);
        EndSection();
        if (CanEditCameras) EditorInspector.Tooltip(WidgetIds.CameraAdd, "Add a camera: at the origin looking -Z, fov 54");
    }

    private void CamerasHeaderUI()
    {
        if (EditorOutliner.HeaderButton(WidgetIds.CameraAdd, EditorAssets.Sprites.IconAdd)) AddCameraFromEditor();
    }

    // The MESH header's "+" on a mesh without cameras (with some, CAMERAS has it).
    private void MeshHeaderUI()
    {
        if (!CanEditCameras || HasCameras) return;
        if (EditorOutliner.HeaderButton(WidgetIds.CameraAddMesh, EditorAssets.Sprites.IconAdd)) AddCameraFromEditor();
        EditorInspector.Tooltip(WidgetIds.CameraAddMesh, "Add a camera (a CAMERAS section): at the origin looking -Z, fov 54");
    }

    private void CameraRow(MeshCamera camera, int index)
    {
        if (!NextRow(out var ids)) return;
        _rowIds[$"{CamerasSection}/{camera.Name}"] = ids;
        var name = camera.Name;
        var active = ActiveCamera == name;
        var row = EditorOutliner.BeginTreeRow(ids, 1, null, name, chosen: _selectedCamera == name,
            eye: !_hiddenCameras.Contains(name), tag: string.Create(CultureInfo.InvariantCulture, $"{camera.FovY:0.#}°"), foldColumn: false);
        var lookId = WidgetIds.CameraLook + index;
        if (EditorOutliner.Toggle(lookId, EditorAssets.Sprites.IconCamera, active, EditorStyle.Palette.Separator)) SetActiveCamera(active ? null : name);
        EditorOutliner.EndTreeRow(ref row);
        EditorInspector.Tooltip(lookId, active ? "Looking through it (the inset; numpad 0): click for none" : "Look through it: the corner inset, numpad 0 fills the view");
        EditorInspector.Tooltip(ids.Eye, _hiddenCameras.Contains(name) ? "Show its frustum" : "Hide its frustum");
        if (row.EyeToggled && !_hiddenCameras.Remove(name)) _hiddenCameras.Add(name);
        // At the Bind Pose a row selects (again: still selected), elsewhere it toggles.
        if (row.Pressed) SelectCamera(name);
        if (row.MenuRequested) CameraMenu(name);
    }

    private void CameraMenu(string name)
    {
        var items = new List<PopupMenuItem>
        {
            PopupMenuItem.Item(ActiveCamera == name ? "Stop looking through" : "Look through", () => SetActiveCamera(ActiveCamera == name ? null : name)),
        };
        if (CanEditCameras) items.Add(PopupMenuItem.Item("Remove", () => RemoveCameraFromEditor(name), new KeyBinding(InputCode.KeyDelete), icon: EditorAssets.Sprites.IconDelete));
        UI.OpenPopupMenu(WidgetIds.CameraMenu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // ---- inspector ----

    // The CAMERA section (outside Rest: the REST section has the same fields there).
    private void CameraInspectorUI()
    {
        if (_selectedCamera is not { } name || IsRestEdit || _document.Source.FindCamera(name) == null) return;
        using (EditorInspector.BeginSection("CAMERA  " + name.ToUpperInvariant()))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var refusal = MeshRestEdit.CameraRefusal(_document.Source, name);
            if (refusal != null)
                using (EditorInspector.BeginProperty("Read-only"))
                    UI.Text(IsVariant ? "the parent's camera" : refusal, EditorStyle.Text.Secondary);
            using (UI.BeginEnabled(refusal == null))
                CameraFieldsUI(name, refusal);
        }
    }

    private void CameraFieldsUI(string name, string? refusal)
    {
        var camera = _document.Source.FindCamera(name)!;
        var secondary = EditorStyle.Text.Secondary;
        using (EditorInspector.BeginProperty("On")) UI.Text(camera.Bone ?? "(model)", secondary);
        float fov, near, far;
        using (EditorInspector.BeginProperty("Fov"))
            fov = EditorInspector.FloatField(WidgetIds.CameraFov, camera.FovY, _document, 1f, 0.1f, MeshCamera.MinFovY, MeshCamera.MaxFovY, "0.##");
        EditorInspector.Tooltip(WidgetIds.CameraFov, "The vertical field of view, degrees (the game's view model: rifle 54, shotgun 40)");
        using (EditorInspector.BeginProperty("Near"))
            near = EditorInspector.FloatField(WidgetIds.CameraNear, camera.Near, _document, 0.01f, 0.001f, 0.0001f, float.MaxValue, "0.####");
        using (EditorInspector.BeginProperty("Far"))
            far = EditorInspector.FloatField(WidgetIds.CameraFar, camera.Far, _document, 1f, 0.1f, 0.001f, float.MaxValue, "0.###");
        Vector3 position, rotation;
        using (EditorInspector.BeginProperty("Position"))
            position = EditorInspector.Vector3Field(WidgetIds.CameraPosition, camera.Position, _document, 0.01f, 0.001f, format: "0.####");
        using (EditorInspector.BeginProperty("Rotation"))
            rotation = EditorInspector.Vector3Field(WidgetIds.CameraRotation, camera.Rotation, _document, 1f, 0.1f, format: "0.####");
        EditorInspector.Tooltip(WidgetIds.CameraPosition, "Where the eye is (its bone's frame, or the model's); it looks along its -Z, +Y up");
        if (refusal == null && (fov != camera.FovY || near != camera.Near || far != camera.Far))
            TryCamera(s => MeshRestEdit.SetCameraLens(s, name, fov, near, far), $"camera {name} lens set", record: false);
        else if (refusal == null && (position != camera.Position || rotation != camera.Rotation))
            TryCamera(s => MeshRestEdit.SetCamera(s, name, position, rotation), $"camera {name} set", record: false);
        using (EditorInspector.BeginProperty(""))
            if (UI.Button(WidgetIds.CameraRemove, "Remove camera (X)", EditorStyle.Button.Secondary) && refusal == null) RemoveCameraFromEditor(name);
    }

    // ---- frame selected ----

    // F with a camera selected: its eye and frustum (MeshFrameTarget's selection is the rest).
    private (Vector3 Min, Vector3 Max)? CameraFrameBox()
    {
        if (_selectedCamera is not { } name || CameraFrame(name) is not { } frame || _document.Source.FindCamera(name) is not { } camera) return null;
        var segments = new List<LineSegment3D>();
        AddFrustum(segments, frame, camera.FovY * (MathF.PI / 180f), CameraGizmoSize(_document.Source), CameraColor);
        var min = frame.Translation;
        var max = min;
        foreach (var s in segments)
        {
            min = Vector3.Min(min, Vector3.Min(s.A, s.B));
            max = Vector3.Max(max, Vector3.Max(s.A, s.B));
        }
        return (min, max);
    }

    // ---- memory ----

    private void RememberCameras(Memory memory)
    {
        memory.ActiveCamera = _cameraChoice.Active;
        memory.LastActiveCamera = _cameraChoice.Last;
        memory.HiddenCameras = [.. _hiddenCameras];
    }

    private void RestoreCameras(Memory memory)
    {
        _cameraChoice.Restore(memory.ActiveCamera, memory.LastActiveCamera);
        _hiddenCameras.UnionWith(memory.HiddenCameras);
    }

    // ---- script verb ----

    private static MeshEditor? _cameraEditor;
    private static bool _cameraVerbRegistered;

    private void RegisterCameraVerb()
    {
        _cameraEditor = this;
        if (_cameraVerbRegistered) return;
        _cameraVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshcamera", RunCameraVerb);
    }

    private const string CameraUsage = "meshcamera: list | info | add <name> [fov] | remove <name> | select <name>|none | active <name>|none | " +
        "view on|off | inset on|off | eye <name> on|off | set <name> fov <f>|near <n>|far <f>|pos x y z|rot x y z | " +
        "expect active <name>|none | expect view on|off | expect selected <name>|none | expect camera <name> pos|rot x y z [tol] | " +
        "expect count <n> | expect refused <text> | expect inset rendered | expect inset lens | expect crosshair centred";

    private static string? RunCameraVerb(string[] args)
    {
        var editor = _cameraEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshcamera: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return CameraUsage;
        var source = editor._document.Source;
        string? Named(string name) => source.Cameras.Find(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Name;
        switch (args[1].ToLowerInvariant())
        {
            case "list" or "info":
                Log.Info("meshcamera: " + editor.CameraText());
                return null;
            case "add" when args.Length > 2:
            {
                var fov = args.Length > 3 ? Float(args[3]) : MeshCamera.DefaultFovY;
                if (float.IsNaN(fov)) return $"meshcamera: fov '{args[3]}' isn't a number";
                editor.AddCameraFromEditor(args[2], fov);
                return null;
            }
            case "remove" when args.Length > 2:
                editor.RemoveCameraFromEditor(Named(args[2]) ?? args[2]);
                return null;
            case "select" when args.Length > 2:
            {
                if (args[2] is "none" or "-")
                {
                    editor.SelectCamera(null);
                    return null;
                }
                if (Named(args[2]) is not { } name) return $"meshcamera: no camera `{args[2]}` ({editor.CameraText()})";
                editor.SelectCamera(name);
                return null;
            }
            case "active" when args.Length > 2:
            {
                if (args[2] is "none" or "-")
                {
                    editor.SetActiveCamera(null);
                    return null;
                }
                if (Named(args[2]) is not { } name) return $"meshcamera: no camera `{args[2]}` ({editor.CameraText()})";
                editor.SetActiveCamera(name);
                return null;
            }
            case "view" when args.Length > 2:
            {
                var on = args[2] is "on" or "1";
                if (on == editor.View.IsLensView) return null;
                editor.ViewCamera();
                return on == editor.View.IsLensView ? null : "meshcamera: the view can't look through a camera (the mesh has none)";
            }
            case "inset" when args.Length > 2:
            {
                var on = args[2] is "on" or "1";
                if (on != (editor.ActiveCamera != null)) editor.ToggleCameraInset();
                return null;
            }
            case "eye" when args.Length > 3:
            {
                if (Named(args[2]) is not { } name) return $"meshcamera: no camera `{args[2]}`";
                if (args[3] is "on" or "1") editor._hiddenCameras.Remove(name);
                else editor._hiddenCameras.Add(name);
                return null;
            }
            case "set" when args.Length > 4:
            {
                var name = Named(args[2]) ?? args[2];
                var camera = source.FindCamera(name);
                switch (args[3].ToLowerInvariant())
                {
                    case "fov" or "near" or "far":
                    {
                        var value = Float(args[4]);
                        if (float.IsNaN(value)) return $"meshcamera: '{args[4]}' isn't a number";
                        var fov = camera?.FovY ?? MeshCamera.DefaultFovY;
                        var near = camera?.Near ?? MeshCamera.DefaultNear;
                        var far = camera?.Far ?? MeshCamera.DefaultFar;
                        if (args[3] == "fov") fov = value;
                        else if (args[3] == "near") near = value;
                        else far = value;
                        editor.TryCamera(s => MeshRestEdit.SetCameraLens(s, name, fov, near, far), $"camera {name} {args[3]} {value}");
                        return null;
                    }
                    case "pos" or "position" or "rot" or "rotation" when args.Length > 6:
                    {
                        var v = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                        if (float.IsNaN(v.X + v.Y + v.Z)) return "meshcamera: x y z must be numbers";
                        var position = args[3].StartsWith("pos", StringComparison.Ordinal) ? v : camera?.Position ?? default;
                        var rotation = args[3].StartsWith("rot", StringComparison.Ordinal) ? v : camera?.Rotation ?? default;
                        editor.TryCamera(s => MeshRestEdit.SetCamera(s, name, position, rotation), $"camera {name} set");
                        return null;
                    }
                }
                return CameraUsage;
            }
            case "expect" when args.Length > 3:
                return editor.ExpectCamera(args);
        }
        return CameraUsage;
    }

    private string? ExpectCamera(string[] args)
    {
        var source = _document.Source;
        switch (args[2].ToLowerInvariant())
        {
            case "active":
            {
                var want = args[3] is "none" or "-" ? null : args[3];
                return string.Equals(ActiveCamera, want, StringComparison.OrdinalIgnoreCase) ? null : $"meshcamera: expected {want ?? "none"} active, is {ActiveCamera ?? "none"} ({CameraText()})";
            }
            case "selected":
            {
                var want = args[3] is "none" or "-" ? null : args[3];
                return string.Equals(_selectedCamera, want, StringComparison.OrdinalIgnoreCase) ? null : $"meshcamera: expected {want ?? "none"} selected, is {_selectedCamera ?? "none"}";
            }
            case "view":
                return View.IsLensView == (args[3] is "on" or "1") ? null : $"meshcamera: expected the camera view {args[3]} ({CameraText()})";
            case "count":
                return source.Cameras.Count == Int(args[3]) ? null : $"meshcamera: expected {args[3]} cameras, the mesh has {source.Cameras.Count}";
            case "refused":
            {
                var want = string.Join(' ', args.Skip(3));
                return _cameraRefusal != null && _cameraRefusal.Contains(want, StringComparison.OrdinalIgnoreCase) ? null
                    : $"meshcamera: expected a refusal with '{want}', last is '{_cameraRefusal ?? "none"}'";
            }
            case "crosshair" when args[3] is "centred" or "centered":
                return View.ExpectLensCrosshair() is { } miss ? "meshcamera: " + miss : null;
            case "inset" when args[3] == "rendered":
                return View.LensInsetRenders > 0 ? null : $"meshcamera: the inset hasn't rendered ({CameraText()})";
            case "inset" when args[3] is "lens" or "steady":
                return View.ExpectLensInsetThroughLens() is { } off ? "meshcamera: " + off : null;
            case "camera" when args.Length > 7:
            {
                if (source.FindCamera(args[3]) is not { } camera) return $"meshcamera: no camera `{args[3]}`";
                var want = new Vector3(Float(args[5]), Float(args[6]), Float(args[7]));
                var tolerance = args.Length > 8 ? Float(args[8]) : 1e-4f;
                var have = args[4].StartsWith("rot", StringComparison.Ordinal) ? camera.Rotation : camera.Position;
                return Vector3.Distance(have, want) <= tolerance ? null : $"meshcamera: camera {args[3]} {args[4]} is {Vec(have)}, expected {Vec(want)}";
            }
        }
        return CameraUsage;
    }

    private string CameraText()
    {
        var source = _document.Source;
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{source.Cameras.Count} cameras");
        foreach (var camera in source.Cameras)
            text.Append(CultureInfo.InvariantCulture,
                $"; {camera.Name} fov {camera.FovY:0.##} near {camera.Near:0.####} far {camera.Far:0.###} on {camera.Bone ?? "(model)"} pos {Vec(camera.Position)} rot {Vec(camera.Rotation)}{(_hiddenCameras.Contains(camera.Name) ? " hidden" : "")}");
        text.Append($"; selected {_selectedCamera ?? "none"}, active {ActiveCamera ?? "none"} (last {_cameraChoice.Last ?? "none"}), ");
        text.Append($"view {(View.IsLensView ? "through the camera" : "orbit")}, inset renders {View.LensInsetRenders}, frustums drawn {_cameraSegments.Length / 11}; last: {_lastCamera}");
        return text.ToString();
    }
}
