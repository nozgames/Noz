//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The strip under a sheet: the courses of one or more sources over one time axis. The moments shown
//  above are the ticks; bars say when something holds (a foot stands), curves how strong or fast it is.
//

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public static class Timeline
{
    private const int Side = 230, Edge = 12;            // the names' column, the right edge
    private const int BarHigh = 18, Line = 20, PlotHigh = 84, Scale = 2;
    private static readonly Rgba32 Ground = new(0x20, 0x22, 0x25), Ink = new(0xE8, 0xE8, 0xE8), Faint = new(0x55, 0x58, 0x5E), Bad = new(0xFF, 0x30, 0x30);

    // How much of a sheet it takes, about: the words' lines are known only with its width.
    public static int HighOf(IEnumerable<Course> courses, IEnumerable<string> words) =>
        courses.Sum(High) + words.Sum(w => w.Length / 110 + 1) * (Line - 2) + 6;

    public static Image<Rgba32> Draw(IReadOnlyList<(string Name, Course Course, float[] Shown)> rows, int width, IReadOnlyList<string>? words = null)
    {
        width = Math.Max(width, 700);
        var length = MathF.Max(rows.Max(r => r.Course.Length), 1e-3f);
        var most = new Dictionary<string, float>();     // one scale for a unit, over all of them
        foreach (var track in rows.SelectMany(r => r.Course.Tracks)) most[track.Unit] = MathF.Max(most.GetValueOrDefault(track.Unit), MathF.Max(track.Most, track.Scale));

        var lines = (words ?? []).SelectMany(w => Wrap(w, (width - 12) / (Letters.Wide * Scale))).ToList();
        var image = new Image<Rgba32>(width, rows.Sum(r => High(r.Course)) + lines.Count * (Line - 2) + (lines.Count > 0 ? 6 : 0), Ground);
        var top = 0;
        foreach (var (name, course, shown) in rows)
        {
            int X(float time) => Side + (int)(time / length * (width - Side - Edge));
            var high = High(course);
            var y = top + 2;
            Letters.Draw(image, 6, y + 2, Fit(FormattableString.Invariant($"{name}{(name.Length > 0 ? " " : "")}{course.Length:0.00} s"), Side - 6), Scale, Ink);
            var free = 0;
            foreach (var time in shown)
            {
                Letters.Fill(image, X(time), y + Line - 3, 1, high - Line, Faint);
                // Close to the one before there is no room for its name: the line alone.
                var half = Letters.Width(course.Call(time), Scale) / 2;
                if (X(time) - half < free) continue;
                free = X(time) + half + 6;
                Text(image, X(time), y + 2, course.Call(time), Ink, width);
            }
            y += Line;
            foreach (var bar in course.Bars)
            {
                Letters.Draw(image, 6, y + 1, Fit(bar.Name, Side - 6), Scale, bar.Ink);
                foreach (var span in bar.Spans)
                {
                    Letters.Fill(image, X(span.From), y + 1, Math.Max(X(span.To) - X(span.From), 2), BarHigh - 4, span.Fault.Length > 0 ? Bad : bar.Ink);
                    if (span.Fault.Length > 0) Text(image, (X(span.From) + X(span.To)) / 2, y + 1, span.Fault, new Rgba32(255, 255, 255), width);
                }
                y += BarHigh;
            }
            if (course.Tracks.Count > 0)
            {
                var line = y;
                foreach (var track in course.Tracks)
                {
                    Letters.Draw(image, 6, line + 2, Fit(FormattableString.Invariant($"{track.Name} {track.Most:0.0}{track.Unit}"), Side - 6), Scale, track.Ink);
                    line += Line;
                    var full = MathF.Max(most[track.Unit], 1e-6f);
                    int Y(int i) => y + PlotHigh - 4 - (int)(track.Values[i] / full * (PlotHigh - 8));
                    for (var i = 1; i < track.Values.Length; i++)
                    {
                        float A(int k) => course.Length * k / (track.Values.Length - 1);
                        Stroke(image, X(A(i - 1)), Y(i - 1), X(A(i)), Y(i), track.Ink, 2);
                    }
                }
                y += Math.Max(PlotHigh, course.Tracks.Count * Line);
            }
            foreach (var (time, mark) in course.Marks)
            {
                Letters.Fill(image, X(time), top + Line, 2, high - Line, Ink);
                Text(image, X(time) + mark.Length * Letters.Wide + 6, top + high - Line + 2, mark, Ink, width);
            }
            Letters.Fill(image, X(course.Length), top, 1, high, Ink);
            top += high;
            Letters.Fill(image, 0, top - 1, width, 1, Faint);
        }
        foreach (var line in lines) Letters.Draw(image, 6, (top += Line - 2) - Line + 6, line, Scale, Ink);
        return image;
    }

    private static IEnumerable<string> Wrap(string text, int most)
    {
        while (text.Length > most)
        {
            var at = text.LastIndexOf(' ', most);
            if (at <= 0) at = most;
            yield return text[..at];
            text = text[at..].TrimStart();
        }
        yield return text;
    }

    private static int High(Course course) =>
        4 + Line + course.Bars.Count * BarHigh + (course.Tracks.Count > 0 ? Math.Max(PlotHigh, course.Tracks.Count * Line) : 0) + (course.Marks.Count > 0 ? Line : 0);

    private static string Fit(string text, int width) => text.Length * Letters.Wide * Scale <= width ? text : text[..(width / (Letters.Wide * Scale))];

    private static void Text(Image<Rgba32> image, int middle, int y, string text, Rgba32 ink, int width)
    {
        var wide = Letters.Width(text, Scale);
        Letters.Draw(image, Math.Clamp(middle - wide / 2, Side, Math.Max(width - wide, Side)), y, text, Scale, ink);
    }

    // A line of so many pixels' thickness.
    public static void Stroke(Image<Rgba32> image, float x0, float y0, float x1, float y1, Rgba32 ink, int thick)
    {
        var steps = (int)Math.Clamp(MathF.Max(MathF.Abs(x1 - x0), MathF.Abs(y1 - y0)), 1f, 8192f);
        for (var i = 0; i <= steps; i++)
        {
            var t = i / (float)steps;
            Letters.Fill(image, (int)(x0 + (x1 - x0) * t) - thick / 2, (int)(y0 + (y1 - y0) * t) - thick / 2, thick, thick, ink);
        }
    }
}
