//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ;

public sealed class CapturedFrame(int width, int height, byte[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;

    // Tightly packed RGBA8, top row first.
    public byte[] Pixels { get; } = pixels;
}

public static partial class Graphics
{
    private static readonly List<TaskCompletionSource<CapturedFrame>> _captureRequests = [];
    private static readonly List<TaskCompletionSource<CapturedFrame>> _captureActive = [];
    private static RenderTexture? _captureRT;
    private static int _captureReadbacks;   // readbacks in flight; the driver completes them in Begin/EndFrame

    // Captures the next fully drawn frame, UI included. The frame is drawn into an
    // offscreen target which is read back once the frame has been submitted.
    //
    // Capturing is tooling: what it allocates on the main thread inside a frame (the target, the
    // readback, the pixels, releasing the waiters) is reported through DiagHooks.AddWorkBytes,
    // so per-frame allocation checks and 'perf' don't count it as the game's.
    public static Task<CapturedFrame> CaptureFrameAsync()
    {
        var tcs = new TaskCompletionSource<CapturedFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_captureRequests)
            _captureRequests.Add(tcs);
        return tcs.Task;
    }

    private static RenderTexture? BeginCapture(int width, int height)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        lock (_captureRequests)
        {
            if (_captureRequests.Count == 0 || _captureActive.Count > 0)
                return null;
            _captureActive.AddRange(_captureRequests);
            _captureRequests.Clear();
        }

        // With depth and the scene's samples, like the scene pass it stands in for, so 3D draws
        // are tested and antialiased the same (resolved when its pass ends, before the readback).
        _captureRT = RenderTexturePool.Acquire(width, height, SceneSampleCount, TextureFormat.BGRA8, depth: true);
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
        return _captureRT;
    }

    // A frame that was never drawn hands its requests to the next one.
    private static void CancelCapture()
    {
        if (_captureRT == null) return;
        _captureRT = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        lock (_captureRequests)
        {
            _captureRequests.InsertRange(0, _captureActive);
            _captureActive.Clear();
        }
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // A captured frame is drawn offscreen and blitted to the screen only because of the capture.
    private static void BlitCaptureRT()
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        BlitInternalRT();
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // The driver completes readbacks in its BeginFrame and EndFrame (copying the pixels out and
    // releasing the waiters); while one of ours is in flight, what they allocate is the capture's.
    private static bool CaptureReadbackPending => Volatile.Read(ref _captureReadbacks) > 0;

    private static bool DriverBeginFrame()
    {
        if (!CaptureReadbackPending)
            return _driver.BeginFrame();
        var before = GC.GetAllocatedBytesForCurrentThread();
        var begun = _driver.BeginFrame();
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
        return begun;
    }

    private static void DriverEndFrame()
    {
        if (!CaptureReadbackPending)
        {
            _driver.EndFrame();
            return;
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        _driver.EndFrame();
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    // The lambda below captures locals, so the compiler allocates its closure at the start of
    // whatever method declares them. Keeping that in a method of its own leaves the every-frame
    // "nothing to capture" path allocation-free.
    private static void EndCapture()
    {
        var rt = _captureRT;
        if (rt == null) return;
        _captureRT = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        CompleteCapture(rt);
        DiagHooks.AddWorkBytes(GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static void CompleteCapture(RenderTexture rt)
    {
        TaskCompletionSource<CapturedFrame>[] requests;
        lock (_captureRequests)
        {
            requests = [.. _captureActive];
            _captureActive.Clear();
        }

        var width = rt.Width;
        var height = rt.Height;
        Task<byte[]> readback;
        try
        {
            readback = _driver.ReadRenderTexturePixelsAsync(rt.Handle);
        }
        catch (Exception e)
        {
            foreach (var request in requests)
                request.TrySetException(e);
            return;
        }

        Interlocked.Increment(ref _captureReadbacks);
        readback.ContinueWith(task =>
        {
            Interlocked.Decrement(ref _captureReadbacks);
            foreach (var request in requests)
            {
                if (task.IsFaulted)
                    request.TrySetException(task.Exception!.InnerExceptions);
                else if (task.Result.Length != width * height * 4)
                    request.TrySetException(new InvalidOperationException($"Frame capture returned {task.Result.Length} bytes, expected {width * height * 4}"));
                else
                    request.TrySetResult(new CapturedFrame(width, height, task.Result));
            }
        }, TaskContinuationOptions.ExecuteSynchronously);
    }
}
