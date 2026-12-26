//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;

namespace NoZ.Platform.Metal;

// The Metal driver (macOS), laid out like the Direct3D 12 driver file for file: this file is
// the device, the frame and the uploads; Resources the meshes, textures, render textures and
// readback; Shaders the libraries and pipelines; Draw the state, the draws and the passes.
//
// What matches Direct3D 12:
// - Reversed-Z everywhere (near 1, far 0, cleared to 0, nearer passes Greater/GreaterEqual).
// - Metal's clip space, viewport, scissor and texture rows are Direct3D's: nothing is flipped.
// - The scene is drawn multisampled (SetSceneSampleCount, 4x by default) into the driver's own
//   targets and resolved into the window's drawable as each scene pass ends.
// - CopyPassDepth: the depth so far into one single-sampled Depth32Float texture, the nearest
//   (largest) sample when multisampled; render textures with depth resolve the same way.
// - Two named uniforms, globals per draw, texture arrays, instancing, readback.
//
// The binding contract (the .metal sources follow it, see noz.metali): a shader's texture or
// sampler declared NOZ_*(name, N) in its .hlsl is [[texture(N)]] / [[sampler(N)]] in its
// .metal; globals are [[buffer(0)]], the first and second named uniforms [[buffer(2)]] and
// [[buffer(3)]] (the HLSL registers b0, b2, b3); the mesh's vertices are buffer 30 and a
// per-instance stream buffer 29, read through [[stage_in]] with [[attribute(location)]].
//
// Frames: up to FrameCount are with the device at once. Each has its own staging ring (uploads,
// uniforms) and globals buffer, reused once its command buffers have completed. What the
// engine hands over (vertices, pixels) is staged and copied by a blit in an uploads command
// buffer committed ahead of the frame's own, so every upload made for a frame lands before that
// frame draws (the engine's contract, as WebGPU's queue writes had it).
public unsafe partial class MetalGraphicsDriver : IGraphicsDriver
{
    private const int FrameCount = 3;
    private const int GlobalsSlotSize = 768;
    private const int RingSize = 32 * 1024 * 1024;

    private GraphicsDriverConfig _config = null!;
    private IMetalPlatform? _platform;
    private nint _device;
    private nint _queue;
    private nint _layer;
    private bool _vsync;
    private bool _floatFiltering;
    private int _surfaceWidth;
    private int _surfaceHeight;

    // The frame being recorded: its command buffer, its drawable (taken at the first scene
    // pass), the autorelease pool around it.
    private nint _frameCb;
    private nint _drawable;
    private bool _drawableAsked;
    private nint _framePool;
    private int _frame;                 // the slot (ring, globals) this frame writes
    private readonly nint[] _slotFrameCb = new nint[FrameCount];
    private readonly nint[] _slotUploadCb = new nint[FrameCount];

    // Uploads: one blit encoder in a command buffer of its own, committed before the frame's.
    private nint _uploadCb;
    private nint _uploadBlit;

    private struct Ring
    {
        public nint Buffer;
        public byte* Mapped;
        public int Offset;
    }

    private readonly Ring[] _rings = new Ring[FrameCount];
    private readonly nint[] _globalsBuffers = new nint[FrameCount];
    private readonly byte*[] _globalsMapped = new byte*[FrameCount];
    private int _maxGlobals;

    private nint _labelFrame;
    private nint _labelUploads;
    private nint _labelScene;
    private nint _labelTexturePass;
    private nint _labelDepthCopy;

    public string AdapterDescription { get; private set; } = "";
    public ShaderCodeFormat ShaderCodeFormat => ShaderCodeFormat.MetalSource;
    public bool SupportsInstancing => true;

    // Fast math is Metal's own default: about a tenth off a pixel on Apple's
    // GPUs. NOZ_METAL_SAFE_MATH=1 compiles with the arithmetic kept as written.
    public bool FastMath { get; set; } = Environment.GetEnvironmentVariable("NOZ_METAL_SAFE_MATH") != "1";

    public void Init(GraphicsDriverConfig config)
    {
        if (!OperatingSystem.IsMacOS())
            throw new NotSupportedException("The Metal driver draws on macOS only.");

        _config = config;
        _platform = config.Platform as IMetalPlatform;
        _vsync = config.VSync;
        _meshes = new MeshInfo[config.MaxMeshes + 1];
        _freeMeshIds = new int[config.MaxMeshes];
        _maxGlobals = config.MaxGlobalSnapshots;

        _device = Metal.CreateSystemDefaultDevice();
        if (_device == 0)
            throw new NotSupportedException("Metal: there is no Metal device here.");
        _queue = Metal.NewCommandQueue(_device);
        AdapterDescription = Metal.Name(_device);
        _floatFiltering = Metal.Supports32BitFloatFiltering(_device);
        Log.Info($"Metal: {AdapterDescription} (32-bit float filtering: {_floatFiltering}, fast math: {FastMath})");

        _labelFrame = Metal.KeptLabel("frame");
        _labelUploads = Metal.KeptLabel("uploads");
        _labelScene = Metal.KeptLabel("scene");
        _labelTexturePass = Metal.KeptLabel("render texture");
        _labelDepthCopy = Metal.KeptLabel("depth copy");

        _sceneSamplesRequest = Math.Max(1, config.SceneSampleCount);
        _sceneSamples = SupportedSceneSamples(_sceneSamplesRequest);
        Log.Info(_sceneSamples > 1 ? $"Metal: scene {_sceneSamples}x MSAA" : "Metal: scene without MSAA");

        for (var f = 0; f < FrameCount; f++)
        {
            _rings[f].Buffer = Metal.NewBuffer(_device, RingSize, Metal.ResourceStorageModeShared);
            _rings[f].Mapped = Metal.Contents(_rings[f].Buffer);
            var globalsSize = (nuint)(Math.Max(1, _maxGlobals) * GlobalsSlotSize);
            _globalsBuffers[f] = Metal.NewBuffer(_device, globalsSize, Metal.ResourceStorageModeShared);
            _globalsMapped[f] = Metal.Contents(_globalsBuffers[f]);
        }

        CreateSamplers();
        CreateDefaultTextures();
        CreateDepthStates();
        _depthCopyHandle = NewTextureHandle();
        _textures[(int)_depthCopyHandle].Depth = true;
        _textures[(int)_depthCopyHandle].RenderTarget = true;

        var size = config.Platform.WindowSize;
        _surfaceWidth = Math.Max(1, size.X);
        _surfaceHeight = Math.Max(1, size.Y);
        _layer = _platform?.CreateMetalLayer() ?? 0;
        if (_layer != 0)
        {
            // Eight bits a channel with the numbers a shader writes kept as they are, as the
            // Direct3D 12 swap chain (B8G8R8A8_UNORM, not sRGB).
            Metal.SetLayerDevice(_layer, _device);
            Metal.SetLayerPixelFormat(_layer, Metal.PixelFormatBGRA8Unorm);
            Metal.SetLayerFramebufferOnly(_layer, true);
            Metal.SetLayerDrawableSize(_layer, _surfaceWidth, _surfaceHeight);
            Metal.SetLayerDisplaySync(_layer, _vsync);
        }
        CreateTiming();                     // MetalGraphicsDriver.Timing.cs
        FrameProfiler.Present.Known = true;
        FrameProfiler.Present.VSync = _vsync;
        FrameProfiler.Present.BufferCount = 3;  // CAMetalLayer's maximumDrawableCount
        FrameProfiler.Present.FramesInFlight = FrameCount;
        FrameProfiler.Present.Composition = -1;
        if (_layer == 0)
        {
            Log.Info($"Metal: no window layer; frames are drawn into a texture of {_surfaceWidth}x{_surfaceHeight}");
        }
    }

    public void Shutdown()
    {
        if (_device == 0)
            return;

        if (_frameCb != 0)
        {
            EndFrameEncoder();
            Metal.Release(_frameCb);
            _frameCb = 0;
        }
        CommitUploads();
        for (var f = 0; f < FrameCount; f++)
            WaitSlot(f);
        CompleteReadbacks(force: true);

        for (var i = 0; i < _shaders.Length; i++)
            if (_shaders[i] != null) DestroyShader((nuint)i);
        for (var i = 1; i < _meshes.Length; i++)
            if (_meshes[i].Live) DestroyMesh((nuint)i);
        for (var i = 0; i < _textures.Length; i++)
            ReleaseTexture(ref _textures[i]);
        ReleaseSceneTargets();
        Release(ref _sceneFallback);
        Release(ref _drawable);
        ReleaseDepthStates();
        ReleaseSamplers();
        ReleaseDefaultTextures();
        for (var f = 0; f < FrameCount; f++)
        {
            Release(ref _rings[f].Buffer);
            Release(ref _globalsBuffers[f]);
        }
        ReleaseTiming();
        Release(ref _labelFrame);
        Release(ref _labelUploads);
        Release(ref _labelScene);
        Release(ref _labelTexturePass);
        Release(ref _labelDepthCopy);
        if (_layer != 0) _platform?.DestroyMetalLayer();
        _layer = 0;
        Release(ref _queue);
        Release(ref _device);
        if (_zeros != null)
        {
            NativeMemory.Free(_zeros);
            _zeros = null;
        }
    }

    private static void Release(ref nint value)
    {
        if (value != 0) Metal.Release(value);
        value = 0;
    }

    public bool BeginFrame()
    {
        if (_device == 0)
            return false;

        CompleteReadbacks(force: false);

        var size = _config.Platform.WindowSize;
        if (size.X <= 0 || size.Y <= 0)
            return false;
        if (size.X != _surfaceWidth || size.Y != _surfaceHeight)
        {
            _surfaceWidth = size.X;
            _surfaceHeight = size.Y;
            if (_layer != 0)
                Metal.SetLayerDrawableSize(_layer, _surfaceWidth, _surfaceHeight);
            // The scene's targets are made again at the new size as they are next wanted; a
            // frame still with the device keeps what it drew into.
            ReleaseSceneTargets();
            Release(ref _sceneFallback);
        }

        ApplySceneSamples();

        _framePool = Metal.PoolPush();
        _frameCb = Metal.NewCommandBuffer(_queue);
        Metal.SetKeptLabel(_frameCb, _labelFrame);
        _drawableAsked = false;
        _state = default;
        _currentGlobalsIndex = -1;
        _pendingEnd = false;
        BeginFrameTiming();
        _frameSerial++;
        return true;
    }

    // An autorelease pool is the thread's that made it. What the frame goes on with (its command buffer, the
    // encoder, the drawable) is kept and in none.
    public void HandOverFrame() => PopFramePool();

    public void TakeFrame() => _framePool = Metal.PoolPush();

    private void PopFramePool()
    {
        if (_framePool == 0) return;
        Metal.PoolPop(_framePool);
        _framePool = 0;
    }

    public void EndFrame()
    {
        if (_frameCb == 0)
            return;
        EndFrameEncoder();

        // What was handed over reaches the device first, then the frame that draws with it.
        var submitted = System.Diagnostics.Stopwatch.GetTimestamp();
        CommitUploads();
        if (_drawable != 0)
        {
            Metal.PresentDrawable(_frameCb, _drawable);
            _stats.FramesPresented++;
        }
        else
            _stats.FramesOffscreen++;
        Metal.Commit(_frameCb);
        FrameProfiler.AddDriver(DriverStage.Execute, System.Diagnostics.Stopwatch.GetTimestamp() - submitted);
        _slotFrameCb[_frame] = _frameCb;
        _slotProfileFrame[_frame] = FrameProfiler.DriverFrame;
        _slotSubmitTicks[_frame] = submitted;
        _submitted++;
        _frameCb = 0;
        Release(ref _drawable);

        // The next slot's ring and globals are written from here on: its last frame must be done.
        _frame = (_frame + 1) % FrameCount;
        WaitSlot(_frame);
        _rings[_frame].Offset = 0;
        _zeroUniformEnd[_frame] = 0;
        _uniformEpoch++;
        CompleteReadbacks(force: false);

        PopFramePool();
    }

    // Whatever encoder is still open as the frame ends: a pass ended for good, or (not expected)
    // one never ended.
    private void EndFrameEncoder()
    {
        if (_pendingEnd)
            FlushPendingPass(EncoderEnd.Final);
        else if (_encoder != 0)
            EndPassEncoder(EncoderEnd.Suspend);
    }

    // The slot's command buffers finished (waited for), timed (FrameProfiler), checked and let go of.
    private void WaitSlot(int slot)
    {
        var waitStart = FrameProfiler.BeginWait(out var waitCycles);
        if (_slotUploadCb[slot] != 0) Metal.WaitUntilCompleted(_slotUploadCb[slot]);
        if (_slotFrameCb[slot] != 0) Metal.WaitUntilCompleted(_slotFrameCb[slot]);
        FrameProfiler.EndWait(DriverStage.FenceWait, waitStart, waitCycles);
        ReportSlotGpu(slot);
        WaitAndRelease(ref _slotUploadCb[slot]);
        WaitAndRelease(ref _slotFrameCb[slot]);
    }

    private static void WaitAndRelease(ref nint commandBuffer)
    {
        if (commandBuffer == 0)
            return;
        Metal.WaitUntilCompleted(commandBuffer);
        if (Metal.Status(commandBuffer) == Metal.CommandBufferStatusError)
            Log.Error($"Metal: a command buffer failed: {Metal.Error(commandBuffer)}");
        Metal.Release(commandBuffer);
        commandBuffer = 0;
    }

    public void SetVSync(bool vsync)
    {
        if (_vsync == vsync)
            return;
        _vsync = vsync;
        FrameProfiler.Present.VSync = vsync;
        if (_layer != 0)
            Metal.SetLayerDisplaySync(_layer, vsync);
    }

    // ------------------------------------------------------------ uploads

    // Bytes in this frame's staging ring (16-byte aligned), or in a buffer of their own where
    // the ring is full (a texture made at load can be larger than the ring): `buffer` is
    // released by the caller once the copy from it is encoded (the command buffer keeps it).
    private byte* Stage(int size, int alignment, out nint buffer, out int offset, out bool own)
    {
        ref var ring = ref _rings[_frame];
        var start = (ring.Offset + alignment - 1) & ~(alignment - 1);
        if (start + size <= RingSize)
        {
            ring.Offset = start + size;
            buffer = ring.Buffer;
            offset = start;
            own = false;
            return ring.Mapped + start;
        }

        buffer = Metal.NewBuffer(_device, (nuint)Math.Max(size, 16), Metal.ResourceStorageModeShared);
        offset = 0;
        own = true;
        return Metal.Contents(buffer);
    }

    private nint UploadBlit()
    {
        if (_uploadBlit != 0)
            return _uploadBlit;
        if (_uploadCb == 0)
        {
            _uploadCb = Metal.NewCommandBuffer(_queue);
            Metal.SetKeptLabel(_uploadCb, _labelUploads);
        }
        _uploadBlit = Metal.NewBlitCommandEncoder(_uploadCb);
        return _uploadBlit;
    }

    private void CommitUploads()
    {
        if (_uploadCb == 0)
            return;
        if (_uploadBlit != 0)
        {
            Metal.EndEncoding(_uploadBlit);
            Release(ref _uploadBlit);
        }
        Metal.Commit(_uploadCb);
        // Kept with the slot whose ring it reads, and waited for with it.
        if (_slotUploadCb[_frame] != 0)
            WaitAndRelease(ref _slotUploadCb[_frame]);
        _slotUploadCb[_frame] = _uploadCb;
        _uploadCb = 0;
    }

    // Bytes into a buffer of the device's at an offset. Metal copies between buffers in fours.
    private void UploadBuffer(nint destination, int destinationOffset, byte* data, int size)
    {
        if (size <= 0 || destination == 0)
            return;
        var padded = (size + 3) & ~3;
        var staged = Stage(padded, 16, out var buffer, out var offset, out var own);
        Buffer.MemoryCopy(data, staged, padded, size);
        for (var i = size; i < padded; i++) staged[i] = 0;
        Metal.CopyBufferToBuffer(UploadBlit(), buffer, (nuint)offset, destination, (nuint)destinationOffset, (nuint)padded);
        if (own) Metal.Release(buffer);
    }

    // Rows of pixels into a texture (one layer), `srcPitch` bytes from one source row to the next.
    private void UploadTexture(nint texture, int bytesPerPixel, int layer, int x, int y, int width, int height, byte* src, int srcPitch, bool expandRgb)
    {
        if (width <= 0 || height <= 0 || texture == 0)
            return;
        var rowBytes = width * bytesPerPixel;
        var staged = Stage(rowBytes * height, 16, out var buffer, out var offset, out var own);
        for (var row = 0; row < height; row++)
        {
            var dst = staged + row * rowBytes;
            var srcRow = src + row * srcPitch;
            if (expandRgb)
            {
                for (var px = 0; px < width; px++)
                {
                    dst[px * 4 + 0] = srcRow[px * 3 + 0];
                    dst[px * 4 + 1] = srcRow[px * 3 + 1];
                    dst[px * 4 + 2] = srcRow[px * 3 + 2];
                    dst[px * 4 + 3] = 255;
                }
            }
            else
            {
                Buffer.MemoryCopy(srcRow, dst, rowBytes, rowBytes);
            }
        }
        Metal.CopyBufferToTexture(UploadBlit(), buffer, (nuint)offset, rowBytes, height, texture, layer, x, y, width, height);
        if (own) Metal.Release(buffer);
    }

    // ------------------------------------------------------------ viewport, scissor

    public void SetViewport(in RectInt viewport)
    {
        var clamped = viewport;
        clamped.Width = Math.Min(viewport.Width, _state.PassWidth - viewport.X);
        clamped.Height = Math.Min(viewport.Height, _state.PassHeight - viewport.Y);
        if (clamped.Width <= 0 || clamped.Height <= 0)
            return;
        if (_state.Viewport == clamped)
            return;
        _state.Viewport = clamped;
        if (_encoder != 0)
            ApplyViewport();
    }

    private void ApplyViewport()
    {
        var v = _state.Viewport;
        Metal.SetViewport(_encoder, new Metal.Viewport { X = v.X, Y = v.Y, Width = v.Width, Height = v.Height, Near = 0, Far = 1 });
    }

    public void SetScissor(in RectInt scissor)
    {
        var x1 = Math.Max(0, scissor.X);
        var y1 = Math.Max(0, scissor.Y);
        var x2 = Math.Min(scissor.X + scissor.Width, _state.PassWidth);
        var y2 = Math.Min(scissor.Y + scissor.Height, _state.PassHeight);
        _state.ScissorEnabled = true;
        _state.Scissor = new RectInt(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    public void ClearScissor() => _state.ScissorEnabled = false;

    // ------------------------------------------------------------ fences

    // A fence is the number of the frame the work recorded so far is submitted with; waiting for
    // a submitted one waits for every frame still with the device.
    private long _frameSerial;
    private long _submitted;

    public nuint CreateFence() => (nuint)(_submitted + 1);

    public void WaitFence(nuint fence)
    {
        if ((long)fence > _submitted)
            return;
        for (var f = 0; f < FrameCount; f++)
            WaitSlot(f);
    }

    public void DeleteFence(nuint fence) { }
}
