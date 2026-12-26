//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A plane whose normals turn as one (SkinnedVertex3D.NormalWeights) as the game's own shader draws it: one tone in a bent
//  pose, and without its set, or with the switch off, the picture it was to the pixel. And its rim, seen almost edge on
//  (Shapes3D.RimEven).
//

using System.Numerics;
using NoZ;
using Xunit;

namespace ArtTool.Tests;

public sealed class IslandWeightsPictureTests(TestGame game) : IClassFixture<TestGame>
{
    private const int Size = 200;
    private readonly List<IDisposable> _made = [];

    // A sheet before the camera on two bones, its weight going over from the lower to the upper. own: a set for the normals, half and half.
    private SkinnedMesh Sheet(bool own)
    {
        _ = game.Studio.Host;                           // the engine, before the first mesh
        var (vertices, indices) = (new List<SkinnedVertex3D>(), new List<uint>());
        for (var row = 0; row <= 8; row++)
            foreach (var x in new[] { -1f, 1f })
                vertices.Add(new SkinnedVertex3D(new Vector3(x, row / 4f - 1f, 0f), Vector3.UnitZ, default, new Vector4(0.6f, 0.6f, 0.6f, 1f), 1, 0, 0, 0, new Vector4(row / 8f, 1f - row / 8f, 0f, 0f), own ? 0x0001u : 0u, own ? 0x7F80u : 0u));
        for (uint a = 0; a < 16; a += 2) indices.AddRange([a, a + 1, a + 3, a, a + 3, a + 2]);
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [.. vertices], [.. indices], ["low", "high"], [-1, 0], [Matrix4x4.Identity, Matrix4x4.Identity], [JointPose.Identity, JointPose.Identity], Matrix4x4.Identity, [], new Vector3(-1f), new Vector3(1f), null);
        stream.Position = 0;
        SkinnedMesh.RegisterDef();
        var mesh = new SkinnedMesh();
        mesh.LoadFromStream(stream, "sheet");
        _made.Add(mesh);
        return mesh;
    }

    // The upper bone turned about the way up: the sheet twists, and faces the camera all over still.
    private byte[] Picture(SkinnedMesh mesh, float turn = 0.8f, Vector3? from = null, float rim = 0f)
    {
        var pixels = new Task<byte[]>[1];
        // One light and no level: nothing but the normal makes a tone.
        var light = new Lit3DLighting { LightDirection = new Vector4(Vector3.Normalize(new Vector3(-1f, -0.3f, -0.6f)), 0f), LightColor = new Vector4(0.8f, 0.8f, 0.8f, 0f), Ambient = new Vector4(0.2f, 0.2f, 0.2f, 1f) };
        var eye = from ?? new Vector3(0f, 0f, 3f);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY);
        var projection = Graphics3D.Perspective(0.3f, 1f, 0.1f, 50f);
        Matrix4x4[] skin = [Matrix4x4.Identity, Matrix4x4.CreateRotationY(turn)];
        Environment3D.Clear();
        game.Studio.Host.Frame(() =>
        {
            Environment3D.Update(view, projection, eye, 0f);
            if (rim > 0f)
            {
                // Without a level there is none, whatever the draw asks for. Its edge white, to stand off the sheet.
                Environment3D.Build(view, projection, eye, 0f, out var c);
                c.Rim = new Vector4(Environment3D.DefaultRimStrength, Environment3D.DefaultRimWidth, Environment3D.DefaultRimFloor, 1f);
                Graphics.SetUniform(Environment3D.UniformName, c);
            }
            var target = game.Studio.Host.Target(Size, Size, 1, depth: true);
            Graphics.BeginPass(target, Color.Black);
            Graphics.SetTransform(Matrix3x2.Identity);
            Shapes3D.Lighting = light;                  // its rim too, so that comes after
            Shapes3D.Rim = rim;
            Shapes3D.Begin(view * projection);
            Shapes3D.SkinnedMesh(mesh, null, Matrix4x4.Identity, skin);
            Shapes3D.End();
            Graphics.EndPass();
            pixels[0] = Graphics.ReadRenderTextureAsync(target);
        });
        return pixels[0].Result;
    }

    private static int Spread(byte[] picture)
    {
        var green = Enumerable.Range(0, Size * Size).Select(i => picture[i * 4 + 1]).ToArray();
        return green.Max() - green.Min();
    }

    [PictureFact]
    public void A_plane_that_turns_as_one_is_one_tone_and_without_it_the_picture_it_was()
    {
        try
        {
            var plain = Picture(Sheet(own: false));
            var sheet = Sheet(own: true);
            Assert.True(sheet.HasNormalWeights);
            var one = Picture(sheet);
            Assert.True(Spread(plain) > 25, $"its light runs nowhere to begin with: {Spread(plain)}, {string.Join(' ', plain.Skip(Size * Size * 2).Take(4))}");
            Assert.True(Spread(one) < 3, $"{Spread(plain)} of 255 apart without it, still {Spread(one)}");
            Shapes3D.IslandWeights = false;
            Assert.Equal(plain, Picture(sheet));
        }
        finally
        {
            Shapes3D.IslandWeights = true;
            foreach (var made in _made) game.Studio.Host.Retire(made);
        }
    }

    // From near and almost edge on each of its pixels sees the camera another way: the rim runs over it, though it has one normal.
    [PictureFact]
    public void A_plane_almost_edge_on_has_one_rim()
    {
        try
        {
            // At 2 the edge has a paler tone of its own and needs no sun behind it.
            const float rim = 2f;
            var (sheet, from) = (Sheet(own: true), new Vector3(2.4f, 0f, 0.28f));
            int Over(byte[] picture)
            {
                var green = Enumerable.Range(0, Size * Size).Select(i => picture[i * 4 + 1]).Where(g => g > 0).ToArray();
                Assert.True(green.Length > 500, $"{green.Length} pixels of it are in the picture");
                return green.Max() - green.Min();
            }
            var each = Over(Picture(sheet, 0f, from, rim));
            Shapes3D.RimEven = true;
            var one = Over(Picture(sheet, 0f, from, rim));
            Assert.True(each > 20, $"its rim runs nowhere to begin with: {each}");
            Assert.True(one < 3, $"{each} of 255 apart pixel by pixel, still {one} from one point");
        }
        finally
        {
            (Shapes3D.Rim, Shapes3D.RimEven) = (0f, false);
            foreach (var made in _made) game.Studio.Host.Retire(made);
        }
    }
}
