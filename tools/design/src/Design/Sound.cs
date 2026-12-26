using System.Buffers.Binary;
using System.Globalization;
using static NoZ.Design.Html;

namespace NoZ.Design;

// {{sound <file> ["<words>"]}}: a small player among the words or in a table's cell (site.js plays it). File: under
// design/images, as a picture's.
public sealed record SoundDirective(string Source, string File, string Caption) : Directive(Source)
{
    public override string? Why(DesignData data, string page)
    {
        if (ServedFile.Named(data.Paths, PictureDirective.Address(File)) is not { } named || !Sound.Is(named)) return "a sound is a .wav or .ogg by its path in " + data.Paths.Called(data.Paths.Images);
        var called = $"{data.Paths.Called(data.Paths.Images)}/{File}";
        // One that Git LFS hasn't brought yet is there: it is named, not played.
        return !System.IO.File.Exists(named.Path) ? $"no {called}" : Concepts.IsLfsPointer(named.Path) || Sound.Seconds(named.Path) != null ? null : $"{called} is no sound that can be read";
    }

    // place: what stands around it (a table's row and column), as text: with its words the name a screen reader says.
    public string Player(DesignData data, string place)
    {
        var address = PictureDirective.Address(File);
        var words = Caption.Length > 0 ? " " + E(Caption) : "";
        if (ServedFile.At(data.Paths, address) is not { } file) return $"<span class=\"notpulled\">in Git LFS, not pulled: <code>git lfs pull</code></span>{words}";
        var name = string.Join(", ", new[] { place, Caption }.Where(s => s.Length > 0));
        if (name.Length == 0) name = Path.GetFileNameWithoutExtension(File);
        var length = Sound.Length(Sound.Seconds(file.Path) ?? 0);
        return $"<span class=\"sound\"{Spot("sound/" + File)}><button type=\"button\" class=\"play\" data-src=\"{E(address)}\" data-name=\"{E(name)}, {length}\" aria-label=\"Play {E(name)}, {length}\">{Sound.Look(length)}</button>{words}</span>";
    }
}

public static class Sound
{
    public static string? ContentType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".wav" => "audio/wav",
        ".ogg" => "audio/ogg",
        _ => null,
    };

    public static bool Is(ServedFile file) => file.Type.StartsWith("audio/", StringComparison.Ordinal);

    // In the button: play or stop, the place in it, its length.
    public static string Look(string length) =>
        $"<svg viewBox=\"0 0 12 12\" aria-hidden=\"true\"><path class=\"start\" d=\"M2.5 1v10l8.5-5z\"/><path class=\"stop\" d=\"M2 2h8v8H2z\"/></svg><span class=\"at\"><i></i></span><span class=\"length\">{length}</span>";

    // "0.42 s", "12.5 s", "2:05".
    public static string Length(double seconds) =>
        seconds < 10 ? seconds.ToString("0.00", CultureInfo.InvariantCulture) + " s"
        : seconds < 59.95 ? seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s"
        : $"{(int)Math.Round(seconds) / 60}:{(int)Math.Round(seconds) % 60:00}";

    // How long it lasts, from the file's own head (and an .ogg's end), so that a page of many loads none of them.
    // Null: it is no such sound.
    public static double? Seconds(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var seconds = ContentType(path) == "audio/ogg" ? Ogg(f) : Wav(f);
        return seconds is > 0 and < 1e6 ? seconds : null;
    }

    static double? Wav(FileStream f)
    {
        Span<byte> b = stackalloc byte[16];
        if (f.ReadAtLeast(b[..12], 12, false) < 12 || !b[..4].SequenceEqual("RIFF"u8) || !b[8..12].SequenceEqual("WAVE"u8)) return null;
        uint rate = 0;
        while (f.ReadAtLeast(b[..8], 8, false) == 8)
        {
            var (size, next) = (BinaryPrimitives.ReadUInt32LittleEndian(b[4..]), f.Position);
            // A program that wrote it in one go may not have known its size.
            if (b[..4].SequenceEqual("data"u8)) return rate == 0 ? null : Math.Min(size, f.Length - next) / (double)rate;
            if (b[..4].SequenceEqual("fmt "u8))
            {
                if (size < 16 || f.ReadAtLeast(b, 16, false) < 16) return null;
                rate = BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
            }
            f.Position = next + size + (size & 1);
        }
        return null;
    }

    // Vorbis or Opus: the last page says how many samples there are.
    static double? Ogg(FileStream f)
    {
        var head = new byte[512];
        var n = f.ReadAtLeast(head, head.Length, false);
        var first = head.AsSpan(0, n);
        if (!first.StartsWith("OggS"u8)) return null;
        double rate, skipped = 0;
        if (first.IndexOf("\u0001vorbis"u8) is >= 0 and var v && v + 16 <= n) rate = BinaryPrimitives.ReadUInt32LittleEndian(first[(v + 12)..]);
        else if (first.IndexOf("OpusHead"u8) is >= 0 and var o && o + 12 <= n) (rate, skipped) = (48000, BinaryPrimitives.ReadUInt16LittleEndian(first[(o + 10)..]));
        else return null;
        // No page is longer than this.
        var end = new byte[Math.Min(f.Length, 65536)];
        f.Position = f.Length - end.Length;
        f.ReadExactly(end);
        var last = end.AsSpan().LastIndexOf("OggS"u8);
        return rate == 0 || last < 0 || last + 14 > end.Length ? null : (BinaryPrimitives.ReadInt64LittleEndian(end.AsSpan(last + 6)) - skipped) / rate;
    }
}
