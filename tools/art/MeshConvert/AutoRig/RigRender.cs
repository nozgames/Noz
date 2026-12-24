//
//  Pictures of a rigged mesh made for an agent to read: orthographic, the same framing from run
//  to run, bones drawn through the surface, joint names on request.
//
//    views     whole body, fitted to what is drawn: front, back, left, right, threequarter,
//              threequarter_back, top. Close-ups, placed from the joints so they frame the same
//              part on any character: hand_l/r, hand_l/r_back, armpit_l/r, armpit_l/r_back,
//              crotch, crotch_back, ear_l/r, ear_l/r_back, face, head_left, foot_l/r, neck,
//              and joint:<Bone>[:front|back|left|right|top] for any bone;
//    modes     plain (clay), weights (each vertex its bones' colours mixed by weight),
//              bone:<Name> (one bone's weight, black to white), stretch (a per-vertex ratio:
//              blue squashed, grey unchanged, red stretched);
//    sheets    tiles with captions.
//
//  A software rasteriser of its own (depth buffer, flat shading, both faces): no GPU, no window.
//

using System.Globalization;
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace MeshConvert.AutoRig;

public sealed class View
{
    public string Name = "";
    public Vector3 Back = Vector3.UnitZ;    // toward the camera
    public Vector3 Up = Vector3.UnitY;
    public Vector3? Centre;                 // null: fitted to the mesh
    public float Radius;                    // half the shorter side, in metres
}

public sealed class ShotOptions
{
    public int Width = 640, Height = 800;
    public string Mode = "plain";
    public Vector3[]? Positions;            // posed vertices (welded); null: rest
    public Vector3[]? Heads, Tails;         // posed bones; null: rest
    public float[]? Scalar;                 // stretch mode: a ratio per welded vertex
    public Vector3[]? Colour;               // plain mode: a colour per welded vertex
    public Vector3[]? TriColour;            // a colour per triangle (Render.TriangleColours), over any other
    public bool Bones = true;
    public string Labels = "none";          // none | main | all
    public bool Wire;
    public string Caption = "";             // lines split at \n
    public int CaptionScale;                // 0: the usual 2
    public List<(int A, int B)>? MarkEdges; // edges (welded vertices) drawn in red over the surface
    public List<(Vector3 At, float Pixels)>? Rings;
}

public sealed class Canvas
{
    public readonly int W, H;
    public readonly Rgba32[] Pixels;
    public float[]? Depth;

    public Canvas(int w, int h, Rgba32 fill)
    {
        W = w; H = h;
        Pixels = new Rgba32[w * h];
        Array.Fill(Pixels, fill);
    }

    public void Blend(int x, int y, Rgba32 c, float alpha = 1)
    {
        if ((uint)x >= (uint)W || (uint)y >= (uint)H) return;
        ref var p = ref Pixels[y * W + x];
        p = new Rgba32((byte)(p.R + (c.R - p.R) * alpha), (byte)(p.G + (c.G - p.G) * alpha), (byte)(p.B + (c.B - p.B) * alpha), 255);
    }

    public void Disc(float cx, float cy, float radius, Rgba32 c, float alpha = 1)
    {
        for (var y = (int)MathF.Floor(cy - radius); y <= (int)MathF.Ceiling(cy + radius); y++)
            for (var x = (int)MathF.Floor(cx - radius); x <= (int)MathF.Ceiling(cx + radius); x++)
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius) Blend(x, y, c, alpha);
    }

    // A line; with depths (and a depth buffer) the part behind the surface is drawn fainter.
    public void Line(float x0, float y0, float x1, float y1, float width, Rgba32 c, float z0 = float.MaxValue, float z1 = float.MaxValue, float hidden = 0.45f)
    {
        var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0))) + 1;
        for (var k = 0; k <= steps; k++)
        {
            var t = k / (float)steps;
            float x = x0 + (x1 - x0) * t, y = y0 + (y1 - y0) * t;
            var alpha = 1f;
            if (Depth != null && z0 != float.MaxValue)
            {
                int ix = (int)x, iy = (int)y;
                if ((uint)ix < (uint)W && (uint)iy < (uint)H && z0 + (z1 - z0) * t < Depth[iy * W + ix]) alpha = hidden;
            }
            if (width <= 1) Blend((int)x, (int)y, c, alpha);
            else Disc(x, y, width * 0.5f, c, alpha);
        }
    }

    public void Rect(int x, int y, int w, int h, Rgba32 c, float alpha = 1)
    {
        for (var j = y; j < y + h; j++)
            for (var i = x; i < x + w; i++) Blend(i, j, c, alpha);
    }

    public void Blit(Canvas other, int x, int y)
    {
        for (var j = 0; j < other.H; j++)
            for (var i = 0; i < other.W; i++)
                if ((uint)(x + i) < (uint)W && (uint)(y + j) < (uint)H) Pixels[(y + j) * W + x + i] = other.Pixels[j * other.W + i];
    }

    private static readonly Dictionary<char, byte[]> Font = new()
    {
        ['A'] = [14, 17, 17, 31, 17, 17, 17], ['B'] = [30, 17, 17, 30, 17, 17, 30], ['C'] = [14, 17, 16, 16, 16, 17, 14], ['D'] = [30, 17, 17, 17, 17, 17, 30],
        ['E'] = [31, 16, 16, 30, 16, 16, 31], ['F'] = [31, 16, 16, 30, 16, 16, 16], ['G'] = [14, 17, 16, 23, 17, 17, 15], ['H'] = [17, 17, 17, 31, 17, 17, 17],
        ['I'] = [14, 4, 4, 4, 4, 4, 14], ['J'] = [7, 2, 2, 2, 2, 18, 12], ['K'] = [17, 18, 20, 24, 20, 18, 17], ['L'] = [16, 16, 16, 16, 16, 16, 31],
        ['M'] = [17, 27, 21, 21, 17, 17, 17], ['N'] = [17, 25, 21, 19, 17, 17, 17], ['O'] = [14, 17, 17, 17, 17, 17, 14], ['P'] = [30, 17, 17, 30, 16, 16, 16],
        ['Q'] = [14, 17, 17, 17, 21, 18, 13], ['R'] = [30, 17, 17, 30, 20, 18, 17], ['S'] = [15, 16, 16, 14, 1, 1, 30], ['T'] = [31, 4, 4, 4, 4, 4, 4],
        ['U'] = [17, 17, 17, 17, 17, 17, 14], ['V'] = [17, 17, 17, 17, 17, 10, 4], ['W'] = [17, 17, 17, 21, 21, 27, 17], ['X'] = [17, 17, 10, 4, 10, 17, 17],
        ['Y'] = [17, 17, 10, 4, 4, 4, 4], ['Z'] = [31, 1, 2, 4, 8, 16, 31],
        ['0'] = [14, 17, 19, 21, 25, 17, 14], ['1'] = [4, 12, 4, 4, 4, 4, 14], ['2'] = [14, 17, 1, 2, 4, 8, 31], ['3'] = [30, 1, 1, 14, 1, 1, 30],
        ['4'] = [2, 6, 10, 18, 31, 2, 2], ['5'] = [31, 16, 30, 1, 1, 17, 14], ['6'] = [6, 8, 16, 30, 17, 17, 14], ['7'] = [31, 1, 2, 4, 8, 8, 8],
        ['8'] = [14, 17, 17, 14, 17, 17, 14], ['9'] = [14, 17, 17, 15, 1, 2, 12],
        ['.'] = [0, 0, 0, 0, 0, 6, 6], ['-'] = [0, 0, 0, 31, 0, 0, 0], ['_'] = [0, 0, 0, 0, 0, 0, 31], [':'] = [0, 6, 6, 0, 6, 6, 0],
        ['%'] = [25, 26, 2, 4, 8, 11, 19], ['/'] = [1, 2, 2, 4, 8, 8, 16], ['+'] = [0, 4, 4, 31, 4, 4, 0], ['('] = [2, 4, 8, 8, 8, 4, 2],
        [')'] = [8, 4, 2, 2, 2, 4, 8], ['='] = [0, 0, 31, 0, 31, 0, 0], [','] = [0, 0, 0, 0, 6, 4, 8],
    };

    public static int TextWidth(string text, int scale = 1) => text.Length * 6 * scale;

    public void Text(int x, int y, string text, Rgba32 c, int scale = 1, Rgba32? backing = null)
    {
        if (backing is { } b) Rect(x - scale, y - scale, TextWidth(text, scale) + scale, 9 * scale, b, 0.7f);
        foreach (var ch in text.ToUpperInvariant())
        {
            if (Font.TryGetValue(ch, out var rows))
                for (var row = 0; row < 7; row++)
                    for (var col = 0; col < 5; col++)
                        if ((rows[row] >> (4 - col) & 1) != 0) Rect(x + col * scale, y + row * scale, scale, scale, c);
            x += 6 * scale;
        }
    }

    public void Save(string path) => Save(path, 0);

    // `longest`: the picture made smaller to that many pixels on its longest side (0: as drawn),
    // so a model reads it cheaply; a picture already within it is written as drawn.
    public void Save(string path, int longest)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var image = Image.LoadPixelData<Rgba32>(Pixels, W, H);
        if (longest > 0 && Math.Max(W, H) > longest)
        {
            var k = longest / (double)Math.Max(W, H);
            image.Mutate(x => x.Resize(Math.Max(1, (int)Math.Round(W * k)), Math.Max(1, (int)Math.Round(H * k))));
        }
        image.SaveAsPng(path);
    }
}

public static class RigRender
{
    public static readonly Rgba32 Background = new(38, 40, 46);
    public static readonly string[] BodyViews = ["front", "back", "left", "right", "threequarter", "threequarter_back", "top"];
    public static readonly string[] CloseUps =
    [
        "hand_l", "hand_r", "hand_l_back", "hand_r_back", "armpit_l", "armpit_r", "armpit_l_back", "armpit_r_back", "crotch", "crotch_back",
        "ear_l", "ear_r", "ear_l_back", "ear_r_back", "face", "head_left", "foot_l", "foot_r", "neck",
        "shoulder_l", "shoulder_l_back", "shoulder_l_side", "shoulder_l_top", "shoulder_r", "shoulder_r_back",
    ];

    public static Vector3 BoneColour(int bone)
    {
        var hue = bone * 0.618034f % 1f;
        var value = 0.72f + 0.28f * (bone * 7 % 3) / 2f;
        var saturation = 0.55f + 0.35f * (bone * 5 % 4) / 3f;
        var k = hue * 6;
        var c = value * saturation;
        var x = c * (1 - MathF.Abs(k % 2 - 1));
        var (r, g, b) = (int)k switch { 0 => (c, x, 0f), 1 => (x, c, 0f), 2 => (0f, c, x), 3 => (0f, x, c), 4 => (x, 0f, c), _ => (c, 0f, x) };
        var m = value - c;
        return new Vector3(r + m, g + m, b + m);
    }

    // The colour of an edge-length ratio: blue at 0.5, grey at 1, red at 2.
    public static Vector3 StretchColour(float ratio)
    {
        var t = Math.Clamp(MathF.Log2(MathF.Max(ratio, 1e-3f)), -1f, 1f);
        var grey = new Vector3(0.62f);
        return t >= 0 ? Vector3.Lerp(grey, new Vector3(1f, 0.12f, 0.1f), t) : Vector3.Lerp(grey, new Vector3(0.1f, 0.3f, 1f), -t);
    }

    public static View NamedView(Rigged rig, string name, Vector3[]? heads = null, Vector3[]? tails = null)
    {
        heads ??= rig.Head;
        tails ??= rig.Tail;
        var h = rig.Mesh.H;
        Vector3? Head(string bone) => rig.Find(bone) is var b and >= 0 ? heads[b] : null;
        Vector3? Tail(string bone) => rig.Find(bone) is var b and >= 0 ? tails[b] : null;
        static Vector3 N(float x, float y, float z) => Vector3.Normalize(new Vector3(x, y, z));
        View Body(Vector3 back, Vector3? up = null) => new() { Name = name, Back = back, Up = up ?? Vector3.UnitY };
        View Close(Vector3? centre, float radius, Vector3 back) =>
            centre is { } c ? new View { Name = name, Centre = c, Radius = radius, Back = back } : throw new ArgumentException($"view {name}: this rig lacks the bones it is placed from");
        switch (name)
        {
            case "front": return Body(Vector3.UnitZ);
            case "back": return Body(-Vector3.UnitZ);
            case "left": return Body(Vector3.UnitX);
            case "right": return Body(-Vector3.UnitX);
            case "threequarter": return Body(N(0.6f, 0.18f, 0.8f));
            case "threequarter_back": return Body(N(-0.6f, 0.18f, -0.8f));
            case "top": return Body(Vector3.UnitY, -Vector3.UnitZ);
            case "crotch": return Close((Head("LeftUpLeg") + Head("RightUpLeg")) * 0.5f - Vector3.UnitY * 0.04f * h, 0.17f * h, N(0, -0.3f, 1));
            case "crotch_back": return Close((Head("LeftUpLeg") + Head("RightUpLeg")) * 0.5f - Vector3.UnitY * 0.04f * h, 0.17f * h, N(0, -0.3f, -1));
            case "face": return Close((Head("Head") + Tail("Head")) * 0.5f, 0.2f * h, Vector3.UnitZ);
            case "head_left": return Close((Head("Head") + Tail("Head")) * 0.5f, 0.2f * h, N(1, 0.1f, 0.25f));
            case "neck": return Close(Head("Neck"), 0.16f * h, N(0.5f, 0.1f, 1));
        }
        if (name.StartsWith("joint:", StringComparison.Ordinal))
        {
            var parts = name.Split(':');
            var back = (parts.Length > 2 ? parts[2] : "front") switch
            {
                "front" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "top" => N(0, 1, 0.01f),
                _ => throw new ArgumentException($"view {name}: joint:<Bone>[:front|back|left|right|top]"),
            };
            return Close(Head(parts[1]) ?? throw new ArgumentException($"view {name}: no bone {parts[1]}"), 0.13f * h, back);
        }
        if (name.StartsWith("at:", StringComparison.Ordinal))
        {
            // Any place: at:x,y,z[:front|back|left|right|top|dx,dy,dz (toward the camera)[:radius in metres]]
            const string form = "at:x,y,z[:front|back|left|right|top|dx,dy,dz[:radius]]";
            var parts = name.Split(':');
            Vector3 Triple(string text)
            {
                var xyz = text.Split(',');
                if (xyz.Length != 3) throw new ArgumentException($"view {name}: {form}");
                return new Vector3(float.Parse(xyz[0], CultureInfo.InvariantCulture), float.Parse(xyz[1], CultureInfo.InvariantCulture), float.Parse(xyz[2], CultureInfo.InvariantCulture));
            }
            var place = Triple(parts[1]);
            var back = (parts.Length > 2 ? parts[2] : "front") switch
            {
                "front" => Vector3.UnitZ, "back" => -Vector3.UnitZ, "left" => Vector3.UnitX, "right" => -Vector3.UnitX, "top" => N(0, 1, 0.01f),
                var d when d.Contains(',') && Triple(d).Length() > 1e-4f => Vector3.Normalize(Triple(d)),
                _ => throw new ArgumentException($"view {name}: {form}"),
            };
            return Close(place, parts.Length > 3 ? float.Parse(parts[3], CultureInfo.InvariantCulture) : 0.1f * h, back);
        }
        var variant = name.EndsWith("_back", StringComparison.Ordinal) ? "back" : name.EndsWith("_side", StringComparison.Ordinal) ? "side" : name.EndsWith("_top", StringComparison.Ordinal) ? "top" : "";
        var behind = variant == "back";
        var stem = variant.Length > 0 ? name[..^(variant.Length + 1)] : name;
        if (stem.Length > 2 && stem[^2] == '_' && stem[^1] is 'l' or 'r' && (variant is "" or "back" || stem[..^2] == "shoulder"))
        {
            var side = stem[^1] == 'l' ? "Left" : "Right";
            var sign = stem[^1] == 'l' ? 1f : -1f;
            var z = behind ? -1f : 1f;
            switch (stem[..^2])
            {
                case "shoulder":
                    // Centred on the arm's joint: from the front and the back a little to its own side, from the side, from above.
                    return Close(Head(side + "Arm"), 0.14f * h, variant switch { "side" => N(sign, 0.2f, 0.35f), "top" => N(0.2f * sign, 1, 0.3f), _ => N(0.3f * sign, 0.15f, z) });
                case "hand":
                    // Everything under the hand bone, framed by its bounds.
                    var hand = rig.Find(side + "Hand");
                    if (hand < 0) return Close(null, 0, Vector3.UnitZ);
                    Vector3 lo = heads[hand], hi = heads[hand];
                    for (var b = hand + 1; b < heads.Length; b++)
                    {
                        var up = rig.Bones[b].ParentIndex;
                        while (up > hand) up = rig.Bones[up].ParentIndex;
                        if (up != hand) continue;
                        lo = Vector3.Min(lo, Vector3.Min(heads[b], tails[b]));
                        hi = Vector3.Max(hi, Vector3.Max(heads[b], tails[b]));
                    }
                    return Close((lo + hi) * 0.5f, MathF.Max(0.05f * h, 0.62f * (hi - lo).Length()), N(sign, 0.15f, 0.7f * z));
                case "armpit":
                    return Close(Head(side + "Arm") - Vector3.UnitY * 0.05f * h, 0.15f * h, N(0.25f * sign, -0.15f, z));
                case "foot":
                    var ankle = Head(side + "Foot");
                    var toe = Tail(side + "ToeBase");
                    return Close((ankle + toe) * 0.5f, ankle is { } a && toe is { } e ? MathF.Max(0.06f * h, 0.9f * (e - a).Length()) : 0, N(sign, 0.4f, 0.8f * z));
                case "ear":
                    var root = Head(side + "Ear1");
                    var end = Enumerable.Range(1, 8).Select(k => Tail(side + "Ear" + k)).LastOrDefault(p => p != null);
                    if (root == null)
                    {
                        // No ear bones: the side of the head.
                        var skull = (Head("Head") + Tail("Head")) * 0.5f;
                        return Close(skull + Vector3.UnitX * sign * 0.1f * h, 0.14f * h, N(0.3f * sign, 0.1f, z));
                    }
                    return Close((root + end) * 0.5f, MathF.Max(0.06f * h, 0.8f * (end!.Value - root.Value).Length()), N(0.3f * sign, 0.15f, z));
            }
        }
        throw new ArgumentException($"view {name}: {string.Join(", ", BodyViews)}, {string.Join(", ", CloseUps)}, joint:<Bone>[:front|back|left|right|top], at:x,y,z[:front|back|left|right|top|dx,dy,dz[:radius]]");
    }

    public static Canvas Shot(Rigged rig, View view, ShotOptions o)
    {
        var mesh = rig.Mesh;
        var positions = o.Positions ?? mesh.P;
        var heads = o.Heads ?? rig.Head;
        var tails = o.Tails ?? rig.Tail;
        var canvas = new Canvas(o.Width, o.Height, Background) { Depth = new float[o.Width * o.Height] };
        Array.Fill(canvas.Depth, float.MinValue);
        var back = Vector3.Normalize(view.Back);
        var right = Vector3.Normalize(Vector3.Cross(view.Up, back));
        var up = Vector3.Cross(back, right);
        Vector3 centre;
        float scale;
        if (view.Centre is { } c)
        {
            centre = c;
            scale = MathF.Min(o.Width, o.Height) * 0.5f / view.Radius;
        }
        else
        {
            Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var p in positions)
            {
                var q = new Vector2(Vector3.Dot(p, right), Vector3.Dot(p, up));
                lo = Vector2.Min(lo, q);
                hi = Vector2.Max(hi, q);
            }
            var mid = (lo + hi) * 0.5f;
            centre = right * mid.X + up * mid.Y;
            scale = MathF.Min(o.Width / (hi.X - lo.X), (o.Height - 24) / (hi.Y - lo.Y)) * 0.94f;
        }
        Vector3 Project(Vector3 p)
        {
            var d = p - centre;
            return new Vector3(o.Width * 0.5f + Vector3.Dot(d, right) * scale, o.Height * 0.5f - Vector3.Dot(d, up) * scale, Vector3.Dot(d, back));
        }

        // ---- vertex colours ----
        var colour = new Vector3[positions.Length];
        var single = o.Mode.StartsWith("bone:", StringComparison.Ordinal) ? rig.Need(o.Mode[5..]) : -1;
        for (var v = 0; v < colour.Length; v++)
        {
            switch (o.Mode)
            {
                case "weights":
                    foreach (var (bone, w) in rig.W[v]) colour[v] += BoneColour(bone) * w;
                    if (rig.W[v].Length == 0) colour[v] = new Vector3(1, 0, 1);
                    break;
                case "stretch":
                    colour[v] = StretchColour(o.Scalar != null ? o.Scalar[v] : 1);
                    break;
                default:
                    if (single >= 0)
                    {
                        var w = rig.W[v].Where(x => x.Bone == single).Sum(x => x.W);
                        colour[v] = Vector3.Lerp(new Vector3(0.08f, 0.08f, 0.16f), new Vector3(1f, 0.95f, 0.6f), w);
                    }
                    else colour[v] = o.Colour != null ? o.Colour[v] : rig.Tint != null ? rig.Tint[v] : new Vector3(0.74f, 0.72f, 0.68f);
                    break;
            }
        }

        // ---- the surface ----
        var screen = new Vector3[positions.Length];
        for (var v = 0; v < screen.Length; v++) screen[v] = Project(positions[v]);
        var light = Vector3.Normalize(back + up * 0.45f - right * 0.35f);
        for (var t = 0; t < mesh.Tris.Length; t++)
        {
            var (ia, ib, ic) = mesh.Tris[t];
            Vector3 a = screen[ia], b = screen[ib], cc = screen[ic];
            var area = (b.X - a.X) * (cc.Y - a.Y) - (b.Y - a.Y) * (cc.X - a.X);
            if (MathF.Abs(area) < 1e-6f) continue;
            var normal = Vector3.Cross(positions[ib] - positions[ia], positions[ic] - positions[ia]);
            if (normal.LengthSquared() < 1e-20f) continue;
            normal = Vector3.Normalize(normal);
            var facing = Vector3.Dot(normal, back) >= 0;
            var shade = facing ? 0.38f + 0.62f * MathF.Max(0, Vector3.Dot(normal, light)) : 0.22f + 0.2f * MathF.Max(0, -Vector3.Dot(normal, light));
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, cc.X)))), x1 = Math.Min(o.Width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, cc.X))));
            int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, cc.Y)))), y1 = Math.Min(o.Height - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, cc.Y))));
            for (var y = y0; y <= y1; y++)
                for (var x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    var w0 = ((b.X - px) * (cc.Y - py) - (b.Y - py) * (cc.X - px)) / area;
                    var w1 = ((cc.X - px) * (a.Y - py) - (cc.Y - py) * (a.X - px)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    var z = w0 * a.Z + w1 * b.Z + w2 * cc.Z;
                    var index = y * o.Width + x;
                    if (z <= canvas.Depth[index]) continue;
                    canvas.Depth[index] = z;
                    var rgb = (o.TriColour is { } flat ? flat[t] : colour[ia] * w0 + colour[ib] * w1 + colour[ic] * w2) * shade;
                    canvas.Pixels[index] = new Rgba32(Math.Clamp(rgb.X, 0, 1), Math.Clamp(rgb.Y, 0, 1), Math.Clamp(rgb.Z, 0, 1));
                }
        }
        if (o.Wire)
        {
            var bias = 0.006f * mesh.H;
            var ink = new Rgba32(12, 12, 16);
            var surface = canvas.Depth;
            foreach (var poly in mesh.Faces)
                for (var k = 0; k < poly.Length; k++)
                {
                    Vector3 a = screen[poly[k]], b = screen[poly[(k + 1) % poly.Length]];
                    var steps = (int)MathF.Ceiling(MathF.Max(MathF.Abs(b.X - a.X), MathF.Abs(b.Y - a.Y))) + 1;
                    for (var s = 0; s <= steps; s++)
                    {
                        var p = Vector3.Lerp(a, b, s / (float)steps);
                        int x = (int)p.X, y = (int)p.Y;
                        if ((uint)x < (uint)o.Width && (uint)y < (uint)o.Height && p.Z >= surface[y * o.Width + x] - bias) canvas.Blend(x, y, ink, 0.4f);
                    }
                }
        }

        // ---- bones, through the surface ----
        if (o.Bones)
        {
            var thick = MathF.Max(1.6f, o.Width / 300f);
            for (var b = 0; b < heads.Length; b++)
            {
                Vector3 a = Project(heads[b]), t = Project(tails[b]);
                var tint = rig.Extra[b] ? new Rgba32(255, 150, 40) : rig.Bones[b].Deform ? new Rgba32(250, 250, 250) : new Rgba32(140, 200, 255);
                canvas.Line(a.X, a.Y, t.X, t.Y, thick + 2, new Rgba32(10, 10, 10), a.Z, t.Z, 0.3f);
                canvas.Line(a.X, a.Y, t.X, t.Y, thick, tint, a.Z, t.Z, 0.6f);
            }
            for (var b = 0; b < heads.Length; b++)
            {
                var a = Project(heads[b]);
                canvas.Disc(a.X, a.Y, thick + 1.5f, new Rgba32(10, 10, 10));
                canvas.Disc(a.X, a.Y, thick, new Rgba32(255, 220, 60));
            }
            if (o.Labels != "none")
            {
                var text = o.Width >= 900 ? 2 : 1;
                var taken = new List<(int X, int Y, int W)>();
                for (var b = 0; b < heads.Length; b++)
                {
                    var name = rig.Short[b];
                    if (o.Labels == "main" && (name.Contains("Hand") && name.Length > 9 || name.EndsWith("_End", StringComparison.Ordinal))) continue;
                    var a = Project(heads[b]);
                    if (a.X < 0 || a.Y < 0 || a.X >= o.Width || a.Y >= o.Height) continue;
                    var label = name.Replace("Left", "L.").Replace("Right", "R.").Replace(".Hand", name.Length > 9 ? "." : ".Hand");
                    var width = Canvas.TextWidth(label, text);
                    var x = (int)a.X + 6;
                    if (x + width > o.Width) x = (int)a.X - 6 - width;
                    var y = (int)a.Y - 4 * text;
                    while (taken.Any(t => Math.Abs(t.Y - y) < 9 * text && x < t.X + t.W && t.X < x + width)) y += 9 * text;
                    taken.Add((x, y, width));
                    canvas.Text(x, y, label, new Rgba32(255, 255, 255), text, new Rgba32(0, 0, 0));
                }
            }
        }
        // ---- marks: a ring around a place, an edge drawn over the surface ----
        var mark = new Rgba32(255, 70, 60);
        foreach (var (a, b) in o.MarkEdges ?? [])
        {
            Vector3 p = Project(positions[a]), q = Project(positions[b]);
            canvas.Line(p.X, p.Y, q.X, q.Y, 5, new Rgba32(10, 10, 10));
            canvas.Line(p.X, p.Y, q.X, q.Y, 3, mark);
        }
        foreach (var (at, pixels) in o.Rings ?? [])
        {
            var p = Project(at);
            const int steps = 48;
            for (var k = 0; k < steps; k++)
            {
                float a0 = k * MathF.Tau / steps, a1 = (k + 1) * MathF.Tau / steps;
                if (k % 4 == 3) continue;       // dashed, so the surface under it still reads
                canvas.Line(p.X + MathF.Cos(a0) * pixels, p.Y + MathF.Sin(a0) * pixels, p.X + MathF.Cos(a1) * pixels, p.Y + MathF.Sin(a1) * pixels, 2.5f, mark);
            }
        }
        if (o.Caption.Length > 0)
        {
            var lines = o.Caption.Split('\n');
            var size = o.CaptionScale > 0 ? o.CaptionScale : 2;
            for (var k = 0; k < lines.Length; k++) canvas.Text(8, 8 + k * 10 * size, lines[k], new Rgba32(255, 255, 255), size, new Rgba32(0, 0, 0));
        }
        canvas.Depth = null;
        return canvas;
    }

    // Tiles in rows of `columns`, a title above.
    public static Canvas Sheet(string title, IReadOnlyList<Canvas> tiles, int columns)
    {
        columns = Math.Max(1, Math.Min(columns, tiles.Count));
        var rows = (tiles.Count + columns - 1) / columns;
        int w = tiles.Max(t => t.W), h = tiles.Max(t => t.H);
        const int gap = 6, top = 30;
        var sheet = new Canvas(columns * (w + gap) + gap, top + rows * (h + gap), new Rgba32(18, 18, 22));
        sheet.Text(10, 8, title, new Rgba32(255, 255, 255), 2);
        for (var k = 0; k < tiles.Count; k++) sheet.Blit(tiles[k], gap + k % columns * (w + gap), top + k / columns * (h + gap));
        return sheet;
    }
}
