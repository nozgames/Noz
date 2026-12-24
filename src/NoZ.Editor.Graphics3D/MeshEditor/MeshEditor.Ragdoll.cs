//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ragdoll mode in the native mesh editor (a rigged `.mesh`): the ragdoll block's bodies and
//  joints (docs/MeshFormat.md "Ragdoll"), edited in place; the impact test (Space) holds it
//  in a pose until it's shot, then runs it as a game's kill (MeshEditor.RagdollPlay.cs).
//  The overlay draws from one matrix per bone: the rest pose, or the test's while it runs.
//
//    mode        7 (View3DAction.RagdollMode; the toolbar's button after Animate) enters it on a
//                rigged mesh whose rig builds; 1 to 6 and the View key (~) leave it as they leave
//                the other modes, and View remembers it with the selected body. It shows the rest
//                pose (a clip shown gives way), no edit cage; entering it shows the bones (the
//                bone button / skeleton eye can hide them again; the bodies always show).
//    shows       every body as its tapered capsule (MeshRagdollOverlay: translucent, depth-aware,
//                what the skin hides fainter), the selected one orange; the selected body's joint
//                limits (a ball's swing cone and twist arc, a hinge's axis and min..max arc) and
//                its drag handles in front of everything.
//    select      one body at a time: a click on a handle drags it; else on a bone (within 6 px of
//                its drawn segment, while they show) selects that bone; else on a capsule selects
//                its body; else
//                nothing. The inspector's bone list (weight paint's, with its search) picks a bone
//                too, the bones with a body marked "(body)". A bone without a body can be selected
//                (Shift+A adds one there).
//    edit        Shift+A adds a body on the selected bone, fitted to its skin with the joint its
//                name suggests (RagdollAuto.FitOne); X / Delete deletes the selected body. Handles:
//                start radius, end radius, length (the tip), the cone's edge (swing), the arc's two
//                ends (min, max); a drag previews and its release is the edit. S scales the radius
//                (both ends) through the shared transform (typed values, Escape / right click
//                cancel). The inspector: radius, end radius, length, offset, mass, joint type
//                (none / ball / hinge), axis, swing, twist min / max or hinge min / max; Total
//                rescales every mass in proportion; Auto-generate replaces the ragdoll with
//                RagdollAuto's; Copy from opens the asset browser on the other rigged meshes and
//                copies their ragdoll by bone name (the bodies whose bone isn't found logged).
//    symmetry    on by default (the inspector's Symmetry, for the editor session): an edit on a
//                bone with a side (Left / Right, .L / .R, _l / _r; RagdollSymmetry) is made
//                mirrored on its partner too (RagdollEdit.Edit: only the fields changed, mirrored
//                across X = 0); add and delete act on both. Bones with a side and no partner are
//                listed in the inspector.
//    variant     a mesh variant (MeshFile.Variant.cs) edits its parent's bodies as overrides:
//                editing an inherited body makes it the variant's own (drawn and listed green,
//                "(override)"), Revert to parent (the inspector's button, `meshragdoll revert`)
//                takes the override away. Bodies can't be added or deleted there, and
//                Auto-generate and Copy from are the parent's to do.
//    undo        every change is one undo step (a drag or a scale on release), exact: the ragdoll
//                is immutable, kept in the document's Source (MeshDocument.SetRagdoll).
//                Ctrl+S writes the ragdoll block's lines only when nothing else changed; the rest
//                of the file stays byte for byte.
//
//  Script verb (agents, tests; the same handlers the keys, clicks and fields run):
//    meshragdoll mode [on|off] | select <bone>|none | add [bone] | delete [bone] | revert [bone] | mirror on|off |
//        set radius|end|length|mass|swing|min|max <v>|none | set offset|axis <x> <y> <z>|none |
//        set joint none|ball|hinge | total <kg> | auto | copy <mesh> | scale <f> |
//        press <handle>|<bone> (the mouse onto it, left button down: then moveby / up) | click <bone> |
//        info | unpaired | write <file> (the ragdoll block as a save writes it) | remember |
//        arm | hit | hitbone | blastat | preset | strength | replay | slowmo | step | reset | off | keep
//        (MeshEditor.RagdollPlay.cs)
//    meshragdoll expect mode on|off | selected <bone>|none | count <n> | body <bone> [<field> <v..> [tol]] |
//        nobody <bone> | override <bone> | inherited <bone> | total <kg> [tol] | same (as remembered) | text <file> |
//        modified|unmodified | handle <name>|none | off|armed|stacking|released|falling|asleep | hits|blasts|shots|wakes <n> |
//        above|below <bone> <y> | moved <m> | kept [tol] |
//        equal <bone> <bone> radius|end|length|mass|swing|joint
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const float RagdollHandlePickPixels = 9f;
    private static readonly Color RagdollMarkColor = new(0.45f, 0.78f, 1f, 1f);

    private sealed class RagdollDrag
    {
        public required RagdollHandle Handle;
        public required MeshRagdoll Start;
        public required MeshRagdollBody Body;
        public required RagdollGizmo Gizmo;
        public float Last;                       // the arc's last angle (unwrapping)
    }

    private sealed class RagdollXform
    {
        public required MeshRagdoll Start;
        public required MeshRagdollBody Body;
    }

    // Symmetry (for the editor session, as the bones toggle).
    private static bool _ragdollSymmetry = true;

    private readonly MeshRagdollOverlay _ragdollOverlay = new();
    private bool _ragdolling;
    private string? _ragdollBone;
    private MeshRagdoll? _ragdollPreview;
    private RagdollDrag? _ragdollDrag;
    private RagdollXform? _ragdollXform;
    private RagdollHandle _ragdollHover;
    private RagdollGizmo? _ragdollGizmo;
    private string _lastRagdoll = "none";
    private (List<MeshBone>? Bones, List<string> Names) _unpaired = (null, []);
    private bool _copyOpenPending;
    private Rect _copyAnchor;
    private string[] _copyItems = [];
    // `meshragdoll remember`.
    private string? _rememberedRagdoll;

    internal bool IsRagdolling => _ragdolling;

    private Command[] RagdollCommands() =>
    [
        new("Ragdoll Mode", () => EnterRagdoll(), View3DControls.Shortcuts(View3DAction.RagdollMode)),
    ];

    private View3DToolbarItem[] RagdollModeItems() => _document.Source.IsRigged
        ?
        [
            new(WidgetIds.RagdollMode, EditorAssets.Sprites.IconConstraint, "Ragdoll")
            {
                OnPress = () => EnterRagdoll(),
                IsSelected = () => CurrentMode == MeshEditorMode.Ragdoll,
                Tooltip = "Ragdoll mode (7): the bodies and joints a ragdoll falls with",
                Group = "selectmode",
            },
        ]
        : [];

    // ---- the mode ----

    // The body edited in its kit: Ragdoll is the kit's (MeshEditor.KitBody.cs).
    private bool EnterRagdoll() => LeaveBodyFor(MeshEditorMode.Ragdoll) || (IsViewing ? LeaveView(MeshEditorMode.Ragdoll) : SetRagdolling(true));

    private bool SetRagdolling(bool ragdolling)
    {
        if (_ragdolling == ragdolling) return true;
        if (ragdolling)
        {
            if (!IsRigged || _document.Rig == null)
            {
                Log.Info(IsRigged ? $"ragdoll: the rig can't be built ({_document.RigError ?? "no bones"})" : "ragdoll: the mesh has no rig");
                return false;
            }
            SetPainting(false);
            SetWeighting(false);
            SetAnimating(false);
            if (View.IsTransforming) View.Transform.Cancel();
            View.CancelModal();
            MeshEntityPanel.StopDrag();
            CancelPicks();
            _pressButton = InputCode.None;
            _boxing = false;
            // The bodies are made on the rest pose: the mode shows rest (MeshEditorModes.ShowsPose),
            // the clip shown kept.
            _ragdolling = true;
            ShowBonesOnEntry(MeshEditorMode.Ragdoll);
            HoldPose();
            return true;
        }
        if (View.IsTransforming) View.Transform.Cancel();
        EndRagdollEdits();
        AssetBrowser.Close();
        _ragdolling = false;
        HoldPose();
        return true;
    }

    // A drag, a scale or a preview running gives way (nothing it did stays).
    private void EndRagdollEdits()
    {
        StopRagdollPlay();
        _ragdollDrag = null;
        _ragdollXform = null;
        _ragdollPreview = null;
    }

    // What the view shows: the running drag's or scale's preview, else the document's.
    private MeshRagdoll? ShownRagdoll => _ragdollPreview ?? _document.Source.Ragdoll;

    private MeshRagdollBody? SelectedBody => _ragdollBone != null ? _document.Source.Ragdoll?.FindBody(_ragdollBone) : null;

    private bool SelectRagdollBone(string? name)
    {
        if (name == null)
        {
            _ragdollBone = null;
            return true;
        }
        var resolved = ResolveBone(name);
        if (resolved == null)
        {
            Log.Info($"ragdoll: no bone `{name}`");
            return false;
        }
        _ragdollBone = resolved;
        return true;
    }

    // ---- input ----

    private void UpdateRagdollInput()
    {
        var mouse = View.MouseViewPixels;
        if (_ragdollDrag is { } drag)
        {
            if (View3DControls.WasKeyPressed(View3DAction.PoseRest) || Input.WasButtonPressed(InputCode.MouseRight))
            {
                _ragdollDrag = null;
                _ragdollPreview = null;
                _lastRagdoll = "drag cancelled";
                return;
            }
            DragRagdoll(drag, mouse);
            if (!Input.IsButtonDownRaw(InputCode.MouseLeft)) EndRagdollDrag(commit: true);
            return;
        }
        if (UpdateRagdollPlayInput(mouse)) return;
        _ragdollHover = View.IsOverScene && !View.IsDragging ? HandleAt(mouse) : RagdollHandle.None;
        if (View3DControls.WasKeyPressed(View3DAction.AddObject)) AddRagdollBody(_ragdollBone);
        else if (View3DControls.WasKeyPressed(View3DAction.Delete)) DeleteRagdollBody(_ragdollBone);
        if (!View.IsOverScene || View.IsDragging || !View3DControls.WasPressed(View3DAction.Select, out _)) return;
        if (_ragdollHover != RagdollHandle.None && BeginRagdollDrag(_ragdollHover)) return;
        RagdollClick(mouse);
    }

    // A click (no handle under it): a bone (when they show), else a capsule, else nothing.
    private void RagdollClick(Vector2 pixel)
    {
        var joint = PickBone(pixel);
        if (joint >= 0 && _document.Rig is { } rig)
        {
            SelectRagdollBone(rig.BoneNames[joint]);
            return;
        }
        SelectRagdollBone(PickCapsule(pixel));
    }

    // The body whose capsule the pixel's ray meets first (null: none).
    private string? PickCapsule(Vector2 pixel)
    {
        if (_document.Rig is not { } rig || ShownRagdoll is not { } ragdoll) return null;
        var (origin, direction) = View.TransformView.Ray(pixel);
        string? best = null;
        var bestDistance = float.MaxValue;
        foreach (var body in ragdoll.Bodies)
        {
            if (RagdollCapsule.Of(body, rig, rig.RestModel) is not { } capsule) continue;
            if (capsule.Hit(origin, direction) is { } d && d < bestDistance)
            {
                bestDistance = d;
                best = body.Bone;
            }
        }
        return best;
    }

    // The selected body's handle within reach of the pixel (the nearest).
    private RagdollHandle HandleAt(Vector2 pixel)
    {
        if (_ragdollGizmo is not { } gizmo) return RagdollHandle.None;
        var view = View.TransformView;
        var best = RagdollHandle.None;
        var bestDistance = RagdollHandlePickPixels;
        foreach (var (handle, at) in gizmo.Handles)
        {
            if (!view.Project(at, out var p)) continue;
            var d = Vector2.Distance(p, pixel);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = handle;
            }
        }
        return best;
    }

    // ---- the selected body's frame (gizmo) ----

    private RagdollGizmo? BuildGizmo(MeshRagdoll? ragdoll)
    {
        if (_ragdollBone == null || ragdoll?.FindBody(_ragdollBone) is not { } body || _document.Rig is not { } rig) return null;
        if (RagdollCapsule.Of(body, rig, rig.RestModel) is not { } capsule) return null;
        var hasParent = false;
        for (var p = rig.Parents[capsule.Joint]; p >= 0 && !hasParent; p = rig.Parents[p])
            hasParent = ragdoll.FindBody(rig.BoneNames[p]) != null;
        return RagdollGizmo.Build(body, capsule, rig.RestModel[capsule.Joint], hasParent, View.TransformView);
    }

    // ---- handle drags ----

    private bool BeginRagdollDrag(RagdollHandle handle)
    {
        if (_document.Source.Ragdoll is not { } ragdoll || SelectedBody is not { } body || BuildGizmo(ragdoll) is not { } gizmo) return false;
        if (!gizmo.Handles.ContainsKey(handle)) return false;
        StopRagdollPlay();
        _ragdollDrag = new RagdollDrag
        {
            Handle = handle, Start = ragdoll, Body = body, Gizmo = gizmo,
            Last = handle == RagdollHandle.Min ? gizmo.Min : gizmo.Max,
        };
        _ragdollPreview = null;
        return true;
    }

    private void DragRagdoll(RagdollDrag drag, Vector2 pixel)
    {
        if (_document.Rig is not { } rig) return;
        var (edited, field) = DraggedBody(drag, pixel, rig);
        _ragdollPreview = RagdollEdit.Edit(drag.Start, edited, field, _document.Source, rig, _ragdollSymmetry, out _);
    }

    private void EndRagdollDrag(bool commit)
    {
        if (_ragdollDrag is not { } drag) return;
        var preview = _ragdollPreview;
        _ragdollDrag = null;
        _ragdollPreview = null;
        if (!commit || preview == null) return;
        var body = preview.FindBody(drag.Body.Bone);
        ApplyRagdoll(preview, $"dragged {drag.Body.Bone}'s {HandleName(drag.Handle)}{(body != null ? $" to {HandleValue(drag.Handle, body)}" : "")}", record: true);
    }

    // The body as the handle at `pixel` makes it, and the field it set.
    private (MeshRagdollBody Body, RagdollField Field) DraggedBody(RagdollDrag drag, Vector2 pixel, Rig rig)
    {
        var view = View.TransformView;
        var g = drag.Gizmo;
        var c = g.Capsule;
        var b = drag.Body.Clone();
        switch (drag.Handle)
        {
            case RagdollHandle.StartRadius:
            {
                var r = AxisDistance(view.AtDepth(pixel, g.Handles[RagdollHandle.StartRadius]), c.Start, c.Y);
                b.EndRadius ??= drag.Body.Radius;
                b.Radius = MathF.Max(0.002f, RagdollEdit.RoundLength(r));
                if (b.EndRadius == b.Radius) b.EndRadius = null;
                return (b, RagdollField.Radius | RagdollField.EndRadius);
            }
            case RagdollHandle.EndRadius:
            {
                var r = MathF.Max(0.002f, RagdollEdit.RoundLength(AxisDistance(view.AtDepth(pixel, g.Handles[RagdollHandle.EndRadius]), c.End, c.Y)));
                b.EndRadius = r == b.Radius ? null : r;
                return (b, RagdollField.EndRadius);
            }
            case RagdollHandle.Length:
            {
                var p = view.AtDepth(pixel, g.Handles[RagdollHandle.Length]);
                var length = MathF.Max(0f, RagdollEdit.RoundLength(Vector3.Dot(p - c.Start, c.Y) - c.EndRadius));
                b.Length = MathF.Abs(length - rig.Lengths[c.Joint]) < 0.00005f ? null : length;
                return (b, RagdollField.Length);
            }
            case RagdollHandle.Swing:
            {
                var d = view.AtDepth(pixel, g.Handles[RagdollHandle.Swing]) - g.Pivot;
                var swing = d.LengthSquared() > 1e-12f ? MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(d), g.ConeAxis), -1f, 1f)) * 180f / MathF.PI : 0f;
                b.Swing = RagdollEdit.RoundAngle(Math.Clamp(swing, 0f, 180f));
                return (b, RagdollField.Swing);
            }
            case RagdollHandle.Min or RagdollHandle.Max:
            {
                var (origin, direction) = view.Ray(pixel);
                var denom = Vector3.Dot(direction, g.ArcNormal);
                var hit = MathF.Abs(denom) > 0.05f
                    ? origin + direction * (Vector3.Dot(g.ArcCenter - origin, g.ArcNormal) / denom)
                    : view.AtDepth(pixel, g.Handles[drag.Handle]);
                var v = hit - g.ArcCenter;
                var angle = MathF.Atan2(Vector3.Dot(v, Vector3.Cross(g.ArcNormal, g.ArcZero)), Vector3.Dot(v, g.ArcZero)) * 180f / MathF.PI;
                // Unwrapped toward the last angle (no jump across +-180), then kept in -180..180.
                angle += 360f * MathF.Round((drag.Last - angle) / 360f);
                angle = Math.Clamp(angle, -180f, 180f);
                drag.Last = angle;
                if (drag.Handle == RagdollHandle.Min)
                {
                    b.Min = RagdollEdit.RoundAngle(MathF.Min(angle, b.Max ?? 180f));
                    return (b, RagdollField.Min);
                }
                b.Max = RagdollEdit.RoundAngle(MathF.Max(angle, b.Min ?? -180f));
                return (b, RagdollField.Max);
            }
        }
        return (b, RagdollField.None);
    }

    private static float AxisDistance(Vector3 p, Vector3 origin, Vector3 axis)
    {
        var d = p - origin;
        return (d - axis * Vector3.Dot(d, axis)).Length();
    }

    private static string HandleName(RagdollHandle handle) => handle switch
    {
        RagdollHandle.StartRadius => "radius",
        RagdollHandle.EndRadius => "end radius",
        RagdollHandle.Length => "length",
        RagdollHandle.Swing => "swing",
        RagdollHandle.Min => "min",
        RagdollHandle.Max => "max",
        _ => "none",
    };

    private static bool TryParseHandle(string text, out RagdollHandle handle)
    {
        handle = text.ToLowerInvariant() switch
        {
            "radius" or "start" => RagdollHandle.StartRadius,
            "end" or "endradius" => RagdollHandle.EndRadius,
            "length" or "tip" => RagdollHandle.Length,
            "swing" or "cone" => RagdollHandle.Swing,
            "min" => RagdollHandle.Min,
            "max" => RagdollHandle.Max,
            _ => RagdollHandle.None,
        };
        return handle != RagdollHandle.None;
    }

    private static string HandleValue(RagdollHandle handle, MeshRagdollBody b) => handle switch
    {
        RagdollHandle.StartRadius => Number(b.Radius),
        RagdollHandle.EndRadius => Number(b.EndRadius ?? b.Radius),
        RagdollHandle.Length => b.Length is { } l ? Number(l) : "the bone's",
        RagdollHandle.Swing => b.Swing is { } s ? Number(s) : "180",
        RagdollHandle.Min => b.Min is { } min ? Number(min) : "-180",
        RagdollHandle.Max => b.Max is { } max ? Number(max) : "180",
        _ => "",
    };

    // ---- S: the radius through the shared transform ----

    private bool CanRagdollTransform(View3DTransformMode mode) => mode == View3DTransformMode.Resize && SelectedBody != null && _ragdollDrag == null;

    private void CollectRagdollPoints(List<Vector3> points)
    {
        _ragdollXform = null;
        StopRagdollPlay();
        if (_document.Source.Ragdoll is not { } ragdoll || SelectedBody is not { } body || _document.Rig is not { } rig) return;
        if (RagdollCapsule.Of(body, rig, rig.RestModel) is not { } capsule) return;
        _ragdollXform = new RagdollXform { Start = ragdoll, Body = body };
        points.Add((capsule.Start + capsule.End) * 0.5f);
    }

    // The scale's factor: its component farthest from 1 (an axis lock scales one axis).
    private static float ScaleFactor(in View3DTransformDelta delta)
    {
        var s = delta.Scale;
        var f = s.X;
        if (MathF.Abs(s.Y - 1f) > MathF.Abs(f - 1f)) f = s.Y;
        if (MathF.Abs(s.Z - 1f) > MathF.Abs(f - 1f)) f = s.Z;
        return MathF.Abs(f);
    }

    private MeshRagdoll? ScaledRagdoll(RagdollXform x, in View3DTransformDelta delta)
    {
        if (_document.Rig is not { } rig) return null;
        var f = ScaleFactor(delta);
        var b = x.Body.Clone();
        b.Radius = MathF.Max(0.002f, RagdollEdit.RoundLength(x.Body.Radius * f));
        var fields = RagdollField.Radius;
        if (x.Body.EndRadius is { } end)
        {
            b.EndRadius = MathF.Max(0.002f, RagdollEdit.RoundLength(end * f));
            fields |= RagdollField.EndRadius;
        }
        return RagdollEdit.Edit(x.Start, b, fields, _document.Source, rig, _ragdollSymmetry, out _);
    }

    private void PreviewRagdollTransform(in View3DTransformDelta delta)
    {
        if (_ragdollXform is { } x) _ragdollPreview = ScaledRagdoll(x, delta);
    }

    private void CommitRagdollTransform(in View3DTransformDelta delta)
    {
        if (_ragdollXform is not { } x) return;
        var next = ScaledRagdoll(x, delta);
        _ragdollXform = null;
        _ragdollPreview = null;
        if (next != null) ApplyRagdoll(next, string.Create(CultureInfo.InvariantCulture, $"scaled {x.Body.Bone}'s radius by {ScaleFactor(delta):0.###}"), record: true);
    }

    private void CancelRagdollTransform()
    {
        _ragdollXform = null;
        _ragdollPreview = null;
    }

    // ---- edits (each one undo step) ----

    // The document's ragdoll becomes `next` (no bodies: none). record: the undo step is made here
    // (an inspector field made it as its change began). False when nothing changed.
    private bool ApplyRagdoll(MeshRagdoll? next, string what, bool record)
    {
        if (next is { Bodies.Count: 0 }) next = null;
        if (MeshRagdoll.Same(next, _document.Source.Ragdoll)) return false;
        StopRagdollPlay();
        if (record) Undo.Record(_document);
        _document.SetRagdoll(next);
        _lastRagdoll = what;
        return true;
    }

    // One body changed (its `fields`), mirrored on the partner with symmetry on.
    private bool EditRagdollBody(MeshRagdollBody edited, RagdollField fields, string what, bool record)
    {
        if (_document.Rig is not { } rig) return false;
        var ragdoll = _document.Source.Ragdoll ?? new MeshRagdoll();
        var next = RagdollEdit.Edit(ragdoll, edited, fields, _document.Source, rig, _ragdollSymmetry, out var partner);
        return ApplyRagdoll(next, what + (partner != null ? $" (and {partner}, mirrored)" : ""), record);
    }

    private bool AddRagdollBody(string? bone)
    {
        if (RefuseVariantBodies("add a body")) return false;
        if (_document.Rig is not { } rig) return false;
        if (bone == null)
        {
            Log.Info("ragdoll: select a bone first (click one, or pick it in the list)");
            return false;
        }
        var joint = rig.FindJoint(bone);
        if (joint < 0) return false;
        var ragdoll = _document.Source.Ragdoll ?? new MeshRagdoll();
        if (ragdoll.FindBody(bone) != null)
        {
            Log.Info($"ragdoll: {bone} has a body already");
            return false;
        }
        var body = RagdollAuto.FitOne(_document.Source, rig, joint, ragdoll);
        var next = ragdoll.WithBody(body);
        string? partner = null;
        if (_ragdollSymmetry && RagdollSymmetry.Partner(bone, _document.Source) is { } other && next.FindBody(other) == null)
        {
            partner = other;
            next = next.WithBody(RagdollEdit.Mirror(body, rig, other));
        }
        _ragdollBone = bone;
        return ApplyRagdoll(next, string.Create(CultureInfo.InvariantCulture,
            $"added a body on {bone}: radius {Number(body.Radius)}{(body.EndRadius is { } e ? " " + Number(e) : "")}, mass {Number(body.Mass)}, {JointName(body.Joint)}{(partner != null ? $" (and {partner}, mirrored)" : "")}"), record: true);
    }

    private bool DeleteRagdollBody(string? bone)
    {
        if (RefuseVariantBodies("delete a body")) return false;
        if (bone == null || _document.Source.Ragdoll is not { } ragdoll || ragdoll.FindBody(bone) == null)
        {
            Log.Info("ragdoll: no body selected");
            return false;
        }
        var next = RagdollEdit.Delete(ragdoll, bone, _document.Source, _ragdollSymmetry, out var partner);
        return ApplyRagdoll(next, $"deleted {bone}'s body{(partner != null ? $" (and {partner}'s)" : "")}", record: true);
    }

    private bool SetRagdollTotal(float total, bool record)
    {
        if (_document.Source.Ragdoll is not { } ragdoll || !(total > 0)) return false;
        return ApplyRagdoll(RagdollEdit.WithTotalMass(ragdoll, total), string.Create(CultureInfo.InvariantCulture, $"total mass {Number(total)} kg"), record);
    }

    private bool AutoRagdoll()
    {
        if (RefuseVariantBodies("auto-generate")) return false;
        if (_document.Rig is not { } rig) return false;
        var result = RagdollAuto.Generate(_document.Source, rig);
        foreach (var note in result.Notes) Log.Info("ragdoll auto: " + note);
        if (result.Ragdoll.Bodies.Count == 0)
        {
            Log.Info("ragdoll auto: no bodies found");
            return false;
        }
        if (_ragdollBone != null && result.Ragdoll.FindBody(_ragdollBone) == null) _ragdollBone = null;
        return ApplyRagdoll(result.Ragdoll, string.Create(CultureInfo.InvariantCulture,
            $"auto-generated {result.Ragdoll.Bodies.Count} bodies, {Number(result.TotalMass)} kg"), record: true);
    }

    // Another rigged mesh's ragdoll by bone name (a document name or a .mesh path).
    private bool CopyRagdollFrom(string name)
    {
        if (RefuseVariantBodies("copy a ragdoll")) return false;
        string? path = null;
        foreach (var document in Project.Documents)
            if (document is MeshDocument && document != Document && (document.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || document.Path == name))
                path = document.Path;
        path ??= File.Exists(name) ? name : null;
        if (path == null)
        {
            Log.Info($"ragdoll copy: no mesh `{name}`");
            return false;
        }
        MeshFile source;
        try
        {
            source = MeshFile.Parse(Utf8Text(path), path);
        }
        catch (Exception e) when (e is KdlException or IOException or FormatException)
        {
            Log.Info($"ragdoll copy: {Path.GetFileName(path)} doesn't read: {e.Message}");
            return false;
        }
        if (source.Ragdoll is not { Bodies.Count: > 0 } other)
        {
            Log.Info($"ragdoll copy: {Path.GetFileName(path)} has no ragdoll");
            return false;
        }
        var next = RagdollEdit.CopyByName(other, _document.Source, out var missing);
        foreach (var bone in missing) Log.Info($"ragdoll copy: no bone for {bone}'s body (skipped)");
        if (next.Bodies.Count == 0)
        {
            Log.Info("ragdoll copy: no body's bone is on this mesh");
            return false;
        }
        return ApplyRagdoll(next, $"copied {next.Bodies.Count} bodies from {Path.GetFileNameWithoutExtension(path)}" +
            (missing.Count > 0 ? $" ({missing.Count} without a bone: {string.Join(", ", missing)})" : ""), record: true);
    }

    private static string Utf8Text(string path) => Encoding.UTF8.GetString(MeshDocument.StripBom(File.ReadAllBytes(path)));

    // A variant's bodies are its parent's: only their values can be overridden here.
    private bool RefuseVariantBodies(string what)
    {
        if (!_document.Source.IsResolvedVariant) return false;
        Log.Info($"ragdoll: a variant can't {what}: its bodies are its parent's ({_document.Source.Parent}); edit a body to override it, or open the parent");
        _lastRagdoll = $"refused: {what} (variant)";
        return true;
    }

    // A variant's override on the bone taken away: the parent's body again (one undo step).
    private bool RevertRagdollBody(string? bone)
    {
        if (!_document.Source.IsResolvedVariant)
        {
            Log.Info("ragdoll: revert: not a variant");
            return false;
        }
        if (bone == null || !_document.Source.IsOverridden(bone))
        {
            Log.Info($"ragdoll: revert: {bone ?? "no bone"} has no override");
            return false;
        }
        EndRagdollEdits();
        Undo.Record(_document);
        _document.RevertRagdollBody(bone);
        _lastRagdoll = $"reverted {bone} to the parent's body";
        return true;
    }

    private List<string> UnpairedBones()
    {
        if (!ReferenceEquals(_unpaired.Bones, _document.Source.Bones))
            _unpaired = (_document.Source.Bones, RagdollSymmetry.Unpaired(_document.Source));
        return _unpaired.Names;
    }

    // The joint type changed: the defaults its bone's name suggests for that type, else generic.
    private MeshRagdollBody WithJointType(MeshRagdollBody body, MeshJointType type, Rig rig)
    {
        var b = body.Clone();
        var joint = rig.FindJoint(body.Bone);
        var feet = new List<int>();
        for (var j = 0; j < rig.JointCount; j++)
            if (RagdollAuto.PartByName(rig.BoneNames[j]) == RagdollPart.Foot) feet.Add(j);
        var suggested = new MeshRagdollBody { Bone = body.Bone };
        if (joint >= 0) RagdollAuto.DefaultJoint(suggested, RagdollAuto.PartByName(body.Bone), rig, joint, RagdollAuto.Forward(rig, feet));
        b.Joint = type;
        b.Axis = null;
        b.Swing = b.Min = b.Max = null;
        if (type == MeshJointType.None) return b;
        if (suggested.Joint == type)
        {
            b.Axis = suggested.Axis;
            b.Swing = suggested.Swing;
            b.Min = suggested.Min;
            b.Max = suggested.Max;
            return b;
        }
        if (type == MeshJointType.Ball)
        {
            b.Swing = 45f;
            b.Min = -45f;
            b.Max = 45f;
        }
        else
        {
            b.Axis = Vector3.UnitX;
            b.Min = 0f;
            b.Max = 120f;
        }
        return b;
    }

    private static string JointName(MeshJointType type) => type switch
    {
        MeshJointType.Ball => "ball",
        MeshJointType.Hinge => "hinge",
        _ => "no joint",
    };

    // ---- drawing ----

    private void DrawRagdoll()
    {
        _ragdollGizmo = null;
        if (!_ragdolling || IsViewing || _document.Rig is not { } rig) return;
        var ragdoll = ShownRagdoll;
        // The impact test: the bodies where it has them (held or falling; revisions from 1), no
        // handles, its shots' marks.
        var playing = RagdollPlayWorld(out var playWorld, out var playRevision);
        _ragdollOverlay.PrepareBodies(ragdoll, rig, playing ? playWorld : rig.RestModel, playing ? playRevision : 0, _ragdollBone,
            _document.Source.IsResolvedVariant ? _document.Source.RagdollOverrides : null);
        // While a drag runs its frame stays the one it began on (the handle under the mouse).
        _ragdollGizmo = playing ? null : BuildGizmo(ragdoll);
        _ragdollOverlay.PrepareGizmo(_ragdollGizmo, _ragdollDrag?.Handle ?? _ragdollHover);
        _ragdollOverlay.PrepareMarks(_impactMarks);
        _ragdollOverlay.Draw(View);
    }

    // ---- inspector ----

    private void RagdollInspectorUI()
    {
        using (EditorInspector.BeginSection("RAGDOLL"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            if (_document.Rig is not { } rig) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            var ragdoll = _document.Source.Ragdoll;
            var variant = _document.Source.IsResolvedVariant;
            // The bone (the outliner's or the view's pick) and its body first.
            using (EditorInspector.BeginProperty("Bone"))
                UI.Text(_ragdollBone ?? "none (pick one)", _ragdollBone != null ? primary : secondary);
            if (_ragdollBone != null)
            {
                if (SelectedBody is { } body)
                {
                    if (variant) OverrideUI(body.Bone);
                    BodyFieldsUI(body, rig);
                }
                else if (variant)
                    using (EditorInspector.BeginProperty("")) UI.Text("no body on the parent here", secondary);
                else
                    using (EditorInspector.BeginProperty(""))
                        if (UI.Button(WidgetIds.RagdollAdd, "Add body (Shift+A)", EditorStyle.Button.Secondary)) AddRagdollBody(_ragdollBone);
            }
            if (ragdoll == null)
                using (EditorInspector.BeginProperty("Bodies")) UI.Text("none", secondary);
            else
            {
                using (EditorInspector.BeginProperty("Total kg"))
                {
                    var total = ragdoll.TotalMass;
                    var value = EditorInspector.FloatField(WidgetIds.RagdollTotal, total, _document, step: 1f, fineStep: 0.1f, min: 0.01f, format: "0.###");
                    if (value != total) SetRagdollTotal(value, record: false);
                }
                EditorInspector.Tooltip(WidgetIds.RagdollTotal, "Every body's mass scaled so they sum to this");
            }
            using (EditorInspector.BeginProperty("Symmetry"))
                if (UI.Button(WidgetIds.RagdollSymmetry, _ragdollSymmetry ? "On" : "Off", EditorStyle.ViewToolbar.TextButton, _ragdollSymmetry))
                    _ragdollSymmetry = !_ragdollSymmetry;
            EditorInspector.Tooltip(WidgetIds.RagdollSymmetry, "An edit on a Left / Right bone is made mirrored on its partner too");
            if (UnpairedBones() is { Count: > 0 } unpaired)
                using (EditorInspector.BeginProperty("No partner"))
                    UI.Text(string.Join(", ", unpaired.Take(6)) + (unpaired.Count > 6 ? $" (+{unpaired.Count - 6})" : ""), secondary);
            RagdollPlayInspectorUI();
            if (variant)
                VariantNoteUI("Editing a body overrides it");
            else
            {
                using (EditorInspector.BeginProperty(""))
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    if (UI.Button(WidgetIds.RagdollAuto, "Auto-generate", EditorStyle.Button.Secondary)) AutoRagdoll();
                    if (UI.Button(WidgetIds.RagdollCopy, "Copy from...", EditorStyle.Button.Secondary))
                    {
                        _copyOpenPending = true;
                        _copyAnchor = UI.GetElementWorldRect(WidgetIds.RagdollCopy);
                    }
                }
                EditorInspector.Tooltip(WidgetIds.RagdollAuto, "Replace the ragdoll with bodies on the major bones, fitted to the skin");
                EditorInspector.Tooltip(WidgetIds.RagdollCopy, "Copy another rigged mesh's ragdoll by bone name");
            }
        }
    }

    private void BodyFieldsUI(MeshRagdollBody body, Rig rig)
    {
        var joint = rig.FindJoint(body.Bone);
        var boneLength = joint >= 0 ? rig.Lengths[joint] : 0f;
        using (EditorInspector.BeginProperty("Radius"))
            Field(WidgetIds.RagdollRadius, body.Radius, 0.005f, 0.001f, 0.002f, float.MaxValue, "0.####", RagdollField.Radius, (b, v) => b.Radius = RagdollEdit.RoundLength(v));
        using (EditorInspector.BeginProperty("End radius"))
            Field(WidgetIds.RagdollEndRadius, body.EndRadius ?? body.Radius, 0.005f, 0.001f, 0.002f, float.MaxValue, "0.####", RagdollField.EndRadius, (b, v) =>
            {
                var r = RagdollEdit.RoundLength(v);
                b.EndRadius = r == b.Radius ? null : r;
            });
        using (EditorInspector.BeginProperty("Length"))
            Field(WidgetIds.RagdollLength, body.Length ?? boneLength, 0.01f, 0.001f, 0f, float.MaxValue, "0.####", RagdollField.Length, (b, v) =>
            {
                var l = RagdollEdit.RoundLength(v);
                b.Length = MathF.Abs(l - boneLength) < 0.00005f ? null : l;
            });
        using (EditorInspector.BeginProperty("Offset"))
        {
            var value = EditorInspector.Vector3Field(WidgetIds.RagdollOffset, body.Offset, _document, step: 0.01f, fineStep: 0.001f, format: "0.####");
            if (value != body.Offset)
            {
                var b = body.Clone();
                b.Offset = RagdollEdit.RoundLength(value);
                EditRagdollBody(b, RagdollField.Offset, $"{body.Bone}'s offset", record: false);
            }
        }
        using (EditorInspector.BeginProperty("Mass kg"))
            Field(WidgetIds.RagdollMass, body.Mass, 0.1f, 0.01f, 0.001f, float.MaxValue, "0.###", RagdollField.Mass, (b, v) => b.Mass = RagdollEdit.RoundMass(v));
        using (EditorInspector.BeginProperty("Joint"))
        using (UI.BeginRow(EditorStyle.ViewToolbar.Group))
        {
            JointButton(WidgetIds.RagdollJointNone, "None", MeshJointType.None);
            JointButton(WidgetIds.RagdollJointBall, "Ball", MeshJointType.Ball);
            JointButton(WidgetIds.RagdollJointHinge, "Hinge", MeshJointType.Hinge);
        }
        if (body.Joint == MeshJointType.None) return;
        using (EditorInspector.BeginProperty(body.Joint == MeshJointType.Ball ? "Cone axis" : "Axis"))
        {
            var axis = body.Axis ?? Vector3.UnitY;
            var value = EditorInspector.Vector3Field(WidgetIds.RagdollAxis, axis, _document, step: 0.05f, fineStep: 0.01f, format: "0.###");
            if (value != axis && value.LengthSquared() > 1e-8f)
            {
                var b = body.Clone();
                var a = RagdollEdit.RoundAxis(value);
                b.Axis = body.Joint == MeshJointType.Ball && a == Vector3.UnitY ? null : a;
                EditRagdollBody(b, RagdollField.Axis, $"{body.Bone}'s axis", record: false);
            }
        }
        if (body.Joint == MeshJointType.Ball)
            using (EditorInspector.BeginProperty("Swing"))
                Field(WidgetIds.RagdollSwing, body.Swing ?? 180f, 5f, 1f, 0f, 180f, "0.#", RagdollField.Swing, (b, v) => b.Swing = RagdollEdit.RoundAngle(v));
        var ball = body.Joint == MeshJointType.Ball;
        using (EditorInspector.BeginProperty(ball ? "Twist min" : "Min"))
            Field(WidgetIds.RagdollMin, body.Min ?? -180f, 5f, 1f, -180f, body.Max ?? 180f, "0.#", RagdollField.Min, (b, v) => b.Min = RagdollEdit.RoundAngle(v));
        using (EditorInspector.BeginProperty(ball ? "Twist max" : "Max"))
            Field(WidgetIds.RagdollMax, body.Max ?? 180f, 5f, 1f, body.Min ?? -180f, 180f, "0.#", RagdollField.Max, (b, v) => b.Max = RagdollEdit.RoundAngle(v));
        if (!_document.Source.IsResolvedVariant)
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.RagdollDelete, "Delete body (X)", EditorStyle.Button.Secondary)) DeleteRagdollBody(body.Bone);

        void Field(WidgetId id, float value, float step, float fine, float min, float max, string format, RagdollField field, Action<MeshRagdollBody, float> set)
        {
            var result = EditorInspector.FloatField(id, value, _document, step, fine, min, max, format);
            if (result == value) return;
            var b = body.Clone();
            set(b, result);
            EditRagdollBody(b, field, $"{body.Bone}'s {field.ToString().ToLowerInvariant()}", record: false);
        }

        void JointButton(WidgetId id, string label, MeshJointType type)
        {
            if (!UI.Button(id, label, EditorStyle.ViewToolbar.TextButton, body.Joint == type) || body.Joint == type) return;
            EditRagdollBody(WithJointType(body, type, rig), RagdollField.Joint, $"{body.Bone}'s joint {JointName(type)}", record: true);
        }
    }

    // UpdateUI: the Copy from browser (opened by the inspector's button).
    private void RagdollUI()
    {
        if (!_ragdolling || IsViewing) return;
        if (_copyOpenPending)
        {
            _copyOpenPending = false;
            _copyItems = [.. Project.Documents.OfType<SkinnedMeshDocument>().Where(d => d != Document).Select(d => d.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];
            AssetBrowser.OpenAt(WidgetIds.RagdollCopyBrowser, _copyAnchor);
        }
        var picked = AssetBrowser.Popup(WidgetIds.RagdollCopyBrowser, _copyItems,
            name => Project.Documents.FirstOrDefault(d => d.Name == name && d is SkinnedMeshDocument)?.DrawThumbnail() == true);
        if (picked != null) CopyRagdollFrom(picked);
    }

    private string RagdollText()
    {
        var ragdoll = _document.Source.Ragdoll;
        var body = SelectedBody;
        return string.Create(CultureInfo.InvariantCulture,
            $"{ragdoll?.Bodies.Count ?? 0} bodies, {Number(ragdoll?.TotalMass ?? 0f)} kg, bone {_ragdollBone ?? "none"}{(body != null ? $" (body, {JointName(body.Joint)})" : _ragdollBone != null ? " (no body)" : "")}, " +
            $"symmetry {(_ragdollSymmetry ? "on" : "off")}, capsules {_ragdollOverlay.CapsuleCount} ({_ragdollOverlay.BodyTriangles} triangles), limit lines {_ragdollOverlay.LimitSegments}, handles {_ragdollOverlay.HandleCount}" +
            $"{(_ragdollDrag != null ? $", dragging {HandleName(_ragdollDrag.Handle)}" : "")}, last: {_lastRagdoll}{RagdollPlayText()}");
    }

    // ---- script verb ----

    private static MeshEditor? _ragdollEditor;
    private static bool _ragdollVerbRegistered;

    private void RegisterRagdollVerb()
    {
        _ragdollEditor = this;
        if (_ragdollVerbRegistered) return;
        _ragdollVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshragdoll", RunRagdollVerb);
    }

    private const string RagdollUsage = "meshragdoll: mode [on|off] | select <bone>|none | add [bone] | delete [bone] | revert [bone] | mirror on|off | " +
        "set radius|end|length|mass|swing|min|max <v>|none | set offset|axis <x> <y> <z>|none | set joint none|ball|hinge | total <kg> | auto | " +
        "copy <mesh> | scale <f> | press <handle>|<bone> | click <bone> | info | unpaired | write <file> | remember | " +
        "arm [<clip> <frame>] [<speed>] [live] | hit <x> <y> [preset] [N s] | hitbone <bone> [preset] [N s] | blastat <x> <y> <z> [preset] [N s] | " +
        "preset <name> [N s] | strength <N s> | replay | slowmo on|off | step <s> | reset | off | keep | " +
        "expect off|armed|stacking|released|falling|asleep | expect hits|blasts|shots|wakes <n> | expect above|below <bone> <y> | expect moved <m> | expect kept [tol] | " +
        "expect mode on|off | expect selected <bone>|none | expect count <n> | expect body <bone> [<field> <v..> [tol]] | expect nobody <bone> | expect override|inherited <bone> | " +
        "expect total <kg> [tol] | expect same | expect text <file> | expect modified|unmodified | expect handle <name>|none | " +
        "expect equal <bone> <bone> radius|end|length|mass|swing|joint";

    private static string? RunRagdollVerb(string[] args)
    {
        var editor = _ragdollEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshragdoll: no mesh editor is open (open a .mesh)";
        if (!editor.IsRigged) return "meshragdoll: the mesh has no rig (no bones)";
        if (args.Length < 2) return RagdollUsage;
        var verb = args[1].ToLowerInvariant();
        if (verb == "expect") return editor.ExpectRagdoll(args);
        if (verb == "mode")
        {
            var on = args.Length < 3 || args[2] is "on" or "1" or "true";
            if (on)
            {
                var entered = editor.EnterRagdoll();
                InsertKitVerbFrames();
                return entered ? null : "meshragdoll: Ragdoll mode can't be had (no rig that builds)";
            }
            if (editor._ragdolling) editor.SetModes(editor._document.Selection.Modes);
            return null;
        }
        if (verb == "info")
        {
            Log.Info("meshragdoll: " + editor.RagdollText());
            return null;
        }
        if (verb == "unpaired")
        {
            var unpaired = editor.UnpairedBones();
            Log.Info($"meshragdoll: {unpaired.Count} bones with a side and no partner{(unpaired.Count > 0 ? ": " + string.Join(", ", unpaired) : "")}");
            return null;
        }
        if (verb == "write" && args.Length > 2)
        {
            File.WriteAllText(args[2], MeshFile.RagdollText(editor._document.Source.Ragdoll));
            Log.Info($"meshragdoll: wrote {args[2]}");
            return null;
        }
        if (verb == "remember")
        {
            editor._rememberedRagdoll = MeshFile.RagdollText(editor._document.Source.Ragdoll);
            return null;
        }
        if (verb == "mirror")
        {
            _ragdollSymmetry = args.Length < 3 || args[2] is "on" or "1" or "true";
            return null;
        }
        if (!editor._ragdolling) return $"meshragdoll: {verb}: not in Ragdoll mode (meshragdoll mode on)";
        var rig = editor._document.Rig!;
        if (editor.RunRagdollPlayVerb(verb, args, out var played)) return played;
        switch (verb)
        {
            case "select":
                if (args.Length < 3) return RagdollUsage;
                return args[2] == "none" ? (editor.SelectRagdollBone(null) ? null : null) : editor.SelectRagdollBone(args[2]) ? null : $"meshragdoll: no bone `{args[2]}`";
            case "add":
                if (args.Length > 2 && !editor.SelectRagdollBone(args[2])) return $"meshragdoll: no bone `{args[2]}`";
                editor.AddRagdollBody(editor._ragdollBone);
                return null;
            case "delete":
                if (args.Length > 2 && !editor.SelectRagdollBone(args[2])) return $"meshragdoll: no bone `{args[2]}`";
                editor.DeleteRagdollBody(editor._ragdollBone);
                return null;
            case "revert":
                if (args.Length > 2 && !editor.SelectRagdollBone(args[2])) return $"meshragdoll: no bone `{args[2]}`";
                return editor.RevertRagdollBody(editor._ragdollBone) ? null : $"meshragdoll: revert: {editor._ragdollBone ?? "no bone"} has no override (or the mesh isn't a variant)";
            case "auto":
                editor.AutoRagdoll();
                return null;
            case "copy":
                if (args.Length < 3) return RagdollUsage;
                editor.CopyRagdollFrom(args[2]);
                return null;
            case "total":
                if (args.Length < 3 || !TryFloat(args[2], out var total)) return RagdollUsage;
                editor.SetRagdollTotal(total, record: true);
                return null;
            case "scale":
                if (args.Length < 3 || !TryFloat(args[2], out var factor)) return RagdollUsage;
                if (editor.SelectedBody == null) return "meshragdoll: scale: no body selected";
                return editor.View.Transform.Run(editor, View3DTransformMode.Resize, -1, factor) ? null : "meshragdoll: scale didn't start";
            case "set":
                return editor.RunRagdollSet(args, rig);
            case "press":
            {
                if (args.Length < 3) return RagdollUsage;
                Vector2 at;
                if (TryParseHandle(args[2], out var handle))
                {
                    if (editor.BuildGizmo(editor._document.Source.Ragdoll) is not { } gizmo || !gizmo.Handles.TryGetValue(handle, out var point))
                        return $"meshragdoll: press: the selected body has no {args[2]} handle";
                    if (!editor.View.TransformView.Project(point, out at)) return "meshragdoll: press: the handle is behind the view";
                }
                else if (!editor.BonePixel(args[2], out at)) return $"meshragdoll: press: no handle or body `{args[2]}`";
                var window = editor.View.ViewToWindow(at);
                EditorAutomation.Insert(FormattableString.Invariant($"move {window.X:0.##} {window.Y:0.##}"), "frames 2", "down", "frames 2");
                return null;
            }
            case "click":
            {
                if (args.Length < 3) return RagdollUsage;
                if (!editor.BonePixel(args[2], out var at)) return $"meshragdoll: click: no body `{args[2]}`";
                var window = editor.View.ViewToWindow(at);
                EditorAutomation.Insert(FormattableString.Invariant($"click {window.X:0.##} {window.Y:0.##}"), "frames 2");
                return null;
            }
        }
        return RagdollUsage;
    }

    // A body's capsule middle in view pixels (its bone's middle without a body).
    private bool BonePixel(string name, out Vector2 pixel)
    {
        pixel = default;
        var bone = ResolveBone(name);
        if (bone == null || _document.Rig is not { } rig) return false;
        var joint = rig.FindJoint(bone);
        var point = ShownRagdoll?.FindBody(bone) is { } body && RagdollCapsule.Of(body, rig, rig.RestModel) is { } c
            ? (c.Start + c.End) * 0.5f
            : (rig.Head(joint) + rig.Tail(joint)) * 0.5f;
        return View.TransformView.Project(point, out pixel);
    }

    private string? RunRagdollSet(string[] args, Rig rig)
    {
        if (args.Length < 4) return RagdollUsage;
        if (SelectedBody is not { } body) return "meshragdoll: set: no body selected";
        var b = body.Clone();
        var none = args[3] == "none";
        RagdollField field;
        switch (args[2].ToLowerInvariant())
        {
            case "radius":
                if (!TryFloat(args[3], out var r)) return RagdollUsage;
                b.Radius = RagdollEdit.RoundLength(r);
                field = RagdollField.Radius;
                break;
            case "end" or "endradius":
                if (none) b.EndRadius = null;
                else if (TryFloat(args[3], out var e)) b.EndRadius = RagdollEdit.RoundLength(e) is var re && re == b.Radius ? null : re;
                else return RagdollUsage;
                field = RagdollField.EndRadius;
                break;
            case "length":
                if (none) b.Length = null;
                else if (TryFloat(args[3], out var l)) b.Length = RagdollEdit.RoundLength(l);
                else return RagdollUsage;
                field = RagdollField.Length;
                break;
            case "mass":
                if (!TryFloat(args[3], out var m)) return RagdollUsage;
                b.Mass = RagdollEdit.RoundMass(m);
                field = RagdollField.Mass;
                break;
            case "offset":
                if (none) b.Offset = Vector3.Zero;
                else if (args.Length > 5 && TryVector(args, 3, out var o)) b.Offset = RagdollEdit.RoundLength(o);
                else return RagdollUsage;
                field = RagdollField.Offset;
                break;
            case "axis":
                if (none) b.Axis = null;
                else if (args.Length > 5 && TryVector(args, 3, out var a) && a.LengthSquared() > 1e-8f) b.Axis = RagdollEdit.RoundAxis(a);
                else return RagdollUsage;
                if (b.Axis == null && b.Joint == MeshJointType.Hinge) return "meshragdoll: a hinge needs its axis";
                field = RagdollField.Axis;
                break;
            case "swing":
                if (none) b.Swing = null;
                else if (TryFloat(args[3], out var s)) b.Swing = RagdollEdit.RoundAngle(Math.Clamp(s, 0f, 180f));
                else return RagdollUsage;
                field = RagdollField.Swing;
                break;
            case "min":
                if (none) b.Min = null;
                else if (TryFloat(args[3], out var min)) b.Min = RagdollEdit.RoundAngle(Math.Clamp(min, -180f, 180f));
                else return RagdollUsage;
                field = RagdollField.Min;
                break;
            case "max":
                if (none) b.Max = null;
                else if (TryFloat(args[3], out var max)) b.Max = RagdollEdit.RoundAngle(Math.Clamp(max, -180f, 180f));
                else return RagdollUsage;
                field = RagdollField.Max;
                break;
            case "joint":
            {
                var type = args[3].ToLowerInvariant() switch
                {
                    "ball" => MeshJointType.Ball,
                    "hinge" => MeshJointType.Hinge,
                    "none" => MeshJointType.None,
                    _ => (MeshJointType?)null,
                };
                if (type == null) return RagdollUsage;
                if (type == body.Joint) return null;
                b = WithJointType(body, type.Value, rig);
                field = RagdollField.Joint;
                break;
            }
            default:
                return RagdollUsage;
        }
        if (b.Min is { } lo && b.Max is { } hi && lo > hi) return $"meshragdoll: min {Number(lo)} above max {Number(hi)}";
        EditRagdollBody(b, field, $"{body.Bone}'s {args[2].ToLowerInvariant()}", record: true);
        return null;
    }

    private static bool TryFloat(string text, out float value) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private static bool TryVector(string[] args, int at, out Vector3 v)
    {
        v = default;
        if (args.Length < at + 3 || !TryFloat(args[at], out var x) || !TryFloat(args[at + 1], out var y) || !TryFloat(args[at + 2], out var z)) return false;
        v = new Vector3(x, y, z);
        return true;
    }

    private string? ExpectRagdoll(string[] args)
    {
        if (args.Length < 3) return RagdollUsage;
        if (ExpectRagdollPlay(args, out var playExpected)) return playExpected;
        var ragdoll = _document.Source.Ragdoll;
        switch (args[2].ToLowerInvariant())
        {
            case "mode":
            {
                var want = args.Length < 4 || args[3] is "on" or "1" or "true";
                return want == (_ragdolling && !IsViewing) ? null : $"meshragdoll: expected mode {(want ? "on" : "off")} ({ModeText()})";
            }
            case "selected":
            {
                if (args.Length < 4) return RagdollUsage;
                var want = args[3] == "none" ? null : ResolveBone(args[3]) ?? args[3];
                return want == _ragdollBone ? null : $"meshragdoll: expected selected {want ?? "none"}, is {_ragdollBone ?? "none"}";
            }
            case "count":
            {
                if (args.Length < 4 || !int.TryParse(args[3], out var n)) return RagdollUsage;
                var have = ragdoll?.Bodies.Count ?? 0;
                return have == n ? null : $"meshragdoll: expected {n} bodies, has {have}";
            }
            case "equal":
            {
                // `expect equal <bone> <bone> <field>`: the two bodies have the same value (a mirrored size).
                if (args.Length < 6) return RagdollUsage;
                var a = ragdoll?.FindBody(ResolveBone(args[3]) ?? args[3]);
                var b = ragdoll?.FindBody(ResolveBone(args[4]) ?? args[4]);
                if (a == null || b == null) return $"meshragdoll: expect equal: no body on {(a == null ? args[3] : args[4])}";
                var va = FieldText(a, args[5]);
                var vb = FieldText(b, args[5]);
                return va == vb ? null : $"meshragdoll: expected {args[3]} and {args[4]} {args[5]} equal, are {va} and {vb}";
            }
            case "override" or "inherited":
            {
                if (args.Length < 4) return RagdollUsage;
                var bone = ResolveBone(args[3]) ?? args[3];
                if (!_document.Source.IsResolvedVariant) return "meshragdoll: expect override/inherited: the mesh isn't a variant";
                var want = args[2].Equals("override", StringComparison.OrdinalIgnoreCase);
                if (ragdoll?.FindBody(bone) == null) return $"meshragdoll: expected a body on {bone}, there is none";
                return _document.Source.IsOverridden(bone) == want ? null : $"meshragdoll: expected {bone} {(want ? "overridden" : "inherited")}";
            }
            case "nobody":
            {
                if (args.Length < 4) return RagdollUsage;
                var bone = ResolveBone(args[3]) ?? args[3];
                return ragdoll?.FindBody(bone) == null ? null : $"meshragdoll: expected no body on {bone}";
            }
            case "body":
            {
                if (args.Length < 4) return RagdollUsage;
                var bone = ResolveBone(args[3]) ?? args[3];
                if (ragdoll?.FindBody(bone) is not { } body) return $"meshragdoll: expected a body on {bone}, there is none";
                if (args.Length < 6) return null;
                return ExpectField(body, args);
            }
            case "total":
            {
                if (args.Length < 4 || !TryFloat(args[3], out var want)) return RagdollUsage;
                var tol = args.Length > 4 && TryFloat(args[4], out var t) ? t : 0.0015f;
                var have = ragdoll?.TotalMass ?? 0f;
                return MathF.Abs(have - want) <= tol ? null : $"meshragdoll: expected total {Number(want)} kg, is {Number(have)}";
            }
            case "same":
            {
                if (_rememberedRagdoll == null) return "meshragdoll: expect same: nothing remembered (meshragdoll remember)";
                var now = MeshFile.RagdollText(ragdoll);
                return now == _rememberedRagdoll ? null : $"meshragdoll: expected the remembered ragdoll, it differs:\n{now}";
            }
            case "text":
            {
                if (args.Length < 4) return RagdollUsage;
                if (!File.Exists(args[3])) return $"meshragdoll: no file {args[3]}";
                var want = File.ReadAllText(args[3]).ReplaceLineEndings("\n");
                var now = MeshFile.RagdollText(ragdoll);
                return now == want ? null : $"meshragdoll: expected the ragdoll of {args[3]}, it differs:\n{now}";
            }
            case "modified" or "unmodified":
            {
                var want = args[2].Equals("modified", StringComparison.OrdinalIgnoreCase);
                return _document.IsModified == want ? null : $"meshragdoll: expected {(want ? "modified" : "unmodified")}";
            }
            case "handle":
            {
                if (args.Length < 4) return RagdollUsage;
                var have = _ragdollDrag?.Handle ?? _ragdollHover;
                var want = args[3] == "none" ? RagdollHandle.None : TryParseHandle(args[3], out var h) ? h : RagdollHandle.None;
                return have == want ? null : $"meshragdoll: expected handle {args[3]}, is {HandleName(have)}";
            }
        }
        return RagdollUsage;
    }

    private static string FieldText(MeshRagdollBody b, string field) => field.ToLowerInvariant() switch
    {
        "radius" => Number(b.Radius),
        "end" or "endradius" => b.EndRadius is { } e ? Number(e) : "none",
        "length" => b.Length is { } l ? Number(l) : "none",
        "mass" => Number(b.Mass),
        "swing" => b.Swing is { } s ? Number(s) : "none",
        "joint" => JointName(b.Joint),
        _ => "?",
    };

    // `expect body <bone> <field> <v..> [tol]`: none for a field left out.
    private static string? ExpectField(MeshRagdollBody body, string[] args)
    {
        var field = args[4].ToLowerInvariant();
        var rest = args.Skip(5).ToArray();
        string Fail(string have) => $"meshragdoll: expected {body.Bone} {field} {string.Join(' ', rest)}, is {have}";
        if (field == "joint")
            return JointName(body.Joint).StartsWith(rest[0], StringComparison.OrdinalIgnoreCase) || (rest[0] == "none" && body.Joint == MeshJointType.None) ? null : Fail(JointName(body.Joint));
        if (field is "offset" or "axis")
        {
            Vector3? have = field == "offset" ? body.Offset : body.Axis;
            if (rest[0] == "none") return have == null || (field == "offset" && have == Vector3.Zero) ? null : Fail(Vec(have.Value));
            if (!TryVector(rest, 0, out var want)) return RagdollUsage;
            var tol = rest.Length > 3 && TryFloat(rest[3], out var t) ? t : 0.00051f;
            if (have == null) return Fail("none");
            return Vector3.Distance(have.Value, want) <= tol ? null : Fail(Vec(have.Value));
        }
        float? value = field switch
        {
            "radius" => body.Radius,
            "end" or "endradius" => body.EndRadius,
            "length" => body.Length,
            "mass" => body.Mass,
            "swing" => body.Swing,
            "min" => body.Min,
            "max" => body.Max,
            _ => float.NaN,
        };
        if (value is { } v && float.IsNaN(v)) return RagdollUsage;
        if (rest[0] == "none") return value == null ? null : Fail(Number(value.Value));
        if (!TryFloat(rest[0], out var expected)) return RagdollUsage;
        var tolerance = rest.Length > 1 && TryFloat(rest[1], out var t2) ? t2 : 0.00051f;
        if (value == null) return Fail("none");
        return MathF.Abs(value.Value - expected) <= tolerance ? null : Fail(Number(value.Value));
    }
}
