//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Editor;

public abstract class Document : IDisposable, IChangeHandler
{
    private UndoStack? _undoHistory;

    public DocumentDef Def { get; internal set; } = null!;
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    private Document? _assetOwner;

    public Document AssetOwner => _assetOwner ?? this;
    public string AssetDisplayName => Name.Replace('/', '.');
    public virtual bool ExportsMultipleAssets => false;
    public virtual IReadOnlyList<Document> ExportedAssets => [this];

    protected void InitializeSubAsset(Document owner, string name)
    {
        _assetOwner = owner; Def = owner.Def; Name = name; Path = owner.Path;
        ShouldExport = owner.ShouldExport; Loaded = true;
    }
    public string CollectionId { get; set; } = "";
    public virtual bool IsPlaying { get; } = false;
    public virtual bool CanPlay => false;
    public virtual bool CanSave => false;

    public Vector2 Position { get; set; }
    public Vector2 SavedPosition { get; set; }
    // Whether the .meta had a position when it was read (DocumentLayout places the rest).
    public bool HasStoredPosition { get; set; }
    // Where DocumentLayout put it by itself (no position, or on top of another): not the person's
    // choice, so a save leaves the .meta's position as it is while the document is still there;
    // the layout puts it there again at the next load. Null: its position is its own.
    public Vector2? PlacedAt { get; set; }
    // Only the .meta needs writing (e.g. DocumentLayout moved it at load): SaveAll writes it
    // without saving the document or counting it as an edit.
    public bool IsMetaModified { get; set; }
    public virtual Rect Bounds { get; set; } = new(-0.5f, -0.5f, 1f, 1f);

    public int Version { get; private set; }
    public int SavedVersion { get; private set; }

    public Matrix3x2 Transform => Matrix3x2.CreateTranslation(Position);
    
    public bool IsQueuedForExport { get; internal set; }
    public bool IsDisposed { get; private set; }
    public bool IsSelected { get; set; }
    public bool IsEditing { get; set; }
    public bool IsModified => Version != SavedVersion;
    public bool IsClipped { get; set; }
    public bool Loaded { get; set; }
    public bool PostLoaded { get; set; }
    public bool ShouldExport { get; set; } = true;
    public bool SilentExport { get; set; }
    public virtual bool CanExport => true;
    public virtual bool NeedsExport => false;
    // The newest write time of everything the export reads (the source by default), compared
    // with the exported asset's to decide whether it is stale.
    public virtual DateTime SourceWriteTimeUtc => File.GetLastWriteTimeUtc(Path);
    // The exported asset at targetPath, newer than its source, still lacks what this system's
    // export would put in it (a shader imported on a Mac has no DXIL): exported again.
    public virtual bool IsExportIncomplete(string targetPath) => false;
    // Other source files the export reads (absolute paths, e.g. the kit a level links); a
    // change to one queues this document for export.
    public virtual IEnumerable<string> SourceDependencies => [];
    // One of SourceDependencies changed on disk (a loaded document; before its export is queued):
    // a document that shows what it reads (a mesh variant's parent) takes it in here.
    public virtual void OnSourceDependencyChanged(string path) { }

    internal UndoStack UndoHistory => _undoHistory ??= new UndoStack(64);

    public virtual void Load() { }
    public virtual void Save(StreamWriter sw) { }
    public virtual void Reload() { }
    // The editor wrote this document's file and its .meta (Project.SaveAll). Its own save is not
    // reloaded (SilentExport: the document is what it wrote, its undo and edits kept), so what
    // the document derives from the file and no export renews (a mesh's import when it is not
    // exported) is renewed here.
    public virtual void OnSaved() { }
    public virtual void PostLoad() { }
    public virtual void LoadMetadata(PropertySet meta) { }
    public virtual void SaveMetadata(PropertySet meta) { }
    // An editor's view choices kept in the .meta (no part of the asset: the mesh editor's Body
    // switch): written by both saves, the full one and the one of a document that was not
    // edited (SaveLayoutMetadata), so changing one alone (IsMetaModified) is saved.
    public virtual void SaveViewMetadata(PropertySet meta) { }
    public virtual void Export(string outputPath, PropertySet meta) { }
    public virtual void GetDependencies(List<(AssetType Type, string Name)> dependencies) { }
    public virtual void GetReferences(List<Document> references) { }
    public virtual void Draw() { }
    public virtual bool DrawThumbnail() => false;
    public virtual Color32 GetPixelAt(Vector2 worldPos) => default;
    public virtual void Clone(Document source) { }
    public virtual void InspectorUI() { }

    public virtual void OnRenamed(Document doc, string oldName, string newName) { }
    public virtual void OnUndoRedo() { }

    public virtual void Play() { }
    public virtual void Stop() { }

    public void TogglePlay()
    {
        if (!CanPlay) return;
        if (IsPlaying)
            Stop();
        else
            Play();
    }

    public void SaveMetadata()
    {
        var metaPath = Path + ".meta";
        var props = PropertySet.LoadFile(metaPath) ?? new PropertySet();

        SavePosition(props);
        IsMetaModified = false;
        if (!string.IsNullOrEmpty(CollectionId))
            props.SetString("editor", "collection", CollectionId);
        props.SetBool("editor", "export", ShouldExport);
        SaveMetadata(props);
        SaveViewMetadata(props);
        props.SaveIfChanged(metaPath);
    }

    // The position into the .meta, unless it is where the layout put it by itself (PlacedAt).
    private void SavePosition(PropertySet props)
    {
        if (PlacedAt == Position) return;
        PlacedAt = null;
        props.SetVec2("editor", "position", Position);
        HasStoredPosition = true;
    }

    // Writes only the position and the view choices (SaveViewMetadata) into the .meta and leaves
    // the rest of it as it is (a document moved by DocumentLayout or shown another way, not edited).
    public void SaveLayoutMetadata()
    {
        var metaPath = Path + ".meta";
        var props = PropertySet.LoadFile(metaPath) ?? new PropertySet();
        SavePosition(props);
        SaveViewMetadata(props);
        // Nothing for it (a position of the layout's, view choices as they were): no .meta made.
        if (props.GetGroups().Any() || File.Exists(metaPath)) props.SaveIfChanged(metaPath);
        IsMetaModified = false;
    }

    // Only the position changed since the last save (e.g. Arrange moved an unedited document): the
    // next save writes just the position into the .meta.
    public void MarkLayoutOnlyChange()
    {
        SavedVersion = Version;
        IsMetaModified = true;
    }

    public void LoadMetadata()
    {
        var props = PropertySet.LoadFile(Path + ".meta") ?? new PropertySet();

        HasStoredPosition = props.HasKey("editor", "position");
        Position = Grid.SnapToPixelGrid(props.GetVector2("editor", "position", default));
        var collectionId = props.GetString("editor", "collection", "");
        CollectionId = CollectionManager.GetIdOrDefault(collectionId);
        ShouldExport = CanExport && props.GetBool("editor", "export", true);
        LoadMetadata(props);
    }

    public void Save()
    {
        SavedVersion = Version;

        if (!CanSave)
            return;

        using var stream = new MemoryStream();
        Save(stream);
        File.WriteAllBytes(Path, stream.ToArray());
        OnWritten();
    }

    // Save wrote the file (its .meta may still follow: OnSaved comes after both).
    protected virtual void OnWritten() { }

    protected virtual void Save(Stream stream)
    {
        using var sw = new StreamWriter(stream);
        Save(sw);
        sw.Flush();
    }

    void IChangeHandler.BeginChange() => OnBeginChange();
    void IChangeHandler.NotifyChange() => OnNotifyChange();
    void IChangeHandler.CancelChange() => OnCancelChange();
    void IChangeHandler.EndChange() => OnEndChange();

    protected virtual void OnBeginChange() => Undo.Record(this);
    protected virtual void OnNotifyChange() {}
    protected virtual void OnCancelChange() => Undo.Cancel();
    protected virtual void OnEndChange() {}

    protected void ReportError(string message) => Log.Error($"{Path}: error: {message}");
    protected void ReportError(int line, string message) => Log.Error($"{Path}({line}): error: {message}");
    protected void ReportWarning(string message) => Log.Warning($"{Path}: warning: {message}");
    protected void ReportWarning(int line, string message) => Log.Warning($"{Path}({line}): warning: {message}");

    public void IncrementVersion()
    {
        Version++;
    }

    public virtual void Dispose () 
    {
        IsDisposed = true;
    }

    public void DrawBounds(bool selected=false)
    {
        using (Gizmos.PushState(selected ? EditorLayer.Selection : EditorLayer.Document))
        {
            Graphics.SetTransform(Transform);
            Graphics.SetColor(selected
                ? EditorStyle.Workspace.SelectionColor
                : EditorStyle.Workspace.BoundsColor);
            Gizmos.DrawRect(Bounds, EditorStyle.Workspace.DocumentBoundsLineWidth, outside: true);
        }
    }

    public void DrawOrigin()
    {
        var selected = IsSelected || IsEditing;
        using (Gizmos.PushState(selected ? EditorLayer.Selection : EditorLayer.Document))
            Gizmos.DrawOrigin(selected
                ? EditorStyle.Workspace.OriginColor
                : EditorStyle.Workspace.BoundsColor,
                order: 1);
    }

}
