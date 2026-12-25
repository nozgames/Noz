//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

public unsafe partial class D3D12GraphicsDriver
{
    // Globals: mat4 (64) + float (4) + padding (12) = 80 bytes, then a caller's draw
    // parameters. Each snapshot has a slot in the frame's globals buffer, on the boundary a
    // root CBV needs.
    private const int GlobalsSlotSize = 768;

    private CachedState _state;
    private int _maxGlobals;
    private int _currentGlobalsIndex = -1;
    private readonly Dictionary<string, UniformSlot> _uniformData = new();
    // Bumped whenever a frame's upload ring starts over: a uniform's copy in the ring is good
    // until then.
    private long _uniformEpoch;

    // A named uniform (SetUniform) and where its bytes are in this frame's upload ring, so
    // every draw that binds it while it is unchanged reads the one copy: it was copied (and its
    // cbuffer cleared) into the ring again on every draw whose bindings changed.
    private sealed class UniformSlot
    {
        public byte[] Data = [];
        public long Epoch = -1;
        public ulong Address;
    }
    private readonly ulong[] _zeroUniform = new ulong[FrameCount];      // ZeroUniform, per frame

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
        public fixed uint Bindings[MaxBindingConstants];
        public bool PipelineDirty;
        public bool BindingsDirty;
        public bool GlobalsDirty;
        public bool BuffersDirty;
        public RectInt Viewport;
        public bool ScissorEnabled;
        public RectInt Scissor;
        public D3DRect AppliedScissor;
        public bool InPass;
        public int PassSamples;
        public int PassColorFormat;
        public int PassDepthFormat;
        public int PassWidth;
        public int PassHeight;
        public nuint PassRenderTexture;
        public nuint PassRtv;           // what the pass draws into, for CopyPassDepth to bind again
        public nuint PassDsv;
        public bool PassHasDsv;
    }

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

    public void SetGlobalsCount(int count)
    {
        if (count < 0 || count > _maxGlobals)
            throw new InvalidOperationException(
                $"D3D12 global snapshot budget exhausted ({_maxGlobals}). " +
                $"Increase {nameof(GraphicsConfig)}.{nameof(GraphicsConfig.MaxGlobalSnapshots)}.");
    }

    // The frame's globals buffer is the GPU's to read only once the frame is submitted, and
    // the frame before is done with its own: a snapshot is written where the draws read it.
    // The rest of the slot is zeroed: a shader's globals may go on past the draw parameters a
    // caller gave (lit3d_textured's light, ambient and tint after Graphics3D's normal matrix and
    // model; zero = its default), and the slot still holds an earlier frame's snapshot there.
    public void SetGlobals(int index, ReadOnlySpan<byte> data)
    {
        if (index < 0 || index >= _maxGlobals || _globals[_frame].Mapped == null)
            return;
        if (data.Length > GlobalsSlotSize)
            throw new ArgumentException($"A globals snapshot is at most {GlobalsSlotSize} bytes.", nameof(data));

        var dst = new Span<byte>(_globals[_frame].Mapped + index * GlobalsSlotSize, GlobalsSlotSize);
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
        if (shader == null || _state.BoundMesh == 0 || _deviceLost)
            return;

        // An empty scissor would let nothing through: the draw is dropped, not submitted.
        if (!ApplyScissor())
            return;

        if (_state.PipelineDirty)
        {
            var pso = GetOrCreatePipeline();
            if (pso == 0)
                return;
            SetPipelineState(_list, pso);
            _state.PipelineDirty = false;
        }

        if (_state.BuffersDirty)
        {
            ref var mesh = ref _meshes[(int)_state.BoundMesh];
            var views = stackalloc VertexBufferView[2];
            views[0] = new VertexBufferView
            {
                BufferLocation = mesh.Vertex.Address,
                SizeInBytes = (uint)mesh.Vertex.Size,
                StrideInBytes = (uint)mesh.Stride,
            };
            var count = 1u;
            if (_state.BoundInstanceStream != 0)
            {
                ref var stream = ref _meshes[(int)_state.BoundInstanceStream];
                views[1] = new VertexBufferView
                {
                    BufferLocation = stream.Vertex.Address,
                    SizeInBytes = (uint)stream.Vertex.Size,
                    StrideInBytes = (uint)stream.Stride,
                };
                count = 2;
            }
            IASetVertexBuffers(_list, 0, count, views);

            if (mesh.Index.Resource != 0)
            {
                var indexView = new IndexBufferView
                {
                    BufferLocation = mesh.Index.Address,
                    SizeInBytes = (uint)mesh.Index.Size,
                    Format = mesh.IndexFormat == MeshIndexFormat.UInt32 ? FormatR32UInt : FormatR16UInt,
                };
                IASetIndexBuffer(_list, &indexView);
            }
            _state.BuffersDirty = false;
        }

        if (_state.GlobalsDirty)
        {
            if (_currentGlobalsIndex >= 0 && _currentGlobalsIndex < _maxGlobals)
                SetGraphicsRootConstantBufferView(_list, RootGlobals, _globals[_frame].Address + (ulong)(_currentGlobalsIndex * GlobalsSlotSize));
            _state.GlobalsDirty = false;
        }

        if (_state.BindingsDirty)
        {
            ApplyBindings(shader);
            _state.BindingsDirty = false;
        }

        DrawIndexedInstanced(_list, (uint)indexCount, (uint)instanceCount, (uint)firstIndex, baseVertex, (uint)firstInstance);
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
                    var index = _whiteSrv;
                    if (handle != 0 && _textures[handle].Resource != 0)
                        index = entry.Kind == PlanKind.TextureArray ? _textures[handle].SrvArray : _textures[handle].Srv2D;
                    _state.Bindings[entry.Binding] = (uint)index;
                    break;
                }

                case PlanKind.Sampler:
                {
                    var filter = entry.Slot >= 0 ? (TextureFilter)_state.TextureFilters[entry.Slot] : TextureFilter.Point;
                    _state.Bindings[entry.Binding] = filter == TextureFilter.Point ? SamplerPoint : SamplerLinear;
                    break;
                }

                case PlanKind.SamplerComparison:
                    _state.Bindings[entry.Binding] = SamplerComparison;
                    break;

                case PlanKind.Uniform:
                {
                    var slots = shader.UniformSlots;
                    var slot = slots[entry.UniformIndex];
                    if (slot == null && _uniformData.TryGetValue(shader.Uniforms[entry.UniformIndex], out slot))
                        slots[entry.UniformIndex] = slot;   // slots live as long as the driver
                    if (slot == null)
                    {
                        var zero = ZeroUniform();
                        if (zero != 0)
                            SetGraphicsRootConstantBufferView(_list, RootUniform0 + (uint)entry.UniformIndex, zero);
                        break;
                    }
                    if (slot.Epoch != _uniformEpoch)
                    {
                        var data = slot.Data;
                        var size = (ulong)Math.Max(ConstantBufferAlignment, data.Length);
                        size = (size + ConstantBufferAlignment - 1) & ~(ulong)(ConstantBufferAlignment - 1);
                        var cpu = AllocUpload(size, ConstantBufferAlignment, out var resource, out var offset);
                        if (cpu == null)
                            break;
                        new Span<byte>(cpu, (int)size).Clear();
                        data.CopyTo(new Span<byte>(cpu, data.Length));
                        slot.Address = GpuAddress(resource) + offset;
                        slot.Epoch = _uniformEpoch;
                    }
                    SetGraphicsRootConstantBufferView(_list, RootUniform0 + (uint)entry.UniformIndex, slot.Address);
                    break;
                }
            }
        }

        fixed (uint* bindings = _state.Bindings)
            SetGraphicsRoot32BitConstants(_list, RootBindings, MaxBindingConstants, bindings, 0);
    }

    // A uniform nothing set reads zero all through its cbuffer. A root CBV has no size: bound
    // to a short block, the shader would read on into whatever else is in the upload ring (the
    // frame's vertices, other uniforms), and lit3d_textured, with no environment in the
    // editor, read stray lighting settings from there and went dark on some views. One zeroed block a
    // frame, as large as a cbuffer can be, serves every unset uniform.
    private const int ZeroUniformBytes = 65536;

    private ulong ZeroUniform()
    {
        ref var address = ref _zeroUniform[_frame];
        if (address != 0)
            return address;
        var cpu = AllocUpload(ZeroUniformBytes, ConstantBufferAlignment, out var resource, out var offset);
        if (cpu == null)
            return 0;
        new Span<byte>(cpu, ZeroUniformBytes).Clear();
        address = GpuAddress(resource) + offset;
        return address;
    }

    // The engine's scissor is measured from the bottom of the viewport; the GPU's from the top.
    // False when the scissor leaves nothing of the viewport to draw into.
    private bool ApplyScissor()
    {
        D3DRect rect;
        if (_state.ScissorEnabled)
        {
            var vw = _state.Viewport.Width;
            var vh = _state.Viewport.Height;
            var top = vh - _state.Scissor.Y - _state.Scissor.Height;
            var left = _state.Scissor.X;
            rect = new D3DRect
            {
                Left = Math.Max(left, 0),
                Top = Math.Max(top, 0),
                Right = Math.Min(left + _state.Scissor.Width, vw),
                Bottom = Math.Min(top + _state.Scissor.Height, vh),
            };
            if (rect.Right <= rect.Left || rect.Bottom <= rect.Top)
                return false;
        }
        else
        {
            rect = new D3DRect { Right = _state.PassWidth, Bottom = _state.PassHeight };
        }

        if (rect.Left == _state.AppliedScissor.Left && rect.Top == _state.AppliedScissor.Top &&
            rect.Right == _state.AppliedScissor.Right && rect.Bottom == _state.AppliedScissor.Bottom)
            return true;

        _state.AppliedScissor = rect;
        RSSetScissorRects(_list, 1, &rect);
        return true;
    }

    // ------------------------------------------------------------ passes

    // A pass starts from nothing bound: everything is set again by the draws that follow.
    private void StartPass(int width, int height, int samples, int colorFormat, int depthFormat, nuint renderTexture)
    {
        _state = default;
        _state.InPass = true;
        _state.PassWidth = width;
        _state.PassHeight = height;
        _state.PassSamples = samples;
        _state.PassColorFormat = colorFormat;
        _state.PassDepthFormat = depthFormat;
        _state.PassRenderTexture = renderTexture;
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.BuffersDirty = true;
        _state.AppliedScissor = new D3DRect { Left = -1 };
        _currentGlobalsIndex = -1;

        var vp = new Viewport { Width = width, Height = height, MaxDepth = 1 };
        RSSetViewports(_list, 1, &vp);
        _state.Viewport = new RectInt(0, 0, width, height);
    }

    private void BeginScene(Color clearColor, bool clear)
    {
        if (_state.InPass)
            throw new InvalidOperationException("BeginScenePass called while already in a render pass");

        // GPU timing: a new scene pass starts its section, a resumed one goes on with its own.
        var section = clear ? (byte)FrameProfiler.SectionScene : _sceneSection;
        Stamp(section);
        _sceneSection = section;

        // Multisampled: into the scene's MSAA target, resolved into the back buffer when the
        // pass ends (a resumed pass draws on over what it holds).
        var index = (int)_backBufferIndex;
        nuint rtv;
        if (_sceneMsaa != 0)
        {
            Transition(_sceneMsaa, ref _sceneMsaaState, StateRenderTarget);
            rtv = RtvHandle(SceneMsaaRtv);
        }
        else
        {
            Transition(_backBuffers[index], ref _backBufferStates[index], StateRenderTarget);
            rtv = RtvHandle(index);
        }
        var dsv = DsvHandle(SceneDepthDsv);
        OMSetRenderTargets(_list, 1, &rtv, 0, &dsv);
        if (clear)
        {
            var color = stackalloc float[4] { clearColor.R, clearColor.G, clearColor.B, clearColor.A };
            ClearRenderTargetView(_list, rtv, color);
            ClearDepthStencilView(_list, dsv, ClearFlagDepth, DepthClear, 0);
        }
        StartPass(_surfaceWidth, _surfaceHeight, _sceneMsaa != 0 ? _sceneSamples : 1, SwapChainFormat, DepthFormat, 0);
        _state.PassRtv = rtv;
        _state.PassDsv = dsv;
        _state.PassHasDsv = true;
    }

    public void BeginScenePass(Color clearColor) => BeginScene(clearColor, true);
    public void ResumeScenePass() => BeginScene(default, false);

    public void EndScenePass()
    {
        if (!_state.InPass)
            throw new InvalidOperationException("EndScenePass called without matching BeginScenePass");
        _state.InPass = false;
        Stamp(FrameProfiler.SectionResolve);
        if (_sceneMsaa == 0 || _deviceLost)
            return;

        var index = (int)_backBufferIndex;
        Transition(_sceneMsaa, ref _sceneMsaaState, StateResolveSource);
        Transition(_backBuffers[index], ref _backBufferStates[index], StateResolveDest);
        ResolveSubresource(_list, _backBuffers[index], 0, _sceneMsaa, 0, SwapChainFormat);
    }

    // The state of the depth drawn against (rt.Depth). Single-sampled, that resource is the
    // depth texture's, whose state its texture entry keeps.
    private ref int DepthState(ref RenderTextureInfo rt)
    {
        if (rt.DepthTextureHandle != 0 && rt.SampleCount == 1)
            return ref _textures[(int)rt.DepthTextureHandle].State;
        return ref rt.DepthState;
    }

    private void BeginTexturePass(nuint renderTexture, Color clearColor, bool clear)
    {
        if (_state.InPass)
            throw new InvalidOperationException("Already in a render pass");
        Stamp(FrameProfiler.SectionPass);

        var slot = _textures[(int)renderTexture].RenderTextureSlot;
        ref var rt = ref _renderTextures[slot];
        ref var tex = ref _textures[(int)renderTexture];

        if (rt.DepthOnly)
        {
            // Depth alone: no colour target, and pipelines made for the pass run no pixel stage.
            Transition(tex.Resource, ref tex.State, StateDepthWrite);
            var depthDsv = DsvHandle(slot);
            OMSetRenderTargets(_list, 0, null, 0, &depthDsv);
            if (clear)
                ClearDepthStencilView(_list, depthDsv, ClearFlagDepth, DepthClear, 0);
            StartPass(rt.Width, rt.Height, 1, FormatUnknown, DepthFormat, renderTexture);
            return;
        }

        if (rt.SampleCount > 1)
            Transition(rt.Msaa, ref rt.MsaaState, StateRenderTarget);
        else
            Transition(tex.Resource, ref tex.State, StateRenderTarget);

        var rtv = RtvHandle(BackBufferCount + slot);
        var dsv = DsvHandle(slot);
        if (rt.HasDepth)
            Transition(rt.Depth, ref DepthState(ref rt), StateDepthWrite);
        OMSetRenderTargets(_list, 1, &rtv, 0, rt.HasDepth ? &dsv : null);

        if (clear)
        {
            var color = stackalloc float[4] { clearColor.R, clearColor.G, clearColor.B, clearColor.A };
            ClearRenderTargetView(_list, rtv, color);
            if (rt.HasDepth)
                ClearDepthStencilView(_list, dsv, ClearFlagDepth, DepthClear, 0);
        }

        StartPass(rt.Width, rt.Height, rt.SampleCount, rt.Format, rt.HasDepth ? DepthFormat : FormatUnknown, renderTexture);
        _state.PassRtv = rtv;
        _state.PassDsv = dsv;
        _state.PassHasDsv = rt.HasDepth;
    }

    public void BeginRenderTexturePass(nuint renderTexture, Color clearColor) => BeginTexturePass(renderTexture, clearColor, true);
    public void ResumeRenderTexturePass(nuint renderTexture) => BeginTexturePass(renderTexture, default, false);

    public void EndRenderTexturePass()
    {
        if (!_state.InPass || _state.PassRenderTexture == 0)
            throw new InvalidOperationException("Not in a render pass");

        var handle = _state.PassRenderTexture;
        ref var tex = ref _textures[(int)handle];
        ref var rt = ref _renderTextures[tex.RenderTextureSlot];

        _state.InPass = false;
        // A device lost since the pass began (or the render texture made while it was) has
        // nothing here to resolve; the frame is not submitted.
        if (_deviceLost || tex.Resource == 0)
            return;

        if (rt.DepthOnly)
        {
            Transition(tex.Resource, ref tex.State, StateAllShaderResource);
            return;
        }

        if (rt.SampleCount > 1)
        {
            Transition(rt.Msaa, ref rt.MsaaState, StateResolveSource);
            Transition(tex.Resource, ref tex.State, StateResolveDest);
            ResolveSubresource(_list, tex.Resource, 0, rt.Msaa, 0, rt.Format);
        }
        Transition(tex.Resource, ref tex.State, StateAllShaderResource);

        if (rt.DepthTextureHandle != 0)
        {
            if (rt.SampleCount > 1)
                ResolveDepth(ref rt, tex.RenderTextureSlot);
            ref var depth = ref _textures[(int)rt.DepthTextureHandle];
            Transition(depth.Resource, ref depth.State, StateAllShaderResource);
        }
    }

    // ------------------------------------------------------------ the depth drawn so far

    // CopyPassDepth's target: one texture handle for the whole run (bound like any texture),
    // its resource made again when a pass of another size asks for a copy. R32 typeless,
    // sampled as R32F; its depth view (DepthCopyDsv) is what the multisampled resolve writes.
    private nuint _depthCopyHandle;
    private const int DepthCopyDsv = ResolvedDepthDsv;     // render texture slot 0's: no render texture has it

    public nuint PassDepthCopyTexture => _depthCopyHandle;

    // Mid-pass: the depth drawn so far in the current pass (the scene, or a render texture with
    // depth) into PassDepthCopyTexture, single-sampled: a copy, or, multisampled, the nearest
    // sample of each pixel (the same resolve as a render texture's at its end). The pass then
    // goes on drawing into its targets as before (they are bound again; the next draw sets its
    // pipeline and bindings again). Draws that sample the copy can't also test against the
    // depth they read, so decals (Decals3D) draw without a depth test.
    public void CopyPassDepth()
    {
        if (!_state.InPass || _deviceLost || !_state.PassHasDsv || _state.PassColorFormat == FormatUnknown)
            return;
        var resume = _passSection;
        Stamp(FrameProfiler.SectionDepthCopy);
        CopyPassDepthNow();
        Stamp(resume);
    }

    private void CopyPassDepthNow()
    {
        var handle = _state.PassRenderTexture;
        if (handle == 0)
        {
            CopyDepth(_sceneDepth, ref _sceneDepthState, _sceneSamples, _sceneDepthSrv);
            return;
        }
        ref var rt = ref _renderTextures[_textures[(int)handle].RenderTextureSlot];
        if (!rt.HasDepth || rt.DepthOnly)
            return;
        CopyDepth(rt.Depth, ref DepthState(ref rt), rt.SampleCount, rt.MsaaDepthSrv);
    }

    private void CopyDepth(nint source, ref int sourceState, int samples, int msaaSrv)
    {
        if (source == 0 || !EnsureDepthCopy(_state.PassWidth, _state.PassHeight))
            return;
        ref var copy = ref _textures[(int)_depthCopyHandle];
        if (samples > 1)
        {
            var pso = DepthResolvePipeline();
            if (pso == 0 || msaaSrv < 0)
                return;
            Transition(source, ref sourceState, StatePixelShaderResource);
            Transition(copy.Resource, ref copy.State, StateDepthWrite);
            var dsv = DsvHandle(DepthCopyDsv);
            OMSetRenderTargets(_list, 0, null, 0, &dsv);
            var viewport = new Viewport { Width = copy.Width, Height = copy.Height, MaxDepth = 1 };
            RSSetViewports(_list, 1, &viewport);
            var scissor = new D3DRect { Right = copy.Width, Bottom = copy.Height };
            RSSetScissorRects(_list, 1, &scissor);
            SetPipelineState(_list, pso);
            var bindings = stackalloc uint[MaxBindingConstants];
            bindings[0] = (uint)msaaSrv;
            SetGraphicsRoot32BitConstants(_list, RootBindings, MaxBindingConstants, bindings, 0);
            DrawInstanced(_list, 3, 1, 0, 0);
        }
        else
        {
            Transition(source, ref sourceState, StateCopySource);
            Transition(copy.Resource, ref copy.State, StateCopyDest);
            CopyResource(_list, copy.Resource, source);
        }
        Transition(source, ref sourceState, StateDepthWrite);
        Transition(copy.Resource, ref copy.State, StateAllShaderResource);

        // Back to the pass's targets, viewport and scissor; the next draw sets the rest.
        var rtv = _state.PassRtv;
        var passDsv = _state.PassDsv;
        OMSetRenderTargets(_list, 1, &rtv, 0, &passDsv);
        var vp = new Viewport
        {
            TopLeftX = _state.Viewport.X,
            TopLeftY = _state.Viewport.Y,
            Width = _state.Viewport.Width,
            Height = _state.Viewport.Height,
            MaxDepth = 1,
        };
        RSSetViewports(_list, 1, &vp);
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.GlobalsDirty = true;
        _state.AppliedScissor = new D3DRect { Left = -1 };
    }

    // The copy's resource at width x height. A new size (a resize, a render scale or capture
    // pass) makes a new one; the old one and its views go once the frames using them are done.
    private bool EnsureDepthCopy(int width, int height)
    {
        if (_depthCopyHandle == 0 || width <= 0 || height <= 0)
            return false;
        ref var tex = ref _textures[(int)_depthCopyHandle];
        if (tex.Resource != 0 && tex.Width == width && tex.Height == height)
            return true;
        if (tex.Resource != 0)
        {
            DeferRelease(tex.Resource);
            if (tex.Srv2D != tex.SrvArray) FreeSrv(tex.Srv2D);
            FreeSrv(tex.SrvArray);
            tex.Resource = 0;
            tex.Srv2D = -1;
            tex.SrvArray = -1;
        }
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var clear = new ClearValue { Format = DepthFormat, R = DepthClear };
        var resource = CreateTexture2D(width, height, 1, FormatR32Typeless, ResourceFlagDepthStencil, StateAllShaderResource, &clear);
        if (resource == 0)
            return false;
        tex.Resource = resource;
        tex.State = StateAllShaderResource;
        tex.Width = width;
        tex.Height = height;
        CreateTextureViews(ref tex);
        var dsv = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = DsvTexture2D };
        CreateDepthStencilView(_device, resource, &dsv, DsvHandle(DepthCopyDsv));
        FrameProfiler.Note(FrameCounter.Texture, "depth copy", FrameProfiler.Ms(System.Diagnostics.Stopwatch.GetTimestamp() - started));
        return true;
    }

    // ------------------------------------------------------------ multisampled depth resolve

    private nint _depthResolvePso;
    private bool _depthResolveFailed;

    // Keeps each pixel's nearest sample, the largest under reversed-Z (shaders/depth_resolve.hlsl):
    // D3D12 resolves depth formats only with optional hardware support, and averaging would mix
    // unrelated surfaces.
    // Its pipeline is made with the root signature (Init, device replaced): loading it reads the
    // embedded shader into a managed buffer, which the first multisampled scene with depth
    // (often mid-play, a UI preview) must not do.
    private void ResolveDepth(ref RenderTextureInfo rt, int slot)
    {
        var pso = DepthResolvePipeline();
        if (pso == 0)
            return;

        ref var resolved = ref _textures[(int)rt.DepthTextureHandle];
        Transition(rt.Depth, ref rt.DepthState, StatePixelShaderResource);
        Transition(resolved.Resource, ref resolved.State, StateDepthWrite);

        var dsv = DsvHandle(ResolvedDepthDsv + slot);
        OMSetRenderTargets(_list, 0, null, 0, &dsv);
        var viewport = new Viewport { Width = rt.Width, Height = rt.Height, MaxDepth = 1 };
        RSSetViewports(_list, 1, &viewport);
        var scissor = new D3DRect { Right = rt.Width, Bottom = rt.Height };
        RSSetScissorRects(_list, 1, &scissor);
        SetPipelineState(_list, pso);

        var bindings = stackalloc uint[MaxBindingConstants];
        bindings[0] = (uint)rt.MsaaDepthSrv;
        SetGraphicsRoot32BitConstants(_list, RootBindings, MaxBindingConstants, bindings, 0);
        DrawInstanced(_list, 3, 1, 0, 0);

        // The next draw in this pass, if any, sets everything again.
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.AppliedScissor = new D3DRect { Left = -1 };
    }

    private nint DepthResolvePipeline()
    {
        if (_depthResolvePso != 0 || _depthResolveFailed)
            return _depthResolvePso;

        _depthResolveFailed = true;
        using var stream = typeof(D3D12GraphicsDriver).Assembly.GetManifestResourceStream(DepthResolveResource);
        if (stream == null)
        {
            Log.Error($"D3D12: missing embedded {DepthResolveResource}; multisampled depth cannot be sampled.");
            return 0;
        }

        var code = new byte[stream.Length];
        stream.ReadExactly(code);
        ReadOnlySpan<byte> reader = code;
        if (ReadUInt(ref reader) != ShaderMagic || ReadUInt(ref reader) != ShaderContainerVersion)
        {
            Log.Error($"D3D12: {DepthResolveResource} is not a DXIL container for this driver.");
            return 0;
        }
        var vs = ReadBlob(ref reader);
        ReadBlob(ref reader);
        var ps = ReadBlob(ref reader);

        fixed (byte* vsPtr = vs)
        fixed (byte* psPtr = ps)
        {
            var desc = new GraphicsPipelineStateDesc
            {
                RootSignature = _rootSignature,
                VS = new ShaderBytecode { Pointer = vsPtr, Length = (nuint)vs.Length },
                PS = new ShaderBytecode { Pointer = psPtr, Length = (nuint)ps.Length },
                SampleMask = 0xFFFFFFFF,
                RasterizerState = new RasterizerDesc { FillMode = FillSolid, CullMode = CullNone, DepthClipEnable = 1 },
                DepthStencilState = new DepthStencilDesc
                {
                    DepthEnable = 1,
                    DepthWriteMask = DepthWriteAll,
                    DepthFunc = ComparisonAlways,
                    StencilReadMask = 0xFF,
                    StencilWriteMask = 0xFF,
                    FrontFace = new DepthStencilOpDesc { StencilFailOp = StencilOpKeep, StencilDepthFailOp = StencilOpKeep, StencilPassOp = StencilOpKeep, StencilFunc = ComparisonAlways },
                    BackFace = new DepthStencilOpDesc { StencilFailOp = StencilOpKeep, StencilDepthFailOp = StencilOpKeep, StencilPassOp = StencilOpKeep, StencilFunc = ComparisonAlways },
                },
                PrimitiveTopologyType = TopologyTypeTriangle,
                NumRenderTargets = 0,
                DSVFormat = DepthFormat,
                SampleDesc = new SampleDesc { Count = 1 },
            };
            desc.BlendState.RenderTarget[0] = MapBlend(BlendMode.None);

            var hr = CreateGraphicsPipelineState(_device, &desc, out var pso);
            if (hr < 0)
            {
                DrainInfoQueue();
                Log.Error($"D3D12: depth resolve pipeline failed (0x{hr:X8})");
                return 0;
            }
            _depthResolvePso = pso;
        }

        _depthResolveFailed = false;
        return _depthResolvePso;
    }

    private void DestroyDepthResolvePipeline()
    {
        Release(_depthResolvePso);
        _depthResolvePso = 0;
        _depthResolveFailed = false;
    }

    private const string DepthResolveResource = "NoZ.D3D12.depth_resolve.nzdx";
}
