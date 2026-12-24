//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a described marker looks like in the level editor (LevelMarkerKinds), as lines and filled
//  triangles in its own space: its position at the origin (the floor), y up, facing -Z.
//
//    uparrow    a standing arrow, the same from every side: a shaft and a filled head, size.y tall
//    wall       a filled spot to stand on and a curved panel size.z ahead of it, size.x wide and
//               size.y tall, bent round the spot: it is on the side it faces
//    box        size.x by size.z round the position, size.y up from it
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public sealed class LevelMarkerShapes
{
    private const int RingSegments = 20;
    private const int WallSegments = 8;
    private const float FloorLift = 0.02f;      // a filled spot clears the floor it lies on

    public List<(Vector3 A, Vector3 B)> Lines { get; } = [];
    public List<(Vector3 A, Vector3 B, Vector3 C)> Faces { get; } = [];

    public static bool Draws(LevelMarkerShape shape) => shape != LevelMarkerShape.Axes;

    public static (Vector3 Min, Vector3 Max) Bounds(LevelMarkerKind kind)
    {
        var s = kind.Size;
        return kind.Shape == LevelMarkerShape.Wall
            ? (new Vector3(-s.X * 0.5f, 0f, -s.Z), new Vector3(s.X * 0.5f, s.Y, StanceRadius(s)))
            : (new Vector3(-s.X * 0.5f, 0f, -s.Z * 0.5f), new Vector3(s.X * 0.5f, s.Y, s.Z * 0.5f));
    }

    private static float StanceRadius(Vector3 size) => MathF.Min(size.X * 0.3f, size.Z * 0.85f);

    public void Build(LevelMarkerKind kind)
    {
        Lines.Clear();
        Faces.Clear();
        var s = kind.Size;
        switch (kind.Shape)
        {
            case LevelMarkerShape.UpArrow:
            {
                var head = MathF.Min(s.Y * 0.4f, s.X);      // the head's height
                var neck = s.Y - head;
                var top = new Vector3(0f, s.Y, 0f);
                Lines.Add((Vector3.Zero, new Vector3(0f, neck, 0f)));
                Span<Vector3> rim =
                [
                    new(-s.X * 0.5f, neck, -s.Z * 0.5f), new(s.X * 0.5f, neck, -s.Z * 0.5f),
                    new(s.X * 0.5f, neck, s.Z * 0.5f), new(-s.X * 0.5f, neck, s.Z * 0.5f),
                ];
                for (var i = 0; i < 4; i++)
                {
                    var next = rim[(i + 1) % 4];
                    Lines.Add((rim[i], next));
                    Lines.Add((rim[i], top));
                    Faces.Add((rim[i], next, top));
                }
                Faces.Add((rim[0], rim[1], rim[2]));
                Faces.Add((rim[0], rim[2], rim[3]));
                Ring(MathF.Min(s.X, s.Z) * 0.5f);
                break;
            }
            case LevelMarkerShape.Wall:
            {
                // Round the stance: its ends come back toward it.
                Vector3 At(int i, float y)
                {
                    var t = i * 2f / WallSegments - 1f;
                    return new Vector3(t * s.X * 0.5f, y, -s.Z + t * t * s.Z * 0.55f);
                }
                for (var i = 0; i < WallSegments; i++)
                {
                    Vector3 a = At(i, 0f), b = At(i + 1, 0f), c = At(i + 1, s.Y), d = At(i, s.Y);
                    Lines.Add((a, b));
                    Lines.Add((d, c));
                    Faces.Add((a, b, c));
                    Faces.Add((a, c, d));
                }
                Lines.Add((At(0, 0f), At(0, s.Y)));
                Lines.Add((At(WallSegments, 0f), At(WallSegments, s.Y)));
                Ring(StanceRadius(s), filled: true);
                break;
            }
            case LevelMarkerShape.Box:
            {
                Vector3 min = new(-s.X * 0.5f, 0f, -s.Z * 0.5f), max = new(s.X * 0.5f, s.Y, s.Z * 0.5f);
                Vector3 C(int i) => new((i & 1) != 0 ? max.X : min.X, (i & 2) != 0 ? max.Y : min.Y, (i & 4) != 0 ? max.Z : min.Z);
                ReadOnlySpan<int> edges = [0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7];
                for (var e = 0; e < edges.Length; e += 2) Lines.Add((C(edges[e]), C(edges[e + 1])));
                Lines.Add((Vector3.Zero, new Vector3(0f, 0f, -s.Z)));
                break;
            }
        }
    }

    private void Ring(float radius, bool filled = false)
    {
        var lift = new Vector3(0f, FloorLift, 0f);
        var previous = new Vector3(radius, 0f, 0f);
        for (var i = 1; i <= RingSegments; i++)
        {
            var angle = i * MathF.Tau / RingSegments;
            var next = new Vector3(MathF.Cos(angle) * radius, 0f, MathF.Sin(angle) * radius);
            Lines.Add((previous, next));
            if (filled) Faces.Add((lift, next + lift, previous + lift));
            previous = next;
        }
    }
}
