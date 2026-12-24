//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Blender's X-ray in the 3D views: Solid's state per kind of editor, Blender's factory default
//  until changed, saved and read back; Wireframe is always X-ray at alpha 0 (an older file's
//  Wireframe keys are skipped). The rules pick the drawing and the picking path from that state
//  and the shading shown.
//

using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DXRayTests
{
    private const string Mesh = Editor3DViewSettings.MeshShadingKind;
    private const string Vfx = "vfx";

    private static void Load(string text) =>
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(text) ?? new PropertySet());

    [Fact]
    public void DefaultsAreBlendersFactoryStartup()
    {
        Load("[view_3d]\nyaw = 0\n");
        Assert.Equal(new View3DXRay(false, 0.5f), Editor3DViewSettings.GetXRay(Mesh));
        Assert.Equal(new View3DXRay(true, 0f), Editor3DViewSettings.WireframeXRay);
        // Material Preview has none of its own: Solid's; Wireframe its fixed one.
        var solid = Editor3DViewSettings.GetXRay(Mesh);
        Assert.Equal(solid, View3DXRayRules.State(solid, View3DShading.Material));
        Assert.Equal(Editor3DViewSettings.WireframeXRay, View3DXRayRules.State(solid, View3DShading.Wireframe));
    }

    [Fact]
    public void WireframeIsAlwaysXRay()
    {
        var off = new View3DXRay(false, 0.5f);
        // Whatever Solid's state, whether or not the view offers the button.
        Assert.True(View3DXRayRules.Flag(off, false, View3DShading.Wireframe));
        Assert.True(View3DXRayRules.Active(off, false, View3DShading.Wireframe));
        Assert.Equal(View3DPickPath.Projected, View3DXRayRules.PickPath(off, false, View3DShading.Wireframe, canSelectOnGpu: true));
        // The button is greyed out there (shown on).
        Assert.False(View3DXRayRules.Available(true, false, View3DShading.Wireframe));
        Assert.False(View3DXRayRules.Available(true, true, View3DShading.Wireframe));
    }

    [Fact]
    public void OldWireframeKeysAreSkippedAndDropped()
    {
        Load("[view_3d]\nxray_wireframe_mesh = false\nxray_alpha_wireframe_mesh = 0.7\nxray_mesh = true\n");
        Assert.Equal(new View3DXRay(true, 0.5f), Editor3DViewSettings.GetXRay(Mesh));
        Assert.False(Editor3DViewSettings.TryGetXRay("wireframe_mesh", out _));
        Assert.False(Editor3DViewSettings.TryGetXRay("wireframe", out _));
        var saved = new PropertySet();
        saved.SetBool("view_3d", "xray_wireframe_mesh", false);
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.False(saved.HasKey("view_3d", "xray_wireframe_mesh"));
    }

    [Fact]
    public void StatesAreKeptPerKindAndSurviveASave()
    {
        Load("[view_3d]\nyaw = 0\n");
        Editor3DViewSettings.SetXRay(Mesh, new View3DXRay(true, 0.3f));
        var saved = new PropertySet();
        saved.SetBool("view_3d", "xray_stale", true);       // a key of a kind no longer set goes
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.False(saved.HasKey("view_3d", "xray_stale"));
        Assert.True(saved.GetBool("view_3d", "xray_mesh", false));
        Assert.Equal(0.3f, saved.GetFloat("view_3d", "xray_alpha_mesh", 0f), 3);
        Assert.False(saved.HasKey("view_3d", "xray_vfx"));

        Editor3DViewSettings.ResetShading();
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.Equal(new View3DXRay(true, 0.3f), Editor3DViewSettings.GetXRay(Mesh));
        Assert.Equal(new View3DXRay(false, 0.5f), Editor3DViewSettings.GetXRay(Vfx));
    }

    [Fact]
    public void AlphaIsClampedAndABadOneIgnored()
    {
        Load("[view_3d]\nxray_mesh = true\nxray_alpha_mesh = 7\nxray_alpha_vfx = nan\n");
        Assert.Equal(new View3DXRay(true, 1f), Editor3DViewSettings.GetXRay(Mesh));
        Assert.InRange(Editor3DViewSettings.GetXRay(Vfx).Alpha, 0f, 1f);
    }

    [Fact]
    public void PickingReachesThroughOnlyWithTheXRayFlag()
    {
        var off = new View3DXRay(false, 0.5f);
        var on = new View3DXRay(true, 0.5f);
        var opaque = new View3DXRay(true, 1f);
        const View3DShading Solid = View3DShading.Solid;
        Assert.Equal(View3DPickPath.GpuPass, View3DXRayRules.PickPath(off, true, Solid, true));
        Assert.Equal(View3DPickPath.Projected, View3DXRayRules.PickPath(on, true, Solid, true));
        // Blender's edit mode: the flag, whatever the alpha.
        Assert.Equal(View3DPickPath.Projected, View3DXRayRules.PickPath(opaque, true, Solid, true));
        // A view without X-ray never reaches through (but in Wireframe); without the selection
        // shaders, projected.
        Assert.Equal(View3DPickPath.GpuPass, View3DXRayRules.PickPath(on, false, Solid, true));
        Assert.Equal(View3DPickPath.Projected, View3DXRayRules.PickPath(off, true, Solid, false));
    }

    [Fact]
    public void SurfacesSeeThroughInSolidBelowFullAlphaAndInWireframe()
    {
        var on = new View3DXRay(true, 0.5f);
        Assert.True(View3DXRayRules.Active(on, true, View3DShading.Solid));
        Assert.True(View3DXRayRules.Active(on, true, View3DShading.Wireframe));
        Assert.False(View3DXRayRules.Active(on, true, View3DShading.Material));
        Assert.False(View3DXRayRules.Active(new View3DXRay(true, 1f), true, View3DShading.Solid));
        Assert.False(View3DXRayRules.Active(on, false, View3DShading.Solid));
    }

    [Fact]
    public void TheButtonIsLiveInSolidAndInMaterialPreviewInEditMode()
    {
        Assert.True(View3DXRayRules.Available(true, false, View3DShading.Solid));
        Assert.False(View3DXRayRules.Available(true, false, View3DShading.Material));
        Assert.True(View3DXRayRules.Available(true, true, View3DShading.Material));
        Assert.False(View3DXRayRules.Available(false, true, View3DShading.Solid));
    }
}
