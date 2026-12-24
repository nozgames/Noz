// Recalculate shading on a native mesh without converting the source model again.
using System.Text.Json;
using NoZ;

namespace MeshConvert;

public static partial class Program
{
    private const string ShadeUsage =
        "MeshConvert shade <in.mesh> <out.mesh> --angle <degrees> [--parts body,strap] [--replace 1]\n" +
        "    Smooth selected render groups by angle: `smooth=#true` (smooth to the marked edges, no angle of the\n" +
        "    importer's), the edges over the angle marked sharp. Explicit flat faces stay flat. Writes canonical KDL.";

    private static int ShadeCommand(string[] args)
    {
        var (paths, options) = Parse(args);
        var angle = Num(options, "angle", double.NaN);
        var parts = List(Take(options, "parts"));
        var replace = Num(options, "replace", 0) == 1;
        NoMore(options);
        if (paths.Count != 2 || paths.Any(p => !p.EndsWith(".mesh", StringComparison.OrdinalIgnoreCase)) ||
            !double.IsFinite(angle) || angle is < 0 or > 180) throw new ArgumentException(ShadeUsage);
        var output = Path.GetFullPath(paths[1]);
        if (SamePath(paths[0], output)) throw new ArgumentException("shade: supply a separate output mesh");
        Master.Exists(output, "shade", replace);

        var doc = KdlDocument.Load(paths[0]);
        var mesh = new PolyMesh();
        foreach (var v in doc.NodesNamed("vertices").SelectMany(g => g.ChildrenNamed("v")))
            mesh.Positions.Add(new(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
        var selected = new HashSet<string>();
        var groups = new List<KdlNode?>();
        var flatBefore = 0;
        foreach (var group in doc.NodesNamed("faces"))
        {
            var name = group.PropString("part", "");
            var edit = group.PropString("role", "render") is "render" or "both" &&
                (parts.Count == 0 || parts.Contains(name));
            var smooth = group.PropBool("smooth", true);      // no flag: smooth (by the importer's angle)
            foreach (var face in group.ChildrenNamed("f"))
            {
                if (face.ArgCount < 3) throw face.Error("a face needs at least three corners");
                mesh.FaceStart.Add(mesh.Corners.Count);
                for (var i = 0; i < face.ArgCount; i++)
                {
                    var index = face.GetInt(i);
                    if ((uint)index >= mesh.Positions.Count) throw face.Error($"invalid vertex {index}");
                    mesh.Corners.Add(index);
                }
                var include = edit && face.PropBool("smooth", true);
                groups.Add(include ? group : null);
                if (include && !face.PropBool("smooth", smooth)) flatBefore++;
            }
            if (!edit) continue;
            selected.Add(name);
            // The editor's form (MeshFile.Write): the group's `smooth` right after its part, and a
            // face's `smooth=#true` in a smooth group is the group's (left out).
            group.Props.RemoveAll(p => p.Name == "smooth");
            group.Props.Insert(group.Props.FindIndex(p => p.Name == "part") + 1, new KdlProperty("smooth", KdlValue.FromBool(true)));
            foreach (var face in group.ChildrenNamed("f"))
                if (face.Prop("smooth") is { Kind: KdlValueKind.Bool, Bool: true }) face.Props.RemoveAll(p => p.Name == "smooth");
        }
        foreach (var name in parts)
            if (!selected.Contains(name)) throw new ArgumentException($"shade: no drawn part {name}");
        var faces = groups.Count(g => g != null);
        if (faces == 0) throw new ArgumentException("shade: no eligible render faces in this mesh");

        // Keep boundaries sharp across parts, explicit flat faces and non-manifold joins.
        var edges = Geometry.Edges(mesh);
        var soften = new HashSet<(int, int)>();
        var byAngle = Geometry.SharpEdges(mesh, edges, angle).ToHashSet();
        var hard = new List<(int, int)>();
        foreach (var (a, b, adjacent) in edges)
        {
            if (adjacent.Count < 2 || !adjacent.Any(i => groups[i] != null)) continue;
            if (adjacent.All(i => groups[i] == groups[adjacent[0]]) && !byAngle.Contains((a, b)))
                soften.Add((a, b));
            else hard.Add((a, b));
        }

        var blocks = doc.NodesNamed("edges").ToList();
        var kept = new HashSet<(int, int)>();
        var before = 0;
        foreach (var block in blocks)
        {
            block.Children?.RemoveAll(edge =>
            {
                if (edge.Name != "sharp") return false;
                before++;
                int a = edge.GetInt(0), b = edge.GetInt(1);
                var key = a < b ? (a, b) : (b, a);
                if (soften.Contains(key)) return true;
                kept.Add(key);
                return false;
            });
        }
        var target = blocks.FirstOrDefault();
        foreach (var (a, b) in hard)
        {
            if (!kept.Add((a, b))) continue;
            if (target == null)
            {
                // A new `edges` block where the editor writes it: after the last face group.
                target = new KdlNode("edges");
                doc.Nodes.Insert(doc.Nodes.FindLastIndex(n => n.Name == "faces") + 1, target);
            }
            (target.Children ??= []).Add(new KdlNode("sharp").AddArg(a).AddArg(b));
        }
        foreach (var block in blocks)
            if (block.Children is not { Count: > 0 }) doc.Nodes.Remove(block);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output, KdlWriter.Write(doc));
        Log.Info("RESULT " + JsonSerializer.Serialize(new { mesh = output, angle, parts = selected, faces, flatBefore,
            sharpBefore = before, sharpAfter = kept.Count }));
        return 0;
    }
}
