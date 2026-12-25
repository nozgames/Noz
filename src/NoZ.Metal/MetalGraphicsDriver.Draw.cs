//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Metal;

public unsafe partial class MetalGraphicsDriver
{
    private const int UniformAlignment = 256;

    private CachedState _state;
    private int _currentGlobalsIndex = -1;
    private readonly Dictionary<string, UniformSlot> _uniformData = new();
    // Bumped whenever a frame slot's ring starts over: a uniform's copy in the ring is good
    // until then.
    private long _uniformEpoch;

    // A named uniform (SetUniform) and where its bytes are in this frame's ring, so every draw
    // that binds it while it is unchanged reads the one copy (and the encoder is only told
    // again when it changes): it was staged and bound again on every draw whose bindings changed.
    private sealed class UniformSlot
    {
        public byte[] Data = [];
        public long Epoch = -1;
        public nint Buffer;
        public int Offset;
    }
    private readonly int[] _zeroUniformEnd = new int[FrameCount];      // ZeroUniform's offset + 1 per frame slot (0: none yet)

    // The encoder of the pass being drawn, and what has been set on it (sent again only when
    // it changes; a new encoder starts from nothing).
    private nint _encoder;
    private nint _appliedPipeline;
    private nint _appliedDepthState;
    private readonly nint[] _appliedTextures = new nint[MaxBindings];
    private readonly nint[] _appliedSamplers = new nint[MaxBindings];
    private readonly nint[] _appliedUniformBuffers = new nint[MaxNamedUniforms];
    private readonly int[] _appliedUniformOffsets = new int[MaxNamedUniforms];
    private bool _appliedGlobalsBuffer;
    private bool _appliedScissorValid;
    private Metal.ScissorRect _appliedScissor;

    private struct CachedState
    {
        public nuint BoundShader;
        public BlendMode BlendMode;
        public DepthMode DepthMode;
        public bool NoColorWrite;
        public TextureFilter TextureFilter;
        public nuint BoundMesh;
        public nuint BoundInstanceStream;
        public fixed ulong BoundTextures[MaxTextureSlots];
        public fixed byte TextureFilters[MaxTextureSlots];
        public bool PipelineDirty;
        public bool BindingsDirty;
        public bool GlobalsDirty;
        public bool BuffersDirty;
        public RectInt Viewport;
        public bool ScissorEnabled;
        public RectInt Scissor;
        public bool InPass;
        public int PassSamples;
        public nuint PassColorFormat;
        public nuint PassDepthFormat;
        public int PassWidth;
        public int PassHeight;
        public nuint PassRenderTexture;
    }

    // What the pass draws into, to begin its encoder again after CopyPassDepth.
    private struct PassTargets
    {
        public nint Color;
        public nint ColorResolve;
        public nuint ColorStore;
        public nint Depth;
        public nint DepthResolve;
        public nuint DepthStore;
        // What the attachments keep when the pass is over for the frame (EndPasses, EndFrame):
        // the resolve alone where there is one, nothing of a depth that nothing reads after.
        public nuint FinalColorStore;
        public nuint FinalDepthStore;
    }

    // How an encoder made with Metal.StoreActionUnknown ends (EndPassEncoder).
    private enum EncoderEnd
    {
        Continue,   // a break mid-pass (CopyPassDepth, split timing): everything kept (and resolved, Metal's rule)
        Suspend,    // the pass ended and another began: it could be resumed, so as before (kept and resolved)
        Final,      // the pass is over for the frame: resolved, the rest dropped
    }

    // Store actions decided as an encoder ends rather than as it begins (Metal.StoreActionUnknown):
    // a pass that ends for good keeps only its resolve, so on Apple's tile GPUs the multisampled
    // colour and the depth never leave the tile. Off (diag `metal {"lazyStore":false}`) is the old way.
    public bool LazyStore { get; set; } = true;
    private bool _encoderLazy;
    // A pass ended (EndScenePass, EndRenderTexturePass) whose encoder is still open: a resume of it
    // goes on in the same encoder; anything else ends it first.
    private bool _pendingEnd;
    private bool _pendingScene;
    private nuint _pendingTarget;

    private PassTargets _pass;

    public void SetBlendMode(BlendMode mode)
    {
        if (_state.BlendMode == mode)
            return;
        _state.BlendMode = mode;
        _state.PipelineDirty = true;
    }

    public void SetDepthMode(DepthMode mode, bool colorWrite)
    {
        if (_state.DepthMode == mode && _state.NoColorWrite == !colorWrite)
            return;
        _state.DepthMode = mode;
        _state.NoColorWrite = !colorWrite;
        _state.PipelineDirty = true;
    }

    public void SetTextureFilter(TextureFilter filter)
    {
        if (_state.TextureFilter == filter)
            return;
        _state.TextureFilter = filter;
        _state.BindingsDirty = true;
    }

    public void SetUniform(string name, ReadOnlySpan<byte> data)
    {
        if (!_uniformData.TryGetValue(name, out var slot))
        {
            slot = new UniformSlot();
            _uniformData[name] = slot;
        }
        if (slot.Data.Length != data.Length)
            slot.Data = new byte[data.Length];
        data.CopyTo(slot.Data);
        slot.Epoch = -1;
        _state.BindingsDirty = true;
    }

    // A uniform nothing set reads zero all through its struct, as on D3D12: bound to a short
    // block the shader reads on into the rest of the ring. One zeroed block a frame in the ring.
    private const int ZeroUniformBytes = 65536;

    private bool ZeroUniform(out nint buffer, out int offset)
    {
        ref var cached = ref _zeroUniformEnd[_frame];
        buffer = _rings[_frame].Buffer;
        offset = cached - 1;
        if (cached > 0)
            return true;
        var cpu = Stage(ZeroUniformBytes, UniformAlignment, out buffer, out offset, out var own);
        if (own)
        {
            Metal.Release(buffer);
            return false;
        }
        new Span<byte>(cpu, ZeroUniformBytes).Clear();
        cached = offset + 1;
        return true;
    }

    public void SetGlobalsCount(int count)
    {
        if (count < 0 || count > _maxGlobals)
            throw new InvalidOperationException(
                $"Metal global snapshot budget exhausted ({_maxGlobals}). " +
                $"Increase {nameof(GraphicsConfig)}.{nameof(GraphicsConfig.MaxGlobalSnapshots)}.");
    }

    public void SetGlobals(int index, ReadOnlySpan<byte> data)
    {
        if (index < 0 || index >= _maxGlobals || _globalsMapped[_frame] == null)
            return;
        if (data.Length > GlobalsSlotSize)
            throw new ArgumentException($"A globals snapshot is at most {GlobalsSlotSize} bytes.", nameof(data));
        // The rest of the slot is zeroed, as on D3D12: a shader may read past the parameters given.
        var dst = new Span<byte>(_globalsMapped[_frame] + index * GlobalsSlotSize, GlobalsSlotSize);
        data.CopyTo(dst);
        dst[data.Length..].Clear();
    }

    public void BindGlobals(int index)
    {
        if (_currentGlobalsIndex == index)
            return;
        _currentGlobalsIndex = index;
        _state.GlobalsDirty = true;
    }

    public void BindInstanceStream(nuint stream)
    {
        if (_state.BoundInstanceStream == stream)
            return;
        _state.BoundInstanceStream = stream;
        _state.PipelineDirty = true;
        _state.BuffersDirty = true;
    }

    public void DrawElements(int firstIndex, int indexCount, int baseVertex = 0)
        => DrawIndexed(firstIndex, indexCount, baseVertex, 1, 0);

    public void DrawElementsInstanced(int firstIndex, int indexCount, int instanceCount, int firstInstance)
        => DrawIndexed(firstIndex, indexCount, 0, instanceCount, firstInstance);

    private void DrawIndexed(int firstIndex, int indexCount, int baseVertex, int instanceCount, int firstInstance)
    {
        if (!_state.InPass)
            throw new InvalidOperationException("DrawElements called outside of render pass");

        var shader = _shaders[(int)_state.BoundShader];
        if (shader == null || _state.BoundMesh == 0 || _encoder == 0 || indexCount <= 0 || instanceCount <= 0)
        {
            _stats.DroppedUnbound++;
            return;
        }
        ref var mesh = ref _meshes[(int)_state.BoundMesh];
        if (mesh.Index == 0)
        {
            _stats.DroppedUnbound++;
            return;
        }

        // An empty scissor would let nothing through: the draw is dropped, not submitted.
        if (!ApplyScissor())
        {
            _stats.DroppedScissor++;
            return;
        }

        if (_state.PipelineDirty)
        {
            var pipeline = GetOrCreatePipeline(shader);
            if (pipeline == 0)
            {
                _stats.DroppedPipeline++;
                return;
            }
            if (pipeline != _appliedPipeline)
            {
                Metal.SetRenderPipelineState(_encoder, pipeline);
                _appliedPipeline = pipeline;
            }
            var depthState = DepthStateFor(shader.Flags, _state.DepthMode);
            if (depthState != _appliedDepthState)
            {
                Metal.SetDepthStencilState(_encoder, depthState);
                _appliedDepthState = depthState;
            }
            _state.PipelineDirty = false;
        }

        if (_state.BuffersDirty)
        {
            Metal.SetVertexBuffer(_encoder, mesh.Vertex, 0, MeshBufferIndex);
            if (_state.BoundInstanceStream != 0)
                Metal.SetVertexBuffer(_encoder, _meshes[(int)_state.BoundInstanceStream].Vertex, 0, InstanceBufferIndex);
            _state.BuffersDirty = false;
        }

        if (_state.GlobalsDirty)
        {
            if (_currentGlobalsIndex >= 0 && _currentGlobalsIndex < _maxGlobals)
            {
                var offset = _currentGlobalsIndex * GlobalsSlotSize;
                if (!_appliedGlobalsBuffer)
                {
                    Metal.SetVertexBuffer(_encoder, _globalsBuffers[_frame], offset, 0);
                    Metal.SetFragmentBuffer(_encoder, _globalsBuffers[_frame], offset, 0);
                    _appliedGlobalsBuffer = true;
                }
                else
                {
                    Metal.SetVertexBufferOffset(_encoder, offset, 0);
                    Metal.SetFragmentBufferOffset(_encoder, offset, 0);
                }
            }
            _state.GlobalsDirty = false;
        }

        if (_state.BindingsDirty)
        {
            ApplyBindings(shader);
            _state.BindingsDirty = false;
        }

        _stats.Draws++;
        shader.Draws++;
        EncoderDraw();
        var wide = mesh.IndexFormat == MeshIndexFormat.UInt32;
        Metal.DrawIndexed(_encoder, indexCount, wide ? Metal.IndexTypeUInt32 : Metal.IndexTypeUInt16, mesh.Index,
            firstIndex * (wide ? 4 : 2), instanceCount, baseVertex, firstInstance);
    }

    private void ApplyBindings(ShaderInfo shader)
    {
        var plan = shader.Plan;
        for (var i = 0; i < plan.Length; i++)
        {
            ref readonly var entry = ref plan[i];
            switch (entry.Kind)
            {
                case PlanKind.Texture2D:
                case PlanKind.TextureArray:
                case PlanKind.TextureDepth:
                {
                    var handle = entry.Slot >= 0 ? (int)_state.BoundTextures[entry.Slot] : 0;
                    nint texture;
                    if (handle != 0 && _textures[handle].Texture != 0)
                        texture = entry.Kind == PlanKind.TextureArray ? _textures[handle].ViewArray : _textures[handle].View2D;
                    else
                        texture = entry.Kind switch
                        {
                            PlanKind.TextureArray => _whiteArray,
                            PlanKind.TextureDepth => _depthWhite,
                            _ => _white,
                        };
                    if (_appliedTextures[entry.Binding] != texture)
                    {
                        Metal.SetVertexTexture(_encoder, texture, entry.Binding);
                        Metal.SetFragmentTexture(_encoder, texture, entry.Binding);
                        _appliedTextures[entry.Binding] = texture;
                    }
                    break;
                }

                case PlanKind.Sampler:
                case PlanKind.SamplerComparison:
                {
                    nint sampler;
                    if (entry.Kind == PlanKind.SamplerComparison)
                        sampler = _samplerComparison;
                    else
                    {
                        var filter = entry.Slot >= 0 ? (TextureFilter)_state.TextureFilters[entry.Slot] : TextureFilter.Point;
                        sampler = filter == TextureFilter.Point ? _samplerPoint : _samplerLinear;
                    }
                    if (_appliedSamplers[entry.Binding] != sampler)
                    {
                        Metal.SetVertexSamplerState(_encoder, sampler, entry.Binding);
                        Metal.SetFragmentSamplerState(_encoder, sampler, entry.Binding);
                        _appliedSamplers[entry.Binding] = sampler;
                    }
                    break;
                }

                case PlanKind.Uniform:
                {
                    var slots = shader.UniformSlots;
                    var slot = slots[entry.UniformIndex];
                    if (slot == null && _uniformData.TryGetValue(shader.Uniforms[entry.UniformIndex], out slot))
                        slots[entry.UniformIndex] = slot;   // slots live as long as the driver
                    nint buffer;
                    int offset;
                    var own = false;
                    if (slot == null && ZeroUniform(out buffer, out offset))
                    {
                    }
                    else if (slot != null && slot.Epoch == _uniformEpoch)
                    {
                        buffer = slot.Buffer;
                        offset = slot.Offset;
                    }
                    else
                    {
                        var data = slot?.Data ?? [];
                        var size = Math.Max(16, data.Length);
                        var cpu = Stage(size, UniformAlignment, out buffer, out offset, out own);
                        new Span<byte>(cpu, size).Clear();
                        data.CopyTo(new Span<byte>(cpu, data.Length));
                        if (!own && slot != null)
                        {
                            slot.Buffer = buffer;
                            slot.Offset = offset;
                            slot.Epoch = _uniformEpoch;
                        }
                    }
                    var index = FirstUniformBuffer + entry.UniformIndex;
                    if (own || _appliedUniformBuffers[entry.UniformIndex] != buffer || _appliedUniformOffsets[entry.UniformIndex] != offset)
                    {
                        Metal.SetVertexBuffer(_encoder, buffer, offset, index);
                        Metal.SetFragmentBuffer(_encoder, buffer, offset, index);
                        _appliedUniformBuffers[entry.UniformIndex] = own ? 0 : buffer;
                        _appliedUniformOffsets[entry.UniformIndex] = offset;
                    }
                    if (own) Metal.Release(buffer);
                    break;
                }
            }
        }
    }

    // The engine's scissor is measured from the bottom of the viewport; Metal's from the top.
    // False when the scissor leaves nothing of the viewport to draw into.
    private bool ApplyScissor()
    {
        int left, top, right, bottom;
        if (_state.ScissorEnabled)
        {
            var vw = _state.Viewport.Width;
            var vh = _state.Viewport.Height;
            var t = vh - _state.Scissor.Y - _state.Scissor.Height;
            var l = _state.Scissor.X;
            left = Math.Max(l, 0);
            top = Math.Max(t, 0);
            right = Math.Min(l + _state.Scissor.Width, vw);
            bottom = Math.Min(t + _state.Scissor.Height, vh);
        }
        else
        {
            left = 0;
            top = 0;
            right = _state.PassWidth;
            bottom = _state.PassHeight;
        }
        // Metal refuses a scissor past the pass's targets.
        right = Math.Min(right, _state.PassWidth);
        bottom = Math.Min(bottom, _state.PassHeight);
        if (right <= left || bottom <= top)
            return false;

        var rect = new Metal.ScissorRect { X = (nuint)left, Y = (nuint)top, Width = (nuint)(right - left), Height = (nuint)(bottom - top) };
        if (_appliedScissorValid && rect.X == _appliedScissor.X && rect.Y == _appliedScissor.Y &&
            rect.Width == _appliedScissor.Width && rect.Height == _appliedScissor.Height)
            return true;
        _appliedScissor = rect;
        _appliedScissorValid = true;
        Metal.SetScissorRect(_encoder, rect);
        return true;
    }

    // ------------------------------------------------------------ depth states

    // Reversed-Z: nearer passes GreaterEqual, or Greater (ShaderFlags.DepthLess); written
    // unless ShaderFlags.DepthReadOnly; no test at all without ShaderFlags.Depth or where the
    // pass has no depth. The draw's DepthMode over that: ReadOnly keeps the test without
    // writing; Behind passes only behind what is there (Less), without writing.
    private nint _depthOff;
    private nint _depthBehind;
    private readonly nint[] _depthStates = new nint[4];

    private nint DepthStateFor(ShaderFlags flags, DepthMode mode)
    {
        if (_state.PassDepthFormat == Metal.PixelFormatInvalid)
            return _depthOff;
        if (mode == DepthMode.Visible)
            return _depthStates[1];
        if (mode == DepthMode.Behind)
            return _depthBehind;
        if ((flags & ShaderFlags.Depth) == 0)
            return _depthOff;
        var readOnly = (flags & ShaderFlags.DepthReadOnly) != 0 || mode == DepthMode.ReadOnly;
        var index = ((flags & ShaderFlags.DepthLess) != 0 ? 2 : 0) + (readOnly ? 1 : 0);
        return _depthStates[index];
    }

    private void CreateDepthStates()
    {
        _depthOff = MakeDepthState(Metal.CompareFunctionAlways, false);
        _depthBehind = MakeDepthState(Metal.CompareFunctionLess, false);
        _depthStates[0] = MakeDepthState(Metal.CompareFunctionGreaterEqual, true);
        _depthStates[1] = MakeDepthState(Metal.CompareFunctionGreaterEqual, false);
        _depthStates[2] = MakeDepthState(Metal.CompareFunctionGreater, true);
        _depthStates[3] = MakeDepthState(Metal.CompareFunctionGreater, false);
    }

    private nint MakeDepthState(nuint compare, bool write)
    {
        var descriptor = Metal.NewDepthStencilDescriptor(compare, write);
        var state = Metal.NewDepthStencilState(_device, descriptor);
        Metal.Release(descriptor);
        return state;
    }

    private void ReleaseDepthStates()
    {
        Release(ref _depthOff);
        Release(ref _depthBehind);
        for (var i = 0; i < _depthStates.Length; i++)
            Release(ref _depthStates[i]);
    }

    // ------------------------------------------------------------ passes

    // A pass starts from nothing bound: everything is set again by the draws that follow.
    private void StartPass(int width, int height, int samples, nuint colorFormat, nuint depthFormat, nuint renderTexture)
    {
        _state = default;
        _state.InPass = true;
        _state.PassWidth = width;
        _state.PassHeight = height;
        _state.PassSamples = samples;
        _state.PassColorFormat = colorFormat;
        _state.PassDepthFormat = depthFormat;
        _state.PassRenderTexture = renderTexture;
        _state.Viewport = new RectInt(0, 0, width, height);
        _currentGlobalsIndex = -1;
    }

    // An encoder on the pass's targets: cleared, or (a resumed pass, after CopyPassDepth) drawn
    // on over what they hold.
    private void OpenEncoder(bool clear, Color clearColor, nint label, byte section)
    {
        var lazy = LazyStore;
        var descriptor = Metal.NewRenderPassDescriptor();
        if (_pass.Color != 0)
        {
            var color = Metal.ColorAttachment(descriptor);
            Metal.SetAttachment(color, _pass.Color, _pass.ColorResolve, clear ? Metal.LoadActionClear : Metal.LoadActionLoad,
                lazy ? Metal.StoreActionUnknown : _pass.ColorStore);
            if (clear)
                Metal.SetClearColor(color, new Metal.ClearColor { Red = clearColor.R, Green = clearColor.G, Blue = clearColor.B, Alpha = clearColor.A });
        }
        if (_pass.Depth != 0)
        {
            var depth = Metal.DepthAttachment(descriptor);
            Metal.SetAttachment(depth, _pass.Depth, _pass.DepthResolve, clear ? Metal.LoadActionClear : Metal.LoadActionLoad,
                lazy ? Metal.StoreActionUnknown : _pass.DepthStore);
            if (_pass.DepthResolve != 0)
                Metal.SetDepthResolveFilter(depth, Metal.DepthResolveFilterMax);
            if (clear)
                Metal.SetClearDepth(depth, 0.0);
        }
        TimeRenderPass(descriptor, section);
        _passSection = section;
        _encoder = Metal.NewRenderCommandEncoder(_frameCb, descriptor);
        Metal.Release(descriptor);
        Metal.SetKeptLabel(_encoder, label);
        _encoderLazy = lazy;

        _appliedPipeline = 0;
        _appliedDepthState = 0;
        _appliedGlobalsBuffer = false;
        _appliedScissorValid = false;
        Array.Clear(_appliedTextures);
        Array.Clear(_appliedSamplers);
        Array.Clear(_appliedUniformBuffers);
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.BuffersDirty = true;
        _state.GlobalsDirty = true;
        Metal.SetCullMode(_encoder, Metal.CullModeNone);
        ApplyViewport();
    }

    // A pass's encoder ends: with StoreActionUnknown, what its attachments keep is said now.
    private void EndPassEncoder(EncoderEnd end)
    {
        if (_encoderLazy)
        {
            // An attachment with a resolve texture must resolve whenever it stores (Metal's
            // rule for a deferred store action), so a break resolves too, as before.
            if (_pass.Color != 0)
                Metal.SetColorStoreAction(_encoder, end switch
                {
                    EncoderEnd.Continue => _pass.ColorResolve != 0 ? Metal.StoreActionStoreAndMultisampleResolve : Metal.StoreActionStore,
                    EncoderEnd.Suspend => _pass.ColorStore,
                    _ => _pass.FinalColorStore,
                });
            if (_pass.Depth != 0)
                Metal.SetDepthStoreAction(_encoder, end switch
                {
                    EncoderEnd.Continue => _pass.DepthResolve != 0 ? Metal.StoreActionStoreAndMultisampleResolve : Metal.StoreActionStore,
                    EncoderEnd.Suspend => _pass.DepthStore,
                    _ => _pass.FinalDepthStore,
                });
        }
        EndEncoder();
    }

    private void EndEncoder()
    {
        Metal.EndEncoding(_encoder);
        Release(ref _encoder);
        _encoderLazy = false;
        EncoderEnded();
    }

    // A pass's end: its encoder is left open while it may still be resumed.
    private void EndPassOrKeep(bool scene)
    {
        if (_encoder == 0)
            return;
        if (!_encoderLazy)
        {
            EndEncoder();
            return;
        }
        _pendingEnd = true;
        _pendingScene = scene;
        _pendingTarget = _state.PassRenderTexture;
    }

    // An ended pass's encoder, if still open, ends now.
    private void FlushPendingPass(EncoderEnd end)
    {
        if (!_pendingEnd)
            return;
        _pendingEnd = false;
        if (_encoder != 0)
            EndPassEncoder(end);
    }

    // A resume of the pass whose encoder is still open: the same encoder goes on (its bindings
    // stand; the pass state is new, so the next draw sets what it needs again).
    private bool ResumePending(bool scene, nuint renderTexture, int width, int height, int samples, nuint colorFormat, nuint depthFormat)
    {
        if (!_pendingEnd || _encoder == 0 || _pendingScene != scene || _pendingTarget != renderTexture)
            return false;
        _pendingEnd = false;
        StartPass(width, height, samples, colorFormat, depthFormat, renderTexture);
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.BuffersDirty = true;
        _state.GlobalsDirty = true;
        ApplyViewport();
        return true;
    }

    public void EndPasses() => FlushPendingPass(EncoderEnd.Final);

    // The pass's encoder again after a break (CopyPassDepth, split timing): its targets loaded,
    // the viewport and scissor as they were.
    private void ReopenEncoder(byte section)
    {
        var viewport = _state.Viewport;
        var scissorEnabled = _state.ScissorEnabled;
        var scissor = _state.Scissor;
        OpenEncoder(false, default, _state.PassRenderTexture == 0 ? _labelScene : _labelTexturePass, section);
        _state.Viewport = viewport;
        _state.ScissorEnabled = scissorEnabled;
        _state.Scissor = scissor;
        ApplyViewport();
    }

    private void BeginScene(Color clearColor, bool clear)
    {
        if (_state.InPass)
            throw new InvalidOperationException("BeginScenePass called while already in a render pass");

        if (!clear && ResumePending(true, 0, _surfaceWidth, _surfaceHeight, _sceneSamples, Metal.PixelFormatBGRA8Unorm, Metal.PixelFormatDepth32Float))
            return;
        FlushPendingPass(EncoderEnd.Suspend);

        var target = SceneTarget();
        EnsureSceneTargets();
        // Multisampled: into the scene's MSAA target, resolved into the drawable as the pass's
        // encoder ends (a resumed pass draws on over what the MSAA target holds).
        _pass = default;
        if (_sceneMsaa != 0)
        {
            _pass.Color = _sceneMsaa;
            _pass.ColorResolve = target;
            _pass.ColorStore = Metal.StoreActionStoreAndMultisampleResolve;
            _pass.FinalColorStore = Metal.StoreActionMultisampleResolve;
        }
        else
        {
            _pass.Color = target;
            _pass.ColorStore = Metal.StoreActionStore;
            _pass.FinalColorStore = Metal.StoreActionStore;
        }
        _pass.Depth = _sceneDepth;
        _pass.DepthStore = Metal.StoreActionStore;
        _pass.FinalDepthStore = Metal.StoreActionDontCare;     // read only by a resume or a CopyPassDepth

        StartPass(_surfaceWidth, _surfaceHeight, _sceneSamples, Metal.PixelFormatBGRA8Unorm, Metal.PixelFormatDepth32Float, 0);
        OpenEncoder(clear, clearColor, _labelScene, clear ? (byte)FrameProfiler.SectionScene : _sceneSection);
    }

    public void BeginScenePass(Color clearColor) => BeginScene(clearColor, true);
    public void ResumeScenePass() => BeginScene(default, false);

    public void EndScenePass()
    {
        if (!_state.InPass)
            throw new InvalidOperationException("EndScenePass called without matching BeginScenePass");
        _state.InPass = false;
        EndPassOrKeep(true);
    }

    private void BeginTexturePass(nuint renderTexture, Color clearColor, bool clear)
    {
        if (_state.InPass)
            throw new InvalidOperationException("Already in a render pass");

        ref var tex = ref _textures[(int)renderTexture];
        ref var rt = ref _renderTextures[tex.RenderTextureSlot];

        if (!clear && ResumePending(false, renderTexture, rt.Width, rt.Height, rt.DepthOnly ? 1 : rt.SampleCount,
                rt.DepthOnly ? Metal.PixelFormatInvalid : rt.Format,
                rt.DepthOnly || rt.HasDepth ? Metal.PixelFormatDepth32Float : Metal.PixelFormatInvalid))
            return;
        FlushPendingPass(EncoderEnd.Suspend);

        _pass = default;
        if (rt.DepthOnly)
        {
            // Depth alone: no colour target, and pipelines made for the pass run no fragment stage.
            _pass.Depth = tex.Texture;
            _pass.DepthStore = Metal.StoreActionStore;
            _pass.FinalDepthStore = Metal.StoreActionStore;
            StartPass(rt.Width, rt.Height, 1, Metal.PixelFormatInvalid, Metal.PixelFormatDepth32Float, renderTexture);
            OpenEncoder(clear, default, _labelTexturePass, (byte)FrameProfiler.SectionPass);
            return;
        }

        if (rt.SampleCount > 1)
        {
            _pass.Color = rt.Msaa;
            _pass.ColorResolve = tex.Texture;
            _pass.ColorStore = Metal.StoreActionStoreAndMultisampleResolve;
            _pass.FinalColorStore = Metal.StoreActionMultisampleResolve;
        }
        else
        {
            _pass.Color = tex.Texture;
            _pass.ColorStore = Metal.StoreActionStore;
            _pass.FinalColorStore = Metal.StoreActionStore;
        }

        if (rt.HasDepth)
        {
            _pass.Depth = rt.Depth;
            if (rt.SampleCount > 1)
            {
                // Each pixel's nearest sample (the largest, reversed-Z) into the depth texture
                // shaders sample, as Direct3D 12's depth_resolve.
                _pass.DepthResolve = _textures[(int)rt.DepthTextureHandle].Texture;
                _pass.DepthStore = Metal.StoreActionStoreAndMultisampleResolve;
                _pass.FinalDepthStore = _pass.DepthResolve != 0 ? Metal.StoreActionMultisampleResolve : Metal.StoreActionDontCare;
            }
            else
            {
                _pass.DepthStore = Metal.StoreActionStore;
                _pass.FinalDepthStore = Metal.StoreActionStore;     // the depth texture shaders may sample
            }
        }

        StartPass(rt.Width, rt.Height, rt.SampleCount, rt.Format, rt.HasDepth ? Metal.PixelFormatDepth32Float : Metal.PixelFormatInvalid, renderTexture);
        OpenEncoder(clear, clearColor, _labelTexturePass, (byte)FrameProfiler.SectionPass);
    }

    public void BeginRenderTexturePass(nuint renderTexture, Color clearColor) => BeginTexturePass(renderTexture, clearColor, true);
    public void ResumeRenderTexturePass(nuint renderTexture) => BeginTexturePass(renderTexture, default, false);

    public void EndRenderTexturePass()
    {
        if (!_state.InPass || _state.PassRenderTexture == 0)
            throw new InvalidOperationException("Not in a render pass");
        _state.InPass = false;
        EndPassOrKeep(false);
    }

    // ------------------------------------------------------------ scene targets

    private int _sceneSamples = 1;
    private int _sceneSamplesRequest = 1;
    private nint _sceneMsaa;
    private nint _sceneDepth;
    private int _sceneTargetWidth;
    private int _sceneTargetHeight;
    private nint _sceneFallback;

    public int SceneSampleCount => _sceneSamples;
    public void SetSceneSampleCount(int samples) => _sceneSamplesRequest = Math.Max(1, samples);

    private int SupportedSamples(int samples)
    {
        while (samples > 1 && !Metal.SupportsTextureSampleCount(_device, samples))
            samples /= 2;
        return Math.Max(1, samples);
    }

    private int SupportedSceneSamples(int samples) => SupportedSamples(samples);

    // A changed sample count (SetSceneSampleCount), taken as a frame begins.
    private void ApplySceneSamples()
    {
        var samples = SupportedSceneSamples(_sceneSamplesRequest);
        if (samples == _sceneSamples)
            return;
        _sceneSamples = samples;
        ReleaseSceneTargets();
        PrepareDeclared();
        Log.Info(samples > 1 ? $"Metal: scene {samples}x MSAA" : "Metal: scene without MSAA");
    }

    private void EnsureSceneTargets()
    {
        if (_sceneDepth != 0 && _sceneTargetWidth == _surfaceWidth && _sceneTargetHeight == _surfaceHeight)
            return;
        ReleaseSceneTargets();
        _sceneTargetWidth = _surfaceWidth;
        _sceneTargetHeight = _surfaceHeight;
        if (_sceneSamples > 1)
            _sceneMsaa = NewTexture2D(Metal.TextureType2D, Metal.PixelFormatBGRA8Unorm, _surfaceWidth, _surfaceHeight, 1, _sceneSamples, Metal.TextureUsageRenderTarget);
        _sceneDepth = NewTexture2D(Metal.TextureType2D, Metal.PixelFormatDepth32Float, _surfaceWidth, _surfaceHeight, 1, _sceneSamples, Metal.TextureUsageRenderTarget);
    }

    private void ReleaseSceneTargets()
    {
        Release(ref _sceneMsaa);
        Release(ref _sceneDepth);
        _sceneTargetWidth = _sceneTargetHeight = 0;
    }

    // The colour the scene pass ends in: this frame's drawable, asked for once a frame, or
    // (no window, or none to give: a hidden or locked screen) a texture of the driver's own.
    private bool _drawableMissing = true;

    private nint SceneTarget()
    {
        if (!_drawableAsked)
        {
            _drawableAsked = true;
            if (_layer != 0)
            {
                // Blocks while the display holds every drawable (vsync): a wait, timed.
                var acquireStart = FrameProfiler.BeginWait(out var acquireCycles);
                _drawable = Metal.NextDrawable(_layer);
                FrameProfiler.EndWait(DriverStage.Acquire, acquireStart, acquireCycles);
                // Said when it changes (constant text: nothing is formatted in a frame).
                if ((_drawable == 0) != _drawableMissing)
                {
                    _drawableMissing = _drawable == 0;
                    if (_drawableMissing)
                        Log.Warning("Metal: the window gave no drawable (hidden, or the screen is locked): frames are drawn offscreen");
                    else
                        Log.Info("Metal: drawing to the window");
                }
            }
        }
        if (_drawable != 0)
        {
            var texture = Metal.DrawableTexture(_drawable);
            if (texture != 0)
                return texture;
        }
        if (_sceneFallback == 0)
            _sceneFallback = NewTexture2D(Metal.TextureType2D, Metal.PixelFormatBGRA8Unorm, _surfaceWidth, _surfaceHeight, 1, 1,
                Metal.TextureUsageRenderTarget | Metal.TextureUsageShaderRead);
        return _sceneFallback;
    }

    // ------------------------------------------------------------ the depth drawn so far

    // CopyPassDepth's target: one texture handle for the whole run (bound like any texture),
    // its texture made again when a pass of another size asks for a copy.
    private nuint _depthCopyHandle;

    public nuint PassDepthCopyTexture => _depthCopyHandle;

    // Mid-pass: the depth drawn so far in the current pass (the scene, or a render texture with
    // depth) into PassDepthCopyTexture, single-sampled: a copy, or, multisampled, each pixel's
    // nearest sample (the depth attachment's resolve, filter Max). The pass's encoder ends, the
    // copy is made, and a new encoder goes on drawing into the same targets (the next draw sets
    // its pipeline and bindings again). Draws that sample the copy can't also test against the
    // depth they read, so decals (Decals3D) draw without a depth test.
    public void CopyPassDepth()
    {
        if (!_state.InPass || _encoder == 0 || _pass.Depth == 0 || _state.PassColorFormat == Metal.PixelFormatInvalid
            || !EnsureDepthCopy(_state.PassWidth, _state.PassHeight))
        {
            _stats.DepthCopiesSkipped++;
            return;
        }
        _stats.DepthCopies++;

        var copy = _textures[(int)_depthCopyHandle].Texture;
        EndPassEncoder(EncoderEnd.Continue);

        if (_state.PassSamples > 1)
        {
            // A pass that draws nothing: it loads the multisampled depth, keeps it, and resolves it.
            var descriptor = Metal.NewRenderPassDescriptor();
            var depth = Metal.DepthAttachment(descriptor);
            Metal.SetAttachment(depth, _pass.Depth, copy, Metal.LoadActionLoad, Metal.StoreActionStoreAndMultisampleResolve);
            Metal.SetDepthResolveFilter(depth, Metal.DepthResolveFilterMax);
            TimeRenderPass(descriptor, FrameProfiler.SectionDepthCopy);
            var encoder = Metal.NewRenderCommandEncoder(_frameCb, descriptor);
            Metal.Release(descriptor);
            Metal.SetKeptLabel(encoder, _labelDepthCopy);
            Metal.EndEncoding(encoder);
            Metal.Release(encoder);
            EncoderEnded();
        }
        else
        {
            var blit = NewFrameBlitEncoder(FrameProfiler.SectionDepthCopy);
            Metal.SetKeptLabel(blit, _labelDepthCopy);
            Metal.CopyTexture(blit, _pass.Depth, copy);
            Metal.EndEncoding(blit);
            Metal.Release(blit);
            EncoderEnded();
        }

        ReopenEncoder(_passSection);
    }

    private bool EnsureDepthCopy(int width, int height)
    {
        if (_depthCopyHandle == 0 || width <= 0 || height <= 0)
            return false;
        ref var tex = ref _textures[(int)_depthCopyHandle];
        if (tex.Texture != 0 && tex.Width == width && tex.Height == height)
            return true;
        ReleaseTexture(ref tex);
        tex.BytesPerPixel = 4;
        tex.SourceBpp = 4;
        MakeTexture(ref tex, Metal.PixelFormatDepth32Float, width, height, 1, Metal.TextureUsageShaderRead | Metal.TextureUsageRenderTarget);
        FrameProfiler.Note(FrameCounter.Texture, "depth copy");
        return true;
    }
}
