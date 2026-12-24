//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The vector sprite format (`.sprite`, KDL; docs/SpriteFormat.md): the text reads and writes
//  back byte for byte, and what can't be read (the pre-KDL text included) is a located diagnostic,
//  not an exception. ProjectSprites checks
//  every .sprite of the host project the tests sit in, when there is one.
//

using System.Numerics;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class SpriteFormatTests
{
    private const string Sample = """
        version 1
        edges top=4 left=8 bottom=4 right=8.5
        skeleton player
        bone "upper arm"
        sort front
        animated
        path {
            fill "#FFFFFF"
            contour {
                a 0 0
                a 1 0 0.25
                a 1 1
            }
        }
        group "Layer 1" {
            hold 2
            visible #false
            bone hand
            path hole {
                locked #true
                translate 0.1 -0.2
                rotate 45
                scale 2 0.5
                operation subtract
                fill "#FF000080"
                stroke "#000000" width=3
                strokejoin miter
                contour open=#true {
                    a -0.5 -0.5
                    a 0.5 -0.5 -0.0001
                }
                contour {
                    a 0 0
                    a 0.25 0
                    a 0 0.25
                }
            }
        }

        """;

    private const string Paths = """
        version 1
        path fill {
            fill "#FFFFFF"
            contour {
                a 0.03663446 0.2407227
                a 0.07138899 0.1967324 0.002076747
                a 0.0003825693 0.1061122
            }
            contour {
                a -0.004882812 -0.1293212 -0.005890762
                a -0.02509455 -0.1690268
                a -0.02666184 -0.1768409
            }
        }
        path {
            translate 0.0073395073 0.0082577765
            rotate 12.396247
            operation subtract
            fill "#FFFFFF70"
            stroke "#102030" width=2
            contour open=#true {
                a -0.234375 -0.234375
                a -0.234375 0.0859375
                a 0.0859375 0.0859375
            }
        }
        group "Layer 5" {
            visible #false
            path {
                fill "#000000"
                contour {
                    a 0 0
                    a 1 0
                    a 1 1
                }
            }
        }

        """;

    // The raw strings take this file's line ends (a checkout may make them CRLF): the texts are LF.
    private static string Lf(string text) => text.Replace("\r\n", "\n");

    private static SpriteFile Parse(string text) => SpriteFile.Parse(Lf(text), "test.sprite");

    [Fact]
    public void ReadsEveryNode()
    {
        var file = Parse(Sample);
        Assert.Empty(file.Diagnostics);
        Assert.Null(file.Type);
        Assert.Equal(4f, file.Edges.T);
        Assert.Equal(8f, file.Edges.L);
        Assert.Equal(4f, file.Edges.B);
        Assert.Equal(8.5f, file.Edges.R);
        Assert.Equal("player", file.Skeleton);
        Assert.Equal("upper arm", file.Bone);
        Assert.Equal("front", file.Sort);
        Assert.True(file.Animated);
        Assert.Equal(2, file.Root.Children.Count);

        var first = Assert.IsType<SpritePath>(file.Root.Children[0]);
        Assert.Equal("", first.Name);
        Assert.Equal(Color32.White, first.FillColor);
        Assert.Single(first.Contours);
        Assert.Equal(3, first.Anchors.Count);
        Assert.Equal(new Vector2(1, 0), first.Anchors[1].Position);
        Assert.Equal(0.25f, first.Anchors[1].Curve);
        Assert.Equal(0f, first.Anchors[2].Curve);

        var group = Assert.IsType<SpriteGroup>(file.Root.Children[1]);
        Assert.Equal("Layer 1", group.Name);
        Assert.Equal(2, group.Hold);
        Assert.False(group.Visible);
        Assert.Equal("hand", group.BoneName);

        var hole = Assert.IsType<SpritePath>(Assert.Single(group.Children));
        Assert.Equal("hole", hole.Name);
        Assert.True(hole.Locked);
        Assert.Equal(new Vector2(0.1f, -0.2f), hole.PathTranslation);
        Assert.Equal(SpriteFile.ToRadians(45), hole.PathRotation);
        Assert.Equal(new Vector2(2, 0.5f), hole.PathScale);
        Assert.Equal(SpritePathOperation.Subtract, hole.Operation);
        Assert.Equal(new Color32(255, 0, 0, 128), hole.FillColor);
        Assert.Equal(new Color32(0, 0, 0, 255), hole.StrokeColor);
        Assert.Equal(3, hole.StrokeWidth);
        Assert.Equal(SpriteStrokeJoin.Miter, hole.StrokeJoin);
        Assert.Equal(2, hole.Contours.Count);
        Assert.True(hole.Contours[0].Open);
        Assert.False(hole.Contours[1].Open);
        Assert.Equal(-0.0001f, hole.Contours[0].Anchors[1].Curve);
    }

    [Fact]
    public void WritesBackAsItReads()
    {
        Assert.Equal(Lf(Sample), Parse(Sample).Write());
        Assert.Equal(Lf(Paths), Parse(Paths).Write());
    }

    [Fact]
    public void KeepsLineEnds()
    {
        var crlf = Lf(Sample).Replace("\n", "\r\n");
        var file = SpriteFile.Parse(crlf, "test.sprite");
        Assert.Equal("\r\n", file.NewLine);
        Assert.Equal(crlf, file.Write());
    }

    [Fact]
    public void GeneratedSprites()
    {
        const string text = """
            version 1
            type generated
            path {
                fill "#FFFFFF"
            }
            generate {
                prompt "a \"red\" keg"
                prompt_neg blurry
                seed "12345"
                style painterly
            }

            """;
        var file = Parse(text);
        Assert.Empty(file.Diagnostics);
        Assert.Equal(SpriteFile.GeneratedType, file.Type);
        Assert.Equal(SpriteFile.GeneratedType, SpriteFile.SniffType(Lf(text)));
        Assert.Equal("a \"red\" keg", file.Generate!.Prompt);
        Assert.Equal("blurry", file.Generate.NegativePrompt);
        Assert.Equal("12345", file.Generate.Seed);
        Assert.Equal("painterly", file.Generate.Style);
        Assert.Equal(Lf(text), file.Write());
    }

    [Fact]
    public void RotationIsExact()
    {
        static float Read(string text) => SpriteFile.ToRadians(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture));
        var random = new Random(7);
        for (var i = 0; i < 5000; i++)
        {
            // A rotation read from a file (degrees) writes back as exactly the same radians.
            var fromFile = SpriteFile.ToRadians((float)(random.NextDouble() * 720 - 360));
            Assert.Equal(fromFile, Read(SpriteFile.Degrees(fromFile).Text));

            // Any other comes back within an ulp, and exactly from then on.
            var computed = (float)(random.NextDouble() * 4 * Math.PI - 2 * Math.PI);
            var once = Read(SpriteFile.Degrees(computed).Text);
            Assert.True(MathF.Abs(once - computed) <= MathF.BitIncrement(MathF.Abs(computed)) - MathF.Abs(computed));
            Assert.Equal(once, Read(SpriteFile.Degrees(once).Text));
        }
        Assert.Equal("45", SpriteFile.Degrees(SpriteFile.ToRadians(45)).Text);
        Assert.Equal("-90", SpriteFile.Degrees(SpriteFile.ToRadians(-90)).Text);
        Assert.Equal("12.396247", SpriteFile.Degrees(SpriteFile.ToRadians(12.396247f)).Text);
    }

    [Fact]
    public void ProblemsAreLocated()
    {
        var notKdl = Parse("version 1\npath {\n    fill #FFFFFF\n}\n");
        var error = Assert.Single(notKdl.Diagnostics);
        Assert.True(error.IsError);
        Assert.Equal(3, error.Line);
        Assert.StartsWith("test.sprite(3,", error.ToString());

        var newer = Parse("version 2\n");
        Assert.Contains("version 2", Assert.Single(newer.Diagnostics).Message);

        var file = Parse("""
            version 1
            path {
                fill "white"
                wobble 3
                contour {
                    a 1
                    a 0 0
                    a 1 0 "curvy"
                    a 1 1
                }
            }
            shape {}

            """);
        Assert.Collection(file.Diagnostics,
            d => Assert.True(d.IsError && d.Line == 3 && d.Message.Contains("#RRGGBB")),
            d => Assert.True(!d.IsError && d.Line == 4 && d.Message.Contains("wobble")),
            d => Assert.True(d.IsError && d.Line == 6 && d.Message.Contains("a x y")),
            d => Assert.True(d.IsError && d.Line == 8 && d.Column > 0),
            d => Assert.True(!d.IsError && d.Line == 12 && d.Message.Contains("shape")));
        var path = Assert.IsType<SpritePath>(Assert.Single(file.Root.Children));
        Assert.Equal(2, path.Anchors.Count);
        Assert.Equal(Color32.White, path.FillColor);
    }

    [Fact]
    public void NeedsAVersion()
    {
        var old = Parse("path \"fill\" {\n  fill #FFFFFF\n  anchor 0 0\n}\n");
        Assert.True(Assert.Single(old.Diagnostics).IsError);
        Assert.Empty(old.Root.Children);

        var noVersion = Parse("path {\n    fill \"#FFFFFF\"\n}\n");
        var error = Assert.Single(noVersion.Diagnostics);
        Assert.Equal("test.sprite(1,1): error: a sprite file starts with `version 1`", error.ToString());
        Assert.Empty(noVersion.Root.Children);

        Assert.Equal("version 1\n", new SpriteFile().Write());
        Assert.Empty(Parse("version 1\n").Diagnostics);
    }

    [Fact]
    public void ProjectSprites()
    {
        var root = FindProjectRoot();
        if (root == null) return;
        foreach (var folder in new[] { "assets", "src/noz/assets/editor", "src/noz/assets/engine", "src/noz/assets/graphics3d" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var path in Directory.GetFiles(dir, "*.sprite", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(path);
                var file = SpriteFile.Parse(text, path);
                Assert.True(file.Diagnostics.Count == 0, string.Join("\n", file.Diagnostics));
                Assert.True(text == file.Write(), $"{path} does not write back as it reads");
            }
        }
    }

    private static string? FindProjectRoot()
    {
        var dir = EngineFolder.Game;
        return dir;
    }
}
