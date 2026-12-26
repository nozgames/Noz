//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look leaks=true: nothing but how even each plane is lit (Leaks). Every island in one grey, by the same vertices, normals and
//  shader as ever, under a plain light: a sun and the same light from everywhere, no colours, shadows, lamps, occlusion,
//  rim or gloss. So a shade that something throws is not in it, and what is not even here is not even in the mesh.
//
//      orange    a face looks elsewhere than it is lit, the stronger the further
//      magenta   the light runs: a corner is lit otherwise than most of its plane
//      yellow    a sharp edge that stops inside an island
//

using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class LeakSight
{
    public static readonly Param Param = new("leaks", ParamKind.Flag, "only how even each plane is lit, in plain light without colours: a grey an island, orange where a face looks elsewhere than it is lit, magenta where the light runs inside a plane, yellow a sharp edge that stops half way; the words name the planes, `check` has the step for each. With clip, shots, close and each as well");

    public const string Words = "plain, no paint and no shadow: orange looks elsewhere than it is lit, magenta the light runs inside a plane, yellow a sharp edge that stops";

    // Degrees at which the colour begins, and at which it is full.
    public const float BentFrom = 35f, BentFull = 80f, RunsFrom = 8f, RunsFull = 45f;

    private const int Side = 64;
    private static readonly Vector3 Grey = new(188f), Orange = new(255f, 118f, 0f), Magenta = new(255f, 0f, 200f);
    private static readonly Rgba32 Yellow = new(255, 232, 0);

    // The picture's paint: across how far a face looks off its light, down how far a corner's light is off its plane's.
    public static Texture Paint() => Texture.Create(Side, Side, Pixels(), name: "leaks");

    private static byte[] Pixels()
    {
        var pixels = new byte[Side * Side * 4];
        for (var y = 0; y < Side; y++)
            for (var x = 0; x < Side; x++)
            {
                var colour = Vector3.Lerp(Vector3.Lerp(Grey, Orange, Strong(x, BentFrom, BentFull)), Magenta, Strong(y, RunsFrom, RunsFull));
                var at = (y * Side + x) * 4;
                (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = ((byte)colour.X, (byte)colour.Y, (byte)colour.Z, 255);
            }
        return pixels;

        static float Strong(int at, float from, float full) => at * 90f / (Side - 1) is var degrees && degrees <= from ? 0f : MathF.Min(0.15f + 0.85f * (degrees - from) / (full - from), 1f);
    }

    private static float On(float degrees) => (0.5f + Math.Clamp(degrees, 0f, 90f) / 90f * (Side - 1)) / Side;

    // The same surfaces, every triangle with corners of its own, painted by what is off there.
    public static List<Surface> Show(Leaks leaks, List<Surface> surfaces)
    {
        var main = Leaks.Most(leaks.In(surfaces), leaks.Count);
        return [.. surfaces.Select(s =>
        {
            if (s.Faces == null) return s;
            var vertices = new MeshVertex3D[s.Indices.Length];
            for (var t = 0; t < s.Faces.Length; t++)
            {
                var (a, b, c) = (s.Vertices[s.Indices[t * 3]], s.Vertices[s.Indices[t * 3 + 1]], s.Vertices[s.Indices[t * 3 + 2]]);
                var island = s.Faces[t] >= 0 ? leaks.Of[s.Faces[t]] : -1;
                var (looks, lit) = (Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal + b.Normal + c.Normal);
                var bent = island >= 0 && looks.LengthSquared() > 1e-20f && lit.LengthSquared() > 1e-9f ? On(Leaks.Angle(Vector3.Normalize(looks), Vector3.Normalize(lit))) : On(0f);
                for (var k = 0; k < 3; k++)
                {
                    ref readonly var v = ref s.Vertices[s.Indices[t * 3 + k]];
                    vertices[t * 3 + k] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, new Vector2(bent, On(island >= 0 ? Leaks.Angle(v.Normal, main[island]) : 0f)), Vector4.One);
                }
            }
            return s with { Vertices = vertices, Indices = [.. Enumerable.Range(0, vertices.Length).Select(i => (uint)i)], Corners = s.Corners is { } of ? [.. s.Indices.Select(i => of[i])] : null, Leaks = leaks };
        })];
    }

    // Light enough everywhere to tell the colours, and the more to the sun the lighter.
    public static LevelEnvironment Light()
    {
        var light = LevelEnvironment.Defaults;
        light.AmbientUp = light.AmbientDown = new Vector3(0.36f);
        light.SunColor = Vector3.One;
        light.SunIntensity = 0.62f;
        light.TonemapKnee = 0.99f;
        return light;
    }

    // The edges that stop, on the finished picture.
    public static void Write(Shot shot)
    {
        if (shot.Game != null || shot.Surfaces.FirstOrDefault(s => s.Leaks != null)?.Leaks is not { Stops.Length: > 0 } leaks) return;
        var ends = leaks.Stops.SelectMany(e => new[] { e.A, e.B }).ToHashSet();
        var at = new Dictionary<int, Vector3>();
        foreach (var s in shot.Surfaces)
            for (var i = 0; s.Leaks != null && s.Corners != null && i < s.Corners.Length; i++)
                if (ends.Contains(s.Corners[i])) at[s.Corners[i]] = s.Vertices[i].Position;
        var depths = new Depths(shot, 1, (_, _) => -1);
        foreach (var (a, b) in leaks.Stops)
            if (at.TryGetValue(a, out var from) && at.TryGetValue(b, out var to)) Wires.Stroke(shot.Image!, depths, from, to, shot.Height >= 400 ? 3f : 2f, new Vector3(Yellow.R, Yellow.G, Yellow.B), 1f);
    }
}
