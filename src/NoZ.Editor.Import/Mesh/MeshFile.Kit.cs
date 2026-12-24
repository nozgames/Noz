//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Mesh kits (docs/MeshFormat.md, "Kits"): a variant that wears items instead of having a
//  surface of its own. A character the game draws is a bare body plus what it wears, as one
//  SkinnedMesh; the kit names the pieces and the import puts them together, so a change to an
//  item is in every kit that wears it at the next import.
//
//      version 1
//      parent "figure.mesh"
//      palette palette
//      items {
//          item "figure/items/tunic.mesh"
//          item "figure/items/helmet.mesh"
//      }
//
//  `items [cover=#false] [margin=<metres>] { item "<path>" ... }`: only in a variant, which then
//  has no `vertices`, `faces` or `edges` (errors at the node, Parse). An item is a path relative
//  to the kit's file to a variant of the same parent that is not a kit.
//
//  Resolve (MeshFile.Variant.cs: ResolveWith) reads the items and composes the surface the
//  importer exports and the editor shows:
//
//    the parent's vertices with their weights, its face groups (gradient, tones, smooth flags,
//    parts) and sharp edges, then each item's in order, its vertex indices offset.
//
//    Parent faces hidden under the items are left out: SurfaceCover.HiddenFaces(the parent's
//    positions, every parent face as a polygon, the items' positions and the triangles of their
//    drawn faces together (triangulated as the importer does), margin); margin is the node's, else
//    SurfaceCover.DefaultMargin of the parent's positions; `cover=#false` leaves none out. A part
//    that is never drawn (collision, shot) is never left out. Kit.HiddenParentFaces says which.
//
//    Parent vertices no remaining face uses aren't in it, nor are faces the importer skips
//    anyway (a vertex index out of range or used twice) and sharp edges that are no edge of a
//    remaining face. Kit.ParentVertices and Kit.ParentFaces map the parent's to the composed
//    ones; an item's vertex v is Kit.ItemFirstVertex[i] + v.
//
//  Items give surface and weights only: an item's ragdoll overrides are not the kit's. The kit's
//  own `ragdoll` block overrides its parent's bodies as any variant's does.
//
//  Errors (InvalidDataException, file(line,col) at the `item` node; nothing resolves): an item
//  that is missing, doesn't read, is not a variant, is a variant of another parent, is a kit, is
//  listed twice, or has a weight on a bone the parent lacks (the item's own error with its file
//  and line, after the kit's). Warnings (Diagnostics): an item on another palette than the kit's,
//  an item without faces.
//
//  Write on a kit writes `parent`, `palette`, its ragdoll overrides and `items`: never the
//  composed surface. Own drops it (and Rebase composes again, the items read again).
//
//  A composition is kept (Compositions) for as long as the parent's and the items' surfaces are
//  the ones it was made from: a document's load, its import and its export ask for the same one.
//  One made from the same positions and faces with other weights or sharp edges (a weight stroke
//  on an item) takes the faces hidden from the kept one: the cover, the slow part, isn't made again.
//  While CoverMayLag is set (the editor's kit drawn around an item being edited, MeshEditor.
//  KitContext.cs), one whose items' positions or faces changed takes the faces the last
//  composition of the same body and files hid and finds the right ones on a worker
//  (Kit.PendingCover; never kept): the next composition after it lands has them. The import, the
//  export and every other composition find them at once.
//
//  The editor's composition (KeepCovered, set by the mesh document on what it shows): the parent
//  faces hidden under the items are kept, in their places among the parent's (ParentFaces maps
//  them too), so the editor can show them while the items over them are hidden (MeshKitPart.
//  Omits): for each, CoveredBy are the items that alone hide it (SurfaceCover.HiddenFaces asked
//  about each item, as the kit's rule and margin), TouchedBy those its rays meet
//  (SurfaceCover.Touched). It is left out while any item of CoveredBy is shown, or every item of
//  TouchedBy is (what the whole kit hides, when no one item does), so with every item shown it
//  draws as the import does. CoveredFaces lists them in the composed surface. Up to 64 items
//  (MaxCoverItems; more: left out as the import does). The import, the export and the tools never
//  set it: what they compose is as above, without them.
//
//  What an editor shows may be composed from items as the editor has them (ResolveWith's `items`:
//  an open item document's unsaved edits, MeshDocument "What the editor shows"); the same
//  checks apply and the same cache serves it (its key is the surfaces, whoever read them). The
//  import and the export never pass it: they compose from the files, so an unsaved item edit
//  never reaches the imported assets.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Editor.Graphics3D;

public sealed class MeshItemRef
{
    public string Path = "";                // relative to the kit's .mesh
    public int Line;
    public int Column;
}

// A kit's `items` node as the file has it.
public sealed class MeshItems
{
    public List<MeshItemRef> Items = [];
    public bool Cover = true;               // cover=#false: no parent face is left out
    public float? Margin;                   // metres (null: SurfaceCover.DefaultMargin of the parent)
    public int Line;
    public int Column;
}

// A resolved kit: what its surface was composed from, and how.
public sealed class MeshKit
{
    // Each item's file (absolute) and the item as read (its own parts), in the kit's order.
    public required string[] ItemFiles { get; init; }
    public required MeshFile[] Items { get; init; }
    // Per parent face (the parent's Faces order): left out, hidden under the items.
    public required bool[] HiddenParentFaces { get; init; }
    // Per parent vertex / face: its index in the composed mesh, -1 when it isn't in it.
    public required int[] ParentVertices { get; init; }
    public required int[] ParentFaces { get; init; }
    // Per item: where its vertices and faces start in the composed mesh, and how many faces.
    public required int[] ItemFirstVertex { get; init; }
    // Per composed vertex: the file it is written in (the parent's or an item's; the mesh's
    // VertexLines has its line there).
    public required string[] VertexFiles { get; init; }
    public required int[] ItemFirstFace { get; init; }
    public required int[] ItemFaceCounts { get; init; }
    public int ParentVertexCount { get; init; }
    public int ParentFaceCount { get; init; }
    public int HiddenFaceCount { get; init; }
    // The editor's composition (MeshFile.KeepCovered; null: the hidden faces are left out): per
    // parent face, the items (bit i: item i) that alone hide it and the items its rays meet.
    public ulong[]? CoveredBy { get; init; }
    public ulong[]? TouchedBy { get; init; }
    // The hidden parent faces kept: their indices in the composed surface (ascending) and in the
    // parent's Faces; the parent vertices only they use.
    public int[] CoveredFaces { get; init; } = [];
    public int[] CoveredParentFaces { get; init; } = [];
    public int CoveredOnlyVertices { get; init; }
    public bool KeepsCovered => CoveredBy != null;

    // The items shown, as bits (item i: bit i).
    public ulong ShownItems(Func<int, bool> itemHidden)
    {
        var shown = 0UL;
        for (var i = 0; i < Items.Length && i < 64; i++)
            if (!itemHidden(i)) shown |= 1UL << i;
        return shown;
    }

    // A kept hidden parent face is left out with these items shown: one that alone hides it is,
    // or every one its rays meet is.
    public bool CoverHides(int parentFace, ulong shown) =>
        CoveredBy is { } by && TouchedBy is { } touched && HiddenParentFaces[parentFace] &&
        ((by[parentFace] & shown) != 0 || (touched[parentFace] & ~shown) == 0);

    // The composed face's kept hidden parent face, else -1.
    public int CoveredParentFace(int face)
    {
        var at = Array.BinarySearch(CoveredFaces, face);
        return at >= 0 ? CoveredParentFaces[at] : -1;
    }

    // The margin the hidden faces were found with (0 with cover=#false).
    public float Margin { get; init; }
    // Composed while the faces hidden under these items were still being found (MeshFile.
    // CoverMayLag): HiddenParentFaces are the last composition's, this the worker finding
    // the right ones (its result lands at the next composition, MeshDocument.TakeOpenSources).
    public Task<MeshKitCover>? PendingCover { get; init; }
    public bool CoverPending => PendingCover != null;
    public bool CoverLanded => PendingCover is { IsCompleted: true };
}

// The parent faces hidden under a kit's items (per parent face) and, for the editor's
// composition, which items hide each (MeshKit.CoveredBy, TouchedBy; null: not found).
public sealed record MeshKitCover(bool[] Hidden, ulong[]? CoveredBy = null, ulong[]? TouchedBy = null)
{
    public bool HasMasks => CoveredBy != null && TouchedBy != null;
}

public sealed partial class MeshFile
{
    // `items { ... }` (null: not a kit).
    public MeshItems? Items;
    // A resolved kit's composition (null: not a kit, or not resolved).
    public MeshKit? Kit;
    // The editor's composition: a kit keeps the parent faces hidden under its items (see the top
    // of the file). Carried by Copy, Own and Rebase; set by the mesh document only.
    public bool KeepCovered;

    // This mesh (not resolved) to be resolved as the editor's composition (a copy: a shared
    // read stays as read).
    public MeshFile KeepingCovered()
    {
        if (KeepCovered) return this;
        var copy = Copy();
        copy.KeepCovered = true;
        return copy;
    }
    // The warnings the composition added to Diagnostics (Own takes them out again).
    private List<MeshDiagnostic>? _kitDiagnostics;

    public bool IsKit => Items != null;
    public bool IsResolvedKit => Kit != null;

    // The items' files, absolute, in the kit's order (none: not a kit).
    public IEnumerable<string> ItemPaths
    {
        get
        {
            if (Items == null) yield break;
            foreach (var item in Items.Items) yield return ResolvePath(File, item.Path);
        }
    }

    // ---- reading ----

    private void ReadItems(KdlNode node)
    {
        if (Items != null)
        {
            Warn(node, "a second `items` node is ignored");
            return;
        }
        var items = new MeshItems { Line = node.Line, Column = node.Column };
        foreach (var prop in node.Props)
        {
            switch (prop.Name)
            {
                case "cover":
                    items.Cover = prop.Value.AsBool();
                    break;
                case "margin":
                    var margin = prop.Value.AsFloat();
                    if (!float.IsFinite(margin) || margin < 0) throw node.Error("an items `margin` is a distance in metres, 0 or more");
                    items.Margin = margin;
                    break;
                default:
                    Warn(node, $"items property `{prop.Name}` is ignored (expected cover or margin)");
                    break;
            }
        }
        foreach (var child in node.Children ?? [])
        {
            if (child.Name != "item")
            {
                Warn(child, $"`{child.Name}` in items is ignored (an item is `item \"path.mesh\"`)");
                continue;
            }
            if (child.ArgCount != 1) throw child.Error("an item is `item \"path.mesh\"` (relative to this .mesh)");
            var path = child.GetString(0);
            if (path.Length == 0) throw child.Error("an item's path is empty");
            foreach (var prop in child.Props)
                Warn(child, $"item property `{prop.Name}` is ignored");
            items.Items.Add(new MeshItemRef { Path = path, Line = child.Line, Column = child.Column });
        }
        Items = items;
    }

    // The file read and it has `items`: only a variant wears items, and it has no surface.
    private void EndKit(KdlNode itemsNode, KdlNode? surfaceNode)
    {
        if (Parent == null)
            throw itemsNode.Error("`items` needs a `parent`: a kit is a variant (`parent \"path.mesh\"`) that wears items on its parent's surface");
        if (surfaceNode != null)
            throw surfaceNode.Error($"a kit (`items`) can't have `{surfaceNode.Name}`: its surface is its parent's and its items'");
        if (SmoothAngle != null)
            Warn(itemsNode, "a kit's `smooth_angle` is ignored: its surface is its parent's and its items', each shaded by its own file's angle");
        if (OwnShading)
            Warn(itemsNode, "a kit's `shading own` is ignored: write it in its body's or an item's file");
    }

    private void WriteItems(KdlDocument document)
    {
        var node = document.Add(new KdlNode("items") { Children = [] });
        if (!Items!.Cover) node.SetProp("cover", KdlValue.FromBool(false));
        if (Items.Margin is { } margin) node.SetProp("margin", Number(margin));
        foreach (var item in Items.Items)
            node.AddChild(new KdlNode("item", KdlValue.FromQuotedString(item.Path)));
    }

    // ---- composing ----

    private sealed record Composition(List<Vector3> Vertices, List<int> VertexLines, List<MeshWeight[]?> Weights,
        List<MeshFaceGroup> Groups, List<MeshEdge> SharpEdges, MeshKit Kit, List<MeshDiagnostic> Warnings);

    // The file vertex v is written in: this mesh's, or for a kit's composed surface its parent's
    // or an item's.
    public string VertexFile(int v) => Kit is { } kit && (uint)v < (uint)kit.VertexFiles.Length ? kit.VertexFiles[v] : File;

    // What a composition was made from: the parent's and each item's surface lists (never changed
    // in place, so the same lists are the same surface), the cover flag and the margin given.
    private sealed record CompositionKey(object[] Surfaces, string[] Files, bool Cover, float? Margin, bool Keep)
    {
        public bool Same(CompositionKey other) => Same(other, everything: true);

        // The same positions and faces (weights and sharp edges aside): the same faces hidden.
        public bool SameCover(CompositionKey other) => Same(other, everything: false);

        // The same body and files (the items' surfaces aside): its hidden faces are a stand-in.
        public bool SameBody(CompositionKey other)
        {
            if (Cover != other.Cover || Margin != other.Margin || Surfaces.Length != other.Surfaces.Length || Files.Length != other.Files.Length) return false;
            if (!ReferenceEquals(Surfaces[0], other.Surfaces[0]) || !ReferenceEquals(Surfaces[1], other.Surfaces[1])) return false;
            for (var i = 0; i < Files.Length; i++)
                if (!SamePath(Files[i], other.Files[i])) return false;
            return true;
        }

        private bool Same(CompositionKey other, bool everything)
        {
            if (everything && Keep != other.Keep) return false;
            if (Cover != other.Cover || Margin != other.Margin || Surfaces.Length != other.Surfaces.Length) return false;
            for (var i = 0; i < Surfaces.Length; i++)
                if ((everything || i % 4 < 2) && !ReferenceEquals(Surfaces[i], other.Surfaces[i])) return false;
            for (var i = 0; i < Files.Length; i++)
                if (!SamePath(Files[i], other.Files[i])) return false;
            return true;
        }
    }

    private const int MaxCompositions = 32;
    private static readonly List<(CompositionKey Key, Composition Value)> Compositions = [];
    // The covers being found on workers (CoverMayLag), by what they are for.
    private const int MaxCoverJobs = 8;
    private static readonly List<(CompositionKey Key, Task<MeshKitCover> Job)> CoverJobs = [];
    // The most items the editor's composition finds the covers of (MeshKit.CoveredBy's bits).
    public const int MaxCoverItems = 64;

    // Set by the caller around a composition the editor shows while an item is edited: the faces
    // hidden may lag (see above). This thread only.
    [ThreadStatic] private static bool _coverMayLag;
    public static bool CoverMayLag { get => _coverMayLag; set => _coverMayLag = value; }

    // The kit's items read and checked against the parent (errors at their `item` nodes), then
    // its surface composed. Null with the errors added. live: an item as the caller has it (its
    // own parts; null: its file).
    private static Composition? Compose(MeshFile mesh, MeshFile parent, HashSet<string> bones, List<MeshDiagnostic> errors, List<MeshDiagnostic> warnings,
        Func<string, MeshFile?>? live = null)
    {
        var refs = mesh.Items!.Items;
        var items = new MeshFile[refs.Count];
        var files = new string[refs.Count];
        var parentPath = mesh.ParentPath!;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var before = errors.Count;
        for (var i = 0; i < refs.Count; i++)
        {
            var item = refs[i];
            var path = ResolvePath(mesh.File, item.Path);
            files[i] = path;
            void Error(string message) => errors.Add(new MeshDiagnostic(mesh.File, item.Line, item.Column, message));
            if (!seen.Add(path))
            {
                Error($"item `{item.Path}` is listed twice");
                continue;
            }
            if (mesh.File.Length > 0 && SamePath(path, mesh.File))
            {
                Error($"item `{item.Path}` is this kit itself");
                continue;
            }
            if (!System.IO.File.Exists(path))
            {
                Error($"item `{item.Path}` not found ({path})");
                continue;
            }
            MeshFile read;
            try { read = live?.Invoke(path) ?? LoadShared(path); }
            catch (Exception e) when (e is KdlException or IOException or UnauthorizedAccessException)
            {
                Error($"item `{item.Path}` doesn't read: {e.Message}");
                continue;
            }
            if (read.Items != null)
            {
                Error($"item `{item.Path}` is itself a kit (it has `items`); an item has a surface of its own");
                continue;
            }
            if (read.Parent == null)
            {
                Error($"item `{item.Path}` is not a variant; an item is a variant of the kit's parent (`parent \"{System.IO.Path.GetFileName(parentPath)}\"`)");
                continue;
            }
            if (!SamePath(read.ParentPath!, parentPath))
            {
                // Both files named: the same words can be two files (a path is relative to the
                // file it is written in).
                Error($"item `{item.Path}` is a variant of `{read.Parent}` ({read.ParentPath}), not of this kit's parent `{mesh.Parent}` ({parentPath})");
                continue;
            }
            var own = new List<MeshDiagnostic>();
            UnknownBoneErrors(read, bones, own);
            if (own.Count > 0)
            {
                Error($"item `{item.Path}` doesn't fit the parent: {string.Join("; ", own)}");
                continue;
            }
            if (read.FaceCount == 0)
                warnings.Add(new MeshDiagnostic(mesh.File, item.Line, item.Column, $"item `{item.Path}` has no faces; it adds nothing"));
            else if (read.Palette != mesh.Palette)
                warnings.Add(new MeshDiagnostic(mesh.File, item.Line, item.Column,
                    $"item `{item.Path}` names palette `{read.Palette}`, the kit `{mesh.Palette}`; its faces are drawn on the kit's"));
            // A kit's clips are its body's and its own file's: an item gives its surface alone.
            if (read.OwnClips.Count > 0)
                warnings.Add(new MeshDiagnostic(mesh.File, item.Line, item.Column,
                    $"item `{item.Path}` has clips of its own ({string.Join(", ", read.OwnClips.Select(c => c.Name))}); a kit takes none from its items: they are ignored here (put them in the kit's own `clips`)"));
            items[i] = read;
        }
        if (errors.Count > before) return null;
        if (mesh.Palette.Length == 0)
            warnings.Add(new MeshDiagnostic(mesh.File, mesh.Items.Line, mesh.Items.Column, "the kit names no palette (`palette <name>`); its faces have no colour"));
        else if (parent.Palette != mesh.Palette && parent.FaceCount > 0)
            warnings.Add(new MeshDiagnostic(mesh.File, mesh.ParentLine, mesh.ParentColumn,
                $"parent `{mesh.Parent}` names palette `{parent.Palette}`, the kit `{mesh.Palette}`; its faces are drawn on the kit's"));

        var surfaces = new object[4 * (items.Length + 1)];
        void Surface(int at, MeshFile m)
        {
            surfaces[4 * at] = m.Vertices;
            surfaces[4 * at + 1] = m.Groups;
            surfaces[4 * at + 2] = m.Weights;
            surfaces[4 * at + 3] = m.SharpEdges;
        }
        Surface(0, parent);
        for (var i = 0; i < items.Length; i++) Surface(i + 1, items[i]);
        var keepCovered = mesh.KeepCovered && items.Length <= MaxCoverItems;
        var key = new CompositionKey(surfaces, files, mesh.Items.Cover, mesh.Items.Margin, keepCovered);
        Composition? composed = null;
        MeshKitCover? hidden = null;
        MeshKitCover? standIn = null;
        Task<MeshKitCover>? running = null;
        var failed = false;
        lock (Compositions)
        {
            foreach (var (k, value) in Compositions)
            {
                if (k.Same(key)) composed = value;
                // Only weights or sharp edges differ (a weight stroke on an item): the cover is
                // the same, the slow part isn't done again.
                else if (k.SameCover(key)) hidden = CoverOf(value.Kit, hidden);
                else if (k.SameBody(key)) standIn = CoverOf(value.Kit, standIn);
            }
            if (composed == null && hidden == null)
                for (var j = CoverJobs.Count - 1; j >= 0; j--)
                {
                    var (k, job) = CoverJobs[j];
                    if (!k.SameCover(key)) continue;
                    if (!job.IsCompleted) running = job;
                    else
                    {
                        if (job.IsCompletedSuccessfully) hidden = job.Result;
                        else failed = true;
                        CoverJobs.RemoveAt(j);
                    }
                    break;
                }
        }
        if (composed == null)
        {
            var cover = mesh.Items.Cover;
            if (hidden == null && !failed && cover && CoverMayLag && standIn != null && standIn.Hidden.Length == parent.FaceCount)
            {
                // The editor's kit around an item being edited: the last faces hidden meanwhile.
                if (running == null)
                {
                    var margin = mesh.Items.Margin ?? SurfaceCover.DefaultMargin(parent.Vertices);
                    var coverParent = parent;
                    var coverItems = items;
                    running = Task.Run(() => CoverUnder(coverParent, coverItems, margin, keepCovered));
                    lock (Compositions)
                    {
                        if (CoverJobs.Count >= MaxCoverJobs) CoverJobs.RemoveAt(0);
                        CoverJobs.Add((key, running));
                    }
                }
                composed = ComposeSurface(parent, items, files, cover, mesh.Items.Margin, keepCovered, standIn, running);
            }
            else
            {
                composed = ComposeSurface(parent, items, files, cover, mesh.Items.Margin, keepCovered, hidden);
                lock (Compositions)
                {
                    if (Compositions.Count >= MaxCompositions) Compositions.RemoveAt(0);
                    Compositions.Add((key, composed));
                }
            }
        }
        warnings.AddRange(composed.Warnings);
        return composed;
    }

    // A composition's cover, preferring one that already has what the editor's needs.
    private static MeshKitCover CoverOf(MeshKit kit, MeshKitCover? before) =>
        before is { HasMasks: true } ? before : new MeshKitCover(kit.HiddenParentFaces, kit.CoveredBy, kit.TouchedBy);

    // hiddenGiven: the parent faces hidden, known from a composition of the same positions and
    // faces (null: found here, SurfaceCover). keepCovered: the editor's composition.
    private static Composition ComposeSurface(MeshFile parent, MeshFile[] items, string[] files, bool cover, float? marginGiven, bool keepCovered,
        MeshKitCover? hiddenGiven = null, Task<MeshKitCover>? pendingCover = null)
    {
        // Every parent face as a polygon, in Faces order.
        var parentCount = parent.FaceCount;
        var polygons = new List<int[]>(parentCount);
        var keep = new bool[parentCount];
        foreach (var group in parent.Groups)
            foreach (var face in group.Faces)
            {
                keep[polygons.Count] = IsFaceUsable(face, parent.Vertices.Count);
                polygons.Add(face.Vertices);
            }

        var margin = cover ? marginGiven ?? SurfaceCover.DefaultMargin(parent.Vertices) : 0f;
        MeshKitCover found;
        if (!cover) found = new MeshKitCover(new bool[parentCount]);
        else if (hiddenGiven is { } given && given.Hidden.Length == parentCount)
            // A stand-in (the cover being found meanwhile) without them stays without them.
            found = keepCovered && !given.HasMasks && pendingCover == null ? WithMasks(parent, items, margin, given.Hidden)
                : new MeshKitCover((bool[])given.Hidden.Clone(), given.CoveredBy, given.TouchedBy);
        else found = CoverUnder(parent, items, margin, keepCovered);
        var hidden = found.Hidden;
        // The editor's composition keeps the hidden faces (with cover off there are none).
        var keepHidden = keepCovered && found.HasMasks;
        var hiddenCount = 0;
        var shownUses = new bool[parent.Vertices.Count];
        for (var f = 0; f < parentCount; f++)
        {
            if (!hidden[f])
            {
                if (keep[f])
                    foreach (var v in polygons[f]) shownUses[v] = true;
                continue;
            }
            if (!keepHidden) keep[f] = false;
            hiddenCount++;
        }

        // The parent's vertices a remaining face uses, in their order.
        var used = new bool[parent.Vertices.Count];
        for (var f = 0; f < parentCount; f++)
            if (keep[f])
                foreach (var v in polygons[f]) used[v] = true;
        var coveredOnly = 0;
        for (var v = 0; v < used.Length; v++)
            if (used[v] && !shownUses[v]) coveredOnly++;
        var total = 0;
        foreach (var item in items) total += item.Vertices.Count;
        var vertices = new List<Vector3>(parent.Vertices.Count + total);
        var weights = new List<MeshWeight[]?>(parent.Vertices.Count + total);
        // Where each is written (what an import says of a vertex names that file and line).
        var lines = new List<int>(parent.Vertices.Count + total);
        var vertexFiles = new List<string>(parent.Vertices.Count + total);
        var warnings = new List<MeshDiagnostic>();
        var parentVertices = new int[parent.Vertices.Count];
        for (var v = 0; v < parentVertices.Length; v++)
        {
            if (!used[v])
            {
                parentVertices[v] = -1;
                continue;
            }
            parentVertices[v] = vertices.Count;
            vertices.Add(parent.Vertices[v]);
            weights.Add(parent.WeightsOf(v));
            lines.Add(v < parent.VertexLines.Count ? parent.VertexLines[v] : 0);
            vertexFiles.Add(parent.VertexFile(v));
        }
        var parentVertexCount = vertices.Count;

        // Its groups with the faces that remain, and the sharp edges that are still an edge.
        var groups = new List<MeshFaceGroup>(parent.Groups.Count + items.Length);
        var parentFaces = new int[parentCount];
        var edges = new HashSet<(int, int)>();
        var coveredFaces = new List<int>();
        var coveredParentFaces = new List<int>();
        var faceCount = 0;
        {
            var f = 0;
            foreach (var group in parent.Groups)
            {
                var copy = group.CloneShallow();
                copy.Faces = new List<MeshFace>(group.Faces.Count);
                copy.Line = 0;
                // The body's faces keep its smooth angles.
                copy.SmoothAngle ??= parent.EffectiveSmoothAngle;
                copy.MarkedSmoothAngle ??= parent.MarkedSmoothAngle;
                copy.OwnShading |= parent.OwnShading;
                copy.IslandNormals ??= parent.IslandNormals;
                foreach (var face in group.Faces)
                {
                    if (!keep[f])
                    {
                        parentFaces[f++] = -1;
                        continue;
                    }
                    var corners = new int[face.Vertices.Length];
                    for (var k = 0; k < corners.Length; k++) corners[k] = parentVertices[face.Vertices[k]];
                    for (var k = 0; k < corners.Length; k++) edges.Add(EdgeKey(corners[k], corners[(k + 1) % corners.Length]));
                    copy.Faces.Add(Moved(face, corners, parent.File));
                    if (hidden[f])
                    {
                        coveredFaces.Add(faceCount);
                        coveredParentFaces.Add(f);
                    }
                    parentFaces[f++] = faceCount++;
                }
                groups.Add(copy);
            }
        }
        var parentFaceCount = faceCount;
        var sharp = new List<MeshEdge>(parent.SharpEdges.Count);
        foreach (var edge in parent.SharpEdges)
        {
            if ((uint)edge.A >= (uint)parentVertices.Length || (uint)edge.B >= (uint)parentVertices.Length) continue;
            int a = parentVertices[edge.A], b = parentVertices[edge.B];
            if (a < 0 || b < 0 || !edges.Contains(EdgeKey(a, b))) continue;
            sharp.Add(new MeshEdge(a, b, edge.Line, edge.Column) { File = edge.File ?? parent.File });
        }

        // Then each item's, its indices offset.
        var itemFirstVertex = new int[items.Length];
        var itemFirstFace = new int[items.Length];
        var itemFaceCounts = new int[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            var first = vertices.Count;
            itemFirstVertex[i] = first;
            itemFirstFace[i] = faceCount;
            vertices.AddRange(item.Vertices);
            for (var v = 0; v < item.Vertices.Count; v++)
            {
                weights.Add(item.WeightsOf(v));
                lines.Add(v < item.VertexLines.Count ? item.VertexLines[v] : 0);
                vertexFiles.Add(files[i]);
            }
            var itemEdges = new HashSet<(int, int)>();
            foreach (var group in item.Groups)
            {
                var copy = group.CloneShallow();
                copy.Faces = new List<MeshFace>(group.Faces.Count);
                copy.Line = 0;
                // An item's faces keep its smooth angles: its own, else the body's (its parent's).
                copy.SmoothAngle ??= item.SmoothAngle ?? parent.EffectiveSmoothAngle;
                copy.MarkedSmoothAngle ??= item.SmoothAngle ?? parent.MarkedSmoothAngle;
                copy.OwnShading |= item.OwnShading;
                copy.IslandNormals ??= item.IslandNormals;
                foreach (var face in group.Faces)
                {
                    if (!IsFaceUsable(face, item.Vertices.Count)) continue;
                    var corners = new int[face.Vertices.Length];
                    for (var k = 0; k < corners.Length; k++) corners[k] = first + face.Vertices[k];
                    for (var k = 0; k < corners.Length; k++) itemEdges.Add(EdgeKey(corners[k], corners[(k + 1) % corners.Length]));
                    copy.Faces.Add(Moved(face, corners, files[i]));
                    faceCount++;
                }
                groups.Add(copy);
            }
            itemFaceCounts[i] = faceCount - itemFirstFace[i];
            foreach (var edge in item.SharpEdges)
            {
                if ((uint)edge.A >= (uint)item.Vertices.Count || (uint)edge.B >= (uint)item.Vertices.Count || edge.A == edge.B) continue;
                // Not an edge of any face: said here, as the item's own import says it, in the
                // item's file and by the numbers written there (the kit's import would name the
                // kit and the composed indices).
                if (!itemEdges.Contains(EdgeKey(first + edge.A, first + edge.B)))
                {
                    warnings.Add(new MeshDiagnostic(files[i], edge.Line, edge.Column, $"sharp edge {edge.A} {edge.B} is not an edge of any face"));
                    continue;
                }
                sharp.Add(new MeshEdge(first + edge.A, first + edge.B, edge.Line, edge.Column) { File = files[i] });
            }
        }

        return new Composition(vertices, lines, weights, groups, sharp, new MeshKit
        {
            ItemFiles = files,
            VertexFiles = [.. vertexFiles],
            Items = items,
            HiddenParentFaces = hidden,
            ParentVertices = parentVertices,
            ParentFaces = parentFaces,
            ItemFirstVertex = itemFirstVertex,
            ItemFirstFace = itemFirstFace,
            ItemFaceCounts = itemFaceCounts,
            ParentVertexCount = parentVertexCount,
            ParentFaceCount = parentFaceCount,
            HiddenFaceCount = hiddenCount,
            CoveredBy = keepHidden ? found.CoveredBy : null,
            TouchedBy = keepHidden ? found.TouchedBy : null,
            CoveredFaces = [.. coveredFaces],
            CoveredParentFaces = [.. coveredParentFaces],
            CoveredOnlyVertices = coveredOnly,
            Margin = margin,
            PendingCover = pendingCover,
        }, warnings);
    }

    private static (int, int) EdgeKey(int a, int b) => a < b ? (a, b) : (b, a);

    // The face on other vertices (the composed mesh's): its colour and smooth flag as they are;
    // no line (the face is another file's).
    // A face of the parent or of an item in the kit: its corners moved, and where it is written
    // kept, so that what an import says of it (not planar, an unknown gradient) names that file.
    private static MeshFace Moved(MeshFace face, int[] corners, string file) => new()
    {
        Vertices = corners,
        Gradient = face.Gradient,
        Tone = face.Tone,
        CornerTones = face.CornerTones,
        Smooth = face.Smooth,
        Plane = face.Plane,
        Line = face.Line,
        Column = face.Column,
        File = face.File ?? file,
    };

    // What covers a surface worn under these meshes: their positions together and the triangles
    // of their drawn, usable faces (triangulated as the importer does, MeshImporter), as
    // SurfaceCover.HiddenFaces takes them.
    public static void CoverOf(IReadOnlyList<MeshFile> covers, out List<Vector3> positions, out List<int> triangles)
    {
        positions = [];
        triangles = [];
        var largest = 3;
        foreach (var cover in covers)
            foreach (var face in cover.Faces)
                largest = Math.Max(largest, face.Vertices.Length);
        var made = new (int, int, int)[largest - 2];
        var points = new Vector2[largest];
        var remaining = new int[largest];
        foreach (var cover in covers)
        {
            var first = positions.Count;
            positions.AddRange(cover.Vertices);
            var span = CollectionsMarshal.AsSpan(cover.Vertices);
            foreach (var group in cover.Groups)
            {
                if (!group.Drawn) continue;
                foreach (var face in group.Faces)
                {
                    if (!IsFaceUsable(face, cover.Vertices.Count)) continue;
                    var normal = MeshNormals.Newell(span, face.Vertices);
                    if (normal.LengthSquared() < 1e-20f) continue;
                    var count = MeshImporter.Triangulate(span, face.Vertices, Vector3.Normalize(normal), made, points, remaining);
                    for (var t = 0; t < count; t++)
                    {
                        var (a, b, c) = made[t];
                        triangles.Add(first + face.Vertices[a]);
                        triangles.Add(first + face.Vertices[b]);
                        triangles.Add(first + face.Vertices[c]);
                    }
                }
            }
        }
    }

    // The parent faces hidden under the items, and with masks (the editor's composition) which
    // items hide each.
    private static MeshKitCover CoverUnder(MeshFile parent, MeshFile[] items, float margin, bool masks)
    {
        var hidden = HiddenUnder(parent, items, margin);
        return masks ? WithMasks(parent, items, margin, hidden) : new MeshKitCover(hidden);
    }

    private static MeshKitCover WithMasks(MeshFile parent, MeshFile[] items, float margin, bool[] hidden)
    {
        CoverMasks(parent, items, margin, hidden, out var coveredBy, out var touchedBy);
        return new MeshKitCover((bool[])hidden.Clone(), coveredBy, touchedBy);
    }

    // For each face `hidden` says (what the kit's rule hides under all of `covers`): the covers
    // that alone hide it (bit i: covers[i]; the same rule and margin, asked only about those
    // faces: a face hidden under one cover is hidden under any set holding it) and those its rays
    // meet. At most MaxCoverItems covers.
    public static void CoverMasks(MeshFile body, IReadOnlyList<MeshFile> covers, float margin, bool[] hidden, out ulong[] coveredBy, out ulong[] touchedBy)
    {
        if (covers.Count > MaxCoverItems) throw new ArgumentException($"at most {MaxCoverItems} covers", nameof(covers));
        var polygons = new List<int[]>(body.FaceCount);
        foreach (var group in body.Groups)
            foreach (var face in group.Faces) polygons.Add(face.Vertices);
        coveredBy = new ulong[polygons.Count];
        touchedBy = new ulong[polygons.Count];
        if (Array.IndexOf(hidden, true) < 0) return;
        for (var i = 0; i < covers.Count; i++)
        {
            CoverOf([covers[i]], out var positions, out var triangles);
            var alone = SurfaceCover.HiddenFaces(body.Vertices, polygons, positions, triangles, margin, hidden);
            var touched = SurfaceCover.Touched(body.Vertices, polygons, positions, triangles, hidden);
            var bit = 1UL << i;
            for (var f = 0; f < polygons.Count && f < hidden.Length; f++)
            {
                if (!hidden[f]) continue;
                if (alone[f]) coveredBy[f] |= bit;
                if (touched[f] || alone[f]) touchedBy[f] |= bit;
            }
        }
    }

    // The faces of `body` hidden under `covers` by a kit's rule (per face of body, its Faces
    // order): what a kit of body wearing them leaves out. A part never drawn (collision, shot)
    // is not skin under cloth, and a face the importer skips is not left out twice: neither is
    // ever hidden. margin null: SurfaceCover.DefaultMargin of the body.
    public static bool[] HiddenUnder(MeshFile body, IReadOnlyList<MeshFile> covers, float? margin = null)
    {
        var polygons = new List<int[]>(body.FaceCount);
        var skip = new List<bool>(body.FaceCount);
        foreach (var group in body.Groups)
            foreach (var face in group.Faces)
            {
                polygons.Add(face.Vertices);
                skip.Add(!group.Drawn || !IsFaceUsable(face, body.Vertices.Count));
            }
        CoverOf(covers, out var positions, out var triangles);
        var hidden = SurfaceCover.HiddenFaces(body.Vertices, polygons, positions, triangles, margin ?? SurfaceCover.DefaultMargin(body.Vertices));
        for (var f = 0; f < hidden.Length; f++)
            if (skip[f]) hidden[f] = false;
        return hidden;
    }
}
