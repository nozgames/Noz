//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the mesh places, moved in View (the ` mode): an effect, a prop (a held sub mesh), a
//  socket, a camera, and a static mesh's parts. No mode of its own: picking one puts the editor
//  in View with it selected, and the view's own G / R / S act on it there, where it is drawn
//  (the edits and their refusals are the Bind Pose's: MeshRestEdit, MeshEffectEdit; the math of a
//  posed bind is MeshPlaced's; the keys' answers MeshRigKeys').
//
//    picking     its outliner row (EFFECTS, PROPS, SOCKETS, CAMERAS; from any mode but the Bind
//                Pose, which keeps its own selection: MeshEditor.Rest.cs) enters View and selects
//                it (a second click keeps it); a click in View on a socket's dot, a camera's eye,
//                an effect's origin (within PlacedPickPixels) or a prop's surface does too. A
//                kit's props and a static mesh's parts are its parts (MeshEditor.KitParts.cs: the
//                orange outline); a click on nothing, or Alt+A, clears. One thing at a time: an
//                effect, socket, camera or prop picked drops the parts selected and the other way
//                round (ClearPicked). A bone row still highlights (G / R then go to the Bind Pose,
//                MeshEditor.RigKeys.cs). 1 / 2 / 3 and the other modes leave it behind.
//    shown       the selected one's origin as a small triad (X red, Y green, Z blue, PlacedAxisPixels
//                long on screen, through what is in front; a dot in the active colour) where it is drawn (on its bone as posed), the effect still playing;
//                a socket's own overlay is its triad; a camera's frustum is drawn selected too.
//    G / R / S   the view's transform (axis locks, typed values, Ctrl snap, Local axes (L): its
//                own frame; right click or Escape cancels; one undo step): G / R move and turn
//                an effect, prop, socket or camera on its bind, S scales a prop or an effect
//                (uniform, about its origin). With a clip shown the move is made where it is drawn
//                and kept as its offset on its bind at rest (MeshPlaced.AtRest): the offset the
//                Bind Pose edits, so both agree. The clip pauses while the transform runs and
//                plays on after. A static mesh's selected parts (the active one a part) move,
//                turn and scale as their vertices, about their median (what selecting their faces
//                in 1 / 2 / 3 and pressing G does), without Auto Merge (a part is placed, not
//                welded to its neighbours); the active one a prop: that prop.
//    Alt+G / R   the selected prop's, socket's or own effect's offset position / rotation back
//                to 0 0 0 (MeshRigKeys.DecideClear), posed or not.
//    X           removes the selected prop or camera (one undo step).
//    refusals    what isn't this file's says so in the view's note: a variant's or kit's
//                inherited effects and props (naming the file that places them), a held prop's
//                own sockets and effects and its nested props (its file's), a variant's sockets
//                and cameras (the parent's), a static mesh's sockets (no bones to edit them by);
//                a kit's item or body has no placement of its own (it is skinned to the body).
//
//  Script verb (agents, tests; the handlers the rows, clicks and keys run):
//    meshplaced select effect|prop|socket|camera <name> | select none (as its row's click: View
//        entered) | hover <kind> <name> (the mouse onto its drawn origin; then `click`, `key g`) |
//        move <m> [axis x|y|z] | rotate <deg> [axis x|y|z] | scale <factor> (the modal's own path,
//        typed, confirmed) | clear position|rotation (Alt+G / Alt+R) | info
//    meshplaced expect selected <kind> <name>|none | expect at <kind> <name> x y z [tol] (its origin
//        where drawn) | expect gizmo shown|none
//  `meshrest move|rotate|scale` acts here too in View; `mesheffects select`, `meshprops select`,
//  `meshoutliner select socket`, `meshcamera select` are the rows' clicks.
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const float PlacedPickPixels = 10f;
    private const float PlacedAxisPixels = 40f;
    private const float PlacedAxisLinePixels = 3f;

    private readonly LineInstance3D[] _placedAxes = new LineInstance3D[3];
    private LineMesh3D? _placedAxesMesh;

    // A static mesh's parts moving (View): their vertices, committed without Auto Merge.
    private bool _xformParts;
    private bool _placedGizmoShown;
    private string _lastPlaced = "none";
    private int _lastPartVertices;
    private static bool _placedVerbRegistered;

    // ---- the selection ----

    // What G / R / S move in View: an effect, socket, camera or prop picked; else the parts
    // selected (the active one decides: a prop, a static mesh's part, a kit's item or body);
    // else a bone's highlight (moved at the Bind Pose).
    private (MeshRestKind Kind, string? Name) ViewPlaced()
    {
        if (_selectedEffect != null) return (MeshRestKind.Effect, _selectedEffect);
        if (_highlightSocket != null) return (MeshRestKind.Socket, _highlightSocket);
        if (_selectedCamera != null) return (MeshRestKind.Camera, _selectedCamera);
        if (_restProp != null) return (MeshRestKind.Prop, _restProp);
        if (HasObjectParts && _kitSelection.Count > 0 && (_kitSelection.Active ?? _kitSelection.Parts[^1]) is { } active)
        {
            if (MeshKitPart.IsProp(active, out var prop)) return (MeshRestKind.Prop, prop);
            if (MeshKitPart.IsPart(active, out _)) return (MeshRestKind.Part, string.Join(", ", SelectedPartLabels()));
            return (MeshRestKind.Item, MeshKitPart.IsItem(active, out var item) ? item : active);
        }
        if (_highlightBone != null) return (MeshRestKind.Bone, _highlightBone);
        return (MeshRestKind.None, null);
    }

    private List<string> SelectedPartLabels()
    {
        var labels = new List<string>();
        foreach (var part in _kitSelection.Parts)
            if (MeshKitPart.IsPart(part, out var label)) labels.Add(label);
        return labels;
    }

    // A row's click (EFFECTS, PROPS, SOCKETS, CAMERAS) outside the Bind Pose: View, with it
    // selected. False: View isn't this editor's now (the body edited in its kit goes back to it).
    private bool PickPlacedRow(MeshRestKind kind, string? name)
    {
        if (!IsViewing)
        {
            if (LeaveBodyFor(MeshEditorMode.View))
            {
                Log.Info($"{Document.Name}: View is the kit's; pick the {MeshRestEdit.KindName(kind)} there");
                return false;
            }
            EnterView();
            if (!IsViewing) return false;
        }
        SelectPlaced(kind, name);
        return true;
    }

    // In View: the one thing selected (null: nothing).
    private void SelectPlaced(MeshRestKind kind, string? name)
    {
        ClearPicked();
        if (name == null) return;
        switch (kind)
        {
            case MeshRestKind.Effect: _selectedEffect = name; break;
            case MeshRestKind.Socket: _highlightSocket = name; break;
            case MeshRestKind.Camera: _selectedCamera = name; break;
            case MeshRestKind.Prop:
                // A kit's (or a static mesh's) own top prop is one of its parts: outlined as one.
                if (HasObjectParts && !name.Contains('/') && KitPartNames().Contains(MeshKitPart.Prop(name)))
                    _kitSelection.Click(MeshKitPart.Prop(name), extend: false);
                else _restProp = name;
                break;
        }
        _lastPlaced = $"selected {MeshRestEdit.KindName(kind)} {name}";
    }

    // ---- picking in the view ----

    // View's click (not Shift): a socket's dot, a camera's eye, an effect's origin, else (not a
    // kit nor a mesh of parts: those pick their parts, UpdateKitPick) a prop's surface, else
    // nothing (cleared). True: the click was taken.
    private bool UpdatePlacedPick()
    {
        if (!View.IsOverScene || View.IsDragging || !View3DControls.WasPressed(View3DAction.Select, out _)) return false;
        var pixel = View.MouseViewPixels;
        if (_showSockets && PickSocketAt(pixel) is { } socket) SelectPlaced(MeshRestKind.Socket, socket);
        else if (PickCameraAt(pixel) is { } camera) SelectPlaced(MeshRestKind.Camera, camera);
        else if (PickEffectAt(pixel) is { } effect) SelectPlaced(MeshRestKind.Effect, effect);
        else if (HasObjectParts)
        {
            // The kit's own pick takes it (the press is still there for it).
            return false;
        }
        else if (PickPropAt(pixel) is { } prop) SelectPlaced(MeshRestKind.Prop, prop);
        else
        {
            ClearPicked();
            _lastPlaced = "cleared (a click on nothing)";
        }
        return true;
    }

    // The effect whose origin is drawn nearest the pixel, within PlacedPickPixels (shown ones).
    private string? PickEffectAt(Vector2 pixel)
    {
        var world = EffectWorld(out var source);
        var view = View.TransformView;
        string? best = null;
        var bestDistance = PlacedPickPixels;
        foreach (var binding in EffectBindingsShown(source))
        {
            if (!EffectShown(binding.Name)) continue;
            var at = (binding.Local * JointFrame(source, binding.Bone, world)).Translation;
            if (!view.Project(at, out var p)) continue;
            var d = Vector2.Distance(p, pixel);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = binding.Name;
            }
        }
        return best;
    }

    private bool EffectShown(string name) =>
        !_hiddenEffects.Contains(name) && !IsPropHidden(PropOfEffect(name));

    // ---- where it is drawn ----

    // A bone's frame as drawn now (world: the pose's joints, or a preview's; empty: rest), the
    // model's identity for none.
    private Matrix4x4 JointFrame(MeshFile source, string? bone, ReadOnlySpan<Matrix4x4> world)
    {
        if (bone == null) return Matrix4x4.Identity;
        if (IsRigged && _pose.Rig is { } rig && rig.FindJoint(bone) is var joint and >= 0)
            return joint < world.Length ? world[joint] : rig.RestModel[joint];
        return source.FindBone(bone) is var b and >= 0 ? MeshRestEdit.BoneRest(source.Bones[b]) : Matrix4x4.Identity;
    }

    // The pose a bind on that bone is drawn at (MeshPlaced.Pose; identity at rest or without one).
    private Matrix4x4 PoseAt(ReadOnlySpan<Matrix4x4> world, string? bone)
    {
        if (bone == null || !IsRigged || _pose.Rig is not { } rig || rig.FindJoint(bone) is not (var joint and >= 0) || joint >= world.Length)
            return Matrix4x4.Identity;
        return MeshPlaced.Pose(rig.RestModel[joint], world[joint]);
    }

    // The selected thing's model frame where the view draws it (with any scale; FrameOf drops
    // it), a running transform's preview included; null: not drawn (gone, or a kind without one).
    private Matrix4x4? PlacedFrameShown(MeshRestKind kind, string name)
    {
        var world = EffectWorld(out var source);
        switch (kind)
        {
            case MeshRestKind.Effect:
                return EffectBindingsShown(source).Find(b => b.Name == name) is { } effect
                    ? effect.Local * JointFrame(source, effect.Bone, world) : null;
            case MeshRestKind.Prop:
                return source.PropBindings.Find(b => b.Name == name) is { } prop
                    ? prop.Local * JointFrame(source, prop.Bone, world) : null;
            case MeshRestKind.Socket:
                return source.Sockets.Find(s => s.Name == name) is { } socket
                    ? socket.Local * JointFrame(source, socket.Bone, world) : null;
            case MeshRestKind.Camera:
                return CameraFrame(name);
        }
        return null;
    }

    // Local (L) in View: the selection's own frame where it is drawn; parts have none.
    private View3DFrame? PlacedLocalFrame()
    {
        var (kind, name) = ViewPlaced();
        if (name == null || !MeshRigKeys.MovesInView(kind) || kind == MeshRestKind.Part) return null;
        return PlacedFrameShown(kind, name) is { } m ? FrameOf(m) : null;
    }

    // Why it can't be moved here, short (null: it can).
    private string? PlacedReadOnly(MeshRestKind kind, string? name)
    {
        if (name == null) return null;
        if (kind == MeshRestKind.Part)
            return _document.Source.Kit != null || _document.Source.IsResolvedVariant ? "the parent's mesh" : null;
        if (kind is MeshRestKind.Item or MeshRestKind.None) return null;
        // A static mesh's socket: no bones to place it by (the Bind Pose's rule).
        return RestNote(kind, name);
    }

    // ---- the transform (View3D.Transform.cs through MeshEditor.Transform.cs) ----

    // G / R / S began in View: the selection's origin where it is drawn (a part's vertices);
    // the edit is the Bind Pose's (RestXform) with the pose it is drawn at.
    private void CollectPlacedPoints(List<Vector3> points)
    {
        _restXform = null;
        _restPreview = null;
        _xformParts = false;
        var (kind, name) = ViewPlaced();
        if (name == null) return;
        if (kind == MeshRestKind.Part)
        {
            CollectPartPoints(points);
            return;
        }
        if (!MeshRigKeys.MovesInView(kind)) return;
        if (PlacedReadOnly(kind, name) is { } readOnly)
        {
            KeyNote($"{char.ToUpperInvariant(MeshRestEdit.KindName(kind)[0])}{MeshRestEdit.KindName(kind)[1..]} {name} is read-only here{MeshRigKeys.NoteBreak}{readOnly}");
            return;
        }
        // S on what doesn't scale never gets here: CanTransform refuses it, at the start and on a switch mid-way.
        var source = _document.Source;
        if (MeshPlaced.Rest(source, kind, name) is null) return;
        // The joints as drawn now, held while it runs (a clip playing pauses).
        Matrix4x4[]? world = null;
        var playing = false;
        if (IsRigged && _pose.Rig != null)
        {
            SyncPose();
            playing = _pose.Playing;
            if (playing) _pose.Pause();
            _pose.Evaluate();
            world = _pose.World.ToArray();
        }
        var pose = PoseAt(world, MeshPlaced.BindBone(source, kind, name));
        if (PlacedFrameShown(kind, name) is not { } drawn)
        {
            if (playing) _pose.Play();
            return;
        }
        _restXform = new RestXform { Kind = kind, Name = name, Start = source, Pose = pose, World = world ?? [], WasPlaying = playing };
        _lastPlaced = $"{MeshRestEdit.KindName(kind)} {name}" + (IsPosed(pose) ? " (posed)" : "");
        points.Add(drawn.Translation);
    }

    // A joint at its rest (or a clip's frame equal to it) gives a pose within rounding of the identity.
    private static bool IsPosed(in Matrix4x4 pose)
    {
        var d = pose - Matrix4x4.Identity;
        return MathF.Abs(d.M11) + MathF.Abs(d.M12) + MathF.Abs(d.M13) + MathF.Abs(d.M21) + MathF.Abs(d.M22) + MathF.Abs(d.M23)
            + MathF.Abs(d.M31) + MathF.Abs(d.M32) + MathF.Abs(d.M33) + MathF.Abs(d.M41) + MathF.Abs(d.M42) + MathF.Abs(d.M43) > 1e-4f;
    }

    // A clip paused for a transform plays on after it.
    private void ResumeAfterPlaced(RestXform x)
    {
        if (x.WasPlaying) _pose.Play();
    }

    // A static mesh's selected parts: every vertex of their faces.
    private void CollectPartPoints(List<Vector3> points)
    {
        var labels = SelectedPartLabels();
        if (labels.Count == 0) return;
        var source = _document.Source;
        var selection = _document.BoundSelection();
        var positions = selection.Topology.Positions;
        var moved = new SortedSet<int>();
        for (var g = 0; g < source.Groups.Count; g++)
        {
            if (!labels.Contains(MeshKitPart.GroupLabel(source, g, Document.Name))) continue;
            foreach (var face in source.Groups[g].Faces)
                foreach (var v in face.Vertices)
                    if ((uint)v < (uint)positions.Length) moved.Add(v);
        }
        if (moved.Count == 0) return;
        _xformVertices = [.. moved];
        _xformFixed = new bool[positions.Length];
        Array.Fill(_xformFixed, true);
        _xformNearest = null;
        _xformStart = (Vector3[])positions.Clone();
        _xformPositions = (Vector3[])positions.Clone();
        ClearVertexSnap();
        _xformParts = true;
        foreach (var v in _xformVertices) points.Add(positions[v]);
        _lastPartVertices = moved.Count;
    }

    // A part move confirmed: one undo step, the vertices kept to 0.1 mm, nothing welded.
    private void CommitPartTransform(in View3DTransformDelta delta)
    {
        var positions = (Vector3[])_xformStart.Clone();
        var changed = false;
        foreach (var v in _xformVertices)
        {
            var p = delta.Apply(_xformStart[v]);
            p = new Vector3(MeshFile.RoundPosition(p.X), MeshFile.RoundPosition(p.Y), MeshFile.RoundPosition(p.Z));
            if (p != _xformStart[v]) changed = true;
            positions[v] = p;
        }
        _overlay.ResetPositions();
        _surface.ResetPositions();
        _xformVertices = [];
        _xformParts = false;
        if (!changed)
        {
            _lastPlaced = "parts: nothing moved";
            return;
        }
        Undo.Record(_document);
        _document.SetVertexPositions(positions);
        var verb = View.Transform.Mode switch { View3DTransformMode.Rotate => "rotated", View3DTransformMode.Resize => "scaled", _ => "moved" };
        _lastPlaced = $"{verb} parts {string.Join(", ", SelectedPartLabels())} ({_lastPartVertices} vertices)";
    }

    // ---- drawing ----

    // View: the selected effect's, prop's or camera's origin as a triad (a socket's overlay is
    // its own). Hidden by its eye: nothing.
    private void DrawPlacedGizmo()
    {
        _placedGizmoShown = false;
        if (!IsViewing) return;
        var (kind, name) = ViewPlaced();
        if (name == null || kind is not (MeshRestKind.Effect or MeshRestKind.Prop or MeshRestKind.Camera)) return;
        if (kind == MeshRestKind.Effect && !EffectShown(name)) return;
        if (kind == MeshRestKind.Prop && IsPropHidden(name)) return;
        if (PlacedFrameShown(kind, name) is not { } m) return;
        // Its axes long enough to read beside the effect's particles, through what is in front.
        var frame = FrameOf(m);
        var view = View.TransformView;
        if (!view.Project(frame.Origin, out var p)) return;
        var metresPerPixel = Vector3.Distance(view.AtDepth(p + new Vector2(1f, 0f), frame.Origin), view.AtDepth(p, frame.Origin));
        if (!(metresPerPixel > 0f) || !float.IsFinite(metresPerPixel)) return;
        var length = PlacedAxisPixels * View3D.PixelSize * metresPerPixel;
        for (var i = 0; i < 3; i++)
        {
            var axis = Vector3.Normalize(Vector3.Transform(View3DTransformMath.LocalAxis(i), frame.Rotation));
            _placedAxes[i] = new LineInstance3D(frame.Origin, frame.Origin + axis * length, i switch { 0 => MeshSocketInstances.AxisX, 1 => MeshSocketInstances.AxisY, _ => MeshSocketInstances.AxisZ });
        }
        _placedAxesMesh ??= LineMesh3D.Create("MeshEditor placed axes", _placedAxes);
        if (_placedAxesMesh is { CanUpdate: true }) _placedAxesMesh.Update(0, _placedAxes);
        View.DrawLines(_placedAxesMesh, PlacedAxisLinePixels * View3D.PixelSize, seeThrough: true, order: MeshSocketOverlay.LineOrder);
        // The active dot at its origin (its own short axes under the long ones).
        DrawGizmoAt(name, m);
        _placedGizmoShown = true;
    }

    // ---- script verb ----

    private void RegisterPlacedVerb()
    {
        if (_placedVerbRegistered) return;
        _placedVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshplaced", RunPlacedVerb);
    }

    private const string PlacedUsage = "meshplaced: select effect|prop|socket|camera <name>|none | hover <kind> <name> | move <m> [axis x|y|z] | rotate <deg> [axis x|y|z] | scale <f> | " +
        "clear position|rotation | info | expect selected <kind> <name>|none | expect at <kind> <name> x y z [tol] | expect gizmo shown|none";

    private static MeshRestKind ParsePlacedKind(string text) => text.ToLowerInvariant() switch
    {
        "effect" => MeshRestKind.Effect,
        "prop" => MeshRestKind.Prop,
        "socket" => MeshRestKind.Socket,
        "camera" => MeshRestKind.Camera,
        "part" or "parts" => MeshRestKind.Part,
        "bone" => MeshRestKind.Bone,
        "item" => MeshRestKind.Item,
        "none" or "-" => MeshRestKind.None,
        _ => (MeshRestKind)(-1),
    };

    private static string? RunPlacedVerb(string[] args)
    {
        if (Workspace.ActiveEditor is not MeshEditor editor) return "meshplaced: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return PlacedUsage;
        switch (args[1].ToLowerInvariant())
        {
            case "select" when args.Length > 2:
            {
                if (args[2] is "none" or "-")
                {
                    editor.ClearPicked();
                    return null;
                }
                var kind = ParsePlacedKind(args[2]);
                if (args.Length < 4 || kind is not (MeshRestKind.Effect or MeshRestKind.Prop or MeshRestKind.Socket or MeshRestKind.Camera)) return PlacedUsage;
                editor.PickPlacedRow(kind, args[3]);
                return null;
            }
            case "hover" when args.Length > 3:
            {
                var kind = ParsePlacedKind(args[2]);
                if (editor.PlacedFrameShown(kind, args[3]) is not { } m) return $"meshplaced: no {args[2]} {args[3]} drawn";
                if (!editor.View.TransformView.Project(m.Translation, out var pixel)) return $"meshplaced: {args[2]} {args[3]} is off the view";
                var at = editor.View.ViewToWindow(pixel);
                EditorAutomation.Insert(FormattableString.Invariant($"move {at.X:0.#} {at.Y:0.#}"), "frames 1");
                return null;
            }
            case "move" or "grab":
                return editor.RunPlacedTransform(View3DTransformMode.Translate, args);
            case "rotate":
                return editor.RunPlacedTransform(View3DTransformMode.Rotate, args);
            case "scale":
                return editor.RunPlacedTransform(View3DTransformMode.Resize, args);
            case "clear" when args.Length > 2:
                if (!editor.IsViewing) return "meshplaced: clear is View's here (meshrest clear at the Bind Pose)";
                return editor.RunClear(args[2].Equals("rotation", StringComparison.OrdinalIgnoreCase));
            case "info":
                Log.Info("meshplaced: " + editor.PlacedText());
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectPlaced(args);
        }
        return PlacedUsage;
    }

    // The modal's own path in View: the key's answer first (a note where nothing moves), then
    // the value typed and confirmed.
    private string? RunPlacedTransform(View3DTransformMode mode, string[] args)
    {
        if (!IsViewing) return "meshplaced: not in View (meshplaced select <kind> <name> enters it)";
        if (View.IsTransforming) return "meshplaced: a transform is running";
        float? value = null;
        var axis = -1;
        for (var i = 2; i < args.Length; i++)
        {
            if (args[i].Equals("axis", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                axis = args[++i].ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -2 };
                if (axis < -1) return $"meshplaced: unknown axis '{args[i]}' (x|y|z)";
            }
            else if (value == null && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                value = v;
            else
                return $"meshplaced: unexpected '{args[i]}'";
        }
        if (value == null) return $"meshplaced: {args[1]} needs a value";
        var (kind, name) = ViewPlaced();
        var answer = MeshRigKeys.Decide(MeshRigKeyPlace.View, mode, kind, name, overView: true, bindPoseShown: !_pose.Shown, PlacedReadOnly(kind, name));
        if (answer.Action == MeshRigKeyAction.Note)
        {
            KeyNote(answer.Note!);
            return null;
        }
        if (answer.Action != MeshRigKeyAction.Start) return $"meshplaced: {MeshRestEdit.KindName(kind)} {name}: moved at the Bind Pose (meshrest)";
        if (!View.Transform.Run(this, mode, axis, value.Value))
        {
            Log.Info($"meshplaced: nothing moved ({_lastPlaced}; {_lastRest})");
            return null;
        }
        Log.Info($"meshplaced: {View.Transform.LastText}; {_lastPlaced}");
        return null;
    }

    private string PlacedText()
    {
        var (kind, name) = ViewPlaced();
        var text = new StringBuilder($"{(IsViewing ? "view" : "not in view")}, selected {MeshRestEdit.KindName(kind)} {name ?? "-"}");
        if (name != null && PlacedFrameShown(kind, name) is { } m) text.Append($" at {Vec(m.Translation)}");
        if (name != null && PlacedReadOnly(kind, name) is { } readOnly) text.Append($", read-only: {readOnly}");
        text.Append($", gizmo {(_placedGizmoShown ? "shown" : "none")}, clip {(_pose.Shown ? _pose.Clip?.Name : "rest")}");
        text.Append($"; last: {_lastPlaced}; {KeyNoteText()}");
        return text.ToString();
    }

    private string? ExpectPlaced(string[] args)
    {
        var (kind, name) = ViewPlaced();
        switch (args[2].ToLowerInvariant())
        {
            case "selected" when args.Length > 3:
            {
                if (args[3] is "none" or "-")
                    return kind == MeshRestKind.None ? null : $"meshplaced: expected nothing selected, is {MeshRestEdit.KindName(kind)} {name}";
                var want = ParsePlacedKind(args[3]);
                var wantName = args.Length > 4 ? args[4] : null;
                return want == kind && (wantName == null || wantName == name) ? null
                    : $"meshplaced: expected {args[3]} {wantName}, is {MeshRestEdit.KindName(kind)} {name ?? "-"} ({PlacedText()})";
            }
            case "at" when args.Length > 7:
            {
                var k = ParsePlacedKind(args[3]);
                if (PlacedFrameShown(k, args[4]) is not { } m) return $"meshplaced: no {args[3]} {args[4]} drawn";
                var want = new Vector3(Float(args[5]), Float(args[6]), Float(args[7]));
                var tolerance = args.Length > 8 ? Float(args[8]) : 1e-4f;
                return Vector3.Distance(m.Translation, want) <= tolerance ? null : $"meshplaced: expected {args[3]} {args[4]} at {Vec(want)}, is at {Vec(m.Translation)}";
            }
            case "gizmo" when args.Length > 3:
                return _placedGizmoShown == (args[3] is "shown" or "on" or "1") ? null : $"meshplaced: expected gizmo {args[3]} ({PlacedText()})";
        }
        return PlacedUsage;
    }
}
