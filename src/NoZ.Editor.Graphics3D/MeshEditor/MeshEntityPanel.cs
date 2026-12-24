//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's entity data (EntityMeta, its .meta [entity] section) in the mesh editor. Engine
//  generic: the kind is a word the game reads, properties are text.
//
//  Inspector (ENTITY section): Add entity (a box around the mesh) or Remove entity; the kind; Edit
//  bounds, an icon toggle like Unity's Edit Collider; each box's min and max (meters, model space,
//  Y up), its bone when it has one, Remove box; Add box; the default properties (key and value; an
//  empty key drops the row), Add property.
//
//  Scene, only while Edit bounds is on (off by default, and off again when another mesh is shown,
//  so the boxes never sit over the mesh or take its clicks otherwise): every box's edges over the
//  mesh in a collider green (the one being dragged or hovered paler), a handle in the middle of
//  each face that drags that face along its axis (resize) and one at the centre that moves the box
//  in the two axes facing the view most. The handles take a press before mesh selection or the
//  view does; over one the cursor is Move (centre) or Scale along the face's axis. Values snap to
//  a centimetre. A drag or an inspector change is undoable and marks the mesh changed: Ctrl+S
//  writes the .meta. The box values in the inspector edit with the toggle off too.
//
//  Script verb (EditorAutomation): `entity edit [0|1]` turns Edit bounds off or on (no argument:
//  logs it), `entity handles` logs each handle's window position, `entity drag <box> <handle> <dx>
//  <dy> [frames]` drags it by that many pixels with the mouse (handles: center, minx, maxx, miny,
//  maxy, minz, maxz); both need Edit bounds on.
//

using System.Globalization;
using System.Numerics;
using NoZ;
using NoZ.Editor;

namespace NoZ.Editor.Graphics3D;

internal static partial class MeshEntityPanel
{
    private static partial class WidgetIds
    {
        public static partial WidgetId AddEntity { get; }
        public static partial WidgetId RemoveEntity { get; }
        public static partial WidgetId Kind { get; }
        public static partial WidgetId EditBounds { get; }
        public static partial WidgetId BoxMin { get; }
        public static partial WidgetId BoxMax { get; }
        public static partial WidgetId BoxBone { get; }
        public static partial WidgetId RemoveBox { get; }
        public static partial WidgetId AddBox { get; }
        public static partial WidgetId PropertyKey { get; }
        public static partial WidgetId PropertyValue { get; }
        public static partial WidgetId AddProperty { get; }
    }

    private const int HandleCount = 7;     // center, then min/max per axis
    private static readonly string[] HandleNames = ["center", "minx", "maxx", "miny", "maxy", "minz", "maxz"];
    private const float HandleSize = 0.14f;
    private const float LineWidth = 0.012f;
    private const float Snap = 0.01f;
    // Unity's collider green: apart from the selection's orange and the sharp edges' cyan.
    private static readonly Color BoxColor = new(0.57f, 0.96f, 0.55f, 1f);
    private static readonly Color ActiveColor = new(0.85f, 1f, 0.82f, 1f);
    private static readonly Color HandleColor = new(1f, 1f, 1f, 1f);

    // The mesh whose boxes are being edited (Edit bounds on); null: off.
    private static MeshDocument? _editing;
    private static int _hoverBox = -1, _hoverHandle = -1;

    // The last drawn view: model space to the workspace.
    private static Matrix4x4 _toWorkspace;
    private static MeshDocument? _drawn;

    // A drag in progress.
    private static MeshDocument? _dragDocument;
    private static int _dragBox = -1, _dragHandle = -1;
    private static Vector2 _dragStart;
    private static Vector3 _startMin, _startMax;
    private static bool _dragMoved;

    public static bool IsDragging => _dragDocument != null;
    public static bool IsEditing(MeshDocument? doc) => doc != null && _editing == doc && doc.Entity is { Boxes.Count: > 0 };

    public static void SetEditing(MeshDocument? doc, bool on)
    {
        if (!on && _editing != doc) return;
        if (_dragDocument != null) EndDrag();
        _editing = on ? doc : null;
        _hoverBox = _hoverHandle = -1;
    }

    // For `view3d info`.
    public static string Describe(MeshDocument? doc) =>
        doc?.Entity is not { } entity ? "bounds: no entity"
        : $"bounds edit {(IsEditing(doc) ? "on" : "off")} ({entity.Boxes.Count} box{(entity.Boxes.Count == 1 ? "" : "es")}{(IsEditing(doc) ? $", drawn {_drawnBoxes}" : "")})";

    // ---------------------------------------------------------------- inspector

    public static void InspectorUI(MeshDocument doc)
    {
        using (EditorInspector.BeginSection("ENTITY"))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            if (doc.EntityError != null)
            {
                using (EditorInspector.BeginProperty("Error")) UI.Text(doc.EntityError, EditorStyle.Text.Primary);
                return;
            }
            var entity = doc.Entity;
            if (entity == null)
            {
                using (EditorInspector.BeginProperty(""))
                    if (UI.Button(WidgetIds.AddEntity, "Add entity", EditorStyle.Button.Secondary))
                    {
                        Undo.Record(doc);
                        entity = new EntityMeta();
                        entity.Boxes.Add(DefaultBox(doc, ""));
                        doc.Entity = entity;
                    }
                return;
            }

            using (EditorInspector.BeginProperty("Kind"))
            {
                var kind = EditorInspector.TextField(WidgetIds.Kind, entity.Kind, doc);
                if (kind != entity.Kind) entity.Kind = kind.Trim();
            }

            if (entity.Boxes.Count > 0)
            {
                var editing = IsEditing(doc);
                using (EditorInspector.BeginProperty("Edit bounds"))
                    if (UI.Button(WidgetIds.EditBounds, EditorAssets.Sprites.IconBounds, EditorStyle.Button.ToggleIcon, isSelected: editing))
                        SetEditing(doc, !editing);
                EditorInspector.Tooltip(WidgetIds.EditBounds, editing ? "Stop editing bounds" : "Edit bounds in the view");
            }

            for (var i = 0; i < entity.Boxes.Count; i++)
            {
                var box = entity.Boxes[i];
                var label = box.Name.Length == 0 ? "Box" : "Box " + box.Name;
                using (EditorInspector.BeginProperty(label + " min"))
                {
                    var min = EditorInspector.Vector3Field(WidgetIds.BoxMin + i * 8, box.Min, doc, 0.05f, 0.01f, format: "0.###");
                    if (min != box.Min) box.Min = Vector3.Min(min, box.Max);
                }
                using (EditorInspector.BeginProperty(label + " max"))
                {
                    var max = EditorInspector.Vector3Field(WidgetIds.BoxMax + i * 8, box.Max, doc, 0.05f, 0.01f, format: "0.###");
                    if (max != box.Max) box.Max = Vector3.Max(max, box.Min);
                }
                if (box.Bone.Length > 0)
                    using (EditorInspector.BeginProperty(label + " bone"))
                    {
                        var bone = EditorInspector.TextField(WidgetIds.BoxBone + i, box.Bone, doc);
                        if (bone != box.Bone) box.Bone = bone.Trim();
                    }
                using (EditorInspector.BeginProperty(""))
                    if (UI.Button(WidgetIds.RemoveBox + i, "Remove " + label.ToLowerInvariant(), EditorStyle.Button.Secondary))
                    {
                        Undo.Record(doc);
                        entity.Boxes.RemoveAt(i);
                        return;
                    }
            }
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.AddBox, "Add box", EditorStyle.Button.Secondary))
                {
                    Undo.Record(doc);
                    entity.Boxes.Add(DefaultBox(doc, entity.NewBoxName()));
                }

            for (var i = 0; i < entity.Properties.Count; i++)
            {
                var (key, value) = entity.Properties[i];
                using (EditorInspector.BeginProperty(i == 0 ? "Properties" : ""))
                using (UI.BeginRow(EditorStyle.Control.Spacing))
                {
                    string newKey, newValue;
                    using (UI.BeginFlex()) newKey = EditorInspector.TextField(WidgetIds.PropertyKey + i, key, doc).Trim();
                    using (UI.BeginFlex()) newValue = EditorInspector.TextField(WidgetIds.PropertyValue + i, value, doc).Trim();
                    if (newKey != key || newValue != value)
                    {
                        if (newKey.Length == 0 && newKey != key)
                        {
                            entity.Properties.RemoveAt(i);
                            return;
                        }
                        entity.Properties[i] = new(newKey, newValue);
                    }
                }
            }
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.AddProperty, "Add property", EditorStyle.Button.Secondary))
                {
                    Undo.Record(doc);
                    var name = "key";
                    for (var n = 2; entity.Properties.Any(p => p.Key == name); n++) name = "key" + n;
                    entity.Properties.Add(new(name, "0"));
                }

            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.RemoveEntity, "Remove entity", EditorStyle.Button.Secondary))
                {
                    Undo.Record(doc);
                    doc.Entity = null;
                }
        }
    }

    // A new box: the mesh's bounds when known, else a 1 m cube on the origin.
    private static EntityMeta.Box DefaultBox(MeshDocument doc, string name)
    {
        var (min, max) = doc.ImportedBounds ?? (new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 1f, 0.5f));
        return new EntityMeta.Box { Name = name, Min = Round(min), Max = Round(max) };
    }

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X / Snap) * Snap, MathF.Round(v.Y / Snap) * Snap, MathF.Round(v.Z / Snap) * Snap);

    // ---------------------------------------------------------------- scene

    private static int _drawnBoxes;

    // MeshEditor.Update, after the mesh: the boxes and their handles, with the workspace camera,
    // while Edit bounds is on for this mesh. Showing another mesh turns it off.
    public static void DrawOverlay(MeshDocument doc, in Matrix4x4 toWorkspace)
    {
        _toWorkspace = toWorkspace;
        _drawn = doc;
        _drawnBoxes = 0;
        if (_editing != null && _editing != doc) SetEditing(_editing, false);
        if (!IsEditing(doc) || doc.Entity is not { Boxes.Count: > 0 } entity) return;
        _drawnBoxes = entity.Boxes.Count;
        using (Gizmos.PushState(EditorLayer.Tool))
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Span<Vector2> corners = stackalloc Vector2[8];
            Span<bool> front = stackalloc bool[8];
            for (var b = 0; b < entity.Boxes.Count; b++)
            {
                var box = entity.Boxes[b];
                var active = _dragDocument == doc && _dragBox == b;
                var hovered = _dragDocument == null && _hoverBox == b;
                for (var c = 0; c < 8; c++)
                    front[c] = Project(Corner(box, c), out corners[c]);
                Gizmos.SetColor(active ? ActiveColor : BoxColor);
                for (var c = 0; c < 8; c++)
                    for (var axis = 0; axis < 3; axis++)
                    {
                        var other = c | (1 << axis);
                        if (other == c || !front[c] || !front[other]) continue;
                        Gizmos.DrawLine(corners[c], corners[other], LineWidth, extendEnds: true);
                    }
                for (var h = 0; h < HandleCount; h++)
                {
                    if (!Project(HandlePoint(box, h), out var at)) continue;
                    Gizmos.SetColor((active && _dragHandle == h) || (hovered && _hoverHandle == h) ? BoxColor : HandleColor);
                    Gizmos.DrawRect(at, h == 0 ? HandleSize * 1.3f : HandleSize);
                }
            }
        }
    }

    // The handle under the mouse, while editing this mesh's bounds.
    private static bool HitHandle(MeshDocument? doc, Vector2 mouse, out int box, out int handle)
    {
        box = handle = -1;
        if (doc == null || doc != _drawn || !IsEditing(doc) || doc.Entity is not { } entity) return false;
        var reach = HandleSize * Gizmos.ZoomRefScale;
        var best = float.MaxValue;
        for (var b = 0; b < entity.Boxes.Count; b++)
            for (var h = 0; h < HandleCount; h++)
            {
                if (!Project(HandlePoint(entity.Boxes[b], h), out var at)) continue;
                var d = Vector2.Distance(at, mouse);
                if (d <= reach && d < best) (best, box, handle) = (d, b, h);
            }
        return box >= 0;
    }

    // After the view's input (which sets its own cursor): over a handle, or dragging one, the
    // cursor says what a drag does: Move for the centre, Scale along the face's axis on screen.
    public static void UpdateCursor(MeshDocument? doc, Vector2 mouse, bool overScene)
    {
        int box, handle;
        if (_dragDocument != null) (box, handle) = (_dragBox, _dragHandle);
        else if (!overScene || !HitHandle(doc, mouse, out box, out handle))
        {
            _hoverBox = _hoverHandle = -1;
            return;
        }
        else (_hoverBox, _hoverHandle) = (box, handle);
        if ((_dragDocument ?? doc)?.Entity is not { } entity || box >= entity.Boxes.Count) return;
        if (handle == 0)
        {
            EditorCursor.SetMove();
            return;
        }
        var b = entity.Boxes[box];
        var p = HandlePoint(b, handle);
        if (Project(p, out var a) && Project(p + Unit((handle - 1) / 2), out var e) && (e - a).LengthSquared() > 1e-12f)
            EditorCursor.SetScale(MathF.Atan2(e.Y - a.Y, e.X - a.X));
        else
            EditorCursor.SetMove();
    }

    // PreUpdate, on a left press over the scene, while editing: starts dragging the handle under
    // the mouse (true: the press is taken: no selection, no orbit).
    public static bool TryBeginDrag(MeshDocument? doc, Vector2 mouse)
    {
        if (!HitHandle(doc, mouse, out var bestBox, out var bestHandle) || doc!.Entity is not { } entity) return false;
        _dragDocument = doc;
        _dragBox = bestBox;
        _dragHandle = bestHandle;
        _dragStart = mouse;
        _startMin = entity.Boxes[bestBox].Min;
        _startMax = entity.Boxes[bestBox].Max;
        _dragMoved = false;
        return true;
    }

    // While the button is held: the box follows the mouse. Released: done.
    public static void UpdateDrag(Vector2 mouse, bool held)
    {
        var doc = _dragDocument;
        if (doc?.Entity is not { } entity || _dragBox >= entity.Boxes.Count)
        {
            EndDrag();
            return;
        }
        var box = entity.Boxes[_dragBox];
        var center = (_startMin + _startMax) * 0.5f;
        var delta = mouse - _dragStart;
        if (_dragHandle == 0)
        {
            var move = PlaneDelta(center, delta);
            var min = Round(_startMin + move);
            Apply(doc, box, min, min + (_startMax - _startMin));
        }
        else
        {
            var axis = (_dragHandle - 1) / 2;
            var isMax = ((_dragHandle - 1) & 1) == 1;
            var face = isMax ? Set(center, axis, Get(_startMax, axis)) : Set(center, axis, Get(_startMin, axis));
            var t = AxisDelta(face, axis, delta);
            var min = _startMin;
            var max = _startMax;
            if (isMax) max = Set(max, axis, MathF.Max(Get(min, axis) + Snap, MathF.Round((Get(max, axis) + t) / Snap) * Snap));
            else min = Set(min, axis, MathF.Min(Get(max, axis) - Snap, MathF.Round((Get(min, axis) + t) / Snap) * Snap));
            Apply(doc, box, min, max);
        }
        if (!held) EndDrag();
    }

    // The drag's undo step is recorded at its first change: a click on a handle that moves
    // nothing is no edit and leaves the mesh unmodified.
    private static void Apply(MeshDocument doc, EntityMeta.Box box, Vector3 min, Vector3 max)
    {
        // Snapping can round a value it didn't move by a float's last bit: that is no change.
        if (Vector3.DistanceSquared(min, box.Min) < 1e-10f && Vector3.DistanceSquared(max, box.Max) < 1e-10f) return;
        if (!_dragMoved) Undo.Record(doc);
        _dragMoved = true;
        box.Min = min;
        box.Max = max;
        doc.IncrementVersion();
    }

    // A drag stopped where it is (what it moved stays; the mesh editor entering pose view).
    public static void StopDrag()
    {
        if (_dragDocument != null) EndDrag();
    }

    private static void EndDrag()
    {
        _dragDocument = null;
        _dragBox = _dragHandle = -1;
    }

    // ---------------------------------------------------------------- the view's math

    private static bool Project(in Vector3 p, out Vector2 at)
    {
        var v = Vector4.Transform(new Vector4(p, 1f), _toWorkspace);
        if (v.W <= 1e-6f)
        {
            at = default;
            return false;
        }
        at = new Vector2(v.X / v.W, v.Y / v.W);
        return true;
    }

    // How far along `axis` (meters) a mouse move goes from point p: the move projected on the
    // axis's direction on screen.
    private static float AxisDelta(in Vector3 p, int axis, Vector2 delta)
    {
        if (!Project(p, out var a) || !Project(p + Unit(axis), out var b)) return 0f;
        var dir = b - a;
        var length = dir.LengthSquared();
        return length < 1e-10f ? 0f : Vector2.Dot(delta, dir) / length;
    }

    // A move in the two axes that face the view most.
    private static Vector3 PlaneDelta(in Vector3 p, Vector2 delta)
    {
        if (!Project(p, out var origin)) return Vector3.Zero;
        Span<Vector2> dirs = stackalloc Vector2[3];
        for (var axis = 0; axis < 3; axis++)
            dirs[axis] = Project(p + Unit(axis), out var b) ? b - origin : Vector2.Zero;
        // Drop the axis that is shortest on screen (the one pointing at the camera).
        var drop = 0;
        for (var axis = 1; axis < 3; axis++)
            if (dirs[axis].LengthSquared() < dirs[drop].LengthSquared()) drop = axis;
        int i = (drop + 1) % 3, j = (drop + 2) % 3;
        var det = dirs[i].X * dirs[j].Y - dirs[i].Y * dirs[j].X;
        if (MathF.Abs(det) < 1e-10f) return Vector3.Zero;
        var ti = (delta.X * dirs[j].Y - delta.Y * dirs[j].X) / det;
        var tj = (dirs[i].X * delta.Y - dirs[i].Y * delta.X) / det;
        return Unit(i) * ti + Unit(j) * tj;
    }

    private static Vector3 Unit(int axis) => axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
    private static float Get(in Vector3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
    private static Vector3 Set(Vector3 v, int axis, float value)
    {
        if (axis == 0) v.X = value;
        else if (axis == 1) v.Y = value;
        else v.Z = value;
        return v;
    }

    private static Vector3 Corner(EntityMeta.Box box, int c) => new(
        (c & 1) != 0 ? box.Max.X : box.Min.X,
        (c & 2) != 0 ? box.Max.Y : box.Min.Y,
        (c & 4) != 0 ? box.Max.Z : box.Min.Z);

    private static Vector3 HandlePoint(EntityMeta.Box box, int h)
    {
        var center = (box.Min + box.Max) * 0.5f;
        if (h == 0) return center;
        var axis = (h - 1) / 2;
        return Set(center, axis, ((h - 1) & 1) == 1 ? Get(box.Max, axis) : Get(box.Min, axis));
    }

    // ---------------------------------------------------------------- script verb

    public static void RegisterVerb() => EditorAutomation.RegisterVerb("entity", RunVerb);

    private static string? RunVerb(string[] args)
    {
        var doc = _drawn;
        if (doc?.Entity is not { } entity) return "entity: no entity mesh is open in the mesh editor";
        if (args.Length >= 2 && args[1] == "edit")
        {
            if (args.Length >= 3) SetEditing(doc, args[2] != "0" && args[2] != "off");
            Log.Info($"entity edit {(IsEditing(doc) ? "on" : "off")}");
            return null;
        }
        if (args.Length >= 2 && (args[1] == "handles" || args[1] == "drag") && !IsEditing(doc))
            return "entity: Edit bounds is off (entity edit 1)";
        if (args.Length >= 2 && args[1] == "handles")
        {
            for (var b = 0; b < entity.Boxes.Count; b++)
                for (var h = 0; h < HandleCount; h++)
                    if (Project(HandlePoint(entity.Boxes[b], h), out var at))
                    {
                        var screen = Workspace.Camera.WorldToScreen(at);
                        Log.Info($"entity box {b} {HandleNames[h]} at {screen.X:0} {screen.Y:0}");
                    }
            return null;
        }
        if (args.Length >= 6 && args[1] == "drag")
        {
            if (!int.TryParse(args[2], out var b) || b < 0 || b >= entity.Boxes.Count) return $"entity drag: no box {args[2]}";
            var h = Array.IndexOf(HandleNames, args[3]);
            if (h < 0) return $"entity drag: handle is one of {string.Join(", ", HandleNames)}";
            if (!Project(HandlePoint(entity.Boxes[b], h), out var at)) return "entity drag: the handle is behind the view";
            var from = Workspace.Camera.WorldToScreen(at);
            var dx = float.Parse(args[4], CultureInfo.InvariantCulture);
            var dy = float.Parse(args[5], CultureInfo.InvariantCulture);
            var frames = args.Length >= 7 ? args[6] : "10";
            // Queued as the script's own mouse steps after this one.
            EditorAutomation.Insert(
                $"move {from.X:0} {from.Y:0}",
                "frames 2",
                $"drag {from.X:0} {from.Y:0} {from.X + dx:0} {from.Y + dy:0} {frames}");
            return null;
        }
        if (args.Length >= 2 && args[1] == "print")
        {
            foreach (var box in entity.Boxes) Log.Info($"entity {box.Key} = {box.Value}");
            return null;
        }
        return "entity edit [0|1] | entity handles | entity drag <box> <handle> <dx> <dy> [frames] | entity print";
    }
}
