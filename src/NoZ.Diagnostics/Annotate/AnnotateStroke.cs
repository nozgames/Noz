//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mark of the red marker: its points in the screenshot's pixels, whatever size the picture is
//  shown at; its box, the points a recorder is asked about (PickPoints), and its line drawn into
//  the picture (Draw: round ends and joins, antialiased).
//

using System.Numerics;

namespace NoZ.Diagnostics;

public sealed class AnnotateStroke
{
    // Closer than this to the last point, a new one adds nothing (pixels of the screenshot).
    public const float MinStep = 2f;
    public const int MaxPoints = 4096;

    public readonly List<Vector2> Points = [];

    // The marker's width on a picture that high: 6 px at 1080, 8 at 1440.
    public static float WidthFor(int pictureHeight) => MathF.Max(3f, MathF.Round(pictureHeight / 180f));

    public void Add(Vector2 point)
    {
        if (Points.Count >= MaxPoints) return;
        if (Points.Count > 0 && Vector2.DistanceSquared(Points[^1], point) < MinStep * MinStep) return;
        Points.Add(point);
    }

    public (Vector2 Min, Vector2 Max) Box
    {
        get
        {
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var p in Points)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return (min, max);
        }
    }

    // It goes round something: its ends meet, as far as a hand closes a circle.
    public bool IsClosed
    {
        get
        {
            if (Points.Count < 4) return false;
            var (min, max) = Box;
            var size = max - min;
            return MathF.Min(size.X, size.Y) > 8f && Vector2.Distance(Points[0], Points[^1]) < 0.45f * MathF.Max(size.X, size.Y);
        }
    }

    // Where to look for what the mark means, the likeliest first. Round something: the middle of
    // its box and two rings of eight points out to near the line. A line or an arrow: its two ends, then along
    // it. A tap: itself.
    public List<Vector2> PickPoints()
    {
        var points = new List<Vector2>();
        if (Points.Count == 0) return points;
        var (min, max) = Box;
        var center = (min + max) * 0.5f;
        var half = (max - min) * 0.5f;
        if (half.X < 6f && half.Y < 6f)
        {
            points.Add(center);
            return points;
        }
        if (IsClosed)
        {
            points.Add(center);
            for (var i = 0; i < 16; i++)
            {
                var (sin, cos) = MathF.SinCos(i * MathF.PI / 4f + (i < 8 ? 0f : MathF.PI / 8f));
                points.Add(center + new Vector2(cos * half.X, sin * half.Y) * (i < 8 ? 0.4f : 0.75f));
            }
            return points;
        }
        points.Add(Points[^1]);
        points.Add(Points[0]);
        for (var i = 1; i < 8; i++)
            points.Add(Points[i * (Points.Count - 1) / 8]);
        return points;
    }

    // Onto tightly packed RGBA8, top row first. The line's cover is gathered over the whole mark
    // before it is blended, so it is as even where it crosses itself as anywhere.
    public static void Draw(byte[] rgba, int width, int height, IReadOnlyList<Vector2> points, float lineWidth, Color32 color)
    {
        if (points.Count == 0) return;
        var radius = lineWidth * 0.5f;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var p in points)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        var x0 = Math.Max(0, (int)(min.X - radius - 1f));
        var y0 = Math.Max(0, (int)(min.Y - radius - 1f));
        var x1 = Math.Min(width, (int)(max.X + radius + 2f));
        var y1 = Math.Min(height, (int)(max.Y + radius + 2f));
        if (x1 <= x0 || y1 <= y0) return;

        var stride = x1 - x0;
        var cover = new float[stride * (y1 - y0)];
        for (var i = 0; i < points.Count; i++)
        {
            var a = points[Math.Max(0, i - 1)];
            var b = points[i];
            var ab = b - a;
            var length = ab.LengthSquared();
            var sx0 = Math.Max(x0, (int)(MathF.Min(a.X, b.X) - radius - 1f));
            var sy0 = Math.Max(y0, (int)(MathF.Min(a.Y, b.Y) - radius - 1f));
            var sx1 = Math.Min(x1, (int)(MathF.Max(a.X, b.X) + radius + 2f));
            var sy1 = Math.Min(y1, (int)(MathF.Max(a.Y, b.Y) + radius + 2f));
            for (var y = sy0; y < sy1; y++)
                for (var x = sx0; x < sx1; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    var t = length > 0f ? Math.Clamp(Vector2.Dot(p - a, ab) / length, 0f, 1f) : 0f;
                    var c = Math.Clamp(radius + 0.5f - Vector2.Distance(p, a + ab * t), 0f, 1f);
                    ref var at = ref cover[(y - y0) * stride + x - x0];
                    if (c > at) at = c;
                }
        }

        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var c = cover[(y - y0) * stride + x - x0];
                if (c <= 0f) continue;
                var o = (y * width + x) * 4;
                rgba[o] = Mix(rgba[o], color.R, c);
                rgba[o + 1] = Mix(rgba[o + 1], color.G, c);
                rgba[o + 2] = Mix(rgba[o + 2], color.B, c);
            }
    }

    private static byte Mix(byte a, byte b, float t) => (byte)MathF.Round(a + (b - a) * t);
}

// How the picture is shown: scaled to fit a frame, its middle on the frame's. View points are in
// the frame's units, picture points in the screenshot's pixels.
public readonly struct AnnotateFit
{
    public readonly Rect View;
    public readonly float Scale;        // view units a picture pixel

    public AnnotateFit(Rect frame, int pictureWidth, int pictureHeight)
    {
        Scale = MathF.Max(1e-4f, MathF.Min(frame.Width / pictureWidth, frame.Height / pictureHeight));
        var size = new Vector2(pictureWidth, pictureHeight) * Scale;
        View = new Rect(frame.X + (frame.Width - size.X) * 0.5f, frame.Y + (frame.Height - size.Y) * 0.5f, size.X, size.Y);
    }

    public bool Contains(Vector2 view) => Scale > 0f && view.X >= View.X && view.Y >= View.Y && view.X < View.Right && view.Y < View.Bottom;

    // Kept inside the picture, so a mark that runs off it ends at its edge.
    public Vector2 ToPicture(Vector2 view) => Vector2.Clamp(view - new Vector2(View.X, View.Y), Vector2.Zero, new Vector2(View.Width, View.Height)) / Scale;

    public Vector2 ToView(Vector2 picture) => new Vector2(View.X, View.Y) + picture * Scale;
}
