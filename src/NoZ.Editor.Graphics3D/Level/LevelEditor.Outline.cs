//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The selection drawn as Blender's object outline (View3D.Outline.cs, the engine's
//  OutlineBuffer3D), as a kit's parts are: orange around each selected placed mesh and entity,
//  light orange around the active one, whatever their colour, at a width in pixels.
//
//    the mask    before the view draws anything this frame, only while a drawn mesh is
//                selected: every placed mesh and entity mesh shown into the outline's mask, one
//                draw each (select_mesh3d, as the picking pass draws them; nothing built on the
//                CPU), the unselected as Outline3D.None (what may hide the selection), the
//                selected as Selected, the active one as Active, each at its own depth: what
//                stands in front of a selected piece hides its outline there. With X-ray or in
//                Wireframe (where the view shows through) only the selected are drawn, so the
//                whole of each is outlined through what is in front.
//    the outline over the view with the overlays (under their lines and dots, the gizmo).
//    the rest    what has no mesh drawn keeps its own lines (LevelEditor.Overlay.cs): a piece
//                still converting its bounds box, an entity without a mesh its boxes, clip
//                boxes, markers and lights in the selection's orange; an entity's collider
//                boxes stay green, selected or not.
//
//  `level expect outline <name> selected|active|none` and `level expect outline count <n>`
//  (LevelEditor.Verb.cs); `state`'s `level.outline` {drawn, selected, active, objects}.
//

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private int _outlineSelected;           // selected meshes in this frame's mask
    private int _outlineObjects;            // every mesh drawn into it
    private string? _outlineActive;         // the active one's name, when it is in the mask
    private int _outlineDrawnFrame = -10;

    // The outline was drawn the last frame the view drew (scripts run between frames).
    private bool OutlineShown => _outlineSelected > 0 && Time.FrameCount - _outlineDrawnFrame <= 1;

    // The outline's shaders are there (without them the selection keeps its bounds boxes).
    private static bool CanOutline => View3DShaders.Outline != null && View3DShaders.SelectFace != null && View3DShaders.SelectMesh != null;

    // Selected, it is drawn with the outline, not its bounds (LevelEditor.Overlay.cs).
    private bool Outlined(LevelObject obj) => CanOutline && !obj.IsGroup && OutlineMesh(obj) != null;

    // An object's mark in the outline: Active, Selected or None (not selected, or no mesh shown).
    private int OutlineMark(LevelObject obj)
    {
        if (obj.IsGroup || IsHidden(obj) || !IsSelected(obj) || OutlineMesh(obj) == null) return Outline3D.None;
        return IsActive(obj) ? Outline3D.Active : Outline3D.Selected;
    }

    // The mesh drawn for an object (DrawObjects' choice), null without one.
    private Mesh? OutlineMesh(LevelObject obj)
    {
        var mesh = obj.Kind == LevelObjectKind.Mesh ? _scene.Piece(obj).Mesh : MeshOf(obj);
        return mesh != null && mesh.RenderMesh.Handle != nuint.Zero && mesh.Indices.Length > 0 ? mesh : null;
    }

    private void PrepareOutline()
    {
        _outlineSelected = 0;
        _outlineObjects = 0;
        _outlineActive = null;
        if (_selectedLeaves.Count == 0 && _document.Selected.Count == 0) return;
        var any = false;
        foreach (var obj in _objects)
            if (OutlineMark(obj) != Outline3D.None) { any = true; break; }
        if (!any || !CanOutline || !View.BeginOutline()) return;
        var occluders = !View.XRay && View.Shading != View3DShading.Wireframe;
        foreach (var obj in _objects)
        {
            if (obj.IsGroup || IsHidden(obj)) continue;
            var mark = OutlineMark(obj);
            if (mark == Outline3D.None && !occluders) continue;
            if (OutlineMesh(obj) is not { } mesh) continue;
            View.DrawOutlineMesh(mesh.RenderMesh, mesh.Indices.Length, 0, obj.Matrix, mark);
            _outlineObjects++;
            if (mark == Outline3D.None) continue;
            _outlineSelected++;
            if (mark == Outline3D.Active) _outlineActive = obj.Name;
        }
        View.EndOutlineMask();
    }

    private void DrawSelectionOutline()
    {
        if (_outlineSelected == 0) return;
        View.DrawOutline();
        if (View.OutlineDrawn) _outlineDrawnFrame = Time.FrameCount;
    }
}
