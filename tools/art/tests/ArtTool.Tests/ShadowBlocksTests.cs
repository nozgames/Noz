//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Shadows3D.Blocks through all that can leave something of it behind: another game's engine in the same
//  program, other levels, other map sizes, shadows off for a while, each with it on and off in between.
//  Its games are its own, so it fails alone as it does in a run of everything.
//

using NoZ;
using SixLabors.ImageSharp;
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
                    var different = 0;
                    for (var y = 0; y < one.Height; y++)
                        for (var x = 0; x < one.Width; x++) if (one[x, y] != other[x, y]) different++;
                    if (different > 0) wrong.Add($"game {g + 1}, {level}, {quality}, {(isFixed ? "fixed map" : "cascades")}: {different} pixels");
                }
            }
        }
        finally { (Shadows3D.Quality, Shadows3D.StaticEnabled, Shadows3D.Blocks) = (ShadowQuality.High, true, true); }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }
}
