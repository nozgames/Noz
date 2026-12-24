//
//  `MeshConvert measure <body> inside <item>@<place> [--select "bone Head"]`: does the body part fit
//  inside the item, in each direction. Before a rigid item is fitted (a helmet, goggles, a mask),
//  the agent added up two `bands` tables with the offset by hand; this is that table.
//
//  Band by band along each axis (y, then x, then z; --axis one of them), over the item's extent:
//  on each of the four sides across the band (for a band along y: +x left, -x right, +z front, -z
//  back), the item's reach from its centre and the body's, and the body beyond the item by how
//  much (below 0: room). The item's reach on a side is its inner wall's where it has one: the
//  vertices whose surface looks back toward the centre, when they lie within WallThickness of the
//  outermost (a helmet's shell, a mask's wing); farther in they are a recess (an eye socket), and
//  the side is one layer, its outermost. The body's is that of the selected part within the
//  item's own extent across the band (for the sides ±x of a band along y, the body between the
//  item's front and back there): a head behind an open-backed mask counts for its width, not its
//  length. A side is open where the line through the body's farthest point on it, from the item's
//  centre plane outward, meets no face of the item (a mask's back, a helmet's bottom and face, the
//  top and bottom of a strap round the head): the body passes out there and is not held against it.
//
//  Per axis: the most the body is beyond on each closed side, and the scale about the item's
//  centre (its vertices' mean, what `garment part <n> scale` scales about) that brings the body
//  inside with --margin (default 3 mm) on every closed side of the bands where the item is near
//  its widest across that axis (FullShare; the taper of a tip or a crown is listed, not counted;
//  a side with fewer than MinBands such bands is listed and not used):
//  below 1 where the item has room to spare. An axis with one side open also says the move toward
//  the closed side that clears it (the open side goes further onto the body). All three as the line to try: `part 0 scale="x y z"`.
//  With each axis, the item's size inside and outside at its widest band and the body's there:
//  the numbers to set beside a record. Where both sides of a band count, also the fit by size: the
//  body's size (and the margin each side) over the item's inside, the most over those bands, with
//  the move that centres the inside on the body there (`part 0 move`), for an item whose centre is
//  not the body's.
//

using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.Garment;

namespace MeshConvert;

public static class InsideMeasure
{
    private static readonly string[] AxisNames = ["x", "y", "z"];

    // The side's name for a direction (the wearer's left is +x, front +z).
    private static string SideName(int axis, int sign) => (axis, sign) switch
    {
        (0, 1) => "left (+x)", (0, _) => "right (-x)",
        (1, 1) => "top (+y)", (1, _) => "bottom (-y)",
        (2, 1) => "front (+z)", _ => "back (-z)",
    };

    private static string SideKey(int axis, int sign) => (sign > 0 ? "+" : "-") + AxisNames[axis];

    // A band counts toward the scale on an axis when the item there is at least this share of its
    // widest across that axis (its body, not the taper of a tip or a crown).
    public const float FullShare = 0.8f;
    // Inward-looking vertices count as an inner wall when they lie within this of the outermost on
    // their side; deeper they are a recess in one layer.
    public const float WallThickness = 0.015f;
    // A side sets the scale only when at least this many bands count on it (one band is a lens or a
    // flap's corner, not the fit).
    public const int MinBands = 3;

    private sealed record Side(int Along, float From, float To, int Axis, int Sign, float Outer, float Inner, bool InnerWall, float? Body, bool Open, float Span, float BodySpan)
    {
        public bool Full;
        public float? Beyond => Body is { } b ? b - Inner : null;
    }

    // A surface's triangles clipped to the band lo <= p[axis] <= hi: the corners of the pieces, each
    // with its triangle's normal.
    private static List<(Vector3 P, Vector3 N)> Slab(Vector3[] p, (int A, int B, int C)[] tris, int axis, float lo, float hi)
    {
        var points = new List<(Vector3, Vector3)>();
        var poly = new List<Vector3>(8);
        var next = new List<Vector3>(8);
        foreach (var (a, b, c) in tris)
        {
            float ya = p[a][axis], yb = p[b][axis], yc = p[c][axis];
            if (MathF.Max(ya, MathF.Max(yb, yc)) < lo || MathF.Min(ya, MathF.Min(yb, yc)) > hi) continue;
            var n = Vector3.Cross(p[b] - p[a], p[c] - p[a]);
            n = n.LengthSquared() > 1e-24f ? Vector3.Normalize(n) : Vector3.Zero;
            poly.Clear();
            poly.Add(p[a]);
            poly.Add(p[b]);
            poly.Add(p[c]);
            foreach (var (plane, keepAbove) in new[] { (lo, true), (hi, false) })
            {
                next.Clear();
                for (var i = 0; i < poly.Count; i++)
                {
                    Vector3 u = poly[i], v = poly[(i + 1) % poly.Count];
                    var du = keepAbove ? u[axis] - plane : plane - u[axis];
                    var dv = keepAbove ? v[axis] - plane : plane - v[axis];
                    if (du >= 0) next.Add(u);
                    if (du >= 0 != dv >= 0) next.Add(u + (v - u) * (du / (du - dv)));
                }
                (poly, next) = (next, poly);
                if (poly.Count == 0) break;
            }
            foreach (var q in poly) points.Add((q, n));
        }
        return points;
    }

    public static (JsonObject Result, string Text) Run(MeasureMesh body, bool[] bodySel, MeasureMesh item, bool[] itemSel, float step, float margin, IReadOnlyList<int> axes)
    {
        var iv = Enumerable.Range(0, item.P.Length).Where(v => itemSel[v]).ToList();
        if (iv.Count < 4) throw new ArgumentException("inside: the item's selection holds fewer than 4 vertices");
        if (step <= 0) throw new ArgumentException("--step above 0");
        var ip = item.P;
        var bp = body.P;
        var tris = Measures.TrisWithin(item.Mesh.Tris, itemSel);
        if (tris.Length == 0) throw new ArgumentException("inside: the item's selection holds no whole triangle");
        var bodyTris = Measures.TrisWithin(body.Mesh.Tris, bodySel);
        if (bodyTris.Length == 0) throw new ArgumentException("inside: the body's selection holds no whole triangle");
        var (result, text, _) = Core(bp, bodyTris, ip, iv, tris, step, margin, axes, item.Path, item.Place.Json());
        return (result, text);
    }

    // The measure on bare arrays: the body's triangles (already the part chosen), the item's points
    // and triangles. Also the scale per axis (x, y, z) the text's last line gives (1 where not judged)
    // and, per axis with one side open, the move that puts the closed side the margin off the body
    // (below 0: toward the body, where there is room; 0 where no axis has one side open).
    public static (JsonObject Result, string Text, (float[] Scale, float[] Move) Fit) Core(Vector3[] bp, (int A, int B, int C)[] bodyTris, Vector3[] ip, List<int> iv, (int A, int B, int C)[] tris,
        float step, float margin, IReadOnlyList<int> axes, string itemPath, JsonNode? itemPlace)
    {
        var centre = Vector3.Zero;
        foreach (var v in iv) centre += ip[v];
        centre /= iv.Count;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var v in iv) (lo, hi) = (Vector3.Min(lo, ip[v]), Vector3.Max(hi, ip[v]));
        var surface = new TriSurface(ip, tris);
        var reachRay = 2 * (hi - lo).Length() + 1;

        // The bands are cut from the surfaces, not picked from the vertices: each triangle that
        // crosses a band is clipped to it, so a sparse mesh still shows its full extent there.
        var sides = new List<Side>();
        foreach (var along in axes)
        {
            var across = Enumerable.Range(0, 3).Where(k => k != along).ToArray();
            for (var s = lo[along]; s < hi[along] - 1e-6f; s += step)
            {
                var e = MathF.Min(s + step, hi[along]);
                var inBand = Slab(ip, tris, along, s, e);
                if (inBand.Count < 3) continue;
                var bodyBand = Slab(bp, bodyTris, along, s, e);
                var mid = centre;
                mid[along] = 0.5f * (s + e);
                foreach (var axis in across)
                {
                    var other = across.First(k => k != axis);
                    float oLo = inBand.Min(x => x.P[other]), oHi = inBand.Max(x => x.P[other]);
                    var span = inBand.Max(x => x.P[axis]) - inBand.Min(x => x.P[axis]);
                    var bodyHere = bodyBand.Where(x => x.P[other] >= oLo && x.P[other] <= oHi).ToList();
                    var bodySpan = bodyHere.Count > 0 ? bodyHere.Max(x => x.P[axis]) - bodyHere.Min(x => x.P[axis]) : 0;
                    foreach (var sign in new[] { 1, -1 })
                    {
                        var dir = Vector3.Zero;
                        dir[axis] = sign;
                        var onSide = inBand.Where(x => sign * (x.P[axis] - centre[axis]) > 0).ToList();
                        if (onSide.Count == 0) continue;
                        var outer = onSide.Max(x => sign * (x.P[axis] - centre[axis]));
                        var inner = onSide.Where(x => Vector3.Dot(x.N, dir) < -0.1f).Select(x => sign * (x.P[axis] - centre[axis])).DefaultIfEmpty(-1).Max();
                        var wall = inner >= 0 && outer - inner <= WallThickness;
                        var room = wall ? inner : outer;
                        float? reach = null;
                        var from = mid;
                        if (bodyHere.Count > 0)
                        {
                            var far = bodyHere.MaxBy(x => sign * (x.P[axis] - centre[axis])).P;
                            reach = sign * (far[axis] - centre[axis]);
                            from = far;
                            from[axis] = centre[axis];
                        }
                        // Open: no face of the item on the line through the body's farthest point on this side,
                        // from the item's centre plane outward (through the band's middle when no body is there).
                        var open = surface.Segment(from, from + dir * reachRay) < 0;
                        sides.Add(new Side(along, s, e, axis, sign, outer, room, wall, reach, open, span, bodySpan));
                    }
                }
            }
        }
        foreach (var g in sides.GroupBy(x => (x.Along, x.Axis)))
        {
            var widest = g.Max(x => x.Span);
            foreach (var x in g) x.Full = x.Span >= FullShare * widest;
        }
        bool Counts(Side x) => x.Full && !x.Open && x.Body is > 0 && x.Inner >= 0.005f;
        float ScaleOf(Side x) => (x.Body!.Value + margin) / x.Inner;

        var scales = new float[3];
        var moves = new float[3];
        var perAxis = new JsonObject();
        var lines = new List<string> { $"centre {Measures.J(centre).ToJsonString()} (the item's vertices' mean, what part scale scales about); margin {Measures.Mm(margin)} mm; " +
            $"a band counts where the item is at least {FullShare:0.#} of its widest across the axis, a side where the line through the body's farthest point meets the item" };
        for (var axis = 0; axis < 3; axis++)
        {
            var o = new JsonObject();
            var mine = sides.Where(x => x.Axis == axis).ToList();
            if (mine.Count == 0) { scales[axis] = 1; perAxis[AxisNames[axis]] = o; lines.Add($"{AxisNames[axis]}: not measured (--axis)"); continue; }
            var size = "";
            var pairs = mine.GroupBy(x => (x.Along, x.From)).Where(g => g.Count() == 2).Select(g => (P: g.First(x => x.Sign > 0), M: g.First(x => x.Sign < 0))).ToList();
            if (pairs.Count > 0)
            {
                var w = pairs.MaxBy(b => (MathF.Round((b.P.Outer + b.M.Outer) * 1000), b.P.BodySpan));   // the widest to the mm; of those, the most body
                var band = $"{AxisNames[w.P.Along]} {w.P.From:0.###}..{w.P.To:0.###}";
                o["widestAt"] = band;
                o["itemOuterMm"] = Measures.Mm(w.P.Outer + w.M.Outer);
                o["itemInnerMm"] = Measures.Mm(w.P.Inner + w.M.Inner);
                o["bodyMm"] = Measures.Mm(w.P.BodySpan);
                size = $" (widest at {band}: item {o["itemInnerMm"]} inside, {o["itemOuterMm"]} outside; the body within it {o["bodyMm"]} mm)";
            }
            var asked = new List<float>();
            var parts = new List<string>();
            var open = new bool[2];
            foreach (var sign in new[] { 1, -1 })
            {
                var key = SideKey(axis, sign);
                var counted = mine.Where(x => x.Sign == sign && Counts(x)).ToList();
                open[sign > 0 ? 0 : 1] = counted.Count == 0 && mine.Any(x => x.Sign == sign && x.Full && x.Open);
                if (counted.Count > 0)
                {
                    var w = counted.MaxBy(ScaleOf)!;
                    var band = $"{AxisNames[w.Along]} {w.From:0.###}..{w.To:0.###}";
                    var most = counted.MaxBy(x => x.Beyond!.Value)!;
                    var beyondIn = counted.Count(x => x.Beyond > 0);
                    o[key] = new JsonObject
                    {
                        ["side"] = SideName(axis, sign), ["scale"] = Math.Round(ScaleOf(w), 3), ["at"] = band, ["itemMm"] = Measures.Mm(w.Inner), ["bodyMm"] = Measures.Mm(w.Body!.Value),
                        ["wall"] = w.InnerWall ? "inner" : "one layer", ["mostBeyondMm"] = Measures.Mm(most.Beyond!.Value), ["mostAt"] = $"{AxisNames[most.Along]} {most.From:0.###}..{most.To:0.###}",
                        ["bands"] = counted.Count, ["beyondIn"] = beyondIn, ["open"] = open[sign > 0 ? 0 : 1],
                    };
                    if (counted.Count >= MinBands) asked.Add(ScaleOf(w));
                    else o[key]!["note"] = $"fewer than {MinBands} bands count: listed, not used for the scale";
                    parts.Add($"{SideName(axis, sign)} " +
                              (most.Beyond > 0 ? $"beyond by up to {Measures.Mm(most.Beyond!.Value)} mm (in {beyondIn} of {counted.Count} bands)" : $"room {Measures.Mm(-most.Beyond!.Value)} mm at least") +
                              $", asks {ScaleOf(w):0.###} at {band} (item {Measures.Mm(w.Inner)} {(w.InnerWall ? "inner wall" : "one layer")}, body {Measures.Mm(w.Body!.Value)} mm from the centre)" +
                              (counted.Count < MinBands ? " (too few bands: not used)" : ""));
                }
                else
                {
                    o[key] = new JsonObject { ["side"] = SideName(axis, sign), ["open"] = open[sign > 0 ? 0 : 1], ["text"] = open[sign > 0 ? 0 : 1] ? "open: the body passes out here" : "nothing of the body against it" };
                    parts.Add($"{SideName(axis, sign)} {(open[sign > 0 ? 0 : 1] ? "open" : "-")}");
                }
            }
            scales[axis] = asked.Count > 0 ? asked.Max() : 1;
            o["scale"] = Math.Round(scales[axis], 3);
            if (asked.Count == 0) o["note"] = "no closed side with the body against it: not judged (1)";
            // By size: where both sides count, the body's size (with the margin each side) over the
            // item's inside, and the move that centres the inside on the body there.
            var both = pairs.Where(b => Counts(b.P) && Counts(b.M)).ToList();
            var bySize = "";
            if (both.Count >= MinBands)
            {
                float Ratio((Side P, Side M) b) => (b.P.Body!.Value + b.M.Body!.Value + 2 * margin) / (b.P.Inner + b.M.Inner);
                var w = both.MaxBy(Ratio);
                var move = 0.5f * (w.P.Body!.Value - w.M.Body!.Value) - 0.5f * (w.P.Inner - w.M.Inner);
                var band = $"{AxisNames[w.P.Along]} {w.P.From:0.###}..{w.P.To:0.###}";
                o["bySize"] = new JsonObject
                {
                    ["scale"] = Math.Round(Ratio(w), 3), ["at"] = band, ["itemInnerMm"] = Measures.Mm(w.P.Inner + w.M.Inner), ["bodyMm"] = Measures.Mm(w.P.Body.Value + w.M.Body.Value),
                    ["moveMm"] = Measures.Mm(move), ["bands"] = both.Count,
                    ["text"] = "the body's size with the margin each side over the item's inside, the most over the bands where both sides count; with the move that centres the inside on the body there",
                };
                bySize = $"; by size {Ratio(w):0.###} at {band} (inside {Measures.Mm(w.P.Inner + w.M.Inner)}, body {Measures.Mm(w.P.Body.Value + w.M.Body.Value)} mm) moved {Measures.Mm(move)} mm along {AxisNames[axis]}";
            }
            var moveText = "";
            if (open[0] ^ open[1])
            {
                var closedKey = (open[0] ? "-" : "+") + AxisNames[axis];
                if (o[closedKey]?["mostBeyondMm"] is { } bb) moves[axis] = (float)((double)bb / 1000 + margin) * (open[0] ? -1 : 1);
                if (o[closedKey]?["mostBeyondMm"] is { } b && (double)b + Measures.Mm(margin) > 0)
                {
                    var mm = Math.Round((double)b + Measures.Mm(margin), 1);
                    o["moveMm"] = open[0] ? -mm : mm;
                    moveText = $"; or moved {mm} mm {(open[0] ? "-" : "+")}{AxisNames[axis]} (its closed side off the body, its open side further on), then measured again";
                }
            }
            lines.Add($"{AxisNames[axis]}: scale {o["scale"]}{size}; " + string.Join("; ", parts) + moveText + bySize);
            perAxis[AxisNames[axis]] = o;
        }
        var line = FormattableString.Invariant($"part 0 scale=\"{scales[0]:0.###} {scales[1]:0.###} {scales[2]:0.###}\"");
        lines.Add($"to try in the fit: {line}");

        var axesJson = new JsonObject();
        foreach (var along in axes)
        {
            var rows = new JsonArray();
            foreach (var g in sides.Where(x => x.Along == along).GroupBy(x => x.From).OrderBy(g => g.Key))
            {
                var row = new JsonObject { ["from"] = Measures.R(g.Key), ["to"] = Measures.R(g.First().To) };
                foreach (var across in g.GroupBy(x => x.Axis).OrderBy(x => x.Key))
                {
                    var plus = across.FirstOrDefault(x => x.Sign > 0);
                    var minus = across.FirstOrDefault(x => x.Sign < 0);
                    var size = new JsonObject { ["outerMm"] = Measures.Mm(across.First().Span), ["bodyMm"] = Measures.Mm(across.First().BodySpan) };
                    if (plus != null && minus != null) size["innerMm"] = Measures.Mm(plus.Inner + minus.Inner);
                    row[AxisNames[across.Key]] = size;
                }
                foreach (var x in g.OrderBy(x => x.Axis).ThenByDescending(x => x.Sign))
                    row[SideKey(x.Axis, x.Sign)] = new JsonObject
                    {
                        ["itemMm"] = Measures.Mm(x.Inner), ["outerMm"] = Measures.Mm(x.Outer), ["wall"] = x.InnerWall ? "inner" : "one layer",
                        ["bodyMm"] = x.Body is { } b ? Measures.Mm(b) : null, ["beyondMm"] = x.Beyond is { } d ? Measures.Mm(d) : null,
                        ["open"] = x.Open, ["full"] = x.Full, ["counts"] = Counts(x),
                    };
                rows.Add(row);
            }
            axesJson[AxisNames[along]] = new JsonObject { ["bands"] = rows, ["count"] = rows.Count };
        }
        var result = new JsonObject
        {
            ["item"] = itemPath, ["itemPlace"] = itemPlace, ["centre"] = Measures.J(centre), ["itemMin"] = Measures.J(lo), ["itemMax"] = Measures.J(hi),
            ["step"] = Measures.R(step), ["marginMm"] = Measures.Mm(margin), ["fullShare"] = FullShare, ["wallThicknessMm"] = Measures.Mm(WallThickness),
            ["axes"] = perAxis, ["scale"] = line, ["bands"] = axesJson,
            ["unit"] = "metres; ...Mm millimetres from the item's centre (sizes: across); beyondMm: the body past the item on that side (below 0: room)",
            ["rule"] = "the item's reach on a side: its inner wall's (vertices looking back to the centre within wallThickness of the outermost) or its one layer's (the outermost); " +
                       "the body's: the selected part within the item's extent across the band; a side is open where a ray from the item's centre meets no face of it; " +
                       "a band counts where the item is at least fullShare of its widest across that axis",
        };
        return (result, string.Join("\n", lines), (scales, moves));
    }

    // The bands of one axis as text lines: across each other axis the item's size inside and
    // outside and the body's within it, then each side's body beyond the item (mm; below 0 room;
    // * where it counts toward the scale), open, or -.
    public static IEnumerable<string> BandLines(JsonObject result, string along)
    {
        if (result["bands"]?[along]?["bands"] is not JsonArray bands) yield break;
        foreach (var band in bands)
        {
            var parts = new List<string>();
            foreach (var axis in AxisNames.Where(a => a != along))
            {
                if (band![axis] is not { } size) continue;
                var sides = new List<string>();
                foreach (var key in new[] { "-" + axis, "+" + axis })
                {
                    if (band[key] is not { } s) { sides.Add($"{key} -"); continue; }
                    sides.Add($"{key} " + ((bool)s["open"]! ? "open" : s["beyondMm"] is { } b ? $"{b}{((bool)s["counts"]! ? "*" : "")}" : "-"));
                }
                parts.Add($"{axis} in {size["innerMm"]?.ToString() ?? "-"} out {size["outerMm"]} body {size["bodyMm"]} ({string.Join(", ", sides)})");
            }
            yield return $"  {along} {band!["from"]}..{band["to"]}: " + string.Join("   ", parts);
        }
    }
}
