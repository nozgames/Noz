//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  What a clip's joints do from frame to frame, mended without another pose being asked for:
//
//      smooth      keys that tremble: each frame drawn towards the two round it, the ends held
//      untwist     a limb's roll shared by its joints instead of wringing the skin at one; no bone moves
//      hinge       thigh and upper arm rolled so that knee and elbow bend the way they are made to; no joint moves
//      natural     an arm no person has, turned back to where recorded ones are (NaturalArm)
//      fps         the same motion in more frames or fewer
//

using System.Numerics;
using MeshConvert.AutoRig;
using MeshConvert.Joints;
using MeshConvert.Rig;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class ClipWork
{
    // How far a joint is off the way from the frame before to the one after, in degrees.
    private float Off(int joint, int frame) =>
        Between(_played[frame][joint].Rotation, Quaternion.Slerp(_played[frame - 1][joint].Rotation, _played[frame + 1][joint].Rotation, 0.5f));

    private (int Joint, int Frame, float Off) Roughest(IEnumerable<int> joints, int from, int to)
    {
        var worst = (Joint: -1, Frame: 0, Off: 0f);
        foreach (var j in joints)
            for (var f = Math.Max(from, 1); f <= Math.Min(to, End - 1); f++)
                if (Off(j, f) is var off && off > worst.Off) worst = (j, f, off);
        return worst;
    }

    private void Smooth(string? bones, string? range, int passes)
    {
        if (End < 2) throw new ArtException("too short to smooth");
        var (from, to) = range == null ? (0, End) : Range(range);
        int[] joints;
        if (bones != null) joints = [.. bones.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Joint).Distinct()];
        else
        {
            // What trembles on a limb comes from the joints at either end of it.
            var worst = Roughest(Enumerable.Range(0, _rig.JointCount), from, to);
            if (worst.Off < 2f) { Said.Add("nothing trembles: smooth LeftArm,LeftForeArm says which bones all the same"); return; }
            joints = [.. Enumerable.Range(0, _rig.JointCount).Where(j => j == worst.Joint || j == _rig.Parents[worst.Joint] || _rig.Parents[j] == worst.Joint)];
            if (range == null) (from, to) = (Math.Max(worst.Frame - (int)MathF.Round(0.15f * Fps), 0), Math.Min(worst.Frame + (int)MathF.Round(0.15f * Fps), End));
        }
        var before = Roughest(joints, from, to);
        for (var f = from; f <= to; f++) _played[f] = (JointPose[])_played[f].Clone();
        for (var pass = 0; pass < passes; pass++)
        {
            var was = _played[from..(to + 1)].Select(p => joints.Select(j => p[j]).ToArray()).ToArray();
            for (var f = from + 1; f < to; f++)
                for (var k = 0; k < joints.Length; k++)
                {
                    var (a, b, c) = (was[f - from - 1][k], was[f - from][k], was[f - from + 1][k]);
                    _played[f][joints[k]] = b with
                    {
                        Rotation = Quaternion.Normalize(Quaternion.Slerp(b.Rotation, Quaternion.Slerp(a.Rotation, c.Rotation, 0.5f), 0.5f)),
                        Translation = (a.Translation + 2f * b.Translation + c.Translation) / 4f,
                    };
                }
        }
        _keys = null;
        Said.Add(FormattableString.Invariant($"{Look.Few([.. joints.Select(Short)], 8)} smoothed over the frames {from} to {to}")
            + (before.Joint >= 0 ? FormattableString.Invariant($": {Short(before.Joint)} was {before.Off:0.#} degrees off its way at frame {before.Frame}, the most now is {Roughest(joints, from, to).Off:0.#}") : ""));
    }

    // ---- untwist ----

    // Without the shoulder, whose roll turns the chest's skin, and the toes. The last keeps the way it faces.
    private static readonly Dictionary<string, string[]> Chains = new(StringComparer.OrdinalIgnoreCase)
    {
        ["arm_l"] = ["leftarm", "leftforearm", "lefthand"], ["arm_r"] = ["rightarm", "rightforearm", "righthand"],
        ["leg_l"] = ["leftupleg", "leftleg", "leftfoot"], ["leg_r"] = ["rightupleg", "rightleg", "rightfoot"],
        ["spine"] = ["spine", "spine1", "spine2", "spine3"], ["neck"] = ["neck", "neck1", "head"],
    };

    // How much of the roll a joint is given: the upper arm and the forearm roll, the wrist half as much; the thigh rolls, the knee little.
    private static float Share(string canonical) => canonical[(canonical.StartsWith("left", StringComparison.Ordinal) ? 4 : canonical.StartsWith("right", StringComparison.Ordinal) ? 5 : 0)..] switch { "hand" => 0.5f, "leg" or "foot" => 0.3f, _ => 1f };

    // The turn about its own length, against its rest, in degrees.
    private float Roll(JointPose[] pose, int joint)
    {
        var turn = Quaternion.Normalize(Quaternion.Conjugate(_rig.RestPose[joint].Rotation) * pose[joint].Rotation);
        var roll = 2f * MathF.Atan2(turn.Y, turn.W) * (180f / MathF.PI);
        return roll > 180f ? roll - 360f : roll < -180f ? roll + 360f : roll;
    }

    private Vector3 Along(int joint) => Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitY, _rig.RestModel[joint]));

    private void Untwist(string which, string? range)
    {
        var names = _rig.BoneNames.Select(ClipNames.Canonical).ToArray();
        var chain = new List<int>();
        if (Chains.TryGetValue(which, out var its))
        {
            foreach (var j in its.Select(n => Array.IndexOf(names, n)).Where(j => j >= 0))
            {
                // Turned about its length a shin swings the foot, which does not go on along it.
                if (chain.Count > 0 && Vector3.Dot(Along(chain[^1]), Along(j)) < MathF.Cos(25f * MathF.PI / 180f)) break;
                chain.Add(j);
            }
            if (chain.Count < 2) throw new ArtException($"untwist {which}: `{_model.Name}` has {chain.Count} of its joints; name them: untwist LeftArm,LeftForeArm,LeftHand");
        }
        else
        {
            chain = which.Contains(',') ? [.. which.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Joint)] : [];
            if (chain.Count < 2) throw new ArtException($"untwist {which}: {string.Join(", ", Chains.Keys)}, or its joints from the body outward: LeftArm,LeftForeArm,LeftHand");
        }
        for (var i = 1; i < chain.Count; i++)
            if (_rig.Parents[chain[i]] != chain[i - 1]) throw new ArtException($"untwist {which}: {Short(chain[i])} does not hang on {Short(chain[i - 1])}");
        var (from, to) = range == null ? (0, End) : Range(range);
        var shares = chain.Select(j => Share(names[j])).ToArray();
        var ease = MathF.Max(Ease * Fps, 1f);
        var (before, after, at) = (0f, 0f, chain[0]);
        for (var f = 0; f <= End; f++)
        {
            var weight = Smooth(1f - MathF.Max(from - f, f - to) / ease);
            if (weight <= 0f) continue;
            var pose = _played[f] = (JointPose[])_played[f].Clone();
            var rolls = chain.Select(j => Roll(pose, j)).ToArray();
            for (var i = 0; i < chain.Count; i++) if (MathF.Abs(rolls[i]) > before) (before, at) = (MathF.Abs(rolls[i]), chain[i]);
            for (var i = 0; i + 1 < chain.Count; i++)
            {
                var by = weight * (rolls.Sum() * shares[i] / shares.Sum() - Roll(pose, chain[i])) * (MathF.PI / 180f);
                var (turn, back) = (Quaternion.CreateFromAxisAngle(Vector3.UnitY, by), Quaternion.CreateFromAxisAngle(Vector3.UnitY, -by));
                pose[chain[i]].Rotation = Quaternion.Normalize(pose[chain[i]].Rotation * turn);
                for (var j = 0; j < pose.Length; j++)
                    if (_rig.Parents[j] == chain[i]) pose[j] = pose[j] with { Rotation = Quaternion.Normalize(back * pose[j].Rotation), Translation = Vector3.Transform(pose[j].Translation, back) };
            }
            after = MathF.Max(after, chain.Max(j => MathF.Abs(Roll(pose, j))));
        }
        _keys = null;
        Said.Add(FormattableString.Invariant($"the roll shared over {string.Join(", ", chain.Select(Short))}: {Short(at)} had {before:0} degrees of it, the most now is {after:0}; no bone moved"));
    }

    // ---- hinge ----

    private void Hinge(List<string> which, string? range)
    {
        string[] limbs = ["arm_l", "arm_r", "leg_l", "leg_r"];
        if (which.Find(w => !limbs.Contains(w)) is { } other) throw new ArtException($"hinge {other}: {string.Join(", ", limbs)}, or none of them for all four");
        var bones = RigMath.ReadBones(Clips.BonesOf(_model));
        var rig = BodyRig.Find(bones);
        if (rig.Why.Length > 0) throw new ArtException($"hinge: `{_model.Name}` has {rig.Why}");
        var (from, to) = range == null ? (0, End) : Range(range);
        var ease = MathF.Max(Ease * Fps, 1f);
        // The file's bones, which the played rig has in an order of its own.
        var at = bones.Select(b => _rig.FindJoint(b.Name)).ToArray();
        var frames = _played.Select(p => at.Select((j, b) => j >= 0 ? new Pose(p[j].Translation, p[j].Rotation, p[j].Scale) : MeshConvert.Rig.Pose.Of(bones[b].RestLocal)).ToArray()).ToArray();
        var rolled = LimbRoll.Mend(rig, frames, _loop == true, which.Count > 0 ? which : null, f => Smooth(1f - MathF.Max(from - f, f - to) / ease));
        if (rolled.Count == 0) { Said.Add("hinge: every knee and elbow bends the way it is made to; nothing changed"); return; }
        for (var f = 0; f <= End; f++)
        {
            var pose = _played[f] = (JointPose[])_played[f].Clone();
            for (var b = 0; b < at.Length; b++) if (at[b] >= 0) pose[at[b]].Rotation = frames[f][b].R;
        }
        _keys = null;
        Said.Add("hinge, no joint moved: " + string.Join("; ", rolled.Select(l => FormattableString.Invariant($"{l.Name} bent {l.Before:0} degrees aside of its {(l.Name[0] == 'l' ? "knee" : "elbow")} (frame {l.Frame}), {l.After:0} now"))));
        if (rolled.Where(l => l.After > 25f).Select(l => l.Name).ToArray() is { Length: > 0 } left) Said.Add($"{string.Join(" and ", left)}: more roll than the skin {(left.All(l => l[0] == 'l') ? "of a hip" : left.All(l => l[0] == 'a') ? "of a shoulder" : "of hip or shoulder")} takes, so the rest stays: bring the pose itself nearer");
    }

    // ---- natural ----

    private void Natural(string[] which, string? range, bool gait)
    {
        if (Array.Find(which, w => w is not ("arm_l" or "arm_r")) is { } other) throw new ArtException($"natural {other}: arm_l, arm_r, or none of them for both; `gait` holds it against recorded walks and runs as well");
        if (People.Of(_studio.Game, out var why) is not { } people) throw new ArtException($"natural: {why}");
        var rig = Body("natural");
        var (from, to) = range == null ? (0, End) : Range(range);
        var ease = MathF.Max(Ease * Fps, 1f);
        foreach (var arm in which)
        {
            var side = arm == "arm_l" ? 0 : 1;
            if ((side == 0 ? rig.Left : rig.Right).Fingers == null) throw new ArtException($"natural {arm}: `{_model.Name}` has no fingers there, which say how the hand is turned");
            var change = NaturalArm.Mend(people, rig, _rig.Parents, _played, side, gait, _loop == true, f => Smooth(1f - MathF.Max(from - f, f - to) / ease)).Says(side == 0 ? "left" : "right");
            Said.Add(change.Length > 0 ? $"natural: {change}" : $"natural {arm}: it is near recorded ones as it is; nothing changed");
        }
        _keys = null;
    }

    private BodyRig Body(string step)
    {
        var rig = BodyRig.Find([.. _rig.BoneNames.Select((n, j) => new RigBone { Name = n, ParentIndex = _rig.Parents[j], Model = _rig.RestModel[j] })]);
        return rig.Why.Length == 0 ? rig : throw new ArtException($"{step}: `{_model.Name}` has {rig.Why}");
    }

    // The thing was turned in the fist (Grips): the hand is turned the other way about the palm in each frame, the arm goes after it.
    private void Regrip(string arm, Vector3 turn, Vector3 at)
    {
        if (arm is not ("arm_l" or "arm_r")) throw new ArtException($"regrip {arm}: arm_l or arm_r");
        if (People.Of(_studio.Game, out var why) is not { } people) throw new ArtException($"regrip: {why}");
        var rig = Body("regrip");
        var (side, limb) = arm == "arm_l" ? (0, rig.Left) : (1, rig.Right);
        if (limb.Fingers == null) throw new ArtException($"regrip {arm}: `{_model.Name}` has no fingers there, which say how the hand is turned");
        // In metres it is said, in the file's own measure it is done.
        var by = AnimMath.EulerXyz(turn);
        at /= MathF.Max(_mesh.RootTransform.GetDeterminant() is > 0f and var size ? MathF.Cbrt(size) : 1f, 1e-6f);
        for (var f = 0; f <= End; f++) _played[f] = NaturalArm.Put(limb, _rig.Parents, _played[f], world => Grips.Held(limb, world, by, at, 0f));
        var change = NaturalArm.Mend(people, rig, _rig.Parents, _played, side, false, _loop == true, _ => 1f, elbowOnly: true);
        _keys = null;
        Said.Add(FormattableString.Invariant($"regrip {arm}: the hand turned about what it holds, which is where it was when it lies in the fist as `check` says; the elbow swung {MathF.Abs(change.Swing):0} degrees at most"));
    }

    // ---- frames a second ----

    private void Rate(float fps)
    {
        if (End == 0) return;
        var (was, frames) = (End, Math.Max((int)MathF.Round(Length * fps), 1));
        var at = End / (float)frames;
        _played = [.. Enumerable.Range(0, frames + 1).Select(f => Sample(f * at))];
        _markers = [.. _markers.Select(m => m with { Frame = MathF.Round(m.Frame / at, 3) })];
        Move(frame => Math.Clamp((int)MathF.Round(frame / at), 0, frames));
        Fps *= frames / (float)was;
        _keys = null;
        Said.Add(FormattableString.Invariant($"{frames} frames instead of {was}, {Fps:0.##} a second, as long as before"));
    }
}
