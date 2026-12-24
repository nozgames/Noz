//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the level editor draws a level's objects with: each placed piece's render triangles as
//  one GPU mesh in the piece's own space (drawn per instance through its matrix), its CPU
//  triangles (ray hits) and bounds; each entity asset's exported mesh and its .meta boxes.
//
//    pieces      a `mesh` names a piece (LevelDocument.FindPieceSource); a .mesh piece
//                loads at once (ScenePieceLibrary.TryLoadCached), anything else in the background
//                (BackgroundImport), which reports it, the instances showing their placeholder
//                bounds (a 1 m box). Render triangles are the piece's nodes without collision
//                (`noz_collision`) and shot meshes (`noz_shot`).
//    entities    the asset's library mesh (artifacts/assets/mesh/<asset>) when exported, its [entity]
//                .meta (kind, boxes, property defaults: the inspector's dimmed values).
//
//  Models are kept for the editor's life (a level opened again starts afresh), but for a .mesh
//  piece whose document is open with unsaved edits (a placement opened nested, Open in Context,
//  edited and closed; docs/NestedEditors.md): its model is made from the document's Source as
//  it is (ScenePieceLibrary.FromEdited), again when that Source changes, and from the file again
//  once the document has no unsaved edits (saved: the file is the edit). Asked each time a piece
//  is looked up, which costs a reference compare; nothing is built unless that changed.
//  Entities are the exported asset and don't show unsaved edits.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

internal sealed class LevelPieceModel
{
    public required string Asset;
    public IReadOnlyList<MeshEffect> Effects = [];
    public string? Source;
    public Mesh? Mesh;
    public Vector3[] Positions = [];
    public uint[] Indices = [];
    public Vector3 Min = new(-0.5f, 0f, -0.5f);
    public Vector3 Max = new(0.5f, 1f, 0.5f);
    public bool Loaded;
    public string? Problem;
    // A .mesh piece's document (found once) and the Source of it the model was made from (null:
    // the file).
    public MeshDocument? Document;
    public bool DocumentFound;
    public MeshFile? ShownFrom;
    public ScenePiece? Piece;       // what it was made from: every node, what isn't drawn too
    public int Builds;

    public bool Ready => Loaded && Mesh != null;
}

internal sealed class LevelEntityModel
{
    public required string Asset;
    public string? Source;
    public Mesh? Mesh;
    public EntityMeta? Meta;
    public Vector3[] Positions = [];
    public uint[] Indices = [];
    public Vector3 Min = new(-0.25f, 0f, -0.25f);
    public Vector3 Max = new(0.25f, 0.5f, 0.25f);
}

internal sealed class LevelEditScene : IDisposable
{
    private readonly Dictionary<string, LevelPieceModel> _pieces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LevelEntityModel> _entities = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
    private Task<IReadOnlyList<ScenePieceLibrary>>? _loading;
    private List<string> _loadingSources = [];
    private CancellationTokenSource? _cancel;

    // Bumped whenever a model finishes loading (the wireframe and the overlays redraw).
    public int Revision { get; private set; }
    public bool IsLoading => _loading != null || _pending.Count > 0;
    public int PieceCount => _pieces.Count;
    public int LoadedPieceCount => _pieces.Values.Count(p => p.Ready);

    public LevelPieceModel Piece(LevelObject obj)
    {
        if (_pieces.TryGetValue(obj.Asset, out var model))
        {
            TakeEdited(model);
            return model;
        }
        model = new LevelPieceModel { Asset = obj.Asset };
        _pieces[obj.Asset] = model;
        model.Source = LevelDocument.FindPieceSource(obj.Asset);
        if (model.Source == null)
        {
            model.Problem = $"no piece library `{obj.Asset}` in the project";
            model.Loaded = true;
            return model;
        }
        ScenePieceLibrary? library = null;
        try
        {
            library = EditedSource(model) is { } edited
                ? ScenePieceLibrary.FromEdited(model.Source, edited)
                : ScenePieceLibrary.TryLoadCached(model.Source);
            model.ShownFrom = EditedSource(model);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or KdlException)
        {
            model.Problem = e.Message;
        }
        if (library != null) Build(model, library);
        else if (model.Problem == null) _pending.Add(model.Source);
        return model;
    }

    // A .mesh piece's document's Source when it holds unsaved edits (null: the file is it).
    private static MeshFile? EditedSource(LevelPieceModel model)
    {
        if (model.Source == null || !ScenePieceLibrary.IsMesh(model.Source)) return null;
        if (!model.DocumentFound)
        {
            model.Document = MeshPropImports.FindDocument(model.Source) as MeshDocument;
            model.DocumentFound = true;
        }
        return model.Document is { IsModified: true, SourceError: null, IsDisposed: false } document ? document.Source : null;
    }

    // The piece as its document has it now: made again when that changed since it was made.
    private void TakeEdited(LevelPieceModel model)
    {
        if (!model.Loaded || model.Source == null) return;
        var edited = EditedSource(model);
        if (ReferenceEquals(edited, model.ShownFrom)) return;
        model.ShownFrom = edited;
        ScenePieceLibrary library;
        try { library = edited != null ? ScenePieceLibrary.FromEdited(model.Source, edited) : ScenePieceLibrary.LoadMesh(model.Source); }
        catch (Exception e) when (e is IOException or InvalidDataException or KdlException)
        {
            Log.Warning($"{model.Asset}: {(edited != null ? "as edited" : "its file")} doesn't load as a piece ({e.Message}); the last one kept");
            return;
        }
        if (model.Mesh != null) MeshPreviewRenderer.Retire(model.Mesh);
        model.Mesh = null;
        model.Problem = null;
        Build(model, library);
        Log.Info($"{model.Asset}: {(edited != null ? "as edited (unsaved)" : "its file")} taken in by the level");
    }

    public LevelEntityModel Entity(string asset)
    {
        if (_entities.TryGetValue(asset, out var model)) return model;
        model = new LevelEntityModel { Asset = asset, Source = LevelDocument.FindEntitySource(asset) };
        _entities[asset] = model;
        if (model.Source != null)
        {
            try { model.Meta = EntityMeta.LoadFile(model.Source + ".meta"); }
            catch (Exception e) when (e is FormatException or IOException) { Log.Warning($"{asset}: {e.Message}"); }
        }
        var library = Path.Combine(Project.OutputPath, "mesh", asset);
        if (File.Exists(library))
        {
            try
            {
                model.Mesh = Asset.Load(Mesh.Type, asset, useRegistry: false, libraryPath: Project.OutputPath) as Mesh;
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                Log.Warning($"{asset}: {e.Message}");
            }
        }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        if (model.Mesh is { } mesh && mesh.Vertices.Length > 0)
        {
            model.Positions = new Vector3[mesh.Vertices.Length];
            for (var i = 0; i < model.Positions.Length; i++)
            {
                var p = mesh.Vertices[i].Position;
                model.Positions[i] = p;
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            model.Indices = mesh.Indices;
        }
        foreach (var box in model.Meta?.Boxes ?? [])
        {
            min = Vector3.Min(min, box.Min);
            max = Vector3.Max(max, box.Max);
        }
        if (min.X <= max.X)
        {
            model.Min = min;
            model.Max = max;
        }
        return model;
    }

    // The background load of the pieces not loaded at once; its result builds the models
    // waiting for it.
    public void Update()
    {
        if (_loading is { IsCompleted: true } done)
        {
            var sources = _loadingSources;
            _loading = null;
            if (done.IsCompletedSuccessfully)
            {
                var libraries = done.Result;
                for (var i = 0; i < sources.Count && i < libraries.Count; i++)
                    foreach (var model in _pieces.Values)
                        if (!model.Loaded && string.Equals(model.Source, sources[i], StringComparison.OrdinalIgnoreCase))
                            Build(model, libraries[i]);
            }
            else if (!done.IsCanceled)
            {
                var message = done.Exception?.GetBaseException().Message ?? "failed";
                Log.Warning($"Level editor: loading pieces failed: {message}");
                foreach (var model in _pieces.Values)
                    if (!model.Loaded && sources.Contains(model.Source ?? "", StringComparer.OrdinalIgnoreCase))
                    {
                        model.Loaded = true;
                        model.Problem = message;
                    }
            }
            Revision++;
        }
        if (_loading != null || _pending.Count == 0) return;
        _loadingSources = [.. _pending];
        _pending.Clear();
        _cancel ??= new CancellationTokenSource();
        var list = _loadingSources;
        _loading = BackgroundImport.RunAsync(token => ScenePieceLibrary.LoadMany(list, token), _cancel.Token);
    }

    private void Build(LevelPieceModel model, ScenePieceLibrary library)
    {
        model.Loaded = true;
        model.Builds++;
        var piece = model.Piece = library.Piece;
        // Resolving a binding caches a reference to an editor-owned Vfx3D.
        // Never store that reference on the shared source library.
        model.Effects = piece.Effects.Where(e => e.Auto)
            .Select(e => new MeshEffect(e.Name, e.Asset, e.Socket, e.Joint, e.Local, e.Prop)).ToArray();
        var vertices = new List<MeshVertex3D>();
        var indices = new List<uint>();
        foreach (var node in piece.Nodes)
        {
            if (node.Vertices == null || node.Indices == null) continue;
            if (node.Extras.ContainsKey("noz_collision") || node.Extras.ContainsKey("noz_shot")) continue;
            var first = (uint)vertices.Count;
            vertices.AddRange(node.Vertices);
            foreach (var i in node.Indices) indices.Add(first + i);
        }
        model.Positions = vertices.Select(v => v.Position).ToArray();
        model.Indices = [.. indices];
        if (piece.BoundsMin.X <= piece.BoundsMax.X && piece.BoundsMax != piece.BoundsMin)
        {
            model.Min = piece.BoundsMin;
            model.Max = piece.BoundsMax;
        }
        if (vertices.Count > 0)
            model.Mesh = Mesh.Create($"level_piece:{model.Asset}", [.. vertices], model.Indices, [], "");
        Revision++;
    }

    public void Dispose()
    {
        _cancel?.Cancel();
        foreach (var model in _pieces.Values)
            if (model.Mesh != null) MeshPreviewRenderer.Retire(model.Mesh);
        foreach (var model in _entities.Values)
            if (model.Mesh != null) MeshPreviewRenderer.Retire(model.Mesh);
        _pieces.Clear();
        _entities.Clear();
    }
}
