//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The shading buttons in the mesh editor's paint modes (MeshPaintViewButtons through
//  View3D.ShadingButtons): without a mode's meaning the buttons choose the shading as ever; in UV
//  paint Wireframe is a wire toggle and Solid / Material a two-way choice (tone or colour), every
//  way of pressing them (button, Shift+Z, the verb's press) the same; the edit modes' kept shading
//  is never touched and comes back on leaving; UV paint's choice and both modes' wire are kept in
//  the user's settings (across leaving and entering, and a restart); weight paint keeps only its
//  wire. The surface carries each corner's tone in its second UV, what the tone view draws, a
//  stroke's preview included.
//

using System.Numerics;
using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class MeshPaintViewTests
{
    private sealed class StubEditor(Document document) : DocumentEditor(document);

    private static readonly View3DOptions Edit = new() { EditMode = true, RememberView = true };

    private static View3D NewView() => new(new StubEditor(new FontDocument()), Edit);

    [Fact]
    public void WithoutAModesMeaningTheButtonsChooseTheShading()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        Assert.Null(view.ShadingButtons);
        Assert.True(view.PressShading(View3DShading.Material));
        Assert.Equal(View3DShading.Material, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Material));
        Assert.False(view.IsShadingLit(View3DShading.Wireframe));
        view.ToggleWireframe();
        Assert.Equal(View3DShading.Wireframe, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Wireframe));
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void InUVPaintWireframeIsAToggleAndSolidMaterialAChoice()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Wireframe);   // the edit modes' kept choice
        var paint = MeshPaintViewButtons.UVPaint();
        paint.Enter(view);

        // First entry: colour, no wire (today's look).
        Assert.Same(paint.Buttons, view.ShadingButtons);
        Assert.Equal(View3DShading.Material, view.Shading);
        Assert.False(view.IsShadingLit(View3DShading.Wireframe));
        Assert.False(view.IsShadingLit(View3DShading.Solid));
        Assert.True(view.IsShadingLit(View3DShading.Material));

        // Wireframe toggles the wire; the surface stays (the shading is not Wireframe).
        view.PressShading(View3DShading.Wireframe);
        Assert.True(paint.Wire);
        Assert.Equal(View3DShading.Material, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Wireframe));
        Assert.True(view.IsShadingLit(View3DShading.Material));

        // Solid: the tones, the wire kept; Material lit no more.
        view.PressShading(View3DShading.Solid);
        Assert.Equal(View3DShading.Solid, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Solid));
        Assert.False(view.IsShadingLit(View3DShading.Material));
        Assert.True(view.IsShadingLit(View3DShading.Wireframe));

        // Shift+Z is Wireframe's button: the wire off, the tones stay.
        view.ToggleWireframe();
        Assert.False(paint.Wire);
        Assert.Equal(View3DShading.Solid, view.Shading);

        // The edit modes' kept choice was never touched, and comes back on leaving.
        Assert.Equal(View3DShading.Wireframe, Editor3DViewSettings.GetShading(Edit.ShadingKind, View3DShading.Solid));
        paint.Leave();
        Assert.Null(view.ShadingButtons);
        Assert.Equal(View3DShading.Wireframe, view.Shading);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void TheTooltipsSayWhatTheButtonsDoInPaintMode()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        var paint = MeshPaintViewButtons.UVPaint();
        paint.Enter(view);
        Assert.Equal("Wire over the surface", view.ShadingButtons!.Tooltip!(View3DShading.Wireframe));
        Assert.StartsWith("Tone", view.ShadingButtons.Tooltip!(View3DShading.Solid));
        Assert.Equal("Colour", view.ShadingButtons.Tooltip!(View3DShading.Material));
        paint.Leave();
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void UVPaintsChoiceComesBackOnEnteringAgain()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Solid);
        var paint = MeshPaintViewButtons.UVPaint();
        paint.Enter(view);
        view.PressShading(View3DShading.Solid);
        view.PressShading(View3DShading.Wireframe);
        paint.Leave();
        Assert.Equal(View3DShading.Solid, view.Shading);
        view.SetShading(View3DShading.Material);    // chosen in select mode meanwhile

        // A new editor's buttons read the same settings.
        var again = MeshPaintViewButtons.UVPaint();
        Assert.True(again.Wire);
        Assert.Equal(View3DShading.Solid, again.Shown);
        again.Enter(view);
        Assert.Equal(View3DShading.Solid, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Wireframe));
        again.Leave();
        Assert.Equal(View3DShading.Material, view.Shading);
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void ChoicesMadeOutsideTheModeShowOnEntering()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        var paint = MeshPaintViewButtons.UVPaint();
        paint.SetShading(View3DShading.Solid);
        paint.Wire = true;
        Assert.Equal(View3DShading.Solid, view.Shading);       // the edit modes' default, untouched
        Assert.Null(view.ShadingButtons);
        paint.Enter(view);
        Assert.Equal(View3DShading.Solid, view.Shading);
        Assert.True(paint.IsLit(View3DShading.Wireframe));
        paint.Leave();
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void TheChoicesSurviveARestart()
    {
        Editor3DViewSettings.ResetShading();
        var paint = MeshPaintViewButtons.UVPaint();
        paint.SetShading(View3DShading.Solid);
        paint.Wire = true;
        MeshPaintViewButtons.WeightPaint().Wire = true;
        var saved = new PropertySet();
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.Equal("solid", saved.GetString("view_3d", "shading_mesh_paint", ""));
        Assert.True(saved.GetBool("view_3d", "wire_over_mesh_paint", false));
        Assert.True(saved.GetBool("view_3d", "wire_over_mesh_weight", false));

        Editor3DViewSettings.ResetShading();
        Assert.False(MeshPaintViewButtons.UVPaint().Wire);
        Assert.Equal(View3DShading.Material, MeshPaintViewButtons.UVPaint().Shown);
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.True(MeshPaintViewButtons.UVPaint().Wire);
        Assert.Equal(View3DShading.Solid, MeshPaintViewButtons.UVPaint().Shown);
        Assert.True(MeshPaintViewButtons.WeightPaint().Wire);

        // Turned off, the key goes on the next save.
        MeshPaintViewButtons.WeightPaint().Wire = false;
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.False(saved.HasKey("view_3d", "wire_over_mesh_weight"));
        Editor3DViewSettings.ResetShading();
    }

    [Fact]
    public void WeightPaintKeepsOnlyItsWire()
    {
        Editor3DViewSettings.ResetShading();
        var view = NewView();
        view.SetShading(View3DShading.Material);
        var weight = MeshPaintViewButtons.WeightPaint();
        weight.Enter(view);
        Assert.Equal(View3DShading.Solid, view.Shading);
        view.PressShading(View3DShading.Material);
        Assert.Equal(View3DShading.Material, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Material));
        view.PressShading(View3DShading.Wireframe);
        Assert.True(weight.Wire);
        Assert.Equal(View3DShading.Material, view.Shading);
        weight.Leave();
        Assert.Equal(View3DShading.Material, view.Shading);

        // Entering again: Solid as always, the wire as left; UV paint's wire is its own.
        weight.Enter(view);
        Assert.Equal(View3DShading.Solid, view.Shading);
        Assert.True(view.IsShadingLit(View3DShading.Wireframe));
        Assert.False(MeshPaintViewButtons.UVPaint().Wire);
        Assert.False(Editor3DViewSettings.TryGetShading(Editor3DViewSettings.MeshWeightShadingKind, out _));
        weight.Leave();
        Editor3DViewSettings.ResetShading();
    }

    // One quad on stone_grey, its corners at 0.1, 0.4, 0.8 and 0.25.
    private static MeshFile Quad() => MeshFile.Parse(
        "version 1\npalette palette\nvertices {\n    v 0 0 0\n    v 1 0 0\n    v 1 1 0\n    v 0 1 0\n}\nfaces {\n" +
        "    f 0 1 2 3 gradient=stone_grey {\n        tone 0.1 0.4 0.8 0.25\n    }\n}\n", "quad.mesh");

    [Fact]
    public void TheSurfaceCarriesEachCornersToneForTheToneView()
    {
        var source = Quad();
        Assert.Equal(0.4f, source.Faces.First().CornerTone(1), 3);
        using var surface = new MeshEditSurface(upload: false);
        var selection = new MeshSelection(MeshTopology.Build(source));
        surface.Prepare(source, selection, 0, "quad");
        var first = surface.FaceFirstCorner(0);
        float[] tones = [0.1f, 0.4f, 0.8f, 0.25f];
        for (var k = 0; k < 4; k++) Assert.Equal(tones[k], surface.CornerTone(first + k), 4);

        // A stroke's preview: the tone the view shows changes with the UV, before the commit.
        surface.SetCornerTone(0, 2, 0.6f);
        surface.Prepare(source, selection, 0, "quad");
        Assert.Equal(0.6f, surface.CornerTone(first + 2), 4);

        // Posed (a preview's positions): the tones stay.
        surface.SetPositions(source.Vertices.Select(p => p + new Vector3(0, 0.1f, 0)).ToArray());
        surface.Prepare(source, selection, 0, "quad");
        Assert.Equal(0.6f, surface.CornerTone(first + 2), 4);
        Assert.Equal(0.25f, surface.CornerTone(first + 3), 4);
    }
}
