//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using System.Runtime.InteropServices;
using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

public unsafe partial class D3D12GraphicsDriver
{
    private const int SrvHeapSize = 8192;
    private const int SamplerHeapSize = 4;
    private const int MaxTextures = 1024;
    private const int MaxTextureSlots = 10;      // Graphics.MaxTextures
    private const int MaxRenderTextures = 128;
    private const int RtvHeapSize = BackBufferCount + MaxRenderTextures;
    // A render texture's depth at its slot; a multisampled one's resolved depth at
    // ResolvedDepthDsv + slot.
    private const int ResolvedDepthDsv = MaxRenderTextures;
    private const int DsvHeapSize = MaxRenderTextures * 2;
    private const ulong UploadRingSize = 32 * 1024 * 1024;
    private const int DepthFormat = FormatD32Float;
    // Reversed-Z, the engine's depth convention: near is 1 and far is 0, so depth clears to 0
    // and the nearer fragment has the greater depth (Greater/GreaterEqual tests, the
    // comparison sampler, the multisampled depth resolve keeping the largest sample). With
    // D32F that spreads precision almost evenly over distance (Graphics3D.ReverseZ).
    private const float DepthClear = 0f;

    // Sampler heap slots: what a sampler binding's root constant names.
    private const uint SamplerLinear = 0;
    private const uint SamplerPoint = 1;
    private const uint SamplerComparison = 2;

    private nint _srvHeap;
    private nint _samplerHeap;
    private nint _rtvHeap;
    private nint _dsvHeap;
    private nuint _srvCpuStart;
    private nuint _samplerCpuStart;
    private nuint _rtvCpuStart;
    private nuint _dsvCpuStart;
    private uint _srvIncrement;
    private uint _samplerIncrement;
    private uint _rtvIncrement;
    private uint _dsvIncrement;
    private readonly int[] _freeSrvs = new int[SrvHeapSize];
    private int _freeSrvCount;

    private struct GpuBuffer
    {
        public nint Resource;
        public ulong Address;
        public ulong Size;
        public int State;
        public uint StateList;
    }

    // Meshes and textures keep a CPU copy ("shadow") of everything uploaded into them, so a
    // lost device can be replaced and every resource made again as it was (DeviceLost.cs).
    private struct MeshInfo
    {
        public bool Live;
        public GpuBuffer Vertex;
        public GpuBuffer Index;
        public byte* VertexShadow;
        public byte* IndexShadow;
        public int Stride;
        public int MaxVertices;
        public int MaxIndices;
        public MeshIndexFormat IndexFormat;
        public VertexFormatDescriptor Descriptor;
        public int LayoutHash;
        public string? Name;
        // BufferUsage.Stream: written in full every frame before it is drawn, so no shadow is
        // kept (it would double every copy, and a replaced device gets the next frame's data).
        public bool Transient;
    }

    private struct TextureInfo
    {
        public bool Live;
        // A render texture's colour or depth: made with its render texture, not on its own.
        public bool RenderTarget;
        public nint Resource;
        public int State;
        public int Srv2D;
        public int SrvArray;
        public int Width;
        public int Height;
        public int Layers;
        public int Format;
        public int SrvFormat;
        public int BytesPerPixel;
        // Bytes per pixel of the data the engine hands over (3 for RGB, expanded to 4).
        public int SourceBpp;
        public bool ExpandRgb;
        public int RenderTextureSlot;
        public byte* Shadow;
        public string? Name;
    }

    private struct RenderTextureInfo
    {
        public nuint Handle;
        public nint Msaa;
        public int MsaaState;
        public nint Depth;
        public int DepthState;
        public nuint DepthTextureHandle;
        public int MsaaDepthSrv;
        public int Width;
        public int Height;
        public int SampleCount;
        public int Format;
        public bool HasDepth;
        // TextureFormat.Depth32F: no colour; the texture is the depth (DSV at the slot), drawn
        // with no pixel stage and sampled through the render texture's own handle.
        public bool DepthOnly;
    }

    private struct UploadRing
    {
        public nint Resource;
        public byte* Mapped;
        public ulong Size;
        public ulong Offset;
    }

    private struct GlobalsBuffer
    {
        public nint Resource;
        public byte* Mapped;
        public ulong Address;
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

    private nint _whiteTexture;
    private int _whiteSrv;

    private readonly UploadRing[] _rings = new UploadRing[FrameCount];
    private readonly GlobalsBuffer[] _globals = new GlobalsBuffer[FrameCount];
    private readonly List<nint>[] _releases = [new(256), new(256)];
    private readonly List<int>[] _srvReleases = [new(256), new(256)];

    // ------------------------------------------------------------ heaps and frame memory

    private void CreateDescriptorHeaps()
    {
        _srvHeap = CreateHeap(HeapTypeCbvSrvUav, SrvHeapSize, true, out _srvCpuStart, out _srvIncrement);
        _samplerHeap = CreateHeap(HeapTypeSampler, SamplerHeapSize, true, out _samplerCpuStart, out _samplerIncrement);
        _rtvHeap = CreateHeap(HeapTypeRtv, RtvHeapSize, false, out _rtvCpuStart, out _rtvIncrement);
        _dsvHeap = CreateHeap(HeapTypeDsv, DsvHeapSize, false, out _dsvCpuStart, out _dsvIncrement);

        _freeSrvCount = 0;
        for (var i = SrvHeapSize - 1; i >= 0; i--)
            _freeSrvs[_freeSrvCount++] = i;
    }

    private nint CreateHeap(int type, int count, bool shaderVisible, out nuint cpuStart, out uint increment)
    {
        var desc = new DescriptorHeapDesc
        {
            Type = type,
            NumDescriptors = (uint)count,
            Flags = shaderVisible ? DescriptorHeapShaderVisible : 0,
        };
        Check(D3D12.CreateDescriptorHeap(_device, &desc, out var heap), "CreateDescriptorHeap");
        cpuStart = CpuHeapStart(heap);
        increment = GetDescriptorHandleIncrementSize(_device, type);
        return heap;
    }

    private nuint SrvHandle(int index) => _srvCpuStart + (nuint)(index * _srvIncrement);
    private nuint RtvHandle(int index) => _rtvCpuStart + (nuint)(index * _rtvIncrement);
    private nuint DsvHandle(int index) => _dsvCpuStart + (nuint)(index * _dsvIncrement);

    private int AllocSrv()
    {
        if (_freeSrvCount == 0)
            throw new InvalidOperationException($"D3D12: shader resource view heap exhausted ({SrvHeapSize}).");
        return _freeSrvs[--_freeSrvCount];
    }

    // A view a draw recorded this frame may still name: it is handed out again once the
    // frame is done.
    private void FreeSrv(int index)
    {
        if (index >= 0)
            _srvReleases[_frame].Add(index);
    }

    private void DeferRelease(nint resource)
    {
        if (resource != 0)
            _releases[_frame].Add(resource);
    }

    private void ReleaseFrame(int frame)
    {
        var releases = _releases[frame];
        for (var i = 0; i < releases.Count; i++)
            Release(releases[i]);
        releases.Clear();

        var srvs = _srvReleases[frame];
        for (var i = 0; i < srvs.Count; i++)
            _freeSrvs[_freeSrvCount++] = srvs[i];
        srvs.Clear();

        _rings[frame].Offset = 0;
        _zeroUniform[frame] = 0;
        _uniformEpoch++;
    }

    private void CreateFrameResources()
    {
        for (var f = 0; f < FrameCount; f++)
        {
            _rings[f].Resource = CreateBuffer(HeapUpload, UploadRingSize, StateGenericRead);
            if (_rings[f].Resource == 0)
                throw new InvalidOperationException("D3D12: device lost while making frame memory");
            _rings[f].Size = UploadRingSize;
            void* mapped;
            var range = new D3DRange();
            Check(Map(_rings[f].Resource, &range, &mapped), "Map upload ring");
            _rings[f].Mapped = (byte*)mapped;

            var globalsSize = (ulong)Math.Max(1, _maxGlobals) * GlobalsSlotSize;
            _globals[f].Resource = CreateBuffer(HeapUpload, globalsSize, StateGenericRead);
            if (_globals[f].Resource == 0)
                throw new InvalidOperationException("D3D12: device lost while making frame memory");
            Check(Map(_globals[f].Resource, &range, &mapped), "Map globals");
            _globals[f].Mapped = (byte*)mapped;
            _globals[f].Address = GpuAddress(_globals[f].Resource);
        }
    }

    private void CreateSamplers()
    {
        var linear = new SamplerDesc
        {
            Filter = FilterMinMagLinearMipPoint,
            AddressU = AddressClamp, AddressV = AddressClamp, AddressW = AddressClamp,
            MaxAnisotropy = 1, ComparisonFunc = ComparisonNever, MaxLOD = 32,
        };
        CreateSampler(_device, &linear, _samplerCpuStart + SamplerLinear * _samplerIncrement);

        var point = linear;
        point.Filter = FilterMinMagMipPoint;
        CreateSampler(_device, &point, _samplerCpuStart + SamplerPoint * _samplerIncrement);

        // Shadow maps: bilinear percentage-closer test (reversed-Z: lit where the receiver's
        // depth is at least the map's), lit outside the map (the border is the far plane, 0).
        var comparison = linear;
        comparison.Filter = FilterComparisonMinMagLinearMipPoint;
        comparison.AddressU = comparison.AddressV = comparison.AddressW = AddressBorder;
        comparison.ComparisonFunc = ComparisonGreaterEqual;
        comparison.Border0 = comparison.Border1 = comparison.Border2 = comparison.Border3 = DepthClear;
        CreateSampler(_device, &comparison, _samplerCpuStart + SamplerComparison * _samplerIncrement);
    }

    // What a texture slot the shader reads holds when the engine left it empty.
    private void CreateWhiteTexture()
    {
        _whiteTexture = CreateTexture2D(1, 1, 1, FormatR8G8B8A8Unorm, ResourceFlagNone, StateCopyDest, null);
        uint white = 0xFFFFFFFF;
        UploadTextureRegion(_whiteTexture, FormatR8G8B8A8Unorm, 4, 0, 0, 0, 1, 1, (byte*)&white, 4);
        var state = StateCopyDest;
        Transition(_whiteTexture, ref state, StateAllShaderResource);
        _whiteSrv = AllocSrv();
        CreateSrv(_whiteTexture, FormatR8G8B8A8Unorm, false, 1, _whiteSrv);
    }

    private nint CreateBuffer(int heapType, ulong size, int state)
    {
        var heap = new HeapProperties { Type = heapType, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc
        {
            Dimension = DimensionBuffer,
            Width = Math.Max(size, 4),
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = FormatUnknown,
            SampleDesc = new SampleDesc { Count = 1 },
            Layout = LayoutRowMajor,
        };
        var hr = CreateCommittedResource(_device, &heap, 0, &desc, state, null, out var resource);
        return CreatedOrLost(hr, resource, "CreateCommittedResource (buffer)");
    }

    // Zero, with the device marked lost, where the device is gone; an exception for anything
    // else that failed.
    private nint CreatedOrLost(int hr, nint resource, string what)
    {
        if (hr >= 0)
            return resource;
        if (IsDeviceLostError(hr) || _deviceLost)
        {
            MarkDeviceLost(what, hr);
            return 0;
        }
        Check(hr, what);
        return 0;
    }

    private nint CreateTexture2D(int width, int height, int layers, int format, int flags, int state, ClearValue* clear, int samples = 1)
    {
        var heap = new HeapProperties { Type = HeapDefault, CreationNodeMask = 1, VisibleNodeMask = 1 };
        var desc = new ResourceDesc
        {
            Dimension = DimensionTexture2D,
            Width = (ulong)Math.Max(1, width),
            Height = (uint)Math.Max(1, height),
            DepthOrArraySize = (ushort)Math.Max(1, layers),
            MipLevels = 1,
            Format = format,
            SampleDesc = new SampleDesc { Count = (uint)samples },
            Layout = LayoutUnknown,
            Flags = flags,
        };
        var hr = CreateCommittedResource(_device, &heap, 0, &desc, state, clear, out var resource);
        return CreatedOrLost(hr, resource, "CreateCommittedResource (texture)");
    }

    private void CreateSrv(nint resource, int format, bool array, int layers, int index)
    {
        var desc = new ShaderResourceViewDesc
        {
            Format = format,
            ViewDimension = array ? SrvTexture2DArray : SrvTexture2D,
            Shader4ComponentMapping = DefaultShader4ComponentMapping,
        };
        if (array)
        {
            desc.U0 = 0;              // MostDetailedMip
            desc.U1 = 1;              // MipLevels
            desc.U2 = 0;              // FirstArraySlice
            desc.U3 = (uint)layers;   // ArraySize
        }
        else
        {
            desc.U0 = 0;
            desc.U1 = 1;
        }
        CreateShaderResourceView(_device, resource, &desc, SrvHandle(index));
    }

    // Bytes in the frame's upload ring, or in a buffer of their own (freed with the frame)
    // where the ring has no room: a texture made at load can be larger than the ring.
    private byte* AllocUpload(ulong size, ulong alignment, out nint resource, out ulong offset)
    {
        ref var ring = ref _rings[_frame];
        var start = (ring.Offset + alignment - 1) & ~(alignment - 1);
        if (start + size <= ring.Size)
        {
            ring.Offset = start + size;
            resource = ring.Resource;
            offset = start;
            return ring.Mapped + start;
        }

        resource = CreateBuffer(HeapUpload, size, StateGenericRead);
        offset = 0;
        if (resource == 0)
            return null;
        void* mapped;
        var range = new D3DRange();
        Check(Map(resource, &range, &mapped), "Map upload buffer");
        DeferRelease(resource);
        return (byte*)mapped;
    }

    private void Transition(nint resource, ref int state, int target)
    {
        if (state == target || resource == 0)
            return;
        var barrier = new ResourceBarrier
        {
            Type = BarrierTransition,
            Resource = resource,
            Subresource = AllSubresources,
            StateBefore = state,
            StateAfter = target,
        };
        Barrier(_list, 1, &barrier);
        state = target;
    }

    // Buffers decay to the common state each time a list has run, so a state recorded in an
    // earlier list is common again.
    private void TransitionBuffer(ref GpuBuffer buffer, int target)
    {
        if (buffer.StateList != _listId)
        {
            buffer.State = StateCommon;
            buffer.StateList = _listId;
        }
        Transition(buffer.Resource, ref buffer.State, target);
    }

    private void UploadBuffer(ref GpuBuffer buffer, ulong dstOffset, byte* data, ulong size, int readState)
    {
        if (size == 0 || buffer.Resource == 0 || _deviceLost)
            return;
        var cpu = AllocUpload(size, 16, out var src, out var srcOffset);
        if (cpu == null)
            return;
        Buffer.MemoryCopy(data, cpu, size, size);
        TransitionBuffer(ref buffer, StateCopyDest);
        CopyBufferRegion(_list, buffer.Resource, dstOffset, src, srcOffset, size);
        TransitionBuffer(ref buffer, readState);
    }

    // Copies rows of a region into the texture. The caller has the texture in the
    // copy-destination state. `srcPitch` is the bytes from one source row to the next.
    private void UploadTextureRegion(nint texture, int format, int bytesPerPixel, int layer, int x, int y, int width, int height, byte* src, int srcPitch, bool expandRgb = false)
    {
        if (width <= 0 || height <= 0 || texture == 0 || _deviceLost)
            return;

        var rowBytes = width * bytesPerPixel;
        var pitch = (rowBytes + TexturePitchAlignment - 1) & ~(TexturePitchAlignment - 1);
        var cpu = AllocUpload((ulong)(pitch * height), TexturePlacementAlignment, out var resource, out var offset);
        if (cpu == null)
            return;

        for (var row = 0; row < height; row++)
        {
            var dst = cpu + row * pitch;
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

        var dstLoc = new TextureCopyLocation { Resource = texture, Type = CopyTypeSubresourceIndex, SubresourceIndex = (uint)layer };
        var srcLoc = new TextureCopyLocation
        {
            Resource = resource,
            Type = CopyTypePlacedFootprint,
            Offset = offset,
            Footprint = new SubresourceFootprint { Format = format, Width = (uint)width, Height = (uint)height, Depth = 1, RowPitch = (uint)pitch },
        };
        CopyTextureRegion(_list, &dstLoc, (uint)x, (uint)y, 0, &srcLoc, null);
    }

    // ------------------------------------------------------------ meshes

    public nuint CreateMesh<T>(int maxVertices, int maxIndices, BufferUsage usage, string name = "", MeshIndexFormat indexFormat = MeshIndexFormat.UInt16) where T : IVertex
    {
        FrameProfiler.Note(FrameCounter.Mesh, name);
        var descriptor = T.GetFormatDescriptor();
        descriptor.Attributes = descriptor.Attributes.ToArray();
        if (maxVertices < 1 || maxIndices < 0 || descriptor.Stride < 1)
            throw new ArgumentOutOfRangeException(nameof(maxVertices));

        var vertexSize = checked((ulong)descriptor.Stride * (ulong)maxVertices);
        var indexSize = checked((ulong)(indexFormat == MeshIndexFormat.UInt32 ? 4 : 2) * (ulong)maxIndices);
        var handle = AllocateMeshHandle();

        ref var mesh = ref _meshes[(int)handle];
        mesh = new MeshInfo
        {
            Live = true,
            Stride = descriptor.Stride,
            MaxVertices = maxVertices,
            MaxIndices = maxIndices,
            IndexFormat = indexFormat,
            Descriptor = descriptor,
            LayoutHash = descriptor.GetHashCode(),
            Name = string.IsNullOrEmpty(name) ? null : name,
            Transient = usage == BufferUsage.Stream,
        };
        mesh.Vertex.Size = vertexSize;
        mesh.Index.Size = maxIndices > 0 ? indexSize : 0;

        if (!_deviceLost)
            CreateMeshBuffers(ref mesh);
        return handle;
    }

    // The mesh's buffers on the device, filled from its shadow: when the mesh is made, and
    // again when the device is replaced.
    private void CreateMeshBuffers(ref MeshInfo mesh)
    {
        mesh.Vertex.Resource = CreateBuffer(HeapDefault, mesh.Vertex.Size, StateCommon);
        if (mesh.Vertex.Resource == 0)
            return;
        mesh.Vertex.Address = GpuAddress(mesh.Vertex.Resource);
        mesh.Vertex.StateList = 0;
        if (mesh.Name != null) SetName(mesh.Vertex.Resource, mesh.Name);

        if (mesh.Index.Size > 0)
        {
            mesh.Index.Resource = CreateBuffer(HeapDefault, mesh.Index.Size, StateCommon);
            if (mesh.Index.Resource == 0)
                return;
            mesh.Index.Address = GpuAddress(mesh.Index.Resource);
            mesh.Index.StateList = 0;
        }

        if (mesh.VertexShadow != null)
            UploadBuffer(ref mesh.Vertex, 0, mesh.VertexShadow, mesh.Vertex.Size, StateVertexAndConstantBuffer);
        if (mesh.IndexShadow != null)
            UploadBuffer(ref mesh.Index, 0, mesh.IndexShadow, mesh.Index.Size, StateIndexBuffer);
    }

    // Into the shadow (not for a transient mesh), then (with a device) into the buffer.
    private void UpdateBuffer(ref GpuBuffer buffer, ref byte* shadow, bool transient, ulong dstOffset, byte* data, ulong size, int readState)
    {
        if (size == 0 || buffer.Size == 0 || dstOffset >= buffer.Size)
            return;
        size = Math.Min(size, buffer.Size - dstOffset);
        if (!transient)
        {
            if (shadow == null)
                shadow = (byte*)NativeMemory.AllocZeroed((nuint)buffer.Size);
            Buffer.MemoryCopy(data, shadow + dstOffset, size, size);
        }
        UploadBuffer(ref buffer, dstOffset, data, size, readState);
    }

    // How many of GraphicsConfig.MaxMeshes are taken.
    public int MeshCount => _nextMeshId - 1 - _freeMeshIdCount;

    private nuint AllocateMeshHandle()
    {
        if (_freeMeshIdCount > 0)
            return (nuint)_freeMeshIds[--_freeMeshIdCount];

        if (_nextMeshId >= _meshes.Length)
            throw new InvalidOperationException(
                $"D3D12 mesh budget exhausted ({_config.MaxMeshes}). " +
                $"Increase {nameof(GraphicsConfig)}.{nameof(GraphicsConfig.MaxMeshes)} or release an unused mesh.");

        return (nuint)_nextMeshId++;
    }

    private static void FreeShadows(ref MeshInfo mesh)
    {
        if (mesh.VertexShadow != null) NativeMemory.Free(mesh.VertexShadow);
        if (mesh.IndexShadow != null) NativeMemory.Free(mesh.IndexShadow);
        mesh.VertexShadow = null;
        mesh.IndexShadow = null;
    }

    private void ReleaseMesh(ref MeshInfo mesh)
    {
        Release(ref mesh.Vertex.Resource);
        Release(ref mesh.Index.Resource);
        FreeShadows(ref mesh);
        mesh = default;
    }

    public void DestroyMesh(nuint handle)
    {
        if (handle == nuint.Zero || handle >= (nuint)_meshes.Length)
            throw new ArgumentOutOfRangeException(nameof(handle), $"Invalid mesh handle {handle}.");

        ref var mesh = ref _meshes[(int)handle];
        if (!mesh.Live)
            return;

        DeferRelease(mesh.Vertex.Resource);
        DeferRelease(mesh.Index.Resource);
        FreeShadows(ref mesh);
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
            UpdateBuffer(ref mesh.Vertex, ref mesh.VertexShadow, mesh.Transient, 0, v, (ulong)vertexData.Length, StateVertexAndConstantBuffer);
        fixed (ushort* i = indexData)
            UpdateBuffer(ref mesh.Index, ref mesh.IndexShadow, mesh.Transient, 0, (byte*)i, (ulong)indexData.Length * 2, StateIndexBuffer);
    }

    public void UpdateMesh(nuint handle, ReadOnlySpan<byte> vertexData, ReadOnlySpan<uint> indexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        fixed (byte* v = vertexData)
            UpdateBuffer(ref mesh.Vertex, ref mesh.VertexShadow, mesh.Transient, 0, v, (ulong)vertexData.Length, StateVertexAndConstantBuffer);
        fixed (uint* i = indexData)
            UpdateBuffer(ref mesh.Index, ref mesh.IndexShadow, mesh.Transient, 0, (byte*)i, (ulong)indexData.Length * 4, StateIndexBuffer);
    }

    public void UpdateMeshVertices(nuint handle, int byteOffset, ReadOnlySpan<byte> vertexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        if (byteOffset < 0 || vertexData.Length > (long)mesh.MaxVertices * mesh.Stride - byteOffset || (byteOffset & 3) != 0 || (vertexData.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = vertexData)
            UpdateBuffer(ref mesh.Vertex, ref mesh.VertexShadow, mesh.Transient, (ulong)byteOffset, p, (ulong)vertexData.Length, StateVertexAndConstantBuffer);
    }

    public void UpdateMeshIndices(nuint handle, int byteOffset, ReadOnlySpan<byte> indexData)
    {
        ref var mesh = ref _meshes[(int)handle];
        if (byteOffset < 0 || (ulong)byteOffset + (ulong)indexData.Length > mesh.Index.Size || (byteOffset & 3) != 0 || (indexData.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = indexData)
            UpdateBuffer(ref mesh.Index, ref mesh.IndexShadow, mesh.Transient, (ulong)byteOffset, p, (ulong)indexData.Length, StateIndexBuffer);
    }

    public void UpdateInstanceData(nuint stream, int byteOffset, ReadOnlySpan<byte> data)
    {
        ref var mesh = ref _meshes[(int)stream];
        if (byteOffset < 0 || data.Length > (long)mesh.MaxVertices * mesh.Stride - byteOffset || (byteOffset & 3) != 0 || (data.Length & 3) != 0)
            throw new ArgumentOutOfRangeException(nameof(byteOffset));
        fixed (byte* p = data)
            UpdateBuffer(ref mesh.Vertex, ref mesh.VertexShadow, mesh.Transient, (ulong)byteOffset, p, (ulong)data.Length, StateVertexAndConstantBuffer);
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

    private static int MapFormat(TextureFormat format, out int bytesPerPixel, out bool expandRgb)
    {
        expandRgb = false;
        switch (format)
        {
            case TextureFormat.RGB8: bytesPerPixel = 3; expandRgb = true; return FormatR8G8B8A8Unorm;
            case TextureFormat.R8: bytesPerPixel = 1; return FormatR8Unorm;
            case TextureFormat.RG8: bytesPerPixel = 2; return FormatR8G8Unorm;
            case TextureFormat.RGBA32F: bytesPerPixel = 16; return FormatR32G32B32A32Float;
            case TextureFormat.BGRA8: bytesPerPixel = 4; return FormatB8G8R8A8Unorm;
            case TextureFormat.RGBA16F: bytesPerPixel = 8; return FormatR16G16B16A16Float;
            case TextureFormat.RG32F: bytesPerPixel = 8; return FormatR32G32Float;
            case TextureFormat.R32UInt: bytesPerPixel = 4; return FormatR32UInt;
            default: bytesPerPixel = 4; return FormatR8G8B8A8Unorm;
        }
    }

    private int AllocTextureHandle()
    {
        for (var i = 2; i < _nextTextureId; i++)
            if (!_textures[i].Live) return i;
        if (_nextTextureId >= MaxTextures)
            throw new InvalidOperationException($"D3D12: texture budget exhausted ({MaxTextures}).");
        return _nextTextureId++;
    }

    // A texture handle and what it is; the resource comes from CreateTextureResource, or with
    // its render texture.
    private nuint NewTexture(int width, int height, int layers, int format, int srvFormat, int sourceBpp, bool expandRgb, string? name)
    {
        var handle = AllocTextureHandle();
        _textures[handle] = new TextureInfo
        {
            Live = true,
            Srv2D = -1,
            SrvArray = -1,
            Width = width,
            Height = height,
            Layers = Math.Max(1, layers),
            Format = format,
            SrvFormat = srvFormat,
            BytesPerPixel = expandRgb ? 4 : sourceBpp,
            SourceBpp = sourceBpp,
            ExpandRgb = expandRgb,
            Name = name,
        };
        return (nuint)handle;
    }

    private void CreateTextureViews(ref TextureInfo tex)
    {
        tex.SrvArray = AllocSrv();
        CreateSrv(tex.Resource, tex.SrvFormat, true, tex.Layers, tex.SrvArray);
        tex.Srv2D = tex.SrvArray;
        if (tex.Layers == 1)
        {
            tex.Srv2D = AllocSrv();
            CreateSrv(tex.Resource, tex.SrvFormat, false, 1, tex.Srv2D);
        }
    }

    // The texture on the device, filled from its shadow: when it is made, and again when the
    // device is replaced.
    private void CreateTextureResource(ref TextureInfo tex)
    {
        var resource = CreateTexture2D(tex.Width, tex.Height, tex.Layers, tex.Format, ResourceFlagNone, StateCopyDest, null);
        if (resource == 0)
            return;
        if (tex.Name != null) SetName(resource, tex.Name);
        tex.Resource = resource;
        tex.State = StateCopyDest;

        if (tex.Shadow != null)
        {
            var pitch = tex.Width * tex.SourceBpp;
            var layerBytes = (long)pitch * tex.Height;
            for (var layer = 0; layer < tex.Layers; layer++)
                UploadTextureRegion(resource, tex.Format, tex.BytesPerPixel, layer, 0, 0, tex.Width, tex.Height, tex.Shadow + layer * layerBytes, pitch, tex.ExpandRgb);
        }
        Transition(resource, ref tex.State, StateAllShaderResource);
        CreateTextureViews(ref tex);
    }

    // Rows of source data into the texture's shadow (made on first use), clipped to the texture.
    private static void WriteShadow(ref TextureInfo tex, int layer, int x, int y, int width, int height, byte* src, int srcPitch)
    {
        if (layer < 0 || layer >= tex.Layers || x < 0 || y < 0)
            return;
        width = Math.Min(width, tex.Width - x);
        height = Math.Min(height, tex.Height - y);
        if (width <= 0 || height <= 0)
            return;

        var pitch = tex.Width * tex.SourceBpp;
        if (tex.Shadow == null)
            tex.Shadow = (byte*)NativeMemory.AllocZeroed((nuint)((long)pitch * tex.Height * tex.Layers));

        var dst = tex.Shadow + (long)layer * pitch * tex.Height + (long)y * pitch + (long)x * tex.SourceBpp;
        var rowBytes = width * tex.SourceBpp;
        for (var row = 0; row < height; row++)
            Buffer.MemoryCopy(src + (long)row * srcPitch, dst + (long)row * pitch, rowBytes, rowBytes);
    }

    // Rows of a region into the shadow and, with a device, into the texture.
    private void UpdateTextureRows(ref TextureInfo tex, int layer, int x, int y, int width, int height, byte* src, int srcPitch)
    {
        WriteShadow(ref tex, layer, x, y, width, height, src, srcPitch);
        if (tex.Resource == 0 || _deviceLost)
            return;
        Transition(tex.Resource, ref tex.State, StateCopyDest);
        UploadTextureRegion(tex.Resource, tex.Format, tex.BytesPerPixel, layer, x, y, width, height, src, srcPitch, tex.ExpandRgb);
        Transition(tex.Resource, ref tex.State, StateAllShaderResource);
    }

    public nuint CreateTexture(int width, int height, ReadOnlySpan<byte> data, TextureFormat format = TextureFormat.RGBA8, TextureFilter filter = TextureFilter.Linear, string? name = null)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var dxgi = MapFormat(format, out var bpp, out var expand);
        var handle = NewTexture(width, height, 1, dxgi, dxgi, bpp, expand, name);
        ref var tex = ref _textures[(int)handle];
        var pitch = width * bpp;
        if (data.Length > 0 && pitch > 0)
        {
            fixed (byte* p = data)
                WriteShadow(ref tex, 0, 0, 0, width, Math.Min(height, data.Length / pitch), p, pitch);
        }
        if (!_deviceLost)
            CreateTextureResource(ref tex);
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
        DeferRelease(tex.Resource);
        FreeSrv(tex.SrvArray);
        if (tex.Srv2D != tex.SrvArray) FreeSrv(tex.Srv2D);
        if (tex.Shadow != null) NativeMemory.Free(tex.Shadow);
        tex = default;
    }

    public void BindTexture(nuint handle, int slot, TextureFilter filter)
    {
        if (slot < 0 || slot >= MaxTextureSlots)
        {
            Log.Error($"Texture slot {slot} out of range (0-{MaxTextureSlots - 1})!");
            return;
        }

        var filterByte = (byte)filter;
        if (_state.BoundTextures[slot] == handle && _state.TextureFilters[slot] == filterByte)
            return;

        _state.BoundTextures[slot] = handle;
        _state.TextureFilters[slot] = filterByte;
        _state.BindingsDirty = true;
    }

    public nuint CreateTextureArray(int width, int height, int layers)
    {
        var handle = NewTexture(width, height, layers, FormatR8G8B8A8Unorm, FormatR8G8B8A8Unorm, 4, false, null);
        if (!_deviceLost)
            CreateTextureResource(ref _textures[(int)handle]);
        return handle;
    }

    public nuint CreateTextureArray(int width, int height, byte[][] layerData, TextureFormat format, TextureFilter filter, string? name = null)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var dxgi = MapFormat(format, out var bpp, out var expand);
        var handle = NewTexture(width, height, layerData.Length, dxgi, dxgi, bpp, expand, name);
        ref var tex = ref _textures[(int)handle];
        var pitch = width * bpp;
        for (var i = 0; i < layerData.Length && pitch > 0; i++)
            fixed (byte* p = layerData[i])
                WriteShadow(ref tex, i, 0, 0, width, Math.Min(height, layerData[i].Length / pitch), p, pitch);
        if (!_deviceLost)
            CreateTextureResource(ref tex);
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
    //
    // No shadows: what is drawn into them is drawn again every frame.

    public nuint CreateRenderTexture(int width, int height, TextureFormat format = TextureFormat.BGRA8, int sampleCount = 1, string? name = null, bool depth = false)
    {
        FrameProfiler.Note(FrameCounter.Texture, name);
        var depthOnly = format == TextureFormat.Depth32F;
        var dxgi = MapFormat(format, out var bpp, out _);
        if (depthOnly)
        {
            dxgi = FormatR32Typeless;
            bpp = 4;
        }
        sampleCount = depthOnly ? 1 : Math.Max(1, sampleCount);
        if (depthOnly) depth = false;

        var slot = _freeRtSlotCount > 0 ? _freeRtSlots[--_freeRtSlotCount] : _nextRenderTextureSlot++;
        if (slot >= MaxRenderTextures)
            throw new InvalidOperationException($"D3D12: render texture budget exhausted ({MaxRenderTextures}).");

        var handle = NewTexture(width, height, 1, dxgi, depthOnly ? FormatR32Float : dxgi, bpp, false, name);
        _textures[(int)handle].RenderTarget = true;
        _textures[(int)handle].RenderTextureSlot = slot;

        ref var rt = ref _renderTextures[slot];
        rt = new RenderTextureInfo
        {
            Handle = handle,
            Width = width,
            Height = height,
            SampleCount = sampleCount,
            Format = dxgi,
            HasDepth = depth,
            DepthOnly = depthOnly,
            MsaaDepthSrv = -1,
        };

        // The depth shaders sample: the depth drawn against when single-sampled, its resolved
        // copy when multisampled.
        if (depth)
        {
            rt.DepthTextureHandle = NewTexture(width, height, 1, FormatR32Typeless, FormatR32Float, 4, false, null);
            _textures[(int)rt.DepthTextureHandle].RenderTarget = true;
        }

        if (!_deviceLost)
            CreateRenderTextureResources(slot);
        return handle;
    }

    private void CreateRenderTextureResources(int slot)
    {
        ref var rt = ref _renderTextures[slot];
        ref var tex = ref _textures[(int)rt.Handle];

        if (rt.DepthOnly)
        {
            var clearDepth = new ClearValue { Format = DepthFormat, R = DepthClear };
            var depthOnly = CreateTexture2D(rt.Width, rt.Height, 1, FormatR32Typeless, ResourceFlagDepthStencil, StateAllShaderResource, &clearDepth);
            if (depthOnly == 0)
                return;
            if (tex.Name != null) SetName(depthOnly, tex.Name);
            tex.Resource = depthOnly;
            tex.State = StateAllShaderResource;
            CreateTextureViews(ref tex);
            var depthView = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = DsvTexture2D };
            CreateDepthStencilView(_device, depthOnly, &depthView, DsvHandle(slot));
            return;
        }

        var color = CreateTexture2D(rt.Width, rt.Height, 1, rt.Format, ResourceFlagRenderTarget, StateAllShaderResource, null);
        if (color == 0)
            return;
        if (tex.Name != null) SetName(color, tex.Name);
        tex.Resource = color;
        tex.State = StateAllShaderResource;
        CreateTextureViews(ref tex);

        if (rt.SampleCount > 1)
        {
            rt.Msaa = CreateTexture2D(rt.Width, rt.Height, 1, rt.Format, ResourceFlagRenderTarget, StateRenderTarget, null, rt.SampleCount);
            if (rt.Msaa == 0)
                return;
            rt.MsaaState = StateRenderTarget;
            CreateRenderTargetView(_device, rt.Msaa, null, RtvHandle(BackBufferCount + slot));
        }
        else
        {
            CreateRenderTargetView(_device, color, null, RtvHandle(BackBufferCount + slot));
        }

        if (!rt.HasDepth)
            return;

        ref var depthTex = ref _textures[(int)rt.DepthTextureHandle];
        var clear = new ClearValue { Format = DepthFormat, R = DepthClear };
        if (rt.SampleCount > 1)
        {
            // Multisampled depth is drawn against, then resolved (nearest sample) into a
            // single-sample depth texture when the pass ends; that one is what shaders sample.
            rt.Depth = CreateTexture2D(rt.Width, rt.Height, 1, FormatR32Typeless, ResourceFlagDepthStencil, StateDepthWrite, &clear, rt.SampleCount);
            if (rt.Depth == 0)
                return;
            var dsv = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = DsvTexture2DMS };
            CreateDepthStencilView(_device, rt.Depth, &dsv, DsvHandle(slot));
            rt.DepthState = StateDepthWrite;

            rt.MsaaDepthSrv = AllocSrv();
            var srv = new ShaderResourceViewDesc
            {
                Format = FormatR32Float,
                ViewDimension = SrvTexture2DMS,
                Shader4ComponentMapping = DefaultShader4ComponentMapping,
            };
            CreateShaderResourceView(_device, rt.Depth, &srv, SrvHandle(rt.MsaaDepthSrv));

            var resolved = CreateTexture2D(rt.Width, rt.Height, 1, FormatR32Typeless, ResourceFlagDepthStencil, StateAllShaderResource, &clear);
            if (resolved == 0)
                return;
            var resolvedDsv = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = DsvTexture2D };
            CreateDepthStencilView(_device, resolved, &resolvedDsv, DsvHandle(ResolvedDepthDsv + slot));
            depthTex.Resource = resolved;
            depthTex.State = StateAllShaderResource;
            CreateTextureViews(ref depthTex);
        }
        else
        {
            rt.Depth = CreateTexture2D(rt.Width, rt.Height, 1, FormatR32Typeless, ResourceFlagDepthStencil, StateDepthWrite, &clear);
            if (rt.Depth == 0)
                return;
            var dsv = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = DsvTexture2D };
            CreateDepthStencilView(_device, rt.Depth, &dsv, DsvHandle(slot));
            rt.DepthState = StateDepthWrite;
            depthTex.Resource = rt.Depth;
            depthTex.State = StateDepthWrite;
            CreateTextureViews(ref depthTex);
        }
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

        DeferRelease(rt.Msaa);
        // The depth texture's handle owns its resource: the depth drawn against when
        // single-sampled, the resolved depth when multisampled.
        if (rt.DepthTextureHandle != 0)
            DestroyTexture(rt.DepthTextureHandle);
        if (rt.DepthTextureHandle == 0 || rt.SampleCount > 1)
            DeferRelease(rt.Depth);
        FreeSrv(rt.MsaaDepthSrv);

        DestroyTexture(handle);
        rt = default;
        _freeRtSlots[_freeRtSlotCount++] = slot;
    }

    // ------------------------------------------------------------ readback

    private struct Readback
    {
        public ulong Fence;
        public nint Buffer;
        public int Width, Height, Pitch, BytesPerPixel;
        public bool Bgra, Half, Pixel;
        public TaskCompletionSource<byte[]>? Pixels;
        public TaskCompletionSource<Color>? Color;
    }

    private readonly List<Readback> _readbacks = new(8);

    private nint CopyToReadback(ref TextureInfo tex, int x, int y, int width, int height, out int pitch)
    {
        pitch = (width * tex.BytesPerPixel + TexturePitchAlignment - 1) & ~(TexturePitchAlignment - 1);
        if (tex.Resource == 0 || _deviceLost)
            return 0;
        var buffer = CreateBuffer(HeapReadback, (ulong)(pitch * height), StateCopyDest);
        if (buffer == 0)
            return 0;

        var previous = tex.State;
        Transition(tex.Resource, ref tex.State, StateCopySource);
        var dst = new TextureCopyLocation
        {
            Resource = buffer,
            Type = CopyTypePlacedFootprint,
            Footprint = new SubresourceFootprint { Format = tex.Format, Width = (uint)width, Height = (uint)height, Depth = 1, RowPitch = (uint)pitch },
        };
        var src = new TextureCopyLocation { Resource = tex.Resource, Type = CopyTypeSubresourceIndex };
        var box = new Box { Left = (uint)x, Top = (uint)y, Front = 0, Right = (uint)(x + width), Bottom = (uint)(y + height), Back = 1 };
        CopyTextureRegion(_list, &dst, 0, 0, 0, &src, &box);
        Transition(tex.Resource, ref tex.State, previous);
        return buffer;
    }

    public Task<byte[]> ReadRenderTexturePixelsAsync(nuint renderTexture)
    {
        ref var tex = ref _textures[(int)renderTexture];
        var buffer = CopyToReadback(ref tex, 0, 0, tex.Width, tex.Height, out var pitch);
        if (buffer == 0)
            return Task.FromException<byte[]>(new InvalidOperationException("D3D12: device lost, nothing to read back"));
        var tcs = new TaskCompletionSource<byte[]>();
        _readbacks.Add(new Readback
        {
            Fence = _fenceValue + 1,
            Buffer = buffer,
            Width = tex.Width,
            Height = tex.Height,
            Pitch = pitch,
            BytesPerPixel = tex.BytesPerPixel,
            Bgra = tex.Format == FormatB8G8R8A8Unorm,
            Pixels = tcs,
        });
        return tcs.Task;
    }

    public Task<Color> ReadPixelAsync(nuint renderTexture, int x, int y)
    {
        ref var tex = ref _textures[(int)renderTexture];
        var buffer = CopyToReadback(ref tex, x, y, 1, 1, out var pitch);
        if (buffer == 0)
            return Task.FromException<Color>(new InvalidOperationException("D3D12: device lost, nothing to read back"));
        var tcs = new TaskCompletionSource<Color>();
        _readbacks.Add(new Readback
        {
            Fence = _fenceValue + 1,
            Buffer = buffer,
            Width = 1,
            Height = 1,
            Pitch = pitch,
            BytesPerPixel = tex.BytesPerPixel,
            Bgra = tex.Format == FormatB8G8R8A8Unorm,
            Half = tex.Format == FormatR16G16B16A16Float,
            Pixel = true,
            Color = tcs,
        });
        return tcs.Task;
    }

    // Readbacks the lost device will never finish.
    private void FailReadbacks()
    {
        for (var i = 0; i < _readbacks.Count; i++)
        {
            var r = _readbacks[i];
            r.Pixels?.TrySetException(new InvalidOperationException("D3D12: device lost before the readback finished"));
            r.Color?.TrySetException(new InvalidOperationException("D3D12: device lost before the readback finished"));
            Release(r.Buffer);
        }
        _readbacks.Clear();
    }

#if NOZ_DIAGNOSTICS
    // The copies wait in the open list for the next frame: it is submitted now, waited for and
    // begun again, so every readback asked for so far is answered before this returns.
    public void FinishReadbacks()
    {
        if (_readbacks.Count == 0 || _device == 0 || _deviceLost)
            return;
        Close(_list);
        var list = _list;
        ExecuteCommandLists(_queue, 1, &list);
        WaitForGpu();
        if (_deviceLost)
            return;     // TryRecover fails them
        CompleteReadbacks(force: true);
        ResetAllocator(_allocators[_frame]);
        Reset(_list, _allocators[_frame]);
        _listId++;
        PrepareList();
    }
#endif

    private static void SwapRedAndBlue(Span<uint> pixels)
    {
        var i = 0;
        for (; i <= pixels.Length - Vector<uint>.Count; i += Vector<uint>.Count)
        {
            var v = new Vector<uint>(pixels[i..]);
            ((v & new Vector<uint>(0xFF00FF00)) | ((v >> 16) & new Vector<uint>(0xFF)) | ((v & new Vector<uint>(0xFF)) << 16)).CopyTo(pixels[i..]);
        }
        for (; i < pixels.Length; i++)
            pixels[i] = (pixels[i] & 0xFF00FF00) | ((pixels[i] >> 16) & 0xFF) | ((pixels[i] & 0xFF) << 16);
    }

    private void CompleteReadbacks(bool force)
    {
        if (_readbacks.Count == 0)
            return;

        var completed = FenceCompleted(_fence);
        for (var i = _readbacks.Count - 1; i >= 0; i--)
        {
            var r = _readbacks[i];
            if (!force && completed < r.Fence)
                continue;
            _readbacks.RemoveAt(i);

            void* mapped;
            var range = new D3DRange { Begin = 0, End = (nuint)(r.Pitch * r.Height) };
            if (Map(r.Buffer, &range, &mapped) < 0)
            {
                r.Pixels?.SetException(new InvalidOperationException("D3D12: readback map failed"));
                r.Color?.SetException(new InvalidOperationException("D3D12: readback map failed"));
                Release(r.Buffer);
                continue;
            }

            var src = (byte*)mapped;
            if (r.Pixel)
            {
                Color color;
                if (r.Half)
                    color = new Color((float)*(Half*)(src + 0), (float)*(Half*)(src + 2), (float)*(Half*)(src + 4), (float)*(Half*)(src + 6));
                else
                    color = new Color(src[r.Bgra ? 2 : 0] / 255f, src[1] / 255f, src[r.Bgra ? 0 : 2] / 255f, src[3] / 255f);
                r.Color!.SetResult(color);
            }
            else
            {
                var rowBytes = r.Width * r.BytesPerPixel;
                var result = GC.AllocateUninitializedArray<byte>(rowBytes * r.Height);
                for (var y = 0; y < r.Height; y++)
                    Marshal.Copy((nint)(src + y * r.Pitch), result, y * rowBytes, rowBytes);
                if (r.Bgra)
                    SwapRedAndBlue(MemoryMarshal.Cast<byte, uint>(result.AsSpan()));
                r.Pixels!.SetResult(result);
            }

            var written = new D3DRange();
            Unmap(r.Buffer, &written);
            Release(r.Buffer);
        }
    }
}
