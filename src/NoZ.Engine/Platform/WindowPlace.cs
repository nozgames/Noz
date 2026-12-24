//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Where a window was, to open it there again: the display it was on, its place on that display,
//  its size, and whether it was maximized. An application keeps it between runs
//  (IPlatform.GetWindowPlace when it closes, ApplicationConfig.Place when it opens); the platform
//  puts the window back only where a display is now, else where it would have put it anyway.
//
//  Pixels of the client area, as PlatformConfig's: X and Y are its first pixel from the display's
//  top left corner, Width and Height what is drawn into, as the window is when it is neither
//  maximized nor full screen.
//

namespace NoZ.Platform;

public struct WindowPlace
{
    public string Monitor;      // the display as the system names it (\\.\DISPLAY1 on Windows)
    public int X, Y;
    public int Width, Height;
    public bool Maximized;

    // The window's frame (the whole window, its client area and the border around it) put wholly
    // inside a display's work area: as large as it was if it fits, else as large as the area;
    // where it was if it is inside, else moved in by as little as it takes.
    public static RectInt FitInside(in RectInt frame, in RectInt work)
    {
        var width = Math.Min(frame.Width, work.Width);
        var height = Math.Min(frame.Height, work.Height);
        var x = Math.Clamp(frame.X, work.X, work.Right - width);
        var y = Math.Clamp(frame.Y, work.Y, work.Bottom - height);
        return new RectInt(x, y, width, height);
    }

    // As a line of text, and back: "<monitor> <x> <y> <width> <height> <maximized 0|1>". The
    // monitor's name has no spaces on Windows; a name that does is kept whole up to the numbers.
    public readonly string Write() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Monitor} {X} {Y} {Width} {Height} {(Maximized ? 1 : 0)}");

    public static bool TryRead(string? line, out WindowPlace place)
    {
        place = default;
        if (string.IsNullOrWhiteSpace(line)) return false;

        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6) return false;

        var n = parts.Length;
        var numbers = new int[5];
        for (var i = 0; i < 5; i++)
            if (!int.TryParse(parts[n - 5 + i], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out numbers[i]))
                return false;

        if (numbers[2] <= 0 || numbers[3] <= 0 || numbers[4] is not (0 or 1)) return false;

        place = new WindowPlace
        {
            Monitor = string.Join(' ', parts, 0, n - 5),
            X = numbers[0],
            Y = numbers[1],
            Width = numbers[2],
            Height = numbers[3],
            Maximized = numbers[4] == 1,
        };
        return true;
    }
}
