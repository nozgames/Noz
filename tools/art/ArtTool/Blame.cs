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
    private const float Apart = 0.1f, Jump = 0.35f, Border = 0.6f, Twin = 0.2f, Hair = 0.0025f;       // shares of a vertex's weight that are elsewhere

    private readonly MeshFile _mesh;
    private readonly MeshFace[] _faces;
    private readonly int[] _place;                      // of each vertex
    private readonly List<List<int>> _at = [];          // a place's vertices
    private readonly Dictionary<string, float>[] _weights;  // a place's, 1 in sum
    private readonly HashSet<int>[] _near;              // places an edge away
    private readonly Dictionary<string, (Vector3 Head, Vector3[] Tails)> _bones = new(StringComparer.Ordinal);
    private readonly int[] _twins;                      // places; -1: none
    private readonly BoneSides _sides;
    private readonly float _height;
    private readonly string _name;

    public Blame(string name, MeshFile mesh)
    {
        (_name, _mesh, _faces, _sides) = (name, mesh, [.. mesh.Faces], MeshBone.SidesOf(mesh.Bones));
        _place = Weld(mesh, _at);
        _weights = [.. _at.Select(p => Even(mesh.WeightsOf(p[0])))];
        _near = Near(mesh, _place, _at.Count);
        _height = mesh.Vertices.Count == 0 ? 1f : MathF.Max(mesh.Vertices.Max(p => p.Y) - mesh.Vertices.Min(p => p.Y), 1e-3f);
        foreach (var bone in mesh.Bones)
        {
            // To each joint that hangs on it: a chest reaches to both shoulders.
            Vector3[] next = [.. mesh.Bones.Where(b => b.Parent == bone.Name && b.Deform && Vector3.Distance(b.Head, bone.Head) > 1e-4f).Select(b => b.Head)];
            var before = mesh.Bones.Find(b => b.Name == bone.Parent);
            _bones[bone.Name] = (bone.Head, next.Length > 0 ? next : [before != null ? bone.Head + (bone.Head - before.Head) * 0.5f : bone.Head]);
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
        var places = Places(faces);
        if (places.Length == 0) return ("it has no weights of its own", "");

        var torn = places.Where(Torn).ToArray();
        if (torn.Length > 0) return ($"{Vertices(torn)} are at one place and have not the same weights", Step(torn, "smooth=1"));
        var bare = places.Where(p => _weights[p].Count == 0).ToArray();
        if (bare.Length > 0) return ($"{Vertices(bare)} have no weights and stay with the root", Step(bare, "smooth=3"));

        var far = places.Select(p => (Place: p, Bone: Far(p))).Where(f => f.Bone != null).ToArray();
        if (far.Length > 0)
        {
            var bone = far.GroupBy(f => f.Bone!).MaxBy(g => g.Count())!;
            return Strayed(bone.Key, [.. bone.Select(f => f.Place)]);
        }

        var jumps = places.Where(p => Jumps(p, out _)).ToArray();
        if (jumps.Length > 0)
        {
            var worst = jumps.MaxBy(p => { Jumps(p, out var much); return much; });
            return ($"{Vertices(jumps)} {(Many(jumps) ? "are" : "is")} unlike {(Many(jumps) ? "their" : "its")} neighbours: {Words(_weights[worst])}, they {Words(Mean(worst))}", Repair(jumps));
        }

        // An edge as long as nothing beside its neighbours, its ends hung otherwise: what is a hair at rest is drawn out many times over. The weights
        // are the cause; two cuts that crossed leave such an edge, and a weld is one way to mend it.
        var hairs = places.SelectMany(p => _near[p].Where(n => n > p || !places.Contains(n)).Select(n => (A: p, B: n, Long: Vector3.Distance(Rest(p), Rest(n)))))
            .Where(e => e.Long < Hair * _height && Unlike(_weights[e.A], _weights[e.B]) > 0.02f && _near[e.A].Average(n => Vector3.Distance(Rest(e.A), Rest(n))) > e.Long * 4f).ToArray();
        if (hairs.Length > 0)
        {
            int[] ends = [.. hairs.SelectMany(e => new[] { e.A, e.B }).Distinct()];
            var most = hairs.Max(e => e.Long);
            var (from, to) = (FormattableString.Invariant($"{hairs.Min(e => e.Long) * 1000f:0.#}"), FormattableString.Invariant($"{most * 1000f:0.#}"));
            return ($"{Steps.Of(hairs.Length, "edges")} only {(from == to ? to : $"{from} to {to}")} mm long hang otherwise at one end than at the other, by up to {FormattableString.Invariant($"{hairs.Max(e => Unlike(_weights[e.A], _weights[e.B])):0.00}")} of a share, at {Vertices(ends)}: any bend draws them out many times over",
                Edit(FormattableString.Invariant($"weld {Named(ends)} within={MathF.Ceiling(most * 1200f) / 1000f:0.###} weights=mean")));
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

    private (string Why, string Try) Strayed(string bone, int[] places)
    {
        var worst = places.MaxBy(p => _weights[p][bone]);
        var better = _bones.Where(b => Used.Contains(b.Key)).MinBy(b => Off(worst, b.Key)).Key;
        var other = _sides.Other(bone) is { } twin && twin != bone && Rest(worst).X * _bones[twin].Head.X > 0f;
        return (FormattableString.Invariant($"{Vertices(places)} {(Many(places) ? "hang" : "hangs")} on {Short(bone)} ({_weights[worst][bone]:0.##}){(other ? ", a bone of the other side" : "")}, {Off(worst, bone) * 100f:0} cm away; {Short(better)} is {Off(worst, better) * 100f:0} cm away"), Repair(places));
    }

    // Every bone that moves places far away from it, though another is near, those of the other side first: what is wrong
    // whatever the pose, and the cause of more than one place that breaks.
    public List<(string Why, string Try)> Strays() =>
        [.. Enumerable.Range(0, _at.Count).Select(p => (Place: p, Bone: Far(p))).Where(f => f.Bone != null).GroupBy(f => f.Bone!)
            .Select(g => (Told: Strayed(g.Key, [.. g.Select(f => f.Place)]), Count: g.Count())).OrderByDescending(s => s.Told.Why.Contains("other side", StringComparison.Ordinal)).ThenByDescending(s => s.Count).Select(s => s.Told)];

    // Whether the weights there are wrong by themselves, however little a pose shows of it: they tear, are missing, hang on a
    // bone far away or are one vertex's alone. A border is not: the sole of a shoe is meant to have one.
    public bool Plain(IEnumerable<int> faces) => Places(faces).Any(p => Torn(p) || _weights[p].Count == 0 || Far(p) != null || Jumps(p, out _));

    private int[] Places(IEnumerable<int> faces) => [.. faces.Where(f => f < _faces.Length).SelectMany(f => _faces[f].Vertices).Where(v => (uint)v < (uint)_place.Length).Select(v => _place[v]).Distinct()];

    // What is wrong whatever the pose: places that tear, and weights that are not 1 in sum (the importer evens
    // them out, so nothing is seen of it; it says that a hand or a script left them so).
    public (int[] Torn, int[] Uneven) Facts() => ([.. Enumerable.Range(0, _at.Count).Where(Torn)], [.. Enumerable.Range(0, _at.Count).Where(Uneven)]);

    // Joints that aren't opposite their twin on the other side, in a rig that is even otherwise: one of the two lies
    // wrong. Even: most pairs are; null: it isn't, or has too few.
    public List<(string Bone, string Twin, float Off)>? Aside()
    {
        var pairs = new List<(string Bone, string Twin, float Off)>();
        foreach (var bone in Used.Where(b => _sides.Find(b) is >= 0 and var at && _sides.Side(at) > 0).Order(StringComparer.Ordinal))
            if (_sides.Other(bone) is { } twin && _bones.TryGetValue(twin, out var other))
                pairs.Add((bone, twin, Vector3.Distance(_bones[bone].Head, other.Head with { X = -other.Head.X })));
        return pairs.Count < 4 || pairs.Select(p => p.Off).Order().ElementAt(pairs.Count * 2 / 3) > 0.01f * _height ? null : [.. pairs.Where(p => p.Off > 0.025f * _height).OrderByDescending(p => p.Off)];
    }

    private bool Torn(int place) => _at[place].Count > 1 && _at[place].Exists(v => Unlike(_weights[place], Even(_mesh.WeightsOf(v))) > Apart);
    private bool Uneven(int place) => _near[place].Count > 0 && MathF.Abs(Sum(place) - 1f) > 0.02f;
    private float Sum(int place) => _at[place].Select(v => (_mesh.WeightsOf(v) ?? []).Sum(w => w.Weight)).MaxBy(s => MathF.Abs(s - 1f));

    private HashSet<string>? _used;
    private HashSet<string> Used => _used ??= [.. _weights.SelectMany(w => w.Where(b => b.Value > 0.3f).Select(b => b.Key))];

    private float Off(int place, string bone) => _bones[bone].Tails.Min(t => Skin.Off(Rest(place), _bones[bone].Head, t));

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

    // Not told where one of the two hangs on a bone whose pair cannot be told.
    private bool Lopsided(int place) => _twins[place] >= 0 && _weights[place].Keys.Concat(_weights[_twins[place]].Keys).All(_sides.Told) && Unlike(_weights[place], Turned(_weights[_twins[place]])) > Twin;

    private Dictionary<string, float> Turned(Dictionary<string, float> weights)
    {
        var turned = new Dictionary<string, float>(StringComparer.Ordinal);
        foreach (var (bone, w) in weights) turned[_sides.Other(bone) ?? bone] = w;
        return turned;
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

    // The skin between two fingers is a finger's width from both: smoothed it goes with both, a web. Those of one hand are its maker's.
    private string Step(int[] places, string how) => how == "smooth=3" && places.Any(p => _weights[p].Any(w => w.Value > 0.1f && IsFinger(w.Key))) ? "" : Edit($"weights {(places.Sum(p => _at[p].Count) <= Few ? "" : "points ")}{Named(places)} {how}");
    public static bool IsFinger(string bone) => System.Text.RegularExpressions.Regex.IsMatch(MeshWhole.LastOf(bone), "thumb|index|middle|(?<!sp|st|ear)ring([0-9_]|$)|pinky|finger", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private string Edit(string step) => $"edit {_name} do=\"{step}\"";

    private const int Few = 16;

    // The vertices by number where they are few, else the place.
    private string Named(int[] places)
    {
        int[] its = [.. places.SelectMany(p => _at[p]).Order()];
        if (its.Length <= Few) return $"vertices:{string.Join(",", its)}";
        var middle = places.Aggregate(Vector3.Zero, (sum, p) => sum + Rest(p)) / places.Length;
        var reach = places.Max(p => Vector3.Distance(Rest(p), middle)) + 0.001f;
        return FormattableString.Invariant($"near:{middle.X:0.###},{middle.Y:0.###},{middle.Z:0.###},{reach:0.###}");
    }
}
