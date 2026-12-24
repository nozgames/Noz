//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Metal;

public unsafe partial class MetalGraphicsDriver
{
    // A shader asset's code for this driver is Metal Shading Language source (the .metal beside
    // the .hlsl, includes inlined by the editor), compiled here into a library with the
    // functions vs_main, fs_main and, for a shader that reads a per-instance stream,
    // vs_instanced. Bindings are the .hlsl's (see MetalGraphicsDriver.cs, the contract).
    private const int MaxShaders = 128;
    private const int MaxBindings = 16;
    private const int MaxNamedUniforms = 2;
    private const int FirstUniformBuffer = 2;
    private const int MeshBufferIndex = 30;
    private const int InstanceBufferIndex = 29;

    private const string GlobalsBindingName = "globals";

    private readonly ShaderInfo?[] _shaders = new ShaderInfo?[MaxShaders];

    private enum PlanKind : byte { Texture2D, TextureArray, TextureDepth, Sampler, SamplerComparison, Uniform }

    private struct PlanEntry
    {
        public int Binding;
        public PlanKind Kind;
        public int Slot;
        public int UniformIndex;
    }

    private sealed class ShaderInfo
    {
        public string Name = "";
        public nint Library;
        public nint Vertex;
        public nint VertexInstanced;
        public nint Fragment;
        public ShaderFlags Flags;
        public PlanEntry[] Plan = [];
        public string[] Uniforms = [];
        public UniformSlot?[] UniformSlots = [];       // Uniforms' slots, found on first use
        public long Draws;      // draws submitted with it (Stats)
        // Room for a shader's usual variants (blend modes x pass formats x sample counts), so
        // the first draw of a new variant mid-play makes its pipeline without growing this.
        public readonly Dictionary<PsoKey, nint> Pipelines = new(16);
    }

    private struct PsoKey : IEquatable<PsoKey>
    {
        public nuint Shader;
        public BlendMode BlendMode;
        public bool NoColorWrite;
        public VertexFormatDescriptor VertexLayout;
        public VertexFormatDescriptor InstanceLayout;
        public int VertexLayoutHash;
        public int InstanceLayoutHash;
        public int Samples;
        public nuint ColorFormat;
        public nuint DepthFormat;

        public bool Equals(PsoKey other) =>
            Shader == other.Shader &&
            BlendMode == other.BlendMode && NoColorWrite == other.NoColorWrite &&
            VertexLayoutHash == other.VertexLayoutHash && InstanceLayoutHash == other.InstanceLayoutHash &&
            Samples == other.Samples && ColorFormat == other.ColorFormat && DepthFormat == other.DepthFormat &&
            VertexLayout.Equals(other.VertexLayout) && InstanceLayout.Equals(other.InstanceLayout);

        public override bool Equals(object? obj) => obj is PsoKey other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Shader, (int)BlendMode | (NoColorWrite ? 1 << 8 : 0), VertexLayoutHash, InstanceLayoutHash, Samples, ColorFormat, DepthFormat);
    }

    public nuint CreateShader(string name, ReadOnlySpan<byte> code, List<ShaderBinding> bindings, ShaderFlags flags = ShaderFlags.None)
    {
        FrameProfiler.Note(FrameCounter.Shader, name);
        if (code.Length == 0)
            throw new InvalidDataException($"Metal: shader '{name}' has no Metal source (it has no .metal, or was exported before shader version 5: re-import it).");

        // NOZ_METAL_SOURCE=<folder>: a <name>.metal there (includes inlined) is compiled instead of
        // the asset's, to try a shader change on the Mac without importing on Windows.
        byte[]? replaced = null;
        var overrideDir = Environment.GetEnvironmentVariable("NOZ_METAL_SOURCE");
        if (!string.IsNullOrEmpty(overrideDir) && File.Exists(Path.Combine(overrideDir, name + ".metal")))
        {
            replaced = File.ReadAllBytes(Path.Combine(overrideDir, name + ".metal"));
            Log.Info($"Metal: shader '{name}' from {overrideDir}");
        }
        ReadOnlySpan<byte> text0 = replaced != null ? replaced : code;

        // The compiler reads to a terminating zero.
        var source = new byte[text0.Length + 1];
        text0.CopyTo(source);
        var options = Metal.NewCompileOptions(FastMath);
        nint library;
        string said;
        fixed (byte* text = source)
            library = Metal.NewLibrary(_device, text, options, out said);
        Metal.Release(options);
        if (library == 0)
        {
            Log.Error($"Metal: shader '{name}' failed to compile:\n{said}");
            throw new InvalidDataException($"Metal: shader '{name}' failed to compile.");
        }

        var info = new ShaderInfo
        {
            Name = name,
            Library = library,
            Vertex = Metal.NewFunction(library, "vs_main"),
            VertexInstanced = Metal.NewFunction(library, "vs_instanced"),
            Fragment = Metal.NewFunction(library, "fs_main"),
            Flags = flags,
        };
        if (info.Vertex == 0 || info.Fragment == 0)
        {
            Log.Error($"Metal: shader '{name}' needs the functions vs_main and fs_main.");
            ReleaseShader(info);
            throw new InvalidDataException($"Metal: shader '{name}' needs the functions vs_main and fs_main.");
        }
        BuildPlan(info, bindings);

        for (var i = 1; i < MaxShaders; i++)
        {
            if (_shaders[i] != null) continue;
            _shaders[i] = info;
            return (nuint)i;
        }

        ReleaseShader(info);
        throw new InvalidOperationException($"Metal: shader budget exhausted ({MaxShaders}).");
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
            if (binding.Binding >= MaxBindings)
                throw new InvalidDataException($"Metal: shader '{info.Name}' binding {binding.Binding} is past {MaxBindings - 1}.");

            switch (binding.Type)
            {
                case ShaderBindingType.UniformBuffer:
                    if (binding.Name == GlobalsBindingName)
                        break;
                    if (uniforms.Count >= MaxNamedUniforms)
                        throw new InvalidDataException($"Metal: shader '{info.Name}' has more than {MaxNamedUniforms} named uniforms.");
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.Uniform, UniformIndex = uniforms.Count });
                    uniforms.Add(binding.Name);
                    break;

                case ShaderBindingType.Texture2D:
                case ShaderBindingType.Texture2DUnfilterable:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.Texture2D, Slot = slot++ });
                    break;

                case ShaderBindingType.Texture2DArray:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.TextureArray, Slot = slot++ });
                    break;

                case ShaderBindingType.TextureDepth:
                    lastTextureSlot = slot;
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.TextureDepth, Slot = slot++ });
                    break;

                case ShaderBindingType.Sampler:
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.Sampler, Slot = lastTextureSlot });
                    break;

                case ShaderBindingType.SamplerComparison:
                    plan.Add(new PlanEntry { Binding = (int)binding.Binding, Kind = PlanKind.SamplerComparison, Slot = lastTextureSlot });
                    break;
            }
        }

        info.Plan = plan.ToArray();
        info.Uniforms = uniforms.ToArray();
        info.UniformSlots = new UniformSlot?[info.Uniforms.Length];
    }

    private static void ReleaseShader(ShaderInfo info)
    {
        foreach (var pipeline in info.Pipelines.Values)
            if (pipeline != 0) Metal.Release(pipeline);
        info.Pipelines.Clear();
        Release(ref info.Vertex);
        Release(ref info.VertexInstanced);
        Release(ref info.Fragment);
        Release(ref info.Library);
    }

    // A command buffer keeps the pipelines it uses, so they can go at once.
    public void DestroyShader(nuint handle)
    {
        var info = _shaders[(int)handle];
        if (info == null)
            return;
        _declared.RemoveAll(d => d.Shader == handle);
        _ahead?.Drop(info, static pipeline => Metal.Release(pipeline));
        ReleaseShader(info);
        _shaders[(int)handle] = null;
        if (_state.BoundShader == handle)
        {
            _state.BoundShader = 0;
            _state.PipelineDirty = true;
        }
        _appliedPipeline = 0;
    }

    public void BindShader(nuint handle)
    {
        if (_state.BoundShader == handle)
            return;
        _state.BoundShader = handle;
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
    }

    private nint GetOrCreatePipeline(ShaderInfo info)
    {
        ref var mesh = ref _meshes[(int)_state.BoundMesh];
        var instanced = _state.BoundInstanceStream != 0;
        var key = new PsoKey
        {
            Shader = _state.BoundShader,
            BlendMode = _state.BlendMode,
            NoColorWrite = _state.NoColorWrite,
            VertexLayout = mesh.Descriptor,
            VertexLayoutHash = mesh.LayoutHash,
            InstanceLayout = instanced ? _meshes[(int)_state.BoundInstanceStream].Descriptor : default,
            InstanceLayoutHash = instanced ? _meshes[(int)_state.BoundInstanceStream].LayoutHash : 0,
            Samples = _state.PassSamples,
            ColorFormat = _state.PassColorFormat,
            DepthFormat = _state.PassDepthFormat,
        };

        if (info.Pipelines.TryGetValue(key, out var pipeline))
            return pipeline;

        // Declared at load (PreparePipeline) and ready: taken, at no cost. Else it is made at this
        // draw, or waited for. A pipeline that failed is remembered as zero: its draws are
        // dropped, and it is not tried (and logged) again every frame.
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var waited = true;
        if (_ahead == null || !_ahead.Take(key, out pipeline, out waited))
            pipeline = CreatePipeline(info, key);
        if (!waited)
        {
            info.Pipelines[key] = pipeline;
            return pipeline;
        }
        FrameProfiler.Note(FrameCounter.Pso, info.Name, FrameProfiler.Ms(System.Diagnostics.Stopwatch.GetTimestamp() - started));
        info.Pipelines[key] = pipeline;
        return pipeline;
    }

    // ------------------------------------------------------------ pipelines ahead of their draws

    private readonly List<PipelineDesc> _declared = new(96);
    private PipelineAhead<ShaderInfo, PsoKey>? _ahead;

    public void PreparePipeline(in PipelineDesc desc)
    {
        _declared.Add(desc);
        Ask(desc);
    }

    // The scene pass's declared pipelines for its new samples.
    private void PrepareDeclared()
    {
        foreach (var desc in _declared)
            if (desc.Target.IsScene) Ask(desc);
    }

    private void Ask(in PipelineDesc desc)
    {
        if (_shaders[(int)desc.Shader] is not { } info) return;
        var depthOnly = desc.Target.Format == TextureFormat.Depth32F;
        var key = new PsoKey
        {
            Shader = desc.Shader,
            BlendMode = desc.Blend,
            NoColorWrite = desc.NoColorWrite,
            VertexLayout = desc.Vertex,
            VertexLayoutHash = desc.Vertex.GetHashCode(),
            InstanceLayout = desc.Instance,
            InstanceLayoutHash = desc.Instance.Stride != 0 ? desc.Instance.GetHashCode() : 0,
            Samples = desc.Target.IsScene ? _sceneSamples : desc.Target.Samples,
            ColorFormat = desc.Target.IsScene ? Metal.PixelFormatBGRA8Unorm : depthOnly ? Metal.PixelFormatInvalid : MapFormat(desc.Target.Format, out _, out _),
            DepthFormat = desc.Target.Depth ? Metal.PixelFormatDepth32Float : Metal.PixelFormatInvalid,
        };
        if (info.Pipelines.ContainsKey(key)) return;
        (_ahead ??= new((i, k) =>
        {
            var pool = Metal.PoolPush();     // a thread of ours has none
            try { return CreatePipeline(i, k); }
            finally { Metal.PoolPop(pool); }
        })).Ask(info, key);
    }

    private nint CreatePipeline(ShaderInfo info, in PsoKey key)
    {
        var instanced = key.InstanceLayout.Stride != 0;
        var vertexFunction = instanced && info.VertexInstanced != 0 ? info.VertexInstanced : info.Vertex;
        // A depth-only pass (shadow map): no colour target and no fragment stage, only the
        // shader's vertex stage writing depth.
        var depthOnly = key.ColorFormat == Metal.PixelFormatInvalid && key.DepthFormat != Metal.PixelFormatInvalid;

        var descriptor = Metal.NewRenderPipelineDescriptor();
        Metal.SetVertexFunction(descriptor, vertexFunction);
        if (!depthOnly)
            Metal.SetFragmentFunction(descriptor, info.Fragment);

        var vertices = Metal.NewVertexDescriptor();
        var attributes = key.VertexLayout.Attributes;
        for (var i = 0; attributes != null && i < attributes.Length; i++)
            Metal.SetVertexAttribute(vertices, attributes[i].Location, MapAttribute(attributes[i]), attributes[i].Offset, MeshBufferIndex);
        Metal.SetVertexLayout(vertices, MeshBufferIndex, key.VertexLayout.Stride, Metal.VertexStepFunctionPerVertex);
        if (instanced)
        {
            var instance = key.InstanceLayout.Attributes;
            for (var i = 0; instance != null && i < instance.Length; i++)
                Metal.SetVertexAttribute(vertices, instance[i].Location, MapAttribute(instance[i]), instance[i].Offset, InstanceBufferIndex);
            Metal.SetVertexLayout(vertices, InstanceBufferIndex, key.InstanceLayout.Stride, Metal.VertexStepFunctionPerInstance);
        }
        Metal.SetVertexDescriptor(descriptor, vertices);
        Metal.Release(vertices);

        if (!depthOnly)
        {
            var color = Metal.ColorAttachment(descriptor);
            Metal.SetPixelFormat(color, key.ColorFormat);
            ApplyBlend(color, key.BlendMode);
            if (key.NoColorWrite) Metal.SetWriteMask(color, 0);
        }
        if (key.DepthFormat != Metal.PixelFormatInvalid)
            Metal.SetDepthAttachmentPixelFormat(descriptor, key.DepthFormat);
        Metal.SetRasterSampleCount(descriptor, Math.Max(1, key.Samples));

        var pipeline = Metal.NewRenderPipelineState(_device, descriptor, out var said);
        Metal.Release(descriptor);
        if (pipeline == 0)
            Log.Error($"Metal: pipeline for shader '{info.Name}' ({key.BlendMode}, {key.Samples}x{(instanced ? ", instanced" : "")}) failed: {said}");
        return pipeline;
    }

    private static nuint MapAttribute(in VertexAttribute attr) => attr.Type switch
    {
        VertexAttribType.Float when attr.Components is >= 1 and <= 4 => Metal.VertexFormatFloat + (nuint)(attr.Components - 1),
        VertexAttribType.Int when attr.Components is >= 1 and <= 4 => Metal.VertexFormatInt + (nuint)(attr.Components - 1),
        VertexAttribType.UByte when attr.Components == 4 && attr.Normalized => Metal.VertexFormatUChar4Normalized,
        VertexAttribType.UByte when attr.Components == 4 => Metal.VertexFormatUChar4,
        _ => throw new NotSupportedException($"Vertex attribute type {attr.Type} with {attr.Components} components not supported"),
    };

    private static void ApplyBlend(nint attachment, BlendMode mode)
    {
        switch (mode)
        {
            case BlendMode.Alpha:
                Metal.SetBlend(attachment, Metal.BlendFactorSourceAlpha, Metal.BlendFactorOneMinusSourceAlpha,
                    Metal.BlendFactorOne, Metal.BlendFactorOneMinusSourceAlpha, Metal.BlendOperationAdd);
                break;
            case BlendMode.Additive:
                Metal.SetBlend(attachment, Metal.BlendFactorSourceAlpha, Metal.BlendFactorOne,
                    Metal.BlendFactorSourceAlpha, Metal.BlendFactorOne, Metal.BlendOperationAdd);
                break;
            case BlendMode.Multiply:
                Metal.SetBlend(attachment, Metal.BlendFactorDestinationColor, Metal.BlendFactorZero,
                    Metal.BlendFactorDestinationAlpha, Metal.BlendFactorZero, Metal.BlendOperationAdd);
                break;
            case BlendMode.Premultiplied:
                Metal.SetBlend(attachment, Metal.BlendFactorOne, Metal.BlendFactorOneMinusSourceAlpha,
                    Metal.BlendFactorOne, Metal.BlendFactorOneMinusSourceAlpha, Metal.BlendOperationAdd);
                break;
            case BlendMode.Max:
                Metal.SetBlend(attachment, Metal.BlendFactorOne, Metal.BlendFactorOne,
                    Metal.BlendFactorOne, Metal.BlendFactorOne, Metal.BlendOperationMax);
                break;
            case BlendMode.MaxAddAlpha:
                Metal.SetBlend(attachment, Metal.BlendFactorOne, Metal.BlendFactorOne,
                    Metal.BlendFactorOne, Metal.BlendFactorOne, Metal.BlendOperationMax, Metal.BlendOperationAdd);
                break;
        }
    }
}
