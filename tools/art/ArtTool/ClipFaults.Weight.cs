//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Does he weigh anything: where the body's middle (BodyMiddle, art.cfg [weight]) goes. Advice, told among what is
//  dull (ClipFaults.Dull.cs) and never as broken. The limits are those that 161 clips of people recorded keep:
//
//      fall      a jump comes down as fast as things fall      (recorded 0.7 to 1.9 times it: told past 2.2, under 0.3)
//      arc       in the air the middle keeps to one arc        (off it by 2 % of his height, 5 at most: past 7)
//      about     what turns in the air turns about the middle  (1 % of his height beside it: past 10)
//      over      who stands on one foot has his middle over it (3 to 14 % of his height beside it: past 15)
//      landing   the legs give under a jump that lands         (by 16 % of their length or more: under 8)
//
//  16 of them jump, 4 stand on one foot long enough and one turns over: over and about rest on little.
//  What did not tell typed clips from recorded ones is not here: arms that swing over hips that hardly move (who throws or
//  cheers in his place keeps them as still), in which order hips, chest and head are lowest after a landing (in one
//  frame, mostly), whether head and chest come later than the hands, and how evenly a turn keeps its swing as he curls.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static partial class ClipFaults
{
    private const float Falls = 9.81f;

    // Off, Land: he left the ground and came down in this clip. Rise: of his height, over the higher end.
    private sealed record Flight(int From, int To, bool Off, bool Land, float Rise, float Pull, float Aside, int Worst);

    // Unseen: the clip leaves going up and down to the game, in these frames.
    private static void Weights(Game game, Motion motion, List<Dull> found, out (float From, float To)? unseen)
    {
        unseen = null;
        int left = motion.Joint("leftupleg"), knee = motion.Joint("leftleg"), foot = motion.Joint("leftfoot");
        if (motion.Uneven || motion.Feet.Length < 2 || motion.Count < 6) return;
        var rig = RigImporter.BuildRig(motion.Model.Source, []);
        var middle = new BodyMiddle(game, motion.Model, new PoseBody(motion.Model, motion.Take.Mesh, rig));
        var models = motion.Poses.Select(pose => { var model = new JointPose[pose.Length]; AnimSampler.ModelPoses(rig.Parents, pose, model); return model; }).ToArray();
        var at = models.Select(m => Vector3.Transform(middle.At(m), motion.Take.Mesh.RootTransform)).ToArray();
        var (step, height) = (motion.Step, motion.Height);
        float Time(int f) => f * step;
        string Call(int f) => motion.Course.Call(Time(f));
        float Percent(float metres) => metres / height * 100f;

        foreach (var air in Flights(motion, at))
        {
            var long_ = (air.To - air.From) * step;
            if (air.Rise < 0.04f && MathF.Abs(air.Pull) < 0.3f * Falls && long_ >= 0.25f && !motion.Taken) unseen ??= (Time(air.From), Time(air.To));
            if (air.Rise < 0.06f || !air.Off || !air.Land || long_ < 0.2f) continue;
            var due = 2f * MathF.Sqrt(2f * air.Rise * height / Falls);
            var times = air.Pull / Falls;
            var said = FormattableString.Invariant($"he jumps {Percent(air.Rise * height):0} % of his height and is down after {long_:0.00} s, where it takes {due:0.00}: {(times > 1f ? $"pulled down {times:0.0} times as hard as things fall" : "he floats")}");
            // The time in the air as long as it takes, the rest as long as it was.
            var slower = FormattableString.Invariant($"marker up={Call(air.From)}; marker down={Call(air.To)}; length up={Time(air.From):0.00#}s down={Time(air.From) + due:0.00#}s");
            found.Add(times > 1f ? new Dull("fall", said, "recorded ones up to 1.9 times", times, 2.2f, false, Time(air.From), Time(air.To), slower)
                : new Dull("fall", said, "recorded ones 0.7 times or more", times, 0.3f, true, Time(air.From), Time(air.To), slower));
            found.Add(new Dull("arc", FormattableString.Invariant($"in the air his middle leaves the one arc a thrown body keeps to, by {Percent(air.Aside):0} % of his height at frame {Call(air.Worst)}"), "recorded ones 2 %, 5 at most", air.Aside / height, 0.07f, false, Time(air.From), Time(air.To), "weight"));
            if (BesideMiddle(motion, at, air.From, air.To) is { } beside)
                found.Add(new Dull("about", FormattableString.Invariant($"in the air he turns about a place {Percent(beside):0} % of his height beside his middle"), "a recorded one 1 %", beside / height, 0.1f, false, Time(air.From), Time(air.To), "weight"));
            // How far the hips go on down in the time a landing takes.
            var last = Math.Min(motion.Count - 1, air.To + (int)(0.7f / step));
            if (left < 0 || knee < 0 || foot < 0 || air.Rise < 0.1f || (last - air.To) * step < 0.25f || motion.Feet.Min(o => o.Low[air.To]) > 0.03f * height) continue;
            var leg = Vector3.Distance(motion.Rest[left], motion.Rest[knee]) + Vector3.Distance(motion.Rest[knee], motion.Rest[foot]);
            var gives = (motion.At[air.To][motion.Hips].Y - Enumerable.Range(air.To, last - air.To + 1).Min(f => motion.At[f][motion.Hips].Y)) / leg;
            found.Add(new Dull("landing", FormattableString.Invariant($"he lands and his legs give by {gives * 100f:0} % of their length"), "recorded ones 16 % or more", gives, 0.08f, true, Time(air.To), Time(last), "weight"));
        }

        // Who goes somewhere is allowed to fall that way.
        if (motion.Feet.Length != 2 || motion.Travels || motion.Course.Loop || motion.Belt.Length() > 0f) return;
        var worst = (Far: -1f, From: 0, To: 0, Name: "");
        foreach (var on in motion.Feet)
        {
            var other = motion.Feet.First(o => o != on);
            bool Alone(int f) => on.Low[f] < 0.03f * height && other.Low[f] > 0.05f * height && (f == 0 || Vector3.Distance(on.Middle[f], on.Middle[f - 1]) < 0.25f * height * step);
            foreach (var (from, to) in Runs(motion.Count, Alone).Where(r => (r.To - r.From) * step >= 0.4f && r.From * step > 0.05f))
            {
                var far = Enumerable.Range(from, to - from + 1).Select(f => Motion.Flat(at[f] - on.Middle[f]).Length()).Order().ElementAt((to - from) / 2);
                if (far > worst.Far) worst = (far, from, to, Of(on));
            }
        }
        if (worst.Far >= 0f)
            found.Add(new Dull("over", FormattableString.Invariant($"he stands on {worst.Name} and his middle is {Percent(worst.Far):0} % of his height beside it: he would fall over"), "recorded ones 3 to 14 %", worst.Far / height, 0.15f, false, Time(worst.From), Time(worst.To), "weight"));
    }

    // Where nothing of him is on the ground.
    private static IEnumerable<Flight> Flights(Motion motion, Vector3[] at)
    {
        var (step, height) = (motion.Step, motion.Height);
        // His trunk and his head are thick: whoever lies or rolls on them has their joints well over the ground.
        var thick = new float[motion.Rest.Length];
        foreach (var name in new[] { "hips", "spine", "spine1", "spine2", "neck", "head", "leftarm", "rightarm" }) if (motion.Joint(name) is >= 0 and var j) thick[j] = 0.1f * height;
        var up = Enumerable.Range(0, motion.Count).Select(f => MathF.Min(motion.Feet.Min(o => o.Low[f]), motion.At[f].Select((p, j) => p.Y - thick[j]).Min() - motion.Ground)).ToArray();
        foreach (var (first, last) in Runs(motion.Count, f => up[f] > 0.02f * height))
        {
            if ((last - first + 1) * step < 0.15f || up[first..(last + 1)].Max() < 0.04f * height) continue;
            var (from, to) = (Math.Max(first - 1, 0), Math.Min(last + 1, motion.Count - 1));
            if (to - from < 4) continue;
            var its = at[from..(to + 1)];
            var off = Off(its, out var bent);
            var worst = Enumerable.Range(0, off.Length).MaxBy(i => off[i].LengthSquared());
            yield return new Flight(from, to, first > 0, last < motion.Count - 1, (its.Max(p => p.Y) - MathF.Max(its[0].Y, its[^1].Y)) / height, -2f * bent.Y / (step * step), off[worst].Length(), from + worst);
        }
    }

    // What is left of a way when the nearest arc is taken from it; bent: the arc's bend, a frame a frame.
    private static Vector3[] Off(Vector3[] way, out Vector3 bent)
    {
        var half = (way.Length - 1) * 0.5f;
        var square = Enumerable.Range(0, way.Length).Average(i => (i - half) * (i - half));
        var (mean, slope, curve, all, odd) = (Vector3.Zero, Vector3.Zero, Vector3.Zero, 0f, 0f);
        for (var i = 0; i < way.Length; i++)
        {
            var (t, q) = (i - half, (i - half) * (i - half) - square);
            (mean, slope, curve, all, odd) = (mean + way[i] / way.Length, slope + way[i] * t, curve + way[i] * q, all + q * q, odd + t * t);
        }
        (slope, curve) = (slope / odd, curve / all);
        bent = curve;
        return [.. way.Select((p, i) => p - mean - slope * (i - half) - curve * ((i - half) * (i - half) - square))];
    }

    // How far from the middle that place of the body is which keeps to an arc while he turns; null: he hardly turns.
    private static float? BesideMiddle(Motion motion, Vector3[] at, int from, int to)
    {
        var turns = Enumerable.Range(from, to - from + 1).Select(f => motion.Turned(f, motion.Hips)).ToArray();
        var sum = Vector3.Zero;
        for (var i = 1; i < turns.Length; i++)
        {
            var turn = turns[i] * Quaternion.Conjugate(turns[i - 1]);
            var axis = new Vector3(turn.X, turn.Y, turn.Z) * (turn.W < 0f ? -1f : 1f);
            if (axis.LengthSquared() > 1e-12f) sum += Vector3.Normalize(axis) * Between(turns[i], turns[i - 1]);
        }
        if (sum.Length() < 150f) return null;
        // The middle's way is that place's arc and an arm the hips turn: the arm that explains it best.
        var way = Off(at[from..(to + 1)], out _);
        var arms = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ }.Select(e => Off([.. turns.Select(t => Vector3.Transform(e, t))], out _)).ToArray();
        float Dot(Vector3[] a, Vector3[] b) => a.Zip(b, Vector3.Dot).Sum();
        var least = 1e-3f * arms.Sum(a => Dot(a, a));
        var m = Matrix4x4.Identity;
        for (var r = 0; r < 3; r++) for (var c = 0; c < 3; c++) m[r, c] = Dot(arms[r], arms[c]) + (r == c ? least : 0f);
        if (!Matrix4x4.Invert(m, out var inverse)) return null;
        var arm = Vector3.Transform(Vector3.TransformNormal(new Vector3(Dot(arms[0], way), Dot(arms[1], way), Dot(arms[2], way)), inverse), turns[0]);
        var about = Vector3.Normalize(sum);
        return (arm - about * Vector3.Dot(arm, about)).Length();
    }
}
