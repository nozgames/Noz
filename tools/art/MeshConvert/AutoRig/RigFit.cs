//
//  The fit: a template's joints placed on a standing, A-posed biped from the mesh's own shape
//  (BodyScan's landmarks, HandFit's fingers), each joint where it sits on the template relative
//  to the same landmarks. Positions are in the mesh's space (Y up, left at +X, facing +Z, feet on
//  the ground), keyed by the template's joint names.
//
//    legs    ankle under the leg's narrowest section, hip above the crotch, knee where
//            the leg's centreline bends (else at the template's share of the leg);
//    feet    ball and toe end along the foot's own direction;
//    arms    the contours beside the torso (below the crotch: beside the leg), the shoulder from
//            where the upper arm's line merges into the torso, the wrist at the arm's narrowest
//            section near the template's share, the elbow where the arm bends (else its share);
//    torso   pelvis, spine and neck by height between the hips and the neck's narrowest contour,
//            each as deep in the torso's section as on the template; the head from there to the top;
//    hands   HandFit: each finger found and followed; a hand it can't read takes the template's
//            hand laid over wrist and fingertip.
//
//  A mirror-symmetric mesh gets mirror-symmetric joints (each pair averaged with its twin).
//

using System.Numerics;
using NoZ;

namespace MeshConvert.AutoRig;

public sealed class ExtraChain
{
    public string Name = "";                // bones <Name>1..n
    public string Parent = "";              // a template joint
    public List<Vector3> Points = [];       // base, joints, tip: one bone between each two
    public float Blend = 0.35f;             // the base's blend, as a share of the first bone
    public string Finder = "";              // what found it ("" = given)
}

public sealed class FitOptions
{
    public int Digits;                      // per hand, thumb included; 0 = found
    public List<string> Finders = [];       // extra-bone finders to run (ears)
    public Action<string> Log = _ => { };
}

public sealed class Fit
{
    public Dictionary<string, Vector3> Joints = new(StringComparer.Ordinal);
    public Dictionary<string, string> How = new(StringComparer.Ordinal);     // the rule that placed each joint
    public List<ExtraChain> Extras = [];
    public int Digits = 5;
    public string Hands = "";               // found | template
    public float Cx;
    public bool Symmetric;
    public int[]? Mirror;
    public List<string> Notes = [];
}

public static class RigFit
{
    public static readonly string[] FingerNames = ["thumb", "index", "middle", "ring", "pinky"];
    public static readonly string[] FingerParts = ["01", "02", "03", "04_leaf"];

    public static string Side(int side) => side == BodyScan.Left ? "l" : "r";

    public static Fit Run(RigMesh mesh, RigTemplate t, FitOptions options)
    {
        var log = options.Log;
        var scan = new BodyScan(mesh);
        var fit = new Fit { Cx = scan.Cx };
        var J = fit.Joints;
        float H = scan.H, y0 = scan.Y0, cx = scan.Cx;
        log($"height {H:0.###} m, middle plane x {cx:0.####}, legs apart up to {(scan.LegTop - y0) / H:P0}, crotch {(scan.Crotch - y0) / H:P0} of the height");

        // ---- legs and feet ----
        var tThigh = t.Head("thigh_l");
        var tCalf = t.Head("calf_l");
        var tFoot = t.Head("foot_l");
        var tLeg = (float)t.M("crotch") - tFoot.Y;
        var kneeShare = (tThigh.Y - tCalf.Y) / (tThigh.Y - tFoot.Y);
        var hipY = new float[2];
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
        {
            var s = Side(side);
            var sign = BodyScan.Sign(side);
            var rule = scan.AnkleNarrow(side);
            var ankleY = rule > 0 && rule - y0 <= 0.2f * H
                ? y0 + (rule - y0) * tFoot.Y / (float)t.M("ankle_narrow")
                : y0 + tFoot.Y / (float)t.M("height") * H;
            var legLength = scan.Crotch - ankleY;
            var scale = legLength / tLeg;
            hipY[side] = scan.Crotch + (tThigh.Y - (float)t.M("crotch")) * scale;
            var ankle = scan.LegCentre(side, ankleY);
            var topY = scan.Crotch - 0.04f * legLength;
            var top = scan.LegContour(side, topY) ?? throw new InvalidDataException("a leg has no section below the crotch");
            var hip = new Vector3(
                cx + sign * tThigh.X / (float)t.M("leg_x") * MathF.Abs(top.Centre.X - cx),
                hipY[side],
                top.Centre.Z + (tThigh.Z - (float)t.M("leg_z")) * top.Extent.Z / (float)t.M("leg_depth"));

            // The knee: where the leg's centreline is farthest off the line from its top to the
            // ankle, when that is a real bend near the template's share; else the share.
            var kneeY = hipY[side] + (ankleY - hipY[side]) * kneeShare;
            var from = scan.LegCentre(side, topY);
            var chord = Vector3.Normalize(ankle - from);
            var bend = (Distance: 0f, Y: kneeY);
            for (var k = 1; k < 40; k++)
            {
                var y = topY + (ankleY - topY) * k / 40f;
                var c = scan.LegCentre(side, y) - from;
                var off = (c - chord * Vector3.Dot(c, chord)).Length();
                if (off > bend.Distance) bend = (off, y);
            }
            var bendShare = (hipY[side] - bend.Y) / (hipY[side] - ankleY);
            var kneeHow = "share";
            if (bend.Distance > 0.03f * legLength && MathF.Abs(bendShare - kneeShare) < 0.12f)
            {
                kneeY = bend.Y;
                kneeHow = $"bend {bend.Distance * 100:0.#} cm";
            }
            var knee = scan.LegCentre(side, kneeY);

            // The foot's own direction (its vertices' long axis on the ground), heel to toe.
            var (_, _, points) = scan.Foot(side, y0 + 0.75f * (ankleY - y0));
            var centre = new Vector3(points.Average(p => p.X), 0, points.Average(p => p.Z));
            double sxx = 0, sxz = 0, szz = 0;
            foreach (var p in points)
            {
                double dx = p.X - centre.X, dz = p.Z - centre.Z;
                sxx += dx * dx; sxz += dx * dz; szz += dz * dz;
            }
            var angle = 0.5 * Math.Atan2(2 * sxz, sxx - szz);
            var along = new Vector3((float)Math.Cos(angle), 0, (float)Math.Sin(angle));
            if (along.Z < 0) along = -along;
            if (MathF.Abs(along.Z) < 0.5f) along = Vector3.UnitZ;      // a foot wider than long: straight ahead
            var heel = points.Min(p => Vector3.Dot(p - centre, along));
            var toe = points.Max(p => Vector3.Dot(p - centre, along));
            float tHeel = (float)t.M("heel"), tToe = (float)t.M("toe");
            var tBall = t.Head("ball_l");
            var tLeaf = t.Head("ball_leaf_l");
            var footScale = (ankleY - y0) / tFoot.Y;
            Vector3 OnFoot(Vector3 template)
            {
                var share = (template.Z - tHeel) / (tToe - tHeel);
                var p = centre + along * (heel + (toe - heel) * share);
                return new Vector3(p.X, y0 + template.Y * footScale, p.Z);
            }
            fit.How["calf_" + s] = kneeHow.StartsWith("bend", StringComparison.Ordinal) ? "knee-bend" : "knee-share";
            fit.How["foot_" + s] = rule > 0 && rule - y0 <= 0.2f * H ? "ankle-narrowest" : "ankle-share";
            fit.How["thigh_" + s] = "hip-crotch";
            fit.How["ball_" + s] = fit.How["ball_leaf_" + s] = "foot-axis";
            J["thigh_" + s] = hip;
            J["calf_" + s] = knee;
            J["foot_" + s] = ankle;
            J["ball_" + s] = OnFoot(tBall);
            J["ball_leaf_" + s] = OnFoot(tLeaf);
            log($"leg {s}: ankle {(ankleY - y0) / H:P1} ({(rule > 0 ? "section" : "share")}), knee {(kneeY - y0) / H:P1} ({kneeHow}), hip {(hipY[side] - y0) / H:P1} of the height; foot {(toe - heel) * 100:0.#} cm, turned {Math.Atan2(along.X, along.Z) * 180 / Math.PI:0.#} deg");
        }
        var hipHeight = (hipY[0] + hipY[1]) * 0.5f;

        // ---- arms ----
        var tShoulder = t.Head("upperarm_l");
        var tElbow = t.Head("lowerarm_l");
        var tWrist = t.Head("hand_l");
        var tTip = t.Point("fingertip");
        var tArm = (tTip - tShoulder).Length();
        var elbowShare = (tElbow - tShoulder).Length() / tArm;
        var wristShare = (tWrist - tShoulder).Length() / tArm;
        var tips = new Vector3[2];
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
        {
            var s = Side(side);
            var sign = BodyScan.Sign(side);
            var run = ArmRun(scan, side, hipHeight);
            if (run.Count < 12)
                throw new InvalidDataException($"the {(side == BodyScan.Left ? "left" : "right")} arm was not found as contours beside the torso: the fit needs an A-pose (arms down and away from the body); a T-pose or arms on the body are not read. Give the joints with --joints.");
            var all = run.SelectMany(r => r.Points).ToList();
            var centres = run.Select(r => Centroid(r.Points)).ToList();

            // The upper arm's line, and the shoulder where it merges into the torso.
            var a = centres[Math.Min(centres.Count - 1, (int)(centres.Count * 0.12f))];
            var b = centres[Math.Min(centres.Count - 1, (int)(centres.Count * 0.38f))];
            var down = Vector3.Normalize(b - a);
            var start = (a + b) * 0.5f;
            var shape = scan.Shoulder(start, -down);
            var (station, radius) = (shape.Station, shape.Radius);
            // The arm's root: on its line, the template's distance from where it joins the torso.
            // The arm below is followed from here; the joint itself is set in the shoulder's cap.
            var shoulder = start - down * (station + (float)t.M("shoulder_k") * radius);
            var shoulderHow = "shoulder-cap";
            var joint = ShoulderJoint(scan, shape, sign) ?? Vector3.Zero;
            if (joint == Vector3.Zero)
            {
                // The cap was not read: the root, which is right for a level arm and low on a hanging one.
                joint = shoulder;
                shoulderHow = "shoulder-armpit";
                fit.Notes.Add($"the {(side == BodyScan.Left ? "left" : "right")} shoulder's cap was not read (no armpit and top over it found): the joint is set from where the arm joins the torso and sits low; look at it and set it with `rig joint`");
            }

            // The arm's own surface: what connects to the upper arm on the hand's side of the cut
            // where it left the torso. The fingertip: its point farthest from the shoulder. Its
            // centreline and width: cuts across the shoulder -> tip line.
            var free = start - down * MathF.Max(0, station - 0.012f * H);
            var armReach = mesh.Geodesic([mesh.Nearest(start)], v => Vector3.Dot(mesh.P[v] - free, down) > 0);
            var tip = shoulder;
            for (var v = 0; v < mesh.P.Length; v++)
                if (!float.IsInfinity(armReach[v]) && (mesh.P[v] - shoulder).LengthSquared() > (tip - shoulder).LengthSquared()) tip = mesh.P[v];
            var axis = Vector3.Normalize(tip - shoulder);
            var length = (tip - shoulder).Length();
            bool ArmFace(int f) => mesh.Faces[f].All(v => !float.IsInfinity(armReach[v]));
            var pu = Vector3.Cross(axis, Vector3.UnitZ);
            pu = pu.Length() > 0.1f ? Vector3.Normalize(pu) : Vector3.UnitX;
            var pv = Vector3.Cross(axis, pu);
            const int stations = 80;
            var line = new List<(float At, Vector3 Centre, float Width)>();
            for (var k = 0; k < stations; k++)
            {
                var at = length * (0.15f + 0.85f * (k + 0.5f) / stations);
                var contours = mesh.Slice(axis, Vector3.Dot(shoulder, axis) + at, ArmFace);
                if (contours.Count == 0) continue;
                var centre = Vector3.Zero;
                var weight = 0f;
                Vector2 lo = new(float.MaxValue), hi = new(float.MinValue);
                foreach (var c in contours)
                {
                    centre += c.Centroid * c.Perimeter;
                    weight += c.Perimeter;
                    foreach (var q in c.Points)
                    {
                        var uv = new Vector2(Vector3.Dot(q, pu), Vector3.Dot(q, pv));
                        lo = Vector2.Min(lo, uv);
                        hi = Vector2.Max(hi, uv);
                    }
                }
                line.Add((at, centre / weight, (hi - lo).Length()));
            }
            if (line.Count < 10) throw new InvalidDataException($"the {(side == BodyScan.Left ? "left" : "right")} arm could not be followed from its shoulder to its fingertip. Give the joints in the recipe.");
            Vector3 Along(float share)
            {
                var at = share * length;
                if (at <= line[0].At) return Vector3.Lerp(shoulder, line[0].Centre, at / MathF.Max(1e-6f, line[0].At));
                for (var k = 0; k + 1 < line.Count; k++)
                    if (at <= line[k + 1].At)
                        return Vector3.Lerp(line[k].Centre, line[k + 1].Centre, (at - line[k].At) / (line[k + 1].At - line[k].At));
                return line[^1].Centre;
            }
            // The wrist: from the hand's widest cut toward the shoulder, the narrowest cut, the one
            // nearest the hand when the forearm is as thin all along.
            var wristAt = wristShare;
            var widest = line.Where(l => l.At > 0.6f * length).MaxBy(l => l.Width);
            var window = line.Where(l => l.At <= widest.At && l.At >= widest.At - 0.45f * length && l.At > 0.4f * length).ToList();
            if (window.Count > 0)
            {
                var least = window.Min(l => l.Width);
                wristAt = window.Where(l => l.Width <= 1.1f * least).Max(l => l.At) / length;
            }
            var wrist = Along(wristAt);
            // The elbow: where the centreline is farthest off shoulder -> wrist, when that is a
            // bend near the template's share; else the share.
            var elbowAt = wristAt * elbowShare / wristShare;
            var chord = Vector3.Normalize(wrist - shoulder);
            var bend = (Distance: 0f, At: elbowAt);
            foreach (var (at, c, _) in line)
            {
                var share = at / length;
                if (share >= wristAt) break;
                var off = c - shoulder;
                var d = (off - chord * Vector3.Dot(off, chord)).Length();
                if (d > bend.Distance) bend = (d, share);
            }
            var elbowHow = "share";
            if (bend.Distance > 0.04f * (wrist - shoulder).Length() && MathF.Abs(bend.At - elbowAt) < 0.12f)
            {
                elbowAt = bend.At;
                elbowHow = $"bend {bend.Distance * 100:0.#} cm";
            }
            var elbow = Along(elbowAt);
            if (elbowHow == "share")
            {
                // No bend to read: the template's share of the way from the joint to the wrist, on the arm's line.
                var target = Vector3.Lerp(joint, wrist, elbowShare / wristShare);
                elbow = line.MinBy(l => (l.Centre - target).LengthSquared()).Centre;
            }
            shoulder = joint;
            fit.How["upperarm_" + s] = shoulderHow;
            fit.How["lowerarm_" + s] = elbowHow.StartsWith("bend", StringComparison.Ordinal) ? "elbow-bend" : "elbow-share";
            fit.How["hand_" + s] = "wrist-narrowest";
            fit.How["clavicle_" + s] = "clavicle-template";
            J["upperarm_" + s] = shoulder;
            J["lowerarm_" + s] = elbow;
            J["hand_" + s] = wrist;
            tips[side] = tip;
            var tClavicle = t.Head("clavicle_l");
            var k2 = MathF.Abs(shoulder.X - cx) / tShoulder.X;
            var clavicleY = shoulder.Y + (tClavicle.Y - tShoulder.Y) * k2;
            var chest = scan.Depth(clavicleY);
            J["clavicle_" + s] = new Vector3(cx + sign * tClavicle.X * k2, clavicleY, chest is { } cd ? cd.Back + (cd.Front - cd.Back) * (float)t.M("depth_clavicle_l") : shoulder.Z);
            log($"arm {s}: {run.Count} slices {(run[^1].Y - y0) / H:P0}..{(run[0].Y - y0) / H:P0} of the height, armpit station {station * 100:0.#} cm, radius {radius * 100:0.#} cm, " +
                (shape.Found ? $"armpit ({shape.Pit.X:0.###} {shape.Pit.Y:0.###} {shape.Pit.Z:0.###}), shoulder top {shape.Top:0.###}, " : "") +
                $"shoulder ({shoulder.X:0.###} {shoulder.Y:0.###} {shoulder.Z:0.###}) by {shoulderHow}, elbow at {elbowAt:P0} ({elbowHow}), wrist at {wristAt:P0}, arm {length * 100:0.#} cm");
        }

        // ---- torso and head ----
        var shoulderY = (J["upperarm_l"].Y + J["upperarm_r"].Y) * 0.5f;
        var tPelvis = t.Head("pelvis");
        var tNeck = t.Head("neck_01");
        var legScale = (scan.Crotch - (J["foot_l"].Y + J["foot_r"].Y) * 0.5f) / tLeg;
        var pelvisY = hipHeight + (tPelvis.Y - tThigh.Y) * legScale;
        var narrow = scan.Narrowest(shoulderY, scan.Top - 0.05f * H);
        var tNarrow = (float)t.M("neck_narrow");
        var neckY = shoulderY + (tNeck.Y - tShoulder.Y) / (tNarrow - tShoulder.Y) * (narrow - shoulderY);
        var middle = (J["thigh_l"].Z + J["thigh_r"].Z) * 0.5f;
        void Place(string name, float y)
        {
            var depth = scan.Depth(y);
            var share = (float)t.M("depth_" + name);
            J[name] = new Vector3(cx, y, depth is { } d ? d.Back + (d.Front - d.Back) * share : middle);
        }
        Place("pelvis", pelvisY);
        foreach (var name in new[] { "spine_01", "spine_02", "spine_03" })
            Place(name, pelvisY + (neckY - pelvisY) * (t.Head(name).Y - tPelvis.Y) / (tNeck.Y - tPelvis.Y));
        Place("neck_01", neckY);
        // The skull's top on the middle plane (ears and horns may stand higher than it).
        var tTop = (float)t.M("top");
        var skull = scan.Top;
        var probe = new Vector3(cx, narrow, scan.Depth(narrow) is { } nd ? (nd.Back + nd.Front) * 0.5f : middle);
        if (mesh.LastHit(probe, Vector3.UnitY, scan.Top - narrow + 0.01f * H) is var up and > 0) skull = MathF.Min(scan.Top, narrow + up);
        Place("head", narrow + (skull - narrow) * (t.Head("head").Y - tNarrow) / (tTop - tNarrow));
        // The head's bone runs as the template's does (straight up, about), to where it leaves the
        // skull: a head has no line of its own to follow, and a clip turns it from this rest.
        var headUp = Vector3.Normalize(t.Head("head_leaf") - t.Head("head"));
        var out_ = mesh.LastHit(J["head"], headUp, 2 * (scan.Top - J["head"].Y) + 0.01f * H);
        J["head_leaf"] = J["head"] + headUp * (out_ > 0 ? out_ : skull - J["head"].Y);
        fit.How["head_leaf"] = "head-top";
        log($"torso: pelvis {(pelvisY - y0) / H:P1}, shoulders {(shoulderY - y0) / H:P1}, neck narrowest {(narrow - y0) / H:P1}, neck joint {(neckY - y0) / H:P1}, skull top {(skull - y0) / H:P1} of the height");

        // ---- hands ----
        fit.Digits = 5;
        fit.Hands = "template";
        var hands = new HandFit.Hand?[2];
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
            hands[side] = HandFit.Find(mesh, J["hand_" + Side(side)], tips[side], options.Digits, log, Side(side));
        var found = hands[0] != null && hands[1] != null && hands[0]!.Fingers.Count == hands[1]!.Fingers.Count && hands[0]!.Thumb != null == (hands[1]!.Thumb != null);
        if (!found && (hands[0] != null || hands[1] != null))
            fit.Notes.Add("the two hands did not read alike (" + string.Join(" / ", hands.Select(h => h == null ? "not read" : $"{h.Fingers.Count} fingers{(h.Thumb != null ? " + thumb" : "")}")) + "); both take the template's hand");
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
        {
            var s = Side(side);
            if (found)
            {
                HandFit.Place(mesh, hands[side]!, t, J, s);
                fit.Digits = hands[side]!.Fingers.Count + (hands[side]!.Thumb != null ? 1 : 0);
                fit.Hands = "found";
            }
            else HandFit.PlaceTemplate(mesh, t, J, s, tips[side], cx);
        }
        if (!found && options.Digits is > 0 and < 5)
            fit.Notes.Add($"--fingers {options.Digits} asked, but the hands were not read: the template's five fingers are placed");
        log($"hands: {fit.Hands}, {fit.Digits} digits a hand");
        foreach (var name in J.Keys)
            if (!fit.How.ContainsKey(name)) fit.How[name] = FingerNames.Any(f => name.StartsWith(f + "_", StringComparison.Ordinal)) ? "hand-" + fit.Hands : "torso-depth";

        // ---- symmetry ----
        fit.Mirror = mesh.Mirror(cx, mesh.MirrorTolerance);
        fit.Symmetric = fit.Mirror != null;

        // ---- extra bones ----
        foreach (var finder in options.Finders)
        {
            switch (finder)
            {
                case "ears":
                    var ears = ExtraFinders.Ears(mesh, scan, J["neck_01"].Y, narrow, log);
                    if (ears.Count == 0) fit.Notes.Add("--extra ears: no ears found (no side of the head stands out far enough)");
                    fit.Extras.AddRange(ears);
                    break;
                default:
                    throw new ArgumentException($"--extra {finder}: unknown finder (ears)");
            }
        }
        if (fit.Symmetric) Symmetrise(fit);
        log(fit.Symmetric ? "the mesh is mirror-symmetric: joints made symmetric" : "the mesh is not mirror-symmetric: each side fitted on its own");
        return fit;
    }

    // Each left/right pair averaged with its mirror image, middle joints onto the plane.
    public static void Symmetrise(Fit fit)
    {
        var cx = fit.Cx;
        Vector3 Flip(Vector3 p) => new(2 * cx - p.X, p.Y, p.Z);
        foreach (var name in fit.Joints.Keys.ToList())
        {
            if (BoneSides.Named(name) is not { } other) fit.Joints[name] = fit.Joints[name] with { X = cx };
            else if (name.EndsWith("_l", StringComparison.Ordinal))
            {
                if (!fit.Joints.TryGetValue(other, out var r)) continue;
                var l = (fit.Joints[name] + Flip(r)) * 0.5f;
                fit.Joints[name] = l;
                fit.Joints[other] = Flip(l);
            }
        }
        foreach (var chain in fit.Extras)
        {
            if (chain.Points.Count == 0 || chain.Points[0].X <= cx || BoneSides.Named(chain.Name) is not { } name) continue;
            var other = fit.Extras.Find(c => c.Name == name);
            if (other == null || other.Points.Count > 0 && other.Points[0].X >= cx || other.Points.Count != chain.Points.Count) continue;
            for (var k = 0; k < chain.Points.Count; k++)
            {
                var l = (chain.Points[k] + Flip(other.Points[k])) * 0.5f;
                chain.Points[k] = l;
                other.Points[k] = Flip(l);
            }
        }
    }

    // Where the upper arm turns, from the shoulder's shape: in height between the armpit and the
    // shoulder's top over it, sideways the arm's own radius under the surface across the arm's
    // line (up and out), in depth the middle of the shoulder there. The two shares are what
    // hand-made A-posed rigs and the generated figure's own joints have (`rig shoulders` prints
    // them for any rig): 0.50..0.68 of the way up, 0.80..1.18 radii under the surface.
    public const float ShoulderRise = 0.58f, ShoulderUnder = 1f;

    public static Vector3? ShoulderJoint(BodyScan scan, ShoulderShape shape, float sign)
    {
        if (!shape.Found) return null;
        var mesh = scan.Mesh;
        var p = new Vector3(shape.Seed.X, shape.Pit.Y + ShoulderRise * (shape.Top - shape.Pit.Y), shape.Seed.Z);
        var over = new Vector3(sign, 1, 0);
        over -= shape.Down * Vector3.Dot(over, shape.Down);
        if (over.Length() < 0.2f) return null;
        over = Vector3.Normalize(over);
        var want = ShoulderUnder * shape.Radius;
        var step = 0.05f * shape.Radius;
        for (var pass = 0; pass < 3; pass++)
        {
            float front = ShoulderProbe.Exit(mesh, p, Vector3.UnitZ), back = ShoulderProbe.Exit(mesh, p, -Vector3.UnitZ);
            if (float.IsNaN(front) || float.IsNaN(back)) return null;
            p.Z += (front - back) * 0.5f;
            var outer = ShoulderProbe.Exit(mesh, p, Vector3.UnitX * sign);
            if (float.IsNaN(outer)) return null;
            // From the outside in: the first point that deep under the surface.
            var edge = p.X + sign * outer;
            var found = false;
            var last = 0f;
            for (var k = 1; k * step < outer + 3 * shape.Radius; k++)
            {
                var q = p with { X = edge - sign * k * step };
                if ((q.X - scan.Cx) * sign <= 0) break;
                var depth = ShoulderProbe.Exit(mesh, q, over);
                if (float.IsNaN(depth)) break;
                if (depth >= want)
                {
                    var share = depth > last ? (want - last) / (depth - last) : 1f;
                    p.X = edge - sign * (k - 1 + share) * step;
                    found = true;
                    break;
                }
                last = depth;
            }
            if (!found) return null;
        }
        return mesh.Inside(p) ? p : null;
    }

    // The upper arm's line on one side, from the arm's slices beside the torso (an A-pose): a
    // point on it and its direction toward the hand.
    public static (Vector3 Start, Vector3 Down)? ArmLine(List<(float Y, List<(Vector3 P, float W)> Points)> run)
    {
        if (run.Count < 12) return null;
        var a = Centroid(run[Math.Min(run.Count - 1, (int)(run.Count * 0.12f))].Points);
        var b = Centroid(run[Math.Min(run.Count - 1, (int)(run.Count * 0.38f))].Points);
        return ((a + b) * 0.5f, Vector3.Normalize(b - a));
    }

    public static Vector3 Centroid(IReadOnlyCollection<(Vector3 P, float W)> points)
    {
        var sum = Vector3.Zero;
        var weight = 0f;
        foreach (var (p, w) in points) { sum += p * w; weight += w; }
        return weight > 0 ? sum / weight : Vector3.Zero;
    }

    // The arm on one side: top-down, the slices with contours beside the torso (below the crotch:
    // beside the leg), the longest run of them. Each slice's points are its contours' segment
    // midpoints, weighted by length.
    public static List<(float Y, List<(Vector3 P, float W)> Points)> ArmRun(BodyScan scan, int side, float hipHeight)
    {
        var run = new List<(float, List<(Vector3, float)>)>();
        var best = run;
        var gap = 0;
        var sign = BodyScan.Sign(side);
        for (var i = BodyScan.Slices - 1; i >= 0; i--)
        {
            var y = scan.Ys[i];
            if (y < hipHeight - 0.35f * scan.H) break;
            var body = scan.Torso(i) ?? (scan.Legs[side].TryGetValue(i, out var leg) ? leg : null);
            if (body == null) continue;
            var edge = side == BodyScan.Left ? body.Max.X : body.Min.X;
            var points = new List<(Vector3, float)>();
            foreach (var c in scan.S[i])
            {
                if (c == body) continue;
                if (scan.Legs[0].TryGetValue(i, out var l0) && l0 == c) continue;
                if (scan.Legs[1].TryGetValue(i, out var l1) && l1 == c) continue;
                var outside = side == BodyScan.Left ? c.Min.X - edge : edge - c.Max.X;
                if (outside <= -0.005f * scan.H || (c.Centre.X - scan.Cx) * sign <= 0) continue;
                foreach (var (a, b) in c.Segments) points.Add(((a + b) * 0.5f, (b - a).Length()));
            }
            // An ear over the shoulder is not the arm's top: a jump sideways starts the run again.
            if (points.Count > 0 && run.Count > 0)
            {
                var jump = Centroid(points) - Centroid(run[^1].Item2);
                if (new Vector2(jump.X, jump.Z).Length() > 0.08f * scan.H)
                {
                    if (run.Count > best.Count) best = run;
                    run = [];
                }
            }
            if (points.Count > 0)
            {
                run.Add((y, points));
                gap = 0;
            }
            else if (run.Count > 0 && ++gap > 2)
            {
                if (run.Count > best.Count) best = run;
                run = [];
                gap = 0;
            }
        }
        return run.Count > best.Count ? run : best;
    }
}
