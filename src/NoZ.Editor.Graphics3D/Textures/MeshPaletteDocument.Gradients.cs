//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The gradient layout of a .palette (version 2): the texture is cut into named horizontal
//  gradients of GradientWidth x GradientHeight px (gradient_size: 256 x 8, or 128 x 8 for eight on
//  a row), Columns = Size / GradientWidth side by side and Rows = Size / 8 down, slot = row *
//  Columns + column (row 0 at the top). Each gradient is a ramp of colour stops, dark at the left,
//  light at the right, interpolated in CIE Lab. A stop's position p (0..1) lies GradientInset px
//  in from both ends, so p = 0.5 is the exact centre (u = (column + 0.5) * GradientWidth / Size)
//  and linear filtering at p = 0 or 1 never reaches the next gradient; a row is 8 px tall and v
//  sits at its centre. Slots without a gradient are UnusedColor.
//
//      version 2
//      size 1024
//      gradient_size 256 8
//      filter linear
//
//      // a comment line
//      gradient 36 stone_fortress_grey
//          role fortress stone: the chapter 1 kit and props
//          gloss 0.3                   (left out: 0, matt)
//          stop 0 #454751
//          stop 0.5 #a0a1a6
//          stop 1 #dad9d5
//      gradient 42 metal_gunmetal
//          shine 0.38 0.85 0.45
//          stop 0 #1c1d24
//          ...
//
//  `shine <shine> <metal> <tight>` (0..1 each, optional: none doesn't shine) is how the colour
//  answers light on the meshes that take it (engine Materials3D, Mesh.Shines): how bright a facet
//  turned into the light gets, how much of the metal's own colour the highlight has, how small it
//  is. It is an art setting that belongs to the colour, edited by hand beside it, so it is here and
//  not in a table of the game's numbers. Only slots under Materials3D.MaxSlots can have it. The
//  texture's export carries the lines to the game (WriteChunk); the pixels don't change.
//
//  tools/MeshConvert reads the same text (Palette.cs) and draws the same pixels (it skips `shine`).
//

using System.Globalization;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public sealed partial class MeshPaletteDocument
{
    public const int DefaultGradientWidth = 256;
    public const int GradientHeight = 8;
    public const int GradientInset = 4;
    public static readonly Color32 UnusedColor = new(128, 128, 128);

    public readonly record struct GradientStop(float Position, Color32 Color);
    // A gradient's material (Materials3D), 0..1 each; all zero: none.
    public readonly record struct GradientShine(float Shine, float Metal, float Tight)
    {
        public bool IsNone => Shine <= 0f && Metal <= 0f && Tight <= 0f;
        // As the file keeps them: inside 0..1, three decimals.
        public GradientShine Rounded() => new(Round(Shine), Round(Metal), Round(Tight));
        private static float Round(float v) => float.IsFinite(v) ? (float)Math.Round((double)Math.Clamp(v, 0f, 1f), 3) : 0f;
    }
    // Gloss: the sheen of what is painted with it (0 none .. 1 polished), 1 - it in the texture's alpha;
    // drawn where the project has Shapes3D.Gloss on (lighting3d.hlsli env_gloss).
    public sealed record GradientSlot(int Slot, string Name, string Role, GradientStop[] Stops, GradientShine Shine = default, float Gloss = 0f);

    private List<GradientSlot> _gradients = [];

    public bool IsGradientLayout { get; private set; }
    public int GradientWidth { get; private set; } = DefaultGradientWidth;
    public IReadOnlyList<GradientSlot> Gradients => _gradients;
    public int GradientColumns => Size / GradientWidth;
    public int GradientRows => Size / GradientHeight;
    public int GradientSlotCount => GradientColumns * GradientRows;
    // Goes up with every change to a gradient's shine, undo and reload too: who shows it live
    // (the mesh view, View3D.Shine.cs) reads the lines again.
    public int ShineRevision { get; private set; }

    // A gradient has gloss: the views draw what is painted with this palette with it.
    public bool HasGloss
    {
        get
        {
            foreach (var g in _gradients)
                if (g.Gloss > 0f) return true;
            return false;
        }
    }

    public GradientSlot? GetGradient(int slot)
    {
        foreach (var g in _gradients)
            if (g.Slot == slot) return g;
        return null;
    }

    public GradientSlot? FindGradient(string name)
    {
        foreach (var g in _gradients)
            if (g.Name == name) return g;
        return null;
    }

    public static bool CanShine(int slot) => (uint)slot < Materials3D.MaxSlots;

    // The gradient's shine alone: the pixels stay, so a drag costs nothing. All zero removes it.
    // False: no gradient there, or a slot that can't have one.
    public bool SetShine(int slot, GradientShine shine)
    {
        var i = _gradients.FindIndex(g => g.Slot == slot);
        if (i < 0 || !CanShine(slot)) return false;
        _gradients[i] = _gradients[i] with { Shine = shine.Rounded() };
        ShineRevision++;
        return true;
    }

    // The lines as the engine takes them (Materials3D.Set), and as the exported texture carries
    // them (Texture.Extra); empty when no gradient shines.
    public List<(int Slot, float Shine, float Metal, float Tight)> ShineRows() =>
        [.. _gradients.Where(g => !g.Shine.IsNone && CanShine(g.Slot)).Select(g => (g.Slot, g.Shine.Shine, g.Shine.Metal, g.Shine.Tight))];

    public byte[] ShineChunk() => IsGradientLayout ? Materials3D.WriteChunk(GradientColumns, GradientRows, ShineRows()) : [];

    public int SlotAtCell(int cellIndex)
    {
        var x = cellIndex % GridSize * CellPixelSize;
        var y = cellIndex / GridSize * CellPixelSize;
        return y / GradientHeight * GradientColumns + x / GradientWidth;
    }

    public Rect GetSlotRect(int slot)
    {
        var column = slot % GradientColumns;
        var row = slot / GradientColumns;
        var w = GradientWidth / (float)Size;
        var h = GradientHeight / (float)Size;
        return new Rect(-0.5f + column * w, -0.5f + row * h, w, h);
    }

    public void SetGradient(GradientSlot gradient)
    {
        if ((uint)gradient.Slot >= (uint)GradientSlotCount) throw new ArgumentOutOfRangeException(nameof(gradient));
        _gradients.RemoveAll(g => g.Slot == gradient.Slot);
        _gradients.Add(gradient with { Stops = [.. gradient.Stops.OrderBy(s => s.Position)] });
        _gradients.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        ShineRevision++;
        UpdateGradientCells();
    }

    public void RemoveGradient(int slot)
    {
        _gradients.RemoveAll(g => g.Slot == slot);
        ShineRevision++;
        UpdateGradientCells();
    }

    // The cell colours (8 x 8 px) follow the gradients, so picking and thumbnails see them.
    private void UpdateGradientCells()
    {
        var pixels = CreateGradientPixels();
        for (var y = 0; y < GridSize; y++)
        for (var x = 0; x < GridSize; x++)
            _pixels[y * GridSize + x] = pixels[(y * CellPixelSize + CellPixelSize / 2) * Size + x * CellPixelSize + CellPixelSize / 2] with { A = 255 };
        InvalidatePreview();
    }

    protected override Color32[] CreateTexturePixels() =>
        IsGradientLayout ? CreateGradientPixels() : base.CreateTexturePixels();

    internal Color32[] CreateGradientPixels()
    {
        var pixels = new Color32[Size * Size];
        Array.Fill(pixels, UnusedColor);
        var ramp = new Color32[GradientWidth];
        foreach (var g in _gradients)
        {
            for (var x = 0; x < GradientWidth; x++)
                ramp[x] = SampleGradient(g.Stops, PositionOfTexel(x, GradientWidth)) with { A = GlossAlpha(g.Gloss) };
            var x0 = g.Slot % GradientColumns * GradientWidth;
            var y0 = g.Slot / GradientColumns * GradientHeight;
            for (var y = 0; y < GradientHeight; y++)
                ramp.CopyTo(pixels, (y0 + y) * Size + x0);
        }
        return pixels;
    }

    public static byte GlossAlpha(float gloss) => (byte)(255 - (int)MathF.Round(Math.Clamp(gloss, 0f, 1f) * 255f));

    public static float PositionOfTexel(int x, int width) =>
        Math.Clamp((x + 0.5f - GradientInset) / (width - 2f * GradientInset), 0f, 1f);

    // "gradient_size <width> 8" as its width: 32 to 1024, a power of two. 0: another one.
    public static int ParseGradientWidth(ReadOnlySpan<char> size)
    {
        size = size.Trim();
        var space = size.IndexOf(' ');
        return space > 0 && size[(space + 1)..].Trim().SequenceEqual("8") && int.TryParse(size[..space], NumberStyles.None, CultureInfo.InvariantCulture, out var width) &&
            width is >= 32 and <= 1024 && int.IsPow2(width) ? width : 0;
    }

    // ---- Lab interpolation (the same maths as tools/MeshConvert/Palette.cs) ----

    public static Color32 SampleGradient(GradientStop[] stops, float p)
    {
        if (stops.Length == 0) return UnusedColor;
        if (p <= stops[0].Position || stops.Length == 1) return stops[0].Color;
        if (p >= stops[^1].Position) return stops[^1].Color;
        var i = 1;
        while (stops[i].Position < p) i++;
        var a = stops[i - 1];
        var b = stops[i];
        var t = b.Position > a.Position ? (p - a.Position) / (b.Position - a.Position) : 0f;
        var la = ToLab(a.Color);
        var lb = ToLab(b.Color);
        return FromLab(la + (lb - la) * t);
    }

    private static readonly double[] M = [0.4124, 0.3576, 0.1805, 0.2126, 0.7152, 0.0722, 0.0193, 0.1192, 0.9505];
    private static readonly double[] White = [0.95047, 1.0, 1.08883];
    private static double[]? _inverse;

    private readonly record struct Lab(double L, double A, double B)
    {
        public static Lab operator +(Lab x, Lab y) => new(x.L + y.L, x.A + y.A, x.B + y.B);
        public static Lab operator -(Lab x, Lab y) => new(x.L - y.L, x.A - y.A, x.B - y.B);
        public static Lab operator *(Lab x, double s) => new(x.L * s, x.A * s, x.B * s);
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    private static double ToSrgb(double c)
    {
        c = Math.Clamp(c, 0.0, 1.0);
        return c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
    }

    private static Lab ToLab(Color32 c)
    {
        double r = ToLinear(c.R / 255.0), g = ToLinear(c.G / 255.0), b = ToLinear(c.B / 255.0);
        Span<double> f = stackalloc double[3];
        for (var k = 0; k < 3; k++)
        {
            var v = (M[k * 3] * r + M[k * 3 + 1] * g + M[k * 3 + 2] * b) / White[k];
            f[k] = v > 0.008856 ? Math.Cbrt(v) : 7.787 * v + 16.0 / 116.0;
        }
        return new Lab(116 * f[1] - 16, 500 * (f[0] - f[1]), 200 * (f[1] - f[2]));
    }

    private static void LabToLinear(Lab lab, Span<double> rgb)
    {
        _inverse ??= Invert(M);
        var fy = (lab.L + 16) / 116;
        Span<double> f = [fy + lab.A / 500, fy, fy - lab.B / 200];
        Span<double> xyz = stackalloc double[3];
        for (var k = 0; k < 3; k++)
            xyz[k] = (f[k] > 0.206893 ? f[k] * f[k] * f[k] : (f[k] - 16.0 / 116.0) / 7.787) * White[k];
        for (var k = 0; k < 3; k++)
            rgb[k] = _inverse[k * 3] * xyz[0] + _inverse[k * 3 + 1] * xyz[1] + _inverse[k * 3 + 2] * xyz[2];
    }

    // Lab to sRGB with the chroma reduced (lightness and hue kept) until the colour fits.
    private static Color32 FromLab(Lab lab)
    {
        Span<double> rgb = stackalloc double[3];
        LabToLinear(lab, rgb);
        if (!Inside(rgb))
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 24; i++)
            {
                var mid = (lo + hi) * 0.5;
                LabToLinear(new Lab(lab.L, lab.A * mid, lab.B * mid), rgb);
                if (Inside(rgb)) lo = mid; else hi = mid;
            }
            LabToLinear(new Lab(lab.L, lab.A * lo, lab.B * lo), rgb);
        }
        return new Color32(ToByte(ToSrgb(rgb[0])), ToByte(ToSrgb(rgb[1])), ToByte(ToSrgb(rgb[2])));

        static bool Inside(Span<double> c) =>
            c[0] >= -1e-4 && c[0] <= 1 + 1e-4 && c[1] >= -1e-4 && c[1] <= 1 + 1e-4 && c[2] >= -1e-4 && c[2] <= 1 + 1e-4;
        static byte ToByte(double c) => (byte)Math.Clamp(Math.Round(c * 255), 0, 255);
    }

    private static double[] Invert(double[] m)
    {
        double a = m[0], b = m[1], c = m[2], d = m[3], e = m[4], f = m[5], g = m[6], h = m[7], i = m[8];
        var det = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
        return
        [
            (e * i - f * h) / det, (c * h - b * i) / det, (b * f - c * e) / det,
            (f * g - d * i) / det, (a * i - c * g) / det, (c * d - a * f) / det,
            (d * h - e * g) / det, (b * g - a * h) / det, (a * e - b * d) / det,
        ];
    }

    // ---- text ----

    private void SaveGradients(StreamWriter writer)
    {
        Comments("version");
        writer.WriteLine("version 2");
        Comments("size");
        writer.WriteLine(FormattableString.Invariant($"size {Size}"));
        Comments("gradient_size");
        writer.WriteLine(FormattableString.Invariant($"gradient_size {GradientWidth} {GradientHeight}"));
        Comments("filter");
        writer.WriteLine($"filter {Filter.ToString().ToLowerInvariant()}");
        var comments = _gradientComments;
        foreach (var g in _gradients)
        {
            writer.WriteLine();
            if (comments.TryGetValue(g.Slot, out var lines))
                foreach (var line in lines) writer.WriteLine(line);
            writer.WriteLine(FormattableString.Invariant($"gradient {g.Slot} {g.Name}"));
            if (g.Role.Length > 0) writer.WriteLine($"    role {g.Role}");
            if (!g.Shine.IsNone)
                writer.WriteLine(FormattableString.Invariant($"    shine {g.Shine.Shine:0.###} {g.Shine.Metal:0.###} {g.Shine.Tight:0.###}"));
            if (g.Gloss > 0f) writer.WriteLine(FormattableString.Invariant($"    gloss {g.Gloss:0.###}"));
            foreach (var s in g.Stops)
                writer.WriteLine(FormattableString.Invariant($"    stop {s.Position:0.###} #{s.Color.R:x2}{s.Color.G:x2}{s.Color.B:x2}"));
        }
        if (_headerComments.ContainsKey(TailComments)) writer.WriteLine();
        Comments(TailComments);

        void Comments(string key)
        {
            if (_headerComments.TryGetValue(key, out var lines))
                foreach (var line in lines) writer.WriteLine(line);
        }
    }

    // Comment lines (and the blank lines after them) kept with the gradient that follows them, or
    // with the header's keyword, or the end of the file, so a save keeps every note.
    private Dictionary<int, List<string>> _gradientComments = [];
    private Dictionary<string, List<string>> _headerComments = [];
    private const string TailComments = "";

    // Whether a .palette file has the gradient layout (version 2).
    public static bool IsGradientFile(string path) => IsGradientText(File.ReadAllText(path));

    private static bool IsGradientText(string text)
    {
        foreach (var raw in text.AsSpan().EnumerateLines())
        {
            var line = raw.Trim();
            if (line.IsEmpty || line.StartsWith("//")) continue;
            return line.StartsWith("version") && line[7..].Trim().SequenceEqual("2");
        }
        return false;
    }

    private static MeshPaletteDocument ParseGradients(string text)
    {
        var source = new MeshPaletteDocument { IsGradientLayout = true };
        try
        {
            var size = 1024;
            var width = DefaultGradientWidth;
            var filter = TextureFilter.Linear;
            var gradients = new List<GradientSlot>();
            var pending = new List<string>();
            string? name = null, role = null;
            var shine = default(GradientShine);
            var slot = -1;
            var gloss = 0f;
            var stops = new List<GradientStop>();
            var lineNumber = 0;

            void Flush()
            {
                if (name == null) return;
                if (stops.Count == 0) throw new InvalidDataException($"Gradient '{name}' has no stops.");
                gradients.Add(new GradientSlot(slot, name, role ?? "", [.. stops.OrderBy(s => s.Position)], shine, gloss));
                name = null; role = null; shine = default; gloss = 0f; stops.Clear();
            }

            foreach (var raw in text.Split('\n'))
            {
                lineNumber++;
                var line = raw.Trim();
                if (line.Length == 0)
                {
                    if (pending.Count > 0) pending.Add("");
                    continue;
                }
                if (line.StartsWith("//")) { pending.Add(line); continue; }
                var space = line.IndexOf(' ');
                var key = space < 0 ? line : line[..space];
                var rest = space < 0 ? "" : line[(space + 1)..].Trim();
                var fields = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                switch (key)
                {
                    case "version":
                        if (rest != "2") throw new InvalidDataException("Expected version 2.");
                        break;
                    case "size":
                        size = int.Parse(fields[0], CultureInfo.InvariantCulture);
                        break;
                    case "gradient_size":
                        width = ParseGradientWidth(rest);
                        if (width == 0) throw new InvalidDataException("Expected gradient_size <32..1024, a power of two> 8.");
                        break;
                    case "filter":
                        filter = rest == "point" ? TextureFilter.Point : rest == "linear" ? TextureFilter.Linear
                            : throw new InvalidDataException("Expected point or linear palette filter.");
                        break;
                    case "gradient":
                        Flush();
                        if (fields.Length != 2) throw new InvalidDataException("Expected 'gradient <slot> <name>'.");
                        slot = int.Parse(fields[0], CultureInfo.InvariantCulture);
                        name = fields[1];
                        if (pending.Count > 0) { source._gradientComments[slot] = [.. pending]; pending.Clear(); }
                        break;
                    case "role":
                        if (name == null) throw new InvalidDataException("'role' outside a gradient.");
                        role = rest;
                        break;
                    case "shine":
                        if (name == null) throw new InvalidDataException("'shine' outside a gradient.");
                        if (fields.Length != 3 || !Unit(fields[0], out var s) || !Unit(fields[1], out var m) || !Unit(fields[2], out var t))
                            throw new InvalidDataException($"Gradient '{name}': expected 'shine <shine> <metal> <tight>', 0..1 each.");
                        if (!CanShine(slot)) throw new InvalidDataException($"Gradient '{name}': slot {slot} can't shine, only 0..{Materials3D.MaxSlots - 1}.");
                        shine = new GradientShine(s, m, t);
                        break;
                    case "gloss":
                        if (name == null) throw new InvalidDataException("'gloss' outside a gradient.");
                        if (!float.TryParse(rest, NumberStyles.Float, CultureInfo.InvariantCulture, out gloss) || !(gloss >= 0f && gloss <= 1f))
                            throw new InvalidDataException("Expected 'gloss <0..1>'.");
                        break;
                    case "stop":
                        if (name == null) throw new InvalidDataException("'stop' outside a gradient.");
                        if (fields.Length != 2 || !float.TryParse(fields[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ||
                            p < 0 || p > 1 || !TryParseHex(fields[1], out var color))
                            throw new InvalidDataException("Expected 'stop <0..1> #rrggbb'.");
                        stops.Add(new GradientStop(p, color));
                        break;
                    default:
                        throw new InvalidDataException($"Unknown keyword '{key}'.");
                }

                if (key != "gradient" && key != "role" && key != "shine" && key != "gloss" && key != "stop" && pending.Count > 0)
                {
                    source._headerComments[key] = [.. pending];
                    pending.Clear();
                }
                _ = lineNumber;
            }
            Flush();
            while (pending.Count > 0 && pending[^1].Length == 0) pending.RemoveAt(pending.Count - 1);
            if (pending.Count > 0) source._headerComments[TailComments] = pending;
            if (size < width || size > MaxSize || size % width != 0)
                throw new InvalidDataException($"Palette size must be a multiple of {width} up to {MaxSize}.");
            source.GradientWidth = width;

            source.ResetPixels(size, UnusedColor);
            source.SetFilter(filter);
            var columns = size / width;
            var slots = columns * (size / GradientHeight);
            var names = new HashSet<string>();
            foreach (var g in gradients)
            {
                if ((uint)g.Slot >= (uint)slots) throw new InvalidDataException($"Gradient '{g.Name}': slot {g.Slot} is outside 0..{slots - 1}.");
                if (!names.Add(g.Name)) throw new InvalidDataException($"Duplicate gradient name '{g.Name}'.");
                if (gradients.Count(o => o.Slot == g.Slot) > 1) throw new InvalidDataException($"Duplicate gradient slot {g.Slot}.");
            }
            source._gradients = [.. gradients.OrderBy(g => g.Slot)];
            source.UpdateGradientCells();
            return source;
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException)
        {
            source.Dispose();
            throw new InvalidDataException(ex.Message, ex);
        }
        catch { source.Dispose(); throw; }
    }

    private static bool Unit(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value is >= 0f and <= 1f;

    public static bool TryParseHex(string value, out Color32 color)
    {
        color = default;
        if (value.Length != 7 || value[0] != '#' ||
            !uint.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;
        color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    private void CloneGradients(MeshPaletteDocument native)
    {
        IsGradientLayout = native.IsGradientLayout;
        GradientWidth = native.GradientWidth;
        _gradients = [.. native._gradients];
        ShineRevision++;
        _gradientComments = native._gradientComments.ToDictionary(p => p.Key, p => new List<string>(p.Value));
        _headerComments = native._headerComments.ToDictionary(p => p.Key, p => new List<string>(p.Value));
    }
}
