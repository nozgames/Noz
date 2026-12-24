//
//  NoZ - Copyright(c) 2026 NoZ Games, LLC
//
//  Two edits of one .mesh put together: mine (the editor's, not saved yet, or an undo step's) and
//  theirs (the file another program wrote), both made from the same base. So a person and an agent
//  can work on one mesh (docs/MeshFormat.md "Two at one mesh").
//
//    what only one side changed    is that side's
//    what both changed             is mine, and theirs is named in Clashes: a vertex moved by both,
//                                  a face coloured by both, a socket put in two places
//    refused (Text null, Why)      where the two surfaces can't be put together without losing some
//                                  of mine or leaving a hole or a double face: both cut the same
//                                  face up, or theirs took away what mine moved or painted
//
//  The surface: a vertex has no name, only its place in the list, and an edit renumbers it. So each
//  side's vertices are matched with the base's first (Match: the ones left where they were, in
//  order, then what lies between them by nearness), and faces are compared by the vertices they
//  join. A face whose corners changed is one gone and one new. Everything else in the file (rig,
//  sockets, props, effects ...) is merged as text nodes, found by their name and first word.
//

using System.Numerics;
using System.Text;

namespace NoZ.Editor.Graphics3D;

public static class MeshMerge
{
    public sealed record Result(string? Text, List<string> Clashes, string Why = "")
    {
        public bool Merged => Text != null;
    }

    private sealed class Refusal(string why) : Exception(why);

    private sealed class Face
    {
        public required int[] Corners;      // merged vertex ids, the lowest first
        public required string Key;
        public required string Group;
        public required string Gradient;
        public required string Tones;       // one number, or one a corner
        public required string Smooth;
        public bool SameLook(Face other) => Group == other.Group && Gradient == other.Gradient && Tones == other.Tones && Smooth == other.Smooth;
    }

    private sealed class Side
    {
        public required KdlDocument Document;
        public List<Vector3> Positions = [];
        public List<string> Weights = [];
        public int[] Ids = [];                                  // merged id of each vertex, in the file's order
        public readonly Dictionary<int, int> IndexOf = [];      // and back
        public readonly List<Face> Faces = [];
        public readonly Dictionary<string, Face> ByKey = [];
        public readonly List<(string Key, KdlNode Node)> Groups = [];
        public readonly HashSet<(int, int)> Sharp = [];

        public bool Has(int id) => IndexOf.ContainsKey(id);
        public Vector3 Position(int id) => Positions[IndexOf[id]];
        public string Weight(int id) => Weights[IndexOf[id]];
    }

    // The three as texts of the file at `path` (its parent and items are found from there).
    public static Result Merge(string baseText, string mine, string theirs, string path)
    {
        var clashes = new List<string>();
        try
        {
            var b = Read(baseText, path);
            var m = Read(mine, path);
            var t = Read(theirs, path);
            var (textB, textM, textT) = (KdlWriter.Write(b.Document), KdlWriter.Write(m.Document), KdlWriter.Write(t.Document));
            if (textT == textB || textT == textM) return new Result(textM, clashes);
            if (textM == textB) return new Result(textT, clashes);

            Number(b, m, t);
            var document = new KdlDocument { Version = MeshFile.FormatVersion, NewLine = m.Document.NewLine };
            foreach (var node in MergeLists(Others(b), Others(m), Others(t), "", clashes)) document.Add(node);
            MergeSurface(document, b, m, t, clashes);
            return new Result(MeshFile.Parse(KdlWriter.Write(document), path).Write(), clashes);
        }
        catch (Exception e) when (e is Refusal or KdlException or InvalidDataException)
        {
            return new Result(null, clashes, e.Message);
        }
    }

    // ---- reading ----

    private static bool IsSurface(KdlNode node) => node.Name is "vertices" or "faces" or "edges";
    private static List<KdlNode> Others(Side side) => [.. side.Document.Nodes.Where(n => !IsSurface(n) && n.Name != KdlDocument.VersionNode)];

    private static Side Read(string text, string path)
    {
        var side = new Side { Document = KdlDocument.Parse(MeshFile.Parse(text, path).Write(), path) };
        foreach (var list in side.Document.Nodes.Where(n => n.Name == "vertices"))
            foreach (var v in list.Children ?? [])
            {
                side.Positions.Add(new Vector3(v.GetFloat(0), v.GetFloat(1), v.GetFloat(2)));
                side.Weights.Add(string.Join("\n", (v.Children ?? []).Select(KdlWriter.WriteNode)));
            }
        return side;
    }

    private static string Text(KdlValue value)
    {
        var text = new StringBuilder();
        KdlWriter.WriteValue(text, value);
        return text.ToString();
    }

    // ---- which vertex is which ----

    // The base's vertices are 0.. in its order; a side's own follow.
    private static void Number(Side b, Side m, Side t)
    {
        var next = b.Positions.Count;
        b.Ids = [.. Enumerable.Range(0, next)];
        foreach (var side in (Side[])[m, t])
        {
            side.Ids = Match(b.Positions, side.Positions);
            for (var i = 0; i < side.Ids.Length; i++)
                if (side.Ids[i] < 0) side.Ids[i] = next++;
        }
        foreach (var side in (Side[])[b, m, t])
        {
            for (var i = 0; i < side.Ids.Length; i++) side.IndexOf[side.Ids[i]] = i;
            ReadFaces(side);
        }
    }

    // For each of `b` the index in `a` it is, or -1: new. Order is kept: an edit takes vertices out
    // and puts new ones in, it doesn't shuffle them.
    public static int[] Match(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b)
    {
        var match = new int[b.Count];
        Array.Fill(match, -1);

        // The ones that stand alone at their place in both, as the longest run in the same order.
        var placeA = Single(a);
        var pairs = Single(b).Where(p => p.Value >= 0 && placeA.GetValueOrDefault(p.Key, -1) >= 0)
            .Select(p => (A: placeA[p.Key], B: p.Value)).OrderBy(p => p.B).ToList();
        var anchors = LongestRising(pairs);

        var (fromA, fromB) = (0, 0);
        foreach (var (toA, toB) in anchors.Append((A: a.Count, B: b.Count)))
        {
            MatchGap(a, b, match, fromA, toA, fromB, toB);
            if (toB < b.Count) match[toB] = toA;
            (fromA, fromB) = (toA + 1, toB + 1);
        }
        return match;
    }

    private static Dictionary<Vector3, int> Single(IReadOnlyList<Vector3> positions)
    {
        var single = new Dictionary<Vector3, int>();
        for (var i = 0; i < positions.Count; i++)
            if (!single.TryAdd(positions[i], i)) single[positions[i]] = -1;
        return single;
    }

    private static List<(int A, int B)> LongestRising(List<(int A, int B)> pairs)
    {
        var tails = new List<int>();
        var before = new int[pairs.Count];
        for (var i = 0; i < pairs.Count; i++)
        {
            var (lo, hi) = (0, tails.Count);
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (pairs[tails[mid]].A < pairs[i].A) lo = mid + 1; else hi = mid;
            }
            before[i] = lo > 0 ? tails[lo - 1] : -1;
            if (lo == tails.Count) tails.Add(i); else tails[lo] = i;
        }
        var run = new List<(int, int)>();
        for (var i = tails.Count > 0 ? tails[^1] : -1; i >= 0; i = before[i]) run.Add(pairs[i]);
        run.Reverse();
        return run;
    }

    // Between two anchors: as many on both sides are each other, moved. Else the cheapest way in
    // order, where a pair costs its distance and one left alone a fixed share of the gap's size.
    private static void MatchGap(IReadOnlyList<Vector3> a, IReadOnlyList<Vector3> b, int[] match, int a0, int a1, int b0, int b1)
    {
        var (n, m) = (a1 - a0, b1 - b0);
        if (n <= 0 || m <= 0) return;
        if (n == m)
        {
            for (var i = 0; i < n; i++) match[b0 + i] = a0 + i;
            return;
        }
        if ((long)n * m > 40_000_000) throw new Refusal($"{n} vertices against {m} have nothing in common");
        var (min, max) = (a[a0], a[a0]);
        for (var i = a0; i < a1; i++) (min, max) = (Vector3.Min(min, a[i]), Vector3.Max(max, a[i]));
        for (var i = b0; i < b1; i++) (min, max) = (Vector3.Min(min, b[i]), Vector3.Max(max, b[i]));
        var alone = MathF.Max((max - min).Length() * 0.1f, 1e-6f);

        var cost = new float[n + 1, m + 1];
        for (var i = 0; i <= n; i++)
            for (var j = 0; j <= m; j++)
            {
                if (i == 0 || j == 0) { cost[i, j] = (i + j) * alone; continue; }
                var both = cost[i - 1, j - 1] + Vector3.Distance(a[a0 + i - 1], b[b0 + j - 1]);
                cost[i, j] = MathF.Min(both, MathF.Min(cost[i - 1, j], cost[i, j - 1]) + alone);
            }
        for (var (i, j) = (n, m); i > 0 && j > 0;)
        {
            if (cost[i, j] == cost[i - 1, j - 1] + Vector3.Distance(a[a0 + i - 1], b[b0 + j - 1])) { match[b0 + --j] = a0 + --i; continue; }
            if (cost[i, j] == cost[i - 1, j] + alone) i--; else j--;
        }
    }

    private static void ReadFaces(Side side)
    {
        var seen = new Dictionary<string, int>();
        foreach (var node in side.Document.Nodes)
        {
            if (node.Name == "edges")
                foreach (var sharp in node.Children ?? [])
                    if (sharp.ArgCount == 2) side.Sharp.Add(MeshTopology.Key(Id(sharp.GetInt(0)), Id(sharp.GetInt(1))));
            if (node.Name != "faces") continue;
            var part = node.PropString("part", "");
            var group = $"{part}#{Times(seen, "g " + part)}";
            side.Groups.Add((group, node));
            foreach (var f in node.Children ?? [])
            {
                if (f.ArgCount == 0) continue;
                var corners = new int[f.ArgCount];
                for (var i = 0; i < corners.Length; i++) corners[i] = Id(f.GetInt(i));
                var first = Array.IndexOf(corners, corners.Min());
                corners = [.. corners[first..], .. corners[..first]];
                var tones = f.Child("tone")?.Args.Select(Text).ToArray();
                if (tones?.Length == corners.Length) tones = [.. tones[first..], .. tones[..first]];
                var key = string.Join(' ', corners);
                var twin = Times(seen, "f " + key);
                var face = new Face
                {
                    Corners = corners,
                    Key = twin == 0 ? key : $"{key} #{twin}",
                    Group = group,
                    Gradient = f.PropString("gradient", ""),
                    Tones = tones != null ? string.Join(' ', tones) : f.Prop("tone") is { } tone ? Text(tone) : "",
                    Smooth = f.Prop("smooth") is { } smooth ? Text(smooth) : "",
                };
                side.Faces.Add(face);
                side.ByKey[face.Key] = face;
            }
        }

        int Id(int index) => (uint)index < (uint)side.Ids.Length ? side.Ids[index] : throw new Refusal($"a face or an edge names vertex {index}, which isn't there");
        static int Times(Dictionary<string, int> seen, string key) => seen[key] = seen.TryGetValue(key, out var n) ? n + 1 : 0;
    }

    // ---- the surface ----

    private static void MergeSurface(KdlDocument document, Side b, Side m, Side t, List<string> clashes)
    {
        RefuseTwoCuts(b, m, t);

        var faces = new List<Face>();
        foreach (var mine in m.Faces)
        {
            if (!b.ByKey.TryGetValue(mine.Key, out var old)) { faces.Add(mine); continue; }
            if (t.ByKey.TryGetValue(mine.Key, out var other)) { faces.Add(Look(old, mine, other, clashes)); continue; }
            if (!mine.SameLook(old)) throw new Refusal($"theirs took away or cut a face that mine painted ({Where(m, mine)})");
        }
        foreach (var other in t.Faces)
        {
            if (m.ByKey.ContainsKey(other.Key)) continue;
            if (!b.ByKey.TryGetValue(other.Key, out var old)) faces.Add(other);
            else if (!other.SameLook(old)) clashes.Add($"a face mine took away was painted by theirs ({Where(t, other)})");
        }

        var used = new HashSet<int>(faces.SelectMany(f => f.Corners));
        var kept = new List<int>();
        foreach (var id in m.Ids)
        {
            if (!b.Has(id) || t.Has(id) || used.Contains(id)) { kept.Add(id); continue; }
            if (m.Position(id) != b.Position(id)) throw new Refusal($"theirs took away a vertex that mine moved ({At(m.Position(id))})");
        }
        foreach (var id in t.Ids)
            if (!m.Has(id) && (!b.Has(id) || used.Contains(id))) kept.Add(id);
        foreach (var id in b.Ids)
            if (!m.Has(id) && t.Has(id) && !used.Contains(id) && t.Position(id) != b.Position(id))
                clashes.Add($"a vertex mine took away was moved by theirs ({At(t.Position(id))})");

        RefuseBrokenSurface(faces, b, m, t);

        var index = new Dictionary<int, int>();
        var vertices = new KdlNode("vertices") { Children = [] };
        var movedByBoth = 0;
        foreach (var id in kept)
        {
            index[id] = index.Count;
            var position = Three(Position(b), Position(m), Position(t), out var clash);
            if (clash && movedByBoth++ < 8) clashes.Add($"a vertex moved by both ({At(m.Position(id))} is mine, {At(t.Position(id))} theirs)");
            var weights = Three(Weight(b), Weight(m), Weight(t), out clash).Text;
            if (clash) clashes.Add($"the weights of a vertex changed by both ({At(position)})");
            var v = new KdlNode("v", KdlValue.FromNumber(position.X), KdlValue.FromNumber(position.Y), KdlValue.FromNumber(position.Z));
            if (weights.Length > 0)
            {
                v.InlineChildren = true;
                foreach (var w in KdlDocument.Parse(weights).Nodes) v.AddChild(w);
            }
            vertices.AddChild(v);

            Vector3? Position(Side side) => side.Has(id) ? side.Position(id) : null;
            Words? Weight(Side side) => side.Has(id) ? new Words(side.Weight(id)) : null;
        }
        if (movedByBoth > 8) clashes.Add($"and {movedByBoth - 8} more vertices moved by both");
        if (vertices.Children!.Count > 0 || m.Document.Nodes.Exists(n => n.Name == "vertices")) document.Add(vertices);

        foreach (var (group, node) in m.Groups.Concat(t.Groups.Where(g => !m.Groups.Exists(own => own.Key == g.Key))))
        {
            var its = faces.Where(f => f.Group == group).ToList();
            if (its.Count == 0 && !m.Groups.Exists(g => g.Key == group)) continue;
            var old = b.Groups.Find(g => g.Key == group).Node;
            var other = t.Groups.Find(g => g.Key == group).Node;
            var head = Bare(node);
            if (old != null && other != null) MergeProps(head, Bare(old), Bare(node), Bare(other), $"part {node.PropString("part", "(no name)")}", clashes);
            head.Children = [];
            foreach (var face in its) head.AddChild(FaceNode(face, index));
            document.Add(head);
        }

        var edges = new HashSet<(int, int)>(faces.SelectMany(Edges).Select(e => MeshTopology.Key(e.A, e.B)));
        var sharp = new KdlNode("edges") { Children = [] };
        foreach (var edge in m.Sharp.Union(t.Sharp))
        {
            var (inB, inM, inT) = (b.Sharp.Contains(edge), m.Sharp.Contains(edge), t.Sharp.Contains(edge));
            if (inB && !(inM && inT)) continue;         // one side cleared it
            if (!edges.Contains(edge) || !index.TryGetValue(edge.Item1, out var from) || !index.TryGetValue(edge.Item2, out var to)) continue;
            sharp.AddChild(new KdlNode("sharp").AddArg(from).AddArg(to));
        }
        if (sharp.Children!.Count > 0) document.Add(sharp);
    }

    // A face both sides cut up, or one cut up and the other took away: whose pieces are they?
    private static void RefuseTwoCuts(Side b, Side m, Side t)
    {
        foreach (var old in b.Faces)
        {
            if (m.ByKey.ContainsKey(old.Key) || t.ByKey.ContainsKey(old.Key)) continue;
            foreach (var (side, other) in ((Side, Side)[])[(m, t), (t, m)])
                foreach (var face in side.Faces)
                    if (!b.ByKey.ContainsKey(face.Key) && !other.ByKey.ContainsKey(face.Key) && face.Corners.Count(old.Corners.Contains) >= 2)
                        throw new Refusal($"both changed the corners of one face ({Where(b, old)})");
        }
    }

    // No edge may be used twice the same way, or lie open, that wasn't so on either side.
    private static void RefuseBrokenSurface(List<Face> faces, Side b, Side m, Side t)
    {
        var (all, ofM, ofT, ofB) = (Count(faces), Count(m.Faces), Count(t.Faces), Count(b.Faces));
        foreach (var ((from, to), count) in all)
        {
            if (count > 1 && ofM.GetValueOrDefault((from, to)) < 2 && ofT.GetValueOrDefault((from, to)) < 2)
                throw new Refusal($"two faces would lie on one another ({Place(from)})");
            if (all.ContainsKey((to, from))) continue;
            if (Open(ofM) || Open(ofT) || Open(ofB)) continue;
            throw new Refusal($"a hole would open ({Place(from)})");

            bool Open(Dictionary<(int, int), int> of) => of.ContainsKey((from, to)) && !of.ContainsKey((to, from));
        }

        string Place(int id) => At(m.Has(id) ? m.Position(id) : t.Position(id));
        static Dictionary<(int, int), int> Count(List<Face> faces)
        {
            var count = new Dictionary<(int, int), int>();
            foreach (var face in faces)
                foreach (var edge in Edges(face)) count[edge] = count.GetValueOrDefault(edge) + 1;
            return count;
        }
    }

    private static IEnumerable<(int A, int B)> Edges(Face face)
    {
        for (var i = 0; i < face.Corners.Length; i++) yield return (face.Corners[i], face.Corners[(i + 1) % face.Corners.Length]);
    }

    private static Face Look(Face old, Face mine, Face other, List<string> clashes)
    {
        if (other.SameLook(old) || other.SameLook(mine)) return mine;
        var clash = false;
        var face = new Face { Corners = mine.Corners, Key = mine.Key, Group = Pick(old.Group, mine.Group, other.Group), Gradient = Pick(old.Gradient, mine.Gradient, other.Gradient),
            Tones = Pick(old.Tones, mine.Tones, other.Tones), Smooth = Pick(old.Smooth, mine.Smooth, other.Smooth) };
        if (clash) clashes.Add($"a face painted by both (`{mine.Gradient}` {mine.Tones} is mine, `{other.Gradient}` {other.Tones} theirs)");
        return face;

        string Pick(string was, string a, string b)
        {
            if (a == was) return b;
            clash |= b != was && b != a;
            return a;
        }
    }

    private static KdlNode FaceNode(Face face, Dictionary<int, int> index)
    {
        var f = new KdlNode("f");
        foreach (var id in face.Corners) f.AddArg(index[id]);
        if (face.Gradient.Length > 0) f.SetProp("gradient", face.Gradient);
        if (face.Smooth.Length > 0) f.SetProp("smooth", KdlValue.FromBool(face.Smooth == "#true"));
        if (face.Tones.Length == 0) return f;
        var tones = KdlDocument.Parse("tone " + face.Tones).Nodes[0];
        if (tones.ArgCount == 1) f.SetProp("tone", tones.Arg(0));
        else f.AddChild(tones);
        return f;
    }

    private readonly record struct Words(string Text);

    // One value of a vertex: a side that isn't there has nothing to say.
    private static T Three<T>(T? old, T? mine, T? other, out bool clash) where T : struct, IEquatable<T>
    {
        clash = false;
        if (mine is not { } a) return other!.Value;
        if (other is not { } b || old is not { } was || b.Equals(was) || b.Equals(a)) return a;
        if (a.Equals(was)) return b;
        clash = true;
        return a;
    }

    private static string At(Vector3 p) => FormattableString.Invariant($"{p.X:0.####} {p.Y:0.####} {p.Z:0.####}");
    private static string Where(Side side, Face face)
    {
        var middle = Vector3.Zero;
        foreach (var id in face.Corners) middle += side.Position(id) / face.Corners.Length;
        return $"round {At(middle)}, {(face.Gradient.Length > 0 ? face.Gradient : "no gradient")}";
    }

    // ---- everything else, as nodes ----

    private static KdlNode Bare(KdlNode node)
    {
        var copy = new KdlNode(node.Name) { Type = node.Type, InlineChildren = node.InlineChildren };
        copy.Args.AddRange(node.Args);
        copy.Props.AddRange(node.Props);
        return copy;
    }

    private static List<(string Key, KdlNode Node)> Keyed(IEnumerable<KdlNode> nodes)
    {
        var seen = new Dictionary<string, int>();
        var keyed = new List<(string, KdlNode)>();
        foreach (var node in nodes)
        {
            var key = node.ArgCount > 0 && node.Arg(0).IsString ? $"{node.Name} {node.GetString(0)}" : node.Name;
            var n = seen[key] = seen.GetValueOrDefault(key) + 1;
            keyed.Add((n == 1 ? key : $"{key} ({n})", node));
        }
        return keyed;
    }

    private static List<KdlNode> MergeLists(IEnumerable<KdlNode> b, IEnumerable<KdlNode> m, IEnumerable<KdlNode> t, string path, List<string> clashes)
    {
        var old = Keyed(b).ToDictionary(n => n.Key, n => n.Node);
        var other = Keyed(t).ToDictionary(n => n.Key, n => n.Node);
        var mine = Keyed(m);
        var result = new List<KdlNode>();
        foreach (var (key, node) in mine)
        {
            var was = old.GetValueOrDefault(key);
            if (other.Remove(key, out var its)) { result.Add(MergeNode(was, node, its, path + key, clashes)); continue; }
            if (was == null) { result.Add(node); continue; }                    // mine alone made it
            if (Same(was, node)) continue;                                      // theirs took it away
            clashes.Add($"{path}{key}: theirs took it away, mine changed it");
            result.Add(node);
        }
        foreach (var (key, node) in Keyed(t))
        {
            if (!other.ContainsKey(key)) continue;
            if (!old.TryGetValue(key, out var was)) result.Add(node);           // theirs alone made it
            else if (!Same(was, node)) clashes.Add($"{path}{key}: mine took it away, theirs changed it");
        }
        return result;
    }

    private static bool Same(KdlNode a, KdlNode b) => KdlWriter.WriteNode(a) == KdlWriter.WriteNode(b);

    private static KdlNode MergeNode(KdlNode? old, KdlNode mine, KdlNode other, string path, List<string> clashes)
    {
        if (Same(mine, other) || (old != null && Same(old, other))) return mine;
        if (old != null && Same(old, mine)) return other;
        old ??= new KdlNode(mine.Name);
        var node = Bare(mine);
        static string Args(KdlNode n) => string.Join(' ', n.Args.Select(Text));
        if (Args(mine) == Args(old))
        {
            node.Args.Clear();
            node.Args.AddRange(other.Args);
        }
        else if (Args(other) != Args(old) && Args(other) != Args(mine)) clashes.Add($"{path}: `{Args(mine)}` is mine, `{Args(other)}` theirs");
        MergeProps(node, old, mine, other, path, clashes);
        if (old.Children != null || mine.Children != null || other.Children != null)
            node.Children = MergeLists(old.Children ?? [], mine.Children ?? [], other.Children ?? [], path + " / ", clashes);
        return node;
    }

    private static void MergeProps(KdlNode into, KdlNode old, KdlNode mine, KdlNode other, string path, List<string> clashes)
    {
        into.Props.Clear();
        foreach (var name in mine.Props.Concat(other.Props).Select(p => p.Name).Distinct())
        {
            var (was, a, b) = (Value(old), Value(mine), Value(other));
            var value = mine.Prop(name);
            if (a == was) value = other.Prop(name);
            else if (b != was && b != a) clashes.Add($"{path}: {name} {a} is mine, {b} theirs");
            if (value is { } keep) into.SetProp(name, keep);

            string Value(KdlNode node) => node.Prop(name) is { } v ? Text(v) : "none";
        }
    }
}
