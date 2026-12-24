//
//  The converter end to end on a GLB made here (a box whose vertices are split per side, as a
//  generator splits them at texture seams, painted half wood and half iron), and the .mesh it
//  writes read back by the editor's own parser and importer.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

public class ConverterTests
{
    // Sides: +Y top, +Z front, +X right painted wood; -Y, -Z, -X iron.
    private static readonly (Vector3 Normal, Vector3 U, Vector3 V, bool Wood)[] Sides =
    [
        (Vector3.UnitY, Vector3.UnitX, -Vector3.UnitZ, true),
        (Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY, true),
        (Vector3.UnitX, -Vector3.UnitZ, Vector3.UnitY, true),
        (-Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ, false),
        (-Vector3.UnitZ, -Vector3.UnitX, Vector3.UnitY, false),
        (-Vector3.UnitX, Vector3.UnitZ, Vector3.UnitY, false),
    ];

    // A box 1 x 2 x 1 m around (3, 5, -2): 24 vertices (4 a side), 12 triangles wound outward.
    public static byte[] BoxGlb()
    {
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<uint>();
        var centre = new Vector3(3, 5, -2);
        var half = new Vector3(0.5f, 1f, 0.5f);
        foreach (var (n, u, v, wood) in Sides)
        {
            var b = (uint)positions.Count;
            foreach (var (su, sv) in new[] { (-1f, -1f), (1f, -1f), (1f, 1f), (-1f, 1f) })
            {
                positions.Add(centre + (n + u * su + v * sv) * half);
                // Left half of the texture is wood, right half iron.
                uvs.Add(new Vector2(wood ? 0.1f + 0.15f * (su + 1) : 0.6f + 0.15f * (su + 1), 0.2f + 0.3f * (sv + 1)));
            }
            indices.AddRange([b, b + 1, b + 2, b, b + 2, b + 3]);
        }

        using var image = new Image<Rgba32>(8, 8);
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                image[x, y] = x < 4 ? new Rgba32(0x5e, 0x37, 0x17) : new Rgba32(0x44, 0x41, 0x3e);
        using var png = new MemoryStream();
        image.SaveAsPng(png);

        var bin = new MemoryStream();
        var w = new BinaryWriter(bin);
        foreach (var p in positions) { w.Write(p.X); w.Write(p.Y); w.Write(p.Z); }
        var uvOffset = (int)bin.Length;
        foreach (var t in uvs) { w.Write(t.X); w.Write(t.Y); }
        var indexOffset = (int)bin.Length;
        foreach (var i in indices) w.Write(i);
        var imageOffset = (int)bin.Length;
        w.Write(png.ToArray());
        while (bin.Length % 4 != 0) w.Write((byte)0);
        var lo = positions.Aggregate(Vector3.Min);
        var hi = positions.Aggregate(Vector3.Max);

        var json = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0" },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["nodes"] = new JsonArray(0) }),
            ["nodes"] = new JsonArray(new JsonObject { ["mesh"] = 0 }),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["primitives"] = new JsonArray(new JsonObject
                {
                    ["attributes"] = new JsonObject { ["POSITION"] = 0, ["TEXCOORD_0"] = 1 },
                    ["indices"] = 2, ["material"] = 0, ["mode"] = 4,
                }),
            }),
            ["materials"] = new JsonArray(new JsonObject
            {
                ["name"] = "material_0",
                ["pbrMetallicRoughness"] = new JsonObject { ["baseColorTexture"] = new JsonObject { ["index"] = 0 } },
            }),
            ["textures"] = new JsonArray(new JsonObject { ["source"] = 0 }),
            ["images"] = new JsonArray(new JsonObject { ["bufferView"] = 3, ["mimeType"] = "image/png" }),
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
            ["bufferViews"] = new JsonArray(
                new JsonObject { ["buffer"] = 0, ["byteOffset"] = 0, ["byteLength"] = uvOffset },
                new JsonObject { ["buffer"] = 0, ["byteOffset"] = uvOffset, ["byteLength"] = indexOffset - uvOffset },
                new JsonObject { ["buffer"] = 0, ["byteOffset"] = indexOffset, ["byteLength"] = imageOffset - indexOffset },
                new JsonObject { ["buffer"] = 0, ["byteOffset"] = imageOffset, ["byteLength"] = (int)png.Length }),
            ["accessors"] = new JsonArray(
                new JsonObject
                {
                    ["bufferView"] = 0, ["componentType"] = 5126, ["count"] = positions.Count, ["type"] = "VEC3",
                    ["min"] = new JsonArray(lo.X, lo.Y, lo.Z), ["max"] = new JsonArray(hi.X, hi.Y, hi.Z),
                },
                new JsonObject { ["bufferView"] = 1, ["componentType"] = 5126, ["count"] = uvs.Count, ["type"] = "VEC2" },
                new JsonObject { ["bufferView"] = 2, ["componentType"] = 5125, ["count"] = indices.Count, ["type"] = "SCALAR" }),
        };
        var jsonBytes = Encoding.UTF8.GetBytes(json.ToJsonString()).ToList();
        while (jsonBytes.Count % 4 != 0) jsonBytes.Add((byte)' ');

        var glb = new MemoryStream();
        var g = new BinaryWriter(glb);
        g.Write(0x46546C67u);
        g.Write(2u);
        g.Write((uint)(12 + 8 + jsonBytes.Count + 8 + bin.Length));
        g.Write((uint)jsonBytes.Count);
        g.Write(0x4E4F534Au);
        g.Write(jsonBytes.ToArray());
        g.Write((uint)bin.Length);
        g.Write(0x004E4942u);
        g.Write(bin.ToArray());
        return glb.ToArray();
    }

    private static (ConvertOptions Options, JsonObject Result, string Text) Convert(int median = 0)
    {
        var glb = TestPaths.Scratch("box.glb");
        File.WriteAllBytes(glb, BoxGlb());
        var o = new ConvertOptions
        {
            Glb = glb, Out = Path.Combine(Path.GetDirectoryName(glb)!, "box.mesh"), Name = "box", Kind = "prop", Height = 0.8,
            Rows = TestPaths.Rows, Palette = TestPaths.Palette, Hints = ["wood", "metal_dark", "brass"], Median = median,
            Report = Path.Combine(Path.GetDirectoryName(glb)!, "box_palette.json"),
        };
        var result = Converter.Run(o);
        return (o, result, File.ReadAllText(o.Out));
    }

    [Fact]
    public void BoxIsWeldedPlacedAndPainted()
    {
        var (o, result, _) = Convert();
        Assert.Equal(8, (int)result["vertices"]!);
        Assert.Equal(12, (int)result["triangles"]!);
        // The 12 box edges are sharp (90 degrees), the side diagonals are not.
        Assert.Equal(12, (int)result["sharpEdges"]!);
        var mesh = MeshText.Read(o.Out);
        var (lo, hi) = (mesh.Vertices.Aggregate(Vector3.Min), mesh.Vertices.Aggregate(Vector3.Max));
        Assert.Equal(0f, lo.Y, 4);
        Assert.Equal(0.8f, hi.Y, 4);
        Assert.Equal(-0.2f, lo.X, 4);
        Assert.Equal(0.2f, hi.X, 4);
        Assert.Equal(-0.2f, lo.Z, 4);
        // Wood on the top, front and right; iron on the rest.
        var faces = mesh.Groups.Single().Faces;
        foreach (var face in faces)
        {
            var c = (mesh.Vertices[face.Vertices[0]] + mesh.Vertices[face.Vertices[1]] + mesh.Vertices[face.Vertices[2]]) / 3f;
            var wood = c.Y > 0.79f || c.Z > 0.19f || c.X > 0.19f;
            Assert.Equal(wood ? "wood_brown" : "metal_iron", face.Gradient);
        }
        Assert.True(File.Exists(o.Out + ".meta"));
        Assert.Equal(Converter.Meta, File.ReadAllText(o.Out + ".meta"));
        Assert.DoesNotContain("position", File.ReadAllText(o.Out + ".meta"));
        var report = JsonNode.Parse(File.ReadAllText(o.Report))!;
        Assert.Equal(2, report["materials"]!.AsArray().Count);
    }

    [Fact]
    public void DefaultOptionsRun()
    {
        var (_, result, _) = Convert(median: 1);
        Assert.Equal(12, (int)result["triangles"]!);
    }

    [Fact]
    public void WrittenTextIsCanonicalForTheEditor()
    {
        var (o, _, text) = Convert();
        var parsed = MeshFile.Parse(text, o.Out);
        Assert.Equal(text, parsed.Write());
    }

    [Fact]
    public void EditorImportsIt()
    {
        var (o, _, text) = Convert();
        var palette = MeshPalette.Load(TestPaths.Palette);
        var diagnostics = new List<MeshDiagnostic>();
        var imported = MeshImporter.Import(MeshFile.Parse(text, o.Out), palette, "box", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(36, imported.Indices.Length);
        Assert.Equal(0f, imported.BoundsMin.Y, 4);
        Assert.Equal(0.8f, imported.BoundsMax.Y, 4);
    }

    [Fact]
    public void WriterMatchesTheEditorsWriter()
    {
        // Odd floats, negative zero, a quad, a face with its own smooth flag, a part.
        var mesh = new MeshText { Palette = "palette" };
        mesh.Vertices.AddRange([new Vector3(-0f, 0.1f, 1e-4f), new Vector3(1.23456f, -2.5f, 3f), new Vector3(0.3333f, 7f, -0.0001f), new Vector3(1, 1, 1)]);
        mesh.Groups.Add(new MeshGroup
        {
            Smooth = true,
            Faces = [new MeshFace { Vertices = [0, 1, 2], Gradient = "metal_steel" }, new MeshFace { Vertices = [0, 2, 3, 1], Gradient = "wood_pale", Smooth = false }],
        });
        mesh.Groups.Add(new MeshGroup { Part = "lid", Faces = [new MeshFace { Vertices = [1, 2, 3], Gradient = "metal_brass" }] });
        mesh.SharpEdges.Add((0, 1));
        var text = mesh.Write();
        Assert.Equal(text, MeshFile.Parse(text, "writer.mesh").Write());
        var back = MeshText.Read(WriteTemp(text));
        Assert.Equal(mesh.Vertices.Count, back.Vertices.Count);
        Assert.Equal(2, back.Groups.Count);
        Assert.Equal(false, back.Groups[0].Faces[1].Smooth);
        Assert.Equal("lid", back.Groups[1].Part);
    }

    [Fact]
    public void RoundPositionMatchesTheEditor()
    {
        foreach (var v in new[] { 0.00005f, -0.00005f, 0.12345f, -1.99995f, 1e-6f, -1e-6f, 123.45678f })
            Assert.Equal(MeshFile.RoundPosition(v), MeshText.RoundPosition(v));
    }

    private static string WriteTemp(string text)
    {
        var path = TestPaths.Scratch("t.mesh");
        File.WriteAllText(path, text);
        return path;
    }
}
