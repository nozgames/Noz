//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using NoZ.Platform;

namespace NoZ;

public class GraphicsConfig 
{
    public const int DefaultMaxGlobalSnapshots = 1024;
    public const int DefaultMaxMeshes = 256;

    public bool Vsync { get; init; } = true;
    // MSAA samples of the scene pass (and of the offscreen frame for captures and RenderScale);
    // Graphics.SceneSampleCount changes it while running.
    public int SceneSampleCount { get; init; } = 1;
    /// <summary>Hands each frame's draws to the driver and presents it on a thread of its
    /// own, while the main thread goes on to the next frame (Graphics.RenderThread.cs).
    /// Whatever uses the driver from the main thread meanwhile waits for it.</summary>
    public bool RenderThread { get; init; } = false;
    public int MaxDrawCommands { get; init; } = 16384;
    public int MaxBatches { get; init; } = 4096;
    // Glyphs the text renderer can draw in one frame (at most 16383, the 16-bit
    // index limit). Glyphs past the limit are dropped with a warning.
    public int MaxTextGlyphs { get; init; } = 4096;
    /// <summary>Frame-wide instance capacity per vertex format, shared by all views and flushes.
    /// Native CPU and GPU pages grow geometrically on demand and are retained until shutdown.
    /// Retained capacity per format is less than three times this limit (less than twice
    /// for power-of-two limits). Each page also consumes one MaxMeshes slot.</summary>
    public int MaxInstancesPerFrame { get; init; } = 65536;
    /// <summary>Frame-wide resident instance draw limit across all views and passes.
    /// Buffers are owned and budgeted by their callers. Excess draws return false.</summary>
    public int MaxPersistentInstancesPerFrame { get; init; } = 4194304;
    /// <summary>
    /// Maximum number of unique projection/draw-parameter snapshots that may be
    /// submitted in one frame. CPU snapshot/lookup storage is preallocated;
    /// driver uniform buffers are created lazily as they are used.
    /// </summary>
    public int MaxGlobalSnapshots { get; init; } = DefaultMaxGlobalSnapshots;
    /// <summary>
    /// Maximum number of GPU mesh resources that may be alive at once.
    /// </summary>
    public int MaxMeshes { get; init; } = DefaultMaxMeshes;
    public required IGraphicsDriver Driver { get; init; }
    public float PixelsPerUnit { get; init; } = 64.0f;
    public bool HDR { get; init; } = false;
}
