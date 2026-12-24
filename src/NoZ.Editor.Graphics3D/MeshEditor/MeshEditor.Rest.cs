//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Animate mode (6) with the rest pose shown, "Bind Pose" to the user, edits the rig itself
//  (docs/MeshFormat.md, "Editing the rig at rest"; the edits are MeshRestEdit's): no edit
//  keys, the `.mesh`'s own bones, sockets and props. The code keeps the name Rest.
//
//    entering    6 on any rigged mesh: one without clips (a gun holding its parts) is at the Bind
//                Pose at once; one with clips enters on the clip shown (just opened: the first),
//                or at the Bind Pose when that was chosen and still shows (its row in View,
//                Escape); the outliner's Bind Pose row (ANIMATIONS) goes to rig editing; a clip row
//                goes back to that clip. From View, G / R on a bone, socket, effect or camera
//                picked in the outliner with the Bind Pose shown come here and start
//                (MeshEditor.RigKeys.cs); what was picked is carried in as the selection.
//                The strip along the bottom (the timeline's place) and the inspector's BIND POSE
//                section say "Bind Pose: editing the rig".
//    selection   one thing: a bone, a socket, a prop, a camera or an effect (its EFFECTS row). A click in the view picks the bone under
//                the cursor (as drawn, while the bones show), else the socket (its dot, while the
//                sockets show), else the prop whose surface is under it (a shown one); on nothing
//                it clears (Escape too). The outliner's bone, socket, prop, effect and camera rows
//                pick too (a second click keeps it: rows select, never toggle). The selected bone
//                is drawn active, the socket's dot highlighted, the prop with its axes at its
//                origin.
//    G / R       the shared transform (axis lock, typed values, Ctrl snap, Escape or right click
//                cancel, one undo step each): a bone's rest frame (its children, its sockets and
//                the props on it follow; the mesh doesn't move: the inverse binds are made again,
//                Blender's armature edit mode), a socket in its bone's frame (its props follow), a
//                prop's placement offset on its bind, an own effect's offset on its bind
//                (MeshEditor.Effects.cs). S scales a prop (its uniform `scale`, about its
//                origin; typed values as G / R) or an own effect; on a bone, socket or camera it
//                does nothing.
//                The preview is the rig as it would be (bones, sockets, props); the document
//                changes on confirm. A key that moves nothing (nothing selected, read-only, S
//                where nothing scales, the mouse off the view) says why in a note in the view
//                (MeshEditor.RigKeys.cs), as does every refused rig edit (Refuse).
//    Alt+G / R   the selected prop, socket or own effect back on its bind: Alt+G its offset
//                position to 0 0 0, Alt+R its rotation, the other kept, one undo step each (what
//                0 0 0 typed in its field does; the mouse may be anywhere). Already 0 0 0,
//                read-only, a bone, a camera or nothing selected: a note (MeshEditor.RigKeys.cs).
//    refusals    a held prop's own bones and sockets (`rifle/mag` in arms.mesh) are its file's: a
//                note names the file to edit; so is a nested prop's placement. A variant's rig is
//                its parent's: read-only, the note says so; but a variant (a kit too) holds props
//                of its own: those are added, placed, scaled, bound and removed here as any
//                holder's (the ones it inherits name the parent's file).
//    props       the outliner's PROPS "+" picks a `.mesh` (the asset browser): a new prop on the
//                selected socket, else the selected bone, else the first root bone, named after
//                the file without the holder's prefix (rifle_scope on rifle: `scope`), unique.
//                X / Delete removes the selected prop (Rest), as does its row's menu (right
//                click). The inspector binds the selected prop to another socket or bone (its
//                Bind menu) and edits its offset and scale as numbers. The eyes stay
//                editor-session state.
//
//  Script verbs (agents, tests; the handlers the keys, rows and fields run):
//    meshrest select bone|socket|prop|camera|effect <name> | select none | move <m> [axis x|y|z] |
//        rotate <deg> [axis x|y|z] | scale <factor> (a prop, an effect) | set bone <name> x y z [rx ry rz] | set socket <name> x y z [rx ry rz] |
//        clear position|rotation (Alt+G / Alt+R where the editor is: View, the Bind Pose, a clip) |
//        rest (Animate at Rest: enters 6 and Rest) | info | remember (vertices, props as drawn now)
//    meshrest expect rest on|off | expect selected bone|socket|prop|camera|effect <name>|none | expect bone <name> x y z [tol]
//        (its head at rest) | expect socket <name> x y z [tol] (its origin at rest) |
//        expect socket <name> offset x y z [rx ry rz] [tol] (its position and rotation in its bone's frame) | expect refused <text> |
//        expect note <text>|none (the note the view shows now) |
//        expect vertices same (the mesh's vertices as remembered) | expect prop <name> moved x y z [tol]
//        (its first vertex as drawn, from where it was remembered)
//    meshprops list | add <name>|- <path> bone=<b>|socket=<s> | remove <name> | bind <name> bone=<b>|socket=<s> |
//        offset <name> x y z [rx ry rz] | scale <name> <s> | clip <name> <clip>|none (its own clip running
//        while held) | cliptime <s>|off (the props' clock pinned, for shots; off: it runs) |
//        browse (the "+" browser open) | hover add
//    meshprops expect prop <name> bound <bone|socket> [offset x y z [rx ry rz] [tol]] [scale s] [clip <c>|none] |
//        expect count <n> | expect none <name> | expect own|inherited <name> |
//        expect joint <joint> above <joint> <dy> [tol] (posed: the first joint's head that far above the second's)
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId RestHead { get; }
        public static partial WidgetId RestRotation { get; }
        public static partial WidgetId RestPosition { get; }
        public static partial WidgetId RestSocketRotation { get; }
        public static partial WidgetId RestOffset { get; }
        public static partial WidgetId RestOffsetRotation { get; }
        public static partial WidgetId RestScale { get; }
        public static partial WidgetId RestBind { get; }
        public static partial WidgetId RestRemove { get; }
        public static partial WidgetId RestOpenProp { get; }
        public static partial WidgetId RestBindMenu { get; }
        public static partial WidgetId RestPropClip { get; }
        public static partial WidgetId RestPropClipMenu { get; }
        public static partial WidgetId PropAdd { get; }
        public static partial WidgetId PropAddBrowser { get; }
        public static partial WidgetId PropMenu { get; }
        public static partial WidgetId RestStrip { get; }
    }

    private sealed class RestXform
    {
        public required MeshRestKind Kind;
        public required string Name;
        public required MeshFile Start;
        // View (MeshEditor.Placed.cs): the pose its bind is drawn at (identity at rest), the
        // joints as the transform began (null: the Bind Pose, the preview's rest frames), and
        // whether the clip was playing (paused meanwhile, played again after).
        public Matrix4x4 Pose = Matrix4x4.Identity;
        public Matrix4x4[]? World;
        public bool WasPlaying;
    }

    private const float SocketPickPixels = 8f;

    // The selected prop (the bone is _animBone, the socket _highlightSocket).
    private string? _restProp;
    private RestXform? _restXform;
    // The rig as a running transform would leave it (null: none): drawn instead of the document's.
    private (MeshFile Source, Matrix4x4[] World, int Revision)? _restPreview;
    private int _restPreviewRevision;
    private string _lastRest = "none";
    private string? _lastRefusal;
    private bool _restoreRestEdit;
    // The selected prop's axes (a one-socket overlay at its origin).
    private readonly MeshSocketOverlay _restGizmo = new();
    private List<MeshSocket> _restGizmoSockets = [];
    private Matrix4x4 _restGizmoFrame;
    // The PROPS "+" browser.
    private bool _propAddPending;
    private Rect _propAddAnchor;
    private string[] _propAddItems = [];
    // `meshrest remember`.
    private (Vector3[] Vertices, Dictionary<string, Vector3> Props)? _restRemembered;

    // Animate with Rest shown: the rig is what G / R edit.
    internal bool IsRestEdit => _animating && !IsViewing && !_pose.Shown && !_pose.Live;   // LIVE: no rest edits under the stream

    private MeshRestKind RestSelected =>
        _selectedCamera != null ? MeshRestKind.Camera : _selectedEffect != null ? MeshRestKind.Effect : _restProp != null ? MeshRestKind.Prop : _highlightSocket != null ? MeshRestKind.Socket : _animBone != null ? MeshRestKind.Bone : MeshRestKind.None;

    private string? RestSelectedName => RestSelected switch
    {
        MeshRestKind.Camera => _selectedCamera,
        MeshRestKind.Effect => _selectedEffect,
        MeshRestKind.Prop => _restProp,
        MeshRestKind.Socket => _highlightSocket,
        MeshRestKind.Bone => _animBone,
        _ => null,
    };

    // ---- the mode ----

    // Animate at Rest (6, then Rest): from any mode; from another mode what was picked there
    // becomes the selection (MeshEditor.RigKeys.cs).
    private bool EnterRestEdit()
    {
        var entering = !_animating;
        if (entering && !EnterAnimate()) return false;
        if (View.IsTransforming) View.Transform.Cancel();
        EndTimelineDrag(commit: false);
        _animDiamond = null;
        _previewEdits = null;
        _pose.Rest();
        ShowRest();
        _bindPoseChosen = true;
        if (entering) CarryPicked();
        _lastRest = "bind pose: editing the rig";
        return true;
    }

    // Each frame (Update): a remembered rest edit back once the surface is built; a selection
    // whose thing is gone cleared.
    private void UpdateRestEdit()
    {
        if (_restoreRestEdit && _surface.Rebuilds > 0)
        {
            _restoreRestEdit = false;
            if (!IsViewing && IsRigged && _document.Rig != null) EnterRestEdit();
        }
        var source = _document.Source;
        if (_restProp != null && !source.PropBindings.Exists(b => b.Name == _restProp)) _restProp = null;
        if (_highlightSocket != null && !source.Sockets.Exists(s => s.Name == _highlightSocket)) _highlightSocket = null;
    }

    // One thing selected (null name: none of that kind, and nothing else).
    private void SelectRest(MeshRestKind kind, string? name)
    {
        _restProp = kind == MeshRestKind.Prop ? name : null;
        _highlightSocket = kind == MeshRestKind.Socket ? name : null;
        _selectedCamera = kind == MeshRestKind.Camera ? name : null;
        _selectedEffect = kind == MeshRestKind.Effect ? name : null;
        if (kind == MeshRestKind.Bone) SelectAnimBone(name);
        else SelectAnimBone(null);
        _highlightBone = null;
    }

    // ---- input ----

    private void UpdateRestInput()
    {
        // X / Delete: the selected camera (MeshEditor.Cameras.cs), else the selected prop.
        if (DeleteSelectedCamera()) return;
        if (View3DControls.WasKeyPressed(View3DAction.Delete))
        {
            if (_restProp != null) RemovePropFromEditor(_restProp);
            else if (_selectedEffect != null) RemoveEffectFromEditor(_selectedEffect);
            else Log.Info("bind pose: X / Delete removes the selected prop or effect (select one)");
        }
        else if (View3DControls.WasKeyPressed(View3DAction.PoseRest)) SelectRest(MeshRestKind.None, null);
        else if (View3DControls.WasKeyPressed(View3DAction.PosePlay) && _pose.Clips.Count > 0) TogglePlay();
        if (View.IsOverScene && !View.IsDragging && View3DControls.WasPressed(View3DAction.Select, out _))
            PickRestAt(View.MouseViewPixels);
    }

    // A click: the bone under it, else the socket, else the prop; nothing clears.
    private void PickRestAt(Vector2 pixel)
    {
        var joint = _showBones ? PickBone(pixel) : -1;
        if (joint >= 0 && _pose.Rig is { } rig)
        {
            SelectRest(MeshRestKind.Bone, rig.BoneNames[joint]);
            return;
        }
        if (_showSockets && PickSocketAt(pixel) is { } socket)
        {
            SelectRest(MeshRestKind.Socket, socket);
            return;
        }
        if (PickCameraAt(pixel) is { } camera)
        {
            SelectRest(MeshRestKind.Camera, camera);
            return;
        }
        if (PickPropAt(pixel) is { } prop)
        {
            SelectRest(MeshRestKind.Prop, prop);
            return;
        }
        SelectRest(MeshRestKind.None, null);
    }

    private string? PickSocketAt(Vector2 pixel)
    {
        var view = View.TransformView;
        var source = _document.Source;
        string? best = null;
        var bestDistance = SocketPickPixels;
        foreach (var socket in source.Sockets)
        {
            if (IsSocketHidden(socket) || SocketWhereShown(socket.Name) is not { } at || !view.Project(at, out var p)) continue;
            var d = Vector2.Distance(p, pixel);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = socket.Name;
            }
        }
        return best;
    }

    private string? PickPropAt(Vector2 pixel)
    {
        if (_propPreview.Count == 0) return null;
        var (origin, direction) = View.TransformView.Ray(pixel);
        var hit = _propPreview.Pick(origin, direction, float.MaxValue, _hiddenProps, out _);
        if (hit < 0) return null;
        // A nested prop is placed by its holder prop's file: the holder prop is what moves here.
        var name = _propPreview.Name(hit);
        var own = _document.Source.Props.Find(p => name == p.Name || name.StartsWith(p.Name + "/", StringComparison.Ordinal));
        return own?.Name ?? name;
    }

    // ---- the transform (G / R on the selection) ----

    private string? RestRefusal(MeshRestKind kind, string name)
    {
        var source = _document.Source;
        return kind switch
        {
            MeshRestKind.Bone => MeshRestEdit.BoneRefusal(source, name),
            MeshRestKind.Socket => MeshRestEdit.SocketRefusal(source, name),
            MeshRestKind.Prop => MeshRestEdit.PropRefusal(source, name),
            MeshRestKind.Camera => MeshRestEdit.CameraRefusal(source, name),
            MeshRestKind.Effect => MeshEffectEdit.Refusal(source, name),
            _ => "nothing selected",
        };
    }

    // A refusal short enough for a field's width: where to edit it instead (null: not refused).
    private string? RestNote(MeshRestKind kind, string name)
    {
        var source = _document.Source;
        if (RestRefusal(kind, name) is not { } refusal) return null;
        if (IsVariant && kind == MeshRestKind.Prop && source.IsInheritedProp(name) && source.PropBindings.Find(b => b.Name == name) is { } inherited)
            return "the parent's: placed in " + Path.GetFileName(inherited.DeclaredIn);
        // A held prop's bone, socket or effect is its file's, on a variant (a kit) too.
        var prop = kind switch
        {
            MeshRestKind.Bone => source.Bones.Find(b => b.Name == name)?.Prop,
            MeshRestKind.Socket => source.Sockets.Find(s => s.Name == name)?.Prop,
            _ => null,
        };
        if (prop != null) return "edit in " + MeshRestEdit.PropFile(source, prop);
        if (kind == MeshRestKind.Effect && MeshEffectEdit.Bindings(source)?.Find(b => b.Name == name) is { } effect &&
            (effect.Source == MeshEffectSource.Prop || effect.Inherited))
            return (effect.Source == MeshEffectSource.Prop ? "edit in " : "the parent's: placed in ") + Path.GetFileName(effect.DeclaredIn);
        if (IsVariant && kind != MeshRestKind.Prop) return "the parent's rig";
        if (kind == MeshRestKind.Prop && source.PropBindings.Find(b => b.Name == name) is { } binding)
            return "placed in " + Path.GetFileName(binding.DeclaredIn);
        return refusal;
    }

    // A rig edit refused: said in the view (MeshEditor.RigKeys.cs) and logged.
    private void Refuse(string refusal)
    {
        _lastRefusal = refusal;
        _lastRest = "refused: " + refusal;
        KeyNote($"Refused at the Bind Pose{MeshRigKeys.NoteBreak}{refusal}");
    }

    private void CollectRestPoints(List<Vector3> points)
    {
        _restXform = null;
        _restPreview = null;
        var kind = RestSelected;
        if (kind == MeshRestKind.None || RestSelectedName is not { } name) return;
        if (RestRefusal(kind, name) is { } refusal)
        {
            Refuse(refusal);
            return;
        }
        var source = _document.Source;
        var frame = kind switch
        {
            MeshRestKind.Bone => MeshRestEdit.BoneRest(source.Bones[source.FindBone(name)]),
            MeshRestKind.Socket => MeshRestEdit.SocketRest(source, source.Sockets.Find(s => s.Name == name)!),
            MeshRestKind.Camera => MeshRestEdit.CameraRest(source, source.FindCamera(name)!),
            MeshRestKind.Effect => MeshEffectEdit.Rest(source, source.Effects.Find(e => e.Name == name)!),
            _ => MeshRestEdit.PropRest(source, source.Props.Find(p => p.Name == name)!),
        };
        _restXform = new RestXform { Kind = kind, Name = name, Start = source };
        points.Add(frame.Translation);
    }

    private MeshFile ApplyRest(RestXform x, in View3DTransformDelta delta)
    {
        // S: a prop's uniform scale (the factor farthest from 1, as Ragdoll's radius).
        if (View.Transform.Mode == View3DTransformMode.Resize)
            return x.Kind switch
            {
                MeshRestKind.Prop => MeshRestEdit.ScaleProp(x.Start, x.Name, ScaleFactor(delta)),
                MeshRestKind.Effect => MeshEffectEdit.Scale(x.Start, x.Name, ScaleFactor(delta)),
                _ => x.Start,
            };
        var d = MeshRestEdit.Delta(delta.Pivot, delta.Rotation, delta.Translation);
        // In View on a clip: the move made where it is drawn, kept on its bind at rest.
        if (!x.Pose.IsIdentity) d = MeshPlaced.AtRest(d, x.Pose);
        return x.Kind switch
        {
            MeshRestKind.Bone => MeshRestEdit.MoveBone(x.Start, x.Name, d),
            MeshRestKind.Socket => MeshRestEdit.MoveSocket(x.Start, x.Name, d),
            MeshRestKind.Camera => MeshRestEdit.MoveCamera(x.Start, x.Name, d),
            MeshRestKind.Effect => MeshEffectEdit.Move(x.Start, x.Name, d),
            _ => MeshRestEdit.MoveProp(x.Start, x.Name, d),
        };
    }

    private void PreviewRestTransform(in View3DTransformDelta delta)
    {
        if (_restXform is not { } x) return;
        try { ShowRestPreview(ApplyRest(x, delta), x.World); }
        catch (Exception e) when (e is RestEditException or InvalidDataException) { _lastRest = "preview: " + e.Message; }
    }

    private void CommitRestTransform(in View3DTransformDelta delta)
    {
        if (_restXform is not { } x) return;
        _restXform = null;
        _restPreview = null;
        ResumeAfterPlaced(x);
        if (delta.IsIdentity) return;
        MeshFile next;
        try { next = ApplyRest(x, delta); }
        catch (Exception e) when (e is RestEditException or InvalidDataException)
        {
            Refuse(e.Message);
            return;
        }
        var what = $"{View.Transform.Mode switch { View3DTransformMode.Rotate => "rotated", View3DTransformMode.Resize => "scaled", _ => "moved" }} {KindName(x.Kind)} {x.Name}";
        _lastPlaced = $"{what}{(IsPosed(x.Pose) ? " (posed)" : "")}";
        CommitRig(next, what);
    }

    private void CancelRestTransform()
    {
        if (_restXform is { } x) ResumeAfterPlaced(x);
        _restXform = null;
        _restPreview = null;
    }

    private static string KindName(MeshRestKind kind) => MeshRestEdit.KindName(kind);

    // The rig a preview would leave, drawn in place of the document's: each joint of the rig
    // shown (the same bones, in the same order) at its rest frame in the preview's source; in
    // View (posed: the joints given, as the transform began) only what is placed moves. A static
    // mesh has no joints: the preview's source alone (its effects, cameras).
    private void ShowRestPreview(MeshFile source, Matrix4x4[]? posed = null)
    {
        if (posed != null || _pose.Rig is not { } rig)
        {
            _restPreview = (source, posed ?? [], (1 << 29) + ++_restPreviewRevision);
            return;
        }
        var world = new Matrix4x4[rig.JointCount];
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < source.Bones.Count; i++) index.TryAdd(source.Bones[i].Name, i);
        for (var j = 0; j < world.Length; j++)
            world[j] = index.TryGetValue(rig.BoneNames[j], out var b) ? MeshRestEdit.BoneRest(source.Bones[b]) : rig.RestModel[j];
        _restPreview = (source, world, (1 << 29) + ++_restPreviewRevision);
    }

    // The preview's joints (false: none running; draw the pose's).
    private bool RestPreviewWorld(out ReadOnlySpan<Matrix4x4> world, out int revision, out MeshFile source)
    {
        if (_restPreview is { } preview)
        {
            world = preview.World;
            revision = preview.Revision;
            source = preview.Source;
            return true;
        }
        world = default;
        revision = 0;
        source = _document.Source;
        return false;
    }

    // A new rig: one undo step, the document's Source replaced (Ctrl+S writes it).
    private bool CommitRig(MeshFile next, string what, bool record = true)
    {
        if (record) Undo.Record(_document);
        _document.SetRig(next);
        _restPreview = null;
        _lastRest = what;
        _lastRefusal = null;
        return true;
    }

    // An edit from a field, a menu or a verb: the edit's own refusal logged, else committed.
    private bool TryRig(Func<MeshFile, MeshFile> edit, string what, bool record = true)
    {
        try { return CommitRig(edit(_document.Source), what, record); }
        catch (Exception e) when (e is RestEditException or InvalidDataException)
        {
            Refuse(e.Message);
            return false;
        }
    }

    // ---- props ----

    private bool AddPropFromEditor(string file, string? name = null, string? bone = null, string? socket = null)
    {
        var source = _document.Source;
        if (MeshRestEdit.PropsRefusal(source) is { } refusal)
        {
            Refuse(refusal);
            return false;
        }
        if (bone == null && socket == null)
        {
            // The selected socket, else the selected bone, else the first root bone.
            if (_highlightSocket != null) socket = _highlightSocket;
            else if (ChosenBone is { } chosen) bone = chosen;
            else bone = source.Bones.FirstOrDefault(b => b.Prop == null && (b.Parent == null || source.FindBone(b.Parent) < 0))?.Name;
        }
        name ??= MeshRestEdit.DefaultPropName(source, file);
        var path = MeshRestEdit.RelativePath(source, file);
        if (!TryRig(s => MeshRestEdit.AddProp(s, name, path, bone, socket), $"added prop {name} ({path}) on {(socket != null ? "socket " + socket : bone)}")) return false;
        SelectRest(MeshRestKind.Prop, name);
        _closedSections.Remove(MeshOutlinerTree.PropsSection);
        return true;
    }

    private bool RemovePropFromEditor(string name)
    {
        if (!TryRig(s => MeshRestEdit.RemoveProp(s, name), $"removed prop {name}")) return false;
        if (_restProp == name) _restProp = null;
        SetPropHidden(name, false);
        return true;
    }

    private bool BindPropFromEditor(string name, string? bone, string? socket) =>
        TryRig(s => MeshRestEdit.BindProp(s, name, bone, socket), $"prop {name} on {(socket != null ? "socket " + socket : bone)}");

    private bool SetPropClipFromEditor(string name, string? clip) =>
        TryRig(s => MeshRestEdit.SetPropClip(s, name, clip), clip != null ? $"prop {name} plays its clip {clip}" : $"prop {name} has no clip");

    // A prop's Clip choices: none, then the prop file's own clips.
    private void PropClipMenu(string name)
    {
        var binding = _document.Source.PropBindings.Find(b => b.Name == name);
        var items = new List<PopupMenuItem> { PopupMenuItem.Item("none", () => SetPropClipFromEditor(name, null)) };
        if (binding?.Rig != null)
            foreach (var clip in binding.Mesh.Clips)
            {
                var clipName = clip.Name;
                items.Add(PopupMenuItem.Item(clipName, () => SetPropClipFromEditor(name, clipName)));
            }
        UI.OpenPopupMenu(WidgetIds.RestPropClipMenu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // The .mesh files the "+" offers: every .mesh document but this one.
    private string[] PropCandidates() =>
        [.. Project.Documents.OfType<MeshDocument>().Where(d => d != Document).Select(d => d.Name).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];

    private void OpenPropAdd(Rect anchor)
    {
        if (MeshRestEdit.PropsRefusal(_document.Source) is { } refusal)
        {
            Refuse(refusal);
            return;
        }
        _propAddPending = true;
        _propAddAnchor = anchor;
    }

    // UpdateUI: the "+" browser (opened by the PROPS header button).
    private void PropAddUI()
    {
        if (_propAddPending)
        {
            _propAddPending = false;
            _propAddItems = PropCandidates();
            AssetBrowser.OpenAt(WidgetIds.PropAddBrowser, _propAddAnchor);
        }
        var picked = AssetBrowser.Popup(WidgetIds.PropAddBrowser, _propAddItems,
            name => Project.Documents.FirstOrDefault(d => d.Name == name && d is MeshDocument)?.DrawThumbnail() == true);
        if (picked != null && Project.Documents.FirstOrDefault(d => d.Name == picked && d is MeshDocument) is { } document)
            AddPropFromEditor(document.Path);
    }

    // The PROPS header: its "+".
    private void PropsHeaderUI()
    {
        if (EditorOutliner.HeaderButton(WidgetIds.PropAdd, EditorAssets.Sprites.IconAdd))
            OpenPropAdd(UI.GetElementWorldRect(WidgetIds.PropAdd));
    }

    // A prop row's menu (right click): Remove (the mesh's own props), Open; an inherited one
    // (a variant's parent's) names the file that holds it and opens it.
    private void PropMenu(string name)
    {
        var source = _document.Source;
        var own = source.Props.Exists(p => p.Name == name);
        var items = new List<PopupMenuItem>();
        if (own) items.Add(PopupMenuItem.Item("Remove", () => RemovePropFromEditor(name), new KeyBinding(InputCode.KeyDelete), icon: EditorAssets.Sprites.IconDelete));
        items.Add(PopupMenuItem.Item(_soloProp == name ? "Restore prop visibility" : "Isolate prop", () => ToggleSolo(name)));
        items.Add(PopupMenuItem.Item("Open", () => (_document as SkinnedMeshDocument)?.OpenProp(name)));
        if (source.IsInheritedProp(name) && source.PropBindings.Find(b => b.Name == name) is { } binding)
            items.Add(PopupMenuItem.Item($"Open {Path.GetFileName(binding.DeclaredIn)} (holds it)", () => OpenPropHolder(name)));
        UI.OpenPopupMenu(WidgetIds.PropMenu, items.ToArray(), EditorStyle.ContextMenu.Style);
    }

    // The bind choices for a prop: the mesh's own sockets, then its own bones (a prop's parts are
    // its file's).
    private List<(string Label, string? Bone, string? Socket)> BindChoices()
    {
        var source = _document.Source;
        var choices = new List<(string, string?, string?)>();
        foreach (var socket in source.Sockets)
            if (socket.Prop == null) choices.Add(("socket " + socket.Name, null, socket.Name));
        foreach (var bone in source.Bones)
            if (bone.Prop == null) choices.Add(("bone " + bone.Name, bone.Name, null));
        return choices;
    }

    // The file that places a prop opens (an inherited prop: the parent; a nested one: its holder
    // prop's file).
    private bool OpenPropHolder(string name)
    {
        var bindings = _document.Source.PropBindings;
        var binding = bindings.Find(b => b.Name == name);
        if (binding == null)
        {
            Log.Info($"no prop `{name}`");
            return false;
        }
        // Nested: a prop's holder prop in its place on this mesh, else the parent (isolation).
        return binding.Parent >= 0 && binding.Parent < bindings.Count
            ? OpenPropNested(bindings[binding.Parent].Name)
            : OpenNestedFile(binding.DeclaredIn, ParentContext, name);
    }

    private void BindMenu(string prop)
    {
        var items = BindChoices().Select(c => PopupMenuItem.Item(c.Label, () => BindPropFromEditor(prop, c.Bone, c.Socket))).ToArray();
        UI.OpenPopupMenu(WidgetIds.RestBindMenu, items, EditorStyle.ContextMenu.Style);
    }

    // ---- drawing ----

    // The selected prop's axes at its origin (Rest).
    private void DrawRestGizmo()
    {
        if (!IsRestEdit || _restProp == null || IsPropHidden(_restProp)) return;
        RestPreviewWorld(out _, out _, out var source);
        var frame = PropFrame(source, _restProp);
        if (frame is not { } m) return;
        DrawGizmoAt(_restProp, m);
    }

    // A triad (X red, Y green, Z blue) and an active dot at a model frame (its scale left out):
    // the selected prop's at the Bind Pose, what View has selected (MeshEditor.Placed.cs).
    private void DrawGizmoAt(string name, in Matrix4x4 m)
    {
        if (_restGizmoSockets.Count == 0 || m != _restGizmoFrame || _restGizmoSockets[0].Name != name)
        {
            _restGizmoFrame = m;
            var frame = FrameOf(m);
            _restGizmoSockets = [new MeshSocket { Name = name, Position = frame.Origin, LocalRotation = frame.Rotation }];
        }
        _restGizmo.Prepare(_restGizmoSockets, null, default, 0, View, 0);
        _restGizmo.Draw(View, inFront: true);
    }

    // A prop's model frame at rest (a nested one's too, from its binding).
    private static Matrix4x4? PropFrame(MeshFile source, string name)
    {
        if (source.Props.Find(p => p.Name == name) is { } own) return MeshRestEdit.PropRest(source, own);
        if (source.PropBindings.Find(b => b.Name == name) is not { } binding) return null;
        // Its frame without its scale (Local = S * a rigid frame).
        var local = binding.Scale != 1f ? Matrix4x4.CreateScale(1f / binding.Scale) * binding.Local : binding.Local;
        return binding.Bone != null && source.FindBone(binding.Bone) is var b and >= 0
            ? local * MeshRestEdit.BoneRest(source.Bones[b]) : local;
    }

    // The strip along the bottom (Rest's place for the timeline).
    private void RestStripUI()
    {
        var kind = RestSelected;
        var name = RestSelectedName;
        var text = IsVariant ? "Bind Pose: the rig is the parent's (read-only); its own props are edited here" : "Bind Pose: editing the rig";
        var note = name != null ? RestNote(kind, name) : null;
        var hint = kind == MeshRestKind.None ? (IsVariant ? "click one of its own props" : "click a bone, socket, prop or camera")
            : note != null ? $"{KindName(kind)} {name}: read-only, {note}"
            : $"{KindName(kind)} {name}: G moves, R rotates" + (kind is MeshRestKind.Prop or MeshRestKind.Effect ? ", S scales, X removes" : kind == MeshRestKind.Camera ? ", X removes" : "");
        using (UI.BeginContainer(View3D.BottomPanel, new ContainerStyle { AlignY = Align.Max, Width = Size.Percent(1), Height = TimelineRowHeight + 12f, Background = TimelineBackground, Padding = new EdgeInsets(6f, 10f, 6f, 10f) }))
        using (UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow)))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            UI.Text(text, EditorStyle.Text.Primary);
            using (UI.BeginFlex())
                UI.Text("   " + hint, EditorStyle.Text.Secondary);
        }
    }

    // ---- inspector ----

    private void RestInspectorUI()
    {
        using (EditorInspector.BeginSection("BIND POSE"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            if (IsVariant) VariantNoteUI("The parent's rig: read-only (its own props are placed here)");
            else
                using (EditorInspector.BeginProperty(""))
                    UI.Text("Bind Pose: editing the rig", primary);
            var source = _document.Source;
            var kind = RestSelected;
            var name = RestSelectedName;
            using (EditorInspector.BeginProperty(kind == MeshRestKind.None ? "Selected" : KindName(kind) switch { "bone" => "Bone", "socket" => "Socket", "camera" => "Camera", "effect" => "Effect", _ => "Prop" }))
                UI.Text(name ?? "none (click a bone, socket, prop or camera)", name != null ? primary : secondary);
            if (name == null) return;
            var refusal = RestRefusal(kind, name);
            if (refusal != null && (!IsVariant || kind == MeshRestKind.Prop))
                using (EditorInspector.BeginProperty("Read-only"))
                    UI.Text(RestNote(kind, name) ?? refusal, secondary);
            // A prop's file opens whatever the rig allows here (a variant's props too).
            if (kind == MeshRestKind.Prop) PropAssetUI(name);
            using (UI.BeginEnabled(refusal == null))
            {
                switch (kind)
                {
                    case MeshRestKind.Bone:
                    {
                        var bone = source.Bones[source.FindBone(name)];
                        var rotation = bone.RestRotation is { } q ? RigImporter.ToEulerXyz(q) : bone.Rotation;
                        BoneFieldsUI(name, bone.Head, rotation);
                        break;
                    }
                    case MeshRestKind.Socket:
                    {
                        var socket = source.Sockets.Find(s => s.Name == name)!;
                        using (EditorInspector.BeginProperty("On")) UI.Text(socket.Bone ?? "(model)", secondary);
                        var rotation = socket.LocalRotation is { } q ? RigImporter.ToEulerXyz(q) : socket.Rotation;
                        Vector3 position, turn;
                        using (EditorInspector.BeginProperty("Position"))
                            position = EditorInspector.Vector3Field(WidgetIds.RestPosition, socket.Position, _document, 0.01f, 0.001f, format: "0.####");
                        using (EditorInspector.BeginProperty("Rotation"))
                            turn = EditorInspector.Vector3Field(WidgetIds.RestSocketRotation, rotation, _document, 1f, 0.1f, format: "0.##");
                        EditorInspector.Tooltip(WidgetIds.RestPosition, "Where the socket sits on its bone, in the bone's frame (G / R in the view set it too; Alt+G puts it on the bone, Alt+R takes its rotation off)");
                        if (refusal == null && (position != socket.Position || turn != rotation))
                            TryRig(s => MeshRestEdit.SetSocket(s, name, position, turn), $"socket {name} set", record: false);
                        break;
                    }
                    case MeshRestKind.Prop:
                        PropFieldsUI(name, refusal);
                        break;
                    case MeshRestKind.Camera:
                        CameraFieldsUI(name, refusal);
                        break;
                    // An effect's fields are its EFFECT section's (MeshEditor.Effects.cs).
                }
            }
        }
    }

    private void BoneFieldsUI(string name, Vector3 head, Vector3 rotation)
    {
        Vector3 nextHead, nextRotation;
        using (EditorInspector.BeginProperty("Head"))
            nextHead = EditorInspector.Vector3Field(WidgetIds.RestHead, head, _document, 0.01f, 0.001f, format: "0.####");
        using (EditorInspector.BeginProperty("Rotation"))
            nextRotation = EditorInspector.Vector3Field(WidgetIds.RestRotation, rotation, _document, 1f, 0.1f, format: "0.##");
        EditorInspector.Tooltip(WidgetIds.RestHead, "The bone's head in the bind pose (model space); its children follow, the mesh stays");
        if (nextHead != head || nextRotation != rotation)
            TryRig(s => MeshRestEdit.SetBone(s, name, nextHead, nextRotation), $"bone {name} set", record: false);
    }

    // The prop's file and the button that opens it (the outliner's rows have no link: its
    // right-click menu opens it too).
    private void PropAssetUI(string name)
    {
        var source = _document.Source;
        var binding = source.PropBindings.Find(b => b.Name == name);
        var file = binding != null ? Path.GetFileName(binding.File) : source.Props.Find(p => p.Name == name)?.Path ?? "";
        using (EditorInspector.BeginProperty("Asset"))
            UI.Text(file, EditorStyle.Text.Secondary);
        using (EditorInspector.BeginProperty(""))
            if (UI.Button(WidgetIds.RestOpenProp, "Open", EditorStyle.Button.Secondary)) (_document as SkinnedMeshDocument)?.OpenProp(name);
        EditorInspector.Tooltip(WidgetIds.RestOpenProp, $"Open {file}");
    }

    private void PropFieldsUI(string name, string? refusal)
    {
        var prop = _document.Source.Props.Find(p => p.Name == name);
        if (prop == null) return;
        var bind = prop.Socket != null ? "socket " + prop.Socket : "bone " + prop.Bone;
        using (EditorInspector.BeginProperty("Bind"))
            if (UI.Button(WidgetIds.RestBind, bind, EditorStyle.Button.Secondary) && refusal == null) BindMenu(name);
        EditorInspector.Tooltip(WidgetIds.RestBind, "The socket or bone the prop is on (its offset is kept: it is relative to the bind)");
        Vector3 position, rotation;
        float scale;
        using (EditorInspector.BeginProperty("Offset"))
            position = EditorInspector.Vector3Field(WidgetIds.RestOffset, prop.Position, _document, 0.01f, 0.001f, format: "0.####");
        using (EditorInspector.BeginProperty("Rotation"))
            rotation = EditorInspector.Vector3Field(WidgetIds.RestOffsetRotation, prop.Rotation, _document, 1f, 0.1f, format: "0.##");
        using (EditorInspector.BeginProperty("Scale"))
            scale = EditorInspector.FloatField(WidgetIds.RestScale, prop.Scale, _document, 0.01f, 0.001f, min: 0.001f, format: "0.####");
        EditorInspector.Tooltip(WidgetIds.RestOffset, "Where the prop sits on its bind, in the bind's frame (G / R in the view set it too; Alt+G puts it back on the bind, Alt+R takes its rotation off)");
        EditorInspector.Tooltip(WidgetIds.RestOffsetRotation, "How the prop is turned on its bind, in the bind's frame (R in the view sets it too; Alt+R puts it back to 0 0 0)");
        EditorInspector.Tooltip(WidgetIds.RestScale, "The prop's size, the same on every axis, about its origin (S in the view sets it too)");
        if (refusal == null && (position != prop.Position || rotation != prop.Rotation))
            TryRig(s => MeshRestEdit.SetPropOffset(s, name, position, rotation), $"prop {name} offset set", record: false);
        else if (refusal == null && scale != prop.Scale && scale > 0f)
            TryRig(s => MeshRestEdit.SetPropScale(s, name, scale), $"prop {name} scale set", record: false);
        // Its own clip, running on its own clock while it is held (a skinned prop's).
        var binding = _document.Source.PropBindings.Find(b => b.Name == name);
        if (binding?.Rig != null)
        {
            using (EditorInspector.BeginProperty("Clip"))
                if (UI.Button(WidgetIds.RestPropClip, prop.Clip ?? "none", EditorStyle.Button.Secondary) && refusal == null) PropClipMenu(name);
            EditorInspector.Tooltip(WidgetIds.RestPropClip, binding.Mesh.Clips.Count == 0
                ? $"{Path.GetFileName(binding.File)} has no clips"
                : "The prop's own clip, looping on its own clock while it is held (a holder clip that keys the prop's bones wins)");
        }
        using (EditorInspector.BeginProperty(""))
            if (UI.Button(WidgetIds.RestRemove, "Remove prop (X)", EditorStyle.Button.Secondary) && refusal == null) RemovePropFromEditor(name);
    }

    private string RestText()
    {
        var source = _document.Source;
        var props = string.Join(", ", source.Props.Select(p => $"{p.Name} on {(p.Socket != null ? "socket " + p.Socket : p.Bone)}{(p.HasOffset ? $" offset {Vec(p.Position)} {Vec(p.Rotation)}" : "")}" +
            (p.HasScale ? string.Create(CultureInfo.InvariantCulture, $" scale {p.Scale:0.####}") : "") + (p.Clip != null ? $" clip {p.Clip}" : "")));
        var inherited = source.InheritedPropCount > 0
            ? "; inherited " + string.Join(", ", source.PropBindings.Take(source.InheritedPropCount).Where(b => b.Parent < 0).Select(b => $"{b.Name} ({Path.GetFileName(b.DeclaredIn)})"))
            : "";
        return $"rest edit {(IsRestEdit ? "on" : "off")}, selected {KindName(RestSelected)} {RestSelectedName ?? ""}, transform {(_restXform != null ? $"{KindName(_restXform.Kind)} {_restXform.Name}" : "none")}, " +
            $"last: {_lastRest}{(_lastRefusal != null ? $", last refusal: {_lastRefusal}" : "")}; props {(props.Length == 0 ? "none" : props)}{inherited}; " +
            $"prop imports rebuilt {_propPreview.Rebuilds}; {KeyNoteText()}; document {(_document.IsModified ? "modified" : "not modified")}";
    }

    // ---- script verbs ----

    private static MeshEditor? _restEditor;
    private static bool _restVerbsRegistered;

    private void RegisterRestVerbs()
    {
        _restEditor = this;
        if (_restVerbsRegistered) return;
        _restVerbsRegistered = true;
        EditorAutomation.RegisterVerb("meshrest", RunRestVerb);
        EditorAutomation.RegisterVerb("meshbind", RunRestVerb);      // meshrest's new name (both kept)
        EditorAutomation.RegisterVerb("meshprops", RunPropsVerb);
    }

    private const string RestUsage = "meshrest: select bone|socket|prop|camera|effect <name> | select none | move <m> [axis x|y|z] | rotate <deg> [axis x|y|z] | scale <factor> (a prop, an effect) | " +
        "set bone <name> x y z [rx ry rz] | set socket <name> x y z [rx ry rz] | clear position|rotation (Alt+G / Alt+R) | bind (old: rest) | info | remember | expect bind on|off | " +
        "expect selected bone|socket|prop|camera|effect <name>|none | expect bone <name> x y z [tol] | expect socket <name> x y z [tol] | " +
        "expect socket <name> offset x y z [rx ry rz] [tol] | expect refused <text> | expect note <text>|none | " +
        "expect vertices same | expect prop <name> moved x y z [tol]";

    private const string PropsUsage = "meshprops: list | select <name>|none (its row's click: in View, or at the Bind Pose there) | add <name>|- <path> bone=<b>|socket=<s> | remove <name> | bind <name> bone=<b>|socket=<s> | " +
        "offset <name> x y z [rx ry rz] | scale <name> <s> | clip <name> <clip>|none | cliptime <s>|off | browse | hover add | open <name> (its mesh nested, in place) | " +
        "expect prop <name> bound <bone|socket> [offset x y z [rx ry rz] [tol]] [scale s] [clip <c>|none] | " +
        "expect count <n> | expect none <name> | expect own|inherited <name> | expect joint <joint> above <joint> <dy> [tol]";

    private static MeshEditor? RestEditor(string verb, out string? error)
    {
        var editor = _restEditor;
        error = null;
        if (editor == null || Workspace.ActiveEditor != editor) error = $"{verb}: no mesh editor is open (open a .mesh)";
        else if (!editor.IsRigged) error = $"{verb}: the mesh has no rig (no bones)";
        return error == null ? editor : null;
    }

    private static string? RunRestVerb(string[] args)
    {
        if (RestEditor("meshrest", out var error) is not { } editor) return error;
        if (args.Length < 2) return RestUsage;
        editor.SyncPose();
        switch (args[1].ToLowerInvariant())
        {
            case "bind" or "rest":
                return editor.EnterRestEdit() ? null : "meshrest: Animate can't be had (no rig)";
            case "info":
                Log.Info("meshrest: " + editor.RestText());
                return null;
            case "remember":
            {
                var props = new Dictionary<string, Vector3>(StringComparer.Ordinal);
                for (var i = 0; i < editor._propPreview.Count; i++)
                    if (editor._propPreview.VertexCount(i) > 0) props[editor._propPreview.Name(i)] = editor._propPreview.Position(i, 0);
                editor._restRemembered = ([.. editor._document.Source.Vertices], props);
                return null;
            }
            case "select" when args.Length > 2 && args[2] == "none":
                editor.SelectRest(MeshRestKind.None, null);
                return null;
            case "select" when args.Length > 3:
            {
                var source = editor._document.Source;
                var name = args[3];
                switch (args[2].ToLowerInvariant())
                {
                    case "bone":
                        if (editor.ResolveBone(name) is not { } bone) return $"meshrest: no bone `{name}`";
                        editor.SelectRest(MeshRestKind.Bone, bone);
                        return null;
                    case "socket":
                        if (source.Sockets.Find(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } socket) return $"meshrest: no socket `{name}`";
                        editor.SelectRest(MeshRestKind.Socket, socket.Name);
                        return null;
                    case "prop":
                        if (source.PropBindings.Find(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } prop) return $"meshrest: no prop `{name}`";
                        editor.SelectRest(MeshRestKind.Prop, prop.Name);
                        return null;
                    case "camera":
                        if (source.Cameras.Find(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } camera) return $"meshrest: no camera `{name}`";
                        editor.SelectRest(MeshRestKind.Camera, camera.Name);
                        return null;
                    case "effect":
                        if (!editor.EffectBindingsShown(source).Exists(b => b.Name == name)) return $"meshrest: no effect `{name}`";
                        editor.SelectRest(MeshRestKind.Effect, name);
                        return null;
                }
                return RestUsage;
            }
            case "move" or "grab" or "g":
                return editor.RunRestTransform(View3DTransformMode.Translate, args);
            case "rotate" or "r":
                return editor.RunRestTransform(View3DTransformMode.Rotate, args);
            case "scale" or "s":
                return editor.RunRestTransform(View3DTransformMode.Resize, args);
            case "clear" when args.Length > 2:
                return args[2].ToLowerInvariant() switch
                {
                    "position" or "offset" or "location" or "g" or "t" => editor.RunClear(rotation: false),
                    "rotation" or "r" => editor.RunClear(rotation: true),
                    _ => RestUsage,
                };
            case "set" when args.Length > 6:
            {
                var name = args[3];
                var at = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var source = editor._document.Source;
                switch (args[2].ToLowerInvariant())
                {
                    case "bone":
                    {
                        var bone = editor.ResolveBone(name) ?? name;
                        var index = source.FindBone(bone);
                        var turn = args.Length > 9 ? new Vector3(Float(args[7]), Float(args[8]), Float(args[9])) : index >= 0 ? source.Bones[index].Rotation : default;
                        editor.TryRig(s => MeshRestEdit.SetBone(s, bone, at, turn), $"bone {bone} set");
                        return null;
                    }
                    case "socket":
                    {
                        var socket = source.Sockets.Find(s => s.Name == name);
                        var turn = args.Length > 9 ? new Vector3(Float(args[7]), Float(args[8]), Float(args[9])) : socket?.Rotation ?? default;
                        editor.TryRig(s => MeshRestEdit.SetSocket(s, name, at, turn), $"socket {name} set");
                        return null;
                    }
                }
                return RestUsage;
            }
            case "expect" when args.Length > 2:
                return editor.ExpectRest(args);
        }
        return RestUsage;
    }

    private string? RunRestTransform(View3DTransformMode mode, string[] args)
    {
        // In View: what is placed there, where it is drawn (MeshEditor.Placed.cs).
        if (IsViewing) return RunPlacedTransform(mode, args);
        if (!IsRestEdit) return "meshrest: not at the Bind Pose in Animate (meshrest bind), nor in View";
        if (View.IsTransforming) return "meshrest: a transform is running";
        float? value = null;
        var axis = -1;
        for (var i = 2; i < args.Length; i++)
        {
            if (args[i].Equals("axis", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                axis = args[++i].ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -2 };
                if (axis < -1) return $"meshrest: unknown axis '{args[i]}' (x|y|z)";
            }
            else if (value == null && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                value = v;
            else
                return $"meshrest: unexpected '{args[i]}'";
        }
        if (value == null) return $"meshrest: {args[1]} needs a value";
        // A refusal is the edit's answer (logged, `expect refused` checks it), not a failed step.
        if (!View.Transform.Run(this, mode, axis, value.Value))
        {
            Log.Info($"meshrest: nothing moved ({_lastRest})");
            return null;
        }
        Log.Info($"meshrest: {View.Transform.LastText}; {_lastRest}");
        return null;
    }

    private string? ExpectRest(string[] args)
    {
        var source = _document.Source;
        switch (args[2].ToLowerInvariant())
        {
            case "bind" or "rest" when args.Length > 3:
                return IsRestEdit == (args[3] is "on" or "1") ? null : $"meshrest: expected rest edit {args[3]} ({RestText()})";
            case "selected" when args.Length > 4:
            {
                var want = args[4] is "none" or "-" ? null : args[4];
                var kind = args[3].ToLowerInvariant();
                var have = kind switch { "bone" => _animBone, "socket" => _highlightSocket, "prop" => _restProp, "camera" => _selectedCamera, "effect" => _selectedEffect, _ => null };
                if (kind == "bone" && want != null) want = ResolveBone(want) ?? want;
                return have == want ? null : $"meshrest: expected {kind} {want ?? "none"} selected, is {have ?? "none"} ({RestText()})";
            }
            case "bone" when args.Length > 6:
            {
                var index = source.FindBone(ResolveBone(args[3]) ?? args[3]);
                if (index < 0) return $"meshrest: no bone `{args[3]}`";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-4f;
                var head = source.Bones[index].Head;
                return Vector3.Distance(head, want) <= tolerance ? null : $"meshrest: expected {args[3]}'s head at {Vec(want)}, is at {Vec(head)}";
            }
            case "socket" when args.Length > 7 && args[4].Equals("offset", StringComparison.OrdinalIgnoreCase):
            {
                // In its bone's frame, as the file and the fields have it.
                var socket = source.Sockets.Find(s => s.Name == args[3]);
                if (socket == null) return $"meshrest: no socket `{args[3]}`";
                var position = new Vector3(Float(args[5]), Float(args[6]), Float(args[7]));
                var turned = args.Length > 10;
                var angles = MeshRestEdit.SocketAngles(socket);
                var rotation = turned ? new Vector3(Float(args[8]), Float(args[9]), Float(args[10])) : angles;
                var tolerance = args.Length > 11 ? Float(args[11]) : !turned && args.Length > 8 ? Float(args[8]) : 1e-4f;
                return Vector3.Distance(position, socket.Position) <= tolerance && Vector3.Distance(rotation, angles) <= Math.Max(tolerance, 1e-3f) ? null
                    : $"meshrest: socket {args[3]}'s offset is {Vec(socket.Position)} {Vec(angles)}, expected {Vec(position)} {Vec(rotation)}";
            }
            case "socket" when args.Length > 6:
            {
                var socket = source.Sockets.Find(s => s.Name == args[3]);
                if (socket == null) return $"meshrest: no socket `{args[3]}`";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-4f;
                var at = MeshRestEdit.SocketRest(source, socket).Translation;
                return Vector3.Distance(at, want) <= tolerance ? null : $"meshrest: expected socket {args[3]} at {Vec(want)}, is at {Vec(at)}";
            }
            case "note" when args.Length > 3:
                return ExpectKeyNote(args);
            case "refused" when args.Length > 3:
            {
                var want = string.Join(' ', args.Skip(3));
                return _lastRefusal != null && _lastRefusal.Contains(want, StringComparison.OrdinalIgnoreCase) ? null
                    : $"meshrest: expected a refusal with '{want}', last is '{_lastRefusal ?? "none"}'";
            }
            case "vertices" when args.Length > 3 && args[3] == "same":
            {
                if (_restRemembered is not { } r) return "meshrest: nothing remembered (meshrest remember)";
                var vertices = source.Vertices;
                if (vertices.Count != r.Vertices.Length) return $"meshrest: {vertices.Count} vertices, were {r.Vertices.Length}";
                for (var v = 0; v < vertices.Count; v++)
                    if (vertices[v] != r.Vertices[v]) return $"meshrest: vertex {v} at {Vec(vertices[v])}, was {Vec(r.Vertices[v])}";
                // And the view shows them there (the surface at rest).
                return _pose.Posed ? "meshrest: the view is posed" : RestMismatch();
            }
            case "prop" when args.Length > 7 && args[4] == "moved":
            {
                if (_restRemembered is not { } r) return "meshrest: nothing remembered (meshrest remember)";
                var shown = FindShownProp(args[3]);
                if (shown < 0 || !r.Props.TryGetValue(args[3], out var was)) return $"meshrest: prop `{args[3]}` wasn't drawn ({PropText()})";
                var want = new Vector3(Float(args[5]), Float(args[6]), Float(args[7]));
                var tolerance = args.Length > 8 ? Float(args[8]) : 1e-3f;
                var moved = _propPreview.Position(shown, 0) - was;
                return Vector3.Distance(moved, want) <= tolerance ? null : $"meshrest: prop {args[3]} moved {Vec(moved)}, expected {Vec(want)}";
            }
        }
        return RestUsage;
    }

    private static string? RunPropsVerb(string[] args)
    {
        if (RestEditor("meshprops", out var error) is not { } editor) return error;
        if (args.Length < 2) return PropsUsage;
        var source = editor._document.Source;
        switch (args[1].ToLowerInvariant())
        {
            case "list":
                Log.Info("meshprops: " + editor.RestText() + "; " + editor.PropText());
                return null;
            case "select" when args.Length > 2:
            {
                if (args[2] is "none" or "-")
                {
                    if (editor.IsRestEdit) editor.SelectRest(MeshRestKind.None, null);
                    else editor.ClearPicked();
                    return null;
                }
                if (!source.PropBindings.Exists(b => b.Name == args[2])) return $"meshprops: no prop `{args[2]}`";
                editor.PickProp(args[2]);
                return null;
            }
            case "open" when args.Length > 2:
                if (!editor.OpenPropNested(args[2])) return $"meshprops: open: no prop or document `{args[2]}`";
                EditorAutomation.Insert("frames 4");
                return null;
            case "add" when args.Length > 3:
            {
                var file = ResolvePropFile(source, args[3]);
                if (!File.Exists(file)) return $"meshprops: no file `{args[3]}` ({file})";
                var (bone, socket) = BindArgs(args, 4);
                var name = args[2] is "-" or "_" ? null : args[2];
                editor.AddPropFromEditor(file, name, bone, socket);
                return null;
            }
            case "remove" when args.Length > 2:
                editor.RemovePropFromEditor(args[2]);
                return null;
            case "bind" when args.Length > 3:
            {
                var (bone, socket) = BindArgs(args, 3);
                editor.BindPropFromEditor(args[2], bone, socket);
                return null;
            }
            case "offset" when args.Length > 5:
            {
                var prop = source.Props.Find(p => p.Name == args[2]);
                var position = new Vector3(Float(args[3]), Float(args[4]), Float(args[5]));
                var rotation = args.Length > 8 ? new Vector3(Float(args[6]), Float(args[7]), Float(args[8])) : prop?.Rotation ?? default;
                editor.TryRig(s => MeshRestEdit.SetPropOffset(s, args[2], position, rotation), $"prop {args[2]} offset set");
                return null;
            }
            case "scale" when args.Length > 3:
            {
                if (!float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)) return $"meshprops: scale needs a number, not `{args[3]}`";
                editor.TryRig(s => MeshRestEdit.SetPropScale(s, args[2], scale), $"prop {args[2]} scale set");
                return null;
            }
            case "clip" when args.Length > 3:
                editor.SetPropClipFromEditor(args[2], args[3] is "none" or "-" ? null : args[3]);
                return null;
            case "cliptime" when args.Length > 2:
            {
                if (args[2] is "off" or "none") editor._pose.HoldPropTime(null);
                else if (float.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) editor._pose.HoldPropTime(seconds);
                else return $"meshprops: cliptime needs seconds or off, not `{args[2]}`";
                Log.Info(string.Create(CultureInfo.InvariantCulture, $"meshprops: props' clock {(editor._pose.PropTimeHeld is { } held ? $"held at {held:0.###} s" : "running")}"));
                return null;
            }
            case "browse":
                editor.OpenPropAdd(UI.GetElementWorldRect(WidgetIds.PropAdd));
                return null;
            case "hover" when args.Length > 2 && args[2] == "add":
            {
                var rect = UI.GetElementWorldRect(WidgetIds.PropAdd);
                if (rect.Width <= 0) return "meshprops: the PROPS + isn't drawn (folded, or the outliner hidden?)";
                EditorAutomation.MoveToUI(rect.Center);
                return null;
            }
            case "expect" when args.Length > 3:
                return editor.ExpectProps(args);
        }
        return PropsUsage;
    }

    // A path as a verb gives it: absolute, else beside the holder, else in the project.
    private static string ResolvePropFile(MeshFile source, string path)
    {
        if (Path.IsPathRooted(path)) return path;
        var beside = source.File.Length > 0 ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(source.File)) ?? "", path)) : path;
        return File.Exists(beside) ? beside : Path.GetFullPath(Path.Combine(Project.Path, path));
    }

    private static (string? Bone, string? Socket) BindArgs(string[] args, int at)
    {
        string? bone = null, socket = null;
        for (var i = at; i < args.Length; i++)
        {
            if (args[i].StartsWith("bone=", StringComparison.OrdinalIgnoreCase)) bone = args[i][5..];
            else if (args[i].StartsWith("socket=", StringComparison.OrdinalIgnoreCase)) socket = args[i][7..];
        }
        return (bone, socket);
    }

    private string? ExpectProps(string[] args)
    {
        var source = _document.Source;
        switch (args[2].ToLowerInvariant())
        {
            case "count":
                return source.Props.Count == Int(args[3]) ? null : $"meshprops: expected {args[3]} props, the mesh has {source.Props.Count} ({RestText()})";
            case "none":
                return source.PropBindings.Exists(b => b.Name == args[3]) ? $"meshprops: prop `{args[3]}` is there" : null;
            case "own":
                return source.Props.Exists(p => p.Name == args[3]) ? null
                    : $"meshprops: prop `{args[3]}` isn't this file's own ({RestText()})";
            case "inherited":
                return source.IsInheritedProp(args[3]) ? null
                    : $"meshprops: prop `{args[3]}` isn't inherited from a parent ({RestText()})";
            case "joint" when args.Length > 6 && args[4] == "above":
            {
                var rig = _pose.Rig;
                if (rig == null) return "meshprops: no rig";
                _pose.Evaluate();
                var a = rig.FindJoint(args[3]);
                var b = rig.FindJoint(args[5]);
                if (a < 0 || b < 0) return $"meshprops: no joint `{(a < 0 ? args[3] : args[5])}`";
                var dy = _pose.Head(a).Y - _pose.Head(b).Y;
                var want = Float(args[6]);
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-3f;
                Log.Info(string.Create(CultureInfo.InvariantCulture, $"meshprops: {args[3]} is {dy:0.#####} m above {args[5]} ({(_pose.Posed ? "posed" : "rest")}, props' clock {_pose.PropTime:0.###} s, prop clips applied {_pose.PropClipsApplied})"));
                return MathF.Abs(dy - want) <= tolerance ? null
                    : string.Create(CultureInfo.InvariantCulture, $"meshprops: {args[3]} is {dy:0.#####} m above {args[5]}, expected {want:0.#####} (tol {tolerance})");
            }
            case "prop" when args.Length > 5 && args[4] == "bound":
            {
                // `clip c|none` and `scale s` last: checked apart, the offset's numbers before them.
                string? wantClip = null;
                var clipAt = Array.FindIndex(args, 6, a => a.Equals("clip", StringComparison.OrdinalIgnoreCase));
                if (clipAt > 0)
                {
                    if (clipAt + 1 >= args.Length) return PropsUsage;
                    wantClip = args[clipAt + 1];
                    args = [.. args[..clipAt], .. args[(clipAt + 2)..]];
                }
                float? wantScale = null;
                var scaleAt = Array.FindIndex(args, 6, a => a.Equals("scale", StringComparison.OrdinalIgnoreCase));
                if (scaleAt > 0)
                {
                    if (scaleAt + 1 >= args.Length) return PropsUsage;
                    wantScale = Float(args[scaleAt + 1]);
                    args = args[..scaleAt];
                }
                var prop = source.Props.Find(p => p.Name == args[3]);
                if (prop == null) return $"meshprops: no prop `{args[3]}` ({RestText()})";
                var bind = prop.Socket ?? prop.Bone;
                if (bind != args[5]) return $"meshprops: prop {args[3]} is on {bind}, expected {args[5]}";
                if (args.Length > 9 && args[6] == "offset")
                {
                    var position = new Vector3(Float(args[7]), Float(args[8]), Float(args[9]));
                    var turned = args.Length > 12;
                    var rotation = turned ? new Vector3(Float(args[10]), Float(args[11]), Float(args[12])) : prop.Rotation;
                    var tolerance = args.Length > 13 ? Float(args[13]) : !turned && args.Length > 10 ? Float(args[10]) : 1e-4f;
                    if (Vector3.Distance(position, prop.Position) > tolerance || Vector3.Distance(rotation, prop.Rotation) > Math.Max(tolerance, 1e-3f))
                        return $"meshprops: prop {args[3]}'s offset is {Vec(prop.Position)} {Vec(prop.Rotation)}, expected {Vec(position)} {Vec(rotation)}";
                }
                if (wantScale is { } want && !(MathF.Abs(want - prop.Scale) <= 1e-4f))
                    return string.Create(CultureInfo.InvariantCulture, $"meshprops: prop {args[3]}'s scale is {prop.Scale:0.####}, expected {want:0.####}");
                if (wantClip != null && (prop.Clip ?? "none") != wantClip)
                    return $"meshprops: prop {args[3]}'s clip is {prop.Clip ?? "none"}, expected {wantClip}";
                return null;
            }
        }
        return PropsUsage;
    }
}
