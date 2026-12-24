//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Players' names as a game can draw them: at most as long as the caller's buffer, each character one its
//  fonts have. Fonts are imported with the plain letters, digits and signs (32 to 126: FontDocument's own
//  default), so an accented letter becomes its plain one, any other letter a "?", and marks, joiners,
//  quotes and control characters go. For wherever a name comes in: typed, from Steam, and off the wire.
//  Allocates nothing.
//

namespace NoZ.Platform.Steam;

public static class SteamNames
{
    public const char Missing = '?';

    // U+00C0..U+017F by its plain letter (one character for one).
    private const string Plain =
        "AAAAAAACEEEEIIIIDNOOOOOxOUUUUYTsaaaaaaaceeeeiiiidnooooo-ouuuuyty" +
        "AaAaAaCcCcCcCcDdDdEeEeEeEeEeGgGgGgGgHhHhIiIiIiIiIiIiJjKkkLlLlLlL" +
        "lLlNnNnNnnNnOoOoOoOoRrRrRrSsSsSsSsTtTtTtUuUuUuUuUuUuWwYyYZzZzZzs";

    // name into into, at most as long as that is; the length written. 0 when nothing of it can be drawn:
    // no name, or only letters the fonts lack.
    public static int Clean(ReadOnlySpan<char> name, Span<char> into)
    {
        var length = 0;
        var drawable = false;
        for (var i = 0; i < name.Length && length < into.Length; i++)
        {
            var c = name[i];
            if (char.IsHighSurrogate(c) && i + 1 < name.Length && char.IsLowSurrogate(name[i + 1]))
                i++;        // one character of two: one "?"
            else if (char.IsWhiteSpace(c))
                c = ' ';
            else if (char.IsControl(c) || c == '"' || IsMark(c))
                continue;
            else if (c >= '\u00C0' && c <= '\u017F')
                c = Plain[c - '\u00C0'];

            if (c == ' ')
            {
                if (length > 0 && into[length - 1] != ' ') into[length++] = ' ';
                continue;
            }
            if (c is > ' ' and <= '~') drawable = true;
            else c = Missing;
            into[length++] = c;
        }
        while (length > 0 && into[length - 1] == ' ') length--;
        return drawable ? length : 0;
    }

    // A Steam account's name; "Player 0042", from the number's end, when nothing of it can be drawn. into:
    // at least 11 long.
    public static int FromSteam(ReadOnlySpan<char> name, ulong steamId, Span<char> into)
    {
        var length = Clean(name, into);
        if (length > 0) return length;
        "Player ".CopyTo(into);
        var last = (int)(steamId % 10000);
        for (var i = 3; i >= 0; i--, last /= 10)
            into[7 + i] = (char)('0' + last % 10);
        return 11;
    }

    // Accents set over the letter before, joiners, selectors, direction marks: nothing of their own.
    private static bool IsMark(char c) =>
        c is >= '\u0300' and <= '\u036F' or >= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u206F'
            or >= '\uFE00' and <= '\uFE0F' or '\uFEFF';
}
