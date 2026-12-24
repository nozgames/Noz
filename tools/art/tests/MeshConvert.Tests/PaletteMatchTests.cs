//
//  PaletteMatch.cs: the colours of models as they come (a chest, a barrel, an idol) land on the rows
//  they are meant for; a row's tone, its gradient, the rows of a palette without a rows file.
//

using MeshConvert;
using Xunit;

namespace MeshConvert.Tests;

public class PaletteMatchTests
{
    private static readonly PaletteRows Rows = PaletteRows.Load(TestPaths.Rows);
    private static readonly RowSamples Samples = Rows.Allowed(Rows.Body);

    private static Lab H(string hex) => Colour.HexToLab(hex);
    private static readonly string[] ChestHints = ["wood", "metal_dark", "brass"];

    [Fact]
    public void ChestWithHints()
    {
        var (rows, _) = PaletteMatch.Assign([H("#44413e"), H("#5e3717"), H("#9f7638")], [0.60, 0.39, 0.007], Samples, ChestHints);
        Assert.Equal(["metal_dark", "wood", "brass"], rows);
    }

    [Fact]
    public void ChestWithoutHintsWoodIsNoAccent()
    {
        var (rows, _) = PaletteMatch.Assign([H("#44413e"), H("#5e3717"), H("#9f7638")], [0.60, 0.39, 0.007], Samples,
            prefer: new HashSet<string> { "metal_dark", "wood", "brass", "leather" });
        Assert.NotEqual("brass", rows[1]);
    }

    [Fact]
    public void DarkWoodStaysWood()
    {
        var (rows, _) = PaletteMatch.Assign([H("#5e3717"), H("#2f2014"), H("#44413e"), H("#9f7638")], [0.30, 0.10, 0.58, 0.01], Samples, ChestHints);
        Assert.Equal(["wood", "wood", "metal_dark", "brass"], rows);
    }

    [Fact]
    public void ChestF5000Clusters()
    {
        var cols = new[] { "#3a3836", "#88542a", "#5d3616", "#341f0d", "#3a3836", "#9f7638" }.Select(H).ToList();
        var (rows, _) = PaletteMatch.Assign(cols, [0.548, 0.221, 0.136, 0.05, 0.039, 0.007], Samples, ChestHints);
        Assert.Equal(["metal_dark", "wood", "wood", "wood", "metal_dark", "brass"], rows);
    }

    [Fact]
    public void BarrelF5000Clusters()
    {
        var cols = new[] { "#6d4417", "#4a3011", "#2c2d2e", "#986027", "#30210c" }.Select(H).ToList();
        var (rows, _) = PaletteMatch.Assign(cols, [0.374, 0.263, 0.219, 0.097, 0.024], Samples, ChestHints);
        Assert.Equal(["wood", "wood", "metal_dark", "wood", "wood"], rows);
    }

    [Fact]
    public void OrangeHighlightIsWood()
    {
        var cols = new[] { "#653f16", "#b07233", "#2c2d2e", "#9e7638" }.Select(H).ToList();
        var (rows, _) = PaletteMatch.Assign(cols, [0.70, 0.052, 0.23, 0.005], Samples, ChestHints);
        Assert.Equal(["wood", "wood", "metal_dark", "brass"], rows);
    }

    [Fact]
    public void GoldWithNavyInlayCanUseBrassAcrossMostOfTheModel()
    {
        var colours = new[] { H("#b08a3a"), H("#191d4a") };
        var shares = new[] { 0.83, 0.17 };
        var hints = new[] { "brass", "cloth_navy" };
        var (ordinary, _) = PaletteMatch.Assign(colours, shares, Samples, hints);
        Assert.NotEqual("brass", ordinary[0]);
        var (trophy, _) = PaletteMatch.Assign(colours, shares, Samples, hints, largeAccents: true);
        Assert.Equal(["brass", "cloth_navy"], trophy);
        // No hint means the same choice, even with the feature enabled.
        Assert.Equal(PaletteMatch.Assign(colours, shares, Samples).Rows,
            PaletteMatch.Assign(colours, shares, Samples, largeAccents: true).Rows);
    }

    [Fact]
    public void AllGoldIdol()
    {
        var (rows, _) = PaletteMatch.Assign([H("#b08a3a"), H("#6a4c20")], [0.8, 0.2], Samples, ["brass"]);
        Assert.Equal(["brass", "brass"], rows);
    }

    [Fact]
    public void StoneAndMoss()
    {
        var (rows, _) = PaletteMatch.Assign([H("#8a8580"), H("#5b6030")], [0.85, 0.15], Samples, ["stone", "plant"]);
        Assert.Equal(["stone", "plant"], rows);
    }

    [Fact]
    public void HouseUClamp()
    {
        var (u, _) = PaletteMatch.UOnRow(H("#1a1010"), "wood", Samples);
        Assert.InRange(u, Samples.House["wood"].Lo, Samples.House["wood"].Hi);
    }

    [Fact]
    public void Grouping()
    {
        var (mat, rows) = PaletteMatch.Group(["wood", "wood", "metal_dark", "brass"], [0.45, 0.5, 0.3, 0.5], [0.3, 0.1, 0.58, 0.01], 6);
        Assert.Equal(mat[0], mat[1]);
        Assert.Equal(3, rows.Count);
        (mat, _) = PaletteMatch.Group(["wood", "wood"], [0.15, 0.8], [0.4, 0.4], 6);
        Assert.NotEqual(mat[0], mat[1]);
        (mat, rows) = PaletteMatch.Group(["wood", "metal_dark", "brass", "stone"], [0.5, 0.5, 0.5, 0.5], [0.5, 0.3, 0.1, 0.1], 2);
        Assert.Equal(2, rows.Count);
        Assert.Equal(1, mat.Max());
    }

    [Fact]
    public void EveryRowHasAGradientOnTheSharedPalette()
    {
        var palette = MeshConvert.Palette.Load(TestPaths.Palette);
        foreach (var row in Rows.Names)
            foreach (var u in new[] { 0.0, 0.3, 0.5, 0.7, 1.0 })
            {
                var g = Rows.GradientOf("any", row, u);
                Assert.NotNull(g);
                Assert.True(palette.Contains(g!), $"{row} u {u}: gradient {g} is not on the palette");
            }
        Assert.Equal("glow_ember", Rows.GradientOf("x", "glow_orange", 0.2));
        Assert.Equal("glow_fire", Rows.GradientOf("x", "glow_orange", 0.6));
        Assert.Equal("wood_pale", Rows.GradientOf("signpost", "wood", 0.5));
        Assert.Null(Rows.GradientOf("x", "no_such_row", 0.5));
    }

    // Without a rows file every gradient of the palette is a row of its own name.
    [Fact]
    public void APaletteIsItsOwnRows()
    {
        var rows = PaletteRows.OfPalette(MeshConvert.Palette.Load(TestPaths.Palette));
        Assert.Contains("wood_brown", rows.Names);
        Assert.Equal("wood_brown", rows.GradientOf("x", "wood_brown", 0.5));
        Assert.Equal(["wood_brown"], PaletteMatch.Assign([H("#6e4624")], [1], rows.Allowed(rows.Body)).Rows);
    }

    [Fact]
    public void LabRoundTrip()
    {
        foreach (var hex in new[] { "#000000", "#ffffff", "#5e3717", "#44413e", "#9f7638", "#2e5a60" })
            Assert.Equal(hex, Colour.LabToHex(Colour.HexToLab(hex)));
    }
}
