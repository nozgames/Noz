//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Glow (bloom) of what gives light: flames, lamps, portals, sparks. A level asks for it
//  (LevelEnvironment's Glow; 0, the default, is off and draws nothing more than before).
//
//  A bloom taken from the finished picture has only brightness to go by, so sunlit stone, clouds
//  and white banners glow as a flame does. This one is drawn from the lights themselves: a small
//  picture of the same view (480 x 270, 4x MSAA, whatever the window's size, with a depth of its
//  own) that holds only what shines, everything else drawn black so it hides what is behind it:
//
//      surfaces   everything Shapes3D draws between Begin and Render, by its vertex emission
//                 (glow3d): coals, lamp glass, portals' rims, eyes. Dark ones give nothing.
//      particles  the unlit emitters that add or are painted brighter than 1 (VfxSystem3D.DrawGlow):
//                 flames, embers, sparks. Smoke and lit dust give none.
//      foreground what is drawn after Foreground with a projection of its own, over the world (a
//                 first-person gun): it hides what is behind it and gives none itself.
//      foreground effects  a VfxWorld3D of its own drawn in that projection (a first-person gun's
//                 muzzle flash, ForegroundEffects): its particles that shine, as the world's,
//                 in front of the gun where they are and hidden by it where it is in front.
//
//  That picture is halved four times and added up again from the smallest (glow_blur3d), and the
//  sum goes over the 3D scene as one additive draw, before any UI (Composite). It is made before
//  the scene pass, from this frame's draws, so it needs no copy of the scene or its depth, is the
//  same at any sample count, and stays still as the camera moves: nothing crosses a threshold.
//
//  The sharp picture itself is left out of the sum, the finer steps count for less (StepShare) and
//  little of it goes on what shines: a flame keeps its shape and paint, and the light lies round it.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static class Glow3D
{
    public const string ShaderName = "glow3d";
    public const string BlurShaderName = "glow_blur3d";

    private const int Width = 480;
    private const int Height = 270;
    private const int Samples = 4;
    // What the glow's picture is drawn into, for those who declare pipelines for it (VfxWorld3D).
    internal static PipelineTarget SourceTarget => PipelineTarget.Of(TextureFormat.BGRA8, Samples, depth: true);
    private const int Steps = 4;
    private const int MaxDraws = 1024;
    private const int ForegroundDraws = 64;     // of MaxDraws, kept free for the foreground
    private const float Strength = 1.4f;        // a level's glow of 1
    private static readonly float[] StepShare = [0.15f, 0.45f, 0.8f];

    private struct Item
    {
        public RenderMesh Mesh;
        public int FirstIndex;
        public int IndexCount;
        public int PaletteRow;      // Shapes3D's joint palette row, -1 = a static mesh
        public bool Adds;           // an additive shape: hides nothing
        public bool Foreground;     // drawn with _foreground, not the world's
        public nuint Texture;
        public TextureFilter Filter;
        public float Shift;         // how far down the texture its colours lie (Shapes3D.Mesh)
        public float Glow;          // how much of its light it gives
        public Matrix4x4 Model;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlurParams
    {
        public Vector4 Step;        // xy: the source's texel, z: 0 halve, 1 widen and add, 2 onto the scene, w: strength
    }

    private static Shader? _shader, _blurShader;
    private static RenderTexture? _source;
    private static readonly RenderTexture?[] _down = new RenderTexture?[Steps];
    private static readonly RenderTexture?[] _up = new RenderTexture?[Steps - 1];
    private static RenderTexture? _soft;    // the last of them widened once more: what goes over the scene
    private static RenderMesh _mesh;
    private static Item[] _items = [];
    private static int _count;
    private static bool _ready;         // this frame's picture is made
    private static bool _inForeground;
    private static Matrix4x4 _foreground;
    private static int _gpuSection = -1;
    private static int _addSlot = -1;
    private static VfxWorld3D? _foregroundVfx;      // this frame's (ForegroundEffects), or none
    private static Shader? _foregroundVfxShader;
    private static VfxView3D _foregroundVfxView;
    private static float _foregroundVfxStrength = 1f;

    // Off: no level has it (comparisons).
    public static bool Enabled { get; set; } = true;
    // Between Begin and Render: Shapes3D's draws are kept.
    public static bool Recording => _recording && !LeaveOut;
    private static bool _recording;
    // What is drawn while this is set gives no glow, and hides none.
    public static bool LeaveOut { get; set; }
    public static bool IsInitialized => _shader != null && _mesh.Handle != nuint.Zero;
    public static int LastDraws { get; private set; }

    // After the graphics driver is up; the loaded shaders (not owned).
    public static void Init(Shader? shader, Shader? blurShader)
    {
        Shutdown();
        if (shader == null || blurShader == null) return;
        _shader = shader;
        _blurShader = blurShader;
        _addSlot = Shapes3D.FindTextureSlot(blurShader, "add_texture");
        _gpuSection = FrameProfiler.RegisterSection("glow");
        _items = new Item[MaxDraws];
        _source = RenderTexture.Create(Width, Height, Samples, TextureFormat.BGRA8, "Glow3D", depth: true);
        for (var i = 0; i < Steps; i++)
        {
            int w = Math.Max(Width >> (i + 1), 1), h = Math.Max(Height >> (i + 1), 1);
            _down[i] = RenderTexture.Create(w, h, 1, TextureFormat.BGRA8, "Glow3D down");
            if (i < Steps - 1) _up[i] = RenderTexture.Create(w, h, 1, TextureFormat.BGRA8, "Glow3D up");
        }
        _soft = RenderTexture.Create(Width / 2, Height / 2, 1, TextureFormat.RGBA16F, "Glow3D soft");
        var source = SourceTarget;
        Shapes3D.PrepareCasterPipelines(source);
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.None, source);
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.Additive, source, DepthMode.ReadOnly);
        Graphics.PreparePipeline<MeshVertex3D>(blurShader, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        Graphics.PreparePipeline<MeshVertex3D>(blurShader, BlendMode.None, PipelineTarget.Of(TextureFormat.RGBA16F));
        Graphics.PreparePipeline<MeshVertex3D>(blurShader, BlendMode.Additive, PipelineTarget.Scene);
        ReadOnlySpan<MeshVertex3D> vertices =
        [
            new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
        ];
        ReadOnlySpan<uint> indices = [0u, 1u, 2u];
        _mesh = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "Glow3D", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_mesh, vertices, indices);
    }

    public static void Shutdown()
    {
        _source?.Dispose();
        _soft?.Dispose();
        _source = _soft = null;
        for (var i = 0; i < Steps; i++)
        {
            _down[i]?.Dispose();
            _down[i] = null;
            if (i == Steps - 1) continue;
            _up[i]?.Dispose();
            _up[i] = null;
        }
        if (_mesh.Handle != nuint.Zero) Graphics.DestroyMesh(_mesh);
        _mesh = default;
        _shader = _blurShader = null;
        _recording = _ready = false;
        _count = 0;
    }

    // Each frame before the world's first draw, after Environment3D.Update.
    public static void Begin()
    {
        _ready = false;
        _count = 0;
        LastDraws = 0;
        _inForeground = false;
        _foregroundVfx = null;
        _foregroundVfxShader = null;
        _recording = Enabled && IsInitialized && Environment3D.IsActive && Environment3D.Current.Glow > 0f;
    }

    // After the world's last Shapes3D draw, before those drawn over it with a view projection of
    // their own, to Render: the same matrix as the scene's (its Graphics3D.DepthRange too), so
    // they hide here just what they hide there.
    public static void Foreground(in Matrix4x4 viewProjection)
    {
        if (!Recording) return;
        _inForeground = true;
        _foreground = viewProjection;
    }

    // After the world's VfxWorld3D.Draw of a foreground's own effects (drawn with the same matrix
    // as Foreground's): its particles that shine go into this frame's picture too, after the
    // world's, their alpha there times strength (how much of the world's glow they give, as
    // they're drawn far bigger, close to the eye). One world a frame (the last given); nothing is
    // kept past Render.
    public static void ForegroundEffects(VfxWorld3D world, Shader shader, in VfxView3D view, float strength = 1f)
    {
        if (!Recording) return;
        _foregroundVfxStrength = strength;
        _foregroundVfx = world;
        _foregroundVfxShader = shader;
        _foregroundVfxView = view;
    }

    internal static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, nuint texture = default, TextureFilter filter = TextureFilter.Linear, bool adds = false, float shift = 0f, float glow = 1f) =>
        Add(mesh, firstIndex, indexCount, model, -1, texture, filter, adds, shift, glow);

    internal static void AddSkinned(in RenderMesh mesh, int indexCount, in Matrix4x4 model, int paletteRow) =>
        Add(mesh, 0, indexCount, model, paletteRow, default, TextureFilter.Linear, false, 0f, 0f);

    private static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow, nuint texture, TextureFilter filter, bool adds, float shift, float glow)
    {
        if (!Recording || _count >= (_inForeground ? MaxDraws : MaxDraws - ForegroundDraws)) return;
        if (_inForeground && adds) return;
        _items[_count++] = new Item
        {
            Mesh = mesh, FirstIndex = firstIndex, IndexCount = indexCount, PaletteRow = paletteRow, Adds = adds, Foreground = _inForeground,
            Texture = texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, Filter = filter, Shift = shift, Glow = glow, Model = model,
        };
    }

    // After the world's draws, VfxSystem3D.Draw and the foreground's, outside any pass: this
    // frame's picture. Drawn in this order, whatever order they were added in: what only hides
    // (no colour: the clear's black stays, so it has to be there before the light behind it), the
    // surfaces, what adds, the particles.
    public static void Render(in VfxView3D view)
    {
        if (!_recording) return;
        _recording = false;
        Graphics.BeginPass(_source!, new Color(0f, 0f, 0f, 1f));
        Graphics.GpuMark(_gpuSection);
        Graphics.SetSortGroup(0);
        var viewProjection = view.ViewProjection;
        for (var pass = 0; pass < 3; pass++)
        {
            for (var i = 0; i < _count; i++)
            {
                ref readonly var item = ref _items[i];
                var hides = item.Foreground || item.PaletteRow >= 0;    // the foreground and characters
                if (pass != (hides ? 0 : item.Adds ? 2 : 1)) continue;
                using (Graphics.PushState())
                {
                    if (hides)
                    {
                        Graphics.SetColorWrite(false);
                        Shapes3D.DrawShadowCaster(new ShadowCaster
                        {
                            Mesh = item.Mesh, FirstIndex = item.FirstIndex, IndexCount = item.IndexCount, Model = item.Model, PaletteRow = item.PaletteRow,
                        }, item.Foreground ? _foreground : viewProjection);
                        continue;
                    }
                    Graphics.SetShader(_shader!);
                    Graphics.SetBlendMode(item.Adds ? BlendMode.Additive : BlendMode.None);
                    if (item.Adds) Graphics.SetDepthMode(DepthMode.ReadOnly);
                    Graphics.SetTexture(item.Texture);
                    Graphics.SetTextureFilter(item.Filter);
                    Graphics.SetDrawParameters(new Vector4(item.Shift, item.Glow, 0f, 0f));
                    Graphics.SetViewProjection(item.Model * viewProjection);
                    Graphics.SetMesh(item.Mesh);
                    Graphics.DrawElements(item.IndexCount, item.FirstIndex, (ushort)pass);
                }
            }
        }
        LastDraws = _count;
        _count = 0;
        VfxSystem3D.DrawGlow(view, 3);
        if (_foregroundVfx != null && _foregroundVfxShader != null)
            _foregroundVfx.DrawGlow(_foregroundVfxView, _foregroundVfxShader, 3, _foregroundVfxStrength);
        _foregroundVfx = null;
        _foregroundVfxShader = null;
        Graphics.EndPass();

        var from = _source!;
        for (var i = 0; i < Steps; i++)
        {
            Blur(from, _down[i]!, null);
            from = _down[i]!;
        }
        for (var i = Steps - 2; i >= 0; i--)
        {
            Blur(from, _up[i]!, _down[i], StepShare[i]);
            from = _up[i]!;
        }
        // The tent of the scene's draw, here at a small size: whole texels to each side of a linear read are the same
        // either way, but for each pixel of the picture they were nine reads. Floats, so that nothing is rounded.
        Blur(from, _soft!, from);
        _ready = true;
    }

    private static void Blur(RenderTexture from, RenderTexture to, RenderTexture? add, float share = 0f)
    {
        Graphics.BeginPass(to, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        using (Graphics.PushState())
        {
            Graphics.SetSortGroup(0);
            Graphics.SetShader(_blurShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Fill(from, add, add != null ? 1f : 0f, share, 0);
        }
        Graphics.EndPass();
    }

    private static void Fill(RenderTexture from, RenderTexture? add, float mode, float strength, ushort order)
    {
        Graphics.SetTexture(from.Handle);
        Graphics.SetTextureFilter(TextureFilter.Linear);
        if (_addSlot >= 0)
        {
            Graphics.SetTexture(add?.Handle ?? ((ITexture)Graphics.WhiteTexture).Handle, _addSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _addSlot);
        }
        Graphics.SetDrawParameters(new BlurParams { Step = new Vector4(1f / from.Width, 1f / from.Height, mode, strength) });
        Graphics.SetViewProjection(Matrix4x4.Identity);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(3, 0, order);
    }

    // In the scene pass, after everything 3D (order: past its last draws) and before the UI.
    public static void Composite(ushort order)
    {
        if (!_ready) return;
        _ready = false;
        Graphics.GpuMark(_gpuSection, order);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_blurShader!);
            Graphics.SetBlendMode(BlendMode.Additive);
            // Soften the self-mask too. The sharp 480px mask otherwise cuts the glow
            // a few scene pixels outside each bright silhouette, leaving a dark seam.
            Fill(_soft!, _down[1], 2f, Environment3D.Current.Glow * Strength, order);
        }
    }
}
