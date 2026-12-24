//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor as the view's transform target (IView3DTransformTarget; the modal, its keys
//  and its math are View3D.Transform.cs): Grab / Rotate / Scale move the selected objects (a
//  selected group's: everything in it), Blender's object mode with the Median Point pivot (the
//  mean of their origins).
//
//    objects     an origin moves by the delta; an orientation turns by it (delta * orientation),
//                a quarter turn about a world axis exactly (LevelTransform.Apply); a scale is uniform,
//                or along the object's local axis nearest the world axis scaled (a clip's and a
//                marker's size, a light's radius when uniform). Positions to 0.1 mm, angles to
//                0.001 degrees.
//    snapping    by default (the toolbar magnet, Shift+Tab): moves on a 0.5 m grid anchored on
//                the active object's origin (it lands on the grid: T' = snap(anchor + T) -
//                anchor), turns by 90 degrees, scales by 0.1; Ctrl held frees (with the magnet
//                off, Ctrl snaps). Typed values are exact.
//    preview     the objects themselves move (Level changed in place, drawn every frame); a
//                cancel puts back exactly what they were, a commit is one undo step.
//    duplicate   Shift+D's move (LevelEditor.Edit.cs) is part of the duplicate's undo step;
//                a cancelled one leaves the copies where their sources are (Blender's).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor : IView3DTransformTarget
{
    private readonly List<(LevelObject Object, LevelObjectPose Start)> _xform = [];
    private Vector3 _xformAnchor;
    private bool _xformDuplicate;

    View3DSnap IView3DTransformTarget.Snap => new(_snapOn, SnapMove, SnapRotate, SnapScale);
    Vector3? IView3DTransformTarget.SnapAnchor => _xform.Count > 0 ? _xformAnchor : null;

    void IView3DTransformTarget.CollectTransformPoints(List<Vector3> points)
    {
        _xform.Clear();
        var leaves = LevelEdit.Leaves(SelectedRoots());
        foreach (var leaf in leaves)
        {
            _xform.Add((leaf, LevelObjectPose.Of(leaf)));
            points.Add(leaf.Position);
        }
        var active = Find(_document.Active);
        _xformAnchor = active != null && !active.IsGroup ? active.Position : leaves.Count > 0 ? leaves[0].Position : Vector3.Zero;
    }

    // A marker its kind describes has the size the project gives it: scaling leaves the file's alone.
    private static LevelObjectPose Moved(LevelObject obj, in LevelObjectPose start, in View3DTransformDelta delta)
    {
        var pose = LevelTransform.Apply(obj.Kind, start, delta);
        if (LevelMarkerKinds.Project.KindOf(obj) is { HasOwnSize: false }) pose.Size = start.Size;
        return pose;
    }

    void IView3DTransformTarget.PreviewTransform(in View3DTransformDelta delta)
    {
        foreach (var (obj, start) in _xform)
            Moved(obj, start, delta).ApplyTo(obj);
        _version++;
    }

    void IView3DTransformTarget.CommitTransform(in View3DTransformDelta delta)
    {
        var moved = new List<(LevelObject, LevelObjectPose)>();
        var changed = false;
        foreach (var (obj, start) in _xform)
        {
            var pose = Moved(obj, start, delta);
            if (!pose.SameAs(start)) changed = true;
            moved.Add((obj, pose));
            start.ApplyTo(obj);
        }
        var duplicate = _xformDuplicate;
        _xform.Clear();
        _xformDuplicate = false;
        _version++;
        if (!changed) return;
        // The undo step: the duplicate's own (recorded before the copies were made), else one.
        if (!duplicate) Undo.Record(_document);
        foreach (var (obj, pose) in moved) pose.ApplyTo(obj);
        _document.MarkChanged();
        CancelPicks();
    }

    void IView3DTransformTarget.CancelTransform()
    {
        foreach (var (obj, start) in _xform)
            start.ApplyTo(obj);
        _xform.Clear();
        _xformDuplicate = false;
        _version++;
    }
}
