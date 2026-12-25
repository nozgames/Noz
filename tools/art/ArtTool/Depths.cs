//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where places of a mesh are on its picture, and what hides what there: for the names and numbers drawn
//  on it (Planes, Numbers).
//

using System.Numerics;

namespace NoZ.Art;

internal sealed class Depths
{
    public readonly int Wide, High;
    public readonly int[] Tag;                          // of what is seen at a pixel, -1: nothing, or what has none
    private readonly float[] _depth;
    private readonly int _coarse;                       // the picture's pixels a side of one here
    private readonly Vector3 _target, _toEye, _right, _up;
    private readonly float _distance, _scale;
    private readonly Vector2 _middle;

    // tag: what a surface's face (its number in the model, -1: none) is known by.
    public Depths(Shot shot, int coarse, Func<Surface, int, int> tag)
    {
        shot.From.Axes(out _right, out _up);
        (_target, _toEye, _distance, _coarse) = (shot.From.Target, shot.From.ToEye, shot.From.Distance, coarse);
        _scale = shot.Height * 0.5f / MathF.Tan(Viewpoint.FieldOfView * 0.5f) * shot.Zoom;
        _middle = new Vector2(shot.Width * 0.5f, shot.Height * 0.5f);
        (Wide, High) = (shot.Width / coarse + 1, shot.Height / coarse + 1);
        (_depth, Tag) = (new float[Wide * High], new int[Wide * High]);
        Array.Fill(_depth, float.MaxValue);
        Array.Fill(Tag, -1);
        foreach (var surface in shot.Surfaces)
            for (var t = 0; t < surface.Indices.Length / 3; t++)
                Fill(Here(surface, t * 3), Here(surface, t * 3 + 1), Here(surface, t * 3 + 2), tag(surface, surface.Faces != null ? surface.Faces[t] : -1));
    }

    private const float Behind = 0.01f;                 // the eye, or as good as

    private Vector3 Here(Surface surface, int index) => On(surface.Vertices[surface.Indices[index]].Position) / new Vector3(_coarse, _coarse, 1f);

    // In the picture's pixels, and how far from the eye.
    public Vector3 On(Vector3 p)
    {
        var at = p - _target;
        var depth = MathF.Max(_distance - Vector3.Dot(at, _toEye), Behind);
        return new Vector3(_middle.X + Vector3.Dot(at, _right) * _scale / depth, _middle.Y - Vector3.Dot(at, _up) * _scale / depth, depth);
    }

    // Whether what lies there (as On has it) is seen, or lies on what is seen.
    public bool Sees(Vector3 on)
    {
        var (x, y) = ((int)MathF.Floor(on.X / _coarse), (int)MathF.Floor(on.Y / _coarse));
        var near = on.Z - on.Z / _scale * _coarse * 3f - 5e-4f;
        for (var j = y - 1; j <= y + 1; j++)
            for (var i = x - 1; i <= x + 1; i++)
                if (i >= 0 && j >= 0 && i < Wide && j < High && _depth[j * Wide + i] >= near) return true;
        return false;
    }

    private void Fill(Vector3 a, Vector3 b, Vector3 c, int tag)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f || a.Z <= Behind || b.Z <= Behind || c.Z <= Behind) return;
        var (x0, x1) = (Math.Max((int)MathF.Min(a.X, MathF.Min(b.X, c.X)), 0), Math.Min((int)MathF.Max(a.X, MathF.Max(b.X, c.X)), Wide - 1));
        var (y0, y1) = (Math.Max((int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), 0), Math.Min((int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)), High - 1));
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var (px, py) = (x + 0.5f, y + 0.5f);
                var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                if (u < 0f || v < 0f || u + v > 1f) continue;
                var depth = 1f / (u / a.Z + v / b.Z + (1f - u - v) / c.Z);
                if (depth >= _depth[y * Wide + x]) continue;
                (_depth[y * Wide + x], Tag[y * Wide + x]) = (depth, tag);
            }
    }
}
