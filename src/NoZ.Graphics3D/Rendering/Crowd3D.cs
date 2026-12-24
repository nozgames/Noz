//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A crowd in its seats: thousands of simple figures (the crowd3d shader in assets/graphics3d/shader), one
//  small mesh drawn once a seat from a resident buffer. Drawn only: nobody collides with it.
//
//      Crowd3D.Init(shader);                       // once: the figure (allocates)
//      Crowd3D.SetSeats(seats, blocks);            // at a level's load (allocates)
//      Crowd3D.Look = look; ... Crowd3D.Draw(viewProjection, eye, pixel);   // in a frame, with the opaque draws
//
//  A seat is a place, the way it faces, how much light falls on it and a number of its own; everything that makes one
//  figure unlike the next (clothes, size, whether it stands or holds its arms up, when it jumps) is worked out from
//  that number in the vertex stage, so a frame sends only the crowd's mood. Blocks of seats out of view are left out. In a block
//  the seats come in no order: Amount draws the first part of them.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NoZ.Platform;

namespace NoZ;

[StructLayout(LayoutKind.Sequential)]
public struct CrowdSeat3D(Vector3 place, Vector2 facing, float light, float seed) : IVertex
{
    public Vector4 Place = new(place, seed);                    // where the feet are; w: the seat's own number 0..1
    public Vector4 Facing = new(facing, light, 0f);             // xy: the way it looks (x and z, one long), z: the light on it

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<CrowdSeat3D>(),
        Attributes = [new VertexAttribute(5, 4, VertexAttribType.Float, 0), new VertexAttribute(6, 4, VertexAttribType.Float, 16)],
    };
}

public readonly record struct CrowdBlock3D(int First, int Count, Vector3 Center, float Radius);

[InlineArray(Crowd3D.Clothes)]
public struct CrowdClothes
{
    private Vector4 _color;
}

[InlineArray(Crowd3D.Skins)]
public struct CrowdSkins
{
    private Vector4 _color;
}

// Mirrored by crowd3d.hlsl / .metal after their 80-byte header.
[StructLayout(LayoutKind.Sequential)]
public struct CrowdParams3D
{
    public Vector4 Eye;         // xyz; w: metres a pixel covers one metre away
    public Vector4 Light;       // rgb: the light of the bright field on them; w: their clock (s)
    public Vector4 Dark;        // rgb: what is left where it doesn't reach; w: how dark a figure gets below and behind (its share of the light on it)
    public Vector4 MoodA;       // of those at -x: x: the share with their arms up, y: how high they jump (m), z: how far they lean in (0..1), w: the share with a phone's light
    public Vector4 MoodB;       // of those at +x
    public Vector4 Side;        // x: how far from the middle all are of one side (m), y: how much their clothes differ (0: all in the first one's and the fifth's middle), z: that far away; w: where a wave of raised arms is on its way round the crowd, 0..1 and out, 0: none; 2 and 4 more: both ways from the end at -x, at +x
    public Vector4 Phone;       // rgb of a phone's light; w: its size (m)
    public Vector4 FansA;       // rgb: what some at -x wear; w: how many of them right at that end (none in the middle)
    public Vector4 FansB;       // of those at +x
    public CrowdClothes Clothes;
    public CrowdSkins Skins;    // rgb; w: the hair that goes with it, 0 dark .. 1 light
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct CrowdVertex3D(Vector3 at, float part, float shade, float ringX, float ringZ) : IVertex
{
    public readonly Vector4 At = new(at, part);         // metres from the feet, x to its left; an arm's: side, share along it, 0
    public readonly Vector4 More = new(shade, ringX, ringZ, 0f);

    public static VertexFormatDescriptor GetFormatDescriptor() => new()
    {
        Stride = Marshal.SizeOf<CrowdVertex3D>(),
        Attributes = [new VertexAttribute(0, 4, VertexAttribType.Float, 0), new VertexAttribute(1, 4, VertexAttribType.Float, 16)],
    };
}

public static unsafe class Crowd3D
{
    public const string ShaderName = "crowd3d";
    public const int Clothes = 8;
    public const int Skins = 4;

    private const float Cloth = 0f, Skin = 1f, Hair = 2f, Arm = 3f, Phone = 4f, Scarf = 5f;

    private static Shader? _shader;
    private static RenderMesh _figure;
    private static int _bodyIndices, _figureIndices;
    private static PersistentInstanceBuffer<CrowdSeat3D>? _seats;
    private static CrowdBlock3D[] _blocks = [];
    private static int _lightSlot;

    public static bool HasCrowd => _seats != null;
    public static int Seats => _seats?.Capacity ?? 0;

    // The share of the seats that is taken, 0 to 1.
    public static float Amount { get; set; } = 1f;
    // Without arms, phones and scarves: half the triangles.
    public static bool Simple { get; set; }
    public static CrowdParams3D Look;

    public static int LastDrawn { get; private set; }

    public static void Init(Shader shader)
    {
        Shutdown();
        if (sizeof(CrowdParams3D) > Graphics.MaxDrawParameterBytes || (sizeof(CrowdParams3D) & 15) != 0)
            throw new InvalidOperationException($"Crowd3D: CrowdParams3D is {sizeof(CrowdParams3D)} bytes.");
        _shader = shader;
        _lightSlot = Shapes3D.FindTextureSlot(shader, "light_data");
        Graphics.PreparePipeline<CrowdVertex3D, CrowdSeat3D>(shader, BlendMode.None, PipelineTarget.Scene);
        BuildFigure();
    }

    public static void Shutdown()
    {
        ClearSeats();
        if (_figure.Handle != nuint.Zero)
            Graphics.DestroyMesh(_figure);
        _figure = default;
        _shader = null;
    }

    public static void ClearSeats()
    {
        _seats?.Dispose();
        _seats = null;
        _blocks = [];
    }

    public static void SetSeats(ReadOnlySpan<CrowdSeat3D> seats, ReadOnlySpan<CrowdBlock3D> blocks)
    {
        ClearSeats();
        if (_shader == null || seats.Length == 0)
            return;
        _seats = new PersistentInstanceBuffer<CrowdSeat3D>(seats.Length, "Crowd");
        _seats.Update(0, seats);
        _blocks = blocks.ToArray();
    }

    // The body and the head, then what Simple leaves out: the arms, a phone and a scarf. Its front is +z.
    private static void BuildFigure()
    {
        var v = new List<CrowdVertex3D>();
        var n = new List<ushort>();

        // A ring of four corners; front and back differ in tone, so one figure has a form.
        int Ring(float y, float width, float depth, float z, float part, float front, float back)
        {
            var first = v.Count;
            v.Add(new CrowdVertex3D(new Vector3(-width, y, z + depth), part, front, 0f, 0f));
            v.Add(new CrowdVertex3D(new Vector3(width, y, z + depth), part, front, 0f, 0f));
            v.Add(new CrowdVertex3D(new Vector3(width, y, z - depth), part, back, 0f, 0f));
            v.Add(new CrowdVertex3D(new Vector3(-width, y, z - depth), part, back, 0f, 0f));
            return first;
        }

        void Face(int a, int b, int c, int d)
        {
            n.AddRange([(ushort)a, (ushort)b, (ushort)c, (ushort)a, (ushort)c, (ushort)d]);
        }

        void Join(int low, int high)
        {
            for (var i = 0; i < 4; i++)
                Face(low + i, low + (i + 1) % 4, high + (i + 1) % 4, high + i);
        }

        void Lid(int ring) => Face(ring, ring + 1, ring + 2, ring + 3);

        var foot = Ring(0f, 0.15f, 0.11f, 0f, Cloth, 0.12f, 0.05f);
        var waist = Ring(0.72f, 0.155f, 0.12f, 0f, Cloth, 0.62f, 0.3f);
        var chest = Ring(1.2f, 0.225f, 0.12f, 0.02f, Cloth, 0.95f, 0.5f);
        var neck = Ring(1.33f, 0.075f, 0.07f, 0.02f, Cloth, 1.1f, 0.75f);
        Join(foot, waist);
        Join(waist, chest);
        Join(chest, neck);
        Lid(neck);
        var chin = Ring(1.33f, 0.075f, 0.08f, 0.05f, Skin, 0.8f, 0.5f);
        var brow = Ring(1.53f, 0.115f, 0.11f, 0.04f, Skin, 1.05f, 0.7f);
        Join(chin, brow);
        var cap = Ring(1.51f, 0.125f, 0.12f, 0.03f, Hair, 0.75f, 0.5f);
        var crown = Ring(1.65f, 0.08f, 0.08f, 0.02f, Hair, 1.1f, 0.9f);
        Join(cap, crown);
        Lid(crown);
        _bodyIndices = n.Count;

        for (var side = -1; side <= 1; side += 2)
        {
            var first = v.Count;
            for (var end = 0; end < 2; end++)
                for (var k = 0; k < 3; k++)
                {
                    var (sin, cos) = MathF.SinCos(k * MathF.Tau / 3f);
                    var thick = end == 0 ? 0.065f : 0.045f;
                    v.Add(new CrowdVertex3D(new Vector3(side, end, 0f), Arm, end == 0 ? 0.85f : 1.05f, cos * thick, sin * thick));
                }
            for (var k = 0; k < 3; k++)
            {
                var next = (k + 1) % 3;
                Face(first + next, first + k, first + 3 + k, first + 3 + next);
            }
            n.AddRange([(ushort)(first + 5), (ushort)(first + 4), (ushort)(first + 3)]);
        }
        var phone = v.Count;
        v.Add(new CrowdVertex3D(new Vector3(-1f, 0f, 0f), Phone, 1f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(0f, -1f, 0f), Phone, 1f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(1f, 0f, 0f), Phone, 1f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(0f, 1f, 0f), Phone, 1f, 0f, 0f));
        Face(phone, phone + 1, phone + 2, phone + 3);
        // A scarf between the hands of a fan: side, and down.
        var scarf = v.Count;
        v.Add(new CrowdVertex3D(new Vector3(-1f, 0f, 0f), Scarf, 0.8f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(1f, 0f, 0f), Scarf, 0.8f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(1f, 1f, 0f), Scarf, 1.15f, 0f, 0f));
        v.Add(new CrowdVertex3D(new Vector3(-1f, 1f, 0f), Scarf, 1.15f, 0f, 0f));
        Face(scarf, scarf + 1, scarf + 2, scarf + 3);

        _figureIndices = n.Count;
        _figure = Graphics.CreateMesh<CrowdVertex3D>(v.Count, n.Count, BufferUsage.Static, "Crowd figure");
        Graphics.UpdateMesh<CrowdVertex3D>(_figure, CollectionsMarshal.AsSpan(v), CollectionsMarshal.AsSpan(n));
    }

    // pixel: metres a pixel covers one metre away.
    public static void Draw(in Matrix4x4 viewProjection, in Vector3 eye, float pixel)
    {
        LastDrawn = 0;
        if (_shader == null || _seats == null || Amount <= 0f)
            return;
        Look.Eye = new Vector4(eye, pixel);
        using (Graphics.PushState())
        {
            Graphics.SetShader(_shader);
            Graphics.SetBlendMode(BlendMode.None);
            if (_lightSlot >= 0)
                Shapes3D.BindLights(_lightSlot);
            Graphics.SetViewProjection(viewProjection);
            Graphics.SetDrawParameters(Look);
            Graphics.SetMesh(_figure);
            var indices = Simple ? _bodyIndices : _figureIndices;
            foreach (ref readonly var b in _blocks.AsSpan())
            {
                if (!Shapes3D.SphereInView(b.Center, b.Radius))
                    continue;
                var count = Math.Max(1, (int)(b.Count * Math.Min(Amount, 1f)));
                Graphics.DrawElementsPersistent(indices, _seats, b.First, count);
                LastDrawn += count;
            }
            Graphics.ClearDrawParameters();
        }
    }
}
