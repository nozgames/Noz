//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;

namespace NoZ.Engine.Tests;

// Builds triangle soups for collision tests. Triangles are oriented so their winding normal
// faces the requested direction; grids share vertices (as an exported mesh would).
internal sealed class TriangleSoup
{
    public readonly List<Vector3> Positions = new();
    public readonly List<uint> Indices = new();

    public int TriangleCount => Indices.Count / 3;

    private uint Vertex(Vector3 p)
    {
        Positions.Add(p);
        return (uint)(Positions.Count - 1);
    }

    private void Tri(uint a, uint b, uint c, Vector3 facing)
    {
        var n = Vector3.Cross(Positions[(int)b] - Positions[(int)a], Positions[(int)c] - Positions[(int)a]);
        if (Vector3.Dot(n, facing) < 0f)
            (b, c) = (c, b);
        Indices.Add(a);
        Indices.Add(b);
        Indices.Add(c);
    }

    public TriangleSoup Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 facing)
    {
        Tri(Vertex(a), Vertex(b), Vertex(c), facing);
        return this;
    }

    // A parallelogram origin + [0..1] * u + [0..1] * v cut into nu x nv cells of two triangles,
    // facing cross(u, v) (or its opposite when flip). Diagonals alternate so edges run in
    // several directions.
    public TriangleSoup Grid(Vector3 origin, Vector3 u, Vector3 v, int nu, int nv, bool flip = false)
    {
        var facing = Vector3.Cross(u, v) * (flip ? -1f : 1f);
        var first = (uint)Positions.Count;
        for (var j = 0; j <= nv; j++)
        for (var i = 0; i <= nu; i++)
            Positions.Add(origin + u * ((float)i / nu) + v * ((float)j / nv));

        uint Index(int i, int j) => first + (uint)(j * (nu + 1) + i);
        for (var j = 0; j < nv; j++)
        for (var i = 0; i < nu; i++)
        {
            var a = Index(i, j);
            var b = Index(i + 1, j);
            var c = Index(i + 1, j + 1);
            var d = Index(i, j + 1);
            if (((i + j) & 1) == 0)
            {
                Tri(a, b, c, facing);
                Tri(a, c, d, facing);
            }
            else
            {
                Tri(a, b, d, facing);
                Tri(b, c, d, facing);
            }
        }
        return this;
    }

    public TriangleSoup Quad(Vector3 origin, Vector3 u, Vector3 v, bool flip = false) => Grid(origin, u, v, 1, 1, flip);

    // Axis-aligned box as a closed mesh, outward facing (inward when inward). Each face is cut
    // into n x n cells. Faces don't share vertices, but positions coincide exactly, so the
    // builder welds them into a closed mesh.
    public TriangleSoup Box(Vector3 min, Vector3 max, int n = 1, bool inward = false)
    {
        var s = max - min;
        var x = new Vector3(s.X, 0, 0);
        var y = new Vector3(0, s.Y, 0);
        var z = new Vector3(0, 0, s.Z);
        // Each face: origin, u, v with cross(u, v) pointing outward.
        Grid(min, z, y, n, n, inward);                       // -X: cross(z, y) = -x
        Grid(min + x, y, z, n, n, inward);                   // +X
        Grid(min, x, z, n, n, inward);                       // -Y: cross(x, z) = -y
        Grid(min + y, z, x, n, n, inward);                   // +Y
        Grid(min, y, x, n, n, inward);                       // -Z: cross(y, x) = -z
        Grid(min + z, x, y, n, n, inward);                   // +Z
        return this;
    }

    public CollisionMesh Build() => Build(Matrix4x4.Identity);

    public CollisionMesh Build(Matrix4x4 transform) =>
        CollisionMesh.Build(Positions.ToArray(), Indices.ToArray(), transform);

    public int AddToWorld(int id = 0, uint contents = 1) =>
        CollisionWorld.AddMesh(Positions.ToArray(), Indices.ToArray(), Matrix4x4.Identity, id, contents);
}
