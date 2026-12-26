//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Collections.Concurrent;

namespace NoZ.Editor;

public static class Project
{
    private static readonly List<Document> _documents = [];
    private static readonly List<string> _sourcePaths = [];
    private static readonly List<FileSystemWatcher> _watchers = [];
    private static string _outputPath = "";
    private static bool _initialized;

    private static readonly Queue<Document> _exportQueue = [];
    private static readonly Queue<Document> _exportDeferred = [];
    // The editor's startup: the exports found stale when the project loaded that run on the
    // editor thread, a few each frame once the editor is up (UpdateExports) rather than all
    // before its first frame. A document asked for again (QueueExport) moves to the export
    // queue, so a caller that exports and reads the result in place still can.
    private static readonly List<Document> _startupExports = [];
    private const double StartupExportBudgetMs = 8;
    private static readonly ConcurrentQueue<string> _watcherQueue = [];
    private static readonly ConcurrentQueue<string> _reloadQueue = [];
    private static bool _watching;
    private static bool _backgroundStartup;

    public static string Path { get; private set; } = "";
    // The project's settings (its editor.cfg): set with the project, before anything of it is read.
    public static EditorConfig Config { get; internal set; } = null!;
    // The editor holds saves back (an automated run saves only when told to: EditorAutomation).
    public static Func<bool>? BlocksSave { get; set; }
    public static bool IsInitialized => _initialized;
    // The editor's load (LoadAll(backgroundImports: true)): a document may finish its load's
    // pure work on a worker and apply it on the editor thread (MainThread.Post);
    // a headless import loads everything in place.
    public static bool LoadsInBackground => _backgroundStartup;
    // The command-line import (ImportAll): a document's load does no work only its export uses (a
    // mesh's import of its source); the export makes it for what is stale, and anything that asks
    // gets it on demand. Nothing else is read from a load there, so a no-op import only parses.
    public static bool DefersLoadImports { get; private set; }
    private static ImportReport? _report;       // ImportAll's, while it runs

    // The asset type's name as the export lines and the import's times show it ("mesh").
    private static string DocumentKind(Document doc) =>
        (Asset.GetDef(doc.Def.Type)?.Name ?? doc.Def.Type.ToString()).ToLowerInvariant();
    public static IReadOnlyList<Document> Documents => _documents;
    public static IEnumerable<Document> AssetDocuments => _documents.SelectMany(d => d.ExportedAssets);
    public static int Count => _documents.Count;
    public static Document GetAt(int index) => _documents[index];
    public static IReadOnlyList<string> SourcePaths => _sourcePaths;
    public static string OutputPath => _outputPath;
    public static IEnumerable<DocumentDef> DocumentDefs =>
        _defsByExtension.Values.SelectMany(defs => defs).Distinct();

    public static IEnumerable<Document> SelectedDocuments =>
        _documents.Where(d => d.IsSelected);

    public delegate void DocumentAddedDelegate(Document doc);

    public static event DocumentAddedDelegate? DocumentAdded;
    public static event DocumentAddedDelegate? DocumentRemoved;
    public static event Action<Document, string>? DocumentRenamed;
    public static event Action<Document>? OnExported;

    public static void NotifyDocumentAdded(Document doc) => DocumentAdded?.Invoke(doc);

    private static readonly Dictionary<AssetType, DocumentDef> _defsByType = new();
    private static readonly Dictionary<string, List<DocumentDef>> _defsByExtension = new();

    public static void Init(
        string projectPath,
        EditorConfig config,
        Action? registerDocumentTypes = null)
    {
        BeginInit(projectPath, config, registerDocumentTypes);
        FinishInit();
    }

    // The project's sources found and their types resolved (files read: the prefetch, the
    // types' Claims) on a worker; FinishInit, on the editor thread once IsDiscovering is false,
    // makes their documents. The editor's start (EditorApplication.UpdateLoad) draws frames
    // between the two; a headless import calls Init, which waits.
    private static Task<List<(string Path, DocumentDef Def)>>? _discovery;

    public static bool IsDiscovering => _discovery is { IsCompleted: false };

    public static void BeginInit(
        string projectPath,
        EditorConfig config,
        Action? registerDocumentTypes = null)
    {
        Config = config;
        Application.RegisterAssetTypes();

        Path = projectPath.Replace('\\', '/');
        _sourcePaths.Clear();
        _sourcePaths.AddRange(config.SourcePaths.Select(p => CombinePath(projectPath, p)));
        _outputPath = CombinePath(projectPath, config.OutputPath);

        Log.Info($"DocumentOutputPath: {_outputPath}");
        foreach (var path in _sourcePaths)
            Log.Info($"DocumentSourcePath: {path}");

        Directory.CreateDirectory(_outputPath);

        RegisterDefs(config, registerDocumentTypes);

        // The defs are only read from here on (until Shutdown), so the worker may resolve.
        var sourcePaths = _sourcePaths.ToArray();
        var early = _earlyPrefetch;
        var earlyMatches = _earlyPrefetchPath == Path;
        _earlyPrefetch = null;
        _earlyPrefetchPath = null;
        _discovery = Task.Run(() => DiscoverDocuments(sourcePaths, early, earlyMatches));
    }

    public static void FinishInit()
    {
        if (_discovery == null) return;
        var found = _discovery.GetAwaiter().GetResult();
        _discovery = null;
        foreach (var (filePath, def) in found)
        {
            var name = MakeCanonicalName(filePath);
            if (Find(def.Type, name) != null) continue;
            Create(filePath, def);
        }
    }

    private static void RegisterDefs(EditorConfig config, Action? registerDocumentTypes)
    {
        BinDocument.ExtraExtensions = config.BinExtensions;
        _defsByType.Clear();
        _defsByExtension.Clear();
        ShaderDocument.RegisterDef();
        SoundDocument.RegisterDef();
        SpriteDocument.RegisterDef();
        SpriteInstanceDocument.RegisterDef();
        GenerationConfig.RegisterDef();
        FontDocument.RegisterDef();
        SkeletonDocument.RegisterDef();
        AnimationDocument.RegisterDef();
        VfxDocument.RegisterDef();
        BinDocument.RegisterDef();
        BundleDocument.RegisterDef();
        PaletteDocument.RegisterDef();
        SceneDocument.RegisterDef();

        registerDocumentTypes?.Invoke();
    }

    // The editor's head start (EditorApplication.Run): the project's sources parsed into the
    // types' caches (DocumentDef.Prefetch) on workers while the editor creates its window and
    // graphics device. Only caches are warmed, so a file changed meanwhile is read again when
    // its document loads; Init waits for the work and then doesn't prefetch again.
    private static Task? _earlyPrefetch;
    private static string? _earlyPrefetchPath;

    public static void BeginPrefetch(string projectPath, Action? registerDocumentTypes)
    {
        var props = PropertySet.LoadFile(System.IO.Path.Combine(projectPath, "editor.cfg"));
        if (props == null) return;
        var config = new EditorConfig(props);
        RegisterDefs(config, registerDocumentTypes);
        var sources = EnumerateSources(config.SourcePaths.Select(p => CombinePath(projectPath, p)));
        var work = PrefetchWork(sources);
        _earlyPrefetchPath = projectPath.Replace('\\', '/');
        _earlyPrefetch = Task.Run(() => RunPrefetch(work));
    }

    // Headless counterpart of EditorApplication.LoadProject: loads every document,
    // exports it, packs the atlas and writes the manifests, then shuts down.
    // report: what it did and how long each part took (ImportReport), filled as it goes.
    public static ImportReport ImportAll(string projectPath, EditorConfig config, Action? registerDocumentTypes = null, ImportReport? report = null)
    {
        // ProjectImport.Run holds it already.
        using var own = ImportLock == null ? NoZ.Editor.ImportLock.Wait(System.IO.Path.Combine(projectPath, config.OutputPath), out _) : null;
        if (own != null) ImportLock = own;
        report ??= new ImportReport();
        _report = report;
        DefersLoadImports = true;
        var listener = Log.Listener;
        Log.Listener = (level, message) =>
        {
            if (level == LogLevel.Error) Interlocked.Increment(ref report.Errors);
            listener?.Invoke(level, message);
        };
        try
        {
            using (report.Phase("init and discovery"))
            {
                CollectionManager.Init(config);
                Init(projectPath, config, registerDocumentTypes);
                PaletteManager.Init();
            }
            using (report.Phase("load"))
                LoadAll();
            using (report.Phase("post-load"))
            {
                PaletteManager.DiscoverPalettes();
                AtlasManager.Init();
                PostLoad();
            }

            using (report.Phase("export"))
            {
                foreach (var doc in _documents)
                    QueueExport(doc);
                UpdateExports();
            }

            using (report.Phase("atlas"))
            {
                AtlasManager.Update();
                AtlasManager.ExportIfNeeded();
            }
            using (report.Phase("manifest"))
                AssetManifest.Generate(config, force: true);
            using (report.Phase("left over"))
                DeleteLeftOver();
            using (report.Phase("check"))
                report.StillStale = CountStaleExports();

            AtlasManager.Shutdown();
            PaletteManager.Shutdown();
            Shutdown();
            report.Completed = true;
        }
        finally
        {
            DefersLoadImports = false;
            Log.Listener = listener;
            _report = null;
            if (own != null) ImportLock = null;
        }
        return report;
    }

    // What the importer wrote and no document exports any more. Not while a source folder is missing
    // or empty (a submodule that isn't checked out): its documents are then unknown, not gone.
    private static void DeleteLeftOver()
    {
        foreach (var source in _sourcePaths)
            if (!Directory.Exists(source) || !Directory.EnumerateFileSystemEntries(source).Any()) return;
        var exported = _documents.Where(d => d.AssetOwner == d && d.ShouldExport).Select(GetTargetPath);
        var kinds = _defsByType.Values.Select(TargetFolder).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deleted = WrittenAssets.DeleteLeftOver(_outputPath, exported, kinds);
        if (deleted.Count > 0) Log.Info($"Deleted {deleted.Count} asset(s) that no source exports any more: {string.Join(", ", deleted)}");
    }

    public static void InitExports()
    {
        if (_backgroundStartup) _watching = true;
        foreach (var doc in _documents)
            QueueExport(doc);

        if (_backgroundStartup)
        {
            foreach (var doc in _exportQueue)
                if (doc is not IBackgroundImportDocument { BackgroundImportEnabled: true })
                    _startupExports.Add(doc);
            if (_startupExports.Count > 0)
            {
                var background = _exportQueue.Where(d => !_startupExports.Contains(d)).ToArray();
                _exportQueue.Clear();
                foreach (var doc in background) _exportQueue.Enqueue(doc);
                Log.Info($"Editor: {_startupExports.Count} stale asset(s) export after the editor opens");
            }
        }

        UpdateExports();

        foreach (var sourcePath in _sourcePaths)
            if (Directory.Exists(sourcePath))
                StartWatching(sourcePath);

        _watching = true;
    }

    public static void Shutdown()
    {
        StopWatching();
        // A load still finding its documents is left to end on its own (nothing waits on it).
        _discovery = null;
        _loadCursor = _loadPhase = _postLoadCursor = 0;
        _watching = false;
        _backgroundStartup = false;
        BackgroundImports.Shutdown();
        ReleaseOutput();
        _outputWaitSaid = false;
        _outputWaitSince = _outputNextTry = 0;
        OutputRefused = false;
        _manifestWaits = false;
        _exportQueue.Clear();
        _exportDeferred.Clear();
        _startupExports.Clear();
        _watcherQueue.Clear();
        _reloadQueue.Clear();
        DocumentNotes.Clear();

        _initialized = false;
        _documents.Clear();
        _sourcePaths.Clear();
        _defsByType.Clear();
        _defsByExtension.Clear();
    }

    public static void RegisterDef(DocumentDef def)
    {
        _defsByType[def.Type] = def;
        foreach (var ext in def.Extensions)
        {
            if (!_defsByExtension.TryGetValue(ext, out var list))
                _defsByExtension[ext] = list = [];
            list.Add(def);
        }
    }

    public static DocumentDef? GetDef(AssetType type)
    {
        return _defsByType.TryGetValue(type, out var def) ? def : null;
    }

    public static DocumentDef? GetDef(string ext)
    {
        ext = ext.ToLowerInvariant();
        if (!ext.StartsWith('.'))
            ext = "." + ext;
        return _defsByExtension.TryGetValue(ext, out var list) && list.Count > 0 ? list[0] : null;
    }

    public static IReadOnlyList<DocumentDef>? GetDefs(string ext)
    {
        ext = ext.ToLowerInvariant();
        if (!ext.StartsWith('.'))
            ext = "." + ext;
        return _defsByExtension.TryGetValue(ext, out var list) ? list : null;
    }

    private static bool IsAuxiliaryFile(string path)
    {
        if (GetCompanionParentPath(path) != null) return true;
        var filename = System.IO.Path.GetFileName(path);
        foreach (var def in _defsByType.Values)
        {
            if (def.AuxiliaryExtensions == null) continue;
            foreach (var auxExt in def.AuxiliaryExtensions)
            {
                if (filename.EndsWith(auxExt, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static string? GetAuxiliaryParentPath(string path)
    {
        if (GetCompanionParentPath(path) is { } parent) return parent;
        var dir = GetDirectory(path);
        var filename = System.IO.Path.GetFileName(path);
        foreach (var def in _defsByType.Values)
        {
            if (def.AuxiliaryExtensions == null) continue;
            foreach (var auxExt in def.AuxiliaryExtensions)
            {
                if (!filename.EndsWith(auxExt, StringComparison.OrdinalIgnoreCase)) continue;
                var stem = filename[..^auxExt.Length];
                foreach (var primaryExt in def.Extensions)
                {
                    var candidate = CombinePath(dir, stem + primaryExt);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }
        }
        return null;
    }

    private static string? GetCompanionParentPath(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        foreach (var def in _defsByExtension.Values.SelectMany(defs => defs).Distinct())
        {
            if (def.CompanionExtensions?.Contains(ext, StringComparer.OrdinalIgnoreCase) != true) continue;
            foreach (var primary in def.Extensions)
            {
                var candidate = System.IO.Path.ChangeExtension(path, primary);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    public static DocumentDef? ResolveDef(string path)
    {
        if (OutsideFile.IsKept(path)) return null;
        var ext = System.IO.Path.GetExtension(path);
        var defs = GetDefs(ext);
        if (defs == null || defs.Count == 0)
            return null;
        if (defs.Count == 1)
            return defs[0].Claims == null || ClaimsSafely(defs[0], path) ? defs[0] : null;

        var metaPath = path + ".meta";
        if (File.Exists(metaPath))
        {
            var meta = PropertySet.LoadFile(metaPath);
            var docType = meta?.GetString("editor", "document_type", "");
            if (!string.IsNullOrEmpty(docType))
            {
                foreach (var def in defs)
                {
                    if (string.Equals(def.Name, docType, StringComparison.OrdinalIgnoreCase) ||
                        def.Aliases.Any(alias => string.Equals(alias, docType, StringComparison.OrdinalIgnoreCase)))
                        return def;
                }
            }
        }

        // The first type that claims the source; none claiming means it is no document.
        foreach (var def in defs)
            if (def.Claims == null || ClaimsSafely(def, path))
                return def;
        return null;
    }

    private static bool ClaimsSafely(DocumentDef def, string path)
    {
        try { return def.Claims!(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"{path}: {e.Message}");
            return false;
        }
    }

    public static Document? Create(string path) => ResolveDef(path) is { } def ? Create(path, def) : null;

    private static Document Create(string path, DocumentDef def)
    {
        var normalizedPath = path.Replace('\\', '/');
        var doc = def.Factory(normalizedPath);
        doc.Def = def;
        doc.Path = normalizedPath;
        doc.Name = MakeCanonicalName(path);
        doc.Bounds = new Rect(-0.5f, -0.5f, 1f, 1f);
        _documents.Add(doc);
        return doc;
    }

    private static string GenerateUniqueName(AssetType assetType, string baseName)
    {
        var name = baseName;
        var index = 1;
        while (Find(assetType, name) != null)
        {
            name = $"{baseName}{index:D3}";
            index++;
        }
        return name;
    }

    public static Document? New(AssetType assetType, string extension, string? name, System.Numerics.Vector2? position = null) =>
        New(assetType, extension, name, (Stream stream) => {}, position);

    public static Document? New(AssetType assetType, string extension, string? name, Action<StreamWriter> writeContent, System.Numerics.Vector2? position = null) =>
        New(assetType, extension, name, stream =>
        {
            using var sw = new StreamWriter(stream);
            writeContent(sw);
            sw.Flush();
        }, position);

    public static Document? New(AssetType assetType, string extension, string? name, Action<Stream> writeContent, System.Numerics.Vector2? position = null)
    {
        if (_sourcePaths.Count == 0)
            return null;

        var typeName = (Asset.GetDef(assetType)?.Name ?? GetDef(assetType)?.Name ?? assetType.ToString()).ToLowerInvariant();
        name = name ?? MakeCanonicalName($"new_{typeName}");
        name = GenerateUniqueName(assetType, name);

        var canonicalName = MakeCanonicalName(name);
        if (Find(assetType, canonicalName) != null)
            return null;
        var path = CombinePath(CombinePath(_sourcePaths[0], GetDef(assetType)?.Folder ?? typeName), canonicalName + extension);
        if (File.Exists(path))
            return null;
        if (GetDef(extension)?.CompanionExtensions?.Any(ext => File.Exists(System.IO.Path.ChangeExtension(path, ext))) == true)
            return null;

        var directory = GetDirectory(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        using var ms = new MemoryStream();
        writeContent?.Invoke(ms);
        File.WriteAllBytes(path, ms.ToArray());

        // Several document types can share an extension (.mesh: static or rigged).
        // Resolve the newly created file as the type the user actually chose.
        if (GetDefs(extension) is { Count: > 1 } && GetDef(assetType) is { } selectedDef)
        {
            var metadata = new PropertySet();
            metadata.SetString("editor", "document_type", selectedDef.Name);
            metadata.Save(path + ".meta");
        }
        var doc = Create(path);
        if (doc == null) return null;

        doc.Loaded = true;
        var background = _watching && doc is IBackgroundImportDocument { BackgroundImportEnabled: true };
        if (background)
        {
            var importer = (IBackgroundImportDocument)doc;
            try { importer.TryLoadCached(); }
            catch (Exception error) { importer.ReportImportError(error); }
        }
        else doc.LoadFromDisk();
        doc.LoadMetadata();

        if (position.HasValue)
        {
            doc.Position = position.Value;
            doc.IncrementVersion();
        }
        else if (DocumentLayout.PlaceNew(doc))
        {
            // A document the person made: where it was put is its place, saved with it.
            doc.PlacedAt = null;
            doc.IncrementVersion();
        }

        if (_initialized)
        {
            doc.PostLoad();
            doc.PostLoaded = true;
        }

        if (background) QueueExport(doc, force: true);
        DocumentAdded?.Invoke(doc);

        AssetManifest.IsModified = true;

        return doc;
    }

    public static Document? Find(AssetType type, string name)
    {
        if (string.IsNullOrEmpty(name)) return null;

        foreach (var doc in _documents)
        {
            if ((type == default || doc.Def.Type == type) && doc.Name == name)
                return doc;
        }
        var separator = name.IndexOf('/');
        if (separator > 0)
        {
            var owner = _documents.FirstOrDefault(d => (type == default || d.Def.Type == type) && d.Name == name[..separator]);
            return owner?.ExportedAssets.FirstOrDefault(d => d.Name == name);
        }
        return null;
    }

    public static T? Find<T>(string name) where T : Document
        => Find(DocumentDef<T>.Def.Type, name) as T;

    public static void LoadAll(bool backgroundImports = false)
    {
        BeginLoadAll(backgroundImports);
        LoadSome(double.PositiveInfinity);
    }

    // LoadAll a slice at a time (the editor's start: a slice a frame, so the window keeps
    // reading its messages): BeginLoadAll, then LoadSome until it says it is done.
    private static int _loadCursor;
    private static int _loadPhase;

    public static void BeginLoadAll(bool backgroundImports)
    {
        _backgroundStartup = backgroundImports;
        _loadCursor = 0;
        _loadPhase = 0;
    }

    public static bool LoadSome(double budgetMs)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        bool OverBudget() => System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= budgetMs;

        while (_loadPhase == 0)
        {
            if (_loadCursor >= _documents.Count) { _loadPhase = 1; _loadCursor = 0; break; }
            if (OverBudget()) return false;
            LoadOne(_documents[_loadCursor++]);
        }

        // Load metadata after Load() so DiscoverFiles() has resolved the correct Path
        // (e.g. cheese.png -> cheese.sprite) before we read the .meta file.
        while (_loadPhase == 1)
        {
            if (_loadCursor >= _documents.Count) { _loadPhase = 2; break; }
            if (OverBudget()) return false;
            _documents[_loadCursor++].LoadMetadata();
        }

        // A document with no position, or on top of another of its collection, takes the
        // nearest free cell (DocumentLayout), not saved (Document.PlacedAt).
        if (_loadPhase == 2)
        {
            DocumentLayout.PlaceAtLoad(_documents);
            _loadPhase = 3;
        }
        return true;
    }

    private static void LoadOne(Document doc)
    {
        if (doc.Loaded) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        doc.Loaded = true;
        if (_backgroundStartup && doc is IBackgroundImportDocument { BackgroundImportEnabled: true } importer)
        {
            try
            {
                if (!importer.TryLoadCached()) QueueExport(doc, force: true);
            }
            catch (Exception error)
            {
                importer.ReportImportError(error);
                QueueExport(doc, force: true);
            }
        }
        else doc.LoadFromDisk();
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _report?.Loads.Add((DocumentKind(doc), doc.Name, elapsed));
        if (elapsed > 500)
            Log.Info($"Loaded {doc.Name} in {elapsed:0} ms");
        else
            StartupTimeline.Detail("loading", doc.Name, started);
    }

    internal static void PostLoad() => PostLoadSome(double.PositiveInfinity);

    // PostLoad a slice at a time; the project is initialized once it says it is done.
    private static int _postLoadCursor;

    internal static bool PostLoadSome(double budgetMs)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        for (; _postLoadCursor < _documents.Count; _postLoadCursor++)
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= budgetMs)
                return false;
            var doc = _documents[_postLoadCursor];
            if (doc.Loaded && !doc.PostLoaded)
            {
                var t = System.Diagnostics.Stopwatch.GetTimestamp();
                doc.PostLoaded = true;
                doc.PostLoad();
                StartupTimeline.Detail("post-loading", doc.Name, t);
            }
        }

        _postLoadCursor = 0;
        _initialized = true;
        return true;
    }

    private static void OnDocumentExported(Document doc, bool imported = false)
    {
        if (!_initialized)
            return;

        if (!doc.Loaded)
        {
            try
            {
                doc.Loaded = true;
                if (!imported) doc.LoadFromDisk();
                doc.LoadMetadata();
                DocumentLayout.PlaceNew(doc);
                doc.PostLoad();
                doc.PostLoaded = true;
            }
            catch (Exception ex)
            {
                Log.Warning($"Failed to load '{doc.Name}' after export: {ex.Message}");
                doc.Loaded = false;
            }
            finally
            {
                NotifyDocumentAdded(doc);
            }
        }
    }

    // Every changed document's file and .meta. One that can't be written (locked, read only) stays
    // modified, so the next save tries it again, and the others are saved.
    public static void SaveAll()
    {
        NotSaved = [];
        if (BlocksSave?.Invoke() == true)
        {
            var unsaved = _documents.Where(d => d.IsModified || d.IsMetaModified).Select(d => d.Name).ToArray();
            if (unsaved.Length > 0) Log.Info($"Not saved (an automated run saves only on a `save` step): {string.Join(", ", unsaved)}");
            return;
        }
        var count = 0;
        var failed = new List<string>();
        foreach (var doc in _documents)
        {
            if (!doc.IsModified && !doc.IsMetaModified)
                continue;

            var saved = !doc.IsModified;
            var silent = doc.SilentExport;
            try
            {
                if (!doc.IsModified) doc.SaveLayoutMetadata();
                else
                {
                    // The file change this save makes is not reloaded (UpdateExports): the document is
                    // what it wrote. Its export (if it exports) runs as for any change; OnSaved renews
                    // the rest, once the file and its .meta are both written.
                    var written = doc.CanSave;
                    doc.SilentExport = true;
                    doc.Save();
                    saved = true;
                    doc.SaveMetadata();
                    if (written) doc.OnSaved();
                }
                count++;
            }
            catch (Exception error)
            {
                if (!saved) doc.SilentExport = silent;
                else if (!doc.IsMetaModified) doc.MarkNotSaved();
                failed.Add($"{doc.Name}: {error.Message}");
                DocumentNotes.Add(doc, DocumentNoteKind.Failed, $"couldn't be saved, its changes stay unsaved: {error.Message}");
            }
        }

        NotSaved = failed;
        if (count > 0)
            Log.Info($"Saved {count} asset(s)");

        if (AssetManifest.IsModified)
            GenerateManifest();
    }

    // The editor ends and SaveAll couldn't write everything: what is still unsaved is kept beside
    // each file (OutsideFile, <file>.unsaved); the next start says so (NoteUnsaved). A place in the
    // layout alone (IsMetaModified) isn't.
    public static void KeepUnsaved()
    {
        if (BlocksSave?.Invoke() == true) return;
        foreach (var doc in _documents)
        {
            if (!doc.IsModified) continue;
            try
            {
                foreach (var (path, bytes) in doc.UnsavedFiles()) Keep(doc, path, bytes);
                try { doc.SaveMetadata(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Keep(doc, doc.Path + ".meta", doc.UnsavedMetadata()); }
            }
            catch (Exception error) { Log.Error($"{doc.Name}: couldn't be saved nor kept beside its file, its changes are lost: {error.Message}"); }
        }
    }

    private static void Keep(Document doc, string path, byte[] bytes)
    {
        if (!Holds(path, bytes))
            Log.Warning($"{doc.Name}: couldn't be saved; its state is kept as {OutsideFile.Keep(path, bytes, OutsideFile.UnsavedExtension)}");
    }

    private static bool Holds(string path, byte[] bytes)
    {
        try { return File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // At the start: what an earlier run couldn't save, for as long as its file is there.
    public static void NoteUnsaved(IEnumerable<string>? folders = null)
    {
        foreach (var kept in (folders ?? _sourcePaths).Where(Directory.Exists).SelectMany(p => Directory.EnumerateFiles(p, "*" + OutsideFile.UnsavedExtension, SearchOption.AllDirectories)))
            DocumentNotes.AddUnsaved(OutsideFile.Original(kept), kept);
    }

    // What the last SaveAll couldn't write, a line a document: its name and why.
    public static IReadOnlyList<string> NotSaved { get; private set; } = [];

    private static IEnumerable<string> GetCompanionFiles(Document doc)
    {
        var directory = GetDirectory(doc.Path);
        var stem = System.IO.Path.GetFileNameWithoutExtension(doc.Path);
        foreach (var ext in doc.Def.Extensions.Concat(doc.Def.CompanionExtensions ?? []))
        {
            var path = CombinePath(directory, stem + ext);
            if (File.Exists(path) && !string.Equals(path, doc.Path, StringComparison.OrdinalIgnoreCase))
                yield return path;
        }

        if (doc.Def.AuxiliaryExtensions != null)
        {
            foreach (var auxExt in doc.Def.AuxiliaryExtensions)
            {
                var path = CombinePath(directory, stem + auxExt);
                if (File.Exists(path))
                    yield return path;
            }
        }
    }

    public static bool Rename(Document doc, string name)
    {
        var canonicalName = MakeCanonicalName(name);
        if (Find(doc.Def.Type, canonicalName) != null)
            return false;

        var directory = GetDirectory(doc.Path);
        if (string.IsNullOrEmpty(directory))
            return false;

        var currentExt = System.IO.Path.GetExtension(doc.Path);
        var newPath = CombinePath(directory, canonicalName + currentExt);
        if (File.Exists(newPath))
            return false;
        if (doc.Def.CompanionExtensions?.Any(ext => File.Exists(System.IO.Path.ChangeExtension(newPath, ext))) == true)
            return false;

        // Rename companion files (e.g., .png alongside .sprite)
        foreach (var companionPath in GetCompanionFiles(doc).ToList())
        {
            var companionExt = System.IO.Path.GetExtension(companionPath);
            var newCompanionPath = CombinePath(directory, canonicalName + companionExt);
            File.Move(companionPath, newCompanionPath);
        }

        var oldMetaPath = doc.Path + ".meta";
        var newMetaPath = newPath + ".meta";

        File.Move(doc.Path, newPath);

        if (File.Exists(oldMetaPath))
            File.Move(oldMetaPath, newMetaPath);

        var oldName = doc.Name;
        var oldAssets = doc.ExportsMultipleAssets ? doc.ExportedAssets.Select(a => (Doc: a, Name: a.Name)).ToArray() : [];
        var oldTargetPath = GetTargetPath(doc);

        doc.Path = newPath.Replace('\\', '/');
        doc.Name = canonicalName;
        doc.IncrementVersion();

        DeleteExportTarget(oldTargetPath);

        foreach (var other in _documents)
        {
            if (other == doc || !other.Loaded) continue;
            other.OnRenamed(doc, oldName, canonicalName);
            foreach (var asset in oldAssets)
                other.OnRenamed(asset.Doc, asset.Name, canonicalName + asset.Name[oldName.Length..]);
        }

        DocumentRenamed?.Invoke(doc, oldName);
        AssetManifest.IsModified = true;

        return true;
    }

    public static Document? ChangeType(Document doc, DocumentDef newDef)
    {
        if (doc.Def == newDef)
            return doc;

        var existing = Find(newDef.Type, doc.Name);
        if (existing != null && existing != doc)
        {
            Log.Warning($"Cannot change '{doc.Name}' to {newDef.Name}: an asset with that type and name already exists");
            return null;
        }

        var path = doc.Path;
        var oldTargetPath = GetTargetPath(doc);
        var position = doc.Position;
        var collectionId = doc.CollectionId;
        var shouldExport = doc.ShouldExport;

        // Update the meta file with the new document type
        var metaPath = path + ".meta";
        var meta = PropertySet.LoadFile(metaPath) ?? new PropertySet();
        meta.SetString("editor", "document_type", newDef.Name);
        meta.Save(metaPath);

        // Remove old document
        Undo.RemoveDocument(doc);
        _documents.Remove(doc);
        DocumentRemoved?.Invoke(doc);
        doc.Dispose();

        // Create new document from same path (ResolveDef will read the updated meta)
        var newDoc = Create(path);
        if (newDoc == null)
            return null;

        newDoc.Loaded = true;
        newDoc.LoadFromDisk();
        newDoc.LoadMetadata();
        newDoc.Position = position;
        newDoc.CollectionId = collectionId;
        newDoc.ShouldExport = shouldExport;
        newDoc.PostLoad();
        newDoc.PostLoaded = true;

        var newTargetPath = GetTargetPath(newDoc);
        if (!string.Equals(oldTargetPath, newTargetPath, StringComparison.OrdinalIgnoreCase))
            DeleteExportTarget(oldTargetPath);

        DocumentAdded?.Invoke(newDoc);
        QueueExport(newDoc, force: true);
        AssetManifest.IsModified = true;

        return newDoc;
    }

    public static void Remove(Document doc)
    {
        _documents.Remove(doc);
        doc.Dispose();
    }

    public static void Delete(Document doc)
    {
        Undo.RemoveDocument(doc);

        // Delete companion files
        foreach (var companionPath in GetCompanionFiles(doc).ToList())
            if (File.Exists(companionPath))
                File.Delete(companionPath);

        if (File.Exists(doc.Path))
            File.Delete(doc.Path);

        var metaPath = doc.Path + ".meta";
        if (File.Exists(metaPath))
            File.Delete(metaPath);

        AssetManifest.IsModified = true;

        var target = GetTargetPath(doc);
        _documents.Remove(doc);
        // Two sources of one name in two folders have one target.
        if (!_documents.Any(d => d.ShouldExport && string.Equals(GetTargetPath(d), target, StringComparison.OrdinalIgnoreCase)))
            DeleteExportTarget(target);
        DocumentRemoved?.Invoke(doc);
        doc.Dispose();
    }

    // On a worker (BeginInit): every source with the type it is a document of, in order.
    private static List<(string Path, DocumentDef Def)> DiscoverDocuments(string[] sourcePaths, Task? early, bool earlyMatches)
    {
        var sources = EnumerateSources(sourcePaths);

        if (early != null)
        {
            early.Wait();
            if (!earlyMatches) RunPrefetch(PrefetchWork(sources));
        }
        else RunPrefetch(PrefetchWork(sources));

        var found = new List<(string, DocumentDef)>(sources.Count);
        foreach (var filePath in sources)
            if (ResolveDef(filePath) is { } def)
                found.Add((filePath, def));
        return found;
    }

    private static List<string> EnumerateSources(IEnumerable<string> sourcePaths)
    {
        var sources = new List<string>();
        foreach (var sourcePath in sourcePaths)
        {
            if (!Directory.Exists(sourcePath))
                continue;

            foreach (var filePath in Directory.EnumerateFiles(sourcePath, "*.*", SearchOption.AllDirectories))
            {
                var ext = System.IO.Path.GetExtension(filePath);
                if (ext is ".meta" || OutsideFile.IsKept(filePath)) continue;
                if (IsAuxiliaryFile(filePath)) continue;
                sources.Add(filePath);
            }
        }
        return sources;
    }

    // The types' Prefetch (DocumentDef) for every source that has one, the largest first.
    private static List<(Action<string> Prefetch, string Path)> PrefetchWork(List<string> sources)
    {
        var work = new List<(Action<string> Prefetch, string Path)>();
        foreach (var path in sources)
        {
            if (GetDefs(System.IO.Path.GetExtension(path)) is not { } defs) continue;
            foreach (var prefetch in defs.Select(d => d.Prefetch).OfType<Action<string>>().Distinct())
                work.Add((prefetch, path));
        }
        work.Sort((a, b) => FileLength(b.Path).CompareTo(FileLength(a.Path)));
        return work;
    }

    // On worker threads, one at a time (load balanced), so the longest doesn't start last.
    private static void RunPrefetch(List<(Action<string> Prefetch, string Path)> work)
    {
        if (work.Count == 0) return;
        Parallel.Each(work, item =>
        {
            try { item.Prefetch(item.Path); }
            catch (Exception) { }
        });
    }

    private static long FileLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (IOException) { return 0; }
    }

    public static string GetTargetPath(Document doc)
    {
        var typeName = TargetFolder(doc.Def);
        var filename = System.IO.Path.GetFileNameWithoutExtension(doc.Path);
        var safeName = MakeCanonicalName(filename);
        return CombinePath(CombinePath(_outputPath, typeName), safeName);
    }

    private static string TargetFolder(DocumentDef def) => (Asset.GetDef(def.Type)?.Name ?? def.Name).ToLowerInvariant();

    private static void DeleteExportTarget(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
        else if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }

    private static string CombinePath(string a, string b) =>
        System.IO.Path.Combine(a, b).Replace('\\', '/');

    private static string GetDirectory(string path) =>
        (System.IO.Path.GetDirectoryName(path) ?? "").Replace('\\', '/');

    public static string MakeCanonicalName(string path)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        return name.ToLowerInvariant()
            .Replace('/', '_')
            .Replace('.', '_')
            .Replace(' ', '_')
            .Replace('-', '_');
    }

    public static Document Get(int index) => _documents[index];

    public static string? GetUniquePath(string sourcePath)
    {
        var parentPath = GetDirectory(sourcePath);
        var fileName = System.IO.Path.GetFileNameWithoutExtension(sourcePath);
        var ext = System.IO.Path.GetExtension(sourcePath);
        var def = GetDef(ext);
        if (def == null) return null;
        var canonicalBase = MakeCanonicalName(fileName);

        var startIndex = 2;
        var lastUnderscore = canonicalBase.LastIndexOf('_');
        if (lastUnderscore > 0 && int.TryParse(canonicalBase[(lastUnderscore + 1)..], out var existingNum))
        {
            canonicalBase = canonicalBase[..lastUnderscore];
            startIndex = existingNum + 1;
        }

        for (var i = startIndex; ; i++)
        {
            var candidate = CombinePath(parentPath, $"{canonicalBase}_{i}{ext}");

            if (File.Exists(candidate))
                continue;
            if (def.CompanionExtensions?.Any(ext => File.Exists(System.IO.Path.ChangeExtension(candidate, ext))) == true)
                continue;

            var canonicalName = MakeCanonicalName(candidate);
            if (Find(def.Type, canonicalName) != null)
                continue;

            return candidate;
        }
    }

    // A source file (and its .meta) just written into the project by the editor itself: its
    // document made, exported, loaded and added to the workspace (null: no such document). The
    // type: the asset type the document is found by (null: the def the path resolves to).
    public static Document? AddWrittenFile(string path, AssetType? type = null)
    {
        var fullPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, path));
        // A new document reads its .meta before the export, so `[editor] export = false` holds.
        if (ResolveDef(fullPath) is { } def && Find(def.Type, MakeCanonicalName(fullPath)) == null && Create(fullPath) is { } created)
            created.LoadMetadata();
        QueueExport(fullPath);
        UpdateExports();

        var resolvedType = type ?? ResolveDef(fullPath)?.Type;
        if (resolvedType == null) return null;
        var doc = Find(resolvedType.Value, MakeCanonicalName(fullPath));
        if (doc == null) return null;

        // The export already loads, post-loads, and fires DocumentAdded via OnExported.
        // Only do it manually if the export didn't get to it (e.g. skipped by timestamp).
        if (!doc.PostLoaded)
        {
            doc.Loaded = true;
            doc.LoadFromDisk();
            doc.LoadMetadata();
            doc.PostLoad();
            doc.PostLoaded = true;
            DocumentAdded?.Invoke(doc);
        }
        return doc;
    }

    public static Document? Duplicate(Document source)
    {
        var newPath = GetUniquePath(source.Path);
        if (newPath == null) return null;
        var newName = System.IO.Path.GetFileNameWithoutExtension(newPath);

        var directory = GetDirectory(newPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.Copy(source.Path, newPath);

        // Copy companion files
        var newStem = System.IO.Path.GetFileNameWithoutExtension(newPath);
        var newDir = GetDirectory(newPath);
        foreach (var companionPath in GetCompanionFiles(source))
        {
            var companionExt = System.IO.Path.GetExtension(companionPath);
            File.Copy(companionPath, CombinePath(newDir, newStem + companionExt));
        }

        var metaPath = source.Path + ".meta";
        if (File.Exists(metaPath))
            File.Copy(metaPath, newPath + ".meta");

        var doc = AddWrittenFile(newPath, source.Def.Type);
        if (doc == null) return null;

        // Re-export now that the document is loaded and atlas-assigned
        if (doc.ShouldExport)
        {
            QueueExport(doc, force: true);
            UpdateExports();
        }

        // Ensure the atlas is rebuilt with the duplicate's rasterized pixels
        if (doc is SpriteDocument sprite)
            AtlasManager.UpdateSource(sprite);

        doc.Position = source.Position;

        return doc;
    }

    // --- Export pipeline (moved from Importer.cs) ---

    // The right to write the output (ImportLock): an import's for its whole run (ProjectImport), an open
    // editor's for the frame that exports. The editor never stands still for it: while another
    // program has it, what is to be written waits in its queues.
    internal static ImportLock? ImportLock { get; set; }
    private static ImportLock? _frameLock;
    private static long _outputNextTry, _outputWaitSince;
    private static bool _outputWaitSaid;
    private static bool _manifestWaits;

    // It can't be had, for a reason that is no other program (said once): tried again now and then.
    internal static bool OutputRefused { get; private set; }

    internal static bool HoldOutput()
    {
        if (ImportLock != null || _frameLock != null) return true;
        var now = Environment.TickCount64;
        if (now < _outputNextTry) return false;
        try { _frameLock = NoZ.Editor.ImportLock.TryTake(_outputPath); }
        catch (ImportException e)
        {
            if (!OutputRefused) Log.Error(e.Message);
            OutputRefused = true;
            _outputNextTry = now + 2000;
            return false;
        }
        OutputRefused = false;
        if (_frameLock != null)
        {
            _outputWaitSaid = false;
            _outputWaitSince = _outputNextTry = 0;
            return true;
        }
        _outputNextTry = now + 100;
        if (_outputWaitSince == 0) _outputWaitSince = now;
        else if (!_outputWaitSaid && now - _outputWaitSince >= 200)
        {
            _outputWaitSaid = true;
            Log.Info($"Exports wait for {NoZ.Editor.ImportLock.Holder(_outputPath)}");
        }
        return false;
    }

    internal static void ReleaseOutput()
    {
        _frameLock?.Dispose();
        _frameLock = null;
    }

    // The open project's manifests, now or once no other program writes them.
    public static void GenerateManifest(bool force = false)
    {
        if (!force && !AssetManifest.IsModified) return;
        AssetManifest.IsModified = true;
        var inFrame = _frameLock != null;
        _manifestWaits = !HoldOutput();
        if (_manifestWaits) return;
        try { AssetManifest.Generate(); }
        finally { if (!inFrame) ReleaseOutput(); }
    }

    public static void QueueExport(Document? doc, bool force = false)
    {
        if (doc == null) return;
        doc = doc.AssetOwner;
        if (!doc.ShouldExport) return;
        force |= doc.NeedsExport;
        if (doc.IsQueuedForExport)
        {
            if (_startupExports.Remove(doc))
                _exportQueue.Enqueue(doc);
            if (force && _watching && doc is IBackgroundImportDocument { BackgroundImportEnabled: true })
                BackgroundImports.Queue(doc);
            return;
        }

        if (!File.Exists(doc.Path)) return;
        if (!force && !IsExportStale(doc)) return;

        doc.IsQueuedForExport = true;
        _exportQueue.Enqueue(doc);
    }

    // The export's target is missing, of another shape or version, or older than the source (its
    // dependencies included) or its .meta.
    private static bool IsExportStale(Document doc)
    {
        var targetPath = GetTargetPath(doc);
        var metaPath = doc.Path + ".meta";

        bool targetExists = File.Exists(targetPath) || Directory.Exists(targetPath);
        if (!targetExists) return true;
        if (doc is SpriteDocument sprite &&
            sprite.IsMultiSprite != Directory.Exists(targetPath))
            return true;
        if (doc.ExportsMultipleAssets && !Directory.Exists(targetPath)) return true;

        // Export if the binary's version isn't one the engine writes now
        var assetDef = Asset.GetDef(doc.Def.Type);
        if (assetDef is { Version: > 0 } && !assetDef.IsCurrentVersion(ReadAssetVersion(targetPath)))
            return true;

        var targetTime = GetExportTargetWriteTime(targetPath);
        var sourceTime = doc.SourceWriteTimeUtc;
        var metaTime = File.Exists(metaPath) ? File.GetLastWriteTimeUtc(metaPath) : DateTime.MinValue;
        return sourceTime > targetTime || metaTime > targetTime || doc.IsExportIncomplete(targetPath);
    }

    // What the export pass would export now (ImportAll, once its exports ran: none, unless an
    // export left its target stale or a source changed meanwhile).
    private static int CountStaleExports()
    {
        var stale = 0;
        foreach (var doc in _documents)
        {
            var owner = doc.AssetOwner;
            if (owner != doc || !doc.ShouldExport || !File.Exists(doc.Path)) continue;
            if (doc.NeedsExport || IsExportStale(doc)) stale++;
        }
        return stale;
    }

    public static void QueueExport(string path)
    {
        path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, path));
        var def = ResolveDef(path);
        if (def == null)
            return;

        var name = MakeCanonicalName(path);
        var doc = Find(def.Type, name);
        if (doc == null)
        {
            doc = Create(path);
            if (doc != null && _watching)
                DocumentAdded?.Invoke(doc);
        }
        // A document that is not exported (`[editor] export = false`: a mesh kit's item) has no
        // export to end the silence its own save asked for (SaveAll; Export ends it for the
        // others). Its file's change has been seen here, so the next one (another program's)
        // reloads it. Its dependents are queued by UpdateExports whether or not it exports.
        if (doc is { ShouldExport: false, SilentExport: true }) doc.SilentExport = false;
        QueueExport(doc, force: _watching && doc is IBackgroundImportDocument { BackgroundImportEnabled: true });
    }

    // A shared include (see DocumentDef.IncludeExtensions) changed: every document of a type
    // that includes such files is checked, and the stale ones re-export.
    private static bool QueueIncluders(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        var matched = false;
        foreach (var def in _defsByType.Values)
        {
            if (def.IncludeExtensions?.Contains(ext, StringComparer.OrdinalIgnoreCase) != true) continue;
            matched = true;
            foreach (var document in _documents.ToArray())
                if (document.Def == def)
                    QueueExport(document);
        }
        return matched;
    }

    private static ushort ReadAssetVersion(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                var firstFile = Directory.EnumerateFiles(path).FirstOrDefault();
                if (firstFile == null)
                    return 0;
                path = firstFile;
            }

            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 12) return 0;
            reader.ReadUInt32(); // signature
            reader.ReadUInt32(); // type FourCC
            return reader.ReadUInt16();
        }
        catch
        {
            return 0;
        }
    }

    internal static DateTime GetExportTargetWriteTime(string path)
    {
        if (File.Exists(path))
            return File.GetLastWriteTimeUtc(path);

        var latest = Directory.GetLastWriteTimeUtc(path);
        foreach (var file in Directory.EnumerateFiles(path))
        {
            var time = File.GetLastWriteTimeUtc(file);
            if (time > latest)
                latest = time;
        }
        return latest;
    }

    private static bool IsFileReady(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return stream.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // An output that is no document's (the atlas), written if its bytes changed; cut off, it is made
    // again as an asset is.
    internal static void WriteOutput(string path, byte[] contents)
    {
        var held = ImportLock ?? _frameLock;
        var before = TargetState(path);
        held?.Writing(path);
        try { OutputFiles.WriteIfChanged(path, contents); }
        catch
        {
            DeleteHalfWritten(path, before);
            throw;
        }
        finally { held?.Writing(null); }
    }

    private static (DateTime Written, long Length) TargetState(string path)
    {
        if (File.Exists(path)) return (File.GetLastWriteTimeUtc(path), FileLength(path));
        return Directory.Exists(path) ? (GetExportTargetWriteTime(path), 0) : default;
    }

    // Half an asset is newer than its source and would count as made. One the export had not touched
    // yet is the last good one and stays.
    private static void DeleteHalfWritten(string target, (DateTime, long) before)
    {
        try
        {
            if (TargetState(target) != before) DeleteExportTarget(target);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"Half written and can't be deleted: {target}: {e.Message}");
        }
    }

    private static void Export(Document doc, Action<string, PropertySet>? prepared = null)
    {
        var exportStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        string? writing = null;
        (DateTime, long) before = default;
        try
        {
            if (!File.Exists(doc.Path))
            {
                doc.IsQueuedForExport = false;
                return;
            }

            if (_watching && !IsFileReady(doc.Path))
            {
                _exportDeferred.Enqueue(doc);
                return;
            }

            var metaPath = doc.Path + ".meta";
            var meta = PropertySet.LoadFile(metaPath) ?? new PropertySet();
            var targetDir = GetTargetPath(doc);

            Directory.CreateDirectory(GetDirectory(targetDir));

            (ImportLock ?? _frameLock)?.Writing(targetDir);
            before = TargetState(targetDir);
            writing = targetDir;
            if (prepared != null) prepared(targetDir, meta);
            else doc.Export(targetDir, meta);
            writing = null;

            // (An import lists them all at its end.)
            if (_report == null) WrittenAssets.Add(_outputPath, targetDir);

            Log.Info($"Exported {DocumentKind(doc)}/{doc.Name}");
            _report?.Exports.Add((DocumentKind(doc), doc.Name, System.Diagnostics.Stopwatch.GetElapsedTime(exportStarted).TotalMilliseconds));
            OnExported?.Invoke(doc);
            if (doc.ExportsMultipleAssets)
            {
                foreach (var asset in doc.ExportedAssets)
                    Asset.ReloadByName(doc.Def.Type, asset.Name);
            }
            else if (doc is SpriteDocument sprite && sprite.IsMultiSprite)
            {
                foreach (var part in sprite.GetExportParts())
                    Asset.ReloadByName(doc.Def.Type, part.AssetName);
            }
            else
            {
                Asset.ReloadByName(doc.Def.Type, doc.Name);
            }
            OnDocumentExported(doc, prepared != null);
            doc.SilentExport = false;
            AssetManifest.IsModified = true;
            StartupTimeline.Detail(prepared != null ? "publish" : "export", doc.Name, exportStarted);
            doc.IsQueuedForExport = false;
        }
        catch (Exception ex)
        {
            if (writing != null) DeleteHalfWritten(writing, before);
            if (prepared != null && ex is IOException or UnauthorizedAccessException) throw;
            if (_report != null) _report.ExportFailures++;
            Log.Error($"Failed to export '{doc.Name}': {ex.Message}");
            if (doc is IBackgroundImportDocument importer) importer.ReportImportError(ex);
            doc.IsQueuedForExport = false;
        }
        finally { (ImportLock ?? _frameLock)?.Writing(null); }
    }

    private static void HandleFileChange(string path)
    {
        // Watcher/pull notifications may be project-relative. Resolve metadata
        // against the project, even when the host was launched from another cwd.
        path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, path));
        if (OutsideFile.IsKept(path)) return;
        if (System.IO.Path.GetExtension(path) == ".meta")
        {
            _watcherQueue.Enqueue(path[..^5]);
            return;
        }

        if (IsAuxiliaryFile(path))
        {
            var parentPath = GetAuxiliaryParentPath(path);
            if (parentPath != null)
                _watcherQueue.Enqueue(parentPath);
            return;
        }

        _watcherQueue.Enqueue(path);
        _reloadQueue.Enqueue(path);
    }

    public static void NotifyFilePulled(string relativePath) =>
        HandleFileChange(relativePath.Replace('\\', '/'));

    public static void UpdateExports()
    {
        try { UpdateExportsHeld(); }
        finally { ReleaseOutput(); }
    }

    private static void UpdateExportsHeld()
    {
        var failedReloads = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (_reloadQueue.TryDequeue(out var path))
        {
            var def = ResolveDef(path);
            if (def != null)
            {
                var name = MakeCanonicalName(path);
                var doc = Find(def.Type, name);
                // Not its own save; one imported in the background that doesn't merge has only its
                // unsaved edits looked after.
                if (doc is { Loaded: true } && !(doc.SilentExport && doc.IsFileAsKnown()) &&
                    (doc.IsModified || doc.MergesOutsideChanges || doc is not IBackgroundImportDocument { BackgroundImportEnabled: true }))
                {
                    try { doc.ReloadFromDisk(); }
                    catch (Exception error)
                    {
                        Log.Error($"Failed to reload '{doc.Name}': {error.Message}");
                        failedReloads.Add(path);
                    }
                }
            }
        }

        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (_watcherQueue.TryDequeue(out var path)) changed.Add(path);
        foreach (var path in changed)
        {
            if (failedReloads.Contains(path)) continue;
            if (QueueIncluders(path)) continue;
            QueueExport(path);
            var fullPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, path));
            foreach (var document in _documents.ToArray())
            {
                if (document is IBackgroundImportDocument { BackgroundImportEnabled: true } importer &&
                    importer.ImportDependencies.Any(source => string.Equals(System.IO.Path.GetFullPath(source), fullPath, StringComparison.OrdinalIgnoreCase)))
                    QueueExport(document, force: true);
                else if (document.SourceDependencies.Any(source => string.Equals(System.IO.Path.GetFullPath(source), fullPath, StringComparison.OrdinalIgnoreCase)))
                {
                    if (document.Loaded)
                    {
                        try { document.OnSourceDependencyChanged(fullPath); }
                        catch (Exception error) { Log.Error($"'{document.Name}': {error.Message}"); }
                    }
                    QueueExport(document);
                }
            }
        }

        while (_exportDeferred.Count > 0)
            _exportQueue.Enqueue(_exportDeferred.Dequeue());

        while (_exportQueue.Count > 0)
        {
            var doc = _exportQueue.Dequeue();
            if (doc.IsDisposed)
            {
                doc.IsQueuedForExport = false;
                continue;
            }
            if (_watching && doc is IBackgroundImportDocument { BackgroundImportEnabled: true })
                BackgroundImports.Queue(doc);
            else if (HoldOutput()) Export(doc);
            else _exportDeferred.Enqueue(doc);
        }

        if (_initialized)
            using (StartupTimeline.Step("frame: exports (startup slice)"))
                ExportStartupSlice();

        using (StartupTimeline.Step("frame: exports (background imports)"))
            BackgroundImports.Update((doc, prepared) => Export(doc, prepared), HoldOutput);

        using (StartupTimeline.Step("frame: exports (atlas)"))
            if (!AtlasManager.WantsExport || HoldOutput()) AtlasManager.ExportIfNeeded();

        if (_manifestWaits) GenerateManifest();
    }

    private static void ExportStartupSlice()
    {
        if (_startupExports.Count == 0 || !HoldOutput()) return;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        while (_startupExports.Count > 0)
        {
            var doc = _startupExports[0];
            _startupExports.RemoveAt(0);
            if (doc.IsDisposed)
            {
                doc.IsQueuedForExport = false;
                continue;
            }
            Export(doc);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= StartupExportBudgetMs)
                break;
        }
    }

    private static void StartWatching(string path)
    {
        if (OperatingSystem.IsIOS())
            return;

        var watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
            EnableRaisingEvents = true,
        };
        watcher.Changed += OnWatcherEvent;
        watcher.Created += OnWatcherEvent;
        watcher.Renamed += OnWatcherEvent;
        watcher.Error += OnWatcherError;
        _watchers.Add(watcher);
    }

    private static void OnWatcherError(object sender, ErrorEventArgs e)
    {
        Log.Warning($"FileSystemWatcher error: {e.GetException().Message} — rescanning");
        if (sender is FileSystemWatcher w)
            RescanDirectory(w.Path);
    }

    private static void RescanDirectory(string absoluteDir)
    {
        if (!Directory.Exists(absoluteDir))
            return;
        var cutoff = DateTime.UtcNow.AddSeconds(-10);
        foreach (var file in Directory.EnumerateFiles(absoluteDir, "*", SearchOption.AllDirectories))
        {
            if (File.GetLastWriteTimeUtc(file) < cutoff)
                continue;
            HandleFileChange(ToRelative(file));
        }
    }

    private static void StopWatching()
    {
        foreach (var watcher in _watchers)
        {
            watcher.EnableRaisingEvents = false;
            watcher.Dispose();
        }
        _watchers.Clear();
    }

    private static string ToRelative(string absolutePath)
    {
        if (absolutePath.StartsWith(Path, StringComparison.OrdinalIgnoreCase))
            return absolutePath[Path.Length..].Replace('\\', '/').TrimStart('/');
        return absolutePath.Replace('\\', '/');
    }

    private static void OnWatcherEvent(object sender, FileSystemEventArgs e)
    {
        if (Directory.Exists(e.FullPath))
        {
            RescanDirectory(e.FullPath);
            return;
        }
        HandleFileChange(ToRelative(e.FullPath));
    }
}
