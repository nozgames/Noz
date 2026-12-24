//
//  The fbx command end to end on ASCII FBX files made here, laid out as a generator's are (Y up in the
//  settings, the geometry Z up under a node turned -90 degrees about X): a box of 6 quads painted
//  half wood and half iron comes out as 6 quad faces on the right two gradients, standing where a
//  GLB of it would; polygons of any size stay the faces they are; and the editor reads the result.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.Fbx;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class FbxModelTests
{
    private static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    // The picture: its top half wood, its bottom half iron (so a v read upside down swaps them).
    private static byte[] Picture()
    {
        using var image = new Image<Rgba32>(8, 8);
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                image[x, y] = y < 4 ? new Rgba32(0x5e, 0x37, 0x17) : new Rgba32(0x44, 0x41, 0x3e);
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        return png.ToArray();
    }

    // An ASCII FBX 7.4 of one mesh under one node. `embed`: the picture inside the file, as the FBX
    // SDK writes one (`Content: ,` and base64 text after); else only its name, the file beside it.
    // `picture`: a PNG of the caller's in place of the wood and iron one (PlanarTests, PaintTests).
    internal static string FbxText(IReadOnlyList<Vector3> vertices, IReadOnlyList<int[]> polygons, IReadOnlyList<Vector2> uvs, IReadOnlyList<int> uvIndex,
        string uvMapping, string rotation, string scaling, double unit, bool embed, byte[]? picture = null)
    {
        var index = new List<string>();
        foreach (var polygon in polygons)
            for (var k = 0; k < polygon.Length; k++)
                index.Add((k == polygon.Length - 1 ? -polygon[k] - 1 : polygon[k]).ToString(CultureInfo.InvariantCulture));
        var s = new StringBuilder();
        s.Append("; FBX 7.4.0 project file\n");
        s.Append("FBXHeaderExtension:  {\n\tFBXHeaderVersion: 1003\n\tFBXVersion: 7400\n\tCreator: \"MeshConvert tests\"\n}\n");
        s.Append("GlobalSettings:  {\n\tVersion: 1000\n\tProperties70:  {\n");
        s.Append("\t\tP: \"UpAxis\", \"int\", \"Integer\", \"\",1\n\t\tP: \"UpAxisSign\", \"int\", \"Integer\", \"\",1\n");
        s.Append("\t\tP: \"FrontAxis\", \"int\", \"Integer\", \"\",2\n\t\tP: \"FrontAxisSign\", \"int\", \"Integer\", \"\",1\n");
        s.Append("\t\tP: \"CoordAxis\", \"int\", \"Integer\", \"\",0\n\t\tP: \"CoordAxisSign\", \"int\", \"Integer\", \"\",1\n");
        s.Append($"\t\tP: \"UnitScaleFactor\", \"double\", \"Number\", \"\",{N(unit)}\n\t}}\n}}\n");
        s.Append("Objects:  {\n");
        s.Append("\tGeometry: 1000, \"Geometry::box\", \"Mesh\" {\n");
        s.Append($"\t\tVertices: *{vertices.Count * 3} {{\n\t\t\ta: {string.Join(",", vertices.Select(v => $"{N(v.X)},{N(v.Y)},{N(v.Z)}"))}\n\t\t}}\n");
        s.Append($"\t\tPolygonVertexIndex: *{index.Count} {{\n\t\t\ta: {string.Join(",", index)}\n\t\t}}\n");
        s.Append("\t\tLayerElementUV: 0 {\n\t\t\tVersion: 101\n\t\t\tName: \"UVMap\"\n");
        s.Append($"\t\t\tMappingInformationType: \"{uvMapping}\"\n\t\t\tReferenceInformationType: \"{(uvIndex.Count > 0 ? "IndexToDirect" : "Direct")}\"\n");
        s.Append($"\t\t\tUV: *{uvs.Count * 2} {{\n\t\t\t\ta: {string.Join(",", uvs.Select(t => $"{N(t.X)},{N(t.Y)}"))}\n\t\t\t}}\n");
        if (uvIndex.Count > 0) s.Append($"\t\t\tUVIndex: *{uvIndex.Count} {{\n\t\t\t\ta: {string.Join(",", uvIndex)}\n\t\t\t}}\n");
        s.Append("\t\t}\n");
        s.Append("\t\tLayerElementMaterial: 0 {\n\t\t\tVersion: 101\n\t\t\tName: \"\"\n\t\t\tMappingInformationType: \"AllSame\"\n");
        s.Append("\t\t\tReferenceInformationType: \"IndexToDirect\"\n\t\t\tMaterials: *1 {\n\t\t\t\ta: 0\n\t\t\t}\n\t\t}\n");
        s.Append("\t}\n");
        s.Append("\tModel: 2000, \"Model::box_node\", \"Mesh\" {\n\t\tVersion: 232\n\t\tProperties70:  {\n");
        if (rotation.Length > 0) s.Append($"\t\t\tP: \"Lcl Rotation\", \"Lcl Rotation\", \"\", \"A\",{rotation}\n");
        if (scaling.Length > 0) s.Append($"\t\t\tP: \"Lcl Scaling\", \"Lcl Scaling\", \"\", \"A\",{scaling}\n");
        s.Append("\t\t}\n\t}\n");
        s.Append("\tMaterial: 3000, \"Material::paint\", \"\" {\n\t\tVersion: 102\n\t\tProperties70:  {\n");
        s.Append("\t\t\tP: \"DiffuseColor\", \"Color\", \"\", \"A\",0.8,0.8,0.8\n\t\t}\n\t}\n");
        s.Append("\tTexture: 4000, \"Texture::base_color_texture\", \"\" {\n\t\tType: \"TextureVideoClip\"\n");
        s.Append("\t\tFileName: \"/mnt/somewhere/else/box.fbm/Color.png\"\n\t\tRelativeFilename: \"box.fbm/Color.png\"\n\t}\n");
        s.Append("\tVideo: 5000, \"Video::Color\", \"Clip\" {\n\t\tType: \"Clip\"\n");
        s.Append("\t\tFilename: \"/mnt/somewhere/else/box.fbm/Color.png\"\n\t\tRelativeFilename: \"box.fbm/Color.png\"\n");
        if (embed)
        {
            // In two pieces, as a long one is written.
            var text = System.Convert.ToBase64String(picture ?? Picture());
            var cut = text.Length / 2 / 4 * 4;
            s.Append($"\t\tContent: ,\n\t\t\"{text[..cut]}\",\n\t\t\"{text[cut..]}\"\n");
        }
        s.Append("\t}\n}\n");
        s.Append("Connections:  {\n\tC: \"OO\",2000,0\n\tC: \"OO\",1000,2000\n\tC: \"OO\",3000,2000\n");
        s.Append("\tC: \"OP\",4000,3000, \"DiffuseColor\"\n\tC: \"OO\",5000,4000\n}\n");
        return s.ToString();
    }

    // A box 1 x 2 x 3 in the geometry's own space (Z up, its front toward -Y, as Blender models)
    // around (2, -1, 4): 8 vertices, 6 quads wound outward. Its front (-Y), top (+Z) and right
    // (+X) are wood, the rest iron.
    private static string BoxFbx(bool embed, bool unitInSettings = false)
    {
        var centre = new Vector3(2, -1, 4);
        var half = new Vector3(0.5f, 1f, 1.5f);
        var vertices = new List<Vector3>();
        for (var i = 0; i < 8; i++)
            vertices.Add(centre + half * new Vector3((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1));
        int[][] polygons = [[0, 1, 5, 4], [4, 5, 7, 6], [1, 3, 7, 5], [3, 2, 6, 7], [0, 2, 3, 1], [0, 4, 6, 2]];
        // FBX's v runs up the picture: wood (the top half) is v over 0.5.
        Vector2[] uvs =
        [
            new(0.2f, 0.6f), new(0.8f, 0.6f), new(0.8f, 0.9f), new(0.2f, 0.9f),
            new(0.2f, 0.1f), new(0.8f, 0.1f), new(0.8f, 0.4f), new(0.2f, 0.4f),
        ];
        var uvIndex = new List<int>();
        for (var f = 0; f < 6; f++)
            for (var k = 0; k < 4; k++) uvIndex.Add((f < 3 ? 0 : 4) + k);
        // The two layouts met: a node scaled 100 in a file of centimetres, or no scale in a file of metres.
        return FbxText(vertices, polygons, uvs, uvIndex, "ByPolygonVertex", "-90,0,0", unitInSettings ? "" : "100,100,100", unitInSettings ? 100 : 1, embed);
    }

    private static (ConvertOptions Options, JsonObject Result, string Text) Convert(string fbxText, bool pictureBeside = false, string front = "+z", string name = "box")
    {
        var fbx = TestPaths.Scratch(name + ".fbx");
        var folder = Path.GetDirectoryName(fbx)!;
        File.WriteAllText(fbx, fbxText);
        if (pictureBeside)
        {
            Directory.CreateDirectory(Path.Combine(folder, "box.fbm"));
            File.WriteAllBytes(Path.Combine(folder, "box.fbm", "Color.png"), Picture());
        }
        var o = new ConvertOptions
        {
            Fbx = fbx, Out = Path.Combine(folder, name + ".mesh"), Name = name, Kind = "prop", Height = 0.9, Front = front,
            Rows = TestPaths.Rows, Palette = TestPaths.Palette, Hints = ["wood", "metal_dark", "brass"], Median = 0,
            Report = Path.Combine(folder, name + "_palette.json"),
        };
        var result = Converter.Run(o);
        return (o, result, File.ReadAllText(o.Out));
    }

    private static Vector3 Normal(MeshText mesh, MeshFace face)
    {
        var n = Vector3.Zero;
        var a = mesh.Vertices[face.Vertices[0]];
        for (var k = 1; k + 1 < face.Vertices.Length; k++)
            n += Vector3.Cross(mesh.Vertices[face.Vertices[k]] - a, mesh.Vertices[face.Vertices[k + 1]] - a);
        return Vector3.Normalize(n);
    }

    private static void AssertBox(ConvertOptions o, JsonObject result)
    {
        Assert.Equal(8, (int)result["vertices"]!);
        Assert.Equal(6, (int)result["faces"]!);
        Assert.Equal(6, (int)result["polygons"]!["quads"]!);
        Assert.Equal(0, (int)result["polygons"]!["triangles"]!);
        Assert.Equal(12, (int)result["triangles"]!);         // what the 6 quads draw as
        Assert.Equal(6, (int)result["source"]!["quads"]!);
        Assert.Equal(12, (int)result["sharpEdges"]!);
        Assert.Equal(0, (int)result["nonPlanar"]!);
        Assert.Equal(Path.GetFullPath(o.Fbx), (string)result["fbx"]!);
        Assert.Null(result["glb"]);

        // Placed as a GLB of it would be: metres, Y up (the geometry's Z), on the floor, centred;
        // 1 x 2 x 3 scaled to 0.9 high is 0.3 wide (X) and 0.6 deep (the geometry's Y, now Z).
        var mesh = MeshText.Read(o.Out);
        var (lo, hi) = (mesh.Vertices.Aggregate(Vector3.Min), mesh.Vertices.Aggregate(Vector3.Max));
        Assert.Equal(0f, lo.Y, 4);
        Assert.Equal(0.9f, hi.Y, 4);
        Assert.Equal(-0.15f, lo.X, 4);
        Assert.Equal(0.15f, hi.X, 4);
        Assert.Equal(-0.3f, lo.Z, 4);
        Assert.Equal(0.3f, hi.Z, 4);

        // Six faces of four corners, each wound outward; wood on the top, the front (the
        // geometry's -Y, now +Z) and the right, iron on the rest.
        var faces = mesh.Groups.Single().Faces;
        Assert.Equal(6, faces.Count);
        var centre = (lo + hi) * 0.5f;
        var seen = new HashSet<Vector3>();
        foreach (var face in faces)
        {
            Assert.Equal(4, face.Vertices.Length);
            var middle = face.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + mesh.Vertices[v]) / 4f;
            var n = Normal(mesh, face);
            Assert.True(Vector3.Dot(n, middle - centre) > 0, "a face is wound inward");
            var axis = new Vector3(MathF.Round(n.X), MathF.Round(n.Y), MathF.Round(n.Z));
            Assert.True(seen.Add(axis));
            var wood = axis == Vector3.UnitY || axis == Vector3.UnitZ || axis == Vector3.UnitX;
            Assert.Equal(wood ? "wood_brown" : "metal_iron", face.Gradient);
        }
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(o.Report))!["materials"]!.AsArray().Count);
        Assert.Equal(Converter.Meta, File.ReadAllText(o.Out + ".meta"));
    }

    [Fact]
    public void BoxOfQuadsKeepsItsQuadsMaterialsAndPlace()
    {
        var (o, result, _) = Convert(BoxFbx(embed: true));
        AssertBox(o, result);
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("embedded in the FBX"));
    }

    [Fact]
    public void PictureBesideTheFileAndTheUnitInTheSettings()
    {
        // No Content: the picture by its RelativeFilename from the FBX's folder; and the other
        // other layout met: UnitScaleFactor 100, the node not scaled.
        var (o, result, _) = Convert(BoxFbx(embed: false, unitInSettings: true), pictureBeside: true);
        AssertBox(o, result);
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("Color.png"));
    }

    [Fact]
    public void WithoutItsPictureTheMaterialsColourIsUsed()
    {
        var (o, result, _) = Convert(BoxFbx(embed: false));
        Assert.Equal(6, (int)result["faces"]!);
        Assert.Single(MeshText.Read(o.Out).Groups.Single().Faces.Select(f => f.Gradient).Distinct());
        Assert.Contains(result["notes"]!.AsArray(), n => ((string)n!).Contains("no file was found"));
    }

    [Fact]
    public void FrontTurnsTheModelToFaceForward()
    {
        // The same box said to face +x: what was its right (+X, wood) is the front, its front
        // (wood) the left, and it is 0.6 wide and 0.3 deep.
        var (o, result, _) = Convert(BoxFbx(embed: true), front: "+x");
        Assert.Equal("+x", (string)result["front"]!);
        var mesh = MeshText.Read(o.Out);
        var (lo, hi) = (mesh.Vertices.Aggregate(Vector3.Min), mesh.Vertices.Aggregate(Vector3.Max));
        Assert.Equal(0.3f, hi.X, 4);
        Assert.Equal(0.15f, hi.Z, 4);
        Assert.Equal(0.9f, hi.Y, 4);
        var centre = (lo + hi) * 0.5f;
        foreach (var face in mesh.Groups.Single().Faces)
        {
            var n = Normal(mesh, face);
            var middle = face.Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + mesh.Vertices[v]) / 4f;
            Assert.True(Vector3.Dot(n, middle - centre) > 0, "a face is wound inward");
            var axis = new Vector3(MathF.Round(n.X), MathF.Round(n.Y), MathF.Round(n.Z));
            var wood = axis == Vector3.UnitY || axis == Vector3.UnitZ || axis == -Vector3.UnitX;
            Assert.Equal(wood ? "wood_brown" : "metal_iron", face.Gradient);
        }
    }

    [Fact]
    public void TheEditorReadsAndImportsTheQuads()
    {
        var (o, _, text) = Convert(BoxFbx(embed: true));
        var parsed = MeshFile.Parse(text, o.Out);
        Assert.Equal(text, parsed.Write());
        var diagnostics = new List<MeshDiagnostic>();
        var imported = MeshImporter.Import(parsed, MeshPalette.Load(TestPaths.Palette), "box", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(36, imported.Indices.Length);
        Assert.Equal(0.9f, imported.BoundsMax.Y, 4);
    }

    // A prism on a five-cornered base, 2 high, under a node that mirrors it (scale -1 on X): two
    // five-cornered faces and five quads, a UV per vertex (ByVertice, Direct).
    private static string PrismFbx()
    {
        var vertices = new List<Vector3>();
        var uvs = new List<Vector2>();
        for (var level = 0; level < 2; level++)
            for (var i = 0; i < 5; i++)
            {
                var angle = i * MathF.Tau / 5f;
                vertices.Add(new Vector3(MathF.Cos(angle), MathF.Sin(angle), level * 2f));
                uvs.Add(new Vector2(0.1f + 0.2f * i, 0.7f));
            }
        var polygons = new List<int[]> { new[] { 4, 3, 2, 1, 0 }, new[] { 5, 6, 7, 8, 9 } };
        for (var i = 0; i < 5; i++) polygons.Add([i, (i + 1) % 5, 5 + (i + 1) % 5, 5 + i]);
        return FbxText(vertices, polygons, uvs, [], "ByVertice", "-90,0,0", "-1,1,1", 100, embed: true);
    }

    [Fact]
    public void PolygonsOfAnySizeStayAndAMirroredNodeKeepsThemOutward()
    {
        var fbx = TestPaths.Scratch("prism.fbx");
        File.WriteAllText(fbx, PrismFbx());
        var model = FbxModel.Load(fbx);
        Assert.Equal((0, 5, 2), (model.SourceTriangles, model.SourceQuads, model.SourceNgons));
        Assert.Equal(10, model.Mesh.Positions.Count);
        var middle = model.Mesh.Positions.Aggregate(Vector3.Zero, (sum, p) => sum + p) / 10f;
        for (var f = 0; f < model.Mesh.FaceCount; f++)
            Assert.True(Vector3.Dot(model.Mesh.FaceNormal(f), model.Mesh.FaceCentre(f) - middle) > 0, $"face {f} is wound inward");

        var (o, result, text) = Convert(PrismFbx(), name: "prism");
        Assert.Equal(7, (int)result["faces"]!);
        Assert.Equal(5, (int)result["polygons"]!["quads"]!);
        Assert.Equal(2, (int)result["polygons"]!["ngons"]!);
        Assert.Equal(16, (int)result["triangles"]!);
        var mesh = MeshText.Read(o.Out);
        Assert.Equal(new[] { 4, 4, 4, 4, 4, 5, 5 }, mesh.Groups.Single().Faces.Select(f => f.Vertices.Length).Order().ToArray());
        // All wood (v 0.7 is the picture's top half).
        Assert.All(mesh.Groups.Single().Faces, f => Assert.Equal("wood_brown", f.Gradient));

        // stats counts them, the editor draws them as 16 triangles, and render draws them too.
        var stats = mesh.Stats();
        Assert.Equal(7, (int)stats["faces"]!);
        Assert.Equal(16, (int)stats["triangles"]!);
        Assert.Equal(5, (int)stats["polygons"]!["quads"]!);
        Assert.Equal(2, (int)stats["polygons"]!["ngons"]!);
        var diagnostics = new List<MeshDiagnostic>();
        var imported = MeshImporter.Import(MeshFile.Parse(text, o.Out), MeshPalette.Load(TestPaths.Palette), "prism", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(48, imported.Indices.Length);
        var prefix = Path.Combine(Path.GetDirectoryName(o.Out)!, "r");
        var rendered = Render.Run(o.Out, prefix, 64, ["textured", "clay", "wire"], TestPaths.Palette);
        Assert.Equal(16, (int)rendered["tris"]!);
        Assert.Equal(7, (int)rendered["faces"]!);
        Assert.Equal(5, (int)rendered["quads"]!);
        Assert.Equal(2, (int)rendered["ngons"]!);
        Assert.True(File.Exists(prefix + "_wire_a.png"));
        var source = Render.Run(fbx, prefix + "_fbx", 64, ["textured"], TestPaths.Palette);
        Assert.Equal(16, (int)source["tris"]!);
        Assert.Equal(5, (int)source["quads"]!);
    }

    [Fact]
    public void WeldKeepsPolygonsAndDropsWhatCollapses()
    {
        // Two quads that share an edge through doubled vertices, a quad with two corners in one
        // place (a triangle once welded), one squeezed onto a line, the first one again, and one
        // above the second wound the other way round.
        var mesh = new PolyMesh();
        Vector3[] p =
        [
            new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0),        // quad A
            new(1, 0, 0), new(2, 0, 0), new(2, 1, 0), new(1, 1, 0),        // quad B, its left edge A's right
            new(2, 0, 0), new(3, 0, 0), new(3, 1, 0), new(3, 1, 0),        // C: corners 2 and 3 in one place
            new(0, 2, 0), new(1, 2, 0), new(2, 2, 0), new(1, 2, 0),        // D: on a line
            new(1, 1, 0), new(2, 1, 0), new(2, 2, 0), new(1, 2, 0),        // E, above B
        ];
        mesh.Positions.AddRange(p);
        for (var i = 0; i < p.Length; i++) mesh.Source.Add(i);
        var uv = new Vector2[4];
        mesh.AddFace([0, 1, 2, 3], uv, 0);
        mesh.AddFace([4, 5, 6, 7], uv, 0);
        mesh.AddFace([8, 9, 10, 11], uv, 0);
        mesh.AddFace([12, 13, 14, 15], uv, 0);
        mesh.AddFace([0, 1, 2, 3], uv, 0);
        mesh.AddFace([19, 18, 17, 16], uv, 0);
        var weld = Geometry.Weld(mesh);
        Assert.Equal(4, mesh.FaceCount);
        Assert.Equal(1, weld.Collapsed);
        Assert.Equal(1, weld.Duplicates);
        Assert.Equal(1, weld.Reduced);
        Assert.InRange(weld.Flipped, 1, 2);
        Assert.Equal((1, 3, 0), mesh.FaceSizes());
        Assert.Equal(10, mesh.Positions.Count);       // the squeezed quad's own corner goes with it
        // A and B now share two vertices, and A, B and E look the same way.
        var a = Enumerable.Range(0, mesh.Size(0)).Select(k => mesh.V(0, k)).ToHashSet();
        var b = Enumerable.Range(0, mesh.Size(1)).Select(k => mesh.V(1, k)).ToHashSet();
        Assert.Equal(2, a.Intersect(b).Count());
        var quads = Enumerable.Range(0, mesh.FaceCount).Where(f => mesh.Size(f) == 4).ToList();
        Assert.Equal(3, quads.Count);
        foreach (var f in quads) Assert.True(Vector3.Dot(mesh.FaceNormal(quads[0]), mesh.FaceNormal(f)) > 0.99f);
    }

    [Fact]
    public void TrianglesAreCutAsTheEditorCutsThem()
    {
        // A convex quad, an L (concave) and an arrowhead whose first corner is the concave one.
        Vector3[][] shapes =
        [
            [new(0, 0, 0), new(2, 0, 0), new(2, 1, 0), new(0, 1, 0)],
            [new(0, 0, 0), new(2, 0, 0), new(2, 1, 0), new(1, 1, 0), new(1, 2, 0), new(0, 2, 0)],
            [new(0, 0.5f, 0), new(-1, -1, 0), new(0, 2, 0), new(1, -1, 0)],
        ];
        foreach (var shape in shapes)
        {
            var normal = Vector3.Zero;
            for (var k = 1; k + 1 < shape.Length; k++) normal += Vector3.Cross(shape[k] - shape[0], shape[k + 1] - shape[0]);
            normal = Vector3.Normalize(normal);
            var ours = new List<(int, int, int)>();
            Geometry.Triangulate(shape, normal, ours);
            var theirs = MeshImporter.Triangulate([.. shape], Enumerable.Range(0, shape.Length).ToArray(), normal);
            Assert.Equal(theirs, ours);
            Assert.Equal(shape.Length - 2, ours.Count);
        }
    }
}
