//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Part roles in a .mesh (docs/MeshFormat.md, "Parts: collision, shots, emission"): a faces
//  group's role, kind, noshot, noshadow and emission, the mesh's lights, how they read and write
//  back, what the Mesh asset keeps (drawn parts only, emission per vertex) and how a level takes
//  the mesh as a piece (ScenePieceLibrary.FromMesh: the extras its parts' roles
//  give, palette texel colours, lamps).
//

using System.Numerics;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class MeshPartsTests
{
    private static MeshPalette Palette()
    {
        var path = Path.Combine(Path.GetTempPath(), $"noz_parts_{Guid.NewGuid():N}.palette");
        File.WriteAllText(path, """
            version 2
            size 1024
            gradient_size 256 8
            filter linear
            gradient 36 stone_grey
                stop 0 #000000
                stop 1 #ffffff
            gradient 97 glow_fire
                stop 0 #ff8529
            """);
        try { return MeshPalette.Load(path, "palette"); }
        finally { File.Delete(path); }
    }

    // A wall (render), its collision box face, a decor plane (noshot), a flame (emission) and a lamp.
    private const string Piece = """
        version 1
        palette palette
        vertices {
            v 0 0 0
            v 2 0 0
            v 2 2 0
            v 0 2 0
            v 0 0 0.1
            v 2 0 0.1
            v 2 2 0.1
            v 0 2 0.1
            v 0 2.5 0
            v 1 2.5 0
            v 1 3 0
        }
        faces part=wall_stone {
            f 0 1 2 3 gradient=stone_grey
        }
        faces part=wall_decor noshot=#true noshadow=#true {
            f 4 5 6 7 gradient=stone_grey tone=0.25
        }
        faces part=wall_col role=collision kind=monsterclip {
            f 3 2 1 0
        }
        faces part=wall_fire emission=1.6 {
            f 8 9 10 gradient=glow_fire
        }
        lights {
            light lamp { position 0.5 2.6 0.2; color 1 0.66 0.36; radius 10; intensity 0.9; flicker 0.25 }
        }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static MeshFile Parse(string text) => MeshFile.Parse(Lf(text), "piece.mesh");

    [Fact]
    public void RolesAndLightsRead()
    {
        var mesh = Parse(Piece);
        Assert.Empty(mesh.Diagnostics);
        Assert.Equal(MeshRole.Render, mesh.Groups[0].Role);
        Assert.True(mesh.Groups[1].NoShot);
        Assert.True(mesh.Groups[1].NoShadow);
        Assert.Equal(MeshRole.Collision, mesh.Groups[2].Role);
        Assert.Equal(LevelCollisionKind.MonsterClip, mesh.Groups[2].Kind);
        Assert.Equal(1.6f, mesh.Groups[3].Emission);
        var lamp = Assert.Single(mesh.Lights);
        Assert.Equal("lamp", lamp.Name);
        Assert.Equal(new Vector3(0.5f, 2.6f, 0.2f), lamp.Position);
        Assert.Equal(10f, lamp.Radius);
        Assert.Equal(0.9f, lamp.Intensity);
        Assert.Equal(0.25f, lamp.Flicker);
    }

    [Fact]
    public void WritesBackByteForByte()
    {
        var text = Lf(Piece);
        Assert.Equal(text, MeshFile.Parse(text, "piece.mesh").Write());
    }

    [Fact]
    public void BadRoleOrKindIsAnError()
    {
        Assert.Throws<KdlException>(() => Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 0 1 0 }\nfaces role=wall { f 0 1 2 }\n"));
        Assert.Throws<KdlException>(() => Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 0 1 0 }\nfaces role=collision kind=glass { f 0 1 2 }\n"));
    }

    [Fact]
    public void FlagsOnAPartNeverDrawnWarn()
    {
        var mesh = Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 0 1 0 }\nfaces role=collision emission=2 { f 0 1 2 }\n");
        Assert.Contains(mesh.Diagnostics, d => d.Message.Contains("never drawn"));
        var kind = Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 0 1 0 }\nfaces kind=clip { f 0 1 2 }\n");
        Assert.Contains(kind.Diagnostics, d => d.Message.Contains("only a collision or both part collides"));
    }

    [Fact]
    public void MeshAssetKeepsDrawnPartsWithEmission()
    {
        var mesh = Parse(Piece);
        var diagnostics = new List<MeshDiagnostic>();
        var imported = MeshImporter.Import(mesh, Palette(), "piece", diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(["wall_stone", "wall_decor", "wall_fire"], imported.Primitives.Select(p => p.Name));
        Assert.Equal(2 + 2 + 1, imported.Indices.Length / 3);
        var fire = imported.Primitives[2];
        for (var i = 0; i < fire.VertexCount; i++)
            Assert.Equal(1.6f, imported.Vertices[fire.VertexOffset + i].EmissionStrength);
        Assert.All(imported.Vertices[..imported.Primitives[1].VertexCount], v => Assert.Equal(0f, v.EmissionStrength));
    }

    [Fact]
    public void HangingClothPinsItsOwnTopAndKeepsItsPaletteColour()
    {
        var palette = Palette();
        var original = ScenePieceLibrary.FromMesh("wall.mesh", Parse(Piece), palette, []).Piece;
        var mesh = Parse(Piece.Replace("wall_decor", "wind_cloth"));
        var piece = ScenePieceLibrary.FromMesh("wall.mesh", mesh, palette, []).Piece;
        var cloth = piece.Nodes[1].Vertices!;
        Assert.Equal(original.Nodes[1].Vertices!.Select(v => v.Color0), cloth.Select(v => v.Color0));
        Assert.All(cloth, v => Assert.Equal(new Vector2(2f - v.Position.Y, -65536f), v.TexCoord0));
        Assert.Equal(original.Nodes[0].Vertices!.Select(v => v.TexCoord0), piece.Nodes[0].Vertices!.Select(v => v.TexCoord0));
        // Marked `noshadow` (the piece's decor is), it moves and casts nothing.
        Assert.True(LevelBuilder.CastsNoShadow(piece.Nodes[1].Name, piece.Nodes[1].Extras));
        Assert.DoesNotContain(LevelBuilder.LiveShadowExtra, piece.Nodes[1].Extras.Keys);
    }

    [Fact]
    public void HangingClothCastsLive()
    {
        var mesh = Parse(Piece.Replace("wall_decor", "wind_cloth"));
        mesh.Groups[1].NoShadow = false;
        var piece = ScenePieceLibrary.FromMesh("wall.mesh", mesh, Palette(), []).Piece;
        var cloth = piece.Nodes[1];
        Assert.All(cloth.Vertices!, v => Assert.Equal(-65536f, v.TexCoord0.Y));
        Assert.False(LevelBuilder.CastsNoShadow(cloth.Name, cloth.Extras));
        Assert.True(LevelBuilder.StopsNoShots(cloth.Name, cloth.Extras));
        var drop = cloth.Vertices!.Max(v => v.TexCoord0.X);
        Assert.True(drop > 0f);
        Assert.Equal(0.04f * drop, float.Parse(cloth.Extras[LevelBuilder.LiveShadowExtra], System.Globalization.CultureInfo.InvariantCulture), 5);
        Assert.DoesNotContain(LevelBuilder.LiveShadowExtra, piece.Nodes[0].Extras.Keys);
    }

    [Fact]
    public void LevelPieceCarriesRoles()
    {
        var mesh = Parse(Piece);
        var palette = Palette();
        var diagnostics = new List<MeshDiagnostic>();
        var library = ScenePieceLibrary.FromMesh("E:/kit/fort_wall.mesh", mesh, palette, diagnostics);
        var piece = library.Piece;
        Assert.Equal("fort_wall", piece.Name);
        Assert.Equal(["wall_stone", "wall_decor", "wall_fire", "wall_col"], piece.Nodes.Select(n => n.Name));

        var stone = piece.Nodes[0];
        Assert.False(stone.Extras.ContainsKey("noshot"));
        Assert.Equal(4, stone.SharedTextureVertices);
        // The palette's texel at the centre of a black-to-white ramp (tone 0.5): its nearest texel.
        var expected = palette.SampleTexel(palette.SlotUv(36, 0.5f));
        Assert.InRange(expected.R, 100, 140);           // Lab: the middle is darker than 128
        Assert.All(stone.Vertices!, v => Assert.Equal(expected.R / 255f, v.Color0.X, 5));

        var decor = piece.Nodes[1];
        Assert.True(LevelBuilder.StopsNoShots(decor.Name, decor.Extras));
        Assert.True(LevelBuilder.CastsNoShadow(decor.Name, decor.Extras));

        var fire = piece.Nodes[2];
        Assert.All(fire.Vertices!, v =>
        {
            Assert.Equal(1.6f, v.EmissionStrength);
            Assert.Equal(new Vector4(0xff / 255f, 0x85 / 255f, 0x29 / 255f, 1f), v.Color0);
        });

        var collision = piece.Nodes[3];
        Assert.Equal("monsterclip", collision.Extras["noz_collision"]);
        Assert.Equal(6, collision.Indices!.Length);

        var lamp = Assert.Single(piece.Lights);
        Assert.Equal(LevelLightType.Point, lamp.Type);
        Assert.Equal(10f, lamp.Radius);
        Assert.Equal(0.25f, lamp.Flicker);
        Assert.Equal(new Vector3(1f, 0.66f, 0.36f), lamp.Color);
    }

    [Fact]
    public void BothPartIsDrawnAndCollides()
    {
        var mesh = Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 1 1 0; v 0 1 0 }\nfaces part=wall role=both { f 0 1 2 3 }\n");
        var piece = ScenePieceLibrary.FromMesh("wall.mesh", mesh, null, []).Piece;
        Assert.Equal(["wall", "collision_wall"], piece.Nodes.Select(n => n.Name));
        Assert.False(piece.Nodes[0].Extras.ContainsKey("noz_collision"));
        Assert.Equal("solid", piece.Nodes[1].Extras["noz_collision"]);
    }

    [Fact]
    public void ShotPartOnlyStopsShots()
    {
        var mesh = Parse("version 1\nvertices { v 0 0 0; v 1 0 0; v 1 1 0; v 0 1 0 }\nfaces part=statue noshot=#true { f 0 1 2 3 }\nfaces part=statue_shot role=shot { f 0 1 2 }\n");
        var piece = ScenePieceLibrary.FromMesh("statue.mesh", mesh, null, []).Piece;
        Assert.True(LevelBuilder.StopsNoShots(piece.Nodes[0].Name, piece.Nodes[0].Extras));
        Assert.Equal("1", piece.Nodes[1].Extras["noz_shot"]);
        Assert.False(piece.Nodes[1].Extras.ContainsKey("noz_collision"));
        Assert.Equal(2, piece.RenderTriangles);
    }

    [Fact]
    public void WithGroupRolesIsOneEdit()
    {
        var mesh = Parse(Piece);
        var roles = mesh.Groups.Select(g => g.CloneShallow()).ToList();
        roles[0].Role = MeshRole.Both;
        roles[0].Kind = LevelCollisionKind.Clip;
        var edited = mesh.WithGroupRoles(roles);
        Assert.Equal(MeshRole.Render, mesh.Groups[0].Role);
        Assert.Equal(MeshRole.Both, edited.Groups[0].Role);
        Assert.Same(mesh.Groups[0].Faces, edited.Groups[0].Faces);
        Assert.Contains("faces part=wall_stone role=both kind=clip {", edited.Write());
    }

    [Fact]
    public void ExcludedFacesHideAndNeverSelect()
    {
        // A drawn quad and a collision quad on their own vertices, one shared edge's worth apart.
        var mesh = Parse("""
            version 1
            vertices { v 0 0 0; v 1 0 0; v 1 1 0; v 0 1 0; v 0 0 1; v 1 0 1; v 1 1 1; v 0 1 1 }
            faces { f 0 1 2 3 }
            faces role=collision { f 4 5 6 7 }

            """);
        var selection = new MeshSelection(MeshTopology.Build(mesh));
        selection.SetModes(MeshSelectModes.Face);
        var before = selection.HiddenRevision;
        selection.SetExcluded([false, true]);
        Assert.NotEqual(before, selection.HiddenRevision);
        Assert.False(selection.IsFaceHidden(0));
        Assert.True(selection.IsFaceHidden(1));
        Assert.True(selection.IsVertexHidden(4));
        Assert.False(selection.IsVertexHidden(0));
        Assert.Equal(1, selection.HiddenFaceCount);
        Assert.Equal(4, selection.HiddenVertexCount);
        selection.SelectAll();
        Assert.True(selection.IsFaceSelected(0));
        Assert.False(selection.IsFaceSelected(1));
        Assert.False(selection.Reveal());              // Alt+H: nothing the person hid
        Assert.True(selection.IsFaceHidden(1));
        selection.SetExcluded(null);
        Assert.False(selection.IsFaceHidden(1));
        Assert.Equal(0, selection.HiddenFaceCount);
    }
}
