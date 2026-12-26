//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Whether the crease that is drawn at an elbow or a knee lies where the skin folds there: a border across the limb, between two
//  planes or two colours, on the side the limb closes on. Where the skin folds is told by its weights:
//  the middle of where they go over from the bone above to the one below. A person's, whose elbows close ahead and knees behind.
//

using System.Numerics;
using NoZ.Editor.Graphics3D;

namespace NoZ.Art;

// Off, Wide: m along the limb, above the fold with plus; the limb there. Drawn: between two planes of one colour, a
// crease and nothing else; else a border that may be meant to be there, a sleeve's. Between: those two planes as `border` takes them, where they are two. Soft: how far
// round it may go along when it is moved, short of where the cloth ends.
public sealed record Crease(string Joint, float Off, float Wide, bool Drawn, int[] Faces, int[] Points, Vector3 At, float Reach, Vector3 Way, float Soft, string Between = "")
{
    private const float Lies = 0.25f, Near = 0.75f, Far = 1.4f;     // shares of the limb's width: so far off is off; farther is no crease of this joint
    private const float Hem = 0.35f;                                // ... and with less cloth than this beyond it, it is a hem and no crease
    private const float Darker = 0.06f, Side = 0.3f, Steppy = 0.35f;

    internal static readonly (string Joint, string Above, string End, float Way)[] Hinges = [("leftforearm", "leftarm", "lefthand", 1f), ("rightforearm", "rightarm", "righthand", 1f), ("leftleg", "leftupleg", "leftfoot", -1f), ("rightleg", "rightupleg", "rightfoot", -1f)];

    // Whether it lay as far off there already, to half a centimetre.
    public static bool IsOld(float off, float old) => off * old > 0f && MathF.Abs(off) < MathF.Abs(old) + 0.005f;

    // Of each joint the drawn one that lies nearest to where it folds, when that is off.
    public static List<Crease> Of(Model model)
    {
        var found = new List<Crease>();
        if (!model.Rigged || model.Skeleton.Vertices.Length == 0) return found;
        var (mesh, skeleton) = (model.Source, model.Skeleton);
        var skin = Skin.Of(skeleton);
        var faces = mesh.Faces.ToArray();
        int[]? place = null;
        foreach (var (name, above, end, way) in Hinges)
        {
            int J(string its) => Array.IndexOf(skin.Canonical, its);
            var (joint, up, down) = (J(name), J(above), J(end));
            if (joint < 0 || up < 0 || down < 0) continue;
            var (head, wide) = (skin.Heads[joint], skin.Radius[joint] * 2f);
            var along = Vector3.Normalize(Vector3.Normalize(skin.Heads[up] - head) + Vector3.Normalize(head - skin.Heads[down]));
            var closes = Vector3.UnitZ * way;
            closes = Vector3.Normalize(closes - along * Vector3.Dot(closes, along));

            // What hangs below the joint, twist bones and all, against what hangs on the bone above.
            var below = new HashSet<string>(StringComparer.Ordinal);
            var both = new HashSet<string>(StringComparer.Ordinal);
            for (var j = 0; j < skeleton.JointNames.Length; j++)
            {
                for (var p = j; p >= 0; p = skeleton.Parents[p])
                    if (p == joint) { below.Add(skeleton.JointNames[j]); both.Add(skeleton.JointNames[j]); break; }
                    else if (p == up) { both.Add(skeleton.JointNames[j]); break; }
            }
            float High(Vector3 p) => Vector3.Dot(p - head, along);
            bool IsIts(MeshFace face, float side)
            {
                if (!MeshFile.IsFaceUsable(face, mesh.Vertices.Count)) return false;
                var normal = MeshNormals.Newell(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(mesh.Vertices), face.Vertices);
                return normal.LengthSquared() > 1e-16f && Vector3.Dot(Vector3.Normalize(normal), closes) > side && MathF.Abs(High(Choice.Middle(mesh, face))) < wide * 1.6f
                    && face.Vertices.Average(v => (mesh.WeightsOf(v) ?? []).Where(w => both.Contains(w.Bone)).Sum(w => w.Weight)) > 0.8f;
            }
            var its = Enumerable.Range(0, faces.Length).Where(f => IsIts(faces[f], Side)).ToHashSet();
            if (its.Count == 0) continue;

            var (sum, total) = (0f, 0f);
            foreach (var v in its.SelectMany(f => faces[f].Vertices).Distinct())
            {
                var share = (mesh.WeightsOf(v) ?? []).Where(w => below.Contains(w.Bone)).Sum(w => w.Weight);
                (sum, total) = (sum + High(mesh.Vertices[v]) * share * (1f - share), total + share * (1f - share));
            }
            if (total < 0.05f) continue;        // hung hard on one bone and the other: it folds at one edge
            var fold = sum / total;

            var round = Enumerable.Range(0, faces.Length).Where(f => IsIts(faces[f], -Side)).ToHashSet();
            Dictionary<int, List<int>>? beside = null;
            var drawn = new List<Crease>();
            foreach (var row in Borders(mesh, faces, its, along, wide))
            {
                // It may run aslant: where it crosses the line the limb closes on is what one sees of it.
                var middles = row.Select(e => (mesh.Vertices[e.A] + mesh.Vertices[e.B]) * 0.5f).OrderByDescending(p => Vector3.Dot(p - head, closes)).ToArray();
                var at = middles.Where(p => Vector3.Dot(p - middles[0], closes) > -0.1f * wide).Aggregate((Sum: Vector3.Zero, N: 0), (s, p) => (s.Sum + p, s.N + 1)) is var front ? front.Sum / front.N : default;
                // Two planes with names of their own in one colour: somebody drew an elbow there.
                var named = row.Count(e => faces[e.F].Gradient == faces[e.G].Gradient && faces[e.F].Plane.Length > 0 && faces[e.G].Plane.Length > 0 && faces[e.F].Plane != faces[e.G].Plane) * 2 > row.Count;
                Add(High(at), named, row, at, wide * 0.5f);
            }
            // A border that runs down the limb and steps across it: an elbow drawn into the shade, whatever else lies at the joint.
            var steps = new List<Crease>();
            foreach (var row in Steps(mesh, faces, round, along, wide))
            {
                var at = row.Aggregate(Vector3.Zero, (s, e) => s + (mesh.Vertices[e.A] + mesh.Vertices[e.B]) * 0.5f) / row.Count;
                if (Vector3.Dot(at - head, closes) > 0f && MathF.Abs(High(at) - fold) < Far * wide && Room(row, High(at)) >= Hem * wide) steps.Add(Of(High(at), true, row, at, wide * 0.5f));
            }
            if (steps.Count > 0 && steps.MinBy(c => MathF.Abs(c.Off))! is var step && MathF.Abs(step.Off) > Lies * wide) { found.Add(step); continue; }
            if (drawn.Count > 0 && drawn.MinBy(c => MathF.Abs(c.Off)) is { } near && MathF.Abs(near.Off) > Lies * wide) found.Add(drawn.Where(c => c.Drawn).MinBy(c => MathF.Abs(c.Off)) ?? near);

            // How far the cloth goes on beyond a row, on the side where it ends sooner: what hangs together with it there.
            float Room(List<(int A, int B, int F, int G)> row, float high)
            {
                place ??= Blame.Weld(mesh, []);
                if (beside == null)
                {
                    beside = [];
                    foreach (var f in round) foreach (var v in faces[f].Vertices) if (beside.TryGetValue(place[v], out var there)) there.Add(f); else beside[place[v]] = [f];
                }
                var seen = row.SelectMany(e => new[] { e.F, e.G }).ToHashSet();
                var open = new Queue<int>(seen);
                var (over, under) = (0f, 0f);
                while (open.TryDequeue(out var f))
                    foreach (var v in faces[f].Vertices)
                    {
                        (over, under) = (MathF.Max(over, High(mesh.Vertices[v]) - high), MathF.Max(under, high - High(mesh.Vertices[v])));
                        foreach (var next in beside.GetValueOrDefault(place[v]) ?? []) if (seen.Add(next)) open.Enqueue(next);
                    }
                return MathF.Min(over, under);
            }
            string Two(List<(int A, int B, int F, int G)> row)
            {
                var pairs = row.Select(e => (A: faces[e.F].Plane, B: faces[e.G].Plane)).Select(p => string.CompareOrdinal(p.A, p.B) < 0 ? p : (A: p.B, B: p.A)).Distinct().ToArray();
                return pairs.Length == 1 && pairs[0].A.Length > 0 && pairs[0].B.Length > 0 && pairs[0].A != pairs[0].B ? $"{pairs[0].A}/{pairs[0].B}" : "";
            }
            void Add(float high, bool dark, List<(int A, int B, int F, int G)> row, Vector3 at, float reach)
            {
                if (MathF.Abs(high - fold) < Near * wide && Room(row, high) >= Hem * wide) drawn.Add(Of(high, dark, row, at, reach));
            }
            Crease Of(float high, bool dark, List<(int A, int B, int F, int G)> row, Vector3 at, float reach) => new(skin.Names[joint], high - fold, wide, dark, [.. row.SelectMany(e => new[] { e.F, e.G }).Distinct().Order()], [.. row.SelectMany(e => new[] { e.A, e.B }).Distinct().Order()], at, reach, along * (fold - high), MathF.Min(wide * 0.5f, Room(row, high) * 0.8f), Two(row));
        }
        return found;
    }

    // The step that lays it where the skin folds, tried on a copy: "" where it lies wrong after it too, or faces turn over. twin: that of the other
    // side, which goes along; where its corners are no mirror image of these, by a step of its own.
    public string Step(Studio studio, Model model, Crease? twin)
    {
        string One(Crease c) => c.Between.Length > 0 ? $"border {c.Between} to={c.Joint}" : FormattableString.Invariant($"move vertices:{string.Join(',', c.Points)} by={c.Way.X:0.###},{c.Way.Y:0.###},{c.Way.Z:0.###} soft={c.Soft:0.###}");
        foreach (var step in twin == null ? new[] { One(this) } : [One(this) + " both=on", $"{One(this)}; {One(twin)}"])
        {
            var call = $"edit {model.Name} do=\"{step}\"";
            if (Tried.Made(studio, model, call) is not { } made || Of(made).Exists(c => c.Drawn && (c.Joint == Joint || c.Joint == twin?.Joint)) || Turned(model.Source, made.Source)) continue;
            return call;
        }
        return "";
    }

    // Whether a face looks the other way than it did.
    private static bool Turned(MeshFile before, MeshFile after)
    {
        var (old, now) = (before.Faces.ToArray(), after.Faces.ToArray());
        if (old.Length != now.Length || before.Vertices.Count != after.Vertices.Count) return false;
        for (var f = 0; f < old.Length; f++)
            if (old[f].Vertices.Any(v => (uint)v < (uint)before.Vertices.Count && before.Vertices[v] != after.Vertices[v]) && MeshFile.IsFaceUsable(old[f], before.Vertices.Count) && MeshFile.IsFaceUsable(now[f], after.Vertices.Count)
                && Vector3.Dot(Choice.Normal(before, old[f]), Choice.Normal(after, now[f])) < 0f) return true;
        return false;
    }

    private static Dictionary<(int, int), List<int>> EdgesOf(MeshFace[] faces, HashSet<int> its)
    {
        var edges = new Dictionary<(int, int), List<int>>();
        foreach (var f in its)
            for (var i = 0; i < faces[f].Vertices.Length; i++)
            {
                var (a, b) = (faces[f].Vertices[i], faces[f].Vertices[(i + 1) % faces[f].Vertices.Length]);
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (!edges.TryGetValue(key, out var there)) edges[key] = there = [];
                there.Add(f);
            }
        return edges;
    }

    private static float Tone(MeshFace face) => face.CornerTones is { Length: > 0 } tones ? tones.Average() : face.Tone;
    private static bool Alike(MeshFace a, MeshFace b) => a.Gradient == b.Gradient && MathF.Abs(Tone(a) - Tone(b)) < 0.02f;

    // Where the border of the same two patches runs down the limb for more than its width and somewhere across it for a good part.
    private static IEnumerable<List<(int A, int B, int F, int G)>> Steps(MeshFile mesh, MeshFace[] faces, HashSet<int> its, Vector3 along, float wide)
    {
        var edges = EdgesOf(faces, its).Where(e => e.Value.Count == 2).ToArray();
        var next = its.ToDictionary(f => f, _ => new List<int>());
        foreach (var (_, two) in edges) if (Alike(faces[two[0]], faces[two[1]])) { next[two[0]].Add(two[1]); next[two[1]].Add(two[0]); }
        var patch = new Dictionary<int, int>();
        foreach (var f in its.Order())
        {
            if (patch.ContainsKey(f)) continue;
            var all = new List<int> { f };
            patch[f] = f;
            for (var i = 0; i < all.Count; i++) foreach (var n in next[all[i]]) if (patch.TryAdd(n, f)) all.Add(n);
        }
        foreach (var pair in edges.Where(e => patch[e.Value[0]] != patch[e.Value[1]] && (faces[e.Value[0]].Gradient != faces[e.Value[1]].Gradient || MathF.Abs(Tone(faces[e.Value[0]]) - Tone(faces[e.Value[1]])) > Darker))
            .GroupBy(e => (Math.Min(patch[e.Value[0]], patch[e.Value[1]]), Math.Max(patch[e.Value[0]], patch[e.Value[1]]))))
        {
            var (down, across) = (0f, new List<(int A, int B, int F, int G)>());
            foreach (var (key, two) in pair)
            {
                var way = mesh.Vertices[key.Item2] - mesh.Vertices[key.Item1];
                var high = MathF.Abs(Vector3.Dot(way, along));
                if (high < 0.6f * way.Length()) across.Add((key.Item1, key.Item2, two[0], two[1])); else down += high;
            }
            if (down < wide) continue;
            foreach (var row in Rows(across)) if (row.Sum(e => Vector3.Distance(mesh.Vertices[e.A], mesh.Vertices[e.B])) > wide * Steppy) yield return row;
        }
    }

    // Edges between two colours that go across the limb, in rows that hang together.
    private static List<List<(int A, int B, int F, int G)>> Borders(MeshFile mesh, MeshFace[] faces, HashSet<int> its, Vector3 along, float wide)
    {
        var left = EdgesOf(faces, its).Where(e => e.Value.Count == 2 && (faces[e.Value[0]].Gradient != faces[e.Value[1]].Gradient || faces[e.Value[0]].Plane != faces[e.Value[1]].Plane || MathF.Abs(faces[e.Value[0]].Tone - faces[e.Value[1]].Tone) > Darker)
            && Vector3.Normalize(mesh.Vertices[e.Key.Item2] - mesh.Vertices[e.Key.Item1]) is var way && MathF.Abs(Vector3.Dot(way, along)) < 0.6f).Select(e => (A: e.Key.Item1, B: e.Key.Item2, F: e.Value[0], G: e.Value[1])).ToList();
        return [.. Rows(left).Where(r => r.Sum(e => Vector3.Distance(mesh.Vertices[e.A], mesh.Vertices[e.B])) > wide * 0.5f)];
    }

    private static List<List<(int A, int B, int F, int G)>> Rows(List<(int A, int B, int F, int G)> edges)
    {
        var (left, rows) = (edges.ToList(), new List<List<(int A, int B, int F, int G)>>());
        while (left.Count > 0)
        {
            var row = new List<(int A, int B, int F, int G)> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (var i = 0; i < row.Count; i++)
                for (var n = left.Count - 1; n >= 0; n--)
                    if (left[n].A == row[i].A || left[n].A == row[i].B || left[n].B == row[i].A || left[n].B == row[i].B) { row.Add(left[n]); left.RemoveAt(n); }
            rows.Add(row);
        }
        return rows;
    }

    public string Says => FormattableString.Invariant($"{(Drawn ? "the crease drawn" : "a border")} at {Joint} lies {MathF.Abs(Off) * 100f:0.#} cm {(Off > 0f ? "above" : "below")} where the skin folds, {MathF.Abs(Off) / Wide * 100f:0} % of the limb's width; near:{At.X:0.###},{At.Y:0.###},{At.Z:0.###},{MathF.Max(Reach, 0.03f):0.###}; {Check.Listed(Faces)}");
}
