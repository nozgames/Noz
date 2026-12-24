//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Pictures by the engine: what the game draws a mesh with (Shapes3D and its shaders, the palette's
//  texture, a level's light with its sun over the camera's shoulder), at four samples and twice the
//  size, halved. Several pictures are one frame. The views are the editor's `picture`'s and
//  MeshConvert render's: yaw about +Y from the model's front (+Z), pitch up.
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public readonly record struct View(string Name, float Yaw, float Pitch)
{
    public static readonly View[] Named =
    [
        new("front34", -35f, 20f), new("front", 0f, 5f), new("right", -90f, 5f), new("back34", 145f, 20f), new("back", 180f, 5f), new("left", 90f, 5f),
        new("top", 0f, 89.5f), new("below", -35f, -35f), new("bottom", 0f, -89.5f),
    ];

    // A name, or `yaw,pitch` in degrees.
    public static View Parse(string text)
    {
        foreach (var view in Named)
            if (view.Name.Equals(text, StringComparison.OrdinalIgnoreCase)) return view;
        var parts = text.Split(',');
        if (parts.Length == 2 && Text.Number(parts[0], out var yaw) && Text.Number(parts[1], out var pitch)) return new View(text, yaw, Math.Clamp(pitch, -89.5f, 89.5f));
        throw new ArtException($"no view `{text}`: {string.Join(", ", Named.Select(v => v.Name))}, or yaw,pitch in degrees");
    }
}

// Where a picture is taken from. Distance is to the target; two cameras of one distance and one
// height in pixels show things at one scale.
public readonly record struct Viewpoint(Vector3 Target, float Yaw, float Pitch, float Distance)
{
    public const float FieldOfView = 30f * MathF.PI / 180f;
    private const float Margin = 1.05f;

    public Vector3 ToEye
    {
        get
        {
            var (sinYaw, cosYaw) = MathF.SinCos(Yaw * (MathF.PI / 180f));
            var (sinPitch, cosPitch) = MathF.SinCos(Pitch * (MathF.PI / 180f));
            return new Vector3(cosPitch * sinYaw, sinPitch, cosPitch * cosYaw);
        }
    }

    public void Axes(out Vector3 right, out Vector3 up)
    {
        var toEye = ToEye;
        right = Vector3.Normalize(Vector3.Cross(MathF.Abs(toEye.Y) > 0.99f ? -Vector3.UnitZ * MathF.Sign(toEye.Y) : Vector3.UnitY, toEye));
        up = Vector3.Cross(toEye, right);
    }

    // How wide a picture from here has to be for all the points, over its height.
    public float AspectOf(IReadOnlyList<Vector3> points)
    {
        Axes(out var right, out _);
        var toEye = ToEye;
        var tan = MathF.Tan(FieldOfView * 0.5f) / Margin;
        var widest = 0.02f;
        foreach (var p in points)
        {
            var at = p - Target;
            widest = MathF.Max(widest, MathF.Abs(Vector3.Dot(at, right)) / MathF.Max(Distance - Vector3.Dot(at, toEye), 1e-4f));
        }
        return Math.Clamp(widest / tan, 0.15f, 3f);
    }

    // The nearest camera of this view that has every point in the picture, the points in its middle.
    // aspect: the picture's width over its height, 0 to take the points' own (between the two limits).
    public static Viewpoint Fit(IReadOnlyList<Vector3> points, View view, float yaw, ref float aspect)
    {
        var box = Box.Empty;
        foreach (var p in points) box = box.With(p);
        if (box.IsEmpty) throw new ArtException("nothing to draw");
        var camera = new Viewpoint(box.Middle, view.Yaw + yaw, view.Pitch, 1f);
        camera.Axes(out var right, out var up);
        var toEye = camera.ToEye;
        if (aspect <= 0f)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
            foreach (var p in points)
            {
                var (x, y) = (Vector3.Dot(p, right), Vector3.Dot(p, up));
                (x0, x1, y0, y1) = (MathF.Min(x0, x), MathF.Max(x1, x), MathF.Min(y0, y), MathF.Max(y1, y));
            }
            aspect = Math.Clamp((x1 - x0) / MathF.Max(y1 - y0, 1e-4f), 0.4f, 2f);
        }
        var tanY = MathF.Tan(FieldOfView * 0.5f) / Margin;
        var tanX = tanY * aspect;
        // Each side's nearest plane through the points: where the opposite two meet is the camera.
        for (var pass = 0; pass < 2; pass++)
        {
            float left = float.MinValue, rightmost = float.MinValue, low = float.MinValue, high = float.MinValue;
            foreach (var point in points)
            {
                var p = point - camera.Target;
                var z = Vector3.Dot(p, toEye);
                var x = Vector3.Dot(p, right);
                var y = Vector3.Dot(p, up);
                left = MathF.Max(left, z - x / tanX);
                rightmost = MathF.Max(rightmost, z + x / tanX);
                low = MathF.Max(low, z - y / tanY);
                high = MathF.Max(high, z + y / tanY);
            }
            var distance = MathF.Max((left + rightmost) * 0.5f, (low + high) * 0.5f);
            camera = camera with
            {
                Target = camera.Target + right * ((rightmost - left) * 0.5f * tanX) + up * ((high - low) * 0.5f * tanY),
                Distance = MathF.Max(distance, 0.01f),
            };
        }
        return camera;
    }
}

// A line through the world, a dot at each place: near dots are slow, wide ones fast.
public sealed record Path3D(Vector3[] Points, Rgba32 Ink);

// The pass a picture is drawn in, for what draws itself.
public readonly record struct DrawView(Matrix4x4 View, Matrix4x4 Projection, Vector3 Eye);

public sealed class Shot
{
    public required IReadOnlyList<Surface> Surfaces;
    public required Viewpoint From;
    public int Width = 512, Height = 512;
    public bool[]? Marked;                              // faces of the first surface drawn in the mark's colour
    public float Zoom = 1f;                             // closer without coming nearer: what is before a place stays there
    public bool Clay;                                   // no colours: the form and its shading alone
    public Vector3[] Points = [];                       // what else has to be between the near and the far plane
    public Path3D[] Paths = [];
    public Action<DrawView>? Also;                      // drawn after the surfaces, in the same pass
    public Image<Rgba32>? Image;                        // the answer
}

public sealed class Photographer(Host host, Game game)
{
    private const int Samples = 4;
    private const int Finer = 2;
    private const int MaxSide = 2048;
    public static readonly Color Paper = Color.FromRgb(0x8C8F94);
    private static readonly Vector4 Mark = new(1f, 0f, 0.85f, 0.8f);

    // Each shot's picture, all in one frame (a few where they are many).
    public void Take(IReadOnlyList<Shot> shots, string? level = null)
    {
        var light = game.Light(level);
        light.Enabled = true;
        for (var from = 0; from < shots.Count; from += 8)
        {
            var some = shots.Skip(from).Take(8).ToArray();
            var reads = new Task<byte[]>[some.Length];
            host.Frame(() =>
            {
                for (var i = 0; i < some.Length; i++) reads[i] = Draw(some[i], light);
            });
            Parallel.For(0, some.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                some[i].Image = Halve(reads[i].Result, some[i].Width, some[i].Height);
                foreach (var path in some[i].Paths) Trace(some[i], path);
            });
        }
    }

    private Task<byte[]> Draw(Shot shot, LevelEnvironment light)
    {
        if (shot.Width is < 8 or > MaxSide || shot.Height is < 8 or > MaxSide) throw new ArtException($"a picture is 8 to {MaxSide} pixels a side, not {shot.Width} x {shot.Height}");
        var camera = shot.From;
        camera.Axes(out var right, out var up);
        var toEye = camera.ToEye;
        var eye = camera.Target + toEye * camera.Distance;
        float near = float.MaxValue, far = 0f;
        foreach (var surface in shot.Surfaces)
            foreach (ref readonly var v in surface.Vertices.AsSpan())
            {
                var depth = Vector3.Dot(eye - v.Position, toEye);
                (near, far) = (MathF.Min(near, depth), MathF.Max(far, depth));
            }
        foreach (var p in shot.Points)
        {
            var depth = Vector3.Dot(eye - p, toEye);
            (near, far) = (MathF.Min(near, depth), MathF.Max(far, depth));
        }
        far = MathF.Max(far * 1.01f, 0.02f);
        near = Math.Clamp(near * 0.99f, far * 1e-4f, far * 0.99f);
        var view = Matrix4x4.CreateLookAt(eye, camera.Target, up);
        var projection = Graphics3D.Perspective(2f * MathF.Atan(MathF.Tan(Viewpoint.FieldOfView * 0.5f) / shot.Zoom), shot.Width / (float)shot.Height, near, far);

        // The sun over the camera's left shoulder (35 degrees aside, 40 up), whatever the view.
        const float Aside = 35f * MathF.PI / 180f, High = 40f * MathF.PI / 180f;
        light.SunDirection = -Vector3.Normalize(toEye * MathF.Cos(High) * MathF.Cos(Aside) - right * MathF.Cos(High) * MathF.Sin(Aside) + Vector3.UnitY * MathF.Sin(High));
        Environment3D.Build(light, view, projection, eye, 0f, out var constants);
        constants.Clusters.W = 0f;                      // no lamps, no shadow map: the thing alone
        constants.Ssao.X = 0f;
        constants.Shadow = Vector4.Zero;

        var target = RenderTexture.Create(shot.Width * Finer, shot.Height * Finer, sampleCount: Samples, format: TextureFormat.RGBA8, name: "art", depth: true);
        host.Retire(target);
        Graphics.BeginPass(target, Paper);
        try
        {
            Graphics.SetTransform(Matrix3x2.Identity);
            Graphics.OverrideUniform(Environment3D.UniformName, constants);
            Shapes3D.Lighting = Shapes3D.EnvironmentLighting();       // the level's light alone
            Shapes3D.Gloss = game.Art.GetFloat("look", "gloss", 0f);
            Shapes3D.Rim = game.Art.GetFloat("look", "rim", 1f);
            Shapes3D.Begin(view * projection);
            for (var i = 0; i < shot.Surfaces.Count; i++)
            {
                var surface = shot.Surfaces[i];
                var texture = shot.Clay ? host.Clay : host.Palette(surface.Texture);
                if (i == 0 && shot.Marked != null && surface.Faces != null)
                {
                    var (marked, rest) = Split(surface, shot.Marked);
                    Submit(surface, rest, texture);
                    Shapes3D.Flash = Mark;
                    Submit(surface, marked, texture);
                    Shapes3D.Flash = default;
                }
                else Submit(surface, surface.Indices, texture);
            }
            Shapes3D.End();
            shot.Also?.Invoke(new DrawView(view, projection, eye));
        }
        finally { Graphics.EndPass(); }
        return Graphics.ReadRenderTextureAsync(target);
    }

    private static void Trace(Shot shot, Path3D path)
    {
        shot.From.Axes(out var right, out var up);
        var toEye = shot.From.ToEye;
        var scale = shot.Height * 0.5f / MathF.Tan(Viewpoint.FieldOfView * 0.5f);
        Vector2? before = null;
        foreach (var p in path.Points)
        {
            var at = p - shot.From.Target;
            var depth = shot.From.Distance - Vector3.Dot(at, toEye);
            if (depth < 0.01f) { before = null; continue; }
            var here = new Vector2(shot.Width * 0.5f + Vector3.Dot(at, right) * scale / depth, shot.Height * 0.5f - Vector3.Dot(at, up) * scale / depth);
            if (before is { } from) Timeline.Stroke(shot.Image!, from.X, from.Y, here.X, here.Y, path.Ink, 1);
            Letters.Fill(shot.Image!, (int)here.X - 1, (int)here.Y - 1, 3, 3, path.Ink);
            before = here;
        }
    }

    private void Submit(Surface surface, uint[] indices, Texture? texture)
    {
        if (indices.Length == 0) return;
        var mesh = Mesh.Create("art", surface.Vertices, indices, [], surface.Texture);
        host.Retire(mesh);
        Shapes3D.Mesh(mesh, texture ?? Graphics.WhiteTexture, Matrix4x4.Identity);
    }

    private static (uint[] Marked, uint[] Others) Split(Surface surface, bool[] faces)
    {
        List<uint> marked = [], rest = [];
        for (var t = 0; t < surface.Indices.Length / 3; t++)
        {
            var face = surface.Faces![t];
            var to = (uint)face < (uint)faces.Length && faces[face] ? marked : rest;
            to.AddRange(surface.Indices.AsSpan(t * 3, 3));
        }
        return ([.. marked], [.. rest]);
    }

    private static Image<Rgba32> Halve(byte[] pixels, int width, int height)
    {
        var image = new Image<Rgba32>(width, height);
        var stride = width * Finer * 4;
        image.ProcessPixelRows(rows =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = rows.GetRowSpan(y);
                var from = y * Finer * stride;
                for (var x = 0; x < width; x++)
                {
                    var o = from + x * Finer * 4;
                    int r = 0, g = 0, b = 0;
                    for (var sy = 0; sy < Finer; sy++)
                        for (var sx = 0; sx < Finer; sx++)
                        {
                            var s = o + sy * stride + sx * 4;
                            (r, g, b) = (r + pixels[s], g + pixels[s + 1], b + pixels[s + 2]);
                        }
                    row[x] = new Rgba32((byte)((r + 2) / 4), (byte)((g + 2) / 4), (byte)((b + 2) / 4));
                }
            }
        });
        return image;
    }
}
