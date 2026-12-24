//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Mesh kits (docs/MeshFormat.md, "Kits"; MeshFile.Kit.cs): a variant with `items` has no
//  surface of its own; Resolve composes it from its parent's surface, without the faces hidden
//  under the items (SurfaceCover), and each item's. The text writes back byte for byte and a
//  resolved kit's save is the file's bytes (never the composed surface); every error is reported
//  with its file(line,col) at the `item` node; the composed surface's counts, order, offsets and
//  weights are the parent's and the items'; a box inside an open-ended tube loses its sides and
//  keeps its ends; the items are source dependencies (a changed item changes the kit's export,
//  and an open kit takes it in); an item's Body switch round-trips in its .meta.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshKitTests
{
    private static readonly MeshPalette Palette = new("palette", 1024, [(0, "skin"), (1, "cloth"), (2, "metal")]);

    private const string Bones = """
        bones {
            bone hips { head 0 0 0; length 0.5 }
            bone spine parent=hips { head 0 0.5 0; length 0.5 }
            bone arm parent=spine { head 0 1 0; rot 0 0 -90; length 0.5 }
        }

        """;

    private const float BoxHalf = 0.1f;
    private const float TubeHalf = 0.125f;      // 2.5 cm off the box: within SurfaceCover's reach (3 % of its height)
    private const int Rings = 11;               // the box's rings of four vertices, y 0 .. 1

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static string N(float value) => value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    // The body: a box 0.2 x 1 x 0.2 standing on the origin, ten segments tall (40 side quads, wound
    // outward, then the bottom and the top cap), the lower half on hips, the upper on spine; a
    // sharp edge up its first corner's bottom segment and one along the top.
    private static string Box()
    {
        var text = new StringBuilder("version 1\npalette palette\n").Append(Lf(Bones)).Append("ragdoll {\n    body hips { radius 0.2; mass 10 }\n}\nvertices {\n");
        (float X, float Z)[] corners = [(-BoxHalf, -BoxHalf), (BoxHalf, -BoxHalf), (BoxHalf, BoxHalf), (-BoxHalf, BoxHalf)];
        for (var ring = 0; ring < Rings; ring++)
            foreach (var (x, z) in corners)
            {
                var y = ring / (float)(Rings - 1);
                text.Append($"    v {N(x)} {N(y)} {N(z)} {{ w {(y < 0.5f ? "hips" : "spine")} 1 }}\n");
            }
        text.Append("}\nfaces {\n");
        for (var ring = 0; ring + 1 < Rings; ring++)
            for (var k = 0; k < 4; k++)
            {
                int a = ring * 4 + k, b = ring * 4 + (k + 1) % 4;
                text.Append($"    f {b} {a} {a + 4} {b + 4} gradient=skin tone={N(0.1f + 0.02f * ring)}\n");
            }
        var top = (Rings - 1) * 4;
        text.Append("    f 0 1 2 3 gradient=skin\n");
        text.Append($"    f {top} {top + 3} {top + 2} {top + 1} gradient=cloth tone=0.9\n");
        text.Append($"}}\nedges {{\n    sharp 0 4\n    sharp {top} {top + 1}\n}}\n");
        return text.ToString();
    }

    private const int BoxSides = (Rings - 1) * 4;
    private const int BoxFaces = BoxSides + 2;
    private const int BoxVertices = Rings * 4;

    // An item: a square tube around the box, open at both ends, from y0 to y1 (4 quads), its
    // bottom ring on hips, its top ring on spine 0.7 and hips 0.3.
    private static string Tube(float y0 = -0.5f, float y1 = 1.5f, string parent = "body.mesh", string palette = "palette", float half = TubeHalf, string topBone = "spine") =>
        $"version 1\nparent \"{parent}\"\npalette {palette}\n" + Lf($$"""
        vertices {
            v {{N(-half)}} {{N(y0)}} {{N(-half)}} { w hips 1 }
            v {{N(half)}} {{N(y0)}} {{N(-half)}} { w hips 1 }
            v {{N(half)}} {{N(y0)}} {{N(half)}} { w hips 1 }
            v {{N(-half)}} {{N(y0)}} {{N(half)}} { w hips 1 }
            v {{N(-half)}} {{N(y1)}} {{N(-half)}} { w {{topBone}} 0.7; w hips 0.3 }
            v {{N(half)}} {{N(y1)}} {{N(-half)}} { w {{topBone}} 0.7; w hips 0.3 }
            v {{N(half)}} {{N(y1)}} {{N(half)}} { w {{topBone}} 0.7; w hips 0.3 }
            v {{N(-half)}} {{N(y1)}} {{N(half)}} { w {{topBone}} 0.7; w hips 0.3 }
        }
        faces smooth=#true {
            f 1 0 4 5 gradient=cloth tone=0.25
            f 2 1 5 6 gradient=cloth
            f 3 2 6 7 gradient=cloth
            f 0 3 7 4 gradient=cloth
        }
        edges {
            sharp 0 4
        }

        """);

    // A second item: one quad well away from the box (it hides nothing), on arm.
    private const string Badge = """
        version 1
        parent "body.mesh"
        palette palette
        vertices {
            v 2 0 0 { w arm 1 }
            v 2.1 0 0 { w arm 1 }
            v 2.1 0.1 0 { w arm 0.5; w spine 0.5 }
        }
        faces {
            f 0 1 2 gradient=metal tone=0.75
        }

        """;

    private static string KitText(string items = "items {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n") =>
        "version 1\nparent \"body.mesh\"\npalette palette\n" + items;

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_kit_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "items"));
        return folder;
    }

    private static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Lf(text)));
        return path;
    }

    // The body, the two items and a kit of them (the kit's path); kit: its text.
    internal static string KitFiles(out string folder, string? kit = null, string? tube = null)
    {
        folder = NewFolder();
        Write(folder, "body.mesh", Box());
        Write(folder, "items/tube.mesh", tube ?? Tube(parent: "../body.mesh"));
        Write(folder, "items/badge.mesh", Lf(Badge).Replace("\"body.mesh\"", "\"../body.mesh\""));
        return Write(folder, "kit.mesh", kit ?? KitText());
    }

    private static SkinnedMeshDocument Open(string path)
    {
        var document = new SkinnedMeshDocument { Path = path, Name = Path.GetFileNameWithoutExtension(path) };
        document.Load();
        return document;
    }

    // ---- the text ----

    [Fact]
    public void AKitReadsItsItemsAndWritesItsOwnBytes()
    {
        var text = KitText("ragdoll {\n    body hips { radius 0.3; mass 10 }\n}\nitems cover=#false margin=0.01 {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n");
        var mesh = MeshFile.Parse(text, "kit.mesh");
        Assert.Empty(mesh.Diagnostics);
        Assert.True(mesh.IsKit);
        Assert.False(mesh.IsResolvedKit);
        Assert.Equal(["items/tube.mesh", "items/badge.mesh"], mesh.Items!.Items.Select(i => i.Path));
        Assert.Equal((9, 5), (mesh.Items.Items[1].Line, mesh.Items.Items[1].Column));
        Assert.False(mesh.Items.Cover);
        Assert.Equal(0.01f, mesh.Items.Margin);
        Assert.Empty(mesh.Vertices);
        Assert.Equal(text, mesh.Write());

        var plain = MeshFile.Parse(KitText(), "kit.mesh");
        Assert.True(plain.Items!.Cover);
        Assert.Null(plain.Items.Margin);
        Assert.Equal(KitText(), plain.Write());
        // A kit with nothing on yet.
        Assert.Equal(KitText("items {}\n"), MeshFile.Parse(KitText("items {}\n"), "kit.mesh").Write());
    }

    [Fact]
    public void ItemsNeedAParent()
    {
        var error = Assert.Throws<KdlException>(() => MeshFile.Parse("version 1\npalette palette\nitems {\n    item \"tube.mesh\"\n}\n", "kit.mesh"));
        Assert.Contains("kit.mesh(3,1)", error.Message);
        Assert.Contains("`items` needs a `parent`", error.Message);
    }

    [Theory]
    [InlineData("vertices {\n    v 0 0 0\n}\n", "vertices")]
    [InlineData("faces {\n}\n", "faces")]
    [InlineData("edges {\n}\n", "edges")]
    public void AKitHasNoSurfaceOfItsOwn(string block, string node)
    {
        // Before the items or after them: at the surface's node either way.
        var before = Assert.Throws<KdlException>(() => MeshFile.Parse(KitText(block + "items {\n    item \"tube.mesh\"\n}\n"), "kit.mesh"));
        Assert.Contains("kit.mesh(4,1)", before.Message);
        Assert.Contains($"a kit (`items`) can't have `{node}`", before.Message);
        var after = Assert.Throws<KdlException>(() => MeshFile.Parse(KitText("items {\n    item \"tube.mesh\"\n}\n" + block), "kit.mesh"));
        Assert.Contains("kit.mesh(7,1)", after.Message);
        Assert.Contains($"a kit (`items`) can't have `{node}`", after.Message);
    }

    [Fact]
    public void ABadItemsNodeIsAnError()
    {
        var margin = Assert.Throws<KdlException>(() => MeshFile.Parse(KitText("items margin=-1 {\n}\n"), "kit.mesh"));
        Assert.Contains("kit.mesh(4,1)", margin.Message);
        Assert.Contains("`margin` is a distance in metres", margin.Message);
        var item = Assert.Throws<KdlException>(() => MeshFile.Parse(KitText("items {\n    item\n}\n"), "kit.mesh"));
        Assert.Contains("kit.mesh(5,5)", item.Message);
        Assert.Contains("an item is `item \"path.mesh\"`", item.Message);
    }

    // ---- every error of an item ----

    private static string ResolveError(string kit, Action<string>? files = null)
    {
        var path = KitFiles(out var folder, kit);
        files?.Invoke(folder);
        var error = Assert.Throws<InvalidDataException>(() => MeshFile.LoadResolved(path));
        return error.Message.Replace(folder + Path.DirectorySeparatorChar, "");
    }

    private static string OneItem(string path) => KitText($"items {{\n    item \"{path}\"\n}}\n");

    [Fact]
    public void AMissingItemIsAnError() =>
        Assert.StartsWith("kit.mesh(5,5): item `items/cape.mesh` not found", ResolveError(OneItem("items/cape.mesh")));

    [Fact]
    public void AnItemThatDoesntReadIsAnError() =>
        Assert.StartsWith("kit.mesh(5,5): item `items/cape.mesh` doesn't read: ",
            ResolveError(OneItem("items/cape.mesh"), folder => Write(folder, "items/cape.mesh", "version 1\nvertices {\n    v 0 0\n}\n")));

    [Fact]
    public void AnItemThatIsNotAVariantIsAnError() =>
        Assert.Equal("kit.mesh(5,5): item `other.mesh` is not a variant; an item is a variant of the kit's parent (`parent \"body.mesh\"`)",
            ResolveError(OneItem("other.mesh"), folder => Write(folder, "other.mesh", Box())));

    [Fact]
    public void AnItemOfAnotherParentIsAnError()
    {
        Assert.Equal("kit.mesh(5,5): item `items/cape.mesh` is a variant of `../other.mesh` (other.mesh), not of this kit's parent `body.mesh` (body.mesh)",
            ResolveError(OneItem("items/cape.mesh"), folder =>
            {
                Write(folder, "other.mesh", Box());
                Write(folder, "items/cape.mesh", Tube(parent: "../other.mesh"));
            }));
        // The same words from another folder are another file: the error names both.
        Assert.Equal($"kit.mesh(5,5): item `items/cape.mesh` is a variant of `body.mesh` ({Path.Combine("items", "body.mesh")}), not of this kit's parent `body.mesh` (body.mesh)",
            ResolveError(OneItem("items/cape.mesh"), folder => Write(folder, "items/cape.mesh", Tube(parent: "body.mesh"))));
    }

    [Fact]
    public void AnItemThatIsAKitIsAnError() =>
        Assert.Equal("kit.mesh(5,5): item `outfit.mesh` is itself a kit (it has `items`); an item has a surface of its own",
            ResolveError(OneItem("outfit.mesh"), folder => Write(folder, "outfit.mesh", KitText())));

    [Fact]
    public void TheSameItemTwiceIsAnError()
    {
        // The same file by two spellings is the same item.
        var twice = KitText("items {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n    item \"./items/../items/tube.mesh\"\n}\n");
        Assert.Equal("kit.mesh(7,5): item `./items/../items/tube.mesh` is listed twice", ResolveError(twice));
        Assert.Equal("kit.mesh(5,5): item `kit.mesh` is this kit itself", ResolveError(OneItem("kit.mesh")));
    }

    [Fact]
    public void AnItemsWeightOnABoneTheParentLacksIsTheItemsError()
    {
        var error = ResolveError(OneItem("items/cape.mesh"), folder => Write(folder, "items/cape.mesh", Tube(parent: "../body.mesh", topBone: "wing")));
        Assert.StartsWith("kit.mesh(5,5): item `items/cape.mesh` doesn't fit the parent: ", error);
        Assert.Contains($"{Path.Combine("items", "cape.mesh")}(9,", error);
        Assert.Contains("4 weights name bone `wing`, which the parent `../body.mesh` doesn't have", error);
    }

    [Fact]
    public void EveryBadItemIsReportedAndNothingResolves()
    {
        var error = ResolveError(KitText("items {\n    item \"items/cape.mesh\"\n    item \"items/tube.mesh\"\n    item \"items/hat.mesh\"\n}\n"));
        Assert.Contains("kit.mesh(5,5): item `items/cape.mesh` not found", error);
        Assert.Contains("kit.mesh(7,5): item `items/hat.mesh` not found", error);
    }

    [Fact]
    public void AnItemOnAnotherPaletteOrWithoutFacesIsAWarning()
    {
        var path = KitFiles(out var folder, KitText("items {\n    item \"items/tube.mesh\"\n    item \"items/empty.mesh\"\n}\n"), Tube(parent: "../body.mesh", palette: "other"));
        Write(folder, "items/empty.mesh", "version 1\nparent \"../body.mesh\"\npalette palette\nvertices {\n}\n");
        var mesh = MeshFile.LoadResolved(path);
        Assert.Equal(2, mesh.Kit!.Items.Length);
        var said = mesh.Diagnostics.Select(d => d.ToString().Replace(folder + Path.DirectorySeparatorChar, "")).ToArray();
        Assert.Contains("kit.mesh(5,5): item `items/tube.mesh` names palette `other`, the kit `palette`; its faces are drawn on the kit's", said);
        Assert.Contains("kit.mesh(6,5): item `items/empty.mesh` has no faces; it adds nothing", said);
        // The kit's own parts again carry none of what composing said.
        Assert.Empty(mesh.Own().Diagnostics);
    }

    [Fact]
    public void AParentOnAnotherPaletteIsAWarning()
    {
        var path = KitFiles(out var folder, "version 1\nparent \"body.mesh\"\npalette other\nitems {\n    item \"items/tube.mesh\"\n}\n",
            Tube(parent: "../body.mesh", palette: "other"));
        var said = MeshFile.LoadResolved(path).Diagnostics.Select(d => d.ToString().Replace(folder + Path.DirectorySeparatorChar, "")).ToArray();
        Assert.Equal(["kit.mesh(2,1): parent `body.mesh` names palette `palette`, the kit `other`; its faces are drawn on the kit's"], said);
    }

    [Fact]
    public void AKitWithoutItemsIsTheWholeBody()
    {
        var path = KitFiles(out var folder, KitText("items {}\n"));
        var kit = MeshFile.LoadResolved(path);
        var body = MeshFile.Load(Path.Combine(folder, "body.mesh"));
        Assert.True(kit.IsResolvedKit);
        Assert.Empty(kit.Diagnostics);
        Assert.Empty(kit.Kit!.Items);
        Assert.Equal(0, kit.Kit.HiddenFaceCount);
        Assert.Equal(body.Vertices, kit.Vertices);
        Assert.Equal(body.Faces.Select(f => string.Join(' ', f.Vertices)), kit.Faces.Select(f => string.Join(' ', f.Vertices)));
        // It saves as it was read.
        Assert.Equal(File.ReadAllText(path), kit.Write());
    }

    // ---- the composed surface ----

    [Fact]
    public void TheSurfaceIsTheParentsThenEachItemsWithItsIndicesOffset()
    {
        var path = KitFiles(out var folder, KitText("items cover=#false {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n"));
        var kit = MeshFile.LoadResolved(path);
        var body = MeshFile.Load(Path.Combine(folder, "body.mesh"));
        var tube = MeshFile.Load(Path.Combine(folder, "items", "tube.mesh"));
        var badge = MeshFile.Load(Path.Combine(folder, "items", "badge.mesh"));

        Assert.True(kit.IsResolvedKit);
        Assert.Empty(kit.Diagnostics);
        var made = kit.Kit!;
        Assert.Equal([Path.Combine(folder, "items", "tube.mesh"), Path.Combine(folder, "items", "badge.mesh")], made.ItemFiles);
        Assert.Equal(0, made.HiddenFaceCount);
        Assert.Equal(0f, made.Margin);
        Assert.All(made.HiddenParentFaces, hidden => Assert.False(hidden));
        // Counts and where each part starts.
        Assert.Equal(BoxVertices + 8 + 3, kit.Vertices.Count);
        Assert.Equal(BoxFaces + 4 + 1, kit.FaceCount);
        Assert.Equal((BoxVertices, BoxFaces), (made.ParentVertexCount, made.ParentFaceCount));
        Assert.Equal([BoxVertices, BoxVertices + 8], made.ItemFirstVertex);
        Assert.Equal([BoxFaces, BoxFaces + 4], made.ItemFirstFace);
        Assert.Equal([4, 1], made.ItemFaceCounts);
        Assert.Equal(Enumerable.Range(0, BoxVertices), made.ParentVertices);
        Assert.Equal(Enumerable.Range(0, BoxFaces), made.ParentFaces);

        // The parent's vertices, weights and faces as it has them.
        for (var v = 0; v < BoxVertices; v++)
        {
            Assert.Equal(body.Vertices[v], kit.Vertices[v]);
            Assert.Equal(body.WeightsOf(v), kit.WeightsOf(v));
        }
        var faces = kit.Faces.ToList();
        var bodyFaces = body.Faces.ToList();
        for (var f = 0; f < BoxFaces; f++)
        {
            Assert.Equal(bodyFaces[f].Vertices, faces[f].Vertices);
            Assert.Equal((bodyFaces[f].Gradient, bodyFaces[f].Tone), (faces[f].Gradient, faces[f].Tone));
        }
        // Each item's, exactly as its file has them: positions, every weight, the faces offset.
        void SameAsItem(MeshFile item, int firstVertex, int firstFace)
        {
            for (var v = 0; v < item.Vertices.Count; v++)
            {
                Assert.Equal(item.Vertices[v], kit.Vertices[firstVertex + v]);
                var expected = item.WeightsOf(v)!;
                var have = kit.WeightsOf(firstVertex + v)!;
                Assert.Equal(expected.Select(w => (w.Bone, w.Weight)), have.Select(w => (w.Bone, w.Weight)));
            }
            var f = firstFace;
            foreach (var face in item.Faces)
            {
                Assert.Equal(face.Vertices.Select(v => v + firstVertex), faces[f].Vertices);
                Assert.Equal((face.Gradient, face.Tone), (faces[f].Gradient, faces[f].Tone));
                f++;
            }
        }
        SameAsItem(tube, BoxVertices, BoxFaces);
        SameAsItem(badge, BoxVertices + 8, BoxFaces + 4);
        Assert.Equal([("spine", 0.7f), ("hips", 0.3f)], kit.WeightsOf(BoxVertices + 4)!.Select(w => (w.Bone, w.Weight)));
        Assert.Equal([("arm", 0.5f), ("spine", 0.5f)], kit.WeightsOf(BoxVertices + 8 + 2)!.Select(w => (w.Bone, w.Weight)));

        // Groups in order (the parent's, then each item's with its own smooth flag); sharp edges
        // the parent's then the items', offset.
        Assert.Equal([null, true, null], kit.Groups.Select(g => g.Smooth));
        // Each keeps its file's smooth angle (none set: the default).
        Assert.All(kit.Groups, g => Assert.Equal(MeshFile.DefaultSmoothAngle, g.SmoothAngle));
        // Their smooth=#true faces (the item's) no angle: no file sets one.
        Assert.All(kit.Groups, g => Assert.Equal(180f, g.MarkedSmoothAngle));
        Assert.Equal([(0, 4), ((Rings - 1) * 4, (Rings - 1) * 4 + 1), (BoxVertices, BoxVertices + 4)], kit.SharpEdges.Select(e => (e.A, e.B)));

        // What a variant inherits, a kit inherits: the rig and the ragdoll.
        Assert.Equal(["hips", "spine", "arm"], kit.Bones.Select(b => b.Name));
        Assert.Equal(0.2f, kit.Ragdoll!.FindBody("hips")!.Radius);
        Assert.Same(kit.ParentMesh!.Bones, kit.Bones);
    }

    [Fact]
    public void ABoxInsideAnOpenTubeLosesItsSidesAndKeepsItsEnds()
    {
        // margin 0: the rule alone. Every side is behind the tube's walls in the whole cone (the
        // tube reaches half a metre past the box at both ends), each cap sees out of an open end.
        Assert.True(TubeHalf - BoxHalf < SurfaceCover.ReachShare * 1f);
        var path = KitFiles(out _, KitText("items margin=0 {\n    item \"items/tube.mesh\"\n}\n"));
        var kit = MeshFile.LoadResolved(path);
        var made = kit.Kit!;
        Assert.Equal(BoxSides, made.HiddenFaceCount);
        for (var f = 0; f < BoxFaces; f++) Assert.Equal(f < BoxSides, made.HiddenParentFaces[f]);
        // What is left: the two caps on their eight vertices, then the tube.
        Assert.Equal(2 + 4, kit.FaceCount);
        Assert.Equal(8 + 8, kit.Vertices.Count);
        Assert.Equal((8, 2), (made.ParentVertexCount, made.ParentFaceCount));
        for (var v = 0; v < BoxVertices; v++)
            Assert.Equal(v < 4 ? v : v >= BoxVertices - 4 ? v - (BoxVertices - 8) : -1, made.ParentVertices[v]);
        for (var f = 0; f < BoxFaces; f++)
            Assert.Equal(f < BoxSides ? -1 : f - BoxSides, made.ParentFaces[f]);
        var faces = kit.Faces.ToList();
        Assert.Equal([0, 1, 2, 3], faces[0].Vertices);
        Assert.Equal([4, 7, 6, 5], faces[1].Vertices);
        Assert.Equal(("cloth", 0.9f), (faces[1].Gradient, faces[1].Tone));
        Assert.Equal([9, 8, 12, 13], faces[2].Vertices);
        // The top's sharp edge is still an edge of a face; the one up the side went with its faces.
        Assert.Equal([(4, 5), (8, 12)], kit.SharpEdges.Select(e => (e.A, e.B)));
        // The rule by itself gives the same answer (what a tool's parity test calls).
        var body = kit.ParentMesh!;
        Assert.Equal(made.HiddenParentFaces, MeshFile.HiddenUnder(body, made.Items, 0f));

        // A tube standing farther off the box than the rule's reach is not on it: nothing goes.
        var loose = MeshFile.LoadResolved(KitFiles(out _, KitText("items margin=0 {\n    item \"items/tube.mesh\"\n}\n"),
            Tube(parent: "../body.mesh", half: BoxHalf + 2f * SurfaceCover.ReachShare)));
        Assert.Equal(0, loose.Kit!.HiddenFaceCount);
        Assert.Equal(BoxFaces + 4, loose.FaceCount);
    }

    [Fact]
    public void TheDefaultMarginKeepsTheFacesNextToWhatShows()
    {
        // SurfaceCover.MarginShare of the box's height (1 m), less than a ring of faces (0.1 m):
        // the side faces that touch a cap stay (a pose slides skin at an opening out by a
        // little), the next ring goes.
        var path = KitFiles(out _, KitText("items {\n    item \"items/tube.mesh\"\n}\n"));
        var kit = MeshFile.LoadResolved(path);
        var made = kit.Kit!;
        Assert.Equal(SurfaceCover.MarginShare, made.Margin, 5);
        Assert.InRange(made.Margin, 1e-4f, 0.09f);
        Assert.Equal(BoxSides - 8, made.HiddenFaceCount);
        for (var f = 0; f < BoxFaces; f++) Assert.Equal(f >= 4 && f < BoxSides - 4, made.HiddenParentFaces[f]);
        Assert.Equal(BoxFaces - (BoxSides - 8) + 4, kit.FaceCount);
        Assert.Equal(16 + 8, kit.Vertices.Count);
        Assert.Equal(made.HiddenParentFaces, MeshFile.HiddenUnder(kit.ParentMesh!, made.Items));

        // A wide margin keeps everything; a tube no longer than the box hides nothing at margin 0
        // only past the reach of its ends.
        var wide = MeshFile.LoadResolved(KitFiles(out _, KitText("items margin=2 {\n    item \"items/tube.mesh\"\n}\n")));
        Assert.Equal(0, wide.Kit!.HiddenFaceCount);
        Assert.Equal(2f, wide.Kit.Margin);
        var shortTube = MeshFile.LoadResolved(KitFiles(out _, KitText("items margin=0 {\n    item \"items/tube.mesh\"\n}\n"), Tube(0f, 1f, "../body.mesh")));
        Assert.InRange(shortTube.Kit!.HiddenFaceCount, 1, BoxSides - 8);
        Assert.All(Enumerable.Range(0, 4), f => Assert.False(shortTube.Kit.HiddenParentFaces[f]));
    }

    [Fact]
    public void CoverOffKeepsEveryFace()
    {
        var path = KitFiles(out _, KitText("items cover=#false {\n    item \"items/tube.mesh\"\n}\n"));
        var kit = MeshFile.LoadResolved(path);
        Assert.Equal(0, kit.Kit!.HiddenFaceCount);
        Assert.Equal(BoxFaces + 4, kit.FaceCount);
        Assert.Equal(BoxVertices + 8, kit.Vertices.Count);
    }

    [Fact]
    public void APartThatIsNeverDrawnIsNeverLeftOut()
    {
        // The box's sides as a collision part: not skin under cloth.
        var box = Box().Replace("faces {\n", "faces part=hull role=collision {\n");
        var folder = NewFolder();
        Write(folder, "body.mesh", box);
        Write(folder, "items/tube.mesh", Tube(parent: "../body.mesh"));
        var kit = MeshFile.LoadResolved(Write(folder, "kit.mesh", KitText("items margin=0 {\n    item \"items/tube.mesh\"\n}\n")));
        Assert.Equal(0, kit.Kit!.HiddenFaceCount);
        Assert.Equal(BoxFaces + 4, kit.FaceCount);
    }

    // ---- import ----

    [Fact]
    public void AKitImportsAsOneSkinnedMeshOfTheBodyAndItsItems()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var path = KitFiles(out var folder, KitText("items margin=0 {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n"));
            var diagnostics = new List<MeshDiagnostic>();
            var kit = Open(path).ImportSkinned(new PropertySet(), diagnostics);
            Assert.Empty(diagnostics);
            // Two caps (2 triangles each), the tube's four quads, the badge's triangle.
            Assert.Equal((2 * 2 + 4 * 2 + 1) * 3, kit.Indices.Length);
            Assert.Equal(["hips", "spine", "arm"], kit.JointNames);
            // The bounds are what is drawn: the tube's and the badge's, not the hidden sides'.
            Assert.Equal(new Vector3(-TubeHalf, -0.5f, -TubeHalf), kit.BoundsMin);
            Assert.Equal(new Vector3(2.1f, 1.5f, TubeHalf), kit.BoundsMax);
            // The parent alone is the whole box.
            var body = Open(Path.Combine(folder, "body.mesh")).ImportSkinned(new PropertySet(), []);
            Assert.Equal(BoxFaces * 2 * 3, body.Indices.Length);
            // The tube's top ring is skinned as the item's file says: spine 0.7, hips 0.3.
            var spine = Array.IndexOf(kit.JointNames, "spine");
            var hips = Array.IndexOf(kit.JointNames, "hips");
            var top = kit.Vertices.Where(v => v.Position.Y == 1.5f).ToArray();
            Assert.NotEmpty(top);
            Assert.All(top, v => Assert.Equal(0.7f, WeightOn(v, spine), 5));
            Assert.All(top, v => Assert.Equal(0.3f, WeightOn(v, hips), 5));
        }
        finally { MeshDocument.Palettes = previous; }
    }

    [Fact]
    public void WhatAnImportSaysOfAnItemsFaceNamesTheItemsFile()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            // The tube's second face on a gradient the palette doesn't have (its line 16).
            var path = KitFiles(out var folder, tube: Tube(parent: "../body.mesh").Replace("f 2 1 5 6 gradient=cloth", "f 2 1 5 6 gradient=velvet"));
            var tube = Path.Combine(folder, "items", "tube.mesh");
            var diagnostics = new List<MeshDiagnostic>();
            Open(path).ImportSkinned(new PropertySet(), diagnostics);
            var d = Assert.Single(diagnostics);
            Assert.True(MeshFile.SamePath(tube, d.File), d.File);
            Assert.Equal(16, d.Line);
            Assert.Contains("has no gradient `velvet`", d.Message);
            // A list shown with the kit says which file the line is in; with the item, just the line.
            Assert.Equal("tube.mesh line 16", d.Where(path));
            Assert.Equal("line 16", d.Where(tube));
            // The item's own import says the same of the same place.
            var own = new List<MeshDiagnostic>();
            Open(tube).ImportSkinned(new PropertySet(), own);
            Assert.Equal((16, d.Column, d.Message), (Assert.Single(own).Line, own[0].Column, own[0].Message));
        }
        finally { MeshDocument.Palettes = previous; }
    }

    private static int LineOf(string text, string start) =>
        Array.FindIndex(Lf(text).Split('\n'), line => line.TrimStart().StartsWith(start, StringComparison.Ordinal)) + 1;

    [Fact]
    public void WhatAnImportSaysOfAVertexOrAnEdgeNamesTheFileItIsWrittenIn()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            // The body with two more bones that deform and one that doesn't; its first vertex
            // without weights.
            const string arm = "    bone arm parent=spine { head 0 1 0; rot 0 0 -90; length 0.5 }\n";
            var body = Box().Replace(arm, arm + "    bone b4 parent=hips { head 0 1 0 }\n    bone b5 parent=hips { head 0 1 0 }\n" +
                "    bone tip parent=arm deform=#false { head 0.5 1 0; rot 0 0 -90; length 0.1 }\n");
            body = body.Replace("    v -0.1 0 -0.1 { w hips 1 }\n", "    v -0.1 0 -0.1\n");
            // The tube: vertices 0 and 3 without weights (lines 5 and 8), vertex 1 on five bones
            // (line 6), vertex 2 half on the bone that deforms nothing (line 7), and a sharp edge
            // across its opening (line 22).
            var lines = Tube(parent: "../body.mesh").Split('\n');
            lines[4] = lines[4].Replace(" { w hips 1 }", "");
            lines[5] = lines[5].Replace("{ w hips 1 }", "{ w hips 0.3; w spine 0.2; w arm 0.2; w b4 0.15; w b5 0.15 }");
            lines[6] = lines[6].Replace("{ w hips 1 }", "{ w hips 0.5; w tip 0.5 }");
            lines[7] = lines[7].Replace(" { w hips 1 }", "");
            lines[20] += "\n    sharp 0 2";
            var folder = NewFolder();
            var bodyPath = Write(folder, "body.mesh", body);
            var tube = Write(folder, "items/tube.mesh", string.Join('\n', lines));
            // Nothing of the body left out, so its first vertex is in the kit whatever the cover rule.
            var path = Write(folder, "kit.mesh", KitText("items cover=#false {\n    item \"items/tube.mesh\"\n}\n"));

            var resolved = MeshFile.LoadResolved(path);
            Assert.True(MeshFile.SamePath(bodyPath, resolved.VertexFile(0)));
            Assert.Equal(LineOf(body, "v -0.1 0 -0.1"), resolved.VertexLines[0]);
            var first = resolved.Kit!.ItemFirstVertex[0];
            Assert.True(MeshFile.SamePath(tube, resolved.VertexFile(first + 1)));
            Assert.Equal(6, resolved.VertexLines[first + 1]);

            var diagnostics = new List<MeshDiagnostic>();
            Open(path).ImportSkinned(new PropertySet(), diagnostics);
            Assert.DoesNotContain(diagnostics, d => MeshFile.SamePath(d.File, path));
            MeshDiagnostic In(string file, string message) =>
                Assert.Single(diagnostics, d => MeshFile.SamePath(d.File, file) && d.Message.Contains(message));
            Assert.Equal(LineOf(body, "v -0.1 0 -0.1"), In(bodyPath, "1 vertices have no weights").Line);
            Assert.Equal(5, In(tube, "2 vertices have no weights").Line);
            Assert.Equal(6, In(tube, "1 vertices have more than 4 weights").Line);
            Assert.Equal(7, In(tube, "1 weights are on bones with deform=#false").Line);
            Assert.Equal(22, In(tube, "sharp edge 0 2 is not an edge of any face").Line);
            Assert.Equal(5, diagnostics.Count);
            Assert.Equal("tube.mesh line 5", In(tube, "2 vertices have no weights").Where(path));

            // The item's own import says the same of its file: the weights for the whole mesh, as
            // any mesh's (no line), the edge where it is written.
            var own = new List<MeshDiagnostic>();
            Open(tube).ImportSkinned(new PropertySet(), own);
            Assert.All(own, d => Assert.True(MeshFile.SamePath(tube, d.File), d.File));
            Assert.Equal(0, Assert.Single(own, d => d.Message.Contains("2 vertices have no weights")).Line);
            Assert.Equal(0, Assert.Single(own, d => d.Message.Contains("1 vertices have more than 4 weights")).Line);
            Assert.Equal(22, Assert.Single(own, d => d.Message.Contains("sharp edge 0 2 is not an edge of any face")).Line);
        }
        finally { MeshDocument.Palettes = previous; }
    }

    private static float WeightOn(in SkinnedVertex3D v, int joint) =>
        (v.Joint0 == joint ? v.Weights.X : 0f) + (v.Joint1 == joint ? v.Weights.Y : 0f) + (v.Joint2 == joint ? v.Weights.Z : 0f) + (v.Joint3 == joint ? v.Weights.W : 0f);

    // ---- saving: never the composed surface ----

    [Fact]
    public void AResolvedKitSavesItsOwnBytes()
    {
        var text = KitText("ragdoll {\n    body hips { radius 0.3; mass 10 }\n}\nitems margin=0 {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n");
        var path = KitFiles(out _, text);
        var original = File.ReadAllBytes(path);

        // The text of the resolved mesh is the file's: no vertices, faces or edges.
        var resolved = MeshFile.LoadResolved(path);
        Assert.NotEmpty(resolved.Vertices);
        Assert.Equal(original, Encoding.UTF8.GetBytes(resolved.Write()));
        Assert.Equal(original, Encoding.UTF8.GetBytes(resolved.Own().Write()));
        Assert.Empty(resolved.Own().Vertices);

        // The document: loaded resolved, saved, the same bytes.
        var document = Open(path);
        Assert.Null(document.SourceError);
        Assert.True(document.IsKit);
        Assert.NotEmpty(document.Source.Vertices);
        document.Save();
        Assert.Equal(original, File.ReadAllBytes(path));

        // Its surface can't be edited through the document (the editor refuses the modes first).
        var before = document.Source;
        document.SetVertexPositions([.. before.Vertices.Select(v => v + Vector3.UnitX)]);
        document.SetFaces([.. before.Faces.Select(f => f.WithColour("metal", Enumerable.Repeat(0.5f, f.Vertices.Length).ToArray()))]);
        document.SetWeights(new Dictionary<int, MeshWeight[]?> { [0] = null });
        Assert.Same(before, document.Source);

        // An override edit is the kit's own: saved, the file has the new body and still no surface.
        var hips = document.Source.Ragdoll!.FindBody("hips")!.Clone();
        hips.Radius = 0.35f;
        document.SetRagdoll(document.Source.Ragdoll.WithBody(hips));
        Assert.True(document.Source.IsResolvedKit);
        document.Save();
        var saved = File.ReadAllText(path);
        Assert.Equal(Encoding.UTF8.GetString(original).Replace("radius 0.3;", "radius 0.35;"), saved);
        Assert.DoesNotContain("vertices", saved);
        Assert.DoesNotContain("faces", saved);
        Assert.Equal(0.35f, MeshFile.LoadResolved(path).Ragdoll!.FindBody("hips")!.Radius);
    }

    // ---- dependencies: an item changing re-exports the kit ----

    [Fact]
    public void TheParentAndEveryItemAreTheKitsSourceDependencies()
    {
        var path = KitFiles(out var folder);
        var document = Open(path);
        var dependencies = document.SourceDependencies.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(Path.GetFullPath(Path.Combine(folder, "body.mesh")), dependencies);
        Assert.Contains(Path.GetFullPath(Path.Combine(folder, "items", "tube.mesh")), dependencies);
        Assert.Contains(Path.GetFullPath(Path.Combine(folder, "items", "badge.mesh")), dependencies);

        // Project.QueueExport re-exports a document whose SourceWriteTimeUtc is newer than its
        // exported asset: a saved item makes it so.
        var exported = DateTime.UtcNow.AddMinutes(1);
        foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(file, exported.AddMinutes(-5));
        Assert.True(document.SourceWriteTimeUtc <= exported);
        File.SetLastWriteTimeUtc(Path.Combine(folder, "items", "badge.mesh"), exported.AddMinutes(1));
        Assert.True(document.SourceWriteTimeUtc > exported);

        // The items are dependencies even when the kit can't be resolved (one is missing): the
        // file appearing is a change the kit must see.
        var broken = Open(Write(folder, "broken.mesh", KitText("items {\n    item \"items/tube.mesh\"\n    item \"items/cape.mesh\"\n}\n")));
        Assert.NotNull(broken.SourceError);
        Assert.Contains(Path.GetFullPath(Path.Combine(folder, "items", "cape.mesh")),
            broken.SourceDependencies.Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void AnItemsWeightsChangedOnDiskChangeTheKitsExport()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var path = KitFiles(out var folder, KitText("items margin=0 {\n    item \"items/tube.mesh\"\n}\n"));
            var tubePath = Path.Combine(folder, "items", "tube.mesh");
            var document = Open(path);
            var before = document.ImportSkinned(new PropertySet(), []);
            var spine = Array.IndexOf(before.JointNames, "spine");
            Assert.All(before.Vertices.Where(v => v.Position.Y == 1.5f), v => Assert.Equal(0.7f, WeightOn(v, spine), 5));
            var composed = document.Source;
            var first = composed.Kit!.ItemFirstVertex[0];
            Assert.Equal(0.7f, composed.WeightsOf(first + 4)![0].Weight);

            // The tube's top ring painted onto spine alone, saved (the file on disk changes).
            File.WriteAllText(tubePath, File.ReadAllText(tubePath).Replace("{ w spine 0.7; w hips 0.3 }", "{ w spine 1 }"));

            // The export reads the files again: the kit's vertices there are on spine alone.
            var after = Open(path).ImportSkinned(new PropertySet(), []);
            Assert.Equal(before.Vertices.Length, after.Vertices.Length);
            Assert.Equal(before.Indices, after.Indices);
            Assert.All(after.Vertices.Where(v => v.Position.Y == 1.5f), v => Assert.Equal(1f, WeightOn(v, spine), 5));
            Assert.NotEqual(before.Vertices.Select(v => v.Weights), after.Vertices.Select(v => v.Weights));

            // An open kit takes the change in place (Project.UpdateExports tells it), an unsaved
            // override of its own kept.
            var hips = document.Source.Ragdoll!.FindBody("hips")!.Clone();
            hips.Radius = 0.4f;
            document.SetRagdoll(document.Source.Ragdoll.WithBody(hips));
            document.OnSourceDependencyChanged(tubePath);
            Assert.Null(document.SourceError);
            Assert.NotSame(composed, document.Source);
            Assert.Equal([("spine", 1f)], document.Source.WeightsOf(first + 4)!.Select(w => (w.Bone, w.Weight)));
            Assert.Equal(0.4f, document.Source.Ragdoll!.FindBody("hips")!.Radius);
            Assert.True(document.Source.IsOverridden("hips"));
            // Not one of its files: nothing happens.
            var same = document.Source;
            document.OnSourceDependencyChanged(Path.Combine(folder, "items", "badge.mesh"));
            Assert.Same(same, document.Source);

            // An item that stops fitting: the kit says so and keeps what it showed.
            File.WriteAllText(tubePath, File.ReadAllText(tubePath).Replace("w spine 1", "w wing 1"));
            document.OnSourceDependencyChanged(tubePath);
            Assert.Same(same, document.Source);
            Assert.Throws<InvalidDataException>(() => Open(path).ImportSkinned(new PropertySet(), []));
        }
        finally { MeshDocument.Palettes = previous; }
    }

    // ---- what the editor shows: an item's unsaved edits (a nested editor closed) ----

    // Every document the test opened, by full path (MeshPropImports.Documents: the project's).
    private static Func<string, MeshDocument?> Documents(params MeshDocument[] documents) =>
        file => documents.FirstOrDefault(d => MeshFile.SamePath(d.Path, file));

    // The tube's vertices where the kit composes them.
    private static List<Vector3> TubeInKit(MeshDocument kit)
    {
        var composed = kit.Source;
        var first = composed.Kit!.ItemFirstVertex[0];
        return composed.Vertices.GetRange(first, composed.Kit.Items[0].Vertices.Count);
    }

    [Fact]
    public void TheBodyEditedInTheKitSavesToItsOwnFileAndNeverIntoTheKit()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var path = KitFiles(out var folder, KitText("items cover=#false {\n    item \"items/tube.mesh\"\n    item \"items/badge.mesh\"\n}\n"));
            var bodyPath = Path.Combine(folder, "body.mesh");
            var kitBytes = File.ReadAllBytes(path);
            var kit = Open(path);
            var body = Open(bodyPath);
            var tube = Open(Path.Combine(folder, "items", "tube.mesh"));
            MeshPropImports.Documents = Documents(kit, body, tube);

            // A kit refers to its body seamlessly (edited in the kit, MeshEditor.KitBody.cs); an
            // item, a plain variant, to its parent as a document of its own.
            var context = kit.ParentNestedContext(body);
            Assert.True(context.Seamless);
            Assert.Equal(MeshBackdropOmit.ParentContext, context.Kind);
            Assert.False(tube.ParentNestedContext(body).Seamless);

            // The kit's own document is never edited: geometry asked of it is refused.
            var composed = kit.Source;
            kit.SetVertexPositions([.. kit.Source.Vertices.Select(v => v + Vector3.UnitY)]);
            Assert.Same(composed, kit.Source);
            Assert.False(kit.IsModified);

            // The body edited (its document is the one the edit modes work on): the kit shows it,
            // unsaved, every body vertex moved.
            var parentCount = composed.Kit!.ParentVertexCount;
            var before = composed.Vertices.GetRange(0, parentCount);
            var up = new Vector3(0, 0.25f, 0);
            body.SetVertexPositions([.. body.Source.Vertices.Select(v => v + up)]);
            body.IncrementVersion();
            Assert.True(body.IsModified);
            Assert.True(kit.TakeOpenSources());
            Assert.Equal(before.Select(v => v + up), kit.Source.Vertices.GetRange(0, parentCount));
            Assert.False(kit.IsModified);

            // Ctrl+S (every document): the body's file has the edit, the kit's file its own bytes.
            body.Save();
            kit.Save();
            Assert.False(body.IsModified);
            Assert.Equal(kitBytes, File.ReadAllBytes(path));
            Assert.Equal(before.Select(v => v + up), MeshFile.Load(bodyPath).Vertices.GetRange(0, parentCount));
            Assert.DoesNotContain("vertices", File.ReadAllText(path));
            // The import composes the files: the body as saved, in every kit wearing it.
            Assert.Equal(before.Select(v => v + up), MeshFile.LoadResolved(path).Vertices.GetRange(0, parentCount));
            kit.OnSourceDependencyChanged(bodyPath);
            Assert.Equal(before.Select(v => v + up), kit.Source.Vertices.GetRange(0, parentCount));
            Assert.False(kit.IsModified);
        }
        finally
        {
            MeshPropImports.Documents = null;
            MeshDocument.Palettes = previous;
        }
    }

    [Fact]
    public void AnItemEditedInANestedEditorShowsInTheOpenKitUnsavedButNeverInItsExport()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var path = KitFiles(out var folder);
            var tubePath = Path.Combine(folder, "items", "tube.mesh");
            var kitBytes = File.ReadAllBytes(path);
            var tubeBytes = File.ReadAllBytes(tubePath);
            var kit = Open(path);
            var tube = Open(tubePath);
            MeshPropImports.Documents = Documents(kit, tube);
            var file = TubeInKit(kit);
            var composedFromFile = kit.Source;
            // An undo snapshot of the kit taken before the item changed (Undo.Record's clone).
            var snapshot = new SkinnedMeshDocument();
            snapshot.Clone(kit);

            // Nothing edited: nothing taken, nothing composed.
            Assert.False(kit.TakeOpenSources());
            Assert.Same(composedFromFile, kit.Source);
            Assert.Equal(0, kit.OpenSourceTakes);

            // The item edited in its own editor (an undo step that marks it modified), then left
            // unsaved: the kit composes it as edited.
            var itemSnapshot = new SkinnedMeshDocument();
            itemSnapshot.Clone(tube);
            var up = new Vector3(0, 0.3f, 0);
            tube.SetVertexPositions([.. tube.Source.Vertices.Select(v => v + up)]);
            tube.IncrementVersion();
            Assert.True(tube.IsModified);
            Assert.True(kit.TakeOpenSources());
            Assert.Equal(file.Select(v => v + up), TubeInKit(kit));
            Assert.Same(tube.Source.Vertices, kit.Source.Kit!.Items[0].Vertices);
            Assert.True(kit.Source.IsResolvedKit);
            // Taken in, not an edit of the kit: unmodified, its save is its file's bytes.
            Assert.False(kit.IsModified);
            // Asked again with nothing changed: nothing composed again.
            var shown = kit.Source;
            Assert.False(kit.TakeOpenSources());
            Assert.Same(shown, kit.Source);
            Assert.Equal(1, kit.OpenSourceTakes);

            // The export (and the import) compose the files: the edit is in neither.
            var exported = kit.ImportSkinned(new PropertySet(), []);
            Assert.Equal(1.5f, exported.Vertices.Max(v => v.Position.Y), 4);
            Assert.Equal(file, TubeInKit(Open(path)));
            // (Its own offsets: the editor's composition keeps the body's faces under the items.)
            var imported = MeshFile.LoadResolved(path);
            Assert.Equal(file, imported.Vertices.GetRange(imported.Kit!.ItemFirstVertex[0], file.Count));
            kit.Save();
            Assert.Equal(kitBytes, File.ReadAllBytes(path));
            Assert.Equal(tubeBytes, File.ReadAllBytes(tubePath));

            // An undo of the kit's own step made before: its overrides then, the item as shown now.
            kit.Clone(snapshot);
            Assert.Equal(file.Select(v => v + up), TubeInKit(kit));

            // The item's undo: the kit follows.
            tube.Clone(itemSnapshot);
            tube.IncrementVersion();
            Assert.True(kit.TakeOpenSources());
            Assert.Equal(file, TubeInKit(kit));

            // Edited again and saved: the file is the edit; the kit shows the same, and the file's
            // change coming in after it (Project.UpdateExports) composes nothing new.
            tube.SetVertexPositions([.. tube.Source.Vertices.Select(v => v + up)]);
            tube.IncrementVersion();
            Assert.True(kit.TakeOpenSources());
            tube.Save();
            Assert.False(tube.IsModified);
            Assert.True(kit.TakeOpenSources());
            Assert.Equal(file.Select(v => v + up), TubeInKit(kit));
            var composition = kit.Source.Kit;
            kit.OnSourceDependencyChanged(tubePath);
            Assert.Same(composition, kit.Source.Kit);
            Assert.Equal(file.Select(v => v + up), TubeInKit(kit));
            Assert.False(kit.IsModified);
            Assert.Equal(kitBytes, File.ReadAllBytes(path));
            Assert.Equal(1.8f, kit.ImportSkinned(new PropertySet(), []).Vertices.Max(v => v.Position.Y), 4);
        }
        finally
        {
            MeshPropImports.Documents = null;
            MeshDocument.Palettes = previous;
        }
    }

    [Fact]
    public void AnItemEditedUnsavedThatNoLongerFitsKeepsWhatTheKitShowed()
    {
        var path = KitFiles(out var folder);
        var tubePath = Path.Combine(folder, "items", "tube.mesh");
        var kit = Open(path);
        var tube = Open(tubePath);
        MeshPropImports.Documents = Documents(kit, tube);
        try
        {
            var shown = kit.Source;
            // A weight on a bone the body lacks (unsaved): the kit says so once and keeps what it showed.
            tube.SetWeights(new Dictionary<int, MeshWeight[]?> { [0] = [new MeshWeight("wing", 1f)] });
            tube.IncrementVersion();
            Assert.False(kit.TakeOpenSources());
            Assert.Same(shown, kit.Source);
            Assert.NotNull(kit.SourceError);
            Assert.False(kit.TakeOpenSources());                       // not tried again each frame
            Assert.Equal(0, kit.OpenSourceTakes);

            // Fixed: taken in, the error gone.
            tube.SetWeights(new Dictionary<int, MeshWeight[]?> { [0] = [new MeshWeight("hips", 1f)] });
            Assert.True(kit.TakeOpenSources());
            Assert.Null(kit.SourceError);
        }
        finally { MeshPropImports.Documents = null; }
    }

    // ---- the editor's outliner ----

    [Fact]
    public void TheOutlinerListsTheParentThenTheItems()
    {
        var kit = MeshFile.LoadResolved(KitFiles(out _));
        var tree = MeshOutlinerTree.Build(kit);
        Assert.Equal([MeshOutlinerKind.Parent, MeshOutlinerKind.Item, MeshOutlinerKind.Item], tree.Mesh.Select(n => n.Kind));
        // An item by its file's name, the path the kit writes kept for Open.
        Assert.Equal(["tube", "badge"], tree.Mesh.Where(n => n.Kind == MeshOutlinerKind.Item).Select(n => n.Label));
        Assert.Equal(["items/tube.mesh", "items/badge.mesh"], tree.Mesh.Where(n => n.Kind == MeshOutlinerKind.Item).Select(n => n.Name));
        Assert.All(tree.Mesh, n => Assert.Null(n.Tag));      // no kind words: the parent first, then the items
        // A plain variant has none.
        var item = MeshFile.LoadResolved(kit.Kit!.ItemFiles[0]);
        Assert.DoesNotContain(MeshOutlinerTree.Build(item).Mesh, n => n.Kind == MeshOutlinerKind.Item);
    }

    // ---- the Body switch of an item ----

    [Fact]
    public void AnItemsBodySwitchRoundTripsInItsMeta()
    {
        KitFiles(out var folder);
        var tubePath = Path.Combine(folder, "items", "tube.mesh");
        File.WriteAllText(tubePath + ".meta", "[editor]\nexport = false\nshow_parent = worn\nkept = 1\n\n[tool]\nfit = 0.01\n");
        // (Document.LoadMetadata, which a project calls on load, also snaps the workspace position
        // to the editor's grid: the part of it a document overrides is called here.)
        var document = Open(tubePath);
        document.LoadMetadata(PropertySet.LoadFile(tubePath + ".meta")!);
        // An item whose .meta says worn opens that way; it is not exported by itself.
        Assert.Equal(MeshBodyView.Worn, document.Body);
        Assert.False(document.IsMetaModified);

        // The switch is no edit of the mesh: only the .meta is to save.
        var source = document.Source;
        Assert.True(document.SetBody(MeshBodyView.Full));
        Assert.False(document.SetBody(MeshBodyView.Full));
        Assert.True(document.IsMetaModified);
        Assert.False(document.IsModified);
        Assert.Same(source, document.Source);

        // Saved the way a document that was not edited is (Project.SaveAll): the key changes, the
        // keys and groups the editor doesn't know stay.
        var mesh = File.ReadAllBytes(tubePath);
        document.SaveLayoutMetadata();
        Assert.False(document.IsMetaModified);
        Assert.Equal(mesh, File.ReadAllBytes(tubePath));
        var meta = PropertySet.LoadFile(tubePath + ".meta")!;
        Assert.Equal("full", meta.GetString("editor", "show_parent", ""));
        Assert.False(meta.GetBool("editor", "export", true));
        Assert.Equal("1", meta.GetString("editor", "kept", ""));
        Assert.Equal("0.01", meta.GetString("tool", "fit", ""));

        // Read again: full; off takes the key away; the full save writes it too.
        var again = Open(tubePath);
        again.LoadMetadata(PropertySet.LoadFile(tubePath + ".meta")!);
        Assert.Equal(MeshBodyView.Full, again.Body);
        again.SetBody(MeshBodyView.Off);
        again.SaveLayoutMetadata();
        Assert.False(PropertySet.LoadFile(tubePath + ".meta")!.HasKey("editor", "show_parent"));
        again.SetBody(MeshBodyView.Worn);
        again.SaveMetadata();
        Assert.Equal("worn", PropertySet.LoadFile(tubePath + ".meta")!.GetString("editor", "show_parent", ""));
        Assert.Equal("0.01", PropertySet.LoadFile(tubePath + ".meta")!.GetString("tool", "fit", ""));

        // An unknown word is off.
        File.WriteAllText(tubePath + ".meta", "[editor]\nshow_parent = sideways\n");
        var odd = Open(tubePath);
        odd.LoadMetadata(PropertySet.LoadFile(tubePath + ".meta")!);
        Assert.Equal(MeshBodyView.Off, odd.Body);
    }

    [Fact]
    public void TheBodysEyeShowsItAgainAsItWas()
    {
        // The outliner's eye hides the body (off) and shows it again in the view it had (BodyShown);
        // the worn / full link swaps the two and never hides it.
        KitFiles(out var folder);
        var tubePath = Path.Combine(folder, "items", "tube.mesh");
        File.WriteAllText(tubePath + ".meta", "[editor]\nexport = false\n");
        var document = Open(tubePath);
        document.LoadMetadata(PropertySet.LoadFile(tubePath + ".meta")!);
        // No key: hidden, and shown it is worn.
        Assert.Equal(MeshBodyView.Off, document.Body);
        Assert.Equal(MeshBodyView.Worn, document.BodyShown);
        Assert.True(document.SetBody(document.BodyShown));
        Assert.Equal(MeshBodyView.Worn, document.Body);

        // The link: worn <-> full; off has no other.
        Assert.Equal(MeshBodyView.Full, MeshBodyViews.Other(MeshBodyView.Worn));
        Assert.Equal(MeshBodyView.Worn, MeshBodyViews.Other(MeshBodyView.Full));
        Assert.Equal(MeshBodyView.Off, MeshBodyViews.Other(MeshBodyView.Off));
        document.SetBody(MeshBodyViews.Other(document.Body));
        Assert.Equal(MeshBodyView.Full, document.Body);

        // Hidden and shown again: full, the view it had.
        Assert.True(document.SetBody(MeshBodyView.Off));
        Assert.Equal(MeshBodyView.Full, document.BodyShown);
        document.SetBody(document.BodyShown);
        Assert.Equal(MeshBodyView.Full, document.Body);
        // Still no edit of the mesh.
        Assert.False(document.IsModified);

        // An item whose .meta says full comes back full after the eye, never written by it.
        File.WriteAllText(tubePath + ".meta", "[editor]\nshow_parent = full\n");
        var again = Open(tubePath);
        again.LoadMetadata(PropertySet.LoadFile(tubePath + ".meta")!);
        again.SetBody(MeshBodyView.Off);
        Assert.Equal(MeshBodyView.Full, again.BodyShown);
    }

    // ---- the editor's composition: the body under the items kept, shown while they are hidden ----

    [Fact]
    public void TheEditorKeepsTheBodyUnderTheItemsAndShowsItWhenTheyAreHidden()
    {
        // Trousers (the lower tube) and a shirt (the upper one) meet at the box's middle: each
        // alone hides the sides under it, the faces where they meet are hidden only by both.
        var folder = NewFolder();
        Write(folder, "body.mesh", Box());
        Write(folder, "items/lower.mesh", Tube(-0.5f, 0.5f, "../body.mesh"));
        Write(folder, "items/upper.mesh", Tube(0.5f, 1.5f, "../body.mesh"));
        var path = Write(folder, "kit.mesh", KitText("items margin=0 {\n    item \"items/lower.mesh\"\n    item \"items/upper.mesh\"\n}\n"));

        // The import's composition: the hidden faces left out, no covers.
        var file = MeshFile.LoadResolved(path);
        var hidden = file.Kit!.HiddenParentFaces;
        Assert.False(file.Kit.KeepsCovered);
        Assert.Empty(file.Kit.CoveredFaces);
        Assert.Equal(BoxSides, file.Kit.HiddenFaceCount);
        Assert.Equal(BoxFaces - BoxSides + 8, file.FaceCount);

        // The editor's: every body face kept, in its place, the same ones hidden.
        var document = Open(path);
        var shown = document.Source;
        var kit = shown.Kit!;
        Assert.True(kit.KeepsCovered);
        Assert.Equal(hidden, kit.HiddenParentFaces);
        Assert.Equal(BoxFaces + 8, shown.FaceCount);
        Assert.Equal(BoxFaces, kit.ParentFaceCount);
        Assert.Equal(Enumerable.Range(0, BoxFaces), kit.ParentFaces);
        Assert.Equal(Enumerable.Range(0, BoxSides), kit.CoveredFaces);
        Assert.Equal(BoxVertices - 8, kit.CoveredOnlyVertices);
        Assert.Equal(BoxFaces, kit.ItemFirstFace[0]);

        // Which item hides what: the lower half under the trousers alone, the upper under the
        // shirt alone, the middle under both together (each touches it).
        var body = shown.ParentMesh!;
        var lower = MeshFile.HiddenUnder(body, [kit.Items[0]], 0f);
        var upper = MeshFile.HiddenUnder(body, [kit.Items[1]], 0f);
        Assert.Contains(true, lower);
        Assert.Contains(true, upper);
        var both = 0;
        for (var f = 0; f < BoxSides; f++)
        {
            Assert.Equal((lower[f] ? 1UL : 0) | (upper[f] ? 2UL : 0), kit.CoveredBy![f]);
            Assert.NotEqual(0UL, kit.TouchedBy![f]);
            if (!lower[f] && !upper[f])
            {
                Assert.Equal(3UL, kit.TouchedBy[f]);
                both++;
            }
        }
        Assert.True(both > 0);

        // Every item shown: the body's hidden faces left out, as the import draws it.
        var hide = new HashSet<string>();
        var ranges = new List<int>();
        bool[] Omitted()
        {
            MeshKitPart.Omits(kit, hide.Contains, -1, false, ranges);
            var omitted = new bool[shown.FaceCount];
            for (var i = 0; i < ranges.Count; i += 2)
                for (var f = ranges[i]; f < ranges[i] + ranges[i + 1]; f++) omitted[f] = true;
            return omitted;
        }
        Omitted();
        Assert.Equal([0, BoxSides], ranges);
        Assert.Equal(0, MeshKitPart.Revealed(kit, hide.Contains));

        // The trousers hidden: what the shirt alone hides stays out, nothing else (no hole, and
        // nothing under the shirt drawn through it).
        hide.Add("item:lower");
        var omitted = Omitted();
        for (var f = 0; f < BoxSides; f++) Assert.Equal(upper[f], omitted[f]);
        Assert.Equal(BoxSides - upper.Count(h => h), MeshKitPart.Revealed(kit, hide.Contains));
        // ... and the item edited over the kit still covers (it draws itself).
        hide.Clear();
        MeshKitPart.Omits(kit, hide.Contains, 0, false, ranges);
        Assert.Equal([0, BoxSides, kit.ItemFirstFace[0], kit.ItemFaceCounts[0]], ranges);

        // Both hidden: the whole body; the body hidden: all of it out as before.
        hide.Add("item:lower");
        hide.Add("item:upper");
        Assert.DoesNotContain(true, Omitted().AsSpan(0, BoxFaces).ToArray());
        Assert.Equal(BoxSides, MeshKitPart.Revealed(kit, hide.Contains));
        hide.Add("body");
        MeshKitPart.Omits(kit, hide.Contains, -1, false, ranges);
        Assert.Equal([0, BoxFaces, kit.ItemFirstFace[0], kit.ItemFaceCounts[0], kit.ItemFirstFace[1], kit.ItemFaceCounts[1]], ranges);

        // A click on a body face under a shown item picks nothing there.
        hide.Clear();
        var positions = shown.Vertices.ToArray();
        hide.Add("item:lower");
        hide.Add("item:upper");
        Assert.Equal("body", MeshKitPart.Pick(shown, kit, positions, new Vector3(0, 0.25f, -2), Vector3.UnitZ, hide.Contains, out _));
        hide.Remove("item:upper");
        Assert.Equal("body", MeshKitPart.Pick(shown, kit, positions, new Vector3(0, 0.25f, -2), Vector3.UnitZ, hide.Contains, out _));
        // From between the shirt and the skin: through the body under the shirt to its far side.
        hide.Clear();
        Assert.Equal("item:upper", MeshKitPart.Pick(shown, kit, positions, new Vector3(0, 0.9f, -0.115f), Vector3.UnitZ, hide.Contains, out _));
        hide.Add("item:upper");
        Assert.Equal("body", MeshKitPart.Pick(shown, kit, positions, new Vector3(0, 0.9f, -0.115f), Vector3.UnitZ, hide.Contains, out _));

        // The export is the file's composition, whatever the editor keeps; the kit's save is its
        // own text.
        var before = File.ReadAllBytes(path);
        document.Save();
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(file.FaceCount, MeshFile.LoadResolved(path).FaceCount);
    }

    [Fact]
    public void WornIsTheBodyAKitOfThatOneItemDraws()
    {
        // The editor's Body `worn` asks MeshFile.HiddenUnder for the item alone at the default
        // margin: the faces a kit of that one item leaves out.
        var path = KitFiles(out var folder, KitText("items {\n    item \"items/tube.mesh\"\n}\n"));
        var kit = MeshFile.LoadResolved(path);
        var item = MeshFile.LoadResolved(Path.Combine(folder, "items", "tube.mesh"));
        Assert.True(item.IsResolvedVariant);
        Assert.False(item.IsKit);
        Assert.Equal(kit.Kit!.HiddenParentFaces, MeshFile.HiddenUnder(item.ParentMesh!, [item]));
    }

    [Fact]
    public void TheImportSaysWhichFaceEachTriangleIsOf()
    {
        // What `worn` draws: the body's import without the hidden faces' triangles.
        var body = MeshFile.Parse(Box(), "body.mesh");
        var faces = new List<int>();
        var sources = new List<int>();
        var imported = MeshImporter.Import(body, Palette, "body", [], sources, triangleFaces: faces);
        Assert.Equal(imported.Indices.Length, faces.Count * 3);
        Assert.Equal(BoxFaces * 2, faces.Count);
        var all = body.Faces.ToList();
        for (var t = 0; t < faces.Count; t++)
        {
            Assert.InRange(faces[t], 0, BoxFaces - 1);
            // In face order, and every corner of the triangle is a corner of its face.
            if (t > 0) Assert.True(faces[t] >= faces[t - 1]);
            for (var k = 0; k < 3; k++)
                Assert.Contains(sources[(int)imported.Indices[t * 3 + k]], all[faces[t]].Vertices);
        }
    }

    // ---- the kit drawn around an item being edited (MeshEditor.KitContext.cs) ----

    [Fact]
    public async Task AroundAnItemBeingEditedTheCoverIsFoundOnAWorkerAndLands()
    {
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => Palette;
        try
        {
            var path = KitFiles(out var folder);
            var tubePath = Path.Combine(folder, "items", "tube.mesh");
            var kit = Open(path);
            var tube = Open(tubePath);
            MeshPropImports.Documents = Documents(kit, tube);
            var file = kit.Source.Kit!;
            Assert.True(file.HiddenFaceCount > 0);
            Assert.False(file.CoverPending);

            // A weight edit (the same positions and faces): the faces hidden are the kept
            // composition's, at once, with no worker.
            tube.SetWeights(new Dictionary<int, MeshWeight[]?> { [0] = [new MeshWeight("spine", 1f)] });
            tube.IncrementVersion();
            Assert.True(kit.TakeOpenSources(coverMayLag: true));
            Assert.False(kit.Source.Kit!.CoverPending);
            Assert.Equal(file.HiddenParentFaces, kit.Source.Kit.HiddenParentFaces);

            // Moved off the body: composed at once with the item as edited and the faces the last
            // composition hid, the right ones found on a worker.
            var away = new Vector3(2, 0, 0);
            tube.SetVertexPositions([.. tube.Source.Vertices.Select(v => v + away)]);
            tube.IncrementVersion();
            Assert.True(kit.TakeOpenSources(coverMayLag: true));
            var lagged = kit.Source.Kit!;
            Assert.True(lagged.CoverPending);
            Assert.Equal(file.HiddenParentFaces, lagged.HiddenParentFaces);
            Assert.Same(tube.Source.Vertices, lagged.Items[0].Vertices);
            await lagged.PendingCover!.WaitAsync(TimeSpan.FromSeconds(30));

            // Landed: the next take composes again with them, and then nothing more.
            Assert.True(kit.TakeOpenSources(coverMayLag: true));
            var landed = kit.Source.Kit!;
            Assert.False(landed.CoverPending);
            Assert.Equal(0, landed.HiddenFaceCount);
            Assert.Equal(MeshFile.HiddenUnder(kit.Source.ParentMesh!, landed.Items, landed.Margin), landed.HiddenParentFaces);
            Assert.False(kit.TakeOpenSources(coverMayLag: true));

            // Without the lag (every other composition: the import, a nested editor closing): found
            // at once.
            tube.SetVertexPositions([.. tube.Source.Vertices.Select(v => v - away)]);
            tube.IncrementVersion();
            Assert.True(kit.TakeOpenSources());
            Assert.False(kit.Source.Kit!.CoverPending);
            Assert.Equal(file.HiddenParentFaces, kit.Source.Kit.HiddenParentFaces);
            Assert.False(kit.IsModified);
        }
        finally
        {
            MeshPropImports.Documents = null;
            MeshDocument.Palettes = previous;
        }
    }
}
