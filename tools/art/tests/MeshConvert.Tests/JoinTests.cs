//
//  `join` (Join.cs): two small static meshes as one: counts, face indices and sharp edges moved by the
//  first's vertices, the parts (the input's name for a group without one, a shared part prefixed), a
//  socket, a camera and a light placed and turned with their input, an added --socket, the result in
//  the editor's form (MeshFile.Write reads it back unchanged); the refusals (rigged,
//  a variant, two palettes, a file under assets without --replace 1).
//

using System.Numerics;
using NoZ;
using NoZ.Editor.Graphics3D;
using Xunit;

namespace MeshConvert.Tests;

public class JoinTests
{
    private const string Body = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 0
            v 0 1 0
        }
        faces smooth=#true {
            f 0 1 2 3 gradient=wood_brown
        }
        edges {
            sharp 0 1
        }
        """;

    private const string Head = """
        version 1
        palette palette
        cameras {
            camera view fov=50 { position 0 0.5 1 }
        }
        vertices {
            v 0 0 0
            v 0.5 0 0
            v 0 0.5 0
        }
        faces part=lid {
            f 0 1 2 gradient=bone_white tone=0.3
        }
        faces part=shared {
            f 2 1 0 gradient=bone_white
        }
        edges {
            sharp 1 2
        }
        sockets {
            socket tip { position 0.5 0 0; rotation 0 0 90 }
        }
        lights {
            light glow { position 0 0.5 0; color 1 0.5 0.2; radius 3; intensity 0.5 }
        }
        """;

    private static string Write(string dir, string name, string text)
    {
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, text.Replace("\r\n", "\n"));
        return path;
    }

    [Fact]
    public void TwoMeshesBecomeOne()
    {
        var output = TestPaths.Scratch("joined.mesh");
        var dir = Path.GetDirectoryName(output)!;
        var body = Write(dir, "body.mesh", Body.Replace("faces smooth=#true", "faces part=shared smooth=#true"));
        var head = Write(dir, "head.mesh", Head);
        Assert.Equal(0, Program.Run(["join", output, body, head + "@0,2,0,90", "--socket", "effect 0 1.5 0"]));

        var doc = KdlDocument.Load(output);
        var vs = doc.Node("vertices")!.Children!;
        Assert.Equal(7, vs.Count);
        // the head turned 90 deg about +y (+z toward +x), then lifted 2 m: its (0.5, 0, 0) goes to (0, 2, -0.5)
        Assert.Equal(new Vector3(0, 2, -0.5f), new Vector3(vs[5].GetFloat(0), vs[5].GetFloat(1), vs[5].GetFloat(2)));
        var groups = doc.NodesNamed("faces").ToList();
        Assert.Equal(["shared", "lid", "head_shared"], groups.Select(g => g.PropString("part", "")).ToArray());
        Assert.True(groups[0].PropBool("smooth", false));
        Assert.Equal([0, 1, 2, 3], Enumerable.Range(0, 4).Select(groups[0].Children![0].GetInt).ToArray());
        var lid = groups[1].Children![0];
        Assert.Equal([4, 5, 6], Enumerable.Range(0, 3).Select(lid.GetInt).ToArray());
        Assert.Equal("bone_white", lid.PropString("gradient", ""));
        Assert.Equal(0.3f, lid.PropFloat("tone", 0));
        Assert.Equal([6, 5, 4], Enumerable.Range(0, 3).Select(groups[2].Children![0].GetInt).ToArray());
        var sharps = doc.Node("edges")!.Children!.Select(e => (e.GetInt(0), e.GetInt(1))).ToList();
        Assert.Equal([(0, 1), (5, 6)], sharps);
        var sockets = doc.Node("sockets")!.Children!;
        var tip = sockets.Single(s => s.GetString(0) == "tip");
        var p = tip.Child("position")!;
        Assert.Equal(new Vector3(0, 2, -0.5f), new Vector3(p.GetFloat(0), p.GetFloat(1), p.GetFloat(2)));
        var r = tip.Child("rotation")!;
        // a socket pointing +x (z 90) after a 90 deg yaw points -z: its euler still has the yaw
        var turned = Join.Turned(new Vector3(0, 0, 90), 90);
        Assert.Equal(turned.X, r.GetFloat(0), 2);
        Assert.Equal(turned.Y, r.GetFloat(1), 2);
        Assert.Equal(turned.Z, r.GetFloat(2), 2);
        var effect = sockets.Single(s => s.GetString(0) == "effect").Child("position")!;
        Assert.Equal(1.5f, effect.GetFloat(1));
        var glow = doc.Node("lights")!.Children!.Single().Child("position")!;
        Assert.Equal(2.5f, glow.GetFloat(1));
        Assert.Equal(1f, doc.Node("lights")!.Children!.Single().Child("color")!.GetFloat(0));
        var view = doc.Node("cameras")!.Children!.Single().Child("position")!;
        Assert.Equal(2.5f, view.GetFloat(1));
        // the editor's own reader takes it: a parse of what was written writes back the same
        // (MeshFile.Write's form: the cameras before the vertices, the sockets and lights after the edges)
        Assert.Equal(File.ReadAllText(output), MeshFile.Parse(File.ReadAllText(output), output).Write());
    }

    [Fact]
    public void TheTurnOfARotationIsTheYawAfterIt()
    {
        Assert.Equal(new Vector3(0, 90, 0), Round(Join.Turned(Vector3.Zero, 90)));
        Assert.Equal(new Vector3(10, 20, 30), Round(Join.Turned(new Vector3(10, 20, 30), 0)));
        // a yaw of 360 changes nothing
        Assert.Equal(new Vector3(10, 20, 30), Round(Join.Turned(new Vector3(10, 20, 30), 360)));
    }

    private static Vector3 Round(Vector3 v) => new(MathF.Round(v.X, 2), MathF.Round(v.Y, 2), MathF.Round(v.Z, 2));

    [Fact]
    public void RiggedVariantsOtherPalettesAndAssetsAreRefused()
    {
        var output = TestPaths.Scratch("joined.mesh");
        var dir = Path.GetDirectoryName(output)!;
        var body = Write(dir, "body.mesh", Body);
        var rigged = Write(dir, "rigged.mesh", Body.Replace("palette palette", "palette palette\nbones {\n    bone Root { head 0 0 0 }\n}"));
        var variant = Write(dir, "variant.mesh", "version 1\nparent \"body.mesh\"\n");
        var other = Write(dir, "other.mesh", Head.Replace("palette palette", "palette other"));
        Assert.Equal(2, Program.Run(["join", output, body, rigged + "@0,1,0"]));
        Assert.Equal(2, Program.Run(["join", output, body, variant]));
        Assert.Equal(2, Program.Run(["join", output, body, other]));
        Assert.False(File.Exists(output));

        // a file under a project's assets is written once, then only with --replace 1
        var root = Path.Combine(dir, "project");
        Directory.CreateDirectory(Path.Combine(root, "assets", "prop"));
        File.WriteAllText(Path.Combine(root, "editor.cfg"), "");
        var asset = Path.Combine(root, "assets", "prop", "staff.mesh");
        var head = Write(dir, "head.mesh", Head);
        Assert.Equal(0, Program.Run(["join", asset, body, head + "@0,1,0"]));
        var first = File.ReadAllText(asset);
        Assert.Equal(Master.Exit, Program.Run(["join", asset, body, head + "@0,2,0"]));
        Assert.Equal(first, File.ReadAllText(asset));
        Assert.Equal(0, Program.Run(["join", asset, body, head + "@0,2,0", "--replace", "1"]));
        Assert.NotEqual(first, File.ReadAllText(asset));
    }
}
