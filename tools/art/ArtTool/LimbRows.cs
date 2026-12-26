//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  `ring:LeftUpLeg@0.3`: the closed row of edges that goes round a limb there. None of them has a name in the file: it is
//  looked for when asked, where a plane square to the bone cuts the skin, so a row on a slant or among triangles is found
//  too. What lies over the skin there and closes round it (a trouser leg) has its own row as well.
//
//      ring:LeftUpLeg              halfway along the bone          ring:LeftUpLeg@0.2,0.5,0.8       0 its beginning, 1 its end
//      ring:LeftUpLeg@0.61m        at this height                  ring:LeftUpLeg,LeftLeg           several bones
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Vertices in their order round the limb, then what lies at one place with them; Axis is the bone's way; Held how much of
// each vertex of the mesh hangs on this bone and the next ones. The first Count of the vertices are the row itself; Off how far
// along the bone the farthest of them lies from the place asked for.
public sealed record LimbRow(string Name, int[] Vertices, Vector3 Middle, Vector3 Axis, float[] Held)
{
    public string Bone { get; init; } = "";
    public int Count { get; init; }
    public float Off { get; init; }

    // How far along the limb a place is from the row.
    public float Along(Vector3 place) => MathF.Abs(Vector3.Dot(place - Middle, Axis));

    public static bool Is(string term) => term.StartsWith("ring:", StringComparison.OrdinalIgnoreCase);

    public static List<LimbRow> Of(MeshFile mesh, string term)
    {
        var rings = new List<LimbRow>();
        MeshBone? bone = null;
        foreach (var one in term[(term.IndexOf(':') + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = one.IndexOf('@');
            var where = at >= 0 ? one[(at + 1)..] : bone != null && Text.Number(one.TrimEnd('m'), out _) ? one : "0.5";
            if (at >= 0 || !ReferenceEquals(where, one))
            {
                var name = at >= 0 ? one[..at] : one;
                var named = mesh.Bones.Where(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Concat(mesh.Bones.Where(b => MeshWhole.LastOf(b.Name).Equals(name, StringComparison.OrdinalIgnoreCase))).ToArray();
                bone = named.Length > 0 ? named[0] : throw new ArtException($"`{term}`: no bone `{name}`; a ring goes round one of {Look.Few([.. mesh.Bones.Select(b => MeshWhole.LastOf(b.Name))], 24)}");
            }
            rings.AddRange(Round(mesh, bone!, where, term));
        }
        return rings.Count > 0 ? rings : throw new ArtException($"`{term}`: a bone comes after the colon, as ring:LeftUpLeg@0.3");
    }

    private static List<LimbRow> Round(MeshFile mesh, MeshBone bone, string where, string term)
    {
        var axis = Vector3.Transform(Vector3.UnitY, MeshFile.BoneRestRotation(bone));
        var name = MeshWhole.LastOf(bone.Name);
        var high = where.EndsWith('m');
        if (!Text.Number(high ? where[..^1] : where, out var share)) throw new ArtException($"`{term}`: `{where}` is a share of the bone from 0 to 1, or a height, 0.61m");
        if (high)
        {
            var (low, top) = (bone.Head.Y, bone.Head.Y + axis.Y * bone.Length);
            if (MathF.Abs(axis.Y) < 0.3f) throw new ArtException($"`{term}`: {name} lies too flat for a height; say how far along it, @0 to @1");
            share = (share - low) / (top - low);
            if (share is < -0.01f or > 1.01f) throw new ArtException(FormattableString.Invariant($"`{term}`: {name} goes from {MathF.Min(low, top):0.##} m to {MathF.Max(low, top):0.##} m"));
        }
        else if (share is < 0f or > 1f) throw new ArtException($"`{term}`: 0 is where {name} begins, 1 where it ends");
        var place = bone.Head + axis * (bone.Length * share);
        return Cut(mesh, bone, place, axis) is { Count: > 0 } found ? found : throw new ArtException(FormattableString.Invariant($"`{term}`: no closed row of edges goes round {name} at {share:0.##} of its length ({place.X:0.##},{place.Y:0.##},{place.Z:0.##}): is the skin open there, or another bone's? Try another place, @0 to @1"));
    }

    // Every closed row of this bone's skin where a plane square to the axis cuts it there, one a layer; none: an empty list.
    public static List<LimbRow> Cut(MeshFile mesh, MeshBone bone, Vector3 place, Vector3 axis)
    {
        var name = MeshWhole.LastOf(bone.Name);
        // The skin of this bone and of those it hangs together with, not the other leg's.
        var near = mesh.Bones.Where(b => b.Name == bone.Name || b.Name == bone.Parent || b.Parent == bone.Name).Select(b => b.Name).ToHashSet();
        var its = new bool[mesh.Vertices.Count];
        for (var v = 0; v < its.Length; v++) its[v] = v < mesh.Weights.Count && mesh.Weights[v] is { Length: > 0 } weights && near.Contains(weights.MaxBy(w => w.Weight).Bone);
        var held = new float[its.Length];
        var on = near.Where(b => b != bone.Parent).ToHashSet();
        for (var v = 0; v < held.Length; v++) held[v] = v < mesh.Weights.Count && mesh.Weights[v] is { } all ? all.Where(w => on.Contains(w.Bone)).Sum(w => w.Weight) : 0f;
        var ways = new Dictionary<int, List<int>>();
        foreach (var (a, b) in Choice.Edges([.. mesh.Faces.Where(f => MeshFile.IsFaceUsable(f, mesh.Vertices.Count))]).Keys)
        {
            if (!its[a] || !its[b]) continue;
            foreach (var (from, to) in ((int, int)[])[(a, b), (b, a)]) (ways.TryGetValue(from, out var list) ? list : ways[from] = []).Add(to);
        }

        float Height(int v) => Vector3.Dot(mesh.Vertices[v] - place, axis);
        var found = new List<LimbRow>();
        var seen = new HashSet<int>();
        foreach (var first in ways.Keys.Order())
        {
            if (!seen.Add(first)) continue;
            var piece = new List<int> { first };
            for (var i = 0; i < piece.Count; i++) foreach (var to in ways[piece[i]]) if (seen.Add(to)) piece.Add(to);
            // Where the plane cuts it: the middle to go round.
            var cut = Box.Empty;
            var cuts = 0;
            foreach (var a in piece)
                foreach (var b in ways[a])
                    if (Height(a) is <= 1e-5f and var under && Height(b) is >= -1e-5f and var over)
                    {
                        cut = cut.With(Vector3.Lerp(mesh.Vertices[a], mesh.Vertices[b], over - under > 1e-6f ? Math.Clamp(-under / (over - under), 0f, 1f) : 0.5f));
                        cuts++;
                    }
            if (cuts > 2 && Around(mesh, ways, piece, cut.Middle, axis) is { } row)
            {
                var box = Box.Empty;
                foreach (var v in row) box = box.With(mesh.Vertices[v]);
                // Its places once more, where the skin has two corners at one (a seam, a lining's edge).
                var places = row.Select(v => mesh.Vertices[v]).ToHashSet();
                var taken = row.ToHashSet();
                found.Add(new LimbRow(name, [.. row, .. Enumerable.Range(0, its.Length).Where(v => its[v] && places.Contains(mesh.Vertices[v]) && !taken.Contains(v))], box.Middle, axis, held) { Bone = bone.Name, Count = row.Length, Off = row.Max(v => MathF.Abs(Height(v))) });
            }
        }
        return found;
    }

    // The shortest way along edges once round the middle, the dearer the farther it is from the plane there.
    private static int[]? Around(MeshFile mesh, Dictionary<int, List<int>> ways, List<int> piece, Vector3 middle, Vector3 axis)
    {
        var side = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX));
        var ahead = Vector3.Cross(axis, side);
        var (angle, height) = (new Dictionary<int, float>(), new Dictionary<int, float>());
        foreach (var v in piece)
        {
            var off = mesh.Vertices[v] - middle;
            (angle[v], height[v]) = (MathF.Atan2(Vector3.Dot(off, ahead), Vector3.Dot(off, side)), MathF.Abs(Vector3.Dot(off, axis)));
        }
        // An edge that passes the angle where the count begins anew: +1 one way, -1 the other.
        int Turn(int a, int b) => angle[b] - angle[a] is var d && d > MathF.PI ? -1 : d < -MathF.PI ? 1 : 0;
        var sizes = piece.SelectMany(a => ways[a].Select(b => Vector3.Distance(mesh.Vertices[a], mesh.Vertices[b]))).Order().ToArray();
        var unit = MathF.Max(sizes[sizes.Length / 2] * 0.25f, 1e-5f);
        var (best, price) = ((int[]?)null, float.MaxValue);
        foreach (var start in piece.Where(a => ways[a].Any(b => Turn(a, b) == 1)).OrderBy(a => height[a]).Take(8))
        {
            var (cost, from) = (new Dictionary<(int, int), float> { [(start, 0)] = 0f }, new Dictionary<(int, int), (int, int)>());
            var open = new PriorityQueue<(int V, int Turns), float>();
            open.Enqueue((start, 0), 0f);
            while (open.TryDequeue(out var at, out var spent))
            {
                if (spent > cost[at] || spent >= price) continue;
                if (at == (start, 1))
                {
                    var row = new List<int>();
                    for (var step = at; from.TryGetValue(step, out var before); step = before) row.Add(before.Item1);
                    row.Reverse();
                    // One that meets itself is no ring.
                    if (row.Count > 2 && row.Distinct().Count() == row.Count) (best, price) = ([.. row], spent);
                    break;
                }
                foreach (var b in ways[at.V])
                {
                    var to = (b, at.Turns + Turn(at.V, b));
                    if (to.Item2 is < -1 or > 1) continue;
                    var next = spent + Vector3.Distance(mesh.Vertices[at.V], mesh.Vertices[b]) * (1f + (height[at.V] + height[b]) * 0.5f / unit);
                    if (cost.TryGetValue(to, out var known) && known <= next) continue;
                    (cost[to], from[to]) = (next, at);
                    open.Enqueue(to, next);
                }
            }
        }
        return best;
    }
}
