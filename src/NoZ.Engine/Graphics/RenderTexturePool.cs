//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;

namespace NoZ;

internal static class RenderTexturePool
{
    private struct PooledTexture
    {
        public nuint Handle;
        public int Width;
        public int Height;
        public int SampleCount;
        public TextureFormat Format;
        public bool HasDepth;
        public int Frame;
    }

    // Match the render-pass budget: multiple post-processed scene previews
    // can legitimately need more than 24 targets. GPU storage is still lazy.
    private const int MaxPooledTextures = 64;
    private static readonly PooledTexture[] _pool = new PooledTexture[MaxPooledTextures];
    private static int _frame = 1;

    // One RenderTexture per entry, made up front and pointed at whatever target the entry holds:
    // a target made for a new size (a UI scene growing or sliding in) allocates nothing.
    // A target not acquired in a frame is released, and its entry's object then reads Handle 0.
    private static readonly RenderTexture[] _textures = MakeTextures();

    private static RenderTexture[] MakeTextures()
    {
        var textures = new RenderTexture[MaxPooledTextures];
        for (var i = 0; i < MaxPooledTextures; i++)
            textures[i] = new RenderTexture(0, 0, 0);
        return textures;
    }

    // Graphics.Init: the entries' objects are made here rather than on the first Acquire.
    internal static void Init() => _ = _textures.Length;

    public static RenderTexture Acquire(int width, int height, int sampleCount = 1, bool depth = false)
    {
        var format = Graphics.RenderConfig.HDR ? TextureFormat.RGBA16F : TextureFormat.BGRA8;
        return Acquire(width, height, sampleCount, format, depth);
    }

    public static RenderTexture Acquire(int width, int height, int sampleCount, TextureFormat format, bool depth = false)
    {
        // Use existing
        for (int i = 0; i < MaxPooledTextures; i++)
        {
            ref var entry = ref _pool[i];
            if (entry.Handle != nuint.Zero &&
                entry.Frame != _frame &&
                entry.Width == width &&
                entry.Height == height &&
                entry.SampleCount == sampleCount &&
                entry.Format == format &&
                entry.HasDepth == depth)
            {
                entry.Frame = _frame;
                return _textures[i];
            }
        }

        for (int i = 0; i < MaxPooledTextures; i++)
        {
            ref var entry = ref _pool[i];
            if (entry.Handle == 0)
            {
                entry.Frame = _frame;
                entry.Width = width;
                entry.Height = height;
                entry.SampleCount = sampleCount;
                entry.Format = format;
                entry.HasDepth = depth;
                entry.Handle = Graphics.Driver.CreateRenderTexture(width, height, format: format, sampleCount: sampleCount, name: "PooledRT", depth: depth);
                _textures[i].Rebind(entry.Handle, width, height, sampleCount, format, depth);
                return _textures[i];
            }
        }

        Debug.Assert(false, "RenderTexturePool exhausted");

        return default;
    }

    internal static void FlushPendingReleases()
    {
        for (int i=0; i<MaxPooledTextures; i++)
        {
            ref var entry = ref _pool[i];
            if (entry.Handle == nuint.Zero) continue;
            if (entry.Frame >= _frame) continue;

            Release(i);
        }

        _frame++;
    }

    public static void Clear()
    {
        for (int i = 0; i < MaxPooledTextures; i++)
        {
            if (_pool[i].Handle == 0) continue;
            Release(i);
        }
    }

    private static void Release(int i)
    {
        Graphics.Driver.DestroyRenderTexture(_pool[i].Handle);
        _pool[i] = default;
        _textures[i].Rebind(0, 0, 0, 1, TextureFormat.BGRA8, false);
    }
}
