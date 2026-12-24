//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A `.level` source (LevelFile, KDL text; docs/LevelFormat.md): the engine's own level,
//  kit pieces and props placed by name, edited in the native level editor (LevelEditor)
//  or as text by agents. It exports the Level3D asset the game loads (artifacts/assets/level/<name>)
//  through LevelBuilder (collection rules).
//
//  Pieces: a `mesh` names a static .mesh (kit pieces have `export = false`) and optionally a
//  piece in it; ScenePieceLibrary reads each piece file once. Entities: an `entity` names a mesh
//  asset whose .meta has [entity] (EntityMeta). Navigation: the level .meta's [navigation] over
//  editor.cfg's. Hosts and tests can resolve names themselves (PieceSources, EntitySources).
//
//  Staleness: the .level, its .meta, every piece file it places with what that file reads (its
//  palette, a variant's parent) and every entity's .meta. The editor imports it in the
//  background (BackgroundImport); only writing the asset runs on the editor thread. Two Level3D
//  sources with one name must never coexist: the import warns.
//
//  Editing (LevelEditor): Level is the parsed text the editor shows and changes in place;
//  Save writes it (LevelFile.Write, the canonical form). The selection (object names, the
//  active one) lives here so undo snapshots carry it (Undo.RecordState: never marks the file
//  modified); it is never written. A snapshot is a deep copy (LevelEdit.Clone), so Revision
//  counts every replacement and in-place change (MarkChanged) the editor must redraw for.
//

using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelDocument : Document, IBackgroundImportDocument, IThumbnailDocument
{
    private const int MaxLoggedDiagnostics = 12;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    // Host overrides: the source file of a piece (a .mesh) / an entity asset by name
    // (null: look them up among the project's documents).
    public static Func<string, string?>? PieceSources { get; set; }
    public static Func<string, string?>? EntitySources { get; set; }

    private LevelBuildStats? _stats;

    public LevelFile Level { get; private set; } = new();
    public string? SourceError { get; private set; }
    public int Revision { get; private set; }
    public HashSet<string> Selected { get; private set; } = new(StringComparer.Ordinal);
    public string? Active { get; set; }

    public override bool CanSave => SourceError == null;

    // An in-place change of Level (the caller recorded the undo step first).
    public void MarkChanged() => Revision++;
    private (DateTime Time, long Length, string[] Sources)? _sources;

    public LevelDocument() => Thumbnail = new MeshThumbnail(this, PrepareThumbnailAsync);

    public MeshThumbnail Thumbnail { get; }

    public static void RegisterDef()
    {
        DocumentDef<LevelDocument>.Register(new DocumentDef
        {
            Type = Level3D.Type,
            Name = "Level",
            Aliases = ["NativeLevel"],     // the name .meta files written before it lost its prefix hold (assets/level/**)
            Extensions = [LevelFile.Extension],
            Factory = _ => new LevelDocument(),
            EditorFactory = document => new LevelEditor((LevelDocument)document),
            Icon = () => EditorAssets.Sprites.AssetIconMesh,
        });
    }

    public static LevelFile Read(string path) =>
        LevelFile.Parse(Utf8.GetString(StripBom(File.ReadAllBytes(path))), path);

    private static ReadOnlySpan<byte> StripBom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes.AsSpan(3) : bytes;

    public override void Load()
    {
        ReadLevel();
        base.Load();
        WarnSameName();
    }

    private void WarnSameName()
    {
        foreach (var other in Project.Documents)
            if (!ReferenceEquals(other, this) && other.Def.Type == Level3D.Type && other.Name == Name)
                Log.Warning($"{Path}: {other.Path} is a level named {Name} too: two sources would write artifacts/assets/level/{Name}; rename one.");
    }

    // The file on disk again (changed outside the editor while it isn't modified here).
    public override void Reload()
    {
        ReadLevel();
        base.Reload();
    }

    public void ReadLevel()
    {
        try
        {
            Level = Read(Path);
            SourceError = null;
        }
        catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
        {
            SourceError = e.Message;
            Level = new LevelFile { File = Path };
        }
        Selected.RemoveWhere(name => Level.Find(name) == null);
        if (Active != null && !Selected.Contains(Active)) Active = null;
        Revision++;
    }

    public override void Save(StreamWriter writer) => writer.Write(Level.Write());

    public override void Clone(Document source)
    {
        base.Clone(source);
        if (source is not LevelDocument other) return;
        Level = LevelEdit.Clone(other.Level);
        SourceError = other.SourceError;
        Selected = new HashSet<string>(other.Selected, StringComparer.Ordinal);
        Active = other.Active;
        Revision = Math.Max(Revision, other.Revision) + 1;
    }

    // ---- name resolution ----

    public static string? FindPieceSource(string asset)
    {
        if (PieceSources != null)
            return PieceSources(asset);
        // A static .mesh (its parts' roles: collision, shots, emission).
        foreach (var document in Project.Documents)
            if (document is MeshDocument mesh && mesh.Name == asset && IsPieceMesh(mesh))
                return mesh.Path;
        return null;
    }

    // A .mesh a level can place: static (no bones), not a variant of a rigged one.
    public static bool IsPieceMesh(MeshDocument mesh) =>
        mesh.Def.Type == Mesh.Type && ScenePieceLibrary.IsMesh(mesh.Path);

    public static string? FindEntitySource(string asset)
    {
        if (EntitySources != null)
            return EntitySources(asset);
        foreach (var document in Project.Documents)
            if (document.Name == asset && document.Def.Type != Level3D.Type && EntityMeta.LoadFile(document.Path + ".meta") != null)
                return document.Path;
        return null;
    }

    // The files the export reads besides the .level and its .meta (cached per .level write).
    private string[] Sources()
    {
        try
        {
            var info = new FileInfo(Path);
            if (_sources is { } known && known.Time == info.LastWriteTimeUtc && known.Length == info.Length)
                return known.Sources;
            var level = Read(Path);
            var sources = new List<string>();
            foreach (var obj in level.All)
            {
                var source = obj.Kind switch
                {
                    LevelObjectKind.Mesh => FindPieceSource(obj.Asset),
                    LevelObjectKind.Entity => FindEntitySource(obj.Asset) is { } entity ? entity + ".meta" : null,
                    _ => null,
                };
                if (source != null && !sources.Contains(source, StringComparer.OrdinalIgnoreCase))
                    sources.Add(source);
            }
            _sources = (info.LastWriteTimeUtc, info.Length, sources.ToArray());
            return _sources.Value.Sources;
        }
        catch (Exception e) when (e is IOException or KdlException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // The pieces' files, what they read (palette, variant parent), the entities' .metas and the
    // level's lighting file, there or not.
    public override IEnumerable<string> SourceDependencies
    {
        get
        {
            var all = new List<string> { LevelBakeFile.PathFor(Path) };
            foreach (var source in Sources())
            {
                all.Add(source);
                if (ScenePieceLibrary.IsMesh(source))
                    all.AddRange(ScenePieceLibrary.MeshDependencies(source));
            }
            return all.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public override DateTime SourceWriteTimeUtc
    {
        get
        {
            var time = File.GetLastWriteTimeUtc(Path);
            // What every level is baked with ([navigation]); no file there: long ago.
            var project = File.GetLastWriteTimeUtc(System.IO.Path.Combine(Project.Path, "editor.cfg"));
            if (project > time) time = project;
            foreach (var source in Sources())
            {
                var t = File.Exists(source) ? File.GetLastWriteTimeUtc(source) : DateTime.MinValue;
                if (t > time) time = t;
                if (ScenePieceLibrary.IsMesh(source))
                    foreach (var dependency in ScenePieceLibrary.MeshDependencies(source))
                        if (File.Exists(dependency) && File.GetLastWriteTimeUtc(dependency) > time)
                            time = File.GetLastWriteTimeUtc(dependency);
            }
            // Another lighting file than the one the asset was made with, or none now.
            var asset = System.IO.Path.Combine(Project.OutputPath, "level", Name);
            if (File.Exists(asset) && !LevelBakePack.HeldBy(asset, LevelBakePack.SourceId(Path)))
                time = DateTime.UtcNow;
            return time;
        }
    }

    // ---- export ----

    // Made by other code than this import's (LevelImportCode): its source is no newer, what is made of it is.
    public override bool IsExportIncomplete(string targetPath)
    {
        try
        {
            using var stream = File.OpenRead(targetPath);
            Span<byte> head = stackalloc byte[12];     // signature, type, version, flags
            return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length ||
                   BitConverter.ToUInt16(head[10..]) != LevelImportCode.Hash;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool BackgroundImportEnabled => true;
    // The editor loads it so (a background import): the text is read, the asset left as it is.
    public bool TryLoadCached()
    {
        ReadLevel();
        WarnSameName();
        return true;
    }
    public IEnumerable<string> ImportDependencies => SourceDependencies;
    public void ReportImportError(Exception error) => ReportError(error.Message);

    public Task<BackgroundImportResult> PrepareExportAsync(CancellationToken cancellationToken) =>
        BackgroundImport.PrepareAsync(this, token => PrepareExport(token), cancellationToken);

    public override void Export(string outputPath, PropertySet meta) => PrepareExport()(outputPath, meta);

    // Reads, loads the pieces and builds (any thread) and returns the writing of the asset.
    private Action<string, PropertySet> PrepareExport(CancellationToken cancellationToken = default)
    {
        var result = Build(Path, Name, Path + ".meta", EditorApplication.Config, cancellationToken);
        return (outputPath, _) =>
        {
            File.WriteAllBytes(outputPath, result.Bytes);
            _stats = result.Stats;
            Log.Info($"{Name}: {_stats}");
        };
    }

    // The whole import of a .level file: parse, pieces, assembly, build. Diagnostics and
    // assembly problems are logged as warnings.
    public static LevelBuildResult Build(string path, string name, string metaPath, EditorConfig? project,
        CancellationToken cancellationToken = default)
    {
        var level = Read(path);
        for (var i = 0; i < level.Diagnostics.Count && i < MaxLoggedDiagnostics; i++)
            Log.Warning($"{level.Diagnostics[i]}");
        if (level.Diagnostics.Count > MaxLoggedDiagnostics)
            Log.Warning($"{path}: {level.Diagnostics.Count - MaxLoggedDiagnostics} more warnings");

        var meshes = level.All.Where(o => o.Kind == LevelObjectKind.Mesh).ToList();
        var sources = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var mesh in meshes)
            if (!sources.ContainsKey(mesh.Asset))
                sources[mesh.Asset] = FindPieceSource(mesh.Asset);
        var files = sources.Values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var libraries = new Dictionary<string, ScenePieceLibrary>(StringComparer.OrdinalIgnoreCase);
        var loaded = ScenePieceLibrary.LoadMany(files, cancellationToken);
        for (var i = 0; i < files.Count; i++)
            libraries[files[i]] = loaded[i];

        var assembly = LevelAssembly.Assemble(level,
            obj => sources.GetValueOrDefault(obj.Asset) is { } file ? libraries[file].Piece : null,
            FindEntitySource);
        foreach (var warning in assembly.Warnings)
            Log.Warning(warning);
        cancellationToken.ThrowIfCancellationRequested();
        var nav = LevelBuilder.NavConfig(metaPath, project);
        var baked = LevelBakePack.Load(path, level, assembly, nav, cancellationToken);
        return LevelBuilder.BuildCollectionRules(name, assembly.Nodes, assembly.Markers, assembly.Entities,
            assembly.Environment, assembly.Lights, nav, LevelBuilder.EntityKinds(project),
            assembly.Effects, LevelMarkerKinds.Of(project), baked);
    }

    // ---- workspace ----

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

    // The exported level's render triangles from above at 3/4 (ThumbnailView.Level).
    private Task<ThumbnailGeometry?> PrepareThumbnailAsync(CancellationToken cancellationToken)
    {
        var library = System.IO.Path.Combine(Project.OutputPath, "level", Name);
        if (!File.Exists(library))
            return Task.FromResult<ThumbnailGeometry?>(null);
        return MeshThumbnail.ParseAsync(() =>
        {
            Level3D level;
            using (var stream = new BufferedStream(File.OpenRead(library), 1 << 16))
                level = Level3D.Read(stream, Name);
            return MeshThumbnail.FromMesh(level.Vertices, level.Indices, ThumbnailView.Level);
        }, cancellationToken);
    }

    public override void Dispose()
    {
        Thumbnail.Release();
        base.Dispose();
    }

    public override void InspectorUI()
    {
        using (EditorInspector.BeginSection("LEVEL"))
        {
            if (EditorInspector.IsSectionCollapsed)
                return;
            Thumbnail.Want();
            var style = EditorStyle.Text.Primary;
            using (EditorInspector.BeginProperty("Import"))
                UI.Text(_stats?.ToString() ?? "Not exported this session", style);
        }
    }
}
