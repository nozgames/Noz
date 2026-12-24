//
//  `garment open`: an opening in a fitted item where the skin of named bones passes through it
//  (an ear through a helmet's wall or a hood). The recipe line `open bones="LeftEar* RightEar*"
//  margin=<m> edge=<m>` is applied at every build, after the fit and the skin, to the item as it
//  is about to be written (its vertices at rest in body space, their weights):
//
//    volume   per chain of the named bones (bones whose parent is named go with it: an ear of two
//             bones is one chain), the body's skin weighted to the chain by half or more, grown by
//             `margin`: a point of the item is inside where that skin is nearer than the margin,
//             or where it is inside the body with that skin the nearest. A field per item vertex,
//             below 0 inside.
//    edge     an opening that comes within `edge` of the item's edge (a sheet's open border; a
//             shell's rim, the faces where its outside turns into its inside) runs out to it: the
//             strip between is taken away with the hole (a notch, not an island of material
//             hanging under a hole). An opening that crosses the edge already is a notch as it is.
//    cut      the field's zero line on the item: each face the line crosses is split along it
//             (a crossing per edge, shared by the faces on both sides: welded), the side inside
//             left out. A crossing nearer a corner than `Snap` of its edge moves onto the corner
//             (no sliver). Pieces are triangles or quads cut from one triangle: planar.
//    shell    an item with an inside (the faces near the opening have a face of their own facing
//             them within a few millimetres: the wall's other side) has both walls cut by the same
//             volume; the two rims are joined by a strip of triangles (oriented as the faces they
//             adjoin, so nothing is see-through and no back face shows), its edges against the
//             walls sharp. A single sheet is only cut.
//
//  The item's vertices that stay keep their order; the new ones (on the cut) follow. What each
//  item vertex is in the source is written to the recipe (`written opened=`): the source's vertex,
//  or a point on one of its edges. Through it the hand's marks (painted weights, moved vertices)
//  and the check's comparisons with the source keep working by the source's numbering.
//  New vertices take the weights of the edge they lie on, mixed at their place on it (4 bones in
//  thousandths): they move with the faces they were cut from.
//

using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Rig;

namespace MeshConvert.Garment;

// One `open` line: the bones whose skin passes through the item, how far round it the item is
// taken away, and how near the item's edge the opening may come before it runs out to it.
public sealed class OpenRule
{
    public List<string> Bones = [];         // names, or prefixes with * (LeftEar*)
    public float? Margin;                   // null: the fit's gap
    public float? Edge;                     // null: EdgeShare of the body's height; 0: never runs out
    public int? Smooth;                     // passes the volume is smoothed over the item before the cut (null: DefaultSmooth)
    // How far its bones are expected to swing, in degrees: the check's turns of them (a test pose
    // such as ears_back, the touch sweeps) go no farther for this item (null: as the pose says, 30).
    public float? Swing;

    public const int DefaultSmooth = 2;

    public const float EdgeShare = 0.015f;

    public string Key => string.Join(' ', Bones);
    public bool Names(string bone) => Bones.Any(n => n.EndsWith('*') ? bone.StartsWith(n[..^1], StringComparison.Ordinal) : bone == n);
    public float MarginFor(GarmentRecipe recipe) => Margin ?? recipe.Gap;
    public float EdgeFor(float height) => Edge ?? MathF.Round(EdgeShare * height, 4);
}

// The item's vertices against its source's: an item vertex k < Kept.Length is the source's vertex
// Kept[k]; the next ones lie on a source edge A..B at T (from A).
public sealed class OpenMap
{
    public int[] Kept = [];
    public (int A, int B, float T)[] Made = [];

    public bool IsEmpty => Kept.Length == 0 && Made.Length == 0;
    public int Count => Kept.Length + Made.Length;

    // "0-12 15 17-200 3/7/0.4512 ...": runs of kept source vertices, then the made ones.
    public static OpenMap Parse(string text)
    {
        var kept = new List<int>();
        var made = new List<(int, int, float)>();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Contains('/'))
            {
                var p = word.Split('/');
                made.Add((int.Parse(p[0], CultureInfo.InvariantCulture), int.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture)));
            }
            else if (word.IndexOf('-', 1) is var dash and > 0)
            {
                int a = int.Parse(word[..dash], CultureInfo.InvariantCulture), b = int.Parse(word[(dash + 1)..], CultureInfo.InvariantCulture);
                for (var v = a; v <= b; v++) kept.Add(v);
            }
            else kept.Add(int.Parse(word, CultureInfo.InvariantCulture));
        }
        return new OpenMap { Kept = [.. kept], Made = [.. made] };
    }

    public string Write()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < Kept.Length;)
        {
            var j = i;
            while (j + 1 < Kept.Length && Kept[j + 1] == Kept[j] + 1) j++;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Kept[i].ToString(CultureInfo.InvariantCulture));
            if (j > i) sb.Append('-').Append(Kept[j].ToString(CultureInfo.InvariantCulture));
            i = j + 1;
        }
        foreach (var (a, b, t) in Made)
            sb.Append(' ').Append(a.ToString(CultureInfo.InvariantCulture)).Append('/').Append(b.ToString(CultureInfo.InvariantCulture)).Append('/').Append(RigMath.Num(t, 4));
        return sb.ToString();
    }

    // Item vertex k's place given the source's vertices' places (as placed, as fitted).
    public Vector3 At(int k, IReadOnlyList<Vector3> source) =>
        k < Kept.Length ? source[Kept[k]] : Vector3.Lerp(source[Made[k - Kept.Length].A], source[Made[k - Kept.Length].B], Made[k - Kept.Length].T);

    // Per source vertex: the item vertex that is it, or -1 (cut away).
    public int[] ItemOf(int sourceCount)
    {
        var of = new int[sourceCount];
        Array.Fill(of, -1);
        for (var k = 0; k < Kept.Length; k++)
            if ((uint)Kept[k] < (uint)sourceCount) of[Kept[k]] = k;
        return of;
    }

    // An item's per-vertex values in the source's order (`missing` where the source's vertex is cut
    // away). No map: the item's own, when it has the source's count.
    public static T[] BySource<T>(IReadOnlyList<T> item, string written, int sourceCount, T missing)
    {
        var map = Parse(written);
        if (map.IsEmpty) return item.Count == sourceCount ? [.. item] : throw new ArgumentException($"the item has {item.Count} vertices, its source {sourceCount}, and its recipe no record of an opening: the item's surface was edited");
        if (map.Count != item.Count) throw new ArgumentException($"the item has {item.Count} vertices and its recipe's record of its opening {map.Count}: the item's surface was edited since the tool wrote it");
        var result = new T[sourceCount];
        Array.Fill(result, missing);
        for (var k = 0; k < map.Kept.Length; k++)
            if ((uint)map.Kept[k] < (uint)sourceCount) result[map.Kept[k]] = item[k];
        return result;
    }
}

public sealed class OpenResult
{
    public string Text = "";
    public OpenMap Map = new();
    public JsonObject Report = new();
    public List<string> Lines = [];
    public bool Opened => !Map.IsEmpty;
}

public static class GarmentOpen
{
    public const float Snap = 0.15f;        // a crossing nearer a corner than this share of its edge moves onto the corner
    private const float ThinDegrees = 10;  // a new face with a corner under this is counted thin
    private const float Opposed = -0.7f;    // a wall's other side faces it at least this much (cosine)

    // A chain of named bones (an ear of two bones), with its rule and its skin.
    private sealed class Chain
    {
        public OpenRule Rule = new();
        public List<int> Bones = [];
        public bool[] Bone = [];
        public bool[] Tri = [];             // body triangles of its skin (its share by half or more)
        public float Margin, Edge;
        public int Smooth;
        public string Name = "";
    }

    private static List<Chain> Chains(Rigged body, GarmentRecipe recipe)
    {
        var chains = new List<Chain>();
        var h = body.Mesh.H;
        foreach (var rule in recipe.Openings)
        {
            var named = new bool[body.Bones.Count];
            for (var b = 0; b < named.Length; b++) named[b] = rule.Names(body.Short[b]);
            if (!named.Any(x => x)) throw new ArgumentException($"open {rule.Key}: no bone of {Path.GetFileName(body.Path)} is named so");
            int Root(int b)
            {
                while (body.Bones[b].ParentIndex >= 0 && named[body.Bones[b].ParentIndex]) b = body.Bones[b].ParentIndex;
                return b;
            }
            foreach (var group in Enumerable.Range(0, named.Length).Where(b => named[b]).GroupBy(Root).OrderBy(g => g.Key))
            {
                var c = new Chain { Rule = rule, Bones = group.ToList(), Bone = new bool[body.Bones.Count], Margin = rule.MarginFor(recipe), Edge = rule.EdgeFor(h), Smooth = rule.Smooth ?? OpenRule.DefaultSmooth };
                foreach (var b in c.Bones) c.Bone[b] = true;
                c.Name = string.Join(' ', c.Bones.Select(b => body.Short[b]));
                c.Tri = new bool[body.Mesh.Tris.Length];
                for (var t = 0; t < c.Tri.Length; t++)
                {
                    var (a, bb, cc) = body.Mesh.Tris[t];
                    c.Tri[t] = (Share(body, a, c.Bone) + Share(body, bb, c.Bone) + Share(body, cc, c.Bone)) / 3f >= 0.5f;
                }
                chains.Add(c);
            }
        }
        return chains;
    }

    private static float Share(Rigged body, int vertex, bool[] set)
    {
        var s = 0f;
        foreach (var (bone, w) in body.W[vertex])
            if (set[bone]) s += w;
        return s;
    }

    // The chain's volume at p, below 0 inside: its skin nearer than the margin, or p inside the body
    // nearer that skin than twice its depth (inside an ear, or its root where it joins the head;
    // not inside the head itself, where other skin is far nearer). Continuous: at the body's skin
    // the two agree.
    private static float Field(TriSurface skin, Chain c, Vector3 p)
    {
        var near = skin.Closest(p, float.MaxValue, t => c.Tri[t]);
        if (!near.Found) return float.MaxValue;
        var signed = skin.Signed(p, out _);
        return near.Distance - c.Margin + 2 * MathF.Min(signed, 0);
    }

    // ---- the item's text: its face lines by group, its sharp edges ----

    private sealed class FaceLine
    {
        public int[] Corners = [];
        public string Tail = "";            // what follows the corners on its line (gradient, tone, ...)
        public int Group;
    }

    private static (List<FaceLine> Faces, List<string> Headers, List<(int A, int B)> Sharp, List<string> OtherEdgeLines) ReadFaces(string text, string path)
    {
        var faces = new List<FaceLine>();
        var headers = new List<string>();
        var sharp = new List<(int, int)>();
        var other = new List<string>();
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
        {
            if (name is not ("faces" or "edges")) continue;
            var block = text[start..end].Replace("\r\n", "\n");
            var lines = block.Split('\n');
            if (name == "faces")
            {
                headers.Add(lines[0].TrimEnd());
                foreach (var raw in lines.Skip(1))
                {
                    var line = raw.TrimEnd();
                    var trimmed = line.TrimStart();
                    if (!trimmed.StartsWith("f ", StringComparison.Ordinal)) continue;
                    var at = 2;
                    var corners = new List<int>();
                    while (true)
                    {
                        while (at < trimmed.Length && trimmed[at] == ' ') at++;
                        var stop = at;
                        while (stop < trimmed.Length && char.IsDigit(trimmed[stop])) stop++;
                        if (stop == at || (stop < trimmed.Length && trimmed[stop] != ' ')) break;
                        corners.Add(int.Parse(trimmed[at..stop], CultureInfo.InvariantCulture));
                        at = stop;
                    }
                    var tail = trimmed[at..].Trim();
                    faces.Add(new FaceLine { Corners = [.. corners], Tail = tail.Length > 0 ? " " + tail : "", Group = headers.Count - 1 });
                }
            }
            else
                foreach (var raw in lines.Skip(1))
                {
                    var trimmed = raw.Trim();
                    if (trimmed.Length == 0 || trimmed == "}") continue;
                    var words = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (words[0] == "sharp" && words.Skip(1).All(w => int.TryParse(w, out _)) && words.Length % 2 == 1)
                        for (var k = 1; k + 1 < words.Length; k += 2) sharp.Add((int.Parse(words[k], CultureInfo.InvariantCulture), int.Parse(words[k + 1], CultureInfo.InvariantCulture)));
                    else other.Add(trimmed);
                }
        }
        return (faces, headers, sharp, other);
    }

    private static string NoBlock(string tail)
    {
        var brace = tail.IndexOf('{');
        return brace < 0 ? tail : tail[..brace].TrimEnd();
    }

    private static Vector3 Newell(IReadOnlyList<Vector3> p)
    {
        var n = Vector3.Zero;
        for (var k = 0; k < p.Count; k++)
        {
            var a = p[k];
            var b = p[(k + 1) % p.Count];
            n += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }
        return n.LengthSquared() > 1e-30f ? Vector3.Normalize(n) : Vector3.Zero;
    }

    private static float Ray(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a, e2 = c - a;
        var pv = Vector3.Cross(d, e2);
        var det = Vector3.Dot(e1, pv);
        if (MathF.Abs(det) < 1e-14f) return -1;
        var inv = 1f / det;
        var s = o - a;
        var u = Vector3.Dot(s, pv) * inv;
        if (u < 0 || u > 1) return -1;
        var q = Vector3.Cross(s, e1);
        var v = Vector3.Dot(d, q) * inv;
        if (v < 0 || u + v > 1) return -1;
        return Vector3.Dot(e2, q) * inv;
    }

    private static float LeastAngle(Vector3 a, Vector3 b, Vector3 c)
    {
        static float At(Vector3 p, Vector3 q, Vector3 r)
        {
            Vector3 u = q - p, w = r - p;
            return u.LengthSquared() < 1e-20f || w.LengthSquared() < 1e-20f ? 0 : MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(u), Vector3.Normalize(w)), -1f, 1f)) * 180 / MathF.PI;
        }
        return MathF.Min(At(a, b, c), MathF.Min(At(b, c, a), At(c, a, b)));
    }

    private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        var t = ab.LengthSquared() > 1e-20f ? Math.Clamp(Vector3.Dot(p - a, ab) / ab.LengthSquared(), 0, 1) : 0;
        return (a + ab * t - p).Length();
    }

    private static (int Bone, float W)[] MixWeights((string Bone, float W)[] a, (string Bone, float W)[] b, float t, out string[] names)
    {
        var sum = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (bone, w) in a) sum[bone] = sum.GetValueOrDefault(bone) + w * (1 - t);
        foreach (var (bone, w) in b) sum[bone] = sum.GetValueOrDefault(bone) + w * t;
        names = [.. sum.Keys.OrderBy(k => k, StringComparer.Ordinal)];
        var dense = names.Select(k => sum[k]).ToArray();
        return GarmentSkin.Thousandths(dense, RigMath.MaxInfluences);
    }

    // The opened item's text from the item as built (every source vertex, fitted and weighted).
    public static OpenResult Run(string text, string path, Rigged body, GarmentRecipe recipe)
    {
        var result = new OpenResult { Text = text };
        if (recipe.Openings.Count == 0) return result;
        var file = RigFile.Parse(text, path);
        var n = file.Vertices.Count;
        var pos = file.Vertices.ToArray();
        var weights = file.Weights();
        var (faceLines, headers, sharp, otherEdgeLines) = ReadFaces(text, path);
        if (faceLines.Count != file.Faces.Count) throw new InvalidDataException($"{path}: {faceLines.Count} face lines read against {file.Faces.Count} faces");
        var mesh = RigMesh.Build(pos, file.Faces);
        var weld = mesh.Weld;
        var wn = mesh.P.Length;
        var P = mesh.P;
        var h = body.Mesh.H;
        var chains = Chains(body, recipe);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);

        // ---- the item's triangles (a fan per face), its faces' normals, its border ----
        var tris = new List<(int A, int B, int C, int Face)>();
        var normal = new Vector3[faceLines.Count];
        for (var f = 0; f < faceLines.Count; f++)
        {
            var c = faceLines[f].Corners;
            normal[f] = Newell(c.Select(v => P[weld[v]]).ToList());
            for (var k = 1; k + 1 < c.Length; k++) tris.Add((weld[c[0]], weld[c[k]], weld[c[k + 1]], f));
        }
        var edgeUse = new Dictionary<(int, int), int>();
        foreach (var face in faceLines)
            for (var k = 0; k < face.Corners.Length; k++)
            {
                int a = weld[face.Corners[k]], b = weld[face.Corners[(k + 1) % face.Corners.Length]];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                edgeUse[key] = edgeUse.GetValueOrDefault(key) + 1;
            }
        var border = edgeUse.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToHashSet();

        // ---- which faces are a wall with another side (a shell's), which its rim ----
        var faceOf = new List<int>[wn];
        for (var v = 0; v < wn; v++) faceOf[v] = [];
        for (var f = 0; f < faceLines.Count; f++)
            foreach (var v in faceLines[f].Corners.Select(c => weld[c]).Distinct()) faceOf[v].Add(f);
        var hitAt = new float[faceLines.Count];
        Parallel.For(0, faceLines.Count, f =>
        {
            hitAt[f] = -1;
            if (normal[f] == Vector3.Zero) return;
            var near = new HashSet<int>(faceLines[f].Corners.SelectMany(c => faceOf[weld[c]]));
            var centre = Vector3.Zero;
            foreach (var c in faceLines[f].Corners) centre += P[weld[c]] / faceLines[f].Corners.Length;
            var best = 0.04f * h;
            var found = false;
            foreach (var (a, b, c, g) in tris)
            {
                if (near.Contains(g)) continue;
                var t = Ray(centre, -normal[f], P[a], P[b], P[c]);
                if (t <= 1e-5f || t >= best) continue;
                var tn = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
                if (tn.LengthSquared() < 1e-24f || Vector3.Dot(Vector3.Normalize(tn), normal[f]) > Opposed) continue;
                best = t;
                found = true;
            }
            if (found) hitAt[f] = best;
        });
        var hits = hitAt.Where(t => t > 0).OrderBy(t => t).ToList();
        var thickness = hits.Count > 0 ? hits[hits.Count / 2] : 0f;
        var paired = hitAt.Select(t => t > 0 && t <= 2.5f * thickness + 0.001f).ToArray();
        var rimTris = tris.Where(t => !paired[t.Face]).ToList();
        // Each vertex's point straight through the wall on its other side (a shell's), where there is one.
        var vertexNormal = new Vector3[wn];
        foreach (var (a, b, c, _) in tris)
        {
            var cross = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
            vertexNormal[a] += cross;
            vertexNormal[b] += cross;
            vertexNormal[c] += cross;
        }
        var partner = new Vector3?[wn];
        var neighbours = new List<int>[wn];
        for (var v = 0; v < wn; v++) neighbours[v] = [];
        foreach (var (a, b) in edgeUse.Keys)
        {
            neighbours[a].Add(b);
            neighbours[b].Add(a);
        }
        if (thickness > 0)
            Parallel.For(0, wn, v =>
            {
                if (vertexNormal[v].LengthSquared() < 1e-24f) return;
                var nv = Vector3.Normalize(vertexNormal[v]);
                // The nearest point of a face that faces the other way, behind the vertex, within the wall's thickness.
                var near = new HashSet<int>(faceOf[v]);
                var best = 2.5f * thickness + 0.001f;
                Vector3? found = null;
                foreach (var (a, b, c, g) in tris)
                {
                    if (near.Contains(g)) continue;
                    var tn = Vector3.Cross(P[b] - P[a], P[c] - P[a]);
                    if (tn.LengthSquared() < 1e-24f || Vector3.Dot(Vector3.Normalize(tn), nv) > Opposed) continue;
                    var (u, vv, w) = TriSurface.ClosestOnTriangle(P[v], P[a], P[b], P[c]);
                    var q = P[a] * u + P[b] * vv + P[c] * w;
                    var d = (q - P[v]).Length();
                    if (d >= best || Vector3.Dot(q - P[v], nv) > 0) continue;
                    best = d;
                    found = q;
                }
                partner[v] = found;
            });

        // ---- the field per chain, run out to the edge where it comes near ----
        var phi = new float[chains.Count][];
        var info = new List<JsonObject>();
        var shellOf = new bool[chains.Count];
        for (var ci = 0; ci < chains.Count; ci++)
        {
            var c = chains[ci];
            var field = new float[wn];
            Parallel.For(0, wn, v => field[v] = Field(skin, c, P[v]));
            phi[ci] = field;
            var o = new JsonObject { ["bones"] = c.Name, ["rule"] = c.Rule.Key, ["marginMm"] = R(c.Margin * 1000, 1), ["edgeMm"] = R(c.Edge * 1000, 1) };
            info.Add(o);
            var touched = Enumerable.Range(0, faceLines.Count).Where(f => faceLines[f].Corners.Any(k => field[weld[k]] < 0)).ToList();
            if (touched.Count == 0)
            {
                o["reach"] = "none";
                o["text"] = $"{c.Name}: its skin comes nowhere within {c.Margin * 1000:0.#} mm of the item: nothing opened";
                continue;
            }
            var share = touched.Count(f => paired[f]) / (float)touched.Count;
            var shell = share >= 0.5f && thickness > 0;
            shellOf[ci] = shell;
            // A shell's two walls cut by the volume as one: a vertex is inside when it, or its point
            // straight through the wall, is (the hole goes through the thickness square, the same on both sides).
            if (shell)
                Parallel.For(0, wn, v =>
                {
                    if (partner[v] is { } q) field[v] = MathF.Min(field[v], Field(skin, c, q));
                });
            // Smoothed over the item (each pass half a vertex's own, half its neighbours' mean): the
            // outline a curve, not every bump of the skin and of the low-poly wall.
            for (var v = 0; v < wn; v++) field[v] = Math.Clamp(field[v], -0.2f, 0.2f);
            var raw = (float[])field.Clone();
            var next = new float[wn];
            for (var pass = 0; pass < c.Smooth; pass++)
            {
                for (var v = 0; v < wn; v++)
                {
                    var sum = 0f;
                    foreach (var w in neighbours[v]) sum += field[w];
                    next[v] = neighbours[v].Count > 0 ? 0.5f * field[v] + 0.5f * sum / neighbours[v].Count : field[v];
                }
                Array.Copy(next, field, wn);
            }
            // With what the volume itself says: the smoothing rounds off material reaching into the
            // hole, never puts material back where the skin passes.
            for (var v = 0; v < wn; v++) field[v] = MathF.Min(field[v], raw[v]);
            o["smooth"] = c.Smooth;
            o["kind"] = shell ? "shell" : "sheet";
            o["pairedShare"] = R(share, 2);
            if (shell) o["thicknessMm"] = R(thickness * 1000, 1);
            // The item's edge: a sheet's open border; a shell's rim faces (and any border it has).
            var segments = border.Select(e => (P[e.Item1], P[e.Item2])).ToList();
            var rim = shell ? rimTris : [];
            float EdgeDistance(Vector3 p)
            {
                var d = float.MaxValue;
                foreach (var (a, b) in segments) d = MathF.Min(d, SegmentDistance(p, a, b));
                foreach (var (a, b, cc, _) in rim)
                {
                    var (u, vv, w) = TriSurface.ClosestOnTriangle(p, P[a], P[b], P[cc]);
                    d = MathF.Min(d, (P[a] * u + P[b] * vv + P[cc] * w - p).Length());
                }
                return d;
            }
            if (segments.Count + rim.Count == 0)
            {
                o["reach"] = "hole";
                continue;
            }
            var r = new float[wn];
            Parallel.For(0, wn, v => r[v] = EdgeDistance(P[v]));
            var reached = Enumerable.Range(0, wn).Any(v => field[v] < 0 && r[v] < 1e-4f);
            if (reached)
            {
                o["reach"] = "notch";
                o["text"] = $"{c.Name}: the opening crosses the item's edge: a notch in it";
                continue;
            }
            var gapToEdge = Enumerable.Range(0, wn).Min(v => MathF.Max(field[v], 0) + r[v]);
            o["toEdgeMm"] = R(gapToEdge * 1000, 1);
            if (c.Edge > 0 && gapToEdge < c.Edge)
            {
                for (var v = 0; v < wn; v++) field[v] = MathF.Min(field[v], MathF.Max(field[v], 0) + r[v] - gapToEdge - c.Margin);
                o["reach"] = "runout";
                o["text"] = $"{c.Name}: the opening came {gapToEdge * 1000:0.#} mm from the item's edge (under {c.Edge * 1000:0.#}): run out to it, a notch";
            }
            else
            {
                o["reach"] = "hole";
                o["text"] = $"{c.Name}: a hole, {gapToEdge * 1000:0.#} mm from the item's edge{(c.Edge > 0 ? $" (it runs out to the edge under {c.Edge * 1000:0.#})" : "")}";
            }
        }
        var final = new float[wn];
        var owner = new int[wn];
        for (var v = 0; v < wn; v++)
        {
            final[v] = float.MaxValue;
            owner[v] = -1;
            for (var ci = 0; ci < chains.Count; ci++)
                if (phi[ci][v] < final[v]) { final[v] = phi[ci][v]; owner[v] = ci; }
        }
        if (!final.Any(x => x < 0))
        {
            result.Report = new JsonObject { ["opened"] = false, ["openings"] = new JsonArray(info.Select(x => (JsonNode)x).ToArray()) };
            result.Lines.Add($"open: nothing to open ({string.Join("; ", info.Select(x => (string?)x["text"] ?? (string)x["bones"]!))})");
            return result;
        }
        var before = (float[])final.Clone();

        // ---- a crossing near a corner moves onto it ----
        var snapped = 0;
        var pairs = new HashSet<(int, int)>();
        foreach (var face in faceLines)
        {
            var c = face.Corners.Select(k => weld[k]).ToArray();
            for (var k = 0; k < c.Length; k++) pairs.Add((c[k], c[(k + 1) % c.Length]));
            for (var k = 2; k + 1 < c.Length; k++) pairs.Add((c[0], c[k]));
        }
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var (a, b) in pairs)
            {
                float fa = final[a], fb = final[b];
                if (!((fa < 0 && fb > 0) || (fa > 0 && fb < 0))) continue;
                var t = fa / (fa - fb);
                if (t < Snap) { final[a] = 0; snapped++; changed = true; }
                else if (t > 1 - Snap) { final[b] = 0; snapped++; changed = true; }
            }
        }

        // ---- the cut ----
        var made = new List<(int A, int B, float T)>();      // file vertices and the place between them
        var madePos = new List<Vector3>();
        var madeWeights = new List<(string Bone, float W)[]>();
        var madeOwner = new List<int>();
        var crossing = new Dictionary<(int, int), int>();
        var pushedOut = 0;
        float RawField(Vector3 p)
        {
            var least = float.MaxValue;
            foreach (var c in chains) least = MathF.Min(least, Field(skin, c, p));
            return least;
        }
        float Phi(int r) => r < n ? final[weld[r]] : 0;
        int Wid(int r) => r < n ? weld[r] : wn + (r - n);
        int Cross(int a, int b)
        {
            int wa = weld[a], wb = weld[b];
            var key = wa < wb ? (wa, wb) : (wb, wa);
            if (crossing.TryGetValue(key, out var have)) return have;
            var t = final[wa] / (final[wa] - final[wb]);
            // The line is straight between the values at the corners, the volume is not: a crossing
            // that falls inside it (a helmet's rim vertex 0.9 mm
            // inside the ear) goes out along its edge to the volume's border (the corner outside is).
            if (RawField(Vector3.Lerp(P[wa], P[wb], t)) < 0)
            {
                float inside = t, outside = final[wa] > 0 ? 0 : 1;
                for (var i = 0; i < 16; i++)
                {
                    var mid = 0.5f * (inside + outside);
                    if (RawField(Vector3.Lerp(P[wa], P[wb], mid)) < 0) inside = mid;
                    else outside = mid;
                }
                t = outside;
                pushedOut++;
            }
            var (fa, fb, ft) = a < b ? (a, b, t) : (b, a, 1 - t);
            var j = n + made.Count;
            made.Add((fa, fb, ft));
            madePos.Add(Vector3.Lerp(pos[fa], pos[fb], ft));
            var mixed = MixWeights(weights[fa], weights[fb], ft, out var names);
            madeWeights.Add(mixed.Select(w => (names[w.Bone], w.W)).ToArray());
            madeOwner.Add(final[wa] < 0 ? owner[wa] : owner[wb]);
            crossing[key] = j;
            return j;
        }
        var output = new List<(int[] Corners, string Tail, int Group, int From, int Kind)>();   // kind 0 kept, 1 piece, 2 strip, 3 fill
        int cut = 0, removed = 0, pieces = 0;
        var removedBy = new int[chains.Count];
        var cutBy = new int[chains.Count];
        for (var f = 0; f < faceLines.Count; f++)
        {
            var face = faceLines[f];
            var c = face.Corners;
            var negative = c.Any(k => Phi(k) < 0);
            var positive = c.Any(k => Phi(k) > 0);
            var by = c.Select(k => owner[weld[k]]).Where(o => o >= 0).GroupBy(o => o).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(-1);
            if (!negative && (positive || c.Average(k => before[weld[k]]) >= 0))
            {
                output.Add((c, face.Tail, face.Group, f, 0));
                continue;
            }
            if (!positive)
            {
                removed++;
                if (by >= 0) removedBy[by]++;
                continue;
            }
            cut++;
            if (by >= 0) cutBy[by]++;
            // Split into triangles from the corner whose fan has the largest smallest angle (the
            // pieces are cut from these, so a thin one would make thin pieces).
            var fan = Enumerable.Range(0, c.Length).MaxBy(s0 =>
            {
                var least = 180f;
                for (var k = 1; k + 1 < c.Length; k++)
                {
                    Vector3 a = pos[c[s0]], b = pos[c[(s0 + k) % c.Length]], d = pos[c[(s0 + k + 1) % c.Length]];
                    if (Vector3.Dot(Vector3.Cross(b - a, d - a), normal[f]) <= 0) return -1f;    // a concave face's outside diagonal
                    least = MathF.Min(least, LeastAngle(a, b, d));
                }
                return least;
            });
            c = [.. c.Skip(fan), .. c.Take(fan)];
            for (var k = 1; k + 1 < c.Length; k++)
            {
                int[] tri = [c[0], c[k], c[k + 1]];
                var poly = new List<int>();
                for (var i = 0; i < 3; i++)
                {
                    int a = tri[i], b = tri[(i + 1) % 3];
                    float fa = Phi(a), fb = Phi(b);
                    if (fa >= 0) poly.Add(a);
                    if ((fa < 0 && fb > 0) || (fa > 0 && fb < 0)) poly.Add(Cross(a, b));
                }
                if (poly.Count < 3 || poly.All(q => Phi(q) == 0)) continue;
                Vector3 At(int q) => q < n ? pos[q] : madePos[q - n];
                var area = Vector3.Zero;
                for (var i = 1; i + 1 < poly.Count; i++) area += Vector3.Cross(At(poly[i]) - At(poly[0]), At(poly[i + 1]) - At(poly[0]));
                if (area.Length() < 1e-9f) continue;
                output.Add(([.. poly], NoBlock(face.Tail), face.Group, f, 1));
                pieces++;
            }
        }
        Vector3 Pos(int q) => q < n ? pos[q] : madePos[q - n];

        // ---- the opening's border: edges used once that were not the item's border ----
        (int, int) Origin(int u)
        {
            if (u < wn) return (u, u);
            var (a, b, _) = made[u - wn];
            return (weld[a], weld[b]);
        }
        // Is the edge u..v (welded ids) the item's own border, or a piece of a border edge that was cut.
        bool OnBorder(int u, int v)
        {
            if (u < wn && v < wn) return border.Contains(u < v ? (u, v) : (v, u));
            if (u >= wn && v >= wn) return false;
            var (m, x) = u >= wn ? (u, v) : (v, u);
            var (a, b) = Origin(m);
            return (x == a || x == b) && border.Contains(a < b ? (a, b) : (b, a));
        }
        List<(int From, int To, int Face)> OpeningEdges()
        {
            var use = new Dictionary<(int, int), int>();
            var directed = new List<(int, int, int, int, int)>();   // wid from, wid to, ref from, ref to, face
            for (var o = 0; o < output.Count; o++)
            {
                var c = output[o].Corners;
                for (var k = 0; k < c.Length; k++)
                {
                    int a = c[k], b = c[(k + 1) % c.Length];
                    int wa = Wid(a), wb = Wid(b);
                    if (wa == wb) continue;
                    var key = wa < wb ? (wa, wb) : (wb, wa);
                    use[key] = use.GetValueOrDefault(key) + 1;
                    directed.Add((wa, wb, a, b, o));
                }
            }
            var list = new List<(int, int, int)>();
            foreach (var (wa, wb, a, b, o) in directed)
                if (use[wa < wb ? (wa, wb) : (wb, wa)] == 1 && !OnBorder(wa, wb)) list.Add((a, b, o));
            return list;
        }
        // Loops by following each edge's end to the next edge's start (as the faces run).
        List<List<(int From, int To, int Face)>> Loops(List<(int From, int To, int Face)> edges)
        {
            var next = new Dictionary<int, List<int>>();
            for (var e = 0; e < edges.Count; e++)
            {
                var from = Wid(edges[e].From);
                if (!next.TryGetValue(from, out var l)) next[from] = l = [];
                l.Add(e);
            }
            var used = new bool[edges.Count];
            var loops = new List<List<(int, int, int)>>();
            // An open chain (a sheet's cut from border to border) walked from its start, then the loops.
            var ends = edges.Select(e => Wid(e.To)).ToHashSet();
            var order = Enumerable.Range(0, edges.Count).OrderBy(e => ends.Contains(Wid(edges[e].From)) ? 1 : 0).ThenBy(e => e).ToList();
            foreach (var s in order)
            {
                if (used[s]) continue;
                var loop = new List<(int, int, int)>();
                var e = s;
                while (e >= 0 && !used[e])
                {
                    used[e] = true;
                    loop.Add(edges[e]);
                    var to = Wid(edges[e].To);
                    e = next.TryGetValue(to, out var l) ? l.FirstOrDefault(x => !used[x], -1) : -1;
                }
                loops.Add(loop);
            }
            return loops;
        }
        var opening = Loops(OpeningEdges());
        int LoopOwner(List<(int From, int To, int Face)> loop) =>
            loop.Select(e => e.From >= n ? madeOwner[e.From - n] : owner[weld[e.From]]).Where(o => o >= 0).GroupBy(o => o).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(-1);
        float Span(IEnumerable<int> refs)
        {
            var p = refs.Select(Pos).ToList();
            var d = 0f;
            for (var i = 0; i < p.Count; i++)
                for (var j = i + 1; j < p.Count; j++) d = MathF.Max(d, (p[i] - p[j]).Length());
            return d;
        }
        var loopsJson = new JsonArray();
        foreach (var loop in opening)
        {
            var perimeter = loop.Sum(e => (Pos(e.To) - Pos(e.From)).Length());
            loopsJson.Add(new JsonObject
            {
                ["bones"] = LoopOwner(loop) is var lo and >= 0 ? chains[lo].Name : "", ["edges"] = loop.Count, ["closed"] = Wid(loop[^1].To) == Wid(loop[0].From),
                ["spanMm"] = R(Span(loop.Select(e => e.From)) * 1000, 1), ["perimeterMm"] = R(perimeter * 1000, 1),
                ["wall"] = loop.Count(e => paired[output[e.Face].From]), ["rim"] = loop.Count(e => !paired[output[e.Face].From]),
            });
        }

        // ---- a shell: the two walls' rims joined ----
        var strip = 0;
        var fill = 0;
        var sharpMade = new List<(int, int)>();
        var leftOpen = 0;
        var zips = new JsonArray();
        void Zip(List<int> a, List<int> b, List<int> aFace, List<int> bFace, bool closed)
        {
            // a as its faces run, b the other way: a[i] and b[k] side by side.
            zips.Add(new JsonObject
            {
                ["a"] = a.Count, ["b"] = b.Count, ["closed"] = closed,
                ["sameWay"] = !closed || Vector3.Dot(Newell(a.Select(Pos).ToList()), Newell(b.Select(Pos).ToList())) > 0,
            });
            if (closed)
            {
                var start = Enumerable.Range(0, b.Count).MinBy(k => (Pos(b[k]) - Pos(a[0])).LengthSquared());
                b = [.. b.Skip(start), .. b.Take(start)];
                bFace = [.. bFace.Skip(start), .. bFace.Take(start)];
                a = [.. a, a[0]];
                b = [.. b, b[0]];
                aFace = [.. aFace, aFace[0]];
                bFace = [.. bFace, bFace[0]];
            }
            int i = 0, k = 0;
            while (i < a.Count - 1 || k < b.Count - 1)
            {
                // The shorter diagonal (the two rims kept abreast).
                var advanceA = k == b.Count - 1 || (i < a.Count - 1 && (Pos(a[i + 1]) - Pos(b[k])).Length() <= (Pos(a[i]) - Pos(b[k + 1])).Length());
                if (advanceA)
                {
                    var o = output[aFace[i]];
                    output.Add(([a[i + 1], a[i], b[k]], NoBlock(o.Tail), o.Group, o.From, 2));
                    i++;
                }
                else
                {
                    var o = output[bFace[k]];
                    output.Add(([b[k], b[k + 1], a[i]], NoBlock(o.Tail), o.Group, o.From, 2));
                    k++;
                }
                strip++;
            }
        }
        if (shellOf.Any(s => s))
        {
            // Which wall each face is: the outside (the farther from the body of a face and the point
            // straight through the wall behind it) or the inside; 0 a rim face. The skin the
            // openings are for is left out.
            var named = new bool[body.Mesh.Tris.Length];
            foreach (var c in chains)
                for (var t = 0; t < named.Length; t++) named[t] |= c.Tri[t];
            var side = new int[faceLines.Count];
            Parallel.For(0, faceLines.Count, f =>
            {
                if (!paired[f]) return;
                var centre = Vector3.Zero;
                foreach (var c in faceLines[f].Corners) centre += P[weld[c]] / faceLines[f].Corners.Length;
                // The farther from the skin of the face and its other side is the outside.
                var other = centre - normal[f] * hitAt[f];
                var mine = skin.Closest(centre, float.MaxValue, t => !named[t]);
                var theirs = skin.Closest(other, float.MaxValue, t => !named[t]);
                side[f] = !mine.Found || !theirs.Found || mine.Distance >= theirs.Distance ? 1 : -1;
            });
            // One wall is one piece of faces between rims: each piece takes the side most of its faces say
            // (skin outside the item, an arm's beyond the wall, misleads a face or two).
            var piece = Enumerable.Range(0, faceLines.Count).ToArray();
            int Piece(int f) { while (piece[f] != f) f = piece[f] = piece[piece[f]]; return f; }
            var facesOfEdge = new Dictionary<(int, int), List<int>>();
            for (var f = 0; f < faceLines.Count; f++)
            {
                if (!paired[f]) continue;
                var c = faceLines[f].Corners;
                for (var k = 0; k < c.Length; k++)
                {
                    int a = weld[c[k]], b = weld[c[(k + 1) % c.Length]];
                    var key = a < b ? (a, b) : (b, a);
                    if (!facesOfEdge.TryGetValue(key, out var l)) facesOfEdge[key] = l = [];
                    l.Add(f);
                }
            }
            foreach (var l in facesOfEdge.Values)
                for (var k = 1; k < l.Count; k++) piece[Piece(l[k])] = Piece(l[0]);
            var vote = new Dictionary<int, int>();
            for (var f = 0; f < faceLines.Count; f++)
                if (paired[f]) vote[Piece(f)] = vote.GetValueOrDefault(Piece(f)) + side[f];
            for (var f = 0; f < faceLines.Count; f++)
                if (paired[f] && vote[Piece(f)] != 0) side[f] = Math.Sign(vote[Piece(f)]);
            int Side((int From, int To, int Face) e) => side[output[e.Face].From];
            var shellLoops = opening.Where(l => LoopOwner(l) is var o && o >= 0 && shellOf[o]).ToList();
            // A run as its vertices (its last edge's end too when open) and the face each edge belongs to.
            static (List<int> V, List<int> F) Chain(List<(int From, int To, int Face)> run, bool closeEnd) =>
                ([.. run.Select(e => e.From), .. closeEnd ? new[] { run[^1].To } : []], [.. run.Select(e => e.Face), .. closeEnd ? new[] { run[^1].Face } : []]);
            Vector3 Mid(List<(int From, int To, int Face)> run) => run.Aggregate(Vector3.Zero, (acc, e) => acc + Pos(e.From)) / run.Count;
            var whole = new List<(List<(int From, int To, int Face)> Loop, int Side)>();
            foreach (var loop in shellLoops)
            {
                var isClosed = Wid(loop[^1].To) == Wid(loop[0].From);
                if (!isClosed) { leftOpen++; continue; }
                var sides = loop.Select(Side).ToArray();
                // Rim edges between two edges of one wall belong to that wall; between the two walls they are the turn.
                var known = Enumerable.Range(0, sides.Length).Where(e => sides[e] != 0).ToList();
                if (known.Count == 0) { leftOpen++; continue; }
                var label = new int[sides.Length];
                for (var e = 0; e < sides.Length; e++)
                {
                    if (sides[e] != 0) { label[e] = sides[e]; continue; }
                    int prior = sides[known.LastOrDefault(k => k < e, known[^1])], next = sides[known.FirstOrDefault(k => k > e, known[0])];
                    label[e] = prior == next ? prior : 0;
                }
                if (label.All(x => x == label[0]))
                {
                    whole.Add((loop, label[0]));
                    continue;
                }
                // Through the rim: the loop in runs, one wall each, the turns between left out.
                var first = Enumerable.Range(0, label.Length).First(e => label[e] != 0 && label[(e - 1 + label.Length) % label.Length] != label[e]);
                var runs = new List<(List<(int From, int To, int Face)> Run, int Side)>();
                for (var k = 0; k < loop.Count; k++)
                {
                    var e = (first + k) % loop.Count;
                    if (label[e] == 0) continue;
                    if (runs.Count == 0 || runs[^1].Side != label[e] || label[(e - 1 + label.Length) % label.Length] == 0) runs.Add(([], label[e]));
                    runs[^1].Run.Add(loop[e]);
                }
                var outer = runs.Where(r => r.Side > 0).ToList();
                var inner = runs.Where(r => r.Side < 0).ToList();
                foreach (var a in outer)
                {
                    if (inner.Count == 0) { leftOpen++; break; }
                    var b = inner.MinBy(r => (Mid(r.Run) - Mid(a.Run)).LengthSquared());
                    inner.Remove(b);
                    var (av, af) = Chain(a.Run, true);
                    var (bv, bf) = Chain(b.Run, true);
                    bv.Reverse();
                    bf.Reverse();
                    // b walked backwards: each step's face is that of the edge it walks back along.
                    bf = [.. bf.Skip(1), bf[^1]];
                    Zip(av, bv, af, bf, false);
                    foreach (var e in a.Run.Concat(b.Run)) sharpMade.Add((e.From, e.To));
                }
                leftOpen += inner.Count;
            }
            // Holes not reaching the rim: each outside loop with the inside loop nearest it.
            Vector3 Centre(List<(int From, int To, int Face)> l) => l.Aggregate(Vector3.Zero, (acc, e) => acc + Pos(e.From)) / l.Count;
            var insides = whole.Where(w => w.Side < 0).Select(w => w.Loop).ToList();
            foreach (var (loop, _) in whole.Where(w => w.Side > 0))
            {
                var y = insides.Count == 0 ? null : insides.MinBy(l => (Centre(l) - Centre(loop)).LengthSquared());
                if (y == null || (Centre(y) - Centre(loop)).Length() > MathF.Max(4 * thickness, 0.02f * h)) { leftOpen++; continue; }
                insides.Remove(y);
                var (av, af) = Chain(loop, false);
                var (bv, bf) = Chain(y, false);
                // b walked backwards: vertex k's face is that of the edge ending at it.
                var bvr = new List<int>();
                var bfr = new List<int>();
                for (var k = bv.Count - 1; k >= 0; k--)
                {
                    bvr.Add(bv[k]);
                    bfr.Add(bf[(k - 1 + bf.Count) % bf.Count]);
                }
                Zip(av, bvr, af, bfr, true);
                foreach (var e in loop.Concat(y)) sharpMade.Add((e.From, e.To));
            }
            leftOpen += insides.Count;
            // What the strips left between them (a rim's few edges at a notch's mouth): filled, when small.
            foreach (var loop in Loops(OpeningEdges()))
            {
                var closedLoop = Wid(loop[^1].To) == Wid(loop[0].From);
                var lo = LoopOwner(loop);
                if (!closedLoop || lo < 0 || !shellOf[lo] || loop.Count > 12 || Span(loop.Select(e => e.From)) > MathF.Max(3 * thickness, 0.008f)) continue;
                var v = loop.Select(e => e.From).Reverse().ToList();
                var o = output[loop[0].Face];
                for (var k = 1; k + 1 < v.Count; k++)
                {
                    output.Add(([v[0], v[k], v[k + 1]], NoBlock(o.Tail), o.Group, o.From, 3));
                    fill++;
                }
            }
        }
        var openAfter = Loops(OpeningEdges()).Where(l => LoopOwner(l) is var o && o >= 0 && shellOf[o]).ToList();

        // ---- the sharp edges: the source's where they still are (a cut one by its piece), the rims' ----
        var faceEdges = new HashSet<(int, int)>();
        foreach (var (c, _, _, _, _) in output)
            for (var k = 0; k < c.Length; k++)
            {
                int a = Wid(c[k]), b = Wid(c[(k + 1) % c.Length]);
                faceEdges.Add(a < b ? (a, b) : (b, a));
            }
        var sharpOut = new List<(int, int)>();
        var sharpSeen = new HashSet<(int, int)>();
        void Sharp(int a, int b)
        {
            int wa = Wid(a), wb = Wid(b);
            var key = wa < wb ? (wa, wb) : (wb, wa);
            if (wa == wb || !faceEdges.Contains(key) || !sharpSeen.Add(key)) return;
            sharpOut.Add((a, b));
        }
        foreach (var (a, b) in sharp)
        {
            if ((uint)a >= (uint)n || (uint)b >= (uint)n) continue;
            Sharp(a, b);
            int wa = weld[a], wb = weld[b];
            if (crossing.TryGetValue(wa < wb ? (wa, wb) : (wb, wa), out var m))
            {
                Sharp(a, m);
                Sharp(m, b);
            }
        }
        foreach (var (a, b) in sharpMade) Sharp(a, b);

        // ---- the item's vertices that stay in order, the new ones after ----
        var usedOld = new SortedSet<int>();
        var usedNew = new SortedSet<int>();
        foreach (var (c, _, _, _, _) in output)
            foreach (var q in c)
                if (q < n) usedOld.Add(q);
                else usedNew.Add(q - n);
        var index = new Dictionary<int, int>();
        foreach (var v in usedOld) index[v] = index.Count;
        foreach (var j in usedNew) index[n + j] = index.Count;
        result.Map = new OpenMap { Kept = [.. usedOld], Made = [.. usedNew.Select(j => made[j])] };

        // ---- the text ----
        var newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var vertexLines = new List<string>();
        var indent = "    ";
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
            if (name == "vertices")
                foreach (var raw in text[start..end].Replace("\r\n", "\n").Split('\n'))
                    if (raw.TrimStart().StartsWith("v ", StringComparison.Ordinal))
                    {
                        indent = raw[..(raw.Length - raw.TrimStart().Length)];
                        vertexLines.Add(raw.TrimEnd());
                    }
        if (vertexLines.Count != n) throw new InvalidDataException($"{path}: {vertexLines.Count} vertex lines against {n} vertices");
        var vb = new StringBuilder("vertices {").Append(newline);
        foreach (var v in usedOld) vb.Append(vertexLines[v]).Append(newline);
        foreach (var j in usedNew)
        {
            var p = madePos[j];
            vb.Append(indent).Append("v ").Append(RigMath.Num(p.X, 4)).Append(' ').Append(RigMath.Num(p.Y, 4)).Append(' ').Append(RigMath.Num(p.Z, 4));
            if (madeWeights[j].Length > 0) vb.Append(" { ").Append(string.Join("; ", madeWeights[j].Select(w => $"w {RigMath.KdlString(w.Bone)} {RigMath.Num(w.W, RigMath.WeightDecimals)}"))).Append(" }");
            vb.Append(newline);
        }
        vb.Append('}').Append(newline);
        var groupText = new string[headers.Count];
        for (var g = 0; g < headers.Count; g++)
        {
            var faces = output.Where(o => o.Group == g).ToList();
            if (faces.Count == 0) { groupText[g] = ""; continue; }
            var fb = new StringBuilder(headers[g]).Append(newline);
            foreach (var (c, tail, _, _, _) in faces) fb.Append(indent).Append("f ").Append(string.Join(' ', c.Select(q => index[q].ToString(CultureInfo.InvariantCulture)))).Append(tail).Append(newline);
            groupText[g] = fb.Append('}').Append(newline).ToString();
        }
        var eb = new StringBuilder();
        if (sharpOut.Count + otherEdgeLines.Count > 0)
        {
            eb.Append("edges {").Append(newline);
            foreach (var line in otherEdgeLines) eb.Append(indent).Append(line).Append(newline);
            foreach (var (a, b) in sharpOut) eb.Append(indent).Append("sharp ").Append(index[a]).Append(' ').Append(index[b]).Append(newline);
            eb.Append('}').Append(newline);
        }
        var sb = new StringBuilder();
        var cursor = 0;
        var group = 0;
        var edgesWritten = false;
        foreach (var (name, start, end) in RigMath.TopLevelSpans(text))
        {
            if (name is not ("vertices" or "faces" or "edges")) continue;
            sb.Append(text, cursor, start - cursor);
            if (name == "vertices") sb.Append(vb);
            else if (name == "faces") sb.Append(groupText[group++]);
            else { sb.Append(eb); edgesWritten = true; }
            cursor = end;
        }
        sb.Append(text, cursor, text.Length - cursor);
        if (!edgesWritten && eb.Length > 0) sb.Append(eb);
        result.Text = sb.ToString();

        // ---- what it did, in numbers ----
        var outPos = new List<Vector3>();
        foreach (var v in usedOld) outPos.Add(pos[v]);
        foreach (var j in usedNew) outPos.Add(madePos[j]);
        var outFaces = output.Select(o => o.Corners.Select(q => index[q]).ToArray()).ToList();
        var shortest = float.MaxValue;
        var smallest = 180f;
        var smallestOf = new float[4];
        Array.Fill(smallestOf, 180f);
        var thin = new int[4];
        foreach (var (c, _, _, _, kind) in output)
        {
            var least = 180f;
            for (var k = 0; k < c.Length; k++)
            {
                Vector3 a = Pos(c[k]), b = Pos(c[(k + 1) % c.Length]), before0 = Pos(c[(k - 1 + c.Length) % c.Length]);
                if (kind != 0) shortest = MathF.Min(shortest, (b - a).Length());
                var u = b - a;
                var w = before0 - a;
                if (u.LengthSquared() > 1e-20f && w.LengthSquared() > 1e-20f)
                    least = MathF.Min(least, MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(u), Vector3.Normalize(w)), -1f, 1f)) * 180 / MathF.PI);
            }
            smallestOf[kind] = MathF.Min(smallestOf[kind], least);
            if (least < ThinDegrees) thin[kind]++;
            if (kind != 0) smallest = MathF.Min(smallest, least);
        }
        for (var ci = 0; ci < chains.Count; ci++)
        {
            info[ci]["facesCut"] = cutBy[ci];
            info[ci]["facesRemoved"] = removedBy[ci];
        }
        var planar = Measures.NotPlanar(outPos, outFaces);
        result.Report = new JsonObject
        {
            ["opened"] = true,
            ["openings"] = new JsonArray(info.Select(x => (JsonNode)x).ToArray()),
            ["vertices"] = new JsonArray(n, outPos.Count), ["faces"] = new JsonArray(faceLines.Count, output.Count),
            ["facesCut"] = cut, ["facesRemoved"] = removed, ["piecesAdded"] = pieces, ["stripFaces"] = strip, ["fillFaces"] = fill,
            ["newVertices"] = usedNew.Count, ["snapped"] = snapped, ["snapShare"] = Snap, ["pushedOut"] = pushedOut,
            ["loops"] = loopsJson, ["loopsLeftOpen"] = openAfter.Count, ["zips"] = zips, ["shell"] = thickness > 0 ? new JsonObject { ["thicknessMm"] = R(thickness * 1000, 1), ["pairedFaces"] = paired.Count(x => x), ["faces"] = paired.Length } : null,
            ["shortestNewEdgeMm"] = R(shortest == float.MaxValue ? 0 : shortest * 1000, 2), ["smallestNewAngle"] = R(smallest, 1),
            ["smallestAngle"] = new JsonObject
            {
                ["modelsOwn"] = smallestOf[0] < 180 ? R(smallestOf[0], 1) : null, ["pieces"] = smallestOf[1] < 180 ? R(smallestOf[1], 1) : null,
                ["strip"] = smallestOf[2] < 180 ? R(smallestOf[2], 1) : null, ["fill"] = smallestOf[3] < 180 ? R(smallestOf[3], 1) : null,
            },
            ["thinFaces"] = new JsonObject { ["under"] = ThinDegrees, ["modelsOwn"] = thin[0], ["pieces"] = thin[1], ["strip"] = thin[2], ["fill"] = thin[3] },
            ["notPlanar"] = planar["count"]!.GetValue<int>(),
        };
        string A(int kind) => smallestOf[kind] < 180 ? smallestOf[kind].ToString("0.#", CultureInfo.InvariantCulture) : "-";
        result.Lines.Add($"open: {string.Join("; ", info.Select(x => (string?)x["text"] ?? (string)x["bones"]!))}");
        result.Lines.Add($"open: {cut} faces split, {removed} left out, {pieces} pieces, {strip} strip and {fill} fill faces between the walls, {usedNew.Count} new vertices ({snapped} crossings moved onto a corner{(pushedOut > 0 ? $", {pushedOut} moved out of the volume along their edge" : "")}); " +
                         $"{opening.Count} opening loops{(shellOf.Any(x => x) ? $", {openAfter.Count} of a shell's left open" : " (a sheet's: open by design)")}; faces {faceLines.Count} -> {output.Count}, vertices {n} -> {outPos.Count}; shortest new edge {shortest * 1000:0.0} mm, smallest angle {smallest:0.#} degrees (pieces {A(1)}, strip {A(2)}, the model's own faces {A(0)}; under {ThinDegrees}: {thin[1]} pieces, {thin[2]} strip, {thin[0]} of the model's own), {planar["count"]} faces not planar");
        return result;
    }

    private static double R(double v, int digits) => Math.Round(v, digits);

    // ---- what the check says of an opened item ----

    // The new vertices of an opened item (on its cut) in groups a little apart: one per opening.
    // The vertices on an opened item's cut (the new ones and those beside them), a group per
    // opening: joined along the item's edges, and groups nearer than 3% of the body's height one.
    public static List<List<int>> Groups(IReadOnlyList<Vector3> item, IReadOnlyList<int[]> faces, OpenMap map, float height)
    {
        var made = new bool[item.Count];
        for (var k = map.Kept.Length; k < Math.Min(item.Count, map.Count); k++) made[k] = true;
        var on = (bool[])made.Clone();
        var edges = new List<(int, int)>();
        foreach (var face in faces)
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                edges.Add((a, b));
                if (made[a]) on[b] = true;
                if (made[b]) on[a] = true;
            }
        var root = Enumerable.Range(0, item.Count).ToArray();
        int Find(int v) { while (root[v] != v) v = root[v] = root[root[v]]; return v; }
        foreach (var (a, b) in edges)
            if (on[a] && on[b]) root[Find(a)] = Find(b);
        var groups = Enumerable.Range(0, item.Count).Where(v => on[v]).GroupBy(Find).Select(g => g.ToList()).ToList();
        var reach = 0.03f * height;
        for (var merged = true; merged;)
        {
            merged = false;
            for (var i = 0; i < groups.Count && !merged; i++)
                for (var j = i + 1; j < groups.Count && !merged; j++)
                    if (groups[i].Any(a => groups[j].Any(b => (item[a] - item[b]).LengthSquared() < reach * reach)))
                    {
                        groups[i].AddRange(groups[j]);
                        groups.RemoveAt(j);
                        merged = true;
                    }
        }
        return [.. groups.Where(g => g.Any(v => made[v])).OrderBy(g => g.Average(k => item[k].X))];
    }

    // The openings at rest: each one's place and size, the named skin's distance to the item and
    // how far it comes through, the item's open loops.
    public static JsonObject? Facts(WearSubject s)
    {
        if (s.Recipe is not { Openings.Count: > 0 } recipe) return null;
        var body = s.Worn.Body;
        var rig = s.Rig;
        var h = body.Mesh.H;
        var map = OpenMap.Parse(recipe.WrittenOpened);
        var itemSurface = new TriSurface(rig.Mesh.P, rig.Mesh.Tris);
        var skin = new TriSurface(body.Mesh.P, body.Mesh.Tris);
        var chains = Chains(body, recipe);
        var list = new JsonArray();
        foreach (var c in chains)
        {
            // The chain's skin vertices: how near the item comes, and the item through them.
            var verts = new HashSet<int>();
            for (var t = 0; t < c.Tri.Length; t++)
                if (c.Tri[t]) { verts.Add(body.Mesh.Tris[t].A); verts.Add(body.Mesh.Tris[t].B); verts.Add(body.Mesh.Tris[t].C); }
            var clear = float.MaxValue;
            var clearAt = Vector3.Zero;
            foreach (var v in verts)
            {
                var hit = itemSurface.Closest(body.Mesh.P[v]);
                if (hit.Found && hit.Distance < clear) { clear = hit.Distance; clearAt = hit.Point; }
            }
            var through = 0f;
            var under = 0;
            foreach (var p in rig.Mesh.P)
            {
                var d = skin.Signed(p, out var hit);
                if (!hit.Found || d >= -1e-5f || !c.Tri[hit.Tri]) continue;
                under++;
                through = MathF.Max(through, -d);
            }
            var crossings = 0;
            foreach (var (a, b) in GarmentFit.Edges(rig.Mesh.Tris))
                if (skin.Segment(rig.Mesh.P[a], rig.Mesh.P[b], t => c.Tri[t]) >= 0) crossings++;
            var bodyEdges = new HashSet<(int, int)>();
            for (var t = 0; t < c.Tri.Length; t++)
                if (c.Tri[t])
                {
                    var (a, b, cc) = body.Mesh.Tris[t];
                    foreach (var (i, j) in new[] { (a, b), (b, cc), (cc, a) }) bodyEdges.Add(i < j ? (i, j) : (j, i));
                }
            foreach (var (i, j) in bodyEdges)
                if (itemSurface.Segment(body.Mesh.P[i], body.Mesh.P[j]) >= 0) crossings++;
            list.Add(new JsonObject
            {
                ["bones"] = c.Name, ["rule"] = c.Rule.Key, ["marginMm"] = R(c.Margin * 1000, 1),
                ["clearMm"] = R(clear == float.MaxValue ? -1 : clear * 1000, 1), ["clearAt"] = new JsonArray(R(clearAt.X, 3), R(clearAt.Y, 3), R(clearAt.Z, 3)),
                ["throughMm"] = R(through * 1000, 1), ["under"] = under, ["crossings"] = crossings,
            });
        }
        var groups = Groups(rig.File.Vertices, rig.File.Faces, map, h);
        var holes = new JsonArray();
        foreach (var g in groups)
        {
            var centre = g.Aggregate(Vector3.Zero, (a, k) => a + rig.File.Vertices[k]) / g.Count;
            var span = 0f;
            for (var i = 0; i < g.Count; i++)
                for (var j = i + 1; j < g.Count; j++) span = MathF.Max(span, (rig.File.Vertices[g[i]] - rig.File.Vertices[g[j]]).Length());
            Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
            foreach (var k in g) { lo = Vector3.Min(lo, rig.File.Vertices[k]); hi = Vector3.Max(hi, rig.File.Vertices[k]); }
            holes.Add(new JsonObject
            {
                ["vertices"] = g.Count, ["centre"] = new JsonArray(R(centre.X, 3), R(centre.Y, 3), R(centre.Z, 3)), ["spanMm"] = R(span * 1000, 1),
                ["boxMm"] = new JsonArray(R((hi.X - lo.X) * 1000, 1), R((hi.Y - lo.Y) * 1000, 1), R((hi.Z - lo.Z) * 1000, 1)),
            });
        }
        // The item's open loops (a shell sealed by its strips has none; a sheet its own border and its holes).
        var use = new Dictionary<(int, int), int>();
        foreach (var face in rig.Mesh.Faces)
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                use[key] = use.GetValueOrDefault(key) + 1;
            }
        var borderEdges = use.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToList();
        var root = Enumerable.Range(0, rig.Mesh.P.Length).ToArray();
        int Find(int v) { while (root[v] != v) v = root[v] = root[root[v]]; return v; }
        foreach (var (a, b) in borderEdges) root[Find(a)] = Find(b);
        var loops = borderEdges.Select(e => Find(e.Item1)).Distinct().Count();
        var text = string.Join("; ", list.Select(x => $"{x!["bones"]}: {(x["throughMm"]!.GetValue<double>() > 0 ? $"{x["throughMm"]} mm THROUGH the item ({x["under"]} points, {x["crossings"]} crossings)" : $"clear by {x["clearMm"]} mm ({x["crossings"]} crossings)")}")) +
                   $"; openings: {string.Join(", ", holes.Select(x => $"{x!["spanMm"]} mm across"))}; the item's open loops {loops}, edges used by more than two faces {use.Count(kv => kv.Value > 2)}";
        return new JsonObject
        {
            ["bones"] = list, ["openings"] = holes, ["openLoops"] = loops, ["borderEdges"] = borderEdges.Count, ["edgesOver2"] = use.Count(kv => kv.Value > 2),
            ["madeVertices"] = map.Made.Length, ["text"] = text,
        };
    }
}
