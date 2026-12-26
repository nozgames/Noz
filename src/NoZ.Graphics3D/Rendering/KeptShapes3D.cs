//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ;

// Boxes, lines, quads and rings that stand still, in a mesh of their own: built and sent once (Shapes3D.Keep) and drawn
// each frame by their number (Shapes3D.Draw), looking as if they were added anew. Dispose frees the mesh.
public sealed class KeptShapes3D : IDisposable
{
    internal RenderMesh Mesh;
    internal Vector3 Middle;            // where they ask a level's probes for their light, as added ones do

    public int VertexCount { get; internal set; }
    public int IndexCount { get; internal set; }
    public Vector3 BoundsMin { get; internal set; }
    public Vector3 BoundsMax { get; internal set; }
    public bool IsEmpty => IndexCount == 0;

    public void Dispose()
    {
        if (Mesh.Handle != nuint.Zero) Graphics.DestroyMesh(Mesh);
        Mesh = default;
        (VertexCount, IndexCount) = (0, 0);
    }
}
