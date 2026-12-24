//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The asset grid thumbnail of a 3D document (Mesh, SkinnedMesh, Level): a 256 px render with
//  the host's preview material (MeshPreviewRenderer) from a fixed 3/4 view, framed to the
//  geometry's bounds. Lazy: nothing loads until the thumbnail is drawn (the workspace grid or an
//  asset browser asks for it), and the editor thread never parses a file.
//  The document supplies its geometry (PrepareAsync): the exported library asset, or for a
//  mesh that is not exported the document's import (MeshDocument.SourceImport). A mesh with props
//  (MeshFile.Props.cs) shows them too, where the rest pose has them, without those its outliner's
//  eyes hide (MeshKitHidden), framed with all it draws.
//  Files are parsed on workers, at most two at a time (MeshThumbnail.ParseAsync); the editor
//  thread uploads and renders a few a frame (MeshPreviewRenderer.Update), then frees the
//  geometry and keeps only the image, in a cell of the shared thumbnail atlas (ThumbnailStorage:
//  a few pages, however many assets there are). A re-export (Invalidate) or a preview material
//  change renders it again into the same cell; the old image stays up until the new one is
//  ready. A cell the atlas gave to another thumbnail (this one not drawn for a while, the atlas
//  full) is no longer this one's: drawn again, it reads its geometry again and renders anew.
//  A texture the geometry names that isn't exported yet draws white and counts as a material
//  change when it arrives (MeshPreviewRenderer.Missing), so no thumbnail stays grey. Nothing is
//  cached on disk.
//  Until its image is there a document draws a stand-in (Look, DrawPlaceholder): its icon dim in
//  the workspace's grey while one is coming, the white icon only with nothing to show; a
//  document framed from the project tree used to flash the white icon for the frames its
//  thumbnail took. A workspace draw that finds nothing read starts the read there and then.
//  Script verb `thumbnail <asset>|all [expect textured|untextured|mesh|host|white|missing]`
//  logs what a thumbnail drew with (Describe) and loads one that isn't drawn; `thumbnail atlas
//  [max <n>] | limit <cells>` logs the atlas (pages, cells, evictions, render textures) or starts
//  it over smaller; `thumbnail trace <frames>` logs what the workspace drew each frame.
//

using System.Numerics;
using NoZ;
using NoZ.Editor;

namespace NoZ.Editor.Graphics3D;

public enum ThumbnailView
{
    Object,     // a prop or kit piece: the mesh preview's 3/4 view, from +X +Z
    Character,  // a skinned mesh: turned half round (characters face -Z), so the same view and
                // the same light show its front
    Level,      // a level: from +X +Z and higher up, so the floor plan reads
}

public sealed class ThumbnailGeometry
{
    public required MeshVertex3D[] Vertices { get; init; }
    public required uint[] Indices { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    // What the view frames, inside the bounds (a level: without the far ends of its ground).
    public Vector3? FrameMin { get; init; }
    public Vector3? FrameMax { get; init; }
    public ThumbnailView View { get; init; }
    // A library texture asset the geometry samples (Mesh.Texture: a .mesh's palette), or none
    // (the host's preview texture).
    public string Texture { get; init; } = "";
    // Drawn with it, each with its own texture (props with another palette); the bounds take them in.
    public IReadOnlyList<ThumbnailPart> Parts { get; init; } = [];
    // Runs on the editor thread when the geometry arrives, e.g. to fill inspector statistics.
    public Action? Loaded { get; init; }
}

public sealed record ThumbnailPart(MeshVertex3D[] Vertices, uint[] Indices, string Texture);

// A document's thumbnail (document.Thumbnail).
public static class DocumentThumbnails
{
    extension(MeshDocument document) { public MeshThumbnail Thumbnail => MeshThumbnail.Of(document)!; }
    extension(LevelDocument document) { public MeshThumbnail Thumbnail => MeshThumbnail.Of(document)!; }
}

// What the workspace shows for a 3D document (MeshThumbnail.Look).
public enum ThumbnailLook
{
    Image,      // its thumbnail
    Waiting,    // a dim stand-in in the workspace's grey: an image is coming (loading, rendering,
                // or rendering again after its cell went to another thumbnail)
    Icon,       // the type's icon: nothing to show (no geometry, or its read failed)
}

public sealed class MeshThumbnail
{
    public const int Size = 256;
    private const int MaxParses = 2;
    private static readonly SemaphoreSlim ParseGate = new(MaxParses, MaxParses);

    private readonly Document _document;
    private readonly Func<CancellationToken, Task<ThumbnailGeometry?>> _prepare;
    private readonly Camera3D _camera = new() { FieldOfView = MathF.PI / 4f };
    private ThumbnailCell _cell;
    private bool _cellDrawn;        // the cell holds this thumbnail's image (not a former owner's)
    private Task<ThumbnailGeometry?>? _task;
    private CancellationTokenSource? _cancel;
    private ThumbnailGeometry? _geometry;
    private bool _dirty = true;
    private bool _stale;            // the running task was started before the last Invalidate
    private int _materialRevision = -1;
    private int _wantedFrame = int.MinValue / 2;
    // The last render: the texture the geometry named, what the base slot got.
    private string _renderedTexture = "";
    private PreviewTextureSource? _renderedSource;
    private int _renders;
    private int _renderedFrame = -1;

    // Made when first asked for, kept as long as its document.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Document, MeshThumbnail> _all = new();

    static MeshThumbnail() => Document.PreviewChanged += document =>
    {
        if (!_all.TryGetValue(document, out var thumbnail)) return;
        if (document.IsDisposed) thumbnail.Release();
        else thumbnail.Invalidate();
    };

    // The thumbnail of a document that has one (a mesh, a level); null: any other type.
    public static MeshThumbnail? Of(Document document)
    {
        if (_all.TryGetValue(document, out var known)) return known;
        var made = document switch
        {
            MeshDocument mesh => MeshDocumentView.CreateThumbnail(mesh),
            LevelDocument level => LevelDocumentView.CreateThumbnail(level),
            _ => null,
        };
        if (made != null) _all.Add(document, made);
        return made;
    }

    // prepare runs on the editor thread and must return at once: heavy work goes to workers
    // (ParseAsync). Null geometry: nothing to show (the white icon stays).
    public MeshThumbnail(Document document, Func<CancellationToken, Task<ThumbnailGeometry?>> prepare)
    {
        _document = document;
        _prepare = prepare;
    }

    public bool HasImage => _cellDrawn && ThumbnailStorage.Atlas.IsCurrent(_cell) && ThumbnailStorage.PageHandle(_cell) != 0;
    public ThumbnailCell Cell => _cell;
    public string RenderedTexture => _renderedTexture;
    // Null: not rendered yet; else what the base texture slot got.
    public string? RenderedSource => _renders == 0 ? null : _renderedSource?.ToString().ToLowerInvariant();
    // Drawn on its texture (named and bound, the host's, or its own image), not white.
    public bool IsTextured => _renders > 0 && _renderedSource is PreviewTextureSource.Mesh or PreviewTextureSource.Host;
    public int RenderCount => _renders;
    // How often it was asked to render again (a re-export, a new import): tests and Describe.
    public int Invalidations { get; private set; }
    public bool IsLoading => _task != null || (_dirty && _geometry != null);
    // Wanted and not drawn yet (loading, or waiting for its turn to render).
    internal bool IsPending => _dirty && IsWanted && !_document.IsDisposed;
    // An image is on its way: not drawn yet, being read, read and waiting to render, or to render
    // again (its cell given away). Not after a read that gave nothing or failed (until the
    // document changes), nor for a disposed document.
    public bool ExpectsImage => !_document.IsDisposed && (_dirty || _task != null || _geometry != null);
    public ThumbnailLook Look => HasImage ? ThumbnailLook.Image : ExpectsImage ? ThumbnailLook.Waiting : ThumbnailLook.Icon;

    // Parses on a worker, at most MaxParses at a time.
    public static Task<ThumbnailGeometry?> ParseAsync(Func<ThumbnailGeometry?> parse, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            await ParseGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return parse();
            }
            finally { ParseGate.Release(); }
        }, cancellationToken);

    public void Invalidate()
    {
        Invalidations++;
        _dirty = true;
        _geometry = null;
        if (_task != null)
        {
            _stale = true;
            _cancel?.Cancel();
        }
    }

    // Drawing asks for the image (an inspector asks for the statistics that come with it): only
    // thumbnails asked for in the last frames load and render.
    public void Want() => _wantedFrame = Math.Max(_wantedFrame, Time.FrameCount);
    // Wanted for the next frames too (a script asks for one that may not be on screen).
    public void Want(int frames) => _wantedFrame = Math.Max(_wantedFrame, Time.FrameCount + frames);

    // The geometry the thumbnail renders, prepared as for a render (tools and tests).
    public Task<ThumbnailGeometry?> PrepareGeometryAsync(CancellationToken cancellationToken = default) => _prepare(cancellationToken);

    // One line: the image, its renders and what the last one drew with.
    public string Describe()
    {
        var state = HasImage ? "image" : IsLoading ? "loading" : _dirty ? "not drawn yet" : "nothing to show";
        var invalidated = Invalidations > 0 ? $", invalidated {Invalidations}x" : "";
        if (_renders == 0)
            return state + invalidated;
        var texture = _renderedTexture.Length > 0 ? $"`{_renderedTexture}`" : "none named";
        return $"{state}, {_renders} render(s), last at frame {_renderedFrame}, texture {texture} -> {RenderedSource}" +
               (IsTextured ? "" : " (untextured: white)") + (_dirty ? ", rendering again" : "") + invalidated;
    }
    private bool IsWanted => Time.FrameCount - _wantedFrame <= 2;

    public bool DrawUI()
    {
        Want();
        if (!HasImage)
            return false;
        var pixels = _cell.Pixels;
        // Inset half a texel, as Uv, so filtering never reads a neighbouring cell.
        UI.Image(ThumbnailStorage.Page(_cell.Page), new Rect(pixels.X + 0.5f, pixels.Y + 0.5f, pixels.Width - 1, pixels.Height - 1), ImageStyle.Center);
        return true;
    }

    // The thumbnail over the document's bounds; false when it has no image yet (the document
    // draws DrawPlaceholder). Drawn for the first time it starts reading its geometry at once,
    // not on the next frame's Update, so a document coming into view waits a frame less.
    public bool DrawWorkspace(Rect bounds)
    {
        Want();
        if (!HasImage)
        {
            CountDraw(this, image: false);
            BeginLoad();
            return false;
        }
        CountDraw(this, image: true);
        using var _ = Graphics.PushState();
        Graphics.SetShader(EditorAssets.Shaders.Texture);
        Graphics.SetTexture(ThumbnailStorage.PageHandle(_cell));
        Graphics.SetTextureFilter(TextureFilter.Linear);
        Graphics.SetBlendMode(BlendMode.Premultiplied);
        Graphics.SetColor(Color.White);
        Graphics.SetLayer(EditorLayer.Document);
        Graphics.Draw(bounds, _cell.Uv);
        return true;
    }

    // What a 3D document draws in the workspace when its thumbnail has no image: while one is
    // coming, its type's icon dim in the workspace's own grey (a document coming into view, or
    // framed from the project tree, shows its image a few frames later without a white flash);
    // with nothing to show, the icon as every other type draws it.
    public static void DrawPlaceholder(MeshThumbnail thumbnail, Sprite icon)
    {
        using (Graphics.PushState())
        {
            Graphics.SetShader(EditorAssets.Shaders.Sprite);
            Graphics.SetLayer(EditorLayer.Document);
            Graphics.SetColor(thumbnail.Look == ThumbnailLook.Waiting ? EditorStyle.Workspace.PlaceholderColor : Color.White);
            Graphics.Draw(icon);
        }
    }

    // A thumbnail drawn that has nothing read nor being read starts reading now (Update would
    // start it next frame).
    private void BeginLoad()
    {
        SyncMaterial();
        if (_dirty && _geometry == null && _task == null && !_document.IsDisposed)
            Start();
    }

    // A preview material changed since the last render: render again.
    private void SyncMaterial()
    {
        if (_materialRevision == MeshPreviewRenderer.MaterialRevision)
            return;
        _materialRevision = MeshPreviewRenderer.MaterialRevision;
        Invalidate();
    }

    // Editor thread, once a frame (MeshPreviewRenderer.Update). Returns the vertices rendered
    // this frame (0: none), so the caller can spread big renders over frames.
    internal int Update(Shader shader, bool mayRender)
    {
        SyncMaterial();
        if (_task is { IsCompleted: true })
            Collect();
        var atlas = ThumbnailStorage.Atlas;
        if (_cell.IsValid && !atlas.IsCurrent(_cell))
        {
            // The atlas gave the cell to another thumbnail: render again when drawn again.
            _cell = default;
            _cellDrawn = false;
            if (!_dirty && _renders > 0)
                Invalidate();
        }
        if (IsWanted)
            atlas.Touch(_cell, _wantedFrame);
        if (!_dirty || !IsWanted || _document.IsDisposed)
            return 0;
        if (_geometry == null)
        {
            if (_task == null)
                Start();
            return 0;
        }
        if (!mayRender)
            return 0;
        if (!_cell.IsValid)
        {
            // Every cell is on screen: wait for one (the dim stand-in shows meanwhile).
            _cell = atlas.Claim(Time.FrameCount);
            _cellDrawn = false;
            if (!_cell.IsValid)
                return 0;
        }

        var geometry = _geometry;
        _geometry = null;
        _dirty = false;
        Render(shader, geometry);
        return Math.Max(1, geometry.Vertices.Length + geometry.Parts.Sum(p => p.Vertices.Length));
    }

    private void Start()
    {
        _cancel = new CancellationTokenSource();
        _stale = false;
        try { _task = _prepare(_cancel.Token); }
        catch (Exception error) { _task = Task.FromException<ThumbnailGeometry?>(error); }
    }

    private void Collect()
    {
        var task = _task!;
        _task = null;
        _cancel?.Dispose();
        _cancel = null;
        if (_stale || _document.IsDisposed)
        {
            _stale = false;     // dirty stays: the next Update starts again
            _ = task.Exception;
            return;
        }
        if (task.IsCanceled)
            return;
        if (task.IsFaulted)
        {
            _dirty = false;     // until the document changes
            Log.Warning($"{_document.Name}: no thumbnail: {task.Exception!.GetBaseException().Message}");
            return;
        }
        var geometry = task.Result;
        if (geometry == null || geometry.Indices.Length == 0)
        {
            _dirty = false;
            ReleaseTexture();
            return;
        }
        geometry.Loaded?.Invoke();
        _geometry = geometry;
    }

    private void Render(Shader shader, ThumbnailGeometry geometry)
    {
        var passStarted = false;
        try
        {
            var mesh = Upload(geometry.Vertices, geometry.Indices, geometry.Texture);
            if (mesh.RenderMesh.Handle == nuint.Zero)
                return;

            var target = ThumbnailStorage.Scratch;
            var model = Matrix4x4.Identity;
            var boundsMin = geometry.BoundsMin;
            var boundsMax = geometry.BoundsMax;
            if (geometry.View == ThumbnailView.Character)
            {
                model = Matrix4x4.CreateRotationY(MathF.PI);
                (boundsMin, boundsMax) = (new Vector3(-boundsMax.X, boundsMin.Y, -boundsMax.Z), new Vector3(-boundsMin.X, boundsMax.Y, -boundsMin.Z));
            }
            Frame(geometry.FrameMin ?? boundsMin, geometry.FrameMax ?? boundsMax, boundsMin, boundsMax, geometry.View);

            Graphics.BeginPass(target, Color.Transparent);
            passStarted = true;
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.SetShader(shader);
            _renderedSource = MeshPreviewRenderer.BindMaterialTextures(geometry.Texture);
            _renderedTexture = geometry.Texture;
            _renders++;
            _renderedFrame = Time.FrameCount;
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetLayer(EditorLayer.Document);
            // The shader's own light, as Material Preview's Studio shows it.
            Graphics.OverrideUniform(Environment3D.UniformName, View3D.StudioConstants(_camera.ViewMatrix, _camera.ProjectionMatrix, _camera.Position));
            global::NoZ.Graphics3D.Draw(mesh, model, _camera.ViewProjectionMatrix);
            foreach (var part in geometry.Parts)
            {
                var drawn = Upload(part.Vertices, part.Indices, part.Texture);
                if (drawn.RenderMesh.Handle == nuint.Zero) continue;
                var source = MeshPreviewRenderer.BindMaterialTextures(part.Texture);
                if (source == PreviewTextureSource.Missing) _renderedSource = source;
                global::NoZ.Graphics3D.Draw(drawn, model, _camera.ViewProjectionMatrix);
            }
            Graphics.EndPass();
            passStarted = false;
            ThumbnailStorage.Copy(_cell);
            _cellDrawn = true;
        }
        catch (Exception ex)
        {
            if (passStarted && Graphics.IsRenderTexturePassActive)
                Graphics.EndPass();
            Log.Warning($"{_document.Name}: thumbnail render failed: {ex.Message}");
        }
    }

    // A mesh for this render only.
    private Mesh Upload(MeshVertex3D[] vertices, uint[] indices, string texture)
    {
        var mesh = Mesh.Create($"{_document.Name}_thumbnail", vertices, indices, [], texture);
        MeshPreviewRenderer.Retire(mesh);
        return mesh;
    }

    // A fixed 3/4 view (yaw 45 degrees off the Z axis), pulled back just far enough that the eight
    // corners of the framed box fit the square view with a margin; the far plane takes in all of
    // the bounds.
    private void Frame(Vector3 min, Vector3 max, Vector3 boundsMin, Vector3 boundsMax, ThumbnailView view)
    {
        const float yaw = MathF.PI * 0.25f;
        var pitch = view == ThumbnailView.Level ? MathF.PI * 0.3f : MathF.PI * 0.15f;
        var margin = view == ThumbnailView.Level ? 1.03f : 1.08f;
        var cosPitch = MathF.Cos(pitch);
        var toEye = new Vector3(cosPitch * MathF.Sin(yaw), MathF.Sin(pitch), cosPitch * MathF.Cos(yaw));
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, toEye));
        var up = Vector3.Cross(toEye, right);
        var target = (min + max) * 0.5f;
        var tan = MathF.Tan(_camera.FieldOfView * 0.5f) / margin;
        var distance = 0f;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z) - target;
            var z = Vector3.Dot(corner, toEye);
            distance = MathF.Max(distance, z + MathF.Abs(Vector3.Dot(corner, right)) / tan);
            distance = MathF.Max(distance, z + MathF.Abs(Vector3.Dot(corner, up)) / tan);
        }
        var radius = MathF.Max((max - min).Length() * 0.5f, 0.01f);
        distance = MathF.Max(distance, 0.05f);
        var near = MathF.Max((distance - radius) * 0.9f, MathF.Max(radius * 0.001f, 0.001f));
        _camera.Position = target + toEye * distance;
        _camera.Target = target;
        _camera.NearClip = near;
        var behind = radius;
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? boundsMin.X : boundsMax.X, (i & 2) == 0 ? boundsMin.Y : boundsMax.Y,
                (i & 4) == 0 ? boundsMin.Z : boundsMax.Z);
            behind = MathF.Max(behind, -Vector3.Dot(corner - target, toEye));
        }
        _camera.FarClip = MathF.Max(distance + behind * 1.05f, near + 1f);
        _camera.ProjectionOffset = Vector2.Zero;
        _camera.Update(new Vector2Int(Size, Size));
    }

    private void ReleaseTexture()
    {
        ThumbnailStorage.Atlas.Free(_cell);
        _cell = default;
        _cellDrawn = false;
    }

    public void Release()
    {
        if (_task != null)
        {
            _cancel?.Cancel();
            var cancel = _cancel;
            _ = _task.ContinueWith(t => { _ = t.Exception; cancel?.Dispose(); }, TaskScheduler.Default);
        }
        _task = null;
        _cancel = null;
        _geometry = null;
        _dirty = true;
        ReleaseTexture();
    }

    // ---------------------------------------------------------------- the draw trace

    // thumbnail trace <frames>: a line a frame with what the workspace drew the frame before, its
    // thumbnails with their image and without (and why), the atlas's cells and evictions.
    private static int _traceFrames;
    private static int _drawnImages;
    private static readonly List<MeshThumbnail> _drawnWithout = [];
    private static int _tracedEvictions;

    private static void CountDraw(MeshThumbnail thumbnail, bool image)
    {
        if (_traceFrames <= 0) return;
        if (image) _drawnImages++;
        else _drawnWithout.Add(thumbnail);
    }

    // Start of a frame (MeshPreviewRenderer.Update): the last frame's draws.
    internal static void TraceFrame()
    {
        if (_traceFrames <= 0) return;
        _traceFrames--;
        var atlas = ThumbnailStorage.Atlas;
        var without = string.Join(", ", _drawnWithout.Take(8).Select(t => $"{t._document.Name} ({t.WhyNoImage()})"));
        Log.Info($"thumbnail trace frame {Time.FrameCount - 1}: drawn {_drawnImages} with image, {_drawnWithout.Count} without" +
                 (without.Length > 0 ? $" [{without}{(_drawnWithout.Count > 8 ? ", ..." : "")}]" : "") +
                 $"; cells {atlas.CellsInUse}/{atlas.Capacity}, evictions +{atlas.Evictions - _tracedEvictions}");
        _tracedEvictions = atlas.Evictions;
        _drawnImages = 0;
        _drawnWithout.Clear();
    }

    private string WhyNoImage() =>
        _task != null ? "parsing" :
        _dirty && _geometry != null ? (_cell.IsValid ? "waiting to render" : "waiting for a cell") :
        _dirty ? (_renders > 0 ? "evicted" : "not started") :
        "nothing to show";

    // ---------------------------------------------------------------- script verb

    public static void RegisterScriptVerb() => EditorAutomation.RegisterVerb("thumbnail", RunVerb);

    private const int ScriptWantFrames = 120;

    // thumbnail atlas [max <n>]: see RunAtlasVerb.
    // thumbnail <asset>|all [expect <state>]: one line a thumbnail (Describe); an asset's is
    // loaded and rendered over the next frames even off screen (wait, then ask again). expect
    // fails the step unless the asset's last render (every rendered one, with all) drew so.
    private static string? RunVerb(string[] a)
    {
        if (a.Length >= 2 && a[1].Equals("atlas", StringComparison.OrdinalIgnoreCase))
            return RunAtlasVerb(a);
        if (a.Length >= 2 && a[1].Equals("trace", StringComparison.OrdinalIgnoreCase))
        {
            if (a.Length != 3 || !int.TryParse(a[2], out var frames) || frames < 0)
                return "thumbnail trace <frames>";
            _traceFrames = frames;
            _tracedEvictions = ThumbnailStorage.Atlas.Evictions;
            _drawnImages = 0;
            _drawnWithout.Clear();
            return null;
        }
        const string usage = "thumbnail <asset>|all [expect textured|untextured|mesh|host|white|missing]";
        if (a.Length < 2 || (a.Length != 2 && (a.Length != 4 || !a[2].Equals("expect", StringComparison.OrdinalIgnoreCase))))
            return usage;
        var expect = a.Length == 4 ? a[3].ToLowerInvariant() : null;
        if (expect is not (null or "textured" or "untextured" or "mesh" or "host" or "white" or "missing"))
            return usage;
        var all = a[1].Equals("all", StringComparison.OrdinalIgnoreCase);
        var failures = new List<string>();
        var found = 0;
        foreach (var document in Project.Documents)
        {
            if (Of(document) is not { } thumbnail) continue;
            if (!all && !document.Name.Equals(a[1], StringComparison.OrdinalIgnoreCase)) continue;
            found++;
            if (!all) thumbnail.Want(ScriptWantFrames);
            Log.Info($"thumbnail {document.Name} ({document.Def.Name}): {thumbnail.Describe()}");
            if (expect == null || (all && thumbnail.RenderCount == 0)) continue;
            var matches = thumbnail.RenderCount > 0 && expect switch
            {
                "textured" => thumbnail.IsTextured,
                "untextured" => !thumbnail.IsTextured,
                _ => thumbnail.RenderedSource == expect,
            };
            if (!matches) failures.Add(document.Name);
        }
        if (found == 0)
            return $"thumbnail: no 3D document '{a[1]}'";
        if (failures.Count > 0)
            return $"thumbnail: expected {expect}: {string.Join(", ", failures)}";
        return null;
    }

    // thumbnail atlas [max <n>]: the shared storage's pages, cells and render textures; max fails
    // the step when the thumbnails hold more render textures than n. thumbnail atlas limit <cells>
    // starts the storage over with fewer cells, to see them recycled.
    private static string? RunAtlasVerb(string[] a)
    {
        const string usage = "thumbnail atlas [max <render textures>] | thumbnail atlas limit <cells 1..512>";
        if (a.Length == 4 && a[2].Equals("limit", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(a[3], out var cells) || cells < 1 || cells > ThumbnailAtlas.DefaultCapacity)
                return usage;
            ThumbnailStorage.Limit(cells);
            Log.Info($"thumbnail atlas: started over with {cells} cells");
            return null;
        }
        var max = int.MaxValue;
        if (a.Length != 2 && (a.Length != 4 || !a[2].Equals("max", StringComparison.OrdinalIgnoreCase) || !int.TryParse(a[3], out max)))
            return usage;
        var atlas = ThumbnailStorage.Atlas;
        var all = Project.Documents.Select(Of).OfType<MeshThumbnail>().ToList();
        var thumbnails = all.Count;
        var images = all.Count(t => t.HasImage);
        var drawn = all.Count(t => t.IsWanted);
        var count = ThumbnailStorage.RenderTextureCount;
        Log.Info($"thumbnail atlas: {thumbnails} thumbnails, {drawn} drawn now, {images} with an image, {atlas.CellsInUse}/{atlas.Capacity} cells, " +
                 $"{atlas.PageCount}/{atlas.MaxPages} pages, {atlas.Evictions} evictions, {atlas.DeviceResets} device resets, {count} render textures");
        return count > max ? $"thumbnail atlas: {count} render textures, more than {max}" : null;
    }

    // Geometry builders (any thread).

    public static ThumbnailGeometry FromMesh(MeshVertex3D[] vertices, uint[] indices, ThumbnailView view = ThumbnailView.Object,
        string texture = "", Action? loaded = null)
    {
        Bounds(vertices, indices, out var min, out var max);
        Vector3? frameMin = null, frameMax = null;
        if (view == ThumbnailView.Level)
        {
            Percentiles(vertices, LevelFramePercentile, out var low, out var high);
            frameMin = Vector3.Max(low, min);
            frameMax = Vector3.Min(high, max);
        }
        return new ThumbnailGeometry
        {
            Vertices = vertices,
            Indices = indices,
            BoundsMin = min,
            BoundsMax = max,
            FrameMin = frameMin,
            FrameMax = frameMax,
            View = view,
            Texture = texture,
            Loaded = loaded,
        };
    }

    // A mesh with what it holds (MeshPropPreview.AtRest): one mesh a texture, its own first; yaw:
    // its .meta's, which turns the whole.
    public static ThumbnailGeometry FromHolder(ImportedMesh own, string texture, IEnumerable<ThumbnailPart> props, float yaw, ThumbnailView view)
    {
        var turn = Matrix4x4.CreateRotationY(yaw * (MathF.PI / 180f));
        var parts = new List<ThumbnailPart>();
        foreach (var group in props.Prepend(new ThumbnailPart(own.Vertices, own.Indices, texture)).GroupBy(p => p.Texture))
        {
            var vertices = new List<MeshVertex3D>();
            var indices = new List<uint>();
            foreach (var part in group)
            {
                var first = (uint)vertices.Count;
                foreach (var v in part.Vertices)
                    vertices.Add(yaw == 0f ? v : MeshPropPreview.With(v, Vector3.Transform(v.Position, turn), Vector3.TransformNormal(v.Normal, turn)));
                foreach (var index in part.Indices) indices.Add(first + index);
            }
            if (indices.Count > 0) parts.Add(new ThumbnailPart([.. vertices], [.. indices], group.Key));
        }
        if (parts.Count == 0) return FromMesh([], [], view, texture);
        Vector3 min = new(float.MaxValue), max = new(float.MinValue);
        foreach (var part in parts)
        {
            Bounds(part.Vertices, part.Indices, out var low, out var high);
            (min, max) = (Vector3.Min(min, low), Vector3.Max(max, high));
        }
        return new ThumbnailGeometry
        {
            Vertices = parts[0].Vertices, Indices = parts[0].Indices, Texture = parts[0].Texture, Parts = parts[1..],
            BoundsMin = min, BoundsMax = max, View = view,
        };
    }

    // A skinned mesh in its rest pose, skinned on the CPU into a static mesh so it draws with the
    // same preview material and light as every other thumbnail. A rest pose that collapses the
    // mesh (no extent, or not finite) falls back to the first frame of the first clip.
    public static ThumbnailGeometry FromSkinned(SkinnedMesh mesh, Action? loaded = null)
    {
        var joints = mesh.JointCount;
        var world = new Matrix4x4[joints];
        var skin = new Matrix4x4[joints];
        mesh.ComputeSkin(mesh.RestPose, world, skin);
        var vertices = Skin(mesh, skin);
        Bounds(vertices, mesh.Indices, out var min, out var max);
        if (IsDegenerate(min, max) && mesh.Clips.Length > 0)
        {
            var pose = new JointPose[joints];
            mesh.Clips[0].Sample(0, loop: false, pose);
            mesh.ComputeSkin(pose, world, skin);
            vertices = Skin(mesh, skin);
            Bounds(vertices, mesh.Indices, out min, out max);
        }
        return new ThumbnailGeometry
        {
            Vertices = vertices,
            Indices = mesh.Indices,
            BoundsMin = min,
            BoundsMax = max,
            Texture = mesh.Texture,
            View = ThumbnailView.Character,
            Loaded = loaded,
        };
    }

    private static bool IsDegenerate(Vector3 min, Vector3 max)
    {
        var size = max - min;
        return !float.IsFinite(size.X + size.Y + size.Z) || size.Length() < 1e-4f;
    }

    private static MeshVertex3D[] Skin(SkinnedMesh mesh, Matrix4x4[] skin)
    {
        var source = mesh.Vertices;
        var vertices = new MeshVertex3D[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            ref readonly var v = ref source[i];
            var position = Vector3.Zero;
            var normal = Vector3.Zero;
            var total = 0f;
            for (var k = 0; k < 4; k++)
            {
                var w = v.Weights[k];
                if (w <= 0) continue;
                ref readonly var m = ref skin[v.GetJoint(k)];
                position += Vector3.Transform(v.Position, m) * w;
                normal += Vector3.TransformNormal(v.Normal, m) * w;
                total += w;
            }
            if (total <= 0)
            {
                position = v.Position;
                normal = v.Normal;
            }
            else if (MathF.Abs(total - 1f) > 1e-3f)
                position /= total;
            normal = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
            vertices[i] = new MeshVertex3D(position, normal, Vector4.Zero, v.TexCoord0, v.Color0);
        }
        return vertices;
    }

    // The bounds of the vertices the triangles use (a level's file bounds also cover collision
    // and clip volumes, which aren't drawn).
    public static void Bounds(MeshVertex3D[] vertices, uint[] indices, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        foreach (var index in indices)
        {
            var p = vertices[index].Position;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (indices.Length == 0)
            min = max = Vector3.Zero;
    }

    // A level frames where its geometry is, not the far corners of a ground plane or backdrop
    // around it: per axis, the vertex positions between this percentile and its complement.
    private const float LevelFramePercentile = 0.02f;
    private const int MaxPercentileSamples = 200_000;

    private static void Percentiles(MeshVertex3D[] vertices, float percentile, out Vector3 low, out Vector3 high)
    {
        var step = Math.Max(1, vertices.Length / MaxPercentileSamples);
        var count = (vertices.Length + step - 1) / step;
        var x = new float[count];
        var y = new float[count];
        var z = new float[count];
        for (int i = 0, n = 0; n < count; i += step, n++)
        {
            var p = vertices[i].Position;
            x[n] = p.X;
            y[n] = p.Y;
            z[n] = p.Z;
        }
        Array.Sort(x);
        Array.Sort(y);
        Array.Sort(z);
        var lo = Math.Clamp((int)(count * percentile), 0, count - 1);
        var hi = Math.Clamp(count - 1 - lo, 0, count - 1);
        low = new Vector3(x[lo], y[lo], z[lo]);
        high = new Vector3(x[hi], y[hi], z[hi]);
    }

    // The size of a library texture asset from its header, or zero when there is none.
    public static Vector2Int LibraryTextureSize(string name)
    {
        if (string.IsNullOrEmpty(name))
            return Vector2Int.Zero;
        var path = System.IO.Path.Combine(Project.OutputPath, "texture", name);
        try
        {
            if (!File.Exists(path))
                return Vector2Int.Zero;
            using var reader = new BinaryReader(File.OpenRead(path));
            reader.BaseStream.Position = 12 + 3;    // asset header, then format, filter, clamp
            return new Vector2Int((int)reader.ReadUInt32(), (int)reader.ReadUInt32());
        }
        catch (IOException) { return Vector2Int.Zero; }
    }
}
