//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The knife in the mesh editor: Blender's K, kept to one job (the cut rules and applying them
//  are MeshKnife.cs and MeshOps.Knife; the modal is the view's, View3D.Modal.cs):
//
//    marker      the point under the cursor (MeshKnifeSnapper): the nearest vertex (or point
//                placed already) within KnifeVertexPixels, else the nearest point on an edge within
//                the pick distance (MeshPick.Radius), both times View3D.PixelSize; only what the
//                view shows (without X-ray nothing the surface hides; hidden elements never). A
//                vertex is a big dot, a point on an edge a smaller dot with its edge lit. Steady:
//                found when the frame draws, with its camera (an orbit or a zoom never shows it a
//                frame behind); the element it is on is held until another is KnifeHoldPixels
//                nearer (a vertex up to that much past its distance), so a hand's tremor between
//                two never flips it; on an edge it sits where the edge shows under the cursor.
//    pending     a line from the last point placed to the marker; the points and segments placed
//                so far drawn over the mesh. Where the marker can't come next (it shares no face
//                with the last point, the two are joined by an edge, the cut would leave the face,
//                or it is hidden) the marker and the line are red, the header says why, and a
//                click does nothing.
//    keys        (View3DControls, Blender's) left click places a point at the marker; Enter or
//                Space applies every cut as one undo step (MeshOps.Knife; the new edges selected);
//                Escape or right click cancels, changing nothing; Backspace or Ctrl+Z takes the
//                last point back. The view still orbits, pans and zooms (and its view keys work);
//                every other key does nothing while the knife runs.
//    colours     Blender's knife theme (editmesh_knife.cc knife_init_colors, the default theme's
//                space_view3d): the cut lines nurb_vline #901070, the edge under the marker
//                nurb_uline #909000, the marker and placed points handle_sel_vect #40C030. Blender
//                draws a vertex snap act_spline red; red here means invalid, so a vertex snap is the
//                marker's green, bigger (11 px against an edge point's 9). Invalid: #FF2020. All
//                drawn over the mesh (see-through), sizes times View3D.PixelSize.
//
//  Script verb (agents, tests; the same handlers as the mouse and keys):
//    meshknife start                                  K (the marker follows the mouse)
//    meshknife point vertex <i> | edge <a> <b> <t>    a cut point (refused points are logged)
//    meshknife point at <x> <y>                       window pixels: snapped as the mouse is, then
//                                                     placed as a click there
//    meshknife moveto vertex <i> | edge <a> <b> <t>   the mouse to where that point shows (a real
//                                                     `move` step, then a frame)
//    meshknife undo | apply | cancel                  Backspace / Enter / Escape
//    meshknife info                                   state, points, segments, marker, last result
//    meshknife expect running|idle | points <n> | segments <n> | snap none|vertex <i>|edge <a> <b>
//              | valid | invalid [text] | placed | refused [text]
//    meshknife trace start | stop [file.csv] the marker frame by frame, measured
//                                                     (MeshEditor.KnifeTrace.cs)
//

using System.Globalization;
using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor : IView3DModal
{
    public const float KnifeVertexPixels = 10f;         // Blender's knife KMAXDIST
    public const float KnifeHoldPixels = 3f;            // the marker keeps its element until another is this much nearer
    private const float KnifeLinePixels = 2f;
    private const float KnifeEdgePixels = 2f;
    private const float KnifeVertexDotPixels = 11f;
    private const float KnifeEdgeDotPixels = 9f;
    private const float KnifePointPixels = 5f;
    private const float KnifeLastPointPixels = 7f;

    private static readonly Color KnifeLineColor = Color.FromRgb(0x901070);
    private static readonly Color KnifeEdgeColor = Color.FromRgb(0x909000);
    private static readonly Color KnifePointColor = Color.FromRgb(0x40C030);
    private static readonly Color KnifeInvalidColor = Color.FromRgb(0xFF2020);

    private MeshKnife? _knife;
    private MeshKnifeSnapper? _snapper;
    private MeshKnifeSnap? _knifeSnap;
    private string? _knifeSnapReason;           // why the marker can't come next (null: it can)
    private (Vector2 Cursor, Matrix4x4 ViewProjection, int Revision, bool SeeThrough)? _knifeSnapKey;
    private string _lastKnife = "none";
    private bool _lastKnifePlaced;
    private string _knifeHeader = "";

    private readonly List<LineInstance3D> _knifeLines = [];
    private readonly List<PointInstance3D> _knifePoints = [];
    private LineMesh3D? _knifeLineMesh;
    private PointMesh3D? _knifePointMesh;

    private bool IsKnifing => _knife != null;

    private Command[] KnifeCommands() =>
    [
        new("Knife", () => BeginKnife(fromKey: true), View3DControls.Shortcuts(View3DAction.Knife)),
    ];

    // K: over the view (a key), or from the script anywhere.
    private bool BeginKnife(bool fromKey)
    {
        if (IsViewing || _painting || _weighting || _animating || _ragdolling || View.IsTransforming || View.IsModal || _document.SourceError != null) return false;
        if (fromKey && !View.IsOverScene) return false;
        var selection = _document.BoundSelection();
        if (selection.Topology.FaceCount == 0) return false;
        if (!View.BeginModal(this)) return false;
        CancelPicks();
        _pressButton = InputCode.None;
        _boxing = false;
        _knife = new MeshKnife(selection.Topology, selection);
        _snapper = new MeshKnifeSnapper(selection.Topology, selection);
        _knifeSnap = null;
        _knifeSnapReason = null;
        _knifeSnapKey = null;
        _lastKnife = "started";
        UpdateKnifeHeader();
        return true;
    }

    private void EndKnife()
    {
        View.EndModal(this);
        ClearKnife();
    }

    private void ClearKnife()
    {
        _knife = null;
        _snapper = null;
        _knifeSnap = null;
        _knifeSnapReason = null;
        _knifeSnapKey = null;
    }

    // ---- IView3DModal ----

    string IView3DModal.HeaderText => _knifeHeader;

    void IView3DModal.UpdateModal()
    {
        // The mesh changed under it (a reload, a script's undo): nothing to cut on any more.
        if (_knife == null || !ReferenceEquals(_knife.Topology, _document.Topology))
        {
            CancelKnife("the mesh changed");
            return;
        }
        // A click takes the marker as it was drawn (found with that frame's camera, below).
        View.ModalPresses(KnifePress);
    }

    // The marker is found here, after the frame's navigation, with the camera the frame draws:
    // found before it (in UpdateModal), an orbit, zoom or fly would draw it a frame behind.
    void IView3DModal.DrawModal()
    {
        if (_knife == null) return;
        if (View.IsOverScene) UpdateKnifeSnap(View.MouseViewPixels);
        else
        {
            _snapper?.Forget();
            SetKnifeSnap(null);
        }
        DrawKnife();
    }

    void IView3DModal.CancelModal()
    {
        if (_knife != null) _lastKnife = "cancelled";
        ClearKnife();
    }

    private void KnifePress(InputCode code)
    {
        if (_knife == null) return;
        if (View3DControls.Matches(View3DAction.KnifeCut, code)) PlaceAtMarker();
        else if (View3DControls.Matches(View3DAction.KnifeConfirm, code)) ConfirmKnife();
        else if (View3DControls.Matches(View3DAction.KnifeCancel, code)) CancelKnife("cancelled");
        else if (View3DControls.Matches(View3DAction.KnifeUndo, code)) UndoKnifePoint();
    }

    // ---- the marker ----

    private static float KnifeVertexRadius => KnifeVertexPixels * View3D.PixelSize;
    private static float KnifeEdgeRadius => MeshPick.Radius(View3D.PixelSize);

    // held: the marker's element kept while the cursor moves on (MeshKnifeSnapper's hold); a
    // script's `point at` snaps afresh.
    private MeshKnifeSnap? SnapAt(Vector2 viewPixel, bool held = true)
    {
        if (!held) _snapper!.Forget();
        return _snapper!.Snap(_knife!, View.TransformView, viewPixel, KnifeVertexRadius, KnifeEdgeRadius, View.PicksThrough,
            held ? KnifeHoldPixels * View3D.PixelSize : 0f);
    }

    private void UpdateKnifeSnap(Vector2 cursor)
    {
        var key = (cursor, View.ViewProjection, _knife!.Revision, View.PicksThrough);
        if (_knifeSnapKey == key) return;
        _knifeSnapKey = key;
        SetKnifeSnap(SnapAt(cursor));
    }

    private void SetKnifeSnap(MeshKnifeSnap? snap)
    {
        _knifeSnap = snap;
        _knifeSnapReason = snap is { } s && _knife != null ? _knife.Check(s.Point) : null;
        if (snap == null) _knifeSnapKey = null;
        UpdateKnifeHeader();
    }

    private void UpdateKnifeHeader()
    {
        if (_knife == null)
        {
            _knifeHeader = "";
            return;
        }
        // Short, as the view's header is: why the marker is red first, else the keys.
        var text = new StringBuilder("Knife: ");
        if (_knifeSnap is { } snap && _knifeSnapReason != null) text.Append($"{_knifeSnapReason} ({snap.Point})");
        else text.Append($"{_knife.PointCount} points   Enter: cut   Esc: cancel   Backspace: undo point");
        _knifeHeader = text.ToString();
    }

    // ---- actions ----

    private bool PlaceAtMarker()
    {
        if (_knifeSnap is not { } snap)
        {
            _lastKnife = "refused: nothing under the cursor";
            _lastKnifePlaced = false;
            return false;
        }
        return PlaceKnifePoint(snap.Point);
    }

    private bool PlaceKnifePoint(MeshKnifePoint point)
    {
        var reason = _knife!.Add(point);
        _lastKnifePlaced = reason == null;
        _lastKnife = reason == null ? $"placed {MeshKnife.Normalize(point)}" : $"refused {point}: {reason}";
        if (reason != null) Log.Info($"knife: {point}: {reason}");
        // The marker's state against the new last point.
        if (_knifeSnap is { } snap) SetKnifeSnap(snap);
        else UpdateKnifeHeader();
        return reason == null;
    }

    private void UndoKnifePoint()
    {
        if (_knife!.RemoveLast()) _lastKnife = "point removed";
        if (_knifeSnap is { } snap) SetKnifeSnap(snap);
        else UpdateKnifeHeader();
    }

    private void CancelKnife(string why)
    {
        if (_knife == null) return;
        EndKnife();
        _lastKnife = why;
    }

    private void ConfirmKnife()
    {
        if (_knife == null) return;
        var points = _knife.Points.ToArray();
        EndKnife();
        if (points.Length < 2)
        {
            _lastKnife = "applied nothing (fewer than two points)";
            return;
        }
        var changed = RunOp("knife", (m, s) => MeshOps.Knife(m, s, points));
        _lastKnife = changed ? $"applied: {_lastOp}" : $"refused: {_lastOp}";
    }

    // ---- drawing ----

    private void DrawKnife()
    {
        if (_knife == null) return;
        var pixel = View3D.PixelSize;
        _knifeLines.Clear();
        _knifePoints.Clear();
        var invalid = _knifeSnapReason != null;
        for (var i = 0; i < _knife.SegmentCount; i++)
        {
            var (a, b) = _knife.SegmentPosition(i);
            _knifeLines.Add(new LineInstance3D(a, b, KnifeLineColor, KnifeLinePixels * pixel));
        }
        if (_knifeSnap is { } snap)
        {
            var color = invalid ? KnifeInvalidColor : KnifePointColor;
            if (snap.IsEdge)
            {
                var t = _knife.Topology;
                _knifeLines.Add(new LineInstance3D(t.Positions[snap.Point.A], t.Positions[snap.Point.B], invalid ? KnifeInvalidColor : KnifeEdgeColor, KnifeEdgePixels * pixel));
            }
            if (_knife.PointCount > 0)
                _knifeLines.Add(new LineInstance3D(_knife.PointPosition(_knife.PointCount - 1), snap.Position, invalid ? KnifeInvalidColor : KnifeLineColor, KnifeLinePixels * pixel));
            _knifePoints.Add(new PointInstance3D(snap.Position, color, (snap.OnVertex ? KnifeVertexDotPixels : KnifeEdgeDotPixels) * pixel));
        }
        for (var i = 0; i < _knife.PointCount; i++)
            _knifePoints.Add(new PointInstance3D(_knife.PointPosition(i), KnifePointColor, (i == _knife.PointCount - 1 ? KnifeLastPointPixels : KnifePointPixels) * pixel));

        TraceKnifeFrame(_knifeLineMesh is { CanUpdate: false } || _knifePointMesh is { CanUpdate: false });
        if (Fill(ref _knifeLineMesh, _knifeLines, LineInstance3D.HiddenWidth, "knife lines"))
            View.DrawLines(_knifeLineMesh, KnifeLinePixels * pixel, seeThrough: true, behindFade: 0f);
        if (Fill(ref _knifePointMesh, _knifePoints, "knife points"))
            View.DrawPoints(_knifePointMesh, KnifePointPixels * pixel, seeThrough: true, behindFade: 0f);
    }

    // The instances into a mesh with room for them (made again, twice the size, when they don't
    // fit); the rest hidden. false: nothing to draw.
    private static bool Fill(ref LineMesh3D? mesh, List<LineInstance3D> instances, float hiddenWidth, string name)
    {
        if (instances.Count == 0) return false;
        var capacity = mesh?.SegmentCount ?? 0;
        if (capacity < instances.Count)
        {
            if (mesh != null) MeshPreviewRenderer.Retire(mesh);
            capacity = Math.Max(16, (int)BitOperations.RoundUpToPowerOf2((uint)instances.Count));
            mesh = null;
        }
        var hidden = new LineInstance3D(Vector3.Zero, Vector3.Zero, Color.Transparent, hiddenWidth);
        while (instances.Count < capacity) instances.Add(hidden);
        if (mesh == null)
        {
            mesh = LineMesh3D.Create(name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(instances));
            return mesh != null;
        }
        if (!mesh.CanUpdate) return true;
        mesh.Update(0, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(instances));
        return true;
    }

    private static bool Fill(ref PointMesh3D? mesh, List<PointInstance3D> instances, string name)
    {
        if (instances.Count == 0) return false;
        var capacity = mesh?.PointCount ?? 0;
        if (capacity < instances.Count)
        {
            if (mesh != null) MeshPreviewRenderer.Retire(mesh);
            capacity = Math.Max(16, (int)BitOperations.RoundUpToPowerOf2((uint)instances.Count));
            mesh = null;
        }
        var hidden = new PointInstance3D(Vector3.Zero, Color.Transparent, PointInstance3D.HiddenDiameter);
        while (instances.Count < capacity) instances.Add(hidden);
        if (mesh == null)
        {
            mesh = PointMesh3D.Create(name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(instances));
            return mesh != null;
        }
        if (!mesh.CanUpdate) return true;
        mesh.Update(0, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(instances));
        return true;
    }

    private void DisposeKnife()
    {
        if (_knifeLineMesh != null) MeshPreviewRenderer.Retire(_knifeLineMesh);
        if (_knifePointMesh != null) MeshPreviewRenderer.Retire(_knifePointMesh);
        _knifeLineMesh = null;
        _knifePointMesh = null;
    }

    // ---- script verb ----

    private static MeshEditor? _knifeEditor;
    private static bool _knifeVerbRegistered;

    private void RegisterKnifeVerb()
    {
        _knifeEditor = this;
        if (_knifeVerbRegistered) return;
        _knifeVerbRegistered = true;
        EditorAutomation.RegisterVerb("meshknife", RunKnifeVerb);
    }

    private const string KnifeUsage = "meshknife: start | point vertex <i> | point edge <a> <b> <t> | point at <x> <y> | moveto vertex <i>|edge <a> <b> <t> | undo | apply | cancel | info | " +
        "expect running|idle | points <n> | segments <n> | snap none|vertex <i>|edge <a> <b> | valid | invalid [text] | placed | refused [text] | trace start|stop [file.csv]";

    private static string? RunKnifeVerb(string[] args)
    {
        var editor = _knifeEditor;
        if (editor == null || Workspace.ActiveEditor != editor) return "meshknife: no mesh editor is open (open a .mesh)";
        if (args.Length < 2) return KnifeUsage;
        var command = args[1].ToLowerInvariant();
        if (command == "start")
        {
            if (editor.IsViewing)
            {
                Log.Info("meshknife: start refused in View mode (1 / 2 / 3 to edit)");
                return null;
            }
            return editor.BeginKnife(fromKey: false) ? null : "meshknife: the knife can't start (paint mode, a transform or another tool running, no faces, or a source error)";
        }
        if (command == "info")
        {
            Log.Info("meshknife: " + editor.KnifeText());
            return null;
        }
        if (command == "expect" && args.Length > 2) return editor.ExpectKnife(args);
        if (command == "trace") return editor.RunKnifeTraceVerb(args);
        if (editor._knife == null) return $"meshknife: {command}: the knife isn't running (meshknife start)";
        switch (command)
        {
            case "point" when args.Length > 2 && args[2].Equals("at", StringComparison.OrdinalIgnoreCase) && args.Length > 4:
            {
                var at = editor.View.WindowToView(new Vector2(Float(args[3]), Float(args[4])));
                editor.SetKnifeSnap(editor.SnapAt(at, held: false));
                editor._knifeSnapKey = null;
                editor.PlaceAtMarker();
                return null;
            }
            case "point" when args.Length > 2:
            {
                if (ParseKnifePoint(args, 2) is not { } point) return KnifeUsage;
                editor.PlaceKnifePoint(point);
                return null;
            }
            case "moveto" when args.Length > 2:
            {
                if (ParseKnifePoint(args, 2) is not { } point) return KnifeUsage;
                if (!editor.View.Project(editor._knife.Position(point), out var pixel)) return $"meshknife: {point} is behind the eye";
                var window = editor.View.ViewToWindow(pixel);
                EditorAutomation.Insert(FormattableString.Invariant($"move {window.X:0.##} {window.Y:0.##}"), "frames 2");
                return null;
            }
            case "undo":
                editor.UndoKnifePoint();
                return null;
            case "apply":
                editor.ConfirmKnife();
                return null;
            case "cancel":
                editor.CancelKnife("cancelled");
                return null;
        }
        return KnifeUsage;
    }

    private static MeshKnifePoint? ParseKnifePoint(string[] args, int at) => args[at].ToLowerInvariant() switch
    {
        "vertex" or "v" when args.Length > at + 1 && Int(args[at + 1]) >= 0 => MeshKnifePoint.OnVertex(Int(args[at + 1])),
        "edge" or "e" when args.Length > at + 3 && Int(args[at + 1]) >= 0 && Int(args[at + 2]) >= 0 && float.IsFinite(Float(args[at + 3])) =>
            MeshKnifePoint.OnEdge(Int(args[at + 1]), Int(args[at + 2]), Float(args[at + 3])),
        _ => null,
    };

    private string KnifeText()
    {
        var text = new StringBuilder();
        if (_knife == null) text.Append("idle");
        else
        {
            text.Append($"running, {_knife.PointCount} points, {_knife.SegmentCount} cuts, {_knife.EdgePointCount} new vertices");
            if (_knife.PointCount > 0) text.Append(" [").Append(string.Join("; ", _knife.Points)).Append(']');
            text.Append(", marker ");
            if (_knifeSnap is { } snap) text.Append(FormattableString.Invariant($"{snap.Point} at {Vec(snap.Position)}, {(_knifeSnapReason == null ? "valid" : "invalid: " + _knifeSnapReason)}"));
            else text.Append("none");
            text.Append($", header '{_knifeHeader}'");
        }
        text.Append($"; last: {_lastKnife}");
        return text.ToString();
    }

    private string? ExpectKnife(string[] args)
    {
        string? Fail(string what) => $"meshknife: expected {what} ({KnifeText()})";
        switch (args[2].ToLowerInvariant())
        {
            case "running":
                return _knife != null ? null : Fail("the knife running");
            case "idle":
                return _knife == null ? null : Fail("the knife idle");
            case "points" when args.Length > 3:
                return (_knife?.PointCount ?? 0) == Int(args[3]) ? null : Fail($"{args[3]} points");
            case "segments" when args.Length > 3:
                return (_knife?.SegmentCount ?? 0) == Int(args[3]) ? null : Fail($"{args[3]} segments");
            case "snap" when args.Length > 3:
            {
                var want = args[3].ToLowerInvariant() == "none" ? (MeshKnifePoint?)null : ParseKnifeSnap(args, 3);
                if (args[3].ToLowerInvariant() != "none" && want == null) return KnifeUsage;
                var have = _knifeSnap?.Point;
                if (want == null) return have == null ? null : Fail("no marker");
                if (have is not { } h) return Fail($"the marker on {want}");
                return want.Value.IsVertex ? (h.IsVertex && h.Vertex == want.Value.Vertex ? null : Fail($"the marker on {want}"))
                    : (!h.IsVertex && h.A == want.Value.A && h.B == want.Value.B ? null : Fail($"the marker on edge {want.Value.A}-{want.Value.B}"));
            }
            case "valid":
                return _knifeSnap != null && _knifeSnapReason == null ? null : Fail("a valid marker");
            case "invalid":
            {
                if (_knifeSnap == null || _knifeSnapReason == null) return Fail("an invalid marker");
                var want = string.Join(' ', args.Skip(3));
                return _knifeSnapReason.Contains(want, StringComparison.Ordinal) ? null : Fail($"the marker invalid with '{want}'");
            }
            case "placed":
                return _lastKnifePlaced ? null : Fail("the last point placed");
            case "refused":
            {
                if (_lastKnifePlaced) return Fail("the last point refused");
                var want = string.Join(' ', args.Skip(3));
                return _lastKnife.Contains(want, StringComparison.Ordinal) ? null : Fail($"the last point refused with '{want}'");
            }
        }
        return KnifeUsage;
    }

    // snap vertex <i> | snap edge <a> <b> (any t)
    private static MeshKnifePoint? ParseKnifeSnap(string[] args, int at) => args[at].ToLowerInvariant() switch
    {
        "vertex" or "v" when args.Length > at + 1 => MeshKnifePoint.OnVertex(Int(args[at + 1])),
        "edge" or "e" when args.Length > at + 2 => MeshKnifePoint.OnEdge(Int(args[at + 1]), Int(args[at + 2]), 0.5f),
        _ => null,
    };
}
