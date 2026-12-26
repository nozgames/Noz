//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How near a clip is to recorded motion, in one number, so that two versions of it can be told apart: 0 to 100, 100 is best, the mean of
//
//      order       by how much sooner than the tip of what the hand holds hips, chest, shoulder, elbow and wrist are fastest (ClipCurves),
//                  beside the same of the recording it is nearest to; not asked of a walk or a run, nor where no hand moves
//      corners     jerks in the way its joints go, a second, beyond those of the recording
//      pairs       joints that go together as nobody's do (People)
//      weight      what it lacks in weight (the measures of `ready`'s row of that name), beyond the recording's
//
//  What can't be measured is null and not counted. It says better or worse of two versions of one clip held against the same recording,
//  and no more: no row of `ready` is opened or closed by it, and two clips aren't to be compared by it.
//

using System.Text;

namespace NoZ.Art;

// Near: the second of it that the clip's own blow is like. Mirrored: its left arm does what the clip's right one does.
public sealed record Recorded(Motion Motion, float? Near = null, bool Mirrored = false)
{
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(motion))]
    public static implicit operator Recorded?(Motion? motion) => motion == null ? null : new(motion);
}

public sealed class ClipScore
{
    public sealed record Part(string Name, float? Points, string Says);

    public IReadOnlyList<Part> Parts { get; private init; } = [];
    public string Beside { get; private init; } = "";       // the recording's name; "": none
    public float Total => Parts.Where(p => p.Points != null).Select(p => p.Points!.Value).DefaultIfEmpty(0f).Average();
    public float? this[string part] => Parts.FirstOrDefault(p => p.Name == part)?.Points;

    // `score 64 of 100: order 40 (hips 0.03 s too late), corners 80 (..), pairs 100, weight 35 (..); beside ball/pitch.fbx`.
    public string Says => FormattableString.Invariant($"score {Total:0} of 100: {string.Join(", ", Parts.Select(p => p.Points is { } points ? FormattableString.Invariant($"{p.Name} {points:0}{(p.Says.Length > 0 ? $" ({p.Says})" : "")}") : $"{p.Name} not measured ({p.Says})"))}{(Beside.Length > 0 ? $"; beside {Beside}" : "")}");

    // before: of the same clip as it was. `score 58 -> 71: order 40 -> 60, corners 80, ..`.
    public string Since(ClipScore before) => FormattableString.Invariant($"score {before.Total:0} -> {Total:0} of 100: {string.Join(", ", Parts.Select(p => (p, Was: before[p.Name])).Select(p => p.p.Points is not { } now ? $"{p.p.Name} not measured" : p.Was is { } was && MathF.Round(was) != MathF.Round(now) ? FormattableString.Invariant($"{p.p.Name} {was:0} -> {now:0}") : FormattableString.Invariant($"{p.p.Name} {now:0}")))}{(Beside.Length > 0 ? $"; beside {Beside}" : "")}");

    public static ClipScore Of(Game game, Motion motion, Recorded? recorded) => new()
    {
        Beside = recorded?.Motion.Name ?? "",
        Parts = [Order(motion, recorded), Corners(motion, recorded), Pairs(game, motion), Weight(game, motion, recorded)],
    };

    // ---- the four ----

    private const float Late = 0.12f;                   // seconds off the recording's order that are none of it any more
    private static readonly string[] Led = ["hips", "chest", "shoulder", "elbow", "wrist"];

    private static ClipCurves Curves(Motion motion, Recorded recorded) =>
        ClipCurves.Of(recorded.Motion, ClipCurves.Of(motion).Side is { Length: > 0 } side ? recorded.Mirrored ? side == "left" ? "right" : "left" : side : "", recorded.Near);

    private static Part Order(Motion motion, Recorded? recorded)
    {
        if (ClipFaults.Gait(motion)) return new("order", null, "he walks or runs");
        if (recorded == null) return new("order", null, "no recording beside it");
        var (own, its) = (ClipCurves.Of(motion), Curves(motion, recorded));
        if (own["tip"] is not { Moves: true } tip || its["tip"] is not { Moves: true } other) return new("order", null, "no hand moves enough");
        // A small body is quicker.
        var pace = MathF.Sqrt(motion.Height / recorded.Motion.Height);
        var off = Led.Where(p => its[p] is { Moves: true } && own[p] != null).Select(p => (Part: p, By: own[p]!.Moves ? (own[p]!.Peak - tip.Peak) / own.Fps - (its[p]!.Peak - other.Peak) / its.Fps * pace : Late)).ToArray();
        if (off.Length == 0) return new("order", null, "nothing leads the hand in the recording");
        var worst = off.MaxBy(o => MathF.Abs(o.By));
        return new("order", 100f * off.Average(o => 1f - MathF.Min(MathF.Abs(o.By) / Late, 1f)),
            MathF.Abs(worst.By) < ClipCurves.Same ? "" : !own[worst.Part]!.Moves ? $"{worst.Part} hardly moves" : FormattableString.Invariant($"{worst.Part} {MathF.Abs(worst.By):0.00} s too {(worst.By > 0f ? "late" : "soon")}"));
    }

    private static Part Corners(Motion motion, Recorded? recorded)
    {
        static float Of(ClipCurves curves) => curves.Rows.Sum(r => r.Corners.Length) / MathF.Max(curves.Motion.Course.Length, 0.2f);
        var (own, its) = (Of(ClipCurves.Of(motion)), recorded == null ? 0f : Of(Curves(motion, recorded)));
        return new("corners", 100f / (1f + MathF.Max(own - its, 0f) / 5f), FormattableString.Invariant($"{own:0.#} a second{(recorded == null ? "" : FormattableString.Invariant($", {its:0.#} there"))}"));
    }

    private static Part Pairs(Game game, Motion motion)
    {
        var its = ClipFaults.Peopled(game, motion);
        if (its.Of == 0) return new("pairs", null, its.Why.Length > 0 ? its.Why : "no person's, or he keeps still");
        var past = its.Broken.Concat(its.Unusual).OrderByDescending(f => f.Weight).ToArray();
        // The worst limb counts as much as all five together: at three times what is allowed it has nothing left.
        static float Lost(ClipFault fault) => Math.Clamp((fault.Weight - 1f) / 2f, 0.05f, 1f);
        return past.Length == 0 ? new("pairs", 100f, "") : new("pairs", 100f * (1f - 0.5f * past.Max(Lost) - 0.1f * past.Sum(Lost)), FormattableString.Invariant($"{past[0].Joint} {past[0].Weight:0.0} times what is allowed"));
    }

    private static Part Weight(Game game, Motion motion, Recorded? recorded)
    {
        if (ClipFaults.Dulls(game, motion) is not { } dulls) return new("weight", null, "nothing of it is called a foot");
        var theirs = recorded == null ? [] : ClipFaults.Dulls(game, recorded.Motion) ?? [];
        var meant = ClipFaults.Meant(game, motion);
        var past = dulls.Where(d => d.Told && ClipReady.OfWeight(d.Kind) && !meant.Contains(d.Kind)).Select(d => (d.Kind, By: MathF.Min(d.Off, 9f) - MathF.Max(theirs.Where(t => t.Kind == d.Kind && t.Told).Select(t => t.Off).DefaultIfEmpty(1f).Max(), 1f))).Where(d => d.By > 0f).OrderByDescending(d => d.By).ToArray();
        return new("weight", 100f / (1f + 0.5f * past.Sum(d => d.By)), string.Join(", ", past.Take(3).Select(d => d.Kind)));
    }

    // ---- the recording beside it ----

    // Which one it is nearest to in all its joints, over its blow or, without one, over all of it, a little faster or slower and either way round.
    public static Recorded? Nearest(Studio studio, Motion motion, out string why)
    {
        why = "";
        if (motion.Still || !ClipFaults.IsPerson(motion)) { why = "he keeps still, or is no person"; return null; }
        if (People.Of(studio.Game, out why) is not { } people) return null;
        if (ClipFaults.Rows(motion) is not { } rows) { why = "its joints are not a person's"; return null; }
        var gait = ClipFaults.Gait(motion);
        var curves = ClipCurves.Of(motion);
        var blow = !gait && curves["tip"] is { Moves: true } tip ? tip.Peak / curves.Fps : (float?)null;
        var (from, to) = blow is { } at ? ((int)((at - 0.5f) * People.Rate), (int)((at + 0.3f) * People.Rate)) : (0, rows.Left.Length - 1);
        (from, to) = (Math.Clamp(from, 0, rows.Left.Length - 1), Math.Clamp(to, 0, rows.Left.Length - 1));
        // As its own file is no recording of it.
        if (people.Alike(rows.Left[from..(to + 1)], rows.Right[from..(to + 1)], gait) is not { } its) { why = "no recording is as long"; return null; }
        try
        {
            var near = Motion.Of(studio, motion.Model, its.Clip, new Args([], studio.Game.Root), its.Clip);
            return new Recorded(near, blow is { } time ? (its.From + (time * People.Rate - from) * its.Pace) / People.Rate : null, its.Mirrored);
        }
        catch (ArtException e) { why = $"{its.Clip}: {e.Message}"; return null; }
    }
}
