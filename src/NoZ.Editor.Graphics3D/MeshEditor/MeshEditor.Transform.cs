//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The mesh editor as the view's transform target (IView3DTransformTarget; the modal itself,
//  its keys and its math are View3D.Transform.cs): Grab / Rotate / Scale move the selected
//  vertices, as Blender's edit mode does in every select mode (a selected edge or face moves its
//  vertices: the selection is flushed to them). Hidden vertices never move; nothing selected,
//  nothing starts.
//
//    preview     every frame the moved positions go to the overlay (MeshEditOverlay.SetPositions:
//                edges, dots, face dots, tints, the selection pass's faces) and the shaded
//                surface (MeshEditSurface.SetPositions: positions, normals, n-gons triangulated
//                again); the document doesn't change until the transform is confirmed.
//    commit      one undo step (Undo.Record: the document is modified), then Source replaced by
//                a copy with the moved vertices at 0.1 mm (MeshFile.RoundPosition; vertices
//                not moved keep their exact values), so Ctrl+S writes only those positions; moved
//                vertices that landed on others welded in the same step (Auto Merge, always on;
//                Ctrl on G snaps onto a vertex: MeshEditor.AutoMerge.cs).
//    cancel      the overlay and the surface back to the document's positions, exactly.
//    proportional with proportional editing on (W, the view's Proportional button; View3D.Transform.cs
//                "proportional"; the edit modes 1 / 2 / 3 only) the vertices within its size of a
//                selected one (straight-line distance to the nearest, as Blender's default, not
//                along the surface) move too, by the delta's Weight: all the way at the
//                selection, not at all at the size. Hidden vertices never; the selected ones
//                alone weld (Auto Merge) and snap.
//    View        what the mesh places (an effect, prop, socket, camera) moves where it is drawn,
//                and a static mesh's parts as their vertices (MeshEditor.Placed.cs).
//    orientation Global / Local / Normal (L cycles them, the view's orientation button;
//                View3D.Transform.cs "orientation"). Local locks X / Y / Z to the selection's own
//                frame (LocalFrame): in 1 / 2 / 3 the mesh's own axes (its placed axes when it is
//                edited nested where it is placed; alone they are Global's); in Animate a bone on
//                a clip as posed on the frame shown, at the Bind Pose a bone's rest frame and a
//                socket's, prop's, effect's or camera's frame as placed (its bind, then its
//                offset); in View the selected effect's, prop's, socket's or camera's frame where
//                it is drawn. Normal (NormalFrame, 1 / 2 / 3 only: MeshNormalFrame) locks them to
//                the selection's normal frame, Y the normal, taken as the transform starts (none
//                where the normals cancel: Global, said so); elsewhere it is the mode's Local.
//                Paint, weight paint, Ragdoll and a part in View have no frames: their X / Y / Z
//                are Global's whatever the setting. The commits don't change: the delta is a
//                move and turn in the mesh's space, and the rig's S scales uniformly.
//
//  Script verb (agents, tests):
//    meshxform grab|move <metres> [axis x|y|z]    the modal's own path: the value typed (along
//    meshxform rotate <degrees> [axis x|y|z]      the axis; a move without one: along X), then
//    meshxform scale <factor> [axis x|y|z]        confirmed; the axes are the orientation's
//              [plane x|y|z] [other]              (view3d orientation): plane is Shift+axis (the
//                                                 plane across it), other the axis key pressed
//                                                 twice (the other orientation)
//    meshxform hover <vertex>                     the mouse onto where a vertex shows (a Ctrl snap's
//                                                 target; MeshEditor.AutoMerge.cs)
//    meshxform cancel | confirm                   end a running modal transform
//    meshxform info                               state, header text, the last transform, the
//                                                 selected vertices' positions, modified, undo
//    meshxform expect vertex <i> <x> <y> <z> [tolerance] | expect running|idle |
//              expect header <text> | expect modified|unmodified | expect snap <v>|none |
//              expect anchor <v> | expect welded <n> | expect count <vertices> [<faces>]
//    meshxform write <file>                       the document's text as Save would write it
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor : IView3DTransformTarget
{
    private Vector3[] _xformStart = [];         // every vertex where the transform began
    private Vector3[] _xformPositions = [];     // every vertex where the preview shows it
    private int[] _xformVertices = [];          // the vertices it moves
    private bool[] _xformFixed = [];            // selected or hidden: proportional editing leaves them
    private float[]? _xformNearest;             // each vertex's distance to the nearest moved one (proportional editing; made when first asked)

    // ---- IView3DTransformTarget ----

    // Animate mode rotates and moves its bone (MeshEditor.AnimEdit.cs); it has no scale.
    // At Rest it moves and turns the rig's bone, socket or prop, and scales a prop
    // (MeshEditor.Rest.cs).
    // Ragdoll mode scales the selected body's radius (MeshEditor.Ragdoll.cs); nothing else.
    // In View what is placed (MeshEditor.Placed.cs): S only on what scales.
    bool IView3DTransformTarget.CanTransform(View3DTransformMode mode) =>
        IsViewing ? mode != View3DTransformMode.Resize || MeshRigKeys.Scales(ViewPlaced().Kind)
        : _ragdolling ? CanRagdollTransform(mode) : !_animating || (IsRestEdit ? mode != View3DTransformMode.Resize || RestSelected is MeshRestKind.Prop or MeshRestKind.Effect : CanAnimTransform(mode));

    // Moving vertices, Ctrl on G is the vertex snap (MeshEditor.AutoMerge.cs); a bone or a
    // ragdoll body keeps the view's increment snap.
    bool IView3DTransformTarget.SnapsMove => !IsViewing && _animXform == null && _ragdollXform == null && _restXform == null && _xformVertices.Length > 0;

    // View: what it has selected that is placed on a bind (MeshEditor.Placed.cs; parts have none);
    // the edit modes: the mesh's own axes.
    bool IView3DTransformTarget.HasLocalFrames => IsViewing ? ViewPlaced().Kind is MeshRestKind.Effect or MeshRestKind.Prop or MeshRestKind.Socket or MeshRestKind.Camera : _animating || IsVertexEditing;

    // The edit modes' vertices (1 / 2 / 3): not View, the paint modes, Animate or Ragdoll.
    bool IView3DTransformTarget.HasProportional => IsVertexEditing;
    private bool IsVertexEditing => !_animating && !_ragdolling && !_painting && !_weighting && !IsViewing;

    View3DFrame? IView3DTransformTarget.LocalFrame => IsViewing ? PlacedLocalFrame() : _animating ? IsRestEdit ? RestLocalFrame() : AnimLocalFrame() : IsVertexEditing ? MeshLocalFrame() : null;

    // Normal: the edit modes' selection (MeshNormalFrame).
    bool IView3DTransformTarget.HasNormalFrames => IsVertexEditing;
    View3DFrame? IView3DTransformTarget.NormalFrame => IsVertexEditing ? SelectionNormalFrame() : null;

    // The edit modes' Local: the mesh's own axes (the space the editor works in: nested where the
    // mesh is placed, those are its placed axes), at the selection's median; nothing selected: none.
    private View3DFrame? MeshLocalFrame() => SelectionMedian() is { } median ? new View3DFrame(median, Quaternion.Identity) : null;

    // The normal frame of the selection as it is (asked every frame for the triad: kept while the
    // topology and the selection are the same).
    private (MeshTopology? Topology, int Revision, int Hidden, View3DFrame? Frame) _normalFrameCache = (null, -1, -1, null);
    private View3DFrame? SelectionNormalFrame()
    {
        var selection = _document.BoundSelection();
        if (_normalFrameCache.Topology == selection.Topology && _normalFrameCache.Revision == selection.Revision && _normalFrameCache.Hidden == selection.HiddenRevision) return _normalFrameCache.Frame;
        var frame = MeshNormalFrame.Of(selection);
        _normalFrameCache = (selection.Topology, selection.Revision, selection.HiddenRevision, frame);
        return frame;
    }

    private Vector3? SelectionMedian()
    {
        var selection = _document.BoundSelection();
        var positions = selection.Topology.Positions;
        var sum = Vector3.Zero;
        var count = 0;
        foreach (var v in selection.SelectedVertices())
        {
            if (selection.IsVertexHidden(v)) continue;
            sum += positions[v];
            count++;
        }
        return count > 0 ? sum / count : null;
    }

    // At the Bind Pose: the selection's frame at rest, as G / R start on it (CollectRestPoints).
    private View3DFrame? RestLocalFrame()
    {
        var name = RestSelectedName;
        if (name == null) return null;
        var source = _document.Source;
        Matrix4x4? frame = RestSelected switch
        {
            MeshRestKind.Bone => source.FindBone(name) is var b and >= 0 ? MeshRestEdit.BoneRest(source.Bones[b]) : null,
            MeshRestKind.Socket => source.Sockets.Find(s => s.Name == name) is { } socket ? MeshRestEdit.SocketRest(source, socket) : null,
            MeshRestKind.Camera => source.FindCamera(name) is { } camera ? MeshRestEdit.CameraRest(source, camera) : null,
            MeshRestKind.Effect => source.Effects.Find(e => e.Name == name) is { } effect ? MeshEffectEdit.Rest(source, effect) : null,
            MeshRestKind.Prop => PropFrame(source, name),
            _ => null,
        };
        return frame is { } m ? FrameOf(m) : null;
    }

    // On a clip: the selected bone as posed on the frame shown (as R / G start on it).
    private View3DFrame? AnimLocalFrame()
    {
        if (_animXform is { } x) return new View3DFrame(x.Model[x.Joint].Translation, Quaternion.Normalize(x.Model[x.Joint].Rotation));
        if (_animBone == null || _pose.Rig is not { } rig || rig.FindJoint(_animBone) is not (var joint and >= 0)) return null;
        _pose.Evaluate();
        return joint < _pose.World.Length ? FrameOf(_pose.World[joint]) : null;
    }

    // A frame's origin and rotation (any scale in it left out).
    private static View3DFrame FrameOf(in Matrix4x4 m) =>
        Matrix4x4.Decompose(m, out _, out var rotation, out var translation)
            ? new View3DFrame(translation, Quaternion.Normalize(rotation))
            : new View3DFrame(m.Translation, Quaternion.Identity);

    Vector3? IView3DTransformTarget.SnapMove(in View3DTransformView view, Vector2 start, Vector2 mouse, bool snapping, out string? label) =>
        VertexSnap(view, start, mouse, snapping, out label);

    void IView3DTransformTarget.CollectTransformPoints(List<Vector3> points)
    {
        if (IsRestEdit)
        {
            _xformVertices = [];
            CollectRestPoints(points);
            return;
        }
        // View: what is placed, where it is drawn, or a static mesh's parts (MeshEditor.Placed.cs).
        if (IsViewing)
        {
            _xformVertices = [];
            CollectPlacedPoints(points);
            return;
        }
        if (_animating && !IsViewing)
        {
            _xformVertices = [];
            CollectAnimPoints(points);
            return;
        }
        if (_ragdolling)
        {
            _xformVertices = [];
            CollectRagdollPoints(points);
            return;
        }
        // Paint modes move nothing (no points: no transform starts).
        if (_painting || _weighting)
        {
            _xformVertices = [];
            return;
        }
        var selection = _document.BoundSelection();
        var positions = selection.Topology.Positions;
        var moved = new List<int>();
        _xformFixed = new bool[positions.Length];
        for (var v = 0; v < positions.Length; v++) _xformFixed[v] = selection.IsVertexHidden(v);
        foreach (var v in selection.SelectedVertices())
        {
            _xformFixed[v] = true;
            if (selection.IsVertexHidden(v)) continue;
            moved.Add(v);
            points.Add(positions[v]);
        }
        _xformVertices = [.. moved];
        _xformNearest = null;
        _xformStart = (Vector3[])positions.Clone();
        _xformPositions = (Vector3[])positions.Clone();
        ClearVertexSnap();
    }

    void IView3DTransformTarget.PreviewTransform(in View3DTransformDelta delta)
    {
        if (_restXform != null)
        {
            PreviewRestTransform(delta);
            return;
        }
        if (_animXform != null)
        {
            PreviewAnimTransform(delta);
            return;
        }
        if (_ragdollXform != null)
        {
            PreviewRagdollTransform(delta);
            return;
        }
        // Only a Grab snaps onto a vertex (G switched to R / S drops it).
        if (View.Transform.Mode != View3DTransformMode.Translate) _snapTarget = -1;
        Array.Copy(_xformStart, _xformPositions, _xformStart.Length);
        foreach (var v in _xformVertices) _xformPositions[v] = delta.Apply(_xformStart[v]);
        ApplyProportional(delta, _xformPositions, round: false);
        _overlay.SetPositions(_xformPositions);
        _surface.SetPositions(_xformPositions);
    }

    void IView3DTransformTarget.CommitTransform(in View3DTransformDelta delta)
    {
        if (_restXform != null)
        {
            CommitRestTransform(delta);
            return;
        }
        if (_animXform != null)
        {
            CommitAnimTransform(delta);
            return;
        }
        if (_ragdollXform != null)
        {
            CommitRagdollTransform(delta);
            return;
        }
        if (_xformParts)
        {
            CommitPartTransform(delta);
            return;
        }
        var positions = (Vector3[])_xformStart.Clone();
        var changed = false;
        foreach (var v in _xformVertices)
        {
            var p = delta.Apply(_xformStart[v]);
            p = new Vector3(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
            if (p != _xformStart[v]) changed = true;
            positions[v] = p;
        }
        if (ApplyProportional(delta, positions, round: true)) changed = true;
        // Nothing moved (a click without a move, a zero typed): no step, nothing modified.
        CommitVertexTransform(positions, changed);
    }

    void IView3DTransformTarget.CancelTransform()
    {
        if (_restXform != null)
        {
            CancelRestTransform();
            return;
        }
        if (_animXform != null)
        {
            CancelAnimTransform();
            return;
        }
        if (_ragdollXform != null)
        {
            CancelRagdollTransform();
            return;
        }
        _overlay.ResetPositions();
        _surface.ResetPositions();
        _xformVertices = [];
        _xformParts = false;
        _lastMerge = "cancelled";
        ClearVertexSnap();
    }

    // Proportional editing (delta.ProportionalSize > 0): the vertices neither selected nor hidden
    // within the size of a moved one, by the delta's Weight of their distance; rounded as a commit
    // writes them. true: one of them changed.
    private bool ApplyProportional(in View3DTransformDelta delta, Vector3[] positions, bool round)
    {
        if (delta.ProportionalSize <= 0f || _xformVertices.Length == 0) return false;
        var nearest = _xformNearest ??= View3DTransformMath.NearestMoved(_xformStart, _xformVertices, _xformFixed);
        var changed = false;
        for (var v = 0; v < positions.Length; v++)
        {
            if (_xformFixed[v]) continue;
            var weight = delta.Weight(nearest[v]);
            if (weight <= 0f) continue;
            var p = delta.Apply(_xformStart[v], weight);
            if (round) p = new Vector3(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
            if (p != _xformStart[v]) changed = true;
            positions[v] = p;
        }
        return changed;
    }

    // ---- script verb ----

    private static MeshEditor? _transformEditor;
    private static bool _transformVerbRegistered;

    // The transform's verb, and its toolbar button beside Local Axes (Proportional Editing).
    private void RegisterTransformVerb()
    {
        _transformEditor = this;
        var right = View.ToolbarRight.ToList();
        var at = right.IndexOf(View.OrientationToolbarItem);
        if (!right.Contains(View.ProportionalToolbarItem))
        {
            right.Insert(at + 1, View.ProportionalToolbarItem);
            right.Insert(at + 2, AutoMergeToolbarItem);
            View.ToolbarRight = right;
        }
        if (_transformVerbRegistered) return;
        _transformVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshxform", RunTransformVerb);
    }

    private const string TransformUsage = "meshxform: grab|move <m> | rotate <deg> | scale <f> [axis|plane x|y|z] [other] | hover <vertex> | automerge [on|off|toggle] | " +
        "cancel | confirm | info | expect vertex <i> <x> <y> <z> [tolerance] | expect running|idle|modified|unmodified | expect header <text> | expect snap <v>|none | expect anchor <v> | expect welded <n> | expect count <vertices> [<faces>] | write <file>";

    private static string? RunTransformVerb(string[] args)
    {
        var editor = _transformEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshxform: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return TransformUsage;
        var transform = editor.View.Transform;
        switch (args[1].ToLowerInvariant())
        {
            case "grab" or "move" or "g":
                return editor.RunTransform(View3DTransformMode.Translate, args);
            case "rotate" or "r":
                return editor.RunTransform(View3DTransformMode.Rotate, args);
            case "scale" or "resize" or "s":
                return editor.RunTransform(View3DTransformMode.Resize, args);
            case "hover" when args.Length > 2:
                return editor.HoverVertex(args);
            case "automerge":
                return editor.RunAutoMergeVerb(args);
            case "cancel":
                transform.Cancel();
                return null;
            case "confirm":
                transform.Confirm();
                return null;
            case "info":
                Log.Info("meshxform: " + editor.TransformText());
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectTransform(args);
            case "write" when args.Length > 2:
            {
                var path = Path.IsPathRooted(args[2]) ? args[2] : Path.Combine(Project.Path, args[2]);
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.WriteAllText(path, editor._document.Source.Write());
                Log.Info($"meshxform: wrote {path}");
                return null;
            }
        }
        return TransformUsage;
    }

    private string? RunTransform(View3DTransformMode mode, string[] args)
    {
        if (View.IsTransforming) return "meshxform: a transform is running (meshxform cancel|confirm)";
        if (IsViewing)
        {
            Log.Info($"meshxform: {args[1]} refused in View mode (1 / 2 / 3 to edit)");
            return null;
        }
        if (_animating)
        {
            Log.Info($"meshxform: {args[1]} refused in Animate (meshpose rotate|move; at the Bind Pose meshrest move|rotate)");
            return null;
        }
        float? value = null;
        var axis = -1;
        var plane = false;
        var other = false;
        for (var i = 2; i < args.Length; i++)
        {
            if ((args[i].Equals("axis", StringComparison.OrdinalIgnoreCase) || args[i].Equals("plane", StringComparison.OrdinalIgnoreCase)) && i + 1 < args.Length)
            {
                plane = args[i].Equals("plane", StringComparison.OrdinalIgnoreCase);
                axis = args[++i].ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -2 };
                if (axis < -1) return $"meshxform: unknown axis '{args[i]}' (x|y|z)";
            }
            else if (args[i].Equals("other", StringComparison.OrdinalIgnoreCase))
                other = true;
            else if (value == null && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                value = v;
            else
                return $"meshxform: unexpected '{args[i]}'";
        }
        if (value == null) return $"meshxform: {args[1]} needs a value";
        if (other && axis < 0) return "meshxform: other needs an axis (axis|plane x|y|z)";
        if (!View.Transform.Run(this, mode, axis, value.Value, plane, other)) return "meshxform: nothing selected";
        Log.Info($"meshxform: {View.Transform.LastText}");
        return null;
    }

    private string TransformText()
    {
        var transform = View.Transform;
        var selection = _document.BoundSelection();
        var text = new StringBuilder();
        text.Append(transform.IsActive ? $"running {View3DTransform.ModeName(transform.Mode)}, header '{transform.HeaderText}', pivot {Vec(transform.PivotPoint)}, axis {(transform.ConstraintAxis < 0 ? "none" : "XYZ"[transform.ConstraintAxis])}, typed {(transform.HasNumericInput ? "yes" : "no")}" : "idle");
        text.Append($"; last: {transform.LastText}; {VertexSnapText()}");
        text.Append($"; document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}, redo {(Undo.CanRedo ? "yes" : "no")}");
        text.Append($"; surface rebuilds {_surface.Rebuilds}, preview updates {_surface.Updates}");
        const int MaxListed = 48;
        var positions = selection.Topology.Positions;
        var listed = 0;
        text.Append("; selected vertices");
        foreach (var v in selection.SelectedVertices())
        {
            if (listed++ == MaxListed) { text.Append(" .."); break; }
            text.Append($" {v}:{Vec(positions[v])}");
        }
        return text.ToString();
    }

    private static string Vec(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0.######},{v.Y:0.######},{v.Z:0.######})");

    private string? ExpectTransform(string[] args)
    {
        switch (args[2].ToLowerInvariant())
        {
            case "running":
                return View.IsTransforming ? null : "meshxform: expected a running transform";
            case "idle":
                return View.IsTransforming ? $"meshxform: expected no transform, one is running ({View.Transform.HeaderText})" : null;
            case "modified":
                return _document.IsModified ? null : "meshxform: expected the document modified";
            case "unmodified":
                return _document.IsModified ? "meshxform: expected the document not modified" : null;
            case "snap" or "anchor" or "welded" or "count":
                return ExpectVertexSnap(args);
            case "header" when args.Length > 3:
            {
                var want = string.Join(' ', args.Skip(3));
                var header = View.IsTransforming ? View.Transform.HeaderText : "";
                return header.Contains(want, StringComparison.Ordinal) ? null : $"meshxform: expected header with '{want}', is '{header}'";
            }
            case "vertex" when args.Length > 6:
            {
                var v = Int(args[3]);
                var positions = _document.Topology.Positions;
                if ((uint)v >= (uint)positions.Length) return $"meshxform: no vertex {args[3]}";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-5f;
                var p = positions[v];
                return Vector3.Distance(p, want) <= tolerance ? null : $"meshxform: expected vertex {v} at {Vec(want)}, is at {Vec(p)}";
            }
        }
        return TransformUsage;
    }
}
