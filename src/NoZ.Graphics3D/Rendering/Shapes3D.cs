//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Immediate 3D shapes drawn with the flat lit "lit3d" shader: colored boxes, debug lines
//  (unlit, depth tested) and lit Mesh assets; textured Mesh assets use "lit3d_textured"
//  (assets/graphics3d/shader). All geometry submitted in a frame goes into one
//  preallocated dynamic mesh that is uploaded once per End; nothing allocates per frame.
//
//  Frame use (between Graphics.BeginFrame and EndFrame, e.g. in IApplication.Update):
//      Shapes3D.Begin(viewProjection);
//      Shapes3D.Box(min, max, color); Shapes3D.Line(a, b, color); ...
//      Shapes3D.End();   // submits, then restores the 2D camera that was set before Begin
//  What stands still needs no building in every frame: Shapes3D.Keep once, Shapes3D.Draw in each (KeptShapes3D).
//
//  The shader (lit3d.hlsl) lives with the core engine shaders in assets/engine/shader so
//  every project that imports engine assets has it.
//
//  Depth: the shader tests and writes depth. The D3D12 scene pass has a depth buffer; a
//  render texture pass needs one (RenderTexture with depth / SceneStyle.Depth).
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("NoZ.Editor.Graphics3D.Tests")]

namespace NoZ;

// Mirrored field for field by the lit shaders' cbuffer globals after its 80-byte header (lit3d,
// lit3d_textured, lit3d_skinned and their .metal twins): a field added here goes into each of
// them that reads past it (lit3d_skinned always: its skin row comes after the whole struct).
// Lit3DParamsLayoutTests checks the offsets.
[StructLayout(LayoutKind.Sequential)]
public struct Lit3DParams
{
    public Matrix4x4 NormalToWorld;
    public Matrix4x4 Model;
    public Vector4 LightDirection;  // xyz: direction the light travels (normalized); w: grid strength 0..1 (env_grid in lighting3d.hlsli)
    public Vector4 LightColor;      // rgb; w: rim of this draw (0 none, 1 the environment's; Shapes3D.Rim)
    public Vector4 Ambient;         // rgb: sky ambient; a: ground ambient scale 0..1
    public Vector4 Tint;            // lit3d_textured: rgb tint color; a: tint amount 0..1; a level's: LevelUpper
    public Vector4 Flash;           // lit3d_textured / lit3d_skinned: rgb flash color; a: amount 0..1 (Shapes3D.Flash)
    public Vector4 Dissolve;        // lit3d_textured / lit3d_skinned (Shapes3D.Dissolve): x amount 0..1 (0 off), y edge width, z noise cells per object unit, w gradient share
    public Vector4 DissolveAxis;    // xyz: object-space gradient axis (per object unit), w: offset; the gradient is saturate(dot(p, xyz) + w), cut first where low
    public Vector4 DissolveColor;   // rgb: the burning edge's colour (may pass 1); a: char band width ahead of the edge
    public Vector4 Surface;         // lit3d: x 1 = a mesh asset or a level (DrawMesh), drawn opaque: the vertex colour's alpha is not read; 0 = that alpha blends (the immediate shapes); y with x 1: metres between a level's strong grid lines (LevelEnvironment.GridMajor; 0 = the plain grid); z 1 = a level's own light textures (BakedLight3D), w their scale. lit3d_textured, lit3d_skinned: y the shade reach (m, Shapes3D.ShadeReach), z the texture's gloss (Shapes3D.Gloss), w the shift of its v
    public Vector4 ProbeXp;         // the level's baked light where the draw stands (BakedLight3D.Apply): rgb from +X, w 1 = there is any (0: the environment's ambient)
    public Vector4 ProbeXn;         // ... from -X, and so on
    public Vector4 ProbeYp;
    public Vector4 ProbeYn;
    public Vector4 ProbeZp;
    public Vector4 ProbeZn;
    public Vector4 ProbeLamps;      // how much of each lamp channel gets there (Light3D.Channel)
}

public readonly record struct LevelGloss(float Strength, Vector3 Floor, Vector3 Level, Vector3 Above, float Gleam, Vector3 LampA, Vector3 LampB, Vector3 LampLight);

// lit3d_textured: Lit3DParams then the palette's materials (Shapes3D.Shine), after the whole of it
// so that every field before keeps its place.
[StructLayout(LayoutKind.Sequential)]
public struct TexturedLit3DParams
{
    public Lit3DParams Lit;
    public Vector4 Shine;           // xyz the world point the draw's view and lamps are taken from, w its strength (0: no materials; Materials3D)
    public Vector4 RimFrom;         // xyz the world point the rim takes the way to the camera from, w 1; 0: each pixel its own (Shapes3D.RimEven)
}

// A dissolve on the textured and skinned draws submitted after it is set (Shapes3D.Dissolve):
// every pixel whose object-space value (value noise, mixed with a gradient along Axis) is under
// the threshold is cut; the Edge just ahead of the cut glows EdgeColor, and a Char band ahead of
// that darkens. Object space is the mesh's own (a skinned mesh's bind pose), so the pattern
// sticks to the body as it moves.
public struct Dissolve3D
{
    public float Amount;            // 0 none .. 1 all gone
    public float Edge;              // glowing band, in the value's 0..1 units
    public float NoiseScale;        // noise cells per object-space unit
    public float Gradient;          // share 0..1 of the gradient in the value (the rest noise)
    public Vector3 Axis;            // object-space gradient axis, per unit (length 1 / the mesh's extent along it)
    public float AxisOffset;
    public Vector3 EdgeColor;       // may pass 1 (it glows)
    public float Char;              // darkened band ahead of the edge, value units
}

// The light every lit draw gets (Shapes3D.Lighting): saved and restored around a draw that
// wants its own, such as a first-person view model.
public struct Lit3DLighting
{
    public Vector4 LightDirection;  // xyz: direction the light travels; w: grid strength
    public Vector4 LightColor;      // rgb; w: rim (Shapes3D.Rim)
    public Vector4 Ambient;         // rgb: sky ambient; a: ground ambient scale
}

// lit3d_skinned: Lit3DParams then the draw's joint palette row.
[StructLayout(LayoutKind.Sequential)]
public struct SkinnedLit3DParams
{
    public Lit3DParams Lit;
    public Vector4 Skin;            // x: joint palette row; y: 1 = the normals turn by their own weights (Shapes3D.IslandWeights)
    public Vector4 Shine;           // the palette's materials, as TexturedLit3DParams.Shine
    public Vector4 RimFrom;         // as TexturedLit3DParams.RimFrom
}

public static unsafe class Shapes3D
{
    public const string ShaderName = "lit3d";

    // Off, a mesh whose planes have weights of their own (SkinnedMesh.HasNormalWeights) is drawn as if it had none: to
    // see the two beside each other in a running game. Other meshes it doesn't touch.
    public static bool IslandWeights = true;

    private const int DefaultMaxVertices = 65536;
    private const int DefaultMaxIndices = 98304;

    private static MeshVertex3D* _vertices;
    private static uint* _indices;
    private static int _maxVertices;
    private static int _maxIndices;
    private static int _vertexCount;
    private static int _indexCount;
    private static int _uploadedIndexCount;
    private static int _uploadedVertexCount;
    private static long _frame = -1;

    private static RenderMesh _mesh;
    internal static nuint BatchMeshHandle => _mesh.Handle;     // the batches' shared mesh (Shadows3D merges its ranges)
    private static Shader? _shader;
    private static Shader? _texturedShader;
    private static Shader? _skinnedShader;
    // The dissolve variants (lit3d_textured_dissolve, lit3d_skinned_dissolve): drawn with only
    // while a dissolve is set (Shapes3D.Dissolve). The base shaders have no clip, so the world
    // keeps early depth testing / hidden surface removal; without a variant a dissolving draw
    // uses the base shader and shows whole.
    private static Shader? _texturedDissolveShader;
    private static Shader? _skinnedDissolveShader;
    private static bool _ownsShader;

    // Texture slot of each shader's light_data (lighting3d.hlsli), -1 without one.
    private static int _shaderLightSlot = -1;
    private static int _texturedLightSlot = -1;
    private static int _skinnedLightSlot = -1;
    private static int _texturedDissolveLightSlot = -1;
    private static int _skinnedDissolveLightSlot = -1;
    // Where each shader takes the sun's shadows.
    private static ShadowSlots _shaderShadows = ShadowSlots.None, _texturedShadows = ShadowSlots.None, _skinnedShadows = ShadowSlots.None;
    private static ShadowSlots _texturedDissolveShadows = ShadowSlots.None, _skinnedDissolveShadows = ShadowSlots.None;
    private static int _shaderShaftsSlot = -1;
    private static int _texturedShaftsSlot = -1;
    private static int _skinnedShaftsSlot = -1;
    private static int _texturedDissolveShaftsSlot = -1;
    private static int _skinnedDissolveShaftsSlot = -1;
    // Each shader's ssao_texture (lighting3d.hlsli env_ssao, Ssao3D), -1 without one.
    private static int _shaderSsaoSlot = -1;
    private static int _texturedSsaoSlot = -1;
    private static int _skinnedSsaoSlot = -1;
    private static int _texturedDissolveSsaoSlot = -1;
    private static int _skinnedDissolveSsaoSlot = -1;

    // lit3d's slots for a level's light textures (Level3D.Baked), -1 without them.
    private static int _shaderBakedLightSlot = -1;
    private static int _shaderBakedLampsSlot = -1;

    // Joint palette for skinned draws: one RGBA32F row per draw in a frame, three texels per
    // joint (lit3d_skinned.hlsl). Rows are written as draws are submitted, into a CPU copy of
    // the frame's palette, so every draw of a frame keeps its own row; End sends the rows
    // written since the last End as one region (one copy and one pair of barriers instead of
    // one per draw).
    public const int MaxSkinnedDrawsPerFrame = 128;
    private const int PaletteTexelsPerJoint = 3;
    private const int PaletteWidth = global::NoZ.SkinnedMesh.MaxJoints * PaletteTexelsPerJoint;
    private const int PaletteSlot = 2;
    private static nuint _palette;
    private static Vector4* _paletteRows;       // MaxSkinnedDrawsPerFrame rows of PaletteWidth texels
    private static int _paletteRowsUsed;
    private static int _paletteRowsUploaded;
    private static int _palettePendingTexels;   // the widest row not yet sent
    private static bool _paletteWarned;
    // The palette texture and the row the last SkinnedMesh call posed its mesh with, -1 when it
    // drew nothing: a second surface on the same body reads it again (Shells3D).
    internal static nuint PaletteTexture => _palette;
    public static int LastPaletteRow { get; private set; } = -1;
    private static int _rigidRow = -1;

    // A palette row whose joint 0 stands still (the identity), for a static mesh drawn with a
    // skinned shader (Shells3D): written once in a frame, the first time it is asked for. -1
    // when the frame's rows are used up.
    internal static int RigidPaletteRow()
    {
        if (_rigidRow >= 0)
            return _rigidRow;
        if (!_active || _paletteRows == null || _paletteRowsUsed >= MaxSkinnedDrawsPerFrame)
            return -1;
        _rigidRow = _paletteRowsUsed++;
        var row = _paletteRows + _rigidRow * PaletteWidth;
        row[0] = Vector4.UnitX;
        row[1] = Vector4.UnitY;
        row[2] = Vector4.UnitZ;
        _palettePendingTexels = Math.Max(_palettePendingTexels, PaletteTexelsPerJoint);
        return _rigidRow;
    }

    private static bool _active;
    private static int _batchFirstIndex;
    private static Matrix4x4 _viewProjection;
    private static Camera? _savedCamera;
    private static Lit3DParams _params;
    private static Vector4 _shine;     // Shine: the textured and skinned draws' materials
    private static BlendMode _blend = BlendMode.None;
    private static bool _strips;        // what is added since the last flush is SoftStrips: no depth written
    private static bool _overflowWarned;

    public static bool IsInitialized => _vertices != null;

    // While on, opaque draws (meshes, skinned meshes, boxes) are also sun shadow casters
    // (Shadows3D): the client turns it on around the world and off for effects and the view
    // model. Nothing is recorded while there are no shadows this frame.
    public static bool CastShadows { get; set; }

    // Meshes cast their shadow and are not drawn themselves: what the eye is inside of.
    public static bool CastOnly { get; set; }
    public static Shader? Shader => _shader;
    public static Shader? TexturedShader => _texturedShader;

    // The greybox grid on the level's own surfaces (its environment's `grid`), 0..1: what stands or moves
    // in it has none. Boxes and meshes without a level's environment have Lighting's.
    public static float LevelGrid { get; set; }

    // Defaults: sun from above and behind the -Z view, soft sky ambient, faint grid.
    public static Vector3 LightDirection { get; private set; }

    static Shapes3D() => Lighting = DefaultLighting;

    // The engine's default light (levels without an environment).
    public static Lit3DLighting DefaultLighting => new()
    {
        LightDirection = new Vector4(Vector3.Normalize(new Vector3(-0.35f, -1f, -0.55f)), 0.18f),
        LightColor = new Vector4(0.75f, 0.72f, 0.66f, 1f),
        Ambient = new Vector4(0.42f, 0.46f, 0.52f, 0.55f),
    };

    // The per-draw light under a level environment (Environment3D): none, since the
    // environment's sun and ambient light everything, the grid is the level's own (LevelGrid).
    // Draws that want more (a view model's fill light) set Lighting around themselves.
    public static Lit3DLighting EnvironmentLighting() => new()
    {
        LightDirection = new Vector4(0f, -1f, 0f, 0f),
        LightColor = default,
        Ambient = default,
    };

    // Texture slot of the binding called name in shader (textures take slots in binding order).
    public static int FindTextureSlot(Shader shader, string name)
    {
        var slot = 0;
        foreach (var binding in shader.Bindings)
        {
            if (binding.Type is not (ShaderBindingType.Texture2D or ShaderBindingType.Texture2DArray
                or ShaderBindingType.Texture2DUnfilterable or ShaderBindingType.TextureDepth))
                continue;
            if (binding.Name == name)
                return slot;
            slot++;
        }
        return -1;
    }

    // The light texture (Lights3D) at the shader's light_data slot.
    internal static void BindLights(int slot)
    {
        if (slot < 0) return;
        var texture = Lights3D.Texture;
        Graphics.SetTexture(texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, slot);
        Graphics.SetTextureFilter(TextureFilter.Point, slot);
    }

    // The texture slots of a shader's shadow_map, shadow_base and shadow_blocks (lighting3d.hlsli, Shadows3D),
    // -1 without one.
    internal readonly struct ShadowSlots(Shader? shader)
    {
        internal readonly int Map = shader != null ? FindTextureSlot(shader, "shadow_map") : -1;
        internal readonly int Base = shader != null ? FindTextureSlot(shader, "shadow_base") : -1;
        internal readonly int Blocks = shader != null ? FindTextureSlot(shader, "shadow_blocks") : -1;
        internal static ShadowSlots None => new(null);
    }

    // The sun's shadow map at the shader's shadow_map slot, the static scene's at its shadow_base and what
    // they hold round each block at its shadow_blocks; white when there is none this frame (the shaders then
    // skip the lookup).
    internal static void BindShadows(in ShadowSlots slots)
    {
        Bind(slots.Map, Shadows3D.Active ? Shadows3D.Texture : nuint.Zero);
        Bind(slots.Base, Shadows3D.Active ? Shadows3D.BaseTexture : nuint.Zero);
        Bind(slots.Blocks, Shadows3D.BlocksTexture);

        static void Bind(int slot, nuint texture)
        {
            if (slot < 0) return;
            Graphics.SetTexture(texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, slot);
            Graphics.SetTextureFilter(TextureFilter.Point, slot);
        }
    }

    // White for a pass that draws those maps itself.
    private static void UnbindShadows(in ShadowSlots slots, nuint white)
    {
        if (slots.Map >= 0) Graphics.SetTexture(white, slots.Map);
        if (slots.Base >= 0) Graphics.SetTexture(white, slots.Base);
        if (slots.Blocks >= 0) Graphics.SetTexture(white, slots.Blocks);
    }

    // The sun in the air (SunShafts3D) at the shader's sun_shafts slot; white when there is none.
    internal static void BindShafts(int slot)
    {
        if (slot < 0) return;
        var texture = SunShafts3D.Texture;
        Graphics.SetTexture(texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, slot);
        Graphics.SetTextureFilter(TextureFilter.Linear, slot);
    }

    // The occlusion from what moves (Ssao3D) at the shader's ssao_texture slot while it records
    // this frame; white otherwise (a view model, an editor: lighting3d.hlsli env_ssao reads 1).
    internal static void BindSsao(int slot)
    {
        if (slot < 0) return;
        var texture = Ssao3D.Texture;
        Graphics.SetTexture(texture != nuint.Zero ? texture : ((ITexture)Graphics.WhiteTexture).Handle, slot);
        Graphics.SetTextureFilter(TextureFilter.Point, slot);
    }

    // A draw with a shader of the caller's own that is lit like lit3d (lighting3d.hlsli): submits the
    // shapes before it and binds the frame's lights, shadows and shafts where the shader declares
    // them. Between Begin and End; the caller sets the shader first and its own textures after.
    public static void BindScene(in SceneSlots slots)
    {
        Flush();
        BindLights(slots.Lights);
        BindShadows(slots.Shadows);
        BindShafts(slots.Shafts);
        BindSsao(slots.Ssao);
        Graphics.SetViewProjection(_viewProjection);
    }

    // Where a shader takes them; -1: it doesn't.
    public readonly struct SceneSlots(Shader shader)
    {
        internal readonly int Lights = FindTextureSlot(shader, "light_data");
        internal readonly ShadowSlots Shadows = new(shader);
        internal readonly int Shafts = FindTextureSlot(shader, "sun_shafts");
        internal readonly int Ssao = FindTextureSlot(shader, "ssao_texture");
    }

    // A level's own light textures at lit3d's slots; white for every other draw.
    private static void BindBaked(LevelBakedLight? baked)
    {
        var white = ((ITexture)Graphics.WhiteTexture).Handle;
        if (_shaderBakedLightSlot >= 0)
        {
            Graphics.SetTexture(baked != null ? baked.LightTexture : white, _shaderBakedLightSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _shaderBakedLightSlot);
        }
        if (_shaderBakedLampsSlot >= 0)
        {
            Graphics.SetTexture(baked != null ? baked.MaskTexture : white, _shaderBakedLampsSlot);
            Graphics.SetTextureFilter(TextureFilter.Linear, _shaderBakedLampsSlot);
        }
    }

    private static void RecordCaster(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow, in Vector3 boundsMin, in Vector3 boundsMax, float boundsPad)
    {
        if (!CastShadows || !Shadows3D.Active || _blend != BlendMode.None)
            return;
        var caster = new ShadowCaster
        {
            Mesh = mesh,
            FirstIndex = firstIndex,
            IndexCount = indexCount,
            PaletteRow = paletteRow,
            Model = model,
        };
        if (boundsMax != boundsMin)
        {
            // A sphere around the transformed box (scale from the matrix rows).
            var center = Vector3.Transform((boundsMin + boundsMax) * 0.5f, model);
            var scale = MathF.Max(new Vector3(model.M11, model.M12, model.M13).Length(),
                        MathF.Max(new Vector3(model.M21, model.M22, model.M23).Length(), new Vector3(model.M31, model.M32, model.M33).Length()));
            caster.BoundsCenter = center;
            caster.BoundsRadius = (boundsMax - boundsMin).Length() * 0.5f * scale * boundsPad;
            // The box around the transformed box: half extents through the absolute matrix. A
            // skinned mesh's bounds are its bind pose's, which a pose leaves in any direction (a
            // thrust, a ragdoll lying down): only its sphere holds it.
            var h = (boundsMax - boundsMin) * 0.5f;
            caster.BoundsExtents = paletteRow >= 0 ? new Vector3(caster.BoundsRadius) : new Vector3(
                h.X * MathF.Abs(model.M11) + h.Y * MathF.Abs(model.M21) + h.Z * MathF.Abs(model.M31),
                h.X * MathF.Abs(model.M12) + h.Y * MathF.Abs(model.M22) + h.Z * MathF.Abs(model.M32),
                h.X * MathF.Abs(model.M13) + h.Y * MathF.Abs(model.M23) + h.Z * MathF.Abs(model.M33));
        }
        Shadows3D.AddCaster(caster);
    }

    // Shadows3D.Render: one recorded caster into a cascade, depth only, with its shader's vertex
    // stage (the pass has no colour target, so no pixel stage runs).
    internal static void DrawShadowCaster(in ShadowCaster caster, in Matrix4x4 lightViewProjection)
    {
        var skinned = caster.PaletteRow >= 0;
        var shader = skinned ? _skinnedShader : _shader;
        if (shader == null || caster.Mesh.Handle == nuint.Zero || caster.IndexCount <= 0)
            return;
        var white = ((ITexture)Graphics.WhiteTexture).Handle;
        using (Graphics.PushState())
        {
            Graphics.SetShader(shader);
            Graphics.SetBlendMode(BlendMode.None);
            if (skinned)
            {
                Graphics.SetTexture(white, 0);
                Graphics.SetTexture(_palette, PaletteSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, PaletteSlot);
                if (_skinnedLightSlot >= 0) Graphics.SetTexture(white, _skinnedLightSlot);
                UnbindShadows(_skinnedShadows, white);
                if (_skinnedShaftsSlot >= 0) Graphics.SetTexture(white, _skinnedShaftsSlot);
                if (_skinnedSsaoSlot >= 0) Graphics.SetTexture(white, _skinnedSsaoSlot);
                var p = new SkinnedLit3DParams { Skin = new Vector4(caster.PaletteRow, 0, 0, 0) };
                p.Lit.Model = caster.Model;
                p.Lit.NormalToWorld = Matrix4x4.Identity;
                Graphics.SetDrawParameters(p);
            }
            else
            {
                if (_shaderLightSlot >= 0) Graphics.SetTexture(white, _shaderLightSlot);
                UnbindShadows(_shaderShadows, white);
                if (_shaderShaftsSlot >= 0) Graphics.SetTexture(white, _shaderShaftsSlot);
                if (_shaderSsaoSlot >= 0) Graphics.SetTexture(white, _shaderSsaoSlot);
                BindBaked(null);
                Graphics.SetDrawParameters(new Lit3DParams { Model = caster.Model, NormalToWorld = Matrix4x4.Identity });
            }
            Graphics.SetViewProjection(caster.Model * lightViewProjection);
            Graphics.SetMesh(caster.Mesh);
            Graphics.DrawElements(caster.IndexCount, caster.FirstIndex);
        }
    }

    // Call after the graphics driver is up and assets can load (e.g. in LoadAssets).
    // shader: an already loaded lit3d shader; null loads ShaderName from the asset registry.
    // texturedShader: an already loaded lit3d_textured shader (not owned); without it textured
    // meshes draw untextured with lit3d.
    // skinnedShader: an already loaded lit3d_skinned shader (not owned); without it skinned
    // meshes are not drawn.
    // texturedDissolveShader / skinnedDissolveShader: the already loaded dissolve variants
    // (lit3d_textured_dissolve, lit3d_skinned_dissolve; not owned), used only while a dissolve
    // is set; without them a dissolve draws nothing different.
    public static void Init(Shader? shader = null, Shader? texturedShader = null, int maxVertices = DefaultMaxVertices, int maxIndices = DefaultMaxIndices, Shader? skinnedShader = null,
        Shader? texturedDissolveShader = null, Shader? skinnedDissolveShader = null)
    {
        Shutdown();
        _texturedShader = texturedShader;
        _skinnedShader = skinnedShader;
        _texturedDissolveShader = texturedDissolveShader;
        _skinnedDissolveShader = skinnedDissolveShader;
        if (skinnedShader != null)
        {
            _palette = Graphics.Driver.CreateTexture(
                global::NoZ.SkinnedMesh.MaxJoints * PaletteTexelsPerJoint, MaxSkinnedDrawsPerFrame,
                [], TextureFormat.RGBA32F, TextureFilter.Point, name: "JointPalette");
            _paletteRows = (Vector4*)NativeMemory.AllocZeroed((nuint)(PaletteWidth * MaxSkinnedDrawsPerFrame), (nuint)sizeof(Vector4));
        }

        _maxVertices = maxVertices;
        _maxIndices = maxIndices;
        _vertices = (MeshVertex3D*)NativeMemory.Alloc((nuint)maxVertices, (nuint)sizeof(MeshVertex3D));
        _indices = (uint*)NativeMemory.Alloc((nuint)maxIndices, sizeof(uint));
        _mesh = Graphics.CreateMesh<MeshVertex3D>(maxVertices, maxIndices, BufferUsage.Stream, "Shapes3D", MeshIndexFormat.UInt32);

        if (shader != null)
        {
            _shader = shader;
            _ownsShader = false;
        }
        else
        {
            _shader = new Shader();
            _shader.Load(ShaderName);
            _ownsShader = true;
        }

        Lights3D.Init();
        _shaderLightSlot = FindTextureSlot(_shader, "light_data");
        _texturedLightSlot = texturedShader != null ? FindTextureSlot(texturedShader, "light_data") : -1;
        _skinnedLightSlot = skinnedShader != null ? FindTextureSlot(skinnedShader, "light_data") : -1;
        _shaderShadows = new ShadowSlots(_shader);
        _shaderBakedLightSlot = FindTextureSlot(_shader, "baked_light");
        _shaderBakedLampsSlot = FindTextureSlot(_shader, "baked_lamps");
        _texturedShadows = new ShadowSlots(texturedShader);
        _skinnedShadows = new ShadowSlots(skinnedShader);
        _texturedDissolveLightSlot = texturedDissolveShader != null ? FindTextureSlot(texturedDissolveShader, "light_data") : -1;
        _skinnedDissolveLightSlot = skinnedDissolveShader != null ? FindTextureSlot(skinnedDissolveShader, "light_data") : -1;
        _texturedDissolveShadows = new ShadowSlots(texturedDissolveShader);
        _skinnedDissolveShadows = new ShadowSlots(skinnedDissolveShader);
        _shaderShaftsSlot = FindTextureSlot(_shader, "sun_shafts");
        _texturedShaftsSlot = texturedShader != null ? FindTextureSlot(texturedShader, "sun_shafts") : -1;
        _skinnedShaftsSlot = skinnedShader != null ? FindTextureSlot(skinnedShader, "sun_shafts") : -1;
        _texturedDissolveShaftsSlot = texturedDissolveShader != null ? FindTextureSlot(texturedDissolveShader, "sun_shafts") : -1;
        _skinnedDissolveShaftsSlot = skinnedDissolveShader != null ? FindTextureSlot(skinnedDissolveShader, "sun_shafts") : -1;
        _shaderSsaoSlot = FindTextureSlot(_shader, "ssao_texture");
        _texturedSsaoSlot = texturedShader != null ? FindTextureSlot(texturedShader, "ssao_texture") : -1;
        _skinnedSsaoSlot = skinnedShader != null ? FindTextureSlot(skinnedShader, "ssao_texture") : -1;
        _texturedDissolveSsaoSlot = texturedDissolveShader != null ? FindTextureSlot(texturedDissolveShader, "ssao_texture") : -1;
        _skinnedDissolveSsaoSlot = skinnedDissolveShader != null ? FindTextureSlot(skinnedDissolveShader, "ssao_texture") : -1;
        PreparePipelines();
        Shadows3D.Init();
    }

    // DrawShadowCaster's into a target with a colour it doesn't write (Glow3D: what hides the light).
    internal static void PrepareCasterPipelines(in PipelineTarget target)
    {
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.None, target, colorWrite: false);
        Graphics.PreparePipeline<SkinnedVertex3D>(_skinnedShader, BlendMode.None, target, colorWrite: false);
    }

    // Every state the draws below set (Graphics.PreparePipeline).
    private static void PreparePipelines()
    {
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.None, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.None, PipelineTarget.Scene, DepthMode.ReadOnly);    // strips
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.Alpha, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.Alpha, PipelineTarget.Scene, DepthMode.ReadOnly);    // strips
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.Additive, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.Additive, PipelineTarget.Scene, DepthMode.ReadOnly);    // strips
        Graphics.PreparePipeline<MeshVertex3D>(_texturedShader, BlendMode.None, PipelineTarget.Scene);
        Graphics.PreparePipeline<MeshVertex3D>(_texturedDissolveShader, BlendMode.None, PipelineTarget.Scene);
        Graphics.PreparePipeline<SkinnedVertex3D>(_skinnedShader, BlendMode.None, PipelineTarget.Scene);
        Graphics.PreparePipeline<SkinnedVertex3D>(_skinnedDissolveShader, BlendMode.None, PipelineTarget.Scene);
        // Shadow casters (DrawShadowCaster).
        Graphics.PreparePipeline<MeshVertex3D>(_shader, BlendMode.None, PipelineTarget.DepthOnly);
        Graphics.PreparePipeline<SkinnedVertex3D>(_skinnedShader, BlendMode.None, PipelineTarget.DepthOnly);
    }

    public static void Shutdown()
    {
        if (_vertices == null)
            return;

        _keeping = null;
        Graphics.DestroyMesh(_mesh);
        _mesh = default;
        NativeMemory.Free(_vertices);
        NativeMemory.Free(_indices);
        _vertices = null;
        _indices = null;
        if (_ownsShader) _shader?.Dispose();
        _shader = null;
        Lights3D.Shutdown();
        Shadows3D.Shutdown();
        _texturedShader = null;
        _skinnedShader = null;
        _texturedDissolveShader = null;
        _skinnedDissolveShader = null;
        if (_palette != nuint.Zero)
        {
            Graphics.Driver.DestroyTexture(_palette);
            _palette = nuint.Zero;
        }
        if (_paletteRows != null)
        {
            NativeMemory.Free(_paletteRows);
            _paletteRows = null;
        }
        _active = false;
        _frame = -1;
    }

    // The current light; applies to draws submitted after it is set.
    public static Lit3DLighting Lighting
    {
        get => new() { LightDirection = _params.LightDirection, LightColor = _params.LightColor, Ambient = _params.Ambient };
        set
        {
            _params.LightDirection = value.LightDirection;
            _params.LightColor = value.LightColor;
            _params.Ambient = value.Ambient;
            LightDirection = new Vector3(value.LightDirection.X, value.LightDirection.Y, value.LightDirection.Z);
        }
    }

    // The rim (Environment3D.Rim) on draws submitted after it is set: 0 none (the world),
    // 1 the environment's rim (characters and the weapons they hold), up to 2: a pale edge besides, whichever
    // way the light comes, for a body before a dark or busy ground.
    // Setting Lighting replaces it (LightColor.W). Above 0 a draw is a character's to the shaders: the shade form (ShadeReach),
    // its shadow off its own skin (Shadows3D.OwnSkin), a level's lamps (Environment3D.CharacterLampNeutral).
    public static float Rim
    {
        get => _params.LightColor.W;
        set => _params.LightColor.W = value;
    }

    // On, the rim of a textured or skinned draw is judged from one point, the middle of what is drawn (its bounds, a body's as it is
    // posed), in place of from each pixel: a plane with one normal (`island_normals`) then is one tone in its rim too, where the light
    // ran over it in lines when it was seen almost edge on. The world, whose Rim is 0, it doesn't touch. For large things with
    // a rim it is wrong: their middle says nothing of their ends. Off, as it starts: pixel by pixel.
    public static bool RimEven { get; set; }

    // How far toward the sun a character's draw tests whether it stands in the sun's shadow
    // (Environment3D.ShadeForm; lighting3d.hlsli env_character_shade), on Rim draws submitted
    // after it is set: past the character's own body, about its width plus a little (a boss
    // more than a figure). 0: the environment's (Environment3D.ShadeFormReach).
    public static float ShadeReach
    {
        get => _params.Surface.Y;
        set => _params.Surface.Y = value;
    }

    // How much of a texture's gloss shows, 0..1, on the textured and skinned draws submitted after it is
    // set (lighting3d.hlsli env_gloss: a sheen of the sun and the sky, on what is painted with a palette's
    // gradient that has `gloss`; its texture's alpha is 1 - gloss). 0, as it starts: none, and a texture's
    // alpha means nothing to these draws. A game whose palette has gloss sets it once, at its start.
    public static float Gloss { get; set; }

    // The palette's materials (Materials3D) on the textured and skinned draws submitted after it
    // is set, of the meshes that take them (Mesh.Shines, SkinnedMesh.Shines): xyz the one world point every pixel of them takes its view and lamp directions from
    // (one value a flat facet: a draw's middle, or a gun's for all its parts), w the strength (0
    // none, the world's). Begin resets it; set it before a thing's draws and back to default after.
    public static Vector4 Shine
    {
        get => _shine;
        set => _shine = value;
    }

    // A test's record of what a draw asks for, drawn or not (no frame, no device): the textured
    // meshes, a part of one too, and how many boxes (a line isn't one). Null, as in the game: nothing is kept.
    public static List<Mesh>? MeshesAsked;
    public static int BoxesAsked;

    // A hit flash on the textured and skinned draws submitted after it is set: rgb the color,
    // a how far each pixel's finished color moves to it (0 none, 1 solid; a little of the sun's
    // shape is kept). Set it before a character's draws and back to default after them.
    public static Vector4 Flash
    {
        get => _params.Flash;
        set => _params.Flash = value;
    }

    // A dissolve (Dissolve3D) on the textured and skinned draws submitted after it is set; set
    // it before a body's draws and back to default (ClearDissolve) after them. A draw more than
    // DissolveShadowCutoff gone casts no sun shadow (the shadow pass can't cut it).
    public const float DissolveShadowCutoff = 0.45f;

    public static Dissolve3D Dissolve
    {
        get => new()
        {
            Amount = _params.Dissolve.X, Edge = _params.Dissolve.Y, NoiseScale = _params.Dissolve.Z, Gradient = _params.Dissolve.W,
            Axis = new Vector3(_params.DissolveAxis.X, _params.DissolveAxis.Y, _params.DissolveAxis.Z), AxisOffset = _params.DissolveAxis.W,
            EdgeColor = new Vector3(_params.DissolveColor.X, _params.DissolveColor.Y, _params.DissolveColor.Z), Char = _params.DissolveColor.W,
        };
        set
        {
            _params.Dissolve = value.Amount > 0f ? new Vector4(MathF.Min(value.Amount, 1f), MathF.Max(value.Edge, 1e-4f), value.NoiseScale, Math.Clamp(value.Gradient, 0f, 1f)) : default;
            _params.DissolveAxis = new Vector4(value.Axis, value.AxisOffset);
            _params.DissolveColor = new Vector4(value.EdgeColor, MathF.Max(value.Char, 0f));
        }
    }

    public static void ClearDissolve()
    {
        _params.Dissolve = default;
        _params.DissolveAxis = default;
        _params.DissolveColor = default;
    }

    private static bool DissolveCasts => _params.Dissolve.X < DissolveShadowCutoff;
    private static bool Dissolving => _params.Dissolve.X > 0f;

    // direction: the way the light travels. ground: ambient multiplier on downward faces.
    // grid: darkening of 1 m world grid lines (0 disables).
    public static void SetLight(in Vector3 direction, Color color, Color ambient, float ground = 0.55f, float grid = 0.18f)
    {
        LightDirection = direction;
        _params.LightDirection = new Vector4(direction, grid);
        _params.LightColor = new Vector4(color.R, color.G, color.B, 1);
        _params.Ambient = new Vector4(ambient.R, ambient.G, ambient.B, ground);
    }

    // ---- what is drawn, told to tools ----
    //
    //      using (Shapes3D.Effect()) DrawSparks();       // left out with the particles (VfxWorld3D.Undrawn)
    //      using (Shapes3D.Aid()) DrawRingBeneath();     // inside an effect: a mark that helps to see, and is none
    //      using (Shapes3D.Owner(number)) DrawBody();    // painted flat while Painted is that number, told to Posed while Watched is
    //
    // They nest, they cost a few tests a scope and none a draw, and in a build without NOZ_DIAGNOSTICS they are nothing.
    // Open them between Begin and End.

    public const int Nobody = -1;
    public static int Painted = Nobody;     // whose meshes and shapes are drawn in PaintColor (a film asks where the owner is); set between frames
    public static readonly Color PaintColor = new(1f, 0f, 1f);
    private static Vector4 Paint => new(PaintColor.R, PaintColor.G, PaintColor.B, 1f);      // as a Flash

    public delegate void OnPosed(SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> skin);
    public static int Watched = Nobody;     // whose skinned meshes are told to Posed as they are drawn, seen or not
    public static OnPosed? Posed;

    // What code draws as an effect: a picture without effects leaves it out, its shadow and its light round it too.
    // What only helps to see and stays as long as something is true isn't one: draw it outside, or as an Aid.
    public static MarkScope Effect() => Mark(effect: true, _painting, _watching);
    public static MarkScope Aid() => Mark(effect: false, _painting, _watching);

    // The body, vehicle or thing with this number, any the game likes from 0 on.
    public static MarkScope Owner(int number) => Mark(effect: false, painted: Painted != Nobody && number == Painted, watched: Watched != Nobody && number == Watched, keep: true);

#if NOZ_DIAGNOSTICS
    private static bool _leftOut;       // in an effect, and this picture has none
    private static bool _painting, _watching;
    private static bool Drawing => _active && !_leftOut;

    private static MarkScope Mark(bool effect, bool painted, bool watched, bool keep = false)
    {
        var scope = new MarkScope(_leftOut, _painting, _watching);
        SetMark(keep ? _leftOut : effect && VfxWorld3D.Undrawn, painted, watched);
        return scope;
    }

    private static void SetMark(bool leftOut, bool painting, bool watching)
    {
        // Shapes drawn in one go share the level's light at their middle: with the effect left out, the rest must keep its own.
        if (_active && BakedLight3D.Active) Flush();
        (_leftOut, _painting, _watching) = (leftOut, painting, watching);
    }

    public readonly struct MarkScope : IDisposable
    {
        private readonly bool _leftOutBefore, _paintingBefore, _watchingBefore;
        internal MarkScope(bool leftOut, bool painting, bool watching) => (_leftOutBefore, _paintingBefore, _watchingBefore) = (leftOut, painting, watching);
        public void Dispose() => SetMark(_leftOutBefore, _paintingBefore, _watchingBefore);
    }
#else
    private static bool _painting => false;
    private static bool _watching => false;
    private static bool Drawing => _active;
    private static MarkScope Mark(bool effect, bool painted, bool watched, bool keep = false) => default;

    public readonly struct MarkScope : IDisposable
    {
        public void Dispose() { }
    }
#endif

    private static bool Adding => Drawing || _keeping != null;

    public static void Begin(in Matrix4x4 viewProjection)
    {
        if (_vertices == null)
            throw new InvalidOperationException("Shapes3D.Init has not been called.");

        if (_keeping != null)
            throw new InvalidOperationException("Shapes3D.Begin inside Shapes3D.Keep.");

        if (_frame != Graphics.FrameRevision)
        {
            _frame = Graphics.FrameRevision;
            _vertexCount = 0;
            _indexCount = 0;
            _uploadedIndexCount = 0;
            _uploadedVertexCount = 0;
            _paletteRowsUsed = 0;
            _rigidRow = -1;
            _paletteRowsUploaded = 0;
            _palettePendingTexels = 0;
        }

        _active = true;
        _blend = BlendMode.None;
        _strips = false;
        _params.Flash = default;
        _shine = default;
        ClearDissolve();
        _viewProjection = viewProjection;
        SetCullPlanes(viewProjection);
        _savedCamera = Graphics.Camera;
        _batchFirstIndex = _indexCount;
    }

    public static void End()
    {
        if (!_active) return;
        _active = false;

        Flush();
        SunShafts3D.EndDraws();     // the world's draws end here: the rays' depth has them all
        UploadPending();
        _blend = BlendMode.None;

        if (_savedCamera != null)
            Graphics.SetCamera(_savedCamera);
        _savedCamera = null;
    }

    // ---- shapes that stand still ----
    //
    //      using (Shapes3D.Keep(shapes)) { Shapes3D.Box(...); Shapes3D.Line(...); }      // when they change, in a frame or not
    //      Shapes3D.Draw(shapes);                                                        // each frame, between Begin and End
    //
    // What is added inside Keep goes into `shapes` in place of what it had, and is not drawn by that. Boxes, lines, quads
    // and rings only: a mesh, a SoftStrip (it turns to the eye) or another blend mode inside throws. They share one light
    // of a level's probes, at their middle, as shapes added together do: keep apart what lies far apart. They have the
    // colours they were added with, also while an Owner is painted. In a frame that has drawn them they are not kept anew:
    // its draws are of the mesh that this frees.

    private const string KeepTakes = "Shapes3D.Keep takes boxes, lines, quads and rings of one blend mode.";
    private static KeptShapes3D? _keeping;
    private static int _keepFirstVertex, _keepFirstIndex;

    public static KeepScope Keep(KeptShapes3D shapes)
    {
        if (_vertices == null) throw new InvalidOperationException("Shapes3D.Init has not been called.");
        if (_keeping != null) throw new InvalidOperationException("Shapes3D.Keep inside another.");
        if (_active) Flush();
        else if (_frame != Graphics.FrameRevision) (_vertexCount, _indexCount, _uploadedVertexCount, _uploadedIndexCount) = (0, 0, 0, 0);
        _strips = false;
        (_keeping, _keepFirstVertex, _keepFirstIndex) = (shapes, _vertexCount, _indexCount);
        return default;
    }

    public readonly struct KeepScope : IDisposable
    {
        public void Dispose() => EndKeep();
    }

    // The shapes leave the frame's buffers again, for a mesh of their own.
    private static void EndKeep()
    {
        if (_keeping is not { } shapes) return;
        _keeping = null;
        shapes.Dispose();
        var (vertices, indices) = (_vertexCount - _keepFirstVertex, _indexCount - _keepFirstIndex);
        if (indices > 0)
        {
            shapes.Middle = MiddleOfShapes(_keepFirstIndex, indices);
            BoundsOfShapes(_keepFirstIndex, indices, out var min, out var max);
            (shapes.BoundsMin, shapes.BoundsMax) = (min, max);
            for (var i = _keepFirstIndex; i < _indexCount; i++) _indices[i] -= (uint)_keepFirstVertex;
            shapes.Mesh = Graphics.CreateMesh<MeshVertex3D>(vertices, indices, BufferUsage.Static, "KeptShapes3D", MeshIndexFormat.UInt32);
            Graphics.UpdateMeshVertices(shapes.Mesh, 0, new ReadOnlySpan<MeshVertex3D>(_vertices + _keepFirstVertex, vertices));
            Graphics.UpdateMeshIndices(shapes.Mesh, 0, new ReadOnlySpan<uint>(_indices + _keepFirstIndex, indices));
            (shapes.VertexCount, shapes.IndexCount) = (vertices, indices);
        }
        (_vertexCount, _indexCount) = (_keepFirstVertex, _keepFirstIndex);
    }

    // In the blend mode and the light set now. Out of the view only their shadow is drawn.
    public static void Draw(KeptShapes3D shapes)
    {
        if (!Drawing || _shader == null || shapes.IsEmpty) return;
        Flush();
        _strips = false;
        if (InView(shapes.BoundsMin, shapes.BoundsMax, Matrix4x4.Identity))
            DrawShapes(shapes.Mesh, 0, shapes.IndexCount, shapes.Middle, shapes.BoundsMin, shapes.BoundsMax);
        RecordCaster(shapes.Mesh, 0, shapes.IndexCount, Matrix4x4.Identity, -1, shapes.BoundsMin, shapes.BoundsMax, 1f);
    }

    // Axis-aligned box.
    public static void Box(in Vector3 min, in Vector3 max, Color color)
    {
        if (MeshesAsked != null) BoxesAsked++;
        var center = (min + max) * 0.5f;
        var half = (max - min) * 0.5f;
        AddBox(center, new Vector3(half.X, 0, 0), new Vector3(0, half.Y, 0), new Vector3(0, 0, half.Z), color, 0);
    }

    // Unit cube [-0.5, 0.5]^3 under an affine transform (row-vector, System.Numerics).
    public static void Box(in Matrix4x4 transform, Color color) => Box(transform, color, 0f);

    // Emission for a flat shape of an effect: the color unlit, as 1, and no glow round it (Glow3D).
    public const float Flat = -1f;

    // emission 0 is lit, 1 the color unlit, above 1 brighter (a glowing block), Flat unlit without glow.
    public static void Box(in Matrix4x4 transform, Color color, float emission)
    {
        if (MeshesAsked != null) BoxesAsked++;
        var center = transform.Translation;
        var ax = new Vector3(transform.M11, transform.M12, transform.M13) * 0.5f;
        var ay = new Vector3(transform.M21, transform.M22, transform.M23) * 0.5f;
        var az = new Vector3(transform.M31, transform.M32, transform.M33) * 0.5f;
        AddBox(center, ax, ay, az, color, emission);
    }

    // Blend mode of the boxes, lines and quads added from here on (Begin resets it to None).
    // Additive with emission 1 and color.a as strength draws glows such as a muzzle flash.
    public static void SetBlendMode(BlendMode mode)
    {
        if (_keeping != null) throw new InvalidOperationException(KeepTakes);
        if (!_active || mode == _blend) return;
        Flush();
        _blend = mode;
    }

    // A flat quad (both sides draw): center, half extents along u and v. emission 1 draws the
    // color unlit; its alpha goes to the blend.
    public static void Quad(in Vector3 center, in Vector3 halfU, in Vector3 halfV, Color color, float emission = 1f)
    {
        if (!Adding || !Reserve(4, 6))
            return;
        var n = Vector3.Cross(halfU, halfV);
        AddQuad(center, n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY, halfU, halfV, color, emission);
    }

    // Corners in winding order for tapered strips and facets. The diagonals also
    // give a normal at the tip of a strip where the last two corners meet.
    public static void Quad(in Vector3 a, in Vector3 b, in Vector3 c, in Vector3 d, Color color, float emission = 1f)
    {
        if (!Adding || !Reserve(4, 6))
            return;
        var n = Vector3.Cross(c - a, d - b);
        AddCorners(a, b, c, d, n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY, color, emission);
    }

    // A flat ring (annulus) around normal: inner radius 0 is a filled disc. segments quads, no
    // overlap between them (an alpha fill blends evenly). emission and alpha as Quad.
    public static void Ring(in Vector3 center, in Vector3 normal, float innerRadius, float outerRadius, Color color, float emission = 1f, int segments = 48)
    {
        if (!Adding || outerRadius <= 0f || segments < 3 || !Reserve(segments * 4, segments * 6))
            return;
        var n = normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY;
        var reference = MathF.Abs(n.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(reference, n));
        var v = Vector3.Cross(n, u);
        var inner = MathF.Max(0f, MathF.Min(innerRadius, outerRadius));
        if (_painting) (color, emission) = (PaintColor.WithAlpha(color.A), Flat);
        var rgba = new Vector4(color.R, color.G, color.B, color.A);
        var step = MathF.Tau / segments;
        var d0 = u;
        for (var k = 1; k <= segments; k++)
        {
            var a = k * step;
            var d1 = u * MathF.Cos(a) + v * MathF.Sin(a);
            var b = (uint)_vertexCount;
            _vertices[_vertexCount++] = new MeshVertex3D(center + d0 * inner, n, default, new Vector2(0, 0), rgba, default, default, emission);
            _vertices[_vertexCount++] = new MeshVertex3D(center + d0 * outerRadius, n, default, new Vector2(1, 0), rgba, default, default, emission);
            _vertices[_vertexCount++] = new MeshVertex3D(center + d1 * outerRadius, n, default, new Vector2(1, 1), rgba, default, default, emission);
            _vertices[_vertexCount++] = new MeshVertex3D(center + d1 * inner, n, default, new Vector2(0, 1), rgba, default, default, emission);
            _indices[_indexCount++] = b;
            _indices[_indexCount++] = b + 1;
            _indices[_indexCount++] = b + 2;
            _indices[_indexCount++] = b + 2;
            _indices[_indexCount++] = b + 3;
            _indices[_indexCount++] = b;
            d0 = d1;
        }
    }

    // A point of a SoftStrip: where it passes, how wide it is there and its color.
    public struct StripPoint(Vector3 position, float width, Color color)
    {
        public Vector3 Position = position;
        public float Width = width;
        public Color Color = color;
    }

    // Across a SoftStrip, edge to edge: the share of the half width and of the alpha. (Arrays, not
    // constant spans: a Debug build allocates at every read of one.)
    private static readonly float[] StripAcross = [-1f, -0.66f, -0.33f, 0f, 0.33f, 0.66f, 1f];
    private static readonly float[] StripAlpha = [0f, 0.14f, 0.66f, 1f, 0.66f, 0.14f, 0f];

    // A beam of light through the points: one unlit ribbon turned to face eye at each of them, full
    // in its middle and fading to nothing at both edges. Its corners are shared, so it has no seams
    // and blends evenly, alpha or additive (SetBlendMode). It is hidden by what is in front of it but
    // writes no depth: a glow with a core is two of them through the same points, so in one plane, and
    // the second would lose to the first wherever rounding put it behind.
    public static void SoftStrip(ReadOnlySpan<StripPoint> points, in Vector3 eye)
    {
        if (_keeping != null) throw new InvalidOperationException(KeepTakes);
        var across = StripAcross.Length;
        if (!Drawing || points.Length < 2 || !Reserve(points.Length * across, (points.Length - 1) * (across - 1) * 6, strip: true))
            return;
        var first = (uint)_vertexCount;
        var side = Vector3.UnitX;
        for (var i = 0; i < points.Length; i++)
        {
            ref readonly var p = ref points[i];
            var along = points[Math.Min(i + 1, points.Length - 1)].Position - points[Math.Max(i - 1, 0)].Position;
            var turned = Vector3.Cross(along, eye - p.Position);
            if (turned.LengthSquared() > 1e-10f) side = Vector3.Normalize(turned);
            var normal = eye - p.Position;
            normal = normal.LengthSquared() > 1e-10f ? Vector3.Normalize(normal) : Vector3.UnitY;
            for (var k = 0; k < across; k++)
                _vertices[_vertexCount++] = new MeshVertex3D(p.Position + side * (StripAcross[k] * p.Width * 0.5f), normal, default,
                    new Vector2((StripAcross[k] + 1f) * 0.5f, 0f), new Vector4(p.Color.R, p.Color.G, p.Color.B, p.Color.A * StripAlpha[k]),
                    default, default, 1f);
            if (i == 0) continue;
            for (var k = 0; k < across - 1; k++)
            {
                var b = first + (uint)((i - 1) * across + k);
                var t = b + (uint)across;
                _indices[_indexCount++] = b;
                _indices[_indexCount++] = t;
                _indices[_indexCount++] = t + 1;
                _indices[_indexCount++] = t + 1;
                _indices[_indexCount++] = b + 1;
                _indices[_indexCount++] = b;
            }
        }
    }

    // Unlit line drawn as a thin square prism, depth tested.
    public static void Line(in Vector3 a, in Vector3 b, Color color, float thickness = 0.02f, float emission = 1f)
    {
        var dir = b - a;
        var length = dir.Length();
        if (length < 1e-6f) return;
        dir /= length;

        var reference = MathF.Abs(dir.Y) < 0.95f ? Vector3.UnitY : Vector3.UnitX;
        var side = Vector3.Normalize(Vector3.Cross(dir, reference)) * (thickness * 0.5f);
        var up = Vector3.Normalize(Vector3.Cross(side, dir)) * (thickness * 0.5f);
        AddBox((a + b) * 0.5f, dir * (length * 0.5f), side, up, color, emission);
    }

    // Wireframe outline of an axis-aligned box.
    public static void WireBox(in Vector3 min, in Vector3 max, Color color, float thickness = 0.02f)
    {
        var p000 = new Vector3(min.X, min.Y, min.Z); var p100 = new Vector3(max.X, min.Y, min.Z);
        var p010 = new Vector3(min.X, max.Y, min.Z); var p110 = new Vector3(max.X, max.Y, min.Z);
        var p001 = new Vector3(min.X, min.Y, max.Z); var p101 = new Vector3(max.X, min.Y, max.Z);
        var p011 = new Vector3(min.X, max.Y, max.Z); var p111 = new Vector3(max.X, max.Y, max.Z);
        Line(p000, p100, color, thickness); Line(p010, p110, color, thickness);
        Line(p001, p101, color, thickness); Line(p011, p111, color, thickness);
        Line(p000, p010, color, thickness); Line(p100, p110, color, thickness);
        Line(p001, p011, color, thickness); Line(p101, p111, color, thickness);
        Line(p000, p001, color, thickness); Line(p100, p101, color, thickness);
        Line(p010, p011, color, thickness); Line(p110, p111, color, thickness);
    }

    // A lit Mesh asset at model, drawn right away with its own transform.
    public static void Mesh(Mesh mesh, in Matrix4x4 model)
    {
        if (_painting)
        {
            Mesh(mesh, null, model);
            return;
        }
        if (!DrawMesh(mesh.RenderMesh, mesh.Indices.Length, model, Middle(mesh, model), boundsMin: mesh.BoundsMin, boundsMax: mesh.BoundsMax))
            return;
        RecordCaster(mesh.RenderMesh, 0, mesh.Indices.Length, model, -1, mesh.BoundsMin, mesh.BoundsMax, 1f);
        RecordHidden(mesh.RenderMesh, 0, mesh.Indices.Length, model, mesh.BoundsMin, mesh.BoundsMax);
    }

    // Where a mesh asks the level's probes for its light.
    private static Vector3 Middle(Mesh mesh, in Matrix4x4 model) => Vector3.Transform((mesh.BoundsMin + mesh.BoundsMax) * 0.5f, model);

    // The middle of the box round a posed body: round each joint's own vertices, carried by it.
    private static Vector3 Middle(SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> skin)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var boxes = mesh.JointBoxes;
        for (var j = 0; j < boxes.Length; j++)
        {
            var (center, extents) = boxes[j];
            if (extents.X < 0f) continue;
            ref readonly var m = ref skin[j];
            var at = Vector3.Transform(center, m);
            var half = Vector3.Abs(new Vector3(m.M11, m.M12, m.M13)) * extents.X + Vector3.Abs(new Vector3(m.M21, m.M22, m.M23)) * extents.Y + Vector3.Abs(new Vector3(m.M31, m.M32, m.M33)) * extents.Z;
            min = Vector3.Min(min, at - half);
            max = Vector3.Max(max, at + half);
        }
        return min.X > max.X ? model.Translation : Vector3.Transform((min + max) * 0.5f, model);
    }

    // rgb: what a level's light is multiplied with where it lies higher than w metres; w 0: nowhere. The upper
    // part of a place goes dark or takes a colour while what is below keeps its light. What shines by itself (emission) stays as it is.
    public static Vector4 LevelUpper { get; set; }

    // Lacquer on a level's walls under LevelUpper's height: the flatter one looks along them, the more they show of the floor,
    // of what is level with them and of what is above (three colours as lit, no picture). Banks of lamps gleam in them as upright
    // streaks: LampA and LampB, each also mirrored over x and over z. Strength 0: none of it.
    public static LevelGloss LevelGloss { get; set; }

    // A level's render mesh where it stands, under its own baked light when it has any
    // (BakedLight3D), the runs of it that lie in the view (Level3D.DrawRuns). Casts nothing: the
    // caller records the casters (ShadowCaster).
    public static void Level(Level3D level) =>
        DrawMesh(level.RenderMesh, level.Indices.Length, Matrix4x4.Identity, default, 0, level);

    // Off: a level is drawn whole (comparisons).
    public static bool LevelCulling { get; set; } = true;
    // The triangles of the levels drawn last, of how many.
    public static int LastLevelTriangles { get; private set; }

    // From run i on: the next runs of a level that lie in the view one after another (a single run
    // outside between two is drawn along: a draw costs more than it).
    internal static bool NextInView(LevelDrawRun[] runs, ref int i, out int firstIndex, out int indexCount)
    {
        (firstIndex, indexCount) = (0, 0);
        while (i < runs.Length && !InView(runs[i])) i++;
        if (i == runs.Length) return false;
        firstIndex = runs[i].FirstIndex;
        var last = i;
        for (i++; i < runs.Length && i <= last + 2; i++)
            if (InView(runs[i])) last = i;
        i = last + 1;
        indexCount = runs[last].FirstIndex + runs[last].IndexCount - firstIndex;
        return true;
    }

    private static bool InView(in LevelDrawRun run)
    {
        if (!LevelCulling) return true;
        var center = (run.BoundsMin + run.BoundsMax) * 0.5f;
        var half = run.BoundsMax - center;
        return BoxInside(_cullLeft, center, half) && BoxInside(_cullRight, center, half) && BoxInside(_cullBottom, center, half) && BoxInside(_cullTop, center, half);
    }

    // Some of the box lies on the plane's inner side, a millimetre off counting as in.
    private static bool BoxInside(in Vector4 plane, in Vector3 center, in Vector3 half) =>
        !(Vector4.Dot(plane, new Vector4(center, 1f)) < -(MathF.Abs(plane.X) * half.X + MathF.Abs(plane.Y) * half.Y + MathF.Abs(plane.Z) * half.Z) - 0.001f);

    // Any uploaded MeshVertex3D mesh, lit with vertex colors.
    // shadowIndexCount: only the first that many indices cast sun shadows (-1: all of them, 0:
    // none, e.g. when the caller records the casters itself with ShadowCaster).
    public static void Mesh(in RenderMesh mesh, int indexCount, in Matrix4x4 model, int shadowIndexCount = -1)
    {
        if (DrawMesh(mesh, indexCount, model, model.Translation) && shadowIndexCount != 0)
            RecordCaster(mesh, 0, shadowIndexCount < 0 ? indexCount : Math.Min(shadowIndexCount, indexCount), model, -1, default, default, 1f);
    }

    // A sun shadow caster without a visible draw: an index range of a static mesh (lit3d's
    // vertex stage) with its bounds (before model), e.g. a level's shadow chunks. Only while
    // CastShadows is on; adjacent ranges of the same mesh merge into one draw per cascade.
    public static void ShadowCaster(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, in Vector3 boundsMin, in Vector3 boundsMax)
    {
        if (Drawing && mesh.Handle != nuint.Zero && indexCount > 0)
            RecordCaster(mesh, firstIndex, indexCount, model, -1, boundsMin, boundsMax, 1f);
    }

    // lit3d reads LevelUpper and LevelGloss where the textured shaders have the tint, the flash and the
    // dissolve. So all it draws but a level gets none: a hit flash set for a character is no gloss.
    internal static void SetGloss(ref Lit3DParams p, bool level)
    {
        p.Tint = level ? LevelUpper : default;
        p.Flash = level ? new Vector4(LevelGloss.Floor, LevelGloss.Strength) : default;
        if (!level) return;
        p.Dissolve = new Vector4(LevelGloss.Level, 0f);
        p.DissolveColor = new Vector4(LevelGloss.Above, 0f);
        p.DissolveAxis = new Vector4(LevelGloss.LampA, LevelGloss.Gleam);
        p.ProbeXn = new Vector4(LevelGloss.LampB, 0f);
        p.ProbeYp = new Vector4(LevelGloss.LampLight, 0f);
    }

    private static bool DrawMesh(in RenderMesh mesh, int indexCount, in Matrix4x4 model, in Vector3 middle, int firstIndex = 0, Level3D? level = null, Vector3 boundsMin = default, Vector3 boundsMax = default)
    {
        if (!Drawing || _shader == null || mesh.Handle == nuint.Zero || indexCount == 0)
            return false;

        Flush();

        if (!Matrix4x4.Invert(model, out var inverse))
            return false;

        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader);
            Graphics.SetBlendMode(BlendMode.None);
            BindLights(_shaderLightSlot);
            BindShadows(_shaderShadows);
            BindShafts(_shaderShaftsSlot);
            BindSsao(_shaderSsaoSlot);
            var p = _params;
            p.NormalToWorld = Matrix4x4.Transpose(inverse);
            p.Model = model;
            p.Surface.X = 1f;     // a mesh asset: opaque
            if (level != null) p.LightDirection.W = LevelGrid;
            p.Surface.Y = 0f;
            if (level is { Environment.HasGridMajor: true })
            {
                p.LightDirection.W = level.Environment.Grid;
                p.Surface.Y = level.Environment.GridMajor;
            }
            SetGloss(ref p, level != null);
            var baked = level?.Baked is { } own && own == BakedLight3D.Current && BakedLight3D.Active ? own : null;
            BindBaked(baked);
            if (baked != null)
            {
                p.Surface.Z = 1f;
                p.Surface.W = baked.Scale;
            }
            else if (level == null)
                BakedLight3D.Apply(ref p, middle);
            Graphics.SetDrawParameters(p);
            Graphics.SetViewProjection(model * _viewProjection);
            Graphics.SetMesh(mesh);
            if (level == null) Graphics.DrawElements(indexCount, firstIndex);
            else
            {
                LastLevelTriangles = 0;
                for (var i = 0; NextInView(level.DrawRuns, ref i, out var first, out var count);)
                {
                    Graphics.DrawElements(count, first);
                    if (Ssao3D.Recording) Ssao3D.Add(mesh, first, count, model, -1, ClipBox.Anywhere);
                    LastLevelTriangles += count / 3;
                }
            }
        }
        if (Glow3D.Recording) Glow3D.Add(mesh, firstIndex, indexCount, model);
        if (Ssao3D.Recording && level == null) Ssao3D.Add(mesh, firstIndex, indexCount, model, -1, Ssao3D.Occluding && boundsMin != boundsMax ? ClipBox.Of(boundsMin, boundsMax, model * _viewProjection) : ClipBox.Anywhere);
        if (Ids3D.Recording) Ids3D.Add(mesh, firstIndex, indexCount, model, -1);
        if (SunShafts3D.Recording) SunShafts3D.Add(mesh, firstIndex, indexCount, model, -1);
        return true;
    }

    // A lit Mesh asset whose UVs sample texture (e.g. the one named by mesh.Texture, see
    // Mesh.LoadTexture), drawn right away with its own transform. tint.rgb multiplies the base
    // color by tint.a (0 = untinted). Falls back to the untextured lit3d draw without a
    // texture or without the textured shader. shift: as SkinnedMesh's. glow: how much of the light
    // of what shines on it goes into the glow round it (Glow3D); it looks the same itself.
    public static void Mesh(Mesh mesh, Texture? texture, in Matrix4x4 model, Color tint = default, float shift = 0f, float glow = 1f) =>
        Mesh(mesh, texture, model, tint, 0, mesh.Indices.Length, shift, glow);

    // An index range of a textured Mesh asset (e.g. its primitives, Mesh.Primitives: draw a
    // prop without its flame), like Mesh(mesh, texture, model, tint). Casts like the whole mesh
    // (its bounds), only the range's triangles.
    public static void Mesh(Mesh mesh, Texture? texture, in Matrix4x4 model, Color tint, int firstIndex, int indexCount, float shift = 0f, float glow = 1f)
    {
        MeshesAsked?.Add(mesh);
        if (_painting) texture ??= Graphics.WhiteTexture;       // the untextured shader takes no paint
        firstIndex = Math.Clamp(firstIndex, 0, mesh.Indices.Length);
        indexCount = Math.Clamp(indexCount, 0, mesh.Indices.Length - firstIndex);
        if (texture == null || _texturedShader == null)
        {
            if (DrawMesh(mesh.RenderMesh, indexCount, model, Middle(mesh, model), firstIndex, null, mesh.BoundsMin, mesh.BoundsMax))
            {
                RecordCaster(mesh.RenderMesh, firstIndex, indexCount, model, -1, mesh.BoundsMin, mesh.BoundsMax, 1f);
                RecordHidden(mesh.RenderMesh, firstIndex, indexCount, model, mesh.BoundsMin, mesh.BoundsMax);
            }
            return;
        }
        if (!Drawing || mesh.RenderMesh.Handle == nuint.Zero || indexCount == 0)
            return;

        Flush();

        if (!Matrix4x4.Invert(model, out var inverse))
            return;

        if (!CastOnly && InView(mesh.BoundsMin, mesh.BoundsMax, model))
        using (Graphics.PushState())
        {
            var dissolve = Dissolving && _texturedDissolveShader != null;
            Graphics.SetShader(dissolve ? _texturedDissolveShader! : _texturedShader);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(texture);
            Graphics.SetTextureFilter(texture.Filter);
            BindLights(dissolve ? _texturedDissolveLightSlot : _texturedLightSlot);
            BindShadows(dissolve ? _texturedDissolveShadows : _texturedShadows);
            BindShafts(dissolve ? _texturedDissolveShaftsSlot : _texturedShaftsSlot);
            BindSsao(dissolve ? _texturedDissolveSsaoSlot : _texturedSsaoSlot);
            var p = new TexturedLit3DParams { Lit = _params, Shine = mesh.Shines ? _shine : default, RimFrom = RimEven && Rim > 0f ? new Vector4(Middle(mesh, model), 1f) : default };
            p.Lit.Surface.Z = Gloss;
            p.Lit.Surface.W = shift;
            p.Lit.NormalToWorld = Matrix4x4.Transpose(inverse);
            p.Lit.Model = model;
            p.Lit.LightDirection.W = 0f;        // no grid on what moves
            p.Lit.Tint = new Vector4(tint.R, tint.G, tint.B, tint.A);
            BakedLight3D.Apply(ref p.Lit, Middle(mesh, model));
            if (_painting) p.Lit.Flash = Paint;
            Graphics.SetDrawParameters(p);
            Graphics.SetViewProjection(model * _viewProjection);
            Graphics.SetMesh(mesh.RenderMesh);
            Graphics.DrawElements(indexCount, firstIndex);
            if (Glow3D.Recording) Glow3D.Add(mesh.RenderMesh, firstIndex, indexCount, model, ((ITexture)texture).Handle, texture.Filter, shift: shift, glow: glow);
            if (Ssao3D.Recording) Ssao3D.Add(mesh.RenderMesh, firstIndex, indexCount, model, -1, Ssao3D.Occluding && mesh.BoundsMin != mesh.BoundsMax ? ClipBox.Of(mesh.BoundsMin, mesh.BoundsMax, model * _viewProjection) : ClipBox.Anywhere);
            if (Ids3D.Recording) Ids3D.Add(mesh.RenderMesh, firstIndex, indexCount, model, -1);
            if (SunShafts3D.Recording) SunShafts3D.Add(mesh.RenderMesh, firstIndex, indexCount, model, -1);
            RecordHidden(mesh.RenderMesh, firstIndex, indexCount, model, mesh.BoundsMin, mesh.BoundsMax);
        }
        if (DissolveCasts)
            RecordCaster(mesh.RenderMesh, firstIndex, indexCount, model, -1, mesh.BoundsMin, mesh.BoundsMax, 1f);
    }

    // A skinned mesh posed by skin (SkinnedMesh.ComputeSkin, one matrix per joint), textured
    // like Mesh(mesh, texture, ...), drawn right away with its own transform. Needs the
    // lit3d_skinned shader (Init); at most MaxSkinnedDrawsPerFrame per frame. shift is added to
    // the UVs' v: the same gradients from another row of a palette (a character's team colours).
    // indexCount: only the mesh's first indices (SkinnedMesh.PutFirst).
    public static void SkinnedMesh(SkinnedMesh mesh, Texture? texture, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> skin, Color tint = default, float shift = 0f, int indexCount = -1)
    {
        LastPaletteRow = -1;
        if (_watching && _active) Posed?.Invoke(mesh, model, skin);
        indexCount = indexCount < 0 ? mesh.Indices.Length : Math.Min(indexCount, mesh.Indices.Length);
        if (!Drawing || _skinnedShader == null || mesh.RenderMesh.Handle == nuint.Zero || indexCount == 0)
            return;
        // A palette shorter than the mesh's joints draws when it covers every joint the surface is
        // skinned by: a kit holding a prop of its own (bones after the body's) drawn with the
        // body's pose. The joints past the span are not uploaded.
        if (mesh.JointCount > global::NoZ.SkinnedMesh.MaxJoints)
            return;
        var jointCount = Math.Min(mesh.JointCount, skin.Length);
        if (jointCount < mesh.SkinJointCount)
            return;
        if (_paletteRowsUsed >= MaxSkinnedDrawsPerFrame)
        {
            if (!_paletteWarned)
            {
                _paletteWarned = true;
                Log.Warning($"Shapes3D: more than {MaxSkinnedDrawsPerFrame} skinned draws in a frame; the rest are skipped.");
            }
            return;
        }
        if (!Matrix4x4.Invert(model, out var inverse))
            return;

        Flush();

        var row = _paletteRowsUsed++;
        LastPaletteRow = row;
        var paletteRow = _paletteRows + row * PaletteWidth;
        for (var j = 0; j < jointCount; j++)
        {
            ref readonly var m = ref skin[j];
            paletteRow[j * 3 + 0] = new Vector4(m.M11, m.M21, m.M31, m.M41);
            paletteRow[j * 3 + 1] = new Vector4(m.M12, m.M22, m.M32, m.M42);
            paletteRow[j * 3 + 2] = new Vector4(m.M13, m.M23, m.M33, m.M43);
        }
        var texels = jointCount * PaletteTexelsPerJoint;
        _palettePendingTexels = Math.Max(_palettePendingTexels, texels);

        if (!CastOnly && SkinnedInView(mesh, model, skin, jointCount, out var center, out var radius))
        using (Graphics.PushState())
        {
            var dissolve = Dissolving && _skinnedDissolveShader != null;
            Graphics.SetShader(dissolve ? _skinnedDissolveShader! : _skinnedShader);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(texture ?? Graphics.WhiteTexture);
            Graphics.SetTextureFilter(texture?.Filter ?? TextureFilter.Linear);
            Graphics.SetTexture(_palette, PaletteSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, PaletteSlot);
            BindLights(dissolve ? _skinnedDissolveLightSlot : _skinnedLightSlot);
            BindShadows(dissolve ? _skinnedDissolveShadows : _skinnedShadows);
            BindShafts(dissolve ? _skinnedDissolveShaftsSlot : _skinnedShaftsSlot);
            BindSsao(dissolve ? _skinnedDissolveSsaoSlot : _skinnedSsaoSlot);
            var p = new SkinnedLit3DParams { Lit = _params, Skin = new Vector4(row, IslandWeights && mesh.HasNormalWeights ? 1f : 0f, 0, 0), Shine = mesh.Shines ? _shine : default, RimFrom = RimEven && Rim > 0f ? new Vector4(Middle(mesh, model, skin), 1f) : default };
            p.Lit.Surface.Z = Gloss;
            p.Lit.Surface.W = shift;
            p.Lit.NormalToWorld = Matrix4x4.Transpose(inverse);
            p.Lit.Model = model;
            p.Lit.Tint = new Vector4(tint.R, tint.G, tint.B, tint.A);
            BakedLight3D.Apply(ref p.Lit, center);
            if (_painting) p.Lit.Flash = Paint;
            Graphics.SetDrawParameters(p);
            Graphics.SetViewProjection(model * _viewProjection);
            Graphics.SetMesh(mesh.RenderMesh);
            Graphics.DrawElements(indexCount);
            if (Glow3D.Recording) Glow3D.AddSkinned(mesh.RenderMesh, indexCount, model, row);
            if (Ssao3D.Recording) Ssao3D.Add(mesh.RenderMesh, 0, indexCount, model, row, Ssao3D.Occluding ? ClipBox.Of(mesh, skin, model * _viewProjection) : ClipBox.Anywhere);
            if (Ids3D.Recording) Ids3D.Add(mesh.RenderMesh, 0, indexCount, model, row);
            if (SunShafts3D.Recording) SunShafts3D.Add(mesh.RenderMesh, 0, indexCount, model, row);
            if (HiddenOutline3D.Recording)
                HiddenOutline3D.Add(mesh.RenderMesh, 0, indexCount, model, row, center, radius);
        }
        // Animation moves the vertices off the rest pose box: a padded sphere.
        if (DissolveCasts)
            RecordCaster(mesh.RenderMesh, 0, indexCount, model, row, mesh.BoundsMin, mesh.BoundsMax, 1.5f);
    }

    // A drawn static mesh as part of the thing HiddenOutline3D records, if one is open.
    private static void RecordHidden(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, in Vector3 boundsMin, in Vector3 boundsMax)
    {
        if (!HiddenOutline3D.Recording) return;
        var center = Vector3.Transform((boundsMin + boundsMax) * 0.5f, model);
        var radius = boundsMax == boundsMin ? float.PositiveInfinity : (boundsMax - boundsMin).Length() * 0.5f * MaxScale(model);
        HiddenOutline3D.Add(mesh, firstIndex, indexCount, model, -1, center, radius);
    }

    // Submits the boxes, lines and quads added since the last flush as one draw over the shared
    // mesh, in the sort group set now. The other draws and End do it by themselves; a caller does
    // before it changes the sort group, so they stay in the one they were added in.
    public static void Flush()
    {
        if (_keeping != null) throw new InvalidOperationException(KeepTakes);
        var count = _indexCount - _batchFirstIndex;
        if (count <= 0 || _shader == null)
        {
            _batchFirstIndex = _indexCount;
            return;
        }

        // Draws are executed at Graphics.EndFrame and the mesh holds the frame's data then.
        // Vertices and indices are only appended within a frame, so the flush only names its
        // index range: End sends what was added since its last upload (UploadPending), once.
        // Sending everything so far on every flush copied the buffer once per skinned draw.
        var middle = BakedLight3D.Active ? MiddleOfShapes(_batchFirstIndex, count) : default;
        var (min, max) = (Vector3.Zero, Vector3.Zero);
        if (_blend == BlendMode.None && !_strips && (HiddenOutline3D.Recording || Ssao3D.Recording && Ssao3D.Occluding))
            BoundsOfShapes(_batchFirstIndex, count, out min, out max);
        DrawShapes(_mesh, _batchFirstIndex, count, middle, min, max);
        RecordCaster(_mesh, _batchFirstIndex, count, Matrix4x4.Identity, -1, default, default, 1f);

        _batchFirstIndex = _indexCount;
    }

    // Shapes of one blend mode, the frame's or kept ones. Their bounds are read only while an outline or occluders are recorded.
    private static void DrawShapes(in RenderMesh mesh, int first, int count, in Vector3 middle, in Vector3 min, in Vector3 max)
    {
        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader!);
            Graphics.SetBlendMode(_blend);
            if (_strips) Graphics.SetDepthMode(DepthMode.ReadOnly);
            BindLights(_shaderLightSlot);
            BindShadows(_shaderShadows);
            BindShafts(_shaderShaftsSlot);
            BindSsao(_shaderSsaoSlot);
            BindBaked(null);
            var p = _params;
            p.NormalToWorld = Matrix4x4.Identity;
            p.Model = Matrix4x4.Identity;
            SetGloss(ref p, false);
            if (BakedLight3D.Active)
                BakedLight3D.Apply(ref p, middle);
            Graphics.SetDrawParameters(p);
            Graphics.SetViewProjection(_viewProjection);
            Graphics.SetMesh(mesh);
            Graphics.DrawElements(count, first);
        }
        if (HiddenOutline3D.Recording && _blend == BlendMode.None && !_strips)
            RecordHidden(mesh, first, count, Matrix4x4.Identity, min, max);
        if (Ssao3D.Recording && _blend == BlendMode.None && !_strips)
            Ssao3D.Add(mesh, first, count, Matrix4x4.Identity, -1, Ssao3D.Occluding ? ClipBox.Of(min, max, _viewProjection) : ClipBox.Anywhere);
        if (Ids3D.Recording && _blend == BlendMode.None && !_strips)
            Ids3D.Add(mesh, first, count, Matrix4x4.Identity, -1);
        if (SunShafts3D.Recording && _blend == BlendMode.None && !_strips)
            SunShafts3D.Add(mesh, first, count, Matrix4x4.Identity, -1);
        if (Glow3D.Recording && _blend is (BlendMode.None or BlendMode.Additive))
            Glow3D.Add(mesh, first, count, Matrix4x4.Identity, adds: _blend == BlendMode.Additive);
    }

    private static void BoundsOfShapes(int firstIndex, int count, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue);
        max = new Vector3(float.MinValue);
        for (var i = firstIndex; i < firstIndex + count; i++)
        {
            var p = _vertices[_indices[i]].Position;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
    }

    // The middle of shapes about to be flushed (the mean of up to 64 of their corners).
    private static Vector3 MiddleOfShapes(int firstIndex, int count)
    {
        var sum = Vector3.Zero;
        var step = Math.Max(count / 64, 1);
        var taken = 0;
        for (var i = 0; i < count; i += step, taken++)
            sum += _vertices[_indices[firstIndex + i]].Position;
        return sum / taken;
    }

    // ------------------------------------------------------------------ view culling
    //
    // A mesh whose bounds lie wholly outside the camera's frustum draws nothing that can be
    // seen, so its visible draw is not submitted (its shadow caster still is: the shadow pass
    // culls by cascade). Only the four side planes: they also reject what is behind the
    // camera, and stay right for reversed or standard depth. The tests are conservative.

    private static Vector4 _cullLeft, _cullRight, _cullBottom, _cullTop;

    internal static void SetCullPlanes(in Matrix4x4 m)
    {
        // Row vectors: clip = (p, 1) * m, so each clip coordinate is p against a column.
        var cx = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var cy = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var cw = new Vector4(m.M14, m.M24, m.M34, m.M44);
        _cullLeft = NormalizePlane(cw + cx);
        _cullRight = NormalizePlane(cw - cx);
        _cullBottom = NormalizePlane(cw + cy);
        _cullTop = NormalizePlane(cw - cy);
    }

    private static Vector4 NormalizePlane(Vector4 p)
    {
        var length = new Vector3(p.X, p.Y, p.Z).Length();
        return length > 1e-12f ? p / length : new Vector4(0, 0, 0, 1);  // degenerate: keeps all
    }

    // Between Begin and End, test a world-space sphere against the side planes.
    // Conservative, so NaN keeps the draw.
    public static bool SphereInView(in Vector3 center, float radius)
    {
        var c = new Vector4(center, 1f);
        if (Vector4.Dot(_cullLeft, c) < -radius || Vector4.Dot(_cullRight, c) < -radius ||
            Vector4.Dot(_cullBottom, c) < -radius || Vector4.Dot(_cullTop, c) < -radius)
            return false;
        return true;
    }

    private static float MaxScale(in Matrix4x4 m) =>
        MathF.Sqrt(MathF.Max(new Vector3(m.M11, m.M12, m.M13).LengthSquared(),
            MathF.Max(new Vector3(m.M21, m.M22, m.M23).LengthSquared(), new Vector3(m.M31, m.M32, m.M33).LengthSquared())));

    // A box in model space under model.
    private static bool InView(in Vector3 boundsMin, in Vector3 boundsMax, in Matrix4x4 model)
    {
        if (boundsMax == boundsMin) return true;     // no bounds known
        var center = Vector3.Transform((boundsMin + boundsMax) * 0.5f, model);
        return SphereInView(center, (boundsMax - boundsMin).Length() * 0.5f * MaxScale(model));
    }

    // A posed skinned mesh: each vertex is a weighted sum of its rest position through its
    // joints' skin matrices, so it lies in the hull of the rest bounds' sphere (centre c,
    // radius r) carried by every joint: inside the box of the joints' c * skin grown by the
    // largest r * scale. The model origin is in the box too, for weights that sum below 1.
    // center, radius: the sphere round that box (world); an infinite radius where it has no bounds.
    private static bool SkinnedInView(SkinnedMesh mesh, in Matrix4x4 model, ReadOnlySpan<Matrix4x4> skin, int jointCount, out Vector3 center, out float radius)
    {
        center = model.Translation;
        radius = float.PositiveInfinity;
        if (mesh.BoundsMax == mesh.BoundsMin) return true;
        var c = (mesh.BoundsMin + mesh.BoundsMax) * 0.5f;
        var r = (mesh.BoundsMax - mesh.BoundsMin).Length() * 0.5f;
        var min = Vector3.Zero;
        var max = Vector3.Zero;
        var grow = 0f;
        for (var j = 0; j < jointCount; j++)
        {
            ref readonly var m = ref skin[j];
            var p = Vector3.Transform(c, m);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
            grow = MathF.Max(grow, r * MaxScale(m));
        }
        center = Vector3.Transform((min + max) * 0.5f, model);
        radius = ((max - min).Length() * 0.5f + grow) * MaxScale(model);
        return !float.IsFinite(radius) || SphereInView(center, radius);
    }

    // The vertices and indices added since the last call.
    private static void UploadMesh()
    {
        if (_indexCount == _uploadedIndexCount)
            return;
        if (_vertexCount > _uploadedVertexCount)
            Graphics.UpdateMeshVertices(_mesh, _uploadedVertexCount,
                new ReadOnlySpan<MeshVertex3D>(_vertices + _uploadedVertexCount, _vertexCount - _uploadedVertexCount));
        Graphics.UpdateMeshIndices(_mesh, _uploadedIndexCount,
            new ReadOnlySpan<uint>(_indices + _uploadedIndexCount, _indexCount - _uploadedIndexCount));
        _uploadedVertexCount = _vertexCount;
        _uploadedIndexCount = _indexCount;
    }

    // The joint palette rows written since the last call, as one region: draws are executed at
    // Graphics.EndFrame, so the rows only have to be there by then (End, before the frame ends).
    private static void UploadPending()
    {
        UploadMesh();
        if (_paletteRowsUsed > _paletteRowsUploaded && _palettePendingTexels > 0)
        {
            Graphics.Driver.UpdateTextureRegion(
                _palette,
                new RectInt(0, _paletteRowsUploaded, _palettePendingTexels, _paletteRowsUsed - _paletteRowsUploaded),
                new ReadOnlySpan<byte>(_paletteRows, PaletteWidth * MaxSkinnedDrawsPerFrame * sizeof(Vector4)),
                PaletteWidth);
        }
        _paletteRowsUploaded = _paletteRowsUsed;
        _palettePendingTexels = 0;
    }

    // Box from a center and three half-axis vectors. Flat faces: 4 vertices per face.
    private static void AddBox(in Vector3 c, in Vector3 ax, in Vector3 ay, in Vector3 az, Color color, float emission)
    {
        if (!Adding || !Reserve(24, 36))
            return;

        // Faces outward: +X, -X, +Y, -Y, +Z, -Z, each as (normal axis, u axis, v axis) with
        // u x v along the normal so the winding matches the normal.
        AddFace(c, ax, ay, az, color, emission);
        AddFace(c, -ax, az, ay, color, emission);
        AddFace(c, ay, az, ax, color, emission);
        AddFace(c, -ay, ax, az, color, emission);
        AddFace(c, az, ax, ay, color, emission);
        AddFace(c, -az, ay, ax, color, emission);
    }

    // Room for a shape in the shared buffers. SoftStrips draw apart from the shapes that write depth.
    private static bool Reserve(int vertices, int indices, bool strip = false)
    {
        if (strip != _strips)
        {
            Flush();
            _strips = strip;
        }
        if (_vertexCount + vertices <= _maxVertices && _indexCount + indices <= _maxIndices)
            return true;
        if (!_overflowWarned)
        {
            _overflowWarned = true;
            Log.Warning("Shapes3D: frame capacity exhausted; increase Init maxVertices/maxIndices.");
        }
        return false;
    }

    private static void AddFace(in Vector3 c, in Vector3 n, in Vector3 u, in Vector3 v, Color color, float emission) =>
        AddQuad(c + n, n.LengthSquared() > 0 ? Vector3.Normalize(n) : Vector3.UnitY, u, v, color, emission);

    private static void AddQuad(in Vector3 center, in Vector3 normal, in Vector3 u, in Vector3 v, Color color, float emission)
    {
        // Flip v when u x v points against the normal, so every face winds the same way around it.
        var vv = Vector3.Dot(Vector3.Cross(u, v), normal) < 0 ? -v : v;
        AddCorners(center - u - vv, center + u - vv, center + u + vv, center - u + vv, normal, color, emission);
    }

    private static void AddCorners(in Vector3 p0, in Vector3 p1, in Vector3 p2, in Vector3 p3, in Vector3 normal, Color color, float emission)
    {
        if (_painting) (color, emission) = (PaintColor.WithAlpha(color.A), Flat);
        var rgba = new Vector4(color.R, color.G, color.B, color.A);

        var b = (uint)_vertexCount;
        _vertices[_vertexCount++] = new MeshVertex3D(p0, normal, default, new Vector2(0, 0), rgba, default, default, emission);
        _vertices[_vertexCount++] = new MeshVertex3D(p1, normal, default, new Vector2(1, 0), rgba, default, default, emission);
        _vertices[_vertexCount++] = new MeshVertex3D(p2, normal, default, new Vector2(1, 1), rgba, default, default, emission);
        _vertices[_vertexCount++] = new MeshVertex3D(p3, normal, default, new Vector2(0, 1), rgba, default, default, emission);

        // Counter-clockwise around the normal; the pipeline does not cull, so winding only
        // matters for consistency.
        _indices[_indexCount++] = b;
        _indices[_indexCount++] = b + 1;
        _indices[_indexCount++] = b + 2;
        _indices[_indexCount++] = b + 2;
        _indices[_indexCount++] = b + 3;
        _indices[_indexCount++] = b;
    }
}
