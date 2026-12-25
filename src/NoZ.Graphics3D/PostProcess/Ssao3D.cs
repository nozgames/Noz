//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Screen-space ambient occlusion from what moves: characters, corpses, a keg on the ground darken
//  the floor and the walls right round them, on the ambient light alone. The level never occludes
//  itself here (its contact darkening is its baked light), and the sun, the lamps,
//  emission and glow are never dimmed: the lit shaders read the occlusion by screen position and
//  scale only the ambient by it (lighting3d.hlsli env_ssao; occ.x, the same factor the capsule
//  shadows scale).
//
//  So the occlusion has to exist before the scene pass shades anything. Render-texture passes run
//  on the GPU before the scene pass whatever the order they are recorded in (as Shadows3D's map
//  and Glow3D's picture), so the frame records the world as usual, each lit draw binding Texture
//  (Shapes3D.BindSsao), and Render, after the last of them, records the passes that fill it:
//
//      depth     Shapes3D's opaque draws between Begin and Render, depth only, at half the scene's size (HalfSize):
//                those made while Occluding into one target, all others into a second. What a pixel shows is
//                the nearer of the two
//      ssao3d    each pixel's occlusion by the occluders within Radius in front of its surface
//                (normals from what it shows, samples from the occluders alone: the level's own corners
//                count for nothing); a pixel that is itself an occluder's gets none unless
//                OccludersReceive; faded in from NearFadeStart..NearFadeEnd metres from the eye
//                (no dark wedge on a wall at the lens) and out from FadeStart..FadeEnd
//      blur      ssao_blur3d twice (across, then down): a box four texels wide, weighed by depth,
//                leaving out the occluders' own pixels
//
//  Only the tiles of the picture (TileSize) that an occluder's box, grown by the radius, reaches are worked out,
//  and in them only what lies as far away as that box: all else is open anyway. Everywhere: every pixel, to compare.
//
//  Without an occluder drawn this frame it only clears the texture (one cheap pass).
//
//  Frame use (a perspective projection; one view a frame):
//      Ssao3D.SetSize(Graphics.RenderSize);      // every frame, before Environment3D.Update (env_ssao_on)
//      Shapes3D.Begin(viewProjection); Ssao3D.Begin();
//      ... the world ...; Ssao3D.Occluding = true; ... characters, kegs ...; Ssao3D.Occluding = false;
//      Ssao3D.Render(viewProjection, projection);     // after the last lit draw that should get it
//      ... the view model (gets white) ...
//      Ssao3D.DrawDebug(order);                       // only with Debug / DebugDepth
//
//  Nothing allocates but SetSize. Off (Enabled false) draws and records nothing.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static class Ssao3D
{
    public const string ShaderName = "ssao3d";
    public const string BlurShaderName = "ssao_blur3d";
    public const string ApplyShaderName = "ssao_apply3d";      // the debug view
    public const int MaxDraws = 2048;
    public const int MaxSamples = 32;

    // A subtle contact under feet and bases (docs: graphics3d README "SSAO from what moves").
    public const float DefaultRadius = 0.4f;        // m: how far an occluder counts
    public const float DefaultStrength = 1f;
    public const float DefaultBias = 0.15f;         // the sine of the angle an occluder must stand above the surface
    public const float DefaultThickness = 0.01f;    // m an occluder must stand above the surface
    public const float DefaultMaxDarkening = 0.1f;  // the most it takes from the ambient
    public const int DefaultSamples = 24;           // eight directions of three steps
    public const float DefaultNearFadeStart = 0.6f; // m: nothing nearer the eye than this
    public const float DefaultNearFadeEnd = 1.5f;   // full from here
    public const float DefaultFadeStart = 25f;      // m: full to here, none past FadeEnd
    public const float DefaultFadeEnd = 40f;

    public static bool Enabled { get; set; }
    // Its passes at half the scene's width and height, and the lit shaders find each pixel's between the texels
    // of its own surface (lighting3d env_ssao). Off: at the scene's size. Taken by the next SetSize.
    public static bool HalfSize { get; set; } = true;
    public static float Radius { get; set; } = DefaultRadius;
    public static float Strength { get; set; } = DefaultStrength;
    public static float Bias { get; set; } = DefaultBias;
    public static float Thickness { get; set; } = DefaultThickness;
    public static float MaxDarkening { get; set; } = DefaultMaxDarkening;
    public static int Samples { get; set; } = DefaultSamples;
    public static float NearFadeStart { get; set; } = DefaultNearFadeStart;
    public static float NearFadeEnd { get; set; } = DefaultNearFadeEnd;
    public static float FadeStart { get; set; } = DefaultFadeStart;
    public static float FadeEnd { get; set; } = DefaultFadeEnd;
    // An occluder's own pixels get it too (a body from its own arms and from another body).
    public static bool OccludersReceive { get; set; }
    // The draws recorded while this is on occlude; the rest only receive. The caller sets it
    // around its characters and props (Begin turns it off).
    public static bool Occluding { get; set; }
    // The occlusion alone in grey over the scene (DrawDebug); an occluder's own open pixels blue.
    public static bool Debug { get; set; }
    // Instead: every draw's depth in 1 m bands, the occluders' in red.
    public static bool DebugDepth { get; set; }

    public static void ResetSettings()
    {
        Radius = DefaultRadius;
        Strength = DefaultStrength;
        Bias = DefaultBias;
        Thickness = DefaultThickness;
        MaxDarkening = DefaultMaxDarkening;
        Samples = DefaultSamples;
        NearFadeStart = DefaultNearFadeStart;
        NearFadeEnd = DefaultNearFadeEnd;
        FadeStart = DefaultFadeStart;
        FadeEnd = DefaultFadeEnd;
        OccludersReceive = false;
        HalfSize = true;
        Everywhere = false;
        Debug = false;
        DebugDepth = false;
    }

    // Nothing is left out: every pixel worked out, also where no occluder can reach it, the occluders drawn into
    // both depths and every blur's taps weighed (comparisons: the picture is the same).
    public static bool Everywhere { get; set; }
    public const int TileSize = 32;                 // texels of its targets
    private const float Farthest = 1e6f;
    private const int TileMargin = 6;               // texels the blur and the lit shaders look past a pixel, and some

    private struct Item
    {
        public RenderMesh Mesh;
        public int FirstIndex;
        public int IndexCount;
        public int PaletteRow;      // Shapes3D's joint palette row, -1 = a static mesh
        public bool Occluder;
        public ClipBox Box;         // an occluder's
        public Matrix4x4 Model;
    }

    // Mirrored by ssao3d after its 80-byte header.
    [StructLayout(LayoutKind.Sequential)]
    private struct AoParams
    {
        public Vector4 Projection;  // x: P11, y: P22, z, w: a depth z is at distance z_w = x / (z - y) (Depth)
        public Vector4 Tuning;      // x: radius (m), y: strength, z: bias, w: max darkening
        public Vector4 Options;     // x: samples, y: thickness (m), z, w: the depths' size
        public Vector4 Fade;        // x, y: near fade (m), z, w: far fade (m)
        public Vector4 Mode;        // x: 1 = occluders receive
    }

    // Mirrored by ssao_blur3d. It writes r: the light left, g: as ssao3d, b: the pixel's depth (env_ssao, at half size).
    [StructLayout(LayoutKind.Sequential)]
    private struct BlurParams
    {
        public Vector4 Depth;       // xy: as AoParams.Projection.zw; z: 1 = also where nothing is taken (Everywhere)
        public Vector4 Step;        // xy: the direction in texels; zw: the target's size
    }

    // Mirrored by ssao_apply3d (the debug view).
    [StructLayout(LayoutKind.Sequential)]
    private struct DebugParams
    {
        public Vector4 Depth;       // xy: as AoParams.Projection.zw; zw: the targets' size
        public Vector4 Mode;        // x: 1 the occlusion, 2 the depths; y: texels a pixel of the scene
    }

    private static Shader? _aoShader, _blurShader, _debugShader;
    private static int _aoDepthSlot = -1, _aoOccSlot = -1, _blurAoSlot = -1, _blurDepthSlot = -1, _blurOccSlot = -1;
    private static int _debugAoSlot = -1, _debugDepthSlot = -1, _debugOccSlot = -1;
    private static RenderTexture? _depth, _occ, _ao, _blur;     // _depth: what does not occlude
    private static RenderMesh _mesh;
    private static RenderMesh _tileMesh;                        // the tiles to work out, in rows' runs, as quads
    private static MeshVertex3D[] _tileVertices = [];
    private static (float Near, float Far)[] _tiles = [];       // the distances an occluder can reach there; Near over Far: none
    private static Vector2Int _tileCount;
    private static int _quads;
    private static Item[] _items = [];
    private static int _count;
    private static int _occluders;
    private static int _gpuSection = -1;
    private static Vector2Int _sceneSize;
    private static bool _half;
    private static Vector2 _depthTerms;

    public static bool IsInitialized => _debugShader != null && _mesh.Handle != nuint.Zero;
    // On, with its targets made for this frame (SetSize): the frame's lit draws read it
    // (Environment3D sets env_ssao_on from this).
    public static bool Active => Enabled && IsInitialized && _ao != null;
    // Between Begin and Render: Shapes3D's opaque draws are kept and the lit draws bind Texture.
    public static bool Recording { get; private set; }
    // The occlusion the lit draws read while Recording (Shapes3D.BindSsao), else none (white).
    public static nuint Texture => Recording && _ao != null ? _ao.Handle : nuint.Zero;
    // How the targets' size stands to the scene's (env_ssao_on.w): 0 the same; half, rounded up: 1, and 1 more when
    // the scene is an odd number of pixels across, 2 more when down.
    internal static int ShaderSize => !_half ? 0 : 1 + (_sceneSize.X & 1) + 2 * (_sceneSize.Y & 1);
    // Of the last Render: the draws drawn again, the occluders among them, whether it computed
    // any, those that found no room.
    public static int LastDraws { get; private set; }
    public static int LastOccluders { get; private set; }
    public static bool LastDrawn { get; private set; }
    public static int Dropped { get; private set; }
    public static int Draws { get; private set; }       // frames it computed, since start
    public static float LastShare { get; private set; } // the share of the picture the last Render worked out
    public static Vector2Int Size => _depth != null ? new Vector2Int(_depth.Width, _depth.Height) : default;

    // After the graphics driver is up: the loaded shaders (not owned).
    public static void Init(Shader? ao, Shader? blur, Shader? debug)
    {
        Shutdown();
        if (ao == null || blur == null || debug == null) return;
        _aoDepthSlot = Shapes3D.FindTextureSlot(ao, "ao_depth");
        _aoOccSlot = Shapes3D.FindTextureSlot(ao, "occ_depth");
        _blurAoSlot = Shapes3D.FindTextureSlot(blur, "ao_source");
        _blurDepthSlot = Shapes3D.FindTextureSlot(blur, "ao_depth");
        _blurOccSlot = Shapes3D.FindTextureSlot(blur, "occ_depth");
        _debugAoSlot = Shapes3D.FindTextureSlot(debug, "ao_texture");
        _debugDepthSlot = Shapes3D.FindTextureSlot(debug, "ao_depth");
        _debugOccSlot = Shapes3D.FindTextureSlot(debug, "occ_depth");
        if (_aoDepthSlot < 0 || _aoOccSlot < 0 || _blurAoSlot < 0 || _blurDepthSlot < 0 || _blurOccSlot < 0 || _debugAoSlot < 0 || _debugDepthSlot < 0 || _debugOccSlot < 0)
        {
            Log.Error("Ssao3D: a shader lacks its texture (import again); no SSAO.");
            return;
        }
        _aoShader = ao;
        _blurShader = blur;
        _debugShader = debug;
        _gpuSection = FrameProfiler.RegisterSection("ssao");
        _items = new Item[MaxDraws];
        Graphics.PreparePipeline<MeshVertex3D>(ao, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        Graphics.PreparePipeline<MeshVertex3D>(blur, BlendMode.None, PipelineTarget.Of(TextureFormat.BGRA8));
        Graphics.PreparePipeline<MeshVertex3D>(ao, BlendMode.None, PipelineTarget.Of(TextureFormat.RGBA16F));
        Graphics.PreparePipeline<MeshVertex3D>(blur, BlendMode.None, PipelineTarget.Of(TextureFormat.RGBA16F));
        ReadOnlySpan<MeshVertex3D> vertices =
        [
            new(new Vector3(-1, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(3, -1, 0), Vector3.UnitZ, default, default, Vector4.One),
            new(new Vector3(-1, 3, 0), Vector3.UnitZ, default, default, Vector4.One),
        ];
        ReadOnlySpan<uint> indices = [0u, 1u, 2u];
        _mesh = Graphics.CreateMesh<MeshVertex3D>(3, 3, BufferUsage.Static, "Ssao3D", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_mesh, vertices, indices);
    }

    public static void Shutdown()
    {
        DisposeTargets();
        if (_mesh.Handle != nuint.Zero) Graphics.DestroyMesh(_mesh);
        _mesh = default;
        _aoShader = _blurShader = _debugShader = null;
        Recording = false;
        _count = 0;
    }

    private static void DisposeTargets()
    {
        if (_tileMesh.Handle != nuint.Zero) Graphics.DestroyMesh(_tileMesh);
        _tileMesh = default;
        _depth?.Dispose();
        _occ?.Dispose();
        _ao?.Dispose();
        _blur?.Dispose();
        _depth = _occ = _ao = _blur = null;
        _sceneSize = default;
    }

    // The scene pass's size in pixels (Graphics.RenderSize), every frame: true when the targets
    // were made again for it (the first frame it is on, a resize), which allocates. Off, it frees them.
    public static bool SetSize(Vector2Int size)
    {
        if (!Enabled || !IsInitialized || size.X < 1 || size.Y < 1)
        {
            if (_depth != null && !Enabled) DisposeTargets();
            return false;
        }
        if (_depth != null && size == _sceneSize && _half == HalfSize)
            return false;
        DisposeTargets();
        _half = HalfSize;
        var (width, height) = _half ? ((size.X + 1) / 2, (size.Y + 1) / 2) : (size.X, size.Y);
        var format = _half ? TextureFormat.RGBA16F : TextureFormat.BGRA8;       // half: the depth beside it, fine enough to compare
        _depth = RenderTexture.Create(width, height, 1, TextureFormat.Depth32F, "Ssao3D depth");
        _occ = RenderTexture.Create(width, height, 1, TextureFormat.Depth32F, "Ssao3D occluders");
        _ao = RenderTexture.Create(width, height, 1, format, "Ssao3D");
        _blur = RenderTexture.Create(width, height, 1, format, "Ssao3D blur");
        _sceneSize = size;
        MakeTiles(width, height);
        return true;
    }

    // Each frame after Shapes3D.Begin, before the world's first draw.
    public static void Begin()
    {
        _count = 0;
        _occluders = 0;
        LastDraws = 0;
        LastOccluders = 0;
        LastDrawn = false;
        LastShare = 0f;
        Occluding = false;
        Recording = Active;
    }

    // Shapes3D, while Recording: one opaque draw.
    internal static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow, in ClipBox box)
    {
        if (!Recording || indexCount <= 0 || mesh.Handle == nuint.Zero) return;
        if (_count >= MaxDraws)
        {
            Dropped++;
            return;
        }
        _items[_count++] = new Item { Mesh = mesh, FirstIndex = firstIndex, IndexCount = indexCount, PaletteRow = paletteRow, Occluder = Occluding, Box = box, Model = model };
        if (Occluding) _occluders++;
    }

    // A surface drawn with a shader of the caller's own (Shapes3D.BindScene) that reads the occlusion: what
    // the pixels show there, or they count as empty. It only receives. Shapes3D's own shader draws the mesh
    // into the depth, so its vertices must be MeshVertex3D; only their positions count. It draws indexCount
    // indices from the mesh's first one: a part further on can't be given.
    public static void AddSurface(in RenderMesh mesh, int indexCount, in Matrix4x4 model)
    {
        var occluding = Occluding;
        Occluding = false;
        Add(mesh, 0, indexCount, model, -1, ClipBox.Anywhere);
        Occluding = occluding;
    }

    // Stops recording without computing (a frame that ends early, the title's level view): the
    // texture the draws so far bound is cleared, so they read no occlusion.
    public static void Clear()
    {
        var recording = Recording;
        Recording = false;
        Occluding = false;
        _count = 0;
        _occluders = 0;
        if (recording && _ao != null && !Graphics.IsRenderTexturePassActive)
            ClearTarget();
    }

    // Nothing taken, no occluder's own pixel, no depth.
    private static Color Open => new(1f, 0f, 0f, 1f);

    private static void ClearTarget()
    {
        Graphics.BeginPass(_ao!, Open);
        Graphics.EndPass();
    }

    // Stops recording and records the passes that fill Texture (they run before the scene pass).
    // Call once a frame after the last lit draw that should get it, outside a render texture pass.
    // True when it computed occlusion (there was an occluder).
    public static bool Render(in Matrix4x4 viewProjection, in Matrix4x4 projection)
    {
        var count = _count;
        var occluders = _occluders;
        var recording = Recording;
        Recording = false;
        Occluding = false;
        _count = 0;
        _occluders = 0;
        if (!recording || _depth == null || _occ == null || _ao == null || _blur == null || !IsInitialized || Graphics.IsRenderTexturePassActive)
            return false;
        if (occluders == 0 || count == 0 || projection.M34 == 0f || !MarkTiles(count, projection))
        {
            ClearTarget();
            return false;
        }

        _depthTerms = new Vector2(projection.M43, -projection.M33);      // z = x / d + y (HiddenOutline3D.DepthTerms)
        var size = new Vector2(_depth.Width, _depth.Height);

        DepthPass(_depth, viewProjection, count, occluders: false);
        DepthPass(_occ, viewProjection, count, occluders: true);
        LastDraws = count;
        LastOccluders = occluders;

        // The occlusion.
        Graphics.BeginPass(_ao, Open);
        Graphics.GpuMark(_gpuSection);
        using (Graphics.PushState())
        {
            Graphics.SetSortGroup(0);
            Graphics.SetShader(_aoShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(_depth.Handle, _aoDepthSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _aoDepthSlot);
            Graphics.SetTexture(_occ.Handle, _aoOccSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _aoOccSlot);
            var nearEnd = MathF.Max(NearFadeEnd, NearFadeStart + 0.01f);
            var farEnd = MathF.Max(FadeEnd, FadeStart + 0.01f);
            Graphics.SetDrawParameters(new AoParams
            {
                Projection = new Vector4(projection.M11, projection.M22, _depthTerms.X, _depthTerms.Y),
                Tuning = new Vector4(MathF.Max(Radius, 0.01f), MathF.Max(Strength, 0f), Math.Clamp(Bias, 0f, 0.95f), Math.Clamp(MaxDarkening, 0f, 1f)),
                Options = new Vector4(Math.Clamp(Samples, 1, MaxSamples), MathF.Max(Thickness, 0f), size.X, size.Y),
                Fade = new Vector4(NearFadeStart, nearEnd, FadeStart, farEnd),
                Mode = new Vector4(OccludersReceive ? 1f : 0f, 0f, 0f, 0f),
            });
            DrawTiles();
        }
        Graphics.EndPass();

        // Blurred across into _blur, then down back into _ao (the texture the draws bound).
        Blur(_ao, _blur, new Vector2(1f, 0f));
        Blur(_blur, _ao, new Vector2(0f, 1f));
        LastDrawn = true;
        Draws++;
        return true;
    }

    private static void MakeTiles(int width, int height)
    {
        _tileCount = new Vector2Int((width + TileSize - 1) / TileSize, (height + TileSize - 1) / TileSize);
        var count = _tileCount.X * _tileCount.Y;
        _tiles = new (float, float)[count];
        _tileVertices = new MeshVertex3D[count * 4];
        var indices = new uint[count * 6];
        for (var i = 0; i < count; i++)
            for (var k = 0; k < 6; k++)
                indices[i * 6 + k] = (uint)(i * 4 + (k < 3 ? k : k == 3 ? 0 : k - 2));
        _tileMesh = Graphics.CreateMesh<MeshVertex3D>(count * 4, count * 6, BufferUsage.Dynamic, "Ssao3D tiles", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh(_tileMesh, _tileVertices, indices);
    }

    // The tiles an occluder's reach touches, each with the distances from the eye it does so at. False: none.
    private static bool MarkTiles(int count, in Matrix4x4 projection)
    {
        var size = new Vector2(_depth!.Width, _depth.Height);
        Array.Fill(_tiles, Everywhere ? (0f, Farthest) : (float.PositiveInfinity, float.NegativeInfinity));
        for (var i = 0; i < count && !Everywhere; i++)
            if (_items[i].Occluder)
                Mark(_items[i].Box, projection, size, _tiles, _tileCount);

        _quads = 0;
        var worked = 0;
        for (var y = 0; y < _tileCount.Y; y++)
            for (var x = 0; x < _tileCount.X;)
            {
                var first = x;
                var tile = _tiles[y * _tileCount.X + x];
                while (x < _tileCount.X && _tiles[y * _tileCount.X + x] == tile) x++;
                if (tile.Near > tile.Far) continue;
                worked += x - first;
                var (x0, x1) = (first * TileSize / size.X * 2f - 1f, x * TileSize / size.X * 2f - 1f);
                var (y0, y1) = (1f - y * TileSize / size.Y * 2f, 1f - (y + 1) * TileSize / size.Y * 2f);
                var range = new Vector2(tile.Near, tile.Far);
                var v = _tileVertices.AsSpan(_quads++ * 4, 4);
                v[3] = new(new Vector3(x0, y0, 0f), Vector3.UnitZ, default, range, Vector4.One);
                v[2] = new(new Vector3(x1, y0, 0f), Vector3.UnitZ, default, range, Vector4.One);
                v[1] = new(new Vector3(x1, y1, 0f), Vector3.UnitZ, default, range, Vector4.One);
                v[0] = new(new Vector3(x0, y1, 0f), Vector3.UnitZ, default, range, Vector4.One);
            }
        LastShare = worked / (float)_tiles.Length;
        if (_quads == 0) return false;
        Graphics.UpdateMeshVertices<MeshVertex3D>(_tileMesh, 0, _tileVertices.AsSpan(0, _quads * 4));
        return true;
    }

    internal static void Mark(in ClipBox box, in Matrix4x4 projection, Vector2 size, Span<(float Near, float Far)> tiles, Vector2Int count)
    {
        var reach = MathF.Max(Radius, 0.01f);
        var across = reach * (MathF.Abs(projection.M11) + MathF.Abs(projection.M31));
        var up = reach * (MathF.Abs(projection.M22) + MathF.Abs(projection.M32));
        // It counts nowhere nearer than the near fade nor past the far one.
        var near = MathF.Max(box.Min.Z - reach, MathF.Max(NearFadeStart, 0.01f));
        var far = MathF.Min(box.Max.Z + reach, MathF.Max(FadeEnd, FadeStart + 0.01f));
        if (!(near < far)) return;
        var (left, right) = Span(box.Min.X - across, box.Max.X + across, near, far, size.X, count.X);
        var (top, bottom) = Span(-box.Max.Y - up, -box.Min.Y + up, near, far, size.Y, count.Y);
        // An occluder's own pixels nearer or further than that still say so to their neighbours' blur.
        var range = (Near: MathF.Max((box.Min.Z - reach) * 0.99f, 0f), Far: MathF.Min((box.Max.Z + reach) * 1.01f, Farthest));
        for (var y = top; y <= bottom; y++)
            for (var x = left; x <= right; x++)
            {
                ref var tile = ref tiles[y * count.X + x];
                tile = (MathF.Min(tile.Near, range.Near), MathF.Max(tile.Far, range.Far));
            }
    }

    // The tiles from min to max of clip space between two distances: the last under the first when it is off the screen.
    private static (int First, int Last) Span(float min, float max, float near, float far, float texels, int tiles)
    {
        var from = (MathF.Min(min / near, min / far) * 0.5f + 0.5f) * texels - TileMargin;
        var to = (MathF.Max(max / near, max / far) * 0.5f + 0.5f) * texels + TileMargin;
        if (!(from < texels && to >= 0f)) return (0, -1);
        return ((int)(MathF.Max(from, 0f) / TileSize), Math.Min((int)(MathF.Min(to, texels) / TileSize), tiles - 1));
    }

    private static void DrawTiles()
    {
        Graphics.SetViewProjection(Matrix4x4.Identity);
        Graphics.SetMesh(_tileMesh);
        Graphics.DrawElements(_quads * 6, 0, 0);
    }

    private static void DepthPass(RenderTexture target, in Matrix4x4 viewProjection, int count, bool occluders)
    {
        Graphics.BeginPass(target, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        Graphics.SetSortGroup(0);
        for (var i = 0; i < count; i++)
        {
            ref readonly var item = ref _items[i];
            if (item.Occluder != occluders && (occluders || !Everywhere)) continue;
            Shapes3D.DrawShadowCaster(new ShadowCaster
            {
                Mesh = item.Mesh, FirstIndex = item.FirstIndex, IndexCount = item.IndexCount, Model = item.Model, PaletteRow = item.PaletteRow,
            }, viewProjection);
        }
        Graphics.EndPass();
    }

    private static void Blur(RenderTexture from, RenderTexture to, Vector2 direction)
    {
        Graphics.BeginPass(to, Open);
        Graphics.GpuMark(_gpuSection);
        using (Graphics.PushState())
        {
            Graphics.SetSortGroup(0);
            Graphics.SetShader(_blurShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(from.Handle, _blurAoSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _blurAoSlot);
            Graphics.SetTexture(_depth!.Handle, _blurDepthSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _blurDepthSlot);
            Graphics.SetTexture(_occ!.Handle, _blurOccSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _blurOccSlot);
            Graphics.SetDrawParameters(new BlurParams
            {
                Depth = new Vector4(_depthTerms.X, _depthTerms.Y, Everywhere ? 1f : 0f, 0f),
                Step = new Vector4(direction.X, direction.Y, to.Width, to.Height),
            });
            DrawTiles();
        }
        Graphics.EndPass();
    }

    // Debug / DebugDepth: the last Render's occlusion (or depths) over the scene where this sorts
    // (the current layer and sort group, at order), in the scene pass. False when it drew nothing.
    public static bool DrawDebug(ushort order)
    {
        if (!(Debug || DebugDepth) || !LastDrawn || _ao == null || _depth == null || _occ == null || !IsInitialized || Graphics.IsRenderTexturePassActive)
            return false;
        using (Graphics.PushState())
        {
            Graphics.SetShader(_debugShader!);
            Graphics.SetBlendMode(BlendMode.None);
            Graphics.SetTexture(_ao.Handle, _debugAoSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _debugAoSlot);
            Graphics.SetTexture(_depth.Handle, _debugDepthSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _debugDepthSlot);
            Graphics.SetTexture(_occ.Handle, _debugOccSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, _debugOccSlot);
            Graphics.SetDrawParameters(new DebugParams
            {
                Depth = new Vector4(_depthTerms.X, _depthTerms.Y, _ao.Width, _ao.Height),
                Mode = new Vector4(DebugDepth ? 2f : 1f, _half ? 0.5f : 1f, 0f, 0f),
            });
            FullScreen(order);
            Graphics.ClearDrawParameters();
        }
        return true;
    }

    private static void FullScreen(ushort order)
    {
        Graphics.SetViewProjection(Matrix4x4.Identity);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(3, 0, order);
    }
}
