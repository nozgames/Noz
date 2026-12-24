//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A level's baked light as the game has it (docs/BakedLight.md "What the game does"),
//  part of its Level3D asset:
//
//  - Two RGBA8 textures over the level's own surfaces, read at each vertex's second UV: the light
//    that does not come straight from the sun or a lamp (sky, bounces, glowing surfaces; display
//    values over Scale), and how much of each lamp reaches a texel (a lamp has one of four
//    channels, LampChannel).
//  - A grid of probes over the playable space with the same light on six sides (an ambient cube)
//    and the same four lamp channels, for everything that is drawn and is not the level. Each
//    probe knows how far it sees in 64 directions, so it does not answer for a point behind a
//    wall.
//
//  It takes the place of the environment's two ambient colours. The sun, its shadows and the
//  lamps' own light are still worked out each frame. BakedLight3D holds the one in use.
//

using System.Numerics;

namespace NoZ;

public sealed class LevelBakedLight
{
    public const int DepthSize = 8;         // octahedral, DepthSize^2 distances a probe
    public const int MaxSide = 8192;
    public const int MaxProbes = 1 << 20;

    public int Width, Height;
    public float Scale = 1f;
    public byte[] Light = [];               // RGBA8
    public byte[] Mask = [];
    public sbyte[] LampChannel = [];        // per LevelLight, -1: none (it shines through walls)

    public Vector3 Origin;
    public float Spacing = 1f;
    public int X, Y, Z;
    public bool[] Valid = [];
    public Vector3[] Offset = [];           // from its place on the grid
    public Vector3[] Cube = [];             // six a probe: +X -X +Y -Y +Z -Z, display
    public uint[] ProbeMask = [];
    public byte[] Depth = [];               // of MaxDepth

    public ulong Source;                    // which bake file it came from (the import's; last in the file)

    private nuint _lightTexture, _maskTexture;

    public int ProbeCount => X * Y * Z;
    public float MaxDepth => Spacing * 2.5f;
    public nuint LightTexture => _lightTexture;
    public nuint MaskTexture => _maskTexture;

    // ---- what a game loads ----
    // null: fine. The bake and the import ask the same, so neither makes what the game refuses.

    public static string? TextureProblem(int width, int height) =>
        width is < 1 or > MaxSide || height is < 1 or > MaxSide ? $"a light texture of {width} x {height} (at most {MaxSide} a side)" : null;

    public static string? ProbesProblem(int x, int y, int z, float spacing) =>
        x is < 2 or > 1024 || y is < 2 or > 1024 || z is < 2 or > 1024 || (long)x * y * z > MaxProbes || !(spacing > 0f)
            ? $"{x} x {y} x {z} probes (at most {MaxProbes:n0} in all)" : null;

    // ---- file ----

    public void Write(BinaryWriter w)
    {
        w.Write(Width);
        w.Write(Height);
        w.Write(Scale);
        w.Write(0f);        // reserved: the baked vertex AO's share (`crease`) until 2026-12-21; kept so the format stays the same
        w.Write(Light);
        w.Write(Mask);
        w.Write(LampChannel.Length);
        foreach (var c in LampChannel) w.Write(c);
        w.Write(Origin.X);
        w.Write(Origin.Y);
        w.Write(Origin.Z);
        w.Write(Spacing);
        w.Write(X);
        w.Write(Y);
        w.Write(Z);
        foreach (var v in Valid) w.Write(v);
        foreach (var o in Offset)
            for (var k = 0; k < 3; k++) w.Write((short)MathF.Round(o[k] * 1000f));
        foreach (var c in Cube)
            for (var k = 0; k < 3; k++) w.Write((Half)c[k]);
        foreach (var m in ProbeMask) w.Write(m);
        w.Write(Depth);
        w.Write(Source);
    }

    public static LevelBakedLight Read(BinaryReader r)
    {
        var b = new LevelBakedLight { Width = r.ReadInt32(), Height = r.ReadInt32(), Scale = r.ReadSingle() };
        r.ReadSingle();     // reserved (Write)
        if (TextureProblem(b.Width, b.Height) != null || !(b.Scale > 0f))
            throw new InvalidDataException($"Invalid baked light texture {b.Width} x {b.Height}, scale {b.Scale}.");
        b.Light = Bytes(r, b.Width * b.Height * 4);
        b.Mask = Bytes(r, b.Width * b.Height * 4);
        var lamps = r.ReadInt32();
        if (lamps is < 0 or > LevelLight.MaxPerLevel) throw new InvalidDataException($"Invalid baked light lamp count {lamps}.");
        b.LampChannel = new sbyte[lamps];
        for (var i = 0; i < lamps; i++)
        {
            b.LampChannel[i] = r.ReadSByte();
            if (b.LampChannel[i] is < -1 or > 3) throw new InvalidDataException($"Invalid baked light lamp channel {b.LampChannel[i]}.");
        }
        b.Origin = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        b.Spacing = r.ReadSingle();
        b.X = r.ReadInt32();
        b.Y = r.ReadInt32();
        b.Z = r.ReadInt32();
        if (ProbesProblem(b.X, b.Y, b.Z, b.Spacing) is { } problem)
            throw new InvalidDataException($"Invalid baked light: {problem}.");
        var count = b.ProbeCount;
        b.Valid = new bool[count];
        for (var i = 0; i < count; i++) b.Valid[i] = r.ReadByte() != 0;
        b.Offset = new Vector3[count];
        for (var i = 0; i < count; i++) b.Offset[i] = new Vector3(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()) / 1000f;
        b.Cube = new Vector3[count * 6];
        for (var i = 0; i < b.Cube.Length; i++) b.Cube[i] = new Vector3((float)r.ReadHalf(), (float)r.ReadHalf(), (float)r.ReadHalf());
        b.ProbeMask = new uint[count];
        for (var i = 0; i < count; i++) b.ProbeMask[i] = r.ReadUInt32();
        b.Depth = Bytes(r, count * DepthSize * DepthSize);
        b.Source = r.ReadUInt64();
        return b;
    }

    private static byte[] Bytes(BinaryReader r, int count)
    {
        var bytes = r.ReadBytes(count);
        return bytes.Length == count ? bytes : throw new InvalidDataException("The baked light is cut short.");
    }

    // ---- textures (with the level's render mesh) ----

    public void CreateTextures(string name)
    {
        DestroyTextures();
        _lightTexture = Graphics.Driver.CreateTexture(Width, Height, Light, TextureFormat.RGBA8, TextureFilter.Linear, name: name + ".light");
        _maskTexture = Graphics.Driver.CreateTexture(Width, Height, Mask, TextureFormat.RGBA8, TextureFilter.Linear, name: name + ".lamps");
    }

    public void DestroyTextures()
    {
        if (_lightTexture != nuint.Zero) Graphics.Driver.DestroyTexture(_lightTexture);
        if (_maskTexture != nuint.Zero) Graphics.Driver.DestroyTexture(_maskTexture);
        _lightTexture = _maskTexture = nuint.Zero;
    }

    // ---- probes ----
    // The same reckoning as the bake's own (BakeProbes in the editor's kernel, which the engine
    // doesn't know); a test holds the two together.

    // The light in open air at a point: six sides in display values, and how much of each lamp
    // channel gets there. False: no probe answers.
    public bool Sample(in Vector3 point, Span<Vector3> cube, out Vector4 lamps)
    {
        cube = cube[..6];
        cube.Clear();
        lamps = Vector4.Zero;
        var g = Vector3.Clamp((point - Origin) / Spacing, Vector3.Zero, new Vector3(X - 1.001f, Y - 1.001f, Z - 1.001f));
        if (float.IsNaN(g.X + g.Y + g.Z)) return false;
        int x = (int)g.X, y = (int)g.Y, z = (int)g.Z;
        var f = g - new Vector3(x, y, z);
        var from = Origin + g * Spacing;
        Span<int> index = stackalloc int[8];
        Span<float> weight = stackalloc float[8];
        var total = 0f;
        for (var pass = 0; pass < 2 && total <= 1e-5f; pass++)
        {
            // Second pass: nobody sees it (a point inside something), so whoever is there answers.
            total = 0f;
            for (var c = 0; c < 8; c++)
            {
                int cx = c & 1, cy = c >> 1 & 1, cz = c >> 2;
                var i = ((y + cy) * Z + z + cz) * X + x + cx;
                index[c] = i;
                weight[c] = 0f;
                if (!Valid[i]) continue;
                var w = (cx == 0 ? 1f - f.X : f.X) * (cy == 0 ? 1f - f.Y : f.Y) * (cz == 0 ? 1f - f.Z : f.Z);
                w = MathF.Max(w, 1e-4f);
                if (pass == 0)
                {
                    var to = from - (Origin + new Vector3(x + cx, y + cy, z + cz) * Spacing + Offset[i]);
                    var distance = to.Length();
                    if (distance > 0.05f)
                    {
                        var share = Math.Clamp((Sees(i, to) - distance) / (Spacing * 0.12f) + 1f, 0f, 1f);
                        w *= share * share;
                    }
                }
                weight[c] = w;
                total += w;
            }
        }
        if (total <= 0f) return false;
        for (var c = 0; c < 8; c++)
        {
            if (weight[c] <= 0f) continue;
            var w = weight[c] / total;
            var i = index[c];
            var m = ProbeMask[i];
            lamps += new Vector4(m & 255, m >> 8 & 255, m >> 16 & 255, m >> 24) * (w / 255f);
            for (var a = 0; a < 6; a++) cube[a] += Cube[i * 6 + a] * w;
        }
        return true;
    }

    // How far a probe sees along d: between its cells by 1 / distance, which a flat wall keeps exact.
    private float Sees(int probe, Vector3 d)
    {
        d /= MathF.Abs(d.X) + MathF.Abs(d.Y) + MathF.Abs(d.Z);
        float u = d.X, v = d.Z;
        if (d.Y < 0f)
            (u, v) = ((1f - MathF.Abs(v)) * (u >= 0f ? 1f : -1f), (1f - MathF.Abs(u)) * (v >= 0f ? 1f : -1f));
        var at = (new Vector2(u, v) * 0.5f + new Vector2(0.5f)) * DepthSize - new Vector2(0.5f);
        int x = (int)MathF.Floor(at.X), y = (int)MathF.Floor(at.Y);
        float fx = at.X - x, fy = at.Y - y, near = 0f;
        for (var k = 0; k < 4; k++)
        {
            int cx = x + (k & 1), cy = y + (k >> 1);
            // Over an edge of the square the sphere goes on at the same edge, mirrored.
            if (cx < 0 || cx >= DepthSize) { cx = Math.Clamp(cx, 0, DepthSize - 1); cy = DepthSize - 1 - cy; }
            if (cy < 0 || cy >= DepthSize) { cy = Math.Clamp(cy, 0, DepthSize - 1); cx = DepthSize - 1 - cx; }
            var depth = MathF.Max(Depth[(probe * DepthSize + cy) * DepthSize + cx], 1f) / 255f * MaxDepth;
            near += ((k & 1) == 0 ? 1f - fx : fx) * (k < 2 ? 1f - fy : fy) / depth;
        }
        return 1f / near;
    }
}

// The baked light the lit shaders use this frame: the level's own surfaces from its textures
// (Shapes3D.Level), everything else from its probes (Shapes3D puts what they say at a thing's
// middle in its draw's parameters). Without one, or with Enabled off, the environment's ambient.
public static class BakedLight3D
{
    private static LevelBakedLight? _current;

    public static bool Enabled { get; set; } = true;        // off: as without a bake (comparisons)
    public static bool HasBake => _current != null;
    public static bool Active => Enabled && _current != null && Environment3D.IsActive;
    public static LevelBakedLight? Current => _current;
    // Where the next draws ask the probes in place of their own middle: the eye, for what is held
    // in front of it.
    public static Vector3? SampleAt { get; set; }

    // Characters and what they hold (Shapes3D.Rim) stay readable in the darkest corner: their light
    // levels off at CharacterLight of the open floor's (the environment's ambient_up), keeping its
    // direction, and loses CharacterNeutral of its colour cast, so greens stay green under a lamp.
    public const float DefaultCharacterLight = 0.95f, DefaultCharacterNeutral = 0.4f;
    public static float CharacterLight { get; set; } = DefaultCharacterLight;
    public static float CharacterNeutral { get; set; } = DefaultCharacterNeutral;

    public static void Set(LevelBakedLight? light) => _current = light;

    internal static void Clear() => _current = null;

    // A draw's part of Lit3DParams.
    internal static void Apply(ref Lit3DParams p, in Vector3 middle)
    {
        if (!Active) return;
        Span<Vector3> cube = stackalloc Vector3[6];
        if (!_current!.Sample(SampleAt ?? middle, cube, out var lamps)) return;
        if (p.LightColor.W > 0f) Readable(cube);
        p.ProbeXp = new Vector4(cube[0], 1f);
        p.ProbeXn = new Vector4(cube[1], 0f);
        p.ProbeYp = new Vector4(cube[2], 0f);
        p.ProbeYn = new Vector4(cube[3], 0f);
        p.ProbeZp = new Vector4(cube[4], 0f);
        p.ProbeZn = new Vector4(cube[5], 0f);
        p.ProbeLamps = lamps;
    }

    // What the probes say of a place that is no character: the light from each side (Vfx's lit particles).
    internal static bool TrySample(in Vector3 at, Span<Vector3> cube, out Vector4 lamps)
    {
        lamps = Vector4.One;
        return Active && _current!.Sample(at, cube, out lamps);
    }

    // ... and on a surface there facing normal (a painted decal).
    internal static bool TrySample(in Vector3 at, in Vector3 normal, out Vector3 light, out Vector4 lamps)
    {
        Span<Vector3> cube = stackalloc Vector3[6];
        light = default;
        if (!TrySample(at, cube, out lamps)) return false;
        var n2 = normal * normal;
        light = cube[normal.X < 0f ? 1 : 0] * n2.X + cube[normal.Y < 0f ? 3 : 2] * n2.Y + cube[normal.Z < 0f ? 5 : 4] * n2.Z;
        return true;
    }

    private static void Readable(Span<Vector3> cube)
    {
        var weights = new Vector3(0.2126f, 0.7152f, 0.0722f);
        var mean = 0f;
        foreach (var c in cube) mean += Vector3.Dot(c, weights) / 6f;
        if (mean <= 1e-4f) return;
        var least = CharacterLight * Vector3.Dot(Environment3D.Current.AmbientUp, weights);
        var scale = MathF.Sqrt(MathF.Sqrt(mean * mean * mean * mean + least * least * least * least)) / mean;
        for (var i = 0; i < 6; i++)
            cube[i] = Vector3.Lerp(cube[i], new Vector3(Vector3.Dot(cube[i], weights)), CharacterNeutral) * scale;
    }
}
