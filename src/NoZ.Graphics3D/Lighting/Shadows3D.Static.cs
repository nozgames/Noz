//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The static scene's shadows: a level's own geometry seen once from the sun in a fixed map,
//  instead of again every frame in cascades that follow the camera.
//
//  Why: a cascade's texels grow with view depth (2.8 cm then 14 cm at Low, 1.2 to 16 cm at High,
//  at a 90 degree field of view), so a wall's shadow changed its outline as the player walked,
//  and even as they only turned their head. Here its texels are the same size wherever the
//  camera is, so a still shadow stays still.
//
//  Two depth atlases of the same layout (ShadowSceneFit: the focus, the focus at half the
//  texels, the whole scene), seen by the same light view:
//
//      static   the level's casters. Drawn when it has to be: a new level or a live reload, the
//               sun's direction, the quality, a replaced graphics device (StaticKey).
//      live     everything else that casts (Shapes3D's casters), drawn every frame, as before.
//
//  Their texels match one to one, so lighting3d's filter takes the nearer of the two depths per
//  texel and runs once: a character under a wall's shadow is shaded once, not darker, and its
//  own shadow is as sharp as the wall's and doesn't step either. A pixel away from every moving
//  caster doesn't read the live map: ShadowLiveMask says in which of a tile's 16 x 16 cells
//  anything was drawn.
//
//  Distance: no fade and no end. A pixel that covers several texels is filtered over them, and
//  past StaticCoarserTexels of them reads the next tile, blended, so far shadow edges don't
//  crawl; what changes there is smaller than a pixel.
//
//  Without a static scene (none set, StaticEnabled off, or a scene so large that the focus's
//  texels pass MaxStaticTexel) everything is in the cascades, exactly as before.
//
//  Use: SetStaticScene at level load (with the sun's environment); each frame, while
//  StaticActive, don't record the level as a caster.
//

using System.Numerics;

namespace NoZ;

public static unsafe partial class Shadows3D
{
    // The focus's largest texel (m): a scene that needs more than this keeps the cascades.
    public const float MaxStaticTexel = 0.06f;
    // A pixel's footprint, in texels, past which the next coarser tile is read.
    public const float StaticCoarserTexels = 2.5f;

    // What the static map was last drawn for.
    private struct StaticKey : IEquatable<StaticKey>
    {
        public nuint Mesh;
        public int LoadCount;
        public int DeviceGeneration;
        public int FitCount;
        public nuint Map;

        public readonly bool Equals(StaticKey o) =>
            Mesh == o.Mesh && LoadCount == o.LoadCount && DeviceGeneration == o.DeviceGeneration && FitCount == o.FitCount && Map == o.Map;
    }

    private static RenderTexture? _staticMap;
    private static Level3D? _staticLevel;
    private static Vector3 _staticFocusMin, _staticFocusMax;
    private static bool _staticHasFocus;
    private static Vector3 _staticReachMin, _staticReachMax;
    private static Vector3 _staticBoxMin, _staticBoxMax;    // the focus as fitted: the one given, or grown to the reach
    private static float* _staticGrid;                  // ShadowSceneFit.ShadowedArea's two grids
    private static int _staticFitLoad = -1;             // Level3D.LoadCount, sun and resolution fitted
    private static Vector3 _staticFitSun;
    private static int _staticFitResolution;
    private static int _staticFits;
    private static bool _staticFitGood;
    private static Matrix4x4 _staticLightView;
    private static StaticKey _staticDrawn;
    private static bool _staticActive;
    private static int _staticDraws;
    private static readonly ShadowCascade[] _staticTiles = new ShadowCascade[ShadowSceneFit.TileCount];
    private static ShadowLiveMask _liveFocus, _liveScene;   // where the casters drawn into the live map are

    // The fixed map for the static scene (on), or everything in the cascades (`shadows static 0|1`).
    public static bool StaticEnabled { get; set; } = true;
    // This frame's static scene is in the fixed map: it isn't recorded as a caster.
    public static bool StaticActive => _staticActive;
    // The map lighting3d reads first (shadow_base): the fixed one, or the cascades'.
    public static nuint BaseTexture => _staticActive ? _staticMap?.Handle ?? nuint.Zero : Texture;
    // Times the static map was drawn, and the triangles the last time.
    public static int StaticDraws => _staticDraws;
    public static int StaticTriangles { get; private set; }
    // CPU time of the last fit, ms (a level load or a new sun direction).
    public static float StaticFitMs { get; private set; }
    public static ref readonly ShadowCascade StaticTile(int index) => ref _staticTiles[index];

    // The fixed atlas's size, and its first tile's (the focus's) side, in texels.
    internal static (int Width, int Height, int Side) StaticAtlas =>
        (ShadowSceneFit.AtlasWidth(_resolution), _resolution, ShadowSceneFit.TileResolution(0, _resolution));

    // The light's clip depths the focus lies between (the tile's own hold the whole scene).
    internal static (float Near, float Far) StaticFocusDepths()
    {
        if (_staticLevel == null) return (0f, 1f);
        Span<Vector3> corners = stackalloc Vector3[8];
        ShadowSceneFit.Corners(_staticBoxMin, _staticBoxMax, corners);
        var near = 1f;
        var far = 0f;
        foreach (ref readonly var corner in corners)
        {
            var z = Vector3.Transform(corner, _staticTiles[0].ViewProjection).Z;
            near = MathF.Min(near, z);
            far = MathF.Max(far, z);
        }
        return (MathF.Max(near, 0f), MathF.Min(far, 1f));
    }

    // The filter's smallest half width, in texels: at least a little over one, so the texel steps
    // along an edge stay blurred. Cascades of 1024 texels 1.75, of 2048 1; the fixed map 1.5.
    private static float MinFilterTexels => _staticActive ? 1.5f : MathF.Max(1f, 1792f / _resolution);

    public static int StaticResolution(ShadowQuality quality) => quality switch
    {
        ShadowQuality.High => 4096,
        ShadowQuality.Medium => 3072,
        ShadowQuality.Low => 2048,
        _ => 0,
    };

    // Bytes of both atlases, or of the cascades, at a quality.
    public static long MapBytes(ShadowQuality quality, bool isStatic)
    {
        if (quality == ShadowQuality.Off) return 0;
        long n = isStatic ? StaticResolution(quality) : ShadowCascades.Resolution(quality);
        return isStatic ? 2 * n * ShadowSceneFit.AtlasWidth((int)n) * 4 : n * n * ShadowCascades.CascadeCount(quality) * 4;
    }

    // The scene that doesn't move: a level's casting triangles (its render mesh may come later).
    // focus: the part seen up close, all that moves inside it or near it; equal (zero) for the
    // whole scene. reach: everywhere something that moves can be (the level's collision); all of it
    // is in the map, and seen up close if the rest is too coarse for that. At level load, after Environment3D.Set: it fits and makes the maps now, so no
    // playing frame does. Keeps the level until ClearStaticScene.
    public static void SetStaticScene(Level3D level, in Vector3 focusMin, in Vector3 focusMax, in Vector3 reachMin, in Vector3 reachMax)
    {
        _staticLevel = level;
        _staticReachMin = reachMin;
        _staticReachMax = reachMax;
        _staticFocusMin = focusMin;
        _staticFocusMax = focusMax;
        _staticHasFocus = focusMax != focusMin;
        _staticFitLoad = -1;
        ref readonly var e = ref Environment3D.Current;
        if (_casters == null || !Enabled || !SunCasts(e))
            return;
        var isStatic = PrepareStatic(e.SunDirection);
        if (Quality != _mapQuality || isStatic != _mapStatic)
        {
            MakeMap(Quality, isStatic);
            _mapChanges++;
        }
    }

    public static void ClearStaticScene()
    {
        _staticLevel = null;
        _staticFitGood = false;
        _staticActive = false;
    }

    // Draws the static map again at the next Render.
    public static void InvalidateStatic() => _staticDrawn = default;

    // Prepare: whether this frame uses the fixed map, its fit brought up to date.
    private static bool PrepareStatic(in Vector3 sun)
    {
        if (!StaticEnabled || Quality == ShadowQuality.Off || _staticGrid == null || _staticLevel is not { StaticShadowIndexCount: > 0 } level)
            return false;
        var resolution = StaticResolution(Quality);
        if (_staticFitLoad != level.LoadCount || _staticFitSun != sun || _staticFitResolution != resolution)
            FitStatic(level, sun, resolution);
        return _staticFitGood;
    }

    // Not per frame: a new level, sun direction or quality. Allocates nothing.
    private static void FitStatic(Level3D level, in Vector3 sun, int resolution)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        _staticFitLoad = level.LoadCount;
        _staticFitSun = sun;
        _staticFitResolution = resolution;
        _staticFits++;

        (_staticBoxMin, _staticBoxMax) = _staticHasFocus ? (_staticFocusMin, _staticFocusMax) : (level.BoundsMin, level.BoundsMax);
        var found = ShadowSceneFit.Fit(level.Vertices, level.Indices.AsSpan(0, level.ShadowIndexCount), sun, level.BoundsMin, level.BoundsMax,
            _staticReachMin, _staticReachMax, _staticHasFocus, ref _staticBoxMin, ref _staticBoxMax, resolution, _staticGrid, _staticTiles, out _staticLightView, out var angle);
        _staticFitGood = _staticTiles[0].TexelSize <= MaxStaticTexel && (found || _staticHasFocus);
        StaticFitMs = (float)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        Log.Info($"Shadows3D: {level.Name} from the sun: focus {_staticTiles[0].Radius * 2f:0.0} m, scene {_staticTiles[2].Radius * 2f:0.0} m, texels " +
                 $"{_staticTiles[0].TexelSize * 100f:0.00} / {_staticTiles[1].TexelSize * 100f:0.00} / {_staticTiles[2].TexelSize * 100f:0.00} cm, turned {angle * (180f / MathF.PI):0.0} " +
                 $"({StaticFitMs:0.0} ms){(_staticFitGood ? "" : "; too coarse for one map, cascades instead")}");
    }

    // The tiles as this frame's cascades, and what the camera can see of them, for the casters.
    private static void UseStaticTiles(in Matrix4x4 view, in Vector3 cameraPosition, in Vector3 forward, float tanX, float tanY, bool centred)
    {
        _lightView = _staticLightView;
        _cascadeCount = ShadowSceneFit.TileCount;
        for (var i = 0; i < ShadowCascades.Count; i++)
            _cascades[i] = _staticTiles[Math.Min(i, ShadowSceneFit.TileCount - 1)];

        // A caster matters where its shadow can fall on something in view: the box around the
        // view frustum, as far as the level goes, in the light's view. (Not as far as a tile is
        // wide: under a low sun a tile's light falls on a much longer strip of floor than that.)
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var depth = ShadowSceneFit.Farthest(cameraPosition, _staticLevel!.BoundsMin, _staticLevel.BoundsMax);
        var right = new Vector3(view.M11, view.M21, view.M31);
        var up = new Vector3(view.M12, view.M22, view.M32);
        for (var k = 0; k < 5; k++)
        {
            var corner = k == 4 ? cameraPosition : cameraPosition + depth *
                (forward + right * ((k & 1) != 0 ? tanX : -tanX) + up * ((k & 2) != 0 ? tanY : -tanY));
            var p = Vector3.Transform(corner, _lightView);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        for (var i = 0; i < ShadowSceneFit.TileCount; i++)
        {
            ref readonly var tile = ref _staticTiles[i];
            var c = Vector3.Transform(tile.Center, _lightView);
            var across = 8f * tile.TexelSize + 2f * NormalBiasTexels * _normalBias * tile.TexelSize;
            var low = new Vector3(c.X - tile.Radius, c.Y - tile.Radius, float.MinValue);
            var high = new Vector3(c.X + tile.Radius, c.Y + tile.Radius, float.MaxValue);
            if (centred)
            {
                low = Vector3.Max(low, new Vector3(min.X - across, min.Y - across, min.Z - 3f * across));
                high = Vector3.Min(high, new Vector3(max.X + across, max.Y + across, float.MaxValue));
            }
            _readMin[i] = low;
            _readMax[i] = high;
        }
        _readValid = true;
    }

    // The static map, when what it holds is out of date: the whole scene into every tile, in a
    // pass of its own before the live one.
    private static void RenderStatic()
    {
        if (!_staticActive || _staticMap == null || _staticLevel is not { HasRenderMesh: true } level)
            return;
        var key = new StaticKey
        {
            Mesh = level.RenderMesh.Handle,
            LoadCount = level.LoadCount,
            DeviceGeneration = Graphics.DeviceGeneration,
            FitCount = _staticFits,
            Map = _staticMap.Handle,
        };
        if (key.Equals(_staticDrawn))
            return;
        _staticDrawn = key;
        _staticDraws++;
        StaticTriangles = 0;

        Graphics.BeginPass(_staticMap, Color.White);
        Graphics.GpuMark(_gpuSection);
        var caster = new ShadowCaster { Mesh = level.RenderMesh, IndexCount = level.StaticShadowIndexCount, PaletteRow = -1, Model = Matrix4x4.Identity };
        for (var i = 0; i < ShadowSceneFit.TileCount; i++)
        {
            SetTileViewport(i);
            Shapes3D.DrawShadowCaster(caster, Graphics3D.ReverseZ(_staticTiles[i].ViewProjection));
            StaticTriangles += caster.IndexCount / 3;
        }
        Graphics.EndPass();
    }

    private static void SetTileViewport(int tile)
    {
        var (x, y) = ShadowSceneFit.TileOrigin(tile, _resolution);
        var size = ShadowSceneFit.TileResolution(tile, _resolution);
        Graphics.SetViewport(x, y, size, size);
    }

    // The tile constants for lighting3d: where each cascade or tile lies in the atlas, and what
    // only the fixed map has.
    private static void WriteTileConstants(ref Environment3DConstants c)
    {
        if (!_staticActive)
        {
            c.ShadowTile0 = new Vector4(0f, 0f, _resolution, 1f / _resolution);
            c.ShadowTile1 = new Vector4(_resolution, 0f, _resolution, 1f / _resolution);
            c.ShadowTile2 = new Vector4(2 * _resolution, 0f, _resolution, 1f / _resolution);
            c.ShadowTile3 = new Vector4(3 * _resolution, 0f, _resolution, 1f / _resolution);
            c.ShadowStatic = new Vector4(0f, 0f, MinFilterTexels, 0f);
            c.ShadowLiveFocus = c.ShadowLiveScene = default;       // not read: cascades have the one map
            return;
        }
        c.ShadowTile0 = TileConstants(0);
        c.ShadowTile1 = TileConstants(1);
        c.ShadowTile2 = TileConstants(2);
        c.ShadowTile3 = c.ShadowTile2;
        c.ShadowStatic = new Vector4(1f, StaticCoarserTexels, MinFilterTexels, 64f);
        c.ShadowLiveFocus = _liveFocus;
        c.ShadowLiveScene = _liveScene;
    }

    private static Vector4 TileConstants(int tile)
    {
        var (x, y) = ShadowSceneFit.TileOrigin(tile, _resolution);
        return new Vector4(x, y, ShadowSceneFit.TileResolution(tile, _resolution), 1f / _resolution);
    }

    // A caster drawn into a tile of the live map: its box across in the light's view (p, ex, ey),
    // grown by the filter's reach.
    private static void MarkLive(int tile, in Vector3 p, float ex, float ey)
    {
        if (tile == 1)
            return;     // the same cells as tile 0, marked with tile 1's reach
        ref readonly var t = ref _staticTiles[tile];
        var center = Vector3.Transform(t.Center, _staticLightView);
        const float reachTexels = 6f;
        var reach = reachTexels * _staticTiles[tile == 0 ? 1 : 2].TexelSize;
        var side = 2f * t.Radius;
        var x = (p.X - center.X) / side + 0.5f;
        var y = 0.5f - (p.Y - center.Y) / side;
        ref var mask = ref (tile == 0 ? ref _liveFocus : ref _liveScene);
        mask.Mark(x - (ex + reach) / side, y - (ey + reach) / side, x + (ex + reach) / side, y + (ey + reach) / side);
    }
}
