//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

namespace NoZ.Platform.Metal;

// What the driver did since it started, for diagnostics (the game's "metal" query): plain
// counters bumped as draws are submitted or dropped, read on request.
public unsafe partial class MetalGraphicsDriver
{
    public struct Counters
    {
        public long Draws;
        public long DroppedUnbound;     // no shader, mesh, index buffer or encoder
        public long DroppedScissor;     // the scissor left nothing of the pass
        public long DroppedPipeline;    // the pipeline could not be made
        public long DepthCopies;
        public long DepthCopiesSkipped; // asked outside a pass with depth
        public long FramesPresented;
        public long FramesOffscreen;    // no drawable from the window
        public long GpuMarks;           // Graphics.GpuMark calls the driver took
    }

    private Counters _stats;

    public Counters Stats => _stats;

    public bool DrawingToWindow => !_drawableMissing;

    // Draws submitted per shader (name, draws), for diagnostics; allocates.
    public List<(string Name, long Draws)> DrawsByShader()
    {
        var list = new List<(string, long)>();
        foreach (var shader in _shaders)
            if (shader != null)
                list.Add((shader.Name, shader.Draws));
        return list;
    }
}
