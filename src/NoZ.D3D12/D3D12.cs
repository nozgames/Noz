//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace NoZ.Platform.D3D12;

// Everything the driver calls of Direct3D 12 and DXGI, written by hand: DllImport for the
// few exported functions, every COM method a function that calls through the object's
// method table by its slot, and the structs and numbers the methods take. Slots are those
// of the C method tables in the Windows SDK headers (d3d12.h, d3d12sdklayers.h, dxgi1_4.h,
// dxgi1_5.h, dxgi1_6.h). Methods returning a struct take a hidden pointer to it on Win32
// (the header's `RetVal` form), and are bound that way. An object is the pointer it is (nint).
internal static unsafe class D3D12
{
    // ------------------------------------------------------------ numbers

    public const int DXGI_ERROR_DEVICE_REMOVED = unchecked((int)0x887A0005);
    public const int DXGI_ERROR_DEVICE_RESET = unchecked((int)0x887A0007);
    public const int DXGI_ERROR_DEVICE_HUNG = unchecked((int)0x887A0006);
    public const int DXGI_ERROR_DRIVER_INTERNAL_ERROR = unchecked((int)0x887A0020);
    public const int DXGI_STATUS_OCCLUDED = 0x087A0001;
    public const uint WaitTimeout = 0x102;

    public const int FeatureLevel11_0 = 0xb000;

    // DXGI_FORMAT
    public const int FormatUnknown = 0;
    public const int FormatR32G32B32A32Float = 2, FormatR32G32B32A32SInt = 4;
    public const int FormatR32G32B32Float = 6, FormatR32G32B32SInt = 8;
    public const int FormatR16G16B16A16Float = 10;
    public const int FormatR32G32Float = 16, FormatR32G32SInt = 18;
    public const int FormatR8G8B8A8Unorm = 28, FormatR8G8B8A8UInt = 30;
    public const int FormatR32Typeless = 39, FormatD32Float = 40, FormatR32Float = 41, FormatR32UInt = 42, FormatR32SInt = 43;
    public const int FormatR8G8Unorm = 49;
    public const int FormatR16UInt = 57;
    public const int FormatR8Unorm = 61;
    public const int FormatB8G8R8A8Unorm = 87;

    // D3D12_COMMAND_LIST_TYPE / D3D12_DESCRIPTOR_HEAP_TYPE
    public const int CommandListDirect = 0;
    public const int HeapTypeCbvSrvUav = 0, HeapTypeSampler = 1, HeapTypeRtv = 2, HeapTypeDsv = 3;
    public const int DescriptorHeapShaderVisible = 1;

    // D3D12_HEAP_TYPE
    public const int HeapDefault = 1, HeapUpload = 2, HeapReadback = 3;

    // D3D12_RESOURCE_DIMENSION / layout / flags
    public const int DimensionBuffer = 1, DimensionTexture2D = 3;
    public const int LayoutUnknown = 0, LayoutRowMajor = 1;
    public const int ResourceFlagNone = 0, ResourceFlagRenderTarget = 0x1, ResourceFlagDepthStencil = 0x2, ResourceFlagDenyShaderResource = 0x8;

    // D3D12_RESOURCE_STATES
    public const int StateCommon = 0;
    public const int StateVertexAndConstantBuffer = 0x1;
    public const int StateIndexBuffer = 0x2;
    public const int StateRenderTarget = 0x4;
    public const int StateDepthWrite = 0x10;
    public const int StateNonPixelShaderResource = 0x40;
    public const int StatePixelShaderResource = 0x80;
    public const int StateAllShaderResource = 0xC0;
    public const int StateCopyDest = 0x400;
    public const int StateCopySource = 0x800;
    public const int StateResolveDest = 0x1000;
    public const int StateResolveSource = 0x2000;
    public const int StateGenericRead = 0xAC3;
    public const int StatePresent = 0;

    public const uint AllSubresources = 0xffffffff;

    // D3D12_SRV_DIMENSION / D3D12_DSV_DIMENSION
    public const int SrvTexture2D = 4, SrvTexture2DArray = 5, SrvTexture2DMS = 6;
    public const int DsvTexture2D = 3, DsvTexture2DMS = 5;
    public const uint DefaultShader4ComponentMapping = 0x1688;

    // D3D12_FILTER / address / comparison
    public const int FilterMinMagMipPoint = 0, FilterMinMagLinearMipPoint = 0x14, FilterComparisonMinMagLinearMipPoint = 0x94;
    public const int AddressWrap = 1, AddressClamp = 3, AddressBorder = 4;
    public const int ComparisonNever = 1, ComparisonLess = 2, ComparisonLessEqual = 4, ComparisonGreater = 5, ComparisonGreaterEqual = 7, ComparisonAlways = 8;

    // D3D12_BLEND / D3D12_BLEND_OP / D3D12_LOGIC_OP
    public const int BlendZero = 1, BlendOne = 2, BlendSrcAlpha = 5, BlendInvSrcAlpha = 6, BlendDestAlpha = 7, BlendDestColor = 9;
    public const int BlendOpAdd = 1, BlendOpMax = 5;
    public const int LogicOpNoop = 4;

    public const int FillSolid = 3, CullNone = 1;
    public const int DepthWriteZero = 0, DepthWriteAll = 1;
    public const int StencilOpKeep = 1;
    public const int TopologyTypeTriangle = 3, TopologyTriangleList = 4;
    public const int InputPerVertex = 0, InputPerInstance = 1;
    public const uint ClearFlagDepth = 1;

    // D3D12_ROOT_PARAMETER_TYPE / flags / version
    public const int RootParamConstants = 1, RootParamCbv = 2;
    public const int RootDescriptorDataVolatile = 0x2;
    public const int RootSigAllowInputLayout = 0x1;
    public const int RootSigCbvSrvUavHeapDirectlyIndexed = 0x400;
    public const int RootSigSamplerHeapDirectlyIndexed = 0x800;
    public const int RootSignatureVersion1_1 = 2;

    public const int FeatureShaderModel = 7;
    public const int FeatureMultisampleQualityLevels = 4;
    public const int ShaderModel6_6 = 0x66;

    public const int BarrierTransition = 0;
    public const int CopyTypeSubresourceIndex = 0, CopyTypePlacedFootprint = 1;
    public const int TexturePitchAlignment = 256;
    public const int TexturePlacementAlignment = 512;
    public const int ConstantBufferAlignment = 256;

    // DXGI
    public const int GpuPreferenceHighPerformance = 2;
    public const uint DxgiUsageRenderTargetOutput = 0x20;
    public const int SwapEffectFlipDiscard = 4;
    public const int ScalingStretch = 0;
    public const int AlphaModeIgnore = 3;
    public const uint SwapChainFlagAllowTearing = 2048;
    public const uint PresentAllowTearing = 0x200;
    public const uint MwaNoAltEnter = 2;
    public const int FeaturePresentAllowTearing = 0;
    public const uint CreateFactoryDebug = 0x1;

    // D3D12_MESSAGE_SEVERITY
    public const int SeverityCorruption = 0, SeverityError = 1, SeverityWarning = 2, SeverityInfo = 3, SeverityMessage = 4;

    public static readonly Guid IID_Device = new("189819f1-1db6-4b57-be54-1821339b85f7");
    public static readonly Guid IID_Device5 = new("8b4f173b-2fea-4b80-8f58-4307191ab95d");
    public static readonly Guid IID_CommandQueue = new("0ec870a6-5d7e-4c22-8cfc-5baae07616ed");
    public static readonly Guid IID_CommandAllocator = new("6102dee4-af59-4b09-b999-b44d73f09b24");
    public static readonly Guid IID_GraphicsCommandList = new("5b160d0f-ac1b-4185-8ba8-b3ae42a5a455");
    public static readonly Guid IID_Fence = new("0a753dcf-c4d8-4b91-adf6-be5a60d95a76");
    public static readonly Guid IID_Resource = new("696442be-a72e-4059-bc79-5b5c98040fad");
    public static readonly Guid IID_DescriptorHeap = new("8efb471d-616c-4f49-90f7-127bb763fa51");
    public static readonly Guid IID_RootSignature = new("c54a6b66-72df-4ee8-8be5-a946a1429214");
    public static readonly Guid IID_PipelineState = new("765a30f3-f624-4c6f-a828-ace948622445");
    public static readonly Guid IID_Debug = new("344488b7-6846-474b-b989-f027448245e0");
    public static readonly Guid IID_InfoQueue = new("0742a90b-c387-483f-b946-30a7e4e61458");
    public static readonly Guid IID_DxgiFactory4 = new("1bc6ea02-ef36-464f-bf0c-21ca39e5168a");
    public static readonly Guid IID_DxgiFactory5 = new("7632e1f5-ee65-4dca-87fd-84cd75f8838d");
    public static readonly Guid IID_DxgiFactory6 = new("c1b6694f-ff09-44a9-b03c-77900a0a1d17");
    public static readonly Guid IID_DxgiAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");
    public static readonly Guid IID_DxgiSwapChain3 = new("94d99bdb-f1f8-4ab0-b236-7da0170edab1");
    public static readonly Guid IID_DxgiSwapChainMedia = new("dd95b90b-f05f-4f6a-bd65-25bfb264bd84");
    public static readonly Guid IID_QueryHeap = new("0d9658ae-ed45-469e-a61d-970ec583cab4");

    // D3D12_QUERY_HEAP_TYPE / D3D12_QUERY_TYPE
    public const int QueryHeapTypeTimestamp = 1;
    public const int QueryTypeTimestamp = 2;

    public struct QueryHeapDesc
    {
        public int Type;
        public uint Count;
        public uint NodeMask;
    }

    // DXGI_FRAME_STATISTICS / DXGI_FRAME_STATISTICS_MEDIA (LARGE_INTEGERs on 8 bytes).
    public struct FrameStatistics
    {
        public uint PresentCount;
        public uint PresentRefreshCount;
        public uint SyncRefreshCount;
        public long SyncQPCTime;
        public long SyncGPUTime;
    }

    public struct FrameStatisticsMedia
    {
        public uint PresentCount;
        public uint PresentRefreshCount;
        public uint SyncRefreshCount;
        public long SyncQPCTime;
        public long SyncGPUTime;
        public int CompositionMode;         // DXGI_FRAME_PRESENTATION_MODE: 0 composed, 1 overlay, 2 none, 3 composition failure
        public uint ApprovedPresentDuration;
    }

    // ------------------------------------------------------------ structs

    [StructLayout(LayoutKind.Sequential)]
    public struct CommandQueueDesc
    {
        public int Type, Priority, Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DescriptorHeapDesc
    {
        public int Type;
        public uint NumDescriptors;
        public int Flags;
        public uint NodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HeapProperties
    {
        public int Type, CPUPageProperty, MemoryPoolPreference;
        public uint CreationNodeMask, VisibleNodeMask;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SampleDesc
    {
        public uint Count, Quality;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResourceDesc
    {
        public int Dimension;
        public ulong Alignment;
        public ulong Width;
        public uint Height;
        public ushort DepthOrArraySize;
        public ushort MipLevels;
        public int Format;
        public SampleDesc SampleDesc;
        public int Layout;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FeatureDataMultisampleQualityLevels
    {
        public int Format;
        public uint SampleCount;
        public int Flags;
        public uint NumQualityLevels;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ClearValue
    {
        public int Format;
        public float R, G, B, A;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResourceBarrier
    {
        public int Type;
        public int Flags;
        public nint Resource;
        public uint Subresource;
        public int StateBefore;
        public int StateAfter;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3DRange
    {
        public nuint Begin, End;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VertexBufferView
    {
        public ulong BufferLocation;
        public uint SizeInBytes, StrideInBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct IndexBufferView
    {
        public ulong BufferLocation;
        public uint SizeInBytes;
        public int Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Viewport
    {
        public float TopLeftX, TopLeftY, Width, Height, MinDepth, MaxDepth;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct D3DRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Box
    {
        public uint Left, Top, Front, Right, Bottom, Back;
    }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    public struct ShaderResourceViewDesc
    {
        [FieldOffset(0)] public int Format;
        [FieldOffset(4)] public int ViewDimension;
        [FieldOffset(8)] public uint Shader4ComponentMapping;
        // Texture2D: MostDetailedMip, MipLevels, PlaneSlice, ResourceMinLODClamp
        // Texture2DArray: MostDetailedMip, MipLevels, FirstArraySlice, ArraySize, PlaneSlice, ResourceMinLODClamp
        [FieldOffset(16)] public uint U0;
        [FieldOffset(20)] public uint U1;
        [FieldOffset(24)] public uint U2;
        [FieldOffset(28)] public uint U3;
        [FieldOffset(32)] public uint U4;
        [FieldOffset(36)] public uint U5;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct DepthStencilViewDesc
    {
        [FieldOffset(0)] public int Format;
        [FieldOffset(4)] public int ViewDimension;
        [FieldOffset(8)] public int Flags;
        [FieldOffset(12)] public uint MipSlice;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SamplerDesc
    {
        public int Filter, AddressU, AddressV, AddressW;
        public float MipLODBias;
        public uint MaxAnisotropy;
        public int ComparisonFunc;
        public float Border0, Border1, Border2, Border3;
        public float MinLOD, MaxLOD;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SubresourceFootprint
    {
        public int Format;
        public uint Width, Height, Depth, RowPitch;
    }

    [StructLayout(LayoutKind.Explicit, Size = 48)]
    public struct TextureCopyLocation
    {
        [FieldOffset(0)] public nint Resource;
        [FieldOffset(8)] public int Type;
        [FieldOffset(16)] public ulong Offset;          // PlacedFootprint.Offset
        [FieldOffset(16)] public uint SubresourceIndex;
        [FieldOffset(24)] public SubresourceFootprint Footprint;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ShaderBytecode
    {
        public void* Pointer;
        public nuint Length;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct StreamOutputDesc
    {
        public void* Declarations;
        public uint NumEntries;
        public uint* BufferStrides;
        public uint NumStrides;
        public uint RasterizedStream;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderTargetBlendDesc
    {
        public int BlendEnable, LogicOpEnable;
        public int SrcBlend, DestBlend, BlendOp;
        public int SrcBlendAlpha, DestBlendAlpha, BlendOpAlpha;
        public int LogicOp;
        public byte RenderTargetWriteMask;
    }

    [InlineArray(8)]
    public struct RenderTargetBlendDescs
    {
        private RenderTargetBlendDesc _element;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BlendDesc
    {
        public int AlphaToCoverageEnable, IndependentBlendEnable;
        public RenderTargetBlendDescs RenderTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RasterizerDesc
    {
        public int FillMode, CullMode, FrontCounterClockwise, DepthBias;
        public float DepthBiasClamp, SlopeScaledDepthBias;
        public int DepthClipEnable, MultisampleEnable, AntialiasedLineEnable;
        public uint ForcedSampleCount;
        public int ConservativeRaster;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DepthStencilOpDesc
    {
        public int StencilFailOp, StencilDepthFailOp, StencilPassOp, StencilFunc;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DepthStencilDesc
    {
        public int DepthEnable, DepthWriteMask, DepthFunc, StencilEnable;
        public byte StencilReadMask, StencilWriteMask;
        public DepthStencilOpDesc FrontFace, BackFace;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InputElementDesc
    {
        public byte* SemanticName;
        public uint SemanticIndex;
        public int Format;
        public uint InputSlot;
        public uint AlignedByteOffset;
        public int InputSlotClass;
        public uint InstanceDataStepRate;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InputLayoutDesc
    {
        public InputElementDesc* Elements;
        public uint NumElements;
    }

    [InlineArray(8)]
    public struct RtvFormats
    {
        private int _element;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct GraphicsPipelineStateDesc
    {
        public nint RootSignature;
        public ShaderBytecode VS, PS, DS, HS, GS;
        public StreamOutputDesc StreamOutput;
        public BlendDesc BlendState;
        public uint SampleMask;
        public RasterizerDesc RasterizerState;
        public DepthStencilDesc DepthStencilState;
        public InputLayoutDesc InputLayout;
        public int IBStripCutValue;
        public int PrimitiveTopologyType;
        public uint NumRenderTargets;
        public RtvFormats RTVFormats;
        public int DSVFormat;
        public SampleDesc SampleDesc;
        public uint NodeMask;
        public void* CachedBlob;
        public nuint CachedBlobSize;
        public int Flags;
    }

    [StructLayout(LayoutKind.Explicit, Size = 32)]
    public struct RootParameter1
    {
        [FieldOffset(0)] public int ParameterType;
        // Constants: ShaderRegister, RegisterSpace, Num32BitValues
        // Descriptor: ShaderRegister, RegisterSpace, Flags
        [FieldOffset(8)] public uint ShaderRegister;
        [FieldOffset(12)] public uint RegisterSpace;
        [FieldOffset(16)] public uint Value;
        [FieldOffset(24)] public int ShaderVisibility;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RootSignatureDesc1
    {
        public uint NumParameters;
        public RootParameter1* Parameters;
        public uint NumStaticSamplers;
        public void* StaticSamplers;
        public int Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct VersionedRootSignatureDesc
    {
        public int Version;
        public RootSignatureDesc1 Desc;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Message
    {
        public int Category, Severity, ID;
        public byte* Description;
        public nuint DescriptionByteLength;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SwapChainDesc1
    {
        public uint Width, Height;
        public int Format;
        public int Stereo;
        public SampleDesc SampleDesc;
        public uint BufferUsage, BufferCount;
        public int Scaling, SwapEffect, AlphaMode;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    // ------------------------------------------------------------ exports

    [DllImport("d3d12.dll")]
    public static extern int D3D12CreateDevice(nint adapter, int minimumFeatureLevel, Guid* riid, nint* device);

    [DllImport("d3d12.dll")]
    public static extern int D3D12GetDebugInterface(Guid* riid, nint* debug);

    [DllImport("d3d12.dll")]
    public static extern int D3D12SerializeVersionedRootSignature(VersionedRootSignatureDesc* desc, nint* blob, nint* error);

    [DllImport("dxgi.dll")]
    public static extern int CreateDXGIFactory2(uint flags, Guid* riid, nint* factory);

    [DllImport("kernel32.dll")]
    public static extern nint CreateEventW(nint attributes, int manualReset, int initialState, nint name);

    [DllImport("kernel32.dll")]
    public static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    public static extern int CloseHandle(nint handle);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void** Table(nint com) => *(void***)com;

    // ------------------------------------------------------------ IUnknown

    public static bool Query(nint com, in Guid id, out nint found)
    {
        nint result = 0;
        var iid = id;
        var ok = com != 0 && ((delegate* unmanaged<nint, Guid*, nint*, int>)Table(com)[0])(com, &iid, &result) >= 0;
        found = ok ? result : 0;
        return found != 0;
    }

    public static void Release(nint com)
    {
        if (com != 0) ((delegate* unmanaged<nint, uint>)Table(com)[2])(com);
    }

    public static void Release(ref nint com)
    {
        Release(com);
        com = 0;
    }

    // ID3D10Blob / ID3DBlob
    public static void* BlobPointer(nint blob) => ((delegate* unmanaged<nint, void*>)Table(blob)[3])(blob);
    public static nuint BlobSize(nint blob) => ((delegate* unmanaged<nint, nuint>)Table(blob)[4])(blob);

    // ID3D12Object
    public static void SetName(nint obj, string name)
    {
        if (obj == 0) return;
        fixed (char* p = name)
            ((delegate* unmanaged<nint, char*, int>)Table(obj)[6])(obj, p);
    }

    // ------------------------------------------------------------ ID3D12Debug / ID3D12InfoQueue

    public static void EnableDebugLayer(nint debug) => ((delegate* unmanaged<nint, void>)Table(debug)[3])(debug);

    public static void InfoQueueClear(nint q) => ((delegate* unmanaged<nint, void>)Table(q)[4])(q);
    public static int InfoQueueGetMessage(nint q, ulong index, Message* message, nuint* length) =>
        ((delegate* unmanaged<nint, ulong, Message*, nuint*, int>)Table(q)[5])(q, index, message, length);
    public static ulong InfoQueueCount(nint q) => ((delegate* unmanaged<nint, ulong>)Table(q)[9])(q);
    public static int InfoQueueAddStorageFilter(nint q, InfoQueueFilter* filter) =>
        ((delegate* unmanaged<nint, InfoQueueFilter*, int>)Table(q)[12])(q, filter);

    [StructLayout(LayoutKind.Sequential)]
    public struct InfoQueueFilterDesc
    {
        public uint NumCategories;
        public int* Categories;
        public uint NumSeverities;
        public int* Severities;
        public uint NumIDs;
        public int* IDs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct InfoQueueFilter
    {
        public InfoQueueFilterDesc AllowList;
        public InfoQueueFilterDesc DenyList;
    }

    // D3D12_MESSAGE_ID: clears of targets made without an optimized clear value. The engine
    // clears render textures to whatever colour a pass asks for, so there is no one value.
    public const int MessageClearRenderTargetViewMismatchingClearValue = 820;
    public const int MessageClearDepthStencilViewMismatchingClearValue = 821;

    // ------------------------------------------------------------ ID3D12Device

    public static int CreateCommandQueue(nint device, CommandQueueDesc* desc, out nint queue)
    {
        nint result = 0;
        var iid = IID_CommandQueue;
        var hr = ((delegate* unmanaged<nint, CommandQueueDesc*, Guid*, nint*, int>)Table(device)[8])(device, desc, &iid, &result);
        queue = result;
        return hr;
    }

    public static int CreateCommandAllocator(nint device, int type, out nint allocator)
    {
        nint result = 0;
        var iid = IID_CommandAllocator;
        var hr = ((delegate* unmanaged<nint, int, Guid*, nint*, int>)Table(device)[9])(device, type, &iid, &result);
        allocator = result;
        return hr;
    }

    public static int CreateGraphicsPipelineState(nint device, GraphicsPipelineStateDesc* desc, out nint pso)
    {
        nint result = 0;
        var iid = IID_PipelineState;
        var hr = ((delegate* unmanaged<nint, GraphicsPipelineStateDesc*, Guid*, nint*, int>)Table(device)[10])(device, desc, &iid, &result);
        pso = result;
        return hr;
    }

    public static int CreateCommandList(nint device, int type, nint allocator, out nint list)
    {
        nint result = 0;
        var iid = IID_GraphicsCommandList;
        var hr = ((delegate* unmanaged<nint, uint, int, nint, nint, Guid*, nint*, int>)Table(device)[12])(device, 0, type, allocator, 0, &iid, &result);
        list = result;
        return hr;
    }

    public static int CheckFeatureSupport(nint device, int feature, void* data, uint size) =>
        ((delegate* unmanaged<nint, int, void*, uint, int>)Table(device)[13])(device, feature, data, size);

    public static int CreateDescriptorHeap(nint device, DescriptorHeapDesc* desc, out nint heap)
    {
        nint result = 0;
        var iid = IID_DescriptorHeap;
        var hr = ((delegate* unmanaged<nint, DescriptorHeapDesc*, Guid*, nint*, int>)Table(device)[14])(device, desc, &iid, &result);
        heap = result;
        return hr;
    }

    public static uint GetDescriptorHandleIncrementSize(nint device, int type) =>
        ((delegate* unmanaged<nint, int, uint>)Table(device)[15])(device, type);

    public static int CreateRootSignature(nint device, void* blob, nuint size, out nint rootSignature)
    {
        nint result = 0;
        var iid = IID_RootSignature;
        var hr = ((delegate* unmanaged<nint, uint, void*, nuint, Guid*, nint*, int>)Table(device)[16])(device, 0, blob, size, &iid, &result);
        rootSignature = result;
        return hr;
    }

    public static void CreateShaderResourceView(nint device, nint resource, ShaderResourceViewDesc* desc, nuint handle) =>
        ((delegate* unmanaged<nint, nint, ShaderResourceViewDesc*, nuint, void>)Table(device)[18])(device, resource, desc, handle);

    public static void CreateRenderTargetView(nint device, nint resource, void* desc, nuint handle) =>
        ((delegate* unmanaged<nint, nint, void*, nuint, void>)Table(device)[20])(device, resource, desc, handle);

    public static void CreateDepthStencilView(nint device, nint resource, DepthStencilViewDesc* desc, nuint handle) =>
        ((delegate* unmanaged<nint, nint, DepthStencilViewDesc*, nuint, void>)Table(device)[21])(device, resource, desc, handle);

    public static void CreateSampler(nint device, SamplerDesc* desc, nuint handle) =>
        ((delegate* unmanaged<nint, SamplerDesc*, nuint, void>)Table(device)[22])(device, desc, handle);

    public static int CreateCommittedResource(nint device, HeapProperties* heap, int heapFlags, ResourceDesc* desc, int state, ClearValue* clear, out nint resource)
    {
        nint result = 0;
        var iid = IID_Resource;
        var hr = ((delegate* unmanaged<nint, HeapProperties*, int, ResourceDesc*, int, ClearValue*, Guid*, nint*, int>)Table(device)[27])(
            device, heap, heapFlags, desc, state, clear, &iid, &result);
        resource = result;
        return hr;
    }

    public static int CreateFence(nint device, ulong initial, out nint fence)
    {
        nint result = 0;
        var iid = IID_Fence;
        var hr = ((delegate* unmanaged<nint, ulong, int, Guid*, nint*, int>)Table(device)[36])(device, initial, 0, &iid, &result);
        fence = result;
        return hr;
    }

    public static int CreateQueryHeap(nint device, QueryHeapDesc* desc, out nint heap)
    {
        var iid = IID_QueryHeap;
        nint result = 0;
        var hr = ((delegate* unmanaged<nint, QueryHeapDesc*, Guid*, nint*, int>)Table(device)[39])(device, desc, &iid, &result);
        heap = result;
        return hr;
    }

    public static int GetDeviceRemovedReason(nint device) => ((delegate* unmanaged<nint, int>)Table(device)[37])(device);

    // ID3D12Device5 (after Device1..Device4's methods, 44..56): CreateLifetimeTracker 57,
    // RemoveDevice 58. Removes the device as a GPU fault would; for testing recovery.
    public static void RemoveDevice(nint device5) => ((delegate* unmanaged<nint, void>)Table(device5)[58])(device5);

    // ------------------------------------------------------------ ID3D12DescriptorHeap

    public static nuint CpuHeapStart(nint heap)
    {
        nuint handle = 0;
        ((delegate* unmanaged<nint, nuint*, nuint*>)Table(heap)[9])(heap, &handle);
        return handle;
    }

    public static ulong GpuHeapStart(nint heap)
    {
        ulong handle = 0;
        ((delegate* unmanaged<nint, ulong*, ulong*>)Table(heap)[10])(heap, &handle);
        return handle;
    }

    // ------------------------------------------------------------ ID3D12Resource

    public static int Map(nint resource, D3DRange* readRange, void** data) =>
        ((delegate* unmanaged<nint, uint, D3DRange*, void**, int>)Table(resource)[8])(resource, 0, readRange, data);

    public static void Unmap(nint resource, D3DRange* writtenRange) =>
        ((delegate* unmanaged<nint, uint, D3DRange*, void>)Table(resource)[9])(resource, 0, writtenRange);

    public static ulong GpuAddress(nint resource) => ((delegate* unmanaged<nint, ulong>)Table(resource)[11])(resource);

    // ------------------------------------------------------------ ID3D12Fence

    public static ulong FenceCompleted(nint fence) => ((delegate* unmanaged<nint, ulong>)Table(fence)[8])(fence);
    public static int FenceSetEvent(nint fence, ulong value, nint evt) =>
        ((delegate* unmanaged<nint, ulong, nint, int>)Table(fence)[9])(fence, value, evt);

    // ------------------------------------------------------------ ID3D12CommandAllocator

    public static int ResetAllocator(nint allocator) => ((delegate* unmanaged<nint, int>)Table(allocator)[8])(allocator);

    // ------------------------------------------------------------ ID3D12CommandQueue

    public static void ExecuteCommandLists(nint queue, uint count, nint* lists) =>
        ((delegate* unmanaged<nint, uint, nint*, void>)Table(queue)[10])(queue, count, lists);

    public static int GetTimestampFrequency(nint queue, ulong* frequency) =>
        ((delegate* unmanaged<nint, ulong*, int>)Table(queue)[16])(queue, frequency);

    public static int GetClockCalibration(nint queue, ulong* gpu, ulong* cpu) =>
        ((delegate* unmanaged<nint, ulong*, ulong*, int>)Table(queue)[17])(queue, gpu, cpu);

    public static int Signal(nint queue, nint fence, ulong value) =>
        ((delegate* unmanaged<nint, nint, ulong, int>)Table(queue)[14])(queue, fence, value);

    // ------------------------------------------------------------ ID3D12GraphicsCommandList

    public static int Close(nint list) => ((delegate* unmanaged<nint, int>)Table(list)[9])(list);
    public static int Reset(nint list, nint allocator) => ((delegate* unmanaged<nint, nint, nint, int>)Table(list)[10])(list, allocator, 0);

    public static void DrawInstanced(nint list, uint vertexCount, uint instanceCount, uint firstVertex, uint firstInstance) =>
        ((delegate* unmanaged<nint, uint, uint, uint, uint, void>)Table(list)[12])(list, vertexCount, instanceCount, firstVertex, firstInstance);

    public static void DrawIndexedInstanced(nint list, uint indexCount, uint instanceCount, uint firstIndex, int baseVertex, uint firstInstance) =>
        ((delegate* unmanaged<nint, uint, uint, uint, int, uint, void>)Table(list)[13])(list, indexCount, instanceCount, firstIndex, baseVertex, firstInstance);

    public static void CopyBufferRegion(nint list, nint dst, ulong dstOffset, nint src, ulong srcOffset, ulong bytes) =>
        ((delegate* unmanaged<nint, nint, ulong, nint, ulong, ulong, void>)Table(list)[15])(list, dst, dstOffset, src, srcOffset, bytes);

    public static void CopyTextureRegion(nint list, TextureCopyLocation* dst, uint x, uint y, uint z, TextureCopyLocation* src, Box* box) =>
        ((delegate* unmanaged<nint, TextureCopyLocation*, uint, uint, uint, TextureCopyLocation*, Box*, void>)Table(list)[16])(list, dst, x, y, z, src, box);

    public static void CopyResource(nint list, nint dst, nint src) =>
        ((delegate* unmanaged<nint, nint, nint, void>)Table(list)[17])(list, dst, src);

    public static void ResolveSubresource(nint list, nint dst, uint dstSub, nint src, uint srcSub, int format) =>
        ((delegate* unmanaged<nint, nint, uint, nint, uint, int, void>)Table(list)[19])(list, dst, dstSub, src, srcSub, format);

    public static void IASetPrimitiveTopology(nint list, int topology) =>
        ((delegate* unmanaged<nint, int, void>)Table(list)[20])(list, topology);

    public static void RSSetViewports(nint list, uint count, Viewport* viewports) =>
        ((delegate* unmanaged<nint, uint, Viewport*, void>)Table(list)[21])(list, count, viewports);

    public static void RSSetScissorRects(nint list, uint count, D3DRect* rects) =>
        ((delegate* unmanaged<nint, uint, D3DRect*, void>)Table(list)[22])(list, count, rects);

    public static void SetPipelineState(nint list, nint pso) =>
        ((delegate* unmanaged<nint, nint, void>)Table(list)[25])(list, pso);

    public static void Barrier(nint list, uint count, ResourceBarrier* barriers) =>
        ((delegate* unmanaged<nint, uint, ResourceBarrier*, void>)Table(list)[26])(list, count, barriers);

    public static void SetDescriptorHeaps(nint list, uint count, nint* heaps) =>
        ((delegate* unmanaged<nint, uint, nint*, void>)Table(list)[28])(list, count, heaps);

    public static void SetGraphicsRootSignature(nint list, nint rootSignature) =>
        ((delegate* unmanaged<nint, nint, void>)Table(list)[30])(list, rootSignature);

    public static void SetGraphicsRoot32BitConstants(nint list, uint index, uint count, void* data, uint offset) =>
        ((delegate* unmanaged<nint, uint, uint, void*, uint, void>)Table(list)[36])(list, index, count, data, offset);

    public static void SetGraphicsRootConstantBufferView(nint list, uint index, ulong address) =>
        ((delegate* unmanaged<nint, uint, ulong, void>)Table(list)[38])(list, index, address);

    public static void IASetIndexBuffer(nint list, IndexBufferView* view) =>
        ((delegate* unmanaged<nint, IndexBufferView*, void>)Table(list)[43])(list, view);

    public static void IASetVertexBuffers(nint list, uint start, uint count, VertexBufferView* views) =>
        ((delegate* unmanaged<nint, uint, uint, VertexBufferView*, void>)Table(list)[44])(list, start, count, views);

    public static void OMSetRenderTargets(nint list, uint count, nuint* rtvs, int singleRange, nuint* dsv) =>
        ((delegate* unmanaged<nint, uint, nuint*, int, nuint*, void>)Table(list)[46])(list, count, rtvs, singleRange, dsv);

    public static void ClearDepthStencilView(nint list, nuint dsv, uint flags, float depth, byte stencil) =>
        ((delegate* unmanaged<nint, nuint, uint, float, byte, uint, D3DRect*, void>)Table(list)[47])(list, dsv, flags, depth, stencil, 0, null);

    public static void ClearRenderTargetView(nint list, nuint rtv, float* color) =>
        ((delegate* unmanaged<nint, nuint, float*, uint, D3DRect*, void>)Table(list)[48])(list, rtv, color, 0, null);

    public static void EndQuery(nint list, nint heap, int type, uint index) =>
        ((delegate* unmanaged<nint, nint, int, uint, void>)Table(list)[53])(list, heap, type, index);

    public static void ResolveQueryData(nint list, nint heap, int type, uint start, uint count, nint destination, ulong offset) =>
        ((delegate* unmanaged<nint, nint, int, uint, uint, nint, ulong, void>)Table(list)[54])(list, heap, type, start, count, destination, offset);

    public static void BeginEvent(nint list, string name)
    {
        // PIX's "unicode string" metadata (0): the name and its terminator as UTF-16.
        fixed (char* p = name)
            ((delegate* unmanaged<nint, uint, void*, uint, void>)Table(list)[57])(list, 0, p, (uint)((name.Length + 1) * 2));
    }

    public static void EndEvent(nint list) => ((delegate* unmanaged<nint, void>)Table(list)[58])(list);

    // ------------------------------------------------------------ DXGI

    public static int EnumAdapterByGpuPreference(nint factory6, uint index, int preference, out nint adapter)
    {
        nint result = 0;
        var iid = IID_DxgiAdapter1;
        var hr = ((delegate* unmanaged<nint, uint, int, Guid*, nint*, int>)Table(factory6)[29])(factory6, index, preference, &iid, &result);
        adapter = result;
        return hr;
    }

    public static int GetAdapterDesc1(nint adapter, AdapterDesc1* desc) =>
        ((delegate* unmanaged<nint, AdapterDesc1*, int>)Table(adapter)[10])(adapter, desc);

    public static int MakeWindowAssociation(nint factory, nint window, uint flags) =>
        ((delegate* unmanaged<nint, nint, uint, int>)Table(factory)[8])(factory, window, flags);

    public static int CreateSwapChainForHwnd(nint factory, nint queue, nint window, SwapChainDesc1* desc, out nint swapChain)
    {
        nint result = 0;
        var hr = ((delegate* unmanaged<nint, nint, nint, SwapChainDesc1*, void*, nint, nint*, int>)Table(factory)[15])(factory, queue, window, desc, null, 0, &result);
        swapChain = result;
        return hr;
    }

    public static int CheckDxgiFeatureSupport(nint factory5, int feature, void* data, uint size) =>
        ((delegate* unmanaged<nint, int, void*, uint, int>)Table(factory5)[28])(factory5, feature, data, size);

    public static int Present(nint swapChain, uint interval, uint flags) =>
        ((delegate* unmanaged<nint, uint, uint, int>)Table(swapChain)[8])(swapChain, interval, flags);

    public static int GetFrameStatistics(nint swapChain, FrameStatistics* stats) =>
        ((delegate* unmanaged<nint, FrameStatistics*, int>)Table(swapChain)[16])(swapChain, stats);

    public static int GetLastPresentCount(nint swapChain, uint* count) =>
        ((delegate* unmanaged<nint, uint*, int>)Table(swapChain)[17])(swapChain, count);

    public static int GetFrameStatisticsMedia(nint swapChainMedia, FrameStatisticsMedia* stats) =>
        ((delegate* unmanaged<nint, FrameStatisticsMedia*, int>)Table(swapChainMedia)[3])(swapChainMedia, stats);

    public static int GetBuffer(nint swapChain, uint index, out nint buffer)
    {
        nint result = 0;
        var iid = IID_Resource;
        var hr = ((delegate* unmanaged<nint, uint, Guid*, nint*, int>)Table(swapChain)[9])(swapChain, index, &iid, &result);
        buffer = result;
        return hr;
    }

    public static int ResizeBuffers(nint swapChain, uint count, uint width, uint height, int format, uint flags) =>
        ((delegate* unmanaged<nint, uint, uint, uint, int, uint, int>)Table(swapChain)[13])(swapChain, count, width, height, format, flags);

    public static uint GetCurrentBackBufferIndex(nint swapChain3) =>
        ((delegate* unmanaged<nint, uint>)Table(swapChain3)[36])(swapChain3);
}
