//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Something that runs in time and can be looked at: a clip on a character, an effect as it plays. A
//  source gives a picture at any time and its course: what is worth seeing in it, and its measures over
//  the time. The rest is the same for all of them: which moments a sheet has (Moments), the sheet
//  itself (Stage), the strip with the time axis under it (Timeline), two in step (Moments.InStep).
//

using SixLabors.ImageSharp.PixelFormats;

namespace NoZ.Art;

public interface ISource
{
    string Name { get; }
    float Yaw { get; }                                  // degrees its front is turned from +Z
    Course Course { get; }
    Moment At(float time, string label);                // seconds
}

// A time worth a picture. The heavier ones are taken first; Always whatever else there is.
public readonly record struct Pick(float Time, string Label, float Weight)
{
    public const float Always = 1000f;
}

// Shown over the time axis. Values: evenly from the start to the end.
public sealed record Track(string Name, Rgba32 Ink, float[] Values, string Unit)
{
    public float Most => Values.Length == 0 ? 0f : Values.Max();
    public float Scale;                                 // drawn as if it went this high at least: little stays little
}

public readonly record struct Span(float From, float To, string Fault = "");       // Fault: drawn red, with this at it

public sealed record Bar(string Name, Rgba32 Ink, Span[] Spans);

public sealed class Course
{
    public float Length;                                // seconds
    public float Rate = 1000f;                          // what a moment is called by: its own frames a second, or milliseconds
    public bool Loop;                                   // its end is its start again
    public List<Pick> Picks = [];
    public List<(float Time, string Name)> Marks = [];  // named in the source: a clip's markers
    public List<Track> Tracks = [];
    public List<Bar> Bars = [];

    public string Call(float time) => FormattableString.Invariant($"{time * Rate:0.#}");
}

public static class Moments
{
    // The moments a sheet of this many pictures shows, in order: the picks, the heaviest first, none
    // nearer another than a share of the length; then the middle of the longest gaps.
    public static Pick[] Choose(Course course, int count)
    {
        if (course.Length <= 0f || count < 2) return [new Pick(0f, "", 0f)];
        var chosen = new List<Pick>();
        var apart = course.Length / (count * 1.8f);
        foreach (var pick in course.Picks.OrderByDescending(p => p.Weight).ThenBy(p => p.Time))
        {
            // At a nameless one, the start or the end: its name goes there.
            if (chosen.FindIndex(c => c.Label.Length == 0 && MathF.Abs(c.Time - pick.Time) < apart * 0.3f) is >= 0 and var there && pick.Label.Length > 0)
            {
                chosen[there] = chosen[there] with { Label = pick.Label };
                continue;
            }
            if (chosen.Count < count && chosen.All(c => MathF.Abs(c.Time - pick.Time) >= apart && !(course.Loop && MathF.Abs(MathF.Abs(c.Time - pick.Time) - course.Length) < apart)))
                chosen.Add(pick);
        }
        if (chosen.Count == 0) chosen.Add(new Pick(0f, "", 0f));
        while (chosen.Count < count)
        {
            chosen.Sort((a, b) => a.Time.CompareTo(b.Time));
            var (at, widest) = (0f, 0f);
            for (var i = 0; i <= chosen.Count; i++)
            {
                var from = i == 0 ? 0f : chosen[i - 1].Time;
                var to = i == chosen.Count ? course.Length : chosen[i].Time;
                // Before the first and after the last there is one neighbour: the end itself may be shown.
                var (gap, place) = i == 0 ? (to * 2f, 0f) : i == chosen.Count && !course.Loop ? ((to - from) * 2f, to) : (to - from, (from + to) * 0.5f);
                if (gap > widest) (at, widest) = (place, gap);
            }
            if (widest < apart * 1.2f) break;
            chosen.Add(new Pick(MathF.Round(at * course.Rate) / course.Rate, "", 0f));
        }
        return [.. chosen.OrderBy(c => c.Time)];
    }

    // The time in `to` that belongs to a time in `from`: evenly between the marks and the picks that
    // both have once by the same name and in the same order, from start to end.
    public static float InStep(Course from, Course to, float time)
    {
        static (string Name, float Time)[] Named(Course c) => [.. c.Marks.Select(m => (m.Name, m.Time)).Concat(c.Picks.Where(p => p.Label.Length > 0).Select(p => (p.Label, p.Time)))
            .GroupBy(m => m.Item1).Where(g => g.Count() == 1).Select(g => g.First()).OrderBy(m => m.Item2)];
        var theirs = Named(to).ToDictionary(m => m.Name, m => m.Time);
        var (a0, b0) = (0f, 0f);
        foreach (var (name, a) in Named(from))
        {
            if (!theirs.TryGetValue(name, out var b) || a <= a0 || b <= b0 || a >= from.Length || b >= to.Length) continue;
            // As far on in both, about: a name alone may be another step's.
            if (MathF.Abs(a / from.Length - b / to.Length) > 0.15f) continue;
            if (time <= a) return b0 + (b - b0) * (time - a0) / (a - a0);
            (a0, b0) = (a, b);
        }
        return from.Length <= a0 ? to.Length : b0 + (to.Length - b0) * Math.Clamp((time - a0) / (from.Length - a0), 0f, 1f);
    }
}
