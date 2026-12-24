//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mown field: one flat surface inside a convex ring of walls, with wide bands and painted lines, and real
//  blades of grass on it near the eye (the grass3d shader in assets/graphics3d/shader, which describes
//  the drawing). Drawn only: nothing collides with it.
//
//      Grass3D.Init(shader);                       // once: the blades' patches (allocates)
//      Grass3D.SetField(corners, field);           // at a level's load (allocates)
//      Grass3D.Clear() ... Grass3D.Press(...)      // in a frame: what stands on it, at most MaxPressed
//      Grass3D.Draw(viewProjection, eye, pixel);   // with the level's opaque draws; nothing allocates
//
//  The blades are three static patches, one in another: small and dense, larger and thinner, larger still.
//  A patch is cut into cells and each cell is drawn where it repeats nearest to the eye, if that is in view:
//  so the blades stand still while the eye moves, and no buffer is written. A blade gets small toward the
//  end of its patch, and its colour goes over into the ground's, so no edge shows. In each cell the blades lie
//  in no order: Amount draws the first part of them.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[InlineArray(Grass3D.MaxWalls)]
public struct GrassWalls
{
    private Vector4 _wall;
}

[InlineArray(Grass3D.MaxPressed)]
public struct GrassPressed
{
    private Vector4 _place;
}

// Mirrored by grass3d.hlsl / .metal after their 80-byte header.
[StructLayout(LayoutKind.Sequential)]
public struct GrassParams3D
{
    public Vector4 Eye;         // xyz; w: metres a pixel covers one metre away
    public Vector4 Dark;        // rgb of one band; w: a band's width
    public Vector4 Light;       // rgb of the next; w: how much paler the middle of the field is than its edge
    public Vector4 Paint;       // rgb of the lines; w: a line's width
    public Vector4 Blade;       // x: height, y: width, z: how far the wind moves a tip (share of the height), w: the ground's height
    public Vector4 Patch;       // x: size, y: a cell's, z: how far its blades reach, w: 1 = blades stand near the eye at all
    public Vector4 Tone;        // x: a root's, y: a tip's (of the ground's colour), z: how much blades differ, w: how far any blades reach
    public Vector4 Circle;      // xy: the field's middle, z: the circle's radius, w: the spot's
    public Vector4 BoxA;        // xy: least x and z, zw: most
    public Vector4 BoxB;
    public Vector4 Border;      // x: the line round the field, metres from the walls (0: none), y: walls, z: pressed, w: how far from a wall the ground is in its soft shadow (m, 0: none)
    public Vector4 Mown;        // x: how far a band leans back to the sides of the middle line (m a metre): an arrow to each end; how much darker, 0..1, y: the boxes are, z: the circle; w: how much plainer the bands are near the eye (0: not)
    public GrassWalls Walls;    // xy: inward, z: distance
    public GrassPressed Pressed;    // xy: the place, z: radius, w: how far down 0..1
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct GrassVertex3D(float x, float z, float kind, float seed) : IVertex
{
    public readonly Vector4 Place = new(x, z, kind, seed);

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<GrassVertex3D>(),
        Attributes = [new VertexAttribute(0, 4, VertexAttribType.Float, 0)],
    };
}

public static unsafe class Grass3D
{
    public const string ShaderName = "grass3d";
    public const int MaxWalls = 12;
    public const int MaxPressed = 8;

    private const float LeftFoot = 0f, RightFoot = 1f, Tip = 2f, Ground = 3f;
    private const int Cells = 8;                // a patch's, to each side

    // Metres to a side, and blades a square metre; Wide: how much wider they are than the nearest ones.
    private readonly record struct Patch(float Size, int Density, float Wide);

    private static readonly Patch[] Patches = [new(9f, 3200, 1f), new(20f, 900, 1.4f), new(44f, 170, 2.4f)];
    private static readonly RenderMesh[] _patches = new RenderMesh[Patches.Length];
    private static readonly int[] _perCell = new int[Patches.Length];

    private static Shader? _shader;
    private static RenderMesh _ground;
    private static int _groundIndices;
    private static GrassParams3D _field;
    private static int _pressed;
    private static int _lightSlot, _shadowSlot, _baseShadowSlot, _shaftsSlot, _ssaoSlot;

    public static bool HasField => _groundIndices > 0;

    // The share of the blades that is drawn, 0 (the surface alone) to 1.
    public static float Amount { get; set; } = 1f;

    public static int LastBlades { get; private set; }

    public static void Init(Shader shader)
    {
        Shutdown();
        if (sizeof(GrassParams3D) > Graphics.MaxDrawParameterBytes || (sizeof(GrassParams3D) & 15) != 0)
            throw new InvalidOperationException($"Grass3D: GrassParams3D is {sizeof(GrassParams3D)} bytes.");
        _shader = shader;
        _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
        _shadowSlot = Shapes3D.FindTextureSlot(shader, "shadow_map");
        _baseShadowSlot = Shapes3D.FindTextureSlot(shader, "shadow_base");
        _shaftsSlot = Shapes3D.FindTextureSlot(shader, "sun_shafts");
        _ssaoSlot = Shapes3D.FindTextureSlot(shader, "ssao_texture");
        Graphics.PreparePipeline<GrassVertex3D>(shader, BlendMode.None, PipelineTarget.Scene);
        for (var i = 0; i < Patches.Length; i++)
            BuildPatch(i);
    }

    public static void Shutdown()
    {
        for (var i = 0; i < _patches.Length; i++)
        {
            if (_patches[i].Handle != nuint.Zero)
                Graphics.DestroyMesh(_patches[i]);
            _patches[i] = default;
        }
        ClearField();
        _shader = null;
    }

    // Each cell's blades spread evenly over it (the R2 sequence, a little off its places), in no order across it.
    private static void BuildPatch(int index)
    {
        var patch = Patches[index];
        var cell = patch.Size / Cells;
        var blades = (int)(cell * cell * patch.Density);
        _perCell[index] = blades;
        var vertices = new GrassVertex3D[Cells * Cells * blades * 3];
        var indices = new uint[vertices.Length];
        var random = new Random(1234 + index);
        for (var c = 0; c < Cells * Cells; c++)
        {
            var (cx, cz) = ((c % Cells) * cell, c / Cells * cell);
            double u = random.NextDouble(), v = random.NextDouble();
            for (var b = 0; b < blades; b++)
            {
                u = (u + 0.7548776662466927) % 1.0;
                v = (v + 0.5698402909980532) % 1.0;
                var jitter = 0.6f / MathF.Sqrt(patch.Density);
                var x = cx + Math.Clamp((float)u * cell + (random.NextSingle() - 0.5f) * jitter, 0.0001f, cell - 0.0001f);
                var z = cz + Math.Clamp((float)v * cell + (random.NextSingle() - 0.5f) * jitter, 0.0001f, cell - 0.0001f);
                var seed = random.NextSingle();
                var at = (c * blades + b) * 3;
                vertices[at] = new GrassVertex3D(x, z, LeftFoot, seed);
                vertices[at + 1] = new GrassVertex3D(x, z, RightFoot, seed);
                vertices[at + 2] = new GrassVertex3D(x, z, Tip, seed);
            }
        }
        for (var i = 0; i < indices.Length; i++)
            indices[i] = (uint)i;
        _patches[index] = Graphics.CreateMesh<GrassVertex3D>(vertices.Length, indices.Length, BufferUsage.Static, $"Grass {index}", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh<GrassVertex3D>(_patches[index], vertices, indices);
    }

    public static void ClearField()
    {
        if (_ground.Handle != nuint.Zero)
            Graphics.DestroyMesh(_ground);
        _ground = default;
        _groundIndices = 0;
    }

    // corners: the walls' inner line on the floor (x, z), in order round it and convex. field: everything but Eye,
    // Patch, Walls and Pressed, which are worked out here. False: no field (too many walls, or not convex).
    public static bool SetField(ReadOnlySpan<Vector2> corners, in GrassParams3D field)
    {
        ClearField();
        if (_shader == null || corners.Length is < 3 or > MaxWalls)
            return false;
        _field = field;
        var middle = Vector2.Zero;
        foreach (var c in corners)
            middle += c / corners.Length;
        for (var i = 0; i < corners.Length; i++)
        {
            var a = corners[i];
            var way = Vector2.Normalize(corners[(i + 1) % corners.Length] - a);
            var inward = new Vector2(-way.Y, way.X);
            if (Vector2.Dot(middle - a, inward) < 0f) inward = -inward;
            foreach (var c in corners)
                if (Vector2.Dot(c - a, inward) < -0.01f)
                    return false;
            _field.Walls[i] = new Vector4(inward, Vector2.Dot(a, inward), 0f);
        }
        _field.Border.Y = corners.Length;
        _field.Border.Z = 0f;

        var vertices = new GrassVertex3D[corners.Length + 1];
        var indices = new uint[corners.Length * 3];
        vertices[corners.Length] = new GrassVertex3D(middle.X, middle.Y, Ground, 0f);
        for (var i = 0; i < corners.Length; i++)
        {
            vertices[i] = new GrassVertex3D(corners[i].X, corners[i].Y, Ground, 0f);
            indices[i * 3] = (uint)corners.Length;
            indices[i * 3 + 1] = (uint)i;
            indices[i * 3 + 2] = (uint)((i + 1) % corners.Length);
        }
        _ground = Graphics.CreateMesh<GrassVertex3D>(vertices.Length, indices.Length, BufferUsage.Static, "Grass ground", MeshIndexFormat.UInt32);
        Graphics.UpdateMesh<GrassVertex3D>(_ground, vertices, indices);
        _groundIndices = indices.Length;
        return true;
    }

    public static void ClearPressed() => _pressed = 0;

    // Something stands there: the blades under it lie down, away from its middle. Beyond MaxPressed the first stay.
    public static void Press(in Vector3 at, float radius, float down)
    {
        if (_pressed < MaxPressed)
            _field.Pressed[_pressed++] = new Vector4(at.X, at.Z, radius, down);
    }

    // pixel: metres a pixel covers one metre away.
    public static void Draw(in Matrix4x4 viewProjection, in Vector3 eye, float pixel)
    {
        LastBlades = 0;
        if (_shader == null || _groundIndices == 0)
            return;
        var blades = Math.Clamp(Amount, 0f, 1f);
        _field.Eye = new Vector4(eye, pixel);
        _field.Border.Z = _pressed;
        _field.Tone.W = Patches[^1].Size * 0.5f;
        _field.Patch = new Vector4(1f, 1f, 1f, blades > 0f ? 1f : 0f);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader);
            Graphics.SetBlendMode(BlendMode.None);
            Shapes3D.BindLights(_lightSlot);
            Shapes3D.BindShadows(_shadowSlot, _baseShadowSlot);
            Shapes3D.BindShafts(_shaftsSlot);
            Shapes3D.BindSsao(_ssaoSlot);
            Graphics.SetViewProjection(viewProjection);
            Graphics.SetDrawParameters(_field);
            Graphics.SetMesh(_ground);
            Graphics.DrawElements(_groundIndices);
            if (blades > 0f)
                for (var i = 0; i < Patches.Length; i++)
                    DrawPatch(i, viewProjection, eye, blades);
            Graphics.ClearDrawParameters();
        }
    }

    private static void DrawPatch(int index, in Matrix4x4 viewProjection, in Vector3 eye, float amount)
    {
        var patch = Patches[index];
        var cell = patch.Size / Cells;
        var reach = patch.Size * 0.5f - cell * 0.5f;        // a cell may stand half a cell nearer than its patch reaches
        if (MathF.Abs(eye.Y - _field.Blade.W) > reach)
            return;
        var p = _field;
        p.Patch = new Vector4(patch.Size, cell, reach, 1f);
        p.Blade.Y *= patch.Wide;
        Graphics.SetDrawParameters(p);
        Graphics.SetMesh(_patches[index]);
        var perCell = _perCell[index];
        var drawn = Math.Max(1, (int)(perCell * amount));
        for (var c = 0; c < Cells * Cells; c++)
        {
            // As the shader places it.
            var x = (c % Cells + 0.5f) * cell;
            var z = (c / Cells + 0.5f) * cell;
            x += patch.Size * MathF.Round((eye.X - x) / patch.Size);
            z += patch.Size * MathF.Round((eye.Z - z) / patch.Size);
            if (!InView(new Vector3(x, _field.Blade.W, z), cell * 0.75f, viewProjection) || !InField(x, z, cell * 0.75f))
                continue;
            Graphics.DrawElements(drawn * 3, c * perCell * 3);
            LastBlades += drawn;
        }
    }

    private static bool InField(float x, float z, float radius)
    {
        for (var i = 0; i < (int)_field.Border.Y; i++)
            if (x * _field.Walls[i].X + z * _field.Walls[i].Y - _field.Walls[i].Z < -radius)
                return false;
        return true;
    }

    // A sphere against the view's sides (row vectors: a clip coordinate is the point against a column).
    private static bool InView(in Vector3 at, float radius, in Matrix4x4 m)
    {
        var w = new Vector4(m.M14, m.M24, m.M34, m.M44);
        return In(w + new Vector4(m.M11, m.M21, m.M31, m.M41), at, radius) && In(w - new Vector4(m.M11, m.M21, m.M31, m.M41), at, radius)
            && In(w + new Vector4(m.M12, m.M22, m.M32, m.M42), at, radius) && In(w - new Vector4(m.M12, m.M22, m.M32, m.M42), at, radius);

        static bool In(in Vector4 plane, in Vector3 at, float radius)
        {
            var n = new Vector3(plane.X, plane.Y, plane.Z);
            return Vector3.Dot(n, at) + plane.W > -radius * n.Length();
        }
    }
}
