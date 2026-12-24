//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A filled polygon in one colour (UI.Shape): cut paper, arrows, marks. Its corners are fractions of
//  the element's rect as in CSS's clip-path, and may lie outside of it; in a box of 1 x 1 they are UI
//  units. It may be concave, not cross itself. Its edge is a band one pixel wide in which the
//  colour goes to nothing, so it is clean at any angle without multisampling. Drawn with the
//  boxes' shader and mesh: no state changes between boxes and shapes.
//

using System.Numerics;

namespace NoZ;

public static unsafe partial class ElementTree
{
    public const int MaxShapePoints = 32;
    private const float ShapeSpace = 16384f;        // the rounded box the shader takes us for: we are far inside
    private const float MaxMiter = 4f;              // a sharp corner's band reaches this many times its width

    public static void Shape(ReadOnlySpan<Vector2> points, Color color, ushort order = 0)
    {
        if (points.Length < 3 || points.Length > MaxShapePoints || color.A <= 0f)
            return;
        var data = AllocData(points.Length * sizeof(Vector2));
        if (data.Length == 0)
            return;
        var copy = new UnsafeSpan<Vector2>((Vector2*)data.Ptr, points.Length);
        points.CopyTo(copy.AsSpan());
        ref var e = ref BeginElement(ElementType.Shape);
        e.Data.Shape.Points = copy;
        e.Data.Shape.Color = color;
        e.Data.Shape.Order = order;
        EndElement(ElementType.Shape);
    }

    private static void DrawShape(ref Element e)
    {
        ref var d = ref e.Data.Shape;
        var source = d.Points.AsReadOnlySpan();
        var n = source.Length;
        if (!_vertices.CheckCapacity(n * 2) || !_indices.CheckCapacity((n - 2) * 3 + n * 6))
            return;

        Span<Vector2> points = stackalloc Vector2[n];
        for (var i = 0; i < n; i++)
            points[i] = Vector2.Transform(e.Rect.Position + source[i] * e.Rect.Size, e.Transform);
        Span<Vector2> outward = stackalloc Vector2[n];
        ShapeNormals(points, outward);

        var half = 0.5f * ScreenSize.Y / Math.Max(1, Graphics.RenderSize.Y);       // half a pixel in UI units
        var color = ApplyOpacity(d.Color);
        var clear = color.WithAlpha(0f);
        var first = _vertices.Length;
        var firstIndex = _indices.Length;
        for (var i = 0; i < n; i++)
        {
            AddShapeVertex(points[i] - outward[i] * half, color);
            AddShapeVertex(points[i] + outward[i] * half, clear);
        }

        Span<ushort> triangles = stackalloc ushort[(n - 2) * 3];
        var count = TriangulateShape(points, triangles);
        for (var i = 0; i < count; i++)
            _indices.Add((ushort)(first + triangles[i] * 2));
        for (var i = 0; i < n; i++)
        {
            var a = first + i * 2;
            var b = first + (i + 1) % n * 2;
            _indices.Add((ushort)a);
            _indices.Add((ushort)(a + 1));
            _indices.Add((ushort)(b + 1));
            _indices.Add((ushort)(b + 1));
            _indices.Add((ushort)b);
            _indices.Add((ushort)a);
        }

        using var _ = Graphics.PushState();
        Graphics.SetTextureFilter(TextureFilter.Linear);
        Graphics.SetTexture(Graphics.WhiteTexture);
        Graphics.SetMesh(_mesh);
        Graphics.DrawElements(count + n * 6, firstIndex, order: d.Order);
    }

    private static void AddShapeVertex(Vector2 position, Color color) =>
        _vertices.Add(new UIVertex
        {
            Position = position,
            UV = new Vector2(0.5f) + position / ShapeSpace * 0.25f,
            Normal = new Vector2(ShapeSpace),
            Color = color,
            OverlayColor = Graphics.OverlayColor,
        });

    // From each corner outwards, as long as moves both its edges out by 1.
    internal static void ShapeNormals(ReadOnlySpan<Vector2> points, Span<Vector2> outward)
    {
        var n = points.Length;
        var turn = ShapeArea(points) < 0f ? -1f : 1f;
        for (var i = 0; i < n; i++)
        {
            var before = EdgeNormal(points[(i + n - 1) % n], points[i], turn);
            var after = EdgeNormal(points[i], points[(i + 1) % n], turn);
            var sum = before + after;
            var length = sum.LengthSquared();
            outward[i] = length < 4f / (MaxMiter * MaxMiter) ? (length > 1e-6f ? Vector2.Normalize(sum) * MaxMiter : after) : sum * (2f / length);
        }
    }

    private static Vector2 EdgeNormal(Vector2 a, Vector2 b, float turn)
    {
        var along = b - a;
        var length = along.Length();
        return length > 1e-6f ? new Vector2(along.Y, -along.X) * (turn / length) : Vector2.Zero;
    }

    // Its sign says which way round the corners go.
    private static float ShapeArea(ReadOnlySpan<Vector2> points)
    {
        var area = 0f;
        for (var i = 0; i < points.Length; i++)
            area += Cross(points[i], points[(i + 1) % points.Length]);
        return area * 0.5f;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

    // Cuts off one ear after the other; corners as numbers into points, three a triangle. Returns how many.
    internal static int TriangulateShape(ReadOnlySpan<Vector2> points, Span<ushort> triangles)
    {
        var n = points.Length;
        Span<ushort> left = stackalloc ushort[n];
        for (var i = 0; i < n; i++)
            left[i] = (ushort)i;
        var turn = ShapeArea(points) < 0f ? -1f : 1f;
        var count = 0;
        while (n > 3)
        {
            var ear = 0;
            while (ear < n && !IsEar(points, left[..n], ear, turn))
                ear++;
            if (ear == n)
                ear = 0;        // crosses itself or lies on a line: any corner, to come to an end
            triangles[count++] = left[(ear + n - 1) % n];
            triangles[count++] = left[ear];
            triangles[count++] = left[(ear + 1) % n];
            left[(ear + 1)..n].CopyTo(left[ear..]);
            n--;
        }
        triangles[count++] = left[0];
        triangles[count++] = left[1];
        triangles[count++] = left[2];
        return count;
    }

    private static bool IsEar(ReadOnlySpan<Vector2> points, ReadOnlySpan<ushort> left, int at, float turn)
    {
        var n = left.Length;
        var a = points[left[(at + n - 1) % n]];
        var b = points[left[at]];
        var c = points[left[(at + 1) % n]];
        if (Cross(b - a, c - b) * turn <= 0f)
            return false;
        for (var i = 0; i < n; i++)
        {
            if (i == at || i == (at + 1) % n || i == (at + n - 1) % n)
                continue;
            var p = points[left[i]];
            if (Cross(b - a, p - a) * turn >= 0f && Cross(c - b, p - b) * turn >= 0f && Cross(a - c, p - c) * turn >= 0f)
                return false;
        }
        return true;
    }
}
