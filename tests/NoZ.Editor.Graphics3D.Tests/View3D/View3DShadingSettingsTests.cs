//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D views' shading is kept per kind of editor (Blender's per viewport): the mesh views'
//  choice and the vfx editor's are separate, each with its own default, and the single shared
//  `view_3d shading` of older settings becomes the mesh views' choice.
//

using NoZ.Editor;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

[Collection(nameof(View3DShadingSettingsTests))]
public class View3DShadingSettingsTests
{
    private const string Vfx = "vfx";

    private static PropertySet Load(string text)
    {
        var props = PropertySet.Load(text) ?? new PropertySet();
        Editor3DViewSettings.LoadUserSettings(props);
        return props;
    }

    [Fact]
    public void AKindWithoutAChoiceShowsItsDefault()
    {
        Load("[view_3d]\nyaw = 0\n");
        Assert.Equal(View3DShading.Solid, Editor3DViewSettings.GetShading(Editor3DViewSettings.MeshShadingKind, View3DShading.Solid));
        Assert.Equal(View3DShading.Material, Editor3DViewSettings.GetShading(Vfx, View3DShading.Material));
    }

    [Fact]
    public void TheOldSharedShadingBecomesTheMeshViewsChoice()
    {
        Load("[view_3d]\nshading = wireframe\n");
        Assert.Equal(View3DShading.Wireframe, Editor3DViewSettings.GetShading(Editor3DViewSettings.MeshShadingKind, View3DShading.Solid));
        Assert.Equal(View3DShading.Material, Editor3DViewSettings.GetShading(Vfx, View3DShading.Material));
    }

    [Fact]
    public void APerKindChoiceWinsOverTheOldShared()
    {
        Load("[view_3d]\nshading = wireframe\nshading_mesh = material\n");
        Assert.Equal(View3DShading.Material, Editor3DViewSettings.GetShading(Editor3DViewSettings.MeshShadingKind, View3DShading.Solid));
    }

    [Fact]
    public void ChoicesAreKeptPerKindAndTheOldKeyIsDropped()
    {
        Load("[view_3d]\nshading = wireframe\n");
        Editor3DViewSettings.SetShading(Vfx, View3DShading.Solid);
        var saved = new PropertySet();
        saved.SetString("view_3d", "shading", "wireframe");
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.False(saved.HasKey("view_3d", "shading"));
        Assert.Equal("wireframe", saved.GetString("view_3d", "shading_mesh", ""));
        Assert.Equal("solid", saved.GetString("view_3d", "shading_vfx", ""));

        Editor3DViewSettings.ResetShading();
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.Equal(View3DShading.Wireframe, Editor3DViewSettings.GetShading(Editor3DViewSettings.MeshShadingKind, View3DShading.Solid));
        Assert.Equal(View3DShading.Solid, Editor3DViewSettings.GetShading(Vfx, View3DShading.Material));
    }

    [Fact]
    public void SceneWorldIsOffUntilTurnedOnAndKeptPerKind()
    {
        Load("[view_3d]\nyaw = 0\n");
        Assert.False(Editor3DViewSettings.GetSceneWorld(Vfx));
        Assert.False(Editor3DViewSettings.GetSceneWorld(Editor3DViewSettings.MeshShadingKind));

        Editor3DViewSettings.SetSceneWorld(Vfx, true);
        var saved = new PropertySet();
        saved.SetBool("view_3d", "scene_world_mesh", true);     // a stale key goes
        Editor3DViewSettings.SaveUserSettings(saved);
        Assert.True(saved.GetBool("view_3d", "scene_world_vfx", false));
        Assert.False(saved.HasKey("view_3d", "scene_world_mesh"));

        Editor3DViewSettings.ResetShading();
        Assert.False(Editor3DViewSettings.GetSceneWorld(Vfx));
        Editor3DViewSettings.LoadUserSettings(PropertySet.Load(saved.SaveToString())!);
        Assert.True(Editor3DViewSettings.GetSceneWorld(Vfx));
        Assert.False(Editor3DViewSettings.GetSceneWorld(Editor3DViewSettings.MeshShadingKind));
        Assert.Equal(View3DShading.Material, Editor3DViewSettings.GetShading(Vfx, View3DShading.Material));
    }

    [Fact]
    public void AnUnknownShadingIsIgnored()
    {
        Load("[view_3d]\nshading_mesh = shiny\nshading_vfx = 7\n");
        Assert.Equal(View3DShading.Solid, Editor3DViewSettings.GetShading(Editor3DViewSettings.MeshShadingKind, View3DShading.Solid));
        Assert.Equal(View3DShading.Material, Editor3DViewSettings.GetShading(Vfx, View3DShading.Material));
    }
}
