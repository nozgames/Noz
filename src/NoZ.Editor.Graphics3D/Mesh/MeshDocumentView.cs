//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a .mesh looks in the workspace and in a list (its thumbnail, MeshThumbnail), its inspectors
//  (the workspace's STATISTICS, the mesh editor's DETAILS) and what opens from it (a prop, a kit's
//  item, a variant's parent). What the mesh holds is MeshDocument's.
//

namespace NoZ.Editor.Graphics3D;

public static partial class MeshDocumentView
{
    private static partial class WidgetIds
    {
        public static partial WidgetId NewVariant { get; }
    }

    internal static Action<MeshDocument>? InspectorActions { get; set; }

    internal static DocumentView View => new()
    {
        Icon = () => EditorAssets.Sprites.AssetIconMesh,
        EditorFactory = doc => new MeshEditor((MeshDocument)doc),
        Draw = doc => Draw((MeshDocument)doc),
        DrawThumbnail = doc => DrawThumbnail((MeshDocument)doc),
        InspectorUI = doc => InspectorUI((MeshDocument)doc),
    };

    public static void Draw(MeshDocument doc)
    {
        if (!doc.Thumbnail.DrawWorkspace(doc.Bounds))
            MeshThumbnail.DrawPlaceholder(doc.Thumbnail, EditorAssets.Sprites.AssetIconMesh);
    }

    public static bool DrawThumbnail(MeshDocument doc)
    {
        if (!doc.Thumbnail.DrawUI())
            UI.Image(EditorAssets.Sprites.AssetIconMesh, EditorStyle.Control.Icon);
        return true;
    }

    // The workspace inspector (the mesh selected, not open): one STATISTICS section, read-only,
    // what the mesh holds and its state, a line only when it applies. Everything that edits the
    // mesh (the entity panel, New variant, props, clips) is the mesh editor's: its outliner, its
    // inspector's ENTITY and DETAILS.
    public static void InspectorUI(MeshDocument doc)
    {
        using (EditorInspector.BeginSection("STATISTICS"))
        {
            if (!EditorInspector.IsSectionCollapsed)
            {
                StatusRowsUI(doc);
                CountRowsUI(doc);
            }
        }
        InspectorActions?.Invoke(doc);
    }

    // The exported mesh's numbers (STATISTICS; the mesh editor's DETAILS, beside the source's
    // own vertices: vertexLabel tells them apart).
    private static void StatisticsRowsUI(MeshDocument doc, string vertexLabel = "Vertices")
    {
        if (doc.Imported == null)
            doc.Thumbnail.Want();     // the statistics come with the thumbnail's geometry
        var valueStyle = EditorStyle.Text.Primary;
        using (EditorInspector.BeginProperty(vertexLabel)) UI.Text($"{doc.VertexCount:N0}", valueStyle);
        using (EditorInspector.BeginProperty("Triangles")) UI.Text($"{doc.IndexCount / 3:N0}", valueStyle);
        MeshStatisticsInspector.DrawChannels(doc.Channels, doc.Imported == null ? "None" : null);
        if (doc.Imported != null)
        {
            var size = doc.Imported.BoundsMax - doc.Imported.BoundsMin;
            using (EditorInspector.BeginProperty("Size")) UI.Text($"{size.X:0.###} x {size.Y:0.###} x {size.Z:0.###}", valueStyle);
        }
        if (doc.ImportOptions.ChangesGeometry)
            using (EditorInspector.BeginProperty("Import")) UI.Text($"height {doc.ImportOptions.Height:0.###}  yaw {doc.ImportOptions.Yaw:0.#}  origin {doc.ImportOptions.Origin}", valueStyle);
        if (doc.TextureSize != Vector2Int.Zero)
            using (EditorInspector.BeginProperty("Texture")) UI.Text($"{doc.Imported?.Texture} {doc.TextureSize.X} × {doc.TextureSize.Y}", valueStyle);
    }

    // The mesh editor's DETAILS, folded at first: what its outliner doesn't show (the sockets,
    // bones, props, clips and warnings are there): the source's vertex and face counts first.
    // body: a variant's Body switch in words (MeshEditor.Body.cs), a row when given.
    internal static void DetailsInspectorUI(this MeshDocument doc, string? body = null)
    {
        using (EditorInspector.BeginSection("DETAILS", defaultCollapsed: true))
        {
            if (EditorInspector.IsSectionCollapsed) return;
            var style = EditorStyle.Text.Primary;
            using (EditorInspector.BeginProperty("Vertices")) UI.Text($"{doc.Source.Vertices.Count:N0}", style);
            using (EditorInspector.BeginProperty("Faces")) UI.Text($"{doc.Source.FaceCount:N0}", style);
            using (EditorInspector.BeginProperty("Palette")) UI.Text(doc.Source.Palette.Length > 0 ? doc.Source.Palette : "none", style);
            using (EditorInspector.BeginProperty("Sharp edges")) UI.Text($"{doc.Source.SharpEdges.Count:N0}", style);
            using (EditorInspector.BeginProperty("Smooth angle")) UI.Text(SmoothAngleText(doc.Source), style);
            if (!string.IsNullOrEmpty(body))
                using (EditorInspector.BeginProperty("Body")) UI.Text(body, style with { Overflow = TextOverflow.Wrap });
            if (doc is SkinnedMeshDocument skinned) SkinnedDetailsRowsUI(skinned);
            StatisticsRowsUI(doc, "Export vertices");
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

    // The DETAILS a rigged mesh adds in the mesh editor (its outliner has the bones, clips,
    // props and the parent): its weights; a variant's overrides, or New variant.
    private static void SkinnedDetailsRowsUI(SkinnedMeshDocument doc)
    {
        var style = EditorStyle.Text.Primary;
        var rig = doc.Rig;
        if (doc.RigError != null)
            using (EditorInspector.BeginProperty("Rig error")) UI.Text(doc.RigError, style);
        using (EditorInspector.BeginProperty("Weighted")) UI.Text($"{rig?.WeightedVertices ?? 0:N0}", style);
        using (EditorInspector.BeginProperty("Unweighted")) UI.Text($"{rig?.UnweightedVertices ?? 0:N0}", style);
        using (EditorInspector.BeginProperty("Max influences")) UI.Text($"{rig?.MaxInfluences ?? 0}", style);
        if (doc.VariantParentPath != null)
        {
            if (doc.Source.IsResolvedVariant)
                using (EditorInspector.BeginProperty("Overrides"))
                    UI.Text(doc.Source.RagdollOverrides is { } overrides ? (overrides.Bodies.Count == 1 ? "1 ragdoll body" : $"{overrides.Bodies.Count} ragdoll bodies") : "none", style);
            if (doc.Source.Kit is { } kit)
            {
                var wrap = EditorStyle.Text.Secondary with { Overflow = TextOverflow.Wrap };
                using (EditorInspector.BeginProperty("Items"))
                    UI.Text(kit.Items.Length == 0 ? "none" : $"{kit.Items.Length}: {string.Join(", ", kit.ItemFiles.Select(System.IO.Path.GetFileNameWithoutExtension))}", style with { Overflow = TextOverflow.Wrap });
                using (EditorInspector.BeginProperty("Hidden faces"))
                    UI.Text(doc.Source.Items is { Cover: false } ? "none (cover off)" : $"{kit.HiddenFaceCount:N0} of the body's {kit.HiddenParentFaces.Length:N0}", style);
                using (EditorInspector.BeginProperty("Kit"))
                    UI.Text($"The surface is the body's and the items': {doc.KitEditHint()} to edit it", wrap);
            }
        }
        else if (doc.Source.IsRigged && doc.SourceError == null)
        {
            using (EditorInspector.BeginProperty(""))
                if (UI.Button(WidgetIds.NewVariant, "New variant", EditorStyle.Button.Secondary) && doc.CreateVariant() is { } created)
                    Workspace.BeginEditNextFrame(created);
            EditorInspector.Tooltip(WidgetIds.NewVariant, "A mesh with its own surface on this one's bones, clips and ragdoll (`name_variant.mesh` beside it)");
        }
    }

    // Errors, warnings and what the file and its export are waiting for.
    private static void StatusRowsUI(MeshDocument doc)
    {
        var style = EditorStyle.Text.Primary;
        var errorStyle = style with { Color = EditorStyle.ErrorColor, Overflow = TextOverflow.Wrap };
        var warningStyle = EditorStyle.Text.Secondary with { Overflow = TextOverflow.Wrap };
        if (doc.SourceError != null)
            using (EditorInspector.BeginProperty("Error")) UI.Text(doc.SourceError, errorStyle);
        if (doc.RigError != null)
            using (EditorInspector.BeginProperty("Rig error")) UI.Text(doc.RigError, errorStyle);
        if (doc.ImportError != null && doc.ImportError != doc.SourceError && doc.ImportError != doc.RigError)
            using (EditorInspector.BeginProperty("Export error")) UI.Text(doc.ImportError, errorStyle);
        if (doc.EntityError != null)
            using (EditorInspector.BeginProperty("Entity error")) UI.Text(doc.EntityError, errorStyle);
        if (doc.Diagnostics.Count > 0)
        {
            using (EditorInspector.BeginProperty("Warnings")) UI.Text($"{doc.Diagnostics.Count}", style);
            for (var i = 0; i < doc.Diagnostics.Count && i < 3; i++)
            {
                var d = doc.Diagnostics[i];
                using (EditorInspector.BeginProperty(d.Where(doc.Source.File))) UI.Text(d.Message, warningStyle);
            }
        }
        var status = new List<string>(3);
        if (doc.IsModified) status.Add("unsaved changes");
        if (doc.OutsideNote.Length > 0) status.Add(doc.OutsideNote);
        if (!doc.ShouldExport) status.Add("not exported");
        else if (doc.IsQueuedForExport) status.Add("exporting");
        if (status.Count > 0)
            using (EditorInspector.BeginProperty("Status")) UI.Text(string.Join(", ", status), style);
    }

    private static void CountRowsUI(MeshDocument doc)
    {
        var style = EditorStyle.Text.Primary;
        var source = doc.Source;
        using (EditorInspector.BeginProperty("Vertices")) UI.Text($"{source.Vertices.Count:N0}", style);
        using (EditorInspector.BeginProperty("Faces")) UI.Text($"{source.FaceCount:N0}", style);
        if (source.SharpEdges.Count > 0)
            using (EditorInspector.BeginProperty("Sharp edges")) UI.Text($"{source.SharpEdges.Count:N0}", style);
        if (source.Items == null)
            using (EditorInspector.BeginProperty("Smooth angle")) UI.Text(SmoothAngleText(source), style);
        if (doc.ImportedBounds is { } bounds)
        {
            var size = bounds.Max - bounds.Min;
            using (EditorInspector.BeginProperty("Size")) UI.Text($"{size.X:0.###} x {size.Y:0.###} x {size.Z:0.###}", style);
        }
        using (EditorInspector.BeginProperty("Palette")) UI.Text(source.Palette.Length > 0 ? source.Palette : "none", style);
        if (doc.VariantParentPath is { } parent)
            using (EditorInspector.BeginProperty("Variant of"))
                UI.Text(System.IO.Path.GetFileNameWithoutExtension(parent) + (source.IsResolvedVariant ? "" : " (not found)"), style);
        if (doc.KitItemPaths.Count > 0)
            using (EditorInspector.BeginProperty("Wears"))
                UI.Text(string.Join(", ", doc.KitItemPaths.Select(System.IO.Path.GetFileNameWithoutExtension)), style with { Overflow = TextOverflow.Wrap });
        if (source.Sockets.Count > 0)
            using (EditorInspector.BeginProperty("Sockets")) UI.Text($"{source.Sockets.Count}", style);
        if (source.IsRigged)
        {
            var deform = 0;
            foreach (var bone in source.Bones)
                if (bone.Deform) deform++;
            using (EditorInspector.BeginProperty("Bones")) UI.Text(deform == source.Bones.Count ? $"{source.Bones.Count}" : $"{source.Bones.Count} ({deform} deform)", style);
            if (doc.Rig is { } rig)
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
        if (doc.Entity is { } entity)
            using (EditorInspector.BeginProperty("Entity"))
                UI.Text((entity.Kind.Length > 0 ? entity.Kind : "(no kind)") + (entity.Boxes.Count == 1 ? ", 1 box" : $", {entity.Boxes.Count} boxes"), style);
    }

    // ---- the thumbnail ----

    internal static MeshThumbnail CreateThumbnail(MeshDocument doc) => new(doc, token => PrepareThumbnailAsync(doc, token));

    // The thumbnail's geometry (editor thread; the work runs on workers): the exported asset when
    // the mesh exports one; otherwise (a kit piece, a rigged .mesh) from the document's import (SourceImport: when it isn't there
    // yet the icon stays, and the import landing draws it). Statistics come along when the
    // session has none. A mesh with props: its import, and each prop's once it is there, without
    // the props its outliner's eyes hide (MeshKitHidden, read here: the workers get a copy).
    private static Task<ThumbnailGeometry?> PrepareThumbnailAsync(MeshDocument doc, CancellationToken cancellationToken)
    {
        var library = doc.LibraryPath;
        var preview = doc.PreviewTexture;
        var view = doc is SkinnedMeshDocument ? ThumbnailView.Character : ThumbnailView.Object;
        if (doc.Source.PropBindings.Count == 0 && doc.ShouldExport && File.Exists(library))
            return MeshThumbnail.ParseAsync(() =>
            {
                Mesh mesh;
                using (var stream = File.OpenRead(library))
                    mesh = Mesh.Read(stream, doc.Name);
                var textureSize = MeshThumbnail.LibraryTextureSize(mesh.Texture);
                return MeshThumbnail.FromMesh(mesh.Vertices, mesh.Indices, view, preview.Length > 0 ? preview : mesh.Texture, loaded: () => doc.TakeExported(mesh, textureSize));
            }, cancellationToken);

        // The import as it is (an old one until a new one lands, which draws it again).
        if (!doc.IsSourceImportCurrent) doc.RequestSourceImport();
        if (doc.SourceImport is { Source: { PropBindings.Count: > 0 } holder } held)
            return PrepareHolderThumbnailAsync(doc, held.Mesh, holder, preview, view, cancellationToken);
        var imported = doc.Imported;
        return imported == null
            ? Task.FromResult<ThumbnailGeometry?>(null)
            : MeshThumbnail.ParseAsync(() => MeshThumbnail.FromMesh(imported.Vertices, imported.Indices, view,
                preview.Length > 0 ? preview : imported.Texture), cancellationToken);
    }

    private static async Task<ThumbnailGeometry?> PrepareHolderThumbnailAsync(MeshDocument doc, ImportedMesh own, MeshFile holder, string preview, ThumbnailView view, CancellationToken cancellationToken)
    {
        var yaw = doc.ImportOptions.Yaw;
        var hidden = MeshKitHidden.For(doc.Name).Props().ToHashSet(StringComparer.Ordinal);
        var texture = preview.Length > 0 ? preview : own.Texture;
        var imports = await Task.WhenAll(holder.PropBindings.Select(MeshPropImports.Request)).WaitAsync(cancellationToken).ConfigureAwait(false);
        return await MeshThumbnail.ParseAsync(() =>
            MeshThumbnail.FromHolder(own, texture, MeshPropPreview.AtRest(holder, RigImporter.BuildRig(holder, []), imports, hidden), yaw, view), cancellationToken).ConfigureAwait(false);
    }

    // ---- what opens from it ----

    // A prop's document opens in its editor (next frame). False when the project hasn't it.
    public static bool OpenProp(this SkinnedMeshDocument doc, string name)
    {
        var prop = doc.Source.PropBindings.Find(p => p.Name == name);
        var document = prop == null ? null : Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, prop.File));
        if (document == null)
        {
            Log.Info(prop == null ? $"{doc.Name}: no prop `{name}`" : $"{doc.Name}: no document {prop.File} in the project");
            return false;
        }
        OpenFromHere(doc, document, MeshEditor.PropContext, name);
        return true;
    }

    // A kit's item (by index) opens in its editor (next frame). False when the project hasn't it.
    public static bool OpenItem(this SkinnedMeshDocument doc, int index)
    {
        if ((uint)index >= (uint)doc.KitItemPaths.Count)
        {
            Log.Info($"{doc.Name}: no item {index}");
            return false;
        }
        var path = doc.KitItemPaths[index];
        var document = Project.Documents.OfType<MeshDocument>().FirstOrDefault(d => MeshFile.SamePath(d.Path, path));
        if (document == null)
        {
            Log.Info($"{doc.Name}: no document {path} in the project");
            return false;
        }
        OpenFromHere(doc, document, MeshEditor.ItemContext, document.Name);
        return true;
    }

    // A variant's parent opens in its editor (next frame). False when there is none.
    public static bool OpenParent(this SkinnedMeshDocument doc)
    {
        if (doc.ParentDocument is not { } parent)
        {
            Log.Info(doc.VariantParentPath == null ? $"{doc.Name}: not a variant" : $"{doc.Name}: no parent document {doc.VariantParentPath} in the project");
            return false;
        }
        OpenFromHere(doc, parent, doc.ParentNestedContext(parent));
        return true;
    }

    // The parent as this document refers to it: a kit's body is edited in the kit as one of its
    // modes, not as a document of its own (MeshEditor.KitBody.cs): seamless.
    public static NestedContext ParentNestedContext(this SkinnedMeshDocument doc, Document parent) => new(MeshEditor.ParentContext, parent.Name) { Seamless = doc.Source.IsKit };

    private static void OpenFromHere(SkinnedMeshDocument doc, Document document, string kind, string name) => OpenFromHere(doc, document, new NestedContext(kind, name));

    // Opened from this document's editor: nested in it (docs/NestedEditors.md); from
    // elsewhere (a script with no editor on this document): a root, as before.
    private static void OpenFromHere(SkinnedMeshDocument doc, Document document, NestedContext context)
    {
        if (Workspace.ActiveEditor is { } editor && editor.Document == doc && editor.OpenNested(document, context)) return;
        Workspace.BeginEditNextFrame(document);
    }

    // ---- script verb ----

    internal static void RegisterScriptVerb() => EditorAutomation.RegisterVerb("meshimports", RunImportsVerb);

    // meshimports [reset|expect <n>]: the imports run (since the last reset) and each mesh
    // document's import (revision, current or pending); expect fails unless n ran since the reset.
    private static int _importsAtReset;

    private static string? RunImportsVerb(string[] a)
    {
        const string usage = "meshimports [reset|expect <n>]";
        if (a.Length == 2 && a[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
        {
            _importsAtReset = MeshDocument.SourceImports;
            Log.Info($"meshimports: reset at {_importsAtReset}");
            return null;
        }
        int? expect = null;
        if (a.Length == 3 && a[1].Equals("expect", StringComparison.OrdinalIgnoreCase) && int.TryParse(a[2], out var n)) expect = n;
        else if (a.Length != 1) return usage;
        var since = MeshDocument.SourceImports - _importsAtReset;
        var lines = new System.Text.StringBuilder();
        foreach (var document in Project.Documents)
        {
            if (document is not MeshDocument mesh) continue;
            lines.Append($"\n  {mesh.Name}: {mesh.SourceImportCount} imports, revision {mesh.SourceImportRevision}, " +
                (mesh.IsSourceImportCurrent ? "current" : mesh.IsSourceImportPending ? "pending" : mesh.SourceImport != null ? "stale" : "none") +
                (mesh.SourceImport is { } import ? FormattableString.Invariant($", {import.Mesh.Vertices.Length} vertices, sources {(import.Sources != null ? "yes" : "no")}") : ""));
        }
        Log.Info($"meshimports: {MeshDocument.SourceImports} run, {since} since the reset; props imported by editors {MeshPropImports.ImportedHere}{lines}");
        return expect is { } e && e != since ? $"meshimports: expected {e} imports since the reset, {since} ran" : null;
    }
}
