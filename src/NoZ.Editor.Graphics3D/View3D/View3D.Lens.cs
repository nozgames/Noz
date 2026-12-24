//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Looking through an editor's camera (a .mesh's `cameras`, docs/MeshFormat.md "Cameras"):
//  the editor sets Lens each frame (the active camera's model frame, looking along its -Z with +Y
//  up, its vertical field of view and planes; null: no active camera) and the view shows it two
//  ways, both at the lens's aspect (the game frame's, LensAspect, 16:9, unless it says another: a
//  level's picture camera is square):
//
//    inset        bottom right of the view, LensInsetShare of its width (above a bottom panel),
//                 a thin frame and the camera's name: what the camera sees, the editor's shown
//                 meshes (DrawLensContent) in Material Preview whatever the view's shading (Studio
//                 light, or the scene world when it is on), no grid, bones or overlays. A UI
//                 Scene element (the workspace's own render-texture machinery): rendered only
//                 when the UI draws, after the editor's Update has made this frame's meshes;
//                 nothing at all while no camera is active or the view looks through it. It is
//                 not a widget, so the clicks under it stay the view's.
//    camera view  Blender's numpad 0 (View3DAction.ViewCamera, ToggleLensView): the orbit is put
//                 on the camera every frame (its eye at the camera's position, looking along its
//                 -Z; a camera's roll is not shown: the orbit has none) with a lens wide enough
//                 that the camera's own field of view fills a 16:9 frame in the middle of the
//                 view (LensFrameShare of the room); outside it is darkened (Blender's
//                 passepartout) and the frame outlined, its name over its top left corner (UI
//                 rectangles over the view, LensViewUI).
//    crosshair    both show a small crosshair at the frame's centre, the camera's optical axis
//                 (where the game aims): a plus with a centre gap, off-white over a thin dark
//                 outline, UI rectangles on top (no depth test); the inset's scales with it.
//                 Picking, G and R work as ever (it is the orbit's view). Any navigation (orbit,
//                 pan, zoom, fly, a named view, frame) leaves it from where the camera is
//                 (Blender's ED_view3d_persp_switch_from_camera), the view's own lens back.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

// A camera to look through: its model frame (rotation and position; it looks along its -Z, +Y
// up), the vertical field of view (radians), its near and far planes and its picture's aspect.
public readonly record struct View3DLens(string Name, Matrix4x4 Frame, float FovY, float Near, float Far, float Aspect = View3D.LensAspect)
{
    public Vector3 Eye => Frame.Translation;
    // The frame's +Z axis: from what it looks at toward the eye.
    public Vector3 Back => Vector3.Normalize(new Vector3(Frame.M31, Frame.M32, Frame.M33));
    public Matrix4x4 View => Matrix4x4.Invert(Frame, out var view) ? view : Matrix4x4.Identity;
    public Matrix4x4 Projection(float aspect) => global::NoZ.Graphics3D.Perspective(FovY, aspect, Near, Far);
}

public sealed partial class View3D
{
    // The game frame's aspect: the inset's and the camera view's frame.
    public const float LensAspect = 16f / 9f;
    // The inset's width, a share of the view's.
    public const float LensInsetShare = 0.3f;
    // The camera view's frame, a share of the room it has (the view's height or width).
    public const float LensFrameShare = 0.92f;
    private const float LensInsetMargin = 10f;
    private static readonly Color PassepartoutColor = new(0f, 0f, 0f, 0.5f);
    private static readonly Color LensFrameColor = new(1f, 1f, 1f, 0.55f);
    private static readonly Color LensInsetBorder = new(0f, 0f, 0f, 0.8f);
    // The crosshair at the frame's centre (UI units at full size; the inset's scales down): a
    // plus with a gap in the middle, off-white strokes over a thin dark outline, so it reads on
    // sky and gun alike (the proportions of a slim shooter crosshair).
    public const float LensCrosshairArm = 6f;
    public const float LensCrosshairGap = 3f;
    public const float LensCrosshairStroke = 1f;
    public const float LensCrosshairOutline = 1f;
    // The inset's crosshair scale: its height over this, clamped to [LensInsetCrosshairMin, 1].
    private const float LensInsetCrosshairHeight = 300f;
    private const float LensInsetCrosshairMin = 0.5f;
    private static readonly Color LensCrosshairColor = new(0.96f, 0.96f, 0.94f, 1f);
    private static readonly Color LensCrosshairOutlineColor = new(0f, 0f, 0f, 0.75f);

    private static partial class WidgetIds
    {
        public static partial WidgetId LensInset { get; }
    }

    // The active camera (null: none; the inset and the camera view are gone).
    public View3DLens? Lens { get; set; }
    // The editor's meshes as the camera sees them: drawn with DrawMesh / DrawMaterial while the
    // inset renders (both draw Material Preview through the lens then).
    public Action? DrawLensContent { get; set; }
    // Numpad 0's handler (null: ToggleLensView): the mesh editor makes a camera active first.
    public Action? ViewCameraAction { get; set; }
    // The corner inset shown while a camera is active (the toolbar's camera button).
    public bool LensInset { get; set; } = true;
    // Looking through the camera (numpad 0).
    public bool IsLensView { get; private set; }
    // Drawing the inset now (DrawLensContent runs): DrawMesh draws Material Preview.
    public bool IsLensDrawing => _lensDrawing;
    // The inset's renders (each a UI Scene draw), for `info` and tests.
    public int LensInsetRenders { get; private set; }
    // The last crosshair drawn: its centre and where it belongs (UI units; the camera view's
    // frame centre, the inset picture's centre), for tests.
    public (Vector2 Drawn, Vector2 Axis)? LensCrosshairShown { get; private set; }

    // The last inset render's shading draws, and how many of them were not through the lens.
    public (int Draws, int Off) LensInsetDraws { get; private set; }
    private int _lensDraws;
    private int _lensDrawsOff;
    private OrbitState? _lensApplied;
    private float _lensDistance;
    private readonly Camera _lensCamera = new();
    private Action? _lensInsetDraw;
    private bool _lensDrawing;
    private Rect _viewAreaUI;
    private float _lensInsetAspect = LensAspect;
    private RectInt _lensViewport;

    public void ToggleLensView()
    {
        if (IsLensView) ExitLensView();
        else EnterLensView();
    }

    // Through the active camera (false: none).
    public bool EnterLensView()
    {
        if (Lens is not { } lens) return false;
        if (IsTransforming) Transform.Cancel();
        Orbit.StopOrbit();
        // The orbit point in front of the camera, as far as the framed whole's centre (what an
        // orbit leaving the view turns about).
        _lensDistance = MathF.Max(Vector3.Dot(Orbit.Center - lens.Eye, -lens.Back), MathF.Max(Orbit.Radius * 0.5f, 0.05f));
        IsLensView = true;
        _lensApplied = null;
        ApplyLens(lens);
        return true;
    }

    // Back to the view's own lens, the eye where the camera is.
    public void ExitLensView()
    {
        if (!IsLensView) return;
        IsLensView = false;
        _lensApplied = null;
        Camera.FieldOfView = OrbitView.DefaultFieldOfView;
    }

    // Begin: the orbit on the camera again (it may have moved), unless something moved the orbit
    // since the last frame (navigation): that leaves the camera view.
    private void UpdateLensView()
    {
        if (!IsLensView) return;
        if (Lens is not { } lens || (_lensApplied is { } applied && Orbit.State != applied))
        {
            ExitLensView();
            return;
        }
        ApplyLens(lens);
    }

    private void ApplyLens(in View3DLens lens)
    {
        var back = lens.Back;
        if (!Orbit.Perspective) Orbit.ToggleOrthographic();
        Orbit.Pitch = MathF.Asin(Math.Clamp(back.Y, -1f, 1f));
        Orbit.Yaw = MathF.Atan2(back.X, back.Z);
        Orbit.Distance = _lensDistance;
        Orbit.Target = lens.Eye - back * _lensDistance;
        Camera.FieldOfView = LensViewFieldOfView(lens.FovY, ViewSize, lens.Aspect);
        _lensApplied = Orbit.State;
    }

    // The view's vertical lens that shows the camera's own field of view in the frame
    // (LensFrame) of a view this size.
    public static float LensViewFieldOfView(float cameraFovY, Vector2 viewSize, float aspect = LensAspect)
    {
        var frame = LensFrame(viewSize, aspect);
        if (!(frame.Height > 0f) || !(viewSize.Y > 0f)) return cameraFovY;
        return 2f * MathF.Atan(MathF.Tan(cameraFovY * 0.5f) * viewSize.Y / frame.Height);
    }

    // The camera view's frame in view pixels, centred.
    public static Rect LensFrame(Vector2 viewSize, float aspect = LensAspect)
    {
        var height = viewSize.X / viewSize.Y >= aspect ? viewSize.Y * LensFrameShare : viewSize.X * LensFrameShare / aspect;
        var width = height * aspect;
        return new Rect((viewSize.X - width) * 0.5f, (viewSize.Y - height) * 0.5f, width, height);
    }

    // Where the crosshair goes in view pixels: the frame's centre, which is where the camera's
    // optical axis (its -Z, where the game aims) meets the view: the view looks along it.
    public static Vector2 LensCrosshairCentre(Vector2 viewSize) => LensFrame(viewSize).Center;

    // The crosshair's four arms about `centre` at `scale` (strokes[i], and outline[i] around
    // each): top, bottom, left, right. Sizes round to whole units (never under one), positions
    // snap so the strokes stay crisp: the plus's centre is within half a unit of `centre`.
    public static void LensCrosshair(Vector2 centre, float scale, Span<Rect> strokes, Span<Rect> outline)
    {
        var arm = MathF.Max(MathF.Round(LensCrosshairArm * scale), 2f);
        var gap = MathF.Max(MathF.Round(LensCrosshairGap * scale), 1f);
        var stroke = MathF.Max(MathF.Round(LensCrosshairStroke * scale), 1f);
        var outlineWidth = MathF.Max(MathF.Round(LensCrosshairOutline * scale), 1f);
        var x = MathF.Round(centre.X - stroke * 0.5f);
        var y = MathF.Round(centre.Y - stroke * 0.5f);
        strokes[0] = new Rect(x, y - gap - arm, stroke, arm);
        strokes[1] = new Rect(x, y + stroke + gap, stroke, arm);
        strokes[2] = new Rect(x - gap - arm, y, arm, stroke);
        strokes[3] = new Rect(x + stroke + gap, y, arm, stroke);
        for (var i = 0; i < 4; i++) outline[i] = strokes[i].Expand(outlineWidth);
    }

    // ---- the UI: the camera view's name, the inset ----

    private void LensUI()
    {
        LensCrosshairShown = null;
        if (Lens is not { } lens) return;
        if (IsLensView)
        {
            LensViewUI(lens);
            return;
        }
        if (LensInset) LensInsetUI(lens);
    }

    // The passepartout (outside the frame darkened), the frame's outline and the camera's name
    // over its top left corner: UI rectangles over the view (never widgets: clicks go through),
    // so they lie over the scene and its overlays whatever those test.
    private void LensViewUI(in View3DLens lens)
    {
        var size = ViewSize;
        var area = _viewAreaUI;
        if (!(area.Width > 0f && area.Height > 0f && size.X > 0f && size.Y > 0f)) return;
        var frame = LensFrame(size, lens.Aspect);
        var sx = area.Width / size.X;
        var sy = area.Height / size.Y;
        // The UI's parent here is the whole viewport, its top the toolbar strip's.
        var strip = UI.GetElementWorldRect(WidgetIds.Toolbar);
        var top = area.Y - (strip.Height > 0f && strip.Bottom <= area.Y + 1f ? area.Y - strip.Y : 0f);
        var left = MathF.Round(frame.X * sx);
        var right = MathF.Round(frame.Right * sx);
        var y0 = MathF.Round(area.Y - top + frame.Y * sy);
        var y1 = MathF.Round(area.Y - top + frame.Bottom * sy);
        var viewTop = area.Y - top;
        var viewBottom = viewTop + area.Height;
        LensRect(0f, viewTop, area.Width, y0, PassepartoutColor);
        LensRect(0f, y1, area.Width, viewBottom, PassepartoutColor);
        LensRect(0f, y0, left, y1, PassepartoutColor);
        LensRect(right, y0, area.Width, y1, PassepartoutColor);
        LensRect(left, y0, right, y0 + 1f, LensFrameColor);
        LensRect(left, y1 - 1f, right, y1, LensFrameColor);
        LensRect(left, y0, left + 1f, y1, LensFrameColor);
        LensRect(right - 1f, y0, right, y1, LensFrameColor);
        var centre = LensCrosshairCentre(size);
        var axis = new Vector2(centre.X * sx, area.Y - top + centre.Y * sy);
        LensCrosshairShown = (LensCrosshairUI(axis, 1f), axis);
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Min, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit,
                   Margin = new EdgeInsets(MathF.Max(y0 + 4f, 0f), MathF.Max(left + 6f, 0f), 0f, 0f),
               }))
            UI.Text("Camera  " + lens.Name, EditorStyle.Text.Primary);
    }

    // A point in view pixels (DrawPixelLine's, from the viewport's corner) in UI units of the
    // container the toolbar is drawn in (its top left the strip's): for a label over the view (the
    // mesh editor's Shift+B value). Null before a layout.
    public Vector2? ViewPixelsToParentUI(Vector2 pixels)
    {
        var strip = UI.GetElementWorldRect(WidgetIds.Toolbar);
        if (UI.Camera == null || !(strip.Width > 0f)) return null;
        return UI.Camera.ScreenToWorld(ViewToWindow(pixels)) - new Vector2(strip.X, strip.Y);
    }

    // A filled rectangle in the view's UI parent (its left, the view's; its top, the strip's).
    private static void LensRect(float x0, float y0, float x1, float y1, Color color)
    {
        if (x1 - x0 < 0.5f || y1 - y0 < 0.5f) return;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Min, AlignY = Align.Min, Width = x1 - x0, Height = y1 - y0,
                   Margin = new EdgeInsets(y0, x0, 0f, 0f), Background = color,
               })) { }
    }

    // The inset's crosshair scale: smaller with a smaller inset, never under half size.
    public static float LensInsetCrosshairScale(float insetHeight) =>
        Math.Clamp(insetHeight / LensInsetCrosshairHeight, LensInsetCrosshairMin, 1f);

    // The crosshair about `centre` (UI units in the current parent): the outlines, then the
    // strokes over them. Returns the plus's centre as drawn.
    private static Vector2 LensCrosshairUI(Vector2 centre, float scale)
    {
        Span<Rect> strokes = stackalloc Rect[4];
        Span<Rect> outline = stackalloc Rect[4];
        LensCrosshair(centre, scale, strokes, outline);
        foreach (var r in outline) LensRect(r.X, r.Y, r.Right, r.Bottom, LensCrosshairOutlineColor);
        foreach (var r in strokes) LensRect(r.X, r.Y, r.Right, r.Bottom, LensCrosshairColor);
        return new Vector2(strokes[0].Center.X, strokes[2].Center.Y);
    }

    // Bottom right of the view (above a bottom panel): the camera's picture, its name over it.
    private void LensInsetUI(in View3DLens lens)
    {
        if (!(_viewAreaUI.Width > 0f) || DrawLensContent == null) return;
        var height = MathF.Round(_viewAreaUI.Width * LensInsetShare / LensAspect);
        var width = MathF.Round(height * lens.Aspect);
        var panel = UI.GetElementWorldRect(WidgetIds.BottomPanel);
        var bottom = LensInsetMargin + (panel.Height > 0f && panel.Y < _viewAreaUI.Bottom && panel.Bottom > _viewAreaUI.Bottom - panel.Height - 1f
            ? MathF.Max(_viewAreaUI.Bottom - panel.Y, 0f) : 0f);
        _lensInsetDraw ??= DrawLensInset;
        _lensInsetAspect = width / height;
        using (UI.BeginContainer(new ContainerStyle
               {
                   AlignX = Align.Max, AlignY = Align.Max, Width = width + 2f, Height = height + 2f,
                   Margin = new EdgeInsets(0f, 0f, bottom, LensInsetMargin),
                   Background = LensInsetBorder, Padding = new EdgeInsets(1f, 1f, 1f, 1f),
               }))
        {
            UI.Scene(WidgetId.None, _lensCamera, _lensInsetDraw, new SceneStyle
            {
                Size = new Size2(Size.Percent(1f), Size.Percent(1f)),
                Color = EditorStyle.Palette.Canvas,
                SampleCount = 4,
                Depth = true,
                Format = _editor.SceneFormat,
            });
            // The camera's axis: the picture's centre (its projection is centred on it).
            var drawn = LensCrosshairUI(new Vector2(width * 0.5f, height * 0.5f), LensInsetCrosshairScale(height));
            LensCrosshairShown = (drawn, new Vector2(width * 0.5f, height * 0.5f));
            using (UI.BeginContainer(new ContainerStyle { AlignX = Align.Min, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit, Margin = new EdgeInsets(4f, 6f, 0f, 0f) }))
                UI.Text(lens.Name, EditorStyle.Text.Primary);
        }
    }

    // The inset's render (its UI Scene's draw, inside its render texture's pass): the editor's
    // meshes through the lens at the target's aspect.
    private void DrawLensInset()
    {
        if (Lens is not { } lens || DrawLensContent == null) return;
        // The render texture's own rectangle (a draw that puts the workspace camera back would
        // otherwise leave the workspace's viewport set inside it).
        _lensViewport = UI.SceneViewport ?? default;
        var aspect = _lensViewport.Width > 0 && _lensViewport.Height > 0 ? (float)_lensViewport.Width / _lensViewport.Height : _lensInsetAspect;
        var view = lens.View;
        var projection = lens.Projection(aspect);
        var savedViewProjection = ViewProjection;
        var savedWorldViewProjection = WorldViewProjection;
        var savedWorld = _worldConstants;
        // Both projections through the lens: the shading draws (DrawMesh, DrawMaterial, ...)
        // place a model in the view's world (Placed) and project it with WorldViewProjection,
        // so the lens (in the editor's own space) is taken back out of the context frame there;
        // left at the orbit's, the inset showed the mesh as the orbit sees it, turning with it.
        ViewProjection = view * projection;
        WorldViewProjection = LensWorldViewProjection(ViewProjection, InContext ? _contextInverse : Matrix4x4.Identity);
        LensWorldConstants(view, projection, lens.Eye, out _worldConstants);
        _lensDrawing = true;
        RestoreDrawCamera();
        _lensDraws = 0;
        _lensDrawsOff = 0;
        try { DrawLensContent(); }
        finally
        {
            _lensDrawing = false;
            ViewProjection = savedViewProjection;
            WorldViewProjection = savedWorldViewProjection;
            _worldConstants = savedWorld;
            LensInsetRenders++;
            LensInsetDraws = (_lensDraws, _lensDrawsOff);
        }
    }

    // The lens's projection of the view's world (what Placed models are in): the editor's own
    // space sits at the context frame there, so the world goes back through its inverse first
    // (identity at the root): Placed(model) * this == model * the lens's own view-projection.
    public static Matrix4x4 LensWorldViewProjection(in Matrix4x4 lensViewProjection, in Matrix4x4 contextInverse) =>
        contextInverse * lensViewProjection;

    // Each shading draw inside the inset's render (RestoreDrawCamera follows every one): was it
    // projected through the lens? (The orbit's projection there turns the inset with the view.)
    private void NoteLensDraw()
    {
        _lensDraws++;
        if (!NearlyEqual(ContextFrame * WorldViewProjection, ViewProjection)) _lensDrawsOff++;
    }

    private static bool NearlyEqual(in Matrix4x4 a, in Matrix4x4 b)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                if (MathF.Abs(a[r, c] - b[r, c]) > 1e-4f * MathF.Max(1f, MathF.Abs(b[r, c]))) return false;
        return true;
    }

    // The world the inset is lit by: the Material Preview's (the scene world when it is on).
    private void LensWorldConstants(in Matrix4x4 view, in Matrix4x4 projection, Vector3 eye, out Environment3DConstants constants)
    {
        var world = SceneWorld && World != null ? World : View3DWorld.Studio;
        if (world is { IsStudio: false } && world.Environment.Enabled)
        {
            Environment3D.Build(world.Environment, view, projection, eye, 0f, out constants);
            constants.Clusters.W = 0f;
            return;
        }
        constants = StudioConstants(view, projection, eye);
        AddShine(ref constants);
    }

    // After a draw: the camera back (the workspace's; inside the inset's pass its own, so its
    // viewport stays the render texture's).
    private void RestoreDrawCamera()
    {
        if (!_lensDrawing)
        {
            Graphics.SetCamera(Workspace.Camera);
            return;
        }
        NoteLensDraw();
        Graphics.SetCamera(_lensCamera);
        if (_lensViewport.Width > 0 && _lensViewport.Height > 0)
            Graphics.SetViewport(_lensViewport.X, _lensViewport.Y, _lensViewport.Width, _lensViewport.Height);
    }

    private string LensText() => Lens is { } lens
        ? FormattableString.Invariant($"camera {lens.Name} fov {lens.FovY * 180f / MathF.PI:0.##} eye {lens.Eye.X:0.####} {lens.Eye.Y:0.####} {lens.Eye.Z:0.####}, ") +
          $"{(IsLensView ? FormattableString.Invariant($"looking through it, frame {LensFrame(ViewSize, lens.Aspect)} in view {ViewSize}") : LensInset ? $"inset ({LensInsetRenders} renders)" : "inset off")}" +
          (LensCrosshairShown is { } cross ? FormattableString.Invariant($", crosshair at {cross.Drawn.X:0.##} {cross.Drawn.Y:0.##} (axis {cross.Axis.X:0.##} {cross.Axis.Y:0.##})") : ", no crosshair") +
          $", inset draws {LensInsetDraws.Draws} ({LensInsetDraws.Off} not through the lens)"
        : "no camera";

    // Automation: the last inset render drew something, every draw projected through the lens
    // (not the orbit's view: the inset would turn with the view).
    public string? ExpectLensInsetThroughLens() =>
        LensInsetRenders == 0 ? $"the inset has not rendered ({LensText()})"
        : LensInsetDraws.Draws == 0 ? $"the inset's last render drew nothing ({LensText()})"
        : LensInsetDraws.Off == 0 ? null
        : $"{LensInsetDraws.Off} of the inset's {LensInsetDraws.Draws} draws were projected by the orbit's view, not the camera's";

    // Automation: the crosshair drawn this frame, on the camera's axis within `tolerance` UI
    // units (its strokes snap to whole units: half a unit off at most).
    public string? ExpectLensCrosshair(float tolerance = 0.75f) => LensCrosshairShown is not { } cross
        ? $"no crosshair drawn ({LensText()})"
        : Vector2.Distance(cross.Drawn, cross.Axis) <= tolerance ? null
        : FormattableString.Invariant($"the crosshair is at {cross.Drawn.X:0.##} {cross.Drawn.Y:0.##}, the camera's axis at {cross.Axis.X:0.##} {cross.Axis.Y:0.##}");
}
