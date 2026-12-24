//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A clip's ground speed, to see feet slide. A walk, run, backpedal or strafe is made in place:
//  its `root_speed` (the .anim header, m/s) is the speed it travels at played at its own rate,
//  and the game times its playback to it (rate = the character's speed / root_speed). While such
//  a clip is posed the grid's lines scroll under the character, which stays in place, at the
//  clip's root_speed the way its feet travel (View3D.GridScroll): a planted foot that keeps pace
//  with the lines doesn't slide. Scrubbing moves the lines with the frame, so a contact can be
//  checked frame by frame. The axes, the grid's square and its fade stay.
//
//  The way and a speed are measured from the clip's planted feet (ClipGround: forward, back,
//  left, right, or an angle), the edits as shown; a clip whose feet don't ride a belt (an idle,
//  an attack) is not measured and doesn't scroll. The CLIP inspector's Ground row: the
//  root_speed (edited, one undo step a change), the measurement, and Measure (root_speed set to
//  it). Like the loop flag it is the clip's own (a variant's clip of its parent's is set on the
//  parent's document) and Ctrl+S writes only that header value (AnimFile.WithRootSpeed).
//
//  Verbs: meshanim rootspeed <m/s> [<clip>] | measure [<clip>] | direction forward|back|left|right|none [<clip>]
//         | expect rootspeed <m/s> [<clip>] [tolerance] | expect measured <m/s> <way> [<clip>] [tolerance]
//         | expect direction forward|back|left|right|none [<clip>] | expect scroll <x> <z> [tolerance]
//

using System.Globalization;
using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId GroundSpeed { get; }
        public static partial WidgetId GroundMeasure { get; }
        public static partial WidgetId GroundDirection { get; }
    }

    // The character's travel since the clip was shown (m, model X / Z): the grid is scrolled back
    // by it. _groundClip / _groundTime: the clip and the time it was last measured at.
    private Vector2 _groundTravel;
    private MeshPoseClip? _groundClip;
    private float _groundTime;

    // The last measurement: of which clip, with which edits (the document's and its parent's
    // edit revisions, the pose's edits switch).
    private MeshPoseClip? _measuredClip;
    private (int Own, int Parent, bool EditsOn) _measuredEdits;
    private ClipGroundMeasure _measured;

    // The clip's root_speed as shown: as set here (or on its parent's document), else its file's.
    private float RootSpeedOf(MeshPoseClip clip) =>
        (clip.IsLayered ? _document.ClipOwner()?.ClipRootSpeed(clip.BaseName!)
            : _document.ClipRootSpeed(clip.Name) ?? (_document.IsOwnClipOrBody(clip.Name) ? null : _document.ClipOwner()?.ClipRootSpeed(clip.Name)))
        ?? clip.Anim.RootSpeed;

    // The clip's direction as shown: as set here (or on its parent's document), else its file's.
    private AnimDirection? DirectionOf(MeshPoseClip clip)
    {
        var (set, direction) = clip.IsLayered ? _document.ClipOwner()?.ClipDirection(clip.BaseName!) ?? default
            : _document.ClipDirection(clip.Name) is { Set: true } own ? own
            : _document.IsOwnClipOrBody(clip.Name) ? default : _document.ClipOwner()?.ClipDirection(clip.Name) ?? default;
        return set ? direction : clip.Anim.Direction;
    }

    private ClipGroundMeasure MeasureOf(MeshPoseClip clip)
    {
        var edits = (_document.ClipEditsRevision, _document.OpenParentDocument?.ClipEditsRevision ?? -1, _pose.EditsOn);
        if (ReferenceEquals(clip, _measuredClip) && edits == _measuredEdits) return _measured;
        var sampler = _pose.SamplerOf(clip);
        _measured = ClipGround.Measure(clip.Rig, sampler, _pose.EditsOn ? _pose.EditsOf(clip) : null, clip.EndFrame, clip.Fps, _pose.Loops(clip), ClipGround.AxisOf(DirectionOf(clip)));
        _measuredClip = clip;
        _measuredEdits = edits;
        return _measured;
    }

    // The travel's velocity the grid shows: root_speed the measured way (nothing when not measured).
    private Vector2 GroundVelocityOf(MeshPoseClip clip)
    {
        var measure = MeasureOf(clip);
        return measure.Valid ? measure.Axis * MathF.Abs(RootSpeedOf(clip)) : Vector2.Zero;
    }

    // After the pose advanced: the travel by the time the clip moved (a loop's wrap counted as
    // going on), and the grid scrolled back by it. No travelling clip posed: no scroll.
    private void UpdateGround()
    {
        var clip = _pose.Posed && !_pose.Live && !_pose.Following && !(_pose.Clip?.IsTake ?? true) ? _pose.Clip : null;
        var move = clip != null ? GroundVelocityOf(clip) : Vector2.Zero;
        if (clip == null || move == Vector2.Zero)
        {
            _groundClip = null;
            _groundTravel = Vector2.Zero;
            View.GridScroll = Vector2.Zero;
            return;
        }
        if (!ReferenceEquals(clip, _groundClip))
        {
            _groundClip = clip;
            _groundTime = _pose.Time;
            _groundTravel = move * _pose.Time;
        }
        else
        {
            var dt = _pose.Time - _groundTime;
            if (dt < 0f && _pose.Playing && clip.Duration > 0f) dt += clip.Duration;
            _groundTime = _pose.Time;
            _groundTravel += move * dt;
            // Kept small (the grid wraps its scroll too): whole kilometres make no difference.
            if (MathF.Abs(_groundTravel.X) > 1000f) _groundTravel.X %= 1000f;
            if (MathF.Abs(_groundTravel.Y) > 1000f) _groundTravel.Y %= 1000f;
        }
        View.GridScroll = -_groundTravel;
    }

    // The Ground row of the CLIP inspector: root_speed (m/s), the measurement, Measure.
    private void GroundInspectorUI(MeshPoseClip clip)
    {
        var refusal = ClipLoopRefusal(clip);
        var speed = RootSpeedOf(clip);
        var measure = MeasureOf(clip);
        float edited;
        using (EditorInspector.BeginProperty("Ground"))
        using (UI.BeginEnabled(refusal == null))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            var direction = DirectionOf(clip);
            UI.DropDown(WidgetIds.GroundDirection, () =>
                [.. ((ReadOnlySpan<AnimDirection>)[AnimDirection.Forward, AnimDirection.Back, AnimDirection.Left, AnimDirection.Right]).ToArray().Select(d =>
                    PopupMenuItem.Item(AnimFile.DirectionName(d), () => SetClipDirection(clip, d)))],
                direction is { } way ? AnimFile.DirectionName(way) : "forward");
            using (UI.BeginFlex())
            {
                edited = EditorInspector.FloatField(WidgetIds.GroundSpeed, speed, null, 0.1f, 0.01f, 0f, 100f, "0.###", "m/s");
                if (UI.WasChangeStarted()) RecordGround(clip);
            }
            using (UI.BeginEnabled(refusal == null && measure.Valid))
                if (UI.Button(WidgetIds.GroundMeasure, "Measure", EditorStyle.Button.Secondary)) MeasureRootSpeed(clip);
        }
        using (EditorInspector.BeginProperty(""))
            UI.Text(MeasuredText(measure, speed), EditorStyle.Text.Secondary);
        var tip = GroundTooltip(clip, refusal);
        EditorInspector.Tooltip(WidgetIds.GroundSpeed, tip);
        EditorInspector.Tooltip(WidgetIds.GroundDirection, "The way the clip travels: the grid runs this way, and the feet are measured along it. Set by hand, saved in its .anim (direction=); not set: forward");
        EditorInspector.Tooltip(WidgetIds.GroundMeasure, measure.Valid
            ? string.Create(CultureInfo.InvariantCulture, $"Set root_speed to the speed the planted feet move at: {measure.Speed:0.###} m/s {measure.DirectionName}")
            : "The feet don't ride the ground in this clip (an idle, an attack, or its root travels): nothing to measure");
        if (refusal == null && edited != speed) SetClipRootSpeed(clip, edited, record: false);
    }

    private static string MeasuredText(in ClipGroundMeasure measure, float speed)
    {
        if (!measure.Valid) return "feet: not measured";
        var text = string.Create(CultureInfo.InvariantCulture, $"feet: {measure.Speed:0.###} m/s {measure.DirectionName}");
        if (MathF.Abs(measure.Drift) >= ClipGround.Drift)
            text += string.Create(CultureInfo.InvariantCulture, $", drifting {MathF.Abs(measure.Drift):0}° {(measure.Drift > 0f ? "left" : "right")}");
        if (speed > 0f && MathF.Abs(measure.Speed - speed) > 0.02f * speed)
            text += string.Create(CultureInfo.InvariantCulture, $" ({(measure.Speed - speed) / speed * 100f:+0;-0}%)");
        return text;
    }

    private string GroundTooltip(MeshPoseClip clip, string? refusal)
    {
        const string text = "root_speed (m/s): how fast the clip travels played at its own rate; the game plays it at the character's speed / root_speed. The grid moves under the character at this speed the way its feet go, so a planted foot that keeps pace with the lines doesn't slide";
        if (refusal != null) return text + $" ({refusal})";
        var owner = ClipLoopOwnerOf(clip)!;
        return text + (ReferenceEquals(owner, _document) ? "; saved in its .anim" : $"; the parent's clip ({owner.Name}'s {LoopName(clip)}), saved in its .anim by Ctrl+S");
    }

    private void RecordGround(MeshPoseClip clip)
    {
        if (ClipLoopOwnerOf(clip) is { } owner) Undo.RecordOn(_document, owner);
    }

    private bool MeasureRootSpeed(MeshPoseClip clip)
    {
        var measure = MeasureOf(clip);
        if (!measure.Valid)
        {
            _lastAnim = $"clip {clip.Name}: the feet don't ride the ground, nothing to measure";
            return false;
        }
        return SetClipRootSpeed(clip, MathF.Round(measure.Speed, 4));
    }

    // The clip's root_speed set (record: one undo step here; the inspector's field takes its own
    // where the change starts). True when it changed.
    private bool SetClipRootSpeed(MeshPoseClip clip, float speed, bool record = true)
    {
        if (ClipLoopRefusal(clip) is { } refusal)
        {
            _lastAnim = "refused: " + refusal;
            Log.Info("animate: root_speed " + _lastAnim);
            return false;
        }
        if (RootSpeedOf(clip) == speed)
        {
            _lastAnim = string.Create(CultureInfo.InvariantCulture, $"clip {clip.Name} root_speed already {speed:0.####} m/s");
            return false;
        }
        var owner = ClipLoopOwnerOf(clip)!;
        if (record) Undo.RecordOn(_document, owner);
        owner.SetClipRootSpeed(ReferenceEquals(owner, _document) ? clip.Name : LoopName(clip), speed);
        _seenParentClipEdits = _document.OpenParentDocument?.ClipEditsRevision ?? -1;
        _seenClipEdits = _document.ClipEditsRevision;
        _lastAnim = string.Create(CultureInfo.InvariantCulture, $"clip {clip.Name} root_speed {speed:0.####} m/s")
            + (ReferenceEquals(owner, _document) ? "" : $" ({owner.Name}'s clip; save {owner.Name})");
        if (!ReferenceEquals(owner, _document)) Log.Info($"{_document.Name}: {_lastAnim}");
        return true;
    }

    // The clip's direction set (one undo step). True when it changed.
    private bool SetClipDirection(MeshPoseClip clip, AnimDirection? direction)
    {
        if (ClipLoopRefusal(clip) is { } refusal)
        {
            _lastAnim = "refused: " + refusal;
            Log.Info("animate: direction " + _lastAnim);
            return false;
        }
        var name = direction is { } way ? AnimFile.DirectionName(way) : "not set";
        if (DirectionOf(clip) == direction)
        {
            _lastAnim = $"clip {clip.Name} direction already {name}";
            return false;
        }
        var owner = ClipLoopOwnerOf(clip)!;
        Undo.RecordOn(_document, owner);
        owner.SetClipDirection(ReferenceEquals(owner, _document) ? clip.Name : LoopName(clip), direction);
        _seenParentClipEdits = _document.OpenParentDocument?.ClipEditsRevision ?? -1;
        _seenClipEdits = _document.ClipEditsRevision;
        _lastAnim = $"clip {clip.Name} direction {name}" + (ReferenceEquals(owner, _document) ? "" : $" ({owner.Name}'s clip; save {owner.Name})");
        if (!ReferenceEquals(owner, _document)) Log.Info($"{_document.Name}: {_lastAnim}");
        return true;
    }

    private string GroundText()
    {
        if (_groundClip == null) return "ground none";
        var measure = MeasureOf(_groundClip);
        return string.Create(CultureInfo.InvariantCulture,
            $"ground {RootSpeedOf(_groundClip):0.###} m/s {measure.DirectionName} (feet {measure.Speed:0.###}), grid scrolled {View.GridScroll.X:0.###} {View.GridScroll.Y:0.###}");
    }

    // meshanim rootspeed <m/s> [<clip>] | measure [<clip>]
    private string? RunGroundVerb(string[] args)
    {
        if (args[1].Equals("direction", StringComparison.OrdinalIgnoreCase))
        {
            var none = args.Length > 2 && args[2].Equals("none", StringComparison.OrdinalIgnoreCase);
            if (args.Length < 3 || (!none && AnimFile.ParseDirection(args[2]) == null)) return "meshanim: direction forward|back|left|right|none [<clip>]";
            if (LoopClip(args, 3, out var error) is not { } target) return error;
            if (ClipLoopRefusal(target) is { } refused) return "meshanim: " + refused;
            SetClipDirection(target, none ? null : AnimFile.ParseDirection(args[2]));
            Log.Info("meshanim: " + _lastAnim);
            return null;
        }
        var measure = args[1].Equals("measure", StringComparison.OrdinalIgnoreCase);
        float speed = 0f;
        if (!measure && (args.Length < 3 || !TryGround(args[2], out speed) || speed < 0f)) return "meshanim: rootspeed <m/s> [<clip>]";
        if (LoopClip(args, measure ? 2 : 3, out var clipError) is not { } clip) return clipError;
        if (ClipLoopRefusal(clip) is { } refusal) return "meshanim: " + refusal;
        if (measure)
        {
            if (!MeasureOf(clip).Valid) return $"meshanim: clip `{clip.Name}`: the feet don't ride the ground, nothing to measure";
            MeasureRootSpeed(clip);
        }
        else SetClipRootSpeed(clip, speed);
        Log.Info("meshanim: " + _lastAnim);
        return null;
    }

    // meshanim expect rootspeed <m/s> [<clip>] [tolerance] | expect measured <m/s> <way> [<clip>] [tolerance]
    //        | expect scroll <x> <z> [tolerance]
    private string? ExpectGround(string[] args)
    {
        var what = args.Length > 2 ? args[2].ToLowerInvariant() : "";
        if (what == "direction")
        {
            if (args.Length < 4) return "meshanim: expect direction forward|back|left|right|none [<clip>]";
            if (LoopClip(args, 4, out var error) is not { } target) return error;
            var shown = DirectionOf(target) is { } way ? AnimFile.DirectionName(way) : "none";
            return shown.Equals(args[3], StringComparison.OrdinalIgnoreCase) ? null : $"meshanim: expected clip `{target.Name}` direction {args[3]}, is {shown}";
        }
        if (what == "scroll")
        {
            if (args.Length < 5 || !TryGround(args[3], out var x) || !TryGround(args[4], out var z)) return "meshanim: expect scroll <x> <z> [tolerance]";
            var tolerance = args.Length > 5 && TryGround(args[5], out var t) ? t : 0.01f;
            return Vector2.Distance(View.GridScroll, new Vector2(x, z)) <= tolerance ? null
                : string.Create(CultureInfo.InvariantCulture, $"meshanim: expected the grid scrolled {x} {z}, is {View.GridScroll.X:0.####} {View.GridScroll.Y:0.####} ({GroundText()}, {PoseText()})");
        }
        if (args.Length < 4 || !TryGround(args[3], out var want)) return "meshanim: expect rootspeed <m/s> [<clip>] [tolerance] | measured <m/s> <way> [<clip>] [tolerance] | scroll <x> <z> [tolerance]";
        var at = what == "measured" ? 5 : 4;
        if (what == "measured" && args.Length < 5) return "meshanim: expect measured <m/s> <forward|back|left|right|degrees> [<clip>] [tolerance]";
        // An optional clip, then an optional tolerance (a number that isn't a clip's name).
        var clipArgs = args;
        var tol = what == "measured" ? 0.03f : 1e-4f;
        if (args.Length > at && TryGround(args[^1], out var given) && _pose.FindClip(args[^1]) < 0)
        {
            tol = given;
            clipArgs = args[..^1];
        }
        if (LoopClip(clipArgs, at, out var clipError) is not { } clip) return clipError;
        if (what == "measured")
        {
            var measure = MeasureOf(clip);
            if (!measure.Valid) return want == 0f ? null : $"meshanim: expected clip `{clip.Name}` measured {args[3]} {args[4]}, is not measured ({measure.Steps} steps on {measure.Contacts} contacts)";
            return MathF.Abs(measure.Speed - want) <= tol && measure.DirectionName.Equals(args[4], StringComparison.OrdinalIgnoreCase) ? null
                : string.Create(CultureInfo.InvariantCulture, $"meshanim: expected clip `{clip.Name}` measured {want} {args[4]}, is {measure.Speed:0.####} {measure.DirectionName}");
        }
        if (what != "rootspeed") return $"meshanim: expect {what}: rootspeed, measured or scroll";
        var speed = RootSpeedOf(clip);
        return MathF.Abs(speed - want) <= tol ? null
            : string.Create(CultureInfo.InvariantCulture, $"meshanim: expected clip `{clip.Name}` root_speed {want}, is {speed:0.####}");
    }

    private static bool TryGround(string text, out float value) => TryFloat(text, out value) && float.IsFinite(value);
}
