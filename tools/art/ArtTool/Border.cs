//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  The step `border`: where two planes meet round a limb, laid on another row of its edges. Nobody counts faces for it: the
//  row is the one `ring:` finds at a joint or a share of a bone, and each face of the two goes to the plane of its side.
//
//      border sleeve_out/sleeve_low_out to=LeftArm@0.9 both=on         border sleeve_*/sleeve_low_* to=LeftForeArm
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed partial class Steps
{
    private const float OffRow = 0.012f;        // m: a row farther from the place asked for is told

    private void Border(Words words)
    {
        var to = words["to"] ?? throw new ArtException($"`{words.Text}`: to= is the joint or the place along a bone, as to=LeftForeArm or to=LeftArm@0.9");
        if (LimbRow.Is(to)) to = to[5..];
        // A bone by itself is its joint.
        if (!to.Contains('@')) to += "@0";
        var planes = Mesh.Faces.Select(f => f.Plane).Where(p => p.Length > 0).ToHashSet(StringComparer.Ordinal);
        var pairs = words.What.SelectMany(w => PairsOf(words, w, planes)).Distinct().ToArray();
        if (pairs.Length == 0) throw new ArtException($"`{words.Text}`: which two planes meet there? border sleeve_out/sleeve_low_out, or sleeve_*/sleeve_low_*");

        List<string> places = [to];
        if (words.On("both"))
        {
            var bone = LimbRow.Of(Named(), "ring:" + to)[0].Bone;
            var other = Opposite(bone);
            if (other == bone) throw new ArtException($"`{words.Text}`: {MeshWhole.LastOf(bone)} has no pair on the other side, so not both");
            places.Add(other + to[to.IndexOf('@')..]);
        }
        var at = new List<List<int>>();
        var place = Blame.Weld(Mesh, at);
        var all = Mesh.Faces.ToArray();
        var goes = new Dictionary<int, string>();
        var (off, met) = (0f, new HashSet<(string, string)>());
        foreach (var where in places)
        {
            var rows = LimbRow.Of(Named(), "ring:" + where);
            var here = 0;
            foreach (var pair in pairs)
                foreach (var row in rows)
                    if (Sort(pair, row)) { met.Add(pair); here++; off = MathF.Max(off, row.Off); }
            if (here == 0) throw new ArtException($"`{words.Text}`: the row round {MeshWhole.LastOf(where)} goes through none of {Look.Few([.. pairs.SelectMany(p => new[] { p.Item1, p.Item2 })], 12)}");
        }
        if (pairs.Where(p => !met.Contains(p)).ToArray() is { Length: > 0 } missed) _besides += $"; not there: {Look.Few([.. missed.Select(p => $"{p.Item1}/{p.Item2}")], 8)}";
        if (goes.Count == 0) throw new ArtException($"`{words.Text}`: the border lies on that row already");

        var edit = Begin();
        foreach (var group in goes.GroupBy(g => g.Value)) MeshPlanes.Assign(edit, group.Select(g => g.Key), group.Key);
        // A plane that lost its last face is a slip of the place.
        var gone = pairs.SelectMany(p => new[] { p.Item1, p.Item2 }).Distinct().Where(p => !Enumerable.Range(0, edit.FaceCount).Any(f => edit.IsFaceLive(f) && edit.FacePlane(f) == p)).ToArray();
        if (gone.Length > 0) throw new ArtException($"`{words.Text}`: nothing would be left of {Look.Few(gone, 6)}: is the place right?");
        Mesh = edit.Commit().Mesh;
        _last = [.. goes.Keys.Order()];
        _took = _last;
        Said.Add($"border on the row round {string.Join(" and ", places.Select(MeshWhole.LastOf))}: {string.Join(", ", goes.GroupBy(g => (From: all[g.Key].Plane, To: g.Value)).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Count()} from {g.Key.From} to {g.Key.To}"))}");
        if (off > OffRow) Doubts.Add(FormattableString.Invariant($"the nearest row of edges there lies up to {off * 100f:0.#} cm from the place asked for: `cut` one where the border is to be, then the same step again"));

        // Whether the row goes between faces of the two.
        bool Sort((string A, string B) pair, LimbRow row)
        {
            var its = Enumerable.Range(0, all.Length).Where(f => (all[f].Plane == pair.A || all[f].Plane == pair.B) && MeshFile.IsFaceUsable(all[f], Mesh.Vertices.Count)).ToArray();
            var wall = new HashSet<(int, int)>();
            for (var i = 0; i < row.Count; i++) wall.Add(MeshTopology.Key(place[row.Vertices[i]], place[row.Vertices[(i + 1) % row.Count]]));
            var beside = new Dictionary<(int, int), List<int>>();
            foreach (var f in its)
                for (var k = 0; k < all[f].Vertices.Length; k++)
                {
                    var key = MeshTopology.Key(place[all[f].Vertices[k]], place[all[f].Vertices[(k + 1) % all[f].Vertices.Length]]);
                    (beside.TryGetValue(key, out var list) ? list : beside[key] = []).Add(f);
                }
            float Along(int f) => Vector3.Dot(Choice.Middle(Mesh, all[f]) - row.Middle, row.Axis);
            // From the row to both sides, over the edges that are none of its own; what hangs together there lies on the side
            // most of its edges on the row say, for a row may waver.
            var side = new Dictionary<int, int>();
            var open = new Queue<int>();
            foreach (var start in wall.SelectMany(e => beside.GetValueOrDefault(e) ?? []).Distinct().ToArray())
            {
                if (!side.TryAdd(start, 0)) continue;
                var (piece, votes) = (new List<int>(), 0f);
                open.Enqueue(start);
                while (open.TryDequeue(out var f))
                {
                    piece.Add(f);
                    var v = all[f].Vertices;
                    for (var k = 0; k < v.Length; k++)
                    {
                        var key = MeshTopology.Key(place[v[k]], place[v[(k + 1) % v.Length]]);
                        if (wall.Contains(key)) votes += Vector3.Dot(Choice.Middle(Mesh, all[f]) - (Mesh.Vertices[v[k]] + Mesh.Vertices[v[(k + 1) % v.Length]]) * 0.5f, row.Axis);
                        else foreach (var next in beside[key]) if (side.TryAdd(next, 0)) open.Enqueue(next);
                    }
                }
                foreach (var f in piece) side[f] = votes > 0f ? 1 : -1;
            }
            if (side.Count == 0) return false;
            float Mean(string plane) => side.Keys.Where(f => all[f].Plane == plane).Select(Along).DefaultIfEmpty(float.NaN).Average();
            var (a, b) = (Mean(pair.A), Mean(pair.B));
            // One that does not come near the row here: this is not where the two meet.
            if (float.IsNaN(a) || float.IsNaN(b)) return false;
            foreach (var (f, s) in side)
            {
                var name = (s > 0) == (a > b) ? pair.A : pair.B;
                if (name != all[f].Plane) goes[f] = name;
            }
            return true;
        }
    }

    // sleeve_*/sleeve_low_*: each two of which the star stands for the same.
    private static IEnumerable<(string A, string B)> PairsOf(Words words, string text, HashSet<string> planes)
    {
        var two = text.Split('/');
        if (two.Length != 2 || two[0].Length == 0 || two[1].Length == 0 || two[0] == two[1]) throw new ArtException($"`{words.Text}`: `{text}` is not two planes, as sleeve_out/sleeve_low_out");
        two = [.. two.Select(t => t.StartsWith("plane:", StringComparison.OrdinalIgnoreCase) ? t[6..] : t)];
        if (two.Count(t => t.Count(c => c == '*') == 1) == 2)
        {
            var (star, found) = (two[0].IndexOf('*'), 0);
            foreach (var a in planes.Order(StringComparer.Ordinal))
            {
                if (a.Length < two[0].Length - 1 || !a.StartsWith(two[0][..star], StringComparison.Ordinal) || !a.EndsWith(two[0][(star + 1)..], StringComparison.Ordinal)) continue;
                var b = two[1].Replace("*", a[star..(a.Length - (two[0].Length - 1 - star))], StringComparison.Ordinal);
                if (a == b || !planes.Contains(b)) continue;
                found++;
                yield return (a, b);
            }
            if (found == 0) throw new ArtException($"`{words.Text}`: no two planes fit `{text}`: {Look.Few([.. planes.Order(StringComparer.Ordinal)], 30)}");
            yield break;
        }
        foreach (var name in two)
            if (!planes.Contains(name)) throw new ArtException($"`{words.Text}`: no plane `{name}`: {Look.Few([.. planes.Order(StringComparer.Ordinal)], 30)}");
        yield return (two[0], two[1]);
    }
}
