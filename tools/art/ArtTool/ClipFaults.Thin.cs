//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A limb that is wrung to a thread where a joint is turned too far against the one before it (Rings): the hand
//  against the forearm, the arm in its sleeve, the head on the neck. Told by what is left of the skin, never by the
//  angle: a rig that shares a turn along the forearm bears one that another does not. Where the game shares
//  it (art.cfg [turns]) the skin is measured with the turn shared.
//

namespace NoZ.Art;

public static partial class ClipFaults
{
    private static void Thins(Motion motion, List<ClipFault> found)
    {
        var rings = Rings.Of(motion.Model);
        if (rings.All.Count == 0) return;
        var frames = new List<Rings.Thin>[motion.Count];
        Parallel.For(0, motion.Count, Skin.Quarter, f => frames[f] = rings.In(motion.SkinAt(f)));
        // The worst of each joint, over all of it.
        foreach (var thin in rings.Told(frames.SelectMany(t => t).GroupBy(t => t.Joint).Select(g => g.MinBy(t => t.Left))))
        {
            var frame = Array.FindIndex(frames, t => t.Contains(thin));
            var always = motion.Count > 1 && frames.Count(t => t.Exists(o => o.Joint == thin.Joint && o.Left < Rings.LeftLeast)) > 0.9f * motion.Count;
            found.Add(new ClipFault("thin", FormattableString.Invariant($"{rings.NameOf(thin.Joint)} is wrung to {thin.Left * 100f:0} % of its width, {rings.Turned(thin.Joint, motion.SkinAt(frame))}{(always ? ", all the time" : "")}"), frame * motion.Step, frame * motion.Step, rings.NameOf(thin.Joint), Rings.LeftLeast / MathF.Max(thin.Left, 0.05f)));
        }
    }
}
