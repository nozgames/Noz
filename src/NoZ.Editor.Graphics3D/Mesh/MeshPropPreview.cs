//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A rigged mesh's props in the mesh editor (docs/MeshFormat.md, "Props"): each prop's own
//  import (its file's surface, its palette) placed where the pose shown puts it: a
//  skinned prop skinned on the CPU by the holder's posed joints its bones are (the prop's inverse
//  binds times them, a scaled prop's scale between, as SkinnedMesh.ComputePropSkin), a static one
//  carried by its bind (Local, its scale in, times the bind joint). The positions are written into the holder's model space and
//  drawn as the holder is (the view's shading), so they follow View, Animate, the pose preview
//  and Ragdoll's Play. A pose rewrites the vertices in place.
//
//  The import is the prop document's (MeshDocument.SourceImport, MeshPropImports): made once when
//  the project loads or the file changes, never here. A prop whose document's import is still
//  coming (the load's worker, a queued export) waits and appears when it lands; a document whose
//  import is replaced (the prop saved: its export) gives that prop again, the others are kept.
//  A source resolved again (the rig edited at rest, MeshEditor.Rest.cs: new bindings) keeps
//  every prop whose import is the same: only the bindings are taken again. Only a prop file the
//  project has no document for is imported here (MeshPropImports.ImportedHere counts them). The
//  outliner's hidden props (and the props nested in them) aren't drawn, here nor in the mesh's
//  preview (AtRest).
//

using System.Numerics;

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

internal sealed class MeshPropPreview : IDisposable
{
    private sealed class Prop
    {
        public required MeshPropBinding Binding;
        public Mesh Mesh = null!;               // (AtRest: none)
        public required string Texture;
        public required MeshVertex3D[] Rest;    // the import's (shared, never written)
        public required MeshVertex3D[] Vertices;
        public required int[] Sources;          // vertex -> source vertex (skinned)
        public required MeshSourceImport Import;
        public MeshDocument? Document;          // whose import it is (null: imported here)
        public int Revision;                    // the document's import revision it is made from
        public bool Live;                       // made from the document's unsaved edits (MeshPropImports.Live)
        public int[] Map = [];                  // prop joint -> holder joint
        public Matrix4x4[] Skin = [];
        public int Joint = -1;                  // the bind joint (static)
        public Vector3 Middle;                  // the import's bounds' middle where the prop is placed (a shining one's)
        public MeshTopology? Topology;          // the prop's polygons (Wireframe's edges), built on first use
    }

    private readonly List<Prop> _props = [];
    // Bindings whose document's import hasn't landed (drawn when it does).
    private readonly List<(MeshPropBinding Binding, MeshDocument Document)> _waiting = [];
    private MeshFile? _source;
    private Rig? _rig;
    private int _revision = int.MinValue;

    public int Count => _props.Count;
    public int Waiting => _waiting.Count;
    public int Updates { get; private set; }
    // Times the props were taken again (a new resolved source or rig, an import landing).
    public int Rebuilds { get; private set; }
    // Props made from an import the last builds hadn't (a GPU mesh made), since creation.
    public int Created { get; private set; }
    public string? Error { get; private set; }

    public string Name(int prop) => _props[prop].Binding.Name;
    public Vector3 Position(int prop, int vertex) => _props[prop].Vertices[vertex].Position;
    public int VertexCount(int prop) => _props[prop].Vertices.Length;

    // The props of this resolved source on this rig where the pose puts them (world: the rig's
    // joints in model space, posed or at rest); revision: a change rewrites the vertices.
    public void Prepare(MeshFile source, Rig rig, ReadOnlySpan<Matrix4x4> world, int revision)
    {
        if (!ReferenceEquals(source.PropBindings, _source?.PropBindings) || !ReferenceEquals(rig, _rig) || ImportsChanged())
        {
            var previous = _props.ToList();
            _props.Clear();
            _source = source;
            _rig = rig;
            Build(source, rig, previous);
            // What the new bindings didn't take again goes.
            foreach (var prop in previous)
                if (!_props.Exists(p => ReferenceEquals(p.Mesh, prop.Mesh))) MeshPreviewRenderer.Retire(prop.Mesh);
            Rebuilds++;
        }
        if (_revision == revision || _props.Count == 0) return;
        foreach (var prop in _props)
        {
            Place(prop, world, rig);
            Graphics.UpdateMesh<MeshVertex3D>(prop.Mesh.RenderMesh, prop.Vertices, prop.Mesh.Indices);
        }
        _revision = revision;
        Updates++;
    }

    // A waiting prop's import landed, or a drawn prop's document has a new one.
    private bool ImportsChanged()
    {
        foreach (var prop in _props)
        {
            if (prop.Document == null) continue;
            // The document's unsaved edits (a nested editor's): a new import when they change.
            if (MeshPropImports.Live(prop.Binding, prop.Document) is { } live)
            {
                if (!ReferenceEquals(live, prop.Import)) return true;
                continue;
            }
            if (prop.Live || prop.Document.SourceImportRevision != prop.Revision) return true;
        }
        foreach (var (binding, document) in _waiting)
        {
            if (document.SourceImport is { } import && import.Fits(binding.Mesh)) return true;
            if (!document.IsSourceImportCurrent) document.RequestSourceImport();
        }
        return false;
    }

    private void Build(MeshFile source, Rig rig, List<Prop> previous)
    {
        Error = null;
        _revision = int.MinValue;
        _waiting.Clear();
        var buildStart = System.Diagnostics.Stopwatch.GetTimestamp();
        var importedBefore = MeshPropImports.ImportedHere;
        int reused = 0, created = 0;
        foreach (var binding in source.PropBindings)
        {
            MeshSourceImport? import;
            MeshDocument? document;
            try { import = MeshPropImports.Take(binding, out document); }
            catch (Exception e) when (e is InvalidDataException or KdlException)
            {
                Error = $"prop `{binding.Name}`: {e.Message}";
                continue;
            }
            if (import == null)
            {
                if (document != null) _waiting.Add((binding, document));
                continue;
            }
            if (import.Mesh.Vertices.Length == 0 || import.Mesh.Indices.Length == 0) continue;
            var revision = document?.SourceImportRevision ?? 0;
            var live = document != null && ReferenceEquals(import, MeshPropImports.Live(binding, document));
            // The same import as before (its file unchanged): its mesh again, new bindings.
            var known = previous.Find(p => ReferenceEquals(p.Import, import) && !_props.Exists(q => ReferenceEquals(q.Mesh, p.Mesh)));
            Prop prop;
            if (known != null)
            {
                prop = new Prop
                {
                    Binding = binding, Mesh = known.Mesh, Texture = known.Texture, Rest = known.Rest, Vertices = known.Vertices,
                    Sources = known.Sources, Import = import, Document = document, Revision = revision, Live = live,
                    Topology = ReferenceEquals(known.Binding.Mesh, binding.Mesh) ? known.Topology : null,
                };
                reused++;
            }
            else
            {
                var imported = import.Mesh;
                var texture = TextureOf(binding, import);
                prop = new Prop
                {
                    Binding = binding,
                    Mesh = Mesh.Create($"{binding.Name}_prop", [.. imported.Vertices], [.. imported.Indices], [.. imported.Primitives], texture),
                    Texture = texture,
                    Rest = imported.Vertices,
                    Vertices = [.. imported.Vertices],
                    Sources = import.Sources ?? [],
                    Import = import,
                    Document = document,
                    Revision = revision,
                    Live = live,
                };
                created++;
                Created++;
            }
            if (!Bind(prop, binding, rig))
            {
                Error = $"prop `{binding.Name}`: its bones aren't all in the rig";
                if (known == null) prop.Mesh.Dispose();
                continue;
            }
            // It shines as its own document's asset does (Mesh.Shines).
            prop.Mesh.Shines = document?.Shines ?? false;
            _props.Add(prop);
        }
        var buildMs = System.Diagnostics.Stopwatch.GetElapsedTime(buildStart).TotalMilliseconds;
        Log.Info(FormattableString.Invariant(
            $"props: built {_props.Count} ({reused} reused, {created} made from their documents' imports, {_waiting.Count} waiting for an import, {MeshPropImports.ImportedHere - importedBefore} imported here) in {buildMs:0.0} ms on the editor thread"));
    }

    // What a thumbnail draws of the props (any thread): each where the holder's rest pose has it, the
    // nested ones too (they are among the holder's bindings), without the hidden ones (IsHidden).
    // imports: each binding's (null: left out).
    public static List<ThumbnailPart> AtRest(MeshFile source, Rig rig, IReadOnlyList<MeshSourceImport?> imports, IReadOnlySet<string>? hidden = null)
    {
        var parts = new List<ThumbnailPart>();
        for (var i = 0; i < source.PropBindings.Count; i++)
        {
            var binding = source.PropBindings[i];
            if (hidden != null && IsHidden(binding.Name, hidden)) continue;
            if (imports[i] is not { } import || !import.Fits(binding.Mesh) || import.Mesh.Indices.Length == 0) continue;
            var prop = new Prop
            {
                Binding = binding, Texture = TextureOf(binding, import), Rest = import.Mesh.Vertices,
                Vertices = new MeshVertex3D[import.Mesh.Vertices.Length], Sources = import.Sources ?? [], Import = import,
            };
            if (!Bind(prop, binding, rig)) continue;
            Place(prop, default, rig);
            parts.Add(new ThumbnailPart(prop.Vertices, import.Mesh.Indices, prop.Texture));
        }
        return parts;
    }

    private static string TextureOf(MeshPropBinding binding, MeshSourceImport import) =>
        import.Mesh.Texture.Length > 0 ? import.Mesh.Texture : binding.Mesh.Palette;

    // The prop's joints in the holder's rig (false: they aren't all there).
    private static bool Bind(Prop prop, MeshPropBinding binding, Rig rig)
    {
        if (binding.Rig is { } propRig)
        {
            prop.Map = [.. binding.JointNames.Select(rig.FindJoint)];
            prop.Skin = new Matrix4x4[propRig.JointCount];
            return prop.Map.All(j => j >= 0) && prop.Sources.Length == prop.Rest.Length;
        }
        prop.Joint = binding.Bone != null ? rig.FindJoint(binding.Bone) : -1;
        return true;
    }

    private static void Place(Prop prop, ReadOnlySpan<Matrix4x4> world, Rig rig)
    {
        var middle = (prop.Import.Mesh.BoundsMin + prop.Import.Mesh.BoundsMax) * 0.5f;
        if (prop.Binding.Rig is { } propRig)
        {
            // A scaled prop: its scale between its inverse binds and the holder's rigid joints
            // (SkinnedMesh.ComputePropSkin).
            var scaled = prop.Binding.Scale != 1f;
            var scale = Matrix4x4.CreateScale(prop.Binding.Scale);
            for (var k = 0; k < prop.Skin.Length; k++)
                prop.Skin[k] = scaled ? propRig.InverseBind[k] * scale * Joint(world, rig, prop.Map[k]) : propRig.InverseBind[k] * Joint(world, rig, prop.Map[k]);
            prop.Middle = prop.Skin.Length > 0 ? Vector3.Transform(middle, prop.Skin[0]) : middle;
            for (var i = 0; i < prop.Rest.Length; i++)
            {
                var rest = prop.Rest[i];
                var source = prop.Sources[i];
                var position = propRig.SkinVertex(rest.Position, source, prop.Skin);
                var normal = Vector3.TransformNormal(rest.Normal, prop.Skin[propRig.VertexJoints[source * 4]]);
                prop.Vertices[i] = With(rest, position, normal);
            }
        }
        else
        {
            var model = prop.Joint >= 0 ? prop.Binding.Local * Joint(world, rig, prop.Joint) : prop.Binding.Local;
            prop.Middle = Vector3.Transform(middle, model);
            for (var i = 0; i < prop.Rest.Length; i++)
            {
                var rest = prop.Rest[i];
                prop.Vertices[i] = With(rest, Vector3.Transform(rest.Position, model), Vector3.TransformNormal(rest.Normal, model));
            }
        }
    }

    private static Matrix4x4 Joint(ReadOnlySpan<Matrix4x4> world, Rig rig, int j) => j < world.Length ? world[j] : rig.RestModel[j];

    internal static MeshVertex3D With(in MeshVertex3D v, Vector3 position, Vector3 normal)
    {
        var length = normal.Length();
        return new MeshVertex3D(position, length > 1e-12f ? normal / length : v.Normal, v.Tangent, v.TexCoord0, v.Color0, v.TexCoord1, v.TexCoord2, v.EmissionStrength);
    }

    // hidden: props the view leaves out (the outliner's eyes; a nested prop goes with its holder).
    // In the view's shading; in Wireframe the prop's polygon edges (as the holder's own, not its
    // triangulation's) where the pose puts them, over its faint surface.
    // A shining prop takes its view from the holder's middle when that shines (view.ShineAt: a
    // gun and its parts are one thing, as in the game), else from the middle of the gun it is on.
    public void Draw(View3D view, IReadOnlySet<string>? hidden = null)
    {
        var at = view.ShineAt;
        foreach (var prop in _props)
        {
            if (hidden != null && hidden.Count > 0 && IsHidden(prop.Binding.Name, hidden)) continue;
            if (view.Shading != View3DShading.Wireframe || view.IsLensDrawing)
            {
                view.ShineAt = at ?? (prop.Mesh.Shines ? Outermost(prop).Middle : null);
                view.DrawMesh(prop.Mesh, _revision);
                view.ShineAt = at;
                continue;
            }
            view.DrawWireSurface(prop.Mesh.RenderMesh, prop.Mesh.Indices.Length, 0);
            view.DrawWire(prop, _revision, () => WireEdges(prop));
        }
    }

    // The shining prop it is nested in (`rifle` for `rifle/magazine`), or itself.
    private Prop Outermost(Prop prop)
    {
        var name = prop.Binding.Name;
        for (var slash = name.IndexOf('/'); slash > 0; slash = name.IndexOf('/', slash + 1))
            foreach (var other in _props)
                if (other.Mesh.Shines && other.Binding.Name.AsSpan().SequenceEqual(name.AsSpan(0, slash))) return other;
        return prop;
    }

    // Any of them takes the palette's shine.
    public bool AnyShines()
    {
        foreach (var prop in _props)
            if (prop.Mesh.Shines) return true;
        return false;
    }

    // The selection pass's occluders (View3D.DrawSelectMesh, id 0): each prop shown, as placed,
    // hides what is behind it from the editor nested over the holder.
    public void DrawSelect(View3D view, in Matrix4x4 model, IReadOnlySet<string>? hidden = null)
    {
        foreach (var prop in _props)
        {
            if (hidden != null && hidden.Count > 0 && IsHidden(prop.Binding.Name, hidden)) continue;
            view.DrawSelectMesh(prop.Mesh.RenderMesh, prop.Mesh.Indices.Length, 0, model, 0, writeId: false);
        }
    }

    // The prop's polygon edges at its placed vertices (each source vertex where one of its
    // imported vertices is); its triangles' edges if the importer's vertex sources don't match.
    private static LineSegment3D[] WireEdges(Prop prop)
    {
        var placed = new Vector3[prop.Vertices.Length];
        for (var i = 0; i < placed.Length; i++) placed[i] = prop.Vertices[i].Position;
        var source = prop.Binding.Mesh;
        if (prop.Sources.Length != placed.Length)
            return View3D.TriangleEdges(placed, prop.Mesh.Indices, View3D.WireColor);
        prop.Topology ??= MeshTopology.Build(source);
        var positions = new Vector3[prop.Topology.VertexCount];
        var known = new bool[positions.Length];
        for (var i = 0; i < placed.Length; i++)
        {
            var s = prop.Sources[i];
            if ((uint)s >= (uint)positions.Length || known[s]) continue;
            positions[s] = placed[i];
            known[s] = true;
        }
        var segments = new List<LineSegment3D>(prop.Topology.Edges.Length);
        foreach (var (a, b) in prop.Topology.Edges)
            if (known[a] && known[b]) segments.Add(new LineSegment3D(positions[a], positions[b], View3D.WireColor));
        return [.. segments];
    }

    // The nearest drawn prop a ray meets (its index, -1: none) and how far.
    public int Pick(Vector3 origin, Vector3 direction, float maxDistance, IReadOnlySet<string>? hidden, out float distance)
    {
        var best = -1;
        distance = maxDistance;
        for (var i = 0; i < _props.Count; i++)
        {
            var prop = _props[i];
            if (hidden != null && hidden.Count > 0 && IsHidden(prop.Binding.Name, hidden)) continue;
            var indices = prop.Mesh.Indices;
            for (var t = 0; t + 2 < indices.Length; t += 3)
                if (RayTriangle(origin, direction, prop.Vertices[indices[t]].Position, prop.Vertices[indices[t + 1]].Position,
                    prop.Vertices[indices[t + 2]].Position) is { } d && d < distance)
                {
                    distance = d;
                    best = i;
                }
        }
        return best;
    }

    // Moller-Trumbore, both faces: the distance along the ray, or null.
    private static float? RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(direction, e2);
        var det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f) return null;
        var inv = 1f / det;
        var s = origin - a;
        var u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return null;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(direction, q) * inv;
        if (v < 0f || u + v > 1f) return null;
        var t = Vector3.Dot(e2, q) * inv;
        return t > 0f ? t : null;
    }

    // The triangles (three corners each) of a prop and the props nested in it, where they are
    // drawn (those hidden left out): a kit part's selection outline and tint (MeshEditor.KitParts.cs).
    public void AppendTriangles(string name, List<Vector3> into, IReadOnlySet<string>? hidden = null)
    {
        foreach (var prop in _props)
        {
            var bound = prop.Binding.Name;
            if (bound != name && !bound.StartsWith(name + "/", StringComparison.Ordinal)) continue;
            if (hidden != null && IsHidden(bound, hidden)) continue;
            var indices = prop.Mesh.Indices;
            for (var t = 0; t + 2 < indices.Length; t += 3)
            {
                into.Add(prop.Vertices[indices[t]].Position);
                into.Add(prop.Vertices[indices[t + 1]].Position);
                into.Add(prop.Vertices[indices[t + 2]].Position);
            }
        }
    }

    public bool IsDrawn(int prop, IReadOnlySet<string>? hidden) => hidden == null || !IsHidden(_props[prop].Binding.Name, hidden);

    // A prop is hidden when it or a prop holding it is (`rifle` hides `rifle/magazine`).
    public static bool IsHidden(string prop, IReadOnlySet<string> hidden)
    {
        if (hidden.Contains(prop)) return true;
        for (var slash = prop.LastIndexOf('/'); slash > 0; slash = prop.LastIndexOf('/', slash - 1))
            if (hidden.Contains(prop[..slash])) return true;
        return false;
    }

    private void Release()
    {
        foreach (var prop in _props) MeshPreviewRenderer.Retire(prop.Mesh);
        _props.Clear();
    }

    public void Dispose()
    {
        Release();
        _source = null;
        _rig = null;
    }
}
