//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Reading a render texture back as this frame leaves it: ReadRenderTextureAsync is called while
//  the frame is recorded (after the pass that draws the target), and the copy is made once the
//  frame has been handed to the GPU, so it holds what the frame drew. The task completes a frame
//  or two later, on the main thread, when the driver has the pixels (its BeginFrame / EndFrame).
//  For a selection pass's ids (TextureFormat.R32UInt), a probe, a test. A frame with a readback
//  is drawn on this thread, not handed to the render thread.
//
//  The bytes are the texture's texels, tightly packed, top row first: four a texel for R32UInt
//  (little-endian uints) and BGRA8 / RGBA8 (as RGBA), eight for RGBA16F. A frame that is not
//  drawn (the window minimized) fails the readback: what it was to read was never drawn.
//
//  Tooling and editor use: it allocates (the task, the pixels).
//

namespace NoZ;

public static partial class Graphics
{
    private static readonly List<(RenderTexture Target, TaskCompletionSource<byte[]> Result)> _readbackRequests = [];

    public static Task<byte[]> ReadRenderTextureAsync(RenderTexture target)
    {
        ArgumentNullException.ThrowIfNull(target);
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (target.Handle == 0)
        {
            tcs.SetException(new InvalidOperationException("ReadRenderTextureAsync: the render texture has no target"));
            return tcs.Task;
        }
        _readbackRequests.Add((target, tcs));
        return tcs.Task;
    }

#if NOZ_DIAGNOSTICS
    // Between frames (FrameOpen false): waits for the GPU until every readback and frame capture
    // whose frame has been drawn is answered, so a caller has the pixels without drawing another
    // frame. Tooling: it stalls the GPU for a frame's time.
    public static void FinishReadbacks()
    {
        if (FrameOpen) throw new InvalidOperationException("FinishReadbacks: called inside a frame");
        Driver.FinishReadbacks();
    }
#endif

    private static bool HasReadbackRequests => _readbackRequests.Count > 0;

    // After the frame went to the driver: the copies go in after its commands.
    private static void IssueReadbacks()
    {
        if (_readbackRequests.Count == 0) return;
        foreach (var (target, result) in _readbackRequests)
        {
            if (target.Handle == 0)
            {
                result.TrySetException(new InvalidOperationException("ReadRenderTextureAsync: the render texture was released before the frame ended"));
                continue;
            }
            Task<byte[]> read;
            try
            {
                read = _driver.ReadRenderTexturePixelsAsync(target.Handle);
            }
            catch (Exception e)
            {
                result.TrySetException(e);
                continue;
            }
            Interlocked.Increment(ref _captureReadbacks);
            read.ContinueWith(task =>
            {
                Interlocked.Decrement(ref _captureReadbacks);
                if (task.IsFaulted) result.TrySetException(task.Exception!.InnerExceptions);
                else if (task.IsCanceled) result.TrySetCanceled();
                else result.TrySetResult(task.Result);
            }, TaskContinuationOptions.ExecuteSynchronously);
        }
        _readbackRequests.Clear();
    }

    // A frame that was never drawn: its readbacks have nothing to read.
    private static void FailReadbacks()
    {
        if (_readbackRequests.Count == 0) return;
        foreach (var (_, result) in _readbackRequests)
            result.TrySetException(new InvalidOperationException("ReadRenderTextureAsync: the frame was not drawn"));
        _readbackRequests.Clear();
    }
}
