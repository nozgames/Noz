//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Editor.Graphics3D;

// A prop's import, by its file: its document's (any host with a project); tests and hosts
// without one name the documents (Documents).
public static class MeshPropImports
{
    public static Func<string, MeshDocument?>? Documents { get; set; }
    private static int _importedHere;
    public static int ImportedHere => _importedHere;

    public static MeshDocument? FindDocument(string file)
    {
        if (Documents != null) return Documents(file);
        foreach (var document in Project.Documents)
            if (document is MeshDocument mesh && MeshFile.SamePath(mesh.Path, file))
                return mesh;
        return null;
    }

    // The import a binding is drawn with: its document's when that is of the geometry the holder
    // resolved (an old one until the new one lands), asking for the new one when it isn't current;
    // null while it is coming. No document: imported here, as the export would.
    public static MeshSourceImport? Take(MeshPropBinding binding, out MeshDocument? document)
    {
        document = FindDocument(binding.File);
        if (document == null) return ImportHere(binding);
        if (Live(binding, document) is { } live) return live;
        if (!document.IsSourceImportCurrent) document.RequestSourceImport();
        return document.SourceImport is { } import && import.Fits(binding.Mesh) ? import : null;
    }

    // The import of a binding's file as it is on disk, when it is there (a thumbnail's, which shows
    // what is saved); null: the file doesn't import. Editor thread.
    public static Task<MeshSourceImport?> Request(MeshPropBinding binding) =>
        FindDocument(binding.File) is { } document ? document.RequestSourceImport() : Task.FromResult<MeshSourceImport?>(ImportHere(binding));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MeshDocument, MeshSourceImport> _live = new();

    // A prop's document with unsaved edits (a nested editor's, docs/NestedEditors.md): imported
    // here from the document as it is (its file's import doesn't have them), again when it
    // changes; null when unmodified (the file's import) or a skinned prop's vertices changed in
    // number (its joints no longer fit the holder's binding: the file's until saved).
    public static MeshSourceImport? Live(MeshPropBinding binding, MeshDocument? document)
    {
        if (document is not MeshDocument { IsModified: true } native) return null;
        if (binding.Rig != null && native.Source.Vertices.Count != binding.Mesh.Vertices.Count) return null;
        return Edited(native, $"prop `{binding.Name}`");
    }

    // A document's unsaved edits imported here (with each vertex's source vertex and each
    // triangle's face), once per Source: what a parent that draws the document shows of it (a
    // holder's prop, a variant's Body preview, MeshBodyPreview). Null when it is unmodified (its
    // file's import is it) or as edited it doesn't import (what: who asks, for the warning).
    public static MeshSourceImport? Edited(MeshDocument document, string what)
    {
        if (!document.IsModified) return null;
        var source = document.Source;
        if (_live.TryGetValue(document, out var known) && ReferenceEquals(known.Source, source)) return known;
        Interlocked.Increment(ref _importedHere);
        MeshDocument.CountSourceImport();
        var diagnostics = new List<MeshDiagnostic>();
        var palette = MeshDocument.ResolvePalette(source.Palette, document.Path, diagnostics);
        var sources = new List<int>();
        var faces = new List<int>();
        MeshSourceImport import;
        try
        {
            var imported = MeshImporter.Import(source, palette, document.Name, diagnostics, sources, triangleFaces: faces);
            import = new MeshSourceImport { Mesh = imported, Sources = [.. sources], TriangleFaces = [.. faces], Source = source, Diagnostics = diagnostics };
        }
        catch (Exception e) when (e is InvalidDataException or KdlException)
        {
            Log.Warning($"{what}: {document.Name} as edited doesn't import ({e.Message}): its file's");
            return null;
        }
        _live.AddOrUpdate(document, import);
        return import;
    }

    private static MeshSourceImport ImportHere(MeshPropBinding binding)
    {
        Interlocked.Increment(ref _importedHere);
        MeshDocument.CountSourceImport();
        var diagnostics = new List<MeshDiagnostic>();
        var palette = MeshDocument.ResolvePalette(binding.Mesh.Palette, binding.Mesh.File, diagnostics);
        var sources = new List<int>();
        var imported = MeshImporter.Import(binding.Mesh, palette, binding.Asset, diagnostics, sources);
        return new MeshSourceImport { Mesh = imported, Sources = [.. sources], Source = binding.Mesh, Diagnostics = diagnostics };
    }
}
