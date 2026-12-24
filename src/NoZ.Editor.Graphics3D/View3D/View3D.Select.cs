//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Picking in the 3D view, for the editors that select (the native mesh editor; gizmos and
//  other editors later): view pixels, projection, the selection pass and the selection box.
//
//    view pixels     the view's render target area (TargetPixels, the workspace camera's
//                    viewport), top left origin: what the overlays measure their sizes in and
//                    what a selection pass's region is in. MouseViewPixels is the cursor there;
//                    ViewToWindow adds the viewport's place in the window (script coordinates).
//    Project         a point to view pixels (false behind the near plane), ProjectSegment an edge
//                    (cut at the near plane), for picking without occlusion (X-ray, PicksThrough:
//                    everything, back faces too) and box tests. Static forms take the projection.
//    PixelSize       Blender's U.pixelsize from the display and the editor's scale (over its
//                    default, Blender's Resolution Scale): what overlay sizes and the
//                    click distance are multiplied by.
//    BeginSelect     the selection pass (SelectBuffer3D, the engine's: an integer target of the
//                    region only, its own depth, the projection cropped to it); the editor draws
//                    with DrawSelectFaces (first: the depth), DrawSelectLines / DrawSelectPoints
//                    (the overlays' sizes and depth offset), then EndSelect; the ids come back a
//                    frame or two later (TryTakeSelect). One pass at a time (IsSelectBusy).
//                    DrawSelectMesh draws a whole mesh (by a model matrix) as one id: objects.
//    DrawFaces       overlay triangles (FaceMesh3D: a selected face's tint).
//    DrawSelectBox   Blender's box select rectangle, dashed, over the view.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    private readonly SelectBuffer3D _select = new();
    private Matrix4x4 _selectViewProjection;
    private OverlayView3D _selectView;

    public Vector2Int ViewPixels
    {
        get
        {
            var size = TargetPixels;
            return new Vector2Int((int)size.X, (int)size.Y);
        }
    }

    // The viewport's top left corner in the window.
    public Vector2 ViewOrigin
    {
        get
        {
            var viewport = Workspace.Camera.Viewport;
            return viewport.Width > 0 && viewport.Height > 0 ? new Vector2(viewport.X, viewport.Y) : Vector2.Zero;
        }
    }

    public Vector2 MouseViewPixels => Workspace.MousePosition - ViewOrigin;
    public Vector2 ViewToWindow(Vector2 viewPixels) => viewPixels + ViewOrigin;
    public Vector2 WindowToView(Vector2 windowPixels) => windowPixels - ViewOrigin;

    // A point in view pixels; false behind the near plane (reversed-Z: z > w).
    public bool Project(Vector3 world, out Vector2 pixel) => Project(ViewProjection, TargetPixels, world, out pixel);

    public static bool Project(in Matrix4x4 viewProjection, Vector2 viewPixels, Vector3 world, out Vector2 pixel)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        pixel = default;
        if (!InFront(clip)) return false;
        pixel = ClipToPixels(clip, viewPixels);
        return true;
    }

    // A segment in view pixels, cut where it crosses the near plane (Blender's edge projection,
    // V3D_PROJ_TEST_CLIP_NEAR); false when it is wholly behind.
    public static bool ProjectSegment(in Matrix4x4 viewProjection, Vector2 viewPixels, Vector3 a, Vector3 b, out Vector2 pa, out Vector2 pb)
    {
        var ca = Vector4.Transform(new Vector4(a, 1f), viewProjection);
        var cb = Vector4.Transform(new Vector4(b, 1f), viewProjection);
        pa = pb = default;
        var inA = InFront(ca);
        var inB = InFront(cb);
        if (!inA && !inB) return false;
        if (!inA || !inB)
        {
            // Reversed-Z: the near plane is z = w, in front where w - z >= 0.
            var da = ca.W - ca.Z;
            var db = cb.W - cb.Z;
            var t = da / (da - db);
            var cut = Vector4.Lerp(ca, cb, Math.Clamp(t, 0f, 1f));
            if (inA) cb = cut;
            else ca = cut;
        }
        pa = ClipToPixels(ca, viewPixels);
        pb = ClipToPixels(cb, viewPixels);
        return true;
    }

    private const float NearW = 1e-6f;
    private static bool InFront(Vector4 clip) => clip.W > NearW && clip.Z <= clip.W;
    private static Vector2 ClipToPixels(Vector4 clip, Vector2 size) =>
        new((clip.X / clip.W + 1f) * 0.5f * size.X, (1f - clip.Y / clip.W) * 0.5f * size.Y);

    // Blender's DPI (wm_window.cc WM_window_dpi_set_userdef): U.dpi = max(the system's DPI, 96)
    // x ui_scale x 72 / 96, a whole number, where ui_scale is Blender's Resolution Scale (default
    // 1). The editor's own UI scale has its own default (EditorApplication.DefaultUIScale, 1.2),
    // so the resolution scale is the editor's scale over that default: at its default the editor
    // matches Blender at its default. The one place overlay sizes and click distances come from.
    public static int BlenderDpi(float displayScale, float resolutionScale) =>
        (int)(MathF.Max(96f * displayScale, 96f) * resolutionScale * (72f / 96f));

    // Blender's U.pixelsize: max(1, dpi / 64) (the line width setting at its default), the whole
    // pixels every overlay size and the click distance are multiplied by: 1 at 100 % and 150 %
    // displays, 2 at 200 % (with the editor's scale at its default).
    public static int PixelSizeFor(float displayScale, float resolutionScale) =>
        Math.Max(1, BlenderDpi(displayScale, resolutionScale) / 64);

    // Blender's UI_SCALE_FAC (U.scale_factor = dpi / 72): what pixel thresholds such as the
    // cursor's motion threshold are multiplied by.
    public static float ScaleFactorFor(float displayScale, float resolutionScale) =>
        BlenderDpi(displayScale, resolutionScale) / 72f;

    private static float DisplayScale => Application.Platform.DisplayScale;
    private static float ResolutionScale => UI.UserScale / EditorApplication.DefaultUIScale;
    public static int PixelSize => PixelSizeFor(DisplayScale, ResolutionScale);
    public static float ScaleFactor => ScaleFactorFor(DisplayScale, ResolutionScale);

    // ---- the selection pass ----

    public bool IsSelectBusy => _select.IsBusy;

    // The pass over a region of view pixels (clamped to the view); false when one is busy or the
    // region is outside the view. Draw with DrawSelect*, then EndSelect.
    public bool BeginSelect(RectInt region)
    {
        if (!_select.Begin(region, ViewPixels, ViewProjection, out _selectViewProjection)) return false;
        _selectView = _select.RegionView(Overlay());
        return true;
    }

    public void EndSelect()
    {
        _select.End();
        Graphics.SetCamera(Workspace.Camera);
    }

    // The last pass's ids, once (result null when it failed).
    public bool TryTakeSelect(out SelectIds3D? ids) => _select.TryTakeResult(out ids);

    // The faces first: their depth (what the lines and dots test) and, with writeIds, their ids.
    public void DrawSelectFaces(FaceMesh3D? faces, uint idBase, bool writeIds, ushort order = 0)
    {
        var shader = View3DShaders.SelectFace;
        if (faces == null || shader == null) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(SceneLayer);
        faces.DrawSelect(_selectViewProjection, SelectView3D.Create(_selectView, idBase, writeIds), order);
    }

    public void DrawSelectLines(LineMesh3D? lines, float widthPixels, uint idBase, ushort order = 0)
    {
        var shader = View3DShaders.SelectLine;
        if (lines == null || shader == null) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(OverlayLayer);
        lines.DrawSelect(_selectViewProjection, SelectView3D.Create(_selectView.WithSize(widthPixels), idBase), order);
    }

    public void DrawSelectPoints(PointMesh3D? points, float diameterPixels, uint idBase, ushort order = 1)
    {
        var shader = View3DShaders.SelectPoint;
        if (points == null || shader == null) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(OverlayLayer);
        points.DrawSelect(_selectViewProjection, SelectView3D.Create(_selectView.WithSize(diameterPixels), idBase), order);
    }

    // A whole mesh as one id (an object: the level editor's pieces), placed by model, writing
    // depth; id 0 (or writeId false) only hides what is behind it. Draw it before the lines and
    // dots, as the faces.
    public void DrawSelectMesh(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, uint id, bool writeId = true, ushort order = 0)
    {
        var shader = View3DShaders.SelectMesh;
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(SceneLayer);
        Graphics.SetDrawParameters(SelectView3D.Create(_selectView, id, writeId && id != 0));
        Graphics.SetViewProjection(model * _selectViewProjection);
        Graphics.SetMesh(mesh);
        Graphics.DrawElements(indexCount, firstIndex, order);
    }

    public static bool CanSelectMeshes => View3DShaders.SelectMesh != null && View3DShaders.SelectLine != null && View3DShaders.SelectPoint != null;

    // Whether the selection shaders are there (an editor falls back to nothing without them).
    public static bool CanSelect => View3DShaders.SelectFace != null && View3DShaders.SelectLine != null && View3DShaders.SelectPoint != null;

    // ---- overlay faces ----

    // Triangles with their corners' colours, alpha blended (seeThrough as DrawLines').
    public void DrawFaces(FaceMesh3D? faces, bool? seeThrough = null, ushort layer = WireLayer, ushort order = 0,
        float depthOffsetPixels = OverlayView3D.DefaultDepthOffsetPixels, float? behindFade = null)
    {
        var shader = View3DShaders.Face;
        if (faces == null || shader == null) return;
        var fade = BehindFade(seeThrough, behindFade);
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.Alpha);
            Graphics.SetLayer(layer);
            var view = Overlay(depthOffsetPixels);
            faces.Draw(ViewProjection, view, order);
            if (!float.IsNaN(fade))
            {
                Graphics.SetDepthMode(DepthMode.Behind);
                faces.Draw(ViewProjection, view.WithFade(fade), order);
            }
            Graphics.SetCamera(Workspace.Camera);
        }
    }

    // ---- the box ----

    public static readonly Color SelectBoxColor = new(1f, 1f, 1f, 0.9f);
    public static readonly Color SelectBoxShadow = new(0f, 0f, 0f, 0.6f);
    private const float SelectBoxDash = 4f;

    // Blender's box: a dashed outline (white over black dashes), from two corners in view pixels.
    public void DrawSelectBox(Vector2 a, Vector2 b)
    {
        var min = Vector2.Min(a, b);
        var max = Vector2.Max(a, b);
        using (Gizmos.PushState(EditorLayer.Tool))
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.SetCamera(Workspace.Camera);
            Span<Vector2> corners = [min, new(max.X, min.Y), max, new(min.X, max.Y)];
            for (var side = 0; side < 4; side++)
                DashedEdge(corners[side], corners[(side + 1) % 4]);
        }
    }

    private void DashedEdge(Vector2 from, Vector2 to)
    {
        var length = Vector2.Distance(from, to);
        if (length < 0.5f) return;
        var dir = (to - from) / length;
        var on = true;
        for (var at = 0f; at < length; at += SelectBoxDash, on = !on)
        {
            var end = MathF.Min(at + SelectBoxDash, length);
            Graphics.SetColor(on ? SelectBoxColor : SelectBoxShadow);
            PixelQuad(from + dir * at, from + dir * end);
        }
    }

    // A one-pixel line in view pixels, drawn in the workspace's coordinates.
    private void PixelQuad(Vector2 a, Vector2 b)
    {
        var camera = Workspace.Camera;
        var origin = ViewOrigin;
        var wa = camera.ScreenToWorld(a + origin + new Vector2(0.5f));
        var wb = camera.ScreenToWorld(b + origin + new Vector2(0.5f));
        var pixel = camera.ScreenToWorld(origin + Vector2.One) - camera.ScreenToWorld(origin);
        var half = new Vector2(MathF.Abs(pixel.X), MathF.Abs(pixel.Y)) * 0.5f;
        var min = Vector2.Min(wa, wb) - half;
        var max = Vector2.Max(wa, wb) + half;
        Graphics.Draw(new Vector2(min.X, min.Y), new Vector2(max.X, min.Y), new Vector2(max.X, max.Y), new Vector2(min.X, max.Y));
    }

    private void DisposeSelect() => _select.Dispose();
}
