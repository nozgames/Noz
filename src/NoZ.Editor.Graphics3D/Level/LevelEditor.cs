//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The native level editor (`.level`, LevelDocument): Blender's object mode in the shared
//  3D view (View3D), with an outliner and an inspector (the 2D scene editor's and Unity's
//  hierarchy). Objects are what the text places: kit pieces (`mesh`), entities, clip boxes,
//  markers, lights, in groups.
//
//    drawing     each piece instance's own render mesh through its matrix (LevelEditScene: the
//                piece converted once) in the view's shading; Material Preview lit by the
//                level's environment with the Scene World toggle (View3DWorld). Pieces still
//                converting show their bounds (a 1 m box). Clip boxes are wire boxes in the
//                noz_kit add-on's Collision View colours (solid orange, clip blue, playerclip
//                green, monsterclip magenta, slideclip yellow), markers wire boxes (cube) or axes, lights dots
//                with their radius ring when selected, entity boxes collider green. Selected
//                placed meshes and entities have Blender's orange outline, the active one's
//                lighter (LevelEditor.Outline.cs); what has no mesh drawn is drawn in orange.
//    selecting   LevelEditor.Select.cs: click, Shift+click, box (Shift adds, Ctrl
//                subtracts), A / Alt+A / Ctrl+I, H / Shift+H / Alt+H (hiding isn't saved or
//                undone); picking is a GPU pass of object ids (select_mesh3d: one id per draw),
//                X-ray picks by origins. Objects of a locked group can't be picked in the view.
//    editing     G / R / S on the selected objects (LevelEditor.Transform.cs: Median Point,
//                snapping by default to a 0.5 m grid anchored on the active object and 90
//                degrees, Ctrl frees, the toolbar magnet toggles), Shift+A add, Shift+D
//                duplicate and move, Ctrl+C / Ctrl+V copy and paste (LevelEditor.Edit.cs),
//                X / Delete, Ctrl+G group, F2 rename; the outliner and the inspector
//                (LevelEditor.Outliner.cs, .Inspector.cs). Every edit is one undo step;
//                Ctrl+S writes the text, the background import rewrites artifacts/assets/level/<name>
//                and a running game reloads it.
//    nested      Tab on the active placed mesh or entity opens its .mesh nested at its placement,
//                Tab there comes back with it still active (LevelEditor.Nested.cs, LevelTab.cs).
//    light       LIGHT BAKE in the inspector (LevelEditor.Bake.cs).
//    script      `level` (LevelEditor.Verb.cs).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class LevelEditor : View3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Snap { get; }
    }

    public static readonly Color SelectedColor = Color.FromRgb(0xF28C1A);
    public static readonly Color ActiveColor = Color.FromRgb(0xFFC872);
    public static readonly Color PlaceholderColor = new(0.62f, 0.62f, 0.66f, 0.9f);
    public static readonly Color EntityBoxColor = Color.FromRgb(0x4CD964);
    public static readonly Color MarkerColor = LevelMarkerKinds.DefaultColor;
    public static readonly Color MarkerProblemColor = Color.FromRgb(0xFF4D4D);    // a described marker that is none of its kinds
    public const float SnapMove = 0.5f;
    public const float SnapRotate = 90f;
    public const float SnapScale = 0.1f;

    private readonly LevelDocument _document;
    private readonly LevelEditScene _scene = new();
    private LevelEffectPreview? _effects;
    private readonly View3DWorld _world = new() { Name = "Level" };
    private int _worldRevision = -1;
    private bool _framed;
    private bool _drawn;
    private static bool _snapOn = true;

    // The objects (Level.All, groups too) and what follows from them, for one Level and revision.
    private readonly List<LevelObject> _objects = [];
    private readonly Dictionary<string, LevelObject> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<LevelObject, int> _indexOf = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LevelObject> _lockedObjects = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<LevelObject> _selectedLeaves = new(ReferenceEqualityComparer.Instance);
    private LevelFile? _tableLevel;
    private int _tableRevision = -1;
    private int _tableVersion = -1;

    // Hidden objects (H), by name: editor state, never saved or undone.
    private readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    // Bumped by every change the overlays show (selection, hiding, a transform's preview).
    private int _version;

    public override bool HasInspector => true;
    public override bool HasOutliner => true;

    public LevelEditor(LevelDocument document) : base(document, new View3DOptions
    {
        FrameLabel = "Frame Level",
        ShadingKind = "level",
        DefaultShading = View3DShading.Material,
        // Tab out and back in lands where the view was (View3D.Memory.cs).
        RememberView = true,
    })
    {
        _document = document;
        // The file as it is now (changed outside the editor since the project loaded), unless
        // edits here aren't saved yet.
        if (!document.IsModified) document.ReadLevel();
        View.TransformTarget = this;
        View.World = _world;
        // Tab opens the active placed mesh or entity in context, else leaves (LevelEditor.Nested.cs).
        Commands = [.. View.Commands().Select(c => c.Name == "Exit Edit Mode" ? new Command(c.Name, TabKey, c.Shortcuts, c.Icon) : c), .. SelectCommands(), .. EditCommands(), new Command("Open in Context", OpenActiveInContext)];
        View.ToolbarRight = [View.SceneWorldToolbarItem, SnapItem(), View.GridToolbarItem];
        View.FrameSelection = SelectionBounds;
        View.Describe = Describe;
        RegisterVerb();
        RegisterAnnotateState();
        Project.OnExported += OnExported;
        LevelBakeJob.Check(document.Path);
    }

    private void ResetEffectPreview()
    {
        _effects?.Dispose();
        _effects = null;
    }

    // Its export: the file changed (a save here, or outside the editor). Not modified here and
    // different on disk: read again.
    private void OnExported(Document document)
    {
        if (_effects?.Uses(document.Name) == true) ResetEffectPreview();
        if (document != _document) return;
        LevelBakeJob.Check(_document.Path);
        if (_document.IsModified || View.IsTransforming) return;
        try
        {
            var disk = LevelDocument.Read(_document.Path).Write();
            if (disk == Level.Write()) return;
        }
        catch (Exception e) when (e is KdlException or IOException) { return; }
        _document.ReadLevel();
        _version++;
        Log.Info($"{_document.Name}: changed on disk, read again");
    }

    private View3DToolbarItem SnapItem() => new(WidgetIds.Snap, EditorAssets.Sprites.IconConstraint, "Snap")
    {
        OnPress = ToggleSnap,
        IsSelected = () => _snapOn,
        Tooltip = "Snap (Shift+Tab): moves on a 0.5 m grid anchored on the active object, turns by 90 degrees; Ctrl held does the other",
    };

    private void ToggleSnap() => _snapOn = !_snapOn;

    public override void PreUpdate()
    {
        _scene.Update();
        Table();
        if (View.IsTransforming || View.IsModal)
        {
            View.UpdateInput();
            return;
        }
        UpdateSelectInput();
        View.UpdateInput();
        // The selection pass is a render texture pass of its own: here, outside the scene's pass.
        if (_drawn)
        {
            BuildOverlays();
            UpdatePicking();
        }
    }

    public override void Update()
    {
        if (!_framed) FitView();
        Table();
        UpdateWorld();
        UpdateCamera();         // LevelEditor.Camera.cs
        BuildOverlays();
        PrepareOutline();       // LevelEditor.Outline.cs: the mask, before the view draws

        View.Begin();
        DrawObjects();
        View.DrawGrid();
        DrawOverlays();
        DrawSelectionOutline();
        View.DrawTransform();
        DrawBox();
        _drawn = true;
    }

    public override void UpdateUI()
    {
        base.UpdateUI();
        AddBrowserUI();
    }

    public override void OnUndoRedo()
    {
        base.OnUndoRedo();
        CancelPicks();
        if (View.IsTransforming) View.Transform.Cancel();
        _version++;
    }

    public override void Dispose()
    {
        if (_verbEditor == this) _verbEditor = null;
        Project.OnExported -= OnExported;
        View.Transform.Cancel();
        View.TransformTarget = null;
        View.World = null;
        AssetBrowser.Close();
        DisposeOverlays();
        ResetEffectPreview();
        _scene.Dispose();
        base.Dispose();
    }

    // ---- the object table ----

    private LevelFile Level => _document.Level;

    // Rebuilds the object lists when the level, its revision or the selection changed.
    private void Table()
    {
        if (ReferenceEquals(_tableLevel, Level) && _tableRevision == _document.Revision && _tableVersion == _version) return;
        _tableLevel = Level;
        _tableRevision = _document.Revision;
        _tableVersion = _version;
        _objects.Clear();
        _byName.Clear();
        _indexOf.Clear();
        _lockedObjects.Clear();
        _selectedLeaves.Clear();
        void Walk(List<LevelObject> list, bool locked, bool selected)
        {
            foreach (var obj in list)
            {
                _indexOf[obj] = _objects.Count;
                _objects.Add(obj);
                _byName.TryAdd(obj.Name, obj);
                var isLocked = locked || obj.IsGroup && obj.Locked;
                var isSelected = selected || _document.Selected.Contains(obj.Name);
                if (isLocked) _lockedObjects.Add(obj);
                if (obj.Children != null) Walk(obj.Children, isLocked, isSelected);
                else if (isSelected) _selectedLeaves.Add(obj);
            }
        }
        Walk(Level.Objects, false, false);
    }

    private LevelObject? Find(string? name) => name != null && _byName.TryGetValue(name, out var obj) ? obj : null;

    private bool IsHidden(LevelObject obj)
    {
        if (_hidden.Count == 0) return false;
        if (_hidden.Contains(obj.Name)) return true;
        for (var parent = LevelEdit.ParentOf(Level, obj); parent != null; parent = LevelEdit.ParentOf(Level, parent))
            if (_hidden.Contains(parent.Name)) return true;
        return false;
    }

    private bool IsLocked(LevelObject obj) => _lockedObjects.Contains(obj);
    private bool IsSelected(LevelObject obj) => _selectedLeaves.Contains(obj) || _document.Selected.Contains(obj.Name);
    private bool IsActive(LevelObject obj) => _document.Active == obj.Name;

    // The selection's roots (no object a selected group already holds), in file order.
    private List<LevelObject> SelectedRoots() => LevelEdit.Roots(Level, _document.Selected);

    // ---- drawing ----

    private void UpdateWorld()
    {
        if (_worldRevision == _document.Revision) return;
        _worldRevision = _document.Revision;
        _world.Environment = LevelAssembly.Environment(Level);
        _world.Revision++;
    }

    private void DrawObjects()
    {
        var shading = View.Shading;
        using var state = Graphics.PushState();
        if (shading == View3DShading.Material) View.BindWorld();
        foreach (var obj in _objects)
        {
            if (obj.IsGroup || IsHidden(obj) || obj.Name == _omitObject) continue;
            var piece = obj.Kind == LevelObjectKind.Mesh ? _scene.Piece(obj) : null;
            var mesh = piece != null ? piece.Mesh : MeshOf(obj);
            if (mesh == null && piece is not { Effects.Count: > 0 }) continue;
            var matrix = obj.Matrix;
            if (shading == View3DShading.Material && piece is { Effects.Count: > 0 })
                (_effects ??= new LevelEffectPreview()).Place(obj, piece, View.Placed(matrix));
            if (mesh == null) continue;
            switch (shading)
            {
                case View3DShading.Wireframe:
                    View.DrawWireSurface(mesh.RenderMesh, mesh.Indices.Length, 0, matrix);
                    break;
                case View3DShading.Solid:
                    View.DrawSolid(mesh.RenderMesh, mesh.Indices.Length, 0, matrix);
                    break;
                default:
                    View.DrawMaterialInWorld(mesh, matrix, _world.Environment.Grid);
                    break;
            }
        }
        _effects?.EndFrame(View);
        if (shading == View3DShading.Wireframe && _omitObject == null)
            View.DrawWire(this, HashCode.Combine(_document.Revision, _scene.Revision, _version), BuildWire);
    }

    // The drawn mesh of a placed piece or an entity (null: none, or not loaded yet).
    private Mesh? MeshOf(LevelObject obj) => obj.Kind switch
    {
        LevelObjectKind.Mesh => _scene.Piece(obj) is { Ready: true } piece ? piece.Mesh : null,
        LevelObjectKind.Entity => _scene.Entity(obj.Asset).Mesh,
        _ => null,
    };

    private readonly Dictionary<object, LineSegment3D[]> _localEdges = new(ReferenceEqualityComparer.Instance);

    private LineSegment3D[] BuildWire()
    {
        var segments = new List<LineSegment3D>();
        foreach (var obj in _objects)
        {
            if (obj.IsGroup || IsHidden(obj)) continue;
            object? key = obj.Kind switch
            {
                LevelObjectKind.Mesh => _scene.Piece(obj) is { Ready: true } p ? p : null,
                LevelObjectKind.Entity => _scene.Entity(obj.Asset) is { Mesh: not null } e ? e : null,
                _ => null,
            };
            if (key == null) continue;
            if (!_localEdges.TryGetValue(key, out var edges))
            {
                var (positions, indices) = key is LevelPieceModel piece ? (piece.Positions, piece.Indices) : (((LevelEntityModel)key).Positions, ((LevelEntityModel)key).Indices);
                _localEdges[key] = edges = View3D.TriangleEdges(positions, indices, View3D.WireColor);
            }
            var matrix = obj.Matrix;
            foreach (var edge in edges)
                segments.Add(new LineSegment3D(Vector3.Transform(edge.A, matrix), Vector3.Transform(edge.B, matrix), edge.Color));
        }
        return [.. segments];
    }

    // ---- bounds ----

    // An object's box in its own space (before its matrix).
    private (Vector3 Min, Vector3 Max) LocalBounds(LevelObject obj)
    {
        switch (obj.Kind)
        {
            case LevelObjectKind.Mesh:
                var piece = _scene.Piece(obj);
                return (piece.Min, piece.Max);
            case LevelObjectKind.Entity:
                var entity = _scene.Entity(obj.Asset);
                return (entity.Min, entity.Max);
            case LevelObjectKind.Clip:
                return (-obj.Size * 0.5f, obj.Size * 0.5f);
            case LevelObjectKind.Marker:
                return LevelMarkerKinds.Project.KindOf(obj) is { } kind && LevelMarkerShapes.Draws(kind.Shape) ? LevelMarkerShapes.Bounds(kind) : (-obj.Size, obj.Size);
            case LevelObjectKind.Light:
                return (new Vector3(-0.15f), new Vector3(0.15f));
        }
        return (Vector3.Zero, Vector3.Zero);
    }

    // The matrix an object's local bounds are placed by (a clip's and a marker's size isn't a
    // scale: their bounds are already sized).
    private static Matrix4x4 BoundsMatrix(LevelObject obj) => obj.Kind switch
    {
        LevelObjectKind.Mesh or LevelObjectKind.Entity => obj.Matrix,
        LevelObjectKind.Light => Matrix4x4.CreateTranslation(obj.Position),
        _ => LevelFile.Compose(obj.Position, obj.Yaw, obj.Rotation, Vector3.One),
    };

    private (Vector3 Min, Vector3 Max) WorldBounds(LevelObject obj)
    {
        var (min, max) = LocalBounds(obj);
        return LevelEdit.Bounds(min, max, BoundsMatrix(obj));
    }

    private (Vector3 Min, Vector3 Max)? SelectionBounds()
    {
        var leaves = LevelEdit.Leaves(SelectedRoots());
        if (leaves.Count == 0) return null;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var leaf in leaves)
        {
            var (a, b) = WorldBounds(leaf);
            min = Vector3.Min(min, a);
            max = Vector3.Max(max, b);
        }
        return (min, max);
    }

    private void FitView()
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var obj in Level.All)
        {
            if (obj.IsGroup) continue;
            min = Vector3.Min(min, obj.Position);
            max = Vector3.Max(max, obj.Position);
        }
        if (min.X <= max.X)
        {
            View.SetFrame(min - Vector3.One, max + Vector3.One);
            View.GridCenter = new Vector3((min.X + max.X) * 0.5f, 0f, (min.Z + max.Z) * 0.5f);
        }
        View.FitOrbit();
        _framed = true;
    }

    private string Describe()
    {
        var leaves = _objects.Count(o => !o.IsGroup);
        return $"level: {leaves} objects ({_objects.Count - leaves} groups), pieces {_scene.LoadedPieceCount}/{_scene.PieceCount} loaded" +
            $"{(_scene.IsLoading ? " (converting)" : "")}, selected {_document.Selected.Count} (active {_document.Active ?? "none"}), " +
            $"hidden {_hidden.Count}, snap {(_snapOn ? "on" : "off")}, overlay lines {_overlayLineCount}, pick lines {_pickLineOwners.Length}, pick points {_pickPointOwners.Length}";
    }
}
