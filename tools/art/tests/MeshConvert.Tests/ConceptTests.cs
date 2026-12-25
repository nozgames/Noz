using MeshConvert.Concept;
using NoZ;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace MeshConvert.Tests;

// Concept sheets (README "Concept sheets"): concept sheet / parts / diff on the guard and the captain,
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
        foreach (var (view, x0, x1) in layout.Columns())
        {
            var box = ConceptChecks.Figure(p, x0, x1).Box(x0, x1);
            Assert.NotNull(box);
            // His soles on the floor 0.20 m up from the bottom edge, give or take a boot's sole.
            Assert.InRange(box!.Value.Y1, 960 - 60 - 6, 960 - 60 + 6);
        }
    }

    [Fact]
    public void ASheetLiesWhereArtCfgSaysAndAsLargeAsItIs()
    {
        var art = new PropertySet();
        art.SetString("sheet", "size", "1000x500"); art.SetString("sheet", "pixels", "200"); art.SetString("sheet", "floor", "450");
        art.SetString("sheet", "front", "150"); art.SetString("sheet", "left", "400, 210"); art.SetString("sheet", "back", "650");
        art.SetString("sheet hero*", "pixels", "100"); art.SetString("sheet hero*", "floor", "90"); art.SetString("sheet hero*", "front", "50");
        // Twice as large a picture: all of it doubled, a view's own size kept apart.
        var layout = ConceptLayout.Read(art, "fox", 2000, 1000)!;
        Assert.Equal([("front", 300f, 400f, 900f, 50f, 550f), ("left", 800f, 420f, 900f, 550f, 1050f), ("back", 1300f, 400f, 900f, 1050f, 1550f)], layout.Views.Select(v => (v.Name, v.Middle, v.Px, v.Floor, v.X0, v.X1)));
        Assert.Equal((0.5f, 1f), layout.ToModel("front", 500, 500));
        Assert.Equal(-0.5f, layout.ToModel("back", 1500, 500).Across);
        // Of another shape it is another sheet; one of a name has its own.
        Assert.Null(ConceptLayout.Read(art, "fox", 1000, 700));
        Assert.Equal(100f, ConceptLayout.Read(art, "hero_2", 120, 100)!.Views.Single().Px);
        // One with its folder goes before one without, wherever it stands; both slashes.
        art.SetString("sheet fox/faces", "pixels", "70"); art.SetString("sheet fox/faces", "floor", "90"); art.SetString("sheet fox/faces", "front", "50");
        art.SetString("sheet faces", "pixels", "60"); art.SetString("sheet faces", "floor", "90"); art.SetString("sheet faces", "front", "50");
        float Px(string file) => ConceptLayout.Read(art, file, 120, 100)!.Views.Single().Px;
        Assert.Equal((70f, 60f, 60f, 70f), (Px("D:/art/fox/faces"), Px("D:/art/lion/faces"), Px("faces"), Px(@"D:\art\fox\faces")));
        art.SetString("sheet hero*", "front", "wide");
        Assert.Throws<ArgumentException>(() => ConceptLayout.Read(art, "hero_2", 120, 100));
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
