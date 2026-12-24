//
//  Numbers an agent reads a rig by, and the rules that judge it.
//
//    RigProbe.Section   the mesh cut by a plane: its contours, and the one a point lies in (its
//                       centre, its radius as a circle of the same area);
//    RigProbe.Limb      cuts across the line between two points: the centreline with its radius
//                       along it (where a limb bends, where it is thinnest);
//    RigProbe.Joints    per joint: inside the mesh or not, how far off the centre of its limb's
//                       section (a share of the section's radius), its bone's length and that
//                       against the template's (both as shares of the height), and how far it is
//                       from its other side's mirror image;
//    RigCheck.Run       rules with pass / warn / fail and one score (the mean of 1 / 0.5 / 0).
//

using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public sealed class SectionInfo
{
    public int Contours;
    public Contour? Contour;                // the one the point lies in, else the nearest
    public bool Contains;
    public Vector3 Centre;
    public float Radius;
    public float Off;                       // the point's distance from the centre
}

public sealed class JointRow
{
    public int Bone;
    public string Name = "";
    public Vector3 P;
    public bool Inside;
    public float Off = float.NaN;           // share of the section's radius; NaN: not a limb joint
    public float Radius = float.NaN;
    public float Length;
    public float TemplateRatio = float.NaN;
    public float Mirror = float.NaN;        // metres from the other side's mirror image
}

public static class RigProbe
{
    public static (Vector3 U, Vector3 V) Basis(Vector3 normal)
    {
        var u = MathF.Abs(normal.Y) > 0.9f ? Vector3.UnitZ : Vector3.UnitY;
        u = Vector3.Normalize(u - normal * Vector3.Dot(u, normal));
        return (u, Vector3.Cross(normal, u));
    }

    public static bool Contains(Contour c, Vector3 point, Vector3 normal)
    {
        var (u, v) = Basis(normal);
        float qu = Vector3.Dot(point, u), qv = Vector3.Dot(point, v);
        var crossings = 0;
        foreach (var (a, b) in c.Segments)
        {
            float av = Vector3.Dot(a, v), bv = Vector3.Dot(b, v);
            if (av > qv == bv > qv) continue;
            float au = Vector3.Dot(a, u), bu = Vector3.Dot(b, u);
            if (au + (qv - av) / (bv - av) * (bu - au) > qu) crossings++;
        }
        return (crossings & 1) == 1;
    }

    public static SectionInfo Section(RigMesh mesh, Vector3 point, Vector3 axis)
    {
        axis = Vector3.Normalize(axis);
        var contours = mesh.Slice(axis, Vector3.Dot(point, axis));
        var info = new SectionInfo { Contours = contours.Count };
        foreach (var c in contours.OrderBy(c => MathF.Abs(c.Area)))
            if (Contains(c, point, axis)) { info.Contour = c; info.Contains = true; break; }
        info.Contour ??= contours.MinBy(c => (c.Centroid - point).Length());
        if (info.Contour == null) return info;
        info.Centre = info.Contour.Centroid;
        info.Radius = MathF.Sqrt(MathF.Abs(info.Contour.Area) / MathF.PI);
        info.Off = (info.Centre - point).Length();
        return info;
    }

    public static List<(float T, Vector3 Point, SectionInfo Section)> Limb(RigMesh mesh, Vector3 a, Vector3 b, int steps)
    {
        var rows = new List<(float, Vector3, SectionInfo)>();
        for (var k = 0; k <= steps; k++)
        {
            var t = k / (float)steps;
            var p = Vector3.Lerp(a, b, t);
            rows.Add((t, p, Section(mesh, p, b - a)));
        }
        return rows;
    }

    private static readonly string[] Centred = ["spine_01", "spine_02", "spine_03", "neck_01", "upperarm", "lowerarm", "hand", "thigh", "calf", "foot"];

    // Where and across what a joint's limb is cut to see whether the joint is centred (null: not
    // a joint that should be).
    public static (Vector3 Point, Vector3 Axis)? Cut(Rigged rig, int bone)
    {
        var own = rig.Tail[bone] - rig.Head[bone];
        if (own.Length() < 1e-6f) return null;
        own = Vector3.Normalize(own);
        var parent = rig.Bones[bone].ParentIndex;
        var into = parent >= 0 && (rig.Tail[parent] - rig.Head[parent]).Length() > 1e-6f ? Vector3.Normalize(rig.Tail[parent] - rig.Head[parent]) : own;
        if (rig.Extra[bone]) return (rig.Head[bone] + own * 0.15f * rig.Bones[bone].Length, own);
        var joint = rig.Joint(bone);
        if (joint == null || joint.Leaf) return null;
        var stem = joint.Name.EndsWith("_l", StringComparison.Ordinal) || joint.Name.EndsWith("_r", StringComparison.Ordinal) ? joint.Name[..^2] : joint.Name;
        var finger = RigFit.FingerNames.Any(f => stem.StartsWith(f + "_", StringComparison.Ordinal));
        if (finger) return stem.EndsWith("_01", StringComparison.Ordinal) ? null : (rig.Head[bone], Vector3.Normalize(into + own));
        if (!Centred.Contains(stem)) return null;
        return stem switch
        {
            "upperarm" or "thigh" => (rig.Head[bone] + own * 0.25f * rig.Bones[bone].Length, own),
            "hand" or "foot" => (rig.Head[bone], into),
            "lowerarm" or "calf" => (rig.Head[bone], Vector3.Normalize(into + own)),
            _ => (rig.Head[bone], own),
        };
    }

    public static List<JointRow> Joints(Rigged rig)
    {
        var rows = new List<JointRow>();
        var h = rig.Mesh.H;
        var templateHeight = (float)rig.Template.Measures.GetValueOrDefault("height", 1);
        for (var b = 0; b < rig.Bones.Count; b++)
        {
            var row = new JointRow { Bone = b, Name = rig.Short[b], P = rig.Head[b], Inside = rig.Mesh.Inside(rig.Head[b]), Length = rig.Bones[b].Length };
            if (Cut(rig, b) is { } cut)
            {
                var section = Section(rig.Mesh, cut.Point, cut.Axis);
                if (section.Contour != null && section.Radius > 1e-5f)
                {
                    row.Off = section.Contains ? section.Off / section.Radius : MathF.Max(1, section.Off / section.Radius);
                    row.Radius = section.Radius;
                }
            }
            if (rig.Joint(b) is { } joint && joint.Aim.Length > 0)
            {
                var length = (rig.Template.Head(joint.Aim) - joint.Head).Length();
                if (length > 1e-5f) row.TemplateRatio = row.Length / h / (length / templateHeight);
            }
            var other = Recipe.Other(rig.Short[b]);
            if (other != rig.Short[b] && rig.Find(other) is var o and >= 0)
                row.Mirror = (rig.Head[b] - new Vector3(2 * rig.Cx - rig.Head[o].X, rig.Head[o].Y, rig.Head[o].Z)).Length();
            rows.Add(row);
        }
        return rows;
    }
}

public sealed class CheckRule
{
    public string Name = "";
    public string Status = "pass";          // pass | warn | fail
    public string Detail = "";
    public string Fix = "";                 // the command most likely to put it right ("" = none known)
    public double Value;
}

public static class RigCheck
{
    private static readonly string[] Required =
    [
        "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head",
        "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand", "RightShoulder", "RightArm", "RightForeArm", "RightHand",
        "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase",
        "LeftHandIndex1", "LeftHandMiddle1", "LeftHandPinky1", "LeftHandThumb2", "RightHandIndex1", "RightHandMiddle1", "RightHandPinky1", "RightHandThumb2",
    ];

    private static readonly (string Child, string Parent)[] Parents =
    [
        ("Spine", "Hips"), ("Spine1", "Spine"), ("Spine2", "Spine1"), ("LeftUpLeg", "Hips"), ("RightUpLeg", "Hips"), ("LeftLeg", "LeftUpLeg"), ("RightLeg", "RightUpLeg"),
        ("LeftFoot", "LeftLeg"), ("RightFoot", "RightLeg"), ("LeftShoulder", "Spine2"), ("RightShoulder", "Spine2"), ("LeftArm", "LeftShoulder"), ("RightArm", "RightShoulder"),
        ("LeftForeArm", "LeftArm"), ("RightForeArm", "RightArm"), ("LeftHand", "LeftForeArm"), ("RightHand", "RightForeArm"),
    ];

    private static string Worse(string a, string b) => a == "fail" || b == "fail" ? "fail" : a == "warn" || b == "warn" ? "warn" : "pass";

    private static string Grade(double value, double warn, double fail) => value >= fail ? "fail" : value >= warn ? "warn" : "pass";

    public const float CentredWarn = 0.35f, CentredFail = 0.6f;   // `joints centred`: off the section's centre, in its radii
    public const float ShoulderWarnLow = 0.35f, ShoulderWarnHigh = 0.8f, ShoulderFailLow = 0.2f, ShoulderFailHigh = 0.92f;

    public static List<CheckRule> Run(Rigged rig)
    {
        var rules = new List<CheckRule>();
        var mesh = rig.Mesh;
        var h = mesh.H;
        var rows = RigProbe.Joints(rig);
        var n = mesh.P.Length;
        void Add(string name, string status, double value, string detail) => rules.Add(new CheckRule { Name = name, Status = status, Value = Math.Round(value, 4), Detail = detail });
        bool Finger(int b) => rig.Joint(b) is { } j && RigFit.FingerNames.Any(f => j.Name.StartsWith(f + "_", StringComparison.Ordinal));

        // ---- names ----
        var missing = Required.Where(name => rig.Find(name) < 0).ToList();
        var wrong = Parents.Where(p => rig.Find(p.Child) is var c and >= 0 && (rig.Bones[c].ParentIndex < 0 || rig.Short[rig.Bones[c].ParentIndex] != p.Parent)).Select(p => p.Child).ToList();
        var roots = rig.Bones.Count(b => b.ParentIndex < 0);
        Add("names", missing.Count + wrong.Count > 0 || roots != 1 || rig.Bones[0].ParentIndex >= 0 || rig.Short[0] != "Hips" ? "fail" : "pass", missing.Count + wrong.Count,
            missing.Count + wrong.Count == 0 && roots == 1 ? $"the bones the game looks up are there, under one root ({rig.Bones[0].Name})"
            : $"missing: {string.Join(" ", missing)}; wrong parent: {string.Join(" ", wrong)}; roots: {roots}");

        // ---- joints inside ----
        var outside = rows.Where(r => rig.Bones[r.Bone].Deform && !r.Inside).Select(r => r.Name).ToList();
        Add("joints inside", outside.Count == 0 ? "pass" : outside.Count <= 2 ? "warn" : "fail", outside.Count, outside.Count == 0 ? "every joint that moves vertices is inside the mesh" : "outside: " + string.Join(" ", outside));

        // ---- centred ----
        var limb = rows.Where(r => !float.IsNaN(r.Off) && !Finger(r.Bone) && !rig.Extra[r.Bone]).ToList();
        if (limb.Count > 0)
        {
            var worst = limb.MaxBy(r => r.Off)!;
            var off = limb.Where(r => r.Off >= CentredWarn).OrderByDescending(r => r.Off).Select(r => $"{r.Name} {r.Off:0.00}").ToList();
            Add("joints centred", Grade(worst.Off, CentredWarn, CentredFail), worst.Off,
                off.Count == 0 ? $"worst {worst.Name} {worst.Off:0.00} of its section's radius off the centre" : "off centre (share of the radius): " + string.Join(", ", off));
        }

        // ---- symmetry ----
        var symmetric = mesh.Mirror(rig.Cx, mesh.MirrorTolerance) != null;
        var pairs = rows.Where(r => !float.IsNaN(r.Mirror)).ToList();
        if (pairs.Count > 0)
        {
            var worst = pairs.MaxBy(r => r.Mirror)!;
            var share = worst.Mirror / h;
            Add("symmetry", symmetric ? Grade(share, 0.0005, 0.002) : Grade(share, 0.03, 0.08), share,
                $"{(symmetric ? "the mesh is mirror-symmetric" : "the mesh is not mirror-symmetric")}; worst pair {worst.Name} {worst.Mirror * 100:0.##} cm from its mirror image");
        }

        // ---- proportions ----
        {
            var notes = new List<string>();
            var status = "pass";
            float Length(string name) => rig.Find(name) is var b and >= 0 ? rig.Bones[b].Length : 0;
            float TemplateLength(string joint) => rig.Template.Find(joint) is var j and >= 0 && rig.Template.Joints[j].Aim.Length > 0 ? (rig.Template.Head(rig.Template.Joints[j].Aim) - rig.Template.Joints[j].Head).Length() : 0;
            foreach (var (a, b, ta, tb) in new[]
                     {
                         ("LeftArm", "LeftForeArm", "upperarm_l", "lowerarm_l"), ("RightArm", "RightForeArm", "upperarm_r", "lowerarm_r"),
                         ("LeftUpLeg", "LeftLeg", "thigh_l", "calf_l"), ("RightUpLeg", "RightLeg", "thigh_r", "calf_r"),
                         ("Spine", "Spine1", "spine_01", "spine_02"), ("Spine1", "Spine2", "spine_02", "spine_03"),
                     })
            {
                if (Length(a) <= 0 || Length(b) <= 0 || TemplateLength(ta) <= 0 || TemplateLength(tb) <= 0) continue;
                var ratio = Length(a) / Length(b) / (TemplateLength(ta) / TemplateLength(tb));
                var grade = ratio is >= 0.6f and <= 1.65f ? "pass" : ratio is >= 0.45f and <= 2.2f ? "warn" : "fail";
                if (grade != "pass") notes.Add($"{a}/{b} is x{ratio:0.00} the template's");
                status = Worse(status, grade);
            }
            foreach (var r in rows.Where(r => r.Name.StartsWith("Left", StringComparison.Ordinal) && rig.Bones[r.Bone].Deform))
            {
                var o = rig.Find(Recipe.Other(r.Name));
                if (o < 0 || r.Length < 1e-4f) continue;
                var difference = MathF.Abs(rig.Bones[o].Length - r.Length) / r.Length;
                var grade = Grade(difference, 0.08, 0.2);
                if (grade != "pass") notes.Add($"{r.Name} and its other side differ by {difference:P0} in length");
                status = Worse(status, grade);
            }
            Add("proportions", status, notes.Count, notes.Count == 0 ? "upper/lower limb and spine ratios within x0.6..x1.65 of the template's, left and right bones alike" : string.Join("; ", notes));
        }

        // ---- fingers ----
        {
            var notes = new List<string>();
            var status = "pass";
            var chains = 0;
            foreach (var r in rows.Where(r => Finger(r.Bone) && rig.Bones[r.Bone].Deform))
            {
                var joint = rig.Joint(r.Bone)!;
                var last = joint.Name.Contains("_03_", StringComparison.Ordinal);
                if (joint.Name.Contains("_01_", StringComparison.Ordinal)) chains++;
                if (!r.Inside) { notes.Add($"{r.Name} outside the mesh"); status = Worse(status, "fail"); }
                if (!float.IsNaN(r.Off) && r.Off >= 0.7f) { notes.Add($"{r.Name} {r.Off:0.00} off its finger's centre"); status = Worse(status, r.Off >= 1 ? "fail" : "warn"); }
                var hand = rig.Find(r.Name.StartsWith("Left", StringComparison.Ordinal) ? "LeftHand" : "RightHand");
                if (!float.IsNaN(r.Radius) && hand >= 0 && RigProbe.Cut(rig, hand) is { } wrist && r.Radius > 0.8f * RigProbe.Section(mesh, wrist.Point, wrist.Axis).Radius)
                {
                    notes.Add($"{r.Name} lies in a section as wide as the wrist (not in a finger of its own)");
                    status = Worse(status, "warn");
                }
                if (!last || r.Length < 1e-4f) continue;
                // The last bone should end at the fingertip: where its line leaves the mesh.
                var along = Vector3.Normalize(rig.Tail[r.Bone] - rig.Head[r.Bone]);
                var (exit, tri) = mesh.CastHit(rig.Head[r.Bone], along, 4 * r.Length);
                var short_ = tri < 0 ? 3f : (exit - r.Length) / r.Length;
                if (MathF.Abs(short_) > 0.3f) { notes.Add($"{r.Name}'s tip is {MathF.Abs(short_):P0} of its length {(short_ > 0 ? "short of" : "past")} the fingertip"); status = Worse(status, MathF.Abs(short_) > 0.6f ? "fail" : "warn"); }
            }
            Add("fingers", status, notes.Count, notes.Count == 0 ? $"{chains} finger chains, each joint inside its own finger, tips at the fingertips" : string.Join("; ", notes));
        }

        // ---- extra bones ----
        var extras = rows.Where(r => rig.Extra[r.Bone]).ToList();
        if (extras.Count > 0)
        {
            var notes = new List<string>();
            var status = "pass";
            foreach (var r in extras)
            {
                if (!r.Inside) { notes.Add($"{r.Name} starts outside the mesh"); status = Worse(status, "warn"); }
                if (!mesh.Inside((rig.Head[r.Bone] + rig.Tail[r.Bone]) * 0.5f)) { notes.Add($"{r.Name}'s middle is outside the mesh (a curved part: its straight bone crosses the hollow)"); status = Worse(status, "warn"); }
                var isLast = !rig.Bones.Any(b => b.ParentIndex == r.Bone);
                if (!isLast || r.Length < 1e-4f) continue;
                // The last bone should end where its part does: the farthest of its own vertices along it.
                var along = Vector3.Normalize(rig.Tail[r.Bone] - rig.Head[r.Bone]);
                var end = float.MinValue;
                for (var v = 0; v < n; v++)
                    if (rig.W[v].Any(w => w.Bone == r.Bone && w.W >= 0.5f)) end = MathF.Max(end, Vector3.Dot(mesh.P[v] - rig.Head[r.Bone], along));
                var short_ = end == float.MinValue ? 0f : (end - r.Length) / r.Length;
                if (MathF.Abs(short_) > 0.35f) { notes.Add($"{r.Name}'s tip is {MathF.Abs(short_):P0} of its length {(short_ > 0 ? "short of" : "past")} the part's end"); status = Worse(status, "warn"); }
            }
            Add("extra bones", status, notes.Count, notes.Count == 0 ? $"{extras.Count} extra bones inside their parts, tips at the ends" : string.Join("; ", notes));
        }

        // ---- weights ----
        var unweighted = 0;
        var tooMany = 0;
        for (var v = 0; v < n; v++)
        {
            var sum = rig.W[v].Sum(w => w.W);
            if (rig.W[v].Length == 0 || MathF.Abs(sum - 1) > 0.002f) unweighted++;
            if (rig.W[v].Length > 4) tooMany++;
        }
        Add("weights: every vertex", unweighted + tooMany == 0 ? "pass" : "fail", unweighted, unweighted + tooMany == 0 ? $"all {n} vertices weighted, sums 1, at most 4 bones" : $"{unweighted} vertices without weights or not summing to 1, {tooMany} with more than 4 bones");
        var onLeaf = Enumerable.Range(0, n).Count(v => rig.W[v].Any(w => !rig.Bones[w.Bone].Deform));
        if (onLeaf > 0) Add("weights: leaf bones", "fail", onLeaf, $"{onLeaf} vertices weighted to a bone marked deform=#false");

        // Islands: a bone's vertices (weight 0.25 or more) in more than one patch of one part of the mesh.
        {
            var part = new int[n];
            Array.Fill(part, -1);
            var parts = 0;
            var stack = new Stack<int>();
            for (var i = 0; i < n; i++)
            {
                if (part[i] >= 0) continue;
                part[i] = parts;
                stack.Push(i);
                while (stack.TryPop(out var v))
                    foreach (var w in mesh.Adj[v])
                        if (part[w] < 0) { part[w] = parts; stack.Push(w); }
                parts++;
            }
            var islands = 0;
            var worst = (Count: 0, Bone: "", At: Vector3.Zero);
            var seen = new int[n];
            for (var b = 0; b < rig.Bones.Count; b++)
            {
                var holds = new bool[n];
                var any = false;
                for (var v = 0; v < n; v++)
                    if (rig.W[v].Any(w => w.Bone == b && w.W >= 0.25f)) { holds[v] = true; any = true; }
                if (!any) continue;
                var patches = new Dictionary<int, List<(int Size, int First)>>();
                for (var v = 0; v < n; v++)
                {
                    if (!holds[v] || seen[v] == b + 1) continue;
                    var size = 0;
                    seen[v] = b + 1;
                    stack.Push(v);
                    while (stack.TryPop(out var x))
                    {
                        size++;
                        foreach (var w in mesh.Adj[x])
                            if (holds[w] && seen[w] != b + 1) { seen[w] = b + 1; stack.Push(w); }
                    }
                    if (!patches.TryGetValue(part[v], out var list)) patches[part[v]] = list = [];
                    list.Add((size, v));
                }
                var stray = patches.Values.Sum(list => list.Sum(x => x.Size) - list.Max(x => x.Size));
                islands += stray;
                if (stray > worst.Count)
                {
                    var where = patches.Values.SelectMany(list => list.OrderByDescending(x => x.Size).Skip(1)).MaxBy(x => x.Size);
                    worst = (stray, rig.Short[b], mesh.P[where.First]);
                }
            }
            Add("weights: islands", islands == 0 ? "pass" : islands <= 0.005 * n ? "warn" : "fail", islands,
                islands == 0 ? "each bone's vertices in one patch" : $"{islands} vertices in stray patches of a bone's weights (most: {worst.Bone}, {worst.Count}, one around ({worst.At.X:0.###} {worst.At.Y:0.###} {worst.At.Z:0.###}))");
        }

        // The wrong side: a vertex clear of the middle with weight on the other side's limb.
        {
            var count = 0;
            var example = "";
            // Clear of the middle: past half way to the hip joints (the crotch between them is both legs').
            var clear = MathF.Max(0.03f * h, rig.Find("LeftUpLeg") is var hip and >= 0 ? 0.5f * MathF.Abs(rig.Head[hip].X - rig.Cx) : 0);
            for (var v = 0; v < n; v++)
            {
                var side = mesh.P[v].X - rig.Cx;
                if (MathF.Abs(side) < clear) continue;
                foreach (var (bone, w) in rig.W[v])
                {
                    var name = rig.Short[bone];
                    var wrongSide = side > 0 ? name.StartsWith("Right", StringComparison.Ordinal) : name.StartsWith("Left", StringComparison.Ordinal);
                    if (!wrongSide || w < 0.1f || name.EndsWith("Shoulder", StringComparison.Ordinal)) continue;
                    count++;
                    if (example.Length == 0) example = $"vertex {v} at ({mesh.P[v].X:0.###} {mesh.P[v].Y:0.###} {mesh.P[v].Z:0.###}) has {w:0.##} on {name}";
                    break;
                }
            }
            Add("weights: wrong side", count == 0 ? "pass" : "fail", count, count == 0 ? "no vertex weighted to the other side's limb" : $"{count} vertices; {example}");
        }

        if (symmetric)
        {
            var twin = mesh.Mirror(rig.Cx, mesh.MirrorTolerance)!;
            var worst = 0f;
            var where = "";
            // A vertex painted by hand (or its twin) is a person's choice: not graded, counted.
            var paintedOff = 0;
            for (var v = 0; v < n; v++)
            {
                if (twin[v] < 0) continue;
                var painted = rig.Painted.Length == n && (rig.Painted[v] || rig.Painted[twin[v]]);
                var off = false;
                foreach (var (bone, w) in rig.W[v])
                {
                    var other = rig.Find(Recipe.Other(rig.Short[bone]));
                    var theirs = rig.W[twin[v]].Where(x => x.Bone == other).Sum(x => x.W);
                    if (painted) { off |= MathF.Abs(w - theirs) > 0.0015f; continue; }
                    if (MathF.Abs(w - theirs) <= worst) continue;
                    worst = MathF.Abs(w - theirs);
                    where = $" (vertex {v} at ({mesh.P[v].X:0.###} {mesh.P[v].Y:0.###} {mesh.P[v].Z:0.###}), {rig.Short[bone]} {w:0.###} against {theirs:0.###})";
                }
                if (off && rig.Painted[v]) paintedOff++;
            }
            var grade = Grade(worst, 0.0015, 0.02);
            if (paintedOff > 0 && grade == "pass") grade = "warn";
            Add("weights: symmetric", grade, worst, $"the largest difference between a vertex's weights and its mirror twin's is {worst:0.###}{where}" +
                (paintedOff > 0 ? $"; {paintedOff} vertices painted by hand differ from their twins (not graded: paint the other side too, or leave it if one side is meant to differ)" : ""));
        }
        // ---- shoulders ----
        // Where the upper arm turns: hand-made A-posed rigs and the generated figure have the
        // joint 0.50..0.68 of the way from the armpit up to the shoulder's top. At the armpit
        // (0 or under) the cap stays behind when the arm is raised.
        {
            var shoulders = ShoulderProbe.Run(rig).Where(r => r.Shape.Found).ToList();
            if (shoulders.Count > 0)
            {
                var worst = shoulders.MaxBy(r => MathF.Abs(r.Rise - RigFit.ShoulderRise))!;
                var status = shoulders.Max(r => r.Rise is >= ShoulderWarnLow and <= ShoulderWarnHigh ? 0 : r.Rise is >= ShoulderFailLow and <= ShoulderFailHigh ? 1 : 2) switch { 0 => "pass", 1 => "warn", _ => "fail" };
                var detail = string.Join(", ", shoulders.Select(r => $"{r.Side}Arm {r.Rise:0.00}")) + " of the way from the armpit up to the shoulder's top (hand-made rigs 0.50..0.68)";
                if (status != "pass")
                    detail += $": the arm turns about a point {(worst.Rise < RigFit.ShoulderRise ? "under" : "over")} the cap's middle, and the cap {(worst.Rise < RigFit.ShoulderRise ? "stays behind" : "is carried off")} when the arm is raised";
                Add("shoulders in the cap", status, worst.Rise, detail);
                if (status != "pass" && worst.Suggest is { } to)
                    rules[^1].Fix = FormattableString.Invariant($"MeshConvert rig joint {(rig.Path.Contains(' ') ? $"\"{rig.Path}\"" : rig.Path)} {worst.Side}Arm set {to.X:0.####} {to.Y:0.####} {to.Z:0.####} --mirror 1");
            }
        }
        return rules;
    }

    public static double Score(List<CheckRule> rules) =>
        rules.Count == 0 ? 0 : Math.Round(100 * rules.Sum(r => r.Status == "pass" ? 1 : r.Status == "warn" ? 0.5 : 0) / rules.Count, 1);

    public static string Table(List<CheckRule> rules)
    {
        var sb = new StringBuilder();
        sb.Append($"rig check: score {Score(rules)} ({rules.Count(r => r.Status == "pass")} pass, {rules.Count(r => r.Status == "warn")} warn, {rules.Count(r => r.Status == "fail")} fail)\n");
        foreach (var r in rules)
        {
            sb.Append($"  {r.Status.ToUpperInvariant(),-4} {r.Name,-22} {r.Detail}\n");
            if (r.Fix.Length > 0) sb.Append($"  {"",-4} {"",-22} try: {r.Fix}\n");
        }
        return sb.ToString();
    }

    public static JsonObject Json(Rigged rig, List<CheckRule> rules) => new()
    {
        ["mesh"] = rig.Path, ["score"] = Score(rules),
        ["pass"] = rules.Count(r => r.Status == "pass"), ["warn"] = rules.Count(r => r.Status == "warn"), ["fail"] = rules.Count(r => r.Status == "fail"),
        ["rules"] = new JsonArray(rules.Select(r => (JsonNode)new JsonObject { ["name"] = r.Name, ["status"] = r.Status, ["value"] = r.Value, ["detail"] = r.Detail, ["fix"] = r.Fix.Length > 0 ? r.Fix : null }).ToArray()),
    };
}
