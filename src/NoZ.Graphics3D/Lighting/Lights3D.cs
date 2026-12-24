//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Many point and spot lights for the lit3d shaders: clustered forward shading with a light
//  list built on the CPU every frame, without allocating.
//
//  The view frustum is cut into TilesX x TilesY screen tiles and Slices depth slices (slice 0
//  is everything nearer than ClusterNear, the rest are logarithmic up to ClusterFar, the last
//  one open-ended). Each frame Build culls the level's lights plus the frame's dynamic ones
//  (Add) against the camera, applies torch flicker, finds the clusters each light's bounding
//  sphere can touch (its view-space box projected to tiles and slices: conservative), and
//  writes per cluster an offset and count into one index list. Upload copies the lot into one
//  RGBA32F texture (TextureWidth texels a row) that every lit shader reads through
//  lighting3d.hlsli:
//
//      row 0        lights, 3 texels each: (position, radius), (color * intensity, spot cos
//                   inner + 4 * channel + LevelFlag for a level's lamp), (spot direction, spot
//                   cos outer; -2 for a point light)
//      rows 1..2    clusters, 2 a texel: (offset, count, offset, count)
//      rows 3..6    the index list, 4 light numbers a texel
//
//  A pixel finds its cluster from its world position projected with the camera passed to
//  Build (Environment3D puts that view-projection in the shaders' constants), so draws with
//  another projection (a first-person view model) still find their lights.
//
//  Limits: MaxVisible lights after culling (the first ones win), MaxIndices cluster entries
//  (extra entries are dropped, warned once), MaxPerClusterShaded lights shaded per pixel.
//  Point lights only fade to zero at their radius; they cast no shadows.
//

using System.Numerics;
using System.Runtime.InteropServices;

namespace NoZ;

public struct Light3D
{
    public Vector3 Position;
    public float Radius;
    public Vector3 Color;           // already times intensity
    public float Flicker;           // 0..1
    public Vector3 Direction;       // spot only
    public float SpotCosInner;
    public float SpotCosOuter;      // -2: a point light
    public float Phase;             // flicker phase (radians)
    public int Channel;             // 0: shines through walls; 1..4: a baked level says how much of it gets to a surface (LevelBakedLight.LampChannel + 1)
    public bool Level;              // a level's lamp (SetLevelLights), not a frame's light (Add): characters take its colour cast in part (Environment3D.CharacterLampNeutral)
}

public static unsafe class Lights3D
{
    public const int MaxVisible = 256;
    public const int MaxLevelLights = LevelLight.MaxPerLevel;
    public const int MaxDynamic = 64;
    public const int TilesX = 16;
    public const int TilesY = 9;
    public const int Slices = 24;
    public const int ClusterCount = TilesX * TilesY * Slices;
    public const float ClusterNear = 1f;
    public const float ClusterFar = 200f;
    public const int MaxIndices = 32768;
    public const int MaxPerClusterShaded = 64;
    public const int TextureWidth = 1024;
    public const int TexelsPerLight = 3;
    public const int ClusterRow = 1;
    public const int IndexRow = 3;
    public const int TextureHeight = IndexRow + MaxIndices / 4 / TextureWidth;
    public const float PointCosOuter = -2f;
    // Added to a level lamp's second texel's w (spot cos inner + 4 * channel, -1 .. 17): the
    // shader tells a level's lamp from a frame's light by it (lighting3d.hlsli point_lights).
    public const float LevelFlag = 32f;

    // (Slices - 1) slices between ClusterNear and ClusterFar: slice = 1 + floor(ln(d / near) * SliceScale).
    public static readonly float SliceScale = (Slices - 1) / MathF.Log(ClusterFar / ClusterNear);

    private static Light3D* _level;
    private static int _levelCount;
    private static Light3D* _dynamic;
    private static int _dynamicCount;
    private static Light3D* _visible;
    private static int _visibleCount;
    private static int* _clusterOffset;
    private static int* _clusterCount;
    private static int* _clusterFill;
    private static ushort* _indices;
    private static short* _boxes;               // per visible light: x0 x1 y0 y1 z0 z1 (z: slices)
    private static Vector4* _viewSphere;        // per visible light: view x, view y, depth, radius
    private static float _p11, _p22;
    private static Vector4* _staging;
    private static int _indexCount;
    private static int _dropped;
    private static bool _overflowWarned;
    private static nuint _texture;

    // Off: Build lists no light (comparisons; the `lights` toggle).
    public static bool Enabled { get; set; } = true;
    public static bool IsAllocated => _staging != null;
    public static nuint Texture => _texture;
    public static int LevelLightCount => _levelCount;
    public static ref readonly Light3D GetLevel(int index) => ref _level[index];
    public static int VisibleCount => _visibleCount;
    public static int IndexCount => _indexCount;
    public static int DroppedIndices => _dropped;
    public static int UploadRows { get; private set; }
    // CPU time of the last Build, in milliseconds (diagnostics).
    public static float LastBuildMs { get; private set; }

    // CPU buffers (also enough for tests without a graphics device).
    public static void Allocate()
    {
        if (_staging != null) return;
        _level = Alloc<Light3D>(MaxLevelLights);
        _dynamic = Alloc<Light3D>(MaxDynamic);
        _visible = Alloc<Light3D>(MaxVisible);
        _clusterOffset = Alloc<int>(ClusterCount);
        _clusterCount = Alloc<int>(ClusterCount);
        _clusterFill = Alloc<int>(ClusterCount);
        _indices = Alloc<ushort>(MaxIndices);
        _boxes = Alloc<short>(MaxVisible * 6);
        _viewSphere = Alloc<Vector4>(MaxVisible);
        _staging = Alloc<Vector4>(TextureWidth * TextureHeight);
    }

    // After the graphics driver is up: the light texture.
    public static void Init()
    {
        Allocate();
        if (_texture == nuint.Zero)
            _texture = Graphics.Driver.CreateTexture(TextureWidth, TextureHeight, [], TextureFormat.RGBA32F, TextureFilter.Point, name: "Lights3D");
    }

    public static void Shutdown()
    {
        if (_texture != nuint.Zero)
        {
            Graphics.Driver.DestroyTexture(_texture);
            _texture = nuint.Zero;
        }
        if (_staging == null) return;
        NativeMemory.Free(_level); NativeMemory.Free(_dynamic); NativeMemory.Free(_visible);
        NativeMemory.Free(_clusterOffset); NativeMemory.Free(_clusterCount); NativeMemory.Free(_clusterFill);
        NativeMemory.Free(_indices); NativeMemory.Free(_boxes); NativeMemory.Free(_viewSphere); NativeMemory.Free(_staging);
        _level = _dynamic = _visible = null;
        _clusterOffset = _clusterCount = _clusterFill = null;
        _indices = null; _boxes = null; _viewSphere = null; _staging = null;
        _levelCount = _dynamicCount = _visibleCount = _indexCount = 0;
    }

    private static T* Alloc<T>(int count) where T : unmanaged =>
        (T*)NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(T));

    // Level load: the level's lights (copied; at most MaxLevelLights). channels: a baked level's
    // LampChannel, one a light, or empty.
    public static void SetLevelLights(ReadOnlySpan<LevelLight> lights, ReadOnlySpan<sbyte> channels = default)
    {
        Allocate();
        _levelCount = 0;
        foreach (ref readonly var l in lights)
        {
            if (_levelCount >= MaxLevelLights) break;
            _level[_levelCount] = FromLevel(l);
            if (_levelCount < channels.Length) _level[_levelCount].Channel = channels[_levelCount] + 1;
            _levelCount++;
        }
    }

    public static void ClearLevelLights() => _levelCount = 0;

    public static Light3D FromLevel(in LevelLight l) => new()
    {
        Position = l.Position,
        Radius = MathF.Max(l.Radius, 0.01f),
        Color = l.Color * l.Intensity,
        Flicker = Math.Clamp(l.Flicker, 0f, 1f),
        Direction = l.Type == LevelLightType.Spot ? l.Direction : Vector3.Zero,
        SpotCosInner = l.Type == LevelLightType.Spot ? l.SpotCosInner : -1f,
        SpotCosOuter = l.Type == LevelLightType.Spot ? l.SpotCosOuter : PointCosOuter,
        // A phase from the position, so neighboring torches don't flicker in step.
        Phase = Fract(MathF.Sin(l.Position.X * 12.9898f + l.Position.Y * 78.233f + l.Position.Z * 37.719f) * 43758.547f) * MathF.Tau,
        Level = true,
    };

    // A light for this frame only (muzzle flash, explosion): gone after the next Build.
    public static void Add(in Vector3 position, in Vector3 color, float radius, float intensity = 1f)
    {
        Allocate();
        if (_dynamicCount >= MaxDynamic || radius <= 0f || intensity <= 0f) return;
        _dynamic[_dynamicCount++] = new Light3D
        {
            Position = position,
            Radius = radius,
            Color = color * intensity,
            Direction = Vector3.Zero,
            SpotCosInner = -1f,
            SpotCosOuter = PointCosOuter,
        };
    }

    // Torch flicker: a sum of sines, intensity scale in [1 - 0.6 * flicker, 1].
    public static float FlickerScale(float flicker, float phase, float time)
    {
        if (flicker <= 0f) return 1f;
        var n = 0.5f * MathF.Sin(time * 7.3f + phase)
              + 0.3f * MathF.Sin(time * 13.7f + phase * 1.7f)
              + 0.2f * MathF.Sin(time * 23.1f + phase * 2.3f);
        return 1f - flicker * 0.6f * (0.5f + 0.5f * n);
    }

    public static int SliceOf(float depth)
    {
        if (depth < ClusterNear) return 0;
        var s = 1 + (int)MathF.Floor(MathF.Log(depth / ClusterNear) * SliceScale);
        return Math.Min(s, Slices - 1);
    }

    public static int ClusterIndex(int x, int y, int slice) => (slice * TilesY + y) * TilesX + x;

    // The cluster a world point falls in for this view and projection: what the shader does
    // (lighting3d.hlsli light_cluster).
    public static int ClusterOf(in Vector3 world, in Matrix4x4 view, in Matrix4x4 projection)
    {
        var clip = Vector4.Transform(new Vector4(world, 1f), view * projection);
        var w = MathF.Max(clip.W, 1e-4f);
        var x = Math.Clamp((int)MathF.Floor((clip.X / w * 0.5f + 0.5f) * TilesX), 0, TilesX - 1);
        var y = Math.Clamp((int)MathF.Floor((clip.Y / w * 0.5f + 0.5f) * TilesY), 0, TilesY - 1);
        return ClusterIndex(x, y, SliceOf(clip.W));
    }

    // Lights listed for a cluster after Build: indices into the visible lights.
    public static int GetClusterLights(int cluster, Span<int> dst)
    {
        var count = Math.Min(_clusterCount[cluster], dst.Length);
        for (var i = 0; i < count; i++)
            dst[i] = _indices[_clusterOffset[cluster] + i];
        return count;
    }

    public static ref readonly Light3D GetVisible(int index) => ref _visible[index];

    // What Build wrote to the texture for a visible light: texel 0..2 (the layout above).
    public static Vector4 GetStagedTexel(int visibleIndex, int texel) => _staging[visibleIndex * TexelsPerLight + texel];

    // Culls, flickers and clusters the level and dynamic lights for this camera (System.Numerics
    // row-vector view and a symmetric perspective projection), writes the texture staging, and
    // forgets the dynamic lights. Allocates nothing.
    public static void Build(in Matrix4x4 view, in Matrix4x4 projection, float time)
    {
        var start = System.Diagnostics.Stopwatch.GetTimestamp();
        Allocate();
        _visibleCount = 0;
        _indexCount = 0;
        _dropped = 0;
        new Span<int>(_clusterCount, ClusterCount).Clear();

        if (Enabled)
        {
            for (var i = 0; i < _levelCount; i++)
                Cull(_level[i], view, projection, time);
            for (var i = 0; i < _dynamicCount; i++)
                Cull(_dynamic[i], view, projection, time);
        }
        _dynamicCount = 0;

        // Counts, then offsets (capped at MaxIndices), then the lists.
        for (var i = 0; i < _visibleCount; i++)
        {
            var b = _boxes + i * 6;
            for (var z = b[4]; z <= b[5]; z++)
            {
                SliceTiles(i, z, out var x0, out var x1, out var y0, out var y1);
                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                    _clusterCount[ClusterIndex(x, y, z)]++;
            }
        }
        var running = 0;
        for (var c = 0; c < ClusterCount; c++)
        {
            var offset = Math.Min(running, MaxIndices);
            var count = _clusterCount[c];
            running += count;
            var kept = Math.Min(count, MaxIndices - offset);
            _dropped += count - kept;
            _clusterOffset[c] = offset;
            _clusterCount[c] = kept;
            _clusterFill[c] = offset;
        }
        if (_dropped > 0 && !_overflowWarned)
        {
            _overflowWarned = true;
            Log.Warning($"Lights3D: more than {MaxIndices} cluster entries; some lights are dropped from clusters.");
        }
        for (var i = 0; i < _visibleCount; i++)
        {
            var b = _boxes + i * 6;
            for (var z = b[4]; z <= b[5]; z++)
            {
                SliceTiles(i, z, out var x0, out var x1, out var y0, out var y1);
                for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    var c = ClusterIndex(x, y, z);
                    if (_clusterFill[c] < _clusterOffset[c] + _clusterCount[c])
                        _indices[_clusterFill[c]++] = (ushort)i;
                }
            }
        }
        _indexCount = Math.Min(running, MaxIndices);

        WriteStaging();
        LastBuildMs = (float)System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static void Cull(in Light3D light, in Matrix4x4 view, in Matrix4x4 projection, float time)
    {
        if (_visibleCount >= MaxVisible)
        {
            if (!_overflowWarned)
            {
                _overflowWarned = true;
                Log.Warning($"Lights3D: more than {MaxVisible} lights in view; the rest are skipped.");
            }
            return;
        }

        var r = light.Radius;
        var v = Vector3.Transform(light.Position, view);
        var d = -v.Z;                           // view depth
        if (d + r <= 0f) return;                // behind the camera

        var p11 = _p11 = projection.M11;
        var p22 = _p22 = projection.M22;
        float minX, maxX, minY, maxY;
        const float nearEpsilon = 0.05f;
        if (d - r <= nearEpsilon)
        {
            // Around the camera: it can cover the whole screen.
            minX = minY = -1f;
            maxX = maxY = 1f;
        }
        else
        {
            // Extremes of x/d over the sphere's view-space box are at its corners.
            var dn = d - r;
            var df = d + r;
            minX = p11 * MathF.Min(MathF.Min((v.X - r) / dn, (v.X - r) / df), MathF.Min((v.X + r) / dn, (v.X + r) / df));
            maxX = p11 * MathF.Max(MathF.Max((v.X - r) / dn, (v.X - r) / df), MathF.Max((v.X + r) / dn, (v.X + r) / df));
            minY = p22 * MathF.Min(MathF.Min((v.Y - r) / dn, (v.Y - r) / df), MathF.Min((v.Y + r) / dn, (v.Y + r) / df));
            maxY = p22 * MathF.Max(MathF.Max((v.Y - r) / dn, (v.Y - r) / df), MathF.Max((v.Y + r) / dn, (v.Y + r) / df));
            if (maxX < -1f || minX > 1f || maxY < -1f || minY > 1f)
                return;                         // outside the frustum's sides
        }

        const float pad = 1e-3f;
        var b = _boxes + _visibleCount * 6;
        b[0] = (short)Math.Clamp((int)MathF.Floor(((minX - pad) * 0.5f + 0.5f) * TilesX), 0, TilesX - 1);
        b[1] = (short)Math.Clamp((int)MathF.Floor(((maxX + pad) * 0.5f + 0.5f) * TilesX), 0, TilesX - 1);
        b[2] = (short)Math.Clamp((int)MathF.Floor(((minY - pad) * 0.5f + 0.5f) * TilesY), 0, TilesY - 1);
        b[3] = (short)Math.Clamp((int)MathF.Floor(((maxY + pad) * 0.5f + 0.5f) * TilesY), 0, TilesY - 1);
        b[4] = (short)SliceOf(MathF.Max(d - r, 0f) * 0.999f);
        b[5] = (short)SliceOf((d + r) * 1.001f);

        _viewSphere[_visibleCount] = new Vector4(v.X, v.Y, d, r);
        ref var dst = ref _visible[_visibleCount++];
        dst = light;
        dst.Color = light.Color * FlickerScale(light.Flicker, light.Phase, time);
    }

    // Depth range of a slice (view depth; slice 0 is everything nearer than ClusterNear, the
    // last slice reaches to infinity).
    public static void SliceDepths(int slice, out float near, out float far)
    {
        near = slice == 0 ? 0f : ClusterNear * MathF.Exp((slice - 1) / SliceScale);
        far = slice >= Slices - 1 ? float.PositiveInfinity : ClusterNear * MathF.Exp(slice / SliceScale);
    }

    // The tiles a visible light covers within one slice: the part of its sphere in the slice's
    // depth range is inside a box (the sphere's widest cross-section there, from the slab's
    // nearest to farthest depth), projected. Tighter than one box for every slice, which for a
    // light around the camera would be the whole screen in every slice it reaches.
    private static void SliceTiles(int i, int slice, out int x0, out int x1, out int y0, out int y1)
    {
        var sphere = _viewSphere[i];
        var d = sphere.Z;
        var r = sphere.W;
        SliceDepths(slice, out var sliceNear, out var sliceFar);
        var za = MathF.Max(sliceNear, d - r);
        var zb = MathF.Min(sliceFar, d + r);
        // Half-width of the sphere's widest cross-section within [za, zb].
        var gap = d < za ? za - d : d > zb ? d - zb : 0f;
        var h = MathF.Sqrt(MathF.Max(r * r - gap * gap, 0f));
        const float nearEpsilon = 0.05f;
        if (za <= nearEpsilon)
        {
            x0 = y0 = 0;
            x1 = TilesX - 1;
            y1 = TilesY - 1;
            return;
        }
        var zf = zb;
        float minX = _p11 * MathF.Min((sphere.X - h) / za, (sphere.X - h) / zf);
        float maxX = _p11 * MathF.Max((sphere.X + h) / za, (sphere.X + h) / zf);
        float minY = _p22 * MathF.Min((sphere.Y - h) / za, (sphere.Y - h) / zf);
        float maxY = _p22 * MathF.Max((sphere.Y + h) / za, (sphere.Y + h) / zf);
        const float pad = 1e-3f;
        x0 = Math.Clamp((int)MathF.Floor(((minX - pad) * 0.5f + 0.5f) * TilesX), 0, TilesX - 1);
        x1 = Math.Clamp((int)MathF.Floor(((maxX + pad) * 0.5f + 0.5f) * TilesX), 0, TilesX - 1);
        y0 = Math.Clamp((int)MathF.Floor(((minY - pad) * 0.5f + 0.5f) * TilesY), 0, TilesY - 1);
        y1 = Math.Clamp((int)MathF.Floor(((maxY + pad) * 0.5f + 0.5f) * TilesY), 0, TilesY - 1);
        if (maxX < -1f || minX > 1f || maxY < -1f || minY > 1f)
        {
            x0 = 1; x1 = 0;                     // not on screen in this slice
        }
    }

    private static void WriteStaging()
    {
        for (var i = 0; i < _visibleCount; i++)
        {
            ref readonly var l = ref _visible[i];
            var t = _staging + i * TexelsPerLight;
            t[0] = new Vector4(l.Position, l.Radius);
            t[1] = new Vector4(l.Color, l.SpotCosInner + 4f * l.Channel + (l.Level ? LevelFlag : 0f));
            t[2] = new Vector4(l.Direction, l.SpotCosOuter);
        }

        var clusters = (float*)(_staging + ClusterRow * TextureWidth);
        for (var c = 0; c < ClusterCount; c++)
        {
            clusters[c * 2] = _clusterOffset[c];
            clusters[c * 2 + 1] = _clusterCount[c];
        }

        var indices = (float*)(_staging + IndexRow * TextureWidth);
        for (var k = 0; k < _indexCount; k++)
            indices[k] = _indices[k];

        UploadRows = IndexRow + (_indexCount + TextureWidth * 4 - 1) / (TextureWidth * 4);
    }

    // Copies what Build wrote into the light texture (graphics needed).
    public static void Upload()
    {
        if (_texture == nuint.Zero || _staging == null) return;
        var rows = Math.Max(UploadRows, IndexRow);
        Graphics.Driver.UpdateTextureRegion(_texture, new RectInt(0, 0, TextureWidth, rows),
            new ReadOnlySpan<byte>(_staging, rows * TextureWidth * sizeof(Vector4)));
    }

    private static float Fract(float x) => x - MathF.Floor(x);
}
