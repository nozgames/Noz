//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The selection outline in the 3D view (the engine's OutlineBuffer3D, Outline3D.cs): Blender's
//  object outline, for an editor that selects whole things (a kit's parts).
//
//    BeginOutline        the mask's pass at the view's size (its own depth, cleared), before the
//                        view draws anything this frame: after PrepareFrame (the camera) and
//                        the pose, before Begin. The view is drawn inside the workspace scene's
//                        render texture pass and passes don't nest, so that pass is suspended
//                        here and resumed by EndOutlineMask (Graphics.SuspendPass: what it holds
//                        kept, MSAA and depth too, and the state as it was); leaving it before
//                        the view has drawn keeps the view's draws in one pass, ordered by their
//                        layers as ever. The mask's pass, begun in between, runs first.
//    DrawOutlineFaces    triangles into it with select_face3d at their own depth: each corner's
//                        id is its mark (Outline3D.None for what may hide the selection,
//                        Selected, Active), so what is in front of a selected thing hides its
//                        outline there and what it is in front of gets it.
//    EndOutlineMask      ends the mask's pass and resumes the scene's.
//    DrawOutline         the outline over the view this frame (once the mask was drawn), on
//                        WireLayer with the face tints, under the overlays' lines and dots
//                        (bones, gizmos): orange around the selected, light orange around the
//                        active one, OutlineWidth pixels times the display's scale, whatever the
//                        colour of the thing or of what is behind it.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    // Blender's theme: Object Selected and Active Object.
    public static readonly Color OutlineSelected = new(0.93f, 0.34f, 0.0f, 1f);
    public static readonly Color OutlineActive = new(1f, 0.67f, 0.25f, 1f);
    public const float OutlineWidth = 2f;

    private readonly OutlineBuffer3D _outline = new();
    private RenderTexture? _outlineSuspended;
    private int _outlineFrame = -1;
    private int _outlineDrawnFrame = -1;

    public bool BeginOutline()
    {
        if (View3DShaders.Outline == null || View3DShaders.SelectFace == null) return false;
        if (_preparedFrame != Time.FrameCount) PrepareFrame();
        _outlineSuspended = Graphics.SuspendPass();
        if (_outline.Begin(ViewPixels)) return true;
        ResumeSuspended();
        return false;
    }

    public void DrawOutlineFaces(FaceMesh3D? faces, ushort order = 0)
    {
        var shader = View3DShaders.SelectFace;
        if (faces == null || shader == null) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(SceneLayer);
        faces.DrawSelect(ViewProjection, SelectView3D.Create(Overlay(), 0u), order);
    }

    public void DrawOutlineMesh(in RenderMesh mesh, int indexCount, int firstIndex, in Matrix4x4 model, int mark, ushort order = 0)
    {
        var shader = View3DShaders.SelectMesh;
        if (shader == null || mesh.Handle == nuint.Zero || indexCount <= 0) return;
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetLayer(SceneLayer);
        Graphics.SetDrawParameters(SelectView3D.Create(Overlay(), (uint)mark, mark != Outline3D.None));
        Graphics.SetViewProjection(model * ViewProjection);
        Graphics.SetMesh(mesh);
        Graphics.DrawElements(indexCount, firstIndex, order);
    }

    public void EndOutlineMask()
    {
        _outline.End();
        ResumeSuspended();
        _outlineFrame = Time.FrameCount;
    }

    private void ResumeSuspended()
    {
        if (_outlineSuspended is { } scene) Graphics.ResumeSuspendedPass(scene);
        else Graphics.SetCamera(Workspace.Camera);
        _outlineSuspended = null;
    }

    public void DrawOutline(float widthPixels = OutlineWidth)
    {
        var shader = View3DShaders.Outline;
        if (shader == null || _outlineFrame != Time.FrameCount) return;
        using (Graphics.PushState())
        {
            Graphics.SetLayer(WireLayer);
            _outline.Draw(shader, View3DShaders.FullScreenTriangle, widthPixels * ScaleFactor, OutlineSelected, OutlineActive, ushort.MaxValue);
            Graphics.SetCamera(Workspace.Camera);
        }
        _outlineDrawnFrame = Time.FrameCount;
    }

    // The outline was drawn this frame (`state`, the kit's).
    public bool OutlineDrawn => _outlineDrawnFrame == Time.FrameCount;

    private void DisposeOutline() => _outline.Dispose();
}
