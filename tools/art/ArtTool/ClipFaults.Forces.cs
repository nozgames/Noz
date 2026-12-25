//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Could the ground and his own weight move him like that (ClipForces)? Advice like the rest of what is dull
//  (ClipFaults.Dull.cs), for a game's blows are quicker than a body's. The limits are set on 161 recorded clips of
//  people alone; in brackets how many of them are past each:
//
//      support   what pushes him comes from beside whatever he stands on, for 0.4 s: he would fall over. A step, a
//                fall and a lean into a run push through the feet and are none    (3 of 161)
//      thrust    his whole body gets a speed, or loses it, that no ground gives   (2 of 161)
//      hips      a hand goes fast and the hips do nothing at all                  (0 of 113 with a fast hand); not of a clip of the arms alone
//      crouch    a leap from standing without a push before it                    (0 of 8)
//      statue    in the air his pose stands still while he goes on or turns       (1 of 161)
//      beside    who stands lifts a foot or scrapes with it, and his weight does not go over the other for 0.3 s   (3 of 161)
//
//  Tried and left out, for they do not tell typed from recorded: how much the trunk turns against a thrown arm (the
//  turn left over about the vertical, 0.03 of a body's weight times its height in the middle of both), and how
//  hard he is pushed up at the most; and how far a foot goes over the ground while it carries him (a tenth of the recorded
//  ones go a fifth of their height so: `ready` gives the number, to look at).
//

using System.Numerics;
using System.Runtime.CompilerServices;

namespace NoZ.Art;

public static partial class ClipFaults
{
    private static readonly ConditionalWeakTable<Motion, StrongBox<ClipForces?>> _forces = [];
    public static ClipForces? ForcesOf(Game game, Motion motion) => _forces.GetValue(motion, m => new(ClipForces.Of(game, m))).Value;

    private const float Down = 0.015f;                  // so near the ground he touches it, of the height
    private const float SupportFor = 0.4f;              // seconds

    private static void Forces(Game game, Motion motion, List<Dull> found)
    {
        if (ForcesOf(game, motion) is not { } body) return;
        var (step, height, count) = (motion.Step, motion.Height, motion.Count);
        float Time(int f) => f * step;
        string Call(int f) => motion.Course.Call(Time(f));
        bool On(int f) => body.Low[f] < Down * height;

        // The least of it over so long, where that is most.
        var long_ = Math.Max((int)MathF.Round(SupportFor / step), 2);
        if (count > long_)
        {
            var (far, from) = (0f, 0);
            for (var f = 0; f + long_ < count; f++)
                if (body.Outside.AsSpan(f, long_ + 1).ToArray() is var its && !its.Any(float.IsNaN) && its.Min() is var least && least > far) (far, from) = (least, f);
            found.Add(new Dull("support", FormattableString.Invariant($"what holds him up would have to push from {far * 100f:0} cm beside all he stands on: he would fall over"), "recorded ones 0, 3 cm at most",
                far / height, 0.12f, false, Time(from), Time(from + long_), "weight"));
        }

        // What pushes him has to come up out of the ground, sideways no more than he weighs on it. What is over that, added up.
        float Over(int f)
        {
            if (!On(f)) return 0f;
            var (aside, up) = (Motion.Flat(body.Push[f]).Length(), ClipForces.G + body.Push[f].Y);
            return up < 0f ? MathF.Sqrt(aside * aside + up * up) : MathF.Max(aside - up, 0f) * 0.7071f;
        }
        var (thrust, begin, end, sum, start) = (0f, 0, 0, 0f, 0);
        for (var f = 0; f < count; f++)
        {
            if (Over(f) is not (> 0f and var over)) { sum = 0f; continue; }
            if (sum == 0f) start = f;
            if ((sum += over * step) > thrust) (thrust, begin, end) = (sum, start, f);
        }
        // How fast a take goes is the game's. And what is pulled down out of the air is told as a fall.
        var falls = found.Exists(d => d.Kind == "fall" && d.Told && d.From <= Time(end) && d.To >= Time(begin));
        var peak = Enumerable.Range(begin, end - begin + 1).MaxBy(Over);
        if (!motion.Taken && !falls) found.Add(new Dull("thrust", FormattableString.Invariant($"his whole body gets {thrust:0.0} m/s that the ground can't give him, thrown or stopped at once"), FormattableString.Invariant($"recorded ones {0.12f * MathF.Sqrt(ClipForces.G * height):0.0} m/s at most"),
            thrust / MathF.Sqrt(ClipForces.G * height), 0.28f, false, Time(Math.Max(begin - 1, 0)), Time(Math.Min(end + 1, count - 1)), $"soften {Call(peak)}"));

        OffFoot(motion, body, found);
        if (IsPerson(motion)) Stiff(motion, found);
        if (!motion.Taken) Crouch(motion, body, On, found);
        if (IsPerson(motion)) Statue(motion, found);
    }

    // Over: one foot well off the ground for long. This: any foot that takes no weight, while he stands and stays where he is.
    private static void OffFoot(Motion motion, ClipForces body, List<Dull> found)
    {
        if (motion.Feet.Length != 2 || motion.Travels || motion.Belt.Length() > 0f) return;
        var (step, height, count) = (motion.Step, motion.Height, motion.Count);
        var over = Math.Max((int)MathF.Round(0.3f / step), 2);
        // Of his height a second.
        float Speed(Vector3[] way, int f) => (Math.Max(f - 1, 0), Math.Min(f + 1, count - 1)) is var (a, b) ? Motion.Flat(way[b] - way[a]).Length() / ((b - a) * step * height) : 0f;
        var (far, from, name) = (0f, 0, "");
        foreach (var on in motion.Feet)
        {
            var other = motion.Feet.First(o => o != on);
            float Off(int f) => on.Low[f] < Down * height && Speed(on.Middle, f) < 0.08f && Speed(body.Middle, f) < 0.35f && (other.Low[f] > 0.012f * height || Speed(other.Middle, f) > 0.12f)
                ? Motion.Flat(body.Middle[f] - on.Middle[f]).Length() / height : 0f;
            float[] off = [.. Enumerable.Range(0, count).Select(Off)];
            for (var f = 0; f + over < count; f++) if (off.AsSpan(f, over + 1).ToArray().Min() is var least && least > far) (far, from, name) = (least, f, Of(on));
        }
        if (far > 0f) found.Add(new Dull("beside", FormattableString.Invariant($"his other foot is lifted or scrapes and his weight stays {far * height * 100f:0} cm beside {name}, which carries him"), "recorded ones hardly ever past 10 % of their height",
            far, 0.11f, false, from * step, (from + over) * step, "weight"));
    }

    // Nothing below the chest moves at all: the game plays it over other legs, or it is a very stiff one. Nobody can tell from the clip.
    public static bool ArmsOnly(Motion motion)
    {
        int[] low = [.. new[] { "hips", "leftupleg", "leftleg", "rightupleg", "rightleg" }.Select(motion.Joint).Where(j => j >= 0)];
        return motion.Count > 2 && !motion.Still && low.Length == 5 && low.All(j => Enumerable.Range(1, motion.Count - 1).All(f => Between(motion.Turned(0, j), motion.Turned(f, j)) < 0.5f && Vector3.Distance(motion.At[0][j], motion.At[f][j]) < 0.003f * motion.Height));
    }

    // Round the fastest move of a hand: what the hips do, turned and moved.
    private static void Stiff(Motion motion, List<Dull> found)
    {
        var (step, height, count) = (motion.Step, motion.Height, motion.Count);
        var (speed, at) = (0f, 0);
        foreach (var hand in new[] { "lefthand", "righthand" }.Select(motion.Joint).Where(j => j >= 0))
            for (var f = 1; f < count; f++)
                if (Vector3.Distance(motion.At[f][hand] - motion.At[f][motion.Hips], motion.At[f - 1][hand] - motion.At[f - 1][motion.Hips]) / step is var v && v > speed) (speed, at) = (v, f);
        if (speed < Quick * height || ArmsOnly(motion)) return;
        var near = (int)(0.35f / step);
        var (from, to) = (Math.Max(at - near, 0), Math.Min(at + near, count - 1));
        var hips = Enumerable.Range(from, to - from + 1).Select(f => motion.Turned(f, motion.Hips)).ToArray();
        var places = Enumerable.Range(from, to - from + 1).Select(f => motion.At[f][motion.Hips] - motion.Belt * f * step).ToArray();
        var turned = hips.Max(a => hips.Max(b => Between(a, b)));
        var gone = places.Max(a => places.Max(b => Vector3.Distance(a, b))) / height;
        // One of them is enough: a tenth of a turn counts as much as a hand's breadth.
        found.Add(new Dull("hips", FormattableString.Invariant($"a hand goes {speed:0.0} m/s and the hips under it do nothing: {turned:0} degrees, {gone * height * 100f:0} cm"), "recorded ones 9 degrees or more",
            MathF.Max(turned / 90f, gone), 0.05f, true, from * step, to * step, FormattableString.Invariant($"pose at {motion.Course.Call(Math.Max(from, 1) * step)} over 0.2s | hips turn left 12, by 0 -0.03 0 | at {motion.Course.Call(to * step)} off")));
    }

    // Who leaves the ground was pushed up from somewhere: how much higher he goes than the way he was pushed along.
    private static void Crouch(Motion motion, ClipForces body, Func<int, bool> on, List<Dull> found)
    {
        var (step, height) = (motion.Step, motion.Height);
        var (most, off, low, times) = (0.06f, 0, 0, 0f);
        for (var f = 1; f < motion.Count; f++)
        {
            if (on(f) || !on(f - 1)) continue;
            var land = f;
            while (land < motion.Count && !on(land)) land++;
            var rise = (Enumerable.Range(f, land - f).Max(i => body.Middle[i].Y) - body.Middle[f - 1].Y) / height;
            // Who runs has his speed already, and a clip that begins with the leap may leave the push to the one before.
            var back = Math.Max(f - 1 - (int)(0.7f / step), 0);
            if (rise < most || (land - f) * step < 0.15f || (f - 1) * step < 0.3f || Motion.Flat(body.Middle[f - 1] - body.Middle[back]).Length() > 0.8f * height * (f - 1 - back) * step) continue;
            low = Enumerable.Range(back, f - back).MinBy(i => body.Middle[i].Y);
            (most, off) = (rise, f - 1);
            times = rise * height / MathF.Max(body.Middle[off].Y - body.Middle[low].Y, 0.005f * height);
        }
        if (off == 0) return;
        found.Add(new Dull("crouch", FormattableString.Invariant($"he leaps {most * 100f:0} % of his height out of a push {times:0} times shorter"), "recorded ones up to 7 times", times, 10f, false, low * step, off * step, "weight"));
    }

    // Off the ground, his joints at rest and the whole of him not.
    private static void Statue(Motion motion, List<Dull> found)
    {
        var joints = Enumerable.Range(1, Links.Length - 1).Where(k => k is not (LeftHand or RightHand or LeftFoot or RightFoot)).Select(k => motion.Joint(Links[k].Name)).Where(j => j >= 0).ToArray();
        var parents = motion.Take.Mesh.Parents;
        var over = Math.Max((int)MathF.Round(0.034f / motion.Step), 1);
        if (joints.Length < 8 || motion.Count <= over + 2) return;
        var turns = Enumerable.Range(0, motion.Count).Select(f => joints.Select(j => Quaternion.Conjugate(motion.Turned(f, parents[j])) * motion.Turned(f, j)).ToArray()).ToArray();
        bool Held(int f)
        {
            if (motion.Feet.Min(o => MathF.Min(o.Low[f], o.Low[f + over])) < 0.05f * motion.Height) return false;
            var seconds = over * motion.Step;
            return Enumerable.Range(0, joints.Length).Average(i => Between(turns[f][i], turns[f + over][i])) / seconds < 50f
                && (Between(motion.Turned(f, motion.Hips), motion.Turned(f + over, motion.Hips)) / seconds > 60f || Vector3.Distance(motion.At[f][motion.Hips], motion.At[f + over][motion.Hips]) / seconds > 0.6f * motion.Height);
        }
        var (from, to) = Runs(motion.Count - over, Held).OrderByDescending(r => r.To - r.From).FirstOrDefault((0, -1));
        var held = (to - from + 1) * motion.Step;
        if (to >= from) found.Add(new Dull("statue", FormattableString.Invariant($"in the air his pose stands still for {held:0.00} s while the whole of him goes on, like a statue that is thrown"), "recorded ones 0.17 s at most",
            held, 0.2f, false, from * motion.Step, (to + over) * motion.Step,
// He draws himself together and opens again before he lands: a twitch of the chest alone would leave the rest a statue.
            FormattableString.Invariant($"pose at {motion.Course.Call((from + to + over) * 0.5f * motion.Step)} over {MathF.Max(held * 0.5f, 0.1f):0.00}s | feet by 0 {0.2f * motion.Height:0.00} {0.1f * motion.Height:0.00} | hands to chest 0.15 -0.15 0.3 | chest lean ahead 25 | head tip down 15 | at {motion.Course.Call((to + over) * motion.Step)} off")));
    }
}
