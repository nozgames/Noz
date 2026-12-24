//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Energy shells: a translucent second skin hugging a posed skinned mesh (a shield, a ward, a
//  buff on a character), drawn with the "shell3d" shader (assets/shader/shell3d.hlsl, which
//  describes the look). The shell follows every bone of the body, because it is the body's own
//  surface pushed out: any SkinnedMesh can wear one, sized by its own shape, and so can a static
//  Mesh (the shield in its hand).
//
//  Two parts:
//
//    Prepare(mesh)   at load, for every mesh that may wear one: builds the shell's surface (the
//                    mesh welded by position with smooth normals, so it has no cracks where the
//                    body has hard edges, and cut into shards for Shatter) and its static
//                    buffers. Not in a frame: it allocates. A mesh loaded again is built again
//                    by the next Prepare.
//
//    in a frame:
//        Shapes3D.SkinnedMesh(body, ...);                    // poses and draws the body
//        Shells3D.Add(body, Shapes3D.LastPaletteRow, model, look);   // queued, at most MaxShells
//        ...
//        Shells3D.Draw(viewProjection, cameraPosition);      // after everything opaque
//
//  (a static mesh: Shells3D.Add(mesh, model, look), no row.)
//  The shell reads the body's own joint palette row, so it costs no second upload; a body that
//  was not drawn (LastPaletteRow -1: the frame's rows were used up) wears none. Nothing allocates.
//
//  Shell3DLook is everything a shell shows this frame: colours, distance off the skin, growth
//  over the body, up to MaxHits hit rings, flash and shatter. Points in it are in the body's
//  model space as posed (a world point through the inverse of the model matrix).
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[InlineArray(Shells3D.MaxHits)]
public struct ShellHits
{
    private Vector4 _hit;       // xyz: the point, w: age 0..1 (from 1 on: over)
}

// What one shell looks like this frame. Default is the plain standing shell once the colours and
// distances are set (Grow 1).
public struct Shell3DLook
{
    public Vector3 Color;           // the skin of the shell
    public float Fill;              // 0..1, how much of the body it covers where it faces the eye
    public Vector3 RimColor;        // its edge
    public Vector3 HotColor;        // hits, the growing front, the shards' first moment
    public float Rim;               // 0..1: how far in from the silhouette the edge reaches
    public float Offset;            // metres off the surface
    public float OffsetPerMetre;    // ... at least this much per metre from the eye (it never thins away at range)
    public float Grow;              // 0 nothing .. 1 all over the body, spreading from GrowFrom
    public Vector3 GrowFrom;
    public float GrowReach;         // metres from GrowFrom to the body's far end
    public float Shatter;           // 0 whole .. 1 the shards are gone
    public Vector3 ShatterFrom;     // the shards fly from here
    public float ShatterReach;      // ... about this far, metres
    public float Flash;             // above 0.5: all of it in HotColor
    public float Opacity;           // the whole of it
    public float HitReach;          // how far a hit's ring runs, metres
    public int HitCount;
    public ShellHits Hits;
}

// Mirrored by shell3d.hlsl / .metal after their 80-byte header.
[StructLayout(LayoutKind.Sequential)]
public struct Shell3DParams
{
    public Matrix4x4 Model;
    public Vector4 Color;
    public Vector4 Rim;
    public Vector4 Shape;
    public Vector4 Grow;
    public Vector4 Hot;
    public Vector4 State;
    public Vector4 Camera;
    public Vector4 Burst;
    public ShellHits Hits;
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct ShellVertex3D(Vector3 position, Vector3 normal, Vector4 shard, int joint0, int joint1, int joint2, int joint3, Vector4 weights) : IVertex
{
    public readonly Vector3 Position = position;
    public readonly Vector3 Normal = normal;
    public readonly Vector4 Shard = shard;      // xyz: the middle of the vertex's shard (bind pose), w: its random number 0..1
    public readonly int Joint0 = joint0;
    public readonly int Joint1 = joint1;
    public readonly int Joint2 = joint2;
    public readonly int Joint3 = joint3;
    public readonly Vector4 Weights = weights;

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<ShellVertex3D>(),
        Attributes =
        [
            new VertexAttribute(0, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<ShellVertex3D>(nameof(Position))),
            new VertexAttribute(1, 3, VertexAttribType.Float, (int)Marshal.OffsetOf<ShellVertex3D>(nameof(Normal))),
            new VertexAttribute(4, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<ShellVertex3D>(nameof(Shard))),
            new VertexAttribute(5, 4, VertexAttribType.Int, (int)Marshal.OffsetOf<ShellVertex3D>(nameof(Joint0))),
            new VertexAttribute(6, 4, VertexAttribType.Float, (int)Marshal.OffsetOf<ShellVertex3D>(nameof(Weights))),
        ]
    };
}

public static unsafe class Shells3D
{
    public const string ShaderName = "shell3d";
    public const int MaxShells = 24;            // drawn in a frame
    public const int MaxHits = 4;
    public const int MaxMeshes = 64;            // bodies prepared
    public const int ShardsPerMesh = 72;

    private struct ShellMesh
    {
        public object Source;                   // the SkinnedMesh or Mesh
        public Array Vertices;                  // the source's when it was built (a reload has another)
        public RenderMesh Mesh;
        public int IndexCount;
    }

    private struct Queued
    {
        public Shell3DParams Params;
        public int Mesh;
    }

    private static readonly ShellMesh[] _meshes = new ShellMesh[MaxMeshes];
    private static int _meshCount;
    private static readonly Queued[] _queue = new Queued[MaxShells];
    private static int _count;
    private static Shader? _shader;
    private static int _paletteSlot = -1;
    private static int _lightSlot = -1;

    // Shells drawn by the last Draw, and how many Add refused (the frame's pool was full).
    public static int LastDrawn;
    public static int Dropped;

    public static bool IsAvailable => _shader != null;
    public static int Prepared => _meshCount;

    // After the graphics driver is up: the loaded shell3d shader (not owned).
    public static void Init(Shader shader)
    {
        Shutdown();
        if (sizeof(Shell3DParams) > Graphics.MaxDrawParameterBytes || (sizeof(Shell3DParams) & 15) != 0)
            throw new InvalidOperationException($"Shells3D: Shell3DParams is {sizeof(Shell3DParams)} bytes.");
        _shader = shader;
        Graphics.PreparePipeline<ShellVertex3D>(shader, BlendMode.Premultiplied, PipelineTarget.Scene);
        _paletteSlot = Shapes3D.FindTextureSlot(shader, "joint_palette");
        _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
    }

    public static void Shutdown()
    {
        for (var i = 0; i < _meshCount; i++)
        {
            if (_meshes[i].Mesh.Handle != nuint.Zero)
                Graphics.DestroyMesh(_meshes[i].Mesh);
            _meshes[i] = default;
        }
        _meshCount = 0;
        _count = 0;
        _shader = null;
    }

    private static int Find(object mesh)
    {
        for (var i = 0; i < _meshCount; i++)
            if (ReferenceEquals(_meshes[i].Source, mesh))
                return i;
        return -1;
    }

    public static bool IsPrepared(object mesh) => Find(mesh) >= 0;

    // Builds mesh's shell (at load, not in a frame). False when it has no surface or the table is full.
    public static bool Prepare(SkinnedMesh mesh) => Prepare(mesh, mesh.Vertices, mesh.Vertices, mesh.Indices, mesh.Name, ShardsPerMesh);

    public static bool Prepare(Mesh mesh)
    {
        if (Find(mesh) is >= 0 and var at && ReferenceEquals(_meshes[at].Vertices, mesh.Vertices))
            return true;
        var vertices = new SkinnedVertex3D[mesh.Vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
            vertices[i] = new SkinnedVertex3D(mesh.Vertices[i].Position, mesh.Vertices[i].Normal, default, Vector4.One, 0, 0, 0, 0, Vector4.UnitX);
        return Prepare(mesh, mesh.Vertices, vertices, mesh.Indices, mesh.Name, ShardsPerMesh / 3);
    }

    private static bool Prepare(object source, Array key, SkinnedVertex3D[] surface, uint[] triangles, string name, int shards)
    {
        if (surface.Length == 0 || triangles.Length == 0)
            return false;
        var at = Find(source);
        if (at >= 0 && ReferenceEquals(_meshes[at].Vertices, key))
            return true;
        if (at < 0)
        {
            if (_meshCount >= MaxMeshes)
            {
                Log.Warning($"Shells3D: more than {MaxMeshes} meshes prepared; {name} wears no shell.");
                return false;
            }
            at = _meshCount++;
        }
        else
            Graphics.DestroyMesh(_meshes[at].Mesh);

        Build(surface, triangles, shards, out var vertices, out var indices);
        ref var m = ref _meshes[at];
        m.Source = source;
        m.Vertices = key;
        m.IndexCount = indices.Length;
        m.Mesh = Graphics.CreateMesh<ShellVertex3D>(vertices.Length, indices.Length, Platform.BufferUsage.Static, "Shell " + name, Platform.MeshIndexFormat.UInt32);
        Graphics.UpdateMesh<ShellVertex3D>(m.Mesh, vertices, indices);
        return true;
    }

    // The shell's surface: the mesh's triangles on vertices welded by position (smooth normals,
    // weighted by the triangles' areas) and split again along the borders of the shards, groups
    // of neighbouring triangles round evenly spread middles. The same mesh always gives the same
    // shell.
    public static void Build(ReadOnlySpan<SkinnedVertex3D> source, ReadOnlySpan<uint> sourceIndices, int shards, out ShellVertex3D[] vertices, out uint[] indices)
    {
        var triangles = sourceIndices.Length / 3;
        var weld = new Dictionary<(int, int, int), int>(source.Length);
        var welded = new int[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            var p = source[i].Position;
            var key = ((int)MathF.Round(p.X * 10000f), (int)MathF.Round(p.Y * 10000f), (int)MathF.Round(p.Z * 10000f));
            if (!weld.TryGetValue(key, out welded[i]))
                weld[key] = welded[i] = weld.Count;
        }

        var normals = new Vector3[weld.Count];
        var middles = new Vector3[triangles];
        for (var t = 0; t < triangles; t++)
        {
            int a = (int)sourceIndices[t * 3], b = (int)sourceIndices[t * 3 + 1], c = (int)sourceIndices[t * 3 + 2];
            Vector3 pa = source[a].Position, pb = source[b].Position, pc = source[c].Position;
            middles[t] = (pa + pb + pc) / 3f;
            var n = Vector3.Cross(pb - pa, pc - pa);
            // On the side the mesh's own normals say (whichever way its triangles wind).
            if (Vector3.Dot(n, source[a].Normal + source[b].Normal + source[c].Normal) < 0f)
                n = -n;
            normals[welded[a]] += n;
            normals[welded[b]] += n;
            normals[welded[c]] += n;
        }

        // The shards' middles: each the triangle farthest from those before it.
        shards = Math.Clamp(shards, 1, Math.Max(triangles, 1));
        var shardOf = new int[triangles];
        var nearest = new float[triangles];
        Array.Fill(nearest, float.MaxValue);
        var pick = 0;
        for (var s = 0; s < shards; s++)
        {
            var middle = middles[pick];
            var far = -1f;
            for (var t = 0; t < triangles; t++)
            {
                var d = Vector3.DistanceSquared(middles[t], middle);
                if (d < nearest[t])
                {
                    nearest[t] = d;
                    shardOf[t] = s;
                }
                if (nearest[t] > far)
                {
                    far = nearest[t];
                    pick = t;
                }
            }
        }
        var centers = new Vector3[shards];
        var counts = new int[shards];
        for (var t = 0; t < triangles; t++)
        {
            centers[shardOf[t]] += middles[t];
            counts[shardOf[t]]++;
        }
        for (var s = 0; s < shards; s++)
            centers[s] /= Math.Max(counts[s], 1);

        var made = new Dictionary<(int, int), int>(weld.Count * 2);
        var outVertices = new List<ShellVertex3D>(weld.Count * 2);
        indices = new uint[triangles * 3];
        for (var i = 0; i < triangles * 3; i++)
        {
            var v = (int)sourceIndices[i];
            var shard = shardOf[i / 3];
            if (!made.TryGetValue((welded[v], shard), out var index))
            {
                var n = normals[welded[v]];
                n = n.LengthSquared() > 1e-16f ? Vector3.Normalize(n) : source[v].Normal;
                var seed = (float)((shard * 0.61803398875) % 1.0);
                ref readonly var o = ref source[v];
                index = outVertices.Count;
                outVertices.Add(new ShellVertex3D(o.Position, n, new Vector4(centers[shard], seed), o.Joint0, o.Joint1, o.Joint2, o.Joint3, o.Weights));
                made[(welded[v], shard)] = index;
            }
            indices[i] = (uint)index;
        }
        vertices = [.. outVertices];
    }

    // Queues body's shell for this frame's Draw: row is the palette row it was drawn with
    // (Shapes3D.LastPaletteRow right after its SkinnedMesh call), model the matrix it was drawn
    // at. False (and nothing drawn) when the mesh was never prepared, was not drawn, or the
    // frame's pool is full.
    public static bool Add(SkinnedMesh body, int row, in Matrix4x4 model, in Shell3DLook look) => Queue(body, row, model, look);

    // A static mesh's, drawn at model this frame.
    public static bool Add(Mesh mesh, in Matrix4x4 model, in Shell3DLook look) =>
        _shader != null && Queue(mesh, Shapes3D.RigidPaletteRow(), model, look);

    private static bool Queue(object source, int row, in Matrix4x4 model, in Shell3DLook look)
    {
        if (_shader == null || row < 0 || look.Opacity <= 0f || look.Grow <= 0f || look.Shatter >= 1f)
            return false;
        var mesh = Find(source);
        if (mesh < 0)
            return false;
        if (_count >= MaxShells)
        {
            Dropped++;
            return false;
        }
        ref var q = ref _queue[_count++];
        q.Mesh = mesh;
        ref var p = ref q.Params;
        p.Model = model;
        p.Color = new Vector4(look.Color, look.Fill);
        p.Rim = new Vector4(look.RimColor, look.Rim);
        p.Shape = new Vector4(look.Offset, look.OffsetPerMetre, MathF.Min(look.Grow, 1f), MathF.Max(look.Shatter, 0f));
        p.Grow = new Vector4(look.GrowFrom, look.GrowReach);
        p.Hot = new Vector4(look.HotColor, 1f);
        p.State = new Vector4(look.Flash, look.HitReach, Math.Clamp(look.HitCount, 0, MaxHits), row);
        p.Camera = new Vector4(0f, 0f, 0f, MathF.Min(look.Opacity, 1f));
        p.Burst = new Vector4(look.ShatterFrom, look.ShatterReach);
        p.Hits = look.Hits;
        return true;
    }

    // Draws the shells added since the last Draw and empties the pool. After everything opaque
    // (they blend over it and write no depth) and before what shines in front of them.
    public static void Draw(in Matrix4x4 viewProjection, in Vector3 cameraPosition)
    {
        var count = _count;
        _count = 0;
        LastDrawn = 0;
        if (count == 0 || _shader == null)
            return;
        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader);
            Graphics.SetBlendMode(BlendMode.Premultiplied);
            if (_paletteSlot >= 0)
            {
                Graphics.SetTexture(Shapes3D.PaletteTexture, _paletteSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _paletteSlot);
            }
            if (_lightSlot >= 0)
            {
                var lights = Lights3D.Texture;
                Graphics.SetTexture(lights != nuint.Zero ? lights : ((ITexture)Graphics.WhiteTexture).Handle, _lightSlot);
                Graphics.SetTextureFilter(TextureFilter.Point, _lightSlot);
            }
            for (var i = 0; i < count; i++)
            {
                ref var q = ref _queue[i];
                ref readonly var mesh = ref _meshes[q.Mesh];
                q.Params.Camera = new Vector4(cameraPosition, q.Params.Camera.W);
                Graphics.SetDrawParameters(q.Params);
                Graphics.SetViewProjection(q.Params.Model * viewProjection);
                Graphics.SetMesh(mesh.Mesh);
                Graphics.DrawElements(mesh.IndexCount);
                LastDrawn++;
            }
            Graphics.ClearDrawParameters();
        }
    }

    // Drops what was added without drawing it.
    public static void Clear() => _count = 0;
}
