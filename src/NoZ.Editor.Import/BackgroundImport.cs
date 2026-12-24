//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The queue of heavy background imports (native levels, IBackgroundImportDocument; a level
//  editor's piece loads). In the interactive editor a stale .level (saved, or a piece, palette
//  or entity it reads saved) is read, assembled and built on a worker, one at a time, while the
//  editor keeps drawing; only the writing of the asset runs on the editor thread. The
//  command-line import (Project.ImportAll) exports synchronously through Document.Export, the
//  same two steps back to back.
//

using System.Diagnostics;
using NoZ;
using NoZ.Editor;

namespace NoZ.Editor.Graphics3D;

internal static class BackgroundImport
{
    // One at a time: waiting here, not on a worker thread, keeps a startup's dozens of queued
    // imports off the pool.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static int _waiting;

    // prepare runs on a worker and returns what the editor thread runs to write the asset.
    public static async Task<BackgroundImportResult> PrepareAsync(Document document,
        Func<CancellationToken, Action<string, PropertySet>> prepare, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _waiting);
        try
        {
            try { await Gate.WaitAsync(cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return BackgroundImportResult.Canceled; }
            try
            {
                var start = Stopwatch.GetTimestamp();
                var result = await BackgroundImportResult.PrepareAsync(() => prepare(cancellationToken), cancellationToken).ConfigureAwait(false);
                if (result.Export != null)
                {
                    var waiting = Volatile.Read(ref _waiting) - 1;
                    Log.Info($"Background import: prepared {document.Name} in the background in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms" +
                             (waiting > 0 ? $", {waiting} more waiting" : ""));
                }
                return result;
            }
            finally { Gate.Release(); }
        }
        finally { Interlocked.Decrement(ref _waiting); }
    }

    // Other heavy work in the background (a level editor loading its pieces), in the same queue
    // as the imports, so it never jumps ahead of an import. Throws OperationCanceledException
    // when cancelled.
    public static async Task<T> RunAsync<T>(Func<CancellationToken, T> work, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { return await Task.Run(() => work(cancellationToken), cancellationToken).ConfigureAwait(false); }
        finally { Gate.Release(); }
    }
}
