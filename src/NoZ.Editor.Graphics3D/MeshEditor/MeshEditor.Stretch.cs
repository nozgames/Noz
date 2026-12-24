//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Weight paint's stretch overlay and marker stepping (weight paint itself: MeshEditor.Weight.cs;
//  the maths and the drawing: MeshStretchOverlay.cs), to find and fix bad weights in a pose.
//
//    stretch     T in weight paint (View3DAction.WeightStretch; the WEIGHT PAINT section's Stretch
//                toggle, the palette's Stretch Overlay command) colours the surface by how the pose
//                deforms it against rest instead of by the active bone's weight: per vertex the
//                worst of its edges' posed over rest lengths, neutral near 1 (the lit grey of
//                Solid shows through), a smooth ramp toward the rig tool's marks, squashed under
//                0.67 saturated blue and stretched over 1.5 saturated red (MeshStretch). It
//                follows the pose shown (playing, scrubbed, a marker) and the brushes live: a dab
//                re-skins its vertices (RefreshPoseVertex) and the next frame recomputes. At rest
//                every ratio is 1: nothing is coloured. A session setting (as Weight), kept across
//                documents and modes; only weight paint draws it.
//    markers     Up / Down in weight paint (View3DAction.MarkerNext / MarkerPrevious; the WEIGHT
//                PAINT section's arrows) hold the clip shown at its next / previous marker (`.anim`
//                markers, AnimFile: one marker per pose of a range-of-motion clip), round from
//                the last to the first. With no clip shown: the clip chosen last, else the first
//                with markers. The section's Pose row and the CLIP section show the marker's name.
//
//  Script verb (the meshweight verb's, MeshEditor.Weight.cs):
//    meshweight stretch on|off|toggle | info | ratio <v>
//    meshweight stretch expect squashed|stretched|marked le|ge|eq <n> | expect ratio <v> <r> [tolerance]
//    meshweight marker next|prev|first|last | <name> | <n> (1-based) | info | expect <name>|none
//

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace NoZ.Editor.Graphics3D;

// Stepping through a clip's markers (sorted by frame, as MeshPoseClip has them).
public static class MeshMarkerStep
{
    public const float Tolerance = 1e-3f;

    // The marker after the frame (direction > 0) or before it (< 0), round from the last to the
    // first; -1 without markers.
    public static int Step(ReadOnlySpan<AnimMarker> markers, float frame, int direction)
    {
        if (markers.Length == 0) return -1;
        if (direction >= 0)
        {
            for (var i = 0; i < markers.Length; i++)
                if (markers[i].Frame > frame + Tolerance) return i;
            return 0;
        }
        for (var i = markers.Length - 1; i >= 0; i--)
            if (markers[i].Frame < frame - Tolerance) return i;
        return markers.Length - 1;
    }

    // The marker on the frame (its frame rounds to the frame's, as the CLIP section says), or -1.
    public static int At(ReadOnlySpan<AnimMarker> markers, float frame)
    {
        var rounded = MathF.Round(frame);
        for (var i = 0; i < markers.Length; i++)
            if (MathF.Round(markers[i].Frame) == rounded) return i;
        return -1;
    }

    // A marker by name (exact, else ignoring case), else by its 1-based number; -1 for none.
    public static int Find(ReadOnlySpan<AnimMarker> markers, string name)
    {
        for (var i = 0; i < markers.Length; i++)
            if (markers[i].Name == name) return i;
        for (var i = 0; i < markers.Length; i++)
            if (markers[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return i;
        if (int.TryParse(name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= markers.Length) return n - 1;
        return -1;
    }
}

internal sealed partial class MeshEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId WeightStretch { get; }
        public static partial WidgetId MarkerPrevious { get; }
        public static partial WidgetId MarkerNext { get; }
    }

    // Shared by every mesh editor this session (as WeightValue).
    internal static bool StretchOn;

    private readonly MeshStretchMap _stretch = new();
    private readonly MeshStretchOverlay _stretchOverlay = new();
    // Re-skins of single vertices (a weight dab's, RefreshPoseVertex): the pose changed there.
    private int _poseReskins;
    private (int Pose, int Reskins, object? Vertices, object? Edges) _stretchMapKey = (int.MinValue, 0, null, null);
    private (int Map, int Rebuilds) _stretchOverlayKey = (-1, -1);
    // An overlay update's cost: the first (it makes the GPU mesh), the last and the worst after it.
    private double _stretchFirstMs, _stretchLastMs, _stretchMaxMs;
    private int _stretchFrames;
    private string _lastMarker = "none";

    private bool StretchShown => _weighting && StretchOn;

    private Command[] StretchCommands() =>
    [
        new("Stretch Overlay", ToggleStretch),
        new("Next Marker", () => StepMarker(1)),
        new("Previous Marker", () => StepMarker(-1)),
    ];

    private void ToggleStretch() => SetStretch(!StretchOn);

    private void SetStretch(bool on)
    {
        if (StretchOn == on) return;
        StretchOn = on;
        _stretchOverlayKey = (-1, -1);
        if (!_weighting) Log.Info($"weight paint: the stretch overlay is {(on ? "on" : "off")} (weight paint shows it)");
    }

    // Weight paint's keys (UpdateWeightInput): T toggles the overlay, Up / Down step markers.
    private void UpdateStretchInput()
    {
        if (View3DControls.WasKeyPressed(View3DAction.WeightStretch)) ToggleStretch();
        if (View3DControls.WasKeyPressed(View3DAction.MarkerNext, repeat: true)) StepMarker(1);
        else if (View3DControls.WasKeyPressed(View3DAction.MarkerPrevious, repeat: true)) StepMarker(-1);
    }

    // The ratios for the positions shown (posed, else rest), recomputed when they change. True
    // when they were.
    private bool SyncStretchMap()
    {
        var source = _document.Source;
        var topology = _document.Topology;
        if (topology.VertexCount != source.Vertices.Count) return false;
        var restChanged = _stretch.SetRest(source.Vertices, topology.Edges);
        var posed = IsPoseView;
        if (posed) _pose.Evaluate();
        var key = (posed ? _pose.Evaluated : -1, _poseReskins, (object?)source.Vertices, (object?)topology.Edges);
        if (!restChanged && key == _stretchMapKey) return false;
        if (posed && _pose.Positions.Length == source.Vertices.Count) _stretch.Update(_pose.Positions);
        else _stretch.Update(CollectionsMarshal.AsSpan(source.Vertices));
        _stretchMapKey = key;
        return true;
    }

    // After the surface is drawn (its corners where it shows them): the overlay over it.
    private void DrawStretch(Mesh? surface)
    {
        if (!StretchShown || surface == null || surface.Indices.Length == 0) return;
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        SyncStretchMap();
        var key = (_stretch.Updates, _surface.Rebuilds);
        if (key != _stretchOverlayKey)
        {
            _stretchOverlay.Prepare(_surface, surface, _stretch.Ratios);
            _stretchOverlayKey = key;
            _stretchLastMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (_stretchFrames == 0) _stretchFirstMs = _stretchLastMs;
            else _stretchMaxMs = Math.Max(_stretchMaxMs, _stretchLastMs);
            _stretchFrames++;
        }
        _stretchOverlay.Draw(View);
    }

    // The vertices the overlay colours, for the brushes (MeshWeightPaint.SetMarked: reached even
    // facing away, as a collapse folds the skin over and shows its back; smoothed at full rate);
    // null without the overlay.
    private bool[]? StretchMarked()
    {
        if (!StretchShown) return null;
        SyncStretchMap();
        var ratios = _stretch.Ratios;
        if (_stretchMarked.Length != ratios.Length) _stretchMarked = new bool[ratios.Length];
        for (var v = 0; v < ratios.Length; v++) _stretchMarked[v] = MeshStretch.Color(ratios[v]).W > 0f;
        return _stretchMarked;
    }

    private bool[] _stretchMarked = [];

    // ---- markers ----

    // The clip to step: the one shown (or chosen last), else the first with markers.
    private MeshPoseClip? MarkerClip(out string? refusal)
    {
        refusal = null;
        SyncPose();
        if (_pose.Clip is { } clip)
        {
            if (clip.Markers.Length > 0) return clip;
            refusal = $"clip {clip.Name} has no markers";
            return null;
        }
        foreach (var c in _pose.Clips)
            if (c.Markers.Length > 0) return c;
        refusal = _pose.Clips.Count == 0 ? "the mesh has no clips" : "no clip has markers";
        return null;
    }

    private bool StepMarker(int direction) => HoldMarker(direction, null);

    // Holds the clip at a marker: the next / previous (direction), one by name or number, or by
    // index (first: 0, last: -1 from the end).
    private bool HoldMarker(int direction, string? name, int? at = null)
    {
        if (!IsRigged) return false;
        if (MarkerClip(out var refusal) is not { } clip)
        {
            _lastMarker = refusal ?? "no markers";
            Log.Info($"weight paint: {_lastMarker}");
            return false;
        }
        var markers = clip.Markers;
        int index;
        if (at is { } fixedIndex)
            index = fixedIndex < 0 ? markers.Length + fixedIndex : Math.Min(fixedIndex, markers.Length - 1);
        else if (name != null)
        {
            index = MeshMarkerStep.Find(markers, name);
            if (index < 0)
            {
                _lastMarker = $"clip {clip.Name} has no marker `{name}`";
                Log.Info($"weight paint: {_lastMarker}");
                return false;
            }
        }
        else
        {
            // Not shown yet: Up starts at the first, Down at the last.
            var shown = _pose.Shown && ReferenceEquals(_pose.Clip, clip);
            var frame = shown ? _pose.Frame : direction >= 0 ? float.NegativeInfinity : float.PositiveInfinity;
            index = MeshMarkerStep.Step(markers, frame, direction);
        }
        if (!ReferenceEquals(_pose.Clip, clip) && !ChooseClip(_pose.Clips.IndexOf(clip), play: false)) return false;
        if (!SetPoseFrame(markers[index].Frame)) return false;
        _lastMarker = FormattableString.Invariant($"{clip.Name}: marker {markers[index].Name} ({index + 1}/{markers.Length}) at frame {markers[index].Frame:0.##}");
        return true;
    }

    // `arm_up  2/4` on a marker, else where the clip is.
    private string MarkerText()
    {
        if (_pose.Clip is not { } clip) return "no clip shown";
        if (clip.Markers.Length == 0) return $"{clip.Name}: no markers";
        if (!_pose.Shown) return "rest";
        var at = MeshMarkerStep.At(clip.Markers, _pose.Frame);
        return at >= 0
            ? $"{clip.Markers[at].Name}  {at + 1}/{clip.Markers.Length}"
            : string.Create(CultureInfo.InvariantCulture, $"frame {_pose.Frame:0.#} (between markers)");
    }

    // ---- inspector (inside WEIGHT PAINT) ----

    private void StretchInspectorRows()
    {
        using (EditorInspector.BeginProperty("Stretch"))
            if (UI.Toggle(WidgetIds.WeightStretch, StretchOn, EditorStyle.Inspector.Toggle) != StretchOn) ToggleStretch();
        EditorInspector.Tooltip(WidgetIds.WeightStretch, "Colour the pose by stretch against rest: squashed blue (under 0.67), stretched red (over 1.5) (T)");
        if (!IsRigged || _pose.Clips.Count == 0) return;
        using (EditorInspector.BeginProperty("Pose"))
        using (UI.BeginRow(EditorStyle.Control.Spacing))
        {
            using (UI.BeginRow(EditorStyle.ViewToolbar.Group))
            {
                if (UI.Button(WidgetIds.MarkerPrevious, EditorAssets.Sprites.IconExpandDown, EditorStyle.ViewToolbar.Button)) StepMarker(-1);
                if (UI.Button(WidgetIds.MarkerNext, EditorAssets.Sprites.IconExpandUp, EditorStyle.ViewToolbar.Button)) StepMarker(1);
            }
            using (UI.BeginFlex())
                UI.Text(MarkerText(), _pose.Posed ? EditorStyle.Text.Primary : EditorStyle.Text.Secondary);
        }
        EditorInspector.Tooltip(WidgetIds.MarkerPrevious, "The clip at its previous marker (Down)");
        EditorInspector.Tooltip(WidgetIds.MarkerNext, "The clip at its next marker (Up)");
    }

    // ---- script verbs (meshweight stretch / marker) ----

    private const string StretchUsage = "meshweight stretch on|off|toggle | info | ratio <v> | expect squashed|stretched|marked le|ge|eq <n> | expect ratio <v> <r> [tolerance]";
    private const string MarkerUsage = "meshweight marker next|prev|first|last | <name> | <n> | info | expect <name>|none";

    private string? RunStretchVerb(string[] args)
    {
        if (args.Length < 3) return StretchUsage;
        switch (args[2].ToLowerInvariant())
        {
            case "on":
                SetStretch(true);
                return null;
            case "off":
                SetStretch(false);
                return null;
            case "toggle":
                ToggleStretch();
                return null;
            case "info":
                Log.Info("meshweight stretch: " + StretchText());
                return null;
            case "ratio" when args.Length > 3:
            {
                var v = Int(args[3]);
                SyncStretchMap();
                if ((uint)v >= (uint)_stretch.VertexCount) return $"meshweight stretch: no vertex {args[3]}";
                Log.Info(FormattableString.Invariant($"meshweight stretch: vertex {v} ratio {_stretch.Ratio(v):0.####}"));
                return null;
            }
            case "expect" when args.Length > 5 && args[3].Equals("ratio", StringComparison.OrdinalIgnoreCase):
            {
                var v = Int(args[4]);
                SyncStretchMap();
                if ((uint)v >= (uint)_stretch.VertexCount) return $"meshweight stretch: no vertex {args[4]}";
                var want = Float(args[5]);
                var tolerance = args.Length > 6 ? Float(args[6]) : 0.001f;
                var ratio = _stretch.Ratio(v);
                return MathF.Abs(ratio - want) <= tolerance ? null : FormattableString.Invariant($"meshweight stretch: expected vertex {v}'s ratio {want}, is {ratio}");
            }
            case "expect" when args.Length > 5:
            {
                SyncStretchMap();
                int count;
                switch (args[3].ToLowerInvariant())
                {
                    case "squashed": count = _stretch.Squashed; break;
                    case "stretched": count = _stretch.Stretched; break;
                    case "marked": count = _stretch.Squashed + _stretch.Stretched; break;
                    default: return StretchUsage;
                }
                var n = Int(args[5]);
                var ok = args[4].ToLowerInvariant() switch
                {
                    "le" => count <= n,
                    "ge" => count >= n,
                    "eq" => count == n,
                    _ => (bool?)null,
                };
                if (ok == null) return StretchUsage;
                return ok.Value ? null : $"meshweight stretch: expected {args[3]} {args[4]} {n}, is {count} ({StretchCounts()})";
            }
        }
        return StretchUsage;
    }

    private string? RunMarkerVerb(string[] args)
    {
        if (args.Length < 3) return MarkerUsage;
        var what = args[2];
        switch (what.ToLowerInvariant())
        {
            case "info":
                MarkerClip(out _);
                Log.Info($"meshweight marker: {MarkerText()}; last: {_lastMarker}");
                return null;
            case "expect" when args.Length > 3:
            {
                var at = _pose.Clip is { } clip && _pose.Shown ? MeshMarkerStep.At(clip.Markers, _pose.Frame) : -1;
                var name = at >= 0 ? _pose.Clip!.Markers[at].Name : "none";
                return name == args[3] ? null : $"meshweight marker: expected {args[3]}, is {name} ({MarkerText()})";
            }
            case "next":
                HoldMarker(1, null);
                break;
            case "prev" or "previous":
                HoldMarker(-1, null);
                break;
            case "first":
                HoldMarker(1, null, 0);
                break;
            case "last":
                HoldMarker(1, null, -1);
                break;
            default:
                HoldMarker(1, what);
                break;
        }
        Log.Info($"meshweight marker: {_lastMarker}");
        return null;
    }

    private string StretchCounts() =>
        FormattableString.Invariant($"squashed (< {MeshStretch.SquashMark}) {_stretch.Squashed}, stretched (> {MeshStretch.StretchMark}) {_stretch.Stretched}");

    private string StretchText()
    {
        SyncStretchMap();
        var text = new StringBuilder();
        text.Append(StretchOn ? "on" : "off");
        text.Append(StretchShown ? " (drawn)" : _weighting ? "" : " (weight paint draws it)");
        text.Append(IsPoseView && _pose.Clip is { } clip
            ? FormattableString.Invariant($"; posed: {clip.Name} frame {_pose.Frame:0.##} ({MarkerText()})")
            : "; rest (every ratio 1)");
        text.Append($"; {_stretch.VertexCount} vertices, {_stretch.EdgeCount} edges; {StretchCounts()}");
        var worst = _stretch.Worst(6);
        if (worst.Length > 0)
        {
            text.Append("; worst:");
            foreach (var v in worst)
                text.Append(FormattableString.Invariant($" v{v} {_stretch.Ratio(v):0.###} ({StrongestBone(v)})"));
        }
        text.Append(FormattableString.Invariant($"; overlay {_stretchOverlay.DrawnTriangles} triangles; ratios {_stretch.LastMs:0.###} ms, update {_stretchLastMs:0.###} ms (ratios, colours, upload), worst {_stretchMaxMs:0.###} ms over {Math.Max(0, _stretchFrames - 1)} updates after the first ({_stretchFirstMs:0.###} ms: the GPU mesh made)"));
        return text.ToString();
    }

    // The bone that moves a vertex most (the part after `:`), for the worst list.
    private string StrongestBone(int v)
    {
        string? best = null;
        var weight = -1f;
        foreach (var w in _document.Source.WeightsOf(v) ?? [])
            if (w.Weight > weight)
            {
                weight = w.Weight;
                best = w.Bone;
            }
        if (best == null) return "no bone";
        var colon = best.LastIndexOf(':');
        return colon >= 0 ? best[(colon + 1)..] : best;
    }
}
