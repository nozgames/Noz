//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Overlay triangles (the face3d shader in assets/graphics3d/shader): a FaceMesh3D holds
//  triangles whose corners carry a colour and an id (FaceVertex3D), for a mesh editor's faces.
//
//    Draw        the face3d shader: the colours alpha blended over the shaded surface (a selected
//                face's tint), depth-tested without writing and pulled toward the eye by the
//                view's depth offset as the lines and dots are (Overlay3D.cs), or see-through.
//    DrawSelect  into a selection pass (SelectBuffer3D) with select_face3d: writes depth (what the
//                pass's lines and dots then test) and the id base plus each corner's id, or 0
//                (SelectView3D.Select.y 0: the faces only hide what is behind them).
//
//  Static (made once, Create) or dynamic (Update rewrites the vertices and the indices, e.g. the
//  triangles of the selected faces only); 32-bit indices.
//
//      var faces = FaceMesh3D.Create("faces", vertices, indices);
//      Graphics.SetShader(face3d); Graphics.SetBlendMode(BlendMode.Alpha);
//      faces.Draw(viewProjection, view);
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct FaceVertex3D : IVertex
{
    public Vector3 Position;
    public int Id;              // the selection pass's id, less the id base (a face's index)
    public Vector4 Color;

    public FaceVertex3D(Vector3 position, int id, Color color)
    {
        Position = position;
        Id = id;
        Color = color.ToVector4();
    }

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<FaceVertex3D>(),
        Attributes =
        [
            new VertexAttribute(0, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<FaceVertex3D>(nameof(Position))),
            new VertexAttribute(1, 1, VertexAttribType.Int, (int)Marshal.OffsetOf<FaceVertex3D>(nameof(Id))),
            new VertexAttribute(2, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<FaceVertex3D>(nameof(Color))),
        ]
    };
}

public sealed class FaceMesh3D : IDisposable
{
    public const string ShaderName = "face3d";
    public const string SelectShaderName = "select_face3d";

    private RenderMesh _mesh;

    public int VertexCapacity { get; }
    public int IndexCapacity { get; }
    public int IndexCount { get; private set; }

    private FaceMesh3D(RenderMesh mesh, int vertices, int indices)
    {
        _mesh = mesh;
        VertexCapacity = vertices;
        IndexCapacity = indices;
    }

    // Room for `vertices` and `indices`, filled with the given ones (any fewer); null without room.
    public static FaceMesh3D? Create(string name, ReadOnlySpan<FaceVertex3D> vertices, ReadOnlySpan<uint> indices,
        int vertexCapacity = 0, int indexCapacity = 0, bool dynamic = false)
    {
        vertexCapacity = Math.Max(vertexCapacity, vertices.Length);
        indexCapacity = Math.Max(indexCapacity, indices.Length);
        if (vertexCapacity == 0 || indexCapacity == 0) return null;
        var mesh = Graphics.CreateMesh<FaceVertex3D>(vertexCapacity, indexCapacity, dynamic ? BufferUsage.Dynamic : BufferUsage.Static, name, MeshIndexFormat.UInt32);
        var faces = new FaceMesh3D(mesh, vertexCapacity, indexCapacity);
        faces.Update(vertices, indices);
        return faces;
    }

    // New vertices and triangles (within the capacity), before this mesh draws this frame.
    public void Update(ReadOnlySpan<FaceVertex3D> vertices, ReadOnlySpan<uint> indices)
    {
        if (_mesh.Handle == nuint.Zero) return;
        if (vertices.Length > VertexCapacity || indices.Length > IndexCapacity)
            throw new ArgumentOutOfRangeException(nameof(vertices), "FaceMesh3D: more than its capacity");
        IndexCount = indices.Length;
        if (vertices.Length > 0 || indices.Length > 0)
            Graphics.UpdateMesh(_mesh, vertices, indices);
    }

    // With the caller's shader (face3d), blend mode and layer.
    public void Draw(in Matrix4x4 viewProjection, in OverlayView3D view, ushort order = 0)
    {
        if (_mesh.Handle == nuint.Zero || IndexCount == 0) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(IndexCount, 0, order);
    }

    // Into a selection pass with select_face3d (SelectBuffer3D).
    public void DrawSelect(in Matrix4x4 viewProjection, in SelectView3D view, ushort order = 0)
    {
        if (_mesh.Handle == nuint.Zero || IndexCount == 0) return;
        Graphics.SetDrawParameters(view);
        Graphics.SetViewProjection(viewProjection);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(IndexCount, 0, order);
    }

    public void Dispose()
    {
        if (_mesh.Handle == nuint.Zero) return;
        Graphics.DestroyMesh(_mesh);
        _mesh = default;
    }
}
