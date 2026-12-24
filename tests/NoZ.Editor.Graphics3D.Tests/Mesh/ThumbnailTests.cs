//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

// Asset grid thumbnails (MeshThumbnail): the geometry they render, read off the editor thread.
public class ThumbnailTests
{
    [Fact]
    public void MeshRead_ParsesWithoutUploading()
    {
        var vertices = new[] { Vertex(0, 0, 0), Vertex(1, 0, 0), Vertex(0, 2, 0) };
        var stream = new MemoryStream();
        Mesh.Write(stream, vertices, [0u, 1u, 2u], [], Vector3.Zero, new Vector3(1, 2, 0), MeshChannels.Position, "crate");
        stream.Position = 0;

        var mesh = Mesh.Read(stream, "crate");

        Assert.Equal(3, mesh.Vertices.Length);
        Assert.Equal([0u, 1u, 2u], mesh.Indices);
        Assert.Equal("crate", mesh.Texture);
        Assert.Equal(new Vector3(1, 2, 0), mesh.BoundsMax);
        Assert.Equal(nuint.Zero, mesh.RenderMesh.Handle);     // no GPU: safe on a worker
        Assert.Throws<InvalidDataException>(() => SkinnedMesh.Read(new MemoryStream(stream.ToArray()), "crate"));
    }

    // Two joints: root at the origin, tip one meter up with its bind at y = 1. The rest pose bends
    // the tip joint 90 degrees about Z, so the skinned tip vertex leaves the bind position.
    [Fact]
    public void SkinnedThumbnail_IsTheRestPoseSkinnedOnTheCpu()
    {
        var rest = new[]
        {
            JointPose.Identity,
            new JointPose(new Vector3(0, 1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), Vector3.One),
        };
        var mesh = ReadSkinned(rest, clips: []);

        var geometry = MeshThumbnail.FromSkinned(mesh);

        Assert.Equal(ThumbnailView.Character, geometry.View);
        Assert.Equal("skin", geometry.Texture);
        AssertNear(new Vector3(0, 0, 0), geometry.Vertices[0].Position);       // on the root
        AssertNear(new Vector3(-1, 1, 0), geometry.Vertices[2].Position);      // (0, 2) bent about (0, 1)
        AssertNear(new Vector3(-1, 0, 0), geometry.Vertices[2].Normal);        // +Y bent to -X
        AssertNear(new Vector3(-1, 0, 0), geometry.BoundsMin);
        AssertNear(new Vector3(0, 2, 0), geometry.BoundsMax);
    }

    [Fact]
    public void SkinnedThumbnail_CollapsedRestPoseUsesTheFirstClipFrame()
    {
        var collapsed = new JointPose(Vector3.Zero, Quaternion.Identity, Vector3.Zero);
        var frame = new[] { JointPose.Identity, new JointPose(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One) };
        var clip = new AnimationClip3D("idle", 30, 1, 2, 0, frame);
        var mesh = ReadSkinned([collapsed, collapsed], [clip]);

        var geometry = MeshThumbnail.FromSkinned(mesh);

        AssertNear(new Vector3(0, 2, 0), geometry.Vertices[2].Position);       // the bind pose again
        Assert.True(geometry.BoundsMax.Y - geometry.BoundsMin.Y > 1.9f);
    }

    // A level's room (many vertices) on a wide ground quad (four): the view frames the room, the
    // far plane still takes in the whole ground.
    [Fact]
    public void LevelThumbnail_FramesTheGeometryNotTheGround()
    {
        var vertices = new List<MeshVertex3D> { Vertex(-200, 0, -200), Vertex(200, 0, -200), Vertex(200, 0, 200), Vertex(-200, 0, 200) };
        var indices = new List<uint> { 0, 1, 2, 0, 2, 3 };
        var random = new Random(3);
        for (var i = 0; i < 600; i++)
        {
            var start = (uint)vertices.Count;
            vertices.Add(Vertex(random.NextSingle() * 10 - 5, random.NextSingle() * 3, random.NextSingle() * 10 - 5));
            vertices.Add(Vertex(random.NextSingle() * 10 - 5, random.NextSingle() * 3, random.NextSingle() * 10 - 5));
            vertices.Add(Vertex(random.NextSingle() * 10 - 5, random.NextSingle() * 3, random.NextSingle() * 10 - 5));
            indices.AddRange([start, start + 1, start + 2]);
        }

        var geometry = MeshThumbnail.FromMesh(vertices.ToArray(), indices.ToArray(), ThumbnailView.Level);

        AssertNear(new Vector3(-200, 0, -200), geometry.BoundsMin);
        AssertNear(new Vector3(200, 3, 200), geometry.BoundsMax, 0.1f);
        Assert.NotNull(geometry.FrameMin);
        Assert.InRange(geometry.FrameMin!.Value.X, -5.5f, -4f);
        Assert.InRange(geometry.FrameMax!.Value.Z, 4f, 5.5f);

        var prop = MeshThumbnail.FromMesh(vertices.ToArray(), indices.ToArray());
        Assert.Null(prop.FrameMin);                                             // an object frames all of itself
    }

    private const string RiggedMesh = """
        version 1
        palette palette
        bones {
            bone root { head 0 0 0; length 1 }
        }
        vertices {
            v 0 0 0 { w root 1 }
            v 1 0 0 { w root 1 }
            v 1 1 0 { w root 1 }
            v 0 1 0 { w root 1 }
        }
        faces {
            f 0 1 2 3 gradient=skin
        }

        """;

    private const string StaticMesh = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 1 0 0
            v 1 1 0
        }
        faces {
            f 0 1 2 gradient=skin
        }

        """;

    // A .mesh draws on its palette, as the mesh editor's Material Preview, whatever its .meta's
    // `texture` says (false: the export writes none) and whether or not it is exported: the
    // rigged ones' thumbnails (the static import of the rest pose) drew white, from behind, before.
    [Theory]
    [InlineData(true, "texture = false")]
    [InlineData(true, "")]
    [InlineData(false, "texture = false")]
    public async Task MeshFileThumbnail_DrawsOnItsPalette(bool rigged, string meshOptions)
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_thumbnail_tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var previous = MeshDocument.Palettes;
        MeshDocument.Palettes = _ => new MeshPalette("palette", 1024, [(0, "skin")]);
        try
        {
            var path = Path.Combine(folder, "gun.mesh");
            File.WriteAllText(path, rigged ? RiggedMesh : StaticMesh);
            File.WriteAllText(path + ".meta", $"[mesh]\n{meshOptions}\n\n[editor]\nexport = true\n");
            MeshDocument document = rigged
                ? new SkinnedMeshDocument { Path = path, Name = "gun" }
                : new MeshDocument { Path = path, Name = "gun" };
            document.Load();

            Assert.Equal("palette", document.PreviewTexture);
            var geometry = await document.Thumbnail.PrepareGeometryAsync();

            Assert.NotNull(geometry);
            Assert.Equal("palette", geometry!.Texture);
            Assert.True(geometry.Indices.Length > 0);
            Assert.Equal(rigged ? ThumbnailView.Character : ThumbnailView.Object, geometry.View);     // a character from the front
        }
        finally
        {
            MeshDocument.Palettes = previous;
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    // A texture asked for before it is exported is remembered until it is on disk (Poll) or its
    // export says so (Arrived): either is a material change, so white thumbnails render again.
    [Fact]
    public void MissingTextures_ArriveByPollOrExport()
    {
        var missing = new MissingTextures();
        missing.Note("palette");
        missing.Note("palette");
        missing.Note("skin");
        missing.Note("");
        Assert.Equal(2, missing.Count);

        Assert.False(missing.Poll(_ => false));
        Assert.Equal(2, missing.Count);

        Assert.True(missing.Poll(name => name == "palette"));
        Assert.False(missing.Contains("palette"));
        Assert.False(missing.Poll(name => name == "palette"));     // once

        Assert.True(missing.Arrived("skin"));
        Assert.False(missing.Arrived("skin"));
        Assert.Equal(0, missing.Count);
    }

    private static SkinnedMesh ReadSkinned(JointPose[] rest, AnimationClip3D[] clips)
    {
        // Bind: root at the origin, tip at y = 1 (inverse binds undo those).
        var inverseBind = new[] { Matrix4x4.Identity, Matrix4x4.CreateTranslation(0, -1, 0) };
        var vertices = new[]
        {
            Skinned(new Vector3(0, 0, 0), 0),
            Skinned(new Vector3(1, 1, 0), 1),
            Skinned(new Vector3(0, 2, 0), 1),
        };
        var stream = new MemoryStream();
        SkinnedMesh.Write(stream, vertices, [0u, 1u, 2u], ["root", "tip"], [-1, 0], inverseBind, rest, Matrix4x4.Identity,
            clips, Vector3.Zero, new Vector3(1, 2, 0), "skin");
        stream.Position = 0;
        return SkinnedMesh.Read(stream, "two_joints");
    }

    private static SkinnedVertex3D Skinned(Vector3 position, int joint) =>
        new(position, Vector3.UnitY, Vector2.Zero, Vector4.One, joint, 0, 0, 0, new Vector4(1, 0, 0, 0));

    private static MeshVertex3D Vertex(float x, float y, float z) =>
        new(new Vector3(x, y, z), Vector3.UnitY, Vector4.Zero, Vector2.Zero, Vector4.One);

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = 1e-4f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"expected {expected}, got {actual}");
}
