//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Animate mode in the native mesh editor (a rigged `.mesh` with clips): additive edits on a
//  generated clip. The clip's keys stay as they are (the base); what a person adjusts is stored as
//  sparse edit keys on top (the clip file's `edits` section; docs/MeshFormat.md "Edits": the
//  format, the offset maths and the one smooth curve between keys), and the final clip is the base
//  plus the edits, in the editor's preview and in the bake alike (AnimSampler).
//
//    mode        6 (View3DAction.AnimateMode; the toolbar's keyframe button after weight paint)
//                enters it on the clip shown (or the first) at its frame, playing if it was, else
//                paused on a whole frame (a pause lands on one too); at the Bind Pose when that is
//                the person's choice, still shown (MeshRigKeys.EntersAtBindPose); 1 to 5 and
//                the View key (~) leave it as they leave the other modes, and View remembers it.
//                Entering it shows the bones (the bone button / skeleton eye can hide them again:
//                MeshEditor.Anim.cs); one is selected at a time (a click on it in the view
//                while they show, or the outliner's SKELETON rows) and drawn as the active
//                bone; the bones with an edit on the frame shown are drawn orange (Blender's
//                selected keyframe), in the view and in the list.
//    timeline    a strip along the bottom of the view: frame numbers, the playhead and the clip's
//                markers; a summary row with a diamond on every frame where any bone has an edit,
//                and the selected bone's row with its edits (the base keys aren't shown). A click
//                or drag sets the frame; a click on a diamond selects it, a drag retimes it (on
//                the summary row every bone's edits on that frame move together). Edits sit on
//                whole frames.
//    keys        R rotates the selected bone about its head, G moves it (the shared transform:
//                X / Y / Z lock, typed values, Ctrl snaps, Escape or right click cancels exactly);
//                confirming always makes or updates the edit key on the frame shown (no auto-key
//                toggle). Alt+R / Alt+G key "no change" (the offset nothing: an edit fades out by
//                there; no bone selected: a note; at the Bind Pose they clear a prop's, socket's or
//                effect's offset instead, MeshEditor.RigKeys.cs). X / Delete deletes the selected diamond (on the summary row, every bone's
//                edits on that frame). Space plays and pauses (paused on a whole frame), Left /
//                Right step a frame, Up / Down jump to the next / previous edit (the selected
//                bone's, else any bone's). C (and the CLIP section's Show edits toggle) shows the clip
//                without its edits and back. S does nothing here (edits don't scale). A G / R / S
//                that moves nothing says why in the view (MeshEditor.RigKeys.cs).
//    copy        Ctrl+C copies the selected bone's edit track in the clip shown (no bone: every
//                bone's), Ctrl+V pastes it onto the same-named bones of the clip shown, replacing
//                their edits there, one undo step (keys past the end dropped, bones not in the rig
//                skipped; an in-editor clipboard: MeshEditor.AnimCopy.cs, AnimEditCopy.cs).
//    rest        Rest shown (the outliner's Rest row; a mesh without clips is always at it) edits the
//                rig itself instead of keys: MeshEditor.Rest.cs.
//    variant     a mesh variant's (a kit's) clips are its parent's, each the base of the
//                variant's own layer over it: the timeline shows and edits the layer's edits
//                (the parent's keys and edits are the base, as a body's keys are), and the first
//                edit of an inherited clip makes the layer (`clip <name> "<variant>/<name>.anim"
//                over=<name>`, written at save) in that edit's undo step, with a note saying the
//                clip is now adjusted for this variant only. C compares with and without the
//                layer (the parent's version). MeshEditor.Variant.cs.
//    undo        each adjustment, retime, delete and "no change" key is one undo step (the edits
//                are immutable, kept in the document: MeshDocument.ClipEdits); the pose
//                follows undo exactly. Ctrl+S writes the changed clips' `edits` sections only
//                (and a loop flag set with the ANIMATION section's loop button: its header line).
//
//  Script verb (agents, tests; the same handlers the keys and the strip run):
//    meshpose mode [on|off] | clip <name> | bone <name>|none | frame <f> | step <n> | next | prev |
//        rotate <deg> [axis x|y|z] | move <m> [axis x|y|z] | zero r|t | select summary|bone <f> | select none |
//        delete | retime <from> <to> [all] | edits on|off|toggle | play | pause | info | where <bone> (its head, tail and view pixel) |
//        write <clip> <file> (the clip's text as a save writes it) | remember (the pose and edits now) |
//        copy | paste (Ctrl+C / Ctrl+V)
//    meshpose expect same (bit for bit as remembered) | key <bone> r|t <f> [x y z [tol]] |
//        clipboard none|<bone,..>|all [keys] |
//        nokey <bone> <f> [r|t] | frames <f,f,..|none> [bone] | bone <name>|none | frame <f> |
//        edits on|off | keyed <bone,..|none> | head <bone> x y z [tol] | mode on|off | modified|unmodified
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const float TimelineLabelWidth = 110f;
    private const float TimelineRowHeight = 20f;
    private const float TimelineRulerHeight = 20f;
    private const float TimelinePad = 12f;
    private const float DiamondSize = 9f;
    private const float DiamondPickPixels = 7f;
    private static readonly Color TimelineBackground = Color.FromRgba(0x1D1D1F, 0.94f);
    private static readonly Color TimelineSummaryBackground = Color.FromRgb(0x2B2C2E);
    private static readonly Color TimelineBoneBackground = Color.FromRgb(0x27282A);
    private static readonly Color DiamondColor = Color.FromRgb(0xE0E0E0);
    private static readonly Color DiamondSummaryColor = Color.FromRgb(0xB8B8B8);
    // Blender's selected keyframe and playhead.
    private static readonly Color DiamondSelectedColor = MeshBoneOverlay.KeyedColor;
    private static readonly Color PlayheadColor = Color.FromRgb(0x4772B3);
    private static readonly Color MarkerColor = Color.FromRgb(0xC8A040);

    private enum TimelineDrag { None, Scrub, Diamond }

    private sealed class AnimXform
    {
        public required MeshPoseClip Clip;
        public required Rig Rig;
        public required string Bone;
        public required int Joint;
        public required int Frame;
        public required AnimEdits Edits;
        public required JointPose[] Local;
        public required JointPose[] Model;
        public required JointPose[] Base;
    }

    private bool _animating;
    private string? _animBone;
    // The selected diamond: its frame, and whether on the summary row (else the bone's).
    private (int Frame, bool Summary)? _animDiamond;
    // Edits shown instead of the document's while a transform or a retime drag runs.
    private (string Clip, AnimEdits Edits)? _previewEdits;
    private AnimXform? _animXform;
    private TimelineDrag _timelineDrag;
    private int _dragFrom, _dragTo;
    private bool _dragSummary;
    private int _seenClipEdits = -1;
    private int _seenParentClipEdits = -1;
    private string _lastAnim = "none";
    // The bones keyed on the frame shown (the overlay's orange), and what they were made for.
    private bool[] _keyedJoints = [];
    private int _keyedRevision;
    private (AnimEdits? Edits, int Frame, Rig? Rig) _keyedFor;
    // `meshpose remember`.
    private (JointPose[] Local, Vector3[] Positions, Dictionary<string, AnimEdits> Edits, bool Modified)? _remembered;

    internal bool IsAnimating => _animating;

    private Command[] AnimEditCommands() =>
    [
        new("Animate Mode", () => EnterAnimate(), View3DControls.Shortcuts(View3DAction.AnimateMode)),
        new("Compare Edits", ToggleCompare, View3DControls.Shortcuts(View3DAction.AnimateCompare)),
        .. AnimCopyCommands(),
    ];

    private View3DToolbarItem[] AnimateModeItems() => _document.Source.IsRigged
        ?
        [
            new(WidgetIds.AnimateMode, EditorAssets.Sprites.IconKeyframe, "Animate")
            {
                OnPress = () => EnterAnimate(),
                IsSelected = () => CurrentMode == MeshEditorMode.Animate,
                Tooltip = "Animate mode (6): adjust a bone on a frame, kept as edits on top of the clip; at the Bind Pose, edit the rig itself (bones, sockets, props)",
                Group = "selectmode",
            },
        ]
        : [];

    // The pose shows the document's edits (or the running preview's) over every clip, and the
    // loop flags as set on the clips' document (the inspector's loop button). A variant's clip of
    // its parent's (inherited or adjusted) sits on the parent's clip: its base is the parent
    // document's edits and loop flag as the editor has them (unsaved too: set from here, or by an
    // editor of the parent nested here and closed), its edits the variant's layer.
    private void InitAnimEdit()
    {
        _pose.EditsFor = clip => _previewEdits is { } preview && preview.Clip == clip.Name ? preview.Edits
            : _document.ClipEdits(clip.Name);
        _pose.BaseEditsFor = clip => clip.BaseName is { } over ? _document.OpenParentDocument?.ClipEdits(over) : null;
        _pose.LoopFor = clip => clip.IsLayered ? _document.ClipOwner()?.ClipLoop(clip.BaseName!)
            : _document.ClipLoop(clip.Name) ?? (_document.IsOwnClipOrBody(clip.Name) ? null : _document.ClipOwner()?.ClipLoop(clip.Name));
    }

    // ---- the mode ----

    // The body edited in its kit: Animate is the kit's (MeshEditor.KitBody.cs).
    private bool EnterAnimate() => LeaveBodyFor(MeshEditorMode.Animate) || (IsViewing ? LeaveView(MeshEditorMode.Animate) : SetAnimating(true));

    private bool SetAnimating(bool animating)
    {
        if (_animating == animating) return true;
        if (animating)
        {
            if (!IsRigged || _document.Rig == null)
            {
                Log.Info(IsRigged ? $"animate: the rig can't be built ({_document.RigError ?? "no bones"})" : "animate: the mesh has no rig");
                return false;
            }
            SyncPose();
            SetPainting(false);
            SetWeighting(false);
            SetRagdolling(false);
            // The Bind Pose chosen and shown (its row, Escape): Animate at the Bind Pose, editing
            // the rig, as the person left it (MeshEditor.RigKeys.cs); a mesh just opened
            // enters on a clip.
            var bindPose = MeshRigKeys.EntersAtBindPose(_pose.Clips.Count, _bindPoseChosen, _pose.Shown, _pose.Live);
            // No clips (a gun holding its parts): Animate at Rest, editing the rig (Rest.cs).
            if (!bindPose && _pose.Clip == null && _pose.Clips.Count > 0) _pose.Choose(0, play: false);
            _animating = true;
            ShowBonesOnEntry(MeshEditorMode.Animate);
            EnterPose();
            // The clip shown at its frame, playing if it was (a pause lands on a whole frame);
            // paused: on its whole frame.
            if (bindPose)
            {
                _pose.Rest();
                ShowRest();
                CarryPicked();
                _lastRest = "bind pose: editing the rig";
            }
            else if (!_pose.Playing) _pose.SetFrame(AnimFrame);
            return true;
        }
        EndTimelineDrag(commit: false);
        _restXform = null;
        _restPreview = null;
        if (View.IsTransforming) View.Transform.Cancel();
        _animating = false;
        _animXform = null;
        _previewEdits = null;
        _animDiamond = null;
        _pose.Invalidate();
        HoldPose();
        return true;
    }

    private int AnimFrame => (int)MathF.Round(_pose.Frame);
    private int LastFrame(MeshPoseClip clip) => Math.Max(0, (int)MathF.Floor(clip.EndFrame));

    // A clip's edits as the document has them (no preview).
    private AnimEdits SavedEdits(MeshPoseClip clip) => _document.ClipEdits(clip.Name) ?? clip.Anim.Edits;

    // What the view shows (the preview while one runs).
    private AnimEdits ShownEdits(MeshPoseClip clip) => _pose.EditsOf(clip) ?? AnimEdits.Empty;

    // Each frame (Update, before the pose): a change of the document's edits (undo) re-evaluates.
    private void UpdateAnimEdit()
    {
        var parentEdits = _document.OpenParentDocument?.ClipEditsRevision ?? -1;
        if (_seenClipEdits != _document.ClipEditsRevision || _seenParentClipEdits != parentEdits)
        {
            _seenClipEdits = _document.ClipEditsRevision;
            _seenParentClipEdits = parentEdits;
            _pose.Invalidate();
        }
        // Rest shown keeps the mode: it edits the rig (MeshEditor.Rest.cs).
        if (_animating && _pose.Shown && (_pose.Clip == null || !_pose.Posed)) SetAnimating(false);
    }

    private bool SetAnimFrame(float frame)
    {
        if (_pose.Clip is not { } clip) return false;
        if (_pose.Playing) _pose.Pause();
        return _pose.SetFrame(Math.Clamp(MathF.Round(frame), 0, LastFrame(clip)));
    }

    private void StepFrame(int frames) => SetAnimFrame(AnimFrame + frames);

    // The next (or previous) frame with an edit: the selected bone's, else any bone's.
    private bool JumpEdit(int direction)
    {
        if (_pose.Clip is not { } clip) return false;
        var edits = SavedEdits(clip);
        var frames = _animBone != null && edits.Frames(_animBone) is { Length: > 0 } own ? own : edits.Frames();
        var now = AnimFrame;
        int? to = null;
        foreach (var f in frames)
        {
            if (direction > 0 && f > now) { to = f; break; }
            if (direction < 0 && f < now) to = f;
        }
        if (to == null)
        {
            _lastAnim = "no more edits to jump to";
            return false;
        }
        return SetAnimFrame(to.Value);
    }

    private void ToggleCompare()
    {
        if (!IsRigged) return;
        _pose.SetEditsOn(!_pose.EditsOn);
        _lastAnim = _pose.EditsOn ? "edits shown" : "edits hidden (the generated clip alone)";
    }

    private bool SelectAnimBone(string? name)
    {
        if (name == null)
        {
            _animBone = null;
            if (_animDiamond is { Summary: false }) _animDiamond = null;
            return true;
        }
        var resolved = ResolveBone(name);
        if (resolved == null)
        {
            Log.Info($"animate: no bone `{name}`");
            return false;
        }
        if (resolved != _animBone && _animDiamond is { Summary: false }) _animDiamond = null;
        _animBone = resolved;
        return true;
    }

    // ---- input ----

    private void UpdateAnimateInput()
    {
        if (IsRestEdit)
        {
            UpdateRestInput();
            return;
        }
        if (_timelineDrag != TimelineDrag.None)
        {
            if (View3DControls.WasKeyPressed(View3DAction.PoseRest)) EndTimelineDrag(commit: false);
            return;
        }
        if (View3DControls.WasKeyPressed(View3DAction.PosePlay)) TogglePlay();
        else if (View3DControls.WasKeyPressed(View3DAction.FrameNext, repeat: true)) StepFrame(1);
        else if (View3DControls.WasKeyPressed(View3DAction.FramePrevious, repeat: true)) StepFrame(-1);
        else if (View3DControls.WasKeyPressed(View3DAction.EditNext, repeat: true)) JumpEdit(1);
        else if (View3DControls.WasKeyPressed(View3DAction.EditPrevious, repeat: true)) JumpEdit(-1);
        // Alt+R / Alt+G: the bone's "no change" key; no bone: a note (MeshEditor.RigKeys.cs).
        else if (View3DControls.WasKeyPressed(View3DAction.ZeroRotation)) AnswerClearKey(MeshRigKeyPlace.Clip, rotation: true);
        else if (View3DControls.WasKeyPressed(View3DAction.ZeroTranslation)) AnswerClearKey(MeshRigKeyPlace.Clip, rotation: false);
        else if (View3DControls.WasKeyPressed(View3DAction.Delete)) DeleteDiamond();
        else if (View3DControls.WasKeyPressed(View3DAction.PoseRest)) _animDiamond = null;
        // A click on a bone selects it (on nothing: none, as Blender's click in empty space). With
        // the bones hidden a click picks nothing and the bone stays (the outliner selects).
        if (_showBones && View.IsOverScene && !View.IsDragging && View3DControls.WasPressed(View3DAction.Select, out _))
        {
            var joint = PickBone(View.MouseViewPixels);
            SelectAnimBone(joint >= 0 && _pose.Rig is { } rig ? rig.BoneNames[joint] : null);
        }
    }

    // ---- edits ----

    private void CommitEdits(MeshPoseClip clip, AnimEdits edits, string what, bool record = true)
    {
        // A take or LIVE takes no edits (MeshEditor.Variant.cs).
        if (RefuseClipEdits())
        {
            _pose.Invalidate();
            return;
        }
        if (record) Undo.Record(_document);
        // A variant's first edit of its parent's clip makes its layer over it, in the same step.
        AdjustOnEdit(clip);
        _document.SetClipEdits(clip.Name, edits, clip.Anim);
        _seenClipEdits = _document.ClipEditsRevision;
        _pose.Invalidate();
        _lastAnim = what;
    }

    private bool ZeroKey(AnimChannel channel)
    {
        if (_pose.Clip is not { } clip) return false;
        if (_animBone == null)
        {
            Log.Info("animate: select a bone first");
            return false;
        }
        if (_pose.Playing) SetAnimFrame(AnimFrame);
        var frame = AnimFrame;
        var edits = SavedEdits(clip);
        var next = edits.WithKey(_animBone, channel, frame, Vector3.Zero);
        if (next.SameAs(edits)) return false;
        CommitEdits(clip, next, $"no-change {(channel == AnimChannel.Rotation ? "rotation" : "translation")} key on {_animBone} at {frame}");
        return true;
    }

    private bool DeleteDiamond()
    {
        if (_pose.Clip is not { } clip) return false;
        if (_animDiamond is not { } diamond)
        {
            Log.Info("animate: no edit selected (click a diamond in the timeline)");
            return false;
        }
        var edits = SavedEdits(clip);
        var next = diamond.Summary ? edits.WithoutFrame(diamond.Frame)
            : _animBone != null ? edits.WithoutKey(_animBone, diamond.Frame) : edits;
        _animDiamond = null;
        if (next.SameAs(edits)) return false;
        CommitEdits(clip, next, diamond.Summary ? $"deleted every edit at {diamond.Frame}" : $"deleted {_animBone}'s edit at {diamond.Frame}");
        return true;
    }

    private bool Retime(bool summary, int from, int to)
    {
        if (_pose.Clip is not { } clip || (!summary && _animBone == null)) return false;
        to = Math.Clamp(to, 0, LastFrame(clip));
        var edits = SavedEdits(clip);
        var next = edits.Retimed(summary ? null : _animBone, from, to);
        if (next.SameAs(edits)) return false;
        CommitEdits(clip, next, $"moved {(summary ? "every edit" : $"{_animBone}'s edit")} from {from} to {to}");
        _animDiamond = (to, summary);
        return true;
    }

    // ---- the transform (R / G on the selected bone) ----

    private bool CanAnimTransform(View3DTransformMode mode) => mode != View3DTransformMode.Resize && !RefuseClipEdits();

    private void CollectAnimPoints(List<Vector3> points)
    {
        _animXform = null;
        if (_pose.Clip is not { } clip || _pose.Rig is not { } rig || _animBone == null) return;
        var joint = rig.FindJoint(_animBone);
        if (joint < 0) return;
        SetAnimFrame(AnimFrame);
        _pose.SetEditsOn(true);
        _previewEdits = null;
        var frame = AnimFrame;
        var edits = SavedEdits(clip);
        var count = rig.JointCount;
        var local = new JointPose[count];
        var model = new JointPose[count];
        var basePose = new JointPose[count];
        var sampler = _pose.SamplerOf(clip);
        sampler.Evaluate(frame, edits, local, _pose.Loops(clip));
        AnimSampler.ModelPoses(rig.Parents, local, model);
        sampler.Base(frame, basePose, _pose.Loops(clip));
        _animXform = new AnimXform
        {
            Clip = clip, Rig = rig, Bone = _animBone, Joint = joint, Frame = frame, Edits = edits,
            Local = local, Model = model, Base = basePose,
        };
        points.Add(model[joint].Translation);
    }

    // The edits with the bone where the delta puts it, keyed on the frame: rotate keys its
    // rotation (about its head), grab its translation.
    private AnimEdits AnimEditsFor(AnimXform x, in View3DTransformDelta delta, View3DTransformMode mode)
    {
        var parent = x.Rig.Parents[x.Joint];
        var parentModel = parent >= 0 ? x.Model[parent] : new JointPose(Vector3.Zero, Quaternion.Identity, Vector3.One);
        var rotation = Quaternion.Normalize(delta.Rotation * x.Model[x.Joint].Rotation);
        var head = x.Model[x.Joint].Translation + delta.Translation;
        var wanted = AnimSampler.LocalFor(parentModel, rotation, head, x.Local[x.Joint].Scale);
        var (offsetRotation, offsetTranslation) = AnimSampler.OffsetFor(x.Base[x.Joint], wanted);
        if (mode == View3DTransformMode.Rotate)
            return x.Edits.WithKey(x.Bone, AnimChannel.Rotation, x.Frame, RigImporter.ToEulerXyz(offsetRotation, NearEuler(x.Edits, x.Bone, x.Frame)));
        return x.Edits.WithKey(x.Bone, AnimChannel.Translation, x.Frame, offsetTranslation);
    }

    // The Euler angles a new rotation key is written nearest: the key it replaces, else the one
    // before it, else after it (no 360 degree jumps between neighbours).
    private static Vector3 NearEuler(AnimEdits edits, string bone, int frame)
    {
        if (edits.Find(bone) is not { Rotation.Length: > 0 } b) return Vector3.Zero;
        AnimKey? before = null;
        foreach (var key in b.Rotation)
        {
            if (key.Frame == frame) return key.Value;
            if (key.Frame < frame) before = key;
            else return before?.Value ?? key.Value;
        }
        return before?.Value ?? Vector3.Zero;
    }

    private void PreviewAnimTransform(in View3DTransformDelta delta)
    {
        if (_animXform is not { } x) return;
        _previewEdits = (x.Clip.Name, AnimEditsFor(x, delta, View.Transform.Mode));
        _pose.Invalidate();
    }

    private void CommitAnimTransform(in View3DTransformDelta delta)
    {
        if (_animXform is not { } x) return;
        var edits = AnimEditsFor(x, delta, View.Transform.Mode);
        _animXform = null;
        _previewEdits = null;
        _pose.Invalidate();
        if (edits.SameAs(x.Edits)) return;
        var channel = View.Transform.Mode == View3DTransformMode.Rotate ? AnimChannel.Rotation : AnimChannel.Translation;
        var key = edits.Key(x.Bone, channel, x.Frame)?.Value ?? default;
        CommitEdits(x.Clip, edits, string.Create(CultureInfo.InvariantCulture,
            $"{(channel == AnimChannel.Rotation ? "rotation" : "translation")} key on {x.Bone} at {x.Frame}: {key.X:0.###} {key.Y:0.###} {key.Z:0.#####}"));
    }

    private void CancelAnimTransform()
    {
        _animXform = null;
        _previewEdits = null;
        _pose.Invalidate();
    }

    // ---- bones ----

    // The bones with an edit on the frame shown (Animate only), for the overlay and the list.
    private (bool[] Keyed, int Revision) KeyedJoints()
    {
        if (!_animating || _pose.Clip is not { } clip || _pose.Rig is not { } rig) return ([], 0);
        var edits = ShownEdits(clip);
        var frame = AnimFrame;
        if (_keyedFor.Edits != edits || _keyedFor.Frame != frame || _keyedFor.Rig != rig || _keyedJoints.Length != rig.JointCount)
        {
            _keyedFor = (edits, frame, rig);
            _keyedJoints = new bool[rig.JointCount];
            foreach (var name in edits.BonesAt(frame))
                if (rig.FindJoint(name) is var j and >= 0) _keyedJoints[j] = true;
            _keyedRevision++;
        }
        return (_keyedJoints, _keyedRevision);
    }

    private bool IsBoneKeyed(string bone) =>
        _animating && _pose.Rig is { } rig && rig.FindJoint(bone) is var j and >= 0 && KeyedJoints().Keyed is var keyed && j < keyed.Length && keyed[j];

    // ---- the timeline strip ----

    private float FrameToX(float frame, float end, float width) => end > 0 ? frame / end * width : 0f;

    private int XToFrame(float x, Rect track, MeshPoseClip clip)
    {
        var width = MathF.Max(1f, track.Width - 2 * TimelinePad);
        var t = (x - track.X - TimelinePad) / width;
        return Math.Clamp((int)MathF.Round(t * clip.EndFrame), 0, LastFrame(clip));
    }

    private void TimelineUI()
    {
        if (IsRestEdit)
        {
            RestStripUI();
            return;
        }
        if (_pose.Clip is not { } clip) return;
        var end = MathF.Max(clip.EndFrame, 1e-3f);
        var track = UI.GetElementWorldRect(WidgetIds.TimelineTrack);
        var width = MathF.Max(0f, track.Width - 2 * TimelinePad);
        var edits = ShownEdits(clip);
        var frame = _pose.Frame;
        var height = TimelineRulerHeight + 2 * TimelineRowHeight + 8f;
        var primary = EditorStyle.Text.Primary;
        var secondary = EditorStyle.Text.Secondary;
        using (UI.BeginContainer(View3D.BottomPanel, new ContainerStyle { AlignY = Align.Max, Width = Size.Percent(1), Height = height, Background = TimelineBackground, Padding = new EdgeInsets(4f, 0f, 4f, 0f) }))
        using (UI.BeginCursor(new SpriteCursor(EditorAssets.Sprites.CursorArrow)))
        using (UI.BeginRow())
        {
            using (UI.BeginColumn(new ContainerStyle { Width = TimelineLabelWidth, Padding = EdgeInsets.LeftRight(8f) }))
            {
                using (UI.BeginContainer(new ContainerStyle { Height = TimelineRulerHeight }))
                    UI.Text(string.Create(CultureInfo.InvariantCulture, $"{clip.Name}  {Number(MathF.Round(frame, 1))} / {Number(clip.EndFrame)}{(_pose.EditsOn ? "" : "  base")}"), primary);
                using (UI.BeginContainer(new ContainerStyle { Height = TimelineRowHeight }))
                    UI.Text("Summary", secondary);
                using (UI.BeginContainer(new ContainerStyle { Height = TimelineRowHeight }))
                    UI.Text(_animBone != null ? ShortBone(_animBone) : "no bone selected", _animBone != null ? primary : secondary);
            }
            using (UI.BeginFlex())
            using (UI.BeginContainer(WidgetIds.TimelineTrack, new ContainerStyle { Width = Size.Percent(1), Padding = EdgeInsets.LeftRight(TimelinePad) }))
            {
                using (UI.BeginColumn(new ContainerStyle { Width = Size.Percent(1) }))
                {
                    using (UI.BeginContainer(WidgetIds.TimelineRuler, new ContainerStyle { Width = Size.Percent(1), Height = TimelineRulerHeight }))
                        if (width > 0) RulerUI(clip, end, width);
                    using (UI.BeginContainer(WidgetIds.TimelineSummary, new ContainerStyle { Width = Size.Percent(1), Height = TimelineRowHeight, Background = TimelineSummaryBackground }))
                        if (width > 0) DiamondsUI(edits.Frames(), end, width, summary: true);
                    using (UI.BeginContainer(WidgetIds.TimelineBone, new ContainerStyle { Width = Size.Percent(1), Height = TimelineRowHeight, Background = TimelineBoneBackground }))
                        if (width > 0 && _animBone != null) DiamondsUI(edits.Frames(_animBone), end, width, summary: false);
                }
                if (width > 0)
                    UI.Container(new ContainerStyle { Width = 2f, Height = Size.Percent(1), Margin = EdgeInsets.Left(FrameToX(frame, end, width) - 1f), Background = PlayheadColor });
            }
        }
        TimelineInput(clip, track);
    }

    private static string ShortBone(string name) => name.LastIndexOf(':') is var colon and >= 0 ? name[(colon + 1)..] : name;

    private void RulerUI(MeshPoseClip clip, float end, float width)
    {
        // A label every `step` frames, at least ~40 px apart.
        var step = 1;
        foreach (var s in (int[])[1, 2, 5, 10, 20, 50, 100, 200, 500])
        {
            step = s;
            if (FrameToX(s, end, width) >= 40f) break;
        }
        var small = EditorStyle.Text.SecondarySmall;
        for (var f = 0; f <= (int)end; f += step)
        {
            var x = FrameToX(f, end, width);
            UI.Container(new ContainerStyle { Width = 1f, Height = 5f, AlignY = Align.Max, Margin = EdgeInsets.Left(x), Background = EditorStyle.Palette.Disabled });
            using (UI.BeginContainer(new ContainerStyle { Size = Size2.Fit, AlignY = Align.Min, Margin = new EdgeInsets(1f, MathF.Max(0f, x - 6f), 0f, 0f) }))
                UI.Text(f.ToString(CultureInfo.InvariantCulture), small);
        }
        foreach (var marker in clip.Markers)
            UI.Container(new ContainerStyle { Width = 2f, Height = 7f, AlignY = Align.Max, Margin = EdgeInsets.Left(FrameToX(marker.Frame, end, width) - 1f), Background = MarkerColor });
    }

    private void DiamondsUI(int[] frames, float end, float width, bool summary)
    {
        foreach (var f in frames)
        {
            var selected = _animDiamond is { } d && d.Frame == f && d.Summary == summary;
            var color = selected ? DiamondSelectedColor : summary ? DiamondSummaryColor : DiamondColor;
            using (UI.BeginContainer(new ContainerStyle { Width = DiamondSize, Height = DiamondSize, AlignY = Align.Center, Margin = EdgeInsets.Left(FrameToX(f, end, width) - DiamondSize * 0.5f) }))
            using (UI.BeginTransform(new TransformStyle { Rotate = 45f }))
                UI.Container(new ContainerStyle { Size = new Size2(Size.Percent(1), Size.Percent(1)), Background = color, BorderWidth = 1f, BorderColor = Color.Black });
        }
    }

    // Clicks and drags on the strip (the rows' rects as last laid out).
    private void TimelineInput(MeshPoseClip clip, Rect track)
    {
        var mouse = UI.MouseWorldPosition;
        if (_timelineDrag != TimelineDrag.None)
        {
            var frame = XToFrame(mouse.X, track, clip);
            if (_timelineDrag == TimelineDrag.Scrub && frame != AnimFrame) SetAnimFrame(frame);
            if (_timelineDrag == TimelineDrag.Diamond && frame != _dragTo)
            {
                _dragTo = frame;
                _previewEdits = (clip.Name, SavedEdits(clip).Retimed(_dragSummary ? null : _animBone, _dragFrom, _dragTo));
                _pose.Invalidate();
            }
            if (!Input.IsButtonDownRaw(InputCode.MouseLeft)) EndTimelineDrag(commit: true);
            return;
        }
        // The press lands on the innermost widget under the pointer: any of the strip's.
        var pressed = UI.WasPressed(View3D.BottomPanel) || UI.WasPressed(WidgetIds.TimelineTrack) || UI.WasPressed(WidgetIds.TimelineRuler) ||
            UI.WasPressed(WidgetIds.TimelineSummary) || UI.WasPressed(WidgetIds.TimelineBone);
        if (!pressed || track.Width <= 0) return;
        var at = XToFrame(mouse.X, track, clip);
        var summary = UI.GetElementWorldRect(WidgetIds.TimelineSummary).Contains(mouse);
        var bone = UI.GetElementWorldRect(WidgetIds.TimelineBone).Contains(mouse);
        if ((summary || bone) && DiamondAt(clip, track, mouse.X, summary) is { } hit)
        {
            _animDiamond = (hit, summary);
            _timelineDrag = TimelineDrag.Diamond;
            _dragSummary = summary;
            _dragFrom = _dragTo = hit;
            return;
        }
        if (summary || bone) _animDiamond = null;
        if (!track.Contains(mouse) && !summary && !bone) return;
        _timelineDrag = TimelineDrag.Scrub;
        SetAnimFrame(at);
    }

    // The diamond on a row nearest the pointer, within DiamondPickPixels.
    private int? DiamondAt(MeshPoseClip clip, Rect track, float x, bool summary)
    {
        var edits = SavedEdits(clip);
        var frames = summary ? edits.Frames() : _animBone != null ? edits.Frames(_animBone) : [];
        var width = MathF.Max(1f, track.Width - 2 * TimelinePad);
        int? best = null;
        var bestDistance = DiamondPickPixels;
        foreach (var f in frames)
        {
            var d = MathF.Abs(track.X + TimelinePad + FrameToX(f, clip.EndFrame, width) - x);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = f;
            }
        }
        return best;
    }

    private void EndTimelineDrag(bool commit)
    {
        var drag = _timelineDrag;
        _timelineDrag = TimelineDrag.None;
        if (drag != TimelineDrag.Diamond) return;
        _previewEdits = null;
        _pose.Invalidate();
        if (commit && _dragTo != _dragFrom) Retime(_dragSummary, _dragFrom, _dragTo);
    }

    // ---- inspector ----

    // The selected bone's edit on the frame shown: its rotation (degrees) and move (metres)
    // offsets, as the curves have them there; a change keys the frame (one undo step a drag).
    // Then the clip's edits in a line. The bones and clips themselves are the outliner's.
    private void AnimateInspectorUI()
    {
        if (IsRestEdit)
        {
            RestInspectorUI();
            return;
        }
        using (EditorInspector.BeginSection("ANIMATE"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            var clip = _pose.Clip;
            if (IsVariant && clip is { IsTake: false }) ClipLayerNoteUI(clip);
            using (EditorInspector.BeginProperty("Bone"))
                UI.Text(_animBone ?? "none (pick one)", _animBone != null ? primary : secondary);
            if (clip != null && _animBone != null)
            {
                var frame = AnimFrame;
                var edits = SavedEdits(clip);
                var bone = edits.Find(_animBone);
                var (offsetRotation, offsetMove) = bone?.Offset(frame, clip.Sampler.PeriodFor(_pose.Loops(clip))) ?? (Quaternion.Identity, Vector3.Zero);
                var rotation = edits.Key(_animBone, AnimChannel.Rotation, frame)?.Value ??
                    RigImporter.ToEulerXyz(offsetRotation, NearEuler(edits, _animBone, frame));
                var move = edits.Key(_animBone, AnimChannel.Translation, frame)?.Value ?? offsetMove;
                using (UI.BeginEnabled(!_pose.Playing && ClipEditsRefusal() == null))
                {
                    KeyFieldUI(clip, edits, frame, AnimChannel.Rotation, "Rotate", WidgetIds.AnimRotation, rotation, 1f, 0.1f, "0.#");
                    KeyFieldUI(clip, SavedEdits(clip), frame, AnimChannel.Translation, "Move", WidgetIds.AnimMove, move, 0.01f, 0.001f, "0.###");
                }
            }
            if (clip != null)
            {
                var edits = SavedEdits(clip);
                using (EditorInspector.BeginProperty("Edits"))
                    UI.Text(edits.IsEmpty ? "none" : string.Create(CultureInfo.InvariantCulture,
                        $"{edits.KeyCount} keys on {edits.Bones.Count} bones{(_pose.EditsOn ? "" : ", hidden (C)")}"), secondary);
            }
        }
    }

    // One channel's key on the frame as a vector field; keyed now: the label's in the key colour.
    private void KeyFieldUI(MeshPoseClip clip, AnimEdits edits, int frame, AnimChannel channel, string label,
        WidgetId id, Vector3 value, float step, float fineStep, string format)
    {
        var keyed = edits.HasKey(_animBone!, channel, frame);
        using (EditorInspector.BeginProperty(label))
        {
            // The undo step is taken where the change starts (Vector3Field), the keys set without one.
            var changed = EditorInspector.Vector3Field(id, value, _document, step, fineStep, format: format);
            if (changed != value)
            {
                var next = edits.WithKey(_animBone!, channel, frame, changed);
                if (!next.SameAs(edits))
                    CommitEdits(clip, next, $"{label.ToLowerInvariant()} key on {_animBone} at {frame}", record: false);
            }
        }
        EditorInspector.Tooltip(id, keyed
            ? $"{label} on this frame (keyed): drag or type to change the key"
            : $"{label} on this frame (between keys): a change keys the frame");
    }

    // ---- script verb ----

    private const string PoseUsage = "meshpose: mode [on|off] | clip <name> | bone <name>|none | frame <f> | step <n> | next | prev | " +
        "rotate <deg> [axis x|y|z] | move <m> [axis x|y|z] | zero r|t | select summary|bone <f> | select none | delete | retime <from> <to> [all] | " +
        "edits on|off|toggle | play | pause | info | where <bone> | write <clip> <file> | remember | copy | paste | " +
        "expect same | expect key <bone> r|t <f> [x y z [tol]] | expect clipboard none|<bone,..>|all [keys] | " +
        "expect nokey <bone> <f> [r|t] | expect frames <f,..|none> [bone] | expect bone <name>|none | expect frame <f> | expect edits on|off | " +
        "expect keyed <bone,..|none> | expect head <bone> x y z [tol] | expect mode on|off | expect modified|unmodified";

    private static string? RunPoseVerb(string[] args)
    {
        if (AnimEditor("meshpose", out var error) is not { } editor) return error;
        if (args.Length < 2) return PoseUsage;
        editor.SyncPose();
        var verb = args[1].ToLowerInvariant();
        if (IsAnimCopyVerb(verb, args)) return editor.RunAnimCopyVerb(verb, args);
        if (verb == "expect") return editor.ExpectPose(args);
        if (verb == "info")
        {
            Log.Info("meshpose: " + editor.AnimateText());
            return null;
        }
        if (verb == "where" && args.Length > 2)
        {
            editor._pose.Evaluate();
            var joint = editor._pose.Rig?.FindJoint(editor.ResolveBone(args[2]) ?? args[2]) ?? -1;
            if (joint < 0) return $"meshpose: no bone `{args[2]}`";
            var head = editor._pose.Head(joint);
            var pixel = View3D.ProjectSegment(editor.View.ViewProjection, editor.View.TargetPixels, head, editor._pose.Tail(joint), out var a, out var b) ? (a + b) * 0.5f : Vector2.Zero;
            Log.Info(string.Create(CultureInfo.InvariantCulture, $"meshpose: {args[2]} head {Vec(head)} tail {Vec(editor._pose.Tail(joint))}, view pixel of its middle {pixel.X:0},{pixel.Y:0}"));
            return null;
        }
        if (verb == "mode")
        {
            var on = args.Length < 3 || args[2] is "on" or "1" or "true";
            if (on)
            {
                var entered = editor.EnterAnimate();
                InsertKitVerbFrames();
                return entered ? null : "meshpose: Animate mode can't be had (no rig or no clip)";
            }
            if (editor._animating) editor.SetModes(editor._document.Selection.Modes);
            return null;
        }
        if (verb == "write" && args.Length > 3)
        {
            var clip = editor._pose.Clips.FirstOrDefault(c => c.Name == args[2]);
            if (clip == null) return $"meshpose: no clip `{args[2]}`";
            // A variant's clip: its layer's text (a new layer's as its first save writes it).
            var change = editor._document.ChangedClipFiles().Find(c => c.Clip == clip.Name);
            if (change.Path != null)
            {
                File.WriteAllText(args[3], change.Text);
                return null;
            }
            var text = File.ReadAllText(clip.Path);
            File.WriteAllText(args[3], AnimFile.WithEdits(text, editor.SavedEdits(clip), clip.Path));
            return null;
        }
        if (verb == "remember")
        {
            editor._pose.Evaluate();
            editor._remembered = (editor._pose.Local.ToArray(), (Vector3[])editor._pose.Positions.Clone(),
                editor._pose.Clips.ToDictionary(c => c.Name, editor.SavedEdits), editor._document.IsModified);
            return null;
        }
        if (verb == "edits" && args.Length > 2)
        {
            var on = args[2] switch { "on" or "1" => true, "off" or "0" => false, _ => !editor._pose.EditsOn };
            if (on != editor._pose.EditsOn) editor.ToggleCompare();
            return null;
        }
        if (!editor._animating) return "meshpose: not in Animate mode (meshpose mode on)";
        switch (verb)
        {
            case "clip" when args.Length > 2:
            {
                var clip = editor._pose.FindClip(args[2]);
                if (clip < 0) return $"meshpose: no clip `{args[2]}` ({editor.ClipNames()})";
                editor.ChooseClip(clip, play: false);
                editor._animDiamond = null;
                return null;
            }
            case "bone" when args.Length > 2:
                return editor.SelectAnimBone(args[2] is "none" or "-" ? null : args[2]) ? null : $"meshpose: no bone `{args[2]}`";
            case "frame" when args.Length > 2:
                return editor.SetAnimFrame(Float(args[2])) ? null : "meshpose: no clip";
            case "step" when args.Length > 2:
                if (!int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return $"meshpose: '{args[2]}' is not a number of frames";
                editor.StepFrame(n);
                return null;
            case "next":
                editor.JumpEdit(1);
                return null;
            case "prev" or "previous":
                editor.JumpEdit(-1);
                return null;
            case "rotate" or "r":
                return editor.RunPoseTransform(View3DTransformMode.Rotate, args);
            case "move" or "grab" or "g":
                return editor.RunPoseTransform(View3DTransformMode.Translate, args);
            case "zero" when args.Length > 2:
                editor.ZeroKey(args[2].StartsWith('t') ? AnimChannel.Translation : AnimChannel.Rotation);
                return null;
            case "select" when args.Length > 2 && args[2] == "none":
                editor._animDiamond = null;
                return null;
            case "select" when args.Length > 3:
                editor._animDiamond = (Int(args[3]), args[2].StartsWith('s'));
                return null;
            case "delete":
                editor.DeleteDiamond();
                return null;
            case "retime" when args.Length > 3:
                editor.Retime(args.Length > 4 && args[4] == "all", Int(args[2]), Int(args[3]));
                return null;
            case "play":
                if (!editor._pose.Playing) editor.TogglePlay();
                return null;
            case "pause":
                if (editor._pose.Playing) editor.TogglePlay();
                return null;
        }
        return PoseUsage;
    }

    private string? RunPoseTransform(View3DTransformMode mode, string[] args)
    {
        if (View.IsTransforming) return "meshpose: a transform is running";
        float? value = null;
        var axis = -1;
        for (var i = 2; i < args.Length; i++)
        {
            if (args[i].Equals("axis", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                axis = args[++i].ToLowerInvariant() switch { "x" => 0, "y" => 1, "z" => 2, _ => -2 };
                if (axis < -1) return $"meshpose: unknown axis '{args[i]}' (x|y|z)";
            }
            else if (value == null && float.TryParse(args[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                value = v;
            else
                return $"meshpose: unexpected '{args[i]}'";
        }
        if (value == null) return $"meshpose: {args[1]} needs a value";
        if (!View.Transform.Run(this, mode, axis, value.Value)) return "meshpose: no bone selected (meshpose bone <name>)";
        Log.Info($"meshpose: {View.Transform.LastText}; {_lastAnim}");
        return null;
    }

    private string? ExpectPose(string[] args)
    {
        if (args.Length < 3) return PoseUsage;
        var clip = _pose.Clip;
        var edits = clip != null ? SavedEdits(clip) : AnimEdits.Empty;
        switch (args[2].ToLowerInvariant())
        {
            case "same":
            {
                if (_remembered is not { } r) return "meshpose: nothing remembered (meshpose remember)";
                _pose.Evaluate();
                var local = _pose.Local;
                if (local.Length != r.Local.Length) return "meshpose: the rig changed";
                for (var j = 0; j < local.Length; j++)
                    if (!local[j].Equals(r.Local[j]))
                        return $"meshpose: joint {j} ({_pose.Rig?.BoneNames[j]}) is {local[j].Translation} {local[j].Rotation}, was {r.Local[j].Translation} {r.Local[j].Rotation}";
                var positions = _pose.Positions;
                for (var v = 0; v < positions.Length && v < r.Positions.Length; v++)
                    if (positions[v] != r.Positions[v]) return $"meshpose: vertex {v} at {Vec(positions[v])}, was {Vec(r.Positions[v])}";
                foreach (var c in _pose.Clips)
                    if (r.Edits.TryGetValue(c.Name, out var was) && !SavedEdits(c).SameAs(was))
                        return $"meshpose: clip {c.Name}'s edits differ ({SavedEdits(c).KeyCount} keys, were {was.KeyCount})";
                return null;
            }
            case "key" when args.Length > 5:
            {
                var bone = ResolveBone(args[3]) ?? args[3];
                var channel = args[4].StartsWith('t') ? AnimChannel.Translation : AnimChannel.Rotation;
                var key = edits.Key(bone, channel, Int(args[5]));
                if (key == null) return $"meshpose: expected a {args[4]} key on {bone} at {args[5]} ({EditsText(edits)})";
                if (args.Length > 8)
                {
                    var want = new Vector3(Float(args[6]), Float(args[7]), Float(args[8]));
                    var tolerance = args.Length > 9 ? Float(args[9]) : 1e-3f;
                    if (Vector3.Distance(want, key.Value.Value) > tolerance) return $"meshpose: {bone}'s {args[4]} key at {args[5]} is {Vec(key.Value.Value)}, expected {Vec(want)}";
                }
                return null;
            }
            case "nokey" when args.Length > 4:
            {
                var bone = ResolveBone(args[3]) ?? args[3];
                var frame = Int(args[4]);
                var channels = args.Length > 5 ? [args[5].StartsWith('t') ? AnimChannel.Translation : AnimChannel.Rotation]
                    : (AnimChannel[])[AnimChannel.Rotation, AnimChannel.Translation];
                foreach (var channel in channels)
                    if (edits.HasKey(bone, channel, frame)) return $"meshpose: expected no {channel} key on {bone} at {frame} ({EditsText(edits)})";
                return null;
            }
            case "frames" when args.Length > 3:
            {
                var have = args.Length > 4 ? edits.Frames(ResolveBone(args[4]) ?? args[4]) : edits.Frames();
                var want = args[3] == "none" ? "" : args[3];
                var text = string.Join(",", have);
                return text == want ? null : $"meshpose: expected edit frames {args[3]}, are {(text.Length == 0 ? "none" : text)}";
            }
            case "bone" when args.Length > 3:
            {
                var want = args[3] == "none" ? null : ResolveBone(args[3]) ?? args[3];
                return want == _animBone ? null : $"meshpose: expected bone {args[3]}, is {_animBone ?? "none"}";
            }
            case "frame" when args.Length > 3:
                return MathF.Abs(_pose.Frame - Float(args[3])) <= 1e-4f ? null : $"meshpose: expected frame {args[3]}, is {_pose.Frame}";
            case "edits" when args.Length > 3:
                return _pose.EditsOn == (args[3] is "on" or "1") ? null : $"meshpose: expected edits {args[3]}, are {(_pose.EditsOn ? "on" : "off")}";
            case "keyed" when args.Length > 3:
            {
                var have = clip == null ? "" : string.Join(",", ShownEdits(clip).BonesAt(AnimFrame).Order(StringComparer.Ordinal));
                var want = args[3] == "none" ? "" : string.Join(",", args[3].Split(',').Select(b => ResolveBone(b) ?? b).Order(StringComparer.Ordinal));
                return have == want ? null : $"meshpose: expected keyed {args[3]}, are {(have.Length == 0 ? "none" : have)}";
            }
            case "head" when args.Length > 6:
            {
                _pose.Evaluate();
                var joint = _pose.Rig?.FindJoint(ResolveBone(args[3]) ?? args[3]) ?? -1;
                if (joint < 0) return $"meshpose: no bone `{args[3]}`";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-4f;
                var head = _pose.Head(joint);
                return Vector3.Distance(head, want) <= tolerance ? null : $"meshpose: expected {args[3]}'s head at {Vec(want)}, is at {Vec(head)}";
            }
            case "mode" when args.Length > 3:
                return _animating == (args[3] is "on" or "1") ? null : $"meshpose: expected mode {args[3]} ({ModeText()})";
            case "modified":
                return _document.IsModified ? null : "meshpose: expected the document modified";
            case "unmodified":
                return !_document.IsModified ? null : "meshpose: expected the document unmodified";
        }
        return PoseUsage;
    }

    private static string EditsText(AnimEdits edits)
    {
        if (edits.IsEmpty) return "no edits";
        var text = new StringBuilder();
        foreach (var bone in edits.Bones)
        {
            if (text.Length > 0) text.Append("; ");
            text.Append(bone.Name).Append(':');
            foreach (var key in bone.Rotation) text.Append(CultureInfo.InvariantCulture, $" r{key.Frame}");
            foreach (var key in bone.Translation) text.Append(CultureInfo.InvariantCulture, $" t{key.Frame}");
        }
        return text.ToString();
    }

    private string AnimateText()
    {
        var clip = _pose.Clip;
        var edits = clip != null ? SavedEdits(clip) : AnimEdits.Empty;
        var changed = _document.ChangedClipFiles().Count;
        return string.Create(CultureInfo.InvariantCulture,
            $"{(_animating ? "animate" : ModeName(CurrentMode))}, clip {clip?.Name ?? "none"} ({(clip != null && _pose.Loops(clip) ? "loops" : "holds")}), frame {_pose.Frame:0.##}, " +
            $"bone {_animBone ?? "none"}, diamond {(_animDiamond is { } d ? $"{(d.Summary ? "summary" : "bone")} {d.Frame}" : "none")}, edits {(_pose.EditsOn ? "on" : "off")}, " +
            $"{EditsText(edits)}; keyed here {string.Join(",", edits.BonesAt(AnimFrame))}; last: {_lastAnim}; clips with unsaved edits {changed}; " +
            $"document {(_document.IsModified ? "modified" : "not modified")}, undo {(Undo.CanUndo ? "yes" : "no")}, redo {(Undo.CanRedo ? "yes" : "no")}");
    }
}
