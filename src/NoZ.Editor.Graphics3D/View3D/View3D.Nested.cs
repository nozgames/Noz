//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D side of nested editors (docs/NestedEditors.md), once for every 3D editor:
//
//    context frame  a nested editor shown in context draws in its own space placed where its
//                   parent has the reference (Workspace.NestedFrame): the orbit stays in the
//                   backdrop's space (the parent's camera, nothing jumps), ViewProjection and
//                   ToWorkspace take the editor's own space (ContextFrame * the world's), so
//                   everything it draws, picks and hands to its tools is in its own coordinates
//                   as un-nested; Eye / Direction / PixelScale are in its space too. The shading
//                   draws (DrawMesh, DrawMaterial, DrawSolid, ...) place a model by
//                   model * ContextFrame with the world's projection, so the light is the
//                   backdrop's; the grid and the sky are the world's (WorldViewProjection).
//    backdrop       Begin draws the ancestors (Workspace.BackdropEditor) in this view: each one's
//                   own View takes this frame's camera, projection, world constants, shading
//                   and flat colours (BeginBackdrop), its editor draws itself (DrawBackdrop), and
//                   its view is given back as it was (EndBackdrop).
//    camera         opened nested, the view takes its parent's orbit and grid (AdoptView) and
//                   keeps it until a Frame: no fit on entry, no remembered view; closed, the
//                   parent takes the camera as the nested editor left it (Unity's choice).
//                   The context hidden: the view frames its own content (isolation); shown
//                   again, the camera it had in context is put back.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed partial class View3D
{
    private Matrix4x4 _contextInverse = Matrix4x4.Identity;
    private float _cameraReach;
    private bool _heldCamera;
    private OrbitState? _contextOrbit;
    private View3DShading? _backdropShading;
    private bool? _backdropXRay;
    private bool? _backdropFlat;
    private (OrbitState Orbit, Rect ViewRect, Vector2 ViewSize, Matrix4x4 World, Matrix4x4 WorldToWorkspace, Matrix4x4 Frame, Environment3DConstants Constants)? _beforeBackdrop;

    // Where the editor's own origin is in the view's world (identity: a root, or in isolation).
    public Matrix4x4 ContextFrame { get; private set; } = Matrix4x4.Identity;
    public bool InContext { get; private set; }
    // The frame's uniform scale (a prop placed at half size: 0.5).
    public float ContextScale { get; private set; } = 1f;
    // The world's projection (the orbit's), without the context frame: the grid, the sky.
    public Matrix4x4 WorldViewProjection { get; private set; } = Matrix4x4.Identity;
    public Matrix4x4 WorldToWorkspace { get; private set; } = Matrix4x4.Identity;
    // The eye and where it looks, in the editor's own space.
    public Vector3 Eye => InContext ? Vector3.Transform(Orbit.Eye, _contextInverse) : Orbit.Eye;
    public Vector3 Direction => InContext ? Vector3.Normalize(Vector3.TransformNormal(Orbit.Direction, _contextInverse)) : Orbit.Direction;
    // Drawing as an ancestor's backdrop (BeginBackdrop .. EndBackdrop).
    public bool IsBackdrop => _beforeBackdrop != null;

    private void ApplyContextFrame(in Matrix4x4 frame, bool inContext)
    {
        InContext = inContext && Matrix4x4.Invert(frame, out _contextInverse);
        if (!InContext) _contextInverse = Matrix4x4.Identity;
        ContextFrame = InContext ? frame : Matrix4x4.Identity;
        var scale = new Vector3(ContextFrame.M11, ContextFrame.M12, ContextFrame.M13).Length();
        ContextScale = scale > 1e-6f ? scale : 1f;
        ViewProjection = ContextFrame * WorldViewProjection;
        ToWorkspace = ContextFrame * WorldToWorkspace;
    }

    // A model matrix of the editor's own space into the world the shading draws in.
    internal Matrix4x4 Placed(in Matrix4x4 model) => InContext ? model * ContextFrame : model;

    // A box of the editor's own space as the world's box around it (framing in context).
    private (Vector3 Min, Vector3 Max) WorldBox(Vector3 min, Vector3 max)
    {
        if (!InContext) return (min, max);
        var lo = new Vector3(float.MaxValue);
        var hi = new Vector3(float.MinValue);
        for (var i = 0; i < 8; i++)
        {
            var p = Vector3.Transform(new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z), ContextFrame);
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
        }
        return (lo, hi);
    }

    // Begin, after the world's projection: this frame's context frame, then the ancestors.
    private void BeginContext()
    {
        var inContext = Workspace.IsInContext(_editor);
        ApplyContextFrame(inContext ? Workspace.NestedFrame(_editor) : Matrix4x4.Identity, inContext);
    }

    private void DrawNestedBackdrops()
    {
        if (!InContext) return;
        for (var i = 0; i < Workspace.BackdropCount; i++)
        {
            var ancestor = Workspace.BackdropEditor(i);
            if (ancestor is not View3DEditor { View: { } view }) continue;
            view.BeginBackdrop(this, Workspace.NestedFrame(ancestor));
            try { ancestor.DrawBackdrop(_editor, Workspace.BackdropOmit(ancestor)); }
            finally { view.EndBackdrop(); }
        }
    }

    // An ancestor's view takes this frame's camera from the top's (its frame in the world: frame).
    private void BeginBackdrop(View3D top, in Matrix4x4 frame)
    {
        _beforeBackdrop = (Orbit.State, ViewRect, Orbit.ViewSize, WorldViewProjection, WorldToWorkspace, ContextFrame, _worldConstants);
        Orbit.Restore(top.Orbit.State);
        Orbit.ViewSize = top.Orbit.ViewSize;
        Orbit.UpdateCamera(top._cameraReach);
        ViewRect = top.ViewRect;
        WorldViewProjection = top.WorldViewProjection;
        WorldToWorkspace = top.WorldToWorkspace;
        ApplyContextFrame(frame, !frame.IsIdentity);
        _worldConstants = top._worldConstants;
        _backdropShading = top.Shading;
        _backdropXRay = top.XRay;
        _backdropFlat = top.FlatColors;
    }

    private void EndBackdrop()
    {
        if (_beforeBackdrop is not { } before) return;
        _beforeBackdrop = null;
        _backdropShading = null;
        _backdropXRay = null;
        _backdropFlat = null;
        Orbit.Restore(before.Orbit);
        Orbit.ViewSize = before.ViewSize;
        ViewRect = before.ViewRect;
        WorldViewProjection = before.World;
        WorldToWorkspace = before.WorldToWorkspace;
        ApplyContextFrame(before.Frame, !before.Frame.IsIdentity);
        _worldConstants = before.Constants;
    }

    // Opened nested: the parent's camera and grid, kept until a Frame (no fit, no remembered view).
    public void AdoptView(View3D parent)
    {
        Orbit.StopOrbit();
        Orbit.Restore(parent.Orbit.State);
        ShowGrid = parent.ShowGrid;
        // The parent's scene world when this view has none of its own (a mesh in a level).
        World ??= parent.World;
        _heldCamera = true;
        _restoreLooked = true;
        // The workspace stays where the parent had it (its 2D overlays' frame with it).
        _workspaceFramed = true;
    }

    // The camera as another view left it (a nested editor closing over this one).
    public void TakeCamera(View3D from)
    {
        Orbit.StopOrbit();
        Orbit.Restore(from.Orbit.State);
    }

    // The context toggle: hidden, the view frames the editor's own content (the camera in context
    // kept); shown again, that camera back.
    public void OnContextShown(bool shown)
    {
        Orbit.StopOrbit();
        if (!shown)
        {
            _contextOrbit = Orbit.State;
            _heldCamera = false;
            ApplyContextFrame(Matrix4x4.Identity, false);
            UpdateViewRect();
            FitOrbit();
            return;
        }
        if (_contextOrbit is { } orbit)
        {
            Orbit.Restore(orbit);
            _contextOrbit = null;
            _heldCamera = true;
        }
    }
}

public abstract partial class View3DEditor
{
    public override void OnNested()
    {
        if (NestedParent is View3DEditor parent && (Workspace.NestedContextShown || Workspace.IsSeamless(this))) View.AdoptView(parent.View);
    }

    public override void OnContextShownChanged(bool shown) => View.OnContextShown(shown);

    public override void OnResume(DocumentEditor closed)
    {
        // The camera as the nested editor left it, when it was in this one's context (Unity's).
        if (closed is View3DEditor nested && nested.View.InContext) View.TakeCamera(nested.View);
    }
}
