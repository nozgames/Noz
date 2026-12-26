//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  How a thing lies in the fist, asked of the arm that has to carry it. A grip that is wrong once bends the wrist the same way in every clip: whoever made
//  them pointed the thing where it had to point, and the hand had to follow. So what several clips of a mesh have alike at one hand (People.cs) is told
//  once, as the grip's, with the turn of the thing in the hand that brings the arm back to where people have theirs, tried on all of those clips.
//
//  A thing with a shaft can be turned end for end, lean across the palm by some 30 degrees and be rolled about its length; it goes on through the palm at the same
//  place. Turned so, and the hand turned the other way with it, the thing is in every frame where it was. That is `clip`'s step `regrip`.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.Hands;
using MeshConvert.Joints;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// What hangs on a hand: its shaft (the way to its farther end) and where it goes through the palm, in the hand's own frame. No shaft: it is as wide as long.
public sealed record HeldThing(string Name, int Side, Vector3 Shaft, Vector3 Palm, Quaternion Turn, Vector3 At)
{
    public bool Long => Shaft != Vector3.Zero;

    public static HeldThing? Of(Motion motion, BodyRig rig, Matrix4x4[] rest, int side)
    {
        var (mesh, limb) = (motion.Take.Mesh, side == 0 ? rig.Left : rig.Right);
        if (limb.Fingers == null) return null;
        HeldThing? best = null;
        var most = 0f;
        foreach (var prop in motion.Model.Source.PropBindings)
        {
            var bone = prop.Bone == null ? -1 : Array.IndexOf(mesh.JointNames, prop.Bone);
            var on = bone;
            while (on >= 0 && on != limb.Hand) on = mesh.Parents[on];
            if (on < 0 || prop.Mesh.Vertices.Count == 0) continue;
            var local = prop.Local * Rigid(rest[bone]) * Back(rest[limb.Hand]);
            Vector3[] at = [.. prop.Mesh.Vertices.Select(v => Vector3.Transform(v, local))];
            var (axis, size, across) = Longest(at);
            if (size <= most) continue;
            most = size;
            Matrix4x4.Decompose(local, out _, out var turn, out var place);
            var middle = at.Aggregate(Vector3.Zero, (a, b) => a + b) / at.Length;
            // Where the hand's middle is nearest to it.
            var hand = limb.Fingers.Along * 0.4f * (limb.Fingers.KnuckleSpan > 0f ? limb.Fingers.KnuckleSpan : 0f);
            var palm = middle + axis * Vector3.Dot(hand - middle, axis);
            var (up, down) = (at.Max(p => Vector3.Dot(p - palm, axis)), at.Max(p => -Vector3.Dot(p - palm, axis)));
            best = new(prop.Name, side, size < 1.4f * across ? Vector3.Zero : up >= down ? axis : -axis, palm, Quaternion.Normalize(turn), place);
        }
        return best;
    }

    public static Matrix4x4 Rigid(Matrix4x4 m) => Matrix4x4.CreateFromQuaternion(BodyRig.Turn(m)) * Matrix4x4.CreateTranslation(m.Translation);
    private static Matrix4x4 Back(Matrix4x4 m) => Matrix4x4.Invert(Rigid(m), out var back) ? back : Matrix4x4.Identity;

    // The way it is longest, how long, and how wide across that, a head at one end counted for little.
    private static (Vector3 Axis, float Size, float Across) Longest(Vector3[] at)
    {
        var middle = at.Aggregate(Vector3.Zero, (a, b) => a + b) / at.Length;
        var way = at.Select(p => p - middle).MaxBy(d => d.LengthSquared());
        for (var i = 0; i < 16; i++)
            if (at.Aggregate(Vector3.Zero, (sum, p) => sum + (p - middle) * Vector3.Dot(p - middle, way)) is var next && next.LengthSquared() > 1e-14f) way = Vector3.Normalize(next);
        way = way.LengthSquared() > 1e-10f ? Vector3.Normalize(way) : Vector3.UnitY;
        return (way, at.Max(p => Vector3.Dot(p - middle, way)) - at.Min(p => Vector3.Dot(p - middle, way)), 2f * MathF.Sqrt(3f * at.Average(p => (p - middle - way * Vector3.Dot(p - middle, way)).LengthSquared())));
    }

    // As it lies in the fist once the hand is turned so against it, for a `prop` of a mesh or `held=`.
    public (Vector3 At, Vector3 Turn) Turned(Quaternion by)
    {
        var back = Quaternion.Conjugate(by);
        return (Palm + Vector3.Transform(At - Palm, back), RigImporter.ToEulerXyz(Quaternion.Normalize(back * Turn)));
    }
}

// The turn of a hand against what it holds. Lean and Roll in degrees.
public readonly record struct Regrip(bool Flip, float Lean, float Roll, Quaternion Turn)
{
    public static readonly Regrip None = new(false, 0f, 0f, Quaternion.Identity);
    public bool Is => Flip || Lean != 0f || Roll != 0f;
    public float Much => (Flip ? 60f : 0f) + MathF.Abs(Lean) + 0.5f * MathF.Abs(Roll);
    public string Says => string.Join(", ", new[] { Flip ? "end for end" : "", Lean != 0f ? FormattableString.Invariant($"leaning {MathF.Abs(Lean):0} degrees across the palm") : "", Roll != 0f ? FormattableString.Invariant($"rolled {MathF.Abs(Roll):0} degrees about its length") : "" }.Where(s => s.Length > 0));

    public static IEnumerable<Regrip> All(HeldThing thing, Hand hand, float roll = 30f)
    {
        var palm = hand.Volar - thing.Shaft * Vector3.Dot(hand.Volar, thing.Shaft);
        palm = palm.LengthSquared() > 1e-4f ? Vector3.Normalize(palm) : Vector3.Normalize(Vector3.Cross(thing.Shaft, hand.Along));
        foreach (var flip in new[] { false, true })
            foreach (var lean in new[] { 0f, -15f, 15f, -30f, 30f })
                for (var by = -180f + roll; by <= 180f; by += roll)
                    yield return new(flip, lean, by, Quaternion.Normalize(Quaternion.CreateFromAxisAngle(palm, (lean + (flip ? 180f : 0f)) * MathF.PI / 180f) * Quaternion.CreateFromAxisAngle(thing.Shaft, by * MathF.PI / 180f)));
    }
}

public sealed record Grip(int Side, string Thing, string[] Clips, string Says, string Step)
{
    public string Hand => Side == 0 ? "left" : "right";
    public bool Has(string clip, ClipFault fault) => fault.Kind == "people.arm" && fault.What.Contains($"the {Hand} ", StringComparison.Ordinal) && Clips.Contains(clip);
}

public static class Grips
{
    private const float Alike = 20f;                    // degrees of wrist and forearm within which two clips have the same grip
    private static readonly float[] Swings = [-60f, -40f, -20f, 0f, 20f, 40f, 60f];
    private static readonly ConditionalWeakTable<Model, Grip[]> _known = [];

    // Of all clips this mesh plays; those that are read already are not read again.
    public static Grip[] Of(Studio studio, Motion motion, IReadOnlyList<Motion>? read = null) => _known.GetValue(motion.Model, model => Find(studio, model, read ?? [motion]));

    private static Grip[] Find(Studio studio, Model model, IReadOnlyList<Motion> read)
    {
        if (People.Of(studio.Game, out _) is not { } people) return [];
        string[] played = [.. model.Played.Distinct()];
        var motions = Together.Of(played.Length, i =>
        {
            var clip = played[i];
            if (read.FirstOrDefault(m => m.Take.Reference.Name == clip && !m.Taken) is { } had) return had;
            try { return Motion.Of(studio, model, clip, new Args([], studio.Game.Root)); }
            catch (ArtException) { return null; }
        }).OfType<Motion>().Where(m => m.Take.Mesh.JointCount > 0).ToArray();
        var its = Together.Of(motions.Length, i => ClipFaults.Peopled(studio.Game, motions[i]));
        var found = new List<Grip>();
        for (var side = 0; side < 2; side++)
        {
            var bent = motions.Zip(its).SelectMany(p => p.Second.Arms.Where(a => a.Side == side && a.Sure).Select(a => (Motion: p.First, Arm: a))).ToArray();
            if (bent.Length > 1 && Told(people, bent, side) is { } grip) found.Add(grip);
        }
        return [.. found];
    }

    // The most of these that have the hand on the forearm alike.
    private static (Motion Motion, ArmOff Arm)[] Same((Motion Motion, ArmOff Arm)[] bent) => bent.Select(b => bent.Where(o =>
        MathF.Abs(o.Arm.Bend - b.Arm.Bend) < Alike && MathF.Abs(o.Arm.Aside - b.Arm.Aside) < Alike && MathF.Abs(o.Arm.Turn - b.Arm.Turn) < 1.5f * Alike).ToArray()).MaxBy(g => g.Length)!;

    private static Grip? Told(People people, (Motion Motion, ArmOff Arm)[] bent, int side)
    {
        var (rig, bones) = ClipFaults.BodyOf(bent[0].Motion.Take.Mesh);
        var thing = HeldThing.Of(bent[0].Motion, rig, [.. bones.Select(b => b.Model)], side);
        var (limb, name) = (side == 0 ? rig.Left : rig.Right, side == 0 ? "left" : "right");
        if (limb.Fingers == null) return null;
        var alike = Same(bent);
        static string Name((Motion Motion, ArmOff Arm) one) => one.Motion.Take.Reference.Name;
        if (thing is not { Long: true })
        {
            if (alike.Length < 3) return null;
            string[] its = [.. alike.Select(Name)];
            return new(side, thing?.Name ?? "", its, How(its, alike) + (thing == null ? $"; nothing it is known to hold: what the game's code puts there stands in art.cfg [held] {bent[0].Motion.Model.Name} = <mesh> on {rig.Short[limb.Hand]}, then the grip is tried too" : $"; {thing.Name} has no shaft that could be turned in the fist"), "");
        }
        // The frames that are off, some of each clip, and as many of its whole length: a turn that mends the carry and breaks the throw is none.
        IEnumerable<float> Times((Motion Motion, ArmOff Arm) a, int count) => Enumerable.Range(0, count).SelectMany(i => new[] { a.Arm.From + (a.Arm.To - a.Arm.From) * (i + 0.5f) / count, a.Motion.Course.Length * (i + 0.5f) / count });
        var samples = bent.SelectMany(a => Times(a, Math.Clamp(48 / bent.Length, 3, 8)).Select(t => (Clip: Name(a), World: ClipFaults.WorldAt(a.Motion, t)))).ToArray();
        var best = Best(people, rig, limb, thing, side, [.. samples.Select(s => s.World)], out _, out _);
        // That one in every frame a tenth of a second apart.
        samples = [.. bent.SelectMany(a => Enumerable.Range(0, Math.Clamp((int)(a.Motion.Course.Length * 10f), 2, 60)).Select(i => i * 0.1f).Select(t => (Name(a), ClipFaults.WorldAt(a.Motion, t))))];
        var after = Parallel.Select(samples, s => Least(people, rig, limb, thing.Palm, side, s.World, best.Turn));
        // For longer than one goes through it.
        string[] left = [.. Enumerable.Range(1, samples.Length - 1).Where(i => after[i] > 1f && after[i - 1] > 1f && samples[i].Clip == samples[i - 1].Clip).Select(i => samples[i].Clip).Distinct()];
        var mended = bent.Where(b => !left.Contains(Name(b))).ToArray();
        var works = best.Is && mended.Length > 1 && mended.Length * 2 >= bent.Length;
        if (!works && alike.Length < 2) return null;
        var all = bent.Where(b => alike.Contains(b) || works && mended.Contains(b)).ToArray();
        string[] clips = [.. all.Select(Name)];
        left = [.. left.Intersect(clips)];
        var says = $"{How(clips, all)}, to have {thing.Name} point where it does; its longer end leaves the fist at the {(Vector3.Dot(thing.Shaft, limb.Fingers.Radial) > 0f ? "thumb" : "little finger")}'s side";
        if (!works) return new(side, thing.Name, clips, $"{says}; no turn of it in the fist brings the arm back in most of them", "");
        var (at, turn) = thing.Turned(best.Turn);
        var step = FormattableString.Invariant($"regrip arm_{name[0]} turn={T(RigImporter.ToEulerXyz(best.Turn))} at={T(thing.Palm)}");
        return new(side, thing.Name, clips, FormattableString.Invariant($"{says}. Turned in the fist {best.Says}, and the hand turned with it so that it points where it did, tried on all of them: {(left.Length == 0 ? "in none is the arm off any more" : $"still off in {Look.Few(left, 6)}")}. {(bent[0].Motion.Model.Held.Length > 0 ? $"`held=` or art.cfg [held]: {thing.Name} on {rig.Short[limb.Hand]} at {S(at)} turn {S(turn)}" : $"In the mesh: `prop {thing.Name}` on the hand's bone position {S(at)} rotation {S(turn)}")}; then every clip in which it is held, by the step"), step);

        string How(string[] clips, (Motion Motion, ArmOff Arm)[] of)
        {
            var middle = of.OrderBy(a => a.Arm.Off).ElementAt(of.Length / 2).Arm;
            return FormattableString.Invariant($"the same in {clips.Length} clips ({Look.Few(clips, 12)}): {(thing == null ? "the pose of the hand, not the clip" : "the grip, not the clip")}: the {name} wrist bent {MathF.Abs(middle.Bend):0} {(middle.Bend < 0f ? "back" : "toward the palm")} and {MathF.Abs(middle.Aside):0} toward the {(middle.Aside < 0f ? "little finger" : "thumb")}, the forearm turned palm {(middle.Turn < 0f ? "down" : "up")} {MathF.Abs(middle.Turn):0}, about {middle.Off:0} degrees from every one of {people.Count} recorded clips");
        }
        static string S(Vector3 v) => FormattableString.Invariant($"{v.X:0.#####} {v.Y:0.#####} {v.Z:0.#####}");
        static string T(Vector3 v) => FormattableString.Invariant($"{v.X:0.####},{v.Y:0.####},{v.Z:0.####}");
    }

    // The turn that brings these arms nearest to people. before, after: of each how far it is past what is allowed, 1: at it.
    public static Regrip Best(People people, BodyRig rig, Limb limb, HeldThing thing, int side, Matrix4x4[][] worlds, out float[] before, out float[] after)
    {
        var all = Regrip.All(thing, limb.Fingers!).Prepend(Regrip.None).ToArray();
        var costs = Parallel.Select(all, grip => worlds.Select(w => Least(people, rig, limb, thing.Palm, side, w, grip.Turn)).ToArray());
        var best = Enumerable.Range(0, all.Length).MinBy(i => costs[i].Sum(c => MathF.Max(c - 0.8f, 0f)) / worlds.Length + 0.0015f * all[i].Much);
        (before, after) = (costs[0], costs[best]);
        return all[best];
    }

    // The most any pair is past what is allowed, with the elbow where it is least.
    private static float Least(People people, BodyRig rig, Limb limb, Vector3 palm, int side, Matrix4x4[] world, Quaternion turn) => Swings.Min(s => Past(people, rig, side, Held(limb, world, turn, palm, s)));

    public static float Past(People people, BodyRig rig, int side, Matrix4x4[] world) => Past(people, rig, side, world, out _);

    // off: of that pair, in degrees from the nearest recorded pose.
    public static float Past(People people, BodyRig rig, int side, Matrix4x4[] world, out float off)
    {
        off = 0f;
        var rows = People.Rows(rig, world);
        var (row, most) = (side == 0 ? rows.Left : rows.Right, 0f);
        for (var pair = 0; pair < People.Pairs.Length; pair++)
        {
            if (People.Pairs[pair].Limb != "arm" || People.Pairs[pair].Place == "collar") continue;
            var (looks, fails) = people.Limits(pair, false);
            if (people.Off(pair, row, false) is var far && far / (People.Pairs[pair].Sure ? fails : looks) is var past && past > most) (most, off) = (past, far);
        }
        return most;
    }

    // The hand turned about the palm (turn, palm: in its own frame), and the arm brought after it: shoulder and lengths as they are, the elbow swung by that many degrees.
    public static Matrix4x4[] Held(Limb limb, Matrix4x4[] world, Quaternion turn, Vector3 palm, float swing)
    {
        var was = BodyRig.Turn(world[limb.Hand]);
        var hand = Quaternion.Normalize(was * turn);
        return Reach(limb, world, hand, world[limb.Hand].Translation + Vector3.Transform(palm, was) - Vector3.Transform(palm, hand), swing);
    }

    public static Matrix4x4[] Reach(Limb limb, Matrix4x4[] world, Quaternion hand, Vector3 to, float swing)
    {
        var its = (Matrix4x4[])world.Clone();
        var (shoulder, elbow, wrist) = (world[limb.Upper].Translation, world[limb.Fore].Translation, world[limb.Hand].Translation);
        var (a, b) = (Vector3.Distance(shoulder, elbow), Vector3.Distance(elbow, wrist));
        var way = to - shoulder;
        var far = Math.Clamp(way.Length(), MathF.Abs(a - b) * 1.01f + 1e-5f, (a + b) * 0.999f);
        way = Vector3.Normalize(way);
        to = shoulder + way * far;
        var along = (a * a - b * b + far * far) / (2f * far);
        Vector3 Out(Vector3 from, Vector3 on) => from - on * Vector3.Dot(from, on);
        var old = Vector3.Normalize(wrist - shoulder);
        var bend = Vector3.Transform(Out(elbow - shoulder, old), HandMath.Between(old, way));
        bend = Out(bend, way);
        bend = Vector3.Transform(bend.LengthSquared() > 1e-10f ? Vector3.Normalize(bend) : Vector3.Normalize(Out(-Vector3.UnitY, way)), Quaternion.CreateFromAxisAngle(way, swing * MathF.PI / 180f));
        var now = shoulder + way * along + bend * MathF.Sqrt(MathF.Max(a * a - along * along, 0f));
        // Each bone goes with its length and with the plane of the elbow.
        var (plane, plane2) = (Vector3.Cross(elbow - shoulder, wrist - elbow), Vector3.Cross(now - shoulder, to - now));
        Quaternion Turned(Vector3 from, Vector3 into) => plane.LengthSquared() < 1e-10f || plane2.LengthSquared() < 1e-10f ? HandMath.Between(Vector3.Normalize(from), Vector3.Normalize(into)) : Frame(into, plane2) * Quaternion.Conjugate(Frame(from, plane));
        Put(limb.Upper, Turned(elbow - shoulder, now - shoulder) * BodyRig.Turn(world[limb.Upper]), shoulder);
        Put(limb.Fore, Turned(wrist - elbow, to - now) * BodyRig.Turn(world[limb.Fore]), now);
        Put(limb.Hand, hand, to);
        return its;

        void Put(int joint, Quaternion q, Vector3 p) => its[joint] = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(p);
        static Quaternion Frame(Vector3 x, Vector3 z)
        {
            (x, z) = (Vector3.Normalize(x), Vector3.Normalize(z));
            var y = Vector3.Cross(z, x);
            return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f)));
        }
    }
}
