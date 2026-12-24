//
//  `rig doctor`: the one check that can fail. It runs the rig's static rules (RigCheck), then
//  every test pose and every frame of the clips the mesh has, and judges each joint by its own
//  worst case in its own zone (JointScan), never by an average over the mesh. What comes out is a
//  short ranked list of faults: the joint, the pose or the clip's frame, the number against its
//  limit, where to look (a cropped close-up of that spot) and the command most likely to put it
//  right.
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
    public string Fix = "";                 // a command to run as it stands, or none
    public string Advice = "";              // what to do when no one command does it
    public string? CropFile;                // its own close-up, when the run wrote one
    public bool Hard;                       // found in a pose marked hard
    public string Blame = "rig";            // rig | clip | pose: whose it is to fix (a clip's or a pose's never fails the rig)
    public Posed? Posed;
    public (int A, int B)? Edge;            // the edge it is read on
    public List<(int A, int B)>? Edges;     // a patch's edges, drawn in red (the score tools' faces)
    public Vector3? Look;                   // a place on the surface to look at (the fault's own when it is on the surface)
    public int Painted, Near;               // of the vertices within the joint's radius of the spot (at rest), how many were painted by hand
    public int Crop = -1;                   // its tile on the sheet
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
    public List<string> Poses = [], Clips = [];
    public int States;
    public int Painted;                     // vertices with weights painted by hand (RigPaint.cs)
    public double Seconds;
    public int Fails => Faults.Count(f => f.Level == "fail");
    public int Warns => Faults.Count(f => f.Level == "warn");
    public int NotTheRigs => Faults.Count(f => f.Blame != "rig");
    public double Score => Math.Max(0, 100 - 25 * Fails - 5 * Warns);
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

    // A fix that acts on a body's weights as they are (Program.InPlace.cs: RigWeightInPlace).
    public static bool InPlaceFix(string fix) =>
        System.Text.RegularExpressions.Regex.IsMatch(fix, @"^MeshConvert rig weight .+ (smooth|blend|assign|mirror|copy)( |$)");

    private static string Mesh(Rigged rig) => rig.Path.Contains(' ') ? $"\"{rig.Path}\"" : rig.Path;
    private static string Side(string side) => side switch { "out" => "on its outer side", "in" => "on its inner side", "above" => "above it", "below" => "below it", "front" => "in front of it", "back" => "behind it", _ => side };
    private static string P(Vector3 p) => FormattableString.Invariant($"{p.X:0.###} {p.Y:0.###} {p.Z:0.###}");

    public static DoctorReport Run(Rigged rig, DoctorOptions o)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = new DoctorReport { Painted = rig.PaintedCount };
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
        var lowShoulders = new HashSet<string>();
        var shoulderFix = "";
        if (o.Static)
        {
            foreach (var rule in RigCheck.Run(rig))
            {
                if (rule.Status == "pass") continue;
                var fault = new Fault { Level = rule.Status, Kind = "check", Joint = rule.Name, Value = (float)rule.Value, Severity = rule.Status == "fail" ? 1.5f : 0.6f, Text = rule.Detail, Fix = rule.Fix ?? "", At = (mesh.Min + mesh.Max) * 0.5f };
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
                    foreach (var r in rows) lowShoulders.Add(r.Side + "Arm");
                    shoulderFix = rule.Fix ?? "";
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
                    Fix = $"MeshConvert rig weight {Mesh(rig)} blend --bone {zone.Name} --width {2 * zone.Radius:0.###}",
                });
            }
        }

        // ---- posed: the test poses, then the clips frame by frame ----
        float[]? insideAtRest = null;
        void State(string where, bool hard, Posed posed, bool through)
        {
            report.States++;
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
                    Advice = "the pose's or the clip's doing when both parts follow their bones: change the pose or the clip; a joint to move only if the parts already meet at rest",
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
            report.Poses.Add(pose.Name);
            State(pose.Name, pose.Hard, PoseTest.Apply(rig, pose), true);
        }
        if (o.Clips)
            foreach (var (name, path) in ClipsOf(o.ClipsFrom ?? rig.Path))
            {
                var play = ClipPlayback.Load(rig, path);
                report.Clips.Add(name);
                for (var f = 0; f < play.Frames; f++) State($"{name}:{f}", false, play.Skin(f), o.ThroughEvery > 0 && f % o.ThroughEvery == 0);
            }

        // ---- the list ----
        foreach (var fault in best.Values)
        {
            if (fault.Kind != "through" && report.Joints.TryGetValue(fault.Joint, out var worst))
            {
                var zone = worst.Zone;
                (fault.Fix, fault.Advice) = fault.Kind switch
                {
                    _ when fault.Blame != "rig" => ("", $"the {fault.Blame}'s to change: keep this joint's turn under {DoctorLimits.Turn(zone.Name):0} degrees and its roll about its own length under {DoctorLimits.TwistClip:0} (a forearm's roll belongs along the forearm, not at the wrist)"),
                    _ when lowShoulders.Contains(zone.Name) => (shoulderFix, "the joint's place first: the `shoulders in the cap` fault"),
                    "stretch" => ($"MeshConvert rig weight {Mesh(rig)} smooth --select \"sphere {P(fault.Rest)} {zone.Radius:0.###}\" --iterations 2", ""),
                    _ when zone.Jump >= 0.6f => ($"MeshConvert rig weight {Mesh(rig)} blend --bone {zone.Name} --width {2 * zone.Radius:0.###}", $"its weight steps {zone.Jump:0.00} across one edge"),
                    _ => ($"MeshConvert rig tune {Mesh(rig)} --joint {zone.Name}", ""),
                };
            }
            report.Faults.Add(fault);
        }
        // A fault on weights painted by hand: no tune, blend or smooth moves them (they are the last weight step).
        if (rig.PaintedCount > 0)
            foreach (var fault in report.Faults)
            {
                if (fault.Kind == "check" || fault.Radius <= 0) continue;
                var reach = fault.Radius;
                for (var v = 0; v < mesh.P.Length; v++)
                {
                    if ((mesh.P[v] - fault.Rest).Length() > reach) continue;
                    fault.Near++;
                    if (rig.Painted[v]) fault.Painted++;
                }
                var onEdge = fault.Edge is { } e && (rig.Painted[e.A] || rig.Painted[e.B]);
                if (fault.Painted == 0 && !onEdge) continue;
                fault.Text += $"; {fault.Painted} of the {fault.Near} vertices within {reach * 100:0.#} cm of it have weights painted by hand{(onEdge ? " (the edge's own among them)" : "")}";
                if (fault.Blame != "rig" || 2 * fault.Painted < fault.Near && !onEdge) continue;
                // Mostly the hand's: the recipe's commands change nothing there.
                fault.Advice = "painted by hand there: a tune, a blend or a smooth leaves those weights as they are. Paint them again in the editor (weight paint, T for the stretch overlay), or give them back to the recipe" +
                               (fault.Fix.Length > 0 ? $" and then: {fault.Fix}" : "");
                fault.Fix = $"MeshConvert rig unpaint {Mesh(rig)} --select \"sphere {P(fault.Rest)} {reach:0.###}\"";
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
        // A body without its rig recipe (a hand-edited master) is not rigged again: a fix is an edit of
        // its weights in place (`rig weight smooth|blend` act on them as they are), else by hand.
        if (rig.Recipe == null && rig.Parent.Length == 0)
            foreach (var fault in kept)
            {
                if (fault.Fix.Length == 0 || InPlaceFix(fault.Fix)) continue;
                var was = fault.Fix;
                if (fault.Kind != "check" && fault.Radius > 0)
                {
                    fault.Fix = $"MeshConvert rig weight {Mesh(rig)} smooth --select \"sphere {P(fault.Rest)} {fault.Radius:0.###}\" --iterations 2";
                    fault.Advice = $"no rig recipe: the body is a hand-edited master and is not rigged again; its weights are fixed in place (this smooth, or blend / assign / copy on a selection) or painted by hand (what a rigged body's command would do: {was})" + (fault.Advice.Length > 0 ? "; " + fault.Advice : "");
                }
                else
                {
                    fault.Fix = "";
                    fault.Advice = $"no rig recipe: the body is a hand-edited master and its joints are not placed again by the tool; move the joint by hand in the mesh editor (what a rigged body's command would do: {was})" + (fault.Advice.Length > 0 ? "; " + fault.Advice : "");
                }
            }
        report.Faults =[.. kept.OrderBy(f => f.Level == "fail" ? 0 : 1).ThenBy(f => f.Blame == "rig" ? 0 : 1).ThenByDescending(f => f.Severity).ThenBy(f => f.Joint, StringComparer.Ordinal).ThenBy(f => f.Kind, StringComparer.Ordinal)];
        report.Seconds = watch.Elapsed.TotalSeconds;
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

    // The command that draws a fault's close-up again (larger, another mode, other bones shown).
    public static string ShotCommand(Rigged rig, Fault fault)
    {
        var where = fault.Where.Replace(" (hard case)", "");
        var pose = where == "rest" ? "" : where.LastIndexOf(':') is var c and > 0 ? $" --clip {where[..c]} --frame {where[(c + 1)..]}" : $" --pose {where}";
        return $"MeshConvert rig shot {Mesh(rig)} --view {LookFrom(rig, fault).Name}{pose} --bones 0 --out <png>";
    }

    // The fault's spot as the eye sees it, the spot marked.
    public static Canvas Crop(Rigged rig, Fault fault, int rank, int size = 420)
    {
        var view = LookFrom(rig, fault);
        var look = fault.Look ?? fault.At;
        var number = fault.Kind == "check" ? "" : FormattableString.Invariant($" {fault.Value:+0.00;-0.00}");
        var o = new ShotOptions
        {
            Width = size, Height = size, Positions = fault.Posed?.P, Heads = fault.Posed?.Heads, Tails = fault.Posed?.Tails, Bones = false, Wire = true, CaptionScale = 2,
            Caption = string.Join('\n', $"{rank} {fault.Level.ToUpperInvariant()} {fault.Joint}", $"{fault.Kind}{number}", fault.Where),
        };
        if (fault.Edges is { Count: > 0 } edges) o.MarkEdges = edges;
        else if (fault.Edge is { } edge) o.MarkEdges = [edge];
        else o.Rings = [(look, size * 0.11f)];
        return RigRender.Shot(rig, view, o);
    }

    // One small close-up a fault, each in its own file.
    public static void Crops(Rigged rig, DoctorReport report, string dir, int most = 12, int size = 320)
    {
        Directory.CreateDirectory(dir);
        // An earlier run's close-ups go: the folder holds this run's faults only.
        foreach (var old in Directory.GetFiles(dir, "??_*_*.png"))
            if (char.IsAsciiDigit(Path.GetFileName(old)[0]) && char.IsAsciiDigit(Path.GetFileName(old)[1])) File.Delete(old);
        for (var k = 0; k < report.Faults.Count && k < most; k++)
        {
            var fault = report.Faults[k];
            if (fault.Kind == "check" && fault.Radius <= 0) continue;
            var file = Path.GetFullPath(Path.Combine(dir, $"{k + 1:00}_{fault.Joint.Replace(' ', '_').Replace(':', '_')}_{fault.Kind}.png")).Replace('\\', '/');
            Crop(rig, fault, k + 1, size).Save(file);
            fault.CropFile = file;
        }
    }

    public static Canvas Sheet(Rigged rig, DoctorReport report, int most = 16)
    {
        var tiles = new List<Canvas>();
        for (var k = 0; k < report.Faults.Count && tiles.Count < most; k++)
        {
            var fault = report.Faults[k];
            if (fault.Kind == "check" && fault.Radius <= 0) continue;
            fault.Crop = tiles.Count;
            tiles.Add(Crop(rig, fault, k + 1));
        }
        if (tiles.Count == 0) tiles.Add(RigRender.Shot(rig, RigRender.NamedView(rig, "front"), new ShotOptions { Width = 420, Height = 420, Caption = "no fault" }));
        return RigRender.Sheet($"{Path.GetFileNameWithoutExtension(rig.Path)}: rig doctor, {report.Fails} fail, {report.Warns} warn (each tile: rank, level, joint; measure and number; pose or clip:frame; the spot in red)", tiles, Math.Min(4, tiles.Count));
    }

    public static string Table(DoctorReport report, int most = 12)
    {
        var sb = new StringBuilder();
        sb.Append($"rig doctor: {report.Fails} fail, {report.Warns} warn{(report.NotTheRigs > 0 ? $" ({report.NotTheRigs} of them a clip's or a pose's, not the rig's)" : "")}; {report.Poses.Count} poses, {report.Clips.Count} clips, {report.States} states, {report.Joints.Count} joints{(report.Painted > 0 ? $", {report.Painted} vertices painted by hand" : "")} ({report.Seconds:0.0} s)\n");
        for (var k = 0; k < report.Faults.Count && k < most; k++)
        {
            var f = report.Faults[k];
            var number = f.Kind is "check" ? "" : FormattableString.Invariant($" {f.Value:+0.00;-0.00} (limit {f.Limit:0.00})");
            sb.Append($"{k + 1,3} {(f.Blame == "rig" ? f.Level : f.Blame).ToUpperInvariant(),-4} {f.Joint} {f.Kind}{number} in {f.Where}, at ({P(f.At)})\n");
            sb.Append($"         {f.Text}\n");
            if (f.Fix.Length > 0) sb.Append($"         try: {f.Fix}{(f.Advice.Length > 0 ? "   (" + f.Advice + ")" : "")}\n");
            else if (f.Advice.Length > 0) sb.Append($"         {f.Advice}\n");
        }
        if (report.Faults.Count > most) sb.Append($"    and {report.Faults.Count - most} more ({report.Faults.Skip(most).Count(f => f.Level == "fail")} fail): --top {report.Faults.Count}, or the JSON\n");
        if (report.Faults.Count == 0) sb.Append("    no fault\n");
        return sb.ToString();
    }

    private static double R(double v, int decimals = 3) => Math.Round(v, decimals);
    private static JsonArray A(Vector3 p) => new(R(p.X, 4), R(p.Y, 4), R(p.Z, 4));

    public static JsonObject Json(Rigged rig, DoctorReport report, string? sheet = null)
    {
        var faults = new JsonArray();
        for (var k = 0; k < report.Faults.Count; k++)
        {
            var f = report.Faults[k];
            faults.Add(new JsonObject
            {
                ["rank"] = k + 1, ["level"] = f.Level, ["blame"] = f.Blame, ["kind"] = f.Kind, ["joint"] = f.Joint, ["where"] = f.Where, ["value"] = R(f.Value), ["limit"] = R(f.Limit),
                ["at"] = A(f.At), ["rest"] = A(f.Rest), ["text"] = f.Text, ["fix"] = f.Fix.Length > 0 ? f.Fix : null, ["advice"] = f.Advice.Length > 0 ? f.Advice : null,
                ["crop"] = f.CropFile, ["tile"] = f.Crop >= 0 ? f.Crop + 1 : null, ["painted"] = f.Painted, ["near"] = f.Near,
                ["shot"] = f.Kind == "check" && f.Radius <= 0 ? null : ShotCommand(rig, f),
            });
        }
        var joints = new JsonObject();
        foreach (var (name, w) in report.Joints)
        {
            static JsonObject Worst((float Value, string Where) m) => new() { ["value"] = R(m.Value), ["where"] = m.Where ?? "" };
            joints[name] = new JsonObject
            {
                ["radius"] = R(w.Zone.Radius, 4), ["vertices"] = w.Zone.Vertices.Length, ["minor"] = w.Zone.Minor, ["jump"] = R(w.Zone.Jump), ["jumpEdgeRadii"] = R(w.Zone.JumpLength, 2),
                ["volume"] = Worst(w.Volume), ["gain"] = Worst(w.Gain), ["loss"] = Worst(w.Loss), ["stretch"] = Worst(w.Stretch), ["squash"] = Worst(w.Squash), ["crease"] = Worst(w.Crease), ["ridge"] = Worst(w.Ridge), ["twisted"] = Worst(w.Twisted),
            };
        }
        return new JsonObject
        {
            ["mesh"] = rig.Path, ["result"] = report.Fails > 0 ? "fail" : report.Warns > 0 ? "warn" : "pass", ["sheet"] = sheet, ["score"] = R(report.Score, 1), ["fails"] = report.Fails, ["warns"] = report.Warns, ["notTheRigs"] = report.NotTheRigs, ["paintedVertices"] = rig.PaintedCount, ["states"] = report.States, ["seconds"] = R(report.Seconds, 2),
            ["poses"] = new JsonArray(report.Poses.Select(p => (JsonNode)p).ToArray()), ["clips"] = new JsonArray(report.Clips.Select(p => (JsonNode)p).ToArray()),
            ["limits"] = new JsonObject
            {
                ["volume"] = new JsonArray(DoctorLimits.VolumeWarn, DoctorLimits.VolumeFail),
                ["stretch"] = new JsonArray(DoctorLimits.StretchWarn, DoctorLimits.StretchFail), ["crease"] = DoctorLimits.CreaseWarn, ["ridge"] = DoctorLimits.RidgeWarn,
                ["jump"] = DoctorLimits.JumpWarn, ["through"] = DoctorLimits.ThroughDepth,
            },
            ["faults"] = faults, ["joints"] = joints,
        };
    }
}
