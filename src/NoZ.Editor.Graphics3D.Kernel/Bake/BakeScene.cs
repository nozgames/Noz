//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the light bake reads (docs/BakedLight.md): a level's drawn triangles in world
//  space, piece by piece, its lamps, the sun's direction and the shape of its sky. Plain arrays:
//  the editor fills it from a .level (LevelBakeInput), a test by hand (Add).
//
//  Colours here are display colours, as the game uses them; the bake works in linear light
//  (Linear / Display) so that occluded light falls off as light does, and its result is turned
//  back into display values when it is put together (BakeLook).
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum BakeReceive : byte
{
    Texels = 0,     // its own texels in the light texture
    Probes = 1,     // lit by the probes where it hangs: it moves (cloth in the wind)
}

// One placed piece: a run of the scene's triangles and vertices.
public sealed class BakeInstance
{
    public string Name = "";
    public int FirstVertex, VertexCount;
    public int FirstTriangle, TriangleCount;
    public bool Casts = true;                   // false: light goes through it (grass, cloth)
    public BakeReceive Receive = BakeReceive.Texels;
    public int Level;                           // its texels are at least Texel * 2^Level wide
    public ulong Key;                           // its shape and place (LevelBakeInput): the same in two bakes, the same texels
    public Vector3 Min, Max;
}

public struct BakeLamp
{
    public Vector3 Position;
    public float Radius;
    public Vector3 Color;           // display colour times intensity
    // False: only its visibility is baked, not the light it bounces (a lamp that can go out).
    public bool Bounces;
}

public sealed class BakeScene
{
    public Vector3[] Position = [];
    public Vector3[] Normal = [];
    public Vector3[] Color = [];        // display
    public float[] Emission = [];       // MeshVertex3D.EmissionStrength
    public int[] Index = [];            // three a triangle, into the arrays above
    public int[] TriangleInstance = [];
    public BakeInstance[] Instances = [];
    public BakeLamp[] Lamps = [];

    public Vector3 SunDirection = -Vector3.UnitY;       // the way the light travels
    public float SunAngularRadius = 1.5f * MathF.PI / 180f;
    // The sky's colour at the horizon and straight up and how it goes between them
    // (LevelEnvironment.Sky*): only its shape counts, an open floor always receives 1.
    public Vector3 SkyHorizon = Vector3.One;
    public Vector3 SkyZenith = Vector3.One;
    public float SkyCurve = 0.6f;
    // What comes from below where there is nothing, relative to the sky's light on an open floor
    // (linear: the level's ambient_down over its ambient_up).
    public Vector3 Ground = Vector3.Zero;
    public byte[] Key = [];             // everything the bake reads (LevelBakeInput), for telling a stale one

    // Where players can be: probes stand here, pieces far from it get coarser texels. Points a
    // metre or so apart on the floors; none: the scene's box.
    public Vector3[] Walkable = [];

    public int TriangleCount => Index.Length / 3;

    public const float Gamma = 2.2f;

    public static float Linear(float c) => MathF.Pow(MathF.Max(c, 0f), Gamma);
    public static float Display(float l) => MathF.Pow(MathF.Max(l, 0f), 1f / Gamma);
    public static Vector3 Linear(Vector3 c) => new(Linear(c.X), Linear(c.Y), Linear(c.Z));
    public static Vector3 Display(Vector3 l) => new(Display(l.X), Display(l.Y), Display(l.Z));
    public static float Luma(Vector3 c) => c.X * 0.2126f + c.Y * 0.7152f + c.Z * 0.0722f;
}

// A scene made piece by piece.
public sealed class BakeSceneBuilder
{
    private readonly List<Vector3> _position = [];
    private readonly List<Vector3> _normal = [];
    private readonly List<Vector3> _color = [];
    private readonly List<float> _emission = [];
    private readonly List<int> _index = [];
    private readonly List<int> _triangleInstance = [];
    private readonly List<BakeInstance> _instances = [];
    private readonly List<BakeLamp> _lamps = [];

    // indices: into this piece's own vertices. emission: null for none.
    public BakeInstance Add(string name, ReadOnlySpan<Vector3> positions, ReadOnlySpan<Vector3> normals, ReadOnlySpan<Vector3> colors,
        ReadOnlySpan<float> emission, ReadOnlySpan<uint> indices, bool casts = true, BakeReceive receive = BakeReceive.Texels)
    {
        var instance = new BakeInstance
        {
            Name = name, FirstVertex = _position.Count, VertexCount = positions.Length, FirstTriangle = _index.Count / 3,
            TriangleCount = indices.Length / 3, Casts = casts, Receive = receive,
            Min = new Vector3(float.MaxValue), Max = new Vector3(float.MinValue),
        };
        for (var i = 0; i < positions.Length; i++)
        {
            _position.Add(positions[i]);
            _normal.Add(normals[i]);
            _color.Add(colors[i]);
            _emission.Add(emission.Length > 0 ? emission[i] : 0f);
            instance.Min = Vector3.Min(instance.Min, positions[i]);
            instance.Max = Vector3.Max(instance.Max, positions[i]);
        }
        foreach (var i in indices) _index.Add(instance.FirstVertex + (int)i);
        for (var t = 0; t < instance.TriangleCount; t++) _triangleInstance.Add(_instances.Count);
        _instances.Add(instance);
        return instance;
    }

    // A flat four-sided face a, b, c, d (counter-clockwise seen from its front).
    public BakeInstance Quad(string name, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 color, float emission = 0f)
    {
        var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
        return Add(name, [a, b, c, d], [n, n, n, n], [color, color, color, color], [emission, emission, emission, emission], [0, 1, 2, 0, 2, 3]);
    }

    // A box, facing out (or in: a room seen from inside).
    public BakeInstance Box(string name, Vector3 min, Vector3 max, Vector3 color, bool inward = false)
    {
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var colors = new List<Vector3>();
        var indices = new List<uint>();
        for (var axis = 0; axis < 3; axis++)
            for (var side = 0; side < 2; side++)
            {
                var n = Vector3.Zero;
                n[axis] = side == 0 ? -1f : 1f;
                int ua = (axis + 1) % 3, va = (axis + 2) % 3;
                var start = (uint)positions.Count;
                for (var k = 0; k < 4; k++)
                {
                    var p = Vector3.Zero;
                    p[axis] = side == 0 ? min[axis] : max[axis];
                    p[ua] = k is 0 or 3 ? min[ua] : max[ua];
                    p[va] = k is 0 or 1 ? min[va] : max[va];
                    positions.Add(p);
                    normals.Add(inward ? -n : n);
                    colors.Add(color);
                }
                // u x v = +axis, so k = 0 1 2 3 is counter-clockwise seen from +axis.
                var forward = side == 1 != inward;
                uint[] order = forward ? [0, 1, 2, 0, 2, 3] : [0, 2, 1, 0, 3, 2];
                foreach (var o in order) indices.Add(start + o);
            }
        return Add(name, positions.ToArray(), normals.ToArray(), colors.ToArray(), [], indices.ToArray());
    }

    public void Lamp(Vector3 position, float radius, Vector3 color, bool bounces = true) =>
        _lamps.Add(new BakeLamp { Position = position, Radius = radius, Color = color, Bounces = bounces });

    public BakeScene Build() => new()
    {
        Position = _position.ToArray(),
        Normal = _normal.ToArray(),
        Color = _color.ToArray(),
        Emission = _emission.ToArray(),
        Index = _index.ToArray(),
        TriangleInstance = _triangleInstance.ToArray(),
        Instances = _instances.ToArray(),
        Lamps = _lamps.ToArray(),
    };
}
