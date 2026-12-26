//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  An arm that no person has (People.cs), turned back to where recorded ones are, with the hand left where it is: `clip`'s step `natural arm_r 3..12`,
//  and what `check` tries before it names that step.
//
//  Three things are free in a frame: the elbow swung round the line from shoulder to hand (the hand keeps its place and its way), the hand
//  turned about the forearm, the wrist straightened. Of each a few values are looked at, and of all frames that way taken that is nearest to
//  people, changes least and goes on evenly. A hand turned takes what it holds with it, so swinging the elbow is cheaper.
//

using System.Numerics;
using MeshConvert.Hands;
using MeshConvert.Joints;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public static class NaturalArm
{
    private static readonly float[] Swings = [-75f, -60f, -45f, -30f, -15f, 0f, 15f, 30f, 45f, 60f, 75f], Turns = [-105f, -90f, -75f, -60f, -45f, -30f, -15f, 0f, 15f, 30f, 45f, 60f, 75f, 90f, 105f], Bends = [1f, 0.6f, 0.25f];
    private const float Free = 9f;                      // degrees from the nearest recorded one that ask for nothing

    // Swing, Turn: degrees, the most of all frames. Bend: how much of the wrist's bend is left at least.
    public readonly record struct Change(float Swing, float Turn, float Bend)
    {
        public string Says(string side) => string.Join(", ", new[]
        {
            MathF.Abs(Swing) >= 3f ? FormattableString.Invariant($"the {side} elbow swung {MathF.Abs(Swing):0} degrees round the line from shoulder to hand, the hand where it was") : "",
            MathF.Abs(Turn) >= 3f ? FormattableString.Invariant($"the hand turned {MathF.Abs(Turn):0} degrees about the forearm, and what it holds with it") : "",
            Bend < 0.95f ? FormattableString.Invariant($"its wrist {(1f - Bend) * 100f:0} % straighter") : "",
        }.Where(s => s.Length > 0));
    }

    // frames: each joint against its parent; those with a weight are changed (a copy of the frame). gait: beside recorded walks and runs too.
    public static Change Mend(People people, BodyRig rig, ReadOnlySpan<int> parents, JointPose[][] frames, int side, bool gait, bool loop, Func<int, float> weight, bool elbowOnly = false)
    {
        var (limb, up) = (side == 0 ? rig.Left : rig.Right, parents.ToArray());
        int[] asked = [.. Enumerable.Range(0, People.Pairs.Length).Where(p => People.Pairs[p].Limb == "arm" && People.Pairs[p].Place != "collar")];
        var values = (from s in Swings from t in elbowOnly ? [0f] : Turns from b in elbowOnly ? [1f] : Bends select (Swing: s, Turn: t, Bend: b)).ToArray();
        var own = values.Select(v => MathF.Pow(v.Swing / 45f, 2f) + 1.5f * MathF.Pow(v.Turn / 45f, 2f) + (1f - v.Bend)).ToArray();
        // What each of them costs in each frame that is looked at.
        int[] at = [.. Enumerable.Range(0, frames.Length).Where(f => weight(f) > 0f)];
        if (at.Length == 0) return new(0f, 0f, 1f);
        var costs = Parallel.Select(at, f =>
        {
            var world = Worlds(up, frames[f]);
            var cost = new float[values.Length];
            for (var v = 0; v < values.Length; v++)
            {
                var row = People.Rows(rig, Turned(limb, world, up, values[v].Swing, values[v].Turn, values[v].Bend));
                cost[v] = own[v];
                foreach (var pair in asked)
                    foreach (var among in gait && People.Pairs[pair].Gait ? new[] { false, true } : [false])
                        if (people.Off(pair, side == 0 ? row.Left : row.Right, among) is var off && off > Free) cost[v] += MathF.Pow((off - Free) / 5f, 2f);
            }
            return cost;
        });
        // The evenest way through all frames; of a loop the middle one of three rounds.
        var round = loop && at.Length == frames.Length ? 3 : 1;
        var (steps, count) = (at.Length * round, values.Length);
        var from = new short[steps][];
        var best = (float[])costs[0].Clone();
        for (var i = 1; i < steps; i++)
        {
            var (next, way) = (new float[count], from[i] = new short[count]);
            for (var v = 0; v < count; v++)
            {
                var (least, by) = (float.MaxValue, 0);
                for (var w = 0; w < count; w++)
                {
                    var (s, t, b) = ((values[v].Swing - values[w].Swing) / 15f, (values[v].Turn - values[w].Turn) / 15f, (values[v].Bend - values[w].Bend) * 3f);
                    if (best[w] + 0.6f * (s * s + t * t + b * b) is var sum && sum < least) (least, by) = (sum, w);
                }
                (next[v], way[v]) = (least + costs[i % at.Length][v], (short)by);
            }
            best = next;
        }
        var chosen = new Vector3[steps];
        for (var (i, v) = (steps - 1, Array.IndexOf(best, best.Min())); i >= 0; i--)
        {
            chosen[i] = new(values[v].Swing, values[v].Turn, values[v].Bend);
            if (i > 0) v = from[i][v];
        }
        // From one of the few values to the next it goes softly.
        var most = new Change(0f, 0f, 1f);
        var first = at.Length * (round / 2);
        for (var k = 0; k < at.Length; k++)
        {
            var (sum, all) = (Vector3.Zero, 0f);
            for (var d = -4; d <= 4; d++)
            {
                var share = MathF.Exp(-d * d / 8f);
                (sum, all) = (sum + share * chosen[Math.Clamp(first + k + d, 0, steps - 1)], all + share);
            }
            var (f, its) = (at[k], sum / all);
            var by = weight(f);
            var (swing, turn, bend) = (its.X * by, its.Y * by, 1f + (its.Z - 1f) * by);
            most = new(MathF.Abs(swing) > MathF.Abs(most.Swing) ? swing : most.Swing, MathF.Abs(turn) > MathF.Abs(most.Turn) ? turn : most.Turn, MathF.Min(most.Bend, bend));
            frames[f] = Put(limb, up, frames[f], world => Turned(limb, world, up, swing, turn, bend));
        }
        return most;
    }

    // A pose with the arm's three joints turned as `into` has them in the world. What hangs between them on another bone, as a roll bone, goes as it did.
    public static JointPose[] Put(Limb limb, int[] parents, JointPose[] pose, Func<Matrix4x4[], Matrix4x4[]> into)
    {
        var world = into(Worlds(parents, pose));
        pose = (JointPose[])pose.Clone();
        foreach (var j in new[] { limb.Upper, limb.Fore, limb.Hand })
            pose[j].Rotation = Quaternion.Normalize(Quaternion.Conjugate(BodyRig.Turn(world[parents[j]])) * BodyRig.Turn(world[j]));
        return pose;
    }

    public static Matrix4x4[] Worlds(int[] parents, JointPose[] pose)
    {
        var model = new JointPose[pose.Length];
        AnimSampler.ModelPoses(parents, pose, model);
        return [.. model.Select(m => Matrix4x4.CreateFromQuaternion(m.Rotation) * Matrix4x4.CreateTranslation(m.Translation))];
    }

    // The arm's three joints turned; the rest stays, the fingers too, for nothing here is read off them.
    public static Matrix4x4[] Turned(Limb limb, Matrix4x4[] world, int[] parents, float swing, float turn, float bend)
    {
        var its = (Matrix4x4[])world.Clone();
        var (shoulder, elbow, hand) = (world[limb.Upper].Translation, world[limb.Fore].Translation, world[limb.Hand].Translation);
        var round = Quaternion.CreateFromAxisAngle(Vector3.Normalize(hand - shoulder), swing * (MathF.PI / 180f));
        elbow = shoulder + Vector3.Transform(elbow - shoulder, round);
        var along = Vector3.Normalize(hand - elbow);
        // The wrist's bend: from the way the hand points to the way the forearm does.
        var way = BodyRig.Turn(world[limb.Hand]);
        var straight = HandMath.Between(HandRig.Out(world[limb.Hand], limb.Fingers!.Along), along);
        way = Quaternion.Slerp(Quaternion.Identity, straight, 1f - bend) * way;
        var about = Quaternion.CreateFromAxisAngle(along, turn * (MathF.PI / 180f));
        // The forearm takes two thirds of the hand's turn, as its skin does.
        var part = Quaternion.CreateFromAxisAngle(along, turn * (MathF.PI / 180f) * 2f / 3f);
        Put(limb.Upper, round * BodyRig.Turn(world[limb.Upper]), shoulder);
        Put(limb.Fore, part * round * BodyRig.Turn(world[limb.Fore]), elbow);
        Put(limb.Hand, about * way, hand);
        return its;

        void Put(int joint, Quaternion q, Vector3 p) => its[joint] = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(p);
    }
}
