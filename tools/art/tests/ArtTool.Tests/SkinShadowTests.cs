//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A character's shadow off its own skin (Shadows3D.OwnSkin), through each shader one is drawn with: a wall of a body
//  whose normals make it one plane while its ripples turn from the sun in turn, and what stands near it and casts.
//

using System.Numerics;
using NoZ;
using Xunit;

namespace ArtTool.Tests;

public sealed class SkinShadowTests(TestGame game) : IClassFixture<TestGame>
{
    public enum By { Plain, Textured, Skinned }

    private const int Size = 300;
    private const float Half = 0.4f;                    // metres of the body from the picture's middle to its side
    private static readonly Vector4 Grey = new(0.6f, 0.6f, 0.6f, 1f);
    private readonly List<IDisposable> _made = [];

    // ---- the scene ----

    // A sheet across the picture, y 1 +- 0.6 m, facing +Z. Every 5 cm it comes 1.2 cm forward going down and falls back in the
    // last centimetre of them: that part turns from a sun 60 degrees high, and lies in the shadow of what is over it.
    private static (Vector3[] Points, uint[] Indices) Ripples()
    {
        var (points, indices) = (new List<Vector3>(), new List<uint>());
        for (var i = 0; i <= 48; i++)
        {
            var y = 1.6f - (i / 2) * 0.05f - (i % 2) * 0.04f;
            foreach (var x in new[] { -0.6f, 0.6f }) points.Add(new Vector3(x, y, i % 2 * 0.012f));
        }
        for (uint i = 0; i < 48; i++)
        {
            var a = i * 2;
            indices.AddRange([a, a + 2, a + 3, a, a + 3, a + 1]);
        }
        return ([.. points], [.. indices]);
    }

    private static (Vector3[] Points, Vector3[] Normals, uint[] Indices) Box(Vector3 min, Vector3 max)
    {
        var (points, normals, indices) = (new List<Vector3>(), new List<Vector3>(), new List<uint>());
        Vector3 At(int v) => new((v & 1) != 0 ? max.X : min.X, (v & 2) != 0 ? max.Y : min.Y, (v & 4) != 0 ? max.Z : min.Z);
        foreach (var side in new int[][] { [4, 5, 7, 6], [1, 0, 2, 3], [5, 1, 3, 7], [0, 4, 6, 2], [6, 7, 3, 2], [0, 1, 5, 4] })
        {
            var first = (uint)points.Count;
            var normal = Vector3.Normalize(Vector3.Cross(At(side[1]) - At(side[0]), At(side[2]) - At(side[0])));
            foreach (var v in side) { points.Add(At(v)); normals.Add(normal); }
            indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }
        return ([.. points], [.. normals], [.. indices]);
    }

    // What draws it: a body by the shader asked for.
    private Action Drawn(Vector3[] points, Vector3[] normals, uint[] indices, By by = By.Plain)
    {
        _ = game.Studio.Host;                           // the engine, before the first mesh
        if (by != By.Skinned)
        {
            var mesh = Mesh.Create("body", [.. points.Select((p, i) => new MeshVertex3D(p, normals[i], default, default, Grey))], indices, []);
            _made.Add(mesh);
            return () => Shapes3D.Mesh(mesh, by == By.Textured ? Graphics.WhiteTexture : null, Matrix4x4.Identity);
        }
        using var stream = new MemoryStream();
        SkinnedMesh.Write(stream, [.. points.Select((p, i) => new SkinnedVertex3D(p, normals[i], default, Grey, 0, 0, 0, 0, Vector4.UnitX))], indices, ["all"], [-1],
            [Matrix4x4.Identity], [JointPose.Identity], Matrix4x4.Identity, [], points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max), null);
        stream.Position = 0;
        SkinnedMesh.RegisterDef();
        var skinned = new SkinnedMesh();
        skinned.LoadFromStream(stream, "body");
        _made.Add(skinned);
        return () => Shapes3D.SkinnedMesh(skinned, null, Matrix4x4.Identity, [Matrix4x4.Identity]);
    }

    private Action Block(Vector3 min, Vector3 max, By by = By.Plain)
    {
        var (points, normals, indices) = Box(min, max);
        return Drawn(points, normals, indices, by);
    }

    private Action Body(By by)
    {
        var (points, indices) = Ripples();
        return Drawn(points, [.. points.Select(_ => Vector3.UnitZ)], indices, by);
    }

    // How bright each pixel is, 0..255: the body as a character, seen from 3 m ahead; what is near it casts and, as `seen`, is drawn too.
    private float[] Picture(float skin, Action body, Action? near = null, bool seen = false, float sunHigh = 60f, float rim = 1f, Vector3? from = null)
    {
        var pixels = new Task<byte[]>[1];
        var angle = sunHigh * MathF.PI / 180f;
        var light = LevelEnvironment.Defaults;
        light.Enabled = true;
        light.SunDirection = new Vector3(0f, -MathF.Sin(angle), -MathF.Cos(angle));
        light.ShadowDistance = 20f;
        var eye = from ?? new Vector3(0f, 1f, 3f);
        var view = Matrix4x4.CreateLookAt(eye, Vector3.UnitY, Vector3.UnitY);
        var projection = Graphics3D.Perspective(2f * MathF.Atan(Half / 3f), 1f, 0.1f, 50f);
        try
        {
            Shadows3D.OwnSkin = skin;
            Shadows3D.StaticEnabled = false;            // the cascades, whatever level was there before
            Environment3D.ShadeForm = false;            // the sun's own shadow alone
            Environment3D.Set(light);
            Shadows3D.SetSceneBounds(new Vector3(-3f), new Vector3(3f));
            game.Studio.Host.Frame(() =>
            {
                Environment3D.Update(view, projection, eye, 0f);
                Shapes3D.CastShadows = Shapes3D.CastOnly = true;
                Shapes3D.Begin(view * projection);
                body();
                near?.Invoke();
                Shapes3D.End();
                Shapes3D.CastShadows = Shapes3D.CastOnly = false;
                Shadows3D.Render();
                Assert.True(Shadows3D.Active && !Shadows3D.StaticActive);
                var target = game.Studio.Host.Target(Size, Size, 1, depth: true);
                Graphics.BeginPass(target, Color.Black);
                Graphics.SetTransform(Matrix3x2.Identity);
                Shapes3D.Lighting = Shapes3D.EnvironmentLighting();
                Shapes3D.Begin(view * projection);
                if (seen) near?.Invoke();
                Shapes3D.Rim = rim;
                body();
                Shapes3D.End();
                Graphics.EndPass();
                pixels[0] = Graphics.ReadRenderTextureAsync(target);
            });
        }
        finally
        {
            Shapes3D.CastShadows = Shapes3D.CastOnly = false;
            Shapes3D.Rim = 0f;
            Shadows3D.OwnSkin = Shadows3D.DefaultOwnSkin;
            Shadows3D.ClearSceneBounds();
            Environment3D.ShadeForm = Shadows3D.StaticEnabled = true;
            Environment3D.Clear();
        }
        var read = pixels[0].Result;
        return [.. Enumerable.Range(0, Size * Size).Select(i => (read[i * 4] + read[i * 4 + 1] + read[i * 4 + 2]) / 3f)];
    }

    private void LetGo()
    {
        foreach (var made in _made) game.Studio.Host.Retire(made);
        _made.Clear();
    }

    private static float Spread(IEnumerable<float> of) => of.Max() - of.Min();
    private static IEnumerable<float> Rows(float[] of, int from, int to) => of.Skip(from * Size).Take((to - from) * Size);

    // Each pixel as light as the lightest so many above and below it.
    private static float[] Widened(float[] of, int by) =>
        [.. of.Select((_, i) => Enumerable.Range(-by, 2 * by + 1).Select(d => i + d * Size).Where(j => j >= 0 && j < of.Length).Max(j => of[j]))];

    // ---- what holds ----

    [PictureTheory]
    [InlineData(By.Plain)]
    [InlineData(By.Textured)]
    [InlineData(By.Skinned)]
    public void A_plane_lit_as_one_is_one_tone_in_its_own_shadow(By by)
    {
        try
        {
            var body = Body(by);
            var before = Picture(0f, body);
            var after = Picture(Shadows3D.DefaultOwnSkin, body);
            Assert.True(Spread(before) > 25f, $"its ripples cast nothing on it to begin with: {Spread(before)}");
            Assert.True(Spread(after) < 3f, $"{Spread(before)} of 255 apart without it, still {Spread(after)}");
            Assert.True(after.Min() > before.Max() - 3f, $"lit is {before.Max()}, now {after.Min()}");
        }
        finally { LetGo(); }
    }

    // A beam 20 cm off, toward the sun: its shadow is as it was, as dark and in the same place.
    [PictureTheory]
    [InlineData(By.Plain)]
    [InlineData(By.Textured)]
    [InlineData(By.Skinned)]
    public void What_is_farther_off_still_casts_onto_it(By by)
    {
        try
        {
            var body = Body(by);
            var toSun = new Vector3(0f, MathF.Sin(MathF.PI / 3f), 0.5f);
            var at = Vector3.UnitY + toSun * 0.2f;
            var beam = Block(at + new Vector3(-1f, -0.06f, -0.02f), at + new Vector3(1f, 0.06f, 0.02f));
            var before = Picture(0f, body, beam);
            var after = Picture(Shadows3D.DefaultOwnSkin, body, beam);
            var middle = Rows(after, Size / 2 - 5, Size / 2 + 5).ToArray();
            Assert.True(middle.Max() < after.Max() - 25f, $"in the beam's shadow {middle.Max()}, in the sun {after.Max()}");
            Assert.True(middle.Max() < before.Min() + 3f, $"in the beam's shadow {middle.Max()}, before {before.Min()}");
        }
        finally { LetGo(); }
    }

    // A body of whole faces, its feet on the ground and 3 cm of air between it and the wall that keeps the sun from it: no pixel
    // of it, of the wall or of the ground is lighter for it. In the sun none is darker, and lighter only the 8 mm at an edge that
    // the filter took from the ground's shadow into the foot, never more than the face beside them is.
    [PictureTheory]
    [InlineData(By.Plain, true)]
    [InlineData(By.Textured, true)]
    [InlineData(By.Skinned, true)]
    [InlineData(By.Textured, false)]
    public void No_light_falls_where_none_did(By by, bool wall)
    {
        try
        {
            var body = Block(new Vector3(-0.2f, 0.8f, -0.2f), new Vector3(0.2f, 1.2f, 0f), by);
            var ground = Block(new Vector3(-2f, 0.6f, -2f), new Vector3(2f, 0.8f, 2f));
            var before = Block(new Vector3(-2f, 0.6f, 0.03f), new Vector3(2f, 1.6f, 0.23f));
            void Near() { ground(); if (wall) before(); }
            // The wall between them and the camera casts alone; then all are seen, from above.
            foreach (var (seen, from) in new[] { (!wall, new Vector3(0f, 1f, 3f)), (true, new Vector3(1.2f, 2.8f, 2f)), (true, new Vector3(1.2f, 2.8f, -2f)) })
            {
                var old = Picture(0f, body, Near, seen, from: from);
                var now = Picture(Shadows3D.DefaultOwnSkin, body, Near, seen, from: from);
                Assert.True(Spread(old) > 25f, "nothing is seen");
                var lit = wall ? old : Widened(old, 3);
                var lighter = Enumerable.Range(0, old.Length).Count(i => now[i] > lit[i] + 3f);
                Assert.True(lighter == 0, $"from {from}: {lighter} pixels are lighter, by {Enumerable.Range(0, old.Length).Max(i => now[i] - lit[i])}");
                if (wall) continue;
                var darker = Enumerable.Range(0, old.Length).Count(i => now[i] < old[i] - 3f);
                Assert.True(darker == 0, $"from {from}: {darker} pixels are darker");
            }
        }
        finally { LetGo(); }
    }

    // The same in a level's fixed map, by the art tool.
    [PictureFact]
    public void In_a_levels_fixed_map_a_plane_is_one_tone_too()
    {
        var (without, with) = (InALevel(1.8f, "own_skin = 0"), InALevel(1.8f, ""));
        Assert.True(without > 25f, $"its ripples cast nothing on it to begin with: {without}");
        Assert.True(with < 3f, $"{without} of 255 apart without it, still {with}");
    }

    // A game that sets another value says so in art.cfg: ripples too deep for the engine's are even with twice as much.
    [PictureFact]
    public void The_art_tool_takes_the_games_own_value()
    {
        var (engines, own) = (InALevel(4f, ""), InALevel(4f, "own_skin = 0.1"));
        Assert.True(engines > 25f, $"they are even without it: {engines}");
        Assert.True(own < 3f, $"{engines} of 255 apart with the engine's, still {own}");
    }

    // How far apart the tones are down the middle of the ripples, so many times as deep, 5 cm of them as 10.
    private float InALevel(float deep, string look)
    {
        var (points, indices) = Ripples();
        var text = new System.Text.StringBuilder("version 1\npalette paint\nsmooth_angle 180\nisland_normals 1\nvertices {\n");
        foreach (var p in points) text.Append(FormattableString.Invariant($"    v {p.X * 2f} {p.Y * 2f} {p.Z * deep}\n"));
        text.Append("}\nfaces part=body {\n");
        foreach (var f in indices.Chunk(3)) text.Append($"    f {f[0]} {f[1]} {f[2]} gradient=green tone=0.4\n");
        game.Write("assets/ripples.mesh", text.Append("}\n").ToString());
        // A higher sun, and only a floor in the level: the map's texels are small.
        game.Write("assets/skin.level", LightTests.Yard(wall: 1f).Replace("position 23 0 0; scale 1 1 12", "position 0 -1 0; scale 8 0.25 8").Replace("sun_direction -1 -1 0", "sun_direction -1 -1.6 0"));
        game.Write("art.cfg", $"[look]\n{look}\n");
        try
        {
            using var image = game.Picture("look", "ripples", "size=500", "view=front", "light=skin");
            Assert.True(Shadows3D.StaticActive);
            return Spread(Enumerable.Range(image.Height / 4, image.Height / 2).Select(y => (float)image[image.Width / 2, y].G));
        }
        finally
        {
            File.Delete(Path.Combine(game.Root, "art.cfg"));
            Shadows3D.OwnSkin = Shadows3D.DefaultOwnSkin;
        }
    }

    // At 0 a character's shadow is the world's, to the bit.
    [PictureTheory]
    [InlineData(By.Plain)]
    [InlineData(By.Textured)]
    [InlineData(By.Skinned)]
    public void At_0_it_is_looked_up_as_the_worlds(By by)
    {
        try
        {
            Environment3D.Rim = false;
            var body = Body(by);
            Assert.Equal(Picture(0.05f, body, rim: 0f), Picture(0f, body));
        }
        finally { Environment3D.Rim = true; LetGo(); }
    }
}
