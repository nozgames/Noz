//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//

using System.Globalization;

namespace NoZ;

// Shortens a number written by a float format ("0.##" and the like) so it fits a width, the way
// Blender shortens a number in a narrow field: fewer decimals (rounded), then the "0" before the
// decimal separator dropped ("0.04" -> ".04"). A value below 1 keeps its first significant
// decimal (never shown as 0 or 1) and integer digits are never dropped: when even the shortest
// form doesn't fit it shows "..." (nothing when even that doesn't), so a field never shows a cut,
// and so wrong, number. Allocates nothing.
public static class NumberText
{
    public const int MaxLength = 48;
    public const string Overflow = "...";

    public interface IMeasure
    {
        float Width(ReadOnlySpan<char> text);
    }

    public readonly struct FontMeasure(Font font, float fontSize) : IMeasure
    {
        public float Width(ReadOnlySpan<char> text) => TextRender.Measure(text, font, fontSize).X;
    }

    private const string DecimalsFormat = "0.###############";

    // Writes into dest (at least MaxLength) the longest shortening of text that fits width and
    // returns its length (0: draw nothing); -1 when text already fits or isn't a number (draw it
    // as it is).
    public static int Fit<TMeasure>(ReadOnlySpan<char> text, float width, Span<char> dest, in TMeasure measure)
        where TMeasure : IMeasure
    {
        if (text.Length == 0 || text.Length > MaxLength || measure.Width(text) <= width)
            return -1;

        var nfi = NumberFormatInfo.CurrentInfo;
        if (!double.TryParse(text, NumberStyles.Float, nfi, out var value) || !double.IsFinite(value))
            return -1;

        var separator = nfi.NumberDecimalSeparator.AsSpan();
        var separatorAt = text.IndexOf(separator);
        var decimals = separatorAt < 0 ? 0 : text.Length - separatorAt - separator.Length;
        decimals = Math.Min(decimals, DecimalsFormat.Length - 2);

        // Below 1 the first significant decimal stays: 0.04 never shows as 0, 0.6 never as 1.
        var minDecimals = 0;
        if (Math.Abs(value) < 1 && separatorAt >= 0)
        {
            var fraction = text[(separatorAt + separator.Length)..];
            var significant = fraction.IndexOfAnyInRange('1', '9');
            minDecimals = significant < 0 ? 0 : Math.Min(significant + 1, decimals);
        }

        Span<char> candidate = stackalloc char[MaxLength];
        for (var d = decimals; d >= minDecimals; d--)
        {
            var format = d == 0 ? "0".AsSpan() : DecimalsFormat.AsSpan(0, 2 + d);
            if (!value.TryFormat(candidate, out var length, format, nfi))
                break;

            if (measure.Width(candidate[..length]) <= width)
                return Copy(candidate[..length], dest);

            length = DropLeadingZero(candidate, length, separator, nfi.NegativeSign.AsSpan());
            if (measure.Width(candidate[..length]) <= width)
                return Copy(candidate[..length], dest);
        }

        return measure.Width(Overflow) <= width ? Copy(Overflow, dest) : 0;
    }

    // "0.04" -> ".04", "-0.04" -> "-.04"; anything else is left as it is.
    private static int DropLeadingZero(Span<char> text, int length, ReadOnlySpan<char> separator, ReadOnlySpan<char> negativeSign)
    {
        var start = text[..length].StartsWith(negativeSign) ? negativeSign.Length : 0;
        if (start >= length || text[start] != '0' || !text[(start + 1)..length].StartsWith(separator))
            return length;

        text[(start + 1)..length].CopyTo(text[start..]);
        return length - 1;
    }

    private static int Copy(ReadOnlySpan<char> text, Span<char> dest)
    {
        text.CopyTo(dest);
        return text.Length;
    }
}
