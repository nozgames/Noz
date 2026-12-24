//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The level editor's overlays: every object's lines and dots (clip boxes, markers, entity
//  boxes, placeholders, lights; the selection's bounds where it has no outline,
//  LevelEditor.Outline.cs) as one line mesh and one dot mesh, and the picking pass's twins (only
//  what can be picked: visible, not locked) with each line's and dot's object. A marker the
//  project describes (LevelMarkerKinds) has its kind's shape and colour, filled, instead of
//  axes; one that is none of its kinds is drawn red. Built again when what they show changed
//  (the level, the loaded pieces, the selection, hiding, a transform's preview), before the
//  picking pass and the draw.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor
{
    private const float LineWidth = 1.5f;
    private const float SelectedLineWidth = 2.5f;
    private const float PickLineWidth = 6f;
    private const float LightDot = 9f;
    private const float PickDot = 14f;
    private const int RingSegments = 48;
    private const float ShapeFill = 0.35f, ShapeFillSelected = 0.6f;
    // A described marker shows faintly through what hides it: a place set against a wall has half
    // its shape inside the wall.
    private const float ShapeBehindFade = 0.6f;

    private LineMesh3D? _lines;
    private PointMesh3D? _points;
    private LineMesh3D? _pickLines;
    private PointMesh3D? _pickPoints;
    private LineMesh3D? _shapeLines;        // the described markers' shapes
    private FaceMesh3D? _faces;             // ... their filled parts
    private FaceMesh3D? _pickFaces;         // ... each corner's id its object's index
    private int[] _pickLineOwners = [];
    private int[] _pickPointOwners = [];
    private int _overlayLineCount;
    private int _overlayKey = int.MinValue;
    private LevelFile? _overlayLevel;

    private readonly List<LineInstance3D> _lineBuild = [];
    private readonly List<LineInstance3D> _shapeLineBuild = [];
    private readonly List<PointInstance3D> _pointBuild = [];
    private readonly List<LineInstance3D> _pickLineBuild = [];
    private readonly List<int> _pickLineOwnerBuild = [];
    private readonly List<PointInstance3D> _pickPointBuild = [];
    private readonly List<int> _pickPointOwnerBuild = [];
    private readonly List<FaceVertex3D> _faceBuild = [];
    private readonly List<FaceVertex3D> _pickFaceBuild = [];
    private readonly LevelMarkerShapes _shape = new();

    public static Color ClipColor(LevelCollisionKind kind) => LevelFile.ClipKindName(kind) switch
    {
        "clip" => Color.FromRgb(0x3F8CFF),
        "playerclip" => Color.FromRgb(0x4CD964),
        "monsterclip" => Color.FromRgb(0xE040E0),
        "slideclip" => Color.FromRgb(0xF2E04C),
        _ => Color.FromRgb(0xFF8C1A),
    };

    private void BuildOverlays()
    {
        var key = HashCode.Combine(_document.Revision, _scene.Revision, _version, View.XRay, View.IsLensView);
        if (key == _overlayKey && ReferenceEquals(_overlayLevel, Level) && _lines != null) return;
        _overlayKey = key;
        _overlayLevel = Level;
        Table();

        _lineBuild.Clear();
        _shapeLineBuild.Clear();
        _pointBuild.Clear();
        _pickLineBuild.Clear();
        _pickLineOwnerBuild.Clear();
        _pickPointBuild.Clear();
        _pickPointOwnerBuild.Clear();
        _faceBuild.Clear();
        _pickFaceBuild.Clear();

        for (var index = 0; index < _objects.Count; index++)
        {
            var obj = _objects[index];
            if (obj.IsGroup || IsHidden(obj)) continue;
            var selected = IsSelected(obj);
            var active = IsActive(obj);
            var pickable = !IsLocked(obj);
            var tint = active ? ActiveColor : SelectedColor;
            var width = selected ? SelectedLineWidth : LineWidth;
            switch (obj.Kind)
            {
                case LevelObjectKind.Mesh:
                {
                    // Selected and drawn, it has the outline (LevelEditor.Outline.cs); its bounds
                    // only while it converts, or without the outline's shaders.
                    var piece = _scene.Piece(obj);
                    if (!piece.Ready)
                        Box(piece.Min, piece.Max, obj.Matrix, selected ? tint : PlaceholderColor, width, pickable ? index : -1);
                    else if (selected && !Outlined(obj))
                        Box(piece.Min, piece.Max, obj.Matrix, tint, SelectedLineWidth, -1);
                    break;
                }
                case LevelObjectKind.Entity:
                {
                    var entity = _scene.Entity(obj.Asset);
                    var matrix = obj.Matrix;
                    var boxes = entity.Meta?.Boxes;
                    if (boxes is { Count: > 0 })
                        foreach (var box in boxes)
                            Box(box.Min, box.Max, matrix, selected && entity.Mesh == null ? tint : EntityBoxColor, width, pickable ? index : -1);
                    else if (entity.Mesh == null)
                        Box(entity.Min, entity.Max, matrix, selected ? tint : EntityBoxColor, width, pickable ? index : -1);
                    if (selected && !Outlined(obj) && (entity.Mesh != null || boxes is { Count: > 0 }))
                        Box(entity.Min, entity.Max, matrix, tint, SelectedLineWidth, -1);
                    break;
                }
                case LevelObjectKind.Clip:
                {
                    var h = obj.Size * 0.5f;
                    Box(-h, h, BoundsMatrix(obj), selected ? tint : ClipColor(obj.ClipKind), width, pickable ? index : -1);
                    break;
                }
                case LevelObjectKind.Marker:
                {
                    if (IsPictureCamera(obj))
                    {
                        // Looked through, its own lines would only frame the view.
                        if (!View.IsLensView) CameraLines(obj, selected ? tint : MarkerColor, width, pickable ? index : -1);
                        if (pickable) PickPoint(obj.Position, index);
                        break;
                    }
                    var matrix = BoundsMatrix(obj);
                    var kind = LevelMarkerKinds.Project.KindOf(obj);
                    if (kind != null && LevelMarkerShapes.Draws(kind.Shape))
                    {
                        Shape(kind, matrix, selected ? tint : kind.Color, selected, width, pickable ? index : -1);
                        break;
                    }
                    var plain = kind?.Color ?? (LevelMarkerKinds.Project.Family(obj) != null ? MarkerProblemColor : MarkerColor);
                    var color = selected ? tint : plain;
                    if (obj.MarkerType == "cube")
                        Box(-obj.Size, obj.Size, matrix, color, width, pickable ? index : -1);
                    else
                    {
                        Line(Vector3.Transform(new Vector3(-obj.Size.X, 0, 0), matrix), Vector3.Transform(new Vector3(obj.Size.X, 0, 0), matrix), color, width, pickable ? index : -1);
                        Line(Vector3.Transform(new Vector3(0, -obj.Size.Y, 0), matrix), Vector3.Transform(new Vector3(0, obj.Size.Y, 0), matrix), color, width, pickable ? index : -1);
                        Line(Vector3.Transform(new Vector3(0, 0, -obj.Size.Z), matrix), Vector3.Transform(new Vector3(0, 0, obj.Size.Z), matrix), color, width, pickable ? index : -1);
                    }
                    // Its facing: a short arrow along -Z (yaw 0 faces -Z).
                    var origin = obj.Position;
                    var facing = Vector3.TransformNormal(-Vector3.UnitZ, LevelFile.RotationMatrix(obj.Yaw, obj.Rotation));
                    Line(origin, origin + facing * MathF.Max(MathF.Max(obj.Size.X, obj.Size.Z), 0.5f) * 1.5f, color, width, -1);
                    if (pickable) PickPoint(obj.Position, index);
                    break;
                }
                case LevelObjectKind.Light:
                {
                    var color = new Color(obj.Color.X, obj.Color.Y, obj.Color.Z, 1f);
                    _pointBuild.Add(new PointInstance3D(obj.Position, selected ? tint : color, selected ? LightDot + 3f : LightDot));
                    if (selected)
                        Ring(obj.Position, obj.Radius, tint, LineWidth, pickable ? index : -1);
                    if (pickable) PickPoint(obj.Position, index);
                    break;
                }
            }
        }

        DisposeOverlays();
        _overlayLineCount = _lineBuild.Count + _shapeLineBuild.Count;
        _lines = LineMesh3D.Create("LevelEditorLines", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_lineBuild));
        if (_shapeLineBuild.Count > 0)
            _shapeLines = LineMesh3D.Create("LevelEditorShapeLines", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_shapeLineBuild));
        _points = PointMesh3D.Create("LevelEditorPoints", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pointBuild));
        _pickLines = LineMesh3D.Create("LevelEditorPickLines", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pickLineBuild));
        _pickPoints = PointMesh3D.Create("LevelEditorPickPoints", System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_pickPointBuild));
        _pickLineOwners = [.. _pickLineOwnerBuild];
        _pickPointOwners = [.. _pickPointOwnerBuild];
        _faces = Faces("LevelEditorFaces", _faceBuild);
        _pickFaces = Faces("LevelEditorPickFaces", _pickFaceBuild);
    }

    private static FaceMesh3D? Faces(string name, List<FaceVertex3D> vertices)
    {
        if (vertices.Count == 0) return null;
        var indices = new uint[vertices.Count];
        for (var i = 0; i < indices.Length; i++) indices[i] = (uint)i;
        return FaceMesh3D.Create(name, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(vertices), indices);
    }

    // A described marker: its lines in the given colour, filled in its kind's.
    private void Shape(LevelMarkerKind kind, in Matrix4x4 matrix, Color color, bool selected, float width, int owner)
    {
        _shape.Build(kind);
        foreach (var (a, b) in _shape.Lines)
            Line(Vector3.Transform(a, matrix), Vector3.Transform(b, matrix), color, width, owner, _shapeLineBuild);
        var fill = kind.Color.WithAlpha(selected ? ShapeFillSelected : ShapeFill);
        foreach (var (a, b, c) in _shape.Faces)
            foreach (var corner in (ReadOnlySpan<Vector3>)[a, b, c])
            {
                var at = Vector3.Transform(corner, matrix);
                _faceBuild.Add(new FaceVertex3D(at, 0, fill));
                if (owner >= 0) _pickFaceBuild.Add(new FaceVertex3D(at, owner, Color.White));
            }
    }

    private void Line(Vector3 a, Vector3 b, Color color, float width, int owner, List<LineInstance3D>? into = null)
    {
        (into ?? _lineBuild).Add(new LineInstance3D(a, b, color, width));
        if (owner < 0) return;
        _pickLineBuild.Add(new LineInstance3D(a, b, color));
        _pickLineOwnerBuild.Add(owner);
    }

    private void PickPoint(Vector3 at, int owner)
    {
        _pickPointBuild.Add(new PointInstance3D(at, Color.White));
        _pickPointOwnerBuild.Add(owner);
    }

    private void Box(Vector3 min, Vector3 max, in Matrix4x4 matrix, Color color, float width, int owner)
    {
        Span<Vector3> c = stackalloc Vector3[8];
        for (var i = 0; i < 8; i++)
            c[i] = Vector3.Transform(new Vector3((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z), matrix);
        ReadOnlySpan<int> edges = [0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7];
        for (var e = 0; e < edges.Length; e += 2)
            Line(c[edges[e]], c[edges[e + 1]], color, width, owner);
    }

    // A horizontal circle (a light's reach).
    private void Ring(Vector3 center, float radius, Color color, float width, int owner)
    {
        var previous = center + new Vector3(radius, 0f, 0f);
        for (var i = 1; i <= RingSegments; i++)
        {
            var angle = i * MathF.Tau / RingSegments;
            var next = center + new Vector3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
            Line(previous, next, color, width, owner);
            previous = next;
        }
    }

    private void DrawOverlays()
    {
        View.DrawFaces(_faces, seeThrough: true, behindFade: ShapeBehindFade);
        View.DrawLines(_shapeLines, LineWidth, seeThrough: true, behindFade: ShapeBehindFade);
        View.DrawLines(_lines, LineWidth);
        View.DrawPoints(_points, LightDot);
    }

    private void DisposeOverlays()
    {
        if (_lines != null) MeshPreviewRenderer.Retire(_lines);
        if (_shapeLines != null) MeshPreviewRenderer.Retire(_shapeLines);
        if (_points != null) MeshPreviewRenderer.Retire(_points);
        if (_pickLines != null) MeshPreviewRenderer.Retire(_pickLines);
        if (_pickPoints != null) MeshPreviewRenderer.Retire(_pickPoints);
        if (_faces != null) MeshPreviewRenderer.Retire(_faces);
        if (_pickFaces != null) MeshPreviewRenderer.Retire(_pickFaces);
        _lines = null;
        _shapeLines = null;
        _points = null;
        _pickLines = null;
        _pickPoints = null;
        _faces = null;
        _pickFaces = null;
    }
}
