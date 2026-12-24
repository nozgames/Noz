//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Which thing each pixel of the scene is (tooling, NOZ_DIAGNOSTICS only): the frame's opaque
//  draws through Shapes3D again, into an R32UInt target with its own depth, each pixel the draw's
//  number instead of its colour. The vertices, index ranges, transforms and joint palette rows are
//  the visible draws' own, so the pixels are the picture's (at the middle of the pixel: the
//  picture's own edges are blended, MSAA). Translucent things (effects, decals) have none: a tool
//  finds those by drawing the frame with and without them.
//
//      Ids3D.Arm(size);                     // before a frame: record the next Shapes3D scene
//      Ids3D.Id = 64;                       // ... what is drawn from here on is number 64 (0..255)
//      Ids3D.Render(0, viewProjection, 0);  // after Shapes3D.End, outside a pass: everything
//      Ids3D.Render(1, viewProjection, 64); // ... and only the ids from 64 on, nothing in front
//      var pixels = Ids3D.Read(which);      // a task a frame or two later (Graphics.ReadRenderTextureAsync)
//
//  A pixel is id << 24 | n; n is the triangle of the draw where it was drawn with Triangles on (a
//  level: its index range / 3), else the draw's place in Draws (its mesh, its transform). 0: nothing
//  there (the sky). A setting of Id submits the shapes batched so far, so a recorded frame can differ
//  from the picture in how it lights them: take the picture from a frame that isn't recorded.
//
//  Not recording it costs one test a draw; a build without NOZ_DIAGNOSTICS has none of it.
//

using System.Numerics;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

public static class Ids3D
{
#if NOZ_DIAGNOSTICS
    public const int MaxDraws = 8192;

    // Mirrored by id_mask3d after its 80-byte header.
    [StructLayout(LayoutKind.Sequential)]
    private struct IdParams
    {
        public Vector4 Thing;       // x: the id; y: joint palette row; z: the draw; w: 1 the triangle instead of the draw
    }

    public struct Item
    {
        public RenderMesh Mesh;
        public int FirstIndex, IndexCount;
        public int PaletteRow;      // -1: a static mesh
        public int Id;
        public bool Triangles;
        public Matrix4x4 Model;
    }

    private static readonly Item[] _items = new Item[MaxDraws];
    private static readonly RenderTexture?[] _targets = new RenderTexture?[2];
    private static Shader? _shader, _skinnedShader;
    private static int _paletteSlot = -1;
    private static int _count, _id;

    public static bool Recording { get; private set; }
    public static bool IsAvailable => _shader != null;
    public static ReadOnlySpan<Item> Draws => _items.AsSpan(0, _count);
    public static int Dropped { get; private set; }
    public static bool Triangles;       // of the draws from here on

    public static int Id
    {
        get => _id;
        set
        {
            if (!Recording || value == _id) return;
            Shapes3D.Flush();           // the shapes before it aren't its
            _id = value;
        }
    }

    // After the graphics driver is up: the loaded shaders (not owned).
    public static void Init(Shader shader, Shader skinnedShader)
    {
        _paletteSlot = Shapes3D.FindTextureSlot(skinnedShader, "joint_palette");
        if (_paletteSlot < 0)
        {
            Log.Error("Ids3D: the shader lacks its texture (import again); no ids.");
            return;
        }
        (_shader, _skinnedShader) = (shader, skinnedShader);
        var target = PipelineTarget.Of(TextureFormat.R32UInt, depth: true);
        Graphics.PreparePipeline<MeshVertex3D>(shader, BlendMode.None, target);
        Graphics.PreparePipeline<SkinnedVertex3D>(skinnedShader, BlendMode.None, target);
    }

    public static void Arm(Vector2Int size)
    {
        if (_shader == null || size.X < 1 || size.Y < 1) return;
        for (var i = 0; i < _targets.Length; i++)
        {
            if (_targets[i] is { } t && t.Width == size.X && t.Height == size.Y) continue;
            _targets[i]?.Dispose();
            _targets[i] = RenderTexture.Create(size.X, size.Y, 1, TextureFormat.R32UInt, "Ids3D", depth: true);
        }
        _count = _id = Dropped = 0;
        Triangles = false;
        Recording = true;
    }

    // The targets, once nothing is to be read any more.
    public static void Release()
    {
        Recording = false;
        for (var i = 0; i < _targets.Length; i++)
        {
            _targets[i]?.Dispose();
            _targets[i] = null;
        }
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
        _items[_count++] = new Item { Mesh = mesh, FirstIndex = firstIndex, IndexCount = indexCount, PaletteRow = paletteRow, Id = _id, Triangles = Triangles, Model = model };
    }

    // The draws recorded whose id is from or more, into target which (0, 1).
    public static void Render(int which, in Matrix4x4 viewProjection, int from)
    {
        if (_shader == null || _targets[which] is not { } target) return;
        Recording = false;
        Graphics.BeginPass(target, Color.Transparent);
        Graphics.SetSortGroup(0);
        Graphics.SetBlendMode(BlendMode.None);
        for (var i = 0; i < _count; i++)
        {
            ref readonly var item = ref _items[i];
            if (item.Id < from) continue;
            var skinned = item.PaletteRow >= 0;
            Graphics.SetShader(skinned ? _skinnedShader! : _shader);
            if (skinned)
            {
                Graphics.SetTexture(Shapes3D.PaletteTexture, _paletteSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _paletteSlot);
            }
            Graphics.SetDrawParameters(new IdParams { Thing = new Vector4(item.Id, item.PaletteRow, i, item.Triangles ? 1f : 0f) });
            Graphics.SetViewProjection(item.Model * viewProjection);
            Graphics.SetMesh(item.Mesh);
            Graphics.DrawElements(item.IndexCount, item.FirstIndex);
        }
        Graphics.EndPass();
    }

    // The pixels of target which as this frame leaves them, top row first, four bytes each.
    public static Task<byte[]> Read(int which) => Graphics.ReadRenderTextureAsync(_targets[which] ?? throw new InvalidOperationException("Ids3D: not armed"));
#else
    internal static bool Recording => false;
    internal static void Add(in RenderMesh mesh, int firstIndex, int indexCount, in Matrix4x4 model, int paletteRow) { }
#endif
}
