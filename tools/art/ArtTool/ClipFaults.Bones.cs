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
//  `[motion giraffe] limits = neck.back 120 (a long neck), neck.link 110 (few joints in it)`.
//

using System.Numerics;
using System.Text.RegularExpressions;
using MeshConvert.Hands;
using MeshConvert.Joints;
using MeshConvert.Rig;

namespace NoZ.Art;

// Why: nothing was looked at, and why. Own: the limits art.cfg gives it, as they stand there.
public sealed record Joints(List<ClipFault> Broken, List<ClipFault> Strained, string Own, string Why);

public static partial class ClipFaults
{
    private static readonly HashSet<string> NotHere = ["pop", "elbow.straight"];     // Pops sees more; a straight arm is a matter of style
    private static readonly HashSet<string> Shared = [.. NotHere, "elbow.side", "wrist.wring"];     // ... and how an arm's turn lies along it, where the game shares it
    private static readonly HashSet<string> Fingers = ["middle.back", "end.back"];   // the rest of a hand is too small to call broken

    public static Joints Bones(Game game, Motion motion)
    {
        var mesh = motion.Take.Mesh;
        var count = mesh.JointCount;
        var (skin, rest) = (new Matrix4x4[count], new Matrix4x4[count]);
        mesh.ComputeSkin(mesh.RestPose, rest, skin);
        RigBone[] bones = [.. Enumerable.Range(0, count).Select(j => new RigBone { Name = mesh.JointNames[j], ParentIndex = mesh.Parents[j], Model = rest[j] })];
        var rig = BodyRig.Find(bones);
        if (rig.Why.Length > 0) return new([], [], "", "its bones are no person's");

        const int Between = 2;
        var world = new Matrix4x4[(motion.Count - 1) * Between + 1][];
        var (pose, offsets) = (new JointPose[count], new JointPose[count]);
        for (var i = 0; i < world.Length; i++)
        {
            motion.Take.Sample(i * motion.Step / Between, pose, offsets);
            mesh.ComputeSkin(pose, world[i] = new Matrix4x4[count], skin);
        }
        var clip = new HandClip { Name = motion.Name, Fps = Between / motion.Step, World = world };
        var (own, said) = Own(game, motion);
        var rows = PoseScan.Clip(rig, clip, skip: ArmsAreTheGames(game, motion) ? Shared : NotHere, own: own);
        if (rig.Hands.Hands.Count > 0) rows.AddRange(HandScan.Clip(rig.Hands, clip).Where(r => Fingers.Contains(r.Rule)));
        var (broken, strained) = (new List<ClipFault>(), new List<ClipFault>());
        foreach (var row in rows)
        {
            var fails = row.Status == "FAIL";
            float Time(int i) => i * motion.Step / Between;
            var text = row.Text.Split(" (")[0];
            if (Fingers.Contains(row.Rule)) text = $"{row.Finger} finger's {text}";
            var limit = fails ? $"no body's goes past {row.Fail:0}" : $"usual up to {row.Look:0}";
            var joint = PoseCheck.JointBone(rig, row) is >= 0 and var bone ? Joint(motion, bone) : row.Place;
            var most = row.First == row.Last ? "" : $", most at {motion.Course.Call(Time(row.Frame))}";
            var what = $"the {(row.Hand.Length > 0 ? row.Hand + " " : "")}{text}, {limit}{(row.Unit == "%" ? " %" : "")}{most}{Mend(row, motion.Course.Call(Time(row.First)), motion.Course.Call(Time(row.Last)))}";
            (fails ? broken : strained).Add(new ClipFault(row.Rule, what, Time(row.First), Time(row.Last), joint, row.Value / MathF.Max(fails ? row.Fail : row.Look, 1f), Time(row.Frame)));
        }
        return new(broken, [.. strained.OrderByDescending(f => f.Weight)], said, "");
    }

    // The step of `clip` that turns it right, where there is one.
    private static string Mend(HandRow row, string from, string to)
    {
        var step = row.Rule switch
        {
            "knee.back" or "knee.side" or "elbow.back" or "elbow.side" => "hinge",
            "shoulder.inward" or "shoulder.outward" or "hip.inward" or "hip.outward" or "forearm.up" or "forearm.down" or "wrist.wring" => "untwist",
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
        var rest = Regex.Replace(text, @"([a-z.]+)\s+([\d.]+)\s*\(([^()]*[^()\s][^()]*)\)", its =>
        {
            var rule = its.Groups[1].Value;
            if (!PoseLimits.All.ContainsKey(rule) || NotHere.Contains(rule)) throw new ArtException($"art.cfg [motion] limits: `{rule}` is no limit; they are {string.Join(", ", PoseLimits.All.Keys.Except(NotHere))}");
            own[rule] = Text.Number(its.Groups[2].Value, out var most) && most > 0f ? most : throw new ArtException($"art.cfg [motion] limits: `{its.Groups[2].Value}` is no number for {rule}");
            return "";
        });
        return rest.All(c => c is ' ' or ',') ? (own, text) : throw new ArtException($"art.cfg [motion] limits: `{rest.Trim(' ', ',')}`: each as `neck.back 95 (why it goes further here)`, the reason is needed");
    }
}
