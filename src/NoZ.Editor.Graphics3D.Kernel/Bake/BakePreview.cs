//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A picture of a level with its baked light, without the game: rays from a camera, shaded as
//  lighting3d.hlsli does (lamps, fog, grade). The light is read as the game will read
//  it: the 8-bit light texture through the second UVs, bilinear, and for the stand-in figures the
//  probes. The sun's shadow is cast by rays in every mode, so only the fixed light differs.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public enum BakePreviewMode
{
    Flat,       // without the bake: the two ambient colours, lamps through walls
    Light,      // the baked light alone, on white
    Full,       // the baked light, sun, lamps that walls stop, the surfaces' colours
}

public struct BakePreviewView
{
    public string Name;
    public Vector3 Eye;
    public float Pitch, Yaw, Fov;       // degrees; yaw 0 looks along -Z, + turns left; pitch + looks up; fov vertical
}

// The environment's numbers (LevelEnvironment), as the shaders get them.
public sealed class BakePreviewWorld
{
    public Vector3 AmbientUp, AmbientDown, SunDirection, SunColor;      // SunColor: times its intensity
    public Vector3 SkyHorizon, SkyZenith, SkyGround, FogColor, Tint, ShadowTone;
    public float SkyCurve, FogStart, FogDensity, HeightFogDensity, HeightFogBase, HeightFogFalloff, FogSunScatter;
    public float Exposure, Saturation, Contrast, SplitTone, TonemapKnee;
    public bool HueTonemap;
    public float ShadowStrength = 1f;
    public float ShadeDesaturation;     // the shade's base partly grey
}

public sealed class BakePreview : IDisposable
{
    private readonly BakeScene _scene;
    private readonly BakePreviewWorld _world;
    private readonly BakedLight? _light;
    private readonly BakeRayTree _all, _casters;
    private readonly Vector3 _toSun;
    // Figures standing in for what moves: feet, 1.8 m tall, lit by the probes.
    public List<Vector3> Figures { get; } = [];

    public BakePreview(BakeScene scene, BakePreviewWorld world, BakedLight? light)
    {
        _scene = scene;
        _world = world;
        _light = light;
        var all = new Vector3[scene.Index.Length];
        var casters = new List<Vector3>(all.Length);
        for (var i = 0; i < all.Length; i++)
        {
            all[i] = scene.Position[scene.Index[i]];
            if (scene.Instances[scene.TriangleInstance[i / 3]].Casts) casters.Add(all[i]);
        }
        _all = new BakeRayTree(all);
        _casters = new BakeRayTree(casters.ToArray());
        _toSun = -Vector3.Normalize(world.SunDirection);
    }

    public void Dispose()
    {
        _all.Dispose();
        _casters.Dispose();
    }

    // RGB, 8 bits, rows from the top. samples: a side, of each pixel.
    public byte[] Render(in BakePreviewView view, BakePreviewMode mode, int width, int height, int samples = 2)
    {
        var pixels = new byte[width * height * 3];
        var eye = view.Eye;
        Camera(view, out var forward, out var right, out var up, out var half);
        Parallel.For(0, height, y =>
        {
            for (var x = 0; x < width; x++)
            {
                var sum = Vector3.Zero;
                for (var s = 0; s < samples * samples; s++)
                {
                    var px = (x + (s % samples + 0.5f) / samples) / width * 2f - 1f;
                    var py = 1f - (y + (s / samples + 0.5f) / samples) / height * 2f;
                    var d = Vector3.Normalize(forward + right * (px * half * width / height) + up * (py * half));
                    sum += Vector3.Clamp(Pixel(eye, d, mode), Vector3.Zero, Vector3.One);
                }
                sum /= samples * samples;
                for (var k = 0; k < 3; k++) pixels[(y * width + x) * 3 + k] = (byte)MathF.Round(sum[k] * 255f);
            }
        });
        return pixels;
    }

    // What a pixel of a view shows, in words: the piece, its chart and the light it reads there.
    public string Pick(in BakePreviewView view, int width, int height, int x, int y)
    {
        Camera(view, out var forward, out var right, out var up, out var half);
        var d = Vector3.Normalize(forward + right * (((x + 0.5f) / width * 2f - 1f) * half * width / height) + up * ((1f - (y + 0.5f) / height * 2f) * half));
        if (!_all.Closest(view.Eye, d, 2000f, out var h)) return "sky";
        var p = view.Eye + d * h.Distance;
        var text = FormattableString.Invariant($"{_scene.Instances[_scene.TriangleInstance[h.Triangle]].Name} triangle {h.Triangle} at {p.X:0.00} {p.Y:0.00} {p.Z:0.00}{(h.Front ? "" : " (its back)")}");
        if (_light == null) return text;
        var number = _light.Charts.TriangleChart[h.Triangle];
        if (number < 0) return text + ", lit by probes";
        var chart = _light.Charts.Charts[number];
        var at = _light.Charts.AtlasCoordinate(chart, p);
        _light.Sample(at, out var light, out var mask);
        return text + FormattableString.Invariant($", chart {number} axis {(chart.Negative ? "-" : "+")}{"XYZ"[chart.Axis]} level {chart.Level} {chart.Width}x{chart.Height}, texel {at.X - chart.X:0.00} {at.Y - chart.Y:0.00}, light {light.X:0.000} {light.Y:0.000} {light.Z:0.000}, lamps {mask.X:0.00} {mask.Y:0.00} {mask.Z:0.00} {mask.W:0.00}");
    }

    // ---- one place, without a camera or the air before it (LevelBakeCompare) ----

    // A triangle at a point of it, as the game draws it.
    public Vector3 Surface(int triangle, Vector3 p)
    {
        int i0 = _scene.Index[triangle * 3], i1 = _scene.Index[triangle * 3 + 1], i2 = _scene.Index[triangle * 3 + 2];
        Weights(_scene.Position[i0], _scene.Position[i1], _scene.Position[i2], p, out var u, out var v);
        return Lit(triangle, p, p, u, v, BakePreviewMode.Full);
    }

    // Something that moves (a figure's colour), its middle at p, on the side that faces n.
    public Vector3 Mover(Vector3 p, Vector3 n) => ShadeFigure(p, p, n, p, BakePreviewMode.Full);

    // Whether a place on a triangle lies in other geometry: half of what it looks at are backs.
    public bool IsInside(int triangle, Vector3 p)
    {
        Vector3 a = _scene.Position[_scene.Index[triangle * 3]], b = _scene.Position[_scene.Index[triangle * 3 + 1]], c = _scene.Position[_scene.Index[triangle * 3 + 2]];
        var n = Vector3.Cross(b - a, c - a);
        if (n.LengthSquared() < 1e-16f) return true;
        n = Vector3.Normalize(n);
        LightBaker.Frame(n, out var s, out var t);
        var back = 0;
        foreach (var d in s_look)
            if (_casters.Closest(p + n * 0.004f, s * d.X + t * d.Y + n * d.Z, 2000f, out var hit) && !hit.Front) back++;
        return back * 2 >= s_look.Length;
    }

    private static readonly Vector3[] s_look = LightBaker.Hemisphere(16);

    private static void Weights(Vector3 a, Vector3 b, Vector3 c, Vector3 p, out float u, out float v)
    {
        Vector3 e1 = b - a, e2 = c - a, w = p - a;
        float d11 = Vector3.Dot(e1, e1), d12 = Vector3.Dot(e1, e2), d22 = Vector3.Dot(e2, e2), w1 = Vector3.Dot(w, e1), w2 = Vector3.Dot(w, e2);
        var area = d11 * d22 - d12 * d12;
        u = v = 1f / 3f;
        if (area <= 1e-18f) return;
        u = Math.Clamp((d22 * w1 - d12 * w2) / area, 0f, 1f);
        v = Math.Clamp((d11 * w2 - d12 * w1) / area, 0f, 1f - u);
    }

    private static void Camera(in BakePreviewView view, out Vector3 forward, out Vector3 right, out Vector3 up, out float half)
    {
        float yaw = view.Yaw * MathF.PI / 180f, pitch = view.Pitch * MathF.PI / 180f;
        forward = new Vector3(-MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), -MathF.Cos(yaw) * MathF.Cos(pitch));
        right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        up = Vector3.Cross(right, forward);
        half = MathF.Tan(view.Fov * MathF.PI / 360f);
    }

    private Vector3 Pixel(Vector3 eye, Vector3 d, BakePreviewMode mode)
    {
        var hit = _all.Closest(eye, d, 2000f, out var h);
        var far = hit ? h.Distance : 2000f;
        if (Figure(eye, d, ref far, out var figureNormal, out var figureMiddle))
            return ShadeFigure(eye, eye + d * far, figureNormal, figureMiddle, mode);
        if (!hit) return mode == BakePreviewMode.Light ? new Vector3(0.35f) : Sky(d);

        return Lit(h.Triangle, eye + d * h.Distance, eye, h.U, h.V, mode);
    }

    // Triangle t at a point of it (its corners' weights 1 - u - v, u, v), seen from eye.
    private Vector3 Lit(int t, Vector3 p, Vector3 eye, float u, float v, BakePreviewMode mode)
    {
        int i0 = _scene.Index[t * 3], i1 = _scene.Index[t * 3 + 1], i2 = _scene.Index[t * 3 + 2];
        var w0 = 1f - u - v;
        var n = Vector3.Normalize(_scene.Normal[i0] * w0 + _scene.Normal[i1] * u + _scene.Normal[i2] * v);
        var color = _scene.Color[i0] * w0 + _scene.Color[i1] * u + _scene.Color[i2] * v;
        var emission = _scene.Emission[i0] * w0 + _scene.Emission[i1] * u + _scene.Emission[i2] * v;
        var ambient = Vector3.Lerp(_world.AmbientDown, _world.AmbientUp, n.Y * 0.5f + 0.5f);
        var mask = Vector4.One;
        if (mode != BakePreviewMode.Flat && _light != null)
        {
            var number = _light.Charts.TriangleChart[t];
            if (number >= 0)
                _light.Sample(_light.Charts.AtlasCoordinate(_light.Charts.Charts[number], p), out ambient, out mask);
            else
            {
                Span<Vector3> cube = stackalloc Vector3[6];
                if (_light.SampleCube(p + n * 0.1f, cube, out mask)) ambient = BakedLight.CubeLight(cube, n);
            }
        }
        if (mode == BakePreviewMode.Light) return Vector3.Min(ambient, Vector3.One);
        return Finish(Shade(p, n, color, ambient, mask, mode, emission), p, eye, emission);
    }

    private Vector3 Shade(Vector3 p, Vector3 n, Vector3 color, Vector3 ambient, Vector4 mask, BakePreviewMode mode, float emission)
    {
        var sun = Math.Clamp(Vector3.Dot(n, _toSun), 0f, 1f);
        if (sun > 0f && _casters.Occluded(p + n * 0.01f, _toSun, 2000f)) sun *= 1f - _world.ShadowStrength;
        // As the game: the shade takes the base partly grey (folded into its light here).
        if (_world.ShadeDesaturation > 0f)
            ambient *= Vector3.Lerp(color, new Vector3(BakeScene.Luma(color)), _world.ShadeDesaturation) / Vector3.Max(color, new Vector3(1e-3f));
        var light = ambient + _world.SunColor * sun;
        for (var l = 0; l < _scene.Lamps.Length; l++)
        {
            var lamp = _scene.Lamps[l];
            var to = lamp.Position - p;
            var x = to.LengthSquared() / (lamp.Radius * lamp.Radius);
            if (x >= 1f) continue;
            var diffuse = Math.Clamp((Vector3.Dot(n, to) / MathF.Max(to.Length(), 1e-3f) + 0.3f) / 1.3f, 0f, 1f);
            var amount = (1f - x) * (1f - x) * diffuse;
            if (mode == BakePreviewMode.Full && _light != null && _light.LampChannel[l] is >= 0 and var channel) amount *= mask[channel];
            light += lamp.Color * amount;
        }
        return Vector3.Lerp(color * light, color * MathF.Max(emission, 1f), Math.Clamp(emission, 0f, 1f));
    }

    private Vector3 Finish(Vector3 rgb, Vector3 p, Vector3 eye, float emission)
    {
        var v = p - eye;
        var distance = v.Length();
        var depth = _world.FogDensity * MathF.Max(distance - _world.FogStart, 0f);
        if (_world.HeightFogDensity > 0f)
        {
            var h0 = MathF.Max(eye.Y - _world.HeightFogBase, -20f);
            var k = _world.HeightFogFalloff * v.Y;
            var f = MathF.Abs(k) > 1e-4f ? (1f - MathF.Exp(-k)) / k : 1f - 0.5f * k;
            depth += _world.HeightFogDensity * MathF.Exp(-_world.HeightFogFalloff * h0) * distance * f;
        }
        var fog = (1f - MathF.Exp(-depth)) * (1f - 0.6f * Math.Clamp(emission, 0f, 1f));
        var s = MathF.Pow(Math.Clamp(Vector3.Dot(v / MathF.Max(distance, 1e-4f), _toSun), 0f, 1f), 8f) * _world.FogSunScatter;
        return Grade(Vector3.Lerp(rgb, Vector3.Lerp(_world.FogColor, Vector3.Min(_world.SunColor, Vector3.One), s), fog));
    }

    private Vector3 Grade(Vector3 rgb)
    {
        rgb *= _world.Tint * _world.Exposure;
        rgb = Vector3.Max((rgb - new Vector3(0.45f)) * _world.Contrast + new Vector3(0.45f), Vector3.Zero);
        var luma = BakeScene.Luma(rgb);
        rgb = Vector3.Max(Vector3.Lerp(new Vector3(luma), rgb, _world.Saturation), Vector3.Zero);
        var tone = _world.ShadowTone / MathF.Max(BakeScene.Luma(_world.ShadowTone), 1e-3f);
        var t = Math.Clamp(1f - luma / 0.6f, 0f, 1f);
        rgb = Vector3.Lerp(rgb, tone * luma, t * t * _world.SplitTone);
        var knee = _world.TonemapKnee;
        if (_world.HueTonemap)
        {
            var m = MathF.Max(rgb.X, MathF.Max(rgb.Y, rgb.Z));
            return m <= knee ? rgb : rgb * (Shoulder(m, knee) / m);
        }
        return new Vector3(Shoulder(rgb.X, knee), Shoulder(rgb.Y, knee), Shoulder(rgb.Z, knee));
    }

    private static float Shoulder(float m, float knee) => m <= knee ? m : knee + (1f - knee) * (1f - MathF.Exp(-(m - knee) / (1f - knee)));

    private Vector3 Sky(Vector3 d)
    {
        var c = d.Y >= 0f ? Vector3.Lerp(_world.SkyHorizon, _world.SkyZenith, MathF.Pow(d.Y, _world.SkyCurve))
            : Vector3.Lerp(_world.SkyHorizon, _world.SkyGround, MathF.Min(-d.Y * 4f, 1f));
        return Grade(c);
    }

    // ---- figures ----

    private bool Figure(Vector3 eye, Vector3 d, ref float far, out Vector3 normal, out Vector3 middle)
    {
        normal = middle = Vector3.Zero;
        var found = false;
        foreach (var feet in Figures)
        {
            found |= Ball(eye, d, feet + new Vector3(0, 1.55f, 0), 0.22f, feet, ref far, ref normal, ref middle);
            for (var k = 0; k < 24; k++)
                found |= Ball(eye, d, feet + new Vector3(0, 0.3f + k * 0.04f, 0), 0.3f - MathF.Abs(k - 14) * 0.004f, feet, ref far, ref normal, ref middle);
        }
        return found;
    }

    private static bool Ball(Vector3 eye, Vector3 d, Vector3 c, float r, Vector3 feet, ref float far, ref Vector3 normal, ref Vector3 middle)
    {
        var o = eye - c;
        var b = Vector3.Dot(o, d);
        var q = b * b - o.LengthSquared() + r * r;
        if (q < 0f) return false;
        var t = -b - MathF.Sqrt(q);
        if (t <= 0.01f || t >= far) return false;
        far = t;
        normal = (o + d * t) / r;
        middle = feet + new Vector3(0, 0.9f, 0);
        return true;
    }

    private Vector3 ShadeFigure(Vector3 eye, Vector3 p, Vector3 n, Vector3 middle, BakePreviewMode mode)
    {
        var ambient = Vector3.Lerp(_world.AmbientDown, _world.AmbientUp, n.Y * 0.5f + 0.5f);
        var mask = Vector4.One;
        if (mode != BakePreviewMode.Flat && _light != null)
        {
            Span<Vector3> cube = stackalloc Vector3[6];
            if (_light.SampleCube(middle, cube, out mask)) ambient = BakedLight.CubeLight(cube, n);
        }
        if (mode == BakePreviewMode.Light) return Vector3.Min(ambient, Vector3.One);
        return Finish(Shade(p, n, new Vector3(0.52f, 0.60f, 0.30f), ambient, mask, mode, 0f), p, eye, 0f);
    }
}
