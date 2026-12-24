//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A bake's layers (LightBaker) put together into the light the game draws with: one display
//  colour a texel, and six a probe, in place of the environment's two ambient colours. Everything
//  here is a setting of the level's environment block and changes without baking again.
//
//  The game adds light in display values (base * (ambient + sun) + base * lamps), so what a
//  sunlit floor sends back is taken from how it looks, not from the sun's numbers: the linear
//  light of `ambient + sun` less that of `ambient` alone.
//
//  The floor (MinLight) is what keeps an enemy readable in the deepest corner: a smooth maximum,
//  so the light levels off toward it instead of being cut, in the ambient's own hue.
//

using System.Numerics;

namespace NoZ.Editor.Graphics3D;

public struct BakeLook
{
    public Vector3 AmbientUp;       // display: what an open floor gets from the sky
    public Vector3 Sun;             // display: what the sun adds to a floor facing it (colour, intensity and LevelBake's sun level)
    public float SkyStrength;       // bake_sky
    public float BounceStrength;    // bake_bounce: light off other surfaces, from the sun
    public float BounceSaturation;  // bake_bounce_saturation: how much of their colour it carries (1: theirs)
    public float LampStrength;      // bake_lamps: light off other surfaces, from lamps, and glowing surfaces
    public float MinLight;          // bake_min: the darkest it gets, a share of the open floor's

    public static BakeLook Defaults => new()
    {
        AmbientUp = new Vector3(0.6f), Sun = new Vector3(0.6f),
        SkyStrength = 1.2f, BounceStrength = 1.7f, BounceSaturation = 0.8f, LampStrength = 0.4f, MinLight = 0.6f,
    };

    // The colours one layer unit stands for, linear.
    public readonly Vector3 SkyLight => BakeScene.Linear(AmbientUp) * SkyStrength;
    public readonly Vector3 SunLight => (BakeScene.Linear(AmbientUp + Sun) - BakeScene.Linear(AmbientUp)) * BounceStrength;

    public readonly Vector3 Compose(Vector3 sky, Vector3 sun, Vector3 lamp)
    {
        var bounce = sun * SunLight;
        var grey = new Vector3(BakeScene.Luma(bounce));
        bounce = Vector3.Max(grey + (bounce - grey) * BounceSaturation, Vector3.Zero);
        var light = BakeScene.Display(sky * SkyLight + bounce + lamp * LampStrength);
        var floor = AmbientUp * MinLight;
        var floorLuma = BakeScene.Luma(floor);
        if (floorLuma <= 0f) return light;
        // Raised to (l^4 + m^4)^(1/4) by adding the ambient's own colour.
        var luma = BakeScene.Luma(light);
        float l2 = luma * luma, m2 = floorLuma * floorLuma;
        var raised = MathF.Sqrt(MathF.Sqrt(l2 * l2 + m2 * m2));
        return light + floor * ((raised - luma) / floorLuma);
    }
}

// What the game loads: the light texture (RGBA8, display values over Scale; alpha unused), the
// lamps' (RGBA8, a channel each) and the probes' six colours.
public sealed class BakedLight
{
    public required BakeCharts Charts;
    public int Width => Charts.AtlasWidth;
    public int Height => Charts.AtlasHeight;
    public float Scale = 1f;
    public byte[] Light = [];
    public byte[] Mask = [];
    public required BakeProbes Probes;
    public Vector3[] ProbeLight = [];       // six a probe, display
    public int[] LampChannel = [];

    public static BakedLight Make(BakeCharts charts, Vector3[] sky, Vector3[] sun, Vector3[] lamp, uint[] mask, BakeProbes probes, int[] channels, BakeLook look)
    {
        var result = new BakedLight
        {
            Charts = charts, Probes = probes, LampChannel = channels,
            Light = new byte[charts.AtlasWidth * charts.AtlasHeight * 4],
            Mask = new byte[charts.AtlasWidth * charts.AtlasHeight * 4],
            ProbeLight = new Vector3[probes.Count * 6],
        };
        var color = new Vector3[charts.TexelCount];
        Parallel.For(0, (color.Length + 4095) / 4096, b =>
        {
            for (var i = b * 4096; i < Math.Min(color.Length, (b + 1) * 4096); i++)
                if (charts.TexelTriangle[i] >= 0) color[i] = look.Compose(sky[i], sun[i], lamp[i]);
        });
        // The brightest texel sets the range, up to 2 (an open floor is below 1).
        var top = 1f;
        foreach (var c in color) top = MathF.Max(top, MathF.Max(c.X, MathF.Max(c.Y, c.Z)));
        result.Scale = MathF.Min(top, 2f);
        Parallel.ForEach(charts.Charts, chart =>
        {
            for (var y = 0; y < chart.Height; y++)
                for (var x = 0; x < chart.Width; x++)
                {
                    var i = chart.FirstTexel + y * chart.Width + x;
                    var at = ((chart.Y + y) * result.Width + chart.X + x) * 4;
                    for (var k = 0; k < 3; k++)
                        result.Light[at + k] = (byte)Math.Clamp(MathF.Round(color[i][k] / result.Scale * 255f), 0f, 255f);
                    result.Light[at + 3] = 255;
                    for (var k = 0; k < 4; k++) result.Mask[at + k] = (byte)(mask[i] >> (k * 8));
                }
        });
        for (var i = 0; i < result.ProbeLight.Length; i++)
            result.ProbeLight[i] = look.Compose(probes.Sky[i], probes.Sun[i], probes.Lamp[i]);
        return result;
    }

    public static BakedLight Make(BakeResult r, BakeLook look) => Make(r.Charts, r.Sky, r.Sun, r.Lamp, r.Mask, r.Probes, r.LampChannel, look);

    // The light texture at a place in it, as a GPU samples it (bilinear).
    public void Sample(Vector2 at, out Vector3 light, out Vector4 mask)
    {
        light = Vector3.Zero;
        mask = Vector4.Zero;
        float x = at.X - 0.5f, y = at.Y - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        for (var k = 0; k < 4; k++)
        {
            int cx = Math.Clamp(x0 + (k & 1), 0, Width - 1), cy = Math.Clamp(y0 + (k >> 1), 0, Height - 1);
            var w = ((k & 1) == 0 ? 1f - fx : fx) * ((k >> 1) == 0 ? 1f - fy : fy);
            if (w <= 0f) continue;
            var i = (cy * Width + cx) * 4;
            light += new Vector3(Light[i], Light[i + 1], Light[i + 2]) * (w * Scale / 255f);
            mask += new Vector4(Mask[i], Mask[i + 1], Mask[i + 2], Mask[i + 3]) * (w / 255f);
        }
    }

    // The probes' light for something at a point: six colours (+X -X +Y -Y +Z -Z) and the lamps it
    // sees. What the game asks once for each thing it draws.
    public bool SampleCube(Vector3 point, Span<Vector3> cube, out Vector4 mask)
    {
        mask = Vector4.Zero;
        cube.Clear();
        Span<int> index = stackalloc int[8];
        Span<float> weight = stackalloc float[8];
        if (!Probes.Weights(point, index, weight)) return false;
        for (var c = 0; c < 8; c++)
        {
            if (weight[c] <= 0f) continue;
            mask += LightBaker.UnpackMask(Probes.Mask[index[c]]) * weight[c];
            for (var a = 0; a < 6; a++) cube[a] += ProbeLight[index[c] * 6 + a] * weight[c];
        }
        return true;
    }

    public static Vector3 CubeLight(ReadOnlySpan<Vector3> cube, Vector3 n) =>
        cube[n.X < 0f ? 1 : 0] * (n.X * n.X) + cube[n.Y < 0f ? 3 : 2] * (n.Y * n.Y) + cube[n.Z < 0f ? 5 : 4] * (n.Z * n.Z);
}
