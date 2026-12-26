//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  faces:12, vertices:3 and v7 in a later step of one call: the numbers are those from before the first step, as `look numbers=true`
//  showed them, and go along with what the steps do. A face that was cut is all its pieces, two that became one are that one; what a step
//  took away is told, never taken for another that has its number now.
//

using System.Numerics;
using System.Text.RegularExpressions;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private int[][]? _facesNow;                         // of each face from before the first step those it is now, null while no number changed
    private int[]? _verticesNow;                        // of each vertex the one it is now, -1 for none

    // What a face from before the first step is now: its pieces, none where it is gone.
    public int[] Now(int face) => _facesNow == null ? [face] : (uint)face < (uint)_facesNow.Length ? _facesNow[face] : [];

    // Whether any step is still to come that names something by its number: else nobody has to follow them.
    public bool Follows = true;

    [GeneratedRegex(@"(?<![\w])(?<kind>faces|vertices):(?<list>\d+(?:-\d+)?(?:,\d+(?:-\d+)?)*)|(?<![\w])(?<kind>row|column):(?<from>\d+)(?:\.\.(?<to>\d+))?(?![\d,.])", RegexOptions.IgnoreCase)]
    private static partial Regex Numbered();
    [GeneratedRegex(@"(?<![\w.])v(?<n>\d+)(?![\w.])", RegexOptions.IgnoreCase)]
    private static partial Regex Vertex();
    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    public static bool ByNumber(string step) => Numbered().IsMatch(step) || Vertex().IsMatch(step) || step.Contains("edges=", StringComparison.OrdinalIgnoreCase);

    private void Became(MeshEdit.Result result)
    {
        Follow(Mesh, result.Mesh, result.VertexMap, result.FaceMap);
        Mesh = result.Mesh;
    }

    // Where no map comes with it: by place and by corners.
    private void Became(MeshFile mesh)
    {
        Follow(Mesh, mesh, null, null);
        Mesh = mesh;
    }

    private void Follow(MeshFile before, MeshFile after, int[]? vertexMap, int[]? faceMap)
    {
        if (!Follows || before.FaceCount == 0) return;
        var (old, now) = (before.Faces.ToArray(), after.Faces.ToArray());
        if (before.Vertices.Count == after.Vertices.Count && old.Length == now.Length && Enumerable.Range(0, old.Length).All(f => old[f].Vertices.AsSpan().SequenceEqual(now[f].Vertices))) return;

        var vertices = new int[before.Vertices.Count];
        if (vertexMap != null) for (var v = 0; v < vertices.Length; v++) vertices[v] = v < vertexMap.Length ? vertexMap[v] : -1;
        else
        {
            Array.Fill(vertices, -1);
            try
            {
                var match = MeshMatch.Match(before.Vertices, after.Vertices, before.NameOf, after.NameOf);
                for (var v = 0; v < match.Length; v++) if (match[v] >= 0) vertices[match[v]] = v;
            }
            catch (InvalidDataException) { }            // nothing in common: all of it is gone
        }

        var (faces, taken) = (new int[old.Length], new bool[now.Length]);
        if (faceMap != null) for (var f = 0; f < faces.Length; f++) faces[f] = f < faceMap.Length ? faceMap[f] : -1;
        else
        {
            // By their corners; where some of these went into others (weld), by those that are left.
            var at = new Dictionary<int, List<int>>();
            for (var g = 0; g < now.Length; g++) foreach (var v in now[g].Vertices) (at.TryGetValue(v, out var its) ? its : at[v] = []).Add(g);
            foreach (var whole in new[] { true, false })
                for (var f = 0; f < faces.Length; f++)
                {
                    if (whole) faces[f] = -1;
                    int[] known = [.. old[f].Vertices.Select(v => (uint)v < (uint)vertices.Length ? vertices[v] : -1).Where(v => v >= 0)];
                    if (faces[f] >= 0 || known.Length == 0 || whole && known.Length < old[f].Vertices.Length || !at.TryGetValue(known[0], out var there)) continue;
                    faces[f] = there.Where(g => !taken[g] && now[g].Vertices.Length == old[f].Vertices.Length && known.All(now[g].Vertices.Contains)).DefaultIfEmpty(-1).First();
                    if (faces[f] >= 0) taken[faces[f]] = true;
                }
        }
        Array.Clear(taken);
        foreach (var g in faces) if (g >= 0) taken[g] = true;

        // Vertices that went into others: the corners left over of a face they have still, each the nearest.
        for (var f = 0; f < old.Length; f++)
        {
            if (faces[f] < 0 || now[faces[f]].Vertices.Length != old[f].Vertices.Length) continue;
            int[] lost = [.. old[f].Vertices.Where(v => (uint)v < (uint)vertices.Length && vertices[v] < 0)];
            if (lost.Length == 0) continue;
            int[] rest = [.. now[faces[f]].Vertices.Except(old[f].Vertices.Where(v => (uint)v < (uint)vertices.Length).Select(v => vertices[v]))];
            if (rest.Length > 0) foreach (var v in lost) vertices[v] = rest.MinBy(n => Vector3.DistanceSquared(after.Vertices[n], before.Vertices[v]));
        }

        // Pieces: a new face that lies on one that is smaller now or gone; and one that is gone, where it lies on a new or a larger one.
        var next = faces.Select(g => g >= 0 ? new List<int> { g } : []).ToArray();
        float Large(MeshFile mesh, MeshFace face) => Choice.Area(mesh, face).Length();
        int[] fresh = [.. Enumerable.Range(0, now.Length).Where(g => !taken[g])];
        var less = Enumerable.Range(0, old.Length).Select(f => faces[f] < 0 || Large(after, now[faces[f]]) < Large(before, old[f]) * 0.999f).ToArray();
        if (fresh.Length > 0 && less.Contains(true))
        {
            var on = Lying(before, old, less);
            foreach (var g in fresh) if (on(Choice.Middle(after, now[g]), Choice.Normal(after, now[g])) is >= 0 and var f) next[f].Add(g);
        }
        int[] gone = [.. Enumerable.Range(0, old.Length).Where(f => next[f].Count == 0)];
        if (gone.Length > 0)
        {
            var more = new bool[now.Length];
            foreach (var g in fresh) more[g] = true;
            for (var f = 0; f < old.Length; f++) if (faces[f] >= 0 && Large(after, now[faces[f]]) > Large(before, old[f]) * 1.001f) more[faces[f]] = true;
            if (more.Contains(true))
            {
                var on = Lying(after, now, more);
                foreach (var f in gone) if (on(Choice.Middle(before, old[f]), Choice.Normal(before, old[f])) is >= 0 and var g) next[f].Add(g);
            }
        }

        _facesNow = _facesNow == null ? [.. next.Select(n => n.ToArray())] : [.. _facesNow.Select(its => its.SelectMany(f => next[f]).Distinct().ToArray())];
        _verticesNow = _verticesNow == null ? vertices : [.. _verticesNow.Select(v => v >= 0 ? vertices[v] : -1)];
    }

    // Which of these faces a place lies on that looks the same way, or -1.
    private static Func<Vector3, Vector3, int> Lying(MeshFile mesh, MeshFace[] faces, bool[] which)
    {
        const float Off = 1e-3f;
        var (corners, of) = (new List<int>(), new List<int>());
        for (var f = 0; f < faces.Length; f++)
            if (which[f] && MeshFile.IsFaceUsable(faces[f], mesh.Vertices.Count))
                for (var (v, k) = (faces[f].Vertices, 1); k + 1 < v.Length; k++)
                {
                    corners.AddRange([v[0], v[k], v[k + 1]]);
                    of.Add(f);
                }
        if (of.Count == 0) return (_, _) => -1;
        var tree = new MeshRayTree(mesh.Vertices, corners, of);
        return (at, way) =>
        {
            var (nearest, best) = (2f * Off, -1);
            foreach (var n in (Vector3[])[way, -way])
                if (way != Vector3.Zero && tree.Raycast(at + n * Off, -n, nearest, out var far, out var face) && Vector3.Dot(Choice.Normal(mesh, faces[face]), way) > 0.5f) (nearest, best) = (far, face);
            return best;
        };
    }

    // The word with the numbers as they are now. said: what has become others, for the step's answer.
    private string Today(Words words, string word, List<string> said)
    {
        if (_facesNow == null && _verticesNow == null) return word;
        var equals = word.IndexOf('=');
        var option = equals > 0 && word[..equals].All(char.IsAsciiLetter) ? word[..equals].ToLowerInvariant() : "";
        // Of another mesh: its own numbers.
        if (words.Verb == "take" && option.Length == 0 || option == "like" && words.Text.Contains(" from=", StringComparison.OrdinalIgnoreCase)) return word;
        if (option == "edges") return "edges=" + Digits().Replace(word[(equals + 1)..], m => $"{VertexNow(words, int.Parse(m.Value))}");
        word = Numbered().Replace(word, m =>
        {
            var kind = m.Groups["kind"].Value.ToLowerInvariant();
            if (m.Groups["from"].Success)
            {
                int[] Now(Group g) => FacesNow(words, [int.Parse(g.Value)], $"{kind}:{g.Value}", said);
                var from = Now(m.Groups["from"]);
                if (!m.Groups["to"].Success) return $"{kind}:{from[0]}";
                // From the outer piece of the one to the outer piece of the other.
                var (all, to) = (Mesh.Faces.ToArray(), Now(m.Groups["to"]));
                var (a, b) = from.SelectMany(a => to.Select(b => (A: a, B: b))).MaxBy(p => Vector3.DistanceSquared(Choice.Middle(Mesh, all[p.A]), Choice.Middle(Mesh, all[p.B])));
                return $"{kind}:{a}..{b}";
            }
            int[] its = [.. m.Groups["list"].Value.Split(',').SelectMany(p => p.Split('-') is var e && int.Parse(e[0]) is var a && int.Parse(e[^1]) is var b && b >= a ? Enumerable.Range(a, b - a + 1) : throw new ArtException($"`{words.Text}`: numbers and ranges, as {kind}:12,30-41"))];
            if (kind == "faces") return Check.Listed(FacesNow(words, its, m.Value, said), int.MaxValue);
            int[] now = [.. its.Select(v => VertexNow(words, v, all: false)).Where(v => v >= 0).Distinct()];
            if (now.Length == 0) throw new ArtException($"`{words.Text}`: a step before it took {(its.Length > 1 ? "these vertices" : "this vertex")} away");
            var lost = its.Count(v => VertexNow(words, v, all: false) < 0);
            if (lost > 0) said.Add($"{lost} of {m.Value} went with a step before it");
            return "vertices:" + string.Join(',', now);
        });
        // v12 in `add` and in a line's places.
        return words.Verb == "add" && option.Length == 0 || option is "corners" or "line" ? Vertex().Replace(word, m => $"v{VertexNow(words, int.Parse(m.Groups["n"].Value))}") : word;
    }

    private int[] FacesNow(Words words, int[] its, string named, List<string> said)
    {
        if (_facesNow == null) return its;
        if (its.Any(f => f >= _facesNow.Length)) throw new ArtException($"`{words.Text}`: {named}: numbers are those from before the first step, faces 0 to {_facesNow.Length - 1}; what a step made is `last`, or named by part or place");
        int[] now = [.. its.SelectMany(f => _facesNow[f]).Distinct().Order()];
        if (now.Length == 0) throw new ArtException($"`{words.Text}`: a step before it took {(its.Length > 1 ? "these faces" : "this face")} away");
        var lost = its.Count(f => _facesNow[f].Length == 0);
        if (lost > 0) said.Add($"{lost} of {named} went with a step before it");
        if (!now.SequenceEqual(its.Distinct().Order())) said.Add($"{(named.Length > 60 ? $"the {its.Length} faces" : named)} by the numbers from before the first step, now {Check.Listed(now, 12)}");
        return now;
    }

    private int VertexNow(Words words, int v, bool all = true)
    {
        if (_verticesNow == null) return v;
        // New ones come after the others: while none of these went, a number past them is a step's own.
        if (v >= _verticesNow.Length) return Array.TrueForAll(_verticesNow.Index().ToArray(), n => n.Item == n.Index) ? v : throw new ArtException($"`{words.Text}`: {v}: numbers are those from before the first step, vertices 0 to {_verticesNow.Length - 1}; give a new one as x,y,z");
        return _verticesNow[v] >= 0 || !all ? _verticesNow[v] : throw new ArtException($"`{words.Text}`: a step before it took vertex {v} away");
    }
}
