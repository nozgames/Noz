//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged `.mesh` (a top-level `bones` node; docs/MeshFormat.md, "Rig"): edited like any
//  .mesh (MeshDocument, MeshEditor), exported as the SkinnedMesh asset the game loads
//  (artifacts/assets/skinnedmesh/<name>): RigImporter's skeleton, weights, the ragdoll (an optional
//  chunk) and the listed `.anim` clips baked at the .meta's animation_rate, then the [mesh]
//  options (yaw, height, origin) through the root transform. The texture is the palette
//  (texture = false: none).
//
//  The workspace's thumbnail and statistics are the static import of the rest pose (MeshDocument),
//  on the palette and seen from the front (ThumbnailView.Character).
//  Rig problems are diagnostics as the mesh's are; a rig that can't be built (a parent cycle, an
//  unknown parent, too many bones) or a ragdoll error (RigImporter.BuildRagdoll) fails the
//  export with its file(line,col).
//
//  A variant (`parent "<path>"`, MeshFile.Variant.cs) is a skinned mesh too (only rigged
//  meshes have variants): it exports its own surface on the parent's skeleton, clips (with their
//  edits) and ragdoll (with its overrides), resolved here at import, so the game sees one
//  complete SkinnedMesh per variant. The parent .mesh and its .anim files are its source
//  dependencies (SourceDependencies, SourceWriteTimeUtc): a change to one re-exports it. The
//  mesh editor's DETAILS shows a variant's overrides and on a rigged mesh that is not a variant
//  a "New variant" button (CreateVariant: `<name>_variant.mesh` beside it, the surface and
//  weights copied, the .meta's import settings copied without a workspace position; then it
//  opens). The workspace inspector only names the parent (MeshDocument's STATISTICS).
//
//  A kit (a variant with `items`, MeshFile.Kit.cs) exports the same way: Resolve composes its
//  surface (the parent's without the faces hidden under the items, then each item's), so the
//  game gets one SkinnedMesh and knows nothing of kits. Its items are source dependencies too
//  (KitItemPaths): a saved item re-exports every kit that wears it. DETAILS shows the items and
//  how many of the body's faces they hide; OpenItem opens one.
//


namespace NoZ.Editor.Graphics3D;

public sealed partial class SkinnedMeshDocument : MeshDocument
{
    private static partial class WidgetIds
    {
        public static partial WidgetId NewVariant { get; }
    }

    public static new void RegisterDef()
    {
        DocumentDef<SkinnedMeshDocument>.Register(new DocumentDef
        {
            Type = SkinnedMesh.Type,
            Name = "SkinnedMesh",
            Aliases = ["NativeSkinnedMesh"],       // the name .meta files written before it lost its prefix hold
            Extensions = [MeshFile.Extension],
            Factory = _ => new SkinnedMeshDocument(),
            Claims = HasBones,
            Prefetch = MeshFile.Prefetch,
            EditorFactory = document => new MeshEditor((MeshDocument)document),
            Icon = () => EditorAssets.Sprites.AssetIconMesh,
        });
        SkinnedCompare.RegisterVerb();
    }

    // Whether a .mesh has a top-level `bones` node, or is a variant (`parent`: its parent's
    // bones). Text that isn't KDL: no, it is a static mesh that reports its error. Read through
    // the shared parse (MeshFile.LoadShared: the document's load then reads it again for free);
    // a file that doesn't parse as a mesh is asked of its KDL alone.
    public static bool HasBones(string path)
    {
        try
        {
            var mesh = MeshFile.LoadShared(path);
            return mesh.HasBonesNode || mesh.Parent != null;
        }
        catch (Exception e) when (e is not (IOException or UnauthorizedAccessException)) { }
        try
        {
            var document = KdlDocument.Parse(Utf8.GetString(StripBom(File.ReadAllBytes(path))), path);
            return document.Node("bones") != null || document.Node("parent") != null;
        }
        catch (KdlException)
        {
            return false;
        }
    }

    // The palette, every listed clip (a variant's layer and the parent's clip under it), a
    // variant's parent (its clips are listed: the parent's and its own),
    // every prop file (nested ones too) and the props' own clips: a change to one re-exports the mesh.
    public override IEnumerable<string> SourceDependencies
    {
        get
        {
            foreach (var path in base.SourceDependencies) yield return path;
            foreach (var clip in Source.AllClipFiles()) yield return clip;
            foreach (var prop in Source.PropFiles) yield return prop;
            foreach (var clip in Source.PropClipFiles()) yield return clip;
        }
    }

    public override DateTime SourceWriteTimeUtc
    {
        get
        {
            var newest = base.SourceWriteTimeUtc;
            foreach (var path in Source.AllClipFiles())
                if (File.Exists(path) && File.GetLastWriteTimeUtc(path) > newest) newest = File.GetLastWriteTimeUtc(path);
            if (VariantParentPath is { } parent && File.Exists(parent) && File.GetLastWriteTimeUtc(parent) > newest)
                newest = File.GetLastWriteTimeUtc(parent);
            foreach (var item in KitItemPaths)
                if (File.Exists(item) && File.GetLastWriteTimeUtc(item) > newest) newest = File.GetLastWriteTimeUtc(item);
            foreach (var prop in Source.PropFiles)
                if (File.Exists(prop) && File.GetLastWriteTimeUtc(prop) > newest) newest = File.GetLastWriteTimeUtc(prop);
            foreach (var clip in Source.PropClipFiles())
                if (File.Exists(clip) && File.GetLastWriteTimeUtc(clip) > newest) newest = File.GetLastWriteTimeUtc(clip);
            return newest;
        }
    }

    protected override ThumbnailView ThumbnailView => ThumbnailView.Character;

    // The static import (MeshDocument.ImportFile: a consumer's) adds what the rig says.
    protected override void AddImportDiagnostics(MeshFile mesh, List<MeshDiagnostic> diagnostics)
    {
        try { AddRigDiagnostics(mesh, diagnostics); }
        catch (InvalidDataException e) { diagnostics.Add(new MeshDiagnostic(Path, 0, 0, e.Message)); }
    }

    private static void AddRigDiagnostics(MeshFile mesh, List<MeshDiagnostic> diagnostics)
    {
        var rig = RigImporter.BuildRig(mesh, diagnostics);
        RigImporter.BuildRagdoll(mesh, rig, diagnostics);
        RigImporter.BuildSockets(mesh, rig);
        RigImporter.BuildCameras(mesh, rig);
        RigImporter.BuildProps(mesh, rig, diagnostics);
    }

    // The file on disk as the SkinnedMesh asset's data, with the .meta's options (any thread:
    // reads only the files). rest: the static import at rest it is made from (before the
    // options; each vertex's source vertex), which is the document's import (SourceImport).
    public ImportedSkinnedMesh ImportSkinned(PropertySet meta, List<MeshDiagnostic> diagnostics, Action<MeshSourceImport>? rest = null)
    {
        var options = MeshImportOptions.FromMeta(meta);
        // A variant on its parent's rig, clips and ragdoll (an unresolvable one fails the export).
        var mesh = MeshFile.Resolve(MeshFile.LoadShared(Path));
        diagnostics.AddRange(mesh.Diagnostics);
        var palette = ResolvePalette(mesh.Palette, mesh.File, diagnostics);
        var triangleFaces = rest == null ? null : new List<int>();
        var imported = RigImporter.Import(mesh, palette, Name, options.AnimationRate, diagnostics,
            rest == null ? null : (atRest, sources) => rest(new MeshSourceImport { Mesh = atRest, Sources = [.. sources], TriangleFaces = [.. triangleFaces!], Source = mesh, Diagnostics = diagnostics }),
            triangleFaces);
        return options.Apply(imported);
    }

    // The SkinnedMesh asset; its static import at rest becomes the document's (SourceImport).
    public override void Export(string outputPath, PropertySet meta)
    {
        var diagnostics = new List<MeshDiagnostic>();
        MeshSourceImport? rest = null;
        var options = MeshImportOptions.FromMeta(meta);
        CountSourceImport();
        ImportedSkinnedMesh imported;
        try { imported = ImportSkinned(meta, diagnostics, r => rest = r); }
        catch (Exception)
        {
            SourceImportFailed();
            throw;
        }
        TakeDiagnostics(diagnostics);
        if (rest != null) SetSourceImport(rest, options.Apply(rest.Mesh));
        AnimationClip3D[] clips = options.Clips ? imported.Clips : [];
        if (clips.Length != imported.Clips.Length && imported.Props.Any(p => p.HasClip))
            throw new InvalidDataException($"{Name}: `clips = false`, but its props have clips of their own, which go by the mesh's.");
        using (var stream = File.Create(outputPath))
            SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents,
                imported.InverseBindMatrices, imported.RestPose, imported.RootTransform, clips,
                imported.BoundsMin, imported.BoundsMax, options.Texture ? imported.SharedTexture : null, imported.Ragdoll, imported.Sockets, imported.Props, imported.Cameras, imported.Effects, options.Shine);
        Log.Info($"{Name}: {imported.Vertices.Length} vertices, {imported.JointNames.Length} joints, " +
            (imported.Ragdoll != null ? $"ragdoll {imported.Ragdoll.BodyCount} bodies, " : "") +
            (imported.Sockets.Length > 0 ? $"{imported.Sockets.Length} sockets, " : "") +
            (imported.Cameras.Length > 0 ? $"cameras {string.Join(", ", imported.Cameras.Select(c => c.Name))}, " : "") +
            (imported.Props.Length > 0 ? $"props {string.Join(", ", imported.Props.Select(p => p.Name))}, " : "") +
            (imported.Effects.Length > 0 ? $"effects {string.Join(", ", imported.Effects.Select(e => e.Name))}, " : "") + (clips.Length == 0 ? "no clips" : "clips ") +
            string.Join(", ", clips.Select(c => $"{c.Name} ({c.FrameCount} frames, {c.RootSpeed:0.###} m/s)")));
    }

    // The DETAILS a rigged mesh adds in the mesh editor (its outliner has the bones, clips,
    // props and the parent): its weights; a variant's overrides, or New variant.
    protected override void DetailsInspectorRowsUI()
    {
        var style = EditorStyle.Text.Primary;
        var rig = Rig;
        if (RigError != null)
            using (EditorInspector.BeginProperty("Rig error")) UI.Text(RigError, style);
        using (EditorInspector.BeginProperty("Weighted")) UI.Text($"{rig?.WeightedVertices ?? 0:N0}", style);
        using (EditorInspector.BeginProperty("Unweighted")) UI.Text($"{rig?.UnweightedVertices ?? 0:N0}", style);
        using (EditorInspector.BeginProperty("Max influences")) UI.Text($"{rig?.MaxInfluences ?? 0}", style);
        if (VariantParentPath != null)
        {
            if (Source.IsResolvedVariant)
                using (EditorInspector.BeginProperty("Overrides"))
                    UI.Text(Source.RagdollOverrides is { } overrides ? (overrides.Bodies.Count == 1 ? "1 ragdoll body" : $"{overrides.Bodies.Count} ragdoll bodies") : "none", style);
            if (Source.Kit is { } kit)
            {
                var wrap = EditorStyle.Text.Secondary with { Overflow = TextOverflow.Wrap };
                using (EditorInspector.BeginProperty("Items"))
                    UI.Text(kit.Items.Length == 0 ? "none" : $"{kit.Items.Length}: {string.Join(", ", kit.ItemFiles.Select(System.IO.Path.GetFileNameWithoutExtension))}", style with { Overflow = TextOverflow.Wrap });
                using (EditorInspector.BeginProperty("Hidden faces"))
                    UI.Text(Source.Items is { Cover: false } ? "none (cover off)" : $"{kit.HiddenFaceCount:N0} of the body's {kit.HiddenParentFaces.Length:N0}", style);
                using (EditorInspector.BeginProperty("Kit"))
                    UI.Text($"The surface is the body's and the items': {KitEditHint()} to edit it", wrap);
            }
        }
        else if (Source.IsRigged && SourceError == null)
        {
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.NewVariant, "New variant", EditorStyle.Button.Secondary) && CreateVariant() is { } created)
                    Workspace.BeginEditNextFrame(created);
            EditorInspector.Tooltip(WidgetIds.NewVariant, "A mesh with its own surface on this one's bones, clips and ragdoll (`name_variant.mesh` beside it)");
        }
    }

    // A prop's document opens in its editor (next frame). False when the project hasn't it.
    public bool OpenProp(string name)
    {
        var prop = Source.PropBindings.Find(p => p.Name == name);
        var document = prop == null ? null : Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, prop.File));
        if (document == null)
        {
            Log.Info(prop == null ? $"{Name}: no prop `{name}`" : $"{Name}: no document {prop.File} in the project");
            return false;
        }
        OpenFromHere(document, MeshEditor.PropContext, name);
        return true;
    }

    // A kit's item (by index) opens in its editor (next frame). False when the project hasn't it.
    public bool OpenItem(int index)
    {
        if ((uint)index >= (uint)KitItemPaths.Count)
        {
            Log.Info($"{Name}: no item {index}");
            return false;
        }
        var path = KitItemPaths[index];
        var document = Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, path));
        if (document == null)
        {
            Log.Info($"{Name}: no document {path} in the project");
            return false;
        }
        OpenFromHere(document, MeshEditor.ItemContext, document.Name);
        return true;
    }

    // ---- variants ----

    // The parent's document (a variant's), if the project has it.
    public MeshDocument? ParentDocument =>
        VariantParentPath is { } path
            ? Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, path))
            : null;

    // A variant's parent opens in its editor (next frame). False when there is none.
    public bool OpenParent()
    {
        if (ParentDocument is not { } parent)
        {
            Log.Info(VariantParentPath == null ? $"{Name}: not a variant" : $"{Name}: no parent document {VariantParentPath} in the project");
            return false;
        }
        OpenFromHere(parent, ParentNestedContext(parent));
        return true;
    }

    // The parent as this document refers to it: a kit's body is edited in the kit as one of its
    // modes, not as a document of its own (MeshEditor.KitBody.cs): seamless.
    public NestedContext ParentNestedContext(Document parent) => new(MeshEditor.ParentContext, parent.Name) { Seamless = Source.IsKit };

    private void OpenFromHere(Document document, string kind, string name) => OpenFromHere(document, new NestedContext(kind, name));

    // Opened from this document's editor: nested in it (docs/NestedEditors.md); from
    // elsewhere (a script with no editor on this document): a root, as before.
    private void OpenFromHere(Document document, NestedContext context)
    {
        if (Workspace.ActiveEditor is { } editor && editor.Document == this && editor.OpenNested(document, context)) return;
        Workspace.BeginEditNextFrame(document);
    }

    // The default name of a new variant: `<name>_variant`, then `_variant_2`, ... beside the file.
    public string VariantName()
    {
        var folder = System.IO.Path.GetDirectoryName(Path) ?? "";
        for (var i = 1; ; i++)
        {
            var name = i == 1 ? $"{Name}_variant" : $"{Name}_variant_{i}";
            if (!File.Exists(System.IO.Path.Combine(folder, name + MeshFile.Extension))) return name;
        }
    }

    // A new variant of this mesh (as saved): its surface and weights, `parent` naming this file,
    // the .meta's settings without the workspace position; written beside it and added to the
    // project. Null (logged) when it can't be: a variant (one level), no rig, a name taken.
    public SkinnedMeshDocument? CreateVariant(string? name = null)
    {
        var path = WriteVariant(name, out var error);
        if (path == null)
        {
            Log.Info($"new variant: {error}");
            return null;
        }
        var document = Project.AddWrittenFile(path, SkinnedMesh.Type) as SkinnedMeshDocument;
        if (document == null) Log.Warning($"new variant: {path} written, but the project has no document for it");
        else Log.Info($"new variant: {document.Name} of {Name} ({path})");
        return document;
    }

    // The files of a new variant (no project needed; tests). Null with the reason when refused.
    public string? WriteVariant(string? name, out string? error)
    {
        error = null;
        MeshFile own;
        try { own = MeshFile.Parse(Utf8.GetString(StripBom(File.ReadAllBytes(Path))), Path); }
        catch (Exception e) when (e is KdlException or IOException)
        {
            error = $"{Name} doesn't read: {e.Message}";
            return null;
        }
        if (own.IsVariant)
        {
            error = $"{Name} is a variant itself; a variant's parent must have its own rig (one level)";
            return null;
        }
        if (!own.IsRigged)
        {
            error = $"{Name} has no bones; only a rigged mesh can have variants";
            return null;
        }
        name ??= VariantName();
        if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
        {
            error = $"`{name}` isn't a file name";
            return null;
        }
        var path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? "", name + MeshFile.Extension);
        if (File.Exists(path))
        {
            error = $"{path} exists already";
            return null;
        }
        var variant = own.Copy();
        variant.Parent = System.IO.Path.GetFileName(Path);
        variant.Bones = [];
        variant.Clips = [];
        variant.OwnClips = [];
        variant.Sockets = [];
        variant.Cameras = [];
        variant.Props = [];
        variant.Ragdoll = null;
        variant.RagdollOverrides = null;
        variant.File = path;
        // The import settings (yaw, height, export, collection, ...) but not where it sits; the
        // .meta first, so the new file is never seen without it.
        var meta = PropertySet.LoadFile(Path + ".meta") ?? new PropertySet();
        meta.RemoveKey("editor", "position");
        meta.Save(path + ".meta");
        File.WriteAllBytes(path, Utf8.GetBytes(variant.Write()));
        return path;
    }
}
