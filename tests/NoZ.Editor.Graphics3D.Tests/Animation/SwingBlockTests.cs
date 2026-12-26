//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The `swing` block of a .mesh (docs/MeshFormat.md, "Swing"): read and written, its version, its errors with their lines, a
//  variant's own rows, the asset's chunk and the rig a game makes of it.
//

using System.Numerics;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class SwingBlockTests
{
    private const string Block = """
        swing {
            body thigh_l Leg radius=0.1 { to 0 -0.5 0 }
            body arm Leg radius=0.05 pushes=#true { from 0.1 0 0 }
            bone Swing_Tail_2 rate=3 damp=0.7 most=20 { hinge 1 0 0 }
            bone Swing_Tail* rate=1.6 damp=0.4 weight=0.7 follows=0.28 most=70 thick=0.03 past="thigh_l arm" firm=#true { drawn 10 0 20 }
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static string Body(string swing, string version = "4") => Lf($$"""
        version {{version}}
        palette palette
        bones {
            bone Hips { head 0 1 0; length 0.1 }
            bone Leg parent=Hips { head 0.1 0.9 0; length 0.1 }
            bone Swing_Tail_1 parent=Hips { head 0 1 -0.2; length 0.1 }
            bone Swing_Tail_2 parent=Swing_Tail_1 { head 0 0.8 -0.2; length 0.1 }
        }

        """) + Lf(swing) + Lf("""
        vertices {
            v 0 1 0 { w Hips 1 }
            v 0.1 0.5 0 { w Leg 1 }
            v 0 0.9 -0.2 { w Swing_Tail_1 1 }
            v 0 0.6 -0.2 { w Swing_Tail_2 1 }
        }
        faces {
            f 0 1 2 gradient=a
            f 1 3 2 gradient=a
        }

        """);

    private static ImportedSkinnedMesh Import(string text) => RigImporter.Import(MeshFile.Parse(text, "tail.mesh"), null, "tail", 30f, []);

    private static MemoryStream Asset(ImportedSkinnedMesh m, SwingData? swing)
    {
        var stream = new MemoryStream();
        SkinnedMesh.Write(stream, m.Vertices, m.Indices, m.JointNames, m.Parents, m.InverseBindMatrices, m.RestPose, m.RootTransform, m.Clips,
            m.BoundsMin, m.BoundsMax, null, swing: swing);
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void ItReadsAndWritesBackAndOnlyAFileThatHasItIsVersionFour()
    {
        var text = Lf(MeshFile.Parse(Body(Block), "tail.mesh").Write());
        Assert.StartsWith("version 4\n", text);
        Assert.Contains(Lf(Block), text);
        Assert.Equal(text, Lf(MeshFile.Parse(text, "tail.mesh").Write()));
        Assert.StartsWith("version 1\n", MeshFile.Parse(Body(""), "tail.mesh").Write());
        // Defaults written out are the same mesh.
        Assert.True(MeshFileFormat.SameContent(text, text.Replace("bone Swing_Tail_2 rate=3", "bone Swing_Tail_2 weight=0 follows=1 firm=#false rate=3"), "tail.mesh", out var why), why);
    }

    [Theory]
    [InlineData("body thigh_l Leg radius=0.1", "body thigh_l Lag radius=0.1", "no bone `Lag`", 10)]
    [InlineData("past=\"thigh_l arm\"", "past=\"thigh_l amr\"", "names `amr`", 13)]
    [InlineData("bone Swing_Tail_2 rate", "bone Swing_Tial_2 rate", "the mesh has no such bone", 12)]
    [InlineData("bone Swing_Tail*", "bone Swing_Tial*", "no bone whose name begins so", 13)]
    [InlineData("follows=0.28", "folows=0.28", "no `folows=`", 13)]
    [InlineData("bone Swing_Tail_2 rate", "bone Hips rate", "can't swing", 12)]
    public void WhatNamesNothingIsAnErrorAtItsLine(string from, string to, string says, int line)
    {
        var text = Body(Block);
        Assert.Contains(from, text);
        var error = Assert.ThrowsAny<Exception>(() => Import(text.Replace(from, to))).Message;
        Assert.Contains(says, error);
        Assert.Contains($"({line},", error);
    }

    // A jaw that goes ahead of the body; no further than that itself moves.
    [Fact]
    public void FollowsGoesBelowNothingDownToMinusOne()
    {
        var text = Body(Block.Replace("follows=0.28", "follows=-0.8"));
        Assert.Contains("follows=-0.8", MeshFile.Parse(text, "tail.mesh").Write());
        Assert.Contains(Import(text).Swing!.Bones, b => b.Follows == -0.8f);
        var error = Assert.ThrowsAny<Exception>(() => Import(text.Replace("follows=-0.8", "follows=-1.1"))).Message;
        Assert.Contains("follows= goes down to -1", error);
        Assert.Contains("(13,", error);
    }

    [Fact]
    public void ARowBelowOneThatHasAllItFitsIsAnError() =>
        Assert.Contains("a row above it already", Assert.Throws<InvalidDataException>(() => Import(Body("swing {\n    bone Swing_* rate=1 damp=1 most=10\n    bone Swing_Tail_2 rate=2 damp=1 most=10\n}\n"))).Message);

    [Fact]
    public void AVariantsRowsComeFirstAndItsBodyIsTheParentsWithOtherNumbers()
    {
        var parent = MeshFile.Parse(Body(Block), Path.GetFullPath("tail.mesh"));
        var own = MeshFile.Parse(Lf("""
            version 4
            parent "tail.mesh"
            swing {
                body thigh_l Leg radius=0.2
                bone Swing_Tail_1 rate=5 damp=1 most=5 past=thigh_l
            }
            vertices {
                v 0 1 0 { w Hips 1 }
                v 0 0.9 -0.2 { w Swing_Tail_1 1 }
                v 0 0.6 -0.2 { w Swing_Tail_2 1 }
            }
            faces {
                f 0 1 2 gradient=a
            }

            """), Path.GetFullPath("other.mesh"));
        var written = own.Write();
        var whole = MeshFile.ResolveWith(own, parent);
        Assert.Equal(written, whole.Write());
        Assert.Equal(written, whole.Own().Write());
        Assert.Equal(["Swing_Tail_1", "Swing_Tail_2", "Swing_Tail*"], whole.Swing!.Bones.Select(b => b.Bone));
        var swing = RigImporter.BuildSwing(whole, RigImporter.BuildRig(whole, []))!;
        Assert.Equal([5f, 3f], swing.Bones.Select(b => b.Rate));
        Assert.Equal((2, 0.2f), (swing.Bodies.Length, swing.Bodies[0].Radius));
    }

    [Fact]
    public void TheAssetCarriesItLastAndAReaderThatDoesntKnowItReadsTheRest()
    {
        var imported = Import(Body(Block));
        using var with = Asset(imported, imported.Swing);
        using var without = Asset(imported, null);
        var (longer, plain) = (with.ToArray(), without.ToArray());
        Assert.True(longer.AsSpan(0, plain.Length).SequenceEqual(plain));       // so an older one stops where it always did

        var mesh = SkinnedMesh.Read(with, "tail");
        Assert.Equal(["thigh_l", "arm"], mesh.Swing!.BodyNames);
        Assert.Equal([3f, 1.6f], mesh.Swing.Bones.OrderByDescending(b => b.Joint).Select(b => b.Rate));
        var rig = SwingRig.Authored(mesh)!;
        Assert.Equal((2, 2), (rig.BoneCount, rig.BodyCount));
        Assert.Equal(3u, rig.Bones[0].Past);
        Assert.Equal(70f * MathF.PI / 180f, rig.Bones[0].Most, 1e-5f);
        Assert.Null(SwingRig.Authored(SkinnedMesh.Read(without, "plain")));

        // Of a number nobody knows yet: passed over, whatever comes after it is read.
        BitConverter.GetBytes(2).CopyTo(longer, plain.Length + 8);
        Assert.Null(SkinnedMesh.Read(new MemoryStream(longer), "newer").Swing);
    }
}
