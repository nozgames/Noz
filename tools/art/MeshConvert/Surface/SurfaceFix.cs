//
//  `surface --turn | --drop | --cap`: what the check found, mended in the file as it is. A turned
//  face's corners (and tones) are written the other way round, from the same first corner; a face
//  without area, or the later of two the same way round on one place, goes; a hole is closed with
//  faces on its own corners (so nothing gains a vertex, a weight or a seam) in its rim's colour and
//  tone. Every other line stays as it was written.
//

using System.Globalization;
using System.Numerics;
using MeshConvert.Garment;
using NoZ;

namespace MeshConvert.Surface;

public static class SurfaceFix
{
    public static List<Vector3> Points(string? text)
    {
        var points = new List<Vector3>();
        foreach (var part in text?.Split(';', StringSplitOptions.RemoveEmptyEntries) ?? [])
        {
            var n = part.Split(',').Select(x => float.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : float.NaN).ToArray();
            if (n.Length != 3 || n.Any(float.IsNaN)) throw new ArgumentException($"surface --cap {part}: x,y,z");
            points.Add(new(n[0], n[1], n[2]));
        }
        return points;
    }

    public static int Run(SurfaceCheck check, SurfaceResult result, bool turn, bool drop, List<Vector3> caps, string? shots)
    {
        var mesh = result.Mesh;
        var path = mesh.Path;
        if (GarmentRecipe.IsGarment(GarmentFiles.RecipePathFor(path)))
            throw new RefusedException($"surface refused, nothing written: {System.IO.Path.GetFileName(path)} is built from its recipe, and the next build would take this for a hand edit. Mend its source, or accept it first");
        var said = new List<string>();
        var file = mesh.File;
        var rings = new List<SurfaceRing>();
        var turned = turn ? result.Turned : [];
        if (caps.Count > 0)
        {
            foreach (var point in caps)
            {
                if (mesh.Rings.Count == 0) throw new ArgumentException($"{mesh.Name} has no hole");
                var ring = mesh.Rings.MinBy(r => Vector3.Distance(r.At, point))!;
                if (Vector3.Distance(ring.At, point) > MathF.Max(ring.Radius, 0.01f)) throw new ArgumentException($"no hole of {mesh.Name} at {SurfaceMesh.P(point)}: the nearest is at {SurfaceMesh.P(ring.At)}");
                if (!rings.Contains(ring)) rings.Add(ring);
            }
        }
        var after = shots == null ? null : SurfaceShot.Before(check, result, turned, rings);
        foreach (var ring in rings) said.Add($"hole at {SurfaceMesh.P(ring.At)} closed with {Cap(mesh, ring)}");
        foreach (var f in turned) Turn(file.FaceNodes[f]);
        if (turned.Count > 0) said.Add($"{turned.Count} faces turned the right way");
        var gone = new HashSet<KdlNode>(ReferenceEqualityComparer.Instance);
        if (drop)
        {
            foreach (var f in mesh.Flat) gone.Add(file.FaceNodes[f]);
            foreach (var (first, other, sameWay) in mesh.Doubled)
                if (sameWay)
                {
                    // One is as good as the other only when both say the same of themselves and are always drawn
                    // together: one part, or two of a piece that is drawn whole.
                    KdlNode a = file.FaceNodes[first], b = file.FaceNodes[other];
                    if (!Together(path, GroupOf(file, a), GroupOf(file, b)) || a.Children is { Count: > 0 } || b.Children is { Count: > 0 } || !a.Props.Select(p => $"{p.Name}={p.Value.Text}{p.Value}").SequenceEqual(b.Props.Select(p => $"{p.Name}={p.Value.Text}{p.Value}")))
                        throw new RefusedException($"surface refused, nothing written: two faces on one place at {SurfaceMesh.P(mesh.Centre[other])} (lines {a.Line}, {b.Line}) differ in colour, tone or part: choose one by hand");
                    gone.Add(file.FaceNodes[other]);
                }
            foreach (var node in file.Document.NodesNamed("faces")) node.Children?.RemoveAll(gone.Contains);
            file.Document.Nodes.RemoveAll(n => n.Name == "faces" && n.Children is not { Count: > 0 });
            if (gone.Count > 0) said.Add($"{gone.Count} faces dropped");
        }
        if (said.Count == 0)
        {
            Log.Info($"{mesh.Name}: nothing to mend");
            return 0;
        }
        if (InPlace.GitNote(path) is { } note) Log.Info(note);
        File.WriteAllText(path, KdlWriter.Write(file.Document));
        Log.Info($"{mesh.Name}: {string.Join("; ", said)}");
        after?.Invoke(shots!);
        return 0;
    }

    private static KdlNode GroupOf(WeldFile file, KdlNode face) => file.Document.NodesNamed("faces").First(n => n.Children?.Contains(face) == true);

    private static bool Together(string path, KdlNode a, KdlNode b)
    {
        if (a == b) return true;
        var whole = SurfaceCheck.AssetsOf(path) is { } assets && System.IO.Path.GetRelativePath(assets, path).Replace('\\', '/').Split('/')[0] is "kit" or "level";
        return whole && Rest(a).SequenceEqual(Rest(b));
        static IEnumerable<string> Rest(KdlNode group) => group.Props.Where(p => p.Name != "part").Select(p => $"{p.Name}={p.Value.Text}{p.Value}");
    }

    public static void Turn(KdlNode face)
    {
        face.Args.Reverse(1, face.Args.Count - 1);
        if (face.Child("tone") is { } tones && tones.Args.Count > 2) tones.Args.Reverse(1, tones.Args.Count - 1);
    }

    // The faces that close a ring: one polygon where it lies flat, else its triangles.
    private static string Cap(SurfaceMesh mesh, SurfaceRing ring)
    {
        // Its edges run the rim's faces' way; a neighbour runs each the other way.
        var next = new Dictionary<int, int>();
        foreach (var (a, b, _) in ring.Edges)
            if (!next.TryAdd(b, a)) throw new RefusedException($"surface --cap refused, nothing written: the hole at {SurfaceMesh.P(ring.At)} crosses itself: close it by hand");
        var loop = new List<int> { ring.Edges[0].B };
        while (next.TryGetValue(loop[^1], out var to) && to != loop[0] && loop.Count <= next.Count) loop.Add(to);
        if (loop.Count != next.Count || !next.ContainsKey(loop[^1])) throw new RefusedException($"surface --cap refused, nothing written: the hole at {SurfaceMesh.P(ring.At)} is not one closed loop: close it by hand");
        // The rim's own vertices, not another shell's on the same place.
        var vertex = new Dictionary<int, int>();
        foreach (var (a, b, face) in ring.Edges)
            foreach (var v in mesh.File.Faces[face])
                if (mesh.Place[v] == a || mesh.Place[v] == b) vertex.TryAdd(mesh.Place[v], v);
        var corners = loop.Select(p => mesh.At[p]).ToArray();
        var normal = Vector3.Normalize(Geometry.Newell(corners));
        var off = corners.Max(c => MathF.Abs(Vector3.Dot(c - corners[0], normal)));
        var beside = mesh.File.FaceNodes[ring.Edges.GroupBy(e => mesh.Gradient[e.Face]).MaxBy(g => g.Count())!.First().Face];
        var group = GroupOf(mesh.File, beside);
        var polygons = new List<int[]>();
        if (off < 0.02f * ring.Radius) polygons.Add([.. Enumerable.Range(0, loop.Count)]);
        else
        {
            var cut = new List<(int, int, int)>();
            Geometry.Triangulate(corners, normal, cut);
            polygons.AddRange(cut.Select(t => new[] { t.Item1, t.Item2, t.Item3 }));
        }
        foreach (var polygon in polygons)
        {
            var node = new KdlNode("f");
            foreach (var k in polygon) node.AddArg(vertex[loop[k]]);
            foreach (var prop in beside.Props) node.SetProp(prop.Name, prop.Value);
            group.Children!.Insert(group.Children.IndexOf(beside) + 1, node);
        }
        return $"{polygons.Count} face{(polygons.Count == 1 ? "" : "s")} of {loop.Count} corners, {mesh.Colour(ring)}";
    }
}
