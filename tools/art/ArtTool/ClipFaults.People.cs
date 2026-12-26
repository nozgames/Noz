//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Does he move as people do: every joint of a clip beside the recorded clips the game names (People.cs), told for a limb at a time. What belongs
//  together and is beyond every recording is broken; what only nobody recorded, or an arm that no recorded walk or run has, is advice like
//  what is strained, for it may be a motion that is not among them. Where there are recordings they take the place of
//  the fixed limits of what is usual (People.Covered); what no body can do stays broken without them.
//
//  How far from people a clip may be on purpose stands with its other limits: `limits = people.arm 60 (a spell no person casts)`; for a joint alone and for all
//  clips of a body, `[motion ogre] limits = people.hip off (he crouches deeper than a person)`.
//

using System.Numerics;
using System.Runtime.CompilerServices;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Rig;

namespace NoZ.Art;

// Why: nothing was looked at, and why. Of: how many recordings it was held against.
public sealed record Peopled(List<ClipFault> Broken, List<ClipFault> Unusual, string Why, int Of)
{
    public List<ArmOff> Arms = [];                      // how the hand is on the forearm where an arm is told

    public static Peopled None(string why) => new([], [], why, 0);
}

// Bend, Aside: the wrist toward the palm and the thumb; Turn: the palm up. Off: degrees from people. From, To: seconds.
public readonly record struct ArmOff(int Side, bool Sure, float Bend, float Aside, float Turn, float Off, float From, float To);

public static partial class ClipFaults
{
    private static readonly string[] OwnPeople = [.. People.Limbs.Concat(People.Pairs.Select(p => p.Place)).Distinct().Select(l => "people." + l)];
    private static readonly ConditionalWeakTable<Motion, Peopled> _peopled = [];

    // The skeleton of a clip's mesh, and its bones at rest.
    public static (BodyRig Rig, RigBone[] Bones) BodyOf(SkinnedMesh mesh)
    {
        var (skin, rest) = (new Matrix4x4[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        mesh.ComputeSkin(mesh.RestPose, rest, skin);
        RigBone[] bones = [.. Enumerable.Range(0, mesh.JointCount).Select(j => new RigBone { Name = mesh.JointNames[j], ParentIndex = mesh.Parents[j], Model = rest[j] })];
        return (BodyRig.Find(bones), bones);
    }

    private static Matrix4x4[][] Worlds(Motion motion, int count, float step)
    {
        var mesh = motion.Take.Mesh;
        var world = new Matrix4x4[count][];
        var (pose, offsets, skin) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        for (var i = 0; i < count; i++)
        {
            motion.Take.Sample(MathF.Min(i * step, motion.Course.Length), pose, offsets);
            mesh.ComputeSkin(pose, world[i] = new Matrix4x4[mesh.JointCount], skin);
        }
        return world;
    }

    public static Matrix4x4[] WorldAt(Motion motion, float time)
    {
        var mesh = motion.Take.Mesh;
        var (pose, offsets, world) = (new JointPose[mesh.JointCount], new JointPose[mesh.JointCount], new Matrix4x4[mesh.JointCount]);
        motion.Take.Sample(Math.Clamp(time, 0f, motion.Course.Length), pose, offsets);
        mesh.ComputeSkin(pose, world, new Matrix4x4[mesh.JointCount]);
        return world;
    }

    // Its angles as the recordings have them, thirty times a second; null: its joints are no whole person's.
    public static (float[][] Left, float[][] Right)? Rows(Motion motion)
    {
        var (rig, _) = BodyOf(motion.Take.Mesh);
        return rig.Why.Length > 0 || !rig.Arms || !rig.Legs || rig.Chest < 0 ? null : Rows(motion, rig);
    }

    private static (float[][] Left, float[][] Right) Rows(Motion motion, BodyRig rig)
    {
        var rows = Worlds(motion, (int)(motion.Course.Length * People.Rate + 0.01f) + 1, 1f / People.Rate).Select(w => People.Rows(rig, w)).ToArray();
        return ([.. rows.Select(r => r.Left)], [.. rows.Select(r => r.Right)]);
    }

    public static Peopled Peopled(Game game, Motion motion) => _peopled.GetValue(motion, m => Against(game, m));

    private static Peopled Against(Game game, Motion motion)
    {
        if (motion.Still || !IsPerson(motion) || !NoZ.Art.Skeleton.Of(game, motion.Model).Person) return Art.Peopled.None("");
        if (People.Of(game, out var why) is not { } people) return Art.Peopled.None(why);
        var (rig, _) = BodyOf(motion.Take.Mesh);
        if (rig.Why.Length > 0 || !rig.Arms || !rig.Legs || rig.Chest < 0) return Art.Peopled.None(rig.Why);
        var (left, right) = Rows(motion, rig);
        float[][][] sides = [left, right];
        var (own, _) = Own(game, motion);
        var gait = Gait(motion) && people.Gaits >= 8;
        var (broken, unusual, arms) = (new List<ClipFault>(), new List<ClipFault>(), new List<ArmOff>());
        foreach (var limb in People.Limbs)
            for (var side = limb == "trunk" ? 1 : 0; side < 2; side++)
            {
                var name = side == 0 ? "left" : "right";
                var found = new List<FarOff>();
                for (var pair = 0; pair < People.Pairs.Length; pair++)
                {
                    if (People.Pairs[pair].Limb != limb) continue;
                    // An arm that carries something goes as what it carries.
                    foreach (var among in gait && People.Pairs[pair].Gait && !Carries(motion, name) ? new[] { false, true } : [false])
                    {
                        var (looks, fails) = people.Limits(pair, among);
                        if (own.TryGetValue("people." + People.Pairs[pair].Place, out var its) || own.TryGetValue("people." + limb, out its)) (looks, fails) = (MathF.Max(looks, its), MathF.Max(fails, its));
                        else if (among) looks = fails;
                        var off = people.Off(pair, sides[side], among);
                        var held = People.Held(off, looks);
                        if (held.Off > looks) found.Add(new(pair, among, People.Pairs[pair].Sure && !among && held.Off > fails, held.Off, off[held.Worst], held.Worst, held.From, held.To, held.Off / (People.Pairs[pair].Sure && !among ? fails : looks)));
                    }
                }
                if (found.Count == 0) continue;
                var sure = found.Exists(f => f.Sure);
                var told = FarTold(motion, people, [.. found.OrderByDescending(f => f.Sure).ThenByDescending(f => f.Much)], sides[side], limb, name, side, sure);
                var step = limb == "arm" ? Naturally(motion, people, rig, found, side, gait, told) : "";
                // Where the hand on the forearm is part of it.
                if (limb == "arm" && found.FindAll(f => People.Pairs[f.Pair].Place is "wrist" or "forearm" && f.Sure == sure) is { Count: > 0 } hand && hand.MaxBy(f => f.Much) is var most && sides[side][most.Worst] is var row)
                    arms.Add(new(side, sure, row[People.WristBend], row[People.WristSide], row[People.Turn], most.Far, most.From / People.Rate, MathF.Min(most.To / People.Rate, motion.Course.Length)));
                (sure ? broken : unusual).Add(told with { What = told.What + step });
            }
        return new(broken, [.. unusual.OrderByDescending(f => f.Weight)], "", people.Count) { Arms = arms };
    }

    // Among: beside the recorded gaits only. Off: for as long as it takes to be seen; Far: at its worst.
    private readonly record struct FarOff(int Pair, bool Among, bool Sure, float Off, float Far, int Worst, int From, int To, float Much);

    private static ClipFault FarTold(Motion motion, People people, FarOff[] found, float[][] rows, string limb, string side, int at, bool sure)
    {
        var worst = found[0];
        float Time(int i) => MathF.Min(i / People.Rate, motion.Course.Length);
        // What moves together is told once for each place, that which is worst there.
        var told = found.DistinctBy(f => People.Pairs[f.Pair].Place).Take(3).Select(f =>
        {
            var (row, pair) = (rows[f.Worst], People.Pairs[f.Pair]);
            var with = pair.Of[0] == People.Upper ? "" : $" with {People.Say(row, pair.Of[1], side)}";
            return FormattableString.Invariant($"{People.Say(row, pair.Of[0], side)}{with}{(f.Worst == worst.Worst ? "" : $" at {motion.Course.Call(Time(f.Worst))}")} is {f.Far:0} degrees from ")
                + (f.Among ? $"every one of {people.Gaits} recorded walks and runs" : $"every one of {people.Count} recorded clips")
                + (people.Back(f.Pair, row, f.Among) is { } by ? $" (it comes back to them {People.Towards(f.Pair, by)})" : "");
        });
        var near = people.Nearest(limb, rows[worst.Worst], at, worst.Among);
        var text = string.Join("; ", told) + $", most at {motion.Course.Call(Time(worst.Worst))}" + (near is var (clip, time, _) ? FormattableString.Invariant($" (the nearest recorded one: {clip}:{time * People.Rate:0})") : "");
        var (from, to) = (found.Where(f => f.Sure == sure).Min(f => f.From), found.Where(f => f.Sure == sure).Max(f => f.To));
        var bone = motion.Joint(limb switch { "arm" => side + (People.Pairs[worst.Pair].Place switch { "collar" => "shoulder", "shoulder" => "arm", "elbow" => "forearm", _ => "hand" }), "leg" => side + (People.Pairs[worst.Pair].Place switch { "hip" => "upleg", "knee" => "leg", _ => "foot" }), _ => People.Pairs[worst.Pair].Place == "neck" ? "head" : "spine" });
        return new ClipFault("people." + limb, text, Time(from), Time(to), bone >= 0 ? Joint(motion, bone) : side, worst.Much, Time(worst.Worst)) { Beside = near is var (its, when, _) ? FormattableString.Invariant($"{its}:{when * People.Rate:0}") : "" };
    }

    // The step that turns the arm back (NaturalArm), tried on the clip: nothing where some of it is still far from people after it, or a joint of that arm goes where none can.
    private static string Naturally(Motion motion, People people, BodyRig rig, List<FarOff> found, int side, bool gait, ClipFault told)
    {
        if ((side == 0 ? rig.Left : rig.Right).Fingers == null || found.TrueForAll(f => People.Pairs[f.Pair].Place == "collar")) return "";
        const float Ease = 0.1f;
        var whole = told.To - told.From > 0.6f * motion.Course.Length;
        var (from, to) = whole ? (0f, motion.Course.Length) : (MathF.Max(told.From - 0.03f, 0f), MathF.Min(told.To + 0.03f, motion.Course.Length));
        var frames = (JointPose[][])motion.Poses.Clone();
        var (mesh, parents) = (motion.Take.Mesh, motion.Take.Mesh.Parents);
        // Its poses are the joints' alone, without what the mesh is turned by as a whole.
        rig = BodyRig.Find([.. NaturalArm.Worlds(parents, mesh.RestPose).Select((m, j) => new RigBone { Name = mesh.JointNames[j], ParentIndex = parents[j], Model = m })]);
        var among = found.Exists(f => f.Among);
        var change = NaturalArm.Mend(people, rig, parents, frames, side, among, motion.Course.Loop, f => 1f - MathF.Max(from - f * motion.Step, f * motion.Step - to) / Ease is var w ? Math.Clamp(w, 0f, 1f) : 0f);
        Matrix4x4[][] Of(JointPose[][] poses) => [.. poses.Select(p => NaturalArm.Worlds(parents, p))];
        var world = Of(frames);
        var rows = Enumerable.Range(0, (int)(motion.Course.Length * People.Rate + 0.01f) + 1).Select(i => People.Rows(rig, world[Math.Min((int)MathF.Round(i / People.Rate / motion.Step), world.Length - 1)])).Select(r => side == 0 ? r.Left : r.Right).ToArray();
        for (var pair = 0; pair < People.Pairs.Length; pair++)
        {
            if (People.Pairs[pair].Limb != "arm") continue;
            foreach (var beside in among && People.Pairs[pair].Gait ? new[] { false, true } : [false])
            {
                var (looks, fails) = people.Limits(pair, beside);
                if (People.Held(people.Off(pair, rows, beside)).Off > (beside ? fails : looks)) return "";
            }
        }
        string[] Fails(Matrix4x4[][] its) => [.. PoseScan.Clip(rig, new HandClip { Name = motion.Name, Fps = 1f / motion.Step, World = its }, skip: NotHere).Where(r => r.Status == "FAIL").Select(r => $"{r.Rule} {r.Hand}")];
        if (Fails(world).Except(Fails(Of(motion.Poses))).Any()) return "";
        var name = side == 0 ? "left" : "right";
        var step = $"natural arm_{name[0]}{(whole ? "" : $" {motion.Course.Call(from)}..{motion.Course.Call(to)}")}{(among ? " gait" : "")}";
        return $"; tried: {change.Says(name)} (mended by `{step}`)";
    }

    private static bool Carries(Motion motion, string side)
    {
        var (mesh, hand) = (motion.Take.Mesh, motion.Joint(side + "hand"));
        foreach (var prop in motion.Model.Source.PropBindings)
            for (var j = prop.Bone == null ? -1 : Array.IndexOf(mesh.JointNames, prop.Bone); j >= 0; j = mesh.Parents[j]) if (j == hand) return true;
        return false;
    }
}
