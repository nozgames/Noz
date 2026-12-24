//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What the pictures of a moment say (MomentFilm.cs). An effect's pixels are those that differ between
//  the picture with effects and the one without, its owner's those that differ once the owner is painted.
//

namespace NoZ.Diagnostics;

// Shares are of the whole picture unless they say otherwise.
public readonly record struct MomentNumbers(
    float Seen,         // changed by the effects
    float Owner,        // the owner's, where nothing of the scene hides it; 0: not in it
    float Covers,       // of the owner's pixels, those changed
    float White,        // of the changed pixels, those burnt out to white
    float Middle,       // of the middle ninth of the picture, what is changed
    RectInt Box);       // round what is changed, pixels

// The numbers of one view over the whole moment. Seconds count from the moment's start.
public readonly record struct MomentCourse(
    float Largest, float LargestAt,
    float Stands,           // seconds at 70% of its largest or more
    float Sum,              // size over time: share x seconds
    float SeenUntil,
    float Owner,            // its largest
    float TimesOwner,       // the effect's largest in owners; 0 without one
    float Hides,            // seconds that half of the owner or more is covered
    float White, float Middle);     // the most

public static class MomentPictures
{
    public const int Changed = 20;          // of 255, any channel: below it is noise
    public const int Painted = 24;
    private const int Burnt = 248;
    private const float WorthJudging = 0.0012f;     // white says something from this size on
    public const float Stand = 0.7f, Half = 0.5f;
    public const float Speck = 0.00005f;            // 100 pixels of 1920 x 1080: less is a flicker of the game's, nothing seen

    // Three pictures of the same moment, RGBA8, all of one size.
    public static MomentNumbers Measure(CapturedFrame with, CapturedFrame bare, CapturedFrame? painted)
    {
        var (w, h) = (bare.Width, bare.Height);
        if ((with.Width, with.Height) != (w, h) || painted != null && (painted.Width, painted.Height) != (w, h))
            throw new InvalidOperationException("the window changed its size during a moment");
        var (a, b, p) = (with.Pixels, bare.Pixels, painted?.Pixels);
        int seen = 0, owner = 0, covered = 0, white = 0, middle = 0;
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (var y = 0; y < h; y++)
        {
            var inRows = y >= h / 3 && y < h - h / 3;
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                if (x % Run == 0 && Same(a, b, i, Math.Min(Run, w - x)) && (p == null || Same(p, b, i, Math.Min(Run, w - x))))
                {
                    x += Run - 1;
                    continue;
                }
                var changed = Apart(a, b, i, Changed);
                if (changed)
                {
                    seen++;
                    if (Math.Min(a[i], Math.Min(a[i + 1], a[i + 2])) >= Burnt) white++;
                    if (inRows && x >= w / 3 && x < w - w / 3) middle++;
                    (x0, x1, y0, y1) = (Math.Min(x0, x), Math.Max(x1, x), Math.Min(y0, y), y);
                }
                if (p == null || !Apart(p, b, i, Painted)) continue;
                owner++;
                if (changed) covered++;
            }
        }
        var all = (float)(w * h);
        var ninth = (w - 2 * (w / 3)) * (h - 2 * (h / 3));
        return new MomentNumbers(seen / all, owner / all, owner > 0 ? covered / (float)owner : 0f,
            seen >= all * WorthJudging ? white / (float)seen : 0f, middle / (float)Math.Max(1, ninth),
            seen > 0 ? new RectInt(x0, y0, x1 - x0 + 1, y1 - y0 + 1) : default);
    }

    private const int Run = 64;     // most of a picture is the same in both, and passed over so many pixels at a time

    private static bool Same(byte[] a, byte[] b, int i, int pixels) =>
        a.AsSpan(i, pixels * 4).SequenceEqual(b.AsSpan(i, pixels * 4));

    private static bool Apart(byte[] a, byte[] b, int i, int by) =>
        Math.Abs(a[i] - b[i]) > by || Math.Abs(a[i + 1] - b[i + 1]) > by || Math.Abs(a[i + 2] - b[i + 2]) > by;

    // Each measured moment stands until the next one, the last for a step.
    public static MomentCourse Over(IReadOnlyList<(float At, MomentNumbers Numbers)> taken, float step)
    {
        float largest = 0f, largestAt = 0f, owner = 0f, white = 0f, middle = 0f;
        foreach (var (at, n) in taken)
        {
            if (n.Seen > largest) (largest, largestAt) = (n.Seen, at);
            (owner, white, middle) = (MathF.Max(owner, n.Owner), MathF.Max(white, n.White), MathF.Max(middle, n.Middle));
        }
        float stands = 0f, sum = 0f, until = 0f, hides = 0f;
        for (var i = 0; i < taken.Count; i++)
        {
            var n = taken[i].Numbers;
            var length = i + 1 < taken.Count ? taken[i + 1].At - taken[i].At : step;
            if (n.Seen <= 0f) continue;
            sum += n.Seen * length;
            if (n.Seen > Speck) until = taken[i].At;
            if (n.Seen >= largest * Stand) stands += length;
            if (n.Owner > 0f && n.Covers >= Half) hides += length;
        }
        return new MomentCourse(largest, largestAt, stands, sum, until, owner, owner > 0f ? largest / owner : 0f, hides, white, middle);
    }
}
