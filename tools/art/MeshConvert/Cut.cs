//
//  --cut: faces deleted at conversion (glb and fbx). A small item made from one picture comes back
//  watertight: its openings closed by a fan of triangles (a wrist wrap's narrow end, a foot wrap's
//  ankle, sunk into the tube as a funnel), and with junk such as a cone standing on a band. An
//  item is worn on a body, so its openings must be open:
//
//    --cut "<what> ...; <what> ...; ..."      --cut @<file>   (a rule a line, // comments)
//
//  A rule has no gradient; its words are --paint's (sphere, box, above, below, part, whole,
//  colour, mirror, all: a face must pass every one) and three of its own:
//
//    caps      the faces of every cap found: a fan of triangles about one vertex, or one polygon
//              of 5 corners or more, whose rim would be an open loop once it is gone and whose
//              neighbours beyond the rim are walls (a tube's end: their normals across the rim's
//              axis), domed at most a hemisphere out or sunk any depth in (a funnel). With a
//              shape or `part`, the caps whose centre (`at` in the report) is inside it / on that
//              part, each whole.
//    spikes    the faces of every spike: a fan standing on a surface (its neighbours face along
//              its axis) whose tip is more than twice its rim's radius high. With shapes as caps.
//    webs      the faces of every web: a small piece of surface joined to the rest of its part only
//              at points, or along edges two other faces already share (a fin), never by an
//              ordinary edge: a fan hung in the gap between two sheets, the "dark inside" a
//              picture painted, built as faces (under a poncho's arms). Listed with its place, its
//              size, how it is joined and the --cut line that takes it alone; never cut unless asked.
//              With shapes as caps (those whose centre is in it, each whole).
//    lip       the faces of every turned-in lip: from an open loop whose faces look toward its axis
//              (the surface turned back in at a fold, a hood's opening hemmed inward), the faces
//              joined to the loop that keep looking toward the axis, out to the fold where the
//              surface turns to look away from it (the outer wall), within LipReach loop radii.
//              Found on the loops as the model is and on those a `caps` rule opens (a lip behind a
//              cap: the hood's face opening): listed with its loop, depth and the --cut line that
//              takes it; never cut unless asked. With shapes as caps (those whose loop's centre is
//              in it). In a rule after `caps`, it reads the model as the earlier rules left it.
//    hole      the rule means to open a hole in a surface: no warning for it.
//
//  The cut runs on the welded model turned by --front and --view and placed as it would be
//  without the cut (by --kind and --height): the numbers of a rule are those of a run without
//  --cut (its `cut.before` lists: openings, caps, spikes, parts). After the cut the model is
//  placed again, so --height is the cut item's height, and --paint's numbers are those of the
//  report's parts list, as ever (the model as written). The cut comes before the colours and the
//  palette, so what it deletes takes no part in the match; a `colour` word reads the colour
//  clusters of the uncut model (a run without --cut prints them as `cluster #...`).
//
//  Every cut is checked: a loop the cut leaves that is not an opening of the item (its
//  neighbours face along its axis: a hole in a surface), or a vertex where the cut leaves faces
//  meeting at a corner, is warned about, with the rules that cut there; `hole` says it is meant.
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert;

public sealed class CutRule
{
    public string Text = "";
    public PaintRule What = new();
    public bool All, Caps, Spikes, Webs, Lips, Hole;
}

// A turned-in lip: the faces between an open loop (its free edge) and the fold where the surface
// turns back to the outer wall (Cut.Lips).
public sealed class MeshLip
{
    public MeshLoop Loop = new();
    public List<int> Faces = [];
    public int Part;
    public float DepthMin, DepthMax;         // along the loop's axis, from the loop's plane (metres)
    public float FoldShare;                  // of the lip's edges away from the loop, the share where the surface stops looking toward the axis (not the reach)
    public bool BehindCap;                   // found on a loop a cap closes
    public string Cut = "";
}

// A loop of boundary edges: the rim of an opening (a tube's end) or a hole in a surface.
public sealed class MeshLoop
{
    public List<int> Vertices = [];
    public Vector3 Centre, Normal;           // the normal points out of the opening (the walls behind it)
    public Vector3 Lo, Hi;                   // its extent
    public float Radius, Length, Facing;    // Facing: how much its faces look along its axis, 0..1
    public bool Opening => Facing <= Cut.OpeningFacing && Vertices.Count > Cut.GapEdges;
    public string Kind => Vertices.Count <= Cut.GapEdges ? "gap" : Opening ? "opening" : "hole";
}

// A cap or a spike: a fan of triangles about an apex vertex (or one polygon, apex -1).
// A web: a piece of surface (faces joined by edges of two faces) joined to the rest of its part
// only at points or along edges of more than two faces (Cut.Webs).
public sealed class MeshWeb
{
    public List<int> Faces = [];
    public Vector3 Centre, Lo, Hi;
    public int Part, PartFaces;              // its part and that part's faces
    public List<Vector3> Points = [];        // where it touches the rest at a point (no shared edge)
    public int FinEdges;                     // edges it shares with two faces of the rest
    public float Span;                       // the most distance between the places it is joined at
    public string Cut = "";                  // the --cut line that takes it alone (with its mirror twin when it has one)
    public int Twin = -1;                    // its mirror twin's index in the list
}

public sealed class MeshFan
{
    public string Kind = "";                // cap | spike
    public int Apex = -1;
    public List<int> Faces = [];
    public List<int> Rim = [];
    public bool Closed;                     // a whole fan; false: the apex lies on an open edge
    public Vector3 Centre, Normal, Tip;
    public float Radius, Height, Facing;    // Height: the apex along Normal (below 0: sunk in)
    public int Part;
}

public static class Cut
{
    public const string Usage = "--cut \"caps | spikes | webs | lip | <--paint's words> [hole]; ...\" | --cut @<file>";
    // A lip's faces look toward the loop's axis (their normal against the radial direction) by more than this.
    public const float LipFacing = 0.15f;
    // A lip reaches at most this many of its loop's radii from the loop's centre.
    public const float LipReach = 2f;
    // Of the ring of faces on the loop, at least this share look toward the axis; of the lip's
    // edges away from the loop, at least this share meet faces that no longer look toward it (the
    // fold), not faces cut off by the reach.
    public const float LipRing = 0.67f, LipFold = 0.5f;
    // A loop is an opening when its faces look across its axis: the mean |n . axis| at most this.
    public const float OpeningFacing = 0.7f;
    // A fan of fewer triangles is a pole of a surface (a quad mesh has them with 5 to 7), not a cap.
    public const int MinFan = 8;
    // A loop of this many edges or fewer is a face missing from a surface (a gap), not an opening.
    public const int GapEdges = 4;
    // A web is at most this share of its part's faces (the rest of the part is the cloth it hangs on).
    public const float WebShare = 0.25f;
    // A polygon of this many corners or more closing a tube is a cap.
    public const int MinCapPolygon = 5;
    // A cap domes out at most a hemisphere (its tip within its radius); a spike stands over twice it.
    public const float CapDome = 1f, SpikeRatio = 2f;

    public static List<CutRule> Parse(string text)
    {
        var rules = new List<CutRule>();
        foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var words = part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var rule = new CutRule { Text = string.Join(' ', words) };
            rule.All = Paint.ParseWhat(words, 0, rule.What, "--cut", part, word =>
            {
                switch (word)
                {
                    case "caps": rule.Caps = true; return true;
                    case "spikes": rule.Spikes = true; return true;
                    case "webs": rule.Webs = true; return true;
                    case "lip": rule.Lips = true; return true;
                    case "hole": rule.Hole = true; return true;
                    default: return false;
                }
            });
            var w = rule.What;
            if (!rule.All && !rule.Caps && !rule.Spikes && !rule.Webs && !rule.Lips && w.Shapes.Count == 0 && w.Part == null && w.Colours.Count == 0)
                throw new ArgumentException($"--cut `{part}`: say which faces (caps, spikes, webs, lip, sphere, box, above, below, part, colour) or `all`");
            if ((rule.Caps || rule.Spikes || rule.Webs || rule.Lips) && (w.Colours.Count > 0 || w.Whole))
                throw new ArgumentException($"--cut `{part}`: caps, spikes, webs and lips go whole, picked by their centre: no colour or whole with them");
            rules.Add(rule);
        }
        if (rules.Count == 0) throw new ArgumentException($"--cut: no rule in `{text}` ({Usage})");
        return rules;
    }

    // ---- what the model has ----

    // Edge -> the faces on it (in `keep`, when given).
    private static Dictionary<(int, int), List<int>> EdgeFaces(PolyMesh mesh, bool[]? keep = null)
    {
        var map = new Dictionary<(int, int), List<int>>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            if (keep != null && !keep[f]) continue;
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % n);
                var key = a < b ? (a, b) : (b, a);
                if (!map.TryGetValue(key, out var list)) map[key] = list = [];
                list.Add(f);
            }
        }
        return map;
    }

    private static Vector3 FaceNormal(PolyMesh mesh, IReadOnlyList<Vector3> p, int f)
    {
        var n = mesh.Size(f);
        var a = p[mesh.V(f, 0)];
        var sum = Vector3.Zero;
        for (var k = 1; k + 1 < n; k++) sum += Vector3.Cross(p[mesh.V(f, k)] - a, p[mesh.V(f, k + 1)] - a);
        return sum;     // twice the area along the normal
    }

    // How much the surface around a rim looks along its axis, 0..1: the mean |n . axis| of the
    // faces joined to `seeds` (through shared edges, not into `skip`) whose centre lies within
    // Reach rim radii of the rim's centre, by area. A tube's wall looks across its axis (near 0),
    // a sheet around a hole along it (near 1); a thin lip at the very rim weighs little.
    public const float Reach = 2f;

    private static float Facing(PolyMesh mesh, IReadOnlyList<Vector3> p, Dictionary<(int, int), List<int>> edges, IEnumerable<int> seeds, Vector3 axis,
        Vector3 centre, float radius, HashSet<int>? skip = null, bool[]? keep = null)
    {
        var reach = Reach * radius;
        var seen = new HashSet<int>();
        var stack = new Stack<int>();
        foreach (var f in seeds)
            if ((skip == null || !skip.Contains(f)) && seen.Add(f)) stack.Push(f);
        double sum = 0, weight = 0;
        while (stack.Count > 0)
        {
            var f = stack.Pop();
            var n = FaceNormal(mesh, p, f);
            var area = n.Length();
            if (area > 0)
            {
                sum += area * MathF.Abs(Vector3.Dot(n / area, axis));
                weight += area;
            }
            for (int k = 0, size = mesh.Size(f); k < size; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % size);
                foreach (var g in edges[a < b ? (a, b) : (b, a)])
                    if ((skip == null || !skip.Contains(g)) && (keep == null || keep[g]) && !seen.Contains(g) &&
                        Vector3.Distance(Paint.Centre(mesh, p, g), centre) <= reach && seen.Add(g))
                        stack.Push(g);
            }
        }
        return weight > 0 ? (float)(sum / weight) : 0;
    }

    private static Vector3 Unit(Vector3 v) => v.LengthSquared() > 1e-30f ? Vector3.Normalize(v) : Vector3.UnitY;

    // The loops of open edges (of the faces in `keep`), each walked the way its faces wind, with
    // the vertices where more than two open edges meet (`corners`: faces touching at a point).
    public static List<MeshLoop> Loops(PolyMesh mesh, IReadOnlyList<Vector3> p, bool[]? keep, out List<int> corners,
        Dictionary<(int, int), List<int>>? edges = null)
    {
        edges ??= EdgeFaces(mesh, keep);
        // A face walks a -> b over an open edge: the loop goes b -> a.
        var next = new Dictionary<int, List<(int To, int Face)>>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            if (keep != null && !keep[f]) continue;
            var n = mesh.Size(f);
            for (var k = 0; k < n; k++)
            {
                int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % n);
                if (edges[a < b ? (a, b) : (b, a)].Count != 1) continue;
                if (!next.TryGetValue(b, out var list)) next[b] = list = [];
                list.Add((a, f));
            }
        }
        corners = next.Where(kv => kv.Value.Count > 1).Select(kv => kv.Key).Order().ToList();
        var loops = new List<MeshLoop>();
        var used = new HashSet<(int, int)>();
        foreach (var start in next.Keys.Order())
            foreach (var (to0, _) in next[start])
            {
                if (used.Contains((start, to0))) continue;
                var loop = new MeshLoop();
                var faces = new List<int>();
                var at = start;
                var to = to0;
                while (used.Add((at, to)))
                {
                    loop.Vertices.Add(at);
                    faces.Add(next[at].First(e => e.To == to).Face);
                    at = to;
                    if (!next.TryGetValue(at, out var outs)) break;
                    var free = outs.Where(e => !used.Contains((at, e.To))).ToList();
                    if (free.Count == 0) break;
                    to = free[0].To;
                }
                Measure(mesh, p, loop, faces, edges, keep);
                loops.Add(loop);
            }
        return loops.OrderByDescending(l => l.Vertices.Count).ThenBy(l => l.Vertices[0]).ToList();
    }

    private static void Measure(PolyMesh mesh, IReadOnlyList<Vector3> p, MeshLoop loop, List<int> faces, Dictionary<(int, int), List<int>> edges, bool[]? keep)
    {
        var v = loop.Vertices;
        var centre = Vector3.Zero;
        foreach (var i in v) centre += p[i];
        centre /= v.Count;
        var newell = Geometry.Newell(v.Select(i => p[i]).ToList());
        var normal = Unit(newell);
        // Out of the opening: the faces along it lie behind.
        var behind = Vector3.Zero;
        foreach (var f in faces.Distinct()) behind += Paint.Centre(mesh, p, f) - centre;
        if (Vector3.Dot(behind, normal) > 0) normal = -normal;
        float radius = 0, length = 0;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var i in v) (lo, hi) = (Vector3.Min(lo, p[i]), Vector3.Max(hi, p[i]));
        loop.Lo = lo;
        loop.Hi = hi;
        for (var k = 0; k < v.Count; k++)
        {
            radius += Vector3.Distance(p[v[k]], centre);
            length += Vector3.Distance(p[v[k]], p[v[(k + 1) % v.Count]]);
        }
        loop.Centre = centre;
        loop.Normal = normal;
        loop.Radius = radius / v.Count;
        loop.Length = length;
        loop.Facing = Facing(mesh, p, edges, faces, normal, centre, loop.Radius, null, keep);
    }

    // The caps and spikes: fans of triangles about a vertex, and polygons of MinCapPolygon
    // corners or more, whose every rim edge has one face beyond it.
    public static List<MeshFan> Fans(PolyMesh mesh, IReadOnlyList<Vector3> p, int[] partOf)
    {
        var edges = EdgeFaces(mesh);
        var around = new List<int>[p.Count];
        for (var f = 0; f < mesh.FaceCount; f++)
            for (int k = 0, n = mesh.Size(f); k < n; k++) (around[mesh.V(f, k)] ??= []).Add(f);
        var fans = new List<MeshFan>();
        for (var v = 0; v < p.Count; v++)
        {
            var faces = around[v];
            if (faces == null || faces.Count < MinFan || faces.Any(f => mesh.Size(f) != 3)) continue;
            // The rim: each triangle's edge across from the apex.
            var rimEdges = new List<(int A, int B)>();
            foreach (var f in faces)
            {
                var k = Enumerable.Range(0, 3).First(k => mesh.V(f, k) == v);
                rimEdges.Add((mesh.V(f, (k + 1) % 3), mesh.V(f, (k + 2) % 3)));
            }
            var degree = new Dictionary<int, int>();
            foreach (var (a, b) in rimEdges) { degree[a] = degree.GetValueOrDefault(a) + 1; degree[b] = degree.GetValueOrDefault(b) + 1; }
            if (degree.Values.Any(d => d > 2)) continue;
            var ends = degree.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToList();
            var closed = ends.Count == 0;
            // A partial fan only where its two outer spokes are open edges (the apex on an opening).
            if (!closed && (ends.Count != 2 || ends.Any(e => edges[v < e ? (v, e) : (e, v)].Count != 1))) continue;
            var fan = Fan(mesh, p, edges, faces, rimEdges, v, closed);
            if (fan != null) fans.Add(fan);
        }
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            var n = mesh.Size(f);
            if (n < MinCapPolygon) continue;
            var rimEdges = Enumerable.Range(0, n).Select(k => (mesh.V(f, k), mesh.V(f, (k + 1) % n))).ToList();
            var fan = Fan(mesh, p, edges, [f], rimEdges, -1, true);
            if (fan != null) fans.Add(fan);
        }
        foreach (var fan in fans) fan.Part = partOf[fan.Faces[0]];
        return fans.OrderBy(f => f.Kind == "cap" ? 0 : 1).ThenByDescending(f => f.Radius).ToList();
    }

    private static MeshFan? Fan(PolyMesh mesh, IReadOnlyList<Vector3> p, Dictionary<(int, int), List<int>> edges, List<int> faces,
        List<(int A, int B)> rimEdges, int apex, bool closed)
    {
        var own = faces.ToHashSet();
        var beyond = new List<int>();
        foreach (var (a, b) in rimEdges)
        {
            var others = edges[a < b ? (a, b) : (b, a)].Where(g => !own.Contains(g)).ToList();
            if (others.Count != 1) return null;     // open already, or more than one face: not a lid
            beyond.Add(others[0]);
        }
        var rim = rimEdges.SelectMany(e => new[] { e.A, e.B }).Distinct().ToList();
        var centre = Vector3.Zero;
        foreach (var i in rim) centre += p[i];
        centre /= rim.Count;
        // Its axis: the way its faces look (they wind out of the item).
        var normal = Vector3.Zero;
        foreach (var f in faces) normal += FaceNormal(mesh, p, f);
        normal = Unit(normal);
        var radius = rim.Average(i => Vector3.Distance(p[i], centre));
        var tip = apex >= 0 ? p[apex] : Paint.Centre(mesh, p, faces[0]);
        var height = Vector3.Dot(tip - centre, normal);
        var facing = Facing(mesh, p, edges, beyond, normal, centre, (float)radius, own);
        // A cap: walls behind its rim, domed out at most a hemisphere or sunk in any depth (a
        // funnel); else a spike: its tip more than twice its radius from its rim (however it leans).
        string kind;
        var reach = Vector3.Distance(tip, centre);
        if (facing <= OpeningFacing && height <= CapDome * radius) kind = "cap";
        else if (reach > SpikeRatio * radius) { kind = "spike"; height = reach; normal = Unit(tip - centre); }
        else return null;
        return new MeshFan
        {
            Kind = kind, Apex = apex, Faces = faces, Rim = rim, Closed = closed, Centre = centre, Normal = normal, Tip = tip,
            Radius = (float)radius, Height = height, Facing = facing,
        };
    }

    // The webs: pieces of surface (faces joined through edges of exactly two faces) that are joined
    // to the rest of their part (partOf, joined through any shared vertex) only at points or along
    // edges of more than two faces, and hold at most WebShare of the part's faces. Each with the
    // --cut line that takes it alone: `webs sphere <centre> <r>`, `mirror` with its twin.
    public static List<MeshWeb> Webs(PolyMesh mesh, IReadOnlyList<Vector3> p, int[] partOf)
    {
        var edges = EdgeFaces(mesh);
        var nf = mesh.FaceCount;
        var root = Enumerable.Range(0, nf).ToArray();
        int Find(int x)
        {
            while (root[x] != x) x = root[x] = root[root[x]];
            return x;
        }
        foreach (var fs in edges.Values)
            if (fs.Count == 2) root[Find(fs[0])] = Find(fs[1]);
        var pieces = new Dictionary<int, List<int>>();
        for (var f = 0; f < nf; f++)
        {
            var r = Find(f);
            if (!pieces.TryGetValue(r, out var list)) pieces[r] = list = [];
            list.Add(f);
        }
        var partFaces = new Dictionary<int, int>();
        for (var f = 0; f < nf; f++) partFaces[partOf[f]] = partFaces.GetValueOrDefault(partOf[f]) + 1;
        // Each part's largest piece is its cloth; the others small enough are webs.
        var largest = pieces.Values.GroupBy(fs => partOf[fs[0]]).ToDictionary(g => g.Key, g => g.Max(fs => fs.Count));
        var webs = new List<MeshWeb>();
        foreach (var fs in pieces.Values.OrderBy(fs => fs.Min()))
        {
            var part = partOf[fs[0]];
            if (fs.Count == largest[part] || fs.Count > WebShare * partFaces[part]) continue;
            var own = fs.ToHashSet();
            var mine = new HashSet<int>();
            foreach (var f in fs)
                for (int k = 0, n = mesh.Size(f); k < n; k++) mine.Add(mesh.V(f, k));
            // The vertices it shares with the rest; along an edge of more than two faces, or at a point.
            var shared = new HashSet<int>();
            for (var f = 0; f < nf; f++)
            {
                if (own.Contains(f) || partOf[f] != part) continue;
                for (int k = 0, n = mesh.Size(f); k < n; k++)
                    if (mine.Contains(mesh.V(f, k))) shared.Add(mesh.V(f, k));
            }
            if (shared.Count == 0) continue;
            var onFin = new HashSet<int>();
            var finEdges = 0;
            foreach (var (key, list) in edges)
                if (list.Count > 2 && list.Any(own.Contains) && list.Any(g => !own.Contains(g)))
                {
                    finEdges++;
                    onFin.Add(key.Item1);
                    onFin.Add(key.Item2);
                }
            var web = new MeshWeb { Faces = [.. fs.Order()], Part = part, PartFaces = partFaces[part], FinEdges = finEdges };
            web.Points = shared.Where(v => !onFin.Contains(v)).Order().Select(v => p[v]).ToList();
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), sum = Vector3.Zero;
            foreach (var v in mine) (lo, hi, sum) = (Vector3.Min(lo, p[v]), Vector3.Max(hi, p[v]), sum + p[v]);
            (web.Lo, web.Hi, web.Centre) = (lo, hi, sum / mine.Count);
            var joins = shared.Select(v => p[v]).ToList();
            foreach (var a in joins)
                foreach (var b in joins) web.Span = MathF.Max(web.Span, Vector3.Distance(a, b));
            webs.Add(web);
        }
        // Twins across x = 0 (the same piece on the other side), and each web's cut line: a sphere
        // round its centre that holds no other web's centre.
        for (var i = 0; i < webs.Count; i++)
            for (var j = 0; j < webs.Count; j++)
                if (i != j && webs[i].Twin < 0 && webs[j].Twin < 0 && webs[i].Faces.Count == webs[j].Faces.Count &&
                    Vector3.Distance(webs[i].Centre, webs[j].Centre * new Vector3(-1, 1, 1)) <= 0.1f * MathF.Max(0.005f, (webs[i].Hi - webs[i].Lo).Length()) &&
                    MathF.Abs(webs[i].Centre.X) > 0.001f)
                    (webs[i].Twin, webs[j].Twin) = (j, i);
        for (var i = 0; i < webs.Count; i++)
        {
            var w = webs[i];
            var nearest = Enumerable.Range(0, webs.Count).Where(j => j != i).Select(j => Vector3.Distance(w.Centre, webs[j].Centre)).DefaultIfEmpty(1f).Min();
            var r = MathF.Max(0.0005f, MathF.Min(0.02f, 0.5f * nearest));
            var c = w.Twin >= 0 && w.Centre.X < 0 ? webs[w.Twin].Centre : w.Centre;
            w.Cut = FormattableString.Invariant($"webs sphere {c.X:0.####} {c.Y:0.####} {c.Z:0.####} {r:0.####}") + (w.Twin >= 0 ? " mirror" : "");
        }
        return webs;
    }

    // The turned-in lips on the open loops of the faces in `keep` (null: all). `partOf` names the
    // part a lip is on (the faces' parts before any cut).
    public static List<MeshLip> Lips(PolyMesh mesh, IReadOnlyList<Vector3> p, bool[]? keep, int[] partOf)
    {
        var edges = EdgeFaces(mesh, keep);
        var loops = Loops(mesh, p, keep, out _, edges);
        var lips = new List<MeshLip>();
        var centres = new Dictionary<int, Vector3>();
        var normals = new Dictionary<int, Vector3>();
        Vector3 Centre(int f) => centres.TryGetValue(f, out var c) ? c : centres[f] = Paint.Centre(mesh, p, f);
        Vector3 Normal(int f) => normals.TryGetValue(f, out var n) ? n : normals[f] = Unit(FaceNormal(mesh, p, f));
        foreach (var loop in loops)
        {
            if (loop.Vertices.Count <= GapEdges) continue;
            var axis = loop.Normal;
            // How much a face looks toward the axis: its normal against the way out from the axis.
            float Toward(int f)
            {
                var d = Centre(f) - loop.Centre;
                var radial = d - axis * Vector3.Dot(d, axis);
                return radial.LengthSquared() < 1e-12f ? 0 : -Vector3.Dot(Normal(f), Vector3.Normalize(radial));
            }
            var ring = new HashSet<int>();
            for (var k = 0; k < loop.Vertices.Count; k++)
            {
                int a = loop.Vertices[k], b = loop.Vertices[(k + 1) % loop.Vertices.Count];
                if (edges.TryGetValue(a < b ? (a, b) : (b, a), out var fs)) foreach (var f in fs) ring.Add(f);
            }
            if (ring.Count == 0 || ring.Count(f => Toward(f) > LipFacing) < LipRing * ring.Count) continue;
            var reach = LipReach * loop.Radius;
            var lip = new HashSet<int>(ring.Where(f => Toward(f) > LipFacing));
            var stack = new Stack<int>(lip);
            int fold = 0, away = 0;
            var loopEdges = new HashSet<(int, int)>();
            for (var k = 0; k < loop.Vertices.Count; k++)
            {
                int a = loop.Vertices[k], b = loop.Vertices[(k + 1) % loop.Vertices.Count];
                loopEdges.Add(a < b ? (a, b) : (b, a));
            }
            while (stack.Count > 0)
            {
                var f = stack.Pop();
                for (int k = 0, size = mesh.Size(f); k < size; k++)
                {
                    int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % size);
                    foreach (var g in edges[a < b ? (a, b) : (b, a)])
                    {
                        if (g == f || lip.Contains(g)) continue;
                        if (Toward(g) > LipFacing && Vector3.Distance(Centre(g), loop.Centre) <= reach) { lip.Add(g); stack.Push(g); }
                    }
                }
            }
            // The fold: the lip's edges (not on the loop) whose other face looks away from the axis.
            foreach (var f in lip)
                for (int k = 0, size = mesh.Size(f); k < size; k++)
                {
                    int a = mesh.V(f, k), b = mesh.V(f, (k + 1) % size);
                    var key = a < b ? (a, b) : (b, a);
                    if (loopEdges.Contains(key)) continue;
                    var others = edges[key].Where(g => g != f && !lip.Contains(g)).ToList();
                    if (others.Count == 0) continue;
                    away++;
                    if (others.Any(g => Toward(g) <= LipFacing)) fold++;
                }
            var share = away == 0 ? 0 : fold / (float)away;
            if (share < LipFold) continue;
            var depths = lip.Select(f => Vector3.Dot(Centre(f) - loop.Centre, axis)).ToList();
            var found = new MeshLip
            {
                Loop = loop, Faces = [.. lip.Order()], Part = partOf[lip.Min()], DepthMin = MathF.Abs(depths.Min()) < MathF.Abs(depths.Max()) ? depths.Min() : depths.Max(),
                DepthMax = MathF.Abs(depths.Min()) < MathF.Abs(depths.Max()) ? depths.Max() : depths.Min(), FoldShare = share,
            };
            if (MathF.Abs(found.DepthMin) > MathF.Abs(found.DepthMax)) (found.DepthMin, found.DepthMax) = (found.DepthMax, found.DepthMin);
            lips.Add(found);
        }
        // Each lip's cut line: a sphere round its loop's centre that holds no other loop's centre.
        foreach (var lip in lips)
        {
            var nearest = loops.Where(l => l != lip.Loop).Select(l => Vector3.Distance(l.Centre, lip.Loop.Centre)).DefaultIfEmpty(1f).Min();
            var r = MathF.Max(0.0005f, MathF.Min(0.5f * lip.Loop.Radius, 0.5f * nearest));
            lip.Cut = FormattableString.Invariant($"lip sphere {lip.Loop.Centre.X:0.####} {lip.Loop.Centre.Y:0.####} {lip.Loop.Centre.Z:0.####} {r:0.####}");
        }
        return lips;
    }

    // The lips as the model is, and those a `caps` rule would open (each cap's faces taken out).
    public static List<MeshLip> LipCandidates(PolyMesh mesh, IReadOnlyList<Vector3> p, int[] partOf, List<MeshFan> fans)
    {
        var lips = Lips(mesh, p, null, partOf);
        var caps = fans.Where(f => f.Kind == "cap").ToList();
        if (caps.Count == 0) return lips;
        var keep = Enumerable.Repeat(true, mesh.FaceCount).ToArray();
        foreach (var cap in caps) foreach (var f in cap.Faces) keep[f] = false;
        foreach (var lip in Lips(mesh, p, keep, partOf))
        {
            if (lips.Any(l => l.Faces.SequenceEqual(lip.Faces))) continue;
            lip.BehindCap = true;
            lips.Add(lip);
        }
        return lips;
    }

    public static string LipName(MeshLip lip) => $"lip at {Fmt(lip.Loop.Centre)}";

    public static string WebJoin(MeshWeb w) =>
        (w.Points.Count > 0 ? $"at {w.Points.Count} point{(w.Points.Count == 1 ? "" : "s")}" : "") +
        (w.Points.Count > 0 && w.FinEdges > 0 ? " and " : "") +
        (w.FinEdges > 0 ? $"along {w.FinEdges} edge{(w.FinEdges == 1 ? "" : "s")} two other faces already share (a fin)" : "");

    // ---- the rules ----

    // The faces the rules delete (each rule's report), and the warnings about what they leave.
    public static (bool[] Remove, JsonArray Report) Select(List<CutRule> rules, PolyMesh mesh, IReadOnlyList<Vector3> p, List<MeshPart> parts,
        int[] partOf, List<MeshFan> fans, int[]? faceCluster, IReadOnlyList<string> clusters, Action<string> info, List<string> warnings, List<MeshWeb>? webs = null)
    {
        webs ??= [];
        var nf = mesh.FaceCount;
        var remove = new bool[nf];
        var byRule = new int[nf];
        Array.Fill(byRule, -1);
        var report = new JsonArray();
        var centres = new Vector3[nf];
        for (var f = 0; f < nf; f++) centres[f] = Paint.Centre(mesh, p, f);
        var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
        foreach (var q in p) (lo, hi) = (Vector3.Min(lo, q), Vector3.Max(hi, q));
        var far = p.Count > 0 ? (hi - lo).Length() * Paint.PartReach : 0;
        var clusterLab = clusters.Select(Colour.HexToLab).ToList();
        for (var r = 0; r < rules.Count; r++)
        {
            var rule = rules[r];
            var w = rule.What;
            var take = new bool[nf];
            var off = 0f;
            var partsTaken = new SortedSet<int>();
            var fansTaken = new List<MeshFan>();
            var websTaken = new List<MeshWeb>();
            var lipsTaken = new List<MeshLip>();
            var ofCluster = new SortedSet<int>();
            foreach (var hex in w.Colours) ofCluster.Add(Paint.NearestCluster(Colour.HexToLab(hex), clusterLab));
            if (ofCluster.Count > 0 && faceCluster == null) throw new InvalidOperationException("colour without clusters");
            foreach (var side in w.Mirror ? new[] { 1f, -1f } : [1f])
            {
                var only = -1;
                if (w.Part is { } point)
                {
                    only = Paint.NearestPart(mesh, p, partOf, new Vector3(point.X * side, point.Y, point.Z), out var distance);
                    off = MathF.Max(off, distance);
                    partsTaken.Add(only);
                }
                if (rule.Lips)
                {
                    // On the model as the rules before this one left it (a lip behind a cap they cut).
                    var now = remove.Select((x, f) => !x && !take[f]).ToArray();
                    foreach (var lip in Lips(mesh, p, now, partOf))
                    {
                        if (only >= 0 && lip.Part != only) continue;
                        if (!Paint.Inside(w.Shapes, lip.Loop.Centre, side)) continue;
                        if (!lipsTaken.Any(l => l.Faces.SequenceEqual(lip.Faces))) lipsTaken.Add(lip);
                        foreach (var f in lip.Faces) take[f] = true;
                    }
                    if (!rule.Webs && !rule.Caps && !rule.Spikes) continue;
                }
                if (rule.Webs)
                {
                    foreach (var web in webs)
                    {
                        if (only >= 0 && web.Part != only) continue;
                        if (!Paint.Inside(w.Shapes, web.Centre, side)) continue;
                        if (!websTaken.Contains(web)) websTaken.Add(web);
                        foreach (var f in web.Faces) take[f] = true;
                    }
                    if (!rule.Caps && !rule.Spikes) continue;
                }
                if (rule.Caps || rule.Spikes)
                {
                    foreach (var fan in fans)
                    {
                        if (!(fan.Kind == "cap" ? rule.Caps : rule.Spikes)) continue;
                        if (only >= 0 && fan.Part != only) continue;
                        if (!Paint.Inside(w.Shapes, fan.Centre, side)) continue;
                        if (!fansTaken.Contains(fan)) fansTaken.Add(fan);
                        foreach (var f in fan.Faces) take[f] = true;
                    }
                    continue;
                }
                bool[]? lies = null;
                if (w.Whole)
                {
                    lies = new bool[parts.Count];
                    for (var i = 0; i < parts.Count; i++)
                    {
                        lies[i] = parts[i].Faces.All(f => Enumerable.Range(0, mesh.Size(f)).All(k => Paint.Inside(w.Shapes, p[mesh.V(f, k)], side)));
                        if (lies[i]) partsTaken.Add(i);
                    }
                }
                for (var f = 0; f < nf; f++)
                {
                    if (take[f]) continue;
                    if (only >= 0 && partOf[f] != only) continue;
                    if (lies != null ? !lies[partOf[f]] : !Paint.Inside(w.Shapes, centres[f], side)) continue;
                    if (ofCluster.Count > 0 && !ofCluster.Contains(faceCluster![f])) continue;
                    take[f] = true;
                }
            }
            int taken = 0, again = 0;
            for (var f = 0; f < nf; f++)
            {
                if (!take[f]) continue;
                taken++;
                if (remove[f]) { again++; continue; }
                remove[f] = true;
                byRule[f] = r;
            }
            var what = fansTaken.Count + websTaken.Count + lipsTaken.Count > 0 ? $" ({string.Join(", ", fansTaken.Select(FanName).Concat(websTaken.Select(WebName)).Concat(lipsTaken.Select(LipName)))})" : "";
            if (partsTaken.Count > 0) what += $" of part{(partsTaken.Count > 1 ? "s" : "")} {string.Join(", ", partsTaken)}";
            if (off > 0.001f) what += $" ({off.ToString("0.###", CultureInfo.InvariantCulture)} m from the point)";
            if (ofCluster.Count > 0) what += $" of cluster{(ofCluster.Count > 1 ? "s" : "")} {string.Join(", ", ofCluster.Select(i => clusters[i]))}";
            info($"cut `{rule.Text}`: {taken} faces{what}" + (again > 0 ? $", {again} of them cut by an earlier rule" : ""));
            if (taken == 0) Warn(warnings, $"cut `{rule.Text}` took no face: check it against the openings, caps and parts listed");
            else if (off > far) Warn(warnings, $"cut `{rule.Text}`: its point is {off.ToString("0.###", CultureInfo.InvariantCulture)} m from the nearest part: numbers of another size, --front or --view?");
            var entry = new JsonObject { ["rule"] = rule.Text, ["faces"] = taken };
            if (again > 0) entry["already"] = again;
            if (fansTaken.Count > 0) entry["fans"] = new JsonArray(fansTaken.Select(f => (JsonNode?)FanName(f)).ToArray());
            if (websTaken.Count > 0) entry["webs"] = new JsonArray(websTaken.Select(x => (JsonNode?)WebName(x)).ToArray());
            if (lipsTaken.Count > 0) entry["lips"] = new JsonArray(lipsTaken.Select(x => (JsonNode?)LipName(x)).ToArray());
            if (partsTaken.Count > 0) entry["parts"] = new JsonArray(partsTaken.Select(i => (JsonNode?)i).ToArray());
            if (w.Part != null) entry["partDistance"] = Math.Round(off, 4);
            if (ofCluster.Count > 0) entry["clusters"] = new JsonArray(ofCluster.Select(i => (JsonNode?)clusters[i]).ToArray());
            report.Add(entry);
        }

        // What the cut leaves: every loop of open edges along a cut face is an opening of the
        // item, or the rule said `hole`; no faces left touching at a corner.
        var keep = remove.Select(x => !x).ToArray();
        var keptEdges = EdgeFaces(mesh, keep);
        var allEdges = EdgeFaces(mesh);
        var loops = Loops(mesh, p, keep, out var corners, keptEdges);
        var oldCorners = new HashSet<int>();
        Loops(mesh, p, null, out var before, allEdges);
        oldCorners.UnionWith(before);
        var hole = rules.Select(r => r.Hole).ToArray();
        string Rules(IEnumerable<int> faces) => string.Join(", ", faces.Where(f => byRule[f] >= 0).Select(f => byRule[f]).Distinct().Order().Select(i => $"`{rules[i].Text}`"));
        foreach (var loop in loops)
        {
            // The faces cut along it: those across its edges in the whole model.
            var cutHere = new List<int>();
            var wasOpen = false;
            for (var k = 0; k < loop.Vertices.Count; k++)
            {
                int a = loop.Vertices[k], b = loop.Vertices[(k + 1) % loop.Vertices.Count];
                var all = allEdges.GetValueOrDefault(a < b ? (a, b) : (b, a));
                if (all == null) continue;
                if (all.Count == 1) wasOpen = true;
                cutHere.AddRange(all.Where(f => remove[f]));
            }
            if (cutHere.Count == 0 || loop.Opening || cutHere.All(f => hole[byRule[f]])) continue;
            Warn(warnings, $"the cut leaves a hole in a surface, not an opening (a loop of {loop.Vertices.Count} edges at {Fmt(loop.Centre)}, " +
                           $"radius {loop.Radius:0.###} m, its faces look {loop.Facing:0.00} along its axis{(wasOpen ? ", joined to an open edge" : "")}): " +
                           $"{Rules(cutHere)}; `hole` on the rule if it is meant");
        }
        foreach (var v in corners.Where(c => !oldCorners.Contains(c)))
        {
            var cutHere = new List<int>();
            for (var f = 0; f < nf; f++)
                if (remove[f] && Enumerable.Range(0, mesh.Size(f)).Any(k => mesh.V(f, k) == v)) cutHere.Add(f);
            if (cutHere.All(f => hole[byRule[f]])) continue;
            Warn(warnings, $"the cut leaves faces touching at a corner at {Fmt(p[v])} (vertex {v}): {Rules(cutHere)}");
        }
        return (remove, report);
    }

    private static void Warn(List<string> warnings, string text)
    {
        warnings.Add(text);
        NoZ.Log.Warning("[to_mesh] " + text);
    }

    public static string FanName(MeshFan fan) => $"{fan.Kind} at {Fmt(fan.Centre)}";

    public static string WebName(MeshWeb web) => $"web at {Fmt(web.Centre)}";

    public static string Fmt(Vector3 v) => FormattableString.Invariant($"{v.X:0.####} {v.Y:0.####} {v.Z:0.####}");

    private static JsonArray Json(Vector3 v) => new(Math.Round(v.X, 4), Math.Round(v.Y, 4), Math.Round(v.Z, 4));

    // ---- deleting ----

    // The faces left out and the vertices no face uses any more. Returns the vertices dropped.
    public static int RemoveFaces(PolyMesh mesh, bool[] remove)
    {
        var polygons = !mesh.Triangles;
        var corners = new List<int>();
        var uvs = new List<Vector2>();
        var starts = new List<int>();
        var materials = new List<int>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            if (remove[f]) continue;
            if (polygons) starts.Add(corners.Count);
            var s = mesh.Start(f);
            for (int k = 0, n = mesh.Size(f); k < n; k++)
            {
                corners.Add(mesh.Corners[s + k]);
                uvs.Add(mesh.CornerUvs[s + k]);
            }
            materials.Add(mesh.FaceMaterial[f]);
        }
        var used = new bool[mesh.Positions.Count];
        foreach (var v in corners) used[v] = true;
        var remap = new int[used.Length];
        var positions = new List<Vector3>();
        var sources = new List<int>();
        for (var i = 0; i < used.Length; i++)
        {
            remap[i] = -1;
            if (!used[i]) continue;
            remap[i] = positions.Count;
            positions.Add(mesh.Positions[i]);
            if (mesh.Source.Count == used.Length) sources.Add(mesh.Source[i]);
        }
        for (var i = 0; i < corners.Count; i++) corners[i] = remap[corners[i]];
        var dropped = used.Length - positions.Count;
        mesh.Positions = positions;
        mesh.Source = sources;
        mesh.Corners = corners;
        mesh.CornerUvs = uvs;
        mesh.FaceStart = starts;
        mesh.FaceMaterial = materials;
        return dropped;
    }

    // ---- a connected part's shape, for its loops ----

    public sealed class PartShape
    {
        public string Kind = "run";             // ring (all the way round), C (round with a gap), sheet (thin and flat), run
        public float Span;                      // the length along it: round a ring or a C, else its longest size
        public float Gap;                       // a C's gap: the least distance across it
        public Vector3 GapAt;
        public float Coverage;                  // degrees round its own middle
    }

    public static PartShape PartShapeOf(PolyMesh mesh, IReadOnlyList<Vector3> p, int[] partOf, int part)
    {
        var edges = new List<(int, int)>();
        for (var f = 0; f < mesh.FaceCount; f++)
        {
            if (partOf[f] != part) continue;
            for (int k = 0, corners = mesh.Size(f); k < corners; k++) edges.Add((mesh.V(f, k), mesh.V(f, (k + 1) % corners)));
        }
        return PartShapeOf(p, edges);
    }

    // The same from a part's face edges (each face's, in order; `close` reads a .mesh's parts by it).
    public static PartShape PartShapeOf(IReadOnlyList<Vector3> p, IEnumerable<(int A, int B)> faceEdges)
    {
        var shape = new PartShape();
        var vs = new HashSet<int>();
        var samples = new List<Vector3>();
        foreach (var (a, b) in faceEdges)
        {
            vs.Add(a);
            for (var t = 0; t < 4; t++) samples.Add(Vector3.Lerp(p[a], p[b], t / 4f));
        }
        if (vs.Count < 4) return shape;
        var mean = Vector3.Zero;
        foreach (var v in vs) mean += p[v] / vs.Count;
        var m = new double[3, 3];
        foreach (var v in vs)
        {
            var d = p[v] - mean;
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++) m[i, j] += d[i] * d[j] / vs.Count;
        }
        var (values, vectors) = MeshConvert.Garment.GarmentPlace.Eigen3(m);
        var order = new[] { 0, 1, 2 }.OrderByDescending(k => values[k]).ToArray();
        Vector3 Axis(int k) => Vector3.Normalize(new Vector3((float)vectors[0, order[k]], (float)vectors[1, order[k]], (float)vectors[2, order[k]]));
        var size = order.Select(k => (float)Math.Sqrt(Math.Max(0, values[k])) * 3.464f).ToArray();
        Vector3 a1 = Axis(0), a2 = Axis(1);
        float Angle(Vector3 q) => (MathF.Atan2(Vector3.Dot(q - mean, a2), Vector3.Dot(q - mean, a1)) * 180 / MathF.PI + 360) % 360;
        var bins = new bool[36];
        foreach (var q in samples) bins[Math.Min(35, (int)(Angle(q) / 10))] = true;
        shape.Coverage = bins.Count(b => b) * 10;
        // A ring's or a C's middle is empty: its points stand off its middle by much of its size.
        var hollow = samples.All(q => new Vector2(Vector3.Dot(q - mean, a1), Vector3.Dot(q - mean, a2)).Length() > 0.25f * size[1]);
        var perimeter = MathF.PI * 0.25f * (size[0] + size[1]);
        if (hollow && shape.Coverage >= 360) { shape.Kind = "ring"; shape.Span = perimeter; }
        else if (hollow && shape.Coverage >= 240)
        {
            shape.Kind = "C";
            shape.Span = perimeter * shape.Coverage / 360;
            // The largest empty arc; the gap: the least distance between the vertices on its two sides.
            int bestStart = 0, bestLength = 0;
            for (var i = 0; i < 36; i++)
            {
                if (bins[i] || bins[(i + 35) % 36] == false) continue;
                var length = 0;
                while (length < 36 && !bins[(i + length) % 36]) length++;
                if (length > bestLength) (bestStart, bestLength) = (i, length);
            }
            float lo = bestStart * 10, hi = (bestStart + bestLength) * 10;
            bool Near(Vector3 q, float a) { var d = MathF.Abs(((Angle(q) - a) % 360 + 540) % 360 - 180); return d <= 15; }
            var left = vs.Where(v => Near(p[v], lo)).ToList();
            var right = vs.Where(v => Near(p[v], hi)).ToList();
            var best = float.MaxValue;
            foreach (var x in left)
                foreach (var y in right)
                {
                    var d = (p[x] - p[y]).Length();
                    if (d < best) { best = d; shape.GapAt = 0.5f * (p[x] + p[y]); }
                }
            shape.Gap = best == float.MaxValue ? 0 : best;
        }
        else if (size[2] < 0.1f * size[1]) { shape.Kind = "sheet"; shape.Span = size[0]; }
        else shape.Span = size[0];
        return shape;
    }

    // What an open loop is on its part: the edge of a sheet, a slit along the part (a channel: a
    // tube open along one side), an end opening, or an end at a C's gap.
    public static (string What, string Text) LoopOnPart(MeshLoop loop, PartShape shape, IReadOnlyList<Vector3> p)
    {
        if (shape.Kind == "sheet") return ("sheet edge", "the edge of a sheet (a one-layer piece)");
        if (shape.Kind == "run" && shape.Span < 6 * loop.Radius) return ("small part", $"the opening of a small part ({shape.Span * 1000:0} mm long: a knot, a keeper, a cup)");
        if (loop.Length >= 0.8f * shape.Span)
            return ("slit", $"a slit along the part (a channel: a tube open along one side, {loop.Length:0.###} m of edge on a part {shape.Span:0.###} m long)" +
                            (shape.Kind == "C" ? $"; the part is a C, its gap {shape.Gap * 1000:0} mm at {Fmt(shape.GapAt)}" : shape.Kind == "ring" ? "; the part goes all the way round" : ""));
        if (shape.Kind == "C" && (loop.Centre - shape.GapAt).Length() < MathF.Max(0.6f * shape.Gap, 2 * loop.Radius) + loop.Radius)
            return ("C end", $"an end of the C at its gap ({shape.Gap * 1000:0} mm across at {Fmt(shape.GapAt)})");
        return ("end", $"an end opening (round {loop.Length:0.###} m; the part is {(shape.Kind == "run" ? "a run" : "a " + shape.Kind)})");
    }

    // ---- the report ----

    // The openings, caps and spikes (and parts) as a rule is written from: in the log and as JSON.
    public static JsonObject Describe(string when, List<MeshLoop> loops, List<MeshFan> fans, Action<string> info, PolyMesh? mesh = null, IReadOnlyList<Vector3>? p = null, int[]? partOf = null,
        List<MeshWeb>? webs = null, List<MeshLip>? lips = null)
    {
        // Which web a loop runs along (its border), by the web's vertices.
        var webOf = new Dictionary<int, int>();
        if (webs != null && mesh != null)
            for (var i = 0; i < webs.Count; i++)
                foreach (var f in webs[i].Faces)
                    for (int k = 0, size = mesh.Size(f); k < size; k++) webOf.TryAdd(mesh.V(f, k), i);
        var shapes = new Dictionary<int, PartShape>();
        var vertexPart = new Dictionary<int, int>();
        if (mesh != null && partOf != null)
            for (var f = 0; f < mesh.FaceCount; f++)
                for (int k = 0, size = mesh.Size(f); k < size; k++) vertexPart.TryAdd(mesh.V(f, k), partOf[f]);
        var openings = new JsonArray();
        info($"{when}: {loops.Count} loop{(loops.Count == 1 ? "" : "s")} of open edges (centre, radius, the way it opens, edges; " +
             "an opening's faces look across its axis, a hole's along it; a gap: a face missing)" + (loops.Count == 0 ? "" : ":"));
        foreach (var loop in loops)
        {
            var kind = loop.Kind;
            var entry = new JsonObject
            {
                ["kind"] = kind, ["centre"] = Json(loop.Centre), ["radius"] = Math.Round(loop.Radius, 4), ["normal"] = Json(loop.Normal),
                ["edges"] = loop.Vertices.Count, ["length"] = Math.Round(loop.Length, 4), ["facing"] = Math.Round(loop.Facing, 3),
                ["min"] = Json(loop.Lo), ["max"] = Json(loop.Hi), ["size"] = Json(loop.Hi - loop.Lo),
            };
            var alongWeb = loop.Vertices.Select(v => webOf.TryGetValue(v, out var i) ? i : -1).Where(i => i >= 0).GroupBy(i => i).OrderByDescending(g => g.Count()).FirstOrDefault();
            var webText = "";
            if (alongWeb != null && alongWeb.Count() * 2 >= loop.Vertices.Count)
            {
                entry["web"] = alongWeb.Key + 1;
                webText = $"; the border of web {alongWeb.Key + 1}";
            }
            var on = "";
            if (mesh != null && p != null && partOf != null && vertexPart.TryGetValue(loop.Vertices[0], out var part))
            {
                if (!shapes.TryGetValue(part, out var shape)) shapes[part] = shape = PartShapeOf(mesh, p, partOf, part);
                var (what, text) = LoopOnPart(loop, shape, p);
                entry["part"] = part;
                entry["partShape"] = shape.Kind;
                entry["opening"] = what;
                if (shape.Kind == "C") { entry["gapMm"] = Math.Round(shape.Gap * 1000, 1); entry["gapAt"] = Json(shape.GapAt); }
                on = $"; on part {part}: {text}";
            }
            info($"  {kind} at {Fmt(loop.Centre)}, radius {loop.Radius:0.####}, opens {Fmt(loop.Normal)}, {loop.Vertices.Count} edges (facing {loop.Facing:0.00}){on}; box {Fmt(loop.Lo)} .. {Fmt(loop.Hi)}{webText}");
            openings.Add(entry);
        }
        var caps = new JsonArray();
        info($"{when}: {fans.Count(f => f.Kind == "cap")} cap(s) and {fans.Count(f => f.Kind == "spike")} spike(s) (`caps` / `spikes` take them; with a shape, those whose `at` is in it)" +
             (fans.Count == 0 ? "" : ":"));
        foreach (var fan in fans)
        {
            var shape = fan.Apex < 0 ? $"a polygon of {fan.Rim.Count} corners" : $"a {(fan.Closed ? "" : "partial ")}fan of {fan.Faces.Count} triangles";
            var height = fan.Kind == "cap" ? (fan.Height < -0.1f * fan.Radius ? $", sunk {-fan.Height:0.####} in" : fan.Height > 0.1f * fan.Radius ? $", domed {fan.Height:0.####} out" : ", flat")
                : $", tip {fan.Height:0.####} high at {Fmt(fan.Tip)}";
            info($"  {fan.Kind} at {Fmt(fan.Centre)}, radius {fan.Radius:0.####}, faces {Fmt(fan.Normal)}{height}: {shape}, part {fan.Part}");
            caps.Add(new JsonObject
            {
                ["kind"] = fan.Kind, ["at"] = Json(fan.Centre), ["radius"] = Math.Round(fan.Radius, 4), ["normal"] = Json(fan.Normal),
                ["height"] = Math.Round(fan.Height, 4), ["tip"] = Json(fan.Tip), ["faces"] = fan.Faces.Count, ["rim"] = fan.Rim.Count,
                ["closed"] = fan.Closed, ["polygon"] = fan.Apex < 0, ["part"] = fan.Part, ["facing"] = Math.Round(fan.Facing, 3),
            });
        }
        var result = new JsonObject { ["loops"] = openings, ["fans"] = caps };
        if (webs == null) return result;
        var list = new JsonArray();
        info($"{when}: {webs.Count} web(s): pieces joined to the rest of their part only at points or along edges two other faces already share " +
             "(a fan hung in a gap between two sheets, a fin; often a painted inside built as faces). Candidates, cut only when asked (`webs` takes them all; each line below takes one)" +
             (webs.Count == 0 ? "" : ":"));
        for (var i = 0; i < webs.Count; i++)
        {
            var w = webs[i];
            info($"  web {i + 1} at {Fmt(w.Centre)}, box {Fmt(w.Lo)} .. {Fmt(w.Hi)}: {w.Faces.Count} faces of part {w.Part}'s {w.PartFaces}, joined {WebJoin(w)}, " +
                 $"{w.Span:0.###} m between its joins{(w.Twin >= 0 ? $", the twin of web {w.Twin + 1}" : "")}; --cut \"{w.Cut}\"");
            list.Add(new JsonObject
            {
                ["web"] = i + 1, ["centre"] = Json(w.Centre), ["min"] = Json(w.Lo), ["max"] = Json(w.Hi), ["size"] = Json(w.Hi - w.Lo), ["faces"] = w.Faces.Count,
                ["part"] = w.Part, ["partFaces"] = w.PartFaces, ["points"] = new JsonArray(w.Points.Select(x => (JsonNode?)Json(x)).ToArray()), ["finEdges"] = w.FinEdges,
                ["span"] = Math.Round(w.Span, 4), ["twin"] = w.Twin >= 0 ? w.Twin + 1 : null, ["joined"] = WebJoin(w), ["cut"] = w.Cut,
            });
        }
        result["webs"] = list;
        // Lips: listed only where there are some (a model without one reports as before).
        if (lips is { Count: > 0 })
        {
            var lipList = new JsonArray();
            info($"{when}: {lips.Count} turned-in lip(s): faces between an open loop and the fold where the surface turns back, looking toward the loop's axis " +
                 "(a hood's opening hemmed inward). Candidates, cut only when asked (`lip` takes them all, after a `caps` rule in the same --cut those behind a cap; each line below takes one):");
            for (var i = 0; i < lips.Count; i++)
            {
                var l = lips[i];
                info($"  lip {i + 1} on the loop at {Fmt(l.Loop.Centre)} (radius {l.Loop.Radius:0.####}, {l.Loop.Vertices.Count} edges{(l.BehindCap ? ", behind a cap: open once the cap is cut" : "")}): " +
                     $"{l.Faces.Count} faces of part {l.Part}, {MathF.Abs(l.DepthMin) * 1000:0} to {MathF.Abs(l.DepthMax) * 1000:0} mm deep along its axis, the fold along {l.FoldShare * 100:0}% of its far edge; --cut \"{l.Cut}\"");
                lipList.Add(new JsonObject
                {
                    ["lip"] = i + 1, ["loopCentre"] = Json(l.Loop.Centre), ["loopRadius"] = Math.Round(l.Loop.Radius, 4), ["loopEdges"] = l.Loop.Vertices.Count, ["axis"] = Json(l.Loop.Normal),
                    ["faces"] = l.Faces.Count, ["part"] = l.Part, ["depthMm"] = new JsonArray(Math.Round(MathF.Abs(l.DepthMin) * 1000, 1), Math.Round(MathF.Abs(l.DepthMax) * 1000, 1)),
                    ["foldShare"] = Math.Round(l.FoldShare, 3), ["behindCap"] = l.BehindCap, ["cut"] = l.Cut,
                });
            }
            result["lips"] = lipList;
        }
        return result;
    }
}
