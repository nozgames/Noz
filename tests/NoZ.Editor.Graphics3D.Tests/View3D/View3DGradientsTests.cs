//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Gradient shading (View3D.Gradients.cs): the palette's flat twin has every texel of a gradient's
//  slot at its tone 0.5 colour and leaves the unused slots as they are; the choice is one for every
//  mesh view, kept in the user's settings; the button is live in Material Preview alone, and the
//  paint modes show the gradients whatever the choice, which comes back on leaving them.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DGradientsTests
{
    private sealed class StubEditor(Document document) : DocumentEditor(document);

    private static View3D NewView(bool gradients = true) =>
        new(new StubEditor(new FontDocument()), new View3DOptions { EditMode = true, Gradients = gradients });

    // Slots 0 and 5 (the second row's second column) of a 512 px palette; three stops, and a
    // middle that is no stop.
    private static MeshPalette Palette()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".palette");
        File.WriteAllText(path,
            "version 2\nsize 512\ngradient_size 256 8\nfilter linear\n\n" +
            "gradient 0 stone\n    role walls\n    stop 0 #202028\n    stop 0.5 #a0a1a6\n    stop 1 #f0f0e8\n" +
            "gradient 5 moss\n    role moss\n    stop 0 #102010\n    stop 1 #80c060\n");
        try
        {
            Assert.True(MeshPaletteDocument.IsGradientFile(path));
            return MeshPalette.Load(path, "palette");
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheFlatTwinFillsEachGradientsSlotWithItsMiddleColour()
    {
        var palette = Palette();
        var flat = palette.FlatPixels();
        Assert.Equal(512 * 512, flat.Length);
        var stone = new Color32(0xa0, 0xa1, 0xa6);
        var moss = MeshPaletteDocument.SampleGradient([new(0f, new Color32(0x10, 0x20, 0x10)), new(1f, new Color32(0x80, 0xc0, 0x60))], 0.5f);
        Assert.NotEqual(MeshPaletteDocument.UnusedColor, moss);
        for (var y = 0; y < 512; y++)
        for (var x = 0; x < 512; x++)
        {
            var slot = y / MeshPaletteDocument.GradientHeight * 2 + x / MeshPaletteDocument.DefaultGradientWidth;
            var want = slot switch
            {
                0 => stone,
                5 => moss,
                // As the palette's own texture has them.
                _ => palette.SampleTexel(new Vector2((x + 0.5f) / 512, (y + 0.5f) / 512)),
            };
            if (flat[y * 512 + x] != want) Assert.Fail($"texel {x} {y} (slot {slot}): {flat[y * 512 + x]}, expected {want}");
        }
        Assert.Equal(MeshPaletteDocument.UnusedColor, flat[^1]);
    }

    // Any tone of a gradient in the twin is what its middle is in the palette's own texture.
    [Fact]
    public void EveryToneReadsAsToneAHalf()
    {
        var palette = Palette();
        var flat = palette.FlatPixels();
        foreach (var gradient in new[] { "stone", "moss" })
        {
            Assert.True(palette.TryGetUv(gradient, 0.5f, out var middle));
            var want = palette.SampleTexel(middle);
            foreach (var tone in new[] { 0f, 0.13f, 0.5f, 0.77f, 1f })
            {
                Assert.True(palette.TryGetUv(gradient, tone, out var uv));
                var have = flat[(int)(uv.Y * 512) * 512 + (int)(uv.X * 512)];
                // The texel beside the middle is a 500th of the gradient off it.
                Assert.InRange(Math.Abs(have.R - want.R), 0, 1);
                Assert.InRange(Math.Abs(have.G - want.G), 0, 1);
                Assert.InRange(Math.Abs(have.B - want.B), 0, 1);
            }
        }
    }

    [Fact]
    public void APaletteOfCellsHasNoTwin()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".palette");
        File.WriteAllText(path, "version 1\nsize 512\n");
        try { Assert.False(MeshPaletteDocument.IsGradientFile(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TheButtonIsLiveInMaterialPreviewAlone()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Material);
        Assert.True(view.GradientsAvailable);
        Assert.False(view.FlatColors);
        Assert.True(view.ToggleGradients());
        Assert.True(view.FlatColors);
        Assert.False(Editor3DViewSettings.GradientShading);

        // Greyed out, a press leaves the choice.
        foreach (var shading in new[] { View3DShading.Solid, View3DShading.Wireframe })
        {
            view.SetShading(shading);
            Assert.False(view.GradientsAvailable);
            Assert.False(view.ToggleGradients());
            Assert.False(view.SetGradients(true));
            Assert.False(Editor3DViewSettings.GradientShading);
        }
        view.SetShading(View3DShading.Material);
        Assert.True(view.ToggleGradients());
        Assert.False(view.FlatColors);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void ThePaintModesShowTheGradientsWhateverTheChoice()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Material);
        Assert.True(view.SetGradients(false));
        foreach (var paint in new[] { MeshPaintViewButtons.UVPaint(), MeshPaintViewButtons.WeightPaint() })
        {
            paint.Enter(view);
            foreach (var shading in new[] { View3DShading.Material, View3DShading.Solid })
            {
                view.PressShading(shading);
                Assert.False(view.FlatColors);
                Assert.False(view.GradientsAvailable);
                Assert.False(view.ToggleGradients());
            }
            paint.Leave();
            // The choice is back.
            Assert.True(view.GradientsAvailable);
            Assert.True(view.FlatColors);
        }
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void OneChoiceForEveryMeshViewAndNoneForAViewWithoutIt()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Material);
        Assert.True(view.SetGradients(false));
        Assert.True(NewView().FlatColors);
        var level = NewView(gradients: false);
        Assert.False(level.FlatColors);
        Assert.False(level.GradientsAvailable);
        Assert.False(level.SetGradients(true));
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void TheChoiceSurvivesARestart()
    {
        Editor3DViewSettings.ResetShading();
        Assert.True(Editor3DViewSettings.GradientShading);
        Editor3DViewSettings.GradientShading = false;
        var saved = new PropertySet();
        Editor3DViewSettings.SaveUserSettings(saved);
        Editor3DViewSettings.ResetShading();
        Assert.True(Editor3DViewSettings.GradientShading);
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.False(Editor3DViewSettings.GradientShading);
        // A file from before it: on.
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load("[view_3d]\nyaw = 0\n")!);
        Assert.True(Editor3DViewSettings.GradientShading);
        Editor3DViewSettings.ResetShading();
    }
}
