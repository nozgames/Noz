//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An outline of things that the scene may hide, for finding what is behind a wall: a band of a
//  constant width in pixels round their silhouettes, and an optional faint fill. Two styles:
//    - Whole: round the whole silhouette, through walls and in plain view alike;
//    - Hidden: round the hidden part only; a part in plain view gets nothing.
//  Outline3D is the other one, a selection's outline round what is seen.
//
//  In two steps, with no copy or resolve of the scene's depth:
//    - the mask (hidden_mask3d, hidden_mask3d_skinned): the things alone, drawn again before the
//      scene into an R32UInt target with its own depth; a pixel is the thing's id and the
//      distance the scene must be nearer than to hide it: the thing's own less a margin;
//    - in the scene pass a quad over each thing's part of the screen, after what can hide a
//      thing and before the things themselves:
//        Whole (whole_outline3d): no depth test. The band is outside the silhouette and a pixel
//        inside it, and the thing's body, drawn later, covers the inside where it is seen.
//        Between the two steps the mask's tiles of 8 x 8 pixels are told which things they hold
//        (whole_tiles3d), so a quad costs little away from its silhouette: up close it is the
//        whole screen.
//        Hidden (hidden_outline3d): the quad gives the mask's distance as its depth under a test
//        turned round (DepthMode.Behind), so a sample passes where what the pass holds is in
//        front. What is drawn before the quads can hide a thing; what is drawn after them lies
//        over the outline and hides nothing. The band is inside the silhouette, where the thing's
//        own depth is known: just outside it a wall beside a thing in plain view would count as
//        hiding it.
//
//  Frame use:
//      Shapes3D.Begin(viewProjection);
//      ... level, props ...                        // can hide a thing: an earlier sort group
//      if (HiddenOutline3D.Begin(color, groundY))  // what is drawn from here is one thing, in a
//          { ... its Shapes3D draws ... HiddenOutline3D.End(); }                   // later group
//      Shapes3D.End();
//      HiddenOutline3D.Draw(...);                  // in the sort group of what can hide, after it
//
//  Shapes3D records a thing's opaque draws as it makes them (mesh, index range, matrix, palette
//  row), as it does shadow casters, so a thing is whatever its drawing code draws and nothing is
//  posed twice. With no thing in a frame Draw does nothing: no pass, no GPU work. Nothing
//  allocates but SetSize, which makes the mask at the scene's size: call it every frame, it only
//  works when the size changed. A perspective view only.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

// Mirrored by hidden_mask3d and hidden_mask3d_skinned after their 80-byte header.
[StructLayout(LayoutKind.Sequential)]
public struct HiddenMask3DParams
{
    public Matrix4x4 Model;
    public Vector4 Eye;         // xyz: the camera; w: the height of the ground the thing stands on
    public Vector4 Margin;      // HiddenOutline3D.Margin, MarginPerMeter, GroundSlack, unused
    public Vector4 Thing;       // x: the id (1..255); y: joint palette row
}

// Mirrored by hidden_outline3d and whole_outline3d after their 80-byte header.
[StructLayout(LayoutKind.Sequential)]
public struct HiddenOutline3DParams
{
    public Vector4 Rect;        // clip space: xy the least corner, zw the greatest
    public Vector4 Mask;        // xy: the mask's size in texels; z: the band's width in texels; w: the thing's id
    public Vector4 Depth;       // a distance d is the depth x / d + y (Hidden); z: the fill's share of the colour's alpha
    public Vector4 Color;
}

public enum HiddenOutlineStyle
{
    Hidden,     // where the scene hides a thing
    Whole,      // round all of it, hidden or not
}

public static class HiddenOutline3D
{
    public const string MaskShaderName = "hidden_mask3d";
    public const string SkinnedMaskShaderName = "hidden_mask3d_skinned";
    public const string HiddenShaderName = "hidden_outline3d";
    public const string WholeShaderName = "whole_outline3d";
    public const string WholeTilesShaderName = "whole_tiles3d";
    public const int MaxThings = 64;            // in a frame (an id is 8 bits)
    public const int MaxDraws = 384;            // theirs
    public const float MaxWidthPixels = 6f;     // the outline shaders' MaxReach; no more than a tile
    public const int TileSize = 8;              // whole_tiles3d's, whole_outline3d's

    public const float DefaultMargin = 0.35f;
    public const float DefaultMarginPerMeter = 0.01f;
    public const float DefaultGroundSlack = 0.04f;

    // Hidden: how far in front of a thing the scene must be to hide it, along the view: meters, plus so
    // much per meter of distance. Less is a touch (a hand in a wall, a step's edge).
    public static float Margin { get; set; } = DefaultMargin;
    public static float MarginPerMeter { get; set; } = DefaultMarginPerMeter;
    // The ground given to Begin doesn't hide what is under it (feet sunk into it): such a point is
    // hidden only by what is in front of the ground there. Counted from this much over it (m),
    // for ground that isn't quite level.
    public static float GroundSlack { get; set; } = DefaultGroundSlack;

    private struct Thing
    {
        public Color Color;
        public float Ground;
        public Vector4 Rect;    // clip space, as HiddenOutline3DParams.Rect; this frame's, by Draw
    }

    private struct Part
    {
        public RenderMesh Mesh;
        public int FirstIndex, IndexCount;
        public int PaletteRow;  // -1: a static mesh
        public int Thing;
        public Matrix4x4 Model;
        public Vector3 Center;  // world, a sphere round it
        public float Radius;
    }

    private static readonly Thing[] _things = new Thing[MaxThings];
    private static readonly Part[] _parts = new Part[MaxDraws];
    private static int _thingCount;
    private static int _partCount;
    private static bool _open;
    private static bool _paused;
    private static Shader? _maskShader, _skinnedMaskShader, _hiddenShader, _wholeShader, _wholeTilesShader;
    private static int _paletteSlot = -1, _hiddenMaskSlot = -1, _wholeMaskSlot = -1, _wholeTilesSlot = -1, _tilesMaskSlot = -1;
    private static RenderTexture? _target, _tiles;
    private static RenderMesh _quad;
    private static int _gpuSection = -1;

    public static bool IsAvailable => _maskShader != null;
    // Whether draws are being recorded (between Begin and End).
    public static bool Recording => _open && !_paused;
    // Of the last Draw: things and their draws, how many draws found no room, the mask's size.
    public static int LastThings { get; private set; }
    public static int LastDraws { get; private set; }
    public static int Dropped { get; private set; }
    public static Vector2Int Size => _target != null ? new Vector2Int(_target.Width, _target.Height) : default;

    // After the graphics driver is up: the loaded shaders (not owned).
    public static void Init(Shader mask, Shader skinnedMask, Shader hidden, Shader whole, Shader wholeTiles)
    {
        Shutdown();
        _maskShader = mask;
        _skinnedMaskShader = skinnedMask;
        _hiddenShader = hidden;
        _wholeShader = whole;
        _wholeTilesShader = wholeTiles;
        _paletteSlot = Shapes3D.FindTextureSlot(skinnedMask, "joint_palette");
        _hiddenMaskSlot = Shapes3D.FindTextureSlot(hidden, "hidden_mask");
        _wholeMaskSlot = Shapes3D.FindTextureSlot(whole, "hidden_mask");
        _wholeTilesSlot = Shapes3D.FindTextureSlot(whole, "whole_tiles");
        _tilesMaskSlot = Shapes3D.FindTextureSlot(wholeTiles, "hidden_mask");
        _gpuSection = FrameProfiler.RegisterSection("hidden outline");
        if (_paletteSlot < 0 || _hiddenMaskSlot < 0 || _wholeMaskSlot < 0 || _wholeTilesSlot < 0 || _tilesMaskSlot < 0)
        {
            Log.Error("HiddenOutline3D: a shader lacks its texture (import again); no hidden outlines.");
            _maskShader = null;
            return;
        }
        var ids = PipelineTarget.Of(TextureFormat.R32UInt, depth: true);
        Graphics.PreparePipeline<MeshVertex3D>(mask, BlendMode.None, ids);
        Graphics.PreparePipeline<SkinnedVertex3D>(skinnedMask, BlendMode.None, ids);
        Graphics.PreparePipeline<MeshVertex3D>(wholeTiles, BlendMode.None, PipelineTarget.Of(TextureFormat.R32UInt));
        Graphics.PreparePipeline<MeshVertex3D>(hidden, BlendMode.Alpha, PipelineTarget.Scene, DepthMode.Behind);
        Graphics.PreparePipeline<MeshVertex3D>(whole, BlendMode.Alpha, PipelineTarget.Scene);
        _quad = Graphics.CreateMesh<MeshVertex3D>(4, 6, BufferUsage.Static, "HiddenOutline3D");
        MeshVertex3D[] vertices =
        [
            new(new(-.5f, -.5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(0, 0), Vector4.One),
            new(new(.5f, -.5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(1, 0), Vector4.One),
            new(new(.5f, .5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(1, 1), Vector4.One),
            new(new(-.5f, .5f, 0), Vector3.UnitZ, new(1, 0, 0, 1), new(0, 1), Vector4.One),
        ];
        Graphics.UpdateMesh<MeshVertex3D>(_quad, vertices, new ushort[] { 0, 1, 2, 2, 3, 0 });
    }

    public static void Shutdown()
    {
        _target?.Dispose();
        _tiles?.Dispose();
        _target = _tiles = null;
        if (_quad.Handle != nuint.Zero) Graphics.DestroyMesh(_quad);
        _quad = default;
        _maskShader = _skinnedMaskShader = _hiddenShader = _wholeShader = _wholeTilesShader = null;
        Clear();
    }

    // The scene pass's size in pixels (Graphics.RenderSize), every frame: true when the mask was
    // made again for it (the first time, a resize), which allocates.
    public static bool SetSize(Vector2Int size)
    {
        if (_maskShader == null || size.X < 1 || size.Y < 1 || (_target != null && _target.Width == size.X && _target.Height == size.Y))
            return false;
        _target?.Dispose();
        _tiles?.Dispose();
        _target = RenderTexture.Create(size.X, size.Y, 1, TextureFormat.R32UInt, "HiddenOutline3D", depth: true);
        _tiles = RenderTexture.Create((size.X + TileSize - 1) / TileSize, (size.Y + TileSize - 1) / TileSize, 1, TextureFormat.R32UInt, "HiddenOutline3D tiles");
        return true;
    }

    // Shapes3D's opaque draws from here to End are one thing, outlined in color. groundY: the
    // height of the ground it stands on (GroundSlack). False (nothing is recorded) when there is
    // nothing to see of it or no room for it.
    public static bool Begin(in Color color, float groundY)
    {
        End();
        if (_maskShader == null || color.A <= 0f)
            return false;
        if (_thingCount >= MaxThings)
        {
            Dropped++;
            return false;
        }
        Shapes3D.Flush();       // the shapes before it aren't its
        _things[_thingCount++] = new Thing { Color = color, Ground = groundY };
        _open = true;
        return true;
    }

    public static void End()
    {
        if (!_open) return;
        Shapes3D.Flush();       // its own shapes are
        _open = false;
        _paused = false;
    }

    // What is drawn from Pause to Resume is not the open thing's: sparks, a flame. They move over
    // its edge without being part of its shape, and would each get a line of their own.
    public static void Pause()
    {
        if (!Recording) return;
        Shapes3D.Flush();
        _paused = true;
    }

    public static void Resume()
    {
        if (!_paused) return;
        Shapes3D.Flush();
        _paused = false;
    }

    // Shapes3D, while Recording: one opaque draw of the open thing in a sphere (world).
    internal static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow, in Vector3 center, float radius)
    {
        if (!Recording || indexCount <= 0) return;
        if (_partCount >= MaxDraws)
        {
            Dropped++;
            return;
        }
        _parts[_partCount++] = new Part
        {
            Mesh = mesh, FirstIndex = firstIndex, IndexCount = indexCount, PaletteRow = paletteRow,
            Thing = _thingCount - 1, Model = model, Center = center, Radius = radius,
        };
    }

    // Drops what was recorded without drawing it.
    public static void Clear()
    {
        _open = _paused = false;
        _thingCount = _partCount = 0;
        LastThings = LastDraws = 0;
    }

    // The mask, then the outlines over the scene in the current layer and sort group at order,
    // and empties the list. After Shapes3D.End (the palette rows are up by then), outside any
    // render texture pass. The outlines draw over (Hidden: and test against) what the pass holds
    // where they sort. widthPixels: the band's, in the scene's pixels; fill: the share of the
    // colour's alpha the rest of it gets (0: none). True when it drew any.
    public static bool Draw(in Matrix4x4 view, in Matrix4x4 projection, in Vector3 cameraPosition, HiddenOutlineStyle style, float widthPixels, float fill, ushort order = 0)
    {
        End();
        var things = _thingCount;
        var parts = _partCount;
        _thingCount = _partCount = 0;
        LastThings = LastDraws = 0;
        if (parts == 0 || _maskShader == null || _target == null || _quad.Handle == nuint.Zero || projection.M34 == 0f)
            return false;

        for (var i = 0; i < things; i++)
            _things[i].Rect = new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        for (var i = 0; i < parts; i++)
        {
            ref readonly var part = ref _parts[i];
            ref var rect = ref _things[part.Thing].Rect;
            var r = ScreenRect(Vector3.Transform(part.Center, view), part.Radius, projection);
            rect = new Vector4(MathF.Min(rect.X, r.X), MathF.Min(rect.Y, r.Y), MathF.Max(rect.Z, r.Z), MathF.Max(rect.W, r.W));
        }
        var whole = style == HiddenOutlineStyle.Whole;
        var width = Math.Clamp(widthPixels, 1f, MaxWidthPixels);
        var grow = whole ? 2f * (MathF.Ceiling(width) + 1f) * new Vector2(1f / _target.Width, 1f / _target.Height) : Vector2.Zero;
        var any = false;
        for (var i = 0; i < things; i++)
        {
            ref var rect = ref _things[i].Rect;
            rect += new Vector4(-grow.X, -grow.Y, grow.X, grow.Y);     // the band outside the silhouette
            any |= Visible(rect);
        }
        if (!any)
            return false;

        DrawMask(parts, view * projection, cameraPosition);
        if (whole) DrawTiles();

        _lastFrame = Graphics.FrameRevision;
        _lastThings = things;
        _lastWhole = whole;
        _lastWidth = width;
        _lastFill = fill;
        _lastDepth = DepthTerms(projection);
        DrawQuads(order);
        return true;
    }

    // The outlines of this frame's Draw laid over the scene again, in the current layer and sort
    // group at order (over something drawn over them since: a softened picture of the world, a
    // scope's surround), from the same mask. False when Draw drew none this frame.
    public static bool DrawAgain(ushort order)
    {
        if (_lastFrame != Graphics.FrameRevision || _lastThings == 0 || _target == null)
            return false;
        var counted = LastThings;
        DrawQuads(order);
        LastThings = counted;
        return true;
    }

    private static long _lastFrame = -1;
    private static int _lastThings;
    private static bool _lastWhole;
    private static float _lastWidth, _lastFill;
    private static Vector4 _lastDepth;

    private static void DrawQuads(ushort order)
    {
        var whole = _lastWhole;
        var things = _lastThings;
        var width = _lastWidth;
        var fill = _lastFill;
        Graphics.GpuMark(_gpuSection, order);
        using (Graphics.PushState())
        {
            var maskSlot = whole ? _wholeMaskSlot : _hiddenMaskSlot;
            var target = _target!;
            Graphics.SetShader(whole ? _wholeShader! : _hiddenShader!);
            Graphics.SetBlendMode(BlendMode.Alpha);
            if (!whole) Graphics.SetDepthMode(DepthMode.Behind);
            Graphics.SetTexture(target.Handle, maskSlot);
            Graphics.SetTextureFilter(TextureFilter.Point, maskSlot);
            if (whole)
            {
                Graphics.SetTexture(_tiles!.Handle, _wholeTilesSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _wholeTilesSlot);
            }
            Graphics.SetViewProjection(Matrix4x4.Identity);
            Graphics.SetMesh(_quad);
            for (var i = 0; i < things; i++)
            {
                ref readonly var t = ref _things[i];
                if (!Visible(t.Rect)) continue;
                Graphics.SetDrawParameters(new HiddenOutline3DParams
                {
                    Rect = Vector4.Clamp(t.Rect, -Vector4.One, Vector4.One),
                    Mask = new Vector4(target.Width, target.Height, width, i + 1),
                    Depth = _lastDepth with { Z = Math.Clamp(fill, 0f, 1f) },
                    Color = new Vector4(t.Color.R, t.Color.G, t.Color.B, t.Color.A),
                });
                Graphics.DrawElements(6, 0, order);
                LastThings++;
            }
            Graphics.ClearDrawParameters();
        }
    }

    private static void DrawMask(int parts, in Matrix4x4 viewProjection, in Vector3 cameraPosition)
    {
        var margin = new Vector4(Margin, MarginPerMeter, GroundSlack, 0f);
        Graphics.BeginPass(_target!, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        Graphics.SetSortGroup(0);
        Graphics.SetBlendMode(BlendMode.None);
        for (var i = 0; i < parts; i++)
        {
            ref readonly var part = ref _parts[i];
            if (!Visible(_things[part.Thing].Rect)) continue;
            var skinned = part.PaletteRow >= 0;
            Graphics.SetShader(skinned ? _skinnedMaskShader! : _maskShader!);
            if (skinned)
            {
                Graphics.SetTexture(Shapes3D.PaletteTexture, _paletteSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _paletteSlot);
            }
            Graphics.SetDrawParameters(new HiddenMask3DParams
            {
                Model = part.Model,
                Eye = new Vector4(cameraPosition, _things[part.Thing].Ground),
                Margin = margin,
                Thing = new Vector4(part.Thing + 1, part.PaletteRow, 0f, 0f),
            });
            Graphics.SetViewProjection(part.Model * viewProjection);
            Graphics.SetMesh(part.Mesh);
            Graphics.DrawElements(part.IndexCount, part.FirstIndex);
            LastDraws++;
        }
        Graphics.EndPass();
    }

    private static void DrawTiles()
    {
        Graphics.BeginPass(_tiles!, Color.Transparent);
        Graphics.GpuMark(_gpuSection);
        Graphics.SetSortGroup(0);
        Graphics.SetBlendMode(BlendMode.None);
        Graphics.SetShader(_wholeTilesShader!);
        Graphics.SetTexture(_target!.Handle, _tilesMaskSlot);
        Graphics.SetTextureFilter(TextureFilter.Point, _tilesMaskSlot);
        Graphics.SetViewProjection(Matrix4x4.Identity);
        Graphics.SetMesh(_quad);
        Graphics.DrawElements(6, 0);
        Graphics.EndPass();
    }

    private static bool Visible(in Vector4 rect) => rect.Z > -1f && rect.X < 1f && rect.W > -1f && rect.Y < 1f;

    // A perspective projection's depth of a point at a distance d along the view: X / d + Y.
    public static Vector4 DepthTerms(in Matrix4x4 projection) => new(projection.M43, -projection.M33, 0f, 0f);

    // The part of the screen (clip space: xy least, zw greatest) a sphere can cover; center is
    // in view space (looking down -Z). All of it when the sphere reaches the camera's plane.
    public static Vector4 ScreenRect(in Vector3 center, float radius, in Matrix4x4 projection)
    {
        var near = -center.Z - radius;
        var far = -center.Z + radius;
        if (far <= 0f)
            return new Vector4(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);     // behind the camera
        if (near <= 1e-3f)
            return new Vector4(-1f, -1f, 1f, 1f);
        float x0 = center.X - radius, x1 = center.X + radius, y0 = center.Y - radius, y1 = center.Y + radius;
        return new Vector4(
            (x0 < 0f ? x0 / near : x0 / far) * projection.M11 - projection.M31,
            (y0 < 0f ? y0 / near : y0 / far) * projection.M22 - projection.M32,
            (x1 > 0f ? x1 / near : x1 / far) * projection.M11 - projection.M31,
            (y1 > 0f ? y1 / near : y1 / far) * projection.M22 - projection.M32);
    }
}
