//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What look, compare and check of effects work with: a .vfx3d played here (Effect), or a moment of the
//  running game, filmed (Filmed). Both are seen from some places, measured the same way (Film), and held to
//  the limits of a group in the game's guide.
//

using NoZ.Diagnostics;

namespace NoZ.Art;

public abstract class Shown
{
    public const float Step = 1f / 60f;

    public string Name = "";                            // as it was asked for
    public string Stem = "";                            // names files
    public int Width = Setting.GameWidth, Height = Setting.GameHeight;      // the game's picture
    public int Steps;                                   // until nothing of it is left
    public bool Endless;
    public long Dropped;                                // refused particles
    public readonly List<string> Notes = [];
    public Style? Style;                                // the game's guide
    public string Group = "";                           // which of its groups it is in
    public GroupRow[] Rows = [];                        // the group's

    public float Length => Steps * Step;
    public string? Approved => Rows.Select(r => r.Approved).FirstOrDefault(a => a != null);
    public static int StepOf(float time) => (int)MathF.Round(time / Step);

    // Where its owner is in the picture; empty: nowhere.
    public abstract RectInt OwnerIn(Seen seen);
    // A part of the picture at a time, each of its pixels `scale` of the game's.
    public abstract Shot Take(Seen seen, float time, RectInt part, float scale, int wide, int high);
    // The times there are pictures of; null: any.
    public virtual float[]? Kept(Seen seen) => null;
    // Why nothing of it may be seen, and whether that is only for want of knowing where it plays.
    public abstract string Why { get; }
    public virtual bool Unplaced => false;
    public virtual void Retire(Studio studio) { }

    // What the names of a call mean, in their order: moments of the game are filmed together, in one start of it.
    public static Shown[] Open(Studio studio, IReadOnlyList<string> names, Args args)
    {
        var moments = names.Where(Filmed.MeansAny).ToArray();
        var films = moments.Length > 0 ? studio.Cinema.Open(moments, args) : [];
        var size = films.Values.SelectMany(f => f).FirstOrDefault();
        return [.. names.SelectMany(n => films.TryGetValue(n, out var filmed) ? filmed.Cast<Shown>() : Each(studio, n, args, size))];
    }

    // An effect once for each strength the call gives.
    private static IEnumerable<Shown> Each(Studio studio, string name, Args args, Filmed? size)
    {
        var strengths = args.List("strength");
        if (strengths.Length < 2) return [studio.Effect(name, args, size)];
        return strengths.Select(s =>
        {
            var one = studio.Effect(name, args.With("strength", s), size);
            one.Name += " at strength " + s;
            return one;
        });
    }
}
