//
//  A wholly rigid item held by one bone (the recipe's `hold`: a helmet on the head). With
//  `fit`, the item as placed is scaled about its origin and moved so it sits on the skin:
//
//    sit      from above, lowered until its nearest vertex is `gap` off the skin (the skin of
//             bones the recipe names in `touch` is left out: an ear under a flap passes by
//             design);
//    settle   moved across (x, z) to where it sits lowest, as a cap settles on a head;
//    rim      scaled so that, sat and settled, its lowest point is at `rim` (the picture's:
//             `garment place <item> box`), a larger cap sitting lower.
//
//  Nothing of the item bends: every vertex keeps its place in the item, scaled as one.
//

using System.Numerics;
using MeshConvert.AutoRig;

namespace MeshConvert.Garment;

public sealed class HoldResult
{
    public float Scale;
    public Vector3 Offset;
    public float Rim, Clearance;            // the lowest point's height, the nearest vertex's distance off the skin
    public GarmentRing.Seat? Ring;           // seated as a ring (null: as a cap, or as placed)
    public GarmentFace.Seat? Face;           // seated as a face plate
    public string Seat = "cap";
    public List<string> Notes = [];
}

public static class GarmentHold
{
    // `unit`: the item turned (and reshaped) about its origin, not scaled or moved.
    public static HoldResult Solve(Vector3[] unit, TriSurface skin, bool[]? pass, float gap, float scale, Vector3 offset, float? rim, float height)
    {
        var result = new HoldResult { Scale = scale, Offset = offset };
        var lowest = unit.Min(u => u.Y);
        var reach = 0.15f * height;
        float Clear(float s, Vector3 o)
        {
            var worst = float.MaxValue;
            var gate = new object();
            Parallel.For(0, unit.Length, () => float.MaxValue, (v, state, local) =>
            {
                var d = skin.Signed(unit[v] * s + o, out var hit, reach);
                return pass != null && hit.Found && pass[hit.Tri] ? local : MathF.Min(local, d);
            }, local => { lock (gate) worst = MathF.Min(worst, local); });
            return worst - gap;
        }
        // The height the item's origin sits at, lowered from where it is.
        float Sit(float s, float x, float z, float guess)
        {
            var step = 0.002f * height;
            var y = guess;
            var at = Clear(s, new Vector3(x, y, z));
            float above, below;
            if (at >= 0)
            {
                above = y;
                var k = 0;
                while (at >= 0 && k++ < 400) { above = y; y -= step; at = Clear(s, new Vector3(x, y, z)); }
                below = y;
                if (at >= 0) return y;
            }
            else
            {
                below = y;
                var k = 0;
                while (at < 0 && k++ < 400) { below = y; y += step; at = Clear(s, new Vector3(x, y, z)); }
                above = y;
            }
            for (var i = 0; i < 14; i++)
            {
                var mid = 0.5f * (above + below);
                if (Clear(s, new Vector3(x, mid, z)) >= 0) above = mid;
                else below = mid;
            }
            return above;
        }
        (float X, float Y, float Z) Settle(float s, float x, float z, float y)
        {
            y = Sit(s, x, z, y);
            for (var step = 0.006f * height; step > 0.0003f * height; step *= 0.5f)
                for (var round = 0; round < 6; round++)
                {
                    var moved = false;
                    foreach (var (dx, dz) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
                    {
                        var y2 = Sit(s, x + dx * step, z + dz * step, y);
                        if (y2 < y - 1e-6f) { (x, z, y) = (x + dx * step, z + dz * step, y2); moved = true; break; }
                    }
                    if (!moved) break;
                }
            return (x, y, z);
        }
        float RimAt(float s, ref float x, ref float y, ref float z)
        {
            (x, y, z) = Settle(s, x, z, y);
            return s * lowest + y;
        }

        float px = offset.X, pz = offset.Z, py = offset.Y + 0.05f * height;
        var sNow = scale;
        RimAt(sNow, ref px, ref py, ref pz);
        if (rim is { } target)
        {
            float lo = 0.6f * scale, hi = 1.6f * scale;
            float lx = px, ly = py, lz = pz, hx = px, hy = py, hz = pz;
            var rimLo = RimAt(lo, ref lx, ref ly, ref lz);
            var rimHi = RimAt(hi, ref hx, ref hy, ref hz);
            if (rimLo <= target) { sNow = lo; (px, py, pz) = (lx, ly, lz); result.Notes.Add($"hold: even at {lo / scale:0.00} of its size the rim sits at {rimLo:0.###} m, below the {target:0.###} m asked: kept that size"); }
            else if (rimHi >= target) { sNow = hi; (px, py, pz) = (hx, hy, hz); result.Notes.Add($"hold: even at {hi / scale:0.00} of its size the rim sits at {rimHi:0.###} m, above the {target:0.###} m asked: kept that size"); }
            else
            {
                for (var i = 0; i < 18; i++)
                {
                    var mid = 0.5f * (lo + hi);
                    float mx = px, my = py, mz = pz;
                    var r = RimAt(mid, ref mx, ref my, ref mz);
                    if (r > target) lo = mid;
                    else hi = mid;
                    (px, py, pz) = (mx, my, mz);
                }
                sNow = 0.5f * (lo + hi);
                RimAt(sNow, ref px, ref py, ref pz);
            }
        }
        result.Scale = sNow;
        result.Offset = new Vector3(px, py, pz);
        result.Rim = sNow * lowest + py;
        result.Clearance = Clear(sNow, result.Offset) + gap;
        return result;
    }
}

// A held item that is a ring round its bone's part with the part through it (goggles' strap round a
// head, a band round an arm): seated round the part at the height it is placed, sized so it clears
// the skin by the gap all round. A cap is lowered from above (GarmentHold.Solve); a ring cannot be.
//
//   ring     the item goes all the way round the bone's skin (every 10 degrees of the plan about the
//            skin's middle at its height) and the skin reaches past it above and below;
//   parts    the parts that go half way round or more are the ring and are sized in plan (across,
//            front to back) about their middle; the others (a front piece, keepers) are carried by
//            the ring vertex nearest them, unchanged;
//   seat     per side (left, right, front, back: the quarters of the plan) the nearest point is
//            brought to the gap: the ring's width and depth and its middle solved together; one
//            size for both when the item's plan and the part's agree within 3%;
//   front    the item's nearest distance off the skin per 5 degrees across its front quarter: a
//            front made for a flatter surface than it sits on stands off there (said, not cured).
public static class GarmentRing
{
    public sealed class Seat
    {
        public bool IsRing;
        public string Why = "";
        public Vector3[] P = [];
        public float ScaleAcross = 1, ScaleDepth = 1;
        public Vector3 Shift;
        public List<int> RingParts = [];
        public float[] Sides = new float[4];       // clearance left (+x), right, front (+z), back, metres off the skin
        public (float Across, float Depth) ItemPlan, PartPlan;
        public bool PerAxis;
        public (float Least, float Median, float Most)? Front;
        public List<string> Notes = [];
    }

    public const int RingShare = 30;        // of the 36 tens of degrees: a part that goes this far round is the ring (sized); the others ride it (none: the one that goes farthest)
    private static readonly string[] SideNames = ["left", "right", "front", "back"];

    public static Seat Detect(Vector3[] placed, GarmentMesh g, Rigged body, int bone)
    {
        var seat = new Seat();
        var axis = Axis(body, bone);
        var (u, w) = Plan(axis);
        float S(Vector3 q) => Vector3.Dot(q, axis);
        var skin = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == bone).Select(v => body.Mesh.P[v]).ToList();
        if (skin.Count < 8) { seat.Why = $"{body.Short[bone]} has too little skin to go round"; return seat; }
        float s0 = placed.Min(S), s1 = placed.Max(S), k0 = skin.Min(S), k1 = skin.Max(S);
        var margin = 0.1f * (s1 - s0);
        if (!(k0 < s0 - margin && k1 > s1 + margin))
        {
            seat.Why = $"the {body.Short[bone]}'s skin does not reach past the item above and below (item {s0:0.###}..{s1:0.###}, skin {k0:0.###}..{k1:0.###} along the bone): a cap";
            return seat;
        }
        var band = skin.Where(q => S(q) >= s0 && S(q) <= s1).ToList();
        if (band.Count < 4) band = skin;
        var centre = Vector2.Zero;
        foreach (var q in band) centre += new Vector2(Vector3.Dot(q, u), Vector3.Dot(q, w)) / band.Count;
        // Along the item's edges, not its corners alone (a coarse ring has corners more than 10 degrees apart).
        var samples = new List<(Vector3 At, int Part)>();
        foreach (var (a, b, c) in g.Mesh.Tris)
            foreach (var (x, y) in new[] { (a, b), (b, c), (c, a) })
                for (var k = 0; k < 4; k++) samples.Add((Vector3.Lerp(placed[x], placed[y], k / 4f), g.Part[x]));
        if (samples.Count == 0) samples.AddRange(placed.Select((q, v) => (q, g.Part[v])));
        var bins = new bool[36];
        foreach (var (q, _) in samples) bins[Bin(q, u, w, centre, 36)] = true;
        var covered = bins.Count(b => b);
        if (covered < 36) { seat.Why = $"the item covers {covered * 10} of the 360 degrees round the {body.Short[bone]}: not a ring"; return seat; }
        seat.IsRing = true;
        var reach = new int[g.PartCount];
        for (var part = 0; part < g.PartCount; part++)
        {
            var mine = new bool[36];
            foreach (var (q, p) in samples)
                if (p == part) mine[Bin(q, u, w, centre, 36)] = true;
            reach[part] = mine.Count(b => b);
            if (reach[part] >= RingShare) seat.RingParts.Add(part);
        }
        if (seat.RingParts.Count == 0) seat.RingParts.Add(Array.IndexOf(reach, reach.Max()));
        seat.Why = $"a ring round {body.Short[bone]}: it covers every 10 degrees round the skin and the skin reaches past it above and below; ring part(s) {string.Join(", ", seat.RingParts)}";
        return seat;
    }

    public static Seat Solve(Vector3[] placed, GarmentMesh g, Rigged body, int bone, TriSurface skinSurface, bool[]? pass, float gap)
    {
        var seat = Detect(placed, g, body, bone);
        if (!seat.IsRing) return seat;
        var n = placed.Length;
        var axis = Axis(body, bone);
        var (u, w) = Plan(axis);
        float S(Vector3 q) => Vector3.Dot(q, axis);
        float U(Vector3 q) => Vector3.Dot(q, u);
        float W(Vector3 q) => Vector3.Dot(q, w);
        var ring = new bool[n];
        for (var v = 0; v < n; v++) ring[v] = seat.RingParts.Contains(g.Part[v]);
        var ringVs = Enumerable.Range(0, n).Where(v => ring[v]).ToList();
        // A carried vertex follows the ring vertex nearest it as placed.
        var follow = new int[n];
        for (var v = 0; v < n; v++) follow[v] = ring[v] ? v : ringVs.OrderBy(r => (placed[r] - placed[v]).LengthSquared()).First();
        float cu = 0, cw = 0;
        foreach (var v in ringVs) { cu += U(placed[v]) / ringVs.Count; cw += W(placed[v]) / ringVs.Count; }
        // The plans: the ring's (as placed) and the part's skin at the ring's height.
        float s0 = placed.Min(S), s1 = placed.Max(S);
        var skin = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == bone && S(body.Mesh.P[v]) >= s0 && S(body.Mesh.P[v]) <= s1).Select(v => body.Mesh.P[v]).ToList();
        if (skin.Count < 4) skin = Enumerable.Range(0, body.Mesh.P.Length).Where(v => body.Dominant(v) == bone).Select(v => body.Mesh.P[v]).ToList();
        seat.ItemPlan = (ringVs.Max(v => U(placed[v])) - ringVs.Min(v => U(placed[v])), ringVs.Max(v => W(placed[v])) - ringVs.Min(v => W(placed[v])));
        seat.PartPlan = (skin.Max(U) - skin.Min(U), skin.Max(W) - skin.Min(W));
        var centre = new Vector2(skin.Average(U), skin.Average(W));
        var side = new int[n];
        for (var v = 0; v < n; v++)
        {
            var a = Bin(placed[v], u, w, centre, 4, 45);
            side[v] = a switch { 0 => 2, 1 => 0, 2 => 3, _ => 1 };   // quarters from the front (+w) toward +u
        }
        Vector3[] Apply(float su, float sw, float du, float dw)
        {
            var moved = new Vector3[n];
            var shift = new Vector3[n];
            foreach (var v in ringVs)
            {
                var q = placed[v];
                var nu = cu + (U(q) - cu) * su + du;
                var nw = cw + (W(q) - cw) * sw + dw;
                shift[v] = u * (nu - U(q)) + w * (nw - W(q));
            }
            for (var v = 0; v < n; v++) moved[v] = placed[v] + shift[follow[v]];
            return moved;
        }
        float[] Clear(Vector3[] p)
        {
            var c = new float[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };
            var gate = new object();
            Parallel.For(0, n, v =>
            {
                var d = skinSurface.Signed(p[v], out var hit, 0.3f);
                if (!hit.Found || (pass != null && pass[hit.Tri])) return;
                lock (gate) c[side[v]] = MathF.Min(c[side[v]], d);
            });
            for (var k = 0; k < 4; k++) if (c[k] == float.MaxValue) c[k] = gap;
            return c;
        }
        float su = 1, sw = 1, du = 0, dw = 0;
        float width = seat.ItemPlan.Across, depth = seat.ItemPlan.Depth;
        for (var round = 0; round < 40; round++)
        {
            var c = Clear(Apply(su, sw, du, dw));
            // Each side's nearest point to the gap: the side moved out by what is missing.
            float left = gap - c[0], right = gap - c[1], front = gap - c[2], back = gap - c[3];
            var w0 = width * su;
            var d0 = depth * sw;
            su = Math.Clamp((w0 + 0.8f * (left + right)) / width, 0.5f, 2.5f);
            sw = Math.Clamp((d0 + 0.8f * (front + back)) / depth, 0.5f, 2.5f);
            du += 0.8f * (left - right) * 0.5f;
            dw += 0.8f * (front - back) * 0.5f;
            if (MathF.Max(MathF.Max(MathF.Abs(left), MathF.Abs(right)), MathF.Max(MathF.Abs(front), MathF.Abs(back))) < 0.0002f) break;
        }
        // One size when the plans agree.
        var itemRatio = seat.ItemPlan.Across / MathF.Max(1e-6f, seat.ItemPlan.Depth);
        var partRatio = seat.PartPlan.Across / MathF.Max(1e-6f, seat.PartPlan.Depth);
        seat.PerAxis = MathF.Abs(itemRatio / partRatio - 1) > 0.03f;
        if (!seat.PerAxis)
        {
            var s = MathF.Max(su, sw);
            (su, sw) = (s, s);
            for (var round = 0; round < 20; round++)
            {
                var c = Clear(Apply(su, sw, du, dw));
                du += 0.8f * ((gap - c[0]) - (gap - c[1])) * 0.5f;
                dw += 0.8f * ((gap - c[2]) - (gap - c[3])) * 0.5f;
            }
        }
        seat.P = Apply(su, sw, du, dw);
        seat.ScaleAcross = su;
        seat.ScaleDepth = sw;
        seat.Shift = u * du + w * dw;
        seat.Sides = Clear(seat.P);
        // The front quarter: the item's nearest distance off the skin per 5 degrees.
        var perBin = new Dictionary<int, float>();
        for (var v = 0; v < n; v++)
        {
            if (side[v] != 2) continue;
            var d = skinSurface.Signed(seat.P[v], out var hit, 0.3f);
            if (!hit.Found || (pass != null && pass[hit.Tri])) continue;
            var b = Bin(seat.P[v], u, w, centre, 72);
            perBin[b] = perBin.TryGetValue(b, out var x) ? MathF.Min(x, d) : d;
        }
        if (perBin.Count >= 3)
        {
            var values = perBin.Values.OrderBy(x => x).ToArray();
            seat.Front = (values[0], values[values.Length / 2], values[^1]);
            if (values[^1] > 3 * gap + 0.005f && values[^1] - values[0] > 0.01f)
                seat.Notes.Add($"ring: its front stands {values[0] * 1000:0.0} to {values[^1] * 1000:0.0} mm off the skin across the front (median {values[values.Length / 2] * 1000:0.0}, the nearest point per 5 degrees): " +
                               "it is made for a flatter surface than the one it sits on (the model's shape there; no seat cures it: by hand, or a model shaped for this one)");
        }
        seat.Notes.Add($"ring: the item's plan {seat.ItemPlan.Across * 1000:0} x {seat.ItemPlan.Depth * 1000:0} mm (across x front to back, ratio {itemRatio:0.00}), the {body.Short[bone]}'s at that height {seat.PartPlan.Across * 1000:0} x {seat.PartPlan.Depth * 1000:0} mm (ratio {partRatio:0.00}): " +
                       (seat.PerAxis ? $"sized per axis, across x{su:0.###}, front to back x{sw:0.###}" : $"one size, x{su:0.###} (the plans agree within 3%)") +
                       $", moved {du * 1000:0.0} mm across and {dw * 1000:0.0} mm forward; off the skin: " + string.Join(", ", Enumerable.Range(0, 4).Select(k => $"{SideNames[k]} {seat.Sides[k] * 1000:0.0}")) + " mm (the gap " + $"{gap * 1000:0.0})");
        return seat;
    }

    public static Vector3 Axis(Rigged body, int bone)
    {
        var d = body.Tail[bone] - body.Head[bone];
        return d.LengthSquared() > 1e-12f ? Vector3.Normalize(d) : Vector3.UnitY;
    }

    // Across (u, toward +x) and front (w, toward +z) in the plane across the bone.
    public static (Vector3 U, Vector3 W) Plan(Vector3 axis)
    {
        var w = Vector3.UnitZ - axis * Vector3.Dot(Vector3.UnitZ, axis);
        w = w.LengthSquared() > 1e-8f ? Vector3.Normalize(w) : Vector3.Normalize(Vector3.UnitX - axis * Vector3.Dot(Vector3.UnitX, axis));
        var u = Vector3.Normalize(Vector3.Cross(axis, w));
        if (Vector3.Dot(u, Vector3.UnitX) < 0) u = -u;
        return (u, w);
    }

    // The bin of a point's angle about `centre` in the plan, counted from the front (+w) toward +u;
    // `offset` degrees first (45: the four quarters centred on front, left, back, right).
    private static int Bin(Vector3 q, Vector3 u, Vector3 w, Vector2 centre, int count, float offset = 0)
    {
        var a = MathF.Atan2(Vector3.Dot(q, u) - centre.X, Vector3.Dot(q, w) - centre.Y) * 180 / MathF.PI + offset;
        a = ((a % 360) + 360) % 360;
        return Math.Min(count - 1, (int)(a / (360f / count)));
    }
}
