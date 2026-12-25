//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `row:7544..7576`, `row:x,y,z:x,y,z`: the strip of quads from one face to another, along a row or a column of a grid or
//  round a limb the shorter way. From a quad it goes on over the opposite side of each next one, as a loop does in the
//  editor; it ends where a face has not four corners, at an open edge and where three faces meet.
//  `row:7544`, `column:7544`, `row:x,y,z`: the strip through one face both ways, up to the border of its plane, `row:7544:past`
//  over it. A row goes round the bone the face hangs on, a column along it; without bones a row is level and a column upright.
//

using System.Globalization;
using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

internal static class FaceRow
{
    // By numbers, which a step before may have changed.
    public static bool IsNumbered(string term) => Is(term, out var value) && (value.Contains("..", StringComparison.Ordinal) || !value.Contains(','));

    // Through one face, not from one to another.
    public static bool IsOne(string term) => Is(term, out var value) && !value.Contains("..", StringComparison.Ordinal) && Bare(value, out _).Split(':').Length == 1;

    private static bool Is(string term, out string value)
    {
        var kind = new[] { "row:", "column:" }.FirstOrDefault(k => term.StartsWith(k, StringComparison.OrdinalIgnoreCase));
        value = kind != null ? term[kind.Length..] : "";
        return kind != null;
    }

    private static string Bare(string value, out bool past)
    {
        past = value.EndsWith(":past", StringComparison.OrdinalIgnoreCase);
        return past ? value[..^5] : value;
    }

    public static HashSet<int> Of(MeshFile mesh, MeshFace[] faces, string term, string value) => Of(mesh, faces, term, value, out _);

    // said: of a strip through one face, which way it goes and where it ends.
    public static HashSet<int> Of(MeshFile mesh, MeshFace[] faces, string term, string value, out string said)
    {
        said = "";
        var one = IsOne(term);
        var column = term.StartsWith("column:", StringComparison.OrdinalIgnoreCase);
        if (column && !one) throw new ArtException($"`{term}`: a column goes through one face, column:7544; from one face to another it is row:7544..7576, whichever way that is");
        var (from, to) = one ? (One(mesh, faces, term, Bare(value, out _)), -1) : Ends(mesh, faces, term, value);
        if (from == to) return [from];
        var place = Blame.Weld(mesh, []);
        var edges = new Dictionary<(int, int), List<int>>();
        (int, int) Side(int f, int k) => MeshTopology.Key(place[faces[f].Vertices[k]], place[faces[f].Vertices[(k + 1) % faces[f].Vertices.Length]]);
        for (var f = 0; f < faces.Length; f++)
            if (MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count))
                for (var k = 0; k < faces[f].Vertices.Length; k++) (edges.TryGetValue(Side(f, k), out var list) ? list : edges[Side(f, k)] = []).Add(f);

        if (one)
        {
            Bare(value, out var past);
            var (axis, round) = Along(mesh, faces[from]);
            var corners = faces[from].Vertices;
            // Through its first and third side, or its second and fourth: the one that goes more along is the column.
            float Goes(int side) => (Mesh(side) + Mesh(side + 1) - Mesh(side + 2) - Mesh(side + 3)) is var way && way.LengthSquared() > 1e-14f ? MathF.Abs(Vector3.Dot(Vector3.Normalize(way), axis)) : 0f;
            Vector3 Mesh(int k) => mesh.Vertices[corners[k % 4]];
            var side = Goes(0) > Goes(1) == column ? 0 : 1;
            var (its, last) = (new HashSet<int> { from }, new List<string>());
            foreach (var first in new[] { side, side + 2 })
            {
                var (way, why) = Walk(from, first, -1, past ? null : faces[from].Plane);
                its.UnionWith(way);
                last.Add(why);
                if (why.EndsWith(Round, StringComparison.Ordinal)) break;
            }
            said = $"{term} goes {(column ? "along" : "round")} {round}: {Steps.Of(its.Count, "faces")}, {(last[^1].EndsWith(Round, StringComparison.Ordinal) ? "all the way round" : $"to {string.Join(" and to ", last)}")}";
            return its;
        }

        List<int>? best = null;
        var ends = new List<string>();
        for (var first = 0; first < faces[from].Vertices.Length; first++)
        {
            var (way, why) = Walk(from, first, to, null);
            if (why.Length > 0) ends.Add(why);
            else if (best == null || way.Count < best.Count) best = way;
        }
        return best != null ? [.. best] : throw new ArtException($"`{term}`: face {to} is in no row of quads with face {from}: from there the rows end at {string.Join("; ", ends)}");

        // plane: not beyond its border.
        (List<int> Way, string Why) Walk(int from, int first, int to, string? plane)
        {
            var (way, taken, at, over, why) = (new List<int> { from }, new HashSet<int> { from }, from, first, "");
            while (why.Length == 0 && at != to)
            {
                var beside = edges.GetValueOrDefault(Side(at, over)) ?? [];
                if (beside.Count != 2) { why = beside.Count < 2 ? $"{at}, an open edge" : $"{at}, an edge with {beside.Count} faces"; break; }
                var next = beside[0] == at ? beside[1] : beside[0];
                if (!taken.Add(next)) { why = $"{at}, {Round}"; break; }
                if (plane != null && faces[next].Plane != plane) { why = $"{at}, where {(plane.Length > 0 ? plane : "what is in no plane")} ends at {(faces[next].Plane.Length > 0 ? faces[next].Plane : "what is in no plane")}"; break; }
                way.Add(next);
                if (next != to && faces[next].Vertices.Length != 4) { why = $"{next}, which has {faces[next].Vertices.Length} corners"; break; }
                var came = Side(at, over);
                over = (Enumerable.Range(0, faces[next].Vertices.Length).First(k => Side(next, k) == came) + 2) % faces[next].Vertices.Length;
                at = next;
            }
            return (way, why);
        }
    }

    private const string Round = "round to where it was";

    private static int One(MeshFile mesh, MeshFace[] faces, string term, string value)
    {
        var face = int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : Steps.Three(value) is { } at ? Choice.Nearest(mesh, faces, at).Face
            : throw new ArtException($"`{term}`: a row goes through one face, row:7544 or row:x,y,z, or from one face to another, row:7544..7576 by number or row:x,y,z:x,y,z by a place on each");
        if (face < 0 || face >= faces.Length) throw new ArtException($"`{term}`: the last face is {faces.Length - 1}");
        return faces[face].Vertices.Length == 4 ? face : throw new ArtException($"`{term}`: face {face} has {faces[face].Vertices.Length} corners: a strip goes over quads (`quads` makes them)");
    }

    // The bone a face hangs on most, from its head to its end. Without one: upright, or on level ground from back to front.
    private static (Vector3 Way, string Name) Along(MeshFile mesh, MeshFace face)
    {
        var most = face.Vertices.SelectMany(v => mesh.WeightsOf(v) ?? []).GroupBy(w => w.Bone).MaxBy(g => g.Sum(w => w.Weight))?.Key;
        if (most != null && mesh.Bones.Find(b => b.Name == most) is { } bone) return (Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone)), MeshWhole.LastOf(most));
        return MathF.Abs(Choice.Normal(mesh, face).Y) < 0.9f ? (Vector3.UnitY, "the upright") : (Vector3.UnitZ, "the way from back to front");
    }

    private static (int From, int To) Ends(MeshFile mesh, MeshFace[] faces, string term, string value)
    {
        if (value.Split("..") is [var a, var b] && int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out var from) && int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out var to))
            return from < faces.Length && to < faces.Length ? (from, to) : throw new ArtException($"`{term}`: the last face is {faces.Length - 1}");
        if (value.Split(':') is [var p, var q] && Steps.Three(p) is { } here && Steps.Three(q) is { } there) return (Choice.Nearest(mesh, faces, here).Face, Choice.Nearest(mesh, faces, there).Face);
        throw new ArtException($"`{term}`: a row goes from one face to another, row:7544..7576 by number or row:x,y,z:x,y,z by a place on each");
    }
}
