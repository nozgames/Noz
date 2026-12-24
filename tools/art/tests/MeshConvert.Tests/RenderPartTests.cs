using System.Numerics;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class RenderPartTests
{
    [Fact]
    public void ProxyOnlyMeshDoesNotFrameAnEmptyPreview()
    {
        var path = TestPaths.Scratch("proxy.mesh");
        File.WriteAllText(path, """
            version 1
            vertices { v 0 0 0; v 0 1 0; v 1 0 0 }
            faces role=shot { f 0 1 2 }
            """);
        var error = Assert.Throws<ArgumentException>(() => Render.Run(path, path, 64, ["clay"], TestPaths.Palette));
        Assert.Contains("No visible faces", error.Message);
    }

    // A render command's settings are its own: the next one on the thread (a test's, the kept worker's) drew
    // posed, or stopped at "has no bones", by what was left.
    [Theory]
    [InlineData("--clip", "idle@0")]
    [InlineData("--front", "+x")]
    [InlineData("--box", "-1,0,-1,1,2,1")]
    [InlineData("--props", "0")]
    [InlineData("--pose", "squat")]
    [InlineData("--pose", "no_such_pose")]      // one that fails leaves nothing either
    public void ARenderCommandLeavesNoneOfItsSettings(string option, string value)
    {
        var body = TestProject.Character("captain");
        var path = TestPaths.Scratch("posed.mesh");
        Assert.Equal(value == "no_such_pose" ? 2 : 0, Program.Main(["render", body, path, "--size", "32", "--modes", "clay", "--views", "a", option, value, "--palette", TestPaths.Palette]));
        // A thing without bones: a pose or a clip left over would stop it, a box or a front turn it.
        byte[] Plain(string name)
        {
            Assert.True((int)Render.Run(TestProject.Prop("spear"), Path.Combine(Path.GetDirectoryName(path)!, name), 32, ["clay"], TestPaths.Palette, ["a"])["tris"]! > 0);
            return File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path)!, name + "_clay_a.png"));
        }
        var after = Plain("after");
        byte[]? fresh = null;
        var thread = new Thread(() => fresh = Plain("fresh"));
        thread.Start();
        thread.Join();
        Assert.Equal(fresh, after);
    }

    // A lamp's bracket and its glass.
    private static string TwoParts()
    {
        var path = TestPaths.Scratch("two.mesh");
        var bracket = TestProject.BoxText("metal_iron", null, (new(-0.1f, 0, -0.1f), new(0.1f, 0.4f, 0.1f)));
        var glass = TestProject.BoxText("glow_ember", null, (new(-0.15f, 0.4f, -0.15f), new(0.15f, 0.8f, 0.15f)));
        var faces = glass[glass.IndexOf("faces", StringComparison.Ordinal)..].Split('\n').Select(l => l.StartsWith("    f ", StringComparison.Ordinal)
            ? "    f " + string.Join(' ', l.Trim().Split(' ')[1..5].Select(i => int.Parse(i) + 8)) + " gradient=glow_ember" : l);
        File.WriteAllText(path, "version 1\npalette palette\n" + bracket + glass[..glass.IndexOf("faces", StringComparison.Ordinal)] + string.Join('\n', faces).Replace("faces ", "faces part=glass "));
        return path;
    }

    [Theory]
    [InlineData(MeshRole.Shot)]
    [InlineData(MeshRole.Collision)]
    public void LampPreviewMatchesTheNativeDrawnPartsEvenWhenAProxyExtendsPastThem(MeshRole role)
    {
        var lamp = MeshFile.Load(TwoParts());
        var path = TestPaths.Scratch("lamp.mesh");
        var modes = new[] { "textured", "clay", "wire" };
        lamp.Groups[0].Role = MeshRole.Both;
        lamp.Groups[1].NoShot = true;
        lamp.SharpEdges.Add(new(0, 1, 0, 0));
        File.WriteAllText(path, lamp.Write());
        var original = Render.Run(path, path, 96, modes, TestPaths.Palette, ["a"]);

        // Put a hidden vertex first. Its proxy shares a visible edge, and its tip would
        // change the framing even if the render skipped only the triangle.
        lamp.Vertices.Insert(0, new Vector3(0, 4, 2));
        foreach (var face in lamp.Groups.SelectMany(g => g.Faces))
            for (var i = 0; i < face.Vertices.Length; i++)
                face.Vertices[i]++;
        lamp.SharpEdges = [new(1, 2, 0, 0), new(0, 1, 0, 0)];
        lamp.Groups.Add(new() { Part = "proxy", Role = role, Faces = [new() { Vertices = [0, 1, 2] }] });
        File.WriteAllText(path, lamp.Write());

        var imported = MeshImporter.Import(MeshFile.Load(path), MeshPalette.Load(TestPaths.Palette), "lamp", []);
        var preview = Render.Run(path, path + "_proxy", 96, modes, TestPaths.Palette, ["a"]);
        Assert.Equal(imported.Indices.Length / 3, (int)preview["tris"]!);
        Assert.Equal(original.ToJsonString(), preview.ToJsonString());
        foreach (var mode in modes)
            Assert.Equal(File.ReadAllBytes($"{path}_{mode}_a.png"), File.ReadAllBytes($"{path}_proxy_{mode}_a.png"));
        Assert.Equal(lamp.Groups.Count, MeshText.Read(path).Groups.Count);
    }
}
