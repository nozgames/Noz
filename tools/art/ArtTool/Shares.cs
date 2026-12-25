//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look weights=LeftArm: how much of each place hangs on a bone, as a tint on the surface: none grey, a little blue, half
//  green, most yellow, all red. Several bones, each a colour of its own, the stronger the more hangs on it. What a colour
//  says is written in the picture. Rigged as it is now, in a clip, bent, from anywhere, as every look.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public sealed class Shares
{
    public static readonly Param Param = new("weights", ParamKind.List, "how much hangs on a bone, as a tint: grey none, blue a little, green half, red all; several with commas, each a colour of its own");

    private const float Least = 0.005f;                 // a smaller share is none
    private static readonly Vector3 None = new(0.52f, 0.53f, 0.55f);
    private static readonly (float At, Vector3 Ink)[] One = [(0f, new(0.12f, 0.25f, 0.95f)), (0.25f, new(0f, 0.75f, 0.9f)), (0.5f, new(0.1f, 0.8f, 0.15f)), (0.8f, new(1f, 0.85f, 0f)), (0.98f, new(1f, 0.45f, 0f)), (1f, new(0.9f, 0.05f, 0.05f))];
    private static readonly Vector3[] Many = [new(0.95f, 0.08f, 0.05f), new(0.1f, 0.3f, 1f), new(0f, 0.75f, 0.1f), new(1f, 0.75f, 0f), new(0.8f, 0.1f, 0.9f), new(0f, 0.8f, 0.85f)];

    private readonly float[][] _of;                     // of each bone each vertex's share
    private readonly string[] _names;

    public Shares(MeshFile mesh, string name, string[] asked)
    {
        if (asked.Length > Many.Length) throw new ArtException($"weights: {Many.Length} bones at most in one picture, not {asked.Length}");
        if (mesh.Bones.Count == 0) throw new ArtException($"weights: {name} has no bones");
        MeshBone[] bones = [.. asked.Select(a => mesh.Bones.Find(b => b.Name.Equals(a, StringComparison.OrdinalIgnoreCase)) ?? mesh.Bones.Find(b => MeshWhole.LastOf(b.Name).Equals(a, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArtException($"weights: {name} has no bone `{a}`: {Look.Few([.. mesh.Bones.Select(b => MeshWhole.LastOf(b.Name))], 40)}"))];
        _names = [.. bones.Select(b => MeshWhole.LastOf(b.Name))];
        _of = [.. bones.Select(b => Enumerable.Range(0, mesh.Vertices.Count).Select(v => mesh.WeightsOf(v)?.Where(w => w.Bone == b.Name).Sum(w => w.Weight) ?? 0f).ToArray())];
    }

    public string Words => string.Join("\n", _names.Select((n, b) => $"{n} moves {_of[b].Count(w => w >= Least)} vertices, {_of[b].Count(w => w > 0.99f)} of them alone, {_of[b].Count(w => w is >= 0.35f and <= 0.65f)} about half"));

    private Vector3 Ink(int vertex)
    {
        if (_of.Length == 1) return _of[0][vertex] is var w && w >= Least ? Rig.Between(One, w) is var c ? new Vector3(c.X, c.Y, c.Z) : None : None;
        // Never so faint that a little is taken for nothing.
        var (sum, ink) = (0f, Vector3.Zero);
        for (var b = 0; b < _of.Length; b++)
            if (_of[b][vertex] is var share && share >= Least) (sum, ink) = (sum + share, ink + Many[b] * share);
        return sum <= 0f ? None : Vector3.Lerp(None, ink / sum, MathF.Min(0.25f + 0.75f * sum, 1f));
    }

    public List<Surface> Show(List<Surface> surfaces) => [.. surfaces.Select(s =>
    {
        if (s.Corners is not { } corners) return s;
        var vertices = new MeshVertex3D[s.Vertices.Length];
        for (var i = 0; i < vertices.Length; i++)
        {
            ref readonly var v = ref s.Vertices[i];
            vertices[i] = new MeshVertex3D(v.Position, v.Normal, v.Tangent, default, new Vector4((uint)corners[i] < (uint)_of[0].Length ? Ink(corners[i]) : None, 1f));
        }
        return s with { Vertices = vertices, Texture = "", Shares = this };
    })];

    // What the colours say, along the lower edge.
    public static void Write(Shot shot)
    {
        if (shot.Surfaces.FirstOrDefault(s => s.Shares != null)?.Shares is not { } its || shot.Image is not { } image) return;
        (string Says, Vector3 Ink)[] keys = its._of.Length == 1
            ? [($"{its._names[0]}:", new(-1f)), ("none", None), .. new[] { ("1%", 0.01f), ("25%", 0.25f), ("50%", 0.5f), ("80%", 0.8f), ("all", 1f) }.Select(k => (k.Item1, Rig.Between(One, k.Item2) is var c ? new Vector3(c.X, c.Y, c.Z) : None))]
            : [("none", None), .. its._names.Select((n, b) => (n, Many[b]))];
        // A narrow picture has it on several lines.
        var (scale, x, line) = (image.Width >= 900 ? 2 : 1, 4, 0);
        var at = new (int X, int Line)[keys.Length];
        for (var k = 0; k < keys.Length; k++)
        {
            var wide = (keys[k].Ink.X >= 0f ? 11 * scale : 0) + Letters.Width(keys[k].Says, scale);
            if (x > 4 && x + wide > image.Width - 2) (x, line) = (4, line + 1);
            at[k] = (x, line);
            x += wide + 5 * scale;
        }
        var high = (Letters.High + 4) * scale;
        var top = image.Height - high * (line + 1);
        Letters.Fill(image, 0, top, image.Width, high * (line + 1), new Rgba32(20, 20, 24));
        for (var k = 0; k < keys.Length; k++)
        {
            var ((says, ink), left, y) = (keys[k], at[k].X, top + at[k].Line * high);
            if (ink.X >= 0f)
            {
                Letters.Fill(image, left, y + 2 * scale, 9 * scale, Letters.High * scale, new Rgba32(ink.X, ink.Y, ink.Z));
                left += 11 * scale;
            }
            Letters.Draw(image, left, y + 3 * scale, says, scale, new Rgba32(235, 235, 235));
        }
    }
}
