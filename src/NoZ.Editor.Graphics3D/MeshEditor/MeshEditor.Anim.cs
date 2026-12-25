//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged `.mesh` in the mesh editor (SkinnedMeshDocument; docs/MeshFormat.md, "Rig"):
//  its bones over the view and its clips played on the mesh, with no rigging or animating tools.
//
//    bones       the rig as Cascadeur's joint dots, joined joint to joint (MeshBoneOverlay), in front of the
//                mesh by default (Blender's In Front: the CLIP section's *Bones in front*, shown
//                only while the bones are; `meshrig infront off` depth-tests them, a setting
//                shared by the mesh editors this session).
//                One switch, _showBones, is the only thing deciding whether they draw, in every
//                mode (View, 1 / 2 / 3, 4, 5, 6, 7 and Ragdoll's Play): the toolbar's bone button
//                (right side, a rigged mesh only), the outliner's SKELETON eye, `meshrig
//                show|hide` and `meshoutliner show|hide skeleton` all set it, and both controls
//                show it. On for a rigged mesh at first (the bones say at a glance what moves
//                what). The one rule a mode adds: entering Animate (6) or Ragdoll (7) turns it on
//                (MeshEditorModes.ShowsBonesOnEntry: a bone is what they edit); no mode turns it
//                off, and the person's toggle holds until the next such entry. Bones that don't
//                draw can't be picked in the view: Animate's click picks nothing (the bone stays
//                selected), Ragdoll's picks the bodies alone (they are its own overlay and stay),
//                weight paint's Ctrl+click samples the mesh; the outliner's bone rows choose the
//                bone in 5 / 6 / 7 as ever. Per document, remembered for the editor session with
//                the outliner (a remembered document opens as it was left, in 6 or 7 too); no
//                key (Blender has none). `meshrig expect drawn|notdrawn` checks what the last
//                frame drew (and that the switch agrees).
//    animation   the inspector's ANIMATION section: the clips the mesh lists (name, duration,
//                source frames, markers; a click plays one), play / pause, loop, Rest, a scrub
//                slider in the clip's own frames with its markers as ticks, and a readout
//                (`frame 12.0 / 22  0.50 s  marker contact`), and while the clip has edits (Animate
//                mode's, MeshEditor.AnimEdit.cs) a Show edits toggle: off shows the generated
//                clip alone, to compare (C, the `Compare Edits` command, `meshpose edits on|off`).
//                The loop button is the chosen clip's `loop` flag (the `.anim` header,
//                docs/MeshFormat.md): playback loops
//                when it is set and plays once when it isn't, and an edit's curve wraps round a
//                looping clip's end. Setting it is one undo step; Ctrl+S writes only that header
//                line of the clip's file (MeshDocument.ChangedClipFiles). A variant's (a
//                kit's, an item's) clips of its parent's, adjusted ones too (a layer loops as
//                the clip under it; its file never has a loop line), are the parent's; a clip
//                of its own keeps its own flag in its file. For the parent's the button (and the
//                outliner's clip-row toggle, the verb) sets the flag on the parent's document
//                (MeshDocument.ClipOwner, up a chain of variants), as a step of this
//                editor's undo (Undo.RecordOn) that marks the parent modified, not the variant;
//                Ctrl+S saves the parent, which writes the header line. Every variant of that
//                parent plays with the parent document's flag, unsaved included; with no parent
//                document in the project the button is greyed and the verb refuses. A take
//                (<staging_path>/mocap) has no flag to set. The clips are MeshPose's:
//                baked by the export's own RigImporter at the .meta's animation_rate, baked
//                again on the document's export (Project.OnExported) or when a clip file changes
//                on disk (polled twice a second: with export off nothing exports).
//    pose view   choosing, playing or scrubbing a clip shows the mesh posed: MeshPose skins
//                the source vertices on the CPU with the runtime's own maths (SkinnedMesh.
//                ComputeSkin, the baked clip sampled as the game samples it) and the positions go
//                through the same preview paths G / R / S use (MeshEditSurface.SetPositions:
//                normals and n-gons again, so every shading follows; MeshEditOverlay.SetPositions
//                for Wireframe's edges, pushed only while Wireframe shows them); the bones follow.
//    shown clip  one per document: the clip, its frame, playing or paused (or rest). Only the
//                person changes it (a clip or Rest in the outliner, the CLIP section, Space /
//                Escape, the verbs); it is kept across the modes and in the editor session's
//                memory (MeshEditor.View.cs). Each mode shows it or shows rest
//                (MeshEditorModes.ShowsPose, HoldPose): View, UV paint, weight paint and Animate
//                show it (the brushes see the posed surface); the select modes (1 / 2 / 3: G / R /
//                S, the operators and the knife work on rest positions) and Ragdoll (bodies on the
//                rest bones) show rest with the clip held: its clock stops, the CLIP section says
//                "At rest while editing" with the frame and play greyed, the outliner keeps it
//                highlighted, and the next mode that shows it shows it again at its frame,
//                playing again if it was. Space plays / pauses (View3DAction.PosePlay), Escape or
//                Rest goes back to rest (PoseRest), which puts the source's own positions back
//                bit for bit. Nothing about the clip shown is an undo step or saved; an undo or
//                redo while posed shows the state undone to, posed.
//    reuse       a weight edit (weight paint, MeshEditor.Weight.cs) updates the rig in place
//                (Rig.UpdateVertex), then RefreshPoseVertex(v) re-skins that vertex and the
//                preview shows it on the next frame.
//
//  Script verbs (agents, tests; screenshots use `meshanim frame` so they are deterministic):
//    meshrig show|hide | infront on|off | info | expect bones <n> | expect head <bone> x y z [tol]
//        (the head where the view shows it: posed at the current frame, else at rest)
//    meshrig hover button            the mouse onto the toolbar's bone button (then `click`)
//    meshrig expect drawn|notdrawn   whether the last frame drew the bones (a frame after a change:
//        `frames 1`); fails too when the switch the controls show disagrees with it
//    meshanim list | play [<clip>] [once] | pause | loop on|off [<clip>] | rootspeed <m/s> [<clip>] | measure [<clip>] | direction <way> [<clip>] | frame <f> [<clip>] | time <s> [<clip>] | rest | info |
//        expect clip <name> | expect frame <f> [tol] | expect playing|paused|bind (or rest) | expect loop on|off [<clip>] |
//        expect rootspeed <m/s> [<clip>] [tol] | expect measured <m/s> <way> [<clip>] [tol] | expect scroll <x> <z> [tol]
//        (the clip's root_speed, its feet's measured ground speed and the grid, MeshEditor.Ground.cs)
//        (in a mode that holds rest they set the clip shown, which shows in the next mode that can)
//        (play ... once plays that playback once whatever the clip's flag says; loop on|off sets
//        the flag, as the button does: one undo step, saved with Ctrl+S; in a variant or kit
//        the parent's clip, on the parent's document)
//        (expect rest also checks the surface and overlay show the source's own positions and
//        the rest normals, bit for bit; it passes in a mode that holds the clip at rest too)
//    meshanim expect shown <clip>|none [playing|paused]   the clip shown, whether or not the mode
//        shows it (none: rest chosen), and whether it plays when shown | expect held (a mode that
//        shows rest holds the clip shown) | expect frame <f> is the clip shown's frame, held or not
//

using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private const double ClipPollSeconds = 0.5;

    // Shared by the mesh editors this session (never saved); the bones' and sockets' eyes are
    // each document's (MeshEditor.Outliner.cs).
    private static bool _bonesInFront = true;

    private readonly MeshPose _pose = new();
    private readonly MeshBoneOverlay _bones = new();
    private readonly MeshSocketOverlay _socketOverlay = new();
    private readonly MeshPropPreview _propPreview = new();
    private float _animationRate = MeshImportOptions.DefaultAnimationRate;
    private DateTime _metaWriteTime;
    private int _poseExports;
    private double _nextClipPoll;
    // What the surface and the overlay were last given (pose revisions; -1: rest).
    private int _surfacePose = -1;
    private int _overlayPose = -1;
    private int _surfacePoseRebuilds = -1;
    private MeshTopology? _overlayPoseTopology;
    // The surface's normals at rest when pose view began (expect rest compares them).
    private Vector3[] _restNormals = [];
    private int _restNormalsRebuilds = -1;
    // Per-frame cost of a pose change (evaluate + surface + overlay), last and the worst.
    private double _poseFrameMs, _poseFrameMaxMs, _poseSurfaceMs;
    private int _poseFrames;
    private bool _reskinnedSurface, _reskinnedOverlay;
    // Whether the last frame drew the bones (`meshrig expect drawn|notdrawn`).
    private bool _bonesDrawn;

    internal bool IsPoseView => _pose.Posed;
    private bool IsRigged => _document.Source.IsRigged;
    internal MeshPose Pose => _pose;

    public override bool RunInBackground => _pose.Playing || IsLive;
    public override PowerMode PowerMode => _pose.Playing || IsLive ? PowerMode.Performance : PowerMode.Balanced;

    private Command[] AnimCommands() =>
    [
        new("Toggle Bones", ToggleBones),
        new("Play / Pause Clip", TogglePlay),
        new("Bind Pose", GoRest),
    ];

    private void ToggleBones() => _showBones = !_showBones;

    // The toolbar's bone button (a rigged mesh only), the same switch as the outliner's eye.
    private View3DToolbarItem[] BonesItems() => _document.Source.IsRigged
        ?
        [
            new(WidgetIds.BonesToggle, EditorAssets.Sprites.IconBone, "Bones")
            {
                OnPress = ToggleBones,
                IsSelected = () => _showBones,
                Tooltip = "Show / hide the bones (Animate and Ragdoll show them when entered)",
            },
        ]
        : [];

    // Entering a mode: Animate and Ragdoll turn the bones on (MeshEditorModes.ShowsBonesOnEntry).
    private void ShowBonesOnEntry(MeshEditorMode mode)
    {
        if (MeshEditorModes.ShowsBonesOnEntry(mode)) _showBones = true;
    }

    // ---- pose state ----

    // A clip shown (chosen, played, scrubbed) where the mode shows it: a transform, the knife, a
    // drag, a stroke or a pick running gives way (nothing it did stays). Where the mode holds rest
    // nothing on screen changes: nothing ends.
    private void EnterPose()
    {
        HoldPose();
        if (_pose.Held) return;
        if (View.IsTransforming) View.Transform.Cancel();
        if (View.IsModal) View.CancelModal();
        MeshEntityPanel.StopDrag();
        EndStroke();
        EndWeightStroke();
        CancelPicks();
        _pressButton = InputCode.None;
        _boxing = false;
    }

    // The mode's rule (MeshEditorModes.ShowsPose): a mode that edits at rest holds the clip shown
    // (rest shows; the clip, its frame and its playback kept), one that can use it shows it again.
    private void HoldPose()
    {
        if (!_pose.Hold(IsRigged && !MeshEditorModes.ShowsPose(CurrentMode))) return;
        if (_pose.Held) ShowRest();
    }

    // The rest normals as the surface shows them (at rest: nothing pushed yet), for `expect rest`.
    private void NoteRestNormals()
    {
        if (_surfacePose >= 0 || _surface.CornerCount == 0 || _restNormalsRebuilds == _surface.Rebuilds) return;
        if (_restNormals.Length != _surface.CornerCount) _restNormals = new Vector3[_surface.CornerCount];
        for (var c = 0; c < _restNormals.Length; c++) _restNormals[c] = _surface.CornerNormal(c);
        _restNormalsRebuilds = _surface.Rebuilds;
    }

    private bool ChooseClip(int clip, bool play)
    {
        SyncPose();
        if (!_pose.Choose(clip, play)) return false;
        EnterPose();
        return true;
    }

    private void TogglePlay()
    {
        SyncPose();
        _pose.Once = false;
        if (_pose.Playing)
        {
            _pose.Pause();
            // Animate edits on whole frames: a pause lands on one.
            if (_animating) _pose.SetFrame(AnimFrame);
        }
        else if (_pose.Clip != null)
        {
            EnterPose();
            _pose.Play();
        }
        else ChooseClip(0, play: true);
    }

    private bool SetPoseFrame(float frame)
    {
        SyncPose();
        if (_pose.Clip == null && !_pose.Choose(0, play: false)) return false;
        EnterPose();
        return _pose.SetFrame(frame);
    }

    private bool SetPoseTime(float seconds)
    {
        SyncPose();
        if (_pose.Clip == null && !_pose.Choose(0, play: false)) return false;
        EnterPose();
        return _pose.SetTime(seconds);
    }

    // Rest, the person's choice (the outliner's Rest, Escape, `meshanim rest`): no clip shown.
    private void GoRest()
    {
        _bindPoseChosen = true;
        // Animate goes to rest editing the rig (MeshEditor.Rest.cs).
        if (_animating && !IsViewing)
        {
            EnterRestEdit();
            return;
        }
        _pose.Rest();
        ShowRest();
    }

    // The source's own positions in the surface and the overlay, exactly (rest chosen, or held).
    private void ShowRest()
    {
        if (_surfacePose >= 0) _surface.ResetPositions();
        if (_overlayPose >= 0) _overlay.ResetPositions();
        _surfacePose = _overlayPose = -1;
    }

    // A weight edit's re-skin (after Rig.UpdateVertex on the document's rig): shown on
    // the next frame.
    internal void RefreshPoseVertex(int vertex)
    {
        _pose.Reskin(vertex);
        _poseReskins++;
        _reskinnedSurface = _reskinnedOverlay = _pose.Posed;
    }

    // The rig and clips for the document as it is (the rate from the .meta, read again when it
    // changes; clips again on an export or a changed clip file).
    private void SyncPose()
    {
        if (!IsRigged)
        {
            if (_pose.Shown) GoRest();
            return;
        }
        HoldPose();
        var now = Time.TotalTime;
        var poll = now >= _nextClipPoll;
        if (poll)
        {
            _nextClipPoll = now + ClipPollSeconds;
            var metaPath = _document.Path + ".meta";
            var written = File.Exists(metaPath) ? File.GetLastWriteTimeUtc(metaPath) : DateTime.MinValue;
            if (written != _metaWriteTime)
            {
                _metaWriteTime = written;
                _animationRate = MeshImportOptions.FromMeta(PropertySet.LoadFile(metaPath) ?? new PropertySet()).AnimationRate;
            }
        }
        _pose.SetTakesFolder(TakesFolder);
        _pose.Sync(_document.Source, _document.Rig, _document.RigError, _animationRate);
        if (_poseExports != _exports)
        {
            _poseExports = _exports;
            _pose.Rebake();
        }
        else if (poll && _pose.RefreshIfChanged())
            Log.Info($"meshanim: clips read again ({_pose.Clips.Count}, {_pose.LastBakeMs:0.#} ms)");
        // A prop's clip edited in its own (nested) editor, saved or not: read again.
        if ((poll || _propClipsStale) && _pose.RefreshPropClips())
            Log.Info($"meshanim: props' clips read again ({_pose.PropClips.Count})");
        _propClipsStale = false;
        if (!_pose.Posed && (_surfacePose >= 0 || _overlayPose >= 0)) ShowRest();
    }

    // Before the surface and the overlay prepare: the frame's pose, pushed where it changed.
    private void UpdatePose(bool wireframe)
    {
        if (!IsRigged) return;
        SyncPose();
        UpdateLive();
        _pose.Advance(Time.DeltaTime);
        UpdateGround();
        PushPose(wireframe);
    }

    // The pose evaluated and pushed to the surface (and the overlay's edges where they show)
    // where it changed; a pose gone back to rest puts the source's own positions back.
    private void PushPose(bool wireframe)
    {
        if (!_pose.Posed && (_surfacePose >= 0 || _overlayPose >= 0)) ShowRest();
        if (!_pose.Posed && !_showBones && !_showSockets && !_animating && !_ragdolling) return;
        var clock = Stopwatch.StartNew();
        _pose.Evaluate();
        if (!_pose.Posed) return;
        var changed = false;
        if (_surfacePose != _pose.Revision || _reskinnedSurface)
        {
            NoteRestNormals();
            _reskinnedSurface = false;
            _surface.SetPositions(_pose.Positions, _pose.Rig, _pose.World);
            _surfacePose = _pose.Revision;
            changed = true;
        }
        if (wireframe && (_overlayPose != _pose.Revision || _reskinnedOverlay))
        {
            _reskinnedOverlay = false;
            _overlay.SetPositions(_pose.Positions);
            _overlayPose = _pose.Revision;
            changed = true;
        }
        if (changed) _poseFrameMs = clock.Elapsed.TotalMilliseconds;
    }

    // After the surface and the overlay prepared: one that was made again (a new Source, the
    // palette) dropped the pose; push it again (the caller prepares again). True when it did.
    private bool RepushPose(bool wireframe)
    {
        if (!_pose.Posed) return false;
        var again = false;
        if (_surface.Rebuilds != _surfacePoseRebuilds)
        {
            if (_surfacePoseRebuilds >= 0)
            {
                _surface.SetPositions(_pose.Positions, _pose.Rig, _pose.World);
                again = true;
            }
            _surfacePoseRebuilds = _surface.Rebuilds;
        }
        if (wireframe && !ReferenceEquals(_overlay.Topology, _overlayPoseTopology))
        {
            if (_overlayPoseTopology != null)
            {
                _overlay.SetPositions(_pose.Positions);
                again = true;
            }
            _overlayPoseTopology = _overlay.Topology;
        }
        return again;
    }

    private void NotePoseFrame(double surfaceMs)
    {
        if (_poseFrameMs <= 0) return;
        _poseSurfaceMs = surfaceMs;
        var total = _poseFrameMs + surfaceMs;
        _poseFrameMaxMs = _poseFrames == 0 ? total : Math.Max(_poseFrameMaxMs, total);
        _poseFrames++;
        _poseFrameMs = 0;
    }

    // The bones (the one switch, _showBones, in every mode) and the sockets (their own eye), a
    // hidden prop's left out.
    private void DrawBones()
    {
        var rig = IsRigged ? _pose.Rig : null;
        // Ragdoll's Play: the bones where the simulation has them (revisions apart from the pose's).
        ReadOnlySpan<Matrix4x4> playWorld = default;
        var playRevision = 0;
        var playing = rig != null && RagdollPlayWorld(out playWorld, out playRevision);
        _bonesDrawn = false;
        if (rig != null && _showBones)
        {
            var (keyed, keyedRevision) = KeyedJoints();
            var hidden = HiddenJoints(rig, out var hiddenRevision);
            if (playing)
                _bones.Prepare(rig, playWorld, (1 << 30) + playRevision, ActiveJoint(), keyed, keyedRevision, hidden, hiddenRevision);
            // A rest edit running: the rig as it would leave it (MeshEditor.Rest.cs).
            else if (RestPreviewWorld(out var restWorld, out var restRevision, out _))
                _bones.Prepare(rig, restWorld, restRevision, ActiveJoint(), keyed, keyedRevision, hidden, hiddenRevision);
            else
                _bones.Prepare(rig, _pose.World, _pose.Evaluated, ActiveJoint(), keyed, keyedRevision, hidden, hiddenRevision);
            _bones.Draw(View, _bonesInFront);
            _bonesDrawn = _bones.SegmentCount > 0;
        }
        if (_showSockets) DrawSockets(rig, playing ? playWorld : default, playRevision);
    }

    // The props (MeshFile.Props.cs) where the pose (or Ragdoll's Play) puts them, in the view's
    // shading; shown whether or not the bones are.
    private void DrawProps()
    {
        if (!PrepareProps()) return;
        _propPreview.Draw(View, PropsHiddenNow());
    }

    // The props placed by this frame's pose (each prop again only when the pose changed): before
    // they are drawn, or before the view draws when something needs them first (a kit's
    // selection outline, MeshEditor.KitParts.cs).
    private bool PrepareProps()
    {
        var source = _document.Source;
        if (source.PropBindings.Count == 0 || !IsRigged || _pose.Rig == null) return false;
        if (RagdollPlayWorld(out var playWorld, out var playRevision))
            _propPreview.Prepare(source, _pose.Rig, playWorld, (1 << 30) + playRevision);
        else if (RestPreviewWorld(out var restWorld, out var restRevision, out var restSource))
            _propPreview.Prepare(restSource, _pose.Rig, restWorld, restRevision);
        else
            _propPreview.Prepare(source, _pose.Rig, _pose.World, _pose.Evaluated);
        return true;
    }

    // The sockets where the pose (or Ragdoll's Play) puts them; a static mesh's in model space.
    private void DrawSockets(Rig? rig, ReadOnlySpan<Matrix4x4> playWorld, int playRevision)
    {
        var source = _document.Source;
        // A rest edit running: its sockets where it would leave them (MeshEditor.Rest.cs).
        if (playWorld.Length == 0 && rig != null && RestPreviewWorld(out var restWorld, out var restRevision, out var restSource))
        {
            source = restSource;
            playWorld = restWorld;
            playRevision = restRevision - (1 << 30);
        }
        if (source.Sockets.Count == 0) return;
        var hidden = HiddenSockets(source.Sockets, out var hiddenRevision);
        var active = HighlightedSocket();
        if (playWorld.Length > 0)
            _socketOverlay.Prepare(source.Sockets, rig, playWorld, (1 << 30) + playRevision, View, active, hidden, hiddenRevision);
        else if (rig != null)
            _socketOverlay.Prepare(source.Sockets, rig, _pose.World, _pose.Evaluated, View, active, hidden, hiddenRevision);
        else
            _socketOverlay.Prepare(source.Sockets, null, default, 0, View, active, hidden, hiddenRevision);
        _socketOverlay.Draw(View, _bonesInFront);
    }

    // Space plays / pauses, Escape rests (View, UV and weight paint while posed).
    private void UpdatePoseInput()
    {
        if (View3DControls.WasKeyPressed(View3DAction.PosePlay)) TogglePlay();
        else if (View3DControls.WasKeyPressed(View3DAction.PoseRest)) GoRest();
    }

    // ---- inspector ----

    private static readonly ContainerStyle MarkerTick = new() { Size = new Size2(2f, 6f), Background = EditorStyle.Palette.SecondaryText };

    // The clip transport (the clips themselves are the outliner's): play / pause, the clip's
    // loop flag, the frame with the clip's markers, the readout; and whether the bones draw in
    // front of the surface.
    private void AnimationInspectorUI()
    {
        if (!IsRigged) return;
        SyncPose();
        var current = _pose.Clip;
        if (current == null && _pose.Error == null) return;
        using (EditorInspector.BeginSection(current == null ? "CLIP" : "CLIP  " + current.Name.ToUpperInvariant()))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            if (_pose.Error != null)
                using (EditorInspector.BeginProperty("Rig error")) UI.Text(_pose.Error, primary);
            if (current == null) return;
            // A mode that edits at rest (MeshEditorModes.ShowsPose) keeps the clip: shown, not
            // moved, until a mode that shows it.
            var held = _pose.Held && _pose.Shown;
            if (held)
                using (EditorInspector.BeginProperty(""))
                    UI.Text("At the bind pose while editing", secondary);

            if (current.Anim.Additive is { } defaultBase)
            {
                using (EditorInspector.BeginProperty("Preview over"))
                {
                    var chosen = _pose.SamplerOf(current).PreviewBase;
                    var label = _pose.Clips.Find(c => c.Anim == chosen?.Anim)?.Name ?? "Bind pose";
                    UI.DropDown(WidgetIds.AdditiveBase, () =>
                        [.. _pose.Clips.Where(c => c.Anim.Additive == null).Select(c =>
                            PopupMenuItem.Item(c.Name, () =>
                            {
                                current.PreviewBase = c.Name == defaultBase ? null : c.Name;
                                _pose.Invalidate();
                            }))], label);
                    EditorInspector.Tooltip(WidgetIds.AdditiveBase, "Preview only. Only the additive offsets are saved.");
                }
            }
            using (EditorInspector.BeginProperty("Frame"))
            using (UI.BeginEnabled(!_pose.Held))
            using (UI.BeginColumn())
            {
                var frame = _pose.Frame;
                var value = UI.Slider(WidgetIds.Scrub, frame, EditorStyle.Slider.Style, 0f, MathF.Max(current.EndFrame, 1e-3f));
                if (!_pose.Held && (UI.HasCapture(WidgetIds.Scrub) || UI.WasPressed(WidgetIds.Scrub)) && value != frame) SetPoseFrame(value);
                MarkerTicks(current);
            }
            using (EditorInspector.BeginProperty(""))
            using (UI.BeginRow(EditorStyle.Control.Spacing))
            {
                using (UI.BeginRow(EditorStyle.ViewToolbar.Group))
                {
                    using (UI.BeginEnabled(!_pose.Held))
                        if (UI.Button(WidgetIds.PlayClip, EditorAssets.Sprites.IconPlay, EditorStyle.ViewToolbar.Button, _pose.WasPlaying) && !_pose.Held) TogglePlay();
                    using (UI.BeginEnabled(ClipLoopRefusal(current) == null))
                        if (UI.Button(WidgetIds.LoopClip, EditorAssets.Sprites.IconLoop, EditorStyle.ViewToolbar.Button, _pose.Loops(current)))
                            SetClipLoop(current, !_pose.Loops(current));
                }
                using (UI.BeginFlex())
                    UI.Text(FrameText(current), _pose.Posed ? primary : secondary);
            }
            EditorInspector.Tooltip(WidgetIds.PlayClip, "Play / pause (Space)");
            EditorInspector.Tooltip(WidgetIds.LoopClip, ClipLoopTooltip(current, _pose.Loops(current)));
            if (!current.IsTake) GroundInspectorUI(current);
            if (_pose.Posed && _pose.MarkerAtFrame() is { } marker)
                using (EditorInspector.BeginProperty("Marker"))
                    UI.Text(marker, primary);
            // Compare (C): the clip with its edits, or the generated clip alone; only where there
            // is something to compare (the clip has edits) or the edits are hidden (to show them).
            if (!SavedEdits(current).IsEmpty || !_pose.EditsOn)
            {
                using (EditorInspector.BeginProperty("Show edits"))
                    if (UI.Toggle(WidgetIds.AnimateCompare, _pose.EditsOn, EditorStyle.Inspector.Toggle) != _pose.EditsOn) ToggleCompare();
                EditorInspector.Tooltip(WidgetIds.AnimateCompare, current.IsLayered
                    ? $"Show {VariantName}'s adjustments; off: {ParentName}'s {current.BaseName} as {ParentName} has it, to compare (C)"
                    : "Show the clip's edits; off: the generated clip alone, to compare (C)");
            }
            if (_showBones)
                using (EditorInspector.BeginProperty("Bones in front"))
                    _bonesInFront = UI.Toggle(WidgetIds.BonesInFront, _bonesInFront, EditorStyle.Inspector.Toggle);
        }
    }

    // The markers as ticks under the slider, where its thumb's centre is on their frames.
    private static void MarkerTicks(MeshPoseClip clip)
    {
        if (clip.Markers.Length == 0 || clip.EndFrame <= 0) return;
        var inset = EditorStyle.Slider.ThumbSize * 0.5f - 1f;
        using (UI.BeginContainer(new ContainerStyle { Size = new Size2(Size.Percent(1), 6f), Padding = new EdgeInsets(0f, inset, 0f, inset) }))
        using (UI.BeginRow())
        {
            var at = 0f;
            foreach (var marker in clip.Markers)
            {
                var t = Math.Clamp(marker.Frame / clip.EndFrame, at, 1f);
                UI.Flex(Math.Max(1e-4f, t - at));
                using (UI.BeginContainer(MarkerTick)) { }
                at = t;
            }
            UI.Flex(Math.Max(1e-4f, 1f - at));
        }
    }

    private static string Number(float value) => value == MathF.Round(value)
        ? ((int)value).ToString(CultureInfo.InvariantCulture)
        : value.ToString("0.##", CultureInfo.InvariantCulture);

    private string FrameText(MeshPoseClip clip) =>
        string.Create(CultureInfo.InvariantCulture, $"frame {_pose.Frame:0.0} / {Number(clip.EndFrame)}  {_pose.Time:0.00} s");

    // `frame 12.0 / 22  0.50 s  marker contact` (rest: `rest`, and the clip's frame it would show).
    private string Readout()
    {
        if (_pose.Clip is not { } clip) return "rest";
        var text = FrameText(clip);
        if (_pose.MarkerAtFrame() is { } marker) text += $"  marker {marker}";
        return _pose.Posed ? text : "rest  (" + text + ")";
    }

    // The document that keeps a clip's loop flag (MeshDocument.ClipOwner: this one, or a
    // variant's parent's open document for a clip of the parent's, adjusted or not; a variant's
    // clip of its own is its own document's).
    private MeshDocument? ClipLoopOwnerOf(MeshPoseClip clip) => clip.IsLayered ? _document.ClipOwner() : _document.IsOwnClipOrBody(clip.Name) ? _document : _document.ClipOwner();

    // The name the owner keeps the flag under (a layer's: its parent clip's).
    private static string LoopName(MeshPoseClip clip) => clip.BaseName ?? clip.Name;

    // Why the clip's loop flag can't be set from here (null: it can).
    private string? ClipLoopRefusal(MeshPoseClip clip)
    {
        if (clip.IsTake) return $"`{clip.Name}` is a take ({LiveTake.FolderLabel}), not one of the mesh's clips";
        if (ClipLoopOwnerOf(clip) == null) return $"the clips are {ParentName}'s and its document ({_document.VariantParentPath}) isn't in the project";
        return null;
    }

    private string ClipLoopTooltip(MeshPoseClip clip, bool loops)
    {
        if (ClipLoopRefusal(clip) is { } refusal) return $"{(loops ? "Loops" : "Plays once")} ({refusal})";
        var owner = ClipLoopOwnerOf(clip)!;
        var state = loops ? "Loops (click: plays once)" : "Plays once (click: loops)";
        return ReferenceEquals(owner, _document)
            ? $"{state}: the clip's loop flag, saved in its .anim"
            : $"{state}: the parent's clip ({owner.Name}'s {LoopName(clip)}{(clip.Kind == MeshClipKind.Adjusted ? ", under this one's adjustments" : "")}), saved in its .anim by Ctrl+S";
    }

    // The clip's loop flag, one undo step here. A variant's (a kit's, an item's) clips are its
    // parent's: the flag is set on the parent's document (modified there, saved by Ctrl+S to the
    // clip's .anim header), and the undo is this editor's. True when it changed.
    private bool SetClipLoop(MeshPoseClip clip, bool loop)
    {
        if (ClipLoopRefusal(clip) is { } refusal)
        {
            _lastAnim = "refused: " + refusal;
            Log.Info("animate: loop " + _lastAnim);
            return false;
        }
        _pose.Once = false;
        if (_pose.Loops(clip) == loop) return false;
        var owner = ClipLoopOwnerOf(clip)!;
        Undo.RecordOn(_document, owner);
        owner.SetClipLoop(ReferenceEquals(owner, _document) ? clip.Name : LoopName(clip), loop);
        _seenParentClipEdits = _document.OpenParentDocument?.ClipEditsRevision ?? -1;
        _seenClipEdits = _document.ClipEditsRevision;
        _pose.Invalidate();
        _lastAnim = $"clip {clip.Name} {(loop ? "loops" : "plays once")}" + (ReferenceEquals(owner, _document) ? "" : $" ({owner.Name}'s clip; save {owner.Name})");
        if (!ReferenceEquals(owner, _document)) Log.Info($"{_document.Name}: {_lastAnim}");
        return true;
    }

    // ---- script verbs ----

    private static MeshEditor? _animEditor;
    private static bool _animVerbsRegistered;

    private void RegisterAnimVerbs()
    {
        _animEditor = this;
        if (_animVerbsRegistered) return;
        _animVerbsRegistered = true;
        EditorAutomation.RegisterVerb("meshrig", RunRigVerb);
        EditorAutomation.RegisterVerb("meshanim", RunAnimVerb);
        EditorAutomation.RegisterVerb("meshpose", RunPoseVerb);
    }

    private const string RigUsage = "meshrig: show|hide | hover button | infront on|off | info | click|pick <bone> head|mid|tail [dx dy] | sockets | props | " +
        "expect drawn|notdrawn | expect pick <x> <y> <bone>|none | expect bones <n> | expect head <bone> <x> <y> <z> [tolerance] | " +
        "expect socket <name> <x> <y> <z> [tolerance] | expect prop <name> <vertex> <x> <y> <z> [tolerance]";
    private const string AnimUsage = "meshanim: list | play [<clip>] [once] | pause | loop on|off [<clip>] | rootspeed <m/s> [<clip>] | measure [<clip>] | direction forward|back|left|right|none [<clip>] | frame <f> [<clip>] | time <s> [<clip>] | bind (old: rest) | info | " +
        "expect clip <name> | expect shown <clip>|none [playing|paused] | expect held | expect frame <f> [tolerance] | expect playing|paused|bind (old: rest) | expect loop on|off [<clip>] | expect rootspeed <m/s> [<clip>] [tolerance] | expect measured <m/s> <way> [<clip>] [tolerance] | expect direction <way> [<clip>] | expect scroll <x> <z> [tolerance]";

    private static MeshEditor? AnimEditor(string verb, out string? error)
    {
        var editor = _animEditor;
        error = null;
        if (editor == null || Workspace.ActiveEditor != editor) error = $"{verb}: no mesh editor is open (open a .mesh)";
        else if (!editor.IsRigged) error = $"{verb}: the mesh has no rig (no bones)";
        return error == null ? editor : null;
    }

    private static string? RunRigVerb(string[] args)
    {
        if (AnimEditor("meshrig", out var error) is not { } editor) return error;
        if (args.Length < 2) return RigUsage;
        switch (args[1].ToLowerInvariant())
        {
            case "show":
                editor._showBones = true;
                return null;
            case "hide":
                editor._showBones = false;
                return null;
            // The mouse onto the toolbar's bone button as drawn last frame (then `click`).
            case "hover" when args.Length > 2 && args[2].Equals("button", StringComparison.OrdinalIgnoreCase):
            {
                var rect = UI.GetElementWorldRect(WidgetIds.BonesToggle);
                if (rect.Width <= 0) return "meshrig: the bone button isn't drawn (the toolbar folded it away?)";
                EditorAutomation.MoveToUI(rect.Center);
                return null;
            }
            case "infront" when args.Length > 2:
                _bonesInFront = args[2] is "on" or "1" or "true";
                return null;
            case "info":
                Log.Info("meshrig: " + editor.RigText());
                return null;
            // A click on a bone as drawn: its head dot, its line's middle or its tail, offset by
            // dx dy pixels; logs the bone the view would pick there.
            case "click" or "pick" when args.Length > 3:
            {
                editor.SyncPose();
                editor._pose.Evaluate();
                var rig = editor._pose.Rig;
                var joint = rig?.FindJoint(args[2]) ?? -1;
                if (rig == null || joint < 0) return $"meshrig: no bone `{args[2]}`";
                var head = editor.IsPoseView ? editor._pose.Head(joint) : rig.RestModel[joint].Translation;
                var tail = editor.IsPoseView ? editor._pose.Tail(joint) : Vector3.Transform(new Vector3(0f, rig.Lengths[joint], 0f), rig.RestModel[joint]);
                // mid: the middle of a line the bone owns (its own, a chain end's; else the one
                // to its first child away from its head).
                var end = tail;
                if (!editor._bones.IsLeaf(joint))
                    for (var c = 0; c < rig.JointCount; c++)
                        if (rig.Parents[c] == joint && editor._bones.IsLinked(c))
                        {
                            end = editor.IsPoseView ? editor._pose.Head(c) : rig.RestModel[c].Translation;
                            break;
                        }
                var point = args[3].ToLowerInvariant() switch
                {
                    "head" => head,
                    "mid" => (head + end) * 0.5f,
                    "tail" => tail,
                    _ => (Vector3?)null,
                };
                if (point is not { } p) return "meshrig: click <bone> head|mid|tail [dx dy]";
                if (!editor.View.Project(p, out var at)) return $"meshrig: `{args[2]}`'s {args[3]} is behind the view";
                if (args.Length > 5) at += new Vector2(Float(args[4]), Float(args[5]));
                var picked = editor.PickBone(at);
                Log.Info(FormattableString.Invariant($"meshrig: {args[1]} {args[2]} {args[3]} at {at.X:0.#} {at.Y:0.#}: picks {(picked >= 0 ? rig.BoneNames[picked] : "nothing")}"));
                if (args[1].Equals("click", StringComparison.OrdinalIgnoreCase))
                {
                    var window = editor.View.ViewToWindow(at);
                    EditorAutomation.Insert(FormattableString.Invariant($"click {window.X:0.##} {window.Y:0.##}"), "frames 2");
                }
                return null;
            }
            case "expect" when args.Length > 5 && args[2].Equals("pick", StringComparison.OrdinalIgnoreCase):
            {
                // expect pick <x> <y> <bone>|none: the bone a click at those view pixels picks.
                var picked = editor.PickBone(new Vector2(Float(args[3]), Float(args[4])));
                var name = picked >= 0 && editor._pose.Rig is { } rig ? rig.BoneNames[picked] : "none";
                return name.Equals(args[5], StringComparison.Ordinal) ? null : $"meshrig: a click at {args[3]} {args[4]} picks {name}, expected {args[5]}";
            }
            case "sockets":
                Log.Info("meshrig: " + editor.SocketText());
                return null;
            case "props":
                Log.Info("meshrig: " + editor.PropText());
                return null;
            // What the last frame drew, and that the switch the toolbar's button and the
            // outliner's eye show agrees with it.
            case "expect" when args.Length > 2 && args[2].ToLowerInvariant() is "drawn" or "notdrawn":
            {
                if (!editor._drawn) return "meshrig: the view hasn't drawn a frame yet";
                var want = args[2].Equals("drawn", StringComparison.OrdinalIgnoreCase);
                var drawn = editor._bonesDrawn;
                if (drawn != editor._showBones)
                    return $"meshrig: the bones' switch says {(editor._showBones ? "shown" : "hidden")}, the last frame {(drawn ? "drew them" : "didn't draw them")} " +
                        $"({editor.ModeText()}{(editor._pose.Rig == null ? $", no rig: {editor._pose.Error ?? "none"}" : "")}; a frame after a change: `frames 1`)";
                return drawn == want ? null : $"meshrig: expected the bones {(want ? "drawn" : "not drawn")}, they are {(drawn ? "drawn" : "not drawn")} ({editor.ModeText()})";
            }
            case "expect" when args.Length > 7 && args[2].Equals("prop", StringComparison.OrdinalIgnoreCase):
            {
                var p = editor.FindShownProp(args[3]);
                if (p < 0) return $"meshrig: no prop `{args[3]}` drawn ({editor.PropText()})";
                if (!int.TryParse(args[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var vertex) || (uint)vertex >= (uint)editor._propPreview.VertexCount(p))
                    return $"meshrig: prop `{args[3]}` has {editor._propPreview.VertexCount(p)} vertices";
                if (!TryFloat(args[5], out var x) || !TryFloat(args[6], out var y) || !TryFloat(args[7], out var z)) return RigUsage;
                var tolerance = args.Length > 8 && TryFloat(args[8], out var t) ? t : 1e-3f;
                var at = editor._propPreview.Position(p, vertex);
                return Vector3.Distance(at, new Vector3(x, y, z)) <= tolerance ? null
                    : $"meshrig: prop `{args[3]}` vertex {vertex} is at {Vec(at)}, expected {Vec(new Vector3(x, y, z))}";
            }
            case "expect" when args.Length > 6 && args[2].Equals("socket", StringComparison.OrdinalIgnoreCase):
            {
                var at = editor.SocketWhereShown(args[3]);
                if (at is not { } position) return $"meshrig: no socket `{args[3]}` ({editor.SocketText()})";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-4f;
                return Vector3.Distance(position, want) <= tolerance ? null
                    : $"meshrig: expected socket `{args[3]}` at {Vec(want)}, is at {Vec(position)} ({editor.PoseText()})";
            }
            case "expect" when args.Length > 3 && args[2].Equals("bones", StringComparison.OrdinalIgnoreCase):
            {
                editor.SyncPose();
                var bones = editor._pose.Rig?.JointCount ?? 0;
                return bones == Int(args[3]) ? null : $"meshrig: expected {args[3]} bones, the rig has {bones}";
            }
            case "expect" when args.Length > 6 && args[2].Equals("head", StringComparison.OrdinalIgnoreCase):
            {
                editor.SyncPose();
                editor._pose.Evaluate();
                var rig = editor._pose.Rig;
                var joint = rig?.FindJoint(args[3]) ?? -1;
                if (rig == null || joint < 0) return $"meshrig: no bone `{args[3]}`";
                var want = new Vector3(Float(args[4]), Float(args[5]), Float(args[6]));
                var tolerance = args.Length > 7 ? Float(args[7]) : 1e-4f;
                var head = editor._pose.Head(joint);
                return Vector3.Distance(head, want) <= tolerance ? null
                    : $"meshrig: expected `{args[3]}`'s head at {Vec(want)}, is at {Vec(head)} ({editor.PoseText()})";
            }
        }
        return RigUsage;
    }

    private static string? RunAnimVerb(string[] args)
    {
        if (AnimEditor("meshanim", out var error) is not { } editor) return error;
        if (args.Length < 2) return AnimUsage;
        editor.SyncPose();
        var pose = editor._pose;
        switch (args[1].ToLowerInvariant())
        {
            case "list":
                Log.Info("meshanim: " + editor.ClipList());
                return null;
            case "play":
            {
                var once = args.Length > 2 && args[^1].Equals("once", StringComparison.OrdinalIgnoreCase);
                var named = args.Length > 2 && !(args.Length == 3 && once) ? args[2] : null;
                var clip = named != null ? pose.FindClip(named) : Math.Max(pose.ClipIndex, 0);
                if (clip < 0 || clip >= pose.Clips.Count) return $"meshanim: no clip `{named}` ({editor.ClipNames()})";
                // `once`: this playback plays once whatever the clip's loop flag says.
                pose.Once = once;
                return editor.ChooseClip(clip, play: true) ? null : "meshanim: the mesh has no clips";
            }
            case "pause":
                pose.Pause();
                return null;
            case "loop" when args.Length > 2 && OnOff(args[2]) is { } loop:
            {
                if (editor.LoopClip(args, 3, out var clipError) is not { } clip) return clipError;
                // A variant's: the parent's clip, set on the parent's document.
                if (editor.ClipLoopRefusal(clip) is { } refusal)
                {
                    editor.SetClipLoop(clip, loop);
                    return "meshanim: " + refusal;
                }
                editor.SetClipLoop(clip, loop);
                return null;
            }
            case "rootspeed" or "measure" or "direction":
                return editor.RunGroundVerb(args);
            case "frame" or "time" when args.Length > 2:
            {
                var value = Float(args[2]);
                if (float.IsNaN(value)) return $"meshanim: '{args[2]}' is not a {args[1]}";
                // An optional clip: that clip at that frame (else the one shown, or the first).
                if (args.Length > 3)
                {
                    var clip = pose.FindClip(args[3]);
                    if (clip < 0) return $"meshanim: no clip `{args[3]}` ({editor.ClipNames()})";
                    editor.ChooseClip(clip, play: false);
                }
                var set = args[1].Equals("frame", StringComparison.OrdinalIgnoreCase) ? editor.SetPoseFrame(value) : editor.SetPoseTime(value);
                return set ? null : "meshanim: the mesh has no clips";
            }
            case "bind" or "rest":
                editor.GoRest();
                return null;
            case "info":
                Log.Info("meshanim: " + editor.PoseText());
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectAnim(args);
        }
        return AnimUsage;
    }

    private string? ExpectAnim(string[] args)
    {
        var pose = _pose;
        switch (args[2].ToLowerInvariant())
        {
            case "clip" when args.Length > 3:
                return pose.Clip?.Name == args[3] && pose.Posed ? null : $"meshanim: expected clip `{args[3]}` shown ({PoseText()})";
            // The clip shown, whether the mode shows it or holds rest (none: rest chosen), and
            // whether it plays (when shown).
            case "shown" when args.Length > 3:
            {
                var none = args[3].Equals("none", StringComparison.OrdinalIgnoreCase);
                if (none ? pose.Shown : !pose.Shown || pose.Clip?.Name != args[3]) return $"meshanim: expected {(none ? "no clip" : $"clip `{args[3]}`")} shown ({PoseText()})";
                if (args.Length > 4 && args[4].ToLowerInvariant() is "playing" or "paused" && pose.WasPlaying != (args[4].ToLowerInvariant() == "playing"))
                    return $"meshanim: expected clip `{args[3]}` {args[4]} ({PoseText()})";
                return null;
            }
            case "held":
                return pose.Held && pose.Shown ? null : $"meshanim: expected the clip held at rest by the mode ({PoseText()})";
            case "frame" when args.Length > 3:
            {
                var tolerance = args.Length > 4 ? Float(args[4]) : 0.01f;
                return pose.Shown && MathF.Abs(pose.Frame - Float(args[3])) <= tolerance ? null : $"meshanim: expected frame {args[3]} ({PoseText()})";
            }
            case "playing":
                return pose.Playing ? null : $"meshanim: expected playing ({PoseText()})";
            case "paused":
                return pose.Posed && !pose.Playing ? null : $"meshanim: expected a paused pose ({PoseText()})";
            case "bind" or "rest":
                return pose.Posed ? $"meshanim: expected the bind pose ({PoseText()})" : RestMismatch();
            case "rootspeed" or "measured" or "scroll" or "direction":
                return ExpectGround(args);
            case "loop" when args.Length > 3 && OnOff(args[3]) is { } loop:
            {
                if (LoopClip(args, 4, out var clipError) is not { } clip) return clipError;
                return pose.Loops(clip) == loop ? null : $"meshanim: expected clip `{clip.Name}` loop {args[3]}, it is {(pose.Loops(clip) ? "on" : "off")}";
            }
        }
        return AnimUsage;
    }

    private static bool? OnOff(string value) => value.ToLowerInvariant() switch
    {
        "on" or "1" or "true" => true,
        "off" or "0" or "false" => false,
        _ => null,
    };

    // The clip a loop verb names at args[at] (else the one shown, or the first).
    private MeshPoseClip? LoopClip(string[] args, int at, out string? error)
    {
        error = null;
        var index = args.Length > at ? _pose.FindClip(args[at]) : Math.Max(_pose.ClipIndex, 0);
        if ((uint)index < (uint)_pose.Clips.Count) return _pose.Clips[index];
        error = args.Length > at ? $"meshanim: no clip `{args[at]}` ({ClipNames()})" : "meshanim: the mesh has no clips";
        return null;
    }

    // At rest the surface and the overlay show the source's own positions and the rest normals,
    // bit for bit (null), or what differs.
    private string? RestMismatch()
    {
        if (_surfacePose >= 0 || _overlayPose >= 0) return "meshanim: rest not pushed yet (a frame after `meshanim rest`)";
        if (_overlay.IsPreviewing) return "meshanim: the overlay still shows a preview";
        var positions = _document.Source.Vertices;
        for (var c = 0; c < _surface.CornerCount; c++)
        {
            var v = _surface.CornerVertex(c);
            if (_surface.CornerPosition(c) != positions[v])
                return $"meshanim: surface corner {c} at {Vec(_surface.CornerPosition(c))}, vertex {v} is at {Vec(positions[v])}";
        }
        if (_restNormalsRebuilds == _surface.Rebuilds && _restNormals.Length == _surface.CornerCount)
            for (var c = 0; c < _restNormals.Length; c++)
                if (_surface.CornerNormal(c) != _restNormals[c])
                    return $"meshanim: surface corner {c}'s normal {Vec(_surface.CornerNormal(c))}, at rest it was {Vec(_restNormals[c])}";
        return null;
    }

    private string ClipNames() => _pose.Clips.Count == 0 ? "no clips" : "clips " + string.Join(", ", _pose.Clips.Select(c => c.Name));

    private string ClipList()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{_pose.Clips.Count} clips at {_pose.SampleRate:0.##} fps (read {_pose.Bakes}x, last {_pose.LastBakeMs:0.#} ms)");
        foreach (var clip in _pose.Clips)
        {
            text.Append(CultureInfo.InvariantCulture, $"; {clip.Name}: {clip.Duration:0.###} s, frames 0..{Number(clip.EndFrame)} at {clip.Fps:0.##} fps, baked {clip.Baked.FrameCount} frames, root speed {clip.Baked.RootSpeed:0.###} m/s, {(_pose.Loops(clip) ? "loops" : "plays once")}");
            // A variant's: its parent's, adjusted (its layer over the parent's), or its own.
            if (IsVariant && !clip.IsTake)
                text.Append(clip.Kind == MeshClipKind.Adjusted ? $", adjusted over {clip.BaseName} ({SavedEdits(clip).KeyCount} keys)" : ", " + ClipKindWord(clip));
            if (clip.Markers.Length > 0)
                text.Append(", markers " + string.Join(" ", clip.Markers.Select(m => $"{m.Name}@{Number(m.Frame)}")));
        }
        foreach (var d in _pose.Diagnostics.Concat(_pose.Clips.SelectMany(c => c.BakeDiagnostics)).Take(4)) text.Append($"; warning {d}");
        return text.ToString();
    }

    private string PoseText()
    {
        var clip = _pose.Clip;
        return string.Create(CultureInfo.InvariantCulture,
            $"{(_pose.Posed ? _pose.Playing ? "playing" : "paused" : _pose.Shown ? $"held at rest by the mode ({(_pose.WasPlaying ? "playing" : "paused")} when shown)" : "rest")}, clip {clip?.Name ?? "none"}, {Readout()}, loop {(clip != null && _pose.Loops(clip) ? "on" : "off")}{(_pose.Once ? " (playing once)" : "")}, {GroundText()}, " +
            $"header '{View.StatusText ?? ""}', evaluations {_pose.Evaluations} (last {_pose.LastEvaluateMs:0.###} ms), pose frames {_poseFrames} " +
            $"(last surface {_poseSurfaceMs:0.###} ms: faces {_surface.LastApplyMs.Faces:0.###}, normals {_surface.LastApplyMs.Normals:0.###}, upload {_surface.LastApplyMs.Upload:0.###}; worst evaluate+push+surface {_poseFrameMaxMs:0.###} ms), surface rebuilds {_surface.Rebuilds}, updates {_surface.Updates}, " +
            $"bones {(_showBones ? "shown" : "hidden")}, document {(_document.IsModified ? "modified" : "not modified")}");
    }

    // A socket's origin where the view shows it now (posed at the current frame, else at rest).
    private Vector3? SocketWhereShown(string name)
    {
        SyncPose();
        _pose.Evaluate();
        return MeshFrameTarget.Socket(_document.Source, _pose.Rig, _pose.World, name);
    }

    private string SocketText()
    {
        var sockets = _document.Source.Sockets;
        if (sockets.Count == 0) return "no sockets";
        var text = new StringBuilder($"{sockets.Count} sockets (drawn {_socketOverlay.Count}, updates {_socketOverlay.Updates}; read-only, edited in the text)");
        foreach (var socket in sockets)
            text.Append(CultureInfo.InvariantCulture, $"; {socket.Name} on {socket.Bone ?? "(model)"} at {Vec(SocketWhereShown(socket.Name) ?? default)}");
        return text.ToString();
    }

    private int FindShownProp(string name)
    {
        for (var i = 0; i < _propPreview.Count; i++)
            if (_propPreview.Name(i) == name) return i;
        return -1;
    }

    private string PropText()
    {
        var props = _document.Source.PropBindings;
        if (props.Count == 0) return "no props";
        var text = new StringBuilder($"{props.Count} props (drawn {_propPreview.Count}, updates {_propPreview.Updates}{(_propPreview.Error != null ? ", " + _propPreview.Error : "")})");
        foreach (var prop in props)
        {
            var shown = FindShownProp(prop.Name);
            text.Append(CultureInfo.InvariantCulture, $"; {prop.Name} ({System.IO.Path.GetFileName(prop.File)}, {(prop.IsSkinned ? $"{prop.JointNames.Length} bones" : "static")}) on {(prop.Socket != null ? "socket " + prop.Socket : prop.Bone ?? "(model)")}");
            if (prop.Clip != null) text.Append(CultureInfo.InvariantCulture, $", clip {prop.Clip}");
            if (shown >= 0) text.Append(CultureInfo.InvariantCulture, $", vertex 0 at {Vec(_propPreview.Position(shown, 0))}");
        }
        return text.ToString();
    }

    private string RigText()
    {
        var rig = _pose.Rig;
        if (rig == null) return $"no rig ({_pose.Error ?? "no bones"})";
        return string.Create(CultureInfo.InvariantCulture,
            $"{rig.JointCount} bones ({rig.Deform.Count(d => d)} deform), {_bones.DrawnLines} lines, {(_showBones ? "shown" : "hidden")} ({(_bonesDrawn ? "drawn" : "not drawn")} last frame), " +
            $"{(_bonesInFront ? "in front" : "depth-tested")}, bone updates {_bones.Updates}, weighted {rig.WeightedVertices}, unweighted {rig.UnweightedVertices}, " +
            $"max influences {rig.MaxInfluences}, clips {_pose.Clips.Count} at {_pose.SampleRate:0.##} fps; {(_pose.Posed ? "posed" : "rest")}");
    }
}
