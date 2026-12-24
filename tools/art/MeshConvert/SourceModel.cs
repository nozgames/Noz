//
//  What a reader (Glb.cs, Fbx/FbxModel.cs) hands the converter, whatever the file was: the surface
//  in .mesh space (metres, Y up, the front toward +Z) with a UV per corner and a material per
//  face, the materials' base colours, and a rig when the file has one. A GLB's faces are
//  triangles; an FBX's are the polygons it was modelled with.
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert;

public sealed class ModelMaterial
{
    public string Name = "";
    public Vector4 BaseColorFactor = Vector4.One;
    public Image<Rgba32>? BaseColor;            // the decoded base colour texture, or null
}

public sealed class SourceModel
{
    public string Format = "glb";                 // glb | fbx
    public PolyMesh Mesh = new();                 // Source: per vertex, its place in Weights
    public List<ModelMaterial> Materials = [];
    public List<string> Notes = [];
    public int Meshes;
    public int SourceTriangles, SourceQuads, SourceNgons;   // the faces as the file has them
    // A skinned model: the skin's joints and clips, and per source vertex its joints (into
    // Skin.Names) and weights as the file has them; null where a vertex has none.
    public GlbSkin? Skin;
    public List<(int Joint, float Weight)[]?> Weights = [];

    public int SourceFaces => SourceTriangles + SourceQuads + SourceNgons;

    public static SourceModel FromGlb(GlbModel glb) => new()
    {
        Mesh = PolyMesh.FromGlb(glb), Materials = glb.Materials, Notes = glb.Notes, Meshes = glb.Meshes,
        SourceTriangles = glb.TriangleCount, Skin = glb.Skin, Weights = glb.Weights,
    };
}
