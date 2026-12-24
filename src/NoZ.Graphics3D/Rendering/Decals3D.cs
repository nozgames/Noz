//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Projected ground decals: marks that lie on whatever surface is under them (stair treads,
//  slopes, the floor below a ledge) instead of a flat disc floating at one height. Each decal
//  is a box (half extent in x/z, a height range below and above its center); the "decal3d"
//  shader (assets/shader/decal3d.hlsl) reads the depth drawn so far, rebuilds the world
//  position of every pixel inside the box and shades the up-facing surfaces there with the
//  decal's pattern, worked out in the decal's own XZ plane in meters.
//
//  Frame use (no allocation; a fixed pool of MaxDecals a frame, MaxLayers each):
//
//      // any time before Draw, e.g. from the effects that own them:
//      if (Decals3D.Begin(center, extent: 3f, below: 0.6f, above: 1.2f))
//      {
//          Decals3D.Layer(0f, 2.5f, fill);                                 // a disc
//          Decals3D.Layer(2.4f, 2.6f, edge, emission: 1.6f, minPixels: 2f);  // a ring on top
//          Decals3D.Dashes(12, 0.5f, spin);                                  // ...dashed
//          Decals3D.Layer(0.3f, 2.2f, crack, emission: 2f, minPixels: 1f);   // another layer...
//          Decals3D.Pattern(DecalPattern.Cracks, length, seed, width);     // ...as radial cracks
//      }
//      // once, after the opaque surfaces that should receive them and before what shouldn't:
//      Decals3D.Draw(viewProjection, cameraPosition, sortGroup);
//
//  Draw records a depth copy (Graphics.CopyPassDepth) and one draw per decal (premultiplied
//  alpha, no depth test, no depth write), in sortGroup: give the receivers a lower sort group
//  and everything that must not receive (characters, props, effects, the view model) a higher
//  one, then decals added late in the frame still land between them. Without the shader or a
//  driver that can copy depth, IsAvailable is false and callers draw their own fallback.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

// What a layer draws (each layer has its own; Begin's is the default). Every pattern is worked
// out in the decal's own frame in meters (yaw turns it: local +x is (cos yaw, sin yaw) in world
// x/z), uses the layer's colour, emission, feather and minimum width in pixels, and takes up to
// three parameters a, b, c (Decals3D.Pattern).
public enum DecalPattern
{
    // Concentric bands from inner to outer radius (inner 0: a disc), optionally dashed
    // (Decals3D.Dashes); Decals3D.Noise roughens their radii. No parameters.
    Rings = 0,

    // Jagged cracks running out from the middle: 6 + round(2 * outer / 1.06) of them, each three
    // segments thinning outward, from inner to outer radius (the full reach). a: how far they
    // have grown (m from the center), b: seed, c: width (m) at the middle (the outer segment is
    // 0.4 of it). A wider, fainter, feathered layer of the same cracks is their glow.
    Cracks = 1,

    // Three parallel slashes along local +x, tapered at both ends (a claw's rake), spaced
    // 0.26 * outer apart, about 1.7 * outer long, centered on the decal. a: reach 0..1 (they
    // grow from the back toward +x), b: width (m) at the middle, c: seed.
    ClawGouges = 2,

    // A dark hole of outer radius with a ragged, feathered edge, a denser core and a slowly
    // turning churned texture. a: stretch along local +x (1: round), b: seed, c: the churn's
    // rotation (rad).
    EarthHole = 3,

    // A rectangle: a: half its length along local +x, b: half its width, c: its centre along
    // local +x. The layer's inner/outer are insets from its boundary (0 to a width: its border;
    // 0 to more than the shape: all of it); feather and minimum width as for rings.
    Box = 4,

    // A sector round the center facing local +x: a: its half angle (rad, under pi), b: its
    // radius. Inner/outer are insets from its boundary, as for Box.
    Sector = 5,

    // A blast's soot: darkest in the middle, thinning out along soft rays of uneven length, its rim
    // broken into specks. band.y its reach (the longest ray). a: how far it has grown 0..1,
    // b: seed (keep it small, under 100), c: stretch along local +x (1: round).
    Burst = 6,

    // The same blast as flat shapes with hard edges: nine straight-sided rays of uneven length round
    // one body and loose diamonds beyond them, one tone. Its parameters are Burst's; no feather.
    Star = 7,
}

[StructLayout(LayoutKind.Sequential)]
public struct DecalLayer
{
    public Vector4 Color;       // rgb, a
    public Vector4 Band;        // inner radius (m), outer radius (m), emission, feather (m)
    public Vector4 Style;       // dashes (0 solid), duty 0..1, dash rotation (rad), min width (px)
    public Vector4 Shape;       // pattern parameters a, b, c; w: the pattern (DecalPattern)
}

[InlineArray(Decals3D.MaxLayers)]
public struct DecalLayers
{
    private DecalLayer _layer;
}

// The draw parameters after the 80-byte globals prefix (decal3d.hlsl's cbuffer globals).
[StructLayout(LayoutKind.Sequential)]
public struct DecalParams
{
    public Matrix4x4 InverseViewProjection;
    public Vector4 Center;      // xyz: center, w: half extent in x/z (m)
    public Vector4 Box;         // below (m), above (m), cos yaw, sin yaw
    public Vector4 Shape;       // noise amount, noise scale (1/m), seed, layer count
    public Vector4 View;        // xyz: camera position, w: pattern
    public Vector4 Up;          // xyz: the box's up (BeginOriented: a surface normal), w: 1 oriented, 0 a ground decal
    public Vector4 Light;       // Painted: the baked light on the surface, w: 1 = take the light there
    public Vector4 Lamps;       // ... how much of each lamp channel reaches it
    public DecalLayers Layers;
}

public static unsafe class Decals3D
{
    public const string ShaderName = "decal3d";
    public const int MaxDecals = 128;      // ground marks plus the bullet holes (ClientGame.RifleFx.cs keeps at most 64)
    public const int MaxLayers = 6;

    private static readonly DecalParams[] _decals = new DecalParams[MaxDecals];
    private static int _count;
    private static int _droppedWarned;
    private static Shader? _shader;
    private static RenderMesh _cube;
    private static int _depthSlot = -1;
    private static int _lightSlot = -1;
    private static int _shadowSlot = -1, _baseShadowSlot = -1;

    // Decals drawn by the last Draw, and how many Begin refused since (the pool was full).
    public static int LastDrawn { get; private set; }
    public static int Dropped { get; private set; }
    public static int Pending => _count;

    // Off: Begin refuses, so callers draw their fallback (comparisons, diagnostics).
    public static bool Enabled { get; set; } = true;

    public static bool IsAvailable => Enabled && _shader != null && _cube.Handle != nuint.Zero && _depthCopy;

    private static bool _depthCopy;     // the driver can copy depth (Graphics.CopyPassDepth)

    // After the graphics driver is up: shader is the loaded decal3d shader (not owned).
    public static void Init(Shader shader)
    {
        Shutdown();
        if (sizeof(DecalParams) > Graphics.MaxDrawParameterBytes || (sizeof(DecalParams) & 15) != 0)
            throw new InvalidOperationException($"Decals3D: DecalParams is {sizeof(DecalParams)} bytes.");
        _shader = shader;
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.Premultiplied, PipelineTarget.Scene);
        _depthCopy = Graphics.Driver.PassDepthCopyTexture != nuint.Zero;
        _depthSlot = Shapes3D.FindTextureSlot(shader, "scene_depth");
        _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
        _shadowSlot = Shapes3D.FindTextureSlot(shader, "shadow_map");
        _baseShadowSlot = Shapes3D.FindTextureSlot(shader, "shadow_base");

        // The unit cube [-1, 1]^3, four vertices per face with the face's outward normal (the
        // vertex stage drops the faces turned to the camera).
        Span<MeshVertex3D> vertices = stackalloc MeshVertex3D[24];
        Span<ushort> indices = stackalloc ushort[36];
        var v = 0;
        var k = 0;
        for (var axis = 0; axis < 3; axis++)
        {
            for (var sign = -1; sign <= 1; sign += 2)
            {
                // Unit axes picked by index, not written through Vector3's indexer: on osx-arm64
                // (.NET 10) `v[i] = x` with a variable index set the wrong component.
                var n = Axis(axis) * sign;
                var u = Axis((axis + 1) % 3);
                var w = Axis((axis + 2) % 3);
                var b = (ushort)v;
                vertices[v++] = new MeshVertex3D(n - u - w, n, default, default, Vector4.One, default, default, 0f);
                vertices[v++] = new MeshVertex3D(n + u - w, n, default, default, Vector4.One, default, default, 0f);
                vertices[v++] = new MeshVertex3D(n + u + w, n, default, default, Vector4.One, default, default, 0f);
                vertices[v++] = new MeshVertex3D(n - u + w, n, default, default, Vector4.One, default, default, 0f);
                indices[k++] = b; indices[k++] = (ushort)(b + 1); indices[k++] = (ushort)(b + 2);
                indices[k++] = (ushort)(b + 2); indices[k++] = (ushort)(b + 3); indices[k++] = b;
            }
        }
        _cube = Graphics.CreateMesh<MeshVertex3D>(24, 36, Platform.BufferUsage.Static, "Decals3D");
        Graphics.UpdateMesh<MeshVertex3D>(_cube, vertices, indices);
    }

    private static Vector3 Axis(int i) => i == 0 ? Vector3.UnitX : i == 1 ? Vector3.UnitY : Vector3.UnitZ;

    public static void Shutdown()
    {
        if (_cube.Handle != nuint.Zero)
            Graphics.DestroyMesh(_cube);
        _cube = default;
        _shader = null;
        _count = 0;
    }

    // Starts a decal at center (a point on the surface it lies on): extent is the box's half
    // size in x/z (patterns reach at most this far), below/above how far under and over the
    // center surfaces receive it, yaw (radians) turns the pattern. False when unavailable or
    // the frame's pool is full; Layer/Noise/Dashes then do nothing.
    public static bool Begin(in Vector3 center, float extent, float below, float above, float yaw = 0f, DecalPattern pattern = DecalPattern.Rings)
    {
        _open = false;
        if (!IsAvailable || extent <= 0f)
            return false;
        if (_count >= MaxDecals)
        {
            Dropped++;
            if (_droppedWarned++ == 0)
                Log.Warning($"Decals3D: more than {MaxDecals} decals in a frame; the rest are dropped.");
            return false;
        }
        ref var d = ref _decals[_count++];
        _layerOpen = false;
        d.Center = new Vector4(center, extent);
        d.Box = new Vector4(MathF.Max(below, 0f), MathF.Max(above, 0f), MathF.Cos(yaw), MathF.Sin(yaw));
        d.Shape = Vector4.Zero;
        d.View = new Vector4(0f, 0f, 0f, (float)pattern);
        d.Up = Vector4.Zero;
        d.Light = d.Lamps = Vector4.Zero;
        _open = true;
        return true;
    }

    // A decal on any surface (a bullet hole on a wall, a ceiling, a floor): the box's up is
    // normal (the surface's, pointing out of it), extent its half size across the surface,
    // below/above how far into and out of it surfaces receive it; only surfaces facing about
    // the same way take it (no stair risers). The pattern is worked out across the surface.
    public static bool BeginOriented(in Vector3 center, in Vector3 normal, float extent, float below, float above, float yaw = 0f, DecalPattern pattern = DecalPattern.Rings)
    {
        if (!Begin(center, extent, below, above, yaw, pattern))
            return false;
        var n = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitY;
        _decals[_count - 1].Up = new Vector4(n, 1f);
        return true;
    }

    // The open decal is paint on the surface (blood, a scorch, a bullet hole): in a level with baked
    // light it is as dark as the surface (colours are picked for an open sunlit floor). Without this,
    // and in any other level, the colours are drawn as they are, so a telegraph reads everywhere.
    public static void Painted()
    {
        if (!_open) return;
        ref var d = ref _decals[_count - 1];
        var up = d.Up.W > 0.5f ? new Vector3(d.Up.X, d.Up.Y, d.Up.Z) : Vector3.UnitY;
        var at = new Vector3(d.Center.X, d.Center.Y, d.Center.Z) + up * 0.3f;
        if (BakedLight3D.TrySample(at, up, out var light, out var lamps))
        {
            d.Light = new Vector4(light, 1f);
            d.Lamps = lamps;
        }
    }

    private static bool _open;
    private static bool _layerOpen;     // the last Layer call added one (Dashes/Pattern change it)

    // Roughens every radius of the open decal by value noise: amount is a fraction of the
    // radius (0.3: +-30 %), scale the noise's frequency (1/m), seed shifts it.
    public static void Noise(float amount, float scale, float seed)
    {
        if (!_open) return;
        ref var d = ref _decals[_count - 1];
        d.Shape = new Vector4(amount, scale, seed, d.Shape.W);
    }

    // Adds a layer on top of the open decal's earlier ones: a band from inner to outer radius
    // (m; inner 0 is a disc), color (alpha its opacity), emission (1: the colour unlit, more:
    // brighter, 0: the colour as is), feather (soft edges, m), minPixels (the band is never
    // thinner than that on screen).
    public static void Layer(float inner, float outer, Color color, float emission = 1f, float feather = 0f, float minPixels = 0f)
    {
        _layerOpen = false;
        if (!_open || outer <= inner || color.A <= 0f) return;
        ref var d = ref _decals[_count - 1];
        var count = (int)d.Shape.W;
        if (count >= MaxLayers) return;
        d.Layers[count] = new DecalLayer
        {
            Color = new Vector4(color.R, color.G, color.B, color.A),
            Band = new Vector4(MathF.Max(inner, 0f), outer, emission, MathF.Max(feather, 0f)),
            Style = new Vector4(0f, 0.5f, 0f, MathF.Max(minPixels, 0f)),
            Shape = new Vector4(0f, 0f, 0f, d.View.W),
        };
        d.Shape.W = count + 1;
        _layerOpen = true;
    }

    // Turns the last layer into pattern with its parameters a, b, c (see DecalPattern); its
    // inner/outer radius, colour, emission, feather and minimum width keep their meaning.
    public static void Pattern(DecalPattern pattern, float a = 0f, float b = 0f, float c = 0f)
    {
        if (!_open || !_layerOpen) return;
        ref var d = ref _decals[_count - 1];
        d.Layers[(int)d.Shape.W - 1].Shape = new Vector4(a, b, c, (float)pattern);
    }

    // Dashes the last layer: count dashes round the circle, duty 0..1 of each one drawn,
    // rotation (radians) turns them (spin them by changing it over time).
    public static void Dashes(int count, float duty, float rotation)
    {
        if (!_open || !_layerOpen) return;
        ref var d = ref _decals[_count - 1];
        var last = (int)d.Shape.W - 1;
        if (last < 0) return;
        ref var layer = ref d.Layers[last];
        layer.Style = new Vector4(MathF.Max(count, 0), Math.Clamp(duty, 0f, 1f), rotation, layer.Style.W);
    }

    // Draws the decals added since the last Draw and empties the pool: a depth copy, then one
    // draw each, all in sortGroup (see the top of the file). Call inside the depth-enabled
    // scene pass (or render texture pass) the decals belong to.
    public static void Draw(in Matrix4x4 viewProjection, in Vector3 cameraPosition, int sortGroup)
    {
        var count = _count;
        _count = 0;
        _open = false;
        LastDrawn = 0;
        if (count == 0 || _shader == null || _cube.Handle == nuint.Zero)
            return;
        if (!Matrix4x4.Invert(viewProjection, out var inverse))
            return;

        using (Graphics.PushState())
        {
            Graphics.SetSortGroup(sortGroup);
            var depth = Graphics.CopyPassDepth();
            if (depth == nuint.Zero)
                return;
            Graphics.SetShader(_shader);
            Graphics.SetBlendMode(BlendMode.Premultiplied);
            if (_depthSlot >= 0)
            {
                Graphics.SetTexture(depth, _depthSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _depthSlot);
            }
            if (_lightSlot >= 0)
            {
                var lights = Lights3D.Texture;
                Graphics.SetTexture(lights != nuint.Zero ? lights : ((ITexture)Graphics.WhiteTexture).Handle, _lightSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _lightSlot);
            }
            Shapes3D.BindShadows(_shadowSlot, _baseShadowSlot);
            Graphics.SetViewProjection(viewProjection);
            Graphics.SetMesh(_cube);
            for (var i = 0; i < count; i++)
            {
                ref var d = ref _decals[i];
                if (d.Shape.W < 1f) continue;
                d.InverseViewProjection = inverse;
                d.View = new Vector4(cameraPosition, d.View.W);
                Graphics.SetDrawParameters(d);
                Graphics.DrawElements(36);
                LastDrawn++;
            }
            Graphics.ClearDrawParameters();
        }
    }

    // Drops what was added without drawing it (a frame that draws no world).
    public static void Clear()
    {
        _count = 0;
        _open = false;
    }
}
