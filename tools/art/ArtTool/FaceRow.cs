//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `row:7544..7576`, `row:x,y,z:x,y,z`: the strip of quads from one face to another, along a row or a column of a grid or
//  round a limb the shorter way. From a quad it goes on over the opposite side of each next one, as a loop does in the
//  editor; it ends where a face has not four corners, at an open edge and where three faces meet.
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

internal static class FaceRow
{
    // By numbers, which a step before may have changed.
    public static bool IsNumbered(string term) => term.StartsWith("row:", StringComparison.OrdinalIgnoreCase) && term.Contains("..", StringComparison.Ordinal);

    public static HashSet<int> Of(MeshFile mesh, MeshFace[] faces, string term, string value)
    {
        var (from, to) = Ends(mesh, faces, term, value);
        if (from == to) return [from];
        var place = Blame.Weld(mesh, []);
        var edges = new Dictionary<(int, int), List<int>>();
        (int, int) Side(int f, int k) => MeshTopology.Key(place[faces[f].Vertices[k]], place[faces[f].Vertices[(k + 1) % faces[f].Vertices.Length]]);
        for (var f = 0; f < faces.Length; f++)
            if (MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count))
                for (var k = 0; k < faces[f].Vertices.Length; k++) (edges.TryGetValue(Side(f, k), out var list) ? list : edges[Side(f, k)] = []).Add(f);

        List<int>? best = null;
        var ends = new List<string>();
        for (var first = 0; first < faces[from].Vertices.Length; first++)
        {
            var (way, taken, at, over, why) = (new List<int> { from }, new HashSet<int> { from }, from, first, "");
            while (why.Length == 0 && at != to)
            {
                var beside = edges.GetValueOrDefault(Side(at, over)) ?? [];
                if (beside.Count != 2) { why = beside.Count < 2 ? $"{at}, an open edge" : $"{at}, an edge with {beside.Count} faces"; break; }
                var next = beside[0] == at ? beside[1] : beside[0];
                if (!taken.Add(next)) { why = $"{at}, round to where it was"; break; }
                way.Add(next);
                if (next != to && faces[next].Vertices.Length != 4) { why = $"{next}, which has {faces[next].Vertices.Length} corners"; break; }
                var came = Side(at, over);
                over = (Enumerable.Range(0, faces[next].Vertices.Length).First(k => Side(next, k) == came) + 2) % faces[next].Vertices.Length;
                at = next;
            }
            if (why.Length > 0) ends.Add(why);
            else if (best == null || way.Count < best.Count) best = way;
        }
        return best != null ? [.. best] : throw new ArtException($"`{term}`: face {to} is in no row of quads with face {from}: from there the rows end at {string.Join("; ", ends)}");
    }

    private static (int From, int To) Ends(MeshFile mesh, MeshFace[] faces, string term, string value)
    {
        if (value.Split("..") is [var a, var b] && int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var from) && int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var to))
            return from < faces.Length && to < faces.Length ? (from, to) : throw new ArtException($"`{term}`: the last face is {faces.Length - 1}");
        if (value.Split(':') is [var p, var q] && Steps.Three(p) is { } here && Steps.Three(q) is { } there) return (Choice.Nearest(mesh, faces, here).Face, Choice.Nearest(mesh, faces, there).Face);
        throw new ArtException($"`{term}`: a row goes from one face to another, row:7544..7576 by number or row:x,y,z:x,y,z by a place on each");
    }
}
