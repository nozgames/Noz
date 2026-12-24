//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Vertex snap and Auto Merge in the mesh editor's G / R / S (the view's modal transform,
//  View3D.Transform.cs; the mesh editor as its target, MeshEditor.Transform.cs). Blender's
//  vertex snapping and Auto Merge. Auto Merge is on unless its toolbar button (beside
//  Proportional Editing, the edit modes 1 / 2 / 3) is off: Editor3DViewSettings.AutoMerge, kept
//  with the editor's settings.
//
//    Ctrl on G   the mesh editor's Ctrl on a Grab is the vertex snap (IView3DTransformTarget.
//                SnapsMove / SnapMove), not the increment snap (R and S keep theirs): while Ctrl
//                is held, nothing typed and no axis locked, the anchor sits on the nearest vertex
//                under the cursor within VertexSnapPixels times View3D.PixelSize
//                (MeshVertexSnapper: visible, used by a face, not one being moved; without X-ray
//                not hidden behind the surface the moved faces leave), drawn as an orange dot in a
//                white ring, the header saying "Snap: vertex N"; with none under the cursor the
//                move is G's, unsnapped. Pressing or letting go of Ctrl mid-drag turns it on and
//                off. X / Y / Z and typed values work as in G and turn it off.
//    anchor      the active vertex when it is one of those moved, else the moved vertex nearest
//                where the cursor was when the grab started (edge and face modes: their
//                vertices); chosen the first time Ctrl snaps.
//    auto merge  confirming any G / R / S (snapped or not) is one undo step: the move, then each
//                moved vertex that ended within MeshOps.WeldDistance (0.01 mm: only on it; a drag
//                lands on the 0.1 mm grid, so near misses stay apart) of a vertex that didn't
//                move welded into it, the target kept (MeshOps.FindWelds /
//                MeshOps.Weld: Merge's face rebuild; faces that collapse go, a face pinched in two
//                becomes two, weights carried as M does). A pair already that close when the
//                transform started isn't welded (a generated mesh's split seams stay split when
//                the selection moves); the vertex a Ctrl snap put the anchor on always is. Two
//                vertices without a bone in common never are (MeshOps.ShareBone: a rigged
//                mesh's rigid parts, a plate on a hull, stay apart however close).
//                Nothing landed, or Auto Merge off: a plain move (a Ctrl snap still puts the
//                anchor on its vertex). A cancelled transform merges nothing.
//    modes       vertex, edge and face select modes (welds are by vertex); View, paint, weight,
//                Animate and Ragdoll modes keep the view's own Ctrl and never merge.
//
//  Script verb (meshxform, MeshEditor.Transform.cs; the grab itself by keys: `key g`,
//  `keydown ctrl`, `moveby` / `meshxform hover <v>`, `keyup ctrl`, `key enter` or `click`):
//    meshxform hover <vertex>                    the mouse onto where a vertex shows
//    meshxform expect snap <vertex>|none         the vertex the anchor snaps onto now
//    meshxform expect anchor <vertex>            the vertex that follows the cursor
//    meshxform expect welded <n>                 vertices the last confirmed transform welded
//    meshxform automerge [on|off|toggle]         Auto Merge (no argument: says whether it is on)
//    meshxform expect count <vertices> [<faces>] the mesh's vertices (and faces)
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class MeshEditor
{
    public const float VertexSnapPixels = 14f;
    private const float SnapTargetPixels = 13f;
    private const float SnapTargetInnerPixels = 7f;
    private static readonly Color SnapTargetRing = Color.White;
    private static readonly Color SnapTargetColor = Color.FromRgb(0xFF8C00);

    private int _snapAnchor = -1;               // -1: not chosen yet (the first Ctrl snap)
    private int _snapTarget = -1;               // the vertex the anchor sits on now, -1 none
    private MeshVertexSnapper? _vertexSnapper;
    private string _lastMerge = "none";
    private int _lastWelded;
    private readonly List<PointInstance3D> _snapPoints = [];
    private PointMesh3D? _snapPointMesh;

    // A transform of the mesh's vertices (not a bone, not a ragdoll body) is running.
    private bool IsVertexTransform => View.IsTransforming && _animXform == null && _ragdollXform == null && _xformVertices.Length > 0;

    private void ClearVertexSnap()
    {
        _snapAnchor = -1;
        _snapTarget = -1;
        _vertexSnapper = null;
    }

    // Every frame of a Grab (SnapMove): the anchor's move onto the vertex under the cursor, or
    // null (Ctrl up, typed, an axis, nothing there).
    private Vector3? VertexSnap(in View3DTransformView view, Vector2 start, Vector2 mouse, bool snapping, out string? label)
    {
        _snapTarget = -1;
        label = null;
        if (!snapping)
        {
            if (View3DControls.IsHeld(View3DAction.TransformSnap)) label = "Snap: off";
            return null;
        }
        if (_snapAnchor < 0) ChooseSnapAnchor(view, start);
        _vertexSnapper ??= new MeshVertexSnapper(_document.BoundSelection().Topology, _document.BoundSelection(), _xformVertices);
        _snapTarget = _snapAnchor >= 0 && View.IsOverScene ? _vertexSnapper.Nearest(view, mouse, VertexSnapPixels * View3D.PixelSize, View.PicksThrough) : -1;
        if (_snapTarget < 0)
        {
            label = "Snap: no vertex";
            return null;
        }
        label = $"Snap: vertex {_snapTarget}";
        return _xformStart[_snapTarget] - _xformStart[_snapAnchor];
    }

    private void ChooseSnapAnchor(in View3DTransformView view, Vector2 start)
    {
        var selection = _document.BoundSelection();
        if (selection.Active.Kind == MeshElementKind.Vertex && Array.IndexOf(_xformVertices, selection.Active.Index) >= 0)
        {
            _snapAnchor = selection.Active.Index;
            return;
        }
        var best = float.MaxValue;
        foreach (var v in _xformVertices)
        {
            if (!view.Project(_xformStart[v], out var p)) continue;
            var d = Vector2.DistanceSquared(p, start);
            if (d < best) { best = d; _snapAnchor = v; }
        }
        if (_snapAnchor < 0 && _xformVertices.Length > 0) _snapAnchor = _xformVertices[0];
    }

    // CommitTransform for the mesh's vertices: positions are the move (rounded). The welds
    // (Auto Merge) with it, one undo step; nothing moved, nothing.
    private void CommitVertexTransform(Vector3[] positions, bool moved)
    {
        var selection = _document.BoundSelection();
        var anchor = _snapAnchor;
        var target = anchor >= 0 ? _snapTarget : -1;
        if (target >= 0)
        {
            positions[anchor] = _xformStart[target];
            moved = true;
        }
        var vertices = _xformVertices;
        _overlay.ResetPositions();
        _surface.ResetPositions();
        _xformVertices = [];
        ClearVertexSnap();
        _lastWelded = 0;
        if (!moved)
        {
            _lastMerge = "nothing moved";
            return;
        }
        var mesh = _document.Source;
        var welds = Editor3DViewSettings.AutoMerge ? MeshOps.FindWelds(selection, positions, vertices, before: _xformStart, mesh: mesh) : [];
        if (target >= 0 && Editor3DViewSettings.AutoMerge && MeshOps.ShareBone(mesh, anchor, target)) welds[anchor] = target;
        if (welds.Count == 0)
        {
            _lastMerge = Editor3DViewSettings.AutoMerge ? "moved, nothing welded" : "moved, Auto Merge off";
            Undo.Record(_document);
            _document.SetVertexPositions(positions);
            CancelPicks();
            return;
        }
        var result = MeshOps.Weld(_document.Source, selection, positions, welds);
        _lastOp = $"auto merge: {result.Message}";
        _lastOpChanged = result.Changed;
        Undo.Record(_document);
        if (!result.Changed)
        {
            // (Can't happen with FindWelds' pairs; the move alone then.)
            Log.Info(result.Message);
            _lastMerge = $"refused: {result.Message}";
            _document.SetVertexPositions(positions);
            CancelPicks();
            return;
        }
        _document.SetTopology(result.Mesh!, result.Topology!, result.Selection!);
        CancelPicks();
        _lastWelded = welds.Count;
        _lastMerge = $"{result.Message}{(target >= 0 ? $" (snapped onto vertex {target})" : "")}";
        Log.Info(_lastMerge);
    }

    // Auto Merge's toolbar button, beside Proportional Editing: lit while a confirmed G / R / S welds.
    private View3DToolbarItem? _autoMergeItem;
    private View3DToolbarItem AutoMergeToolbarItem => _autoMergeItem ??= new(WidgetIds.AutoMergeToggle, EditorAssets.Sprites.IconConnected, "Auto Merge")
    {
        OnPress = ToggleAutoMerge,
        IsSelected = () => Editor3DViewSettings.AutoMerge,
        IsShown = () => ((IView3DTransformTarget)this).HasProportional,
        Tooltip = "Auto Merge: a confirmed move welds each moved vertex that lands on another (lit); never two without a bone in common",
    };

    private void ToggleAutoMerge() => SetAutoMerge(!Editor3DViewSettings.AutoMerge);

    private void SetAutoMerge(bool on)
    {
        Editor3DViewSettings.AutoMerge = on;
        Log.Info($"meshxform: auto merge {(on ? "on" : "off")}");
    }

    private string? RunAutoMergeVerb(string[] args)
    {
        switch (args.Length > 2 ? args[2].ToLowerInvariant() : "")
        {
            case "": Log.Info($"meshxform: auto merge {(Editor3DViewSettings.AutoMerge ? "on" : "off")}"); return null;
            case "on" or "1": SetAutoMerge(true); return null;
            case "off" or "0": SetAutoMerge(false); return null;
            case "toggle": ToggleAutoMerge(); return null;
        }
        return "meshxform: automerge [on|off|toggle]";
    }

    // The snap target: a white ring round an orange dot, over everything.
    private void DrawVertexSnap()
    {
        if (!IsVertexTransform || View.Transform.Mode != View3DTransformMode.Translate || _snapTarget < 0 || (uint)_snapTarget >= (uint)_xformStart.Length) return;
        var pixel = View3D.PixelSize;
        var at = _xformStart[_snapTarget];
        _snapPoints.Clear();
        _snapPoints.Add(new PointInstance3D(at, SnapTargetRing, SnapTargetPixels * pixel));
        _snapPoints.Add(new PointInstance3D(at, SnapTargetColor, SnapTargetInnerPixels * pixel));
        if (Fill(ref _snapPointMesh, _snapPoints, "vertex snap target"))
            View.DrawPoints(_snapPointMesh, SnapTargetPixels * pixel, seeThrough: true, behindFade: 0f);
    }

    private void DisposeVertexSnap()
    {
        if (_snapPointMesh != null) MeshPreviewRenderer.Retire(_snapPointMesh);
        _snapPointMesh = null;
    }

    private string? ExpectVertexSnap(string[] args)
    {
        switch (args[2].ToLowerInvariant())
        {
            case "snap" when args.Length > 3:
            {
                var want = args[3].Equals("none", StringComparison.OrdinalIgnoreCase) ? -1 : Int(args[3]);
                var now = IsVertexTransform ? _snapTarget : -1;
                return now == want ? null : $"meshxform: expected snap {(want < 0 ? "none" : $"vertex {want}")}, is {(now < 0 ? "none" : $"vertex {now}")} (anchor {_snapAnchor}, {View.Transform.HeaderText})";
            }
            case "anchor" when args.Length > 3:
                return IsVertexTransform && _snapAnchor == Int(args[3]) ? null : $"meshxform: expected anchor {args[3]}, is {(IsVertexTransform ? _snapAnchor < 0 ? "not chosen (no Ctrl snap yet)" : _snapAnchor.ToString() : "none (no transform running)")}";
            case "welded" when args.Length > 3:
                return _lastWelded == Int(args[3]) ? null : $"meshxform: expected {args[3]} welded, the last transform welded {_lastWelded} ({_lastMerge})";
            case "count" when args.Length > 3:
            {
                var mesh = _document.Source;
                var vertices = mesh.Vertices.Count;
                var faces = mesh.FaceCount;
                if (vertices != Int(args[3]) || (args.Length > 4 && faces != Int(args[4])))
                    return $"meshxform: expected {args[3]} vertices{(args.Length > 4 ? $" and {args[4]} faces" : "")}, the mesh has {vertices} and {faces}";
                return null;
            }
        }
        return null;
    }

    // `meshxform hover <vertex>`: a mouse step onto where the vertex shows (where it was when a
    // running transform began).
    private string? HoverVertex(string[] args)
    {
        var v = Int(args[2]);
        var positions = _document.Topology.Positions;
        if ((uint)v >= (uint)positions.Length) return $"meshxform: no vertex {args[2]}";
        if (!View.Project(positions[v], out var pixel)) return $"meshxform: vertex {v} is behind the eye";
        var window = View.ViewToWindow(pixel);
        EditorAutomation.Insert(FormattableString.Invariant($"move {window.X:0.##} {window.Y:0.##}"));
        return null;
    }

    private string VertexSnapText() =>
        IsVertexTransform ? $"vertex snap: anchor {(_snapAnchor < 0 ? "not chosen" : _snapAnchor.ToString())}, snap {(_snapTarget < 0 ? "none" : _snapTarget.ToString())}; last merge {_lastMerge}" : $"last merge {_lastMerge}, welded {_lastWelded}";
}

// The vertex under a cursor that the mesh editor's Ctrl snap puts the grab's anchor on: visible
// (not hidden), used by a face, not one of those moving; within a radius of view pixels, the
// nearest first; without see-through not behind the surface (the faces not hidden and not
// moving: the moving ones are elsewhere by then).
public sealed class MeshVertexSnapper
{
    public const int OcclusionTests = 64;

    private readonly MeshTopology _topology;
    private readonly MeshSelection? _selection;
    private readonly bool[] _moving;
    private readonly bool[] _candidate;
    private readonly List<(float Distance, int Vertex)> _found = [];
    private MeshRayTree? _tree;
    private float _eps;
    private float _reach;
    private (Vector2 Cursor, Matrix4x4 ViewProjection, Vector2 Pixels, float Radius, bool SeeThrough)? _lastKey;
    private int _last = -1;

    public MeshVertexSnapper(MeshTopology topology, MeshSelection? selection, IReadOnlyCollection<int> moving)
    {
        _topology = topology;
        _selection = selection;
        _moving = new bool[topology.VertexCount];
        foreach (var v in moving)
            if ((uint)v < (uint)_moving.Length) _moving[v] = true;
        _candidate = new bool[topology.VertexCount];
        for (var f = 0; f < topology.FaceCount; f++)
            foreach (var v in topology.FaceVertices[f])
                if ((uint)v < (uint)_candidate.Length) _candidate[v] = true;
        for (var v = 0; v < _candidate.Length; v++)
            _candidate[v] &= !_moving[v] && _selection?.IsVertexHidden(v) != true;
    }

    // The vertex, or -1.
    public int Nearest(in View3DTransformView view, Vector2 cursor, float radius, bool seeThrough)
    {
        var key = (cursor, view.ViewProjection, view.Pixels, radius, seeThrough);
        if (_lastKey == key) return _last;
        _lastKey = key;
        var t = _topology;
        _found.Clear();
        for (var v = 0; v < _candidate.Length; v++)
        {
            if (!_candidate[v] || !view.Project(t.Positions[v], out var p)) continue;
            if (p.X < 0f || p.Y < 0f || p.X > view.Pixels.X || p.Y > view.Pixels.Y) continue;
            var d = Vector2.Distance(p, cursor);
            if (d <= radius) _found.Add((d, v));
        }
        _found.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.Vertex.CompareTo(b.Vertex));
        _last = -1;
        var tests = 0;
        foreach (var (_, v) in _found)
        {
            if (seeThrough) { _last = v; break; }
            if (++tests > OcclusionTests) break;
            _tree ??= MeshKnifeSnapper.SurfaceTree(t, IsSurface, out _eps, out _reach);
            if (!MeshKnifeSnapper.IsShown(_tree, t.Positions[v], view, _eps, _reach)) continue;
            _last = v;
            break;
        }
        return _last;
    }

    private bool IsSurface(int f)
    {
        if (_selection?.IsFaceHidden(f) == true) return false;
        foreach (var v in _topology.FaceVertices[f])
            if (_moving[v]) return false;
        return true;
    }
}
