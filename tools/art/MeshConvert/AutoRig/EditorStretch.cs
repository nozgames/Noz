//
//  The editor's stretch overlay counted here (weight paint, T: src/NoZ.Editor.Graphics3D/MeshEditor/
//  MeshStretchOverlay.cs, MeshStretch / MeshStretchMap), so a pose's numbers from `rig pose` and
//  `rig rom` are the ones the editor shows on that pose's marker.
//
//  Its rule: every vertex of the file (not welded: a seam's two vertices are two), every edge of
//  the polygons as the file has them (a quad's four sides, never its diagonal: MeshTopology.Build),
//  each vertex skinned with its own weights; a vertex's ratio is the worst of its edges' posed over
//  rest length (worst by max(r, 1/r)), 1 without an edge; an edge shorter than 1e-6 at rest has
//  none. Squashed under 0.67, stretched over 1.5.
//
//  The pose test's own counts (over1.5, under0.67 in `rig pose --json`) are of edges, not vertices
//  (one stretched edge marks two vertices; a vertex goes by its worst edge, so one between a
//  stretched and a worse squashed edge is squashed), on the welded surface (a seam's two vertices
//  are one; the polygons' edges, diagonals are not among them). Neither is wrong; only this one is
//  the editor's.
//

using System.Numerics;
using System.Text.Json.Nodes;

namespace MeshConvert.AutoRig;

public sealed class StretchCount
{
    public int Vertices, Edges;
    public int Squashed, Stretched;         // vertices past each mark
    public int Near;                        // vertices whose ratio is within NearShare of a mark: they may land on either side in the editor's float maths
    public float Worst = 1;                 // the ratio farthest from 1
    public int WorstVertex = -1;
    public int Marked => Squashed + Stretched;

    public JsonObject Json() => new()
    {
        ["squashed"] = Squashed, ["stretched"] = Stretched, ["marked"] = Marked, ["near"] = Near,
        ["worst"] = Math.Round(Worst, 4), ["worstVertex"] = WorstVertex, ["vertices"] = Vertices, ["edges"] = Edges,
    };
}

public static class EditorStretch
{
    public const float SquashMark = 0.67f, StretchMark = 1.5f;     // MeshStretch's marks (the rig tool's)
    public const float MinRestLength = 1e-6f;
    public const float NearShare = 0.002f;                         // a ratio this close to a mark (relative) is counted as near

    // The polygons' edges as the editor's topology has them: each face's loop, a usable face only
    // (3 corners or more, all in range, none twice), each edge once.
    public static (int A, int B)[] Edges(RigFile file)
    {
        var seen = new HashSet<(int, int)>();
        var edges = new List<(int, int)>();
        var count = file.Vertices.Count;
        foreach (var face in file.Faces)
        {
            if (face.Length < 3 || face.Any(v => (uint)v >= (uint)count) || face.Distinct().Count() != face.Length) continue;
            for (var k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                var key = a < b ? (a, b) : (b, a);
                if (seen.Add(key)) edges.Add(key);
            }
        }
        return [.. edges];
    }

    // Every file vertex skinned with its own weights (the editor's skinning: the weights' sum of
    // each bone's rest-to-posed move).
    public static Vector3[] Skin(Rigged rig, Matrix4x4[] move, (string Bone, float W)[][]? weights = null)
    {
        weights ??= rig.File.Weights();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var b = 0; b < rig.Bones.Count; b++) index[rig.Bones[b].Name] = b;
        var p = new Vector3[rig.File.Vertices.Count];
        for (var v = 0; v < p.Length; v++)
        {
            var rest = rig.File.Vertices[v];
            var sum = Vector3.Zero;
            var total = 0f;
            foreach (var (bone, w) in weights[v])
            {
                if (!index.TryGetValue(bone, out var b)) continue;
                sum += Vector3.Transform(rest, move[b]) * w;
                total += w;
            }
            p[v] = total > 0 ? sum / total : rest;
        }
        return p;
    }

    public static float Severity(float ratio) => ratio <= 0 ? float.PositiveInfinity : MathF.Max(ratio, 1 / ratio);

    // The overlay's per-vertex ratios and the counts the editor's `meshweight stretch expect` reads.
    public static StretchCount Count(Rigged rig, Posed posed, (int A, int B)[]? edges = null, (string Bone, float W)[][]? weights = null) =>
        Count(rig.File.Vertices, Skin(rig, posed.Move, weights), edges ?? Edges(rig.File), out _);

    public static StretchCount Count(IReadOnlyList<Vector3> rest, Vector3[] posed, (int A, int B)[] edges, out float[] ratios)
    {
        ratios = new float[rest.Count];
        Array.Fill(ratios, 1f);
        foreach (var (a, b) in edges)
        {
            var length = Vector3.Distance(rest[a], rest[b]);
            if (length < MinRestLength) continue;
            var ratio = Vector3.Distance(posed[a], posed[b]) / length;
            if (Severity(ratio) > Severity(ratios[a])) ratios[a] = ratio;
            if (Severity(ratio) > Severity(ratios[b])) ratios[b] = ratio;
        }
        var count = new StretchCount { Vertices = rest.Count, Edges = edges.Length };
        for (var v = 0; v < ratios.Length; v++)
        {
            var r = ratios[v];
            if (r < SquashMark) count.Squashed++;
            else if (r > StretchMark) count.Stretched++;
            if (MathF.Abs(r / SquashMark - 1) <= NearShare || MathF.Abs(r / StretchMark - 1) <= NearShare) count.Near++;
            if (Severity(r) > Severity(count.Worst)) { count.Worst = r; count.WorstVertex = v; }
        }
        return count;
    }
}
