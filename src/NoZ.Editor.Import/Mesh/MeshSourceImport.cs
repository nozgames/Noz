//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh document's import of its source (MeshDocument.SourceImport): the one import of the
//  file this session, made when the file, its .meta or a dependency (a .mesh's palette) changes,
//  by the export, or on a worker the first time something needs it while the library is current
//  (MeshDocument.RequestSourceImport: a prop in another mesh's editor, a thumbnail of a mesh that
//  isn't exported). Everything else reads it: nothing imports a document's file on its own.
//  Never changed once made (a new one replaces it, SourceImportRevision counts them), so any
//  number of readers share its arrays.
//
//  Mesh is the importer's output before the .meta's [mesh] options (yaw, height, origin: a
//  prop's don't apply); a .mesh's has Sources, each vertex's source vertex (-1: a socket's), so a
//  skinned prop is skinned by its rig's weights and Wireframe draws its polygon edges. A .mesh's
//  also has TriangleFaces, the source face of each triangle of the indices (the mesh editor's
//  Body draws a parent's import without the faces an item hides, MeshBodyPreview).
//

namespace NoZ.Editor.Graphics3D;

public sealed class MeshSourceImport
{
    public required ImportedMesh Mesh { get; init; }
    public int[]? Sources { get; init; }
    // The face (its index in Source.Faces) each triangle of Mesh.Indices is made from.
    public int[]? TriangleFaces { get; init; }
    // The .mesh as imported (resolved: a variant on its parent, its props' bones in), null for
    // other sources; a reader checks its geometry is the one it holds (MeshPropBinding).
    public MeshFile? Source { get; init; }
    public IReadOnlyList<MeshDiagnostic>? Diagnostics { get; init; }
    public double Milliseconds { get; init; }

    // Whether this import is of the geometry a holder resolved for its prop (the same vertices
    // and faces; a rigged one's sources inside its rig).
    public bool Fits(MeshFile mesh)
    {
        if (Source == null) return false;
        if (Source.Vertices.Count != mesh.Vertices.Count || Source.FaceCount != mesh.FaceCount) return false;
        if (Sources == null || Sources.Length != Mesh.Vertices.Length) return !mesh.IsRigged;
        var count = mesh.Vertices.Count;
        foreach (var s in Sources)
            if (s >= count) return false;
        return true;
    }
}
