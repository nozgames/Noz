//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using System.Runtime.InteropServices;
using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

// Direct3D 12 driver. One direct queue, one command list that is always open: whatever the
// engine gives the driver between frames (a texture made at load, a mesh filled in Update)
// is recorded into the list the next frame submits, ahead of that frame's draws. Two frames
// are in flight; each has its own allocator, upload ring and globals buffer, reused once the
// GPU is past it.
//
// Resources are bound without descriptor tables (Shader Model 6.6): every texture has its
// views in one shader-visible heap, and a draw tells the shader where they are through 16
// root constants, one per shader binding number (see noz.hlsli).
public unsafe partial class D3D12GraphicsDriver : IGraphicsDriver
{
    private const int FrameCount = 2;
    private const int BackBufferCount = 3;
    private const int SwapChainFormat = FormatB8G8R8A8Unorm;

    private GraphicsDriverConfig _config = null!;

    private nint _factory;
    private nint _adapter;
    private nint _device;
    private nint _queue;
    private nint _swapChain;
    private nint _infoQueue;
    private nint _list;
    private readonly nint[] _allocators = new nint[FrameCount];
    private nint _fence;
    private nint _fenceEvent;
    private ulong _fenceValue;
    private readonly ulong[] _frameFence = new ulong[FrameCount];
    private int _frame;
    private uint _listId = 1;
    private bool _deviceLost;

    private readonly nint[] _backBuffers = new nint[BackBufferCount];
    private readonly int[] _backBufferStates = new int[BackBufferCount];
    private uint _backBufferIndex;
    private int _surfaceWidth;
    private int _surfaceHeight;
    // Depth for the swap chain's scene pass, sized with the back buffers. Its view is DSV
    // slot 0, which no render texture uses (their slots start at 1).
    private nint _sceneDepth;
    private const int SceneDepthDsv = 0;
    // Multisampled, the scene pass draws into _sceneMsaa (and a multisampled _sceneDepth) and
    // is resolved into the back buffer when it ends: a flip-model swap chain can't be
    // multisampled. Its view is the RTV of render texture slot 0, which no render texture uses.
    private nint _sceneMsaa;
    private int _sceneMsaaState;
    private int _sceneDepthState;
    private int _sceneDepthSrv = -1;        // multisampled: _sceneDepth's Texture2DMS view (CopyPassDepth)
    private const int SceneMsaaRtv = BackBufferCount;
    private int _sceneSamples = 1;          // what the scene targets are made with
    private int _sceneSamplesRequest = 1;   // what the engine asked for (SetSceneSampleCount)
    private int _sceneSamplesApplied = 1;   // the request _sceneSamples was made for
    private bool _tearingSupported;
    private bool _vsync;

    public bool SupportsInstancing => true;
    public int SceneSampleCount => _sceneSamples;

    // Taken at the next BeginFrame (the scene targets are made again then).
    public void SetSceneSampleCount(int samples) => _sceneSamplesRequest = Math.Max(1, samples);
    public string AdapterDescription { get; private set; } = "";

    // The device (factory, adapter, D3D12CreateDevice: the driver's load, a few hundred ms) made
    // on a worker from BeginInit, while the window is made; Init waits for it, the window's
    // messages answered meanwhile. The device is free-threaded; Task.Wait orders the fields.
    private Task? _deviceTask;

    public void BeginInit()
    {
        if (_device != 0 || _deviceTask != null) return;
        _deviceTask = Task.Run(CreateDevice);
    }

    public void Init(GraphicsDriverConfig config)
    {
        _config = config;
        _vsync = config.VSync;
        _meshes = new MeshInfo[config.MaxMeshes + 1];
        _freeMeshIds = new int[config.MaxMeshes];
        _maxGlobals = config.MaxGlobalSnapshots;

        using (StartupTimeline.Step("graphics: device"))
        {
            if (_deviceTask is { } deviceTask)
            {
                _deviceTask = null;
                while (!deviceTask.Wait(5))
                {
                    config.Platform.PumpMessages();
                    StartupTimeline.Pumped();
                }
                deviceTask.GetAwaiter().GetResult();
            }
            else CreateDevice();
        }
        _sceneSamplesRequest = _sceneSamplesApplied = Math.Max(1, config.SceneSampleCount);
        _sceneSamples = SupportedSceneSamples(_sceneSamplesRequest);
        Log.Info(_sceneSamples > 1 ? $"D3D12: scene {_sceneSamples}x MSAA" : "D3D12: scene without MSAA");
        using (StartupTimeline.Step("graphics: queue and heaps"))
        {
            CreateQueueAndList();
            CreateDescriptorHeaps();
        }
        PumpWhileStarting();
        _depthCopyHandle = NewTexture(1, 1, 1, FormatR32Typeless, FormatR32Float, 4, false, null);
        _textures[(int)_depthCopyHandle].RenderTarget = true;
        _textures[(int)_depthCopyHandle].Width = 0;
        using (StartupTimeline.Step("graphics: swap chain"))
            CreateSwapChain();
        PumpWhileStarting();
        using (StartupTimeline.Step("graphics: root signature"))
        {
            CreateRootSignature();
            DepthResolvePipeline();
        }
        PumpWhileStarting();
        using (StartupTimeline.Step("graphics: frame resources"))
        {
            CreateFrameResources();
            CreateSamplers();
            CreateWhiteTexture();
            CreateTiming();
        }
        CreatePresentInfo();
        PrepareList();
        InitDeviceLostTest();
    }

    // Between Init's steps: the window's messages answered (IPlatform.PumpMessages), so a slow
    // start (a busy machine) never leaves it unanswered for long.
    private void PumpWhileStarting()
    {
        _config.Platform.PumpMessages();
        StartupTimeline.Pumped();
    }

    private void CreateDevice()
    {
#if DEBUG
        nint debug = 0;
        var debugId = IID_Debug;
        if (D3D12GetDebugInterface(&debugId, &debug) >= 0 && debug != 0)
        {
            EnableDebugLayer(debug);
            Release(debug);
            Log.Info("D3D12: debug layer enabled");
        }
        else
        {
            Log.Info("D3D12: debug layer not available (install the Graphics Tools optional feature)");
        }
        const uint factoryFlags = CreateFactoryDebug;
#else
        const uint factoryFlags = 0;
#endif

        nint factory = 0;
        var factoryId = IID_DxgiFactory4;
        Check(CreateDXGIFactory2(factoryFlags, &factoryId, &factory), "CreateDXGIFactory2");
        _factory = factory;

        if (Query(_factory, IID_DxgiFactory5, out var factory5))
        {
            int allow = 0;
            _tearingSupported = CheckDxgiFeatureSupport(factory5, FeaturePresentAllowTearing, &allow, sizeof(int)) >= 0 && allow != 0;
            Release(factory5);
        }

        // The high-performance adapter first; the system's default where there is no
        // factory that can be asked for one.
        if (Query(_factory, IID_DxgiFactory6, out var factory6))
        {
            for (uint i = 0; EnumAdapterByGpuPreference(factory6, i, GpuPreferenceHighPerformance, out var adapter) >= 0; i++)
            {
                AdapterDesc1 desc;
                GetAdapterDesc1(adapter, &desc);
                const uint softwareAdapter = 2;
                nint device = 0;
                var deviceId = IID_Device;
                if ((desc.Flags & softwareAdapter) == 0 && D3D12CreateDevice(adapter, FeatureLevel11_0, &deviceId, &device) >= 0)
                {
                    _adapter = adapter;
                    _device = device;
                    AdapterDescription = new string(desc.Description);
                    _adapterLuid = desc.AdapterLuid;
                    break;
                }
                Release(adapter);
            }
            Release(factory6);
        }

        if (_device == 0)
        {
            nint device = 0;
            var deviceId = IID_Device;
            Check(D3D12CreateDevice(0, FeatureLevel11_0, &deviceId, &device), "D3D12CreateDevice");
            _device = device;
            AdapterDescription = "default adapter";
        }

        Log.Info($"D3D12 adapter: {AdapterDescription}");

        int shaderModel = ShaderModel6_6;
        if (CheckFeatureSupport(_device, FeatureShaderModel, &shaderModel, sizeof(int)) < 0 || shaderModel < ShaderModel6_6)
            throw new NotSupportedException($"D3D12: Shader Model 6.6 is required (the device has 0x{shaderModel:X}).");

#if DEBUG
        if (Query(_device, IID_InfoQueue, out var infoQueue))
        {
            _infoQueue = infoQueue;
            var denied = stackalloc int[2] { MessageClearRenderTargetViewMismatchingClearValue, MessageClearDepthStencilViewMismatchingClearValue };
            var filter = new InfoQueueFilter { DenyList = new InfoQueueFilterDesc { NumIDs = 2, IDs = denied } };
            InfoQueueAddStorageFilter(_infoQueue, &filter);
        }
#endif
    }

    private void CreateQueueAndList()
    {
        var queueDesc = new CommandQueueDesc { Type = CommandListDirect };
        Check(D3D12.CreateCommandQueue(_device, &queueDesc, out _queue), "CreateCommandQueue");

        for (var i = 0; i < FrameCount; i++)
            Check(D3D12.CreateCommandAllocator(_device, CommandListDirect, out _allocators[i]), "CreateCommandAllocator");

        Check(D3D12.CreateCommandList(_device, CommandListDirect, _allocators[0], out _list), "CreateCommandList");
        // A replacement device's fence starts where the lost one's values ended, so fence
        // values the engine holds stay in order.
        Check(D3D12.CreateFence(_device, _fenceValue, out _fence), "CreateFence");
        if (_fenceEvent == 0)
        {
            _fenceEvent = CreateEventW(0, 0, 0, 0);
            // .NET allocates (48 B) in the first call of a Windows function, compiled ahead or not. A frame waits only
            // when the GPU is late, so without this the first such frame of a match is the one that allocates.
            WaitForSingleObject(_fenceEvent, 0);
        }
    }

    private void CreateSwapChain()
    {
        var size = _config.Platform.WindowSize;
        _surfaceWidth = Math.Max(1, size.X);
        _surfaceHeight = Math.Max(1, size.Y);

        var desc = new SwapChainDesc1
        {
            Width = (uint)_surfaceWidth,
            Height = (uint)_surfaceHeight,
            Format = SwapChainFormat,
            SampleDesc = new SampleDesc { Count = 1 },
            BufferUsage = DxgiUsageRenderTargetOutput,
            BufferCount = BackBufferCount,
            Scaling = ScalingStretch,
            SwapEffect = SwapEffectFlipDiscard,
            AlphaMode = AlphaModeIgnore,
            Flags = _tearingSupported ? SwapChainFlagAllowTearing : 0,
        };

        var window = _config.Platform.WindowHandle;
        Check(CreateSwapChainForHwnd(_factory, _queue, window, &desc, out var swapChain1), "CreateSwapChainForHwnd");
        if (!Query(swapChain1, IID_DxgiSwapChain3, out _swapChain))
            throw new NotSupportedException("D3D12: IDXGISwapChain3 is not available.");
        Release(swapChain1);
        MakeWindowAssociation(_factory, window, MwaNoAltEnter);

        CreateBackBufferViews();
    }

    private void CreateBackBufferViews()
    {
        for (uint i = 0; i < BackBufferCount; i++)
        {
            Check(GetBuffer(_swapChain, i, out _backBuffers[i]), "GetBuffer");
            CreateRenderTargetView(_device, _backBuffers[i], null, RtvHandle((int)i));
            _backBufferStates[i] = StatePresent;
        }
        _backBufferIndex = GetCurrentBackBufferIndex(_swapChain);
        CreateSceneTargets();
    }

    // The scene pass's depth, and its multisampled colour when the scene is multisampled.
    // Called with the GPU idle (resize, sample count change, a replacement device).
    private void CreateSceneTargets()
    {
        Release(ref _sceneDepth);
        Release(ref _sceneMsaa);
        var samples = _sceneSamples;
        var clear = new ClearValue { Format = DepthFormat, R = DepthClear };
        // Typeless and sampleable: CopyPassDepth copies it (single-sampled) or resolves it
        // through its multisampled view, mid-pass, for draws that read the depth so far (decals).
        _sceneDepth = CreateTexture2D(_surfaceWidth, _surfaceHeight, 1, FormatR32Typeless,
            ResourceFlagDepthStencil, StateDepthWrite, &clear, samples);
        if (_sceneDepth == 0)
            return;
        _sceneDepthState = StateDepthWrite;
        SetName(_sceneDepth, "SceneDepth");
        var dsv = new DepthStencilViewDesc { Format = DepthFormat, ViewDimension = samples > 1 ? DsvTexture2DMS : DsvTexture2D };
        CreateDepthStencilView(_device, _sceneDepth, &dsv, DsvHandle(SceneDepthDsv));
        if (samples > 1)
        {
            // Made again in place: the GPU is idle here.
            if (_sceneDepthSrv < 0)
                _sceneDepthSrv = AllocSrv();
            var srv = new ShaderResourceViewDesc
            {
                Format = FormatR32Float,
                ViewDimension = SrvTexture2DMS,
                Shader4ComponentMapping = DefaultShader4ComponentMapping,
            };
            CreateShaderResourceView(_device, _sceneDepth, &srv, SrvHandle(_sceneDepthSrv));
        }
        EnsureDepthCopy(_surfaceWidth, _surfaceHeight);

        if (samples <= 1)
            return;
        _sceneMsaa = CreateTexture2D(_surfaceWidth, _surfaceHeight, 1, SwapChainFormat, ResourceFlagRenderTarget, StateRenderTarget, null, samples);
        if (_sceneMsaa == 0)
            return;
        SetName(_sceneMsaa, "SceneMsaa");
        _sceneMsaaState = StateRenderTarget;
        CreateRenderTargetView(_device, _sceneMsaa, null, RtvHandle(SceneMsaaRtv));
    }

    // The most samples up to the request (powers of two, at most 16) that both the back
    // buffer's format and depth can be multisampled with.
    private int SupportedSceneSamples(int request)
    {
        var samples = 1;
        for (var n = 2; n <= Math.Min(request, 16); n *= 2)
        {
            if (!SupportsSamples(SwapChainFormat, n) || !SupportsSamples(DepthFormat, n))
                break;
            samples = n;
        }
        return samples;
    }

    private bool SupportsSamples(int format, int samples)
    {
        var levels = new FeatureDataMultisampleQualityLevels { Format = format, SampleCount = (uint)samples };
        return CheckFeatureSupport(_device, FeatureMultisampleQualityLevels, &levels, (uint)sizeof(FeatureDataMultisampleQualityLevels)) >= 0
            && levels.NumQualityLevels > 0;
    }

    // A changed sample count (SetSceneSampleCount) remakes the scene targets; pipelines are
    // kept per sample count, and the declared ones are made for the new one (PreparePipeline).
    private void ApplySceneSamples()
    {
        if (_sceneSamplesRequest == _sceneSamplesApplied)
            return;
        _sceneSamplesApplied = _sceneSamplesRequest;
        var samples = SupportedSceneSamples(_sceneSamplesRequest);
        if (samples == _sceneSamples)
            return;
        WaitForGpu();
        if (_deviceLost)
            return;
        _sceneSamples = samples;
        CreateSceneTargets();
        PrepareDeclared(sceneOnly: true);
        // No log here: it would be a managed allocation in a playing frame (alloc-check);
        // the diag msaa command, perf and about report the sample count.
    }

    private void ResizeSwapChain(int width, int height)
    {
        WaitForGpu();
        for (var i = 0; i < BackBufferCount; i++)
            Release(ref _backBuffers[i]);

        var hr = ResizeBuffers(_swapChain, BackBufferCount, (uint)width, (uint)height, SwapChainFormat,
            _tearingSupported ? SwapChainFlagAllowTearing : 0);
        if (IsDeviceLostError(hr))
        {
            MarkDeviceLost("ResizeBuffers", hr);
            return;
        }
        if (hr < 0)
        {
            Log.Error($"D3D12: ResizeBuffers failed (0x{hr:X8})");
            return;
        }

        _surfaceWidth = width;
        _surfaceHeight = height;
        CreateBackBufferViews();
    }

    // The list is reset for the frame slot it records into: the heaps, the root signature
    // and the topology are set on it again.
    private void PrepareList()
    {
        var heaps = stackalloc nint[2] { _srvHeap, _samplerHeap };
        SetDescriptorHeaps(_list, 2, heaps);
        SetGraphicsRootSignature(_list, _rootSignature);
        IASetPrimitiveTopology(_list, TopologyTriangleList);
        _state = default;
        _state.PipelineDirty = true;
        _state.BindingsDirty = true;
        _state.BuffersDirty = true;
        _currentGlobalsIndex = -1;
        BeginStamps();
    }

    public void Shutdown()
    {
        // Nothing to do before Init; after a device that could not be replaced, only the
        // CPU side is left to free.
        if (_device == 0 && !_deviceLost)
            return;

        // What was recorded since the last frame is submitted, so nothing is left pending.
        if (!_deviceLost)
        {
            Close(_list);
            var list = _list;
            ExecuteCommandLists(_queue, 1, &list);
            WaitForGpu();
        }
        DrainInfoQueue();
        if (_deviceLost)
            FailReadbacks();
        else
            CompleteReadbacks(force: true);

        ReleaseDeviceObjects();

        for (var i = 1; i < _meshes.Length; i++)
            if (_meshes[i].Live)
                ReleaseMesh(ref _meshes[i]);
        for (var i = 0; i < _textures.Length; i++)
        {
            if (_textures[i].Shadow != null) NativeMemory.Free(_textures[i].Shadow);
            _textures[i] = default;
        }
        for (var i = 0; i < _shaders.Length; i++)
            _shaders[i] = null;

        if (_fenceEvent != 0) CloseHandle(_fenceEvent);
        _fenceEvent = 0;
        if (_locName != null)
        {
            NativeMemory.Free(_locName);
            _locName = null;
        }
    }

    public bool BeginFrame()
    {
        if (_device == 0 && !_deviceLost)
            return false;
        if (_deviceLost && !TryRecover())
            return false;

        CompleteReadbacks(force: false);

        var size = _config.Platform.WindowSize;
        if (size.X <= 0 || size.Y <= 0)
            return false;

        if (size.X != _surfaceWidth || size.Y != _surfaceHeight)
        {
            ResizeSwapChain(size.X, size.Y);
            if (_deviceLost)
                return false;
        }

        ApplySceneSamples();
        if (_deviceLost)
            return false;

        _backBufferIndex = GetCurrentBackBufferIndex(_swapChain);
        DeviceLostTestFrame();
        return true;
    }

    public void EndFrame()
    {
        if (_deviceLost)
            return;

        Stamp(FrameProfiler.SectionPresent);
        ref var backBufferState = ref _backBufferStates[_backBufferIndex];
        Transition(_backBuffers[_backBufferIndex], ref backBufferState, StatePresent);
        EndStamps();

        var submitted = Stopwatch.GetTimestamp();
        Close(_list);
        var list = _list;
        ExecuteCommandLists(_queue, 1, &list);
        _submitTicks[_frame] = submitted;
        FrameProfiler.AddDriver(DriverStage.Execute, Stopwatch.GetTimestamp() - submitted);

        var presentStart = FrameProfiler.BeginWait(out var presentCycles);
        var hr = Present(_swapChain, _vsync ? 1u : 0u, !_vsync && _tearingSupported ? PresentAllowTearing : 0);
        if (IsDeviceLostError(hr))
        {
            MarkDeviceLost("Present", hr);
            return;
        }
        PresentResult(hr);
        FrameProfiler.EndWait(DriverStage.Present, presentStart, presentCycles);
        ReadPresentStats();

        _frameFence[_frame] = ++_fenceValue;
        Signal(_queue, _fence, _fenceValue);

        DrainInfoQueue();

        _frame = (_frame + 1) % FrameCount;
        var waitStart = FrameProfiler.BeginWait(out var waitCycles);
        WaitForFence(_frameFence[_frame]);
        FrameProfiler.EndWait(DriverStage.FenceWait, waitStart, waitCycles);
        if (_deviceLost)
            return;
        ReadStamps(_frame);
        ReleaseFrame(_frame);
        CompleteReadbacks(force: false);

        ResetAllocator(_allocators[_frame]);
        Reset(_list, _allocators[_frame]);
        _listId++;
        PrepareList();
    }

    public void SetVSync(bool vsync) => _vsync = vsync;

    // A removed device's fence reads all ones, so the wait ends; a hung one is asked about
    // every two seconds until it is reset or removed.
    private void WaitForFence(ulong value)
    {
        if (value == 0)
            return;
        var completed = FenceCompleted(_fence);
        if (completed == ulong.MaxValue)
        {
            MarkDeviceLost("fence", GetDeviceRemovedReason(_device));
            return;
        }
        if (completed >= value)
            return;
        FenceSetEvent(_fence, value, _fenceEvent);
        while (WaitForSingleObject(_fenceEvent, 2000) == WaitTimeout)
        {
            var reason = GetDeviceRemovedReason(_device);
            if (reason < 0)
            {
                MarkDeviceLost("fence wait", reason);
                return;
            }
        }
        if (FenceCompleted(_fence) == ulong.MaxValue)
            MarkDeviceLost("fence", GetDeviceRemovedReason(_device));
    }

    private void WaitForGpu()
    {
        if (_deviceLost)
            return;
        Signal(_queue, _fence, ++_fenceValue);
        WaitForFence(_fenceValue);
    }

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
        if (!_state.InPass)
            return;

        var vp = new Viewport
        {
            TopLeftX = clamped.X,
            TopLeftY = clamped.Y,
            Width = clamped.Width,
            Height = clamped.Height,
            MinDepth = 0,
            MaxDepth = 1,
        };
        RSSetViewports(_list, 1, &vp);
    }

    public void SetScissor(in RectInt scissor)
    {
        var x1 = Math.Max(0, scissor.X);
        var y1 = Math.Max(0, scissor.Y);
        var x2 = Math.Min(scissor.X + scissor.Width, _state.PassWidth);
        var y2 = Math.Min(scissor.Y + scissor.Height, _state.PassHeight);
        // Outside the pass the scissor is kept empty, so the draws under it are dropped
        // instead of falling back to the previous scissor.
        _state.ScissorEnabled = true;
        _state.Scissor = new RectInt(x1, y1, Math.Max(0, x2 - x1), Math.Max(0, y2 - y1));
    }

    public void ClearScissor() => _state.ScissorEnabled = false;

    // Synchronisation: a fence is the value the queue signals once the work recorded so far
    // has been submitted and done.
    public nuint CreateFence() => (nuint)(_fenceValue + 1);

    public void WaitFence(nuint fence)
    {
        var value = (ulong)fence;
        if (value > _fenceValue || _deviceLost)
            return;
        WaitForFence(value);
    }

    public void DeleteFence(nuint fence) { }

    private static void Check(int hr, string what)
    {
        if (hr < 0)
            throw new InvalidOperationException($"D3D12: {what} failed (0x{hr:X8})");
    }

    private void DrainInfoQueue()
    {
        if (_infoQueue == 0)
            return;

        var count = InfoQueueCount(_infoQueue);
        for (ulong i = 0; i < count; i++)
        {
            nuint length = 0;
            InfoQueueGetMessage(_infoQueue, i, null, &length);
            if (length == 0) continue;

            var buffer = NativeMemory.Alloc(length);
            var message = (Message*)buffer;
            if (InfoQueueGetMessage(_infoQueue, i, message, &length) >= 0)
            {
                var text = Marshal.PtrToStringAnsi((nint)message->Description) ?? "";
                switch (message->Severity)
                {
                    case SeverityCorruption:
                    case SeverityError:
                        Log.Error($"[D3D12] {text}");
                        break;
                    case SeverityWarning:
                        Log.Warning($"[D3D12] {text}");
                        break;
                }
            }
            NativeMemory.Free(buffer);
        }
        InfoQueueClear(_infoQueue);
    }
}
