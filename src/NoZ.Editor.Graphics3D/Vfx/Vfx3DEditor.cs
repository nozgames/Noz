//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `.vfx3d` editor, after Unity's Particle System inspector:
//
//    the stack (outliner)   each emitter a row, under it Main and the modules it uses in Unity's
//                           order, sub-emitters under their parent with their trigger; right-click
//                           for Add Module / Rename / Duplicate / Remove; Delete and F2;
//                           emitters open folded, an eye hides one in the preview.
//    the inspector          the chosen row's settings, a field for each by its kind; a setting at
//                           Unity's default is dim and has no line in the file.
//    the view               the mesh editor's view (the shared View3D: the whole middle, its
//                           background, grid, camera, controls, toolbar and shading) with the
//                           effect at its stand's origin, playing from the text in memory (every
//                           edit, no import); play / pause / restart / loop / speed and the text
//                           pane on its floating toolbar; the stand menu (floor, wall, muzzle),
//                           the Scene World toggle and the view's grid toggle in the view's header
//                           (View.ToolbarRight). The shading is the stand's props': Material
//                           Preview lit by the view's world (Studio, or with Scene World on the
//                           preview level's environment: its sky, sun, fog and grade, as the game
//                           draws), Solid grey, Wireframe their edges (none On the Floor: the
//                           grid is the floor); the particles always draw as they are, under the
//                           active world (fogged and graded under a scene world). G / R / S
//                           over the view move, turn and scale the chosen emitter (the shared
//                           modal transform; Vfx3DEditor.Transform.cs), Shift+R restarts.
//
//  The text is the only state: every edit rewrites the lines it is about (Vfx3DTextEdit) and the
//  document re-reads it. Edits made from a menu or a key are queued and applied in Update.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed partial class Vfx3DEditor : View3DEditor
{
    private static partial class WidgetIds
    {
        public static partial WidgetId Play { get; }
        public static partial WidgetId Restart { get; }
        public static partial WidgetId Repeat { get; }
        public static partial WidgetId Speed { get; }
        public static partial WidgetId Stand { get; }
        public static partial WidgetId PreviewArea { get; }
        public static partial WidgetId PreviewColumn { get; }
        public static partial WidgetId Toolbar { get; }
    }

    private static readonly float[] Speeds = [0.1f, 0.25f, 0.5f, 1f, 2f];

    private readonly VfxWorld3D _world = new(maxParticles: 32768, maxRuns: 512, maxInstances: 8, maxTrails: 2048, seed: 123);
    private readonly Dictionary<string, Texture?> _textures = [];
    private readonly Dictionary<string, Mesh?> _meshes = [];
    private readonly Queue<Action> _pending = new();
    private Vfx3D? _effect;
    private VfxHandle3D _handle;
    private Shader? _shader;
    private readonly Vfx3DPreviewScene _scene = new();
    private Vfx3DStand _stand;
    private bool _assetsDirty = true, _playing = true, _repeat = true;
    private float _idle, _age;
    private int _speed = 3;
    private int _revision = -1;
    private float _fitRadius = -1f;
    private Vfx3DStand _fitStand;

    // The particles over the scene (the stand's props) and the grid, under the stand's
    // Wireframe edges (drawn after them on the same layer).
    private const ushort ParticleLayer = View3D.WireLayer;

    public new Vfx3DDocument Document => (Vfx3DDocument)base.Document;
    public override bool HasInspector => true;
    public override bool HasOutliner => true;
    // The game's scene is 8-bit: additive particles clip as they do there, not in the editor's
    // float target (where alpha piles up past 1 and the composite brightens them).
    public override TextureFormat? SceneFormat => TextureFormat.BGRA8;
    public override bool RunInBackground => _playing;
    public override PowerMode PowerMode => _playing ? PowerMode.Performance : PowerMode.Balanced;

    public const string ShadingKind = "vfx";

    public unsafe Vfx3DEditor(Vfx3DDocument document) : base(document, new View3DOptions
    {
        LeftOrbits = true, FrameLabel = "Frame Effect", CrosshairCursor = false,
        // Its own shading (and Scene World) choice, Material Preview until one is made: the
        // particles' colours over the dark background, the props in the preview material.
        ShadingKind = ShadingKind, DefaultShading = View3DShading.Material,
    })
    {
        View.FrameWorkspace = Fit;
        // With the text pane open the view fills the preview's half beside it.
        View.ViewArea = PreviewArea;
        View.ToolbarRight = ViewToolbarItems();
        // G / R / S move, turn and scale the chosen emitter (Vfx3DEditor.Transform.cs); set
        // before View.Commands, which adds them.
        View.TransformTarget = this;
        _world.CollisionRaycast = Vfx3DPreviewScene.Raycast;      // type world: the grid's plane and the wall
        document.InHand = () => View.IsTransforming || View.IsModal || _dragging || UI.HasHot();
        Project.OnExported += OnExported;
        Commands =
        [
            new Command("Play / Pause", () => _playing = !_playing, [InputCode.KeySpace]),
            // Shift+R: R is Rotate (Blender's keys, View3D.Transform.cs).
            new Command("Restart", Restart, [new KeyBinding(InputCode.KeyR, shift: true)]),
            new Command("Delete", DeleteChosen, [InputCode.KeyDelete]),
            new Command("Rename Emitter", BeginRenameChosen, [InputCode.KeyF2]),
            new Command("Duplicate Emitter", DuplicateChosen, [new KeyBinding(InputCode.KeyD, ctrl: true)]),
            new Command("Show Text", ToggleText, [new KeyBinding(InputCode.KeyT, ctrl: true)]),
            new Command("Toggle Scene World", View.ToggleSceneWorld),
            .. View.Commands(new KeyBinding(InputCode.KeyF)),
        ];
        // Every emitter opens folded: the first emitter's own row is chosen (its placement in the
        // inspector, G / R / S on it), nothing inside a folded one.
        var first = Document.Parsed.Emitters.FirstOrDefault();
        if (first != null) Choose(first.Name, null);
    }

    // ---- edits ----

    // A change of the text from a menu or a key, applied at the start of the next Update (outside
    // any UI being drawn), one undo step.
    private void Queue(Func<string, string> change) => _pending.Enqueue(() => Document.Edit(change(Document.Text)));

    private void ApplyPending()
    {
        while (_pending.Count > 0) _pending.Dequeue()();
    }

    // ---- preview ----

    public override void PreUpdate() => View.UpdateInput();

    public override void Update()
    {
        ApplyPending();
        Document.TakeWaitingReload();
        if (_frameIn > 0 && --_frameIn == 0) View.Frame();
        if (_assetsDirty)
        {
            ReleaseAssets();
            _assetsDirty = false;
            if (File.Exists(System.IO.Path.Combine(Project.OutputPath, "shader", "vfx3d")))
                _shader = Asset.Load(AssetType.Shader, "vfx3d", useRegistry: false, libraryPath: Project.OutputPath) as Shader;
            _revision = -1;
        }
        if (_revision != Document.PreviewRevision)
        {
            FixChoice();        // an emitter another program took away
            Rebuild();
        }
        // Nested in a mesh's context: no stand, the effect where the mesh has it (its own space
        // there; the particles in the world, the floor the grid's).
        var inContext = Workspace.IsInContext(this);
        if (inContext != _playedInContext) Restart();
        if (inContext && _effect != null) _world.SetTransform(_handle, Workspace.NestedFrame(this));
        Vfx3DPreviewScene.SetCollisionWorld(inContext ? Vfx3DStand.Floor : _stand, Document.Source.PreviewRadius);
        if (_playing)
        {
            var dt = Time.DeltaTime * Speeds[_speed];
            _world.Update(dt);
            _age += dt;
            if (_repeat && _effect != null && !_world.IsPlaying(_handle))
            {
                // A beat of nothing between plays of a one-shot, so its end reads.
                _idle += dt;
                if (_idle > 0.5f) Restart();
            }
        }

        // The view orbits the effect's origin at its preview radius (fitted again when either
        // changes), as the mesh editor orbits a mesh; the mesh editor's grid on the floor (y 0),
        // wide enough for the effect; the scene world (the preview level's environment) offered
        // to Material Preview's Scene World toggle.
        var radius = Document.Source.PreviewRadius;
        View.World = _scene.World;
        View.SetFrame(StandOrigin(radius), radius);
        if (MathF.Abs(_fitRadius - radius) > 1e-4f || _fitStand != _stand)
        {
            _fitRadius = radius;
            _fitStand = _stand;
            View.FitOrbit();
        }
        var grid = View3DGridStyle.Default with { Extent = MathF.Max(View3DGridStyle.Default.Extent, MathF.Ceiling(radius * 2.25f) * 2f) };
        if (View.Options.Grid != grid) View.Options = View.Options with { Grid = grid };
        View.Begin();
        var camera = View.Camera;

        // The stand's props in the view's shading, the grid over the scene, then the particles.
        if (!View.InContext) _scene.Draw(View, _stand, radius);
        View.DrawGrid();
        if (_shader != null)
        {
            using var state = Graphics.PushState();
            // Lit, fogged and graded by the view's world (none under Studio: as they are). The
            // projection the view shows (orthographic in the numpad views: rays along forward,
            // the screen one height at every depth), then the one the scene's depth was drawn
            // with (composed into the workspace), which soft particles invert.
            View.BindWorld();
            var projection = View.Orbit.Perspective ? camera.ProjectionMatrix
                : MeshWorkspaceProjection.OrthographicProjection(camera, View.Orbit.OrthographicHeight);
            var view = VfxView3D.From(camera.ViewMatrix, projection);
            view.ViewProjection = View.WorldViewProjection;
            Graphics.SetLayer(ParticleLayer);
            _world.Draw(view, _shader, order: 0);
            Graphics.SetCamera(Workspace.Camera);
        }
        // Wireframe: the stand's edges, see-through over the particles (On the Floor there are
        // none: the grid is the floor).
        var (occluders, occluderIndices) = View.InContext ? (null, null) : _scene.StandTriangles(_stand, radius);
        if (View.Shading == View3DShading.Wireframe && occluders != null && occluderIndices != null)
            View.DrawWire(occluders, 0, () => View3D.TriangleEdges(occluders, occluderIndices, View3D.WireColor));
        // A running transform's locked axis and the cursor's helper line.
        View.DrawTransform();
    }

    private void Rebuild()
    {
        _revision = Document.PreviewRevision;
        var age = _age;
        _effect?.Dispose();
        _effect = null;
        try
        {
            _effect = Document.Source.Bake().ToAsset(Document.Name);
            _effect.ResolveAssets(ResolveTexture, ResolveMesh);
        }
        catch (Exception e)
        {
            Log.Error($"{Document.Path}: {e.Message}");
            _effect = null;
        }
        Restart();

        // An edit shows at once: the effect is played again up to where it was (a looping one
        // keeps going), at most a few seconds of it.
        if (_effect != null && age > 0f)
        {
            const float Step = 1f / 60f;
            for (var t = 0f; t < MathF.Min(age, 4f) && _world.IsPlaying(_handle); t += Step) _world.Update(Step);
            _age = MathF.Min(age, 4f);
        }
    }

    private const float MaxSeek = 10f;

    // The strength the preview plays with; the view's, not the file's.
    private float _strength = 1f;

    // Played again with it, up to where it was: paused it shows the same moment.
    private void SetStrength(float strength)
    {
        if (strength == _strength) return;
        _strength = strength;
        if (_playing) Restart();
        else Seek(_age);
    }

    // The preview paused at a time of its play: played again from the start up to there.
    private void Seek(float time, uint? seed = null, float travel = 0f, float seconds = 1f)
    {
        const float Step = 1f / 60f;
        _playing = false;
        Restart(seed, -0.5f * travel);
        time = Math.Clamp(time, 0f, MaxSeek);
        var origin = StandOrigin(Document.Source.PreviewRadius);
        for (var t = 0f; t < time && _effect != null; t += Step)
        {
            var dt = MathF.Min(Step, time - t);
            if (travel != 0f)
            {
                var x = travel * (MathF.Min(1f, (t + dt) / seconds) - 0.5f);
                _world.SetTransform(_handle, origin + Vector3.UnitX * x, StandRotation());
            }
            _world.Update(dt);
        }
        _age = time;
    }

    private void Restart() => Restart(null, 0f);

    private void Restart(uint? seed, float offset)
    {
        if (seed is { } value) _world.Reset(value);
        else
        {
            _world.Clear();
            _world.ResetStats();
        }
        _idle = 0f;
        _age = 0f;
        var radius = Document.Source.PreviewRadius;
        _playedInContext = Workspace.IsInContext(this);
        _handle = _effect == null ? default
            : _playedInContext ? _world.Play(_effect, Workspace.NestedFrame(this), Vector4.One, strength: _strength)
            : _world.Play(_effect, Matrix4x4.CreateFromQuaternion(Vfx3DPreviewScene.Rotation(_stand)) * Matrix4x4.CreateTranslation(Vfx3DPreviewScene.Origin(_stand, radius) + Vector3.UnitX * offset), Vector4.One, strength: _strength);
        ApplyHiddenEmitters();
    }

    private bool _playedInContext;

    // The effect's origin and turn in the view's own space: the stand's, or nested in context
    // none (the context frame places it).
    private Vector3 StandOrigin(float radius) => Workspace.IsInContext(this) ? Vector3.Zero : Vfx3DPreviewScene.Origin(_stand, radius);
    private Quaternion StandRotation() => Workspace.IsInContext(this) ? Quaternion.Identity : Vfx3DPreviewScene.Rotation(_stand);

    public override void OnContextShownChanged(bool shown)
    {
        base.OnContextShownChanged(shown);
        _fitStand = (Vfx3DStand)(-1);       // fitted again on the stand when hidden
        Restart();
    }

    private Rect PreviewArea() => _showText ? UI.GetElementWorldRect(WidgetIds.PreviewArea) : default;

    // Frame (F, Home, entering): the document's rectangle fills the workspace, as the mesh
    // editor's does; with the text pane open, the part of the view beside the pane.
    private void Fit()
    {
        var bounds = View.Bounds;
        var area = UI.GetElementWorldRect(WidgetIds.PreviewArea);
        if (_showText && area.Width > 0 && area.Height > 0) Workspace.FrameRect(bounds, area);
        else Workspace.FrameRect(bounds);
    }

    // The playback toolbar floats at the bottom of the preview: play / pause, restart, loop, speed
    // and the text pane. With the text pane open it sits under the preview's half where it fits
    // there, else under the whole column (a small window), over the pane's bottom. The grid and
    // the scene menu are the view's (View.ToolbarRight, in its header strip).
    private float _toolbarWidth;
    private bool _toolbarInHalf = true;

    private void PlanToolbar()
    {
        var measured = UI.GetElementWorldRect(WidgetIds.Toolbar).Width;
        if (measured > 0f) _toolbarWidth = measured;
        const float Margin = 16f;
        var half = UI.GetElementWorldRect(WidgetIds.PreviewArea).Width;
        _toolbarInHalf = !_showText || half <= 0f || half >= _toolbarWidth + Margin;
    }

    private void PreviewToolbarUI()
    {
        using var toolbar = FloatingToolbar.Begin(WidgetIds.Toolbar);
        if (FloatingToolbar.Button(WidgetIds.Play, EditorAssets.Sprites.IconPlay, isSelected: _playing)) _playing = !_playing;
        if (FloatingToolbar.Button(WidgetIds.Restart, EditorAssets.Sprites.IconRefresh)) Restart();
        if (FloatingToolbar.Button(WidgetIds.Repeat, EditorAssets.Sprites.IconLoop, isSelected: _repeat)) _repeat = !_repeat;
        FloatingToolbar.Divider();
        var speed = Speeds[_speed];
        if (FloatingToolbar.Button(WidgetIds.Speed, speed < 1f ? $"{speed:0.##}x" : $"{speed:0}x", isSelected: _speed != 3))
            _speed = (_speed + 1) % Speeds.Length;
        FloatingToolbar.Divider();
        if (FloatingToolbar.Button(WidgetIds.TextToggle, EditorAssets.Sprites.IconEdit, isSelected: _showText)) ToggleText();
    }

    // The view's header items: the stand menu (lit while it isn't On the Floor), Material
    // Preview's Scene World toggle (View3D.World.cs) and the view's grid toggle (View.ShowGrid);
    // folded into the strip's overflow menu when it is narrow.
    private View3DToolbarItem[] ViewToolbarItems() =>
    [
        new(WidgetIds.Stand, EditorAssets.Sprites.IconLayer, "Stand")
        {
            Menu = StandMenuItems, IsSelected = () => _stand != Vfx3DStand.Floor,
            Tooltip = "Stand: on the floor, on a wall, at a muzzle",
        },
        View.SceneWorldToolbarItem,
        View.GridToolbarItem,
    ];

    private PopupMenuItem[] StandMenuItems()
    {
        PopupMenuItem Stand(string label, Vfx3DStand s) => PopupMenuItem.Item(label, () => SetStand(s), isChecked: () => _stand == s);
        return [Stand("On the Floor", Vfx3DStand.Floor), Stand("On a Wall", Vfx3DStand.Wall), Stand("At a Muzzle", Vfx3DStand.Muzzle)];
    }

    private void SetStand(Vfx3DStand stand)
    {
        if (_stand == stand) return;
        _stand = stand;
        Restart();
    }

    private Texture? ResolveTexture(string name)
    {
        if (_textures.TryGetValue(name, out var texture)) return texture;
        texture = File.Exists(System.IO.Path.Combine(Project.OutputPath, "texture", name))
            ? Asset.Load(AssetType.Texture, name, useRegistry: false, libraryPath: Project.OutputPath) as Texture : null;
        _textures[name] = texture;
        return texture;
    }

    private Mesh? ResolveMesh(string name)
    {
        if (_meshes.TryGetValue(name, out var mesh)) return mesh;
        mesh = File.Exists(System.IO.Path.Combine(Project.OutputPath, "mesh", name))
            ? Asset.Load(Mesh.Type, name, useRegistry: false, libraryPath: Project.OutputPath) as Mesh : null;
        _meshes[name] = mesh;
        return mesh;
    }

    private void OnExported(Document document)
    {
        if (document.Def.Type == AssetType.Texture || document.Def.Type == AssetType.Shader || document.Def.Type == Mesh.Type) _assetsDirty = true;
        if (document.Def.Type == Level3D.Type) _scene.EnvironmentChanged();
    }

    public override void OnUndoRedo()
    {
        // An undo can't land mid-transform (the transform takes Ctrl+Z), but a script's can.
        if (View.IsTransforming) View.Transform.Cancel();
        FixChoice();
    }

    private void ReleaseAssets()
    {
        _world.Clear();
        _shader?.Dispose();
        _shader = null;
        foreach (var texture in _textures.Values) texture?.Dispose();
        foreach (var mesh in _meshes.Values) mesh?.Dispose();
        _textures.Clear();
        _meshes.Clear();
    }

    public override void Dispose()
    {
        Project.OnExported -= OnExported;
        View.Transform.Cancel();
        View.TransformTarget = null;
        Document.InHand = null;
        Document.TakeWaitingReload();
        _world.Dispose();
        _effect?.Dispose();
        ReleaseAssets();
        _scene.Dispose();
        base.Dispose();
    }
}
