//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The canonical form of a .level (LevelFileFormat, docs/LevelFormat.md "Writing"): what a
//  script writes by hand (quoted words, `4.0`, defaults, children out of order) becomes the text the
//  editor saves and reads as the same level; a rewrite that would lose something is never written.
//

using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class LevelFileFormatTests
{
    private const string ByHand = """
        version 1
        environment {
            fog_start 60.0
        }
        group kit locked=#false {
            mesh wall_1 collide=#true asset="wall_4" { yaw 90.0; position 2.0 0 -16; scale 1 1 1 }
            mesh wall_2 asset=wall_4 { position 0 0 -0; scale 1.5 1.5 1.5; yaw 0 }
        }
        marker part_a type=cube { position 0 1 0; size 1 1 1; props title="Road" becomes="Two deep ruts" n=1 }

        """;

    private static string Lf(string text) => text.Replace("\r\n", "\n");

    [Fact]
    public void AFileWrittenByHandBecomesTheEditorsTextAndTheSameLevel()
    {
        var hand = Lf(ByHand);
        var back = LevelFileFormat.Canonical(hand, "hand.level");
        Assert.NotNull(back);
        Assert.Contains("    mesh wall_1 asset=wall_4 { position 2 0 -16; yaw 90 }\n", back);
        Assert.Contains("title=Road becomes=\"Two deep ruts\" n=1", back);
        Assert.Null(LevelFileFormat.Canonical(back, "hand.level"));
        Assert.True(LevelFileFormat.SameContent(hand, back, "hand.level", out var why), why);
    }

    [Theory]
    [InlineData("position 2.0 0 -16", "position 2.0001 0 -16")]
    [InlineData("yaw 90.0", "yaw 90.001")]
    [InlineData("collide=#true", "collide=#false")]
    [InlineData("asset=wall_4 {", "asset=wall_5 {")]
    [InlineData("n=1", "n=\"1\"")]
    [InlineData("fog_start 60.0", "fog_start 61")]
    [InlineData("locked=#false", "locked=#true")]
    public void AChangeOfContentIsSeen(string part, string changed)
    {
        var hand = Lf(ByHand);
        Assert.Contains(part, hand);
        Assert.False(LevelFileFormat.SameContent(hand, hand.Replace(part, changed), "hand.level", out var why));
        Assert.NotEmpty(why);
    }

    [Fact]
    public void TheCommandRewritesOnlyWhatLosesNothing()
    {
        var folder = Path.Combine(Path.GetTempPath(), "noz_level_format_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var file = Path.Combine(folder, "hand.level");
            var hand = Lf(ByHand);
            File.WriteAllText(file, hand);
            Assert.Equal(1, LevelFileFormat.Run([folder, "--check"]));
            Assert.Equal(hand, File.ReadAllText(file));
            // As editor.cmd calls it, with the project after the command's own words.
            Assert.Equal(0, LevelFileFormat.Run([file, "--project", folder]));
            Assert.Equal(LevelFileFormat.Canonical(hand, file), File.ReadAllText(file));
            Assert.Equal(0, LevelFileFormat.Run([folder, "--check"]));

            // A comment, a node commented out and a property nobody reads would all be lost.
            foreach (var lossy in new[]
            {
                hand + "// the gate\n",
                hand.Replace("yaw 90.0;", "/* west */ yaw 90.0;"),
                hand.Replace("    mesh wall_2", "    /-mesh wall_2"),
                hand.Replace("mesh wall_2 asset", "mesh wall_2 colour=red asset"),
            })
            {
                File.WriteAllText(file, lossy);
                Assert.Equal(1, LevelFileFormat.Run([file]));
                Assert.Equal(lossy, File.ReadAllText(file));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
