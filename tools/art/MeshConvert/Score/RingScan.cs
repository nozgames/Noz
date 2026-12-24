using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

// rig rings: the shape along a limb at rest (README "Shape along a limb"). Each limb (upper arm,
// forearm, thigh, shin, each side) is cut across its bone line at Sections places; in each cut,
// the surface's distance from the line in Sectors directions round it. Read down the limb, each
// direction is a profile (the limb's outline seen from that side):
//   - a ring is a place where the outline bends sharply (a crease or a step) in most directions
//     at once: a band round the limb. Two or more on one limb is a stack of rings.
//   - a belly is how far a profile swells past the straight line between its ends: the most of
//     any side is the limb's muscle. Under Flat of the limb's radius on every side is a tube.
// The ends of the bone (where the cut meets the torso, the hand or the foot, and the joints' own
// bulge) are left out.
public sealed class RingLimb
{
    public string Limb = "", From = "", To = "";
    public float Length, Radius;                // metres: the bone's, the limb's mean radius
    public float From01, To01;                  // the part of the bone judged
    public string Kind = "";                    // tube | rings | muscle | none
    public string Level = "pass";
    public List<(float T, float Share, float Bend)> Rings = [];     // where (of the bone), the share of the sides that bend there, the mean bend (degrees)
    public float Belly;                         // the most any side swells past its ends' line, of the radius
    public float BellyT;
    public string BellySide = "";
    public float Range;                         // the most a pair of sides' thickness changes along it (max - min), of the diameter
    public float Taper;                         // the radius at the judged part's start over its end
    public float[] T = [];
    public float[][] Profile = [];              // [section][sector]: metres from the line (NaN: no surface)
    public string Text = "";
}

public sealed class RingReport
{
    public List<RingLimb> Limbs = [];
    public int Fails => Limbs.Count(l => l.Level == "fail");
    public int Warns => Limbs.Count(l => l.Level == "warn");
}

public static class RingLimits
{
    public const int Sections = 64, Sectors = 16;
    // The ends: a cut whose section is over Merged times the limb's middle radius belongs to the
    // torso, a hand or a foot; past that, Trim of the bone at each end is the joint's own bulge.
    public const float Merged = 1.35f, Trim = 0.08f;
    // A ring: the outline creases (turns by Bend degrees or more between two cuts) the same way on
    // Share of the sides or more within Band of the bone of each other (a band round the limb may
    // run slanted across it), by Ring degrees on average; Two rings or more on a limb is a stack
    // (fail), one warns. An arm refused for its rings: 33 and 34 degrees
    // on the upper arm, 40 on the forearm; the creases of good ones 15 to 22.
    public const float Bend = 12f, Share = 0.6f, Band = 0.06f, Ring = 25f;
    public const int Two = 2;
    // A tube: its thickness across any pair of sides changes along it by under Tube of its diameter
    // (fail on an arm, warn on a leg). An upper arm that read as a hose: 23%; good
    // upper arms 37 to 47%, every forearm, thigh and shin 28% or more.
    public const float Tube = 0.3f;
}

public static class RingScan
{
    private static readonly (string Limb, string From, string To, bool Arm)[] Limbs =
    [
        ("left upper arm", "leftarm", "leftforearm", true), ("left forearm", "leftforearm", "lefthand", true),
        ("right upper arm", "rightarm", "rightforearm", true), ("right forearm", "rightforearm", "righthand", true),
        ("left thigh", "leftupleg", "leftleg", false), ("left shin", "leftleg", "leftfoot", false),
        ("right thigh", "rightupleg", "rightleg", false), ("right shin", "rightleg", "rightfoot", false),
    ];

    public static RingReport Run(Rigged rig, string? only = null)
    {
        var report = new RingReport();
        var canonical = rig.Bones.Select(b => ClipNames.Canonical(b.Name)).ToArray();
        int Bone(string name) => Array.IndexOf(canonical, name);
        var picked = only?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var (limb, from, to, arm) in Limbs)
        {
            if (picked != null && !picked.Any(p => limb.Contains(p, StringComparison.OrdinalIgnoreCase))) continue;
            int a = Bone(from), b = Bone(to);
            if (a < 0 || b < 0) continue;
            report.Limbs.Add(Scan(rig.Mesh, limb, rig.Bones[a].Name, rig.Bones[b].Name, rig.Head[a], rig.Head[b], arm));
        }
        return report;
    }

    public static RingLimb Scan(RigMesh mesh, string limb, string fromName, string toName, Vector3 a, Vector3 b, bool arm)
    {
        var axis = Vector3.Normalize(b - a);
        var length = (b - a).Length();
        // The sides: fixed directions across the line, the first toward the world's up (or its
        // front when the limb is upright).
        var refDir = MathF.Abs(Vector3.Dot(axis, Vector3.UnitY)) < 0.8f ? Vector3.UnitY : Vector3.UnitZ;
        var u = Vector3.Normalize(refDir - axis * Vector3.Dot(refDir, axis));
        var w = Vector3.Cross(axis, u);
        var n = RingLimits.Sections;
        var s = RingLimits.Sectors;
        var row = new RingLimb { Limb = limb, From = fromName, To = toName, Length = length, T = new float[n + 1], Profile = new float[n + 1][] };
        var radius = new float[n + 1];
        for (var k = 0; k <= n; k++)
        {
            var t = k / (float)n;
            var p = Vector3.Lerp(a, b, t);
            row.T[k] = t;
            row.Profile[k] = new float[s];
            var section = RigProbe.Section(mesh, p, axis);
            radius[k] = section.Contour != null && section.Contains ? section.Radius : float.NaN;
            for (var j = 0; j < s; j++)
            {
                var angle = MathF.Tau * j / s;
                var dir = u * MathF.Cos(angle) + w * MathF.Sin(angle);
                row.Profile[k][j] = section.Contour != null && section.Contains ? Ray(section.Contour, p, dir) : float.NaN;
            }
        }

        // The part judged: the middle's radius, the cuts that hold no more than Merged of it, the
        // joints' bulge trimmed off.
        var middle = Enumerable.Range((int)(0.35f * n), (int)(0.3f * n) + 1).Select(k => radius[k]).Where(r => !float.IsNaN(r)).DefaultIfEmpty(float.NaN).Average();
        if (float.IsNaN(middle)) { row.Kind = "none"; row.Text = "no section of the limb along its bone"; return row; }
        int first = n / 2, last = n / 2;
        while (first > 0 && Ok(first - 1)) first--;
        while (last < n && Ok(last + 1)) last++;
        bool Ok(int k) => !float.IsNaN(radius[k]) && radius[k] <= RingLimits.Merged * middle && row.Profile[k].All(d => !float.IsNaN(d));
        var trim = (int)Math.Ceiling(RingLimits.Trim * n);
        first = Math.Min(first + trim, n / 2);
        last = Math.Max(last - trim, n / 2);
        row.From01 = first / (float)n;
        row.To01 = last / (float)n;
        var judged = Enumerable.Range(first, last - first + 1).ToList();
        row.Radius = judged.Average(k => radius[k]);
        row.Taper = radius[first] / MathF.Max(radius[last], 1e-6f);
        var h = length / n;

        // Rings: where most sides crease the same way within a band of each other.
        var turns = new float[n + 1][];
        for (var k = first + 1; k < last; k++)
        {
            turns[k] = new float[s];
            for (var j = 0; j < s; j++) turns[k][j] = Turn(row.Profile, k, j, h);
        }
        var band = Math.Max(1, (int)Math.Round(RingLimits.Band * n));
        var bendAt = new float[n + 1];
        var share = new float[n + 1];
        for (var k = first + 1; k < last; k++)
        {
            int bendsOut = 0, bendsIn = 0;
            float sumOut = 0, sumIn = 0;
            for (var j = 0; j < s; j++)
            {
                // This side's sharpest turn each way within the band round this cut.
                float most = 0, least = 0;
                for (var q = Math.Max(first + 1, k - band); q <= Math.Min(last - 1, k + band); q++)
                {
                    most = MathF.Max(most, turns[q][j]);
                    least = MathF.Min(least, turns[q][j]);
                }
                if (most >= RingLimits.Bend) { bendsOut++; sumOut += most; }
                if (least <= -RingLimits.Bend) { bendsIn++; sumIn -= least; }
            }
            var top = Math.Max(bendsOut, bendsIn);
            share[k] = top / (float)s;
            bendAt[k] = top > 0 ? (bendsOut >= bendsIn ? sumOut / bendsOut : -sumIn / bendsIn) : 0;
        }
        for (var k = first + 1; k < last; k++)
        {
            if (share[k] < RingLimits.Share || MathF.Abs(bendAt[k]) < RingLimits.Ring) continue;
            if (share[k] < share[k - 1] || share[k] < share[k + 1]) continue;
            if (row.Rings.Count > 0 && (row.T[k] - row.Rings[^1].T) * n <= 2 * band) continue;
            row.Rings.Add((row.T[k], share[k], bendAt[k]));
        }

        // The belly: the limb's thickness across each pair of opposite sides, swelling past the line
        // between its ends (a limb that only curves moves one side out and the other in: no belly).
        for (var j = 0; j < s; j++)
        {
            var o = (j + s / 2) % s;
            float d0 = row.Profile[first][j] + row.Profile[first][o], d1 = row.Profile[last][j] + row.Profile[last][o];
            for (var k = first; k <= last; k++)
            {
                var along = (k - first) / (float)Math.Max(1, last - first);
                var swell = (row.Profile[k][j] + row.Profile[k][o] - (d0 + (d1 - d0) * along)) / MathF.Max(2 * row.Radius, 1e-6f);
                if (j < s / 2)
                {
                    var thick = judged.Select(q => row.Profile[q][j] + row.Profile[q][o]).ToList();
                    row.Range = MathF.Max(row.Range, (thick.Max() - thick.Min()) / MathF.Max(2 * row.Radius, 1e-6f));
                }
                if (swell > row.Belly) { row.Belly = swell; row.BellyT = row.T[k]; row.BellySide = Side(u * MathF.Cos(MathF.Tau * j / s) + w * MathF.Sin(MathF.Tau * j / s), axis); }
            }
        }

        var where = $"{row.From01:0.00}-{row.To01:0.00} of {fromName} -> {toName}";
        if (row.Rings.Count >= RingLimits.Two)
        {
            row.Kind = "rings";
            row.Level = "fail";
            row.Text = $"a stack of {row.Rings.Count} rings ({string.Join(", ", row.Rings.Select(r => $"{r.T * length * 100:0} cm {(r.Bend > 0 ? "out" : "in")} {MathF.Abs(r.Bend):0} deg on {r.Share * 100:0}% of the sides"))}): bands round the limb; let the outline run on past them, and put the swell on one side as a muscle does";
        }
        else if (row.Range < RingLimits.Tube)
        {
            row.Kind = "tube";
            row.Level = arm ? "fail" : "warn";
            row.Text = $"a tube: its thickness changes by {row.Range * 100:0}% of it along {where} (a limb with muscle: {RingLimits.Tube * 100:0}% or more); swell it where the muscle sits ({row.BellySide} at most {row.Belly * 100:0}% now) and narrow it toward the joint";
        }
        else
        {
            row.Kind = "muscle";
            row.Level = row.Rings.Count == 1 ? "warn" : "pass";
            row.Text = $"muscle: its thickness changes by {row.Range * 100:0}%, swelling {row.Belly * 100:0}% past its ends' line at {row.BellyT * length * 100:0} cm ({row.BellySide})"
                + (row.Rings.Count == 1 ? $"; a ring at {row.Rings[0].T * length * 100:0} cm ({MathF.Abs(row.Rings[0].Bend):0} deg {(row.Rings[0].Bend > 0 ? "out" : "in")} on {row.Rings[0].Share * 100:0}% of the sides): soften that crease" : "");
        }
        return row;
    }

    // The outline's turn (degrees, + outward) at cut k on side j: the change of its slope.
    private static float Turn(float[][] profile, int k, int j, float h)
    {
        var before = MathF.Atan2(profile[k][j] - profile[k - 1][j], h);
        var after = MathF.Atan2(profile[k + 1][j] - profile[k][j], h);
        return (before - after) * 180 / MathF.PI;
    }

    // The farthest crossing of the contour by a ray from p along dir (NaN: none).
    private static float Ray(Contour contour, Vector3 p, Vector3 dir)
    {
        var best = float.NaN;
        foreach (var (sa, sb) in contour.Segments)
        {
            var e = sb - sa;
            // Solve p + dir * r = sa + e * q in the plane (least squares through the cross products).
            var n = Vector3.Cross(dir, e);
            var nn = n.LengthSquared();
            if (nn < 1e-12f) continue;
            var d = sa - p;
            var r = Vector3.Dot(Vector3.Cross(d, e), n) / nn;
            var q = Vector3.Dot(Vector3.Cross(d, dir), n) / nn;
            if (q < -1e-4f || q > 1 + 1e-4f || r <= 0) continue;
            if (float.IsNaN(best) || r > best) best = r;
        }
        return best;
    }

    private static string Side(Vector3 dir, Vector3 axis)
    {
        var words = new (Vector3 D, string W)[] { (Vector3.UnitY, "up"), (-Vector3.UnitY, "down"), (Vector3.UnitZ, "front"), (-Vector3.UnitZ, "back"), (Vector3.UnitX, "toward +x"), (-Vector3.UnitX, "toward -x") };
        return words.Where(x => MathF.Abs(Vector3.Dot(x.D, axis)) < 0.8f).MaxBy(x => Vector3.Dot(x.D, dir)).W;
    }

    public static string Table(RingReport report)
    {
        var sb = new StringBuilder($"rings: {report.Fails} fail, {report.Warns} warn\n");
        foreach (var l in report.Limbs.OrderByDescending(l => l.Level == "fail" ? 2 : l.Level == "warn" ? 1 : 0).ThenByDescending(l => l.Rings.Count))
            sb.AppendLine($"  {l.Level.ToUpperInvariant(),-4} {l.Limb,-16} {l.Kind,-6} belly {l.Belly * 100,3:0}%  range {l.Range * 100,3:0}%  rings {l.Rings.Count}  radius {l.Radius * 100:0.0} cm  {l.Text}");
        return sb.ToString();
    }

    public static string Trace(RingLimb l)
    {
        var sb = new StringBuilder($"{l.Limb}: cm along the bone, the distance to the surface on each side (cm), judged {l.From01:0.00}-{l.To01:0.00}\n");
        for (var k = 0; k < l.T.Length; k++)
            sb.AppendLine($"  {l.T[k] * l.Length * 100,6:0.0} {string.Join(" ", l.Profile[k].Select(d => float.IsNaN(d) ? "   -" : $"{d * 100,4:0.0}"))}");
        return sb.ToString();
    }

    public static JsonObject Json(RingReport report) => new()
    {
        ["fails"] = report.Fails, ["warns"] = report.Warns,
        ["limbs"] = new JsonArray(report.Limbs.Select(l => (JsonNode)new JsonObject
        {
            ["limb"] = l.Limb, ["from"] = l.From, ["to"] = l.To, ["level"] = l.Level, ["kind"] = l.Kind, ["length"] = Math.Round(l.Length, 3), ["radius"] = Math.Round(l.Radius, 4),
            ["judged"] = new JsonArray((JsonNode)Math.Round(l.From01, 3), (JsonNode)Math.Round(l.To01, 3)),
            ["belly"] = Math.Round(l.Belly, 3), ["bellyAt"] = Math.Round(l.BellyT, 3), ["bellySide"] = l.BellySide, ["taper"] = Math.Round(l.Taper, 3),
            ["rings"] = new JsonArray(l.Rings.Select(r => (JsonNode)new JsonObject { ["t"] = Math.Round(r.T, 3), ["share"] = Math.Round(r.Share, 2), ["bend"] = Math.Round(r.Bend, 1) }).ToArray()),
            ["text"] = l.Text,
        }).ToArray()),
    };
}
