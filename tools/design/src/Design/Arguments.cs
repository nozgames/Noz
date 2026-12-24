using System.Globalization;

namespace NoZ.Design;

// The options of the command line (Program.cs, Shot.cs).
public static class Arguments
{
    // An option's value, taken out of the list with it; null when it isn't there.
    public static string? Take(List<string> args, string name)
    {
        var i = args.IndexOf(name);
        if (i < 0 || i + 1 >= args.Count) return null;
        var value = args[i + 1];
        args.RemoveRange(i, 2);
        return value;
    }

    // One that is a whole number from 1 to most; problem: why it isn't.
    public static int TakeNumber(List<string> args, string name, int fallback, int most, ref string? problem)
    {
        if (Take(args, name) is not { } text) return fallback;
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 1 && value <= most) return value;
        problem ??= $"{name} is a number from 1 to {most}, not {text}";
        return fallback;
    }
}
