//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A stream described in numbers, for settling its conventions without pictures
//  (`meshlive describe [file.vmc]`, docs/LiveCapture.md "Studying a session"):
//
//    stream     the sender, the rate, packets per pose (1: bundled), the bone names sent (humanoid
//               and not; with a character, the joints they reach), whether Root/Pos and the hips'
//               position move
//    moment     the calmest half second (the least turning of the main bones; presumably the
//               performer's T-pose), or the half second from `at`; averaged as Calibrate does
//    rotations  each main bone's local rotation there as sent (the quaternion, its angle from
//               identity: a VRM avatar in a T-pose sends identity)
//    readings   where the arms, spine and legs point there under handed left|right x rest
//               tpose|stream, scored against a T-pose and against standing (arms down): the mean
//               angle off, plus 45 when the left hand is not on the left; best first.
//                 tpose:  each bone's composed rotation applied to its T-pose direction (what the
//                         retarget does with `rest tpose`: identity rotations are a T-pose)
//                 stream: the stream's own skeleton, from its composed joint positions (where its
//                         avatar's bones really point; `rest stream` after a Calibrate follows it)
//               Our space: Y up, the character's left +X, facing +Z. Each reading also says where
//               the hips face and the turn that would face the character the same way.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace NoZ.Editor.Graphics3D;

public static class LiveDescribe
{
    private static readonly string[] MainBones =
        ["Hips", "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand",
         "RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot",
         "RightUpperLeg", "RightLowerLeg", "RightFoot"];

    // A segment: the bone, the bones its far end may be (first sent wins), its T-pose direction.
    private static readonly (string Name, string Bone, string[] Ends, Vector3 TPose, Vector3 Standing)[] Segments =
    [
        ("spine", "Spine", ["Neck", "UpperChest", "Chest", "Head"], Vector3.UnitY, Vector3.UnitY),
        ("leftUpperArm", "LeftUpperArm", ["LeftLowerArm"], Vector3.UnitX, -Vector3.UnitY),
        ("leftLowerArm", "LeftLowerArm", ["LeftHand"], Vector3.UnitX, -Vector3.UnitY),
        ("rightUpperArm", "RightUpperArm", ["RightLowerArm"], -Vector3.UnitX, -Vector3.UnitY),
        ("rightLowerArm", "RightLowerArm", ["RightHand"], -Vector3.UnitX, -Vector3.UnitY),
        ("leftUpperLeg", "LeftUpperLeg", ["LeftLowerLeg"], -Vector3.UnitY, -Vector3.UnitY),
        ("leftLowerLeg", "LeftLowerLeg", ["LeftFoot"], -Vector3.UnitY, -Vector3.UnitY),
        ("rightUpperLeg", "RightUpperLeg", ["RightLowerLeg"], -Vector3.UnitY, -Vector3.UnitY),
        ("rightLowerLeg", "RightLowerLeg", ["RightFoot"], -Vector3.UnitY, -Vector3.UnitY),
    ];

    public sealed class Source
    {
        public string Name = "live";
        public string? Sender;
        public long Packets;
        public long FramesTotal;
        public string[] BonesSeen = [];
        public string[] Unknown = [];
    }

    // A log described (its sender from the take's .json beside it, when there is one).
    public static JsonObject DescribeLog(string path, Rig? rig = null, double? at = null)
    {
        var replay = VmcReplay.Load(path);
        string? sender = null;
        var json = System.IO.Path.ChangeExtension(path, ".json");
        if (File.Exists(json))
            try { sender = JsonNode.Parse(File.ReadAllText(json))?["sender"]?.GetValue<string>(); }
            catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException) { }
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        var unknown = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var packet in replay.Packets)
            foreach (var message in packet.Messages)
                if (message.Address == "/VMC/Ext/Bone/Pos" && message.StringAt(0) is { } name)
                {
                    seen.Add(name);
                    if (HumanoidNames.IndexOf(name) < 0) unknown.Add(name);
                }
        var source = new Source { Name = path, Sender = sender, Packets = replay.Packets.Count, FramesTotal = replay.Frames.Count, BonesSeen = [.. seen], Unknown = [.. unknown] };
        var result = Describe(replay.Frames, source, rig, at);
        if (replay.BadLines > 0) result["badLines"] = replay.BadLines;
        return result;
    }

    public static JsonObject Describe(IReadOnlyList<VmcFrame> frames, Source source, Rig? rig = null, double? at = null)
    {
        var result = new JsonObject { ["source"] = source.Name, ["sender"] = source.Sender };
        if (frames.Count == 0)
        {
            result["frames"] = 0;
            result["error"] = "no frames";
            return result;
        }
        var seconds = frames[^1].Time - frames[0].Time;
        result["seconds"] = Round(seconds, 3);
        result["frames"] = frames.Count;
        result["framesPerSecond"] = seconds > 0 ? Round((frames.Count - 1) / seconds, 2) : 0;
        result["packets"] = source.Packets;
        var perPose = source.FramesTotal > 0 ? (double)source.Packets / source.FramesTotal : 0;
        result["packetsPerPose"] = Round(perPose, 2);
        result["bundled"] = perPose > 0 && perPose < 1.5;

        var humanoid = source.BonesSeen.Where(n => HumanoidNames.IndexOf(n) >= 0).ToArray();
        var bones = new JsonObject
        {
            ["sent"] = source.BonesSeen.Length,
            ["humanoid"] = Strings(humanoid),
            ["unknown"] = Strings(source.Unknown),
        };
        if (rig != null)
        {
            var live = new LiveRetarget(rig);
            var reached = new HashSet<int>();
            for (var j = 0; j < rig.JointCount; j++)
                if (live.SourceOf(j) >= 0) reached.Add(live.SourceOf(j));
            bones["mappedToCharacter"] = Strings(humanoid.Where(n => reached.Contains(HumanoidNames.IndexOf(n))));
            bones["notOnCharacter"] = Strings(humanoid.Where(n => !reached.Contains(HumanoidNames.IndexOf(n))));
        }
        result["bones"] = bones;

        // Root and hips travel.
        result["root"] = new JsonObject
        {
            ["sent"] = frames.Any(f => f.HasRoot),
            ["moveM"] = Round(Range(frames.Where(f => f.HasRoot).Select(f => f.RootPosition)), 4),
            ["turnDeg"] = Round(frames.Where(f => f.HasRoot).Select(f => Angle(f.RootRotation, frames.First(g => g.HasRoot).RootRotation)).DefaultIfEmpty(0).Max(), 2),
        };
        var hips = HumanoidNames.IndexOf("Hips");
        var hipsMove = Range(frames.Where(f => f.Has(hips)).Select(f => f.Positions[hips]));
        result["hipsPosition"] = new JsonObject { ["sent"] = frames.Any(f => f.Has(hips)), ["moveM"] = Round(hipsMove, 4), ["moves"] = hipsMove > 0.01 };

        // The moment.
        var (from, to) = at is { } start ? Window(frames, start + frames[0].Time) : Calmest(frames);
        var window = frames.Skip(from).Take(to - from + 1).ToList();
        var moment = LiveRetarget.Average(window)!;
        result["moment"] = new JsonObject
        {
            ["chosen"] = at != null ? "at" : "calmest",
            ["fromS"] = Round(frames[from].Time - frames[0].Time, 3),
            ["toS"] = Round(frames[to].Time - frames[0].Time, 3),
            ["frames"] = window.Count,
            ["turnDegPerFrame"] = Round(Motion(window), 3),
        };

        var rotations = new JsonObject();
        foreach (var name in MainBones)
        {
            var i = HumanoidNames.IndexOf(name);
            if (!moment.Has(i)) continue;
            var q = moment.Rotations[i];
            rotations[name] = new JsonObject
            {
                ["q"] = new JsonArray(Round(q.X, 4), Round(q.Y, 4), Round(q.Z, 4), Round(q.W, 4)),
                ["deg"] = Round(Angle(q, Quaternion.Identity), 1),
            };
        }
        result["rotations"] = rotations;

        var readings = new List<(double Score, JsonObject Json)>();
        foreach (var left in new[] { true, false })
            foreach (var rest in new[] { LiveRest.TPose, LiveRest.Stream })
                foreach (var target in new[] { "tpose", "standing" })
                    readings.Add(Reading(moment, left, rest, target));
        // Best first; a tie keeps the order above (the assumed reading first).
        readings = [.. readings.OrderBy(r => Math.Round(r.Score, 3))];
        result["readings"] = new JsonArray([.. readings.Select(r => (JsonNode)r.Json)]);
        var best = readings[0].Json;
        result["best"] = string.Create(CultureInfo.InvariantCulture,
            $"handed {best["handed"]}, rest {best["rest"]}: {best["target"]} ({best["score"]} deg off), turn {best["turn"]}");
        return result;
    }

    private static (double, JsonObject) Reading(VmcFrame moment, bool left, LiveRest rest, string target)
    {
        var c = new LiveConventions { LeftHanded = left, Rest = rest };
        var p = new Vector3[HumanoidNames.Count];
        var q = new Quaternion[HumanoidNames.Count];
        LiveRetarget.Compose(moment, c, p, q);
        var segments = new JsonObject();
        double sum = 0;
        var n = 0;
        foreach (var (name, boneName, ends, tpose, standing) in Segments)
        {
            var bone = HumanoidNames.IndexOf(boneName);
            if (!moment.Has(bone)) continue;
            Vector3 dir;
            if (rest == LiveRest.TPose) dir = Vector3.Transform(tpose, q[bone]);
            else
            {
                var end = ends.Select(HumanoidNames.IndexOf).FirstOrDefault(e => e >= 0 && moment.Has(e), -1);
                if (end < 0) continue;
                dir = p[end] - p[bone];
                if (dir.LengthSquared() < 1e-10f) continue;
            }
            dir = Vector3.Normalize(dir);
            var want = target == "tpose" ? tpose : standing;
            var off = Math.Acos(Math.Clamp(Vector3.Dot(dir, want), -1f, 1f)) * 180 / Math.PI;
            sum += off;
            n++;
            segments[name] = new JsonObject { ["dir"] = new JsonArray(Round(dir.X, 3), Round(dir.Y, 3), Round(dir.Z, 3)), ["offDeg"] = Round(off, 1) };
        }
        // Sides from the positions: the left hand (else upper arm) on the character's left.
        bool? sides = null;
        foreach (var (l, r) in new[] { ("LeftHand", "RightHand"), ("LeftUpperArm", "RightUpperArm"), ("LeftUpperLeg", "RightUpperLeg") })
        {
            int li = HumanoidNames.IndexOf(l), ri = HumanoidNames.IndexOf(r);
            if (!moment.Has(li) || !moment.Has(ri)) continue;
            sides = p[li].X > p[ri].X;
            break;
        }
        // Where the hips face: the hips' turn of +Z (tpose), or across the legs (stream).
        int lul = HumanoidNames.IndexOf("LeftUpperLeg"), rul = HumanoidNames.IndexOf("RightUpperLeg"), hips = HumanoidNames.IndexOf("Hips");
        Vector3 forward;
        if (rest == LiveRest.Stream && moment.Has(lul) && moment.Has(rul)) forward = Vector3.Cross(p[lul] - p[rul], Vector3.UnitY);
        else forward = moment.Has(hips) ? Vector3.Transform(Vector3.UnitZ, q[hips]) : Vector3.UnitZ;
        var facing = forward.X * forward.X + forward.Z * forward.Z > 1e-8f ? Math.Atan2(forward.X, forward.Z) * 180 / Math.PI : 0;
        var turn = ((int)Math.Round(-facing / 90) * 90 % 360 + 360) % 360;
        var score = (n > 0 ? sum / n : 180) + (sides == false ? 45 : 0);
        var json = new JsonObject
        {
            ["handed"] = left ? "left" : "right",
            ["rest"] = rest == LiveRest.TPose ? "tpose" : "stream",
            ["target"] = target,
            ["score"] = Round(score, 1),
            ["meanOffDeg"] = Round(n > 0 ? sum / n : 180, 1),
            ["sidesOk"] = sides,
            ["facingDeg"] = Round(facing, 1),
            ["turn"] = turn,
            ["segments"] = segments,
        };
        return (score, json);
    }

    // ---- the moment ----

    private static (int From, int To) Window(IReadOnlyList<VmcFrame> frames, double start)
    {
        var from = 0;
        while (from < frames.Count - 1 && frames[from].Time < start) from++;
        var to = from;
        while (to + 1 < frames.Count && frames[to + 1].Time <= frames[from].Time + 0.5) to++;
        return (from, to);
    }

    private static (int From, int To) Calmest(IReadOnlyList<VmcFrame> frames)
    {
        var step = new double[frames.Count];
        for (var k = 1; k < frames.Count; k++) step[k] = Turn(frames[k - 1], frames[k]);
        (int, int) best = (0, 0);
        var bestScore = double.PositiveInfinity;
        // A whole half second (not one cut short by the end), unless the stream is shorter.
        var span = Math.Min(0.45, (frames[^1].Time - frames[0].Time) * 0.9);
        for (var from = 0; from < frames.Count; from++)
        {
            var to = from;
            double sum = 0;
            while (to + 1 < frames.Count && frames[to + 1].Time <= frames[from].Time + 0.5)
            {
                to++;
                sum += step[to];
            }
            if (frames[to].Time - frames[from].Time < span || (to - from < 2 && frames.Count > 3)) continue;
            var score = sum / Math.Max(1, to - from);
            if (score < bestScore - 1e-9)
            {
                bestScore = score;
                best = (from, to);
            }
        }
        return best;
    }

    private static double Motion(IReadOnlyList<VmcFrame> window)
    {
        double sum = 0;
        for (var k = 1; k < window.Count; k++) sum += Turn(window[k - 1], window[k]);
        return window.Count > 1 ? sum / (window.Count - 1) : 0;
    }

    // The main bones' turning between two frames (degrees, summed).
    private static double Turn(VmcFrame a, VmcFrame b)
    {
        double sum = 0;
        foreach (var name in MainBones)
        {
            var i = HumanoidNames.IndexOf(name);
            if (a.Has(i) && b.Has(i)) sum += Angle(a.Rotations[i], b.Rotations[i]);
        }
        return sum;
    }

    private static double Angle(Quaternion a, Quaternion b)
    {
        var dot = Math.Min(1.0, Math.Abs((double)Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))));
        return 2 * Math.Acos(dot) * 180 / Math.PI;
    }

    private static double Range(IEnumerable<Vector3> points)
    {
        Vector3? first = null;
        double max = 0;
        foreach (var p in points)
        {
            first ??= p;
            max = Math.Max(max, Vector3.Distance(p, first.Value));
        }
        return max;
    }

    private static JsonArray Strings(IEnumerable<string> names) => new([.. names.Select(n => (JsonNode)JsonValue.Create(n))]);
    private static double Round(double v, int digits) => Math.Round(v, digits);
}
