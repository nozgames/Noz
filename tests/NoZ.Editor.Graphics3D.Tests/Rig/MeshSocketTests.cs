//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Sockets on bones (docs/MeshFormat.md, "Sockets on bones"): the text writes back byte for
//  byte; a rigged mesh's sockets become the SkinnedMesh's SCKT chunk (joint, frame relative to
//  the bone's rest frame; no bone: model space, joint -1), read back equal; a socket follows its
//  bone in a baked clip's pose as worked out by hand; unknown bones and names given twice are
//  errors with file(line,col); a variant inherits its parent's sockets; assets without the chunk
//  load as before; finding a socket once and posing it per frame allocates nothing.
//
//  The fixture: a root bone at the origin (model axes) and an arm at y = 1 turned to point along
//  +X (rot 0 0 -90: the bone's Y axis is the model's +X); `grip` sits on the arm 0.25 along it and
//  0.1 to the side (the arm's Z, the model's Z), turned 90 degrees about the arm's Y; `base` is in
//  model space.
//

using System.Numerics;
using System.Text;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshSocketTests
{
    private static readonly MeshPalette Palette = RigTests.Palette;

    internal const string Rigged = """
        version 1
        palette palette
        bones {
            bone root { head 0 0 0; length 0.5 }
            bone arm parent=root { head 0 1 0; rot 0 0 -90; length 0.5 }
        }
        clips {
            clip turn turn.anim
        }
        vertices {
            v -0.1 0 0 { w root 1 }
            v 0.1 0 0 { w root 1 }
            v 0 1 0 { w arm 1 }
            v 0.5 1 0 { w arm 1 }
        }
        faces {
            f 0 1 2 gradient=skin
            f 1 3 2 gradient=skin
        }
        sockets {
            socket grip bone=arm { position 0 0.25 0.1; rotation 0 90 0 }
            socket base { position 0 -0.1 0 }
        }

        """;

    // The root turned 90 degrees about Y and lifted 0.5 m, held.
    private const string Turn = """
        version 1
        anim fps=10 end=2
        bone root {
            r 0 0 90 0
            t 0 0 0.5 0
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static MeshFile Parse(string text, string file = "socket.mesh") => MeshFile.Parse(Lf(text), file);

    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_socket_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Write(string folder, string name, string text)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(Lf(text)));
        return path;
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-5f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");

    private static void Near(Matrix4x4 expected, Matrix4x4 actual, float tolerance = 1e-5f)
    {
        for (var r = 0; r < 4; r++)
            for (var c = 0; c < 4; c++)
                Assert.True(MathF.Abs(expected[r, c] - actual[r, c]) <= tolerance, $"[{r},{c}] expected {expected}, got {actual}");
    }

    internal static SkinnedMesh Asset(ImportedSkinnedMesh imported, string name = "socket")
    {
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            imported.Ragdoll, imported.Sockets, imported.Props);
        stream.Position = 0;
        return SkinnedMesh.Read(stream, name);
    }

    private static ImportedSkinnedMesh ImportFixture(out List<MeshDiagnostic> diagnostics)
    {
        var folder = NewFolder();
        Write(folder, "turn.anim", Turn);
        var mesh = MeshFile.Load(Write(folder, "socket.mesh", Rigged));
        diagnostics = [.. mesh.Diagnostics];
        return RigImporter.Import(mesh, Palette, "socket", 10, diagnostics);
    }

    [Fact]
    public void SocketsOnBonesRoundTrip()
    {
        var mesh = Parse(Rigged);
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(Lf(Rigged), mesh.Write());
        var grip = mesh.Sockets[0];
        Assert.Equal("arm", grip.Bone);
        Assert.Equal(new Vector3(0, 0.25f, 0.1f), grip.Position);
        Assert.Equal(new Vector3(0, 90, 0), grip.Rotation);
        Assert.Null(mesh.Sockets[1].Bone);
    }

    [Fact]
    public void ImportWritesTheSocketChunkAndReadsItBack()
    {
        var imported = ImportFixture(out var diagnostics);
        Assert.DoesNotContain(diagnostics, d => d.Message.Contains("socket"));
        Assert.Equal(2, imported.Sockets.Length);
        var arm = Array.IndexOf(imported.JointNames, "arm");
        Assert.Equal(arm, imported.Sockets[0].Joint);
        Assert.Equal(-1, imported.Sockets[1].Joint);
        // No socket primitives in the skinned mesh's geometry (4 vertices, 2 triangles).
        Assert.Equal(4, imported.Vertices.Length);
        Assert.Equal(6, imported.Indices.Length);

        var asset = Asset(imported);
        Assert.Equal(2, asset.Sockets.Length);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(imported.Sockets[i].Name, asset.Sockets[i].Name);
            Assert.Equal(imported.Sockets[i].Joint, asset.Sockets[i].Joint);
            Assert.Equal(imported.Sockets[i].Local, asset.Sockets[i].Local);
        }
        Assert.Equal(0, asset.FindSocket("grip"));
        Assert.Equal(1, asset.FindSocket("base"));
        Assert.Equal(-1, asset.FindSocket("nope"));

        // At rest: grip 0.25 along the arm (+X) from its head (0, 1, 0) and 0.1 along Z.
        Near(new Vector3(0.25f, 1, 0.1f), asset.SocketRestMatrix(0).Translation);
        Near(new Vector3(0, -0.1f, 0), asset.SocketRestMatrix(1).Translation);
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(asset.RestPose, world);
        Near(asset.SocketRestMatrix(0), asset.SocketMatrix(0, world));
    }

    [Fact]
    public void ASocketFollowsItsBoneInAPose()
    {
        var imported = ImportFixture(out _);
        var asset = Asset(imported);
        var clip = asset.FindClip("turn")!;
        var local = new JointPose[asset.JointCount];
        clip.Sample(0f, false, local);
        var world = new Matrix4x4[asset.JointCount];
        asset.ComputeWorld(local, world);

        // The root turned 90 degrees about Y and lifted 0.5: (0.25, 1, 0.1) -> (0.1, 1.5, -0.25).
        var grip = asset.SocketMatrix(asset.FindSocket("grip"), world);
        Near(new Vector3(0.1f, 1.5f, -0.25f), grip.Translation);
        // Its X axis: -Z after its own 90 degrees about Y, -Z in the arm's frame, -X after the
        // root's turn.
        Near(-Vector3.UnitX, Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, grip)));
        // A socket on no bone stays where it is.
        Near(new Vector3(0, -0.1f, 0), asset.SocketMatrix(asset.FindSocket("base"), world).Translation);

        // The root transform (the .meta's yaw, height, origin) carries every socket.
        var root = Matrix4x4.CreateTranslation(3, 0, 0);
        var moved = Asset(imported.With(root, imported.BoundsMin, imported.BoundsMax));
        moved.ComputeWorld(local, world);
        Near(new Vector3(3.1f, 1.5f, -0.25f), moved.SocketMatrix(0, world).Translation);
        Near(new Vector3(3, -0.1f, 0), moved.SocketMatrix(1, world).Translation);
    }

    [Fact]
    public void UnknownBonesAndNamesGivenTwiceAreErrors()
    {
        var unknown = Lf(Rigged).Replace("socket grip bone=arm", "socket grip bone=hand");
        var mesh = Parse(unknown);
        var rig = RigImporter.BuildRig(mesh, []);
        var error = Assert.Throws<InvalidDataException>(() => RigImporter.BuildSockets(mesh, rig)).Message;
        Assert.StartsWith("socket.mesh(21,5): ", error);
        Assert.Contains("`hand`", error);

        var twice = Lf(Rigged).Replace("socket base", "socket grip");
        mesh = Parse(twice);
        error = Assert.Throws<InvalidDataException>(() => RigImporter.BuildSockets(mesh, RigImporter.BuildRig(mesh, []))).Message;
        Assert.StartsWith("socket.mesh(22,5): ", error);
        Assert.Contains("named twice", error);
        // The import fails with it.
        Assert.Throws<InvalidDataException>(() => RigImporter.Import(mesh, Palette, "socket", 10, []));

        // A static mesh has no bones: a warning, the socket in model space.
        var staticMesh = Parse("""
            version 1
            vertices {
                v 0 0 0
                v 1 0 0
                v 0 1 0
            }
            faces {
                f 0 1 2
            }
            sockets {
                socket tip bone=arm { position 0 1 0 }
                socket tip { position 1 0 0 }
            }

            """, "static.mesh");
        Assert.Contains(staticMesh.Diagnostics, d => d.Line == 11 && d.Message.Contains("no bones"));
        Assert.Contains(staticMesh.Diagnostics, d => d.Line == 12 && d.Message.Contains("named twice"));
        var imported = MeshImporter.Import(staticMesh, null, "static", []);
        Assert.Equal(2, imported.Primitives.Count(p => p.Name == "tip"));
    }

    [Fact]
    public void AVariantInheritsItsParentsSockets()
    {
        var folder = NewFolder();
        Write(folder, "turn.anim", Turn);
        Write(folder, "socket.mesh", Rigged);
        var variant = MeshFile.LoadResolved(Write(folder, "variant.mesh", """
            version 1
            parent "socket.mesh"
            palette palette
            vertices {
                v 0 1 0 { w arm 1 }
                v 0.5 1 0 { w arm 1 }
                v 0.5 1.1 0 { w arm 1 }
            }
            faces {
                f 0 1 2 gradient=skin
            }

            """));
        Assert.Equal(["grip", "base"], variant.Sockets.Select(s => s.Name));
        var imported = RigImporter.Import(variant, Palette, "variant", 10, []);
        var parent = ImportFixture(out _);
        Assert.Equal(parent.Sockets.Select(s => (s.Name, s.Joint, s.Local)), imported.Sockets.Select(s => (s.Name, s.Joint, s.Local)));
        // A variant writes no sockets (they are the parent's).
        Assert.DoesNotContain("sockets", variant.Write());

        // An error in an inherited socket names the parent's file.
        Write(folder, "socket.mesh", Lf(Rigged).Replace("bone=arm", "bone=hand"));
        var broken = MeshFile.LoadResolved(Path.Combine(folder, "variant.mesh"));
        var error = Assert.Throws<InvalidDataException>(() => RigImporter.Import(broken, Palette, "variant", 10, [])).Message;
        Assert.Contains($"socket.mesh(21,5)", error);
    }

    [Fact]
    public void AssetsWithoutTheChunkLoadAsBefore()
    {
        var imported = ImportFixture(out _);
        using var stream = new MemoryStream();
        // An older writer: no sockets argument, no chunk.
        SkinnedMesh.Write(stream, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture);
        stream.Position = 0;
        var old = SkinnedMesh.Read(stream, "old");
        Assert.Empty(old.Sockets);
        Assert.Equal(-1, old.FindSocket("grip"));

        // A chunk a newer writer adds after it is ignored; the sockets before it are kept.
        using var newer = new MemoryStream();
        SkinnedMesh.Write(newer, imported.Vertices, imported.Indices, imported.JointNames, imported.Parents, imported.InverseBindMatrices,
            imported.RestPose, imported.RootTransform, imported.Clips, imported.BoundsMin, imported.BoundsMax, imported.SharedTexture,
            null, imported.Sockets);
        newer.Write(BitConverter.GetBytes(0x5A5A5A5Au));
        newer.Write(new byte[12]);
        newer.Position = 0;
        Assert.Equal(2, SkinnedMesh.Read(newer, "newer").Sockets.Length);
    }

    [Fact]
    public void FindingOnceAndPosingAllocatesNothing()
    {
        var asset = Asset(ImportFixture(out _));
        var grip = asset.FindSocket("grip");
        var baseSocket = asset.FindSocket("base");
        var clip = asset.FindClip("turn")!;
        var local = new JointPose[asset.JointCount];
        var world = new Matrix4x4[asset.JointCount];
        var sum = Vector3.Zero;
        void Frame(float t)
        {
            clip.Sample(t, false, local);
            asset.ComputeWorld(local, world);
            sum += asset.SocketMatrix(grip, world).Translation + asset.SocketMatrix(baseSocket, world).Translation;
            sum += SkinnedMesh.SocketMatrix(asset.Sockets[grip], world, asset.RootTransform).Translation;
        }
        Frame(0f);      // JIT
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var n = 0; n < 100; n++) Frame(n * 0.002f);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(float.IsFinite(sum.X));
    }
}
