//
//  `rig twist`: roll about a bone's own length, as a fault with a name. For every chain (each
//  arm: Shoulder, Arm, ForeArm, Hand; each leg: UpLeg, Leg, Foot, ToeBase; the spine; the neck and
//  head) and every frame of every clip, each joint's signed roll against the bone above (the
//  twist of a swing-twist split in the bone's own frame, Y along its length):
//
//    joint      the most it rolls (fast: one frame) and the most it holds (held: the least over
//               a quarter of a second around its worst), signed. Skinning by weights narrows the
//               surface by the cosine of half the roll at that joint, so a roll belongs spread
//               over the chain, not at one joint.
//    chain      the total roll (the sum, signed) and how it is shared at its worst frame.
//    below the elbow   an arm's forearm and hand roll together, held: the palm against the elbow's
//               hinge. It fails however long the skin takes over it: past what a forearm turns,
//               no spreading makes the arm right, the elbow points the wrong way.
//    surface    degrees of roll per body radius of length on the skin: per vertex the chain's
//               roll weighted by its weights (the joint's roll times the weight on its bone and
//               below), per edge the change over its length in radii. The same roll spread
//               along a forearm reads low; inside one short weight band it reads high (a
//               ripple, a wrapped candy).
//    flip       a joint whose whole rotation jumps between neighbouring frames far more than it
//               moves elsewhere in the clip (over FlipStep degrees and FlipRatio times its median
//               step): a key that took the long way, a roll that crossed 180.
//
//  Each row says which neighbour in the chain could take a share of a joint's roll and how much.
//  The limits are in TwistLimits (README "Twist").
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public static class TwistLimits
{
    public const float HeldWarn = 45, FastWarn = 60;            // degrees at one joint
    public const float HeldFail = 70, FastFail = 90;
    public const float BelowWarn = 90, BelowFail = 120;          // forearm and hand together, held: a forearm turns 85 either way
    public const float DensityWarn = 100, DensityFail = 150;      // degrees of roll per body radius on the skin
    public const float FlipStep = 35, FlipRatio = 5;             // a jump between two frames
    public const float SwingShare = 0.4f;                         // a step beside one this share of it belongs to a swing
    public const float HeldSeconds = 0.25f;
    public const float MinEdgeRadii = 0.1f;                      // shorter edges are not read for the density
    public const float SwingLimit = 100;                         // degrees of swing past which a joint's roll is not read
}

public sealed class TwistJoint
{
    public int Bone;
    public string Name = "";
    public float Radius;
    public float Band;                      // the steepest weight change on the skin at this joint: radii over which its weight goes 0 to 1
    public float Fast, Held;                // signed, the worst
    public string FastAt = "", HeldAt = "";
}

public sealed class TwistFlip
{
    public string Joint = "", Where = "";
    public float Step, Median, Roll;
    // A flip: the jump is mostly roll (a key that took the long way round the bone); else a jump
    // of the bone's swing (a pop).
    public bool IsFlip => MathF.Abs(Roll) >= TwistLimits.FlipStep && MathF.Abs(Roll) >= 0.6f * Step;
}

public sealed class TwistChain
{
    public string Name = "";
    public List<TwistJoint> Joints = [];
    public float Total;                     // signed, the worst sum
    public string TotalAt = "";
    public float[] Share = [];              // each joint's roll at that frame
    public float Below;                     // an arm's: forearm and hand together, signed, the most held
    public string BelowAt = "";
    public float Density;                   // degrees per radius, the worst
    public string DensityAt = "", DensityJoint = "";
    public Vector3 DensityRest;             // the edge's middle at rest
    public (int A, int B) DensityEdge;
    public int DensityFrame = -1;
    public string DensityClip = "";
    public Fault? Spot;                     // where to look (the skin's steepest roll), for close-ups
    public List<(string Where, float Total)> WorstFrames = [];
    public List<TwistFlip> Flips = [];
    public string Level = "pass";
    public string Fault = "";
    public string Share1 = "";              // the neighbour that could take a share
    public int Unread;                      // joint frames swung past SwingLimit, their roll not read
}

public sealed class TwistReport
{
    public List<TwistChain> Chains = [];
    public int Clips, Frames;
    public double Seconds;
    public int Fails => Chains.Count(c => c.Level == "fail");
    public int Warns => Chains.Count(c => c.Level == "warn");
}

public static class TwistScan
{
    public static readonly (string Name, string[] Joints)[] ChainNames =
    [
        ("arm_l", ["LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand"]),
        ("arm_r", ["RightShoulder", "RightArm", "RightForeArm", "RightHand"]),
        ("leg_l", ["LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase"]),
        ("leg_r", ["RightUpLeg", "RightLeg", "RightFoot", "RightToeBase"]),
        ("spine", ["Spine", "Spine1", "Spine2", "Spine3"]),
        ("neck", ["Neck", "Neck1", "Head"]),
    ];

    // Where a joint's roll belongs better: the forearm rolls (pronation), the wrist doesn't; the
    // thigh rolls, the knee little. Of a joint's two neighbours in its chain, the one first here.
    private static string[] Takers(string joint) => (joint.StartsWith("Left") ? joint[4..] : joint.StartsWith("Right") ? joint[5..] : joint) switch
    {
        "Hand" => ["ForeArm"],
        "ForeArm" => ["Arm", "Hand"],
        "Arm" => ["ForeArm", "Shoulder"],
        "Shoulder" => ["Arm"],
        "Foot" => ["Leg"],
        "ToeBase" => ["Foot"],
        "Leg" => ["UpLeg", "Foot"],
        "UpLeg" => ["Leg"],
        "Head" => ["Neck", "Neck1"],
        "Neck" => ["Head", "Spine2"],
        "Neck1" => ["Neck", "Head"],
        var s when s.StartsWith("Spine") => ["Spine", "Spine1", "Spine2", "Spine3"],
        _ => [],
    };

    public static TwistReport Run(Rigged rig, List<ScoreClip> clips)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = new TwistReport { Clips = clips.Count, Frames = clips.Sum(c => c.Play.Frames) };
        var mesh = rig.Mesh;
        var edges = ScoreClips.Edges(mesh);
        foreach (var (chainName, names) in ChainNames)
        {
            var bones = names.Select(n => rig.Find(n)).Where(b => b >= 0).Distinct().ToArray();
            if (bones.Length == 0) continue;
            var chain = new TwistChain { Name = chainName };
            foreach (var b in bones) chain.Joints.Add(new TwistJoint { Bone = b, Name = rig.Short[b], Radius = JointScan.BodyRadius(rig, b) });
            var own = bones.Select(b => ScoreClips.Own(rig, b)).ToArray();

            // The chain's edges on the skin: those its weights change across, each with the radius
            // of the joint whose weight changes most there.
            var chainEdges = new List<(int A, int B, float Radii, float[] Delta, int Joint)>();
            foreach (var (a, b, length) in edges)
            {
                var delta = new float[bones.Length];
                var most = -1;
                for (var k = 0; k < bones.Length; k++)
                {
                    delta[k] = own[k][a] - own[k][b];
                    if (MathF.Abs(delta[k]) > 0.01f && (most < 0 || MathF.Abs(delta[k]) > MathF.Abs(delta[most]))) most = k;
                }
                if (most < 0) continue;
                var radii = length / chain.Joints[most].Radius;
                if (radii < TwistLimits.MinEdgeRadii) continue;
                chainEdges.Add((a, b, radii, delta, most));
            }
            for (var k = 0; k < bones.Length; k++)
            {
                var steepest = 0f;
                foreach (var e in chainEdges) steepest = MathF.Max(steepest, MathF.Abs(e.Delta[k]) / e.Radii);
                chain.Joints[k].Band = steepest > 0 ? 1 / steepest : float.PositiveInfinity;
            }

            var frameTotals = new List<(string Where, float Total)>();
            var roll = new float[bones.Length];
            foreach (var clip in clips)
            {
                var play = clip.Play;
                var frames = play.Frames;
                var rolls = new float[bones.Length][];
                var turns = new Quaternion[bones.Length][];
                var read = new bool[bones.Length][];
                for (var k = 0; k < bones.Length; k++) { rolls[k] = new float[frames]; turns[k] = new Quaternion[frames]; read[k] = new bool[frames]; }
                for (var f = 0; f < frames; f++)
                {
                    var total = 0f;
                    for (var k = 0; k < bones.Length; k++)
                    {
                        var q = ScoreClips.Basis(rig, play.World[f], bones[k]);
                        turns[k][f] = q;
                        // Past SwingLimit the roll of a swing-twist split is the path's (Codman's
                        // paradox: an arm raised forward and lowered sideways has rolled 90 degrees
                        // with no twist in it), not what the skin shows: not read.
                        if (ScoreClips.Swing(q) > TwistLimits.SwingLimit) { rolls[k][f] = roll[k] = 0; chain.Unread++; }
                        else { rolls[k][f] = roll[k] = ScoreClips.Roll(q); read[k][f] = true; }
                        total += roll[k];
                    }
                    var where = $"{clip.Name}:{f}";
                    frameTotals.Add((where, total));
                    if (MathF.Abs(total) > MathF.Abs(chain.Total) || chain.TotalAt.Length == 0)
                    {
                        chain.Total = total;
                        chain.TotalAt = where;
                        chain.Share = [.. roll];
                    }
                    // The skin's roll per radius.
                    foreach (var e in chainEdges)
                    {
                        var change = 0f;
                        for (var k = 0; k < bones.Length; k++) change += roll[k] * e.Delta[k];
                        var density = MathF.Abs(change) / e.Radii;
                        if (density > chain.Density)
                        {
                            chain.Density = density;
                            chain.DensityAt = where;
                            chain.DensityJoint = chain.Joints[e.Joint].Name;
                            chain.DensityRest = (mesh.P[e.A] + mesh.P[e.B]) * 0.5f;
                            chain.DensityEdge = (e.A, e.B);
                            chain.DensityClip = clip.Name;
                            chain.DensityFrame = f;
                        }
                    }
                }
                var window = Math.Max(1, (int)Math.Ceiling(TwistLimits.HeldSeconds * clip.Fps));
                var fore = chain.Joints.FindIndex(j => j.Name.EndsWith("ForeArm", StringComparison.Ordinal));
                var hand = chain.Joints.FindIndex(j => j.Name.EndsWith("Hand", StringComparison.Ordinal));
                if (fore >= 0 && hand >= 0)
                {
                    var below = new float[frames];
                    for (var f = 0; f < frames; f++) below[f] = rolls[fore][f] + rolls[hand][f];
                    for (var f = 0; f + window <= frames; f++)
                    {
                        var least = Least(below, f, window);
                        if (MathF.Abs(least) > MathF.Abs(chain.Below) || chain.BelowAt.Length == 0) { chain.Below = least; chain.BelowAt = $"{clip.Name}:{f}-{f + window - 1}"; }
                    }
                }
                for (var k = 0; k < bones.Length; k++)
                {
                    var joint = chain.Joints[k];
                    var r = rolls[k];
                    for (var f = 0; f < frames; f++)
                    {
                        if (MathF.Abs(r[f]) > MathF.Abs(joint.Fast) || joint.FastAt.Length == 0) { joint.Fast = r[f]; joint.FastAt = $"{clip.Name}:{f}"; }
                        if (f + window > frames) continue;
                        var least = Least(r, f, window);
                        if (MathF.Abs(least) > MathF.Abs(joint.Held) || joint.HeldAt.Length == 0) { joint.Held = least; joint.HeldAt = $"{clip.Name}:{f}-{f + window - 1}"; }
                    }
                    // Flips: a step far over the joint's ordinary step.
                    if (frames < 3) continue;
                    var steps = new float[frames - 1];
                    for (var f = 0; f + 1 < frames; f++) steps[f] = ScoreClips.Between(turns[k][f], turns[k][f + 1]);
                    var sorted = steps.OrderBy(s => s).ToArray();
                    var median = sorted[sorted.Length / 2];
                    for (var f = 0; f < steps.Length; f++)
                    {
                        if (steps[f] <= TwistLimits.FlipStep || steps[f] <= TwistLimits.FlipRatio * MathF.Max(median, 1f)) continue;
                        var flip = new TwistFlip { Joint = joint.Name, Where = $"{clip.Name}:{f}-{f + 1}", Step = steps[f], Median = median,
                            Roll = read[k][f] && read[k][f + 1] ? ScoreClips.Wrap(r[f + 1] - r[f]) : 0 };
                        // A swing at its fastest (a throw's elbow) comes up to its step and goes down from it: no roll, no jump.
                        var beside = MathF.Max(f > 0 ? steps[f - 1] : 0, f + 1 < steps.Length ? steps[f + 1] : 0);
                        if (!flip.IsFlip && MathF.Abs(flip.Roll) < TwistLimits.FlipStep / 2 && beside > TwistLimits.SwingShare * steps[f]) continue;
                        chain.Flips.Add(flip);
                    }
                }
            }
            chain.WorstFrames = [.. frameTotals.OrderByDescending(t => MathF.Abs(t.Total)).Take(3)];
            Judge(chain);
            if (chain.DensityFrame >= 0 && clips.Find(c => c.Name == chain.DensityClip) is { } at)
            {
                var posed = at.Play.Skin(chain.DensityFrame);
                var (a, b) = chain.DensityEdge;
                var joint = chain.Joints.Find(j => j.Name == chain.DensityJoint) ?? chain.Joints[0];
                chain.Spot = new Fault
                {
                    Level = chain.Level, Kind = "twist", Joint = chain.Name, Where = chain.DensityAt, Value = chain.Density, Limit = TwistLimits.DensityWarn,
                    At = (posed.P[a] + posed.P[b]) * 0.5f, Rest = chain.DensityRest, Radius = joint.Radius, Posed = posed, Edge = (a, b), Blame = "clip",
                    Text = $"{chain.Name}: {chain.Density:0} deg of roll per radius on the skin at {chain.DensityJoint}",
                };
            }
            report.Chains.Add(chain);
        }
        report.Chains = [.. report.Chains.OrderBy(c => c.Level == "fail" ? 0 : c.Level == "warn" ? 1 : 2).ThenByDescending(c => Severity(c))];
        report.Seconds = watch.Elapsed.TotalSeconds;
        return report;
    }

    // Held: the least roll over the window starting at `from`, nought when it changes sign there.
    private static float Least(float[] roll, int from, int window)
    {
        var least = roll[from];
        for (var g = from; g < from + window; g++)
            if (MathF.Sign(roll[g]) != MathF.Sign(roll[from])) return 0;
            else if (MathF.Abs(roll[g]) < MathF.Abs(least)) least = roll[g];
        return least;
    }

    private static float Severity(TwistChain c) =>
        MathF.Max(c.Joints.Max(j => MathF.Max(MathF.Abs(j.Held) / TwistLimits.HeldWarn, MathF.Abs(j.Fast) / TwistLimits.FastWarn)), c.Density / TwistLimits.DensityWarn) + c.Flips.Count;

    private static void Judge(TwistChain chain)
    {
        var faults = new List<string>();
        var level = 0;
        void Note(int l, string text)
        {
            level = Math.Max(level, l);
            faults.Add(text);
        }
        // A joint's roll alone warns: the skin's roll per radius says whether it shows (a wrist that
        // rolls 130 degrees in a swing over a band 2.4 radii long reads 70).
        foreach (var j in chain.Joints)
            if (MathF.Abs(j.Held) > TwistLimits.HeldWarn || MathF.Abs(j.Fast) > TwistLimits.FastWarn) Note(1, $"{j.Name} rolls {j.Fast:+0;-0} (held {j.Held:+0;-0})");
        if (MathF.Abs(chain.Below) > TwistLimits.BelowWarn)
            Note(MathF.Abs(chain.Below) > TwistLimits.BelowFail ? 2 : 1, $"forearm and hand turned {chain.Below:+0;-0} below the elbow, held over {chain.BelowAt}");
        if (chain.Density > TwistLimits.DensityFail) Note(2, $"{chain.Density:0} deg/radius on the skin at {chain.DensityJoint}");
        else if (chain.Density > TwistLimits.DensityWarn) Note(1, $"{chain.Density:0} deg/radius on the skin at {chain.DensityJoint}");
        var flips = chain.Flips.Where(f => f.IsFlip).ToList();
        var jumps = chain.Flips.Where(f => !f.IsFlip).ToList();
        // A flip at a ball joint (shoulder, hip) warns: its roll is the path's as much as the
        // skin's (an upper arm flips 60 degrees in one frame of an overhead swing).
        var ball = flips.Where(f => IsBall(f.Joint)).ToList();
        flips = [.. flips.Except(ball)];
        if (ball.Count > 0) Note(1, $"{ball.Count} flip{(ball.Count > 1 ? "s" : "")} of roll at a ball joint (worst {ball.MaxBy(f => MathF.Abs(f.Roll))!.Joint} {ball.Max(f => MathF.Abs(f.Roll)):0} deg in one frame)");
        if (flips.Count > 0) Note(2, $"{flips.Count} flip{(flips.Count > 1 ? "s" : "")} of roll (worst {flips.MaxBy(f => MathF.Abs(f.Roll))!.Joint} {flips.Max(f => MathF.Abs(f.Roll)):0} deg in one frame)");
        if (jumps.Count > 0) Note(1, $"{jumps.Count} jump{(jumps.Count > 1 ? "s" : "")} (worst {jumps.MaxBy(f => f.Step)!.Joint} turns {jumps.Max(f => f.Step):0} deg in one frame)");
        chain.Level = level == 2 ? "fail" : level == 1 ? "warn" : "pass";
        chain.Fault = string.Join("; ", faults);
        // A share: the joint rolling most at the worst frame, and the neighbour that could take some.
        if (chain.Share.Length == 0) return;
        var worst = Enumerable.Range(0, chain.Share.Length).MaxBy(k => MathF.Abs(chain.Share[k]));
        var roll = chain.Share[worst];
        if (MathF.Abs(roll) <= TwistLimits.HeldWarn) return;
        var joint = chain.Joints[worst];
        foreach (var taker in Takers(joint.Name))
        {
            var side = joint.Name.StartsWith("Left") ? "Left" : joint.Name.StartsWith("Right") ? "Right" : "";
            var k = chain.Joints.FindIndex(j => j.Name == side + taker || j.Name == taker);
            if (k < 0) continue;
            var other = chain.Share[k];
            // Even them out (the same sign on both), but never more than takes this one under the limit.
            var move = (roll - other) * 0.5f;
            if (MathF.Abs(roll - move) < TwistLimits.HeldWarn * 0.5f) move = roll - MathF.Sign(roll) * TwistLimits.HeldWarn * 0.5f;
            chain.Share1 = $"{chain.Joints[k].Name} could take {move:+0;-0} of {joint.Name}'s {roll:+0;-0} at {chain.TotalAt} (then {joint.Name} {roll - move:+0;-0}, {chain.Joints[k].Name} {other + move:+0;-0})";
            break;
        }
    }

    private static bool IsBall(string joint) => joint.EndsWith("Arm", StringComparison.Ordinal) && !joint.EndsWith("ForeArm", StringComparison.Ordinal) || joint.EndsWith("UpLeg", StringComparison.Ordinal);

    public static string Table(Rigged rig, TwistReport report)
    {
        var sb = new StringBuilder();
        sb.Append($"twist: {report.Fails} fail, {report.Warns} warn; {report.Chains.Count} chains, {report.Clips} clips, {report.Frames} frames ({report.Seconds:0.0} s)\n");
        foreach (var c in report.Chains)
        {
            var shares = string.Join(" ", c.Joints.Select((j, k) => $"{j.Name} {(k < c.Share.Length ? c.Share[k] : 0):+0;-0}"));
            sb.Append($"  {c.Level.ToUpperInvariant(),-4} {c.Name,-6} total {c.Total,4:+0;-0} at {c.TotalAt} ({shares}); skin {c.Density:0} deg/radius at {c.DensityJoint} {c.DensityAt}\n");
            if (c.Fault.Length > 0) sb.Append($"         {c.Fault}\n");
            foreach (var j in c.Joints)
                if (MathF.Abs(j.Fast) > TwistLimits.HeldWarn || MathF.Abs(j.Held) > TwistLimits.HeldWarn * 0.75f)
                    sb.Append($"         {j.Name}: fast {j.Fast:+0;-0} at {j.FastAt}, held {j.Held:+0;-0} over {j.HeldAt}, its weight band {j.Band:0.00} radii\n");
            foreach (var f in c.Flips.OrderByDescending(f => f.Step).Take(3))
                sb.Append($"         {(f.IsFlip ? "flip" : "jump")}: {f.Joint} turns {f.Step:0} deg in {f.Where} (its median step {f.Median:0.0}; roll {f.Roll:+0;-0} of it)\n");
            if (c.Share1.Length > 0) sb.Append($"         share: {c.Share1}\n");
            if (c.Level != "pass" && c.Spot != null) sb.Append($"         look: {RigDoctor.ShotCommand(rig, c.Spot)}\n");
        }
        return sb.ToString();
    }

    public static JsonObject Json(TwistReport report)
    {
        var chains = new JsonArray();
        foreach (var c in report.Chains)
            chains.Add(new JsonObject
            {
                ["chain"] = c.Name, ["level"] = c.Level, ["fault"] = c.Fault, ["total"] = R(c.Total), ["totalAt"] = c.TotalAt,
                ["below"] = c.BelowAt.Length > 0 ? R(c.Below) : null, ["belowAt"] = c.BelowAt.Length > 0 ? c.BelowAt : null,
                ["share"] = new JsonObject(c.Joints.Select((j, k) => KeyValuePair.Create(j.Name, (JsonNode?)R(k < c.Share.Length ? c.Share[k] : 0)))),
                ["density"] = R(c.Density), ["densityAt"] = c.DensityAt, ["densityJoint"] = c.DensityJoint,
                ["worstFrames"] = new JsonArray([.. c.WorstFrames.Select(w => (JsonNode)new JsonObject { ["at"] = w.Where, ["total"] = R(w.Total) })]),
                ["joints"] = new JsonArray([.. c.Joints.Select(j => (JsonNode)new JsonObject
                {
                    ["joint"] = j.Name, ["fast"] = R(j.Fast), ["fastAt"] = j.FastAt, ["held"] = R(j.Held), ["heldAt"] = j.HeldAt,
                    ["bandRadii"] = float.IsFinite(j.Band) ? R(j.Band) : null, ["radius"] = Math.Round(j.Radius, 4),
                })]),
                ["flips"] = new JsonArray([.. c.Flips.Select(f => (JsonNode)new JsonObject { ["joint"] = f.Joint, ["at"] = f.Where, ["step"] = R(f.Step), ["median"] = R(f.Median), ["roll"] = R(f.Roll) })]),
                ["shareTo"] = c.Share1.Length > 0 ? c.Share1 : null,
            });
        return new JsonObject
        {
            ["fails"] = report.Fails, ["warns"] = report.Warns, ["clips"] = report.Clips, ["frames"] = report.Frames, ["seconds"] = Math.Round(report.Seconds, 2),
            ["limits"] = new JsonObject
            {
                ["held"] = new JsonArray(TwistLimits.HeldWarn, TwistLimits.HeldFail), ["fast"] = new JsonArray(TwistLimits.FastWarn, TwistLimits.FastFail),
                ["below"] = new JsonArray(TwistLimits.BelowWarn, TwistLimits.BelowFail),
                ["densityDegPerRadius"] = new JsonArray(TwistLimits.DensityWarn, TwistLimits.DensityFail), ["flipStep"] = TwistLimits.FlipStep, ["flipRatio"] = TwistLimits.FlipRatio,
            },
            ["chains"] = chains,
        };
    }

    private static double R(float v) => Math.Round(v, 1);
}
