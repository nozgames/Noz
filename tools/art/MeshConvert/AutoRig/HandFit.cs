//
//  The fingers of a hand, read off the mesh: over the part of the surface beyond the wrist, the
//  distance over the surface from the wrist has one peak per digit. Each peak that stands out
//  (its height over the web where it joins its neighbour: persistence of the distance's maxima)
//  is a digit; the one that leaves the palm lowest and off the fingers' line is the thumb; the
//  others are ordered from the thumb's side. Each digit is followed from its web to its tip and
//  its joints set along that line at the template's shares.
//
//  A hand with four digits (thumb + three) names its fingers Index, Middle, Pinky; the Ring chain
//  is left out. A hand that does not read as a thumb and three or four fingers takes the
//  template's hand laid over the wrist and the fingertip.
//

using System.Numerics;

namespace MeshConvert.AutoRig;

public static class HandFit
{
    public sealed class Digit
    {
        public int Tip;
        public float Top, Level;                // the surface distance at the tip and at its web
        public List<Vector3> Line = [];         // web to tip
        public Vector3 TipPoint;
        public Vector3[] Joints = [];           // 01, 02, 03, leaf
    }

    public sealed class Hand
    {
        public Vector3 Wrist;
        public List<Digit> Fingers = [];        // index side first
        public Digit? Thumb;
    }

    public static Hand? Find(RigMesh mesh, Vector3 wrist, Vector3 tip, int digits, Action<string> log, string side)
    {
        var axis = tip - wrist;
        var length = axis.Length();
        if (length < 1e-5f) return null;
        axis /= length;
        bool Allowed(int v) => Vector3.Dot(mesh.P[v] - wrist, axis) > -0.05f * length && (mesh.P[v] - wrist).Length() < 1.4f * length;
        var seed = mesh.Nearest(tip);
        var reach = mesh.Geodesic([seed], Allowed);
        var hand = Enumerable.Range(0, mesh.P.Length).Where(v => !float.IsInfinity(reach[v])).ToList();
        if (hand.Count < 40) return null;
        var inHand = new bool[mesh.P.Length];
        foreach (var v in hand) inHand[v] = true;
        var ring = hand.Where(v => Vector3.Dot(mesh.P[v] - wrist, axis) < 0.1f * length).ToList();
        if (ring.Count == 0) return null;
        var g = mesh.Geodesic(ring, v => inHand[v]);
        var top = hand.Max(v => g[v]);
        var significant = 0.07f * top;

        // Peaks of g by persistence: vertices from the highest down, components joined as they meet.
        var order = hand.OrderByDescending(v => g[v]).ToList();
        var parent = new Dictionary<int, int>();
        var peak = new Dictionary<int, (int Tip, float Top, float FirstMerge)>();
        int Root(int v)
        {
            while (parent[v] != v) { parent[v] = parent[parent[v]]; v = parent[v]; }
            return v;
        }
        var found = new List<Digit>();
        foreach (var v in order)
        {
            parent[v] = v;
            peak[v] = (v, g[v], float.NaN);
            foreach (var u in mesh.Adj[v])
            {
                if (!parent.ContainsKey(u)) continue;
                int a = Root(u), b = Root(v);
                if (a == b) continue;
                var (elder, younger) = peak[a].Top >= peak[b].Top ? (a, b) : (b, a);
                var dying = peak[younger];
                if (dying.Top - g[v] >= significant)
                {
                    found.Add(new Digit { Tip = dying.Tip, Top = dying.Top, Level = float.IsNaN(dying.FirstMerge) ? g[v] : MathF.Max(dying.FirstMerge, g[v]) });
                    if (float.IsNaN(peak[elder].FirstMerge)) peak[elder] = peak[elder] with { FirstMerge = g[v] };
                }
                parent[younger] = elder;
            }
        }
        foreach (var root in parent.Keys.Where(v => parent[v] == v))
        {
            var p = peak[root];
            if (!float.IsNaN(p.FirstMerge)) found.Add(new Digit { Tip = p.Tip, Top = p.Top, Level = p.FirstMerge });
        }
        log($"hand {side}: {hand.Count} vertices, {found.Count} digits by surface distance ({string.Join(", ", found.OrderBy(d => d.Level).Select(d => $"{d.Level / top:0.00}..{d.Top / top:0.00}"))})");
        foreach (var d in found.OrderBy(d => d.Level))
            log($"hand {side}:   digit tip ({mesh.P[d.Tip].X:0.###} {mesh.P[d.Tip].Y:0.###} {mesh.P[d.Tip].Z:0.###}) at {d.Top * 100:0.#} cm over the surface from the wrist, free from {d.Level * 100:0.#} cm");
        if (digits > 0)
        {
            if (found.Count < digits) return null;
            found = found.OrderByDescending(d => d.Top - d.Level).Take(digits).ToList();
        }
        if (found.Count is < 4 or > 5) return null;

        foreach (var d in found) Follow(mesh, d, g, inHand);
        // The thumb: leaves the palm lowest, and clearly lower than the next digit or off the others' line.
        var byLevel = found.OrderBy(d => d.Level).ToList();
        var thumb = byLevel[0];
        var others = byLevel.Skip(1).ToList();
        var mean = Vector3.Normalize(others.Aggregate(Vector3.Zero, (sum, d) => sum + Direction(d)));
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(Direction(thumb), mean), -1, 1)) * 180 / MathF.PI;
        if (!(thumb.Level < 0.8f * others[0].Level || off > 30)) return null;
        // The fingers from the thumb's side.
        var across = thumb.Line[0] - wrist;
        across -= axis * Vector3.Dot(across, axis);
        if (across.Length() < 1e-5f) across = Vector3.UnitZ;
        across = Vector3.Normalize(across);
        var result = new Hand { Wrist = wrist, Thumb = thumb, Fingers = others.OrderByDescending(d => Vector3.Dot(d.Line[0] - wrist, across)).ToList() };
        log($"hand {side}: thumb + {result.Fingers.Count} fingers (thumb leaves the palm at {thumb.Level / top:0.00}, {off:0} deg off the fingers)");
        return result;
    }

    private static Vector3 Direction(Digit d) => Vector3.Normalize(d.TipPoint - d.Line[0]);

    // The digit's own surface (above its web, from its tip) as a line of centres, web to tip.
    private static void Follow(RigMesh mesh, Digit d, float[] g, bool[] inHand)
    {
        var region = mesh.Geodesic([d.Tip], v => inHand[v] && g[v] > d.Level);
        var members = Enumerable.Range(0, mesh.P.Length).Where(v => !float.IsInfinity(region[v])).ToList();
        const int bins = 8;
        var span = MathF.Max(1e-6f, d.Top - d.Level);
        for (var k = 0; k < bins; k++)
        {
            var sum = Vector3.Zero;
            var weight = 0f;
            foreach (var v in members)
            {
                var at = (g[v] - d.Level) / span * bins;
                if (at < k || at >= k + 1) continue;
                sum += mesh.P[v] * mesh.Area[v];
                weight += mesh.Area[v];
            }
            if (weight > 0) d.Line.Add(sum / weight);
        }
        d.TipPoint = mesh.P[d.Tip];
        if (d.Line.Count == 0) d.Line.Add(d.TipPoint);
        // The last centre sits just under the tip: the line ends at the tip itself, a little inside.
        d.Line.Add(Vector3.Lerp(d.Line[^1], d.TipPoint, 0.9f));
    }

    private static Vector3 Along(List<Vector3> line, float at)
    {
        for (var k = 0; k + 1 < line.Count; k++)
        {
            var step = (line[k + 1] - line[k]).Length();
            if (at <= step || k + 2 == line.Count) return line[k] + (line[k + 1] - line[k]) * (step > 1e-9f ? at / step : 0);
            at -= step;
        }
        return line[^1];
    }

    private static float Length(List<Vector3> line)
    {
        var total = 0f;
        for (var k = 0; k + 1 < line.Count; k++) total += (line[k + 1] - line[k]).Length();
        return total;
    }

    // The joints of each digit along its line, at the template's shares.
    public static void Place(RigMesh mesh, Hand hand, RigTemplate t, Dictionary<string, Vector3> joints, string side)
    {
        var placed = new List<string[]>();
        var names = hand.Fingers.Count == 4 ? new[] { "index", "middle", "ring", "pinky" } : new[] { "index", "middle", "pinky" };
        for (var f = 0; f < hand.Fingers.Count; f++)
        {
            var d = hand.Fingers[f];
            var name = names[f];
            // The knuckle lies in the palm, below the web: the line carried back by a quarter of
            // the finger's visible length.
            var visible = Length(d.Line);
            var back = d.Line.Count > 2 ? Vector3.Normalize(d.Line[0] - d.Line[Math.Min(3, d.Line.Count - 1)]) : Vector3.Normalize(hand.Wrist - d.Line[0]);
            var line = new List<Vector3> { d.Line[0] + back * 0.25f * visible };
            line.AddRange(d.Line);
            var total = Length(line);
            var t1 = t.Head($"{name}_01_l");
            var t2 = t.Head($"{name}_02_l");
            var t3 = t.Head($"{name}_03_l");
            var t4 = t.Head($"{name}_04_leaf_l");
            float a = (t2 - t1).Length(), b = (t3 - t2).Length(), c = (t4 - t3).Length();
            joints[$"{name}_01_{side}"] = line[0];
            joints[$"{name}_02_{side}"] = Along(line, total * a / (a + b + c));
            joints[$"{name}_03_{side}"] = Along(line, total * (a + b) / (a + b + c));
            joints[$"{name}_04_leaf_{side}"] = line[^1];
            placed.Add([$"{name}_01_{side}", $"{name}_02_{side}", $"{name}_03_{side}", $"{name}_04_leaf_{side}"]);
        }
        if (hand.Thumb is { } thumb)
        {
            var visible = Length(thumb.Line);
            var back = thumb.Line.Count > 2 ? Vector3.Normalize(thumb.Line[0] - thumb.Line[Math.Min(3, thumb.Line.Count - 1)]) : Vector3.Normalize(hand.Wrist - thumb.Line[0]);
            var line = new List<Vector3> { thumb.Line[0] + back * 0.1f * visible };
            line.AddRange(thumb.Line);
            var total = Length(line);
            var th = t.Head("hand_l");
            var t1 = t.Head("thumb_01_l");
            var t2 = t.Head("thumb_02_l");
            var t3 = t.Head("thumb_03_l");
            var t4 = t.Head("thumb_04_leaf_l");
            float b = (t3 - t2).Length(), c = (t4 - t3).Length();
            joints[$"thumb_01_{side}"] = hand.Wrist + (line[0] - hand.Wrist) * ((t1 - th).Length() / (t2 - th).Length());
            joints[$"thumb_02_{side}"] = line[0];
            joints[$"thumb_03_{side}"] = Along(line, total * b / (b + c));
            joints[$"thumb_04_leaf_{side}"] = line[^1];
            placed.Add([$"thumb_02_{side}", $"thumb_03_{side}", $"thumb_04_leaf_{side}"]);
            joints[$"thumb_01_{side}"] = mesh.Inward(joints[$"thumb_01_{side}"]);
        }
        // Each joint onto the centre of its finger's own section there, and inside the mesh.
        foreach (var chain in placed)
            for (var k = 0; k + 1 < chain.Length; k++)
            {
                var p = joints[chain[k]];
                if (k > 0)
                {
                    var across = Vector3.Normalize(joints[chain[k + 1]] - joints[chain[k - 1]]);
                    var section = RigProbe.Section(mesh, p, across);
                    if (section.Contour != null && section.Radius < 0.03f * mesh.H && section.Off < 2 * section.Radius) p = section.Centre;
                }
                joints[chain[k]] = mesh.Inward(p);
            }
    }

    // The template's hand laid over the wrist and the fingertip: turned by the smallest rotation
    // that takes its wrist -> fingertip line onto the character's, scaled by their lengths.
    public static void PlaceTemplate(RigMesh mesh, RigTemplate t, Dictionary<string, Vector3> joints, string side, Vector3 tip, float cx)
    {
        var mirror = side == "r";
        Vector3 Side(Vector3 p) => mirror ? p with { X = -p.X } : p;
        var wrist = joints["hand_" + side];
        var tWrist = Side(t.Head("hand_l"));
        var tTip = Side(t.Point("fingertip"));
        var from = tTip - tWrist;
        var to = tip - wrist;
        var scale = to.Length() / from.Length();
        var swing = RigSkeleton.Swing(Vector3.Normalize(from), Vector3.Normalize(to));
        foreach (var joint in t.Joints)
        {
            if (!joint.Name.EndsWith("_l", StringComparison.Ordinal)) continue;
            var stem = joint.Name[..^2];
            if (!RigFit.FingerNames.Any(f => stem.StartsWith(f + "_", StringComparison.Ordinal))) continue;
            joints[$"{stem}_{side}"] = wrist + Vector3.Transform(Side(joint.Head) - tWrist, swing) * scale;
        }
    }
}

// Finders of parts no standard skeleton has, each giving chains of extra bones.
public static class ExtraFinders
{
    // Ears: on each side of the head, the part that stands out sideways. From the head's outermost
    // point inward, the head's sagittal section stays small while it cuts only the ear; the ear's
    // base is where the section first holds a real share of the head's middle section. Two bones,
    // base -> middle -> tip, along the ear's own centres.
    public static List<ExtraChain> Ears(RigMesh mesh, BodyScan scan, float neckY, float narrowY, Action<string> log)
    {
        var chains = new List<ExtraChain>();
        var above = new bool[mesh.P.Length];
        for (var v = 0; v < mesh.P.Length; v++) above[v] = mesh.P[v].Y > narrowY;
        bool HeadFace(int f) => mesh.Faces[f].All(v => above[v]);
        float Section(float x) => mesh.Slice(Vector3.UnitX, x, HeadFace).Sum(c => MathF.Abs(c.Area));
        var middle = Section(scan.Cx);
        if (middle <= 0) return chains;
        foreach (var side in new[] { BodyScan.Left, BodyScan.Right })
        {
            var sign = BodyScan.Sign(side);
            var tip = -1;
            for (var v = 0; v < mesh.P.Length; v++)
                if (above[v] && (tip < 0 || (mesh.P[v].X - mesh.P[tip].X) * sign > 0)) tip = v;
            if (tip < 0) continue;
            var reach = (mesh.P[tip].X - scan.Cx) * sign;
            var baseAt = 0f;
            const int steps = 80;
            for (var k = 1; k < steps; k++)
            {
                var at = reach * (1 - k / (float)steps);
                if (Section(scan.Cx + sign * at) < 0.12f * middle) continue;
                baseAt = at;
                break;
            }
            var name = side == BodyScan.Left ? "LeftEar" : "RightEar";
            if (baseAt <= 0 || reach - baseAt < 0.06f * scan.H)
            {
                log($"ears: nothing stands out on the {(side == BodyScan.Left ? "left" : "right")} of the head (reach {reach * 100:0.#} cm, base {baseAt * 100:0.#} cm)");
                continue;
            }
            var baseX = scan.Cx + sign * baseAt;
            var region = mesh.Geodesic([tip], v => above[v] && (mesh.P[v].X - baseX) * sign > 0);
            var ear = Enumerable.Range(0, mesh.P.Length).Where(v => !float.IsInfinity(region[v])).ToList();
            var baseContours = mesh.Slice(Vector3.UnitX, baseX + sign * 0.002f * scan.H, f => HeadFace(f) && mesh.Faces[f].Any(v => !float.IsInfinity(region[v])));
            if (ear.Count < 12 || baseContours.Count == 0) continue;
            var root = baseContours.MaxBy(c => c.Perimeter)!.Centroid;
            var tipPoint = mesh.P[tip];
            var axis = Vector3.Normalize(tipPoint - root);
            var length = Vector3.Dot(tipPoint - root, axis);
            Vector3 Centre(float from, float to)
            {
                var sum = Vector3.Zero;
                var weight = 0f;
                foreach (var v in ear)
                {
                    var at = Vector3.Dot(mesh.P[v] - root, axis) / length;
                    if (at < from || at >= to) continue;
                    sum += mesh.P[v] * mesh.Area[v];
                    weight += mesh.Area[v];
                }
                return weight > 0 ? sum / weight : root + axis * length * (from + to) * 0.5f;
            }
            var chain = new ExtraChain { Name = name, Parent = "head", Finder = "ears" };
            chain.Points.Add(root);
            chain.Points.Add(mesh.Inward(Centre(0.42f, 0.58f)));
            chain.Points.Add(mesh.Inward(Vector3.Lerp(Centre(0.85f, 1.01f), tipPoint, 0.7f)));
            chains.Add(chain);
            log($"ears: {name} {ear.Count} vertices, base at {baseAt * 100:0.#} cm from the middle, {length * 100:0.#} cm long");
        }
        return chains;
    }
}
