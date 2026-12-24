//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view every 3D document editor shares (meshes, skinned meshes, levels, native .mesh,
//  .vfx3d), one component instead of a camera and controls per editor:
//
//    camera      OrbitView: yaw / pitch / perspective shared by every view (Editor3DViewSettings),
//                framed on a box or a sphere, projected into the view rectangle (ViewRect: the
//                viewport the person sees, between the panels and under the toolbar, or the
//                editor's ViewArea) at its aspect, so the lens (45 degrees vertical) is what the
//                view shows at any panel width; the workspace's own pan and zoom don't move it
//                (only 2D overlays drawn with ToWorkspace use the workspace camera). The view has
//                one orbit point (the target, in the view's centre): Frame sets it, pan, fly and
//                look move it, the Unreal wheel carries it ahead once reached, orbiting and the
//                dolly (the eye along the line to it) never do (OrbitView.Pan / Fly / LookBy /
//                WheelZoom / Dolly), the lens stays.
//    controls    View3DControls actions, Unreal's navigation by default or Blender's (the saved
//                Editor3DViewSettings.Navigation; the Navigation: Unreal / Blender commands, the
//                `view3d navigation` verb): Look / Orbit / Pan / Zoom drags and the wheel, Frame,
//                the numeric pad views, orthographic toggle, Shift+Z wireframe, Alt+Z X-ray, Tab
//                leaves; Commands builds the editor's commands from them. A modal
//                tool (View3D.Modal.cs: the mesh editor's knife) owns the keys and clicks while
//                it runs, navigation aside; the transform (View3D.Transform.cs) is one of its own.
//    toolbar     ToolbarUI (View3D.Toolbar.cs), the header strip along the top of the view
//                (ViewToolbar), laid out like Blender's 3D viewport header: the editor's items
//                (ToolbarLeft) on the left; the editor's items (ToolbarRight), the X-ray button
//                and the shading modes, a segmented group, on the right. Too narrow, the
//                editor's items and then X-ray and the shading modes go into an overflow menu.
//                A press on it is never the view's.
//    lens        an editor's camera (View3D.Lens.cs): Lens, the camera's view in a corner inset, and
//                numpad 0 looking through it (Blender's camera view, passepartout and frame).
//    navigation  Blender's navigation gizmo in the view's top right (View3D.Navigation.cs): the
//                axis gizmo (click a ball: look along that axis; drag: orbit) and the zoom, pan
//                and perspective / orthographic buttons under it. A press on them is never the
//                scene's either.
//    shading     Wireframe / Solid / Material Preview (View3D.Shading.cs), one choice per kind of
//                editor, saved (Editor3DViewSettings); editors draw through DrawMesh / DrawSolid /
//                DrawWire.
//    gradients   Material Preview with the palette's gradients or flat colours (View3D.Gradients.cs).
//    x-ray       Blender's X-ray (View3D.XRay.cs), per shading and kind of editor, saved:
//                surfaces see-through, overlays over them, picking through them.
//    grid        View3DGrid, Blender's floor grid (or the view-plane grid in an orthographic axis
//                view), in place of the workspace's 2D grid: a shader on a plane in the 3D pass,
//                depth-tested against the scene, adaptive (finer lines close up, coarser far).
//    overlays    edges and dots drawn in the 3D pass at sizes in pixels (DrawLines / DrawPoints:
//                LineMesh3D, PointMesh3D), depth-tested against the shaded scene and pulled
//                toward the eye by a few pixels (Blender's overlay offset); with X-ray also drawn
//                where the scene hides them, faded (Overlay, OverlayView3D, View3D.XRay.cs).
//                Per-element colours are per-instance data.
//    automation  the `view3d` script verb (alias `meshview`), on the view drawn last.
//
//  The editor's UpdateUI draws the toolbar and the navigation buttons where its view is (View3DEditor's default: over the
//  whole middle; the vfx editor: over its preview's half).
//
//  View3DEditor is the base of those editors: it owns a View3D and forces what every 3D view
//  needs from the workspace (isolation: only the edited document shows; no 2D grid; depth; the
//  view's own input). Per-editor differences are View3DOptions, not forks.
//
//  Cursor: a crosshair over the scene (not over the toolbar, a menu or a panel), Blender's edit-mode
//  cursor, set by UpdateInput; View3DOptions.CrosshairCursor off keeps the arrow (the vfx
//  preview, the imported-mesh previews: views that orbit on a left drag, like Blender's object
//  mode). `view3d info` reports the cursor the scene got last frame.
//
//  An editor's frame: PreUpdate calls View.UpdateInput (after any press of its own), Update calls
//  View.Begin, draws with View.ViewProjection (the scene on SceneLayer), then View.DrawGrid and
//  its overlays (DrawLines / DrawPoints, or 2D gizmos with View.ToWorkspace). Draw order is by
//  layer, so the scene's depth is there before the grid and overlays test it.
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed record View3DOptions
{
    public View3DGridStyle Grid { get; init; } = View3DGridStyle.Default;
    // A plain left drag orbits too (a view without selection: the vfx preview, mesh previews).
    public bool LeftOrbits { get; init; }
    // Entering the editor fills the workspace with the document (once its layout is known).
    public bool FrameOnEnter { get; init; } = true;
    // Frame also turns the view to these angles (radians), else it keeps them.
    public Vector2? FrameAngles { get; init; }
    public string FrameLabel { get; init; } = "Frame";
    // The grid's layer: after the scene's solid draws (it tests their depth), before what is
    // drawn over it (the vfx preview's particles).
    public ushort GridLayer { get; init; } = View3D.GridLayer;
    // The shading modes the toolbar offers; the others fall back to the nearest of these.
    public View3DShadingModes ShadingModes { get; init; } = View3DShadingModes.All;
    // Whose shading choice this view shows and sets (Editor3DViewSettings: one per kind of
    // editor, Blender's per viewport), and the kind's shading until one is chosen.
    public string ShadingKind { get; init; } = Editor3DViewSettings.MeshShadingKind;
    public View3DShading DefaultShading { get; init; } = View3DShading.Solid;
    // Over the scene the cursor is a crosshair, Blender's edit-mode cursor (a view that picks
    // what it shows); off: the arrow, as Blender's object mode (previews whose left drag orbits).
    // A handle under the mouse may set its own after UpdateInput.
    public bool CrosshairCursor { get; init; } = true;
    // The X-ray button and Alt+Z (View3D.XRay.cs); off for a view that can't show it.
    public bool XRay { get; init; } = true;
    // Blender's edit mode (a view whose overlays are the editor's elements: the .mesh editor):
    // X-ray stays live in Material Preview (the editor's overlays and picking follow Solid's
    // toggle, the surface stays opaque) and Wireframe keeps its surfaces' depth, so what they
    // hide dims (View3D.BackwireOpacity).
    public bool EditMode { get; init; }
    // Gradient Shading (View3D.Gradients.cs): its meshes are coloured by a gradient palette, and
    // the view can show them flat (the .mesh editor, with GradientsToolbarItem on its toolbar).
    public bool Gradients { get; init; }
    // Shine (View3D.Shine.cs): what it shows can have the palette's shine (the .mesh editor, with
    // ShineToolbarItem on its toolbar).
    public bool Shine { get; init; }
    // The view remembers the document for the editor session (View3D.Memory.cs): Tab out and back
    // in lands where it was (the camera, the workspace's pan and zoom, the shading and X-ray).
    public bool RememberView { get; init; }
}

public sealed partial class View3D
{
    public const ushort SceneLayer = EditorLayer.PixelGrid + 1;
    // Solid X-ray's surfaces' depth, after every translucent surface and before the grid.
    public const ushort XRayDepthLayer = EditorLayer.PixelGrid + 2;
    public const ushort GridLayer = EditorLayer.PixelGrid + 3;
    // Edges and dots over the scene and the grid (WireLayer, View3D.Shading.cs, between them).
    public const ushort OverlayLayer = EditorLayer.PixelGrid + 5;

    private static partial class WidgetIds
    {
        public static partial WidgetId Toolbar { get; }
        public static partial WidgetId ShadingWireframe { get; }
        public static partial WidgetId ShadingSolid { get; }
        public static partial WidgetId ShadingMaterial { get; }
        public static partial WidgetId XRay { get; }
        public static partial WidgetId ToolbarLeftItems { get; }
        public static partial WidgetId ToolbarRightItems { get; }
        public static partial WidgetId ShadingGroup { get; }
        public static partial WidgetId ToolbarOverflow { get; }
        public static partial WidgetId GridToggle { get; }
        public static partial WidgetId GradientsToggle { get; }
        public static partial WidgetId ShineToggle { get; }
        public static partial WidgetId OrientationToggle { get; }
        public static partial WidgetId ProportionalToggle { get; }
        public static partial WidgetId BottomPanel { get; }
    }

    private static View3D? _active;

    private readonly DocumentEditor _editor;
    private (Vector3 Min, Vector3 Max)? _frameBox;
    private (Vector3 Center, float Radius)? _frameSphere;
    private bool _workspaceFramed;

    public View3D(DocumentEditor editor, View3DOptions? options = null)
    {
        _editor = editor;
        Options = options ?? new View3DOptions();
        View3DControls.Sync();
    }

    public OrbitView Orbit { get; } = new();
    public Camera3D Camera => Orbit.Camera;
    public bool ShowGrid { get; set; } = true;
    // Where the grid's centre is (its floor height is this Y).
    public Vector3 GridCenter { get; set; }
    // How far the grid's lines have moved in world X / Z (m; the square, its fade and the axes
    // stay): the mesh editor scrolls them at a clip's ground speed (MeshEditor.Ground.cs).
    public Vector2 GridScroll { get; set; }
    // The editor's own framing of the workspace (the vfx preview frames into its half beside the
    // text pane); null: the document's rectangle fills the workspace. The 3D image doesn't follow
    // it (ViewRect does); it keeps the workspace's zoom, which 2D overlays are sized by, as it was.
    public Action? FrameWorkspace { get; set; }
    // The part of the viewport the view fills, in UI coordinates (the vfx preview's half beside
    // its text pane); null or empty: the whole viewport between the panels.
    public Func<Rect>? ViewArea { get; set; }
    // The editor's selection's bounds for Frame Selected (null: nothing selected, Frame).
    public Func<(Vector3 Min, Vector3 Max)?>? FrameSelection { get; set; }
    // Extra words for `view3d info` (what the editor's overlays show).
    public Func<string>? Describe { get; set; }
    // The editor's own toolbar items (View3D.Toolbar.cs): on the left, and before the shading
    // modes on the right. When the strip is too narrow they go into its overflow menu first.
    public IReadOnlyList<View3DToolbarItem> ToolbarLeft { get; set; } = [];
    public IReadOnlyList<View3DToolbarItem> ToolbarRight { get; set; } = [];

    public Rect Bounds => _editor.Document.Bounds.Translate(_editor.Document.Position);
    // Where the view is drawn, in the workspace (the camera's lens fills it), and its size in
    // pixels; UpdateViewRect sets both from the last frame's layout.
    public Rect ViewRect { get; private set; }
    public Vector2 ViewSize => Orbit.ViewSize;
    public Matrix4x4 ViewProjection { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 ToWorkspace { get; private set; } = Matrix4x4.Identity;
    // The mouse is over the view itself: not over its toolbar, its navigation gizmo or buttons,
    // an open menu or a panel beside it.
    public bool IsOverScene => UI.IsHovered(Workspace.SceneWidgetId) && Workspace.IsMouseOverViewport && !UI.IsHovered(WidgetIds.Toolbar) &&
        !UI.IsHovered(WidgetIds.BottomPanel) && !UI.IsPopupMenuOpen() && !IsOverNavigation && !IsOverTools;
    // The widget of a panel an editor draws along the bottom of the view (the mesh editor's
    // Animate timeline): the mouse over it is not over the scene.
    public static WidgetId BottomPanel => WidgetIds.BottomPanel;
    public bool IsOverToolbar => UI.IsHovered(WidgetIds.Toolbar);
    // A view drag runs (orbit, pan, zoom) or a press on the navigation gizmo or buttons is held.
    public bool IsDragging => Orbit.IsDragging || _navPress != View3DNavPart.None;
    // The button that drag holds (the navigation gizmo's press: the left), or None.
    public InputCode DragButton => Orbit.IsDragging ? Orbit.DragButton : _navPress != View3DNavPart.None ? InputCode.MouseLeft : InputCode.None;

    // ---- framing ----

    // What Frame fits: a box (a mesh's bounds) or a sphere (an effect's preview radius).
    public void SetFrame(Vector3 min, Vector3 max)
    {
        _frameBox = (min, max);
        _frameSphere = null;
    }

    public void SetFrame(Vector3 center, float radius)
    {
        _frameSphere = (center, radius);
        _frameBox = null;
    }

    // The orbit onto the frame (target and distance), the workspace left as it is.
    // Nested in context, the frame where the context frame puts it; a view that took its
    // parent's camera (AdoptView) keeps it until a Frame.
    public void FitOrbit()
    {
        if (_heldCamera) return;
        if (_frameSphere is { } s) Orbit.FrameSphere(InContext ? Vector3.Transform(s.Center, ContextFrame) : s.Center, s.Radius * ContextScale);
        else if (_frameBox is { } b)
        {
            var (min, max) = WorldBox(b.Min, b.Max);
            Orbit.Frame(min, max);
        }
        else
        {
            var (min, max) = WorldBox(-Vector3.One * 0.5f, Vector3.One * 0.5f);
            Orbit.Frame(min, max);
        }
    }

    // The Frame command: the orbit onto the frame and the document filling the workspace.
    public void Frame()
    {
        _heldCamera = false;
        Orbit.StopOrbit();
        if (Options.FrameAngles is { } angles)
        {
            Orbit.Yaw = angles.X;
            Orbit.Pitch = angles.Y;
        }
        UpdateViewRect();
        FitOrbit();
        if (FrameWorkspace != null) FrameWorkspace();
        else Workspace.FrameRect(Bounds);
    }

    // Blender's View Selected: the editor's selection (FrameSelection: its bounds, null without
    // one) framed tightly on its own size, exactly as Frame frames the whole (a small face fills
    // the view as a big one does; a point or a sliver as OrbitView.MinFrameHalfSize), else Frame.
    public void FrameSelected()
    {
        if (FrameSelection?.Invoke() is not { } box)
        {
            Frame();
            return;
        }
        Orbit.StopOrbit();
        _heldCamera = false;
        // The whole's radius stays the orbit's (the far plane takes in the whole mesh); the
        // target and the distance are the selection's (OrbitView.FrameSelection).
        UpdateViewRect();
        FitOrbit();
        var (min, max) = WorldBox(box.Min, box.Max);
        Orbit.FrameSelection(min, max);
        if (FrameWorkspace != null) FrameWorkspace();
        else Workspace.FrameRect(Bounds);
    }

    // ---- commands, menu, input ----

    // The view's commands, their shortcuts the controls' key bindings; extraFrameKeys: an
    // editor's own older keys for Frame (F; dropped where Frame Selected has them, as in
    // ApplyBlender, where F is Frame Selected, which frames the whole without a selection).
    public Command[] Commands(params KeyBinding[] extraFrameKeys)
    {
        var selectedKeys = View3DControls.Shortcuts(View3DAction.FrameSelected) ?? [];
        var frameKeys = new List<KeyBinding>(View3DControls.Shortcuts(View3DAction.FrameAll) ?? []);
        foreach (var key in extraFrameKeys)
            if (!Array.Exists(selectedKeys, k => k.Key == key.Key && k.Ctrl == key.Ctrl && k.Alt == key.Alt && k.Shift == key.Shift))
                frameKeys.Add(key);
        return
        [
            Command("Exit Edit Mode", View3DAction.ToggleEditMode, Workspace.EndEdit),
            new Command(Options.FrameLabel, Frame, frameKeys.Count > 0 ? [.. frameKeys] : null),
            Command("Frame Selected", View3DAction.FrameSelected, FrameSelected),
            Command("View Front", View3DAction.ViewFront, () => Orbit.SetNamedView("front")),
            Command("View Back", View3DAction.ViewBack, () => Orbit.SetNamedView("back")),
            Command("View Right", View3DAction.ViewRight, () => Orbit.SetNamedView("right")),
            Command("View Left", View3DAction.ViewLeft, () => Orbit.SetNamedView("left")),
            Command("View Top", View3DAction.ViewTop, () => Orbit.SetNamedView("top")),
            Command("View Bottom", View3DAction.ViewBottom, () => Orbit.SetNamedView("bottom")),
            Command("Toggle Orthographic", View3DAction.ToggleOrthographic, Orbit.ToggleOrthographic),
            Command("View Camera", View3DAction.ViewCamera, ViewCamera),
            Command("Redo", View3DAction.Redo, () => Undo.DoRedo()),
            Command("Toggle Grid", View3DAction.ToggleGrid, ToggleGrid),
            // The navigation scheme (saved; the editing keys are the same in both).
            new Command("Navigation: Unreal", () => SetNavigation(View3DNavigation.Unreal)),
            new Command("Navigation: Blender", () => SetNavigation(View3DNavigation.Blender)),
            .. ShadingCommands(),
            .. TransformCommands(),
        ];
    }

    private void SetNavigation(View3DNavigation navigation)
    {
        Orbit.StopOrbit();
        View3DControls.SetNavigation(navigation);
        Log.Info($"3D view navigation: {navigation}");
    }

    // Numpad 0: the editor's handler, else through the active camera and back (View3D.Lens.cs).
    private void ViewCamera()
    {
        if (ViewCameraAction != null) ViewCameraAction();
        else ToggleLensView();
    }

    private IEnumerable<Command> ShadingCommands()
    {
        if (Options.XRay) yield return Command("Toggle X-Ray", View3DAction.ToggleXRay, () => ToggleXRay());
        if (Supports(View3DShading.Wireframe))
        {
            yield return Command("Toggle Wireframe", View3DAction.ToggleWireframe, ToggleWireframe);
            yield return new Command("Shading: Wireframe", () => PressShading(View3DShading.Wireframe));
        }
        if (Supports(View3DShading.Solid)) yield return new Command("Shading: Solid", () => PressShading(View3DShading.Solid));
        if (Supports(View3DShading.Material)) yield return new Command("Shading: Material Preview", () => PressShading(View3DShading.Material));
    }

    private static Command Command(string name, View3DAction action, Action handler) =>
        new(name, handler, View3DControls.Shortcuts(action));

    // The view's drags and wheel; an editor takes its own presses (handles) first.
    public void UpdateInput()
    {
        View3DControls.Sync();
        // The orbit's step per pixel follows the display's scale (Blender's turntable).
        Orbit.PixelScale = ScaleFactor;
        if (IsTransforming)
        {
            // A transform started during a view drag (G while looking): the drag ends (its
            // relative mouse let go), the transform has the mouse.
            if (Orbit.IsDragging) Orbit.StopOrbit();
            _navHover = View3DNavPart.None;
            UpdateTransformInput();
            return;
        }
        if (IsModal)
        {
            UpdateModalInput();
            return;
        }
        UpdateNavigationInput();
        var over = IsOverScene;
        if (over && Options.CrosshairCursor) EditorCursor.SetCrosshair();
        UpdateOrbitInput(over, Options.LeftOrbits);
    }

    // The orbit's drags and wheel, with the camera speed and look sensitivity every view shares
    // (saved); the wheel during a fly or a look changes the speed, shown for a moment (Unity's
    // notification).
    private void UpdateOrbitInput(bool over, bool leftOrbits)
    {
        Orbit.CameraSpeed = Editor3DViewSettings.CameraSpeed;
        Orbit.LookSensitivity = Editor3DViewSettings.LookSensitivity;
        Orbit.UpdateInput(over, leftOrbits, panZoom: true, ViewRect);
        if (Orbit.CameraSpeed != Editor3DViewSettings.CameraSpeed) SetCameraSpeed(Orbit.CameraSpeed);
    }

    // How long the camera speed shows in the view after it changes, seconds.
    public const float CameraSpeedNoteSeconds = 1f;
    private float _cameraSpeedNoteUntil = float.NegativeInfinity;

    // The shared camera speed (saved), shown in the view for CameraSpeedNoteSeconds.
    public void SetCameraSpeed(float speed)
    {
        Editor3DViewSettings.CameraSpeed = speed;
        Orbit.CameraSpeed = Editor3DViewSettings.CameraSpeed;
        _cameraSpeedNoteUntil = Time.TotalTime + CameraSpeedNoteSeconds;
    }

    // The note's text while it shows, else null (Unity's: two decimals under 10).
    public string? CameraSpeedNote => Time.TotalTime < _cameraSpeedNoteUntil ? CameraSpeedText(Orbit.CameraSpeed) : null;

    public static string CameraSpeedText(float speed) =>
        "Camera speed " + speed.ToString(speed < 0.1f ? "0.000" : "0.00", CultureInfo.InvariantCulture);

    // While the orbit's fly drag is held (OrbitView.IsFlyDrag) the fly keys are the view's (View3DControls,
    // OrbitView.Fly): taken before the editor's keys and the commands see them.
    public void CaptureFlyKeys() => CaptureFlyKeys(Orbit);

    public static void CaptureFlyKeys(OrbitView orbit)
    {
        if (orbit.IsFlyDrag && Input.IsButtonDownRaw(orbit.DragButton))
            View3DControls.ConsumeFlyKeys();
    }

    // The view rectangle from the last frame's layout: the editor's ViewArea or the viewport
    // between the panels, less the toolbar strip along its top, in the workspace and in pixels.
    // Before a layout, the whole render target.
    public void UpdateViewRect()
    {
        Orbit.PixelScale = ScaleFactor;
        var area = ViewArea?.Invoke() ?? default;
        if (!(area.Width > 0f && area.Height > 0f)) area = Workspace.ViewportRect;
        var toolbar = UI.GetElementWorldRect(WidgetIds.Toolbar);
        if (toolbar.Width > 0f && toolbar.Height > 0f && toolbar.Y <= area.Y + 1f && toolbar.Bottom > area.Y && toolbar.Bottom < area.Bottom - 1f)
            area = new Rect(area.X, toolbar.Bottom, area.Width, area.Bottom - toolbar.Bottom);
        _viewAreaUI = area;
        if (area.Width > 0f && area.Height > 0f && UI.Camera != null)
        {
            var screen = UI.Camera.WorldToScreen(area);
            var a = Workspace.Camera.ScreenToWorld(new Vector2(screen.X, screen.Y));
            var b = Workspace.Camera.ScreenToWorld(new Vector2(screen.X + screen.Width, screen.Y + screen.Height));
            ViewRect = Rect.FromMinMax(Vector2.Min(a, b), Vector2.Max(a, b));
            Orbit.ViewSize = new Vector2(screen.Width, screen.Height);
            return;
        }
        ViewRect = Workspace.Camera.WorldBounds;
        Orbit.ViewSize = TargetPixels;
    }

    // ---- drawing ----

    // This frame's camera and projections; the view becomes the one the script verb drives.
    // Begin does it (PrepareFrame) unless it was done this frame before anything was drawn (an
    // editor's pass of its own needing the projection, View3D.Outline.cs), then draws the
    // background, the backdrops and the navigation gizmo.
    public void Begin()
    {
        if (_preparedFrame != Time.FrameCount) PrepareFrame();
        _preparedFrame = -1;
        DrawBackground();
        DrawNestedBackdrops();
        DrawNavigation();
    }

    private int _preparedFrame = -1;

    public void PrepareFrame()
    {
        _preparedFrame = Time.FrameCount;
        _active = this;
        UpdateViewRect();
        if (!_restoreLooked) RestoreRemembered();
        if (Options.FrameOnEnter && !_workspaceFramed && UI.GetElementWorldRect(Workspace.SceneWidgetId).Width > 0)
        {
            // The editor fitted the orbit before the layout was known: again at the view's aspect.
            if (!Restored) FitOrbit();
            FrameWorkspaceOnEnter();
            _workspaceFramed = true;
        }
        if (_workspaceFramed) _lastWorkspace = (Workspace.ViewportCenterWorld, Workspace.Zoom);
        // Looking through a camera (View3D.Lens.cs): the orbit on it, or left by navigation.
        UpdateLensView();
        // The far plane takes in the grid, out to its faded edge.
        Orbit.UpdateCamera(_cameraReach = ShowGrid ? View3DGrid.Reach(Orbit, GridCenter, Options.Grid) : 0f);
        var rect = ViewRect;
        WorldViewProjection = Orbit.ViewProjection(rect);
        WorldToWorkspace = Orbit.ToWorkspace(rect);
        // Nested in context: the editor's own space where its parent has it (View3D.Nested.cs).
        BeginContext();
    }

    public void DrawGrid()
    {
        if (!ShowGrid || EditorAutomation.OmitGridInShot) return;
        View3DGrid.Draw(this, GridCenter, Options.GridLayer, Options.Grid, GridScroll);
    }

    // ---- overlays ----

    // The world size of one render-target pixel: at one metre of depth in perspective, anywhere
    // in orthographic. The projection maps the camera's view onto the view rectangle, so a pixel
    // is the view's height over the rectangle's height in pixels.
    public float PixelScale
    {
        get
        {
            var rectPixels = ViewSize.Y;
            if (rectPixels <= 0f) return 0f;
            // In the editor's own units (a context frame's scale taken out).
            return (Orbit.Perspective
                ? 2f * MathF.Tan(Camera.FieldOfView * 0.5f) / rectPixels
                : Orbit.OrthographicHeight / rectPixels) / ContextScale;
        }
    }

    // The angles the view rectangle shows (what a person sees), measured through this frame's
    // projection: the lens's vertical field of view and the aspect's horizontal one.
    // `info`'s check that the orbit point is in the view's centre: where the last frame drew the
    // target and where the view rectangle's centre is, window pixels.
    private string TargetShownText()
    {
        var center = Workspace.Camera.WorldToScreen(ViewRect.Center);
        return Project(WorldViewProjection, TargetPixels, Orbit.Target, out var pixel)
            ? FormattableString.Invariant($" target shown at {ViewToWindow(pixel).X:0.#} {ViewToWindow(pixel).Y:0.#} px (view centre {center.X:0.#} {center.Y:0.#})")
            : " target behind the eye";
    }

    public Vector2 ShownFieldOfView => MeasureFieldOfView(WorldToWorkspace, ViewRect, Orbit.Eye, Orbit.Perspective, Orbit.Distance);

    // The horizontal (X) and vertical (Y) angles between the rays through a rectangle's opposite
    // edge middles, unprojected through toWorkspace (model to workspace) from the eye. In
    // orthographic the rays are parallel: the angle the extents subtend at the target's distance
    // (the lens its height is taken from).
    public static Vector2 MeasureFieldOfView(Matrix4x4 toWorkspace, Rect rect, Vector3 eye, bool perspective, float targetDistance)
    {
        if (!Matrix4x4.Invert(toWorkspace, out var inverse) || rect.Width == 0f || rect.Height == 0f) return Vector2.Zero;
        Vector3 Point(float x, float y)
        {
            // A point on the far side of the eye's depth range: workspace (x, y) at clip depth 0.5.
            var p = Vector4.Transform(new Vector4(x, y, 0.5f, 1f), inverse);
            return new Vector3(p.X, p.Y, p.Z) / p.W;
        }
        float Angle(Vector3 a, Vector3 b)
        {
            if (perspective)
            {
                var da = Vector3.Normalize(a - eye);
                var db = Vector3.Normalize(b - eye);
                return MathF.Acos(Math.Clamp(Vector3.Dot(da, db), -1f, 1f));
            }
            return 2f * MathF.Atan2(Vector3.Distance(a, b) * 0.5f, targetDistance);
        }
        var c = rect.Center;
        var vertical = Angle(Point(c.X, rect.Y), Point(c.X, rect.Bottom));
        var horizontal = Angle(Point(rect.X, c.Y), Point(rect.Right, c.Y));
        return new Vector2(horizontal, vertical);
    }

    // What the overlay shaders need of this frame's view: depth-tested and pulled toward the eye.
    public OverlayView3D Overlay(float depthOffsetPixels = OverlayView3D.DefaultDepthOffsetPixels) =>
        OverlayView3D.Create(TargetPixels, Eye, -Direction, Orbit.Perspective, PixelScale, depthOffsetPixels);

    // The overlays' see-through: null follows the view's X-ray (XRayActive: what the surfaces
    // hide shows with the X-ray alpha taken away, Blender's XrayFade); true shows what the scene
    // hides too, behindFade of its alpha taken away (default none); false: depth-tested only.

    // Lines at a width in pixels (their own widths where they have one), alpha blended.
    public void DrawLines(LineMesh3D? lines, float widthPixels, bool? seeThrough = null, ushort layer = OverlayLayer, ushort order = 0,
        float? behindFade = null)
    {
        var shader = View3DShaders.Line;
        if (lines == null || shader == null) return;
        var fade = BehindFade(seeThrough, behindFade);
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetLayer(layer);
            var view = Overlay().WithSize(widthPixels);
            lines.Draw(ViewProjection, view, order);
            if (!float.IsNaN(fade))
            {
                Graphics.SetDepthMode(DepthMode.Behind);
                lines.Draw(ViewProjection, view.WithFade(fade), order);
            }
            Graphics.SetCamera(Workspace.Camera);
        }
    }

    // Round dots at a diameter in pixels (their own where they have one), alpha blended.
    public void DrawPoints(PointMesh3D? points, float diameterPixels, bool? seeThrough = null, ushort layer = OverlayLayer, ushort order = 1,
        float? behindFade = null)
    {
        var shader = View3DShaders.Point;
        if (points == null || shader == null) return;
        var fade = BehindFade(seeThrough, behindFade);
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetLayer(layer);
            var view = Overlay().WithSize(diameterPixels);
            points.Draw(ViewProjection, view, order);
            if (!float.IsNaN(fade))
            {
                Graphics.SetDepthMode(DepthMode.Behind);
                points.Draw(ViewProjection, view.WithFade(fade), order);
            }
            Graphics.SetCamera(Workspace.Camera);
        }
    }

    // Every drag of the view ends without doing anything more: a look, orbit, pan or dolly (its
    // relative mouse let go, the cursor back where the press was, a fly ended) and a press held on
    // the navigation gizmo. Leaving the editor (Tab with the look's button still held) ends them,
    // so nothing of the view's holds the mouse after it.
    public void EndDrags()
    {
        Orbit.StopOrbit();
        _navPress = View3DNavPart.None;
        _navHover = View3DNavPart.None;
        _navDragged = false;
    }

    public void Dispose()
    {
        EndDrags();
        if (_active == this) _active = null;
        DisposeShading();
        DisposeSelect();
        DisposeOutline();
        CancelModal();
        DisposeTransform();
    }

    // ---- automation ----

    private static bool _verbsRegistered;
    private static (Rect Rect, Vector2 Size)? _infoRect;      // the view where `view3d info` last found it

    public static void RegisterScriptVerbs()
    {
        if (_verbsRegistered) return;
        _verbsRegistered = true;
        EditorAutomation.RegisterVerb("view3d", RunVerb);
        EditorAutomation.RegisterVerb("meshview", RunVerb);
        RegisterStates();
        // A tool chosen in a view's tool column is written at once (View3D.Tools.cs), as the
        // kit's hidden parts are: a crash or an automated run's end keeps it.
        Editor3DViewSettings.ToolChanged ??= SaveToolChoice;
    }

    private static void SaveToolChoice()
    {
        if (string.IsNullOrEmpty(NoZ.Editor.Project.Path)) return;
        try { UserSettings.Save(); }
        catch (Exception e) { Log.Warning("3D view: the tool chosen was not saved: " + e.Message); }
    }

    //   view3d front|back|side|left|top|bottom|iso|persp|ortho|frame [selected]
    //   view3d yaw <deg> pitch <deg> [distance <x>]      distance in view radii from the target
    //   view3d camera <yaw> <pitch> <distance m> <x> <y> <z> [persp|ortho]   the whole view at once:
    //                                                    the angles, the distance in meters and the
    //                                                    target (what a note's go-back step gives,
    //                                                    View3D.Annotate.cs)
    //   view3d grid 0|1
    //   view3d shading wireframe|solid|material          a press of that button: the choice this
    //                                                    kind of view keeps (saved), or what the
    //                                                    editor's mode makes it mean (ShadingButtons,
    //                                                    View3D.ShadingButtons.cs: UV paint's wire)
    //   view3d shading hover <mode>                      the mouse on that button (then `click`)
    //   view3d xray 0|1 [alpha]                          the shown shading's X-ray (Material: Solid's), saved
    //   view3d gradients [on|off|toggle]                 logs or sets Gradient Shading (saved; its
    //                                                    button's handler: refused while it is greyed
    //                                                    out, View3D.Gradients.cs)
    //   view3d info                                      logs the view (and the editor's Describe);
    //                                                    remembers where the view's rectangle is
    //   view3d fly <forward> <right> <up> <seconds> [fast]   flies as the fly keys held that
    //                                                    long from rest (each -1..1), then let go
    //                                                    (the glide to rest): the eye and the
    //                                                    orbit point move together; logs the
    //                                                    distance held, the speed at release and
    //                                                    the glide
    //   view3d speed [<0.01..2>]                         logs or sets the camera speed (saved; the
    //                                                    wheel's during a fly)
    //   view3d orbit <dx> <dy>                           an orbit drag by those pixels, about the target
    //                                                    (OrbitView.OrbitRadiansPerPixel a pixel)
    //   view3d zoom <notches>                            the wheel (up nearer, OrbitView.WheelZoom):
    //                                                    Blender's dolly toward the target, or
    //                                                    Unreal's step forward that carries the
    //                                                    target ahead once reached
    //   view3d look <dx> <dy>                            a look drag by those pixels, about the eye
    //                                                    (OrbitView.LookRadiansPerPixel a pixel)
    //   view3d navigation [unreal|blender]               logs or sets the navigation scheme (saved)
    //   view3d proportional [on|off|toggle|size <m>]     logs or sets proportional editing (O) and
    //                                                    its size (View3D.Transform.cs "proportional")
    //   view3d orientation [global|local|normal|cycle]   logs or sets what X / Y / Z lock to in a
    //                                                    transform (saved; cycle = toggle = L and the
    //                                                    orientation button: Global, Local, Normal;
    //                                                    a mode without the one set falls back)
    //   view3d tools                                     logs the mode's tools (View3D.Tools.cs), the
    //                                                    chosen and the lit one
    //   view3d tool <name> | tool hover <name>           a press of that tool's button (chosen, kept
    //                                                    in the settings) | the mouse on it (then a
    //                                                    `wait` for its tooltip)
    //   view3d gizmo [hover <part>]                      logs the navigation gizmo (its parts'
    //                                                    pixels, what is lit), or puts the mouse
    //                                                    on a part: x|-x|y|-y|z|-z|disc|zoom|pan|persp
    //   view3d expect tool <name> (the lit one) | tool chosen <name> |
    //       orientation global|local|normal (the setting) | gradients on|off|disabled (greyed out) |
    //       shading <mode> | button <mode> on|off | camera <yaw> <pitch> <distance> persp|ortho [tolerance] |
    //       restored|framed | view front|back|right|left|top|bottom|none | projection persp|ortho |
    //       gizmo hover <part>|none | rect same |
    //       target <x> <y> <z> [tol] | frame <x> <y> <z> [tol] | frame all
    //                                                    fails otherwise (target: the orbit's
    //                                                    target; frame: the centre of what Frame
    //                                                    Selected frames, FrameSelection; frame all:
    //                                                    it has no selection and frames the whole)
    //                                                    (restored: the view came
    //                                                    back to a remembered one, View3D.Memory.cs;
    //                                                    rect same: the view's rectangle where the
    //                                                    last `info` found it, e.g. during a G)
    private static string? RunVerb(string[] args)
    {
        var name = args.Length > 0 ? args[0] : "view3d";
        var view = _active;
        if (view == null) return $"{name}: no 3D view is open";
        var orbit = view.Orbit;
        if (args.Length < 2) return $"{name}: front|back|side|left|top|bottom|iso|persp|ortho|frame [selected] | yaw <deg> pitch <deg> [distance <radii>] | camera <yaw> <pitch> <distance m> <x> <y> <z> [persp|ortho] | grid 0|1 | shading [hover] wireframe|solid|material | xray 0|1 [alpha] | gradients [on|off|toggle] | shine [on|off|toggle] | info | gizmo [hover <part>] | fly <forward> <right> <up> <seconds> [fast] | speed [<0.01..2>] | orbit <dx> <dy> | look <dx> <dy> | zoom <notches> | navigation [unreal|blender] | orientation [global|local|normal|cycle] | proportional [on|off|toggle|size <m>] | tools | tool [hover] <name> | expect tool [chosen] <name>|orientation global|local|normal|proportional on|off|proportional size <m>|gradients on|off|disabled|shine on|off|disabled|shading <mode>|button <mode> on|off|camera <yaw> <pitch> <distance> persp|ortho [tolerance]|restored|framed|view <name>|projection persp|ortho|gizmo hover <part>|rect same|target <x> <y> <z> [tolerance]";
        switch (args[1])
        {
            case "frame":
                if (args.Length > 2 && args[2] == "selected") view.FrameSelected();
                else view.Frame();
                return null;
            case "info":
                _infoRect = (view.ViewRect, view.ViewSize);
                var extra = view.Describe?.Invoke();
                var shading = view.Shading;
                var chosen = view.ChosenShading;
                var shadingText = ShadingName(shading) + (shading != chosen ? $" (chosen {ShadingName(chosen)}, not offered here)" : "") +
                    (shading == View3DShading.Wireframe ? FormattableString.Invariant($" ({view.WireEdgeCount} edges)") : "");
                var cam = orbit.Camera;
                Log.Info(FormattableString.Invariant(
                    $"{name}: navigation {View3DControls.Scheme}, yaw {orbit.Yaw * 180 / MathF.PI:0.#} pitch {orbit.Pitch * 180 / MathF.PI:0.#} distance {orbit.Distance / orbit.Radius:0.##} radii {(orbit.Perspective ? "perspective" : "orthographic")}, camera {{distance {orbit.Distance:0.####} radius {orbit.Radius:0.####} target {orbit.Target.X:0.###} {orbit.Target.Y:0.###} {orbit.Target.Z:0.###} eye {orbit.Eye.X:0.###} {orbit.Eye.Y:0.###} {orbit.Eye.Z:0.###}{(orbit.IsFlying ? " flying" : "")}{view.TargetShownText()} wheel step {orbit.WheelStepLength():0.####} fly speed {orbit.FlySpeed(false):0.###} m/s (camera speed {orbit.CameraSpeed:0.###}, size x{orbit.FlySizeFactor:0.###}){(orbit.IsGliding ? " gliding" : "")} look {orbit.LookRadiansPerPixel * 180 / MathF.PI:0.####} deg/px (sensitivity {orbit.LookSensitivity:0.##}) orbit {orbit.OrbitRadiansPerPixel * 180 / MathF.PI:0.####} deg/px (scale {orbit.PixelScale:0.##}) fov {cam.FieldOfView * 180 / MathF.PI:0.##} shown fov {view.ShownFieldOfView.Y * 180 / MathF.PI:0.##} x {view.ShownFieldOfView.X * 180 / MathF.PI:0.##}, view {view.ViewSize.X:0}x{view.ViewSize.Y:0} px at {view.ViewRect.X:0.###} {view.ViewRect.Y:0.###} near {cam.NearClip:0.#####} far {cam.FarClip:0.###} ortho height {orbit.OrthographicHeight:0.####}}}, workspace {Workspace.Camera.Position.X:0.###} {Workspace.Camera.Position.Y:0.###} zoom {Workspace.Zoom:0.###}{(view.Restored ? " (remembered view)" : "")}, grid {(view.ShowGrid ? "on" : "off")}, orientation {OrientationName(Editor3DViewSettings.Orientation)}{view.LocalAxesText()}, shading {shadingText}, {view.XRayText()}, {view.GradientsText()}, {view.ShineText()}, {view.LensText()}, cursor {EditorCursor.SceneCursor}, toolbar {ViewToolbar.Width(WidgetIds.Toolbar):0} px{view.ToolbarFold switch { View3DToolbarFold.EditorItems => " (editor items in its overflow menu)", View3DToolbarFold.EditorItemsAndShading => view.ToolbarLeft.Count + view.ToolbarRight.Count > 0 ? " (editor items and shading in its overflow menu)" : " (shading in its overflow menu)", _ => "" }}{(string.IsNullOrEmpty(extra) ? "" : ", " + extra)}"));
                return null;
            case "gizmo":
                return view.NavigationVerb(name, args);
            case "camera":
                return view.SetCameraVerb(name, args);
            case "fly":
            {
                if (args.Length < 6) return $"{name}: fly <forward> <right> <up> <seconds> [fast]";
                Span<float> v = stackalloc float[4];
                for (var i = 0; i < 4; i++)
                    if (!float.TryParse(args[2 + i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !float.IsFinite(v[i]))
                        return $"{name}: '{args[2 + i]}' is not a number";
                orbit.StopOrbit();
                var from = orbit.Target;
                orbit.Fly(new Vector3(Math.Clamp(v[1], -1f, 1f), Math.Clamp(v[2], -1f, 1f), Math.Clamp(v[0], -1f, 1f)), MathF.Max(v[3], 0f), args.Length > 6 && args[6] == "fast");
                var held = orbit.Target;
                var speed = orbit.FlyVelocity.Length();
                // Let go: the glide to rest (Unity's ease-out).
                orbit.Glide(OrbitView.FlyEaseSeconds);
                orbit.EndFly();
                Log.Info(FormattableString.Invariant($"{name}: fly {v[3]:0.###} s held: {Vector3.Distance(from, held):0.####} m, {speed:0.###} m/s at release (start {orbit.FlySpeed(args.Length > 6 && args[6] == "fast"):0.###} m/s, camera speed {orbit.CameraSpeed:0.###}, size x{orbit.FlySizeFactor:0.###}); glide {Vector3.Distance(held, orbit.Target):0.####} m; total {Vector3.Distance(from, orbit.Target):0.####} m"));
                return null;
            }
            case "speed":
            {
                if (args.Length < 3)
                {
                    Log.Info(FormattableString.Invariant($"{name}: camera speed {orbit.CameraSpeed:0.###} (fly start {orbit.FlySpeed(false):0.###} m/s)"));
                    return null;
                }
                if (!float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var cameraSpeed) || !float.IsFinite(cameraSpeed))
                    return $"{name}: speed [<{Editor3DViewSettings.CameraSpeedMin}..{Editor3DViewSettings.CameraSpeedMax}>] (the camera speed, saved)";
                view.SetCameraSpeed(cameraSpeed);
                return null;
            }
            case "orbit":
            {
                if (args.Length < 4 ||
                    !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var dx) ||
                    !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var dy) ||
                    !float.IsFinite(dx) || !float.IsFinite(dy))
                    return $"{name}: orbit <dx> <dy> (pixels, as a drag)";
                orbit.StopOrbit();
                orbit.LookSensitivity = Editor3DViewSettings.LookSensitivity;
                var (oyaw, opitch) = (orbit.Yaw, orbit.Pitch);
                orbit.OrbitBy(new Vector2(dx, dy));
                Log.Info(FormattableString.Invariant($"{name}: orbit {dx:0.##} {dy:0.##} px turned yaw {(oyaw - orbit.Yaw) * 180 / MathF.PI:0.###} pitch {(orbit.Pitch - opitch) * 180 / MathF.PI:0.###} degrees ({orbit.OrbitRadiansPerPixel * 180 / MathF.PI:0.####} deg/px at scale {orbit.PixelScale:0.##})"));
                return null;
            }
            case "zoom":
            {
                if (args.Length < 3 || !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var notches) || !float.IsFinite(notches))
                    return $"{name}: zoom <notches> (the wheel's, up nearer)";
                orbit.WheelZoom(notches);
                return null;
            }
            case "look":
            {
                if (args.Length < 4 ||
                    !float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var dx) ||
                    !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var dy) ||
                    !float.IsFinite(dx) || !float.IsFinite(dy))
                    return $"{name}: look <dx> <dy> (pixels, as a look drag)";
                orbit.StopOrbit();
                orbit.LookSensitivity = Editor3DViewSettings.LookSensitivity;
                var (yaw0, pitch0) = (orbit.Yaw, orbit.Pitch);
                orbit.LookBy(new Vector2(dx, dy));
                Log.Info(FormattableString.Invariant($"{name}: look {dx:0.##} {dy:0.##} px turned yaw {(yaw0 - orbit.Yaw) * 180 / MathF.PI:0.###} pitch {(orbit.Pitch - pitch0) * 180 / MathF.PI:0.###} degrees ({orbit.LookRadiansPerPixel * 180 / MathF.PI:0.####} deg/px at scale {orbit.PixelScale:0.##})"));
                return null;
            }
            case "navigation":
            {
                if (args.Length < 3)
                {
                    Log.Info($"{name}: navigation {View3DControls.Scheme}");
                    return null;
                }
                if (!Enum.TryParse<View3DNavigation>(args[2], true, out var navigation) || !Enum.IsDefined(navigation))
                    return $"{name}: navigation unreal|blender";
                view.SetNavigation(navigation);
                return null;
            }
            case "orientation":
            {
                if (args.Length < 3)
                {
                    Log.Info($"{name}: orientation {OrientationName(Editor3DViewSettings.Orientation)}{view.FallbackText(Editor3DViewSettings.Orientation)}{view.LocalAxesText()}");
                    return null;
                }
                if (args[2] is "toggle" or "cycle") return view.ToggleOrientation() ? null : $"{name}: orientation refused";
                if (!TryParseOrientation(args[2], out var orientation)) return $"{name}: orientation [global|local|normal|cycle]";
                view.SetOrientation(orientation);
                return null;
            }
            case "proportional":
            {
                string State() => $"{name}: proportional {(Editor3DViewSettings.Proportional ? "on" : "off")}, size {Editor3DViewSettings.ProportionalSize.ToString("0.####", CultureInfo.InvariantCulture)} m{(view.HasProportional ? "" : " (not here: the mesh editor's 1 / 2 / 3)")}";
                if (args.Length < 3)
                {
                    Log.Info(State());
                    return null;
                }
                if (args[2] == "size")
                {
                    if (args.Length < 4 || !float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var size)) return $"{name}: proportional size <metres>";
                    Editor3DViewSettings.ProportionalSize = size;
                    if (view.IsTransforming) view.Transform.Refresh();
                    Log.Info(State());
                    return null;
                }
                var done = args[2] switch
                {
                    "toggle" => view.ToggleProportional(),
                    "on" or "1" => view.SetProportional(true),
                    "off" or "0" => view.SetProportional(false),
                    _ => (bool?)null,
                };
                if (done == null) return $"{name}: proportional [on|off|toggle|size <m>]";
                return done.Value ? null : $"{name}: proportional refused: the editor's mode has none (the mesh editor's 1 / 2 / 3 have)";
            }
            case "gradients":
                return view.GradientsVerb(name, args);
            case "shine":
                return view.ShineVerb(name, args);
            case "tool" or "tools":
                return view.ToolVerb(name, args);
            case "grid" when args.Length > 2:
                if (args[2] is not ("0" or "1" or "on" or "off")) return $"{name}: grid 0|1";
                view.ShowGrid = args[2] is "1" or "on";
                return null;
            case "expect" when args.Length > 2:
                return view.Expect(name, args);
            case "shading":
            {
                // hover: the mouse on the button (then `click`); else a press of it (the mode's
                // meaning where an editor's mode gives one, ShadingButtons).
                var hover = args.Length > 3 && args[2] == "hover";
                if (args.Length < 3 || !TryParseShading(args[hover ? 3 : 2], out var mode))
                    return $"{name}: shading [hover] wireframe|solid|material";
                if (hover) return view.HoverShadingButton(name, mode);
                return view.PressShading(mode) ? null : $"{name}: this view doesn't offer {ShadingName(mode)} shading";
            }
            case "xray":
            {
                if (args.Length < 3 || args[2] is not ("0" or "1" or "on" or "off"))
                    return $"{name}: xray 0|1 [alpha 0..1]";
                float? alpha = null;
                if (args.Length > 3)
                {
                    if (!float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) || a < 0f || a > 1f)
                        return $"{name}: '{args[3]}' is not an alpha (0..1)";
                    alpha = a;
                }
                return view.SetXRay(args[2] is "1" or "on", alpha) ? null : $"{name}: this view doesn't offer X-ray";
            }
        }
        if (args.Length == 2)
            return orbit.SetNamedView(args[1]) ? null : $"{name}: unknown view '{args[1]}'";

        float? yaw = null, pitch = null, distance = null;
        for (var i = 1; i + 1 < args.Length; i += 2)
        {
            if (!float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return $"{name}: '{args[i + 1]}' is not a number";
            switch (args[i])
            {
                case "yaw": yaw = value; break;
                case "pitch": pitch = value; break;
                case "distance": distance = value; break;
                default: return $"{name}: unknown setting '{args[i]}' (yaw, pitch, distance)";
            }
        }
        orbit.StopOrbit();
        orbit.OrbitTo(yaw is { } y ? y * MathF.PI / 180 : orbit.Yaw, pitch is { } p ? Math.Clamp(p * MathF.PI / 180, -MathF.PI / 2, MathF.PI / 2) : orbit.Pitch);
        if (distance is { } d) orbit.Distance = MathF.Max(d, 0.05f) * orbit.Radius;
        return null;
    }
}

public sealed partial class View3D
{
    private string? Expect(string name, string[] args)
    {
        var orbit = Orbit;
        if (TryExpectNavigation(name, args, out var navError)) return navError;
        switch (args[2])
        {
            case "restored":
                return Restored ? null : $"{name}: expected a remembered view, the view was framed";
            case "rect" when args.Length > 3 && args[3] == "same":
            {
                if (_infoRect is not { } was) return $"{name}: expect rect same: no `{name} info` before it";
                return was.Rect == ViewRect && was.Size == ViewSize ? null : FormattableString.Invariant(
                    $"{name}: expected the view where it was ({was.Size.X:0}x{was.Size.Y:0} px at {was.Rect.X:0.###} {was.Rect.Y:0.###}), is {ViewSize.X:0}x{ViewSize.Y:0} px at {ViewRect.X:0.###} {ViewRect.Y:0.###}");
            }
            case "framed":
                return Restored ? $"{name}: expected a framed view, a remembered one came back" : null;
            case "proportional" when args.Length > 3:
            {
                if (args[3] == "size")
                {
                    if (args.Length < 5) return $"{name}: expect proportional size <m> [tolerance]";
                    var wantSize = float.Parse(args[4], CultureInfo.InvariantCulture);
                    var sizeTolerance = args.Length > 5 ? float.Parse(args[5], CultureInfo.InvariantCulture) : 1e-4f;
                    var size = Editor3DViewSettings.ProportionalSize;
                    return MathF.Abs(size - wantSize) <= sizeTolerance ? null : FormattableString.Invariant($"{name}: expected proportional size {wantSize}, is {size:0.####}");
                }
                if (args[3] is not ("on" or "off")) return $"{name}: expect proportional on|off|size <m>";
                var on = Editor3DViewSettings.Proportional ? "on" : "off";
                return on == args[3] ? null : $"{name}: expected proportional {args[3]}, is {on}";
            }
            case "orientation" when args.Length > 3:
            {
                if (!TryParseOrientation(args[3], out _)) return $"{name}: expect orientation global|local|normal";
                var have = OrientationName(Editor3DViewSettings.Orientation);
                return have == args[3] ? null : $"{name}: expected orientation {args[3]}, is {have}";
            }
            case "gradients" when args.Length > 3:
                if (args[3] is not ("on" or "off" or "disabled")) return $"{name}: expect gradients on|off|disabled";
                return GradientsName == args[3] ? null : $"{name}: expected gradients {args[3]}, is {GradientsName}";
            case "shine" when args.Length > 3:
                if (args[3] is not ("on" or "off" or "disabled")) return $"{name}: expect shine on|off|disabled";
                return ShineName == args[3] ? null : $"{name}: expected shine {args[3]}, is {ShineName}";
            case "tool" when args.Length > 3:
                return ExpectTool(name, args);
            case "grid" when args.Length > 3:
                if (args[3] is not ("on" or "off" or "1" or "0")) return $"{name}: expect grid on|off";
                return ShowGrid == (args[3] is "on" or "1") ? null : $"{name}: expected the grid {args[3]}, is {(ShowGrid ? "on" : "off")}";
            case "button" when args.Length > 4:
            {
                if (!TryParseShading(args[3], out var button) || args[4] is not ("on" or "off"))
                    return $"{name}: expect button wireframe|solid|material on|off";
                var lit = IsShadingLit(button);
                return lit == (args[4] == "on") ? null : $"{name}: expected the {ShadingName(button)} button {args[4]}, is {(lit ? "on" : "off")}";
            }
            case "shading" when args.Length > 3:
                if (!TryParseShading(args[3], out var want)) return $"{name}: expect shading wireframe|solid|material";
                return Shading == want ? null : $"{name}: expected shading {ShadingName(want)}, is {ShadingName(Shading)}";
            case "target" or "frame" when args.Length > 5:
            {
                // target: the orbit's target now; frame: the centre of what Frame Selected frames
                // (FrameSelection; `all` without one).
                static float Num(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN;
                var point = new Vector3(Num(args[3]), Num(args[4]), Num(args[5]));
                var tolerance = args.Length > 6 ? Num(args[6]) : 1e-3f;
                Vector3 have;
                if (args[2] == "target") have = orbit.Target;
                else if (FrameSelection?.Invoke() is { } box) have = (box.Min + box.Max) * 0.5f;
                else return $"{name}: expected Frame Selected to frame around {args[3]} {args[4]} {args[5]}, it frames all (no selection)";
                return Vector3.Distance(have, point) <= tolerance ? null : FormattableString.Invariant(
                    $"{name}: expected the {(args[2] == "target" ? "target" : "frame selected centre")} at {point.X:0.####} {point.Y:0.####} {point.Z:0.####}, is at {have.X:0.####} {have.Y:0.####} {have.Z:0.####}");
            }
            case "frame" when args.Length > 3 && args[3] == "all":
                return FrameSelection?.Invoke() is { } framed ? FormattableString.Invariant(
                    $"{name}: expected Frame Selected to frame all, it frames {framed.Min.X:0.####} {framed.Min.Y:0.####} {framed.Min.Z:0.####} .. {framed.Max.X:0.####} {framed.Max.Y:0.####} {framed.Max.Z:0.####}") : null;
            case "camera" when args.Length > 6:
            {
                static float Number(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN;
                var tolerance = args.Length > 7 ? Number(args[7]) : 0.1f;
                var yaw = orbit.Yaw * 180 / MathF.PI;
                var pitch = orbit.Pitch * 180 / MathF.PI;
                var distance = orbit.Distance / orbit.Radius;
                var perspective = args[6] is "persp" or "perspective";
                var yawOff = MathF.Abs(MathF.IEEERemainder(yaw - Number(args[3]), 360f));
                if (yawOff <= tolerance && MathF.Abs(pitch - Number(args[4])) <= tolerance && MathF.Abs(distance - Number(args[5])) <= tolerance * 0.1f &&
                    perspective == orbit.Perspective)
                    return null;
                return FormattableString.Invariant(
                    $"{name}: expected camera yaw {args[3]} pitch {args[4]} distance {args[5]} {args[6]}, is yaw {yaw:0.##} pitch {pitch:0.##} distance {distance:0.###} {(orbit.Perspective ? "persp" : "ortho")}");
            }
        }
        return $"{name}: expect tool [chosen] <name> | orientation global|local|normal | proportional on|off|size <m> [tolerance] | gradients on|off|disabled | shading <mode> | button <mode> on|off | grid on|off | camera <yaw> <pitch> <distance> persp|ortho [tolerance] | target <x> <y> <z> [tolerance] | frame <x> <y> <z> [tolerance] | frame all | restored | framed | view <name> | projection persp|ortho | gizmo hover <part> | rect same";
    }
}

// The base of every 3D document editor: the shared view, and what it needs of the workspace.
public abstract partial class View3DEditor : DocumentEditor
{
    protected View3DEditor(Document document, View3DOptions? options = null) : base(document)
    {
        View = new View3D(this, options);
        View3D.RegisterScriptVerbs();
    }

    public View3D View { get; }

    // Only the edited document shows (no other documents, names or references), without the
    // workspace's 2D grid; leaving restores the workspace's camera (Workspace isolation).
    public sealed override bool ForceIsolation => true;
    public sealed override bool ShowWorkspaceGrid => false;
    public override bool RequiresDepth => true;
    public override bool MiddleMouseOrbits => true;
    public override bool HandlesViewInput => true;
    public override void CaptureInput() => View.CaptureFlyKeys();
    public override InputCode ViewDragButton => View.DragButton;

    // The view's toolbar over the whole middle (an editor with panes there draws it itself).
    public override void UpdateUI() => View.ToolbarUI();

    public override void Dispose()
    {
        View.Remember();
        View.Dispose();
        base.Dispose();
    }
}
