//
//  Where a sheet's views lie: the one place that says it, for `concept sheet`, `parts` and `diff`, the judge
//  and the art tool's `look sheet=`. art.cfg, once a game:
//
//      [sheet]                             of every sheet, or [sheet zebra*] of those of a name; the last that fits
//      [sheet zebra/faces]                 of the one in that folder: before any that names none
//      size = 2016x960                     the picture the numbers are of; a larger or smaller one of its shape is scaled
//      pixels = 402                        a metre
//      floor = 850                         the row the soles stand on, from the top
//      front = 250                         the column of each view's middle, where the mesh's x (in a side view its z) is 0;
//      left = 764, 408                     a view of another size: its own pixels a metre, and its own floor after them
//      back = 1261                         a view the sheet has not is left out
//
//  Without it the sheet is as `concept sheet` draws it: front 2.6 m, left 1.52 m, back 2.6 m wide, 3.2 m high,
//  300 pixels a metre (2016 x 960), the floor 0.20 m up; a concept is painted on it at the size the character is
//  to be (a chief 1.30 of the body he is built on).
//

using System.Globalization;
using System.IO.Enumeration;
using NoZ;
using SixLabors.ImageSharp.PixelFormats;

namespace MeshConvert.Concept;

// All in the sheet's pixels; X0 to X1: the columns that are this view's.
public sealed record PlacedView(string Name, float X0, float X1, float Middle, float Px, float Floor);

public sealed class ConceptLayout
{
    public static readonly string[] Names = ["front", "left", "back", "right"];

    public int W = 2016, H = 960;
    public float Scale = 1;
    public IReadOnlyList<PlacedView> Views = [new("front", 0, 780, 390, 300, 900), new("left", 780, 1236, 1008, 300, 900), new("back", 1236, 2016, 1626, 300, 900)];
    public string Section = "";                         // of art.cfg it is from

    // Whether a section's name means this picture: by its name, or by its folder's too, `zebra/faces`.
    private static bool Fits(string pattern, string file)
    {
        var (asked, its) = (pattern.Split('/', '\\'), file.Split('/', '\\'));
        return asked.Length <= its.Length && asked.Zip(its[^asked.Length..]).All(p => FileSystemName.MatchesSimpleExpression(p.First, p.Second));
    }

    // As art.cfg says for a sheet of this name and size; null: it says nothing that fits. file: without its extension.
    public static ConceptLayout? Read(PropertySet art, string file, int w, int h)
    {
        ConceptLayout? found = null;
        foreach (var section in art.GetGroups().OrderBy(s => s.Contains('/') || s.Contains('\\')))
        {
            if (section != "sheet" && !(section.StartsWith("sheet ", StringComparison.Ordinal) && Fits(section[6..].Trim(), file))) continue;
            string Text(string key) => art.GetString(section, key, "").Trim();
            float[] Numbers(string key)
            {
                var o = new List<float>();
                foreach (var word in Text(key).Split([',', 'x'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    o.Add(float.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : throw new ArgumentException($"art.cfg [{section}] {key}: `{word}` is no number"));
                return [.. o];
            }
            var size = Numbers("size");
            if (size.Length is not (0 or 2)) throw new ArgumentException($"art.cfg [{section}] size: width x height, 2016x960");
            var k = size.Length == 2 ? w / size[0] : 1f;
            if (size.Length == 2 && MathF.Abs(size[1] * k - h) > MathF.Max(2f, h * 0.005f)) continue;
            var (px, floor) = (Numbers("pixels"), Numbers("floor"));
            var middles = Names.Select(n => (Name: n, Its: Numbers(n))).Where(v => v.Its.Length > 0).OrderBy(v => v.Its[0]).ToArray();
            if (middles.Length == 0) throw new ArgumentException($"art.cfg [{section}]: no view is placed; front, left, back and right take the column of their middle");
            var placed = new List<PlacedView>();
            for (var i = 0; i < middles.Length; i++)
            {
                var its = middles[i].Its;
                var own = its.Length > 1 ? its[1] : px.Length > 0 ? px[0] : 0;
                var ground = its.Length > 2 ? its[2] : floor.Length > 0 ? floor[0] : 0;
                if (own <= 0 || ground <= 0) throw new ArgumentException($"art.cfg [{section}]: `pixels` (a metre) and `floor` (the row the soles stand on) are needed");
                if (its[0] * k >= w) throw new ArgumentException($"art.cfg [{section}] {middles[i].Name}: column {its[0]:0} is outside a sheet {w} wide; say `size` with the numbers");
                // Half way to its neighbour, and as far on the side where there is none.
                var before = i > 0 ? (its[0] - middles[i - 1].Its[0]) / 2 : (float?)null;
                var after = i < middles.Length - 1 ? (middles[i + 1].Its[0] - its[0]) / 2 : (float?)null;
                placed.Add(new(middles[i].Name, MathF.Max(0, (its[0] - (before ?? after ?? its[0])) * k), MathF.Min(w, (its[0] + (after ?? before ?? w)) * k), its[0] * k, own * k, ground * k));
            }
            found = new ConceptLayout { W = w, H = h, Views = placed, Section = section };
        }
        return found;
    }

    // Of a picture there is, or (no file) of a sheet to be drawn.
    public static ConceptLayout Of(string? file, float scale)
    {
        ConceptLayout? layout = null;
        if (file != null && File.Exists(file))
        {
            var info = SixLabors.ImageSharp.Image.Identify(file);
            layout = Read(Project.Current.Set, System.IO.Path.ChangeExtension(System.IO.Path.GetFullPath(file), null), info.Width, info.Height);
        }
        else if (Project.Current.Set.GetString("sheet", "size", "").Split('x') is [var a, var b] && int.TryParse(a, out var w) && int.TryParse(b, out var h)) layout = Read(Project.Current.Set, "", w, h);
        layout ??= new ConceptLayout();
        layout.Scale = scale;
        return layout;
    }

    // Each view's columns on the sheet.
    public IEnumerable<(string View, int X0, int X1)> Columns() => Views.Select(v => (v.Name, (int)MathF.Round(v.X0), (int)MathF.Round(v.X1)));

    // A pixel of the sheet to his model space: across (his left in the front view, forward in the
    // left view) and up, in metres, the sheet's scale taken off.
    public (float Across, float Up) ToModel(string view, float x, float y)
    {
        var v = Views.First(p => p.Name == view);
        var across = (x - v.Middle) / v.Px / Scale;
        return (view is "front" or "right" ? across : -across, (v.Floor - y) / v.Px / Scale);
    }

    public (Rgb24[] Colour, int[] Part) Draw(ConceptFigure figure, bool light = true)
    {
        var colour = new Rgb24[W * H];
        var part = new int[W * H];
        Array.Fill(colour, ConceptFigure.Background);
        Array.Fill(part, -1);
        foreach (var v in Views)
        {
            int x0 = (int)MathF.Round(v.X0), w = Math.Min((int)MathF.Round(v.X1), W) - x0;
            var (c, p) = figure.Draw(v with { Middle = v.Middle - x0 }, w, H, Scale, light);
            for (var y = 0; y < H; y++)
            {
                Array.Copy(c, y * w, colour, y * W + x0, w);
                Array.Copy(p, y * w, part, y * W + x0, w);
            }
        }
        return (colour, part);
    }
}
