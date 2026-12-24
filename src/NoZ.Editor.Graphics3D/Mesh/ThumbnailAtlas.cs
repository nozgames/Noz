//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where 3D thumbnails keep their images: fixed 256 px cells on a few 2048 px atlas pages, so the
//  render targets they take stay bounded however many assets the project has (the D3D12 driver
//  has 128 render texture slots; one a thumbnail ran out at the 129th mesh).
//
//  ThumbnailAtlas hands out the cells (no GPU, testable): a free cell on the pages made so far,
//  then a new cell (on a new page when one is full) up to Capacity, then the cell least recently
//  drawn by a thumbnail not drawn for KeepFrames frames. A cell carries a generation: one handed
//  to another thumbnail is no longer current for the old one (IsCurrent), which renders again
//  into a new cell when it is drawn again, so a recycled cell never shows the wrong asset. When
//  every cell is on screen a thumbnail waits for one (it shows its icon meanwhile).
//
//  ThumbnailStorage holds the GPU side: the pages (single-sample RGBA8 render textures, made as
//  cells land on them) and one 4x MSAA scratch target with depth a thumbnail renders into, which
//  is then copied into its cell by a pass that keeps the rest of the page (Graphics.ResumePass).
//  The scratch is reused by every render of a frame (each its own pair of passes), so the render
//  textures are at most MaxPages + 1 (9).
//
//  A replaced graphics device (Graphics.DeviceGeneration: D3D12 device-lost recovery) leaves the
//  pages empty: ThumbnailStorage.CheckDevice sees the new generation, every cell stops being
//  current (ThumbnailAtlas.SyncDevice) and each page's next copy clears it, so every thumbnail
//  on screen renders again.
//

using System.Numerics;
using NoZ;

namespace NoZ.Editor.Graphics3D;

public readonly record struct ThumbnailCell(int Index, int Generation)
{
    public bool IsValid => Generation != 0;
    public int Page => Index / ThumbnailAtlas.CellsPerPage;
    private int Slot => Index % ThumbnailAtlas.CellsPerPage;

    // Where the cell is on its page, in pixels.
    public RectInt Pixels => new(
        Slot % ThumbnailAtlas.CellsPerRow * ThumbnailAtlas.CellSize,
        Slot / ThumbnailAtlas.CellsPerRow * ThumbnailAtlas.CellSize,
        ThumbnailAtlas.CellSize, ThumbnailAtlas.CellSize);

    // The cell's image on its page, inset half a texel so filtering never reads a neighbour.
    public Rect Uv
    {
        get
        {
            var pixels = Pixels;
            const float size = ThumbnailAtlas.PageSize;
            return Rect.FromMinMax(
                (pixels.X + 0.5f) / size, (pixels.Y + 0.5f) / size,
                (pixels.X + pixels.Width - 0.5f) / size, (pixels.Y + pixels.Height - 0.5f) / size);
        }
    }
}

public sealed class ThumbnailAtlas
{
    public const int CellSize = MeshThumbnail.Size;
    public const int PageSize = 2048;
    public const int CellsPerRow = PageSize / CellSize;
    public const int CellsPerPage = CellsPerRow * CellsPerRow;
    public const int DefaultMaxPages = 8;
    public const int DefaultCapacity = DefaultMaxPages * CellsPerPage;
    // A thumbnail drawn in the last KeepFrames frames keeps its cell (drawing wants it again
    // within two frames, so anything on screen does).
    public const int DefaultKeepFrames = 60;

    private readonly int _keepFrames;
    private readonly int[] _generation;
    private readonly int[] _usedFrame;
    private readonly bool[] _taken;
    private int _cells;             // cells handed out so far (first come, page by page)
    private int _deviceGeneration;  // the graphics device the pages' images were drawn on
    // Shared by every atlas: a cell of one made before (ThumbnailStorage.Limit) never passes
    // for a cell of the next.
    private static int _nextGeneration = 1;

    // capacity: cells at most (a whole number of pages by default; fewer to see recycling).
    // deviceGeneration: Graphics.DeviceGeneration now (SyncDevice).
    public ThumbnailAtlas(int capacity = DefaultCapacity, int keepFrames = DefaultKeepFrames, int deviceGeneration = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(keepFrames, 2);
        Capacity = capacity;
        _keepFrames = keepFrames;
        _deviceGeneration = deviceGeneration;
        _generation = new int[capacity];
        _usedFrame = new int[capacity];
        _taken = new bool[capacity];
    }

    public int Capacity { get; }
    public int MaxPages => (Capacity + CellsPerPage - 1) / CellsPerPage;
    public int PageCount => (_cells + CellsPerPage - 1) / CellsPerPage;
    public int CellsInUse { get; private set; }
    public int Evictions { get; private set; }
    public int DeviceResets { get; private set; }

    // A cell for a new image, wanted at frame; invalid when every cell is held by a thumbnail
    // drawn in the last KeepFrames frames.
    public ThumbnailCell Claim(int frame)
    {
        var index = -1;
        for (var i = 0; i < _cells && index < 0; i++)
            if (!_taken[i]) index = i;
        if (index < 0 && _cells < Capacity)
            index = _cells++;
        if (index < 0)
        {
            var oldest = int.MaxValue;
            for (var i = 0; i < _cells; i++)
                if (frame - _usedFrame[i] > _keepFrames && _usedFrame[i] < oldest)
                {
                    oldest = _usedFrame[i];
                    index = i;
                }
            if (index < 0)
                return default;
            Evictions++;
            CellsInUse--;
        }
        _taken[index] = true;
        _usedFrame[index] = frame;
        _generation[index] = _nextGeneration++;
        CellsInUse++;
        return new ThumbnailCell(index, _generation[index]);
    }

    // Still the image of whoever claimed it (not freed, not handed to another thumbnail).
    public bool IsCurrent(ThumbnailCell cell) =>
        cell.IsValid && (uint)cell.Index < (uint)_cells && _taken[cell.Index] && _generation[cell.Index] == cell.Generation;

    public void Touch(ThumbnailCell cell, int frame)
    {
        if (IsCurrent(cell))
            _usedFrame[cell.Index] = Math.Max(_usedFrame[cell.Index], frame);
    }

    public void Free(ThumbnailCell cell)
    {
        if (!IsCurrent(cell))
            return;
        _taken[cell.Index] = false;
        _generation[cell.Index] = 0;
        CellsInUse--;
    }

    // The graphics device's generation (Graphics.DeviceGeneration) at the start of a frame: a new
    // one means the pages lost their images, so no cell is current any more (each thumbnail
    // claims a cell again and renders anew). True when it was new.
    public bool SyncDevice(int deviceGeneration)
    {
        if (deviceGeneration == _deviceGeneration)
            return false;
        _deviceGeneration = deviceGeneration;
        Clear();
        DeviceResets++;
        return true;
    }

    public void Clear()
    {
        Array.Clear(_taken);
        Array.Clear(_generation);
        Array.Clear(_usedFrame);
        _cells = 0;
        CellsInUse = 0;
    }
}

// The GPU side of the thumbnail cells (editor thread).
public static class ThumbnailStorage
{
    public static ThumbnailAtlas Atlas { get; private set; } = new();
    private static readonly RenderTexture?[] _pages = new RenderTexture?[ThumbnailAtlas.DefaultMaxPages];
    private static readonly bool[] _pageDrawn = new bool[ThumbnailAtlas.DefaultMaxPages];
    private static RenderTexture? _scratch;

    // Render textures the thumbnails hold now: the pages made and the scratch target.
    public static int RenderTextureCount => _pages.Count(p => p != null) + (_scratch != null ? 1 : 0);

    // The scratch target a thumbnail renders into, before Copy puts it in its cell.
    internal static RenderTexture Scratch => _scratch ??= RenderTexture.Create(
        ThumbnailAtlas.CellSize, ThumbnailAtlas.CellSize, sampleCount: 4, format: TextureFormat.RGBA8,
        name: "ThumbnailScratch", depth: true);

    internal static RenderTexture Page(int page) => _pages[page] ??= RenderTexture.Create(
        ThumbnailAtlas.PageSize, ThumbnailAtlas.PageSize, sampleCount: 1, format: TextureFormat.RGBA8,
        name: $"ThumbnailAtlas{page}");

    public static nuint PageHandle(ThumbnailCell cell) => _pages[cell.Page]?.Handle ?? 0;

    // Copies the scratch target (as this frame's passes leave it) into the cell: a pass that
    // writes the cell alone and keeps the rest of the page. A page's first pass clears it.
    internal static void Copy(ThumbnailCell cell)
    {
        var page = Page(cell.Page);
        if (_pageDrawn[cell.Page])
            Graphics.ResumePass(page);
        else
        {
            Graphics.BeginPass(page, Color.Transparent);
            _pageDrawn[cell.Page] = true;
        }
        var pixels = cell.Pixels;
        Graphics.SetViewport(pixels);
        Graphics.SetViewProjection(Matrix4x4.CreateOrthographicOffCenter(0, 1, 1, 0, -1, 1));
        Graphics.SetTransform(Matrix3x2.Identity);
        Graphics.SetShader(EditorAssets.Shaders.Texture);
        Graphics.SetTexture(Scratch.Handle);
        Graphics.SetTextureFilter(TextureFilter.Point);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetColor(Color.White);
        Graphics.Draw(0, 0, 1, 1);
        Graphics.EndPass();
    }

    // Starts over with at most capacity cells (a script tests recycling with fewer cells than
    // thumbnails): every thumbnail's cell is gone, so each renders again when drawn.
    public static void Limit(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(capacity, ThumbnailAtlas.DefaultCapacity);
        Shutdown();
        Atlas = new ThumbnailAtlas(capacity, deviceGeneration: Graphics.DeviceGeneration);
    }

    // Before the thumbnails update each frame: after the graphics device was replaced every cell
    // goes, and each page's next copy clears it (the old images are gone with the device).
    internal static void CheckDevice()
    {
        if (!Atlas.SyncDevice(Graphics.DeviceGeneration))
            return;
        Array.Clear(_pageDrawn);
        Log.Info($"Thumbnails: the graphics device was replaced (generation {Graphics.DeviceGeneration}); every thumbnail renders again");
    }

    public static void Shutdown()
    {
        for (var i = 0; i < _pages.Length; i++)
        {
            if (_pages[i] != null)
                MeshPreviewRenderer.Retire(_pages[i]!);
            _pages[i] = null;
            _pageDrawn[i] = false;
        }
        if (_scratch != null)
            MeshPreviewRenderer.Retire(_scratch);
        _scratch = null;
        Atlas.Clear();
    }
}
