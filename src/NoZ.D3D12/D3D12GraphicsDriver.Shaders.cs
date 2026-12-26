//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Runtime.InteropServices;
using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

public unsafe partial class D3D12GraphicsDriver
{
    // The shader asset's code for this driver ("NZDX"): the vertex stage, the vertex stage
    // that reads a per-instance stream (or nothing), and the pixel stage, each DXIL.
    private const uint ShaderMagic = 0x58445A4E;
    private const uint ShaderContainerVersion = 1;
    private const int MaxShaders = 128;
    private const int MaxBindingConstants = 16;
    private const int MaxNamedUniforms = 2;

    // Root parameters, the same for every shader:
    //   0: globals (b0), a root CBV at the draw's slot in the frame's globals buffer
    //   1: 16 root constants (b1), the heap index of each shader binding number
    //   2, 3: the shader's first and second named uniform (b2, b3), root CBVs
    private const uint RootGlobals = 0;
    private const uint RootBindings = 1;
    private const uint RootUniform0 = 2;

    private const string GlobalsBindingName = "globals";

    private nint _rootSignature;
    private byte* _locName;
    private readonly ShaderInfo?[] _shaders = new ShaderInfo?[MaxShaders];

    private enum PlanKind : byte { Texture2D, TextureArray, TextureDepth, Sampler, SamplerComparison, Uniform }

    private struct PlanEntry
    {
        public uint Binding;
        public PlanKind Kind;
        public int Slot;
        public int UniformIndex;
    }

    private sealed class ShaderInfo
    {
        public string Name = "";
        public byte[] VS = [];
        public byte[]? VSInstanced;
        public byte[] PS = [];
        public ShaderFlags Flags;
        public PlanEntry[] Plan = [];
        public string[] Uniforms = [];
        public UniformSlot?[] UniformSlots = [];       // Uniforms' slots, found on first use
        // Room for a shader's usual variants (blend modes x pass formats x sample counts), so
        // the first draw of a new variant mid-play makes its pipeline without growing this.
        public readonly Dictionary<PsoKey, nint> Psos = new(16);
    }

    private struct PsoKey : IEquatable<PsoKey>
    {
        public nuint Shader;
        public BlendMode BlendMode;
        public DepthMode DepthMode;
        public bool NoColorWrite;
        public VertexFormatDescriptor VertexLayout;
        public VertexFormatDescriptor InstanceLayout;
        public int VertexLayoutHash;
        public int InstanceLayoutHash;
        public int Samples;
        public int ColorFormat;
        public int DepthFormat;

        public bool Equals(PsoKey other) =>
            Shader == other.Shader &&
            BlendMode == other.BlendMode && DepthMode == other.DepthMode && NoColorWrite == other.NoColorWrite &&
            VertexLayoutHash == other.VertexLayoutHash && InstanceLayoutHash == other.InstanceLayoutHash &&
            Samples == other.Samples && ColorFormat == other.ColorFormat && DepthFormat == other.DepthFormat &&
            VertexLayout.Equals(other.VertexLayout) && InstanceLayout.Equals(other.InstanceLayout);

        public override bool Equals(object? obj) => obj is PsoKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Shader, (int)BlendMode | (int)DepthMode << 8 | (NoColorWrite ? 1 << 16 : 0), VertexLayoutHash, InstanceLayoutHash, Samples, ColorFormat, DepthFormat);
    }

    private void CreateRootSignature()
    {
        var parameters = stackalloc RootParameter1[4];
        parameters[0] = new RootParameter1 { ParameterType = RootParamCbv, ShaderRegister = 0, Value = RootDescriptorDataVolatile };
        parameters[1] = new RootParameter1 { ParameterType = RootParamConstants, ShaderRegister = 1, Value = MaxBindingConstants };
        parameters[2] = new RootParameter1 { ParameterType = RootParamCbv, ShaderRegister = 2, Value = RootDescriptorDataVolatile };
        parameters[3] = new RootParameter1 { ParameterType = RootParamCbv, ShaderRegister = 3, Value = RootDescriptorDataVolatile };

        var desc = new VersionedRootSignatureDesc
        {
            Version = RootSignatureVersion1_1,
            Desc = new RootSignatureDesc1
            {
                NumParameters = 4,
                Parameters = parameters,
                Flags = RootSigAllowInputLayout | RootSigCbvSrvUavHeapDirectlyIndexed | RootSigSamplerHeapDirectlyIndexed,
            },
        };

        nint blob = 0, error = 0;
        var hr = D3D12SerializeVersionedRootSignature(&desc, &blob, &error);
        if (hr < 0)
        {
            var message = error != 0 ? Marshal.PtrToStringAnsi((nint)BlobPointer(error)) : null;
            Release(error);
            throw new InvalidOperationException($"D3D12: root signature failed to serialize (0x{hr:X8}): {message}");
        }

        Check(D3D12.CreateRootSignature(_device, BlobPointer(blob), BlobSize(blob), out _rootSignature), "CreateRootSignature");
        Release(blob);
        Release(error);

        if (_locName == null)
        {
            _locName = (byte*)NativeMemory.Alloc(4);
            _locName[0] = (byte)'L'; _locName[1] = (byte)'O'; _locName[2] = (byte)'C'; _locName[3] = 0;
        }
    }

    public nuint CreateShader(string name, ReadOnlySpan<byte> code, List<ShaderBinding> bindings, ShaderFlags flags = ShaderFlags.None)
    {
        FrameProfiler.Note(FrameCounter.Shader, name);
        // An import with no DXC (a Mac's) writes shaders with the Metal source only.
        if (code.Length == 0)
            throw new InvalidDataException($"D3D12: shader '{name}' has no DXIL: it was imported on a system without DXC (a Mac). Run import on Windows, which exports it again with its DXIL.");
        var reader = code;
        if (code.Length < 8 || ReadUInt(ref reader) != ShaderMagic || ReadUInt(ref reader) != ShaderContainerVersion)
            throw new InvalidDataException($"D3D12: shader '{name}' is not DXIL for this driver (re-export it).");

        var info = new ShaderInfo
        {
            Name = name,
            VS = ReadBlob(ref reader),
            Flags = flags,
        };
        var instanced = ReadBlob(ref reader);
        info.VSInstanced = instanced.Length > 0 ? instanced : null;
        info.PS = ReadBlob(ref reader);
        BuildPlan(info, bindings);

        for (var i = 1; i < MaxShaders; i++)
        {
            if (_shaders[i] != null) continue;
            _shaders[i] = info;
            return (nuint)i;
        }

        throw new InvalidOperationException($"D3D12: shader budget exhausted ({MaxShaders}).");
    }

    private static uint ReadUInt(ref ReadOnlySpan<byte> span)
    {
        var value = MemoryMarshal.Read<uint>(span);
        span = span[4..];
        return value;
    }

    private static byte[] ReadBlob(ref ReadOnlySpan<byte> span)
    {
        var length = (int)ReadUInt(ref span);
        var blob = span[..length].ToArray();
        span = span[length..];
        return blob;
    }

    // Texture slots in binding order: each texture binding takes the next slot, and a
    // sampler binding samples the texture just before it.
    private static void BuildPlan(ShaderInfo info, List<ShaderBinding> bindings)
    {
        var plan = new List<PlanEntry>(bindings.Count);
        var uniforms = new List<string>();
        var slot = 0;
        var lastTextureSlot = -1;

        foreach (var binding in bindings)
        {
            if (binding.Binding >= MaxBindingConstants)
                throw new InvalidDataException($"D3D12: shader '{info.Name}' binding {binding.Binding} is past {MaxBindingConstants - 1}.");

            switch (binding.Type)
            {
                case ShaderBindingType.UniformBuffer:
                    if (binding.Name == GlobalsBindingName)
                        break;
                    if (uniforms.Count >= MaxNamedUniforms)
                        throw new InvalidDataException($"D3D12: shader '{info.Name}' has more than {MaxNamedUniforms} named uniforms.");
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.Uniform, UniformIndex = uniforms.Count });
                    uniforms.Add(binding.Name);
                    break;

                case ShaderBindingType.Texture2D:
                case ShaderBindingType.Texture2DUnfilterable:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.Texture2D, Slot = slot++ });
                    break;

                case ShaderBindingType.Texture2DArray:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.TextureArray, Slot = slot++ });
                    break;

                case ShaderBindingType.TextureDepth:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.TextureDepth, Slot = slot++ });
                    break;

                case ShaderBindingType.Sampler:
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.Sampler, Slot = lastTextureSlot });
                    break;

                case ShaderBindingType.SamplerComparison:
                    plan.Add(new PlanEntry { Binding = binding.Binding, Kind = PlanKind.SamplerComparison, Slot = lastTextureSlot });
                    break;
            }
        }

        info.Plan = plan.ToArray();
        info.Uniforms = uniforms.ToArray();
        info.UniformSlots = new UniformSlot?[info.Uniforms.Length];
    }

    public void DestroyShader(nuint handle)
    {
        var info = _shaders[(int)handle];
        if (info == null)
            return;
        _declared.RemoveAll(d => d.Shader == handle);
        _ahead?.Drop(info, static pso => Release(pso));
        foreach (var pso in info.Psos.Values)
            DeferRelease(pso);
        info.Psos.Clear();
        _shaders[(int)handle] = null;
    }

    public void BindShader(nuint handle)
    {
        if (_state.BoundShader == handle)
            return;
        _state.BoundShader = handle;
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
    }

    private nint GetOrCreatePipeline()
    {
        var info = _shaders[(int)_state.BoundShader];
        if (info == null)
            return 0;

        ref var mesh = ref _meshes[(int)_state.BoundMesh];
        var instanced = _state.BoundInstanceStream != 0;
        var key = new PsoKey
        {
            Shader = _state.BoundShader,
            BlendMode = _state.BlendMode,
            DepthMode = _state.DepthMode,
            NoColorWrite = _state.NoColorWrite,
            VertexLayout = mesh.Descriptor,
            VertexLayoutHash = mesh.LayoutHash,
            InstanceLayout = instanced ? _meshes[(int)_state.BoundInstanceStream].Descriptor : default,
            InstanceLayoutHash = instanced ? _meshes[(int)_state.BoundInstanceStream].LayoutHash : 0,
            Samples = _state.PassSamples,
            ColorFormat = _state.PassColorFormat,
            DepthFormat = _state.PassDepthFormat,
        };

        if (info.Psos.TryGetValue(key, out var pso))
            return pso;

        // Declared at load (PreparePipeline) and ready: taken, at no cost. Else it is made at this
        // draw, or waited for: a hitch the profiler names (FrameProfiler).
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var waited = true;
        if (_ahead == null || !_ahead.Take(key, out pso, out waited))
            pso = CreatePipeline(info, key);
        if (!waited)
        {
            info.Psos[key] = pso;
            return pso;
        }
        FrameProfiler.Note(FrameCounter.Pso, info.Name, FrameProfiler.Ms(System.Diagnostics.Stopwatch.GetTimestamp() - started));
        if (StartupTimeline.Enabled)
            StartupTimeline.Detail("pipeline", info.Name, started);
        info.Psos[key] = pso;
        return pso;
    }

    // ------------------------------------------------------------ pipelines ahead of their draws

    private readonly List<PipelineDesc> _declared = new(96);
    private PipelineAhead<ShaderInfo, PsoKey>? _ahead;

    public void PreparePipeline(in PipelineDesc desc)
    {
        _declared.Add(desc);
        Ask(desc);
    }

    // Every declared pipeline (sceneOnly: the scene pass's) not made yet: new samples, a new device.
    private void PrepareDeclared(bool sceneOnly)
    {
        foreach (var desc in _declared)
            if (!sceneOnly || desc.Target.IsScene) Ask(desc);
    }

    private void Ask(in PipelineDesc desc)
    {
        if (_shaders[(int)desc.Shader] is not { } info || _deviceLost) return;
        var depthOnly = desc.Target.Format == TextureFormat.Depth32F;
        var key = new PsoKey
        {
            Shader = desc.Shader,
            BlendMode = desc.Blend,
            DepthMode = desc.DepthMode,
            NoColorWrite = desc.NoColorWrite,
            VertexLayout = desc.Vertex,
            VertexLayoutHash = desc.Vertex.GetHashCode(),
            InstanceLayout = desc.Instance,
            InstanceLayoutHash = desc.Instance.Stride != 0 ? desc.Instance.GetHashCode() : 0,
            Samples = desc.Target.IsScene ? _sceneSamples : desc.Target.Samples,
            ColorFormat = desc.Target.IsScene ? SwapChainFormat : depthOnly ? FormatUnknown : MapFormat(desc.Target.Format, out _, out _),
            DepthFormat = desc.Target.Depth ? DepthFormat : FormatUnknown,
        };
        if (info.Psos.ContainsKey(key)) return;
        (_ahead ??= new((i, k) => CreatePipeline(i, k, ahead: true))).Ask(info, key);
    }

    // On the driver's thread or, ahead, one of PipelineAhead's (the device is free-threaded, what the driver
    // knows of it is not).
    private nint CreatePipeline(ShaderInfo info, in PsoKey key, bool ahead = false)
    {
        var instanced = key.InstanceLayout.Stride != 0;
        var vs = instanced && info.VSInstanced != null ? info.VSInstanced : info.VS;

        var vertexCount = key.VertexLayout.Attributes?.Length ?? 0;
        var instanceCount = instanced ? key.InstanceLayout.Attributes?.Length ?? 0 : 0;
        var elements = stackalloc InputElementDesc[Math.Max(1, vertexCount + instanceCount)];
        for (var i = 0; i < vertexCount; i++)
            elements[i] = MapElement(key.VertexLayout.Attributes![i], 0, InputPerVertex);
        for (var i = 0; i < instanceCount; i++)
            elements[vertexCount + i] = MapElement(key.InstanceLayout.Attributes![i], 1, InputPerInstance);

        // The draw's DepthMode over the shader's flags: ReadOnly keeps its test without writing;
        // Behind tests (strictly behind what is there, Less under reversed-Z) without writing.
        var depthEnabled = ((info.Flags & ShaderFlags.Depth) != 0 || key.DepthMode is DepthMode.Behind or DepthMode.Visible) && key.DepthFormat != FormatUnknown;
        var depthWrite = depthEnabled && (info.Flags & ShaderFlags.DepthReadOnly) == 0 && key.DepthMode == DepthMode.Shader;
        var depthFunc = key.DepthMode == DepthMode.Behind ? ComparisonLess
            : key.DepthMode == DepthMode.Visible ? ComparisonGreaterEqual
            : (info.Flags & ShaderFlags.DepthLess) != 0 ? ComparisonGreater : ComparisonGreaterEqual;     // reversed-Z (DepthClear)
        // A depth-only pass (shadow map): no colour target and no pixel stage, only the
        // shader's vertex stage writing depth.
        var depthOnly = key.ColorFormat == FormatUnknown && key.DepthFormat != FormatUnknown;

        fixed (byte* vsPtr = vs)
        fixed (byte* psPtr = info.PS)
        {
            var desc = new GraphicsPipelineStateDesc
            {
                RootSignature = _rootSignature,
                VS = new ShaderBytecode { Pointer = vsPtr, Length = (nuint)vs.Length },
                PS = depthOnly ? default : new ShaderBytecode { Pointer = psPtr, Length = (nuint)info.PS.Length },
                SampleMask = 0xFFFFFFFF,
                RasterizerState = new RasterizerDesc
                {
                    FillMode = FillSolid,
                    CullMode = CullNone,
                    DepthClipEnable = 1,
                    MultisampleEnable = key.Samples > 1 ? 1 : 0,
                },
                DepthStencilState = new DepthStencilDesc
                {
                    DepthEnable = depthEnabled ? 1 : 0,
                    DepthWriteMask = depthWrite ? DepthWriteAll : DepthWriteZero,
                    DepthFunc = depthFunc,
                    StencilReadMask = 0xFF,
                    StencilWriteMask = 0xFF,
                    FrontFace = new DepthStencilOpDesc { StencilFailOp = StencilOpKeep, StencilDepthFailOp = StencilOpKeep, StencilPassOp = StencilOpKeep, StencilFunc = ComparisonAlways },
                    BackFace = new DepthStencilOpDesc { StencilFailOp = StencilOpKeep, StencilDepthFailOp = StencilOpKeep, StencilPassOp = StencilOpKeep, StencilFunc = ComparisonAlways },
                },
                InputLayout = new InputLayoutDesc { Elements = elements, NumElements = (uint)(vertexCount + instanceCount) },
                PrimitiveTopologyType = TopologyTypeTriangle,
                NumRenderTargets = depthOnly ? 0u : 1u,
                DSVFormat = key.DepthFormat,
                SampleDesc = new SampleDesc { Count = (uint)Math.Max(1, key.Samples) },
            };
            if (!depthOnly)
            {
                desc.RTVFormats[0] = key.ColorFormat;
                desc.BlendState.RenderTarget[0] = MapBlend(key.BlendMode);
                if (key.NoColorWrite) desc.BlendState.RenderTarget[0].RenderTargetWriteMask = 0;
            }

            var hr = CreateGraphicsPipelineState(_device, &desc, out var pso);
            if (hr < 0)
            {
                if (IsDeviceLostError(hr) || _deviceLost)
                {
                    if (ahead) Volatile.Write(ref _lossAhead, hr);
                    else MarkDeviceLost("CreateGraphicsPipelineState", hr);
                    return 0;
                }
                if (!ahead) DrainInfoQueue();       // (else at the frame's end)
                Log.Error($"D3D12: pipeline for shader '{info.Name}' ({key.BlendMode}, {key.Samples}x) failed (0x{hr:X8})");
                return 0;
            }
            return pso;
        }
    }

    private InputElementDesc MapElement(in VertexAttribute attr, uint slot, int classification)
    {
        var format = attr.Type switch
        {
            VertexAttribType.Float when attr.Components == 1 => FormatR32Float,
            VertexAttribType.Float when attr.Components == 2 => FormatR32G32Float,
            VertexAttribType.Float when attr.Components == 3 => FormatR32G32B32Float,
            VertexAttribType.Float when attr.Components == 4 => FormatR32G32B32A32Float,
            VertexAttribType.Int when attr.Components == 1 => FormatR32SInt,
            VertexAttribType.Int when attr.Components == 2 => FormatR32G32SInt,
            VertexAttribType.Int when attr.Components == 3 => FormatR32G32B32SInt,
            VertexAttribType.Int when attr.Components == 4 => FormatR32G32B32A32SInt,
            VertexAttribType.UByte when attr.Components == 4 && attr.Normalized => FormatR8G8B8A8Unorm,
            VertexAttribType.UByte when attr.Components == 4 => FormatR8G8B8A8UInt,
            _ => throw new NotSupportedException($"Vertex attribute type {attr.Type} with {attr.Components} components not supported"),
        };

        // Shaders name every vertex input LOC<location> (see noz.hlsli).
        return new InputElementDesc
        {
            SemanticName = _locName,
            SemanticIndex = (uint)attr.Location,
            Format = format,
            InputSlot = slot,
            AlignedByteOffset = (uint)attr.Offset,
            InputSlotClass = classification,
            InstanceDataStepRate = classification == InputPerInstance ? 1u : 0u,
        };
    }

    private static RenderTargetBlendDesc MapBlend(BlendMode mode)
    {
        var desc = new RenderTargetBlendDesc
        {
            BlendEnable = 1,
            LogicOp = LogicOpNoop,
            BlendOp = BlendOpAdd,
            BlendOpAlpha = BlendOpAdd,
            RenderTargetWriteMask = 0xF,
        };

        switch (mode)
        {
            case BlendMode.None:
                desc.BlendEnable = 0;
                desc.SrcBlend = desc.SrcBlendAlpha = BlendOne;
                desc.DestBlend = desc.DestBlendAlpha = BlendZero;
                break;
            case BlendMode.Alpha:
                desc.SrcBlend = BlendSrcAlpha; desc.DestBlend = BlendInvSrcAlpha;
                desc.SrcBlendAlpha = BlendOne; desc.DestBlendAlpha = BlendInvSrcAlpha;
                break;
            case BlendMode.Additive:
                desc.SrcBlend = desc.SrcBlendAlpha = BlendSrcAlpha;
                desc.DestBlend = desc.DestBlendAlpha = BlendOne;
                break;
            case BlendMode.Multiply:
                desc.SrcBlend = BlendDestColor; desc.DestBlend = BlendZero;
                // A blend factor naming colour is not allowed for alpha: the destination's
                // alpha is what DestColor's alpha channel is.
                desc.SrcBlendAlpha = BlendDestAlpha; desc.DestBlendAlpha = BlendZero;
                break;
            case BlendMode.Premultiplied:
                desc.SrcBlend = desc.SrcBlendAlpha = BlendOne;
                desc.DestBlend = desc.DestBlendAlpha = BlendInvSrcAlpha;
                break;
            case BlendMode.Max:
                desc.SrcBlend = desc.SrcBlendAlpha = BlendOne;
                desc.DestBlend = desc.DestBlendAlpha = BlendOne;
                desc.BlendOp = desc.BlendOpAlpha = BlendOpMax;
                break;
            case BlendMode.MaxAddAlpha:
                desc.SrcBlend = desc.SrcBlendAlpha = BlendOne;
                desc.DestBlend = desc.DestBlendAlpha = BlendOne;
                desc.BlendOp = BlendOpMax;
                break;
        }
        return desc;
    }
}
