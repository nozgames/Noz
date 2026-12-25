//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  A mesh's open edges, each with one face, put together to lines: a rim goes round a hole or the end of a
//  piece, its vertices in the order in which its faces run along it.
//

using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Faces: the one at each edge, from its vertex to the next.
public sealed record Rim(int[] Vertices, int[] Faces, bool Closed)
{
    public static List<Rim> Of(MeshFile mesh)
    {
        var faces = mesh.Faces.ToArray();
        var next = new Dictionary<int, List<(int To, int Face)>>();
        var into = new Dictionary<int, int>();
        foreach (var ((a, b), sides) in Choice.Edges([.. faces.Select(f => MeshFile.IsFaceUsable(f, mesh.Vertices.Count) ? f : None)]))
        {
            if (sides.Count != 1) continue;
            var corners = faces[sides[0]].Vertices;
            var at = Array.IndexOf(corners, a);
            var (from, to) = corners[(at + 1) % corners.Length] == b ? (a, b) : (b, a);
            if (!next.TryGetValue(from, out var list)) next[from] = list = [];
            list.Add((to, sides[0]));
            into[to] = into.GetValueOrDefault(to) + 1;
        }
        var found = new List<Rim>();
        // First those that begin somewhere, then what goes round.
        foreach (var start in next.Keys.Where(v => next[v].Count > into.GetValueOrDefault(v)).Order().Concat(next.Keys.Order()).ToArray())
            while (next.TryGetValue(start, out var ways) && ways.Count > 0) Walk(start);
        return found;

        void Walk(int at)
        {
            var (line, its) = (new List<int> { at }, new List<int>());
            while (next.TryGetValue(at, out var ways) && ways.Count > 0)
            {
                var (to, face) = ways[^1];
                ways.RemoveAt(ways.Count - 1);
                its.Add(face);
                at = to;
                // What comes back to itself is a rim of its own, though the line goes on.
                if (line.IndexOf(at) is >= 0 and var from)
                {
                    found.Add(new Rim([.. line.Skip(from)], [.. its.Skip(from)], true));
                    line.RemoveRange(from + 1, line.Count - from - 1);
                    its.RemoveRange(from, its.Count - from);
                }
                else line.Add(at);
            }
            if (its.Count > 0) found.Add(new Rim([.. line], [.. its], false));
        }
    }

    private static readonly MeshFace None = new() { Vertices = [] };

    public string Listed(int most = 40) => string.Join(' ', Vertices.Take(most)) + (Vertices.Length > most ? $" ... {Vertices.Length} in all" : "");
}
