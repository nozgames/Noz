//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A `.mesh` source (MeshFile, KDL text; docs/MeshFormat.md): the engine's own low-poly
//  mesh, edited in the mesh editor (MeshEditor), by hand, by agents and written by
//  tools/MeshConvert from models made elsewhere. It exports the runtime Mesh asset
//  (artifacts/assets/mesh/<name>) everything that draws a Mesh draws; a rigged one is a SkinnedMeshDocument. From the .meta: [entity]
//  (EntityMeta, edited in the entity panel), the [mesh] import options (yaw, height, origin).
//
//  Source is the parsed text the editor shows and edits; the export reads the file on disk.
//  Problems the importer can carry on past are diagnostics (file(line,col): message), logged
//  as warnings and listed in the inspector; text that isn't a mesh is an error. The palette the
//  faces' gradients name is found by name among the project's .palette documents (Palettes
//  overrides that for hosts and tests); a change to it re-exports the mesh.
//
//  Selection (MeshSelection, edit mode's: modes, selected elements, the active one) lives here so
//  undo snapshots carry it (Undo.RecordState: a step that never marks the document modified), but
//  it is editor state: never written to the file. Topology is the selection's view of Source,
//  made again when Source is; the selection is bound to it (kept where it still fits) when the
//  file changes on disk. Source is never changed in place (a new MeshFile replaces it), so an
//  undo snapshot shares it: a transform's commit (SetVertexPositions, MeshEditor.Transform.cs)
//  makes a new one with the moved positions, which Save writes (positions to 0.1 mm); a topology
//  operator (MeshOps, MeshEditor.Ops.cs) a new one with its topology and the selection on
//  it (SetTopology), and an undo puts the old three back as they were.
//
//  A rigged mesh's clips' additive edits (AnimEdits, the mesh editor's Animate mode) live
//  here too while they are edited: per clip, the edits as the editor has them (ClipEdits; a clip
//  not touched yet has none here: its file's). They are immutable and replaced on change, so an
//  undo snapshot shares them. Save writes every clip whose edits differ from its file's, only the
//  file's `edits` section (AnimFile.WithEdits: every other byte as it was), and the .mesh's own
//  text only when Source changed (otherwise the file's bytes as they are).
//
//  A variant (`parent "<path>"`; MeshFile.Variant.cs) is resolved on load: Source is the
//  complete mesh (its own surface on the parent's rig, clips and merged ragdoll), and saves write
//  only what it owns. The parent and its clips are source dependencies: a change to the parent on
//  disk (a save in the editor too) re-exports the variant and an open variant takes the new rig,
//  clips and ragdoll in place (OnSourceDependencyChanged; its own edits kept). The ragdoll is
//  edited as the merged one; SetRagdoll keeps a variant's changes as overrides, RevertRagdollBody
//  takes one away.
//
//  A kit (a variant with `items`; MeshFile.Kit.cs) is resolved the same way: Source's surface is
//  the composed one (the parent's without the faces hidden under the items, then the items'),
//  which the document never edits (the surface setters refuse) and a save never writes. Its item
//  files are source dependencies as its parent is, also when an item is not exported itself: a
//  change to one composes the open kit again in place and re-exports it.
//
//  What the editor shows (TakeOpenSources; docs/NestedEditors.md "Saving and undo"): a
//  variant's parent or a kit's item whose document is open in the project with unsaved edits
//  (an editor nested in this one edited it, then closed: it neither saved nor discarded) is
//  taken as that document has it, not as its file is: Source is resolved on the parent document's
//  Source and composed with the item documents' own parts. What was taken is remembered by
//  identity (per dependency, the document's Source, or none: the file), so the editor's call each
//  frame costs a few reference compares and Source is made again only when one of them changes:
//  the nested editor closing on an edit, an undo or redo there, a save (the file again), a
//  reload. Composing is the kit's cache (MeshFile.Kit.cs, Compositions), so going back to the
//  file after a save composes nothing new. Taking them in is no edit of this document: it is not
//  marked modified, makes no undo step, and an unedited Source stays the file's (Save writes the
//  file's bytes; a kit's Write never writes the composed surface anyway). The export and the
//  import never see it: they read the files (ReadFile, ImportSkinned).
//
//  Every .mesh document (SkinnedMeshDocument too) has here: the
//  document's import of its source, the export of a static Mesh asset, the thumbnail, the
//  statistics and the entity.
//  Entity (EntityMeta): a mesh whose .meta has an [entity] section is an entity asset a level
//  places (kind, collision boxes in model space, default properties); the mesh editor shows
//  the boxes with handles and the inspector edits it all (MeshEntityPanel), saved back into the
//  .meta with the document (Ctrl+S). An [entity] section it can't read is left untouched.
//  Thumbnail (MeshThumbnail): the exported asset, or the document's import when the mesh isn't
//  exported as a Mesh (a kit piece only levels place, a rigged mesh). It draws with
//  PreviewTexture (a .mesh: its palette, as the mesh editor's Material Preview, also when its
//  export writes no texture), else the texture the asset or the import names.
//  The import (MeshSourceImport): imported once at load (a worker from the editor's first frame)
//  and again only when the file, its .meta or a dependency changes (by its export, or a worker
//  for one not exported: on a change on disk (Reload) and on the editor's own save (OnSaved),
//  which is not reloaded); that import is the document's (SourceImport, SourceImportRevision)
//  and everything reads it: statistics, the thumbnail of a mesh not exported as a Mesh, the
//  props another mesh's editor draws (MeshPropImports).
//

using System.Numerics;
using NoZ;
using NoZ.Editor;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public partial class MeshDocument : Document, IThumbnailDocument
{
    internal static Action<MeshDocument>? InspectorActions { get; set; }

    private ImportedMesh? _imported;
    private MeshImportOptions _options = new();
    private Vector2Int _textureSize;

    public MeshDocument() => Thumbnail = new MeshThumbnail(this, PrepareThumbnailAsync);

    public EntityMeta? Entity { get; set; }
    private string? _entityError;       // the .meta's [entity] couldn't be read: not edited, not saved
    public string? EntityError => _entityError;
    // The last import's or export's error (the workspace inspector's status); null once one works.
    public string? ImportError { get; private set; }
    public (Vector3 Min, Vector3 Max)? ImportedBounds => _imported == null ? null : (_imported.BoundsMin, _imported.BoundsMax);

    // The palette's shine shows on it (`[mesh] shine` of the .meta): what its export stamps on the
    // asset the game draws (Mesh.Shines), so the mesh view shows it where the game does.
    public bool Shines { get; private set; }

    public override void LoadMetadata(PropertySet meta)
    {
        Shines = MeshImportOptions.FromMeta(meta).Shine;
        try
        {
            Entity = EntityMeta.FromMeta(meta);
            _entityError = null;
        }
        catch (FormatException ex)
        {
            Entity = null;
            _entityError = ex.Message;
            ReportError(ex.Message);
        }
        Body = MeshBodyViews.FromMeta(meta);
        if (Body != MeshBodyView.Off) BodyShown = Body;
    }

    public override void SaveMetadata(PropertySet meta)
    {
        if (_entityError != null) return;
        if (Entity != null) Entity.WriteTo(meta);
        else EntityMeta.RemoveFrom(meta);
    }

    public override void Clone(Document source)
    {
        base.Clone(source);
        if (source is not MeshDocument other) return;
        ShareOutsideChanges(other);
        Entity = other.Entity?.Clone();
        _entityError = other._entityError;
        if (!ReferenceEquals(Source, other.Source))
        {
            var next = WithOutsideChanges(other);
            // An undo step made before the parent changed: the variant's own parts then, on the
            // parent now.
            // A kit's step made before an item changed: its overrides then, composed as it is now.
            // Both as shown now: the parent and the items as their open documents have them.
            if (_parent != null && next.IsResolvedVariant &&
                (!ReferenceEquals(next.ParentMesh, _parent) || (next.IsResolvedKit && !ReferenceEquals(next.Kit, Source.Kit))))
            {
                try { next = next.Rebase(_parent, ShownItem); }
                catch (InvalidDataException) { }
            }
            if (!ReferenceEquals(Source.Ragdoll, next.Ragdoll)) RagdollRevision++;
            if (!ReferenceEquals(Source.Bones, next.Bones) || !ReferenceEquals(Source.Sockets, next.Sockets) || !ReferenceEquals(Source.Cameras, next.Cameras) || !ReferenceEquals(Source.Props, next.Props)) RigRevision++;
            Source = next;
            SourceRevision++;
        }
        // The topology made for that Source goes with it (an undo needn't build it again).
        if (other._topology != null && ReferenceEquals(other._topologySource, other.Source))
        {
            _topology = other._topology;
            _topologySource = other._topologySource;
        }
        SourceError = other.SourceError;
        Diagnostics = other.Diagnostics;
        Selection = ReferenceEquals(Source, other.Source) ? other.Selection.Clone() : Followed(other.Selection);
        if (!ReferenceEquals(_clipEdits, other._clipEdits) || !ReferenceEquals(_clipLoops, other._clipLoops) || !ReferenceEquals(_clipRootSpeeds, other._clipRootSpeeds) || !ReferenceEquals(_clipDirections, other._clipDirections))
        {
            _clipEdits = other._clipEdits;
            _clipLoops = other._clipLoops;
            _clipRootSpeeds = other._clipRootSpeeds;
            _clipDirections = other._clipDirections;
            ClipEditsRevision++;
        }
    }

    public MeshThumbnail Thumbnail { get; }

    public int VertexCount => _imported?.Vertices.Length ?? 0;
    public int IndexCount => _imported?.Indices.Length ?? 0;
    public int PrimitiveCount => _imported?.Primitives.Length ?? 0;
    public MeshChannels Channels => _imported?.Channels ?? MeshChannels.Unknown;
    public virtual void UpdatePreview() { }

    // The texture the views and the thumbnail draw this mesh with whatever its export writes
    // (a .mesh: its palette); empty: the one the exported asset or the import names.
    // Its palette, whatever the .meta's `texture` says (the export's choice, not the look).
    public string PreviewTexture => SourceError == null ? Source.Palette : "";

    // How the thumbnail looks at it (a rigged .mesh: as a character, from its front).
    protected virtual ThumbnailView ThumbnailView => ThumbnailView.Object;

    private static bool _exportWatched;

    // The verbs and hooks every mesh document shares (MeshDocument.RegisterDef).
    protected static void RegisterShared()
    {
        MeshEntityPanel.RegisterVerb();
        EditorAutomation.RegisterVerb("meshimports", RunImportsVerb);
        if (!_exportWatched)
        {
            _exportWatched = true;
            Project.OnExported += document => { if (document is MeshDocument mesh) mesh.ImportError = null; };
        }
    }

    // meshimports [reset|expect <n>]: the imports run (since the last reset) and each mesh
    // document's import (revision, current or pending); expect fails unless n ran since the reset.
    private static int _importsAtReset;

    private static string? RunImportsVerb(string[] a)
    {
        const string usage = "meshimports [reset|expect <n>]";
        if (a.Length == 2 && a[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
        {
            _importsAtReset = SourceImports;
            Log.Info($"meshimports: reset at {_importsAtReset}");
            return null;
        }
        int? expect = null;
        if (a.Length == 3 && a[1].Equals("expect", StringComparison.OrdinalIgnoreCase) && int.TryParse(a[2], out var n)) expect = n;
        else if (a.Length != 1) return usage;
        var since = SourceImports - _importsAtReset;
        var lines = new System.Text.StringBuilder();
        foreach (var document in Project.Documents)
        {
            if (document is not MeshDocument mesh) continue;
            lines.Append($"\n  {mesh.Name}: {mesh.SourceImportCount} imports, revision {mesh.SourceImportRevision}, " +
                (mesh.IsSourceImportCurrent ? "current" : mesh.IsSourceImportPending ? "pending" : mesh._sourceImport != null ? "stale" : "none") +
                (mesh._sourceImport is { } import ? FormattableString.Invariant($", {import.Mesh.Vertices.Length} vertices, sources {(import.Sources != null ? "yes" : "no")}") : ""));
        }
        Log.Info($"meshimports: {SourceImports} run, {since} since the reset; props imported by editors {MeshPropImports.ImportedHere}{lines}");
        return expect is { } e && e != since ? $"meshimports: expected {e} imports since the reset, {since} ran" : null;
    }

    public void ReportImportError(Exception error)
    {
        ImportError = error.Message;
        ReportError(error.Message);
    }

    // The load imports the source: that import is the document's (MeshSourceImport), which
    // everything reads until the file changes. In the editor it runs on a worker from the first
    // frame (the project's load keeps the cores), unless the export queued at load (a stale
    // library) imports it first or a consumer has asked already; elsewhere in place. The
    // command-line import makes none (Project.DefersLoadImports): its exports import what is
    // stale, and a consumer still gets one on demand (RequestSourceImport).
    // The parse's diagnostics now, the load's import's (on a worker) when it lands.
    public override void Load()
    {
        ReadSource();
        Diagnostics = SourceError == null ? [.. Source.Diagnostics] : [];
        LogDiagnostics();
        if (Project.DefersLoadImports) return;
        if (ImportsOnWorkers) Post(StartLoadImport);
        else StartSourceImport();
    }

    private void StartLoadImport()
    {
        if (_disposed || IsSourceImportCurrent || _runningGeneration != 0 || _sourceImportFailed || (IsQueuedForExport && ShouldExport)) return;
        StartSourceImport();
    }

    // ---- the source import (MeshSourceImport) ----

    // Imports this process ran (exports and consumers' imports, every document): tests and the
    // `meshimports` verb count them.
    private static int _sourceImports;
    public static int SourceImports => Volatile.Read(ref _sourceImports);
    public int SourceImportCount { get; private set; }
    public static void CountSourceImport() => Interlocked.Increment(ref _sourceImports);

    // Where a consumer's import runs: on a worker in the editor (its result lands on the editor
    // thread), in place elsewhere (tests and the headless import have no editor loop). Tests set
    // both to run the editor's way with their own pump.
    public static bool? ImportOnWorkers { get; set; }
    public static Action<Action>? PostToEditorThread { get; set; }
    private static bool ImportsOnWorkers => ImportOnWorkers ?? Project.LoadsInBackground;
    private static void Post(Action action)
    {
        if (PostToEditorThread != null) PostToEditorThread(action);
        else EditorApplication.RunOnMainThread(action);
    }

    private MeshSourceImport? _sourceImport;
    private bool _sourceImportStale = true;
    private bool _sourceImportFailed;       // the file as it is doesn't import (until it changes)
    // Bumped when the file changes (Reload, a dependency) and when an import lands: a consumer's
    // import that started before either is dropped when it lands.
    private int _sourceGeneration;
    private int _runningGeneration;         // the consumer's import on a worker (0: none)
    private TaskCompletionSource<MeshSourceImport?>? _sourceWaiter;
    private bool _disposed;

    public MeshSourceImport? SourceImport => _sourceImport;
    public int SourceImportRevision { get; private set; }
    // The import is of the file as it is (no change since).
    public bool IsSourceImportCurrent => _sourceImport != null && !_sourceImportStale;
    // An import of the file as it is is coming (a worker's, or the queued export's).
    public bool IsSourceImportPending => !IsSourceImportCurrent && (_runningGeneration != 0 || (_sourceWaiter != null && IsQueuedForExport));

    // The import of the file as it is: at once when current, else when it lands (null: none can
    // be made: a file that doesn't import, until it changes). An export queued for this document makes it; otherwise one
    // import runs on a worker however many ask.
    public Task<MeshSourceImport?> RequestSourceImport()
    {
        if (IsSourceImportCurrent) return Task.FromResult(_sourceImport);
        if (_disposed || _sourceImportFailed) return Task.FromResult<MeshSourceImport?>(null);
        _sourceWaiter ??= new TaskCompletionSource<MeshSourceImport?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiter = _sourceWaiter.Task;
        if (_runningGeneration == 0 && !(IsQueuedForExport && ShouldExport))
            StartSourceImport();
        return waiter;
    }

    // What the consumer's import runs (any thread: it reads only the files and what the editor
    // thread gathered here): the source's import, as the export's before its options.
    // A consumer's import on a worker (MeshDocument.RequestSourceImport): the file as the export
    // imports it (ImportFile), the palette found here; its diagnostics are taken when it lands,
    // unless something else (an export, a reload) has set them since.
    private IReadOnlyList<MeshDiagnostic>? _diagnosticsAtRequest;

    protected Func<MeshSourceImport> PrepareSourceImport()
    {
        var path = Path;
        var file = _fileSource ?? Source;
        var paletteDiagnostics = new List<MeshDiagnostic>();
        var palette = ResolvePalette(file.Palette, path, paletteDiagnostics);
        _diagnosticsAtRequest = Diagnostics;
        return () =>
        {
            var (mesh, diagnostics) = ReadFile(path);
            diagnostics.AddRange(paletteDiagnostics);
            return ImportFile(mesh, palette, diagnostics);
        };
    }

    private void StartSourceImport()
    {
        MeshImportOptions options;
        Func<MeshSourceImport> job;
        try
        {
            options = MeshImportOptions.FromMeta(PropertySet.LoadFile(Path + ".meta"));
            job = PrepareSourceImport();
        }
        catch (Exception ex)
        {
            ImportError = ex.Message;
            ReportError(ex.Message);
            _sourceImportFailed = true;
            CompleteWaiter(null);
            return;
        }
        var generation = ++_sourceGeneration;
        _runningGeneration = generation;
        var name = Name;
        if (!ImportsOnWorkers)
        {
            var (import, error) = RunSourceImport(job);
            LandSourceImport(generation, options, import, error);
            return;
        }
        Task.Run(() =>
        {
            var (import, error) = RunSourceImport(job);
            if (import is { Milliseconds: > 200 })
                Log.Info(FormattableString.Invariant($"{name}: imported in {import.Milliseconds:0} ms on a worker ({MeshImporter.LastTimes})"));
            Post(() => LandSourceImport(generation, options, import, error));
        });
    }

    private static (MeshSourceImport?, Exception?) RunSourceImport(Func<MeshSourceImport> job)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        MeshImporter.LastTimes = default;
        CountSourceImport();
        try
        {
            var import = job();
            var ms = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return (new MeshSourceImport { Mesh = import.Mesh, Sources = import.Sources, TriangleFaces = import.TriangleFaces, Source = import.Source, Diagnostics = import.Diagnostics, Milliseconds = ms }, null);
        }
        catch (Exception ex) { return (null, ex); }
    }

    // Editor thread: a consumer's import is done. Kept when nothing changed since it started.
    private void LandSourceImport(int generation, MeshImportOptions options, MeshSourceImport? import, Exception? error)
    {
        if (_disposed) return;
        if (_runningGeneration == generation) _runningGeneration = 0;
        if (generation != _sourceGeneration)
        {
            // The file changed meanwhile (or the export landed): someone still waiting gets the next.
            if (_sourceWaiter != null && !IsSourceImportCurrent && _runningGeneration == 0) RequestSourceImport();
            return;
        }
        ImportError = error?.Message;
        if (error != null)
        {
            ReportError(error.Message);
            _sourceImportFailed = true;     // asked again only when the file changes
            CompleteWaiter(null);
            return;
        }
        _options = options;
        SetSourceImport(import!, options.Apply(import!.Mesh));
        OnSourceImportLanded(import);
    }

    // Editor thread: a consumer's import of this document landed (diagnostics to take).
    protected void OnSourceImportLanded(MeshSourceImport import)
    {
        if (ReferenceEquals(Diagnostics, _diagnosticsAtRequest) && import.Diagnostics != null) TakeDiagnostics(import.Diagnostics);
        _diagnosticsAtRequest = null;
    }

    // Editor thread: the import of the file as it is now (the export's, or a consumer's), with
    // what the statistics show (null: as they are).
    protected void SetSourceImport(MeshSourceImport import, ImportedMesh? applied)
    {
        _sourceGeneration++;
        _sourceImport = import;
        _sourceImportStale = false;
        _sourceImportFailed = false;
        SourceImportRevision++;
        SourceImportCount++;
        if (applied != null) _imported = applied;
        CompleteWaiter(import);
        // A thumbnail drawn from the import (nothing exported as a Mesh) takes it, and so does that
        // of a mesh that holds this one.
        if (!(ShouldExport && File.Exists(LibraryPath)) || Source.PropBindings.Count > 0)
            InvalidatePreview();
        foreach (var document in Project.Documents)
            if (document is MeshDocument { Source.PropBindings.Count: > 0 } holder && holder != this && holder.Source.PropFiles.Exists(file => MeshFile.SamePath(file, Path)))
                holder.InvalidatePreview();
    }

    // The export's import threw: asked again only when the file changes.
    protected void SourceImportFailed()
    {
        _sourceImportFailed = true;
        CompleteWaiter(null);
    }

    private void CompleteWaiter(MeshSourceImport? import)
    {
        var waiter = _sourceWaiter;
        _sourceWaiter = null;
        waiter?.TrySetResult(import);
    }

    // The file (or a dependency of its import: a .mesh's palette, a variant's parent) changed: the
    // import is stale until the export (or a consumer's) imports it again.
    protected void MarkSourceImportStale()
    {
        _sourceGeneration++;
        _sourceImportStale = true;
        _sourceImportFailed = false;
    }

    // The parent changed on disk: Source again on the parent as it is now (the variant's own
    // surface and overrides as edited here). A parent the variant no longer fits is an error.
    // A prop file (MeshFile.Props.cs; nested ones too) changed: the props read again, the
    // holder's own parts as edited here (a variant: its parent's props, through the parent).
    // A kit's item changed: the kit composed again from its parent and items as they are now (its
    // own ragdoll overrides as edited here), the topology made again (the surface is another).
    public override void OnSourceDependencyChanged(string path)
    {
        MarkSourceImportStale();
        var prop = Source.PropFiles.Exists(file => MeshFile.SamePath(file, path));
        if (prop && VariantParentPath == null)
        {
            ReresolveProps(path);
            return;
        }
        var item = KitItemPaths.Any(file => MeshFile.SamePath(file, path));
        if (VariantParentPath == null || !(prop || item || MeshFile.SamePath(path, VariantParentPath))) return;
        if (!Source.IsResolvedVariant)
        {
            Reload();
            return;
        }
        if (!ResolveAgain(out var fromDocuments)) return;
        var shown = fromDocuments.Count > 0 ? $" ({string.Join(", ", fromDocuments)} as edited, unsaved)" : "";
        if (Source.IsKit)
            Log.Info(item
                ? $"{Name}: item {System.IO.Path.GetFileName(path)} changed; the kit composed again ({Source.Vertices.Count:N0} vertices, {Source.FaceCount:N0} faces){shown}"
                : $"{Name}: parent {System.IO.Path.GetFileName(VariantParentPath)} changed; its rig, clips and ragdoll taken in, the kit composed again{shown}");
        else
            Log.Info($"{Name}: parent {System.IO.Path.GetFileName(VariantParentPath)} changed; its rig, clips and ragdoll taken in{shown}");
    }

    // The file changed on disk (another program's write): an exported mesh imports again when it
    // re-exports (the export's import is the document's); one that is not exported imports again
    // here (a worker in the editor).
    // What was edited here and isn't saved yet is kept: MeshDocument.Outside.cs.
    public override void Reload()
    {
        if (WaitsForTheHand()) return;
        TakeFile();
        Diagnostics = SourceError == null ? [.. Source.Diagnostics] : [];
        LogDiagnostics();
        RenewSourceImport();
    }

    // The editor's own save (Project.SaveAll; not reloaded, the document is what it wrote): an
    // exported mesh's export, which the save queues as any change does, imports it; one that is
    // not exported (a kit's item, a kit piece only levels place) has no export, so it imports
    // again here, once, as Reload would: the thumbnail, the statistics and the props other
    // editors draw (MeshPropImports, by SourceImportRevision) follow the save.
    public override void OnSaved()
    {
        if (!ShouldExport) RenewSourceImport();
    }

    private void RenewSourceImport()
    {
        MarkSourceImportStale();
        if (!ShouldExport) StartSourceImport();
    }

    public override void Export(string outputPath, PropertySet meta)
    {
        MeshSourceImport source;
        try
        {
            CountSourceImport();
            source = ImportSource();
        }
        catch (Exception)
        {
            SourceImportFailed();
            throw;
        }
        SetSourceImport(source, null);
        Export(source.Mesh, outputPath, meta);
        MeshFileFormat.WarnIfNotCanonical(Path);
    }

    // The import of the file on disk (the export's, editor thread): the document's import from
    // now on (SourceImport).
    protected MeshSourceImport ImportSource(CancellationToken cancellationToken = default)
    {
        var (mesh, diagnostics) = ReadFile(Path);
        var palette = ResolvePalette(mesh.Palette, mesh.File, diagnostics);
        var import = ImportFile(mesh, palette, diagnostics);
        // A static mesh's effects (model space): an effect that doesn't bind fails the export.
        if (!mesh.IsRigged) import.Mesh.Effects = MeshFile.BuildEffects(mesh, null);
        TakeDiagnostics(diagnostics);
        return import;
    }

    private void Export(ImportedMesh source, string outputPath, PropertySet meta)
    {
        var options = MeshImportOptions.FromMeta(meta);
        var imported = options.Apply(source);
        // The texture is the one the import names (a .mesh: its palette), or none.
        var texture = options.Texture ? imported.Texture : "";

        using var stream = File.Create(outputPath);
        Mesh.Write(
            stream,
            imported.Vertices,
            imported.Indices,
            imported.Primitives,
            imported.BoundsMin,
            imported.BoundsMax,
            imported.Channels,
            texture,
            imported.Effects,
            options.Shine);
        _imported = imported;
        _options = options;
    }

    public override void Draw()
    {
        if (!Thumbnail.DrawWorkspace(Bounds))
            MeshThumbnail.DrawPlaceholder(Thumbnail, EditorAssets.Sprites.AssetIconMesh);
    }

    public override bool DrawThumbnail()
    {
        if (!Thumbnail.DrawUI())
            UI.Image(EditorAssets.Sprites.AssetIconMesh, EditorStyle.Control.Icon);
        return true;
    }

    // The workspace inspector (the mesh selected, not open): one STATISTICS section, read-only,
    // what the mesh holds and its state, a line only when it applies. Everything that edits the
    // mesh (the entity panel, New variant, props, clips) is the mesh editor's: its outliner, its
    // inspector's ENTITY and DETAILS.
    public override void InspectorUI()
    {
        using (EditorInspector.BeginSection("STATISTICS"))
        {
            if (!EditorInspector.IsSectionCollapsed)
            {
                StatusRowsUI();
                CountRowsUI();
            }
        }
        InspectorActionsUI();
    }

    internal void InspectorActionsUI() => InspectorActions?.Invoke(this);

    // The exported mesh's numbers (STATISTICS; the mesh editor's DETAILS, beside the source's
    // own vertices: vertexLabel tells them apart).
    protected void StatisticsRowsUI(string vertexLabel = "Vertices")
    {
        if (_imported == null)
            Thumbnail.Want();     // the statistics come with the thumbnail's geometry
        var valueStyle = EditorStyle.Text.Primary;
        using (EditorInspector.BeginProperty(vertexLabel)) UI.Text($"{VertexCount:N0}", valueStyle);
        using (EditorInspector.BeginProperty("Triangles")) UI.Text($"{IndexCount / 3:N0}", valueStyle);
        MeshStatisticsInspector.DrawChannels(Channels, _imported == null ? "None" : null);
        if (_imported != null)
        {
            var size = _imported.BoundsMax - _imported.BoundsMin;
            using (EditorInspector.BeginProperty("Size")) UI.Text($"{size.X:0.###} x {size.Y:0.###} x {size.Z:0.###}", valueStyle);
        }
        if (_options.ChangesGeometry)
            using (EditorInspector.BeginProperty("Import")) UI.Text($"height {_options.Height:0.###}  yaw {_options.Yaw:0.#}  origin {_options.Origin}", valueStyle);
        if (_textureSize != Vector2Int.Zero)
            using (EditorInspector.BeginProperty("Texture")) UI.Text($"{_imported?.Texture} {_textureSize.X} × {_textureSize.Y}", valueStyle);
    }

    private string LibraryPath => System.IO.Path.Combine(Project.OutputPath, "mesh", Name);

    // The thumbnail's geometry (editor thread; the work runs on workers): the exported asset when
    // the mesh exports one; otherwise (a kit piece, a rigged .mesh) from the document's import (SourceImport: when it isn't there
    // yet the icon stays, and the import landing draws it). Statistics come along when the
    // session has none. A mesh with props: its import, and each prop's once it is there, without
    // the props its outliner's eyes hide (MeshKitHidden, read here: the workers get a copy).
    private Task<ThumbnailGeometry?> PrepareThumbnailAsync(CancellationToken cancellationToken)
    {
        var library = LibraryPath;
        var preview = PreviewTexture;
        var view = ThumbnailView;
        if (Source.PropBindings.Count == 0 && ShouldExport && File.Exists(library))
            return MeshThumbnail.ParseAsync(() =>
            {
                Mesh mesh;
                using (var stream = File.OpenRead(library))
                    mesh = Mesh.Read(stream, Name);
                var textureSize = MeshThumbnail.LibraryTextureSize(mesh.Texture);
                return MeshThumbnail.FromMesh(mesh.Vertices, mesh.Indices, view, preview.Length > 0 ? preview : mesh.Texture, loaded: () =>
                {
                    if (_imported != null) return;
                    _imported = new ImportedMesh
                    {
                        Channels = mesh.Channels,
                        Texture = mesh.Texture,
                        Vertices = mesh.Vertices,
                        Indices = mesh.Indices,
                        Primitives = mesh.Primitives,
                        BoundsMin = mesh.BoundsMin,
                        BoundsMax = mesh.BoundsMax,
                        Effects = mesh.Effects,
                    };
                    _textureSize = textureSize;
                });
            }, cancellationToken);

        // The import as it is (an old one until a new one lands, which draws it again).
        if (!IsSourceImportCurrent) RequestSourceImport();
        if (_sourceImport is { Source: { PropBindings.Count: > 0 } holder } held)
            return PrepareHolderThumbnailAsync(held.Mesh, holder, preview, view, cancellationToken);
        var imported = _imported;
        return imported == null
            ? Task.FromResult<ThumbnailGeometry?>(null)
            : MeshThumbnail.ParseAsync(() => MeshThumbnail.FromMesh(imported.Vertices, imported.Indices, view,
                preview.Length > 0 ? preview : imported.Texture), cancellationToken);
    }

    private async Task<ThumbnailGeometry?> PrepareHolderThumbnailAsync(ImportedMesh own, MeshFile holder, string preview, ThumbnailView view, CancellationToken cancellationToken)
    {
        var yaw = _options.Yaw;
        var hidden = MeshKitHidden.For(Name).Props().ToHashSet(StringComparer.Ordinal);
        var texture = preview.Length > 0 ? preview : own.Texture;
        var imports = await Task.WhenAll(holder.PropBindings.Select(MeshPropImports.Request)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return await MeshThumbnail.ParseAsync(() =>
            MeshThumbnail.FromHolder(own, texture, MeshPropPreview.AtRest(holder, RigImporter.BuildRig(holder, []), imports, hidden), yaw, view), cancellationToken).ConfigureAwait(false);
    }

    internal void InvalidatePreview() => Thumbnail.Invalidate();

    // The props hidden of the mesh of this name changed (MeshKitHidden.PropsChanged).
    internal static void InvalidatePreviewOf(string name)
    {
        foreach (var document in Project.Documents)
            if (document is MeshDocument mesh && mesh.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) mesh.InvalidatePreview();
    }

    internal void ReleasePreview() => Thumbnail.Release();

    public override void Dispose()
    {
        _disposed = true;
        ReleasePreview();
        base.Dispose();
    }

    private const int MaxLoggedDiagnostics = 12;
    internal static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // Host override: the palette a mesh names (null: look it up in the project).
    public static Func<string, MeshPalette?>? Palettes { get; set; }

    public MeshFile Source { get; private set; } = new();
    public string? SourceError { get; private set; }
    public IReadOnlyList<MeshDiagnostic> Diagnostics { get; protected set; } = [];
    public int SourceRevision { get; private set; }
    // A variant's parent file as the text names it (also when it can't be resolved).
    public string? VariantParentPath { get; private set; }
    // The parent the variant's Source is resolved on (the newest read).
    private MeshFile? _parent;
    // A kit's item files as the text names them (absolute; also when it can't be resolved).
    public IReadOnlyList<string> KitItemPaths { get; private set; } = [];
    public bool IsKit => Source.IsKit;
    public MeshSelection Selection { get; private set; } = new();

    // The mesh editor's Body switch of a variant (its parent's surface under its own: off, full
    // or worn, MeshBodyPreview): a view choice kept in the .meta ([editor] show_parent), no part
    // of the file, of an undo step or of the export. Changing it marks only the .meta to save.
    public MeshBodyView Body { get; private set; }

    // What the outliner's eye shows the body as again once it was hidden (full or worn): the last
    // view it was shown in this session, worn when it never was. Not kept in the .meta.
    public MeshBodyView BodyShown { get; private set; } = MeshBodyView.Worn;

    public bool SetBody(MeshBodyView body)
    {
        if (body != MeshBodyView.Off) BodyShown = body;
        if (Body == body) return false;
        Body = body;
        IsMetaModified = true;
        return true;
    }


    public override void SaveViewMetadata(PropertySet meta) => MeshBodyViews.WriteTo(meta, Body);

    private MeshTopology? _topology;
    private MeshFile? _topologySource;
    // The Source read from the file (or last saved): Save writes the file's own bytes while it is.
    private MeshFile? _fileSource;
    // Clip name -> its edits as edited (immutable; the dictionary is replaced, never changed).
    private Dictionary<string, AnimEdits> _clipEdits = [];
    // Clip name -> its loop flag as set here (the inspector's loop button; replaced, never changed).
    private Dictionary<string, bool> _clipLoops = [];
    // Clip name -> its root_speed as set here (the inspector's Ground row; replaced, never changed).
    private Dictionary<string, float> _clipRootSpeeds = [];
    // Clip name -> its direction as set here (the Ground row; null: taken out).
    private Dictionary<string, AnimDirection?> _clipDirections = [];
    // Bumped when the edits or a loop flag change (both change what a clip evaluates to).
    public int ClipEditsRevision { get; private set; }

    // The selection's elements of Source (built again when Source is replaced).
    public MeshTopology Topology
    {
        get
        {
            if (_topology == null || !ReferenceEquals(_topologySource, Source))
            {
                _topology = MeshTopology.Build(Source);
                _topologySource = Source;
            }
            return _topology;
        }
    }

    private Rig? _rig;
    private string? _rigError;
    private MeshFile? _rigSource;

    // The rig of Source (RigImporter.BuildRig: what the export skins with), built once per
    // Source; null for a mesh without bones, or with RigError when the bones can't be a rig.
    public Rig? Rig
    {
        get
        {
            UpdateRig();
            return _rig;
        }
    }

    public string? RigError
    {
        get
        {
            UpdateRig();
            return _rigError;
        }
    }

    private void UpdateRig()
    {
        if (ReferenceEquals(_rigSource, Source)) return;
        _rigSource = Source;
        _rig = null;
        _rigError = null;
        if (!Source.IsRigged) return;
        try { _rig = RigImporter.BuildRig(Source, []); }
        catch (InvalidDataException e) { _rigError = e.Message; }
    }

    // The selection on the current Source (call before reading it).
    public MeshSelection BoundSelection()
    {
        Selection.Bind(Topology);
        return Selection;
    }

    public override bool CanSave => SourceError == null;

    // New vertex positions (a transform's commit; the caller records the undo step first):
    // Source replaced by a copy with them, the topology kept with them (the selection stays).
    public void SetVertexPositions(IReadOnlyList<System.Numerics.Vector3> positions)
    {
        if (RefuseKitEdit("vertex positions")) return;
        var topology = Topology;
        Source = Source.WithVertices(positions);
        SourceRevision++;
        _topology = topology.WithPositions([.. positions]);
        _topologySource = Source;
    }

    // A topology edit's result (MeshOps; the caller records the undo step first): Source, its
    // topology and the selection on it replaced together.
    public void SetTopology(MeshFile source, MeshTopology topology, MeshSelection selection)
    {
        if (RefuseKitEdit("topology")) return;
        Source = source;
        SourceRevision++;
        _topology = topology;
        _topologySource = source;
        Selection = selection;
    }

    // New weights for some vertices (a weight stroke's commit; the caller records the undo step
    // first): Source replaced by one with them (the same vertices and polygons), the topology and
    // the selection kept, and the rig kept with those vertices read again (not built again: the
    // pose keeps its clips).
    public void SetWeights(IReadOnlyDictionary<int, MeshWeight[]?> changed)
    {
        if (RefuseKitEdit("weights")) return;
        var topology = Topology;
        var rig = Rig;
        var rigFits = ReferenceEquals(_rigSource, Source) && rig != null;
        Source = Source.WithWeights(changed);
        SourceRevision++;
        _topology = topology;
        _topologySource = Source;
        if (!rigFits) return;
        foreach (var vertex in changed.Keys) rig!.UpdateVertex(Source, vertex);
        _rigSource = Source;
    }

    // New face colours (a paint stroke's or a Fill's commit; the caller records the undo step
    // first): Source replaced by one with these faces (same vertices, same polygons), the
    // topology and the selection kept.
    public void SetFaces(IReadOnlyList<MeshFace> faces)
    {
        if (RefuseKitEdit("face colours")) return;
        var topology = Topology;
        Source = Source.WithFaces(faces);
        SourceRevision++;
        _topology = topology;
        _topologySource = Source;
    }

    // A new ragdoll (the mesh editor's Ragdoll mode; the caller records the undo step first; null:
    // none): Source replaced by one with it (the same vertices, polygons, bones and weights), the
    // topology, the selection and the rig kept.
    public void SetRagdoll(MeshRagdoll? ragdoll)
    {
        var topology = Topology;
        var rigFits = ReferenceEquals(_rigSource, Source);
        Source = Source.WithRagdoll(ragdoll);
        SourceRevision++;
        RagdollRevision++;
        _topology = topology;
        _topologySource = Source;
        if (rigFits) _rigSource = Source;
    }

    public int RagdollRevision { get; private set; }

    // A new rig (the mesh editor's rest editing: bones, sockets, props; the caller records the
    // undo step first): Source replaced by one with it (resolved: its props in), the same
    // vertices and polygons, so the topology and the selection are kept; the rig is built again.
    // New part roles or flags (the mesh editor's PART fields; the caller records the undo step
    // first): the same faces, so the topology and the selection stay.
    public void SetParts(MeshFile source)
    {
        if (RefuseKitEdit("parts")) return;
        var topology = Topology;
        Source = source;
        SourceRevision++;
        _topology = topology;
        _topologySource = source;
    }

    public void SetRig(MeshFile source)
    {
        // A kit's own props are all of its rig it edits (its surface stays the composed one).
        if (!(Source.IsKit && source.IsKit && ReferenceEquals(source.Vertices, Source.Vertices) && ReferenceEquals(source.Items, Source.Items)) &&
            RefuseKitEdit("rig")) return;
        var topology = Topology;
        Source = source;
        SourceRevision++;
        RigRevision++;
        _topology = topology;
        _topologySource = source;
    }

    // Bumped by SetRig (and by an undo across one: Clone).
    public int RigRevision { get; private set; }

    // A kit's surface is its parent's and its items': nothing here edits it (the editor refuses
    // before it gets this far; this is the last stop, so a save can never write geometry).
    private bool RefuseKitEdit(string what)
    {
        if (!Source.IsKit) return false;
        Log.Warning($"{Name}: a kit's {what} can't be edited here; {KitEditHint()}");
        return true;
    }

    // Where a kit's surface is edited: its parent and its items, by file name.
    public string KitEditHint()
    {
        var items = string.Join(", ", KitItemPaths.Select(System.IO.Path.GetFileName));
        var parent = VariantParentPath is { } path ? System.IO.Path.GetFileName(path) : "its parent";
        return items.Length > 0 ? $"open an item ({items}) or the body ({parent})" : $"open the body ({parent})";
    }

    // A variant's body back to its parent's (the caller records the undo step first).
    public bool RevertRagdollBody(string bone)
    {
        if (!Source.IsResolvedVariant || !Source.IsOverridden(bone)) return false;
        var topology = Topology;
        var rigFits = ReferenceEquals(_rigSource, Source);
        Source = Source.WithoutOverride(bone);
        SourceRevision++;
        RagdollRevision++;
        _topology = topology;
        _topologySource = Source;
        if (rigFits) _rigSource = Source;
        return true;
    }

    // ---- a variant's own clips (MeshFile.Variant.cs "own clips") ----

    // A layer over the parent's clip made (a variant's first edit of an inherited clip; the
    // caller records the undo step first): Source with its `clip` line (LayerPath, written with
    // the layer's file at save). False when the clip is the variant's already or not its parent's.
    public bool AdjustClip(string clip) => SetOwnClips(Source.WithClipLayer(clip));

    public bool SetInheritedClipHidden(string clip, bool hidden) => SetOwnClips(Source.WithInheritedClipHidden(clip, hidden));

    // A clip whose file is this document's to write: any clip of a mesh that isn't a variant, a
    // variant's own (a layer, or a clip of its own).
    public bool IsOwnClipOrBody(string clip) => !Source.IsResolvedVariant || Source.IsOwnClip(clip);

    // A variant's own clip taken out (its layer, or a clip of its own; the caller records the undo
    // step first): its `clip` line goes and its edits as edited here with it, so a save writes
    // nothing for it; the parent's clip of that name plays again. Its file stays on disk.
    public bool RemoveOwnClip(string clip)
    {
        if (!SetOwnClips(Source.WithoutOwnClip(clip))) return false;
        if (_clipEdits.ContainsKey(clip) || _clipLoops.ContainsKey(clip) || _clipRootSpeeds.ContainsKey(clip) || _clipDirections.ContainsKey(clip))
        {
            _clipEdits = new Dictionary<string, AnimEdits>(_clipEdits.Where(e => e.Key != clip));
            _clipLoops = new Dictionary<string, bool>(_clipLoops.Where(e => e.Key != clip));
            _clipRootSpeeds = new Dictionary<string, float>(_clipRootSpeeds.Where(e => e.Key != clip));
            _clipDirections = new Dictionary<string, AnimDirection?>(_clipDirections.Where(e => e.Key != clip));
            ClipEditsRevision++;
        }
        return true;
    }

    private bool SetOwnClips(MeshFile? next)
    {
        if (next == null) return false;
        var topology = Topology;
        var rigFits = ReferenceEquals(_rigSource, Source);
        Source = next;
        SourceRevision++;
        _topology = topology;
        _topologySource = Source;
        if (rigFits) _rigSource = Source;
        return true;
    }


    // ---- what the editor shows: the open documents' unsaved edits ----

    // Per dependency (the parent, then each item, as DependencyPaths), what Source was resolved
    // with: that document's Source (its unsaved edits) or null (the file).
    private MeshFile?[] _shownFrom = [];
    // The open documents of the dependencies (found again when the project's documents change).
    private MeshDocument?[] _dependencyDocuments = [];
    private int _dependencyDocumentsAt = -1;
    // Times Source was made again from what the open documents have (TakeOpenSources).
    public int OpenSourceTakes { get; private set; }

    // A variant's parent's document, when the project has it (its clip edits are the clips'
    // as the editor has them: the variant plays its parent's clips).
    public MeshDocument? OpenParentDocument => VariantParentPath == null ? null : DependencyDocuments()[0];

    // The parent, then each item (a variant that is not a kit: the parent alone).
    private int DependencyCount => VariantParentPath == null ? 0 : 1 + KitItemPaths.Count;
    private string DependencyPath(int i) => i == 0 ? VariantParentPath! : KitItemPaths[i - 1];

    private MeshDocument?[] DependencyDocuments()
    {
        var count = DependencyCount;
        // Tests and hosts without a project name the documents (MeshPropImports.Documents): asked
        // each time; the project's are found again only when its list changes.
        var at = MeshPropImports.Documents != null ? -2 : Project.Documents.Count;
        if (_dependencyDocuments.Length == count && _dependencyDocumentsAt == at && at != -2) return _dependencyDocuments;
        var documents = new MeshDocument?[count];
        for (var i = 0; i < count; i++)
            documents[i] = MeshPropImports.FindDocument(DependencyPath(i)) as MeshDocument;
        _dependencyDocuments = documents;
        _dependencyDocumentsAt = at;
        return documents;
    }

    // A document's Source when it holds edits its file doesn't (null: none, or it is the file's).
    private MeshFile? EditedSource(MeshDocument? document) =>
        document != null && !ReferenceEquals(document, this) && !document.IsDisposed && document.IsModified && document.SourceError == null
            ? document.Source
            : null;

    // Whether the dependencies' open documents have what this Source was made from (cheap: a
    // reference compare each). Doesn't allocate unless the documents in the project changed.
    private bool ShowsOpenSources()
    {
        var documents = DependencyDocuments();
        if (_shownFrom.Length != documents.Length) return false;
        for (var i = 0; i < documents.Length; i++)
            if (!ReferenceEquals(_shownFrom[i], EditedSource(documents[i]))) return false;
        return true;
    }

    // The editor's call (each frame it is drawn, and as a nested editor over it closes): a
    // variant's parent and a kit's items as their open documents have them now, Source made
    // again when that changed. True when it was.
    // coverMayLag: a kit drawn around one of its items being edited (MeshEditor.KitContext.cs):
    // the faces hidden under an item whose shape changed are found on a worker meanwhile, the
    // last ones shown until they land (MeshFile.CoverMayLag); then Source is made again.
    public bool TakeOpenSources(bool coverMayLag = false)
    {
        if (VariantParentPath == null || !Source.IsResolvedVariant) return false;
        if (!(Source.Kit?.CoverLanded ?? false) && ShowsOpenSources()) return false;
        var before = Source;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lagged = MeshFile.CoverMayLag;
        MeshFile.CoverMayLag = coverMayLag;
        bool resolved;
        List<string> fromDocuments;
        try { resolved = ResolveAgain(out fromDocuments); }
        finally { MeshFile.CoverMayLag = lagged; }
        if (!resolved) return false;
        OpenSourceTakes++;
        Log.Info(fromDocuments.Count > 0
            ? $"{Name}: {string.Join(", ", fromDocuments)} as edited (unsaved) taken in{(Source.IsKit ? $", the kit composed again ({Source.Vertices.Count:N0} vertices, {clock.Elapsed.TotalMilliseconds:0} ms{(Source.Kit?.CoverPending == true ? ", the faces hidden under the items still being found" : "")})" : "")}"
            : $"{Name}: the files of {System.IO.Path.GetFileName(VariantParentPath)}{(KitItemPaths.Count > 0 ? " and the items" : "")} taken in again (no unsaved edits left)");
        return !ReferenceEquals(before, Source);
    }

    // An item as the editor has it (its own parts; null: its file).
    private MeshFile? ShownItem(string path)
    {
        var documents = DependencyDocuments();
        for (var i = 1; i < documents.Length; i++)
            if (MeshFile.SamePath(DependencyPath(i), path))
                return EditedSource(documents[i])?.Own();
        return null;
    }

    // Source again on the parent and items as they are shown now (the open documents' unsaved
    // edits, else the files); the variant's own parts as edited here. A parent or an item it no
    // longer fits: an error, logged, and what it showed is kept. fromDocuments: the files taken
    // from their documents.
    private bool ResolveAgain(out List<string> fromDocuments)
    {
        fromDocuments = [];
        var documents = DependencyDocuments();
        // What is taken now is what it was tried with (a failure isn't tried again each frame).
        var shownFrom = new MeshFile?[documents.Length];
        for (var i = 0; i < documents.Length; i++)
        {
            shownFrom[i] = EditedSource(documents[i]);
            if (shownFrom[i] != null) fromDocuments.Add(System.IO.Path.GetFileName(DependencyPath(i)));
        }
        _shownFrom = shownFrom;
        MeshFile parent;
        if (shownFrom.Length > 0 && shownFrom[0] is { } edited) parent = edited;
        else
        {
            try { parent = MeshFile.LoadShared(VariantParentPath!); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
            {
                Log.Error($"{Name}: parent {System.IO.Path.GetFileName(VariantParentPath)} doesn't read: {e.Message}");
                return false;
            }
        }
        var topology = Topology;
        var keptFile = ReferenceEquals(Source, _fileSource);
        var bones = Source.Bones;
        try
        {
            Source = Source.Rebase(parent, ShownItem);
            SourceError = null;
        }
        catch (InvalidDataException e)
        {
            SourceError = e.Message;
            Log.Error(e.Message);
            return false;
        }
        _parent = parent;
        if (keptFile) _fileSource = Source;
        SourceRevision++;
        RagdollRevision++;
        if (!ReferenceEquals(bones, Source.Bones)) RigRevision++;
        if (Source.IsKit)
        {
            // Another surface: its topology made again, the selection bound to it where it fits.
            _topology = null;
            _topologySource = null;
            return true;
        }
        _topology = topology;
        _topologySource = Source;
        return true;
    }

    private void ReresolveProps(string path)
    {
        var topology = Topology;
        var keptFile = ReferenceEquals(Source, _fileSource);
        try
        {
            Source = Source.ReresolveProps();
            SourceError = null;
        }
        catch (InvalidDataException e)
        {
            SourceError = e.Message;
            Log.Error(e.Message);
            return;
        }
        if (keptFile) _fileSource = Source;
        SourceRevision++;
        _topology = topology;
        _topologySource = Source;
        Log.Info($"{Name}: prop {System.IO.Path.GetFileName(path)} changed; the props read again");
    }

    // A clip's edits as edited (null: not edited here, the file's own).
    public AnimEdits? ClipEdits(string clip) => _clipEdits.TryGetValue(clip, out var edits) ? edits : null;

    // A clip's edits changed (the caller records the undo step first).
    public void SetClipEdits(string clip, AnimEdits edits)
    {
        var next = new Dictionary<string, AnimEdits>(_clipEdits) { [clip] = edits };
        _clipEdits = next;
        ClipEditsRevision++;
    }

    // A clip's loop flag as set here (null: not set here, the file's own).
    public bool? ClipLoop(string clip) => _clipLoops.TryGetValue(clip, out var loop) ? loop : null;

    // A clip's loop flag changed (the caller records the undo step first).
    public void SetClipLoop(string clip, bool loop)
    {
        _clipLoops = new Dictionary<string, bool>(_clipLoops) { [clip] = loop };
        ClipEditsRevision++;
    }

    // A clip's root_speed as set here (null: not set here, the file's own).
    public float? ClipRootSpeed(string clip) => _clipRootSpeeds.TryGetValue(clip, out var speed) ? speed : null;

    // A clip's root_speed changed (the caller records the undo step first).
    public void SetClipRootSpeed(string clip, float speed)
    {
        _clipRootSpeeds = new Dictionary<string, float>(_clipRootSpeeds) { [clip] = speed };
        ClipEditsRevision++;
    }

    // A clip's direction as set here: (false, _) not set here, the file's own.
    public (bool Set, AnimDirection? Direction) ClipDirection(string clip) =>
        _clipDirections.TryGetValue(clip, out var direction) ? (true, direction) : (false, null);

    // A clip's direction changed (the caller records the undo step first).
    public void SetClipDirection(string clip, AnimDirection? direction)
    {
        _clipDirections = new Dictionary<string, AnimDirection?>(_clipDirections) { [clip] = direction };
        ClipEditsRevision++;
    }

    // The document whose clips these are, which keeps their loop flags and saves them: this one,
    // or a variant's (a kit's, an item's) parent's (OpenParentDocument), up the parents to the
    // mesh that lists the clips. Null when a parent's document isn't in the project.
    public MeshDocument? ClipOwner()
    {
        var document = this;
        for (var depth = 0; depth < 8 && document.VariantParentPath != null; depth++)
        {
            var next = document.OpenParentDocument;
            if (next == null || next.IsDisposed || ReferenceEquals(next, document)) return null;
            document = next;
        }
        return document;
    }

    // The clips whose edits or loop flag differ from their files' (what a save writes), with the
    // text it writes: only the `edits` section and the header's `loop` change. A loop set off on
    // a file that doesn't say (taken as not looping) changes nothing.
    public List<(string Clip, string Path, string Text)> ChangedClipFiles()
    {
        var changed = new List<(string, string, string)>();
        // And a variant's layers not on disk yet (made, then every edit taken away: an empty one).
        var names = _clipEdits.Keys.Concat(_clipLoops.Keys).Concat(_clipRootSpeeds.Keys).Concat(_clipDirections.Keys).Concat(Source.IsResolvedVariant
            ? Source.Clips.Where(c => c.Base != null && !File.Exists(Source.ClipPath(c))).Select(c => c.Name) : []).Distinct();
        foreach (var name in names)
        {
            var reference = Source.Clips.FirstOrDefault(c => c.Name == name);
            if (reference == null) continue;
            // A variant writes its own clips' files only (a parent's are its document's to save).
            if (Source.IsResolvedVariant && !reference.Own) continue;
            var path = Source.ClipPath(reference);
            // A layer not on disk yet: a new file, the parent clip's fps and the edits.
            if (reference.Base is { } over && !File.Exists(path))
            {
                var fps = 30f;
                try { fps = AnimFile.Load(Source.ClipPath(over)).Fps; }
                catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException) { }
                changed.Add((name, path, AnimFile.LayerText(fps, _clipEdits.GetValueOrDefault(name) ?? AnimEdits.Empty)));
                continue;
            }
            var text = Utf8.GetString(StripBom(File.ReadAllBytes(path)));
            var file = AnimFile.Parse(text, path);
            var next = text;
            // A layer loops as its parent clip does: its file never gets a loop line.
            if (reference.Base == null && _clipLoops.TryGetValue(name, out var loop) && loop != (file.Loop == true))
                next = AnimFile.WithLoop(next, loop, path);
            if (reference.Base == null && _clipRootSpeeds.TryGetValue(name, out var speed) && MathF.Abs(speed - file.RootSpeed) > 1e-5f)
                next = AnimFile.WithRootSpeed(next, speed, path);
            if (reference.Base == null && _clipDirections.TryGetValue(name, out var direction) && direction != file.Direction)
                next = AnimFile.WithDirection(next, direction, path);
            if (_clipEdits.TryGetValue(name, out var edits) && !file.Edits.SameAs(edits))
                next = AnimFile.WithEdits(next, edits, path);
            if (!ReferenceEquals(next, text)) changed.Add((name, path, next));
        }
        return changed;
    }

    public static void RegisterDef()
    {
        RegisterShared();
        DocumentDef<MeshDocument>.Register(new DocumentDef
        {
            Type = Mesh.Type,
            Name = "Mesh",
            Aliases = ["NativeMesh"],      // the name .meta files written before it lost its prefix hold
            Extensions = [MeshFile.Extension],
            Factory = _ => new MeshDocument(),
            Prefetch = MeshFile.Prefetch,
            EditorFactory = document => new MeshEditor((MeshDocument)document),
            Icon = () => EditorAssets.Sprites.AssetIconMesh,
        });
        View3D.RegisterScriptVerbs();
    }


    // The file parsed and resolved (any thread); a variant that can't be resolved still imports
    // its own surface (its error listed).
    private static (MeshFile, List<MeshDiagnostic>) ReadFile(string path)
    {
        var mesh = MeshFile.LoadShared(path);
        var diagnostics = new List<MeshDiagnostic>(mesh.Diagnostics);
        try { mesh = MeshFile.Resolve(mesh); }
        catch (InvalidDataException e) { diagnostics.Add(new MeshDiagnostic(path, 0, 0, e.Message)); }
        return (mesh, diagnostics);
    }

    // The import of the resolved file (any thread): the export's geometry, each vertex's source
    // vertex, the diagnostics with the rig's.
    private MeshSourceImport ImportFile(MeshFile mesh, MeshPalette? palette, List<MeshDiagnostic> diagnostics)
    {
        var sources = new List<int>();
        var triangleFaces = new List<int>();
        var imported = MeshImporter.Import(mesh, palette, Name, diagnostics, sources, triangleFaces: triangleFaces);
        AddImportDiagnostics(mesh, diagnostics);
        return new MeshSourceImport { Mesh = imported, Sources = [.. sources], TriangleFaces = [.. triangleFaces], Source = mesh, Diagnostics = diagnostics };
    }

    // More of the import's diagnostics, from the resolved mesh (any thread; a rigged mesh's rig).
    protected virtual void AddImportDiagnostics(MeshFile mesh, List<MeshDiagnostic> diagnostics) { }

    // An import's diagnostics: logged when the last ones (the parse's at load) didn't have them.
    protected void TakeDiagnostics(IReadOnlyList<MeshDiagnostic> diagnostics)
    {
        var known = new HashSet<string>(Diagnostics.Select(d => d.ToString()));
        var logged = 0;
        foreach (var diagnostic in diagnostics)
        {
            if (known.Contains(diagnostic.ToString())) continue;
            if (logged++ < MaxLoggedDiagnostics) Log.Warning($"{diagnostic}");
        }
        if (logged > MaxLoggedDiagnostics)
            Log.Warning($"{Path}: {logged - MaxLoggedDiagnostics} more warnings");
        Diagnostics = diagnostics;
    }


    private void ReadSource()
    {
        VariantParentPath = null;
        KitItemPaths = [];
        _parent = null;
        _fileStamp = StampOf(Path);
        try
        {
            Take(MeshFile.LoadShared(Path));
        }
        catch (Exception e) when (e is KdlException or IOException or InvalidDataException)
        {
            SourceError = e.Message;
            Source = new MeshFile { File = Path };
            VariantParentPath ??= ParentPathOf(Path);
            _shownFrom = new MeshFile?[DependencyCount];
            _fileStamp = default;
        }
        _fileSource = Source;
        // The files are what they are now: their own edits and loop flags again.
        _clipEdits = [];
        _clipLoops = [];
        _clipRootSpeeds = [];
        _clipDirections = [];
        ClipEditsRevision++;
        SourceRevision++;
    }

    // Source from its text parsed, resolved on the files alone (TakeOpenSources takes the open
    // documents' edits in). Throws InvalidDataException when it doesn't resolve.
    private void Take(MeshFile parsed)
    {
        _parent = null;
        VariantParentPath = parsed.ParentPath;
        KitItemPaths = [.. parsed.ItemPaths];
        _shownFrom = new MeshFile?[DependencyCount];
        // A kit as the editor shows it: the body's faces under its items kept, shown while
        // those items are hidden (MeshFile.Kit.cs, "The editor's composition").
        Source = MeshFile.Resolve(parsed.IsKit ? parsed.KeepingCovered() : parsed);
        _parent = Source.ParentMesh;
        SourceError = null;
    }

    // The parent a .mesh names (null: none, or text that isn't KDL).
    public static string? ParentPathOf(string path)
    {
        try
        {
            var document = KdlDocument.Parse(Utf8.GetString(StripBom(File.ReadAllBytes(path))), path);
            return document.Node("parent") is { ArgCount: 1 } node ? MeshFile.ResolvePath(path, node.GetString(0)) : null;
        }
        catch (Exception e) when (e is KdlException or IOException) { return null; }
    }

    internal static ReadOnlySpan<byte> StripBom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes.AsSpan(3) : bytes;

    public override void Save(StreamWriter writer) => writer.Write(Source.Write());

    // The changed clips' edits first (their files), then the .mesh: its own bytes again when
    // Source is still the one read (only clips edited), else Source's text.
    protected override void Save(Stream stream)
    {
        TakeUnseenChange();
        foreach (var (clip, path, text) in ChangedClipFiles())
        {
            if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } folder) Directory.CreateDirectory(folder);
            File.WriteAllBytes(path, Utf8.GetBytes(text));
            Log.Info($"{Name}: saved clip `{clip}` ({path})");
        }
        if (ReferenceEquals(Source, _fileSource) && File.Exists(Path))
        {
            var bytes = File.ReadAllBytes(Path);
            stream.Write(bytes, 0, bytes.Length);
            return;
        }
        // A variant (a kit) whose surface is as read: the file's own text with only its ragdoll
        // overrides', own clips', props' and effects' blocks rewritten, whichever changed.
        if (_fileSource != null && Source.SameButVariantBlocks(_fileSource) && File.Exists(Path))
        {
            var file = File.ReadAllBytes(Path);
            var body = StripBom(file);
            if (body.Length != file.Length) stream.Write(file, 0, file.Length - body.Length);
            var text = Utf8.GetString(body);
            if (!ReferenceEquals(Source.OwnRagdoll, _fileSource.OwnRagdoll)) text = MeshFile.WithRagdollText(text, Source.OwnRagdoll, Path);
            if (!ReferenceEquals(Source.OwnClips, _fileSource.OwnClips)) text = MeshFile.WithClipsText(text, Source.OwnClips, Path);
            if (!ReferenceEquals(Source.Props, _fileSource.Props)) text = MeshFile.WithPropsText(text, Source.Props, Path);
            if (!ReferenceEquals(Source.Effects, _fileSource.Effects)) text = MeshFile.WithEffectsText(text, Source.Effects, Path);
            var bytes = Utf8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            _fileSource = Source;
            return;
        }
        // Only the ragdoll or the effects changed: the file's own text with only those blocks rewritten.
        if (_fileSource != null && Source.SameButRagdoll(_fileSource) && File.Exists(Path))
        {
            var file = File.ReadAllBytes(Path);
            var body = StripBom(file);
            if (body.Length != file.Length) stream.Write(file, 0, file.Length - body.Length);
            var text = Utf8.GetString(body);
            if (!ReferenceEquals(Source.OwnRagdoll, _fileSource.OwnRagdoll)) text = MeshFile.WithRagdollText(text, Source.OwnRagdoll, Path);
            if (!ReferenceEquals(Source.Effects, _fileSource.Effects)) text = MeshFile.WithEffectsText(text, Source.Effects, Path);
            var bytes = Utf8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
            _fileSource = Source;
            return;
        }
        base.Save(stream);
        _fileSource = Source;
    }

    // The palette's .palette file: its change re-exports the mesh (gradient slots may move); the
    // clips' .anim files: a change (a converter run, a save of their edits) re-bakes them.
    // A variant's parent .mesh too (its clips are among Source's), and a kit's items.
    public override IEnumerable<string> SourceDependencies =>
        [.. FindPaletteDocument(Source.Palette) is { } palette ? [palette.Path] : (string[])[], .. Source.AllClipFiles(),
         .. VariantParentPath is { } parent ? [parent] : (string[])[], .. KitItemPaths];


    public override void GetDependencies(List<(AssetType Type, string Name)> dependencies)
    {
        if (Source.Palette.Length > 0)
            dependencies.Add((AssetType.Texture, Source.Palette));
    }

    public override void GetReferences(List<Document> references)
    {
        if (FindPaletteDocument(Source.Palette) is { } palette)
            references.Add(palette);
    }


    public static MeshPalette? ResolvePalette(string name, string file, List<MeshDiagnostic> diagnostics)
    {
        if (name.Length == 0) return null;
        // A palette document not loaded yet (the project loads documents in no set order) is read
        // from its file.
        var palette = Palettes != null ? Palettes(name)
            : FindPaletteDocument(name) is not { } document ? null
            : document.Loaded && document.Size > 0 ? MeshPalette.FromDocument(document)
            : MeshPalette.Load(document.Path, document.Name);
        if (palette == null)
            diagnostics.Add(new MeshDiagnostic(file, 0, 0, $"no palette `{name}` in the project (a .palette source); the mesh has no colour"));
        return palette;
    }

    // The .palette file a palette name reads (a piece's dependency), null when unknown.
    public static string? PaletteSourcePath(string name) => FindPaletteDocument(name)?.Path;

    internal static MeshPaletteDocument? FindPaletteDocument(string name)
    {
        if (name.Length == 0) return null;
        foreach (var document in Project.Documents)
            if (document is MeshPaletteDocument palette && palette.Name == name)
                return palette;
        return null;
    }

    protected void LogDiagnostics()
    {
        if (SourceError != null)
        {
            Log.Error(SourceError);
            return;
        }
        for (var i = 0; i < Diagnostics.Count && i < MaxLoggedDiagnostics; i++)
            Log.Warning($"{Diagnostics[i]}");
        if (Diagnostics.Count > MaxLoggedDiagnostics)
            Log.Warning($"{Path}: {Diagnostics.Count - MaxLoggedDiagnostics} more warnings");
    }


    // More DETAILS (a rigged mesh's: its weights, the variant's overrides or New variant).
    protected virtual void DetailsInspectorRowsUI() { }

    // The mesh editor's DETAILS, folded at first: what its outliner doesn't show (the sockets,
    // bones, props, clips and warnings are there): the source's vertex and face counts first.
    // body: a variant's Body switch in words (MeshEditor.Body.cs), a row when given.
    internal void DetailsInspectorUI(string? body = null)
    {
        using (EditorInspector.BeginSection("DETAILS", defaultCollapsed: true))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var style = EditorStyle.Text.Primary;
            using (EditorInspector.BeginProperty("Vertices")) UI.Text($"{Source.Vertices.Count:N0}", style);
            using (EditorInspector.BeginProperty("Faces")) UI.Text($"{Source.FaceCount:N0}", style);
            using (EditorInspector.BeginProperty("Palette")) UI.Text(Source.Palette.Length > 0 ? Source.Palette : "none", style);
            using (EditorInspector.BeginProperty("Sharp edges")) UI.Text($"{Source.SharpEdges.Count:N0}", style);
            using (EditorInspector.BeginProperty("Smooth angle")) UI.Text(SmoothAngleText(Source), style);
            if (!string.IsNullOrEmpty(body))
                using (EditorInspector.BeginProperty("Body")) UI.Text(body, style with { Overflow = TextOverflow.Wrap });
            DetailsInspectorRowsUI();
            StatisticsRowsUI("Export vertices");
        }
    }


    // The angle edges are sharp by at import (docs/MeshFormat.md "Normals"): the file's
    // `smooth_angle`, else a variant's parent's, else the default; 180 is by marked edges only.
    internal static string SmoothAngleText(MeshFile source)
    {
        var angle = source.EffectiveSmoothAngle;
        var text = FormattableString.Invariant($"{angle:0.##}\u00b0");
        if (angle >= 180f) text += " (marked edges only)";
        if (source.SmoothAngle != null) return text;
        if (source.ParentMesh?.SmoothAngle != null) return text + " (the parent's)";
        // None set: faces written smooth=#true have no angle (MeshFile.MarkedSmoothAngle).
        return text + " (default; none on smooth=#true faces)";
    }

    // Errors, warnings and what the file and its export are waiting for.
    private void StatusRowsUI()
    {
        var style = EditorStyle.Text.Primary;
        var errorStyle = style with { Color = EditorStyle.ErrorColor, Overflow = TextOverflow.Wrap };
        var warningStyle = EditorStyle.Text.Secondary with { Overflow = TextOverflow.Wrap };
        if (SourceError != null)
            using (EditorInspector.BeginProperty("Error")) UI.Text(SourceError, errorStyle);
        if (RigError != null)
            using (EditorInspector.BeginProperty("Rig error")) UI.Text(RigError, errorStyle);
        if (ImportError != null && ImportError != SourceError && ImportError != RigError)
            using (EditorInspector.BeginProperty("Export error")) UI.Text(ImportError, errorStyle);
        if (EntityError != null)
            using (EditorInspector.BeginProperty("Entity error")) UI.Text(EntityError, errorStyle);
        if (Diagnostics.Count > 0)
        {
            using (EditorInspector.BeginProperty("Warnings")) UI.Text($"{Diagnostics.Count}", style);
            for (var i = 0; i < Diagnostics.Count && i < 3; i++)
            {
                var d = Diagnostics[i];
                using (EditorInspector.BeginProperty(d.Where(Source.File))) UI.Text(d.Message, warningStyle);
            }
        }
        var status = new List<string>(3);
        if (IsModified) status.Add("unsaved changes");
        if (OutsideNote.Length > 0) status.Add(OutsideNote);
        if (!ShouldExport) status.Add("not exported");
        else if (IsQueuedForExport) status.Add("exporting");
        if (status.Count > 0)
            using (EditorInspector.BeginProperty("Status")) UI.Text(string.Join(", ", status), style);
    }

    private void CountRowsUI()
    {
        var style = EditorStyle.Text.Primary;
        var source = Source;
        using (EditorInspector.BeginProperty("Vertices")) UI.Text($"{source.Vertices.Count:N0}", style);
        using (EditorInspector.BeginProperty("Faces")) UI.Text($"{source.FaceCount:N0}", style);
        if (source.SharpEdges.Count > 0)
            using (EditorInspector.BeginProperty("Sharp edges")) UI.Text($"{source.SharpEdges.Count:N0}", style);
        if (source.Items == null)
            using (EditorInspector.BeginProperty("Smooth angle")) UI.Text(SmoothAngleText(source), style);
        if (ImportedBounds is { } bounds)
        {
            var size = bounds.Max - bounds.Min;
            using (EditorInspector.BeginProperty("Size")) UI.Text($"{size.X:0.###} x {size.Y:0.###} x {size.Z:0.###}", style);
        }
        using (EditorInspector.BeginProperty("Palette")) UI.Text(source.Palette.Length > 0 ? source.Palette : "none", style);
        if (VariantParentPath is { } parent)
            using (EditorInspector.BeginProperty("Variant of"))
                UI.Text(System.IO.Path.GetFileNameWithoutExtension(parent) + (source.IsResolvedVariant ? "" : " (not found)"), style);
        if (KitItemPaths.Count > 0)
            using (EditorInspector.BeginProperty("Wears"))
                UI.Text(string.Join(", ", KitItemPaths.Select(System.IO.Path.GetFileNameWithoutExtension)), style with { Overflow = TextOverflow.Wrap });
        if (source.Sockets.Count > 0)
            using (EditorInspector.BeginProperty("Sockets")) UI.Text($"{source.Sockets.Count}", style);
        if (source.IsRigged)
        {
            var deform = 0;
            foreach (var bone in source.Bones)
                if (bone.Deform) deform++;
            using (EditorInspector.BeginProperty("Bones")) UI.Text(deform == source.Bones.Count ? $"{source.Bones.Count}" : $"{source.Bones.Count} ({deform} deform)", style);
            if (Rig is { } rig)
            {
                using (EditorInspector.BeginProperty("Max influences")) UI.Text($"{rig.MaxInfluences}", style);
                if (rig.UnweightedVertices > 0)
                    using (EditorInspector.BeginProperty("Unweighted")) UI.Text($"{rig.UnweightedVertices:N0}", style);
            }
            using (EditorInspector.BeginProperty("Clips")) UI.Text($"{source.Clips.Count}", style);
        }
        if (source.PropBindings.Count > 0)
            using (EditorInspector.BeginProperty("Props")) UI.Text($"{source.PropBindings.Count}", style);
        if (source.Ragdoll is { } ragdoll)
        {
            var overrides = source.RagdollOverrides?.Bodies.Count ?? 0;
            using (EditorInspector.BeginProperty("Ragdoll"))
                UI.Text($"{ragdoll.Bodies.Count} bodies" + (overrides > 0 ? $", {overrides} overridden" : ""), style);
        }
        if (Entity is { } entity)
            using (EditorInspector.BeginProperty("Entity"))
                UI.Text((entity.Kind.Length > 0 ? entity.Kind : "(no kind)") + (entity.Boxes.Count == 1 ? ", 1 box" : $", {entity.Boxes.Count} boxes"), style);
    }
}
