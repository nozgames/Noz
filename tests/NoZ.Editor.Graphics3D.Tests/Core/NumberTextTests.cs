//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  NumberText.Fit: a number too wide for its field is shortened (fewer decimals, rounded; the
//  leading "0" dropped), below 1 always with its first significant decimal, never with integer
//  digits cut, and "..." when nothing fits (nothing when even that doesn't). Width here is one unit a character.
//

using System.Globalization;
using NoZ;
using Xunit;

namespace NoZ.Editor.Graphics3D.Tests;

public class NumberTextTests
{
    private readonly struct CharMeasure : NumberText.IMeasure
    {
        public float Width(ReadOnlySpan<char> text) => text.Length;
    }

    private static string Fit(string text, float width, CultureInfo? culture = null)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture ?? CultureInfo.InvariantCulture;
        try
        {
            Span<char> dest = stackalloc char[NumberText.MaxLength];
            var length = NumberText.Fit(text, width, dest, new CharMeasure());
            return length < 0 ? text : new string(dest[..length]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("0.04", 4, "0.04")]     // fits: unchanged
    [InlineData("0.04", 3, ".04")]      // the inspector's case: was cut to "0.0"
    [InlineData("0.45", 3, ".45")]      // was cut to "0."
    [InlineData("0.45", 2, ".5")]
    [InlineData("0.075", 4, ".075")]    // precision kept before rounding
    [InlineData("0.075", 3, ".08")]   // rounds as written, half away from zero
    [InlineData("-0.04", 4, "-.04")]
    [InlineData("12.75", 4, "12.8")]
    [InlineData("12.75", 2, "13")]
    [InlineData("1.996", 3, "2")]       // rounding carries into the integer
    [InlineData("0.100", 3, "0.1")]     // trailing zeros of a fixed format go first
    [InlineData("10", 5, "10")]
    public void Shortens(string text, float width, string expected) =>
        Assert.Equal(expected, Fit(text, width));

    [Theory]
    [InlineData("0.004", 3, "...")]
    [InlineData("12345", 4, "...")]     // integer digits are never dropped
    [InlineData("0.04", 2.5f, "")]      // not ".0" or "0", and "..." doesn't fit either: nothing
    [InlineData("-0.5", 2, "")]         // not "-1"
    [InlineData("0.6", 1, "")]          // not "1"
    [InlineData("0.6", 0, "")]
    public void NothingFits(string text, float width, string expected) =>
        Assert.Equal(expected, Fit(text, width));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    public void NotANumberIsLeftAlone(string text) =>
        Assert.Equal(text, Fit(text, 1));

    [Fact]
    public void CommaDecimalSeparator() =>
        Assert.Equal(",04", Fit("0,04", 3, CultureInfo.GetCultureInfo("de-DE")));
}
