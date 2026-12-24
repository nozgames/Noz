//
//  `weld`: the vertices of a .mesh that lie on the same spot joined, in place (README
//  "Twin vertices joined"). Which can be joined and which can't is the engine's MeshWeld, the same the
//  mesh editor's Merge by Distance follows; here it is applied to the file: the document read as KDL, the
//  joined vertices' lines out, every index after them lower, everything else as it was written.
//
//    WeldFile.Read     a .mesh's document, its positions, faces, parts, shading and weights
//    WeldFile.Plan     what joins (whole file or one part), at 0 mm or within a distance
//    WeldFile.Write    the document with the plan done to it, as text
//    WeldFile.Fresh    a text a converter is about to write, without the twins its rounding made
//

using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using NoZ;
using NoZ.Editor.Graphics3D;

namespace MeshConvert;

public sealed class WeldFile
{
    public string Path = "";
    public KdlDocument Document = new();
    public List<KdlNode> VertexNodes = [];
    public List<KdlNode> FaceNodes = [];
    public List<string> Parts = [];                             // per face: its part, "" for none
    public List<Vector3> Positions = [];
    public List<int[]> Faces = [];
    public List<bool> Drawn = [];                               // per face: not role=collision or shot
    public List<bool> Stops = [];                               // per face: a player walks on it or bumps into it
    private readonly List<int> _body = [];
    private readonly List<bool> _fused = [];
    private readonly List<(string Bone, float Weight)[]> _weights = [];

    public static WeldFile Read(string path) => Parse(File.ReadAllText(path), path);

    // A file without a surface of its own (a kit, a variant) has no faces.
    public static WeldFile Parse(string text, string path)
    {
        var file = new WeldFile { Path = path, Document = KdlDocument.Parse(text, path) };
        foreach (var v in file.Document.NodesNamed("vertices").SelectMany(n => n.ChildrenNamed("v")))
        {
            file.VertexNodes.Add(v);
            file.Positions.Add(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
            file._weights.Add([.. v.ChildrenNamed("w").Select(w => (w.GetString(0), w.GetFloat(1)))]);
        }
        // Parts move and collide on their own, and what is drawn is never one with what only collides.
        var bodies = new Dictionary<(string, string), int>();
        var angled = file.Document.Node("smooth_angle") != null;
        foreach (var group in file.Document.NodesNamed("faces"))
        {
            var part = group.PropString("part", "");
            var key = (part, group.PropString("role", "render"));
            if (!bodies.TryGetValue(key, out var body)) bodies[key] = body = bodies.Count;
            var smooth = group.PropBool("smooth", false);
            var drawn = MeshText.IsDrawn(group);
            var stops = group.PropString("role", "render") is "collision" or "both" && group.PropString("kind", "solid") != "monsterclip";
            foreach (var f in group.ChildrenNamed("f"))
            {
                var corners = new int[f.ArgCount];
                for (var k = 0; k < corners.Length; k++)
                {
                    corners[k] = f.GetInt(k);
                    if ((uint)corners[k] >= (uint)file.Positions.Count) throw f.Error($"face corner {corners[k]} is not one of the {file.Positions.Count} vertices");
                }
                if (corners.Length < 3) throw f.Error("a face needs at least three corners");
                file.FaceNodes.Add(f);
                file.Faces.Add(corners);
                file.Parts.Add(part);
                file.Drawn.Add(drawn);
                file.Stops.Add(stops);
                file._body.Add(body);
                file._fused.Add(!angled && f.PropBool("smooth", smooth));
            }
        }
        foreach (var edge in file.Sharp())
            for (var k = 0; k < 2; k++)
                if ((uint)edge.GetInt(k) >= (uint)file.Positions.Count) throw edge.Error($"sharp edge end {edge.GetInt(k)} is not one of the {file.Positions.Count} vertices");
        return file;
    }

    private IEnumerable<KdlNode> Sharp() => Document.NodesNamed("edges").SelectMany(n => n.ChildrenNamed("sharp"));

    // distance in metres; part: only that part's vertices.
    public MeshWeldPlan Plan(float distance = 0, string? part = null)
    {
        bool[]? allowed = null;
        if (part != null)
        {
            allowed = new bool[Positions.Count];
            for (var f = 0; f < Faces.Count; f++)
                if (Parts[f] == part)
                    foreach (var v in Faces[f]) allowed[v] = true;
        }
        return MeshWeld.Plan(new MeshWeldInput
        {
            Positions = Positions, Faces = Faces, Body = _body, Fused = _fused, Allowed = allowed, Distance = distance,
            Weights = _weights.Any(w => w.Length > 0) ? v => _weights[v] : null,
        });
    }

    // Each vertex's index once the plan is done (-1: joined into another, or its last face vanished),
    // and whether each face stays.
    public (int[] Index, bool[] Kept) Numbering(MeshWeldPlan plan)
    {
        var kept = new bool[Faces.Count];
        Array.Fill(kept, true);
        foreach (var f in plan.Vanished) kept[f] = false;
        var before = new bool[Positions.Count];
        var after = new bool[Positions.Count];
        for (var f = 0; f < Faces.Count; f++)
            foreach (var v in Faces[f])
            {
                before[v] = true;
                if (kept[f]) after[plan.Into[v]] = true;
            }
        var index = new int[Positions.Count];
        var count = 0;
        for (var v = 0; v < index.Length; v++) index[v] = plan.Into[v] != v || (before[v] && !after[v]) ? -1 : count++;
        return (index, kept);
    }

    // The document changed to the plan (this WeldFile is used up by it) and written.
    public string Write(MeshWeldPlan plan)
    {
        var vanished = plan.Vanished.ToHashSet();
        var edges = new HashSet<(int, int)>();
        var edgesBefore = new HashSet<(int, int)>();
        static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
        for (var f = 0; f < Faces.Count; f++)
        {
            var corners = Faces[f];
            for (var k = 0; k < corners.Length; k++) edgesBefore.Add(Key(corners[k], corners[(k + 1) % corners.Length]));
            if (vanished.Contains(f)) continue;
            var kept = plan.KeptCorners(corners);
            for (var k = 0; k < kept.Count; k++) edges.Add(Key(plan.Into[corners[kept[k]]], plan.Into[corners[kept[(k + 1) % kept.Count]]]));
        }

        var (index, _) = Numbering(plan);
        var gone = new HashSet<KdlNode>(ReferenceEqualityComparer.Instance);
        for (var v = 0; v < index.Length; v++)
            if (index[v] < 0) gone.Add(VertexNodes[v]);
        foreach (var node in Document.NodesNamed("vertices")) node.Children?.RemoveAll(gone.Contains);

        for (var f = 0; f < Faces.Count; f++)
        {
            var node = FaceNodes[f];
            if (vanished.Contains(f))
            {
                gone.Add(node);
                continue;
            }
            var corners = Faces[f];
            var kept = plan.KeptCorners(corners);
            node.Args.Clear();
            foreach (var k in kept) node.AddArg(index[plan.Into[corners[k]]]);
            if (kept.Count == corners.Length || node.Child("tone") is not { } tones) continue;
            var values = tones.Args.ToList();
            tones.Args.Clear();
            foreach (var k in kept.Where(k => k < values.Count)) tones.AddArg(values[k]);
        }
        foreach (var node in Document.NodesNamed("faces")) node.Children?.RemoveAll(gone.Contains);
        Document.Nodes.RemoveAll(n => n.Name == "faces" && n.Children is not { Count: > 0 });

        // Marks move to the kept vertices: two on one edge are one, one whose edge closed up goes.
        var marked = new HashSet<(int, int)>();
        foreach (var node in Document.NodesNamed("edges"))
            node.Children?.RemoveAll(edge =>
            {
                if (edge.Name != "sharp") return false;
                int a = edge.GetInt(0), b = edge.GetInt(1);
                int ia = plan.Into[a], ib = plan.Into[b];
                if (ia == ib || index[ia] < 0 || index[ib] < 0) return true;
                if (edgesBefore.Contains(Key(a, b)) && !edges.Contains(Key(ia, ib))) return true;
                if (!marked.Add(Key(ia, ib))) return true;
                edge.Args[0] = KdlValue.FromNumber(index[ia]);
                edge.Args[1] = KdlValue.FromNumber(index[ib]);
                return false;
            });
        var creases = plan.Creases.Where(c => !marked.Contains(Key(c.A, c.B))).ToList();
        if (creases.Count > 0)
        {
            var target = Document.Node("edges");
            if (target == null) Document.Nodes.Insert(Document.Nodes.FindLastIndex(n => n.Name == "faces") + 1, target = new KdlNode("edges"));
            foreach (var (a, b) in creases) target.AddChild(new KdlNode("sharp").AddArg(index[a]).AddArg(index[b]));
        }
        Document.Nodes.RemoveAll(n => n.Name == "edges" && n.Children is not { Count: > 0 });
        return KdlWriter.Write(Document);
    }

    // What a converter is about to write: it welds the model before it scales and rounds it, so two
    // vertices under 0.1 mm apart can be written on one spot.
    public static string Fresh(string text, string path, Action<string> log)
    {
        var file = Parse(text, path);
        var plan = file.Plan();
        if (plan.Joined == 0) return text;
        log($"{plan.Joined} vertices rounded onto another's spot joined with it" + (plan.Vanished.Count > 0 ? $", {plan.Vanished.Count} faces with no area gone" : ""));
        return file.Write(plan);
    }

    // ---- the report ----

    public string Describe(MeshWeldRefusal refusal)
    {
        var p = refusal.At;
        var text = string.Create(CultureInfo.InvariantCulture, $"({p.X:0.####} {p.Y:0.####} {p.Z:0.####}) vertices {string.Join(' ', refusal.Vertices)}: {MeshWeld.Describe(refusal.Reason)}");
        if (refusal.Reason == MeshWeldReason.Weights) text += string.Create(CultureInfo.InvariantCulture, $" by {refusal.WeightDifference:0.###}");
        if (refusal.Reason == MeshWeldReason.Bodies)
        {
            var parts = new SortedSet<string>(StringComparer.Ordinal);
            for (var f = 0; f < Faces.Count; f++)
                if (Faces[f].Any(refusal.Vertices.Contains)) parts.Add(Parts[f].Length > 0 ? Parts[f] : "(no part)");
            text += $" ({string.Join(", ", parts)})";
        }
        return text;
    }

    public JsonObject Json(MeshWeldPlan plan, bool written)
    {
        static JsonArray At(Vector3 p) => new(Math.Round(p.X, 5), Math.Round(p.Y, 5), Math.Round(p.Z, 5));
        return new JsonObject
        {
            ["mesh"] = System.IO.Path.GetFullPath(Path), ["written"] = written,
            ["vertices"] = Positions.Count, ["joined"] = plan.Joined, ["movedMm"] = Math.Round(plan.Moved * 1000, 4),
            ["openEdges"] = plan.OpenBefore, ["openEdgesAfter"] = plan.OpenAfter,
            ["crowdedEdges"] = plan.CrowdedBefore, ["crowdedEdgesAfter"] = plan.CrowdedAfter,
            ["creasesMarked"] = plan.Creases.Count,
            ["vanished"] = new JsonArray([.. plan.Vanished.Select(f => (JsonNode)new JsonObject { ["face"] = f, ["line"] = FaceNodes[f].Line, ["at"] = At(Positions[Faces[f][0]]) })]),
            ["refused"] = new JsonArray([.. plan.Refused.Select(r => (JsonNode)new JsonObject
            {
                ["at"] = At(r.At), ["reason"] = r.Reason.ToString(), ["vertices"] = new JsonArray([.. r.Vertices.Select(v => (JsonNode)v)]), ["text"] = Describe(r),
            })]),
        };
    }
}
