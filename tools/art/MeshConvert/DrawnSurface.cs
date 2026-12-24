// The triangles of a mesh that are drawn, each with the face it came from: what `measure overlaps`
// and `measure contacts` look at. The role rule is MeshText.IsDrawn, the triangles Geometry.Triangulate,
// the importer's own in both cases (DrawnSurfaceTests holds them together).
// RigFile.Parse and RigMesh.Build stay out of it: the rig, the garments and their weights read every
// face of a file, as fans, and must go on doing so.
using System.Numerics;
using System.Text.Json.Nodes;
using MeshConvert.AutoRig;
using MeshConvert.Garment;

namespace MeshConvert;

// A face as written: its number among all faces of its file, from 0, hidden ones counted.
public readonly record struct DrawnFace(string File, string Part, int Number, int Line)
{
    public JsonObject Json()
    {
        var row = new JsonObject { ["part"] = Part, ["face"] = Number };
        if (Line > 0) row["line"] = Line;
        if (File.Length > 0) row["file"] = File;
        return row;
    }

    public static string Text(JsonNode row) => string.Join(' ', new[] { "file", "part" }.Select(k => row[k]?.ToString()).Where(s => !string.IsNullOrEmpty(s))
        .Append($"face {row["face"]}")) + (row["line"] is { } line ? $" (line {line})" : "");
}

public sealed class DrawnSurface
{
    public List<int[]> Faces = [];          // the drawn polygons, over the file's vertices
    public List<string> Gradients = [];
    public List<DrawnFace> Sources = [];    // per Faces entry
    public int Hidden;                      // faces left out: role=collision, role=shot

    // The mesh's own faces (a kit's: Kit).
    public static DrawnSurface Read(string path)
    {
        var surface = new DrawnSurface();
        surface.Add(path, 0, null, "");
        return surface;
    }

    // A kit as Worn.Compose puts it together: the body's faces no item covers, then each item's.
    public static DrawnSurface Kit(Composed kit)
    {
        var surface = new DrawnSurface();
        surface.Add(kit.Body.Path, 0, kit.Hidden, Path.GetFileName(kit.Body.Path));
        for (var i = 0; i < kit.Items.Count; i++)
            surface.Add(kit.Items[i].Path, kit.ItemStart[i], null, Path.GetFileName(kit.Items[i].Path));
        return surface;
    }

    private void Add(string path, int firstVertex, bool[]? covered, string file)
    {
        var number = -1;
        foreach (var group in MeshText.Read(path).Groups)
            foreach (var face in group.Faces)
            {
                number++;
                if (covered != null && number < covered.Length && covered[number]) continue;
                if (!group.Drawn)
                {
                    Hidden++;
                    continue;
                }
                Faces.Add([.. face.Vertices.Select(v => v + firstVertex)]);
                Gradients.Add(face.Gradient);
                Sources.Add(new(file, group.Part ?? "", number, face.Line));
            }
    }

    // The importer's triangles of `faces`, over the welded vertices, and each one's face.
    // It skips a face with a corner that isn't there or is used twice, and one without area.
    public static (List<(int A, int B, int C)> Tris, List<int> Face) Triangles(RigMesh mesh, IReadOnlyList<int[]> faces)
    {
        var tris = new List<(int, int, int)>();
        var from = new List<int>();
        var cut = new List<(int, int, int)>();
        for (var f = 0; f < faces.Count; f++)
        {
            var face = faces[f];
            if (face.Length < 3 || face.Distinct().Count() != face.Length || face.Any(v => (uint)v >= (uint)mesh.Source.Length)) continue;
            var corners = Array.ConvertAll(face, v => mesh.Source[v]);
            var normal = Geometry.Newell(corners);
            if (normal.LengthSquared() < 1e-20f) continue;
            cut.Clear();
            Geometry.Triangulate(corners, Vector3.Normalize(normal), cut);
            foreach (var (i, j, k) in cut)
            {
                int a = mesh.Weld[face[i]], b = mesh.Weld[face[j]], c = mesh.Weld[face[k]];
                if (a == b || b == c || c == a) continue;
                tris.Add((a, b, c));
                from.Add(f);
            }
        }
        return (tris, from);
    }
}
