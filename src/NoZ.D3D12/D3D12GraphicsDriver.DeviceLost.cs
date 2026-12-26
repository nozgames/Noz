//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Diagnostics;
using static NoZ.Platform.D3D12.D3D12;

namespace NoZ.Platform.D3D12;

// Device removal ("device lost"): a GPU hang or reset, a driver update or crash, the adapter
// going away, or ID3D12Device5::RemoveDevice. Present, a fence or a failed create reports it.
// From then on nothing is recorded or uploaded (updates still reach the shadows), and the next
// BeginFrame replaces the device: everything made on the old one is released, and a new
// factory, device, queue, swap chain, heaps and frame memory are made. Every live texture and
// mesh is made again from its shadow, every render texture from its description; shaders
// keep their DXIL and their pipelines are made again as draws ask for them. The handles the
// engine holds do not change. Render textures come back empty: DeviceGeneration counts the
// replacements (Graphics.DeviceGeneration), so whatever keeps an image in one draws it again.
// A replacement that fails is tried again each second; after five failures, or a third loss
// within a minute, the driver gives up and asks the application to quit.
//
// Occlusion: Present reports DXGI_STATUS_OCCLUDED when nothing of the window can be seen
// (minimised, or covered on some systems). The frame was drawn all the same, and frames go on
// being drawn: background windows (agents, tests) and frame captures depend on it. Nothing
// waits on vsync then, so occluded frames are paced to about 60 Hz.
public unsafe partial class D3D12GraphicsDriver
{
    private const int MaxRecoverAttempts = 5;
    private const int MaxLossesPerMinute = 3;
    private const double RecoverRetrySeconds = 1.0;
    private const double OccludedFrameMs = 1000.0 / 60.0;

    private bool _recoveryAbandoned;
    private int _recoverAttempts;
    private long _nextRecoverTimestamp;
    private readonly long[] _lossTimestamps = new long[MaxLossesPerMinute];
    private int _lossCount;
    private bool _occluded;
    private long _lastPresentTimestamp;
    private int _presentErrorsLogged;

    private int _deviceGeneration;

    public bool IsDeviceLost => _deviceLost;
    public int DeviceGeneration => Volatile.Read(ref _deviceGeneration);

    private static bool IsDeviceLostError(int hr) =>
        hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET ||
        hr == DXGI_ERROR_DEVICE_HUNG || hr == DXGI_ERROR_DRIVER_INTERNAL_ERROR;

    private static string ErrorName(int hr) => hr switch
    {
        0 => "S_OK",
        DXGI_ERROR_DEVICE_REMOVED => "DXGI_ERROR_DEVICE_REMOVED",
        DXGI_ERROR_DEVICE_HUNG => "DXGI_ERROR_DEVICE_HUNG",
        DXGI_ERROR_DEVICE_RESET => "DXGI_ERROR_DEVICE_RESET",
        DXGI_ERROR_DRIVER_INTERNAL_ERROR => "DXGI_ERROR_DRIVER_INTERNAL_ERROR",
        unchecked((int)0x887A0001) => "DXGI_ERROR_INVALID_CALL",
        unchecked((int)0x8007000E) => "E_OUTOFMEMORY",
        _ => "unknown",
    };

    // A pipeline thread found the device gone (PipelineAhead): what the driver does about it, it does on
    // its own thread, at the next frame.
    private int _lossAhead;

    private void TakeLossAhead()
    {
        var hr = Interlocked.Exchange(ref _lossAhead, 0);
        if (hr != 0) MarkDeviceLost("CreateGraphicsPipelineState, ahead", hr);
    }

    // On the driver's thread only.
    private void MarkDeviceLost(string where, int hr)
    {
        if (_deviceLost)
            return;
        _deviceLost = true;

        var reason = _device != 0 ? GetDeviceRemovedReason(_device) : hr;
        Log.Error($"D3D12: device lost ({where}: 0x{hr:X8} {ErrorName(hr)}; removed reason 0x{reason:X8} {ErrorName(reason)}). Replacing it.");
        DrainInfoQueue();

        _lossTimestamps[_lossCount++ % MaxLossesPerMinute] = Stopwatch.GetTimestamp();
        _recoverAttempts = 0;
        _nextRecoverTimestamp = 0;
    }

    private bool TryRecover()
    {
        if (_recoveryAbandoned || Stopwatch.GetTimestamp() < _nextRecoverTimestamp)
        {
            // Nothing is presented to wait on: don't spin.
            Thread.Sleep(16);
            return false;
        }

        // The oldest of the last few losses is the slot the next one would take.
        if (_lossCount >= MaxLossesPerMinute &&
            Stopwatch.GetElapsedTime(_lossTimestamps[_lossCount % MaxLossesPerMinute]).TotalSeconds < 60)
        {
            Abandon($"lost {MaxLossesPerMinute} times within a minute");
            return false;
        }

        _recoverAttempts++;
        var start = Stopwatch.GetTimestamp();
        try
        {
            ReleaseDeviceObjects();

            // Creates below mark the device lost again if the new one goes too.
            _deviceLost = false;
            CreateDevice();
            CreateQueueAndList();
            CreateDescriptorHeaps();
            CreateSwapChain();
            CreateRootSignature();
            DepthResolvePipeline();
            CreateFrameResources();
            CreateSamplers();
            CreateWhiteTexture();
            var (textures, meshes, renderTextures) = RebuildResources();
            CreateTiming();
            CreatePresentInfo();
            PrepareList();
            if (_deviceLost)
                throw new InvalidOperationException("the new device was lost while resources were made again");

            Log.Info($"D3D12: device replaced in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms on {AdapterDescription}: " +
                     $"{textures} textures, {meshes} meshes, {renderTextures} render textures made again");
            PrepareDeclared(sceneOnly: false);
            _recoverAttempts = 0;
            Interlocked.Increment(ref _deviceGeneration);
            return true;
        }
        catch (Exception e)
        {
            _deviceLost = true;
            Log.Error($"D3D12: replacing the device failed (attempt {_recoverAttempts} of {MaxRecoverAttempts}): {e.Message}");
            ReleaseDeviceObjects();
            if (_recoverAttempts >= MaxRecoverAttempts)
                Abandon("no device could be made");
            else
                _nextRecoverTimestamp = Stopwatch.GetTimestamp() + (long)(RecoverRetrySeconds * Stopwatch.Frequency);
            return false;
        }
    }

    private void Abandon(string why)
    {
        if (_recoveryAbandoned)
            return;
        _recoveryAbandoned = true;
        Log.Error($"D3D12: giving up on the GPU device ({why}); quitting.");
        ReleaseDeviceObjects();
        Application.Quit();
    }

    // Everything made on the device, released; what the driver knows of each resource (and
    // its shadow) stays, for RebuildResources or Shutdown.
    private void ReleaseDeviceObjects()
    {
        ReleaseTiming();
        for (var f = 0; f < FrameCount; f++)
        {
            var releases = _releases[f];
            for (var i = 0; i < releases.Count; i++)
                Release(releases[i]);
            releases.Clear();
            _srvReleases[f].Clear();
            _frameFence[f] = 0;
        }
        FailReadbacks();

        _ahead?.Drop(null, static pso => Release(pso));
        _lossAhead = 0;     // of the device that goes: nothing is made ahead on it any more
        for (var i = 0; i < _shaders.Length; i++)
        {
            var info = _shaders[i];
            if (info == null) continue;
            foreach (var pso in info.Psos.Values)
                Release(pso);
            info.Psos.Clear();
        }
        DestroyDepthResolvePipeline();

        for (var i = 1; i < _meshes.Length; i++)
        {
            ref var mesh = ref _meshes[i];
            Release(ref mesh.Vertex.Resource);
            Release(ref mesh.Index.Resource);
            mesh.Vertex.Address = 0;
            mesh.Index.Address = 0;
        }
        for (var i = 0; i < _renderTextures.Length; i++)
        {
            ref var rt = ref _renderTextures[i];
            Release(ref rt.Msaa);
            // A single-sampled depth is its depth texture's resource, released below.
            if (rt.SampleCount > 1)
                Release(ref rt.Depth);
            rt.Depth = 0;
            rt.MsaaDepthSrv = -1;
        }
        for (var i = 0; i < _textures.Length; i++)
        {
            ref var tex = ref _textures[i];
            Release(ref tex.Resource);
            tex.Srv2D = -1;
            tex.SrvArray = -1;
        }

        Release(ref _whiteTexture);
        for (var f = 0; f < FrameCount; f++)
        {
            Release(ref _rings[f].Resource);
            _rings[f].Mapped = null;
            _rings[f].Offset = 0;
            _zeroUniform[f] = 0;
            _uniformEpoch++;
            Release(ref _globals[f].Resource);
            _globals[f].Mapped = null;
            _globals[f].Address = 0;
        }
        for (var i = 0; i < BackBufferCount; i++)
            Release(ref _backBuffers[i]);
        Release(ref _sceneDepth);
        Release(ref _sceneMsaa);
        _sceneDepthSrv = -1;

        Release(ref _rootSignature);
        Release(ref _srvHeap);
        Release(ref _samplerHeap);
        Release(ref _rtvHeap);
        Release(ref _dsvHeap);
        Release(ref _list);
        for (var i = 0; i < FrameCount; i++)
            Release(ref _allocators[i]);
        Release(ref _fence);
        Release(ref _swapChain);
        Release(ref _queue);
        Release(ref _infoQueue);
        Release(ref _device);
        Release(ref _adapter);
        Release(ref _factory);

        _frame = 0;
        _listId++;
        _state = default;
    }

    private (int Textures, int Meshes, int RenderTextures) RebuildResources()
    {
        int textures = 0, meshes = 0, renderTextures = 0;
        for (var i = 2; i < _nextTextureId; i++)
        {
            ref var tex = ref _textures[i];
            if (!tex.Live || tex.RenderTarget) continue;
            CreateTextureResource(ref tex);
            textures++;
        }
        for (var slot = 1; slot < _nextRenderTextureSlot; slot++)
        {
            if (_renderTextures[slot].Handle == 0) continue;
            CreateRenderTextureResources(slot);
            renderTextures++;
        }
        for (var i = 1; i < _nextMeshId; i++)
        {
            if (!_meshes[i].Live) continue;
            CreateMeshBuffers(ref _meshes[i]);
            meshes++;
        }
        return (textures, meshes, renderTextures);
    }

    // Success codes from Present other than S_OK, and failures that aren't a lost device.
    private void PresentResult(int hr)
    {
        var occluded = hr == DXGI_STATUS_OCCLUDED;
        if (occluded != _occluded)
        {
            _occluded = occluded;
            Log.Info(occluded
                ? "D3D12: window occluded; frames are still drawn, not shown"
                : "D3D12: window visible again");
        }
        if (hr < 0 && _presentErrorsLogged < 8)
        {
            _presentErrorsLogged++;
            Log.Error($"D3D12: Present failed (0x{hr:X8} {ErrorName(hr)})");
        }

        var now = Stopwatch.GetTimestamp();
        if (occluded && Graphics.PaceOccluded)
        {
            var elapsedMs = (now - _lastPresentTimestamp) * 1000.0 / Stopwatch.Frequency;
            if (elapsedMs >= 0 && elapsedMs < OccludedFrameMs)
            {
                var asked = (int)(OccludedFrameMs - elapsedMs);
                Thread.Sleep(asked);
                var slept = Stopwatch.GetTimestamp();
                FrameProfiler.NoteSleep(asked, slept - now);
                now = slept;
            }
        }
        _lastPresentTimestamp = now;
    }

#if DEBUG || NOZ_DIAGNOSTICS
    // --test-device-removed <frame>[,<frame>...]: removes the device at those frames (counted
    // by BeginFrame), to see the game recover; RequestDeviceRemovedTest does it at the next
    // frame (the host's diag command gpu_remove). Not in shipping builds.
    private int[] _testRemoveFrames = [];
    private int _testFrame;
    private volatile bool _testRemoveRequested;

    public void RequestDeviceRemovedTest() => _testRemoveRequested = true;

    private void InitDeviceLostTest()
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] != "--test-device-removed")
                continue;
            var parts = args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var frames = new List<int>(parts.Length);
            foreach (var part in parts)
                if (int.TryParse(part, out var frame) && frame > 0)
                    frames.Add(frame);
            _testRemoveFrames = frames.ToArray();
            Log.Warning($"D3D12: --test-device-removed: the device will be removed at frame {string.Join(", ", _testRemoveFrames)}");
        }
    }

    private void DeviceLostTestFrame()
    {
        _testFrame++;
        if (_testRemoveRequested)
        {
            _testRemoveRequested = false;
            SimulateDeviceRemoved();
        }
        for (var i = 0; i < _testRemoveFrames.Length; i++)
            if (_testRemoveFrames[i] == _testFrame)
                SimulateDeviceRemoved();
    }

    // ID3D12Device5::RemoveDevice: the device goes as it would on a GPU fault, and the next
    // Present (or fence) reports it. Called between BeginFrame and EndFrame.
    private void SimulateDeviceRemoved()
    {
        if (_device == 0 || _deviceLost)
            return;
        if (Query(_device, IID_Device5, out var device5))
        {
            Log.Warning($"D3D12: removing the device for a test (frame {_testFrame})");
            RemoveDevice(device5);
            Release(device5);
        }
        else
        {
            Log.Warning("D3D12: ID3D12Device5 is not available; the device can't be removed for a test");
        }
    }
#else
    private void InitDeviceLostTest() { }
    private void DeviceLostTestFrame() { }
#endif
}
