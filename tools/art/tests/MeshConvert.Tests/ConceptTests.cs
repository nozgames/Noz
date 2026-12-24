using MeshConvert.Concept;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

// Concept sheets (README "Concept sheets"): concept sheet / over / parts / diff on the guard and the captain,
// its own drawing standing in for a concept and a part map.
public class ConceptTests
{
    private static string Character(string mesh) => TestProject.Character(mesh);

    // A part map drawn from a kit: each of its parts the legend's colour of the piece it is.
    private static string PartMap(string mesh, float scale, string name)
    {
        var layout = new ConceptLayout { Scale = scale };
        var figure = ConceptFigure.Load(Character(mesh));
        var (_, part) = layout.Draw(figure, light: false);
        var legend = ConceptChecks.DefaultLegend;
        var colours = figure.Parts.Select(p => legend.First(l => l.Name == ConceptChecks.PieceOf(p, legend, [])).Colour).ToArray();
        var px = part.Select(p => p < 0 ? new Rgb24(255, 255, 255) : colours[p]).ToArray();
        var path = TestPaths.Scratch(name);
        Picture.Of(px, layout.W, layout.H).Save(path);
        return path;
    }

    [Fact]
    public void TheSheetStandsOnOneFloorLineAtThreeHundredPixelsAMetre()
    {
        var sheet = TestPaths.Scratch("sheet.png");
        Assert.Equal(0, Program.Run(["concept", "sheet", Character("captain"), "--out", sheet]));
        var p = Picture.Load(sheet, 2016, 960, nearest: true);
        Assert.Equal((2016, 960), p.Source);
        var layout = new ConceptLayout();
        foreach (var (view, x0, x1) in layout.Columns(p.W))
        {
            var box = ConceptChecks.Figure(p, x0, x1).Box(x0, x1);
            Assert.NotNull(box);
            // His soles on the floor 0.20 m up from the bottom edge, give or take a boot's sole.
            Assert.InRange(box!.Value.Y1, 960 - 60 - 6, 960 - 60 + 6);
        }
    }

    [Fact]
    public void AConceptOfTheBodyItselfLiesOnIt()
    {
        var concept = TestPaths.Scratch("as_concept.png");
        Assert.Equal(0, Program.Run(["concept", "sheet", Character("guard"), "--out", concept]));
        Assert.Equal(0, Program.Run(["concept", "over", Character("guard"), concept]));
    }

    [Fact]
    public void AConceptPaintedForAnotherSizeFails()
    {
        // Painted on the guard's sheet, laid on a body 1.3 times his size: the skin is not where it was.
        var concept = TestPaths.Scratch("small_concept.png");
        Assert.Equal(0, Program.Run(["concept", "sheet", Character("guard"), "--out", concept]));
        Assert.Equal(2, Program.Run(["concept", "over", Character("guard"), concept, "--scale", "1.3"]));
    }

    [Fact]
    public void APartMapIsReadInMetres()
    {
        var map = PartMap("captain", 1, "parts.png");
        var layout = new ConceptLayout();
        var picture = Picture.Load(map, layout.W, layout.H, nearest: true);
        var palette = Palette.Load(ConceptFigure.DefaultPalette());
        var pieces = ConceptChecks.Parts(picture, null, layout, ConceptChecks.DefaultLegend, palette);
        var boots = pieces.Single(p => p.Name == "boots");
        var front = boots.Views.Single(v => v.View == "front");
        Assert.InRange(front.Up0, -0.03f, 0.03f);
        Assert.InRange(front.Up1, 0.15f, 0.45f);
        Assert.True(front.Across0 < 0 && front.Across1 > 0, "both boots, either side of the middle");
        var pauldron = pieces.Single(p => p.Name == "pauldron");
        Assert.True(pauldron.Views[0].Up0 > 1.0f, "a pauldron sits on the shoulder");
    }

    [Fact]
    public void OurOwnPartsMatchTheirOwnPartMap()
    {
        var map = PartMap("captain", 1, "parts_same.png");
        Assert.Equal(0, Program.Run(["concept", "diff", Character("captain"), map]));
    }

    [Fact]
    public void APartMapOfAnotherSizeFails()
    {
        var map = PartMap("captain", 1.3f, "parts_big.png");
        Assert.Equal(2, Program.Run(["concept", "diff", Character("captain"), map]));
    }
}
