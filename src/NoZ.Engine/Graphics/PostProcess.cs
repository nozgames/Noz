//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

public static class PostProcess
{    
    private static RenderTexture? _sceneRT;
    private static RenderTexture? _currentRT;
    private static bool _active;
    private static int _width;
    private static int _height;
    private static readonly Camera _camera = new();

    // Bloom shaders
    private static Shader? _downsampleShader;
    private static Shader? _upsampleShader;
    private static Shader? _compositeShader;

    // Mip chain storage for bloom (max 8 levels = 1/256 res)
    private const int MaxMipLevels = 8;
    private static readonly RenderTexture[] _mips = new RenderTexture[MaxMipLevels];

    internal static bool IsActive => _active;

    // Graphics.Init: runs the static initializers (the camera, the mip array) up front.
    internal static void Init() => _active = false;

    /// <summary>
    /// Sampleable depth texture for the scene currently being post-processed.
    /// MSAA depth is resolved when the scene pass ends, before a blit samples it.
    /// Zero when the scene has no sampleable depth attachment.
    /// </summary>
    public static nuint SceneDepthTextureHandle => _sceneRT?.DepthTextureHandle ?? nuint.Zero;

    /// <summary>
    /// Borrowed color-texture handle for the scene currently being post-processed.
    /// This remains the original scene throughout a multi-pass effect.
    /// </summary>
    public static nuint SceneColorTextureHandle => _sceneRT?.Handle ?? nuint.Zero;

    /// <summary>
    /// Borrowed color-texture handle entering the next effect, including all
    /// previous effects. Capture before BeginBlit when a multi-pass effect needs
    /// to composite over its input. Valid only during the current scene/frame;
    /// do not dispose it or retain it across frames. Zero outside a scene.
    /// </summary>
    public static nuint CurrentColorTextureHandle => _currentRT?.Handle ?? nuint.Zero;

    /// <summary>Borrowed depth texture of the current post-process target, or zero for color-only stages.</summary>
    public static nuint CurrentDepthTextureHandle => _currentRT?.DepthTextureHandle ?? nuint.Zero;

    /// <summary>Render an offscreen scene with post-processing. The returned target
    /// is borrowed until the end of this frame; copy it before retaining the image.</summary>
    public static RenderTexture RenderScene(RenderTexture target, Color clear, Action draw)
    {
        if (Graphics.IsRenderTexturePassActive)
            throw new InvalidOperationException("RenderScene must be called outside a render pass.");
        using var state = Graphics.PushState();
        SetSceneRT(target);
        try
        {
            Graphics.BeginPass(target, clear);
            draw();
            Graphics.EndPass();
            return TakeResult() ?? target;
        }
        finally
        {
            if (Graphics.IsRenderTexturePassActive) Graphics.EndPass();
            ForceReset();
        }
    }

    internal static void ForceReset()
    {
        _sceneRT = null;
        _currentRT = null;
        _active = false;
    }

    internal static void SetSceneRT(RenderTexture rt)
    {
        _sceneRT = rt;
        _currentRT = rt;
        _width = rt.Width;
        _height = rt.Height;
        _active = false;
    }

    internal static RenderTexture? TakeResult()
    {
        var result = _currentRT;
        _active = false;
        _sceneRT = null;
        _currentRT = null;
        return result;
    }

    // Shorthand for BeginBlit + EndBlit when no extra state is needed.
    public static void Blit(Shader shader) { BeginBlit(shader, _width, _height); EndBlit(); }
    public static void Blit(Shader shader, int width, int height) { BeginBlit(shader, width, height); EndBlit(); }

    public static void BeginBlit(Shader shader, bool depth = false) => BeginBlit(shader, _width, _height, depth);

    public static void BeginBlit(Shader shader, int width, int height, bool depth = false)
    {
        if (_sceneRT == null) return;
        if (_currentRT == null) return;

        Graphics.EndPass();

        var dest = RenderTexturePool.Acquire(width, height, depth: depth);

        Graphics.BeginPass(dest, Color.Transparent);
        UpdateCamera(width, height);
        Graphics.SetShader(shader);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetTexture(_currentRT.Handle, slot: 0);
        Graphics.SetTextureFilter(TextureFilter.Linear, slot: 0);
        Graphics.SetTransform(Matrix3x2.Identity);

        _currentRT = dest;
        _active = true;
    }

    public static void EndBlit()
    {
        if (!_active) return;
        if (_currentRT == null) return;
        Graphics.Draw(0, 0, _currentRT.Width, _currentRT.Height);
    }

    public static void Bloom(float threshold = 0.8f, float intensity = 1.2f, int mipLevels = 5)
    {
        if (_sceneRT == null || Application.IsResizing) return;
        if (_currentRT == null || !float.IsFinite(intensity) || intensity <= 0) return;

        _downsampleShader ??= Asset.Load(AssetType.Shader, "pp_downsample") as Shader;
        _upsampleShader ??= Asset.Load(AssetType.Shader, "pp_upsample") as Shader;
        _compositeShader ??= Asset.Load(AssetType.Shader, "pp_composite") as Shader;

        if (_downsampleShader == null || _upsampleShader == null || _compositeShader == null)
        {
            Log.Error("PostProcess.Bloom: missing shaders");
            return;
        }

        mipLevels = Math.Clamp(mipLevels, 1, MaxMipLevels);
        var original = _currentRT;
        int w = _width, h = _height;

        // Downsample chain
        // Pass texel size and threshold via vertex color (per-draw, survives deferred)
        // color.r = threshold (0 = no threshold), color.g = texel_w, color.b = texel_h
        for (int i = 0; i < mipLevels; i++)
        {
            w = Math.Max(w / 2, 1);
            h = Math.Max(h / 2, 1);

            float srcTexelW = 1f / _currentRT.Width;
            float srcTexelH = 1f / _currentRT.Height;
            BeginBlit(_downsampleShader, w, h);
            Graphics.SetColor(new Color(
                i == 0 ? threshold : 0f,
                srcTexelW,
                srcTexelH));
            EndBlit();

            _mips[i] = _currentRT;
        }

        // Upsample chain (from smallest mip back up)
        // color.g/b = source (smaller mip) texel size for tent filter
        for (int i = mipLevels - 2; i >= 0; i--)
        {
            float srcTexelW = 1f / _currentRT.Width;
            float srcTexelH = 1f / _currentRT.Height;
            BeginBlit(_upsampleShader, _mips[i].Width, _mips[i].Height);
            Graphics.SetColor(new Color(0f, srcTexelW, srcTexelH));
            Graphics.SetTexture(_mips[i].Handle, slot: 2);
            Graphics.SetTextureFilter(TextureFilter.Linear, slot: 2);
            EndBlit();
        }

        // Composite onto original
        BeginBlit(_compositeShader);
        // Named uniforms are shared by deferred draws. Vertex color snapshots
        // the intensity per scene, including multiple previews in one frame.
        Graphics.SetColor(new Color(intensity, 0f, 0f, 1f));
        Graphics.SetTexture(original.Handle, slot: 2);
        Graphics.SetTextureFilter(TextureFilter.Linear, slot: 2);
        EndBlit();
    }

    private static void UpdateCamera(int width, int height)
    {
        _camera.SetExtents(new Rect(0, 0, width, height));
        _camera.Position = Vector2.Zero;
        _camera.Update(new Vector2Int(width, height));
        Graphics.SetCamera(_camera);
    }
}
