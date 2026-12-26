//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  No broken bones: every joint of a person from the neck to the toes, and the fingers' hinges, against what a
//  body can do (MeshConvert Joints/PoseLimits, Hands/HandLimits), in every frame and halfway between two, as the
//  game blends them. Past the limit where one sees it, it is broken; past what is usual, advice.
//
//  A limb that is only rolled about its own length keeps the shape of its joints and is advice here: whether its
//  skin bears it, ClipFaults.Thin.cs sees. The roll is measured by LimbRoll, which the step `hinge` mends it with.
//
//  A mesh or a clip whose joints go further on purpose has its own limit in art.cfg, with the reason:
//  `[motion giraffe] limits = neck.back 120 (a long neck), neck.link 110 (few joints in it)`. `[motion zebra:*] strained = fault`
//  takes what is past the usual for broken too: for clips made now, which nobody has accepted as they are.
//
//  Another skeleton than a person's goes by what the game says of it (Skeleton.cs): past what art.cfg says a joint can do it is
//  broken; past its ragdoll's, which is made for falling down, advice. A joint nobody gave a limit is named and not passed over.
//

using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Rig;

namespace NoZ.Art;

// Why: nothing was looked at, and why. Own: the limits art.cfg gives it, as they stand there. Unknown: the joints that move and have no limit.
public sealed record Joints(List<ClipFault> Broken, List<ClipFault> Strained, string Own, string Why, string[] Unknown)
{
    public string NoPeople = "";                        // why it was not held against recorded people
}

public static partial class ClipFaults
{
    private static readonly HashSet<string> NotHere = ["pop", "elbow.straight"];     // Pops sees more; a straight arm is a matter of style
    private static readonly HashSet<string> Shared = [.. NotHere, "elbow.side"];     // ... and an upper arm rolled against its elbow, where the game shares its turn (Turns)
    private static readonly HashSet<string> Fingers = ["middle.back", "end.back"];   // the rest of a hand is too small to call broken

    public static Joints Bones(Game game, Motion motion)
    {
        var its = Bent(game, motion);
        var strict = Said(game, motion, "strained")?.Trim().ToLowerInvariant() switch
        {
            null or "" or "advice" => false,
            "fault" => true,
            var other => throw new ArtException($"art.cfg [motion] strained: `{other}`: fault, or advice as without it"),
        };
        return strict && its.Strained.Count > 0 ? its with { Broken = [.. its.Broken, .. its.Strained], Strained = [] } : its;
    }

    private static Joints Bent(Game game, Motion motion)
    {
        var mesh = motion.Take.Mesh;
        var (rig, _) = BodyOf(mesh);
        // Thighs and shins alone are any animal's.
        if (rig.Why.Length > 0 || !NoZ.Art.Skeleton.Of(game, motion.Model).Person) return Other(game, motion);

        const int Between = 2;
        var world = Worlds(motion, (motion.Count - 1) * Between + 1, motion.Step / Between);
        var clip = new HandClip { Name = motion.Name, Fps = Between / motion.Step, World = world };
        var (own, said) = Own(game, motion);
        var rows = PoseScan.Clip(rig, clip, skip: motion.Model.Turns?.Has(mesh) == true ? Shared : NotHere, own: own);
        if (rig.Hands.Hands.Count > 0) rows.AddRange(HandScan.Clip(rig.Hands, clip).Where(r => Fingers.Contains(r.Rule)));
        // Where there are recorded people, what is usual is what they do.
        var people = Peopled(game, motion);
        var (broken, strained) = (new List<ClipFault>(people.Broken), new List<ClipFault>(people.Unusual));
        foreach (var row in rows)
        {
            var fails = row.Status == "FAIL";
            if (!fails && people.Of > 0 && People.Covered.Contains(row.Rule)) continue;
            float Time(int i) => i * motion.Step / Between;
            var text = row.Text.Split(" (")[0];
            if (Fingers.Contains(row.Rule)) text = $"{row.Finger} finger's {text}";
            var limit = fails ? $"no body's goes past {row.Fail:0}" : $"usual up to {row.Look:0}";
            var joint = PoseCheck.JointBone(rig, row) is >= 0 and var bone ? Joint(motion, bone) : row.Place;
            var most = row.First == row.Last ? "" : $", most at {motion.Course.Call(Time(row.Frame))}";
            var what = $"the {(row.Hand.Length > 0 ? row.Hand + " " : "")}{text}, {limit}{(row.Unit == "%" ? " %" : "")}{most}{Mend(row, motion.Course.Call(Time(row.First)), motion.Course.Call(Time(row.Last)))}";
            (fails ? broken : strained).Add(new ClipFault(row.Rule, what, Time(row.First), Time(row.Last), joint, row.Value / MathF.Max(fails ? row.Fail : row.Look, 1f), Time(row.Frame)));
        }
        return new(broken, [.. strained.OrderByDescending(f => f.Weight)], said, "", []) { NoPeople = people.Why };
    }

    private const float Slack = 3f, Bends = 5f;     // degrees past a limit that nobody sees; and that a joint has to turn to be asked for one

    private static Joints Other(Game game, Motion motion)
    {
        var (its, mesh) = (NoZ.Art.Skeleton.Of(game, motion.Model), motion.Take.Mesh);
        var names = motion.Model.Skeleton.JointNames;
        var (broken, strained, unknown, known) = (new List<ClipFault>(), new List<ClipFault>(), new List<string>(), 0);
        for (var own = 0; own < names.Length; own++)
        {
            var j = Array.IndexOf(mesh.JointNames, names[own]);
            if (j < 0 || own == its.Hips || mesh.Parents[j] < 0 || names[own].Contains('/')) continue;
            var turns = Enumerable.Range(0, motion.Count).Select(f => Quaternion.Normalize(Quaternion.Conjugate(mesh.RestPose[j].Rotation) * motion.Poses[f][j].Rotation)).ToArray();
            if (its.LimitOf(own) is not { } limit)
            {
                if (!its.Stiff && turns.Any(t => Between(t, Quaternion.Identity) > Bends)) unknown.Add(names[own]);
                continue;
            }
            known++;
            var hinge = limit.Axis != Vector3.Zero;
            var angles = turns.Select(t => hinge ? TestPoses.About(t, limit.Axis) : Between(t, Quaternion.Identity)).ToArray();
            float Over(int f) => hinge ? MathF.Max(angles[f] - limit.Max, limit.Min - angles[f]) : angles[f] - limit.Swing;
            foreach (var (from, to) in Runs(motion.Count, f => Over(f) > Slack))
            {
                var most = Enumerable.Range(from, to - from + 1).MaxBy(Over);
                var end = !hinge ? limit.Swing : angles[most] > limit.Max ? limit.Max : limit.Min;
                var sure = its.FromOf(own) == "art.cfg";
                (sure ? broken : strained).Add(new ClipFault("limit", FormattableString.Invariant($"{names[own]} is bent {angles[most]:0} degrees from rest, and {its.FromOf(own)} lets it go to {end:0}"), from * motion.Step, to * motion.Step, names[own],
                    1f + Over(most) / MathF.Max(MathF.Abs(end), 30f), most * motion.Step));
            }
        }
        return new(broken, [.. strained.OrderByDescending(f => f.Weight)], "", known > 0 ? "" : "its bones are no person's and nobody says how far they go", [.. unknown]);
    }

    // The step of `clip` that turns it right, where there is one.
    private static string Mend(HandRow row, string from, string to)
    {
        var step = row.Rule switch
        {
            "knee.back" or "knee.side" or "elbow.back" or "elbow.side" => "hinge",
            // The roll of a bone alone: how an upper arm, a thigh or a palm is turned is read from where the joints are, which `untwist` leaves.
            "wrist.wring" => "untwist",
            _ => "",
        };
        if (step.Length == 0 || !Regex.IsMatch(ClipWork.About, $@"\b{step}\b")) return "";
        var limb = row.Rule[0] is 'k' or 'h' ? "leg" : "arm";
        return $" (mended by `{step} {limb}_{row.Hand[0]}{(from == to ? "" : $" {from}..{to}")}`)";
    }

    private static (Dictionary<string, float> Limits, string Said) Own(Game game, Motion motion)
    {
        var own = new Dictionary<string, float>();
        if (Said(game, motion, "limits") is not { Length: > 0 } text) return (own, "");
        var rest = Regex.Replace(text, @"([a-z.]+)\s+([\d.]+|off)\s*\(([^()]*[^()\s][^()]*)\)", its =>
        {
            var rule = its.Groups[1].Value;
            if (!OwnPeople.Contains(rule) && (!PoseLimits.All.ContainsKey(rule) || NotHere.Contains(rule))) throw new ArtException($"art.cfg [motion] limits: `{rule}` is no limit; they are {string.Join(", ", PoseLimits.All.Keys.Except(NotHere).Concat(OwnPeople))}");
            // Of recorded people a body may leave out what is not made as theirs.
            if (its.Groups[2].Value == "off") { own[rule] = OwnPeople.Contains(rule) ? float.MaxValue : throw new ArtException($"art.cfg [motion] limits: `{rule} off`: only {OwnPeople[0]} and its like can be left out; how far does it go?"); return ""; }
            own[rule] = Text.Number(its.Groups[2].Value, out var most) && most > 0f ? most : throw new ArtException($"art.cfg [motion] limits: `{its.Groups[2].Value}` is no number for {rule}");
            return "";
        });
        return rest.All(c => c is ' ' or ',') ? (own, text) : throw new ArtException($"art.cfg [motion] limits: `{rest.Trim(' ', ',')}`: each as `neck.back 95 (why it goes further here)`, the reason is needed");
    }
}
