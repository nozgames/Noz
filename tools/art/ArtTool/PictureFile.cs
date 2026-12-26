//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  look mesh=0066, look mesh=concept.png: a picture that is there already, one of these calls' by its number, or a file; whole, or a
//  part of it as large as it can be shown; with `at` what lies under a pixel of it (AtPixel.cs).
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace NoZ.Art;

public static class PictureFile
{
    private static readonly string[] Ends = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    public static bool Means(string name) => Ends.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase)) || name.Length == 4 && name.All(char.IsAsciiDigit);

    public static Answer Look(Studio studio, string[] names, Args args)
    {
        var answer = new Answer();
        foreach (var name in names)
        {
            var file = Of(studio, name, args.From);
            if (args.Lines("at") is { Length: > 0 } places)
            {
                answer.Text += (answer.Text.Length > 0 ? "\n" : "") + AtPixel.Said(file, name, places);
                continue;
            }
            using var image = Image.Load<Rgba32>(file);
            var said = $"{studio.Game.Short(file)}: {image.Width} x {image.Height}";
            if (args.Text("close") is { Length: > 0 } close)
            {
                var part = close.Split(',').Select(p => int.TryParse(p, out var n) ? n : -1).ToArray();
                if (part.Length != 4 || part.Any(n => n < 0)) throw new ArtException("close: of a picture's file it is a part of it in pixels, left,top,width,height");
                var its = Rectangle.Intersect(new Rectangle(part[0], part[1], part[2], part[3]), image.Bounds);
                if (its.Width < 2 || its.Height < 2) throw new ArtException($"close: nothing of the picture lies there; it is {said}");
                image.Mutate(i => i.Crop(its));
                said += $", of it {its.X},{its.Y},{its.Width},{its.Height}";
            }
            var scale = MathF.Min(Sheet.Side / (float)Math.Max(image.Width, image.Height), args.Has("close") ? 4f : 1f);
            if (scale != 1f) image.Mutate(i => i.Resize(Math.Max((int)(image.Width * scale), 1), Math.Max((int)(image.Height * scale), 1)));
            answer.Text += (answer.Text.Length > 0 ? "\n" : "") + said;
            answer.Pictures.Add(studio.Save(image, "file", args));
        }
        return answer;
    }

    private static string Of(Studio studio, string name, string from)
    {
        if (name.All(char.IsAsciiDigit))
            return Directory.Exists(Path.Combine(studio.Game.Work, "pictures")) && Directory.EnumerateFiles(Path.Combine(studio.Game.Work, "pictures"), name + "_*.png").FirstOrDefault() is { } own ? own : throw new ArtException($"no picture has the number {name}: the last 400 are kept");
        foreach (var root in new[] { from, studio.Game.Root }) if (Path.GetFullPath(Path.Combine(root, name)) is var file && File.Exists(file)) return file;
        throw new ArtException($"no picture `{name}` in {from} or {studio.Game.Root}");
    }
}
