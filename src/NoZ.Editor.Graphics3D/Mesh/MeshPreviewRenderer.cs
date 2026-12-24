//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using NoZ;
using NoZ.Editor;

namespace NoZ.Editor.Graphics3D;

// What a preview's base texture slot got (MeshPreviewRenderer.BindTexture).
public enum PreviewTextureSource
{
    Mesh,       // the texture the mesh names (a library asset: a .mesh's palette)
    Host,       // the host's preview texture (MeshPreviewSettings.TextureName)
    White,      // none named, no host texture: untextured
    Missing,    // the mesh names one that isn't exported (yet): white until it is
}

// The shared preview material of 3D thumbnails and mesh editors, and the per-frame thumbnail
// renders (MeshThumbnail), outside Document.Draw so a depth render pass never nests inside the
// workspace pass. A texture asked for before it is exported (a palette still exporting at
// startup) is remembered (MissingTextures): its export, or the file showing up on disk (looked
// for twice a second), bumps MaterialRevision, so every thumbnail drawn white renders again.
public static class MeshPreviewRenderer
{
    private static MeshPreviewSettings? _settings;

    private static Shader? _shader;
    private static Texture? _texture;
    private static readonly Dictionary<string, Texture> _meshTextures = [];
    private static readonly Dictionary<string, Texture> _additionalTextures = [];
    // A texture's flat twin by its name (GetFlatTexture); null: it isn't a gradient palette.
    private static readonly Dictionary<string, Texture?> _flatTextures = [];
    private static bool _initialized;
    public static int MaterialRevision { get; private set; }
    public static MissingTextures Missing { get; } = new();
    private const int MissingPollFrames = 30;
    private static int _missingPolledFrame;

    internal static void Configure(MeshPreviewSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(settings.ShaderName);
        Shutdown();
        _settings = settings;
    }

    // Binds a mesh's own texture when it names one (Mesh.Texture), otherwise the host-selected
    // preview texture, or white when none is available; says which it bound. flat: a gradient
    // palette's flat twin in its place (GetFlatTexture).
    public static PreviewTextureSource BindTexture(string? meshTexture = null, bool flat = false)
    {
        var source = ResolveTexture(meshTexture, out var texture);
        Graphics.SetTexture(flat ? GetFlatTexture(texture) ?? texture : texture);
        Graphics.SetTextureFilter(_settings?.TextureFilter ?? TextureFilter.Linear);
        return source;
    }

    public static PreviewTextureSource ResolveTexture(string? meshTexture, out Texture texture)
    {
        EnsureInitialized();
        var textureName = _settings?.TextureName;
        if (_texture == null && !string.IsNullOrEmpty(textureName))
        {
            var texturePath = System.IO.Path.Combine(Project.OutputPath, "texture", textureName);
            if (File.Exists(texturePath))
                _texture = Asset.Load(
                    AssetType.Texture,
                    textureName,
                    useRegistry: false,
                    libraryPath: Project.OutputPath) as Texture;
            else
                Missing.Note(textureName);
        }

        var own = meshTexture != textureName ? GetMeshTexture(meshTexture) : null;
        if (own != null)
        {
            texture = own;
            return PreviewTextureSource.Mesh;
        }
        if (_texture != null)
        {
            texture = _texture;
            return string.IsNullOrEmpty(meshTexture) || meshTexture == textureName ? PreviewTextureSource.Host : PreviewTextureSource.Missing;
        }
        texture = Graphics.WhiteTexture;
        return string.IsNullOrEmpty(meshTexture) ? PreviewTextureSource.White : PreviewTextureSource.Missing;
    }

    // The texture a mesh names (a library asset, loaded once), or
    // null: what the mesh views draw it with (the paint panel's gradient strips too).
    public static Texture? GetMeshTexture(string? meshTexture)
    {
        if (string.IsNullOrEmpty(meshTexture)) return null;
        if (_meshTextures.TryGetValue(meshTexture, out var own)) return own;
        if (!File.Exists(System.IO.Path.Combine(Project.OutputPath, "texture", meshTexture)))
        {
            Missing.Note(meshTexture);
            return null;
        }
        own = Asset.Load(AssetType.Texture, meshTexture, useRegistry: false, libraryPath: Project.OutputPath) as Texture;
        if (own != null) _meshTextures[meshTexture] = own;
        return own;
    }

    // A gradient palette's texture without its gradients (View3D.FlatColors): the same size and
    // filter, each gradient's slot its colour at tone 0.5 all over (MeshPalette.FlatPixels), so
    // whatever is drawn with it looks as with every corner at that tone, its UVs untouched. Null
    // for a texture that isn't a gradient palette's (it stays as it is). Made from the .palette
    // when first asked for and kept until the palette is exported again: the exported texture,
    // shown otherwise, changes then too.
    private static Texture? GetFlatTexture(Texture texture)
    {
        if (ReferenceEquals(texture, Graphics.WhiteTexture)) return null;
        if (_flatTextures.TryGetValue(texture.Name, out var flat)) return flat;
        if (LoadGradientPalette(texture.Name) is { } palette)
            flat = Texture.Create(palette.Size, palette.Size, MemoryMarshal.AsBytes(palette.FlatPixels().AsSpan()),
                TextureFormat.RGBA8, texture.Filter, texture.Name + "_flat");
        _flatTextures[texture.Name] = flat;
        return flat;
    }

    private static MeshPalette? LoadGradientPalette(string name)
    {
        if (MeshDocument.PaletteSourcePath(name) is not { } path) return null;
        try
        {
            return MeshPaletteDocument.IsGradientFile(path) ? MeshPalette.Load(path, name) : null;
        }
        catch (Exception e) when (e is IOException or FormatException)
        {
            // Being written, or broken: its next export asks again.
            Log.Warning($"{path}: no flat colours for the mesh views ({e.Message})");
            return null;
        }
    }

    // Binds the complete host preview material, including auxiliary maps; says what the base
    // slot got. flat: the base texture without its gradients, as BindTexture.
    public static PreviewTextureSource BindMaterialTextures(string? meshTexture = null, bool flat = false)
    {
        var source = BindTexture(meshTexture, flat);
        var shader = GetShader();
        if (shader == null) return source;
        var count = shader.Bindings.Count(b => b.Type is ShaderBindingType.Texture2D or
            ShaderBindingType.Texture2DArray or ShaderBindingType.Texture2DUnfilterable);
        for (var slot = 1; slot < count; slot++)
        {
            Texture? texture = null;
            if (_settings is { } settings && slot <= settings.AdditionalTextures.Count)
            {
                var name = settings.AdditionalTextures[slot - 1];
                if (!_additionalTextures.TryGetValue(name, out texture) &&
                    File.Exists(System.IO.Path.Combine(Project.OutputPath, "texture", name)))
                {
                    texture = Asset.Load(AssetType.Texture, name, useRegistry: false, libraryPath: Project.OutputPath) as Texture;
                    if (texture != null) _additionalTextures[name] = texture;
                }
            }
            Graphics.SetTexture(texture ?? Graphics.WhiteTexture, slot);
            Graphics.SetTextureFilter(TextureFilter.Linear, slot);
        }
        return source;
    }

    /// <summary>Returns a shared shader owned by this service; callers must not dispose it.</summary>
    public static Shader? GetShader()
    {
        if (!Project.IsInitialized || _settings == null)
            return null;

        EnsureInitialized();

        if (_shader == null)
        {
            var shaderPath = System.IO.Path.Combine(Project.OutputPath, "shader", _settings.ShaderName);
            if (!File.Exists(shaderPath))
                return null;

            _shader = Asset.Load(
                AssetType.Shader,
                _settings.ShaderName,
                useRegistry: false,
                libraryPath: Project.OutputPath) as Shader;
        }

        return _shader;
    }

    // Thumbnails drawn in the last frames load in the background (MeshThumbnail); this renders
    // the ones whose geometry arrived, a few a frame and one big level at most, so filling a grid
    // never stalls the editor.
    private const int MaxRendersPerFrame = 4;
    private const int MaxVerticesPerFrame = 250_000;
    private static readonly List<(IDisposable Resource, int Frame)> _retired = [];

    public static void Update()
    {
        MeshThumbnail.TraceFrame();
        DisposeRetired(force: false);
        PollMissingTextures();
        ThumbnailStorage.CheckDevice();
        var shader = GetShader();
        if (shader == null)
            return;
        MeshPicture.Update(shader);

        var renders = 0;
        var vertices = 0;
        var pending = false;
        foreach (var document in Project.Documents.Concat(Project.AssetDocuments).Distinct())
        {
            if (document is MeshDocument mesh)
            {
                var previewStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                mesh.UpdatePreview();
                StartupTimeline.Detail("mesh preview", document.Name, previewStarted);
            }
            if (document is not IThumbnailDocument thumbnailDocument)
                continue;
            var thumbnail = thumbnailDocument.Thumbnail;
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var rendered = thumbnail.Update(shader, renders < MaxRendersPerFrame && vertices < MaxVerticesPerFrame);
            StartupTimeline.Detail("thumbnail", document.Name, start);
            if (rendered > 0)
            {
                renders++;
                vertices += rendered;
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (elapsed > _fillLongest)
                {
                    _fillLongest = elapsed;
                    _fillLongestName = document.Name;
                    _fillLongestVertices = rendered;
                }
            }
            pending |= thumbnail.IsPending;
        }
        LogFill(renders, pending);
    }

    // One line when a burst of thumbnails is done: how many, how long, the longest render.
    private static long _fillStart;
    private static int _fillRenders;
    private static double _fillLongest;
    private static string _fillLongestName = "";
    private static int _fillLongestVertices;

    private static void LogFill(int renders, bool pending)
    {
        if (pending && _fillStart == 0)
            _fillStart = System.Diagnostics.Stopwatch.GetTimestamp();
        _fillRenders += renders;
        if (pending || _fillStart == 0)
            return;
        if (_fillRenders > 0)
            Log.Info($"Thumbnails: {_fillRenders} rendered in {System.Diagnostics.Stopwatch.GetElapsedTime(_fillStart).TotalMilliseconds:0} ms, " +
                     $"longest render {_fillLongest:0.0} ms ({_fillLongestName}, {_fillLongestVertices:N0} vertices) (t={Time.TotalTime:0.0} s)");
        _fillStart = 0;
        _fillRenders = 0;
        _fillLongest = 0;
    }

    // A texture asked for before it existed that is on disk now (exported by this editor, an
    // `editor import` or a sync): every thumbnail renders again with it.
    private static void PollMissingTextures()
    {
        if (Missing.Count == 0 || !Project.IsInitialized || Time.FrameCount - _missingPolledFrame < MissingPollFrames)
            return;
        _missingPolledFrame = Time.FrameCount;
        var output = Project.OutputPath;
        if (Missing.Poll(name => File.Exists(System.IO.Path.Combine(output, "texture", name))))
            MaterialRevision++;
    }

    // GPU resources a render of this frame used: freed two frames later, after the frame that
    // records their draws (the driver frees a mesh's slot at once).
    internal static void Retire(IDisposable resource) => _retired.Add((resource, Time.FrameCount));

    private static void DisposeRetired(bool force)
    {
        for (var i = _retired.Count - 1; i >= 0; i--)
        {
            if (!force && Time.FrameCount - _retired[i].Frame < 2)
                continue;
            _retired[i].Resource.Dispose();
            _retired.RemoveAt(i);
        }
    }

    public static void Shutdown()
    {
        if (_initialized)
        {
            Project.OnExported -= OnDocumentExported;
            _initialized = false;
        }

        foreach (var document in Project.Documents.Concat(Project.AssetDocuments).Distinct().OfType<IThumbnailDocument>())
            document.Thumbnail.Release();
        ThumbnailStorage.Shutdown();
        DisposeRetired(force: true);

        _shader?.Dispose();
        _shader = null;
        View3DShaders.Shutdown();
        _texture?.Dispose();
        _texture = null;
        foreach (var texture in _meshTextures.Values) texture.Dispose();
        _meshTextures.Clear();
        foreach (var texture in _flatTextures.Values) texture?.Dispose();
        _flatTextures.Clear();
        foreach (var texture in _additionalTextures.Values) texture.Dispose();
        _additionalTextures.Clear();
        Missing.Clear();
        MaterialRevision++;
        _settings = null;
    }

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        Project.OnExported += OnDocumentExported;
        _initialized = true;
    }

    private static void OnDocumentExported(Document document)
    {
        if (document is IThumbnailDocument thumbnailDocument)
            thumbnailDocument.Thumbnail.Invalidate();
        // A texture a thumbnail asked for before it was exported: drawn white until now.
        var arrived = document.Def.Type == AssetType.Texture && Missing.Arrived(document.Name);
        if (document.Def.Type == AssetType.Texture && _flatTextures.Remove(document.Name, out var flat) && flat != null)
            Retire(flat);

        if (document.Def.Type == AssetType.Shader && document.Name == _settings?.ShaderName)
        {
            _shader?.Dispose();
            _shader = null;
        }
        else if (document.Def.Type == AssetType.Texture && document.Name == _settings?.TextureName)
        {
            _texture?.Dispose();
            _texture = null;
        }
        else if (document.Def.Type == AssetType.Texture && _meshTextures.Remove(document.Name, out var meshTexture))
            Retire(meshTexture);
        else if (document.Def.Type == AssetType.Texture && _settings?.AdditionalTextures.Contains(document.Name) == true)
        {
            if (_additionalTextures.Remove(document.Name, out var texture)) Retire(texture);
        }
        else if (!arrived)
            return;

        // Every thumbnail renders again (MeshThumbnail.Update compares the revision).
        MaterialRevision++;
    }
}

// Texture names a preview asked for that weren't exported then (editor thread). Poll drops the
// ones that exist now and says whether any did; Arrived drops one by name (its export).
public sealed class MissingTextures
{
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly List<string> _found = [];

    public int Count => _names.Count;
    public bool Contains(string name) => _names.Contains(name);
    public void Note(string name)
    {
        if (!string.IsNullOrEmpty(name)) _names.Add(name);
    }
    public bool Arrived(string name) => _names.Remove(name);
    public void Clear() => _names.Clear();

    public bool Poll(Func<string, bool> exists)
    {
        _found.Clear();
        foreach (var name in _names)
            if (exists(name)) _found.Add(name);
        foreach (var name in _found)
            _names.Remove(name);
        return _found.Count > 0;
    }
}
