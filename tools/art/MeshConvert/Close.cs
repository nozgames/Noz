//
//  `close`: a C closed in place (README "Hand-edited masters"). Models from the
//  image-to-3D service often bring a belt, a strap or a rope ring as a C: a tube, or a channel (a
//  tube open along the side that faced the body), that stops short of closing, its two ends at
//  slightly different heights. The conversion report names them (the loops by part: "a C's gap").
//
//    ends      the part's shape as the report reads it (Cut.PartShapeOf: a C, else refused: a
//              closed ring, a sheet, a run, a part that branches); its curve read by angle round
//              its own middle (a circle fitted in its plane), the centre line the middle of each
//              slice; each end's open edge across the part (a tube's end loop, a channel's arc
//              from lip to lip). A capped or ragged end is refused; `--trim` cuts it back.
//    path      from one end to the other the short way round: a curve in cylinder coordinates
//              round the C's axis (angle, height, radius) that leaves each end along its own
//              direction (a cubic in the angle, its slopes the ends'). On a worn item its distance
//              off the body's skin is eased from one end's to the other's, so the bridge lies on
//              the back as the rest lies on the waist; on a static mesh it continues the curve.
//    blend     the last `--blend` metres of each arm re-laid on that curve: each vertex carried
//              with its section's frame from the old centre line to the new one, by a share that
//              fades from 1 at the tip to 0 where the stretch begins (a drooping or stray end).
//    section   swept along the path: the two ends' own sections (in the path's frame: along, out
//              from the axis, across), resampled to one count and eased from one to the other;
//              quads (a zipper of triangles where an end has another count), welded to both ends'
//              vertices, the gradient of the ends' faces; on a worn item the new vertices' weights
//              from the skin under them, eased into the ends' own weights near the joins.
//    clearance nothing of the bridge under the skin at rest, and over the item's other parts (a
//              strip hanging under a belt) as the belt is: the path lifted where either is short.
//
//  In place: the existing vertices keep their order and lines (those of the blended stretch get
//  their new positions, their weights kept), new vertices and faces are appended (a trimmed end's
//  freed vertex lines are used again first, so no index is left unused), nothing else changes.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;
using MeshConvert.Rig;

namespace MeshConvert;

public sealed class CloseOptions
{
    public int Part = -1;
    public float Blend = 0.02f;             // metres of each arm re-laid on the closed curve
    public float Trim;                      // metres cut off each end first
    public float Clear = 0.0015f;           // least room off the skin and over the item's other parts
    public string Section = "belt";         // belt: the bridge (and the blended stretch) at the belt's own section; ends: the ends' as they are
}

public sealed class CloseReport
{
    public int Added, Reused, Faces, FacesRemoved, Moved;
    public float Largest, Length, GapBefore, StandMedian, StandMost, StandLeast, BeltStandMedian, Lift;
    public Vector2 Section, BeltSection;
    public string Before = "", After = "";
    public JsonObject Json = new();
}

public static class Close
{
    public const string Usage =
        "MeshConvert close <mesh> --part <n> [--blend <m>] [--trim <m>] [--section belt|ends] [--clear <m>]   (also garment close <item> --part <n>)\n" +
        "          a C (a belt, strap or rope ring that stops short of closing) closed in place: a bridge swept from one end to the other the short way round\n" +
        "          (on a worn item along the body's skin at the belt's own standoff), the ends' own section eased from one to the other, welded to both ends;\n" +
        "          --blend (default 0.02): each arm's last metres re-laid on the closed curve (a drooping end), --trim: each end cut back first (a ragged or capped end),\n" +
        "          --section belt (default: a tapered tip's section grows to the belt's over the blended stretch) | ends (the ends' own), --clear (0.0015): the least room off the skin and over the item's other parts\n";

    private const float cover = 0.003f;     // how far another part's edge is tucked under the band

    private sealed class Chain
    {
        public List<int> V = [];            // welded, in order
        public bool Closed;
        public Vector3 Centre;
    }

    private sealed class Shape
    {
        public Vector3 C, Axis, A1, A2;
        public float R, Theta0, Coverage, Spacing, Width;
        public double[]? Conic;              // A x^2 + B xy + C y^2 + D x + E y = 1 about C in (A1, A2): the C's own ellipse, null when it is none
        public List<int> Members = [];
        public float[] Prime = [];          // per welded vertex (members only)
        public List<float> LineTheta = [], LineT = [];
        public List<Vector3> Line = [];
        public float Total;
        public Chain A = new(), B = new();
        public Cut.PartShape Kind = new();
    }

    private static string F(float v, string format = "0.###") => v.ToString(format, CultureInfo.InvariantCulture);
    private static string Mm(float v) => (v * 1000).ToString("0.#", CultureInfo.InvariantCulture);
    private static float Smooth(float x) => x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x);

    public static (InPlaceResult Result, CloseReport Report) Run(string path, CloseOptions o, Action<string> log)
    {
        path = Path.GetFullPath(path);
        var text = File.ReadAllText(path);
        var file = RigFile.Parse(text, path);
        var name = Path.GetFileName(path);
        var worn = Worn.Read(path);
        if (worn is { IsKit: true }) throw new ArgumentException($"{name} is a kit: close the item that has the C, never the kit");
        var rig = worn != null || file.HasBones ? Rigged.Load(path) : null;
        var body = worn != null ? Rigged.Load(worn.BodyPath) : null;
        var full = RigMesh.Build(file.Vertices, file.Faces);
        var weld = full.Weld;
        var p = full.P;
        var parts = GarmentMesh.Build(file, full);
        if ((uint)o.Part >= (uint)parts.PartCount)
            throw new ArgumentException($"close --part <n>: {name} has parts 0..{parts.PartCount - 1} ({string.Join(", ", Enumerable.Range(0, parts.PartCount).Select(k => $"{k}: {parts.PartFaces[k]} faces"))})");
        var part = o.Part;
        int[] Poly(int f)
        {
            var poly = new List<int>();
            foreach (var c in file.Faces[f])
            {
                var w = weld[c];
                if (poly.Count == 0 || poly[^1] != w) poly.Add(w);
            }
            if (poly.Count > 1 && poly[0] == poly[^1]) poly.RemoveAt(poly.Count - 1);
            return [.. poly];
        }
        var polys = Enumerable.Range(0, file.Faces.Count).Select(Poly).ToArray();
        var partFaces = Enumerable.Range(0, file.Faces.Count).Where(f => polys[f].Length >= 3 && parts.Part[polys[f][0]] == part).ToList();
        var report = new CloseReport();

        var shape = Analyse(p, polys, partFaces, full, part, name, ends: o.Trim <= 0);
        report.GapBefore = shape.Kind.Gap;
        report.Before = $"a C, {F(shape.Kind.Coverage, "0")} degrees round, its gap {Mm(shape.Kind.Gap)} mm across at ({Cut.Fmt(shape.Kind.GapAt)})";
        log($"close part {part} of {name}: {report.Before}; {shape.Members.Count} vertices, {partFaces.Count} faces; section about {Mm(shape.Width)} mm wide, edges about {Mm(shape.Spacing)} mm; " +
            $"its ends: {Describe(shape.B, p)} and {Describe(shape.A, p)}");

        // ---- trim: each end's faces within `Trim` of its tip removed; their vertices freed ----
        var removed = new HashSet<int>();
        if (o.Trim > 0)
        {
            var t = Params(shape, p);
            foreach (var f in partFaces)
            {
                var mid = polys[f].Average(v => t[v]);
                if (mid < o.Trim || mid > shape.Total - o.Trim) removed.Add(f);
            }
            if (removed.Count == 0) log($"trim {F(o.Trim)}: no face within {Mm(o.Trim)} mm of either tip");
            partFaces = partFaces.Where(f => !removed.Contains(f)).ToList();
            if (partFaces.Count < 8) throw new ArgumentException($"close --trim {F(o.Trim)}: it would leave {partFaces.Count} faces of part {part}");
            shape = Analyse(p, polys, partFaces, full, part, name);
            log($"trim {F(o.Trim)}: {removed.Count} faces cut off the two ends; the ends now: {Describe(shape.B, p)} and {Describe(shape.A, p)}");
        }
        var keptFaces = Enumerable.Range(0, file.Faces.Count).Where(f => !removed.Contains(f)).ToList();
        var usedFile = new bool[file.Vertices.Count];
        foreach (var f in keptFaces)
            foreach (var c in file.Faces[f]) usedFile[c] = true;
        var freed = new List<int>();
        foreach (var f in removed)
            foreach (var c in file.Faces[f])
                if (!usedFile[c] && !freed.Contains(c)) freed.Add(c);
        freed.Sort();

        // A welded vertex's file vertex where it ends a part edge: the corner of the face that holds it.
        var fileOf = new Dictionary<int, int>();
        foreach (var f in partFaces)
            for (var k = 0; k < file.Faces[f].Length; k++) fileOf.TryAdd(weld[file.Faces[f][k]], file.Faces[f][k]);

        // ---- the frame rule, the centre line ----
        Vector3 Out(Vector3 at, Vector3 tangent)
        {
            var d = at - shape.C;
            d -= Vector3.Dot(d, shape.Axis) * shape.Axis;
            if (d.LengthSquared() < 1e-12f) d = shape.A1;
            var n = Vector3.Normalize(d);
            n -= Vector3.Dot(n, tangent) * tangent;
            return n.LengthSquared() < 1e-12f ? Vector3.Normalize(d) : Vector3.Normalize(n);
        }
        var total = shape.Total;
        var blend = Math.Clamp(o.Blend, 0, 0.45f * total);
        if (blend < o.Blend) log($"blend {F(o.Blend)}: the part is {Mm(total)} mm along its curve; {Mm(blend)} mm used");
        Vector3 LineAt(float t) => Lerp(shape.LineT, shape.Line, t);
        Vector3 LineTan(float t)
        {
            var d = MathF.Max(shape.Spacing, 0.002f);
            var a = Math.Clamp(t - d, 0, total);
            var b = Math.Clamp(t + d, 0, total);
            return Vector3.Normalize(LineAt(b) - LineAt(a));
        }

        // ---- the path, from the start of arm B's stretch round the gap to the end of arm A's ----
        var skin = body != null ? new TriSurface(body.Mesh.P, body.Mesh.Tris) : null;
        var qb = LineAt(total - blend);
        var tb = LineTan(total - blend);
        var qa = LineAt(blend);
        var ta = LineTan(blend);
        float PrimeOf(Vector3 q) => Wrap(Theta(shape, q) - shape.Theta0, shape.Coverage);
        var phi1 = PrimeOf(qb);
        var phi2 = PrimeOf(qa) + 2 * MathF.PI;
        if (phi2 <= phi1) throw new ArgumentException($"close part {part}: its two ends overlap round the curve ({F(phi1 * 180 / MathF.PI, "0")} and {F((phi2 - 2 * MathF.PI) * 180 / MathF.PI, "0")} degrees): nothing to bridge");
        const int K = 480;
        var lift = new float[K];
        var tuck = new float[K];                // metres along the C's axis: the path moved so another part's edge stays under it
        var notes = new List<string>();
        (float H, float R, float DH, float DR) Ends(Vector3 q, Vector3 tangent, string which)
        {
            var d = q - shape.C;
            var h = Vector3.Dot(d, shape.Axis);
            var x = Vector3.Dot(d, shape.A1);
            var y = Vector3.Dot(d, shape.A2);
            var r = MathF.Sqrt(x * x + y * y);
            var th = MathF.Atan2(y, x);
            var er = MathF.Cos(th) * shape.A1 + MathF.Sin(th) * shape.A2;
            var et = -MathF.Sin(th) * shape.A1 + MathF.Cos(th) * shape.A2;
            var along = Vector3.Dot(tangent, et);
            if (along < 0.25f)
            {
                notes.Add($"end {which} points {(along <= 0 ? "back" : "out")} more than round ({F(along, "0.00")} of its direction goes round): its slope eased");
                along = 0.25f;
            }
            return (h, r, r * Vector3.Dot(tangent, shape.Axis) / along, r * Vector3.Dot(tangent, er) / along);
        }
        var (h1, r1, dh1, dr1) = Ends(qb, tb, "B");
        var (h2, r2, dh2, dr2) = Ends(qa, ta, "A");
        var span = phi2 - phi1;
        // The C's own ellipse carries the radius round the gap; the cubic only eases the ends' own
        // difference from it (a static C continues its curve; a worn one is laid on the skin below).
        float Ellipse(float phi)
        {
            if (shape.Conic is not { } q) return 0;
            var th = shape.Theta0 + phi;
            double cs = Math.Cos(th), sn = Math.Sin(th);
            double a = q[0] * cs * cs + q[1] * cs * sn + q[2] * sn * sn, b = q[3] * cs + q[4] * sn;
            var disc = b * b + 4 * a;
            if (a <= 0 || disc < 0) return 0;
            return (float)((-b + Math.Sqrt(disc)) / (2 * a));
        }
        var useEllipse = shape.Conic != null && Ellipse(phi1) > 0 && Ellipse(phi2) > 0 && Ellipse(0.5f * (phi1 + phi2)) > 0;
        float E(float phi) => useEllipse ? Ellipse(phi) : 0;
        var dphi = 0.01f;
        var e1 = E(phi1);
        var e2 = E(phi2);
        var de1 = (E(phi1 + dphi) - E(phi1 - dphi)) / (2 * dphi);
        var de2 = (E(phi2 + dphi) - E(phi2 - dphi)) / (2 * dphi);
        if (Environment.GetEnvironmentVariable("CLOSE_DEBUG") == "1")
            NoZ.Log.Info($"  path: centre {Cut.Fmt(shape.C)} conic {(shape.Conic == null ? "none" : string.Join(" ", shape.Conic.Select(x => x.ToString("0.###"))))} use {useEllipse}; B phi {phi1:0.###} r {r1:0.####} dr {dr1:0.####} e {e1:0.####} de {de1:0.####}; A phi {phi2:0.###} r {r2:0.####} dr {dr2:0.####} e {e2:0.####} de {de2:0.####}; mid e {E(0.5f * (phi1 + phi2)):0.####}");
        float Hermite(float a, float da, float b, float db, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return (2 * u3 - 3 * u2 + 1) * a + (u3 - 2 * u2 + u) * span * da + (-2 * u3 + 3 * u2) * b + (u3 - u2) * span * db;
        }
        Vector3 Cyl(float phi, float h, float r)
        {
            var th = shape.Theta0 + phi;
            return shape.C + h * shape.Axis + r * (MathF.Cos(th) * shape.A1 + MathF.Sin(th) * shape.A2);
        }
        var pathP = new Vector3[K];
        var pathS = new float[K];
        var standoff = new float[K];
        float so1 = 0, so2 = 0;
        if (skin != null)
        {
            so1 = skin.Signed(qb, out _);
            so2 = skin.Signed(qa, out _);
        }
        void BuildPath()
        {
            var r = new float[K];
            var h = new float[K];
            for (var k = 0; k < K; k++)
            {
                var u = k / (K - 1f);
                h[k] = Hermite(h1, dh1, h2, dh2, u) + tuck[k] * Smooth(MathF.Min(u, 1 - u) / 0.04f);
                r[k] = E(phi1 + u * span) + Hermite(r1 - e1, dr1 - de1, r2 - e2, dr2 - de2, u);
            }
            if (skin != null)
            {
                // Its distance off the skin eased from one end's to the other's (the skin's own curve
                // followed), fading to the cylinder's curve at the two ends so each leaves along its own way.
                var window = Math.Max(1, (int)(shape.Width / MathF.Max(1e-5f, span * r1 / (K - 1))));
                for (var round = 0; round < 2; round++)
                {
                    var delta = new float[K];
                    for (var k = 0; k < K; k++)
                    {
                        var u = k / (K - 1f);
                        var want = so1 + (so2 - so1) * Smooth(u);
                        delta[k] = want - skin.Signed(Cyl(phi1 + u * span, h[k], r[k]), out _);
                    }
                    var smooth = new float[K];
                    for (var k = 0; k < K; k++)
                    {
                        float sum = 0, n = 0;
                        for (var j = Math.Max(0, k - window); j <= Math.Min(K - 1, k + window); j++) { sum += delta[j]; n++; }
                        smooth[k] = sum / n;
                    }
                    for (var k = 0; k < K; k++)
                    {
                        var u = k / (K - 1f);
                        r[k] += smooth[k] * Smooth(MathF.Min(u, 1 - u) / 0.12f);
                    }
                }
            }
            for (var k = 0; k < K; k++)
            {
                var u = k / (K - 1f);
                pathP[k] = Cyl(phi1 + u * span, h[k], r[k] + lift[k] * Smooth(MathF.Min(u, 1 - u) / 0.04f));
                pathS[k] = k == 0 ? 0 : pathS[k - 1] + (pathP[k] - pathP[k - 1]).Length();
                if (skin != null) standoff[k] = skin.Signed(pathP[k], out _);
            }
        }
        Vector3 PathAt(float s) => Lerp(pathS, pathP, s);
        Vector3 PathTan(float s)
        {
            var d = MathF.Max(shape.Spacing, 0.002f);
            var end = pathS[K - 1];
            return Vector3.Normalize(PathAt(Math.Clamp(s + d, 0, end)) - PathAt(Math.Clamp(s - d, 0, end)));
        }
        (Vector3 T, Vector3 N, Vector3 B) PathFrame(float s)
        {
            var t = PathTan(s);
            var n = Out(PathAt(s), t);
            return (t, n, Vector3.Cross(t, n));
        }

        // ---- the members of each arm's stretch, their place along the centre line ----
        var tv = Params(shape, p);
        // The section: the ends' own against the belt's along its arms (a tapered tip is thinner);
        // `belt` scales each end's last stretch (or, with no blend, the bridge away from the joins) to the belt's.
        var beltSection = Median(BeltSections(shape, p, Out));
        Vector2 EndSection(Chain chain, float t)
        {
            var c = LineAt(t);
            var tt = LineTan(t);
            var nn = Out(c, tt);
            var bb = Vector3.Cross(tt, nn);
            var us = chain.V.Select(v => Vector3.Dot(p[v] - c, bb)).ToList();
            var hs = chain.V.Select(v => Vector3.Dot(p[v] - c, nn)).ToList();
            return new Vector2(us.Max() - us.Min(), hs.Max() - hs.Min());
        }
        var endB = EndSection(shape.B, total);
        var endA = EndSection(shape.A, 0);
        Vector2 Scale(Vector2 end) => o.Section == "belt"
            ? new Vector2(Math.Clamp(beltSection.X / MathF.Max(1e-5f, end.X), 0.67f, 1.5f), Math.Clamp(beltSection.Y / MathF.Max(1e-5f, end.Y), 0.67f, 1.5f))
            : Vector2.One;
        var kSecB = Scale(endB);
        var kSecA = Scale(endA);
        log($"section: the belt's {Mm(beltSection.X)} x {Mm(beltSection.Y)} mm (across x out), end B's {Mm(endB.X)} x {Mm(endB.Y)}, end A's {Mm(endA.X)} x {Mm(endA.Y)}" +
            (o.Section == "belt" ? $"; scaled to the belt's: B x{F(kSecB.X, "0.00")} x{F(kSecB.Y, "0.00")}, A x{F(kSecA.X, "0.00")} x{F(kSecA.Y, "0.00")}" + (blend > 1e-4f ? " over each arm's blended stretch" : " in the bridge away from the joins") : " (--section ends: the ends' own)"));
        var other = Enumerable.Range(0, p.Length).Where(v => parts.Part[v] != part && full.Adj[v].Count > 0).ToList();
        var openEdge = GarmentRope.Border(full);
        var otherEdge = other.Where(v => openEdge[v]).ToList();
        var maxTuck = 0f;
        var tuckResidual = 0f;
        var bones = rig?.Bones.Count ?? 0;
        int ringCount = 0;
        List<int> chainBFile = [], chainAFile = [];
        List<Vector3[]> rings = [];
        float[] ringS = [];
        Vector3[] moved = (Vector3[])p.Clone();
        var movedCount = 0;
        var largest = 0f;
        float sB = 0, sA = 0;
        List<Vector2> profB = [], profA = [];
        var orderB = new List<int>();
        var orderA = new List<int>();
        var closed = shape.A.Closed;
        if (shape.A.Closed != shape.B.Closed) throw new ArgumentException($"close part {part}: one end is a loop (a tube's end) and the other an open arc (a channel's end): {Describe(shape.B, p)}, {Describe(shape.A, p)}; --trim may make them alike");
        var residual = 0f;
        var maxLift = 0f;
        for (var round = 0; round < 6; round++)
        {
            BuildPath();
            var length = pathS[K - 1];
            sB = blend;
            sA = length - blend;
            // The stretch carried onto the path.
            Array.Copy(p, moved, p.Length);
            movedCount = 0;
            largest = 0;
            if (blend > 1e-4f)
                foreach (var v in shape.Members)
                {
                    float w, s;
                    if (tv[v] >= total - blend) { w = Smooth((tv[v] - (total - blend)) / blend); s = tv[v] - (total - blend); }
                    else if (tv[v] <= blend) { w = Smooth((blend - tv[v]) / blend); s = length - (blend - tv[v]); }
                    else continue;
                    if (w <= 0) continue;
                    var tc = Math.Clamp(tv[v], 0, total);
                    var c = LineAt(tc);
                    var tt = LineTan(tc);
                    var nn = Out(c, tt);
                    var bb = Vector3.Cross(tt, nn);
                    var d = p[v] - c;
                    var (pt, pn, pb) = PathFrame(s);
                    var k2 = Vector2.Lerp(Vector2.One, tv[v] <= blend ? kSecA : kSecB, w);
                    var to = PathAt(s) + Vector3.Dot(d, tt) * pt + k2.Y * Vector3.Dot(d, nn) * pn + k2.X * Vector3.Dot(d, bb) * pb;
                    moved[v] = Vector3.Lerp(p[v], to, w);
                    var by = (moved[v] - p[v]).Length();
                    if (by > 5e-5f) { movedCount++; largest = MathF.Max(largest, by); }
                }
            // The two ends' sections in the path's frame.
            List<Vector2> Profile(Chain chain, float s, out float protrude, out List<int> order, bool atB)
            {
                var (pt, pn, pb) = PathFrame(s);
                var at = PathAt(s);
                order = [.. chain.V];
                var uv = order.Select(v => new Vector2(Vector3.Dot(moved[v] - at, pb), Vector3.Dot(moved[v] - at, pn))).ToList();
                protrude = order.Max(v => Vector3.Dot(moved[v] - at, pt) * (atB ? 1 : -1));
                if (chain.Closed)
                {
                    var area = 0f;
                    for (var j = 0; j < uv.Count; j++) area += uv[j].X * uv[(j + 1) % uv.Count].Y - uv[(j + 1) % uv.Count].X * uv[j].Y;
                    if (area < 0) { order.Reverse(); uv.Reverse(); }
                }
                else if (uv[0].X < uv[^1].X) { order.Reverse(); uv.Reverse(); }
                return uv;
            }
            profB = Profile(shape.B, sB, out var protB, out orderB, true);
            profA = Profile(shape.A, sA, out var protA, out orderA, false);
            var m = Math.Max(profB.Count, profA.Count);
            var pB = profB.Count == m ? profB : Resample(profB, m, closed);
            var pA = profA.Count == m ? profA : Resample(profA, m, closed);
            if (closed)
            {
                // A's start turned to B's.
                var best = 0;
                var bestD = float.MaxValue;
                for (var shift = 0; shift < m; shift++)
                {
                    var dsum = 0f;
                    for (var j = 0; j < m; j++) dsum += (pB[j] - pA[(j + shift) % m]).LengthSquared();
                    if (dsum < bestD) { bestD = dsum; best = shift; }
                }
                if (best != 0)
                {
                    pA = Enumerable.Range(0, m).Select(j => pA[(j + best) % m]).ToList();
                    if (profA.Count == m) { orderA = Enumerable.Range(0, m).Select(j => orderA[(j + best) % m]).ToList(); profA = pA; }
                    else
                    {
                        // A resampled: its own vertices keep their order; the rings' start follows it.
                        var start = 0;
                        var near = float.MaxValue;
                        for (var j = 0; j < profA.Count; j++)
                            if ((profA[j] - pA[0]).LengthSquared() < near) { near = (profA[j] - pA[0]).LengthSquared(); start = j; }
                        orderA = Enumerable.Range(0, profA.Count).Select(j => orderA[(j + start) % profA.Count]).ToList();
                        profA = Enumerable.Range(0, profA.Count).Select(j => profA[(j + start) % profA.Count]).ToList();
                    }
                }
            }
            var first = sB + MathF.Max(protB + 0.4f * shape.Spacing, 0.8f * shape.Spacing);
            var last = sA - MathF.Max(protA + 0.4f * shape.Spacing, 0.8f * shape.Spacing);
            ringCount = last >= first ? Math.Max(1, (int)MathF.Round((last - first) / shape.Spacing) + 1) : 0;
            ringS = new float[ringCount];
            rings = [];
            for (var i = 0; i < ringCount; i++)
            {
                var s = ringCount == 1 ? 0.5f * (first + last) : first + (last - first) * i / (ringCount - 1f);
                ringS[i] = s;
                var k = Smooth((s - sB) / MathF.Max(1e-5f, sA - sB));
                var (_, pn, pb) = PathFrame(s);
                var at = PathAt(s);
                var grow = Vector2.One;
                if (blend <= 1e-4f)
                {
                    var join = MathF.Max(0.02f, 1.5f * shape.Spacing);
                    grow = Vector2.Lerp(Vector2.One, Vector2.Lerp(kSecB, kSecA, k), Smooth(MathF.Min(s - sB, sA - s) / join));
                }
                rings.Add(Enumerable.Range(0, m).Select(j => { var q = Vector2.Lerp(pB[j], pA[j], k) * grow; return at + q.X * pb + q.Y * pn; }).ToArray());
            }

            // ---- clearance: off the skin, over the item's other parts ----
            var deficit = new float[ringCount];
            for (var i = 0; i < ringCount; i++)
            {
                var (pt, pn, pb) = PathFrame(ringS[i]);
                var at = PathAt(ringS[i]);
                var prof = rings[i].Select(q => new Vector2(Vector3.Dot(q - at, pb), Vector3.Dot(q - at, pn))).ToList();
                if (skin != null)
                    foreach (var q in rings[i])
                        deficit[i] = MathF.Max(deficit[i], o.Clear - skin.Signed(q, out _));
                var umin = prof.Min(x => x.X);
                var umax = prof.Max(x => x.X);
                foreach (var v in other)
                {
                    var d = p[v] - at;
                    if (MathF.Abs(Vector3.Dot(d, pt)) > 0.75f * shape.Spacing) continue;
                    var u = Vector3.Dot(d, pb);
                    var h = Vector3.Dot(d, pn);
                    if (u < umin || u > umax || MathF.Abs(h) > 2 * shape.Width) continue;
                    if (Crossing(prof, closed, u, !closed) is not { } limit) continue;
                    deficit[i] = MathF.Max(deficit[i], h - (limit - o.Clear));
                }
            }
            // ---- tuck: where another part's open edge ends just beside the band and behind it (a strip
            // hanging from the belt), the band moved across so the edge stays under it, as the arms hold it ----
            var need = new float[ringCount];
            for (var i = 0; i < ringCount; i++)
            {
                var (pt, pn, pb) = PathFrame(ringS[i]);
                var at = PathAt(ringS[i]);
                var prof = rings[i].Select(q => new Vector2(Vector3.Dot(q - at, pb), Vector3.Dot(q - at, pn))).ToList();
                float umin = prof.Min(x => x.X), umax = prof.Max(x => x.X), outer = prof.Max(x => x.Y), inner = prof.Min(x => x.Y);
                var mid = 0.5f * (umin + umax);
                float? below = null, above = null;
                foreach (var v in otherEdge)
                {
                    var d = p[v] - at;
                    if (MathF.Abs(Vector3.Dot(d, pt)) > 0.75f * shape.Spacing) continue;
                    var h = Vector3.Dot(d, pn);
                    if (h > outer || h < inner - shape.Width) continue;
                    var u = Vector3.Dot(d, pb);
                    if (u < mid) below = below == null ? u : MathF.Max(below.Value, u);
                    else above = above == null ? u : MathF.Min(above.Value, u);
                }
                var reach = 0.6f * shape.Width;
                if (below is { } lo && lo < umin + cover && lo > umin - reach) need[i] = lo - (umin + cover);
                else if (above is { } hi && hi > umax - cover && hi < umax + reach) need[i] = hi - (umax - cover);
            }
            tuckResidual = need.Length > 0 ? need.Max(MathF.Abs) : 0;
            residual = deficit.Length > 0 ? deficit.Max() : 0;
            if ((residual <= 2e-4f && tuckResidual <= 5e-4f) || round == 5) break;
            // Lift the path where it is short: the most within a section's width either side, smoothed.
            var add = new float[K];
            var across = new float[K];
            for (var k = 0; k < K; k++)
                for (var i = 0; i < ringCount; i++)
                {
                    if (MathF.Abs(pathS[k] - ringS[i]) >= shape.Width) continue;
                    if (deficit[i] > 0) add[k] = MathF.Max(add[k], deficit[i] + 2e-4f);
                    if (MathF.Abs(need[i]) > MathF.Abs(across[k])) across[k] = need[i];
                }
            // Eased along the path over a section's width each way (box filters by arc length), so a
            // lift or a tuck is a long gentle swell, never a step.
            add = Ease(add, pathS, shape.Width);
            across = Ease(across, pathS, shape.Width);
            for (var k = 0; k < K; k++)
            {
                lift[k] += add[k];
                maxLift = MathF.Max(maxLift, lift[k]);
                // across (the frame's B) onto the axis
                var (_, _, pb) = PathFrame(pathS[k]);
                var along = Vector3.Dot(pb, shape.Axis);
                if (MathF.Abs(along) > 0.5f) tuck[k] += across[k] / along;
                maxTuck = MathF.Max(maxTuck, MathF.Abs(tuck[k]));
            }
        }
        foreach (var note in notes.Distinct()) log(note);

        // ---- file vertices: the chains', the new ones ----
        int FileOf(int welded) => fileOf.TryGetValue(welded, out var f) ? f : Array.IndexOf(weld, welded);
        chainBFile = orderB.Select(FileOf).ToList();
        chainAFile = orderA.Select(FileOf).ToList();
        var newPositions = rings.SelectMany(r => r).ToList();
        var newFile = new List<int>();
        var appended = 0;
        for (var j = 0; j < newPositions.Count; j++)
            if (j < freed.Count) newFile.Add(freed[j]);
            else newFile.Add(file.Vertices.Count + appended++);
        var unusedFreed = freed.Skip(newPositions.Count).ToList();
        if (unusedFreed.Count > 0) throw new ArgumentException($"close --trim {F(o.Trim)}: it frees {freed.Count} vertices and the bridge needs {newPositions.Count}; a smaller --trim (vertices are never removed: their indices stay)");
        var ids = new List<List<int>> { chainBFile };
        var at0 = 0;
        foreach (var r in rings) { ids.Add(newFile.GetRange(at0, r.Length)); at0 += r.Length; }
        ids.Add(chainAFile);
        var position = new Dictionary<int, Vector3>();
        for (var j = 0; j < newPositions.Count; j++) position[newFile[j]] = newPositions[j];
        Vector3 Pos(int f) => position.TryGetValue(f, out var q) ? q : moved[weld[f]];

        // ---- faces ----
        var faces = new List<int[]>();
        for (var i = 0; i + 1 < ids.Count; i++) faces.AddRange(Strip(ids[i], ids[i + 1], closed, Pos));
        // Winding: the join's edge runs the other way in the end's own face.
        bool Runs(int[] face, int a, int b)
        {
            for (var k = 0; k < face.Length; k++)
                if (face[k] == a && face[(k + 1) % face.Length] == b) return true;
            return false;
        }
        int? Direction(List<int> chain, int a, int b)
        {
            foreach (var f in partFaces)
            {
                var face = file.Faces[f].Select(c => weld[c]).ToArray();
                if (Runs(face, weld[a], weld[b])) return 1;
                if (Runs(face, weld[b], weld[a])) return -1;
            }
            return null;
        }
        var ownB = Direction(chainBFile, chainBFile[0], chainBFile[1]);
        var newB = faces.Any(f => Runs(f, chainBFile[0], chainBFile[1])) ? 1 : faces.Any(f => Runs(f, chainBFile[1], chainBFile[0])) ? -1 : 0;
        var flip = ownB != null && newB != 0 && ownB == newB;
        if (flip) for (var f = 0; f < faces.Count; f++) faces[f] = faces[f].Reverse().ToArray();
        var ownA = Direction(chainAFile, chainAFile[0], chainAFile[1]);
        var newA = faces.Any(f => Runs(f, chainAFile[0], chainAFile[1])) ? 1 : faces.Any(f => Runs(f, chainAFile[1], chainAFile[0])) ? -1 : 0;
        if (ownA != null && newA != 0 && ownA == newA) log("warning: the bridge's faces turn the other way at end A than its own faces do (the section is twisted between the ends)");

        // Gradients: the ends' faces'.
        string GradientAt(List<int> chain)
        {
            var on = chain.Select(c => weld[c]).ToHashSet();
            return partFaces.Where(f => polys[f].Count(on.Contains) >= 2).Select(f => file.FaceGradients[f]).GroupBy(g => g).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
        }
        var gradB = GradientAt(chainBFile);
        var gradA = GradientAt(chainAFile);

        // ---- weights ----
        var weights = new Dictionary<int, (string Bone, float W)[]>();
        if (rig != null)
        {
            float[] Mean(List<int> chain)
            {
                var d = new float[bones];
                foreach (var c in chain)
                    foreach (var (b, x) in rig.W[weld[c]]) d[b] += x / chain.Count;
                return d;
            }
            static int Own(List<int> chain, int j, int m) => chain[m <= 1 ? 0 : (int)MathF.Round(j * (chain.Count - 1f) / (m - 1f))];
            var wB = Mean(chainBFile);
            var wA = Mean(chainAFile);
            var join = MathF.Max(0.02f, blend);
            // A section moves as one (a rope's section does not stretch across): the skin's weights
            // under each section's vertices together, smoothed along the bridge from one end's own
            // weights to the other's, eased into the ends' near the joins.
            var skinW = new float[rings.Count][];
            for (var i = 0; i < rings.Count; i++)
            {
                var f = Smooth((ringS[i] - sB) / MathF.Max(1e-5f, sA - sB));
                skinW[i] = new float[bones];
                if (body != null && skin != null)
                {
                    var (_, pn, _) = PathFrame(ringS[i]);
                    foreach (var q in rings[i])
                    {
                        var hit = GarmentFit.SkinPoint(skin, q, pn, null);
                        var (a, b, c) = skin.Tris[hit.Tri];
                        var share = 1f / rings[i].Length;
                        foreach (var (bone, w) in body.W[a]) skinW[i][bone] += w * hit.U * share;
                        foreach (var (bone, w) in body.W[b]) skinW[i][bone] += w * hit.V * share;
                        foreach (var (bone, w) in body.W[c]) skinW[i][bone] += w * hit.W * share;
                    }
                }
                else
                    for (var bone = 0; bone < bones; bone++) skinW[i][bone] = (1 - f) * wB[bone] + f * wA[bone];
            }
            for (var pass = 0; pass < 2 && rings.Count > 1; pass++)
            {
                var next = new float[rings.Count][];
                for (var i = 0; i < rings.Count; i++)
                {
                    var prevW = i > 0 ? skinW[i - 1] : wB;
                    var nextW = i + 1 < rings.Count ? skinW[i + 1] : wA;
                    next[i] = new float[bones];
                    for (var bone = 0; bone < bones; bone++) next[i][bone] = 0.25f * prevW[bone] + 0.5f * skinW[i][bone] + 0.25f * nextW[bone];
                }
                skinW = next;
            }
            var idx = 0;
            for (var i = 0; i < rings.Count; i++)
            {
                var s = ringS[i];
                var kB = 1 - Smooth((s - sB) / join);
                var kA = 1 - Smooth((sA - s) / join);
                if (kA + kB > 1) { var sum = kA + kB; kA /= sum; kB /= sum; }
                // Near a join each vertex takes the weights of the end's vertex it continues, so the
                // join bends as the end does (no crease in motion).
                for (var j = 0; j < rings[i].Length; j++)
                {
                    var vb = Own(chainBFile, j, rings[i].Length);
                    var va = Own(chainAFile, j, rings[i].Length);
                    var d = new float[bones];
                    for (var bone = 0; bone < bones; bone++) d[bone] = (1 - kA - kB) * skinW[i][bone];
                    foreach (var (bone, w) in rig.W[weld[vb]]) d[bone] += kB * w;
                    foreach (var (bone, w) in rig.W[weld[va]]) d[bone] += kA * w;
                    for (var bone = 0; bone < bones; bone++)
                        if (!rig.Bones[bone].Deform) d[bone] = 0;
                    weights[newFile[idx++]] = GarmentSkin.Thousandths(d, 4).Select(x => (rig.Bones[x.Bone].Name, x.W)).ToArray();
                }
            }
        }

        // ---- the text ----
        var movedFile = new Dictionary<int, Vector3>();
        for (var f = 0; f < file.Vertices.Count; f++)
            if (usedFile[f] && (moved[weld[f]] - p[weld[f]]).LengthSquared() > 2.5e-9f) movedFile[f] = moved[weld[f]];
        var newText = Write(text, file, movedFile, newFile, newPositions, weights, removed, freed, faces, gradB, gradA);

        // ---- after: what the part is now ----
        var after = RigFile.Parse(newText, path);
        var afterMesh = RigMesh.Build(after.Vertices, after.Faces);
        var afterParts = GarmentMesh.Build(after, afterMesh);
        var afterPart = afterParts.Part[afterMesh.Weld[chainBFile[0]]];
        var edges = new Dictionary<(int, int), int>();
        var afterEdges = new List<(int, int)>();
        foreach (var poly in afterMesh.Faces)
        {
            if (afterParts.Part[poly[0]] != afterPart) continue;
            for (var k = 0; k < poly.Length; k++)
            {
                int a = poly[k], b = poly[(k + 1) % poly.Length];
                afterEdges.Add((a, b));
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        }
        var overTwo = edges.Count(e => e.Value > 2);
        var openJoin = 0;
        foreach (var chain in new[] { chainBFile, chainAFile })
            for (var j = 0; j + 1 < chain.Count + (closed ? 1 : 0); j++)
            {
                int a = afterMesh.Weld[chain[j]], b = afterMesh.Weld[chain[(j + 1) % chain.Count]];
                if (edges.GetValueOrDefault(a < b ? (a, b) : (b, a)) < 2) openJoin++;
            }
        var afterShape = Cut.PartShapeOf(afterMesh.P, afterEdges);
        // All the way round by its angle (the report's `ring` also asks for an empty middle, which a
        // flat-backed waist belt can miss by a few mm once the back is there).
        report.After = afterShape.Coverage >= 360 ? "a ring (all the way round)" : afterShape.Kind == "C" ? $"still a C, its gap {Mm(afterShape.Gap)} mm" : $"{F(afterShape.Coverage, "0")} degrees round, not closed";
        var borderLoops = Loops(edges);

        // ---- the numbers ----
        report.Added = newPositions.Count - Math.Min(freed.Count, newPositions.Count);
        report.Reused = Math.Min(freed.Count, newPositions.Count);
        report.Faces = faces.Count;
        report.FacesRemoved = removed.Count;
        report.Moved = movedFile.Count;
        report.Largest = largest;
        report.Length = sA - sB;
        report.Lift = maxLift;
        var stand = new List<float>();
        if (skin != null)
        {
            foreach (var q in newPositions) stand.Add(skin.Signed(q, out _));
            stand.Sort();
            if (stand.Count > 0) { report.StandMedian = stand[stand.Count / 2]; report.StandMost = stand[^1]; report.StandLeast = stand[0]; }
            var belt = shape.Members.Where(v => tv[v] > blend && tv[v] < total - blend).Select(v => skin.Signed(p[v], out _)).OrderBy(x => x).ToList();
            if (belt.Count > 0) report.BeltStandMedian = belt[belt.Count / 2];
        }
        Vector2 Extent(IEnumerable<Vector2> prof) => new(prof.Max(x => x.X) - prof.Min(x => x.X), prof.Max(x => x.Y) - prof.Min(x => x.Y));
        var bridgeSections = new List<Vector2>();
        for (var i = 0; i < rings.Count; i++)
        {
            var (_, pn, pb) = PathFrame(ringS[i]);
            var at = PathAt(ringS[i]);
            bridgeSections.Add(Extent(rings[i].Select(q => new Vector2(Vector3.Dot(q - at, pb), Vector3.Dot(q - at, pn)))));
        }
        report.Section = Median(bridgeSections);
        report.BeltSection = beltSection;
        var ratio = new Vector2(report.Section.X / MathF.Max(1e-6f, report.BeltSection.X), report.Section.Y / MathF.Max(1e-6f, report.BeltSection.Y));

        var lines = new List<string>
        {
            $"bridge: {report.Added} vertices added{(report.Reused > 0 ? $" and {report.Reused} freed by the trim used again" : "")}, {report.Faces} faces ({faces.Count(f => f.Length == 4)} quads, {faces.Count(f => f.Length == 3)} triangles){(removed.Count > 0 ? $"; {removed.Count} faces trimmed off the ends" : "")}; " +
            $"{ringCount} sections of {(rings.Count > 0 ? rings[0].Length : 0)} vertices between the ends' own ({chainBFile.Count} and {chainAFile.Count}), {Mm(report.Length)} mm long along the path",
            $"section {Mm(report.Section.X)} x {Mm(report.Section.Y)} mm (across x out), the belt's {Mm(report.BeltSection.X)} x {Mm(report.BeltSection.Y)} mm: ratio {F(ratio.X, "0.00")} x {F(ratio.Y, "0.00")}",
            blend > 1e-4f
                ? $"blend {Mm(blend)} mm: {movedCount} vertices of the two arms' last stretch re-laid on the closed curve ({movedFile.Count} file vertices), the farthest moved {Mm(largest)} mm"
                : "blend 0: the arms as they were",
        };
        if (skin != null)
            lines.Add($"off the skin: the bridge's vertices median {Mm(report.StandMedian)} mm, most {Mm(report.StandMost)}, least {Mm(report.StandLeast)} (the belt's own median {Mm(report.BeltStandMedian)}); the path's centre {Mm(so1)} mm off at end B, {Mm(so2)} at end A");
        lines.Add(maxLift > 1e-4f ? $"lifted at most {Mm(maxLift)} mm where the skin or the item's other parts came too near (clearance {Mm(o.Clear)} mm)" : $"clearance: nothing nearer than {Mm(o.Clear)} mm, no lift");
        if (maxTuck > 1e-4f) lines.Add($"tuck: moved at most {Mm(maxTuck)} mm along the axis so the open edge of another part ending just beside the band (a strip hanging from it) stays {Mm(cover)} mm under it{(tuckResidual > 5e-4f ? $"; still {Mm(tuckResidual)} mm short" : "")}");
        if (residual > 2e-4f) lines.Add($"warning: still {Mm(residual)} mm short of the clearance somewhere on the bridge (at a join: --blend longer lets the arms move with it)");
        lines.Add($"shape: before {report.Before}; after {report.After}; open edges of the part: {borderLoops} loop(s){(closed ? "" : " (a channel's two lips)")}, joins {(openJoin == 0 ? "welded (no open edge across either end)" : $"OPEN: {openJoin} edges")}, edges in more than two faces: {overTwo}");
        foreach (var line in lines) log(line);
        if (overTwo > 0 || openJoin > 0) throw new InvalidDataException($"close part {part}: the bridge did not weld cleanly ({openJoin} open edges at the joins, {overTwo} edges in more than two faces); nothing written");

        report.StandMedian = stand.Count > 0 ? report.StandMedian : 0;
        report.Json = new JsonObject
        {
            ["mesh"] = path, ["part"] = part, ["added"] = report.Added, ["reused"] = report.Reused, ["faces"] = report.Faces, ["facesTrimmed"] = removed.Count,
            ["lengthMm"] = Math.Round(report.Length * 1000, 1), ["sectionMm"] = new JsonArray(Math.Round(report.Section.X * 1000, 1), Math.Round(report.Section.Y * 1000, 1)),
            ["beltSectionMm"] = new JsonArray(Math.Round(report.BeltSection.X * 1000, 1), Math.Round(report.BeltSection.Y * 1000, 1)),
            ["ratio"] = new JsonArray(Math.Round(ratio.X, 2), Math.Round(ratio.Y, 2)), ["moved"] = movedFile.Count, ["movedMostMm"] = Math.Round(largest * 1000, 1),
            ["liftMm"] = Math.Round(maxLift * 1000, 1), ["tuckMm"] = Math.Round(maxTuck * 1000, 1), ["before"] = report.Before, ["after"] = report.After, ["gapMm"] = Math.Round(report.GapBefore * 1000, 1),
        };
        if (skin != null)
        {
            report.Json["offSkinMm"] = new JsonObject { ["median"] = Math.Round(report.StandMedian * 1000, 1), ["most"] = Math.Round(report.StandMost * 1000, 1), ["least"] = Math.Round(report.StandLeast * 1000, 1), ["beltMedian"] = Math.Round(report.BeltStandMedian * 1000, 1) };
        }
        var result = new InPlaceResult { Text = newText, Vertices = newPositions.Count, Faces = faces.Count, Changed = movedFile.Count, Largest = largest };
        foreach (var q in newPositions) result.At(q);
        result.What = $"close part {part}: {report.Before} -> {report.After}; {report.Added} vertices{(report.Reused > 0 ? $" (and {report.Reused} the trim freed)" : "")} and {faces.Count} faces added{(removed.Count > 0 ? $", {removed.Count} faces trimmed off" : "")}, {Mm(report.Length)} mm of bridge, " +
                      $"{movedFile.Count} vertices of the arms re-laid (the farthest {Mm(largest)} mm); every other vertex, face and line as it was";
        return (result, report);
    }

    // ---- reading the part ----

    private static float Theta(Shape s, Vector3 q)
    {
        var d = q - s.C;
        return MathF.Atan2(Vector3.Dot(d, s.A2), Vector3.Dot(d, s.A1));
    }

    // An angle from the gap's end, in (-gap/2, coverage + gap/2].
    private static float Wrap(float a, float coverage)
    {
        var two = 2 * MathF.PI;
        a = ((a % two) + two) % two;
        var gap = two - coverage;
        return a > coverage + 0.5f * gap ? a - two : a;
    }

    private static string Describe(Chain c, Vector3[] p) =>
        c.V.Count == 0 ? $"a closed or ragged end at ({Cut.Fmt(c.Centre)})" : $"{(c.Closed ? "a loop" : "an arc")} of {c.V.Count} vertices at ({Cut.Fmt(c.Centre)})";

    private static Shape Analyse(Vector3[] p, int[][] polys, List<int> partFaces, RigMesh mesh, int part, string name, bool ends = true)
    {
        var s = new Shape();
        var faceEdges = new List<(int, int)>();
        var count = new Dictionary<(int, int), int>();
        var members = new HashSet<int>();
        foreach (var f in partFaces)
        {
            var poly = polys[f];
            for (var k = 0; k < poly.Length; k++)
            {
                int a = poly[k], b = poly[(k + 1) % poly.Length];
                faceEdges.Add((a, b));
                members.Add(a);
                var key = a < b ? (a, b) : (b, a);
                count[key] = count.GetValueOrDefault(key) + 1;
            }
        }
        s.Members = [.. members.OrderBy(v => v)];
        s.Kind = Cut.PartShapeOf(p, faceEdges);
        var what = s.Kind.Kind switch
        {
            "ring" => "goes all the way round (a closed ring): there is no gap to close",
            "sheet" => "is a sheet (a one-layer piece), not a tube or a channel",
            "run" => "is a run (not round: a C goes at least 240 degrees round its middle)",
            _ => null,
        };
        if (what != null) throw new ArgumentException($"close part {part} of {name}: the part {what}; nothing written");
        if (count.Any(e => e.Value > 2)) throw new ArgumentException($"close part {part} of {name}: {count.Count(e => e.Value > 2)} edges in more than two faces: not one tube or channel");

        // The plane and a circle fitted in it.
        var mean = Vector3.Zero;
        foreach (var v in s.Members) mean += p[v] / s.Members.Count;
        var m = new double[3, 3];
        foreach (var v in s.Members)
        {
            var d = p[v] - mean;
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++) m[i, j] += d[i] * d[j] / s.Members.Count;
        }
        var (values, vectors) = GarmentPlace.Eigen3(m);
        var order = new[] { 0, 1, 2 }.OrderByDescending(k => values[k]).ToArray();
        Vector3 Axis(int k) => Vector3.Normalize(new Vector3((float)vectors[0, order[k]], (float)vectors[1, order[k]], (float)vectors[2, order[k]]));
        s.A1 = Axis(0);
        s.A2 = Axis(1);
        s.Axis = Vector3.Normalize(Vector3.Cross(s.A1, s.A2));
        if (s.Axis.Y < 0) { s.Axis = -s.Axis; s.A2 = -s.A2; }
        // Kasa: x^2 + y^2 + D x + E y + F = 0 by least squares.
        var normal = new double[3, 3];
        var rhs = new double[3];
        foreach (var v in s.Members)
        {
            var d = p[v] - mean;
            double x = Vector3.Dot(d, s.A1), y = Vector3.Dot(d, s.A2);
            var row = new[] { x, y, 1.0 };
            var z = -(x * x + y * y);
            for (var i = 0; i < 3; i++)
            {
                for (var j = 0; j < 3; j++) normal[i, j] += row[i] * row[j];
                rhs[i] += row[i] * z;
            }
        }
        var sol = Solve3(normal, rhs);
        s.C = mean + (float)(-sol[0] / 2) * s.A1 + (float)(-sol[1] / 2) * s.A2;
        // An ellipse (any conic) about that centre: A x^2 + B xy + C y^2 + D x + E y = 1.
        {
            var m5 = new double[5, 5];
            var r5 = new double[5];
            foreach (var v in s.Members)
            {
                var d = p[v] - s.C;
                double x = Vector3.Dot(d, s.A1), y = Vector3.Dot(d, s.A2);
                var row = new[] { x * x, x * y, y * y, x, y };
                for (var i = 0; i < 5; i++)
                {
                    for (var j = 0; j < 5; j++) m5[i, j] += row[i] * row[j];
                    r5[i] += row[i];
                }
            }
            var q = SolveN(m5, r5);
            // An ellipse: B^2 - 4AC < 0 with A, C > 0.
            s.Conic = q != null && q[0] > 0 && q[2] > 0 && q[1] * q[1] - 4 * q[0] * q[2] < 0 ? q : null;
        }
        var radii = s.Members.Select(v => { var d = p[v] - s.C; d -= Vector3.Dot(d, s.Axis) * s.Axis; return d.Length(); }).OrderBy(x => x).ToList();
        s.R = radii[radii.Count / 2];

        // The gap: the widest empty angle between the part's edge samples.
        var angles = new List<float>();
        foreach (var (u, w) in faceEdges)
            for (var t = 0; t < 4; t++) angles.Add(Theta(s, Vector3.Lerp(p[u], p[w], t / 4f)));
        angles.Sort();
        var widest = 0f;
        var after = angles[0];
        for (var k = 0; k < angles.Count; k++)
        {
            var next = k + 1 < angles.Count ? angles[k + 1] : angles[0] + 2 * MathF.PI;
            if (next - angles[k] > widest) { widest = next - angles[k]; after = next; }
        }
        s.Theta0 = after;
        s.Coverage = 2 * MathF.PI - widest;
        s.Prime = new float[p.Length];
        foreach (var v in s.Members) s.Prime[v] = Wrap(Theta(s, p[v]) - s.Theta0, s.Coverage);

        // Edge length and section width.
        var lengths = count.Keys.Select(e => (p[e.Item1] - p[e.Item2]).Length()).OrderBy(x => x).ToList();
        s.Spacing = MathF.Max(lengths[lengths.Count / 2], 1e-4f);
        s.Width = GarmentRope.Radius(p, s.Members, mesh);

        // The centre line: the middle of each slice by angle, away from the tips.
        var min = s.Members.Min(v => s.Prime[v]);
        var max = s.Members.Max(v => s.Prime[v]);
        var hw = MathF.Max(0.5f * s.Width, s.Spacing) / s.R;
        var step = MathF.Max(0.5f * s.Spacing, 0.002f) / s.R;
        var stations = new List<(float Theta, Vector3 P)>();
        var branched = 0;
        for (var th = min + hw; th <= max - hw; th += step)
        {
            var slice = s.Members.Where(v => MathF.Abs(s.Prime[v] - th) < hw).ToList();
            if (slice.Count == 0) continue;
            var c = Vector3.Zero;
            foreach (var v in slice) c += p[v] / slice.Count;
            stations.Add((th, c));
            // A branch: the part cut in two pieces by a slice a few edges wide (a narrower one can
            // cut a slanted section's rings apart).
            var wide = MathF.Max(3 * hw, 2.5f * s.Spacing / s.R);
            var on = s.Members.Where(v => MathF.Abs(s.Prime[v] - th) < wide).ToHashSet();
            slice = [.. on];
            var seen = new HashSet<int>();
            var big = 0;
            foreach (var v in slice)
            {
                if (!seen.Add(v)) continue;
                var stack = new Stack<int>([v]);
                var size = 0;
                while (stack.TryPop(out var x))
                {
                    size++;
                    foreach (var y in mesh.Adj[x])
                        if (on.Contains(y) && seen.Add(y)) stack.Push(y);
                }
                if (size >= Math.Max(3, slice.Count / 4)) big++;
            }
            if (big > 1) branched++;
        }
        if (stations.Count < 4) throw new ArgumentException($"close part {part} of {name}: too short to read its curve ({stations.Count} slices)");
        if (branched > Math.Max(2, stations.Count / 6)) throw new ArgumentException($"close part {part} of {name}: it branches ({branched} slices cut it in two or more pieces): more than two ends; nothing written");
        // Each slice's middle again from a slab square to the curve there (a slice by angle cuts a
        // section slanted to the radius unevenly), never past a tip; no smoothing (it would shrink the
        // curve, and the last stretch to each tip would then point out of it).
        var raw = stations.Select(x => x.P).ToArray();
        var half = MathF.Max(0.5f * s.Width, s.Spacing);
        var kept = new List<(float Theta, Vector3 P)>();
        for (var k = 0; k < raw.Length; k++)
        {
            if (stations[k].Theta - 2 * hw < min || stations[k].Theta + 2 * hw > max) continue;
            var t = Vector3.Normalize(raw[Math.Min(raw.Length - 1, k + 1)] - raw[Math.Max(0, k - 1)]);
            var slab = s.Members.Where(v => MathF.Abs(Vector3.Dot(p[v] - raw[k], t)) < half && (p[v] - raw[k]).Length() < 2 * s.Width).ToList();
            if (slab.Count < 3) continue;
            kept.Add((stations[k].Theta, Middle(p, slab)));
        }
        if (kept.Count < 3) throw new ArgumentException($"close part {part} of {name}: too short to read its curve ({kept.Count} slices away from its tips)");
        stations = kept;
        var pts = stations.Select(x => x.P).ToArray();

        // The ends' open edges.
        var border = new Dictionary<int, List<int>>();
        foreach (var ((u, w), n) in count)
        {
            if (n != 1) continue;
            (border.TryGetValue(u, out var lu) ? lu : border[u] = []).Add(w);
            (border.TryGetValue(w, out var lw) ? lw : border[w] = []).Add(u);
        }
        var zone = (1.2f * s.Width + s.Spacing) / s.R;
        Vector3 TipDir(bool atA) => atA ? Vector3.Normalize(pts[0] - pts[Math.Min(2, pts.Length - 1)]) : Vector3.Normalize(pts[^1] - pts[Math.Max(0, pts.Length - 3)]);
        // Before a trim the ends may be capped or ragged: their tips are then the middle of the last slice.
        Chain End(bool atA)
        {
            try { return EndChain(p, s, border, atA ? v => s.Prime[v] <= min + zone : v => s.Prime[v] >= max - zone, TipDir(atA), atA, part, name); }
            catch (ArgumentException) when (!ends)
            {
                var tip = s.Members.Where(v => atA ? s.Prime[v] <= min + hw : s.Prime[v] >= max - hw).ToList();
                return new Chain { Centre = Middle(p, tip) };
            }
        }
        s.A = End(true);
        s.B = End(false);

        // The centre line from tip A to tip B.
        var thA = MathF.Min(Wrap(Theta(s, s.A.Centre) - s.Theta0, s.Coverage), stations[0].Theta - 1e-4f);
        var thB = MathF.Max(Wrap(Theta(s, s.B.Centre) - s.Theta0, s.Coverage), stations[^1].Theta + 1e-4f);
        s.Line = [s.A.Centre, .. pts, s.B.Centre];
        s.LineTheta = [thA, .. stations.Select(x => x.Theta), thB];
        s.LineT = [0];
        for (var k = 1; k < s.Line.Count; k++) s.LineT.Add(s.LineT[^1] + (s.Line[k] - s.Line[k - 1]).Length());
        s.Total = s.LineT[^1];
        return s;
    }

    private static Chain EndChain(Vector3[] p, Shape s, Dictionary<int, List<int>> border, Func<int, bool> inZone, Vector3 tip, bool atA, int part, string name)
    {
        var which = atA ? "A" : "B";
        var zone = border.Keys.Where(inZone).ToHashSet();
        if (zone.Count == 0)
            throw new ArgumentException($"close part {part} of {name}: end {which} has no open edge (a capped or closed end): --trim <m> cuts it back to open it; nothing written");
        // The pieces of the open edges within reach of the tip.
        var seen = new HashSet<int>();
        var pieces = new List<List<int>>();
        foreach (var v in zone.OrderBy(v => atA ? s.Prime[v] : -s.Prime[v]))
        {
            if (!seen.Add(v)) continue;
            var piece = new List<int> { v };
            var stack = new Stack<int>([v]);
            while (stack.TryPop(out var x))
                foreach (var y in border[x])
                    if (zone.Contains(y) && seen.Add(y)) { piece.Add(y); stack.Push(y); }
            pieces.Add(piece);
        }
        // A tube's end: a whole loop of open edges within the zone, nearest the tip.
        foreach (var piece in pieces)
            if (piece.Count >= 3 && piece.All(v => border[v].Count == 2 && border[v].All(zone.Contains)))
            {
                var loop = Walk(piece[0], border, zone, closed: true);
                if (loop.Count == piece.Count) return new Chain { V = loop, Closed = true, Centre = Middle(p, loop) };
            }
        // A channel's end: the run of the open edge that goes across the part (not along it, as its lips do).
        var tipMost = pieces[0];
        if (tipMost.Any(v => border[v].Count(zone.Contains) > 2))
            throw new ArgumentException($"close part {part} of {name}: end {which}'s open edge branches (a ragged end): --trim <m> cuts it back; nothing written");
        var start = tipMost.FirstOrDefault(v => border[v].Count(zone.Contains) <= 1, tipMost[0]);
        var path = Walk(start, border, zone, closed: false);
        // From the vertex farthest out toward the gap, each way along the open edge while it does not
        // turn back along the part (the lips run back from the tip, the end goes across it).
        var tipAt = 0;
        for (var k = 1; k < path.Count; k++)
            if (Vector3.Dot(p[path[k]], tip) > Vector3.Dot(p[path[tipAt]], tip)) tipAt = k;
        bool Back(int from, int to)
        {
            var e = p[to] - p[from];
            var l = e.Length();
            return l > 1e-7f && Vector3.Dot(e / l, -tip) >= 0.75f;
        }
        int bestFrom = tipAt, bestTo = tipAt;
        while (bestFrom > 0 && !Back(path[bestFrom], path[bestFrom - 1])) bestFrom--;
        while (bestTo + 1 < path.Count && !Back(path[bestTo], path[bestTo + 1])) bestTo++;
        var bestLength = 0f;
        for (var k = bestFrom; k < bestTo; k++) bestLength += (p[path[k + 1]] - p[path[k]]).Length();
        if (bestTo == bestFrom || bestLength < 0.3f * s.Width)
            throw new ArgumentException($"close part {part} of {name}: end {which} has no clean open edge across the part ({F(bestLength * 1000, "0.#")} mm across, the section is {F(s.Width * 1000, "0.#")} mm): a ragged or capped end; --trim <m> cuts it back; nothing written");
        var arc = path.GetRange(bestFrom, bestTo - bestFrom + 1);
        return new Chain { V = arc, Closed = false, Centre = Middle(p, arc) };
    }

    private static List<int> Walk(int start, Dictionary<int, List<int>> border, HashSet<int> zone, bool closed)
    {
        var path = new List<int> { start };
        var prev = -1;
        var at = start;
        while (true)
        {
            var next = border[at].Where(y => y != prev && zone.Contains(y) && (y == start ? closed && path.Count > 2 : !path.Contains(y))).FirstOrDefault(-1);
            if (next < 0 || next == start) break;
            path.Add(next);
            prev = at;
            at = next;
        }
        return path;
    }

    private static Vector3 Middle(Vector3[] p, List<int> vs)
    {
        var c = Vector3.Zero;
        foreach (var v in vs) c += p[v] / vs.Count;
        return c;
    }

    // Each member's place along the centre line (metres from tip A), by its angle.
    private static float[] Params(Shape s, Vector3[] p)
    {
        var t = new float[p.Length];
        foreach (var v in s.Members) t[v] = Interp(s.LineTheta, s.LineT, s.Prime[v]);
        return t;
    }

    private static float Interp(List<float> xs, List<float> ys, float x)
    {
        var n = xs.Count;
        if (x <= xs[0]) return ys[0] + (x - xs[0]) * (ys[1] - ys[0]) / MathF.Max(1e-9f, xs[1] - xs[0]);
        if (x >= xs[n - 1]) return ys[n - 1] + (x - xs[n - 1]) * (ys[n - 1] - ys[n - 2]) / MathF.Max(1e-9f, xs[n - 1] - xs[n - 2]);
        var k = xs.BinarySearch(x);
        if (k >= 0) return ys[k];
        k = ~k;
        var f = (x - xs[k - 1]) / MathF.Max(1e-9f, xs[k] - xs[k - 1]);
        return ys[k - 1] + f * (ys[k] - ys[k - 1]);
    }

    private static Vector3 Lerp(IReadOnlyList<float> ts, IReadOnlyList<Vector3> ps, float t)
    {
        var n = ts.Count;
        if (t <= ts[0]) return ps[0];
        if (t >= ts[n - 1]) return ps[n - 1];
        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            var mid = (lo + hi) / 2;
            if (ts[mid] <= t) lo = mid; else hi = mid;
        }
        var f = (t - ts[lo]) / MathF.Max(1e-9f, ts[hi] - ts[lo]);
        return Vector3.Lerp(ps[lo], ps[hi], f);
    }

    private static double[]? SolveN(double[,] a, double[] b)
    {
        var n = b.Length;
        var m = new double[n, n + 1];
        for (var i = 0; i < n; i++) { for (var j = 0; j < n; j++) m[i, j] = a[i, j]; m[i, n] = b[i]; }
        for (var c = 0; c < n; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
            for (var j = 0; j <= n; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
            if (Math.Abs(m[c, c]) < 1e-18) return null;
            for (var r = 0; r < n; r++)
            {
                if (r == c) continue;
                var f = m[r, c] / m[c, c];
                for (var j = c; j <= n; j++) m[r, j] -= f * m[c, j];
            }
        }
        return Enumerable.Range(0, n).Select(i => m[i, n] / m[i, i]).ToArray();
    }

    private static double[] Solve3(double[,] a, double[] b)
    {
        var m = new double[3, 4];
        for (var i = 0; i < 3; i++) { for (var j = 0; j < 3; j++) m[i, j] = a[i, j]; m[i, 3] = b[i]; }
        for (var c = 0; c < 3; c++)
        {
            var pivot = c;
            for (var r = c + 1; r < 3; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
            for (var j = 0; j < 4; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
            if (Math.Abs(m[c, c]) < 1e-18) return [0, 0, 0];
            for (var r = 0; r < 3; r++)
            {
                if (r == c) continue;
                var f = m[r, c] / m[c, c];
                for (var j = c; j < 4; j++) m[r, j] -= f * m[c, j];
            }
        }
        return [m[0, 3] / m[0, 0], m[1, 3] / m[1, 1], m[2, 3] / m[2, 2]];
    }

    // ---- sections ----

    // A profile resampled to `m` points evenly by its length (an open one keeps both ends).
    private static List<Vector2> Resample(List<Vector2> pts, int m, bool closed)
    {
        var list = closed ? [.. pts, pts[0]] : pts;
        var cum = new List<float> { 0 };
        for (var k = 1; k < list.Count; k++) cum.Add(cum[^1] + (list[k] - list[k - 1]).Length());
        var total = cum[^1];
        var result = new List<Vector2>();
        for (var j = 0; j < m; j++)
        {
            var at = closed ? total * j / m : total * j / MathF.Max(1, m - 1);
            var k = 1;
            while (k < cum.Count - 1 && cum[k] < at) k++;
            var f = (at - cum[k - 1]) / MathF.Max(1e-9f, cum[k] - cum[k - 1]);
            result.Add(Vector2.Lerp(list[k - 1], list[k], Math.Clamp(f, 0, 1)));
        }
        return result;
    }

    // The profile's height (out) where it crosses `u`: the outermost (a channel: its outer face) or the innermost (a tube: its inner face).
    private static float? Crossing(List<Vector2> prof, bool closed, float u, bool outer)
    {
        float? best = null;
        var n = prof.Count;
        for (var j = 0; j < (closed ? n : n - 1); j++)
        {
            Vector2 a = prof[j], b = prof[(j + 1) % n];
            if ((u < MathF.Min(a.X, b.X)) || (u > MathF.Max(a.X, b.X))) continue;
            var f = MathF.Abs(b.X - a.X) < 1e-9f ? 0.5f : (u - a.X) / (b.X - a.X);
            var h = a.Y + f * (b.Y - a.Y);
            if (best == null || (outer ? h > best : h < best)) best = h;
        }
        return best;
    }

    // Faces between two sections: quads where their counts match, else a zipper of triangles by their length.
    private static List<int[]> Strip(List<int> x, List<int> y, bool closed, Func<int, Vector3> pos)
    {
        var faces = new List<int[]>();
        if (x.Count == y.Count)
        {
            for (var j = 0; j < (closed ? x.Count : x.Count - 1); j++)
            {
                var k = (j + 1) % x.Count;
                faces.Add([x[j], x[k], y[k], y[j]]);
            }
            return faces;
        }
        List<int> X = closed ? [.. x, x[0]] : x, Y = closed ? [.. y, y[0]] : y;
        float[] Params(List<int> ids)
        {
            var cum = new float[ids.Count];
            for (var k = 1; k < ids.Count; k++) cum[k] = cum[k - 1] + (pos(ids[k]) - pos(ids[k - 1])).Length();
            for (var k = 0; k < ids.Count; k++) cum[k] /= MathF.Max(1e-9f, cum[^1]);
            return cum;
        }
        var px = Params(X);
        var py = Params(Y);
        int i = 0, j2 = 0;
        while (i < X.Count - 1 || j2 < Y.Count - 1)
        {
            var advanceX = j2 >= Y.Count - 1 || (i < X.Count - 1 && px[i + 1] <= py[j2 + 1]);
            if (advanceX) { faces.Add([X[i], X[i + 1], Y[j2]]); i++; }
            else { faces.Add([X[i], Y[j2 + 1], Y[j2]]); j2++; }
        }
        return faces;
    }

    private static float[] Ease(float[] values, float[] at, float half)
    {
        var x = values;
        for (var pass = 0; pass < 2; pass++)
        {
            var next = new float[x.Length];
            int lo = 0, hi = 0;
            var sum = 0f;
            for (var k = 0; k < x.Length; k++)
            {
                while (hi < x.Length && at[hi] <= at[k] + half) sum += x[hi++];
                while (at[lo] < at[k] - half) sum -= x[lo++];
                next[k] = sum / (hi - lo);
            }
            x = next;
        }
        return x;
    }

    private static Vector2 Median(List<Vector2> list) =>
        list.Count == 0 ? Vector2.Zero : new Vector2(list.Select(v => v.X).OrderBy(v => v).ElementAt(list.Count / 2), list.Select(v => v.Y).OrderBy(v => v).ElementAt(list.Count / 2));

    // The belt's own section along its arms: each slice's extent across and out.
    private static List<Vector2> BeltSections(Shape s, Vector3[] p, Func<Vector3, Vector3, Vector3> outOf)
    {
        var list = new List<Vector2>();
        for (var k = 2; k + 2 < s.Line.Count; k += 2)
        {
            // A slab across the part at this point of its centre line, a ring of edges thick.
            var t = Vector3.Normalize(s.Line[k + 1] - s.Line[k - 1]);
            var at = s.Line[k];
            var slice = s.Members.Where(v => MathF.Abs(Vector3.Dot(p[v] - at, t)) < 0.6f * s.Spacing && (p[v] - at).Length() < 1.5f * s.Width).ToList();
            if (slice.Count < 3) continue;
            var n = outOf(s.Line[k], t);
            var b = Vector3.Cross(t, n);
            var us = slice.Select(v => Vector3.Dot(p[v] - s.Line[k], b)).ToList();
            var hs = slice.Select(v => Vector3.Dot(p[v] - s.Line[k], n)).ToList();
            list.Add(new Vector2(us.Max() - us.Min(), hs.Max() - hs.Min()));
        }
        return list;
    }

    private static int Loops(Dictionary<(int, int), int> edges)
    {
        var adj = new Dictionary<int, List<int>>();
        foreach (var ((a, b), n) in edges)
        {
            if (n != 1) continue;
            (adj.TryGetValue(a, out var la) ? la : adj[a] = []).Add(b);
            (adj.TryGetValue(b, out var lb) ? lb : adj[b] = []).Add(a);
        }
        var seen = new HashSet<int>();
        var loops = 0;
        foreach (var v in adj.Keys)
        {
            if (!seen.Add(v)) continue;
            loops++;
            var stack = new Stack<int>([v]);
            while (stack.TryPop(out var x))
                foreach (var y in adj[x])
                    if (seen.Add(y)) stack.Push(y);
        }
        return loops;
    }

    // ---- writing ----

    private static string Write(string text, RigFile file, Dictionary<int, Vector3> movedFile, List<int> newFile, List<Vector3> newPositions,
        Dictionary<int, (string Bone, float W)[]> weights, HashSet<int> removedFaces, List<int> freed, List<int[]> faces, string gradB, string gradA)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var spans = RigMath.TopLevelSpans(text);
        var edits = new List<(int Start, int End, string With)>();
        string Coord(Vector3 q) => $"{RigMath.Num(q.X, 4)} {RigMath.Num(q.Y, 4)} {RigMath.Num(q.Z, 4)}";
        string VertexLine(string indent, Vector3 q, (string Bone, float W)[]? w) =>
            indent + "v " + Coord(q) + (w is { Length: > 0 } ? " { " + string.Join("; ", w.Select(x => $"w {RigMath.KdlString(x.Bone)} {RigMath.Num(x.W, RigMath.WeightDecimals)}")) + " }" : "");
        var positionOf = new Dictionary<int, Vector3>();
        for (var j = 0; j < newFile.Count; j++) positionOf[newFile[j]] = newPositions[j];
        var freedSet = freed.ToHashSet();

        // Lines of a block: (start, end of the line's text, the trimmed text).
        IEnumerable<(int Start, int End, string Line)> Lines(string node)
        {
            var span = spans.FirstOrDefault(x => x.Name == node);
            if (span.Name != node) yield break;
            var at = text.IndexOf('\n', span.Start) + 1;
            while (at > 0 && at < span.End)
            {
                var stop = text.IndexOf('\n', at);
                if (stop < 0 || stop > span.End) stop = span.End;
                var line = text[at..stop].TrimEnd('\r');
                yield return (at, at + line.Length, line);
                at = stop + 1;
            }
        }
        int Closing(string node)
        {
            var span = spans.First(x => x.Name == node);
            var brace = text.LastIndexOf('}', span.End - 1);
            return text.LastIndexOf('\n', brace) + 1;
        }

        var v = -1;
        var indent = "    ";
        foreach (var (start, end, line) in Lines("vertices"))
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("v ", StringComparison.Ordinal)) continue;
            v++;
            indent = line[..(line.Length - trimmed.Length)];
            if (positionOf.TryGetValue(v, out var q))
            {
                edits.Add((start, end, VertexLine(indent, q, weights.GetValueOrDefault(v))));
                continue;
            }
            if (!movedFile.TryGetValue(v, out var to)) continue;
            var words = trimmed.Split([' ', '\t'], 5, StringSplitOptions.RemoveEmptyEntries);
            edits.Add((start, end, indent + "v " + Coord(to) + (words.Length > 4 ? " " + words[4] : "")));
        }
        var tail = new StringBuilder();
        for (var j = 0; j < newFile.Count; j++)
            if (newFile[j] >= file.Vertices.Count) tail.Append(VertexLine(indent, newPositions[j], weights.GetValueOrDefault(newFile[j]))).Append(nl);
        if (tail.Length > 0) { var at = Closing("vertices"); edits.Add((at, at, tail.ToString())); }

        var f = -1;
        var faceIndent = "    ";
        foreach (var (start, end, line) in Lines("faces"))
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("f ", StringComparison.Ordinal)) continue;
            f++;
            faceIndent = line[..(line.Length - trimmed.Length)];
            if (removedFaces.Contains(f)) edits.Add((start, text.IndexOf('\n', end) is var n and >= 0 ? n + 1 : end, ""));
        }
        string Quote(string g) => g.Length == 0 ? "" : " gradient=" + (g.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_') ? $"\"{g}\"" : g);
        var faceText = new StringBuilder();
        // The faces from end B's half use its gradient, from end A's half A's.
        var half = faces.Count / 2;
        for (var k = 0; k < faces.Count; k++)
            faceText.Append(faceIndent).Append("f ").Append(string.Join(' ', faces[k])).Append(Quote(k < half ? gradB : gradA)).Append(nl);
        var faceAt = Closing("faces");
        edits.Add((faceAt, faceAt, faceText.ToString()));

        if (freedSet.Count > 0)
            foreach (var (start, end, line) in Lines("edges"))
            {
                var words = line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (words.Skip(1).Any(w => int.TryParse(w, out var x) && freedSet.Contains(x)))
                    edits.Add((start, text.IndexOf('\n', end) is var n and >= 0 ? n + 1 : end, ""));
            }

        var sb = new StringBuilder(text.Length + tail.Length + faceText.Length);
        var cursor = 0;
        foreach (var (start, end, with) in edits.OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            sb.Append(text, cursor, start - cursor).Append(with);
            cursor = end;
        }
        return sb.Append(text, cursor, text.Length - cursor).ToString();
    }
}
