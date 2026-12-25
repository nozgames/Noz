//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  list what=colours: what a new thing can be coloured with. Every gradient of the game's palettes, dark to light, under the name
//  that a step's `gradient` or `cheek=brow,jaw,nose:skin/0.6` takes.
//

using NoZ.Editor.Graphics3D;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class PaletteSheet
{
    private const int Wide = 192, High = 26, InWords = 40;

    public static bool Means(string what) => what.Equals("colours", StringComparison.OrdinalIgnoreCase) || what.StartsWith("colours:", StringComparison.OrdinalIgnoreCase);

    public static Answer Run(Studio studio, string what, Args args)
    {
        var words = what.Contains(':') ? what[(what.IndexOf(':') + 1)..].Trim() : "*";
        var like = new System.Text.RegularExpressions.Regex($"^{System.Text.RegularExpressions.Regex.Escape(words).Replace("\\*", ".*")}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var answer = new Answer();
        foreach (var name in studio.Game.PaletteNames())
        {
            if (studio.Game.Palette(name) is not { } palette) continue;
            string[] its = [.. palette.Slots.Where(s => like.IsMatch(s.Key)).OrderBy(s => s.Value).Select(s => s.Key)];
            answer.Text += $"{(answer.Text.Length > 0 ? "\n" : "")}{name}: {(its.Length == palette.Slots.Count ? "" : $"{its.Length} of ")}{palette.Slots.Count} gradients{(its.Length is > 0 and <= InWords ? $": {string.Join(", ", its.Select(g => $"{g} {Hex(palette, g, 0f)}..{Hex(palette, g, 1f)}"))}" : "")}";
            if (its.Length == 0) continue;
            var columns = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(its.Length * (High + Sheet.Band) / (float)Wide)), 1, Sheet.Side / Wide);
            var rows = (its.Length + columns - 1) / columns;
            using var image = new Image<Rgba32>(columns * Wide, rows * (High + Sheet.Band), new Rgba32(0x2B, 0x2D, 0x31));
            for (var i = 0; i < its.Length; i++)
            {
                var (x, y) = (i % columns * Wide, i / columns * (High + Sheet.Band));
                Sheet.Label(image, x, y, Wide - 4, its[i]);
                for (var u = 0; u < Wide - 6; u++)
                {
                    var colour = Of(palette, its[i], u / (float)(Wide - 7));
                    for (var v = 0; v < High; v++) image[x + u, y + Sheet.Band - 2 + v] = new Rgba32(colour.R, colour.G, colour.B);
                }
            }
            answer.Pictures.Add(studio.Save(image, "colours", args));
        }
        if (answer.Text.Length == 0) throw new ArtException("no palette is there: *.palette in the game's sources");
        answer.Text += "\ndark to light, tone 0 to 1: `gradient=<name> tone=0.6`";
        return answer;
    }

    private static Color32 Of(MeshPalette palette, string gradient, float tone) =>
        palette.TryGetUv(gradient, tone, out var uv) ? palette.SampleTexel(uv) : default;

    private static string Hex(MeshPalette palette, string gradient, float tone) =>
        Of(palette, gradient, tone) is var c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : "";
}
