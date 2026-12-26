//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  as=outline: he alone, black on light, without floor, light and paths: whether a pose reads by its outline, frames of a clip side by side. Filled from the
//  triangles a picture would have drawn, so it needs no pass of the engine's; with as=figure,outline it is the jointed figure's.
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class Silhouette
{
    public const string Word = "outline";
    private const int Finer = 3;                                // cells of a pixel, each way
    private static readonly (int Light, int Dark) Ink = (0xEC, 0x0A);

    public static bool Asked(Args args) => Jointed.Says(args, Word);
    public static bool Is(Shot shot) => shot.Surfaces.Count > 0 && shot.Surfaces.All(s => s.Outline);

    public static Image<Rgba32> Draw(IReadOnlyList<Surface> surfaces, in Matrix4x4 seen, int width, int height)
    {
        var (wide, high) = (width * Finer, height * Finer);
        var filled = new bool[wide * high];
        foreach (var surface in surfaces)
        {
            var at = new Vector3[surface.Vertices.Length];
            for (var i = 0; i < at.Length; i++)
            {
                var p = Vector4.Transform(surface.Vertices[i].Position, seen);
                // Z: 0 behind the camera.
                at[i] = p.W > 1e-5f ? new Vector3((p.X / p.W * 0.5f + 0.5f) * wide, (0.5f - p.Y / p.W * 0.5f) * high, 1f) : default;
            }
            for (var i = 0; i + 2 < surface.Indices.Length; i += 3)
                if (at[surface.Indices[i]] is { Z: > 0f } a && at[surface.Indices[i + 1]] is { Z: > 0f } b && at[surface.Indices[i + 2]] is { Z: > 0f } c) Fill(filled, wide, high, a, b, c);
        }
        var image = new Image<Rgba32>(width, height);
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = rows.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var dark = 0;
                    for (var v = 0; v < Finer; v++) for (var u = 0; u < Finer; u++) if (filled[(y * Finer + v) * wide + x * Finer + u]) dark++;
                    var tone = (byte)(Ink.Light + (Ink.Dark - Ink.Light) * dark / (Finer * Finer));
                    row[x] = new Rgba32(tone, tone, tone);
                }
            }
        });
        return image;
    }

    // Row by row, every cell whose middle is between its edges, whichever way round it goes.
    private static void Fill(bool[] filled, int wide, int high, Vector3 a, Vector3 b, Vector3 c)
    {
        var (first, last) = (Math.Max((int)MathF.Ceiling(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 0.5f), 0), Math.Min((int)MathF.Floor(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - 0.5f), high - 1));
        for (var y = first; y <= last; y++)
        {
            var (left, right) = (float.MaxValue, float.MinValue);
            Cross(a, b, y + 0.5f, ref left, ref right);
            Cross(b, c, y + 0.5f, ref left, ref right);
            Cross(c, a, y + 0.5f, ref left, ref right);
            var (from, to) = (Math.Max((int)MathF.Ceiling(left - 0.5f), 0), Math.Min((int)MathF.Floor(right - 0.5f), wide - 1));
            if (from <= to) Array.Fill(filled, true, y * wide + from, to - from + 1);
        }

        static void Cross(Vector3 p, Vector3 q, float y, ref float left, ref float right)
        {
            if (p.Y > y == q.Y > y) return;
            var x = p.X + (q.X - p.X) * ((y - p.Y) / (q.Y - p.Y));
            (left, right) = (MathF.Min(left, x), MathF.Max(right, x));
        }
    }
}
