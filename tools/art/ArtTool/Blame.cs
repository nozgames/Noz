//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Why a rig breaks at a place: what is wrong with the weights there, in the source, and the step of `edit`
//  to try. In this order, the surest first:
//
//      two vertices at one place that have not the same weights: the surface tears there
//      no weights at all: it stays with the root
//      a bone far away that moves it, while another one runs by
//      one that is unlike its neighbours, which are alike among themselves
//      a border: from one bone to another within one edge
//      unlike its twin on the other side
//
//  None of these: said so. Then it is the clip, the pose or the faces (too few rows round a joint).
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

public sealed class Blame
{
    private const float Apart = 0.1f, Jump = 0.35f, Border = 0.6f, Twin = 0.2f;       // shares of a vertex's weight that are elsewhere

    private readonly MeshFile _mesh;
    private readonly int[] _place;                      // of each vertex
    private readonly List<List<int>> _at = [];          // a place's vertices
    private readonly Dictionary<string, float>[] _weights;  // a place's, 1 in sum
    private readonly HashSet<int>[] _near;              // places an edge away
    private readonly Dictionary<string, (Vector3 Head, Vector3 Tail)> _bones = new(StringComparer.Ordinal);
    private readonly int[] _twins;                      // places; -1: none
    private readonly float _height;
    private readonly string _name;

    public Blame(string name, MeshFile mesh)
    {
        (_name, _mesh) = (name, mesh);
        _place = Weld(mesh, _at);
        _weights = [.. _at.Select(p => Even(mesh.WeightsOf(p[0])))];
        _near = Near(mesh, _place, _at.Count);
        _height = mesh.Vertices.Count == 0 ? 1f : MathF.Max(mesh.Vertices.Max(p => p.Y) - mesh.Vertices.Min(p => p.Y), 1e-3f);
        foreach (var bone in mesh.Bones)
        {
            var next = mesh.Bones.Find(b => b.Parent == bone.Name && b.Deform && Vector3.Distance(b.Head, bone.Head) > 1e-4f);
            var before = mesh.Bones.Find(b => b.Name == bone.Parent);
            _bones[bone.Name] = (bone.Head, next?.Head ?? (before != null ? bone.Head + (bone.Head - before.Head) * 0.5f : bone.Head));
        }
        var twins = Steps.TwinsOf(mesh);
        _twins = [.. _at.Select(p => twins[p[0]] is >= 0 and var there ? _place[there] : -1)];
    }

    private Vector3 Rest(int place) => _mesh.Vertices[_at[place][0]];

    // ---- weights by place ----

    public static int[] Weld(MeshFile mesh, List<List<int>> at)
    {
        var (known, place) = (new Dictionary<(int, int, int), int>(), new int[mesh.Vertices.Count]);
        for (var v = 0; v < place.Length; v++)
        {
            var p = mesh.Vertices[v];
            var key = ((int)MathF.Round(p.X * 1e5f), (int)MathF.Round(p.Y * 1e5f), (int)MathF.Round(p.Z * 1e5f));
            if (!known.TryGetValue(key, out place[v])) { known[key] = place[v] = at.Count; at.Add([]); }
            at[place[v]].Add(v);
        }
        return place;
    }

    public static HashSet<int>[] Near(MeshFile mesh, int[] place, int count)
    {
        var near = new HashSet<int>[count];
        for (var i = 0; i < count; i++) near[i] = [];
        foreach (var face in mesh.Faces)
        {
            if (!MeshFile.IsFaceUsable(face, mesh.Vertices.Count)) continue;
            for (var i = 0; i < face.Vertices.Length; i++)
            {
                var (a, b) = (place[face.Vertices[i]], place[face.Vertices[(i + 1) % face.Vertices.Length]]);
                if (a != b) { near[a].Add(b); near[b].Add(a); }
            }
        }
        return near;
    }

    private static Dictionary<string, float> Even(MeshWeight[]? weights)
    {
        var (sum, its) = ((weights ?? []).Sum(w => w.Weight), new Dictionary<string, float>(StringComparer.Ordinal));
        if (sum > 0f) foreach (var w in weights!) its[w.Bone] = its.GetValueOrDefault(w.Bone) + w.Weight / sum;
        return its;
    }

    // How much of it hangs elsewhere: 0 the same, 1 not one bone in common.
    private static float Unlike(Dictionary<string, float> a, Dictionary<string, float> b) =>
        a.Count == 0 || b.Count == 0 ? 0f : 1f - a.Sum(w => MathF.Min(w.Value, b.GetValueOrDefault(w.Key)));

    // ---- the cause ----

    // faces: of the source. Why, and what to do.
    public (string Why, string Try) Of(IEnumerable<int> faces)
    {
        var all = _mesh.Faces.ToArray();
        int[] places = [.. faces.Where(f => f < all.Length).SelectMany(f => all[f].Vertices).Where(v => (uint)v < (uint)_place.Length).Select(v => _place[v]).Distinct()];
        if (places.Length == 0) return ("it has no weights of its own", "");

        var torn = places.Where(Torn).ToArray();
        if (torn.Length > 0) return ($"{Vertices(torn)} are at one place and have not the same weights", Step(torn, "smooth=1"));
        var bare = places.Where(p => _weights[p].Count == 0).ToArray();
        if (bare.Length > 0) return ($"{Vertices(bare)} have no weights and stay with the root", Step(bare, "smooth=3"));

        var far = places.Select(p => (Place: p, Bone: Far(p))).Where(f => f.Bone != null).ToArray();
        if (far.Length > 0)
        {
            var bone = far.GroupBy(f => f.Bone!).MaxBy(g => g.Count())!;
            var worst = bone.MaxBy(f => _weights[f.Place][bone.Key]).Place;
            var better = _bones.Where(b => Used.Contains(b.Key)).MinBy(b => Off(worst, b.Key)).Key;
            return (FormattableString.Invariant($"{Vertices([.. bone.Select(f => f.Place)])} {(bone.Count() > 1 ? "hang" : "hangs")} on {Short(bone.Key)} ({_weights[worst][bone.Key]:0.##}), {Off(worst, bone.Key) * 100f:0} cm away; {Short(better)} is {Off(worst, better) * 100f:0} cm away"), Repair([.. bone.Select(f => f.Place)]));
        }

        var jumps = places.Where(p => Jumps(p, out _)).ToArray();
        if (jumps.Length > 0)
        {
            var worst = jumps.MaxBy(p => { Jumps(p, out var much); return much; });
            return ($"{Vertices(jumps)} {(Many(jumps) ? "are" : "is")} unlike {(Many(jumps) ? "their" : "its")} neighbours: {Words(_weights[worst])}, they {Words(Mean(worst))}", Repair(jumps));
        }

        var borders = places.Where(p => _near[p].Any(n => Unlike(_weights[p], _weights[n]) >= Border)).ToArray();
        if (borders.Length > 0)
        {
            var worst = borders.MaxBy(p => _near[p].Max(n => Unlike(_weights[p], _weights[n])));
            var other = _near[worst].MaxBy(n => Unlike(_weights[worst], _weights[n]));
            return ($"a border: {Words(_weights[worst])} beside {Words(_weights[other])} within one edge, at {Vertices(borders)}", Step(borders, "smooth=3"));
        }

        var unlike = places.Where(Lopsided).ToArray();
        if (unlike.Length > 0)
        {
            var worst = unlike.MaxBy(p => Unlike(_weights[p], Turned(_weights[_twins[p]])));
            return ($"{Vertices(unlike)} {(Many(unlike) ? "are" : "is")} unlike {(Many(unlike) ? "their twins" : "its twin")} on the other side: {Words(_weights[worst])}, there {Words(Turned(_weights[_twins[worst]]))}", Step(unlike, "mirror=on"));
        }
        return ("nothing stands out in its weights: the pose, the clip, or too few rows of faces for the bend", "");
    }

    // What is wrong whatever the pose: places that tear, and weights that are not 1 in sum (the importer evens
    // them out, so nothing is seen of it; it says that a hand or a script left them so).
    public (int[] Torn, int[] Uneven) Facts() => ([.. Enumerable.Range(0, _at.Count).Where(Torn)], [.. Enumerable.Range(0, _at.Count).Where(Uneven)]);

    // Joints that aren't opposite their twin on the other side, in a rig that is even otherwise: one of the two lies
    // wrong. Even: most pairs are; null: it isn't, or has too few.
    public List<(string Bone, string Twin, float Off)>? Aside()
    {
        var pairs = new List<(string Bone, string Twin, float Off)>();
        foreach (var bone in Used.Where(b => b.Contains("Left", StringComparison.Ordinal) && _bones.ContainsKey(b)).Order(StringComparer.Ordinal))
            if (bone.Replace("Left", "Right", StringComparison.Ordinal) is var twin && _bones.TryGetValue(twin, out var other))
                pairs.Add((bone, twin, Vector3.Distance(_bones[bone].Head, other.Head with { X = -other.Head.X })));
        return pairs.Count < 4 || pairs.Select(p => p.Off).Order().ElementAt(pairs.Count * 2 / 3) > 0.01f * _height ? null : [.. pairs.Where(p => p.Off > 0.025f * _height).OrderByDescending(p => p.Off)];
    }

    private bool Torn(int place) => _at[place].Count > 1 && _at[place].Exists(v => Unlike(_weights[place], Even(_mesh.WeightsOf(v))) > Apart);
    private bool Uneven(int place) => _near[place].Count > 0 && MathF.Abs(Sum(place) - 1f) > 0.02f;
    private float Sum(int place) => _at[place].Select(v => (_mesh.WeightsOf(v) ?? []).Sum(w => w.Weight)).MaxBy(s => MathF.Abs(s - 1f));

    private HashSet<string>? _used;
    private HashSet<string> Used => _used ??= [.. _weights.SelectMany(w => w.Where(b => b.Value > 0.3f).Select(b => b.Key))];

    private float Off(int place, string bone) => Skin.Off(Rest(place), _bones[bone].Head, _bones[bone].Tail);

    // The bone that moves it from far away, though another is near.
    private string? Far(int place)
    {
        foreach (var (bone, weight) in _weights[place])
            if (weight >= 0.2f && _bones.ContainsKey(bone) && Off(place, bone) is var off && off > 0.12f * _height && Used.Any(b => _bones.ContainsKey(b) && Off(place, b) * 3f + 0.03f * _height < off)) return bone;
        return null;
    }

    private Dictionary<string, float> Mean(int place)
    {
        var mean = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var n in _near[place]) foreach (var (bone, w) in _weights[n]) mean[bone] = mean.GetValueOrDefault(bone) + w / _near[place].Count;
        return mean;
    }

    private bool Jumps(int place, out float much)
    {
        much = 0f;
        if (_near[place].Count < 3) return false;
        var mean = Mean(place);
        much = Unlike(_weights[place], mean);
        return much >= Jump && _near[place].Average(n => Unlike(_weights[n], mean)) < 0.5f * much;
    }

    private bool Lopsided(int place) => _twins[place] >= 0 && Unlike(_weights[place], Turned(_weights[_twins[place]])) > Twin;

    private Dictionary<string, float> Turned(Dictionary<string, float> weights)
    {
        var turned = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (bone, w) in weights) turned[OtherSide(bone, _mesh.Bones)] = w;
        return turned;
    }

    // LeftArm for RightArm, hand_l for hand_r, as far as there is such a bone.
    public static string OtherSide(string bone, List<MeshBone> bones)
    {
        foreach (var (a, b) in new[] { ("Left", "Right"), ("left", "right"), ("_L", "_R"), ("_l", "_r"), (".L", ".R"), (".l", ".r") })
            foreach (var (from, to) in new[] { (a, b), (b, a) })
                if (bone.Contains(from, StringComparison.Ordinal) && bone.Replace(from, to) is var other && bones.Exists(x => x.Name == other)) return other;
        return bone;
    }

    // ---- in words ----

    private static bool Many(int[] places) => places.Length > 1;
    private static string Short(string bone) => bone[(bone.LastIndexOf(':') + 1)..];
    private static string Words(Dictionary<string, float> weights) => weights.Count == 0 ? "nothing" : string.Join(" ", weights.OrderByDescending(w => w.Value).Take(2).Select(w => FormattableString.Invariant($"{Short(w.Key)} {w.Value:0.##}")));

    public string Vertices(int[] places)
    {
        int[] its = [.. places.SelectMany(p => _at[p]).Order()];
        return its.Length == 1 ? $"vertex {its[0]}" : its.Length <= 6 ? $"vertices {string.Join(",", its)}" : $"{its.Length} vertices ({string.Join(",", its.Take(4))} ...)";
    }

    // From the twin where that one is sound, else from the neighbours.
    private string Repair(int[] places) =>
        Step(places, places.All(p => _twins[p] >= 0 && _twins[p] != p && Far(_twins[p]) == null && !Jumps(_twins[p], out _)) ? "mirror=on" : "smooth=3");

    // The vertices by number where they are few, else the place.
    private string Step(int[] places, string how)
    {
        int[] its = [.. places.SelectMany(p => _at[p]).Order()];
        if (its.Length <= 16) return $"edit {_name} do=\"weights vertices:{string.Join(",", its)} {how}\"";
        var middle = places.Aggregate(Vector3.Zero, (sum, p) => sum + Rest(p)) / places.Length;
        var reach = places.Max(p => Vector3.Distance(Rest(p), middle)) + 0.001f;
        return FormattableString.Invariant($"edit {_name} do=\"weights points near:{middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###},{reach:0.###} {how}\"");
    }
}
