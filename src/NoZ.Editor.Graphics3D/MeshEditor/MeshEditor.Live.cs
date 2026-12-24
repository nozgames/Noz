//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  LIVE: a motion-capture stream (VMC over UDP, docs/LiveCapture.md) posing the open character
//  as it comes, and takes recorded from it.
//
//    live        Animate's LIVE section (and `meshlive on`): the editor-wide receiver (LiveCapture,
//                127.0.0.1, port 39539 unless told) listens for this editor; every new frame is
//                retargeted onto the rig (LiveRetarget) and shown through MeshPose's live
//                source in place of the clip, so the skin, worn items, props with their own clips,
//                sockets and effects follow, in every mode that shows a pose (a mode that edits at
//                rest holds it, as a clip). One editor at a time: turning it on in another moves it;
//                closing the editor turns it off. While it is on, the editor runs at full rate
//                (PowerMode.Performance), clip edits are refused (the pose isn't the clip's) and the
//                clip shown waits underneath.
//    nested      a mesh opened nested on this one (a prop, an effect, an item) leaves this editor
//                suspended and drawn as the backdrop: the backdrop's pose is still fed, so the
//                character keeps moving round the nested document; the nested editor's own mesh is
//                not driven (LIVE belongs to the editor it was turned on in).
//    calibrate   the performer stands in a T-pose: after the countdown (Calibrate in, 5 s; pressed
//                again it cancels) the last half second's frames averaged become the stream's rest
//                (rest = stream from then on), kept for the session (it is the performer's, not the
//                character's).
//    record      after its countdown (Record in, 3 s) Record keeps every frame (and the raw
//                stream) until Stop, or for the take's Length when one is set; Stop writes the take
//                (LiveTake: <project>/<staging_path>/mocap/<character>/take_NNN.anim, .json, .vmc; the
//                character is the body: a kit or variant records into its parent's folder) and
//                the takes list again: they show after the clips, marked take, played as a clip.
//    overlay     the performer stands 3 m from the desk: while LIVE is on the view shows the
//                countdown in large type, CALIBRATED, REC with its seconds and a stalled stream
//                (LiveCues), with a tick each second and a tone at zero (none when scripted).
//    takes       a take's row menu: Rename (its .anim, .json and .vmc together, in the LIVE
//                section's box), Delete (the three files, asked once).
//
//  Script verbs:
//    meshlive on [port] | off | port <n> | status | calibrate [seconds] | calibrate cancel |
//        record start [name] [--in s] [--for s] | record stop | record cancel |
//        log <file> [seconds] | log stop | handed left|right | rest tpose|stream | turn <deg> |
//        smooth on|off | raw on|off | send <mesh> <clip> [seconds] [port] [lead] | send stop |
//        takes | take rename <name> [<new>] | take delete <name> | take menu <name> | expect receiving |
//        expect mapped <n> | expect joint <bone> rotated <deg> [tol] | expect take <name> frames <n> |
//        expect no take <name> | expect overlay <text>|none | expect recording on|off
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId LiveOn { get; }
        public static partial WidgetId LiveCalibrate { get; }
        public static partial WidgetId LiveRecord { get; }
        public static partial WidgetId LiveSmooth { get; }
        public static partial WidgetId LivePort { get; }
        public static partial WidgetId LiveCalibrateIn { get; }
        public static partial WidgetId LiveRecordIn { get; }
        public static partial WidgetId LiveRecordFor { get; }
        public static partial WidgetId LiveTakeRename { get; }
        public static partial WidgetId LiveTakeMenu { get; }
        public static partial WidgetId LiveStream { get; }
        public static partial WidgetId LiveHandedLeft { get; }
        public static partial WidgetId LiveHandedRight { get; }
        public static partial WidgetId LiveRestTPose { get; }
        public static partial WidgetId LiveRestStream { get; }
        public static partial WidgetId LiveTurn0 { get; }
        public static partial WidgetId LiveTurn90 { get; }
        public static partial WidgetId LiveTurn180 { get; }
        public static partial WidgetId LiveTurn270 { get; }
        public static partial WidgetId LiveStreamReset { get; }
    }

    private static bool _liveVerbRegistered;
    private bool _liveOn;
    private LiveRetarget? _liveRetarget;
    private JointPose[] _liveLocal = [];
    private int _liveSerial = -1;
    private string? _recordName;
    private LiveTake.Written? _lastTake;
    private string _lastLive = "";
    private string? _renamingTake;
    private string _takeRenameText = "";
    private bool _takeRenameFocus;

    private static LiveCues Cues => LiveCapture.Cues;
    private static double LiveNow => LiveCapture.Receiver.Now;

    private bool IsLive => _liveOn && ReferenceEquals(LiveCapture.Owner, this);

    // The takes are the body's: a kit or a variant records into its parent's folder (the joints a
    // take keys are the body's), so the goblin and every goblin kit list the same takes.
    private string CharacterName => Path.GetFileNameWithoutExtension(_document.Source.Parent ?? _document.Path);
    private string TakesFolder => LiveTake.Folder(Project.Path, CharacterName);

    private void RegisterLiveVerb()
    {
        if (_liveVerbRegistered) return;
        _liveVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshlive", RunLiveVerb);
        EditorAutomation.RegisterState("live", () => (LiveCapture.Owner as MeshEditor ?? _animEditor)?.LiveState() ?? LiveCapture.State(null));
    }

    // ---- on / off ----

    private bool SetLive(bool on, int port)
    {
        if (on)
        {
            if (!IsRigged || _pose.Rig == null)
            {
                _lastLive = "refused: the mesh has no rig";
                return false;
            }
            if (!LiveCapture.Start(this, _document.Name, port))
            {
                _lastLive = "port " + port + ": " + LiveCapture.Error;
                return false;
            }
            _liveOn = true;
            _liveSerial = -1;
            _liveRetarget?.Reset();
            EnterPose();
            _pose.SetLive(true);
            _lastLive = $"on, 127.0.0.1:{port}";
            return true;
        }
        if (_recordName != null) StopRecord();
        Cues.Cancel();
        _liveOn = false;
        _pose.SetLive(false);
        LiveCapture.Stop(this);
        _lastLive = "off";
        return true;
    }

    private void DisposeLive()
    {
        if (_liveOn) SetLive(false, LiveCapture.Port);
    }

    // Each frame, before the pose is evaluated: the stream's newest frame onto the rig.
    private void UpdateLive()
    {
        if (!_liveOn) return;
        // Turned on in another editor since: off here.
        if (!ReferenceEquals(LiveCapture.Owner, this))
        {
            _liveOn = false;
            _recordName = null;
            _pose.SetLive(false);
            return;
        }
        UpdateCues();
        var rig = _pose.Rig;
        if (rig == null) return;
        if (_liveRetarget == null || !ReferenceEquals(_liveRetarget.Rig, rig))
        {
            var previous = _liveRetarget;
            _liveRetarget = new LiveRetarget(rig) { Conventions = LiveCapture.Conventions };
            if (previous != null) _liveRetarget.CopyState(previous);
            else _liveRetarget.SetCalibration(LiveCapture.Calibration, null);
            _liveLocal = new JointPose[rig.JointCount];
            _liveSerial = -1;
        }
        if (LiveCapture.Receiver.Latest(out var serial) is not { } frame || serial == _liveSerial) return;
        _liveSerial = serial;
        _liveRetarget.Pose(frame, _liveLocal);
        _pose.SetLivePose(_liveLocal);
    }

    // ---- calibrate, record ----

    // The countdowns come due, a timed take runs out; a tick each second, a tone at zero.
    private void UpdateCues()
    {
        var now = LiveNow;
        var name = Cues.PendingName;
        var length = Cues.PendingLength;
        switch (Cues.Due(now, out var tick))
        {
            case LiveCue.Calibrate:
                LiveCapture.Beep(zero: true);
                if (Calibrate() is { } error) Log.Warning(error);
                break;
            case LiveCue.Record:
                LiveCapture.Beep(zero: true);
                if (StartRecord(name, length) is { } refused) Log.Warning(refused);
                break;
        }
        if (tick) LiveCapture.Beep(zero: false);
        if (Cues.StopDue(now))
        {
            LiveCapture.Beep(zero: true);
            StopRecord();
        }
    }

    // Calibrate after `seconds` (0: now, from the last half second).
    private string? CalibrateIn(float seconds)
    {
        if (!IsLive) return "meshlive: LIVE is off (meshlive on first)";
        if (seconds <= 0f)
        {
            if (Cues.Pending == LiveCue.Calibrate) Cues.Cancel();
            return Calibrate();
        }
        Cues.Begin(LiveCue.Calibrate, seconds, LiveNow);
        _lastLive = string.Create(CultureInfo.InvariantCulture, $"calibrating in {seconds:0.#} s: stand in a T-pose");
        return null;
    }

    private string? Calibrate()
    {
        var frames = LiveCapture.Receiver.Recent(0.5);
        if (LiveRetarget.Average(frames) is not { } rest)
        {
            _lastLive = "not calibrated: nothing received";
            return "meshlive: nothing received to calibrate on (stand in a T-pose with the tracker sending)";
        }
        LiveCapture.Calibration = rest;
        _liveRetarget?.Calibrate(rest);
        LiveCapture.Conventions.Rest = LiveRest.Stream;
        Cues.Calibrated(LiveNow);
        _lastLive = $"calibrated on {frames.Count} frames ({rest.BoneCount} bones): rest = the stream's";
        Log.Info("meshlive: " + _lastLive);
        return null;
    }

    // Record after `seconds` (0: now), for `length` seconds (0: until Stop).
    private string? RecordIn(string? name, float seconds, float length)
    {
        if (!IsLive) return "meshlive: LIVE is off (meshlive on first)";
        if (_recordName != null) return $"meshlive: already recording ({_recordName})";
        if (seconds <= 0f)
        {
            if (Cues.Pending == LiveCue.Record) Cues.Cancel();
            return StartRecord(name, length);
        }
        Cues.Begin(LiveCue.Record, seconds, LiveNow, name, length);
        _lastLive = string.Create(CultureInfo.InvariantCulture, $"recording in {seconds:0.#} s{(length > 0f ? $", for {length:0.#} s" : "")}");
        return null;
    }

    private string? StartRecord(string? name, float length = 0f)
    {
        if (!IsLive) return "meshlive: LIVE is off (meshlive on first)";
        if (_recordName != null) return $"meshlive: already recording ({_recordName})";
        _recordName = LiveTake.NextName(TakesFolder, name);
        LiveCapture.Receiver.BeginRecord(LiveCapture.KeepRaw);
        Cues.Started(LiveNow, length);
        _lastLive = "recording " + _recordName + (length > 0f ? string.Create(CultureInfo.InvariantCulture, $" for {length:0.#} s") : "");
        Log.Info("meshlive: " + _lastLive);
        return null;
    }

    private string? StopRecord()
    {
        if (_recordName == null)
        {
            // Stop during the countdown: no take.
            if (Cues.Pending != LiveCue.Record) return "meshlive: not recording";
            Cues.Cancel();
            _lastLive = "record cancelled";
            return null;
        }
        var name = _recordName;
        _recordName = null;
        Cues.Stopped();
        if (LiveCapture.Receiver.EndRecord() is not { } recorded || recorded.Frames.Count == 0)
        {
            _lastLive = $"{name}: no frames received; nothing written";
            return "meshlive: " + _lastLive;
        }
        if (_liveRetarget == null) return "meshlive: no rig to retarget onto";
        var written = _lastTake = LiveTake.Write(_liveRetarget, recorded.Frames, recorded.Raw, TakesFolder, name, LiveCapture.Receiver.Sender, CharacterName);
        _pose.SetTakesFolder(TakesFolder);
        _pose.Rebake();
        _lastLive = string.Create(CultureInfo.InvariantCulture, $"{name}: {written.Frames} frames at {LiveTake.Fps} fps from {written.Received} received ({written.Seconds:0.##} s)");
        Log.Info($"meshlive: {_lastLive}: {written.Anim}, {written.Json}{(written.Raw != null ? ", " + written.Raw : "")}");
        return null;
    }

    // ---- takes: rename, delete ----

    private bool IsTakeName(string name) => _pose.Clips.Exists(c => c.IsTake && c.Name == name);

    private void TakeMenu(string name)
    {
        UI.OpenPopupMenu(WidgetIds.LiveTakeMenu,
        [
            PopupMenuItem.Item("Rename", () => BeginTakeRename(name)),
            PopupMenuItem.Item("Retarget again", () => { if (_pose.Rig is { } rig && Retake(name, true, rig) is { } error) Log.Warning(error); }),
            PopupMenuItem.Item("Delete", () => ConfirmDialog.Show($"Delete the take {name} (its .anim, .json and .vmc)?", () => DeleteTake(name), "Delete", "Keep"),
                icon: EditorAssets.Sprites.IconDelete),
        ], EditorStyle.ContextMenu.Style);
    }

    private void BeginTakeRename(string name)
    {
        _renamingTake = name;
        _takeRenameText = name;
        _takeRenameFocus = true;
    }

    private string? RenameTake(string name, string newName)
    {
        if (!IsTakeName(name)) return $"meshlive: no take `{name}`";
        var safe = LiveTake.SafeName(newName);
        if (_pose.Clips.Exists(c => !c.IsTake && c.Name == safe)) return $"meshlive: `{safe}` is one of the mesh's clips";
        var shown = _pose.Clip?.Name == name;
        if (LiveTake.Rename(TakesFolder, name, newName) is { } error) return "meshlive: " + error;
        _pose.Rebake();
        if (shown) PickClip(safe);
        _lastLive = $"{name} renamed {safe}";
        Log.Info("meshlive: " + _lastLive);
        return null;
    }

    private string? DeleteTake(string name)
    {
        if (!IsTakeName(name)) return $"meshlive: no take `{name}`";
        var shown = _pose.Clip?.Name == name;
        if (LiveTake.Delete(TakesFolder, name) is { } error) return "meshlive: " + error;
        if (shown) PickClip(null);
        _pose.Rebake();
        _lastLive = name + " deleted";
        Log.Info("meshlive: " + _lastLive);
        return null;
    }

    private void TakeRenameUI()
    {
        if (_renamingTake is not { } name) return;
        if (!IsTakeName(name))
        {
            _renamingTake = null;
            return;
        }
        using (EditorInspector.BeginSection("RENAME TAKE"))
        using (EditorInspector.BeginProperty(name))
        {
            if (_takeRenameFocus) { UI.SetHot(WidgetIds.LiveTakeRename); _takeRenameFocus = false; }
            _takeRenameText = UI.TextInput(WidgetIds.LiveTakeRename, _takeRenameText, EditorStyle.TextInput);
            if (Input.WasButtonPressed(InputCode.KeyEscape, InputScope.All))
            {
                Input.ConsumeButton(InputCode.KeyEscape);
                _renamingTake = null;
            }
            else if (UI.HotExit() || Input.WasButtonPressed(InputCode.KeyEnter, InputScope.All))
            {
                _renamingTake = null;
                if (RenameTake(name, _takeRenameText) is { } error) Log.Warning(error);
            }
        }
        EditorInspector.Tooltip(WidgetIds.LiveTakeRename, "The take's new name (Enter renames its .anim, .json and .vmc; Esc leaves it)");
    }

    // ---- the view's overlay: readable from 3 m ----

    private static readonly Color OverlayBack = new(0f, 0f, 0f, 0.55f);
    private static readonly Color OverlayOutline = new(0f, 0f, 0f, 0.9f);
    private static readonly Color OverlayRec = new(1f, 0.25f, 0.2f, 1f);
    private static readonly Color OverlayStall = new(1f, 0.75f, 0.2f, 1f);

    public LiveOverlay CurrentOverlay() => Cues.Overlay(LiveNow, IsLive, LiveCapture.Receiver.LastFrameAge);

    // Drawn by whichever mesh editor is shown, for the editor LIVE is on in (a nested one too).
    private static void LiveOverlayUI()
    {
        if (LiveCapture.Owner is not MeshEditor owner || !owner.IsLive) return;
        var overlay = owner.CurrentOverlay();
        if (overlay.IsEmpty) return;
        // As large as the view allows: the panels leave it narrow in a small window.
        var view = Workspace.ViewportRect;
        float Fit(string text, float size) => MathF.Max(12f, MathF.Min(size, MathF.Min(view.Width * 0.85f / MathF.Max(1, text.Length * 0.58f), view.Height * 0.4f)));
        if (overlay.Rec != null || overlay.Stall != null)
            using (UI.BeginContainer(new ContainerStyle { AlignX = Align.Center, AlignY = Align.Min, Width = Size.Fit, Height = Size.Fit, Margin = EdgeInsets.Top(56f) }))
            using (UI.BeginColumn(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Align = Align.Center, Spacing = 6f }))
            {
                if (overlay.Rec != null)
                    using (UI.BeginContainer(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Background = OverlayBack, Padding = new EdgeInsets(6f, 18f, 6f, 18f), BorderRadius = 8f }))
                        UI.Text(overlay.Rec, new TextStyle { FontSize = Fit(overlay.Rec, 64f), Color = OverlayRec });
                if (overlay.Stall != null)
                    using (UI.BeginContainer(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Background = OverlayBack, Padding = new EdgeInsets(4f, 14f, 4f, 14f), BorderRadius = 6f }))
                        UI.Text(overlay.Stall, new TextStyle { FontSize = Fit(overlay.Stall, 36f), Color = OverlayStall });
            }
        // The countdown: no slab over the character, the number drawn with a dark outline (reads on a
        // bright or a dark view), its line on a backing as tight as REC's.
        if (overlay.Big != null)
            using (UI.BeginContainer(new ContainerStyle { AlignX = Align.Center, AlignY = Align.Center, Width = Size.Fit, Height = Size.Fit }))
            using (UI.BeginColumn(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Align = Align.Center, Spacing = 4f }))
            {
                UI.Text(overlay.Big, new TextStyle { FontSize = Fit(overlay.Big, overlay.Big.Length <= 3 ? 220f : 96f), Color = Color.White, AlignX = Align.Center, OutlineColor = OverlayOutline, OutlineWidth = 0.3f, OutlineSoftness = 0.05f });
                if (overlay.Line != null)
                    using (UI.BeginContainer(new ContainerStyle { Width = Size.Fit, Height = Size.Fit, Background = OverlayBack, Padding = new EdgeInsets(4f, 14f, 4f, 14f), BorderRadius = 6f }))
                        UI.Text(overlay.Line, new TextStyle { FontSize = Fit(overlay.Line, 36f), Color = Color.White, AlignX = Align.Center });
            }
    }

    // ---- inspector ----

    private void LiveInspectorUI()
    {
        if (!IsRigged) return;
        using (EditorInspector.BeginSection("LIVE"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var primary = EditorStyle.Text.Primary;
            var secondary = EditorStyle.Text.Secondary;
            var on = IsLive;
            using (EditorInspector.BeginProperty("Live"))
                if (UI.Toggle(WidgetIds.LiveOn, on, EditorStyle.Inspector.Toggle) != on) SetLive(!on, LiveCapture.Port);
            EditorInspector.Tooltip(WidgetIds.LiveOn, "Pose the character from a VMC sender (a webcam tracker) on 127.0.0.1");
            // The port: edited while off, applied when Live is turned on.
            using (EditorInspector.BeginProperty("Port"))
            {
                if (on) UI.Text(string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{LiveCapture.Receiver.Port}"), secondary);
                else LiveCapture.Port = (int)EditorInspector.FloatField(WidgetIds.LivePort, LiveCapture.Port, null, 1f, 1f, 1024f, 65535f, "0");
            }
            EditorInspector.Tooltip(WidgetIds.LivePort, on ? "The port listened on (turn Live off to change it)" : "The UDP port to listen on (127.0.0.1; the tracker's VMC port), applied when Live is turned on");
            using (EditorInspector.BeginProperty("Status"))
                UI.Text(on ? LiveCapture.Status(_liveRetarget) : "off", on ? primary : secondary);
            if (on && LiveCapture.Unmapped(_liveRetarget) is { Count: > 0 } unmapped)
                using (EditorInspector.BeginProperty("Unmapped"))
                    UI.Text(string.Join(", ", unmapped.Take(6)) + (unmapped.Count > 6 ? $" (+{unmapped.Count - 6})" : ""), secondary);
            var now = LiveNow;
            var left = (int)MathF.Ceiling(Cues.Remaining(now));
            using (EditorInspector.BeginProperty(""))
            using (UI.BeginRow(EditorStyle.Control.Spacing))
            using (UI.BeginEnabled(on))
            {
                var calibrating = Cues.Pending == LiveCue.Calibrate;
                if (UI.Button(WidgetIds.LiveCalibrate, calibrating ? $"Cancel ({left})" : "Calibrate", EditorStyle.Button.Secondary))
                {
                    if (calibrating) Cues.Cancel();
                    else CalibrateIn(LiveCapture.CalibrateIn);
                }
                var recording = _recordName != null;
                var counting = Cues.Pending == LiveCue.Record;
                if (UI.Button(WidgetIds.LiveRecord, recording ? "Stop" : counting ? $"Cancel ({left})" : "Record", EditorStyle.Button.Secondary))
                {
                    if (recording || counting) StopRecord();
                    else RecordIn(null, LiveCapture.RecordIn, LiveCapture.RecordFor);
                }
            }
            EditorInspector.Tooltip(WidgetIds.LiveCalibrate, "Stand in a T-pose: at the end of the countdown that becomes the stream's rest (pressed again: cancel)");
            EditorInspector.Tooltip(WidgetIds.LiveRecord, "Record a take into " + LiveTake.FolderLabel + "/" + CharacterName + " after the countdown (Stop stops at once)");
            using (EditorInspector.BeginProperty("Calibrate in"))
                LiveCapture.CalibrateIn = EditorInspector.FloatField(WidgetIds.LiveCalibrateIn, LiveCapture.CalibrateIn, null, 1f, 0.5f, 0f, 60f, "0.#");
            EditorInspector.Tooltip(WidgetIds.LiveCalibrateIn, "Seconds from Calibrate to the calibration (time to walk back and stand in a T-pose; 0: at once)");
            using (EditorInspector.BeginProperty("Record in"))
                LiveCapture.RecordIn = EditorInspector.FloatField(WidgetIds.LiveRecordIn, LiveCapture.RecordIn, null, 1f, 0.5f, 0f, 60f, "0.#");
            EditorInspector.Tooltip(WidgetIds.LiveRecordIn, "Seconds from Record to the take's start (0: at once)");
            using (EditorInspector.BeginProperty("Length"))
                LiveCapture.RecordFor = EditorInspector.FloatField(WidgetIds.LiveRecordFor, LiveCapture.RecordFor, null, 1f, 0.5f, 0f, 600f, "0.#");
            EditorInspector.Tooltip(WidgetIds.LiveRecordFor, "A take stops by itself after this many seconds (0: until Stop)");
            using (EditorInspector.BeginProperty("Smooth"))
            {
                var smooth = UI.Toggle(WidgetIds.LiveSmooth, LiveCapture.Conventions.Smooth, EditorStyle.Inspector.Toggle);
                if (smooth != LiveCapture.Conventions.Smooth)
                {
                    LiveCapture.Conventions.Smooth = smooth;
                    LiveCapture.SettingsChanged();
                }
            }
            EditorInspector.Tooltip(WidgetIds.LiveSmooth, "Steady the live pose (One-Euro filter); takes are always raw");
            if (_lastLive.Length > 0)
                using (EditorInspector.BeginProperty(_recordName != null ? "Recording" : "Last"))
                    UI.Text(_recordName != null ? $"{_recordName} ({LiveCapture.Receiver.RecordedCount} frames in)" : _lastLive, secondary);
            StreamUI();
        }
    }

    // The stream's conventions, folded under the buttons (closed until opened; kept for the
    // session): each says what is seen when it is wrong. Applied at once, saved for next time.
    private static bool _streamOpen;
    private static readonly ButtonStyle StreamChoice = EditorStyle.Button.Secondary with { MinWidth = 30f };
    private static readonly ButtonStyle StreamChosen = EditorStyle.Button.Primary with { MinWidth = 30f };

    private static string StreamSummary()
    {
        var c = LiveCapture.Conventions;
        return string.Create(CultureInfo.InvariantCulture,
            $"{(c.LeftHanded ? "left" : "right")}, {(c.Rest == LiveRest.TPose ? "T-pose" : LiveCapture.Calibration != null ? "stream" : "stream?")}, {c.Turn:0.#}");
    }

    private void StreamUI()
    {
        var c = LiveCapture.Conventions;
        using (EditorInspector.BeginProperty("Stream"))
            if (UI.Button(WidgetIds.LiveStream, StreamSummary(), _streamOpen ? EditorAssets.Sprites.IconFoldoutClosed : EditorAssets.Sprites.IconFoldoutOpen, EditorStyle.Button.Secondary))
                _streamOpen = !_streamOpen;
        EditorInspector.Tooltip(WidgetIds.LiveStream, "How the tracker's stream is read: open when the character doesn't move as you do");
        if (!_streamOpen) return;

        const string handedTip = "Wrong when the character mirrors you: you lift your left arm and it lifts its right. Left: a Unity (VRM) sender, the usual one";
        using (EditorInspector.BeginProperty("Handed"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            if (UI.Button(WidgetIds.LiveHandedLeft, "Left", c.LeftHanded ? StreamChosen : StreamChoice)) SetHanded(true);
            if (UI.Button(WidgetIds.LiveHandedRight, "Right", c.LeftHanded ? StreamChoice : StreamChosen)) SetHanded(false);
        }
        EditorInspector.Tooltip(WidgetIds.LiveHandedLeft, handedTip);
        EditorInspector.Tooltip(WidgetIds.LiveHandedRight, handedTip);

        const string restTip = "Wrong when the character is bent or twisted while you stand straight: Calibrate first, then try this. T-pose: the sender's bones rest in a T-pose; Stream: your calibration is the rest";
        using (EditorInspector.BeginProperty("Rest"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            if (UI.Button(WidgetIds.LiveRestTPose, "T-pose", c.Rest == LiveRest.TPose ? StreamChosen : StreamChoice)) SetRest(LiveRest.TPose);
            if (UI.Button(WidgetIds.LiveRestStream, "Stream", c.Rest == LiveRest.Stream ? StreamChosen : StreamChoice)) SetRest(LiveRest.Stream);
        }
        EditorInspector.Tooltip(WidgetIds.LiveRestTPose, restTip);
        EditorInspector.Tooltip(WidgetIds.LiveRestStream, restTip);

        const string turnTip = "Wrong when the character faces away from you (180) or sideways (90, 270): turns the stream about the vertical";
        using (EditorInspector.BeginProperty("Facing"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            if (UI.Button(WidgetIds.LiveTurn0, "0", TurnStyle(0))) SetTurn(0);
            if (UI.Button(WidgetIds.LiveTurn90, "90", TurnStyle(90))) SetTurn(90);
            if (UI.Button(WidgetIds.LiveTurn180, "180", TurnStyle(180))) SetTurn(180);
            if (UI.Button(WidgetIds.LiveTurn270, "270", TurnStyle(270))) SetTurn(270);
        }
        EditorInspector.Tooltip(WidgetIds.LiveTurn0, turnTip);
        EditorInspector.Tooltip(WidgetIds.LiveTurn90, turnTip);
        EditorInspector.Tooltip(WidgetIds.LiveTurn180, turnTip);
        EditorInspector.Tooltip(WidgetIds.LiveTurn270, turnTip);

        using (EditorInspector.BeginProperty(""))
            if (UI.Button(WidgetIds.LiveStreamReset, "Reset", EditorStyle.Button.Secondary)) ResetStream();
        EditorInspector.Tooltip(WidgetIds.LiveStreamReset, "Back to the defaults: left-handed, T-pose rest, turn 0");
    }

    private static ButtonStyle TurnStyle(float turn) => MathF.Abs(LiveCapture.Conventions.Turn - turn) < 0.01f ? StreamChosen : StreamChoice;

    private void SetHanded(bool left)
    {
        if (LiveCapture.Conventions.LeftHanded == left) return;
        LiveCapture.Conventions.LeftHanded = left;
        _liveRetarget?.Reset();
        LiveCapture.SettingsChanged();
    }

    private void SetRest(LiveRest rest)
    {
        if (LiveCapture.Conventions.Rest == rest) return;
        LiveCapture.Conventions.Rest = rest;
        _liveRetarget?.Reset();
        LiveCapture.SettingsChanged();
    }

    private void SetTurn(float turn)
    {
        turn = ((turn % 360f) + 360f) % 360f;
        if (LiveCapture.Conventions.Turn == turn) return;
        LiveCapture.Conventions.Turn = turn;
        _liveRetarget?.Reset();
        LiveCapture.SettingsChanged();
    }

    private void ResetStream()
    {
        LiveCapture.ResetConventions();
        _liveRetarget?.Reset();
        LiveCapture.SettingsChanged();
    }

    // ---- state, verbs ----

    private JsonObject LiveState()
    {
        var state = LiveCapture.State(_liveOn ? _liveRetarget : _liveRetarget ?? (_pose.Rig is { } rig ? new LiveRetarget(rig) : null));
        state["document"] = _document.Name;
        state["live"] = IsLive;
        state["livePoses"] = _pose.LivePoses;
        state["recordingTake"] = _recordName;
        state["last"] = _lastLive;
        state["takesFolder"] = TakesFolder;
        var now = LiveNow;
        var overlay = CurrentOverlay();
        state["countdown"] = Cues.Pending == LiveCue.None ? null : new JsonObject
        {
            ["cue"] = Cues.Pending == LiveCue.Calibrate ? "calibrate" : "record",
            ["leftMs"] = Math.Round(Cues.Remaining(now) * 1000),
            ["name"] = Cues.PendingName,
            ["length"] = Cues.PendingLength,
        };
        state["recordElapsed"] = Cues.Recording ? Math.Round(Cues.Elapsed(now), 3) : null;
        state["recordLength"] = Cues.Recording ? Cues.RecordLength : null;
        state["calibrateIn"] = LiveCapture.CalibrateIn;
        state["recordIn"] = LiveCapture.RecordIn;
        state["recordFor"] = LiveCapture.RecordFor;
        state["beeps"] = LiveCapture.Beeps;
        state["overlay"] = overlay.IsEmpty ? null : new JsonObject
        {
            ["big"] = overlay.Big,
            ["line"] = overlay.Line,
            ["rec"] = overlay.Rec,
            ["stall"] = overlay.Stall,
        };
        state["renamingTake"] = _renamingTake;
        state["streamOpen"] = _streamOpen;
        state["lastRetake"] = LastRetake?.DeepClone();
        state["describeBest"] = LastDescribe?["best"]?.DeepClone();
        state["takes"] = new JsonArray([.. _pose.Clips.Where(c => c.IsTake).Select(c => (JsonNode)new JsonObject
        {
            ["name"] = c.Name,
            ["frames"] = (int)MathF.Round(c.EndFrame) + 1,
            ["seconds"] = Math.Round(c.Duration, 3),
        })]);
        if (_lastTake is { } take)
            state["lastTake"] = new JsonObject
            {
                ["anim"] = take.Anim,
                ["json"] = take.Json,
                ["raw"] = take.Raw,
                ["frames"] = take.Frames,
                ["received"] = take.Received,
            };
        return state;
    }

    private const string LiveUsage = "meshlive: on [port] | off | port <n> | status | calibrate [seconds] | calibrate cancel | " +
        "record start [name] [--in s] [--for s] | record stop | record cancel | log <file> [seconds] | log stop | " +
        "handed left|right | rest tpose|stream | turn <deg> | reset | stream open|close | smooth on|off | raw on|off | send <mesh> <clip> [seconds] [port] [lead] | send stop | " +
        "replay <file.vmc|take> [--speed x] [--loop true] [--from s] [--for s] | replay step <n> | replay speed <x> | replay resume | replay stop | " +
        "describe [file.vmc|take] [--at s] [--out file] | retake <take> [--write true] | takes | " +
        "take rename <name> [<new>] | take delete <name> | take menu <name> | " +
        "expect receiving | expect mapped <n> | expect joint <bone> rotated <deg> [tolerance] | expect take <name> frames <n> | expect no take <name> | " +
        "expect overlay <text>|none | expect recording on|off | expect stream <left|right> <tpose|stream> <turn> | expect replay playing|stopped|held <n> | " +
        "expect describe <left|right> <tpose|stream> | expect retake below|above <deg>";

    private static string? RunLiveVerb(string[] args)
    {
        if (args.Length < 2) return LiveUsage;
        var verb = args[1].ToLowerInvariant();
        // What needs no character: the stream's conventions, the log, the test sender.
        switch (verb)
        {
            case "handed" when args.Length > 2 && args[2].ToLowerInvariant() is "left" or "right":
                LiveCapture.Conventions.LeftHanded = args[2].Equals("left", StringComparison.OrdinalIgnoreCase);
                _animEditor?._liveRetarget?.Reset();
                LiveCapture.SettingsChanged();
                return null;
            case "rest" when args.Length > 2 && args[2].ToLowerInvariant() is "tpose" or "stream":
                LiveCapture.Conventions.Rest = args[2].Equals("tpose", StringComparison.OrdinalIgnoreCase) ? LiveRest.TPose : LiveRest.Stream;
                _animEditor?._liveRetarget?.Reset();
                LiveCapture.SettingsChanged();
                return null;
            case "turn" when args.Length > 2 && TryFloat(args[2], out var turn):
                LiveCapture.Conventions.Turn = ((turn % 360f) + 360f) % 360f;
                _animEditor?._liveRetarget?.Reset();
                LiveCapture.SettingsChanged();
                return null;
            case "smooth" when args.Length > 2 && OnOff(args[2]) is { } smooth:
                LiveCapture.Conventions.Smooth = smooth;
                LiveCapture.SettingsChanged();
                return null;
            case "reset":
                LiveCapture.ResetConventions();
                _animEditor?._liveRetarget?.Reset();
                LiveCapture.SettingsChanged();
                return null;
            case "stream" when args.Length > 2 && args[2].ToLowerInvariant() is "open" or "close":
                _streamOpen = args[2].Equals("open", StringComparison.OrdinalIgnoreCase);
                return null;
            case "replay" when args.Length > 2:
                return Replay(args);
            case "describe":
                return Describe(args);
            case "raw" when args.Length > 2 && OnOff(args[2]) is { } raw:
                LiveCapture.KeepRaw = raw;
                return null;
            case "port" when args.Length > 2:
            {
                var port = Int(args[2]);
                if (port <= 0 || port > 65535) return $"meshlive: `{args[2]}` is not a port";
                // Applied when LIVE is turned on (as the panel's field).
                LiveCapture.Port = port;
                return null;
            }
            case "log" when args.Length > 2 && args[2].Equals("stop", StringComparison.OrdinalIgnoreCase):
                LiveCapture.Receiver.StopLog();
                return null;
            case "log" when args.Length > 2:
            {
                if (!LiveCapture.Receiver.Running) return "meshlive: not listening (meshlive on first)";
                var path = Path.IsPathRooted(args[2]) ? args[2] : Path.Combine(Project.Path, args[2]);
                var seconds = args.Length > 3 && TryFloat(args[3], out var s) ? s : float.PositiveInfinity;
                LiveCapture.Receiver.StartLog(path, seconds);
                Log.Info($"meshlive: logging the stream to {path}{(float.IsFinite(seconds) ? $" for {seconds} s" : "")}");
                return null;
            }
            case "send" when args.Length > 2 && args[2].Equals("stop", StringComparison.OrdinalIgnoreCase):
                LiveCapture.StopSending();
                return null;
            case "send" when args.Length > 3:
            {
                var path = Path.IsPathRooted(args[2]) ? args[2] : Path.Combine(Project.Path, args[2]);
                VmcSender sender;
                try { sender = VmcSender.Load(path, args[3]); }
                catch (Exception e) when (e is IOException or InvalidDataException or KdlException) { return "meshlive: send: " + e.Message; }
                var seconds = args.Length > 4 && TryFloat(args[4], out var sec) ? sec : -1f;
                var port = args.Length > 5 ? Int(args[5]) : LiveCapture.Port;
                var lead = args.Length > 6 && TryFloat(args[6], out var l) ? l : 1f;
                sender.Loops = true;
                LiveCapture.Send(sender, port, 30f, seconds, lead);
                return null;
            }
        }
        // `on` acts on the editor shown; the rest on the editor LIVE is on in (suspended under a
        // nested editor, it still is), else the one shown.
        MeshEditor? editor;
        if (verb != "on" && LiveCapture.Owner is MeshEditor owner) editor = owner;
        else if (AnimEditor("meshlive", out var error) is { } shown) editor = shown;
        else return error;
        editor.SyncPose();
        switch (verb)
        {
            case "on":
            {
                var port = args.Length > 2 ? Int(args[2]) : LiveCapture.Port;
                if (port <= 0 || port > 65535) return $"meshlive: `{args[2]}` is not a port";
                return editor.SetLive(true, port) ? null : "meshlive: " + editor._lastLive;
            }
            case "off":
                editor.SetLive(false, LiveCapture.Port);
                return null;
            case "status":
                Log.Info("meshlive: " + editor.LiveState().ToJsonString());
                return null;
            case "calibrate" when args.Length > 2 && args[2].Equals("cancel", StringComparison.OrdinalIgnoreCase):
                if (Cues.Pending == LiveCue.Calibrate) Cues.Cancel();
                return null;
            case "calibrate":
            {
                var seconds = LiveCapture.CalibrateIn;
                if (args.Length > 2 && !TryFloat(args[2], out seconds)) return LiveUsage;
                return editor.CalibrateIn(seconds);
            }
            case "record" when args.Length > 2 && args[2].Equals("start", StringComparison.OrdinalIgnoreCase):
            {
                string? name = null;
                var seconds = LiveCapture.RecordIn;
                var length = LiveCapture.RecordFor;
                for (var i = 3; i < args.Length; i++)
                {
                    if (args[i] == "--in" && i + 1 < args.Length && TryFloat(args[i + 1], out var s)) { seconds = s; i++; }
                    else if (args[i] == "--for" && i + 1 < args.Length && TryFloat(args[i + 1], out var f)) { length = f; i++; }
                    else if (!args[i].StartsWith("--", StringComparison.Ordinal) && name == null) name = args[i];
                    else return LiveUsage;
                }
                return editor.RecordIn(name, seconds, length);
            }
            case "record" when args.Length > 2 && args[2].ToLowerInvariant() is "stop" or "cancel":
                return editor.StopRecord();
            case "take" when args.Length > 4 && args[2].Equals("rename", StringComparison.OrdinalIgnoreCase):
                return editor.RenameTake(args[3], args[4]);
            case "take" when args.Length == 4 && args[2].Equals("rename", StringComparison.OrdinalIgnoreCase):
                // The menu's Rename: the box in the inspector.
                if (!editor.IsTakeName(args[3])) return $"meshlive: no take `{args[3]}`";
                editor.BeginTakeRename(args[3]);
                return null;
            case "take" when args.Length > 3 && args[2].Equals("delete", StringComparison.OrdinalIgnoreCase):
                return editor.DeleteTake(args[3]);
            case "take" when args.Length > 3 && args[2].Equals("menu", StringComparison.OrdinalIgnoreCase):
                if (!editor.IsTakeName(args[3])) return $"meshlive: no take `{args[3]}`";
                editor.TakeMenu(args[3]);
                return null;
            case "retake" when args.Length > 2:
            {
                if (editor._pose.Rig is not { } retakeRig) return "meshlive: no rig to retarget onto";
                var write = Flag(args, "--write") is { } w && OnOff(w) == true;
                return editor.Retake(args[2], write, retakeRig);
            }
            case "takes":
                Log.Info("meshlive: takes in " + editor.TakesFolder + ": " + string.Join(", ", editor._pose.Clips.Where(c => c.IsTake).Select(c => $"{c.Name} ({c.EndFrame + 1:0} frames)")));
                return null;
            case "expect" when args.Length > 2:
                return editor.ExpectLive(args);
        }
        return LiveUsage;
    }

    // `--name value` among a verb's words (null: not given).
    private static string? Flag(string[] args, string name)
    {
        for (var i = 2; i < args.Length - 1; i++)
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    // A log named by path (from the project root) or by a take's name (the shown character's).
    private static string? FindLog(string name)
    {
        var path = Path.IsPathRooted(name) ? name : Path.Combine(Project.Path, name);
        if (File.Exists(path)) return path;
        var editor = LiveCapture.Owner as MeshEditor ?? _animEditor;
        if (editor != null)
        {
            var take = Path.Combine(editor.TakesFolder, Path.GetFileNameWithoutExtension(name) + ".vmc");
            if (File.Exists(take)) return take;
        }
        return null;
    }

    // ---- studying a session: replay, describe, retake ----

    private static string? Replay(string[] args)
    {
        var what = args[2].ToLowerInvariant();
        switch (what)
        {
            case "stop":
                LiveCapture.StopReplay();
                return null;
            case "step" when args.Length > 3:
            {
                if (LiveCapture.Replay is not { } replay || !LiveCapture.Replaying) return "meshlive: replay step: no replay playing";
                replay.Hold(Int(args[3]));
                Log.Info($"meshlive: replay holds frame {replay.Held} of {replay.Frames.Count} ({replay.Frames[replay.Held].Time - replay.Start:0.###} s)");
                return null;
            }
            case "resume":
            {
                if (LiveCapture.Replay is not { } replay || !LiveCapture.Replaying) return "meshlive: replay resume: no replay playing";
                if (replay.Speed <= 0) replay.Speed = 1f;
                replay.Hold(-1);
                return null;
            }
            case "speed" when args.Length > 3 && TryFloat(args[3], out var speed):
            {
                if (LiveCapture.Replay is not { } replay || !LiveCapture.Replaying) return "meshlive: replay speed: no replay playing";
                replay.Speed = Math.Max(0f, speed);
                if (speed <= 0 && replay.Held < 0) replay.Hold(replay.FrameAt(replay.Start + replay.Position));
                return null;
            }
        }
        if (!LiveCapture.Receiver.Running) return "meshlive: replay: LIVE is off (meshlive on first)";
        if (FindLog(args[2]) is not { } path) return $"meshlive: replay: no log `{args[2]}` (a .vmc path from the project root, or a take's name)";
        VmcReplay loaded;
        try { loaded = VmcReplay.Load(path); }
        catch (IOException e) { return "meshlive: replay: " + e.Message; }
        if (loaded.Frames.Count == 0) return $"meshlive: replay: {path} holds no frames";
        if (Flag(args, "--speed") is { } sp)
            if (TryFloat(sp, out var v)) loaded.Speed = Math.Max(0f, v); else return $"meshlive: replay: `{sp}` is not a speed";
        if (Flag(args, "--loop") is { } lp) loaded.Loop = OnOff(lp) == true;
        if (Flag(args, "--from") is { } fr && TryFloat(fr, out var from)) loaded.From = from;
        if (Flag(args, "--for") is { } fo && TryFloat(fo, out var span)) loaded.For = span;
        LiveCapture.StartReplay(loaded);
        return null;
    }

    private static string? Describe(string[] args)
    {
        var editor = LiveCapture.Owner as MeshEditor ?? _animEditor;
        var rig = editor?._pose.Rig;
        double? at = Flag(args, "--at") is { } a && TryFloat(a, out var t) ? t : null;
        JsonObject result;
        var file = args.Length > 2 && !args[2].StartsWith("--", StringComparison.Ordinal) ? args[2] : null;
        if (file != null)
        {
            if (FindLog(file) is not { } path) return $"meshlive: describe: no log `{file}` (a .vmc path from the project root, or a take's name)";
            result = LiveDescribe.DescribeLog(path, rig, at);
        }
        else
        {
            var r = LiveCapture.Receiver;
            if (!r.Running) return "meshlive: describe: LIVE is off (meshlive on, or name a .vmc)";
            var frames = r.Recent();
            if (frames.Count == 0) return "meshlive: describe: no frames yet";
            var source = new LiveDescribe.Source { Name = "live", Sender = r.Sender, Packets = r.Packets, FramesTotal = r.Frames, BonesSeen = r.BonesSeen, Unknown = r.UnknownBones };
            result = LiveDescribe.Describe(frames, source, rig, at.HasValue ? at.Value : null);
        }
        var text = result.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        if (Flag(args, "--out") is { } outPath)
        {
            var full = Path.IsPathRooted(outPath) ? outPath : Path.Combine(Project.Path, outPath);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(full))!);
            File.WriteAllText(full, text);
        }
        LastDescribe = result;
        Log.Info("meshlive: describe:\n" + text);
        return null;
    }

    public static JsonObject? LastDescribe { get; private set; }

    private string? Retake(string name, bool write, Rig rig)
    {
        var live = _liveRetarget != null && ReferenceEquals(_liveRetarget.Rig, rig) ? _liveRetarget : null;
        if (live == null)
        {
            live = new LiveRetarget(rig) { Conventions = LiveCapture.Conventions };
            live.SetCalibration(LiveCapture.Calibration, null);
        }
        var result = LiveTake.Retake(live, TakesFolder, name, write);
        if (result.Error != null) return "meshlive: retake: " + result.Error;
        if (write)
        {
            _pose.SetTakesFolder(TakesFolder);
            _pose.Rebake();
        }
        _lastLive = string.Create(CultureInfo.InvariantCulture,
            $"{name} {(write ? "retargeted again" : "would change")}: worst {result.WorstDegrees:0.##} deg ({result.WorstJoint ?? "-"} at frame {result.WorstFrame}), mean {result.MeanDegrees:0.##}");
        LastRetake = LiveTake.RetakeJson(result);
        Log.Info("meshlive: retake: " + LastRetake.ToJsonString());
        return null;
    }

    public static JsonObject? LastRetake { get; private set; }

    private string? ExpectLive(string[] args)
    {
        var receiver = LiveCapture.Receiver;
        switch (args[2].ToLowerInvariant())
        {
            case "stream" when args.Length > 5:
            {
                // expect stream <left|right> <tpose|stream> <turn>
                var c = LiveCapture.Conventions;
                var have = string.Create(CultureInfo.InvariantCulture, $"{(c.LeftHanded ? "left" : "right")} {(c.Rest == LiveRest.TPose ? "tpose" : "stream")} {c.Turn:0.#}");
                var want = string.Join(' ', args[3..6]).ToLowerInvariant();
                return have == want ? null : $"meshlive: expected the stream read as {want}, it is {have}";
            }
            case "replay" when args.Length > 3:
            {
                var playing = LiveCapture.Replaying;
                return args[3].ToLowerInvariant() switch
                {
                    "playing" => playing ? null : "meshlive: expected a replay playing",
                    "stopped" => playing ? "meshlive: expected no replay playing" : null,
                    "held" when args.Length > 4 => LiveCapture.Replay?.Held == Int(args[4]) ? null : $"meshlive: expected the replay to hold frame {args[4]}, it holds {LiveCapture.Replay?.Held}",
                    _ => "meshlive: expect replay playing|stopped|held <n>",
                };
            }
            case "describe" when args.Length > 4:
            {
                // expect describe <left|right> <tpose|stream>: the best reading of the last describe
                if (LastDescribe?["readings"] is not JsonArray { Count: > 0 } readings) return "meshlive: no describe yet";
                var best = readings[0]!;
                var got = $"{best["handed"]} {best["rest"]}";
                return got == $"{args[3]} {args[4]}".ToLowerInvariant() ? null : $"meshlive: expected the best reading {args[3]} {args[4]}, it is {got} ({best["target"]}, {best["score"]} deg)";
            }
            case "retake" when args.Length > 4 && TryFloat(args[4], out var limit):
            {
                // expect retake below|above <deg>: the last retake's worst joint
                if (LastRetake?["worstDeg"]?.GetValue<double>() is not { } worst) return "meshlive: no retake yet";
                return args[3].ToLowerInvariant() switch
                {
                    "below" => worst < limit ? null : $"meshlive: expected the retake's worst change below {limit} deg, it is {worst} ({LastRetake["worstJoint"]})",
                    "above" => worst > limit ? null : $"meshlive: expected the retake's worst change above {limit} deg, it is {worst}",
                    _ => "meshlive: expect retake below|above <deg>",
                };
            }
            case "receiving":
                return IsLive && receiver.LastFrameAge < 1.0 && _pose.LivePoses > 0 ? null
                    : $"meshlive: expected a live pose from a sender ({LiveCapture.Status(_liveRetarget)}; live {IsLive}, poses {_pose.LivePoses})";
            case "mapped" when args.Length > 3:
            {
                var frame = receiver.Latest(out _);
                var mapped = frame != null && _liveRetarget != null ? _liveRetarget.MappedIn(frame) : 0;
                return mapped == Int(args[3]) ? null : $"meshlive: expected {args[3]} bones mapped, the last frame maps {mapped} ({LiveCapture.Status(_liveRetarget)})";
            }
            case "joint" when args.Length > 5 && args[4].Equals("rotated", StringComparison.OrdinalIgnoreCase):
            {
                _pose.Evaluate();
                var rig = _pose.Rig;
                var joint = rig?.FindJoint(args[3]) ?? -1;
                if (rig == null || joint < 0) return $"meshlive: no bone `{args[3]}`";
                if (!TryFloat(args[5], out var want)) return LiveUsage;
                var tolerance = args.Length > 6 && TryFloat(args[6], out var t) ? t : 5f;
                // The bone's turn from its rest, in model space, as the view shows it.
                Matrix4x4.Decompose(_pose.World[joint], out _, out var now, out _);
                Matrix4x4.Decompose(rig.RestModel[joint], out _, out var rest, out _);
                var dot = MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(now), Quaternion.Normalize(rest))));
                var degrees = 2f * MathF.Acos(dot) * 180f / MathF.PI;
                return MathF.Abs(degrees - want) <= tolerance ? null
                    : string.Create(CultureInfo.InvariantCulture, $"meshlive: `{args[3]}` is turned {degrees:0.#} deg from its rest, expected {want} (tolerance {tolerance})");
            }
            case "no" when args.Length > 4 && args[3].Equals("take", StringComparison.OrdinalIgnoreCase):
                return IsTakeName(args[4]) || LiveTake.List(TakesFolder).Exists(p => Path.GetFileNameWithoutExtension(p) == args[4])
                    ? $"meshlive: take `{args[4]}` is still there" : null;
            case "recording" when args.Length > 3 && OnOff(args[3]) is { } recording:
                return (_recordName != null) == recording ? null : $"meshlive: expected recording {args[3]}, it is {(_recordName != null ? "on (" + _recordName + ")" : "off")}";
            case "overlay" when args.Length > 3:
            {
                var overlay = CurrentOverlay();
                var shown = string.Join(" | ", new[] { overlay.Big, overlay.Line, overlay.Rec, overlay.Stall }.Where(t => t != null));
                var want = string.Join(" ", args.Skip(3));
                if (want.Equals("none", StringComparison.OrdinalIgnoreCase)) return overlay.IsEmpty ? null : $"meshlive: expected no overlay, it shows `{shown}`";
                return shown.Contains(want, StringComparison.OrdinalIgnoreCase) ? null : $"meshlive: expected the overlay to show `{want}`, it shows `{shown}`";
            }
            case "take" when args.Length > 5 && args[4].Equals("frames", StringComparison.OrdinalIgnoreCase):
            {
                var clip = _pose.Clips.Find(c => c.IsTake && c.Name == args[3]);
                if (clip == null) return $"meshlive: no take `{args[3]}` ({string.Join(", ", _pose.Clips.Where(c => c.IsTake).Select(c => c.Name))})";
                var frames = (int)MathF.Round(clip.EndFrame) + 1;
                return frames == Int(args[5]) ? null : $"meshlive: take `{args[3]}` has {frames} frames, expected {args[5]}";
            }
        }
        return LiveUsage;
    }
}
