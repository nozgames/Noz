//
//  A project's palette (.palette, the editor's MeshPaletteDocument): its gradients by name, with
//  slot and stops. Used to check every gradient the converter picks exists, and for the colours a face
//  shows in the report and the review renders (a gradient's colour at a tone, stops interpolated
//  in CIE Lab).
//

using System.Globalization;

namespace MeshConvert;

public sealed class Palette
{
    public string Name = "palette";
    public int Size = 1024;
    public Dictionary<string, int> Slots = new(StringComparer.Ordinal);
    public Dictionary<string, List<(double Position, Lab Colour)>> Stops = new(StringComparer.Ordinal);

    public static Palette Load(string path)
    {
        var palette = new Palette { Name = Path.GetFileNameWithoutExtension(path) };
        string? current = null;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("//", StringComparison.Ordinal) || line.Length == 0) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts[0] == "size" && parts.Length > 1)
                palette.Size = int.Parse(parts[1], CultureInfo.InvariantCulture);
            else if (parts[0] == "gradient" && parts.Length > 2)
            {
                current = parts[2];
                palette.Slots[current] = int.Parse(parts[1], CultureInfo.InvariantCulture);
                palette.Stops[current] = [];
            }
            else if (parts[0] == "stop" && parts.Length > 2 && current != null)
                palette.Stops[current].Add((double.Parse(parts[1], CultureInfo.InvariantCulture), Colour.HexToLab(parts[2])));
        }
        return palette;
    }

    public bool Contains(string gradient) => Slots.ContainsKey(gradient);

    public Lab ColourAt(string gradient, double tone)
    {
        if (!Stops.TryGetValue(gradient, out var stops) || stops.Count == 0) return new Lab(50, 0, 0);
        if (tone <= stops[0].Position) return stops[0].Colour;
        for (var i = 1; i < stops.Count; i++)
            if (tone <= stops[i].Position)
            {
                var t = (tone - stops[i - 1].Position) / Math.Max(stops[i].Position - stops[i - 1].Position, 1e-9);
                return stops[i - 1].Colour + (stops[i].Colour - stops[i - 1].Colour) * t;
            }
        return stops[^1].Colour;
    }
}
