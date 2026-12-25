//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Sun shadows for the lit3d shaders: up to four cascades of an orthographic depth map seen
//  from the level environment's sun, sampled in lighting3d.hlsli with a smooth, deterministic
//  filter (no per-pixel noise) and a narrow, contact-hardening penumbra.
//
//  One depth-only render texture (TextureFormat.Depth32F) holds the cascades side by side
//  (resolution x resolution each). Each cascade covers a slice of the camera frustum, ending
//  at the quality's split fractions of the shadow distance (6, 16, 36 and 80 m at High and the
//  default 80 m); each slice starts BlendBand of the previous slice's span before that one
//  ends, and the shader blends the two over the overlap. At High, a 70 degree vertical field
//  of view and 16:9 a texel is about 0.8, 2.2, 5 and 11 cm.
//
//  Quality (the player's graphics setting, ShadowQuality; taken at the next Prepare, which
//  remakes the map when its size changes):
//      High    4 cascades, 2048^2 each, the level's shadow distance (80 m by default)
//      Medium  4 cascades, 1024^2 each, 0.75 of it (60 m), the same split fractions
//      Low     2 cascades, 1024^2 each, 0.4375 of it (35 m), split at 0.2 (7 m)
//      Off     no map, no pass, no lookups
//  The shaders always take four cascades: with two, the splits past the last real one are far
//  beyond the shadow distance, so no pixel picks or blends into them (no shader branch, High
//  runs the same code as before). Penumbra widths are meters (MinPenumbra..MaxPenumbra) and
//  the biases are texels of each cascade times its texel size, so a coarser map keeps the same
//  soft edges in the world and the same bias relative to its texels.
//
//  Stable cascades (no shimmer when the camera moves or turns): each slice is wrapped in its
//  bounding sphere, whose radius depends only on the field of view and the slice's depths, so
//  it does not change as the camera turns; the light's view has a fixed orientation for the
//  sun; and the sphere's center is snapped to whole shadow texels in that view, so moving the
//  camera moves the map by whole texels. Depth spans the level's bounds toward the sun (plus a
//  margin), so casters outside the slice still cast into it.
//
//  Frame use (Environment3D.Update calls Prepare; the client does the rest):
//      Environment3D.Update(view, projection, cameraPosition, time);   // fits the cascades
//      Shapes3D.Begin(viewProjection);
//      Shapes3D.CastShadows = true;     // world draws from here on are casters too
//      ... level, props, characters ...
//      Shapes3D.CastShadows = false;    // effects, view model: no shadow
//      Shapes3D.End();
//      Shadows3D.Render();              // the depth pass (sorted before the scene pass)
//
//  Casters are recorded by Shapes3D (mesh, index range, model matrix, palette row for skinned
//  meshes) and drawn again into each cascade they touch with the same shaders' vertex stage
//  (a depth-only pass runs no pixel stage). Nothing allocates per frame.
//
//  Levels without an environment, or with no sun, no shadow strength or the toggle off, get
//  no pass and the shaders skip the lookup (the constants' strength is 0).
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

// One cascade as fitted for a frame.
public struct ShadowCascade
{
    public Matrix4x4 ViewProjection;    // world -> light clip: x, y -1..1 over the cascade, z 0..1 (near the sun .. far)
    public Vector3 Center;              // the slice's bounding sphere (world)
    public float Radius;
    public float TexelSize;             // meters per shadow texel
    public float DepthRange;            // meters from depth 0 to depth 1
    public float SplitNear;             // view depths of the slice
    public float SplitFar;
}

// A draw recorded while Shapes3D.CastShadows is on.
[StructLayout(LayoutKind.Sequential)]
public struct ShadowCaster
{
    public RenderMesh Mesh;
    public int FirstIndex;
    public int IndexCount;
    public int PaletteRow;              // -1: static (lit3d); else the skinned draw's joint palette row
    public Matrix4x4 Model;
    public Vector3 BoundsCenter;        // world
    public float BoundsRadius;          // <= 0: unknown, drawn into every cascade
    public Vector3 BoundsExtents;       // world, half the box around the caster's (transformed) bounds
}

// The player's shadow setting (Shadows3D.Quality).
public enum ShadowQuality : byte
{
    Off,
    Low,
    Medium,
    High,
}

// How a lit pixel looks the shadow up (Shadows3D.Filter).
public enum ShadowFilter : byte
{
    One,        // one read: an edge a texel wide
    Small,      // four: an edge three texels wide, as soft everywhere
    Full,       // sixteen: sharp where the blocker is near, softer with its distance
}

public static class ShadowCascades
{
    // The most cascades (the shaders' and the constants'); a quality may use fewer.
    public const int Count = 4;

    // The sun's view: looking along the direction its light travels, with a fixed up, so the
    // texel grid stays put in the world for a given sun.
    public static Matrix4x4 LightView(in Vector3 sunDirection)
    {
        var dir = Vector3.Normalize(sunDirection);
        var up = MathF.Abs(dir.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY;
        return Matrix4x4.CreateLookAt(Vector3.Zero, dir, up);
    }

    // Smallest sphere around the frustum slice [near, far] whose center lies on the view axis:
    // returns the center's view depth and the radius. tanX, tanY: half extents of the frustum
    // at depth 1 (1 / projection.M11, 1 / projection.M22). Depends on nothing that turns.
    public static void SliceSphere(float near, float far, float tanX, float tanY, out float centerDepth, out float radius)
    {
        var k2 = tanX * tanX + tanY * tanY;
        var z = 0.5f * (far + near) * (1f + k2);
        if (z >= far)
        {
            centerDepth = far;
            radius = far * MathF.Sqrt(k2);
            return;
        }
        centerDepth = z;
        radius = MathF.Sqrt((z - near) * (z - near) + near * near * k2);
    }

    // Fits one cascade. cameraPosition, cameraForward: the world camera. sceneMin/Max: what can
    // cast (the level's bounds); equal (zero) when unknown. resolution: texels per side.
    public static ShadowCascade Fit(
        in Vector3 cameraPosition, in Vector3 cameraForward, float tanX, float tanY,
        float splitNear, float splitFar, in Matrix4x4 lightView, int resolution,
        in Vector3 sceneMin, in Vector3 sceneMax)
    {
        SliceSphere(splitNear, splitFar, tanX, tanY, out var centerDepth, out var radius);
        // Whole 1/16 m, so float noise in the inputs never changes the size.
        radius = MathF.Ceiling(radius * 16f) / 16f;
        var center = cameraPosition + cameraForward * centerDepth;

        var texel = 2f * radius / resolution;
        var c = Vector3.Transform(center, lightView);
        var cx = MathF.Floor(c.X / texel) * texel;
        var cy = MathF.Floor(c.Y / texel) * texel;

        // Light view looks down -Z: nearer the sun is larger z. Receivers end at the sphere's
        // far side; casters start at the scene's (or the sphere's) side toward the sun.
        var zFarSide = c.Z - radius;
        var zSunSide = c.Z + radius;
        if (sceneMax != sceneMin)
        {
            for (var i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) != 0 ? sceneMax.X : sceneMin.X, (i & 2) != 0 ? sceneMax.Y : sceneMin.Y, (i & 4) != 0 ? sceneMax.Z : sceneMin.Z);
                zSunSide = MathF.Max(zSunSide, Vector3.Transform(corner, lightView).Z);
            }
            zSunSide += 10f;    // things above the level (a jump, a tall enemy)
        }
        else
        {
            zSunSide += 100f;
        }

        var projection = Matrix4x4.CreateOrthographicOffCenter(cx - radius, cx + radius, cy - radius, cy + radius, -zSunSide, -zFarSide);
        return new ShadowCascade
        {
            ViewProjection = lightView * projection,
            Center = center,
            Radius = radius,
            TexelSize = texel,
            DepthRange = zSunSide - zFarSide,
            SplitNear = splitNear,
            SplitFar = splitFar,
        };
    }

    // Slice i ends at fractions[i] * distance (the last at distance) and starts blendBand of the
    // span between the two previous ends (0 before the first) before slice i - 1 ends; slice 0
    // starts at the camera's near plane. One slice per fraction; nears, fars: as many values.
    public static void Splits(float near, float distance, ReadOnlySpan<float> fractions, float blendBand, Span<float> nears, Span<float> fars)
    {
        var count = fractions.Length;
        for (var i = 0; i < count; i++)
        {
            var previousFar = i > 0 ? fars[i - 1] : near;
            var previousStart = i > 1 ? fars[i - 2] : 0f;
            nears[i] = i == 0 ? near : previousFar - blendBand * (previousFar - previousStart);
            fars[i] = i == count - 1 ? MathF.Max(distance, previousFar + 1f) : MathF.Max(distance * fractions[i], previousFar + 0.5f);
        }
    }

    // A quality's cascades: how many, texels per side, the share of the level's shadow distance
    // they cover and where each ends (fractions of that distance). Off: none.
    public static int CascadeCount(ShadowQuality quality) => quality switch
    {
        ShadowQuality.High or ShadowQuality.Medium => 4,
        ShadowQuality.Low => 2,
        _ => 0,
    };

    public static int Resolution(ShadowQuality quality) => quality == ShadowQuality.High ? 2048 : 1024;

    public static float DistanceScale(ShadowQuality quality) => quality switch
    {
        ShadowQuality.Medium => 0.75f,
        ShadowQuality.Low => 0.4375f,
        _ => 1f,
    };

    public static ReadOnlySpan<float> SplitFractions(ShadowQuality quality) =>
        quality == ShadowQuality.Low ? _lowFractions : _fractions;

    private static readonly float[] _fractions = [0.075f, 0.2f, 0.45f, 1f];
    private static readonly float[] _lowFractions = [0.2f, 1f];

    // The view depth the shaders get for a split past the last real cascade: beyond any shadow
    // distance by so much that no pixel reaches it or the blend band before it.
    public const float UnusedSplit = 1e6f;
}

public static unsafe partial class Shadows3D
{
    public const int MaxCasters = 2048;
    // Each cascade starts this fraction of the previous one's span before it ends; the shader
    // blends the two over that overlap.
    public const float BlendBand = 0.12f;
    // Penumbra width at softness 1 (meters): the smallest (at contact), growth per meter between
    // blocker and receiver, and the largest. The softness scales all three. The filter is at
    // most 7 texels wide, so in the nearest cascade (texels under 1 cm at High) the widest is
    // about 6 cm: shapes near the camera stay crisp.
    public const float MinPenumbra = 0.03f;
    public const float PenumbraPerMeter = 0.02f;
    public const float MaxPenumbra = 0.25f;
    // Biases in shadow texels of each cascade, times the environment's bias scales: a constant
    // depth bias and an offset along the surface normal. The receiver plane (from the screen
    // derivatives of the position) handles slopes, so both stay small.
    public const float DepthBiasTexels = 1.0f;
    public const float NormalBiasTexels = 1.0f;

    private static RenderTexture? _map;
    private static int _gpuSection = -1;        // FrameProfiler's "shadows"
    private static ShadowCaster* _casters;
    private static int _casterCount;
    private static bool _overflowWarned;
    private static Vector3 _sceneMin, _sceneMax;
    private static readonly ShadowCascade[] _cascades = new ShadowCascade[ShadowCascades.Count];
    private static readonly float[] _splitNears = new float[ShadowCascades.Count];
    private static readonly float[] _splitFars = new float[ShadowCascades.Count];
    private static Matrix4x4 _lightView;
    private static bool _active;
    private static ShadowQuality _mapQuality;   // what the map was made for
    private static bool _mapStatic;             // the fixed map's atlases (Shadows3D.Static.cs), or the cascades
    private static int _cascadeCount = ShadowCascades.Count;
    private static int _resolution = 2048;
    private static int _mapChanges;
    private static float _strength, _distance, _softness, _bias, _normalBias;
    private static int _drawn;
    private static readonly int[] _cascadeTriangles = new int[ShadowCascades.Count];
    // Per cascade, in the light's view: the box around what its receivers can read (Prepare).
    private static readonly Vector3[] _readMin = new Vector3[ShadowCascades.Count];
    private static readonly Vector3[] _readMax = new Vector3[ShadowCascades.Count];
    private static bool _readValid;

    // Off: no pass and no lookups (the `shadows` toggle).
    public static bool Enabled { get; set; } = true;
    // The player's setting: taken at the next Prepare (remaking the map when its size changes;
    // Off frees it). High is the look every level is made with.
    public static ShadowQuality Quality { get; set; } = ShadowQuality.High;
    // What a lit pixel costs, which is most of a shadow's cost: the map's size changes little of it.
    public static ShadowFilter Filter => Quality switch
    {
        ShadowQuality.High => ShadowFilter.Full,
        ShadowQuality.Medium => ShadowFilter.Small,
        _ => ShadowFilter.One,
    };
    // The cascades and texels per side in use (the quality the map was last made for).
    public static int CascadeCount => _cascadeCount;
    public static int Resolution => _resolution;
    // Times the map was remade for a new quality (a frame that does it allocates: one object).
    public static int MapChanges => _mapChanges;
    // Casters culled by their boxes against what each cascade's receivers read (on), or by
    // their spheres against the cascade's sphere only (off, as before: the same image, more
    // triangles; `shadows cull 0|1`, the level then casting in its coarse chunks).
    public static bool CullToReceivers { get; set; } = true;
    // A character's own draws (Shapes3D.Rim > 0; lighting3d.hlsli env_sun_shadow_skin) look the sun's shadow up so many metres
    // toward the sun and straight across its ray. Normals may light a whole plane of a body in one tone while some of its
    // triangles turn from the sun: those stood in their own shadow and showed one by one. It has to be more than such a plane is
    // uneven, along the sun's ray, and less than what should still cast on the body is off it (a cap's bill, an arm); what is
    // nearer casts nothing on it, a sheet of a wall thinner than this either. The default suits a person's size. 0: looked up where it is.
    public static float OwnSkin { get; set; } = DefaultOwnSkin;
    public const float DefaultOwnSkin = 0.05f;
    // Diagnostics: no ambient, so what the sun doesn't reach is black (`shadows debug`).
    public static bool Debug { get; set; }
    public static bool IsInitialized => _map != null;
    // True for this frame after Prepare: the map is drawn and sampled.
    public static bool Active => _active;
    public static nuint Texture => _map?.Handle ?? nuint.Zero;
    public static int CasterCount => _casterCount;
    // Caster draws into the cascades in the last Render (a caster can be drawn twice).
    public static int DrawnCount => _drawn;
    // Triangles drawn into each cascade in the last Render.
    public static int CascadeTriangles(int index) => _cascadeTriangles[index];
    public static ref readonly ShadowCascade Cascade(int index) => ref _cascades[index];
    // CPU time of the last Prepare + Render (fit, culling, submitting the casters), ms.
    public static float LastCpuMs { get; private set; }
    private static long _prepareTicks;

    // After the graphics driver is up (Shapes3D.Init calls it).
    public static void Init()
    {
        _gpuSection = FrameProfiler.RegisterSection("shadows");     // FrameProfiler: before any --perf-log header
        if (_casters == null)
            _casters = (ShadowCaster*)NativeMemory.AllocZeroed(MaxCasters, (nuint)sizeof(ShadowCaster));
        if (_staticGrid == null)
            _staticGrid = (float*)NativeMemory.Alloc((nuint)(ShadowSceneFit.GridCells * 2), sizeof(float));
        if (_map == null)
            MakeMap(Quality, false);
    }

    // The map for a quality (none for Off): side by side cascades of its resolution, or the
    // static scene's two atlases.
    private static void MakeMap(ShadowQuality quality, bool isStatic)
    {
        DisposeBlocks();
        _map?.Dispose();
        _map = null;
        _staticMap?.Dispose();
        _staticMap = null;
        _mapQuality = quality;
        _mapStatic = isStatic;
        if (quality == ShadowQuality.Off)
            return;
        if (isStatic)
        {
            _cascadeCount = ShadowSceneFit.TileCount;
            _resolution = StaticResolution(quality);
            var width = ShadowSceneFit.AtlasWidth(_resolution);
            _map = RenderTexture.Create(width, _resolution, format: TextureFormat.Depth32F, name: "ShadowLiveMap");
            _staticMap = RenderTexture.Create(width, _resolution, format: TextureFormat.Depth32F, name: "ShadowStaticMap");
            InvalidateStatic();
            return;
        }
        _cascadeCount = ShadowCascades.CascadeCount(quality);
        _resolution = ShadowCascades.Resolution(quality);
        _map = RenderTexture.Create(_resolution * _cascadeCount, _resolution, format: TextureFormat.Depth32F, name: "ShadowMap");
    }

    public static void Shutdown()
    {
        _map?.Dispose();
        _map = null;
        _staticMap?.Dispose();
        _staticMap = null;
        ShutdownBlocks();
        ClearStaticScene();
        InvalidateStatic();
        if (_casters != null) NativeMemory.Free(_casters);
        _casters = null;
        if (_staticGrid != null) NativeMemory.Free(_staticGrid);
        _staticGrid = null;
        _casterCount = 0;
        _active = false;
    }

    // What can cast (the level's bounds), to reach casters outside a cascade toward the sun.
    public static void SetSceneBounds(in Vector3 min, in Vector3 max)
    {
        _sceneMin = min;
        _sceneMax = max;
    }

    public static void ClearSceneBounds() => _sceneMin = _sceneMax = default;

    // Once a frame (Environment3D.Update): decides whether there are shadows, fits the cascades
    // for the camera and forgets last frame's casters.
    public static void Prepare(in LevelEnvironment e, bool environmentActive, in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition)
    {
        _prepareTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        _casterCount = 0;
        _liveFocus = _liveScene = default;
        var sun = e.SunDirection;
        var wanted = Enabled && environmentActive && SunCasts(e) && projection.M11 != 0f && projection.M22 != 0f;
        // With nothing to draw the maps stay as they are: a toggle or a level without a sun
        // doesn't remake them.
        _staticActive = wanted && PrepareStatic(sun);
        if (_casters != null && (Quality != _mapQuality || (wanted && _staticActive != _mapStatic)))
        {
            // Not per frame: the setting or the level changed. The old map goes once the GPU is
            // done with it.
            MakeMap(Quality, wanted ? _staticActive : _mapStatic);
            _mapChanges++;
        }
        _active = wanted && _map != null;
        _staticActive &= _active;
        PrepareBlocks();
        if (!_active)
            return;

        _strength = Math.Clamp(e.ShadowStrength, 0f, 1f);
        _distance = Math.Clamp(e.ShadowDistance * ShadowCascades.DistanceScale(_mapQuality), 5f, 500f);
        _softness = MathF.Max(e.ShadowSoftness, 0f);
        _bias = MathF.Max(e.ShadowBias, 0f);
        _normalBias = MathF.Max(e.ShadowNormalBias, 0f);

        var forward = -new Vector3(view.M13, view.M23, view.M33);
        var tanX = 1f / projection.M11;
        var tanY = 1f / projection.M22;
        if (_staticActive)
        {
            UseStaticTiles(view, cameraPosition, forward, tanX, tanY, MathF.Abs(projection.M31) < 1e-6f && MathF.Abs(projection.M32) < 1e-6f);
            return;
        }
        _lightView = ShadowCascades.LightView(sun);
        var near = Graphics3D.NearPlane(projection);
        near = near > 0f ? MathF.Max(near, 0.01f) : 0.05f;
        var count = _cascadeCount;
        ShadowCascades.Splits(near, _distance, ShadowCascades.SplitFractions(_mapQuality), BlendBand, _splitNears, _splitFars);
        for (var i = 0; i < count; i++)
            _cascades[i] = ShadowCascades.Fit(cameraPosition, forward, tanX, tanY, _splitNears[i], _splitFars[i], _lightView, _resolution, _sceneMin, _sceneMax);
        // Past the last real cascade (Low): copies of it, never picked (WriteConstants).
        for (var i = count; i < ShadowCascades.Count; i++)
            _cascades[i] = _cascades[count - 1];

        // What each cascade's receivers read: lighting3d picks the cascade by view depth, so
        // only pixels of the frustum slice [near, far] read cascade i (its near already holds
        // the blend band of the cascade before). Its corners in the light's view, from the
        // camera itself for the first (the view model is nearer than the near plane), grown by
        // what the filter adds: the normal offset (at most 1.5 of it) and the 8 x 8 texel block
        // across x and y; beyond the receivers from the sun, also the receiver plane's
        // extrapolation over that block (up to 4 texels at its steepest, 4 texels a texel).
        // A caster wholly outside draws only texels no pixel reads. An off-centre projection
        // isn't a slice like this: the spheres alone then.
        _readValid = MathF.Abs(projection.M31) < 1e-6f && MathF.Abs(projection.M32) < 1e-6f;
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        for (var i = 0; i < count && _readValid; i++)
        {
            ref readonly var cascade = ref _cascades[i];
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (var k = 0; k < 8; k++)
            {
                var depth = (k & 4) != 0 ? _splitFars[i] : (i == 0 ? 0f : _splitNears[i]);
                var corner = cameraPosition + forward * depth +
                             right * (((k & 1) != 0 ? depth : -depth) * tanX) + up * (((k & 2) != 0 ? depth : -depth) * tanY);
                var p = Vector3.Transform(corner, _lightView);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            var offset = 2f * NormalBiasTexels * _normalBias * cascade.TexelSize;
            // A character's pixel picks its cascade where it looks (OwnSkin): so much past the slice, forward and to the sides.
            var across = 6f * cascade.TexelSize + offset + MathF.Max(OwnSkin, 0f) * (1f + tanX + tanY);
            var beyond = 20f * cascade.TexelSize + offset;
            _readMin[i] = new Vector3(min.X - across, min.Y - across, min.Z - beyond);
            _readMax[i] = new Vector3(max.X + across, max.Y + across, float.MaxValue);
        }
    }

    // The shadow part of the environment constants (zero strength: no shadows).
    public static void WriteConstants(ref Environment3DConstants c)
    {
        if (Debug)
        {
            c.AmbientUp = new Vector4(0f, 0f, 0f, c.AmbientUp.W);
            c.AmbientDown = new Vector4(0f, 0f, 0f, c.AmbientDown.W);
        }
        if (!_active)
        {
            c.Shadow = default;
            return;
        }
        c.ShadowMatrix0 = _cascades[0].ViewProjection;
        c.ShadowMatrix1 = _cascades[1].ViewProjection;
        c.ShadowMatrix2 = _cascades[2].ViewProjection;
        c.ShadowMatrix3 = _cascades[3].ViewProjection;
        c.Shadow = new Vector4(_strength, _distance, BlendBand, (BlocksActive ? 1f : 0f) + Filter switch { ShadowFilter.One => 4f, ShadowFilter.Small => 2f, _ => 0f });
        c.ShadowSplits = new Vector4(_cascades[0].SplitFar, _cascades[1].SplitFar, _cascades[2].SplitFar, _cascades[3].SplitFar);
        if (_cascadeCount < ShadowCascades.Count && !_staticActive)
        {
            // Fewer cascades: the last real one reaches past the distance, so the shader neither
            // picks the copies after it nor blends into them (High never comes here).
            const float u = ShadowCascades.UnusedSplit;
            c.ShadowSplits = _cascadeCount == 2
                ? new Vector4(_cascades[0].SplitFar, u, u, u)
                : new Vector4(_cascades[0].SplitFar, _cascades[1].SplitFar, u, u);
        }
        c.ShadowCascade0 = CascadeConstants(_cascades[0]);
        c.ShadowCascade1 = CascadeConstants(_cascades[1]);
        c.ShadowCascade2 = CascadeConstants(_cascades[2]);
        c.ShadowCascade3 = CascadeConstants(_cascades[3]);
        var soft = MathF.Min(_softness, 8f);
        c.ShadowFilter = new Vector4(MinPenumbra * soft, MaxPenumbra * soft, PenumbraPerMeter * soft,
            1f / (_staticActive ? ShadowSceneFit.AtlasWidth(_resolution) : _resolution * _cascadeCount));
        c.ShadowSkin = new Vector4(MathF.Max(OwnSkin, 0f), 0f, 0f, 0f);
        WriteTileConstants(ref c);
    }

    // x: texel size (m), y: depth range (m), z: normal offset (m), w: constant depth bias (depth units).
    private static Vector4 CascadeConstants(in ShadowCascade cascade) => new(
        cascade.TexelSize,
        cascade.DepthRange,
        NormalBiasTexels * _normalBias * cascade.TexelSize,
        DepthBiasTexels * _bias * cascade.TexelSize / cascade.DepthRange);

    // Shapes3D, while CastShadows is on: one draw to repeat into the cascades.
    public static void AddCaster(in ShadowCaster caster)
    {
        if (!_active || _casters == null)
            return;
        if (_casterCount >= MaxCasters)
        {
            if (!_overflowWarned)
            {
                _overflowWarned = true;
                Log.Warning($"Shadows3D: more than {MaxCasters} shadow casters in a frame; the rest cast no shadow.");
            }
            return;
        }
        _casters[_casterCount++] = caster;
    }

    // The shadow pass: clears the map and draws every caster into the cascades it reaches. Any
    // time after the casters are recorded and before Graphics.EndFrame (render texture passes
    // run before the scene pass).
    public static void Render()
    {
        _drawn = 0;
        if (!_active || _map == null)
        {
            LastCpuMs = 0f;
            return;
        }

        if (_gpuSection < 0) _gpuSection = FrameProfiler.RegisterSection("shadows");
        RenderStatic();
        Graphics.BeginPass(_map, Color.White);
        Graphics.GpuMark(_gpuSection);
        for (var i = 0; i < _cascadeCount; i++)
            RenderCascade(i, _cascades[i]);
        Graphics.EndPass();
        RenderBlocks();
        SunShafts3D.Render();
        if (_staticActive)
            Environment3D.UpdateShadowConstants();      // where the live map holds anything is known now
        LastCpuMs = (float)System.Diagnostics.Stopwatch.GetElapsedTime(_prepareTicks).TotalMilliseconds;
    }

    private static void RenderCascade(int index, in ShadowCascade cascade)
    {
        _cascadeTriangles[index] = 0;
        if (_staticActive) SetTileViewport(index);
        else Graphics.SetViewport(index * _resolution, 0, _resolution, _resolution);
        // The cascade's box in the light's view (or, culling to the receivers, what they read):
        // a caster must overlap it across, and not lie entirely beyond it from the sun (in front
        // of it toward the sun still casts).
        // Visible ranges that continue the previous one (same static mesh and model, next
        // index) merge into one draw: a level's chunks in a row of cells.
        var c = Vector3.Transform(cascade.Center, _lightView);
        var farZ = _staticActive ? float.MinValue : c.Z - cascade.Radius;       // a tile's depth range holds the whole scene
        // The light view's rotation, as absolute values: a world box's half extents in its axes.
        var l = _lightView;
        var ax = new Vector3(MathF.Abs(l.M11), MathF.Abs(l.M12), MathF.Abs(l.M13));
        var ay = new Vector3(MathF.Abs(l.M21), MathF.Abs(l.M22), MathF.Abs(l.M23));
        var az = new Vector3(MathF.Abs(l.M31), MathF.Abs(l.M32), MathF.Abs(l.M33));
        var toReceivers = CullToReceivers && _readValid;
        var readMin = _readMin[index];
        var readMax = _readMax[index];
        // The map is drawn reversed-Z like every depth target (cleared to 0, nearer the sun is
        // greater); the shaders get the standard 0..1 matrix and read the map as 1 - depth.
        var drawViewProjection = Graphics3D.ReverseZ(cascade.ViewProjection);
        // The map is depth only (no colour, no blending): the order casters draw in changes
        // nothing in it. So the ranges of Shapes3D's own mesh (its batches, cut apart by the
        // characters and meshes drawn between them) go in a second run, where ranges that
        // continue each other merge into one draw: a few draws a cascade instead of one per
        // batch.
        var batchMesh = Shapes3D.BatchMeshHandle;
        for (var run = 0; run < 2; run++)
        {
            var pending = default(ShadowCaster);
            var hasPending = false;
            for (var i = 0; i < _casterCount; i++)
            {
                ref readonly var caster = ref _casters[i];
                if ((caster.Mesh.Handle == batchMesh) != (run == 1))
                    continue;
                if (caster.BoundsRadius > 0f)
                {
                    var p = Vector3.Transform(caster.BoundsCenter, _lightView);
                    var r = caster.BoundsRadius;
                    if (toReceivers)
                    {
                        // The caster's box in the light's view (per axis the smaller of the box
                        // around its world box and its sphere) against what the receivers read,
                        // and not wholly beyond the map's far plane (clipped there).
                        var e = caster.BoundsExtents;
                        var ex = MathF.Min(r, e.X * ax.X + e.Y * ay.X + e.Z * az.X);
                        var ey = MathF.Min(r, e.X * ax.Y + e.Y * ay.Y + e.Z * az.Y);
                        var ez = MathF.Min(r, e.X * ax.Z + e.Y * ay.Z + e.Z * az.Z);
                        if (p.X + ex < readMin.X || p.X - ex > readMax.X || p.Y + ey < readMin.Y || p.Y - ey > readMax.Y ||
                            p.Z + ez < readMin.Z || p.Z + ez < farZ)
                            continue;
                        if (_staticActive) MarkLive(index, p, ex, ey);
                    }
                    else if (MathF.Abs(p.X - c.X) > r + cascade.Radius || MathF.Abs(p.Y - c.Y) > r + cascade.Radius || p.Z + r < farZ)
                    {
                        continue;
                    }
                    else if (_staticActive)
                    {
                        MarkLive(index, p, r, r);
                    }
                }
                else if (_staticActive)
                {
                    MarkLive(index, c, 1e6f, 1e6f);        // somewhere unknown: anywhere
                }
                if (hasPending && caster.PaletteRow < 0 && pending.PaletteRow < 0 && caster.Mesh.Handle == pending.Mesh.Handle &&
                    caster.FirstIndex == pending.FirstIndex + pending.IndexCount && caster.Model == pending.Model)
                {
                    pending.IndexCount += caster.IndexCount;
                    continue;
                }
                if (hasPending)
                    DrawCaster(index, pending, drawViewProjection);
                pending = caster;
                hasPending = true;
            }
            if (hasPending)
                DrawCaster(index, pending, drawViewProjection);
            if (batchMesh == nuint.Zero)
                break;
        }
    }

    private static bool SunCasts(in LevelEnvironment e) =>
        e.ShadowStrength > 0f && e.SunIntensity > 0f && e.SunColor.LengthSquared() > 1e-6f &&
        e.SunDirection.LengthSquared() > 1e-8f && Vector3.Normalize(e.SunDirection).Y < -0.02f;

    private static void DrawCaster(int cascade, in ShadowCaster caster, in Matrix4x4 viewProjection)
    {
        Shapes3D.DrawShadowCaster(caster, viewProjection);
        _drawn++;
        _cascadeTriangles[cascade] += caster.IndexCount / 3;
    }
}
