//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ.Platform.Metal;

public unsafe partial class MetalGraphicsDriver
{
    private const int MaxTextures = 1024;
    private const int MaxRenderTextures = 128;
    private const int MaxTextureSlots = 10;

    private struct MeshInfo
    {
        public bool Live;
        public nint Vertex;
        public nint Index;
        public int VertexSize;
        public int IndexSize;
        public int Stride;
        public int MaxVertices;
        public MeshIndexFormat IndexFormat;
        public VertexFormatDescriptor Descriptor;
        public int LayoutHash;
    }

    // A texture handle: the texture, and it seen as 2D and as an array (one of the two is the
    // texture itself), as a shader's binding asks for either.
    private struct TextureInfo
    {
        public bool Live;
        public bool RenderTarget;
        public bool Depth;
        public nint Texture;
        public nint View2D;
        public nint ViewArray;
        public int Width;
        public int Height;
        public int Layers;
        public nuint Format;
        public int BytesPerPixel;
        public int SourceBpp;
        public bool ExpandRgb;
        public int RenderTextureSlot;
    }

    private struct RenderTextureInfo
    {
        public nuint Handle;
        public nint Msaa;               // drawn into when multisampled; resolved into the handle's texture
        public nint Depth;              // drawn against: the depth handle's texture when single-sampled
        public nuint DepthTextureHandle;
        public int Width;
        public int Height;
        public int SampleCount;
        public nuint Format;
        public bool HasDepth;
        public bool DepthOnly;
    }

    private MeshInfo[] _meshes = [];
    private int[] _freeMeshIds = [];
    private int _freeMeshIdCount;
    private int _nextMeshId = 1;

    private readonly TextureInfo[] _textures = new TextureInfo[MaxTextures];
    private int _nextTextureId = 2;
    private readonly RenderTextureInfo[] _renderTextures = new RenderTextureInfo[MaxRenderTextures];
    private readonly int[] _freeRtSlots = new int[MaxRenderTextures];
    private int _freeRtSlotCount;
    private int _nextRenderTextureSlot = 1;

    // What a slot holds when the engine left it empty: white (as Direct3D 12's), and for a depth
    // binding a depth texture of 1 (Metal binds depth textures to depth bindings only).
    private nint _white;
    private nint _whiteArray;
    private nint _depthWhite;

    private nint _samplerPoint;
    private nint _samplerLinear;
    private nint _samplerComparison;

    private byte* _zeros;

    // ------------------------------------------------------------ samplers, defaults

    private void CreateSamplers()
    {
        _samplerPoint = MakeSampler(Metal.NewSamplerDescriptor(Metal.SamplerFilterNearest));
        _samplerLinear = MakeSampler(Metal.NewSamplerDescriptor(Metal.SamplerFilterLinear));
        // Shadow maps: bilinear percentage-closer test (reversed-Z: lit where the receiver's
        // depth is at least the map's), lit outside the map (the border is the far plane, 0).
        _samplerComparison = MakeSampler(Metal.NewSamplerDescriptor(Metal.SamplerFilterLinear, border: true,
            compare: Metal.CompareFunctionGreaterEqual, useCompare: true));
    }

    private nint MakeSampler(nint descriptor)
    {
        var sampler = Metal.NewSamplerState(_device, descriptor);
        Metal.Release(descriptor);
        return sampler;
    }

    private void ReleaseSamplers()
    {
        Release(ref _samplerPoint);
        Release(ref _samplerLinear);
        Release(ref _samplerComparison);
    }

    private void CreateDefaultTextures()
    {
        _white = NewTexture2D(Metal.TextureType2D, Metal.PixelFormatRGBA8Unorm, 1, 1, 1, 1, Metal.TextureUsageShaderRead);
        uint white = 0xFFFFFFFF;
        UploadTexture(_white, 4, 0, 0, 0, 1, 1, (byte*)&white, 4, false);
        _whiteArray = Metal.NewTextureView(_white, Metal.PixelFormatRGBA8Unorm, Metal.TextureType2DArray, 0, 1);

        _depthWhite = NewTexture2D(Metal.TextureType2D, Metal.PixelFormatDepth32Float, 1, 1, 1, 1,
            Metal.TextureUsageShaderRead | Metal.TextureUsageRenderTarget);
        ClearDepthTexture(_depthWhite, 1.0);
    }

    private void ReleaseDefaultTextures()
    {
        Release(ref _whiteArray);
        Release(ref _white);
        Release(ref _depthWhite);
    }

    // A depth texture cleared to a value, by a pass that draws nothing, in the uploads.
    private void ClearDepthTexture(nint texture, double depth)
    {
        if (_uploadBlit != 0)
        {
            Metal.EndEncoding(_uploadBlit);
            Release(ref _uploadBlit);
        }
        if (_uploadCb == 0)
        {
            _uploadCb = Metal.NewCommandBuffer(_queue);
            Metal.SetKeptLabel(_uploadCb, _labelUploads);
        }

        var pass = Metal.NewRenderPassDescriptor();
        var attachment = Metal.DepthAttachment(pass);
        Metal.SetAttachment(attachment, texture, 0, Metal.LoadActionClear, Metal.StoreActionStore);
        Metal.SetClearDepth(attachment, depth);
        var encoder = Metal.NewRenderCommandEncoder(_uploadCb, pass);
        Metal.EndEncoding(encoder);
        Metal.Release(encoder);
        Metal.Release(pass);
    }

    private nint NewTexture2D(nuint type, nuint format, int width, int height, int layers, int samples, nuint usage)
    {
        var descriptor = Metal.NewTextureDescriptor(samples > 1 ? Metal.TextureType2DMultisample : type, format, width, height, layers, samples, usage);
        var texture = Metal.NewTexture(_device, descriptor);
        Metal.Release(descriptor);
        if (texture == 0)
            throw new InvalidOperationException($"Metal: a texture of {width}x{height} (format {format}, {samples}x) could not be made.");
        return texture;
    }

    // ------------------------------------------------------------ meshes

    public nuint CreateMesh<T>(int maxVertices, int maxIndices, BufferUsage usage, string name = "", MeshIndexFormat indexFormat = MeshIndexFormat.UInt16) where T : IVertex
    {
        FrameProfiler.Note(FrameCounter.Mesh, name);
        var descriptor = T.GetFormatDescriptor();
        descriptor.Attributes = descriptor.Attributes.ToArray();
        if (maxVertices < 1 || maxIndices < 0 || descriptor.Stride < 1)
            throw new ArgumentOutOfRangeException(nameof(maxVertices));

        var vertexSize = checked(descriptor.Stride * maxVertices);
        var indexSize = checked((indexFormat == MeshIndexFormat.UInt32 ? 4 : 2) * maxIndices);
        var handle = AllocateMeshHandle();

        ref var mesh = ref _meshes[(int)handle];
        mesh = new MeshInfo
        {
            Live = true,
            Stride = descriptor.Stride,
            MaxVertices = maxVertices,
            IndexFormat = indexFormat,
            Descriptor = descriptor,
            LayoutHash = descriptor.GetHashCode(),
            VertexSize = vertexSize,
            IndexSize = maxIndices > 0 ? indexSize : 0,
        };
        mesh.Vertex = Metal.NewBuffer(_device, (nuint)((vertexSize + 3) & ~3), Metal.ResourceStorageModePrivate);
        if (mesh.IndexSize > 0)
            mesh.Index = Metal.NewBuffer(_device, (nuint)((mesh.IndexSize + 3) & ~3), Metal.ResourceStorageModePrivate);
        if (!string.IsNullOrEmpty(name))
            Metal.SetLabel(mesh.Vertex, name);
        return handle;
    }

    private nuint AllocateMeshHandle()
    {
        if (_freeMeshIdCount > 0)
            return (nuint)_freeMeshIds[--_freeMeshIdCount];

        if (_nextMeshId >= _meshes.Length)
            throw new InvalidOperationException(
                $"Metal mesh budget exhausted ({_config.MaxMeshes}). " +
                $"Increase {nameof(GraphicsConfig)}.{nameof(GraphicsConfig.MaxMeshes)} or release an unused mesh.");

        return (nuint)_nextMeshId++;
    }

    // A command buffer that uses a buffer keeps it, so it can go at once.
    public void DestroyMesh(nuint handle)
    {
        if (handle == nuint.Zero || handle >= (nuint)_meshes.Length)
            throw new ArgumentOutOfRangeException(nameof(handle), $"Invalid mesh handle {handle}.");

        ref var mesh = ref _meshes[(int)handle];
        if (!mesh.Live)
            return;

        Release(ref mesh.Vertex);
        Release(ref mesh.Index);
        mesh = default;
        _freeMeshIds[_freeMeshIdCount++] = (int)handle;

        if (_state.BoundInstanceStream == handle)
        {
            _state.BoundInstanceStream = 0;
            _state.PipelineDirty = true;
            _state.BuffersDirty = true;
        }
        if (_state.BoundMesh == handle)
        {
            _state.BoundMesh = 0;
            _state.PipelineDirty = true;
            _state.BuffersDirty = true;
        }
    }

    public void BindMesh(nuint handle)
    {
        if (_state.BoundMesh == handle)
            return;
        _state.BoundMesh = handle;
        _state.PipelineDirty = true;
        _state.BuffersDirty = true;
    }

    public void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<ushort> indexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        fixed (byte* v = vertexData)
            UploadBuffer(mesh.Vertex, 0, v, Math.Min(vertexData.Length, mesh.VertexSize));
        fixed (ushort* i = indexData)
            UploadBuffer(mesh.Index, 0, (byte*)i, Math.Min(indexData.Length * 2, mesh.IndexSize));
    }

    public void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<uint> indexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        fixed (byte* v = vertexData)
            UploadBuffer(mesh.Vertex, 0, v, Math.Min(vertexData.Length, mesh.VertexSize));
        fixed (uint* i = indexData)
            UploadBuffer(mesh.Index, 0, (byte*)i, Math.Min(indexData.Length * 4, mesh.IndexSize));
    }

    public void UpdateMeshVertices(nuint handle, int byteOffset, ReadOnlySpan<byte> vertexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        if (byteOffset < 0 || vertexData.Length > (long)mesh.VertexSize - byteOffset || (byteOffset & 3) != 0 || (vertexData.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = vertexData)
            UploadBuffer(mesh.Vertex, byteOffset, p, vertexData.Length);
    }

    public void UpdateMeshIndices(nuint handle, int byteOffset, ReadOnlySpan<byte> indexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        if (byteOffset < 0 || indexData.Length > (long)mesh.IndexSize - byteOffset || (byteOffset & 3) != 0 || (indexData.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = indexData)
            UploadBuffer(mesh.Index, byteOffset, p, indexData.Length);
    }

    public void UpdateInstanceData(nuint stream, int byteOffset, ReadOnlySpan<byte> data)
    {
        ref var mesh = ref _meshes[(int)stream];
        if (byteOffset < 0 || data.Length > (long)mesh.MaxVertices * mesh.Stride - byteOffset || (byteOffset & 3) != 0 || (data.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = data)
            UploadBuffer(mesh.Vertex, byteOffset, p, data.Length);
    }

    // ------------------------------------------------------------ uniform buffers
    //
    // A uniform buffer the engine makes itself is only ever named in SetUniform data; these
    // keep their bytes so a draw can copy them into the frame's memory.

    private const int MaxBuffers = 256;
    private readonly byte[]?[] _buffers = new byte[]?[MaxBuffers];
    private int _nextBufferId = 1;

    public nuint CreateUniformBuffer(int sizeInBytes, BufferUsage usage, string name = "")
    {
        var handle = _nextBufferId++;
        _buffers[handle] = new byte[sizeInBytes];
        return (nuint)handle;
    }

    public void DestroyBuffer(nuint handle) => _buffers[(int)handle] = null;

    public void UpdateUniformBuffer(nuint buffer, int offsetBytes, ReadOnlySpan<byte> data)
    {
        var bytes = _buffers[(int)buffer];
        if (bytes != null) data.CopyTo(bytes.AsSpan(offsetBytes));
    }

    public void BindUniformBuffer(nuint buffer, int slot) { }

    // ------------------------------------------------------------ textures

    private static nuint MapFormat(TextureFormat format, out int bytesPerPixel, out bool expandRgb)
    {
        expandRgb = false;
        switch (format)
        {
            case TextureFormat.RGB8: bytesPerPixel = 3; expandRgb = true; return Metal.PixelFormatRGBA8Unorm;
            case TextureFormat.R8: bytesPerPixel = 1; return Metal.PixelFormatR8Unorm;
            case TextureFormat.RG8: bytesPerPixel = 2; return Metal.PixelFormatRG8Unorm;
            case TextureFormat.RGBA32F: bytesPerPixel = 16; return Metal.PixelFormatRGBA32Float;
            case TextureFormat.BGRA8: bytesPerPixel = 4; return Metal.PixelFormatBGRA8Unorm;
            case TextureFormat.RGBA16F: bytesPerPixel = 8; return Metal.PixelFormatRGBA16Float;
            case TextureFormat.RG32F: bytesPerPixel = 8; return Metal.PixelFormatRG32Float;
            case TextureFormat.R32UInt: bytesPerPixel = 4; return Metal.PixelFormatR32Uint;
            default: bytesPerPixel = 4; return Metal.PixelFormatRGBA8Unorm;
        }
    }

    private int AllocTextureHandle()
    {
        for (var i = 2; i < _nextTextureId; i++)
            if (!_textures[i].Live) return i;
        if (_nextTextureId >= MaxTextures)
            throw new InvalidOperationException($"Metal: texture budget exhausted ({MaxTextures}).");
        return _nextTextureId++;
    }

    private nuint NewTextureHandle()
    {
        var handle = AllocTextureHandle();
        _textures[handle] = new TextureInfo { Live = true };
        return (nuint)handle;
    }

    // The texture of a handle, made, with its views.
    private void MakeTexture(ref TextureInfo tex, nuint format, int width, int height, int layers, nuint usage)
    {
        tex.Width = Math.Max(1, width);
        tex.Height = Math.Max(1, height);
        tex.Layers = Math.Max(1, layers);
        tex.Format = format;
        var array = tex.Layers > 1;
        tex.Texture = NewTexture2D(array ? Metal.TextureType2DArray : Metal.TextureType2D, format, tex.Width, tex.Height, tex.Layers, 1, usage);
        if (array)
        {
            tex.ViewArray = tex.Texture;
            tex.View2D = Metal.NewTextureView(tex.Texture, format, Metal.TextureType2D, 0, 1);
        }
        else
        {
            tex.View2D = tex.Texture;
            tex.ViewArray = Metal.NewTextureView(tex.Texture, format, Metal.TextureType2DArray, 0, 1);
        }
    }

    private static void ReleaseTexture(ref TextureInfo tex)
    {
        if (tex.View2D != 0 && tex.View2D != tex.Texture) Metal.Release(tex.View2D);
        if (tex.ViewArray != 0 && tex.ViewArray != tex.Texture) Metal.Release(tex.ViewArray);
        if (tex.Texture != 0) Metal.Release(tex.Texture);
        tex.Texture = tex.View2D = tex.ViewArray = 0;
    }

    // Rows of source data into a layer of a texture, clipped to it.
    private void UpdateTextureRows(ref TextureInfo tex, int layer, int x, int y, int width, int height, byte* src, int srcPitch)
    {
        if (tex.Texture == 0 || layer < 0 || layer >= tex.Layers || x < 0 || y < 0)
            return;
        width = Math.Min(width, tex.Width - x);
        height = Math.Min(height, tex.Height - y);
        if (width <= 0 || height <= 0)
            return;
        UploadTexture(tex.Texture, tex.BytesPerPixel, layer, x, y, width, height, src, srcPitch, tex.ExpandRgb);
    }

    private nuint CreateTextureFrom(int width, int height, int layers, TextureFormat format, string? name)
    {
        var mtl = MapFormat(format, out var bpp, out var expand);
        if (format == TextureFormat.RGBA32F && !_floatFiltering)
            Log.Warning($"Metal: {name ?? "a texture"} is RGBA32F and this GPU can't filter it; read it with Load.");
        var handle = NewTextureHandle();
        ref var tex = ref _textures[(int)handle];
        tex.SourceBpp = bpp;
        tex.ExpandRgb = expand;
        tex.BytesPerPixel = expand ? 4 : bpp;
        MakeTexture(ref tex, mtl, width, height, layers, Metal.TextureUsageShaderRead);
        Metal.SetLabel(tex.Texture, name);
        return handle;
    }

    public nuint CreateTexture(int width, int height, ReadOnlySpan<byte> data, TextureFormat format = TextureFormat.RGBA8, TextureFilter filter = TextureFilter.Linear, string? name = null)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var handle = CreateTextureFrom(width, height, 1, format, name);
        ref var tex = ref _textures[(int)handle];
        var pitch = width * tex.SourceBpp;
        if (data.Length > 0 && pitch > 0)
            fixed (byte* p = data)
                UpdateTextureRows(ref tex, 0, 0, 0, width, Math.Min(height, data.Length / pitch), p, pitch);
        return handle;
    }

    public void UpdateTexture(nuint handle, in Vector2Int size, ReadOnlySpan<byte> data)
    {
        FrameProfiler.Count(FrameCounter.TextureKb, data.Length >> 10);
        ref var tex = ref _textures[(int)handle];
        fixed (byte* p = data)
            UpdateTextureRows(ref tex, 0, 0, 0, size.X, size.Y, p, size.X * tex.SourceBpp);
    }

    public void UpdateTextureRegion(nuint handle, in RectInt region, ReadOnlySpan<byte> data, int srcWidth = -1)
    {
        ref var tex = ref _textures[(int)handle];
        FrameProfiler.Count(FrameCounter.TextureKb, (region.Width * region.Height * tex.SourceBpp) >> 10);
        var rowWidth = srcWidth < 0 ? region.Width : srcWidth;
        var start = srcWidth < 0 ? 0 : (region.Y * rowWidth + region.X) * tex.SourceBpp;
        fixed (byte* p = data)
            UpdateTextureRows(ref tex, 0, region.X, region.Y, region.Width, region.Height, p + start, rowWidth * tex.SourceBpp);
    }

    public void DestroyTexture(nuint handle)
    {
        ref var tex = ref _textures[(int)handle];
        if (!tex.Live)
            return;
        ReleaseTexture(ref tex);
        tex = default;
        for (var i = 0; i < MaxTextureSlots; i++)
            if (_state.BoundTextures[i] == handle)
            {
                _state.BoundTextures[i] = 0;
                _state.BindingsDirty = true;
            }
    }

    public void BindTexture(nuint handle, int slot, TextureFilter filter)
    {
        if (slot < 0 || slot >= MaxTextureSlots)
        {
            Log.Error($"Texture slot {slot} out of range (0-7)!");
            return;
        }

        var filterByte = (byte)filter;
        if (_state.BoundTextures[slot] == handle && _state.TextureFilters[slot] == filterByte)
            return;

        _state.BoundTextures[slot] = handle;
        _state.TextureFilters[slot] = filterByte;
        _state.BindingsDirty = true;
    }

    public nuint CreateTextureArray(int width, int height, int layers) =>
        CreateTextureFrom(width, height, Math.Max(1, layers), TextureFormat.RGBA8, null);

    public nuint CreateTextureArray(int width, int height, byte[][] layerData, TextureFormat format, TextureFilter filter, string? name = null)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var handle = CreateTextureFrom(width, height, Math.Max(1, layerData.Length), format, name);
        ref var tex = ref _textures[(int)handle];
        var pitch = width * tex.SourceBpp;
        for (var i = 0; i < layerData.Length && pitch > 0; i++)
            fixed (byte* p = layerData[i])
                UpdateTextureRows(ref tex, i, 0, 0, width, Math.Min(height, layerData[i].Length / pitch), p, pitch);
        return handle;
    }

    public void UpdateTextureLayer(nuint handle, int layer, ReadOnlySpan<byte> data)
    {
        FrameProfiler.Count(FrameCounter.TextureKb, data.Length >> 10);
        ref var tex = ref _textures[(int)handle];
        fixed (byte* p = data)
            UpdateTextureRows(ref tex, layer, 0, 0, tex.Width, tex.Height, p, tex.Width * tex.SourceBpp);
    }

    // ------------------------------------------------------------ render textures

    public nuint CreateRenderTexture(int width, int height, TextureFormat format = TextureFormat.BGRA8, int sampleCount = 1, string? name = null, bool depth = false)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var depthOnly = format == TextureFormat.Depth32F;
        var mtl = depthOnly ? Metal.PixelFormatDepth32Float : MapFormat(format, out _, out _);
        var bpp = depthOnly ? 4 : 0;
        if (!depthOnly) MapFormat(format, out bpp, out _);
        sampleCount = depthOnly ? 1 : SupportedSamples(Math.Max(1, sampleCount));
        if (depthOnly) depth = false;

        var slot = _freeRtSlotCount > 0 ? _freeRtSlots[--_freeRtSlotCount] : _nextRenderTextureSlot++;
        if (slot >= MaxRenderTextures)
            throw new InvalidOperationException($"Metal: render texture budget exhausted ({MaxRenderTextures}).");

        var handle = NewTextureHandle();
        ref var tex = ref _textures[(int)handle];
        tex.RenderTarget = true;
        tex.Depth = depthOnly;
        tex.RenderTextureSlot = slot;
        tex.BytesPerPixel = bpp;
        tex.SourceBpp = bpp;
        MakeTexture(ref tex, mtl, width, height, 1, Metal.TextureUsageShaderRead | Metal.TextureUsageRenderTarget);
        Metal.SetLabel(tex.Texture, name);

        ref var rt = ref _renderTextures[slot];
        rt = new RenderTextureInfo
        {
            Handle = handle,
            Width = tex.Width,
            Height = tex.Height,
            SampleCount = sampleCount,
            Format = mtl,
            HasDepth = depth,
            DepthOnly = depthOnly,
        };

        if (sampleCount > 1)
            rt.Msaa = NewTexture2D(Metal.TextureType2D, mtl, tex.Width, tex.Height, 1, sampleCount, Metal.TextureUsageRenderTarget);

        // The depth shaders sample: the depth drawn against when single-sampled, its resolved
        // copy (each pixel's nearest sample) when multisampled.
        if (depth)
        {
            rt.DepthTextureHandle = NewTextureHandle();
            ref var depthTex = ref _textures[(int)rt.DepthTextureHandle];
            depthTex.RenderTarget = true;
            depthTex.Depth = true;
            depthTex.BytesPerPixel = 4;
            depthTex.SourceBpp = 4;
            MakeTexture(ref depthTex, Metal.PixelFormatDepth32Float, width, height, 1, Metal.TextureUsageShaderRead | Metal.TextureUsageRenderTarget);
            rt.Depth = sampleCount > 1
                ? NewTexture2D(Metal.TextureType2D, Metal.PixelFormatDepth32Float, tex.Width, tex.Height, 1, sampleCount, Metal.TextureUsageRenderTarget)
                : depthTex.Texture;
        }
        return handle;
    }

    private ref RenderTextureInfo RenderTextureOf(nuint handle) => ref _renderTextures[_textures[(int)handle].RenderTextureSlot];

    public nuint GetRenderTextureDepthTexture(nuint renderTexture)
    {
        if (renderTexture == 0 || renderTexture >= MaxTextures || _textures[(int)renderTexture].RenderTextureSlot == 0)
            return 0;
        return RenderTextureOf(renderTexture).DepthTextureHandle;
    }

    public void DestroyRenderTexture(nuint handle)
    {
        var slot = _textures[(int)handle].RenderTextureSlot;
        ref var rt = ref _renderTextures[slot];

        Release(ref rt.Msaa);
        // The depth texture's handle owns the single-sampled depth; multisampled depth is the
        // render texture's own.
        if (rt.SampleCount > 1)
            Release(ref rt.Depth);
        if (rt.DepthTextureHandle != 0)
            DestroyTexture(rt.DepthTextureHandle);

        DestroyTexture(handle);
        rt = default;
        _freeRtSlots[_freeRtSlotCount++] = slot;
    }

    // ------------------------------------------------------------ readback
    //
    // A copy into a buffer of its own in a command buffer of its own, committed at once (after
    // the frames before it on the queue); read when that command buffer has completed.

    private struct Readback
    {
        public nint CommandBuffer;
        public nint Buffer;
        public int Width, Height, BytesPerPixel;
        public bool Bgra, Half, Pixel;
        public TaskCompletionSource<byte[]>? Pixels;
        public TaskCompletionSource<Color>? Color;
    }

    private readonly List<Readback> _readbacks = new(8);

    private bool CopyToReadback(ref TextureInfo tex, int x, int y, int width, int height, out nint commandBuffer, out nint buffer)
    {
        commandBuffer = buffer = 0;
        if (tex.Texture == 0 || tex.Depth || width <= 0 || height <= 0)
            return false;
        var rowBytes = width * tex.BytesPerPixel;
        buffer = Metal.NewBuffer(_device, (nuint)(rowBytes * height), Metal.ResourceStorageModeShared);
        // What was handed over for the frame drawn last is copied before it is read.
        CommitUploads();
        commandBuffer = Metal.NewCommandBuffer(_queue);
        var blit = Metal.NewBlitCommandEncoder(commandBuffer);
        Metal.CopyTextureToBuffer(blit, tex.Texture, x, y, width, height, buffer, rowBytes);
        Metal.EndEncoding(blit);
        Metal.Release(blit);
        Metal.Commit(commandBuffer);
        return true;
    }

    public Task<byte[]> ReadRenderTexturePixelsAsync(nuint renderTexture)
    {
        ref var tex = ref _textures[(int)renderTexture];
        if (!CopyToReadback(ref tex, 0, 0, tex.Width, tex.Height, out var commandBuffer, out var buffer))
            return Task.FromException<byte[]>(new InvalidOperationException("Metal: nothing to read back"));
        var tcs = new TaskCompletionSource<byte[]>();
        _readbacks.Add(new Readback
        {
            CommandBuffer = commandBuffer,
            Buffer = buffer,
            Width = tex.Width,
            Height = tex.Height,
            BytesPerPixel = tex.BytesPerPixel,
            Bgra = tex.Format == Metal.PixelFormatBGRA8Unorm,
            Pixels = tcs,
        });
        return tcs.Task;
    }

    public Task<Color> ReadPixelAsync(nuint renderTexture, int x, int y)
    {
        ref var tex = ref _textures[(int)renderTexture];
        if (!CopyToReadback(ref tex, x, y, 1, 1, out var commandBuffer, out var buffer))
            return Task.FromException<Color>(new InvalidOperationException("Metal: nothing to read back"));
        var tcs = new TaskCompletionSource<Color>();
        _readbacks.Add(new Readback
        {
            CommandBuffer = commandBuffer,
            Buffer = buffer,
            Width = 1,
            Height = 1,
            BytesPerPixel = tex.BytesPerPixel,
            Bgra = tex.Format == Metal.PixelFormatBGRA8Unorm,
            Half = tex.Format == Metal.PixelFormatRGBA16Float,
            Pixel = true,
            Color = tcs,
        });
        return tcs.Task;
    }

#if NOZ_DIAGNOSTICS
    public void FinishReadbacks() => CompleteReadbacks(force: true);
#endif

    private void CompleteReadbacks(bool force)
    {
        for (var i = _readbacks.Count - 1; i >= 0; i--)
        {
            var r = _readbacks[i];
            var status = Metal.Status(r.CommandBuffer);
            if (status < Metal.CommandBufferStatusCompleted)
            {
                if (!force)
                    continue;
                Metal.WaitUntilCompleted(r.CommandBuffer);
                status = Metal.Status(r.CommandBuffer);
            }
            _readbacks.RemoveAt(i);

            if (status != Metal.CommandBufferStatusCompleted)
            {
                var error = $"Metal: readback failed: {Metal.Error(r.CommandBuffer)}";
                r.Pixels?.TrySetException(new InvalidOperationException(error));
                r.Color?.TrySetException(new InvalidOperationException(error));
            }
            else
            {
                var src = Metal.Contents(r.Buffer);
                if (r.Pixel)
                {
                    Color color;
                    if (r.Half)
                        color = new Color((float)*(Half*)(src + 0), (float)*(Half*)(src + 2), (float)*(Half*)(src + 4), (float)*(Half*)(src + 6));
                    else
                        color = new Color(src[r.Bgra ? 2 : 0] / 255f, src[1] / 255f, src[r.Bgra ? 0 : 2] / 255f, src[3] / 255f);
                    r.Color!.TrySetResult(color);
                }
                else
                {
                    var result = new byte[r.Width * r.BytesPerPixel * r.Height];
                    Marshal.Copy((nint)src, result, 0, result.Length);
                    if (r.Bgra)
                        for (var p = 0; p < result.Length; p += 4)
                            (result[p], result[p + 2]) = (result[p + 2], result[p]);
                    r.Pixels!.TrySetResult(result);
                }
            }
            Metal.Release(r.Buffer);
            Metal.Release(r.CommandBuffer);
        }
    }
}
