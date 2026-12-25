//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shadows3D.Blocks through all that can leave something of it behind: another game's engine in the same
//  program, other levels, other map sizes, shadows off for a while, each with it on and off in between.
//  Its games are its own, so it fails alone as it does in a run of everything.
//

using NoZ;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace ArtTool.Tests;

public sealed class ShadowBlocksTests
{
    private static readonly (string Level, ShadowQuality Quality, bool Fixed)[] Steps =
    [
        ("low", ShadowQuality.High, true), ("high", ShadowQuality.High, true), ("low", ShadowQuality.High, true),
        ("low", ShadowQuality.Low, true), ("high", ShadowQuality.Medium, true), ("high", ShadowQuality.Medium, false),
        ("low", ShadowQuality.Off, true), ("low", ShadowQuality.High, false), ("high", ShadowQuality.High, true),
    ];

    [PictureFact]
    public void Nothing_of_another_game_level_or_map_is_left_in_them()
    {
        var wrong = new List<string>();
        try
        {
            for (var g = 0; g < 2; g++)
            {
                using var game = new TestGame();
                game.Write("assets/posts.mesh", LightTests.Posts());
                game.Write("assets/low.level", LightTests.Yard(wall: 3f));
                game.Write("assets/high.level", LightTests.Yard(wall: 9f));
                for (var i = 0; i < Steps.Length; i++)
                {
                    var (level, quality, isFixed) = Steps[i];
                    (Shadows3D.Quality, Shadows3D.StaticEnabled) = (quality, isFixed);
                    // Every other step is first drawn without them: the map changes while they are off.
                    Shadows3D.Blocks = (i & 1) == 0;
                    using var one = game.Picture("look", "posts", "size=500", "view=front34", $"light={level}@17,0,4");
                    Shadows3D.Blocks = !Shadows3D.Blocks;
                    using var other = game.Picture("look", "posts", "size=500", "view=front34", $"light={level}@17,0,4");
                    var different = Different(one, other);
                    if (different > 0) wrong.Add($"game {g + 1}, {level}, {quality}, {(isFixed ? "fixed map" : "cascades")}: {different} pixels");
                }
            }
        }
        finally { (Shadows3D.Quality, Shadows3D.StaticEnabled, Shadows3D.Blocks) = (ShadowQuality.High, true, true); }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    // The plain shadow (lighting3d env_sun_shadow_plain) leaves its reads out by the same blocks: a mesh drawn by a
    // game's shader that takes it looks the same with them and without, and has the shadows.
    [PictureTheory]
    [InlineData(ShadowQuality.High, true)]
    [InlineData(ShadowQuality.High, false)]
    [InlineData(ShadowQuality.Low, true)]
    public void The_plain_shadow_is_the_same_with_them(ShadowQuality quality, bool isFixed)
    {
        using var game = new TestGame();
        var shaders = Path.Combine(TestGame.Engine, "assets", "graphics3d", "shader");
        var source = File.ReadAllText(Path.Combine(shaders, "lit3d_textured.hlsl"));
        var plain = source.Replace("env_sun_shadow_skin(input.world_position, n, light_color.w)", "env_sun_shadow_plain(input.world_position, n, 0.02)")
            .Replace("#include \"", $"#include \"{shaders.Replace('\\', '/')}/");
        Assert.Contains("env_sun_shadow_plain(", plain);
        game.Write("assets/lit3d_textured.hlsl", plain);
        game.Write("assets/lit3d_textured.hlsl.meta", File.ReadAllText(Path.Combine(shaders, "lit3d_textured.hlsl.meta")));
        game.Write("assets/posts.mesh", LightTests.Posts());
        game.Write("assets/shade.level", LightTests.Yard());
        try
        {
            (Shadows3D.Quality, Shadows3D.StaticEnabled) = (quality, isFixed);
            foreach (var spot in new[] { "spawn_open", "behind", "17,0,4" })
                foreach (var view in new[] { "top", "front34" })
                {
                    string[] words = ["posts", "size=700", $"view={view}", $"light=shade@{spot}"];
                    Shadows3D.Blocks = true;
                    using var with = game.Picture("look", words);
                    Assert.True(Shadows3D.BlocksActive);
                    Shadows3D.Blocks = false;
                    using var without = game.Picture("look", words);
                    Assert.True(Different(with, without) == 0, $"{spot}, {view}: {Different(with, without)} pixels differ");
                    Shadows3D.Quality = ShadowQuality.Off;
                    using var open = game.Picture("look", words);
                    Shadows3D.Quality = quality;
                    Assert.True(Different(without, open) > 500, $"{spot}, {view}: no shadow to compare");
                }
        }
        finally { (Shadows3D.Quality, Shadows3D.StaticEnabled, Shadows3D.Blocks) = (ShadowQuality.High, true, true); }
    }

    private static int Different(Image<Rgba32> one, Image<Rgba32> other)
    {
        var different = 0;
        for (var y = 0; y < one.Height; y++)
            for (var x = 0; x < one.Width; x++) if (one[x, y] != other[x, y]) different++;
        return different;
    }
}
