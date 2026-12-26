//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Does a blow or a throw go through the body: hips and chest are fastest before the hand and what it holds are (ClipCurves). Advice, `order` among what is
//  dull. Told when neither of the two is a frame sooner than the tip: all of him arrives at once, or the hand goes first and the body after it.
//
//  Asked only of what is a blow: a marker says so (hit, strike, blow, release, or art.cfg [motion] hit), or a hand swings something it holds; a foot is on the ground,
//  and the clip has a beginning and an end round it. Recorded throws keep to it, soft ones and those out of a run as well. Leaps, falls, dives and blows taken do not,
//  their arms fly first as often as last, so they are not asked; nor is how shoulder, elbow and wrist come after each other: recorded ones have them within a frame or two.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class ClipFaults
{
    private const float Swung = 3f;                     // of his height a second: slower the tip is carried, not swung

    private static void Orders(Game game, Motion motion, List<Dull> found)
    {
        if (Gait(motion) || motion.Feet.Length < 2 || motion.Taken) return;
        float[] named = [.. Blows(game, motion).Select(b => b.Frame).Concat(motion.Take.File.Markers.Where(m => m.Name.Equals("release", StringComparison.OrdinalIgnoreCase)).Select(m => m.Frame)).Order()];
        var curves = ClipCurves.Of(motion, near: named.Length > 0 ? named[0] / motion.Course.Rate : null);
        if (Lead(curves) is not { } lead || named.Length == 0 && curves.Tip == curves.Side + " hand") return;
        var tip = curves["tip"]!;
        // Who turns round as a whole takes along what he holds.
        if (curves["hips"] is { Angle: var way } hips && hips.Kind.StartsWith("turned", StringComparison.Ordinal) && MathF.Abs(way[^1] - way[0]) > 75f) return;
        if (tip.Fastest < Swung * motion.Height || tip.Peak < 3f || tip.Peak > curves.Count - 4) return;
        var at = Math.Clamp((int)MathF.Round(tip.Peak / curves.Fps / motion.Step), 0, motion.Count - 1);
        if (motion.Feet.All(f => f.Low.Length > at && f.Low[at] > 0.05f * motion.Height)) return;
        string Of(string part) => curves[part] is { Moves: true } row ? $"{(part == "hips" ? "the hips" : "the chest")} at {curves.Call(row.Peak)}" : part == "hips" ? "the hips hardly turn" : "the chest hardly turns";
        var who = curves.Tip.EndsWith(" hand", StringComparison.Ordinal) ? $"the {curves.Tip}" : $"the tip of {curves.Tip}";
        var says = FormattableString.Invariant($"{(lead > -ClipCurves.Same ? "the blow has hips, chest and hand fastest in one frame" : "the hand goes first in the blow, and the body after it")}: {Of("hips")}, {Of("chest")}, {who} at {curves.Call(tip.Peak)}");
        var told = new Dull("order", says, "recorded people throw from the hips: they or the chest are fastest before the hand", lead, ClipCurves.Same, true, MathF.Max(tip.Peak / curves.Fps - 0.2f, 0f), tip.Peak / curves.Fps, "");
        if (told.Told) told = told with { Step = Sooner(game, motion, named, curves.Side) };
        if (told.Told && told.Step.Length == 0) told = told with { What = FormattableString.Invariant($"{says}; no step does it: turn hips and chest {MathF.Ceiling((1.5f * ClipCurves.Same - lead) * curves.Fps):0} frame(s) sooner, or further than they go, by `pose`") };
        found.Add(told);
    }

    // Seconds that the sooner of hips and chest is fastest before the tip; null: neither of them moves, or the tip doesn't.
    private static float? Lead(ClipCurves curves) =>
        curves["tip"] is { Moves: true } tip && new[] { curves["hips"], curves["chest"] }.Where(r => r is { Moves: true }).Select(r => (tip.Peak - r!.Peak) / curves.Fps).ToArray() is { Length: > 0 } leads ? leads.Max() : null;

    // The step that has the body go before the arm, tried on the clip: the least of a few that does it, leaves the tip's moment where it is and breaks nothing.
    private static string Sooner(Game game, Motion motion, float[] named, string side)
    {
        using var studio = new Studio(game);
        var was = ClipCurves.Of(motion, side, named.Length > 0 ? named[0] / motion.Course.Rate : null)["tip"]!;
        var faults = Find(game, motion);
        foreach (var by in new[] { 1, 2, 3, 4, 6 })
        {
            var step = $"follow trunk by={by}";
            try
            {
                var work = new ClipWork(studio, motion.Model, motion.Take, game.Root);
                work.Do(step);
                var name = motion.Take.Reference.Name;
                var then = new Motion(game, motion.Model, motion.Model.Take(new MeshClipRef { Name = name, Path = studio.Kept(name, work.Write(name)) }), motion.Name);
                var curves = ClipCurves.Of(then, side, named.Length > 0 ? named[0] / motion.Course.Rate : null);
                if (Lead(curves) is not { } lead || lead < 1.2f * ClipCurves.Same) continue;
                if (MathF.Abs(curves["tip"]!.Peak - was.Peak) > 1f || curves["tip"]!.Fastest < 0.85f * was.Fastest) continue;
                if (Find(game, then).All(f => faults.Exists(o => Same(f, o)))) return step;
            }
            catch (ArtException) { return ""; }
        }
        return "";
    }
}
