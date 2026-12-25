//
//  The roll of a thigh and an upper arm about themselves, against the hinge below them. A knee and an elbow
//  bend about one axis, and the skin round them is made for it: when the bone above is rolled off the plane
//  the limb bends in, the kneecap looks one way and the shin goes another, and the skin at the knee wrings.
//  Recorded clips have it as well as typed ones (a performer's thigh whose markers slid, an arm posed by where
//  its bones point and nothing else): a retarget that is true to its source carries it over.
//
//      Read    how far each frame is off, about the upper bone: what it has to be rolled by, and how sure that is
//      Mend    the upper bone rolled so that its hinge stands square to the limb's plane, the bone below turned
//              back by as much: no joint leaves its place, and shin, foot, forearm and hand keep their turn
//
//  The shoulder and the hip have skin too: a roll they would have to carry past what theirs takes is not given,
//  and that much is left at the elbow or the knee.
//
//  Where the limb is nearly straight the plane says nothing (the least tremble swings it round): the roll there
//  goes evenly from what it is before to what it is after.
//

using System.Numerics;
using MeshConvert.Body;
using MeshConvert.Rig;

namespace MeshConvert.Joints;

// One limb of a clip: the most it was off the plane before and after, and at which frame; how far it was rolled at most.
public readonly record struct RolledLimb(string Name, float Before, int Frame, float After, float Rolled);

public static class LimbRoll
{
    // Below the first a bend says nothing, from the second on all of it.
    private const float Straight = 8f, Bent = 25f;
    // How far the shin may be off before the limb is touched: a person's own knee has as much.
    private const float Fine = 6f;

    // Degrees of roll against its rest a hip or shoulder takes (where the skin's own check begins to warn, TwistLimits).
    private const float Carried = 45f;

    // An elbow's skin takes some of the roll itself; the shoulder's is spared that much.
    private const float ElbowTakes = 12f;

    private static readonly string[] Names = ["leg_l", "leg_r", "arm_l", "arm_r"];

    private static float Smooth(float t) => t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);

    private static (int Upper, int Lower, int End, Vector3 Front) Of(BodyRig rig, string name)
    {
        var limb = name[^1] == 'l' ? rig.Left : rig.Right;
        return name[0] == 'l' ? (limb.Thigh, limb.Shin, limb.Foot, limb.KneeBack) : (limb.Upper, limb.Fore, limb.Hand, limb.ElbowFront);
    }

    // Radians the upper bone has to turn about itself (upper to lower), how sure (0 to 1), and the degrees the lower bone is off the plane.
    public static (float By, float Sure, float Off) Read(Vector3 upper, Vector3 lower, Vector3 end, Vector3 front)
    {
        Vector3 u = lower - upper, s = end - lower;
        if (u.LengthSquared() < 1e-12f || s.LengthSquared() < 1e-12f) return default;
        (u, s) = (Vector3.Normalize(u), Vector3.Normalize(s));
        front -= u * Vector3.Dot(front, u);
        if (front.LengthSquared() < 1e-8f) return default;
        front = Vector3.Normalize(front);
        var hinge = Vector3.Cross(u, front);
        float ahead = Vector3.Dot(s, front), aside = Vector3.Dot(s, hinge);
        var bend = MathF.Atan2(MathF.Sqrt(ahead * ahead + aside * aside), Vector3.Dot(s, u)) * Degrees;
        var by = MathF.Atan2(aside, ahead);
        // Folded right back on itself it says as little as straight. A little bent against its hinge it is straight
        // and overstretched, not rolled half round: that takes a bend no knee has the wrong way.
        var sure = Smooth((bend - Straight) / (Bent - Straight)) * Smooth((178f - bend) / 10f);
        sure *= 1f - Smooth((MathF.Abs(by) * Degrees - 70f) / 30f) * (1f - Smooth((bend - 35f) / 25f));
        return (by, sure, MathF.Abs(MathF.Asin(Math.Clamp(aside, -1f, 1f))) * Degrees);
    }

    private const float Degrees = 180f / MathF.PI;

    // The roll at each frame: as read where it is sure, evenly between elsewhere.
    public static float[] Even(IReadOnlyList<(float By, float Sure, float Off)> read, bool loop)
    {
        var count = read.Count;
        var by = new float[count];
        // The same turn said as the one nearest to the last that was sure.
        float? last = null;
        for (var f = 0; f < count; f++)
        {
            by[f] = read[f].By;
            if (last is { } near) by[f] -= MathF.Tau * MathF.Round((by[f] - near) / MathF.Tau);
            if (read[f].Sure > 0.3f) last = by[f];
        }
        if (last == null) return new float[count];
        var weight = read.Sum(r => r.Sure);
        var mean = Enumerable.Range(0, count).Sum(f => by[f] * read[f].Sure) / weight;
        var round = MathF.Tau * MathF.Round(mean / MathF.Tau);
        // The least of (off what is read)^2 * sure + (step from frame to frame)^2 * Stiff; a loop three times over, the middle one taken.
        const float Stiff = 0.35f;
        var closed = loop && count > 2 && MathF.Abs(by[count - 1] - by[0]) < MathF.PI;
        var whole = closed ? 3 * (count - 1) + 1 : count;
        int At(int k) => closed ? k % (count - 1) : k;
        var (c, d) = (new double[whole], new double[whole]);
        for (var k = 0; k < whole; k++)
        {
            double sure = read[At(k)].Sure + 1e-6, left = k > 0 ? Stiff : 0, right = k + 1 < whole ? Stiff : 0;
            var pivot = sure + left + right - (k > 0 ? left * c[k - 1] : 0);
            c[k] = right / pivot;
            d[k] = (sure * (by[At(k)] - round) + (k > 0 ? left * d[k - 1] : 0)) / pivot;
        }
        var x = new double[whole];
        for (var k = whole - 1; k >= 0; k--) x[k] = d[k] + (k + 1 < whole ? c[k] * x[k + 1] : 0);
        var from = closed ? count - 1 : 0;
        return [.. Enumerable.Range(0, count).Select(f => (float)x[from + f])];
    }

    // `frames`: local poses, changed in place. `which`: of leg_l, leg_r, arm_l, arm_r, null all. `share`: how much of it, by frame.
    public static List<RolledLimb> Mend(BodyRig rig, Pose[][] frames, bool loop, ICollection<string>? which = null, Func<int, float>? share = null)
    {
        var done = new List<RolledLimb>();
        if (frames.Length == 0 || rig.Why.Length > 0) return done;
        var bones = rig.Bones;
        foreach (var name in Names)
        {
            if (which != null && !which.Contains(name)) continue;
            var (upper, lower, end, front) = Of(rig, name);
            if (upper < 0 || lower < 0 || end < 0 || bones[lower].ParentIndex != upper) continue;
            var turns = new Quaternion[frames.Length];      // the upper bone's, world
            var along = new Vector3[frames.Length];
            var read = new (float By, float Sure, float Off)[frames.Length];
            for (var f = 0; f < frames.Length; f++)
            {
                Matrix4x4 World(int j)
                {
                    var m = frames[f][j].Matrix;
                    for (var up = bones[j].ParentIndex; up >= 0; up = bones[up].ParentIndex) m *= frames[f][up].Matrix;
                    return m;
                }
                var (a, b, e) = (World(upper), World(lower), World(end));
                turns[f] = BodyRig.Turn(a);
                along[f] = Vector3.Normalize(b.Translation - a.Translation);
                read[f] = Read(a.Translation, b.Translation, e.Translation, Vector3.Transform(front, turns[f] * Quaternion.Conjugate(rig.RestTurn[upper])));
            }
            float Worst(Func<int, float> off, out int at)
            {
                var worst = 0f;
                at = 0;
                for (var f = 0; f < frames.Length; f++) if (read[f].Sure > 0.5f && off(f) is var o && o > worst) (worst, at) = (o, f);
                return worst;
            }
            var before = Worst(f => read[f].Off, out var frame);
            if (before <= (name[0] == 'a' ? ElbowTakes : Fine)) continue;
            var by = Even(read, loop);
            if (name[0] == 'a') for (var f = 0; f < by.Length; f++) by[f] -= Math.Clamp(by[f], -ElbowTakes / Degrees, ElbowTakes / Degrees);
            var axis = Vector3.Normalize(Pose.Of(bones[lower].RestLocal).T);
            var rest = Quaternion.Conjugate(Pose.Of(bones[upper].RestLocal).R);
            var own = 0f;
            for (var f = 0; f < frames.Length; f++)
            {
                // The turn nearest to the frame's before: an arm overhead is at the seam between half round and half round.
                var its = BodyMath.TwistAbout(rest * frames[f][upper].R, axis);
                own = f == 0 ? its : its - 360f * MathF.Round((its - own) / 360f);
                by[f] = Math.Clamp(by[f], (MathF.Min(-Carried, own) - own) / Degrees, (MathF.Max(Carried, own) - own) / Degrees);
                by[f] *= share?.Invoke(f) ?? 1f;
                if (MathF.Abs(by[f]) < 1e-5f) continue;
                // About the bone's own way to the next, in its own axes: the joint below stays where it is.
                var turn = Quaternion.CreateFromAxisAngle(Vector3.Transform(along[f], Quaternion.Conjugate(turns[f])), by[f]);
                frames[f][upper] = frames[f][upper] with { R = Quaternion.Normalize(frames[f][upper].R * turn) };
                frames[f][lower] = frames[f][lower] with { R = Quaternion.Normalize(Quaternion.Conjugate(turn) * frames[f][lower].R) };
            }
            // The plane is the limb's own and stays: what is left is the roll that was not given.
            var after = Worst(f => MathF.Abs(MathF.Asin(Math.Clamp(MathF.Sin(read[f].By - by[f]) * Side(read[f]), -1f, 1f))) * Degrees, out _);
            if (by.Max(MathF.Abs) * Degrees > 0.5f) done.Add(new RolledLimb(name, before, frame, after, by.Max(MathF.Abs) * Degrees));
        }
        return done;
        // How far the lower bone stands out from the upper's line.
        static float Side((float By, float Sure, float Off) r) => MathF.Abs(MathF.Sin(r.By)) is var s && s > 1e-4f ? MathF.Min(MathF.Sin(r.Off / Degrees) / s, 1f) : 1f;
    }
}
