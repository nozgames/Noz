//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The 3D view's world, Blender's Material Preview "world": what lights Material Preview and what
//  shows behind the scene.
//
//    Studio       the built-in world (View3DWorld.Studio): no environment, so every lit shader
//                 draws with its own light (lit3d_textured's key light and hemisphere ambient:
//                 the mesh preview's look), no fog, no grade, nothing behind the scene but the
//                 view's background. Material Preview shows it unless the Scene World is on.
//    scene world  an editor's own world (View.World: the vfx editor's is the level named by
//                 editor.cfg `[vfx3d] preview_level`): a level's environment (LevelEnvironment:
//                 sky, sun, ambient, fog, grade), the sky drawn behind the scene (sky3d), shown
//                 in Material Preview when Blender's "Scene World" toggle is on (View.SceneWorld,
//                 off by default, saved per kind of editor like the shading).
//
//  Solid and Wireframe ignore worlds (ActiveWorld null). Editors light their Material draws with
//  the active world by BindWorld (DrawMaterial does), or read WorldConstants: the Environment3D
//  constants of the active world for this frame's camera (Studio's when there is none), built by
//  Begin (DrawBackground). An orthographic view takes them from its perspective twin (they only
//  read view depth from the projection, which an orthographic one doesn't carry) and draws the
//  sky as the twin sees it: every pixel looking the same way would paint it one colour.
//
//  The sky is a full-screen triangle on BackgroundLayer, below SceneLayer, without depth (the
//  sky3d shader neither tests nor writes it), so the scene, the grid and the overlays draw over
//  it as they do over the plain background.
//
//  The toolbar's Scene World toggle (SceneWorldToolbarItem) is a View3DToolbarItem an editor with
//  a World puts in its ToolbarRight, beside the shading modes.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ.Editor.Graphics3D;

public sealed class View3DWorld
{
    // Shown in the toolbar's Scene World tooltip and `view3d info`.
    public string Name = "";
    // What the lit shaders read (lighting3d.hlsli) and the sky draws: sky gradient, sun, ambient,
    // fog, grade. Point lights and cascaded sun shadows are scene content, not the world's: a
    // world lights with neither.
    public LevelEnvironment Environment;
    // Bumped by whoever changes Environment.
    public int Revision;

    // The built-in world: no environment (Enabled false), the lit shaders' own light.
    public static View3DWorld Studio { get; } = new() { Name = "Studio" };

    public bool IsStudio => ReferenceEquals(this, Studio);
}

public sealed partial class View3D
{
    // Behind the scene: the sky.
    public const ushort BackgroundLayer = SceneLayer - 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct SkyParams
    {
        public Matrix4x4 InverseViewProjection;
    }

    private Environment3DConstants _worldConstants = StudioConstants(Matrix4x4.Identity, Matrix4x4.Identity, Vector3.Zero);
    private View3DToolbarItem? _sceneWorldItem;

    // The editor's scene world (null: none, the toggle isn't offered).
    public View3DWorld? World { get; set; }

    // Blender's "Scene World": Material Preview shows World instead of Studio. Per kind of editor
    // (View3DOptions.ShadingKind), off until turned on, saved.
    public bool SceneWorld
    {
        get => Editor3DViewSettings.GetSceneWorld(Options.ShadingKind);
        set => Editor3DViewSettings.SetSceneWorld(Options.ShadingKind, value);
    }

    // The world Material Preview shows; null in Solid and Wireframe.
    public View3DWorld? ActiveWorld => Shading != View3DShading.Material ? null
        : SceneWorld && World != null ? World : View3DWorld.Studio;

    // The active world is a scene world (its sky behind the scene, its light on Material draws).
    public bool ShowsSceneWorld => ActiveWorld is { IsStudio: false };

    // This frame's Environment3D constants for ActiveWorld (Studio's when null).
    public ref readonly Environment3DConstants WorldConstants => ref _worldConstants;

    // The active world's constants for the draws recorded until the state is popped.
    public void BindWorld() => Graphics.OverrideUniform(Environment3D.UniformName, _worldConstants);

    // Begin's last step: this frame's world constants, then (a scene world only) its sky.
    internal void DrawBackground()
    {
        var camera = Camera;
        var world = ActiveWorld;
        _glossOf.Clear();
        if (world is { IsStudio: false })
        {
            Environment3D.Build(world.Environment, camera.ViewMatrix, camera.ProjectionMatrix, camera.Position, 0f, out _worldConstants);
            _worldConstants.Clusters.W = 0f;        // no point lights (and no shadows: Build leaves them out)
        }
        else
        {
            _worldConstants = StudioConstants(camera.ViewMatrix, camera.ProjectionMatrix, camera.Position);
            AddShine(ref _worldConstants);
        }

        if (world is not { IsStudio: false } || !world.Environment.Enabled) return;
        var shader = View3DShaders.Sky;
        var mesh = View3DShaders.FullScreenTriangle;
        if (shader == null || mesh.Handle == nuint.Zero) return;
        // Orthographic: the sky as the perspective twin sees it.
        var skyViewProjection = Orbit.Perspective ? ViewProjection
            : MeshWorkspaceProjection.Create(camera, Workspace.Camera.ViewMatrix, ViewRect, 0f, Orbit.ViewSize);
        if (!Matrix4x4.Invert(skyViewProjection, out var inverse)) return;
        var lights = View3DShaders.SkyLightSlot;
        using (Graphics.PushState())
        {
            BindWorld();
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetLayer(BackgroundLayer);
            if (lights >= 0)
            {
                Graphics.SetTexture(((ITexture)Graphics.WhiteTexture).Handle, lights);
                Graphics.SetTextureFilter(TextureFilter.Point, lights);
            }
            Graphics.SetDrawParameters(new SkyParams { InverseViewProjection = inverse });
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(mesh);
            Graphics.DrawElements(3);
            Graphics.SetCamera(Workspace.Camera);
        }
    }

    // No environment: the shaders' own light (what Material Preview always drew). Its direction and
    // colour are given too, for the palette's shine alone (AddShine): the shaders read them there,
    // w 0 says there is no environment.
    internal static readonly Vector3 StudioLight = new(-0.35f, -1f, -0.55f);        // lit3d_textured's default light
    internal static readonly Vector3 StudioLightColor = new(0.75f, 0.72f, 0.66f);
    internal static Environment3DConstants StudioConstants(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 camera)
    {
        var c = default(Environment3DConstants);
        c.Camera = new Vector4(camera, 0f);
        c.ClusterDepth = new Vector4(0f, 0f, 0f, 1f);
        c.ViewProjection = view * projection;
        c.SunDirection = new Vector4(Vector3.Normalize(StudioLight), 0f);
        c.SunColor = new Vector4(StudioLightColor, 0f);
        return c;
    }

    // Blender's Scene World toggle as a toolbar item, for an editor with a World to put in its
    // ToolbarRight (beside the shading modes). Pressed outside Material Preview it also turns
    // Material Preview on, where the world shows.
    public View3DToolbarItem SceneWorldToolbarItem => _sceneWorldItem ??= new(WidgetIds.SceneWorld, EditorAssets.Sprites.IconOpacity, "Scene World")
    {
        OnPress = ToggleSceneWorld,
        IsSelected = () => SceneWorld && World != null,
        Tooltip = "Scene World: Material Preview lit by the scene's world (its sky, sun, fog and grade), else Studio",
    };

    public void ToggleSceneWorld()
    {
        if (World == null) return;
        var on = !SceneWorld;
        SceneWorld = on;
        if (on && Shading != View3DShading.Material) SetShading(View3DShading.Material);
    }

    private static partial class WidgetIds
    {
        public static partial WidgetId SceneWorld { get; }
    }
}
