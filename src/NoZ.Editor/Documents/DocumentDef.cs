//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor;

public class DocumentDef
{
    public required AssetType Type { get; init; }
    public required string Name { get; init; }
    /// <summary>Previous names accepted when reading existing document metadata.</summary>
    public string[] Aliases { get; init; } = [];
    public required string[] Extensions { get; init; }
    public required Func<string?, Document> Factory { get; init; }
    public Func<Document, DocumentEditor>? EditorFactory { get; init; }
    /// <summary>Optional factory shown in the workspace's New menu; receives the click position.</summary>
    public Func<System.Numerics.Vector2, Document?>? CreateNew { get; init; }
    public string[]? AuxiliaryExtensions { get; init; }
    /// <summary>Same-stem files owned only when a matching primary source exists.</summary>
    public string[]? CompanionExtensions { get; init; }
    // Shared files this type's sources may include (e.g. ".hlsli"). A change to one queues
    // every document of the type; each re-exports only if its SourceWriteTimeUtc is newer.
    public string[]? IncludeExtensions { get; init; }
    public Func<Document, bool>? CanEdit { get; init; }
    // Whether the document opens in an editor (Tab, the edit button, --open): a type without
    // an EditorFactory stays in the workspace.
    public bool HasEditor(Document doc) => EditorFactory != null && (CanEdit?.Invoke(doc) ?? true);
    // Whether a source of a shared extension is this type's when its .meta names no
    // document_type (e.g. a .mesh with bones is a SkinnedMesh, one without a Mesh). Null claims all.
    public Func<string, bool>? Claims { get; init; }
    // Work on a source the claim and the load then reuse (e.g. parsing it into a cache), run
    // for every source of the type's extensions on worker threads when the project loads,
    // before discovery claims and creates the documents on the editor thread. Thread-safe; only
    // reads the file; errors are left to the load, which reports them.
    public Action<string>? Prefetch { get; init; }
    public Func<Sprite?>? Icon { get; init; }
    // The folder (under the first source path) New puts a source in; unsaid, the type's name.
    public string? Folder { get; init; }
}

public static class DocumentDef<T> where T : Document
{
    public static DocumentDef Def { get; private set; } = null!;

    public static void Register(DocumentDef def)
    {
        Def = def;
        Project.RegisterDef(def);
    }
}
