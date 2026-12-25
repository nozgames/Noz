//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Ragdoll mode's impact test (a test, nothing saved or undoable): the document's ragdoll as it
//  is in memory, held standing in a pose until it is shot, then killed into a ragdoll the way the
//  game does it (MeshRagdollPlay over the engine's RagdollImpacts and RagdollSim), the skin
//  following its bodies.
//
//    arm         Space or the inspector's Arm: built from the document now (unsaved edits count; a
//                mesh without bodies says so), held in the Pose chosen in the inspector (Bind
//                pose, or a clip at a frame, evaluated as the pose preview does) with the Speed
//                (m/s along the model's forward: -Z turned back by the .meta's [mesh] yaw) it
//                inherits when it goes, times the project's `inherit` share. The floor is the
//                skin's lowest rest point; the grid is drawn at that height while it runs (put
//                back after).
//    shoot       a click on the skin (the skinned triangles where they are drawn, posed or
//                ragdolled) with the inspector's Preset at its Strength (N s; the field starts at
//                the preset's value): a point preset hits along the view ray at the point hit (a
//                spread preset casts its count pellets in its cone round the ray, each that
//                lands a hit); a blast goes off at the point hit, or where the ray meets the
//                floor. A miss does nothing. The first shot starts the hit window (the project's
//                `window`, RagdollSettings.HitWindow): every shot until it ends stacks, then the
//                body is released from the held pose with all of them (as a game's kill takes
//                its hits within the window before the killing one). After the release a shot
//                pushes the ragdoll at once. Each shot shows a mark for a couple of seconds.
//    replay      P or the inspector's Replay: the last run's shots again from the same pose, at
//                the same moments; each at the Strength now when the Preset now is the one it was
//                made with (tweak the impulse and compare), else at the strength it was made
//                with. An unedited document gives the same particles bit for bit; an edited one
//                (masses, limits) takes each point from its joint where the body is then.
//    slow motion T or the inspector's toggle: 0.25x time.
//    reset       Space or Escape: a shot test back to the held pose; an armed one (nothing shot)
//                off. Leaving the mode, and any edit (anything that replaces the document's
//                Source), stops it first.
//
//  Script verb (under `meshragdoll`; Ragdoll mode on):
//    arm [<clip> <frame>] [<speed>] [live]   held in the pose (no clip: the bind pose), its clock held
//                                            for `step` (live: real time, as Space)
//    hit <x> <y> [preset] [strength]         a shot at view pixels (the click's handler)
//    hitbone <bone> [preset] [strength]      a real click on the bone's middle where it is drawn now
//    blastat <x> <y> <z> [preset] [strength] a blast there (world)
//    preset <name> [strength] | strength <N s> | replay | slowmo on|off | step <s> | reset | off
//    keep                                    the particles now (for expect kept)
//    expect off|armed|stacking|released|falling|asleep | expect hits|blasts|shots|wakes <n> |
//    expect above|below <bone> <y> | expect moved <m> | expect kept [tol] (the particles as kept)
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId RagdollPlay { get; }
        public static partial WidgetId RagdollReplay { get; }
        public static partial WidgetId RagdollSlowMotion { get; }
        public static partial WidgetId RagdollPose { get; }
        public static partial WidgetId RagdollPoseFrame { get; }
        public static partial WidgetId RagdollSpeed { get; }
        public static partial WidgetId RagdollPreset { get; }
        public static partial WidgetId RagdollStrength { get; }
    }

    // The test's choices (for the editor session).
    private static MeshRagdollImpactConfig? _impactConfig;
    private static string? _impactPreset;
    private static float _impactStrength;
    private static string? _armClip;                // null: the bind pose
    private static float _armFrame;
    private static float _armSpeed;
    private static bool _slowMotion;

    private readonly MeshRagdollPlay _ragdollPlay = new();
    private readonly MeshPose _armPose = new();
    private readonly List<RagdollMark> _impactMarks = [];
    private List<MeshRagdollShot> _lastShots = [];
    private (string? Clip, float Frame, float Speed) _lastArm;
    private MeshFile? _lastShotsSource;
    private (string? Clip, float Frame, float Speed) _runArm;
    private uint _shotSeed = 1;
    private bool _playShown;                // the surface shows the test's positions
    private int _playSurfaceRevision = -1;
    private int _playOverlayRevision = -1;
    private int _playRebuilds = -1;
    private Vector3 _playGridCenter;
    private Vector3 _playStartCentre;
    private string _lastPlay = "none";
    private Vector3[] _keptParticles = [];

    private bool IsRagdollPlaying => _ragdollPlay.Active;

    private static MeshRagdollImpactConfig ImpactConfig
    {
        get
        {
            if (_impactConfig != null) return _impactConfig;
            _impactConfig = MeshRagdollImpactConfig.Load();
            foreach (var problem in _impactConfig.Problems) Log.Warning($"editor.cfg [{MeshRagdollImpactConfig.Section}] {problem}");
            return _impactConfig;
        }
    }

    private static MeshRagdollImpactPreset CurrentPreset
    {
        get
        {
            var config = ImpactConfig;
            var preset = _impactPreset != null ? config.Find(_impactPreset) : null;
            if (preset != null) return preset;
            preset = config.Presets[0];
            _impactPreset = preset.Name;
            _impactStrength = preset.Impulse;
            return preset;
        }
    }

    private static void ChoosePreset(MeshRagdollImpactPreset preset)
    {
        _impactPreset = preset.Name;
        _impactStrength = preset.Impulse;
    }

    private string PlayState => _ragdollPlay.Phase switch
    {
        RagdollTestPhase.Off => "off",
        RagdollTestPhase.Armed => "armed",
        RagdollTestPhase.Stacking => "stacking",
        _ => _ragdollPlay.Asleep ? "asleep" : "falling",
    };

    // ---- arm, stop ----

    // Held in the chosen pose (the arm's: clip or null, frame, speed). held: its clock held for
    // `step` (scripts).
    private bool ArmRagdollTest(string? clip, float frame, float speed, bool held = false)
    {
        StopRagdollPlay();
        if (_document.Rig is not { } rig)
        {
            Log.Info("ragdoll test: the rig doesn't build");
            return false;
        }
        EndRagdollEdits();
        if (View.IsTransforming) View.Transform.Cancel();

        // The held pose: a clip's frame as the pose preview evaluates it, else the bind pose.
        ReadOnlySpan<Matrix4x4> world = default;
        ReadOnlySpan<Vector3> positions = default;
        if (clip != null)
        {
            _armPose.Sync(_document.Source, rig, _document.RigError, _animationRate);
            _armPose.EditsFor = _pose.EditsFor;
            _armPose.BaseEditsFor = _pose.BaseEditsFor;
            _armPose.LoopFor = _pose.LoopFor;
            _armPose.Invalidate();
            var index = _armPose.FindClip(clip);
            if (index < 0 || !_armPose.Choose(index, play: false) || !_armPose.SetFrame(frame))
            {
                _lastPlay = $"didn't arm: no clip `{clip}`";
                Log.Info("ragdoll test: " + _lastPlay);
                return false;
            }
            _armPose.Evaluate();
            world = _armPose.World;
            positions = _armPose.Positions;
        }
        var inherited = ModelForward() * (speed * ImpactConfig.Inherit);
        inherited.Y = MathF.Max(inherited.Y, 0f);
        if (!_ragdollPlay.Arm(_document.Source, rig, world, positions, inherited, out var error))
        {
            _lastPlay = "didn't arm: " + error;
            Log.Info("ragdoll test: " + error);
            return false;
        }
        _ragdollPlay.Settings.HitWindow = ImpactConfig.Window;
        _ragdollPlay.TimeScale = _slowMotion ? MeshRagdollPlay.SlowMotion : 1f;
        if (held) _ragdollPlay.StepFor(0f);
        _runArm = (clip, frame, speed);
        _impactMarks.Clear();
        _playShown = true;
        _playSurfaceRevision = _playOverlayRevision = -1;
        _playGridCenter = View.GridCenter;
        View.GridCenter = new Vector3(_playGridCenter.X, _ragdollPlay.Floor, _playGridCenter.Z);
        _playStartCentre = _ragdollPlay.Centre;
        _ragdollHover = RagdollHandle.None;
        _lastPlay = string.Create(CultureInfo.InvariantCulture,
            $"armed in {(clip == null ? "the bind pose" : $"{clip} frame {frame:0.##}")}, speed {speed:0.##} m/s, floor y {_ragdollPlay.Floor:0.###} ({_ragdollPlay.Rig!.BodyCount} bodies, {_ragdollPlay.Rig.PointCount} particles)");
        Log.Info("ragdoll test: " + _lastPlay);
        return true;
    }

    private bool ArmRagdollTest(bool held = false) => ArmRagdollTest(_armClip, _armFrame, _armSpeed, held);

    // The model's forward in the source's space: the engine's -Z (yaw 0) turned back by the
    // import's [mesh] yaw.
    private Vector3 ModelForward()
    {
        var meta = PropertySet.LoadFile(_document.Path + ".meta");
        var yaw = MeshImportOptions.FromMeta(meta).Yaw * (MathF.PI / 180f);
        return Vector3.Normalize(Vector3.Transform(-Vector3.UnitZ, Matrix4x4.CreateRotationY(-yaw)));
    }

    // Off (nothing running: nothing to do).
    private void StopRagdollPlay()
    {
        if (_ragdollPlay.Active || _playShown)
            _lastPlay = $"stopped after {_ragdollPlay.Steps} steps";
        _ragdollPlay.Stop();
        if (!_playShown) return;
        _playShown = false;
        _surface.ResetPositions();
        _overlay.ResetPositions();
        _playSurfaceRevision = _playOverlayRevision = _playRebuilds = -1;
        View.GridCenter = _playGridCenter;
        View.StatusText = null;
    }

    // Space / Escape: off when armed and nothing shot, else back to the held pose.
    private void ToggleRagdollPlay()
    {
        if (_ragdollPlay.Phase == RagdollTestPhase.Armed) StopRagdollPlay();
        else if (_ragdollPlay.Active) ArmRagdollTest(_runArm.Clip, _runArm.Frame, _runArm.Speed, _ragdollPlay.Held);
        else ArmRagdollTest();
    }

    private void ToggleSlowMotion()
    {
        _slowMotion = !_slowMotion;
        _ragdollPlay.TimeScale = _slowMotion ? MeshRagdollPlay.SlowMotion : 1f;
    }

    // The last run's shots again from its pose (see the header for the strength rule).
    private bool ReplayRagdollTest(bool held = false)
    {
        if (_lastShots.Count == 0)
        {
            _lastPlay = "replay: nothing shot yet";
            return false;
        }
        var shots = _lastShots;
        var (clip, frame, speed) = _lastArm;
        var edited = !ReferenceEquals(_document.Source, _lastShotsSource);
        if (!ArmRagdollTest(clip, frame, speed, held)) return false;
        var preset = CurrentPreset;
        var again = new List<MeshRagdollShot>(shots.Count);
        foreach (var shot in shots)
        {
            var s = shot;
            if (string.Equals(s.Preset, preset.Name, StringComparison.OrdinalIgnoreCase)) s.Impulse = _impactStrength;
            again.Add(s);
        }
        _ragdollPlay.Schedule(again, fromJoints: edited);
        _lastShots = shots;
        foreach (var s in again)
            if (s.Tick < 0) Mark(_ragdollPlay.PointNow(s), s);
        _lastPlay = $"replay of {shots.Count} shots{(edited ? " (the document edited: points from their joints)" : "")}";
        return true;
    }

    // ---- shots ----

    private void ShootAtPixel(Vector2 pixel)
    {
        if (!_ragdollPlay.Active) return;
        var (origin, dir) = View.TransformView.Ray(pixel);
        var preset = CurrentPreset;
        var made = 0;
        if (preset.Kind == RagdollImpactKind.Blast)
        {
            if (!_ragdollPlay.Raycast(origin, dir, out var point, out _))
            {
                if (MathF.Abs(dir.Y) < 1e-4f || (_ragdollPlay.Floor - origin.Y) / dir.Y is not (var t and > 0f))
                {
                    _lastPlay = $"{preset.Name}: missed the body and the floor";
                    return;
                }
                point = origin + dir * t;
            }
            if (Shoot(new MeshRagdollShot { Kind = RagdollImpactKind.Blast, Preset = preset.Name, Impulse = _impactStrength, Reach = preset.Reach, Point = point, Joint = -1, Direction = dir }))
                made++;
        }
        else
        {
            var seed = _shotSeed++;
            for (var k = 0; k < preset.Count; k++)
            {
                var d = RagdollImpacts.SpreadDirection(dir, preset.Cone, preset.Count, k, seed);
                if (!_ragdollPlay.Raycast(origin, d, out var point, out var joint)) continue;
                if (Shoot(new MeshRagdollShot
                {
                    Kind = RagdollImpactKind.Point, Preset = preset.Name, Impulse = _impactStrength, Point = point, Joint = joint,
                    Local = _ragdollPlay.LocalOn(joint, point), Direction = d,
                }))
                    made++;
            }
        }
        _lastPlay = made == 0
            ? $"{preset.Name}: missed"
            : string.Create(CultureInfo.InvariantCulture, $"{preset.Name}: {made} {(preset.Kind == RagdollImpactKind.Blast ? "blast" : made == 1 ? "hit" : "hits")} at {_impactStrength:0.#} N s ({PlayState})");
    }

    private bool Shoot(MeshRagdollShot shot)
    {
        if (!_ragdollPlay.Shoot(shot)) return false;
        _lastShots = [.. _ragdollPlay.Shots];
        _lastArm = _runArm;
        _lastShotsSource = _ragdollPlay.Source;
        Mark(shot.Point, shot);
        return true;
    }

    private void Mark(Vector3 point, in MeshRagdollShot shot) =>
        _impactMarks.Add(new RagdollMark(point, shot.Direction, shot.Kind, shot.Reach, 0f));

    // ---- input (UpdateRagdollInput, after a handle drag) ----

    // Space arms / resets, P replays, T slows; while the test runs Escape resets, a click
    // shoots, and Shift+A / X still edit (stopping it first). True: the frame's input is taken.
    private bool UpdateRagdollPlayInput(Vector2 mouse)
    {
        if (View3DControls.WasKeyPressed(View3DAction.PosePlay))
        {
            ToggleRagdollPlay();
            return true;
        }
        if (View3DControls.WasKeyPressed(View3DAction.RagdollReplay))
        {
            ReplayRagdollTest();
            return true;
        }
        if (View3DControls.WasKeyPressed(View3DAction.RagdollSlowMotion))
        {
            ToggleSlowMotion();
            return true;
        }
        if (!_ragdollPlay.Active) return false;
        _ragdollHover = RagdollHandle.None;
        if (View3DControls.WasKeyPressed(View3DAction.PoseRest)) ToggleRagdollPlay();
        else if (View3DControls.WasKeyPressed(View3DAction.AddObject)) AddRagdollBody(_ragdollBone);
        else if (View3DControls.WasKeyPressed(View3DAction.Delete)) DeleteRagdollBody(_ragdollBone);
        if (!View.IsOverScene || View.IsDragging) return true;
        if (View3DControls.WasPressed(View3DAction.Select, out _)) ShootAtPixel(mouse);
        return true;
    }

    // ---- the frame (Update, after the pose and before the surface prepares) ----

    private void UpdateRagdollPlay(bool wireframe)
    {
        var dt = Time.DeltaTime;
        for (var i = _impactMarks.Count - 1; i >= 0; i--)
        {
            var mark = _impactMarks[i];
            mark.Age += dt;
            if (mark.Age >= MeshRagdollOverlay.MarkSeconds || !_ragdollPlay.Active) _impactMarks.RemoveAt(i);
            else _impactMarks[i] = mark;
        }
        if (!_ragdollPlay.Active)
        {
            if (_playShown) StopRagdollPlay();
            return;
        }
        // Left the mode, or the document moved on (an edit, an undo): off first.
        if (!_ragdolling || IsViewing || _ragdollPlay.Follow(_document.Source, _document.Rig))
        {
            StopRagdollPlay();
            return;
        }
        _ragdollPlay.Advance(dt);
        if (_playSurfaceRevision != _ragdollPlay.Revision || _playRebuilds != _surface.Rebuilds)
        {
            _surface.SetPositions(_ragdollPlay.Positions, _document.Rig, _ragdollPlay.World);
            _playSurfaceRevision = _ragdollPlay.Revision;
            _playRebuilds = _surface.Rebuilds;
        }
        if (wireframe && _playOverlayRevision != _ragdollPlay.Revision)
        {
            _overlay.SetPositions(_ragdollPlay.Positions);
            _playOverlayRevision = _ragdollPlay.Revision;
        }
        _playShown = true;
        var slow = _ragdollPlay.TimeScale < 1f ? "  ·  slow motion" : "";
        View.StatusText = _ragdollPlay.Phase switch
        {
            RagdollTestPhase.Armed => $"Impact test: armed  ·  click to shoot ({CurrentPreset.Name})  ·  Space: off{slow}",
            RagdollTestPhase.Stacking => $"Impact test: {_ragdollPlay.Stacked} stacked{slow}",
            _ => $"Impact test: {(_ragdollPlay.Asleep ? "asleep" : "falling")}  ·  Space: reset  ·  P: replay{slow}",
        };
    }

    // The joints where the test has them (false: not running).
    private bool RagdollPlayWorld(out ReadOnlySpan<Matrix4x4> world, out int revision)
    {
        world = _ragdollPlay.World;
        revision = _ragdollPlay.Revision;
        return _ragdollPlay.Active;
    }

    // ---- inspector ----

    private void RagdollPlayInspectorUI()
    {
        var secondary = EditorStyle.Text.Secondary;
        var config = ImpactConfig;
        var preset = CurrentPreset;
        using (EditorInspector.BeginProperty("Impact test"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            var label = _ragdollPlay.Phase switch
            {
                RagdollTestPhase.Off => "Arm (Space)",
                RagdollTestPhase.Armed => "Off (Space)",
                _ => "Reset (Space)",
            };
            if (UI.Button(WidgetIds.RagdollPlay, label, EditorStyle.Button.Secondary)) ToggleRagdollPlay();
            using (UI.BeginEnabled(_lastShots.Count > 0))
                if (UI.Button(WidgetIds.RagdollReplay, "Replay (P)", EditorStyle.Button.Secondary)) ReplayRagdollTest();
        }
        using (EditorInspector.BeginProperty("Slow motion"))
            if (UI.Button(WidgetIds.RagdollSlowMotion, _slowMotion ? "0.25x (T)" : "Off (T)", EditorStyle.ViewToolbar.TextButton, _slowMotion)) ToggleSlowMotion();
        EditorInspector.Tooltip(WidgetIds.RagdollPlay, "Hold the body in the pose below until it's shot (click it), then it falls as the game's kills do; again or Escape: back to the pose");
        EditorInspector.Tooltip(WidgetIds.RagdollReplay, "The last shots again from the same pose, at the same moments");
        EditorInspector.Tooltip(WidgetIds.RagdollSlowMotion, "Slow motion: a quarter of real time");
        if (_ragdollPlay.Active)
            using (EditorInspector.BeginProperty(""))
                UI.Text(PlayState, secondary);

        using (EditorInspector.BeginProperty("Pose"))
        {
            UI.DropDown(WidgetIds.RagdollPose, () =>
            {
                var items = new List<PopupMenuItem> { PopupMenuItem.Item("Bind pose", () => _armClip = null) };
                foreach (var clip in _pose.Clips)
                {
                    var name = clip.Name;
                    items.Add(PopupMenuItem.Item(name, () => _armClip = name));
                }
                return [.. items];
            }, _armClip ?? "Bind pose");
        }
        EditorInspector.Tooltip(WidgetIds.RagdollPose, "The pose it stands in until it's shot: the bind pose, or a clip at a frame");
        if (_armClip != null)
        {
            using (EditorInspector.BeginProperty("Frame"))
            {
                var end = _pose.Clips.Find(c => c.Name == _armClip)?.EndFrame ?? 0f;
                var value = EditorInspector.FloatField(WidgetIds.RagdollPoseFrame, _armFrame, null, step: 1f, fineStep: 0.1f, min: 0f, max: MathF.Max(end, 0f), format: "0.##");
                if (value != _armFrame) _armFrame = value;
            }
            EditorInspector.Tooltip(WidgetIds.RagdollPoseFrame, "The clip's frame it holds");
        }
        using (EditorInspector.BeginProperty("Speed m/s"))
        {
            var value = EditorInspector.FloatField(WidgetIds.RagdollSpeed, _armSpeed, null, step: 0.5f, fineStep: 0.1f, min: 0f, max: 30f, format: "0.##");
            if (value != _armSpeed) _armSpeed = value;
        }
        EditorInspector.Tooltip(WidgetIds.RagdollSpeed, string.Create(CultureInfo.InvariantCulture,
            $"Running along its forward when it's shot: the body keeps {config.Inherit:0.##} of it (the project's `inherit`)"));

        using (EditorInspector.BeginProperty("Preset"))
            UI.DropDown(WidgetIds.RagdollPreset, () => [.. config.Presets.Select(p => PopupMenuItem.Item(p.Describe(), () => ChoosePreset(p)))], preset.Name);
        EditorInspector.Tooltip(WidgetIds.RagdollPreset, config.BuiltIn
            ? "What a click does (the built-in presets: editor.cfg has no [ragdoll_impacts])"
            : "What a click does (editor.cfg [ragdoll_impacts])");
        using (EditorInspector.BeginProperty(preset.Count > 1 ? "N s a pellet" : "Strength N s"))
        {
            var value = EditorInspector.FloatField(WidgetIds.RagdollStrength, _impactStrength, null, step: 5f, fineStep: 1f, min: 0.1f, max: 5000f, format: "0.#");
            if (value != _impactStrength) _impactStrength = value;
        }
        EditorInspector.Tooltip(WidgetIds.RagdollStrength, "The impulse a shot gives (N s), from the preset: change it to compare");
    }

    private string RagdollPlayText()
    {
        var preset = CurrentPreset;
        var choice = string.Create(CultureInfo.InvariantCulture,
            $"preset {preset.Name} {_impactStrength:0.#} N s, pose {_armClip ?? "bind"}{(_armClip != null ? $" {_armFrame:0.##}" : "")}, speed {_armSpeed:0.##}{(_slowMotion ? ", slow motion" : "")}");
        if (!_ragdollPlay.Active) return $", test off, {choice} (last: {_lastPlay})";
        var c = _ragdollPlay.Centre;
        return string.Create(CultureInfo.InvariantCulture,
            $", test {PlayState}{(_ragdollPlay.Held ? " (held)" : "")} {_ragdollPlay.Steps} steps, clock {_ragdollPlay.Clock:0.###} s, floor {_ragdollPlay.Floor:0.###}, centre ({c.X:0.###}, {c.Y:0.###}, {c.Z:0.###}), " +
            $"shots {_ragdollPlay.Shots.Count}, stacked {_ragdollPlay.Stacked}, hits {_ragdollPlay.Hits}, blasts {_ragdollPlay.Blasts}, wakes {_ragdollPlay.Wakes}, inherited ({_ragdollPlay.Inherited.X:0.##}, {_ragdollPlay.Inherited.Y:0.##}, {_ragdollPlay.Inherited.Z:0.##}), {choice} (last: {_lastPlay})");
    }

    // ---- script verb ----

    private bool ScriptPreset(string[] args, int at, out string? result)
    {
        result = null;
        if (args.Length > at)
        {
            if (ImpactConfig.Find(args[at]) is not { } preset)
            {
                result = $"meshragdoll: no preset `{args[at]}` ({string.Join(", ", ImpactConfig.Presets.Select(p => p.Name))})";
                return false;
            }
            ChoosePreset(preset);
        }
        if (args.Length > at + 1)
        {
            if (!TryFloat(args[at + 1], out var strength) || strength <= 0f) { result = RagdollUsage; return false; }
            _impactStrength = strength;
        }
        return true;
    }

    // `meshragdoll arm|hit|hitbone|blastat|preset|strength|replay|slowmo|step|reset|off|keep ...`: true when
    // it was one (result: the error or null).
    private bool RunRagdollPlayVerb(string verb, string[] args, out string? result)
    {
        result = null;
        switch (verb)
        {
            case "arm":
            {
                var rest = args.Skip(2).ToList();
                var live = rest.Remove("live");
                string? clip = null;
                float frame = 0f, speed = 0f;
                if (rest.Count >= 2 && !TryFloat(rest[0], out _))
                {
                    clip = rest[0];
                    if (!TryFloat(rest[1], out frame)) { result = RagdollUsage; return true; }
                    rest.RemoveRange(0, 2);
                }
                if (rest.Count > 0 && !TryFloat(rest[0], out speed)) { result = RagdollUsage; return true; }
                _armClip = clip;
                _armFrame = frame;
                _armSpeed = speed;
                if (!ArmRagdollTest(clip, frame, speed, held: !live)) result = $"meshragdoll arm: {_lastPlay}";
                return true;
            }
            case "reset":
                if (_ragdollPlay.Active) ArmRagdollTest(_runArm.Clip, _runArm.Frame, _runArm.Speed, _ragdollPlay.Held);
                return true;
            case "off":
                StopRagdollPlay();
                return true;
            case "step":
            {
                if (args.Length < 3 || !TryFloat(args[2], out var seconds) || seconds < 0) { result = RagdollUsage; return true; }
                if (!_ragdollPlay.Active) { result = "meshragdoll step: not armed (meshragdoll arm)"; return true; }
                var steps = _ragdollPlay.StepFor(seconds);
                Log.Info($"meshragdoll: stepped {steps} ({PlayState})");
                return true;
            }
            case "preset":
                if (args.Length < 3) { result = RagdollUsage; return true; }
                ScriptPreset(args, 2, out result);
                return true;
            case "strength":
                if (args.Length < 3 || !TryFloat(args[2], out var given) || given <= 0f) { result = RagdollUsage; return true; }
                _impactStrength = given;
                return true;
            case "slowmo":
                _slowMotion = !(args.Length > 2 && args[2] is "off" or "0" or "false");
                _ragdollPlay.TimeScale = _slowMotion ? MeshRagdollPlay.SlowMotion : 1f;
                return true;
            case "replay":
                if (!ReplayRagdollTest(held: !_ragdollPlay.Active || _ragdollPlay.Held)) result = $"meshragdoll replay: {_lastPlay}";
                return true;
            case "keep":
            {
                if (_ragdollPlay.Rig is not { } rig) { result = "meshragdoll keep: not armed"; return true; }
                _keptParticles = new Vector3[rig.PointCount];
                for (var i = 0; i < rig.PointCount; i++) _keptParticles[i] = _ragdollPlay.State.Pos[i];
                return true;
            }
            case "hit":
            {
                if (!_ragdollPlay.Active) { result = "meshragdoll hit: not armed (meshragdoll arm)"; return true; }
                if (args.Length < 4 || !TryFloat(args[2], out var x) || !TryFloat(args[3], out var y)) { result = RagdollUsage; return true; }
                if (!ScriptPreset(args, 4, out result)) return true;
                var shots = _ragdollPlay.Shots.Count;
                ShootAtPixel(new Vector2(x, y));
                if (_ragdollPlay.Shots.Count == shots) Log.Info($"meshragdoll hit: {_lastPlay}");
                return true;
            }
            case "hitbone":
            {
                if (!_ragdollPlay.Active) { result = "meshragdoll hitbone: not armed (meshragdoll arm)"; return true; }
                var bone = args.Length > 2 ? ResolveBone(args[2]) ?? args[2] : "";
                if (!_ragdollPlay.BonePoint(bone, out var centre)) { result = $"meshragdoll hitbone: no bone `{(args.Length > 2 ? args[2] : "")}`"; return true; }
                if (!ScriptPreset(args, 3, out result)) return true;
                if (!View.TransformView.Project(centre, out var pixel)) { result = "meshragdoll hitbone: the body is behind the view"; return true; }
                var window = View.ViewToWindow(pixel);
                EditorAutomation.Insert(FormattableString.Invariant($"click {window.X:0.##} {window.Y:0.##}"), "frames 2");
                return true;
            }
            case "blastat":
            {
                if (!_ragdollPlay.Active) { result = "meshragdoll blastat: not armed (meshragdoll arm)"; return true; }
                if (args.Length < 5 || !TryVector(args, 2, out var at)) { result = RagdollUsage; return true; }
                if (!ScriptPreset(args, 5, out result)) return true;
                var preset = CurrentPreset.Kind == RagdollImpactKind.Blast ? CurrentPreset : ImpactConfig.Presets.Find(p => p.Kind == RagdollImpactKind.Blast);
                if (preset == null) { result = "meshragdoll blastat: no blast preset"; return true; }
                var strength = ReferenceEquals(preset, CurrentPreset) ? _impactStrength : preset.Impulse;
                if (!Shoot(new MeshRagdollShot { Kind = RagdollImpactKind.Blast, Preset = preset.Name, Impulse = strength, Reach = preset.Reach, Point = at, Joint = -1 }))
                    Log.Info("meshragdoll blastat: it doesn't reach the body");
                return true;
            }
        }
        return false;
    }

    // `meshragdoll expect off|armed|stacking|released|falling|asleep|hits|blasts|shots|wakes|above|below|moved|kept ...`.
    private bool ExpectRagdollPlay(string[] args, out string? result)
    {
        result = null;
        var what = args[2].ToLowerInvariant();
        switch (what)
        {
            case "off" or "resting" or "armed" or "stacking" or "falling" or "asleep":
            {
                var want = what == "resting" ? "off" : what;
                if (PlayState != want) result = $"meshragdoll: expected the test {want}, it is {PlayState}";
                return true;
            }
            case "released":
                if (!_ragdollPlay.Released) result = $"meshragdoll: expected the test released, it is {PlayState}";
                return true;
            case "hits" or "blasts" or "shots" or "wakes":
            {
                if (args.Length < 4 || !int.TryParse(args[3], out var n)) { result = RagdollUsage; return true; }
                var have = what switch
                {
                    "hits" => _ragdollPlay.Hits,
                    "blasts" => _ragdollPlay.Blasts,
                    "shots" => _ragdollPlay.Shots.Count,
                    _ => _ragdollPlay.Wakes,
                };
                if (have != n) result = $"meshragdoll: expected {n} {what}, there were {have}";
                return true;
            }
            case "above" or "below":
            {
                if (args.Length < 5 || !TryFloat(args[4], out var y)) { result = RagdollUsage; return true; }
                var bone = ResolveBone(args[3]) ?? args[3];
                if (!_ragdollPlay.BodyCentre(bone, out var centre)) { result = $"meshragdoll: expect {what}: no body `{args[3]}` in the test"; return true; }
                if (what == "above" ? centre.Y <= y : centre.Y >= y)
                    result = string.Create(CultureInfo.InvariantCulture, $"meshragdoll: expected {bone} {what} y {y}, it is at {centre.Y:0.###}");
                return true;
            }
            case "moved":
            {
                if (args.Length < 4 || !TryFloat(args[3], out var at)) { result = RagdollUsage; return true; }
                var moved = Vector2.Distance(new Vector2(_ragdollPlay.Centre.X, _ragdollPlay.Centre.Z), new Vector2(_playStartCentre.X, _playStartCentre.Z));
                if (!_ragdollPlay.Active || moved < at)
                    result = string.Create(CultureInfo.InvariantCulture, $"meshragdoll: expected the body moved at least {at} m across the floor, it moved {moved:0.###}");
                return true;
            }
            case "kept":
            {
                var tolerance = args.Length > 3 && TryFloat(args[3], out var t) ? t : 0f;
                if (_ragdollPlay.Rig is not { } rig || _keptParticles.Length != rig.PointCount) { result = "meshragdoll: expect kept: nothing kept (meshragdoll keep) or not armed"; return true; }
                var worst = 0f;
                for (var i = 0; i < rig.PointCount; i++) worst = MathF.Max(worst, Vector3.Distance(_keptParticles[i], _ragdollPlay.State.Pos[i]));
                Log.Info(string.Create(CultureInfo.InvariantCulture, $"meshragdoll: the particles are at most {worst:0.#########} m from the kept ones"));
                if (worst > tolerance)
                    result = string.Create(CultureInfo.InvariantCulture, $"meshragdoll: expected the particles as kept (within {tolerance}), one is {worst:0.######} m off");
                return true;
            }
        }
        return false;
    }
}
