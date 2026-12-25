//
//  What `rig tune` steers by: every joint judged by its own worst case, never by an average over the
//  mesh. The rig's static rules (RigCheck), then every test pose and every frame of the clips the mesh
//  has, each joint in its own zone (JointScan). What comes out are the joints' worst numbers and a
//  ranked list of faults: the joint, the pose or the clip's frame, the number against its limit. To
//  look at a character and find what is wrong with it, the art tool's `rig` and `check`.
//
//  The limits are what characters known to be good show over the test poses and every frame of
//  their own clips (the generated biped on the joints it was built on, and hand-made bodies;
//  README "Auto-rig"):
//
//    volume     a joint's zone lost or gained more than 30 % (warn) / 40 % (fail) of its volume.
//               The references' body joints stay within 37 %; a shoulder turning about its
//               armpit loses 45 % (the generated biped) to 61 % (a small long-armed body).
//    stretch    an edge in the zone over x3 (warn) / x6 (fail) its rest length
//    crease     warn: edges folded in past 60 degrees that were not at rest, over 6 body radii
//               long together (a fold line where the surface was smooth)
//    ridge      warn: the same for edges folded out (a shelf or a lobe standing off the surface:
//               what a hard weight edge under a raised arm looks like)
//    jump       warn, at rest: the joint's share of the weight steps 0.7 or more across one edge
//               no longer than 1.5 radii (the two sides move as separate pieces)
//    through    warn: 5 or more vertices of one part inside another that is not its neighbour,
//               the deepest over 1 % of the height from the way out (the pose's or the clip's
//               doing unless the weights let a part trail behind)
//
//  A finger's joint, an extra bone's (an ear) and any joint thinner than 1.5 % of the height warn
//  at most (a thin part holds little, and a fist folds every finger); so does a pose marked hard.
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MeshConvert.AutoRig;

public static class DoctorLimits
{
    public const float VolumeWarn = 0.30f, VolumeFail = 0.40f;
    public const float StretchWarn = 3f, StretchFail = 6f;
    public const float CreaseWarn = 6f, RidgeWarn = 6f;
    public const float JumpWarn = 0.7f, JumpEdge = 1.5f;
    public const float ThroughDepth = 0.01f;    // of the height
    public const int ThroughCount = 5;
    public const float TwistClip = 90f;         // degrees a bone is rolled about its own length at one joint: past this the fault is the clip's or the pose's

    // The most a body turns a joint from an A-posed rest, with a margin (a wrist flexes 80 to 90 degrees,
    // an elbow and a knee 145 to 150, an arm goes from 45 under level to straight up and a little behind).
    // A clip that asks for more asks for what no rig holds: its fault, not the rig's.
    public static float Turn(string joint)
    {
        var name = joint.StartsWith("Left", StringComparison.Ordinal) ? joint[4..] : joint.StartsWith("Right", StringComparison.Ordinal) ? joint[5..] : joint;
        return name switch
        {
            "Hand" => 100, "ForeArm" or "Leg" => 155, "Arm" => 170, "UpLeg" => 130, "Foot" => 80, "ToeBase" => 90,
            "Head" or "Neck" => 80, "Shoulder" => 60, _ when name.StartsWith("Spine", StringComparison.Ordinal) => 60, _ => 180,
        };
    }
}

public sealed class Fault
{
    public string Level = "warn";           // fail | warn
    public string Kind = "";                // check | volume | stretch | crease | ridge | jump | through
    public string Joint = "";
    public string Where = "rest";           // a pose, clip:frame, or rest
    public float Value, Limit;
    public float Severity;
    public Vector3 At, Rest;                // the place, posed and at rest
    public float Radius;                    // of the joint's zone (0: none)
    public string Text = "";
    public bool Hard;                       // found in a pose marked hard
    public string Blame = "rig";            // rig | clip | pose: whose it is to fix (a clip's or a pose's never fails the rig)
    public Posed? Posed;
    public (int A, int B)? Edge;            // the edge it is read on
    public Vector3? Look;                   // a place on the surface to look at (the fault's own when it is on the surface)
    public View? View;
}

public sealed class JointWorst
{
    public JointZone Zone = new();
    public (float Value, string Where) Volume, Gain, Loss, Stretch, Squash, Crease, Ridge;
    public (float Value, string Where) Twisted;     // the volume where a clip or a pose rolls the bone past DoctorLimits.TwistClip: not in the others
}

public sealed class DoctorReport
{
    public List<Fault> Faults = [];
    public Dictionary<string, JointWorst> Joints = new(StringComparer.Ordinal);
    public int Fails => Faults.Count(f => f.Level == "fail");
    public int Warns => Faults.Count(f => f.Level == "warn");
}

public sealed class DoctorOptions
{
    public List<PoseDef> Poses = [];
    public bool Clips = true;
    public int ThroughEvery = 4;            // clip frames between two looks for parts inside each other
    public bool Static = true;              // the rest-pose rules (RigCheck) too
    public string[]? Only;                  // these joints only
    public string? ClipsFrom;               // the clips another mesh lists (the same rig before a change)
}

public static partial class RigDoctor
{
    [GeneratedRegex("^\\s*clip\\s+(\\S+)\\s+\"([^\"]+)\"", RegexOptions.Multiline)]
    private static partial Regex ClipLine();

    // The clips a mesh lists, by name, with the files that exist.
    public static List<(string Name, string Path)> ClipsOf(string meshPath)
    {
        var clips = new List<(string, string)>();
        var folder = Path.GetDirectoryName(Path.GetFullPath(meshPath))!;
        foreach (Match m in ClipLine().Matches(File.ReadAllText(meshPath)))
        {
            var path = Path.Combine(folder, m.Groups[2].Value);
            if (File.Exists(path)) clips.Add((m.Groups[1].Value, path));
        }
        return clips;
    }

    private static string Side(string side) => side switch { "out" => "on its outer side", "in" => "on its inner side", "above" => "above it", "below" => "below it", "front" => "in front of it", "back" => "behind it", _ => side };

    public static DoctorReport Run(Rigged rig, DoctorOptions o)
    {
        var report = new DoctorReport();
        var mesh = rig.Mesh;
        var h = mesh.H;
        var zones = JointScan.Zones(rig);
        if (o.Only != null) zones = zones.Where(z => o.Only.Contains(z.Name)).ToList();
        foreach (var zone in zones) report.Joints[zone.Name] = new JointWorst { Zone = zone };
        var best = new Dictionary<(string Joint, string Kind), Fault>();
        static bool Small(JointZone z) => z.Minor;

        void Judge(JointZone zone, string kind, string where, bool hard, float value, float warn, float fail, Vector3 at, Vector3 rest, Posed? posed, Func<string> text, (int, int)? edge = null, Vector3? look = null, string blame = "rig")
        {
            var size = MathF.Abs(value);
            if (size < warn) return;
            var level = size >= fail && !hard && !Small(zone) && blame == "rig" ? "fail" : "warn";
            var severity = float.IsFinite(fail) ? size / fail : 0.5f * size / warn;
            var slot = (zone.Name, blame == "rig" ? kind : kind + "/" + blame);
            if (best.TryGetValue(slot, out var had) && (had.Level == "fail" && level != "fail" || had.Level == level && had.Severity >= severity)) return;
            best[slot] = new Fault
            {
                Level = level, Kind = kind, Joint = zone.Name, Where = where + (hard ? " (hard case)" : ""), Value = value, Limit = level == "fail" ? fail : warn, Severity = severity,
                At = at, Rest = rest, Radius = zone.Radius, Posed = posed, Text = text(), Edge = edge, Look = look, Blame = blame,
            };
        }

        // ---- at rest ----
        if (o.Static)
        {
            foreach (var rule in RigCheck.Run(rig))
            {
                if (rule.Status == "pass") continue;
                var fault = new Fault { Level = rule.Status, Kind = "check", Joint = rule.Name, Value = (float)rule.Value, Severity = rule.Status == "fail" ? 1.5f : 0.6f, Text = rule.Detail, At = (mesh.Min + mesh.Max) * 0.5f };
                fault.Rest = fault.At;
                if (rule.Name == "shoulders in the cap")
                {
                    var rows = ShoulderProbe.Run(rig).Where(r => r.Shape.Found).ToList();
                    var worst = rows.MaxBy(r => MathF.Abs(r.Rise - RigFit.ShoulderRise))!;
                    fault.Joint = worst.Side + "Arm";
                    fault.At = fault.Rest = worst.Joint;
                    fault.Radius = worst.Shape.Radius;
                    fault.Severity = 2;
                    fault.Text = "shoulders in the cap: " + rule.Detail;
                }
                report.Faults.Add(fault);
            }
            foreach (var zone in zones)
            {
                if (zone.Jump < DoctorLimits.JumpWarn || zone.JumpLength > DoctorLimits.JumpEdge || Small(zone)) continue;
                var at = (mesh.P[zone.JumpEdge.A] + mesh.P[zone.JumpEdge.B]) * 0.5f;
                report.Faults.Add(new Fault
                {
                    Kind = "jump", Joint = zone.Name, Value = zone.Jump, Limit = DoctorLimits.JumpWarn, Severity = 0.5f * zone.Jump / DoctorLimits.JumpWarn, At = at, Rest = at, Radius = zone.Radius, Edge = zone.JumpEdge,
                    Text = $"{zone.Name}'s share of the weight steps {zone.Jump:0.00} across one edge {zone.JumpLength:0.0} radii long: the two sides move as separate pieces",
                });
            }
        }

        // ---- posed: the test poses, then the clips frame by frame ----
        float[]? insideAtRest = null;
        void State(string where, bool hard, Posed posed, bool through)
        {
            foreach (var zone in zones)
            {
                var r = JointScan.Read(rig, zone, posed);
                if (r.Bend < JointScan.MinBend) continue;
                var worst = report.Joints[zone.Name];
                var joint = posed.Heads[zone.Bone];
                // Rolled about its own length past what a joint does: the surface narrows there by the cosine
                // of half the roll, whatever the weights. The clip's or the pose's to change, not the rig's.
                var rolled = r.Twist >= DoctorLimits.TwistClip;
                if (rolled || r.Bend > DoctorLimits.Turn(zone.Name))
                {
                    var whose = where.Contains(':') ? "clip" : "pose";
                    if (MathF.Abs(r.Volume) > MathF.Abs(worst.Twisted.Value)) worst.Twisted = (r.Volume, where);
                    Judge(zone, "volume", where, hard, r.Volume, DoctorLimits.VolumeWarn, DoctorLimits.VolumeFail, joint, zone.At, posed,
                        () => $"{zone.Name} {(r.Volume < 0 ? "loses" : "gains")} {MathF.Abs(r.Volume) * 100:0} % of the volume around it where the {whose} " +
                              (rolled ? $"rolls it {r.Twist:0} degrees about its own length (turned {r.Bend:0} in all): no weights hold a roll past {DoctorLimits.TwistClip:0} at one joint"
                                      : $"turns it {r.Bend:0} degrees from rest ({r.Twist:0} about its own length): a body turns this joint {DoctorLimits.Turn(zone.Name):0} at most"),
                        null, r.Volume < 0 ? r.LossAt : r.GainAt, whose);
                    continue;
                }
                if (MathF.Abs(r.Volume) > MathF.Abs(worst.Volume.Value)) worst.Volume = (r.Volume, where);
                if (r.Gain > worst.Gain.Value) worst.Gain = (r.Gain, where);
                if (r.Loss > worst.Loss.Value) worst.Loss = (r.Loss, where);
                if (r.Stretch > worst.Stretch.Value) worst.Stretch = (r.Stretch, where);
                if (worst.Squash.Where == null || r.Squash < worst.Squash.Value) worst.Squash = (r.Squash, where);
                if (r.CreaseLength > worst.Crease.Value) worst.Crease = (r.CreaseLength, where);
                if (r.RidgeLength > worst.Ridge.Value) worst.Ridge = (r.RidgeLength, where);
                Judge(zone, "volume", where, hard, r.Volume, DoctorLimits.VolumeWarn, DoctorLimits.VolumeFail, joint, zone.At, posed,
                    () => $"{zone.Name} {(r.Volume < 0 ? "loses" : "gains")} {MathF.Abs(r.Volume) * 100:0} % of the volume around it (bent {r.Bend:0} degrees, {r.Twist:0} of them about its own length), most " +
                          (r.Volume < 0 ? $"{Side(r.LossSide)} ({r.Loss * 100:0} %)" : $"{Side(r.GainSide)} ({r.Gain * 100:0} %)"), null, r.Volume < 0 ? r.LossAt : r.GainAt);
                Judge(zone, "stretch", where, hard, r.Stretch, DoctorLimits.StretchWarn, DoctorLimits.StretchFail, (posed.P[r.StretchEdge.A] + posed.P[r.StretchEdge.B]) * 0.5f,
                    (mesh.P[r.StretchEdge.A] + mesh.P[r.StretchEdge.B]) * 0.5f, posed, () => $"an edge at {zone.Name} is x{r.Stretch:0.0} its rest length (vertices {r.StretchEdge.A}/{r.StretchEdge.B})", r.StretchEdge);
                Judge(zone, "crease", where, hard, r.CreaseLength, DoctorLimits.CreaseWarn, float.PositiveInfinity, (posed.P[r.CreaseEdge.A] + posed.P[r.CreaseEdge.B]) * 0.5f,
                    (mesh.P[r.CreaseEdge.A] + mesh.P[r.CreaseEdge.B]) * 0.5f, posed, () => $"{zone.Name}: {r.CreaseLength:0.0} radii of edges folded in that are not at rest (deepest {r.Crease:0} degrees, at vertices {r.CreaseEdge.A}/{r.CreaseEdge.B})", r.CreaseEdge);
                Judge(zone, "ridge", where, hard, r.RidgeLength, DoctorLimits.RidgeWarn, float.PositiveInfinity, (posed.P[r.RidgeEdge.A] + posed.P[r.RidgeEdge.B]) * 0.5f,
                    (mesh.P[r.RidgeEdge.A] + mesh.P[r.RidgeEdge.B]) * 0.5f, posed, () => $"{zone.Name}: {r.RidgeLength:0.0} radii of edges folded out that are not at rest (sharpest {r.Ridge:0} degrees, at vertices {r.RidgeEdge.A}/{r.RidgeEdge.B}): a shelf or a lobe", r.RidgeEdge);
            }
            if (!through) return;
            insideAtRest ??= PoseTest.InsideDepth(mesh);
            var moved = mesh.Moved(posed.P);
            var inside = PoseTest.InsideDepth(moved, out var exit);
            // By pair of body parts (the vertex's, and the one whose surface it is under): how many, and the deepest.
            var pairs = new Dictionary<(string, string), (int Count, int Deep)>();
            for (var v = 0; v < inside.Length; v++)
            {
                if (inside[v] <= 0 || insideAtRest[v] > 0 || exit[v] < 0) continue;
                int a = rig.Dominant(v), b = rig.Dominant(mesh.Tris[exit[v]].A);
                if (a < 0 || b < 0) continue;
                // Within one part (a finger in its palm, a calf on its thigh) and across one joint (the arm and its collar) the surface folds, and the crease read at that joint says it.
                string partA = Part(a), partB = Part(b);
                if (partA == partB || rig.Bones[a].ParentIndex == b || rig.Bones[b].ParentIndex == a) continue;
                var pair = string.CompareOrdinal(partA, partB) < 0 ? (partA, partB) : (partB, partA);
                var had = pairs.GetValueOrDefault(pair, (0, v));
                pairs[pair] = (had.Item1 + 1, inside[v] > inside[had.Item2] ? v : had.Item2);
            }
            foreach (var (pair, (count, deep)) in pairs)
            {
                var depth = inside[deep] / h;
                if (count < DoctorLimits.ThroughCount || depth < DoctorLimits.ThroughDepth) continue;
                var key = (pair.Item1 + "/" + pair.Item2, "through");
                // A pose or a clip's frame before a hard case: the hard case is named only when nothing else shows the pair.
                if (best.TryGetValue(key, out var was) && (was.Value >= depth && was.Hard == hard || !was.Hard && hard)) continue;
                int own = rig.Dominant(deep), other = rig.Dominant(mesh.Tris[exit[deep]].A);
                best[key] = new Fault
                {
                    Kind = "through", Joint = rig.Short[own], Where = where + (hard ? " (hard case)" : ""), Hard = hard, Blame = where.Contains(':') ? "clip" : "pose", Value = depth, Limit = DoctorLimits.ThroughDepth, Severity = 0.4f + depth, At = posed.P[deep], Rest = mesh.P[deep],
                    Radius = 0.04f * h, Posed = posed,
                    Text = $"{pair.Item1} and {pair.Item2} pass through each other: {count} vertices inside, {rig.Short[own]} {inside[deep] * 100:0.0} cm ({depth * 100:0.0} % of the height) under {rig.Short[other]}'s surface",
                };
            }
        }
        string Part(int bone) => PoseTest.Segment(rig, bone) switch
        {
            var s when s.StartsWith("upperarm", StringComparison.Ordinal) => "arm" + s[8..],
            var s when s.StartsWith("forearm", StringComparison.Ordinal) => "arm" + s[7..],
            var s when s.StartsWith("thigh", StringComparison.Ordinal) => "leg" + s[5..],
            var s when s.StartsWith("calf", StringComparison.Ordinal) => "leg" + s[4..],
            var s => s,
        };

        foreach (var pose in o.Poses)
        {
            State(pose.Name, pose.Hard, PoseTest.Apply(rig, pose), true);
        }
        if (o.Clips)
            foreach (var (name, path) in ClipsOf(o.ClipsFrom ?? rig.Path))
            {
                var play = ClipPlayback.Load(rig, path);
                for (var f = 0; f < play.Frames; f++) State($"{name}:{f}", false, play.Skin(f), o.ThroughEvery > 0 && f % o.ThroughEvery == 0);
            }

        // ---- the list ----
        foreach (var fault in best.Values)
        {
            report.Faults.Add(fault);
        }
        // The same spot found from two joints: the nearer joint's (the smaller zone) stays.
        var kept = new List<Fault>();
        foreach (var fault in report.Faults.OrderBy(f => f.Radius))
        {
            if (fault.Kind is "stretch" or "crease" or "ridge" && kept.Any(k => k.Kind == fault.Kind && k.Where == fault.Where && (k.At - fault.At).Length() < 0.6f * MathF.Max(k.Radius, fault.Radius))) continue;
            kept.Add(fault);
        }
        // The same fault on both sides of the body: one line, the worse side's, naming the other.
        static string Twin(string name) => name.StartsWith("Left", StringComparison.Ordinal) ? "Right" + name[4..] : name.StartsWith("Right", StringComparison.Ordinal) ? "Left" + name[5..] : "";
        foreach (var fault in kept.ToList())
        {
            if (fault.Kind is "check" or "through" || !kept.Contains(fault)) continue;
            var twin = kept.Find(k => k != fault && k.Kind == fault.Kind && k.Joint == Twin(fault.Joint) && k.Level == fault.Level && k.Blame == fault.Blame && k.Where == fault.Where);
            if (twin == null) continue;
            var (stays, goes) = fault.Severity >= twin.Severity ? (fault, twin) : (twin, fault);
            stays.Text += FormattableString.Invariant($" ({goes.Joint} the same: {goes.Value:+0.00;-0.00})");
            kept.Remove(goes);
        }
        report.Faults =[.. kept.OrderBy(f => f.Level == "fail" ? 0 : 1).ThenBy(f => f.Blame == "rig" ? 0 : 1).ThenByDescending(f => f.Severity).ThenBy(f => f.Joint, StringComparer.Ordinal).ThenBy(f => f.Kind, StringComparer.Ordinal)];
        return report;
    }

    // Where to look at a fault from: the side it is on, a direction nothing stands in.
    public static View LookFrom(Rigged rig, Fault fault)
    {
        if (fault.View != null) return fault.View;
        var h = rig.Mesh.H;
        var positions = fault.Posed?.P ?? rig.Mesh.P;
        var moved = fault.Posed != null ? rig.Mesh.Moved(positions) : rig.Mesh;
        var look = fault.Look ?? fault.At;
        // Outward at the spot: its edge's normals, else away from the joint, else the front.
        Vector3 hint;
        if (fault.Edge is { } e) hint = moved.Normal[e.A] + moved.Normal[e.B];
        else if (fault.Look is { } l && (l - fault.At).Length() > 1e-4f) hint = l - fault.At;
        else hint = new Vector3(0.3f * MathF.Sign(fault.At.X - rig.Cx), 0.15f, 1);
        hint = hint.Length() > 1e-5f ? Vector3.Normalize(hint) : Vector3.UnitZ;
        var best = hint;
        var bestScore = float.MinValue;
        var far = 0.6f * h;
        var candidates = new List<Vector3> { hint };
        for (var y = -1; y <= 1; y++)
            for (var k = 0; k < 8; k++)
                candidates.Add(Vector3.Normalize(new Vector3(MathF.Cos(k * MathF.PI / 4), 0.45f * y, MathF.Sin(k * MathF.PI / 4))));
        foreach (var d in candidates)
        {
            if (MathF.Abs(d.Y) > 0.9f) continue;
            var blocked = moved.Cast(look + d * 0.004f * h, d, far) != null;
            // From the body's own side of the spot, so what is around it reads: a view across the chest puts the head in the way.
            var across = MathF.Abs(look.X - rig.Cx) > 0.02f * h ? MathF.Max(0, -d.X * MathF.Sign(look.X - rig.Cx)) : 0;
            var score = Vector3.Dot(d, hint) - (blocked ? 1.5f : 0) - 0.1f * MathF.Abs(d.Y) - 0.8f * across;
            if (score > bestScore) (best, bestScore) = (d, score);
        }
        var radius = Math.Clamp(3.2f * fault.Radius, 0.09f * h, 0.25f * h);
        return fault.View = new View { Name = FormattableString.Invariant($"at:{look.X:0.####},{look.Y:0.####},{look.Z:0.####}:{best.X:0.###},{best.Y:0.###},{best.Z:0.###}:{radius:0.###}"), Centre = look, Radius = radius, Back = best };
    }
}
