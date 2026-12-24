//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A KDL v2 value: a string, a number, #true/#false or #null, with an optional type
//  annotation. A number keeps its text: Text is the number in plain decimal digits (underscores
//  and a leading '+' removed, hex/octal/binary converted to decimal, an exponent kept as
//  written) and Literal is how the file wrote it when that differs (0x1F, 1_000), so a document
//  read and written again keeps its numbers byte for byte. #inf, #-inf and #nan are numbers
//  whose Text is "inf", "-inf" and "nan".
//

using System.Globalization;
using System.Numerics;

namespace NoZ;

public enum KdlValueKind
{
    String,
    Number,
    Bool,
    Null,
}

public sealed class KdlValue
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public KdlValueKind Kind { get; init; }
    public string? Type { get; set; }
    public string Text { get; init; } = "";
    public string? Literal { get; init; }
    // A string the writer always quotes (a path), even when it could be written bare.
    public bool Quoted { get; init; }
    public bool Bool { get; init; }
    public string File { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }

    public bool IsString => Kind == KdlValueKind.String;
    public bool IsNumber => Kind == KdlValueKind.Number;
    public bool IsNull => Kind == KdlValueKind.Null;
    public bool IsKeywordNumber => Kind == KdlValueKind.Number && Text is "inf" or "-inf" or "nan";
    public bool IsWholeNumber => Kind == KdlValueKind.Number && !IsKeywordNumber && Text.AsSpan().IndexOfAny('.', 'e', 'E') < 0;

    public static KdlValue FromString(string text) => new() { Kind = KdlValueKind.String, Text = text };
    public static KdlValue FromQuotedString(string text) => new() { Kind = KdlValueKind.String, Text = text, Quoted = true };
    public static KdlValue FromBool(bool value) => new() { Kind = KdlValueKind.Bool, Bool = value, Text = value ? "true" : "false" };
    public static KdlValue Null() => new() { Kind = KdlValueKind.Null, Text = "null" };
    public static KdlValue FromNumber(long value) => new() { Kind = KdlValueKind.Number, Text = value.ToString(Invariant) };
    public static KdlValue FromNumber(double value) => new() { Kind = KdlValueKind.Number, Text = FormatDouble(value) };
    public static KdlValue FromNumber(float value) => new() { Kind = KdlValueKind.Number, Text = FormatFloat(value) };

    // value rounded to at most `decimals` places, written without trailing zeros ("0.5", "-2", "0").
    public static KdlValue FromNumber(double value, int decimals) => new() { Kind = KdlValueKind.Number, Text = FormatRounded(value, decimals) };

    // A number from its KDL text (e.g. "0.25", "0x1F", "1_000"); throws when it is not one.
    public static KdlValue FromNumberText(string text)
    {
        var plain = NormalizeNumber(text) ?? throw new FormatException($"'{text}' is not a KDL number.");
        return new KdlValue { Kind = KdlValueKind.Number, Text = plain, Literal = plain == text ? null : text };
    }

    public bool TryGetDouble(out double value)
    {
        value = 0;
        if (Kind != KdlValueKind.Number) return false;
        switch (Text)
        {
            case "inf": value = double.PositiveInfinity; return true;
            case "-inf": value = double.NegativeInfinity; return true;
            case "nan": value = double.NaN; return true;
        }
        return double.TryParse(Text, NumberStyles.Float, Invariant, out value);
    }

    public bool TryGetFloat(out float value)
    {
        value = 0;
        if (Kind != KdlValueKind.Number) return false;
        switch (Text)
        {
            case "inf": value = float.PositiveInfinity; return true;
            case "-inf": value = float.NegativeInfinity; return true;
            case "nan": value = float.NaN; return true;
        }
        return float.TryParse(Text, NumberStyles.Float, Invariant, out value);
    }

    public bool TryGetLong(out long value)
    {
        value = 0;
        return IsWholeNumber && long.TryParse(Text, NumberStyles.AllowLeadingSign, Invariant, out value);
    }

    public bool TryGetInt(out int value)
    {
        value = 0;
        return IsWholeNumber && int.TryParse(Text, NumberStyles.AllowLeadingSign, Invariant, out value);
    }

    public double AsDouble() => TryGetDouble(out var value) ? value : throw Error($"expected a number, found {Describe()}");
    public float AsFloat() => TryGetFloat(out var value) ? value : throw Error($"expected a number, found {Describe()}");
    public long AsLong() => TryGetLong(out var value) ? value : throw Error($"expected a whole number, found {Describe()}");
    public int AsInt() => TryGetInt(out var value) ? value : throw Error($"expected a whole number, found {Describe()}");
    public bool AsBool() => Kind == KdlValueKind.Bool ? Bool : throw Error($"expected #true or #false, found {Describe()}");
    public string AsString() => Kind == KdlValueKind.String ? Text : throw Error($"expected a string, found {Describe()}");

    public KdlException Error(string message) => new(File, Line, Column, message);

    // How an error names this value: `12`, "text", #true.
    public string Describe() => Kind switch
    {
        KdlValueKind.String => $"\"{Text}\"",
        KdlValueKind.Number => IsKeywordNumber ? "#" + Text : Literal ?? Text,
        KdlValueKind.Bool => Bool ? "#true" : "#false",
        _ => "#null",
    };

    public override string ToString() => Describe();

    // ---- number text ----

    // A KDL number's text as plain decimal (underscores and '+' out, hex/octal/binary as decimal,
    // an exponent kept), or null when the text is not a KDL number, or a hex, octal or binary one far
    // longer than any value.
    public static string? NormalizeNumber(string text)
    {
        const int MaxDigits = 1024;     // of which converting takes the square: a double ends there in binary
        var at = 0;
        var negative = false;
        if (text.Length > 0 && text[0] is '+' or '-')
        {
            negative = text[0] == '-';
            at = 1;
        }
        if (at >= text.Length) return null;

        var radix = text.Length > at + 1 && text[at] == '0' ? text[at + 1] switch { 'x' => 16, 'o' => 8, 'b' => 2, _ => 10 } : 10;
        if (radix != 10)
        {
            var digits = text.AsSpan(at + 2);
            if (digits.Length is 0 or > MaxDigits || digits[0] == '_') return null;
            var value = BigInteger.Zero;
            foreach (var c in digits)
            {
                if (c == '_') continue;
                var digit = c is >= '0' and <= '9' ? c - '0' : c is >= 'a' and <= 'f' ? c - 'a' + 10 : c is >= 'A' and <= 'F' ? c - 'A' + 10 : 99;
                if (digit >= radix) return null;
                value = value * radix + digit;
            }
            return (negative ? -value : value).ToString(Invariant);
        }

        var end = Integer(text, at);
        if (end < 0) return null;
        if (end < text.Length && text[end] == '.')
        {
            end = Integer(text, end + 1);
            if (end < 0) return null;
        }
        if (end < text.Length && text[end] is 'e' or 'E')
        {
            var digitsAt = end + 1 < text.Length && text[end + 1] is '+' or '-' ? end + 2 : end + 1;
            end = Integer(text, digitsAt);
            if (end < 0) return null;
        }
        if (end != text.Length) return null;

        var plain = text.Contains('_') ? text.Replace("_", "") : text;
        return plain[0] == '+' ? plain[1..] : plain;

        // integer := digit (digit | '_')*; the index after it, or -1 when no digit starts it.
        static int Integer(string text, int from)
        {
            if (from >= text.Length || !char.IsAsciiDigit(text[from])) return -1;
            while (from < text.Length && (char.IsAsciiDigit(text[from]) || text[from] == '_')) from++;
            return from;
        }
    }

    // The shortest text that reads back to the same float, in plain decimal (never an exponent).
    public static string FormatFloat(float value)
    {
        if (float.IsNaN(value)) return "nan";
        if (float.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        return value == 0 ? "0" : ExpandExponent(value.ToString("R", Invariant));
    }

    public static string FormatDouble(double value)
    {
        if (double.IsNaN(value)) return "nan";
        if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        return value == 0 ? "0" : ExpandExponent(value.ToString("R", Invariant));
    }

    public static string FormatRounded(double value, int decimals)
    {
        if (!double.IsFinite(value)) return FormatDouble(value);
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        if (rounded == 0) return "0";
        var text = rounded.ToString("F" + decimals, Invariant);
        if (text.Contains('.')) text = text.TrimEnd('0').TrimEnd('.');
        return text == "-0" ? "0" : text;
    }

    // "1.5E-05" -> "0.000015", "1E+20" -> "100000000000000000000".
    private static string ExpandExponent(string text)
    {
        var e = text.IndexOfAny(['e', 'E']);
        if (e < 0) return text;
        var exponent = int.Parse(text.AsSpan(e + 1), NumberStyles.AllowLeadingSign, Invariant);
        var mantissa = text[..e];
        var negative = mantissa.StartsWith('-');
        if (negative) mantissa = mantissa[1..];
        var point = mantissa.IndexOf('.');
        var digits = point < 0 ? mantissa : mantissa.Remove(point, 1);
        var whole = (point < 0 ? mantissa.Length : point) + exponent;
        string result;
        if (whole <= 0)
            result = "0." + new string('0', -whole) + digits;
        else if (whole >= digits.Length)
            result = digits + new string('0', whole - digits.Length);
        else
            result = digits[..whole] + "." + digits[whole..];
        if (result.Contains('.')) result = result.TrimEnd('0').TrimEnd('.');
        return negative ? "-" + result : result;
    }
}
