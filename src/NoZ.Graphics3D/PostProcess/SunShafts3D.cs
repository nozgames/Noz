//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The sun in the air: light that comes off the haze where the sun gets past a wall's top, a
//  bridge's edge or an arch, and none where it doesn't. A level asks for it (LevelEnvironment's
//  SunShafts; 0, the default, is off and draws nothing more than before).
//
//  The level doesn't move and neither does its sun, so most of the work is done once, from the
//  fixed shadow map (Shadows3D.Static.cs), and the frame's part is a fraction of a full screen:
//
//      volume   (sun_volume3d, when the fixed map is drawn) the map's focus as 256 x 256 columns
//               along the sun of 64 slices: how much of the sun gets to each part of the air.
//               Blurred over a column, so a march through it needs few steps and never sparkles.
//      depth    (every frame, before the scene) this frame's opaque draws between Begin and
//               Render, depth only, at the rays' size (320 x 180): where each ray ends.
//      shafts   (sun_shafts3d, every frame, before the scene) 320 x 180 rays of the camera, each in
//               16 stretches as far as what it meets: how much of each it crossed, and the sunny
//               share of that. The lit shaders add up the stretches up to their own surface
//               (lighting3d.hlsli env_sun_shafts) from the ratio of the two after the filter, so a
//               pixel beside a near edge counts only air its neighbouring rays really crossed:
//               never the inside of the wall in front as shade (that was a pale halo hugging every
//               silhouette against the far side, and shimmered as the edges moved over the rays).
//               It needs no copy of the scene's depth and no break in the scene pass.
//
//  A sunny stretch counts by the shade the ray went through before it (env_sun_shafts): shafts are
//  seen from shade or through it, and what is seen across open sunny ground keeps its contrast, the
//  characters there too. It gathers toward the sun, so looking away from it there is none,
//  and none of the cost a pixel. The sky takes none: beside a wall's edge it was a white halo. What moves casts none of it: the volume is the still scene's.
//
//  Without the fixed map (shadows off, `shadows static 0`, a level too large for one) there are none.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static class SunShafts3D
{
    public const string VolumeShaderName = "sun_volume3d";
    public const string ShaderName = "sun_shafts3d";

    // As the shaders have them.
    private const int VolumeSize = 256 * 4;
    private const int Rays = 320;
    private const int RayRows = 180;
    private const int Width = Rays * 4;         // four tiles of four stretches; the upper row lit, the lower crossed
    private const int Height = RayRows * 2;
    private const int MaxDraws = 2048;

    private struct Item
    {
        public RenderMesh Mesh;
        public int FirstIndex;
        public int IndexCount;
        public int PaletteRow;      // Shapes3D's joint palette row, -1 = a static mesh
        public Matrix4x4 Model;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VolumeParams
    {
        public Vector4 Source;      // xy: 1 / the shadow atlas's size, z: the focus tile's texels a side
        public Vector4 Depths;      // xy: the light's clip depth where the first slice starts and the last ends
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ShaftParams
    {
        public Matrix4x4 InverseViewProjection;
        public Matrix4x4 SunMatrix;
        public Vector4 Camera;      // xyz; w: how far they reach (m)
        public Vector4 Depths;
    }

    private static Shader? _volumeShader, _shader;
    private static RenderTexture? _volume, _target, _depth;
    private static Item[] _items = [];
    private static int _count;
    private static int _depthSlot = -1;
    private static RenderMesh _mesh;
    private static int _gpuSection = -1;
    private static int _drawnFor = -1;          // Shadows3D.StaticDraws when the volume was drawn
    private static int _drawnDevice = -1;
    private static Vector4 _depths;
    private static bool _active;

    // Off: no level has them (comparisons).
    public static bool Enabled { get; set; } = true;
    // This frame has them (Environment3D.Update).
    public static bool Active => _active;
    public static nuint Texture => _active ? _target?.Handle ?? nuint.Zero : nuint.Zero;
    public static bool IsInitialized => _shader != null && _mesh.Handle != nuint.Zero;
    public static int VolumeDraws { get; private set; }
    // Off: the rays end nowhere, as before they had a depth (comparisons: every silhouette against
    // the far side gets the halo back).
    public static bool RayDepth { get; set; } = true;
    // Between Begin and Render: Shapes3D's opaque draws are kept for the rays' depth.
    public static bool Recording { get; private set; }
    public static int LastDraws { get; private set; }
    public static int Dropped { get; private set; }

    // After the graphics driver is up; the loaded shaders (not owned).
    public static void Init(Shader? volumeShader, Shader? shader)
    {
        Shutdown();
        if (volumeShader == null || shader == null) return;
        _volumeShader = volumeShader;
        _shader = shader;
        _gpuSection = FrameProfiler.RegisterSection("shafts");
        _volume = RenderTexture.Create(VolumeSize, VolumeSize, 1, TextureFormat.BGRA8, "SunShafts3D volume");
        _target = RenderTexture.Create(Width, Height, 1, TextureFormat.BGRA8, "SunShafts3D");
        _depth = RenderTexture.Create(Rays, RayRows, 1, TextureFormat.Depth32F, "SunShafts3D depth");
        _depthSlot = Shapes3D.FindTextureSlot(shader, "shaft_depth");
        _items = new Item[MaxDraws];
        Graphics.PreparePipeline<MeshVertex3D>(volumeShader, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        ReadOnlySpan<MeshVertex3D> vertices =
        [
            new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
        ];
        ReadOnlySpan<uint> indices = [0u, 1u, 2u];
        _mesh = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "SunShafts3D", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_mesh, vertices, indices);
    }

    public static void Shutdown()
    {
        _volume?.Dispose();
        _target?.Dispose();
        _depth?.Dispose();
        _volume = _target = _depth = null;
        _count = 0;
        Recording = false;
        if (_mesh.Handle != nuint.Zero) Graphics.DestroyMesh(_mesh);
        _mesh = default;
        _volumeShader = _shader = null;
        _drawnFor = -1;
        _active = false;
    }

    // Environment3D.Update, after Shadows3D.Prepare: whether this frame has them, and their constants.
    internal static void Prepare(in LevelEnvironment e, bool environment, ref Environment3DConstants c)
    {
        _active = Enabled && environment && e.SunShafts > 0f && IsInitialized && Shadows3D.StaticActive && Shadows3D.Active;
        if (!_active) return;
        var sun = Vector3.Clamp(e.SunColor, Vector3.Zero, Vector3.One);
        c.Shafts = new Vector4(sun * e.SunShafts, MathF.Max(e.SunShaftDistance, 1f));
        var focus = MathF.Max(e.SunShaftFocus, 0.01f);
        c.ShaftsLook = new Vector4(HazePerMeter, Old ? -OldShadeMeters : ShadeMeters, focus, MathF.Pow(0.5f, focus));
    }

    // Each frame after Environment3D.Update, before the world's first draw: the opaque draws from
    // here to Render say where the rays end. A frame without it has rays that end nowhere (as
    // before: every edge against the far side gets a halo).
    public static void Begin()
    {
        _count = 0;
        Recording = _active && RayDepth && !Old;
    }

    // Shapes3D, while Recording: one opaque draw.
    internal static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow)
    {
        if (!Recording || indexCount <= 0 || mesh.Handle == nuint.Zero) return;
        if (_count >= MaxDraws)
        {
            Dropped++;
            return;
        }
        _items[_count++] = new Item { Mesh = mesh, FirstIndex = firstIndex, IndexCount = indexCount, PaletteRow = paletteRow, Model = model };
    }

    // Stops recording (Shapes3D.End: what is drawn after the world, a scope's view of it, is not the view's).
    public static void EndDraws() => Recording = false;

    private const float HazePerMeter = 0.12f;
    private const float OldShadeMeters = 3f;
    public const float DefaultShadeMeters = 3f;

    // The metres of shade a ray must go through before a sunny stretch shows half of it (squared:
    // thin shade shows little; lighting3d.hlsli shaft_seen).
    public static float ShadeMeters { get; set; } = DefaultShadeMeters;

    // As before 2026-12-20 (comparisons): rays that end nowhere and every metre of shade alike,
    // the pale rim hugging silhouettes against the sunny air beyond them.
    public static bool Old { get; set; }

    // Shadows3D.Render, once the fixed map is up to date: the volume when the map was drawn again,
    // then the frame's rays.
    internal static void Render()
    {
        var count = _count;
        Recording = false;
        _count = 0;
        if (!_active || _volume == null || _target == null || _depth == null) return;
        if (_drawnFor != Shadows3D.StaticDraws || _drawnDevice != Graphics.DeviceGeneration)
        {
            _drawnFor = Shadows3D.StaticDraws;
            _drawnDevice = Graphics.DeviceGeneration;
            VolumeDraws++;
            RenderVolume();
        }
        ref readonly var c = ref Environment3D.Constants;
        if (!Matrix4x4.Invert(c.ViewProjection, out var inverse)) return;
        RenderDepth(c.ViewProjection, count);
        Graphics.BeginPass(_target, Color.White);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader!);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(_volume.Handle);
            Graphics.SetTextureFilter(TextureFilter.Linear);
            if (_depthSlot >= 0)
            {
                Graphics.SetTexture(_depth.Handle, _depthSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _depthSlot);
            }
            Graphics.SetDrawParameters(new ShaftParams
            {
                InverseViewProjection = inverse,
                SunMatrix = Shadows3D.StaticTile(0).ViewProjection,
                Camera = new Vector4(c.Camera.X, c.Camera.Y, c.Camera.Z, c.Shafts.W),
                Depths = _depths,
            });
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_mesh);
            Graphics.GpuMark(_gpuSection);
            Graphics.DrawElements(3);
        }
        Graphics.EndPass();
    }

    // Where each ray ends: the recorded draws, depth only (none recorded: cleared, the rays end nowhere).
    private static void RenderDepth(in Matrix4x4 viewProjection, int count)
    {
        Graphics.BeginPass(_depth!, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        Graphics.SetSortGroup(0);
        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _items[i];
            Shapes3D.DrawShadowCaster(new ShadowCaster
            {
                Mesh = item.Mesh, FirstIndex = item.FirstIndex, IndexCount = item.IndexCount, Model = item.Model, PaletteRow = item.PaletteRow,
            }, viewProjection);
        }
        Graphics.EndPass();
        LastDraws = count;
    }

    private static void RenderVolume()
    {
        var (width, height, side) = Shadows3D.StaticAtlas;
        var (near, far) = Shadows3D.StaticFocusDepths();
        _depths = new Vector4(near, far, 0f, 0f);
        Graphics.BeginPass(_volume!, Color.White);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_volumeShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(Shadows3D.BaseTexture);
            Graphics.SetTextureFilter(TextureFilter.Point);
            Graphics.SetDrawParameters(new VolumeParams { Source = new Vector4(1f / width, 1f / height, side, 0f), Depths = _depths });
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_mesh);
            Graphics.GpuMark(_gpuSection);
            Graphics.DrawElements(3);
        }
        Graphics.EndPass();
    }
}
