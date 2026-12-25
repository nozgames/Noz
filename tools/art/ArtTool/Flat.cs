//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh drawn flat from one side, without a camera's perspective, as a concept sheet shows it: which face is
//  seen at each pixel and in what colour of the palette, the outline, and the patches of one colour with their
//  borders. In the figure's own metres: across (a view's right hand) and up, the front +Z whatever its file says.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

// The figure's space, and the way back into the numbers of its file.
public sealed class Standing
{
    public readonly Model Model;
    public List<Surface> Surfaces { get; private set; }  // front +Z
    public readonly Box Box = Box.Empty;
    public readonly MeshFace[] Faces;
    private readonly Matrix4x4 _back;                   // from here to where the .mesh has it
    private readonly Vector3 _scale = Vector3.One, _shift;

    public Standing(Model model, List<Surface>? posed = null)
    {
        Model = model;
        Faces = [.. model.Whole.Mesh.Faces];
        var turn = Matrix4x4.CreateRotationY(-model.Yaw * (MathF.PI / 180f));
        Surfaces = [.. (posed ?? model.Pose()).Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) })];
        _back = Matrix4x4.CreateRotationY(Model.Front * (MathF.PI / 180f));
        // The import may have sized and moved it as well.
        var (drawn, file) = (Box.Empty, Box.Empty);
        foreach (var (face, a, b, c) in Surface.Triangles(posed == null ? Surfaces : model.Pose().Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) })))
        {
            foreach (var p in new[] { a.Position, b.Position, c.Position }) drawn = drawn.With(Vector3.Transform(p, _back));
            foreach (var v in Faces[face].Vertices) file = file.With(model.Whole.Mesh.Vertices[v]);
        }
        foreach (var s in Surfaces) foreach (var i in s.Indices) Box = Box.With(s.Vertices[i].Position);
        if (Box.IsEmpty) throw new ArtException("nothing of it is drawn");
        for (var axis = 0; axis < 3; axis++) _scale[axis] = drawn.Size[axis] > 1e-4f ? file.Size[axis] / drawn.Size[axis] : 1f;
        _shift = file.Middle - drawn.Middle * _scale;
    }

    // The same with its side so many degrees from the front, toward its left, to the front.
    public Standing Turned(float degrees)
    {
        var standing = (Standing)MemberwiseClone();
        var turn = Matrix4x4.CreateRotationY(-degrees * (MathF.PI / 180f));
        standing.Surfaces = [.. Surfaces.Select(s => s with { Vertices = Model.Moved(s.Vertices, turn) })];
        return standing;
    }

    public Vector3 FromFile(Vector3 p) => Matrix4x4.Invert(_back, out var turn) ? Vector3.Transform((p - _shift) / _scale, turn) : p;
    public Vector3 InFile(Vector3 p) => Vector3.Transform(p, _back) * _scale + _shift;
    public Vector3 WayInFile(Vector3 d) => Vector3.TransformNormal(d, _back) * _scale;
}

public sealed class Flat
{
    public readonly string View;
    public readonly Vector3 Right, Eye;
    public readonly float Px;                           // a metre
    public readonly int Wide, High;
    public readonly int[] Face;                         // -1: nothing
    public readonly float[] Depth;                      // toward the eye
    public readonly Vector3[] Lab;
    private readonly float _left, _top;                 // the metres of the picture's corner

    private readonly record struct Corner(float X, float Y, float Z, Vector2 Uv);

    public Flat(Standing standing, string view, float px, IReadOnlyList<Palette> palettes, RectM? part = null)
    {
        (View, Px) = (view, px);
        (Right, Eye) = global::MeshConvert.Concept.ConceptFigure.Camera(view);
        float x0 = float.MaxValue, x1 = float.MinValue;
        foreach (var s in standing.Surfaces) foreach (var i in s.Indices) { var x = Vector3.Dot(s.Vertices[i].Position, Right); (x0, x1) = (MathF.Min(x0, x), MathF.Max(x1, x)); }
        var its = part ?? new RectM(x0, x1, standing.Box.Min.Y, standing.Box.Max.Y);
        const float Margin = 0.01f;
        (_left, _top) = (its.X0 - Margin, its.Y1 + Margin);
        (Wide, High) = ((int)MathF.Ceiling((its.X1 - its.X0 + 2 * Margin) * px), (int)MathF.Ceiling((its.Y1 - its.Y0 + 2 * Margin) * px));
        if ((long)Wide * High > 40_000_000) throw new ArtException($"sheet: at {px:0} pixels a metre a mesh of {its.X1 - its.X0:0.#} x {its.Y1 - its.Y0:0.#} m is too large to compare");
        (Face, Depth, Lab) = (new int[Wide * High], new float[Wide * High], new Vector3[Wide * High]);
        Array.Fill(Face, -1);
        Array.Fill(Depth, float.MinValue);
        for (var n = 0; n < standing.Surfaces.Count; n++)
        {
            var s = standing.Surfaces[n];
            Corner At(int i) { ref readonly var v = ref s.Vertices[s.Indices[i]]; return new((Vector3.Dot(v.Position, Right) - _left) * px, (_top - v.Position.Y) * px, Vector3.Dot(v.Position, Eye), v.TexCoord0); }
            for (var t = 0; t < s.Indices.Length / 3; t++) Fill(At(t * 3), At(t * 3 + 1), At(t * 3 + 2), s.Faces != null ? s.Faces[t] : -1, palettes[n]);
        }
    }

    private void Fill(in Corner a, in Corner b, in Corner c, int face, Palette palette)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f || face < 0) return;
        int x0 = Math.Max((int)MathF.Min(a.X, MathF.Min(b.X, c.X)), 0), x1 = Math.Min((int)MathF.Max(a.X, MathF.Max(b.X, c.X)), Wide - 1);
        int y0 = Math.Max((int)MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), 0), y1 = Math.Min((int)MathF.Max(a.Y, MathF.Max(b.Y, c.Y)), High - 1);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var (px, py) = (x + 0.5f, y + 0.5f);
                var u = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
                var v = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
                var w = 1f - u - v;
                if (u < 0f || v < 0f || w < 0f) continue;
                var depth = u * a.Z + v * b.Z + w * c.Z;
                var i = y * Wide + x;
                if (depth <= Depth[i]) continue;
                (Depth[i], Face[i], Lab[i]) = (depth, face, palette.At(a.Uv * u + b.Uv * v + c.Uv * w));
            }
    }

    public Vector2 ToMetres(Vector2 pixel) => new(_left + pixel.X / Px, _top - pixel.Y / Px);
    public Vector2 ToPixel(Vector2 metres) => new((metres.X - _left) * Px, (_top - metres.Y) * Px);

    // What is seen there, or nearest to there within a few pixels.
    public int Near(Vector2 pixel, int reach = 6)
    {
        var (x, y) = ((int)pixel.X, (int)pixel.Y);
        var (best, far) = (-1, int.MaxValue);
        for (var j = Math.Max(y - reach, 0); j <= Math.Min(y + reach, High - 1); j++)
            for (var i = Math.Max(x - reach, 0); i <= Math.Min(x + reach, Wide - 1); i++)
                if (Face[j * Wide + i] >= 0 && (i - x) * (i - x) + (j - y) * (j - y) is var d && d < far) (best, far) = (j * Wide + i, d);
        return best;
    }

    public Vector3 PlaceOf(int pixel)
    {
        var at = ToMetres(new Vector2(pixel % Wide + 0.5f, pixel / Wide + 0.5f));
        return Right * at.X + Vector3.UnitY * at.Y + Eye * Depth[pixel];
    }

    // In its pixels, a point about every `every` metres. Slits narrower than `slit` metres are closed: a sheet of
    // coarser pixels doesn't show them.
    public List<Loop> Outline(float every, float slit = 0f)
    {
        var mask = Array.ConvertAll(Face, f => f >= 0);
        if ((int)MathF.Ceiling(slit * Px * 0.5f) is > 0 and var reach) mask = Shrunk(Grown(mask, reach), reach);
        return Loop.Of(mask, Wide, High, Math.Max((int)(Px * 0.0025f), 2), Math.Max((int)(Px * every), 1), (int)(Px * 0.03f));
    }

    private bool[] Shrunk(bool[] mask, int by) => Array.ConvertAll(Grown(Array.ConvertAll(mask, m => !m), by), m => !m);

    // By so many pixels each way, rows then columns; the picture's margin is wider than that.
    private bool[] Grown(bool[] mask, int by)
    {
        foreach (var (lines, along, step, next) in new[] { (High, Wide, 1, Wide), (Wide, High, Wide, 1) })
        {
            var (from, to) = (mask, new bool[mask.Length]);
            Parallel.For(0, lines, line =>
            {
                var last = -by - 1;
                for (var i = 0; i < along; i++) { if (from[line * next + i * step]) last = i; to[line * next + i * step] = i - last <= by; }
                last = along + by;
                for (var i = along - 1; i >= 0; i--) { if (from[line * next + i * step]) last = i; to[line * next + i * step] |= last - i <= by; }
            });
            mask = to;
        }
        return mask;
    }

    // A palette's colours by the place on its texture, as they are painted: no light on them.
    public sealed class Palette(MeshPalette? palette)
    {
        private readonly Dictionary<int, Vector3> _known = [];
        public Vector3 At(Vector2 uv)
        {
            if (palette is not { HasStops: true }) return new Vector3(60f, 0f, 0f);
            var key = (int)(uv.Y * palette.Size) / 8 * 65536 + (int)(uv.X * palette.Size);
            if (_known.TryGetValue(key, out var lab)) return lab;
            var c = palette.SampleTexel(uv);
            return _known[key] = Colours.Lab(new Rgba32(c.R, c.G, c.B));
        }
    }
}

// Metres of a view: across and up.
public readonly record struct RectM(float X0, float X1, float Y0, float Y1)
{
    public RectM Grown(float by) => new(X0 - by, X1 + by, Y0 - by, Y1 + by);
}
