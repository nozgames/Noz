using NoZ;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class ShadeTests
{
    private const string Source = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
            v 0 0 1
            v 0 -1 0
            v 2 1 0
        }
        faces part=pack noshot=#true {
            f 0 1 2 gradient=cloth_navy tone=0.333
            f 0 2 3 gradient=cloth_navy
            f 0 3 4 gradient=metal_steel
            f 1 0 5 gradient=metal_steel smooth=#false
        }
        faces part=badge emission=0.25 {
            f 2 1 6 gradient=metal_brass
        }
        faces part=hull role=collision {
            f 4 3 5
        }
        edges {
            sharp 2 0
            sharp 4 5
        }
        sockets {
            socket strap { position 1 0 0 }
        }
        """;

    [Fact]
    public void ShadeUpdatesOnlyRequestedRenderPartsAndPreservesHardBoundaries()
    {
        var input = TestPaths.Scratch("source.mesh");
        var output = Path.Combine(Path.GetDirectoryName(input)!, "smoothed.mesh");
        File.WriteAllText(input, Source);
        Assert.Equal(0, Program.Run(["shade", input, output, "--parts", "pack", "--angle", "60"]));
        Assert.Equal(Source, File.ReadAllText(input));
        var doc = KdlDocument.Load(output);
        var groups = doc.NodesNamed("faces").ToArray();
        Assert.True(groups[0].PropBool("smooth", false));
        Assert.True(groups[0].PropBool("noshot", false));
        Assert.False(groups[0].ChildrenNamed("f").Last().PropBool("smooth", true));
        Assert.Equal(0.333f, groups[0].ChildrenNamed("f").First().PropFloat("tone", 0));
        Assert.False(groups[1].HasProp("smooth"));
        Assert.Equal(0.25f, groups[1].PropFloat("emission", 0));
        Assert.False(groups[2].HasProp("smooth"));
        Assert.Single(doc.NodesNamed("sockets").Single().ChildrenNamed("socket"));
        var edges = doc.NodesNamed("edges").SelectMany(g => g.ChildrenNamed("sharp"))
            .Select(e => (e.GetInt(0), e.GetInt(1))).ToArray();
        Assert.DoesNotContain((2, 0), edges);
        Assert.DoesNotContain((0, 2), edges);
        Assert.Contains((0, 3), edges); // right angle
        Assert.Contains((0, 1), edges); // flat face
        Assert.Contains((1, 2), edges); // other part
        Assert.Contains((4, 5), edges); // existing mark outside selection
        var written = File.ReadAllText(output);
        Assert.Equal(written, MeshFile.Parse(written, output).Write());
        var second = Path.ChangeExtension(output, ".second.mesh");
        Assert.Equal(0, Program.Run(["shade", output, second, "--parts", "pack", "--angle", "60"]));
        Assert.Equal(File.ReadAllText(output), File.ReadAllText(second));
    }

    // What shade writes reads back unchanged in the editor (MeshFile.Write's form): a group made
    // smooth gets `smooth` after its part (not after its flags), a face's own `smooth=#true` in it
    // goes (the group's now), and a first sharp edge starts an `edges` block after the face groups,
    // not after the lights.
    [Fact]
    public void ShadeWritesTheEditorsForm()
    {
        const string source = """
            version 1
            palette palette
            vertices {
                v 0 0 0
                v 1 0 0
                v 1 1 0
                v 0 1 0
                v 0 0 1
            }
            faces part=pack noshot=#true emission=0.5 {
                f 0 1 2 gradient=cloth_navy smooth=#true
                f 0 2 3 gradient=cloth_navy
                f 0 3 4 gradient=metal_steel smooth=#false
            }
            lights {
                light lamp { position 0 1 0; color 1 0.8 0.5; radius 2; intensity 0.5 }
            }

            """;
        var input = TestPaths.Scratch("canonical_source.mesh");
        var output = Path.Combine(Path.GetDirectoryName(input)!, "canonical_shaded.mesh");
        File.WriteAllText(input, source);
        Assert.Equal(0, Program.Run(["shade", input, output, "--angle", "30"]));
        var written = File.ReadAllText(output);
        Assert.Equal(written, MeshFile.Parse(written, output).Write());
        Assert.Contains("faces part=pack smooth=#true noshot=#true emission=0.5 {", written);
        Assert.Contains("f 0 1 2 gradient=cloth_navy\n", written.Replace("\r\n", "\n"));
        Assert.Contains("smooth=#false", written);
        Assert.True(written.IndexOf("edges {", StringComparison.Ordinal) < written.IndexOf("lights {", StringComparison.Ordinal));
    }

    [Fact]
    public void ShadeRefusesInvalidRequestsBeforeWriting()
    {
        var input = TestPaths.Scratch("refuse.mesh");
        var output = Path.Combine(Path.GetDirectoryName(input)!, "missing.mesh");
        File.WriteAllText(input, Source);
        Assert.Equal(2, Program.Run(["shade", input, input, "--angle", "55"]));
        foreach (var angle in new[] { "-1", "NaN", "181" })
            Assert.Equal(2, Program.Run(["shade", input, output, "--angle", angle]));
        Assert.Equal(2, Program.Run(["shade", input, output, "--angle", "70", "--parts", "hull"]));
        Assert.False(File.Exists(output));
        Assert.Equal(Source, File.ReadAllText(input));
    }
}
